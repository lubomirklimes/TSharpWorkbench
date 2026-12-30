using System.Text.Json;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Storage;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>The first baseline of a new project, made with the keys of the real application: run, review, approve, save, reopen, compare.</summary>
[Collection("NonParallel")]
public sealed class FirstBaselineUxTests
{
    private const string Scenario = "sample/dialog/basic";

    private static async Task Session(Func<WorkbenchApp, Bridge, string, string, Task> body, int width = 120, int height = 36)
    {
        string root = Temp(), archive = Path.Combine(root, "First.tsw");
        Directory.CreateDirectory(root);
        string? prior = NativeProject.WorkspaceRoot; NativeProject.WorkspaceRoot = Path.Combine(root, "work");
        try
        {
            using (var native = NativeProject.Create(archive, "First"))
            {
                native.Store(new() { Name = "First", Target = TestWorkbenchHostTests.SampleTarget, OutputRoot = Path.Combine(root, "runs") });
                native.Session.PutScenario(new(Scenario, null, null, "diagnostic-logical"));
                native.Session.PutEnvironment(new("a-small", "Small", WorkbenchMatrix.LocalOs, "NullDriver", 80, 25, "none"));
                native.Session.PutEnvironment(new("b-large", "Large", WorkbenchMatrix.LocalOs, "NullDriver", 100, 30, "none"));
                native.Session.PutTest(new("test-1", "Dialog opens and closes", "", "", Scenario, ["a-small", "b-large"]));
                native.Session.Close(CloseChoice.Save);
            }
            await Drive(width, height, root, Path.Combine(root, "home"), async (app, bridge) => { await Wait(bridge, () => app.Start); await body(app, bridge, root, archive); }, showStart: true);
        }
        finally { NativeProject.WorkspaceRoot = prior; Delete(root); }
    }

    private static async Task<WorkbenchDialog> Open(WorkbenchApp app, Bridge bridge, string archive)
    {
        await bridge.Invoke(() => Assert.True(app.OpenNativeProject(archive)));
        var project = await Loaded(app, bridge, 1);
        await Wait(bridge, () => app.Overview); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
        return project;
    }
    private static async Task Close(WorkbenchApp app, Bridge bridge, bool save)
    {
        if (save) await bridge.Invoke(() => Assert.True(app.Project!.SaveProject(false)));
        await Until(bridge, () => app.Project is { Busy: false });
        Send(WorkbenchApp.CloseProject); await Until(bridge, () => app.Project is null);
    }
    private static WorkbenchMatrix.Run[] Runs(WorkbenchDialog project) => project.Native!.Session.ListArtifacts("runs/").Where(p => p.EndsWith("/matrix.json"))
        .Select(p => JsonSerializer.Deserialize<WorkbenchMatrix.Run>(File.ReadAllText(project.Native.Session.ResolveArtifact(p)), ScenarioRunner.Json)!).OrderBy(r => r.Began).ToArray();
    private static BatchResult Batch(WorkbenchDialog project, WorkbenchMatrix.Result result) =>
        WorkbenchRunHistory.Load(project.Native!.Session.ResolveArtifact(result.Report!)).Batch;
    private static string[] Stores(WorkbenchDialog project) => project.Native!.Session.ListArtifacts("baselines/").ToArray();
    private static string? Store(WorkbenchDialog project) => project.CaptureProject().BaselineStore;

