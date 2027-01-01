using System.Collections;
using System.Text.Json.Nodes;

namespace Archify.Net;

// render-dataflow.mjs:30 `verifyRenderedSvg(candidateSvg, diagram, { complete, onViewportHeightIssue })`.
internal delegate bool DataflowSvgVerifier(string svg, JsonObject diagram, bool complete = false, Action? onViewportHeightIssue = null);

// dataflow-compiler.mjs at v3.3.5: compileDataflow, compileDataflowScene (with the spread-rows fallback),
// compileInferredRows and compileAtRows (attempt, buildWithBypass, tryOptions). `build(rebalancePorts, probe, capture)`
// is one DataflowCompilation; its modules are the partial files DataflowRouting/Labels/Svg/Validation/Proposals.cs.
// `ctx` is the context of `dataflow` (ctx.ForCandidate for a probe's candidate); `discoverFixes` and
// `measureNodeEditGeometry` are compileDataflowScene's options. A null verifier is upstream's absent `verifyRenderedSvg`.
internal sealed class DataflowCompiler(RenderContext ctx, JsonObject dataflow, string? qualityProfile, DataflowSvgVerifier? verifyRenderedSvg,
    bool discoverFixes = true, bool measureNodeEditGeometry = false)
{
    readonly List<JsonObject> nodes = dataflow["nodes"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
    readonly List<JsonObject> flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();

    // The DataflowModelTests seam (plan decision 4); null in every render.
    readonly DataflowModelRecorder? model = DataflowModelRecorder.Current.Value;

    static readonly string[] PinnedFlowFields = ["via", "channelX", "channelY", "labelAt", "labelDx", "labelDy", "labelSegment", "fromSide", "toSide"];

    // :18-44 compileDataflow.
    public string Compile()
    {
        var meta = ctx.Meta;
        var eligible = discoverFixes && verifyRenderedSvg is not null && qualityProfile == "showcase"
            && nodes.Count <= 40 && flows.Count <= 64 && meta?.ContainsKey("viewBox") != true
            && nodes.Any(node => node.ContainsKey("row"))
            && !nodes.Any(node => node.ContainsKey("yOffset"))
            && !flows.Any(flow => PinnedFlowFields.Any(flow.ContainsKey));
        try
        {
            return eligible
                ? ctx.Diagnostics.WithIsolatedRecording(CompileDataflowScene).Svg
                : CompileDataflowScene().Svg;
        }
        catch (ArchifyDiagnosticException error) when (DataflowCompilation.LayoutFailure(error))
        {
            var repairs = new DataflowRepairs(ctx, dataflow, qualityProfile, verifyRenderedSvg);
            if (eligible) repairs.AddVerifiedStageRowRepair(error);
            if (discoverFixes)
            {
                repairs.AddPresentationRepair(error);
                repairs.AddReferenceRepairs(error);
                ReferenceRepair.AddEndpointSideRepair(dataflow, "flows", error.Diagnostics, repairs.CompileRepairCandidate(verifyRenderedSvg),
                    new ProbeOptions(ctx, qualityProfile)
                    {
                        HasVisibleLegend = error.Data["visibleLegend"] as bool?,
                        BaselineLabelGeometry = error.Data["referenceLabelGeometry"] as Func<ReferenceLabelGeometry?>,
                    });
            }
            throw;
        }
    }

    // :51-119 compileDataflowScene.
    internal DataflowCompilation.Result CompileDataflowScene()
    {
        // :53-78 verifyNodeRowEdit: one row edit of the authored scene, compiled without the verifier (it is not in
        // `options`) and checked against the baseline's pinned labels. `tested` is shared by every build of this scene.
        var tested = new JsMap<string, DataflowCompilation.NodeEditGeometry?>();
        bool VerifyNodeRowEdit(int index, double row, Func<DataflowCompilation.NodeEditGeometry> measureBaseline)
        {
            var key = $"{Js.Num(index)}/{Js.Num(row)}";
            if (!tested.Has(key))
            {
                if (tested.Count >= (DataflowCompilation.Layout.RowTops.Length - 1) * 2) return false;
                var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, dataflow);
                candidate["nodes"]![index]!["row"] = row;
                DataflowCompilation.NodeEditGeometry? nextGeometry = null;
                try
                {
                    var next = DataflowRepairs.Unrecorded(() => ctx.Diagnostics.WithIsolatedRecording(() =>
                        new DataflowCompiler(ctx.ForCandidate(candidate), candidate, qualityProfile, null, discoverFixes: false, measureNodeEditGeometry: true)
                            .CompileDataflowScene()));
                    if (verifyRenderedSvg!(next.Svg, candidate)) nextGeometry = next.NodeEditGeometry;
                }
                catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0) { }
                tested.Set(key, nextGeometry);
            }
            var geometry = tested.Get(key);
            return geometry is not null && DataflowRepairs.NodeEditPreservesLabels(measureBaseline(), geometry);
        }
        var scene = new DataflowCompilation.SceneOptions(discoverFixes, discoverFixes && verifyRenderedSvg is not null ? VerifyNodeRowEdit : null,
            measureNodeEditGeometry, verifyRenderedSvg is not null && ReferenceRepair.CanProbeSceneRepairs(dataflow, discoverFixes));
        var geometry = new DataflowGeometry(ctx, dataflow, qualityProfile);
        if (!nodes.Any(node => !node.ContainsKey("row"))) return CompileAtRows(nodes, geometry, scene, measureSpreadLegend: false, compareRows: false);
        var (baseline, ordered) = AssignMissingStageRows(geometry);
        var eligibleSpread = geometry.AutomaticShowcase && verifyRenderedSvg is not null && nodes.Count <= 24
            && flows.Count <= 32 && nodes.All(node => !node.ContainsKey("row") && !node.ContainsKey("yOffset"))
            && !flows.Any(DataflowCompilation.HasPinnedFlowGeometry) && ctx.Meta!["viewBox"] is not JsonArray;
        DataflowCompilation.Result Compile(List<JsonObject> rows, bool compareRows) => CompileAtRows(rows, geometry, scene, eligibleSpread, compareRows);
        try
        {
            return CompileInferredRows(baseline, ordered, rows => Compile(rows, ordered is not null));
        }
        catch (ArchifyDiagnosticException failure) when (eligibleSpread && DataflowCompilation.LayoutFailure(failure))
        {
            var stages = new JsMap<string, List<JsonObject>>();
            foreach (var node in nodes)
            {
                var key = node.ContainsKey("stage") ? Js.Stringify(node["stage"]) : "\0undefined";   // Map keys are the raw stage values
                if (!stages.Has(key)) stages.Set(key, []);
                stages.Get(key)!.Add(node);
            }
            var rowMap = new JsMap<JsonObject, double>();
            foreach (var group in stages.Values)
                for (var index = 0; index < group.Count; index++)
                    rowMap.Set(group[index], group.Count == 1 ? 2 : Js.Round(4.0 * index / (group.Count - 1)));
            var spread = nodes.Select(node => StageRows.WithRow(ctx, node, rowMap.Get(node))).ToList();
            var visibleLegend = failure.Data["visibleLegend"] is true;
            var candidate = ctx.Diagnostics.WithIsolatedRecording(() =>
            {
                try
                {
                    var result = Compile(spread, true);
                    if ((!visibleLegend || result.Svg.Contains(" data-legend=\"\"", StringComparison.Ordinal))
                        && verifyRenderedSvg!(result.Svg, dataflow, complete: true)) return result;
                }
                catch (ArchifyDiagnosticException error) when (DataflowCompilation.LayoutFailure(error))
                {
                    // A failed speculative layout leaves the original diagnostic intact.
                }
                return null;
            });
            if (candidate is not null) return candidate;
            throw;
        }
    }

    // dataflow-layout.mjs:77-84 assignMissingStageRows.
    internal StageRowPlan AssignMissingStageRows(DataflowGeometry geometry, bool? canReorderOption = null)
    {
        var canReorder = canReorderOption ?? !flows.Any(DataflowCompilation.HasPinnedFlowGeometry);
        var areaTop = DataflowCompilation.Layout.DiagramAreaTop;
        var areaBottom = geometry.AutomaticShowcase ? double.PositiveInfinity : geometry.InitialViewBox[1] - DataflowCompilation.Layout.StageBottomPad;
        model?.StageRowsCall(nodes, flows, canReorder, areaTop, areaBottom, geometry.MeasureNode);
        try
        {
            var result = StageRows.AssignStageRows(ctx, nodes, flows, canReorder, geometry.MeasureNode, areaTop, areaBottom, model is null ? null : model.Searched);
            model?.StageRowsResult(result.Baseline, result.Ordered);
            return result;
        }
        catch (ArchifyDiagnosticException error) when (model is not null && error.Diagnostics.Count > 0)
        {
            model.StageRowsError(error);
            throw;
        }
    }

    // :121-142 compileInferredRows.
    static DataflowCompilation.Result CompileInferredRows(List<JsonObject> baseline, List<JsonObject>? ordered,
        Func<List<JsonObject>, DataflowCompilation.Result> compile)
    {
        if (ordered is null) return compile(baseline);
        DataflowCompilation.Result? original = null;
        ArchifyDiagnosticException? diagnostic = null;
        try
        {
            original = compile(baseline);
            if (original.AdjacentCrossings == 0) return original;
        }
        catch (ArchifyDiagnosticException error) when (DataflowCompilation.LayoutFailure(error)) { diagnostic = error; }
        try
        {
            var candidate = compile(ordered);
            if (original is null || (candidate.AdjacentCrossings < original.AdjacentCrossings
                && candidate.Crossings <= original.Crossings
                && candidate.Budget!.RoutesOverSuggestedBends <= original.Budget!.RoutesOverSuggestedBends
                && (candidate.Budget.MaxStretch ?? 0) <= (original.Budget.MaxStretch ?? 0) + 0.0001)) return candidate;
        }
        catch (ArchifyDiagnosticException error) when (DataflowCompilation.LayoutFailure(error))
        {
            if (original is null) throw diagnostic!;
        }
        return original!;
    }

    // :144-329 compileAtRows. `dataflow: { ...options.dataflow, nodes: rows }` is the rows list beside the shared flows.
    DataflowCompilation.Result CompileAtRows(List<JsonObject> rows, DataflowGeometry geometry, DataflowCompilation.SceneOptions scene,
        bool measureSpreadLegend, bool compareRows)
    {
        DataflowCompilation.Result? Build(bool rebalancePorts, DataflowCompilation.Probe? probe, DataflowCompilation.BypassCapture? capture) =>
            new DataflowCompilation(ctx, dataflow, rows, geometry, qualityProfile, rebalancePorts, probe, capture, compareRows, measureSpreadLegend, scene).Run();

        // :266-274. The carrier's diagnostics become what this attempt recorded (rendererFailure under isolated recording).
        // ponytail: `{ capture: Boolean(template && discoverFixes) }` has no port counterpart (Diagnostics.cs:87).
        DataflowCompilation.Result? Attempt(bool rebalancePorts, DataflowCompilation.Probe? probe, DataflowCompilation.BypassCapture? capture) =>
            ctx.Diagnostics.WithIsolatedRecording(() =>
            {
                try { return Build(rebalancePorts, probe, capture); }
                catch (ArchifyDiagnosticException error)
                {
                    var rethrown = new ArchifyDiagnosticException(error.Message, ctx.Diagnostics.RendererFailure(error).diagnostics);
                    foreach (DictionaryEntry entry in error.Data) rethrown.Data[entry.Key] = entry.Value;   // error.visibleLegend
                    throw rethrown;
                }
            });

        // :276-314 buildWithBypass.
        DataflowCompilation.Result? BuildWithBypass(bool rebalancePorts)
        {
            model?.Build(rebalancePorts);
            var baseline = new DataflowCompilation.BypassCapture();
            DataflowCompilation.Result? svg;
            try { svg = Attempt(rebalancePorts, null, baseline); }
            catch (ArchifyDiagnosticException error) { model?.BuildFailed(error); throw; }
            model?.Baseline(baseline, svg is null);
            bool TryOptions(List<DataflowCompilation.Proposal>? options, Func<DataflowCompilation.BypassCapture, bool> withinCrossingBudget)
            {
                foreach (var proposal in options ?? [])
                {
                    var candidate = new DataflowCompilation.BypassCapture();
                    try
                    {
                        model?.Candidate(proposal);
                        var proposalSvg = Attempt(rebalancePorts, new(proposal, baseline), candidate);
                        model?.Measured(candidate);
                        if (proposalSvg is null) { model?.ReturnedNull(); continue; }
                        var before = baseline.Routes!.Get(proposal.Flow)!;
                        var after = candidate.Routes!.Get(proposal.Flow)!;
                        model?.Judge(baseline, candidate, before, after, withinCrossingBudget(candidate));
                        if (candidate.Width <= baseline.Width && candidate.Height <= baseline.Height + 36
                            && candidate.Routes.Entries.All(entry => entry.Value.Bends <= baseline.Routes.Get(entry.Key)!.Bends
                                && entry.Value.Stretch <= Math.Max(1.35, baseline.Routes.Get(entry.Key)!.Stretch) + 0.0001)
                            && after.Bends <= 2
                            && after.Length <= before.Length * 1.38
                            && withinCrossingBudget(candidate))
                        {
                            model?.Adopt(true);
                            svg = proposalSvg;
                            baseline = candidate;
                            return true;
                        }
                        model?.Adopt(false);
                    }
                    catch (ArchifyDiagnosticException error) when (DataflowCompilation.LayoutFailure(error))
                    {
                        model?.LayoutFailure(error);
                    }
                }
                return false;
            }
            model?.Phase("options", baseline.Options);
            TryOptions(baseline.Options, candidate =>
                candidate.CrossedPairs!.Entries.All(entry => entry.Value <= baseline.CrossedPairs!.Get(entry.Key))
                && (candidate.Crossings < baseline.Crossings || candidate.Bends < baseline.Bends));
            // A compact route can trade an unpinned crossing for a much shorter path.
            // Keep the completed diagram inside its original crossing budget. Run
            // at most two passes so one shortened path can release a second corridor.
            var originalCrossings = baseline.Crossings;
            for (var pass = 0; pass < 2; pass++)
            {
                model?.Phase($"compact{pass}", baseline.CompactOptions);
                if (!TryOptions(baseline.CompactOptions, candidate =>
                    candidate.Crossings <= originalCrossings && candidate.Bends < baseline.Bends)) break;
            }
            return svg;
        }

        model?.Compile(rows, flows, compareRows);
        try
        {
            var result = BuildWithBypass(false)!;
            return model is null ? result : model.Done(result, compareRows);
        }
        catch (ArchifyDiagnosticException initial) when (DataflowCompilation.LayoutFailure(initial))
        {
            try
            {
                var recovered = BuildWithBypass(true);
                if (recovered is not null) return model is null ? recovered : model.Done(recovered, compareRows);
            }
            catch (ArchifyDiagnosticException error) when (DataflowCompilation.LayoutFailure(error))
            {
                // A failed geometry proposal leaves the original actionable diagnosis.
                // Unexpected implementation errors still escape with their own stack.
            }
            model?.Failed(initial);
            throw;   // `throw initial`: still inside its catch, so the bare rethrow is the same exception
        }
    }
}

