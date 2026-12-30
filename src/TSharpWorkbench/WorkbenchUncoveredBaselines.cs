using System.Text.Json;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;

// A captured checkpoint of a project run that no project baseline covers: the first baseline of a new project, or a further
// test, checkpoint or grid later. The candidate is derived from the recorded capture by the ordinary visual gate, into a
// private folder that is removed when the review closes. The run evidence and the project stay unchanged until approval.
internal sealed class UncoveredCandidate : IDisposable
{
    internal string Folder { get; }
    internal VisualBaselineSet Set { get; }
    internal string Key { get; }

    private UncoveredCandidate(string folder, VisualBaselineSet set, string key) { Folder = folder; Set = set; Key = key; }

    internal static UncoveredCandidate Create(string workspace, VisualBaselineSet? store, BatchResult batch, ScenarioResult result,
        CheckpointResult checkpoint, WorkbenchMatrix.Result recorded)
    {
        string folder = Path.Combine(workspace, "candidate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string manifest = Path.Combine(folder, "visual-baselines.json");
            string purpose = string.IsNullOrWhiteSpace(recorded.Entry.Title) ? result.ScenarioId : recorded.Entry.Title;
            File.WriteAllBytes(manifest, JsonSerializer.SerializeToUtf8Bytes(
                Extend(store?.Manifest, result.ScenarioId, checkpoint.Checkpoint, GridKey(result, checkpoint), purpose), ScenarioRunner.Json));
            var set = VisualBaselineSet.Load(manifest);
            byte[] cells = File.ReadAllBytes(WorkbenchDialog.SafeArtifact(batch.RunRoot, checkpoint.Cells));
            if (ScreenSnapshot.Hash(cells) != checkpoint.CellsHash) throw new ArgumentException("The captured cells changed since the run. Nothing can be approved.");
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(WorkbenchDialog.SafeArtifact(batch.RunRoot, checkpoint.Metadata)));
            var target = metadata.RootElement.GetProperty("target");
            string driver = metadata.RootElement.GetProperty("driver").GetString()!;
            var identity = new TargetIdentity(target.GetProperty("assembly").GetString()!, target.GetProperty("version").GetString(),
                null, null, null, driver, 0, 0);
            var scenario = new ScenarioDescriptor(result.ScenarioId, result.ScenarioId, "", "", ScenarioGrid.Standard, []);
            // The environment the capture records, not the one of this machine: evidence of another OS fills its own slot.
            var gate = new VisualGate(set, folder, new BaselineEnvironment(Platform(recorded.ActualOs), driver, BaselineEnvironment.LogicalCapture));
            var visual = Task.Run(() => gate.EvaluateAsync(scenario, checkpoint.Checkpoint, checkpoint.Size, result.Size, ScreenSnapshot.Deserialize(cells),
                "capture", NormalizationContext.FromFixture(null), identity)).GetAwaiter().GetResult()
                ?? throw new ArgumentException("This checkpoint cannot be compared.");
            if (visual.Candidate is null) throw new ArgumentException(visual.Reason);
            return new(folder, set, visual.Baseline);
        }
        catch { Remove(folder); throw; }
    }

    internal static string GridKey(ScenarioResult r, CheckpointResult c) => c.Size == r.Size ? c.Size : c.Size + "-from-" + r.Size;

    // The existing policy is kept as it is; only the one definition is added.
    private static VisualBaselineManifest Extend(VisualBaselineManifest? manifest, string scenario, string checkpoint, string grid, string purpose)
    {
        var entries = (manifest?.Baselines ?? []).ToList();
        int same = entries.FindIndex(e => e.Scenario == scenario && e.Checkpoint == checkpoint && e.ExecutionScenario is null && e.Grids.Length < 16);
        if (same >= 0) entries[same] = entries[same] with { Grids = [.. entries[same].Grids, grid] };
        else entries.Add(new(scenario, checkpoint, [grid], purpose));
        return manifest is null ? new(VisualBaselineSet.ManifestFormat, [], [.. entries]) : manifest with { Baselines = [.. entries] };
    }

    internal static string Platform(string? os) => os?.ToLowerInvariant() switch
    { "windows" => "Windows", "linux" => "Linux", "macos" => "macOS", _ => throw new ArgumentException("The run does not record its operating system. Run the test again.") };

    private static void Remove(string folder)
    {
        try { Directory.Delete(folder, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
    public void Dispose() => Remove(Folder);
}

internal sealed partial class WorkbenchDialog
{
    // The project-owned store: true with null when the project has none yet, false for an external or unreadable one.
    private bool TryOwnedStore(out VisualBaselineSet? store)
    {
        store = null;
        if (Native is null) return false;
        if (projectDefaults.BaselineStore is not { } manifest) return true;
        try
        {
            if (Native.OwnedBaselineArtifact(manifest) is null) return false;
            store = VisualBaselineSet.Load(manifest);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    // Explicit identity mappings stay with the runner, which alone can validate their fixture binding.
    private Func<ScenarioResult, CheckpointResult, bool> UncoveredBy(BatchResult batch)
    {
        if (batch.Driver != "NullDriver" || !TryOwnedStore(out var store)) return (_, _) => false;
        return (r, c) => c.Visual is null && (store is null ||
            store.FindForExecution(r.ScenarioId, c.Checkpoint, UncoveredCandidate.GridKey(r, c)) is null &&
            !store.Manifest.Baselines.Any(e => e.ExecutionScenario is not null && (e.Execution == r.ScenarioId || e.Scenario == r.ScenarioId)));
    }

    private static string CaptureKey(ScenarioResult r, CheckpointResult c) =>
        VisualBaselineSet.Key(r.ScenarioId, c.Checkpoint, UncoveredCandidate.GridKey(r, c));

    // Baseline Explorer: the newest capture of each test and environment that no baseline covers yet.
    private IEnumerable<WorkbenchBaselineExplorer.Row> UncoveredRows()
    {
        if (Native is not { } native || !TryOwnedStore(out _)) return [];
        var rows = new List<WorkbenchBaselineExplorer.Row>();
        foreach (var (run, result) in ReadMatrixHistory().SelectMany(run => run.Results.Select(result => (run, result)))
            .Where(x => x.result.Report is not null).DistinctBy(x => (x.result.Entry.TestId, x.result.Entry.Environment.Id)))
        {
            try
            {
                var batch = WorkbenchRunHistory.Load(native.Session.ResolveArtifact(result.Report!)).Batch;
                var uncovered = UncoveredBy(batch);
                foreach (var execution in batch.Results)
                foreach (var checkpoint in execution.Checkpoints.Where(c => uncovered(execution, c)))
                    rows.Add(new($"Missing, candidate | {execution.ScenarioId} / {checkpoint.Checkpoint} | {UncoveredCandidate.GridKey(execution, checkpoint)} | {UncoveredCandidate.Platform(result.ActualOs)} / {result.ActualDriver} / logical",
                        $"No approved baseline. Run {run.Id}, Test {result.Entry.Title}, requested profile {result.Entry.Environment.Name}", result.Report, CaptureKey(execution, checkpoint)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
            { rows.Add(new("Unreadable run | " + result.Entry.Title, ex.Message)); }
        }
        return rows;
    }

    // The same inspection, confirmation and approval as for a kept candidate. Only a successful approval writes: the store with
    // the approved baseline enters the project as one unit, then the project refers to it. Save commits both.
    private void ReviewUncovered(BatchResult batch, ScenarioResult r, CheckpointResult c, WorkbenchMatrix.Result recorded)
    {
        const string store = "Project-owned baseline store", title = "Cannot Approve Baseline";
        var native = Native!;
        if (!TryOwnedStore(out var owned)) throw new ArgumentException("The baseline store of this project cannot be read.");
        string? policy = owned is null ? null : ScreenSnapshot.Hash(File.ReadAllBytes(owned.ManifestPath));
        using var candidate = UncoveredCandidate.Create(native.Session.WorkspacePath, owned, batch, r, c, recorded);
        var review = CandidateReview.Load(new BatchResult(candidate.Folder, []) { Driver = batch.Driver }, candidate.Set, candidate.Key)
            with { RunName = Path.GetFileName(batch.RunRoot), CandidatePng = Path.Combine(batch.RunRoot, c.Png) };
        if (recorded.ActualDriver != review.Environment.Driver || recorded.Entry.ScenarioId != r.ScenarioId)
            throw new ArgumentException("Candidate identity does not match the recorded execution and checkpoint. Nothing was approved.");
        bool approve;
        using (var dialog = new WorkbenchCandidateDialog(desktop, review, store, png => OpenPath(png, false), true, owned is null))
            approve = desktop.ExecView(dialog) == Views.cmYes && dialog.Confirm.value == 1;
        if (!approve) { Status("Candidate review closed; nothing was approved."); return; }
        if (!WorkbenchBaselineDialogs.Confirm(desktop, review, store, true)) { Status("Approval cancelled; nothing was approved."); return; }
        if (busy && activeRequest is not null)
        { Fail(title, "A run is active and reads the baseline store. Wait for the run to finish, then approve. Nothing was written.", null); return; }
        try
        {
            if (review.Changed(candidate.Set) is { } changed) throw new ArgumentException(changed);
            if (owned is null ? projectDefaults.BaselineStore is not null
                : !WorkbenchPreferences.SamePath(owned.ManifestPath, projectDefaults.BaselineStore) || ScreenSnapshot.Hash(File.ReadAllBytes(owned.ManifestPath)) != policy)
                throw new ArgumentException("The project baseline policy changed. Review the candidate again.");
            string prefix = "baselines/approval-" + Guid.NewGuid().ToString("N");
            native.Session.AdoptBaselineStore(owned?.ManifestPath ?? candidate.Set.ManifestPath, staged =>
            {
                File.Copy(candidate.Set.ManifestPath, staged, true);
                VisualBaselineSet.Load(staged).Approve(candidate.Folder, [review.Key], "approve-1", false);
                ValidateAdoptedStore(staged);
            }, prefix);
            string manifest = native.Session.ResolveArtifact(prefix + "/visual-baselines.json");
            WorkbenchProject Use(WorkbenchProject p) => owned is null ? p with { BaselineStore = manifest, TestType = "visual", VisualBehavior = "compare" } : p with { BaselineStore = manifest };
            native.Store(Use(CaptureProject()));
            projectDefaults = Use(projectDefaults);
            sessionRun = Use(sessionRun);
            RefreshNativeTitle(); UpdateHeader();
            baselineExplorer?.Reload();
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or System.Data.Common.DbException)
        {
            Fail(title, ex.Message.ReplaceLineEndings(" ") + " The project's baselines are unchanged.", ex.ToString());
            return;
        }
        resultsWindow?.Reload();
        Status($"Approved the baseline of {review.Key} from {review.RunName} in the project. Save the project, then run the test again to compare.");
        resultsWindow?.SetNote($"Approved just now: {review.Key}. Run again to compare.");
    }
}
