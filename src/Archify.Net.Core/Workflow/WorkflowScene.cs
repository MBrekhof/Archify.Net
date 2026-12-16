using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// resolveWorkflowLegendFootprint's result (workflow-layout.mjs:930-935).
internal sealed record WorkflowLegendFootprint(List<LegendEntry> WorkflowLegendEntries, double LegendPackingWidth, double LegendExtraHeight,
    double MinimumCanvasWidth);

// measureWorkflowNodeText's result (workflow-layout.mjs:1082); `field` is "label", "sublabel" or "tag".
internal sealed record WorkflowNodeTextOverflow(string Field, string Message, double RequiredWidthPx);
internal sealed record WorkflowNodeText(List<string> Problems, List<string> SecondaryProblems, List<WorkflowNodeTextOverflow> Overflows,
    BrandMarks.BrandTopRail? BrandRail, double OrdinaryRequiredWidthPx);

// createWorkflowLaneGeometry's result (:967-979): the canvas height, the lane lookups and the position helpers.
internal sealed class WorkflowLaneGeometry
{
    readonly RenderContext ctx;
    readonly WorkflowDoc w;
    readonly ReadableLayout layout;
    readonly double legendExtraHeight;

    public WorkflowLaneGeometry(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, double legendExtraHeight, double autoHeight, double[] initialViewBox)
    {
        (this.ctx, this.w, this.layout, this.legendExtraHeight) = (ctx, w, layout, legendExtraHeight);
        AutoHeight = autoHeight;
        InitialViewBox = initialViewBox;
        LaneIndex = Lookup(w, (_, index) => index);
        LaneLabels = Lookup(w, (lane, _) => lane["label"]);
    }

    public double AutoHeight { get; }
    public double[] InitialViewBox { get; }
    public JsMap<string, int> LaneIndex { get; }
    public JsMap<string, JsonNode?> LaneLabels { get; }

    static JsMap<string, T> Lookup<T>(WorkflowDoc w, Func<JsonObject, int, T> value)
    {
        var map = new JsMap<string, T>();
        for (var index = 0; index < w.Lanes.Count; index++) map.Set(IdKey(w.Lanes[index]["id"]), value(w.Lanes[index], index));
        return map;
    }
    int? IndexOf(JsonNode? laneId) => LaneIndex.Has(IdKey(laneId)) ? LaneIndex.Get(IdKey(laneId)) : null;

    public string NodeContext(JsonObject node)
    {
        var col = node.Num("col");
        var group = (w.Groups ?? []).FirstOrDefault(candidate => StrictEquals(candidate["lane"], node["lane"])
            && col >= candidate.Num("fromCol") && col <= candidate.Num("toCol"));
        var phase = (w.Phases ?? []).FirstOrDefault(candidate => col >= candidate.Num("fromCol") && col <= candidate.Num("toCol"));
        var parts = new[] { LaneLabels.Get(IdKey(node["lane"])), group?["label"], phase?["label"] }.Where(part => part.Truthy()).Select(Js.PrimitiveString);
        var context = string.Join(" › ", parts);
        return context.Length > 0 ? context : ctx.Locale.Translate(w.Meta.Str("locale"), "node.context.workflow");
    }

    // laneHeight(idOrIndex) dispatches on `typeof`: a number is an index, anything else a lane id. An unknown id or an
    // out-of-range index reads `laneHeights[undefined]`, so the shared laneH.
    public double LaneHeight(int index) => LaneHeightAt(index);
    public double LaneHeight(JsonNode? laneId) => LaneHeightAt(IndexOf(laneId));
    double LaneHeightAt(int? index) => index is { } i && layout.LaneHeights is { } heights && i >= 0 && i < heights.Count ? heights[i] : layout.LaneH;
    public double LaneGroupHeaderH(JsonNode? laneId) => IndexOf(laneId) is { } i && layout.GroupHeaderHeights is { } heights && i < heights.Count ? heights[i] : 0;
    public double LaneGroupFooterH(JsonNode? laneId) => IndexOf(laneId) is { } i && layout.GroupFooterHeights is { } heights && i < heights.Count ? heights[i] : 0;

