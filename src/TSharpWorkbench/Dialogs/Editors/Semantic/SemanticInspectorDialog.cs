using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;

/// <summary>
/// Shows the live elements of the project's target, and makes semantic steps for the selected ones, as many as wanted while the
/// target goes on. It only looks: the person uses the target in its own window, and an action is carried out by a run of the
/// scenario, never here.
/// </summary>
/// <remarks>
/// Answers arrive on another thread and are taken over in the event loop, where they are compared with what is asked for by then
/// (<see cref="asked"/>). A selector counts as verified only for the element, the tree and the selector it was checked with.
/// </remarks>
internal sealed class SemanticInspectorDialog : EditorDialog
{
    internal const string Title = "Semantic Inspector";
    internal const ushort StartTarget = 0x7d5c, Refresh = 0x7d5d, EditSelector = 0x7d5e, AddAction = 0x7d5f, AddExpectation = 0x7d6d, OpenStep = 0x7d6e, Deliver = 0x7d6f;
    /// <summary>Test seam: another session in place of a target process.</summary>
    internal static Func<ScenarioEditorContext, IInspectorSession>? SessionFactory { get; set; }

    private sealed class Answer(Action take) : IInfo { internal Action Take { get; } = take; }

    private readonly TDeskTop desktop;
    private readonly ScenarioEditorContext context;
    private readonly ScenarioDescriptor? fixture;
    private readonly List<(TView View, Func<int, int, TRect> Bounds)> layout = [];
    private readonly EditorNotice targetLine, stateLine, selectorLine, verdictLine, explanation;
    private readonly TStaticText selectorCaption;
    private readonly TButton start, refresh, editSelector, addAction, addExpectation;
    private readonly TInputLine filter;
    private readonly InspectorTree tree;
    private readonly TListBox details;

    private IInspectorSession? session;
    private bool ready, busy;      // the target answers; a question is under way
    private bool reading, unsure;  // a new tree is on its way; the target may have made one that never arrived
    private long capture;          // the tree on the screen, 0 for none
    private long asked;            // grows whenever earlier answers stop to matter
    private int node = -1;         // the element the lines below the tree are about
    private JsonObject? selector;  // what would be inserted
    private bool own;              // the selector was made by the user
    private bool verified;
    private string readAt = "";
    private string? pendingKind;
    private (int Node, long Capture, ScenarioDocumentStep Step)? draft; // written, but not inserted
    private readonly Func<ScenarioDocumentStep, int> insert;

    internal InspectorTree Tree => tree;
    internal TListBox Details => details;
    internal TInputLine FilterField => filter;
    internal string TargetText => targetLine.Current;
    internal string StateText => stateLine.Current;
    internal string SelectorText => selectorLine.Current;
    internal string VerdictText => verdictLine.Current;
    internal string NoticeText => notice.Current;
    internal string Explanation => explanation.Current;
    internal JsonObject? Selector => selector;
    internal bool Verified => verified;
    internal bool Busy => busy;
    internal bool Ready => ready;
    internal IInspectorSession? Session => session;

