using System.Text;
using TSharpVision;
using TSharpVision.Drivers;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Proxy.Tests;

/// <summary>The steps clipboard, dropFiles and restart: their rules, the isolated clipboard, and real runs of SemanticTarget.</summary>
public sealed class SessionStepTests
{
    private sealed class LiveFact : FactAttribute
    {
        public LiveFact() { if (Target is null) Skip = "Set TSWB_SEMANTIC_TARGET to a prepared SemanticTarget.exe built with TSharpVision 2.0 (docs/build.md)."; }
    }
    private static string? Target => Environment.GetEnvironmentVariable("TSWB_SEMANTIC_TARGET");
    private static string Results => Environment.GetEnvironmentVariable("TSWB_PROXY_RESULTS") ?? Path.Combine(Path.GetTempPath(), "tswb-session-steps");

    private static ExternalScenarioFile Load(string steps, string backend = "\"backend\":\"proxy-logical\"") => ExternalScenarios.LoadFromBytes(Path.Combine(Path.GetTempPath(), "s.json"), Encoding.UTF8.GetBytes(
        $$"""{"schema":"tsharpworkbench.scenario","version":1,"id":"session/test","title":"t","description":"d",{{backend}},"expectedOutcome":"passed","steps":[{{steps}},{"kind":"checkpoint","id":"end"}]}"""));

    private static async Task<(ScenarioResult Result, string Root)> Run(string steps, CancellationToken token = default)
    {
        var batch = await new ScenarioRunner().RunAsync(Target!, ExternalScenarios.Merge([], [Load(steps)]), new RunOptions(Results, ["80x25"], OperationMilliseconds: 5000), null, token);
        return (Assert.Single(batch.Results), batch.RunRoot);
    }
    private const string Customer = """{"kind":"perform","action":"focus","target":{"name":"customer"}}""";
    private static string Key(string name) => "{\"kind\":\"key\",\"key\":\"" + name + "\"}";

    [Theory]
    [InlineData("""{"kind":"clipboard","action":"set","text":"Příliš\nžluťoučký 🐎\tkůň"}""")]
    [InlineData("""{"kind":"clipboard","action":"expect","text":""}""")]
    [InlineData("""{"kind":"clipboard","action":"clear"}""")]
    [InlineData("""{"kind":"clipboard","action":"disable","note":"n"}""")]
    [InlineData("""{"kind":"dropFiles","files":["a.txt","ž b.png"],"x":0,"y":24}""")]
    [InlineData("""{"kind":"restart"}""")]
    public void WellFormedStepsAreAccepted(string step) => Assert.NotNull(Load(step).Scenario.Steps[0].Session);

    [Theory]
    [InlineData("""{"kind":"clipboard","action":"set"}""", "require it")]
    [InlineData("""{"kind":"clipboard","action":"clear","text":"x"}""", "belongs to set")]
    [InlineData("""{"kind":"clipboard","action":"paste"}""", "action must be")]
    [InlineData("""{"kind":"clipboard","action":"set","text":"a\r\nb"}""", "carriage")]
    [InlineData("""{"kind":"clipboard","action":"set","text":"\ud83d"}""", "")]
    [InlineData("""{"kind":"dropFiles","files":[],"x":1,"y":1}""", "1 to 16")]
    [InlineData("""{"kind":"dropFiles","files":["../secret.txt"],"x":1,"y":1}""", "without a folder")]
    [InlineData("""{"kind":"dropFiles","files":["C:\\secret.txt"],"x":1,"y":1}""", "without a folder")]
    [InlineData("""{"kind":"dropFiles","files":[".."],"x":1,"y":1}""", "without a folder")]
    [InlineData("""{"kind":"dropFiles","files":["nul.txt"],"x":1,"y":1}""", "every system")]
    [InlineData("""{"kind":"dropFiles","files":["a.txt","A.TXT"],"x":1,"y":1}""", "same name")]
    [InlineData("""{"kind":"dropFiles","files":["a.txt"],"x":1}""", "")]
    [InlineData("""{"kind":"dropFiles","files":["a.txt"],"x":-1,"y":1}""", "'x'")]
    [InlineData("""{"kind":"restart","text":"x"}""", "")]
    [InlineData("""{"kind":"restart"},{"kind":"restart"},{"kind":"restart"},{"kind":"restart"},{"kind":"restart"}""", "")]
    public void MalformedStepsAreRefusedBeforeAnythingRuns(string step, string reason) =>
        Assert.Contains(reason, Assert.Throws<ExternalScenarioException>(() => Load(step)).Message);