    // An unknown lane gives `undefined * laneGap`: NaN geometry, not an exception (:950-955).
    public double LaneTop(JsonNode? laneId)
    {
        if (IndexOf(laneId) is not { } index) return double.NaN;
        double precedingHeight = 0;
        for (var lanePosition = 0; lanePosition < Math.Min(index, w.Lanes.Count); lanePosition++) precedingHeight += LaneHeight(lanePosition);
        return layout.LaneY + precedingHeight + index * layout.LaneGap;
    }

    public double LastLaneBottom()
    {
        double total = 0;
        for (var index = 0; index < w.Lanes.Count; index++) total += LaneHeight(index);
        return layout.LaneY + total + (w.Lanes.Count - 1) * layout.LaneGap;
    }

    public double LegendY() => LastLaneBottom() + 44 + legendExtraHeight;
}

// The step indexes (:1045-1059): where each edge and node sits on the main path.
internal sealed class WorkflowStepIndexes
{
    readonly WorkflowDoc w;

    public WorkflowStepIndexes(WorkflowDoc w)
    {
        this.w = w;
        MainPathSteps = MainPath(w);
        EdgeSteps = Edges(w);
    }

    public JsMap<string, int> MainPathSteps { get; }
    public JsMap<JsonObject, int> EdgeSteps { get; }

    static JsMap<string, int> MainPath(WorkflowDoc w)
    {
        var steps = new JsMap<string, int>();
        var index = 0;
        foreach (var id in w.MainPath.AsArrayOrEmpty()) steps.Set(IdKey(id), index++);
        return steps;
    }
    static JsMap<JsonObject, int> Edges(WorkflowDoc w)
    {
        var mainPathSteps = MainPath(w);
        int? Step(JsonNode? id) => mainPathSteps.Has(IdKey(id)) ? mainPathSteps.Get(IdKey(id)) : null;
        var steps = new JsMap<JsonObject, int>();
        for (var index = 0; index < w.Edges.Count; index++)
        {
            var edge = w.Edges[index];
            var fromStep = Step(edge["from"]);
            var toStep = Step(edge["to"]);
            int? mainStep = fromStep is { } from && toStep == from + 1 ? from : null;
            steps.Set(edge, mainStep ?? (w.MainPath?.Count ?? 0) + index);
        }
        return steps;
    }

    public int NodeStep(JsonObject node) => MainPathSteps.Has(IdKey(node["id"])) ? MainPathSteps.Get(IdKey(node["id"]))
        : (w.MainPath?.Count ?? 0) + w.Nodes.FindIndex(item => StrictEquals(item["id"], node["id"]));
}

// workflow-compiler.mjs cluster D (:860-1059): the scene-setup phases lifted out of compileWorkflowInternal.
internal static class WorkflowScene
{
    // nodeTextFit (:1007-1014): font sizes for this renderer's node text; the fitting geometry is shared.
    public static class TextFitSizes
    {
        public const double LabelPreferred = 11, LabelMinimum = 9, SublabelPreferred = 8, SublabelMinimum = 6, TagPreferred = 7, TagMinimum = 6;
    }

    static readonly string[] LegendKinds = ["frontend", "backend", "security", "messagebus", "database", "cloud", "external"];

    // laneFrame / groupFrame (workflow-layout.mjs:858-867): `{ ...frame, members }`, a clone so the document keeps its keys.
    public static JsonObject LaneFrame(WorkflowDoc w, JsonObject lane)
    {
        var frame = lane.DeepClone().AsObject();
        frame["members"] = new JsonArray([.. w.Nodes.Where(node => WorkflowModel.StrictEquals(node["lane"], lane["id"])).Select(node => node["id"]?.DeepClone())]);
        return frame;
    }

    public static JsonObject GroupFrame(WorkflowDoc w, JsonObject group)
    {
        var frame = group.DeepClone().AsObject();
        frame["members"] = new JsonArray([.. w.Nodes
            .Where(node => WorkflowModel.StrictEquals(node["lane"], group["lane"]) && node.Num("col") >= group.Num("fromCol") && node.Num("col") <= group.Num("toCol"))
            .Select(node => node["id"]?.DeepClone())]);
        return frame;
    }

    // workflowChangeReview (workflow-layout.mjs:869-878)
    public static ChangeReview WorkflowChangeReview(WorkflowDoc w) => ChangeMarks.ChangeReviewFor(w.Nodes, w.Edges,
        [.. w.Lanes.Select(lane => LaneFrame(w, lane)), .. (w.Groups ?? []).Select(group => GroupFrame(w, group))]);

