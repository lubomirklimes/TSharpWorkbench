using TSharpWorkbench.Storage;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

// The order of the Test Explorer list, without the window (the window: ExplorerManagerUxTests).
public sealed class TestExplorerOrderTests
{
    private static TestDefinition Test(string id, string title, string scenario = "s") => new(id, title, "", "", scenario, ["env"]);
    // The scenario ID carries group and mode here: "group|mode|name".
    private static string[] Order(params TestDefinition[] tests) => WorkbenchTestExplorer.Sorted(tests,
        t => t.ScenarioId.Split('|')[0], t => t.ScenarioId.Split('|').ElementAtOrDefault(1) ?? "").Select(t => t.Id).ToArray();

    [Fact]
    public void TitlesReadNaturallyWhateverTheIds() =>
        Assert.Equal(["f", "e", "d", "c", "b", "a"], Order(Test("a", "Zoom"), Test("b", "Test 10"), Test("c", "test 2"), Test("d", "Test 1"),
            Test("e", "\u010cas"), Test("f", "about")));

    [Fact]
    public void SameTitlesFollowByGroupModeScenarioAndThenId()
    {
        TestDefinition[] tests = [Test("1", "Open", "B|Black-Box|x"), Test("2", "Open", "A|White-Box|x"), Test("3", "Open", "A|Black-Box|y"),
            Test("5", "Open", "A|Black-Box|x"), Test("4", "Open", "A|Black-Box|x"), Test("0", "OPEN", "C|Black-Box|x")];
        string[] expected = ["4", "5", "3", "2", "1", "0"];
        Assert.Equal(expected, Order(tests));
        // The stored order never shows.
        Assert.Equal(expected, Order(tests.Reverse().ToArray()));
        Assert.Equal(expected, Order(tests.OrderBy(t => t.Title, StringComparer.Ordinal).ToArray()));
    }
}
