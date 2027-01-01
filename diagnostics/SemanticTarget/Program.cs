using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Drivers;

// The Workbench owns the TSHARPVISION_ variables of a target, so a run on another GPU backend is asked for by argument.
if (args is ["--gpu-backend", var backend]) Environment.SetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND", backend);

using var application = new OrdersApplication();
return AppLifecycleGuard.Run(application);

// An ordinary framework application: no Testing, proxy, scenario catalog or diagnostic host. Only names for automation.
sealed class OrdersApplication : TApplication
{
    private const ushort cmDetails = 1001, cmMore = 1002, cmLoad = 1003, cmArchive = 1004, cmFail = 1005, cmLeave = 1006;
    private readonly TParamText status;
    private readonly TAutomation own;

    public OrdersApplication()
    {
        var window = Named(new TWindow(new TRect(1, 1, 70, 20), "Orders", 1), "main");
        status = Named(new TParamText(new TRect(2, 1, 60, 2), "Ready", 0), "status");
        var customer = Named(new TInputLine(new TRect(14, 3, 40, 4), 40), "customer");
        var secret = Named(new TInputLine(new TRect(14, 5, 40, 6), 40), "note");
        var orders = Named(new TListBox(new TRect(2, 8, 24, 12), 1, null), "orders");
        var list = new TStringCollection();
        foreach (string order in new[] { "Alpha", "Beta", "Gamma" }) list.Insert(order);
        orders.NewList(list);
        var options = Named(new TCheckBoxes(new TRect(28, 8, 46, 10), new TSItem("~U~rgent", new TSItem("~G~ift", null))), "options");
        window.Insert(status); window.Insert(customer); window.Insert(new TLabel(new TRect(2, 3, 13, 4), "~C~ustomer", customer));
        window.Insert(secret); window.Insert(orders); window.Insert(options);
        window.Insert(Named(new TButton(new TRect(2, 13, 16, 15), "~D~etails", cmDetails, ButtonConstants.bfNormal), "details"));
        window.Insert(Named(new DirectButton(new TRect(17, 13, 31, 15), "D~i~rect", ShowDetails), "direct"));
        window.Insert(Named(new TButton(new TRect(32, 13, 46, 15), "~L~oad", cmLoad, ButtonConstants.bfNormal), "load"));
        window.Insert(Named(new TButton(new TRect(47, 13, 61, 15), "~A~rchive", cmArchive, ButtonConstants.bfNormal), "archive"));
        // Two buttons that only their place tells apart, and two that end badly.
        window.Insert(new TButton(new TRect(2, 16, 14, 18), "Same", cmDetails, ButtonConstants.bfNormal));
        window.Insert(new TButton(new TRect(15, 16, 27, 18), "Same", cmDetails, ButtonConstants.bfNormal));
        window.Insert(Named(new DirectButton(new TRect(28, 16, 40, 18), "Fail", () => throw new ArgumentException("private text of the application")), "fail"));
        window.Insert(Named(new DirectButton(new TRect(41, 16, 53, 18), "Leave", () => Environment.Exit(23)), "leave"));
        window.Insert(Named(new DirectButton(new TRect(54, 16, 66, 18), "Busy", Rearm), "busy"));
        window.Insert(Named(new DirectButton(new TRect(59, 8, 69, 10), "Brief", ShowBriefly), "brief"));
        // Controls of this application's own. It shares the provider of the first with every automation client of the program, the
        // Workbench included; the provider of the second is only for its own use.
        window.Insert(Named(new SharedGauge(new TRect(48, 8, 58, 9)), "gauge"));
        window.Insert(Named(new PrivateGauge(new TRect(48, 10, 58, 11)), "private-gauge"));
        this.RegisterSharedAutomationProvider<SharedGauge>(new GaugeProvider());
        own = new TAutomation(this);
        own.Register<PrivateGauge>(new GaugeProvider());
        DeskTop!.Insert(window);
        DisableCommand(cmArchive);
        // Files dropped on the window, where the driver can receive them, and a mark that a second start of the program finds.
        if (TDisplay.driver is IFileDropDriver drop)
            drop.FilesDropped += (_, e) => status.SetText($"Dropped {string.Join(", ", e.Paths.Select(Path.GetFileName))} at {e.Position?.x},{e.Position?.y}");
        if (Environment.GetEnvironmentVariable("XDG_STATE_HOME") is { Length: > 0 } folder)
        {
            string mark = Path.Combine(folder, "semantic-target-started");
            if (File.Exists(mark)) status.SetText("Started again");
            else { Directory.CreateDirectory(folder); File.WriteAllText(mark, ""); }
        }
    }

    private static T Named<T>(T view, string name) where T : TView { view.SetAutomationName(name); return view; }

    private void Rearm() => Post(Rearm); // never settles

