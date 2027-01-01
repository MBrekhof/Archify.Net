using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;

namespace Archify.Net;

// row-bypasses.mjs at v3.5.0.
internal static class RowBypasses
{
    static bool Between(double row, double a, double b) => (row - a) * (row - b) < 0;
    static string OuterSide(double stage) => stage == 0 ? "left" : "right";
    static readonly double RowPitch = Layout.RowTops[1] - Layout.RowTops[0];

    // Diagonals meeting the same box from opposite columns can each use
    // half of a row gap. Free both side faces together so that read/write
    // pairs have matching horizontal ports.
    static Channels? OppositeBranches(IReadOnlyList<JsonObject> rows, IReadOnlyList<JsonObject> flows)
    {
        var boxes = DataflowTracks.ById(rows);
        var branches = new Dictionary<string, (JsonObject Flow, double Stage, (string, string) Sides)>(StringComparer.Ordinal);
        foreach (var flow in flows)
        {
            JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            if (Math.Abs(a.Stage() - b.Stage()) != 1 || Math.Abs(a.Row() - b.Row()) != 1) continue;
            var sides = a.Row() < b.Row() ? ("bottom", "top") : ("top", "bottom");
            foreach (var (hub, peer) in new[] { (a, b), (b, a) })
            {
                var key = Key(hub.Id(), Js.Num(peer.Row()));
                if (branches.TryGetValue(key, out var branch) && branch.Stage != peer.Stage())
                {
                    var channels = new Channels();
                    channels.Set(branch.Flow, branch.Sides);
                    channels.Set(flow, sides);
                    return channels;
                }
                branches[key] = (flow, peer.Stage(), sides);
            }
        }
        return null;
    }

