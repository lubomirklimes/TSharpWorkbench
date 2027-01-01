using System.Text.RegularExpressions;

namespace TSharpWorkbench.Testing;

/// <summary>One step that acts on what surrounds the application instead of on its views: the isolated clipboard of the session,
/// files dropped on the window, or the life of the process. Only for the backend <c>proxy-logical</c>.</summary>
/// <param name="Action">Clipboard only (<see cref="SessionSteps.ClipboardActions"/>).</param>
/// <param name="Text">Clipboard <c>set</c> and <c>expect</c> only. Lines end with LF; an empty text means an empty clipboard.</param>
/// <param name="Files">Names of the files a <c>dropFiles</c> step delivers. The controller creates them in a private folder; a path is
/// never accepted, so no file of the user can be named.</param>
public sealed record SessionStep(string Kind, string? Action = null, string? Text = null, string[]? Files = null, int? X = null, int? Y = null)
{
    /// <summary>For step names and reports; never the clipboard text.</summary>
    public string Describe() => Kind switch
    {
        SessionSteps.Clipboard => Action ?? "?",
        SessionSteps.DropFiles => $"{Files?.Length ?? 0} file{(Files?.Length == 1 ? "" : "s")}@{X},{Y}",
        _ => "application"
    };
}

/// <summary>What the target reports for a <see cref="SessionStep"/>. <see cref="Detail"/> holds lengths and positions, never text.</summary>
public sealed record SessionResult(bool Met, string Outcome, string? Detail = null);

public static class SessionSteps
{
    public const string Clipboard = "clipboard", DropFiles = "dropFiles", Restart = "restart";
    public static readonly string[] Kinds = [Clipboard, DropFiles, Restart];
    public const string Set = "set", Clear = "clear", Disable = "disable", Expect = "expect";
    /// <summary><c>disable</c>: the service reports that no clipboard is available, until the next <c>set</c> or <c>clear</c>.</summary>
    public static readonly string[] ClipboardActions = [Set, Clear, Disable, Expect];
    /// <summary>Features a target advertises in <see cref="AutomationCapabilities.Semantic"/>.</summary>
    public const string ClipboardFeature = "clipboard/1", DropFeature = "file-drop/1";
    public const string Done = "done", Different = "different", Unavailable = "unavailable", NoReceiver = "noReceiver", Failed = "failed";
    public const int MaximumText = 4096, MaximumFiles = 16, MaximumRestarts = 4;
    /// <summary>Set for the target: <c>native</c> leaves the clipboard of the system in place (explicit qualification only).</summary>
    internal const string ClipboardVariable = "TSHARPVISION_PROXY_CLIPBOARD";
    /// <summary>Set for the target only when the scenario drops files: the folder that holds them.</summary>
    internal const string DropVariable = "TSHARPVISION_PROXY_DROP";
    private static readonly Regex reserved = new(@"^(CON|PRN|AUX|NUL|COM\d|LPT\d)(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Null when the step is well formed, otherwise what is wrong with it.</summary>
    public static string? Problem(SessionStep? s) => Problem(s, out _);

    internal static string? Problem(SessionStep? s, out string field)
    {
        field = "";
        if (s is null || !Kinds.Contains(s.Kind)) return "unknown session step";
        if (s.Kind == Clipboard)
        {
            if (!ClipboardActions.Contains(s.Action)) { field = "action"; return "action must be " + string.Join(", ", ClipboardActions); }
            field = "text";
            if ((s.Action is Set or Expect) != (s.Text is not null)) return "'text' belongs to set and expect, which require it";
            if (s.Text is { Length: > MaximumText }) return $"'text' has more than {MaximumText} characters";
            if (s.Text is { } text && (text.Any(c => char.IsControl(c) && c is not ('\n' or '\t')) || !WellFormed(text)))
                return "'text' holds characters, tabs and line ends written as \\n; no carriage returns or other control characters";
            field = "";
            return s.Files is null && s.X is null && s.Y is null ? null : "a clipboard step has only 'action' and 'text'";
        }
        if (s.Action is not null || s.Text is not null) return "'action' and 'text' belong to a clipboard step";
        if (s.Kind == Restart) return s.Files is null && s.X is null && s.Y is null ? null : "a restart step has no fields";
        if (s.X is not (>= 0 and < GridLimits.MaxWidth)) { field = "x"; return "'x' is the column of the drop, from 0"; }
        if (s.Y is not (>= 0 and < GridLimits.MaxHeight)) { field = "y"; return "'y' is the row of the drop, from 0"; }
        field = "files";
        if (s.Files is not { Length: > 0 and <= MaximumFiles }) return $"'files' has 1 to {MaximumFiles} names";
        if (s.Files.Any(f => !ValidName(f))) return "a file is named without a folder, with at most 100 characters that every system allows";
        if (s.Files.Distinct(StringComparer.OrdinalIgnoreCase).Count() != s.Files.Length) return "two files have the same name";
        field = "";
        return null;
    }

    private static bool ValidName(string? name) => name is { Length: > 0 and <= 100 } && name.Trim() == name && name[^1] != '.' && WellFormed(name)
        && !name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) && !reserved.IsMatch(name);

    private static bool WellFormed(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (char.IsSurrogate(text[i]) && !(i + 1 < text.Length && char.IsSurrogatePair(text[i], text[++i]))) return false;
        return true;
    }

    internal static SessionResult Checked(SessionResult? result) =>
        result is { Outcome: Done or Different or Unavailable or NoReceiver or Failed } && result.Met == (result.Outcome == Done)
            ? result : throw new IOException("Malformed session step result.");
}
