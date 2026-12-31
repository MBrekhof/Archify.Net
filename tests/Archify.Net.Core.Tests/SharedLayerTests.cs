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
            Func<JsonObject, bool>? repairs = (string?)options["repairs"] switch
            {
                "none" => _ => false, "absolute" => edit => edit.ContainsKey("labelAt"), "relative" => edit => !edit.ContainsKey("labelAt"), "all" => _ => true,
                "low" => edit => edit["labelAt"] is { } at ? (double)at[1]! > 110 : (double)edit["labelDy"]! < 0, _ => null,
            };
            double[] viewBox = [.. row["viewBox"]!.AsArray().Select(v => (double)v!)];
            var obstacles = row["obstacles"]?.AsArray().Select(BoxOf).ToList();
            var got = Geometry.MeasureLabelObstacleFix(label, (double)row["lx"]!, (double)row["ly"]!, obstacle, "component", viewBox, obstacles,
                options["strictObstacles"] is not null, fits, options["exactOnly"] is not null, repairs);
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

    static Pt P(JsonNode? point) => new((double)point![0]!, (double)point[1]!);
    static JsonNode Fin(double value) => double.IsFinite(value) ? value : double.IsNaN(value) ? "NaN" : value > 0 ? "Infinity" : "-Infinity";
    static Dictionary<string, CrossingPath> CrossingPaths(JsonNode fx) => fx["paths"]!.AsObject().ToDictionary(p => p.Key, p =>
        RouteCrossings.PrepareCrossingPath(p.Value!["commands"]!.AsArray().Select(c => new PathCommand(P(c!["start"]), P(c["end"]),
            c["control"] is { } control ? P(control) : null, (int?)c["sourceSegment"], (int?)c["nextSourceSegment"]))));
    static JsonArray Hits(IEnumerable<CrossingHit> hits) => [.. hits.Select(hit => (JsonNode)new JsonObject
        { ["point"] = new JsonArray(hit.Point.X, hit.Point.Y), ["leftSegment"] = hit.LeftSegment, ["rightSegment"] = hit.RightSegment })];

    [Fact] public void PrepareCrossingPath_matches_node()
    {
        var fx = Fx("route-crossings");
        foreach (var (name, path) in CrossingPaths(fx))
        {
            var got = new JsonArray([.. path.Segments.Select(s =>
            {   // key order of `{ ...command, [end|start], control: undefined, box }`; JSON.stringify drops the undefined control
                var json = new JsonObject { ["start"] = new JsonArray(s.Start.X, s.Start.Y) };
                if (s.Control is { } control) json["control"] = new JsonArray(control.X, control.Y);
                json["end"] = new JsonArray(s.End.X, s.End.Y);
                if (s.SourceSegment is { } source) json["sourceSegment"] = source;
                if (s.NextSourceSegment is { } next) json["nextSourceSegment"] = next;
                json["box"] = new JsonArray([.. s.Box.Select(v => (JsonNode)v)]);
                return (JsonNode)json;
            })]);
            static string Sorted(JsonNode? node) => Js.Stringify(new JsonArray([.. node!.AsArray().Select(s =>
                (JsonNode)new JsonObject(s!.AsObject().OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))))]));
            Assert.True(Sorted(fx["paths"]![name]!["segments"]) == Sorted(got), name);
            Assert.True(Js.Stringify(fx["paths"]![name]!["bounds"]) == Js.Stringify(new JsonArray([.. path.Bounds.Select(Fin)])), name);
        }
    }

    [Fact] public void VisibleCrossings_match_node()
    {
        var fx = Fx("route-crossings");
        var paths = CrossingPaths(fx);
        var withHits = 0;
        foreach (var row in fx["crossings"]!.AsArray())
        {
            var (left, right) = (paths[(string)row![0]!], paths[(string)row[1]!]);
            var name = $"{row[0]} x {row[1]}";
            var all = Hits(RouteCrossings.VisibleCrossings(left, right));
            Assert.True(Js.Stringify(row[2]) == Js.Stringify(all), $"{name}\n{Js.Stringify(row[2])}\n{Js.Stringify(all)}");
            Assert.True(Js.Stringify(row[3]) == Js.Stringify(Hits(RouteCrossings.VisibleCrossings(left, right, 1))), name);
            if (all.Count > 0) withHits++;
        }
        Assert.True(withHits >= 40, $"only {withHits} pairs cross");
        foreach (var row in fx["budgets"]!.AsArray())
        {
            var (calls, budget) = (0, (int)row![2]!);
            var hits = RouteCrossings.VisibleCrossings(paths[(string)row[0]!], paths[(string)row[1]!], double.PositiveInfinity, () => ++calls <= budget);
            Assert.True((int)row[3]! == calls && Js.Stringify(row[4]) == Js.Stringify(Hits(hits)), $"{row[0]} x {row[1]} budget {budget}: {calls} calls, expected {row[3]}");
        }
    }

    [Fact] public void Drawn_path_clearance_matches_node()
    {
        var fx = Fx("route-crossings");
        var paths = CrossingPaths(fx);
        Rect RectOf(JsonNode? r) => new((double)r!["x"]!, (double)r["y"]!, (double)r["width"]!, (double)r["height"]!);
        var rects = fx["rects"]!.AsArray().Select(RectOf).ToList();
        foreach (var row in fx["clearance"]!.AsArray())
        {
            var (path, rect, limit) = (paths[(string)row![0]!], rects[(int)row[1]!], (double?)row[2]);
            var name = $"{row[0]} rect {row[1]} limit {row[2]}";
            Assert.True(Js.Stringify(row[3]) == Js.Stringify(Fin(RouteCrossings.DrawnPathRectClearance(path, rect, limit ?? double.PositiveInfinity))), name);
            Assert.True((bool)row[4]! == RouteCrossings.DrawnPathViolatesClearance(path, rect, limit ?? 6), name);
        }
        foreach (var row in fx["pinned"]!.AsArray())
        {
            PinnedLabelScene<string> Scene(JsonNode? scene)
            {
                var map = new JsMap<string, CrossingPath>();
                foreach (var pathName in scene!["names"]!.AsArray()) map.Set(string.Intern((string)pathName!), paths[(string)pathName!]);
                return new(RectOf(scene["rect"]), (double)scene["distance"]!, map);
            }
            // The port compares routes by reference (`route === owner` on route objects); interned names are one object per name.
            var owner = string.Intern((string)row!["owner"]!);
            Assert.True((bool)row["competitor"]! == RouteCrossings.HasNewPinnedLabelCompetitor(owner, Scene(row["before"]), Scene(row["after"])), row.ToJsonString());
            double[][] strokes = [[0.5, 20], [12, 40], [0.5, 3]];
            Assert.Equal(row["fits"]!.AsArray().Select(f => (bool)f!), strokes.Select(s => RouteCrossings.PinnedLabelFitsNewRoute(owner, Scene(row["after"]), s[0], s[1])));
        }
    }

    [Fact] public void SvgTags_match_node()
    {
        var fx = Fx("svg-tags");
        foreach (var row in fx["tokens"]!.AsArray())
        {
            var got = new JsonArray([.. SvgTags.SvgTagToken.Matches((string)row![0]!).Select(m => (JsonNode)new JsonArray(m.Index, m.Value,
                m.Groups[1].Success ? m.Groups[1].Value : null, m.Groups[2].Success ? m.Groups[2].Value : null))]);
            Assert.True(Js.Stringify(row[1]) == Js.Stringify(got), (string)row[0]!);
        }
        foreach (var row in fx["selfClosing"]!.AsArray())
            Assert.True((bool)row![1]! == SvgTags.IsSelfClosingTag((string)row[0]!), (string)row[0]!);
        foreach (var row in fx["attrs"]!.AsArray())
        {
            var tag = (string)row![0]!;
            Assert.True(Js.Stringify(row[1]) == Js.Stringify(new JsonArray([.. SvgTags.HtmlSvgAttrEntries(tag).Select(e => (JsonNode)new JsonArray(e.Key, e.Value, e.Name))])), tag);
            Assert.True(Js.Stringify(row[2]) == Js.Stringify(new JsonArray([.. SvgTags.ParseHtmlSvgAttrs(tag).OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => (JsonNode)new JsonArray(p.Key, p.Value))])), tag);
        }
        foreach (var row in fx["numericReferences"]!.AsArray())
            Assert.Equal((string)row![1]!, SvgTags.DecodeNumericReferences((string)row[0]!));
        Assert.Null(SvgTags.ParseSvgNumberList(null));
        foreach (var row in fx["numberLists"]!.AsArray())
            Assert.True(Js.Stringify(row![1]) == Js.Stringify(SvgTags.ParseSvgNumberList((string)row[0]!) is { } list ? new JsonArray([.. list.Select(v => (JsonNode)v)]) : null),
                Js.Stringify(row[0]));
        foreach (var row in fx["lengths"]!.AsArray())
        {
            Assert.True(Js.Stringify(row![1]) == Js.Stringify(Fin(SvgTags.ParseSvgLength((string?)row[0]))), Js.Stringify(row[0]));
            Assert.True(Js.Stringify(row[2]) == Js.Stringify(Fin(SvgTags.ParseSvgLength((string?)row[0], 200))), Js.Stringify(row[0]));
        }
        foreach (var row in fx["viewports"]!.AsArray())
        {
            static JsonArray Viewport(double[] viewport) => [.. viewport.Select(Fin)];
            var got = new JsonArray([.. SvgTags.SvgTagsWithViewports((string)row![0]!).Select(entry =>
            {
                var chain = new JsonArray();
                for (var context = entry.Parent; context is not null; context = context.Parent) chain.Add(new JsonArray(context.Name, context.Tag, Viewport(context.Viewport)));
                return (JsonNode)new JsonArray(entry.Token.Index, entry.Token.Value, Viewport(entry.Viewport), chain);
            })]);
            Assert.True(Js.Stringify(row[1]) == Js.Stringify(got), $"{row[0]}\n{Js.Stringify(row[1])}\n{Js.Stringify(got)}");
        }
    }

    static JsonNode? MarkerJson(ArrowheadMarker? marker) => marker is null ? null : new JsonObject
    {
        ["points"] = Points(marker.Points),
        ["bounds"] = new JsonObject { ["x"] = Fin(marker.Bounds.X), ["y"] = Fin(marker.Bounds.Y), ["width"] = Fin(marker.Bounds.Width), ["height"] = Fin(marker.Bounds.Height) },
    };
    static List<PathCommand>? Commands(JsonNode? commands) => commands?.AsArray().Select(c => new PathCommand(P(c!["start"]), P(c["end"]),
        c["control"] is { } control ? P(control) : null, (int?)c["sourceSegment"], (int?)c["nextSourceSegment"])).ToList();
    static ArrowheadMarker? MarkerOf(JsonNode? json) => json is null ? null : new([.. json["points"]!.AsArray().Select(P)], new Rect(
        (double)json["bounds"]!["x"]!, (double)json["bounds"]!["y"]!, (double)json["bounds"]!["width"]!, (double)json["bounds"]!["height"]!));

    [Fact] public void Arrowhead_geometry_matches_node()
    {
        var fx = Fx("arrowhead");
        foreach (var row in fx["approach"]!.AsArray())
        {
            var commands = Commands(row![0]);
            var approach = Arrowhead.MarkerApproach(commands);
            var got = approach is { } a ? new JsonObject { ["start"] = new JsonArray(a.Start.X, a.Start.Y), ["end"] = new JsonArray(a.End.X, a.End.Y) } : null;
            Assert.True(Js.Stringify(row[1]) == Js.Stringify(got), Js.Stringify(row[0]));
            Assert.True(Js.Stringify(row[2]) == Js.Stringify(MarkerJson(Arrowhead.ArrowheadForPath(commands, 1.5))), Js.Stringify(row[0]));
        }
        var definitions = fx["triangleDefinitions"]!.AsArray().Select(d => d switch
        {
            null => null,
            JsonValue => Arrowhead.StandardArrowhead,
            _ when d["empty"] is not null => new ArrowheadDefinition(double.NaN, double.NaN, double.NaN, double.NaN, null, null, Empty: true),
            _ => new ArrowheadDefinition((double)d["scaleX"]!, d["scaleY"] is JsonValue sy && sy.TryGetValue<string>(out _) ? double.PositiveInfinity : (double)d["scaleY"]!,
                (double)d["refX"]!, (double)d["refY"]!, (string)d["markerUnits"]!, (double?)d["angle"], d["points"]?.AsArray().Select(P).ToList()),
        }).ToList();
        foreach (var row in fx["triangles"]!.AsArray())
        {
            var got = Arrowhead.ArrowheadTriangle(row![1] is { } tip ? P(tip) : null, row[2] is { } before ? P(before) : null, (double)row[3]!, definitions[(int)row[0]!]);
            Assert.True(Js.Stringify(row[4]) == Js.Stringify(MarkerJson(got)), $"{row.ToJsonString()}\n{Js.Stringify(MarkerJson(got))}");
        }
        var markers = fx["coverMarkers"]!.AsArray().Select(MarkerOf).ToList();
        var labels = new List<LabelRect>();
        foreach (var row in fx["covers"]!.AsArray())
        {
            var r = row![0]!;
            var rect = new Rect((double)r["x"]!, (double)r["y"]!, (double)r["width"]!, (double)r["height"]!);
            Assert.True(Js.Stringify(row[1]) == Js.Stringify(new JsonArray([.. markers.Select(m => (JsonNode)Arrowhead.MaskCoversArrowhead(rect, m))])), row.ToJsonString());
            labels.Add(new LabelRect { Relation = new JsonObject(), RelationIndex = labels.Count == 3 ? null : labels.Count, X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height });
        }
        Assert.Equal(fx["maskPairs"]!.AsArray().Select(p => (string)p!),
            Arrowhead.LabelArrowheadMaskPairs(labels, [.. markers.Select((m, index) => (m, 10 + index))]));
    }

    [Fact] public void Arrowhead_marker_definitions_match_node()
    {
        var (valid, invalid, empty, clipped, chevrons) = (0, 0, 0, 0, 0);
        foreach (var row in Fx("arrowhead")["markers"]!.AsArray())
        {
            var svg = (string)row![0]!;
            var got = new JsonArray();
            foreach (var (id, marker) in Arrowhead.ArrowheadMarkerDefinitions(svg).Entries)
            {
                JsonNode? json = null;
                if (marker is { Empty: true }) { json = new JsonObject { ["empty"] = true }; empty++; }
                else if (marker is not null)
                {   // { ...geometry, refX, refY, markerUnits, angle, [hull] }
                    var o = new JsonObject { ["scaleX"] = marker.ScaleX, ["scaleY"] = marker.ScaleY };
                    if (marker.Points is { } points) { o["points"] = Points(points); clipped++; }
                    (o["refX"], o["refY"], o["markerUnits"], o["angle"]) = (marker.RefX, marker.RefY, marker.MarkerUnits, marker.Angle);
                    if (marker.Hull is { } hull) { o["hull"] = Points(hull); chevrons++; }
                    json = o;
                    valid++;
                }
                else invalid++;
                got.Add(new JsonArray(id, json));
            }
            Assert.True(Js.Stringify(row[1]) == Js.Stringify(got), $"{svg}\n{Js.Stringify(row[1])}\n{Js.Stringify(got)}");
            var scales = new JsonArray([.. Arrowhead.FixedArrowheadScales(svg).Entries.Select(e => (JsonNode)new JsonArray(e.Key, e.Value))]);
            Assert.True(Js.Stringify(row[2]) == Js.Stringify(scales), svg);
        }
        Assert.True(valid >= 60 && invalid >= 60 && empty >= 20 && clipped >= 8 && chevrons >= 6, $"valid {valid}, invalid {invalid}, empty {empty}, clipped {clipped}, chevrons {chevrons}");
    }

    [Fact] public void Route_ink_clearance_matches_node()
    {
        var fx = Fx("route-proposal-clearance");
        foreach (var row in fx["strokeWidths"]!.AsArray())
        {
            Assert.True((double)row![1]! == RouteProposalClearance.PaintedRouteStrokeWidth(row[0]!.AsObject(), 1.25), row.ToJsonString());
            Assert.True((double)row[2]! == RouteProposalClearance.PaintedRouteStrokeWidth(row[0]!.AsObject(), 1.25, true), row.ToJsonString());
        }
        var (clear, blocked) = (0, 0);
        foreach (var scene in fx["scenes"]!.AsArray())
        {
            var name = (string)scene!["name"]!;
            var segments = Commands(scene["segments"])!;
            var (stroke, markerStroke) = ((double)scene["stroke"]!, (double?)scene["markerStroke"]);
            var nodes = scene["nodes"]!.AsArray().Select(BoxOf).ToList();
            var frames = scene["frames"]!.AsArray().Select(f => (string?)f!["shape"] == "line"
                ? new Frame(0, 0, 0, 0, Shape: "line", Start: P(f["start"]), End: P(f["end"]))
                : new Frame((double)f["x"]!, (double)f["y"]!, (double)f["width"]!, (double)f["height"]!, (double?)f["radius"] ?? 0)).ToList();
            var labels = scene["labels"]!.AsArray().Select(l => new RouteInkLabel(
                new Rect((double)l!["rect"]!["x"]!, (double)l["rect"]!["y"]!, (double)l["rect"]!["width"]!, (double)l["rect"]!["height"]!),
                (bool?)l["belongsToRoute"] ?? false, (bool?)l["mayInterrupt"] ?? false)).ToList();
            double[]? viewBox = scene["viewBox"]?.AsArray().Select(v => (double)v!).ToArray();
            var requireMarkerStub = (bool?)scene["requireMarkerStub"] ?? true;
            var (from, to) = ((string?)scene["from"], (string?)scene["to"]);
            var ink = RouteProposalClearance.PrepareRouteInk(segments, stroke, markerStroke);
            Assert.True(Js.Stringify(scene["marker"]) == Js.Stringify(MarkerJson(ink.Marker)), name);
            Assert.True((bool)scene["raw"]! == RouteProposalClearance.RouteInkStaysClear(segments, stroke, markerStroke, from, to, nodes, frames, labels, viewBox, requireMarkerStub), $"{name} raw");
            Assert.True((bool)scene["prepared"]! == RouteProposalClearance.RouteInkStaysClear(ink, from, to, nodes, frames, labels, viewBox, requireMarkerStub), $"{name} prepared");
            if ((bool)scene["raw"]!) clear++; else blocked++;
        }
        Assert.True(clear >= 12 && blocked >= 12, $"clear {clear}, blocked {blocked}");
    }

    [Fact] public void Reference_candidates_match_node()
    {
        var fx = Fx("reference-candidates");
        foreach (var row in fx["edits"]!.AsArray())
            Assert.True((bool)row![2]! == ReferenceCandidates.OneEditAway((string)row[0]!, (string)row[1]!), row.ToJsonString());
        foreach (var row in fx["sizes"]!.AsArray())
            Assert.True((int)row![1]! == ReferenceCandidates.ReferenceSceneSize(row[0]!.AsObject()), row.ToJsonString());
        static string Names(IEnumerable<string> ids) => string.Join("|", ids);
        foreach (var row in fx["candidates"]!.AsArray())
        {
            var find = ReferenceCandidates.For([.. row![0]!.AsArray().Select(id => (string)id!)], (int)row[1]!);
            foreach (var ask in row[2]!.AsArray())
                Assert.True(Names(ask![1]!.AsArray().Select(id => (string)id!)) == Names(find((string?)ask[0])), $"{row[1]} {ask.ToJsonString()}");
        }
        foreach (var scene in fx["parents"]!.AsArray())
        {
            var parents = new JsMap<string, string?>();
            foreach (var node in scene!["nodes"]!.AsArray()) parents.Set((string)node!["id"]!, (string?)node["parent"]);
            var find = ReferenceCandidates.ForParents(parents, scene["duplicates"]!.AsArray().Select(id => (string)id!).ToHashSet(), (int)scene["size"]!);
            foreach (var result in scene["results"]!.AsArray())
                Assert.True(Names(result![1]!.AsArray().Select(id => (string)id!)) == Names(find((string?)result[0]!["id"], (string?)result[0]!["parent"])), $"{scene["size"]} {result.ToJsonString()}");
        }
        foreach (var row in fx["translations"]!.AsArray())
        {
            var (unknownKeys, mismatches) = LocaleCatalog.ValidateTranslations(row![0] as JsonObject);
            Assert.True(Names(row[1]!.AsArray().Select(k => (string)k!)) == Names(unknownKeys), row.ToJsonString());
            Assert.True(Names(row[2]!.AsArray().Select(k => (string)k!)) == Names(mismatches.Select(m => m.Key)), row.ToJsonString());
        }
    }

    [Fact] public void SortShort_matches_v8_under_a_comparator_that_is_no_order()
    {
        foreach (var row in Fx("v8-short-sort")["rows"]!.AsArray())
        {
            var table = row!["table"]!.AsArray().Select(cells => cells!.AsArray().Select(c => c!.GetValueKind() == System.Text.Json.JsonValueKind.String ? double.NaN : (double)c).ToArray()).ToArray();
            var order = Enumerable.Range(0, table.Length).ToArray();
            RouteCrossings.SortShort(order, (a, b) => table[a][b]);
            Assert.True(Js.Stringify(row["sorted"]) == Js.Stringify(new JsonArray([.. order.Select(i => (JsonNode)i)])), row.ToJsonString());
        }
    }

    [Fact] public void Automatic_label_placement_matches_node()
    {
        var fx = Fx("automatic-labels");
        Assert.Equal((double)fx["fallbackDistance"]!, AutomaticLabels.FallbackLabelRouteDistance(new Rect(0, 0, 0, 16)));
        var log = 0; // the same running hash of callback calls as alNote in the capture
        void Note(double value) { var r = Js.Round(value * 8); log = double.IsNaN(r) ? 0 : unchecked((int)(unchecked(log * 31) + (long)r)); }
        Func<LabelRect, bool>? Logged(string key, JsonNode? name)
        {
            var predicate = Predicate(name);
            return predicate is null ? null : rect => { Note(key.Length); Note(rect.X); Note(rect.Y); Note(rect.Width); Note(rect.Height); return predicate(rect); };
        }
        static Func<LabelRect, bool>? Predicate(JsonNode? name) => (string?)name switch
        {
            null => null,
            "odd" => rect => rect.RelationIndex % 2 == 1,
            "even" => rect => rect.RelationIndex % 2 == 0,
            "lowHalf" => rect => rect.Y >= 150,
            "narrow" => rect => rect.Width <= 70,
            "all" => _ => true,
            "none" => _ => false,
            "frameBand" => rect => rect.X < 160 && rect.X + rect.Width > 140,
            "shaft" => rect => rect.RelationIndex % 3 == 0 && rect.Y < 200,
            "leftThird" => rect => rect.X < 200,
            var other => throw new InvalidOperationException(other),
        };
        // alFrame's four borders, as the capture's clearanceBorders: 'frame' builds them.
        var (fx0, fy0, fw, fh) = (150.0, 100.0, 300.0, 200.0);
        Segment[] frameBorders =
        [
            new(new(fx0, fy0), new(fx0 + fw, fy0)), new(new(fx0 + fw, fy0), new(fx0 + fw, fy0 + fh)),
            new(new(fx0 + fw, fy0 + fh), new(fx0, fy0 + fh)), new(new(fx0, fy0 + fh), new(fx0, fy0)),
        ];
        var variants = fx["variants"]!.AsArray();
        var rowIndex = 0;
        foreach (var row in fx["rows"]!.AsArray())
        {
            var scene = row!["scene"]!;
            var labels = scene["labels"]!.AsArray().Select(l => new LabelRect
            {
                Relation = l!["relation"]!.AsObject(), RelationIndex = (int)l["relationIndex"]!, Label = (string)l["label"]!,
                X = (double)l["x"]!, Y = (double)l["y"]!, Width = (double)l["width"]!, Height = (double)l["height"]!, Lx = (double?)l["lx"], Ly = (double?)l["ly"],
            }).ToList();
            var routes = scene["routes"]!.AsArray().Select(r => new LabelRoute((int)r!["relationIndex"]!, [.. r["points"]!.AsArray().Select(P)])).ToList();
            var components = scene["components"]!.AsArray().Select(BoxOf).ToList();
            var titles = scene["titles"]!.AsArray().Select(r => new Rect((double)r!["x"]!, (double)r["y"]!, (double)r["width"]!, (double)r["height"]!)).ToList();
            double[] viewBox = [.. scene["viewBox"]!.AsArray().Select(v => (double)v!)];
            for (var v = 0; v < variants.Count; v++)
            {
                var o = variants[v]!;
                // alData: an arrowheadTriangle of stroke s at every route's end, an s-by-s zone centred on both ends, the frame.
                var arrowheads = (double?)o["arrowheads"] is { } stroke
                    ? routes.Select(r => new LabelArrowhead(r.RelationIndex, Arrowhead.ArrowheadTriangle(r.Points[^1], r.Points[^2], stroke, Arrowhead.StandardArrowhead))).ToList()
                    : null;
                JsMap<int, IReadOnlyList<Rect>>? protectedEndpoints = null;
                if ((double?)o["protectedEndpoints"] is { } size)
                {
                    protectedEndpoints = new();
                    foreach (var r in routes)
                        protectedEndpoints.Set(r.RelationIndex, [.. new[] { r.Points[0], r.Points[^1] }.Select(p => new Rect(p.X - size / 2, p.Y - size / 2, size, size))]);
                }
                JsMap<int, IReadOnlyList<Rect>>? blockedShafts = null;
                if ((double?)o["blockedShafts"] is { } across)
                {
                    blockedShafts = new();
                    foreach (var r in routes)
                        blockedShafts.Set(r.RelationIndex, [.. r.Points.Zip(r.Points.Skip(1)).Where(s => s.First.X == s.Second.X || s.First.Y == s.Second.Y).Select(s => new Rect(
                            Math.Min(s.First.X, s.Second.X) - across / 2, Math.Min(s.First.Y, s.Second.Y) - across / 2, Math.Abs(s.Second.X - s.First.X) + across, Math.Abs(s.Second.Y - s.First.Y) + across))]);
                }
                void NoteRect(double id, Rect rect) { Note(id); Note(rect.X); Note(rect.Y); Note(rect.Width); Note(rect.Height); }
                Func<Rect, int?, Func<LabelRect, bool>>? strokeForBand = Predicate(o["coversRouteStrokeForBand"]) is { } covers
                    ? (band, relationIndex) => { NoteRect(24 + relationIndex!.Value, band); return rect => { NoteRect(25, rect); return covers(rect); }; } : null;
                Func<LabelRect, IReadOnlyList<Pt>?>? preferredPositions = (bool?)o["preferredPositions"] == true ? label =>
                {
                    NoteRect(18, label);
                    return label.RelationIndex % 3 == 2 ? null : [new(label.Lx ?? double.NaN, (label.Ly ?? double.NaN) - 24), new((label.Lx ?? double.NaN) + 45, label.Ly ?? double.NaN)];
                } : null;
                log = 0;
                var placed = AutomaticLabels.PlaceAutomaticLabels(labels, routes, components, titles, viewBox, (double?)o["placementBottom"],
                    (bool?)o["fallbackRing"] ?? true, (bool?)o["keepFallbackNearRoute"] ?? false, (bool?)o["gridSweep"] ?? false,
                    (double?)o["maxOwnRouteDistance"] ?? double.PositiveInfinity, Logged("canMove", o["canMove"]), Logged("allowsPlacement", o["allowsPlacement"]), Logged("requiresPlacement", o["requiresPlacement"]),
                    protectedEndpoints, (bool?)o["onlyProtectedEndpoints"] ?? false, arrowheads,
                    (string?)o["clearanceBorders"] == "frame" ? frameBorders : null, (double?)o["ownershipMargin"] ?? 0,
                    (bool?)o["repairOwnership"] ?? false, (bool?)o["searchBand"] ?? false,
                    Logged("coversRouteStroke", o["coversRouteStroke"]), Logged("coversOwnShaft", o["coversOwnShaft"]), Logged("coversFrame", o["coversFrame"]),
                    (bool?)o["preferShaftAttachment"] ?? false, strokeForBand, blockedShafts, (bool?)o["pureBandChecks"] ?? false, (bool?)o["preferClearOwnerSide"] ?? false, preferredPositions);
                Assert.True((int)row["calls"]![v]! == log, $"row {rowIndex} variant {o.ToJsonString()}: callback calls differ");
                var got = new JsonArray([.. placed.Select((rect, index) => (JsonNode)new JsonObject
                    { ["same"] = ReferenceEquals(rect, labels[index]), ["x"] = rect.X, ["y"] = rect.Y, ["lx"] = rect.Lx, ["ly"] = rect.Ly })]);
                Assert.True(Js.Stringify(row["results"]![v]) == Js.Stringify(got), $"row {rowIndex} variant {o.ToJsonString()}\n{Js.Stringify(row["results"]![v])}\n{Js.Stringify(got)}");
            }
            rowIndex++;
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
