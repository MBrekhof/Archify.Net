using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-compiler.mjs at v3.3.5: compileArchitecture as one object per render. Upstream's factories
// (createBoundaryLayout, createArchitectureComposition, createPlacementPasses, createRouteRefinements,
// createArchitectureValidator, createArchitectureOutput) share the compiler's locals and its `state` through closures; here
// they are partial files of this class and the locals are fields. The repair-only members (componentCapacitySize,
// labelRepairDiagnostics, verifyLabelAnchorRelease, frameRepairSceneFits, referenceLabelGeometry, endpointRoute,
// finishedLabels, repairDiagnostics, enclosures, predictedEnclosures, hasValidFixedLegendLayout) are C14 (PORT-032).
public sealed partial class ArchitectureCompiler
{
    readonly RenderContext ctx;
    readonly JsonObject arch;
    readonly JsonObject meta;
    readonly string? locale;
    readonly GridSpec? grid;
    // `process.env.ARCHIFY_QUALITY_PROFILE || arch.meta?.quality_profile`: the effective profile the caller passes.
    readonly string? qualityProfile;
    readonly bool auto;
    readonly bool whollyInferred;
    const double automaticLabelOwnershipMargin = 4;
    readonly bool requiresNestedBoundaryMembership;
    readonly bool fitInferredBoundaryNesting;
    readonly bool enforcesBoundaryTitleComposition;
    // Change-marked reviews also keep routes off boundary titles (and their change
    // badge) even without a quality profile; unmarked diagrams keep legacy titles.
    readonly bool changeMarkedDiagram;
    readonly ChangeReview changeReview;
    // `measurements`: every authored component with its size, the auto placement input and its positions.
    readonly List<(JsonObject Component, double Width, double Height)> sizedComponents = [];
    readonly JsonObject? placementInput;
    readonly JsMap<string, Pt>? automaticPositions;
    readonly JsMap<string, Box> components = new();
    readonly JsMap<string, double> componentSteps = new();
    readonly List<LegendEntry> architectureLegendEntries;
    readonly List<JsonObject> connections;
    readonly JsSet<string> routedEndpointIds = new();
    readonly bool inferredStructure;
    readonly JsMap<string, Box>? inferredBoxes;
    readonly List<DirectedColumnGroup> columnGroups;
    readonly List<SharedSink> sharedSinks;
    readonly bool largeScene;
    readonly int placementRouteLimit;
    // `state`: the raw boundaries and the router the passes replace, the shared placement route budget, the routed
    // candidate counters and the automatic composition.
    List<ArchBoundary> rawBoundaries;
    Router router;
    int remainingPlacementRoutes;
    int routedFrameLaneCandidates;
    int routedStructuredCandidates;
    int routedAuthoredSideCandidates;
    int routedPinnedLabelCandidates;
    ArchScene? automaticComposition;
    readonly ArchScene composition;
    readonly double[] viewBox;
    readonly JsMap<JsonObject, LabelRect> labelBoxes = new();

