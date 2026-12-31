using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpVision.Constants;
using TSharpWorkbench.Storage;
using TSharpWorkbench.Testing;
using TSharpWorkbench.Tests.Infrastructure;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

// Passed, Passed with warnings and Failed: one projection of the stored outcome and assertion results for every place that shows
// a result. The stored outcome, the exit code and the run format stay as they were.
[Collection("NonParallel")]
public sealed class ResultStatusTests
{
    private const string Pass = AssertionOutcomes.Pass, Fail = AssertionOutcomes.Fail, NotEvaluated = AssertionOutcomes.Unsupported;
    private const string Error = AssertionSeverity.Error, Warning = AssertionSeverity.Warning;

    private static ScenarioResult Result(string outcome, params (string Outcome, string Severity)[] checks) => new("sample/a", "80x25", outcome, "",
        [new("start", "80x25", "a.png", "a.tvs1", "a.json", "", "", "", checks.Select((c, i) => new AssertionResult("check-" + i, AssertionKinds.ScreenContains,
            c.Outcome, c.Severity, "", null, "", "sample/a", "start", "80x25", null)).ToArray(), [])], true, true, true);

    public static TheoryData<string, string, string, string, string, string, string> Statuses => new()
    {
        // stored outcome, first assertion, second assertion, status, run verdict
        { ScenarioOutcomes.Passed, Pass, Error, Pass, Warning, "Passed", "PASSED" },
        { ScenarioOutcomes.Passed, Pass, Error, Fail, Warning, "Passed with warnings", "PASSED WITH WARNINGS" },
        { ScenarioOutcomes.Passed, Pass, Error, NotEvaluated, Warning, "Passed", "PASSED" },
        { ScenarioOutcomes.Failed, Fail, Error, Pass, Warning, "FAILED", "FAILED" },
        { ScenarioOutcomes.Failed, Fail, Error, Fail, Warning, "FAILED", "FAILED" },
        { ScenarioOutcomes.TimedOut, Pass, Error, Fail, Warning, "TIMED OUT", "FAILED" },
        { ScenarioOutcomes.Aborted, Pass, Error, Fail, Warning, "CANCELLED", "CANCELLED" },
        { ScenarioOutcomes.Error, Pass, Error, Fail, Warning, "ERROR", "FAILED" },
        { ScenarioOutcomes.Blocked, Pass, Error, Fail, Warning, "BLOCKED", "BLOCKED" },
        { ScenarioOutcomes.Skipped, Pass, Error, Pass, Warning, "Skipped", "SKIPPED" },
    };

    [Theory, MemberData(nameof(Statuses))]
    public void WarningsChangeOnlyThePresentationOfAPassedExecution(string outcome, string first, string firstSeverity, string second, string secondSeverity,
        string status, string verdict)
    {
        var result = Result(outcome, (first, firstSeverity), (second, secondSeverity));
        var batch = new BatchResult("", [result]);
        Assert.Equal(status, ResultText.Execution(result));
        Assert.Equal(verdict, ResultText.RunVerdict(batch));
        Assert.Equal(outcome == ScenarioOutcomes.Passed ? 0 : 1, batch.ExitCode);
        bool warned = status == ScenarioStatus.PassedWithWarnings;
        // Problems only: the failures as before, and a passed execution only when a warning failed.
        bool failure = outcome is not (ScenarioOutcomes.Passed or ScenarioOutcomes.Skipped);
        Assert.Equal((failure, failure || warned), (WorkbenchResultsDialog.IsFailure(batch, result), WorkbenchResultsDialog.IsProblem(batch, result)));
        Assert.Equal(warned ? 1 : 0, ScenarioStatus.WithWarnings(batch));
        Assert.Equal(warned ? ScenarioStatus.PassedWithWarnings : outcome, ScenarioStatus.Of(result));
        // Run Explorer, project statistics and history use the same words.
        var entry = new WorkbenchMatrix.Entry("t", "T", result.ScenarioId, new("e", "E", "host", "NullDriver", 80, 25, "none"));
        var row = new WorkbenchMatrix.Result(entry, outcome, "", Functional: outcome, Visual: "Not requested", FailedWarnings: ScenarioStatus.FailedWarnings(result));
        Assert.Equal(outcome == ScenarioOutcomes.Error ? "Error" : ScenarioStatus.Of(result), row.Overall);
    }

