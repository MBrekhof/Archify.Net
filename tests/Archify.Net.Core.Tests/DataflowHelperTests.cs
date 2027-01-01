using System.Text.Json.Nodes;
using Xunit;

namespace Archify.Net.Tests;

// label-capacity.mjs and joint-label-routing.mjs against Node (tools/capture-fixtures.mjs). Numbers compare as Js.Num strings;
// `same` flags pin object identity (R9).
public class DataflowHelperTests
{
    static JsonNode Load(string name) => JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture($"js/{name}")))!;
    static readonly JsonNode Capacity = Load("label-capacity.json");
    static readonly JsonArray Joint = Load("joint-label-routing.json").AsArray();

    static string N(JsonNode? n) => n is null ? "undefined" : Js.Num(n.D());
    static string N(double? v) => v is { } d ? Js.Num(d) : "undefined";
    static List<Pt> Points(JsonNode? n) => [.. n!.AsArray().Select(p => new Pt(p![0]!.D(), p[1]!.D()))];
    static string PointsKey(IEnumerable<Pt> points) => string.Join(";", points.Select(p => $"{Js.Num(p.X)},{Js.Num(p.Y)}"));
    static Rect RectOf(JsonNode n) => new(n["x"]!.D(), n["y"]!.D(), n["width"]!.D(), n["height"]!.D());

    static LabelRect Label(JsonNode n, JsonObject relation) => new()
    {
        Relation = relation, RelationIndex = (int)n["relationIndex"]!.D(), Label = n["label"]?.GetValue<string>(),
        X = n["x"]!.D(), Y = n["y"]!.D(), Width = n["width"]!.D(), Height = n["height"]!.D(),
        Lx = n["lx"]?.D(), Ly = n["ly"]?.D(), FitCaption = n["fitCaption"]?.GetValue<bool>() == true, Lines = n["lines"] is JsonArray lines ? [.. lines.Select(l => l!.GetValue<string>())] : null,
    };
    static string LabelKey(JsonNode n) => string.Join("|", N(n["relationIndex"]), n["label"]?.GetValue<string>() ?? "undefined",
        N(n["x"]), N(n["y"]), N(n["width"]), N(n["height"]), N(n["lx"]), N(n["ly"]),
        n["lines"] is JsonArray lines ? string.Join("\n", lines.Select(l => l!.GetValue<string>())) : "no-lines", n["relation"]?["id"]?.GetValue<string>() ?? "no-id");
    static string LabelKey(LabelRect r) => string.Join("|", N(r.RelationIndex), r.Label ?? "undefined",
        N(r.X), N(r.Y), N(r.Width), N(r.Height), N(r.Lx), N(r.Ly),
        r.Lines is { } lines ? string.Join("\n", lines) : "no-lines", r.Relation.Str("id") ?? "no-id");

    // ---- label-capacity.mjs --------------------------------------------------------------------------------------------

    public static IEnumerable<object[]> SizeRows() => Capacity["sizes"]!.AsArray().Select((_, i) => new object[] { i });

    [Theory, MemberData(nameof(SizeRows))]
    public void FlowLabelSize_matches_Node(int row)
    {
        var r = Capacity["sizes"]![row]!;
        var flow = r["flow"]!.AsObject();
        var size = r["lines"] is JsonArray lines
            ? LabelCapacity.FlowLabelSize(flow, [.. lines.Select(l => l!.GetValue<string>())])
            : LabelCapacity.FlowLabelSize(flow);
        Assert.Equal($"{N(r["size"]!["width"])}x{N(r["size"]!["height"])}", $"{Js.Num(size.Width)}x{Js.Num(size.Height)}");
        Assert.Equal(N(Capacity["flowLabelHeight"]), Js.Num(LabelCapacity.FlowLabelHeight));
        var fitted = LabelCapacity.FlowLabelSize(flow, r["lines"] is JsonArray rows ? [.. rows.Select(l => l!.GetValue<string>())] : null, fitCaption: true);
        Assert.Equal($"{N(r["fitted"]!["width"])}x{N(r["fitted"]!["height"])}", $"{Js.Num(fitted.Width)}x{Js.Num(fitted.Height)}");
    }

    [Fact]
    public void Caption_splits_match_Node()
    {
        foreach (var row in Capacity["captions"]!.AsArray())
        {
            var label = row!["label"]!.GetValue<string>();
            Assert.Equal(row["splits"]!.AsArray().Select(lines => string.Join("|", lines!.AsArray().Select(l => l!.GetValue<string>()))),
                LabelCapacity.FlowLabelSplits(label).Select(lines => string.Join("|", lines)));
            foreach (var fit in new[] { false, true })
            {
                var expected = row["balanced"]![fit ? 1 : 0];
                var actual = LabelCapacity.BalancedCaption(new() { ["label"] = label }, fit);
                Assert.Equal(expected is null ? "none" : $"{string.Join("|", expected["lines"]!.AsArray().Select(l => l!.GetValue<string>()))} {N(expected["width"])} {N(expected["height"])}",
                    actual is null ? "none" : $"{string.Join("|", actual.Lines)} {Js.Num(actual.Width)} {Js.Num(actual.Height)}");
            }
        }
    }

    [Fact]
    public void CallOutBlockedFlow_matches_Node()
    {
        foreach (var row in Capacity["callouts"]!.AsArray())
        {
            var (input, expected) = (row!["input"]!, row["output"]);
            var relation = input["label"]!["relation"]!.DeepClone().AsObject();
            var result = LabelCapacity.CallOutBlockedFlow([Label(input["label"]!, relation)], [(relation, Points(input["points"]))],
                [.. input["obstacles"]!.AsArray().Select(o => RectOf(o!))], [.. input["viewBox"]!.AsArray().Select(v => v!.D())], input["bottom"]!.D());
            static string Texts(JsonNode? n) => string.Join("|", n!.AsArray().Select(l => l!.GetValue<string>()));
            Assert.Equal(expected is null ? "none" : string.Join(" ; ", Texts(expected["lines"]), Texts(expected["detail"]),
                    string.Join(",", expected["leader"]!.AsArray().Select(N)), N(expected["x"]), N(expected["y"]), N(expected["width"]), N(expected["height"]), N(expected["lx"]), N(expected["ly"])),
                result is null ? "none" : string.Join(" ; ", string.Join("|", result.Lines!), string.Join("|", result.Detail!),
                    string.Join(",", result.Leader!.Select(Js.Num)), N(result.X), N(result.Y), N(result.Width), N(result.Height), N(result.Lx), N(result.Ly)));
        }
    }

    // ---- stage-rows, through-lanes, incoming-fans, row-bypasses, ordered-lanes: functions of a document ------------------

    static readonly JsonArray Leaves = Load("dataflow-leaves.json").AsArray();
    public static IEnumerable<object[]> LeafRows() => Leaves.Select((_, i) => new object[] { i });

    [Theory, MemberData(nameof(LeafRows))]
    public void Row_placement_matches_Node(int index)
    {
        var expected = Leaves[index]!;
        var doc = expected["doc"]!.DeepClone().AsObject();
        doc["meta"] = new JsonObject { ["title"] = "t" };
        var ctx = new RenderContext(DiagramType.Dataflow, doc, new RenderOptions());
        List<JsonObject> Objects(string key) => [.. doc[key]!.AsArray().Select(n => n!.AsObject())];
        var (bare, stages, flows) = (Objects("nodes"), Objects("stages"), Objects("flows"));
        var geometry = new DataflowGeometry(ctx, doc, "showcase");
        StageRowPlan Assign(bool compareStages) => StageRows.AssignStageRows(ctx, bare, flows, true, geometry.MeasureNode,
            DataflowCompilation.Layout.DiagramAreaTop, double.PositiveInfinity, compareStages: compareStages);
        int Of(JsonObject? flow) => flows.FindIndex(other => ReferenceEquals(other, flow));
        static JsonArray? At(List<JsonObject>? rows) => rows is null ? null : new([.. rows.Select(node =>
            node.Num("yOffset") is { } offset ? (JsonNode)$"{Js.Num(node.Row())}+{Js.Num(offset)}" : node.Row())]);
        static JsonArray Of2(IEnumerable<JsonNode?> items) => new([.. items]);
        static string Text(double? v) => v is { } d ? double.IsInfinity(d) ? d > 0 ? "Infinity" : "-Infinity" : Js.Num(d) : "-";
        var actual = new JsonObject();

        var plan = Assign(true);
        actual["baseline"] = At(plan.Baseline);
        actual["ordered"] = At(plan.Ordered);
        actual["unshifted"] = At(plan.Unshifted);
        var rows = plan.Ordered ?? plan.Baseline;
        var scene = new DataflowDoc(rows, stages, flows);
        var byId = DataflowTracks.ById(rows);
        var crossed = new JsMap<JsonObject, List<JsonObject>>();
        var crossings = 0;
        for (var i = 0; i < flows.Count; i++)
            for (var j = 0; j < i; j++)
            {
                var (a, b) = (flows[i], flows[j]);
                JsonObject af = byId.Get(a.From())!, at = byId.Get(a.To())!, bf = byId.Get(b.From())!, bt = byId.Get(b.To())!;
                if (bf.Stage() != af.Stage() || at.Stage() != af.Stage() + 1 || bt.Stage() != af.Stage() + 1 || (af.Row() - bf.Row()) * (at.Row() - bt.Row()) >= 0) continue;
                crossings++;
                foreach (var (x, y) in new[] { (a, b), (b, a) })
                {
                    if (!crossed.Has(x)) crossed.Set(x, []);
                    crossed.Get(x)!.Add(y);
                }
            }
        JsMap<string, Box> Boxes()
        {
            var boxes = new JsMap<string, Box>();
            foreach (var node in rows) boxes.Set(node.Id(), geometry.MeasureNode(node));
            return boxes;
        }
        var prior = new DataflowCompilation.BypassCapture { Boxes = Boxes(), Crossings = crossings, CrossedFlows = crossed };
        var grids = Of2(OrderedLanes.OrderedGrids(ctx, scene, (node, row) => geometry.MeasureNode(node, row), prior).Select(grid => (JsonNode?)new JsonObject
        {
            ["rows"] = At(grid.Rows),
            ["lanes"] = grid.Lanes is null ? null : Of2(grid.Lanes.Entries.Select(entry => (JsonNode?)new JsonArray(Of(entry.Key), entry.Value.FromSide, entry.Value.ToSide,
                Text(entry.Value.Y), Text(entry.Value.Source), Text(entry.Value.Target), Text(entry.Value.Reach), entry.Value.Wrap ?? "-", Text(entry.Value.Flank), entry.Value.Approach))),
            ["over"] = Of(grid.Over), ["outlet"] = Of(grid.Outlet), ["crossover"] = Of(grid.Crossover), ["compact"] = grid.Compact,
            ["outside"] = grid.Outside is null ? null : new JsonArray(Of(grid.Outside.Flow), grid.Outside.Side),
        }));
        var column = RowBypasses.CompactColumn(rows, scene, () => plan.Distribute?.Invoke());
        var turn = DataflowTracks.DiagonalExchange(scene);
        var fanBoxes = Boxes();
        var fanSides = IncomingFans.CenterFanStages(fanBoxes, flows);
        actual["distribute"] = At(plan.Distribute?.Invoke());
        actual["alternative"] = At(plan.Alternative?.Invoke());
        actual["local"] = At(Assign(false).Ordered);
        actual["through"] = Of2(new[] { false, true }.Select(reserve => (JsonNode?)Of2(ThroughLanes.ThroughLaneOrders(ctx, rows, scene, reserve).Select(order => (JsonNode?)At(order)))));
        actual["bridge"] = At(IncomingFans.BridgeRows(ctx, scene with { Nodes = bare }));
        actual["fans"] = Of2(new[] { 3, 4 }.Select(minimum => IncomingFans.Find(rows, flows, minimum) is not { } fans ? null
            : (JsonNode?)Of2(fans.Select(fan => (JsonNode?)new JsonArray(fan.Stage, fan.Direction, Of2(fan.Branches.Select(flow => (JsonNode?)Of(flow))))))));
        actual["fanSides"] = fanSides is null ? null : Of2(fanSides.Entries.Select(entry => (JsonNode?)new JsonArray(Of(entry.Key), entry.Value.FromSide, entry.Value.ToSide)));
        actual["fanCentres"] = fanSides is null ? null : Of2(fanBoxes.Values.Select(box => (JsonNode?)new JsonArray(box.Y, box.Cy)));
        var order = flows.ToList();
        if (column is not null) Js.Sort(order, column.Routing.CompareTies!);
        actual["column"] = column is null ? null : new JsonObject
        {
            ["rows"] = At(column.Rows), ["pairs"] = Of2(column.Routing.VerticalPairs!.Entries.Select(pair => (JsonNode?)new JsonArray(Of(pair.Key), Of(pair.Value)))),
            ["order"] = Of2(order.Select(flow => (JsonNode?)Of(flow))),
        };
        actual["turn"] = turn is null ? null : new JsonArray(Of(turn.Out), Of(turn.Back), turn.HubSide, turn.PeerSide, turn.Reverse, turn.Parallel);
        actual["crossings"] = crossings;
        actual["grids"] = grids;
        foreach (var (key, value) in expected.AsObject())
            if (key != "doc") Assert.Equal($"{key} {Js.Stringify(value)}", $"{key} {Js.Stringify(actual[key])}");
    }

    public static IEnumerable<object[]> SceneRows() => Capacity["scenes"]!.AsArray().Select(s => new object[] { s!["name"]!.GetValue<string>() });

    [Theory, MemberData(nameof(SceneRows))]
    public void WrapBlockedFlowLabels_matches_Node(string name)
    {
        var scene = Capacity["scenes"]!.AsArray().Single(s => s!["name"]!.GetValue<string>() == name)!;
        var input = scene["input"]!;
        var labels = input["labels"]!.AsArray().Select(l => Label(l!, l!["relation"]!.DeepClone().AsObject())).ToList();
        var components = input["components"]!.AsArray()
            .Select((c, i) => new Box { Id = $"c{i}", Source = [], X = c!["x"]!.D(), Y = c["y"]!.D(), Width = c["width"]!.D(), Height = c["height"]!.D() }).ToList();
        var result = LabelCapacity.WrapBlockedFlowLabels(
            labels: labels,
            routes: [.. input["routes"]!.AsArray().Select(r => new LabelRoute((int)r!["relationIndex"]!.D(), Points(r["points"])))],
            components: components,
            titles: [.. input["titles"]!.AsArray().Select(t => RectOf(t!))],
            viewBox: [.. input["viewBox"]!.AsArray().Select(v => v!.D())],
            placementBottom: input["placementBottom"]!.D());
        var expected = scene["output"]!.AsArray();
        Assert.Equal(expected.Count, result.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i]!["same"]!.GetValue<bool>(), ReferenceEquals(result[i], labels[i]));
            Assert.Equal(LabelKey(expected[i]!), LabelKey(result[i]));
            Assert.Same(labels[i].Relation, result[i].Relation);   // `{ ...label, ...shape }` keeps the relation object
        }
    }

    // ---- joint-label-routing.mjs ---------------------------------------------------------------------------------------

    static JsonObject Relation(JsonNode n)
    {
        var relation = new JsonObject();
        foreach (var key in new[] { "id", "label", "classification" }) if (n[key] is { } value) relation[key] = value.DeepClone();
        relation["from"] = n["from"]!.DeepClone();
        relation["to"] = n["to"]!.DeepClone();
        foreach (var (pin, value) in n["pins"]!.AsObject()) relation[pin] = value?.DeepClone();
        return relation;
    }

    public static IEnumerable<object[]> JointRows() => Joint.Select(r => new object[] { r!["name"]!.GetValue<string>() });

    [Theory, MemberData(nameof(JointRows))]
    public void RepairLabelRoutes_matches_Node(string name)
    {
        var row = Joint.Single(r => r!["name"]!.GetValue<string>() == name)!;
        var input = row["input"]!;
        var labels = input["labels"]!.AsArray().Select(l => Label(l!, Relation(l!["relation"]!))).ToList();
        var routes = input["routes"]!.AsArray()
            .Select(r => new RoutedRelation(Points(r!["points"]), Relation(r["relation"]!), (int)r["relationIndex"]!.D())).ToList();
        var sides = new Dictionary<JsonObject, (string?, string?)>(ReferenceEqualityComparer.Instance);
        foreach (var route in routes)
        {
            var side = input["sides"]![Js.Num(route.RelationIndex!.Value)]!;
            sides[route.Relation!] = (side["fromSide"]?.GetValue<string>(), side["toSide"]?.GetValue<string>());
        }
        var frames = input["frames"]!.AsArray().Select(f => new Frame(f!["x"]!.D(), f["y"]!.D(), f["width"]!.D(), f["height"]!.D(),
            f["radius"]!.D(), f["kind"]?.GetValue<string>(), f["label"]?.GetValue<string>(), f["id"]?.DeepClone())).ToList();
        var metrics = new LabelRouteMetrics();

        var (outLabels, outRoutes) = JointLabelRouting.RepairLabelRoutes(
            labels: labels, routes: routes,
            nodes: [.. input["nodes"]!.AsArray().Select(n => new Box { Id = n!["id"]!.GetValue<string>(), Source = new() { ["stage"] = n["stage"]?.D() },
                X = n["x"]!.D(), Y = n["y"]!.D(), Width = n["width"]!.D(), Height = n["height"]!.D() })],
            titles: [.. input["titles"]!.AsArray().Select(t => RectOf(t!))],
            frames: frames,
            viewBox: [.. input["viewBox"]!.AsArray().Select(v => v!.D())],
            placementBottom: input["placementBottom"]!.D(),
            sideFor: relation => sides[relation],
            metrics: metrics);

        var output = row["output"]!;
        Assert.Equal(output["labelsSame"]!.GetValue<bool>(), ReferenceEquals(outLabels, labels));
        Assert.Equal(output["routesSame"]!.GetValue<bool>(), ReferenceEquals(outRoutes, routes));
        var m = output["metrics"]!;
        Assert.Equal($"{N(m["searches"])} {N(m["maximumSearches"])} {N(m["changedLabels"])} {N(m["changedRoutes"])}",
            $"{metrics.Searches} {metrics.MaximumSearches} {metrics.ChangedLabels} {metrics.ChangedRoutes}");
        var expectedLabels = output["labels"]!.AsArray();
        Assert.Equal(expectedLabels.Count, outLabels.Count);
        for (var i = 0; i < expectedLabels.Count; i++)
        {
            Assert.Equal(expectedLabels[i]!["same"]!.GetValue<bool>(), ReferenceEquals(outLabels[i], labels[i]));
            Assert.Equal(LabelKey(expectedLabels[i]!), LabelKey(outLabels[i]));
        }
        var expectedRoutes = output["routes"]!.AsArray();
        Assert.Equal(expectedRoutes.Count, outRoutes.Count);
        for (var i = 0; i < expectedRoutes.Count; i++)
        {
            Assert.Equal(expectedRoutes[i]!["same"]!.GetValue<bool>(), ReferenceEquals(outRoutes[i], routes[i]));
            Assert.Equal(N(expectedRoutes[i]!["relationIndex"]), N(outRoutes[i].RelationIndex));
            Assert.Equal(PointsKey(Points(expectedRoutes[i]!["points"])), PointsKey(outRoutes[i].Points!));
            Assert.Same(routes[i].Relation, outRoutes[i].Relation);
        }
    }

    // dataflow-compiler.mjs:1365 adopts a proposal only when `proposal.labels !== resolvedLabelRects`.
    // Known deviation (docs/deviations.md, UPSTREAM-023): upstream stops with a TypeError on this diagram.
    [Fact]
    public void Four_sources_into_one_target_draw_when_no_row_order_is_left_to_try()
    {
        static JsonObject Node(string id, int stage) => new() { ["id"] = id, ["type"] = "backend", ["label"] = id, ["stage"] = (double)stage };
        static JsonObject Flow(string from, int index) => new() { ["from"] = from, ["to"] = "reports", ["label"] = $"x{index}" };
        var diagram = new JsonObject
        {
            ["schema_version"] = 1d, ["diagram_type"] = "dataflow",
            ["meta"] = new JsonObject { ["title"] = "Fan", ["output"] = "f.html", ["quality_profile"] = "showcase" },
            ["stages"] = new JsonArray(new JsonObject { ["label"] = "Sources" }, new JsonObject { ["label"] = "Process" }, new JsonObject { ["label"] = "Serve" }),
            ["nodes"] = new JsonArray(Node("audit", 0), Node("lake", 1), Node("app", 1), Node("stream", 1), Node("trainer", 1), Node("billing", 1), Node("reports", 2)),
            ["flows"] = new JsonArray(Flow("app", 0), Flow("audit", 1), Flow("lake", 2), Flow("trainer", 3)),
            ["cards"] = new JsonArray(),
        };
        var drawn = ArchifyNet.Render(DiagramType.Dataflow, diagram);
        Assert.Empty(drawn.Diagnostics);
        Assert.Equal(4, drawn.Html.Split("<path data-edge-from=").Length - 1);
    }

    [Fact]
    public void RepairLabelRoutes_returns_the_input_lists_when_nothing_changes()
    {
        var relation = new JsonObject { ["from"] = "a", ["to"] = "b" };
        List<LabelRect> labels = [new() { Relation = relation, RelationIndex = 0, Label = "flow", X = 140, Y = 20, Width = 40, Height = 16, Lx = 160, Ly = 30 }];
        List<RoutedRelation> routes = [new([new(100, 60), new(220, 60)], relation, 0)];
        List<Box> nodes =
        [
            new() { Id = "a", Source = [], X = 40, Y = 40, Width = 60, Height = 40 },
            new() { Id = "b", Source = [], X = 220, Y = 40, Width = 60, Height = 40 },
        ];
        var metrics = new LabelRouteMetrics();
        var (outLabels, outRoutes) = JointLabelRouting.RepairLabelRoutes(labels, routes, nodes, titles: [], frames: [], viewBox: [400, 200],
            placementBottom: 200, sideFor: _ => ("right", "left"), metrics: metrics);
        Assert.Same(labels, outLabels);
        Assert.Same(routes, outRoutes);
        Assert.Equal(0, metrics.Searches);
    }
}
