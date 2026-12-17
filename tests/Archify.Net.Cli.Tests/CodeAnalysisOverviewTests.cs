using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040: overlay/overview.mjs (+ architecture-brief) and inject.mjs alignDiagram against upstream's overview.json and the
// `diagram` block of the --json receipt.
public class CodeAnalysisOverviewTests
{
    public static TheoryData<string> OverviewSteps() => [.. CodeAnalysisGoldens.StepsWriting("overview").Select(s => s.ToString())];
    public static TheoryData<string> DiagramSteps() => [.. new[] { "diagram/ir", "diagram/ir-map-ambiguous" }
        .SelectMany(CodeAnalysisGoldens.Steps).Where(s => s.Args.Contains("--json")).Select(s => s.ToString())];

    static CaStep Step(string name) => CodeAnalysisGoldens.Steps(name[..name.IndexOf('#')]).Single(s => s.ToString() == name);

    // The latest version of a document written by this step or an earlier one of its case.
    static JsonObject Latest(CaStep step, string document) =>
        DiagramLoader.ParseNode(CodeAnalysisGoldens.Steps(step.Case).Where(s => s.Index <= step.Index).Select(s => s.Golden(document)).Last(g => g is not null)!)!.AsObject();

    // bin/check.mjs:145
    static JsonObject Run(JsonObject findings, JsonObject config, JsonNode? otherLanguages, JsonObject review) => new()
    {
        ["rules"] = findings["rules"]!.DeepClone(),
        ["suppressed"] = config["ignore"]?.DeepClone() ?? new JsonArray(),
        ["exclude"] = config["exclude"]?.DeepClone() ?? new JsonArray(),
        ["otherLanguages"] = otherLanguages?.DeepClone(),
        ["boundaries"] = config["boundaries"]?.DeepClone(),
        ["duplicates"] = findings["analysis"]?["duplicates"]?.DeepClone(),
        ["external"] = findings["analysis"]?["external"]?.DeepClone() ?? new JsonArray(),
        ["review"] = review,
    };

    [Theory, MemberData(nameof(OverviewSteps))]
    public void Overview_matches_upstream(string name)
    {
        var step = Step(name);
        var findings = Latest(step, "findings");
        var graph = Latest(step, "module-graph");
        var review = Latest(step, "review");
        var golden = step.Golden("overview")!;
        var otherLanguages = DiagramLoader.ParseNode(golden)!["coverage"]!["otherLanguages"];
        var run = Run(findings, step.Config(), otherLanguages, review);
        // bin/check.mjs:150, no --ir
        var fileModule = Alignment.FileModules(graph);
        var reviewed = review["findings"]!.AsObject();
        var listed = new JsonArray([.. findings["diagnostics"]!.AsArray().Select(d =>
        {
            var item = (JsonObject)d!.DeepClone();
            if (reviewed[d["id"]!.GetValue<string>()] is { } r) item["review"] = r.DeepClone();
            item["moduleIds"] = Alignment.FindingModules(d.AsObject(), fileModule);
            item["componentIds"] = new JsonArray();
            return (JsonNode)item;
        })]);
        var overview = Overview.BuildOverview(listed, graph, step.Facts(), [], [], run, false, LayerCounts);
        Assert.Equal(golden, Ca.StableJson(overview));
    }

    // The diagram cases run without --out; review/accept-revoke#1 ran on the same facts with the default config and no
    // baseline, so its findings, module graph and review are the ones these steps computed.
    [Theory, MemberData(nameof(DiagramSteps))]
    public void Diagram_receipt_block_matches_upstream(string name)
    {
        var step = Step(name);
        var source = CodeAnalysisGoldens.Steps("review/accept-revoke").First();
        Assert.Equal(source.FactsId, step.FactsId);
        var findings = Latest(source, "findings");
        var graph = Latest(source, "module-graph");
        var review = Latest(source, "review");
        var run = Run(findings, step.Config(), new JsonArray(), review);
        var ir = DiagramLoader.ParseNode(step.CaseFiles[step.Option("--ir")!]!.GetValue<string>())!.AsObject();
        var map = step.Option("--map") is { } m ? DiagramLoader.ParseNode(step.CaseFiles[m]!.GetValue<string>())!.AsObject() : null;
        var facts = step.Facts();
        var alignment = Alignment.AlignDiagram(ir, graph, map, facts, findings["diagnostics"]!.AsArray(), run);
        var overview = Overview.BuildOverview(alignment["listed"]!.AsArray(), graph, facts, alignment["unmapped"]!.AsArray(),
            alignment["ambiguousModules"]!.AsArray(), run, true, LayerCounts);
        // bin/check.mjs:169-182
        var diagram = new JsonObject
        {
            ["components"] = alignment["components"]!.AsArray().Count,
            ["mappedComponents"] = alignment["mapped"]!.DeepClone(),
            ["emptyComponents"] = new JsonArray([.. alignment["components"]!.AsArray().Where(c => c!["modules"]!.AsArray().Count == 0).Select(c => c!["id"]!.DeepClone())]),
            ["unmappedModules"] = overview["coverage"]!["unmappedModules"]!.DeepClone(),
            ["ambiguousModules"] = alignment["ambiguousModules"]!.DeepClone(),
            ["offDiagramFindings"] = overview["counts"]!["offDiagram"]!.DeepClone(),
            ["undeclaredEdges"] = new JsonArray([.. alignment["undeclaredEdges"]!.AsArray().Select(e => (JsonNode)new JsonObject
            {
                ["from"] = e!["from"]!.DeepClone(), ["to"] = e["to"]!.DeepClone(), ["weight"] = e["weight"]!.DeepClone(),
                ["sample"] = e["evidence"] is JsonArray { Count: > 0 } ev ? $"{Js.String(ev[0]!["file"])}:{Js.String(ev[0]!["line"])}" : null,
            })]),
        };
        var receipt = DiagramLoader.ParseNode(step.Stdout)!.AsObject();
        Assert.Equal(Ca.StableJson(receipt["diagram"]), Ca.StableJson(diagram));
        Assert.Equal(Ca.StableJson(receipt["verdict"]), Ca.StableJson(overview["verdict"]));
        Assert.Equal(Ca.StableJson(receipt["counts"]), Ca.StableJson(overview["counts"]));
        Assert.Equal(Ca.StableJson(receipt["priorities"]), Ca.StableJson(overview["priorities"]));
    }

    // Test-only copy of evaluate/rules/architecture/boundary.mjs layerCounts + parseBoundaries (the rules port owns the real one).
    // ponytail: parseBoundaries' validation is left out; every golden config is valid.
    static JsonObject LayerCounts(JsonNode? raw, JsonArray files)
    {
        var layers = raw!["layers"]!.AsObject().Select(kv => (name: kv.Key,
            match: Glob.Matcher(kv.Value is JsonArray list ? Ca.StringItems(list) : [kv.Value!.GetValue<string>()]))).ToList();
        var counts = layers.ToDictionary(l => l.name, _ => 0);
        foreach (var file in Ca.StringItems(files))
            if (layers.FirstOrDefault(l => l.match(file)).name is { } layer) counts[layer]++;
        return new JsonObject
        {
            ["layers"] = new JsonArray([.. layers.Select(l => (JsonNode)new JsonObject { ["name"] = l.name, ["files"] = counts[l.name] })]),
            ["rules"] = raw["rules"]!.AsArray().Count,
        };
    }
}
