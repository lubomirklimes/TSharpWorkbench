using TSharpVision;
using TSharpWorkbench.Testing;
using TSharpWorkbench.Tests.Infrastructure;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

// Focused follow-ups: the Run Configuration summary says when its list holds more rows than it shows (120x36), and
// the Scenarios window (Alt+2) remembers its geometry like the other modeless windows.
[Collection("NonParallel")]
public sealed class WindowGeometryFollowUpTests
{
    private static RunDialogContext Context(WorkbenchProject defaults, RunProblem[] problems) =>
        new("All scenarios", _ => 1, [], "no audited compiled native scenarios in this catalog.", true,
            _ => new(problems, ["Runs 1 scenario.", "Target proxy-target.exe", "Output runs"], "", "", ""), defaults);

    private static RunProblem[] ManyProblems => Enumerable.Range(1, 6)
        .Select(i => new RunProblem(RunArea.General, $"Reason {i}: scenario external/demo/{i} cannot run with the selected driver.")).ToArray();

    [Theory]
    [InlineData(120, 36)]
    [InlineData(140, 40)]
    [InlineData(160, 50)]
    public void RunConfigurationSummaryKeepsEveryReasonReachable(int width, int height)
    {
        using var driver = new DriverScope((ushort)width, (ushort)height);
        using var app = new TApplication();
        var project = new WorkbenchProject { Target = "proxy-target.exe" };
        using var dialog = new WorkbenchRunDialog(app.DeskTop!, project, Context(project, ManyProblems));
        // Every reason is a row of the scrollable list, first in the list, and none is cut to "...".
        string[] lines = dialog.SummaryLines;
        for (int i = 1; i <= 6; i++) Assert.Contains(lines, l => l.Contains($"Reason {i}:"));
        Assert.StartsWith("! Reason 1:", lines[0]);
        Assert.True(dialog.Summary.range > dialog.Summary.size.y, "six reasons and the summary exceed the visible rows");
        // The hint names the hidden rows and how to reach them; the list itself is keyboard reachable (Alt+U).
        Assert.Contains($"{dialog.Summary.range} lines, {dialog.Summary.size.y} shown", dialog.SummaryHint);
        Assert.Contains("Alt+U", dialog.SummaryHint);
        Assert.True(dialog.RunButton.GetState(Constants.Views.sfDisabled));
        // Scrolling to the end shows the last row (the verdict) inside the list bounds.
        dialog.Summary.FocusItemNum(dialog.Summary.range - 1);
        Assert.InRange(dialog.Summary.range - 1, dialog.Summary.topItem, dialog.Summary.topItem + dialog.Summary.size.y - 1);
        Assert.Contains("Run is unavailable: 6 problems", dialog.Summary.GetText(dialog.Summary.range - 1, 200));
        // Hint and list stay inside the dialog, below the last group box and above the Save-defaults row.
        Assert.True(dialog.Summary.origin.y + dialog.Summary.size.y <= dialog.SaveDefaults.origin.y);
        Assert.True(dialog.Summary.origin.x + dialog.Summary.size.x < dialog.size.x);
        app.ShutDown();
    }

    [Fact]
    public void RunConfigurationSummaryHintIsEmptyWhenEverythingFits()
    {
        using var driver = new DriverScope(160, 50);
        using var app = new TApplication();
        var project = new WorkbenchProject { Target = "proxy-target.exe" };
        using var dialog = new WorkbenchRunDialog(app.DeskTop!, project, Context(project, []));
        Assert.True(dialog.Summary.range <= dialog.Summary.size.y);
        Assert.Equal("", dialog.SummaryHint);
        Assert.Contains("Ready to run.", dialog.SummaryLines);
        app.ShutDown();
    }

