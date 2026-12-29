using TSharpVision;

/// <summary>
/// A modeless window whose place is kept in the user settings. What is kept is the place it has when it is not maximized:
/// the size of the whole desktop is the maximized window, not a place to restore to.
/// </summary>
internal abstract class RememberedWindow(TRect bounds, string title, ushort number) : TWindow(bounds, title, number)
{
    private bool closed;

    /// <summary>Called once, after the window was closed, with its normal place.</summary>
    internal Action<TRect>? Closed { get; set; }

    /// <summary>Where the window stands when it is not maximized. Needs the desktop, so it is read before the window leaves it.</summary>
    internal TRect NormalBounds
    {
        get
        {
            TPoint min = default, max = default;
            SizeLimits(ref min, ref max);
            return size.x == max.x && size.y == max.y ? zoomRect : GetBounds();
        }
    }

    public override void ShutDown()
    {
        if (closed) return;
        closed = true;
        TRect normal = NormalBounds;
        base.ShutDown();
        Closed?.Invoke(normal);
    }

    /// <summary>The remembered place when it lies on the desktop, is large enough and is not the whole of it (settings of
    /// earlier versions kept the maximized window); otherwise null, and the window takes its default place.</summary>
    protected static TRect? Usable(TDeskTop desktop, TRect? remembered, int minWidth, int minHeight)
    {
        int dw = desktop.size.x, dh = desktop.size.y;
        return remembered is { } r && r.a.x >= 0 && r.a.y >= 0 && r.b.x <= dw && r.b.y <= dh && !(r.b.x - r.a.x == dw && r.b.y - r.a.y == dh)
            && r.b.x - r.a.x >= Math.Min(minWidth, dw) && r.b.y - r.a.y >= Math.Min(minHeight, dh) ? r : null;
    }
}
