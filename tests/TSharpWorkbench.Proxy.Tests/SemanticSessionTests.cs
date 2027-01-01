using System.Diagnostics;
using System.Text.Json;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Proxy.Tests;

/// <summary>Semantic steps against an ordinary application (diagnostics/SemanticTarget) that needs TSharpVision 2.0.</summary>
[Trait("Category", "Semantic")]
public sealed class SemanticSessionTests
{
    private sealed class SemanticFact : FactAttribute
    {
        public SemanticFact() { if (Target is null) Skip = "Set TSWB_SEMANTIC_TARGET to a prepared SemanticTarget.exe built with TSharpVision 2.0 (docs/build.md)."; }
    }
    private static string? Target => Environment.GetEnvironmentVariable("TSWB_SEMANTIC_TARGET");
    private static string Results => Environment.GetEnvironmentVariable("TSWB_PROXY_RESULTS") ?? Path.Combine(Path.GetTempPath(), "tswb-semantic");
    private static readonly ScenarioStep End = new(ScenarioStep.Checkpoint, "end");

    private static ScenarioStep Perform(string name, string action = "invoke", string? text = null, string outcome = SemanticSteps.Success, string completion = SemanticSteps.Settled) =>
        Step(new(SemanticSteps.Perform, new(name), action, text, outcome, Completion: completion));
    private static ScenarioStep Expect(string name, string? value = null, string outcome = SemanticSteps.Found, int timeout = 0) =>
        Step(new(SemanticSteps.Expect, new(name), Outcome: outcome, Value: value, TimeoutMilliseconds: timeout));
    private static ScenarioStep Step(SemanticStep s) => new(s.Kind, s.Describe()) { Semantic = s };

    private static async Task<(ScenarioResult Result, JsonElement[] Steps, string Root)> Run(int operationMs, params ScenarioStep[] steps)
    {
        var scenario = new ScenarioDescriptor("semantic/test", "Test", "Test", "external", ScenarioGrid.Standard, [.. steps, End]) { Backend = "proxy-logical", External = new("", "test.json", "content", "") };
        var batch = await new ScenarioRunner().RunAsync(Target!, [scenario], new RunOptions(Results, ["80x25"], OperationMilliseconds: operationMs));
        string? evidence = Directory.GetFiles(batch.RunRoot, "*.semantic.json").SingleOrDefault();
        return (Assert.Single(batch.Results), evidence is null ? [] : JsonDocument.Parse(File.ReadAllText(evidence)).RootElement.GetProperty("steps").EnumerateArray().ToArray(), batch.RunRoot);
    }

    [SemanticFact]
    public async Task UnmetExpectationFailsAndStopsTheScenario()
    {
        var (result, steps, _) = await Run(5000, Perform("customer", "setText", "Ada"), Expect("customer", "Bob"), Perform("details"));
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("another value (3 characters)", result.Reason);
        Assert.Equal(2, steps.Length); Assert.Empty(result.Checkpoints); Assert.True(result.CleanupSucceeded, result.Reason);
    }

    [SemanticFact]
    public async Task UnexpectedOutcomeIsNamedAndNotReplacedByAnotherTarget()
    {
        var (result, _, _) = await Run(5000, Perform("archive"));
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("actual disabled", result.Reason);
    }

    [SemanticFact]
    public async Task ActionThatRunsADialogIsNotReportedAsCompleted()
    {
        // The document expects a finished action, but the handler is still in its dialog.
        var (result, steps, _) = await Run(5000, Perform("direct"));
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("actual success/accepted", result.Reason);
        Assert.Equal("accepted", steps[0].GetProperty("result").GetProperty("completion").GetString());
    }

    [SemanticFact]
    public async Task ActionThatEndsALittleAfterItsDialogHasSettledIsCompleted()
    {
        var (result, steps, _) = await Run(8000, Perform("brief"), Step(new(SemanticSteps.Expect, new("status", Text: "Brief dialog ended"), Outcome: SemanticSteps.Found)));
        Assert.Equal(ScenarioOutcomes.Passed, result.Outcome);
        Assert.Equal("settled", steps[0].GetProperty("result").GetProperty("completion").GetString());
    }

