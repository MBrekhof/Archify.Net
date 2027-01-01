using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-compiler.mjs at v3.5.0: compileArchitecture as one object per render. Upstream's factories
// (createBoundaryLayout, createArchitectureComposition, createPlacementPasses, createRouteRefinements,
// createArchitectureValidator, createArchitectureOutput) share the compiler's locals and its `state` through closures; here
// they are partial files of this class and the locals are fields. The repair-only members (compiler:307-463) are the
// object validateWithRepairs (ArchitectureRepairs.cs) and the reference probes read: IRepairCompiled.
//
// What a proposal of the chooser (ArchitectureChoice.cs) asks for: `{ placementStrategy, alternateAxis, prepared, placementMemo }`.
sealed record CompileOptions(string? Strategy = null, bool AlternateAxis = false, PreparedPlacement? Prepared = null, PlacementMemo? Memo = null);

// `placementMemo`: proposals that start from the same cards end in the same drawing.
sealed class PlacementMemo(Dictionary<string, ChoiceRow> cache)
{
    public Dictionary<string, ChoiceRow> Cache { get; } = cache;   // lookup only
    public string? Key;
    public bool Hit;
}

public sealed partial class ArchitectureCompiler : IRepairCompiled
{
    // compileArchitecture returned null: the proposal is a repeat, or its banks have no valid routes.
    sealed class NotPlacedException : Exception;

    readonly RenderContext ctx;
    // `compileArchitecture(arch, { discoverFixes })`: a repair probe's candidate compile passes false.
    readonly bool discoverFixes;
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
    // `Boolean(grid?.columns)`.
    readonly bool adaptiveGrid;
    // Fixed canvases diagnose authored overflow. Fully automatic placement
    // refits the cards as a group before routing. Otherwise keep the anchors
    // and spend only the padding that fits above and to their left.
    readonly bool fitCanvas;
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
    // `channelRows` of the overfull cards measured before placement, by component.
    readonly Dictionary<JsonObject, CardLayout> wrappedRows = [];   // lookup only
    readonly JsMap<string, double> componentSteps = new();
    readonly List<LegendEntry> architectureLegendEntries;
    readonly List<JsonObject> connections;
    // An inferred structure routes and labels its relations in a planned order; everything declared keeps `connections`.
    readonly List<PlannedRelation> plan;
    readonly List<JsonObject> planningOrder;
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
    // `state.router` when the grid (tryGridRoutes) or the shared trunks (tryHubTrunks) planned every route without a Router.
    RouteSource? plannedRoutes;
    RouteSource Routes => plannedRoutes ?? RouteSource.Of(router);
    // `composition.trunks`: relationships share route geometry.
    readonly bool hasTrunks;
    // The initial placement is final: refinePlacement is skipped.
    bool placementSettled;
    int remainingPlacementRoutes;
    int routedFrameLaneCandidates;
    int routedStructuredCandidates;
    int routedAuthoredSideCandidates;
    int routedPinnedLabelCandidates;
    ArchScene? automaticComposition;
    // The finished scene in planning order; `composition` lists the same routes, labels and arrowheads as declared.
    readonly ArchScene planned;
    readonly ArchScene composition;
    readonly double[] viewBox;
    readonly JsMap<JsonObject, LabelRect> labelBoxes = new();

    public ArchitectureCompiler(RenderContext ctx, bool discoverFixes = true) : this(ctx, discoverFixes, new()) { }

    // compileArchitecture for a proposal; null when it has nothing to draw.
    internal static ArchitectureCompiler? TryCreate(RenderContext ctx, CompileOptions options)
    {
        try { return new(ctx, discoverFixes: false, options); }
        catch (NotPlacedException) { return null; }
    }

