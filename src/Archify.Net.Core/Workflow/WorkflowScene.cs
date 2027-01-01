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
    readonly double[] tops;
    readonly double legendGap;

    public WorkflowLaneGeometry(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, double legendExtraHeight, double minimumCanvasWidth)
    {
        (this.ctx, this.w, this.layout, this.legendExtraHeight) = (ctx, w, layout, legendExtraHeight);
        LaneIndex = Lookup(w, (_, index) => index);
        LaneLabels = Lookup(w, (lane, _) => lane["label"]);
        var gaps = Enumerable.Repeat(layout.LaneGap, Math.Max(0, LaneIndex.Count - 1)).ToArray();
        if ((layout.AutomaticSpacing || layout.Craft) && layout.ColumnFrames is null && layout.Channels is null)
        {
            // Only the crossed gutter needs to grow for a multi-line condition.
            var nodes = ById(w.Nodes);
            foreach (var edge in w.Edges)
            {
                if (!edge["label"].Truthy() || nodes.Get(IdKey(edge["from"])) is not { } source || nodes.Get(IdKey(edge["to"])) is not { } target
                    || IndexOf(source["lane"]) is not { } from || IndexOf(target["lane"]) is not { } to || Math.Abs(from - to) != 1) continue;
                var index = Math.Min(from, to);
                var pill = WorkflowEdgeCaptionBox(edge, new(0, 0), craft: layout.Craft).Rect;
                gaps[index] = Math.Max(gaps[index], pill.Height + (layout.Craft ? 12 : 2 * LaneLabelGap));
            }
        }
        tops = new double[gaps.Length + 1];
        tops[0] = layout.LaneY;
        for (var index = 0; index < gaps.Length; index++) tops[index + 1] = tops[index] + LaneHeight(index) + gaps[index];
        // Keep the original space for pinned tracks above an automatic legend.
        // Its checked heading starts 14px above the baseline (previously 10px).
        legendGap = !layout.Craft && w.SchemaVersion == 2 && !w.Meta["viewBox"].Truthy() && HasAbsoluteWorkflowPins(w) ? 48 : 44;
        // The automatic legend baseline sits 44px below the last lane. Match
        // the top margin below it and let the measured bounds expand as needed.
        AutoHeight = LastLaneBottom() + (layout.Craft ? 60 : layout.AutomaticSpacing ? 68 : 124) + legendExtraHeight;
        InitialViewBox = w.Meta["viewBox"].Truthy() && w.Meta["viewBox"] is JsonArray viewBox
            ? [.. viewBox.Select(value => value?.D() ?? double.NaN)]
            : [minimumCanvasWidth, AutoHeight];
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
        var group = WorkflowScene.ResolvedNodeGroup(w, node);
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

    // An unknown lane gives `tops[undefined]`: NaN geometry, not an exception.
    public double LaneTop(JsonNode? laneId) => layout.ColumnFrames is not null ? layout.LaneY : IndexOf(laneId) is { } index && index < tops.Length ? tops[index] : double.NaN;

    public double LastLaneBottom() => layout.ColumnFrames is not null ? layout.LaneY + LaneHeight(0) : tops[^1] + LaneHeight(tops.Length - 1);

    public double LegendY() => LastLaneBottom() + legendGap + legendExtraHeight + layout.ReturnGap;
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

    public static JsonObject? ResolvedNodeGroup(WorkflowDoc w, JsonObject node) => (w.Groups ?? []).FirstOrDefault(group =>
        WorkflowModel.StrictEquals(group["lane"], node["lane"]) && node.Num("col") >= group.Num("fromCol") && node.Num("col") <= group.Num("toCol"));

    // workflowChangeReview (workflow-layout.mjs:869-878)
    public static ChangeReview WorkflowChangeReview(WorkflowDoc w) => ChangeMarks.ChangeReviewFor(w.Nodes, w.Edges,
        [.. w.Lanes.Select(lane => LaneFrame(w, lane)), .. (w.Groups ?? []).Select(group => GroupFrame(w, group))]);

    // workflow-layout.mjs:880-936. Mutates `layout` when the compact first column (:903-915) narrows the canvas.
    public static WorkflowLegendFootprint ResolveWorkflowLegendFootprint(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, ChangeReview changeReview)
    {
        var locale = w.Meta.Str("locale");
        var catalog = LegendKinds.Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.workflow.{kind}"))).ToList();
        var entries = Legend.ResolveVisualLegend(w.Meta.Obj("legend"), catalog, w.Nodes, Geometry.NodeVisualKind);
        List<LegendEntry> workflowLegendEntries =
        [
            .. ChangeMarks.ReviewLegendEntries(changeReview, entries, w.Meta.Obj("legend"), LegendKinds),
            .. ChangeMarks.ChangeLegendEntries(changeReview, w.Meta.Obj("legend"), ctx.Locale, locale),
        ];
        var (fontSize, itemGap, inlineTitleWidth) = layout.Craft ? (9.5, 14.0, 62.0) : (7.0, 7.0, 0.0);
        var oneRowLegendFootprint = Legend.LegendFootprint(workflowLegendEntries, 9007199254740991, fontSize, itemGap, inlineTitleWidth: inlineTitleWidth);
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
        var legendPackingWidth = Math.Max(1, layout.CompactFirstColumn || layout.Craft ? layout.LaneW : (w.SchemaVersion == 2
            ? minimumCanvasWidth
            : (w.Meta["viewBox"] is JsonArray { Count: > 0 } viewBox && viewBox[0] is { } width ? width.D() : minimumCanvasWidth)) - 40);
        var packedLegendFootprint = Legend.LegendFootprint(workflowLegendEntries, legendPackingWidth, fontSize, itemGap, inlineTitleWidth: inlineTitleWidth);
        var legendExtraHeight = w.SchemaVersion == 2 ? packedLegendFootprint.ExtraHeight : 0;
        return new(workflowLegendEntries, legendPackingWidth, legendExtraHeight, minimumCanvasWidth);
    }

    // exceptionLaneAdvisories (workflow-validation.mjs).
    public static IEnumerable<Diagnostic> ExceptionLaneAdvisories(WorkflowDoc w)
    {
        if (!w.Auto || w.MainPath is not { Count: > 0 } || w.Lanes.Count < 3) yield break;
        var main = w.MainPath.Select(IdKey).ToHashSet(StringComparer.Ordinal);
        var pathLanes = w.Nodes.Where(node => main.Contains(IdKey(node["id"]))).Select(node => IdKey(node["lane"])).ToHashSet(StringComparer.Ordinal);
        var failures = new HashSet<string>(StringComparer.Ordinal);
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in w.Edges)
        {
            excluded.Add(IdKey(edge["from"]));
            (edge.Str("role") == "error" && edge.Str("variant") == "security" ? failures : excluded).Add(IdKey(edge["to"]));
        }
        bool Ordinary(int index) => index >= 0 && index < w.Lanes.Count && w.Lanes[index].Str("variant") != "exception" && pathLanes.Contains(IdKey(w.Lanes[index]["id"]));
        for (var index = 0; index < w.Lanes.Count; index++)
        {
            var id = IdKey(w.Lanes[index]["id"]);
            if (w.Lanes[index]["variant"].Truthy() || pathLanes.Contains(id) || !Ordinary(index - 1) || !Ordinary(index + 1)) continue;
            var ids = w.Nodes.Where(node => IdKey(node["lane"]) == id).Select(node => IdKey(node["id"])).ToList();
            if (ids.Count == 0 || !ids.All(node => failures.Contains(node) && !excluded.Contains(node))) continue;
            yield return new("workflow/unmarked-exception-lane", Severity.Warning,
                $"Lane \"{id}\" contains only terminal errors between main-path lanes. Consider moving it to the end as an exception lane.",
                new JsonObject { ["diagramType"] = "workflow", ["lane"] = id, ["path"] = $"/lanes/{index}" },
                new JsonObject { ["terminals"] = new JsonArray([.. ids.Select(node => (JsonNode?)node)]) },
                ["If this is a failure lane, set variant to \"exception\" and move it after the ordinary lanes."], null);
        }
    }

    // The columns and card sizes of layout.mode auto. The card grid also settles the spacing for the rest of the attempt.
    public static (WorkflowDoc Workflow, WorkflowFeedback Feedback) PlaceCards(RenderContext ctx, WorkflowDoc w, WorkflowFeedback feedback, WorkflowWidths widths)
    {
        if (!w.Auto) return (MeasureFoldedCards(ctx, w, feedback, widths), feedback);
        var fold = feedback.Wrap is not (null or 0) || LaneChannels.UsesNativeGridRoutes(feedback.Grid);
        var measure = LaneChannels.FoldedCardMeasure(feedback, widths);
        // Batch measurements need the assigned ranks and joined conditions.
        // Keep these nodes in authored order until the source maps are built.
        var placed = SemanticPlacement.SemanticWorkflow(ctx, w, nodes => fold || feedback.CardGrid ? nodes
            : measure is null ? WorkflowCards.MeasureAutomaticCards(nodes, widths) : [.. nodes.Select(measure)], feedback);
        if (fold) placed.Nodes = WorkflowCards.HarmonizeWorkflowCards(placed.Nodes, widths, uniformWidth: feedback.Grid is "bands" or "columns");
        else if (feedback.CardGrid) (placed.Nodes, feedback) = WorkflowCards.RankedWorkflowCards(placed, feedback, widths);
        for (var index = 0; index < placed.Nodes.Count; index++) ctx.Brands.CopyMark(w.Nodes[index], placed.Nodes[index]);
        return (placed, feedback);
    }

    // foldedCardMeasure over the nodes: the rail and the side channels work with cards of one width.
    static WorkflowDoc MeasureFoldedCards(RenderContext ctx, WorkflowDoc w, WorkflowFeedback feedback, WorkflowWidths widths)
    {
        if (LaneChannels.FoldedCardMeasure(feedback, widths) is not { } measure) return w;
        var measured = w.Spread();
        measured.Nodes = [.. w.Nodes.Select(node =>
        {
            var card = measure(node);
            ctx.Brands.CopyMark(node, card);
            return card;
        })];
        return measured;
    }

    // `w` is canonical.
    public static ReadableLayout CreateLayout(WorkflowDoc w, WorkflowFeedback feedback, WorkflowWidths widths)
    {
        WorkflowCards.FitWorkflowCards(w, feedback.CardProbe, widths);
        var layout = feedback.Rescue ? WorkflowRescue.RescueLayout(w) : w.SchemaVersion == 2 ? CreateReadableLayout(w, feedback, widths) : CreateLegacyLayout();
        if (feedback.Grid is { } grid) LaneGrids.LaneGrid(w, layout, grid, feedback.ExitColumns, widths);
        if (feedback.Channels) LaneChannels.Apply(w, layout, feedback.Paired, feedback.Stepped);
        if (feedback.SpinePitch is { } pitch) LaneGrids.StepMainPath(w, layout, pitch);
        if (feedback.Wrap is { } wrap and not 0) LaneGrids.WrapLaneRanks(w, layout, wrap);
        return layout;
    }

    public static CardFonts NodeFonts(ReadableLayout layout) => layout.Craft ? WorkflowCards.CraftFonts : WorkflowCards.NodeFonts;

    // measureNode over the nodes; a duplicate id keeps its first position and its last measurement. `cx` is the column centre
    // and `cy` the row centre, stored (R2) rather than re-derived from x/y.
    public static JsMap<string, Box> MeasureWorkflowNodes(RenderContext ctx, WorkflowDoc w, ReadableLayout layout, WorkflowLaneGeometry lanes, WorkflowWidths widths)
    {
        Box MeasureNode(JsonObject node)
        {
            var id = IdKey(node["id"]);
            var width = Js.Or(node.Num("width"), Js.Or(w.SchemaVersion == 2 ? widths.Get(node) : null, layout.NodeW));
            var height = AuthoredNodeHeight(node, layout.Craft);
            Pt? center = layout.GridCenters is { } centers && centers.Has(id) ? centers.Get(id) : null;
            var cx = center?.X ?? ColAt(layout.ColXs, node.Num("col")) + (layout.SpineOffsets?.Get(id) ?? 0);
            var groupHeaderH = lanes.LaneGroupHeaderH(node["lane"]);
            var contentH = lanes.LaneHeight(node["lane"]) - layout.LaneTitleH - groupHeaderH - lanes.LaneGroupFooterH(node["lane"]);
            var offsets = layout.NodeOffsets ?? layout.RowOffsets;
            var y = center is { } grid
                ? lanes.LaneTop(node["lane"]) + grid.Y - height / 2
                : lanes.LaneTop(node["lane"]) + layout.LaneTitleH + groupHeaderH + (contentH - height) / 2
                    + (offsets is not null && offsets.Has(id) ? offsets.Get(id) : node.Num("yOffset") ?? 0);
            return new Box
            {
                Id = node.Str("id") ?? "undefined", Source = node, Brand = ctx.Brands.BrandMarkFor(node),
                Width = width, Height = height, X = cx - width / 2, Y = y, Cx = cx, Cy = y + height / 2,
                Card = layout.Craft ? WorkflowCards.CraftCardRows(node, width, height) : widths.Card(node),
            };
        }
        var nodes = new JsMap<string, Box>();
        foreach (var node in w.Nodes) nodes.Set(node.Str("id") ?? "undefined", MeasureNode(node));
        return nodes;
    }

    // workflowTextLines: the painted lines of one row.
    public static IReadOnlyList<string> TextLines(CardRow? row, string? text) => row?.Parts ?? [text ?? ""];

    // measureWorkflowNodeText. `node` is the authored node; `width` the measured (or a candidate) width; `brand` its resolved
    // mark; `card` its measured rows. A brand top-rail failure replaces the label overflow and suppresses the typed overflows.
    public static WorkflowNodeText MeasureWorkflowNodeText(JsonObject node, double width, ResolvedBrand? brand, WorkflowCard? card, CardFonts fonts)
    {
        var problems = new List<string>();
        var secondaryProblems = new List<string>();
        var overflows = new List<WorkflowNodeTextOverflow>();
        var id = Tpl(node, "id");
        var rows = card?.Layout.Rows;
        var brandRail = BrandMarks.MeasureBrandTopRailProblem(brand, id, node.Str("label"), width, fonts.LabelMinimum);
        double ordinaryRequiredWidthPx = 0;
        void LabelProblem(double need, double required)
        {
            var message = $"Label \"{Tpl(node, "label")}\" (~{Js.Num(need)}px) is wider than component \"{id}\" ({Js.Num(width)}px) — shorten the label or increase node.width.";
            problems.Add(message);
            overflows.Add(new("label", message, required));
        }
        void RowProblem(string field, string value, double need, double minimum, double available, double requiredWidth)
        {
            ordinaryRequiredWidthPx = Math.Max(ordinaryRequiredWidthPx, requiredWidth);
            var key = field.ToLowerInvariant();
            var message = $"{field} \"{value}\" needs ~{Js.Num(Math.Ceiling(need))}px at the {Js.Num(minimum)}px legible minimum, but node \"{id}\" provides {Js.Num(available)}px — shorten the {key} or increase node.width.";
            problems.Add(message);
            secondaryProblems.Add(message);
            if (brandRail is null) overflows.Add(new(key, message, Math.Ceiling(requiredWidth)));
        }
        (string Field, string? Value, double Minimum, CardRow? Row)[] secondary =
            [("Sublabel", node.Str("sublabel"), fonts.SublabelMinimum, rows?.Sublabel), ("Tag", node.Str("tag"), fonts.TagMinimum, rows?.Tag)];
        if (card is { Craft: true })
        {
            ordinaryRequiredWidthPx = width;
            var title = rows!.Title;
            if (brandRail is not null) problems.Add(brandRail.Message);
            else if (Truthy(title.Length ?? 0))
            {
                var need = Math.Ceiling(TextFit.CardTextWidth(node.Str("label") ?? "", fonts.LabelMinimum) + (width - title.Limit));
                ordinaryRequiredWidthPx = Math.Max(ordinaryRequiredWidthPx, need);
                LabelProblem(need, need);
            }
            foreach (var (field, value, minimum, row) in secondary)
            {
                if (string.IsNullOrEmpty(value) || row is null || !Truthy(row.Length ?? 0)) continue;
                var longestLine = Js.MaxOf(TextLines(row, value).Select(line => TextFit.CardTextWidth(line, minimum)));
                RowProblem(field, value, longestLine, minimum, Math.Floor(row.Limit), Math.Ceiling(longestLine + (width - row.Limit)));
            }
            return new(problems, secondaryProblems, overflows, brandRail, Math.Ceiling(ordinaryRequiredWidthPx));
        }
        var estLabelW = Js.MaxOf(TextLines(rows?.Title, node.Str("label")).Select(line => Utils.TextUnits(line) * 6.8),
            rows is null ? 0 : rows.Title.PreferredWidth + width - rows.Title.Limit + 6);
        ordinaryRequiredWidthPx = estLabelW - 6;
        if (brandRail is not null) problems.Add(brandRail.Message);
        else if (estLabelW > width + 6) LabelProblem(Js.Round(estLabelW), Math.Ceiling(estLabelW - 6));
        var availableTextW = TextFit.AvailableNodeTextWidth(width);
        foreach (var (field, value, minimum, row) in secondary)
        {
            if (string.IsNullOrEmpty(value)) continue;
            var minimumW = Js.MaxOf(TextLines(row, value).Select(line => TextFit.MinimumNodeTextWidth(line, minimum)),
                row is null ? 0 : row.PreferredWidth + availableTextW - row.Limit);
            if (minimumW > availableTextW) RowProblem(field, value, minimumW, minimum, availableTextW, minimumW + (width - availableTextW));
        }
        return new(problems, secondaryProblems, overflows, brandRail, Math.Ceiling(ordinaryRequiredWidthPx));
    }

    public static WorkflowStepIndexes CreateWorkflowStepIndexes(WorkflowDoc w) => new(w);
}