// `build(rebalancePorts, probe, capture)` (dataflow-compiler.mjs:149-264): one instance per build. The closure state of
// `build` and of the module factories it calls is the field set; a module's state that validation reads later through a
// getter (`viewBox`, `pathCache`, `resolvedLabelRects`, `resolvedLabelPoints`, `resolvedCrossoverFlows`,
// `automaticSourceSides`, the `compositionFrames` heights) stays shared because it is a field.
internal sealed partial class DataflowCompilation
{
    // `{ points, d }` route records; `ViaIndex` stands in for upstream's identity lookup of authored via points
    // (dataflow-validation.mjs:314): per routed point, the index of the `flow.via` element it is, or -1.
    internal sealed record RoutedPath(string D, List<Pt> Points, IReadOnlyList<int>? ViaIndex = null);

    // A bypass proposal (dataflow-proposals.mjs:87, :254): `flow` is the flow object itself, never a copy (identity keys).
    // savedLength/savedCrossings are set on a compact option only.
    // An empty Side is upstream's absent key (the v3.5.0 proposals give `sides` or keep the route's).
    internal sealed record Proposal(JsonObject Flow, string Side, double Rail, List<Pt> Points, double? SavedLength = null, double? SavedCrossings = null)
    {
        public Proposal(JsonObject flow, List<Pt> points) : this(flow, "", double.NaN, points) { }
        public (string FromSide, string ToSide)? Sides { get; init; }
        public int? LabelSegment { get; init; }
        public IReadOnlyList<JsonObject>? Release { get; init; }
        public JsMap<JsonObject, List<Pt>>? Moves { get; init; }
        public bool Corner { get; init; }
        public bool Counterflow { get; init; }
        public LabelRect? Caption { get; init; }
    }

