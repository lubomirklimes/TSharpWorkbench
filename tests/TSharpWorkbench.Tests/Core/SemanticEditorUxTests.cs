using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;
using static TSharpWorkbench.Tests.SemanticAuthoring;

namespace TSharpWorkbench.Tests.Core;

/// <summary>Authoring and editing the steps perform and expect with the keys of the real Scenario Editor; what counts is the saved file.</summary>
[Collection("NonParallel")]
public sealed class SemanticEditorUxTests
{
    private const string Head = """{"schema":"tsharpworkbench.scenario","version":1,"id":"semantic/ux","title":"Semantic UX","description":"d","backend":"proxy-logical","expectedOutcome":"passed","steps":[""";

    private static async Task Session(int width, int height, string document, Func<WorkbenchApp, Bridge, SemanticAuthoring, WorkbenchScenarioEditorWindow, string, Task> body)
    {
        string root = Temp();
        try
        {
            await Drive(width, height, root, Path.Combine(root, "home"), async (app, bridge) =>
            {
                await Loaded(app, bridge, 1);
                string path = Path.Combine(root, "semantic.scenario.json");
                File.WriteAllText(path, document);
                var editor = await Wait(bridge, () => app.Project!.OpenScenarioEditor(path));
                await bridge.Invoke(() => { editor.Select(); editor.Steps.Select(); });
                await body(app, bridge, new(app, bridge), editor, path);
                await bridge.Invoke(() => { if (editor.owner is not null) editor.CloseApproved(); });
            });
        }
        finally { Delete(root); }
    }
    private static JsonArray Saved(string path) => JsonNode.Parse(File.ReadAllText(path))!["steps"]!.AsArray();
    // A file the project does not list yet: saving it asks to attach it, which these tests decline.
    private static async Task Save(WorkbenchApp app, Bridge bridge, WorkbenchScenarioEditorWindow editor)
    {
        Press(Keys.kbCtrlS); await Wait(bridge, () => Modal(app, "Attach Scenario?"));
        Press(Keys.kbEsc); await Until(bridge, () => !editor.Document.Dirty && app.DeskTop!.TopView() is not TDialog);
    }

    // Nothing overlaps, nothing is outside the frame, and every key of the dialog is there once.
    private static void Laid(TDialog dialog, TDeskTop desktop)
    {
        Assert.True(dialog.origin.x >= 0 && dialog.origin.y >= 0 && dialog.origin.x + dialog.size.x <= desktop.size.x && dialog.origin.y + dialog.size.y <= desktop.size.y);
        var at = dialog.MakeGlobal(new(0, 0));
        var controls = Descendants(dialog).Where(v => v is TInputLine or TCluster or TListBox or TButton or TScrollBar or TComboBox or TLabel && v.owner is not TComboBox).ToArray();
        foreach (var view in controls)
        {
            var p = view.MakeGlobal(new(0, 0));
            Assert.InRange(p.x - at.x, 1, dialog.size.x - view.size.x - 1); Assert.InRange(p.y - at.y, 1, dialog.size.y - view.size.y - 1);
            foreach (var other in controls.Where(o => o != view))
            {
                var q = other.MakeGlobal(new(0, 0));
                Assert.False(p.x < q.x + other.size.x && q.x < p.x + view.size.x && p.y < q.y + other.size.y && q.y < p.y + view.size.y, $"{view.GetType().Name} at {p.x},{p.y} covers {other.GetType().Name} at {q.x},{q.y}");
            }
        }
        string LabelText(TLabel label) { label.GetText(out string s); return s; }
        var keys = Descendants(dialog).SelectMany(v => v switch { TButton b => [b.Title], TLabel l => [LabelText(l)], TCluster c => c.Strings, _ => Enumerable.Empty<string>() })
            .Where(t => t.Contains('~')).Select(t => char.ToUpperInvariant(t[t.IndexOf('~') + 1])).ToArray();
        Assert.Equal(keys.Length, keys.Distinct().Count());
    }

