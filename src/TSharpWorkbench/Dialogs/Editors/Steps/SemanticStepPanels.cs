using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using static EditorDialog;

/// <summary>What "perform" and "expect" share: the target with its selector dialog, and the runtime's own check on OK.</summary>
internal abstract class SemanticStepPanel : StepPanel
{
    internal const ushort SelectorCommand = 0x7d4b;
    protected const int W = 68, F = 16;
    private readonly bool proxy, optionalTarget;
    private readonly EditorNotice targetView;
    private readonly TButton selector;
    private JsonNode? target;
    private bool hasTarget;

    protected JsonObject Source { get; }
    /// <summary>Whether the step names a target (always true for a step that cannot do without one once it was given).</summary>
    protected bool HasTarget => hasTarget;
    internal string TargetText => targetView.Current;
    internal TButton SelectorButton => selector;
    internal override TView? FirstField => selector;
    internal override bool OwnsCommand(ushort command) => command == SelectorCommand;

    protected SemanticStepPanel(ScenarioDocumentStep step, bool proxy, int height, bool optionalTarget) : base(step, W, height)
    {
        this.proxy = proxy; this.optionalTarget = optionalTarget;
        Source = step.ToJson();
        hasTarget = Source.TryGetPropertyValue("target", out target);
        selector = new TButton(new TRect(W - 15, 0, W, 2), "~S~elector...", SelectorCommand, ButtonConstants.bfNormal); Insert(selector);
        Insert(new TStaticText(new TRect(1, 0, F - 1, 1), "Target"));
        targetView = new EditorNotice(new TRect(F, 0, W - 16, 2)); Insert(targetView);
    }

    protected ChoiceField Choice(int y, int width, string label, string key, string[] vocabulary, string? absent = null, string? none = null, int x = 0, int field = F)
    {
        var choice = new ChoiceField(new TRect(x + field, y, x + field + width, y + 1), key, vocabulary, absent, none).Load(Source);
        Insert(choice.Combo);
        Insert(new TLabel(new TRect(x, y, x + field - 1, y + 1), label, choice.Combo));
        return choice;
    }

    // One more character than allowed fits, so that a text that is too long is refused instead of being cut.
    protected TInputLine Line(TRect bounds, string key)
    {
        string value = Text(Source[key]) ?? "";
        var line = new TInputLine(bounds, Math.Max(SemanticSteps.MaximumText, value.Length) + 2);
        line.SetData(value); Insert(line);
        return line;
    }

    protected static void Enable(TView view, bool enabled) { if (view.GetState(Views.sfDisabled) == enabled) view.SetState(Views.sfDisabled, !enabled); }

    /// <summary>Writes a text whose emptiness has a meaning: it is written even when empty, and left alone when unchanged.</summary>
    protected static void WriteText(JsonObject o, string key, string value)
    {
        if (o.TryGetPropertyValue(key, out var node) && Text(node) == value) return;
        o[key] = value;
    }

    public override void HandleEvent(ref TEvent ev)
    {
        bool enter = ev.What == Events.evKeyDown && ev.keyDown.keyCode == Keys.kbEnter && GetState(Views.sfFocused) && ReferenceEquals(current, selector);
        if (enter || ev.What == Events.evCommand && ev.message.command == SelectorCommand) { ClearEvent(ref ev); EditTarget(); return; }
        base.HandleEvent(ref ev);
    }

    private void EditTarget()
    {
        var edited = WorkbenchSelectorDialog.Edit((TDeskTop)owner!.owner!, target as JsonObject, optionalTarget, out bool removed);
        if (removed) { target = null; hasTarget = false; }
        else if (edited is not null) { target = edited; hasTarget = true; }
        else return;
        Refresh();
    }

    internal override void Refresh()
    {
        Recheck();
        targetView.Set(Lines(hasTarget ? SemanticText.Target(target)
        : optionalTarget ? "(none: only the modal view is checked)" : "(none yet: choose Selector...)"));
    }
    // Two rows; the selector dialog shows the rest.
    private static string Lines(string text)
    {
        var rows = WorkbenchText.Wrap(text, W - 16 - F).ToArray();
        return rows.Length <= 2 ? string.Join('\n', rows) : rows[0] + "\n" + WorkbenchText.Fit(string.Join(' ', rows[1..]), W - 16 - F);
    }

    /// <summary>Writes the fields of the kind; the target is written already.</summary>
    protected abstract void Write(JsonObject o);
    /// <summary>The control of a property, to go to when it is wrong.</summary>
    protected abstract TView? Control(string field);

