using System.Security.Cryptography;
using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>A .twproj becomes a new .tsw: same scenarios, groups and default selection as on the command line; the source stays as it is.</summary>
/// <remarks>TSWB_IMPORT_PROJECTS: full paths of real projects, separated by ';', to be imported as well.</remarks>
[Collection("NonParallel")]
public sealed class ProjectImportTests
{
    private static string Scenario(string id, string group, string title) => $$"""
        {"schema":"tsharpworkbench.scenario","version":1,"id":"{{id}}","title":"{{title}}","description":"About {{title}}","group":"{{group}}","backend":"proxy-logical","expectedOutcome":"passed","steps":[{"kind":"checkpoint","id":"end"}]}
        """;

    // Files outside the folder of the project, a target that does not exist, and one group that is not selected by default.
    private static string Sample(string root, Action<JsonObject>? change = null)
    {
        string folder = Path.Combine(root, "source", "project"), scenarios = Path.Combine(root, "source", "scenarios", "deep");
        Directory.CreateDirectory(folder); Directory.CreateDirectory(scenarios);
        File.WriteAllText(Path.Combine(scenarios, "one.json"), Scenario("app/one", "functional/a", "First"));
        File.WriteAllText(Path.Combine(scenarios, "two.json"), Scenario("app/two", "functional/b", "Second"));
        File.WriteAllText(Path.Combine(scenarios, "bad.json"), Scenario("app/defect", "defects/known", "Defect"));
        var project = new JsonObject
        {
            ["schema"] = "TSharpVision.TestWorkbench", ["version"] = 1, ["name"] = "Sample", ["target"] = "../bin/App.exe", ["proxyBackend"] = "NullDriver",
            ["outputRoot"] = "../runs", ["screenSizes"] = new JsonArray("80x25", "120x36"), ["scenarioTimeout"] = 77, ["targetArguments"] = new JsonArray("--demo"),
            ["scenarioFiles"] = new JsonArray("../scenarios/deep/one.json", "../scenarios/deep/two.json", "../scenarios/deep/bad.json"), ["selectedIds"] = new JsonArray("app/one", "app/two")
        };
        change?.Invoke(project);
        string path = Path.Combine(folder, "sample.twproj"); File.WriteAllText(path, project.ToJsonString());
        return path;
    }
    private static string Hashes(string folder) => string.Join('\n', Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Select(f => f + " " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));

    // What both the new project and the command line make of the source.
    private static void Agrees(WorkbenchDialog main, string source)
    {
        var project = WorkbenchProject.Load(source);
        var documents = project.ScenarioFiles.Select(f => ScenarioFiles.Inspect(f).Document!.Scenario).ToDictionary(s => s.Id);
        var session = main.Native!.Session;
        Assert.Equal(documents.Keys.Order(StringComparer.Ordinal), session.Scenarios.Select(s => s.Id).Order(StringComparer.Ordinal));
        Assert.Equal(documents.Keys.Order(StringComparer.Ordinal), session.Tests.Select(t => t.ScenarioId).Order(StringComparer.Ordinal));
        Assert.Equal(project.SelectedIds.Order(StringComparer.Ordinal), session.Tests.Where(t => main.MarkedTests.Contains(t.Id)).Select(t => t.ScenarioId).Order(StringComparer.Ordinal));
        Assert.All(session.Tests, t => { Assert.Equal(documents[t.ScenarioId].Name, t.Title); Assert.Equal(documents[t.ScenarioId].Group, main.ScenarioGroup(t.ScenarioId)); });
        var now = main.CaptureProject();
        Assert.Equal((project.Name, project.Target, project.OutputRoot, project.ScenarioTimeout), (now.Name, now.Target, now.OutputRoot, now.ScenarioTimeout));
        Assert.Equal(project.TargetArguments, now.TargetArguments); Assert.Equal(project.ScreenSizes, now.ScreenSizes);
        Assert.Equal(project.SelectedIds.Order(StringComparer.Ordinal), now.SelectedIds.Order(StringComparer.Ordinal));
    }

