using System.Text;
using System.Text.Json;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>
/// Recording in a terminal window: the bytes that a terminal sends for keys and the mouse, decoded by the driver of the target. The
/// window is played by util-linux "script", a real terminal without a desktop; what is typed comes from a pipe of the test.
/// </summary>
[Collection("NonParallel")]
public sealed class TerminalRecorderTests
{
    // The SemanticTarget build beside these tests: an ordinary application without a Workbench Proxy and without a terminal driver.
    private static string? Built => new DirectoryInfo(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)) is { Parent.Parent: { } bin } own
        && Path.Combine(bin.FullName, "SemanticTarget", own.Name, "SemanticTarget") is var file && File.Exists(file) ? file : null;

    private sealed class TerminalRecorderFactAttribute : FactAttribute
    {
        public TerminalRecorderFactAttribute()
        {
            if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/script")) Skip = "Needs Linux with the script tool of util-linux.";
            else if (Built is null || TvDemoDeploymentUxTests.Payload() is null) Skip = "Needs the SemanticTarget build and the Proxy payload (scripts/ci-workbench.ps1 -Phase Build).";
        }
    }

    // A terminal of the given size that hands its window to the background, as many do, and passes on what is written to its pipe.
    // It ends with the target, or after 60 seconds; what is kept of its output is limited.
    private sealed class PlayedTerminal : IDisposable
    {
        private readonly Dictionary<string, string?> before = new();
        private readonly string file;
        internal PlayedTerminal(string root, int width = 80, int height = 25)
        {
            Directory.CreateDirectory(root); file = Path.Combine(root, "terminal");
            File.WriteAllText(file, "#!/bin/sh\n" + $$"""
                rm -f "$0.in"; mkfifo "$0.in"
                command="stty cols {{width}} rows {{height}}; '$2'"
                ( exec 3<>"$0.in"; timeout 60 script -qec "$command" /dev/null <&3 2>&1 | head -c 4194304 > "$0.shown" ) &
                """.ReplaceLineEndings("\n") + "\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Set("TERMINAL", file); Set("DISPLAY", ":0"); Set("TERM", "xterm-256color");
        }
        private void Set(string name, string value) { before[name] = Environment.GetEnvironmentVariable(name); Environment.SetEnvironmentVariable(name, value); }
        internal async Task Type(params string[] keys)
        {
            foreach (string key in keys)
            {
                await using (var pipe = new FileStream(file + ".in", FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 0)) await pipe.WriteAsync(Encoding.UTF8.GetBytes(key));
                await Task.Delay(250); // a lone Esc is told from the beginning of a sequence by the time after it
            }
        }
        // Button 0 with Shift (4) and Ctrl (16), as a terminal reports it; cells count from 1.
        internal Task Click(int x, int y, int modifiers = 0) => Type($"\u001b[<{modifiers};{x + 1};{y + 1}M", $"\u001b[<{modifiers};{x + 1};{y + 1}m");
        public void Dispose() { foreach (var (name, value) in before) Environment.SetEnvironmentVariable(name, value); }
    }

    private static string Copy(string root)
    {
        string source = Path.GetDirectoryName(Built!)!, folder = Path.Combine(root, "my app ž");
        foreach (string from in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string to = Path.Combine(folder, Path.GetRelativePath(source, from));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!); File.Copy(from, to);
        }
        return Path.Combine(folder, "SemanticTarget");
    }
    private static async Task<string> Prepared(string root)
    {
        string original = Copy(root);
        Assert.Contains("no deployed assembly", WorkbenchRecorder.DriverMissing(original, OwnedTerminalProcess.Driver));
        var service = new TargetPreparationService(Path.Combine(root, "prepared"), TvDemoDeploymentUxTests.Payload());
        var plan = service.CreatePlan(service.Inspect(original), PreparationStrategy.PreparedCopy, TargetPreparationService.DefaultCapabilities);
        Assert.True(plan.CanExecute, string.Join("; ", plan.Problems));
        var result = await service.ExecuteAsync(plan);
        Assert.True(result.Success, result.Message);
        Assert.Null(WorkbenchRecorder.DriverMissing(result.PreparedExecutable!, OwnedTerminalProcess.Driver));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(result.PreparedExecutable!)!, OwnedTerminalProcess.DriverFile)));
        // The original has what it had.
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(original)!, OwnedTerminalProcess.DriverFile)));
        return result.PreparedExecutable!;
    }
    private static async Task Until(Func<bool> met, string what)
    {
        for (var end = DateTime.UtcNow.AddSeconds(20); !met(); await Task.Delay(50)) Assert.True(DateTime.UtcNow < end, "Not in time: " + what);
    }
    private static int Picks(RecordingSession session) => session.Capture.Boundaries.Count(b => b.Kind == Protocol.BoundaryKinds.Pick);
    private static string Screen(ScreenSnapshot s) => string.Join("\n", Enumerable.Range(0, s.Height).Select(y => string.Concat(Enumerable.Range(0, s.Width).Select(x => s[x, y].Character is '\0' ? ' ' : s[x, y].Character))));
    private static async Task With(Func<string, Task> body)
    {
        string root = Temp() + " ž"; Directory.CreateDirectory(root);
        try { await body(root); } finally { TargetPreparationService.ForgetStatus(); Delete(root); }
    }

    [TerminalRecorderFact]
    public Task KeysMouseAndPicksAreRecordedAndReplayInATerminal() => With(async root =>
    {
        string target = await Prepared(root);
        using var terminal = new PlayedTerminal(Path.Combine(root, "t"));
        await using var session = new RecordingSession(target, OwnedTerminalProcess.Driver, "80x25") { ModifierPicks = true, SampleInspections = true, RequireSmartCapture = true };
        await session.StartAsync();
        Assert.True(session.State == RecordingState.Recording, session.Failure);
        Assert.True(session.PicksAvailable); Assert.Null(session.CaptureDiagnostic); Assert.False(session.OtherSize);

        // Alt+C goes to the field; a letter outside ASCII; Alt+D opens the dialog, a click on its Cancel button closes it.
        await terminal.Type("\u001bc", "Z", "ž", "\u001bd");
        await Task.Delay(700);
        int typed = session.Events.Count;
        // Picks: with Ctrl+Shift, and after Pick without a modifier. The application gets neither, nor a left-over modifier.
        await terminal.Click(14, 11, 20);
        await Until(() => Picks(session) == 1, "Ctrl+Shift pick");
        Assert.True(await session.ArmPickAsync(), session.PickRefused);
        await terminal.Click(28, 11);
        await Until(() => Picks(session) == 2, "pick after Pick");
        Assert.Equal(typed, session.Events.Count);
        await terminal.Click(28, 11);
        await Until(() => session.Events.Any(e => e.What == Events.evMouseUp), "click on Cancel");
        Assert.All(session.Events.Where(e => e.Kind == "mouse"), e => Assert.Equal(0u, e.ControlKeyState));
        await Task.Delay(700);
        int process = session.ProcessId!.Value;
        await session.StopAsync();
        Assert.Equal(RecordingState.Stopped, session.State);
        Assert.True(session.Cleanup); Assert.True(session.TargetExited); Assert.False(Directory.Exists($"/proc/{process}"));
        Assert.Contains("Cancelled", Screen(session.EndScreen!)); Assert.Contains("Zž", Screen(session.EndScreen!));
        Assert.All(session.Events, e => Assert.StartsWith("backend-", e.Origin));

        var conversion = RecordingConverter.Convert(session.Events, session.Width, session.Height);
        Assert.Empty(conversion.Mismatches);
        var analysis = session.Analyze(conversion, []);
        Assert.Equal(2, analysis.Picks.Count);
        Assert.Contains(analysis.Picks, p => p.Target?.Text == "Cancel");
        Assert.NotEmpty(analysis.Plan.Proposals);

        // As recorded: in a terminal, and unseen. The evidence of a terminal is the cells of the application.
        var document = ScenarioDocument.New("recorded/terminal", "Recorded in a terminal", "Steps of the recorder, unchanged.", checkpoint: null);
        document.Append(conversion.DocumentSteps); document.Append(ScenarioDocumentStep.Checkpoint("end"));
        string path = Path.Combine(root, "recorded.scenario.json"); var saved = document.Save(path); Assert.True(saved.Saved, saved.Message);
        var scenario = ExternalScenarios.Merge([], [ExternalScenarios.Load(path)]).Single();
        foreach (string backend in new[] { OwnedTerminalProcess.Driver, "NullDriver" })
        {
            var batch = await new ScenarioRunner().RunAsync(target, [scenario], new RunOptions(Path.Combine(root, "runs", backend), ["80x25"]) { ProxyBackend = backend });
            var result = Assert.Single(batch.Results);
            Assert.True(result.Outcome == ScenarioOutcomes.Passed, $"{backend}: {result.Outcome} {result.Reason}");
            Assert.True(result.CleanupSucceeded);
            var checkpoint = Assert.Single(result.Checkpoints);
            Assert.Equal(Screen(session.EndScreen!), Screen(ScreenSnapshot.Deserialize(File.ReadAllBytes(Path.Combine(batch.RunRoot, checkpoint.Cells)))));
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(batch.RunRoot, checkpoint.Metadata)));
            Assert.Equal(backend, metadata.RootElement.GetProperty("driver").GetString());
            Assert.True(!metadata.RootElement.TryGetProperty("proxyNative", out var native) || native.ValueKind == JsonValueKind.Null);
        }
    });

    [TerminalRecorderFact]
    public Task ATargetThatEndsATerminalThatFailsAndACancelLeaveNothingAndTheNextRecordingStarts() => With(async root =>
    {
        string target = await Prepared(root), folder = Path.Combine(root, "t");
        // The terminal cannot open a window: told by name, and nothing runs.
        using (new PlayedTerminal(folder))
        {
            File.WriteAllText(Path.Combine(folder, "terminal"), "#!/bin/sh\nexit 3\n");
            await using var refused = new RecordingSession(target, OwnedTerminalProcess.Driver, "80x25");
            await refused.StartAsync();
            Assert.Equal(RecordingState.Failed, refused.State); Assert.Contains("could not open a window", refused.Failure); Assert.Null(refused.ProcessId);
        }
        // A window of another size: the recording has the size there is.
        using (var terminal = new PlayedTerminal(folder, 100, 30))
        {
            await using var session = new RecordingSession(target, OwnedTerminalProcess.Driver, "80x25");
            await session.StartAsync(); Assert.True(session.State == RecordingState.Recording, session.Failure);
            Assert.True(session.OtherSize); Assert.Equal((100, 30), (session.Width, session.Height));
            // The person quits the application: what was recorded is kept.
            await terminal.Type("\u001bc", "a", "\u001bx");
            await Until(() => session.State == RecordingState.Stopped, "end of the target");
            Assert.Contains("The target ended the recording", session.Ended); Assert.True(session.Cleanup);
            Assert.Contains(session.Events, e => e.Text == "a");
        }
        using (var terminal = new PlayedTerminal(folder))
        {
            await using var session = new RecordingSession(target, OwnedTerminalProcess.Driver, "80x25");
            await session.StartAsync(); Assert.True(session.State == RecordingState.Recording, session.Failure);
            int process = session.ProcessId!.Value;
            await terminal.Type("\u001bc", "b"); await Until(() => session.Events.Any(e => e.Text == "b"), "key");
            await session.CancelAsync();
            Assert.Equal(RecordingState.Cancelled, session.State); Assert.True(session.Cleanup); Assert.False(Directory.Exists($"/proc/{process}"));
        }
    });
}