    // workflow-layout.mjs:880-936. Mutates `layout` when the compact first column (:903-915) narrows the canvas.
    public static WorkflowLegendFootprint ResolveWorkflowLegendFootprint(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, ChangeReview changeReview)
    {
        var locale = w.Meta.Str("locale");
        var catalog = LegendKinds.Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.workflow.{kind}"))).ToList();
        var presentLegendKinds = new JsSet<string>();
        foreach (var node in w.Nodes) if (node.Str("type") is { } type) presentLegendKinds.Add(type);   // a node without a type matches no kind
        List<LegendEntry> workflowLegendEntries =
        [
            .. ChangeMarks.ReviewLegendEntries(changeReview, Legend.ResolveLegend(w.Meta.Obj("legend"), catalog, presentLegendKinds), w.Meta.Obj("legend"), LegendKinds),
            .. ChangeMarks.ChangeLegendEntries(changeReview, w.Meta.Obj("legend"), ctx.Locale, locale),
        ];
        const double fontSize = 7, itemGap = 7;
        var oneRowLegendFootprint = Legend.LegendFootprint(workflowLegendEntries, 9007199254740991, fontSize, itemGap);
        var naturalCanvasWidth = w.SchemaVersion == 2
            ? Math.Max(layout.DefaultViewBoxWidth, oneRowLegendFootprint.MinWidth + 40)
            : layout.DefaultViewBoxWidth;
        if (layout.CompactLaneWidth is { } layoutCompactLaneWidth && double.IsFinite(layoutCompactLaneWidth))
        {
            var compactLaneWidth = Math.Max(layoutCompactLaneWidth, oneRowLegendFootprint.MinWidth);
            var compactCanvasWidth = layout.LaneX + compactLaneWidth + 16;
            // A long legend entry can widen the lane. Center the stack in the final
            // width only if centering needs less room than the established layout.
            if (compactCanvasWidth < naturalCanvasWidth)
            {
                layout.LaneW = compactLaneWidth;
                var shift = layout.LaneX + layout.LaneW / 2 - layout.ColXs[0];
                layout.ColXs = [.. layout.ColXs.Select(x => x + shift)];
                layout.DefaultViewBoxWidth = compactCanvasWidth;
                layout.CompactFirstColumn = true;
            }
        }
        var minimumCanvasWidth = layout.CompactFirstColumn ? layout.DefaultViewBoxWidth : naturalCanvasWidth;
        var legendPackingWidth = Math.Max(1, layout.CompactFirstColumn ? layout.LaneW : (w.SchemaVersion == 2
            ? minimumCanvasWidth
            : (w.Meta["viewBox"] is JsonArray { Count: > 0 } viewBox && viewBox[0] is { } width ? width.D() : minimumCanvasWidth)) - 40);
        var packedLegendFootprint = Legend.LegendFootprint(workflowLegendEntries, legendPackingWidth, fontSize, itemGap);
        var legendExtraHeight = w.SchemaVersion == 2 ? packedLegendFootprint.ExtraHeight : 0;
        return new(workflowLegendEntries, legendPackingWidth, legendExtraHeight, minimumCanvasWidth);
    }

    public static WorkflowLaneGeometry CreateWorkflowLaneGeometry(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, double legendExtraHeight, double minimumCanvasWidth)
    {
        // Content is 680px wide (laneX + laneW); auto height fits the lanes plus legend.
        var laneCount = w.Lanes.Count > 0 ? w.Lanes.Count : 1;   // `workflow.lanes?.length || 1`
        double lanesHeight = 0;
        if (layout.LaneHeights is { } heights) foreach (var height in heights) lanesHeight += height;
        else lanesHeight = laneCount * layout.LaneH;
        var autoHeight = layout.LaneY + lanesHeight + (laneCount - 1) * layout.LaneGap + 124 + legendExtraHeight;
        double[] initialViewBox = w.Meta["viewBox"].Truthy() && w.Meta["viewBox"] is JsonArray viewBox
            ? [.. viewBox.Select(value => value?.D() ?? double.NaN)]
            : [minimumCanvasWidth, autoHeight];
        return new(ctx, w, layout, legendExtraHeight, autoHeight, initialViewBox);
    }

