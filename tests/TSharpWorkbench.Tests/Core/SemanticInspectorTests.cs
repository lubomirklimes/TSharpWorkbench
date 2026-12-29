using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>The Semantic Inspector with keys and mouse on every screen. A scripted session stands in for the target, so that also what a real
/// one does rarely can be shown; <see cref="SemanticInspectorRunTests"/> uses the real one.</summary>
[Collection("NonParallel")]
public sealed class SemanticInspectorTests
{
    private const string Document = """{"schema":"tsharpworkbench.scenario","version":1,"id":"inspector/ux","title":"Inspector","description":"d","backend":"proxy-logical","expectedOutcome":"passed","steps":[{"kind":"key","key":"kbF10"},{"kind":"key","key":"kbEsc","note":"second"},{"kind":"checkpoint","id":"end"}]}""";

    private static SemanticTreeNode N(int parent, string role, string? name = null, string? text = null, string states = "visible enabled", string actions = "", string? key = null,
        bool item = false, string identity = SemanticTreeNode.Exact, bool blocked = false, bool partial = false, string value = SemanticTreeNode.None, string? type = null, int view = 0, long? items = null) =>
        new(parent, role, name, text, false, type ?? "T" + role, key, states.Split(' ', StringSplitOptions.RemoveEmptyEntries), actions.Split(' ', StringSplitOptions.RemoveEmptyEntries), value,
            item ? identity : SemanticTreeNode.Control, blocked, partial, new CellRect(2, 3, 12, 1), items, item ? null : view);

    /// <summary>An application with a list, two buttons that are alike, a control with keys and a dialog that may be open.</summary>
    internal static SemanticTreeNode[] Orders(bool dialog = false)
    {
        var nodes = new List<SemanticTreeNode>
        {
            N(-1, "Application", view: 1, type: "OrdersApplication"), N(0, "MenuBar", view: 2), N(1, "MenuItem", text: "File", item: true, actions: "invoke expand"), N(0, "StatusLine", view: 3), N(0, "Desktop", view: 4),
            N(4, "Window", "main", "Orders", "visible enabled focused active", "focus", view: 5, blocked: dialog),
            N(5, "Text", "status", "Ready", view: 6, value: SemanticTreeNode.Available, blocked: dialog),
            N(5, "InputLine", "customer", "Customer", "visible enabled focused", "focus setText", view: 7, value: SemanticTreeNode.Available, blocked: dialog),
            N(5, "InputLine", null, "Password", "visible enabled password", "focus setText", view: 8, value: SemanticTreeNode.Secret, blocked: dialog),
            N(5, "ListBox", "orders", null, "visible enabled", "focus", view: 9, items: 300, partial: true, blocked: dialog),
            N(9, "ListItem", text: "Alpha", item: true, identity: "positional", actions: "select invoke", blocked: dialog), N(9, "ListItem", text: "Beta", item: true, identity: "positional", actions: "select invoke", blocked: dialog),
            N(5, "Custom", "gauge", null, view: 10, type: "SharedGauge", blocked: dialog), N(12, "ListItem", text: "Mark low", item: true, key: "low", actions: "invoke", blocked: dialog),
            N(5, "Button", "archive", "Archive", "visible", view: 11, blocked: dialog),
            N(5, "Button", null, "Same", actions: "focus invoke", view: 12, blocked: dialog), N(5, "Button", null, "Same", actions: "focus invoke", view: 13, blocked: dialog),
        };
        if (dialog)
        {
            nodes.Add(N(4, "Dialog", "details-dialog", "Order details", "visible enabled focused modal active", view: 20));
            nodes.Add(N(17, "InputLine", "quantity", "Quantity", "visible enabled focused", "focus setText", view: 21, value: SemanticTreeNode.Available));
            nodes.Add(N(17, "Button", null, "OK", "visible enabled default", "focus invoke", view: 22));
        }
        return [.. nodes];
    }