    internal override string? Apply(JsonObject o)
    {
        WriteAll(o);
        if (SemanticStepRules.Problems(o, step.Kind) is [var (path, message), ..])
        {
            string field = path.Split('.')[0];
            refused = (field, o.ToJsonString(), o[field]?.ToJsonString());
            var control = field == "target" ? selector : Control(field);
            if (control is not null && !control.GetState(Views.sfDisabled)) { Select(); control.Select(); }
            return Describe(path, message);
        }
        refused = null;
        return null;
    }
    private static string Describe(string path, string message) => path.Length == 0 ? message : path + ": " + message;

    // The refused field with the step and the value OK saw. The message goes, or follows the value, as soon as that field is
    // edited; any other problem of the step waits for the next OK.
    private (string Field, string Step, string? Value)? refused;
    private void Recheck()
    {
        if (refused is not var (field, seen, value)) return;
        var now = Draft();
        if (now.ToJsonString() == seen) return;
        var problems = SemanticStepRules.Problems(now, step.Kind);
        if (problems.FirstOrDefault(p => p.Path.Split('.')[0] == field) is { Message: { } message } same)
        { refused = (field, now.ToJsonString(), value); Notify(Describe(same.Path, message)); }
        else if (problems.Count == 0 || now[field]?.ToJsonString() != value) { refused = null; Notify(""); }
    }
    private void WriteAll(JsonObject o)
    {
        if (!hasTarget) o.Remove("target");
        else if (!o.ContainsKey("target") || !JsonNode.DeepEquals(o["target"], target)) o["target"] = target?.DeepClone();
        Write(o);
    }

    internal override JsonObject Draft() { var o = step.ToJson(); WriteAll(o); return o; }

    /// <summary>The draft of one semantic kind as the other: the target, a common outcome and unknown properties stay.</summary>
    internal static JsonObject Convert(JsonObject draft, string kind)
    {
        var own = ScenarioSchemaV1.StepFields(kind);
        foreach (string field in SemanticSteps.Kinds.SelectMany(ScenarioSchemaV1.StepFields).Distinct().Except(own)) draft.Remove(field);
        if (Text(draft["outcome"]) is { } outcome && !(kind == SemanticSteps.Perform ? SemanticSteps.PerformOutcomes : SemanticSteps.ExpectOutcomes).Contains(outcome)) draft.Remove("outcome");
        draft["kind"] = kind;
        return draft;
    }

    protected string? BackendProblem => proxy ? null : "This scenario is White-Box. Semantic steps need Black-Box Mode (Metadata).";
}

/// <summary>"perform": one action on the target, through the application's automation.</summary>
internal sealed class PerformStepPanel : SemanticStepPanel
{
    private const char Mask = '*';
    private readonly ChoiceField action, outcome, identity, completion;
    private readonly TInputLine text;
    private readonly TLabel textLabel;
    private readonly TCheckBoxes show;
    private readonly EditorNotice textHint, hint;

    internal TComboBox Action => action.Combo;
    internal TComboBox Outcome => outcome.Combo;
    internal TComboBox Identity => identity.Combo;
    internal TComboBox Completion => completion.Combo;
    internal TInputLine EnteredText => text;
    internal TCheckBoxes ShowText => show;
    internal string HintText => hint.Current;
    internal string TextHint => textHint.Current;

    private readonly bool inexact;

    /// <param name="element">The live element the step is made for: only what it supports is offered.</param>
    public PerformStepPanel(ScenarioDocumentStep step, bool proxy, SemanticTreeNode? element = null) : base(step, proxy, 10, false)
    {
        action = Choice(2, 24, "~A~ction", "action", element?.Actions ?? SemanticSteps.Actions);
        inexact = element is not null && element.Identity is not (SemanticTreeNode.Control or SemanticTreeNode.Exact);
        text = Line(new TRect(F, 3, W - 15, 4), "text");
        text.PasswordChar = Mask;
        textLabel = new TLabel(new TRect(0, 3, F - 1, 4), "Te~x~t", text); Insert(textLabel);
        show = new TCheckBoxes(new TRect(W - 14, 3, W, 4), new TSItem("S~h~ow", null!)); Insert(show);
        textHint = new EditorNotice(new TRect(F, 4, W, 5)); Insert(textHint);
        outcome = Choice(5, 24, "O~u~tcome", "outcome", SemanticSteps.PerformOutcomes, SemanticSteps.Success);
        identity = Choice(6, 24, "~I~dentity", "identity", [SemanticSteps.Exact, SemanticSteps.Position], SemanticSteps.Exact);
        completion = Choice(7, 24, "Com~p~letion", "completion", [SemanticSteps.Settled, SemanticSteps.Accepted], SemanticSteps.Settled);
        hint = new EditorNotice(new TRect(1, 8, W, 10)); Insert(hint);
    }