    // `{ ...proposal, baseline }`.
    internal sealed record Probe(Proposal Proposal, BypassCapture Baseline)
    {
        public JsonObject Flow => Proposal.Flow;
        public string Side => Proposal.Side;
        public double Rail => Proposal.Rail;
        public List<Pt> Points => Proposal.Points;
    }

    // One `routes` entry (dataflow-proposals.mjs:204-205). `Routed` is the pathFor record whose `points` it carries.
    // finishLabels replaces `Rect` in place.
    internal sealed record RouteMetrics(RoutedPath Routed, (string FromSide, string ToSide) Sides, LabelRect? InitialRect, double Length, int Bends,
        double Stretch, double MarkerScale, double Stroke)
    {
        public LabelRect? Rect { get; set; } = InitialRect;
        public List<Pt> Points => Routed.Points;
    }

    // The `capture` object buildWithBypass passes; `Object.assign(capture, {…})` fills it (dataflow-proposals.mjs:257-258).
    internal sealed class BypassCapture
    {
        public int Crossings;
        public JsMap<int, int>? CrossedPairs;
        public int Bends;
        public JsMap<JsonObject, RouteMetrics>? Routes;
        public List<Proposal>? Options;
        public List<Proposal>? CompactOptions;
        public double Width, Height;
        // v3.5.0.
        public RowPlan? RowPlan;
        public JsMap<string, Box>? Boxes;
        public JsMap<JsonObject, List<JsonObject>>? CrossedFlows;
        public List<(JsonObject First, JsonObject Second)> Counterflows = [];
        public List<JsonObject> RoundedDiagonals = [];
        public int MergedTurns, TouchingTurns;
        public Func<JsSet<JsonObject>, JsMap<JsonObject, (string FromSide, string ToSide)>?, LabelPlacement?>? FinishLabels;
    }

