using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpVision;
using TSharpVision.Constants;
using TSharpWorkbench.Testing;
using Xunit;
using static TSharpWorkbench.Tests.Core.ProjectInformationUxTests;

namespace TSharpWorkbench.Tests.Core;

/// <summary>The "items" of an expect step and the assertion screen-not-contains: what documents may say, and when it holds.</summary>
public sealed class SemanticItemsTests
{
    private const string Head = """{"schema":"tsharpworkbench.scenario","version":1,"id":"s/x","title":"t","description":"d","backend":"proxy-logical","expectedOutcome":"passed","steps":[""";
    private static ScenarioDescriptor Load(string step) => ExternalScenarios.LoadFromBytes(Path.Combine(Path.GetTempPath(), "items.json"),
        Encoding.UTF8.GetBytes(Head + step + """,{"kind":"checkpoint","id":"end"}]}""")).Scenario;
    private static string Step(string items) => """{"kind":"expect","target":{"name":"list"},"items":""" + items + "}";

    [Theory]
    [InlineData("""{"count":0}""", "0 in total")]
    [InlineData("""{"count":20,"scope":"all","listed":3,"occurrences":[{"text":"Berlin","times":1},{"text":"Oslo","times":0}]}""", "20 in total; among all: 3, 1 x \"Berlin\", 0 x \"Oslo\"")]
    [InlineData("""{"scope":"visible","sequence":["a","b"]}""", "in sight: sequence \"a\", \"b\"")]
    [InlineData("""{"focused":"a","focusedIndex":2,"selected":"b"}""", "current \"a\" at 2; selected \"b\"")]
    public void WellFormedItemsAreReadByRunnerAndEditor(string items, string words)
    {
        var read = Load(Step(items)).Steps[0].Semantic!;
        Assert.NotNull(read.Items);
        Assert.Null(SemanticSteps.Problem(read));
        var json = (JsonObject)JsonNode.Parse(Step(items))!;
        Assert.Empty(SemanticStepRules.Problems(json, "expect"));
        Assert.Equal(words, SemanticText.Items(json["items"]));
        Assert.Contains(("items", words), SemanticText.Fields(ScenarioDocumentStep.FromJson(json)));
        Assert.Equivalent(read.Items, JsonSerializer.Deserialize<SemanticStep>(JsonSerializer.Serialize(read))!.Items); // the wire
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"count":-1}""")]
    [InlineData("""{"count":"3"}""")]
    [InlineData("""{"count":null}""")]
    [InlineData("""{"total":3}""")]
    [InlineData("""{"listed":3}""")] // of what?
    [InlineData("""{"occurrences":[{"text":"a","times":1}]}""")]
    [InlineData("""{"sequence":["a"]}""")]
    [InlineData("""{"count":3,"scope":"all"}""")] // the scope of nothing
    [InlineData("""{"scope":"model","listed":3}""")]
    [InlineData("""{"scope":"all","occurrences":[]}""")]
    [InlineData("""{"scope":"all","occurrences":[{"text":"a"}]}""")]
    [InlineData("""{"scope":"all","occurrences":[{"text":"a","times":1},{"text":"a","times":2}]}""")]
    [InlineData("""{"scope":"all","sequence":["a",""]}""")]
    [InlineData("""{"scope":"all","sequence":["a\nb"]}""")]
    [InlineData("""{"focused":""}""")]
    public void MalformedItemsAreRefusedByRunnerAndEditor(string items)
    {
        Assert.Throws<ExternalScenarioException>(() => Load(Step(items)));
        Assert.Contains(SemanticStepRules.Problems((JsonObject)JsonNode.Parse(Step(items))!, "expect"), p => p.Path.StartsWith("items", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"kind":"expect","modal":"none","items":{"count":1}}""")]
    [InlineData("""{"kind":"expect","target":{"name":"l"},"outcome":"notFound","items":{"count":1}}""")]
    [InlineData("""{"kind":"perform","target":{"name":"l"},"action":"focus","items":{"count":1}}""")]
    public void ItemsNeedOneTargetThatIsExpectedToBeFound(string step) => Assert.Throws<ExternalScenarioException>(() => Load(step));

    [Fact]
    public void TextsTooLongToBeToldWholeAreRefused() => Assert.Throws<ExternalScenarioException>(() => Load(Step($$"""{"focused":"{{new string('a', SemanticItemRules.MaximumText + 1)}}"}""")));

    [Fact]
    public void StepsWithoutItemsSerializeAsBefore()
    {
        Assert.DoesNotContain("Items", JsonSerializer.Serialize(new SemanticStep("expect", new("a"))));
        Assert.DoesNotContain("Items", JsonSerializer.Serialize(new SemanticResult("found", "settled", 1, true)));
    }

    private static SemanticItem[] Rows(int first, params string[] texts) => texts.Select((t, i) => new SemanticItem(t, first + i, false, false)).ToArray();
    private static List<string> Check(SemanticItems wanted, long? count, SemanticItem[] items, int? rows = null, bool truncated = false) =>
        SemanticItemRules.Check(wanted, count, items, truncated, rows, out _);
    private static SemanticItems All(int? listed = null, SemanticOccurrence[]? occurrences = null, string[]? sequence = null) => new(Scope: "all", Listed: listed, Occurrences: occurrences, Sequence: sequence);

    [Fact]
    public void CompleteListsAreCompared()
    {
        var items = Rows(0, "a", "b", "b", "c");
        Assert.Empty(Check(new(4, "all", 4, [new("b", 2), new("x", 0)], ["b", "b", "c"]), 4, items));
        Assert.Contains("4 items instead of 3", Assert.Single(Check(new(Count: 3), 4, items)));
        Assert.Contains("2 times instead of 1", Assert.Single(Check(All(occurrences: [new("b", 1)]), 4, items)));
        Assert.Contains("first 1 of 2", Assert.Single(Check(All(sequence: ["a", "c"]), 4, items)));
        Assert.Contains("first 1 of 2", Assert.Single(Check(All(sequence: ["c", "a"]), 4, items)));
        Assert.Equal(4, Check(new(1, "all", 1, [new("a", 2)], ["c", "b"]), 4, items).Count); // every difference is told
    }

    // The heart of it: what is not listed is never taken for absent, and what is in sight never for everything.
    [Fact]
    public void AnIncompleteListProvesNothingAboutAllItems()
    {
        var items = Rows(0, "a", "b", "c");
        Assert.Empty(Check(new(Count: 20), 20, items, 3)); // the control's own total
        foreach (var wanted in new[] { All(3), All(20), All(occurrences: [new("z", 0)]), All(occurrences: [new("a", 1)]), All(sequence: ["a", "b"]) })
            Assert.Contains("incomplete: the target lists 3 of 20", Assert.Single(Check(wanted, 20, items, 3)));
        Assert.Contains("an unknown number", Assert.Single(Check(All(3), null, items)));
        Assert.Contains("incomplete", Assert.Single(Check(All(3), 3, items, truncated: true)));
        Assert.Contains("does not report", Assert.Single(Check(new(Count: 3), null, items)));
        Assert.Empty(Check(new(Scope: "visible", Listed: 3, Occurrences: [new("z", 0)], Sequence: ["b", "c"]), 20, items, 3));
        Assert.Contains("incomplete", Assert.Single(Check(new(Selected: "z"), 20, items, 3)));
    }

    [Fact]
    public void TheCurrentItemOutOfSightIsNotCountedAsInSight()
    {
        SemanticItem[] above = [new("first", 0, true, false), .. Rows(10, "k", "l", "m")], below = [.. Rows(0, "a", "b", "c"), new("last", 19, true, false)];
        foreach (var items in new[] { above, below })
        {
            Assert.Empty(Check(new(Scope: "visible", Listed: 3), 20, items, 3));
            Assert.Empty(Check(new(FocusedIndex: items == above ? 0 : 19), 20, items, 3));
        }
        // Directly beside the rows in sight nobody can tell.
        SemanticItem[] beside = [.. Rows(0, "a", "b", "c"), new("d", 3, true, false)];
        Assert.Contains("not known", Assert.Single(Check(new(Scope: "visible", Listed: 3), 20, beside, 3)));
        Assert.Contains("list boxes only", Assert.Single(Check(new(Scope: "visible", Listed: 3), 20, Rows(0, "a"))));
    }

    [Fact]
    public void TheCurrentAndTheSelectedItemAreFound()
    {
        SemanticItem[] items = [new("a", 0, false, true), new("same", 1, false, false), new("same", 2, true, false)];
        Assert.Empty(Check(new(Focused: "same", FocusedIndex: 2, Selected: "a"), 3, items, 5));
        Assert.Contains("position 2 instead of 1", Assert.Single(Check(new(Focused: "same", FocusedIndex: 1), 3, items, 5)));
        Assert.Contains("another item", Assert.Single(Check(new(Focused: "a"), 3, items, 5)));
        Assert.Contains("no item with this text is selected", Assert.Single(Check(new(Selected: "same"), 3, items, 5)));
        Assert.Contains("no current item", Assert.Single(Check(new(Focused: "a"), 0, [], 5)));
    }

    [Fact]
    public void MessagesNeverShowTextsOfTheApplication()
    {
        SemanticItem[] items = [new("hunter2", 0, true, true), new("hunter2", 1, false, false)];
        Assert.DoesNotContain("hunter2", string.Join("|", Check(new(5, "all", 5, [new("x", 1)], ["x"], "x", 9, "x"), 2, items, 4)));
    }

    [Fact]
    public void ScreenNotContainsIsTheOppositeOfScreenContains()
    {
        var cells = Cells("File Edit", "Dialogs  ");
        foreach (string text in new[] { "File", "logs", "Core", "EditDialogs", "file" })
        {
            var there = Assert.Single(AssertionEvaluator.Evaluate([UiAssert.ScreenContains("a", text)], cells, null, "c", "s"));
            var not = Assert.Single(AssertionEvaluator.Evaluate([UiAssert.ScreenNotContains("a", text)], cells, null, "c", "s"));
            Assert.Equal(text is "File" or "logs", there.Outcome == AssertionOutcomes.Pass);
            Assert.NotEqual(there.Outcome == AssertionOutcomes.Pass, not.Outcome == AssertionOutcomes.Pass);
        }
        Assert.NotEqual(AssertionOutcomes.Pass, Assert.Single(AssertionEvaluator.Evaluate([UiAssert.ScreenNotContains("a", "")], cells, null, "c", "s")).Outcome);
        Assert.Throws<ExternalScenarioException>(() => Load("""{"kind":"checkpoint","id":"c","assertions":[{"id":"a","kind":"screen-not-contains"}]}"""));
        Assert.Throws<ExternalScenarioException>(() => Load("""{"kind":"checkpoint","id":"c","assertions":[{"id":"a","kind":"screen-not-contains","text":""}]}"""));
        Assert.Equal("screen-not-contains", Assert.Single(Load("""{"kind":"checkpoint","id":"c","assertions":[{"id":"a","kind":"screen-not-contains","text":"x"}]}""").Steps[0].Assertions!).Kind);
    }

    private static ScreenSnapshot Cells(params string[] rows) => new(rows.Max(r => r.Length), rows.Length, rows.SelectMany(r => r.PadRight(rows.Max(x => x.Length)).Select(c => new TScreenChar(c, 7))).ToArray());
}
