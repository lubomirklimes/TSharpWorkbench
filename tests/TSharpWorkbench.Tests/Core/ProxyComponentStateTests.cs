using Xunit;

namespace TSharpWorkbench.Tests.Core;

// What the "Proxy and Testing" row of a preparation plan says, from the planned file actions alone: no target, no platform.
// The same states on real deployments: TvDemoDeploymentUxTests.
public sealed class ProxyComponentStateTests
{
    private const PlanAction Add = PlanAction.Add, Keep = PlanAction.Keep, Provided = PlanAction.Provided, Replace = PlanAction.Replace;

    [Theory]
    // Nothing of the Proxy is there: missing, whatever shared framework assemblies the application ships.
    [InlineData(Add, Add, Add, "Missing (fixable)")]
    [InlineData(Add, Add, Keep, "Missing (fixable)")]
    [InlineData(Add, Add, Provided, "Missing (fixable)")]
    // Complete.
    [InlineData(Keep, Keep, Keep, "Already valid")]
    [InlineData(Keep, Keep, Provided, "Already valid")]
    // Interrupted or damaged: one of the two files, or the shared dependency, is gone.
    [InlineData(Keep, Add, Keep, "Partial")]
    [InlineData(Add, Keep, Keep, "Partial")]
    [InlineData(Keep, Keep, Add, "Partial")]
    [InlineData(Replace, Add, Keep, "Partial")]
    [InlineData(Replace, Replace, Add, "Partial")]
    // Everything there, from an earlier Workbench.
    [InlineData(Replace, Replace, Keep, "Outdated")]
    [InlineData(Keep, Replace, Keep, "Outdated")]
    public void OnlyWorkbenchFilesSayWhetherTheProxyIsInstalled(object proxy, object testing, object graphics, string expected) =>
        Assert.Equal(expected, PreparationVerdict.StateOf(
            [Row("TSharpWorkbench.Proxy.dll", proxy), Row("TSharpWorkbench.Testing.dll", testing), Row("TSharpVision.Graphics.dll", graphics)], _ => true));

    // A diagnostic application references TSharpWorkbench.Testing itself: its own copy is no remains of a Proxy.
    [Theory]
    [InlineData(Keep)]
    [InlineData(Replace)]
    public void TestingListedByTheApplicationIsNotHalfAProxy(object testing)
    {
        PlanEntry[] rows = [Row("TSharpWorkbench.Proxy.dll", Add), Row("TSharpWorkbench.Testing.dll", testing), Row("TSharpVision.Graphics.dll", Keep)];
        Assert.Equal("Missing (fixable)", PreparationVerdict.StateOf(rows, r => r.Path != "TSharpWorkbench.Testing.dll"));
        Assert.Equal("Partial", PreparationVerdict.StateOf(rows, _ => true));
    }

    // A display brings no Workbench file: all its files count.
    [Theory]
    [InlineData(Add, Add, "Missing (fixable)")]
    [InlineData(Keep, Add, "Partial")]
    [InlineData(Keep, Keep, "Already valid")]
    public void DisplaysCountEveryFile(object driver, object native, string expected) =>
        Assert.Equal(expected, PreparationVerdict.StateOf([Row("TSharpVision.Drivers.SDL.dll", driver), Row("libSDL3.so", native)], _ => true));

    private static PlanEntry Row(string path, object action) => new((PlanAction)action, path, 1, "test", null, null);
}
