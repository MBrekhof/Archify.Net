using System.Text.Json.Nodes;

namespace Archify.Net;

// The frame channel of a deployment diagram: frame-lane-placement.mjs frameChannelPlacement and improvesOutlineRuns, with
// the compiler's compileFrameChannel and frameChannelCandidates, at v3.5.0.
public sealed partial class ArchitectureCompiler
{
    // `{ boxes, path, labelBoxes, route, shift, frame }`.
    sealed record FrameChannel(JsMap<string, Box> Boxes, JsMap<JsonObject, List<Pt>> Path, JsMap<JsonObject, LabelRect> LabelBoxes,
        SceneRoute Route, double Shift, ArchBoundary Frame);

    // The proposals the accepted drawing went through, on top of its own.
    int inheritedPlacementCandidates;

    static bool Shares(ArchBoundary a, ArchBoundary b) => a.Wraps.Any(b.Wraps.Contains);

    // Widen a band separating two groups without rearranging either side.
    static FrameChannel? FrameChannelPlacement(ArchScene scene, List<RouteOutlineRun> runs)
    {
        const double outlineGap = RoutingGeometry.OUTLINE_RUN_GAP;
        var (boxes, boundaries, routes) = (scene.Boxes, scene.Titles.Boundaries, scene.Routes);
        (double Low, double High, double Shift, double Center, SceneRoute Route, int Segment, ArchBoundary Frame, HashSet<string> Members,
            JsMap<JsonObject, List<Pt>> Path)? best = null;
        foreach (var run in runs)
        {
            var (route, segmentIndex, side) = (run.Route, run.SegmentIndex, run.Outline.Border.Side);
            if (run.Outline.Frame is not { } frame || side is not ("bottom" or "top")) continue;
            var (points, from, to) = (route.Points, route.Relation.Str("from")!, route.Relation.Str("to")!);
            var (start, end) = (points[segmentIndex], points[segmentIndex + 1]);
            if (segmentIndex == 0 || segmentIndex >= points.Count - 2 || start.Y != end.Y
                || points[segmentIndex - 1].X != start.X || points[segmentIndex + 2].X != end.X) continue;
            foreach (var other in boundaries)
            {
                if (other == frame || Shares(frame, other)) continue;
                var (upper, lower) = side == "bottom" ? (frame, other) : (other, frame);
                var (low, high) = (upper.Y + upper.Height, lower.Y);
                if (low >= start.Y || high <= start.Y) continue;
                if (!(upper.Wraps.Contains(from) || upper.Wraps.Contains(to)) || !(lower.Wraps.Contains(from) || lower.Wraps.Contains(to))) continue;
                var overlap = Math.Min(Math.Min(Math.Max(start.X, end.X), upper.X + upper.Width), lower.X + lower.Width)
                    - Math.Max(Math.Max(Math.Min(start.X, end.X), upper.X), lower.X);
                if (overlap <= RoutingGeometry.OUTLINE_RUN_LENGTH) continue;
                // A whole pixel beyond both limits leaves room for SVG coordinate rounding.
                var shift = Math.Max(0, Math.Ceiling(2 * (outlineGap + 1) - (high - low)));
                if (shift > outlineGap || (best is { } lead && shift >= Math.Abs(lead.Shift))) continue;
                var channel = new Rect(Math.Min(start.X, end.X), low, Math.Abs(end.X - start.X), high - low);
                // A card outside the route's horizontal corridor cannot occupy this
                // channel. Frame conflicts after the move still reject a real overlap.
                if (shift != 0 && boxes.Values.Any(box => Geometry.RectsOverlap(box, channel))) continue;
                var members = lower.Wraps.ToHashSet();
                var center = (low + high + shift) / 2;
                if (center == start.Y || Math.Abs(center - start.Y) > outlineGap) continue;
                var (before, after) = (points[segmentIndex - 1].Y, points[segmentIndex + 2].Y);
                if (Math.Min(before, after) > low || Math.Max(before, after) < high) continue;
                var path = new JsMap<JsonObject, List<Pt>>();
                foreach (var line in routes)
                {
                    if (ShiftedLine(line, members, shift, high, line == route ? segmentIndex : -1, center) is not { } next) break;
                    path.Set(line.Relation, next);
                }
                if (path.Count != routes.Count) continue;
                best = (low, high, shift, center, route, segmentIndex, lower, members, path);
            }
        }
        if (best is not { } chosen) return null;
        var (channelStart, channelEnd) = (chosen.Route.Points[chosen.Segment], chosen.Route.Points[chosen.Segment + 1]);
        var moved = new JsMap<string, Box>();
        foreach (var (id, box) in boxes.Entries)
            moved.Set(id, chosen.Shift != 0 && chosen.Members.Contains(id) ? PlacementCandidates.Move(box, box.X, box.Y + chosen.Shift) : box);
        var labelBoxes = new JsMap<JsonObject, LabelRect>();
        foreach (var label in scene.Labels)
        {
            var rect = label.Clone();
            var y = rect.Y + rect.Height / 2;
            var onChannel = rect.Relation == chosen.Route.Relation && Math.Abs(y - channelStart.Y) <= rect.Height / 2 + outlineGap
                && (rect.Lx - channelStart.X) * (rect.Lx - channelEnd.X) < 0;
            var fraction = Math.Min(1, Math.Max(0, (y - chosen.Low) / (chosen.High - chosen.Low)));
            var dy = onChannel ? chosen.Center - channelStart.Y : Attached(rect.Relation, chosen.Members) ? chosen.Shift * fraction : 0;
            rect.Y += dy;
            rect.Ly += dy;
            labelBoxes.Set(rect.Relation, rect);
        }
        return new(moved, chosen.Path, labelBoxes, chosen.Route, chosen.Shift, chosen.Frame);
    }

