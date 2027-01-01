using TSharpVision;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL;
using TSharpVision.Drivers.SDL.Gpu;
using Xunit;

namespace TSharpWorkbench.Proxy.Tests;

/// <summary>An application asks the active driver for optional capabilities by casting it. The proxy must give the answers of its
/// backend: no more, no less, and each call must arrive there.</summary>
public sealed class ProxyCapabilityTests
{
    private static readonly Dictionary<string, Func<IDriver, bool>> Casts = new()
    {
        [nameof(IPresentationThemeService)] = d => d is IPresentationThemeService,
        [nameof(IPhysicalPaletteDriver)] = d => d is IPhysicalPaletteDriver,
        [nameof(IDisplayEffectDriver)] = d => d is IDisplayEffectDriver,
        [nameof(IPixelGraphicsDriver)] = d => d is IPixelGraphicsDriver,
        [nameof(IFileDragDriver)] = d => d is IFileDragDriver,
        [nameof(IFileDropDriver)] = d => d is IFileDropDriver,
        [nameof(IPointerBoundaryDriver)] = d => d is IPointerBoundaryDriver,
        [nameof(IGridSizeDriver)] = d => d is IGridSizeDriver,
        [nameof(IIdleWaitDriver)] = d => d is IIdleWaitDriver,
    };

    private static string[] Answers(IDriver driver) => [.. Casts.Where(c => c.Value(driver)).Select(c => c.Key)];

