using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-svg.mjs at v3.5.0, createDataflowOutput.
internal sealed partial class DataflowCompilation
{
    readonly List<LegendEntry> legendCatalog;

    readonly ChangeReview changeReview;
    readonly string changeMarkers;

    // measureStageHeader. Include the ordinal in the measured heading and wrap at the legible floor.
    internal sealed record StageHeader(string Text, double Font, double StageWidthPx, double Available, List<string> Lines, double FirstNodeY,
        double LastLineBottom, bool FitsSingleLine, bool FitsWrapped);

    StageHeader MeasureStageHeader(JsonObject stage, int index)
    {
        var text = $"{Pad2(index + 1)} / {stage.Str("label") ?? "undefined"}";
        var stageWidthPx = compositionFrames[index].Width;
        var font = TextFit.FittedNodeFontSize(text, stageWidthPx, automaticShowcase ? 11 : 9, 7);
        var available = TextFit.AvailableNodeTextWidth(stageWidthPx);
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
        // firstNodeYByStage: nodes do not move after routing, so measuring here reads the same boxes.
        var firstNodeY = Math.Min(Js.MinOf(nodes.Values.Where(node => StageOf(node) == index).Select(node => node.Y), double.PositiveInfinity),
            viewBox[1] - Layout.StageBottomPad);
        var lastLineBottom = Layout.StageY + 22 + (lines.Count - 1) * (font + 4) + font * 0.3;
        var fitsWrapped = fitsSingleLine || lastLineBottom <= firstNodeY - 4;
        return new(text, font, stageWidthPx, available, lines, firstNodeY, lastLineBottom, fitsSingleLine, fitsWrapped);
    }


    string RenderStageHeader(JsonObject stage, int index, double cx)
    {
        var header = MeasureStageHeader(stage, index);
        var open = $"<text x=\"{N(cx)}\" y=\"{N(Layout.StageY + 22)}\" class=\"t-heading\" font-size=\"{N(header.Font)}\" font-weight=\"600\" text-anchor=\"middle\">";
        if (header.FitsSingleLine || !header.FitsWrapped) return $"{open}{Utils.Esc(header.Text)}</text>";
        var content = header.Lines.Count == 1 ? Utils.Esc(header.Text) : string.Concat(header.Lines.Select((l, i) =>
            $"<tspan x=\"{N(cx)}\" dy=\"{N(i > 0 ? header.Font + 4 : 0)}\">{Utils.Esc(l)}</tspan>"));
        return $"{open}{content}</text>";
    }


    string RenderStage(JsonObject stage, int index)
    {
        var frame = compositionFrames[index];
        var cx = StageX(index);
        return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"stage\" data-composition-frame-id=\"{N(index)}\" x=\"{N(frame.X)}\" y=\"{N(frame.Y)}\" width=\"{N(frame.Width)}\" height=\"{N(frame.Height)}\" rx=\"{N(frame.Radius)}\" class=\"c-lane\" stroke-width=\"1\"/>\n"
            + $"        {RenderStageHeader(stage, index, cx)}";
    }

    // A wider canvas scales the whole diagram down. Use the spare height
    // in the existing cards before spending any more horizontal space. Measured before
    // rendering: a legend that widens the canvas afterwards does not change the text.
    bool wide;
    void CreateOutput() => wide = HasLabelGutters() && DesktopReadability.MinimumReadableSourceTextPx(viewBox[0]) > SublabelPreferred;

    string RenderNode(Box node)
    {
        var source = node.Source;
        var cardMinimum = geometry.CardMinimum ?? double.NaN;
        var roomy = automaticShowcase && node.Height >= 58 && !source["tag"].Truthy();
        var fonts = new CardFonts(
            LabelPreferred: roomy ? 12.5 : 11.5, LabelMinimum: wide ? Math.Max(8.5, cardMinimum) : 8,
            SublabelPreferred: Math.Max(roomy ? 9.5 : 9, contextFontMinimum),
            SublabelMinimum: wide ? Math.Max(Math.Max(8, cardMinimum), contextFontMinimum)
                : TextFit.FittedNodeFontSize(source.Str("sublabel"), node.Width, SublabelPreferred, contextFontMinimum),
            TagPreferred: Math.Max(TagPreferred, contextFontMinimum), TagMinimum: contextFontMinimum);
        CardLayout Fit(double maxTileScale) => TextFit.NodeLabelLayout(source, node.Width, node.Height, fonts, maxTileScale: maxTileScale, wrapTitle: automaticShowcase);
        var labels = Fit(automaticShowcase ? 0.75 : 1);
        // Use the largest badge that saves a line without compressing
        // the title. Keep the original tile if it still needs two lines.
        for (double size = 16; size >= 13 && labels.Rows.Title.Parts is not null; size--)
        {
            var compact = Fit(size / Utils.SigilBadgeSize);
            if (compact.Rows.Title.Parts is null) labels = compact;
        }
        var stageIndex = source.Num("stage");
        var stage = stageIndex is { } s && s >= 0 && s < stages.Count && s == Math.Floor(s) ? stages[(int)s] : null;
        var context = stage is not null
            ? $"{Pad2((int)stageIndex!.Value + 1)} / {stage.Str("label") ?? "undefined"}"
            : ctx.Locale.Translate(locale, "node.context.dataflow");
        return NodeCard.Render(ctx, source, node, labels, changeReview, context, nodeSteps.Has(node.Id) ? nodeSteps.Get(node.Id) : null, node.Brand, rx: 6);
    }