    public ArchitectureCompiler(RenderContext ctx)
    {
        this.ctx = ctx;
        arch = ctx.Diagram;
        meta = ctx.Meta!;
        locale = meta.Str("locale");
        grid = Grid.GridLayout(arch);
        var legendCatalog = new[] { "frontend", "backend", "database", "cloud", "security", "messagebus", "external" }
            .Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.architecture.{kind}"))).ToList();

        auto = arch["layout"].Str("mode") == "auto";
        qualityProfile = ctx.Options.Quality?.Name() ?? (string.IsNullOrEmpty(meta.Str("quality_profile")) ? null : meta.Str("quality_profile"));
        whollyInferred = auto && !meta["viewBox"].Truthy() && arch["components"].AsArrayOrEmpty().All(component => !((component as JsonObject)?["pos"]).Truthy());
        requiresNestedBoundaryMembership = meta.Str("engineering_profile") == "deployment-ownership";
        fitInferredBoundaryNesting = auto && requiresNestedBoundaryMembership && !meta["viewBox"].Truthy()
            && arch["components"].AsArrayOrEmpty().All(c => !((c as JsonObject)?["pos"]).Truthy());
        foreach (var node in arch["components"].AsArrayOrEmpty())
        {
            var c = (JsonObject)node!;
            var (w, h) = c["size"] is JsonArray size ? (size[0]!.D(), size[1]!.D())
                : auto ? AutomaticComponentSize(c) : (Layout.DefaultW, Layout.DefaultH);
            sizedComponents.Add((c, w, h));
        }
        if (auto)
        {
            // `{ ...arch, components: sizedComponents.map(([c, size]) => ({ ...c, size })) }`
            placementInput = new JsonObject();
            foreach (var (key, value) in arch) placementInput[key] = value?.DeepClone();
            placementInput["components"] = new JsonArray([.. sizedComponents.Select(entry =>
            {
                var copy = (JsonObject)entry.Component.DeepClone();
                copy["size"] = entry.Component["size"] is { } authored ? authored.DeepClone() : new JsonArray(entry.Width, entry.Height);
                return (JsonNode?)copy;
            })]);
            automaticPositions = AutomaticPlacement.AutomaticComponentPositions(placementInput);
        }
        foreach (var (c, w, h) in sizedComponents) components.Set(c.Str("id") ?? "undefined", MeasureComponent(c, w, h));
        enforcesBoundaryTitleComposition = !string.IsNullOrEmpty(meta.Str("quality_profile"));
        changeMarkedDiagram = arch["components"].AsArrayOrEmpty().Concat(arch["connections"].AsArrayOrEmpty())
            .Concat(arch["boundaries"].AsArrayOrEmpty()).Any(item => ChangeMarks.IsChangeMarked(item as JsonObject));

        connections = arch["connections"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        for (var index = 0; index < connections.Count; index++)
        {
            var conn = connections[index];
            if (conn.Str("from") is { } from && !componentSteps.Has(from)) componentSteps.Set(from, index);
            if (conn.Str("to") is { } to && !componentSteps.Has(to)) componentSteps.Set(to, index + 1);
        }
        var componentIndex = 0;
        foreach (var node in arch["components"].AsArrayOrEmpty())
        {
            if (node.Str("id") is { } id && !componentSteps.Has(id)) componentSteps.Set(id, componentIndex);
            componentIndex++;
        }

        changeReview = ChangeMarks.ChangeReviewFor(arch["components"].AsArrayOrEmpty(), arch["connections"].AsArrayOrEmpty(),
            arch["boundaries"].AsArrayOrEmpty());
        architectureLegendEntries = [
            .. ChangeMarks.ReviewLegendEntries(changeReview, Legend.ResolveLegend(meta.Obj("legend"), legendCatalog,
                components.Values.Select(component => component.Source.Str("type")).OfType<string>()), meta.Obj("legend"),
                legendCatalog.Select(entry => entry.Kind)),
            .. ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale),
        ];

        rawBoundaries = BoundsFor(components);
        var routingFrames = ForRouting(rawBoundaries);

        inferredStructure = whollyInferred && connections.All(conn => HasAutomaticRouteGeometry(conn)
            && new[] { "fromSide", "toSide" }.All(key => !conn[key].Truthy() || conn.Str(key) == "auto")
            && !Geometry.HasAuthoredLabelPlacement(conn));
        inferredBoxes = inferredStructure ? components.Clone() : null;
        columnGroups = inferredBoxes is not null && rawBoundaries.Count == 0 ? AutomaticPlacement.DirectedColumns(inferredBoxes, connections) : [];
        sharedSinks = columnGroups.SelectMany(group => group.SharedSinks).ToList();

        var routable = new JsMap<string, Box>();
        foreach (var (id, box) in components.Entries)
            if (Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height)) routable.Set(id, box);
        router = MakeRouter(routable);

