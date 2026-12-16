using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-compiler.mjs at v3.3.5: compileArchitecture as one object per render. Upstream's factories
// (createBoundaryLayout, createArchitectureComposition, createPlacementPasses, createArchitectureValidator,
// createArchitectureOutput) share the compiler's locals through closures; here they are partial files of this class and
// the locals are fields. Only the flow without `layout.mode: "auto"` is ported (PORT-022); the automatic placement is C13
// (PORT-031). The repair-only members (componentCapacitySize, labelRepairDiagnostics, verifyLabelAnchorRelease,
// frameRepairSceneFits, referenceLabelGeometry, endpointRoute, finishedLabels, repairDiagnostics, enclosures,
// predictedEnclosures, hasValidFixedLegendLayout) are C14 (PORT-032).
public sealed partial class ArchitectureCompiler
{
    readonly RenderContext ctx;
    readonly JsonObject arch;
    readonly JsonObject meta;
    readonly string? locale;
    readonly GridSpec? grid;
    // `process.env.ARCHIFY_QUALITY_PROFILE || arch.meta?.quality_profile`: the effective profile the caller passes.
    readonly string? qualityProfile;
    readonly bool auto = false;
    readonly bool whollyInferred = false;
    const double automaticLabelOwnershipMargin = 4;
    readonly bool requiresNestedBoundaryMembership;
    readonly bool enforcesBoundaryTitleComposition;
    // Change-marked reviews also keep routes off boundary titles (and their change
    // badge) even without a quality profile; unmarked diagrams keep legacy titles.
    readonly bool changeMarkedDiagram;
    readonly ChangeReview changeReview;
    readonly JsMap<string, Box> components = new();
    readonly JsMap<string, double> componentSteps = new();
    readonly List<LegendEntry> architectureLegendEntries;
    readonly List<JsonObject> connections;
    readonly JsSet<string> routedEndpointIds = new();
    // `state`: the raw boundaries and the router the passes replace.
    readonly List<ArchBoundary> rawBoundaries;
    Router router;
    readonly ArchScene composition;
    readonly double[] viewBox;
    readonly JsMap<JsonObject, LabelRect> labelBoxes = new();

    public ArchitectureCompiler(RenderContext ctx)
    {
        this.ctx = ctx;
        arch = ctx.Diagram;
        meta = ctx.Meta!;
        if (arch["layout"].Str("mode") == "auto") throw new NotSupportedException("layout.mode \"auto\" is ported by PORT-031");
        locale = meta.Str("locale");
        grid = Grid.GridLayout(arch);
        var legendCatalog = new[] { "frontend", "backend", "database", "cloud", "security", "messagebus", "external" }
            .Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.architecture.{kind}"))).ToList();

        qualityProfile = ctx.Options.Quality?.Name() ?? (string.IsNullOrEmpty(meta.Str("quality_profile")) ? null : meta.Str("quality_profile"));
        requiresNestedBoundaryMembership = meta.Str("engineering_profile") == "deployment-ownership";
        // ponytail: automaticComponentSize and automaticComponentPositions size and place components of `layout.mode: "auto"`
        // (C13, PORT-031); here every component keeps its size or the default card and its authored position.
        foreach (var node in arch["components"].AsArrayOrEmpty())
        {
            var c = (JsonObject)node!;
            var (w, h) = c["size"] is JsonArray size ? (size[0]!.D(), size[1]!.D()) : (Layout.DefaultW, Layout.DefaultH);
            components.Set(c.Str("id") ?? "undefined", MeasureComponent(c, w, h));
        }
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

        var routable = new JsMap<string, Box>();
        foreach (var (id, box) in components.Entries)
            if (Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height)) routable.Set(id, box);
        router = MakeRouter(routable);
        // ponytail: the large-scene route budget, the crossed-leaf / crossed-sink / facing-frame placements and their routing
        // counters run for automatic positions only (compiler:162-214, C13, PORT-031).
        foreach (var id in routable.Keys) routedEndpointIds.Add(id);

        var automaticComposition = ChooseAutomaticPlacement();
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
        // ponytail: with `auto`, incident repairs run here (simplifyFinishedComposition with tryIncidentRepairs) and
        // retryCompactFanOut after the face order: C13 (PORT-031).
        var finished = new Placed(placedRoutes, compositionRouter);
        var refinedFaces = RefineAuthoredFaceOrder(finished);
        var (finalComposition, finishedRouter) = ClearPinnedLabelRoutes(refinedFaces);
        composition = finalComposition;
        router = finishedRouter;
        foreach (var (id, box) in composition.Boxes.Entries) components.Set(id, box);
        viewBox = composition.ViewBox;
        foreach (var rect in composition.Labels) labelBoxes.Set(rect.Relation, rect);
    }

    // ---- Measure components from resolved coordinates ----------------------------
    Box MeasureComponent(JsonObject c, double w, double h)
    {
        var (x, y) = Grid.ResolveComponentPos(c, grid);
        return new Box { Id = c.Str("id") ?? "undefined", X = x, Y = y, Width = w, Height = h, Source = c, Brand = ctx.Brands.BrandMarkFor(c) };
    }

    Router MakeRouter(JsMap<string, Box> boxes, List<ArchBoundary>? boundaries = null)
    {
        boundaries ??= rawBoundaries;
        JsMap<string, double>? acceptedProblems = null;
        // ponytail: routingOptions and automaticPlacement are C13 (PORT-031): the router runs with its fixed-canvas options.
        return Routing.CreateArchitectureRouter(boxes, connections, ForRouting(boundaries), meta["viewBox"].Truthy(), (before, after) =>
        {
            acceptedProblems ??= LabelProblems(ResolveConnectionComposition(boxes, before, boundaries));
            var candidateProblems = LabelProblems(ResolveConnectionComposition(boxes, after, boundaries));
            if (!PreservesLabels(acceptedProblems, candidateProblems)) return false;
            acceptedProblems = candidateProblems;
            return true;
        });
    }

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