    /// <param name="insert">Puts a finished step into the document and tells its number there.</param>
    internal SemanticInspectorDialog(TDeskTop desktop, ScenarioEditorContext context, ScenarioDescriptor? fixture, Func<ScenarioDocumentStep, int> insert)
        : base(Width(desktop.size.x), Height(desktop.size.y), Title)
    {
        this.desktop = desktop; this.context = context; this.fixture = fixture; this.insert = insert;
        helpCtx = WorkbenchApp.InspectorContext;
        Place(targetLine = new EditorNotice(default), (w, h) => new(3, 2, w - 20, 3));
        Place(stateLine = new EditorNotice(default), (w, h) => new(3, 3, w - 20, 4));
        Place(start = new TButton(default, "S~t~art target", StartTarget, ButtonConstants.bfNormal), (w, h) => new(w - 19, 2, w - 2, 4));
        Place(refresh = new TButton(default, "~R~efresh", Refresh, ButtonConstants.bfNormal), (w, h) => new(w - 19, 2, w - 2, 4));

        filter = new TInputLine(default, 64);
        var scroll = new TScrollBar(default);
        tree = new InspectorTree(default, scroll);
        Place(new TLabel(default, "E~l~ements", tree), (w, h) => new(2, 5, 12, 6));
        Place(new TLabel(default, "~F~ilter", filter), (w, h) => new(14, 5, 22, 6));
        Place(filter, (w, h) => new(22, 5, Split(w), 6));
        Place(scroll, (w, h) => new(Split(w), 6, Split(w) + 1, ListBottom(h)));
        Place(tree, (w, h) => new(3, 6, Split(w), ListBottom(h)));
        var detailScroll = new TScrollBar(default);
        details = new TListBox(default, 1, detailScroll);
        Place(new TLabel(default, "~D~etails", details), (w, h) => new(Split(w) + 2, 5, w - 3, 6));
        Place(detailScroll, (w, h) => new(w - 3, 6, w - 2, ListBottom(h)));
        Place(details, (w, h) => new(Split(w) + 3, 6, w - 3, ListBottom(h)));

        Place(selectorCaption = new TStaticText(default, "Selector"), (w, h) => new(3, h - 7, 12, h - 6));
        Place(selectorLine = new EditorNotice(default), (w, h) => new(13, h - 7, w - 2, h - 6));
        Place(verdictLine = new EditorNotice(default), (w, h) => new(13, h - 6, w - 2, h - 5));
        Place(notice, (w, h) => new(3, h - 5, w - 2, h - 4));
        Place(explanation = new EditorNotice(default), (w, h) => new(3, h - 7, w - 2, h - 4)); // in place of the lines above
        Place(editSelector = new TButton(default, "~S~elector...", EditSelector, ButtonConstants.bfNormal), (w, h) => new(2, h - 3, 17, h - 1));
        Place(addAction = new TButton(default, "Add ~A~ction...", AddAction, ButtonConstants.bfNormal), (w, h) => new(18, h - 3, 35, h - 1));
        Place(addExpectation = new TButton(default, "Add ~E~xpectation...", AddExpectation, ButtonConstants.bfNormal), (w, h) => new(36, h - 3, 58, h - 1));
        Place(new TButton(default, "~C~lose", Views.cmCancel, ButtonConstants.bfNormal), (w, h) => new(w - 13, h - 3, w - 2, h - 1));

        ShowTarget();
        Offline("Not started.", "Start target opens the application in a window of its own. Use it there as usual; Refresh reads what it shows then.");
        start.Select();
    }

    // ── layout ──

    private static int Width(int desktop) => Math.Min(desktop - 2, 112);
    private static int Height(int desktop) => Math.Min(desktop, 32);
    private static int Split(int w) => w * 55 / 100;
    private static int ListBottom(int h) => h - 8;
    private void ShowTarget()
    {
        string driver = SemanticInspectorSession.Driver(context);
        // The size of a terminal window is up to its application.
        string where = "  " + SemanticInspectorSession.WindowName(driver) + (driver == OwnedTerminalProcess.Driver ? "" : "  " + WorkbenchRecorder.Grid(context));
        targetLine.Set(WorkbenchText.Fit(Path.GetFileName(context.TargetPath) ?? "", targetLine.size.x - where.Length) + where);
    }
    private void Place(TView view, Func<int, int, TRect> bounds) { view.growMode = 0; layout.Add((view, bounds)); view.ChangeBounds(bounds(size.x, size.y)); Insert(view); }

