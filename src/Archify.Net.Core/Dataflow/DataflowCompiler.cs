using System.Collections;
using System.Text.Json.Nodes;
using static Archify.Net.DataflowFields;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;
using FlowPairs = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>;
using BypassCapture = Archify.Net.DataflowCompilation.BypassCapture;
using Layout = Archify.Net.DataflowCompilation.Layout;
using NodeEditGeometry = Archify.Net.DataflowCompilation.NodeEditGeometry;
using Probe = Archify.Net.DataflowCompilation.Probe;
using Proposal = Archify.Net.DataflowCompilation.Proposal;
using Result = Archify.Net.DataflowCompilation.Result;

namespace Archify.Net;

// render-dataflow.mjs `verifyRenderedSvg(candidateSvg, diagram, { complete, onViewportHeightIssue })`.
internal delegate bool DataflowSvgVerifier(string svg, JsonObject diagram, bool complete = false, Action? onViewportHeightIssue = null);

// `channelProbe`, one mutable object per scene: did a wider row channel change the plan of a row order?
internal sealed class ChannelProbe
{
    public bool StageOnly { get; init; }
    public bool Used { get; set; }
}

// compileAtRows' `input`, without what every compile of one scene shares.
internal sealed record RowsInput(List<JsonObject> Rows, DataflowCompilation.SceneOptions Scene)
{
    public bool AutomaticTracks { get; init; }
    public bool MeasureFans { get; init; }
    public bool MeasureSpreadLegend { get; init; }
    public bool WideSplits { get; init; }
    public FlowPairs? VerticalPairs { get; init; }
    public Bypass? Outside { get; init; }
    public Func<JsonObject, JsonObject, double>? CompareTies { get; init; }
    public Channels? InitialChannels { get; init; }
    public PortPlan? InitialPlan { get; init; }
    public List<IncomingFan>? Fans { get; init; }
    public List<JsonObject>? WideInlet { get; init; }
    public ChannelProbe? ChannelProbe { get; init; }
}

// One entry of completeScene's `refits`; null is an absent key.
internal sealed record Refit
{
    public bool? WideSplits { get; init; }
    public JsMap<string, double>? Tops { get; init; }
    public List<JsonObject>? Diagonals { get; init; }
    public List<JsonObject>? WideInlet { get; init; }
    public bool CurrentWidth { get; init; }
}

