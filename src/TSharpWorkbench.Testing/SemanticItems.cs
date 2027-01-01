namespace TSharpWorkbench.Testing;

/// <summary>How often an item with exactly this text is in the scope.</summary>
public sealed record SemanticOccurrence(string Text, int Times);

/// <summary>What an <c>expect</c> step requires of the items of a list, tree, table, combo box or group of boxes.</summary>
/// <remarks>Two different things can be counted, and the step has to say which. <see cref="Count"/> is the total that the control
/// itself reports. Everything else looks at single items, of which automation lists only some: <see cref="Scope"/> says whether all
/// items are meant (<see cref="SemanticItemRules.All"/>; not met while some are not listed) or those in sight
/// (<see cref="SemanticItemRules.Visible"/>; list boxes only). A total is never derived from the items in sight.</remarks>
/// <param name="Count">Total number of items the control reports.</param>
/// <param name="Scope">Which items <paramref name="Listed"/>, <paramref name="Occurrences"/> and <paramref name="Sequence"/> mean.</param>
/// <param name="Listed">Number of items in the scope.</param>
/// <param name="Occurrences">Exact texts and how often each is in the scope; 0 requires its absence.</param>
/// <param name="Sequence">Texts that follow one another without a gap, in this order, somewhere in the scope.</param>
/// <param name="Focused">Exact text of the current item (the one the control acts on; the control itself need not have the focus).</param>
/// <param name="FocusedIndex">Its position from 0; list and combo boxes only. It tells items with the same text apart.</param>
/// <param name="Selected">Exact text of an item that is marked as selected.</param>
public sealed record SemanticItems(int? Count = null, string? Scope = null, int? Listed = null, SemanticOccurrence[]? Occurrences = null,
    string[]? Sequence = null, string? Focused = null, int? FocusedIndex = null, string? Selected = null);

/// <summary>What was found, in numbers only: texts of an application can be private.</summary>
/// <param name="Complete">Whether the target listed every item the control reports.</param>
public sealed record SemanticItemsSeen(long? Count, int Listed, int? Visible, bool Complete, int? FocusedIndex);

/// <summary>One item as the target lists it.</summary>
internal sealed record SemanticItem(string? Text, int? Index, bool Current, bool Selected);

/// <summary>The rules of <see cref="SemanticItems"/>, apart from any user interface.</summary>
internal static class SemanticItemRules
{
    /// <summary>Advertised by a target that evaluates <see cref="SemanticStep.Items"/>; an older one would ignore it.</summary>
    internal const string Feature = "semantic-items/1";
    internal const string All = "all", Visible = "visible";
    internal static readonly string[] Scopes = [All, Visible];
    /// <summary>Automation cuts long list texts, at 120 characters or later. Shorter expected texts can therefore never be
    /// mistaken for the beginning of a longer one.</summary>
    internal const int MaximumText = 100;
    internal const int MaximumEntries = 32, MaximumCount = 1_000_000;

    internal static string? Problem(SemanticItems s, string at, out string field)
    {
        field = at;
        if (s == new SemanticItems()) return "'items' requires at least one of count, listed, occurrences, sequence, focused, focusedIndex or selected";
        static bool Bad(string? text) => string.IsNullOrEmpty(text) || text.Length > MaximumText || text.AsSpan().ContainsAny('\r', '\n');
        static bool Number(int? n) => n is null or >= 0 and <= MaximumCount;
        if (!Number(s.Count)) { field = at + ".count"; return $"count must be 0 to {MaximumCount}"; }
        if (!Number(s.Listed)) { field = at + ".listed"; return $"listed must be 0 to {MaximumCount}"; }
        if (!Number(s.FocusedIndex)) { field = at + ".focusedIndex"; return $"focusedIndex must be 0 to {MaximumCount}"; }
        if (s.Scope is not null && !Scopes.Contains(s.Scope)) { field = at + ".scope"; return "scope must be all or visible"; }
        bool scoped = s.Listed is not null || s.Occurrences is not null || s.Sequence is not null;
        if (scoped != s.Scope is not null)
        {
            field = at + ".scope";
            return scoped ? "listed, occurrences and sequence require 'scope': all items, or only the visible ones" : "'scope' belongs to listed, occurrences and sequence";
        }
        if (s.Occurrences is { } o && (o.Length is 0 or > MaximumEntries || o.Any(x => x is null || Bad(x.Text) || !Number(x.Times)) || o.Select(x => x.Text).Distinct(StringComparer.Ordinal).Count() != o.Length))
        { field = at + ".occurrences"; return $"occurrences: 1 to {MaximumEntries} different texts of 1 to {MaximumText} characters, each with times"; }
        if (s.Sequence is { } q && (q.Length is 0 or > MaximumEntries || q.Any(Bad)))
        { field = at + ".sequence"; return $"sequence: 1 to {MaximumEntries} texts of 1 to {MaximumText} characters"; }
        if (s.Focused is not null && Bad(s.Focused)) { field = at + ".focused"; return $"focused has 1 to {MaximumText} characters"; }
        if (s.Selected is not null && Bad(s.Selected)) { field = at + ".selected"; return $"selected has 1 to {MaximumText} characters"; }
        field = "";
        return null;
    }

