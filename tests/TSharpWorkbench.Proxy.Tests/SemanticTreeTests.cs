using System.Diagnostics;
using System.Text.Json;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Proxy.Tests;

/// <summary>The read-only look at a live application (<see cref="Protocol.Operations.SemanticTree"/>) in the prepared diagnostics/SemanticTarget.</summary>
[Trait("Category", "Semantic")]
public sealed class SemanticTreeTests
{
    private sealed class SemanticFact : FactAttribute
    {
        public SemanticFact() { if (Target is null) Skip = "Set TSWB_SEMANTIC_TARGET to a prepared SemanticTarget.exe built with TSharpVision 2.0 (docs/build.md)."; }
    }
    private static string? Target => Environment.GetEnvironmentVariable("TSWB_SEMANTIC_TARGET");
    private const string Sentinel = "amber lantern 73";

    private static async Task With(Func<TargetSession, Task> body, bool start = true)
    {
        await using var session = new TargetSession(Target!, null, "80x25", default, 5000, 60, "NullDriver", true);
        var hello = await session.ConnectAsync();
        Assert.Contains(SemanticSteps.Feature, hello.Capabilities!.Semantic); Assert.Contains(SemanticTree.Feature, hello.Capabilities.Semantic);
        if (start) await session.SendAsync(Protocol.Operations.Start, Protocol.States.Started);
        await body(session);
    }
    private static async Task<SemanticTree> Ask(TargetSession s, SemanticQuery? query = null)
    {
        query ??= new();
        return SemanticTree.Checked(query, (await s.SendAsync(Protocol.Operations.SemanticTree, Protocol.States.Inspected, query: query)).Tree);
    }
    private static async Task<string> Perform(TargetSession s, SemanticSelector target, string action = "invoke", string? text = null, string completion = SemanticSteps.Settled)
    {
        var step = new SemanticStep(SemanticSteps.Perform, target, action, text, SemanticSteps.Success, Completion: completion);
        return (await s.SendAsync(Protocol.Operations.Semantic, Protocol.States.Observed, semantic: step)).Semantic!.Outcome;
    }
    private static int At(SemanticTree tree, Func<SemanticTreeNode, bool> which) => Assert.Single(Enumerable.Range(0, tree.Nodes!.Length), i => which(tree.Nodes[i]));
    private static SemanticTreeNode Named(SemanticTree tree, string name) => tree.Nodes![At(tree, n => n.Name == name)];

    [SemanticFact]
    public Task TheTreeTellsWhatASelectorCanUse() => With(async s =>
    {
        var tree = await Ask(s);
        Assert.False(tree.Incomplete); Assert.Equal(1, tree.Capture); Assert.Equal("Application", tree.Nodes![0].Role);
        var main = Named(tree, "main"); Assert.Equal(("Window", "Orders"), (main.Role, main.Text)); Assert.NotNull(main.Bounds); Assert.Equal(main.View, tree.Nodes[Named(tree, "customer").Parent].View);
        Assert.DoesNotContain("enabled", Named(tree, "archive").States); Assert.Contains("setText", Named(tree, "customer").Actions); Assert.Equal(SemanticTreeNode.Control, Named(tree, "customer").Identity);
        Assert.Equal(2, tree.Nodes.Count(n => n is { Role: "Button", Text: "Same", Name: null }));
        var beta = tree.Nodes[At(tree, n => n.Text == "Beta")]; Assert.Equal("orders", tree.Nodes[beta.Parent].Name); Assert.Null(beta.Key); Assert.NotEqual(SemanticTreeNode.Exact, beta.Identity);
        var high = tree.Nodes[At(tree, n => n.Text == "Mark high")]; Assert.Equal(("high", SemanticTreeNode.Exact), (high.Key, high.Identity)); Assert.Null(high.View);
        // A provider the application keeps to itself is not used, and the control says that it is not known.
        Assert.Equal("Unknown", Named(tree, "private-gauge").Role);
        Assert.All(tree.Nodes, n => Assert.False(n.Blocked));
    });

    [SemanticFact]
    public Task ASelectorIsProvenForOneElement() => With(async s =>
    {
        var tree = await Ask(s);
        int customer = At(tree, n => n.Name == "customer"), high = At(tree, n => n.Text == "Mark high"), same = Array.FindIndex(tree.Nodes!, n => n.Text == "Same");
        async Task<(string?, bool, bool)> Check(SemanticSelector selector, int node) { var a = await Ask(s, new(selector, tree.Capture, node)); Assert.Null(a.Nodes); return (a.Outcome, a.Same, a.Present); }
        Assert.Equal(("found", true, true), await Check(new("customer"), customer));
        Assert.Equal(("found", false, true), await Check(new("note"), customer));
        Assert.Equal(("notFound", false, true), await Check(new("customers"), customer));
        Assert.Equal(("ambiguous", false, true), await Check(new(Role: "Button", Text: "Same"), same));
        Assert.Equal(("found", true, true), await Check(new(Key: "high", Within: new("gauge")), high));
        Assert.Equal(("found", false, true), await Check(new(Key: "low", Within: new("gauge")), high));
        // Its key changes with every look: it cannot be known again.
        Assert.False((await Check(new(Text: "Mark drifting"), At(tree, n => n.Text == "Mark drifting"))).Item3);
        // The same question gives the same answer, however often.
        Assert.Equal(("found", true, true), await Check(new("customer"), customer));
        Assert.Equal((await Ask(s, new(null, tree.Capture, customer))).Node, customer);
    });

