using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using static Archify.Net.RoutingGeometry;

namespace Archify.Net;

// routing.mjs at v3.5.0. Internal architecture router shared by rendering and geometry inspection.
// Create a new router when measured boxes or connections change: port spreading
// is computed once and route results are cached for this scene.
//
// The routing-readability.mjs and routing-finished.mjs closures are partial files of Router (RoutingReadability.cs,
// RoutingFinished.cs); their shared locals are fields here. The automatic-layout options (repairAutomaticPorts ..
// moveLoopsFromSpine) default to off, so the class, erd and non-auto architecture routers never reach their code.

// Default label rect of a routed relationship given the routes and label rects resolved so far
// (`labelRectFor(conn, points, { routes, labels })`).
public delegate LabelRect? LabelRectResolver(JsonObject conn, List<Pt> points, List<List<Pt>> routes, List<LabelRect> labels);
// `acceptSimplification(before, after)`: both read a relationship's route, before and after the proposed change.
public delegate bool AcceptSimplification(Func<JsonObject, RoutedPath?> before, Func<JsonObject, RoutedPath?> after);
// The accept callback of simplifyFinishedRoutes: `(conn, routed, sides, clearsFrame, detached) => boolean`.
public delegate bool FinishedRouteAccept(JsonObject conn, RoutedPath routed, Sides sides, bool clearsFrame, bool detached);
// One entry of the `changes` repairFinishedRoutes hands its accept callback.
public sealed record RouteChange(JsonObject Conn, Sides Sides, RoutedPath Routed);

// `{ d, points }` as pathFor returns it; the automatic readability passes add `labelAt` (the label anchor they verified).
// D is empty until the path becomes part of a plan (Router.CachePath): trial routes are measured from their points.
// Station: the caption a grid route was planned with, measured and in place. LabelBox: a finished label moved with its route.
public sealed record RoutedPath(string D, List<Pt> Points, Pt? LabelAt = null, LabelRect? Station = null, LabelRect? LabelBox = null);
// `{ fromSide, toSide }`; candidateSidePairs' entries also carry `deviationCount`.
public record Sides(string FromSide, string ToSide, int? DeviationCount = null)
{
    public string Of(string field) => field == "fromSide" ? FromSide : ToSide;
    public void Deconstruct(out string fromSide, out string toSide) => (fromSide, toSide) = (FromSide, ToSide);
}

// `preferredCandidates({ conn, from, to, start, end, fromSide, toSide })`: route interiors a caller owns (an erd trunk or
// lane), tried before the shared families.
public sealed record PreferredCandidateContext(JsonObject Conn, Box? From, Box? To, Pt Start, Pt End, string FromSide, string ToSide);
public delegate IReadOnlyList<List<Pt>>? PreferredCandidates(PreferredCandidateContext context);

// `{ conn, endpoint, loop }`: an endpoint a self-loop crowds off its top face (loopSpineConflicts).
public sealed record LoopSpineConflict(JsonObject Conn, string Endpoint, JsonObject Loop);

// createRouter's options that the architecture, class and erd routers set (routing.mjs:160-185), with their defaults.
// The architecture passes also use this record as `routingOptions` (`{ separateRuns, sideFor, ... }`, merged with `with`).
// interiorSegmentPx / microSegmentPx: no caller sets them. CornerClamp and CornerApproach are upstream's one `cornerClamp`.
// AcceptsBypass: an extra obstacle check for a complete alternative routing pass. ReservedSides: temporary automatic grid
// ports to keep together through the side sweep.
public sealed record RouterOptions(
    IReadOnlyList<Frame>? Frames = null,
    LabelRectResolver? LabelRectFor = null,
    bool DistinctAutomaticPorts = false,
    bool CountSharedEndpointCrossings = false,
    bool PreferReadableRoutes = false,
    double ReadabilityBottomMargin = 0,
    AcceptSimplification? AcceptSimplification = null,
    Func<JsonObject, string, string?>? SideFor = null,
    Func<JsonObject, string, string, double?>? PortOrderFor = null,
    double? MaxPortSpacing = null,
    double MinimumPortSpacing = 0,
    PreferredCandidates? PreferredCandidates = null,
    bool CompositionFloors = true,
    bool CrossingFreeGridFirst = false,
    double ComponentGapPx = 0,
    double MinimumTerminalSegmentPx = 0,
    bool RepairAutomaticPorts = false,
    bool ReadablePorts = false,
    bool SpreadLanes = false,
    double FrameClearance = 0,
    bool SeparateRuns = false,
    bool CompactFanOutChannels = false,
    bool MoveLoopsFromSpine = false,
    bool AlignFacingCorridors = false,
    JsMap<JsonObject, Sides>? ReservedSides = null,
    Func<JsonObject, List<Pt>, bool>? AcceptsBypass = null,
    bool SpaciousLabels = false,
    double CornerRadius = 8,
    double CornerClamp = 0.5,
    double CornerApproach = 0);

public static class Routing
{
    // Use the same architecture route preferences for rendering and placement checks. `routingOptions` carries
    // readablePorts, spreadLanes, frameClearance, separateRuns, sideFor, portOrderFor, compactFanOutChannels,
    // moveLoopsFromSpine, acceptsBypass, preferredCandidates, reservedSides and spaciousLabels; `automaticPlacement`
    // becomes repairAutomaticPorts.
    public static Router CreateArchitectureRouter(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<Frame>? frames = null, bool fixedCanvas = false, AcceptSimplification? acceptSimplification = null,
        bool automaticPlacement = false, RouterOptions? routingOptions = null) =>
        CreateRouter(components, connections, new RouterOptions(
            AcceptsBypass: routingOptions?.AcceptsBypass,
            ComponentGapPx: routingOptions?.AcceptsBypass is null ? 0 : BYPASS_CLEARANCE,
            CornerRadius: ConnectorStyle.CornerRadius,
            CornerClamp: ConnectorStyle.CornerClamp,
            CornerApproach: ConnectorStyle.CornerApproach,
            DistinctAutomaticPorts: true,
            CountSharedEndpointCrossings: true,
            PreferReadableRoutes: true,
            AlignFacingCorridors: true,
            RepairAutomaticPorts: automaticPlacement,
            ReadablePorts: routingOptions?.ReadablePorts ?? false,
            SpreadLanes: routingOptions?.SpreadLanes ?? false,
            FrameClearance: routingOptions?.FrameClearance ?? 0,
            SeparateRuns: routingOptions?.SeparateRuns ?? false,
            CompactFanOutChannels: routingOptions?.CompactFanOutChannels ?? false,
            MoveLoopsFromSpine: routingOptions?.MoveLoopsFromSpine ?? false,
            SideFor: routingOptions?.SideFor,
            PreferredCandidates: routingOptions?.PreferredCandidates,
            ReservedSides: routingOptions?.ReservedSides,
            PortOrderFor: routingOptions?.PortOrderFor,
            AcceptSimplification: acceptSimplification,
            // Intrinsic canvases can use one outward stub without shrinking their text.
            ReadabilityBottomMargin: fixedCanvas ? 0 : 24,
            SpaciousLabels: routingOptions?.SpaciousLabels ?? false,
            Frames: frames ?? [],
            LabelRectFor: (conn, points, routes, labels) => conn["label"].Truthy() ? AutomaticLabels.ReservedLabelRect(
                ConnectionLabelBoxAt(conn, Geometry.LabelPoint(conn, points), routingOptions?.SpaciousLabels ?? false),
                points,
                components.Values.ToList(),
                routes.Select((route, index) => new LabelRoute(index, route)).ToList(),
                labels) : null));

    public static Router CreateRouter(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections, RouterOptions? options = null) =>
        new(components, connections, options ?? new RouterOptions());
}

public sealed partial class Router
{
    // ---- options ---------------------------------------------------------------------------------------------------
    readonly JsMap<string, Box> components;
    readonly IReadOnlyList<JsonObject> connections;
    readonly IReadOnlyList<Frame> frames;
    readonly LabelRectResolver? labelRectFor;
    readonly bool distinctAutomaticPorts;
    readonly bool countSharedEndpointCrossings;
    readonly bool preferReadableRoutes;
    readonly double readabilityBottomMargin;
    readonly AcceptSimplification? acceptSimplification;
    readonly Func<JsonObject, string, string?>? sideFor;
    readonly double minimumPortSpacing;
    readonly PreferredCandidates? preferredCandidates;
    readonly bool compositionFloors;
    readonly bool crossingFreeGridFirst;
    readonly double minimumTerminalSegmentPx;
    readonly bool repairAutomaticPorts;
    readonly bool readablePorts;
    readonly bool spreadLanes;
    readonly double frameClearance;
    readonly bool separateRuns;
    readonly bool compactFanOutChannels;
    readonly bool moveLoopsFromSpine;
    readonly bool alignFacingCorridors;
    readonly JsMap<JsonObject, Sides>? reservedSides;
    readonly Func<JsonObject, List<Pt>, bool>? acceptsBypass;
    readonly bool spaciousLabels;
    readonly double cornerRadius, cornerClamp, cornerApproach;
    readonly double[] gridComponentGaps;
    // ponytail: interiorSegmentPx / microSegmentPx are createRouter options no caller sets; they keep the defaults.
    const double interiorSegmentPx = 16;
    const double microSegmentPx = 8;
    readonly List<BorderSegment> frameBorders;

    sealed record ReservedLabel(JsonObject Conn, LabelRect Rect);
    // `{ conn, points }`: a resolved route, a routedEntries() entry or a candidate. A class: passes compare entries by identity
    // and install a new route by assigning `entry.points`.
    class RouteEntry(JsonObject conn, List<Pt> points)
    {
        public JsonObject Conn { get; } = conn;
        public List<Pt> Points { get; set; } = points;
    }
    // `{ from, to, start, end, fromSide, toSide, crowded }`; the partial `{ from, to, ...sides }` leaves start / end unset.
    sealed record ConnGeometry(Box From, Box To, Pt Start, Pt End, string FromSide, string ToSide, bool Crowded = false);
    // An entry of candidateSidePairs: its port distance and, when the sweep may reuse it, the geometry measured for that.
    sealed record CandidateSides(string FromSide, string ToSide, int Deviations, double Distance = 0, ConnGeometry? Geometry = null)
        : Sides(FromSide, ToSide, Deviations);
    // `{ from: new Map(), to: new Map() }`: endpoint choices by side, shared by one sweep over the side pairs.
    sealed record SweepEndpoints(Dictionary<string, EndpointChoice> From, Dictionary<string, EndpointChoice> To);
    // A card (with its id) or a reserved label the grid search keeps clear of; compared by reference.
    sealed class GridObstacle(Rect rect, string? id = null)
    {
        public Rect Rect { get; } = rect;
        public string? Id { get; } = id;
    }
    sealed record EndpointChoice(Pt Point, bool Spread, bool Crowded = false, List<Pt>? Alternates = null);
    sealed record RouteChoice(RoutedPath Routed, Sides Sides);
    sealed record IncidentEndpoint(JsonObject Conn, string Field, string SideField);
    readonly record struct OccupiedLane(double Value, double Spacing);