    static bool Attached(JsonObject relation, HashSet<string> members) => members.Contains(relation.Str("from")!) || members.Contains(relation.Str("to")!);

    // One route with the lower frame moved by `shift` and segment `target` on the centre of the channel; null when a leg flips.
    static List<Pt>? ShiftedLine(SceneRoute line, HashSet<string> members, double shift, double high, int target, double center)
    {
        var points = line.Points;
        var next = new List<Pt>();
        for (var start = 0; start < points.Count;)
        {
            var y = points[start].Y;
            var end = start;
            while (end + 1 < points.Count && points[end + 1].Y == y) end++;
            var (source, destination) = (start == 0, end == points.Count - 1);
            var (movesFrom, movesTo) = (members.Contains(line.Relation.Str("from")!), members.Contains(line.Relation.Str("to")!));
            var moves = source ? movesFrom : destination ? movesTo : (movesFrom && movesTo) || (Attached(line.Relation, members) && y >= high);
            if (shift != 0 && source && destination && movesFrom != movesTo) return null;
            var nextY = target >= 0 && (start == target || start == target + 1) ? center : y + (moves ? shift : 0);
            if (start > 0 && Math.Sign(nextY - next[^1].Y) != Math.Sign(y - points[start - 1].Y)) return null;
            for (; start <= end; start++) next.Add(new(points[start].X, nextY));
        }
        return next;
    }

    static bool ImprovesOutlineRuns(List<RouteOutlineRun> previous, ArchScene next, SceneRoute target)
    {
        static (int, int, string, string?, int?) Key(RouteOutlineRun run) =>
            (run.Route.RelationIndex, run.SegmentIndex, run.Outline.Border.Side, run.Outline.Card?.Id, run.Outline.Frame?.AuthoredIndex);
        var remaining = new Dictionary<(int, int, string, string?, int?), RouteOutlineRun>();   // lookup only
        foreach (var run in previous) remaining[Key(run)] = run;
        foreach (var run in ArchitectureOutlineRuns(next, RoundedRoutePaths(next.Routes)))
        {
            if (!remaining.Remove(Key(run), out var before) || run.DistancePx + Geometry.NumericClearancePx < before.DistancePx
                || run.OverlapLengthPx > before.OverlapLengthPx + Geometry.NumericClearancePx) return false;
        }
        return remaining.Values.Any(run => run.Route == target);
    }

    static bool AddsFrameCrossings(ArchScene before, ArchScene after, JsMap<int, CrossingPath> beforePaths, JsMap<int, CrossingPath> afterPaths)
    {
        static double Radius(ArchBoundary frame) => frame.Kind == "security-group" ? 8 : 12;
        return after.Titles.Boundaries.Any(frame =>
        {
            var previous = before.Titles.Boundaries.Find(other => other.AuthoredIndex == frame.AuthoredIndex);
            return after.Routes.Any(route => RouteCrossings.CountRoundedRectCrossings(afterPaths.Get(route.RelationIndex)!, frame, Radius(frame)) is > 0 and var hits
                && (previous is null || hits > RouteCrossings.CountRoundedRectCrossings(beforePaths.Get(route.RelationIndex)!, previous, Radius(previous))));
        });
    }

