using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-svg.mjs at v3.3.5, createDataflowOutput.
internal sealed partial class DataflowCompilation
{
    readonly List<LegendEntry> legendCatalog;
    // :166-167
    readonly ChangeReview changeReview;
    readonly string changeMarkers;

    // :25-54 measureStageHeader. Include the ordinal in the measured heading and wrap at the legible floor.
    internal sealed record StageHeader(string Text, double Font, double Available, List<string> Lines, double FirstNodeY,
        double LastLineBottom, bool FitsSingleLine, bool FitsWrapped);

    StageHeader MeasureStageHeader(JsonObject stage, int index)
    {
        var text = $"{Pad2(index + 1)} / {stage.Str("label") ?? "undefined"}";
        var font = TextFit.FittedNodeFontSize(text, Layout.StageW, 9, 7);
        var available = TextFit.AvailableNodeTextWidth(Layout.StageW);
        var fitsSingleLine = TextFit.MinimumNodeTextWidth(text, font) <= available;
        var lines = new List<string>();
        if (fitsSingleLine) lines.Add(text);
        else
        {
            var line = "";
            // Prefer word boundaries and keep each grapheme and all whitespace.
            foreach (var word in Js.SpaceTokens(text))
            {
                if (line.Length > 0 && TextFit.MinimumNodeTextWidth(line + word, font) > available) { lines.Add(line); line = ""; }
                foreach (var segment in Js.Graphemes(word))
                {
                    if (line.Length > 0 && TextFit.MinimumNodeTextWidth(line + segment, font) > available) { lines.Add(line); line = ""; }
                    line += segment;
                }
            }
            if (line.Length > 0) lines.Add(line);
        }
        // :19-22 firstNodeYByStage: nodes do not move after routing, so measuring here reads the same boxes.
        var firstNodeY = Math.Min(Js.MinOf(nodes.Values.Where(node => StageOf(node) == index).Select(node => node.Y), double.PositiveInfinity),
            viewBox[1] - Layout.StageBottomPad);
        var lastLineBottom = Layout.StageY + 22 + (lines.Count - 1) * (font + 4) + font * 0.3;
        var fitsWrapped = fitsSingleLine || lastLineBottom <= firstNodeY - 4;
        return new(text, font, available, lines, firstNodeY, lastLineBottom, fitsSingleLine, fitsWrapped);
    }

    // :56-63
    string RenderStageHeader(JsonObject stage, int index, double cx)
    {
        var header = MeasureStageHeader(stage, index);
        var open = $"<text x=\"{N(cx)}\" y=\"{N(Layout.StageY + 22)}\" class=\"t-dim\" font-size=\"{N(header.Font)}\" font-weight=\"600\" text-anchor=\"middle\">";
        if (header.FitsSingleLine || !header.FitsWrapped) return $"{open}{Utils.Esc(header.Text)}</text>";
        var content = header.Lines.Count == 1 ? Utils.Esc(header.Text) : string.Concat(header.Lines.Select((l, i) =>
            $"<tspan x=\"{N(cx)}\" dy=\"{N(i > 0 ? header.Font + 4 : 0)}\">{Utils.Esc(l)}</tspan>"));
        return $"{open}{content}</text>";
    }

    // :65-70
    string RenderStage(JsonObject stage, int index)
    {
        var frame = compositionFrames[index];
        var cx = StageX(index);
        return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"stage\" data-composition-frame-id=\"{N(index)}\" x=\"{N(frame.X)}\" y=\"{N(frame.Y)}\" width=\"{N(frame.Width)}\" height=\"{N(frame.Height)}\" rx=\"{N(frame.Radius)}\" class=\"c-lane\" stroke-width=\"1\"/>\n"
            + $"        {RenderStageHeader(stage, index, cx)}";
    }

    // sourceEvidence?.nodes?.[node.id]?.length
    bool SourceBadgeFor(string id) => ctx.SourceEvidence.Obj("nodes").Arr(id) is { Count: > 0 };