    // flowMarkerId
    string FlowMarkerId(JsonObject flow)
    {
        var variant = Truthy(flow.Str("variant")) ? flow.Str("variant")! : "default";
        var marker = (Geometry.ArrowClassMap.TryGetValue(variant, out var entry) ? entry : Geometry.ArrowClassMap["default"]).Item2;
        return ChangeMarks.ChangeMarkerFor(flow, marker, changeReview)!;
    }

    string RenderFlowPath(JsonObject flow, int index, IReadOnlySet<int> ports)
    {
        var variant = Truthy(flow.Str("variant")) ? flow.Str("variant")! : "default";
        var (cls, _) = Geometry.ArrowClassMap.TryGetValue(variant, out var entry) ? entry : Geometry.ArrowClassMap["default"];
        var routed = PathFor(flow);
        var d = ConnectorStyle.ConnectorPath(routed.Points);
        var marker = FlowMarkerId(flow);
        var strokeWidth = FlowStrokeWidth(flow);
        var automatic = resolvedCrossoverFlows.Has(flow);
        var edge = $"        <path {SvgAttrs.FocusEdgeAttrs(flow.Str("from") ?? "undefined", flow.Str("to") ?? "undefined", flow.Str("label"), N(index), flow.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, flow)} data-composition-points=\"{Geometry.RoutePointsValue(routed.Points)}\"{(automatic ? " data-composition-crossover=\"halo\"" : "")}{Geometry.AuthoredStraightRouteAttrs(flow, routed.Points)} d=\"{d}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\"{ConnectorStyle.PortMarkerAttr(ports, index, marker)} marker-end=\"url(#{marker})\"/>";
        if (!automatic) return edge;
        return $"        <g data-graph-role=\"automatic-crossover\" style=\"--step:{N(index)}\">\n"
            + $"          <path data-graph-role=\"automatic-crossover-underlay\" d=\"{d}\" fill=\"none\" stroke=\"var(--mask)\" stroke-width=\"{N(strokeWidth + 4)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" pointer-events=\"none\"/>\n"
            + $"{edge}\n"
            + "        </g>";
    }


    (double X, double Y, double Width, double Height, double Lx, double Ly) FlowLabelMask(JsonObject flow, LabelRect? rect)
    {
        var (lx, ly) = resolvedLabelPoints.Has(flow) ? resolvedLabelPoints.Get(flow) : LabelPointFor(flow, PathFor(flow).Points);
        var (width, height) = rect is not null ? (rect.Width, rect.Height) : MeasureLabel(flow);
        return (lx - width / 2, ly - 11, width, height, lx, ly);
    }

    static double SingleLineFontSize(string text, double width, bool wide)
    {
        // Wide diagrams use the actual regular weight and 3px insets.
        var advance = TextFit.ConservativeHeaderTextWidth(text, 1, bold: !wide);
        var available = width - (wide ? LabelCapacity.FlowLabelPadding : 7);
        return Math.Max(8, Math.Min(LabelCapacity.FlowLabelFont, Math.Floor(available * 10 / advance) / 10));
    }

    string RenderFlowLabel(JsonObject flow, int index)
    {
        var rect = resolvedLabelRects.FirstOrDefault(r => ReferenceEquals(r.Relation, flow));
        var (x, y, width, height, lx, ly) = FlowLabelMask(flow, rect);
        var lines = rect?.Lines;
        IReadOnlyList<string> rows = lines ?? [flow.Str("label") ?? ""];
        var multiline = lines is { Count: > 1 };
        var prefix = ChangeMarks.RenderChangeEdgePrefix(flow);
        var classified = Truthy(flow.Str("classification"));
        (double Width, double Height)? read = classified ? LabelCapacity.FlowLabelSize(flow, lines, geometry.FitCaption, classified: false) : null;
        // All lines share a size and must also fit with fine detail hidden.
        var textWidth = Math.Min(width, read?.Width ?? width);
        var labelSize = automaticShowcase && prefix.Length == 0 && (wide || (!classified && (lines is null || HasLabelGutters())))
            ? Js.MinOf(rows.Select(line => SingleLineFontSize(line, textWidth, wide)))
            : 8;
        var text = WrappedLines.LineSpans(rows, lx, 11, prefix);
        var classification = classified
            ? $"\n        <text data-detail=\"fine\" x=\"{N(lx)}\" y=\"{N(ly + 11 * (lines is { Count: > 0 } ? lines.Count : 1))}\" class=\"t-dim\" font-size=\"7\" text-anchor=\"middle\">{WrappedLines.LineSpans(rect?.Detail ?? [flow.Str("classification")!], lx, 11)}</text>"
            : "";
        var clip = read is { } r1 ? SvgAttrs.ReadLabelClipAttr(width, height, r1.Width, r1.Height) : "";
        var readPill = read is { } r2 ? SvgAttrs.ReadLabelPillAttr(new(x, y, width, height), r2.Width, r2.Height) : "";
        var pill = ConnectorStyle.EdgeLabelPillAttrs(multiline ? 16 : height, flow.Str("variant"));
        var stem = rect?.Leader is { } leader
            ? $"<line data-label-leader=\"true\" x1=\"{N(leader[0])}\" y1=\"{N(leader[1])}\" x2=\"{N(leader[2])}\" y2=\"{N(leader[3])}\" stroke=\"var(--arrow)\" stroke-width=\"1\"/>" : "";
        return $"        <g data-detail=\"context\" {SvgAttrs.FocusEdgeAttrs(flow.Str("from") ?? "undefined", flow.Str("to") ?? "undefined", flow.Str("label"), N(index), flow.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, flow)}{clip}>{stem}\n"
            + $"          <rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" rx=\"{N(pill.Rx)}\" class=\"{pill.ClassName}\"{readPill}{(multiline ? " data-pill-multiline=\"\"" : "")}/>\n"
            + $"          <text x=\"{N(lx)}\" y=\"{N(ly)}\" class=\"{Geometry.EdgeLabelAccent(flow.Str("variant"))}\" font-size=\"{N(labelSize)}\" text-anchor=\"middle\">{text}</text>{classification}\n"
            + "        </g>";
    }

    // LEGEND_CATALOG; strokeWidth lives in SwatchStrokeWidth beside the shared LegendEntry (reviewLegendEntries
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


    string RenderLegend() => Legend.RenderLegend(ctx, LegendEntries(), LegendLayoutFor(), RenderSwatch, locale);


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

    string RenderFlowPaths()
    {
        var routes = flows.Select(PathFor).ToList();
        var ports = ConnectorStyle.PortDotRoutes([.. routes.Select(route => route.Points)]);
        var junctions = ConnectorStyle.RenderConnectorJunctions(ConnectorStyle.ConnectorJunctions(flows.Select((flow, index) =>
            new ConnectorRoute(routes[index].Points, ConnectorStyle.MarkerTone(FlowMarkerId(flow)), N(index)))));
        return string.Join("\n", flows.Select((flow, index) => RenderFlowPath(flow, index, ports))) + (junctions.Length > 0 ? $"\n{junctions}" : "");
    }
    string RenderSvg()
    {
        EnsureAutoLegendFits();
        // Same default-canvas contract as lifecycle: 940x720 is below the 1.55 wide
        // ratio, so without intrinsic-height the desktop Reader can neither narrow
        // nor scroll it and every default dataflow fails the browser gate.
        var readerFit = meta["viewBox"].Truthy() ? "" : $" data-reader-fit=\"intrinsic-height\"{(automaticShowcase ? " data-reader-min-text=\"10\"" : "")}";
        var folded = automaticShowcase && resolvedLabelRects.Any(rect => rect.Lines is { Count: > 1 });
        var rung = HasStageSpace() ? 3 : resolvedLabelRects.Any(r => r.Leader is not null) ? 2 : folded ? 1 : 0;
        return $"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\"{readerFit}{(rung > 0 ? $" data-degradation-rung=\"{rung}\"" : "")} {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"stream\">\n"
            + $"{SvgAttrs.SvgAccessibleText(ctx, "dataflow")}\n"
            + $"{Utils.RenderDefinitions(changeMarkers, connector: true)}\n"
            + "\n"
            + "        <!-- Background Grid -->\n"
            + "        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n"
            + "\n"
            + "        <!-- Data Stages -->\n"
            + $"{string.Join("\n\n", stages.Select(RenderStage))}\n"
            + "\n"
            + "        <!-- Flow paths -->\n"
            + $"{RenderFlowPaths()}\n"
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
