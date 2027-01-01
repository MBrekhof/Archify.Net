using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;
using FlowPath = Archify.Net.DataflowCompilation.RoutedPath;

namespace Archify.Net;

// incoming-fans.mjs at v3.5.0.
internal static class IncomingFans
{
    // In a chain of complete splits and joins every stack has the same
    // barycenter. Place the smaller stacks on that axis, including half rows.
    // A partial fan, through lane or lateral transfer needs the general solver.
    public static List<JsonObject>? BridgeRows(RenderContext ctx, DataflowDoc dataflow)
    {
        var (nodes, flows) = (dataflow.Nodes, dataflow.Flows);
        var stacks = dataflow.Stages.Select((_, i) => nodes.Where(node => node.Stage() == i).ToList()).ToList();
        // Four or more ports need the tall-fan solver's spacing and card
        // growth. Only center stacks whose branches can all use facing sides.
        var tallest = stacks.Count == 0 ? 0 : stacks.Max(stack => stack.Count);
        if (tallest > 3) return null;
        if (stacks.Count(stack => stack.Count > 1) < 2) return null;
        if (stacks.Where((stack, i) => stack.Count == 0 || (stack.Count > 1 && i > 0 && stacks[i - 1].Count > 1)).Any()) return null;
        var expected = stacks.Skip(1).Select((stack, i) => stack.Count * stacks[i].Count).Sum();
        if (expected != flows.Count) return null;
        var byId = DataflowTracks.ById(nodes);
        var links = new HashSet<string>(StringComparer.Ordinal);
        var emphasis = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var flow in flows)
        {
            var (from, to) = (flow.From(), flow.To());
            if (byId.Get(from) is not { } a || byId.Get(to) is not { } b || Math.Abs(a.Stage() - b.Stage()) != 1) return null;
            links.Add(a.Stage() < b.Stage() ? Key(from, to) : Key(to, from));
            if (flow.Emphasis()) foreach (var id in new[] { from, to }) emphasis[id] = emphasis.GetValueOrDefault(id) + 1;
        }
        if (links.Count != flows.Count) return null;
        var pitch = Layout.RowTops[1] - Layout.RowTops[0];
        foreach (var stack in stacks)
        {
            Js.Sort(stack, (a, b) => Js.Or(emphasis.GetValueOrDefault(b.Id()) - emphasis.GetValueOrDefault(a.Id()),
                string.CompareOrdinal(a.Id(), b.Id())));
        }
        return nodes.Select(node =>
        {
            var stack = stacks[(int)node.Stage()];
            return StageRows.WithRow(ctx, node, stack.IndexOf(node), (tallest - stack.Count) * pitch / 2);
        }).ToList();
    }

    // A pipeline with a tall fan at one end has a common axis, even
    // between rows. Keep each stack in order and give its outer branches
    // a single turn onto the hub's top and bottom faces.
    public static Channels? CenterFanStages(JsMap<string, Box> nodes, IReadOnlyList<JsonObject> flows)
    {
        var columns = new JsMap<double, List<Box>>();
        foreach (var node in nodes.Values)
        {
            var stage = node.Stage();
            if (!columns.Has(stage)) columns.Set(stage, []);
            columns.Get(stage)!.Add(node);
        }
        var stacks = columns.Values.ToList();
        Js.Sort(stacks, (a, b) => b.Count - a.Count);
        if (stacks.Count == 0 || stacks[0].Count < 3 || flows.Count != nodes.Count - 1) return null;
        var tallest = stacks[0];
        var branches = new JsMap<Box, JsonObject>();
        var hubs = new JsMap<Box, double>();
        foreach (var flow in flows)
        {
            if (nodes.Get(flow.From()) is not { } a || nodes.Get(flow.To()) is not { } b || Math.Abs(a.Stage() - b.Stage()) != 1) return null;
            List<Box> left = columns.Get(a.Stage())!, right = columns.Get(b.Stage())!;
            if (left.Count == 1 && right.Count == 1) continue;
            if (left.Count > 1 && right.Count > 1) return null;
            var (peer, hub) = left.Count > 1 ? (a, b) : (b, a);
            if (branches.Has(peer) || (hubs.Has(hub) && hubs.Get(hub) != peer.Stage())) return null;
            hubs.Set(hub, peer.Stage());
            branches.Set(peer, flow);
        }
        foreach (var stack in stacks)
        {
            if (stack.Count > 1 && stack.Any(node => !branches.Has(node))) return null;
            Js.Sort(stack, (a, b) => a.Cy - b.Cy);
        }
        var sides = new Channels();
        var center = (tallest[0].Cy + tallest[^1].Cy) / 2;
        var pitch = (tallest[^1].Cy - tallest[0].Cy) / (tallest.Count - 1);
        foreach (var stack in stacks)
        {
            for (var i = 0; i < stack.Count; i++)
            {
                var node = stack[i];
                node.Cy = center + (i - (stack.Count - 1) / 2.0) * pitch;
                node.Y = node.Cy - node.Height / 2;
                if (stack.Count == 1 || (i != 0 && i != stack.Count - 1)) continue;
                var flow = branches.Get(node)!;
                var vertical = i == 0 ? "top" : "bottom";
                var rightward = nodes.Get(flow.From())!.Stage() < nodes.Get(flow.To())!.Stage();
                sides.Set(flow, node.Id == flow.From() ? (rightward ? "right" : "left", vertical) : (vertical, rightward ? "left" : "right"));
            }
        }
        return sides;
    }

    // Several stages can feed the same face even if no individual stage
    // pair looks congested. Fixed rows have fewer ways to split three inputs.
    public static List<IncomingFan>? Find(IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> flows, int minimum)
    {
        var stages = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var node in nodes) stages[node.Id()] = node.Stage();
        var fans = new List<IncomingFan>();
        foreach (var node in nodes)
        {
            var (id, stage) = (node.Id(), node.Stage());
            var inputs = flows.Where(flow => flow.To() == id).ToList();
            if (inputs.Count < minimum) continue;
            foreach (var direction in new[] { 1, -1 })
            {
                var branches = inputs.Where(flow => (stage - stages.GetValueOrDefault(flow.From(), double.NaN)) * direction > 0).ToList();
                if (branches.Count >= minimum && branches.Count <= 8) fans.Add(new(stage, direction, branches));
            }
        }
        return fans.Count > 0 ? fans : null;
    }

    internal sealed record FanSeeds(List<IncomingFan> Fans, IReadOnlyList<JsonObject> Rows, IReadOnlyList<JsonObject>? Alternate, DataflowDoc Dataflow, bool PinnedRows);

    // Mirror the busiest receiving stage within its occupied rows. This keeps
    // vertical chains intact and lets the hub face the shorter through lanes.
    static IEnumerable<IReadOnlyList<JsonObject>> FanOrders(RenderContext ctx, FanSeeds seeds, bool reorder)
    {
        var (fans, rows, alternate, dataflow, pinnedRows) = seeds;
        if (pinnedRows)
        {
            yield return rows;
            yield break;
        }
        var (stage, _, branches) = fans.Aggregate((a, b) => a.Branches.Count >= b.Branches.Count ? a : b);
        var used = rows.Where(node => node.Stage() == stage).Select(node => node.Row()).ToList();
        var sum = used.Min() + used.Max();
        var reflected = rows.Select(node => node.Stage() == stage ? StageRows.WithRow(ctx, node, sum - node.Row()) : node).ToList();
        if (used.Count > 1) yield return reflected;
        yield return rows;
        // A new order may need separate incoming lanes before it beats the
        // old order. Price both changes together on congested grids.
        if (reorder)
        {
            if (used.Count == 2 && Math.Abs(used[0] - used[1]) > 1)
            {
                // A spread fallback pushes two peers to opposite ends of the
                // stage. Try the most connected node at the centre as well.
                var target = branches[0].To();
                var mid = Layout.RowTops.Length / 2;
                yield return rows.Select(node => node.Stage() == stage ? StageRows.WithRow(ctx, node, node.Id() == target ? mid : mid + 1) : node).ToList();
            }
            foreach (var order in ThroughLanes.ThroughLaneOrders(ctx, rows, dataflow)) yield return order;
        }
        if (alternate is not null && alternate.Where((node, i) => node.Row() != rows[i].Row()).Any()
            && alternate.Where((node, i) => node.Row() != reflected[i].Row()).Any()) yield return alternate;
    }

    // Growing a face around its centre can shorten the arrows immediately
    // above and below. Shift whole rows before computing any port coordinates.
    public static void ReserveVerticalGaps(JsMap<string, Box> nodes, IReadOnlyList<JsonObject> flows)
    {
        var gaps = new double[Layout.RowTops.Length];
        foreach (var flow in flows)
        {
            if (nodes.Get(flow.From()) is not { } a || nodes.Get(flow.To()) is not { } b || a.Stage() != b.Stage() || Math.Abs(a.Row() - b.Row()) != 1) continue;
            var (top, bottom) = a.Row() < b.Row() ? (a, b) : (b, a);
            var available = bottom.Y - top.Y - top.Height;
            // Leave a pixel at either end for rounding.
            var row = (int)bottom.Row();
            gaps[row] = Math.Max(gaps[row], Math.Ceiling(Layout.MinimumFlowLength + 2 - available));
        }
        for (var i = 1; i < gaps.Length; i++) gaps[i] += gaps[i - 1];
        foreach (var node in nodes.Values)
        {
            var gap = gaps[(int)node.Row()];
            var cy = node.Cy;   // a centre that was never stored follows `y`
            node.Y += gap;
            node.Cy = cy + gap;
        }
    }

    readonly record struct Span(bool Vertical, double At, double Lo, double Hi);

    // Orthogonal projections are used only to rank paths. Every completed
    // proposal still goes through the normal rounded-ink and label checks.
    static Span[] Spans(List<Pt> points)
    {
        var spans = new Span[points.Count - 1];
        for (var i = 0; i < spans.Length; i++)
        {
            Pt p = points[i], q = points[i + 1];
            var vertical = p.X == q.X;
            spans[i] = vertical ? new(true, q.X, Math.Min(p.Y, q.Y), Math.Max(p.Y, q.Y)) : new(false, q.Y, Math.Min(p.X, q.X), Math.Max(p.X, q.X));
        }
        return spans;
    }

    // A crossing in open space is easier to read than contact at a bend.
    // Running along another shaft costs more than either kind of crossing.
    static double ConflictCost(Span[] one, Span[] other)
    {
        var cost = 0.0;
        foreach (var a in one) foreach (var b in other)
        {
            if (a.Vertical == b.Vertical)
            {
                var overlap = Math.Min(a.Hi, b.Hi) - Math.Max(a.Lo, b.Lo);
                if (overlap >= 5 && Math.Abs(a.At - b.At) < 7) cost += a.At == b.At ? 12 : 4;
            }
            else
            {
                var depth = Math.Min(Math.Min(a.At - b.Lo, b.Hi - a.At), Math.Min(b.At - a.Lo, a.Hi - b.At));
                if (depth >= -4) cost += depth >= 7 ? 3 : depth > 0 ? 4 : 5;
            }
        }
        return cost;
    }

    static JsSet<double> OpenLanes(JsMap<string, Box> nodes, double stage, int direction, double[] viewBox)
    {
        var slots = new JsSet<double>();
        var bottom = Js.MaxOf(nodes.Values.Select(node => node.Y + node.Height + 28), viewBox[1] - Layout.StageBottomPad - 8);
        foreach (var node in nodes.Values)
        {
            if ((stage - node.Stage()) * direction <= 0) continue;
            for (var gap = 16; gap < 56; gap += 12)
            {
                if (node.Y - gap >= Layout.DiagramAreaTop + 8) slots.Add(node.Y - gap);
                var y = node.Y + node.Height + gap;
                if (y <= bottom) slots.Add(y);
            }
        }
        foreach (var node in nodes.Values) slots.Add(node.Cy);
        return slots;
    }

    // What spreadIncoming reads from the router.
    internal sealed record FanRouting(IReadOnlyList<JsonObject> Routable, JsMap<string, Box> Nodes, Func<JsonObject, FlowPath> PathFor,
        JsMap<JsonObject, FlowPath> PathCache, Func<JsonObject, (string FromSide, string ToSide)> FlowSides,
        Func<JsonObject, List<Pt>, bool> IntrudesNode, double[] ViewBox, Func<IReadOnlyList<Pt>, double> Length);

    sealed record Choice(JsonObject Flow, List<Pt> Points, Span[] Segments, double Cost);

    static void RouteFan(IncomingFan fan, FanRouting routing)
    {
        var (stage, direction, branches) = fan;
        var (routable, nodes, pathFor, pathCache, flowSides, intrudesNode, viewBox, length) = routing;
        string fromSide = direction == 1 ? "right" : "left", toSide = direction == 1 ? "left" : "right";
        var group = branches.Where(flow => flowSides(flow) == (fromSide, toSide)).ToList();
        if (group.Count < 3) return;
        double AtGap(double col) => StageGap(Math.Min(col, col + direction)).Center;
        var last = AtGap(stage - direction);
        var slots = OpenLanes(nodes, stage, direction, viewBox);
        var fixedPaths = routable.Where(flow => !group.Contains(flow)).Select(flow => Spans(pathFor(flow).Points)).ToList();
        var plans = group.Select(flow => (Flow: flow, pathFor(flow).Points)).ToList();
        Js.Sort(plans, (a, b) => a.Points[^1].Y - b.Points[^1].Y);

        // Follow the order of the receiving ports. Keep alternative prefixes so
        // an early branch cannot greedily take the only clear lane of a later one.
        List<(double Cost, List<Choice> Routes)> beam = [(0, [])];
        for (var i = 0; i < plans.Count; i++)
        {
            var (flow, points) = plans[i];
            Pt start = points[0], end = points[^1];
            var first = AtGap(nodes.Get(flow.From())!.Stage());
            double x0 = start.X, y0 = start.Y, y3 = end.Y;
            var choices = new List<Choice>();
            void Add(List<Pt> path)
            {
                var segments = Spans(path);
                for (var s = 0; s < segments.Length; s++)
                    if (segments[s].Hi - segments[s].Lo < (s == segments.Length - 1 || s == 0 ? 17 : 16)) return;
                if (!Geometry.RouteHonorsEndpointSides(path, fromSide, toSide) || intrudesNode(flow, path)) return;
                var cost = length(path) + 48 * (path.Count - 2);
                foreach (var peer in fixedPaths) cost += 72 * ConflictCost(segments, peer);
                choices.Add(new(flow, path, segments, cost));
            }
            Add(points);
            if (first == last)
            {
                for (var x = first - 30; x <= first + 30; x += 10) Add(Geometry.NormalizeRoutePoints([start, new(x, y0), new(x, y3), end]));
            }
            else
            {
                var pitch = Math.Min(10, 56.0 / (group.Count - 1));
                var inset = ((group.Count - 1) / 2.0 - i) * pitch * direction;
                foreach (var y in slots.Append(y0).Append(y3))
                {
                    var x1 = first + Sign(y - y0) * inset;
                    var x2 = last + Sign(y3 - y) * inset;
                    // Turn early if a neighbouring column already uses the middle.
                    foreach (var x in new[] { x1, x0 + 24 * direction })
                        Add(Geometry.NormalizeRoutePoints([start, new(x, y0), new(x, y), new(x2, y), new(x2, y3), end]));
                }
            }
            if (choices.Count == 0) return;
            var next = new List<(double Cost, List<Choice> Routes)>();
            Js.Sort(choices, (a, b) => a.Cost - b.Cost);
            foreach (var state in beam)
            {
                foreach (var choice in choices)
                {
                    var cost = state.Cost + choice.Cost;
                    // Branches meeting the same box are harder to distinguish at a
                    // crossing than unrelated traffic. Prefer to separate them first.
                    foreach (var peer in state.Routes) cost += 80 * ConflictCost(choice.Segments, peer.Segments);
                    next.Add((cost, [.. state.Routes, choice]));
                }
            }
            Js.Sort(next, (a, b) => a.Cost - b.Cost);
            beam = next.Take(16).ToList();
        }
        foreach (var choice in beam[0].Routes) pathCache.Set(choice.Flow, Routed(choice.Points));
    }

    public static void SpreadIncoming(IEnumerable<IncomingFan> fans, FanRouting routing)
    {
        foreach (var fan in fans) RouteFan(fan, routing);
    }

    static (int Overlaps, int Loose, int Turns, int Straight) MeasureFan(Result scene)
    {
        var routing = scene.Routing!;
        return (ReturnRouting.SharedCorridorCount(routing), DataflowTracks.DetachedFlowLabels(routing.Routes!, 0, 14).Count,
            routing.MergedTurns + routing.TouchingTurns, routing.Routes!.Values.Count(route => route.Bends == 0));
    }

    public static Result? ChooseFanLayout(RenderContext ctx, Result? before, FanSeeds seeds, Func<IReadOnlyList<JsonObject>, Result?> render)
    {
        // Known deviation (docs/deviations.md, UPSTREAM-023): without rows to reorder the scene was compiled without its metrics,
        // and upstream stops with a TypeError on `before.budget.maxBends`.
        if (before is { Budget: null }) before = before.Measured();
        (int Overlaps, int Loose, int Turns, int Straight)? measured = before is null ? null : MeasureFan(before);
        if (measured is { Overlaps: 0 } && (seeds.PinnedRows || before!.Crossings < 3)) return null;
        Result? best = null;
        var score = double.PositiveInfinity;
        var reorder = measured?.Overlaps > 1 && before!.Crossings >= 4;
        foreach (var rows in FanOrders(ctx, seeds, reorder))
        {
            var next = render(rows);
            if (next is null) continue;
            var q = MeasureFan(next);
            double heightAllowance = reorder && q.Overlaps == 0 ? 36 : 24;
            // A pair of branches can merge, split and merge again. If the fan
            // still shares shafts, it must at least disentangle a whole pair.
            if (measured is { } prev && (next.Crossings > before!.Crossings || (q.Overlaps != 0 && q.Overlaps >= prev.Overlaps)
                || next.Routing!.Counterflows.Count > before.Routing!.Counterflows.Count
                || (prev.Overlaps == 0 && next.Crossings == before.Crossings)
                || next.Bends > before.Bends + 2 || next.Budget!.MaxBends > before.Budget!.MaxBends
                || next.Distance > before.Distance * 1.08 || q.Straight < prev.Straight
                || q.Loose > prev.Loose || q.Turns > prev.Turns || next.Routing.Height > before.Routing.Height + heightAllowance
                || !ReturnRouting.ClearsTurns(before.Routing, next.Routing))) continue;
            var value = next.Distance + next.Bends * 48 + next.Crossings * 240 + q.Overlaps * 480 + (q.Turns + q.Loose) * 320;
            if (value < score) { best = next; score = value; }
            if (q.Overlaps == 0 && q.Loose == 0 && q.Turns == 0 && next.Crossings == 0) break;
        }
        return best;
    }
}
