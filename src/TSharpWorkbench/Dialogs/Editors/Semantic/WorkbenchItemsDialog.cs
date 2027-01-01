using System.Globalization;
using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;

/// <summary>Edits what an "expect" step requires of the items of its target (<see cref="SemanticItems"/>). Everything empty: nothing is required.</summary>
internal sealed class WorkbenchItemsDialog : EditorDialog
{
    private const int W = 74, H = 22;
    private readonly JsonObject source;
    private readonly ChoiceField scope;

    internal TInputLine Count { get; }
    internal TComboBox Scope => scope.Combo;
    internal TInputLine Listed { get; }
    /// <summary>One line for each text: how often, a space, the text.</summary>
    internal TMemo Occurrences { get; }
    /// <summary>One text on each line.</summary>
    internal TMemo Sequence { get; }
    internal TInputLine Focused { get; }
    internal TInputLine Position { get; }
    internal TInputLine Selected { get; }
    internal string NoticeText => notice.Current;
    /// <summary>The requirements after OK; null when there are none.</summary>
    internal JsonObject? Result { get; private set; }

    internal WorkbenchItemsDialog(JsonObject? items) : base(W, H, "Expected Items")
    {
        source = (JsonObject?)items?.DeepClone() ?? [];
        Count = Number(2, "~T~otal count", "count", "as the control reports it, seen or not");
        scope = new ChoiceField(new TRect(FieldX, 4, FieldX + 24, 5), "scope", SemanticItemRules.Scopes, none: "(nothing below)").Load(source);
        Insert(scope.Combo);
        Insert(new TLabel(new TRect(LabelX, 4, FieldX - 1, 5), "~A~mong", scope.Combo));
        Insert(new TStaticText(new TRect(FieldX + 26, 4, W - 2, 5), "for the three fields below"));
        Listed = Number(5, "N~u~mber", "listed", "");
        Occurrences = Lines(6, "Ti~m~es text", (source["occurrences"] as JsonArray ?? []).Select(o => o is JsonObject x ? Text(x["times"]) + " " + Text(x["text"]) : "?"));
        Sequence = Lines(10, "Se~q~uence", (source["sequence"] as JsonArray ?? []).Select(n => Text(n) ?? "?"));
        Focused = Input(14, "Cu~r~rent item", Text(source["focused"]), SemanticItemRules.MaximumText + 2);
        Position = Number(15, "at ~p~osition", "focusedIndex", "from 0");
        Selected = Input(16, "~S~elected item", Text(source["selected"]), SemanticItemRules.MaximumText + 2);
        Insert(notice);
        Buttons();
        Count.Select();
    }

    private TInputLine Number(int y, string label, string key, string hint)
    {
        var line = Input(y, label, Text(source[key]), 10, FieldX + 10);
        if (hint.Length > 0) Insert(new TStaticText(new TRect(FieldX + 12, y, W - 2, y + 1), hint));
        return line;
    }

    private TMemo Lines(int y, string label, IEnumerable<string> lines)
    {
        string value = string.Join('\n', lines);
        var bar = new TScrollBar(new TRect(W - 4, y, W - 3, y + 3)) { growMode = 0 };
        Insert(bar);
        var memo = new TMemo(new TRect(FieldX, y, W - 4, y + 3), null, bar, null, (uint)(value.Length + 8192)) { growMode = 0, canUndo = true };
        memo.SetData(new TMemoData((uint)value.Length) { length = (uint)value.Length, buffer = value.ToCharArray() });
        Insert(memo);
        Insert(new TLabel(new TRect(LabelX, y, FieldX - 1, y + 1), label, memo));
        return memo;
    }

    private static string[] Lines(TMemo memo)
    {
        var data = new TMemoData(memo.bufLen);
        memo.GetData(data);
        return new string(data.buffer, 0, (int)data.length).ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0).ToArray();
    }

    public override bool Valid(ushort command)
    {
        if (command != Views.cmOK) return base.Valid(command);
        var o = (JsonObject)source.DeepClone();
        foreach (var (line, key, name) in new[] { (Count, "count", "Total count"), (Listed, "listed", "Number"), (Position, "focusedIndex", "Position") })
        {
            if (!TryNumber(line, out int? n)) { line.Select(); return Refuse(name + " must be a whole number."); }
            SetNumber(o, key, n);
        }
        scope.Write(o);
        var occurrences = new JsonArray();
        foreach (string line in Lines(Occurrences))
        {
            int space = line.IndexOf(' ');
            if (space < 1 || space == line.Length - 1 || !int.TryParse(line.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out int times))
            { Occurrences.Select(); return Refuse("Each line here is a number, a space and the text: 1 Berlin"); }
            occurrences.Add(new JsonObject { ["text"] = line[(space + 1)..], ["times"] = times });
        }
        Set(o, "occurrences", occurrences);
        Set(o, "sequence", new JsonArray(Lines(Sequence).Select(l => (JsonNode?)l).ToArray()));
        SetText(o, "focused", Focused.Data);
        SetText(o, "selected", Selected.Data);
        if (o.Count > 0 && SemanticStepRules.ItemsProblem(o) is { } problem) return Refuse(problem);
        Result = o.Count == 0 ? null : o;
        return base.Valid(command);
    }

    private static void Set(JsonObject o, string key, JsonArray value)
    {
        if (value.Count == 0) o.Remove(key);
        else if (!JsonNode.DeepEquals(o[key], value)) o[key] = value;
    }

    /// <summary>False when the dialog was cancelled.</summary>
    internal static bool Edit(TDeskTop desktop, JsonObject? items, out JsonObject? result)
    {
        using var dialog = new WorkbenchItemsDialog(items);
        bool ok = desktop.ExecView(dialog) == Views.cmOK;
        result = ok ? dialog.Result : null;
        return ok;
    }
}
