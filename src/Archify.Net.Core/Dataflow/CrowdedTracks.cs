using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;

namespace Archify.Net;

// crowded-tracks.mjs at v3.5.0.
internal static class CrowdedTracks
{
    const double Spacing = 18;
    const double Gutter = Layout.StageW / 2 + 16;

    static bool Occupied(JsMap<JsonObject, RouteMetrics> routes, string id, string side, JsonObject? ignore = null, Func<Pt, bool>? blocks = null) =>
        routes.Entries.Any(entry => !ReferenceEquals(entry.Key, ignore)
            && ((entry.Key.From() == id && entry.Value.Sides.FromSide == side && (blocks is null || blocks(entry.Value.Points[0])))
                || (entry.Key.To() == id && entry.Value.Sides.ToSide == side && (blocks is null || blocks(entry.Value.Points[^1])))));

    // A transfer to the last column can cut through several shorter branches.
    // Reserve a clear outer port and rotate the existing departure slots in
    // order. Each neighbouring elbow keeps its vertical track and arrival.
    static IEnumerable<Proposal> OuterRuns(BypassCapture plan, double lastStage)
    {
        var (routes, boxes) = (plan.Routes!, plan.Boxes!);
        foreach (var (flow, peers) in plan.RowPlan!.CrossedFlows.Entries)
        {
            if (peers.Count < 3) continue;
            var route = routes.Get(flow)!;
            Box from = boxes.Get(flow.From())!, to = boxes.Get(flow.To())!;
            double fromStage = from.Stage(), toStage = to.Stage();
            var direction = Sign(toStage - fromStage);
            var side = direction > 0 ? "right" : "left";
            if (Math.Abs(toStage - fromStage) < 2 || route.Bends < 4
                || (toStage != 0 && toStage != lastStage) || route.Sides.FromSide != side
                || Occupied(routes, to.Id, side)) continue;
            var top = Layout.RowTops[0] - Spacing;
            var bottom = Js.MaxOf(boxes.Values.Select(node => node.Y + node.Height)) + Spacing;
            var down = bottom <= plan.Height - Layout.StageBottomPad - 6 && bottom - from.Cy < from.Cy - top;
            var y = down ? bottom : top;
            var end = Geometry.Anchor(to, side);
            var outer = end.X + direction * Spacing;
            Pt[] tail = [new(outer, y), new(outer, end.Y), end];
            var near = down ? "bottom" : "top";
            var tip = Geometry.Anchor(from, near);
            if (Math.Abs(tip.Y - y) <= Spacing && !Occupied(routes, from.Id, near))
                yield return new(flow, [tip, new(tip.X, y), .. tail]) { Sides = (near, side), LabelSegment = 1 };
            var start = route.Points[0];
            var siblings = routes.Entries.Where(entry => entry.Key.From() == flow.From() && entry.Value.Sides.FromSide == side
                && Math.Abs(entry.Value.Points[0].Y - y) < Math.Abs(start.Y - y)).ToList();
            Js.Sort(siblings, (a, b) => Math.Abs(a.Value.Points[0].Y - start.Y) - Math.Abs(b.Value.Points[0].Y - start.Y));
            if (siblings.Any(entry => entry.Value.Points is var points && (points.Count != 4 || points[0].Y != points[1].Y
                || points[1].X != points[2].X))) continue;
            var moves = new JsMap<JsonObject, List<Pt>>();
            foreach (var (other, sibling) in siblings)
            {
                var points = sibling.Points;
                moves.Set(other, [start, new(points[1].X, start.Y), .. points.Skip(2)]);
                start = points[0];
            }
            var x = from.Cx + direction * Gutter;
            yield return new(flow, [start, new(x, start.Y), new(x, y), .. tail])
            {
                Sides = (side, side), LabelSegment = 2, Moves = moves, Release = [.. moves.Keys],
            };
        }
    }

    // Separate a two-turn elbow from a longer detour without shifting the
    // ports. Move towards the middle of the gap before trying the other side.
    static IEnumerable<Proposal> SplitTracks(BypassCapture plan, List<CorridorHit> overlaps)
    {
        foreach (var hit in overlaps)
        {
            foreach (var routed in new[] { hit.Left, hit.Right })
            {
                var (flow, points) = (routed.Relation, routed.Points);
                if (points.Count != 4 || points[1].X != points[2].X) continue;
                Pt a = points[0], b = points[1], end = points[3];
                var direction = Sign(end.X - a.X);
                var toward = Js.Or(Sign((a.X + end.X) / 2 - b.X), direction);
                foreach (var x in new[] { b.X + Spacing * toward, b.X - Spacing * toward })
                {
                    if ((x - a.X) * direction < 16 || (end.X - x) * direction < 16) continue;
                    yield return new(flow, [a, new(x, a.Y), new(x, end.Y), end]) { Sides = plan.Routes!.Get(flow)!.Sides, LabelSegment = 1 };
                }
            }
        }
    }

