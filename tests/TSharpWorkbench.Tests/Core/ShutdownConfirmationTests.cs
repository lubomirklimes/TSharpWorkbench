using TSharpVision.Constants;
using TSharpWorkbench.Storage;
using TSharpWorkbench.Testing;
using TSharpWorkbench.Tests.Infrastructure;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

// The shutdown confirmation key of a project, on a prepared ordinary application (TSWB_PRODUCT_TARGET) that asks before it quits
// when it is started with --confirm-quit.
[Collection("NonParallel")]
public sealed class ShutdownConfirmationTests
{
    private const string Id = "proxy/counter";
    private static string Target => Environment.GetEnvironmentVariable("TSWB_PRODUCT_TARGET")!;
    private static string Document => Path.Combine(TargetDiagnosticsUxTests.RepositoryRoot(), "diagnostics", "ProxyOrdinary", "counter.scenario.json");

    [LayoutSuggestionTests.EnvTargetFact("TSWB_PRODUCT_TARGET")]
    public async Task OnlyATargetThatAsksNeedsTheKey()
    {
        string root = Temp();
        try
        {
            var runner = new ScenarioRunner();
            var scenario = Assert.Single(await runner.DiscoverAsync(Target, [Document]), s => s.Id == Id);
            async Task<ScenarioResult> Run(string? key, params string[] arguments) => Assert.Single((await runner.RunAsync(Target, [scenario],
                new RunOptions(Path.Combine(root, "runs"), ["80x25"], OperationMilliseconds: 3000) { ProxyShutdownKey = key, TargetArguments = arguments })).Results);

            Assert.Equal(ScenarioOutcomes.Passed, (await Run(null)).Outcome);
            Assert.Equal(ScenarioOutcomes.Passed, (await Run("kbEnter")).Outcome); // nobody asks: the key changes nothing
            var confirmed = await Run("kbEnter", "--confirm-quit");
            Assert.Equal((ScenarioOutcomes.Passed, true, true), (confirmed.Outcome, confirmed.TargetExited, confirmed.CleanupSucceeded));
            // Without the key the unanswered question is a shutdown that timed out, although every checkpoint passed.
            var unanswered = await Run(null, "--confirm-quit");
            Assert.Equal(ScenarioOutcomes.TimedOut, unanswered.Outcome);
            Assert.Equal((3, false), (unanswered.Checkpoints.Length, unanswered.TargetExited));
            Assert.All(unanswered.Checkpoints.SelectMany(c => c.Assertions), a => Assert.Equal(AssertionOutcomes.Pass, a.Outcome));
        }
        finally { Delete(root); }
    }

    // Settings > Project, Save, Save As, reopen, Test Explorer, Configure Test Run, Run Explorer: the key reaches the target.
    [LayoutSuggestionTests.EnvTargetFact("TSWB_PRODUCT_TARGET")]
    public async Task KeySetInProjectSettingsReachesTheTargetOfAProjectRun()
    {
        string root = Temp(), archive = Path.Combine(root, "Confirm.tsw"), copy = Path.Combine(root, "Copy.tsw");
        string? previous = NativeProject.WorkspaceRoot;
        NativeProject.WorkspaceRoot = Path.Combine(root, "work");
        Directory.CreateDirectory(root);
        try
        {
            using (var native = NativeProject.Create(archive, "Confirm"))
            {
                native.Attach(Document);
                native.Store(native.Read() with { Target = Target, TargetArguments = ["--confirm-quit"], OutputRoot = Path.Combine(root, "runs"), Timeout = 3000 });
                native.Session.PutEnvironment(new("local", "Local", "host", "NullDriver", 80, 25, "none"));
                native.Session.PutTest(new("counter", "Counter", "", "", Id, ["local"]));
                native.Session.Close(CloseChoice.Save);
            }
            await Drive(120, 36, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                async Task<WorkbenchDialog> Open(string file)
                {
                    await bridge.Invoke(() => Assert.True(app.OpenNativeProject(file)));
                    var opened = await Loaded(app, bridge, 1);
                    await Wait(bridge, () => app.Overview); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
                    return opened;
                }
                async Task<WorkbenchPropertiesDialog> Properties()
                {
                    Press(Keys.kbF4);
                    return await Wait(bridge, () => Modal(app, "Project Properties") as WorkbenchPropertiesDialog);
                }
                async Task<WorkbenchMatrix.Result> RunMarked(WorkbenchDialog project)
                {
                    int runs = await Count();
                    Send(WorkbenchTestExplorer.Command); await Wait(bridge, () => project.TestExplorer);
                    await bridge.Invoke(() => { project.MarkedTests.Clear(); project.MarkedTests.Add("counter"); });
                    Press(Keys.kbF5); await Wait(bridge, () => Modal(app, "Configure Test Run")); Press(Keys.kbAltS);
                    await Until(bridge, () => !project.Busy && project.Native!.Session.ListArtifacts("runs/").Count(p => p.EndsWith("/matrix.json")) == runs + 1, 60);
                    return Assert.Single(System.Text.Json.JsonSerializer.Deserialize<WorkbenchMatrix.Run>(File.ReadAllText(project.Native!.Session.ResolveArtifact(
                        project.Native.Session.ListArtifacts("runs/").Where(p => p.EndsWith("/matrix.json")).OrderBy(p => File.GetLastWriteTimeUtc(project.Native.Session.ResolveArtifact(p))).Last())), ScenarioRunner.Json)!.Results);
                    async Task<int> Count() { int n = 0; await bridge.Invoke(() => n = project.Native!.Session.ListArtifacts("runs/").Count(p => p.EndsWith("/matrix.json"))); return n; }
                }

                await Wait(bridge, () => app.Start);
                var project = await Open(archive);
                Assert.Equal(ScenarioOutcomes.TimedOut, (await RunMarked(project)).Outcome);

                var properties = await Properties();
                await bridge.Invoke(() => Assert.Equal(0u, properties.ShutdownKeyField.value));
                Press(Keys.kbAltY); await Until(bridge, () => properties.ShutdownKeyField.GetState(Views.sfSelected));
                Press(Keys.kbRight);
                await Until(bridge, () => properties.ShutdownKeyField.value == 1);
                await Capture(bridge, "properties-shutdown-key");
                Press(Keys.kbAltK); await Until(bridge, () => Modal(app, "Project Properties") is null);
                await bridge.Invoke(() =>
                {
                    Assert.True(project.Dirty);
                    Assert.True(project.SaveProject(false));
                    Assert.True(project.SaveProject(true, copy));
                });
                await Until(bridge, () => !project.Busy); // Save As loads the scenarios of the new file
                Send(WorkbenchApp.CloseProject); await Until(bridge, () => app.Project is null);

                project = await Open(copy);
                properties = await Properties();
                await bridge.Invoke(() => Assert.Equal(1u, properties.ShutdownKeyField.value));
                Press(Keys.kbEsc); await Until(bridge, () => Modal(app, "Project Properties") is null);
                await bridge.Invoke(() => Assert.False(project.Dirty));
                Assert.Equal(ScenarioOutcomes.Passed, (await RunMarked(project)).Outcome);
                await Capture(bridge, "shutdown-key-run");

                // None switches it off again.
                properties = await Properties();
                await bridge.Invoke(() => properties.ShutdownKeyField.value = 0);
                Press(Keys.kbAltK); await Until(bridge, () => Modal(app, "Project Properties") is null);
                await bridge.Invoke(() => Assert.Null(project.CaptureProject().ProxyShutdownKey));
            }, showStart: true);
        }
        finally { NativeProject.WorkspaceRoot = previous; Delete(root); }
    }
}
