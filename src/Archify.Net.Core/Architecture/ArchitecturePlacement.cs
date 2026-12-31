using System.Text.Json.Nodes;

namespace Archify.Net;

// A route source the validator and the label checks read: the router, or a proposal that overrides some of its routes
// (`{ pathFor, connectionEndpointSide }`).
public sealed record RouteSource(Func<JsonObject, RoutedPath> PathFor, Func<JsonObject, string, string> ConnectionEndpointSide)
{
    public static RouteSource Of(Router router) => new(router.PathFor, router.ConnectionEndpointSide);
}

// `{ next, candidate }`: a placed scene and the router that drew it.
sealed record Placed(ArchScene Next, Router Candidate);

// architecture-placement.mjs at v3.5.0: simplifyFinishedComposition. The other passes of createPlacementPasses are split
// by owner: ArchitectureInitialPlacement.cs (chooseAutomaticPlacement, fixedCanvasComposition, repairFixedCanvasLabels,
// refineStructuredPlacement, harmonizeColumnWidths), ArchitecturePasses.cs (the local refinement passes),
// ArchitectureFramePasses.cs (whole frames and captions), ArchitectureRouteRefinement.cs (architecture-route-refinement.mjs);
// evaluateCandidateScene and candidateLabelCheck are in ArchitectureSceneEvaluation.cs.
public sealed partial class ArchitectureCompiler
{
    // A finished-route trial changes at most two relationships. If a third
    // route still crosses an unrelated card, Clean Flow will reject every
    // such trial before any of them can be installed.
    static bool TooManyBlockedRoutes(ArchScene scene) => scene.Routes.Where(route =>
    {
        var segments = Geometry.PolylineSegments(route.Points);
        return scene.Boxes.Values.Any(box => box.Id != route.Relation.Str("from") && box.Id != route.Relation.Str("to")
            && segments.Any(segment => Geometry.SegmentIntersectsRect(segment, box, 2)));
    }).Skip(2).Any();

