using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Storage;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>An untitled session (tui --target) goes on as the project it is saved to: the same windows, tests, editors and results,
/// without closing and opening anything. Driven through the menus' commands, the file dialog and the keys of the editor.</summary>
[Collection("NonParallel")]
public sealed class FirstSaveTests
{
    private static readonly string Target = TestWorkbenchHostTests.SampleTarget;
    private const string Mark = "first-save", Scenario = """{"schema":"tsharpworkbench.scenario","version":1,"id":"first-save","title":"First save","description":"d","backend":"proxy-logical","expectedOutcome":"passed","steps":[{"kind":"key","key":"kbF10"},{"kind":"checkpoint","id":"end"}]}""";

    private static async Task Untitled(Func<WorkbenchApp, Bridge, WorkbenchDialog, string, Task> body, int width = 120, int height = 36, bool attach = true)
    {
        string root = Temp();
        try
        {
            await Drive(width, height, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                var main = await Loaded(app, bridge, 1);
                if (!attach) { await body(app, bridge, main, root); return; }
                string scenario = Path.Combine(root, "first.scenario.json");
                File.WriteAllText(scenario, Scenario);
                await bridge.Invoke(() => main.SetScenarioFiles([scenario], "Attached.", scenario));
                await Until(bridge, () => !main.Busy && main.TestList.Strings.Count > 0, 60);
                await bridge.Invoke(() => main.TestList.Toggle(Mark));
                await body(app, bridge, main, root);
            });
        }
        finally { Delete(root); }
    }
    private static async Task SaveAt(WorkbenchApp app, Bridge bridge, ushort command, string path)
    {
        Send(command);
        var dialog = (TFileDialog)await Wait(bridge, () => Modal(app, "Save project as"));
        await bridge.Invoke(() => dialog.fileName!.SetData(path));
        Press(Keys.kbEnter);
        await Until(bridge, () => Modal(app, "Save project as") is null && app.Project!.ProjectPath == path && !app.Project.Busy, 60);
    }
    private static TWindow[] Shown(WorkbenchApp app) => Children(app.DeskTop!).OfType<TWindow>().Where(w => w.GetState(Views.sfVisible)).ToArray();
    // What the archive holds, read on its own.
    private static (WorkbenchProject Project, string Text) Stored(string root, string archive)
    {
        string copy = Path.Combine(root, "read-" + Guid.NewGuid().ToString("N")[..6] + ".tsw"); File.Copy(archive, copy);
        using var native = NativeProject.Open(copy);
        var project = native.Read(); string text = File.ReadAllText(Assert.Single(project.ScenarioFiles));
        native.Session.Close(CloseChoice.Discard);
        return (project, text);
    }

    [Fact]
    public Task OpenEditorGoesOnInTheSavedProject() => Untitled(async (app, bridge, main, root) =>
    {
        string outside = main.ScenarioFileList.Single(), original = File.ReadAllText(outside);
        string first = Path.Combine(root, "one.tsw"), second = Path.Combine(root, "two.tsw");
        var editor = await Wait(bridge, () => main.OpenScenarioEditor(outside));
        await bridge.Invoke(() => { editor.Select(); editor.Steps.Select(); });
        int steps = editor.Document.Steps.Count;
        await Capture(bridge, "first-save-before");
        await SaveAt(app, bridge, WorkbenchApp.SaveProject, first);
        await Capture(bridge, "first-save-after");
        string inside = "";
        await bridge.Invoke(() =>
        {
            Assert.Same(main, app.Project); Assert.NotNull(main.Native); Assert.False(main.Dirty, string.Join("; ", main.ChangedGroups()));
            Assert.Equal("one", main.CaptureProject().Name); Assert.Equal(Target, main.CaptureProject().Target);
            Assert.Equal([Mark], main.TestList.MarkedIds.ToArray());
            // One project, one editor, and it is the one in front.
            Assert.False(main.GetState(Views.sfVisible)); Assert.Equal([editor], Shown(app)); Assert.Same(editor, app.DeskTop!.current);
            inside = main.ScenarioFileList.Single();
            Assert.NotEqual(outside, inside); Assert.True(WorkbenchPreferences.SamePath(inside, editor.Document.Path)); Assert.False(editor.Document.Dirty);
        });
        // An edit goes into the project, and the project knows that it has to be saved.
        await bridge.Invoke(() => editor.Steps.Select());
        Assert.Equal(steps, editor.Document.Steps.Count); Press(Keys.kbAltC); await Until(bridge, () => editor.Document.Steps.Count == steps + 1);
        Press(Keys.kbCtrlS); await Until(bridge, () => !editor.Document.Dirty);
        string edited = File.ReadAllText(inside);
        await bridge.Invoke(() => { Assert.NotEqual(original, edited); Assert.True(main.Dirty); Assert.Same(editor, Assert.Single(main.ScenarioEditors)); });
        Assert.Equal(original, File.ReadAllText(outside));
        Send(WorkbenchApp.SaveProject); await Until(bridge, () => !main.Dirty);
        await bridge.Invoke(() => { Assert.Null(Modal(app, "Save project as")); Assert.Equal(first, main.ProjectPath); });
        Assert.Equal(edited, Stored(root, first).Text);
        // Save As: the new file is the project from here on, the old one stays as it is.
        byte[] kept = File.ReadAllBytes(first);
        await SaveAt(app, bridge, WorkbenchApp.SaveAsProject, second);
        await bridge.Invoke(() =>
        {
            Assert.Same(main, app.Project); Assert.Equal([editor], Shown(app));
            Assert.True(WorkbenchPreferences.SamePath(main.ScenarioFileList.Single(), editor.Document.Path)); Assert.False(WorkbenchPreferences.SamePath(inside, editor.Document.Path));
            editor.Steps.Select();
        });
        Press(Keys.kbAltC); await Until(bridge, () => editor.Document.Steps.Count == steps + 2);
        Press(Keys.kbCtrlS); await Until(bridge, () => !editor.Document.Dirty && main.Dirty);
        Send(WorkbenchApp.SaveProject); await Until(bridge, () => !main.Dirty);
        Assert.Equal(kept, File.ReadAllBytes(first)); Assert.Equal(File.ReadAllText(editor.Document.Path!), Stored(root, second).Text);
        // Closed and opened again: the same.
        string last = File.ReadAllText(editor.Document.Path!);
        Send(WorkbenchApp.CloseProject); await Until(bridge, () => app.Project is null);
        await bridge.Invoke(() => Assert.True(app.OpenNativeProject(second)));
        main = await Loaded(app, bridge, 1);
        await bridge.Invoke(() => { Assert.Equal(second, main.ProjectPath); Assert.Equal(last, File.ReadAllText(main.ScenarioFileList.Single())); Assert.Equal([Mark], main.TestList.MarkedIds.ToArray()); });
        await Wait(bridge, () => app.Overview); Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
    });

    [Theory]
    [InlineData(80, 25)] [InlineData(120, 36)]
    public Task WithoutAnotherWindowProjectInformationFollows(int width, int height) => Untitled(async (app, bridge, main, root) =>
    {
        string path = Path.Combine(root, "alone.tsw");
        Send(WorkbenchApp.SaveProject);
        await Wait(bridge, () => Modal(app, "Save project as")); await Capture(bridge, "first-save-dialog");
        Press(Keys.kbEsc); await Until(bridge, () => Modal(app, "Save project as") is null);
        await bridge.Invoke(() => { Assert.Null(main.ProjectPath); Assert.Null(main.Native); Assert.True(main.GetState(Views.sfVisible)); Assert.False(File.Exists(path)); });
        await SaveAt(app, bridge, WorkbenchApp.SaveProject, path);
        await Wait(bridge, () => app.Overview); await Capture(bridge, "first-save-information");
        await bridge.Invoke(() => { Assert.Contains("alone", string.Join("\n", Rows())); Assert.False(main.GetState(Views.sfVisible)); });
        Press(Keys.kbEsc); await Until(bridge, () => app.Overview is null);
    }, width, height);

    // Nothing is lost and nothing half done when the file cannot be written; saving again then works.
    [Fact]
    public Task FailedSaveLeavesTheSessionAsItWas() => Untitled(async (app, bridge, main, root) =>
    {
        string outside = main.ScenarioFileList.Single(), missing = Path.Combine(root, "no-such-folder", "one.tsw"), first = Path.Combine(root, "one.tsw"), second = Path.Combine(root, "two.tsw");
        var editor = await Wait(bridge, () => main.OpenScenarioEditor(outside));
        async Task Refused(Func<bool> save)
        {
            Task done = bridge.Invoke(() => Assert.False(save()));
            await Wait(bridge, () => Modal(app, "Cannot Save Project")); Press(Keys.kbEsc); await done;
        }
        await Refused(() => main.SaveProject(false, missing));
        await bridge.Invoke(() =>
        {
            Assert.Null(main.ProjectPath); Assert.Null(main.Native); Assert.True(main.GetState(Views.sfVisible));
            Assert.Same(editor, Assert.Single(main.ScenarioEditors)); Assert.Equal(outside, editor.Document.Path); Assert.Equal([Mark], main.TestList.MarkedIds.ToArray());
        });
        await SaveAt(app, bridge, WorkbenchApp.SaveProject, first);
        byte[] saved = File.ReadAllBytes(first);
        await bridge.Invoke(() => { editor.Select(); editor.Steps.Select(); });
        Press(Keys.kbAltC); Press(Keys.kbCtrlS); await Until(bridge, () => main.Dirty && !editor.Document.Dirty);
        string inside = editor.Document.Path!;
        // Another program holds the file.
        using (File.Open(first, FileMode.Open, FileAccess.Read, FileShare.Read)) await Refused(() => main.SaveProject(false));
        await Refused(() => main.SaveProject(true, Path.Combine(root, "no-such-folder", "two.tsw")));
        await bridge.Invoke(() => { Assert.Equal(first, main.ProjectPath); Assert.True(main.Dirty); Assert.Equal(inside, editor.Document.Path); Assert.Same(editor, Assert.Single(main.ScenarioEditors)); });
        Assert.Equal(saved, File.ReadAllBytes(first)); Assert.False(File.Exists(second));
        await bridge.Invoke(() => { Assert.True(main.SaveProject(false)); Assert.False(main.Dirty); });
        Assert.Equal(File.ReadAllText(inside), Stored(root, first).Text);
    });

    // A run made before the first save stays, with the window that shows it.
    [Fact]
    public Task ResultsAndTheirWindowStay() => Untitled(async (app, bridge, main, root) =>
    {
        await bridge.Invoke(() => { main.TestList.Toggle("sample/status/context"); });
        Press(Keys.kbF5);
        await Wait(bridge, () => app.DeskTop!.TopView() as WorkbenchRunDialog ?? (object?)(app.DeskTop!.TopView() as WorkbenchRunBasicDialog));
        Press(Keys.kbEnter);
        await Wait(bridge, () => app.Notifications.History.FirstOrDefault(n => n.Message.StartsWith("Run finished")), 90);
        await Until(bridge, () => !main.Busy, 60);
        BatchResult? run = null; await bridge.Invoke(() => { run = main.ViewedRun; if (main.ResultsWindow is null) Press(Keys.kbF6); });
        var results = await Wait(bridge, () => main.ResultsWindow);
        string path = Path.Combine(root, "windows.tsw");
        await SaveAt(app, bridge, WorkbenchApp.SaveProject, path);
        await bridge.Invoke(() =>
        {
            Assert.NotNull(run); Assert.Same(run, main.ViewedRun); Assert.Same(results, main.ResultsWindow); Assert.Contains(results, Shown(app)); Assert.DoesNotContain(main, Shown(app)); Assert.Same(results, app.DeskTop!.current);
        });
        await Settle(bridge); await Capture(bridge, "first-save-results");
    }, attach: false);
}
