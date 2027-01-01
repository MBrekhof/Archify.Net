using System.Text.Json.Nodes;

namespace Archify.Net;

// `[relation, other]`, or with `countAll` `[relation, other, count]` (measuredCrossingPairs). A missing count reads as 1.
public sealed record CrossingPair(JsonObject Relation, JsonObject Other, int? Count = null);
// routeSpanMeasures: per route `{ length, bends, centerRatio }` (centerRatio null when the centers coincide), their total
// length and the longest route over the canvas diagonal.
public sealed record RouteSpan(double Length, int Bends, double? CenterRatio);
public sealed record SpanMeasures(List<RouteSpan> Spans, double Length, double Longest);
// compositionImbalance: `{ leadingVoid, sunkenRoots, score }`.
public sealed record Imbalance(double LeadingVoid, int SunkenRoots, double Score);
// measureCandidateScene: `{ crossings, budget, spans, bends, avoidable, area, imbalance }` (bends and avoidable are
// junctionBends').
public sealed record SceneMeasures(List<CrossingPair> Crossings, RouteBudget Budget, SpanMeasures Spans, int Bends, int Avoidable,
    double Area, Imbalance Imbalance);
// directedColumns (automatic-placement.mjs:47-78): `{ columns, links, sharedSinks }`, a shared sink `{ id, parents }`.
public sealed record DirectedColumnGroup(List<List<string>> Columns, List<JsonObject> Links, List<SharedSink> SharedSinks);
public sealed record SharedSink(string Id, JsSet<string> Parents);

// architecture-composition.mjs at v3.3.5: the measures the automatic placement passes compare (spacingDebt ..
// betterScore, pinnedLabelsPreserved) and createArchitectureComposition's drawnLabelProblems.
public sealed partial class ArchitectureCompiler
{
    sealed record PortPeer(double Value, double Stub, bool Arrival, JsonObject Relation);

    static string PairKey(JsonObject relation, string first, string second) =>
        Js.Stringify(new JsonArray(relation[first]?.DeepClone(), relation[second]?.DeepClone()));

    static (double PortDebt, double BorderDebt) SpacingDebt(ArchScene scene)
    {
        var ports = new JsMap<string, List<PortPeer>>();
        var directed = new JsMap<string, List<List<Pt>>>();
        var borders = ForRouting(scene.Titles.Boundaries).SelectMany(frame => Geometry.FrameBorderSegments(frame)).ToList();
        double portDebt = 0;
        double borderDebt = 0;
        foreach (var route in scene.Routes)
        {
            var (relation, points) = (route.Relation, route.Points);
            borderDebt += RoutingGeometry.ParallelFrameRunLength(points, borders);
            if (relation.Str("from") != relation.Str("to"))
            {
                var key = PairKey(relation, "from", "to");
                foreach (var other in directed.Get(PairKey(relation, "to", "from")) ?? [])
                    foreach (var lane in RoutingGeometry.CloseReciprocalLanes(points, other))
                        portDebt += RoutingGeometry.READABLE_PORT_GAP - Math.Abs(lane.Separation);
                if (!directed.Has(key)) directed.Set(key, []);
                directed.Get(key)!.Add(points);
            }
            foreach (var (id, tip, adjacent, arrival) in new[]
            {
                (relation.Str("from"), points[0], points[1], false), (relation.Str("to"), points[^1], points[^2], true),
            })
            {
                var box = scene.Boxes.Get(id ?? "undefined")!;
                var axis = tip.X == adjacent.X ? 0 : 1;
                var face = $"{id}/{axis}/{(RoutingGeometry.Coord(tip, 1 - axis) < (axis != 0 ? box.Cx : box.Cy) ? "true" : "false")}";
                var peers = ports.Get(face) ?? [];
                var stub = Math.Abs(RoutingGeometry.Coord(tip, 1 - axis) - RoutingGeometry.Coord(adjacent, 1 - axis));
                foreach (var peer in peers)
                {
                    var reciprocal = peer.Relation.Str("from") == relation.Str("to") && peer.Relation.Str("to") == relation.Str("from");
                    var longDepartures = !arrival && !peer.Arrival && Math.Min(stub, peer.Stub) >= RoutingGeometry.MIN_PARALLEL_DEPARTURE;
                    if ((arrival && peer.Arrival) || reciprocal || longDepartures)
                        portDebt += Math.Max(0, RoutingGeometry.READABLE_PORT_GAP - Math.Abs(RoutingGeometry.Coord(tip, axis) - peer.Value));
                }
                peers.Add(new(RoutingGeometry.Coord(tip, axis), stub, arrival, relation));
                ports.Set(face, peers);
            }
        }
        return (portDebt, borderDebt);
    }

