using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

/// <summary>A Black-Box target that answers the handshake without the capability for semantic steps. The peer is the test-only one of
/// the SampleTarget (real pipe, handshake, authentication and runner); no application of TSharpVision 1.x runs here.</summary>
[Collection("NonParallel")]
public sealed class TargetWithoutSemanticsTests
{
    private static readonly ScenarioStep End = new(ScenarioStep.Checkpoint, "end"), Key = new(ScenarioStep.Key, "kbF10");
    private static readonly ScenarioStep Expect = Step(new(SemanticSteps.Expect, new("status"), Outcome: SemanticSteps.Found)),
        Perform = Step(new(SemanticSteps.Perform, new("customer"), "invoke", null, SemanticSteps.Success, Completion: SemanticSteps.Settled));
    private static ScenarioStep Step(SemanticStep s) => new(s.Kind, s.Describe()) { Semantic = s };

    private static async Task<(ScenarioResult Result, string[] Operations)> Run(string? framework, params ScenarioStep[] steps)
    {
        string root = Path.Combine(Path.GetTempPath(), "tswb-peer-" + Guid.NewGuid().ToString("N")[..10]), log = Path.Combine(root, "operations.txt");
        Directory.CreateDirectory(root);
        try
        {
            var scenario = new ScenarioDescriptor("peer/test", "Test", "Test", "external", ScenarioGrid.Standard, steps) { Backend = "proxy-logical", External = new("", "test.json", "content", "") };
            var environment = new Dictionary<string, string> { ["TSWB_TEST_PEER_LOG"] = log };
            if (framework is not null) environment["TSWB_TEST_PEER_FRAMEWORK"] = framework;
            var batch = await new ScenarioRunner().RunAsync(TestWorkbenchHostTests.SampleTarget, [scenario], new RunOptions(root, ["80x25"], OperationMilliseconds: 5000) { TargetEnvironment = environment });
            return (Assert.Single(batch.Results), File.ReadAllLines(log));
        }
        finally { Directory.Delete(root, true); }
    }

    // The number of the framework proves nothing: only the capability counts.
    [Theory]
    [InlineData(null)] [InlineData("1.5.0")] [InlineData("2.0.0")]
    public async Task ItIsRefusedBeforeAnyInput(string? framework)
    {
        foreach (var steps in new ScenarioStep[][] { [Expect, End], [Key, Perform, End] })
        {
            var (result, operations) = await Run(framework, steps);
            Assert.Equal(ScenarioOutcomes.Error, result.Outcome);
            Assert.Contains("does not advertise semantic steps", result.Reason); Assert.Contains("no input was substituted", result.Reason);
            // Not even the scenario was started, and the physical key before the semantic step was not sent either.
            Assert.DoesNotContain(operations, o => o is Protocol.Operations.Start or Protocol.Operations.Input or Protocol.Operations.Semantic);
            Assert.Equal(Protocol.Operations.Handshake, operations[0]); Assert.Empty(result.Checkpoints);
        }
    }

    [Fact]
    public async Task PhysicalStepsStillRun()
    {
        var (result, operations) = await Run("1.5.0", Key, End);
        Assert.True(result.Outcome == ScenarioOutcomes.Passed, result.Outcome + ": " + result.Reason);
        Assert.Equal(["Handshake", "Start", "Input", "Checkpoint"], operations.Take(4)); Assert.DoesNotContain("Semantic", operations);
    }
}