    [Fact]
    public void StepsNeedTheProxyAndStayInsideTheScreen()
    {
        Assert.Contains("proxy-logical", Assert.Throws<ExternalScenarioException>(() => Load("""{"kind":"restart"}""", "\"fixture\":\"f/x\"")).Message);
        var outside = ExternalScenarios.Merge([], [Load("""{"kind":"dropFiles","files":["a.txt"],"x":80,"y":1}""")]).Single();
        Assert.Contains("outside 80x25", Assert.Throws<ExternalScenarioException>(() => ExternalScenarios.ValidateExecution(outside, "80x25")).Message);
        // The wire takes no restart, which is the controller's work, and nothing malformed.
        Request Ask(SessionStep s) => new(Protocol.Version, Protocol.Schema, "i", "1", "s", Protocol.Operations.Session, Session: s);
        Assert.True(Protocol.Authenticate(Ask(new(SessionSteps.Clipboard, SessionSteps.Clear)), "i", "s"));
        Assert.False(Protocol.Authenticate(Ask(new(SessionSteps.Restart)), "i", "s"));
        Assert.False(Protocol.Authenticate(Ask(new(SessionSteps.DropFiles, Files: ["../a"], X: 1, Y: 1)), "i", "s"));
    }

    [Fact]
    public async Task ClipboardStepsAreRefusedWithTheNativeClipboard()
    {
        var scenario = ExternalScenarios.Merge([], [Load("""{"kind":"clipboard","action":"clear"}""")]);
        var refused = await Assert.ThrowsAsync<ArgumentException>(() => new ScenarioRunner().RunAsync("none.exe", scenario, new RunOptions(Results) { NativeClipboard = true }));
        Assert.Contains("only the isolated clipboard", refused.Message);
    }

    [Fact]
    public void IsolatedClipboardKeepsToItselfAndNeverTellsItsText()
    {
        var before = ClipboardService.Current;
        try
        {
            ClipboardService.Reset();
            var own = IsolatedClipboard.Install()!;
            Assert.Same(own, ClipboardService.Current);
            Assert.True(own.IsAvailable); Assert.Null(own.GetText()); Assert.False(own.TryGetText(out string none)); Assert.Equal("", none);
            Assert.True(own.Execute(new(SessionSteps.Clipboard, SessionSteps.Expect, "")).Met);
            Assert.True(own.SetText("top\r\nsecret ž")); Assert.Equal("top\nsecret ž", own.GetText());
            Assert.True(own.Execute(new(SessionSteps.Clipboard, SessionSteps.Expect, "top\nsecret ž")).Met);
            var different = own.Execute(new(SessionSteps.Clipboard, SessionSteps.Expect, "top\nother"));
            Assert.Equal(SessionSteps.Different, different.Outcome);
            Assert.Contains("12 characters in 2 lines", different.Detail); Assert.Contains("at character 5", different.Detail);
            Assert.DoesNotContain("secret", different.Detail); Assert.DoesNotContain("other", different.Detail);
            Assert.True(own.Execute(new(SessionSteps.Clipboard, SessionSteps.Disable)).Met);
            Assert.False(own.IsAvailable); Assert.False(own.SetText("x")); Assert.Null(own.GetText());
            Assert.Equal(SessionSteps.Unavailable, own.Execute(new(SessionSteps.Clipboard, SessionSteps.Expect, "")).Outcome);
            Assert.True(own.Execute(new(SessionSteps.Clipboard, SessionSteps.Set, "back")).Met); Assert.Equal("back", own.GetText());
            Assert.Null(new IsolatedClipboard().GetText()); // another session starts empty

            // A service of the application stays, and the steps say that they cannot see it.
            var chosen = new IsolatedClipboard(); ClipboardService.Current = chosen;
            Assert.Null(IsolatedClipboard.Install()); Assert.Same(chosen, ClipboardService.Current);
            Assert.Contains("of its own", own.Execute(new(SessionSteps.Clipboard, SessionSteps.Clear)).Detail);
            own.Remove(); Assert.Same(chosen, ClipboardService.Current);
            chosen.Remove(); Assert.NotSame(chosen, ClipboardService.Current);
        }
        finally { ClipboardService.Current = before; }
    }

    [Fact]
    public void DropsAreNotOfferedUnlessTheSessionAsksForThem()
    {
        using var proxy = WorkbenchProxyDriver.Wrap(new NullDriver());
        Assert.False(proxy.SimulatesDrops); Assert.Null((object)proxy as IFileDropDriver);
        Assert.Equal(SessionSteps.Unavailable, proxy.Drop(new(SessionSteps.DropFiles, Files: ["a"], X: 1, Y: 1)).Outcome);
    }