    private static void AssertSameAnswers(IDriver backend)
    {
        string[] own = Answers(backend);
        var proxy = WorkbenchProxyDriver.Wrap(backend);
        Assert.Equal(own, Answers(proxy));
        Assert.Equal(own.Order(StringComparer.Ordinal), proxy.ForwardedCapabilities.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryDriverInterfaceOfTheFrameworkIsEitherForwardedOrKnownNotToBeACapability()
    {
        // A capability added by a later framework version must be decided on, not silently hidden.
        string[] notCapabilities = [nameof(IDriver), nameof(IDriverDecorator), nameof(IEventLoopObserver), nameof(IRenderer)];
        var all = typeof(IDriver).Assembly.GetExportedTypes().Where(t => t.IsInterface && t.Namespace == typeof(IDriver).Namespace).Select(t => t.Name);
        Assert.Equal(Casts.Keys.Concat(notCapabilities).Order(StringComparer.Ordinal), all.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ABackendWithoutCapabilitiesGivesAProxyWithoutThem()
    {
        AssertSameAnswers(new NullDriver());
        AssertSameAnswers(new PlainBackend());
        IDriver proxy = WorkbenchProxyDriver.Wrap(new PlainBackend());
        Assert.Empty(Answers(proxy));
        Assert.Null(proxy as IPresentationThemeService);
        Assert.Throws<InvalidCastException>(() => (IDisplayEffectDriver)proxy);
    }

    [Fact]
    public void PartlyCapableBackendsAreAnsweredCapabilityByCapability()
    {
        AssertSameAnswers(new EffectBackend());
        AssertSameAnswers(new PaletteAndDropBackend());
        AssertSameAnswers(new FullBackend());
        Assert.Equal([nameof(IDisplayEffectDriver)], Answers(WorkbenchProxyDriver.Wrap(new EffectBackend())));
        Assert.Equal(Casts.Count, Answers(WorkbenchProxyDriver.Wrap(new FullBackend())).Length);
        // Two proxies of different backends must not share answers through a cast cache.
        IDriver capable = WorkbenchProxyDriver.Wrap(new EffectBackend()), plain = WorkbenchProxyDriver.Wrap(new PlainBackend());
        for (int i = 0; i < 100; i++) { Assert.True(capable is IDisplayEffectDriver); Assert.False(plain is IDisplayEffectDriver); }
    }

    [Fact]
    public void TheRealSdlDriversKeepTheirCapabilities()
    {
        // Constructed only: no window, no native library call.
        AssertSameAnswers(new SDLGpuDriver());
        AssertSameAnswers(new SDLDriver());
        Assert.True(WorkbenchProxyDriver.Wrap(new SDLGpuDriver()) is IPresentationThemeService);
        Assert.False(WorkbenchProxyDriver.Wrap(new SDLDriver()) is IPresentationThemeService);
    }

    [Fact]
    public void ThemesPalettesAndEffectsReachTheBackendAndItsAnswersComeBack()
    {
        var backend = new FullBackend();
        IDriver proxy = WorkbenchProxyDriver.Wrap(backend);
        IDriver? before = TDisplay.driver;
        try
        {
            TDisplay.driver = proxy;
            var themes = TDisplay.PresentationThemes!; // xUnit asks the type, not the object, so a null check is made by the use
            Assert.Same(backend.ThemeList, themes.Themes);
            Assert.Equal("classic", themes.ActiveThemeId);
            Assert.True(themes.Apply("dark").Success);
            Assert.Equal("dark", themes.ActiveThemeId);
            Assert.False(themes.Apply("missing").Success);
            Assert.Equal("dark", themes.ActiveThemeId);
            Assert.Equal("reloaded", themes.ReloadActive().Message);
            Assert.Equal("rescanned", themes.Rescan().Message);
            Assert.True(themes.CanReloadActive);
            Assert.Equal("dir", themes.ThemesDirectory);
            Assert.Equal("status", themes.Status);
        }
        finally { TDisplay.driver = before; }

        var palettes = (IPhysicalPaletteDriver)proxy;
        Assert.Equal(["default", "amber"], palettes.PhysicalPalettes);
        palettes.SetPhysicalPalette("amber");
        Assert.Equal("amber", palettes.PhysicalPalette);
        Assert.Throws<ArgumentException>(() => palettes.SetPhysicalPalette("none")); // the backend's own exception
        Assert.Equal("amber", backend.PhysicalPalette);

        var effects = (IDisplayEffectDriver)proxy;
        Assert.Equal(["default", "scanlines"], effects.DisplayEffects);
        effects.SetDisplayEffect("scanlines");
        Assert.Equal("scanlines", effects.DisplayEffect);
        Assert.Equal(["theme dark", "theme missing", "palette amber", "palette none", "effect scanlines"], backend.Calls);
    }

    [Fact]
    public void PixelLayersPointerGridAndFileDragReachTheBackendInOrder()
    {
        var backend = new FullBackend();
        IDriver proxy = WorkbenchProxyDriver.Wrap(backend);
        var pixels = (IPixelGraphicsDriver)proxy;
        object owner = new();
        Assert.Equal((8, 16), (pixels.CellPixelWidth, pixels.CellPixelHeight));
        pixels.SetGraphicsLayer(owner, [new PixelRect(1, 2, 3, 4)], [GraphicsPrimitive.Line(0, 0, 5, 5, 0xFF), GraphicsPrimitive.FillRect(0, 0, 2, 2, 0xFF)]);
        pixels.RemoveGraphicsLayer(owner);
        ((IGridSizeDriver)proxy).SetGridSize(90, 30);
        Assert.True(((IPointerBoundaryDriver)proxy).ReportsPointerOutside);
        var drag = (IFileDragDriver)proxy;
        Assert.Equal(FileDragAvailability.NoPressedButton, drag.FileDragAvailability);
        Assert.Equal(FileDragStatus.Unavailable, drag.StartFileDrag(["a"]).Status);
        Assert.Equal(["layer 1 2", "remove", "grid 90x30", "drag a Copy"], backend.Calls);
        Assert.Same(owner, backend.LayerOwner);
    }

    [Fact]
    public void DroppedFilesComeFromTheProxyAndStopWithTheLastHandler()
    {
        var backend = new FullBackend();
        IDriver proxy = WorkbenchProxyDriver.Wrap(backend);
        var drops = (IFileDropDriver)proxy;
        var seen = new List<string>();
        void First(object? sender, FilesDroppedEventArgs e) { Assert.Same(proxy, sender); seen.Add("1 " + e.Paths[0]); }
        void Second(object? sender, FilesDroppedEventArgs e) => seen.Add("2 " + e.Paths[0]);
        backend.Drop("early");
        drops.FilesDropped += First; drops.FilesDropped += Second;
        Assert.Equal(1, backend.DropHandlers); // one relay, so no file is reported twice
        backend.Drop("x");
        drops.FilesDropped -= First;
        backend.Drop("y");
        drops.FilesDropped -= Second;
        Assert.Equal(0, backend.DropHandlers);
        backend.Drop("late");
        Assert.Equal(["1 x", "2 x", "2 y"], seen);
    }

    [Fact]
    public void CapabilityCallsNeverStartOrStopTheBackend()
    {
        var backend = new FullBackend();
        var proxy = WorkbenchProxyDriver.Wrap(backend);
        IDriver driver = proxy;
        ((IDisplayEffectDriver)driver).SetDisplayEffect("scanlines");
        Assert.Equal((0, 0), (backend.Starts, backend.Stops));
        proxy.Initialize(); proxy.Shutdown(); proxy.Shutdown(); ((IDisposable)proxy).Dispose();
        Assert.Equal((1, 1), (backend.Starts, backend.Stops));
        Assert.True(driver is IDisplayEffectDriver); // as with the backend itself, the capability belongs to the object
        Assert.Equal(TextCapabilities.None, driver.TextCapabilities);
    }

    private class PlainBackend : IDriver
    {
        private readonly NullDriver inner = new(40, 12);
        public int Starts, Stops;
        public List<string> Calls { get; } = [];
        public void Initialize() { Starts++; inner.Initialize(); }
        public void Suspend() => inner.Suspend();
        public void Resume() => inner.Resume();
        public void Shutdown() { Stops++; inner.Shutdown(); }
        public ushort GetCols() => inner.GetCols();
        public ushort GetRows() => inner.GetRows();
        public TDisplay.SM GetScreenMode() => inner.GetScreenMode();
        public void SetScreenMode(TDisplay.SM mode) => inner.SetScreenMode(mode);
        public ScreenBuffer AllocateScreenBuffer() => inner.AllocateScreenBuffer();
        public void ClearScreen(ushort cols, ushort rows) => inner.ClearScreen(cols, rows);
        public ushort GetCursorType() => inner.GetCursorType();
        public void SetCursorType(ushort cursorType) => inner.SetCursorType(cursorType);
        public void SetCaretPosition(int x, int y) => inner.SetCaretPosition(x, y);
        public void WriteBuf(int x, int y, int w, int h, Span<TScreenChar> buf) => inner.WriteBuf(x, y, w, h, buf);
        public void MakeBeep() => inner.MakeBeep();
        public void PumpMessages() => inner.PumpMessages();
        public bool ReadKeyEvent(out TEvent ev) => inner.ReadKeyEvent(out ev);
        public bool SupportsMouse => inner.SupportsMouse;
        public bool SupportsTrueColor => inner.SupportsTrueColor;
        public bool SupportsGraphics => inner.SupportsGraphics;
    }

    private class EffectBackend : PlainBackend, IDisplayEffectDriver
    {
        public IReadOnlyList<string> DisplayEffects { get; } = ["default", "scanlines"];
        public string DisplayEffect { get; private set; } = "default";
        public void SetDisplayEffect(string effect) { Calls.Add("effect " + effect); DisplayEffect = effect; }
    }

    private sealed class PaletteAndDropBackend : PlainBackend, IPhysicalPaletteDriver, IFileDropDriver
    {
        public IReadOnlyList<string> PhysicalPalettes => ["default"];
        public string PhysicalPalette => "default";
        public void SetPhysicalPalette(string palette) { }
        public event EventHandler<FilesDroppedEventArgs>? FilesDropped { add { } remove { } }
    }

    private sealed class FullBackend : EffectBackend, IPresentationThemeService, IPhysicalPaletteDriver, IPixelGraphicsDriver, IFileDragDriver,
        IFileDropDriver, IPointerBoundaryDriver, IGridSizeDriver, IIdleWaitDriver
    {
        public PresentationThemeInfo[] ThemeList { get; } =
            [new("classic", "Classic", PresentationMode.Classic, PresentationThemeSource.BuiltIn, true), new("dark", "Dark", PresentationMode.Styled, PresentationThemeSource.BuiltIn, true)];
        public IReadOnlyList<PresentationThemeInfo> Themes => ThemeList;
        public string ActiveThemeId { get; private set; } = "classic";
        public bool CanReloadActive => true;
        public string? ThemesDirectory => "dir";
        public string Status => "status";
        public PresentationThemeResult Apply(string themeId)
        {
            Calls.Add("theme " + themeId);
            if (ThemeList.All(t => t.Id != themeId)) return new(false, "unknown");
            ActiveThemeId = themeId;
            return new(true, "applied");
        }
        public PresentationThemeResult ReloadActive() => new(true, "reloaded");
        public PresentationThemeResult Rescan() => new(true, "rescanned");
        public IReadOnlyList<string> PhysicalPalettes { get; } = ["default", "amber"];
        public string PhysicalPalette { get; private set; } = "default";
        public void SetPhysicalPalette(string palette)
        {
            Calls.Add("palette " + palette);
            if (!PhysicalPalettes.Contains(palette)) throw new ArgumentException("unknown", nameof(palette));
            PhysicalPalette = palette;
        }
        public object? LayerOwner { get; private set; }
        public int CellPixelWidth => 8;
        public int CellPixelHeight => 16;
        public void SetGraphicsLayer(object owner, ReadOnlySpan<PixelRect> clip, ReadOnlySpan<GraphicsPrimitive> primitives, ReadOnlySpan<PixelImage> images = default)
        { LayerOwner = owner; Calls.Add($"layer {clip.Length} {primitives.Length}"); }
        public void RemoveGraphicsLayer(object owner) => Calls.Add("remove");
        public FileDragAvailability FileDragAvailability => FileDragAvailability.NoPressedButton;
        public FileDragResult StartFileDrag(IReadOnlyList<string> paths, FileDragEffects allowedEffects = FileDragEffects.Copy)
        { Calls.Add($"drag {paths[0]} {allowedEffects}"); return new(FileDragStatus.Unavailable, availability: FileDragAvailability); }
        public int DropHandlers { get; private set; }
        private EventHandler<FilesDroppedEventArgs>? dropped;
        public event EventHandler<FilesDroppedEventArgs>? FilesDropped { add { DropHandlers++; dropped += value; } remove { DropHandlers--; dropped -= value; } }
        public void Drop(string path) => dropped?.Invoke(this, new([path], null));
        public bool ReportsPointerOutside => true;
        public void SetGridSize(ushort columns, ushort rows) => Calls.Add($"grid {columns}x{rows}");
        public void WaitForEvent(int timeoutMilliseconds, WaitHandle wakeSignal) { }
    }
}