    // Labels of already-routed relationships, reserved while planning the rest (`state`).
    List<ReservedLabel> reservedLabels = [];
    bool honourReservedLabels = true;
    bool allowGridSearch = true;
    // ponytail: planningMetrics keeps only the grid budget; the counters feed routingMetrics(), which nothing calls.
    int gridSearchCount;
    const int maximumGridSearchCount = 64;

    readonly JsMap<string, List<Box>> neighbourRects = new();
    readonly JsMap<JsonObject, RoutedPath> pathCache = new();
    readonly JsMap<JsonObject, Sides> selectedSides = new();
    readonly JsMap<string, List<IncidentEndpoint>> incidentEndpoints = new();
    readonly JsMap<JsonObject, SpreadPorts> automaticPorts;
    // The WeakMap crossing-path cache: keyed by the points array, never by its contents.
    readonly ConditionalWeakTable<List<Pt>, CrossingPath> crossingPaths = new();
    sealed record PolylineBounds(double MinX, double MaxX, double MinY, double MaxY);
    readonly ConditionalWeakTable<List<Pt>, PolylineBounds?> polylineBounds = new();
    readonly Dictionary<JsonObject, bool> reciprocalCache = [];
    readonly Dictionary<JsonObject, Sides> inferredByConnection = [];
    bool routesPlanned;
    bool routesPlanning;
    const double portSlotTolerancePx = 0.0001;

    internal Router(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections, RouterOptions options)
    {
        this.components = components;
        this.connections = connections;
        frames = options.Frames ?? [];
        labelRectFor = options.LabelRectFor;
        distinctAutomaticPorts = options.DistinctAutomaticPorts;
        countSharedEndpointCrossings = options.CountSharedEndpointCrossings;
        preferReadableRoutes = options.PreferReadableRoutes;
        readabilityBottomMargin = options.ReadabilityBottomMargin;
        acceptSimplification = options.AcceptSimplification;
        sideFor = options.SideFor;
        minimumPortSpacing = options.MinimumPortSpacing;
        preferredCandidates = options.PreferredCandidates;
        compositionFloors = options.CompositionFloors;
        crossingFreeGridFirst = options.CrossingFreeGridFirst;
        minimumTerminalSegmentPx = options.MinimumTerminalSegmentPx;
        repairAutomaticPorts = options.RepairAutomaticPorts;
        readablePorts = options.ReadablePorts;
        spreadLanes = options.SpreadLanes;
        frameClearance = options.FrameClearance;
        separateRuns = options.SeparateRuns;
        compactFanOutChannels = options.CompactFanOutChannels;
        moveLoopsFromSpine = options.MoveLoopsFromSpine;
        alignFacingCorridors = options.AlignFacingCorridors;
        reservedSides = options.ReservedSides;
        acceptsBypass = options.AcceptsBypass;
        spaciousLabels = options.SpaciousLabels;
        (cornerRadius, cornerClamp, cornerApproach) = (options.CornerRadius, options.CornerClamp, options.CornerApproach);
        gridComponentGaps = options.ComponentGapPx > 0 ? [options.ComponentGapPx, 0] : [0];
        frameBorders = frames.SelectMany(frame => Geometry.FrameBorderSegments(frame)).ToList();

        // A node's neighbours laid out as one row below (or above) it read as a
        // fan-out: reach them all through the same vertical side. Center-based
        // inference alone sends the outer ones sideways around their siblings.
        foreach (var conn in connections)
        {
            var from = Component(conn.Str("from"));
            var to = Component(conn.Str("to"));
            if (from is null || to is null || ReferenceEquals(from, to)) continue;
            foreach (var (node, other) in new[] { (from, to), (to, from) })
                neighbourRects.Set(node.Id, [.. neighbourRects.Get(node.Id) ?? [], other]);
        }

        foreach (var conn in connections)
        {
            if (!components.Has(conn.Str("from") ?? "") || !components.Has(conn.Str("to") ?? "")) continue;
            foreach (var (field, sideField) in new[] { ("from", "fromSide"), ("to", "toSide") })
            {
                var entries = incidentEndpoints.Get(conn.Str(field)!) ?? [];
                entries.Add(new(conn, field, sideField));
                incidentEndpoints.Set(conn.Str(field)!, entries);
            }
        }

        automaticPorts = Geometry.AutomaticPortSpread(connections, components, 16, options.MaxPortSpacing ?? 14, InferredSide,
            // Preserve the established initial placement for ordinary markers; only
            // widen groups whose arrowheads cannot fit the legacy 14px slots.
            distinctAutomaticPorts ? (left, right) =>
                readablePorts || compactFanOutChannels || MarkerSpacing(left, right) > 14 ? PortSpacing(left, right) : 14 : null,
            options.PortOrderFor);
    }

    // The router's port spread, which a caller may overwrite before the first pathFor (erd reserves its ports,
    // erd-routing.mjs:239-241): routing.mjs:1461 returns the map itself as `ports`.
    public JsMap<JsonObject, SpreadPorts> Ports => automaticPorts;

    // ---- small helpers ---------------------------------------------------------------------------------------------
    Box? Component(string? id) => id is null ? null : components.Get(id);
    static List<Pt> Join(Pt start, IEnumerable<Pt> interior, Pt end) => [start, .. interior, end];
    static List<Pt> Interior(List<Pt> points) => points.Count <= 2 ? [] : points.GetRange(1, points.Count - 2);
    static bool AuthoredSide(JsonObject conn, string field) => conn[field].Truthy() && conn.Str(field) != "auto";
    static bool PinnedLabel(JsonObject conn) => conn["labelAt"].Truthy();
    // JS `a || b || c` over numeric comparator results: the first non-zero (non-NaN) term.
    static double FirstNonZero(double a, double b) => a != 0 && !double.IsNaN(a) ? a : b;
    static double FirstNonZero(double a, double b, double c) => FirstNonZero(a, FirstNonZero(b, c));
    // Every planned and serialized route uses the renderer's drawn corner shape (`{ points, d: roundedRoute(points) }`).
    string RoundedRoute(List<Pt> points) => Geometry.RoundedPath(points, cornerRadius, cornerClamp, cornerApproach);
    RoutedPath Rounded(List<Pt> points, Pt? labelAt = null) => new(RoundedRoute(points), points, labelAt);

    bool RouteClearsReservedLabels(JsonObject conn, List<Pt> points, List<ReservedLabel>? labels = null)
    {
        if (!honourReservedLabels) return true;
        foreach (var entry in labels ?? reservedLabels)
        {
            if (ReferenceEquals(entry.Conn, conn)) continue;
            for (var index = 0; index < points.Count - 1; index += 1)
                if (Geometry.SegmentIntersectsRect(new(points[index], points[index + 1]), entry.Rect, LABEL_CLEARANCE)) return false;
        }
        return true;
    }

    // The grid search adds its own 2px component clearance; pre-expand so a
    // reserved label keeps the same 4px clearance the placement pass demands.
    IEnumerable<GridObstacle> ReservedLabelObstacles(double gridClearance)
    {
        if (!honourReservedLabels) return [];
        var grow = LABEL_CLEARANCE - gridClearance;
        return reservedLabels.Select(entry => new GridObstacle(new(entry.Rect.X - grow, entry.Rect.Y - grow, entry.Rect.Width + grow * 2, entry.Rect.Height + grow * 2)));
    }

    // Automatic routes are held to the same composition floors the showcase
    // gate enforces afterwards. Accepting a route here that the gate rejects
    // only hands the author a hand-routing repair the planner could have made.
    bool RouteMeetsCompositionFloors(List<Pt> points)
    {
        if (minimumTerminalSegmentPx > 0 && points.Count > 2)
        {
            static double Span(Pt a, Pt b) => Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
            if (Span(points[0], points[1]) < minimumTerminalSegmentPx || Span(points[^2], points[^1]) < minimumTerminalSegmentPx) return false;
        }
        if (compositionFloors && Geometry.CollectRouteRhythmIssues([new RoutedRelation(points)], interiorSegmentPx, microSegmentPx).Count > 0) return false;
        var borders = frames.Count == 0 || Geometry.CollectBorderRuns([new RoutedRelation(points)], frames).Count == 0;
        return borders && (!NonZero(frameClearance) || ParallelFrameRunLength(points, frameBorders, frameClearance) == 0);
    }

    // A number's JS truthiness.
    static bool NonZero(double value) => value != 0 && !double.IsNaN(value);

    // ---- Connection routing ------------------------------------------------------
    const double gridObstacleLimit = 80;
    const double gridNodeLimit = 4_096;
    const double gridBendPenaltyPx = 48;
    // The spaced search is a readability preference, so its route must also be
    // clean as drawn: full rhythm floors (even for a type that turns them off)
    // and terminal segments long enough for a rounded corner and an end marker.
    static bool SpacedRouteIsClean(List<Pt> points, double gap)
    {
        if (gap == 0) return true;
        static double Terminal(Pt a, Pt b) => Math.Abs(b.X - a.X) + Math.Abs(b.Y - a.Y);
        return Terminal(points[0], points[1]) >= 16 && Terminal(points[^2], points[^1]) >= 16
            && Geometry.CollectRouteRhythmIssues([new RoutedRelation(points)], interiorSegmentPx, microSegmentPx).Count == 0;
    }
    IEnumerable<GridObstacle> GridComponentObstacles(JsonObject conn, double gap) => components.Values.Select(component => new GridObstacle(
        gap == 0 || component.Id == conn.Str("from") || component.Id == conn.Str("to")
            ? component
            : new Rect(component.X - gap, component.Y - gap, component.Width + gap * 2, component.Height + gap * 2), component.Id));

    // Only clip a search that would otherwise be refused. Detours can leave
    // the corridor, so acceptance still checks every card and reserved mask.
    IEnumerable<List<GridObstacle>> GridCorridors(JsonObject conn, double gap, Pt start, Pt end)
    {
        List<GridObstacle> all = [.. GridComponentObstacles(conn, gap), .. ReservedLabelObstacles(2)];
        if (all.Count <= gridObstacleLimit)
        {
            yield return all;
            yield break;
        }
        List<GridObstacle>? previous = null;
        foreach (var margin in new double[] { 180, 360 })
        {
            var left = Math.Min(start.X, end.X) - margin;
            var right = Math.Max(start.X, end.X) + margin;
            var top = Math.Min(start.Y, end.Y) - margin;
            var bottom = Math.Max(start.Y, end.Y) + margin;
            bool Nearby(GridObstacle obstacle) => obstacle.Rect is var rect && rect.X <= right && rect.X + rect.Width >= left
                && rect.Y <= bottom && rect.Y + rect.Height >= top;
            // Preserve the original grid coordinates of a small connected scene
            // when only remote, unconnected cards put it over budget.
            var connected = incidentEndpoints.Count < gridObstacleLimit
                ? all.Where(obstacle => obstacle.Id is null || incidentEndpoints.Has(obstacle.Id) || Nearby(obstacle)).ToList() : null;
            var local = connected is not null && connected.Count <= gridObstacleLimit ? connected : all.Where(Nearby).ToList();
            if (previous is null || !local.SequenceEqual(previous)) yield return local;
            previous = local;
        }
    }

