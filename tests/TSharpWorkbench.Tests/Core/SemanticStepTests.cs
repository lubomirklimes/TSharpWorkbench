using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TSharpWorkbench.Testing;
using Xunit;

namespace TSharpWorkbench.Tests.Core;

/// <summary>The document contract of the steps perform and expect. Their execution is covered by the proxy tests.</summary>
public sealed class SemanticStepTests
{
    private static string Document(string step, string backend = "\"backend\":\"proxy-logical\"") =>
        $$"""{"schema":"tsharpworkbench.scenario","version":1,"id":"s/x","title":"t","description":"d",{{backend}},"expectedOutcome":"passed","steps":[{{step}},{"kind":"checkpoint","id":"end"}]}""";
    private static ScenarioDescriptor Load(string json) =>
        ExternalScenarios.LoadFromBytes(Path.Combine(Path.GetTempPath(), "semantic.json"), Encoding.UTF8.GetBytes(json)).Scenario;

    [Theory]
    [InlineData("""{"kind":"perform","target":{"name":"ok"},"action":"invoke"}""", "invoke @ok")]
    [InlineData("""{"kind":"perform","note":"n","target":{"role":"Button","text":"OK","within":{"name":"dialog"}},"action":"invoke","completion":"accepted"}""", "invoke Button 'OK' in @dialog")]
    [InlineData("""{"kind":"perform","target":{"name":"field"},"action":"setText","text":""}""", "setText @field")]
    [InlineData("""{"kind":"perform","target":{"key":"17","within":{"name":"list"}},"action":"select","identity":"position","outcome":"ambiguous"}""", "select #17 in @list")]
    [InlineData("""{"kind":"expect","target":{"name":"field"},"value":"","states":["enabled","!focused"],"timeoutMilliseconds":500}""", "@field")]
    [InlineData("""{"kind":"expect","modal":"none"}""", "modal:none")]
    public void WellFormedStepsAreReadByRunnerAndEditor(string step, string name)
    {
        var read = Load(Document(step)).Steps[0];
        Assert.Equal(name, read.Name);
        Assert.Null(SemanticSteps.Problem(read.Semantic));
        var edited = ScenarioDocumentStep.FromJson((JsonObject)JsonNode.Parse(step)!);
        Assert.Equal(name, edited.Name);
        Assert.Equal(JsonNode.Parse(step)!.ToJsonString(), edited.ToJson().ToJsonString()); // the editor keeps every field
        Assert.True(ScenarioSchemaV1.IsStepKind(edited.Kind));
        Assert.Contains(edited.Kind, ScenarioSchemaV1.StepKinds); // offered for new steps
        Assert.Empty(SemanticStepRules.Problems(edited.ToJson(), edited.Kind));
    }

    [Theory]
    [InlineData("""{"kind":"perform","action":"invoke"}""")]
    [InlineData("""{"kind":"perform","target":{"name":"ok"}}""")]
    [InlineData("""{"kind":"perform","target":{},"action":"invoke"}""")]
    [InlineData("""{"kind":"perform","target":{"name":"ok","ordinal":0},"action":"invoke"}""")] // no position in a document
    [InlineData("""{"kind":"perform","target":{"name":"ok","automationId":"v12"},"action":"invoke"}""")] // no run-time id either
    [InlineData("""{"kind":"perform","target":{"name":"ok"},"action":"click"}""")]
    [InlineData("""{"kind":"perform","target":{"name":"ok"},"action":"invoke","text":"x"}""")]
    [InlineData("""{"kind":"perform","target":{"name":"ok"},"action":"setText"}""")]
    [InlineData("""{"kind":"perform","target":{"name":"ok"},"action":"invoke","outcome":"done"}""")]
    [InlineData("""{"kind":"perform","target":{"name":"ok"},"action":"invoke","value":"x"}""")]
    [InlineData("""{"kind":"perform","target":{"key":"17"},"action":"select"}""")]
    [InlineData("""{"kind":"perform","target":{"role":"Buton"},"action":"invoke"}""")]
    [InlineData("""{"kind":"perform","target":{"name":" "},"action":"invoke"}""")]
    [InlineData("""{"kind":"expect"}""")]
    [InlineData("""{"kind":"expect","target":{"name":"ok"},"states":["shiny"]}""")]
    [InlineData("""{"kind":"expect","target":{"name":"ok"},"states":["enabled","!enabled"]}""")]
    [InlineData("""{"kind":"expect","target":{"name":"ok"},"outcome":"notFound","value":"x"}""")]
    [InlineData("""{"kind":"expect","target":{"name":"ok"},"timeoutMilliseconds":25001}""")]
    [InlineData("""{"kind":"drain"}""")]
    public void MalformedStepsAreRefused(string step)
    {
        Assert.Throws<ExternalScenarioException>(() => Load(Document(step)));
        if (step.Contains("drain")) return;
        Assert.Null(ScenarioDocumentStep.FromJson((JsonObject)JsonNode.Parse(step)!).Semantic(out string? problem));
        Assert.NotNull(problem);
        var json = (JsonObject)JsonNode.Parse(step)!;
        var own = ScenarioSchemaV1.StepFields((string)json["kind"]!);
        // The editor's located check refuses the same steps; a property of another kind is reported for every kind of step.
        Assert.True(SemanticStepRules.Problems(json, (string)json["kind"]!).Count > 0 || json.Any(p => p.Key != "kind" && !own.Contains(p.Key)));
    }