    private static async Task<WorkbenchMatrix.Run> Run(WorkbenchApp app, Bridge bridge, WorkbenchDialog project, bool marked = false)
    {
        int before = 0; await bridge.Invoke(() => before = Runs(project).Length);
        await bridge.Invoke(() => project.TestExplorer?.Close());
        Send(WorkbenchTestExplorer.Command); await Wait(bridge, () => project.TestExplorer);
        if (!marked) Press(Keys.kbSpace);
        Press(Keys.kbF5);
        await Wait(bridge, () => Modal(app, "Configure Test Run"));
        Press(Keys.kbAltS);
        await Until(bridge, () => !project.Busy && Runs(project).Length == before + 1, 90);
        WorkbenchMatrix.Run? run = null; await bridge.Invoke(() => run = Runs(project)[^1]);
        return run!;
    }
    private static async Task<WorkbenchCandidateDialog> Review(WorkbenchApp app, Bridge bridge, string filter = "candidate")
    {
        Send(WorkbenchDialog.BaselineBrowse);
        var explorer = await Wait(bridge, () => app.DeskTop!.current as WorkbenchBaselineExplorer);
        await bridge.Invoke(() => { explorer.Reload(); Descendants(explorer).OfType<TInputLine>().Single().SetData(filter); });
        Press(Keys.kbAltL); await Settle(bridge); await Capture(bridge, "first-explorer"); Press(Keys.kbEnter);
        return await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchCandidateDialog);
    }
    private static async Task Approve(WorkbenchApp app, Bridge bridge, WorkbenchCandidateDialog review)
    {
        await bridge.Invoke(() => { Assert.True(review.ActionButton.GetState(Views.sfDisabled)); review.Confirm.Select(); });
        Press(Keys.kbSpace); await Capture(bridge, "first-review");
        await bridge.Invoke(() => Assert.False(review.ActionButton.GetState(Views.sfDisabled)));
        Press(Keys.kbAltA);
        await Wait(bridge, () => Modal(app, WorkbenchBaselineDialogs.ConfirmTitle(false)));
        await Capture(bridge, "first-confirm");
    }

    [Theory]
    [InlineData(120, 36)]
    [InlineData(100, 30)]
    public Task RunReviewApproveSaveReopenAndMatch(int width, int height) => Session(async (app, bridge, root, archive) =>
    {
        var project = await Open(app, bridge, archive);
        var first = await Run(app, bridge, project);
        await bridge.Invoke(() =>
        {
            // Without a baseline nothing is compared, nothing is approved and the run says so.
            Assert.All(first.Results, r => Assert.Contains("No approved baseline", r.Reason));
            Assert.All(first.Results, r => Assert.Null(Batch(project, r).Visual));
            Assert.DoesNotContain(first.Results, r => r.Visual == VisualStatuses.Match);
            Assert.Empty(Stores(project)); Assert.Null(Store(project));
        });
        await bridge.Invoke(() => Assert.Contains(Rows(), r => r.Contains("Passed") && r.Contains("No baseline")));
        await Capture(bridge, "first-run");

        // Cancel in the review, and again in the last question.
        var review = await Review(app, bridge, "80x25");
        await bridge.Invoke(() => { Assert.Contains("MISSING", review.Text); Assert.Contains("Project: approved/", review.Text); });
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => Assert.True(project.SaveProject(false)));
        await Approve(app, bridge, await Review(app, bridge, "80x25"));
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() =>
        {
            Assert.Empty(Stores(project)); Assert.Null(Store(project)); Assert.False(project.Dirty);
            Assert.Empty(Directory.GetDirectories(project.Native!.Session.WorkspacePath, "candidate-*"));
        });

        await Approve(app, bridge, await Review(app, bridge, "80x25"));
        Press(Keys.kbAltA); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        string evidence = "";
        await bridge.Invoke(() =>
        {
            Assert.NotNull(project.Native!.OwnedBaselineArtifact(Store(project)!)); Assert.True(project.Dirty);
            var set = VisualBaselineSet.Load(Store(project)!);
            var entry = Assert.Single(set.Manifest.Baselines);
            Assert.Equal(["80x25"], entry.Grids); Assert.Equal(Scenario, entry.Scenario);
            Assert.Equal(VisualStatuses.Match, set.LoadApproved(entry, "80x25").Status);
            // The approved cells are the captured ones; another system or driver has none.
            evidence = Batch(project, first.Results[0]).Results.Single().Checkpoints.Single(c => c.Checkpoint == entry.Checkpoint).CellsHash;
            var own = BaselineEnvironment.Current();
            Assert.Equal(evidence, set.LoadApproved(entry, "80x25", own).CellsSha256);
            Assert.NotEqual(VisualStatuses.Match, set.LoadApproved(entry, "80x25", own with { Platform = own.Platform == "Linux" ? "Windows" : "Linux" }).Status);
            Assert.NotEqual(VisualStatuses.Match, set.LoadApproved(entry, "80x25", own with { Driver = "SDLDriver" }).Status);
            Assert.Empty(Directory.GetDirectories(project.Native!.Session.WorkspacePath, "candidate-*"));
        });
        await Close(app, bridge, true);

        project = await Open(app, bridge, archive);
        var second = await Run(app, bridge, project);
        await Capture(bridge, "second-run");
        await bridge.Invoke(() =>
        {
            var small = Batch(project, second.Results.Single(r => r.Entry.Environment.Id == "a-small")).Visual!;
            Assert.Contains(small.Entries, e => e.Status == VisualStatuses.Match);
            // The other grid is not covered by that baseline.
            Assert.DoesNotContain(Batch(project, second.Results.Single(r => r.Entry.Environment.Id == "b-large")).Visual?.Entries ?? [], e => e.Status == VisualStatuses.Match);
            Assert.Contains("No approved baseline", second.Results.Single(r => r.Entry.Environment.Id == "b-large").Reason);
            // The first run keeps its verdict.
            Assert.Equal(first.Results.Select(r => (r.Outcome, r.Visual)), Runs(project)[0].Results.Select(r => (r.Outcome, r.Visual)));
        });

        // A further grid joins the same project store; the first baseline stays as it is.
        await Approve(app, bridge, await Review(app, bridge, "100x30"));
        Press(Keys.kbAltA); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() =>
        {
            var set = VisualBaselineSet.Load(Store(project)!);
            var entry = set.Manifest.Baselines.Single(b => b.Grids.Contains("80x25"));
            Assert.Equal(evidence, set.LoadApproved(entry, "80x25").CellsSha256);
            Assert.Contains(set.Manifest.Baselines, b => b.Grids.Contains("100x30") && set.LoadApproved(b, "100x30").Status == VisualStatuses.Match);
        });
        await Close(app, bridge, true);
    }, width, height);

    // An external manifest that a project refers to is the user's: nothing here writes to it or replaces the choice.
    [Fact]
    public Task AnExternalStoreIsNeitherWrittenNorReplaced() => Session(async (app, bridge, root, archive) =>
    {
        var project = await Open(app, bridge, archive);
        await Run(app, bridge, project);
        string external = Path.Combine(root, "external.json");
        File.WriteAllText(external, JsonSerializer.Serialize(new VisualBaselineManifest(VisualBaselineSet.ManifestFormat, [],
            [new("sample/status/context", "desktop-status", ["80x25"], "Someone else's")]), ScenarioRunner.Json));
        byte[] before = File.ReadAllBytes(external);
        // Chosen in Project Properties and adopted: the project gets a copy, and its first approval extends that copy.
        Press(Keys.kbF4); var properties = (WorkbenchPropertiesDialog)await Wait(bridge, () => Modal(app, "Project Properties"));
        await bridge.Invoke(() => { properties.NameField.SetData("Renamed"); properties.StoreField.SetData(external); });
        Press(Keys.kbEnter); await Wait(bridge, () => Modal(app, "Adopt Baseline Store")); Press(Keys.kbAltA);
        await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => { Assert.Equal("Renamed", project.CaptureProject().Name); Assert.NotNull(project.Native!.OwnedBaselineArtifact(Store(project)!)); });
        await Approve(app, bridge, await Review(app, bridge, "dialog/basic")); Press(Keys.kbAltA);
        await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() =>
        {
            var set = VisualBaselineSet.Load(Store(project)!);
            Assert.Contains(set.Manifest.Baselines, b => b.Scenario == "sample/status/context"); Assert.Contains(set.Manifest.Baselines, b => b.Scenario == Scenario);
            Assert.Equal(before, File.ReadAllBytes(external)); Assert.False(Directory.Exists(Path.Combine(root, "approved")));
        });
        // Taking the store away in Project Properties returns the project to its first state; approving works again.
        Press(Keys.kbF4); properties = (WorkbenchPropertiesDialog)await Wait(bridge, () => Modal(app, "Project Properties"));
        await bridge.Invoke(() => properties.StoreField.SetData(""));
        Press(Keys.kbEnter); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        var run = await Run(app, bridge, project, marked: true);
        await bridge.Invoke(() => { Assert.Null(Store(project)); Assert.All(run.Results, r => Assert.Equal("Passed", r.Functional)); });
        await Approve(app, bridge, await Review(app, bridge, "dialog/basic")); Press(Keys.kbAltA);
        await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => Assert.Single(VisualBaselineSet.Load(Store(project)!).Manifest.Baselines));
        await Close(app, bridge, true);
    });

    [Fact]
    public Task ChangedEvidenceAndFailedStorageApproveNothing() => Session(async (app, bridge, root, archive) =>
    {
        var project = await Open(app, bridge, archive);
        var run = await Run(app, bridge, project);
        await bridge.Invoke(() => Assert.True(project.SaveProject(false)));
        string cells = "", manifest = "";

        // The candidate changes between the review and the approval.
        await Approve(app, bridge, await Review(app, bridge, "80x25"));
        await bridge.Invoke(() =>
        {
            string folder = Assert.Single(Directory.GetDirectories(project.Native!.Session.WorkspacePath, "candidate-*"));
            File.AppendAllText(Directory.GetFiles(folder, "*.candidate.tvs1", SearchOption.AllDirectories).Single(), "x");
        });
        Press(Keys.kbAltA);
        await Wait(bridge, () => Modal(app, "Cannot Approve Baseline")); await Capture(bridge, "first-refused");
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => { Assert.Empty(Stores(project)); Assert.Null(Store(project)); Assert.False(project.Dirty); });

        // The manifest disappears: the store cannot be made.
        await Approve(app, bridge, await Review(app, bridge, "80x25"));
        await bridge.Invoke(() =>
        {
            manifest = Path.Combine(Directory.GetDirectories(project.Native!.Session.WorkspacePath, "candidate-*").Single(), "visual-baselines.json");
            File.Delete(manifest);
        });
        Press(Keys.kbAltA);
        await Wait(bridge, () => Modal(app, "Cannot Approve Baseline"));
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => { Assert.Empty(Stores(project)); Assert.Null(Store(project)); Assert.False(project.Dirty); });

        // The recorded capture itself is damaged: no review opens at all.
        await bridge.Invoke(() =>
        {
            var batch = Batch(project, run.Results[0]);
            cells = Path.Combine(batch.RunRoot, batch.Results.Single().Checkpoints[0].Cells);
            File.WriteAllBytes(cells, [1, 2, 3]);
        });
        Send(WorkbenchDialog.BaselineBrowse);
        var explorer = await Wait(bridge, () => app.DeskTop!.current as WorkbenchBaselineExplorer);
        await bridge.Invoke(() => { explorer.Reload(); Descendants(explorer).OfType<TInputLine>().Single().SetData("Unreadable"); });
        Press(Keys.kbAltL); await Settle(bridge); await bridge.Invoke(() => Assert.Contains(Rows(), r => r.Contains("Unreadable run | Dialog opens")));
        Press(Keys.kbEnter); await Wait(bridge, () => Modal(app, "Baseline Details")); await Capture(bridge, "first-damaged");
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => { Assert.Empty(Stores(project)); Assert.Null(Store(project)); });
        await Close(app, bridge, true);
    });
}