    [SemanticFact]
    public async Task AcceptedActionThatNeverEndsFailsTheScenario()
    {
        var (result, steps, _) = await Run(1500, Perform("direct", completion: SemanticSteps.Accepted), Expect("details-dialog"));
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("was accepted but has not ended", result.Reason);
        Assert.Equal("running", steps[^1].GetProperty("result").GetProperty("outcome").GetString());
        Assert.True(result.CleanupSucceeded);
    }

    [SemanticFact]
    public async Task LoadedValueIsAwaitedWithinTheDocumentsOwnTime()
    {
        var loaded = Step(new(SemanticSteps.Expect, new("status", Text: "Loaded 3 orders"), Outcome: SemanticSteps.Found, TimeoutMilliseconds: 3000));
        Assert.Equal(ScenarioOutcomes.Passed, (await Run(5000, Perform("load"), loaded)).Result.Outcome);
        var tooShort = loaded with { Semantic = loaded.Semantic! with { TimeoutMilliseconds = 0 } };
        Assert.Contains("notFound instead of found", (await Run(5000, Perform("load"), tooShort)).Result.Reason);
    }

    [SemanticFact]
    public async Task ApplicationThatNeverSettlesIsANamedTimeout()
    {
        var clock = Stopwatch.StartNew();
        var (result, _, _) = await Run(2000, Perform("busy"));
        Assert.Equal(ScenarioOutcomes.TimedOut, result.Outcome);
        Assert.Contains("did not settle", result.Reason);
        Assert.True(result.CleanupSucceeded); Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), clock.Elapsed.ToString());
    }

    [SemanticFact]
    public async Task FailingHandlerIsReportedWithoutTheApplicationsText()
    {
        var (result, _, root) = await Run(5000, Perform("fail"));
        Assert.NotEqual(ScenarioOutcomes.Passed, result.Outcome);
        Assert.Contains("ArgumentException", result.Reason);
        Assert.DoesNotContain("private text", File.ReadAllText(Path.Combine(root, "run.json")));
    }

    [SemanticFact]
    public async Task ApplicationThatExitsDuringAnActionIsATargetFailure()
    {
        var (result, _, _) = await Run(5000, Perform("leave"));
        Assert.Contains("23", result.Reason);
        Assert.NotEqual(ScenarioOutcomes.Passed, result.Outcome); Assert.True(result.CleanupSucceeded);
    }

    [SemanticFact]
    public async Task EnteredTextStaysOutOfEveryArtifact()
    {
        var (result, _, root) = await Run(5000, Perform("note", "setText", "hunter2"), Perform("note", "focus"), Expect("note"));
        Assert.Equal(ScenarioOutcomes.Passed, result.Outcome);
        foreach (string file in Directory.GetFiles(root, "*.semantic.json").Append(Path.Combine(root, "run.json"))) Assert.DoesNotContain("hunter2", File.ReadAllText(file));
    }

    [SemanticFact]
    public async Task ShortOperationLimitStillAllowsStepsThatDoNotWait() =>
        Assert.Equal(ScenarioOutcomes.Passed, (await Run(900, Expect("customer"))).Result.Outcome);

    [SemanticFact]
    public async Task CancellationDuringALongWaitLetsTheApplicationEndByItself()
    {
        using var cancel = new CancellationTokenSource(2500);
        var scenario = Scenario(Expect("missing", timeout: 20000));
        var clock = new Stopwatch();
        cancel.Token.Register(clock.Restart);
        var batch = await new ScenarioRunner().RunAsync(Target!, [scenario], new RunOptions(Results, ["80x25"], OperationMilliseconds: 30000), null, cancel.Token);
        Assert.Equal(ScenarioOutcomes.Aborted, Assert.Single(batch.Results).Outcome);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2.9)); // it is killed after 3 s of grace
    }

    [SemanticFact]
    public async Task ItemsOfASharedProviderAreFoundByKeyAndNeverReplacedByAnother()
    {
        var gauge = new SemanticSelector("gauge");
        ScenarioStep Mark(string text, string outcome) =>
            Step(new(SemanticSteps.Perform, new(Role: "ListItem", Text: text, Within: gauge), "invoke", Outcome: outcome));
        var byKey = Step(new(SemanticSteps.Perform, new(Key: "high", Within: gauge), "invoke", Outcome: SemanticSteps.Success));
        var (result, steps, _) = await Run(5000, byKey, Mark("Mark loose", SemanticSteps.Unverifiable), Mark("Mark drifting", "stale"), Expect("gauge", "20"));
        Assert.Equal(ScenarioOutcomes.Passed, result.Outcome);
        // An invocation is never repeated: the application's control may have acted.
        Assert.Equal([1, 1, 1, 1], steps.Select(s => s.GetProperty("result").GetProperty("attempts").GetInt32()));
        Assert.Equal("high", steps[0].GetProperty("result").GetProperty("node").GetProperty("key").GetString());

        // Selecting twice does no harm, so that is looked up once more.
        (result, steps, _) = await Run(5000, Step(new(SemanticSteps.Perform, new(Role: "ListItem", Text: "Mark drifting", Within: gauge), "select", Outcome: "stale")),
            Mark("Mark low", SemanticSteps.Success));
        Assert.Equal(ScenarioOutcomes.Passed, result.Outcome);
        Assert.Equal(2, steps[0].GetProperty("result").GetProperty("attempts").GetInt32());
        // The key of an item is recorded only when the document gave it.
        Assert.DoesNotContain("\"low\"", steps[1].GetRawText());

        // Nothing falls back to the position when the document asked for the element itself.
        (result, steps, _) = await Run(5000, Mark("Mark drifting", SemanticSteps.Success));
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("actual stale", result.Reason);
    }

    [SemanticFact]
    public async Task AProviderTheApplicationKeepsToItselfIsNotUsed()
    {
        var (result, _, _) = await Run(5000, Step(new(SemanticSteps.Expect, new("private-gauge", "Unknown"), Outcome: SemanticSteps.Found)), Expect("private-gauge", "0"));
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome);
        Assert.Contains("no value is told", result.Reason);
    }

    private sealed class WithoutAutomationFact : FactAttribute
    {
        public WithoutAutomationFact()
        {
            if (SemanticAdapter.Features.Length > 0) Skip = "This build has automation; run it in a build with TSharpVision 1.5.";
        }
    }

    [WithoutAutomationFact]
    public async Task TargetWithoutAutomationIsRefusedByNameBeforeAnyInput()
    {
        string ordinary = Environment.GetEnvironmentVariable("TSWB_PROXY_TARGET") ?? throw new InvalidOperationException("Set TSWB_PROXY_TARGET.");
        var batch = await new ScenarioRunner().RunAsync(ordinary, [Scenario(Expect("x"))], new RunOptions(Results, ["80x25"]));
        var result = Assert.Single(batch.Results);
        Assert.Equal(ScenarioOutcomes.Error, result.Outcome);
        Assert.Contains("does not advertise semantic steps", result.Reason);
    }

