using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Tests.Infrastructure;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

// The waiting helper of the interface tests: it ends on the condition, never later than its deadline, and says what was missing.
[Collection("NonParallel")]
public sealed class UiWaitTests
{
    private static Task Now(Action action) { action(); return Task.CompletedTask; }

    [Fact]
    public async Task ReturnsTheFirstValueThatAppears()
    {
        int polls = 0;
        Assert.Equal("3", await UiWait.For(Now, () => ++polls == 3 ? polls.ToString() : null));
        Assert.Equal(3, polls);
    }

    [Fact]
    public async Task AnUnmetConditionAndAStuckLoopEndAtTheDeadlineWithADescription()
    {
        bool ready = false;
        var unmet = await Assert.ThrowsAsync<TimeoutException>(() => UiWait.Until(Now, () => ready, 1));
        Assert.Contains("() => ready at UiWaitTests.cs:", unmet.Message); Assert.Contains("the last one answered", unmet.Message);
        var stuck = await Assert.ThrowsAsync<TimeoutException>(() => UiWait.Until(_ => new TaskCompletionSource().Task, () => true, 1));
        Assert.Contains("the event loop has not taken the request", stuck.Message);
    }

    [Fact]
    public async Task AFailingProbeIsReportedAtOnce() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => UiWait.For<string>(Now, () => throw new InvalidOperationException()));

    [Fact]
    public async Task SettleWaitsForQueuedInput()
    {
        using var driver = new DriverScope(80, 25);
        TEventQueue.Resume();
        TEventQueue.Enqueue(new TEvent { What = Events.evCommand });
        int turns = 0;
        // Three turns pass before the application reads the event.
        await UiWait.Settle(action =>
        {
            if (++turns == 3) { var ev = new TEvent(); TEventQueue.GetNextEvent(ref ev); Assert.Equal(Events.evCommand, ev.What); }
            return Now(action);
        });
        Assert.True(turns >= 4);
    }
}
