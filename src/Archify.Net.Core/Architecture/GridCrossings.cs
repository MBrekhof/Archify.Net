using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture/grid-crossings.mjs at v3.5.0: crossings between the routes of a grid, for the erd and class renderers.
public sealed record GridRoutes(double Length, int Bends, int Crossings, List<(JsonObject Left, JsonObject Right)> Pairs, int MaxBends, double? MaxStretch);

public static class GridCrossings
{
    static double? Row(Box box) => box.Source.Num("row");
    static double? Col(Box box) => box.Source.Num("col");

    // The closer peer takes the port toward its row or column when two peers align; peers that do not align keep the
    // primary order.
    public static Func<JsonObject, string, string, double?> DepthOrderedPorts(JsMap<string, Box> boxes)
    {
        JsMap<double, double> Ranks(Func<Box, double> axis)
        {
            var unique = new JsSet<double>();
            foreach (var box in boxes.Values) unique.Add(axis(box));
            var coordinates = unique.ToList();
            Js.Sort(coordinates, (a, b) => a - b);
            var ranks = new JsMap<double, double>();
            for (var rank = 0; rank < coordinates.Count; rank++) ranks.Set(coordinates[rank], rank);
            return ranks;
        }
        var cx = Ranks(box => box.Cx);
        var cy = Ranks(box => box.Cy);
        return (relationship, endpoint, side) =>
        {
            var box = boxes.Get(relationship.Str(endpoint == "source" ? "from" : "to")!)!;
            var peer = boxes.Get(relationship.Str(endpoint == "source" ? "to" : "from")!)!;
            var horizontal = side is "left" or "right";
            Func<Box, double> along = horizontal ? b => b.Cy : b => b.Cx;
            Func<Box, double> depth = horizontal ? b => b.Cx : b => b.Cy;
            var (alongRanks, depthRanks) = horizontal ? (cy, cx) : (cx, cy);
            var position = alongRanks.Get(along(peer));
            var separation = Math.Abs(depthRanks.Get(depth(peer)) - depthRanks.Get(depth(box)));
            var delta = along(peer) - along(box);
            return position * (2 * boxes.Count) - (delta > 0 ? 1 : delta < 0 ? -1 : delta) * separation;
        };
    }