    [Fact]
    public void SemanticStepsNeedTheProxyBackend() =>
        Assert.Throws<ExternalScenarioException>(() => Load(Document("""{"kind":"expect","modal":"none"}""", "\"fixture\":\"f/x\"")));

    [Fact]
    public void NestingIsBounded()
    {
        string target = """{"name":"a"}""";
        for (int i = 0; i < SemanticSteps.MaximumNesting; i++) target = """{"name":"a","within":""" + target + "}";
        Assert.Throws<ExternalScenarioException>(() => Load(Document("""{"kind":"expect","target":""" + target + "}")));
    }

    [Fact]
    public void ReportsNeverContainEnteredText()
    {
        var step = Load(Document("""{"kind":"perform","target":{"name":"field"},"action":"setText","text":"hunter2"}""")).Steps[0];
        Assert.DoesNotContain("hunter2", step.Name);
        Assert.DoesNotContain("hunter2", JsonSerializer.Serialize(SemanticSteps.Redact(step)));
    }

    [Fact]
    public void AReplyThatContradictsTheStepIsNotTrusted()
    {
        var step = new SemanticStep(SemanticSteps.Perform, new("ok"), "invoke", Outcome: SemanticSteps.Success);
        var good = new SemanticResult(SemanticSteps.Success, SemanticSteps.Settled, 1, true);
        Assert.Same(good, SemanticSteps.Checked(step, good));
        Assert.False(SemanticSteps.Checked(step, good with { Outcome = "disabled", Met = false }).Met);
        foreach (var bad in new[] { null, good with { Outcome = "disabled" }, good with { Completion = SemanticSteps.Accepted }, good with { Outcome = "done" }, good with { Completion = "later", Met = false } })
            Assert.Throws<IOException>(() => SemanticSteps.Checked(step, bad));
        Assert.Throws<IOException>(() => SemanticSteps.Checked(new(SemanticSteps.Drain), new("running", SemanticSteps.Accepted, 1, true)));
    }

    [Fact]
    public void OlderDocumentsAndMessagesSerializeUnchanged()
    {
        Assert.DoesNotContain("emantic", JsonSerializer.Serialize(new ScenarioStep(ScenarioStep.Key, "kbF2")));
        Assert.Empty(JsonSerializer.Deserialize<AutomationCapabilities>("{}")!.Semantic); // an older proxy
    }

    [Fact]
    public void PublishedSchemaNamesTheSameVocabulary()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); ; at = at.Parent!)
            if (Path.Combine(at.FullName, "docs", "scenarios", "scenario-v1.schema.json") is var path && File.Exists(path))
            {
                var kinds = JsonNode.Parse(File.ReadAllText(path))!["$defs"]!["step"]!["oneOf"]!.AsArray();
                JsonNode Step(string kind) => kinds.Single(k => (string)k!["properties"]!["kind"]!["const"]! == kind)!["properties"]!;
                string[] Values(JsonNode node) => node["enum"]!.AsArray().Select(x => (string)x!).ToArray();
                Assert.Equal(SemanticSteps.Roles, Values(JsonNode.Parse(File.ReadAllText(path))!["$defs"]!["semanticSelector"]!["properties"]!["role"]!));
                Assert.Equal(SemanticSteps.Actions, Values(Step("perform")["action"]!));
                Assert.Equal(SemanticSteps.PerformOutcomes, Values(Step("perform")["outcome"]!));
                Assert.Equal(SemanticSteps.ExpectOutcomes, Values(Step("expect")["outcome"]!));
                Assert.Equal(SemanticSteps.States.Concat(SemanticSteps.States.Select(s => "!" + s)), Values(Step("expect")["states"]!["items"]!));
                foreach (string kind in SemanticSteps.Kinds)
                    Assert.Equal(ScenarioSchemaV1.StepFields(kind).Append("kind").Append("note").Order(), Step(kind).AsObject().Select(p => p.Key).Order());
                return;
            }
    }
}