        // The ordinary placement passes share this allowance. Larger scenes
        // already spend more on each routing call.
        largeScene = components.Count >= 24 || connections.Count >= 28;
        const int largeSceneRouteBudget = 4;
        const int ordinaryRouteBudget = 12;
        placementRouteLimit = largeScene ? largeSceneRouteBudget : ordinaryRouteBudget;
        remainingPlacementRoutes = placementRouteLimit;
        routedFrameLaneCandidates = 0;
        routedStructuredCandidates = 0;
        routedAuthoredSideCandidates = 0;
        routedPinnedLabelCandidates = 0;
        if (automaticPositions is not null && !meta["viewBox"].Truthy()) PlaceCrossedLeaves(routable, routingFrames);
        foreach (var id in routable.Keys) routedEndpointIds.Add(id);

        automaticComposition = ChooseAutomaticPlacement();
        var placedComposition = automaticComposition is not null ? FinishAutomaticLabels(automaticComposition)
            : RepairFixedCanvasLabels(FixedCanvasComposition(ResolveConnectionComposition(components, PathFor, rawBoundaries)));

        var compactedComposition = CompactLateralSubtrees(CompactJunctions(ReserveFacingLabelSpace(ImproveFrameLanes(
            AlignNearlyFacingCards(SimplifyFinishedComposition(placedComposition, router))))));
        var structuredReflow = ReflowSmallDiagrams(compactedComposition);
        var directReflow = ReflowSmallDiagrams(structuredReflow, direct: true);

        // Keep a coordinated column or fold intact. A direct shortcut only protects
        // the links it straightened and the number of remaining blocked links.
        var settledComposition = ReferenceEquals(structuredReflow, compactedComposition)
            ? BalanceFanOutPlacement(directReflow,
                ReduceDenseCrossings(directReflow, !ReferenceEquals(directReflow, structuredReflow) ? structuredReflow : null))
            : new Placed(directReflow, router);

        var structuredPlacement = FreeLoopSpine(RefineStructuredPlacement(HarmonizeColumnWidths(settledComposition)));
        var authoredSides = RefineAuthoredSidePlacement(structuredPlacement.Next, structuredPlacement.Candidate);
        var (placedRoutes, compositionRouter) = ReducePinnedLabelCrossings(authoredSides.Next, authoredSides.Candidate);

        // Preserve the routing contract of manually placed diagrams.
        // Run incident repairs after placement so they cannot change how boxes are ranked.
        var finishedRoutes = auto
            ? SimplifyFinishedComposition(placedRoutes, compositionRouter, tryIncidentRepairs: true)
            : placedRoutes;
        var finished = new Placed(finishedRoutes, compositionRouter);