    internal ArchitectureCompiler(RenderContext ctx, bool discoverFixes, CompileOptions options)
    {
        var (strategy, alternateAxis, prepared, memo) = options;
        this.ctx = ctx;
        this.discoverFixes = discoverFixes;
        arch = ctx.Diagram;
        meta = ctx.Meta!;
        locale = meta.Str("locale");
        (grid, var stations) = Grid.PlanGrid(arch);
        adaptiveGrid = grid?.Columns is not null;
        var legendCatalog = new[] { "frontend", "backend", "database", "cloud", "security", "messagebus", "external" }
            .Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.architecture.{kind}"))).ToList();

        auto = arch["layout"].Str("mode") == "auto";
        qualityProfile = ctx.Options.Quality?.Name() ?? (string.IsNullOrEmpty(meta.Str("quality_profile")) ? null : meta.Str("quality_profile"));
        whollyInferred = auto && !meta["viewBox"].Truthy() && arch["components"].AsArrayOrEmpty().All(component => !((component as JsonObject)?["pos"]).Truthy());
        requiresNestedBoundaryMembership = meta.Str("engineering_profile") == "deployment-ownership";
        fitCanvas = !meta["viewBox"].Truthy() && !whollyInferred;
        foreach (var node in arch["components"].AsArrayOrEmpty())
        {
            var c = (JsonObject)node!;
            var (w, h) = c["size"] is JsonArray size ? (size[0]!.D(), size[1]!.D())
                : auto ? AutomaticComponentSize(c)
                : !adaptiveGrid ? (Layout.DefaultW, Layout.DefaultH)
                : (grid!.CellW is null && c.Num("col") is { } col && grid.Columns!.Get(col) is { } column ? column.Size : Layout.DefaultW,
                    grid.CellH is null && c.Num("row") is { } row && grid.Rows!.Get(row) is { } line ? line.Size : Layout.DefaultH);
            sizedComponents.Add((c, w, h));
        }
        connections = arch["connections"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        var automaticRoutes = connections.All(conn => HasAutomaticRouteGeometry(conn)
            && new[] { "fromSide", "toSide" }.All(key => !conn[key].Truthy() || conn.Str(key) == "auto")
            && !Geometry.HasAuthoredLabelPlacement(conn));
        inferredStructure = whollyInferred && automaticRoutes;
        // Boundaries and loops cannot move to the open side channels. Size
        // their overfull cards before the enclosing frames and ports are built.
        if (prepared is null && inferredStructure && qualityProfile == "showcase" && strategy is not null) WrapOverfullCards();
        var declaredBoundaries = arch["boundaries"].AsArrayOrEmpty().OfType<JsonObject>().ToList();
        if (auto)
        {
            // Retries and repair probes reuse this input. Keep the effective profile
            // separate from the authored metadata that selects legacy boundary geometry.
            // `{ ...arch, qualityProfile, components: sizedComponents.map(([c, size]) => ({ ...c, size })) }`
            placementInput = new JsonObject();
            foreach (var (key, value) in arch) placementInput[key] = value?.DeepClone();
            if (qualityProfile is not null) placementInput["qualityProfile"] = qualityProfile;
            var cards = sizedComponents.Select(entry =>
            {
                var copy = (JsonObject)entry.Component.DeepClone();
                copy["size"] = entry.Component["size"] is { } authored ? authored.DeepClone() : new JsonArray(entry.Width, entry.Height);
                return copy;
            }).ToList();
            // Keep authored order for animation, diagnostics and output.
            if (prepared is null && inferredStructure && qualityProfile == "showcase") cards = AutomaticPlacement.FrameComponentOrder(cards, declaredBoundaries, connections);
            plan = AutomaticPlacement.ConnectionPlan(cards, declaredBoundaries, connections, inferredStructure);
            placementInput["components"] = new JsonArray([.. cards]);
            placementInput["connections"] = new JsonArray([.. plan.Select(entry => entry.Relation.DeepClone())]);
            if (prepared is not null)
            {
                automaticPositions = new();
                foreach (var (id, box) in prepared.Boxes.Entries) automaticPositions.Set(id, new(box.X, box.Y));
            }
            else automaticPositions = AutomaticPlacement.AutomaticComponentPositions(placementInput, balanceFanOut: strategy == "balanced-hub",
                orderFrames: strategy == "packed-frames", alternateAxis: alternateAxis, medianOrder: strategy == "median-ranks", compactLayers: strategy == "compact-layers");
            if (strategy == "wrapped-ranks") WrapRanks(cards, automaticPositions);
        }
        plan ??= AutomaticPlacement.ConnectionPlan([], declaredBoundaries, connections, inferredStructure: false);
        planningOrder = plan.Select(entry => entry.Relation).ToList();
        if (prepared is not null) foreach (var (id, box) in prepared.Boxes.Entries) components.Set(id, box);
        else foreach (var (c, w, h) in sizedComponents) components.Set(c.Str("id") ?? "undefined", MeasureComponent(c, w, h));
        var banks = strategy is "compact-banks" or "paired-banks" or "ordered-banks";
        if (memo is not null && prepared is null && !banks && strategy != "wrapped-ranks"
            && components.Values.All(b => Geometry.IsFinitePoint(b.X, b.Y, b.Width, b.Height)))
        {
            // Wrapped rows follow from the card and its width.
            memo.Key = $"{strategy is not null}|{strategy is null or "balanced-hub"}|" + string.Join('|', components.Values.Select(b =>
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{b.Id.Length}:{b.Id}@{b.X:R},{b.Y:R},{b.Width:R},{b.Height:R},{b.ChannelRows is not null}")));
            if (memo.Hit = memo.Cache.ContainsKey(memo.Key)) throw new NotPlacedException();
        }
        enforcesBoundaryTitleComposition = adaptiveGrid || !string.IsNullOrEmpty(meta.Str("quality_profile"));
        changeMarkedDiagram = arch["components"].AsArrayOrEmpty().Concat(arch["connections"].AsArrayOrEmpty())
            .Concat(arch["boundaries"].AsArrayOrEmpty()).Any(item => ChangeMarks.IsChangeMarked(item as JsonObject));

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
            .. ChangeMarks.ReviewLegendEntries(changeReview, Legend.ResolveVisualLegend(meta.Obj("legend"), legendCatalog,
                components.Values.Select(component => component.Source), Geometry.NodeVisualKind), meta.Obj("legend"),
                legendCatalog.Select(entry => entry.Kind)),
            .. ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale),
        ];

        rawBoundaries = BoundsFor(components);
        // Nested frames can extend past the padding reserved for individual scopes.
        // Shift only overflowing axes before routing against the remeasured frames.
        if (inferredStructure && rawBoundaries.Count > 1
            && RefitBoxesToMargin(components, FrameRects(rawBoundaries), (0, 0), maximumShift: 0) is var refitted && !ReferenceEquals(refitted, components))
        {
            foreach (var (id, box) in refitted.Entries) components.Set(id, box);
            rawBoundaries = BoundsFor(components);
        }
        var routingFrames = ForRouting(rawBoundaries);

        inferredBoxes = inferredStructure ? components.Clone() : null;
        columnGroups = inferredBoxes is not null && rawBoundaries.Count == 0 ? AutomaticPlacement.DirectedColumns(inferredBoxes, planningOrder) : [];
        sharedSinks = columnGroups.SelectMany(group => group.SharedSinks).ToList();

        var routable = new JsMap<string, Box>();
        foreach (var (id, box) in components.Entries)
            if (Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height)) routable.Set(id, box);
        // The bank planners supply their own boxes, ports and routes. A search
        // on the unrelated ranked placement cannot improve any of them.
        plannedRoutes = prepared?.Router;
        router = prepared is null && !banks ? MakeRouter(routable) : null!;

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
        if (prepared is null && !banks && automaticPositions is not null && !meta["viewBox"].Truthy()) PlaceCrossedLeaves(routable, routingFrames);
        foreach (var id in routable.Keys) routedEndpointIds.Add(id);

        // Settled frame plans own their ports and labels. Always run validation.
        if (prepared is not null)
        {
            automaticComposition = ResolveConnectionComposition(components, PathFor, rawBoundaries) with { ChannelFont = prepared.ChannelFont };
            placementSettled = true;
        }
        else if (banks)
        {
            var ordered = strategy != "paired-banks";
            var tight = strategy == "compact-banks";
            if (!connections.All(CanRoute) || (MeasuredChannels(true, SharedRail.None, ordered, tight) ?? MeasuredChannels(true, SharedRail.Right, ordered, tight)
                ?? MeasuredChannels(true, SharedRail.Left, ordered, tight)) is not var (next, candidate)) throw new NotPlacedException();
            (automaticComposition, plannedRoutes, placementSettled) = (next, candidate, true);
        }
        else if (strategy == "wrapped-ranks" && connections.All(CanRoute))
        {
            automaticComposition = FinishAutomaticLabels(ResolveConnectionComposition(components, PathFor, rawBoundaries));
            placementSettled = true;
        }
        else
        {
            automaticComposition = automaticRoutes ? TryGridRoutes(stations, routable.Count) : null;
            if (automaticComposition is null && automaticRoutes && strategy is null or "balanced-hub") automaticComposition = TryHubTrunks();
            hasTrunks = automaticComposition is not null && !adaptiveGrid;
            automaticComposition ??= ChooseAutomaticPlacement();
        }
        planned = placementSettled ? automaticComposition! : RefinePlacement();
        // A single-line title that exceeds its measured rail cannot be
        // repaired by trying another edge order. Measure wrapped cards first.
        var canFold = prepared is null && strategy is null && inferredStructure && qualityProfile == "showcase" && declaredBoundaries.Count == 0
            && !sizedComponents.Any(entry => entry.Component["size"].Truthy()) && connections.Count is > 0 and <= 64
            && connections.All(c => CanRoute(c) && c.Str("from") != c.Str("to"));
        if (canFold && ArchitectureChannels.NeedsTextChannels(planned)
            && MeasuredChannels(paired: false, SharedRail.None, ordered: false, tight: false) is var (folded, channels))
            (planned, plannedRoutes, hasTrunks) = (folded, channels, false);
        // The caption is automatic even when a card or port has a fixed position.
        if (!hasTrunks && auto && !meta["viewBox"].Truthy() && enforcesBoundaryTitleComposition && !changeMarkedDiagram) FinishFrameTitles(planned);
        // Diagnostics, repair paths and serialized output use declaration order.
        composition = !inferredStructure ? planned : planned with
        {
            Routes = planned.Routes.OrderBy(route => route.RelationIndex).ToList(),
            Labels = planned.Labels.OrderBy(label => label.RelationIndex).ToList(),
            Arrowheads = planned.Arrowheads.OrderBy(arrowhead => arrowhead.RelationIndex).ToList(),
        };
        foreach (var (id, box) in composition.Boxes.Entries) components.Set(id, box);
        viewBox = composition.ViewBox;
        foreach (var rect in composition.Labels)
        {
            // A label repair places the mask using the single-line baseline. An
            // edge with stacked text needs its middle baseline in the new mask,
            // including in reports and the editor's anchor.
            if (rect.Lines is not null) rect.Ly = rect.Y + rect.Height / 2 + 3;
            labelBoxes.Set(rect.Relation, rect);
        }
    }

