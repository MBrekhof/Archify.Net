using System.Text.Json.Nodes;

namespace Archify.Net;

// crossed-leaf-placement.mjs at v3.3.5: the compiler's placement trials before the automatic search (placeCrossedLeaf,
// placeCrossedSinks, facingFramePlacements). `frames` are the routing frames; their wraps and pad come from the measured
// boundaries they were made from.
static class CrossedLeafPlacement
{
    const double cardGap = 24;
    const double boundsTolerancePx = 0.0001;
    const double routeLengthTolerancePx = 0.0001;
    const double stretchRatioTolerance = 0.0001;

    static double RouteLength(IReadOnlyList<Pt> points)
    {
        double total = 0;
        for (var index = 1; index < points.Count; index++)
            total = total + Math.Abs(points[index].X - points[index - 1].X) + Math.Abs(points[index].Y - points[index - 1].Y);
        return total;
    }

    static bool Inside(Box box, double left, double top, double right, double bottom) =>
        box.X >= left - boundsTolerancePx && box.Y >= top - boundsTolerancePx
        && box.X + box.Width <= right + boundsTolerancePx && box.Y + box.Height <= bottom + boundsTolerancePx;

    static bool InsideMembers(Box box, IReadOnlyList<Box> members) =>
        members.Count > 0 && Inside(box,
            Js.MinOf(members.Select(member => member.X)),
            Js.MinOf(members.Select(member => member.Y)),
            Js.MaxOf(members.Select(member => member.X + member.Width)),
            Js.MaxOf(members.Select(member => member.Y + member.Height)));

    static bool CanRearrange(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections, bool allowSides = false) =>
        !(components.Count > 24 || connections.Count > 36
            || components.Values.Any(box => box.Source["pos"].Truthy())
            || connections.Any(conn => conn.Str("from") is not { } from || !components.Has(from)
                || conn.Str("to") is not { } to || !components.Has(to)
                || conn["via"].Truthy() || (conn["route"].Truthy() && conn.Str("route") != "auto")
                || (!allowSides && new[] { "fromSide", "toSide" }.Any(key => conn[key].Truthy() && conn.Str(key) != "auto"))
                || new[] { "channelX", "channelY", "labelAt", "labelDx", "labelDy", "labelSegment" }.Any(conn.ContainsKey)));

    static double[] ContentBounds(JsMap<string, Box> components, IReadOnlyList<ArchBoundary> frames, JsMap<JsonObject, List<Pt>> paths)
    {
        var scenePoints = paths.Values.SelectMany(points => points).ToList();
        foreach (var box in components.Values.Select(box => (Rect)box).Concat(frames.Select(frame => (Rect)frame)))
            scenePoints.Add(new(box.X + box.Width, box.Y + box.Height));
        return [Js.MaxOf(scenePoints.Select(point => point.X)), Js.MaxOf(scenePoints.Select(point => point.Y))];
    }

    static double StretchDebt(List<Pt> points) => Geometry.RouteBudgetMetrics([new RoutedRelation(points)]).RoutesOverSuggestedStretch;

