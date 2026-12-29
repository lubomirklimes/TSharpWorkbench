using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;

/// <summary>
/// Edits the selector of a semantic step: the element that is meant, and the scopes ("within") it is looked for in. The list
/// shows every level from the element outwards; the fields below belong to the marked level. An empty field is left out,
/// because a selector never matches an empty text. Properties the schema does not know are kept.
/// </summary>
internal sealed class WorkbenchSelectorDialog : EditorDialog
{
    internal const string Title = "Semantic Selector";
    internal const ushort ScopeAdd = 0x7d4c, ScopeRemove = 0x7d4d;
    private const int Rows = 4, FieldTop = 8;
    private static readonly string[] SortedRoles = SemanticSteps.Roles.Order(StringComparer.Ordinal).ToArray();

    private readonly JsonObject root;
    private readonly TListBox scopes;
    private readonly TInputLine name, text, type, key;
    private readonly TLabel keyLabel;
    private readonly TButton remove;
    private readonly EditorNotice advice;
    private bool busy = true;   // filling the list and the fields sends broadcasts back here
    private readonly ChoiceField role;
    private int level;
    private string shown = "";

    internal JsonObject? Result { get; private set; }
    internal TListBox Scopes => scopes;
    internal TInputLine NameField => name;
    internal TInputLine TextField => text;
    internal TInputLine TypeField => type;
    internal TInputLine KeyField => key;
    internal TComboBox RoleField => role.Combo;
    internal string AdviceText => advice.Current;
    internal string NoticeText => notice.Current;

    private WorkbenchSelectorDialog(TDeskTop desktop, JsonObject? target, bool optional)
        : base(Math.Min(76, desktop.size.x - 2), 19, Title)
    {
        root = (JsonObject?)target?.DeepClone() ?? new JsonObject();
        int w = size.x;
        int right = w - 21;
        var scroll = new TScrollBar(new(right, 3, right + 1, 3 + Rows)); Insert(scroll);
        scopes = new TListBox(new(3, 3, right, 3 + Rows), 1, scroll); Insert(scopes);
        Insert(new TLabel(new(2, 2, right, 3), "Element, and the sco~p~es it is in", scopes));
        Insert(new TButton(new(w - 19, 3, w - 3, 5), "Add ~w~ithin", ScopeAdd, ButtonConstants.bfNormal));
        remove = new TButton(new(w - 19, 5, w - 3, 7), "Re~m~ove within", ScopeRemove, ButtonConstants.bfNormal); Insert(remove);

        // One more character than allowed fits, so that a text that is too long is refused instead of being cut.
        int longest = SemanticText.Chain(root).SelectMany(s => new[] { "name", "text", "type", "key" }.Select(k => Text(s[k])?.Length ?? 0)).DefaultIfEmpty(0).Max();
        int max = Math.Max(256, longest) + 2;
        name = Input(FieldTop, "~N~ame", null, max);
        role = new ChoiceField(new(FieldX, FieldTop + 1, FieldX + 24, FieldTop + 2), "role", SortedRoles, none: "(any)"); Insert(role.Combo);
        Insert(new TLabel(new(LabelX, FieldTop + 1, FieldX - 1, FieldTop + 2), "~R~ole", role.Combo));
        text = Input(FieldTop + 2, "~T~ext", null, max);
        type = Input(FieldTop + 3, "T~y~pe (class)", null, max);
        key = new TInputLine(new(FieldX, FieldTop + 4, w - 3, FieldTop + 5), max); Insert(key);
        keyLabel = new TLabel(new(LabelX, FieldTop + 4, FieldX - 1, FieldTop + 5), "It~e~m key", key); Insert(keyLabel);
        advice = new EditorNotice(new(3, FieldTop + 5, w - 2, FieldTop + 6)); Insert(advice);
        Insert(notice);
        Buttons(extra: optional ? "No tar~g~et" : null, extraCommand: Views.cmNo);
        ShowLevels(0); LoadLevel(0);
        busy = false;
        name.Select();
        Update();
    }

    private List<JsonObject> Chain => SemanticText.Chain(root);

    private void ShowLevels(int focus)
    {
        var chain = Chain;
        var lines = new TStringCollection();
        for (int i = 0; i < chain.Count; i++) lines.Insert(WorkbenchText.Fit((i == 0 ? "Element  " : "  within ") + SemanticText.Level(chain[i]), scopes.size.x - 1));
        scopes.NewList(lines);
        scopes.FocusItemNum(Math.Clamp(focus, 0, chain.Count - 1));
        shown = string.Join('\n', chain.Select(SemanticText.Level));
    }

    private void LoadLevel(int index)
    {
        level = index;
        var selector = Chain[index];
        foreach (var (line, property) in new[] { (name, "name"), (text, "text"), (type, "type"), (key, "key") }) line.SetData(Text(selector[property]) ?? "");
        role.Load(selector);
    }

