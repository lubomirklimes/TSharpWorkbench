using System.Diagnostics;
using System.Text.Json;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpWorkbench.Testing;

namespace TSharpWorkbench.Diagnostics.NativePixels;

/// <summary>What the child observed; see <see cref="CaptureLoopChild"/>.</summary>
public sealed class CaptureLoopReport
{
    public string Mode { get; set; } = "";
    public List<double> CaptureMs { get; set; } = [];
    /// <summary>Passes of the event loop between the request and the end of each capture.</summary>
    public List<int> LoopPasses { get; set; } = [];
    public double LongestPauseMs { get; set; }
    public bool CapturedDuringModal { get; set; }
    public string? CanceledWith { get; set; }
    public bool CapturedAfterCancel { get; set; }
    public string? PendingAtExit { get; set; }
    public int ExitCode { get; set; } = -1;
    public string? Error { get; set; }
}

/// <summary>
/// Captures an application's GPU frames through <see cref="INativeExecution.BeginCapture"/> while its real event loop runs.
/// The thread that owns the window must never wait for a capture: with TSharpVision 2.0 it is the one that completes it.
/// </summary>
/// <remarks>Usage: <c>capture-loop &lt;driver mode&gt; &lt;dir&gt;</c>; writes <c>capture-loop.json</c>.</remarks>
public static class CaptureLoopChild
{
    public const string ReportName = "capture-loop.json";
    private const ushort cmOpenModal = 0x7e11;

    public static int Run(string mode, string dir)
    {
        Directory.CreateDirectory(dir);
        var report = new CaptureLoopReport { Mode = mode };
        try
        {
            StreamableRegistration.RegisterAll();
            TSharpVisionRuntime.Configure("CaptureLoop");
            using var execution = new GpuApplicationExecution(80, 25, mode);
            TDisplay.driver = execution.Driver;
            var app = new App(report);
            var worker = Task.Run(() => Work(app, execution, report));
            report.ExitCode = AppLifecycleGuard.Run(app);
            if (!worker.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("a capture is still pending after the application ended");
        }
        catch (Exception ex) { report.Error = ex.ToString(); }
        File.WriteAllText(Path.Combine(dir, ReportName), JsonSerializer.Serialize(report, ChildRunner.Json));
        return report.Error is null && report.ExitCode == 0 ? 0 : 2;
    }

    private static async Task Work(App app, INativeExecution execution, CaptureLoopReport report)
    {
        try
        {
            async Task<NativeCheckpoint> Capture()
            {
                var clock = Stopwatch.StartNew();
                var (passes, pending) = await app.OnUi(() => (app.Passes, execution.BeginCapture(CancellationToken.None)));
                NativeCheckpoint frame = await pending;
                report.CaptureMs.Add(Math.Round(clock.Elapsed.TotalMilliseconds, 1));
                report.LoopPasses.Add(app.Passes - passes);
                return frame;
            }
            for (int i = 0; i < 5; i++) await Capture();

            await app.OnUi(() => { app.Post(cmOpenModal); return true; });
            while (!app.Modal) await Task.Delay(5);
            await Capture();
            report.CapturedDuringModal = app.Modal;
            await app.OnUi(() => { app.CloseModal(); return true; });

            using (var cancel = new CancellationTokenSource())
            {
                var canceled = await app.OnUi(() => { var t = execution.BeginCapture(cancel.Token); cancel.Cancel(); return t; });
                try { await canceled; report.CanceledWith = "completed"; }
                catch (Exception ex) { report.CanceledWith = ex is OperationCanceledException ? nameof(OperationCanceledException) : ex.GetType().Name; }
            }
            await Capture();
            report.CapturedAfterCancel = true;

            var last = await app.OnUi(() => { var t = execution.BeginCapture(CancellationToken.None); app.Post(Views.cmQuit); return t; });
            try { await last; report.PendingAtExit = "completed"; }
            catch (Exception ex) { report.PendingAtExit = ex.GetType().Name; }
        }
        catch (Exception ex)
        {
            report.Error = ex.ToString();
            app.Post(Views.cmQuit);
        }
    }

    private sealed class App(CaptureLoopReport report) : TApplication
    {
        private readonly Stopwatch pause = new();
        private volatile int passes;
        private volatile TDialog? modal;
        internal int Passes => passes;
        internal bool Modal => modal is not null;
        internal void CloseModal() => modal?.EndModal(Views.cmCancel);

        internal Task<T> OnUi<T>(Func<T> action)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(() => { try { done.SetResult(action()); } catch (Exception ex) { done.SetException(ex); } });
            return done.Task;
        }

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What != Events.evCommand || ev.message.command != cmOpenModal) { base.HandleEvent(ref ev); return; }
            ClearEvent(ref ev);
            var dialog = new TDialog(new TRect(10, 5, 50, 13), "Modal");
            modal = dialog;
            ExecuteDialog(dialog);
            modal = null;
        }

        public override void Idle()
        {
            base.Idle();
            if (pause.IsRunning) report.LongestPauseMs = Math.Max(report.LongestPauseMs, Math.Round(pause.Elapsed.TotalMilliseconds, 1));
            pause.Restart();
            passes++;
        }
    }
}