    IEnumerable<(bool Strict, List<Segment> AvoidedSegments, double Gap, List<GridObstacle> Obstacles)> GridSearches(JsonObject conn, Pt start, Pt end,
        List<RouteEntry> resolvedRoutes)
    {
        foreach (var strict in crossingFreeGridFirst ? new[] { true, false } : [false])
        {
            var avoidedSegments = resolvedRoutes.Where(entry => strict ? !RelationshipsShareEndpoint(conn, entry.Conn)
                    : distinctAutomaticPorts && RelationshipsShareEndpoint(conn, entry.Conn)
                        && !HasAuthoredRouteGeometry(entry.Conn) && !PinnedLabel(entry.Conn) && !PinnedLabel(conn))
                .SelectMany(entry => Geometry.PolylineSegments(entry.Points)).ToList();
            if (strict && avoidedSegments.Count == 0) continue;
            foreach (var gap in gridComponentGaps)
                foreach (var obstacles in GridCorridors(conn, gap, start, end)) yield return (strict, avoidedSegments, gap, obstacles);
        }
    }

    // `obstacles` (a nearby subset of the components) is only passed by simplifyResidualRoutes.
    bool RouteClearsComponents(JsonObject conn, List<Pt> points, double clearance = 2, List<ReservedLabel>? labels = null,
        IEnumerable<Box>? obstacles = null)
    {
        if (acceptsBypass is not null && !acceptsBypass(conn, points)) return false;
        var from = conn.Str("from");
        var to = conn.Str("to");
        foreach (var component in obstacles ?? components.Values)
        {
            if (component.Id == from || component.Id == to) continue;
            for (var index = 0; index < points.Count - 1; index += 1)
                if (Geometry.SegmentIntersectsRect(new(points[index], points[index + 1]), component, clearance)) return false;
        }
        return RouteClearsReservedLabels(conn, points, labels);
    }

    bool RouteClearsEndpointComponents(List<Pt> points, Box from, Box to)
    {
        var lastSegment = points.Count - 2;
        var sameComponent = repairAutomaticPorts && ReferenceEquals(from, to);
        for (var index = 0; index <= lastSegment; index += 1)
        {
            var segment = new Segment(points[index], points[index + 1]);
            if (index > 0 && !(sameComponent && index == lastSegment) && Geometry.SegmentIntersectsRect(segment, from)) return false;
            if (index < lastSegment && !(sameComponent && index == 0) && Geometry.SegmentIntersectsRect(segment, to)) return false;
        }
        return true;
    }

    const double segmentCoordinateTolerancePx = 0.0001;

    static double CollinearOverlapLength(Pt leftStart, Pt leftEnd, Pt rightStart, Pt rightEnd)
    {
        if (Math.Abs(leftStart.X - leftEnd.X) <= segmentCoordinateTolerancePx
            && Math.Abs(rightStart.X - rightEnd.X) <= segmentCoordinateTolerancePx
            && Math.Abs(leftStart.X - rightStart.X) <= segmentCoordinateTolerancePx)
        {
            return Math.Max(0,
                Math.Min(Math.Max(leftStart.Y, leftEnd.Y), Math.Max(rightStart.Y, rightEnd.Y))
                    - Math.Max(Math.Min(leftStart.Y, leftEnd.Y), Math.Min(rightStart.Y, rightEnd.Y)));
        }
        if (Math.Abs(leftStart.Y - leftEnd.Y) <= segmentCoordinateTolerancePx
            && Math.Abs(rightStart.Y - rightEnd.Y) <= segmentCoordinateTolerancePx
            && Math.Abs(leftStart.Y - rightStart.Y) <= segmentCoordinateTolerancePx)
        {
            return Math.Max(0,
                Math.Min(Math.Max(leftStart.X, leftEnd.X), Math.Max(rightStart.X, rightEnd.X))
                    - Math.Max(Math.Min(leftStart.X, leftEnd.X), Math.Min(rightStart.X, rightEnd.X)));
        }
        return 0;
    }

    static bool OrthogonalTouchOnResolvedInterior(Pt start, Pt end, Pt resolvedStart, Pt resolvedEnd)
    {
        var candidateHorizontal = Math.Abs(start.Y - end.Y) <= segmentCoordinateTolerancePx;
        var candidateVertical = Math.Abs(start.X - end.X) <= segmentCoordinateTolerancePx;
        var resolvedHorizontal = Math.Abs(resolvedStart.Y - resolvedEnd.Y) <= segmentCoordinateTolerancePx;
        var resolvedVertical = Math.Abs(resolvedStart.X - resolvedEnd.X) <= segmentCoordinateTolerancePx;
        if (candidateHorizontal && resolvedVertical)
        {
            var x = resolvedStart.X;
            var y = start.Y;
            return x >= Math.Min(start.X, end.X) - segmentCoordinateTolerancePx
                && x <= Math.Max(start.X, end.X) + segmentCoordinateTolerancePx
                && y > Math.Min(resolvedStart.Y, resolvedEnd.Y) + segmentCoordinateTolerancePx
                && y < Math.Max(resolvedStart.Y, resolvedEnd.Y) - segmentCoordinateTolerancePx;
        }
        if (candidateVertical && resolvedHorizontal)
        {
            var x = start.X;
            var y = resolvedStart.Y;
            return y >= Math.Min(start.Y, end.Y) - segmentCoordinateTolerancePx
                && y <= Math.Max(start.Y, end.Y) + segmentCoordinateTolerancePx
                && x > Math.Min(resolvedStart.X, resolvedEnd.X) + segmentCoordinateTolerancePx
                && x < Math.Max(resolvedStart.X, resolvedEnd.X) - segmentCoordinateTolerancePx;
        }
        return false;
    }

    bool RouteConflictsWithResolved(JsonObject conn, List<Pt> points, IEnumerable<RouteEntry> resolvedRoutes)
    {
        foreach (var entry in resolvedRoutes)
        {
            if (RelationshipsShareEndpoint(conn, entry.Conn)
                || !PolylinesBoundsOverlap(points, entry.Points, segmentCoordinateTolerancePx)) continue;
            if (countSharedEndpointCrossings && CrossingPoints(points, entry, 1) != 0) return true;
            for (var left = 0; left < points.Count - 1; left += 1)
            {
                for (var right = 0; right < entry.Points.Count - 1; right += 1)
                {
                    if (!countSharedEndpointCrossings && Geometry.ProperSegmentIntersection(points[left], points[left + 1], entry.Points[right], entry.Points[right + 1]) is not null) return true;
                    if (OrthogonalTouchOnResolvedInterior(points[left], points[left + 1], entry.Points[right], entry.Points[right + 1])) return true;
                    if (CollinearOverlapLength(points[left], points[left + 1], entry.Points[right], entry.Points[right + 1]) >= 8) return true;
                }
            }
        }
        return false;
    }

    bool RouteOverlapsResolved(JsonObject conn, List<Pt> points, IEnumerable<RouteEntry> resolvedRoutes)
    {
        // A common destination does not make two independently labelled routes a
        // bus. Keep their corridors distinct too; explicit routes bypass planning.
        foreach (var entry in resolvedRoutes)
        {
            if (RelationshipsShareEndpoint(conn, entry.Conn)
                && (!distinctAutomaticPorts || HasAuthoredRouteGeometry(entry.Conn) || PinnedLabel(entry.Conn) || PinnedLabel(conn))) continue;
            if (!PolylinesBoundsOverlap(points, entry.Points, segmentCoordinateTolerancePx)) continue;
            for (var left = 0; left < points.Count - 1; left += 1)
                for (var right = 0; right < entry.Points.Count - 1; right += 1)
                    if (CollinearOverlapLength(points[left], points[left + 1], entry.Points[right], entry.Points[right + 1]) >= 8) return true;
        }
        return false;
    }

    static bool CollinearBacktrack(Pt a, Pt b, Pt c)
    {
        var first = (X: b.X - a.X, Y: b.Y - a.Y);
        var second = (X: c.X - b.X, Y: c.Y - b.Y);
        var cross = first.X * second.Y - first.Y * second.X;
        var dot = first.X * second.X + first.Y * second.Y;
        const double backtrackTolerance = 0.0001;
        return Math.Abs(cross) <= backtrackTolerance && dot < -backtrackTolerance;
    }

    static List<List<Pt>> SideAwareBridgeCandidates(Pt start, Pt end, string fromSide, string toSide)
    {
        var startStub = OutwardStub(start, fromSide);
        var endStub = OutwardStub(end, toSide);
        var rawCandidates = new List<List<Pt>>();
        const double minimumBridge = 16;
        var verticalFrom = fromSide is "top" or "bottom";
        var verticalTo = toSide is "top" or "bottom";
        var horizontalFrom = fromSide is "left" or "right";
        var horizontalTo = toSide is "left" or "right";

        // Port spreading can leave parallel-side anchors only a few pixels apart.
        // Route through a bounded outside channel so we keep both endpoint normals
        // without introducing a tiny, noisy connector between the two stubs.
        if (verticalFrom && verticalTo && Math.Abs(start.X - end.X) < minimumBridge)
        {
            foreach (var channelX in new[] { Math.Max(start.X, end.X) + minimumBridge, Math.Min(start.X, end.X) - minimumBridge })
                rawCandidates.Add([startStub, new(channelX, startStub.Y), new(channelX, endStub.Y), endStub]);
        }
        if (horizontalFrom && horizontalTo && Math.Abs(start.Y - end.Y) < minimumBridge)
        {
            foreach (var channelY in new[] { Math.Max(start.Y, end.Y) + minimumBridge, Math.Min(start.Y, end.Y) - minimumBridge })
                rawCandidates.Add([startStub, new(startStub.X, channelY), new(endStub.X, channelY), endStub]);
        }

        rawCandidates.Add([startStub, new(endStub.X, startStub.Y), endStub]);
        rawCandidates.Add([startStub, new(startStub.X, endStub.Y), endStub]);
        var normalized = rawCandidates.Select(candidate => Geometry.NormalizeRoutePoints(Join(start, candidate, end)))
            .Where(points => points.Count >= 2)
            .Where(points => !CollinearBacktrack(points[0], points[1], points.Count > 2 ? points[2] : points[1]))
            .Where(points => !CollinearBacktrack(points.Count > 2 ? points[^3] : points[^2], points[^2], points[^1]))
            .Where(points => Geometry.RouteHonorsEndpointSides(points, fromSide, toSide))
            .ToList();
        Js.Sort(normalized, (a, b) => a.Count - b.Count);
        return normalized.Select(Interior).ToList();
    }