    // The action ends a while after the dialog has settled, without any further input.
    private void ShowBriefly()
    {
        using var dialog = Named(new TDialog(new TRect(20, 6, 50, 13), "Brief"), "brief-dialog");
        _ = Task.Run(async () => { await Task.Delay(700); Post(() => dialog.EndModal(Views.cmCancel)); });
        DeskTop!.ExecView(dialog);
        status.SetText("Brief dialog ended");
    }

    private void ShowDetails()
    {
        using var dialog = Named(new DetailsDialog(cmMore), "details-dialog");
        ushort result = DeskTop!.ExecView(dialog);
        status.SetText(result == Views.cmOK ? "Saved " + dialog.Quantity : "Cancelled");
    }

    public override void HandleEvent(ref TEvent ev)
    {
        base.HandleEvent(ref ev);
        if (ev.What != Events.evCommand) return;
        switch (ev.message.command)
        {
            case cmDetails: ClearEvent(ref ev); ShowDetails(); break;
            case cmLoad:
                ClearEvent(ref ev); status.SetText("Loading");
                _ = Task.Run(async () => { await Task.Delay(400); Post(() => status.SetText("Loaded 3 orders")); });
                break;
        }
    }

    // A level between marks, which are drawn nowhere: only a provider can tell of them.
    private abstract class Gauge(TRect bounds) : TView(bounds)
    {
        public int Level { get; private set; }
        public void SetLevel(int level) { Level = level; DrawView(); }
        public override void Draw()
        {
            var line = new TDrawBuffer();
            line.moveChar(0, ' ', GetColor(1), size.x);
            line.moveStr(0, $"Level {Level}", GetColor(1));
            WriteLine(0, 0, size.x, size.y, line);
        }
    }

    private sealed class SharedGauge(TRect bounds) : Gauge(bounds);

    private sealed class PrivateGauge(TRect bounds) : Gauge(bounds);

    private sealed class GaugeProvider : AutomationProvider
    {
        private static readonly string[] marks = ["low", "high", "loose", "drifting"];
        private int asked;

        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.Custom;
            node.Value = ((Gauge)view).Level.ToString();
            node.ItemCount = marks.Length;
            for (int i = 0; i < marks.Length; i++)
            {
                if (node.AddItem(i.ToString(), AutomationRole.ListItem, "Mark " + marks[i]) is not { } mark) return;
                mark.States = AutomationStates.Visible | AutomationStates.Enabled;
                mark.Actions = AutomationActions.Invoke;
            }
        }

        // One mark has no key. The key of the last is wrong on purpose, to be found stale: a real provider changes nothing here and always
        // gives an item the same key.
        public override string? GetDataKey(TView view, string item) =>
            item switch { "0" => "low", "1" => "high", "3" => "drifting-" + ++asked, _ => null };

        public override AutomationResult Perform(TView view, string? item, AutomationActions action, string? text)
        {
            if (item == null || action != AutomationActions.Invoke) return AutomationResult.Unsupported();
            ((Gauge)view).SetLevel(10 * (int.Parse(item) + 1));
            return AutomationResult.Success;
        }
    }

    private sealed class DirectButton(TRect bounds, string title, Action action) : TButton(bounds, title, cmLeave, ButtonConstants.bfNormal)
    {
        public override void Press() => action();
    }

    private sealed class DetailsDialog : TDialog
    {
        private readonly TInputLine quantity;
        private readonly ushort more;
        public string Quantity => quantity.Data;
        public DetailsDialog(ushort more) : base(new TRect(10, 4, 52, 14), "Order details")
        {
            this.more = more;
            quantity = Named(new TInputLine(new TRect(14, 2, 30, 3), 10), "quantity");
            Insert(quantity); Insert(new TLabel(new TRect(2, 2, 13, 3), "~Q~uantity", quantity));
            Insert(Named(new TButton(new TRect(2, 6, 12, 8), "O~K~", Views.cmOK, ButtonConstants.bfDefault), "ok"));
            Insert(Named(new TButton(new TRect(14, 6, 26, 8), "Cancel", Views.cmCancel, ButtonConstants.bfNormal), "cancel"));
            Insert(Named(new TButton(new TRect(28, 6, 40, 8), "~M~ore", more, ButtonConstants.bfNormal), "more"));
            quantity.Select();
        }
        public override void HandleEvent(ref TEvent ev)
        {
            base.HandleEvent(ref ev);
            if (ev.What != Events.evCommand || ev.message.command != more) return;
            ClearEvent(ref ev);
            using var confirm = Named(new TDialog(new TRect(20, 6, 50, 13), "Confirm"), "confirm-dialog");
            confirm.Insert(Named(new TButton(new TRect(8, 3, 20, 5), "~Y~es", Views.cmYes, ButtonConstants.bfDefault), "yes"));
            if (Program().ExecView(confirm) == Views.cmYes) quantity.SetData("99");
        }
        private TGroup Program() => owner!;
    }
}