    /// <summary>Answers as told; a selector finds what <see cref="Finds"/> says.</summary>
    internal sealed class Script : IInspectorSession
    {
        internal SemanticTreeNode[] Nodes = Orders();
        internal bool Incomplete;
        internal Func<SemanticQuery, Task>? Before;
        internal Func<Task> Starting = () => Task.CompletedTask;
        internal readonly TaskCompletionSource End = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly List<SemanticQuery> Asked = [];
        internal bool Disposed;
        private SemanticTreeNode[] told = [];
        private long capture;
        public Task Ended => End.Task;
        public Task StartAsync() => Starting();
        public async Task<SemanticTree> AskAsync(SemanticQuery query)
        {
            lock (Asked) Asked.Add(query);
            if (Before is { } before) await before(query);
            if (query.Capture != 0 && query.Capture != capture) throw new IOException("Unsupported operation or invalid state: the element belongs to a tree that is no longer known");
            var wanted = query.Capture == 0 ? null : told[query.Node];
            int place = wanted is null ? -1 : Array.FindIndex(Nodes, n => n.View == wanted.View && (n.View is not null || n.Key == wanted.Key && n.Text == wanted.Text));
            if (query.Target is not { } target) { told = Nodes; return new(++capture, Nodes, Incomplete, place); }
            int[] hits = Enumerable.Range(0, Nodes.Length).Where(i => Fits(i, target)).ToArray();
            string outcome = hits.Length == 1 ? "found" : hits.Length > 1 ? "ambiguous" : Incomplete ? "incomplete" : "notFound";
            bool same = hits.Length == 1 && hits[0] == place;
            return new(capture, Outcome: outcome, Same: same, Present: place >= 0);
        }
        private bool Fits(int i, SemanticSelector s)
        {
            var n = Nodes[i];
            if (s.Name is not null && s.Name != n.Name || s.Role is not null && s.Role != n.Role || s.Text is not null && s.Text != n.Text || s.Type is not null && s.Type != n.Type || s.Key is not null && s.Key != n.Key) return false;
            if (s.Within is null) return true;
            for (int at = n.Parent; at >= 0; at = Nodes[at].Parent) if (Fits(at, s.Within)) return true;
            return false;
        }
        public ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
    }

