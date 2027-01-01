using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace TSharpWorkbench.Testing;

/// <summary>Which node of the application's automation tree a semantic step means. Texts are compared ordinally; every given
/// property must match and exactly one node must be meant. There is deliberately no position or run-time id.</summary>
/// <param name="Name">The name the application assigned to the view: the most stable property.</param>
/// <param name="Role">Automation role, such as <c>Button</c>.</param>
/// <param name="Text">The displayed name; it changes with the language of the application.</param>
/// <param name="Type">Class name of the view, without namespace.</param>
/// <param name="Key">The application's key of an item; <see cref="Within"/> must then name the control that owns it.</param>
/// <param name="Within">Scope: only nodes below the one this selector finds.</param>
public sealed record SemanticSelector(string? Name = null, string? Role = null, string? Text = null, string? Type = null,
    string? Key = null, SemanticSelector? Within = null)
{
    /// <summary>For step names and reports.</summary>
    public string Describe() => string.Join(' ', new[] { Name is null ? null : "@" + Name, Role, Text is null ? null : "'" + Text + "'", Type, Key is null ? null : "#" + Key }
        .OfType<string>()) + (Within is null ? "" : " in " + Within.Describe());
}

/// <summary>One semantic step: <c>perform</c> does an action, <c>expect</c> observes. It runs through TSharpVision's automation
/// inside the target; it is never presented as keyboard or mouse input.</summary>
/// <param name="Outcome">Expected outcome (<see cref="SemanticSteps.PerformOutcomes"/>, <see cref="SemanticSteps.ExpectOutcomes"/>).</param>
/// <param name="Identity"><c>exact</c>: only the captured, verified target. <c>position</c>: found and acted on in one UI pass;
/// for controls whose items have no identity (check boxes, plain lists), and only when the document asks for it.</param>
/// <param name="Completion"><c>settled</c>: the action ended and the event loop became idle. <c>accepted</c>: the action may still
/// be running, as one that runs a dialog itself does; its end is checked before the scenario completes.</param>
/// <param name="Modal"><c>none</c> or <c>any</c>: whether a modal view must be running (expect only).</param>
public sealed record SemanticStep(string Kind, SemanticSelector? Target = null, string? Action = null, string? Text = null,
    string Outcome = "", string Identity = SemanticSteps.Exact, string Completion = SemanticSteps.Settled,
    string? Value = null, string[]? States = null, string? Modal = null, int TimeoutMilliseconds = 0)
{
    /// <summary>What must hold of the items of the target (expect only). A target that does not advertise
    /// <see cref="SemanticItemRules.Feature"/> is refused, because it would ignore this.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SemanticItems? Items { get; init; }

    public string Describe() => Kind == SemanticSteps.Perform ? Action + " " + Target!.Describe()
        : string.Join(' ', new[] { Target?.Describe(), Modal is null ? null : "modal:" + Modal }.OfType<string>());
}

/// <summary>What the target reports for a semantic step. Statuses are the framework's own, never reduced to success or failure.</summary>
/// <param name="Outcome">Match status when no single node was found, otherwise the action's status or <c>found</c>.</param>
/// <param name="Attempts">Captures used. For focus and select, a stale target is captured and resolved again once.</param>
/// <param name="Met">Whether the step's expectation held.</param>
public sealed record SemanticResult(string Outcome, string Completion, int Attempts, bool Met, string? Detail = null,
    SemanticNode? Node = null, string? Modal = null)
{
    /// <summary>What was seen of the items, when the step asked about them.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SemanticItemsSeen? Items { get; init; }
}

/// <summary>The node a step used. Bounds are logical cells of the screen, never pixels.</summary>
public sealed record SemanticNode(string Role, string? Name, string? Text, string? Value, string Type, string? Key,
    string[] States, CellRect? Bounds);

/// <summary>A semantic step as executed, kept as evidence apart from cells and native captures.</summary>
public sealed record SemanticRecord(int Step, string Kind, string Description, string ExpectedOutcome, SemanticResult Result);

