using TSharpVision;
using TSharpVision.Drivers;

namespace TSharpWorkbench.Tests.Infrastructure;

/// <summary>
/// Initializes a headless NullDriver and installs it as TDisplay.driver.
/// Restores TDisplay.driver to null on Dispose.
/// </summary>
public sealed class DriverScope : IDisposable
{
    private readonly IDriver? _previous;
    public NullDriver Driver { get; }

    public DriverScope() : this(80, 25) { }

    public DriverScope(ushort cols, ushort rows)
    {
        _previous = TDisplay.driver;
        // Commands posted by an application of an earlier test that never ran would be delivered inside this test's application.
        if (_previous is null) TEventQueue.ClearPosted();
        Driver = new NullDriver(cols, rows);
        Driver.Initialize();
        TDisplay.driver = Driver;
        // Allocate a minimal screen buffer so views that probe TScreen survive.
        TScreen.ScreenBuffer = Driver.AllocateScreenBuffer();
    }

    public void Dispose()
    {
        TDisplay.driver = _previous;
    }
}
