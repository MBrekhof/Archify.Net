using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;
using FlowPairs = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>;
using FlowPath = Archify.Net.DataflowCompilation.RoutedPath;

namespace Archify.Net;

// return-routing.mjs at v3.5.0.
internal static class ReturnRouting
{
    // A transfer and its reply can share a shaft without a proper crossing.
    public static List<CorridorHit> SharedCorridors(JsMap<JsonObject, RouteMetrics> routes) => Geometry.CollectAmbiguousCorridors(
        routes.Entries.Select(entry => new RoutedRelation(entry.Value.Points, entry.Key)), includeSharedEndpoints: (_, _) => true);

    public static int SharedCorridorCount(BypassCapture plan) => SharedCorridorCount(plan.Routes!);
    public static int SharedCorridorCount(JsMap<JsonObject, RouteMetrics> routes) => SharedCorridors(routes).Count;

    // The grid may take a vertical transfer around the same side as the
    // intervening card's inlet. Use the other face of both endpoints if
    // that removes the crossing. Rows can be fixed, ports must be free.
    public static Bypass? BlockedReturn(BypassCapture routing)
    {
        var (routes, boxes) = (routing.Routes!, routing.Boxes!);
        foreach (var (flow, peers) in routing.CrossedFlows!.Entries)
        {
            Box a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            double aStage = a.Stage(), bStage = b.Stage();
            if (routes.Get(flow)!.Bends != 4 || HasPinnedFlowGeometry(flow)) continue;
            // A skipped column can have a whole chain of vertical transfers.
            // Keep its four turns, but take the two outward ports and travel
            // below the occupied rows instead of cutting through that chain.
            if (Math.Abs(aStage - bStage) >= 2 && peers.Count >= 2)
            {
                var sides = aStage < bStage ? ("left", "right") : ("right", "left");
                var top = a.Row() <= b.Row() ? a : b;
                var over = routes.Entries.Where(entry => (entry.Key.To() == top.Id || entry.Key.From() == top.Id)
                    && !HasPinnedFlowGeometry(entry.Key) && boxes.Get(entry.Key.From())!.Row() == boxes.Get(entry.Key.To())!.Row()
                    && (entry.Value.Bends == 0 || entry.Value.Sides is { FromSide: "top", ToSide: "top" })).Select(entry => entry.Key).FirstOrDefault();
                return new(flow, Sides: sides) { Over = over };
            }
            if (aStage != bStage) continue;
            foreach (var peer in peers)
            {
                Box from = boxes.Get(peer.From())!, to = boxes.Get(peer.To())!;
                var (middle, other) = from.Stage() == aStage ? (from, to) : (to, from);
                if (middle.Stage() != aStage || other.Stage() == aStage
                    || (middle.Row() - a.Row()) * (middle.Row() - b.Row()) >= 0) continue;
                return new(flow, other.Stage() < aStage ? "right" : "left");
            }
        }
        return null;
    }

    // The two grid paths around a card in the same stage sometimes both choose
    // the near side. Reflect the outer path, keeping its four turns and ports.
    public static void SplitVerticalReturns(IReadOnlyList<(JsonObject First, JsonObject Second)> pairs, JsMap<string, Box> nodes,
        Func<JsonObject, FlowPath> pathFor, JsMap<JsonObject, FlowPath> pathCache, Func<IReadOnlyList<Pt>, double> length,
        Func<JsonObject, List<Pt>, bool> intrudesNode, Func<JsonObject, List<Pt>, bool> sharesCorridor,
        Func<JsonObject, List<Pt>, List<JsonObject>> crossingFlows, Func<JsonObject, bool> supportsAutomaticCrossover)
    {
        foreach (var (first, second) in pairs)
        {
            var node = nodes.Get(first.From())!;
            if (node.Stage() != nodes.Get(first.To())!.Stage()) continue;
            foreach (var flow in new[] { first, second })
            {
                var points = pathFor(flow).Points;
                var peer = pathFor(ReferenceEquals(flow, first) ? second : first).Points;
                if (points.Count != 6 || peer.Count != 6) continue;
                var (start, a, b, c, d, end) = (points[0], points[1], points[2], points[3], points[4], points[5]);
                var side = start.X - peer[^1].X;
                if (a.X != start.X || d.X != end.X || b.X != c.X
                    || peer[2].X != b.X || peer[3].X != b.X
                    || side * (end.X - peer[0].X) <= 0 || side * (b.X - node.Cx) >= 0) continue;
                var x = 2 * node.Cx - b.X;
                List<Pt> next = [start, a, new(x, b.Y), new(x, c.Y), d, end];
                if (length(next) > length(points) || intrudesNode(flow, next) || sharesCorridor(flow, next)
                    || !crossingFlows(flow, next).All(supportsAutomaticCrossover)) continue;
                pathCache.Set(flow, Routed(next));
            }
        }
    }

