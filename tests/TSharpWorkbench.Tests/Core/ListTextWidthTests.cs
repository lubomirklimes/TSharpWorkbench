using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

// A one-column list shows one cell less than its width. A row that fits these cells is shown whole; a longer one ends with an
// ellipsis in the last cell, beside the scroll bar. All texts are synthetic and counted from the list, and the rows are read
// from the screen of the real WorkbenchApp on NullDriver.
[Collection("NonParallel")]
public sealed class ListTextWidthTests
{
    private static async Task Run(int width, int height, Func<WorkbenchApp, Bridge, Task> body)
    {
        string root = Temp();
        try { await Drive(width, height, root, Path.Combine(root, "home"), body, showStart: true); } finally { Delete(root); }
    }
    private static async Task Dismiss(WorkbenchApp app, Bridge bridge)
    { await Wait(bridge, () => app.Start); Press(Keys.kbEsc); await Until(bridge, () => app.Start is null); await bridge.Invoke(() => app.Notifications.Clear()); }

    // The cells of the list that show text, row by row, as they are on the screen, and the column beside the list.
    private static (string[] Rows, string Beside) Screen(TListViewer list)
    {
        var at = list.MakeGlobal(new TPoint(0, 0)); string[] screen = Rows();
        return (Enumerable.Range(at.y, list.size.y).Select(y => screen[y].Substring(at.x + 1, list.size.x - 1)).ToArray(),
            new(Enumerable.Range(at.y, list.size.y).Select(y => screen[y][at.x + list.size.x]).ToArray()));
    }
    private static string Expected(string text, int cells) => text.Length <= cells ? text : text[..(cells - 1)] + "…";
    // Rows of these lengths differ only around the last cell that is shown.
    private static int[] Around(int cells) => [cells - 1, cells, cells + 1, cells + 2, cells + 3];
    private static string OfLength(string start, int length) => start + new string('m', length - start.Length - 1) + "Z";
    private static void Check(TListViewer list, string[] texts, bool? bar = null)
    {
        var (rows, beside) = Screen(list);
        for (int y = 0; y < Math.Min(list.size.y, texts.Length - list.topItem); y++)
            Assert.Equal(Expected(texts[list.topItem + y], list.size.x - 1), rows[y].TrimEnd());
        if (bar is { } shown) Assert.Equal(shown, beside[0] == '▲' && beside[^1] == '▼');
        Assert.DoesNotContain(beside, c => char.IsLetterOrDigit(c) || c == '…');
    }

    [Theory]
    [InlineData(80, 25, false)]
    [InlineData(80, 25, true)]
    [InlineData(140, 40, true)]
    public async Task ChoiceRowsEndBesideTheScrollBar(int width, int height, bool scrolls) => await Run(width, height, async (app, bridge) =>
    {
        await Dismiss(app, bridge);
        await bridge.Invoke(() =>
        {
            int w = width - 10, bottom = scrolls ? 6 : 12;
            var dialog = new TDialog(new(2, 1, 2 + w, 17), "Choices");
            var bar = new TScrollBar(new(w - 4, 2, w - 3, bottom)); dialog.Insert(bar);
            int cells = w - 4 - 3 - 1;
            string[] texts = Around(cells - 4).Select((n, i) => OfLength($"{i} ", n)).ToArray();
            var list = new WorkbenchChoiceList<string>(new(3, 2, w - 4, bottom), bar, texts, [texts[1]], t => t, t => t);
            dialog.Insert(list); list.SetRange(texts.Length); app.DeskTop!.Insert(dialog); list.Select();
            string[] rows = texts.Select((t, i) => (i == 1 ? "[X] " : "[ ] ") + t).ToArray();
            Check(list, rows, bar: true);
            for (int i = 1; i < texts.Length; i++) { Key(list, Keys.kbDown); Assert.Equal(i, list.focused); Check(list, rows); }
            Assert.Equal(scrolls ? 1 : 0, list.topItem);
            Key(list, Keys.kbSpace); rows[^1] = "[X] " + texts[^1]; Check(list, rows);
            Assert.True(list.GetState(Views.sfFocused));
        });
        await Capture(bridge, $"width-choices-{(scrolls ? "scrolling" : "all")}");
    });
    private static void Key(TView view, ushort key)
    { var ev = new TEvent { What = Events.evKeyDown }; ev.keyDown.keyCode = key; ev.keyDown.charScan = new CharScanType(key); view.HandleEvent(ref ev); }