    [Theory]
    [InlineData(120, 36)]
    [InlineData(140, 40)]
    [InlineData(160, 50)]
    public void ScenariosWindowUsesRememberedGeometryOnlyWhenItFits(int width, int height)
    {
        using var driver = new DriverScope((ushort)width, (ushort)height);
        using var app = new TApplication();
        var desktop = app.DeskTop!;
        TRect fallback = WorkbenchScenariosWindow.DefaultBounds(desktop);
        Assert.True(fallback.b.x - fallback.a.x >= Math.Min(114, desktop.size.x));
        var remembered = new TRect(1, 1, 1 + Math.Min(116, desktop.size.x - 1), 1 + Math.Min(24, desktop.size.y - 1));
        Assert.Equal(remembered, WorkbenchScenariosWindow.DefaultBounds(desktop, remembered));
        // Off the desktop (saved on a larger grid) or below the minimum size: back to the centred default.
        Assert.Equal(fallback, WorkbenchScenariosWindow.DefaultBounds(desktop, new TRect(10, 2, desktop.size.x + 5, 30)));
        Assert.Equal(fallback, WorkbenchScenariosWindow.DefaultBounds(desktop, new TRect(0, 0, 60, 10)));
        // The whole desktop is the maximized window (settings of earlier versions), not a place to restore to.
        Assert.Equal(fallback, WorkbenchScenariosWindow.DefaultBounds(desktop, desktop.GetExtent()));
        using var window = new WorkbenchScenariosWindow(desktop, remembered);
        Assert.Equal(remembered, window.GetBounds());
        app.ShutDown();
    }

    // The normal place survives any number of maximized open-close rounds; a desktop too small for it gets the centred default.
    [Fact]
    public void ScenariosWindowRemembersItsNormalPlaceWhileMaximized()
    {
        var normal = new TRect(5, 3, 135, 33);
        TRect Round(int width, int height, TRect? remembered, bool restore, out TRect opened)
        {
            using var driver = new DriverScope((ushort)width, (ushort)height);
            using var app = new TApplication();
            var desktop = app.DeskTop!;
            var window = new WorkbenchScenariosWindow(desktop, remembered);
            opened = window.GetBounds();
            TRect? closed = null; window.Closed = bounds => closed = bounds;
            desktop.Insert(window); window.Zoom();
            Assert.Equal(desktop.GetExtent(), window.GetBounds()); Assert.Equal(opened, window.NormalBounds);
            if (restore) { window.Zoom(); Assert.Equal(opened, window.GetBounds()); }
            window.Close();
            Assert.NotNull(closed);
            app.ShutDown();
            return closed.Value;
        }
        TRect kept = normal;
        foreach (bool restore in new[] { false, false, true, false })
        { kept = Round(160, 50, kept, restore, out var opened); Assert.Equal(normal, opened); Assert.Equal(normal, kept); }
        kept = Round(120, 36, kept, false, out var small);
        Assert.Equal(small, kept);
        Assert.True(small.a.x >= 0 && small.a.y >= 0 && small.b.x <= 120 && small.b.y <= 34);
        Assert.Equal(small, Round(160, 50, kept, true, out _));   // back on the large desktop: a valid place, not the old maximum
    }

    private static RememberedWindow Open(string kind, TDeskTop desktop, TRect? remembered)
    {
        var notifications = new WorkbenchNotifications();
        return kind switch
        {
            "results" => new WorkbenchResultsDialog(desktop, new NoResults(), remembered),
            "monitor" => new WorkbenchRunMonitor(desktop, () => false, () => { }, notifications, remembered),
            "messages" => new WorkbenchMessagesWindow(desktop, notifications, remembered),
            "comparison" => new WorkbenchComparisonWindow(desktop, new("s", "c", "80x25", "k", "", null, "run", "Unchanged", "", null, null, "", "", [], "", false), _ => { }, null, remembered),
            "scenario-editor" => new WorkbenchScenarioEditorWindow(desktop, ScenarioDocument.New("a/b", "T", "d"), null, remembered),
            _ => throw new ArgumentException(kind)
        };
    }