    // The build result (dataflow-proposals.mjs:266, :284-285); the compareRows metrics are zero/null when not measured.
    internal sealed record Result(string Svg, int Crossings = 0, int AdjacentCrossings = 0, RouteBudget? Budget = null)
    {
        public Func<ReferenceLabelGeometry>? LabelGeometry { get; init; }
        public Func<int, EndpointRoute>? EndpointRoute { get; init; }
        public NodeEditGeometry? NodeEditGeometry { get; init; }
        // v3.5.0. Distance is NaN when not measured: every comparison with it is false, as with undefined.
        public int Bends { get; init; }
        public double Distance { get; init; } = double.NaN;
        public BypassCapture? Routing { get; init; }
        // `budget.maxStretch`, whose null reads as 0 in every comparison.
        public double MaxStretch => Budget?.MaxStretch ?? 0;
        public bool HasLegend => Svg.Contains(" data-legend=\"\"", StringComparison.Ordinal);
        // `Object.assign(result, placement)`.
        public Result With(LabelPlacement? placement) => placement is null ? this : this with { Svg = placement.Svg, NodeEditGeometry = placement.NodeEditGeometry ?? NodeEditGeometry };
    }

    // compileDataflowScene's per-scene options (dataflow-compiler.mjs:54-80): `discoverFixes`, `verifyNodeRowEdit`,
    // `measureNodeEditGeometry`, `measurePresentationEdit`.
    internal sealed record SceneOptions(bool DiscoverFixes, Func<int, double, Func<NodeEditGeometry>, bool>? VerifyNodeRowEdit,
        bool MeasureNodeEditGeometry, bool MeasurePresentationEdit);