    static (double Length, double Debt, double Border) CorridorMeasures(ArchScene scene)
    {
        var borders = ForRouting(scene.Titles.Boundaries).SelectMany(frame => Geometry.FrameBorderSegments(frame)).ToList();
        var (length, debt) = RoutingGeometry.ParallelRunMeasures(scene.Routes.Select(route => (route.Relation, (IReadOnlyList<Pt>)route.Points)).ToList());
        double border = 0;
        foreach (var route in scene.Routes) border += RoutingGeometry.ParallelFrameRunLength(route.Points, borders, RoutingGeometry.READABLE_FRAME_GAP);
        return (length, debt, border);
    }

    static (double X, double Y) PlacementOrigin(JsMap<string, Box> boxes, IEnumerable<Rect>? boundaries = null)
    {
        var x = double.PositiveInfinity;
        var y = double.PositiveInfinity;
        foreach (var rects in new[] { boxes.Values.Select(box => (Rect)box), boundaries ?? [] })
        {
            foreach (var rect in rects)
            {
                x = Math.Min(x, rect.X);
                y = Math.Min(y, rect.Y);
            }
        }
        return (x, y);
    }

    // `refitBoxesToMargin(boxes, boundaries, { margin = [40, 40], axes = [0, 1], minimumShift = -Infinity, maximumShift = Infinity })`.
    internal static JsMap<string, Box> RefitBoxesToMargin(JsMap<string, Box> boxes, IEnumerable<Rect> boundaries, (double X, double Y)? margin = null,
        int[]? axes = null, double minimumShift = double.NegativeInfinity, double maximumShift = double.PositiveInfinity)
    {
        var (marginX, marginY) = margin ?? (Layout.Margin, Layout.Margin);
        axes ??= [0, 1];
        var (originX, originY) = PlacementOrigin(boxes, boundaries);
        double Shift(double start, double offset, int axis)
        {
            var shift = start - offset;
            return axes.Contains(axis) && shift >= minimumShift && shift <= maximumShift ? shift : 0;
        }
        var dx = Shift(originX, marginX, 0);
        var dy = Shift(originY, marginY, 1);
        if (!Truthy(dx) && !Truthy(dy)) return boxes;
        var moved = new JsMap<string, Box>();
        foreach (var (id, box) in boxes.Entries) moved.Set(id, PlacementCandidates.At(box, box.X - dx, box.Y - dy, box.Cx - dx, box.Cy - dy));
        return moved;
        static bool Truthy(double value) => value != 0 && !double.IsNaN(value);
    }

    static RouteBudget SceneBudget(IEnumerable<SceneRoute> routes) =>
        Geometry.RouteBudgetMetrics(routes.Select(route => new RoutedRelation(route.Points, route.Relation, route.RelationIndex)));

    static SceneMeasures MeasureCandidateScene(ArchScene scene, List<CrossingPair>? crossings = null)
    {
        crossings ??= PlacementCandidates.MeasuredCrossingPairs(scene.Routes);
        var (bends, avoidable) = PlacementCandidates.JunctionBends(scene);
        return new(crossings, SceneBudget(scene.Routes), PlacementCandidates.RouteSpanMeasures(scene.Routes, scene.Boxes, scene.ViewBox),
            bends, avoidable, scene.ViewBox[0] * scene.ViewBox[1], PlacementCandidates.CompositionImbalance(scene));
    }

    static bool AddsCrossings(IReadOnlyList<CrossingPair> before, IReadOnlyList<CrossingPair> after) =>
        after.Any(pair => !before.Any(previous => ReferenceEquals(pair.Relation, previous.Relation)
            && ReferenceEquals(pair.Other, previous.Other) && (pair.Count ?? 1) <= (previous.Count ?? 1)));

    static bool ExceedsRouteBudget(RouteBudget before, RouteBudget after) =>
        after.RoutesOverSuggestedBends > before.RoutesOverSuggestedBends
        || after.RoutesOverSuggestedStretch > before.RoutesOverSuggestedStretch;

    // The first differing entry decides; a missing entry of `previous` differs and never compares lower.
    internal static bool BetterScore(IReadOnlyList<double> next, IReadOnlyList<double> previous)
    {
        for (var index = 0; index < next.Count; index++)
        {
            if (index < previous.Count && next[index] == previous[index]) continue;
            return index < previous.Count && next[index] < previous[index];
        }
        return false;
    }

    // `JSON.stringify(value)` of one coordinate: non-finite and missing numbers are `null`.
    static string JsonCoordinate(double? value) => value is { } number && double.IsFinite(number) ? Js.Num(number) : "null";