    // With the keys of a user, from the Start Page.
    [Fact]
    public async Task ImportCreatesANewProjectThatAgreesWithTheCommandLine()
    {
        string root = Temp(), home = Path.Combine(root, "home"), source = Sample(root), before = Hashes(Path.Combine(root, "source")), expected = Path.Combine(home, "Sample", "Sample.tsw");
        try
        {
            await Drive(80, 25, root, home, async (app, bridge) =>
            {
                await Wait(bridge, () => app.Start);
                await Capture(bridge, "import-start-page");
                Press(Keys.kbAltI);
                var picker = (TFileDialog)await Wait(bridge, () => Modal(app, "Import project"));
                await bridge.Invoke(() => picker.fileName!.SetData("")); SemanticAuthoring.Type(source); Press(Keys.kbEnter);
                var target = (TFileDialog)await Wait(bridge, () => Modal(app, "Import as new project"));
                await bridge.Invoke(() => { Assert.Equal(expected, target.fileName!.Data); Assert.False(File.Exists(expected)); });
                Press(Keys.kbEnter);
                await Until(bridge, () => app.Project?.Native is not null && File.Exists(expected) && !app.Project.Dirty);
                await Wait(bridge, () => app.Overview); await Capture(bridge, "import-done"); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
                await Until(bridge, () => app.Notifications.History.Any(n => n.Message.StartsWith("Imported 3 scenarios of sample.twproj", StringComparison.Ordinal)));
                await bridge.Invoke(() =>
                {
                    Agrees(app.Project!, source);
                    Assert.Equal(["Headless 120x36", "Local headless"], app.Project!.Native!.Session.Environments.Select(e => e.Name).Order());
                    Assert.Contains(app.Notifications.History, n => n.Message.Contains("target is missing"));
                    Assert.Contains("defects/known: 1 (0 marked)", app.Notifications.History.Single(n => n.Message.StartsWith("Imported 3", StringComparison.Ordinal)).Details);
                });
                // Closed and opened as any other .tsw: the same default again.
                await bridge.Invoke(() => Command(app, WorkbenchApp.CloseProject)); await Until(bridge, () => app.Project is null);
                await bridge.Invoke(() => Assert.True(app.OpenNativeProject(expected)));
                await bridge.Invoke(() => { Agrees(app.Project!, source); Assert.False(app.Project!.Dirty); });
            }, showStart: true);
            Assert.Equal(before, Hashes(Path.Combine(root, "source")));
            Assert.False(Directory.Exists(Path.Combine(root, "source", "runs")), "an import starts nothing");
        }
        finally { Delete(root); }
    }