    (Pt Start, Pt End) AlignFacingPorts(JsonObject conn, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, bool fromSpread, bool toSpread) =>
        Geometry.AlignAutomaticFacingPorts(conn, from, to, start, end, fromSide, toSide,
            // `{ from: source.spread, to: target.spread }`: alignAutomaticFacingPorts reads only their truthiness.
            new SpreadPorts { From = fromSpread ? start : null, To = toSpread ? end : null },
            points => RouteClearsEndpointComponents(points, from, to) && RouteClearsComponents(conn, points));

    // A reciprocal pair is repaired jointly after planning, so crossings that
    // involve it are not final yet; keep the established first choice there.
    bool Reciprocal(JsonObject conn)
    {
        if (!reciprocalCache.TryGetValue(conn, out var reciprocal))
            reciprocalCache[conn] = reciprocal = connections.Any(other => other.Str("from") == conn.Str("to") && other.Str("to") == conn.Str("from"));
        return reciprocal;
    }
    bool CrossesSibling(JsonObject conn, List<Pt> points, List<RouteEntry> resolvedRoutes)
    {
        if (Reciprocal(conn)) return false;
        foreach (var entry in resolvedRoutes)
        {
            // routeConflictsWithResolved has already checked every unrelated
            // pair when this router counts drawn crossings.
            if (countSharedEndpointCrossings && !RelationshipsShareEndpoint(conn, entry.Conn)) continue;
            if (!Reciprocal(entry.Conn) && CrossingCount(conn, points, [entry]) != 0) return true;
        }
        return false;
    }

    static List<Pt> ViaPoints(JsonNode via) => via.AsArrayOrEmpty().Select(J.PtOf).ToList();