    // dataflow-proposals.mjs:153 `{ paths, pinnedLabels, arrowheadMasks }`, keyed by flow index.
    internal sealed record NodeEditGeometry(JsMap<int, CrossingPath> Paths, JsMap<int, PinnedLabel> PinnedLabels, IReadOnlySet<string> ArrowheadMasks);
    internal sealed record PinnedLabel(LabelRect Rect, double Distance, double HalfStroke);

    readonly RenderContext ctx;
    readonly JsonObject dataflow;
    readonly JsonObject meta;
    readonly string? locale;
    readonly string? qualityProfile;
    readonly DataflowGeometry geometry;
    readonly bool rebalancePorts;
    readonly Probe? probe;
    readonly BypassCapture? capture;
    readonly bool compareRows;
    readonly bool measureSpreadLegend;
    readonly SceneOptions scene;
    readonly List<JsonObject> stages;
    readonly List<JsonObject> authoredNodes;
    readonly List<JsonObject> flows;
    readonly bool automaticShowcase;
    readonly double[] viewBox;
    readonly double contextFontMinimum;
    readonly JsMap<string, Box> nodes = new();
    // node.autoHeightInset (dataflow-routing.mjs:44), kept beside the shared Box.
    readonly JsMap<string, double> autoHeightInset = new();
    readonly JsMap<JsonObject, string> automaticSourceSides = new();
    readonly JsMap<string, int> nodeSteps = new();