    // A group that is not part of the default: shown by the filter, marked with one button, without marking the rest.
    [Fact]
    public async Task AGroupOutsideTheDefaultIsMarkedByItself()
    {
        string root = Temp(), source = Sample(root), path = Path.Combine(root, "group.tsw");
        try
        {
            await Drive(80, 25, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Wait(bridge, () => app.Start); Press(Keys.kbEsc); await Until(bridge, () => app.Start is null);
                await bridge.Invoke(() => Assert.True(app.ImportJsonProject(source, path)));
                await Wait(bridge, () => app.Overview); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
                await bridge.Invoke(() => Command(app, WorkbenchTestExplorer.Command));
                await Wait(bridge, () => app.Project!.TestExplorer);
                Press(Keys.kbAltL); await Until(bridge, () => app.Project!.MarkedTests.Count == 0);
                Press(Keys.kbAltU); await Settle(bridge); Press(Keys.kbHome); SemanticAuthoring.Type("d"); await Settle(bridge); Press(Keys.kbAltA); await Settle(bridge);
                Press(Keys.kbAltS); await Until(bridge, () => app.Project!.MarkedTests.Count > 0);
                await Capture(bridge, "import-test-explorer-group");
                await bridge.Invoke(() => Assert.Equal(["app/defect"], app.Project!.Native!.Session.Tests.Where(t => app.Project.MarkedTests.Contains(t.Id)).Select(t => t.ScenarioId)));
            }, showStart: true);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task WhatCannotBeImportedIsNamedAndLeavesNothing()
    {
        string root = Temp();
        try
        {
            await Drive(80, 25, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Wait(bridge, () => app.Start); Press(Keys.kbEsc); await Until(bridge, () => app.Start is null);
                async Task Refused(string reason, string source, string? destination = null)
                {
                    // Through Open as well: a .twproj named there is imported.
                    Press(Keys.kbCtrlO);
                    await Name("Open project", source);
                    if (destination is not null) await Name("Import as new project", destination);
                    await Wait(bridge, () => Modal(app, "Cannot Import Project"));
                    await bridge.Invoke(() => Assert.Contains(app.Notifications.History, n => n.Message.Contains(reason) || n.Details?.Contains(reason) == true));
                    Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
                    await bridge.Invoke(() => Assert.Null(app.Project));
                    Assert.Empty(Directory.GetFiles(root, "*.tsw").Except([Path.Combine(root, "existing.tsw")]));
                }
                async Task Name(string title, string path)
                {
                    var picker = (TFileDialog)await Wait(bridge, () => Modal(app, title));
                    await bridge.Invoke(() => picker.fileName!.SetData("")); SemanticAuthoring.Type(path); Press(Keys.kbEnter);
                    await Until(bridge, () => Modal(app, title) is null);
                }
                await Refused("version", Sample(root, p => p["version"] = 2));
                await Refused("schema", Sample(root, p => p["schema"] = "other"));
                await Refused("not a usable project", Sample(root, p => p["surprise"] = true));
                await Refused("unique", Sample(root, p => p["scenarioFiles"]!.AsArray().Add("../scenarios/deep/one.json")));
                await Refused("missing.json: Missing", Sample(root, p => p["scenarioFiles"]!.AsArray().Add("../scenarios/deep/missing.json")));
                string source = Sample(root, p => p["scenarioFiles"]!.AsArray().Add("../scenarios/deep/copy.json"));
                File.Copy(Path.Combine(root, "source", "scenarios", "deep", "one.json"), Path.Combine(root, "source", "scenarios", "deep", "copy.json"));
                await Refused("Duplicate ID", source);
                File.WriteAllText(Path.Combine(root, "source", "scenarios", "deep", "copy.json"), "{ not json");
                await Refused("JSON error", source);
                string existing = Path.Combine(root, "existing.tsw"); File.WriteAllText(existing, "mine");
                await Refused("already exists", Sample(root), existing);
                Assert.Equal("mine", File.ReadAllText(existing));
            }, showStart: true);
        }
        finally { Delete(root); }
    }

    [Fact]
    public void SelectedIdsWithoutAScenarioAreReported()
    {
        string root = Temp();
        try
        {
            var import = WorkbenchProjectImport.Read(Sample(root, p => p["selectedIds"]!.AsArray().Add("app/gone")));
            Assert.Equal(["app/gone"], import.UnknownIds); Assert.Contains("2 of its default selection", import.Summary()); Assert.Contains("1 selected IDs have no", import.Summary());
            Assert.Equal(["app/defect"], WorkbenchProjectImport.Read(Sample(root, p => { p["runScope"] = "group"; p["group"] = "defects"; })).Selected);
            Assert.Equal(3, WorkbenchProjectImport.Read(Sample(root, p => p["runScope"] = "all")).Selected.Length);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task RealProjectsAgreeToo()
    {
        string[] sources = (Environment.GetEnvironmentVariable("TSWB_IMPORT_PROJECTS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (sources.Length == 0) return;
        string root = Temp();
        try
        {
            await Drive(120, 36, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Wait(bridge, () => app.Start); Press(Keys.kbEsc); await Until(bridge, () => app.Start is null);
                foreach (string source in sources)
                {
                    string path = Path.Combine(root, Path.GetFileNameWithoutExtension(source) + ".tsw");
                    // A target that exists is read in the background first; the groups are known only after that.
                    await bridge.Invoke(() => Assert.True(app.ImportJsonProject(source, path)));
                    await Wait(bridge, () => app.Overview); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
                    await Until(bridge, () => !app.Project!.Busy);
                    await bridge.Invoke(() => { Agrees(app.Project!, source); Command(app, WorkbenchTestExplorer.Command); });
                    await Capture(bridge, "import-" + Path.GetFileNameWithoutExtension(source));
                    await bridge.Invoke(() => Command(app, WorkbenchApp.CloseProject)); await Until(bridge, () => app.Project is null);
                }
            }, showStart: true);
        }
        finally { Delete(root); }
    }
}