    // frameChannelCandidates: at most one proposal.
    internal ArchitectureCompiler? FrameChannelCandidate()
    {
        // Trunks share route geometry across relationships.
        if (hasTrunks) return null;
        var runs = ArchitectureOutlineRuns(composition, RoundedRoutePaths(composition.Routes)).ToList();
        return runs.Count > 0 && FrameChannelPlacement(composition, runs) is { } proposal ? CompileFrameChannel(proposal, runs) : null;
    }

    ArchitectureCompiler? CompileFrameChannel(FrameChannel proposal, List<RouteOutlineRun> runs)
    {
        var (boxes, path, moved, route, shift, movedFrame) = proposal;
        if (FrameConflicts(boxes, BoundsFor(boxes))) return null;
        var paths = new JsMap<JsonObject, RoutedPath>();
        foreach (var (relation, points) in path.Entries)
            paths.Set(relation, new(ConnectorStyle.ConnectorPath(points), points, LabelBox: moved.Get(relation)));
        var source = new RouteSource(relation => paths.Get(relation)!, Routes.ConnectionEndpointSide);
        var next = new ArchitectureCompiler(ctx, discoverFixes: false, new() { Prepared = new(boxes, source, composition.ChannelFont) });
        var after = next.composition;
        var (beforePaths, afterPaths) = (RoundedRoutePaths(composition.Routes), RoundedRoutePaths(after.Routes));
        var afterLabels = new JsMap<JsonObject, LabelRect>();
        foreach (var label in after.Labels) afterLabels.Set(label.Relation, label);
        static bool Unchanged(double a, double b) => Math.Abs(a - b) <= Geometry.NumericClearancePx;
        var beforeFrames = composition.Titles.Boundaries;
        var framesMatch = after.Titles.Boundaries.Count == beforeFrames.Count && after.Titles.Boundaries.All(frame =>
        {
            if (beforeFrames.Find(other => other.AuthoredIndex == frame.AuthoredIndex) is not { } before
                || !Unchanged(frame.X, before.X) || !Unchanged(frame.Width, before.Width)) return false;
            if (before.Wraps.All(movedFrame.Wraps.Contains)) return Unchanged(frame.Y, before.Y + shift) && Unchanged(frame.Height, before.Height);
            // A parent frame may extend to keep its translated child inside.
            return Unchanged(frame.Y, before.Y) && (Unchanged(frame.Height, before.Height)
                || (shift > 0 && movedFrame.Wraps.All(before.Wraps.Contains)
                    && frame.Height > before.Height && frame.Height <= before.Height + shift + Geometry.NumericClearancePx));
        });
        JsMap<string, double> Problems(ArchScene scene) => DrawnLabelProblems(scene, allowOwnShaftMask: true, checkDrawnOwnership: true, checkTitleStrokes: true);
        static double Distance(JsMap<int, CrossingPath> lines, LabelRect label) => RouteCrossings.DrawnPathRectClearance(lines.Get(label.RelationIndex!.Value)!, label);
        if (!framesMatch || after.Routes.Count != composition.Routes.Count || afterLabels.Count != composition.Labels.Count
            || after.ViewBox[0] != composition.ViewBox[0] || after.ViewBox[1] > composition.ViewBox[1] + Math.Max(0, shift)
            || FrameConflicts(after.Boxes, after.Titles.Boundaries)
            || !ImprovesOutlineRuns(runs, after, route)
            || AddsCrossings(PlacementCandidates.MeasuredCrossingPairs(composition.Routes, countAll: true), PlacementCandidates.MeasuredCrossingPairs(after.Routes, countAll: true))
            || AddsFrameCrossings(composition, after, beforePaths, afterPaths)
            || composition.Labels.Any(label => afterLabels.Get(label.Relation) is not { } placed
                || Distance(afterPaths, placed) > Distance(beforePaths, label) + Geometry.NumericClearancePx)
            || !PreservesLabels(Problems(composition), Problems(after))
            || !ValidatesCandidateScene(after, source)) return null;
        next.inheritedPlacementCandidates = CountRoutedPlacementCandidates();
        return next;
    }
}
