using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// PORT-020: the v3.3.5 shared-layer functions against Node rows written by tools/capture-fixtures.mjs.
public class SharedLayerTests
{
    static JsonObject Fx(string name) => (JsonObject)JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture($"js/{name}.json")))!;

    [Fact] public void DuplicateDeclarationDiagnostics_match_node()
    {
        foreach (var row in Fx("diagnostics")["duplicateDeclarations"]!.AsArray())
        {
            var collection = (string)row![1]!;
            var got = DiagnosticSink.DuplicateDeclarationDiagnostics((string)row[0]!, collection, [.. row[2]!.AsArray().Select(id => (string?)id)],
                id => $"Duplicate {collection} id \"{id}\".");
            // Node's rows are the raw objects, before normalizedDiagnostic adds supportedFixes.
            var json = new JsonArray([.. got.Select(d => { var o = d.ToJson(); o.Remove("supportedFixes"); return (JsonNode)o; })]);
            Assert.Equal(Js.Stringify(row[3]), Js.Stringify(json));
        }
    }

    // load-gates.json holds lone surrogates as \uXXXX escapes, which System.Text.Json refuses; the port's own parser keeps them.
    static readonly JsonObject Gates = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Fixture("js/load-gates.json")));

    static JsonNode? Outcome(Action gate)
    {
        try { gate(); return null; }
        catch (ArchifyDiagnosticException e)
        { return new JsonObject { ["message"] = e.Message, ["diagnostics"] = new JsonArray([.. e.Diagnostics.Select(d => (JsonNode)d.ToJson())]) }; }
    }
    static string Text(JsonNode? node) => node is null ? "null" : Js.Stringify(node);

    [Fact] public void Cross_collection_contracts_match_node()
    {
        foreach (var row in Gates["contracts"]!.AsArray())
        {
            var type = DiagramTypes.Parse((string)row![0]!);
            Assert.Equal(Text(row[2]), Text(Outcome(() => DiagramLoader.ValidateCrossCollectionContracts(type, row[1]!.DeepClone().AsObject(), new DiagnosticSink()))));
        }
    }

    [Fact] public void Explanations_and_payloads_are_collected_as_node_collects_them()
    {
        foreach (var row in Gates["collect"]!.AsArray())
        {
            var type = DiagramTypes.Parse((string)row![0]!);
            Assert.Equal(Text(row[2]), Text(DiagramLoader.CollectExplanations(type, row[1]!.AsObject())));
            Assert.Equal(Text(row[3]), Text(DiagramLoader.CollectPayloads(type, row[1]!.AsObject())));
        }
    }

    [Fact] public void Malformed_text_diagnostics_match_node()
    {
        foreach (var row in Gates["malformedText"]!.AsArray())
        {
            var got = EngineeringProfiles.MalformedTextDiagnostics(row![0], "source/malformed-text",
                path => new JsonObject { ["diagramType"] = "workflow", ["path"] = path });
            Assert.Equal(Text(row[1]), Text(new JsonArray([.. got.Select(d => (JsonNode)d.ToJson())])));
        }
        foreach (var row in Gates["showcase"]!.AsArray())
        {
            QualityProfile? quality = (string?)row![1] switch { "showcase" => QualityProfile.Showcase, "standard" => QualityProfile.Standard, _ => null };
            Assert.Equal(Text(row[2]), Text(Outcome(() =>
                EngineeringProfiles.ValidateShowcaseSourceText(DiagramType.Workflow, row[0]!.AsObject(), quality, new DiagnosticSink()))));
        }
    }

    [Fact] public void Showcase_malformed_text_fails_before_the_schema_gate()
    {   // cli.mjs:83: the gate runs right after the parse; this document would also fail the schema.
        var result = ArchifyNet.Render(DiagramType.Workflow, DiagramLoader.Parse("{\"meta\":{\"quality_profile\":\"showcase\",\"title\":\"x\\u0000\"}}"));
        Assert.Equal("source/malformed-text", Assert.Single(result.ThrownDiagnostics).Code);
    }

    // The whole page of these rows stays red until its renderer card; the two reader-only data blocks are C2's and must already be Node's bytes.
    public static IEnumerable<object[]> DataBlockRows() =>
        JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("diagrams/v335-manifest.json")))!.AsArray()
            .Where(row => ((string)row!["name"]!).StartsWith("v335-explanation.") || ((string)row["name"]!).StartsWith("v335-payload."))
            .Select(row => new object[] { (string)row!["type"]!, (string)row["input"]!, (string)row["golden"]! });

    [Theory, MemberData(nameof(DataBlockRows))]
    public void Explanation_and_payload_blocks_equal_the_goldens(string type, string input, string golden)
    {
        static string[] Blocks(string html) => [.. html.Split('\n').Where(line =>
            line.Contains("<script id=\"archify-explanations-data\"") || line.Contains("<script id=\"archify-payloads-data\""))];
        var expected = Blocks(Fixtures.Lf(Path.Combine(Fixtures.RepoRoot, golden)));
        Assert.NotEmpty(expected);
        var result = ArchifyNet.Render(DiagramTypes.Parse(type), DiagramLoader.Parse(Fixtures.Lf(Path.Combine(Fixtures.RepoRoot, input))));
        Assert.Null(result.Error);
        Assert.Equal(expected, Blocks(result.Html));
    }

    [Fact] public void False_schema_fix_matches_node()
    {
        var row = Gates["falseSchema"]!.AsArray();
        Assert.Equal(Text(row[1]), Text(Outcome(() =>
            SchemaValidator.Validate(DiagramType.Architecture, DiagramLoader.Normalize(row[0]!.DeepClone().AsObject()), new DiagnosticSink()))));
    }

    [Fact] public void Svg_semantics_drilldowns_match_node()
    {
        var fx = Fx("svg-semantics");
        foreach (var row in fx["isSiblingHtmlHref"]!.AsArray())
            Assert.True((bool)row![1]! == SvgAttrs.IsSiblingHtmlHref(row[0]), Js.Stringify(row[0]));
        foreach (var row in fx["normalizeDrilldowns"]!.AsArray())
            Assert.Equal(Js.Stringify(row![1]), Js.Stringify(SvgAttrs.NormalizeDrilldowns(row[0])));
        foreach (var row in fx["resolveNodeDrilldowns"]!.AsArray())
        {
            var node = row![0]!.AsObject();
            Assert.Equal(Js.Stringify(row[1]), Js.Stringify(SvgAttrs.ResolveNodeDrilldowns(node["drilldowns"], node["href"], node["label"])));
        }
        foreach (var row in fx["wrapSingleChildAnchor"]!.AsArray())
            Assert.Equal((string)row![1]!, SvgAttrs.WrapSingleChildAnchor("<g>node</g>", row[0] as JsonArray));
        foreach (var row in fx["renderDrilldownMark"]!.AsArray())
        {   // a missing or null member is NaN here, as Number.isFinite(undefined) is false there
            double At(string key) => row![0] is JsonObject box && box[key] is JsonValue v ? v.GetValue<double>() : double.NaN;
            Assert.Equal((string)row![1]!, SvgAttrs.RenderDrilldownMark(At("x"), At("y"), At("width"), At("height")));
        }
        foreach (var row in fx["focusNodeAttrs"]!.AsArray())
        {
            var ctx = new RenderContext(DiagramType.Workflow, new JsonObject { ["meta"] = new JsonObject() }, new RenderOptions());
            Assert.Equal((string)row![1]!, SvgAttrs.FocusNodeAttrs("n1", "Node & one", row[0]!.AsObject(), null, ctx));
        }
        foreach (var row in fx["svgRootAttrs"]!.AsArray())
            Assert.Equal((string)row![1]!, SvgAttrs.SvgRootAttrs(
                new RenderContext(DiagramType.Workflow, new JsonObject { ["meta"] = row[0]!.DeepClone() }, new RenderOptions())));
    }

    [Fact] public void ThrowDiagnosticProblems_lets_the_caller_enrich_before_the_throw()
    {   // diagnostics.mjs:126: enrichDiagnostics?.(diagnostics) sees the built list; what it leaves is thrown and recorded.
        var sink = new DiagnosticSink();
        var error = (ArchifyDiagnosticException)sink.ThrowDiagnosticProblems("Title", ["one", "two"], enrichDiagnostics: list =>
            list[1] = list[1] with { SupportedFixes = ["fix two"] });
        Assert.Equal("Title:\n- one\n- two", error.Message);
        Assert.Equal(["fix two"], error.Diagnostics[1].SupportedFixes);
        Assert.Empty(error.Diagnostics[0].SupportedFixes);
        Assert.Equal(["fix two"], sink.Recorded[1].SupportedFixes);
    }

    [Fact] public void Isolated_recording_hands_its_entries_to_the_callers_list()
    {
        var sink = new DiagnosticSink();
        var isolated = new List<Diagnostic>();
        sink.WithIsolatedRecording(() => { sink.Record(new("x/y", Severity.Error, "inside", new JsonObject(), new JsonObject(), [], null)); return 0; }, isolated);
        Assert.Equal("inside", Assert.Single(isolated).Message);
        Assert.Empty(sink.Recorded);
    }
}