    // `tryIncidentRepairs` (compiler:293 and evaluateCandidateScene pass it) skips the label and simplification trials and
    // asks repairFinishedRoutes for its incident repairs.
    ArchScene SimplifyFinishedComposition(ArchScene initial, Router sceneRouter, bool tryIncidentRepairs = false)
    {
        const double reattachmentGapTolerance = 0.0001;
        var straight = new JsSet<JsonObject>();
        foreach (var route in initial.Routes) if (route.Points.Count == 2) straight.Add(route.Relation);
        var boxes = initial.Boxes.Values.ToList();
        var blockedStraightLabels = new JsSet<JsonObject>();
        foreach (var label in initial.Labels)
            if (straight.Has(label.Relation) && boxes.Any(box => Geometry.RectsOverlap(label, box, -2))) blockedStraightLabels.Add(label.Relation);
        var current = !tryIncidentRepairs && blockedStraightLabels.Count > 0
            ? FinishAutomaticLabels(initial, true, canMove: label => blockedStraightLabels.Has(label.Relation), sideOnly: true)
            : initial;
        // Route trials must pass scene validation and cannot move boxes or frame bounds.
        if (qualityProfile == "showcase" && FrameEnclosures(current.Boxes, current.Titles.Boundaries).Count > 0) return current;
        var borders = ForRouting(initial.Titles.Boundaries).SelectMany(frame => Geometry.FrameBorderSegments(frame)).ToList();
        if (largeScene && TooManyBlockedRoutes(current))
            return tryIncidentRepairs && inferredStructure ? ImproveCaptions(current, boxes, borders) : current;
        JsMap<string, double>? beforeProblems = null;
        List<CrossingPath>? outlines = null;
        // `null` reads as 0 in the comparisons below.
        static double LabelGap(SceneRoute route, Rect label) =>
            Geometry.SegmentRectClearanceWithin(new(route.Points[0], route.Points[1]), label, double.PositiveInfinity) ?? 0;
        var detached = new JsMap<JsonObject, LabelRect>();
        // Validation rejects every label overlapping a card. Only labels on
        // the proposed routes can move, and the cards stay fixed. The caller
        // has already charged this trial to its composition budget.
        var blockedLabels = current.Labels.Where(label => boxes.Any(box => Geometry.RectsOverlap(label, box, -2))).ToList();

        bool AcceptRoutes(IReadOnlyList<RouteChange> changes, bool clearsFrame = false, bool reattach = false)
        {
            var updates = new JsMap<JsonObject, RouteChange>();
            foreach (var change in changes) updates.Set(change.Conn, change);
            if (blockedLabels.Any(label => !updates.Has(label.Relation))) return false;
            var routes = current.Routes.Select(route => updates.Has(route.Relation) ? route.Rerouted(updates.Get(route.Relation)!.Routed) : route).ToList();
            var changedRoutes = routes.Where(route => updates.Has(route.Relation)).ToList();
            var strokes = changedRoutes.Select(route => (
                Path: RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(route.Points)),
                HalfWidth: RoutingGeometry.RouteStrokeWidth(route.Relation) / 2)).ToList();
            bool CoversStroke(Rect rect) => strokes.Any(stroke => RouteCrossings.DrawnPathRectClearance(stroke.Path, rect, stroke.HalfWidth) < stroke.HalfWidth);
            var arrowheads = RouteArrowheads(routes);
            var titles = current.Titles;
            var blocked = titles.Boundaries.Where(frame => CoversStroke(frame.Title!)).ToList();
            if (blocked.Count > 0)
            {
                if (!clearsFrame || !auto) return false;
                var titleRouteSegments = routes.SelectMany(route => Geometry.PolylineSegments(route.Points)).ToList();
                var boundaries = titles.Boundaries.ToList();
                foreach (var frame in blocked)
                {
                    var title = frame.Title!.Clone();
                    SlideTitleOffRoutes(frame, title, boundaries.Where(other => !ReferenceEquals(other, frame)).Select(other => other.Title!).ToList(),
                        new TitleScene(current.Boxes, current.Labels, titleRouteSegments, AllowBottomRail: true));
                    if (CoversStroke(title) || arrowheads.Any(arrowhead => Arrowhead.MaskCoversArrowhead(title, arrowhead.Marker))) return false;
                    var slid = frame.Clone();
                    slid.Title = title;
                    boundaries[boundaries.IndexOf(frame)] = slid;
                }
                titles = titles with { Boundaries = boundaries };
            }
            // Label placement below can only move labels on the changed routes.
            if (current.Labels.Any(label => !updates.Has(label.Relation) && CoversStroke(label))) return false;
            var protectedEndpoints = new JsMap<int, IReadOnlyList<Rect>>();
            foreach (var (key, value) in current.ProtectedEndpoints.Entries) protectedEndpoints.Set(key, value);
            foreach (var route in changedRoutes)
                if (protectedEndpoints.Has(route.RelationIndex)) protectedEndpoints.Set(route.RelationIndex, EndpointLabelZones(route));
            var labels = current.Labels.Select(label =>
            {
                if (!updates.Has(label.Relation)) return label;
                var moved = RoutingGeometry.ConnectionLabelBoxAt(label.Relation, Geometry.LabelPoint(label.Relation, updates.Get(label.Relation)!.Routed.Points), adaptiveGrid);
                moved.RelationIndex = label.RelationIndex;
                moved.Label = label.Label;
                return moved;
            }).ToList();
            var proposed = current with { Routes = routes, Labels = labels, Titles = titles, Arrowheads = arrowheads, ProtectedEndpoints = protectedEndpoints };
            var candidate = changes.Any(change => change.Conn["label"].Truthy())
                ? FinishAutomaticLabels(proposed, true, canMove: label => updates.Has(label.Relation), sideOnly: changedRoutes.Any(route => route.Points.Count == 2))
                : proposed;
            if (candidate.Labels.Any(label => updates.Has(label.Relation) && CoversStroke(label))) return false;
            if (reattach && !changedRoutes.All(route =>
            {
                var label = candidate.Labels.Find(label => ReferenceEquals(label.Relation, route.Relation))!;
                var previous = current.Routes.Find(previous => ReferenceEquals(previous.Relation, route.Relation))!;
                return LabelGap(route, label) < LabelGap(previous, detached.Get(route.Relation)!) - reattachmentGapTolerance;
            })) return false;
            foreach (var ownLabel in candidate.Labels.Where(label => updates.Has(label.Relation)))
            {
                outlines ??= ForRouting(initial.Titles.Boundaries).Select(FrameOutline).ToList();
                if (outlines.Any(outline => RouteCrossings.DrawnPathViolatesClearance(outline, ownLabel, 2))
                    || arrowheads.Any(arrowhead => Arrowhead.MaskCoversArrowhead(ownLabel, arrowhead.Marker))) return false;
            }
            beforeProblems ??= LabelProblems(current with { Arrowheads = RouteArrowheads(current.Routes) },
                automaticLabelOwnershipMargin, RoundedRoutePaths(current.Routes));
            var afterProblems = LabelProblems(candidate, automaticLabelOwnershipMargin, RoundedRoutePaths(candidate.Routes));
            if (!PreservesLabels(beforeProblems, afterProblems)) return false;
            var proposedRouter = new RouteSource(
                other => updates.Get(other)?.Routed ?? sceneRouter.PathFor(other),
                (other, end) => updates.Get(other)?.Sides.Of(end == "source" ? "fromSide" : "toSide") ?? sceneRouter.ConnectionEndpointSide(other, end));
            if (!ValidatesCandidateScene(candidate, proposedRouter)) return false;
            blockedLabels.Clear();
            beforeProblems = afterProblems;
            current = candidate;
            return true;
        }