    private bool Enters => action.Value == "setText";

    internal override void Refresh()
    {
        base.Refresh();
        Enable(text, Enters); Enable(textLabel, Enters); Enable(show, Enters);
        char? mask = (show.value & 1) != 0 ? null : Mask;
        if (text.PasswordChar != mask) text.PasswordChar = mask;
        textHint.Set(Enters ? text.Data.Length == 0 ? "Empty: clears the field." : "Saved in the scenario file as plain text."
            : text.Data.Length > 0 ? "Left out: only setText enters a text." : "");
        hint.Set(BackendProblem ?? (identity.Value == SemanticSteps.Position
            ? "WARNING: position acts on whatever is in that place at the moment. For check boxes and plain list rows, which have no identity."
            : inexact ? "This item is known by its place only, so an exact action ends as unverifiable. Identity position acts on the place."
            : completion.Value == SemanticSteps.Accepted ? "accepted: for an action that itself runs a dialog. The next step starts while it is still running."
            : "Exactly one element must match. Otherwise the step ends as notFound or ambiguous; no key or click is sent instead."));
    }

    protected override void Write(JsonObject o)
    {
        action.Write(o);
        if (Enters) WriteText(o, "text", text.Data); else o.Remove("text");
        outcome.Write(o); identity.Write(o); completion.Write(o);
    }
    protected override TView? Control(string field) => field switch
    { "action" => action.Combo, "text" => text, "outcome" => outcome.Combo, "identity" => identity.Combo, "completion" => completion.Combo, _ => null };
}

/// <summary>"expect": what must be true of the target, of the modal view, or of both.</summary>
internal sealed class ExpectStepPanel : SemanticStepPanel
{
    private const string Marks = " !+";   // ignored, must not hold, must hold
    private readonly ChoiceField outcome, modal;
    private readonly TCheckBoxes checkValue;
    private readonly TInputLine value, wait;
    private readonly TLabel statesLabel;
    private readonly TMultiCheckBoxes states;
    private readonly uint initialStates;
    private readonly bool statesWrong;

    internal TComboBox Outcome => outcome.Combo;
    internal TComboBox Modal => modal.Combo;
    internal TCheckBoxes CheckValue => checkValue;
    internal TInputLine ValueField => value;
    internal TMultiCheckBoxes StateMarks => states;
    internal TInputLine WaitField => wait;
    internal const ushort ItemsCommand = 0x7d4c;
    private readonly TButton itemsButton;
    private readonly EditorNotice itemsView;
    private JsonNode? items;
    internal TButton ItemsButton => itemsButton;
    internal string ItemsText => itemsView.Current;
    internal override bool OwnsCommand(ushort command) => command == ItemsCommand || base.OwnsCommand(command);
    private readonly EditorNotice hint;
    internal string HintText => hint.Current;

    public ExpectStepPanel(ScenarioDocumentStep step, bool proxy) : base(step, proxy, 11, true)
    {
        outcome = Choice(2, 20, "O~u~tcome", "outcome", SemanticSteps.ExpectOutcomes, SemanticSteps.Found);
        modal = Choice(2, 18, "~M~odal view", "modal", [SemanticSteps.None, SemanticSteps.Any], none: "(not checked)", x: 37, field: 12);
        // A box of its own tells an expected empty value from no expectation.
        checkValue = new TCheckBoxes(new TRect(0, 3, F, 4), new TSItem("~V~alue is", null!)) { value = Source.ContainsKey("value") ? 1u : 0u }; Insert(checkValue);
        value = Line(new TRect(F, 3, W, 4), "value");

        TSItem? chain = null;
        foreach (string name in SemanticSteps.States.Reverse()) chain = new TSItem(name, chain!);
        states = new TMultiCheckBoxes(new TRect(1, 5, W, 9), chain!, 3, TMultiCheckBoxes.cfTwoBits, Marks);
        var names = Source["states"] as JsonArray;
        var given = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in names ?? [])
        {
            string name = Text(node) ?? "";
            int index = Array.IndexOf(SemanticSteps.States, name.TrimStart('!'));
            if (index < 0 || name.StartsWith("!!", StringComparison.Ordinal) || !given.Add(name.TrimStart('!'))) { statesWrong = true; continue; }
            states.value |= (name[0] == '!' ? 1u : 2u) << (2 * index);
        }
        initialStates = states.value;
        statesWrong |= Source.ContainsKey("states") && given.Count == 0;
        Insert(states);
        statesLabel = new TLabel(new TRect(0, 4, 8, 5), "S~t~ates", states); Insert(statesLabel);
        hint = new EditorNotice(new TRect(9, 4, W, 5)); Insert(hint);