    void WrapOverfullCards()
    {
        for (var index = 0; index < sizedComponents.Count; index++)
        {
            var (c, width, height) = sizedComponents[index];
            var brand = ctx.Brands.BrandMarkFor(c);
            if (c["size"].Truthy()
                || (TextFit.MinimumNodeTextWidth(c.Str("label"), 8) <= BrandMarks.BrandLabelFitWidth(brand, width) - NodeTextFit.HorizontalPadding
                    && TextFit.MinimumNodeTextWidth(c.Str("sublabel"), 10) <= width - NodeTextFit.HorizontalPadding)) continue;
            var card = new Box { Id = c.Str("id")!, Source = c, Width = width, Height = height, Brand = brand };
            if (!LayeredText.StackCardRows(card, 14))
            {
                card.Width = 340;
                if (!LayeredText.StackCardRows(card, 14)) continue;
            }
            wrappedRows[c] = card.ChannelRows!;
            sizedComponents[index] = (c, card.Width, card.Height);
        }
    }

    // Preserve the ranked planner's major axis. Wrap adjacent ranks into
    // serpentine rows to keep the last and first cards of each run close.
    static void WrapRanks(List<JsonObject> ordered, JsMap<string, Pt> positions)
    {
        var cards = ordered.Select(c => (Id: c.Str("id")!, Width: c["size"]![0]!.D(), Height: c["size"]![1]!.D())).ToList();
        var columns = (int)Math.Max(2, Math.Ceiling(Math.Sqrt(cards.Count * 0.8)));
        var spots = cards.Select(c => positions.Get(c.Id)).ToList();
        var alongX = spots.Max(p => p.X) - spots.Min(p => p.X) >= spots.Max(p => p.Y) - spots.Min(p => p.Y);
        Js.Sort(cards, (a, b) =>
        {
            var (p, q) = (positions.Get(a.Id), positions.Get(b.Id));
            var (major, minor) = alongX ? (p.X - q.X, p.Y - q.Y) : (p.Y - q.Y, p.X - q.X);
            return major != 0 ? major : minor;
        });
        var pitch = cards.Max(c => c.Width) + 112;
        var step = cards.Max(c => c.Height) + 116;
        for (var i = 0; i < cards.Count; i++)
        {
            var row = i / columns;
            var col = row % 2 != 0 ? columns - 1 - i % columns : i % columns;
            positions.Set(cards[i].Id, new(48 + col * pitch + (pitch - 112 - cards[i].Width) / 2, 66 + row * step));
        }
    }

