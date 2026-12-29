using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace TSharpWorkbench.Testing;

/// <summary>No terminal window for the target: a matter of the desktop, not of the target.</summary>
internal sealed class TerminalWindowException(string message) : IOException(message);

/// <summary>
/// Linux and macOS: a target in a terminal window of its own, opened by a terminal application the system has.
/// </summary>
/// <remarks>
/// Such an application takes no environment and often hands the window to a server and ends at once, so the target is not a child of
/// this process. The window therefore runs this Workbench again (<see cref="Verb"/>): it takes the launch from a private file, starts
/// the target on the terminal, tells its process and, at the end, its exit code, and ends, which closes the window. No path, argument
/// or value of the target passes through a shell or stands on a command line. Only the target is ever ended by force, never a terminal.
/// </remarks>
internal sealed class OwnedTerminalProcess : IDisposable
{
    internal const string Driver = "AnsiTerminalDriver", Verb = "terminal-host", DriverFile = "TSharpVision.Drivers.Terminal.dll";
    private const string LaunchFile = "launch.json", TakenFile = "taken.json", ProcessFile = "process", ExitFile = "exit", FailureFile = "failure", Script = "target.command";
    // What tells a program about the terminal it is in comes from the new window; all else is the target's own.
    private static readonly string[] OfTerminal = ["TERM", "COLORTERM", "TERM_PROGRAM", "TERM_PROGRAM_VERSION", "TERMINFO", "TERMINFO_DIRS", "VTE_VERSION", "KONSOLE_VERSION", "WINDOWID", "TMUX", "TMUX_PANE", "STY"];
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    private sealed record Launch(string File, string[] Arguments, string Directory, Dictionary<string, string?> Environment, int Width, int Height);
    /// <summary>How a terminal application is asked to run one command.</summary>
    internal sealed record Terminal(string File, string[] Arguments) { internal string Name => Path.GetFileName(File); }

    private readonly string directory;
    private readonly Terminal terminal;
    private readonly Process opener;
    internal Process? Process { get; private set; }

    private OwnedTerminalProcess(string directory, Terminal terminal, Process opener) { this.directory = directory; this.terminal = terminal; this.opener = opener; }

    /// <summary>How long a terminal application may take to run the target.</summary>
    internal static TimeSpan Limit { get; set; } = TimeSpan.FromSeconds(20);
    /// <summary>The program that runs in the window: this Workbench.</summary>
    internal static string Host { get; set; } = Path.Combine(AppContext.BaseDirectory, "TSharpWorkbench");

    /// <summary>Why a target with this display driver can have no window here; null when it can be tried.</summary>
    internal static string? Unavailable(string driver) => Unavailable(driver, OperatingSystem.IsMacOS(), Environment.GetEnvironmentVariable);
    internal static string? Unavailable(string driver, bool mac, Func<string, string?> variable)
    {
        if (!mac && variable("DISPLAY") is not { Length: > 0 } && variable("WAYLAND_DISPLAY") is not { Length: > 0 })
            return "The target needs a desktop for its window, and there is none here (DISPLAY and WAYLAND_DISPLAY are not set). Start Workbench in a desktop session.";
        if (driver != Driver) return null;
        try { Find(mac, variable); return null; } catch (TerminalWindowException ex) { return ex.Message; }
    }

