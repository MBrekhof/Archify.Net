using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;
using Lanes = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, Archify.Net.LaneTrack>;
using Ranks = Archify.Net.JsMap<object, double>;
using RowsById = Archify.Net.JsMap<string, double>;

namespace Archify.Net;

// One grid of orderedGrids: `{ rows, lanes, over, outlet, crossover, compact, outside }`.
internal sealed record LaneGrid(List<JsonObject> Rows)
{
    public JsMap<JsonObject, LaneTrack>? Lanes { get; init; }
    public JsonObject? Over { get; init; }
    public JsonObject? Outlet { get; init; }
    public JsonObject? Crossover { get; init; }
    public bool Compact { get; init; }
    public Bypass? Outside { get; init; }
}

// ordered-lanes.mjs at v3.5.0. A vertex of a layer is a card id (string) or the flow passing through (JsonObject).
internal static class OrderedLanes
{
    static int CompareFlows(JsonObject a, JsonObject b) =>
        string.CompareOrdinal(a.From(), b.From()) is var from && from != 0 ? from : string.CompareOrdinal(a.To(), b.To());
    static bool IsLane(object item) => item is JsonObject;
    // Count partial permutations too. The regular stage solver remains
    // available for wide or disconnected layers that exhaust the search.
    const int MaxPrefixes = 16384;
    const int MaxLayerSize = 8;

    sealed class Search { public int Remaining = MaxPrefixes, Limit; }

    // One of laneChoices: everything beside the full stage order that this attempt takes around the grid.
    sealed record Choice
    {
        public JsSet<JsonObject> Returns { get; init; } = new();
        public JsonObject? Wrap { get; init; }
        public string? Parent { get; init; }
        public JsonObject? Over { get; init; }
        public string? Rim { get; init; }
        public double? Flank { get; init; }
        public JsonObject? Crossover { get; init; }
        public RowsById? FanRows { get; init; }
        public JsonObject? Lead { get; init; }
        public JsonObject? Outlet { get; init; }
        public JsonObject? Feedback { get; init; }
    }

    sealed record LayerState(List<List<object>> Layers, int Cost);