        if (!tryIncidentRepairs)
        {
            sceneRouter.SimplifyFinishedRoutes(initial.ViewBox, borders, (conn, routed, sides, clearsFrame, _) =>
                AcceptRoutes([new RouteChange(conn, sides, routed)], clearsFrame), repeat: !auto);
            var labelsByRelation = new JsMap<JsonObject, LabelRect>();
            foreach (var label in current.Labels) labelsByRelation.Set(label.Relation, label);
            foreach (var route in current.Routes)
            {
                if (route.Points.Count != 2) continue;
                var label = labelsByRelation.Get(route.Relation);
                if (label is not null && LabelGap(route, label) > label.Height * 2) detached.Set(route.Relation, label);
            }
            if (detached.Count > 0)
                sceneRouter.SimplifyFinishedRoutes(initial.ViewBox, borders, (conn, routed, sides, _, _) =>
                    AcceptRoutes([new RouteChange(conn, sides, routed)], false, true), detached);
        }
        var routeBounds = current.ViewBox.ToArray();
        if (meta["viewBox"].Truthy())
        {
            // A fixed canvas may have empty space reserved by the author. Do not
            // open a new bottom corridor beyond the routed scene on that canvas.
            double bottom = 0;
            foreach (var box in current.Boxes.Values) bottom = Math.Max(bottom, box.Y + box.Height);
            foreach (var frame in current.Titles.Boundaries) bottom = Math.Max(bottom, frame.Y + frame.Height);
            foreach (var route in current.Routes)
                foreach (var point in route.Points) bottom = Math.Max(bottom, point.Y);
            routeBounds[1] = Math.Min(routeBounds[1], bottom);
        }
        var repaired = sceneRouter.RepairFinishedRoutes(routeBounds, borders, changes => AcceptRoutes(changes), tryIncidentRepairs,
            checkBypasses: tryIncidentRepairs && inferredStructure);
        if (repaired == true && (!auto || tryIncidentRepairs))
            sceneRouter.SimplifyFinishedRoutes(current.ViewBox, borders, (conn, routed, sides, clearsFrame, _) =>
                AcceptRoutes([new RouteChange(conn, sides, routed)], clearsFrame), shouldConsider: (_, points) => points.Count >= 4, repeat: true);
        return tryIncidentRepairs && inferredStructure ? ImproveCaptions(current, boxes, borders) : current;
    }
}
