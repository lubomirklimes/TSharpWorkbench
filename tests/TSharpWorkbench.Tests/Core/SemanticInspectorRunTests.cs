using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;
using static TSharpWorkbench.Tests.Core.SemanticEditorRunTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>
/// The Semantic Inspector with a real target: elements are picked in the tree, steps are added with the keys, saved, and run (F5).
/// The target has no window here; what a person would do in it is sent to it as physical input beside the Inspector.
/// </summary>
[Collection("NonParallel")]
[Trait("Category", "Semantic")]
public sealed class SemanticInspectorRunTests
{
    private const string Sentinel = "amber lantern 73";

    private static async Task Inspecting(Func<Func<SemanticInspectorSession?>, Task> body)
    {
        SemanticInspectorSession? live = null;
        SemanticInspectorDialog.SessionFactory = context => live = new(context, "NullDriver");
        try { await body(() => live); }
        finally { SemanticInspectorDialog.SessionFactory = null; SemanticInspectorSession.WaitForClosed(); }
    }

    private static async Task<SemanticInspectorDialog> Open(WorkbenchApp app, Bridge bridge)
    {
        Press(Keys.kbCtrlK); var inspector = await Wait(bridge, () => app.DeskTop!.TopView() as SemanticInspectorDialog);
        Press(Keys.kbAltT); await Quiet(bridge, inspector); return inspector;
    }
    private static async Task Quiet(Bridge bridge, SemanticInspectorDialog inspector)
    { await Settle(bridge); await Until(bridge, () => inspector.Session is null || inspector.Ready && !inspector.Busy && inspector.VerdictText != "Checking...", 40); await bridge.Invoke(() => Assert.True(inspector.Ready, inspector.StateText + " " + inspector.Explanation)); }
    private static async Task Pick(Bridge bridge, SemanticInspectorDialog inspector, Func<SemanticTreeNode, bool> which, string selector)
    {
        await bridge.Invoke(() => { inspector.Tree.Select(Enumerable.Range(0, inspector.Tree.Nodes.Count).First(i => which(inspector.Tree.Nodes[i]))); inspector.Tree.Select(); });
        await Quiet(bridge, inspector);
        await bridge.Invoke(() => { Assert.Equal(selector, inspector.SelectorText); Assert.True(inspector.Verified, inspector.VerdictText); });
    }
    private static async Task Added(WorkbenchApp app, Bridge bridge, SemanticInspectorDialog inspector, string notice)
    {
        Press(Keys.kbAltK);
        try { await Until(bridge, () => app.DeskTop!.TopView() == inspector && !inspector.Busy && inspector.NoticeText == notice, 15); }
        catch (Exception) { await bridge.Invoke(() => Assert.Fail(inspector.NoticeText + " / " + inspector.VerdictText)); }
    }
    private static Task<Reply> ByHand(SemanticInspectorSession session, string key) => session.Target.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new("key", key));

    [SemanticTargetFact]
    public Task StepsFromTheLiveTreeRunAgainstTheRealTarget() => Inspecting(live => Session(async (app, bridge, keys, editor) =>
    {
        await bridge.Invoke(() => editor.SelectSteps(0));
        var inspector = await Open(app, bridge);
        var session = live()!; int process = session.ProcessId!.Value;
        void Same() { Assert.Same(session, live()); Assert.Same(session, inspector.Session); Assert.Equal(process, session.ProcessId); Assert.False(session.Target.HasExited); }
        SemanticTreeNode Selected() => inspector.Tree.Nodes[inspector.Tree.Selected];

        // A named control, with a text only the user can give.
        await Pick(bridge, inspector, n => n.Name == "customer", "name \"customer\"");
        await Capture(bridge, "inspector-live-control");
        Press(Keys.kbAltA); var panel = (PerformStepPanel)(await keys.Top<WorkbenchScenarioStepDialog>()).Panel;
        await keys.Choose(panel.Action, Keys.kbAltA, "setText"); Press(Keys.kbAltX); SemanticAuthoring.Type("Ada");
        await Capture(bridge, "inspector-live-action");
        await Added(app, bridge, inspector, "Action added as step 2.");
        await bridge.Invoke(() => { Same(); Assert.Equal((1, 1), editor.Selection); Assert.Equal("customer", Selected().Name); Assert.True(editor.Document.Dirty); });
        await Capture(bridge, "inspector-live-added");
        // One given up in between.
        Press(Keys.kbAltE); await keys.Top<WorkbenchScenarioStepDialog>(); Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() == inspector);
        await bridge.Invoke(() => Assert.Equal(4, editor.Document.Steps.Count));

        // An item of a provider the application shares: known by its key.
        await Pick(bridge, inspector, n => n.Text == "Mark high", "key \"high\"  within  name \"gauge\"");
        await Capture(bridge, "inspector-live-item");
        Press(Keys.kbAltA); panel = (PerformStepPanel)(await keys.Top<WorkbenchScenarioStepDialog>()).Panel;
        await bridge.Invoke(() => Assert.Equal("invoke", panel.Action.Items[panel.Action.SelectedIndex]!.ToString()));
        await Added(app, bridge, inspector, "Action added as step 3.");
        await Pick(bridge, inspector, n => n.Name == "gauge", "name \"gauge\"");
        Press(Keys.kbAltE); await keys.Top<WorkbenchScenarioStepDialog>(); Press(Keys.kbAltV); Press(Keys.kbTab); SemanticAuthoring.Type("20");
        await Capture(bridge, "inspector-live-expectation");
        await Added(app, bridge, inspector, "Expectation added as step 4.");
        // Adding did nothing in the application: neither the text nor the level that the steps are to bring about is there.
        var untouched = await session.Target.SendAsync(Protocol.Operations.Semantic, Protocol.States.Observed, semantic: new(SemanticSteps.Expect, new("customer"), Outcome: SemanticSteps.Found, Value: ""));
        Assert.True(untouched.Semantic!.Met);
        untouched = await session.Target.SendAsync(Protocol.Operations.Semantic, Protocol.States.Observed, semantic: new(SemanticSteps.Expect, new("gauge"), Outcome: SemanticSteps.Found, Value: "20"));
        Assert.False(untouched.Semantic!.Met);

        // In a dialog the person opens in the target meanwhile. What is typed there is not read. The step that opens it in the run is there already.
        await ByHand(session, "kbAltD");
        await session.Target.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new(ScenarioStep.Text, "734"));
        Press(Keys.kbAltR); await Quiet(bridge, inspector);
        await bridge.Invoke(() => { Same(); Assert.Equal("gauge", Selected().Name); Assert.Contains("Order details", inspector.StateText); Assert.DoesNotContain("734", JsonSerializer.Serialize(inspector.Tree.Nodes)); });
        await Pick(bridge, inspector, n => n.Name == "quantity", "name \"quantity\"");
        await Capture(bridge, "inspector-live-dialog");
        // An element behind the dialog can be named, and is said to be blocked.
        await Pick(bridge, inspector, n => n.Name == "load", "name \"load\"");
        await bridge.Invoke(() => Assert.Contains(SemanticInspectorDialog.Describe(Selected()), l => l.Value.StartsWith("blocked")));
        // The dialog goes while a step for it is written: that step is refused, the Inspector stays, and those before it too.
        await Pick(bridge, inspector, n => n.Name == "ok", "name \"ok\"");
        Press(Keys.kbAltA); await keys.Top<WorkbenchScenarioStepDialog>();
        await ByHand(session, "kbEsc"); await Added(app, bridge, inspector, "Nothing was added: the selector does not find the selected element.");
        await bridge.Invoke(() => { Same(); Assert.False(inspector.Verified); Assert.Equal(6, editor.Document.Steps.Count); });
        Press(Keys.kbEsc); await keys.Closed();
        // The target of the Inspector ends with it, by itself.
        await Until(bridge, () => session.Cleanup, 20); Assert.StartsWith("graceful", session.Target.StopOutcome); Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == process);
        await bridge.Invoke(() => Assert.Equal((3, 1), editor.Selection));

        // Behind the physical key of the scenario, in another target.
        await bridge.Invoke(() => editor.SelectSteps(4));
        inspector = await Open(app, bridge); Assert.NotSame(session, live());
        await ByHand(live()!, "kbAltD"); Press(Keys.kbAltR); await Quiet(bridge, inspector);
        await Pick(bridge, inspector, n => n.Name == "details-dialog", "name \"details-dialog\"");
        Press(Keys.kbAltE); await keys.Top<WorkbenchScenarioStepDialog>(); await Added(app, bridge, inspector, "Expectation added as step 6.");
        await Pick(bridge, inspector, n => n.Name == "ok", "name \"ok\"");
        Press(Keys.kbAltA); await keys.Top<WorkbenchScenarioStepDialog>(); await Added(app, bridge, inspector, "Action added as step 7.");
        Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() =>
        {
            Assert.Equal((6, 1), editor.Selection);
            Assert.Equal(["checkpoint", "perform", "perform", "expect", "key", "expect", "perform", "checkpoint"], editor.Document.Steps.Select(s => s.Kind));
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"kind":"perform","target":{"key":"high","within":{"name":"gauge"}},"action":"invoke"}"""), editor.Document.Steps[2].ToJson()), editor.Document.Steps[2].ToJson().ToJsonString());
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"kind":"key","key":"kbAltD","note":"Opens the dialog"}"""), editor.Document.Steps[4].ToJson()));
        });
        await Capture(bridge, "inspector-live-steps");
    }, "PASSED", (result, steps, run) =>
    {
        Assert.Equal(ScenarioOutcomes.Passed, result.Outcome);
        Assert.Equal(["success", "success", "found", "found", "success"], steps.Take(5).Select(Outcome));
        Assert.Equal(2, result.Checkpoints.Length);
    }, Start + """,{"kind":"key","key":"kbAltD","note":"Opens the dialog"},{"kind":"checkpoint","id":"end"}"""));

    [SemanticTargetFact]
    public Task WhatCannotBeToldApartIsNeverAdded() => Inspecting(live => Session(async (app, bridge, keys, editor) =>
    {
        var inspector = await Open(app, bridge);
        // Text entered in the target, in a field without a label, is in nothing the Inspector shows or asks.
        await live()!.Target.SendAsync(Protocol.Operations.Semantic, Protocol.States.Observed, semantic: new(SemanticSteps.Perform, new("note"), "setText", Sentinel, SemanticSteps.Success, Completion: SemanticSteps.Settled));
        Press(Keys.kbAltR); await Quiet(bridge, inspector);
        await bridge.Invoke(() =>
        {
            Assert.DoesNotContain(Sentinel, JsonSerializer.Serialize(inspector.Tree.Nodes));
            for (int i = 0; i < inspector.Tree.Nodes.Count; i++)
            {
                Assert.DoesNotContain(SemanticInspectorDialog.Describe(inspector.Tree.Nodes[i]), l => l.Value.Contains(Sentinel));
                Assert.DoesNotContain(SemanticSelectorCandidates.For(inspector.Tree.Nodes, i), s => s.ToString().Contains(Sentinel));
            }
            Assert.DoesNotContain(Rows(), r => r.Contains(Sentinel));
            inspector.Tree.Select(Enumerable.Range(0, inspector.Tree.Nodes.Count).First(i => inspector.Tree.Nodes[i].Text == "Same"));
        });
        await Quiet(bridge, inspector); await Capture(bridge, "inspector-live-ambiguous");
        await bridge.Invoke(() => { Assert.False(inspector.Verified); Assert.StartsWith("ambiguous", inspector.VerdictText); });
        Press(Keys.kbAltA); Press(Keys.kbAltE); await Settle(bridge);
        await bridge.Invoke(() => { Assert.Same(inspector, app.DeskTop!.TopView()); Assert.False(editor.Document.Dirty); });
        // The person ends the application in its own window.
        // It may be gone before its answer to this key is written. Only its end, by itself, is accepted in place of the answer.
        var ending = live()!.Target;
        try { await ending.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new("key", "kbAltX")); }
        catch (IOException) { await ending.Exited.WaitAsync(TimeSpan.FromSeconds(5)); }
        await Until(bridge, () => !inspector.Ready, 20); await bridge.Invoke(() => { Assert.Empty(inspector.Tree.Nodes); Assert.Equal("The target has ended.", inspector.StateText); });
        Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
        await keys.Expect([new("main")]);
    }, "PASSED", (result, steps, run) => Assert.Single(steps)));

    // As for a person: the application in a window of its own. The window is only opened and closed here.
    [SemanticTargetTheory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task ATargetInItsOwnWindowIsReadAndEnded(int kind)
    {
        var session = new SemanticInspectorSession(Context(Prepared!) with { ProxyBackend = WorkbenchRecorder.Backends[kind] });
        int? process;
        await using (session)
        {
            await session.StartAsync(); process = session.ProcessId;
            var tree = await session.AskAsync(new());
            int customer = Array.FindIndex(tree.Nodes!, n => n.Name == "customer");
            var proof = await session.AskAsync(new(new("customer"), tree.Capture, customer));
            Assert.Equal((SemanticSteps.Found, true, false), (proof.Outcome, proof.Same, tree.Incomplete));
        }
        Assert.True(session.Cleanup, session.Target.CleanupFailure); Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == process);
    }
    private sealed class SemanticTargetTheoryAttribute : TheoryAttribute
    {
        public SemanticTargetTheoryAttribute() { if (Prepared is null || !OperatingSystem.IsWindows()) Skip = "Needs Windows and TSWB_SEMANTIC_TARGET, a prepared SemanticTarget.exe (docs/build.md)."; }
    }

    // ── targets that cannot be inspected ──

    private static ScenarioEditorContext Context(string target, Dictionary<string, string>? environment = null) =>
        new(null, true, null, false, target, [], environment ?? [], null, "", ["80x25"], null, 0, 0, 0, null);

    private static async Task<string> Refused(ScenarioEditorContext context)
    {
        int? process;
        string reason;
        var session = new SemanticInspectorSession(context, "NullDriver");
        await using (session) { reason = (await Assert.ThrowsAnyAsync<Exception>(session.StartAsync)).Message; process = session.ProcessId; }
        Assert.True(session.Cleanup);
        if (process is { } id) Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == id);
        return reason;
    }

    [Fact]
    public async Task ATargetWithoutSemanticsIsRefusedWithItsFramework()
    {
        string log = Path.Combine(Path.GetTempPath(), "tswb-peer-" + Guid.NewGuid().ToString("N")[..10] + ".txt");
        try
        {
            string reason = await Refused(Context(TestWorkbenchHostTests.SampleTarget, new() { ["TSWB_TEST_PEER_LOG"] = log, ["TSWB_TEST_PEER_FRAMEWORK"] = "1.5.0+abc" }));
            Assert.Equal("The target has no semantic automation (TSharpVision 1.5.0); it needs TSharpVision 2.0 or later.", reason);
            // It was not even started.
            Assert.DoesNotContain(File.ReadAllLines(log), o => o is not (Protocol.Operations.Handshake or Protocol.Operations.Shutdown));
        }
        finally { File.Delete(log); }
    }

    [Fact]
    public async Task ATargetThatRunsSemanticStepsButTellsNoTreeIsToBePreparedAgain()
    {
        string log = Path.Combine(Path.GetTempPath(), "tswb-peer-" + Guid.NewGuid().ToString("N")[..10] + ".txt");
        try
        {
            string reason = await Refused(Context(TestWorkbenchHostTests.SampleTarget, new() { ["TSWB_TEST_PEER_LOG"] = log, ["TSWB_TEST_PEER_SEMANTIC"] = SemanticSteps.Feature }));
            Assert.StartsWith("The target was prepared by an older Workbench.", reason);
            Assert.DoesNotContain(File.ReadAllLines(log), o => o is not (Protocol.Operations.Handshake or Protocol.Operations.Shutdown));
        }
        finally { File.Delete(log); }
    }

    [Fact]
    public async Task ATargetThatIsNotPreparedIsRefused()
    {
        string reason = await Refused(Context(TestWorkbenchHostTests.SampleTarget));
        Assert.StartsWith("Target exited (2) before connecting;", reason); Assert.EndsWith("Use Settings > Prepare Target Copy... or Fix Original Target...", reason);
    }

    [Fact]
    public async Task AnAnswerThatIsNoTreeIsRefusedAndNotShown()
    {
        string log = Path.Combine(Path.GetTempPath(), "tswb-peer-" + Guid.NewGuid().ToString("N")[..10] + ".txt");
        try
        {
            await using var session = new SemanticInspectorSession(Context(TestWorkbenchHostTests.SampleTarget, new() { ["TSWB_TEST_PEER_LOG"] = log, ["TSWB_TEST_PEER_SEMANTIC"] = SemanticSteps.Feature + "," + SemanticTree.Feature }), "NullDriver");
            await session.StartAsync();
            Assert.Equal("Malformed semantic tree.", (await Assert.ThrowsAsync<IOException>(() => session.AskAsync(new()))).Message); // nodes without a root
            Assert.Equal("Malformed semantic tree.", (await Assert.ThrowsAsync<IOException>(() => session.AskAsync(new(new("a"), 1, 0)))).Message); // no answer to the question
        }
        finally { File.Delete(log); }
    }

    [Fact]
    public async Task ATargetThatNeverAnswersIsGivenUpAndEnded()
    {
        var limit = SemanticInspectorSession.ConnectLimit; SemanticInspectorSession.ConnectLimit = TimeSpan.FromMilliseconds(1);
        try { Assert.StartsWith("The target did not answer.", await Refused(Context(TestWorkbenchHostTests.SampleTarget))); }
        finally { SemanticInspectorSession.ConnectLimit = limit; }
    }
}