    List<Pt> RouteVia(JsonObject conn, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, List<RouteEntry> resolvedRoutes, double endpointStubPx = 24)
    {
        if (conn["via"].Truthy()) return ViaPoints(conn["via"]!);
        switch (conn["route"].Truthy() ? conn.Str("route") : "auto")
        {
            case "straight":
                return [];
            case "orthogonal-h":
            {
                var midX = (start.X + end.X) / 2;
                return [new(midX, start.Y), new(midX, end.Y)];
            }
            case "orthogonal-v":
            {
                var midY = (start.Y + end.Y) / 2;
                return [new(start.X, midY), new(end.X, midY)];
            }
            default:
            {
                // A caller may own the corridor for relationships that would otherwise
                // share one channel. Preferred candidates are tried before the shared
                // families, so a declared trunk or lane wins over the generic midpoint;
                // a candidate that violates the endpoint contract or an obstacle is
                // skipped and the historical order below still applies.
                if (preferredCandidates is not null)
                {
                    foreach (var candidate in preferredCandidates(new(conn, from, to, start, end, fromSide, toSide)) ?? [])
                    {
                        var points = Join(start, candidate, end);
                        if (Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                            && RouteClearsEndpointComponents(points, from, to)
                            && RouteClearsComponents(conn, points)
                            && RouteMeetsCompositionFloors(points)
                            && !RouteConflictsWithResolved(conn, points, resolvedRoutes)) return candidate;
                    }
                }

                // Direct line unless the anchors are clearly orthogonal-friendly.
                var deltaX = Math.Abs(start.X - end.X);
                var deltaY = Math.Abs(start.Y - end.Y);
                if (deltaX < 4 || deltaY < 4)
                {
                    var direct = new List<Pt> { start, end };
                    if (Geometry.RouteHonorsEndpointSides(direct, fromSide, toSide)
                        && RouteClearsEndpointComponents(direct, from, to)
                        && RouteClearsComponents(conn, direct)
                        && RouteMeetsCompositionFloors(direct)
                        && !RouteConflictsWithResolved(conn, direct, resolvedRoutes)) return [];
                }

                var rhythmBridge = Geometry.AutomaticPortRhythmBridge(start, end, fromSide, toSide, accept: points =>
                    RouteClearsEndpointComponents(points, from, to)
                    && RouteClearsComponents(conn, points)
                    && RouteMeetsCompositionFloors(points)
                    && !RouteConflictsWithResolved(conn, points, resolvedRoutes)
                    && (!compactFanOutChannels || (!RouteOverlapsResolved(conn, points, resolvedRoutes)
                        && !CrossesSibling(conn, points, resolvedRoutes))));
                if (rhythmBridge is not null) return Interior(rhythmBridge);

                // Automatic port spreading can leave otherwise aligned endpoints only a
                // few pixels apart. A midpoint route would split that tiny difference
                // into two unreadable endpoint stubs, so take a bounded outside channel
                // when both anchors sit on parallel component sides.
                const double minimumStub = 8;
                var fromVerticalSide = start.Y == from.Y || start.Y == from.Y + from.Height;
                var toVerticalSide = end.Y == to.Y || end.Y == to.Y + to.Height;
                if (fromVerticalSide && toVerticalSide && deltaX < minimumStub * 2)
                {
                    foreach (var channelX in new[] { Math.Max(start.X, end.X) + minimumStub * 2, Math.Min(start.X, end.X) - minimumStub * 2 })
                    {
                        var candidate = new List<Pt> { new(channelX, start.Y), new(channelX, end.Y) };
                        var points = Join(start, candidate, end);
                        if (Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                            && RouteClearsComponents(conn, points)
                            && RouteMeetsCompositionFloors(points)
                            && !RouteConflictsWithResolved(conn, points, resolvedRoutes)) return candidate;
                    }
                }

                var fromHorizontalSide = start.X == from.X || start.X == from.X + from.Width;
                var toHorizontalSide = end.X == to.X || end.X == to.X + to.Width;
                if (fromHorizontalSide && toHorizontalSide && deltaY < minimumStub * 2)
                {
                    foreach (var channelY in new[] { Math.Max(start.Y, end.Y) + minimumStub * 2, Math.Min(start.Y, end.Y) - minimumStub * 2 })
                    {
                        var candidate = new List<Pt> { new(start.X, channelY), new(end.X, channelY) };
                        var points = Join(start, candidate, end);
                        if (Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                            && RouteClearsComponents(conn, points)
                            && RouteMeetsCompositionFloors(points)
                            && !RouteConflictsWithResolved(conn, points, resolvedRoutes)) return candidate;
                    }
                }

                var midX = (start.X + end.X) / 2;
                var horizontalFirst = new List<Pt> { new(midX, start.Y), new(midX, end.Y) };
                var midY = (start.Y + end.Y) / 2;
                var verticalFirst = new List<Pt> { new(start.X, midY), new(end.X, midY) };
                var sideSafe = new[] { horizontalFirst, verticalFirst }
                    .Where(candidate => Geometry.RouteHonorsEndpointSides(Join(start, candidate, end), fromSide, toSide)).ToList();
                var sideAware = SideAwareBridgeCandidates(start, end, fromSide, toSide);
                var nearParallelPorts =
                    (fromSide is "top" or "bottom" && toSide is "top" or "bottom" && deltaX < minimumStub * 2)
                    || (fromSide is "left" or "right" && toSide is "left" or "right" && deltaY < minimumStub * 2);
                List<List<Pt>> ordered = nearParallelPorts ? [.. sideAware, .. sideSafe] : [.. sideSafe, .. sideAware];
                var isInferredRowFanOut = compactFanOutChannels && MatchesRowFanOut(conn, fromSide, toSide);
                // null when the route cannot clear the components; otherwise the commit of any sibling labels it relocates.
                Action? ClearsComponentsRelocatingSiblings(List<Pt> points)
                {
                    if (RouteClearsComponents(conn, points)) return () => { };
                    if (!isInferredRowFanOut || labelRectFor is null || !honourReservedLabels) return null;
                    var siblingLabels = reservedLabels.Where(entry =>
                        entry.Conn.Str("from") == conn.Str("from") && !Geometry.HasAuthoredLabelPlacement(entry.Conn)).ToList();
                    if (siblingLabels.Count == 0) return null;
                    var fixedLabels = reservedLabels.Where(entry => !siblingLabels.Any(sibling => ReferenceEquals(sibling, entry))).ToList();
                    if (!RouteClearsComponents(conn, points, 2, fixedLabels)) return null;
                    List<List<Pt>> allRoutes = [.. resolvedRoutes.Select(entry => entry.Points), points];
                    var nextLabels = fixedLabels.ToList();
                    foreach (var sibling in siblingLabels)
                    {
                        var siblingRoute = resolvedRoutes.FirstOrDefault(entry => ReferenceEquals(entry.Conn, sibling.Conn));
                        var rect = siblingRoute is null ? null
                            : labelRectFor(sibling.Conn, siblingRoute.Points, allRoutes, nextLabels.Select(entry => entry.Rect).ToList());
                        if (rect is null) return null;
                        nextLabels.Add(new(sibling.Conn, rect));
                    }
                    return () => reservedLabels = nextLabels;
                }
                List<Pt>? firstFeasible = null;
                Action? commitFirstFeasible = null;
                foreach (var candidate in ordered)
                {
                    var points = Join(start, candidate, end);
                    if (!RouteClearsEndpointComponents(points, from, to)
                        || (!isInferredRowFanOut && !RouteClearsComponents(conn, points))
                        || !RouteMeetsCompositionFloors(points)
                        || RouteConflictsWithResolved(conn, points, resolvedRoutes)
                        || (distinctAutomaticPorts && (RouteOverlapsResolved(conn, points, resolvedRoutes)
                            || CrossesSibling(conn, points, resolvedRoutes)))) continue;
                    var commitSiblings = isInferredRowFanOut ? ClearsComponentsRelocatingSiblings(points) : () => { };
                    if (commitSiblings is null) continue;
                    if (!conn["label"].Truthy() || labelRectFor is null)
                    {
                        commitSiblings();
                        return candidate;
                    }
                    var previousLabels = reservedLabels;
                    commitSiblings();
                    var ownFits = labelRectFor(conn, points,
                        resolvedRoutes.Select(entry => entry.Points).ToList(),
                        reservedLabels.Select(entry => entry.Rect).ToList()) is not null;
                    if (ownFits) return candidate;
                    reservedLabels = previousLabels;
                    if (firstFeasible is null)
                    {
                        firstFeasible = candidate;
                        commitFirstFeasible = commitSiblings;
                    }
                }
                if (firstFeasible is not null)
                {
                    commitFirstFeasible!();
                    return firstFeasible;
                }
                // Siblings fanning out from one side all want the same midpoint
                // channel. Step outward through the corridor to a free parallel
                // channel before searching.
                if (distinctAutomaticPorts)
                {
                    // Every interior channel has the same departure and arrival
                    // direction on its axis. Avoid building an entire family that
                    // cannot satisfy the endpoint sides. Keep the exact check below.
                    List<Pt>? FindChannel(double endMargin, bool relocateSiblings = false)
                    {
                        for (var axis = 0; axis < 2; axis++)
                        {
                            var (a, b) = (Coord(start, axis), Coord(end, axis));
                            var forward = a < b;
                            var (positive, negative) = axis != 0 ? ("bottom", "top") : ("right", "left");
                            var (min, max) = (Math.Min(a, b), Math.Max(a, b));
                            var (low, high) = (min + endMargin, max - endMargin);
                            if (low - min >= 1 && max - high >= 1 && SIDE_ORDER.Contains(fromSide) && SIDE_ORDER.Contains(toSide)
                                && (fromSide != (forward ? positive : negative) || toSide != (forward ? negative : positive))) continue;
                            var mid = axis != 0 ? midY : midX;
                            for (double offset = 16; mid - offset >= low || mid + offset <= high; offset += 16)
                            {
                                foreach (var value in new[] { mid + offset, mid - offset })
                                {
                                    if (value < low || value > high) continue;
                                    var first = WithCoordinate(start, axis, value);
                                    var last = WithCoordinate(end, axis, value);
                                    List<Pt> points = [start, first, last, end];
                                    if (!Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)
                                        || !RouteClearsEndpointComponents(points, from, to)
                                        || !RouteClearsComponents(conn, points, 2, relocateSiblings ? [] : reservedLabels)
                                        || !RouteMeetsCompositionFloors(points)
                                        || RouteConflictsWithResolved(conn, points, resolvedRoutes)
                                        || RouteOverlapsResolved(conn, points, resolvedRoutes)
                                        || CrossesSibling(conn, points, resolvedRoutes)) continue;
                                    if (relocateSiblings)
                                    {
                                        if (ClearsComponentsRelocatingSiblings(points) is not { } commit) continue;
                                        commit();
                                    }
                                    return [first, last];
                                }
                            }
                        }
                        return null;
                    }
                    var ordinary = FindChannel(24);
                    if (ordinary is not null) return ordinary;
                    var compactMargin = Math.Max(Math.Max(interiorSegmentPx, microSegmentPx), minimumTerminalSegmentPx);
                    if (isInferredRowFanOut && compactMargin < 24)
                    {
                        var compact = FindChannel(compactMargin) ?? FindChannel(compactMargin, true);
                        if (compact is not null) return compact;
                    }
                }

                // Two-bend doglegs are deliberately cheap, but a real architecture can
                // place adjacent components on both of those corridors. Search a
                // bounded obstacle grid before falling back to a route that the Clean
                // Flow gate already knows violates the inferred endpoint directions.
                // This keeps ordinary multi-bend avoidance renderer-owned instead of
                // forcing the author to hand-place via points.
                // Alternative endpoint pairs are cheap probes, not another grid-search
                // budget. A legal short bridge often beats the first grid detour.
                List<Pt> Fallback() => sideSafe.Count > 0 ? sideSafe[0] : sideAware.Count > 0 ? sideAware[0] : horizontalFirst;
                if (!allowGridSearch) return Fallback();
                if (gridSearchCount >= maximumGridSearchCount) return Fallback();
                // First-draft architecture graphs are not always planar at their
                // authored node positions. The renderer gives automatic crossings a
                // visible halo, so the grid owns opaque-node avoidance and rejects
                // ambiguous shared corridors without forcing the model to hand-route
                // a sprawling perimeter detour. Cheap candidates above still prefer a
                // genuinely crossing-free path whenever one is available.
                foreach (var (strict, avoidedSegments, gap, obstacles) in GridSearches(conn, start, end, resolvedRoutes))
                {
                    if (obstacles.Count > gridObstacleLimit) continue;
                    if (gridSearchCount >= maximumGridSearchCount) return Fallback();
                    gridSearchCount += 1;
                    var searched = RouteQuality.ShortestOrthogonalGridRoute(start, end, [start, end],
                        obstacles.Select(obstacle => obstacle.Rect), fromSide, toSide,
                        new GridRouteOptions(Clearance: 2, MaximumObstacleCount: gridObstacleLimit, EndpointStubPx: endpointStubPx,
                            MaximumGridNodes: gridNodeLimit, AvoidedSegments: avoidedSegments, AllowAvoidedCrossings: !strict,
                            MinimumAvoidedOverlapPx: 8, RouteSeparationPx: 8, MinimumSegmentPx: interiorSegmentPx,
                            BorderSegments: frameBorders, BendPenaltyPx: gridBendPenaltyPx));
                    if (searched is not null
                        && RouteClearsEndpointComponents(searched.Points, from, to)
                        && RouteClearsComponents(conn, searched.Points)
                        && (!strict || !RouteConflictsWithResolved(conn, searched.Points, resolvedRoutes))
                        && !RouteOverlapsResolved(conn, searched.Points, resolvedRoutes)
                        && RouteMeetsCompositionFloors(searched.Points) && SpacedRouteIsClean(searched.Points, gap)) return Interior(searched.Points);
                }

                // Both bounded doglegs are blocked. Keep the best endpoint-safe route
                // when one exists so the universal Clean Flow gate reports the actual
                // obstacle; otherwise preserve the historical deterministic fallback
                // and let the endpoint-direction gate explain the side mismatch.
                return Fallback();
            }
        }
    }

    Sides? RowFanOutSides(Box from, Box to)
    {
        if (!preferReadableRoutes) return null;
        string? VerticalSides(Box node, Box other)
        {
            var below = other.Y >= node.Y + node.Height;
            if (!below && other.Y + other.Height > node.Y) return null;
            if (Geometry.DefaultFromSide(node, other) is "top" or "bottom") return null;
            var neighbours = neighbourRects.Get(node.Id) ?? [];
            var rowSibling = neighbours.Any(sibling => !ReferenceEquals(sibling, other)
                && Math.Abs(sibling.Cy - other.Cy) < 1
                && Geometry.DefaultFromSide(node, sibling) == (below ? "bottom" : "top"));
            // Only when a node of that row blocks a sideways route to one of the
            // neighbours on this side; otherwise side exits stay clear and keep the
            // vertical side free. Decide per side so a row never mixes both styles.
            bool Blocked(Box targetBox)
            {
                var (gapStart, gapEnd) = targetBox.Cx < node.Cx
                    ? (targetBox.X + targetBox.Width, node.X) : (node.X + node.Width, targetBox.X);
                return components.Values.Any(rect => !ReferenceEquals(rect, node) && !ReferenceEquals(rect, targetBox)
                    && rect.Y < targetBox.Y + targetBox.Height && rect.Y + rect.Height > targetBox.Y
                    && rect.X < gapEnd && rect.X + rect.Width > gapStart);
            }
            var sameSide = neighbours.Where(sibling => Math.Abs(sibling.Cy - other.Cy) < 1
                && Geometry.DefaultFromSide(node, sibling) == Geometry.DefaultFromSide(node, other)).ToList();
            return rowSibling && sameSide.Any(Blocked) ? (below ? "bottom" : "top") : null;
        }
        static string Opposite(string side) => side == "top" ? "bottom" : "top";
        var fromSide = VerticalSides(from, to);
        if (fromSide is not null) return new(fromSide, Opposite(fromSide));
        var toSide = VerticalSides(to, from);
        return toSide is not null ? new(Opposite(toSide), toSide) : null;
    }

    static double MarkerSpacing(JsonObject left, JsonObject right) => 3.5 * (RouteStrokeWidth(left) + RouteStrokeWidth(right));
    double PortSpacing(JsonObject left, JsonObject right) => minimumPortSpacing is not 0 and not double.NaN
        ? minimumPortSpacing : Math.Max(readablePorts ? READABLE_PORT_GAP : 14, MarkerSpacing(left, right) + 3.5);
    bool ReserveAutomaticPorts => distinctAutomaticPorts || minimumPortSpacing > 0;

    string? FreeLoopSide(JsonObject conn)
    {
        if (!preferReadableRoutes || !repairAutomaticPorts || conn.Str("from") != conn.Str("to")
            || conn["fromSide"].Truthy() || conn["toSide"].Truthy() || HasAuthoredRouteGeometry(conn) || Geometry.HasAuthoredLabelPlacement(conn)) return null;
        var box = Component(conn.Str("from"))!;
        var occupied = new JsSet<string>();
        foreach (var (other, field, sideField) in incidentEndpoints.Get(box.Id) ?? [])
        {
            if (other.Str("from") == other.Str("to")) continue;
            var from = Component(other.Str("from"))!;
            var to = Component(other.Str("to"))!;
            occupied.Add(Geometry.ChosenSide(other.Str(sideField), field == "from" ? Geometry.DefaultFromSide(from, to) : Geometry.DefaultToSide(from, to)));
        }
        if (!occupied.Has("top")) return null;
        return new[] { "right", "left", "bottom" }.FirstOrDefault(side =>
        {
            if (occupied.Has(side)) return false;
            var axis = side != "bottom" ? 1 : 0;
            var (low, high) = PortLaneLimits(box, axis);
            if (high - low < 24) return false;
            var (x, y) = OutwardStub(Geometry.Anchor(box, side), side, 24);
            var loopBar = axis != 0 ? new Rect(x, low, 0, high - low) : new Rect(low, y, high - low, 0);
            return components.Values.All(other => ReferenceEquals(other, box) || !Geometry.RectsOverlap(loopBar, other, 8));
        });
    }

    bool MatchesRowFanOut(JsonObject conn, string fromSide, string toSide)
    {
        var sides = RowFanOutSides(Component(conn.Str("from"))!, Component(conn.Str("to"))!);
        return sides?.FromSide == fromSide && sides?.ToSide == toSide;
    }

    string? FanOutSide(JsonObject conn, string endpoint)
    {
        var from = Component(conn.Str("from"));
        var to = Component(conn.Str("to"));
        var fanOut = from is null || to is null ? null : RowFanOutSides(from, to);
        return endpoint == "source" ? fanOut?.FromSide : fanOut?.ToSide;
    }
    // A caller may own the endpoint side of a relationship; whatever it leaves
    // unresolved keeps architecture's row fan-out inference.
    string? InferredSide(JsonObject conn, string endpoint)
    {
        if (reservedSides?.Get(conn) is { } reservation) return endpoint == "source" ? reservation.FromSide : reservation.ToSide;
        if (sideFor?.Invoke(conn, endpoint) is { Length: > 0 } side) return side;
        if (moveLoopsFromSpine && FreeLoopSide(conn) is { Length: > 0 } loopSide) return loopSide;
        return FanOutSide(conn, endpoint);
    }

    Sides InferredConnectionSides(JsonObject conn)
    {
        // A custom side resolver can depend on the caller's current plan.
        if (sideFor is null && inferredByConnection.TryGetValue(conn, out var cached)) return cached;
        var from = Component(conn.Str("from"))!;
        var to = Component(conn.Str("to"))!;
        var fromInferred = InferredSide(conn, "source");
        var toInferred = InferredSide(conn, "target");
        var sides = new Sides(
            Geometry.ChosenSide(conn.Str("fromSide"), !string.IsNullOrEmpty(fromInferred) ? fromInferred : Geometry.DefaultFromSide(from, to)),
            Geometry.ChosenSide(conn.Str("toSide"), !string.IsNullOrEmpty(toInferred) ? toInferred : Geometry.DefaultToSide(from, to)));
        if (sideFor is null) inferredByConnection[conn] = sides;
        return sides;
    }

    public Sides ConnectionSides(JsonObject conn)
    {
        if (!routesPlanned && !routesPlanning) PlanRoutes();
        return selectedSides.Get(conn) ?? InferredConnectionSides(conn);
    }

    // The same side inference without the planning pass. A caller that must group
    // relationships before any route exists (the erd renderer assigns a shared
    // trunk per fan-in) reads its sides here: connectionSides() plans routes, and
    // planning asks the grouping what the trunks are.
    public Sides InferredSides(JsonObject conn) => InferredConnectionSides(conn);

    public string ConnectionEndpointSide(JsonObject conn, string endpoint)
    {
        var field = endpoint == "source" ? "fromSide" : "toSide";
        if (AuthoredSide(conn, field)) return conn.Str(field)!;
        return ConnectionSides(conn).Of(field);
    }

    List<OccupiedLane> OccupiedPortLanes(JsonObject conn, Box rect, string side, bool includePinned = false)
    {
        var axis = side is "left" or "right" ? 1 : 0;
        var occupied = new List<OccupiedLane>();
        foreach (var (other, field, sideField) in incidentEndpoints.Get(rect.Id) ?? [])
        {
            if (ReferenceEquals(other, conn)
                || (!includePinned && (minimumPortSpacing is 0 or double.NaN) && (HasAuthoredRouteGeometry(other) || PinnedLabel(other)))) continue;
            var routed = pathCache.Get(other);
            var sides = selectedSides.Get(other) ?? InferredConnectionSides(other);
            if (sides.Of(sideField) != side) continue;
            var point = routed is not null
                ? (field == "from" ? routed.Points[0] : routed.Points[^1])
                : PortOf(automaticPorts.Get(other), field) ?? Geometry.Anchor(rect, side);
            occupied.Add(new(Coord(point, axis), PortSpacing(conn, other)));
        }
        return occupied;
    }

    static Pt? PortOf(SpreadPorts? ports, string endpoint) => ports is null ? null : endpoint == "from" ? ports.From : ports.To;

    List<EndpointChoice>? ContiguousLoopPorts(Box rect, string side, List<OccupiedLane> occupied, double minimumSpan = 24)
    {
        var axis = side is "left" or "right" ? 1 : 0;
        var (low, high) = PortLaneLimits(rect, axis);
        var preferred = Geometry.Anchor(rect, side);
        var intervals = new List<(double A, double B)>();
        var start = low;
        Js.Sort(occupied, (a, b) => (a.Value - a.Spacing) - (b.Value - b.Spacing));
        foreach (var (value, spacing) in occupied)
        {
            var end = Math.Min(high, value - spacing);
            if (end - start >= minimumSpan - portSlotTolerancePx) intervals.Add((start, end));
            start = Math.Max(start, value + spacing);
        }
        if (high - start >= minimumSpan - portSlotTolerancePx) intervals.Add((start, high));
        double Distance((double A, double B) interval) =>
            Math.Max(Math.Max(interval.A - Coord(preferred, axis), Coord(preferred, axis) - interval.B), 0);
        Js.Sort(intervals, (a, b) => Distance(a) - Distance(b));
        if (intervals.Count == 0) return null;
        var (first, last) = intervals[0];
        var span = Math.Min(last - first, 80);
        var lane = Math.Max(first, Math.Min(last - span, Coord(preferred, axis) - span / 2));
        return [new(WithCoordinate(preferred, axis, lane), true), new(WithCoordinate(preferred, axis, lane + span), true)];
    }

    // Reserve slots on the final side as well as on the initially spread side.
    EndpointChoice AutomaticEndpoint(JsonObject conn, string endpoint, Box rect, string side, string inferredSide, Pt? loopSource = null,
        bool findAlternates = false)
    {
        var initial = side == inferredSide ? PortOf(automaticPorts.Get(conn), endpoint) : null;
        var preferred = initial ?? Geometry.Anchor(rect, side);
        if (HasAuthoredRouteGeometry(conn) || PinnedLabel(conn)) return new(preferred, initial is not null);
        var axis = side is "left" or "right" ? 1 : 0;
        var occupied = OccupiedPortLanes(conn, rect, side);
        if (loopSource is { } loop) occupied.Insert(0, new(Coord(loop, axis), 24));
        if (occupied.Count == 0 && !findAlternates) return new(preferred, initial is not null);
        // On an alternate side, equally close slots should approach the other
        // node rather than pass its neighbours just because a coordinate is lower.
        // Keep the established spread order on the inferred side unchanged.
        var counterpart = Component(endpoint == "from" ? conn.Str("to") : conn.Str("from"))!;
        var preferredValue = Coord(preferred, axis);
        var toward = side == inferredSide ? preferredValue : (axis == 1 ? counterpart.Cy : counterpart.Cx);
        var origin = axis != 0 ? rect.Y : rect.X;
        var size = axis != 0 ? rect.Height : rect.Width;
        var inset = Math.Min(AUTOMATIC_PORT_CORNER_GUTTER, size / 2);
        var candidates = new List<double> { preferredValue };
        foreach (var (value, spacing) in occupied) { candidates.Add(value - spacing); candidates.Add(value + spacing); }
        if (findAlternates) { candidates.Add(origin + inset); candidates.Add(origin + size - inset); }
        Js.Sort(candidates, (a, b) => FirstNonZero(
            Math.Abs(a - preferredValue) - Math.Abs(b - preferredValue),
            Math.Abs(a - toward) - Math.Abs(b - toward),
            a - b));
        var alternates = new List<Pt>();
        foreach (var value in candidates)
        {
            var point = WithCoordinate(preferred, axis, value);
            if (Geometry.PortHasCornerClearance(rect, side, point)
                && occupied.All(other => Math.Abs(value - other.Value) >= other.Spacing - portSlotTolerancePx))
            {
                if (!findAlternates) return new(point, true);
                alternates.Add(point);
            }
        }
        if (findAlternates) return new(preferred, true, Alternates: alternates);
        return new(preferred, true, true);
    }

    ConnGeometry ConnectionGeometry(JsonObject conn, Sides? sides = null, SweepEndpoints? endpoints = null)
    {
        if (sides is CandidateSides { Geometry: { } measured }) return measured;
        var from = Component(conn.Str("from"))!;
        var to = Component(conn.Str("to"))!;
        var inferred = InferredConnectionSides(conn);
        var fromSide = (sides ?? inferred).FromSide;
        var toSide = (sides ?? inferred).ToSide;
        var legacyPorts = fromSide == inferred.FromSide && toSide == inferred.ToSide ? automaticPorts.Get(conn) : null;
        var source = ReserveAutomaticPorts
            ? endpoints?.From.GetValueOrDefault(fromSide) ?? AutomaticEndpoint(conn, "from", from, fromSide, inferred.FromSide)
            : new EndpointChoice(legacyPorts?.From ?? Geometry.Anchor(from, fromSide), legacyPorts?.From is not null);
        Pt? loopSource = repairAutomaticPorts && ReferenceEquals(from, to) && fromSide == toSide ? source.Point : null;
        var target = ReserveAutomaticPorts
            ? endpoints?.To.GetValueOrDefault(toSide) ?? AutomaticEndpoint(conn, "to", to, toSide, inferred.ToSide, loopSource)
            : new EndpointChoice(legacyPorts?.To ?? Geometry.Anchor(to, toSide), legacyPorts?.To is not null);
        if (endpoints is not null) (endpoints.From[fromSide], endpoints.To[toSide]) = (source, target);
        if (loopSource is not null && target.Crowded)
        {
            foreach (var point in AutomaticEndpoint(conn, "from", from, fromSide, inferred.FromSide, null, true).Alternates ?? [])
            {
                var options = AutomaticEndpoint(conn, "to", to, toSide, inferred.ToSide, point, true);
                if (options.Alternates is not { Count: > 0 } alternates) continue;
                source = new(point, true);
                target = new(alternates[0], true);
                break;
            }
        }
        if (loopSource is not null && !HasAuthoredRouteGeometry(conn) && !PinnedLabel(conn))
        {
            var axis = fromSide is "left" or "right" ? 1 : 0;
            var occupied = OccupiedPortLanes(conn, from, fromSide, true);
            var low = Math.Min(Coord(source.Point, axis), Coord(target.Point, axis));
            var high = Math.Max(Coord(source.Point, axis), Coord(target.Point, axis));
            if (target.Crowded || occupied.Any(lane => lane.Value > low && lane.Value < high))
            {
                if (ContiguousLoopPorts(from, fromSide, occupied) is { } contiguous) (source, target) = (contiguous[0], contiguous[1]);
            }
        }
        var preserveFanOutOrder = compactFanOutChannels && source.Spread && MatchesRowFanOut(conn, fromSide, toSide);
        var (start, end) = preserveFanOutOrder
            ? (source.Point, target.Point)
            : AlignFacingPorts(conn, from, to, source.Point, target.Point, fromSide, toSide, source.Spread, target.Spread);
        return new(from, to, start, end, fromSide, toSide, source.Crowded || target.Crowded);
    }

    RoutedPath RoutedForGeometry(JsonObject conn, List<RouteEntry> resolvedRoutes, ConnGeometry geometry, double endpointStubPx = 24)
    {
        var (from, to, start, end, fromSide, toSide, _) = geometry;
        var authoredPoints = Join(start, RouteVia(conn, from, to, start, end, fromSide, toSide, resolvedRoutes, endpointStubPx), end);
        // Explicit waypoints are author-owned geometry. Keep even a collinear
        // waypoint: it can intentionally split a route at a semantic touch point,
        // and preserving it is part of the backwards-compatible authoring contract.
        // Automatic routes remain normalized so the renderer does not emit noisy
        // duplicate turns or zero-length segments.
        var points = HasAuthoredRouteGeometry(conn) ? authoredPoints : Geometry.NormalizeRoutePoints(authoredPoints);
        return new("", points);
    }

    RoutedPath CachePath(JsonObject conn, RoutedPath routed, Sides sides)
    {
        if (routed.D.Length == 0) routed = routed with { D = RoundedRoute(routed.Points) };
        pathCache.Set(conn, routed);
        selectedSides.Set(conn, new(sides.FromSide, sides.ToSide));
        return routed;
    }

    List<Sides> CandidateSidePairs(JsonObject conn)
    {
        var inferred = InferredConnectionSides(conn);
        if (reservedSides?.Has(conn) == true) return [new CandidateSides(inferred.FromSide, inferred.ToSide, 0)];
        var authoredFrom = AuthoredSide(conn, "fromSide") ? conn.Str("fromSide") : null;
        var authoredTo = AuthoredSide(conn, "toSide") ? conn.Str("toSide") : null;
        List<string> fromOptions = authoredFrom is not null ? [authoredFrom] : [inferred.FromSide, .. SIDE_ORDER.Where(side => side != inferred.FromSide)];
        List<string> toOptions = authoredTo is not null ? [authoredTo] : [inferred.ToSide, .. SIDE_ORDER.Where(side => side != inferred.ToSide)];
        // A side sweep commits its winner only after comparing all pairs.
        // Compact fan-out can relocate provisional labels mid-sweep, and
        // custom hooks can consult caller state. Recompute those trials.
        var endpoints = ReserveAutomaticPorts && conn.Str("from") != conn.Str("to") && sideFor is null ? new SweepEndpoints([], []) : null;
        var reusable = !compactFanOutChannels && sideFor is null && preferredCandidates is null;
        var pairs = new List<CandidateSides>();
        foreach (var fromSide in fromOptions)
        {
            foreach (var toSide in toOptions)
            {
                var pair = new CandidateSides(fromSide, toSide, (fromSide != inferred.FromSide ? 1 : 0) + (toSide != inferred.ToSide ? 1 : 0));
                if (pair.Deviations != 0)
                {
                    var geometry = ConnectionGeometry(conn, pair, endpoints);
                    pair = pair with
                    {
                        Distance = Math.Abs(geometry.End.X - geometry.Start.X) + Math.Abs(geometry.End.Y - geometry.Start.Y),
                        Geometry = reusable ? geometry : null,
                    };
                }
                pairs.Add(pair);
            }
        }
        Js.Sort(pairs, (a, b) => FirstNonZero(a.Deviations - b.Deviations, a.Distance - b.Distance));
        return [.. pairs];
    }

    bool RouteIsClear(JsonObject conn, List<Pt> points, ConnGeometry geometry, IEnumerable<RouteEntry> resolvedRoutes, List<ReservedLabel>? labels = null,
        IEnumerable<Box>? obstacles = null) =>
        !geometry.Crowded && points.Count >= 2
        && Geometry.RouteHonorsEndpointSides(points, geometry.FromSide, geometry.ToSide)
        && RouteClearsEndpointComponents(points, geometry.From, geometry.To)
        && RouteClearsComponents(conn, points, 2, labels, obstacles)
        && RouteMeetsCompositionFloors(points)
        && !RouteOverlapsResolved(conn, points, resolvedRoutes);

    CrossingPath CrossingPath(List<Pt> points) =>
        crossingPaths.GetValue(points, key => RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(key, cornerRadius, cornerClamp, cornerApproach)));

    bool RoundedPathClearsComponents(JsonObject conn, List<Pt> points)
    {
        var path = CrossingPath(points);
        var clearance = Math.Max(2, RouteStrokeWidth(conn) / 2);
        foreach (var box in components.Values)
            if (box.Id != conn.Str("from") && box.Id != conn.Str("to") && RouteCrossings.DrawnPathViolatesClearance(path, box, clearance)) return false;
        return true;
    }

    // cachedPolylinesBounds: null for a path with a non-finite coordinate.
    PolylineBounds? BoundsOf(List<Pt> points) => polylineBounds.GetValue(points, static key =>
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity, minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        foreach (var (x, y) in key)
        {
            if (!double.IsFinite(x) || !double.IsFinite(y)) return null;
            (minX, maxX, minY, maxY) = (Math.Min(minX, x), Math.Max(maxX, x), Math.Min(minY, y), Math.Max(maxY, y));
        }
        return new(minX, maxX, minY, maxY);
    });

    bool PolylinesBoundsOverlap(List<Pt> left, List<Pt> right, double tolerance = 1e-6) =>
        BoundsOf(left) is not { } a || BoundsOf(right) is not { } b
        // Keep the exact 1e-6 margin of the overlap test in RouteCrossings, so
        // tangent or nearly-touching rounded paths are never skipped.
        || (a.MinX <= b.MaxX + tolerance && b.MinX <= a.MaxX + tolerance && a.MinY <= b.MaxY + tolerance && b.MinY <= a.MaxY + tolerance);

    int CrossingPoints(List<Pt> points, RouteEntry other, double limit = double.PositiveInfinity)
    {
        if (points.Count < 2 || other.Points.Count < 2 || !PolylinesBoundsOverlap(points, other.Points)) return 0;
        if (countSharedEndpointCrossings)
            return RouteCrossings.VisibleCrossings(CrossingPath(points), CrossingPath(other.Points), limit).Count;
        var count = 0;
        for (var index = 1; index < points.Count; index += 1)
            for (var otherIndex = 1; otherIndex < other.Points.Count; otherIndex += 1)
                if (Geometry.ProperSegmentIntersection(points[index - 1], points[index], other.Points[otherIndex - 1], other.Points[otherIndex]) is not null
                    && ++count >= limit) return count;
        return count;
    }

    int CrossingCount(JsonObject conn, List<Pt> points, IEnumerable<RouteEntry> resolvedRoutes)
    {
        var count = 0;
        foreach (var other in resolvedRoutes)
        {
            if (!countSharedEndpointCrossings && RelationshipsShareEndpoint(conn, other.Conn)
                && (!distinctAutomaticPorts || HasAuthoredRouteGeometry(other.Conn) || PinnedLabel(other.Conn) || PinnedLabel(conn))) continue;
            count += CrossingPoints(points, other, 1);
        }
        return count;
    }

    double ReadabilityCost(JsonObject conn, List<Pt> points, List<RouteEntry> resolvedRoutes, double bestCost = double.PositiveInfinity)
    {
        // Keep the established cost for approaching a shared endpoint with a
        // pinned label. Pricing the X here can leave two arrows on the same
        // track. The crossing report and acceptance guards still see it.
        var costPeers = countSharedEndpointCrossings && resolvedRoutes.Any(entry => PinnedLabel(entry.Conn))
            ? resolvedRoutes.Where(entry => !((PinnedLabel(conn) || PinnedLabel(entry.Conn)) && RelationshipsShareEndpoint(conn, entry.Conn))).ToList()
            : resolvedRoutes;
        // A crossover is a reading cost even with a halo. Keep it finite: avoiding
        // one crossing must not justify an arbitrarily long perimeter excursion.
        const double bendCostPx = 48;
        const double crossingCostPx = 160;
        var cost = RouteLength(points) + Math.Max(0, points.Count - 2) * bendCostPx;
        // Crossing penalties are nonnegative and callers only accept strict gains.
        if (cost >= bestCost) return cost;
        return cost + CrossingCount(conn, points, costPeers) * crossingCostPx;
    }

    RoutedPath ComputePath(JsonObject conn, List<RouteEntry> resolvedRoutes)
    {
        if (HasAuthoredRouteGeometry(conn))
        {
            var sides = InferredConnectionSides(conn);
            return CachePath(conn, RoutedForGeometry(conn, resolvedRoutes, ConnectionGeometry(conn, sides)), sides);
        }

        RouteChoice? firstFallback = null;
        RouteChoice? ClearRoute(double endpointStubPx = 24)
        {
            // The inferred pair is the unique zero-deviation choice. On an
            // ordinary pass it cannot relocate labels, so defer sorting the
            // remaining pairs until this first choice actually fails.
            var tryFirst = !compactFanOutChannels && sideFor is null && preferredCandidates is null;
            var pairs = tryFirst ? [InferredConnectionSides(conn)] : CandidateSidePairs(conn);
            for (var index = 0; index < pairs.Count; index++)
            {
                var sides = pairs[index];
                var geometry = ConnectionGeometry(conn, sides);
                // This pair cannot pass the port-spacing check. Keep the original
                // fallback, but save the shared grid budget for viable ports.
                if (!(repairAutomaticPorts && firstFallback is not null && geometry.Crowded))
                {
                    var routed = RoutedForGeometry(conn, resolvedRoutes, geometry, endpointStubPx);
                    firstFallback ??= new(routed, sides);
                    if (RouteIsClear(conn, routed.Points, geometry, resolvedRoutes)) return new(routed, sides);
                }
                if (tryFirst && index == 0) pairs = CandidateSidePairs(conn);
            }
            return null;
        }
        // Reserved labels are a preference, not an obstacle. A route that has no
        // corridor around them, or that would have to detour far around them,
        // takes the plain route instead and the label placement pass moves the
        // label; only a modest extra length is worth keeping a label in place.
        honourReservedLabels = true;
        var chosen = ClearRoute();
        if (reservedLabels.Count > 0)
        {
            honourReservedLabels = false;
            if (chosen is null) chosen = ClearRoute();
            else
            {
                var points = chosen.Routed.Points;
                var direct = Math.Abs(points[^1].X - points[0].X) + Math.Abs(points[^1].Y - points[0].Y);
                const double labelDetourRatio = 1.25;
                const double labelDetourAllowancePx = 64;
                if (RouteLength(points) > direct * labelDetourRatio + labelDetourAllowancePx)
                {
                    var plain = ClearRoute();
                    if (plain is not null && RouteLength(plain.Routed.Points) * labelDetourRatio + labelDetourAllowancePx < RouteLength(points))
                        chosen = plain;
                }
            }
            honourReservedLabels = true;
        }
        // A default grid stub can land on an occupied track and strand the
        // endpoint even when a shorter or longer departure reaches the corridor.
        // Retry only after every ordinary alternative has failed.
        if (chosen is null && repairAutomaticPorts)
        {
            honourReservedLabels = false;
            foreach (var stub in new double[] { 16, 32 })
            {
                if (gridSearchCount >= maximumGridSearchCount) break;
                chosen = ClearRoute(stub);
                if (chosen is not null) break;
            }
            honourReservedLabels = true;
        }
        if (chosen is not null) return CachePath(conn, chosen.Routed, chosen.Sides);
        return CachePath(conn, firstFallback!.Routed, firstFallback.Sides);
    }

    void PlanRoutes()
    {
        if (routesPlanned || routesPlanning) return;
        routesPlanning = true;
        var indexed = connections.Select((conn, index) => (Conn: conn, Index: index))
            .Where(item => components.Has(item.Conn.Str("from") ?? "") && components.Has(item.Conn.Str("to") ?? "")).ToList();
        var explicitRoutes = indexed.Where(item => HasAuthoredRouteGeometry(item.Conn)).ToList();
        var automatic = indexed.Where(item => !HasAuthoredRouteGeometry(item.Conn)).ToList();
        Js.Sort(automatic, (left, right) =>
        {
            var leftFrom = Component(left.Conn.Str("from"))!;
            var leftTo = Component(left.Conn.Str("to"))!;
            var rightFrom = Component(right.Conn.Str("from"))!;
            var rightTo = Component(right.Conn.Str("to"))!;
            var leftDistance = Math.Abs(leftTo.Cx - leftFrom.Cx) + Math.Abs(leftTo.Cy - leftFrom.Cy);
            var rightDistance = Math.Abs(rightTo.Cx - rightFrom.Cx) + Math.Abs(rightTo.Cy - rightFrom.Cy);
            return FirstNonZero(leftDistance - rightDistance, left.Index - right.Index);
        });
        var resolvedRoutes = new List<RouteEntry>();
        reservedLabels = [];
        foreach (var (conn, _) in explicitRoutes.Concat(automatic))
        {
            var routed = ComputePath(conn, resolvedRoutes);
            resolvedRoutes.Add(new(conn, routed.Points));
            var rect = labelRectFor?.Invoke(conn, routed.Points,
                resolvedRoutes.Select(entry => entry.Points).ToList(),
                reservedLabels.Select(entry => entry.Rect).ToList());
            if (rect is not null) reservedLabels.Add(new(conn, rect));
        }
        if (preferReadableRoutes) ImproveReadability(resolvedRoutes);
        routesPlanning = false;
        routesPlanned = true;
    }

    public RoutedPath PathFor(JsonObject conn) => pathOverride is not null ? pathOverride(conn) : PlannedPath(conn);

    // The router's own pathFor; the router's methods call this one, never an override.
    RoutedPath PlannedPath(JsonObject conn)
    {
        PlanRoutes();
        if (pathCache.Has(conn)) return pathCache.Get(conn)!;
        return ComputePath(conn, []);
    }

    // `{ ...router, pathFor }` (route-refinement:308): the same router with pathFor replaced. The spread copies the closures,
    // which share one closure state; the copy shares the maps and lists, and is only read after planning, so its scalar
    // state never diverges from this router's.
    Func<JsonObject, RoutedPath>? pathOverride;
    public Router WithPathFor(Func<JsonObject, RoutedPath> pathFor)
    {
        var copy = (Router)MemberwiseClone();
        copy.pathOverride = pathFor;
        return copy;
    }

    // `[...pathCache].map(([conn, routed]) => ({ conn, ...routed }))`: new entries on every call.
    List<RouteEntry> RoutedEntries()
    {
        PlanRoutes();
        return pathCache.Entries.Select(entry => new RouteEntry(entry.Key, entry.Value.Points)).ToList();
    }

    // The router API the automatic-layout passes call (routing.mjs:1338-1447; repairMaskedApproach is in RoutingFinished.cs).
    // routingMetrics has no caller: left out.
    public List<(JsonObject Conn, JsonObject Other)> CrossingPairs()
    {
        var entries = RoutedEntries();
        var pairs = new List<(JsonObject Conn, JsonObject Other)>();
        for (var index = 0; index < entries.Count; index++)
            for (var other = index + 1; other < entries.Count; other++)
                if (CrossingCount(entries[index].Conn, entries[index].Points, [entries[other]]) != 0) pairs.Add((entries[index].Conn, entries[other].Conn));
        return pairs;
    }

    public List<LoopSpineConflict> LoopSpineConflicts()
    {
        var entries = RoutedEntries();
        var byConnection = new JsMap<JsonObject, RouteEntry>();
        foreach (var entry in entries) byConnection.Set(entry.Conn, entry);
        var conflicts = new List<LoopSpineConflict>();
        foreach (var loop in entries)
        {
            if (FreeLoopSide(loop.Conn) is not { Length: > 0 }) continue;
            var sides = selectedSides.Get(loop.Conn)!;
            foreach (var (conn, field, sideField) in incidentEndpoints.Get(loop.Conn.Str("from")!) ?? [])
            {
                if (conn.Str("from") == conn.Str("to") || HasAuthoredRouteGeometry(conn) || Geometry.HasAuthoredLabelPlacement(conn)) continue;
                var endpoint = field == "from" ? "source" : "target";
                if (InferredConnectionSides(conn).Of(sideField) != "top") continue;
                var route = byConnection.Get(conn)!;
                if (CrossingPoints(loop.Points, route, 1) != 0
                    || ((sides.FromSide == "top" || sides.ToSide == "top")
                        && selectedSides.Get(conn)!.Of(sideField) != "top" && route.Points.Count > 2))
                    conflicts.Add(new(conn, endpoint, loop.Conn));
            }
        }
        return conflicts;
    }

    // `planIsClear([right, bottom], { checkProvisionalLabels, checkRoundedComponents })`.
    public bool PlanIsClear(double[] viewBox, bool checkProvisionalLabels = true, bool checkRoundedComponents = false)
    {
        var entries = RoutedEntries();
        var labels = checkProvisionalLabels ? reservedLabels : new List<ReservedLabel>();
        const double boundsTolerancePx = 0.0001;
        var (right, bottom) = (viewBox[0], viewBox[1]);
        bool Fits(Pt point) => point.X >= 0 && point.Y >= 0 && point.X <= right + boundsTolerancePx && point.Y <= bottom + boundsTolerancePx;
        return entries.All(entry =>
        {
            var (conn, points) = (entry.Conn, entry.Points);
            var sides = selectedSides.Get(conn)!;
            var geometry = new ConnGeometry(Component(conn.Str("from"))!, Component(conn.Str("to"))!, default, default, sides.FromSide, sides.ToSide);
            var others = entries.Where(other => !ReferenceEquals(other, entry)).ToList();
            if (!points.All(Fits) || !RouteIsClear(conn, points, geometry, others, labels)) return false;
            if (checkRoundedComponents && !RoundedPathClearsComponents(conn, points)) return false;
            if (!checkProvisionalLabels || !conn["label"].Truthy()) return true;
            var rect = reservedLabels.FirstOrDefault(label => ReferenceEquals(label.Conn, conn))?.Rect;
            return rect is not null && Fits(new(rect.X, rect.Y)) && Fits(new(rect.X + rect.Width, rect.Y + rect.Height))
                && LabelFollowsRoute(rect, points, others.Select(other => other.Points))
                && !reservedLabels.Any(label => !ReferenceEquals(label.Conn, conn) && Geometry.RectsOverlap(label.Rect, rect))
                && !components.Values.Any(box => Geometry.RectsOverlap(box, rect, -2));
        });
    }

    // A generator: `function* pinnedLabelRouteCandidates(conn, pins, viewBox, routeFor = pathFor)` yields `{ points, d }`.
    public IEnumerable<RoutedPath> PinnedLabelRouteCandidates(JsonObject conn, IReadOnlyList<Rect> pins, double[] viewBox,
        Func<JsonObject, RoutedPath>? routeFor = null)
    {
        routeFor ??= PlannedPath;
        var before = routeFor(conn).Points;
        var sides = ConnectionSides(conn);
        var from = Component(conn.Str("from"))!;
        var to = Component(conn.Str("to"))!;
        var others = RoutedEntries().Where(other => !ReferenceEquals(other.Conn, conn))
            .Select(other => new RouteEntry(other.Conn, routeFor(other.Conn).Points)).ToList();
        foreach (var (index, axis, low, high, clearance) in PinnedLabelLaneObstacles(conn, before, pins))
        {
            foreach (var lane in new[] { low - clearance - 1, high + clearance + 1 })
            {
                var points = Geometry.NormalizeRoutePoints(before.Select((point, i) => i == index || i == index + 1
                    ? WithCoordinate(point, axis, lane) : point));
                var next = new RouteEntry(conn, points);
                if (!points.All(point => point.X >= 0 && point.Y >= 0 && point.X <= viewBox[0] && point.Y <= viewBox[1])
                    || !Geometry.PortHasCornerClearance(from, sides.FromSide, points[0])
                    || !Geometry.PortHasCornerClearance(to, sides.ToSide, points[^1])
                    || !EndpointSlotsClear([next], others, other => ConnectionSides(other), (before, sides))
                    || !RouteIsClear(conn, points, new ConnGeometry(from, to, default, default, sides.FromSide, sides.ToSide), others, [])
                    || !RoundedPathClearsComponents(conn, points)) continue;
                yield return Rounded(points);
            }
        }
    }

    bool EndpointSlotsClear(IReadOnlyList<RouteEntry> candidateRoutes, IEnumerable<RouteEntry> others, Func<JsonObject, Sides?> sidesOf,
        (List<Pt> Points, Sides Sides)? previous = null)
    {
        var entries = others.Concat(candidateRoutes).ToList();
        foreach (var candidate in candidateRoutes)
        {
            var sides = sidesOf(candidate.Conn)!;
            foreach (var (componentId, side, point, field, index) in new[]
            {
                (candidate.Conn.Str("from"), sides.FromSide, candidate.Points[0], "fromSide", 0),
                (candidate.Conn.Str("to"), sides.ToSide, candidate.Points[^1], "toSide", -1),
            })
            {
                if (previous is { } prior && prior.Points.Count > 0)
                {
                    var priorPoint = index == 0 ? prior.Points[0] : prior.Points[^1];
                    if (prior.Sides.Of(field) == side && point.X == priorPoint.X && point.Y == priorPoint.Y) continue;
                }
                var coordinate = side is "left" or "right" ? 1 : 0;
                foreach (var other in entries)
                {
                    if (ReferenceEquals(other.Conn, candidate.Conn)) continue;
                    if (other.Conn.Str("from") != componentId && other.Conn.Str("to") != componentId) continue;
                    var otherSides = sidesOf(other.Conn)!;
                    foreach (var (otherId, otherSide, otherPoint) in new[]
                    {
                        (other.Conn.Str("from"), otherSides.FromSide, other.Points[0]),
                        (other.Conn.Str("to"), otherSides.ToSide, other.Points[^1]),
                    })
                    {
                        if (componentId == otherId && side == otherSide
                            && Math.Abs(Coord(point, coordinate) - Coord(otherPoint, coordinate))
                                < PortSpacing(candidate.Conn, other.Conn) - portSlotTolerancePx) return false;
                    }
                }
            }
        }
        return true;
    }

    RoutedPath RoutedForGeometryWithoutGrid(JsonObject conn, List<RouteEntry> peers, ConnGeometry geometry)
    {
        allowGridSearch = false;
        try
        {
            return RoutedForGeometry(conn, peers, geometry);
        }
        finally
        {
            allowGridSearch = true;
        }
    }
}