    [SemanticFact]
    public Task AnOpenDialogBlocksTheRestAndTakesItsElementsWithIt() => With(async s =>
    {
        var before = await Ask(s);
        int customer = At(before, n => n.Name == "customer");
        Assert.Equal("success", await Perform(s, new("details"), completion: SemanticSteps.Accepted));
        var open = await Ask(s, new(null, before.Capture, customer));
        Assert.Equal("customer", open.Nodes![open.Node].Name); Assert.True(open.Nodes[open.Node].Blocked);
        var dialog = Named(open, "details-dialog"); Assert.Contains("modal", dialog.States); Assert.False(dialog.Blocked); Assert.False(Named(open, "quantity").Blocked); Assert.False(open.Nodes[0].Blocked);
        int quantity = At(open, n => n.Name == "quantity");
        Assert.Equal("success", await Perform(s, new("cancel", Within: new("details-dialog"))));
        var gone = await Ask(s, new(new("quantity"), open.Capture, quantity));
        Assert.Equal(("notFound", false, false), (gone.Outcome, gone.Same, gone.Present));
        Assert.Equal(-1, (await Ask(s, new(null, open.Capture, quantity))).Node);
        // Opened again it is another dialog, though everything about it reads the same.
        var closed = await Ask(s); Assert.Equal("success", await Perform(s, new("details"), completion: SemanticSteps.Accepted));
        var again = await Ask(s, new(null, closed.Capture, 0)); Assert.NotEqual(open.Nodes[quantity].View, Named(again, "quantity").View);
        Assert.Equal("success", await Perform(s, new("cancel", Within: new("details-dialog"))));
    });

    [SemanticFact]
    public Task LookingChangesNothing() => With(async s =>
    {
        string Told(SemanticTree t) => JsonSerializer.Serialize(t.Nodes!.Select(n => n with { Key = null }));
        string first = Told(await Ask(s));
        string screen = (await Capture(s, "one"));
        for (int round = 0; round < 3; round++)
        {
            var tree = await Ask(s); Assert.Equal(first, Told(tree));
            for (int i = 0; i < tree.Nodes!.Length; i += 5) await Ask(s, new(new(Role: tree.Nodes[i].Role), tree.Capture, i));
        }
        Assert.Equal(screen, await Capture(s, "two"));
    });
    private static async Task<string> Capture(TargetSession s, string id) => JsonSerializer.Serialize((await s.SendAsync(Protocol.Operations.Checkpoint, Protocol.States.Captured, id)).Capture!.Cells);

    [SemanticFact]
    public Task WhatWasEnteredIsNotTold() => With(async s =>
    {
        foreach (string field in new[] { "note", "customer" }) Assert.Equal("success", await Perform(s, new(field), "setText", Sentinel));
        var reply = await s.SendAsync(Protocol.Operations.SemanticTree, Protocol.States.Inspected, query: new());
        Assert.DoesNotContain(Sentinel, JsonSerializer.Serialize(reply));
        Assert.Equal(SemanticTreeNode.Available, Named(reply.Tree!, "note").Value);
        // Nor can the text be asked for by a selector: it is no name of the field.
        var asked = await Ask(s, new(new(Text: Sentinel), reply.Tree!.Capture, At(reply.Tree, n => n.Name == "note")));
        Assert.Equal("notFound", asked.Outcome); Assert.DoesNotContain(Sentinel, JsonSerializer.Serialize(asked));
    });

    [SemanticFact]
    public Task AQuestionAboutAForgottenTreeIsRefusedAndTheSessionGoesOn() => With(async s =>
    {
        async Task Refused(SemanticQuery? q) => Assert.StartsWith("Unsupported operation", (await Assert.ThrowsAsync<IOException>(() => s.SendAsync(Protocol.Operations.SemanticTree, Protocol.States.Inspected, query: q))).Message);
        var old = await Ask(s); await Ask(s);
        await Refused(new(null, old.Capture, 1)); await Refused(new(null, 99, 1)); await Refused(new(null, 2, SemanticTree.MaximumNodes - 1)); await Refused(null);
        Assert.Equal(3, (await Ask(s)).Capture);
        // What is no question at all is refused like any other malformed request, and ends the session.
        Assert.Contains("request identity", (await Assert.ThrowsAsync<IOException>(() => s.SendAsync(Protocol.Operations.SemanticTree, Protocol.States.Inspected, query: new(new(Role: "Robot"), 3, 1)))).Message);
    });

    [SemanticFact]
    public Task BeforeTheStartThereIsNothingToSee() => With(async s =>
    {
        Assert.StartsWith("Unsupported operation", (await Assert.ThrowsAsync<IOException>(() => Ask(s))).Message);
        await s.SendAsync(Protocol.Operations.Start, Protocol.States.Started); Assert.Equal(1, (await Ask(s)).Capture);
    }, start: false);

    [SemanticFact]
    public Task ABusyApplicationIsReportedInTimeAndLeftAlone() => With(async s =>
    {
        // The application posts to itself without end; what is on the screen can still be read, and the look does not wait for it to settle.
        await Assert.ThrowsAnyAsync<Exception>(() => Perform(s, new("busy")));
        var clock = Stopwatch.StartNew();
        try { await Ask(s); } catch (Exception ex) when (ex is IOException or TimeoutException) { }
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(8), clock.Elapsed.ToString());
    });
}
