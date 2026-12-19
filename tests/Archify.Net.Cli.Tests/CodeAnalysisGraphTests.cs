using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040: graphs/module.mjs + lib/analysis.mjs buildGraph / validateFacts against every captured module-graph.json.
public class CodeAnalysisGraphTests
{
    public static TheoryData<string> GraphSteps() => [.. CodeAnalysisGoldens.StepsWriting("module-graph").Select(step => step.ToString())];

    static CaStep Step(string name) => CodeAnalysisGoldens.StepsWriting("module-graph").Single(step => step.ToString() == name);

    [Theory, MemberData(nameof(GraphSteps))]
    public void Module_graph_matches_upstream(string name)
    {
        var step = Step(name);
        Assert.Equal(step.Golden("module-graph"), Ca.StableJson(ModuleGraph.BuildGraph(step.Facts(), step.Config())));
    }

    [Theory, MemberData(nameof(GraphSteps))]
    public void Facts_validate_against_their_golden_graph(string name)
    {
        var step = Step(name);
        ModuleGraph.ValidateFacts(DiagramLoader.ParseNode(step.Golden("module-graph")!)!.AsObject(), step.Facts());
    }

    [Fact]
    public void Changed_loc_is_incompatible_with_the_graph()
    {
        var step = CodeAnalysisGoldens.StepsWriting("module-graph").First();
        var graph = DiagramLoader.ParseNode(step.Golden("module-graph")!)!.AsObject();
        var facts = step.Facts();
        var file = facts["files"]!.AsArray().First(f => graph["fileModules"]!.AsObject().ContainsKey(f!["path"]!.GetValue<string>()))!;
        file["loc"] = file["loc"]!.D() + 1;
        var error = Assert.Throws<CodeAnalysisException>(() => ModuleGraph.ValidateFacts(graph, facts));
        Assert.Equal("input/facts-incompatible", error.Diagnostics[0]!["code"]!.GetValue<string>());
        Assert.Contains("must match raw-facts lines in owned files", Js.Stringify(error.Diagnostics));
    }
}
