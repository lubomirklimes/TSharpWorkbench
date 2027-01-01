using TSharpVision;
using TSharpWorkbench.Testing;

namespace TSharpWorkbench.Proxy;

/// <summary>The clipboard of one target process. It starts empty, is never connected with the clipboard of the system and ends with
/// the process, so a scenario neither sees nor changes what the user has copied.</summary>
internal sealed class IsolatedClipboard : IClipboardService
{
    private readonly object gate = new();
    private string? text;
    private bool disabled;

    public bool IsAvailable { get { lock (gate) return !disabled; } }
    public string? GetText() { lock (gate) return disabled ? null : text; }
    public bool TryGetText(out string value) { var held = GetText(); value = held ?? ""; return held is not null; }
    public bool SetText(string value)
    {
        lock (gate)
        {
            if (disabled) return false;
            text = Lines(value ?? "");
            return true;
        }
    }

    private static string Lines(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>Installs a new clipboard unless the application has chosen a service itself; null when it has.</summary>
    internal static IsolatedClipboard? Install()
    {
        // The default service is not public as such, but Reset makes it the active one.
        var current = ClipboardService.Current;
        ClipboardService.Reset();
        if (!ReferenceEquals(current, ClipboardService.Current)) { ClipboardService.Current = current; return null; }
        var own = new IsolatedClipboard();
        ClipboardService.Current = own;
        return own;
    }

    internal void Remove() { if (ReferenceEquals(ClipboardService.Current, this)) ClipboardService.Reset(); }

    /// <summary>UI thread. The reply never contains text: lengths and the place of the first difference only.</summary>
    internal SessionResult Execute(SessionStep step)
    {
        if (!ReferenceEquals(ClipboardService.Current, this)) return new(false, SessionSteps.Unavailable, "the application uses a clipboard service of its own");
        lock (gate)
        {
            switch (step.Action)
            {
                case SessionSteps.Set: disabled = false; text = step.Text; break;
                case SessionSteps.Clear: disabled = false; text = null; break;
                case SessionSteps.Disable: disabled = true; text = null; break;
                default:
                    if (disabled) return new(false, SessionSteps.Unavailable, "the clipboard was disabled by an earlier step");
                    string held = text ?? "", wanted = step.Text!;
                    if (held == wanted) break;
                    int at = held.Zip(wanted).TakeWhile(p => p.First == p.Second).Count();
                    return new(false, SessionSteps.Different, $"the clipboard holds {Size(held)}, expected {Size(wanted)}; the first difference is at character {at + 1}");
            }
            return new(true, SessionSteps.Done);
        }
    }

    private static string Size(string s) => s.Length == 0 ? "no text" : $"{s.Length} character{(s.Length == 1 ? "" : "s")} in {s.Count(c => c == '\n') + 1} line{(s.Contains('\n') ? "s" : "")}";
}