    [Fact]
    public void CountsKeepWarningsInsideThePassedOnes()
    {
        var batch = new BatchResult("", [Result(ScenarioOutcomes.Passed, (Pass, Error)), Result(ScenarioOutcomes.Passed, (Fail, Warning), (Fail, Warning)), Result(ScenarioOutcomes.Failed, (Fail, Error))]);
        Assert.Equal("2 passed (1 with warnings) / 1 failed / 0 blocked", WorkbenchDialog.Counts(batch));
        Assert.Equal("FAILED", ResultText.RunVerdict(batch));
        // A baseline mismatch is worse than a warning and keeps its own name.
        Assert.Equal("Visual failed", WorkbenchMatrix.Aggregate("Passed", "Mismatch", 1));
        // An assertion that was not evaluated is neither passed nor a failed warning.
        var open = Result(ScenarioOutcomes.Passed, (Pass, Error), (Fail, Warning), (NotEvaluated, Warning));
        var overview = ResultText.Overview(new(Path.GetTempPath(), [open]), open, null, null, null).Select(r => r.Text).ToArray();
        Assert.Contains(overview, l => l.EndsWith("Passed with warnings (1 of 3 assertions passed, 1 failed with severity warning, 1 not evaluated)", StringComparison.Ordinal));
        Assert.Contains(overview, l => l.EndsWith("1 checkpoint, 3 assertions, 1 warning", StringComparison.Ordinal));
        Assert.Contains("1/3 warning", ResultText.Checkpoints(batch, open, null, 40)[1].Text);
    }