#if TSV_AUTOMATION
#pragma warning disable TSVAUTO001
    [Fact]
    public void RolesAreThoseOfTheFramework() => Assert.Equal(Enum.GetNames<TSharpVision.Automation.AutomationRole>().Order(), SemanticSteps.Roles.Order());
#pragma warning restore TSVAUTO001
#endif

    private static ScenarioDescriptor Scenario(params ScenarioStep[] steps) =>
        new("semantic/test", "Test", "Test", "external", ScenarioGrid.Standard, [.. steps, End]) { Backend = "proxy-logical", External = new("", "test.json", "content", "") };

    [Fact]
    public async Task WaitLongerThanTheOperationLimitIsRefusedBeforeStarting()
    {
        string target = Target ?? Environment.GetEnvironmentVariable("TSWB_PROXY_TARGET") ?? throw new InvalidOperationException("Set TSWB_PROXY_TARGET.");
        var scenario = new ScenarioDescriptor("semantic/test", "Test", "Test", "external", ScenarioGrid.Standard, [Expect("x", timeout: 5000), End]) { Backend = "proxy-logical", External = new("", "test.json", "content", "") };
        await Assert.ThrowsAsync<ArgumentException>(() => new ScenarioRunner().RunAsync(target, [scenario], new RunOptions(Results, ["80x25"], OperationMilliseconds: 5000)));
    }
}
