using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpWorkbench.Testing;

/// <summary>What is wrong with a perform or expect step, and with which of its properties. The rules are the runtime's
/// (<see cref="SemanticSteps"/>); only the JSON types, which the runtime reports without a location, are looked at here.</summary>
internal static class SemanticStepRules
{
    internal static readonly string[] SelectorFields = ["name", "role", "text", "type", "key", "within"];
    /// <summary>The longest wait a run accepts with the operation timeout every run started here uses (10 s, less one second).</summary>
    internal const int DefaultLongestWait = 9000;

    /// <summary>Problems with the path below the step, such as <c>target.within.role</c>; an empty path means the whole step.
    /// Properties of the step itself that are not in the schema are left to the caller, which reports them for every kind.</summary>
    internal static List<(string Path, string Message)> Problems(JsonObject step, string kind)
    {
        var found = new List<(string, string)>();
        var known = new JsonObject();
        var fields = ScenarioSchemaV1.StepFields(kind);
        foreach (var (key, node) in step)
        {
            if (!fields.Contains(key)) continue;
            string? wrong = key switch
            {
                "target" => null,
                "items" => ItemsProblem(node),
                "states" => node is JsonArray list && list.All(x => Kind(x) == JsonValueKind.String) ? null : "'states' must be a list of names.",
                "timeoutMilliseconds" => node is JsonValue n && Kind(n) == JsonValueKind.Number && n.TryGetValue(out int _) ? null : "'timeoutMilliseconds' must be a whole number.",
                _ => Kind(node) == JsonValueKind.String ? null : $"'{key}' must be text."
            };
            if (wrong is not null) found.Add((key, wrong));
            known[key] = key == "target" ? Selector(node, "target", found) : node?.DeepClone();
        }
        if (found.Any(p => !p.Item2.EndsWith(NotAField, StringComparison.Ordinal))) return found;
        if (SemanticSteps.Problem(ExternalScenarios.ReadSemantic(JsonSerializer.SerializeToElement(known), kind), out string field) is { } problem) found.Add((field, problem));
        return found;
    }

    /// <summary>What is wrong with the 'items' of an expect step, or null.</summary>
    internal static string? ItemsProblem(JsonNode? node)
    {
        try { return SemanticItemRules.Problem(ExternalScenarios.ReadItems(JsonSerializer.SerializeToElement(node)), "items", out _); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException) { return ex is ArgumentException ? ex.Message : "'items' has a value of the wrong type."; }
    }

    internal const string NotAField = "is not a selector property.";

    // A copy with the known properties only; whatever has the wrong JSON type is reported.
    private static JsonNode? Selector(JsonNode? node, string at, List<(string, string)> found)
    {
        if (node is not JsonObject o) { found.Add((at, "A selector is an object with name, role, text, type, key or within.")); return null; }
        var copy = new JsonObject();
        foreach (var (key, value) in o)
        {
            if (!SelectorFields.Contains(key)) { found.Add((at + "." + key, $"'{key}' {NotAField}")); continue; }
            if (key == "within") { copy[key] = Selector(value, at + ".within", found); continue; }
            if (Kind(value) != JsonValueKind.String) found.Add((at + "." + key, $"'{key}' must be text."));
            copy[key] = value?.DeepClone();
        }
        return copy;
    }

    private static JsonValueKind Kind(JsonNode? node) => node?.GetValueKind() ?? JsonValueKind.Null;
}

/// <summary>Semantic steps in words, for the lists and dialogs of the editor.</summary>
internal static class SemanticText
{
    /// <summary>One selector without its scope: <c>Button, text "OK"</c>.</summary>
    internal static string Level(JsonObject selector)
    {
        var parts = new List<string>();
        void Add(string key, string prefix, bool quoted = true)
        {
            if (!selector.TryGetPropertyValue(key, out var node)) return;
            string value = EditorDialog.Text(node) ?? "?";
            parts.Add(prefix + (quoted ? "\"" + value + "\"" : value));
        }
        Add("role", "", false); Add("name", "name "); Add("text", "text "); Add("type", "type ", false); Add("key", "key ");
        return parts.Count == 0 ? "(nothing given yet)" : string.Join(", ", parts).ReplaceLineEndings(" ");
    }
    /// <summary>The selectors from the target outwards.</summary>
    internal static List<JsonObject> Chain(JsonNode? target)
    {
        var chain = new List<JsonObject>();
        for (var at = target as JsonObject; at is not null; at = at["within"] as JsonObject) chain.Add(at);
        return chain;
    }
    internal static string Target(JsonNode? target) =>
        target is JsonObject ? string.Join("  within  ", Chain(target).Select(Level)) : "(not readable: " + (target?.ToJsonString() ?? "null") + ")";

    /// <summary>The fields of a step for the editor's detail pane. Entered text is counted, not shown.</summary>
    internal static IEnumerable<(string Label, string Value)> Fields(ScenarioDocumentStep step)
    {
        foreach (string field in ScenarioSchemaV1.StepFields(step.Kind).Where(step.Has))
        {
            var node = step.Node(field);
            if (field == "target" && node is JsonObject)
            {
                int level = 0;
                foreach (var selector in Chain(node)) yield return (level++ == 0 ? "target" : "  within", Level(selector));
            }
            else if (field == "states" && node is JsonArray states) yield return (field, string.Join(", ", states.Select(EditorDialog.Text)));
            else if (field == "items") yield return (field, Items(node));
            else if (field == "timeoutMilliseconds") yield return ("wait up to", EditorDialog.Text(node) + " ms");
            else if (field == "text") yield return (field, Entered(EditorDialog.Text(node) ?? ""));
            else yield return (field, EditorDialog.Text(node) is { Length: > 0 } text ? text : node is null ? "null" : "(empty)");
        }
    }
    /// <summary>What is required of the items: <c>20 in total; among all: 3, 1 x "Berlin"</c>.</summary>
    internal static string Items(JsonNode? node)
    {
        if (SemanticStepRules.ItemsProblem(node) is { } problem) return "(not valid: " + problem + ")";
        var s = ExternalScenarios.ReadItems(JsonSerializer.SerializeToElement(node));
        var parts = new List<string>();
        if (s.Count is { } count) parts.Add(count + " in total");
        if (s.Scope is { } scope)
        {
            var among = new List<string>();
            if (s.Listed is { } listed) among.Add(listed.ToString());
            among.AddRange((s.Occurrences ?? []).Select(o => $"{o.Times} x \"{o.Text}\""));
            if (s.Sequence is { } sequence) among.Add("sequence " + string.Join(", ", sequence.Select(t => "\"" + t + "\"")));
            parts.Add((scope == SemanticItemRules.All ? "among all: " : "in sight: ") + string.Join(", ", among));
        }
        if (s.Focused is not null || s.FocusedIndex is not null) parts.Add("current" + (s.Focused is { } f ? " \"" + f + "\"" : "") + (s.FocusedIndex is { } at ? " at " + at : ""));
        if (s.Selected is { } selected) parts.Add("selected \"" + selected + "\"");
        return string.Join("; ", parts);
    }
    private static string Entered(string text) => text.Length == 0 ? "(empty: clears the field)" : $"{text.Length} character{(text.Length == 1 ? "" : "s")}, not shown here";
}
