using System.Runtime.InteropServices;
using TSharpVision;
using TSharpVision.Drivers;
using TSharpWorkbench.Testing;

namespace TSharpWorkbench.Proxy;

// Applications discover optional driver capabilities by casting the active driver (TDisplay.driver is IDisplayEffectDriver).
// A proxy must therefore answer each cast exactly as its backend would: a capability that the backend lacks must stay absent,
// and one that it has must work. The set is only known when a backend is wrapped, so the cast is answered at run time through
// IDynamicInterfaceCastable. That needs no reflection and no generated code and is supported by Native AOT. Lifecycle is not
// a capability: nothing here starts, stops or disposes the backend.
public partial class WorkbenchProxyDriver : IDynamicInterfaceCastable
{
    /// <summary>The capabilities of TSharpVision 2.0 that are forwarded, by interface name. <see cref="IIdleWaitDriver"/> is not in
    /// this table: it is called in every pass of the event loop and has its own proxy class.</summary>
    private static readonly (string Name, RuntimeTypeHandle Interface, RuntimeTypeHandle Implementation, Func<IDriver, bool> Has)[] Forwarders =
    [
        (nameof(IPresentationThemeService), typeof(IPresentationThemeService).TypeHandle, typeof(IThemeForwarder).TypeHandle, b => b is IPresentationThemeService),
        (nameof(IPhysicalPaletteDriver), typeof(IPhysicalPaletteDriver).TypeHandle, typeof(IPaletteForwarder).TypeHandle, b => b is IPhysicalPaletteDriver),
        (nameof(IDisplayEffectDriver), typeof(IDisplayEffectDriver).TypeHandle, typeof(IEffectForwarder).TypeHandle, b => b is IDisplayEffectDriver),
        (nameof(IPixelGraphicsDriver), typeof(IPixelGraphicsDriver).TypeHandle, typeof(IPixelForwarder).TypeHandle, b => b is IPixelGraphicsDriver),
        (nameof(IFileDragDriver), typeof(IFileDragDriver).TypeHandle, typeof(IFileDragForwarder).TypeHandle, b => b is IFileDragDriver),
        (nameof(IFileDropDriver), typeof(IFileDropDriver).TypeHandle, typeof(IFileDropForwarder).TypeHandle, b => b is IFileDropDriver),
        (nameof(IPointerBoundaryDriver), typeof(IPointerBoundaryDriver).TypeHandle, typeof(IPointerForwarder).TypeHandle, b => b is IPointerBoundaryDriver),
        (nameof(IGridSizeDriver), typeof(IGridSizeDriver).TypeHandle, typeof(IGridForwarder).TypeHandle, b => b is IGridSizeDriver),
    ];

    /// <summary>Names of the optional capabilities this proxy answers for its backend, in a fixed order.</summary>
    internal IReadOnlyList<string> ForwardedCapabilities =>
        [.. Forwarders.Where(f => f.Has(backend)).Select(f => f.Name), .. backend is IIdleWaitDriver ? new[] { nameof(IIdleWaitDriver) } : []];

    private RuntimeTypeHandle Forwarder(RuntimeTypeHandle requested)
    {
        foreach (var f in Forwarders)
            if (f.Interface.Equals(requested)) return f.Has(backend) || simulatedDrops is not null && f.Name == nameof(IFileDropDriver) ? f.Implementation : default;
        return default;
    }

    // False also when a cast asks for an exception: the runtime then throws the usual InvalidCastException.
    bool IDynamicInterfaceCastable.IsInterfaceImplemented(RuntimeTypeHandle interfaceType, bool throwIfNotImplemented) =>
        !Forwarder(interfaceType).Equals(default);

    RuntimeTypeHandle IDynamicInterfaceCastable.GetInterfaceImplementation(RuntimeTypeHandle interfaceType) => Forwarder(interfaceType);

    private static T Backend<T>(object proxy) where T : class => (T)((WorkbenchProxyDriver)proxy).backend;

    // Handlers belong to the driver that the application knows, so they are kept here and the sender is the proxy.
    private EventHandler<FilesDroppedEventArgs>? filesDropped;

    // The folder with the files a scenario drops. Only such a scenario sets it; the proxy then also answers for IFileDropDriver when
    // the backend cannot receive files itself. It is never offered otherwise.
    private string? simulatedDrops;
    internal bool SimulatesDrops => simulatedDrops is not null;

    /// <summary>UI thread. Raises FilesDropped as a driver does after a drop on its window. No operating-system drag takes place.</summary>
    internal SessionResult Drop(SessionStep step)
    {
        if (simulatedDrops is null) return new(false, SessionSteps.Unavailable, "the session was not started for dropped files");
        if (filesDropped is not { } receivers) return new(false, SessionSteps.NoReceiver, "the application does not listen for dropped files now");
        string[] paths = [.. step.Files!.Select(name => Path.Combine(simulatedDrops, name))];
        // The application may have moved or deleted them after an earlier drop.
        if (!paths.All(File.Exists)) return new(false, SessionSteps.Unavailable, "a file of an earlier drop is no longer there");
        try { receivers(this, new FilesDroppedEventArgs(paths, new TPoint { x = step.X!.Value, y = step.Y!.Value })); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new(false, SessionSteps.Failed, "the application's handler failed: " + ex.GetType().Name); }
        return new(true, SessionSteps.Done);
    }

