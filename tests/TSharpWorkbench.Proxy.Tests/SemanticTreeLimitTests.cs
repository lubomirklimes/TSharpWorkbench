#if TSV_AUTOMATION
#pragma warning disable TSVAUTO001 // the automation API of the framework is still in preview
using System.Text.Json;
using TSharpVision;
using TSharpVision.Automation;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Proxy.Tests;

/// <summary>What is left out of a semantic tree before it is sent: secrets, and what is over a limit. The views are real, there is no process.</summary>
public sealed class SemanticTreeLimitTests : IDisposable
{
    private const string Sentinel = "amber lantern 73";
    private readonly IDriver? oldDriver = TDisplay.driver;
    private readonly ScreenBuffer? oldBuffer = TScreen.ScreenBuffer;
    private readonly App app;
    private readonly TWindow window = new(new TRect(0, 0, 60, 20), "Main", 1);

    private sealed class App : TApplication;

    // Shows its secret in the one place a provider should not: the names and keys of items.
    private sealed class Vault(TRect bounds) : TView(bounds);
    private sealed class VaultProvider : AutomationProvider
    {
        public override void Describe(TView view, AutomationNodeBuilder node)
        {
            node.Role = AutomationRole.Custom; node.States |= AutomationStates.Password;
            node.AddItem("0", AutomationRole.ListItem, Sentinel);
        }
        public override string? GetDataKey(TView view, string item) => Sentinel;
    }

    public SemanticTreeLimitTests()
    {
        TDisplay.driver = null; TEventQueue.Resume(); TEventQueue.ClearPosted(); TEventQueue.ClaimUiThread();
        var driver = new NullDriver(80, 25); driver.Initialize(); TDisplay.driver = driver;
        app = new App(); app.DeskTop!.Insert(window);
    }
    public void Dispose()
    {
        app.ShutDown(); app.Dispose(); TDisplay.driver?.Shutdown();
        TDisplay.driver = oldDriver; TScreen.ScreenBuffer = oldBuffer; TEventQueue.ClearPosted();
    }

    private (SemanticTreeNode[] Nodes, bool Incomplete) Look(Action<TAutomation>? with = null)
    {
        var automation = new TAutomation(app); with?.Invoke(automation);
        var ui = automation.Capture(); var (nodes, sent, cut) = SemanticAdapter.Tell(ui);
        Assert.Equal(nodes.Length, sent.Length);
        // Whatever is left out, the controller accepts the answer, and it fits into a message.
        var answer = new SemanticTree(1, nodes, cut || ui.IsTruncated);
        Assert.Same(answer, SemanticTree.Checked(new(), answer));
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(answer).Length < Protocol.MaximumBytes);
        return (nodes, answer.Incomplete);
    }

    // A real list box: the total is the control's, the texts are those it lists.
    [Fact]
    public void ItemsOfARealListAreCheckedAgainstWhatItLists()
    {
        var bar = new TScrollBar(new TRect(40, 2, 41, 7)); window.Insert(bar);
        var list = new TListBox(new TRect(2, 2, 40, 7), 1, bar); list.SetAutomationName("list"); window.Insert(list);
        void Fill(int n) { var c = new TStringCollection(); for (int i = 0; i < n; i++) c.Insert($"item {i:00}"); list.NewList(c); }
        List<string> Wrong(SemanticItems wanted) => SemanticAdapter.Items(new TAutomation(app).Capture().Root.DescendantsAndSelf().Single(n => n.AssignedName == "list"), wanted, out _);

        Fill(4); list.FocusItem(2);
        Assert.Empty(Wrong(new(4, "all", 4, [new("item 03", 1), new("item 04", 0)], ["item 00", "item 01"], "item 02", 2)));
        Assert.Contains("instead of 5", Assert.Single(Wrong(new(Count: 5))));
        Fill(20);
        Assert.Empty(Wrong(new(20, "visible", 5, [new("item 09", 0)], ["item 03", "item 04"])));
        Assert.Contains("lists 5 of 20", Assert.Single(Wrong(new(Scope: "all", Occurrences: [new("item 09", 1)]))));
        list.FocusItem(19);
        Assert.Empty(Wrong(new(20, "visible", 5, [new("item 00", 0)], ["item 15", "item 16", "item 17", "item 18", "item 19"], "item 19", 19)));
        Fill(0);
        Assert.Empty(Wrong(new(0, "all", 0)));
        var text = new TStaticText(new TRect(2, 10, 20, 11), "x"); text.SetAutomationName("text"); window.Insert(text);
        Assert.Contains("has no items", Assert.Single(SemanticAdapter.Items(new TAutomation(app).Capture().Root.DescendantsAndSelf().Single(n => n.AssignedName == "text"), new(Count: 0), out _)));
    }

    [Fact]
    public void SecretsAreNotTold()
    {
        var password = new TInputLine(new TRect(2, 2, 30, 3), 40) { PasswordChar = '*' };
        password.SetAutomationName("password"); password.SetData(Sentinel); window.Insert(password);
        var vault = new Vault(new TRect(2, 4, 30, 5)); vault.SetAutomationName("vault"); window.Insert(vault);
        var (nodes, _) = Look(a => a.Register<Vault>(new VaultProvider()));
        Assert.DoesNotContain(Sentinel, JsonSerializer.Serialize(nodes));
        Assert.Equal(SemanticTreeNode.Secret, nodes.Single(n => n.Name == "password").Value);
        Assert.Contains("password", nodes.Single(n => n.Name == "password").States);
        Assert.Equal(SemanticTreeNode.Secret, nodes.Single(n => n.Name == "vault").Value);
    }

    [Fact]
    public void MoreElementsThanTheLimitAreLeftOutAndSaidSo()
    {
        for (int i = 0; i < SemanticTree.MaximumNodes + 50; i++) window.Insert(new TView(new TRect(1, 1, 2, 2)));
        var (nodes, incomplete) = Look();
        Assert.True(incomplete); Assert.Equal(SemanticTree.MaximumNodes, nodes.Length);
        Assert.True(nodes.Single(n => n.Role == "Window").Partial); Assert.False(nodes[0].Partial);
    }

    [Fact]
    public void LongTextsAreCutAndTheWholeStaysWithinAMessage()
    {
        // The worst text for JSON: every character is escaped. A pair of surrogates stands at the limit.
        string text = new string('\u0001', SemanticTree.MaximumText - 1) + "\U0001F600" + new string('\u0001', 40);
        for (int i = 0; i < 2500; i++) window.Insert(new TStaticText(new TRect(1, 1, 50, 2), text));
        var (nodes, incomplete) = Look();
        Assert.True(incomplete);
        var cut = nodes.Where(n => n.TextCut).ToArray();
        Assert.NotEmpty(cut); Assert.All(cut, n => { Assert.InRange(n.Text!.Length, 1, SemanticTree.MaximumText); Assert.False(char.IsHighSurrogate(n.Text[^1])); });
    }
}
#endif
