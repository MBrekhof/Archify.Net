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

// architecture-placement.mjs (and the architecture-route-refinement.mjs passes) at v3.3.5: the passes a diagram without
// `layout.mode: "auto"` reaches. fixedCanvasComposition runs its `!automaticPositions` arm, repairFixedCanvasLabels its guard,
// simplifyFinishedComposition in full; every other pass returns its input on its first line when `auto`, `whollyInferred`,
// `state.automaticComposition`, `automaticPositions` or `inferredStructure` is false, and is that guard here.
public sealed partial class ArchitectureCompiler
{
    // ponytail: chooseAutomaticPlacement returns null unless `auto` (placement:56); its search is C13 (PORT-031).
    ArchScene? ChooseAutomaticPlacement() => null;

    ArchScene FixedCanvasComposition(ArchScene initial)
    {
        // ponytail: the `automaticPositions && arch.meta?.viewBox` recovery (placement:240-333) is C13 (PORT-031).
        return FinishAutomaticLabels(initial);
    }

    ArchScene RepairFixedCanvasLabels(ArchScene scene)
    {
        if (!auto || !meta["viewBox"].Truthy() || connections.Any(relation => relation["labelAt"].Truthy())) return scene;
        // ponytail: the masked-approach repair (placement:338-377, router.repairMaskedApproach) is C13 (PORT-031).
        return scene;
    }

    // ponytail: placement:512, C13 (PORT-031).
    ArchScene AlignNearlyFacingCards(ArchScene initial) => initial;
    // ponytail: placement:546 (`!state.automaticComposition`), C13 (PORT-031).
    ArchScene ImproveFrameLanes(ArchScene initial) => initial;
    // ponytail: placement:632 (`!whollyInferred`), C13 (PORT-031).
    ArchScene ReserveFacingLabelSpace(ArchScene initial) => initial;
    // ponytail: placement:665 (`!state.automaticComposition`), C13 (PORT-031).
    ArchScene CompactJunctions(ArchScene initial) => initial;
    // ponytail: placement:714 (`!state.automaticComposition`), both calls, C13 (PORT-031).
    ArchScene ReflowSmallDiagrams(ArchScene initial, bool direct = false) => initial;
    // ponytail: placement:775 (`!state.automaticComposition`), C13 (PORT-031).
    Placed ReduceDenseCrossings(ArchScene initial, ArchScene? beforeDirect, Router? initialRouter = null) => new(initial, initialRouter ?? router);
    // ponytail: placement:864 (`!state.automaticComposition`) returns `ordinary`, C13 (PORT-031).
    Placed BalanceFanOutPlacement(ArchScene initial, Placed ordinary) => ordinary;
    // ponytail: placement:899 (`!state.automaticComposition`), C13 (PORT-031).
    Placed HarmonizeColumnWidths(Placed finished) => finished;
    // ponytail: placement:1032 (`!state.automaticComposition`), C13 (PORT-031).
    ArchScene CompactLateralSubtrees(ArchScene initial) => initial;
    // ponytail: placement:822 (`!inferredStructure`), C13 (PORT-031).
    Placed RefineStructuredPlacement(Placed finished) => finished;
    // ponytail: route-refinement:58 (`!automaticPositions`), C13 (PORT-031).
    Placed FreeLoopSpine(Placed finished) => finished;
    // ponytail: route-refinement:40 (`!state.automaticComposition`), C13 (PORT-031).
    Placed RetryCompactFanOut(Placed finished) => finished;
    // ponytail: route-refinement:92 (`!whollyInferred`), C13 (PORT-031).
    Placed RefineAuthoredSidePlacement(ArchScene initial, Router initialRouter) => new(initial, initialRouter);
    // ponytail: route-refinement:160 (`!auto`), C13 (PORT-031).
    Placed ReducePinnedLabelCrossings(ArchScene initial, Router initialRouter) => new(initial, initialRouter);
    // ponytail: route-refinement:196 (`!whollyInferred`), C13 (PORT-031).
    Placed RefineAuthoredFaceOrder(Placed finished) => finished;
    // ponytail: route-refinement:270 (`!whollyInferred`), C13 (PORT-031).
    Placed ClearPinnedLabelRoutes(Placed finished) => finished;