public static class SemanticSteps
{
    public const string Feature = "semantic/1";
    public const string Perform = "perform", Expect = "expect";
    /// <summary>Wire only: waits for the actions that were reported as accepted. Never part of a document.</summary>
    internal const string Drain = "drain";
    public const string Exact = "exact", Position = "position", Settled = "settled", Accepted = "accepted";
    public const string Success = "success", Found = "found", NotFound = "notFound", Unverifiable = "unverifiable", None = "none", Any = "any";
    public const int MaximumTimeout = 25_000, MaximumText = 1024, MaximumNesting = 8;
    public static readonly string[] Kinds = [Perform, Expect];
    public static readonly string[] Actions = ["invoke", "focus", "select", "toggle", "setText", "expand", "collapse"];
    private static readonly string[] matches = [NotFound, "ambiguous", "incomplete"];
    public static readonly string[] ExpectOutcomes = [Found, .. matches];
    /// <summary><c>unverifiable</c>: the item has no exact identity, so an exact action was not attempted.</summary>
    public static readonly string[] PerformOutcomes = [Success, .. matches, Unverifiable, "stale", "unsupported", "disabled", "hidden", "blocked", "refused", "invalidArgument"];
    public static readonly string[] States = ["visible", "enabled", "focused", "selected", "checked", "modal", "active", "default", "password",
        "hasSubmenu", "indeterminate", "truncated", "expanded", "collapsed", "current"];
    /// <summary>The roles of TSharpVision 2.0 (<c>AutomationRole</c>).</summary>
    public static readonly string[] Roles = ["Unknown", "Application", "Desktop", "Window", "Dialog", "Group", "MenuBar", "Menu", "MenuItem", "StatusLine", "StatusItem",
        "Button", "Label", "Text", "InputLine", "CheckBoxGroup", "CheckBox", "RadioGroup", "RadioButton", "ListBox", "ListItem", "ScrollBar", "ProgressBar", "Editor",
        "Table", "TableColumn", "TableRow", "Custom", "ComboBox", "Tree", "TreeItem"];
    private static readonly Regex word = new("^[A-Za-z][A-Za-z0-9_`]{0,127}$", RegexOptions.CultureInvariant);

    /// <summary>Null when the step is well formed, otherwise what is wrong with it.</summary>
    public static string? Problem(SemanticStep? s) => Problem(s, out _);

    /// <summary>As <see cref="Problem(SemanticStep?)"/>, also naming the property it is about, such as <c>target.within.role</c>;
    /// empty when the step as a whole is meant.</summary>
    internal static string? Problem(SemanticStep? s, out string field)
    {
        field = "";
        if (s is null) return "semantic step missing";
        if (s.Kind == Drain) return s == new SemanticStep(Drain) ? null : "malformed drain";
        if (!Kinds.Contains(s.Kind)) return "unknown semantic kind";
        if (s.Target is { } target && Problem(target, 0, "target", out field) is { } wrong) return wrong;
        if (s.Kind == Perform)
        {
            if (s.Target is null) { field = "target"; return "perform requires 'target'"; }
            if (!Actions.Contains(s.Action)) { field = "action"; return "action must be " + string.Join(", ", Actions); }
            if ((s.Action == "setText") != (s.Text is not null)) { field = "text"; return "'text' belongs to setText, which requires it"; }
            if (s.Text is { Length: > MaximumText }) { field = "text"; return $"'text' has more than {MaximumText} characters"; }
            if (!PerformOutcomes.Contains(s.Outcome)) { field = "outcome"; return "outcome must be " + string.Join(", ", PerformOutcomes); }
            if (s.Identity is not (Exact or Position)) { field = "identity"; return "identity must be exact or position"; }
            if (s.Completion is not (Settled or Accepted)) { field = "completion"; return "completion must be settled or accepted"; }
            return s.Value is null && s.States is null && s.Modal is null && s.Items is null && s.TimeoutMilliseconds == 0 ? null : "perform does not observe; use expect";
        }
        if (s.Action is not null || s.Text is not null || s.Identity != Exact || s.Completion != Settled) return "expect does not act; use perform";
        if (s.Target is null && s.Modal is null) { field = "target"; return "expect requires 'target' or 'modal'"; }
        if (s.Modal is not (null or None or Any)) { field = "modal"; return "modal must be none or any"; }
        if (!ExpectOutcomes.Contains(s.Outcome)) { field = "outcome"; return "outcome must be " + string.Join(", ", ExpectOutcomes); }
        if (s.Target is null && (s.Outcome != Found || s.Value is not null || s.States is not null || s.Items is not null)) { field = "target"; return "'outcome', 'value', 'states' and 'items' require 'target'"; }
        if (s.Outcome != Found && (s.Value is not null || s.States is not null || s.Items is not null)) { field = "outcome"; return "'value', 'states' and 'items' require the outcome found"; }
        if (s.Items is { } items && SemanticItemRules.Problem(items, "items", out field) is { } bad) return bad;
        if (s.Value is { Length: > MaximumText }) { field = "value"; return $"'value' has more than {MaximumText} characters"; }
        if (s.States is { } states && (states.Length is 0 or > 16 || states.Any(x => x is null || !States.Contains(x.TrimStart('!')) || x.StartsWith("!!", StringComparison.Ordinal))
            || states.Select(x => x.TrimStart('!')).Distinct(StringComparer.Ordinal).Count() != states.Length)) { field = "states"; return "states must be different names, each optionally after '!': " + string.Join(", ", States); }
        if (s.TimeoutMilliseconds is >= 0 and <= MaximumTimeout) return null;
        field = "timeoutMilliseconds";
        return $"timeoutMilliseconds must be 0 to {MaximumTimeout}";
    }

