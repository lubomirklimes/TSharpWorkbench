using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Tests.Infrastructure;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>The command rows of the Scenario Editor and the keys in the status line, on every supported screen and after a resize.</summary>
[Collection("NonParallel")]
public sealed class ScenarioEditorLayoutTests
{
    private const string Document = """{"schema":"tsharpworkbench.scenario","version":1,"id":"layout/ux","title":"Layout","description":"d","backend":"proxy-logical","expectedOutcome":"passed","steps":[{"kind":"key","key":"kbF10"},{"kind":"checkpoint","id":"end"}]}""";

    // The same with something wrong at five places.
    private static readonly string Wrong = Document.Replace("\"key\":\"kbF10\"", "\"key\":\"kbNone\",\"a\":1,\"b\":2,\"c\":3,\"d\":4");

    private static async Task Session(int width, int height, Func<WorkbenchApp, Bridge, WorkbenchScenarioEditorWindow, Task> body, string? document = null)
    {
        string root = Temp();
        try
        {
            await Drive(width, height, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Loaded(app, bridge, 1);
                string path = Path.Combine(root, "layout.scenario.json"); File.WriteAllText(path, document ?? Document);
                var editor = await Wait(bridge, () => app.Project!.OpenScenarioEditor(path));
                await bridge.Invoke(() => { editor.Select(); editor.Steps.Select(); });
                await body(app, bridge, editor);
                await bridge.Invoke(() => { if (editor.owner is not null) editor.CloseApproved(); });
            });
        }
        finally { Delete(root); }
    }

    // Every caption is on the screen as a whole, nothing covers anything, and every command has its own key.
    private static void Laid(WorkbenchScenarioEditorWindow editor, TDeskTop desktop)
    {
        string at = $"{editor.origin.x},{editor.origin.y} {editor.size.x}x{editor.size.y} on {desktop.size.x}x{desktop.size.y}: ";
        Assert.True(editor.origin.x >= 0 && editor.origin.x + editor.size.x <= desktop.size.x && editor.origin.y >= 0 && editor.origin.y + editor.size.y <= desktop.size.y, at + "not inside the desktop");
        var buttons = Children(editor).OfType<TButton>().ToArray();
        string[] rows = Rows();
        foreach (var button in buttons)
        {
            string caption = button.Title!.Replace("~", "");
            var p = button.MakeGlobal(new(0, 0));
            Assert.InRange(button.origin.x, 1, editor.size.x - 1 - button.size.x); Assert.InRange(button.origin.y, 1, editor.size.y - 1 - button.size.y);
            Assert.True(rows[p.y].Substring(p.x, button.size.x).Contains(caption), at + $"'{caption}' shows as '{rows[p.y].Substring(p.x, button.size.x)}'");
        }
        Assert.Equal(buttons.Length, buttons.Select(b => char.ToUpperInvariant(b.Title![b.Title!.IndexOf('~') + 1])).Distinct().Count());
        var views = Children(editor).Where(v => v is not TFrame and not TScrollBar && v.GetState(Views.sfVisible) && v.size.x > 0 && v.size.y > 0).ToArray();
        foreach (var a in views)
            foreach (var b in views.Where(b => b != a))
                Assert.False(a.origin.x < b.origin.x + b.size.x && b.origin.x < a.origin.x + a.size.x && a.origin.y < b.origin.y + b.size.y && b.origin.y < a.origin.y + a.size.y,
                    at + $"{a.GetType().Name} {(a as TButton)?.Title} covers {b.GetType().Name} {(b as TButton)?.Title}");
        Assert.True(editor.Steps.size.y >= 4, at + "no room for the steps");
    }

    [Theory]
    [InlineData(74, 22, false)] [InlineData(80, 25, false)] [InlineData(100, 30, false)] [InlineData(120, 36, false)] [InlineData(160, 50, false)]
    [InlineData(74, 22, true)] [InlineData(80, 25, true)] [InlineData(100, 30, true)] [InlineData(120, 36, true)]
    public Task CaptionsAreWholeOnEveryScreen(int width, int height, bool wrong) => Session(width, height, async (app, bridge, editor) =>
    {
        await Capture(bridge, wrong ? "layout-problems" : "layout");
        await bridge.Invoke(() => { Assert.Equal(wrong, editor.Problems.Count > 3); Laid(editor, app.DeskTop!); });
        // Tab goes through all of them.
        var reached = new HashSet<TView>();
        for (int i = 0; i < 24; i++) { await bridge.Invoke(() => { if (editor.current is { } v) reached.Add(v); }); Press(Keys.kbTab); await Settle(bridge); }
        await bridge.Invoke(() => Assert.Equal("", string.Join(", ", Children(editor).OfType<TButton>().Where(b => !b.GetState(Views.sfDisabled)).Except(reached).Select(b => ((TButton)b).Title))));
    }, wrong ? Wrong : null);

    [Fact]
    public Task CaptionsAreWholeAfterResizing() => Session(120, 36, async (app, bridge, editor) =>
    {
        foreach (var (w, h) in new[] { (80, 25), (74, 22), (100, 30), (106, 30), (107, 30), (111, 34), (112, 34), (160, 50), (80, 25), (120, 36) })
        {
            await bridge.Invoke(() => ((TSharpVision.Drivers.NullDriver)TDisplay.driver!).SimulateResize((ushort)w, (ushort)h));
            await Until(bridge, () => app.size.x == w && app.size.y == h);
            await Settle(bridge);
            await bridge.Invoke(() => Laid(editor, app.DeskTop!));
        }
        // And the sizes a user can give the window itself on a large screen.
        await bridge.Invoke(() => ((TSharpVision.Drivers.NullDriver)TDisplay.driver!).SimulateResize(160, 50));
        await Until(bridge, () => app.size.x == 160); await Settle(bridge);
        for (int w = WorkbenchScenarioEditorWindow.MinWidth; w <= 160; w += 8)
        {
            await bridge.Invoke(() => editor.Locate(new(0, 0, w, 30))); await Settle(bridge);
            await bridge.Invoke(() => Laid(editor, app.DeskTop!));
        }
    });

    [Theory]
    [InlineData(74)] [InlineData(80)] [InlineData(120)]
    public Task TheThreeWaysToAddAStepStayInTheStatusLine(int width) => Session(width, 25, async (app, bridge, editor) =>
    {
        string Line() => Rows()[^1];
        await bridge.Invoke(() => app.Notifications.Clear()); await Settle(bridge);
        void Shown() { string line = Line(); foreach (string key in new[] { "Ins New", "Ctrl+A Action", "Ctrl+E Expect" }) Assert.Contains(key, line); }
        await bridge.Invoke(Shown); await Capture(bridge, "status");
        await bridge.Invoke(() => app.Notifications.Info("A long notice that takes all the room it can get in the status line of this window"));
        await Settle(bridge);
        await bridge.Invoke(() => { Shown(); Assert.Contains("A long notice", Line()); }); await Capture(bridge, "status-notice");
        // A field of a dialog keeps its editing keys.
        Press(Keys.kbAltM); var dialog = await Wait(bridge, () => app.DeskTop!.TopView() as TDialog);
        Press(Keys.kbCtrlA); Press(Keys.kbCtrlE); await Settle(bridge);
        await bridge.Invoke(() => Assert.Same(dialog, app.DeskTop!.TopView()));
        Press(Keys.kbEsc); await Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
    });
}