    static bool PinnedLabelsPreserved(ArchScene before, ArchScene after, bool preserveOwnership = false)
    {
        const double pinnedClearanceTolerance = 0.0001;
        var nextLabels = new JsMap<JsonObject, LabelRect>();
        foreach (var label in after.Labels) nextLabels.Set(label.Relation, label);
        static JsMap<JsonObject, CrossingPath> Paths(ArchScene scene)
        {
            var paths = new JsMap<JsonObject, CrossingPath>();
            foreach (var route in scene.Routes) paths.Set(route.Relation, RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(route.Points)));
            return paths;
        }
        var oldPaths = Paths(before);
        var newPaths = Paths(after);
        return before.Labels.All(label =>
        {
            if (!label.Relation.ContainsKey("labelAt")) return true;
            var next = nextLabels.Get(label.Relation);
            if (next is null || JsonCoordinate(next.Lx) != JsonCoordinate(label.Lx) || JsonCoordinate(next.Ly) != JsonCoordinate(label.Ly)) return false;
            var own = RouteCrossings.DrawnPathRectClearance(oldPaths.Get(label.Relation)!, label);
            if (own <= 20 || preserveOwnership)
            {
                var nextOwn = RouteCrossings.DrawnPathRectClearance(newPaths.Get(label.Relation)!, next);
                if (own <= 20 && nextOwn > own + pinnedClearanceTolerance) return false;
                if (preserveOwnership)
                {
                    var halfStroke = RouteProposalClearance.PaintedRouteStrokeWidth(label.Relation, RoutingGeometry.RouteStrokeWidth(label.Relation)) / 2;
                    if ((own >= halfStroke && nextOwn < halfStroke) || RouteCrossings.HasNewPinnedLabelCompetitor(label.Relation,
                        new PinnedLabelScene<JsonObject>(label, own, oldPaths),
                        new PinnedLabelScene<JsonObject>(next, nextOwn, newPaths))) return false;
                }
            }
            foreach (var (relation, path) in oldPaths.Entries)
            {
                if (ReferenceEquals(relation, label.Relation)) continue;
                var gap = RouteCrossings.DrawnPathRectClearance(path, label, own);
                if (gap < own && RouteCrossings.DrawnPathRectClearance(newPaths.Get(relation)!, next, gap + pinnedClearanceTolerance)
                    + pinnedClearanceTolerance < gap) return false;
            }
            return true;
        });
    }

    JsMap<string, double> DrawnLabelProblems(ArchScene scene, bool allowOwnShaftMask = false, bool checkDrawnOwnership = false,
        bool checkTitleStrokes = false, double? pinnedOwnershipTieTolerance = null)
    {
        var routePaths = RoundedRoutePaths(scene.Routes);
        var problems = LabelProblems(scene with { Arrowheads = RouteArrowheads(scene.Routes) },
            automaticLabelOwnershipMargin, checkDrawnOwnership ? routePaths : null, pinnedOwnershipTieTolerance);
        var outlines = ForRouting(scene.Titles.Boundaries).Select(FrameOutline).ToList();
        foreach (var route in scene.Routes)
        {
            var path = routePaths.Get(route.RelationIndex)!;
            var corners = allowOwnShaftMask ? path with { Segments = path.Segments.Where(segment => segment.Control is not null).ToList() } : null;
            var halfWidth = RoutingGeometry.RouteStrokeWidth(route.Relation) / 2;
            foreach (var label in scene.Labels)
            {
                var drawn = corners is not null && label.RelationIndex == route.RelationIndex ? corners : path;
                var clearance = RouteCrossings.DrawnPathRectClearance(drawn, label, halfWidth);
                if (clearance < halfWidth) problems.Set($"stroke/{Js.Num(label.RelationIndex!.Value)}/{Js.Num(route.RelationIndex)}", halfWidth - clearance);
            }
            if (checkTitleStrokes)
            {
                for (var index = 0; index < scene.Titles.Boundaries.Count; index++)
                {
                    var clearance = RouteCrossings.DrawnPathRectClearance(path, scene.Titles.Boundaries[index].Title!, halfWidth);
                    if (clearance < halfWidth) problems.Set($"title-stroke/{Js.Num(index)}/{Js.Num(route.RelationIndex)}", halfWidth - clearance);
                }
            }
        }
        foreach (var label in scene.Labels)
        {
            for (var index = 0; index < outlines.Count; index++)
            {
                var clearance = RouteCrossings.DrawnPathRectClearance(outlines[index], label, 2);
                if (clearance < 2) problems.Set($"frame/{Js.Num(label.RelationIndex!.Value)}/{Js.Num(index)}", 2 - clearance);
            }
        }
        return problems;
    }
}
