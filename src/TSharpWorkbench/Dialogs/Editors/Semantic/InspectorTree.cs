using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;

/// <summary>The live elements as an indented list with branches to open and close. A filter shows what matches together with everything it is in.</summary>
internal sealed class InspectorTree(TRect bounds, TScrollBar scroll) : TListBox(bounds, 1, scroll)
{
    private static readonly HashSet<string> Opened = new(StringComparer.Ordinal) { "Application", "Desktop", "Window", "Dialog", "Group" };
    private SemanticTreeNode[] nodes = [];
    private int[] depths = [];
    private bool[] parents = [], open = [];
    private readonly List<int> shown = [];
    private string filter = "";

    internal IReadOnlyList<SemanticTreeNode> Nodes => nodes;
    /// <summary>Place of the selected element in the tree, -1 for none.</summary>
    internal int Selected => shown.Count == 0 ? -1 : shown[Math.Clamp(focused, 0, shown.Count - 1)];
    internal IReadOnlyList<int> Shown => shown;

    /// <summary>Takes a new tree. A control keeps being open or closed as long as it lives; the rest starts as usual.</summary>
    internal void Load(SemanticTreeNode[] tree, int selected)
    {
        var before = new Dictionary<long, bool>();
        for (int i = 0; i < nodes.Length; i++) if (nodes[i].View is { } view) before[view] = open[i];
        nodes = tree;
        depths = new int[tree.Length]; parents = new bool[tree.Length]; open = new bool[tree.Length];
        for (int i = 0; i < tree.Length; i++)
        {
            if (tree[i].Parent >= 0) { depths[i] = depths[tree[i].Parent] + 1; parents[tree[i].Parent] = true; }
            open[i] = tree[i].View is { } view && before.TryGetValue(view, out bool was) ? was : Opened.Contains(tree[i].Role);
        }
        Reveal(selected);
        Rebuild(selected);
    }

    internal void Filter(string text)
    {
        if (text == filter) return;
        int at = Selected;
        filter = text;
        if (text.Length == 0) Reveal(at);
        Rebuild(at);
    }

    internal void Select(int node) { Reveal(node); Rebuild(node); }

    private void Reveal(int node) { if (node >= 0 && node < nodes.Length) for (int at = nodes[node].Parent; at >= 0; at = nodes[at].Parent) open[at] = true; }

    private bool Matches(int i) => new[] { nodes[i].Role, nodes[i].Name, nodes[i].Text, nodes[i].Type }.Any(t => t?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) == true);

    private void Rebuild(int selected)
    {
        var visible = new bool[nodes.Length];
        if (filter.Length == 0) for (int i = 0; i < nodes.Length; i++) visible[i] = nodes[i].Parent < 0 || visible[nodes[i].Parent] && open[nodes[i].Parent];
        else for (int i = nodes.Length - 1; i >= 0; i--) { visible[i] |= Matches(i); if (visible[i] && nodes[i].Parent >= 0) visible[nodes[i].Parent] = true; }
        shown.Clear();
        for (int i = 0; i < nodes.Length; i++) if (visible[i]) shown.Add(i);
        SetRange(shown.Count);
        topItem = Math.Clamp(topItem, 0, Math.Max(0, shown.Count - size.y)); // a shorter list has no reason to begin further down
        int at = shown.IndexOf(selected);
        if (at < 0) at = filter.Length > 0 ? shown.FindIndex(Matches) : 0;
        FocusItemNum(Math.Max(0, at));
        DrawView();
    }

    /// <summary>What keeps a person, and so an action, from using the element; empty when nothing is known to.</summary>
    internal static string Hindrance(SemanticTreeNode n) => !n.States.Contains("visible") ? "hidden" : n.Blocked ? "blocked" : !n.States.Contains("enabled") ? "disabled" : "";

    internal static string Label(SemanticTreeNode n)
    {
        string label = n.Role is "Custom" or "Unknown" ? n.Type : n.Role;
        if (n.Text is { Length: > 0 } text) label += " \"" + text.ReplaceLineEndings(" ") + (n.TextCut ? "..." : "") + "\"";
        return n.Name is null ? label : label + "  " + n.Name;
    }

    public override string GetText(int item, int maxChars)
    {
        if (item < 0 || item >= shown.Count) return item == 0 && filter.Length > 0 && nodes.Length > 0 ? "Nothing matches the filter." : "";
        int i = shown[item], width = Math.Min(maxChars, Math.Max(1, size.x - 2));
        string branch = !parents[i] ? "  " : filter.Length > 0 || open[i] ? "- " : "+ ";
        string mark = string.Join(", ", new[] { Hindrance(nodes[i]), nodes[i].Partial ? "incomplete" : "" }.Where(m => m.Length > 0));
        string text = new string(' ', Math.Min(depths[i] * 2, width / 2)) + branch + Label(nodes[i]);
        return mark.Length == 0 ? WorkbenchText.Fit(text, width) : WorkbenchText.Column(text, Math.Max(1, width - mark.Length - 1)) + " " + mark;
    }

    private void Set(bool value)
    {
        int i = Selected;
        if (i < 0 || filter.Length > 0) return;
        if (parents[i] && open[i] != value) { open[i] = value; Rebuild(i); }
        else if (value) { if (parents[i]) FocusItemNum(Math.Min(range - 1, focused + 1)); }
        else if (nodes[i].Parent >= 0) FocusItemNum(shown.IndexOf(nodes[i].Parent));
        DrawView();
    }
    public override void SelectItem(int item) { FocusItemNum(item); if (Selected is >= 0 and var i && parents[i]) Set(!open[i]); }

    public override void HandleEvent(ref TEvent ev)
    {
        if (ev.What == Events.evKeyDown)
        {
            ushort key = ev.keyDown.keyCode;
            char typed = (char)ev.keyDown.charScan.charCode;
            if (key is Keys.kbRight or Keys.kbLeft || typed is '+' or '-') { ClearEvent(ref ev); Set(key == Keys.kbRight || typed == '+'); return; }
            if (key == Keys.kbEnter) { ClearEvent(ref ev); SelectItem(focused); return; }
        }
        base.HandleEvent(ref ev);
    }
}
