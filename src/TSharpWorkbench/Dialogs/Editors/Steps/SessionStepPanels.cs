using System.Text;
using System.Text.Json.Nodes;
using TSharpVision;
using TSharpWorkbench.Testing;
using static EditorDialog;

/// <summary>"clipboard": puts a text into the isolated clipboard, empties or disables it, or checks what it holds.</summary>
internal sealed class ClipboardStepPanel : StepPanel
{
    private readonly TRadioButtons action;
    private readonly TInputLine text;

    internal TInputLine TextField => text;
    internal override TView? FirstField => action;

    public ClipboardStepPanel(ScenarioDocumentStep step) : base(step, 72, 9)
    {
        action = new TRadioButtons(new TRect(16, 0, 58, 4), new TSItem("~S~et the text", new TSItem("C~l~ear (no text)",
            new TSItem("~D~isable (no clipboard available)", new TSItem("E~x~pect exactly this text", null!)))));
        action.value = (uint)Math.Max(0, Array.IndexOf(SessionSteps.ClipboardActions, step.String("action")));
        Insert(action);
        Insert(new TLabel(new TRect(0, 0, 15, 1), "~A~ction", action));

        text = new TInputLine(new TRect(16, 5, 71, 6), 2 * SessionSteps.MaximumText);
        text.SetData(Escape(step.String("text") ?? ""));
        Insert(text);
        Insert(new TLabel(new TRect(0, 5, 15, 6), "~T~ext", text));
        Insert(new TStaticText(new TRect(16, 6, 72, 9), "\\n is a line end, \\t a tab and \\\\ a backslash. Only for\nSet and Expect; empty means an empty clipboard. The\nclipboard of this computer is never used."));
    }

    internal override string? Apply(JsonObject o)
    {
        string chosen = SessionSteps.ClipboardActions[Math.Clamp((int)action.value, 0, 3)];
        bool takesText = chosen is SessionSteps.Set or SessionSteps.Expect;
        if (!takesText && text.Data.Length > 0) return "Clear and Disable have no text; empty the field.";
        if (Unescape(text.Data) is not { } content) return "After a backslash write n, t or another backslash.";
        if (SessionSteps.Problem(new(SessionSteps.Clipboard, chosen, takesText ? content : null)) is { } problem) return problem;
        SetText(o, "action", chosen);
        if (!takesText) o.Remove("text");
        else if (o["text"] is not JsonValue v || !v.TryGetValue(out string? current) || current != content) o["text"] = content; // also an empty one
        return null;
    }

    internal static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);

    internal static string? Unescape(string value)
    {
        var result = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\') { result.Append(value[i]); continue; }
            if (++i == value.Length || value[i] is not ('n' or 't' or '\\')) return null;
            result.Append(value[i] switch { 'n' => '\n', 't' => '\t', _ => '\\' });
        }
        return result.ToString();
    }
}

/// <summary>"dropFiles": files that Workbench makes itself, delivered as if they had been dropped on a cell of the window.</summary>
internal sealed class DropFilesStepPanel : StepPanel
{
    private readonly TInputLine files, x, y;

    internal TInputLine FilesField => files;
    internal override TView? FirstField => files;

    public DropFilesStepPanel(ScenarioDocumentStep step) : base(step, 72, 8)
    {
        files = new TInputLine(new TRect(16, 0, 71, 1), 1700);
        files.SetData(step.Node("files") is JsonArray list ? string.Join(" | ", list.Select(f => f?.ToString())) : "");
        Insert(files);
        Insert(new TLabel(new TRect(0, 0, 15, 1), "~F~ile names", files));
        Insert(new TStaticText(new TRect(16, 1, 72, 2), "Names only, separated by |, such as a.txt | b.png"));

        x = Cell(3, "Colu~m~n", "x"); y = Cell(4, "~R~ow", "y");
        Insert(new TStaticText(new TRect(1, 6, 72, 8), "Simulated: Workbench makes the files and the application is told of\nthem as by its driver. No drag of the system takes place."));
    }

    private TInputLine Cell(int row, string label, string field)
    {
        var input = new TInputLine(new TRect(16, row, 24, row + 1), 4);
        input.SetData(step.String(field) ?? "");
        Insert(input);
        Insert(new TLabel(new TRect(0, row, 15, row + 1), label, input));
        return input;
    }

    internal override string? Apply(JsonObject o)
    {
        string[] names = files.Data.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (!TryNumber(x, out int? column) || !TryNumber(y, out int? row)) return "Column and row are numbers from 0.";
        if (SessionSteps.Problem(new(SessionSteps.DropFiles, Files: names, X: column, Y: row)) is { } problem) return problem;
        if (o["files"] is not JsonArray old || !old.Select(f => f?.ToString()).SequenceEqual(names)) o["files"] = new JsonArray([.. names.Select(n => JsonValue.Create(n))]);
        SetNumber(o, "x", column);
        SetNumber(o, "y", row);
        return null;
    }
}

/// <summary>"restart": has no fields of its own, only an explanation.</summary>
internal sealed class RestartStepPanel : StepPanel
{
    public RestartStepPanel(ScenarioDocumentStep step) : base(step, 72, 4)
    {
        Insert(new TStaticText(new TRect(1, 0, 72, 4),
            "Ends the application in its ordinary way and starts it again with the\nsame program, driver, size and private folders. The clipboard of the\nscenario starts empty again. An application that does not end, or ends\nwith an error, fails the scenario."));
    }
}