    // A long return should arrive on the side it came from, without cutting
    // across the straight arrow entering the same card.
    static IEnumerable<Proposal> OrderedArrivals(BypassCapture plan)
    {
        var (routes, boxes) = (plan.Routes!, plan.Boxes!);
        foreach (var (flow, peers) in plan.RowPlan!.CrossedFlows.Entries)
        {
            var (points, sides) = (routes.Get(flow)!.Points, routes.Get(flow)!.Sides);
            var to = boxes.Get(flow.To())!;
            if (points.Count != 6 || boxes.Get(flow.From())!.Stage() != to.Stage()
                || points[0].X != points[1].X || points[2].X != points[3].X || points[4].X != points[5].X) continue;
            var (a, b, c, d, e, end) = (points[0], points[1], points[2], points[3], points[4], points[5]);
            var side = Sign(c.X - to.Cx);
            var rail = to.Cx + side * Gutter;
            if (Math.Abs(rail - c.X) > Spacing) continue;
            foreach (var other in peers)
            {
                var r = routes.Get(other)!;
                if (other.To() != flow.To() || r.Sides.ToSide != sides.ToSide || r.Points.Count != 2) continue;
                var x = r.Points[1].X + side * Spacing;
                if (!Geometry.PortHasCornerClearance(to, sides.ToSide, new(x, end.Y))
                    || Occupied(routes, to.Id, sides.ToSide, flow, point => Math.Abs(x - point.X) < Spacing)) continue;
                yield return new(flow, [a, b, new(rail, c.Y), new(rail, d.Y), new(x, e.Y), new(x, end.Y)])
                {
                    Sides = sides, LabelSegment = 2, Release = [other],
                };
            }
        }
    }

    // Share one length budget across all changes. Recheck the actual rounded
    // SVG for each accepted step, including the labels of displaced siblings.
    public static Result? ClearCrowdedTracks(BypassCapture plan, double lastStage, Func<Probe, BypassCapture, Result?> attempt, Func<Result, bool> verified)
    {
        if (plan.RowPlan is null || plan.Crossings < 2) return null;
        var paths = plan.Routes!.Values.ToList();
        var limit = paths.Aggregate(0.0, (sum, route) => sum + route.Length) * 1.08;
        var stretch = Js.MaxOf(paths.Select(route => route.Stretch), 1.35);
        Result? result = null;
        var overlaps = ReturnRouting.SharedCorridors(plan.Routes);
        void Improve(IEnumerable<Proposal> options, int probes, int saved)
        {
            foreach (var option in options)
            {
                if (probes-- == 0) break;
                var candidate = new BypassCapture();
                try
                {
                    var next = attempt(new(option with { Corner = true }, plan), candidate);
                    if (next is null || next.Distance > limit || next.MaxStretch > stretch + 0.0001
                        || candidate.Width > plan.Width || candidate.Height > plan.Height
                        || candidate.Crossings > plan.Crossings - saved || candidate.Bends > plan.Bends
                        || candidate.TouchingTurns > plan.TouchingTurns || candidate.MergedTurns > plan.MergedTurns
                        || candidate.CrossedPairs!.Entries.Any(entry => entry.Value > plan.CrossedPairs!.Get(entry.Key))) continue;
                    var route = candidate.Routes!.Get(option.Flow)!;
                    var removed = plan.Crossings - candidate.Crossings;
                    if (saved >= 3 && (route.Stretch > 1.5 || route.Length > plan.Routes!.Get(option.Flow)!.Length + removed * 160)) continue;
                    var remaining = ReturnRouting.SharedCorridors(candidate.Routes);
                    if (remaining.Count > overlaps.Count || (saved == 0 && remaining.Count == overlaps.Count)
                        || !ReturnRouting.ClearsTurns(plan, candidate, saved)) continue;
                    var prior = DataflowTracks.DetachedFlowLabels(plan.Routes!, 0);
                    if (DataflowTracks.DetachedFlowLabels(candidate.Routes, 0).Any(flow => !prior.Has(flow)) || !verified(next)) continue;
                    plan = candidate;
                    overlaps = remaining;
                    result = next;
                    return;
                }
                catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
            }
        }
        Improve(OuterRuns(plan, lastStage), 2, 3);
        if (overlaps.Count > 0) Improve(SplitTracks(plan, overlaps), 2, 0);
        if (plan.RowPlan is not null) Improve(OrderedArrivals(plan), 1, 1);
        return result;
    }
}