    // A straight branch to a terminal card can cut across a through route.
    // Try moving the terminal beside its owner, inside the existing frames.
    public static (Box Box, Router Router)? PlaceCrossedLeaf(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, Router baseline, Func<JsMap<string, Box>, Router?> makeRouter)
    {
        if (frames.Count == 0 || !CanRearrange(components, connections)) return null;
        var crossings = baseline.CrossingPairs();
        if (crossings.Count != 1) return null;
        var paths = new JsMap<JsonObject, List<Pt>>();
        foreach (var conn in connections) paths.Set(conn, baseline.PathFor(conn).Points);
        var bounds = ContentBounds(components, frames, paths);

        var pair = new[] { crossings[0].Conn, crossings[0].Other };
        foreach (var branch in pair)
        {
            var branchPoints = paths.Get(branch)!;
            if (branchPoints.Count != 2) continue;
            var through = pair.First(conn => !ReferenceEquals(conn, branch));
            if (paths.Get(through)!.Count <= 4) continue;
            var owner = components.Get(branch.Str("from")!)!;
            var leaf = components.Get(branch.Str("to")!)!;
            if (connections.Any(conn => !ReferenceEquals(conn, branch) && (conn.Str("from") == leaf.Id || conn.Str("to") == leaf.Id))) continue;
            var memberFrames = frames.Where(frame => frame.Wraps.Contains(leaf.Id)).ToList();
            if (!memberFrames.Any(frame => frame.Wraps.Contains(owner.Id))) continue;
            var siblings = memberFrames.Select(frame => frame.Wraps.Where(id => id != leaf.Id)
                .Select(id => components.Get(id)).OfType<Box>().ToList()).ToList();
            // The other members must already define every frame edge. Both the
            // original and proposed card can then use the same measured frames.
            if (!siblings.All(members => InsideMembers(leaf, members))) continue;

            var horizontal = branchPoints[0].Y == branchPoints[1].Y;
            var along = horizontal ? 0 : 1;
            var across = 1 - along;
            var proposed = PlacementCandidates.Pos(leaf, along) > PlacementCandidates.Pos(owner, along)
                ? PlacementCandidates.Pos(owner, along) + PlacementCandidates.Size(owner, along) + cardGap
                : PlacementCandidates.Pos(owner, along) - PlacementCandidates.Size(leaf, along) - cardGap;
            foreach (var offset in new[]
            {
                PlacementCandidates.Pos(owner, across) + PlacementCandidates.Size(owner, across) + cardGap,
                PlacementCandidates.Pos(owner, across) - PlacementCandidates.Size(leaf, across) - cardGap,
            })
            {
                var box = along == 0 ? PlacementCandidates.Move(leaf, proposed, offset) : PlacementCandidates.Move(leaf, offset, proposed);
                if (!siblings.All(members => InsideMembers(box, members))
                    || frames.Any(frame => !memberFrames.Contains(frame) && Geometry.RectsOverlap(box, frame, cardGap))
                    || components.Values.Any(other => !ReferenceEquals(other, leaf) && Geometry.RectsOverlap(box, other, cardGap))) continue;
                // Leave established corridors open. The branch itself moves with the
                // card; the through route is rerouted only to clear the former crossing.
                if (paths.Entries.Any(entry => !ReferenceEquals(entry.Key, branch) && !ReferenceEquals(entry.Key, through)
                    && Enumerable.Range(1, Math.Max(0, entry.Value.Count - 1)).Any(index =>
                        Geometry.SegmentIntersectsRect(new Segment(entry.Value[index - 1], entry.Value[index]), box, 8)))) continue;
                var moved = components.With(leaf.Id, box);
                var router = makeRouter(moved);
                if (router is null) return null;
                if (router.CrossingPairs().Count > 0) continue;
                if (!connections.All(conn =>
                {
                    var previous = paths.Get(conn)!;
                    var next = router.PathFor(conn).Points;
                    return next.Count <= Math.Max(previous.Count, 4)
                        && RouteLength(next) <= RouteLength(previous) + routeLengthTolerancePx && StretchDebt(next) <= StretchDebt(previous);
                }) || !router.PlanIsClear(bounds)) continue;
                return (box, router);
            }
        }
        return null;
    }

    // Two terminal neighbours on the same rank can be in the wrong order for
    // their incoming branches. Exchange equal slots, then replan the routes.
    public static (List<Box> Boxes, Router Router)? PlaceCrossedSinks(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, Router baseline, Func<JsMap<string, Box>, Router?> makeRouter,
        Func<JsMap<string, Box>, Func<JsonObject, RoutedPath?>, Func<JsonObject, RoutedPath?>, bool> keepsLabels)
    {
        if (frames.Count > 0 || !CanRearrange(components, connections)) return null;
        var crossings = baseline.CrossingPairs();
        if (crossings.Count != 1) return null;
        var (left, right) = crossings[0];
        if (left.Str("to") == right.Str("to")
            || connections.Any(conn => conn.Str("from") == left.Str("to") || conn.Str("from") == right.Str("to"))) return null;
        var first = components.Get(left.Str("to")!)!;
        var second = components.Get(right.Str("to")!)!;
        if (first.Width != second.Width || first.Height != second.Height
            || (first.X != second.X && first.Y != second.Y)) return null;

        static Box At(Box box, Box slot) => PlacementCandidates.At(box, slot.X, slot.Y, slot.Cx, slot.Cy);
        var boxes = new List<Box> { At(first, second), At(second, first) };
        var moved = components.Clone();
        foreach (var box in boxes) moved.Set(box.Id, box);
        var router = makeRouter(moved);
        if (router is null) return null;
        if (router.CrossingPairs().Count > 0) return null;
        var before = new JsMap<JsonObject, List<Pt>>();
        foreach (var conn in connections) before.Set(conn, baseline.PathFor(conn).Points);
        var after = new JsMap<JsonObject, List<Pt>>();
        foreach (var conn in connections) after.Set(conn, router.PathFor(conn).Points);
        static RouteBudget Metrics(JsMap<JsonObject, List<Pt>> paths) =>
            Geometry.RouteBudgetMetrics(paths.Values.Select(points => new RoutedRelation(points)));
        var old = Metrics(before);
        var next = Metrics(after);
        if ((next.MaxStretch ?? 0) > (old.MaxStretch ?? 0) + stretchRatioTolerance
            || next.RoutesOverSuggestedBends > old.RoutesOverSuggestedBends
            || next.RoutesOverSuggestedStretch > old.RoutesOverSuggestedStretch
            || !router.PlanIsClear(ContentBounds(components, frames, before))
            || !keepsLabels(moved, baseline.PathFor, router.PathFor)) return null;
        return (boxes, router);
    }