    // An opposing pair may share the vertical part of two elbows. Slide one
    // turn at a time in port order. Reversing the direction reverses that order.
    static IEnumerable<Proposal> ElbowMoves((JsonObject First, JsonObject Second) pair, JsMap<JsonObject, RouteMetrics> routes)
    {
        var (leaving, back) = pair;
        List<Pt> a = routes.Get(leaving)!.Points, b = routes.Get(back)!.Points;
        if (a.Count != 4 || b.Count != 4 || a[1].X != b[1].X
            || (a[0].Y - b[3].Y) * (a[3].Y - b[0].Y) <= 0) yield break;
        var side = Sign((a[0].Y - b[3].Y) * (a[0].Y - a[3].Y) * (a[3].X - a[0].X));
        foreach (var flow in new[] { leaving, back })
        {
            var (points, sides) = (routes.Get(flow)!.Points, routes.Get(flow)!.Sides);
            Pt start = points[0], end = points[3];
            var x = points[1].X + (ReferenceEquals(flow, leaving) ? side : -side) * 8;
            if (x < Math.Min(start.X, end.X) + 16 || x > Math.Max(start.X, end.X) - 16) continue;
            yield return new(flow, [start, new(x, start.Y), new(x, end.Y), end])
            {
                Sides = sides, Release = [ReferenceEquals(flow, leaving) ? back : leaving], Counterflow = true,
            };
        }
    }

    static int TurnContacts(List<Pt> a, List<Pt> b)
    {
        var count = 0;
        for (var i = 1; i < a.Count - 1; i++)
            for (var j = 1; j < b.Count - 1; j++)
                if (Js.Hypot(a[i].X - b[j].X, a[i].Y - b[j].Y) < 4) count++;
        return count;
    }

    // Rounded corners can touch even when the square elbows don't intersect.
    // Check changed pairs, including neighbours with more than two turns.
    public static bool ClearsTurns(BypassCapture before, BypassCapture after, double minimumSaved = 0, Func<JsonObject, bool>? pinned = null)
    {
        pinned ??= HasPinnedFlowGeometry;
        static CrossingPath Drawn(List<Pt> points) => RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(points));
        var paths = before.Routes!.Entries.Select(entry =>
        {
            var points = entry.Value.Points;
            var next = after.Routes!.Get(entry.Key)!.Points;
            var moved = !points.SequenceEqual(next);
            var a = Drawn(points);
            return (Flow: entry.Key, Moved: moved, Points: points, Next: next, A: a, B: moved ? Drawn(next) : a);
        }).ToList();
        var delta = 0;
        for (var i = 0; i < paths.Count; i++)
        {
            var first = paths[i];
            if (first.Moved && pinned(first.Flow)) return false;
            for (var j = 0; j < i; j++)
            {
                var other = paths[j];
                if (!first.Moved && !other.Moved) continue;
                if (TurnContacts(first.Next, other.Next) > TurnContacts(first.Points, other.Points)) return false;
                int prev = RouteCrossings.VisibleCrossings(first.A, other.A).Count, next = RouteCrossings.VisibleCrossings(first.B, other.B).Count;
                if (next > prev && next > after.CrossedPairs!.Get(j * paths.Count + i)) return false;
                delta += next - prev;
            }
        }
        return delta <= -minimumSaved;
    }

    public static BuildOutcome SeparateCounterflows(BuildOutcome current, FlowPairs exchanges, Func<PortPlan, BuildOutcome> buildWithBypass,
        Func<PortPlan, Probe, BypassCapture, Result?> attempt, Func<BypassCapture, BypassCapture, bool> fits)
    {
        bool Consider(Func<BuildOutcome> build)
        {
            try
            {
                var next = build();
                var (result, candidate, baseline) = (next.Svg, next.Baseline, current.Baseline);
                if (result is null || candidate.Counterflows.Count >= baseline.Counterflows.Count
                    || candidate.Crossings > baseline.Crossings || candidate.MergedTurns > baseline.MergedTurns
                    || candidate.TouchingTurns > baseline.TouchingTurns || !fits(candidate, baseline)
                    || SharedCorridorCount(candidate) >= SharedCorridorCount(baseline) || !ClearsTurns(baseline, candidate)) return false;
                // Opposite arrows are easy to misread even when the caption is only
                // a few pixels away. Check all the way down to the 4px clearance.
                var missed = DataflowTracks.DetachedFlowLabels(candidate.Routes!, 4);
                if (missed.Count > 0)
                {
                    var placement = candidate.FinishLabels!(missed, null);
                    var remaining = placement is not null ? DataflowTracks.DetachedFlowLabels(candidate.Routes!, 4) : missed;
                    var previous = DataflowTracks.DetachedFlowLabels(baseline.Routes!, 4);
                    if (remaining.Any(flow => !previous.Has(flow))) return false;
                    result = result.With(placement);
                }
                current = next with { Svg = result };
                return true;
            }
            catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { return false; }
        }

        // Reuse the normal row, validation and endpoint checks. Only try a
        // second port arrangement if the finished scene contains counterflow.
        var pairs = current.PortPlan.Exchanges ?? exchanges;
        if (current.PortPlan.Mode != "separate" || pairs.Count > 0
            || current.Baseline.Counterflows.Any(pair => current.Baseline.Routes!.Get(pair.First)!.Points.Count == 6
                && current.Baseline.Routes.Get(pair.Second)!.Points.Count == 6))
        {
            Consider(() => buildWithBypass(current.PortPlan with { Mode = "separate", Returns = current.Baseline.Counterflows, Exchanges = pairs }));
        }
        foreach (var pair in current.Baseline.Counterflows.Take(4).ToList())
        {
            foreach (var proposal in ElbowMoves(pair, current.Baseline.Routes!))
            {
                var accepted = Consider(() =>
                {
                    var candidate = new BypassCapture();
                    var result = attempt(current.PortPlan, new(proposal, current.Baseline), candidate);
                    return new(result, candidate, current.PortPlan);
                });
                if (accepted) break;
            }
        }
        return current;
    }
}