    [Theory]
    [InlineData(80, 25, 5)]
    [InlineData(120, 36, 20)]
    public async Task MessagesEndBesideTheScrollBar(int width, int height, int count) => await Run(width, height, async (app, bridge) =>
    {
        await Dismiss(app, bridge);
        await bridge.Invoke(() =>
        {
            const string start = "00:00:00  Info      ";
            var noon = new DateTimeOffset(new DateTime(2026, 1, 2, 12, 34, 56, DateTimeKind.Local)); app.Notifications.Clock = () => noon;
            int cells = Math.Max(60, width - 8) - 2 - 3 - 1;
            for (int i = 0; i < count; i++) app.Notifications.Info(OfLength("", Around(cells)[i % 5] - start.Length));
            var window = new WorkbenchMessagesWindow(app.DeskTop!, app.Notifications); app.DeskTop!.Insert(window);
            Assert.Equal(cells, window.Entries.size.x - 1);
            string[] rows = app.Notifications.History.Reverse().Select(n => "12:34:56  Info      " + n.Message).ToArray();
            window.Entries.Select(); window.Entries.FocusItemNum(0);
            Check(window.Entries, rows, bar: true);
            window.Entries.FocusItemNum(count - 1); Check(window.Entries, rows);
        });
        await Capture(bridge, $"width-messages-{count}");
    });

    [Theory]
    [InlineData(80, 25)]
    [InlineData(120, 36)]
    [InlineData(140, 40)]
    public async Task ScenarioColumnsStandBelowTheirHeadingsAndTheNoteEndsBesideTheScrollBar(int width, int height) => await Run(width, height, async (app, bridge) =>
    {
        await Dismiss(app, bridge);
        await bridge.Invoke(() =>
        {
            int w = width - 4;
            var dialog = new TDialog(new(1, 1, 1 + w, 14), "Scenarios");
            var bar = new TScrollBar(new(w - 3, 3, w - 2, 9)); dialog.Insert(bar);
            var list = new ScenarioList(new(2, 3, w - 3, 9), bar) { LastResult = _ => "passed", Note = _ => OfLength("Note ", 200) };
            var header = new TStaticText(new(3, 2, w - 3, 3), list.Header(list.size.x)); dialog.Insert(header);
            dialog.Insert(list); app.DeskTop!.Insert(dialog); list.Select();
            list.LoadCatalog(Enumerable.Range(0, 9).Select(i => new ScenarioDescriptor(OfLength($"id{i}", 90), OfLength($"Name {i} ", 90), "", "group", ScenarioGrid.Standard,
                [new(ScenarioStep.Checkpoint, "initial")])).ToArray());
            var (rows, beside) = Screen(list); var at = header.MakeGlobal(new TPoint(0, 0));
            string headings = Rows()[at.y].Substring(at.x, header.size.x);
            Assert.Equal('▲', beside[0]);
            foreach (string row in rows)
            {
                Assert.Equal(headings.IndexOf("Scenario", StringComparison.Ordinal), row.IndexOf("Name ", StringComparison.Ordinal));
                Assert.Equal(headings.IndexOf("ID", StringComparison.Ordinal), row.IndexOf("id", StringComparison.Ordinal));
                Assert.Equal(headings.IndexOf("Last", StringComparison.Ordinal), row.IndexOf("passed", StringComparison.Ordinal));
                Assert.Equal(headings.IndexOf("Note", StringComparison.Ordinal), row.IndexOf("Note ", StringComparison.Ordinal));
                Assert.Equal('…', row[^1]);
            }
        });
        await Capture(bridge, "width-scenarios");
    });

    private static ComparisonModel Model(ScreenSnapshot? expected, ScreenSnapshot? actual, EvidenceRow[] evidence, bool native) =>
        new("sample/scenario", "initial", "80x25", "", "", null, "run", "Mismatch", "synthetic", expected, actual, "synthetic", "none", evidence, "", native);