        var refinedFaces = RefineAuthoredFaceOrder(finished);
        var refinedRoutes = auto ? RetryCompactFanOut(refinedFaces) : refinedFaces;
        var (finalComposition, finishedRouter) = ClearPinnedLabelRoutes(refinedRoutes);
        composition = finalComposition;
        router = finishedRouter;
        foreach (var (id, box) in composition.Boxes.Entries) components.Set(id, box);
        viewBox = composition.ViewBox;
        foreach (var rect in composition.Labels) labelBoxes.Set(rect.Relation, rect);
    }

    (double Width, double Height) AutomaticComponentSize(JsonObject c)
    {
        var hasDrilldown = SvgAttrs.ResolveNodeDrilldowns(c["drilldowns"], c["href"], c["label"]).Count > 0;
        var titleFont = ScalableComponentText(c.Str("label")) ? 12 : 11;
        var sublabelFont = ScalableComponentText(c.Str("sublabel") ?? "")
            ? ComponentTextFit.SublabelScalable : ComponentTextFit.SublabelPreferred;
        var titleInset = Math.Max(ComponentTextFit.TitleCornerClearance,
            Layout.DefaultW - BrandMarks.BrandLabelFitWidth(ctx.Brands.BrandMarkFor(c), Layout.DefaultW));
        var width = Math.Ceiling(Math.Max(Math.Max(Math.Max(
            Layout.DefaultW,
            TextFit.MinimumNodeTextWidth(c.Str("label"), titleFont) + titleInset + NodeTextFit.HorizontalPadding),
            TextFit.MinimumNodeTextWidth(c.Str("sublabel"), sublabelFont) + NodeTextFit.HorizontalPadding),
            TextFit.MinimumNodeTextWidth(c.Str("tag"), ComponentTextFit.TagPreferred)
                + (hasDrilldown ? 2 * ComponentTextFit.DrilldownInset : NodeTextFit.HorizontalPadding)));
        // Leave space for neighboring cards and routes. Text that cannot fit at the
        // legible minimum within this width still gets the usual overflow diagnostics.
        const double maxAutomaticComponentWidth = 256;
        return (Math.Min(width, maxAutomaticComponentWidth),
            c["sublabel"].Truthy() && (c["tag"].Truthy() || hasDrilldown) ? 72 : Layout.DefaultH);
    }

    // ---- Measure components from resolved coordinates ----------------------------
    Box MeasureComponent(JsonObject c, double w, double h) => MeasureComponent(c, w, h, automaticPositions);

    Box MeasureComponent(JsonObject c, double w, double h, JsMap<string, Pt>? positions)
    {
        var (x, y) = positions is not null ? positions.Get(c.Str("id") ?? "undefined") : Grid.ResolveComponentPos(c, grid);
        return new Box { Id = c.Str("id") ?? "undefined", X = x, Y = y, Width = w, Height = h, Source = c, Brand = ctx.Brands.BrandMarkFor(c) };
    }

    bool PreservesDirectedColumns(JsMap<string, Box> boxes) =>
        sharedSinks.All(sink => sink.Parents.Any(parent => boxes.Get(parent)!.Cx <= boxes.Get(sink.Id)!.Cx));

    Router MakeRouter(JsMap<string, Box> boxes, List<ArchBoundary>? boundaries = null, RouterOptions? routingOptions = null)
    {
        boundaries ??= rawBoundaries;
        JsMap<string, double>? acceptedProblems = null;
        return Routing.CreateArchitectureRouter(boxes, connections, ForRouting(boundaries), meta["viewBox"].Truthy(), (before, after) =>
        {
            acceptedProblems ??= LabelProblems(ResolveConnectionComposition(boxes, before, boundaries));
            var candidateProblems = LabelProblems(ResolveConnectionComposition(boxes, after, boundaries));
            if (!PreservesLabels(acceptedProblems, candidateProblems)) return false;
            acceptedProblems = candidateProblems;
            return true;
        }, automaticPlacement: automaticPositions is not null, routingOptions);
    }

    // The shared placement allowance: null once it is spent.
    Router? RoutePlacement(JsMap<string, Box> boxes, List<ArchBoundary>? bounds = null, RouterOptions? options = null)
    {
        if (remainingPlacementRoutes == 0) return null;
        remainingPlacementRoutes -= 1;
        return MakeRouter(boxes, bounds, options);
    }

    int CountRoutedPlacementCandidates() => placementRouteLimit - remainingPlacementRoutes + routedFrameLaneCandidates
        + routedStructuredCandidates + routedAuthoredSideCandidates + routedPinnedLabelCandidates;

    bool CanRoute(JsonObject conn) =>
        conn.Str("from") is { } from && routedEndpointIds.Has(from) && conn.Str("to") is { } to && routedEndpointIds.Has(to);

    // `{ points: [] }` for a relationship the router cannot draw; its `d` reads `undefined` in a template.
    RoutedPath PathFor(JsonObject conn) => CanRoute(conn) ? router.PathFor(conn) : new RoutedPath("undefined", []);

    bool ValidatesCandidateScene(ArchScene scene, RouteSource candidate, Func<Diagnostic, bool>? allowDiagnostic = null) =>
        SceneValidationDiagnostics(scene, candidate).All(allowDiagnostic ?? (_ => false));

    IReadOnlyList<Diagnostic> SceneValidationDiagnostics(ArchScene scene, RouteSource candidate)
    {
        try
        {
            ctx.Diagnostics.WithIsolatedRecording(() => { ValidateScene(scene, candidate); return 0; });
            return [];
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            return error.Diagnostics;
        }
    }

    public void ValidateArchitecture() => ValidateScene(composition, RouteSource.Of(router));
}