    public static GridRoutes? InspectGridRoutes(Func<JsonObject, List<Pt>> pointsFor, IReadOnlyList<JsonObject> relationships)
    {
        var paths = new List<(JsonObject Relation, List<Pt> Points, CrossingPath Ink)>();
        var pairs = new List<(JsonObject, JsonObject)>();
        double length = 0;
        int bends = 0, crossings = 0;
        foreach (var relation in relationships)
        {
            var points = pointsFor(relation);
            if (points.Count < 2) return null;
            length += RoutingGeometry.RouteLength(points);
            bends += points.Count - 2;
            var ink = RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(points, 8));
            foreach (var other in paths)
            {
                var count = RouteCrossings.VisibleCrossings(ink, other.Ink).Count;
                crossings += count;
                if (count > 0 && !RoutingGeometry.RelationshipsShareEndpoint(relation, other.Relation)) pairs.Add((relation, other.Relation));
            }
            paths.Add((relation, points, ink));
        }
        var budget = Geometry.RouteBudgetMetrics(paths.Select(path => new RoutedRelation(path.Points, path.Relation)));
        return new(length, bends, crossings, pairs, budget.MaxBends, budget.MaxStretch);
    }

    // Several branches on the same side of a hub may all cross a second trunk. Moving any one of them leaves the others
    // in its way.
    static IEnumerable<JsMap<JsonObject, Sides>> SharedDetours(List<(JsonObject Left, JsonObject Right)> pairs, JsMap<string, Box> boxes,
        Func<JsonObject, bool> canMove)
    {
        foreach (var end in new[] { "from", "to" })
        {
            foreach (var first in new[] { pairs[0].Left, pairs[0].Right })
            {
                var hub = first.Str(end)!;
                // A pair without an edge at the hub is `undefined` in upstream's set, which ends this round.
                if (!pairs.All(pair => pair.Left.Str(end) == hub || pair.Right.Str(end) == hub)) continue;
                var group = new JsSet<JsonObject>();
                foreach (var (left, right) in pairs) group.Add(left.Str(end) == hub ? left : right);
                if (group.Count < 2) continue;
                var edges = group.ToList();
                if (!edges.All(canMove)) continue;
                var peers = edges.Select(edge => boxes.Get(edge.Str(end == "from" ? "to" : "from")!)!).ToList();
                var box = boxes.Get(hub)!;
                string[] sides = peers.All(peer => Col(peer) == Col(box)) ? ["left", "right"]
                    : peers.All(peer => Row(peer) == Row(box)) ? ["top", "bottom"] : [];
                foreach (var side in sides)
                {
                    var ports = new JsMap<JsonObject, Sides>();
                    foreach (var edge in edges) ports.Set(edge, new(side, side));
                    yield return ports;
                }
            }
        }
    }

    // When two links between the same columns run in reverse row order, a one-at-a-time sweep can leave each one blocking
    // the other's exit. Give both a way around the outer column, keeping their endpoints distinct.
    static IEnumerable<JsMap<JsonObject, Sides>> Reservations(List<(JsonObject Left, JsonObject Right)> pairs, JsMap<string, Box> boxes,
        Func<JsonObject, bool> canMove, bool retry)
    {
        static JsMap<JsonObject, Sides> One(JsonObject edge, string fromSide, string toSide)
        {
            var ports = new JsMap<JsonObject, Sides>();
            ports.Set(edge, new(fromSide, toSide));
            return ports;
        }
        if (retry && pairs.Count > 1)
            foreach (var ports in SharedDetours(pairs, boxes, canMove)) yield return ports;
        if (pairs.Count > 4) yield break;
        foreach (var (left, right) in pairs)
        {
            if (!canMove(left) || !canMove(right)) continue;
            var (a, b) = (boxes.Get(left.Str("from")!)!, boxes.Get(left.Str("to")!)!);
            var (c, d) = (boxes.Get(right.Str("from")!)!, boxes.Get(right.Str("to")!)!);
            if (Col(a) != Col(c) || Col(b) != Col(d) || Col(a) == Col(b) || (Row(a) - Row(c)) * (Row(b) - Row(d)) >= 0) continue;
            var toSide = Col(b) < Col(a) ? "left" : "right";
            var fromSide = Row(a) < Row(c) ? "top" : "bottom";
            var ports = One(left, fromSide, toSide);
            ports.Set(right, new(fromSide == "top" ? "bottom" : "top", toSide));
            yield return ports;
        }
        var degree = new JsMap<JsonObject, int>();
        foreach (var (left, right) in pairs)
            foreach (var edge in new[] { left, right })
                if (canMove(edge)) degree.Set(edge, degree.Get(edge) + 1);
        var busiest = degree.Entries.ToList();
        Js.Sort(busiest, (a, b) => b.Value - a.Value);
        foreach (var (edge, _) in busiest)
        {
            var from = boxes.Get(edge.Str("from")!)!;
            var to = boxes.Get(edge.Str("to")!)!;
            string[] sides = Math.Abs(from.Cx - to.Cx) < Math.Abs(from.Cy - to.Cy) ? ["left", "right"] : ["top", "bottom"];
            foreach (var side in sides) yield return One(edge, side, side);
            // With diagonal links, one three-turn path around either corner of the occupied rectangle can free the central
            // gap for the other.
            if (Row(from) != Row(to) && Col(from) != Col(to))
            {
                var startsAbove = from.Cy < to.Cy;
                var startsLeft = from.Cx < to.Cx;
                yield return One(edge, startsAbove ? "top" : "bottom", startsLeft ? "right" : "left");
                yield return One(edge, startsLeft ? "left" : "right", startsAbove ? "bottom" : "top");
            }
        }
    }

    static bool Improves(GridRoutes candidate, GridRoutes best)
    {
        if (candidate.Crossings != best.Crossings) return candidate.Crossings < best.Crossings;
        if (candidate.Bends != best.Bends) return candidate.Bends < best.Bends;
        return candidate.Length < best.Length;
    }

    public static bool CanSearchGrid(int count, int links) => count <= 28 && links <= 36;

    public static bool FreeSides(JsonObject edge) =>
        (!edge["fromSide"].Truthy() || edge.Str("fromSide") == "auto") && (!edge["toSide"].Truthy() || edge.Str("toSide") == "auto");

    public static bool CanReplanGridRoutes(IReadOnlyList<JsonObject> relationships, JsMap<string, Box> boxes) =>
        relationships.Count >= 2 && CanSearchGrid(boxes.Count, relationships.Count)
        && relationships.All(edge => edge.Str("from") != edge.Str("to") && FreeSides(edge)
            && !RoutingGeometry.HasAuthoredRouteGeometry(edge) && !Geometry.HasAuthoredLabelPlacement(edge))
        && boxes.Values.All(box => !box.Source["pos"].Truthy() && Row(box) is { } row && double.IsInteger(row) && Col(box) is { } col && double.IsFinite(col));

    // A different port changes the spread on both faces, glyphs and automatic labels. Retry a small number of complete
    // plans, never splice a path into a previous plan or move a box to fit a route.
    public static TPlan ResolveGridCrossings<TPlan>(TPlan plan, IReadOnlyList<JsonObject> relationships, JsMap<string, Box> boxes,
        Func<TPlan, JsonObject, List<Pt>> pointsFor, Func<JsMap<JsonObject, Sides>, TPlan> replan, Func<TPlan, bool, bool> accepts,
        Func<JsMap<JsonObject, Sides>, TPlan>? retry = null, Func<JsonObject, bool>? canMove = null) where TPlan : class
    {
        if (!CanReplanGridRoutes(relationships, boxes)) return plan;
        GridRoutes? Inspect(TPlan candidate) => InspectGridRoutes(edge => pointsFor(candidate, edge), relationships);
        if (Inspect(plan) is not { Pairs.Count: > 0 } before) return plan;
        // Allow the cost of going around a single box even on a two-link grid.
        var corner = Js.MaxOf(before.Pairs.SelectMany(pair => new[] { pair.Left, pair.Right })
            .SelectMany(edge => new[] { boxes.Get(edge.Str("from")!)!, boxes.Get(edge.Str("to")!)! }).Select(box => box.Width + box.Height));
        TPlan Search(Func<JsMap<JsonObject, Sides>, TPlan> build, bool secondPass)
        {
            var (best, chosen, attempts) = (before, plan, 0);
            foreach (var ports in Reservations(before.Pairs, boxes, canMove ?? (_ => true), secondPass))
            {
                if (++attempts > 8) break;
                var candidate = build(ports);
                // `null > x` compares as 0, and so does a null inside Math.max.
                if (Inspect(candidate) is not { Pairs.Count: 0 } after || after.Crossings >= before.Crossings
                    || after.Bends > before.Bends + 2 || after.Length > before.Length * 1.2 + corner
                    || after.MaxBends > Math.Max(4, before.MaxBends) || (after.MaxStretch ?? 0) > Math.Max(1.6, before.MaxStretch ?? 0)
                    || !Improves(after, best) || !accepts(candidate, secondPass)) continue;
                chosen = candidate;
                best = after;
                if (after.Crossings == 0 && after.Bends <= before.Bends) break;
            }
            return chosen;
        }
        var selected = Search(replan, false);
        return retry is not null && selected == plan ? Search(retry, true) : selected;
    }
}
