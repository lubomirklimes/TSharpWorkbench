using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpVision;

/// <summary>
/// One property with a fixed vocabulary as a drop-down list. A property that is not in the document shows what the runtime
/// assumes, and stays out of it until something else is chosen; a value the vocabulary does not have is listed as it is.
/// </summary>
internal sealed class ChoiceField
{
    private readonly string key;
    private readonly string[] vocabulary;
    private readonly string? absent, none;
    private readonly List<string?> values = [];
    private int initial = -1;
    private bool present;
    private JsonNode? original;

    internal TComboBox Combo { get; }
    /// <summary>The chosen value; null for the item that leaves the property out, or when nothing is chosen yet.</summary>
    internal string? Value => Combo.SelectedIndex < 0 ? null : values[Combo.SelectedIndex];

    /// <param name="absent">What a missing property means; null when it has no default.</param>
    /// <param name="none">Label of an item that leaves the property out; null when there is none.</param>
    internal ChoiceField(TRect bounds, string key, string[] vocabulary, string? absent = null, string? none = null)
    {
        this.key = key; this.vocabulary = vocabulary; this.absent = absent; this.none = none;
        Combo = new TComboBox(bounds, []);
    }

    internal ChoiceField Load(JsonObject source)
    {
        values.Clear(); values.AddRange(vocabulary);
        var labels = values.Select(v => v == absent ? v + " (default)" : v!).ToList();
        if (none is not null) { values.Insert(0, null); labels.Insert(0, none); }
        present = source.TryGetPropertyValue(key, out var node);
        original = node?.DeepClone();
        if (present)
        {
            string? text = node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
            initial = text is null ? -1 : values.IndexOf(text);
            if (initial < 0) { initial = values.Count; values.Add(text ?? node?.ToJsonString() ?? "null"); labels.Add("? " + values[^1]); }
        }
        else initial = none is not null ? 0 : absent is null ? -1 : values.IndexOf(absent);
        Combo.SetItems(labels);
        Combo.SelectedIndex = initial;
        return this;
    }

    /// <summary>Writes the choice; the one that was loaded stays spelled, or missing, as it was.</summary>
    internal void Write(JsonObject target)
    {
        if (Combo.SelectedIndex != initial) { if (Value is { } value) target[key] = value; else target.Remove(key); }
        else if (!present) target.Remove(key);
        else if (!target.ContainsKey(key) || !JsonNode.DeepEquals(target[key], original)) target[key] = original?.DeepClone();
    }
}