// dataflow-compiler.mjs at v3.5.0. One build of a port plan is one DataflowCompilation; its modules are the partial files
// DataflowRouting/Labels/Svg/Validation/Proposals.cs. `ctx` is the context of `dataflow` (ctx.ForCandidate for a probe's
// candidate). A null verifier is upstream's absent `verifyRenderedSvg`.
// ponytail: ARCHIFY_AUTOMATIC_REFLOW is not ported, so `reflowLabels` and `allowGrowth` are always false.
internal sealed class DataflowCompiler(RenderContext ctx, JsonObject dataflow, string? qualityProfile, DataflowSvgVerifier? verifyRenderedSvg,
    bool discoverFixes = true, bool measureNodeEditGeometry = false)
{
    public FlowPairs? VerticalPairs { get; init; }
    public bool WideSplits { get; init; }

    readonly List<JsonObject> nodes = dataflow["nodes"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
    readonly List<JsonObject> stages = dataflow["stages"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
    readonly List<JsonObject> flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();

    // The DataflowModelTests seam (plan decision 4); null in every render.
    readonly DataflowModelRecorder? model = DataflowModelRecorder.Current.Value;

    static readonly string[] PinnedFlowFields = ["via", "channelX", "channelY", "labelAt", "labelDx", "labelDy", "labelSegment", "fromSide", "toSide"];

    static bool LayoutFailure(Exception error) => DataflowCompilation.LayoutFailure(error);
    static bool HasPinnedFlowGeometry(JsonObject flow) => DataflowCompilation.HasPinnedFlowGeometry(flow);
    static JsSet<JsonObject> DetachedFlowLabels(BypassCapture plan, double minimumGap = Layout.LabelH / 2, double maxStraightGap = double.PositiveInfinity) =>
        DataflowTracks.DetachedFlowLabels(plan.Routes!, minimumGap, maxStraightGap);
    static int SharedCorridorCount(BypassCapture plan) => ReturnRouting.SharedCorridorCount(plan);

    DataflowDoc Doc(IReadOnlyList<JsonObject>? rows = null) => new(rows ?? nodes, stages, flows, ctx.Meta?["viewBox"].Truthy() == true);
    T Isolated<T>(Func<T> callback) => ctx.Diagnostics.WithIsolatedRecording(callback);

    // compileDataflow.
    public string Compile()
    {
        var eligible = discoverFixes && verifyRenderedSvg is not null && qualityProfile == "showcase"
            && nodes.Count <= 40 && flows.Count <= 64 && ctx.Meta?.ContainsKey("viewBox") != true
            && nodes.Any(node => node.ContainsKey("row"))
            && !nodes.Any(node => node.ContainsKey("yOffset"))
            && !flows.Any(flow => PinnedFlowFields.Any(flow.ContainsKey));
        // Only expand unpinned tracks. Row membership, stage membership,
        // classifications, labels and endpoint identities remain unchanged.
        var flexible = eligible && !nodes.Any(node => node["width"].Truthy()) && !flows.Any(HasPinnedFlowGeometry);
        var automatic = qualityProfile == "showcase" && ctx.Meta?.ContainsKey("viewBox") != true && !nodes.Any(node => node.ContainsKey("width"));
        var hasDenseSplit = automatic && nodes.Any(node => !node.ContainsKey("height") && !node.ContainsKey("yOffset")
            && flows.Count(flow => flow.Str("from") == node.Str("id")) >= 5
            && !flows.Any(flow => (flow.Str("from") == node.Str("id") || flow.Str("to") == node.Str("id")) && HasPinnedFlowGeometry(flow)));
        try
        {
            return eligible || hasDenseSplit ? Isolated(() => CompileDataflowScene()!).Svg : CompileDataflowScene()!.Svg;
        }
        catch (ArchifyDiagnosticException error) when (LayoutFailure(error))
        {
            var visibleLegend = error.Data["visibleLegend"] is true;
            string? Retry(Func<Result?> compile)
            {
                try
                {
                    var retry = Isolated(compile);
                    return retry is not null && (!visibleLegend || retry.HasLegend) ? retry.Svg : null;
                }
                catch (ArchifyDiagnosticException failure) when (LayoutFailure(failure)) { return null; }
            }
            DataflowCompiler Alternate(FlowPairs? verticalPairs = null, bool wideSplits = false) =>
                new(ctx, dataflow, qualityProfile, verifyRenderedSvg, discoverFixes: false, measureNodeEditGeometry) { VerticalPairs = verticalPairs, WideSplits = wideSplits };
            // Keep row selection independent of the alternate anchors. A grid
            // rescued early can displace another grid with much clearer routes.
            if (automatic && DataflowTracks.VerticalExchanges(Doc()) is { Count: > 0 } pairs
                && Retry(() => Alternate(verticalPairs: pairs).CompileDataflowScene(verifyBase: true)) is { } paired) return paired;
            // When compact ports crowd a five-way split's captions, retry once with
            // expanded outgoing-split spacing under the same authored constraints.
            if (hasDenseSplit && Retry(() => Alternate(wideSplits: true).CompileDataflowScene(verifyBase: true)) is { } split) return split;
            // In a positioned grid only change the free space around rows
            // and columns. A card wider than its stage needs automatic mode.
            if (flexible && !error.Diagnostics.Any(d => d.Code.StartsWith("dataflow/node-", StringComparison.Ordinal)))
            {
                // First grow the columns for their copy. Reserve another three
                // label rows plus clearance for a blocked vertical exchange.
                foreach (var (gutter, rowGap) in new (double, double)[] { (48, 0), (80, 3 * Layout.LabelH + 4) })
                {
                    if (Retry(() => DataflowRepairs.Unrecorded(() => DataflowCompilation.WithStageSpace(Doc(), gutter, rowGap,
                        () => Alternate().CompileDataflowScene(verifyBase: true)))) is { } roomy) return roomy;
                }
            }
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

    // finishLayout.
    static Result? FinishLayout(Result scene, Func<Result, bool> verified)
    {
        bool Accept(Result candidate) => (!scene.HasLegend || candidate.HasLegend) && verified(candidate);
        // A shorter local detour can hide the congestion that triggers a much
        // better row order. Keep gap routes until after the whole-grid search.
        var straight = scene.Straighten?.Invoke(Accept);
        var finished = scene.ImproveRows?.Invoke(straight ?? scene) ?? straight ?? scene.ClearTracks?.Invoke(Accept);
        var chosen = finished ?? scene;
        // A local edit must not move a crossing to another pair. When whole
        // columns move, compare the finished grids, including rounded corners.
        if (chosen.Crossings > 0 && scene.Alternatives is { Count: > 0 } alternatives)
        {
            Js.Sort(alternatives, (a, b) => Js.Or(a.Crossings - b.Crossings, a.Bends - b.Bends));
            foreach (var next in alternatives)
            {
                if (next.Crossings >= chosen.Crossings) break;
                if (RowBypasses.ClearerGrid(chosen, next) && Accept(next)) return next;
            }
        }
        return finished;
    }

    static bool PreservesRouting(BypassCapture before, BypassCapture? after, Bypass? outside = null, bool compareRows = false,
        List<JsonObject>? inletPair = null, bool tops = false)
    {
        if (after is null) return false;
        // A row channel can move the same crossing off the rounded corners
        // and onto straight shafts where the automatic crossover is clear.
        var sameInlet = after.Crossings == 1 && inletPair is not null && inletPair.All(after.CrossedFlows!.Has);
        if ((after.Crossings > before.Crossings && !sameInlet)
            || after.MergedTurns > before.MergedTurns || after.TouchingTurns > before.TouchingTurns) return false;
        if (before.CrowdedInlet && before.RoundedDiagonals is [var a, var b]
            && DataflowTracks.InletShaftClearance(a, after.Routes!.Get(a)!.Points, b, after.Routes.Get(b)!.Points) != 0) return false;
        // A tighter stack or a reserved track must clear the existing grid
        // without adding height or forcing a new caption break.
        var stack = tops || outside?.Internal == true;
        if ((outside?.Inner is not null || stack) && (after.Crossings > 0 || after.Height > before.Height)) return false;
        if (SharedCorridorCount(after) > (outside?.Inner is not null ? 0 : SharedCorridorCount(before))) return false;
        // A skip around a pinned chain or a different row order may need
        // one extra detour. Only spend it when all crossings disappear.
        var clearsSkip = outside?.Sides is not null && outside.Inner is null && after.Crossings == 0;
        var detour = (compareRows && after.Crossings == 0) || (clearsSkip && outside!.Over is not null);
        if (after.Bends > before.Bends + (detour ? 2 : 0)) return false;
        // A clear exchange can move a third inlet onto a free face. Keep
        // the original ports if a reroute leaves just as many crossings.
        var stillCrossed = after.Crossings > 0 && after.Crossings == before.Crossings;
        List<Rect> obstacles = [.. after.Boxes!.Values];
        foreach (var (flow, path) in after.Routes!.Entries)
        {
            var prior = before.Routes!.Get(flow)!;
            // A skip may already need a detour. Do not add one to clear the inlet.
            if (sameInlet && before.CrowdedInlet && path.Bends > Math.Max(2, prior.Bends) && inletPair!.Any(f => f.From() == flow.From())) return false;
            // A wrapped heading can occupy the spare row above a terminal pair.
            if (outside?.Inner is not null && (ReferenceEquals(flow, outside.Flow) || ReferenceEquals(flow, outside.Onward)))
            {
                var bottom = Math.Max(after.HeadingBottom!(flow.From()), after.HeadingBottom(flow.To()));
                if (path.Points.Any(p => p.Y < bottom + 4)) return false;
            }
            if (path.Rect is { } label)
            {
                if (obstacles.Any(rect => Geometry.RectsOverlap(label, rect, 4))) return false;
                obstacles.Add(label);
            }
            if (stack && path.Rect?.Lines is not null && prior.Rect?.Lines is null) return false;
            if ((stillCrossed || HasPinnedFlowGeometry(flow)) && path.Sides != prior.Sides) return false;
            var limit = clearsSkip && ReferenceEquals(flow, outside!.Flow) ? 1.65 : 1.35;
            if (path.Stretch > Math.Max(limit, prior.Stretch) + 0.0001) return false;
        }
        // A side pin follows its card. Absolute route and label pins cannot move.
        return ReturnRouting.ClearsTurns(before, after, 0, JointLabelRouting.HasPinnedFlowPosition);
    }

    // compileDataflowScene; null only with `verifyBase`, when the finished scene fails the complete check.
    internal Result? CompileDataflowScene(bool verifyBase = false)
    {
        // A candidate may win a local comparison and then a global one.
        // Recheck after any change to the SVG, including label-only edits.
        var approved = new HashSet<string>(StringComparer.Ordinal);
        bool Verified(Result candidate)
        {
            if (verifyRenderedSvg is null || approved.Contains(candidate.Svg)) return true;
            if (!verifyRenderedSvg(candidate.Svg, dataflow, complete: true)) return false;
            approved.Add(candidate.Svg);
            return true;
        }
        var channelProbe = new ChannelProbe();
        var result = CompleteScene(channelProbe, discoverFixes, Verified);
        // A long bridge can improve one row order just enough to displace a
        // better one. Compare once after both grids have finished routing.
        if (channelProbe.Used && result.Routing?.Crossings > 0)
        {
            try
            {
                var alternate = Isolated(() => CompleteScene(new ChannelProbe { StageOnly = true }, false, Verified));
                if (alternate.Routing?.Crossings == 0 && PreservesRouting(result.Routing, alternate.Routing, compareRows: true)
                    && (!result.HasLegend || alternate.HasLegend) && Verified(alternate)) return alternate;
            }
            catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
        }
        return verifyBase && !Verified(result) ? null : result;
    }

    Result CompleteScene(ChannelProbe channelProbe, bool discover, Func<Result, bool> verified)
    {
        var grid = CompileDataflowRows(channelProbe, discover, verified);
        var finished = FinishLayout(grid, verified);
        var chosen = grid.Untangle?.Invoke(finished ?? grid) ?? finished ?? grid;
        var scene = grid.TryFans?.Invoke(chosen) ?? chosen;
        if (scene.Routing is not { } before || qualityProfile != "showcase") return scene;
        if (grid.AlignStages?.Invoke(scene) is { } aligned) return aligned;
        // Measure only the finished captions. Enlarging a gap may change
        // the required font size, row order, or an otherwise direct route.
        var bypass = nodes.Any(node => node.ContainsKey("row"))
            ? ReturnRouting.BlockedReturn(before) : DataflowTracks.TerminalChannel(before, Doc()) ?? before.SideBypass;
        var refits = new List<Refit> { new() { WideSplits = false } };
        if (before.HasDenseSplit) refits.Insert(0, new() { WideSplits = true });
        if (bypass is null && DataflowCompilation.CompactStageTops(Doc(), before) is { } compact) refits.Insert(0, new() { Tops = compact });
        var pair = before.RoundedDiagonals;
        if (pair.Count == 2 && before.CrowdedInlet)
        {
            // The diagonals compete for one row channel. Try them top to bottom
            // before reserving one padded card's width for the bypass captions.
            var order = pair.ToList();
            Js.Sort(order, (a, b) => before.Boxes!.Get(a.From())!.Cy - before.Boxes.Get(b.From())!.Cy);
            foreach (var diagonal in order) refits.Add(new() { Diagonals = [diagonal], CurrentWidth = true });
            foreach (var diagonal in order) refits.Add(new() { Diagonals = [diagonal], WideInlet = pair });
        }
        else if (pair.Count == 2 && before.Crossings == 0) refits.Add(new() { Diagonals = pair });
        Result? narrowInlet = null;
        // If the outer approach fails, still try the ordinary caption gutters.
        foreach (var outside in bypass is not null && (bypass.Inner is not null || bypass.Internal) ? new[] { bypass, null } : [bypass])
        {
            foreach (var refit in refits)
            {
                try
                {
                    Result? Build() => Isolated(() => before.Refit!(outside, refit));
                    var inletPair = refit.Diagonals is null ? null : pair;
                    double gutter = refit.WideInlet is null ? 0 : Layout.NodeW + 2 * Layout.CardInset;
                    var roomy = refit.CurrentWidth ? Build() : DataflowCompilation.WithLabelGutters(Doc(), before, outside, Build,
                        force: refit.WideSplits == true || inletPair is not null, tops: refit.Tops, gutter: gutter);
                    // A refit must clear the elbows even without an artifact verifier.
                    if (roomy?.Routing is not { } after || after.RenderRoundedCrossovers is not null || after.CrowdedInlet) continue;
                    if (!PreservesRouting(before, after, outside, tops: refit.Tops is not null, inletPair: inletPair)
                        || (scene.HasLegend && !roomy.HasLegend) || !verified(roomy)) continue;
                    // A wider inlet can straighten an existing skip and separate the
                    // arrowheads. Keep the verified narrow repair if neither side fits.
                    var detour = refit.CurrentWidth && after.Crossings > 0 && after.Routes!.Entries.Any(entry =>
                        entry.Value.Bends > 2 && pair.Any(f => f.From() == entry.Key.From()));
                    if (!detour) return roomy;
                    narrowInlet ??= roomy;
                }
                catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
            }
        }
        if (narrowInlet is not null) return narrowInlet;
        // A halo alone would cover a crowded inlet's neighbouring shaft.
        if (before.RenderRoundedCrossovers is not null && !before.CrowdedInlet)
        {
            var resolved = scene with { Svg = before.RenderRoundedCrossovers() };
            if (verified(resolved)) return resolved;
        }
        return scene;
    }

    // compileNodeEdit: one edit of the authored scene, compiled without the verifier and then checked with it.
    NodeEditGeometry? CompileNodeEdit(int index, double row, double? yOffset, bool complete)
    {
        var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, dataflow);
        candidate["nodes"]![index]!["row"] = row;
        if (yOffset is { } offset) candidate["nodes"]![index]!["yOffset"] = offset;
        try
        {
            return DataflowRepairs.Unrecorded(() => Isolated(() =>
            {
                var next = new DataflowCompiler(ctx.ForCandidate(candidate), candidate, qualityProfile, null, discoverFixes: false, measureNodeEditGeometry: true)
                    { WideSplits = WideSplits }.CompileDataflowScene()!;
                return verifyRenderedSvg is not null && !verifyRenderedSvg(next.Svg, candidate, complete) ? null : next.NodeEditGeometry;
            }));
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0) { return null; }
    }

    DataflowCompilation.SceneOptions SceneOptionsFor(bool discover)
    {
        var tested = new JsMap<string, NodeEditGeometry?>();
        bool VerifyNodeRowEdit(int index, double row, Func<NodeEditGeometry> measureBaseline)
        {
            var key = $"{Js.Num(index)}/{Js.Num(row)}";
            if (!tested.Has(key))
            {
                if (tested.Count >= (Layout.RowTops.Length - 1) * 2) return false;
                tested.Set(key, CompileNodeEdit(index, row, null, false));
            }
            return tested.Get(key) is { } next && DataflowRepairs.NodeEditPreservesLabels(measureBaseline(), next);
        }
        // Share the budget across inferred rows and port retries. A pin can change
        // both, so replay just the advertised edit against the original input.
        var remainingLabelProbes = 8;
        bool VerifyLabelEdit(int index, JsonObject edit, Func<ReferenceLabelGeometry> baseline)
        {
            if (remainingLabelProbes == 0) return false;
            remainingLabelProbes--;
            var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, dataflow);
            foreach (var field in edit) candidate["flows"]![index]![field.Key] = field.Value?.DeepClone();
            try
            {
                return DataflowRepairs.Unrecorded(() => Isolated(() =>
                {
                    var next = new DataflowCompiler(ctx.ForCandidate(candidate), candidate, qualityProfile, verifyRenderedSvg, discoverFixes: false, measureNodeEditGeometry)
                        { WideSplits = WideSplits }.CompileDataflowScene()!;
                    return DataflowCompilation.LabelEditFits(index, baseline(), next.LabelGeometry!())
                        && (verifyRenderedSvg is null || verifyRenderedSvg(next.Svg, candidate));
                }));
            }
            catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0) { return false; }
        }
        return new(discover, discover && verifyRenderedSvg is not null ? VerifyNodeRowEdit : null, discover ? VerifyLabelEdit : null,
            measureNodeEditGeometry, verifyRenderedSvg is not null && ReferenceRepair.CanProbeSceneRepairs(dataflow, discover));
    }

    Result CompileDataflowRows(ChannelProbe channelProbe, bool discover, Func<Result, bool> verified)
    {
        var compilation = new RowsInput(nodes, SceneOptionsFor(discover)) { VerticalPairs = VerticalPairs, WideSplits = WideSplits };
        var geometry = new DataflowGeometry(ctx, dataflow, qualityProfile);
        // Row assignments do not pin connector geometry. A fixed or mixed
        // grid may spread its ports, but only with the same finished boxes.
        var pinnedRows = nodes.Any(node => node.ContainsKey("row"));
        var freeTracks = geometry.AutomaticShowcase && flows.Count <= 32
            && nodes.All(node => !node.ContainsKey("yOffset")) && !flows.Any(HasPinnedFlowGeometry);
        var fans = freeTracks && verifyRenderedSvg is not null && nodes.Count <= 24 && nodes.All(node => !node.ContainsKey("height"))
            ? IncomingFans.Find(nodes, flows, pinnedRows ? 3 : 4) : null;
        var fixedRows = pinnedRows && nodes.All(node => node.ContainsKey("row"));
        if (fixedRows && fans is null) return CompileAtRows(compilation, geometry);
        var assigned = fixedRows ? new StageRowPlan(nodes) : AssignMissingStageRows(geometry, verifyPlacement: discover ? (index, row, yOffset) =>
            CompileNodeEdit(index, row, yOffset, qualityProfile == "showcase") is { } next && DataflowRepairs.NodeEditPreservesLabels(null, next) : null);
        var (baseline, ordered) = assigned;
        var (unshifted, distribute) = (assigned.Unshifted, assigned.Distribute);
        var automaticTracks = freeTracks && !pinnedRows;
        var automaticRows = automaticTracks && nodes.Count <= 24;
        var eligibleSpread = automaticRows && verifyRenderedSvg is not null;
        var orders = new List<RowPlan>();
        Result Compile(List<JsonObject> rows, bool compareRows, RowRouting? routing = null)
        {
            var input = compilation with
            {
                Rows = rows, AutomaticTracks = automaticTracks, MeasureFans = pinnedRows && fans is not null,
                ChannelProbe = automaticRows && ordered is not null && routing is null ? channelProbe : null,
                MeasureSpreadLegend = eligibleSpread,
                Outside = routing?.Outside, InitialPlan = routing?.InitialPlan, InitialChannels = routing?.InitialChannels,
                VerticalPairs = routing?.VerticalPairs ?? VerticalPairs, CompareTies = routing?.CompareTies, Fans = routing?.Fans,
            };
            var result = CompileAtRows(input, geometry, compareRows);
            if (automaticRows && !ReferenceEquals(rows, baseline) && result.Routing?.RowPlan is { } order && routing is null) orders.Add(order);
            return result;
        }
        // Resolve local caption and terminal details only for the winning rows.
        // An extra turn around a hub must not disqualify a good global ordering.
        static Result Finish(Result result) => result.FinishRouting?.Invoke() ?? result;
        // Speculative layouts must pass the complete check. Discard diagnostics
        // from a rejected trial so the original failure remains actionable.
        Result? CheckedRows(List<JsonObject>? rows, RowRouting? routing, Func<Result, Result?> select)
        {
            if (rows is null) return null;
            return Isolated(() =>
            {
                try
                {
                    if (select(Finish(Compile(rows, true, routing))) is { } checkedScene && verified(checkedScene)) return checkedScene;
                }
                catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
                return null;
            });
        }
        var flexible = automaticRows && nodes.All(node => !node.ContainsKey("height"));
        Result? AlignStages(Result before)
        {
            // A planar order can still wrap a caption. Try the next bypass only
            // after fitting and checking the finished drawing.
            foreach (var grid in OrderedLanes.OrderedGrids(ctx, Doc(), (node, row) => geometry.MeasureNode(node, row), before.Routing!))
                if (FitGrid(before, grid) is { } aligned) return aligned;
            return FitGrid(before, null);
        }
        Result? FitGrid(Result before, LaneGrid? grid)
        {
            var prior = before.Routing!;
            var rows = grid?.Rows ?? IncomingFans.BridgeRows(ctx, Doc());
            if (rows is null) return null;
            var (lanes, outside, over, crossover) = (grid?.Lanes, grid?.Outside, grid?.Over, grid?.Crossover);
            var centered = crossover is not null || grid?.Compact == true;
            var perimeterTrips = grid?.Outlet is not null ? 2 : over is not null && lanes?.Get(over)?.Wrap is not null ? 1 : 0;
            var initialPlan = lanes is null ? null : new PortPlan(centered ? "centered" : "default") { Lanes = lanes };
            return CheckedRows(rows, new() { Outside = outside, InitialPlan = initialPlan }, scene =>
            {
                if (scene.Routing is not { } routing) return null;
                // Reserve caption space for the actual facing ports before giving
                // up a side to resolve a temporarily crowded fan.
                var next = DataflowCompilation.WithLabelGutters(Doc(), routing, outside, () => routing.Refit!(outside, null), force: true, lanes: lanes, previous: prior.Routes);
                if (next?.Routing is not { } plan) return null;
                // A through lane can reduce several crossings to one. A local
                // fan can keep just the crossing between its two diagonals.
                var allowedCrossings = crossover is not null || (lanes is not null && perimeterTrips == 0 && prior.Crossings > 1) ? 1 : 0;
                var minimumSaved = grid is not null && !centered ? 1 : 0;
                if (plan.RoundedDiagonals.Count > 0 || plan.Crossings > allowedCrossings
                    || plan.MergedTurns > 0 || plan.TouchingTurns > 0 || SharedCorridorCount(plan) > 0
                    || plan.Height > prior.Height || (grid?.Compact == true && plan.Height == prior.Height)
                    || DetachedFlowLabels(plan, 0, Layout.TrackGap).Count > 0 || !ReturnRouting.ClearsTurns(prior, plan, minimumSaved)
                    || (before.HasLegend && !next.HasLegend)) return null;
                if (crossover is not null && plan.Crossings > 0
                    && plan.CrossedFlows!.Get(over!)?.Any(flow => ReferenceEquals(flow, crossover)) != true) return null;
                if (centered && plan.Bends > prior.Bends) return null;
                if (perimeterTrips > 0 && plan.Bends > prior.Bends + 2) return null;
                // Charge perimeter routes for doubling back beyond the Manhattan
                // distance between their final ports. Centered grids must fit
                // within that distance, independent of caption gutter widths.
                var travelLimit = centered ? 0 : 3 * Layout.ColGap * (perimeterTrips > 0 ? perimeterTrips : prior.Crossings - plan.Crossings);
                double extra = 0;
                foreach (var (flow, route) in plan.Routes!.Entries)
                {
                    var previous = prior.Routes!.Get(flow)!;
                    var isOver = ReferenceEquals(flow, over);
                    var maxBends = centered || lanes is null ? 2 : isOver ? 4 : 3;
                    if ((isOver || grid?.Outlet is not null) && plan.ClearsHeadings?.Invoke(route) != true) return null;
                    if (route.Bends > maxBends || route.Stretch > (lanes?.Get(flow)?.Wrap is not null ? 3 : 1.35)
                        || (route.Rect?.Lines is not null && previous.Rect?.Lines is null)) return null;
                    extra += route.Length - (perimeterTrips > 0 || centered ? route.Direct : previous.Length);
                }
                return grid is not null && extra > travelLimit + 0.0001 ? null : next;
            });
        }
        Result? Reduced(Result scene) => (FinishLayout(scene, verified) ?? scene) with { Straighten = null, ClearTracks = null };
        Result? TryFans(Result? before, bool legend)
        {
            if (fans is null || (before is not null && before.Routing is null)) return null;
            var rows = before is not null ? nodes.Select(node => StageRows.WithRow(ctx, node, before.Routing!.Boxes!.Get(node.Id())!.Row())).ToList() : ordered ?? baseline;
            var seeds = new IncomingFans.FanSeeds(fans, rows, before is not null ? ordered : distribute?.Invoke(), Doc(), pinnedRows);
            return IncomingFans.ChooseFanLayout(ctx, before, seeds, seed => CheckedRows(seed as List<JsonObject> ?? [.. seed], new() { Fans = fans }, scene =>
            {
                var next = Reduced(scene)!;
                if (next.Routing is not { } plan || (legend && !next.HasLegend)) return null;
                if (pinnedRows && rows.Any(node =>
                {
                    Box a = before!.Routing!.Boxes!.Get(node.Id())!, b = plan.Boxes!.Get(node.Id())!;
                    return a.Y != b.Y || a.X != b.X || a.Height != b.Height || a.Width != b.Width;
                })) return null;
                var loose = DetachedFlowLabels(plan, 0, 14);
                return loose.Count > 0 ? next.With(plan.FinishLabels!(loose, null)) : next;
            }));
        }
        // Compare a compact read/write column with the inferred layout. It
        // can also recover a failed layout without displacing a visible key.
        Result? CompactExchange()
        {
            if (!flexible || ordered is null || distribute is null || VerticalPairs is not null) return null;
            if (RowBypasses.CompactColumn(ordered, Doc(), distribute) is not { } compact) return null;
            return CheckedRows(compact.Rows, compact.Routing, scene =>
            {
                var next = Reduced(scene)!;
                if (next.Routing is not { } plan || next.Crossings > 1 || next.Budget!.MaxBends > 4 || next.MaxStretch > 2
                    || plan.MergedTurns > 0 || plan.TouchingTurns > 0 || SharedCorridorCount(plan) > 0
                    || plan.Routes!.Values.Count(route => route.Bends == 0) * 2 < plan.Routes.Count) return null;
                var loose = DetachedFlowLabels(plan, 0, 14);
                var labels = loose.Count > 0 ? plan.FinishLabels!(loose, null) : null;
                return DetachedFlowLabels(plan).Count > 0 ? null : next.With(labels);
            });
        }
        Result ChooseGrid()
        {
            var chosen = Finish(CompileInferredRows(baseline, ordered, assigned.Alternative, rows => Compile(rows, ordered is not null || unshifted is not null), unshifted));
            if (!flexible || chosen.Crossings == 0 || chosen.Routing is null) return chosen;
            if (CompactExchange() is { } compact && compact.Crossings < chosen.Crossings && compact.Bends <= chosen.Bends
                && compact.Budget!.MaxBends <= chosen.Budget!.MaxBends && compact.Distance <= chosen.Distance * 1.08
                && (!chosen.HasLegend || compact.HasLegend)) return compact;
            // Keep already-routed alternatives for a final comparison. Do not
            // repeat the row search or route any additional diagrams.
            var alternatives = new List<Result>();
            Result? TryRows(List<JsonObject>? rows, Func<Result, Result, Bypass?, bool> accept, RowRouting? routing = null) => CheckedRows(rows, routing, next =>
            {
                if (verifyRenderedSvg is not null && next.Routing is not null && next.Crossings < chosen.Crossings) alternatives.Add(next);
                return accept(chosen, next, routing?.Outside) ? next : null;
            });
            // Try a wider distribution when a blocked stage forces several
            // turns along one shaft. Then target any remaining intersections.
            List<JsonObject>? spread = null;
            if (chosen.Routing.MergedTurns > 0 || chosen.Budget!.MaxBends >= 4)
            {
                spread = distribute?.Invoke();
                chosen = TryRows(spread, (before, after, _) => ClearsCrowdedTurns(before, after)) ?? chosen;
            }
            if (chosen.Routing!.RowPlan is not { } rowPlan) return chosen;
            // All proposals must beat the same finished diagram. Their extra
            // bend and distance allowances cannot accumulate.
            var best = chosen;
            foreach (var (rows, routing) in RowBypasses.Options(ctx, [rowPlan, .. orders]))
            {
                if (TryRows(rows, RowBypasses.ClearsRowCrossing, routing) is { } next && next.Crossings < best.Crossings) best = next;
                if (best.Crossings == 0) break;
            }
            Result? ImproveRows(Result current)
            {
                Result? result = null;
                bool Improves(Result _, Result next, Bypass? outside) => (result is null || next.Crossings < result.Crossings)
                    && ClearsCrowdedTurns(current, next)
                    && DetachedFlowLabels(next.Routing!, 0).Count <= DetachedFlowLabels(current.Routing!, 0).Count
                    && ReturnRouting.ClearsTurns(current.Routing!, next.Routing!);
                foreach (var (rows, routing) in RowBypasses.CrowdedRowOptions(ctx, current, spread))
                {
                    result = TryRows(rows, Improves, routing) ?? result;
                    if (result?.Crossings == 0) break;
                }
                return result;
            }
            Result? Untangle(Result current)
            {
                if (verifyRenderedSvg is null || current.Routing is not { } routing || current.Crossings < 4) return null;
                if ((spread ?? distribute?.Invoke()) is not { } seed) return null;
                // Try one order and its reflection. If neither works, check
                // whether a vertical fork needs the inter-row tracks to itself.
                foreach (var reserve in new[] { false, true })
                {
                    Result? result = null;
                    foreach (var rows in ThroughLanes.ThroughLaneOrders(ctx, seed, Doc(), reserve))
                    {
                        result = CheckedRows(rows, new(), scene =>
                        {
                            var next = FinishLayout(scene, verified) ?? scene;
                            if (result is not null && next.Crossings >= result.Crossings) return null;
                            return next.Routing is { } plan && plan.Counterflows.Count <= routing.Counterflows.Count
                                && (!current.HasLegend || next.HasLegend) && RowBypasses.ClearerGrid(current, next) ? next : null;
                        }) ?? result;
                    }
                    if (result is not null) return result;
                }
                return null;
            }
            return best.Crossings > 0 ? best with { ImproveRows = ImproveRows, Alternatives = alternatives, Untangle = Untangle } : best;
        }
        Func<Result, Result?>? tryFans = fans is null ? null : before => TryFans(before, before.HasLegend);
        try
        {
            return ChooseGrid() with { TryFans = tryFans, AlignStages = flexible ? AlignStages : null };
        }
        catch (ArchifyDiagnosticException failure) when (LayoutFailure(failure))
        {
            var visibleLegend = failure.Data["visibleLegend"] is true;
            if (CompactExchange() is { } compact && (!visibleLegend || compact.HasLegend)) return compact;
            if (!eligibleSpread) throw;
            var groups = new JsMap<string, List<JsonObject>>();
            foreach (var node in nodes)
            {
                var key = node.ContainsKey("stage") ? Js.Stringify(node["stage"]) : "\0undefined";   // Map keys are the raw stage values
                if (!groups.Has(key)) groups.Set(key, []);
                groups.Get(key)!.Add(node);
            }
            var rowMap = new JsMap<JsonObject, double>();
            foreach (var group in groups.Values)
                for (var index = 0; index < group.Count; index++)
                    rowMap.Set(group[index], group.Count == 1 ? 2 : Js.Round(4.0 * index / (group.Count - 1)));
            var spread = nodes.Select(node => StageRows.WithRow(ctx, node, rowMap.Get(node))).ToList();
            // A spread that recovers validation can still collapse several
            // incoming arrows onto the same shaft.
            if (CheckedRows(spread, null, scene => !visibleLegend || scene.HasLegend ? scene : null) is { } candidate)
                return fans is null ? candidate : candidate with { TryFans = tryFans };
            // A vertical read/write pair has its own alternate anchors. Give
            // those a chance before selecting a fallback without a comparison.
            if (fans is not null && (VerticalPairs is not null || DataflowTracks.VerticalExchanges(Doc()).Count == 0)
                && TryFans(null, visibleLegend) is { } recovered) return recovered;
            throw;
        }
    }

    // dataflow-layout.mjs assignMissingStageRows.
    internal StageRowPlan AssignMissingStageRows(DataflowGeometry geometry, bool? canReorderOption = null, Func<int, double, double, bool>? verifyPlacement = null)
    {
        // A required face is relative to its node. The compiler can still fit
        // omitted rows while honoring that face on the completed route.
        var canReorder = canReorderOption ?? !flows.Any(geometry.AutomaticShowcase ? JointLabelRouting.HasPinnedFlowPosition : HasPinnedFlowGeometry);
        var areaTop = Layout.DiagramAreaTop;
        var areaBottom = geometry.AutomaticShowcase ? double.PositiveInfinity : geometry.InitialViewBox[1] - Layout.StageBottomPad;
        model?.StageRowsCall(nodes, flows, canReorder, areaTop, areaBottom, geometry.MeasureNode);
        try
        {
            var result = StageRows.AssignStageRows(ctx, nodes, flows, canReorder, geometry.MeasureNode, areaTop, areaBottom, model is null ? null : model.Searched,
                verifyPlacement, compareStages: geometry.AutomaticShowcase);
            model?.StageRowsResult(result.Baseline, result.Ordered);
            return result;
        }
        catch (ArchifyDiagnosticException error) when (model is not null && error.Diagnostics.Count > 0)
        {
            model.StageRowsError(error);
            throw;
        }
    }

    static bool ClearsCrowdedTurns(Result before, Result after)
    {
        if (after.Routing is not { } b) return false;
        var a = before.Routing!;
        // Moving one row and one stage farther can untangle a fan. Spend that
        // distance only when it removes both a crossing and the last ambiguous
        // caption, including labels just outside the 4px clearance.
        bool UntanglesLabels() => b.Crossings < a.Crossings
            && after.Distance <= before.Distance + Layout.ColGap + (Layout.RowTops[1] - Layout.RowTops[0])
            && DetachedFlowLabels(a, 4).Count > 0 && DetachedFlowLabels(b, 4).Count == 0
            && ReturnRouting.ClearsTurns(a, b);
        return b.MergedTurns <= a.MergedTurns && b.TouchingTurns <= a.TouchingTurns
            && (b.MergedTurns < a.MergedTurns || b.Crossings < a.Crossings || after.Budget!.MaxBends < before.Budget!.MaxBends)
            && b.Crossings <= a.Crossings && b.Bends < a.Bends
            && b.Width <= a.Width && b.Height <= a.Height + 36
            && (after.Distance + 48 * b.Bends <= before.Distance + 48 * a.Bends || UntanglesLabels())
            && after.Budget!.MaxBends <= before.Budget!.MaxBends
            && after.MaxStretch <= Math.Max(1.35, before.MaxStretch) + 0.0001
            && SharedCorridorCount(b) <= SharedCorridorCount(a)
            && DetachedFlowLabels(b).Count <= DetachedFlowLabels(a).Count
            && (!before.HasLegend || after.HasLegend);
    }

    Result CompileInferredRows(List<JsonObject> baseline, List<JsonObject>? ordered, Func<List<JsonObject>?>? alternative,
        Func<List<JsonObject>, Result> compile, List<JsonObject>? unshifted)
    {
        if (ordered is null && unshifted is null) return compile(baseline);
        Result? TryLayout(List<JsonObject>? rows)
        {
            if (rows is null) return null;
            try { return compile(rows); }
            catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { return null; }
        }
        // A clean assignment with fewer bends than the original row changes
        // would require needs no second full routing pass.
        var candidate = TryLayout(ordered) ?? (ordered is not null ? TryLayout(unshifted) : null);
        if (candidate is not null && candidate.Crossings == 0 && candidate.Budget!.MaxBends <= 2 && candidate.MaxStretch <= 1.35
            && baseline.All(node => !node.ContainsKey("yOffset") && !node.ContainsKey("height")))
        {
            var lookup = DataflowTracks.ById(baseline);
            var changed = flows.Count(flow => flow.Str("from") is { } a && flow.Str("to") is { } b && lookup.Get(a) is { } from && lookup.Get(b) is { } to
                && from.Stage() != to.Stage() && from.Row() != to.Row());
            if (candidate.Bends < changed * 2) return candidate;
        }
        static double Cost(Result layout) => layout.Distance + layout.Bends * 48 + layout.Crossings * 160;
        static Result? Better(Result? original, Result? next)
        {
            if (original is null || next is null) return original ?? next;
            var (a, b) = (original.Budget!, next.Budget!);
            var fewerConflicts = next.Crossings < original.Crossings && next.Bends < original.Bends;
            // One short branch around a sibling can have the largest stretch
            // even when the new order removes several longer detours. Allow it
            // only if fewer routes exceed the target and none doubles back far
            // enough to cost more than a round trip.
            var shorterDetours = fewerConflicts && next.Distance < original.Distance
                && b.MaxBends <= a.MaxBends && next.MaxStretch <= 2
                && b.RoutesOverSuggestedBends <= a.RoutesOverSuggestedBends
                && b.RoutesOverSuggestedStretch < a.RoutesOverSuggestedStretch;
            return next.Crossings <= original.Crossings && Cost(next) < Cost(original)
                && (fewerConflicts || b.RoutesOverSuggestedBends <= a.RoutesOverSuggestedBends)
                && (shorterDetours || next.MaxStretch <= Math.Max(1.35, original.MaxStretch) + 0.0001) ? next : original;
        }
        Result original;
        try { original = compile(baseline); }
        catch (ArchifyDiagnosticException error) when (LayoutFailure(error))
        {
            if ((candidate ?? TryLayout(unshifted) ?? TryLayout(alternative?.Invoke())) is { } recovery) return recovery;
            throw;
        }
        var selected = Better(original, candidate)!;
        if (alternative is null || selected.Crossings == 0 || !ReferenceEquals(selected, original)) return selected;
        return Better(original, TryLayout(alternative()))!;
    }

    // compileAtRows. `dataflow: { ...options.dataflow, nodes: rows }` is the rows list beside the shared flows.
    Result CompileAtRows(RowsInput input, DataflowGeometry geometry, bool compareRows = false)
    {
        var doc = Doc(input.Rows);
        var automaticTracks = input.AutomaticTracks;
        // The carrier's diagnostics become what this attempt recorded (rendererFailure under isolated recording).
        // ponytail: `{ capture: Boolean(template && discoverFixes) }` has no port counterpart (Diagnostics.cs:87).
        Result? Attempt(PortPlan plan, Probe? probe, BypassCapture capture)
        {
            // Reuse the winning row assignment and port plan. A wider gap
            // needs a fresh route and label pass, not another grid search.
            if (automaticTracks && probe is not null)
                capture.SideBypass = probe.Side is "left" or "right" ? new(probe.Flow, probe.Side) { Internal = true } : probe.Baseline.SideBypass;
            capture.Refit = (outside, refit) =>
            {
                var initialPlan = plan;
                // A later gap repair may share the target of a side bypass.
                // Keep its terminal faces while the new gutters move its riser.
                if (outside?.Internal == true && probe?.Points.Count == 5
                    && probe.Proposal.Sides is { FromSide: "top" or "bottom", ToSide: "left" or "right" } sides)
                    initialPlan = plan with { Channels = WithChannel(plan.Channels, probe.Flow, sides) };
                if (refit?.Diagonals is { } diagonals)
                {
                    var options = DataflowTracks.InterRowChannels(doc, capture, previous: plan.Channels, inletPair: capture.CrowdedInlet ? diagonals : null);
                    if (diagonals.FirstOrDefault(flow => options.Has(flow) && plan.Channels?.Has(flow) != true) is not { } diagonal) return null;
                    initialPlan = plan with { Mode = "separate", Channels = WithChannel(plan.Channels, diagonal, options.Get(diagonal)) };
                }
                return CompileAtRows(input with
                {
                    InitialPlan = initialPlan, Outside = outside ?? input.Outside, Scene = input.Scene with { DiscoverFixes = false },
                    WideSplits = refit?.WideSplits ?? input.WideSplits, WideInlet = refit?.WideInlet ?? input.WideInlet,
                }, new DataflowGeometry(ctx, dataflow, qualityProfile));
            };
            return Isolated(() =>
            {
                try { return new DataflowCompilation(ctx, dataflow, input, geometry, qualityProfile, plan, probe, capture, compareRows || input.MeasureFans).Run(); }
                catch (ArchifyDiagnosticException error)
                {
                    var rethrown = new ArchifyDiagnosticException(error.Message, ctx.Diagnostics.RendererFailure(error).diagnostics);
                    foreach (DictionaryEntry entry in error.Data) rethrown.Data[entry.Key] = entry.Value;   // error.visibleLegend
                    throw rethrown;
                }
            });
        }
        static Channels WithChannel(Channels? channels, JsonObject flow, (string FromSide, string ToSide) sides)
        {
            var next = channels?.Clone() ?? new();
            next.Set(flow, sides);
            return next;
        }
        static bool Fits(BypassCapture candidate, BypassCapture baseline, Channels? crossing = null) =>
            candidate.Width <= baseline.Width && candidate.Height <= baseline.Height + 36
            && candidate.Routes!.Entries.All(entry =>
            {
                var (flow, route) = (entry.Key, entry.Value);
                var prior = baseline.Routes!.Get(flow)!;
                // Spend one extra turn on the outside approach only for a clear grid.
                var extra = candidate.Crossings == 0 && route.Bends == 3 && crossing?.Has(flow) == true && crossing.Get(flow).ToSide is "left" or "right" ? 1 : 0;
                return route.Bends <= prior.Bends + extra && route.Stretch <= Math.Max(1.35, prior.Stretch) + 0.0001;
            });

        var record = model?.Compile(input.Rows, flows, compareRows);
        BuildOutcome BuildWithBypass(PortPlan plan)
        {
            var build = record?.Build(plan);
            var baseline = new BypassCapture();
            Result? svg;
            try { svg = Attempt(plan, null, baseline); }
            catch (ArchifyDiagnosticException error) { build?.Failed(error); throw; }
            build?.Baseline(baseline, svg is null);
            bool TryOptions(List<Proposal>? options, Func<BypassCapture, bool> withinCrossingBudget)
            {
                foreach (var proposal in options ?? [])
                {
                    var candidate = new BypassCapture();
                    try
                    {
                        build?.Candidate(proposal);
                        var proposalSvg = Attempt(plan, new(proposal, baseline), candidate);
                        build?.Measured(candidate);
                        if (proposalSvg is null) { build?.ReturnedNull(); continue; }
                        var before = baseline.Routes!.Get(proposal.Flow)!;
                        var after = candidate.Routes!.Get(proposal.Flow)!;
                        build?.Judge(baseline, candidate, before, after, withinCrossingBudget);
                        var accepted = Fits(candidate, baseline) && after.Bends <= 2 && after.Length <= before.Length * 1.38 && withinCrossingBudget(candidate);
                        build?.Adopt(accepted);
                        if (!accepted) continue;
                        svg = proposalSvg;
                        baseline = candidate;
                        return true;
                    }
                    catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { build?.LayoutFailure(error); }
                }
                return false;
            }
            build?.Phase("options", baseline.Options);
            TryOptions(baseline.Options, candidate =>
                candidate.CrossedPairs!.Entries.All(entry => entry.Value <= baseline.CrossedPairs!.Get(entry.Key))
                && (candidate.Crossings < baseline.Crossings || candidate.Bends < baseline.Bends));
            // A compact route can trade an unpinned crossing for a much shorter path.
            // Keep the completed diagram inside its original crossing budget. Run
            // at most two passes so one shortened path can release a second corridor.
            var originalCrossings = baseline.Crossings;
            for (var pass = 0; pass < 2; pass++)
            {
                build?.Phase($"compact{pass}", baseline.CompactOptions);
                if (!TryOptions(baseline.CompactOptions, candidate =>
                    candidate.Crossings <= originalCrossings && candidate.Bends < baseline.Bends)) break;
            }
            return new(svg, baseline, plan);
        }

        (Result Svg, BypassCapture Baseline) FinishTerminals(Result svg, BypassCapture baseline, PortPlan plan, string mode = "bypass")
        {
            var straighten = mode != "bypass";
            if (baseline.Crossings < 2 && !baseline.Routes!.Values.Any(route => route.Bends >= 4)) return (svg, baseline);
            // Regenerate the second option against the accepted first route. The
            // ordinary proposal checks still verify labels, pins and painted ink.
            var tried = new JsSet<JsonObject>();
            while (tried.Count < 2)
            {
                if (baseline.TerminalOptions!(mode).FirstOrDefault(proposal => !tried.Has(proposal.Flow)) is not { } option) break;
                tried.Add(option.Flow);
                var candidate = new BypassCapture();
                try
                {
                    var next = Attempt(plan, new(option, baseline), candidate);
                    if (next is null || candidate.Width > baseline.Width || candidate.Height > baseline.Height
                        || candidate.MergedTurns > baseline.MergedTurns || candidate.TouchingTurns > baseline.TouchingTurns
                        || candidate.Crossings > baseline.Crossings
                        || (candidate.Bends >= baseline.Bends && candidate.Crossings > baseline.Crossings - 2)) continue;
                    if (straighten && (candidate.Counterflows.Count > baseline.Counterflows.Count || !ReturnRouting.ClearsTurns(baseline, candidate))) continue;
                    var gap = straighten ? 0 : Layout.LabelH / 2;
                    var before = DetachedFlowLabels(baseline, gap);
                    if (DetachedFlowLabels(candidate, gap).Any(flow => !before.Has(flow))) continue;
                    svg = next;
                    baseline = candidate;
                }
                catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
            }
            return (svg, baseline);
        }

        Result Route()
        {
            var (built, baseline, portPlan) = BuildWithBypass(input.InitialPlan
                ?? (input.InitialChannels is not null ? new("separate") { Channels = input.InitialChannels } : new()));
            var svg = built!;
            // A centered grid is a complete port assignment. Trying different
            // channels here would discard its lanes before fitting the captions.
            if (!geometry.AutomaticShowcase || baseline.Routes is null || portPlan.Mode == "centered"
                || input.Rows.Any(node => node.ContainsKey("height") || node.ContainsKey("yOffset")))
            {
                record?.Done(svg);
                return svg;
            }
            // Compare completed scenes. A failed caption proposal must not undo
            // a crossing reduction already achieved in the same gap.
            void Consider(Channels? channels = null, JsSet<JsonObject>? detached = null, bool splitCorners = false, FlowPairs? exchanges = null,
                DiagonalTurn? turn = null, Channels? crossing = null)
            {
                try
                {
                    var (paired, candidate, plan) = BuildWithBypass(crossing is not null
                        ? portPlan with { Mode = "separate", Channels = crossing }
                        : new("separate") { Channels = channels, SplitCorners = splitCorners, Exchanges = exchanges, Turn = turn });
                    // Corner clearance is a tie-breaker. Keep the row and crossing
                    // decisions made by the previous passes.
                    if (splitCorners && (candidate.TouchingTurns >= baseline.TouchingTurns
                        || candidate.Crossings != baseline.Crossings || candidate.Bends != baseline.Bends)) return;
                    var corridorChange = SharedCorridorCount(candidate) - SharedCorridorCount(baseline);
                    if (corridorChange > 0) return;
                    var improved = candidate.Bends < baseline.Bends || candidate.Crossings < baseline.Crossings
                        || candidate.MergedTurns < baseline.MergedTurns || corridorChange < 0;
                    if (exchanges is not null && candidate.TouchingTurns > baseline.TouchingTurns) return;
                    if (detached is not null)
                    {
                        var next = DetachedFlowLabels(candidate);
                        if (next.Any(flow => !detached.Has(flow))) return;
                        if (!splitCorners && next.Count >= detached.Count && !(exchanges is not null && improved)) return;
                    }
                    if (!Fits(candidate, baseline, crossing) || candidate.Crossings > baseline.Crossings
                        || candidate.Routes!.Entries.Any(entry => HasPinnedFlowGeometry(entry.Key)
                            && !entry.Value.Points.SequenceEqual(baseline.Routes!.Get(entry.Key)!.Points))
                        || candidate.MergedTurns > baseline.MergedTurns || !(detached is not null || improved)) return;
                    // Compare the shorter diagonal before selecting a row order.
                    // Keep labels on their own side of the crossing.
                    LabelPlacement? placement = null;
                    if (crossing is not null)
                    {
                        if (candidate.Bends >= baseline.Bends || candidate.TouchingTurns > baseline.TouchingTurns
                            || !ReturnRouting.ClearsTurns(baseline, candidate)) return;
                        placement = candidate.FinishLabels!(DetachedFlowLabels(candidate, 0), crossing);
                        if (DetachedFlowLabels(candidate, 0).Count > 0) return;
                    }
                    (portPlan, svg, baseline) = (plan, paired!.With(placement), candidate);
                }
                catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
            }
            // Sending to one peer and receiving from another can share a shaft
            // without triggering the fan or round-trip checks.
            if (baseline.Contested || baseline.MergedTurns > 0 || SharedCorridorCount(baseline) > 0) Consider();
            if (baseline.Crossings > 0 && baseline.Bends >= 4)
            {
                var channelProbe = input.ChannelProbe;
                var prior = baseline;
                var channels = DataflowTracks.InterRowChannels(doc, prior, stageOnly: channelProbe?.StageOnly == true);
                if (channels.Count > 0) Consider(channels: channels);
                // Only repeat row selection if the wider match actually changed a plan.
                if (channelProbe is { StageOnly: false, Used: false } && !ReferenceEquals(baseline, prior))
                {
                    var local = DataflowTracks.InterRowChannels(doc, prior, stageOnly: true);
                    channelProbe.Used = channels.Count != local.Count || channels.Keys.Any(flow => !local.Has(flow));
                }
                if (automaticTracks && DataflowTracks.CrossingChannel(baseline, portPlan.Channels) is { } crossing) Consider(crossing: crossing);
            }
            Result FinishRoutes()
            {
                // Opposing branches can push a same-row transfer into two different
                // port slots. Try the free row gaps before reserving caption rails.
                if (automaticTracks && baseline.Crossings == 0 && portPlan.Channels is not { Count: > 0 } && baseline.Bends >= 4)
                {
                    var jogs = new JsSet<JsonObject>();
                    foreach (var (flow, route) in baseline.Routes!.Entries)
                        if (DataflowTracks.Elbow(route.Points) && baseline.Boxes!.Get(flow.From())!.Cy == baseline.Boxes.Get(flow.To())!.Cy) jogs.Add(flow);
                    if (jogs.Count > 0)
                    {
                        var channels = DataflowTracks.InterRowChannels(doc, baseline, detached: jogs);
                        if (channels.Count > 0) Consider(channels: channels);
                    }
                }
                var initial = baseline;
                var detached = DetachedFlowLabels(baseline);
                if (detached.Count > 0)
                {
                    var channels = DataflowTracks.InterRowChannels(doc, baseline, detached: detached, previous: portPlan.Channels);
                    if (channels.Count > (portPlan.Channels?.Count ?? 0)) Consider(channels: channels, detached: detached);
                    // Two diagonals can flank the same caption. If moving both
                    // crosses a longer transfer, try freeing just one side.
                    if (automaticTracks && ReferenceEquals(baseline, initial) && baseline.Crossings == 0 && channels.Count == 2 && portPlan.Channels is not { Count: > 0 })
                    {
                        foreach (var (flow, sides) in channels.Entries.ToList())
                        {
                            Consider(channels: WithChannel(null, flow, sides), detached: detached);
                            if (!ReferenceEquals(baseline, initial)) break;
                        }
                    }
                }
                if (baseline.TouchingTurns > 0) Consider(channels: portPlan.Channels, detached: DetachedFlowLabels(baseline), splitCorners: true);
                // Retry only after choosing rows. Changing the initial label anchors
                // during row selection can displace an otherwise clear arrangement.
                var remaining = ReferenceEquals(baseline, initial) ? detached : DetachedFlowLabels(baseline);
                var exchanges = DataflowTracks.CrowdedExchanges(doc, baseline.Routes!, remaining);
                if (exchanges.Count > 0 || baseline.MergedTurns > 0) Consider(channels: portPlan.Channels, detached: remaining, exchanges: exchanges);
                // Compare paired channels with a fully routed baseline. A single
                // terminal adjustment can already eliminate several crossings.
                (svg, baseline) = FinishTerminals(svg, baseline, portPlan);
                if (baseline.Bends >= 4 && (baseline.Crossings > 0 || baseline.Contested || baseline.MergedTurns > 0)
                    && DataflowTracks.DiagonalExchange(doc, baseline.Routes) is { } turn)
                {
                    var channels = portPlan.Channels?.Clone() ?? new();
                    channels.Delete(turn.Out);
                    channels.Delete(turn.Back);
                    Consider(channels: channels, detached: DetachedFlowLabels(baseline), exchanges: exchanges, turn: turn);
                }
                if (baseline.Counterflows.Count > 0)
                {
                    var separated = ReturnRouting.SeparateCounterflows(new(svg, baseline, portPlan), exchanges, BuildWithBypass, Attempt, (a, b) => Fits(a, b));
                    (svg, baseline, portPlan) = (separated.Svg!, separated.Baseline, separated.PortPlan);
                }
                var finalDetached = ReferenceEquals(baseline, initial) ? detached : DetachedFlowLabels(baseline);
                // At an isolated crossing a plate can be close to both shafts.
                // Try a label-only move for that pair without reopening routing.
                var labels = finalDetached;
                if (finalDetached.Count == 0 && automaticTracks && baseline.Crossings == 1 && baseline.RowPlan is { } rowPlan)
                {
                    labels = new();
                    foreach (var flow in DetachedFlowLabels(baseline, 0).Where(rowPlan.CrossedFlows.Has)) labels.Add(flow);
                }
                if (labels.Count == 0) return svg;
                var placement = baseline.FinishLabels!(labels, null);
                var finished = svg.With(placement);
                if (finalDetached.Count == 0 || baseline.Crossings == 0) return finished;
                var pending = placement is not null ? DetachedFlowLabels(baseline) : finalDetached;
                foreach (var proposal in LabelOwnership.CaptionBypasses(pending, baseline.Routes!).Take(4))
                {
                    try
                    {
                        var candidate = new BypassCapture();
                        var next = Attempt(portPlan, new(proposal, baseline), candidate);
                        if (next is null || !Fits(candidate, baseline) || candidate.Height > baseline.Height
                            || candidate.TouchingTurns > baseline.TouchingTurns || candidate.MergedTurns > baseline.MergedTurns
                            || candidate.CrossedPairs!.Entries.Any(entry => entry.Value > baseline.CrossedPairs!.Get(entry.Key))) continue;
                        var unresolved = DetachedFlowLabels(candidate);
                        if (unresolved.Count < pending.Count && unresolved.All(pending.Has))
                        {
                            baseline = candidate;
                            return next;
                        }
                    }
                    catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
                }
                return finished;
            }
            Result FinishRouting()
            {
                var result = FinishRoutes();
                // Try a tighter bundle only on the final grid. Changing the pitch
                // during row selection can move crossings or displace a good caption.
                Result? SplitFans(Func<Result, bool> verified)
                {
                    if (!automaticTracks || baseline.MergedTurns == 0) return null;
                    try
                    {
                        var (next, candidate, _) = BuildWithBypass(portPlan with { Mode = "compact" });
                        if (next is null || candidate.MergedTurns >= baseline.MergedTurns || candidate.TouchingTurns > baseline.TouchingTurns
                            || candidate.Counterflows.Count > baseline.Counterflows.Count || candidate.Crossings > baseline.Crossings
                            || !Fits(candidate, baseline) || next.Distance > result.Distance
                            || SharedCorridorCount(candidate) >= SharedCorridorCount(baseline) || !ReturnRouting.ClearsTurns(baseline, candidate)) return null;
                        var loose = DetachedFlowLabels(candidate, 0);
                        var placement = loose.Count > 0 ? candidate.FinishLabels!(loose, null) : null;
                        if (loose.Count > 0 && (placement is null || DetachedFlowLabels(candidate, 0).Count > 0)) return null;
                        var scene = next.With(placement);
                        return verified(scene) ? scene : null;
                    }
                    catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { return null; }
                }
                if (!baseline.Routes!.Values.Any(route => route.Bends >= 4))
                    return automaticTracks && baseline.MergedTurns > 0 ? result with { ClearTracks = SplitFans } : result;
                Result? Straighten(Func<Result, bool> verified)
                {
                    Result? Direct(Result svg, BypassCapture routing)
                    {
                        var next = FinishTerminals(svg, routing, portPlan, "straight").Svg;
                        return !ReferenceEquals(next, svg) && verified(next) ? next : null;
                    }
                    // Free one terminal before straightening a neighbouring bridge.
                    // If the new corner fails validation, try the original slots.
                    foreach (var option in baseline.CornerOptions!().Take(4))
                    {
                        var candidate = new BypassCapture();
                        try
                        {
                            var corner = Attempt(portPlan, new(option, baseline), candidate);
                            if (corner is null || candidate.Width > baseline.Width || candidate.Height > baseline.Height + 24
                                || candidate.TouchingTurns > baseline.TouchingTurns || !ReturnRouting.ClearsTurns(baseline, candidate, 2)) continue;
                            if (Direct(corner, candidate) is { } straight) return straight;
                            if (verified(corner)) return corner;
                        }
                        catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
                    }
                    if (Direct(result, baseline) is { } terminal) return terminal;
                    foreach (var (pairs, outside) in DataflowTracks.VerticalReturnPlans(doc, baseline.Routes!, input.VerticalPairs, input.Outside))
                    {
                        try
                        {
                            var (next, candidate, _) = BuildWithBypass(portPlan with { VerticalPairs = pairs, Outside = outside ?? portPlan.Outside });
                            if (next is null || candidate.Bends >= baseline.Bends || candidate.Crossings > baseline.Crossings
                                || candidate.TouchingTurns > baseline.TouchingTurns || candidate.MergedTurns > baseline.MergedTurns
                                || !Fits(candidate, baseline) || SharedCorridorCount(candidate) > SharedCorridorCount(baseline)
                                || !ReturnRouting.ClearsTurns(baseline, candidate)) continue;
                            var previous = DetachedFlowLabels(baseline, 0);
                            if (DetachedFlowLabels(candidate, 0).All(previous.Has) && verified(next)) return next;
                        }
                        catch (ArchifyDiagnosticException error) when (LayoutFailure(error)) { }
                    }
                    return null;
                }
                Result? ClearTracks(Func<Result, bool> verified)
                {
                    if (!automaticTracks) return null;
                    var next = FinishTerminals(result, baseline, portPlan, "gap").Svg;
                    if (!ReferenceEquals(next, result) && verified(next)) return next;
                    return CrowdedTracks.ClearCrowdedTracks(baseline, stages.Count - 1, (probe, capture) => Attempt(portPlan, probe, capture), verified)
                        ?? SplitFans(verified);
                }
                return result with { Straighten = Straighten, ClearTracks = ClearTracks };
            }
            record?.Done(svg);
            return compareRows ? svg with { FinishRouting = FinishRouting } : FinishRouting();
        }

        try { return Route(); }
        catch (ArchifyDiagnosticException initial) when (LayoutFailure(initial))
        {
            var retries = new List<PortPlan> { new("rebalance") };
            if (geometry.AutomaticShowcase && !compareRows && !flows.Any(HasPinnedFlowGeometry)
                && !input.Rows.Any(node => node.ContainsKey("height") || node.ContainsKey("yOffset"))
                && DataflowTracks.DiagonalExchange(doc) is { } turn) retries.Add(new("separate") { Turn = turn });
            foreach (var plan in retries)
            {
                try
                {
                    if (BuildWithBypass(plan).Svg is not { } recovered) continue;
                    record?.Done(recovered);
                    return recovered;
                }
                catch (ArchifyDiagnosticException error) when (LayoutFailure(error))
                {
                    // A failed geometry proposal leaves the original actionable diagnosis.
                }
            }
            record?.Failed(initial);
            throw;
        }
    }
}

// `build(portPlan, probe, capture)`: one instance per build. The closure state of
// `build` and of the module factories it calls is the field set; a module's state that validation reads later through a
// getter (`viewBox`, `pathCache`, `resolvedLabelRects`, `resolvedLabelPoints`, `resolvedCrossoverFlows`,
// `automaticSourceSides`, the `compositionFrames` heights) stays shared because it is a field.
internal sealed partial class DataflowCompilation
{
    // `{ points, d }` route records; `ViaIndex` stands in for upstream's identity lookup of authored via points
    // (dataflow-validation.mjs): per routed point, the index of the `flow.via` element it is, or -1.
    internal sealed record RoutedPath(string D, List<Pt> Points, IReadOnlyList<int>? ViaIndex = null);

    // A bypass proposal (dataflow-proposals.mjs): `flow` is the flow object itself, never a copy (identity keys).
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

    // One `routes` entry (dataflow-proposals.mjs). `Routed` is the pathFor record whose `points` it carries.
    // finishLabels replaces `Rect` in place.
    internal sealed record RouteMetrics(RoutedPath Routed, (string FromSide, string ToSide) Sides, LabelRect? InitialRect, double Length, int Bends,
        double Stretch, double MarkerScale, double Stroke, double Direct)
    {
        public LabelRect? Rect { get; set; } = InitialRect;
        public List<Pt> Points => Routed.Points;
    }

    // The `capture` object buildWithBypass passes; `Object.assign(capture, {…})` fills it (dataflow-proposals.mjs).
    internal sealed class BypassCapture
    {
        public int Crossings;
        public JsMap<int, int>? CrossedPairs;
        public int Bends;
        public JsMap<JsonObject, RouteMetrics>? Routes;
        public List<Proposal>? Options;
        public List<Proposal>? CompactOptions;
        public double Width, Height;
        public RowPlan? RowPlan;
        public JsMap<string, Box>? Boxes;
        public JsMap<JsonObject, List<JsonObject>>? CrossedFlows;
        public List<(JsonObject First, JsonObject Second)> Counterflows = [];
        public List<JsonObject> RoundedDiagonals = [];
        public int MergedTurns, TouchingTurns;
        public bool Contested, CrowdedInlet, HasDenseSplit;
        public Bypass? SideBypass;
        public Func<IEnumerable<Proposal>>? CornerOptions;
        public Func<string, List<Proposal>>? TerminalOptions;   // 'bypass' | 'straight' | 'gap'
        public Func<string>? RenderRoundedCrossovers;
        public Func<string, double>? HeadingBottom;
        public Func<RouteMetrics, bool>? ClearsHeadings;
        public Func<Bypass?, Refit?, Result?>? Refit;
        public Func<JsSet<JsonObject>, JsMap<JsonObject, (string FromSide, string ToSide)>?, LabelPlacement?>? FinishLabels;
    }

    // The build result (dataflow-proposals.mjs); the compareRows metrics are zero/null when not measured.
    internal sealed record Result(string Svg, int Crossings = 0, RouteBudget? Budget = null)
    {
        public Func<ReferenceLabelGeometry>? LabelGeometry { get; init; }
        public Func<int, EndpointRoute>? EndpointRoute { get; init; }
        public NodeEditGeometry? NodeEditGeometry { get; init; }
        // Distance is NaN when not measured: every comparison with it is false, as with undefined.
        public int Bends { get; init; }
        public double Distance { get; init; } = double.NaN;
        public BypassCapture? Routing { get; init; }
        // What compileAtRows and compileDataflowRows add to a scene; a copy (`with`) keeps them, as upstream's spread does.
        public Func<Result>? FinishRouting { get; init; }
        public Func<Func<Result, bool>, Result?>? Straighten { get; init; }
        public Func<Func<Result, bool>, Result?>? ClearTracks { get; init; }
        public Func<Result, Result?>? ImproveRows { get; init; }
        public List<Result>? Alternatives { get; init; }
        public Func<Result, Result?>? Untangle { get; init; }
        public Func<Result, Result?>? TryFans { get; init; }
        public Func<Result, Result?>? AlignStages { get; init; }
        // These are the finished routes, including any accepted bypass. The
        // proposal search has already measured every pair of paths.
        public Result Measured()
        {
            var paths = Routing!.Routes!.Values.ToList();
            return this with
            {
                Crossings = Routing.Crossings, Bends = Routing.Bends, Distance = paths.Aggregate(0.0, (sum, route) => sum + route.Length),
                Budget = Geometry.RouteBudgetMetrics(paths.Select(route => new RoutedRelation(route.Points))),
            };
        }
        // `budget.maxStretch`, whose null reads as 0 in every comparison.
        public double MaxStretch => Budget?.MaxStretch ?? 0;
        public bool HasLegend => Svg.Contains(" data-legend=\"\"", StringComparison.Ordinal);
        // `Object.assign(result, placement)`.
        public Result With(LabelPlacement? placement) => placement is null ? this : this with { Svg = placement.Svg, NodeEditGeometry = placement.NodeEditGeometry ?? NodeEditGeometry };
    }

    // compileDataflowRows' per-scene options: `discoverFixes`, `verifyNodeRowEdit`, `verifyLabelEdit`,
    // `measureNodeEditGeometry`, `measurePresentationEdit`.
    internal sealed record SceneOptions(bool DiscoverFixes, Func<int, double, Func<NodeEditGeometry>, bool>? VerifyNodeRowEdit,
        Func<int, JsonObject, Func<ReferenceLabelGeometry>, bool>? VerifyLabelEdit,
        bool MeasureNodeEditGeometry, bool MeasurePresentationEdit);

    // dataflow-proposals.mjs nodeEditGeometry `{ paths, routedRelations, labels, arrowheadMasks, pinnedLabels }`, keyed by flow index.
    internal sealed record NodeEditGeometry(JsMap<int, CrossingPath> Paths, JsMap<int, PinnedLabel> PinnedLabels, IReadOnlySet<string> ArrowheadMasks,
        Func<List<RoutedRelation>> RoutedRelations, List<LabelRect> Labels);
    internal sealed record PinnedLabel(LabelRect Rect, double Distance, double HalfStroke);

    readonly RenderContext ctx;
    readonly JsonObject dataflow;
    readonly JsonObject meta;
    readonly string? locale;
    readonly string? qualityProfile;
    readonly DataflowGeometry geometry;
    readonly RowsInput input;
    readonly PortPlan plan;
    readonly JsMap<JsonObject, LaneTrack>? lanes;
    readonly Channels? channels;
    readonly FlowPairs? exchanges, verticalPairs;
    readonly DiagonalTurn? turn;
    readonly List<(JsonObject First, JsonObject Second)>? returns;
    readonly Bypass? outside;
    readonly Probe? probe;
    readonly BypassCapture? capture;
    readonly bool compareRows;

    readonly SceneOptions scene;
    readonly List<JsonObject> stages;
    readonly List<JsonObject> authoredNodes;
    readonly List<JsonObject> flows;
    readonly bool automaticShowcase;
    readonly double[] viewBox;
    readonly double contextFontMinimum;
    readonly JsMap<string, Box> nodes = new();
    // node.autoHeightInset (dataflow-routing.mjs), kept beside the shared Box.
    readonly JsMap<string, double> autoHeightInset = new();
    readonly JsMap<JsonObject, string> automaticSourceSides = new();
    readonly JsMap<string, int> nodeSteps = new();

    public DataflowCompilation(RenderContext ctx, JsonObject dataflow, RowsInput input, DataflowGeometry geometry, string? qualityProfile,
        PortPlan plan, Probe? probe, BypassCapture? capture, bool compareRows)
    {
        this.ctx = ctx;
        this.input = input;
        scene = input.Scene;
        this.dataflow = dataflow;
        this.qualityProfile = qualityProfile;
        this.geometry = geometry;
        this.plan = plan;
        (lanes, channels, exchanges, turn, returns) = (plan.Lanes, plan.Channels, plan.Exchanges, plan.Turn, plan.Returns);
        verticalPairs = plan.VerticalPairs ?? input.VerticalPairs;
        outside = plan.Outside ?? input.Outside;
        this.probe = probe;
        this.capture = capture;
        this.compareRows = compareRows;

        meta = ctx.Meta!;
        locale = meta.Str("locale");
        stages = dataflow["stages"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        authoredNodes = input.Rows;
        flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        automaticShowcase = geometry.AutomaticShowcase;
        viewBox = [.. geometry.InitialViewBox];   // `[...initialViewBox]`, a copy per build
        contextFontMinimum = geometry.ContextFontMinimum;
        legendCatalog = LegendCatalog();
        changeReview = ChangeMarks.ChangeReviewFor(dataflow["nodes"].AsArrayOrEmpty(), dataflow["flows"].AsArrayOrEmpty());
        changeMarkers = ChangeMarks.ChangeMarkerDefinitions(changeReview, connector: true);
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
        FitCaption = other.FitCaption, Detail = other.Detail, Leader = other.Leader, FlowLabel = other.FlowLabel,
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


    Frame StageFrame(JsonObject stage, int index) => new(
        StageX(index) - StageWidth(index) / 2, Layout.StageY, StageWidth(index), viewBox[1] - Layout.StageY - Layout.StageBottomPad,
        Radius: 10, Kind: "stage", Label: stage.Str("label"), Id: JsonValue.Create(index));

    // build.
    public Result? Run()
    {
        // `new Map(entries)`: first position, last value.
        foreach (var node in authoredNodes) nodes.Set(node.Str("id") ?? "undefined", geometry.MeasureNode(node));
        // Move one outgoing arrow off a crowded mixed side when its
        // perpendicular exit has capacity and reaches the target with a clear corner.
        if (automaticShowcase && plan.Mode == "rebalance") RebalancePorts();
        if (plan.Mode == "rebalance" && automaticSourceSides.Count == 0) return null;
        CreateRouting();
        if (capture is not null) capture.HasDenseSplit = hasDenseSplit;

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
        CreateOutput();
        if (input.Outside?.Inner is not null) capture!.HeadingBottom = id => HeadingBottom((int)nodes.Get(id)!.Stage());
        // A perimeter track and its caption may pass several headings.
        // Check the actual wrapped titles after the final gutter refit.
        if (lanes is not null) capture!.ClearsHeadings = route => compositionFrames.Select((frame, i) =>
            new Rect(frame.X, frame.Y, frame.Width, HeadingBottom(i) - frame.Y)).All(heading =>
                (route.Rect is null || !Geometry.RectsOverlap(route.Rect, heading, 4))
                && SegmentsOf(route.Points).All(segment => !Geometry.SegmentIntersectsRect(segment, heading, 4)));
        return CreateProposals();
    }

    double HeadingBottom(int stage) => MeasureStageHeader(stages[stage], stage).LastLineBottom;

    // automaticSourceSides; runs on the 'rebalance' retry only.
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
