using TSharpWorkbench.Testing;
#if TSV_AUTOMATION
using TSharpVision.Automation;
#pragma warning disable TSVAUTO001 // the automation API of TSharpVision 2.0 is experimental
#endif

namespace TSharpWorkbench.Proxy;

/// <summary>A step that cannot be carried out as it is written. Never thrown for a failure of the application.</summary>
internal sealed class SemanticRequestException(string message) : Exception(message);

/// <summary>Runs semantic steps through the public automation API of the application this proxy lives in. It is called on the
/// transport thread; everything that touches the user interface is delivered to the event loop by the API itself.</summary>
internal sealed class SemanticAdapter
{
#if !TSV_AUTOMATION
    internal static readonly string[] Features = [];
    internal SemanticAdapter(TProgram program) { }
    internal Task<SemanticResult> ExecuteAsync(SemanticStep step, CancellationToken token) =>
        throw new SemanticRequestException("This Workbench was built with a TSharpVision that has no automation.");
    internal Task<SemanticTree> LookAsync(SemanticQuery query, CancellationToken token) =>
        throw new SemanticRequestException("This Workbench was built with a TSharpVision that has no automation.");
#else
    internal static readonly string[] Features = [SemanticSteps.Feature, SemanticTree.Feature, SemanticItemRules.Feature];
    private readonly TAutomation automation;
    private readonly List<(string Step, Task<AutomationResult> Action)> running = [];

    // Its own instance, with its own identities and limits. It registers no provider: controls of the application are described by
    // the providers that the application shares with its program (RegisterSharedAutomationProvider), or as unknown views.
    internal SemanticAdapter(TProgram program) => automation = new(program);

    internal async Task<SemanticResult> ExecuteAsync(SemanticStep step, CancellationToken token)
    {
        if (SemanticSteps.Problem(step) is { } problem) throw new SemanticRequestException(problem);
        return step.Kind switch
        {
            SemanticSteps.Perform => await PerformAsync(step, token).ConfigureAwait(false),
            SemanticSteps.Expect => await ExpectAsync(step, token).ConfigureAwait(false),
            _ => await DrainAsync(token).ConfigureAwait(false)
        };
    }

