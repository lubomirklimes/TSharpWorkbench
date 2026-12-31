namespace TSharpWorkbench.Testing;

/// <summary>
/// The display drivers of a target and the operating systems they exist on: the one list for recording, runs, the matrix,
/// environments, preparation and diagnostics. What a deployment contains, what a desktop offers and which evidence a driver
/// gives are separate questions (TargetDiagnostics, <see cref="OwnedTerminalProcess.Unavailable(string)"/>, <see cref="ProxyCaptureKinds"/>).
/// </summary>
internal static class TargetDrivers
{
    internal const string Headless = "NullDriver", Sdl = "SDLDriver", SdlGpu = "SDLGpuDriver", Console = "Win32ConsoleDriver", Terminal = OwnedTerminalProcess.Driver;
    /// <summary>Every driver a project, an environment or the command line may name, whatever this computer runs.</summary>
    internal static readonly string[] All = [Headless, Sdl, SdlGpu, Console, Terminal];

    internal static string LocalOs => OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
    /// <summary>The text display of an operating system: its console window or a terminal window.</summary>
    internal static string TextWindow(string? os = null) => (os ?? LocalOs) == "windows" ? Console : Terminal;
    /// <summary>Drivers with a window a person can use, the default first.</summary>
    internal static string[] Visible(string? os = null) => [TextWindow(os), Sdl, SdlGpu];
    /// <summary>Drivers a run can request on an operating system: headless and every visible one.</summary>
    internal static string[] For(string? os = null) => [Headless, Sdl, SdlGpu, TextWindow(os)];

    /// <summary>Why a driver cannot be used on an operating system (default: this one); null when it exists there.</summary>
    internal static string? Unsupported(string driver, string? os = null) => For(os).Contains(driver) ? null : driver switch
    {
        Console => "Win32ConsoleDriver requires Windows; a terminal window (AnsiTerminalDriver) is the text display on Linux and macOS.",
        Terminal => "AnsiTerminalDriver requires Linux or macOS; the console window (Win32ConsoleDriver) is the text display on Windows.",
        _ => $"Unknown display driver '{driver}'."
    };
}
