using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-compiler.mjs compileWorkflowInternal (:1362-5644), one instance per compile (R6). The constructor runs the closure's
// top-level statements in source order; Run() is the driver at :5609. Clusters here: G (preamble, scene state, acceptsFix),
// E (legacy column-capacity repair), F legacy (one-bend sides), J1/J2 (route primitives, caches), K3 routeVia, K4 (label
// point, edgeSides, automaticPorts) and K8 (registerRouted, pathFor, labelRectFor). Validation is in WorkflowCompilation.Validation.cs,
// canvas measurement, SVG and the receipt in WorkflowCompilation.Svg.cs, readable-v2 automatic routing (F readable, H2/H4/H5,
// J3, K1/K2/K5/K6) in WorkflowCompilation.Routing.cs, the typed input diagnostics (I2) in WorkflowCompilation.Inputs.cs, the
// pin/preset conflict paths (H1 verifiers and throwers, H5 per-edge pin checks, K3 readablePresetVia, K7 readableControlledRoute)
// in WorkflowCompilation.Pins.cs.
internal sealed partial class WorkflowCompilation
{
    // `{ d, points }` (:5094, :5124). A class, not a record: LABEL_RECT_CACHE keys on the routed object (R9).
    internal sealed class RoutedPath(string d, List<Pt> points, ChannelLabel? label = null)
    {
        public string D { get; } = d;
        public List<Pt> Points { get; } = points;
        // A side channel places its own caption.
        public ChannelLabel? Label { get; } = label;
    }
    internal sealed record Sides(string FromSide, string ToSide);
    // `Y` and `Height`: only where a folded layout places the frame itself.
    internal sealed record Span(double X, double Width, double Cx, double? Y = null, double? Height = null);
    // The obstacle grid's items (:1493, :5065, :5077): nodes, routes and label rects.
    internal sealed class ObstacleItem
    {
        public required string Kind { get; init; }
        public Box? Node { get; init; }
        public JsonObject? Edge { get; init; }
        public RoutedPath? Routed { get; init; }
        public Rect? Rect { get; init; }
        public SceneObstacle? Obstacle { get; init; }
        public int Sequence { get; init; }
        public GridBox Bounds { get; init; }
    }
    // workflowSceneLabelObstacles' entries (:1536-1572).
    internal sealed record SceneObstacle(string Kind, JsonNode? Id, double X, double Y, double Width, double Height);
    // firstRouteNodeCollision's result (:3357-3364).
    internal sealed record RouteNodeCollision(string ObstacleNode, string ObstacleRole, int SegmentIndex, Pt From, Pt To, double ClearancePx);

    const double OBSTACLE_CELL = 160;

    readonly RenderContext ctx;
    readonly WorkflowDoc inputWorkflow;
    readonly WorkflowDoc qualityResolvedWorkflow;
    readonly WorkflowDoc workflow;
    readonly string? resolvedQualityProfile;
    readonly string? authoredQualityProfile;
    readonly JsonObject? sourceEvidence;
    readonly bool discoverFixes;
    readonly WorkflowFeedback layoutFeedback;
    readonly WorkflowWidths widths;
    readonly JsMap<JsonObject, int> sourceLanes = new();
    readonly JsMap<JsonObject, int> sourceNodes = new();
    readonly JsMap<JsonObject, int> sourceEdges = new();
    readonly ReadableLayout layout;
    readonly ChangeReview changeReview;
    readonly List<LegendEntry> workflowLegendEntries;
    readonly double legendPackingWidth;
    readonly double minimumCanvasWidth;
    // Packed group-caption x per group object (workflow-compiler.mjs:338-342); empty unless automatic showcase readable-v2.
    readonly JsMap<JsonObject, double> groupCaptionXs;
    readonly WorkflowLaneGeometry lanes;
    double[] viewBox;
    double[] requiredViewBox;
    // scene.renderedLaneWidth (workflow-compiler.mjs:479, :795): the lane frames' painted width; renderLane reads it.
    double renderedLaneWidth;
    bool measuredPlanReady;
    readonly JsMap<string, Box> nodes;
    readonly double rightmostNodeEdge;
    double rightmostRoutedEdge = double.NegativeInfinity;
    // Routed endpoints per node, so the port search reads only the routes that touch the node.
    readonly JsMap<string, JsMap<JsonObject, RoutedPath>> nodeRoutes = new();
    readonly WorkflowStepIndexes steps;
    readonly JsMap<JsonObject, int> edgeIndexByEdge = new();
    // Verified candidate geometry, shared by every retry of one top-level compileWorkflow (workflow-compiler.mjs:483-484, :1460).
    readonly JsMap<string, WorkflowRepairGeometry?> fixResults;
    readonly WorkflowSvgVerifier? verifyRenderedSvg;
    readonly WorkflowBaselineRouting? baselineRouting;
    // The relationship whose label edit this compile probes, and the problems left if that label is clear.
    readonly int? labelRepairIndex;
    List<string>? labelRepairProblems;
    readonly JsMap<string, double>? widthOverrides;
    readonly JsMap<JsonObject, RoutedPath> pathCache = new();
    // Stores null entries (:1350): `has` and `get` both matter.
    readonly JsMap<JsonObject, Sides?> readableSideCache = new();
    readonly List<Diagnostic> workflowDiagnostics = [];
    readonly JsMap<JsonObject, SpreadPorts> automaticPorts;
    int obstacleSequence;
    // LABEL_RECT_CACHE (:5130): keyed by the routed object, so a re-routed edge gets a fresh rectangle.
    readonly JsMap<RoutedPath, LabelRect> labelRectCache = new();