    // The user's own choice first, then what the system calls its terminal, then the known ones.
    private static readonly (string Name, string[] Arguments)[] Known =
    [
        ("xdg-terminal-exec", []), ("x-terminal-emulator", ["-e"]), ("gnome-terminal", ["--"]), ("ptyxis", ["--"]), ("konsole", ["-e"]), ("xfce4-terminal", ["-x"]),
        ("mate-terminal", ["-x"]), ("kitty", []), ("foot", []), ("alacritty", ["-e"]), ("xterm", ["-e"]),
    ];
    internal static Terminal Find(bool mac, Func<string, string?> variable)
    {
        // The application the user has set for .command files, normally Terminal.
        if (mac) return new("/usr/bin/open", []);
        if (variable("TERMINAL") is { Length: > 0 } chosen)
        {
            string name = Path.GetFileName(chosen);
            return new(Locate(chosen, variable) ?? throw new TerminalWindowException($"The terminal application of the TERMINAL variable, {chosen}, was not found."),
                Known.FirstOrDefault(k => k.Name == name).Arguments ?? ["-e"]);
        }
        foreach (var (name, arguments) in Known) if (Locate(name, variable) is { } file) return new(file, arguments);
        throw new TerminalWindowException("No terminal application was found for the target's window. Install one, or name it in the TERMINAL variable.");
    }
    private static string? Locate(string name, Func<string, string?> variable)
    {
        if (name.Contains('/')) return Path.IsPathRooted(name) && Executable(name) ? name : null;
        return (variable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Where(Path.IsPathRooted).Select(d => Path.Combine(d, name)).FirstOrDefault(Executable);
    }
    private static bool Executable(string file) => File.Exists(file)
        && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);

    // Always the same text: what differs is read from the files beside it.
    private const string ScriptText = """
        #!/bin/sh
        d=$(dirname "$0")
        if [ -f "$d/dotnet-root" ]; then DOTNET_ROOT=$(cat "$d/dotnet-root"); export DOTNET_ROOT; fi
        exec "$(cat "$d/host")" terminal-host "$d"

        """;