    public DataflowCompilation(RenderContext ctx, JsonObject dataflow, List<JsonObject> rows, DataflowGeometry geometry, string? qualityProfile,
        bool rebalancePorts, Probe? probe, BypassCapture? capture, bool compareRows, bool measureSpreadLegend, SceneOptions scene)
    {
        this.ctx = ctx;
        this.scene = scene;
        this.dataflow = dataflow;
        this.qualityProfile = qualityProfile;
        this.geometry = geometry;
        this.rebalancePorts = rebalancePorts;
        this.probe = probe;
        this.capture = capture;
        this.compareRows = compareRows;
        this.measureSpreadLegend = measureSpreadLegend;
        meta = ctx.Meta!;
        locale = meta.Str("locale");
        stages = dataflow["stages"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        authoredNodes = rows;
        flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        automaticShowcase = geometry.AutomaticShowcase;
        viewBox = [.. geometry.InitialViewBox];   // :153 `[...initialViewBox]`, a copy per build
        contextFontMinimum = geometry.ContextFontMinimum;
        legendCatalog = LegendCatalog();
        changeReview = ChangeMarks.ChangeReviewFor(dataflow["nodes"].AsArrayOrEmpty(), dataflow["flows"].AsArrayOrEmpty());
        changeMarkers = ChangeMarks.ChangeMarkerDefinitions(changeReview);
    }

    static string N(double v) => Js.Num(v);
    static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
    static string Pad2(int value) => Js.Num(value).PadLeft(2, '0');   // String(n).padStart(2, '0')
    internal static List<Segment> SegmentsOf(IReadOnlyList<Pt> points) => Geometry.PolylineSegments(points);
    Box? NodeOf(string? id) => id is null ? null : nodes.Get(id);
    bool Has(string? id) => id is not null && nodes.Has(id);
    // `node.stage` of a measured node (the authored value; NaN when it is not a number).
    internal static double StageOf(Box node) => node.Source.Num("stage") ?? double.NaN;
    // `JSON.stringify(points)` as a key or an equality test: finite numbers print as their Number strings, others as null.
    static string PointsKey(IReadOnlyList<Pt> points) => "[" + string.Join(",", points.Select(p => $"[{JsonNumber(p.X)},{JsonNumber(p.Y)}]")) + "]";
    static string JsonNumber(double? v) => v is { } d && double.IsFinite(d) ? Js.Num(d) : "null";
    static double Ax(Pt p, int axis) => axis == 0 ? p.X : p.Y;
    static Pt With(Pt p, int axis, double value) => axis == 0 ? p with { X = value } : p with { Y = value };
    // `{ ...rect, ly: rect.ly - 1 }` / `{ ...rect, ly: rect.ly + 1 }`: new objects, same relation.
    static LabelRect Lowered(LabelRect rect) { var copy = rect.Clone(); copy.Ly = (rect.Ly ?? double.NaN) - 1; return copy; }
    static LabelRect Raised(LabelRect rect) { var copy = rect.Clone(); copy.Ly = (rect.Ly ?? double.NaN) + 1; return copy; }
    static Pt AnchorOf(LabelRect rect) => new(rect.Lx ?? double.NaN, rect.Ly ?? double.NaN);
    int FlowIndex(JsonObject flow) => flows.FindIndex(other => ReferenceEquals(other, flow));   // dataflow.flows.indexOf(flow)
    double PlacementBottom => viewBox[1] - Layout.StageBottomPad;
    List<Box> Components() => [.. nodes.Values];
    internal static RoutedPath Routed(List<Pt> points) => new(Geometry.PolylinePath(points), points);
    // `{ ...other, relation: { ...other.relation, labelAt } }`: a new rect whose relation is a fresh copy (the original
    // flow object keeps its identity for the rect at `index`).
    static LabelRect WithRelation(LabelRect other, JsonObject relation) => new()
    {
        Relation = relation, RelationIndex = other.RelationIndex, Label = other.Label, X = other.X, Y = other.Y,
        Width = other.Width, Height = other.Height, Lx = other.Lx, Ly = other.Ly, Lines = other.Lines,
    };
    static LabelRect PinnedCopy(LabelRect other)
    {
        var relation = other.Relation.DeepClone().AsObject();
        relation["labelAt"] = new JsonArray(other.Lx ?? double.NaN, other.Ly ?? double.NaN);
        var copy = WithRelation(other, relation);
        copy.Ly = (other.Ly ?? double.NaN) - 1;
        return copy;
    }
    // `compositionFrames.map(frame => ({ ...frame, height: layout.stageH }))`.
    List<Rect> Titles() => compositionFrames.Select(frame => new Rect(frame.X, frame.Y, frame.Width, Layout.StageH)).ToList();
    List<LabelRoute> RoutesForPlacement() => flows.Select((flow, relationIndex) => (flow, relationIndex))
        .Where(e => Has(e.flow.Str("from")) && Has(e.flow.Str("to")))
        .Select(e => new LabelRoute(e.relationIndex, PathFor(e.flow).Points)).ToList();

    // :155-166 stageFrame.
    Frame StageFrame(JsonObject stage, int index) => new(
        StageX(index) - Layout.StageW / 2, Layout.StageY, Layout.StageW, viewBox[1] - Layout.StageY - Layout.StageBottomPad,
        Radius: 10, Kind: "stage", Label: stage.Str("label"), Id: JsonValue.Create(index));

    // :149-264 build.
    public Result? Run()
    {
        // :168 `new Map(entries)`: first position, last value.
        foreach (var node in authoredNodes) nodes.Set(node.Str("id") ?? "undefined", geometry.MeasureNode(node));
        // Move one outgoing arrow off a crowded mixed side when its
        // perpendicular exit has capacity and reaches the target with a clear corner.
        if (automaticShowcase && rebalancePorts) RebalancePorts();
        if (rebalancePorts && automaticSourceSides.Count == 0) return null;
        CreateRouting();

        for (var index = 0; index < flows.Count; index++)
        {
            var flow = flows[index];
            if (flow.Str("from") is { } from && !nodeSteps.Has(from)) nodeSteps.Set(from, index);
            if (flow.Str("to") is { } to && !nodeSteps.Has(to)) nodeSteps.Set(to, index + 1);
        }
        for (var index = 0; index < authoredNodes.Count; index++)
        {
            var id = authoredNodes[index].Str("id");
            if (id is not null && !nodeSteps.Has(id)) nodeSteps.Set(id, index);
        }

        CreateLabels();
        return CreateProposals();
    }

    // :169-214 automaticSourceSides; runs on the rebalancePorts retry only.
    void RebalancePorts()
    {
        foreach (var node in nodes.Values)
        {
            var authored = authoredNodes.FirstOrDefault(item => item.Str("id") == node.Id) ?? node.Source;   // dataflow.nodes.find(…)
            if (authored.ContainsKey("height") || authored.ContainsKey("yOffset")) continue;
            var incident = flows.Where(flow => flow.Str("from") == node.Id || flow.Str("to") == node.Id).ToList();
            if (incident.Any(HasPinnedFlowGeometry)) continue;
            var sides = new Dictionary<string, List<PortItem>>(StringComparer.Ordinal)   // lookup only
            {
                ["left"] = [], ["right"] = [], ["top"] = [], ["bottom"] = [],
            };
            foreach (var flow in incident)
            {
                var from = NodeOf(flow.Str("from"));
                var to = NodeOf(flow.Str("to"));
                if (from is null || to is null) continue;
                var incoming = flow.Str("to") == node.Id;
                var side = incoming ? Geometry.LegacyDefaultToSide(from, to)
                    : automaticSourceSides.Get(flow) is { Length: > 0 } chosen ? chosen : Geometry.LegacyDefaultFromSide(from, to);
                sides[side].Add(new(flow, incoming, FlowStrokeWidth(flow)));
            }
            var choices = new List<(JsonObject Flow, string Alternate, double Distance)>();
            foreach (var side in new[] { "left", "right" })
            {
                var items = sides[side];
                if (!items.Any(item => item.Incoming) || PortSpan(items) <= node.Height) continue;
                foreach (var item in items.Where(item => !item.Incoming))
                {
                    var target = NodeOf(item.Flow!.Str("to"))!;
                    var dy = target.Cy - node.Cy;
                    if (Math.Abs(dy) < (node.Height + target.Height) / 2 + 16) continue;
                    var alternate = dy > 0 ? "bottom" : "top";
                    if (PortSpan([.. sides[alternate], item]) > node.Width) continue;
                    var toSide = Geometry.LegacyDefaultToSide(node, target);
                    if (toSide != "left" && toSide != "right") continue;
                    var start = Geometry.Anchor(node, alternate);
                    var end = Geometry.Anchor(target, toSide);
                    var points = Geometry.NormalizeRoutePoints([start, new(start.X, end.Y), end]);
                    if (!Geometry.RouteHonorsEndpointSides(points, alternate, toSide)) continue;
                    if (nodes.Values.Any(other => SegmentsOf(points).Where((segment, index) =>
                        Geometry.SegmentIntersectsRect(segment, other, 2)
                        && !((other.Id == node.Id && index == 0) || (other.Id == target.Id && index == points.Count - 2))).Any())) continue;
                    choices.Add((item.Flow!, alternate, Math.Abs(start.X - end.X) + Math.Abs(start.Y - end.Y)));
                }
            }
            Js.Sort(choices, (a, b) => a.Distance - b.Distance);
            if (choices.Count > 0) automaticSourceSides.Set(choices[0].Flow, choices[0].Alternate);
        }
    }
}