        wait = Line(new TRect(F, 9, F + 9, 10), "timeoutMilliseconds");
        Insert(new TLabel(new TRect(0, 9, F - 1, 10), "~W~ait (ms)", wait));
        Insert(new TStaticText(new TRect(F + 10, 9, W - 16, 10), "Empty: looks only once."));
        items = Source["items"]?.DeepClone();
        itemsView = new EditorNotice(new TRect(1, 10, W - 16, 11)); Insert(itemsView);
        itemsButton = new TButton(new TRect(W - 15, 9, W, 11), "~I~tems...", ItemsCommand, ButtonConstants.bfNormal); Insert(itemsButton);
    }

    public override void HandleEvent(ref TEvent ev)
    {
        bool enter = ev.What == Events.evKeyDown && ev.keyDown.keyCode == Keys.kbEnter && GetState(Views.sfFocused) && ReferenceEquals(current, itemsButton);
        if (enter || ev.What == Events.evCommand && ev.message.command == ItemsCommand)
        {
            ClearEvent(ref ev);
            if (Observes && WorkbenchItemsDialog.Edit((TDeskTop)owner!.owner!, items as JsonObject, out var edited)) { items = edited; Refresh(); }
            return;
        }
        base.HandleEvent(ref ev);
    }

    private bool Observes => HasTarget && outcome.Value == SemanticSteps.Found;

    internal override void Refresh()
    {
        base.Refresh();
        Enable(outcome.Combo, HasTarget || outcome.Value != SemanticSteps.Found);
        Enable(checkValue, Observes); Enable(value, Observes && (checkValue.value & 1) != 0);
        Enable(states, Observes); Enable(statesLabel, Observes); Enable(itemsButton, Observes);
        itemsView.Set(!Observes ? "" : WorkbenchText.Fit("Items: " + (items is null ? "not checked" : SemanticText.Items(items)), W - 17));
        hint.Set(BackendProblem is not null ? "White-Box: semantic steps need Black-Box Mode (Metadata)."
            : !Observes ? HasTarget ? "Value, states and items are left out: nothing single is found." : "Value, states and items need a target."
            : statesWrong ? "Names that are not valid here are dropped by OK."
            : "+ must hold   ! must not hold   blank: not checked (Space)");
    }

    protected override void Write(JsonObject o)
    {
        if (HasTarget) outcome.Write(o); else o.Remove("outcome");
        if (Observes && (checkValue.value & 1) != 0) WriteText(o, "value", value.Data); else o.Remove("value");
        if (!Observes || states.value == 0) o.Remove("states");
        else if (states.value != initialStates || statesWrong || !o.ContainsKey("states")) o["states"] = Names(o["states"] as JsonArray);
        if (!Observes || items is null) o.Remove("items");
        else if (!JsonNode.DeepEquals(o["items"], items)) o["items"] = items.DeepClone();
        modal.Write(o);
        if (Data(wait).Length == 0) o.Remove("timeoutMilliseconds");
        else if (TryNumber(wait, out int? ms)) SetNumber(o, "timeoutMilliseconds", ms);
        else o["timeoutMilliseconds"] = wait.Data;
    }

    // Names that were there keep their place; new ones follow in the order of the boxes.
    private JsonArray Names(JsonArray? before)
    {
        var marked = SemanticSteps.States.Select((name, i) => (name, mark: (states.value >> (2 * i)) & 3)).Where(x => x.mark is 1 or 2)
            .ToDictionary(x => x.name, x => x.mark == 1 ? "!" + x.name : x.name);
        var old = (before ?? []).Select(n => (Text(n) ?? "").TrimStart('!')).Where(marked.ContainsKey).Distinct().ToList();
        return new JsonArray(old.Concat(marked.Keys.Except(old)).Select(n => (JsonNode?)marked[n]).ToArray());
    }
    protected override TView? Control(string field) => field switch
    { "outcome" => outcome.Combo, "modal" => modal.Combo, "value" => value, "states" => states, "items" => itemsButton, "timeoutMilliseconds" => wait, _ => null };
}