    // The message belongs to the refused field: it goes as soon as that field is right, not before, and OK still checks the rest.
    [Fact]
    public Task TheRefusedFieldLosesItsMessageWhenItIsCorrected() => Session(120, 36, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        var perform = await keys.NewAction();
        var dialog = await keys.Top<WorkbenchScenarioStepDialog>();
        await keys.Select(new SemanticAuthoring.Level(Name: "ok"));
        Press(Keys.kbAltK); await Until(bridge, () => dialog.NoticeText.StartsWith("action", StringComparison.Ordinal));
        await bridge.Invoke(() => Assert.True(perform.Action.GetState(Views.sfFocused)));
        await Capture(bridge, "action-refused");
        // An unrelated edit does not take the message away.
        await bridge.Invoke(() => { dialog.NoteField.SetData("later"); perform.Refresh(); Assert.StartsWith("action", dialog.NoticeText); });
        await keys.Choose(perform.Action, Keys.kbAltA, "setText");
        await bridge.Invoke(() => Assert.Equal("", dialog.NoticeText));
        await Capture(bridge, "action-corrected");
        // Another invalid field is still refused, with its own message.
        await bridge.Invoke(() => perform.EnteredText.SetData(new string('x', SemanticSteps.MaximumText + 1)));
        Press(Keys.kbAltK); await Until(bridge, () => dialog.NoticeText.StartsWith("text", StringComparison.Ordinal));
        await bridge.Invoke(() => { Assert.Same(dialog, app.DeskTop!.TopView()); Assert.True(perform.EnteredText.GetState(Views.sfFocused)); perform.EnteredText.SetData("Ada"); perform.Refresh(); Assert.Equal("", dialog.NoticeText); });
        Press(Keys.kbAltK); await keys.Closed();
        await bridge.Invoke(() => Assert.Contains(editor.Document.Steps, s => s.Kind == "perform"));
        // Cancel after a refusal leaves no step.
        int steps = 0; await bridge.Invoke(() => steps = editor.Document.Steps.Count);
        await keys.NewAction(); dialog = await keys.Top<WorkbenchScenarioStepDialog>();
        Press(Keys.kbAltK); await Until(bridge, () => dialog.NoticeText.Length > 0);
        Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() => Assert.Equal(steps, editor.Document.Steps.Count));
    });

    [Theory]
    [InlineData(80, 25)] [InlineData(74, 22)] [InlineData(120, 36)] [InlineData(160, 50)]
    public Task DialogsFitAndAreReachableByKeyboard(int width, int height) => Session(width, height, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        await Capture(bridge, "editor");
        var perform = await keys.NewAction();
        var dialog = await keys.Top<WorkbenchScenarioStepDialog>();
        await bridge.Invoke(() => { Laid(dialog, app.DeskTop!); Assert.True(perform.SelectorButton.GetState(Views.sfFocused)); });
        await Capture(bridge, "perform-new");
        Press(Keys.kbEnter);
        var selector = await keys.Top<WorkbenchSelectorDialog>();
        await bridge.Invoke(() => { Laid(selector, app.DeskTop!); Assert.True(selector.NameField.GetState(Views.sfFocused)); Assert.True(selector.KeyField.GetState(Views.sfDisabled)); });
        // An empty selector is refused with its place, and the dialog stays.
        Press(Keys.kbEnter); await Until(bridge, () => selector.NoticeText.StartsWith("target: a selector requires"));
        Press(Keys.kbEsc); await keys.Top<WorkbenchScenarioStepDialog>();
        await keys.Select(new Level(Role: "Button", Text: "OK"), new Level(Name: "details-dialog"));
        await bridge.Invoke(() => Assert.Equal("Button, text \"OK\"  within  name \"details-dialog\"", perform.TargetText.ReplaceLineEndings(" ")));
        await keys.Choose(perform.Action, Keys.kbAltA, "setText");
        await keys.Choose(perform.Identity, Keys.kbAltI, "position");
        await bridge.Invoke(() => Assert.StartsWith("WARNING", perform.HintText));
        await Capture(bridge, "perform-filled");
        // The list opens inside the desktop and Esc closes only the list.
        Press(Keys.kbAltU); Press(Keys.kbF4); await Until(bridge, () => perform.Outcome.IsDropDownOpen); await Capture(bridge, "perform-list");
        Press(Keys.kbEsc); await Until(bridge, () => !perform.Outcome.IsDropDownOpen); await keys.Top<WorkbenchScenarioStepDialog>();
        Press(Keys.kbAltS); await keys.Top<WorkbenchSelectorDialog>(); await Capture(bridge, "selector"); Press(Keys.kbEsc);
        await keys.Top<WorkbenchScenarioStepDialog>();
        // Tab goes through every control and comes back; Shift+Tab goes the other way.
        foreach (ushort key in new[] { Keys.kbTab, Keys.kbShiftTab })
        {
            var seen = new List<TView>();
            for (int i = 0; i < 30; i++)
            {
                TView? focus = null;
                await bridge.Invoke(() => focus = Descendants(dialog).Last(v => v.GetState(Views.sfFocused) && v.owner is not TComboBox && v is not TGroupBox));
                if (seen.Contains(focus!)) break;
                seen.Add(focus!); Press(key); await Settle(bridge);
            }
            var expected = Descendants(dialog).Where(v => v.owner is not TComboBox && v is TInputLine or TCluster or TButton or TComboBox && !v.GetState(Views.sfDisabled)).ToArray();
            Assert.Empty(expected.Except(seen)); Assert.Equal(expected.Length, seen.Count);
        }
        Press(Keys.kbEsc); await keys.Closed();
        var expect = await keys.NewExpectation();
        dialog = await keys.Top<WorkbenchScenarioStepDialog>();
        await bridge.Invoke(() => { Laid(dialog, app.DeskTop!); Assert.True(expect.StateMarks.GetState(Views.sfDisabled)); Assert.True(expect.ValueField.GetState(Views.sfDisabled)); });
        await keys.Select(new Level(Name: "status"));
        Press(Keys.kbAltT); Press(' '); Press(Keys.kbDown); Press(' '); Press(' '); await Settle(bridge);
        await Capture(bridge, "expect-filled");
        await bridge.Invoke(() => { string all = string.Join("\n", Rows()); Assert.Contains("[+] visible", all); Assert.Contains("[!] enabled", all); foreach (string s in SemanticSteps.States) Assert.Contains(s, all); });
        Press(Keys.kbEsc); await keys.Closed();
        Press(Keys.kbIns); var chooser = await keys.Top<WorkbenchStepKindDialog>(); await Capture(bridge, "add-step");
        await bridge.Invoke(() => Assert.Equal(["perform", "expect", "clipboard", "dropFiles", "restart"], Enumerable.Range(chooser.Kinds.range - 5, 5).Select(i => chooser.Kinds.GetText(i, 99).Split(' ')[0])));
        Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
    });

    // Every action, outcome, identity, completion and selector property, through the dialogs into the file.
    [Fact]
    public Task EveryActionIsWrittenAsTheSchemaSpellsIt() => Session(80, 25, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        Level[] name = [new(Name: "customer")];
        await keys.Perform(name, "invoke");
        await keys.Perform([new(Role: "Button", Text: "OK"), new(Name: "details-dialog")], "focus", note: "why");
        await keys.Perform([new(Type: "TListBox")], "select", outcome: "notFound");
        await keys.Perform([new(Key: "17"), new(Name: "orders", Role: "Table"), new(Name: "main")], "toggle", identity: "position", completion: "accepted");
        await keys.Perform(name, "setText", "Ada L");
        await keys.Perform(name, "setText");
        await keys.Perform([new(Text: "Node", Role: "TreeItem")], "expand", outcome: "ambiguous");
        await keys.Perform([new(Text: "Node")], "collapse", outcome: "incomplete");
        foreach (string outcome in SemanticSteps.PerformOutcomes.Skip(4)) await keys.Perform(name, "invoke", outcome: outcome);
        await Save(app, bridge, editor);
        string[] expected =
        [
            """{"kind":"perform","target":{"name":"customer"},"action":"invoke"}""",
            """{"kind":"perform","target":{"role":"Button","text":"OK","within":{"name":"details-dialog"}},"action":"focus","note":"why"}""",
            """{"kind":"perform","target":{"type":"TListBox"},"action":"select","outcome":"notFound"}""",
            """{"kind":"perform","target":{"key":"17","within":{"role":"Table","name":"orders","within":{"name":"main"}}},"action":"toggle","identity":"position","completion":"accepted"}""",
            """{"kind":"perform","target":{"name":"customer"},"action":"setText","text":"Ada L"}""",
            """{"kind":"perform","target":{"name":"customer"},"action":"setText","text":""}""",
            """{"kind":"perform","target":{"role":"TreeItem","text":"Node"},"action":"expand","outcome":"ambiguous"}""",
            """{"kind":"perform","target":{"text":"Node"},"action":"collapse","outcome":"incomplete"}""",
            .. SemanticSteps.PerformOutcomes.Skip(4).Select(o => $$$"""{"kind":"perform","target":{"name":"customer"},"action":"invoke","outcome":"{{{o}}}"}""")
        ];
        Check(expected, Saved(path).Skip(1));
        ExternalScenarios.Load(path);
    });

    [Fact]
    public Task EveryExpectationIsWrittenAsTheSchemaSpellsIt() => Session(80, 25, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        Level[] name = [new(Name: "status")];
        await keys.Expect(name);
        await keys.Expect(null, modal: "none");
        await keys.Expect(name, modal: "any", wait: "0");
        await keys.Expect(name, value: "");
        await keys.Expect(name, value: "Saved 12", wait: "3000");
        await keys.Expect(name, states: ["enabled", "!focused", "current"]);
        foreach (string outcome in SemanticSteps.ExpectOutcomes.Skip(1)) await keys.Expect(name, outcome);
        await Save(app, bridge, editor);
        Check([
            """{"kind":"expect","target":{"name":"status"}}""",
            """{"kind":"expect","modal":"none"}""",
            """{"kind":"expect","target":{"name":"status"},"modal":"any","timeoutMilliseconds":0}""",
            """{"kind":"expect","target":{"name":"status"},"value":""}""",
            """{"kind":"expect","target":{"name":"status"},"value":"Saved 12","timeoutMilliseconds":3000}""",
            """{"kind":"expect","target":{"name":"status"},"states":["enabled","!focused","current"]}""",
            """{"kind":"expect","target":{"name":"status"},"outcome":"notFound"}""",
            """{"kind":"expect","target":{"name":"status"},"outcome":"ambiguous"}""",
            """{"kind":"expect","target":{"name":"status"},"outcome":"incomplete"}"""], Saved(path).Skip(1));
        ExternalScenarios.Load(path);
    });

    private static void Check(string[] expected, IEnumerable<JsonNode?> steps) => Assert.Equal(expected, steps.Select(s => s!.ToJsonString(Plain)));
    private static readonly System.Text.Json.JsonSerializerOptions Plain = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private const string HandWritten = """
        {
          "$schema": "https://example.invalid/scenario.json",
          "schema": "tsharpworkbench.scenario", "version": 1,
          "id": "semantic/hand", "title": "Hand written", "description": "d", "backend": "proxy-logical", "expectedOutcome": "passed",
          "steps": [
            { "kind": "key", "key": "kbF10" },
            { "note": "first", "outcome": "success", "action": "setText", "text": "", "target": { "within": { "name": "form" }, "name": "field" }, "kind": "perform" },
            { "kind": "expect", "timeoutMilliseconds": 0, "outcome": "found", "states": ["!focused", "enabled"], "value": "", "target": { "name": "field" } },
            { "kind": "checkpoint", "id": "end" }
          ]
        }
        """;

    [Fact]
    public Task HandWrittenStepsAreKeptAndOnlyTheEditedValueChanges() => Session(80, 25, HandWritten, async (app, bridge, keys, editor, path) =>
    {
        string original = File.ReadAllText(path);
        for (int i = 1; i <= 2; i++)
        {
            // Looking (Esc), and OK without a change: the document is not touched.
            foreach (ushort end in new[] { Keys.kbEsc, Keys.kbAltK })
            {
                await bridge.Invoke(() => { editor.SelectSteps(i); editor.Steps.Select(); });
                Press(Keys.kbEnter); await keys.Top<WorkbenchScenarioStepDialog>();
                Press(Keys.kbAltS); await keys.Top<WorkbenchSelectorDialog>(); Press(end); await keys.Top<WorkbenchScenarioStepDialog>();
                Press(end); await keys.Closed();
                await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
            }
        }
        Press(Keys.kbCtrlS); await Settle(bridge); Assert.Equal(original, File.ReadAllText(path));
        await bridge.Invoke(() => { editor.SelectSteps(2); editor.Steps.Select(); });
        Press(Keys.kbEnter); var panel = (ExpectStepPanel)(await keys.Top<WorkbenchScenarioStepDialog>()).Panel;
        // "visible" is the first state; the two that were there keep their order.
        Press(Keys.kbAltT); Press(' '); await keys.Accept();
        await Save(app, bridge, editor);
        var steps = Saved(path);
        Check(["""{"kind":"key","key":"kbF10"}""",
            """{"note":"first","outcome":"success","action":"setText","text":"","target":{"within":{"name":"form"},"name":"field"},"kind":"perform"}""",
            """{"kind":"expect","timeoutMilliseconds":0,"outcome":"found","states":["!focused","enabled","visible"],"value":"","target":{"name":"field"}}""",
            """{"kind":"checkpoint","id":"end"}"""], steps);
        Assert.StartsWith("https://example.invalid", (string)JsonNode.Parse(File.ReadAllText(path))!["$schema"]!);
        // Closed and opened again: the same content, the value found again by the dialog.
        await bridge.Invoke(editor.CloseApproved);
        editor = await Wait(bridge, () => app.Project!.OpenScenarioEditor(path));
        await bridge.Invoke(() => { editor.SelectSteps(2); editor.Steps.Select(); });
        string saved = File.ReadAllText(path);
        Press(Keys.kbEnter); panel = (ExpectStepPanel)(await keys.Top<WorkbenchScenarioStepDialog>()).Panel;
        await bridge.Invoke(() => { Assert.Equal(1u, panel.CheckValue.value); Assert.Equal("", panel.ValueField.Data); Assert.Equal("0", panel.WaitField.Data); Assert.Equal("found (default)", panel.Outcome.Text); });
        Press(Keys.kbAltK); await keys.Closed();
        await bridge.Invoke(() => { Assert.False(editor.Document.Dirty); editor.CloseApproved(); });
        Assert.Equal(saved, File.ReadAllText(path));
    });

    // Items of a list: written with the keys of their dialog, refused with a reason, kept, and taken away again.
    [Fact]
    public Task ItemExpectationsAreWrittenChangedAndRemoved() => Session(80, 25, Head + """
        {"kind":"expect","target":{"name":"list"}},
        {"kind":"checkpoint","id":"end"}]}
        """, async (app, bridge, keys, editor, path) =>
    {
        async Task<WorkbenchItemsDialog> Open()
        {
            await bridge.Invoke(() => { editor.SelectSteps(0); editor.Steps.Select(); });
            Press(Keys.kbEnter); await keys.Top<WorkbenchScenarioStepDialog>();
            Press(Keys.kbAltI); return await keys.Top<WorkbenchItemsDialog>();
        }
        var dialog = await Open();
        Press(Keys.kbAltT); Type("20");
        Press(Keys.kbAltM); Type("x Berlin"); Press(Keys.kbAltK);
        await Until(bridge, () => dialog.NoticeText.Contains("1 Berlin"));
        Press(Keys.kbAltM); Press(Keys.kbCtrlHome); for (int i = 0; i < 8; i++) Press(Keys.kbDel);
        Type("1 Berlin"); Press(Keys.kbEnter); Type("0 New York");
        Press(Keys.kbAltK); await Until(bridge, () => dialog.NoticeText.Contains("require 'scope'"));
        await keys.Choose(dialog.Scope, Keys.kbAltA, "all");
        Press(Keys.kbAltQ); Type("Oslo"); Press(Keys.kbEnter); Type("Paris");
        Press(Keys.kbAltP); Type("2");
        await Capture(bridge, "expect-items");
        Press(Keys.kbAltK);
        var step = await keys.Top<WorkbenchScenarioStepDialog>();
        await Until(bridge, () => ((ExpectStepPanel)step.Panel).ItemsText.StartsWith("Items: 20 in total; among all: 1 x"));
        await Capture(bridge, "expect-with-items");
        await keys.Accept();
        string items = """{"count":20,"focusedIndex":2,"scope":"all","occurrences":[{"text":"Berlin","times":1},{"text":"New York","times":0}],"sequence":["Oslo","Paris"]}""";
        await bridge.Invoke(() => { Check(["{\"kind\":\"expect\",\"target\":{\"name\":\"list\"},\"items\":" + items + "}"], [editor.Document.Steps[0].ToJson()]); Assert.DoesNotContain(editor.Problems, p => p.Severity == ScenarioProblemSeverity.Error); });

        // Opened and accepted without a change: nothing is dirty after a save.
        await Save(app, bridge, editor); string saved = File.ReadAllText(path);
        await Open(); Press(Keys.kbAltK); await keys.Top<WorkbenchScenarioStepDialog>(); await keys.Accept();
        await bridge.Invoke(() => Assert.False(editor.Document.Dirty)); Assert.Equal(saved, File.ReadAllText(path));

        // Cancelled: kept. Everything cleared: gone.
        await Open(); Press(Keys.kbAltT); Press(Keys.kbDel); Press(Keys.kbEsc); await keys.Top<WorkbenchScenarioStepDialog>(); await keys.Accept();
        await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
        dialog = await Open();
        await bridge.Invoke(() =>
        {
            dialog.Count.SetData(""); dialog.Position.SetData(""); dialog.Scope.SelectedIndex = 0;
            foreach (var memo in new[] { dialog.Occurrences, dialog.Sequence }) memo.SetData(new TMemoData(0) { length = 0, buffer = [] });
        });
        Press(Keys.kbAltK); await keys.Top<WorkbenchScenarioStepDialog>(); await keys.Accept();
        await bridge.Invoke(() => Check(["""{"kind":"expect","target":{"name":"list"}}"""], [editor.Document.Steps[0].ToJson()]));
    });

    // What the schema does not know is shown and kept, also inside the selector; the values it refuses are named by their place.
    [Fact]
    public Task UnknownPropertiesAndWrongValuesAreKeptAndLocated() => Session(80, 25, Head + """
        {"kind":"perform","target":{"name":"a","x-hint":{"n":1},"within":{"role":"Buton"}},"action":"press","x-owner":"me"},
        {"kind":"expect","target":{"name":"a"},"states":["shiny"],"timeoutMilliseconds":"soon"},
        {"kind":"expect","target":{"name":"a"},"timeoutMilliseconds":20000},
        {"kind":"checkpoint","id":"end"}]}
        """, async (app, bridge, keys, editor, path) =>
    {
        await bridge.Invoke(() =>
        {
            string[] at = editor.Problems.Where(p => p.Severity == ScenarioProblemSeverity.Error).Select(p => p.Location).ToArray();
            foreach (string place in new[] { "$.steps[0].x-owner", "$.steps[0].target.x-hint", "$.steps[0].target.within.role", "$.steps[1].timeoutMilliseconds" }) Assert.Contains(place, at);
            Assert.Contains(editor.Problems, p => p.Location == "$.steps[2].timeoutMilliseconds" && p.Severity == ScenarioProblemSeverity.Warning && p.Message.Contains("9000"));
            editor.SelectSteps(0); editor.Steps.Select();
        });
        Press(Keys.kbEnter); var dialog = await keys.Top<WorkbenchScenarioStepDialog>(); var panel = (PerformStepPanel)dialog.Panel;
        await bridge.Invoke(() => { Assert.Equal("? press", panel.Action.Text); Laid(dialog, app.DeskTop!); });
        Press(Keys.kbAltS); var selector = await keys.Top<WorkbenchSelectorDialog>();
        await bridge.Invoke(() => Assert.Contains("x-hint", selector.AdviceText));
        Press(Keys.kbAltK); await Until(bridge, () => selector.NoticeText.StartsWith("target.within.role: "));
        await bridge.Invoke(() => { Assert.Equal(1, selector.Scopes.focused); Assert.True(selector.RoleField.GetState(Views.sfFocused)); Assert.Equal("? Buton", selector.RoleField.Text); });
        await Capture(bridge, "selector-refused");
        await keys.Choose(selector.RoleField, Keys.kbAltR, "Button");
        Press(Keys.kbAltK); await keys.Top<WorkbenchScenarioStepDialog>();
        await keys.Choose(panel.Action, Keys.kbAltA, "invoke");
        // The dialog cannot make the unknown properties valid, and does not remove them either.
        Press(Keys.kbAltK); await Until(bridge, () => dialog.NoticeText.Contains("x-hint") || app.DeskTop!.TopView() is not TDialog);
        await bridge.Invoke(() => Assert.Contains("target.x-hint", dialog.NoticeText));
        Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() => Assert.False(editor.Document.Dirty));
    });

    [Fact]
    public Task RefusedValuesNameTheirFieldAndNothingIsAdded() => Session(80, 25, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        async Task Refused(string start) { Press(Keys.kbAltK); var d = await keys.Top<WorkbenchScenarioStepDialog>(); await Until(bridge, () => d.NoticeText.StartsWith(start)); }
        var perform = await keys.NewAction();
        await Refused("target: ");
        await bridge.Invoke(() => Assert.True(perform.SelectorButton.GetState(Views.sfFocused)));
        await keys.Select(new Level(Name: "a")); await Refused("action: ");
        await bridge.Invoke(() => Assert.True(perform.Action.GetState(Views.sfFocused)));
        await keys.Choose(perform.Action, Keys.kbAltA, "setText");
        await bridge.Invoke(() => perform.EnteredText.SetData(new string('x', SemanticSteps.MaximumText + 1)));
        await Refused("text: ");
        Press(Keys.kbEsc); await keys.Closed();
        var expect = await keys.NewExpectation();
        await Refused("target: ");
        await keys.Select(new Level(Name: "a"));
        Press(Keys.kbAltW); Type("25001"); await Refused("timeoutMilliseconds: ");
        await bridge.Invoke(() => { Assert.True(expect.WaitField.GetState(Views.sfFocused)); expect.WaitField.SetData("1.5"); });
        await Refused("timeoutMilliseconds: ");
        Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() => { Assert.False(editor.Document.Dirty); Assert.Single(editor.Document.Steps); });
    });

    [Fact]
    public Task ChoicesThatDoNotGoTogetherAreNotWritten() => Session(80, 25, Head + """
        {"kind":"expect","target":{"name":"a"},"value":"v","states":["enabled"],"x-tool":true},{"kind":"checkpoint","id":"end"}]}
        """, async (app, bridge, keys, editor, path) =>
    {
        await bridge.Invoke(() => { editor.SelectSteps(0); editor.Steps.Select(); });
        Press(Keys.kbEnter); var dialog = await keys.Top<WorkbenchScenarioStepDialog>(); var panel = (ExpectStepPanel)dialog.Panel;
        await keys.Choose(panel.Outcome, Keys.kbAltU, "notFound");
        await bridge.Invoke(() => { Assert.True(panel.ValueField.GetState(Views.sfDisabled)); Assert.True(panel.StateMarks.GetState(Views.sfDisabled)); Assert.Contains("left out", panel.HintText); });
        // Back again: what was there is still there.
        await keys.Choose(panel.Outcome, Keys.kbAltU, "found");
        await bridge.Invoke(() => { Assert.False(panel.ValueField.GetState(Views.sfDisabled)); Assert.Equal("v", panel.ValueField.Data); });
        // To the other kind: target and unknown property stay, what only an expectation has goes. Leaving the chooser changes nothing.
        Press(Keys.kbAltO); Type("kept"); Press(Keys.kbAltG); await keys.Top<WorkbenchStepKindDialog>(); Press(Keys.kbEsc);
        dialog = await keys.Top<WorkbenchScenarioStepDialog>();
        await bridge.Invoke(() => { Assert.Equal("kept", dialog.NoteField.Data); Assert.IsType<ExpectStepPanel>(dialog.Panel); });
        Press(Keys.kbAltG); var chooser = await keys.Top<WorkbenchStepKindDialog>(); Press(Keys.kbUp); await Until(bridge, () => chooser.Selected == "perform"); Press(Keys.kbEnter);
        dialog = await Wait(bridge, () => app.DeskTop!.TopView() is WorkbenchScenarioStepDialog { Panel: PerformStepPanel } d ? d : null);
        await keys.Choose(((PerformStepPanel)dialog.Panel).Action, Keys.kbAltA, "invoke");
        await keys.Accept();
        await bridge.Invoke(() => Check(["""{"kind":"perform","target":{"name":"a"},"x-tool":true,"note":"kept","action":"invoke"}"""], [editor.Document.Steps[0].ToJson()]));
    });

    [Fact]
    public Task WhiteBoxDocumentsSayWhyAndKeepTheirSteps()
    {
        string document = Head.Replace("\"backend\":\"proxy-logical\"", "\"fixture\":\"f/x\"") + """{"kind":"perform","target":{"name":"a"},"action":"invoke"},{"kind":"checkpoint","id":"end"}]}""";
        return Session(120, 36, document, async (app, bridge, keys, editor, path) =>
        {
            Press(Keys.kbCtrlA); Press(Keys.kbCtrlE);
            await Until(bridge, () => app.Notifications.History.Count(n => n.Message.Contains("Black-Box Mode")) == 2);
            await bridge.Invoke(() => Assert.Null(app.DeskTop!.TopView() as TDialog));
            Press(Keys.kbIns); var chooser = await keys.Top<WorkbenchStepKindDialog>();
            Press(Keys.kbEnd); Press(Keys.kbEnter); await Until(bridge, () => chooser.NoticeText.Contains("proxy-logical"));
            await Capture(bridge, "add-step-whitebox");
            Press(Keys.kbEsc); await keys.Closed();
            await bridge.Invoke(() => { Assert.Contains(editor.Problems, p => p.Location == "$.steps[0].kind" && p.Message.Contains("proxy-logical")); editor.SelectSteps(0); editor.Steps.Select(); });
            Press(Keys.kbEnter); var dialog = await keys.Top<WorkbenchScenarioStepDialog>();
            await bridge.Invoke(() => Assert.Contains("Black-Box Mode", ((PerformStepPanel)dialog.Panel).HintText));
            Press(Keys.kbAltK); await keys.Closed();
            Press(Keys.kbCtrlS); await Settle(bridge);
            Assert.Equal(document, File.ReadAllText(path));
        });
    }

    [Fact]
    public Task StepsAreDuplicatedMovedAndDeletedLikeAnyOther() => Session(120, 36, HandWritten, async (app, bridge, keys, editor, path) =>
    {
        string Kinds() => string.Join(' ', editor.Document.Steps.Select(s => s.Kind));
        await bridge.Invoke(() => { editor.SelectSteps(1); editor.Steps.Select(); });
        Press(Keys.kbAltC); await Until(bridge, () => Kinds() == "key perform perform expect checkpoint");
        await bridge.Invoke(() => Assert.True(editor.Document.Steps[1].SameJson(editor.Document.Steps[2])));
        Press(Keys.kbAltD); await Until(bridge, () => Kinds() == "key perform expect perform checkpoint");
        Press(Keys.kbAltU); await Until(bridge, () => Kinds() == "key perform perform expect checkpoint");
        Press(Keys.kbDel); await Until(bridge, () => Kinds() == "key perform expect checkpoint");
        // A cancelled new step leaves nothing behind.
        await keys.NewExpectation(); Press(Keys.kbEsc); await keys.Closed();
        await bridge.Invoke(() => Assert.Equal("key perform expect checkpoint", Kinds()));
        await Save(app, bridge, editor);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(HandWritten), JsonNode.Parse(File.ReadAllText(path))));
        Assert.Equal(["$schema", "schema", "version", "id", "title", "description", "backend", "expectedOutcome", "steps"], JsonNode.Parse(File.ReadAllText(path))!.AsObject().Select(p => p.Key));
    });

    [Fact]
    public Task EnteredTextIsMaskedAndNeverListed() => Session(120, 36, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        const string secret = "Hunter2zz";
        bool Seen() => string.Join("\n", Rows()).Contains(secret);
        var panel = await keys.NewAction();
        await keys.Select(new Level(Name: "note"));
        await keys.Choose(panel.Action, Keys.kbAltA, "setText");
        Press(Keys.kbAltX); Type(secret); await Settle(bridge);
        await bridge.Invoke(() => { Assert.Equal(secret, panel.EnteredText.Data); Assert.False(Seen()); Assert.Contains("plain text", panel.TextHint); });
        Press(Keys.kbAltH); await Until(bridge, Seen);
        Press(' '); await Until(bridge, () => !Seen());
        await keys.Accept();
        await Settle(bridge);
        await bridge.Invoke(() =>
        {
            Assert.False(Seen());
            Assert.Contains(Enumerable.Range(0, editor.StepFields.range).Select(i => editor.StepFields.GetText(i, 200)), l => l.Contains("9 characters, not shown"));
            Assert.DoesNotContain(app.Notifications.History, n => (n.Message + n.Details).Contains(secret));
        });
        await Capture(bridge, "editor-secret");
        await Save(app, bridge, editor);
        Assert.Equal(secret, (string)Saved(path)[1]!["text"]!);   // as disclosed in the dialog
        await bridge.Invoke(() => { Assert.False(Seen()); Assert.DoesNotContain(app.Notifications.History, n => (n.Message + n.Details).Contains(secret)); });
        // Opened again it is masked again.
        await bridge.Invoke(() => editor.Steps.Select()); Press(Keys.kbEnter); await keys.Top<WorkbenchScenarioStepDialog>(); await Settle(bridge);
        await bridge.Invoke(() => Assert.False(Seen()));
        Press(Keys.kbEsc); await keys.Closed();
    });

    [Fact]
    public Task HelpOpensTheTopicOfSemanticSteps() => Session(120, 36, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        async Task Topic<T>() where T : TDialog
        {
            await keys.Top<T>(); Press(Keys.kbF1); await Wait(bridge, () => app.HelpWindow);
            await Until(bridge, () => string.Join(" ", Rows()).Contains("A semantic step asks the application itself"));
            await Capture(bridge, "help"); Press(Keys.kbEsc); await Until(bridge, () => app.HelpWindow is null); await keys.Top<T>();
        }
        await keys.NewAction(); await Topic<WorkbenchScenarioStepDialog>();
        Press(Keys.kbAltS); await Topic<WorkbenchSelectorDialog>(); Press(Keys.kbEsc);
        await keys.Top<WorkbenchScenarioStepDialog>(); Press(Keys.kbEsc); await keys.Closed();
    });

    // Eight levels, a list that scrolls, and a scope taken out of the middle.
    [Fact]
    public Task ScopesAreAddedAndRemovedAnywhere() => Session(80, 25, Head + """{"kind":"checkpoint","id":"end"}]}""", async (app, bridge, keys, editor, path) =>
    {
        await keys.NewAction();
        await keys.Select(Enumerable.Range(1, 8).Select(i => new Level(Name: "n" + i)).ToArray());
        Press(Keys.kbAltS); var dialog = await keys.Top<WorkbenchSelectorDialog>();
        Press(Keys.kbAltW); await Until(bridge, () => dialog.NoticeText.Contains("At most 8"));
        Press(Keys.kbAltP); Press(Keys.kbDown); await Until(bridge, () => dialog.Scopes.focused == 1 && dialog.NameField.Data == "n2");
        Press(Keys.kbAltM); await Until(bridge, () => dialog.Scopes.range == 7 && dialog.Scopes.focused == 0);
        Press(Keys.kbAltW); await Until(bridge, () => dialog.Scopes.range == 8 && dialog.Scopes.focused == 1); Type("new"); await Settle(bridge);
        await Capture(bridge, "selector-deep");
        Press(Keys.kbEnter); var step = await keys.Top<WorkbenchScenarioStepDialog>();
        await keys.Choose(((PerformStepPanel)step.Panel).Action, Keys.kbAltA, "invoke"); await keys.Accept();
        await bridge.Invoke(() => Assert.Equal("invoke @n1 in @new in @n3 in @n4 in @n5 in @n6 in @n7 in @n8", editor.Document.Steps[1].Name));
    });
}