    [LiveFact]
    public async Task CopyAndPasteUseTheIsolatedClipboardAndTheTextStaysOutOfTheRun()
    {
        var (result, root) = await Run($$$"""
            {"kind":"clipboard","action":"expect","text":""},
            {"kind":"clipboard","action":"set","text":"Žofie hunter2"},
            {{{Customer}}},{{{Key("kbCtrlV")}}},
            {"kind":"expect","target":{"name":"customer"},"value":"Žofie hunter2"},
            {{{Key("kbEnd")}}},{"kind":"text","text":"!"},{{{Key("kbHome")}}},
            {"kind":"modifiers","modifier":"shift","state":"down"},{{{Key("kbEnd")}}},{"kind":"modifiers","modifier":"shift","state":"up"},{{{Key("kbCtrlC")}}},
            {"kind":"clipboard","action":"expect","text":"Žofie hunter2!"}
            """);
        Assert.True(result.Outcome == ScenarioOutcomes.Passed, result.Reason);
        // The value of the expect step is the document's own and stays; what the clipboard steps hold does not.
        string run = File.ReadAllText(Path.Combine(root, "run.json"));
        Assert.DoesNotContain("\"text\": \"Žofie", run); Assert.DoesNotContain("hunter2!", run);

        // The next scenario starts empty, and a failure names no text.
        (result, _) = await Run("""{"kind":"clipboard","action":"expect","text":"Žofie hunter2!"}""");
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("holds no text", result.Reason); Assert.DoesNotContain("hunter2", result.Reason);
    }

    [LiveFact]
    public async Task DisabledClipboardPastesNothing()
    {
        var (result, _) = await Run($$$"""
            {"kind":"clipboard","action":"set","text":"abc"},{"kind":"clipboard","action":"disable"},{{{Customer}}},{{{Key("kbCtrlV")}}},
            {"kind":"expect","target":{"name":"customer"},"value":""}
            """);
        Assert.True(result.Outcome == ScenarioOutcomes.Passed, result.Reason);
    }

    [LiveFact]
    public async Task DroppedFilesReachTheApplicationWithNamesAndCell()
    {
        var (result, _) = await Run("""
            {"kind":"dropFiles","files":["a.txt","ž b.png"],"x":12,"y":7},
            {"kind":"expect","target":{"name":"status","text":"Dropped a.txt, ž b.png at 12,7"}}
            """);
        Assert.True(result.Outcome == ScenarioOutcomes.Passed, result.Reason); Assert.True(result.CleanupSucceeded);
    }

    [LiveFact]
    public async Task RestartKeepsTheFoldersAndStartsEverythingElseAnew()
    {
        var (result, _) = await Run($$$"""
            {"kind":"expect","target":{"name":"status","text":"Ready"}},
            {"kind":"clipboard","action":"set","text":"abc"},{{{Customer}}},{"kind":"text","text":"x"},
            {"kind":"checkpoint","id":"before"},
            {"kind":"restart"},
            {"kind":"expect","target":{"name":"status","text":"Started again"}},
            {"kind":"expect","target":{"name":"customer"},"value":""},
            {"kind":"clipboard","action":"expect","text":""}
            """);
        Assert.True(result.Outcome == ScenarioOutcomes.Passed, result.Reason);
        Assert.Equal(["before", "end"], result.Checkpoints.Select(c => c.Checkpoint));
        Assert.True(result.CleanupSucceeded); Assert.True(result.FixtureIntegrityVerified);
        // The folders belong to one scenario: another finds the program as new.
        Assert.Equal(ScenarioOutcomes.Passed, (await Run("""{"kind":"expect","target":{"name":"status","text":"Ready"}}""")).Result.Outcome);
    }

    [LiveFact]
    public async Task ApplicationThatDoesNotEndFailsTheRestart()
    {
        // An open dialog takes the request to quit as its own end, which the accepted action then reports before the restart.
        var (result, _) = await Run("""
            {"kind":"perform","action":"invoke","target":{"name":"direct"},"completion":"accepted"},{"kind":"restart"}
            """);
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("has not ended", result.Reason); Assert.True(result.CleanupSucceeded);
    }

    [LiveFact]
    public async Task CancellationBetweenTwoStartsLeavesNothingBehind()
    {
        using var cancel = new CancellationTokenSource();
        var batch = await new ScenarioRunner().RunAsync(Target!, ExternalScenarios.Merge([], [Load("""{"kind":"checkpoint","id":"first"},{"kind":"restart"},{"kind":"expect","target":{"name":"missing"},"timeoutMilliseconds":3000}""")]),
            new RunOptions(Results, ["80x25"], OperationMilliseconds: 5000), line => { if (line.Contains("checkpoint first")) cancel.CancelAfter(700); }, cancel.Token);
        var result = Assert.Single(batch.Results);
        Assert.Equal(ScenarioOutcomes.Aborted, result.Outcome); Assert.True(result.CleanupSucceeded, result.Reason);
    }
}
