namespace TSharpWorkbench.Testing;

/// <summary>A read-only question about the live user interface (<see cref="Protocol.Operations.SemanticTree"/>). Every question is
/// answered from a new capture; none of them changes the application.</summary>
/// <param name="Target">Asks what this selector finds, and whether that is the element named by <paramref name="Capture"/> and
/// <paramref name="Node"/>. Null: asks for the tree.</param>
/// <param name="Capture">The tree <paramref name="Node"/> belongs to, which must be the last one that was sent; 0 for none.</param>
/// <param name="Node">Place of an element in that tree. With a tree, its place in the new one is told if it is known to be the same.</param>
public sealed record SemanticQuery(SemanticSelector? Target = null, long Capture = 0, int Node = -1)
{
    internal static string? Problem(SemanticQuery q) =>
        q.Capture < 0 || q.Node < -1 || q.Node >= SemanticTree.MaximumNodes || (q.Capture == 0) != (q.Node == -1) ? "malformed query"
        : q.Target is null ? null
        : q.Capture == 0 ? "a selector is checked against an element"
        : SemanticSteps.Problem(q.Target);
}

/// <summary>The answer to a <see cref="SemanticQuery"/>.</summary>
/// <param name="Capture">Number of the tree that <see cref="SemanticQuery.Node"/> refers to from now on.</param>
/// <param name="Nodes">The elements, each after its parent, in the order of the application; null for the answer about a selector.</param>
/// <param name="Incomplete">Elements were left out because a limit was reached, or because a control did not tell all of them.</param>
/// <param name="Node">For a tree: the element of the question in it, or -1 when it is gone or cannot be told from others.</param>
/// <param name="Outcome">For a selector: found, notFound, ambiguous or incomplete, as a step would report it.</param>
/// <param name="Same">For a selector: it finds the element of the question.</param>
/// <param name="Present">For a selector: the element of the question is still there and is known to be the same.</param>
public sealed record SemanticTree(long Capture, SemanticTreeNode[]? Nodes = null, bool Incomplete = false, int Node = -1,
    string? Outcome = null, bool Same = false, bool Present = false)
{
    /// <summary>Advertised beside <see cref="SemanticSteps.Feature"/>; an application prepared earlier runs semantic steps without it.</summary>
    public const string Feature = "semantic-tree/1";
    public const int MaximumNodes = 4000, MaximumText = 256;
    /// <summary>What a tree may take of <see cref="Protocol.MaximumBytes"/>, by a cautious estimate.</summary>
    internal const int MaximumEstimate = 3_500_000;

    /// <summary>The answer if it is one to this question; the target is not trusted.</summary>
    internal static SemanticTree Checked(SemanticQuery query, SemanticTree? answer)
    {
        bool sound = answer is { Capture: > 0 } && (query.Target is null ? Sound(answer) : answer.Nodes is null && answer.Capture == query.Capture
            && SemanticSteps.ExpectOutcomes.Contains(answer.Outcome) && (!answer.Same || answer is { Present: true, Outcome: SemanticSteps.Found }));
        return sound ? answer! : throw new IOException("Malformed semantic tree.");
    }

    private static bool Sound(SemanticTree tree)
    {
        if (tree.Nodes is not { Length: > 0 and <= MaximumNodes } nodes || tree.Node < -1 || tree.Node >= nodes.Length) return false;
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i] is not { } n || (i == 0 ? n.Parent != -1 : n.Parent < 0 || n.Parent >= i) || !SemanticSteps.Roles.Contains(n.Role)
                || n.Type is null || n.States is null || n.States.Any(s => !SemanticSteps.States.Contains(s)) || n.Actions is null || n.Actions.Any(a => !SemanticSteps.Actions.Contains(a))
                || !SemanticTreeNode.Values.Contains(n.Value) || !SemanticTreeNode.Identities.Contains(n.Identity)
                || new[] { n.Name, n.Text, n.Type, n.Key }.Any(t => t?.Length > MaximumText)) return false;
        return true;
    }
}

/// <summary>One element of the user interface: a control, or an item of one.</summary>
/// <param name="Parent">Place of the parent in the tree, -1 for the first.</param>
/// <param name="Name">The name the application assigned.</param>
/// <param name="Text">The displayed name.</param>
/// <param name="TextCut">The end of <paramref name="Text"/> is missing, so it does not find the element.</param>
/// <param name="Key">The application's key of an item; never of a control that holds a secret.</param>
/// <param name="Value">Whether the element has a value: <c>available</c>, <c>none</c> or <c>secret</c>. The value itself is not told.</param>
/// <param name="Identity">How an item is known: <c>exact</c>, <c>checked</c> or <c>positional</c>; <c>control</c> for a control.</param>
/// <param name="Blocked">A modal view runs and the element is outside it.</param>
/// <param name="Partial">Elements below this one were left out.</param>
/// <param name="View">Number of a control, the same as long as it lives; null for an item. It has no meaning in another session.</param>
public sealed record SemanticTreeNode(int Parent, string Role, string? Name, string? Text, bool TextCut, string Type, string? Key, string[] States,
    string[] Actions, string Value, string Identity, bool Blocked, bool Partial, CellRect? Bounds, long? Items, long? View)
{
    public const string Available = "available", None = "none", Secret = "secret", Control = "control", Exact = "exact";
    public static readonly string[] Values = [Available, None, Secret], Identities = [Control, Exact, "checked", "positional"];
}