    // The same policy for the other windows that remember their place.
    [Theory]
    [InlineData("results")] [InlineData("monitor")] [InlineData("messages")] [InlineData("comparison")] [InlineData("scenario-editor")]
    public void EveryRememberedWindowKeepsItsNormalPlaceWhileMaximized(string kind)
    {
        var normal = new TRect(5, 3, 135, 37);
        TRect Round(int width, int height, TRect? remembered, bool restore, bool resize, out TRect opened)
        {
            using var driver = new DriverScope((ushort)width, (ushort)height);
            using var app = new TApplication();
            var desktop = app.DeskTop!;
            var window = Open(kind, desktop, remembered);
            opened = window.GetBounds();
            var closed = new List<TRect>(); window.Closed = closed.Add;
            desktop.Insert(window); window.Zoom();
            Assert.Equal(desktop.GetExtent(), window.GetBounds()); Assert.Equal(opened, window.NormalBounds);
            if (resize)
            {
                // The desktop changes its size around the maximized window, which follows it.
                app.ChangeBounds(new TRect(0, 0, width - 10, height - 5));
                Assert.Equal(desktop.GetExtent(), window.GetBounds()); Assert.Equal(opened, window.NormalBounds);
            }
            if (restore) { window.Zoom(); Assert.Equal(opened, window.GetBounds()); }
            // A new scenario is not saved yet; its question whether to save has no place here.
            if (window is WorkbenchScenarioEditorWindow editor) editor.CloseApproved(); else window.Close();
            window.ShutDown();
            app.ShutDown();
            return Assert.Single(closed);
        }
        TRect kept = normal;
        foreach (var (restore, resize) in new[] { (false, false), (false, false), (true, false), (false, true), (false, false) })
        { kept = Round(160, 50, kept, restore, resize, out var opened); Assert.Equal(normal, opened); Assert.Equal(normal, kept); }
        // A desktop too small for it: a place that fits, and never the maximum.
        kept = Round(120, 36, kept, false, false, out var small);
        Assert.Equal(small, kept);
        Assert.True(small.a.x >= 0 && small.a.y >= 0 && small.b.x <= 120 && small.b.y <= 34);
        // The whole desktop, as earlier versions saved it, is not taken for a place.
        Round(160, 50, new TRect(0, 0, 160, 48), false, false, out var fallback);
        Round(160, 50, null, false, false, out var first);
        Assert.Equal(first, fallback);
    }

    // Through the application: maximized, closed and opened again twice, with the settings file in between.
    [Fact]
    public async Task ScenarioEditorAndMessagesComeBackAtTheirNormalPlace()
    {
        string root = Temp();
        try
        {
            string settings = Path.Combine(root, "settings.json"), path = Path.Combine(root, "one.scenario.json");
            Directory.CreateDirectory(root); File.WriteAllText(path, ScenarioDocument.New("a/one", "One", "d").SerializeText());
            var places = new Dictionary<string, TRect> { ["scenario-editor"] = new(3, 2, 130, 38), ["messages"] = new(6, 4, 120, 30) };
            await Drive(160, 50, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Loaded(app, bridge, 1);
                for (int round = 0; round < 3; round++)
                {
                    var editor = await Wait(bridge, () => app.Project!.OpenScenarioEditor(path));
                    await bridge.Invoke(() =>
                    {
                        if (round == 0) editor.Locate(places["scenario-editor"]);
                        Assert.Equal(places["scenario-editor"], editor.GetBounds());
                        editor.Zoom(); editor.CloseApproved();
                    });
                    await bridge.Invoke(() => app.ShowMessages());
                    var messages = await Wait(bridge, () => app.Messages);
                    await bridge.Invoke(() =>
                    {
                        if (round == 0) messages.Locate(places["messages"]);
                        Assert.Equal(places["messages"], messages.GetBounds());
                        messages.Zoom(); messages.Close();
                        foreach (var (name, place) in places) Assert.Equal(place, WorkbenchPreferences.Load(settings).Window(name));
                    });
                }
            });
        }
        finally { Delete(root); }
    }

    private sealed class NoResults : IResultsHost
    {
        public ResultsView View() => new(new BatchResult("", []), ["Run       none", "", "", ""], false, "", _ => null, null);
        public WorkbenchNotifications Notifications { get; } = new();
        public ScenarioDescriptor? Descriptor(string id) => null;
        public void Navigate(int direction) { }
        public void OpenRun() { }
        public void Rerun(BatchResult batch, ScenarioResult result) { }
        public void Compare(BatchResult batch, ScenarioResult result, CheckpointResult? checkpoint) { }
        public void ReviewCandidate(BatchResult batch, ScenarioResult result, CheckpointResult? checkpoint) { }
        public void OpenPath(string path, bool folder) { }
    }

    [Fact]
    public void ScenariosWindowGeometryIsSavedOnCloseAndRestoredOnReopen()
    {
        string root = Path.Combine(Path.GetTempPath(), "ui-geometry-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try
        {
            string settings = Path.Combine(root, "settings.json");
            var moved = new TRect(2, 1, 120, 30);
            WorkbenchPreferences.Update(settings, p => p.WithWindow("scenarios", moved));
            Assert.Equal(moved, WorkbenchPreferences.Load(settings).Window("scenarios"));
            using var driver = new DriverScope(140, 40);
            using var app = new TApplication();
            using var window = new WorkbenchScenariosWindow(app.DeskTop!, WorkbenchPreferences.Load(settings).Window("scenarios"));
            Assert.Equal(moved, window.GetBounds());
            app.ShutDown();
        }
        finally { Directory.Delete(root, true); }
    }
}
