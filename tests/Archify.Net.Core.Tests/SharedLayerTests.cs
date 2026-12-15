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

    static Box BoxOf(JsonNode? json)
    {
        var o = json!.AsObject();
        var box = new Box { Id = (string)o["id"]!, X = (double)o["x"]!, Y = (double)o["y"]!, Width = (double)o["width"]!, Height = (double)o["height"]!, Source = o };
        if (o["cx"] is { } cx) (box.Cx, box.Cy) = ((double)cx, (double)o["cy"]!);
        return box;
    }
    static List<Pt>? PointsOf(JsonObject relation) => relation["pts"] is JsonArray pts ? [.. pts.Select(p => new Pt((double)p![0]!, (double)p[1]!))] : null;
    static JsonArray Points(IEnumerable<Pt> points) => [.. points.Select(p => (JsonNode)new JsonArray(p.X, p.Y))];
    static JsonObject Recorded(DiagnosticSink sink, List<string> problems) => new()
    {
        ["problems"] = new JsonArray([.. problems.Select(p => (JsonNode)p)]),
        ["diagnostics"] = new JsonArray([.. sink.Recorded.Select(d => (JsonNode)d.ToJson())]),
    };
    static JsSet<string> Ids(params string[] ids) { var set = new JsSet<string>(); foreach (var id in ids) set.Add(id); return set; }

    [Fact] public void MeasureLabelObstacleFix_matches_node()
    {
        foreach (var row in JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("js/label-fix.json")))!.AsArray())
        {
            var rect = row!["labelRect"]!.AsObject();
            var label = new LabelRect { Relation = rect["relation"]!.AsObject(), X = (double)rect["x"]!, Y = (double)rect["y"]!, Width = (double)rect["width"]!, Height = (double)rect["height"]! };
            var obstacle = BoxOf(row["obstacle"]);
            var options = row["options"]!.AsObject();
            Func<double, double, bool>? fits = (string?)options["fits"] switch
            {
                "never" => (_, _) => false, "below" => (_, y) => y > obstacle.Y, "evenX" => (x, _) => Js.Round(x) % 2 == 0, _ => null,
            };
            double[] viewBox = [.. row["viewBox"]!.AsArray().Select(v => (double)v!)];
            var obstacles = row["obstacles"]?.AsArray().Select(BoxOf).ToList();
            var got = Geometry.MeasureLabelObstacleFix(label, (double)row["lx"]!, (double)row["ly"]!, obstacle, "component", viewBox, obstacles,
                options["strictObstacles"] is not null, fits, options["exactOnly"] is not null);
            var name = $"{row["name"]} {options.ToJsonString()}";
            Assert.True((string)row["out"]!["message"]! == got.Message, $"{name}\n{row["out"]!["message"]}\n{got.Message}");
            Assert.True(Js.Stringify(row["out"]!["placements"]) == Js.Stringify(Points(got.Placements)), name);
            Assert.Equal((string)row["suggest"]!, Geometry.SuggestLabelObstacleFix(label, (double)row["lx"]!, (double)row["ly"]!, obstacle, "component", viewBox, obstacles));
        }
    }

    [Fact] public void Label_route_clearance_offers_to_release_a_lone_labelAt()
    {
        foreach (var row in Fx("geometry-problems")["labelRouteClearance"]!.AsArray())
        {
            var relations = row![0]!.AsArray();
            var labels = row[1]!.AsArray().Select(l => new LabelRect
            {
                Relation = relations[(int)l!["relationIndex"]!]!.AsObject(), RelationIndex = (int)l["relationIndex"]!, Label = (string?)l["label"],
                X = (double)l["x"]!, Y = (double)l["y"]!, Width = (double)l["width"]!, Height = (double)l["height"]!, Lx = (double)l["lx"]!, Ly = (double)l["ly"]!,
            }).ToList();
            var sink = new DiagnosticSink();
            var problems = Geometry.CleanLabelRouteClearanceProblems(sink, (JsonNode)relations, labels, Ids("a", "b", "c", "d"), PointsOf, "architecture", "connections", "showcase", true);
            Assert.Equal(Js.Stringify(row[2]), Js.Stringify(Recorded(sink, problems)));
        }
    }

    [Fact] public void AutomaticPortSpread_orders_a_face_by_orderFor()
    {
        var fx = Fx("geometry-problems")["portSpread"]!;
        foreach (var row in fx["rows"]!.AsArray())
        {
            var boxes = new JsMap<string, Box>();
            foreach (var box in fx["boxes"]!.AsArray()) boxes.Set((string)box!["id"]!, BoxOf(box));
            static double? Rank(JsonObject relation) => relation["rank"] is { } rank ? (double)rank : null;
            Func<JsonObject, string, string, double?>? orderFor = (string?)row![1] switch
            {
                "rank" => (relation, _, _) => Rank(relation),
                "sourceOnly" => (relation, end, _) => end == "source" ? Rank(relation) : null,
                "leftOnly" => (relation, _, side) => side == "left" ? -Rank(relation) : null,
                _ => null,
            };
            var relations = row[0]!.AsArray();
            var ports = Geometry.AutomaticPortSpread((JsonNode)relations, boxes, orderFor: orderFor);
            var got = new JsonArray([.. relations.Select(relation => ports.Get(relation!.AsObject()) is { } p
                ? (JsonNode)new JsonObject { ["from"] = p.From is { } f ? new JsonArray(f.X, f.Y) : null, ["to"] = p.To is { } t ? new JsonArray(t.X, t.Y) : null }
                : null)]);
            Assert.True(Js.Stringify(row[2]) == Js.Stringify(got), $"{row[1]}\n{Js.Stringify(row[2])}\n{Js.Stringify(got)}");
        }
    }

    [Fact] public void Crossing_problems_use_the_visible_path_when_one_is_supplied()
    {
        foreach (var row in Fx("geometry-problems")["visibleCrossings"]!.AsArray())
        {
            var visible = (bool)row![1]!;
            var sink = new DiagnosticSink();
            var problems = Geometry.CleanCrossingProblems(sink, row[0], Ids("a", "b", "c", "d", "e", "f"), PointsOf, "class", "relationships", "showcase", true,
                visiblePathFor: visible ? (points, relation) => relation["hidden"] is null ? points : null : null,
                visibleCrossingFor: visible ? (l, r) =>
                {
                    var (left, right) = ((List<Pt>)l, (List<Pt>)r);
                    return left[0].Y == right[0].Y ? new CrossingHit(new Pt((left[1].X + right[1].X) / 4, 5), 0, 1) : null;
                } : null);
            Assert.Equal(Js.Stringify(row[2]), Js.Stringify(Recorded(sink, problems)));
        }
    }

    static List<LegendEntry> LegendEntries(JsonNode fx, params string[] without) => [.. fx["entries"]!.AsArray()
        .Where(e => !without.Contains((string)e!["kind"]!))
        .Select(e => new LegendEntry((string)e!["kind"]!, (string)e["label"]!, Interactive: (bool?)e["interactive"]))];

    [Fact] public void Legend_width_repair_matches_node()
    {
        var fx = Fx("legend");
        foreach (var row in fx["widthRepair"]!.AsArray())
        {
            Func<LegendWidthOverflow, LegendWidthRepair?>? repair = (string)row![0]! switch
            {
                "empty" => _ => new(),
                "widest" => o => new(o.WidestEntry, new JsonObject { ["repair"] = "viewBox" }, new JsonObject
                {
                    ["minimumWidthPx"] = o.MinimumWidth, ["overflowing"] = new JsonArray([.. o.OverflowingEntries.Select(e => (JsonNode)e.Kind)]),
                    ["availableWidthPx"] = o.AvailableWidth + 0.5,
                }, ["widen the axis"]),
                "fixesOnly" => o => new(SupportedFixes: [$"shorten {o.Entry.Kind}", "or widen"]),
                _ => null,
            };
            var layout = new LegendLayout(20, 340, (double)row[1]!, DiagramType: "timeline") { FixedViewBox = [800, 360], WidthRepair = repair };
            Assert.Equal(Text(row[2]), Text(Outcome(() => Legend.MeasureLegend(new DiagnosticSink(), LegendEntries(fx), layout))));
        }
    }

    [Fact] public void Legend_height_repair_matches_node()
    {
        var fx = Fx("legend");
        foreach (var row in fx["heightRepair"]!.AsArray())
        {
            var l = row!["layout"]!.AsObject();
            var calls = new JsonArray();
            var obstacles = l["obstacles"]?.AsArray().Select(o => o!["start"] is { } start
                ? new LegendObstacle((string)o["kind"]!, new Segment(new Pt((double)start[0]!, (double)start[1]!), new Pt((double)o["end"]![0]!, (double)o["end"]![1]!)), null)
                : new LegendObstacle((string)o["kind"]!, null, new Rect((double)o["x"]!, (double)o["y"]!, (double)o["width"]!, (double)o["height"]!))).ToList();
            var layout = new LegendLayout(20, 340, 760, MinTitleY: (double?)l["minTitleY"] ?? 0, Obstacles: obstacles, DiagramType: (string?)l["diagramType"] ?? "erd")
            {
                FixedViewBox = l["fixedViewBox"]?.AsArray().Select(v => (double)v!).ToArray(),
                FixedMinimumTextPx = (double?)l["fixedMinimumTextPx"],
                QualityProfile = (string?)l["qualityProfile"],
                CanRemoveViewBox = row["canRemove"] is { } canRemove ? () => (bool)canRemove : null,
                VerifyFixedHeight = (string?)row["verify"] switch { "never" => _ => false, "even" => height => height % 2 == 0, _ => null },
                OnFixedLegendFailure = row["onFailure"] is null ? null : (diagnostic, height, offersHeight) =>
                {
                    calls.Add(new JsonObject { ["height"] = height, ["offersHeight"] = offersHeight });
                    return diagnostic with { SupportedFixes = [.. diagnostic.SupportedFixes, $"callback saw {Js.Num(height)} {(offersHeight ? "true" : "false")}"] };
                },
            };
            var got = Outcome(() => Legend.MeasureLegend(new DiagnosticSink(), LegendEntries(fx, "long", "longest"), layout));
            Assert.True(Text(row["out"]) == Text(got), $"{row["name"]}\n{Text(row["out"])}\n{Text(got)}");
            Assert.Equal(Text(row["calls"]), Text(calls));
        }
    }

    [Fact] public void FindReadableLegendAxisWidth_probes_as_node_does()
    {
        foreach (var row in Fx("legend")["axisWidth"]!.AsArray())
        {
            var overhead = (double)row!["canvasOverhead"]!;
            var probed = new JsonArray();
            Func<double, (double[] ViewBox, bool Fits)> canvas = (string)row["canvas"]! switch
            {
                "always" => w => ([w + overhead, 400], true), "never" => w => ([w + overhead, 400], false), "from900" => w => ([w + overhead, 400], w >= 900),
                "tall" => w => ([w + overhead, 1400], w >= 700), "grows" => w => ([w * 1.5 + overhead, 500], w >= 800), _ => w => ([w + overhead, double.NaN], true),
            };
            var (readableWidth, probes) = Legend.FindReadableLegendAxisWidth((double)row["axisWidth"]!, overhead,
                width => { probed.Add(width); var (viewBox, fits) = canvas(width); return (viewBox, fits); },
                (double)row["sourceTextPx"]!, (double)row["readerMinimumTextPx"]!, (double)row["minimumCanvasHeight"]!);
            var name = row.ToJsonString();
            Assert.True(Js.Stringify(row["probed"]) == Js.Stringify(probed), name);
            Assert.True((double?)row["out"]!["readableWidth"] == readableWidth, name);
            Assert.True((int)row["out"]!["probes"]! == probes, name);
        }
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