    // ponytail: `{ tryIncidentRepairs: true }` (compiler:293, after automatic placement) is C13 (PORT-031): every call here
    // is the default `false`, so the blocked-straight-label pass and both simplification sweeps always run.
    ArchScene SimplifyFinishedComposition(ArchScene initial, Router sceneRouter)
    {
        const double reattachmentGapTolerance = 0.0001;
        var straight = new JsSet<JsonObject>();
        foreach (var route in initial.Routes) if (route.Points.Count == 2) straight.Add(route.Relation);
        var boxes = initial.Boxes.Values.ToList();
        var blockedStraightLabels = new JsSet<JsonObject>();
        foreach (var label in initial.Labels)
            if (straight.Has(label.Relation) && boxes.Any(box => Geometry.RectsOverlap(label, box, -2))) blockedStraightLabels.Add(label.Relation);
        var current = blockedStraightLabels.Count > 0
            ? FinishAutomaticLabels(initial, true, canMove: label => blockedStraightLabels.Has(label.Relation), sideOnly: true)
            : initial;
        // Route trials must pass scene validation and cannot move boxes or frame bounds.
        if (qualityProfile == "showcase" && FrameEnclosures(current.Boxes, current.Titles.Boundaries).Count > 0) return current;
        JsMap<string, double>? beforeProblems = null;
        var borders = ForRouting(initial.Titles.Boundaries).SelectMany(frame => Geometry.FrameBorderSegments(frame)).ToList();
        List<CrossingPath>? outlines = null;
        // `null` reads as 0 in the comparisons below.
        static double LabelGap(SceneRoute route, Rect label) =>
            Geometry.SegmentRectClearanceWithin(new(route.Points[0], route.Points[1]), label, double.PositiveInfinity) ?? 0;
        var detached = new JsMap<JsonObject, LabelRect>();

        bool AcceptRoutes(IReadOnlyList<RouteChange> changes, bool clearsFrame = false, bool reattach = false)
        {
            var updates = new JsMap<JsonObject, RouteChange>();
            foreach (var change in changes) updates.Set(change.Conn, change);
            var routes = current.Routes.Select(route => updates.Has(route.Relation) ? route.Rerouted(updates.Get(route.Relation)!.Routed) : route).ToList();
            var changedRoutes = routes.Where(route => updates.Has(route.Relation)).ToList();
            var strokes = changedRoutes.Select(route => (
                Path: RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(route.Points, 8)),
                HalfWidth: RoutingGeometry.RouteStrokeWidth(route.Relation) / 2)).ToList();
            bool CoversStroke(Rect rect) => strokes.Any(stroke => RouteCrossings.DrawnPathRectClearance(stroke.Path, rect, stroke.HalfWidth) < stroke.HalfWidth);
            var arrowheads = RouteArrowheads(routes);
            var titles = current.Titles;
            var blocked = titles.Boundaries.Where(frame => CoversStroke(frame.Title!)).ToList();
            if (blocked.Count > 0)
            {
                // ponytail: with `clearsFrame && auto` the blocked titles slide off the new routes (placement:410-420);
                // `auto` is C13 (PORT-031), so a route that covers a title is refused here.
                if (!clearsFrame || !auto) return false;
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
                var moved = RoutingGeometry.ConnectionLabelBoxAt(label.Relation, Geometry.LabelPoint(label.Relation, updates.Get(label.Relation)!.Routed.Points));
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
            beforeProblems = afterProblems;
            current = candidate;
            return true;
        }

        sceneRouter.SimplifyFinishedRoutes(initial.ViewBox, borders, (conn, routed, sides, clearsFrame, _) =>
            AcceptRoutes([new RouteChange(conn, sides, routed)], clearsFrame));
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
        sceneRouter.RepairFinishedRoutes(routeBounds, borders, changes => AcceptRoutes(changes));
        return current;
    }
}
