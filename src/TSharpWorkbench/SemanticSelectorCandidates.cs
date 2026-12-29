using System.Text.Json.Nodes;
using TSharpWorkbench.Testing;

/// <summary>
/// Selectors that may find one element of a tree, the most lasting first: the assigned name, then the key of an item inside its
/// control, then what is displayed and the kind of the element inside the nearest named or titled place. They are proposals only: whether
/// one finds the element is decided by the target. An element that nothing tells apart has none that will be accepted.
/// </summary>
internal static class SemanticSelectorCandidates
{
    internal const int Maximum = 16;

    internal static IReadOnlyList<SemanticSelector> For(IReadOnlyList<SemanticTreeNode> nodes, int index)
    {
        var found = new List<SemanticSelector>();
        foreach (var candidate in Ordered(nodes, index, 0))
        {
            if (found.Count == Maximum) break;
            if (!found.Contains(candidate) && SemanticSteps.Problem(candidate) is null) found.Add(candidate);
        }
        return found;
    }

    private static IEnumerable<SemanticSelector> Ordered(IReadOnlyList<SemanticTreeNode> nodes, int index, int depth)
    {
        var n = nodes[index];
        string? text = n.TextCut || string.IsNullOrWhiteSpace(n.Text) ? null : n.Text;
        if (n.View is null)
        {
            // An item: only inside its control.
            int owner = n.Parent;
            while (owner > 0 && nodes[owner].View is null) owner = nodes[owner].Parent;
            var scopes = owner < 0 ? [] : Ordered(nodes, owner, depth + 1).Take(3).ToArray();
            if (n.Key is not null) foreach (var scope in scopes) yield return new(Key: n.Key, Within: scope);
            if (text is not null) foreach (var scope in scopes) yield return new(Role: n.Role, Text: text, Within: scope);
            yield break;
        }
        var places = depth > 2 ? [] : Places(nodes, index).Take(2).ToArray();
        if (n.Name is not null)
        {
            yield return new(n.Name);
            foreach (var place in places) yield return new(n.Name, Within: place);
        }
        // What a text shows changes more often than where it stands.
        bool shown = n.Role is "Text" or "Unknown" or "Custom";
        SemanticSelector byKind = new(Role: n.Role), byText = new(Role: n.Role, Text: text), byType = new(Role: n.Role, Type: n.Type);
        SemanticSelector[] order = text is null ? [byKind, byType] : shown ? [byType, byText] : [byText, byText with { Type = n.Type }, byKind, byType];
        if (index == 0) { yield return byKind; yield break; }
        foreach (var selector in order)
        {
            foreach (var place in places) yield return selector with { Within = place };
            if (selector.Text is not null || places.Length == 0) yield return selector;
        }
    }

    // The named controls and the titled windows around the element, the nearest first.
    private static IEnumerable<SemanticSelector> Places(IReadOnlyList<SemanticTreeNode> nodes, int index)
    {
        for (int at = nodes[index].Parent; at > 0; at = nodes[at].Parent)
        {
            var n = nodes[at];
            if (n.View is null) continue;
            if (n.Name is not null) yield return new(n.Name);
            else if (n.Role is "Window" or "Dialog") yield return n.TextCut || string.IsNullOrWhiteSpace(n.Text) ? new(Role: n.Role, Type: n.Type) : new(Role: n.Role, Text: n.Text);
            else if (n.Role is "MenuBar" or "StatusLine" or "Menu") yield return new(Role: n.Role);
        }
    }

    internal static JsonObject ToJson(SemanticSelector s)
    {
        var o = new JsonObject();
        foreach (var (key, value) in new[] { ("name", s.Name), ("role", s.Role), ("text", s.Text), ("type", s.Type), ("key", s.Key) }) if (value is not null) o[key] = value;
        if (s.Within is { } scope) o["within"] = ToJson(scope);
        return o;
    }

    /// <summary>The selector of a document, or null when it is not a valid one.</summary>
    internal static SemanticSelector? FromJson(JsonObject o)
    {
        var step = new JsonObject { ["kind"] = SemanticSteps.Expect, ["target"] = o.DeepClone() };
        return SemanticStepRules.Problems(step, SemanticSteps.Expect).Count > 0 ? null
            : ExternalScenarios.ReadSemantic(System.Text.Json.JsonSerializer.SerializeToElement(step), SemanticSteps.Expect)?.Target;
    }
}