    // Results of a stored run: the filter, the focus and the details, with the run read back from its files.
    [LayoutSuggestionTests.EnvTargetFact("TSWB_PRODUCT_TARGET")]
    public async Task ProblemsOnlyListsWarningsOfAReopenedRun()
    {
        string root = Temp(), runs = Path.Combine(root, "runs"); Directory.CreateDirectory(root);
        try
        {
            string target = Environment.GetEnvironmentVariable("TSWB_PRODUCT_TARGET")!;
            string project = Path.Combine(root, "status.twproj");
            new WorkbenchProject { Name = "Status", Target = target, OutputRoot = runs, ScreenSizes = ["80x25"],
                ScenarioFiles = [Scenario(root, "clean", ("Count: 0", Error), ("Count: 0", Warning)), Scenario(root, "failed", ("Count: 9", Error)),
                    Scenario(root, "warned", ("Count: 0", Error), ("Count: 9", Warning))] }.Save(project);
            Assert.Equal(7, await global::Cli.RunAsync(["run", project, "--scenario", "status/clean,status/failed,status/warned"], new StringWriter(), new StringWriter()));
            string run = Directory.GetFiles(runs, "run.json", SearchOption.AllDirectories).Single();
            byte[] stored = File.ReadAllBytes(run);
            await Drive(120, 36, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Wait(bridge, () => app.Project is { Busy: false } p0 && p0.TestList.Strings.Count >= 1 ? p0 : null, 60);
                await bridge.Invoke(() => app.ActivateProject(WorkbenchProject.Load(project), project));
                var main = await Wait(bridge, () => app.Project is { Busy: false, ProjectPath: not null } p ? p : null, 60);
                Send(WorkbenchDialog.EarlierRun);
                var results = await Wait(bridge, () => main.ResultsWindow);
                string Row(int i) => results.ExecutionRows[i];
                int warned = -1;
                await bridge.Invoke(() =>
                {
                    Assert.Equal(3, results.ExecutionRows.Length);
                    Assert.Contains("(historical run)", results.HeaderText); Assert.Contains("2 passed (1 with warnings) / 1 failed", results.HeaderText);
                    Assert.Contains("FAILED", Row(results.ExecutionsList.focused));       // the default focus is still the failure
                    warned = Array.FindIndex(results.ExecutionRows, r => r.Contains("Passed with warnings"));
                    Assert.Equal(results.ExecutionsList.focused + 1, warned);
                });
                Press(Keys.kbDown);
                await Until(bridge, () => results.InspectorRows.Any(r => r.StartsWith("Functional Passed with warnings", StringComparison.Ordinal)));
                Press(Keys.kbAltL); await Until(bridge, () => results.ProblemsOnly && results.ExecutionRows.Length == 2);
                await Capture(bridge, "results-problems-only");
                await bridge.Invoke(() =>
                {
                    Assert.DoesNotContain(results.ExecutionRows, r => r.Contains("status/clean"));
                    Assert.Contains("Passed with warnings", Row(results.ExecutionsList.focused));  // the selected execution stays selected
                    Assert.Contains(results.InspectorRows, r => r.StartsWith("Functional Passed with warnings", StringComparison.Ordinal));
                    Assert.Contains("3 executions, 1 with problems, 1 passed with warnings", Text());
                    results.Reload();
                    Assert.True(results.ProblemsOnly); Assert.Contains("Passed with warnings", Row(results.ExecutionsList.focused));
                });
                Press(Keys.kbAltA); await Until(bridge, () => !results.ProblemsOnly && results.ExecutionRows.Length == 3);
                await bridge.Invoke(() => Assert.Equal(warned, results.ExecutionsList.focused));
            });
            Assert.Equal(stored, File.ReadAllBytes(run));
        }
        finally { Delete(root); }
    }

    private static string Text() { var s = ScreenSnapshot.CopyRoot(); return new string(Enumerable.Range(0, s.Width * s.Height).Select(i => s[i % s.Width, i / s.Width].Character).ToArray()); }

    private static string Scenario(string root, string name, params (string Text, string Severity)[] checks)
    {
        string path = Path.Combine(root, name + ".scenario.json");
        File.WriteAllText(path, new JsonObject
        {
            ["schema"] = "tsharpworkbench.scenario", ["version"] = 1, ["id"] = "status/" + name, ["title"] = "Status " + name, ["description"] = "Result status",
            ["backend"] = "proxy-logical", ["expectedOutcome"] = "passed",
            ["steps"] = new JsonArray(new JsonObject { ["kind"] = "checkpoint", ["id"] = "start", ["assertions"] = new JsonArray(checks.Select((c, i) =>
                (JsonNode)new JsonObject { ["id"] = "check-" + i, ["kind"] = "screen-contains", ["text"] = c.Text, ["severity"] = c.Severity }).ToArray()) }),
        }.ToJsonString());
        return path;
    }

    [LayoutSuggestionTests.EnvTargetFact("TSWB_PRODUCT_TARGET")]
    public async Task CommandLineReportsWarningsWithoutChangingItsExitCode()
    {
        string root = Temp(); Directory.CreateDirectory(root);
        try
        {
            string project = Path.Combine(root, "status.twproj");
            new WorkbenchProject { Target = Environment.GetEnvironmentVariable("TSWB_PRODUCT_TARGET")!, OutputRoot = Path.Combine(root, "runs"), ScreenSizes = ["80x25"],
                ScenarioFiles = [Scenario(root, "clean", ("Count: 0", Error), ("Count: 0", Warning)), Scenario(root, "warned", ("Count: 0", Error), ("Count: 9", Warning)),
                    Scenario(root, "failed", ("Count: 9", Error)), Scenario(root, "both", ("Count: 9", Warning), ("Count: 9", Error))] }.Save(project);
            async Task<(int Code, string Out, string Error, BatchResult Batch, JsonElement Json)> RunCli(string ids)
            {
                var output = new StringWriter(); var error = new StringWriter();
                int code = await global::Cli.RunAsync(["run", project, "--scenario", ids, "--verbose"], output, error);
                string folder = output.ToString().Split('\n').Single(l => l.StartsWith("Artifacts: ", StringComparison.Ordinal))["Artifacts: ".Length..].Trim();
                return (code, output.ToString(), error.ToString(), WorkbenchRunHistory.Load(Path.Combine(folder, "run.json")).Batch,
                    JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "run.json"))).RootElement);
            }
            var clean = await RunCli("status/clean");
            Assert.Equal(0, clean.Code); Assert.DoesNotContain("warning", clean.Out, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(0, clean.Json.GetProperty("passedWithWarnings").GetInt32());

            var warned = await RunCli("status/clean,status/warned");
            Assert.Equal(0, warned.Code);
            Assert.Contains("Passed: 2; Skipped: 0; Other: 0;", warned.Out);
            Assert.Contains("Passed with warnings: 1 of the passed; failed warning assertions: 1 (they do not change the exit code).", warned.Out);
            Assert.Contains("[FAIL/warning] start (80x25) check-1", warned.Error);
            // The run on disk: the stored outcome stays Passed, the counts are additions, and a reopened run shows the same status.
            Assert.Equal((2, 1, 1), (warned.Json.GetProperty("passed").GetInt32(), warned.Json.GetProperty("passedWithWarnings").GetInt32(),
                warned.Json.GetProperty("assertions").GetProperty("failedWarnings").GetInt32()));
            Assert.All(warned.Batch.Results, r => Assert.Equal(ScenarioOutcomes.Passed, r.Outcome));
            Assert.Equal(["Passed", "Passed with warnings"], warned.Batch.Results.Select(ResultText.Execution).Order());
            string report = File.ReadAllText(Path.Combine(warned.Batch.RunRoot, "report.md"));
            Assert.Contains("Result: **PASS**", report); Assert.Contains("1 of them with warnings (1 failed assertion(s) of severity warning)", report);
            Assert.Contains("| `status/warned` | 80x25 | Passed with warnings |", report); Assert.Contains("| `status/clean` | 80x25 | Passed |", report);

            var failed = await RunCli("status/failed,status/both");
            Assert.Equal(7, failed.Code); // the existing project exit code of an assertion failure
            Assert.All(failed.Batch.Results, r => Assert.Equal("FAILED", ResultText.Execution(r)));
            Assert.Equal(0, failed.Json.GetProperty("passedWithWarnings").GetInt32());
            Assert.DoesNotContain("Passed with warnings", failed.Out);
        }
        finally { Delete(root); }
    }

    [LayoutSuggestionTests.EnvTargetFact("TSWB_PRODUCT_TARGET")]
    public async Task ProjectRunsShowWarningsAndDeriveThemForOlderHistory()
    {
        string root = Temp(), archive = Path.Combine(root, "Status.tsw"); Directory.CreateDirectory(root);
        string? previous = NativeProject.WorkspaceRoot;
        NativeProject.WorkspaceRoot = Path.Combine(root, "work");
        try
        {
            using (var native = NativeProject.Create(archive, "Status"))
            {
                native.Attach(Scenario(root, "warned", ("Count: 0", Error), ("Count: 9", Warning)));
                native.Attach(Scenario(root, "failed", ("Count: 0", Warning), ("Count: 9", Error)));
                native.Store(native.Read() with { Target = Environment.GetEnvironmentVariable("TSWB_PRODUCT_TARGET")!, OutputRoot = Path.Combine(root, "runs") });
                native.Session.PutEnvironment(new("local", "Local", "host", "NullDriver", 80, 25, "none"));
                foreach (string name in new[] { "warned", "failed" }) native.Session.PutTest(new(name, "Status " + name, "", "", "status/" + name, ["local"]));
                native.Session.Close(CloseChoice.Save);
            }
            await Drive(120, 36, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Wait(bridge, () => app.Start);
                await bridge.Invoke(() => Assert.True(app.OpenNativeProject(archive)));
                var project = await Loaded(app, bridge, 2);
                await Wait(bridge, () => app.Overview); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
                Send(WorkbenchTestExplorer.Command); await Wait(bridge, () => project.TestExplorer);
                await bridge.Invoke(() => { project.MarkedTests.Add("warned"); project.MarkedTests.Add("failed"); });
                Press(Keys.kbF5); await Wait(bridge, () => Modal(app, "Configure Test Run")); Press(Keys.kbAltS);
                await Until(bridge, () => !project.Busy && project.Native!.Session.ListArtifacts("runs/").Any(p => p.EndsWith("/matrix.json")), 60);
                await bridge.Invoke(() =>
                {
                    Assert.Contains("1 Failed, 1 Passed with warnings", project.MatrixProgress);
                    Assert.Contains("1 Failed, 1 Passed with warnings", Assert.Single(project.OverviewRuns()));
                    // The index as an earlier Workbench wrote it: the count is read from the archived execution.
                    var session = project.Native!.Session;
                    string index = session.ListArtifacts("runs/").Single(p => p.EndsWith("/matrix.json"));
                    var json = JsonNode.Parse(File.ReadAllText(session.ResolveArtifact(index)))!;
                    foreach (var result in json["results"]!.AsArray()) Assert.True(result!.AsObject().Remove("failedWarnings"));
                    using var older = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(json));
                    session.PutArtifact(index, older);
                    Assert.Contains("1 Failed, 1 Passed with warnings", Assert.Single(project.OverviewRuns()));
                });
                await Capture(bridge, "run-explorer-warnings");
                await bridge.Invoke(() => Assert.Contains("Passed with warnings Passed", Text()));
                await bridge.Invoke(() => Descendants((TGroup)app.DeskTop!.current!).OfType<TListBox>().Single().FocusItemNum(1));
                Press(Keys.kbEnter); await Wait(bridge, () => Modal(app, "Execution Details"));
                await bridge.Invoke(() => Assert.Contains("Overall: Passed with warnings (1 failed warning assertion)", Text()));
                await Capture(bridge, "execution-details-warnings");
                Press(Keys.kbAltO);
                var results = await Wait(bridge, () => app.DeskTop!.current as WorkbenchResultsDialog);
                await bridge.Invoke(() =>
                {
                    Assert.Contains("Overall   PASSED WITH WARNINGS", results.HeaderText);
                    Assert.Contains("1 passed (1 with warnings)", results.HeaderText);
                    Assert.StartsWith(" +  Passed with warnings ", Assert.Single(results.ExecutionRows));
                    Assert.False(WorkbenchResultsDialog.IsFailure(results.Batch, results.Batch.Results[0]));
                });
                await Capture(bridge, "results-warnings");
                // The archived run of the warning alone is found with Problems only.
                Press(Keys.kbAltL); await Until(bridge, () => results.ProblemsOnly);
                await bridge.Invoke(() =>
                {
                    Assert.StartsWith(" +  Passed with warnings ", Assert.Single(results.ExecutionRows));
                    Assert.Contains("1 execution, 0 with problems, 1 passed with warnings", Text());
                });
            }, showStart: true);
        }
        finally { NativeProject.WorkspaceRoot = previous; Delete(root); }
    }
}