    // A stage containing both directions of a transfer can force unrelated
    // flows around several cards. Keep aligned rows elsewhere and borrow only
    // the column where spreading removes the most intermediate rows.
    public static RowOption? CompactColumn(IReadOnlyList<JsonObject> rows, DataflowDoc dataflow, Func<List<JsonObject>?> distribute)
    {
        var flows = dataflow.Flows;
        var verticalPairs = DataflowTracks.VerticalExchanges(dataflow);
        if (verticalPairs.Count == 0) return null;
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rows.Count; i++) index[rows[i].Id()] = i;
        if (flows.Any(flow => !index.ContainsKey(flow.From()) || !index.ContainsKey(flow.To()))) return null;
        var stages = new JsSet<double>();
        foreach (var flow in verticalPairs.Keys) stages.Add(rows[index[flow.From()]].Stage());
        double Skipped(IReadOnlyList<JsonObject> grid, double stage)
        {
            var total = 0.0;
            foreach (var flow in flows)
            {
                JsonObject from = grid[index[flow.From()]], to = grid[index[flow.To()]];
                if (from.Stage() == stage && to.Stage() == stage) total += Math.Max(0, Math.Abs(from.Row() - to.Row()) - 1);
            }
            return total;
        }
        double best = double.NaN, saved = 0;
        List<JsonObject>? spread = null;
        foreach (var stage in stages)
        {
            var before = Skipped(rows, stage);
            if (before < 2) continue;
            spread ??= distribute();
            if (spread is null) return null;
            var improvement = before - Skipped(spread, stage);
            if (improvement > saved)
            {
                best = stage;
                saved = improvement;
            }
        }
        if (saved == 0) return null;
        var compact = rows.Select((node, i) => node.Stage() == best ? spread![i] : node).ToList();
        JsonObject Source(JsonObject flow) => compact[index[flow.From()]];
        JsonObject Target(JsonObject flow) => compact[index[flow.To()]];
        double Distance(JsonObject flow) => Math.Abs(Source(flow).Stage() - Target(flow).Stage());
        double Reach(JsonObject flow) => Math.Abs(Source(flow).Row() - Target(flow).Row());
        // The fast path is for mostly straight pipelines. Skip a full routing
        // trial if even the grid cannot align half of the transfers.
        if (flows.Count(flow => Distance(flow) + Reach(flow) == 1) * 2 < flows.Count) return null;
        // Keep both ends of shared transfers in the same order. For an
        // aligned fan, the longer branch leaves on the outside. A flow ID
        // should never decide which branch crosses the shorter one.
        double CompareTies(JsonObject a, JsonObject b)
        {
            var rank = Distance(a) != 0 || Distance(b) != 0
                ? Js.Or(Distance(a) - Distance(b), Source(b).Stage() - Source(a).Stage())
                : Js.Or(Source(a).Row() - Source(b).Row(), Reach(b) - Reach(a));
            return Js.Or(rank, IndexOf(flows, a) - IndexOf(flows, b));
        }
        return new(compact, new() { VerticalPairs = verticalPairs, CompareTies = CompareTies });
    }

    static int IndexOf(IReadOnlyList<JsonObject> flows, JsonObject? flow)
    {
        for (var i = 0; i < flows.Count; i++) if (ReferenceEquals(flows[i], flow)) return i;
        return -1;
    }

    // A row order and its reflection have the same inversion count. Port
    // order, labels and long bypasses can break that tie. Try at most one
    // change of ports and one reflection, only on fully automatic grids.
    public static IEnumerable<RowOption> CrowdedRowOptions(RenderContext ctx, Result current, List<JsonObject>? spread)
    {
        if (current.Routing?.RowPlan is not { } plan) yield break;
        var (rows, flows) = (plan.Rows, plan.Flows);
        if (OppositeBranches(rows, flows) is { } channels) yield return new([.. rows], new() { InitialChannels = channels });
        if (spread is null || current.Crossings < 2) yield break;
        var reflected = spread.Select(node => StageRows.WithRow(ctx, node, Layout.RowTops.Length - 1 - node.Row())).ToList();
        if (reflected.Where((node, i) => node.Row() != rows[i].Row()).Any())
            yield return new(reflected, new() { InitialChannels = OppositeBranches(reflected, flows) });
    }

    static Func<JsonObject, JsonObject, double> PortOrder(JsMap<string, JsonObject> boxes)
    {
        double Span(JsonObject flow) => Math.Abs(boxes.Get(flow.To())!.Row() - boxes.Get(flow.From())!.Row());
        double Direction(JsonObject flow) => Sign(boxes.Get(flow.To())!.Stage() - boxes.Get(flow.From())!.Stage());
        return (a, b) => Js.Or(Span(b) - Span(a), Direction(b) - Direction(a));
    }

    static bool Joins(JsonObject flow, JsonObject a, JsonObject b) => (flow.From() == a.Id() && flow.To() == b.Id()) || (flow.To() == a.Id() && flow.From() == b.Id());

    // A transfer passing a sibling can run into an incoming connection
    // on that sibling. Try the branch on the opposite side of the hub in
    // its place. Move both rows as units to preserve straight runs.
    static RowOption? SwapBranches(RenderContext ctx, IReadOnlyList<JsonObject> rows, IReadOnlyList<JsonObject> flows, JsonObject a, JsonObject b, List<JsonObject> peers)
    {
        if (Math.Abs(a.Row() - b.Row()) != 2) return null;
        JsonObject? At(double row) => rows.FirstOrDefault(node => node.Stage() == a.Stage() && node.Row() == row);
        var middle = At((a.Row() + b.Row()) / 2);
        if (middle is null || !peers.Any(flow => flow.From() == middle.Id() || flow.To() == middle.Id())) return null;
        foreach (var hub in new[] { a, b })
        {
            var peer = At(2 * hub.Row() - middle.Row());
            bool Linked(JsonObject node) => flows.Any(flow => Joins(flow, hub, node));
            if (peer is null || !Linked(peer) || !Linked(middle)) continue;
            var moved = rows.Select(node => node.Row() == peer.Row() || node.Row() == middle.Row()
                ? StageRows.WithRow(ctx, node, 2 * hub.Row() - node.Row()) : node).ToList();
            return new(moved, new() { CompareTies = PortOrder(DataflowTracks.ById(moved)) });
        }
        return null;
    }

    // A through route can cross a vertical transfer even when the row
    // itself is empty. Exchange its row with either end of that transfer
    // in the two outer columns together. Keep aligned pairs together and
    // let a link that now spans a sibling go around the outside.
    static IEnumerable<RowOption> EdgeRows(RenderContext ctx, IReadOnlyList<JsonObject> rows, JsMap<string, JsonObject> boxes, double lastStage,
        IReadOnlyList<JsonObject> flows, JsonObject vertical, List<JsonObject> peers)
    {
        JsonObject a = boxes.Get(vertical.From())!, b = boxes.Get(vertical.To())!;
        var aStage = a.Stage();
        if (aStage == 0 || aStage == lastStage) yield return new([.. rows], new() { Outside = new(vertical, OuterSide(aStage)) });
        foreach (var peer in peers)
        {
            foreach (var target in new[] { boxes.Get(peer.From())!, boxes.Get(peer.To())! })
            {
                double stage = target.Stage(), row = target.Row();
                if (stage != 0 && stage != lastStage) continue;
                if (Math.Abs(stage - aStage) != 1 || !Between(row, a.Row(), b.Row())) continue;
                foreach (var (end, other) in new[] { (a, b), (b, a) })
                {
                    var moved = rows.Select(node =>
                    {
                        if (node.Stage() != aStage && node.Stage() != stage) return node;
                        if (node.Row() == end.Row()) return StageRows.WithRow(ctx, node, row);
                        if (node.Row() == row) return StageRows.WithRow(ctx, node, end.Row());
                        return node;
                    }).ToList();
                    var sibling = rows.FirstOrDefault(node => node.Stage() == stage && node.Row() == other.Row());
                    var link = sibling is null ? null : flows.FirstOrDefault(flow => Joins(flow, sibling, target));
                    yield return new(moved, new() { Outside = link is null ? null : new(link, OuterSide(stage)) });
                }
            }
        }
    }

    // A branch to the adjacent stage can leave from the back of a busy
    // face. If another route blocks that side, insert the destination row
    // just beyond the source and shift the intervening rows as a block.
    static IEnumerable<RowOption> BranchRows(RenderContext ctx, IReadOnlyList<JsonObject> rows, JsMap<string, JsonObject> boxes, IReadOnlyList<JsonObject> flows, JsonObject flow)
    {
        JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
        foreach (var (hub, tip) in new[] { (a, b), (b, a) })
        {
            double hubRow = hub.Row(), hubStage = hub.Stage(), tipRow = tip.Row();
            if (rows.Any(node => node.Row() == tipRow && node.Stage() == hubStage)) continue;
            var direction = tip.Stage() - hubStage;
            var outside = new Bypass(flow, direction > 0 ? "left" : "right");
            bool Obstructs(JsonObject node, JsonObject other, double limit) => node.Stage() == hubStage
                && (other.Stage() - hubStage) * direction < 0 && Between(node.Row(), hubRow, limit);
            bool Clear(double limit) => !flows.Any(f => boxes.Get(f.From())! is var from && boxes.Get(f.To())! is var to
                && (Obstructs(from, to, limit) || Obstructs(to, from, limit)));
            if (Clear(tipRow)) yield return new([.. rows], new() { Outside = outside });
            var step = Sign(hubRow - tipRow);
            var last = hubRow + step;
            if (last < 0 || last >= Layout.RowTops.Length || !Clear(last + step)) continue;
            var moved = rows.Select(node =>
            {
                var row = node.Row();
                if (row == tipRow) return StageRows.WithRow(ctx, node, last);
                if (row == last || Between(row, tipRow, last)) return StageRows.WithRow(ctx, node, row - step);
                return node;
            }).ToList();
            yield return new(moved, new() { Outside = outside });
        }
    }

    // A return spanning several columns can cut through both arms of a
    // fork. Put the through row between the two arms, then wrap the return
    // around the outer column. Exchange whole rows to keep the pipeline
    // aligned. Only the outer endpoint needs an empty slot.
    static RowOption? OuterReturn(RenderContext ctx, RowPlan plan, JsMap<string, JsonObject> boxes)
    {
        var rows = plan.Rows;
        var last = Js.MaxOf(rows.Select(node => node.Stage()));
        foreach (var (flow, peers) in plan.CrossedFlows.Entries)
        {
            JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            if (Math.Abs(a.Stage() - b.Stage()) < 2) continue;
            foreach (var (tip, end) in new[] { (a, b), (b, a) })
            {
                if (tip.Stage() != 0 && tip.Stage() != last) continue;
                foreach (var peer in peers)
                {
                    JsonObject from = boxes.Get(peer.From())!, to = boxes.Get(peer.To())!;
                    var (arm, hub) = from.Stage() == end.Stage() ? (from, to) : (to, from);
                    if ((tip.Row() != end.Row() && tip.Row() != hub.Row())
                        || arm.Stage() != end.Stage() || !Between(hub.Stage(), tip.Stage(), end.Stage())
                        || !Between(end.Row(), hub.Row(), arm.Row())
                        || rows.Any(node => node.Stage() == tip.Stage() && node.Row() == arm.Row())) continue;
                    var moved = rows.Select(node =>
                    {
                        if (ReferenceEquals(node, tip)) return StageRows.WithRow(ctx, node, arm.Row());
                        if (node.Stage() == tip.Stage() && tip.Row() == hub.Row()) return node;
                        if (node.Row() == end.Row()) return StageRows.WithRow(ctx, node, hub.Row());
                        if (node.Row() == hub.Row()) return StageRows.WithRow(ctx, node, end.Row());
                        return node;
                    }).ToList();
                    var initialChannels = new Channels();
                    var assigned = DataflowTracks.ById(moved);
                    foreach (var branch in plan.Flows)
                    {
                        JsonObject c = assigned.Get(branch.From())!, d = assigned.Get(branch.To())!;
                        if ((c.Id() == hub.Id() ? d.Stage() == end.Stage() : d.Id() == hub.Id() && c.Stage() == end.Stage())
                            && Math.Abs(c.Row() - d.Row()) == 1)
                            initialChannels.Set(branch, c.Row() < d.Row() ? ("bottom", "top") : ("top", "bottom"));
                    }
                    return new(moved, new() { InitialChannels = initialChannels, Outside = new(flow, OuterSide(tip.Stage())) });
                }
            }
        }
        return null;
    }

    // Start with the least tangled of the orders already routed. A bad
    // initial port choice can otherwise discard a good stage assignment.
    static IEnumerable<RowOption> AlternateRows(RenderContext ctx, IReadOnlyList<RowPlan> plans)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sorted = plans.ToList();
        Js.Sort(sorted, (a, b) => a.Crossings - b.Crossings);
        foreach (var (rows, flows, crossedFlows, _) in sorted)
        {
            var boxes = DataflowTracks.ById(rows);
            var lastStage = Js.MaxOf(rows.Select(node => node.Stage()));
            foreach (var (flow, peers) in crossedFlows.Entries)
            {
                JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
                if (Math.Abs(a.Row() - b.Row()) < 2 || Math.Abs(a.Stage() - b.Stage()) > 1) continue;
                var options = a.Stage() == b.Stage() ? EdgeRows(ctx, rows, boxes, lastStage, flows, flow, peers) : BranchRows(ctx, rows, boxes, flows, flow);
                foreach (var option in options)
                {
                    var outside = option.Routing.Outside;
                    var key = string.Concat(option.Rows.Select(node => Js.Num(node.Row()))) + "/" + Js.Num(IndexOf(flows, outside?.Flow)) + "/" + outside?.Side;
                    if (!seen.Add(key)) continue;
                    yield return option;
                    if (seen.Count == 2) yield break;
                }
            }
        }
    }

    public static IEnumerable<RowOption> Options(RenderContext ctx, IReadOnlyList<RowPlan> plans)
    {
        var (rows, flows, crossedFlows, _) = plans[0];
        var boxes = DataflowTracks.ById(rows);
        if (OuterReturn(ctx, plans[0], boxes) is { } wrap) yield return wrap;
        foreach (var option in AlternateRows(ctx, plans)) yield return option;
        // Keep both existing row proposals available. Only try one branch
        // exchange if the chosen order still has an obstruction.
        foreach (var (flow, peers) in crossedFlows.Entries)
        {
            JsonObject a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            if (a.Stage() != b.Stage()) continue;
            if (SwapBranches(ctx, rows, flows, a, b, peers) is { } swap)
            {
                yield return swap;
                break;
            }
        }
        // One last trial for intersecting branches on a common node. When
        // their peer coordinates tie, try the farther transfer first, then
        // the forward request before the reply. IDs can otherwise decide
        // which route gets trapped between two ports.
        var compareTies = PortOrder(boxes);
        bool CanReorder(JsonObject a, JsonObject b)
        {
            var shared = new[] { a.From(), a.To() }.FirstOrDefault(id => id == b.From() || id == b.To());
            if (shared is null || compareTies(a, b) == 0) return false;
            JsonObject Peer(JsonObject flow) => boxes.Get(flow.From() == shared ? flow.To() : flow.From())!;
            return Peer(a).Stage() == Peer(b).Stage() || Peer(a).Row() == Peer(b).Row();
        }
        if (crossedFlows.Entries.Any(entry => entry.Value.Any(b => CanReorder(entry.Key, b)))) yield return new([.. rows], new() { CompareTies = compareTies });
    }

    static bool FitsGrid(Result before, Result after, Bypass? outside)
    {
        BypassCapture a = before.Routing!, b = after.Routing!;
        // Wrapping a long return costs the width of its endpoint and a
        // change of row. Spend at most one row per eliminated crossing, only
        // for a clean grid with no additional bends or canvas growth.
        var wrap = outside is not null && a.Crossings >= 2 && b.Crossings == 0 && b.Bends <= a.Bends
            && after.Distance <= before.Distance + a.Crossings * RowPitch;
        if (!wrap && after.Distance > before.Distance * 1.08) return false;
        if (b.Width <= a.Width && b.Height <= a.Height
            && b.Routes!.Entries.All(entry => entry.Value.Length <= a.Routes!.Get(entry.Key)!.Length
                + Layout.ColGap + (wrap && ReferenceEquals(entry.Key, outside!.Flow) ? 2 * RowPitch : 0))) return true;
        // Spend a spare row only to eliminate multiple crossings outright
        // with less ink and fewer turns. Limit the longest single connector.
        static double Longest(BypassCapture plan) => Js.MaxOf(plan.Routes!.Values.Select(path => path.Length));
        return a.Crossings >= 2 && b.Crossings == 0 && b.Bends < a.Bends && after.Distance < before.Distance
            && Longest(b) <= Longest(a) + RowPitch
            && b.Width <= a.Width + Layout.LabelH && b.Height <= a.Height + RowPitch + Layout.LabelH;
    }

    static (int Direct, double Longest, double LongestDetour, double TotalDetour) RouteLengths(BypassCapture plan)
    {
        var direct = 0;
        double longest = 0, longestDetour = 0, totalDetour = 0;
        foreach (var route in plan.Routes!.Values)
        {
            if (route.Bends == 0) direct++;
            var extra = route.Length - route.Length / route.Stretch;
            longest = Math.Max(longest, route.Length);
            longestDetour = Math.Max(longestDetour, extra);
            totalDetour += extra;
        }
        return (direct, longest, longestDetour, totalDetour);
    }

    // A short connector around a neighbour can have a large stretch ratio.
    // Assess the extra distance in pixels. Allow up to one more row for a
    // grid that reduces both crossings and bends without adding total ink.
    public static bool ClearerGrid(Result before, Result after)
    {
        if (before.Routing is not { } a || after.Routing is not { } b || b.Crossings >= a.Crossings || b.Bends >= a.Bends || after.Distance > before.Distance
            || b.Width > a.Width + Layout.LabelH || b.Height > a.Height + RowPitch + Layout.LabelH
            || b.MergedTurns > a.MergedTurns || b.TouchingTurns > a.TouchingTurns
            || after.Budget!.MaxBends > before.Budget!.MaxBends) return false;
        var (prev, next) = (RouteLengths(a), RouteLengths(b));
        return next.Direct >= prev.Direct && next.Longest <= prev.Longest + Layout.ColGap
            && next.LongestDetour <= prev.LongestDetour + RowPitch && next.TotalDetour <= prev.TotalDetour + Layout.ColGap
            && ReturnRouting.SharedCorridorCount(b) <= ReturnRouting.SharedCorridorCount(a)
            && DataflowTracks.DetachedFlowLabels(b.Routes!, 0).Count <= DataflowTracks.DetachedFlowLabels(a.Routes!, 0).Count
            && ReturnRouting.ClearsTurns(a, b, 1);
    }

    public static bool ClearsRowCrossing(Result before, Result after, Bypass? outside)
    {
        var a = before.Routing!;
        if (after.Routing is not { } b || b.Crossings >= a.Crossings || b.Bends > a.Bends + 2
            || b.MergedTurns > a.MergedTurns || b.TouchingTurns > a.TouchingTurns || b.Counterflows.Count > a.Counterflows.Count
            || after.Budget!.MaxBends > Math.Max(2, before.Budget!.MaxBends)
            || after.MaxStretch > Math.Max(1.35, before.MaxStretch) + 0.0001
            || after.Budget.RoutesOverSuggestedBends > before.Budget.RoutesOverSuggestedBends
            || after.Budget.RoutesOverSuggestedStretch > before.Budget.RoutesOverSuggestedStretch
            || b.CrossedPairs!.Entries.Any(entry => entry.Value > a.CrossedPairs!.Get(entry.Key))
            || !FitsGrid(before, after, outside) || ReturnRouting.SharedCorridorCount(b) > ReturnRouting.SharedCorridorCount(a) || !ReturnRouting.ClearsTurns(a, b)
            || (before.HasLegend && !after.HasLegend)) return false;
        if (outside is not null && (b.Routes!.Get(outside.Flow) is not { Bends: <= 2 } route || route.Sides.FromSide != outside.Side || route.Sides.ToSide != outside.Side)) return false;
        var prior = DataflowTracks.DetachedFlowLabels(a.Routes!, 4);
        return DataflowTracks.DetachedFlowLabels(b.Routes!, 4).All(prior.Has);
    }
}