    private async Task<SemanticResult> PerformAsync(SemanticStep step, CancellationToken token)
    {
        var selector = Selector(step.Target!);
        var action = Enum.Parse<AutomationActions>(step.Action!, ignoreCase: true);
        for (int attempt = 1; ; attempt++)
        {
            AutomationMatch match = default;
            Task<AutomationResult> pending;
            if (step.Identity == SemanticSteps.Position)
            {
                // Found and done in one UI pass, so nothing can move in between.
                var found = new TaskCompletionSource<AutomationMatch>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = PerformInOnePassAsync(selector, action, step.Text, found, token);
                await Task.WhenAny(found.Task, pending).ConfigureAwait(false);
                if (!found.Task.IsCompletedSuccessfully) await pending.ConfigureAwait(false); // throws what went wrong
                match = await found.Task.ConfigureAwait(false);
                if (!match.IsFound) { await pending.ConfigureAwait(false); return Result(step, Name(match.Status), attempt, null); }
            }
            else
            {
                match = (await automation.CaptureAsync(cancellationToken: token).ConfigureAwait(false)).Resolve(selector);
                if (!match.IsFound) return Result(step, Name(match.Status), attempt, null);
                // The framework would answer Unsupported, as for an action the control does not have, and only after hidden, disabled and
                // blocked. Documents tell these cases apart.
                if (match.Node.Id.Item is not null && match.Node.ItemIdentity != AutomationItemIdentity.Exact)
                    return Result(step, SemanticSteps.Unverifiable, attempt, match.Node, "the item has no exact identity; the action was not attempted");
                pending = automation.PerformVerifiedAsync(match.Node, action, step.Text, token);
            }
            // An action whose handler runs a dialog ends only with the dialog, in whose loop the program settles meanwhile.
            Task settled = automation.WaitForSettledAsync(token);
            // Read here as well, so that a failure after an interrupted step is never an unobserved one of the application.
            _ = pending.ContinueWith(static t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            await Task.WhenAny(pending, settled).ConfigureAwait(false);
            bool early = settled.IsCompleted;
            if (!pending.IsCompleted)
            {
                await settled.ConfigureAwait(false);
                // Its completion may be on the way. Where the document expects the action to end, a busy computer gets more time for it.
                await Task.WhenAny(pending, Task.Delay(step.Completion == SemanticSteps.Settled ? 2000 : 100, token)).ConfigureAwait(false);
                if (!pending.IsCompleted)
                {
                    running.Add((step.Describe(), pending));
                    return Result(step, SemanticSteps.Success, attempt, match.Node, "the action is still running", SemanticSteps.Accepted);
                }
            }
            AutomationResult result = await pending.ConfigureAwait(false);
            // Settled while the action was running says nothing about what the action left behind at its end.
            await (early ? automation.WaitForSettledAsync(token) : settled).ConfigureAwait(false);
            // What was found is no longer valid: find it once more, but only for what can be done twice. A provider of the application may
            // have acted before it noticed the change. An item without exact identity never gets here.
            if (result.Status == AutomationStatus.Stale && attempt == 1 && action is (AutomationActions.Focus or AutomationActions.Select)) continue;
            // Without its message, which may hold run-time ids or an application provider's own text.
            return Result(step, Name(result.Status), attempt, match.Node);
        }
    }

    private async Task<AutomationResult> PerformInOnePassAsync(AutomationSelector selector, AutomationActions action, string? text,
        TaskCompletionSource<AutomationMatch> found, CancellationToken token)
    {
        AutomationResult result = default;
        await automation.Program.InvokeAsync(() =>
        {
            AutomationMatch match = automation.Capture().Resolve(selector);
            found.TrySetResult(match);
            if (match.IsFound) result = automation.Perform(match.Node.Id, action, text);
        }, token).ConfigureAwait(false);
        return result;
    }

    private async Task<SemanticResult> ExpectAsync(SemanticStep step, CancellationToken token)
    {
        var selector = step.Target is null ? null : Selector(step.Target);
        long end = Environment.TickCount64 + step.TimeoutMilliseconds;
        for (int attempt = 1; ; attempt++)
        {
            await automation.WaitForSettledAsync(token).ConfigureAwait(false);
            AutomationSnapshot ui = await automation.CaptureAsync(cancellationToken: token).ConfigureAwait(false);
            AutomationNode? node = null;
            string outcome = SemanticSteps.Found;
            var wrong = new List<string>();
            SemanticItemsSeen? seen = null;
            if (selector is not null)
            {
                AutomationMatch match = ui.Resolve(selector);
                (outcome, node) = (Name(match.Status), match.Node);
                if (outcome != step.Outcome) wrong.Add($"{outcome} instead of {step.Outcome}");
            }
            if (node is not null)
            {
                if (step.Value is { } value && node.Value != value) wrong.Add(node.Value is null ? "no value is told" : $"another value ({node.Value.Length} characters)");
                string[] states = States(node.States);
                foreach (string state in step.States ?? [])
                    if (states.Contains(state.TrimStart('!')) == (state[0] == '!')) wrong.Add("state " + state + " does not hold");
                if (step.Items is { } items) wrong.AddRange(Items(node, items, out seen));
            }
            string? modal = ui.ModalView is { } id ? ui.Find(id) is { } view ? view.AssignedName ?? view.TypeName : "not listed" : null;
            if (step.Modal is { } wanted && wanted == SemanticSteps.None != modal is null) wrong.Add(modal is null ? "no modal view is running" : "modal view " + modal + " is running");
            // What the program loads elsewhere is not covered by settled: look again until the document's own time is over.
            if (wrong.Count == 0 || Environment.TickCount64 >= end)
                return new(outcome, SemanticSteps.Settled, attempt, wrong.Count == 0, wrong.Count == 0 ? null : string.Join("; ", wrong), Node(node, step.Value is not null && node?.Value == step.Value, KeyOf(step)), modal) { Items = seen };
            await Task.Delay(50, token).ConfigureAwait(false);
        }
    }

    private static readonly AutomationRole[] itemRoles = [AutomationRole.ListItem, AutomationRole.TreeItem, AutomationRole.TableRow, AutomationRole.CheckBox, AutomationRole.RadioButton];

    // Items of a tree are nested; here they count in the order in which they are displayed.
    internal static List<string> Items(AutomationNode node, SemanticItems wanted, out SemanticItemsSeen? seen)
    {
        seen = null;
        if (node.Id.Item is not null || node.Role is not (AutomationRole.ListBox or AutomationRole.ComboBox or AutomationRole.Tree or AutomationRole.Table
            or AutomationRole.CheckBoxGroup or AutomationRole.RadioGroup)) return ["a " + node.Role + " has no items; the target must be a list, tree, table, combo box or group"];
        bool list = node.Role == AutomationRole.ListBox;
        var items = node.DescendantsAndSelf().Where(n => n.Id.View == node.Id.View && n.Id.Item is not null && itemRoles.Contains(n.Role))
            .Select(n => new SemanticItem(n.Name, n.Role == AutomationRole.ListItem && int.TryParse(n.Id.Item, out int index) ? index : null,
                n.Has(AutomationStates.Current), n.Has(AutomationStates.Selected))).ToArray();
        return SemanticItemRules.Check(wanted, node.ItemCount, items, node.Has(AutomationStates.Truncated), list ? node.Bounds is { } b ? b.b.y - b.a.y : 0 : null, out seen);
    }

    private async Task<SemanticResult> DrainAsync(CancellationToken token)
    {
        foreach (var (step, action) in running)
        {
            AutomationResult result;
            try { result = await action.WaitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested && !action.IsCompleted)
            { return new("running", SemanticSteps.Accepted, 1, false, $"'{step}' was accepted but has not ended"); }
            if (!result.Succeeded) return new(Name(result.Status), SemanticSteps.Settled, 1, false, $"'{step}' ended with {Name(result.Status)}");
        }
        int count = running.Count;
        running.Clear();
        return new(SemanticSteps.Success, SemanticSteps.Settled, 1, true, count + " accepted action(s) ended");
    }

    // The last tree that was sent, so that a question can name an element of it. Nothing else is kept.
    private AutomationNode[] told = [];
    private long tellings;

    /// <summary>Looks at the application without changing it.</summary>
    internal async Task<SemanticTree> LookAsync(SemanticQuery query, CancellationToken token)
    {
        if (SemanticQuery.Problem(query) is { } problem) throw new SemanticRequestException(problem);
        AutomationNode? wanted = query.Capture == 0 ? null : query.Capture == tellings && query.Node < told.Length ? told[query.Node]
            : throw new SemanticRequestException("the element belongs to a tree that is no longer known");
        AutomationSelector? selector = query.Target is null ? null : Selector(query.Target);
        AutomationSnapshot ui = await automation.CaptureAsync(cancellationToken: token).ConfigureAwait(false);
        if (selector is not null)
        {
            AutomationMatch match = ui.Resolve(selector);
            bool same = match.IsFound && IsSame(wanted!, match.Node);
            return new(tellings, Outcome: Name(match.Status), Same: same, Present: same || ui.Root.DescendantsAndSelf().Any(n => IsSame(wanted!, n)));
        }
        var (nodes, sent, cut) = Tell(ui);
        token.ThrowIfCancellationRequested(); // nobody waits for this tree any more
        told = sent;
        return new(++tellings, nodes, cut || ui.IsTruncated, wanted is null ? -1 : Array.FindIndex(sent, n => IsSame(wanted, n)));
    }

    // Of two captures. A control is one object with one number. An item is known by its key; without one only as well as it can be told.
    private static bool IsSame(AutomationNode a, AutomationNode b) => a.Id.View == b.Id.View && (a.Id.Item is null || b.Id.Item is null ? a.Id.Item == b.Id.Item
        : a.DataKey is not null || b.DataKey is not null ? a.DataKey == b.DataKey
        : a.Id.Item == b.Id.Item && a.Role == b.Role && a.Name == b.Name);

    internal static (SemanticTreeNode[] Nodes, AutomationNode[] Sent, bool Cut) Tell(AutomationSnapshot ui)
    {
        AutomationNode? modal = ui.ModalView is { } id ? ui.Find(id) : null;
        var reachable = new HashSet<AutomationNode>(ReferenceEqualityComparer.Instance);
        if (modal is not null)
        {
            reachable.UnionWith(modal.DescendantsAndSelf());
            for (AutomationNode? n = modal.Parent; n is not null; n = n.Parent) reachable.Add(n);
        }
        var places = new Dictionary<AutomationNode, int>(ReferenceEqualityComparer.Instance);
        var nodes = new List<SemanticTreeNode>();
        var status = new HashSet<AutomationNode>(ReferenceEqualityComparer.Instance); // reachable also beside a modal view
        var secret = new HashSet<AutomationNode>(ReferenceEqualityComparer.Instance);
        int size = 0;
        bool cut = false;
        foreach (AutomationNode n in ui.Root.DescendantsAndSelf())
        {
            if (n.Role == AutomationRole.StatusLine || n.Parent is { } above && status.Contains(above)) status.Add(n);
            if (n.Has(AutomationStates.Password) || n.Parent is { } holder && secret.Contains(holder)) secret.Add(n);
            bool hidden = secret.Contains(n);
            // The framework hides the value of a password control and names it by its label; what such a control lists is hidden here.
            string? name = Usable(n.AssignedName), text = hidden && !n.Has(AutomationStates.Password) ? null : n.Name, key = hidden ? null : Usable(n.DataKey);
            bool cutText = text is { Length: > SemanticTree.MaximumText };
            if (cutText) text = text![..(char.IsHighSurrogate(text![SemanticTree.MaximumText - 1]) ? SemanticTree.MaximumText - 1 : SemanticTree.MaximumText)];
            string type = n.TypeName.Length > SemanticTree.MaximumText ? n.TypeName[..SemanticTree.MaximumText] : n.TypeName;
            // Six bytes is the longest a character gets in JSON; the rest of a node is below 700.
            size += 700 + 6 * ((name?.Length ?? 0) + (text?.Length ?? 0) + type.Length + (key?.Length ?? 0));
            if (nodes.Count == SemanticTree.MaximumNodes || size > SemanticTree.MaximumEstimate) { cut = true; break; }
            places[n] = nodes.Count;
            nodes.Add(new(n.Parent is null ? -1 : places[n.Parent], n.Role.ToString(), name, text, cutText, type, key, States(n.States),
                SemanticSteps.Actions.Where(a => (n.Actions & Enum.Parse<AutomationActions>(a, ignoreCase: true)) != 0).ToArray(),
                hidden ? SemanticTreeNode.Secret : n.Value is null ? SemanticTreeNode.None : SemanticTreeNode.Available,
                n.ItemIdentity == AutomationItemIdentity.None ? SemanticTreeNode.Control : Name(n.ItemIdentity),
                ui.ModalView is not null && !status.Contains(n) && !reachable.Contains(n), n.Has(AutomationStates.Truncated), Cells(n), n.ItemCount,
                n.Id.Item is null ? n.Id.View : null));
        }
        // A parent stands before what was left out below it.
        if (cut) foreach (var (n, place) in places) if (n.Children.Any(c => !places.ContainsKey(c))) nodes[place] = nodes[place] with { Partial = true };
        return ([.. nodes], [.. places.OrderBy(p => p.Value).Select(p => p.Key)], cut);

        static string? Usable(string? s) => s?.Length > SemanticTree.MaximumText ? null : s;
    }

    private static CellRect? Cells(AutomationNode n) => n.Bounds is { } b ? new(b.a.x, b.a.y, b.b.x - b.a.x, b.b.y - b.a.y) : null;

    private static SemanticResult Result(SemanticStep step, string outcome, int attempts, AutomationNode? node, string? detail = null, string completion = SemanticSteps.Settled) =>
        new(outcome, completion, attempts, outcome == step.Outcome && (completion == SemanticSteps.Settled || step.Completion == SemanticSteps.Accepted),
            detail is null ? null : Short(detail), Node(node, false, KeyOf(step)));

    private static AutomationSelector Selector(SemanticSelector s) => new()
    {
        AssignedName = s.Name, Name = s.Text, TypeName = s.Type, DataKey = s.Key, Within = s.Within is null ? null : Selector(s.Within),
        Role = s.Role is null ? null : Enum.TryParse(s.Role, out AutomationRole role) && Enum.IsDefined(role) ? role : throw new SemanticRequestException("unknown role " + s.Role),
    };

    private static string? KeyOf(SemanticStep step) => step.Target?.Key;

    // A value or a key is told only when it is the one the document gave: it may be entered or private text, or name a customer.
    private static SemanticNode? Node(AutomationNode? n, bool withValue, string? key) => n is null ? null :
        new(n.Role.ToString(), n.AssignedName, n.Name is null ? null : Short(n.Name), !withValue || n.Value is null ? null : Short(n.Value), n.TypeName, n.DataKey == key ? key : null,
            States(n.States), Cells(n));

    private static string[] States(AutomationStates states) =>
        SemanticSteps.States.Where(s => (states & Enum.Parse<AutomationStates>(s, ignoreCase: true)) != 0).ToArray();

    private static string Name(Enum status) { string s = status.ToString(); return char.ToLowerInvariant(s[0]) + s[1..]; }
    private static string Short(string text) => text.Length > 256 ? text[..256] + "..." : text;
#endif
}