    // measureNode (:986-1004) over the nodes; a duplicate id keeps its first position and its last measurement. `cx` is the
    // column centre and `cy` the row centre, stored (R2) rather than re-derived from x/y.
    public static JsMap<string, Box> MeasureWorkflowNodes(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, WorkflowLaneGeometry lanes, WorkflowWidths widths)
    {
        Box MeasureNode(JsonObject node)
        {
            var width = Js.Or(node.Num("width"), Js.Or(w.SchemaVersion == 2 ? widths.Get(node) : null, layout.NodeW));
            var height = Js.Or(node.Num("height"), node["tag"].Truthy() ? 68 : layout.NodeH);
            var cx = ColAt(layout.ColXs, node.Num("col"));
            var groupHeaderH = lanes.LaneGroupHeaderH(node["lane"]);
            var contentH = lanes.LaneHeight(node["lane"]) - layout.LaneTitleH - groupHeaderH - lanes.LaneGroupFooterH(node["lane"]);
            // workflow-layout.mjs:1023-1024: `layout.nodeOffsets?.get(node.id) ?? node.yOffset ?? 0`.
            var y = lanes.LaneTop(node["lane"]) + layout.LaneTitleH + groupHeaderH + (contentH - height) / 2 + NodeOffset(layout.NodeOffsets, node);
            return new Box
            {
                Id = node.Str("id") ?? "undefined", Source = node, Brand = ctx.Brands.BrandMarkFor(node),
                Width = width, Height = height, X = cx - width / 2, Y = y, Cx = cx, Cy = y + height / 2,
            };
        }
        var nodes = new JsMap<string, Box>();
        foreach (var node in w.Nodes) nodes.Set(node.Str("id") ?? "undefined", MeasureNode(node));
        return nodes;
    }

    // workflow-layout.mjs:1051-1083 (replaces v3.2.0 workflowNodeTextProblems). `node` is the authored node; `width` the measured
    // (or a candidate) width; `brand` its resolved mark. A brand top-rail failure replaces the label overflow and suppresses the
    // typed overflows.
    public static WorkflowNodeText MeasureWorkflowNodeText(JsonObject node, double width, ResolvedBrand? brand)
    {
        var problems = new List<string>();
        var secondaryProblems = new List<string>();
        var overflows = new List<WorkflowNodeTextOverflow>();
        var id = Tpl(node, "id");
        var estLabelW = Utils.TextUnits(node.Str("label")) * 6.8;
        var ordinaryRequiredWidthPx = estLabelW - 6;
        var brandRail = BrandMarks.MeasureBrandTopRailProblem(brand, id, node.Str("label"), width, TextFitSizes.LabelMinimum);
        if (brandRail is not null)
        {
            problems.Add(brandRail.Message);
        }
        else if (estLabelW > width + 6)
        {
            var message = $"Label \"{Tpl(node, "label")}\" (~{Js.Num(Js.Round(estLabelW))}px) is wider than component \"{id}\" ({Js.Num(width)}px) — shorten the label or increase node.width.";
            problems.Add(message);
            overflows.Add(new("label", message, Math.Ceiling(estLabelW - 6)));
        }
        var availableTextW = TextFit.AvailableNodeTextWidth(width);
        foreach (var (field, value, minimum) in new[] { ("Sublabel", node.Str("sublabel"), TextFitSizes.SublabelMinimum), ("Tag", node.Str("tag"), TextFitSizes.TagMinimum) })
        {
            if (string.IsNullOrEmpty(value)) continue;
            var minimumW = TextFit.MinimumNodeTextWidth(value, minimum);
            if (minimumW > availableTextW)
            {
                var requiredWidth = minimumW + (width - availableTextW);
                ordinaryRequiredWidthPx = Math.Max(ordinaryRequiredWidthPx, requiredWidth);
                var key = field.ToLowerInvariant();
                var message = $"{field} \"{value}\" needs ~{Js.Num(Math.Ceiling(minimumW))}px at the {Js.Num(minimum)}px legible minimum, but node \"{id}\" provides {Js.Num(availableTextW)}px — shorten the {key} or increase node.width.";
                problems.Add(message);
                secondaryProblems.Add(message);
                if (brandRail is null) overflows.Add(new(key, message, Math.Ceiling(requiredWidth)));
            }
        }
        return new(problems, secondaryProblems, overflows, brandRail, Math.Ceiling(ordinaryRequiredWidthPx));
    }

    public static WorkflowStepIndexes CreateWorkflowStepIndexes(WorkflowDoc w) => new(w);
}
