using System.Text.Json.Nodes;
using Xunit;

namespace Archify.Net.Tests;

public class ErdTests
{
    // Every `tests/fixtures/erd/<name>.layout.json` (Task 1's capture); orders and subscription-billing read upstream's examples.
    public static TheoryData<string> LayoutReports()
    {
        var data = new TheoryData<string>();
        foreach (var path in Directory.GetFiles(Fixtures.Fixture("erd"), "*.layout.json").Order(StringComparer.Ordinal))
            data.Add(Path.GetFileName(path)[..^".layout.json".Length]);
        return data;
    }

    static string InputPath(string name) => name is "orders" or "subscription-billing"
        ? Fixtures.Upstream($"examples/{name}.erd.json")
        : Fixtures.Fixture($"diagrams/{name}.erd.json");

    // The facade's pipeline up to the renderer (ArchifyNet.Render): normalise, load gates, brand marks, then the scene.
    static JsonObject LayoutReportOf(string inputPath)
    {
        var d = DiagramLoader.Parse(Fixtures.Lf(inputPath));
        var root = DiagramLoader.Normalize(d.DeepClone().AsObject());
        var ctx = new RenderContext(DiagramType.Erd, root, new RenderOptions());
        DiagramLoader.Load(DiagramType.Erd, root, ctx);
        ctx.Brands.PrepareDiagramBrandMarks(DiagramType.Erd, root, ctx.Diagnostics);
        return ErdRenderer.BuildLayoutReport(ctx);
    }

    // `node render-erd.mjs <in> <out> --layout-json` stdout: the same keys in the same order, the same numbers.
    [Theory]
    [MemberData(nameof(LayoutReports))]
    public void Erd_layout_report_equals_upstream_layout_json(string name)
    {
        Assert.Equal(Fixtures.Lf(Fixtures.Fixture($"erd/{name}.layout.json")), Js.Stringify(LayoutReportOf(InputPath(name)), 2) + "\n");
    }

    // Erd failure receipts (Task 1's capture, from the orders example with one fault each): validateEr's typed codes matched to
    // their problems by message, the untyped layout/constraint problems, the shared gates and the legend thrown from renderSvg —
    // messages, subjects, evidence, fixes, order. erd-domain-scattered is the card's erd/domain-not-drawn code test.
    [Theory]
    [InlineData("erd-domain-scattered")]
    [InlineData("erd-domain-pos")]
    [InlineData("erd-domain-off-canvas")]
    [InlineData("erd-domain-band-covers")]
    [InlineData("erd-header-capacity")]
    [InlineData("erd-attribute-capacity")]
    [InlineData("erd-marker-capacity")]
    [InlineData("erd-duplicate-entity")]
    [InlineData("erd-self-loop")]
    [InlineData("erd-legend-overflow")]
    [InlineData("erd-unplaced-unlabelled")]   // P2: NaN geometry without a crash, pinned in full
    [InlineData("erd-unplaced-labelled")]     // v3.3.5 reports the collapsed route instead of crashing (decision 6)
    // TEST-003: the validateEr branches (survey-test3 §2-§3); erd-width-infinite pins the schema gate, the renderer check is dead upstream.
    [InlineData("erd-duplicate-attribute")]
    [InlineData("erd-unknown-source")]
    [InlineData("erd-unknown-target")]
    [InlineData("erd-ref-unknown-entity")]
    [InlineData("erd-ref-unknown-attribute")]
    [InlineData("erd-too-short")]
    [InlineData("erd-entity-overlap")]
    [InlineData("erd-label-over-entity")]
    [InlineData("erd-width-infinite")]
    public void Erd_fault_diagnostics_match_upstream_receipt(string name)
    {
        var d = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Fixture($"diagrams/{name}.erd.json")));
        var expected = JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture($"diagrams/{name}.erd.expected.json")))!;
        ParityTests.AssertReceipt(expected, ArchifyNet.Render(DiagramType.Erd, d));
    }

    // Known deviation (docs/deviations.md, UPSTREAM-022): the repair that releases a hand-placed grid reaches the receipt. Following
    // it gives a drawing without the crossing.
    [Fact] public void Verified_grid_repair_reaches_the_receipt()
    {
        static JsonObject Table(string id, int row, int col) => new()
        {
            ["id"] = id, ["label"] = id, ["row"] = (double)row, ["col"] = (double)col,
            ["attributes"] = new JsonArray(new JsonObject { ["name"] = "id", ["type"] = "int", ["key"] = "pk" }),
        };
        static JsonObject Relation(string from, string to) => new()
        {
            ["from"] = from, ["to"] = to, ["fromCardinality"] = "one", ["toCardinality"] = "many",
        };
        var er = new JsonObject
        {
            ["schema_version"] = 1d, ["diagram_type"] = "erd",
            ["meta"] = new JsonObject { ["title"] = "Crossing", ["output"] = "c.html", ["quality_profile"] = "showcase" },
            ["entities"] = new JsonArray(Table("customer", 0, 0), Table("order", 1, 0), Table("product", 2, 0),
                Table("invoice", 0, 1), Table("payment", 1, 1), Table("stock", 2, 1)),
            ["relationships"] = new JsonArray(Relation("customer", "stock"), Relation("order", "payment"), Relation("product", "invoice")),
        };
        var crossing = Assert.Single(ArchifyNet.Render(DiagramType.Erd, er.DeepClone().AsObject()).Diagnostics);
        Assert.Equal("composition/proper-crossing", crossing.Code);
        Assert.StartsWith("If every grid cell is flexible, use automatic placement for all entities.", crossing.SupportedFixes[0]);
        var repair = crossing.Evidence["verifiedRepair"]!;
        Assert.Equal("optional-grid-placement", repair["kind"]!.GetValue<string>());
        foreach (var change in repair["changes"]!.AsArray())
        {
            Assert.Equal("remove", change!["op"]!.GetValue<string>());
            var path = change["path"]!.GetValue<string>().Split('/');
            Assert.True(er["entities"]![int.Parse(path[2])]!.AsObject().Remove(path[3]));
        }
        var repaired = ArchifyNet.Render(DiagramType.Erd, er);
        Assert.Empty(repaired.Diagnostics);
        Assert.NotEqual("", repaired.Html);
    }

    // Review Focus 5 (P1): the Showcase option pins gateProfile for the four profile-taking gates, as ARCHIFY_QUALITY_PROFILE does.
    [Fact] public void Erd_quality_option_reaches_the_gates_like_the_env_var()
    {
        var d = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Fixture("diagrams/orders.crossing-standard.erd.json")));
        Assert.Equal(Fixtures.Lf(Fixtures.Golden("orders.crossing-standard-rendered.html")), ArchifyNet.Render(DiagramType.Erd, d).Html);
        var r = ArchifyNet.Render(DiagramType.Erd, d, new RenderOptions(Quality: QualityProfile.Showcase));
        Assert.Equal("", r.Html);
        ParityTests.AssertReceipt(JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("diagrams/erd-crossing-showcase.erd.expected.json")))!, r);
    }
}