    private static async Task Session(int width, int height, Script script, Func<WorkbenchApp, Bridge, WorkbenchScenarioEditorWindow, Task> body, string? document = null)
    {
        string root = Temp();
        SemanticInspectorDialog.SessionFactory = _ => script;
        try
        {
            await Drive(width, height, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Loaded(app, bridge, 1);
                string path = Path.Combine(root, "inspector.scenario.json"); File.WriteAllText(path, document ?? Document);
                var editor = await Wait(bridge, () => app.Project!.OpenScenarioEditor(path));
                await bridge.Invoke(() => { editor.Select(); editor.Steps.Select(); });
                await body(app, bridge, editor);
                await bridge.Invoke(() => { if (editor.owner is not null) editor.CloseApproved(); });
            });
        }
        finally { SemanticInspectorDialog.SessionFactory = null; Delete(root); }
    }

    private static Task<SemanticInspectorDialog> Open(WorkbenchApp app, Bridge bridge) { Press(Keys.kbCtrlK); return Wait(bridge, () => app.DeskTop!.TopView() as SemanticInspectorDialog); }
    private static async Task<SemanticInspectorDialog> Started(WorkbenchApp app, Bridge bridge)
    {
        var inspector = await Open(app, bridge);
        Press(Keys.kbAltT); await Quiet(bridge, inspector);
        return inspector;
    }
    // After the keys were taken: nothing is asked any more.
    private static async Task Quiet(Bridge bridge, SemanticInspectorDialog inspector)
    { await Settle(bridge); await Until(bridge, () => inspector.Ready && !inspector.Busy && inspector.VerdictText != "Checking..."); }
    private static async Task Pick(Bridge bridge, SemanticInspectorDialog inspector, Func<SemanticTreeNode, bool> which)
    {
        await bridge.Invoke(() => { int at = Enumerable.Range(0, inspector.Tree.Nodes.Count).First(i => which(inspector.Tree.Nodes[i])); inspector.Tree.Select(at); inspector.Tree.Select(); });
        Press(Keys.kbNoKey); await Quiet(bridge, inspector);
    }

    [Theory]
    [InlineData(74, 22)] [InlineData(80, 25)] [InlineData(120, 36)] [InlineData(160, 50)]
    public Task ElementsDetailsAndASelectorAreShownOnEveryScreen(int width, int height) => Session(width, height, new Script(), async (app, bridge, editor) =>
    {
        var inspector = await Open(app, bridge);
        await Capture(bridge, "inspector-start");
        await bridge.Invoke(() => { Laid(inspector, app.DeskTop!); Assert.StartsWith("Not started", inspector.StateText); });
        Press(Keys.kbAltT); await Quiet(bridge, inspector); await Capture(bridge, "inspector-selected");
        await bridge.Invoke(() =>
        {
            Laid(inspector, app.DeskTop!);
            Assert.Equal("customer", inspector.Tree.Nodes[inspector.Tree.Selected].Name); // what has the focus
            Assert.Equal("name \"customer\"", inspector.SelectorText); Assert.True(inspector.Verified); Assert.StartsWith("found: exactly", inspector.VerdictText);
        });
        // The place of an item is no identity, and the list has more items than are listed.
        await Pick(bridge, inspector, n => n.Text == "Beta");
        await bridge.Invoke(() => Assert.Equal("ListItem, text \"Beta\"  within  name \"orders\"", inspector.SelectorText));
        await Capture(bridge, "inspector-item");
        await Pick(bridge, inspector, n => n.Text == "Same");
        await bridge.Invoke(() => { Assert.StartsWith("ambiguous", inspector.VerdictText); Assert.False(inspector.Verified); });
        await Capture(bridge, "inspector-ambiguous");
        Press(Keys.kbF1); await Wait(bridge, () => app.HelpWindow); await Until(bridge, () => string.Join(" ", Rows()).Contains("Shows the elements of the running")); await Capture(bridge, "inspector-help");
        Press(Keys.kbEsc); await Until(bridge, () => app.HelpWindow == null);
        // Tab reaches everything that can be used, the way back is the same.
        await bridge.Invoke(() => inspector.Tree.Select());
        var reached = new List<TView>();
        for (int i = 0; i < 9; i++) { await bridge.Invoke(() => reached.Add(inspector.current!)); Press(Keys.kbTab); await Settle(bridge); }
        await bridge.Invoke(() => Assert.Equal(["InspectorTree", "TListBox", "~S~elector...", "~C~lose", "~R~efresh", "TInputLine"], reached.Distinct().Select(v => (v as TButton)?.Title ?? v.GetType().Name)));
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => { Assert.Same(editor, app.DeskTop!.current); Assert.False(editor.Document.Dirty); });
    });

    [Fact]
    public Task TheDialogFollowsTheScreen() => Session(120, 36, new Script { Nodes = Orders(true) }, async (app, bridge, editor) =>
    {
        var inspector = await Started(app, bridge);
        foreach (var (w, h) in new[] { (80, 25), (74, 22), (100, 30), (160, 50), (120, 36) })
        {
            await bridge.Invoke(() => ((TSharpVision.Drivers.NullDriver)TDisplay.driver!).SimulateResize((ushort)w, (ushort)h));
            await Until(bridge, () => app.size.x == w && app.size.y == h); await Settle(bridge);
            await bridge.Invoke(() => { Laid(inspector, app.DeskTop!); Assert.True(inspector.Verified); });
        }
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
    });

    private static ScenarioDocumentStep[] Steps(WorkbenchScenarioEditorWindow editor) => [.. editor.Document.Steps];

    [Theory]
    [InlineData(74, 22)] [InlineData(80, 25)] [InlineData(120, 36)]
    public Task AStepIsInsertedAfterTheSelectedOneAndNothingElseChanges(int width, int height)
    {
        var script = new Script();
        return Session(width, height, script, async (app, bridge, editor) =>
        {
            await bridge.Invoke(() => editor.SelectSteps(0));
            var before = Steps(editor).Select(s => s.ToString()).ToArray();
            var inspector = await Started(app, bridge);
            // Cancelled in the step dialog, and then in the Inspector: nothing is changed.
            Press(Keys.kbAltA); await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchScenarioStepDialog);
            await Capture(bridge, "inspector-action");
            await bridge.Invoke(() =>
            {
                var panel = (PerformStepPanel)((WorkbenchScenarioStepDialog)app.DeskTop!.TopView()!).Panel;
                Assert.Equal("name \"customer\"", panel.TargetText);
                Assert.Equal(-1, panel.Action.SelectedIndex); // a text to enter is never proposed
                Assert.Equal(["focus", "setText"], Enumerable.Range(0, panel.Action.Items.Count).Select(i => panel.Action.Items[i]!.ToString()));
            });
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() == inspector);
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
            await bridge.Invoke(() => { Assert.False(editor.Document.Dirty); Assert.Equal((0, 1), editor.Selection); Assert.Equal(before, Steps(editor).Select(s => s.ToString())); });
            await Until(bridge, () => script.Disposed);

            SemanticInspectorDialog.SessionFactory = _ => script = new();
            inspector = await Started(app, bridge);
            await Pick(bridge, inspector, n => n.Key == "low");
            Press(Keys.kbAltE); await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchScenarioStepDialog);
            await Capture(bridge, "inspector-expectation");
            Press(Keys.kbAltK); await Until(bridge, () => inspector.NoticeText == "Expectation added as step 2.");
            // The Inspector goes on as it was, with the same target; the step is in the document already, and not saved.
            await bridge.Invoke(() =>
            {
                Assert.Same(inspector, app.DeskTop!.TopView()); Assert.Same(inspector.Tree, inspector.current); Assert.Same(script, inspector.Session); Assert.False(script.Disposed);
                Assert.True(inspector.Verified); Assert.Equal("low", inspector.Tree.Nodes[inspector.Tree.Selected].Key); Assert.True(editor.Document.Dirty); Assert.Equal(4, editor.Document.Steps.Count);
                Laid(inspector, app.DeskTop!);
            });
            await Capture(bridge, "inspector-added");
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog); await Until(bridge, () => script.Disposed);
            await bridge.Invoke(() =>
            {
                Assert.Same(editor, app.DeskTop!.current); Assert.True(editor.Document.Dirty); Assert.Equal((1, 1), editor.Selection);
                var after = Steps(editor).Select(s => s.ToString()).ToArray();
                Assert.Equal(before, after.Where((_, i) => i != 1));
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"kind":"expect","target":{"key":"low","within":{"name":"gauge"}}}"""), editor.Document.Steps[1].ToJson()), editor.Document.Steps[1].ToJson().ToJsonString());
            });
        });
    }

    private static async Task Step(WorkbenchApp app, Bridge bridge, SemanticInspectorDialog inspector, ushort key, ushort end, string notice)
    {
        Press(key); await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchScenarioStepDialog); await Settle(bridge);
        Press(end); await Until(bridge, () => app.DeskTop!.TopView() == inspector && !inspector.Busy && inspector.NoticeText == notice);
    }

    [Fact]
    public Task StepsFollowEachOtherWhileTheTreeStaysAsItIs()
    {
        var script = new Script(); int started = 0;
        script.Starting = () => { started++; return Task.CompletedTask; };
        return Session(100, 30, script, async (app, bridge, editor) =>
        {
            var before = Steps(editor).Select(s => s.ToString()).ToArray();
            await bridge.Invoke(() => editor.SelectSteps(0, 2)); // behind the selected steps
            var inspector = await Started(app, bridge);
            // A branch that is closed and a filter stay, and the place in the list.
            await bridge.Invoke(() => inspector.Tree.Select(9)); Press(Keys.kbRight); await Quiet(bridge, inspector);
            await Pick(bridge, inspector, n => n.Key == "low");
            (int[] Shown, int Top, int Selected) View() => ([.. inspector.Tree.Shown], inspector.Tree.topItem, inspector.Tree.Selected);
            (int[] Shown, int Top, int Selected) view = default; await bridge.Invoke(() => view = View());
            await Step(app, bridge, inspector, Keys.kbAltA, Keys.kbAltK, "Action added as step 3.");
            await Step(app, bridge, inspector, Keys.kbAltE, Keys.kbEsc, "");
            await bridge.Invoke(() => Assert.Equal(4, editor.Document.Steps.Count));
            await Step(app, bridge, inspector, Keys.kbAltE, Keys.kbAltK, "Expectation added as step 4.");
            await bridge.Invoke(() => { var now = View(); Assert.Equal(view.Shown, now.Shown); Assert.Equal((view.Top, view.Selected), (now.Top, now.Selected)); });
            Press(Keys.kbAltF); foreach (char c in "customer") SemanticAuthoring.Press(c); await Quiet(bridge, inspector);
            await Pick(bridge, inspector, n => n.Name == "customer");
            await Step(app, bridge, inspector, Keys.kbAltE, Keys.kbAltK, "Expectation added as step 5.");
            await bridge.Invoke(() => { Assert.Equal("customer", inspector.FilterField.Data); Assert.Equal("customer", inspector.Tree.Nodes[inspector.Tree.Selected].Name); });
            // Start again does nothing, help and its end change nothing; a new tree keeps the element.
            await bridge.Invoke(() => TEventQueue.Enqueue(new TEvent { What = Events.evCommand, message = { command = SemanticInspectorDialog.StartTarget } }));
            Press(Keys.kbF1); await Wait(bridge, () => app.HelpWindow); Press(Keys.kbEsc); await Until(bridge, () => app.HelpWindow == null);
            Press(Keys.kbAltR); await Quiet(bridge, inspector);
            await Step(app, bridge, inspector, Keys.kbAltE, Keys.kbAltK, "Expectation added as step 6.");
            await bridge.Invoke(() => { Assert.Equal(1, started); Assert.Same(script, inspector.Session); Assert.True(editor.Document.Dirty); });
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog); await Until(bridge, () => script.Disposed);
            await bridge.Invoke(() =>
            {
                Assert.Equal((5, 1), editor.Selection); Assert.True(editor.Document.Dirty);
                Assert.Equal(["key", "key", "perform", "expect", "expect", "expect", "checkpoint"], editor.Document.Steps.Select(s => s.Kind));
                Assert.Equal(before, Steps(editor).Where((_, i) => i is < 2 or 6).Select(s => s.ToString()));
            });
        });
    }

    [Fact]
    public Task ATargetThatEndsLosesNoStepAndTheNextOneGoesOn()
    {
        Script first = new(), second = new();
        return Session(80, 25, first, async (app, bridge, editor) =>
        {
            await bridge.Invoke(() => editor.SelectSteps(0));
            var inspector = await Started(app, bridge);
            await Step(app, bridge, inspector, Keys.kbAltE, Keys.kbAltK, "Expectation added as step 2.");
            // It ends while the next step is being written.
            Press(Keys.kbAltE); await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchScenarioStepDialog);
            first.End.SetResult(); await Until(bridge, () => !inspector.Ready);
            Press(Keys.kbAltK); await Until(bridge, () => app.DeskTop!.TopView() == inspector);
            await bridge.Invoke(() => { Assert.Equal("The step was not added. Start target opens it again.", inspector.Explanation); Assert.Equal(4, editor.Document.Steps.Count); });
            await Capture(bridge, "inspector-ended-while-writing");
            // Nothing can be added until it is started again.
            Press(Keys.kbAltA); Press(Keys.kbAltE); await Settle(bridge); await bridge.Invoke(() => Assert.Same(inspector, app.DeskTop!.TopView()));
            SemanticInspectorDialog.SessionFactory = _ => second;
            Press(Keys.kbAltT); await Quiet(bridge, inspector);
            await Step(app, bridge, inspector, Keys.kbAltE, Keys.kbAltK, "Expectation added as step 3.");
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog); await Until(bridge, () => first.Disposed && second.Disposed);
            await bridge.Invoke(() => { Assert.Equal((2, 1), editor.Selection); Assert.Equal(["key", "expect", "expect", "key", "checkpoint"], editor.Document.Steps.Select(s => s.Kind)); });
        });
    }

    [Fact]
    public Task WhatChangedMeanwhileIsNeverInserted()
    {
        var script = new Script { Nodes = Orders(true) };
        return Session(100, 30, script, async (app, bridge, editor) =>
        {
            var inspector = await Started(app, bridge);
            await bridge.Invoke(() => { Assert.Equal("quantity", inspector.Tree.Nodes[inspector.Tree.Selected].Name); Assert.Contains("Order details", inspector.StateText); });
            await Capture(bridge, "inspector-dialog");
            // Gone before the button is pressed.
            script.Nodes = Orders();
            Press(Keys.kbAltE); await Until(bridge, () => inspector.NoticeText.StartsWith("Nothing was added"));
            await bridge.Invoke(() => { Assert.Same(inspector, app.DeskTop!.TopView()); Assert.False(inspector.Verified); Assert.Contains("gone", inspector.VerdictText); });
            await Capture(bridge, "inspector-gone");
            // Read again: the selection is lost, and said to be.
            Press(Keys.kbAltR); await Quiet(bridge, inspector);
            await bridge.Invoke(() => { Assert.Contains("gone", inspector.NoticeText); Assert.True(inspector.Verified); });
            // Gone while the step is being written.
            script.Nodes = Orders(true); Press(Keys.kbAltR); await Quiet(bridge, inspector);
            await Pick(bridge, inspector, n => n.Name == "quantity");
            Press(Keys.kbAltE); await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchScenarioStepDialog);
            script.Nodes = Orders();
            Press(Keys.kbAltK); await Until(bridge, () => inspector.NoticeText.StartsWith("Nothing was added"));
            // Another element with the same name instead of the selected one.
            script.Nodes = Orders(true); Press(Keys.kbAltR); await Quiet(bridge, inspector);
            await Pick(bridge, inspector, n => n.Name == "quantity");
            script.Nodes = [.. Orders(true).Select(n => n.Name == "quantity" ? n with { View = 99 } : n)];
            Press(Keys.kbAltA); await Until(bridge, () => inspector.NoticeText.StartsWith("Nothing was added"));
            await bridge.Invoke(() => { Assert.False(inspector.Verified); Assert.False(editor.Document.Dirty); });
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        });
    }

    [Fact]
    public Task ASelectorOfTheUserIsCheckedAsWell() => Session(100, 30, new Script(), async (app, bridge, editor) =>
    {
        var inspector = await Started(app, bridge);
        async Task Name(string name)
        {
            Press(Keys.kbAltS); var dialog = await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchSelectorDialog);
            await bridge.Invoke(() => { dialog.NameField.SetData(name); dialog.NameField.Select(); });
            Press(Keys.kbEnter); await Until(bridge, () => app.DeskTop!.TopView() == inspector); await Quiet(bridge, inspector);
        }
        await Name("archive");
        await bridge.Invoke(() => { Assert.False(inspector.Verified); Assert.Contains("another element", inspector.VerdictText); });
        await Capture(bridge, "inspector-other-element");
        Press(Keys.kbAltE); await Settle(bridge); await bridge.Invoke(() => Assert.Same(inspector, app.DeskTop!.TopView()));
        await Name("nowhere"); await bridge.Invoke(() => Assert.StartsWith("notFound", inspector.VerdictText));
        await Name("customer"); await bridge.Invoke(() => Assert.True(inspector.Verified));
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
    });

    [Fact]
    public Task AnIncompleteTreeIsNotTakenForAnAnswer() => Session(80, 25, new Script { Incomplete = true, Nodes = Orders() }, async (app, bridge, editor) =>
    {
        var inspector = await Started(app, bridge);
        await bridge.Invoke(() => Assert.StartsWith("Incomplete", inspector.StateText));
        Press(Keys.kbAltS); var dialog = await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchSelectorDialog);
        await bridge.Invoke(() => { dialog.NameField.SetData("missing"); dialog.NameField.Select(); });
        Press(Keys.kbEnter); await Until(bridge, () => app.DeskTop!.TopView() == inspector); await Quiet(bridge, inspector);
        await bridge.Invoke(() => { Assert.StartsWith("incomplete", inspector.VerdictText); Assert.False(inspector.Verified); });
        await Capture(bridge, "inspector-incomplete");
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
    });

    [Fact]
    public Task ABusyTargetKeepsTheTreeButNoProof()
    {
        var script = new Script();
        return Session(80, 25, script, async (app, bridge, editor) =>
        {
            var inspector = await Started(app, bridge);
            script.Before = _ => throw new TargetBusyException("The application is busy and did not answer in time.");
            Press(Keys.kbAltR); await Until(bridge, () => inspector.StateText.StartsWith("Not read again"));
            await bridge.Invoke(() => { Assert.False(inspector.Verified); Assert.True(inspector.Ready); Assert.Contains("busy", inspector.NoticeText); Assert.NotEmpty(inspector.Tree.Nodes); });
            await Capture(bridge, "inspector-busy");
            script.Before = null;
            Press(Keys.kbAltR); await Quiet(bridge, inspector); await bridge.Invoke(() => Assert.True(inspector.Verified));
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        });
    }

    [Fact]
    public Task AnEndedTargetTakesItsTreeWithItAndCanBeStartedAgain()
    {
        var script = new Script();
        return Session(80, 25, script, async (app, bridge, editor) =>
        {
            var inspector = await Started(app, bridge);
            script.End.SetResult();
            await Until(bridge, () => !inspector.Ready);
            await bridge.Invoke(() => { Assert.Empty(inspector.Tree.Nodes); Assert.False(inspector.Verified); Assert.Equal("The target has ended.", inspector.StateText); Assert.Null(inspector.Session); });
            await Until(bridge, () => script.Disposed); await Capture(bridge, "inspector-ended");
            SemanticInspectorDialog.SessionFactory = _ => new Script { Starting = () => throw new IOException("The target was prepared by an older Workbench. Use Settings > Prepare Target Copy... or Fix Original Target...") };
            Press(Keys.kbAltT); await Until(bridge, () => inspector.StateText == "Not connected.");
            await bridge.Invoke(() => Assert.Contains("older Workbench", inspector.Explanation)); await Capture(bridge, "inspector-unsupported");
            SemanticInspectorDialog.SessionFactory = _ => new Script();
            Press(Keys.kbAltT); await Quiet(bridge, inspector); await bridge.Invoke(() => Assert.True(inspector.Verified));
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        });
    }

    [Fact]
    public Task ALateAnswerIsNotTakenForAnother()
    {
        var script = new Script(); var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return Session(100, 30, script, async (app, bridge, editor) =>
        {
            var inspector = await Started(app, bridge);
            // The answer about one element arrives when another one is selected.
            int archive = 14;
            script.Before = q => q.Target?.Name == "customer" ? hold.Task : Task.CompletedTask;
            await bridge.Invoke(() => inspector.Tree.Select(archive)); Press(Keys.kbNoKey); await Quiet(bridge, inspector);
            await bridge.Invoke(() => inspector.Tree.Select(7)); Press(Keys.kbNoKey); await Until(bridge, () => inspector.VerdictText == "Checking...");
            Press(Keys.kbAltA); await Settle(bridge); await bridge.Invoke(() => { Assert.Same(inspector, app.DeskTop!.TopView()); Assert.False(inspector.Verified); });
            await bridge.Invoke(() => inspector.Tree.Select(archive)); Press(Keys.kbNoKey); await Quiet(bridge, inspector);
            hold.SetResult(); await Settle(bridge);
            await bridge.Invoke(() => { Assert.Equal("name \"archive\"", inspector.SelectorText); Assert.True(inspector.Verified); });
            // Closed while the target has not answered: at once, and the session goes too.
            var never = new TaskCompletionSource(); script.Before = _ => never.Task;
            Press(Keys.kbAltR); await Until(bridge, () => inspector.StateText == "Reading...");
            Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog, 3);
            await Until(bridge, () => script.Disposed); never.SetResult(); await Settle(bridge);
            await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
        });
    }

    [Fact]
    public Task TheFilterShowsWhatTheMatchesAreIn() => Session(100, 30, new Script(), async (app, bridge, editor) =>
    {
        var inspector = await Started(app, bridge);
        Press(Keys.kbAltF); foreach (char c in "low") SemanticAuthoring.Press(c); await Quiet(bridge, inspector);
        await bridge.Invoke(() =>
        {
            Assert.Equal(["Application", "Desktop", "Window", "Custom", "ListItem"], inspector.Tree.Shown.Select(i => inspector.Tree.Nodes[i].Role));
            Assert.Equal("low", inspector.Tree.Nodes[inspector.Tree.Selected].Key); Assert.True(inspector.Verified);
            Assert.Equal(0, inspector.Tree.topItem); // all of it is in sight
        });
        await Capture(bridge, "inspector-filter");
        for (int i = 0; i < 3; i++) Press(Keys.kbBack); await Quiet(bridge, inspector);
        await bridge.Invoke(() => Assert.Equal("low", inspector.Tree.Nodes[inspector.Tree.Selected].Key)); // stays selected, and in sight
        // Branches: left closes and goes up, right opens and goes down.
        await bridge.Invoke(() => inspector.Tree.Select());
        Press(Keys.kbLeft); await Settle(bridge); await bridge.Invoke(() => Assert.Equal("gauge", inspector.Tree.Nodes[inspector.Tree.Selected].Name));
        Press(Keys.kbLeft); await Settle(bridge); await bridge.Invoke(() => Assert.DoesNotContain(13, inspector.Tree.Shown));
        Press(Keys.kbRight); Press(Keys.kbRight); await Settle(bridge); await bridge.Invoke(() => Assert.Equal("low", inspector.Tree.Nodes[inspector.Tree.Selected].Key));
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
    });

    [Fact]
    public Task TheMouseSelectsAndPresses() => Session(100, 30, new Script(), async (app, bridge, editor) =>
    {
        async Task Click(Func<(TView View, int X, int Y)> at)
        {
            await bridge.Invoke(() =>
            {
                var (view, x, y) = at(); var ev = new TEvent { What = Events.evMouseDown };
                ev.mouse.buttons = 1; ev.mouse.where = view.MakeGlobal(new(x, y)); TEventQueue.Enqueue(ev);
                var up = new TEvent { What = Events.evMouseUp }; up.mouse.where = ev.mouse.where; TEventQueue.Enqueue(up);
            });
            await Settle(bridge);
        }
        SemanticInspectorDialog inspector = null!;
        await Click(() => (Children(editor).OfType<TButton>().Single(b => b.Title!.StartsWith("Semantic Inspector")), 3, 0));
        inspector = await Wait(bridge, () => app.DeskTop!.TopView() as SemanticInspectorDialog);
        (TView, int, int) Button(string title) => (Children(inspector).OfType<TButton>().Single(b => b.Title == title && b.GetState(Views.sfVisible)), 3, 0);
        await Click(() => Button("S~t~art target")); await Quiet(bridge, inspector);
        await Click(() => (inspector.Tree, 14, inspector.Tree.Shown.ToList().IndexOf(6) - inspector.Tree.topItem)); await Quiet(bridge, inspector);
        await bridge.Invoke(() => Assert.Equal("name \"status\"", inspector.SelectorText));
        await Click(() => Button("Add ~E~xpectation...")); await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchScenarioStepDialog);
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() == inspector);
        await Click(() => Button("~C~lose")); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
    });

    [Fact]
    public Task WithoutBlackBoxModeOnlyAReasonIsGiven()
    {
        var script = new Script();
        return Session(100, 30, script, async (app, bridge, editor) =>
        {
            Press(Keys.kbCtrlK); await Settle(bridge);
            await bridge.Invoke(() =>
            {
                Assert.IsNotType<SemanticInspectorDialog>(app.DeskTop!.TopView(), false);
                Assert.Contains(app.Notifications.History, n => n.Message.StartsWith("Semantic Inspector: Semantic steps need Black-Box Mode")); Assert.Empty(script.Asked);
            });
        }, """{"schema":"tsharpworkbench.scenario","version":1,"id":"white/ux","title":"White","description":"d","fixture":"menu/about","expectedOutcome":"passed","steps":[{"kind":"key","key":"kbF10"},{"kind":"checkpoint","id":"end"}]}""");
    }

    // ── proposals ──

    private static string[] Proposed(SemanticTreeNode[] nodes, int at) => [.. SemanticSelectorCandidates.For(nodes, at).Select(s => SemanticText.Target(SemanticSelectorCandidates.ToJson(s)))];

    [Fact]
    public void ProposalsGoFromTheMostLastingToTheLeast()
    {
        var nodes = Orders(true);
        Assert.Equal("name \"customer\"", Proposed(nodes, 7)[0]);
        Assert.Equal(["key \"low\"  within  name \"gauge\""], Proposed(nodes, 13).Take(1));
        Assert.Equal("Button, text \"OK\"  within  name \"details-dialog\"", Proposed(nodes, 19)[0]);
        Assert.Equal("InputLine, text \"Password\"  within  name \"main\"", Proposed(nodes, 8)[0]);
        Assert.All(nodes.Select((_, i) => i), i => Assert.InRange(Proposed(nodes, i).Length, 1, SemanticSelectorCandidates.Maximum));
        // A text that was cut, or that no selector may hold, is never used.
        Assert.DoesNotContain(Proposed([.. nodes.Select((n, i) => i == 19 ? n with { TextCut = true } : n)], 19), s => s.Contains("OK"));
        Assert.DoesNotContain(Proposed([.. nodes.Select((n, i) => i == 11 ? n with { Text = " " } : n)], 11), s => s.Contains("text"));
        // What a selector says survives the way through the document.
        foreach (var s in SemanticSelectorCandidates.For(nodes, 13)) Assert.Equal(s, SemanticSelectorCandidates.FromJson(SemanticSelectorCandidates.ToJson(s)));
    }

    [Fact]
    public void AnAnswerThatIsNoneIsRefused()
    {
        var tree = new SemanticQuery(); var check = new SemanticQuery(new("customer"), 1, 7);
        var good = new SemanticTree(1, Orders());
        Assert.Same(good, SemanticTree.Checked(tree, good));
        void Bad(SemanticQuery q, SemanticTree? a) => Assert.Throws<IOException>(() => SemanticTree.Checked(q, a));
        Bad(tree, null); Bad(tree, new(1)); Bad(tree, new(1, [])); Bad(tree, good with { Capture = 0 }); Bad(tree, good with { Node = 99 });
        void Node(Func<SemanticTreeNode, SemanticTreeNode> change) => Bad(tree, new(1, [.. Orders().Select((n, i) => i == 3 ? change(n) : n)]));
        Node(n => n with { Parent = 3 }); Node(n => n with { Parent = -1 }); Node(n => n with { Role = "Robot" }); Node(n => n with { States = ["glowing"] }); Node(n => n with { States = null! });
        Node(n => n with { Actions = ["explode"] }); Node(n => n with { Text = new('x', 257) }); Node(n => n with { Value = "42" }); Node(n => n with { Identity = "maybe" }); Node(_ => null!);
        Bad(tree, new(1, [.. Enumerable.Repeat(Orders()[0], 1), .. Enumerable.Repeat(Orders()[1], SemanticTree.MaximumNodes)]));
        Bad(check, new(1)); Bad(check, new(2, Outcome: "found")); Bad(check, new(1, Outcome: "lucky")); Bad(check, new(1, Outcome: "ambiguous", Same: true, Present: true)); Bad(check, new(1, Outcome: "found", Same: true));
        Assert.NotNull(SemanticQuery.Problem(new(new("a")))); Assert.NotNull(SemanticQuery.Problem(new(new(), 1, 1))); Assert.NotNull(SemanticQuery.Problem(new(null, 1, -1))); Assert.Null(SemanticQuery.Problem(check));
    }

    // Whole captions, own keys, nothing outside or on top of something else.
    private static void Laid(SemanticInspectorDialog dialog, TDeskTop desktop)
    {
        string at = $"{dialog.size.x}x{dialog.size.y} on {desktop.size.x}x{desktop.size.y}: ";
        Assert.True(dialog.origin.x >= 0 && dialog.origin.y >= 0 && dialog.origin.x + dialog.size.x <= desktop.size.x && dialog.origin.y + dialog.size.y <= desktop.size.y, at + "not inside the desktop");
        var views = Children(dialog).Where(v => v is not TFrame && v.GetState(Views.sfVisible) && v.size.x > 0 && v.size.y > 0).ToArray();
        string[] rows = Rows();
        foreach (var button in views.OfType<TButton>())
        {
            string caption = button.Title!.Replace("~", ""); var p = button.MakeGlobal(new(0, 0));
            Assert.True(rows[p.y].Substring(p.x, button.size.x).Contains(caption), at + caption);
        }
        string[] captions = [.. views.OfType<TButton>().Select(b => b.Title!), "E~l~ements", "~F~ilter", "~D~etails"];
        Assert.Equal(captions.Length, captions.Select(c => char.ToUpperInvariant(c[c.IndexOf('~') + 1])).Distinct().Count());
        foreach (var a in views)
        {
            Assert.True(a.origin.x >= 1 && a.origin.y >= 2 && a.origin.x + a.size.x < dialog.size.x && a.origin.y + a.size.y < dialog.size.y, at + a.GetType().Name + " touches the frame or the row below the title");
            foreach (var b in views.Where(b => b != a))
                Assert.False(a.origin.x < b.origin.x + b.size.x && b.origin.x < a.origin.x + a.size.x && a.origin.y < b.origin.y + b.size.y && b.origin.y < a.origin.y + a.size.y, at + $"{a.GetType().Name} covers {b.GetType().Name}");
        }
        Assert.True(dialog.Tree.size.y >= 5, at + "no room for the tree");
    }
}
