using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// PORT-052: the shared routing modules of v3.5.0 against Node rows (tools/routing-rows.mjs → fixtures/js/routing.json).
public class SharedRoutingTests
{
    static readonly JsonObject Rows = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Fixture("js/routing.json")));

    static JsonNode Fin(double value) => double.IsFinite(value) ? JsonValue.Create(value) : JsonValue.Create(Js.Num(value));
    static JsonArray Doubles(IEnumerable<double> values) => [.. values.Select(v => (JsonNode)v)];
    static JsonArray A(IEnumerable<JsonNode?> values) => new([.. values]);
    static void Same(JsonNode? expected, JsonNode? actual, string what)
    {
        var (e, a) = (expected is null ? "null" : Js.Stringify(expected), actual is null ? "null" : Js.Stringify(actual));
        Assert.True(e == a, $"{what}\nnode {e}\nport {a}");
    }
    static Box BoxOf(JsonNode? o)
    {
        var box = new Box { Id = (string)o!["id"]!, X = (double)o["x"]!, Y = (double)o["y"]!, Width = (double)o["width"]!, Height = (double)o["height"]!, Source = o.AsObject() };
        (box.Cx, box.Cy) = ((double)o["cx"]!, (double)o["cy"]!);
        return box;
    }
    static ChannelMeasure Measure(JsonObject edge)
    {
        var m = edge["m"]!;
        return new((double)m["width"]!, (double)m["height"]!, m["parts"]?.AsArray().Select(p => (string)p!).ToList(), (double?)m["labelPitch"], (double?)m["portPitch"], (bool?)m["labelAtEnd"] ?? false);
    }
    static List<JsonObject> Edges(JsonNode row) => [.. row["edges"]!.AsArray().Select(e => e!.AsObject())];
    static JsonNode Track(ChannelTrack t, List<JsonObject> edges) => new JsonArray((double)edges.IndexOf(t.Edge), (double)t.Sign, t.Across, t.LabelAtEnd, t.Distance, t.Start, t.End);
    static JsonNode?[] Route(ChannelPath r) =>
    [
        r.FromSide, r.ToSide, A(r.Points.Select(p => (JsonNode)new JsonArray(p.X, p.Y))), r.Label.Lx, r.Label.Ly, r.Label.X, r.Label.Y, r.Label.Width, r.Label.Height,
        r.Label.Parts is { } parts ? A(parts.Select(p => (JsonNode)p)) : null, r.Segment is { } segment ? (double)segment : null,
    ];

    [Fact] public void Side_channels_match_node()
    {
        foreach (var row in Rows["channels"]!.AsArray())
        {
            var (nodes, edges) = (row!["nodes"]!.AsArray().Select(BoxOf).ToList(), Edges(row));
            var plan = SideChannels.Side(nodes, edges, Measure);
            Same(row["tracks"], A(plan.Channels.Values.Select(t => Track(t, edges))), "tracks");
            Same(row["extents"], Doubles(plan.Extents), "extents");
            Same(row["cardWidth"], plan.CardWidth, "card width");
            Same(row["heights"], Doubles(nodes.Select(n => n.Height)), "heights");
            Same(row["routes"], A(plan.Channels.Values.Select(t => (JsonNode)new JsonArray(Route(SideChannels.Route(t, nodes[t.A], nodes[t.B]))))), "routes");
        }
    }

    [Fact] public void Paired_channels_match_node()
    {
        foreach (var row in Rows["paired"]!.AsArray())
        {
            var banks = row!["banks"]!.AsArray().Select(bank => (IReadOnlyList<Box>)bank!.AsArray().Select(BoxOf).ToList()).ToList();
            var (edges, variant) = (Edges(row), row["variant"]!.AsArray());
            var rail = variant[0]!.GetValueKind() == System.Text.Json.JsonValueKind.String ? SharedRail.Right : (bool)variant[0]! ? SharedRail.Left : SharedRail.None;
            var options = variant.Count > 1 ? variant[1] : null;
            var plan = SideChannels.Paired(banks, edges, Measure, rail, (bool?)options?["ordered"], (bool?)options?["tight"] ?? false);
            var what = variant.ToJsonString();
            Same(row["tracks"], A(plan.Channels.Values.Select(t => Track(t, edges))), what);
            Same(row["extents"], Doubles(plan.Extents), what);
            Same(new JsonArray(row["gap"]!.DeepClone(), row["cardWidth"]!.DeepClone()), new JsonArray(plan.Gap, plan.CardWidth), what);
            Same(row["heights"], A(banks.Select(bank => (JsonNode)Doubles(bank.Select(n => n.Height)))), what);
            var boxes = banks.SelectMany(bank => bank).ToDictionary(n => n.Id);
            SideChannels.RefineTracks(plan.Channels, plan.Gap, id => boxes[id].Cy);
            Same(row["refined"], Doubles(plan.Channels.Values.Select(t => t.Distance)), what);
            Same(row["routes"], A(plan.Channels.Values.Select(t => (JsonNode)new JsonArray(Route(SideChannels.Route(t, boxes[t.From], boxes[t.To]))))), what);
        }
    }

    [Fact] public void Stacked_routes_match_node()
    {
        foreach (var row in Rows["stacks"]!.AsArray())
        {
            var (nodes, edges) = (row!["nodes"]!.AsArray().Select(BoxOf).ToList(), Edges(row));
            var plan = StackedRoutes.Plan(nodes, [.. row["spine"]!.AsArray().Select(id => (string)id!)], edges, Measure, (string?)row["initial"], row["limit"] is { } limit ? _ => (double)limit : null);
            Same(row["plan"], plan is null ? null : new JsonObject
            {
                ["right"] = plan.ContentRight, ["bottom"] = plan.ContentBottom,
                ["paths"] = A(plan.Paths.Entries.Select(e => (JsonNode)new JsonArray([(double)edges.IndexOf(e.Key), .. Route(e.Value)]))),
                ["cards"] = A(nodes.Select(n => (JsonNode)new JsonArray(n.X, n.Y, n.Width, n.Height, n.Cx, n.Cy))),
            }, $"initial {row["initial"]}, {edges.Count} edges");
        }
    }

    [Fact] public void Rounded_frame_crossings_match_node()
    {
        var frames = Rows["frames"]!.AsArray();
        foreach (var row in Rows["crossings"]!.AsArray())
        {
            var path = RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments([.. row![0]!.AsArray().Select(p => new Pt((double)p![0]!, (double)p[1]!))], 12));
            Same(row[1], Doubles(frames.Select(f => (double)RouteCrossings.CountRoundedRectCrossings(path, new((double)f!["x"]!, (double)f["y"]!, (double)f["width"]!, (double)f["height"]!), (double?)f["radius"] ?? 0))), row[0]!.ToJsonString());
        }
    }

    static string Svg(string name)
    {
        if (Rows["svgs"]![name] is { } own) return (string)own!;
        var row = Rows["drawings"]!.AsArray().Single(r => (string)r![0]! == name)!;
        return Fixtures.Lf(Fixtures.Upstream($"examples/{name}.html")).Substring((int)(double)row[1]!, (int)(double)row[2]!);
    }

    // JSON.stringify writes NaN as null.
    static JsonNode? NullNaN(JsonNode? node) => node switch
    {
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, NullNaN(p.Value)))),
        JsonArray a => new JsonArray([.. a.Select(NullNaN)]),
        JsonValue v when v.TryGetValue<double>(out var d) && !double.IsFinite(d) => null,
        _ => node?.DeepClone(),
    };

    [Fact] public void Layout_reports_match_node()
    {
        foreach (var (name, expected) in Rows["layouts"]!.AsObject()) Same(expected, NullNaN(LayoutReport.FromSvg(Svg(name), "sequence")), name);
        foreach (var row in Rows["boundary"]!.AsArray())
        {
            var b = row![0]!.AsObject();
            Same(row[1], LayoutReport.BoundaryBox(b, new((double)b["x"]!, (double)b["y"]!, (double)b["width"]!, (double)b["height"]!)), "boundary");
        }
        foreach (var row in Rows["drawings"]!.AsArray()) Same(row![3], NullNaN(LayoutReport.FromSvg(Svg((string)row[0]!), "x")), (string)row[0]!);
    }

    [Fact] public void Composition_costs_match_node()
    {
        foreach (var row in Rows["costs"]!.AsArray())
        {
            var diagram = row![2]!.DeepClone().AsObject();
            diagram["diagram_type"] = row[1]!.DeepClone();
            var r = row[4]!;
            var cost = CompositionChoice.Cost(Svg((string)row[0]!), diagram, row[3]!.AsObject(), new(Flow: r["flow"]?.AsArray(), StartLag: (double?)r["startLag"] ?? 0, Handoffs: (double?)r["handoffs"] ?? 0));
            var got = new JsonArray(new JsonArray("score", Fin(cost.Score)));
            if (cost.Coverage is { } coverage) got.Add(new JsonArray("coverage", Fin(coverage)));
            foreach (var (key, value) in new[] { ("crossings", cost.Crossings), ("bends", cost.Bends), ("length", cost.Length), ("stretch", cost.Stretch) }) got.Add(new JsonArray(key, Fin(value)));
            Same(row[5], got, $"{row[0]} {row[1]}");
        }
        foreach (var row in Rows["best"]!.AsArray())
        {
            var costs = row![0]!.AsArray().Select(c => new CompositionCost((double)c![1]!, null, (double)c[0]!, 0, 0, 0)).ToList();
            var best = CompositionChoice.Best(costs, cost => cost);
            Assert.Equal((int)(double)row[1]!, best is null ? -1 : costs.FindIndex(cost => ReferenceEquals(cost, best)));
        }
    }

    [Fact] public void Comment_only_ranges_match_node()
    {
        foreach (var row in Rows["comments"]!.AsArray())
        {
            var (name, content, expected) = ((string)row![0]!, (string)row[1]!, (string)row[2]!);
            var side = (int)Math.Sqrt(expected.Length);
            var got = string.Concat(Enumerable.Range(0, side * side).Select(i => RepositoryEvidence.IsCommentOrBlankRange(name, content, i / side, i % side) ? '1' : '0'));
            Assert.True(expected == got, $"{name}\nnode {expected}\nport {got}");
        }
    }
}
