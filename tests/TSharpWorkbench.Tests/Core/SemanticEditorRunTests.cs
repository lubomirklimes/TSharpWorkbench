using System.Text.Json;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;
using static TSharpWorkbench.Tests.SemanticAuthoring;

namespace TSharpWorkbench.Tests.Core;

/// <summary>
/// The whole way: the steps are written with the keys of the Scenario Editor, saved, and run from the Workbench (F5) against the
/// prepared SemanticTarget. No JSON is written here except the scenario with one checkpoint the user starts from.
/// </summary>
[Collection("NonParallel")]
[Trait("Category", "Semantic")]
public sealed class SemanticEditorRunTests
{
    internal sealed class SemanticTargetFactAttribute : FactAttribute
    {
        public SemanticTargetFactAttribute() { if (Prepared is null) Skip = "Set TSWB_SEMANTIC_TARGET to a prepared SemanticTarget.exe built with TSharpVision 2.0 (docs/build.md)."; }
    }
    internal static string? Prepared => Environment.GetEnvironmentVariable("TSWB_SEMANTIC_TARGET");
    internal static string? Outcome(JsonElement step) => step.GetProperty("result").GetProperty("outcome").GetString();
    private const string Secret = "Hunter2zz";

    internal const string Start = """{"kind":"checkpoint","id":"start"}""";