    (ArchScene Next, RouteSource Candidate)? MeasuredChannels(bool paired, SharedRail compact, bool ordered, bool tight) =>
        ArchitectureChannels.TextChannels([.. sizedComponents.Select(entry => entry.Component)], connections,
            [.. arch["boundaries"].AsArrayOrEmpty().OfType<JsonObject>()], (boxes, pathFor) => ResolveConnectionComposition(boxes, pathFor),
            ctx.Brands.BrandMarkFor, paired, compact, ordered, tight) is var (next, candidate)
        && !FrameConflicts(next.Boxes, next.Titles.Boundaries) && ValidatesCandidateScene(next, candidate) ? (next, candidate) : null;

    // Plan ports and captions together on the authored rows. Fall back to
    // the general router when a lane cannot be assigned or validated.
    ArchScene? TryGridRoutes(JsMap<JsonObject, CaptionStation>? stations, int routable)
    {
        if (!adaptiveGrid || connections.Count is 0 or > 64 || components.Count > 40 || routable != sizedComponents.Count
            || connections.Any(c => c["width"].Truthy() || c.Str("from") == c.Str("to") || !CanRoute(c))) return null;
        var boxes = new JsMap<string, LayerCard>();
        foreach (var (id, box) in components.Entries) boxes.Set(id, new(box, box.Source.Num("row")!.Value));
        var rows = grid!.Rows!.Values.Select(row => (row.Start, row.Start + row.Size)).ToList();
        if (LayeredRouting.RouteLayers(boxes, rows, stations!, outerLane: false, grid: true, connections, rawBoundaries) is not { } candidate) return null;
        var scene = ResolveConnectionComposition(components, candidate.PathFor, rawBoundaries);
        if (!changeMarkedDiagram) FinishFrameTitles(scene);
        if (!ValidatesCandidateScene(scene, candidate)) return null;
        plannedRoutes = candidate;
        placementSettled = true;
        return scene;
    }