    /// <summary>Opens the window. <paramref name="start"/> tells the target; <paramref name="state"/> is the private folder of the session.</summary>
    internal static OwnedTerminalProcess Start(ProcessStartInfo start, string state, int width, int height, Terminal? terminal = null)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("A terminal window is opened on Linux and macOS only.");
        if (Unavailable(Driver) is { } problem && terminal is null) throw new TerminalWindowException(problem);
        terminal ??= Find(OperatingSystem.IsMacOS(), Environment.GetEnvironmentVariable);
        if (!File.Exists(Host)) throw new TerminalWindowException($"{Path.GetFileName(Host)} is missing beside this program; the target's window needs it.");
        string directory = Path.Combine(state, "terminal"), script = Path.Combine(directory, Script);
        Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Private(LaunchFile, JsonSerializer.Serialize(new Launch(start.FileName, [.. start.ArgumentList], start.WorkingDirectory, new(start.Environment), width, height)));
        Private("host", Host);
        if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root) Private("dotnet-root", root);
        Private(Script, ScriptText.ReplaceLineEndings("\n"));
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        // All three redirected: nothing of it reaches the screen of the Workbench, and the runtime leaves that terminal's settings alone.
        var open = new ProcessStartInfo(terminal.File) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in terminal.Arguments.Append(script)) open.ArgumentList.Add(argument);
        try
        {
            var opener = Process.Start(open) ?? throw new TerminalWindowException($"The terminal application {terminal.Name} did not start.");
            opener.StandardInput.Close();
            // What it says is of no use, and kept nowhere.
            _ = opener.StandardOutput.BaseStream.CopyToAsync(Stream.Null); _ = opener.StandardError.BaseStream.CopyToAsync(Stream.Null);
            return new(directory, terminal, opener);
        }
        catch (Win32Exception ex) { throw new TerminalWindowException($"The terminal application {terminal.Name} did not start: {ex.Message}"); }

        void Private(string name, string text)
        {
            using var file = new FileStream(Path.Combine(directory, name), new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
            file.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }
    }

    /// <summary>Waits until the target runs in the window.</summary>
    internal async Task<Process> TargetAsync(CancellationToken token)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            if (Read(ProcessFile) is { } id) return Process = Find(int.Parse(id, CultureInfo.InvariantCulture)) ?? throw new IOException($"Target exited ({Read(ExitFile) ?? "?"}) before connecting; verify that it is prepared.");
            if (Read(FailureFile) is { } failure) throw new IOException(failure);
            // A terminal that hands the window over ends with 0 before the target runs.
            if (opener.HasExited && opener.ExitCode != 0 && Read(ProcessFile) is null) throw new TerminalWindowException($"The terminal application {terminal.Name} could not open a window (exit code {opener.ExitCode}).");
            if (waited.Elapsed > Limit) throw new TerminalWindowException($"The terminal application {terminal.Name} did not run the target within {Limit.TotalSeconds:0} seconds. Another one can be named in the TERMINAL variable.");
            await Task.Delay(Poll, token);
        }
    }
    private static Process? Find(int id) { try { return System.Diagnostics.Process.GetProcessById(id); } catch (ArgumentException) { return null; } }

    private string? Read(string name) { try { return File.ReadAllText(Path.Combine(directory, name)); } catch (IOException) { return null; } }

    /// <summary>The target's exit code, which only its parent in the window learns; null when that did not tell in time.</summary>
    internal async Task<int?> ExitCodeAsync()
    {
        for (int i = 0; i < 100; i++)
        {
            if (Read(ExitFile) is { } code) return int.Parse(code, CultureInfo.InvariantCulture);
            await Task.Delay(Poll);
        }
        return null;
    }

    /// <summary>For a target that has not been seen yet: it starts no more, or it is found.</summary>
    internal async Task RevokeAsync()
    {
        if (Process is not null) return;
        try { File.Move(Path.Combine(directory, LaunchFile), Path.Combine(directory, "revoked.json")); return; }
        catch (IOException) { } // the window has taken it already
        for (int i = 0; i < 100 && Process is null && Read(ExitFile) is null && Read(FailureFile) is null; i++)
        {
            if (Read(ProcessFile) is { } id) Process = Find(int.Parse(id, CultureInfo.InvariantCulture));
            if (Process is null) await Task.Delay(Poll);
        }
    }

    public void Dispose() { Process?.Dispose(); opener.Dispose(); }

    // ── in the window ──

    /// <summary>Runs the target of a launch folder on this terminal and ends with it.</summary>
    internal static int Run(string directory)
    {
        void Tell(string name, string text)
        {
            string file = Path.Combine(directory, name);
            try { File.WriteAllText(file + ".new", text); File.Move(file + ".new", file); } catch (IOException) { } // the session may be over
        }
        Launch launch;
        try
        {
            // Whoever moves the file has it: this window, or a session that no longer wants the target.
            string taken = Path.Combine(directory, TakenFile);
            File.Move(Path.Combine(directory, LaunchFile), taken);
            string text = File.ReadAllText(taken); File.Delete(taken);
            launch = JsonSerializer.Deserialize<Launch>(text) ?? throw new JsonException();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return 2; }
        if (Console.IsInputRedirected || Console.IsOutputRedirected) { Tell(FailureFile, "The terminal application gave the target no terminal."); return 3; }
        // The window going away is for the target to notice; this program stays until that has ended.
        using var hangup = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGHUP, s => s.Cancel = true);
        using var terminate = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, s => s.Cancel = true);
        using var interrupt = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGINT, s => s.Cancel = true);
        // A request that many terminals follow. The size the window has in the end is the size of the target.
        try
        {
            Console.Out.Write($"\u001b[8;{launch.Height};{launch.Width}t"); Console.Out.Flush();
            for (int i = 0; i < 10 && (Console.WindowWidth != launch.Width || Console.WindowHeight != launch.Height); i++) Thread.Sleep(Poll);
        }
        catch (IOException) { }
        var start = new ProcessStartInfo(launch.File) { UseShellExecute = false, WorkingDirectory = launch.Directory };
        foreach (string argument in launch.Arguments) start.ArgumentList.Add(argument);
        foreach (string name in start.Environment.Keys.Except(OfTerminal).ToArray()) start.Environment.Remove(name);
        foreach (var (name, value) in launch.Environment) if (!OfTerminal.Contains(name)) start.Environment[name] = value;
        try
        {
            using var target = Process.Start(start) ?? throw new IOException("no process");
            Tell(ProcessFile, target.Id.ToString(CultureInfo.InvariantCulture));
            target.WaitForExit();
            Tell(ExitFile, target.ExitCode.ToString(CultureInfo.InvariantCulture));
            return target.ExitCode;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException) { Tell(FailureFile, "Target launch failed: " + ex.Message); return 4; }
    }
}
