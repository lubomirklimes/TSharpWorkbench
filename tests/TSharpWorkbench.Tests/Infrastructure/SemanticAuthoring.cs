using TSharpVision;
using TSharpVision.Constants;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests;

/// <summary>Writes semantic steps the way a user does: with the keys of the Scenario Editor and its dialogs, nothing else.</summary>
internal sealed class SemanticAuthoring(WorkbenchApp app, Bridge bridge)
{
    /// <summary>One level of a selector; the levels go from the element outwards.</summary>
    internal sealed record Level(string? Name = null, string? Role = null, string? Text = null, string? Type = null, string? Key = null);

    private static void Press(ushort key) => Core.ProjectInformationUxTests.Press(key);
    internal static void Press(char letter) { var ev = new TEvent { What = Events.evKeyDown }; ev.keyDown.keyCode = letter; ev.keyDown.charScan = new CharScanType(letter); TEventQueue.Enqueue(ev); }
    internal static void Type(string text) { foreach (char c in text) Press(c); }

    internal Task<T> Top<T>() where T : TDialog => Wait(bridge, () => app.DeskTop!.TopView() as T);
    internal Task Closed() => Until(bridge, () => app.DeskTop!.TopView() is not TDialog);
    internal WorkbenchScenarioEditorWindow Editor => (WorkbenchScenarioEditorWindow)app.DeskTop!.current!;

    /// <summary>Goes to a closed drop-down list with its key and types the first letter until the item shows.</summary>
    internal async Task Choose(TComboBox combo, ushort mnemonic, string item)
    {
        Press(mnemonic);
        await Until(bridge, () => combo.GetState(Views.sfFocused));
        bool Shows() => combo.Text == item || combo.Text == item + " (default)";
        for (int i = 0; i < 12; i++)
        {
            await Settle(bridge);
            bool done = false; await bridge.Invoke(() => done = Shows());
            if (done) return;
            Press(item[0]);
        }
        await Until(bridge, Shows, 1);
    }

    /// <summary>From an open step dialog through "Selector..." and back.</summary>
    internal async Task Select(params Level[] levels)
    {
        Press(Keys.kbAltS);
        var dialog = await Top<WorkbenchSelectorDialog>();
        for (int i = 0; i < levels.Length; i++)
        {
            if (i > 0) { Press(Keys.kbAltW); int at = i; await Until(bridge, () => dialog.Scopes.range == at + 1 && dialog.Scopes.focused == at); }
            var level = levels[i];
            if (level.Role is { } role) await Choose(dialog.RoleField, Keys.kbAltR, role);
            if (level.Name is { } name) { Press(Keys.kbAltN); Type(name); }
            if (level.Text is { } text) { Press(Keys.kbAltT); Type(text); }
            if (level.Type is { } type) { Press(Keys.kbAltY); Type(type); }
        }
        // A key needs the scope to be there first: back up the list and into the field.
        for (int i = 0; i < levels.Length; i++)
            if (levels[i].Key is { } key)
            {
                Press(Keys.kbAltP); Press(Keys.kbHome); for (int n = 0; n < i; n++) Press(Keys.kbDown);
                int at = i; await Until(bridge, () => dialog.Scopes.focused == at && !dialog.KeyField.GetState(Views.sfDisabled));
                Press(Keys.kbAltE); Type(key);
            }
        await Settle(bridge);
        Press(Keys.kbEnter);
        await Top<WorkbenchScenarioStepDialog>();
    }

    internal async Task<PerformStepPanel> NewAction() { Press(Keys.kbCtrlA); return (PerformStepPanel)(await Top<WorkbenchScenarioStepDialog>()).Panel; }
    internal async Task<ExpectStepPanel> NewExpectation() { Press(Keys.kbCtrlE); return (ExpectStepPanel)(await Top<WorkbenchScenarioStepDialog>()).Panel; }

    internal async Task Perform(Level[] target, string action, string? text = null, string? outcome = null, string? identity = null, string? completion = null, string? note = null)
    {
        var panel = await NewAction();
        await Select(target);
        await Choose(panel.Action, Keys.kbAltA, action);
        if (text is not null) { Press(Keys.kbAltX); Type(text); }
        if (outcome is not null) await Choose(panel.Outcome, Keys.kbAltU, outcome);
        if (identity is not null) await Choose(panel.Identity, Keys.kbAltI, identity);
        if (completion is not null) await Choose(panel.Completion, Keys.kbAltP, completion);
        if (note is not null) { Press(Keys.kbAltO); Type(note); }
        await Accept();
    }

    /// <param name="states">Names with "!" for a state that must not hold.</param>
    internal async Task Expect(Level[]? target, string? outcome = null, string? value = null, string[]? states = null, string? modal = null, string? wait = null)
    {
        var panel = await NewExpectation();
        if (target is not null) await Select(target);
        if (outcome is not null) await Choose(panel.Outcome, Keys.kbAltU, outcome);
        if (value is not null) { Press(Keys.kbAltV); Press(Keys.kbTab); Type(value); }
        foreach (string state in states ?? [])
        {
            Press(Keys.kbAltT);
            int index = Array.IndexOf(TSharpWorkbench.Testing.SemanticSteps.States, state.TrimStart('!'));
            for (int i = 0; i < 20; i++)
            {
                await Settle(bridge);
                int at = -1; await bridge.Invoke(() => at = panel.StateMarks.sel);
                if (at == index) break;
                Press(Keys.kbDown);
            }
            await Until(bridge, () => panel.StateMarks.sel == index, 1);
            Press(' '); if (state[0] == '!') Press(' ');
        }
        if (modal is not null) await Choose(panel.Modal, Keys.kbAltM, modal);
        if (wait is not null) { Press(Keys.kbAltW); Type(wait); }
        await Accept();
    }

    internal async Task Accept()
    {
        Press(Keys.kbAltK);
        await Settle(bridge);
        string? notice = null; await bridge.Invoke(() => notice = (app.DeskTop!.TopView() as WorkbenchScenarioStepDialog)?.NoticeText);
        if (notice is not null) throw new InvalidOperationException("The step was refused: " + notice);
    }
}