    private void RelayDrop(object? sender, FilesDroppedEventArgs e) => filesDropped?.Invoke(this, e);

    private void AddDropHandler(EventHandler<FilesDroppedEventArgs>? handler)
    {
        if (handler is null) return;
        if (filesDropped is null && backend is IFileDropDriver native) native.FilesDropped += RelayDrop;
        filesDropped += handler;
    }

    private void RemoveDropHandler(EventHandler<FilesDroppedEventArgs>? handler)
    {
        if (filesDropped is null) return;
        filesDropped -= handler;
        if (filesDropped is null && backend is IFileDropDriver native) native.FilesDropped -= RelayDrop;
    }

    [DynamicInterfaceCastableImplementation]
    private interface IThemeForwarder : IPresentationThemeService
    {
        private IPresentationThemeService Target => Backend<IPresentationThemeService>(this);
        IReadOnlyList<PresentationThemeInfo> IPresentationThemeService.Themes => Target.Themes;
        string IPresentationThemeService.ActiveThemeId => Target.ActiveThemeId;
        bool IPresentationThemeService.CanReloadActive => Target.CanReloadActive;
        string? IPresentationThemeService.ThemesDirectory => Target.ThemesDirectory;
        string IPresentationThemeService.Status => Target.Status;
        PresentationThemeResult IPresentationThemeService.Apply(string themeId) => Target.Apply(themeId);
        PresentationThemeResult IPresentationThemeService.ReloadActive() => Target.ReloadActive();
        PresentationThemeResult IPresentationThemeService.Rescan() => Target.Rescan();
    }

    [DynamicInterfaceCastableImplementation]
    private interface IPaletteForwarder : IPhysicalPaletteDriver
    {
        private IPhysicalPaletteDriver Target => Backend<IPhysicalPaletteDriver>(this);
        IReadOnlyList<string> IPhysicalPaletteDriver.PhysicalPalettes => Target.PhysicalPalettes;
        string IPhysicalPaletteDriver.PhysicalPalette => Target.PhysicalPalette;
        void IPhysicalPaletteDriver.SetPhysicalPalette(string palette) => Target.SetPhysicalPalette(palette);
    }

    [DynamicInterfaceCastableImplementation]
    private interface IEffectForwarder : IDisplayEffectDriver
    {
        private IDisplayEffectDriver Target => Backend<IDisplayEffectDriver>(this);
        IReadOnlyList<string> IDisplayEffectDriver.DisplayEffects => Target.DisplayEffects;
        string IDisplayEffectDriver.DisplayEffect => Target.DisplayEffect;
        void IDisplayEffectDriver.SetDisplayEffect(string effect) => Target.SetDisplayEffect(effect);
    }

    [DynamicInterfaceCastableImplementation]
    private interface IPixelForwarder : IPixelGraphicsDriver
    {
        private IPixelGraphicsDriver Target => Backend<IPixelGraphicsDriver>(this);
        int IPixelGraphicsDriver.CellPixelWidth => Target.CellPixelWidth;
        int IPixelGraphicsDriver.CellPixelHeight => Target.CellPixelHeight;
        void IPixelGraphicsDriver.SetGraphicsLayer(object owner, ReadOnlySpan<PixelRect> clip, ReadOnlySpan<GraphicsPrimitive> primitives,
            ReadOnlySpan<PixelImage> images) => Target.SetGraphicsLayer(owner, clip, primitives, images);
        void IPixelGraphicsDriver.RemoveGraphicsLayer(object owner) => Target.RemoveGraphicsLayer(owner);
    }

    // A drag needs a physically held button, which scripted input never provides: the backend then answers NoPressedButton.
    [DynamicInterfaceCastableImplementation]
    private interface IFileDragForwarder : IFileDragDriver
    {
        private IFileDragDriver Target => Backend<IFileDragDriver>(this);
        FileDragAvailability IFileDragDriver.FileDragAvailability => Target.FileDragAvailability;
        FileDragResult IFileDragDriver.StartFileDrag(IReadOnlyList<string> paths, FileDragEffects allowedEffects) =>
            Target.StartFileDrag(paths, allowedEffects);
    }

    [DynamicInterfaceCastableImplementation]
    private interface IFileDropForwarder : IFileDropDriver
    {
        event EventHandler<FilesDroppedEventArgs>? IFileDropDriver.FilesDropped
        {
            add => ((WorkbenchProxyDriver)this).AddDropHandler(value);
            remove => ((WorkbenchProxyDriver)this).RemoveDropHandler(value);
        }
    }

    [DynamicInterfaceCastableImplementation]
    private interface IPointerForwarder : IPointerBoundaryDriver
    {
        bool IPointerBoundaryDriver.ReportsPointerOutside => Backend<IPointerBoundaryDriver>(this).ReportsPointerOutside;
    }

    [DynamicInterfaceCastableImplementation]
    private interface IGridForwarder : IGridSizeDriver
    {
        void IGridSizeDriver.SetGridSize(ushort columns, ushort rows) => Backend<IGridSizeDriver>(this).SetGridSize(columns, rows);
    }
}