    /// <summary>What does not hold; empty when all does. Messages have numbers and positions, never texts of the application.</summary>
    /// <param name="count">The total the control reports, or null.</param>
    /// <param name="items">The items the target lists, in their order.</param>
    /// <param name="truncated">Whether the target says that it left something out.</param>
    /// <param name="rows">Height of a list box in rows; null for every other control, of which nobody tells what is in sight.</param>
    internal static List<string> Check(SemanticItems wanted, long? count, IReadOnlyList<SemanticItem> items, bool truncated, int? rows, out SemanticItemsSeen seen)
    {
        var wrong = new List<string>();
        bool complete = !truncated && count == items.Count;
        SemanticItem[]? shown = rows is { } height ? InSight(items, height) : null;
        SemanticItem? current = items.FirstOrDefault(i => i.Current);
        seen = new(count, items.Count, shown?.Length, complete, current?.Index);

        if (wanted.Count is { } total && count != total) wrong.Add(count is null ? "the control does not report how many items it has" : $"it has {count} items instead of {total}");
        if (wanted.Scope is { } scope)
        {
            IReadOnlyList<SemanticItem>? among = scope == All ? complete ? items : null : shown;
            if (among is null)
                wrong.Add(scope == All ? $"incomplete: the target lists {items.Count} of {count?.ToString() ?? "an unknown number of"} items, which proves nothing about all of them"
                    : rows is null ? "incomplete: what is in sight is known for list boxes only" : "incomplete: whether the current item at the edge is in sight is not known");
            else Among(wanted, among, scope == All ? "" : " in sight", wrong);
        }
        if (wanted.Focused is { } text && current?.Text != text) wrong.Add(current is null ? "no current item is listed" : "another item is the current one" + (current.Index is { } at ? $" (position {at})" : ""));
        if (wanted.FocusedIndex is { } index && current?.Index != index)
            wrong.Add(current is null ? "no current item is listed" : current.Index is null ? "this control has no positions" : $"the current item is at position {current.Index} instead of {index}");
        if (wanted.Selected is { } selected && !items.Any(i => i.Selected && i.Text == selected))
            wrong.Add((complete ? "" : "incomplete: not all items are listed; among those that are, ") + "no item with this text is selected");
        return wrong;
    }

    private static void Among(SemanticItems wanted, IReadOnlyList<SemanticItem> items, string where, List<string> wrong)
    {
        if (wanted.Listed is { } listed && items.Count != listed) wrong.Add($"{items.Count} items{where} instead of {listed}");
        int place = 0;
        foreach (var o in wanted.Occurrences ?? [])
        {
            place++;
            int times = items.Count(i => i.Text == o.Text);
            if (times != o.Times) wrong.Add($"text {place} of occurrences is there {times} times{where} instead of {o.Times}");
        }
        if (wanted.Sequence is not { } sequence) return;
        int best = 0;
        for (int start = 0; start < items.Count && best < sequence.Length; start++)
        {
            int n = 0;
            while (n < sequence.Length && start + n < items.Count && items[start + n].Text == sequence[n]) n++;
            best = Math.Max(best, n);
        }
        if (best < sequence.Length) wrong.Add($"the sequence does not occur{where}; at most its first {best} of {sequence.Length} texts follow one another");
    }

    // A list box lists the rows in sight and, wherever it is, the current item. That one is not in sight when there is a gap between it
    // and the rest. Without a gap it shows when there is one item more than whole columns hold; then nobody can tell. Null in that case.
    private static SemanticItem[]? InSight(IReadOnlyList<SemanticItem> items, int rows)
    {
        if (items.Count < 2) return [.. items];
        bool Gap(int a, int b) => items[a].Index is { } x && items[b].Index is { } y && y - x > 1;
        int last = items.Count - 1;
        if (items[0].Current && Gap(0, 1)) return [.. items.Skip(1)];
        if (items[last].Current && Gap(last - 1, last)) return [.. items.Take(last)];
        bool oneMore = rows > 0 && items.Count > rows && (rows == 1 || items.Count % rows == 1);
        return oneMore && (items[0].Current || items[last].Current) ? null : [.. items];
    }
}
