using System.Text.Json;
using TSharpWorkbench.Diagnostics.NativePixels;

namespace TSharpWorkbench.Diagnostics.NativePixels.Tests;

/// <summary>No capture may wait on the thread that owns the window: that thread completes it.</summary>
[Collection(RealRendererCollection.Name)] // one window at a time
public sealed class CaptureWaitTests
{
    [Fact]
    public void Waiting_without_a_loop_pumps_until_the_capture_is_completed()
    {
        var pending = new TaskCompletionSource();
        int pumps = 0;
        int thread = Environment.CurrentManagedThreadId;
        RendererPathsWait(pending.Task, () => { Assert.Equal(thread, Environment.CurrentManagedThreadId); if (++pumps == 5) pending.SetResult(); }, 5000, () => Assert.Fail("abandoned"));
        Assert.Equal(5, pumps);
    }

    [Fact]
    public void A_capture_that_never_completes_is_abandoned_once_and_named()
    {
        int abandoned = 0;
        Assert.Throws<TimeoutException>(() => RendererPathsWait(new TaskCompletionSource().Task, () => { }, 50, () => abandoned++));
        Assert.Equal(1, abandoned);
    }

    [Fact]
    public void A_failed_or_canceled_capture_ends_the_wait_without_a_timeout()
    {
        RendererPathsWait(Task.FromException(new InvalidOperationException()), () => { }, 5000, () => Assert.Fail("abandoned"));
        RendererPathsWait(Task.FromCanceled(new CancellationToken(true)), () => { }, 5000, () => Assert.Fail("abandoned"));
    }

    [SkippableTheory]
    [InlineData("SDLGpuDriver")]
    [InlineData("SDLGpuDriver-D3D12Fallback")]
    [InlineData("SDLGpuDriver-Vulkan")]
    public void Application_captures_complete_while_its_event_loop_runs(string mode)
    {
        Skip.IfNot(OperatingSystem.IsWindows() && File.Exists(FontSpec.Default.Path), "the pinned font (Consolas) is Windows-only");
        string dir = Path.Combine(RealRendererFixture.OutputRoot, "capture-loop-" + mode);
        string file = Path.Combine(dir, CaptureLoopChild.ReportName);
        if (File.Exists(file)) File.Delete(file);
        var (code, stdout, stderr) = Parent.Exec(Path.Combine(AppContext.BaseDirectory, "TSharpWorkbench.Diagnostics.NativePixels.exe"), ["capture-loop", mode, dir], TimeSpan.FromSeconds(60));
        Assert.True(File.Exists(file), $"exit {code}\n{stdout}\n{stderr}");
        var r = JsonSerializer.Deserialize<CaptureLoopReport>(File.ReadAllText(file), ChildRunner.Json)!;
        Skip.If(r.Error?.Contains("GPU hardware identity not proven") == true, "no hardware GPU adapter");
        Assert.True(r.Error is null, r.Error);
        Assert.Equal(0, code);
        Assert.Equal(7, r.CaptureMs.Count); // five, one in a modal dialog, one after the canceled one
        Assert.True(r.CapturedDuringModal);
        Assert.Equal(nameof(OperationCanceledException), r.CanceledWith);
        Assert.True(r.CapturedAfterCancel);
        Assert.Contains(r.PendingAtExit, new[] { "completed", nameof(InvalidOperationException) }); // refused when the renderer closed, never left to its timeout
        Assert.All(r.LoopPasses, passes => Assert.True(passes > 0));
        Assert.True(r.LongestPauseMs < 2500, // an idle loop may sleep for a second; a blocked one reaches the capture deadline of 6 s
            $"the event loop stood still for {r.LongestPauseMs} ms");
    }

    private static void RendererPathsWait(Task pending, Action pump, int limitMs, Action abandon) =>
        SdlGpuPath.PumpUntilCompleted(pending, pump, TimeSpan.FromMilliseconds(limitMs), abandon);
}