    // :72-108 renderNode.
    string RenderNode(Box node)
    {
        var source = node.Source;
        var type = source.Str("type") ?? "";
        var fill = Geometry.ComponentFill.GetValueOrDefault(type) ?? "c-external";
        var accent = Geometry.ComponentText.GetValueOrDefault(type) ?? "t-muted";
        var sublabel = source.Str("sublabel");
        var tag = source.Str("tag");
        var label = source.Str("label") ?? "";
        var hasSub = Truthy(sublabel);
        var labelFontSize = TextFit.FittedNodeFontSize(label, BrandMarks.BrandLabelFitWidth(node.Brand, node.Width), 10, 8);
        var sublabelFontSize = TextFit.FittedNodeFontSize(sublabel, node.Width, Math.Max(SublabelPreferred, contextFontMinimum), contextFontMinimum);
        var tagFontSize = TextFit.FittedNodeFontSize(tag, node.Width, Math.Max(TagPreferred, contextFontMinimum), contextFontMinimum);
        var inset = autoHeightInset.Get(node.Id);   // `node.autoHeightInset || 0`
        var textRows = new List<LabelRow> { new(label, labelFontSize, 21 + inset) };
        if (hasSub) textRows.Add(new(sublabel!, sublabelFontSize, 37 + inset));
        if (Truthy(tag)) textRows.Add(new(tag!, tagFontSize, node.Height - 11 - inset));
        var labelLayout = TextFit.NodeLabelLayout(node.Width, node.Height, textRows, "left",
            brand: node.Brand is not null, source: SourceBadgeFor(node.Id));
        var sub = hasSub
            ? $"\n          <text data-detail=\"context\" x=\"{N(node.Cx)}\" y=\"{N(node.Y + labelLayout.Ys[1])}\" class=\"t-muted\" font-size=\"{N(sublabelFontSize)}\" text-anchor=\"middle\">{Utils.Esc(sublabel)}</text>"
            : "";
        var tagText = Truthy(tag)
            ? $"\n        <text data-detail=\"fine\" x=\"{N(node.Cx)}\" y=\"{N(node.Y + labelLayout.Ys[hasSub ? 2 : 1])}\" class=\"{accent}\" font-size=\"{N(tagFontSize)}\" text-anchor=\"middle\">{Utils.Esc(tag)}</text>"
            : "";
        var stageIndex = source.Num("stage");
        var stage = stageIndex is { } s && s >= 0 && s < stages.Count && s == Math.Floor(s) ? stages[(int)s] : null;
        var context = stage is not null
            ? $"{Pad2((int)stageIndex!.Value + 1)} / {stage.Str("label") ?? "undefined"}"
            : ctx.Locale.Translate(locale, "node.context.dataflow");
        var brand = node.Brand is { } mark ? BrandMarks.RenderBrandMark(mark, node.X + node.Width - 22, node.Y + 6) : "";
        var drilldowns = SvgAttrs.ResolveNodeDrilldowns(source["drilldowns"], source["href"], source["label"]);
        var passport = new JsonObject { ["drilldowns"] = drilldowns.DeepClone() };
        if (source["href"] is { } href) passport["href"] = href.DeepClone();
        passport["kind"] = type.Length > 0 ? type : null;
        if (sublabel is not null) passport["sublabel"] = sublabel;
        if (tag is not null) passport["tag"] = tag;
        passport["context"] = context;
        foreach (var (key, value) in BrandMarks.BrandMetadataFor(node.Brand) ?? new JsonObject()) passport[key] = value?.DeepClone();
        var drilldownMark = drilldowns.Count > 0 ? $"\n          {SvgAttrs.RenderDrilldownMark(node.X, node.Y, node.Width, node.Height)}" : "";
        var badgePos = ChangeMarks.NodeChangeBadgePos(new Rect(node.X, node.Y, node.Width, node.Height), rx: 6, rightInset: brand.Length > 0 ? 26 : 0);
        var changeBadge = ChangeMarks.RenderChangeBadge(source, badgePos.X, badgePos.Y);
        var badge = changeBadge.Length > 0 ? $"\n          {changeBadge}" : "";
        var step = nodeSteps.Has(node.Id) ? nodeSteps.Get(node.Id) : (double?)null;
        return SvgAttrs.WrapSingleChildAnchor($"        <g {SvgAttrs.FocusNodeAttrs(node.Id, label, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, source)}>\n"
            + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
            + $"          <rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.Width)}\" height=\"{N(node.Height)}\" rx=\"6\" class=\"c-mask\"/>\n"
            + $"          <rect x=\"{N(node.X)}\" y=\"{N(node.Y)}\" width=\"{N(node.Width)}\" height=\"{N(node.Height)}\" rx=\"6\" class=\"{fill}\"{SvgAttrs.AnimateAttr(meta, "node", step)} stroke-width=\"1.5\"/>\n"
            + $"          {Utils.RenderSemanticSigil(type, node.X + 6, node.Y + labelLayout.SigilY, labelLayout.SigilSize, source.Str("icon"))}{(brand.Length > 0 ? $"\n          {brand}" : "")}\n"
            + $"          <text data-node-label=\"\"{(hasSub ? " data-detail-anchor=\"\"" : "")} x=\"{N(node.X + labelLayout.X)}\" y=\"{N(node.Y + labelLayout.Ys[0])}\" class=\"t-primary\" font-size=\"{N(labelFontSize)}\" font-weight=\"600\" text-anchor=\"middle\">{Utils.Esc(label)}</text>{sub}{tagText}{drilldownMark}{badge}\n"
            + "        </g>", drilldowns);
    }

    // :114-117 flowMarkerId
    string FlowMarkerId(JsonObject flow)
    {
        var variant = Truthy(flow.Str("variant")) ? flow.Str("variant")! : "default";
        var marker = (Geometry.ArrowClassMap.TryGetValue(variant, out var entry) ? entry : Geometry.ArrowClassMap["default"]).Item2;
        return ChangeMarks.ChangeMarkerFor(flow, marker, changeReview)!;
    }

    // :119-130 renderFlowPath.
    string RenderFlowPath(JsonObject flow, int index)
    {
        var variant = Truthy(flow.Str("variant")) ? flow.Str("variant")! : "default";
        var (cls, _) = Geometry.ArrowClassMap.TryGetValue(variant, out var entry) ? entry : Geometry.ArrowClassMap["default"];
        var routed = PathFor(flow);
        var strokeWidth = FlowStrokeWidth(flow);
        var automatic = resolvedCrossoverFlows.Has(flow);
        var edge = $"        <path {SvgAttrs.FocusEdgeAttrs(flow.Str("from") ?? "undefined", flow.Str("to") ?? "undefined", flow.Str("label"), N(index), flow.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, flow)} data-composition-points=\"{Geometry.RoutePointsValue(routed.Points)}\"{(automatic ? " data-composition-crossover=\"halo\"" : "")}{Geometry.AuthoredStraightRouteAttrs(flow, routed.Points)} d=\"{routed.D}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\" marker-end=\"url(#{FlowMarkerId(flow)})\"/>";
        if (!automatic) return edge;
        return $"        <g data-graph-role=\"automatic-crossover\" style=\"--step:{N(index)}\">\n"
            + $"          <path data-graph-role=\"automatic-crossover-underlay\" d=\"{routed.D}\" fill=\"none\" stroke=\"var(--mask)\" stroke-width=\"{N(strokeWidth + 4)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" pointer-events=\"none\"/>\n"
            + $"{edge}\n"
            + "        </g>";
    }

    // :132-136 flowLabelMask.
    (double X, double Y, double Width, double Height, double Lx, double Ly) FlowLabelMask(JsonObject flow, LabelRect? rect)
    {
        var (lx, ly) = resolvedLabelPoints.Has(flow) ? resolvedLabelPoints.Get(flow) : LabelPointFor(flow, PathFor(flow).Points);
        var (width, height) = rect is not null ? (rect.Width, rect.Height) : LabelCapacity.FlowLabelSize(flow);
        return (lx - width / 2, ly - 11, width, height, lx, ly);
    }

    // :138-153 renderFlowLabel.
    string RenderFlowLabel(JsonObject flow, int index)
    {
        var rect = resolvedLabelRects.FirstOrDefault(r => ReferenceEquals(r.Relation, flow));
        var (x, y, width, height, lx, ly) = FlowLabelMask(flow, rect);
        var lines = rect?.Lines;
        var prefix = ChangeMarks.RenderChangeEdgePrefix(flow);
        var text = lines is not null
            ? string.Concat(lines.Select((line, i) => $"<tspan x=\"{N(lx)}\" dy=\"{(i > 0 ? "11" : "0")}\">{(i == 0 ? prefix : "")}{Utils.Esc(line)}</tspan>"))
            : $"{prefix}{Utils.Esc(flow.Str("label"))}";
        var classification = Truthy(flow.Str("classification"))
            ? $"\n        <text data-detail=\"fine\" x=\"{N(lx)}\" y=\"{N(ly + 11 * (lines is { Count: > 0 } ? lines.Count : 1))}\" class=\"t-dim\" font-size=\"7\" text-anchor=\"middle\">{Utils.Esc(flow.Str("classification"))}</text>"
            : "";
        return $"        <g data-detail=\"context\" {SvgAttrs.FocusEdgeAttrs(flow.Str("from") ?? "undefined", flow.Str("to") ?? "undefined", flow.Str("label"), N(index), flow.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, flow)}>\n"
            + $"          <rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" rx=\"4\" class=\"c-mask\"/>\n"
            + $"          <text x=\"{N(lx)}\" y=\"{N(ly)}\" class=\"{Geometry.EdgeLabelAccent(flow.Str("variant"))}\" font-size=\"8\" text-anchor=\"middle\">{text}</text>{classification}\n"
            + "        </g>";
    }

    // :155-164 LEGEND_CATALOG; strokeWidth lives in SwatchStrokeWidth beside the shared LegendEntry (reviewLegendEntries
    // keeps it through its spread, so it stays keyed by kind).
    List<LegendEntry> LegendCatalog() =>
    [
        new("emphasis", ctx.Locale.Translate(locale, "legend.dataflow.emphasis"), Interactive: false, SwatchWidth: 34, SwatchGap: 9, ClassName: "a-emphasis", Marker: "arrowhead-emphasis"),
        new("security", ctx.Locale.Translate(locale, "legend.dataflow.security"), Interactive: false, SwatchWidth: 34, SwatchGap: 9, ClassName: "a-security", Marker: "arrowhead-security"),
        new("dashed", ctx.Locale.Translate(locale, "legend.dataflow.dashed"), Interactive: false, SwatchWidth: 34, SwatchGap: 9, ClassName: "a-dashed", Marker: "arrowhead-dashed"),
        new("database", ctx.Locale.Translate(locale, "legend.dataflow.database")),
        new("default", ctx.Locale.Translate(locale, "legend.dataflow.default"), Interactive: false, SwatchWidth: 34, SwatchGap: 9, ClassName: "a-default", Marker: "arrowhead"),
    ];

    static double? SwatchStrokeWidth(string kind) => kind == "emphasis" ? 1.8 : null;

    // :169-176 legendEntries
    List<LegendEntry> LegendEntries()
    {
        var presentKinds = new JsSet<string>();
        foreach (var flow in flows) presentKinds.Add(Truthy(flow.Str("variant")) ? flow.Str("variant")! : "default");
        if (nodes.Values.Any(node => node.Source.Str("type") == "database")) presentKinds.Add("database");
        return
        [
            .. ChangeMarks.ReviewLegendEntries(changeReview, Legend.ResolveLegend(meta.Obj("legend"), legendCatalog, presentKinds), meta.Obj("legend"), ["database"]),
            .. ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale),
        ];
    }

    // :178-187 legendLayout.
    LegendLayout LegendLayoutFor() => new(
        X: 40,
        BaselineY: viewBox[1] - 36,
        Width: viewBox[0] - 80,
        MinTitleY: viewBox[1] - 66,
        Unfit: meta.ContainsKey("legend") ? "error" : "hide",
        DiagramType: "dataflow");

    static string RenderSwatch(LegendEntry entry)
    {
        if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } change) return change;
        if (entry.Kind == "database")
            return $"<rect x=\"{N(entry.X)}\" y=\"{N(entry.Baseline - 8)}\" width=\"14\" height=\"9\" rx=\"2\" class=\"c-database\" stroke-width=\"1\"/>";
        var dash = !string.IsNullOrEmpty(entry.Dash) ? $" stroke-dasharray=\"{entry.Dash}\"" : "";
        return $"<path d=\"M {N(entry.X)} {N(entry.Baseline - 3)} L {N(entry.X + 34)} {N(entry.Baseline - 3)}\" class=\"{entry.ClassName}\" stroke-width=\"{N(Js.Or(SwatchStrokeWidth(entry.Kind), 1.4))}\"{dash} marker-end=\"url(#{entry.Marker})\"/>";
    }

    // :189-198
    string RenderLegend() => Legend.RenderLegend(ctx, LegendEntries(), LegendLayoutFor(), RenderSwatch, locale);

    // :200-214
    void EnsureAutoLegendFits()
    {
        // Narrow auto canvases can wrap the legend onto extra rows. Stage frames
        // fill the canvas height, so growing height alone does not free a legend
        // band — widen just enough for a one-row pack instead.
        if (meta["viewBox"].Truthy()) return;
        var entries = LegendEntries();
        if (entries.Count == 0) return;
        if (Legend.LegendFootprint(entries, Math.Max(1, viewBox[0] - 80)).ExtraHeight <= 0) return;
        var width = viewBox[0];
        while (width < 1600 && Legend.LegendFootprint(entries, Math.Max(1, width - 80)).ExtraHeight > 0) width += 40;
        viewBox[0] = width;
    }

    // :216-244
    string RenderSvg()
    {
        EnsureAutoLegendFits();
        // Same default-canvas contract as lifecycle: 940x720 is below the 1.55 wide
        // ratio, so without intrinsic-height the desktop Reader can neither narrow
        // nor scroll it and every default dataflow fails the browser gate.
        var readerFit = meta["viewBox"].Truthy() ? "" : " data-reader-fit=\"intrinsic-height\"";
        return $"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\"{readerFit} {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"stream\">\n"
            + $"{SvgAttrs.SvgAccessibleText(ctx, "dataflow")}\n"
            + $"{Utils.RenderDefinitions(changeMarkers)}\n"
            + "\n"
            + "        <!-- Background Grid -->\n"
            + "        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n"
            + "\n"
            + "        <!-- Data Stages -->\n"
            + $"{string.Join("\n\n", stages.Select(RenderStage))}\n"
            + "\n"
            + "        <!-- Flow paths -->\n"
            + $"{string.Join("\n", flows.Select(RenderFlowPath))}\n"
            + "\n"
            + "        <!-- Nodes -->\n"
            + $"{string.Join("\n\n", nodes.Values.Select(RenderNode))}\n"
            + "\n"
            + "        <!-- Flow labels -->\n"
            + $"{string.Join("\n", flows.Select(RenderFlowLabel))}\n"
            + "\n"
            + "        <!-- Legend -->\n"
            + $"{RenderLegend()}\n"
            + "      </svg>";
    }
}