    // An order contains card ids and one virtual vertex for each passing
    // flow. Use the flow itself in every column it traverses. Two wires can
    // cross at a cut only if their endpoints reverse order there.
    static List<List<object>>? OrderLayers(List<List<object>> columns, List<List<(object A, object B)>> steps, Choice choice, List<JsonObject> leaves, Search search)
    {
        var (returns, wrap, parent, over, rim, fanRows) = (choice.Returns, choice.Wrap, choice.Parent, choice.Over, choice.Rim, choice.FanRows);
        List<LayerState> states = [new([], 0)];
        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var next = new JsMap<long, LayerState>();
            var n = column.Count;
            if (n == 0 || n > MaxLayerSize) return null;
            List<object>? prefix = null;
            if (fanRows is not null)
            {
                prefix = column.Where(id => id is string text && fanRows.Has(text)).ToList();
                Js.Sort(prefix, (a, b) => fanRows.Get((string)a) - fanRows.Get((string)b));
            }
            foreach (var (layers, cost) in states)
            {
                List<object> prior = layers.Count > 0 ? layers[^1] : [];
                var inversions = new int[n, n];
                var edges = steps[i].Select(step => (A: prior.IndexOf(step.A), B: column.IndexOf(step.B))).ToList();
                foreach (var (a, b) in edges)
                    foreach (var (x, y) in edges) if (a > x && b != y) inversions[b, y]++;
                // Long inputs can enter a sink on its far side only when they
                // already run above or below every ordinary approach.
                List<object> top = [], bottom = [];
                if (i == columns.Count - 1 && returns.Count > 0)
                {
                    int first = edges.Count > 0 ? edges.Min(edge => edge.A) : int.MaxValue, last = edges.Count > 0 ? edges.Max(edge => edge.A) : int.MinValue;
                    top = prior.Where((f, j) => f is JsonObject flow && returns.Has(flow) && j < first).ToList();
                    bottom = prior.Where((f, j) => f is JsonObject flow && returns.Has(flow) && j > last).ToList();
                    if (top.Count + bottom.Count != returns.Count) continue;
                }
                // Keep the cheapest prefix ending in each permutation. Appending
                // j fixes its order against every vertex still in the bit mask.
                var order = new List<int>();
                void Visit(int mask, int score, long key)
                {
                    if (score > search.Limit || search.Remaining-- <= 0) return;
                    if (mask == 0)
                    {
                        if (next.Get(key) is { } known && known.Cost <= score) return;
                        var row = order.Select(j => column[j]).ToList();
                        if (parent is not null && i == 0 && (row.Count < 2 || !row[1].Equals(parent))) return;
                        if (wrap is not null && row.Contains(wrap) && !ReferenceEquals(row[0], wrap)) return;
                        // Compact away from the outer approach, then reflect the ranks.
                        if (fanRows is null && rim is not null && row.Contains(rim) && !row[^1].Equals(rim)) return;
                        if (leaves.Any(f => row.Contains(f.To()) && row.IndexOf(f.To()) != row.IndexOf(f.From()) + 1)) return;
                        next.Set(key, new([.. layers, [.. top, .. row, .. bottom]], score));
                        return;
                    }
                    var required = prefix is not null && order.Count < prefix.Count ? prefix[order.Count] : null;
                    for (var j = 0; j < n; j++)
                    {
                        if ((mask & (1 << j)) == 0) continue;
                        if (required is not null && !column[j].Equals(required)) continue;
                        var add = 0;
                        for (var k = 0; k < n; k++) if ((mask & (1 << k)) != 0) add += inversions[j, k];
                        order.Add(j);
                        Visit(mask ^ (1 << j), score + add, key * n + j);
                        order.RemoveAt(order.Count - 1);
                    }
                }
                Visit((1 << n) - 1, cost, 0);
                if (search.Remaining < 0) return null;
            }
            if (next.Count == 0) return null;
            // Among planar exits keep the return closest to its outer rail.
            states = [.. next.Values];
            Js.Sort(states, (a, b) => Js.Or(a.Cost - b.Cost, over is null ? 0 : b.Layers[^1].IndexOf(over) - a.Layers[^1].IndexOf(over)));
        }
        return states[0].Layers;
    }

    // A lateral transfer may need to span a sibling to keep the adjacent
    // gaps planar. In a forward graph the sibling's unused side is known
    // directly from its incident edges.
    static Bypass? FreeFlank(List<List<object>> layers, JsMap<string, double> stage, List<JsonObject> lateral, List<JsonObject> forward)
    {
        foreach (var flow in lateral)
        {
            var column = layers[(int)stage.Get(flow.From())];
            int a = column.IndexOf(flow.From()), b = column.IndexOf(flow.To());
            var middle = column.Skip(Math.Min(a, b) + 1).Take(Math.Abs(a - b) - 1).ToList();
            if (middle.Count == 0 || middle.Any(IsLane)) continue;
            if (!forward.Any(f => middle.Contains(f.From()))) return new(flow, "right") { Internal = true };
            if (!forward.Any(f => middle.Contains(f.To()))) return new(flow, "left") { Internal = true };
        }
        return null;
    }

    // Longest paths in the separation constraints give the most compact
    // ranks. A wire fits in a half row. A positive cycle means that two
    // alignments disagree about which track must be higher.
    static Ranks? AssignRanks(List<List<object>> layers, List<JsonObject> forward, Choice choice)
    {
        var (wrap, returns, feedback, fanRows, lead, outlet) = (choice.Wrap, choice.Returns, choice.Feedback, choice.FanRows, choice.Lead, choice.Outlet);
        var seen = new JsSet<object>();
        foreach (var layer in layers) foreach (var item in layer) seen.Add(item);
        var vertices = seen.ToList();
        var gaps = new List<(object A, object B, int D)>();
        void Join(object a, object b)
        {
            gaps.Add((a, b, 0));
            gaps.Add((b, a, 0));
        }
        foreach (var layer in layers)
            for (var i = 1; i < layer.Count; i++) gaps.Add((layer[i - 1], layer[i], IsLane(layer[i - 1]) || IsLane(layer[i]) ? 1 : 2));
        if (wrap is not null) Join(wrap, wrap.To());
        if (lead is not null) Join(lead, lead.To());
        if (feedback is not null) Join(feedback.From(), feedback);
        Ranks? Compact()
        {
            var found = new Ranks();
            foreach (var v in vertices) found.Set(v, 0);
            for (var i = 0; i < vertices.Count; i++)
            {
                var moved = false;
                foreach (var (a, b, d) in gaps)
                {
                    var next = found.Get(a) + d;
                    if (next <= found.Get(b)) continue;
                    // Aligning a skip with its source must not displace the fan by
                    // half a row. Leave the wire on its own track in that case.
                    if (b is string id && fanRows?.Has(id) == true && next > 2 * fanRows.Get(id)) return null;
                    found.Set(b, next);
                    moved = true;
                }
                if (!moved) return found;
            }
            return null;
        }
        if (Compact() is not { } ranks) return null;
        var height = ranks.Values.Max();
        void Align(object a, object b, object? c = null)
        {
            var start = gaps.Count;
            Join(a, b);
            if (c is not null) Join(b, c);
            if (Compact() is { } next && next.Values.Max() <= height) ranks = next;
            else gaps.RemoveRange(start, gaps.Count - start);
        }
        // Keep the departing skip on the rim with its returning input. The
        // shorter branches can then sit between that wire and the other rows.
        if (feedback is not null)
        {
            foreach (var f in forward) if (f.From() == feedback.To() && ranks.Has(f)) Align(f.From(), f);
        }
        // Straighten short hops first, then entire through routes, then
        // either end independently. Continue a fixed main path before a
        // shorter side branch takes its row. Never increase the height.
        double Span(JsonObject f) => Math.Abs(ranks.Get(f.From()) - ranks.Get(f.To()));
        int Main(JsonObject f) => fanRows?.Has(f.From()) == true && f.Emphasis() ? 1 : 0;
        var links = forward.Where(f => !ReferenceEquals(f, wrap) && !ReferenceEquals(f, outlet) && !returns.Has(f)).ToList();
        Js.Sort(links, (a, b) => Js.Or(Js.Or((ranks.Has(a) ? 1 : 0) - (ranks.Has(b) ? 1 : 0), Main(b) - Main(a)), Span(a) - Span(b)));
        foreach (var f in links) Align(f.From(), f.To(), ranks.Has(f) ? f : null);
        foreach (var v in vertices)
        {
            if (v is not JsonObject f || ReferenceEquals(f, wrap) || ReferenceEquals(f, feedback) || ReferenceEquals(f, lead)) continue;
            if (!returns.Has(f)) Align(f.To(), f);
            Align(f.From(), f);
        }
        return ranks;
    }

    // `facing` is never read where upstream leaves it out: the callers' dy is not 0 there.
    static string Side(double dy, string facing = "") => dy < 0 ? "top" : dy > 0 ? "bottom" : facing;
    static LaneTrack Elbow(double dy, bool verticalExit) => verticalExit ? new(Side(dy), "left") : new("right", Side(-dy));

    // A skip can push the deepest stack down a row while shorter stacks
    // stay at the top. Preserve the planar order and center each stack in
    // the minimum number of rows, keeping shared rows on the same axis.
    static LaneGrid? CenteredGrid(RenderContext ctx, DataflowDoc dataflow, BypassCapture prior)
    {
        var (nodes, flows, boxes) = (dataflow.Nodes, dataflow.Flows, prior.Boxes!);
        var stacks = dataflow.Stages.Select((_, i) =>
        {
            var stack = nodes.Where(n => n.Stage() == i).ToList();
            Js.Sort(stack, (a, b) => boxes.Get(a.Id())!.Cy - boxes.Get(b.Id())!.Cy);
            return stack;
        }).ToList();
        var height = stacks.Count == 0 ? 0 : stacks.Max(stack => stack.Count);
        if (height < 3 || !stacks.Any(stack => stack.Count == height && boxes.Get(stack[0].Id())!.Row() > 0)) return null;
        var ranks = new RowsById();
        foreach (var stack in stacks)
        {
            var start = Js.Round((height - stack.Count) / 2.0);
            for (var i = 0; i < stack.Count; i++) ranks.Set(stack[i].Id(), start + i);
        }

        // Only single-input leaves of the same hub are interchangeable.
        // Give the main output the nearest slot and turn the neighbouring
        // branches directly onto the rows with room for their captions.
        var lanes = new Lanes();
        var leaves = new JsMap<string, List<JsonObject>>();
        foreach (var flow in flows)
        {
            string from = flow.From(), to = flow.To();
            if (boxes.Get(to)!.Stage() != boxes.Get(from)!.Stage() + 1
                || flows.Any(f => !ReferenceEquals(f, flow) && (f.From() == to || f.To() == to))) continue;
            if (!leaves.Has(from)) leaves.Set(from, []);
            leaves.Get(from)!.Add(flow);
        }
        foreach (var (hub, group) in leaves.Entries)
        {
            if (group.Count < 2) continue;
            var axis = ranks.Get(hub);
            var slots = group.Select(f => ranks.Get(f.To())).ToList();
            Js.Sort(slots, (a, b) => Js.Or(Math.Abs(a - axis) - Math.Abs(b - axis), a - b));
            static double Cost(JsonObject f) => f.Emphasis() ? 0 : LabelCapacity.FlowLabelSize(f).Width;
            string Label(JsonObject f) => boxes.Get(f.To())!.Source.Str("label") ?? "";
            Js.Sort(group, (a, b) => Js.Or(Js.Or(Cost(a) - Cost(b), string.CompareOrdinal(Label(a), Label(b))), CompareFlows(a, b)));
            for (var i = 0; i < group.Count; i++)
            {
                ranks.Set(group[i].To(), slots[i]);
                var dy = slots[i] - axis;
                if (Math.Abs(dy) == 1) lanes.Set(group[i], Elbow(dy, true));
            }
        }
        var tops = CompactRowTops(ranks, boxes, flows);
        var rows = nodes.Select(n =>
        {
            var row = ranks.Get(n.Id());
            return StageRows.WithRow(ctx, n, row, tops.Get(n.Id()) - Layout.RowTops[(int)row]);
        }).ToList();
        return new(rows) { Lanes = lanes, Compact = true };
    }

    static Lanes ThroughTracks(List<JsonObject> forward, Ranks ranks, Choice choice, double pitch, double first)
    {
        var (returns, wrap, outlet) = (choice.Returns, choice.Wrap, choice.Outlet);
        double Y(object v) => first + pitch * ranks.Get(v);
        var lanes = new Lanes();
        foreach (var flow in forward)
        {
            string from = flow.From(), to = flow.To();
            if (outlet is not null && (ReferenceEquals(flow, wrap) || ReferenceEquals(flow, outlet)))
            {
                var flank = ReferenceEquals(flow, wrap) ? "left" : "right";
                lanes.Set(flow, new(flank, flank) { Wrap = flank });
                continue;
            }
            if (ReferenceEquals(flow, wrap))
            {
                lanes.Set(flow, new("bottom", "left") { Source = double.NegativeInfinity, Wrap = "left", Y = Y(from) + pitch });
                continue;
            }
            if (!ranks.Has(flow))
            {
                var dy = Y(to) - Y(from);
                // The join sits between the arms of its fork. A half-row hop
                // takes one elbow, a full row can turn in the intervening gap.
                if (outlet is not null && Math.Abs(dy) == pitch && (from == wrap!.From() || to == wrap!.From()))
                {
                    lanes.Set(flow, Elbow(dy, from == wrap!.From()));
                    continue;
                }
                // A shorter branch nested under a departing skip needs its own
                // turn beyond the skip's track, or it would cut across the fork.
                var nested = Math.Abs(dy) > pitch && forward.Any(g => g.From() == from && !ReferenceEquals(g, wrap)
                    && ranks.Has(g) && (Y(g) - Y(from)) * (Y(g) - Y(to)) < 0);
                if (nested || (outlet is not null && Math.Abs(dy) == 2 * pitch))
                {
                    var mid = Y(to) - Sign(dy) * pitch;
                    lanes.Set(flow, new(Side(mid - Y(from)), Side(mid - Y(to))) { Y = mid });
                }
                continue;
            }
            var rail = Y(flow);
            var fromSide = Side(rail - Y(from), "right");
            if (returns.Has(flow))
            {
                // From either direction, turn the innermost wire first. Reverse
                // their order on the right face so the approaches remain nested.
                var direction = Sign(rail - Y(to));
                var inner = returns.Count(f => f.To() == to && Sign(Y(f) - Y(to)) == direction && (rail - Y(f)) * direction > 0);
                lanes.Set(flow, new(fromSide, "right")
                {
                    Source = rail, Target = direction * (returns.Count - inner), Reach = 20 + Layout.TrackGap * inner, Y = rail,
                });
            }
            else if (outlet is not null && (rail - Y(from)) * (rail - Y(to)) < 0)
            {
                // Turn in the last gutter before the skip would enter the stack.
                lanes.Set(flow, new(fromSide, "left") { Y = rail, Source = double.PositiveInfinity, Target = rail, Approach = true });
            }
            else if (rail != Y(from) || rail != Y(to))
            {
                lanes.Set(flow, new(fromSide, Side(rail - Y(to), "left"))
                {
                    Y = rail, Source = fromSide == "top" ? rail : null, Target = rail == Y(to) ? rail : null,
                });
            }
        }
        // A single row gap can carry both the short branch and its enclosing
        // skip. Split the free space equally to avoid a shared horizontal run.
        foreach (var (f, branch) in lanes.Entries)
        {
            if (ranks.Has(f)) continue;
            foreach (var (g, skip) in lanes.Entries)
            {
                if (f.From() != g.From() || !ranks.Has(g) || skip.Wrap is not null || skip.Y != branch.Y) continue;
                var offset = Sign(Y(f.To()) - (branch.Y ?? double.NaN)) * Layout.TrackGap / 2;
                branch.Y += offset;
                skip.Y -= offset;
            }
        }
        return lanes;
    }

    static RowsById DiagonalRows(JsonObject down, JsonObject up)
    {
        var rows = new RowsById();
        rows.Set(down.From(), 0);
        rows.Set(up.To(), 0);
        rows.Set(up.From(), 1);
        rows.Set(down.To(), 1);
        return rows;
    }

    sealed record Graph(List<JsonObject> Forward, Func<JsonObject, double> Span, JsMap<string, double> Stage, bool Skips);

    // Only round a free side of one of the two stages. With both inputs
    // and outputs occupied, removing a diagonal from the ordering problem
    // still straightens the through paths, but it must cross its peer locally.
    static List<Choice> FanChoices(List<JsonObject> fan, DataflowDoc dataflow, Graph graph)
    {
        var (forward, _, stage, skips) = graph;
        double from = stage.Get(fan[0].From()), to = stage.Get(fan[0].To());
        JsonObject Opposite(JsonObject edge) => fan.First(f => f.From() != edge.From() && f.To() != edge.To());
        int Cost(JsonObject f) => f.Emphasis() ? 2 : Opposite(f).Emphasis() ? 1 : 0;
        int Degree(JsonObject f) => from == 0 ? dataflow.Flows.Count(g => g.From() == f.To()) : 0;
        var ordered = fan.ToList();
        Js.Sort(ordered, (a, b) => Js.Or(Js.Or(Cost(a) - Cost(b), Degree(b) - Degree(a)), CompareFlows(a, b)));
        var choices = new List<Choice>();
        foreach (var over in ordered)
        {
            var inner = Opposite(over);
            if (from == 0 || !forward.Any(f => f.To() == inner.From())) choices.Add(new() { Over = over, Rim = over.To(), Flank = from });
            if (from != 0 && !forward.Any(f => f.From() == inner.To())) choices.Add(new() { Over = over, Rim = over.From(), Flank = to });
        }
        if (choices.Count == 0) choices.AddRange(ordered.Select(over => new Choice { Over = over, Rim = over.From(), Crossover = Opposite(over) }));

        // A passing wire or a third card can separate the two straight pairs
        // even on an inversion-free cut. Try keeping them in the top two rows.
        var anchored = new List<Choice>();
        foreach (var choice in choices)
        {
            var over = choice.Over!;
            if (!skips && stage.Values.Count(i => i == stage.Get(choice.Rim!)) == 2) continue;
            var inner = Opposite(over);
            anchored.Add(choice with { FanRows = choice.Rim == over.To() ? DiagonalRows(inner, over) : DiagonalRows(over, inner) });
        }
        return skips ? [.. anchored, .. choices] : [.. choices, .. anchored];
    }

    // Free one edge from the cuts only if one endpoint can be exposed
    // on the top row. A long return rounds the downstream end of a fork.
    static List<Choice> LaneChoices(DataflowDoc dataflow, BypassCapture prior, Graph graph)
    {
        var (forward, span, stage, _) = graph;
        var flows = dataflow.Flows;
        var last = dataflow.Stages.Count - 1;
        var back = flows.Where(f => span(f) < -1).ToList();
        if (back.Count > 0)
        {
            var over = back[0];
            if (back.Count == 1 && forward.Any(f => f.From() == over.To() && stage.Get(f.To()) > stage.Get(over.From())))
                return [new() { Over = over, Rim = over.To() }];
            return [];
        }
        if (DataflowTracks.CrossedFan(prior, dataflow) is { } fan) return FanChoices(fan, dataflow, graph);
        var remote = forward.Where(f => stage.Get(f.To()) == last && span(f) > 1).ToList();
        var adjacent = forward.Where(f => span(f) < 0).ToList();
        if (adjacent.Count > 0)
        {
            // A fork returning to the preceding stage and feeding a remote
            // input's sink can trap its own incoming join. Expose the fork on
            // the rim and round opposite ends of the grid on the way in and out.
            if (adjacent.Count != 1 || prior.Crossings < 2 || remote.Count == 0) return [];
            var fork = adjacent[0].From();
            var outlets = forward.Where(f => f.From() == fork && span(f) == 1 && remote.Any(g => g.To() == f.To())).ToList();
            var inputs = forward.Where(f => f.To() == fork && span(f) > 0
                && forward.Count(g => g.To() == f.From() && span(g) > 0) >= 2);
            return inputs.SelectMany(wrap => outlets.Select(outlet => new Choice
            {
                Wrap = wrap, Outlet = outlet, Lead = new JsonObject { ["to"] = wrap.From() },
            })).ToList();
        }
        List<Choice> choices = [new()];
        // Expose the sink above the relay. At the inlet its branch can leave
        // on the left. Further in, round the sink's free right side instead.
        // All intermediate cards and legs still participate in the cuts.
        var skips = forward.Where(f => span(f) > 1).ToList();
        foreach (var over in skips)
        {
            foreach (var inner in skips)
            {
                if (!DataflowTracks.RelayDiagonals(over, inner, prior.Boxes!, flows)) continue;
                var fanRows = DiagonalRows(inner, over);
                choices.Add(stage.Get(over.From()) == 0 ? new() { Over = over, Rim = over.To(), FanRows = fanRows }
                    : new() { Over = inner, Rim = inner.From(), Flank = stage.Get(inner.To()), FanRows = fanRows });
            }
        }
        var outer = new JsSet<JsonObject>();
        foreach (var f in remote)
            if (remote.Any(g => !ReferenceEquals(f, g) && g.To() == f.To()) && flows.All(g => g.From() != f.To())) outer.Add(f);
        if (outer.Count > 0) choices.Add(new() { Returns = outer });
        // A branch trapped inside an earlier fork can reach an exterior
        // through lane by rounding the fork's source once. Model its outbound
        // leg as a vertex above the source, keeping the direct inlet intact.
        var roots = forward.Where(f => stage.Get(f.From()) == 0 && span(f) == 1
            && forward.Any(g => g.From() == f.From() && span(g) > 1)).ToList();
        foreach (var wrap in forward)
        {
            var root = roots.FirstOrDefault(f => f.To() == wrap.From());
            if (root is not null && span(wrap) == 1 && forward.Count(e => e.To() == wrap.To() || e.From() == wrap.To()) == 2)
                choices.Add(new() { Returns = outer, Wrap = wrap, Parent = root.From() });
        }
        return choices;
    }

    // On a busy cut leave one diagonal on facing ports and put just its
    // peer in the row gap. The two straight shafts then meet at right angles.
    static void UpperTrack(Choice choice, List<JsonObject> forward, Lanes lanes, Ranks ranks, JsMap<string, double> stage, double peak, double first, double pitch)
    {
        var (over, rim, flank, crossover) = (choice.Over!, choice.Rim, choice.Flank, choice.Crossover);
        double inlet = stage.Get(over.From()), outlet = stage.Get(over.To());
        var fan = inlet < outlet;
        var through = flank is null && outlet > inlet + 1;
        var nested = crossover is null ? null : forward.FirstOrDefault(f => f.From() == over.To()
            && stage.Get(f.To()) == outlet + 1 && ranks.Get(f.To()) == 0);
        if (crossover is not null)
        {
            if (nested is not null) lanes.Set(nested, new("top", "bottom") { Y = first + pitch });
        }
        else if (inlet == 0) lanes.Set(over, new("left", "top") { Wrap = "left", Flank = 0, Reach = Layout.PortInset });
        else if (fan) lanes.Set(over, new("top", "top") { Wrap = rim == over.To() ? "left" : "right", Flank = flank, Y = first + pitch });
        else lanes.Set(over, new("right", "top") { Wrap = "right" });
        bool Outer(double rank) => rank == 0 || rank == peak;
        foreach (var flow in forward)
        {
            double from = stage.Get(flow.From()), to = stage.Get(flow.To());
            double a = ranks.Get(flow.From()), b = ranks.Get(flow.To());
            if (a == b || lanes.Has(flow)) continue;
            // At a remote join the relay needs both horizontal faces for the
            // through path. Turn neighbouring branches in the row gap instead.
            var atFan = crossover is not null ? ReferenceEquals(flow, crossover)
                : Math.Min(from, to) == inlet || (through && (from == outlet || to == outlet));
            if (fan && atFan && Math.Abs(from - to) == 1 && Math.Abs(a - b) == 2)
                lanes.Set(flow, new(Side(b - a), Side(a - b)) { Y = first + pitch * (a + b) / 2 });
            else if ((!fan || nested is not null) && to == from + 1 && Outer(a) != Outer(b))
                // Keep the middle row's horizontal ports free for the through path.
                lanes.Set(flow, Elbow(b - a, nested is not null ? Outer(b) : Outer(a)));
        }
    }

    public static IEnumerable<LaneGrid> OrderedGrids(RenderContext ctx, DataflowDoc dataflow, Func<JsonObject, double, Box> measureNode, BypassCapture prior)
    {
        if (prior.Crossings == 0 && prior.RoundedDiagonals.Count == 0)
        {
            if (CenteredGrid(ctx, dataflow, prior) is { } centered) yield return centered;
            yield break;
        }
        var (nodes, flows, stages) = (dataflow.Nodes, dataflow.Flows, dataflow.Stages);
        var stage = new JsMap<string, double>();
        foreach (var n in nodes) stage.Set(n.Id(), n.Stage());
        double Span(JsonObject f) => stage.Get(f.To()) - stage.Get(f.From());
        if (flows.Any(f => !stage.Has(f.From()) || !stage.Has(f.To()))) yield break;
        var links = flows.Where(f => Span(f) != 0).ToList();
        Js.Sort(links, (a, b) => CompareFlows(a, b));
        var lateral = flows.Where(f => Span(f) == 0).ToList();
        Js.Sort(lateral, (a, b) => CompareFlows(a, b));
        var leaves = lateral.Where(f => flows.All(g => ReferenceEquals(g, f) || (g.From() != f.To() && g.To() != f.To()))).ToList();
        var skips = links.Any(f => Span(f) > 1);
        // Share the prefix budget across all exterior choices. Going over
        // the grid is only worthwhile if every other cut becomes planar.
        var search = new Search();
        foreach (var option in LaneChoices(dataflow, prior, new(links, Span, stage, skips)))
        {
            if (search.Remaining <= 0) yield break;
            var (returns, wrap, over, rim, fanRows, lead, outlet) = (option.Returns, option.Wrap, option.Over, option.Rim, option.FanRows, option.Lead, option.Outlet);
            var feedback = over is not null && Span(over) < 0 ? over : null;
            search.Limit = skips && prior.Crossings > 1 && over is null && outlet is null ? 1 : 0;
            var forward = links.Where(f => !ReferenceEquals(f, over)).ToList();
            // Keep the main path straight on both sides of the fan.
            var main = new HashSet<string>(fanRows is not null || option.Flank is not null
                ? forward.Where(f => f.Emphasis()).SelectMany(f => new[] { f.From(), f.To() }) : [], StringComparer.Ordinal);
            // A long bypass reserves the upper row for the sink. Continue the
            // main path below it when a downstream split has two planar orders.
            var direction = over is not null && Span(over) > 1 ? -1 : 1;
            var columns = stages.Select((_, i) =>
            {
                var ids = nodes.Where(n => n.Stage() == i).Select(n => n.Id()).ToList();
                Js.Sort(ids, (a, b) => Js.Or(direction * ((main.Contains(b) ? 1 : 0) - (main.Contains(a) ? 1 : 0)), string.CompareOrdinal(a, b)));
                return ids.ToList<object>();
            }).ToList();
            var steps = columns.Select(_ => new List<(object A, object B)>()).ToList();
            // The two legs of the left turn compete for space independently.
            // Include the lead up to the join in every cut it traverses.
            foreach (var f in lead is null ? links : [lead, .. links])
            {
                if ((ReferenceEquals(f, over) && feedback is null) || ReferenceEquals(f, outlet)) continue;
                var onLeft = ReferenceEquals(f, wrap) || ReferenceEquals(f, lead);
                if (onLeft) columns[0].Add(f);
                // Only the order at the cut is undirected. Keep the real flow
                // for ports, labels and arrowheads.
                if (!onLeft && Span(f) == -1)
                {
                    steps[(int)stage.Get(f.From())].Add((f.To(), f.From()));
                    continue;
                }
                // The outbound leg of a return still competes for space through
                // every stage on its way to the right edge.
                var end = ReferenceEquals(f, feedback) ? columns.Count : (int)stage.Get(f.To());
                object a = onLeft ? f : f.From();
                for (var i = onLeft ? 1 : (int)stage.Get(f.From()) + 1; i <= end && i < columns.Count; i++)
                {
                    if (i != end) columns[i].Add(f);
                    else if (returns.Has(f)) break;
                    object b = i == end ? f.To() : f;
                    steps[i].Add((a, b));
                    a = b;
                }
            }
            var choice = option with { Feedback = feedback };
            if (OrderLayers(columns, steps, choice, leaves, search) is not { } layers) continue;
            if (AssignRanks(layers, forward, choice) is not { } ranks) continue;
            var peak = ranks.Values.Max();
            // A reflection preserves every adjacent inversion. Prefer the
            // orientation in which lateral transfers read from top to bottom.
            var upward = !skips && lateral.Sum(f => ranks.Get(f.To()) - ranks.Get(f.From())) < 0;
            if (fanRows is null && (over is not null || outlet is not null || upward))
            {
                // A single virtual track can fit above the first row of cards.
                var last = outlet is not null ? nodes.Max(n => ranks.Get(n.Id())) : peak;
                if (peak - last > 1) continue;
                var reflected = new Ranks();
                foreach (var (id, rank) in ranks.Entries) reflected.Set(id, last - rank);
                ranks = reflected;
            }
            if (over is not null && ranks.Get(rim!) != 0) continue;
            if (over is not null && feedback is null && ranks.Get(rim == over.To() ? over.From() : over.To()) != 2) continue;
            var first = measureNode(nodes[0], 0);
            var pitch = Math.Min((Layout.RowTops[1] - Layout.RowTops[0]) / 2, Math.Floor((Layout.RowTops[^1] - Layout.RowTops[0]) / Math.Max(peak, 1)));
            if (pitch < first.Height / 2 + Layout.LabelH + 4) continue;
            var rows = nodes.Select(n =>
            {
                var row = Math.Floor(ranks.Get(n.Id()) / 2);
                var offset = first.Cy + pitch * ranks.Get(n.Id()) - measureNode(n, row).Cy;
                return StageRows.WithRow(ctx, n, row, offset is 0 or double.NaN ? null : offset);
            }).ToList();
            var lanes = ThroughTracks(forward, ranks, choice, pitch, first.Cy);
            if (over is not null) UpperTrack(choice, forward, lanes, ranks, stage, peak, first.Cy, pitch);
            yield return lanes.Count > 0 ? new(rows) { Lanes = lanes, Over = over, Outlet = outlet, Crossover = choice.Crossover }
                : new(rows) { Outside = FreeFlank(layers, stage, lateral, forward) };
        }
    }

    public static List<Pt> LaneVia(LaneTrack track, Pt start, Pt end, JsMap<string, Box> nodes, double gap)
    {
        var (fromSide, toSide, y) = (track.FromSide, track.ToSide, track.Y ?? double.NaN);
        if (track.Wrap is { } wrap)
        {
            var boxes = nodes.Values.Where(n => track.Flank is null || n.Stage() == track.Flank).ToList();
            var inset = track.Reach ?? Layout.TrackGap;
            var x = wrap == "left" ? Js.MinOf(boxes.Select(n => n.X)) - inset : Js.MaxOf(boxes.Select(n => n.X + n.Width)) + inset;
            if (fromSide == wrap && toSide == wrap) return [new(x, start.Y), new(x, end.Y)];
            if (toSide == "left") return [new(start.X, y), new(x, y), new(x, end.Y)];
            var top = Math.Min(start.Y, end.Y) - gap;
            if (fromSide is "right" or "left") return [new(x, start.Y), new(x, top), new(end.X, top)];
            return wrap == "left"
                ? [new(start.X, y), new(x, y), new(x, top), new(end.X, top)]
                : [new(start.X, top), new(x, top), new(x, y), new(end.X, y)];
        }
        if (track.Approach) return [new(start.X, y), new(end.X - gap, y), new(end.X - gap, end.Y)];
        List<Pt> via = fromSide == "right" ? [] : [new(start.X, toSide == "left" ? end.Y : y)];
        if (track.Reach is { } reach && reach != 0)
        {
            via.Add(new(end.X + reach, fromSide == "right" ? start.Y : y));
            via.Add(new(end.X + reach, end.Y));
        }
        else if (toSide != "left") via.Add(new(end.X, fromSide == "right" ? start.Y : y));
        return via;
    }

    // A shared face normally splits the slots about the midpoint. Keep
    // the through path on the row axis if the two markers still fit with
    // a pixel between them. Chevron height is seven stroke widths.
    static void CenterThroughPorts(JsMap<string, List<PortEnd>> groups, JsMap<string, Box> nodes, JsMap<JsonObject, SpreadPorts> ports, double spacing)
    {
        bool Level(PortEnd item) => nodes.Get(item.Flow.From())!.Cy == nodes.Get(item.Flow.To())!.Cy;
        static double Radius(PortEnd item) => item.Field == "to" ? 3.5 * FlowStrokeWidth(item.Flow) : ConnectorStyle.PortDotRadius;
        foreach (var group in groups.Values)
        {
            if (group.Count != 2 || group[0].Side is not ("left" or "right") || Level(group[0]) == Level(group[1])) continue;
            var node = nodes.Get(group[0].Flow.Str(group[0].Field)!)!;
            var offset = Math.Min(spacing, node.Height / 2 - Layout.PortInset);
            if (offset < Radius(group[0]) + Radius(group[1]) + 1) continue;
            foreach (var item in group)
            {
                var pair = ports.Get(item.Flow)!;
                var point = (item.Field == "from" ? pair.From : pair.To)!.Value;
                point = point with { Y = node.Cy + (Level(item) ? 0 : Sign(point.Y - node.Cy) * offset) };
                if (item.Field == "from") pair.From = point; else pair.To = point;
            }
        }
    }

    public static void AlignLanePorts(JsMap<JsonObject, LaneTrack> lanes, IReadOnlyList<JsonObject> flows, JsMap<string, Box> nodes,
        JsMap<JsonObject, SpreadPorts> ports, double spacing, JsMap<string, List<PortEnd>>? centeredGroups)
    {
        if (centeredGroups is not null) CenterThroughPorts(centeredGroups, nodes, ports, spacing);
        // On a local bypass, move free vertical ports toward their turn.
        var outer = lanes.Values.FirstOrDefault(track => track.Wrap is not null);
        var local = centeredGroups is not null || outer?.Flank is not null;
        foreach (var (flow, track) in lanes.Entries)
        {
            var (wrap, fromSide, toSide) = (track.Wrap, track.FromSide, track.ToSide);
            if (!local && (wrap is null || fromSide != "top" || toSide != "top")) continue;
            void Shift(bool source, string side, double sign)
            {
                var pair = ports.Get(flow);
                if ((source ? pair?.From : pair?.To) is not null || (side != "top" && side != "bottom")) return;
                var node = nodes.Get(source ? flow.From() : flow.To())!;
                var y = side == "top" ? node.Y : node.Y + node.Height;
                var offset = local ? node.Width / 2 - Layout.PortInset : node.Width / 4;
                var point = new Pt(node.Cx + sign * offset, y);
                ports.Set(flow, source ? new() { From = point, To = pair?.To } : new() { From = pair?.From, To = point });
            }
            var direction = Sign(nodes.Get(flow.To())!.Cx - nodes.Get(flow.From())!.Cx);
            if (local || wrap == "left") Shift(true, fromSide, wrap == "left" ? -1 : direction);
            if (local || wrap == "right") Shift(false, toSide, wrap == "right" ? 1 : -direction);
        }
        // Two spread faces can put a same-rank connection in opposite slots.
        // A receiver with a free vertical margin can follow the upstream port
        // without disturbing the spacing on either of its faces.
        var sinks = new JsSet<string>();
        foreach (var (f, track) in lanes.Entries)
            if (track.Wrap is null && (track.Reach is { } reach && reach != 0 || track.Approach)) sinks.Add(f.To());
        foreach (var id in sinks)
        {
            var sink = nodes.Get(id)!;
            var level = flows.Where(f => f.To() == id && !lanes.Has(f) && nodes.Get(f.From())!.Cy == sink.Cy).ToList();
            if (level.Count != 1) continue;
            if (ports.Get(level[0]) is not { From: { } from, To: { } to }) continue;
            var dy = from.Y - to.Y;
            if (dy == 0 || Math.Abs(dy) > spacing) continue;
            if (nodes.Values.Any(n => n != sink && n.Stage() == sink.Stage()
                && Math.Abs(n.Cy - sink.Cy - dy) < (n.Height + sink.Height) / 2 + Layout.TrackGap)) continue;
            var cy = sink.Cy;   // a centre that was never stored follows `y`
            sink.Y += dy;
            sink.Cy = cy + dy;
            foreach (var f in flows)
            {
                var pair = ports.Get(f);
                if (f.To() == id && pair?.To is { } end) pair.To = end with { Y = end.Y + dy };
                if (f.From() == id && pair?.From is { } start) pair.From = start with { Y = start.Y + dy };
            }
        }
    }
}
