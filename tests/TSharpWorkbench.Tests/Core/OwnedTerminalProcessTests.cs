using System.Diagnostics;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>
/// The terminal window of a target on Linux and macOS. The choice of the terminal application is checked everywhere; the window itself
/// is played by util-linux "script", which gives a real terminal but no desktop window.
/// </summary>
[Collection("NonParallel")]
public sealed class OwnedTerminalProcessTests
{
    private sealed class PseudoTerminalFactAttribute : FactAttribute
    {
        public PseudoTerminalFactAttribute() { if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/script")) Skip = "Needs Linux with the script tool of util-linux."; }
    }
    private static string Program(string directory, string name)
    {
        Directory.CreateDirectory(directory); string file = Path.Combine(directory, name); File.WriteAllText(file, "#!/bin/sh\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return file;
    }

    [Fact]
    public void TheTerminalOfTheUserComesFirstAndAMissingOneIsNotReplaced()
    {
        string root = Temp();
        try
        {
            string first = Path.Combine(root, "first bin"), second = Path.Combine(root, "second");
            string xterm = Program(first, "xterm"), gnome = Program(second, "gnome-terminal"), own = Program(second, "my term");
            var variables = new Dictionary<string, string> { ["DISPLAY"] = ":0", ["PATH"] = "relative" + Path.PathSeparator + first + Path.PathSeparator + second };
            OwnedTerminalProcess.Terminal Find() => OwnedTerminalProcess.Find(false, n => variables.GetValueOrDefault(n));
            string? Problem() => OwnedTerminalProcess.Unavailable(OwnedTerminalProcess.Driver, false, n => variables.GetValueOrDefault(n));

            Assert.Equal(gnome, Find().File); Assert.Equal(["--"], Find().Arguments);
            variables["TERMINAL"] = "xterm"; Assert.Equal(xterm, Find().File); Assert.Equal(["-e"], Find().Arguments);
            variables["TERMINAL"] = "my term"; Assert.Equal(own, Find().File); Assert.Equal(["-e"], Find().Arguments);
            Assert.Null(Problem());
            // Named, but not there: told, and no other one is taken.
            variables["TERMINAL"] = "nowhere"; Assert.Contains("TERMINAL variable, nowhere, was not found", Problem());
            variables.Remove("TERMINAL"); variables["PATH"] = root; Assert.Contains("No terminal application was found", Problem());
            // No desktop at all: neither a terminal window nor an SDL window.
            variables.Remove("DISPLAY"); Assert.Contains("DISPLAY and WAYLAND_DISPLAY are not set", Problem());
            Assert.Contains("needs a desktop", OwnedTerminalProcess.Unavailable("SDLDriver", false, n => null));
            variables["WAYLAND_DISPLAY"] = "wayland-0"; Assert.Null(OwnedTerminalProcess.Unavailable("SDLGpuDriver", false, n => variables.GetValueOrDefault(n)));
            // macOS opens the script with the application set for it.
            Assert.Null(OwnedTerminalProcess.Unavailable("SDLDriver", true, n => null));
            var mac = OwnedTerminalProcess.Find(true, n => null); Assert.Equal("/usr/bin/open", mac.File); Assert.Empty(mac.Arguments);
        }
        finally { Delete(root); }
    }

    [Theory]
    [InlineData(null, false, OwnedTerminalProcess.Driver)] [InlineData("NullDriver", false, OwnedTerminalProcess.Driver)]
    [InlineData("SDLDriver", false, "SDLDriver")] [InlineData("SDLGpuDriver", false, "SDLGpuDriver")] [InlineData("Win32ConsoleDriver", false, "Win32ConsoleDriver")]
    [InlineData("NullDriver", true, "Win32ConsoleDriver")] [InlineData("SDLGpuDriver", true, "SDLGpuDriver")]
    public void TheDriverOfTheProjectIsKeptAndNoTargetIsUnseen(string? project, bool windows, string expected) =>
        Assert.Equal(expected, SemanticInspectorSession.Driver(new(null, true, null, false, null, [], new Dictionary<string, string>(), null, project!, [], null, 0, 0, 0, null), windows));

    // A terminal application that shows the script on a terminal; "&" as those that hand their window to a server and end at once.
    private static OwnedTerminalProcess.Terminal Terminal(string root, string body)
    {
        string file = Program(root, "terminal"); File.WriteAllText(file, "#!/bin/sh\n" + body + "\n"); return new(file, ["-e"]);
    }
    // It gets no input, ends by itself after 40 seconds at most, and what is kept of its output is limited. The limit is on the
    // output alone: a file size limit of the shell would also stop the .NET runtime in the window, which maps its code from a large file.
    private const string Window = """command="'$2'"; sleep 40 | timeout 40 script -qec "$command" /dev/null 2>&1 | head -c 1048576 > "$(dirname "$0")/shown" &""";
    private static ProcessStartInfo Target(string root, string shell, params string[] arguments)
    {
        var start = new ProcessStartInfo("/bin/sh") { WorkingDirectory = root };
        foreach (string argument in (string[])["-c", shell, "target", .. arguments]) start.ArgumentList.Add(argument);
        start.Environment["OWN_VALUE"] = "$(touch injected) ž"; start.Environment.Remove("LANG");
        return start;
    }
    private static async Task<T> With<T>(Func<string, string, Task<T>> body)
    {
        string root = Temp() + " ž $(touch injected)", state = Path.Combine(root, "state");
        Directory.CreateDirectory(state);
        try { return await body(root, state); }
        finally { OwnedTerminalProcess.Limit = TimeSpan.FromSeconds(20); Delete(root); }
    }

    [PseudoTerminalFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public Task ArgumentsAndVariablesArriveAsTheyAreAndNothingIsLeft() => With(async (root, state) =>
    {
        string[] arguments = ["two words", "$(touch injected)", "'\"`;&|", "", "ž"];
        using var owner = OwnedTerminalProcess.Start(Target(root, "test -t 0 && test -t 1 && { printf '%s\\n' \"$@\"; printenv OWN_VALUE; printf '%s' \"${LANG-none}\"; } > told.new; mv told.new told; read line; exit 7", arguments), state, 80, 25, Terminal(root, Window));
        string directory = Path.Combine(state, "terminal");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(directory));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(directory, "host")));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var process = await owner.TargetAsync(limit.Token);
        // The launch, which holds the environment, is gone as soon as it has been read; nothing of it is on a command line.
        Assert.False(File.Exists(Path.Combine(directory, "launch.json"))); Assert.False(File.Exists(Path.Combine(directory, "taken.json")));
        while (!File.Exists(Path.Combine(root, "told"))) await Task.Delay(20, limit.Token);
        process.Kill(); await process.WaitForExitAsync(limit.Token);
        Assert.NotNull(await owner.ExitCodeAsync());
        string told = File.ReadAllText(Path.Combine(root, "told"));
        Assert.Equal([.. arguments, "$(touch injected) ž", "none"], told.Split('\n'));
        Assert.False(File.Exists(Path.Combine(root, "injected"))); Assert.False(File.Exists("injected"));
        // The program in the window has ended with the target.
        while (Directory.GetDirectories("/proc").Any(p => { try { return File.ReadAllText(p + "/cmdline").Contains(directory); } catch (Exception) { return false; } })) await Task.Delay(20, limit.Token);
        return true;
    });

