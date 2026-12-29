using System.Diagnostics;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

/// <summary>The process-exit notification and the final reply are independent signals and may be observed in either order.
/// The real sample target is used; the seam only delays the controller's read until the exit has been observed.</summary>
[Collection("NonParallel")]
public sealed class TargetExitRaceTests
{
    private const string DialogId = "sample/dialog/basic", BlockedId = "selftest/failure/blocked-ui";
    private static string Target => TestWorkbenchHostTests.SampleTarget;

    private static async Task UntilExited(TargetSession session)
    {
        var clock = Stopwatch.StartNew();
        // HasExited turns true before or with the Exited callback; the connect/retry token is what that callback cancels.
        while (true)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), "The target did not exit.");
            try { await session.DelayAsync(10); } catch (OperationCanceledException) { break; }
        }
        Assert.True(session.HasExited);
    }

    private static TargetSession Session(string? scenario, Func<TargetSession, string, Task> beforeReply, CancellationToken token = default, double drainSeconds = 2)
    {
        TargetSession? session = null;
        session = new TargetSession(Target, scenario, "80x25", token) { ExitDrain = TimeSpan.FromSeconds(drainSeconds), BeforeReply = operation => beforeReply(session!, operation) };
        return session;
    }

    [Fact]
    public async Task ShutdownReplyIsReadAfterTheTargetExitWasObserved()
    {
        await using var session = Session(null, (s, operation) => operation == Protocol.Operations.Shutdown ? UntilExited(s) : Task.CompletedTask);
        await session.ConnectAsync();
        var reply = await session.SendAsync(Protocol.Operations.Shutdown, Protocol.States.ShutdownAccepted);
        Assert.Equal(Protocol.States.ShutdownAccepted, reply.State);
        await session.WaitForExitAsync(); // exit code 0
    }

    [Fact]
    public async Task ScenarioShutdownReplyIsReadAfterTheTargetExitWasObserved()
    {
        await using var session = Session(DialogId, (s, operation) => operation == Protocol.Operations.Shutdown ? UntilExited(s) : Task.CompletedTask);
        await session.ConnectAsync();
        await session.SendAsync(Protocol.Operations.Shutdown, Protocol.States.ShutdownAccepted);
        await session.WaitForExitAsync();
    }

    [Fact]
    public async Task ExitWithoutAReplyIsAFailureThatNamesTheOperationAndExitCode()
    {
        // The UI thread is blocked, so this input is never answered; the process is then killed.
        await using var session = Session(BlockedId, async (s, operation) =>
        {
            if (operation != Protocol.Operations.Input) return;
            using (var process = Process.GetProcessById(s.ProcessId!.Value)) process.Kill();
            await UntilExited(s);
        });
        await session.ConnectAsync();
        await session.SendAsync(Protocol.Operations.Start, Protocol.States.Started);
        var clock = Stopwatch.StartNew();
        var failure = await Assert.ThrowsAnyAsync<IOException>(() => session.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new InputStep(Protocol.InputKinds.Action, "block-ui")));
        Assert.Contains("during " + Protocol.Operations.Input + " without a reply", failure.Message);
        Assert.Contains("exit", failure.Message);
        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(8));
        await Assert.ThrowsAsync<IOException>(session.WaitForExitAsync); // a non-zero exit is never accepted
    }

    /// <summary>The CI condition: the read is already waiting when the exit notification arrives; the reply follows later
    /// (the blocked UI thread answers after 3 s).</summary>
    [Fact]
    public async Task ReplyThatArrivesAfterTheExitNotificationIsStillRead()
    {
        await using var session = Session(BlockedId, SignalExitDuringInput, drainSeconds: 9);
        await session.ConnectAsync();
        await session.SendAsync(Protocol.Operations.Start, Protocol.States.Started);
        var reply = await session.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new InputStep(Protocol.InputKinds.Action, "block-ui"));
        Assert.Equal("block-ui", reply.Interaction?.Name);
    }

    [Fact]
    public async Task MissingReplyAfterTheExitNotificationFailsWithinTheDrainBound()
    {
        await using var session = Session(BlockedId, SignalExitDuringInput, drainSeconds: 0.3);
        await session.ConnectAsync();
        await session.SendAsync(Protocol.Operations.Start, Protocol.States.Started);
        var failure = await Assert.ThrowsAsync<IOException>(() => session.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new InputStep(Protocol.InputKinds.Action, "block-ui")));
        Assert.Equal("Target exited during " + Protocol.Operations.Input + " without a reply.", failure.Message);
    }

    private static Task SignalExitDuringInput(TargetSession session, string operation)
    {
        // Not awaited: the reply read starts first and is in flight when the notification arrives.
        if (operation == Protocol.Operations.Input) _ = Task.Delay(300).ContinueWith(_ => session.OnTargetExit(), TaskScheduler.Default);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CallerCancellationStaysACancellation()
    {
        using var cancel = new CancellationTokenSource();
        await using var session = Session(null, (_, operation) => { if (operation == Protocol.Operations.Shutdown) cancel.Cancel(); return Task.CompletedTask; }, cancel.Token);
        await session.ConnectAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SendAsync(Protocol.Operations.Shutdown, Protocol.States.ShutdownAccepted));
    }

    /// <summary>Ctrl+C in a terminal ends the target too, and its closed connection may be seen first.</summary>
    [Fact]
    public async Task CancellationThatFollowsTheTargetsEndStaysACancellation()
    {
        using var cancel = new CancellationTokenSource();
        await using var session = Session(BlockedId, async (s, operation) =>
        {
            if (operation != Protocol.Operations.Input) return;
            using (var process = Process.GetProcessById(s.ProcessId!.Value)) process.Kill();
            await UntilExited(s);
            cancel.Cancel();
        }, cancel.Token);
        await session.ConnectAsync();
        await session.SendAsync(Protocol.Operations.Start, Protocol.States.Started);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SendAsync(Protocol.Operations.Input, Protocol.States.Routed, input: new InputStep(Protocol.InputKinds.Action, "block-ui")));
    }

    [Fact]
    public async Task RepeatedDiscoveryNeverLosesTheCatalog()
    {
        var runner = new ScenarioRunner();
        for (int i = 0; i < 10; i++) Assert.Contains(await runner.DiscoverAsync(Target), s => s.Id == DialogId);
    }
}
