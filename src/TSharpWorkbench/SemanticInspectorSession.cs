using TSharpWorkbench.Testing;

/// <summary>What the Semantic Inspector asks; a test can answer in place of a target.</summary>
internal interface IInspectorSession : IAsyncDisposable
{
    /// <summary>Starts the target and waits until it answers. Throws with the reason when it cannot be inspected.</summary>
    Task StartAsync();
    Task<SemanticTree> AskAsync(SemanticQuery query);
    /// <summary>Completes when the target ends by itself.</summary>
    Task Ended { get; }
}

/// <summary>
/// The target the Semantic Inspector looks at: a process of its own, started by the user's Start and ended with the Inspector.
/// It never joins a running test or a recording. The person uses its window; the Inspector only asks questions, one at a time.
/// </summary>
internal sealed class SemanticInspectorSession : IInspectorSession
{
    private const int LifetimeSeconds = 3600;
    internal static TimeSpan ConnectLimit { get; set; } = TimeSpan.FromSeconds(30);
    private readonly CancellationTokenSource cancel = new();
    private readonly SemaphoreSlim pipe = new(1, 1);
    private readonly TargetSession session;
    private int disposed;

    /// <param name="driver">Test seam: a target without a window.</param>
    internal SemanticInspectorSession(ScenarioEditorContext context, string? driver = null) =>
        session = new(context.TargetPath!, null, WorkbenchRecorder.Grid(context), cancel.Token, null, LifetimeSeconds, driver ?? Driver(context), true,
            context.TargetArguments, context.TargetEnvironment, record: true);

    /// <summary>The display driver of a window the person can use: the project's own when it is a window, else a console on Windows and a
    /// terminal window elsewhere. A project without one runs its scenarios unseen, which is of no use here.</summary>
    internal static string Driver(ScenarioEditorContext context) => Driver(context, OperatingSystem.IsWindows());
    internal static string Driver(ScenarioEditorContext context, bool windows) => windows ? WorkbenchRecorder.Backends[WorkbenchRecorder.DefaultBackend(context)]
        : context.ProxyBackend is "SDLDriver" or "SDLGpuDriver" or "Win32ConsoleDriver" ? context.ProxyBackend : OwnedTerminalProcess.Driver;
    internal static string WindowName(string driver) => driver == OwnedTerminalProcess.Driver ? "Terminal window" : WorkbenchRecorder.BackendLabels[Array.IndexOf(WorkbenchRecorder.Backends, driver)];

    /// <summary>Why nothing can be inspected for this editor; null when a target can be started.</summary>
    internal static string? Unavailable(ScenarioEditorContext context) =>
        WorkbenchStepKindDialog.SemanticProblem(context.Proxy) is { } mode ? mode
        : context.ReadOnly ? "This document is read-only; no step can be added to it."
        : context.TargetPath is not { Length: > 0 } target ? "The project has no target executable; set it in Settings > Project... (F4) first."
        : !File.Exists(target) ? Path.GetFileName(target) + " does not exist; build it, or change it in Settings > Project... (F4)."
        : WorkbenchCapabilities.ProxyUnavailable(Driver(context)) is { } driver ? driver + " Choose another target display driver in Run Configuration (F5)."
        : OperatingSystem.IsWindows() || SemanticInspectorDialog.SessionFactory is not null ? null : OwnedTerminalProcess.Unavailable(Driver(context));

    internal int? ProcessId => session.ProcessId;
    internal TargetSession Target => session;
    internal bool Cleanup => session.Cleanup;
    public Task Ended => session.Exited;

    public async Task StartAsync()
    {
        Reply hello;
        try { hello = await session.ConnectAsync().WaitAsync(ConnectLimit, cancel.Token); }
        catch (TerminalWindowException) { throw; } // no copy of the target helps there
        catch (IOException ex) { throw new IOException(ex.Message.TrimEnd('.') + ". " + Prepare); }
        catch (TimeoutException) { throw new IOException("The target did not answer. " + Prepare); }
        if (hello.Capabilities is not { Mode: "proxy-logical" } offered) throw new IOException("The target is not prepared for Black-Box Mode. " + Prepare);
        if (!offered.Semantic.Contains(SemanticSteps.Feature))
            throw new IOException($"The target has no semantic automation (TSharpVision {hello.Target?.FrameworkVersion?.Split('+')[0] ?? "?"}); it needs TSharpVision 2.0 or later.");
        if (!offered.Semantic.Contains(SemanticTree.Feature))
            throw new IOException("The target was prepared by an older Workbench. " + Prepare);
        await session.SendAsync(Protocol.Operations.Start, Protocol.States.Started);
    }
    private const string Prepare = "Use Settings > Prepare Target Copy... or Fix Original Target...";

    public async Task<SemanticTree> AskAsync(SemanticQuery query)
    {
        await pipe.WaitAsync(cancel.Token);
        try { return SemanticTree.Checked(query, (await session.SendAsync(Protocol.Operations.SemanticTree, Protocol.States.Inspected, query: query)).Tree); }
        finally { pipe.Release(); }
    }

    /// <summary>Ends the target: by the end of the connection first, and by force after a grace period.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        cancel.Cancel();
        await session.DisposeAsync();
    }

    // ── targets that are being closed ──

    private static readonly List<Task> closing = [];

    /// <summary>Ends a session without making the user wait for it.</summary>
    internal static void Close(IInspectorSession session)
    {
        var task = Task.Run(async () => { try { await session.DisposeAsync(); } catch (Exception) { } });
        lock (closing) { closing.RemoveAll(t => t.IsCompleted); closing.Add(task); }
    }

    /// <summary>For the end of the Workbench: no target outlives it.</summary>
    internal static void WaitForClosed()
    {
        Task[] left; lock (closing) left = [.. closing];
        Task.WaitAll(left, TimeSpan.FromSeconds(20));
    }
}