    ArchScene? TryHubTrunks()
    {
        if (!auto || meta["viewBox"].Truthy() || connections.Count > 64 || !connections.All(CanRoute) || components.Count != sizedComponents.Count) return null;
        if (HubTrunks.Plan(components, rawBoundaries, connections, router) is not var (boxes, routes)) return null;
        var scene = FinishAutomaticLabels(ResolveConnectionComposition(boxes, routes.PathFor));
        if (enforcesBoundaryTitleComposition && !changeMarkedDiagram) FinishFrameTitles(scene);
        if (FrameConflicts(boxes, scene.Titles.Boundaries) || !ValidatesCandidateScene(scene, routes)) return null;
        plannedRoutes = routes;
        placementSettled = true;
        return scene;
    }

    ArchScene RefinePlacement()
    {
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
        var resolved = inferredStructure ? ClearBypasses(refinedRoutes) : ClearPinnedLabelRoutes(refinedRoutes);
        var finalPlacement = RecoverWideFrames(resolved.Next) ?? resolved;
        var (finalComposition, finishedRouter) = inferredStructure ? AttachCaptions(finalPlacement) : finalPlacement;
        router = finishedRouter;
        return finalComposition;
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
        return new Box { Id = c.Str("id") ?? "undefined", X = x, Y = y, Width = w, Height = h, Source = c, Brand = ctx.Brands.BrandMarkFor(c),
            ChannelRows = wrappedRows.GetValueOrDefault(c) };
    }

    bool PreservesDirectedColumns(JsMap<string, Box> boxes) =>
        sharedSinks.All(sink => sink.Parents.Any(parent => boxes.Get(parent)!.Cx <= boxes.Get(sink.Id)!.Cx));

