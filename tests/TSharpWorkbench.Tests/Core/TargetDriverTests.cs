using TSharpVision;
using TSharpWorkbench.Storage;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

/// <summary>Which display drivers a target has on which system, and what each choice of one that is not here comes to.</summary>
[Collection("NonParallel")]
public sealed class TargetDriverTests
{
    private const string Null = "NullDriver", Sdl = "SDLDriver", Gpu = "SDLGpuDriver", Console = "Win32ConsoleDriver", Terminal = "AnsiTerminalDriver";
    private static string Foreign => OperatingSystem.IsWindows() ? Terminal : Console;
    private static string Text => OperatingSystem.IsWindows() ? Console : Terminal;
    private static string Temp() => Path.Combine(Path.GetTempPath(), "drivers-" + Guid.NewGuid().ToString("N")[..8]);
    private static ScenarioEditorContext Context(string backend) => new(null, true, null, false, TestWorkbenchHostTests.SampleTarget, [], new Dictionary<string, string>(), null, backend, ["80x25"], null, 0, 0, 0, null);

    [Theory]
    [InlineData("windows", Console, Terminal)] [InlineData("linux", Terminal, Console)] [InlineData("macos", Terminal, Console)]
    public void EverySystemHasItsOwnTextWindowAndBothSdlWindows(string os, string text, string foreign)
    {
        Assert.Equal([text, Sdl, Gpu], TargetDrivers.Visible(os));
        Assert.Equal([Null, Sdl, Gpu, text], TargetDrivers.For(os));
        Assert.All(TargetDrivers.For(os), d => Assert.Null(TargetDrivers.Unsupported(d, os)));
        string reason = TargetDrivers.Unsupported(foreign, os)!;
        Assert.StartsWith(foreign + " requires", reason); Assert.Contains(text, reason);
        Assert.Contains("Unknown display driver", TargetDrivers.Unsupported("OtherDriver", os));
    }

    [Fact]
    public void ATerminalGivesLogicalCellsOnly()
    {
        Assert.Empty(ProxyCaptureKinds.ForBackend(Terminal));
        Assert.Contains("logical cells", WorkbenchCapabilities.ProxyChoice(Terminal));
        Assert.Contains("use Pick there", WorkbenchRecordingWindow.BackendStatus(Terminal, false));
        Assert.DoesNotContain("verified on Windows", WorkbenchRecordingWindow.BackendStatus(Terminal, false));
        Assert.All(new[] { Terminal, Console }, d => Assert.Contains("Pick (Alt+K), then", WorkbenchRecordingWindow.WindowAdvice(d)));
    }

    [Fact]
    public void TheRecorderOffersTheWindowsOfThisSystem()
    {
        Assert.Equal(TargetDrivers.Visible(), WorkbenchRecorder.Backends);
        // The project's own window; without one, or with one of another system, the text window of this system.
        foreach (string backend in WorkbenchRecorder.Backends) Assert.Equal(backend, WorkbenchRecorder.Backends[WorkbenchRecorder.DefaultBackend(Context(backend))]);
        Assert.Equal(Text, WorkbenchRecorder.Backends[WorkbenchRecorder.DefaultBackend(Context(Null))]);
        Assert.Equal(Text, WorkbenchRecorder.Backends[WorkbenchRecorder.DefaultBackend(Context(Foreign))]);
        Assert.Null(WorkbenchRecorder.Unavailable(Context(Null)));
        // A driver of another system that a project names stays in the list of a run, as the last one, and is never exchanged.
        Assert.Equal([.. WorkbenchCapabilities.ProxyBackends, Foreign], WorkbenchCapabilities.ProxyChoices(Foreign));
        Assert.Equal(WorkbenchCapabilities.ProxyBackends, WorkbenchCapabilities.ProxyChoices(Text));
        Assert.Equal(Terminal, SemanticInspectorSession.Driver(Context(Terminal), true));
    }

    [Fact]
    public async Task ADriverOfAnotherSystemIsNamedAndNothingIsStarted()
    {
        string root = Temp();
        try
        {
            await using (var session = new RecordingSession(TestWorkbenchHostTests.SampleTarget, Foreign, "80x25"))
            {
                await session.StartAsync();
                Assert.Equal(RecordingState.Failed, session.State); Assert.Null(session.ProcessId);
                Assert.Contains(TargetDrivers.Unsupported(Foreign)!, session.Failure);
            }
            Assert.Throws<ArgumentException>(() => new RecordingSession(TestWorkbenchHostTests.SampleTarget, "OtherDriver", "80x25"));

            var document = ScenarioDocument.New("drivers/one", "One", "A step.", checkpoint: "start");
            string path = Path.Combine(root, "one.scenario.json"); Directory.CreateDirectory(root); Assert.True(document.Save(path).Saved);
            var scenario = ExternalScenarios.Merge([], [ExternalScenarios.Load(path)]).Single();
            var batch = await new ScenarioRunner().RunAsync(TestWorkbenchHostTests.SampleTarget, [scenario], new RunOptions(Path.Combine(root, "runs"), ["80x25"]) { ProxyBackend = Foreign });
            var result = Assert.Single(batch.Results);
            Assert.Equal(ScenarioOutcomes.Skipped, result.Outcome);
            Assert.Contains(TargetDrivers.Unsupported(Foreign)!, result.Reason); Assert.Contains("No fallback performed", result.Reason);

            // The same for an environment of the test matrix.
            var environment = new EnvironmentDefinition("e", "Elsewhere", "host", Foreign, 80, 25, "none");
            var request = new WorkbenchRunRequest(new() { Target = TestWorkbenchHostTests.SampleTarget }, [], "test");
            var skipped = await WorkbenchMatrix.Execute(new("t", "T", "drivers/one", environment), request, new(), _ => { }, _ => "", default);
            Assert.Equal(("Skipped", TargetDrivers.Unsupported(Foreign)), (skipped.Outcome, skipped.Reason));
        }
        finally { try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (IOException) { } }
    }
}
