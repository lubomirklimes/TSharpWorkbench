using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;

/// <summary>Chooses the kind of a new step (or a new kind for an existing one). Proxy documents are not offered "action".</summary>
internal sealed class WorkbenchStepKindDialog : EditorDialog
{
    internal const string Title = "Add Step";
    private readonly string[] kinds;
    private readonly bool proxy;
    internal string NoticeText => notice.Current;
    private readonly TListBox box;
    internal TListBox Kinds => box;
    internal string Selected => kinds[Math.Clamp(box.focused, 0, kinds.Length - 1)];

    private WorkbenchStepKindDialog(TDeskTop desktop, bool proxy, string? current)
        : base(Math.Min(76, desktop.size.x - 2), Math.Min(20, desktop.size.y), current is null ? Title : "Change Step Kind")
    {
        kinds = ScenarioSchemaV1.StepKinds.Where(k => !(proxy && k == "action")).ToArray();
        box = Picker(3, 2, size.x - 4, size.y - 5, "~K~ind of step", kinds.Select(k => k.PadRight(11) + ScenarioSchemaV1.StepTitle(k)));
        ((WorkbenchListBox)box).ActivationCommand = Views.cmOK;
        ((WorkbenchListBox)box).ActivateOnEnter = true;
        if (current is not null && Array.IndexOf(kinds, current) is >= 0 and var i) box.FocusItemNum(i);
        this.proxy = proxy;
        Insert(notice);
        Buttons("C~h~oose");
        box.Select();
    }
    /// <summary>Why a semantic step cannot be added here; null when it can. The document is never changed to make it fit.</summary>
    internal static string? SemanticProblem(bool proxy) => proxy ? null
        : "Semantic steps need Black-Box Mode (proxy-logical) and a target built with TSharpVision 2.0 or later. Change Mode in Metadata first.";

    public override bool Valid(ushort command)
    {
        if (command == Views.cmOK && SemanticSteps.Kinds.Contains(Selected) && SemanticProblem(proxy) is { } problem) return Refuse(problem);
        if (command == Views.cmOK && !proxy && SessionSteps.Kinds.Contains(Selected))
            return Refuse("This step needs Black-Box Mode (proxy-logical): it acts on the process or session around the application. Change Mode in Metadata first.");
        return base.Valid(command);
    }

    internal static string? Choose(TDeskTop desktop, bool proxy, string? current)
    {
        using var dialog = new WorkbenchStepKindDialog(desktop, proxy, current);
        return desktop.ExecView(dialog) == Views.cmOK ? dialog.Selected : null;
    }
}