    // Follows the size of the screen; a dialog cannot be sized by hand.
    public override void CalcBounds(ref TRect bounds, TPoint delta)
    {
        if (owner is null) { base.CalcBounds(ref bounds, delta); return; }
        int w = Width(owner.size.x), h = Height(owner.size.y), x = (owner.size.x - w) / 2, y = (owner.size.y - h) / 2;
        bounds = new(x, y, x + w, y + h);
    }
    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (layout is null) return; // from the base constructor
        foreach (var (view, place) in layout) view.ChangeBounds(place(size.x, size.y));
        if (details is not null && tree is not null) { ShowTarget(); ShowDetails(); ShowSelector(); }
        DrawView();
    }

    // ── questions and answers ──

    /// <summary>Asks off the event loop. The answer is dropped when the dialog is closed or something else was asked for meanwhile.</summary>
    private void Ask<T>(Func<IInspectorSession, Func<bool>, Task<T>> question, Action<T> take, Action<Exception> failed)
    {
        long mine = ++asked;
        var with = session!;
        busy = true; ShowCommands();
        void Return(Action action) => Post(Deliver, new Answer(() => { if (mine != asked || !ReferenceEquals(with, session)) return; busy = false; action(); ShowCommands(); }));
        _ = Task.Run(async () =>
        {
            try { T answer = await question(with, () => mine == Volatile.Read(ref asked)); Return(() => take(answer)); }
            catch (Exception ex) { Return(() => failed(ex)); }
        });
    }

    private void Start()
    {
        if (session is not null) return;
        try { session = SessionFactory?.Invoke(context) ?? new SemanticInspectorSession(context); }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or InvalidOperationException) { Offline("Not started.", Reason(ex)); return; }
        var mine = session;
        stateLine.Set("Starting..."); explanation.Set("");
        _ = mine.Ended.ContinueWith(_ => Post(Deliver, new Answer(() => { if (ReferenceEquals(mine, session) && ready) End("The target has ended.", "Start target opens it again."); })), TaskScheduler.Default);
        Ask(async (s, _) => { await s.StartAsync(); return true; }, _ => { ready = true; start.Hide(); refresh.Show(); Lines(true); Read(); }, ex => End("Not connected.", Reason(ex)));
    }

    /// <summary>What went wrong in one line. The texts are the Workbench's own; of anything else only the kind is told.</summary>
    private static string Reason(Exception ex) => ex is IOException or TimeoutException or ArgumentException ? ex.Message.ReplaceLineEndings(" ") : ex.GetType().Name;

    private void Read()
    {
        if (reading) return;
        reading = true;
        stateLine.Set("Reading...");
        Invalidate();
        var question = capture > 0 && tree.Selected >= 0 && !unsure ? new SemanticQuery(null, capture, tree.Selected) : new SemanticQuery();
        Ask((s, _) => s.AskAsync(question), Show, ex =>
        {
            reading = false; unsure = true;
            if (Lost(ex)) return;
            stateLine.Set(capture > 0 ? $"Not read again. Shown as of {readAt}." : "Not read.");
            verdictLine.Set("Not checked."); notice.Set(Reason(ex));
        });
    }

    // A busy or refusing target stays connected; anything else ends the session.
    private bool Lost(Exception ex)
    {
        if (ex is TargetBusyException || ex is IOException && (ex.Message.StartsWith("Unsupported operation", StringComparison.Ordinal) || ex.Message.StartsWith("Reading the application", StringComparison.Ordinal))) return false;
        End("The connection has ended.", Reason(ex)); return true;
    }

    private void Show(SemanticTree answer)
    {
        bool first = capture == 0;
        reading = unsure = false;
        var nodes = answer.Nodes!;
        capture = answer.Capture; readAt = DateTime.Now.ToString("HH:mm:ss");
        int before = node;
        // The first time what has the focus; later the same element, or its place is lost.
        int at = answer.Node >= 0 ? answer.Node : Math.Max(0, Array.FindLastIndex(nodes, n => n.View is not null && n.States.Contains("focused")));
        node = -1;
        tree.Load(nodes, at);
        int modal = Array.FindLastIndex(nodes, n => n.View is not null && n.States.Contains("modal") && n.Parent > 0);
        stateLine.Set(WorkbenchText.Fit((answer.Incomplete ? "Incomplete: " : "") + $"{nodes.Length} elements as of {readAt}"
            + (modal > 0 ? $", {nodes[modal].Role} \"{nodes[modal].Text}\" open".ReplaceLineEndings(" ") : ""), stateLine.size.x));
        if (first) tree.Select();
        Follow();
        notice.Set(!first && before >= 0 && answer.Node < 0 ? "The element that was selected is gone or cannot be told from others." : "");
    }

    /// <summary>The session is over; what was seen is no longer shown as if it were there.</summary>
    private void End(string state, string reason)
    {
        if (session is { } old) SemanticInspectorSession.Close(old);
        Offline(state, reason);
    }

    // The lines about a selector, or the one that says why there is nothing to select.
    private void Lines(bool about)
    {
        foreach (var view in new TView[] { selectorCaption, selectorLine, verdictLine, notice }) if (about) view.Show(); else view.Hide();
        if (about) explanation.Hide(); else explanation.Show();
    }

    private void Offline(string state, string reason)
    {
        bool focus = refresh.GetState(Views.sfFocused) || !ready;
        session = null; ready = busy = reading = unsure = false; capture = 0; node = -1; asked++; draft = null; pendingKind = null;
        Invalidate();
        tree.Load([], -1); details.NewList(new TStringCollection());
        selector = null; own = false;
        selectorLine.Set(""); verdictLine.Set(""); notice.Set("");
        stateLine.Set(state); explanation.Set(reason); Lines(false);
        refresh.Hide(); start.Show();
        if (focus) start.Select();
        ShowCommands();
    }

    private void Invalidate() { verified = false; ShowCommands(); }

    // ── the selected element ──

    private void Follow()
    {
        if (reading || tree.Selected == node && capture > 0) return;
        node = tree.Selected;
        selector = null; own = false;
        notice.Set("");
        ShowDetails();
        Verify();
    }

    /// <summary>Asks the target which of the proposals, or whether the user's own selector, finds the selected element.</summary>
    private void Verify()
    {
        asked++; busy = false; // whatever was asked about before
        Invalidate();
        if (node < 0 || capture == 0 || !ready) { ShowSelector(); return; }
        var candidates = own && selector is not null ? SemanticSelectorCandidates.FromJson(selector) is { } made ? [made] : [] : SemanticSelectorCandidates.For(tree.Nodes, node);
        if (candidates.Count == 0) { selector = own ? selector : null; ShowSelector(); verdictLine.Set("Nothing tells this element from others: no name, text or key."); return; }
        if (!own) selector = SemanticSelectorCandidates.ToJson(candidates[0]);
        ShowSelector(); verdictLine.Set("Checking...");
        int about = node; long tree_ = capture;
        Ask(async (s, wanted) =>
        {
            (SemanticSelector Selector, SemanticTree Answer)? first = null;
            foreach (var candidate in candidates)
            {
                var answer = await s.AskAsync(new(candidate, tree_, about));
                if (answer.Same) return (candidate, answer);
                first ??= (candidate, answer);
                if (!answer.Present || !wanted()) break; // no selector can find it any more, or nobody asks
            }
            return first!.Value;
        }, found =>
        {
            if (!own) selector = SemanticSelectorCandidates.ToJson(found.Item1);
            verified = found.Item2.Same;
            ShowSelector(); verdictLine.Set(Verdict(found.Item2));
        }, ex => { if (!Lost(ex)) verdictLine.Set("Not checked: " + Reason(ex)); });
    }

    private static string Verdict(SemanticTree answer) => answer switch
    {
        { Same: true } => "found: exactly the selected element",
        { Present: false } => "The element is gone or has changed. Refresh and select it again.",
        { Outcome: SemanticSteps.Found } => "found: but another element, not the selected one",
        { Outcome: "ambiguous" } => "ambiguous: several elements match. Refine it with Selector...",
        { Outcome: "incomplete" } => "incomplete: the target did not list everything that may match",
        _ => answer.Outcome + ": no element matches"
    };

    private void ShowSelector() => selectorLine.Set(selector is null ? "" : WorkbenchText.Fit(SemanticText.Target(selector), selectorLine.size.x));

    private void ShowDetails()
    {
        var lines = new TStringCollection();
        if (node >= 0 && node < tree.Nodes.Count)
            foreach (var (label, value) in Describe(tree.Nodes[node]))
            {
                bool head = true;
                foreach (string part in WorkbenchText.Wrap(value.ReplaceLineEndings(" "), Math.Max(8, details.size.x - 12)))
                { lines.Insert((head ? label.PadRight(10) : new string(' ', 10)) + part); head = false; }
            }
        details.NewList(lines);
    }

    internal static IEnumerable<(string Label, string Value)> Describe(SemanticTreeNode n)
    {
        yield return ("Role", n.Role);
        if (n.View is not null) yield return ("Name", n.Name ?? "(none assigned)");
        yield return ("Text", n.Text is null ? "(none)" : n.Text.Length == 0 ? "(empty)" : n.TextCut ? n.Text + "... (cut)" : n.Text);
        yield return ("Type", n.Type);
        if (n.View is null) yield return ("Item key", n.Value == SemanticTreeNode.Secret ? "(withheld)" : n.Key ?? "(none)");
        if (InspectorTree.Hindrance(n) is { Length: > 0 } hindrance) yield return ("Now", hindrance == "blocked" ? "blocked by an open dialog" : hindrance);
        yield return ("States", n.States.Length == 0 ? "(none)" : string.Join(", ", n.States));
        yield return ("Actions", n.Actions.Length == 0 ? "(none)" : string.Join(", ", n.Actions));
        yield return ("Value", n.Value switch { SemanticTreeNode.Available => "available, not shown", SemanticTreeNode.Secret => "secret, never told", _ => "(none)" });
        yield return ("Cells", n.Bounds is { } b ? $"{b.X},{b.Y}  {b.Width}x{b.Height}" : "(unknown)");
        yield return ("Identity", n.Identity switch
        {
            SemanticTreeNode.Control => "control, exact", SemanticTreeNode.Exact => "item, exact",
            "checked" => "item, known by place and text only", _ => "item, known by place only"
        });
        if (n.Items is { } items) yield return ("Items", items.ToString());
        if (n.Partial) yield return ("Children", "incomplete, some were left out");
    }

    private void ShowCommands()
    {
        if (addExpectation is null) return;
        static void Set(TView view, bool on) { if (view.GetState(Views.sfDisabled) != on) return; view.SetState(Views.sfDisabled, !on); view.DrawView(); }
        bool chosen = ready && node >= 0;
        Set(start, session is null); Set(refresh, ready);
        Set(editSelector, chosen && !busy);
        Set(addAction, chosen && verified && !busy && tree.Nodes[node].Actions.Length > 0);
        Set(addExpectation, chosen && verified && !busy);
    }

    // ── steps ──

    private void ChangeSelector()
    {
        int about = node; long with = capture;
        var edited = WorkbenchSelectorDialog.Edit(desktop, selector, false, out _);
        if (edited is null || about != node || with != capture || !ready) return;
        selector = edited; own = true; draft = null;
        Verify();
    }

    // The element is looked for once more before the step is written and, as that may take long, before it is inserted.
    private void Add(string kind)
    {
        if (!verified || busy) return;
        pendingKind = kind;
        Confirm(selector!, () => Post(OpenStep));
    }

    private void Confirm(JsonObject target, Action then)
    {
        if (SemanticSelectorCandidates.FromJson(target) is not { } wanted) { notice.Set("The selector of the step is not valid."); return; }
        notice.Set("Checking the element again...");
        int about = node; long with = capture;
        Ask((s, _) => s.AskAsync(new(wanted, with, about)), answer =>
        {
            notice.Set("");
            if (answer.Same) { then(); return; }
            if (JsonNode.DeepEquals(target, selector)) { verified = false; verdictLine.Set(Verdict(answer)); }
            notice.Set("Nothing was added: the selector does not find the selected element.");
        }, ex => { if (!Lost(ex)) { verified = false; verdictLine.Set("Not checked: " + Reason(ex)); notice.Set("Nothing was added."); } });
    }

    private void WriteStep()
    {
        if (pendingKind is not { } kind || !verified || node < 0) return;
        pendingKind = null;
        var element = tree.Nodes[node];
        var step = draft is { } d && d.Node == node && d.Capture == capture && d.Step.Kind == kind ? d.Step : Proposal(kind, element, selector!);
        var made = WorkbenchScenarioStepDialog.Edit(desktop, step, true, fixture, true, element);
        if (made is null) return;
        if (!ready) { explanation.Set("The step was not added. " + explanation.Current); return; } // the target ended meanwhile
        draft = (node, capture, made);
        if (made.Node("target") is not JsonObject target) { notice.Set("Nothing was added: only a step for the selected element can be added here."); return; }
        Confirm(target, () => Insert(made));
    }

    // The document takes the step at once; the target, the tree and what is selected in it stay for the next one.
    private void Insert(ScenarioDocumentStep made)
    {
        try { notice.Set($"{(made.Kind == SemanticSteps.Perform ? "Action" : "Expectation")} added as step {insert(made)}."); draft = null; }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { notice.Set("Nothing was added: " + ex.Message.ReplaceLineEndings(" ")); }
        tree.Select();
    }

    // Only what follows from the element. A text to enter, a value or a state is for the user to decide.
    internal static ScenarioDocumentStep Proposal(string kind, SemanticTreeNode element, JsonObject selector)
    {
        var step = new JsonObject { ["kind"] = kind, ["target"] = selector.DeepClone() };
        if (kind == SemanticSteps.Perform && new[] { "invoke", "toggle", "select" }.FirstOrDefault(element.Actions.Contains) is { } action) step["action"] = action;
        return ScenarioDocumentStep.FromJson(step);
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evCommand)
        {
            ushort command = ev.message.command;
            if (command == Deliver) { var answer = ev.message.infoPtr as Answer; ClearEvent(ref ev); answer?.Take(); return; }
            if (command is >= StartTarget and <= AddAction or AddExpectation or OpenStep)
            {
                ClearEvent(ref ev);
                switch (command)
                {
                    case StartTarget: Start(); break;
                    case Refresh when ready: Read(); break;
                    case EditSelector when ready && node >= 0 && !busy: ChangeSelector(); break;
                    case AddAction: Add(SemanticSteps.Perform); break;
                    case AddExpectation: Add(SemanticSteps.Expect); break;
                    case OpenStep: WriteStep(); break;
                }
                return;
            }
        }
        bool commands = ev.What == Events.evBroadcast && ev.message.command == Views.cmCommandSetChanged;
        base.HandleEvent(ref ev);
        if (commands) ShowCommands(); // the buttons took the state of their commands, which are always enabled
        if (filter is null || !ready) return;
        tree.Filter(filter.Data.Trim());
        Follow();
    }

    // The target goes with the dialog, whichever way that is taken away.
    private void Release()
    {
        asked++; ready = false;
        if (session is { } last) { session = null; SemanticInspectorSession.Close(last); }
    }
    public override void ShutDown() { Release(); base.ShutDown(); }
    protected override void Dispose(bool disposing) { if (disposing) Release(); base.Dispose(disposing); }
}