    // The fields into the level they belong to.
    private void StoreLevel()
    {
        var selector = Chain[level];
        bool last = selector.Count > 0 && selector.Last().Key == "within";
        SetText(selector, "name", name.Data); SetText(selector, "text", text.Data); SetText(selector, "type", type.Data); SetText(selector, "key", key.Data);
        role.Write(selector);
        // New properties go in front of the scope, where they are read first.
        if (last && selector.Last().Key != "within") { var scope = selector["within"]; selector.Remove("within"); selector["within"] = scope; }
    }

    private void Update()
    {
        busy = true;
        StoreLevel();
        var chain = Chain;
        if (scopes.focused != level && scopes.focused >= 0 && scopes.focused < chain.Count) LoadLevel(scopes.focused);
        if (string.Join('\n', chain.Select(SemanticText.Level)) != shown) ShowLevels(level);
        Enable(remove, level > 0);
        bool scoped = level + 1 < chain.Count;
        Enable(key, scoped || key.Data.Length > 0); Enable(keyLabel, scoped || key.Data.Length > 0);
        Enable(name, key.Data.Length == 0 || name.Data.Length > 0);
        advice.Set(Advice(chain[level], scoped));
        busy = false;
    }

    private static void Enable(TView view, bool enabled) { if (view.GetState(Views.sfDisabled) == enabled) view.SetState(Views.sfDisabled, !enabled); }

    private static string Advice(JsonObject s, bool scoped)
    {
        string[] unknown = s.Select(p => p.Key).Where(k => !SemanticStepRules.SelectorFields.Contains(k)).ToArray();
        if (unknown.Length > 0) return "Kept, but not in schema v1: " + string.Join(", ", unknown);
        if (s.ContainsKey("name")) return "A name set by the application is the most reliable choice.";
        if (s.ContainsKey("key")) return "The key belongs to an item of the control named by its within.";
        if (s.ContainsKey("text")) return "Displayed text depends on the language of the application.";
        if (s.ContainsKey("role") || s.ContainsKey("type")) return "Ambiguous as soon as there are two of these. Add a name, text or within.";
        return scoped ? "Give a name, role, text, type or item key." : "Give a name, role, text or type. An item key needs a within.";
    }

    public override void HandleEvent(ref TEvent ev)
    {
        if (busy) { base.HandleEvent(ref ev); return; }
        if (ev.What == Events.evCommand && ev.message.command is ScopeAdd or ScopeRemove)
        {
            busy = true;
            bool add = ev.message.command == ScopeAdd;
            ClearEvent(ref ev);
            StoreLevel();
            if (add) AddScope(); else RemoveScope();
            Update();
            return;
        }
        base.HandleEvent(ref ev);
        Update();
    }

    // Around the marked level: the scopes it already has are kept outside the new one.
    private void AddScope()
    {
        var chain = Chain;
        if (chain.Count == SemanticSteps.MaximumNesting) { notice.Set($"At most {SemanticSteps.MaximumNesting} selectors can be nested."); return; }
        var outer = chain[level]["within"] as JsonObject;
        var scope = new JsonObject();
        if (outer is not null) { chain[level].Remove("within"); scope["within"] = outer; }
        chain[level]["within"] = scope;
        ShowLevels(level + 1); LoadLevel(level + 1);
        name.Select();
        notice.Set("");
    }

    private void RemoveScope()
    {
        if (level == 0) return;
        var chain = Chain;
        var outer = chain[level]["within"] as JsonObject;
        if (outer is not null) chain[level].Remove("within");
        if (outer is null) chain[level - 1].Remove("within"); else chain[level - 1]["within"] = outer;
        int next = level - 1;
        ShowLevels(next); LoadLevel(next);
        scopes.Select();
        notice.Set("");
    }

    public override bool Valid(ushort command)
    {
        if (command != Views.cmOK) return base.Valid(command);
        StoreLevel();
        var step = new JsonObject { ["target"] = root.DeepClone() };
        if (SemanticStepRules.Problems(step, SemanticSteps.Expect).Find(p => !p.Message.EndsWith(SemanticStepRules.NotAField, StringComparison.Ordinal)) is { Path: { } path, Message: { } message })
        {
            int at = Math.Min(path.Split('.').Count(p => p == "within"), Chain.Count - 1);
            busy = true;
            if (at != level) { ShowLevels(at); LoadLevel(at); }
            TView field = path.Split('.')[^1] switch { "role" => role.Combo, "text" => text, "type" => type, "key" => key, _ => name };
            Update();
            if (!field.GetState(Views.sfDisabled)) field.Select();
            return Refuse(path + ": " + message);
        }
        Result = (JsonObject)root.DeepClone();
        return base.Valid(command);
    }

    /// <summary>Edits a copy of <paramref name="target"/>; null when cancelled. <paramref name="removed"/>: the user chose "No target".</summary>
    internal static JsonObject? Edit(TDeskTop desktop, JsonObject? target, bool optional, out bool removed)
    {
        using var dialog = new WorkbenchSelectorDialog(desktop, target, optional);
        ushort result = desktop.ExecView(dialog);
        removed = result == Views.cmNo;
        return result == Views.cmOK ? dialog.Result : null;
    }
}
