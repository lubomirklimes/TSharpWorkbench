using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TSharpWorkbench.Proxy.Tests;

/// <summary>Debugs one process of the test and, when that process is terminated, withholds the acknowledgement of its first ending
/// thread: Windows has then set the exit code, but the process has not ended, until <see cref="Release"/>. Windows only.</summary>
internal sealed class HeldProcessExit : IDisposable
{
    private const uint Continue = 0x00010002, NotHandled = 0x80010001;
    private const int ExceptionEvent = 1, CreateProcessEvent = 3, ExitThreadEvent = 4, ExitProcessEvent = 5, LoadDllEvent = 6, Breakpoint = unchecked((int)0x80000003), StillActive = 259;
    private readonly TaskCompletionSource attached = new(TaskCreationOptions.RunContinuationsAsynchronously), exiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEventSlim release = new();
    private readonly Thread thread;

    /// <summary>Completes when the process has its exit code and is held.</summary>
    internal Task Exiting => exiting.Task;

    internal HeldProcessExit(Process process)
    {
        // Debug events belong to the thread that attached.
        thread = new Thread(() => Run(process)) { IsBackground = true };
        thread.Start(); attached.Task.GetAwaiter().GetResult();
    }

    internal void Release() => release.Set();
    public void Dispose() { Release(); if (thread.Join(10000)) release.Dispose(); }

    private void Run(Process target)
    {
        int process = target.Id;
        if (!DebugActiveProcess(process)) { attached.SetException(new Win32Exception(Marshal.GetLastWin32Error())); return; }
        DebugSetProcessKillOnExit(false); attached.SetResult();
        var data = new byte[256];
        while (true)
        {
            if (!WaitForDebugEvent(data, 100))
            {
                if (!release.IsSet) continue;
                DebugActiveProcessStop(process); return; // released before the process terminated
            }
            int kind = BitConverter.ToInt32(data, 0), thread = BitConverter.ToInt32(data, 8);
            // Both events start with a file handle that the debugger has to close.
            if (kind is CreateProcessEvent or LoadDllEvent && BitConverter.ToInt64(data, 16) is var file and not 0) CloseHandle((IntPtr)file);
            if (kind == ExitThreadEvent && GetExitCodeProcess(target.Handle, out int code) && code != StillActive) { exiting.TrySetResult(); release.Wait(); }
            ContinueDebugEvent(process, thread, kind == ExceptionEvent && BitConverter.ToInt32(data, 16) != Breakpoint ? NotHandled : Continue);
            if (kind == ExitProcessEvent) return;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool DebugActiveProcess(int process);
    [DllImport("kernel32.dll")] private static extern bool DebugActiveProcessStop(int process);
    [DllImport("kernel32.dll")] private static extern bool DebugSetProcessKillOnExit(bool kill);
    [DllImport("kernel32.dll")] private static extern bool WaitForDebugEvent([Out] byte[] data, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool ContinueDebugEvent(int process, int thread, uint status);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