    Router MakeRouter(JsMap<string, Box> boxes, List<ArchBoundary>? boundaries = null, RouterOptions? routingOptions = null)
    {
        boundaries ??= rawBoundaries;
        if (adaptiveGrid) routingOptions = (routingOptions ?? new RouterOptions()) with { SpaciousLabels = true, ReadablePorts = true, SpreadLanes = true };
        JsMap<string, double>? acceptedProblems = null;
        return Routing.CreateArchitectureRouter(boxes, planningOrder, ForRouting(boundaries), meta["viewBox"].Truthy(), (before, after) =>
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
        + routedStructuredCandidates + routedAuthoredSideCandidates + routedPinnedLabelCandidates + inheritedPlacementCandidates;

    bool CanRoute(JsonObject conn) =>
        conn.Str("from") is { } from && routedEndpointIds.Has(from) && conn.Str("to") is { } to && routedEndpointIds.Has(to);

    // `{ points: [] }` for a relationship the router cannot draw; its `d` reads `undefined` in a template.
    RoutedPath PathFor(JsonObject conn) => CanRoute(conn) ? Routes.PathFor(conn) : new RoutedPath("undefined", []);

    bool ValidatesCandidateScene(ArchScene scene, RouteSource candidate, Func<Diagnostic, bool>? allowDiagnostic = null) =>
        SceneValidationDiagnostics(scene, candidate).All(allowDiagnostic ?? (_ => false));

    IReadOnlyList<Diagnostic> SceneValidationDiagnostics(ArchScene scene, RouteSource candidate)
    {
        try
        {
            ctx.Diagnostics.WithIsolatedRecording(() => { ValidateScene(scene, candidate, offerOverlapRepairs: false); return 0; });
            return [];
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            return error.Diagnostics;
        }
    }

    // validateArchitecture(originalScene = composition, candidate = state.router, options) (compiler:255).
    public void ValidateArchitecture() => ValidateScene(composition, Routes);

    internal void ValidateArchitecture(Action<List<Diagnostic>>? repairReferences, Action<List<Diagnostic>, IReadOnlyDictionary<Diagnostic, List<OverlapPlacement>>>? repairOverlaps) =>
        ValidateScene(composition, Routes, repairReferences: repairReferences, repairOverlaps: repairOverlaps);

    // ---- The repair-only members (compiler:307-463) ---------------------------------------------------------------------
    internal ArchScene Composition => composition;
    internal string? QualityProfile => qualityProfile;

    // componentCapacitySize: the size at which the card's text fits, probed on a card wide enough to keep its rows unsqueezed.
    internal double[] ComponentCapacitySize(int index, bool heightOverflow)
    {
        var authored = (JsonObject)arch["components"]![index]!;
        var component = composition.Boxes.Get(authored.Str("id") ?? "undefined")!;
        var size = authored.Arr("size")!;
        var (width, height) = (size[0]!.D(), size[1]!.D());
        var probeWidth = Math.Max(256, width);
        var probe = new Box { Id = component.Id, X = component.X, Y = component.Y, Width = probeWidth, Height = heightOverflow ? 60 : height, Source = component.Source, Brand = component.Brand, ChannelRows = component.ChannelRows };
        var rows = ComponentTextRows(probe).Rows;
        double Required(CardRow? row, double font) => row is null ? 0 : TextFit.CardTextWidth(row.Text, font) + probeWidth - row.Limit;
        var nextWidth = Math.Ceiling(new[]
        {
            width, Utils.TextUnits(component.Source.Str("label")) * 6.6 - 8,
            Required(rows.Title, 8), Required(rows.Sublabel, ComponentTextFit.SublabelMinimum), Required(rows.Tag, ComponentTextFit.TagMinimum),
        }.Max());
        return [nextWidth, heightOverflow ? Math.Max(height, 60) : height];
    }

    // hasValidFixedLegendLayout (compiler:330-335): throws the validation failure, as upstream does.
    internal bool HasValidFixedLegendLayout()
    {
        if (!LegendFits(composition, PathFor)
            || (qualityProfile == "showcase" && !MeetsDesktopTextFloor(composition, null))) return false;
        ValidateScene(composition, Routes, offerOverlapRepairs: false);
        return true;
    }

    static readonly string[] LabelDiagnosticCodes =
        ["architecture/connection-label-overlap", "composition/label-route-clearance", "composition/label-gap", "composition/label-canvas-containment"];

    // labelRepairDiagnostics (compiler:337-365): null rejects the pinned label outright.
    internal IReadOnlyList<Diagnostic>? LabelRepairDiagnostics(int index, bool legendMustFit)
    {
        var relation = connections[index];
        var label = labelBoxes.Get(relation);
        var canvas = new Rect(0, 0, viewBox[0], viewBox[1]);
        if (label is null || !RectContains(canvas, label)) return null;
        var ownPoints = PathFor(relation).Points;
        if (ownPoints.Count < 2 || !ownPoints.All(p => Geometry.IsFinitePoint(p.X, p.Y))) return null;
        var ownFinalPath = RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(ownPoints));
        var ownDistance = RouteCrossings.DrawnPathRectClearance(ownFinalPath, label, 20);
        if (!(ownDistance >= Math.Max(2, RoutingGeometry.RouteStrokeWidth(relation) / 2) && ownDistance <= 20)) return null;
        for (var i = 0; i < connections.Count; i++)
        {
            var other = connections[i];
            if (i == index || !CanRoute(other)) continue;
            if (!(RoutingGeometry.RouteLabelDistance(PathFor(other).Points, label, Math.Max(4, ownDistance)) > ownDistance)) return null;
        }
        if (RouteArrowheads(composition.Routes, true).Any(arrowhead => Arrowhead.MaskCoversArrowhead(label, arrowhead.Marker))) return null;
        // Check the final route clearance in text mode too, where validation
        // messages from shared rules do not carry structured subjects.
        if (Geometry.CollectLabelRouteClearance([label],
            composition.Routes.Select(route => new RoutedRelation(route.Points, route.Relation, route.RelationIndex)), 4).Count > 0) return null;
        if (legendMustFit && !LegendFits(composition, PathFor)) return null;

        var problems = SceneValidationDiagnostics(composition, Routes);
        if (problems.Any(problem => problem.Subject.Str("collection") == "connections" && problem.Subject.Num("index") == index
            && LabelDiagnosticCodes.Contains(problem.Code))) return null;
        return problems;
    }

    JsMap<int, LabelRect> LabelsByIndex()
    {
        var labels = new JsMap<int, LabelRect>();
        foreach (var label in composition.Labels) labels.Set(label.RelationIndex!.Value, label);
        return labels;
    }

    static double HalfStroke(JsonObject relation) =>
        RouteProposalClearance.PaintedRouteStrokeWidth(relation, RoutingGeometry.RouteStrokeWidth(relation)) / 2;

    // verifyLabelAnchorRelease (compiler:367-386). `next.relation !== label.relation`: the candidate is a clone, so identity
    // is the released index set (the connections upstream's spread replaced).
    internal bool VerifyLabelAnchorRelease(ArchScene original, IReadOnlySet<int> released)
    {
        ValidateScene(composition, Routes, offerOverlapRepairs: false);
        // Existing labels may sit on their own straight shaft. Check that case against the original below.
        if (DrawnLabelProblems(composition, checkDrawnOwnership: true, allowOwnShaftMask: true).Count > 0) return false;
        var labels = LabelsByIndex();
        var previousPaths = RoundedRoutePaths(original.Routes);
        var nextPaths = RoundedRoutePaths(composition.Routes);
        return LegendFits(composition, PathFor) && FrameEnclosures(components, composition.Titles.Boundaries).Count == 0
            && original.Labels.All(label =>
            {
                var relationIndex = label.RelationIndex!.Value;
                var next = labels.Get(relationIndex);
                if (next is null) return false;
                var distance = RouteCrossings.DrawnPathRectClearance(nextPaths.Get(relationIndex)!, next);
                var oldDistance = RouteCrossings.DrawnPathRectClearance(previousPaths.Get(relationIndex)!, label);
                if (distance < Math.Min(HalfStroke(label.Relation), oldDistance)) return false;
                if (!label.Relation.ContainsKey("labelAt")) return true;
                if (released.Contains(relationIndex)) return distance <= 20;
                return next.Lx == label.Lx && next.Ly == label.Ly && (oldDistance > 20 || distance <= 20);
            });
    }

    // frameRepairSceneFits (compiler:388-410).
    internal bool FrameRepairSceneFits(ArchScene original)
    {
        if (!LegendFits(composition, PathFor) || !MeetsDesktopTextFloor(composition, meta["viewBox"].Truthy() ? null : ReaderMinimumTextPx)) return false;
        var previousPaths = RoundedRoutePaths(original.Routes);
        var paths = RoundedRoutePaths(composition.Routes);
        var labels = LabelsByIndex();
        return original.Labels.All(before =>
        {
            var relationIndex = before.RelationIndex!.Value;
            var label = labels.Get(relationIndex);
            if (label is null) return false;
            var pinned = Geometry.HasAuthoredLabelPlacement(label.Relation);
            var wasPinned = Geometry.HasAuthoredLabelPlacement(before.Relation);
            var fixedAnchor = label.Relation.ContainsKey("labelAt") && before.Relation.ContainsKey("labelAt");
            if (fixedAnchor && (label.Lx != before.Lx || label.Ly != before.Ly)) return false;
            if (!pinned && !wasPinned) return true;
            var clearance = RouteCrossings.DrawnPathRectClearance(paths.Get(relationIndex)!, label);
            var halfStroke = HalfStroke(label.Relation);
            if (!wasPinned || !pinned) return clearance >= halfStroke && clearance <= 20;
            var oldDistance = RouteCrossings.DrawnPathRectClearance(previousPaths.Get(relationIndex)!, before);
            if (clearance < Math.Min(halfStroke, oldDistance)) return false;
            return clearance <= (oldDistance <= 20 ? 20 : oldDistance + 0.5);
        });
    }

    internal int LegendRows => Legend.LegendFootprint(architectureLegendEntries, ArchitectureLegendLayout(composition, []).Width).RowCount;

    // endpointRoute(index) (compiler:424-431).
    public EndpointRoute EndpointRoute(int index)
    {
        var connection = connections[index];
        return new(PathFor(connection).Points, Routes.ConnectionEndpointSide(connection, "source"), Routes.ConnectionEndpointSide(connection, "target"));
    }

    public bool HasVisibleLegend => architectureLegendEntries.Count > 0 && LegendFits(composition, PathFor);

    // referenceProbe's `hasVisibleLegend ?? compiled.hasVisibleLegend` (reference-repair.mjs): architecture's member is a
    // function (architecture-compiler.mjs:432), so the fallback is always truthy. Every architecture call site passes the
    // option (architecture-repairs.mjs:580, :658, :474), so this only applies to a caller that does not.
    bool IRepairCompiled.HasVisibleLegend => true;

    static List<(ArrowheadMarker? Marker, int RelationIndex)> MaskArrowheads(List<LabelArrowhead> arrowheads) =>
        [.. arrowheads.Select(arrowhead => (arrowhead.Marker, arrowhead.RelationIndex!.Value))];

    // referenceLabelGeometry() (compiler:433-455).
    public ReferenceLabelGeometry ReferenceLabelGeometry() => new()
    {
        Paths = RoundedRoutePaths(composition.Routes),
        Labels = LabelsByIndex(),
        ArrowheadMasks = new HashSet<string>(Arrowhead.LabelArrowheadMaskPairs(composition.Labels, MaskArrowheads(RouteArrowheads(composition.Routes, true))), StringComparer.Ordinal),
        HalfStroke = index => HalfStroke(connections[index]),
        CoversOwnBend = (index, rect, halfStroke) =>
        {
            var route = composition.Routes.FirstOrDefault(entry => entry.RelationIndex == index);
            if (route is null) return false;
            var points = Geometry.NormalizeRoutePoints(route.Points);
            var corners = RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(points).Where(segment => segment.Control is not null));
            if (corners.Segments.Count > 0 && RouteCrossings.DrawnPathRectClearance(corners, rect, halfStroke) < halfStroke) return true;
            for (var turnIndex = 0; turnIndex + 2 < points.Count; turnIndex++)
            {
                var (x, y) = points[turnIndex + 1];
                var prev = points[turnIndex];
                var next = points[turnIndex + 2];
                if (Math.Min(Js.Hypot(x - prev.X, y - prev.Y), Js.Hypot(next.X - x, next.Y - y)) < 2
                    && Js.Hypot(Math.Max(Math.Max(rect.X - x, 0), x - rect.X - rect.Width),
                        Math.Max(Math.Max(rect.Y - y, 0), y - rect.Y - rect.Height)) < halfStroke) return true;
            }
            return false;
        },
    };

    // repairDiagnostics / enclosures / predictedEnclosures / finishedLabels (compiler:457-462).
    internal IReadOnlyList<Diagnostic> RepairDiagnostics() => SceneValidationDiagnostics(composition, Routes);
    internal List<(ArchBoundary Frame, Box Box)> Enclosures() => FrameEnclosures(composition.Boxes, composition.Titles.Boundaries);
    internal int PredictedEnclosures(JsMap<string, Box> boxes) => FrameEnclosures(boxes, BoundsFor(boxes)).Count;
    internal List<LabelRect> FinishedLabels() =>
        FinishAutomaticLabels(planned, true, sideOnly: true, canMove: label => !Geometry.HasAuthoredLabelPlacement(label.Relation)).Labels
            .OrderBy(label => label.RelationIndex).ToList();
}
