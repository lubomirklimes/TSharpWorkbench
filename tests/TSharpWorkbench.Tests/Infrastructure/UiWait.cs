using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using TSharpVision;

namespace TSharpWorkbench.Tests;

// Waiting for the application under test from the worker task of an interface test. invoke runs an action in the event loop
// of the application (the Bridge of the test class). Every wait has its own deadline and says what it waited for.
internal static class UiWait
{
    // Settle proves that the application has taken all input; it cannot prove that nothing more will happen. This pause lets the
    // loop reach its idle handler and lets a wrong late reaction show up before a test says "nothing changed" or takes a picture.
    // A test that expects a change must wait for that change (For, Until). TSWB_UI_SETTLE_MS=1 finds the ones that do not.
    private static readonly int Grace = int.TryParse(Environment.GetEnvironmentVariable("TSWB_UI_SETTLE_MS"), out int ms) && ms >= 0 ? ms : 60;
    private const int DrainSeconds = 30;
    private static readonly Func<bool> pending = (typeof(TEventQueue).GetProperty("HasPendingWork", BindingFlags.Static | BindingFlags.NonPublic)?.GetMethod
        ?? throw new MissingMemberException("TEventQueue.HasPendingWork is gone: UiWait needs another way to see unread events.")).CreateDelegate<Func<bool>>();

    // Until every queued key, command and posted action has been handled, those they caused included.
    internal static async Task Settle(Func<Action, Task> invoke, int? pause = null, [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        await Drain(invoke, file, line);
        await Task.Delay(pause is { } longer && Grace == 60 ? longer : Grace);
        await Drain(invoke, file, line);
    }

    private static Task Drain(Func<Action, Task> invoke, string file, int line) =>
        For(invoke, () => pending() ? null : "", DrainSeconds, "the event queue to be empty", file, line, 0);

    internal static Task Until(Func<Action, Task> invoke, Func<bool> condition, int seconds = 30,
        [CallerArgumentExpression(nameof(condition))] string what = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) =>
        For(invoke, () => condition() ? "" : null, seconds, what, file, line);

    // Outside the application: the exit of a process, a file. The last check decides, so a slow machine only takes longer.
    internal static async Task Outside(Func<bool> condition, int seconds = 20, [CallerArgumentExpression(nameof(condition))] string what = "")
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed >= TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Waited {seconds} s for {what}.");
            await Task.Delay(50);
        }
    }

    internal static async Task<T> For<T>(Func<Action, Task> invoke, Func<T?> probe, int seconds = 30,
        [CallerArgumentExpression(nameof(probe))] string what = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0, int interval = 20) where T : class
    {
        var clock = Stopwatch.StartNew();
        var limit = TimeSpan.FromSeconds(seconds);
        for (int polls = 1; ; polls++)
        {
            T? value = null;
            Task turn = invoke(() => value = probe());
            var rest = limit - clock.Elapsed;
            if (await Task.WhenAny(turn, Task.Delay(rest > TimeSpan.Zero ? rest : TimeSpan.Zero)) != turn)
                throw Expired($"the event loop has not taken the request for {clock.Elapsed.TotalSeconds:0.#} s (check {polls})");
            await turn;
            if (value is not null) return value;
            if (clock.Elapsed >= limit) throw Expired($"{polls} checks, the last one answered; unread events: {(pending() ? "yes" : "no")}");
            await Task.Delay(interval);
        }
        TimeoutException Expired(string state) => new($"Waited {seconds} s for {what} at {Path.GetFileName(file)}:{line}; {state}.");
    }
}