    [PseudoTerminalFact]
    public Task TheExitCodeOfTheTargetIsTold() => With(async (root, state) =>
    {
        using var owner = OwnedTerminalProcess.Start(Target(root, "sleep 1; exit 7"), state, 80, 25, Terminal(root, Window));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await (await owner.TargetAsync(limit.Token)).WaitForExitAsync(limit.Token);
        Assert.Equal(7, await owner.ExitCodeAsync());
        return true;
    });

    [PseudoTerminalFact]
    public Task ATerminalThatFailsOrRunsNothingIsTold() => With(async (root, state) =>
    {
        using (var owner = OwnedTerminalProcess.Start(Target(root, "true"), state, 80, 25, Terminal(root, "exit 3")))
            Assert.Contains("could not open a window (exit code 3)", (await Assert.ThrowsAsync<TerminalWindowException>(() => owner.TargetAsync(default))).Message);
        Directory.Delete(Path.Combine(state, "terminal"), true);
        OwnedTerminalProcess.Limit = TimeSpan.FromSeconds(1);
        using (var owner = OwnedTerminalProcess.Start(Target(root, "true"), state, 80, 25, Terminal(root, "exit 0")))
            Assert.Contains("did not run the target within 1 seconds", (await Assert.ThrowsAsync<TerminalWindowException>(() => owner.TargetAsync(default))).Message);
        Directory.Delete(Path.Combine(state, "terminal"), true);
        // A window without a terminal: the target is not started in it.
        using (var owner = OwnedTerminalProcess.Start(Target(root, "touch started"), state, 80, 25, Terminal(root, "\"$2\" < /dev/null > /dev/null 2>&1; exit 0")))
            Assert.Contains("gave the target no terminal", (await Assert.ThrowsAnyAsync<IOException>(() => owner.TargetAsync(default))).Message);
        Assert.False(File.Exists(Path.Combine(root, "started")));
        return true;
    });

    [PseudoTerminalFact]
    public Task AWindowThatOpensTooLateStartsNothing() => With(async (root, state) =>
    {
        using var owner = OwnedTerminalProcess.Start(Target(root, "touch started"), state, 80, 25, Terminal(root, "sleep 1; " + Window));
        using (var cancel = new CancellationTokenSource(100)) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => owner.TargetAsync(cancel.Token));
        await owner.RevokeAsync(); Assert.Null(owner.Process);
        await Task.Delay(3000); // the window is there by now
        Assert.True(File.Exists(Path.Combine(root, "shown"))); Assert.False(File.Exists(Path.Combine(root, "started")));
        return true;
    });
}