    // Two components with opposing authored sides usually face each other.
    // If several links at the same frame interface agree on that order, try
    // putting the whole upper frame above the lower one in existing canvas space.
    public static List<JsMap<string, Box>> FacingFramePlacements(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, double right)
    {
        if (frames.Count != 2 || frames.Any(frame => frame.Wraps.Any(id => !components.Has(id)))
            || !CanRearrange(components, connections, true)) return [];
        var sorted = frames.ToList();
        Js.Sort(sorted, (a, b) => b.Y - a.Y);
        var (upper, lower) = (sorted[0], sorted[1]);
        if (lower.Y + lower.Height > upper.Y || upper.Wraps.Any(id => lower.Wraps.Contains(id))) return [];
        var matched = new List<double>();
        var interfaceMembers = new JsSet<string>();
        static bool Wraps(ArchBoundary frame, string? id) => id is not null && frame.Wraps.Contains(id);
        foreach (var conn in connections)
        {
            if (conn.Str("fromSide") is not ("top" or "bottom") || conn.Str("toSide") is not ("top" or "bottom")
                || conn.Str("fromSide") == conn.Str("toSide")) continue;
            var (top, bottom) = conn.Str("fromSide") == "bottom" ? (conn.Str("from"), conn.Str("to")) : (conn.Str("to"), conn.Str("from"));
            if (Wraps(lower, top) && Wraps(upper, bottom)) return [];
            if (Wraps(upper, top) && Wraps(lower, bottom))
            {
                matched.Add(components.Get(bottom!)!.Cx - components.Get(top!)!.Cx);
                interfaceMembers.Add(bottom!);
            }
        }
        if (matched.Count < 2) return [];
        var left = Math.Min(Js.MinOf(frames.Select(frame => frame.X)), Js.MinOf(components.Values.Select(box => box.X)));
        var y = lower.Y - upper.Height - 16;
        double shift = 0;
        foreach (var dx in matched) shift += dx;
        var x = Math.Min(right - upper.Width, upper.X + shift / matched.Count);
        if (x < left || y < 16) return [];
        var nextFrame = new Rect(x, y, upper.Width, upper.Height);
        var moved = components.Clone();
        static Box Translate(Box box, double dx, double dy) => PlacementCandidates.At(box, box.X + dx, box.Y + dy, box.Cx + dx, box.Cy + dy);
        foreach (var id in upper.Wraps) moved.Set(id, Translate(components.Get(id)!, x - upper.X, y - upper.Y));

        // A single unattached entry can take the open leading side of the frame
        // on its original row. Keep all other ranks in their existing positions.
        var outsiders = components.Values.Where(box => !upper.Wraps.Contains(box.Id) && !lower.Wraps.Contains(box.Id)).ToList();
        var blocked = outsiders.Where(box => Geometry.RectsOverlap(box, nextFrame, cardGap)).ToList();
        if (blocked.Count > 1) return [];
        foreach (var entry in blocked)
        {
            var links = connections.Where(conn => conn.Str("from") == entry.Id || conn.Str("to") == entry.Id).ToList();
            if (links.Count != 1 || links[0].Str("from") != entry.Id || !Wraps(lower, links[0].Str("to"))
                || left + entry.Width + cardGap > x) return [];
            var replacement = Translate(entry, left - entry.X, 0);
            if (moved.Values.Any(other => other.Id != entry.Id && Geometry.RectsOverlap(other, replacement, cardGap))
                || Geometry.RectsOverlap(replacement, lower, cardGap)) return [];
            moved.Set(entry.Id, replacement);
        }
        var candidates = new List<JsMap<string, Box>> { moved };
        // A single interface card on the edge of the row can also leave room
        // for a label and the return elbow entering its original side.
        if (interfaceMembers.Count == 1)
        {
            var id = interfaceMembers.First();
            var box = moved.Get(id)!;
            var peers = lower.Wraps.Where(member => member != id).Select(member => moved.Get(member)!).ToList();
            var direction = peers.All(peer => peer.X + peer.Width <= box.X) ? 1
                : peers.All(peer => peer.X >= box.X + box.Width) ? -1 : 0;
            var roomy = Translate(box, direction * (2 * cardGap + 8), 0);
            var pad = lower.Source["pad"] is { } authoredPad ? authoredPad.D() : 30;
            if (direction != 0 && roomy.X - pad >= left
                && roomy.X + roomy.Width + pad <= right
                && moved.Values.All(other => other.Id == id || !Geometry.RectsOverlap(other, roomy, cardGap)))
                candidates.Add(moved.With(id, roomy));
        }
        return candidates;
    }
}