    internal static string? Problem(SemanticSelector s) => Problem(s, 0, "target", out _);

    private static string? Problem(SemanticSelector s, int depth, string at, out string field)
    {
        field = at;
        if (depth == MaximumNesting) return $"more than {MaximumNesting} selectors are nested";
        if (new[] { s.Name, s.Role, s.Text, s.Type, s.Key }.All(x => x is null)) return "a selector requires name, role, text, type or key";
        if (Bad(s.Name) || Bad(s.Text) || Bad(s.Key)) { field = at + (Bad(s.Name) ? ".name" : Bad(s.Text) ? ".text" : ".key"); return "selector texts have 1 to 256 characters and are not blank"; }
        if (s.Role is { } role && !Roles.Contains(role)) { field = at + ".role"; return "role must be " + string.Join(", ", Roles); }
        if (s.Type is { } type && !word.IsMatch(type)) { field = at + ".type"; return "type is a class name without namespace"; }
        if (s.Key is not null && (s.Within is null || s.Name is not null)) { field = at + ".key"; return "'key' requires 'within' and excludes 'name'"; }
        if (s.Within is { } scope) return Problem(scope, depth + 1, at + ".within", out field);
        field = "";
        return null;

        static bool Bad(string? x) => x is not null && (string.IsNullOrWhiteSpace(x) || x.Length > 256);
    }

    /// <summary>The controller's own judgement of a reply; the target's <see cref="SemanticResult.Met"/> alone is not trusted.</summary>
    internal static SemanticResult Checked(SemanticStep step, SemanticResult? result)
    {
        if (result is null || result.Completion is not (Settled or Accepted) || result.Attempts < 1
            || !(step.Kind == Drain ? result.Outcome is not null : (step.Kind == Perform ? PerformOutcomes : ExpectOutcomes).Contains(result.Outcome)))
            throw new IOException("Malformed semantic result.");
        bool agrees = step.Kind == Drain ? result is { Outcome: Success, Completion: Settled }
            : result.Outcome == step.Outcome && (result.Completion == Settled || step.Completion == Accepted);
        if (result.Met && !agrees) throw new IOException("Contradictory semantic result.");
        return result;
    }

    /// <summary>Entered text never reaches a report.</summary>
    internal static ScenarioStep Redact(ScenarioStep step) => step.Semantic is { Text: not null } s
        ? step with { Semantic = s with { Text = "[redacted]" } }
        : step.Session is { Text: not null } c ? step with { Session = c with { Text = "[redacted]" } } : step;
}