    [Fact]
    public async Task DifferencesEndBesideTheScrollBar() => await Run(100, 30, async (app, bridge) =>
    {
        await Dismiss(app, bridge);
        await bridge.Invoke(() =>
        {
            ScreenSnapshot Snapshot(TScreenChar cell) => new(80, 25, Enumerable.Repeat(cell, 80 * 25).ToArray());
            var window = new WorkbenchComparisonWindow(app.DeskTop!, Model(Snapshot(new('a', 0x17)), Snapshot(new('b', 0x1f)), [], false), _ => { }, null);
            app.DeskTop!.Insert(window);
            var list = Assert.Single(Children(window).OfType<TListBox>()); list.Select();
            // At this size the text of a difference is longer than the list shows.
            string[] rows = Enumerable.Range(0, 80 * 25).Select(i => $"{i + 1,4}  ({i % 80},{i / 80})".PadRight(16) + "character and attribute").ToArray();
            Assert.True(rows[0].Length > list.size.x - 1);
            Check(list, rows, bar: true);
        });
        await Capture(bridge, "width-differences");
    });

    [Theory]
    [InlineData(100, 30, 5)]
    [InlineData(120, 36, 40)]
    public async Task NativeEvidenceEndsBesideTheScrollBar(int width, int height, int count) => await Run(width, height, async (app, bridge) =>
    {
        await Dismiss(app, bridge);
        await bridge.Invoke(() =>
        {
            const string end = "   ! missing";
            int cells = width - 5 - 1, before = 17 + 44 + 2;
            var evidence = Enumerable.Range(0, count).Select(i => new EvidenceRow("Native console", $"missing/{i}.png", OfLength("", Around(cells)[i % 5] - before - end.Length), true)).ToArray();
            var window = new WorkbenchComparisonWindow(app.DeskTop!, Model(null, null, evidence, true), _ => { }, null); app.DeskTop!.Insert(window);
            var list = Assert.Single(Children(window).OfType<TListBox>());
            Assert.Equal(cells, list.size.x - 1);
            Check(list, evidence.Select(e => $"{e.Label,-17}{e.File,-44}  {e.Layer}{end}").ToArray(), bar: true);
        });
        await Capture(bridge, $"width-evidence-{count}");
    });

    private sealed class Host(BatchResult batch) : IResultsHost
    {
        public ResultsView View() => new(batch, ["", "", "", ""], false, "", _ => null, null);
        public WorkbenchNotifications Notifications { get; } = new();
        public ScenarioDescriptor? Descriptor(string id) => null;
        public void Navigate(int direction) { }
        public void OpenRun() { }
        public void Rerun(BatchResult batch, ScenarioResult result) { }
        public void Compare(BatchResult batch, ScenarioResult result, CheckpointResult? checkpoint) { }
        public void ReviewCandidate(BatchResult batch, ScenarioResult result, CheckpointResult? checkpoint) { }
        public void OpenPath(string path, bool folder) { }
    }

    [Theory]
    [InlineData(100, 30, 2)]
    [InlineData(140, 40, 30)]
    public async Task CheckpointResultsEndBesideTheScrollBar(int width, int height, int count) => await Run(width, height, async (app, bridge) =>
    {
        await Dismiss(app, bridge);
        await bridge.Invoke(() =>
        {
            AssertionResult Assertion(string outcome) => new("a", "screen-contains", outcome, AssertionSeverity.Error, "", null, "", "s", "c", "80x25", null);
            var checkpoints = Enumerable.Range(0, count).Select(i => new CheckpointResult(OfLength($"checkpoint-{i}-", 60), "80x25", "", "", "", "", "", "",
                [Assertion(AssertionOutcomes.Pass), Assertion(AssertionOutcomes.Fail)], []) { Visual = new(VisualStatuses.NotCaptured, "", "", 0, 0, 0, [], 0, "", null, null, null, null, null) }).ToArray();
            var batch = new BatchResult("", [new ScenarioResult("sample/scenario", "80x25", ScenarioOutcomes.Failed, "", checkpoints, true, true, true)]);
            var window = new WorkbenchResultsDialog(app.DeskTop!, new Host(batch)); app.DeskTop!.Insert(window);
            var list = window.CheckpointList; list.Select();
            Assert.Contains(window.CheckpointRows, r => r.Length > list.size.x - 1);
            Check(list, window.CheckpointRows);
        });
        await Capture(bridge, $"width-checkpoints-{count}");
    });
}