    static string N(double v) => Js.Num(v);
    static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
    Box? NodeOf(string? id) => id is null ? null : nodes.Get(id);
    Box? NodeOf(JsonNode? id) => id is JsonValue v && v.TryGetValue<string>(out var s) ? nodes.Get(s) : null;
    bool Has(string? id) => id is not null && nodes.Has(id);
    bool Has(JsonNode? id) => NodeOf(id) is not null;
    static JsonArray PtJson(Pt p) => new(p.X, p.Y);
    bool V2 => workflow.SchemaVersion == 2;
    JsonNode? Lane(Box node) => node.Source["lane"];
    static double Col(Box node) => WorkflowModel.Col(node.Source);
    List<Pt> PathPoints(JsonObject edge) => PathFor(edge).Points;
    static GridBox RouteBounds(IReadOnlyList<Pt> points)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var point in points)
        {
            if (point.X < minX) minX = point.X;
            if (point.X > maxX) maxX = point.X;
            if (point.Y < minY) minY = point.Y;
            if (point.Y > maxY) maxY = point.Y;
        }
        return new(minX, maxX, minY, maxY);
    }
    static GridBox RectToBounds(Rect rect) => new(rect.X, rect.X + rect.Width, rect.Y, rect.Y + rect.Height);
    static bool BoundsOverlap(GridBox a, GridBox b, double margin) =>
        a.MinX <= b.MaxX + margin && b.MinX <= a.MaxX + margin && a.MinY <= b.MaxY + margin && b.MinY <= a.MaxY + margin;

    // ---------------------------------------------------------------- G: preamble (:1370-1418)
    // compileWorkflowInternal's input, schema and semantic gates, which return a compilerFailure before any scene state exists.
    // Known deviation (docs/deviations.md, UPSTREAM-025): upstream places and measures the cards first, and mostly ends in a TypeError.
    static Diagnostic? UnknownAutomaticLane(WorkflowDoc w)
    {
        var index = w.Auto ? w.Nodes.FindIndex(node => !w.Lanes.Any(lane => StrictEquals(lane["id"], node["lane"]))) : -1;
        if (index < 0) return null;
        var node = w.Nodes[index];
        var available = w.Lanes.Select(lane => lane["id"]).DistinctBy(IdKey).ToList();
        Js.Sort(available, StableCompare);
        return new("workflow/unknown-node-lane", Severity.Error, $"Workflow node \"{Tpl(node, "id")}\" uses unknown lane \"{Tpl(node, "lane")}\".",
            new JsonObject { ["diagramType"] = "workflow", ["node"] = node["id"]?.DeepClone(), ["path"] = $"/nodes/{index}/lane" },
            new JsonObject { ["unknownLaneId"] = node["lane"]?.DeepClone(), ["availableLaneIds"] = new JsonArray([.. available.Select(id => id?.DeepClone())]) },
            [], null);
    }

    // ponytail: the `workflow/input-contract` type check (:1370-1380) is the WorkflowDoc parameter type.
    public static WorkflowCompileResult CompileWorkflowInternal(RenderContext ctx, WorkflowCompileOptions options)
    {
        if (options.TrialBudget is { } budget && budget.Remaining-- <= 0) throw new TrialLimit();
        var input = options.Workflow;
        var authoredQualityProfile = input.Meta.Str("quality_profile");
        var resolvedQualityProfile = Truthy(options.QualityProfile) ? options.QualityProfile : authoredQualityProfile;
        var qualityResolvedWorkflow = input;
        if (Truthy(resolvedQualityProfile) && resolvedQualityProfile != authoredQualityProfile)
        {
            qualityResolvedWorkflow = input.Spread();
            qualityResolvedWorkflow.Meta = input.Meta.DeepClone().AsObject();
            qualityResolvedWorkflow.Meta["quality_profile"] = resolvedQualityProfile;
        }
        List<Diagnostic> inputDiagnostics = [];
        try
        {
            var json = qualityResolvedWorkflow.ToJson();
            SchemaValidator.Validate(DiagramType.Workflow, json, ctx.Diagnostics);
            DiagramLoader.ValidateCrossCollectionContracts(DiagramType.Workflow, json, ctx.Diagnostics);
            if (UnknownAutomaticLane(qualityResolvedWorkflow) is { } unknownLane) throw ctx.Diagnostics.ThrowDiagnosticError(unknownLane.Message, [unknownLane]);
            var (placed, feedback) = WorkflowScene.PlaceCards(ctx, qualityResolvedWorkflow, options.LayoutFeedback ?? WorkflowFeedback.None, options.Widths);
            (qualityResolvedWorkflow, options) = (placed, options with { LayoutFeedback = feedback });
        }
        catch (ArchifyDiagnosticException error)
        {
            inputDiagnostics = [.. error.Diagnostics.Select(diagnostic => diagnostic with { SupportedFixes = [] })];
        }
        catch (Exception error)
        {
            inputDiagnostics = [new("workflow/input-contract", Severity.Error, "Workflow schema validation failed unexpectedly.",
                new JsonObject { ["diagramType"] = "workflow", ["path"] = "/" },
                new JsonObject { ["reason"] = Truthy(error.Message) ? error.Message : error.ToString() }, [], null)];
        }
        if (inputDiagnostics.Count > 0)
            return WorkflowCompiler.CompilerFailure(input.SchemaVersion == 2 ? "readable-v2" : "fixed-v1", inputDiagnostics);
        // The source indexes are keyed by the relationships with their effective captions.
        qualityResolvedWorkflow = WithWorkflowCaptions(qualityResolvedWorkflow);
        var workflow = CanonicalReadableWorkflow(qualityResolvedWorkflow, options.Widths, options.WidthOverrides);
        var semanticDiagnostics = SemanticContractDiagnostics(workflow);
        if (semanticDiagnostics.Count > 0)
            return WorkflowCompiler.CompilerFailure(workflow.SchemaVersion == 2 ? "readable-v2" : "fixed-v1", semanticDiagnostics);
        return new WorkflowCompilation(ctx, options, qualityResolvedWorkflow, workflow, resolvedQualityProfile, authoredQualityProfile).Run();
    }

    // ---------------------------------------------------------------- G: scene state (:1419-1639), in source order
    WorkflowCompilation(RenderContext ctx, WorkflowCompileOptions options, WorkflowDoc qualityResolvedWorkflow, WorkflowDoc workflow,
        string? resolvedQualityProfile, string? authoredQualityProfile)
    {
        this.ctx = ctx;
        inputWorkflow = options.Workflow;
        labelRepairIndex = options.LabelRepairIndex;
        this.qualityResolvedWorkflow = qualityResolvedWorkflow;
        this.workflow = workflow;
        this.resolvedQualityProfile = resolvedQualityProfile;
        this.authoredQualityProfile = authoredQualityProfile;
        sourceEvidence = options.SourceEvidence;
        discoverFixes = options.DiscoverFixes;
        layoutFeedback = options.LayoutFeedback ?? WorkflowFeedback.None;
        widths = options.Widths;
        fixResults = options.FixResults ?? new();
        verifyRenderedSvg = options.VerifyRenderedSvg;
        baselineRouting = options.BaselineRouting;
        widthOverrides = options.WidthOverrides;
        for (var index = 0; index < qualityResolvedWorkflow.Lanes.Count; index++) sourceLanes.Set(qualityResolvedWorkflow.Lanes[index], index);
        for (var index = 0; index < qualityResolvedWorkflow.Nodes.Count; index++) sourceNodes.Set(qualityResolvedWorkflow.Nodes[index], index);
        for (var index = 0; index < qualityResolvedWorkflow.Edges.Count; index++) sourceEdges.Set(qualityResolvedWorkflow.Edges[index], index);
        layout = WorkflowScene.CreateLayout(workflow, layoutFeedback, widths);
        // Defer suggested edits until the compact pass. A relative label offset
        // needs its original route and failure evidence even when it cannot fit.
        if (layoutFeedback.CardProbe is { Used: true, LabelOffset: not true }) discoverFixes = false;

        changeReview = WorkflowScene.WorkflowChangeReview(workflow);
        var footprint = WorkflowScene.ResolveWorkflowLegendFootprint(ctx, workflow, layout, changeReview);
        workflowLegendEntries = footprint.WorkflowLegendEntries;
        legendPackingWidth = footprint.LegendPackingWidth;
        minimumCanvasWidth = footprint.MinimumCanvasWidth;
        // `edge.labelSegment !== undefined` and its siblings test key presence.
        groupCaptionXs = layout.GroupSpans is null && workflow.SchemaVersion == 2 && resolvedQualityProfile == "showcase"
            && !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)
            && !workflow.Edges.Any(edge => HasAuthoredRouteAssertions(edge)
                || edge.ContainsKey("labelSegment") || edge.ContainsKey("labelDx") || edge.ContainsKey("labelDy"))
            ? PlaceGroupCaptions(workflow, layout.ColXs, widths, layoutFeedback.ReturnFan) : new();
        lanes = new WorkflowLaneGeometry(ctx, workflow, layout, footprint.LegendExtraHeight, minimumCanvasWidth);
        viewBox = lanes.InitialViewBox;
        requiredViewBox = [.. viewBox];
        renderedLaneWidth = layout.LaneW;
        measuredPlanReady = false;

        nodes = WorkflowScene.MeasureWorkflowNodes(ctx, workflow, layout, lanes, widths);

        // Leave the footer open during track selection. Only the settled routes
        // contribute to the legend offset and intrinsic canvas in FinalizeReadableViewBox.
        if (ParallelTracks) layout.ReturnGap = layoutFeedback.ParallelTracks!.Value * HardRouteRhythm.Interior;
        fixedGeometry = WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow);
        search = new(NodeGrid());
        foreach (var node in nodes.Values)
        {
            leftmostNodeEdge = Math.Min(leftmostNodeEdge, node.X);
            rightmostNodeEdge = Math.Max(rightmostNodeEdge, node.X + node.Width);
        }

        steps = WorkflowScene.CreateWorkflowStepIndexes(workflow);
        for (var index = 0; index < workflow.Edges.Count; index++) edgeIndexByEdge.Set(workflow.Edges[index], index);

        // workflow-routing.mjs:629-661 — runs during construction: edgeSides for every edge (for v2 that fills readableSideCache
        // before any route exists). Drop is a relative family, not an absolute endpoint coordinate: on the fork retry
        // (layoutFeedback.reverseSourcePorts) its edges join port allocation as `{ ...edge, route: 'auto' }` copies, mapped back
        // to their source edge through `portOriginals` (identity keyed), without changing the authored edge.
        var reverseSourcePorts = layoutFeedback.ReverseSourcePorts;
        var portOriginals = new JsMap<JsonObject, JsonObject>();
        var portRelations = workflow.Edges.Select(edge =>
        {
            if (!reverseSourcePorts.Truthy() || workflow.SchemaVersion != 2 || edge.Str("route") != "drop" || HasAbsoluteRoutePins(edge)
                || edge["labelAt"].Truthy()) return edge;
            var relative = edge.DeepClone().AsObject();
            relative["route"] = "auto";
            portOriginals.Set(relative, edge);
            return relative;
        }).ToList();
        JsonObject Original(JsonObject relation) => portOriginals.Get(relation) ?? relation;
        var spread = Geometry.AutomaticPortSpread(portRelations, nodes,
            // In a stack all sources share an x coordinate. Give the nearest stage
            // the near end of the target's top edge so longer exits can pass outside.
            orderFor: (edge, endpoint, side) =>
            {
                // Reverse the two departures so the near path turns inside the far one.
                if (endpoint == "source" && ReturnRank(edge) >= 0) return -NodeOf(edge["to"])!.Cx;
                if (!layoutFeedback.NestStackExits || endpoint != "target" || side != "top") return null;
                Box from = NodeOf(edge["from"])!, to = NodeOf(edge["to"])!;
                if (SameLane(from, to) || from.Cx == to.Cx) return null;
                return Math.Sign(to.Cx - from.Cx) * (to.Cy - from.Cy);
            },
            // When a return and an exit face the same column, leave the outer
            // slot for the reserved arrival before allocating the local exit.
            compareTies: (left, right) =>
            {
                int Inner(JsonObject edge) => layoutFeedback.JoinProbe?.InnerArrivals?.Get(IdKey(edge["from"])) is { } to && StrictEquals(to, edge["to"]) ? 1 : 0;
                return Inner(right) - Inner(left);
            },
            spacingFor: (left, right) =>
            {
                if (portOriginals.Has(left) || portOriginals.Has(right))
                    return Math.Max(HardRouteRhythm.Interior, (WorkflowLabelWidth(left.Str("label"), left) + WorkflowLabelWidth(right.Str("label"), right)) / 2 + 8);
                // A continuation that turns back along its input needs a full
                // track between the incoming arrow and the departing shaft.
                bool Main(JsonObject edge) => workflow.MainPath is { } path && steps.EdgeSteps.Has(edge) && steps.EdgeSteps.Get(edge) < path.Count;
                if (layout.AutomaticSpacing && Main(left) && Main(right)) return HardRouteRhythm.Interior;
                bool CrossesLanes(JsonObject edge) => !StrictEquals(NodeOf(edge["from"])?.Source["lane"], NodeOf(edge["to"])?.Source["lane"]);
                return layout.Craft && (CrossesLanes(left) || CrossesLanes(right)) ? 28 : 14;
            },
            sideFor: (edge, endpoint) => endpoint == "source" ? AllocatedPortSides(Original(edge)).FromSide : AllocatedPortSides(Original(edge)).ToSide);
        automaticPorts = new();
        foreach (var (edge, ports) in spread.Entries) automaticPorts.Set(Original(edge), ports);
        if (reverseSourcePorts.Truthy())
        {
            // The fork retry mirrors the source ports of the chosen fork across its centre.
            foreach (var (edge, ports) in automaticPorts.Entries)
            {
                if (!StrictEquals(edge["from"], reverseSourcePorts) || ports.From is not { } port) continue;
                var node = NodeOf(edge["from"])!;
                var side = AllocatedPortSides(edge).FromSide;
                ports.From = side is "left" or "right" ? port with { Y = 2 * node.Cy - port.Y } : port with { X = 2 * node.Cx - port.X };
            }
        }
    }

    // allocatedPortSides (workflow-routing.mjs:637-644): a relative drop edge allocates its ports on the sides its preset faces.
    Sides AllocatedPortSides(JsonObject edge)
    {
        if (V2 && edge.Str("route") == "drop" && !HasAbsoluteRoutePins(edge))
        {
            var down = NodeOf(edge["to"])!.Cy >= NodeOf(edge["from"])!.Cy;
            return new(Geometry.ChosenSide(edge.Str("fromSide"), down ? "bottom" : "top"), Geometry.ChosenSide(edge.Str("toSide"), down ? "top" : "bottom"));
        }
        return EdgeSides(edge);
    }

    // ---------------------------------------------------------------- G: legend rects, frames, scene obstacles (:1454-1575)
    // workflowLegendLayout (workflow-compiler.mjs:356-369): a compact first column moves the legend to the lane's left edge.
    LegendLayout WorkflowLegendLayout(IReadOnlyList<LegendObstacle>? obstacles = null) => layout.Craft ? new(
        X: layout.LaneX,
        BaselineY: lanes.LegendY(),
        Width: layout.LaneW,
        FontSize: 9.5,
        ItemGap: 14,
        MinTitleY: lanes.LastLaneBottom() + 8,
        Obstacles: obstacles ?? [],
        Unfit: workflow.Meta.ContainsKey("legend") ? "error" : "hide",
        DiagramType: "workflow") { InlineTitle = LegendTitle } : new(
        X: layout.CompactFirstColumn ? layout.LaneX : 20,
        BaselineY: lanes.LegendY(),
        Width: V2 ? legendPackingWidth : viewBox[0] - 40,
        FontSize: 7,
        ItemGap: 7,
        MinTitleY: lanes.LastLaneBottom() + 8,
        Obstacles: obstacles ?? [],
        Unfit: workflow.Meta.ContainsKey("legend") ? "error" : "hide",
        DiagramType: "workflow");

    string LegendTitle => ctx.Locale.Translate(workflow.Meta.Str("locale"), "legend.title");

    // The marker size of a relationship: its stroke, or the fixed scale of a change marker.
    JsMap<string, double>? markerScales;
    double MarkerScaleFor(JsonObject edge)
    {
        var stroke = WorkflowEdgeStrokeWidth(edge);
        if (!changeReview.Active && !changeReview.FixedEmphasisMarkers) return stroke;
        markerScales ??= Arrowhead.FixedArrowheadScales(ChangeMarks.ChangeMarkerDefinitions(changeReview));
        var (_, fallback) = ArrowClass(edge.Str("variant"));
        return ChangeMarks.ChangeMarkerFor(edge, fallback, changeReview) is { } marker && markerScales.Has(marker) ? markerScales.Get(marker) : stroke;
    }

    // workflowLegendRects, cached per legend layout for this compilation. Routing callers only
    // read these rectangles; final legend placement uses its own obstacles.
    readonly JsMap<string, List<(string Kind, Rect Rect)>> legendRectsByLayout = new();
    List<(string Kind, Rect Rect)> WorkflowLegendRects()
    {
        if (workflowLegendEntries.Count == 0) return [];
        var legendLayout = WorkflowLegendLayout();
        var key = $"{N(legendLayout.X)}:{N(legendLayout.BaselineY)}:{N(legendLayout.Width)}:{N(legendLayout.MinTitleY)}";
        if (legendRectsByLayout.Get(key) is { } cached) return cached;
        var measured = Legend.MeasureLegend(ctx.Diagnostics, workflowLegendEntries, legendLayout);
        List<(string Kind, Rect Rect)> rects = measured is null ? [] : [("title", V2 ? Legend.LegendTitleRoutingRect(legendLayout.X, measured.TitleY!.Value, LegendTitle)
                : new Rect(legendLayout.X, measured.TitleY!.Value - 10, 48, 14)),
            .. measured.Entries.Select(entry => (entry.Kind, new Rect(entry.X, entry.Baseline - 10, entry.Width, 14)))];
        legendRectsByLayout.Set(key, rects);
        return rects;
    }

    double GroupFrameHeight(JsonObject group) => V2
        ? lanes.LaneHeight(group["lane"]) - layout.LaneTitleH - GroupFrameTopInset - GroupFrameBottomInset
        : layout.LaneH - layout.LaneTitleH - 16;

    List<Frame> WorkflowCompositionFrames()
    {
        var frames = new List<Frame>();
        for (var index = 0; index < workflow.Lanes.Count; index++)
        {
            var lane = workflow.Lanes[index];
            var y = lanes.LaneTop(lane["id"]);
            var height = lanes.LaneHeight(index);
            var (x, width) = ColumnFrame(lane);
            frames.Add(new(x, y, width, height, Radius: 10, Kind: "lane", Label: lane.Str("label"), Id: $"lane-{N(index)}"));
            if (lane.Str("variant") == "exception" && !layout.Craft)
            {
                var bounds = ExceptionLaneBounds(x, y, width, height);
                frames.Add(new(bounds.X, bounds.Y, bounds.Width, bounds.Height, Radius: 8, Kind: "exception-lane",
                    Label: $"{Tpl(lane, "label")} exception", Id: $"lane-{N(index)}-exception"));
            }
        }
        var groups = workflow.Groups ?? [];
        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            var span = GroupSpan(group);
            frames.Add(new(span.X, GroupTop(group, span), span.Width, span.Height ?? GroupFrameHeight(group),
                Radius: 9, Kind: "group", Label: group.Str("label"), Id: $"group-{N(index)}"));
        }
        return frames;
    }

    (double X, double Width) ColumnFrame(JsonObject lane) =>
        layout.ColumnFrames is { } frames && frames.Has(IdKey(lane["id"])) ? frames.Get(IdKey(lane["id"])) : (layout.LaneX, layout.LaneW);
    double GroupTop(JsonObject group, Span span) => span.Y ?? lanes.LaneTop(group["lane"]) + layout.LaneTitleH + GroupFrameTopInset;

    static bool ValidSpan(JsonObject span, int columnCount)
    {
        var fromCol = span.Num("fromCol");
        var toCol = span.Num("toCol");
        return IsInteger(fromCol) && IsInteger(toCol) && fromCol >= 0 && toCol < columnCount && fromCol <= toCol;
    }

    List<SceneObstacle> WorkflowSceneLabelObstacles()
    {
        var obstacles = new List<SceneObstacle>();
        for (var index = 0; index < workflow.Lanes.Count; index++)
        {
            var lane = workflow.Lanes[index];
            obstacles.Add(new("lane-header", lane["id"], ColumnFrame(lane).X + (layout.Craft ? 10 : 14), lanes.LaneTop(lane["id"]) + (layout.Craft ? 6 : 12),
                LaneHeaderWidth(lane, index, layout.Craft), layout.Craft ? 20 : 14));
        }
        foreach (var phase in workflow.Phases ?? [])
        {
            if (!ValidSpan(phase, layout.ColXs.Length)) continue;
            var span = PhaseSpan(phase);
            obstacles.Add(new("phase-header", phase["id"], span.X, span.Y ?? 27, span.Width, 16));
        }
        if (layout.PhaseStarts is not null)
        {
            foreach (var node in nodes.Values)
                if (PhaseRunLabel(layout, node) is { } label)
                    obstacles.Add(new("phase-label", label.Phase["id"], label.Rect.X, label.Rect.Y, label.Rect.Width, label.Rect.Height));
        }
        foreach (var group in workflow.Groups ?? [])
        {
            if (!lanes.LaneIndex.Has(IdKey(group["lane"])) || !ValidSpan(group, layout.ColXs.Length)) continue;
            var span = GroupSpan(group);
            var caption = GroupCaptionBox(group, span, GroupTop(group, span) + GroupLabelBaselineOffset);
            obstacles.Add(new("group-label", group["id"], caption.X, caption.Y, caption.Width, caption.Height));
        }
        return obstacles;
    }

    // ---------------------------------------------------------------- G: fix discovery (workflow-compiler.mjs:483-511)
    // Cache verified candidate geometry across layout and routing retries. The
    // baseline can move between retries, so compare it with the candidate here.
    bool AcceptsFix(Action<WorkflowDoc> mutator)
    {
        if (!discoverFixes) return false;
        var candidate = WorkflowPlacementRepair.CloneWorkflowForRepair(ctx, workflow);
        mutator(candidate);
        // Mutators address the canonical order. Restore source indexes so an
        // edit that changes the sort order still compares the same edge pairs.
        var authoredEdges = new JsonObject[workflow.Edges.Count];
        for (var index = 0; index < workflow.Edges.Count; index++) authoredEdges[sourceEdges.Get(workflow.Edges[index])] = candidate.Edges[index];
        candidate.Edges = [.. authoredEdges];
        var key = Js.Stringify(candidate.ToJson());
        if (!fixResults.Has(key))
        {
            if (fixResults.Count >= WorkflowCompiler.MaxFixProbes) return false;
            var geometry = ctx.Diagnostics.WithRecordingSuppressed(() =>
            {
                var result = WorkflowCompiler.CompileWorkflowWithFeedback(ctx,
                    new WorkflowCompileOptions(candidate, resolvedQualityProfile, sourceEvidence, widths, DiscoverFixes: false));
                return WorkflowCompiler.VerifiedCandidateGeometry(result, verifyRenderedSvg is null ? null : svg => verifyRenderedSvg(svg));
            });
            fixResults.Set(key, geometry);
        }
        return WorkflowCompiler.PreservesRepairGeometry(fixResults.Get(key), MeasureBaselineRepairGeometry);
    }

    // Apply exactly the fields in the hint to the authored document. In
    // particular, setting labelAt leaves any authored offsets in the JSON.
    bool CompileLabelRepair(int edgeIndex, JsonObject edit, HashSet<string> preExistingProblems)
    {
        if (!discoverFixes) return false;
        var candidate = WorkflowPlacementRepair.CloneWorkflowForRepair(ctx, inputWorkflow);
        foreach (var (key, value) in edit) candidate.Edges[edgeIndex][key] = value?.DeepClone();
        var result = ctx.Diagnostics.WithRecordingSuppressed(() => WorkflowCompiler.CompileWorkflowWithFeedback(ctx,
            new WorkflowCompileOptions(candidate, resolvedQualityProfile, sourceEvidence, widths, DiscoverFixes: false, LabelRepairIndex: edgeIndex)));
        // Only a completed validation can prove that the remaining errors
        // predate this edit. Schema, pin and solver failures never qualify.
        if (!result.Ok && (result.LabelRepairProblems is not { Count: > 0 } remaining || remaining.Any(problem => !preExistingProblems.Contains(problem)))) return false;
        var geometry = result.Ok
            ? WorkflowCompiler.VerifiedCandidateGeometry(result, verifyRenderedSvg is null ? null : svg => verifyRenderedSvg(svg, diagram: candidate.ToJson()))
            : result.MeasureRepairGeometry!();
        return WorkflowCompiler.PreservesRepairGeometry(geometry, MeasureBaselineRepairGeometry, edgeIndex);
    }

    // routedRepairGeometry: label masks over arrowheads and the pinned labels' route distances,
    // keyed by authored edge index.
    WorkflowRepairGeometry RoutedRepairGeometry()
    {
        var labels = new List<LabelRect>();
        var pinnedLabels = new JsMap<int, WorkflowPinnedLabel>();
        var paths = new JsMap<int, CrossingPath>();
        foreach (var (edge, routed) in pathCache.Entries)
        {
            var rect = labelRectCache.Get(routed);
            if (rect is null) continue;
            var index = sourceEdges.Get(edge);
            var label = rect.Clone();
            label.RelationIndex = index;
            labels.Add(label);
            if (edge["labelAt"] is JsonArray)
                pinnedLabels.Set(index, new(rect, RouteProposalClearance.PaintedRouteStrokeWidth(edge, WorkflowEdgeStrokeWidth(edge)) / 2));
        }
        var geometry = new WorkflowRepairGeometry(pinnedLabels, paths);
        if (labels.Count == 0) return geometry;
        var arrowheads = pathCache.Entries.Select(entry =>
        {
            var (edge, routed) = entry;
            var index = sourceEdges.Get(edge);
            var segments = Geometry.RoundedPathSegments(routed.Points, WorkflowCornerRadius(routed.Points), ConnectorStyle.CornerClamp);
            if (pinnedLabels.Count > 0) paths.Set(index, RouteCrossings.PrepareCrossingPath(segments));
            return (Arrowhead.ArrowheadForPath(segments, MarkerScaleFor(edge)), index);
        }).ToList();
        foreach (var (index, label) in pinnedLabels.Entries) label.Distance = RouteCrossings.DrawnPathRectClearance(paths.Get(index)!, label.Rect);
        geometry.ArrowheadMasks = new(Arrowhead.LabelArrowheadMaskPairs(labels, arrowheads), StringComparer.Ordinal);
        return geometry;
    }

    // measureBaselineRepairGeometry (workflow-compiler.mjs:860-875): an attempt that failed before routing every edge measures the
    // remaining routes in an isolated compile seeded with the routes it already chose.
    (int RouteCount, WorkflowRepairGeometry? Geometry)? baselineRepairGeometry;
    WorkflowRepairGeometry? MeasureBaselineRepairGeometry()
    {
        if (baselineRepairGeometry is not { } cached || cached.RouteCount != pathCache.Count)
        {
            var geometry = pathCache.Count == workflow.Edges.Count ? RoutedRepairGeometry()
                : ctx.Diagnostics.WithRecordingSuppressed(() => CompileWorkflowInternal(ctx, new WorkflowCompileOptions(qualityResolvedWorkflow, null,
                    sourceEvidence, widths, DiscoverFixes: false, LayoutFeedback: layoutFeedback, WidthOverrides: widthOverrides,
                    BaselineRouting: new(pathCache, readableSideCache))).RepairGeometry);
            baselineRepairGeometry = (pathCache.Count, geometry);
        }
        return baselineRepairGeometry.Value.Geometry;
    }

    // The baselineRouting branch (workflow-compiler.mjs:942-957). Early diagnostics can precede routing. Measure the remaining
    // routable edges in isolation, preserving routes already chosen by this attempt.
    WorkflowCompileResult BaselineRepairGeometry(WorkflowBaselineRouting baseline)
    {
        foreach (var (edge, sides) in baseline.ReadableSideCache.Entries) readableSideCache.Set(edge, sides);
        foreach (var (edge, routed) in baseline.PathCache.Entries) RegisterRouted(edge, routed);
        bool Routable(Box? node) => node is not null && lanes.LaneIndex.Has(IdKey(Lane(node))) && Geometry.IsFinitePoint(node.X, node.Y, node.Cx, node.Cy);
        foreach (var edge in workflow.Edges)
        {
            if (pathCache.Has(edge) || !Routable(NodeOf(edge["from"])) || !Routable(NodeOf(edge["to"]))) continue;
            try
            {
                PathFor(edge);
            }
            catch (WorkflowLayoutFeedback)
            {
            }
            catch (ArchifyDiagnosticException)
            {
            }
        }
        return new(false, null, [], null, []) { RepairGeometry = RoutedRepairGeometry() };
    }

    static void RepointReferences(WorkflowDoc document, JsonNode? unknownId, string nodeId)
    {
        foreach (var entry in document.Edges)
        {
            if (StrictEquals(entry["from"], unknownId)) entry["from"] = nodeId;
            if (StrictEquals(entry["to"], unknownId)) entry["to"] = nodeId;
        }
        if (document.MainPath is { } mainPath)
            document.MainPath = new JsonArray([.. mainPath.Select(id => StrictEquals(id, unknownId) ? (JsonNode?)nodeId : id?.DeepClone())]);
    }

    // Indexes follow the emitter conventions: edges use the sourceIndexes space, mainPath the canonical workflow's.
    List<string> UnknownIdReferenceFixes(JsonNode? unknownId, string nodeId)
    {
        var fixes = new List<string>();
        for (var index = 0; index < qualityResolvedWorkflow.Edges.Count; index++)
        {
            foreach (var field in (string[])["from", "to"])
            {
                if (StrictEquals(qualityResolvedWorkflow.Edges[index][field], unknownId))
                    fixes.Add($"set /edges/{N(index)}/{field} to verified node id \"{nodeId}\"");
            }
        }
        var mainPath = workflow.MainPath.AsArrayOrEmpty().ToList();
        for (var index = 0; index < mainPath.Count; index++)
        {
            if (StrictEquals(mainPath[index], unknownId)) fixes.Add($"set /mainPath/{N(index)} to verified node id \"{nodeId}\"");
        }
        return fixes;
    }

    // ---------------------------------------------------------------- E: legacy column-capacity repair (:1064-1233)
    double? VerifiedLegacyAlternative(JsonObject edge, Box from, Box to, double requiredClearance)
    {
        var occupied = nodes.Values.Where(node => StrictEquals(Lane(node), Lane(to)) && node.Id != to.Id).ToList();
        var toCol = Col(to);
        var candidates = layout.ColXs.Select((center, col) => (Center: center, Col: (double)col)).Where(candidate => candidate.Col != toCol).ToList();
        Js.Sort(candidates, (a, b) => Js.Or(Math.Abs(a.Col - toCol) - Math.Abs(b.Col - toCol), a.Col - b.Col));
        foreach (var candidate in candidates)
        {
            var candidateRect = new Rect(candidate.Center - to.Width / 2, to.Y, to.Width, to.Height);
            if (occupied.Any(node => Geometry.RectsOverlap(candidateRect, node, 8))) continue;
            var centerDistance = Math.Abs(candidate.Center - from.Cx);
            var signedClearance = centerDistance - from.Width / 2 - to.Width / 2;
            if (signedClearance < requiredClearance) continue;
            if (AcceptsFix(document => document.Nodes.First(node => node.Str("id") == to.Id)["col"] = (int)candidate.Col)) return candidate.Col;
        }
        return null;
    }

    WorkflowCompileResult NestedCompile(WorkflowDoc document, string? qualityProfile) =>
        WorkflowCompiler.CompileWorkflowWithFeedback(ctx, new WorkflowCompileOptions(document, qualityProfile, null, widths, DiscoverFixes: false));

    bool ReadableMigrationProvidesCapacity(Box from, Box to, double requiredClearance)
    {
        // `{ ...workflow, schema_version: 2 }` never passed canonicalReadableWorkflow, so its nodes miss the width table (R8).
        var projected = workflow.Spread();
        projected.SchemaVersion = 2;
        var readable = CreateReadableLayout(projected, null, new WorkflowWidths());
        var centerDistance = Math.Abs(ColAt(readable.ColXs, Col(to)) - ColAt(readable.ColXs, Col(from)));
        if (centerDistance - from.Width / 2 - to.Width / 2 < requiredClearance) return false;
        if (!discoverFixes) return false;

        return ctx.Diagnostics.WithRecordingSuppressed(() =>
        {
            var migrationQualityProfile = authoredQualityProfile;
            var planned = NestedCompile(WorkflowMigrationGeometry.IntrinsicWorkflow(workflow), migrationQualityProfile);
            if (!planned.Ok) planned = NestedCompile(WorkflowMigrationGeometry.PlanningWorkflow(workflow), migrationQualityProfile);
            if (!planned.Ok || planned.Receipt["columns"] is not JsonArray columns) return false;

            WorkflowDoc candidate;
            try
            {
                candidate = WorkflowMigrationGeometry.CreateMappedWorkflowCandidate(workflow, LegacyColumnCenters, [.. columns.Select(J.Coord)]).Document;
            }
            catch (Exception)
            {
                return false;
            }
            var compiled = NestedCompile(candidate, migrationQualityProfile);
            var requiredViewBox = compiled.Diagnostics.Count > 0 && compiled.Diagnostics.All(diagnostic => diagnostic.Code == "workflow/viewbox-capacity")
                ? compiled.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Evidence["requiredViewBox"] is JsonArray)?.Evidence["requiredViewBox"] as JsonArray
                : null;
            if (!compiled.Ok && candidate.Meta["viewBox"] is JsonArray authored && requiredViewBox is not null)
            {
                candidate.Meta["viewBox"] = new JsonArray(Math.Max(J.Coord(authored[0]), J.Coord(requiredViewBox[0])), Math.Max(J.Coord(authored[1]), J.Coord(requiredViewBox[1])));
                compiled = NestedCompile(candidate, migrationQualityProfile);
            }
            return compiled.Ok;
        });
    }

    double[]? VerifiedReducedWidths(Box from, Box to, double requiredClearance)
    {
        var widthBudget = 2 * (Math.Abs(to.Cx - from.Cx) - requiredClearance);
        if (widthBudget < 64) return null;
        double[] widths = [from.Width, to.Width];
        var excess = widths[0] + widths[1] - widthBudget;
        foreach (var index in widths[0] >= widths[1] ? (int[])[0, 1] : [1, 0])
        {
            var reduction = Math.Min(excess, widths[index] - 32);
            widths[index] -= reduction;
            excess -= reduction;
        }
        if (excess > 0.0001) return null;
        Box[] candidates = [from, to];
        var labelsFit = candidates.Select((node, index) =>
            Utils.TextUnits(node.Source.Str("label")) * 6.8 <= widths[index] + 6
            && (!node.Source["sublabel"].Truthy() || TextFit.MinimumNodeTextWidth(node.Source.Str("sublabel"), WorkflowCards.NodeFonts.SublabelMinimum) <= TextFit.AvailableNodeTextWidth(widths[index]))
            && (!node.Source["tag"].Truthy() || TextFit.MinimumNodeTextWidth(node.Source.Str("tag"), WorkflowCards.NodeFonts.TagMinimum) <= TextFit.AvailableNodeTextWidth(widths[index])))
            .All(fits => fits);
        if (!labelsFit) return null;
        var serializedWidths = widths.Select(width => Math.Floor((width + 1e-9) * 100) / 100).ToArray();
        var signedClearance = Math.Abs(to.Cx - from.Cx) - serializedWidths[0] / 2 - serializedWidths[1] / 2;
        if (signedClearance + 0.0001 < requiredClearance) return null;
        var accepted = AcceptsFix(document =>
        {
            document.Nodes.First(node => node.Str("id") == from.Id)["width"] = serializedWidths[0];
            document.Nodes.First(node => node.Str("id") == to.Id)["width"] = serializedWidths[1];
        });
        return accepted ? serializedWidths : null;
    }

    void EnforceLegacyColumnCapacity()
    {
        if (workflow.SchemaVersion != 1) return;
        foreach (var edge in workflow.Edges)
        {
            var from = NodeOf(edge.Str("from"));
            var to = NodeOf(edge.Str("to"));
            if (from is null || to is null || !StrictEquals(Lane(from), Lane(to)) || StrictEquals(from.Source["col"], to.Source["col"])) continue;
            if (!VerticalIntervalsOverlap(from.Source, to.Source, 8)) continue;
            var centerDistance = Math.Abs(to.Cx - from.Cx);
            var actualSignedClearance = centerDistance - from.Width / 2 - to.Width / 2;
            var direct = !edge["via"].Truthy() && RouteOrAuto(edge) is "auto" or "straight" && Math.Abs(from.Cy - to.Cy) < 0.0001;
            double requiredDirectClearance = direct ? 28 : 8;
            if (actualSignedClearance >= requiredDirectClearance) continue;
            var alternative = VerifiedLegacyAlternative(edge, from, to, requiredDirectClearance);
            var reducedWidths = VerifiedReducedWidths(from, to, requiredDirectClearance);
            var capacity = actualSignedClearance < 0
                ? $"overlap by {N(Math.Abs(Js.Round(actualSignedClearance)))}px"
                : $"leave only {N(Js.Round(actualSignedClearance))}px of direct clearance";
            var message = $"Workflow columns {Tpl(from.Source, "col")}→{Tpl(to.Source, "col")} place nodes \"{from.Id}\" and \"{to.Id}\" so they {capacity} under the fixed-v1 layout.";
            var supportedFixes = new List<string>();
            if (ReadableMigrationProvidesCapacity(from, to, requiredDirectClearance)) supportedFixes.Add("migrate this workflow to schema_version 2");
            if (alternative is { } column) supportedFixes.Add($"move node \"{to.Id}\" to verified free column {N(column)}");
            if (reducedWidths is not null)
                supportedFixes.Add($"set node widths \"{from.Id}\"={N(Js.Round(reducedWidths[0] * 100) / 100)}px and \"{to.Id}\"={N(Js.Round(reducedWidths[1] * 100) / 100)}px");
            throw ctx.Diagnostics.ThrowDiagnosticError(message, [new Diagnostic("workflow/column-capacity", Severity.Error, message,
                new JsonObject
                {
                    ["diagramType"] = "workflow", ["edge"] = edge["id"]?.DeepClone(), ["from"] = edge["from"]?.DeepClone(), ["to"] = edge["to"]?.DeepClone(),
                    ["fromCol"] = from.Source["col"]?.DeepClone(), ["toCol"] = to.Source["col"]?.DeepClone(),
                },
                new JsonObject
                {
                    ["centerDistancePx"] = centerDistance, ["nodeWidthsPx"] = new JsonArray(from.Width, to.Width),
                    ["actualSignedClearancePx"] = actualSignedClearance, ["requiredDirectClearancePx"] = requiredDirectClearance,
                },
                supportedFixes, ["workflow/short-edge", "clean-flow/endpoint-side-direction", "workflow/label-node-overlap"])]);
        }
    }

    // `edge.route || 'auto'`
    static string RouteOrAuto(JsonObject edge) => edge["route"].Truthy() ? Js.PrimitiveString(edge["route"]) : "auto";

    // ---------------------------------------------------------------- F: automatic side selection (:1238-1359)
    Sides? LegacyAutomaticOneBendSides(JsonObject edge, Box from, Box to)
    {
        var automaticRoute = !edge["via"].Truthy() && (!edge["route"].Truthy() || edge.Str("route") == "auto");
        var automaticFrom = !edge["fromSide"].Truthy() || edge.Str("fromSide") == "auto";
        var automaticTo = !edge["toSide"].Truthy() || edge.Str("toSide") == "auto";
        if (!automaticRoute || !automaticFrom || !automaticTo || StrictEquals(Lane(from), Lane(to))) return null;
        if (from.Cx == to.Cx || from.Cy == to.Cy) return null;
        var verticalFrom = to.Cy < from.Cy ? "top" : "bottom";
        var horizontalTo = to.Cx < from.Cx ? "right" : "left";
        var horizontalFrom = to.Cx < from.Cx ? "left" : "right";
        var verticalTo = to.Cy < from.Cy ? "bottom" : "top";
        foreach (var candidate in (Sides[])[new(verticalFrom, horizontalTo), new(horizontalFrom, verticalTo)])
        {
            var start = Geometry.Anchor(from, candidate.FromSide);
            var end = Geometry.Anchor(to, candidate.ToSide);
            if (OneBendCrossLaneVia(edge, start, end, candidate.FromSide, candidate.ToSide) is not null) return candidate;
        }
        return null;
    }

    // readableAutomaticSides (:1267-1352) is in WorkflowCompilation.Routing.cs.
    Sides? AutomaticOneBendSides(JsonObject edge, Box from, Box to) =>
        V2 ? ReadableAutomaticSides(edge, from, to) : LegacyAutomaticOneBendSides(edge, from, to);

    // ---------------------------------------------------------------- J1: route primitives (:3259-3388)
    double GapYBetween(JsonNode? fromLane, JsonNode? toLane, double bias = 0.5)
    {
        var a = lanes.LaneTop(fromLane) + lanes.LaneHeight(fromLane);
        var b = lanes.LaneTop(toLane);
        return a + (b - a) * bias;
    }

    Span SpanForCols(double? fromCol, double? toCol, double pad = 46, double minimumWidth = 0)
    {
        var start = ColAt(layout.ColXs, fromCol) - pad;
        var end = ColAt(layout.ColXs, toCol) + pad;
        var width = Math.Max(end - start, minimumWidth);
        if (fromCol == toCol && width > end - start) return new(start, width, start + width / 2);
        var cx = (start + end) / 2;
        return new(cx - width / 2, width, cx);
    }

    Span PhaseSpan(JsonObject phase)
    {
        if (layout.PhaseSpans?.Get(phase) is { } run) return new(run.X, run.Width, run.Cx);
        var span = SpanForCols(phase.Num("fromCol"), phase.Num("toCol"), 46, V2 ? Utils.TextUnits(phase.Str("label")) * 5.6 + 8 : 0);
        if (layout.FoldedPhase is not { } folded || !ReferenceEquals(folded.Phase, phase)) return span;
        var width = Math.Min(span.Width, Utils.TextUnits(phase.Str("label")) * 5.6 + 48);
        return new(span.Cx - width / 2, width, span.Cx, lanes.LaneTop(folded.Lane) + 14);
    }

    Span GroupSpan(JsonObject group)
    {
        if (layout.GroupSpans?.Get(group) is { } rail)
            return new(rail.X, rail.Width, rail.X + rail.Width / 2, lanes.LaneTop(group["lane"]) + rail.Top, rail.Height);
        if (V2)
        {
            var (x, width, cx) = ReadableGroupBounds(workflow, group, layout.ColXs, widths);
            return new(x, width, cx);
        }
        return SpanForCols(group.Num("fromCol"), group.Num("toCol"), 50, 0);
    }

    // groupCaptionBox (workflow-compiler.mjs:641-648): the caption mask, at its packed x when the lane's captions were packed.
    Rect GroupCaptionBox(JsonObject group, Span span, double baseline, double? x = null) => new(
        x is { } at ? at : groupCaptionXs.Has(group) ? groupCaptionXs.Get(group) : span.X + GroupLabelInset,
        baseline - GroupLabelMaskAscent, Utils.TextUnits(group.Str("label")) * 5.6, GroupLabelMaskH);

    static List<Pt> SameLaneAutoVia(Pt start, Pt end)
    {
        if (start.X == end.X || start.Y == end.Y) return [];
        var midX = (start.X + end.X) / 2;
        return [new(midX, start.Y), new(midX, end.Y)];
    }

    bool RouteClearsUnrelatedNodes(JsonObject edge, IReadOnlyList<Pt> points, double clearance = 2)
    {
        var endpointIds = new JsSet<string>();
        endpointIds.Add(IdKey(edge["from"]));
        endpointIds.Add(IdKey(edge["to"]));
        var routeExtent = RouteBounds(points);
        var queryBox = new GridBox(routeExtent.MinX - clearance, routeExtent.MaxX + clearance, routeExtent.MinY - clearance, routeExtent.MaxY + clearance);
        foreach (var item in obstacleGrid.Query(queryBox))
        {
            if (item.Kind != "node") continue;
            var node = item.Node!;
            if (endpointIds.Has(IdKey(node.Source["id"]))) continue;
            if (!BoundsOverlap(routeExtent, RectToBounds(node), clearance)) continue;
            for (var index = 0; index < points.Count - 1; index++)
            {
                if (Geometry.SegmentIntersectsRect(new(points[index], points[index + 1]), node, clearance)) return false;
            }
        }
        return true;
    }

    RouteNodeCollision? FirstRouteNodeCollision(JsonObject edge, IReadOnlyList<Pt> points)
    {
        var lastSegment = points.Count - 2;
        foreach (var node in nodes.Values)
        {
            var endpointRole = node.Id == edge.Str("from") ? "source-endpoint" : node.Id == edge.Str("to") ? "target-endpoint" : "unrelated";
            for (var segmentIndex = 0; segmentIndex <= lastSegment; segmentIndex++)
            {
                if (endpointRole == "source-endpoint" && segmentIndex == 0) continue;
                if (endpointRole == "target-endpoint" && segmentIndex == lastSegment) continue;
                double clearancePx = endpointRole == "unrelated" ? 2 : 0;
                var from = points[segmentIndex];
                var to = points[segmentIndex + 1];
                if (Geometry.SegmentIntersectsRect(new(from, to), node, clearancePx))
                    return new(node.Id, endpointRole, segmentIndex, from, to, clearancePx);
            }
        }
        return null;
    }

    List<Pt>? OneBendCrossLaneVia(JsonObject edge, Pt start, Pt end, string? fromSide, string? toSide)
    {
        var fromVertical = fromSide is "top" or "bottom";
        var toVertical = toSide is "top" or "bottom";
        if (fromVertical == toVertical) return null;

        var corner = fromVertical ? new Pt(start.X, end.Y) : new Pt(end.X, start.Y);
        var points = Geometry.NormalizeRoutePoints([start, corner, end]);
        if (points.Count != 3 || !Geometry.RouteHonorsEndpointSides(points, fromSide, toSide)) return null;

        var segmentsAreReadable = Enumerable.Range(0, points.Count - 1).All(index =>
            Js.Hypot(points[index + 1].X - points[index].X, points[index + 1].Y - points[index].Y) >= 8);
        if (!segmentsAreReadable || !RouteClearsUnrelatedNodes(edge, points)) return null;
        return points[1..^1];
    }

    // ---------------------------------------------------------------- K1 predicates (:3776-3791)
    bool IsReadableAutomaticRoute(JsonObject edge) => V2 && edge["via"] is not JsonArray && !edge.ContainsKey("channelX") && !edge.ContainsKey("channelY")
        && (!edge["route"].Truthy() || edge.Str("route") == "auto");

    bool IndependentAutomaticRoute(JsonObject edge) => V2 && !edge["via"].Truthy() && !edge.ContainsKey("channelX") && !edge.ContainsKey("channelY")
        && !edge["labelAt"].Truthy()
        && (!edge["route"].Truthy() || edge.Str("route") == "auto")
        && (!edge["fromSide"].Truthy() || edge.Str("fromSide") == "auto")
        && (!edge["toSide"].Truthy() || edge.Str("toSide") == "auto");

    // ---------------------------------------------------------------- K3: routeVia (:4305-4364); readablePresetVia is in .Pins.cs, K2 in .Routing.cs
    // Returns `edge.via` itself (:4315): the same authored points, never mutated.
    List<Pt> RouteVia(JsonObject edge, Box from, Box to, Pt start, Pt end, string fromSide, string toSide, bool validateReadablePreset = true)
    {
        if (edge["via"].Truthy()) return [.. edge["via"].AsArrayOrEmpty().Select(J.PtOf)];
        var hasCoordinatePins = edge.ContainsKey("channelX") || edge.ContainsKey("channelY");
        if (V2 && edge["route"].Truthy() && edge.Str("route") != "auto" && !hasCoordinatePins && validateReadablePreset)
            return ReadablePresetVia(edge, from, to, start, end, fromSide, toSide);
        switch (RouteOrAuto(edge))
        {
            case "straight":
                return [];
            case "drop":
            {
                var y = edge.Num("channelY") ?? GapYBetween(Lane(from), Lane(to), edge.Num("bias") ?? 0.5);
                return [new(start.X, y), new(end.X, y)];
            }
            case "outside-right":
            {
                var x = edge.Num("channelX") ?? layout.LaneX + layout.LaneW + 12;
                return [new(x, start.Y), new(x, end.Y)];
            }
            case "return-left":
            {
                var x = edge.Num("channelX") ?? Math.Min(from.X, to.X) - 28;
                return [new(x, start.Y), new(x, end.Y)];
            }
            case "bottom-channel":
            {
                var y = edge.Num("channelY") ?? Math.Max(from.Y + from.Height, to.Y + to.Height) + 32;
                return [new(start.X, y), new(end.X, y)];
            }
            case "up-channel":
            {
                var y = edge.Num("channelY") ?? Math.Min(from.Y, to.Y) - 28;
                return [new(start.X, y), new(end.X, y)];
            }
            default:
            {
                if (V2)
                {
                    var channelX = edge.Num("channelX");
                    var channelY = edge.Num("channelY");
                    if (edge.ContainsKey("channelX") && edge.ContainsKey("channelY"))
                        return [new(channelX ?? double.NaN, start.Y), new(channelX ?? double.NaN, channelY ?? double.NaN), new(end.X, channelY ?? double.NaN)];
                    if (edge.ContainsKey("channelX")) return [new(channelX ?? double.NaN, start.Y), new(channelX ?? double.NaN, end.Y)];
                    if (edge.ContainsKey("channelY")) return [new(start.X, channelY ?? double.NaN), new(end.X, channelY ?? double.NaN)];
                    return ReadableAutomaticVia(edge, from, to, start, end, fromSide, toSide);
                }
                if (StrictEquals(Lane(from), Lane(to))) return SameLaneAutoVia(start, end);
                if (OneBendCrossLaneVia(edge, start, end, fromSide, toSide) is { } oneBendVia) return oneBendVia;
                var y = GapYBetween(Lane(from), Lane(to), edge.Num("bias") ?? 0.5);
                return [new(start.X, y), new(end.X, y)];
            }
        }
    }

    Sides EdgeSides(JsonObject edge)
    {
        var from = NodeOf(edge.Str("from"));
        var to = NodeOf(edge.Str("to"));
        var resolved = V2 ? readableSideCache.Get(edge) : null;
        if (resolved is not null) return resolved;
        if (ReturnRank(edge) >= 0) return new("bottom", layoutFeedback.ReturnFan!.Side);
        if (AutomaticOneBendSides(edge, from!, to!) is { } oneBendSides) return oneBendSides;
        if (V2 && layout.ChannelLabelEdgeKeys?.Has(StableValueKey(edge)) == true && !edge["fromSide"].Truthy() && !edge["toSide"].Truthy())
            return new("top", "top");
        return new(
            Geometry.ChosenSide(edge.Str("fromSide"), Geometry.LegacyDefaultFromSide(from!, to!)),
            Geometry.ChosenSide(edge.Str("toSide"), Geometry.LegacyDefaultToSide(from!, to!)));
    }

    // ---------------------------------------------------------------- K7 (:4936-4943) and K8 (:5061-5152)
    bool IsReadableControlledRoute(JsonObject edge) => V2 && (edge["via"] is JsonArray || edge.ContainsKey("channelX") || edge.ContainsKey("channelY")
        || (edge["route"].Truthy() && edge.Str("route") != "auto"));

    SpatialGrid<ObstacleItem> NodeGrid()
    {
        var grid = SpatialGrid<ObstacleItem>.Create(OBSTACLE_CELL);
        foreach (var node in nodes.Values) grid.Insert(RectToBounds(node), new ObstacleItem { Kind = "node", Node = node, Bounds = RectToBounds(node) });
        return grid;
    }

    static void IndexRoute(SpatialGrid<ObstacleItem> grid, JsonObject edge, RoutedPath routed, int sequence, Rect? rect)
    {
        var bounds = RouteBounds(routed.Points);
        grid.Insert(bounds, new ObstacleItem { Kind = "route", Edge = edge, Routed = routed, Sequence = sequence, Bounds = bounds });
        if (rect is { } label) grid.Insert(RectToBounds(label), new ObstacleItem { Kind = "label", Edge = edge, Rect = label, Sequence = sequence });
    }

    // Registering a routed path also publishes it and the routing-measured label
    // box to the grid.
    RoutedPath RegisterRouted(JsonObject edge, RoutedPath routed)
    {
        pathCache.Set(edge, routed);
        // Repair suggestions need the rendered label even on a partial plan.
        // Publish only the offset-free box that routing measured.
        var drawn = edgeIndexByEdge.Has(edge) ? LabelRectFor(edge, edgeIndexByEdge.Get(edge)) : null;
        var published = drawn is null ? null : CandidateLabelRect(edge, routed.Points);
        IndexRoute(obstacleGrid, edge, routed, obstacleSequence++, published);
        foreach (var point in routed.Points) rightmostRoutedEdge = Math.Max(rightmostRoutedEdge, point.X);
        foreach (var end in (string[])["from", "to"])
        {
            var nodeId = edge[end];
            if (nodeId is null) continue;
            var byEdge = nodeRoutes.Get(IdKey(nodeId));
            if (byEdge is null) { byEdge = new(); nodeRoutes.Set(IdKey(nodeId), byEdge); }
            byEdge.Set(edge, routed);
        }
        if (published is { } label) rightmostRoutedEdge = Math.Max(rightmostRoutedEdge, label.X + label.Width);
        return routed;
    }

    // A through route may cross an intervening exception lane. A turn
    // beyond both endpoints, inside that lane, is an avoidable detour.
    bool DetoursIntoException(JsonObject edge, Box from, Box to, List<Pt> points)
    {
        if (edge.Str("role") == "error" || points.Count < 3 || layout.ColumnFrames is not null) return false;
        return workflow.Lanes.Where(lane => lane.Str("variant") == "exception").Any(lane =>
        {
            double top = lanes.LaneTop(lane["id"]), bottom = top + lanes.LaneHeight(lane["id"]);
            if (Math.Max(from.Cy, to.Cy) >= top && Math.Min(from.Cy, to.Cy) <= bottom) return false;
            return points.Any(point => point.Y > top && point.Y < bottom && point.X > layout.LaneX && point.X < LaneRight);
        });
    }

    // pathFor(edge, automaticPlan = null): the readable branches (:5087-5114) take the controlled route (K7, .Pins.cs) and the
    // automatic plan (a reserved straight preview, or readableAutomaticRoute); the non-readable branch (:5115-5125) routes v1 edges
    // and any controlled v2 edge readableControlledRoute returns null for.
    RoutedPath PathFor(JsonObject edge, Plan? automaticPlan = null)
    {
        if (pathCache.Get(edge) is { } cached) return cached;
        var from = NodeOf(edge.Str("from"));
        var to = NodeOf(edge.Str("to"));
        if (layout.Channels is { } channels)
        {
            var channel = SideChannels.Route(channels.Get(edge)!, from!, to!);
            readableSideCache.Set(edge, new(channel.FromSide!, channel.ToSide!));
            return RegisterRouted(edge, new RoutedPath(Geometry.PolylinePath(channel.Points), channel.Points, channel.Label));
        }
        if (IsReadableControlledRoute(edge) && ReadableControlledRoute(edge, from!, to!) is { } controlled)
        {
            readableSideCache.Set(edge, new(controlled.FromSide, controlled.ToSide));
            return RegisterRouted(edge, new RoutedPath(Geometry.PolylinePath(controlled.Points), controlled.Points));
        }
        var ports = automaticPorts.Get(edge);
        var (fromSide, toSide) = EdgeSides(edge);
        if (IsReadableAutomaticRoute(edge))
        {
            var planned = automaticPlan ?? ReadableAutomaticRoute(edge, from!, to!, new(fromSide, toSide), ports);
            // Only committed routes count, never a straight reservation preview.
            if (layoutFeedback.TrackProbe is { } tracks && (planned.Crowded || DetoursIntoException(edge, from!, to!, planned.Points)))
                tracks.Index ??= sourceEdges.Get(edge);
            readableSideCache.Set(edge, new(planned.FromSide, planned.ToSide));
            return RegisterRouted(edge, new RoutedPath(Geometry.PolylinePath(planned.Points), planned.Points));
        }
        var start = ports?.From ?? Geometry.Anchor(from!, fromSide);
        var end = ports?.To ?? Geometry.Anchor(to!, toSide);
        List<Pt> authoredPoints = [start, .. RouteVia(edge, from!, to!, start, end, fromSide, toSide), end];
        var hasAbsoluteRoutePins = edge["via"] is JsonArray || edge.ContainsKey("channelX") || edge.ContainsKey("channelY");
        var points = V2 && !hasAbsoluteRoutePins ? Geometry.NormalizeRoutePoints(authoredPoints) : authoredPoints;
        return RegisterRouted(edge, new RoutedPath(Geometry.PolylinePath(points), points));
    }

    LabelRect? LabelRectFor(JsonObject edge, int relationIndex)
    {
        if (!edge["label"].Truthy() || !Has(edge.Str("from")) || !Has(edge.Str("to"))) return null;
        var routed = PathFor(edge);
        Pt? settled = settledSlides is { } slides && slides.Has(edge) ? slides.Get(edge) : null;
        if (labelRectCache.Get(routed) is { } cached && (settled is not { } at || (cached.Lx == at.X && cached.Ly == at.Y))) return cached;
        var point = settled ?? WorkflowEdgeLabelPoint(edge, routed.Points);
        LabelRect rect;
        if (routed.Label is { } own)
            rect = new LabelRect
            {
                Relation = edge, RelationIndex = relationIndex, Label = edge.Str("label"), CaptionBox = true,
                X = own.X, Y = own.Y, Width = own.Width, Height = own.Height, Lx = own.Lx, Ly = own.Ly, Lines = own.Parts,
            };
        else
        {
            var caption = CaptionBox(edge, point);
            rect = new LabelRect
            {
                Relation = edge, RelationIndex = relationIndex, Label = edge.Str("label"), CaptionBox = true,
                X = caption.Rect.X, Y = caption.Rect.Y, Width = caption.Rect.Width, Height = caption.Rect.Height, Lx = caption.Lx, Ly = caption.Ly,
                Lines = caption.Parts, Leading = caption.Leading,
            };
        }
        labelRectCache.Set(routed, rect);
        return rect;
    }
}