    /// <param name="steps">What the scenario has before it is opened in the editor.</param>
    internal static async Task Session(Func<WorkbenchApp, Bridge, SemanticAuthoring, WorkbenchScenarioEditorWindow, Task> author, string verdict, Action<ScenarioResult, JsonElement[], string> check, string steps = Start)
    {
        string root = Temp(), runs = Path.Combine(root, "runs"), scenario = Path.Combine(root, "made.scenario.json");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(scenario, $$"""{"schema":"tsharpworkbench.scenario","version":1,"id":"semantic/made","title":"Made in the editor","description":"d","backend":"proxy-logical","expectedOutcome":"passed","steps":[{{steps}}]}""");
            string project = Path.Combine(root, "made.twproj");
            var made = new WorkbenchProject { Name = "Made", Target = Prepared!, OutputRoot = runs, ScenarioFiles = [scenario], ScreenSizes = ["80x25"] };
            made.Save(project);
            await Drive(100, 32, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Loaded(app, bridge, 1);
                await bridge.Invoke(() => app.ActivateProject(WorkbenchProject.Load(project), project));
                var main = await Wait(bridge, () => app.Project is { Busy: false, ProjectPath: not null } p ? p : null, 60);
                var editor = await Wait(bridge, () => main.OpenScenarioEditor(scenario));
                await bridge.Invoke(() => { editor.Select(); editor.Steps.Select(); });
                await author(app, bridge, new(app, bridge), editor);
                Press(Keys.kbCtrlS); await Until(bridge, () => !editor.Document.Dirty);
                await Until(bridge, () => !main.Busy && main.TestList.Strings.Contains("Made in the editor"), 60);
                await bridge.Invoke(() => { editor.CloseApproved(); main.TestList.Toggle("semantic/made"); });
                Press(Keys.kbF5);
                await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchRunDialog ?? (object?)(app.DeskTop!.TopView() as WorkbenchRunBasicDialog));
                Press(Keys.kbEnter);
                var notice = await Wait(bridge, () => app.Notifications.History.FirstOrDefault(n => n.Message.StartsWith("Run finished")), 90);
                Assert.StartsWith("Run finished: " + verdict, notice.Message);
                await Until(bridge, () => !main.Busy, 60);
                await Settle(bridge);
                await bridge.Invoke(() => Assert.DoesNotContain(app.Notifications.History, n => (n.Message + n.Details).Contains(Secret)));
            });
            string run = Assert.Single(Directory.GetDirectories(runs, "run-*"));
            var evidence = JsonDocument.Parse(File.ReadAllText(Assert.Single(Directory.GetFiles(run, "*.semantic.json", SearchOption.AllDirectories)))).RootElement.GetProperty("steps").EnumerateArray().ToArray();
            if (Environment.GetEnvironmentVariable("TSWB_PROJECT_INFORMATION_CAPTURE") is { Length: > 0 } keep)
            {
                Directory.CreateDirectory(keep);
                foreach (string file in Directory.GetFiles(run, "*.semantic.json").Append(scenario)) File.Copy(file, Path.Combine(keep, verdict + "-" + Path.GetFileName(file)), true);
            }
            var result = Assert.Single(WorkbenchRunHistory.Load(Path.Combine(run, "run.json")).Batch.Results);
            check(result, evidence, run);
        }
        finally { Delete(root); }
    }

    [SemanticTargetFact]
    public Task StepsMadeInTheEditorRunAgainstTheRealTarget() => Session(async (app, bridge, keys, editor) =>
    {
        Level[] Name(string name) => [new(name)];
        Level dialog = new("details-dialog"), beta = new(Role: "ListItem", Text: "Beta");
        await keys.Expect(Name("status"), states: ["visible"]);
        await keys.Perform(Name("customer"), "setText", "Ada");
        await keys.Expect(Name("customer"), value: "Ada", states: ["enabled", "!password"]);
        await keys.Perform(Name("note"), "setText", Secret);
        await keys.Perform(Name("customer"), "setText");
        await keys.Expect(Name("customer"), value: "");
        await keys.Perform([new(Key: "high"), new("gauge")], "invoke");
        await keys.Expect([new("gauge", Role: "Custom")], value: "20");
        await keys.Perform([beta, new("orders")], "select", outcome: "unverifiable");
        await keys.Perform([beta, new("orders")], "select", identity: "position");
        await keys.Expect([beta, new("orders")], states: ["selected"]);
        await keys.Perform(Name("archive"), "invoke", outcome: "disabled");
        await keys.Perform([new(Role: "Button", Text: "Same")], "invoke", outcome: "ambiguous");
        await keys.Perform(Name("missing"), "invoke", outcome: "notFound");
        await keys.Perform(Name("direct"), "invoke", completion: "accepted");
        await keys.Expect([dialog], states: ["modal"], modal: "any");
        await keys.Perform([new("quantity"), dialog], "setText", "12");
        await keys.Perform([new(Role: "Button", Text: "OK"), dialog], "invoke");
        await keys.Expect(null, modal: "none");
        await keys.Perform(Name("load"), "invoke");
        await keys.Expect([new("status", Text: "Loaded 3 orders")], wait: "4000");
    }, "PASSED", (result, steps, run) =>
    {
        Assert.Equal(ScenarioOutcomes.Passed, result.Outcome);
        Assert.Equal(["found", "success", "found", "success", "success", "found", "success", "found", "unverifiable", "success", "found", "disabled", "ambiguous", "notFound", "success", "found", "success", "success", "found", "success", "found"],
            steps.Take(21).Select(Outcome));
        // The accepted action is waited for at the end of the scenario, as a row of its own.
        Assert.Equal(22, steps.Length); Assert.All(steps, s => Assert.True(s.GetProperty("result").GetProperty("met").GetBoolean()));
        // What was typed into the field reaches the target and no file of the run.
        Assert.DoesNotContain(Directory.GetFiles(run, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".json" or ".html" or ".log" or ".xml" or ".md"), f => File.ReadAllText(f).Contains(Secret));
    });

    [SemanticTargetFact]
    public Task AnAmbiguousTargetFailsAndNothingIsSentInstead() => Session(async (app, bridge, keys, editor) =>
    {
        await keys.Perform([new(Role: "Button", Text: "Same")], "invoke");
        await keys.Expect(null, modal: "any");
    }, "FAILED", (result, steps, run) =>
    {
        // Both buttons open the dialog; the run stops at the first step and neither was pressed.
        Assert.Equal(ScenarioOutcomes.Failed, result.Outcome); Assert.Contains("ambiguous", result.Reason);
        Assert.Equal("ambiguous", Outcome(Assert.Single(steps)));
    });
}
