using TSharpWorkbench.Testing;

/// <summary>The severity a new suggestion starts with, by what the assertion checks. It is applied once, when the suggestion is
/// created: the tester's own choice in Review or in the assertion editor replaces it, and assertions that already exist in a
/// scenario never pass through here.</summary>
internal static class SuggestionSeverity
{
    /// <summary><c>error</c> for the state the recorded interaction led to and for whatever the tester picked; <c>warning</c> for
    /// the menu depth, the heuristic layout audit and every kind that no rule proposes.</summary>
    internal static string Default(string kind, string origin) => kind switch
    {
        // Dialogs, controls and their state.
        AssertionKinds.Modal or AssertionKinds.ViewVisible or AssertionKinds.ViewFocused => AssertionSeverity.Error,
        // Menu selection, the open submenu and the state of a menu entry.
        AssertionKinds.MenuSelected or AssertionKinds.SubmenuOpen or AssertionKinds.MenuItemState => AssertionSeverity.Error,
        // Expected content, also of a picked screen region, and the status line.
        AssertionKinds.ScreenContains or AssertionKinds.TextAt or AssertionKinds.StatusItem or AssertionKinds.StatusHint => AssertionSeverity.Error,
        // Geometry of one control counts only when the tester picked that control.
        AssertionKinds.NotClipped when origin == SuggestionOrigins.Pick => AssertionSeverity.Error,
        _ => AssertionSeverity.Warning,
    };
}
