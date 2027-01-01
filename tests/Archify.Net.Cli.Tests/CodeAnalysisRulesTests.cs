using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040: evaluate/index.mjs + evaluate/rules + lib/analysis.mjs evaluateGraph against upstream's findings.json.
public class CodeAnalysisRulesTests
{
    static IEnumerable<CaStep> GoldenSteps() => CodeAnalysisGoldens.CaseNames().SelectMany(CodeAnalysisGoldens.Steps)
        .Where(step => step.FactsId is not null && step.Golden("findings") is not null && step.Golden("module-graph") is not null);

    static CaStep Find(string name) => GoldenSteps().Single(step => step.ToString() == name);

    public static TheoryData<string> Steps() => [.. GoldenSteps().Select(step => step.ToString())];

    [Theory, MemberData(nameof(Steps))]
    public void Findings_match_upstream(string name)
    {
        var step = Find(name);
        var graph = DiagramLoader.ParseNode(step.Golden("module-graph")!)!.AsObject();
        Assert.Equal(step.Golden("findings"), Ca.StableJson(Evaluate.EvaluateGraph(graph, step.Config(), step.Facts())));
    }

    [Fact]
    public void Duplicates_enabled_is_not_ported_and_invalid_settings_fail_as_upstream()
    {
        var step = GoldenSteps().First();
        var graph = DiagramLoader.ParseNode(step.Golden("module-graph")!)!.AsObject();
        var config = step.Config();
        config["duplicates"] = new JsonObject { ["enabled"] = true };
        var notPorted = Assert.Throws<CodeAnalysisException>(() => Evaluate.EvaluateGraph(graph, config, step.Facts()));
        Assert.Equal("duplicates/not-ported", notPorted.Diagnostics[0]!.Str("code"));

        config["duplicates"] = new JsonObject { ["enabled"] = "yes" };
        var invalid = Assert.Throws<CodeAnalysisException>(() => Evaluate.EvaluateGraph(graph, config, step.Facts()));
        Assert.Equal("duplicates/config-invalid", invalid.Diagnostics[0]!.Str("code"));
        Assert.Equal("duplicates.enabled must be true or false.", invalid.Message);
        Assert.Equal("""{"setting":"duplicates.enabled"}""", Js.Stringify(invalid.Diagnostics[0]!["subject"]));
    }

    // PORT-068: the Kotlin globs of the defaults change no digest but Kotlin's. The constant is the digest of v3.3.5, so older baselines compare.
    [Theory, InlineData("java", true), InlineData("csharp", true), InlineData("COBOL", true), InlineData("kotlin", false)]
    public void Kotlin_globs_stay_out_of_other_languages_digests(string language, bool unchanged)
    {
        var graph = new JsonObject { ["repository"] = new JsonObject { ["language"] = language } };
        var digest = Evaluate.AnalysisContext(graph, Config.Defaults()).Str("configDigest");
        Assert.Equal(unchanged, digest == "6352ac7c60ad60d648d6bc7c05bf1960a6db7ad20370d972b422f9e8c9d446a2");
    }

    // PORT-017 decision 8, PORT-048: C# and declared languages take Java's structural cycle branch, under their own display name.
    [Theory, InlineData("csharp", "C#"), InlineData("COBOL", "COBOL")]
    public void Cycles_are_structural_under_the_languages_own_name(string language, string name)
    {
        var step = CodeAnalysisGoldens.Steps("rules/java-cycle-out").First(s => s.Golden("module-graph") is not null);
        var graph = DiagramLoader.ParseNode(step.Golden("module-graph")!)!.AsObject();
        var facts = step.Facts();
        facts["repository"]!["language"] = language;
        graph["repository"]!["language"] = language;
        var finding = Assert.Single(ImportCycle.Run(graph, facts));
        Assert.Equal("warning", finding.Str("severity"));
        Assert.Contains($"{name} files form a structural dependency cycle", finding.Str("message"));
        var modules = Cycle.Run(graph, facts);
        Assert.NotEmpty(modules);
        Assert.All(modules, f => Assert.Contains($"structural {name} dependency cycle", f.Str("message")));
        Assert.False(InternalLeak.Enabled(step.Config(), facts));
    }
}
