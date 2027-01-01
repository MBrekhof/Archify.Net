using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-output.mjs at v3.5.0.
public sealed partial class ArchitectureCompiler
{
    LabelRect? ConnectionLabelBox(JsonObject conn) => labelBoxes.Get(conn);

    string ComponentContext(Box component)
    {
        var scopes = composition.Titles.Boundaries.Where(boundary => boundary.Wraps.Contains(component.Id)).ToList();
        Js.Sort(scopes, (a, b) => (b.Width * b.Height) - (a.Width * a.Height));
        return scopes.Count > 0 ? string.Join(" › ", scopes.Select(boundary => boundary.Label ?? "")) : ctx.Locale.Translate(locale, "node.context.architecture");
    }

    public JsonObject BuildLayoutReport()
    {
        var labels = new JsonArray([.. composition.Labels.Select(rect => (JsonNode?)new JsonObject
        {
            ["text"] = rect.Label,
            ["x"] = Js.Round(rect.X),
            ["y"] = Js.Round(rect.Y),
            ["width"] = Js.Round(rect.Width),
            ["height"] = rect.Height,
            ["labelAt"] = new JsonArray(Js.Round(rect.Lx!.Value), Js.Round(rect.Ly!.Value)),
        })]);
        var report = new JsonObject
        {
            ["ok"] = true,
            ["diagram_type"] = "architecture",
            ["layout"] = grid is not null ? grid.Raw.DeepClone() : new JsonObject { ["mode"] = automaticPositions is not null ? "auto" : "free" },
        };
        if (automaticPositions is not null) report["routedPlacementCandidates"] = CountRoutedPlacementCandidates();
        report["viewBox"] = new JsonArray(viewBox[0], viewBox[1]);
        report["components"] = new JsonArray([.. components.Values.Select(c => (JsonNode?)LayoutReport.ComponentBox(c))]);
        report["boundaries"] = new JsonArray([.. composition.Titles.Boundaries.Select(b => (JsonNode?)LayoutReport.BoundaryBox(b.Source, b))]);
        report["connections"] = new JsonArray([.. connections
            .Where(conn => conn.Str("from") is { } from && components.Has(from) && conn.Str("to") is { } to && components.Has(to))
            .Select(conn =>
            {
                var routed = PathFor(conn);
                Pt? labelAt = ConnectionLabelBox(conn) is { } box ? new Pt(box.Lx!.Value, box.Ly!.Value) : null;
                return (JsonNode?)LayoutReport.ConnectionPath(conn, routed.Points, labelAt);
            })]);
        report["labels"] = labels;
        return report;
    }

    // buildLayoutReportV2. The schema knows no external ids, so each one is the element id.
    public JsonObject BuildLayoutReportV2()
    {
        static JsonObject Copy(JsonObject target, JsonObject source, params string[] keys)
        {
            foreach (var key in keys) if (source.TryGetPropertyValue(key, out var value)) target[key] = value?.DeepClone();
            return target;
        }
        var layoutMeta = new JsonObject { ["mode"] = grid is not null ? "grid" : automaticPositions is not null ? "auto" : "free" };
        if (grid is not null)
            layoutMeta["grid"] = Copy([], grid.Raw, adaptiveGrid ? ["cols", "origin", "columns", "rows", "cellW", "cellH", "gapX", "gapY"] : ["cols", "cellW", "cellH", "gapX", "gapY"]);
        var nodes = new JsonArray();
        foreach (var c in components.Values)
        {
            var node = new JsonObject { ["id"] = c.Id, ["external_id"] = c.Id, ["kind"] = c.Source["type"]?.DeepClone(), ["label"] = c.Source["label"]?.DeepClone() };
            Copy(node, c.Source, "sublabel", "tag");
            // Preserve exact finite geometry so fractional node borders align with edge points.
            (node["x"], node["y"], node["width"], node["height"]) = (c.X, c.Y, c.Width, c.Height);
            foreach (var key in (string[])["row", "col"]) if (c.Source.Num(key) is { } cell && double.IsInteger(cell)) node[key] = cell;
            if (c.Source["change"].Truthy()) Copy(node, c.Source, "change");
            if (c.Source["sources"] is JsonArray) Copy(node, c.Source, "sources");
            nodes.Add(node);
        }
        var boundaries = composition.Titles.Boundaries;
        var usedGroupIds = boundaries.Where(b => b.Source.ContainsKey("id")).Select(b => Js.PrimitiveString(b.Source["id"])).ToHashSet(StringComparer.Ordinal);
        var groups = new JsonArray();
        foreach (var (index, b) in boundaries.Index())
        {
            string id;
            if (b.Source.ContainsKey("id")) id = Js.PrimitiveString(b.Source["id"]);
            else
            {
                var suffix = index;
                while (!usedGroupIds.Add(id = $"{FrameKind(b)}-{Js.Num(suffix)}")) suffix++;
            }
            var group = new JsonObject
            {
                ["id"] = id, ["external_id"] = id, ["kind"] = FrameKind(b), ["label"] = b.Source["label"]?.DeepClone(),
                ["x"] = b.X, ["y"] = b.Y, ["width"] = b.Width, ["height"] = b.Height,
                ["member_ids"] = new JsonArray([.. b.Source["wraps"].AsArrayOrEmpty().Select(member => (JsonNode?)Js.String(member))]),
            };
            if (b.Title is { } title) group["title_rect"] = new JsonObject { ["x"] = title.X, ["y"] = title.Y, ["width"] = title.Width, ["height"] = title.Height };
            groups.Add(group);
        }
        var edgeIdCounts = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        var edges = new JsonArray();
        foreach (var conn in connections)
        {
            if (conn.Str("from") is not { } from || conn.Str("to") is not { } to || !components.Has(from) || !components.Has(to)) continue;
            var routed = PathFor(conn);
            var box = ConnectionLabelBox(conn);
            var authoredId = conn.Str("id") is { Length: > 0 } given ? given : null;
            var id = LayoutReport.EdgeId(edgeIdCounts, authoredId ?? $"{from}->{to}");
            var edge = new JsonObject
            {
                ["id"] = id, ["external_id"] = authoredId ?? id, ["from"] = from, ["to"] = to, ["variant"] = conn["variant"]?.DeepClone() ?? "default",
            };
            if (conn["label"] is not null) Copy(edge, conn, "label");
            // Preserve exact floating-point port coordinates for native rendering and repair.
            edge["points"] = new JsonArray([.. routed.Points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y))]);
            if (box is not null)
                edge["label_rect"] = new JsonObject
                {
                    ["x"] = box.X, ["y"] = box.Y, ["width"] = box.Width, ["height"] = box.Height, ["anchor"] = new JsonArray(box.Lx!.Value, box.Ly!.Value),
                };
            if (conn["change"].Truthy()) Copy(edge, conn, "change");
            edges.Add(edge);
        }
        return new()
        {
            ["contract"] = LayoutReport.V2Contract, ["ok"] = true, ["diagram_type"] = "architecture",
            ["quality_profile"] = ctx.Options.Quality?.Name() ?? meta["quality_profile"]?.DeepClone() ?? "standard",
            ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]), ["layout_meta"] = layoutMeta,
            ["nodes"] = nodes, ["groups"] = groups, ["edges"] = edges, ["diagnostics"] = new JsonArray(),
        };
    }

    // Keep failing authored geometry intact for the projection diagnostic
    // and its repair receipt, including the exact text owner and advance.
    ReadingFonts? ReaderFonts()
    {
        var isFixed = meta["viewBox"].Truthy();
        return (!auto && !adaptiveGrid) || (isFixed && !MeetsDesktopTextFloor(composition, null)) ? null : ArchitectureReading.Fonts(viewBox, isFixed);
    }

    static string FrameKind(ArchBoundary b) => string.IsNullOrEmpty(b.Kind) ? "boundary" : b.Kind;

    static double BoundaryRadius(ArchBoundary b) => b.Kind == "security-group" ? 8 : 12;

    // `studioCraft`: the grid placed every card and at least one of its measures is inferred.
    bool StudioCraft => adaptiveGrid || (grid is not null && !meta["viewBox"].Truthy()
        && !arch["components"].AsArrayOrEmpty().Any(c => (c as JsonObject)?.ContainsKey("pos") == true)
        && new[] { "cellW", "cellH", "gapX", "gapY" }.Any(key => arch["layout"] is not JsonObject layout || !layout.ContainsKey(key)));

    bool ToneRegions => grid is not null && (StudioCraft || composition.Titles.Boundaries.Count(b => b.Kind == "region") > 1);

    string RegionTone(ArchBoundary b)
    {
        if (!ToneRegions || b.Kind != "region") return "";
        var types = b.Wraps.Select(id => Geometry.NodeVisualKind(components.Get(id)?.Source)).ToList();
        bool Majority(params string[] kinds) => types.Count(type => kinds.Contains(type)) > types.Count / 2.0;
        var tone = Majority("database") ? "database" : Majority("external", "messagebus") ? "external" : Majority("frontend") ? "frontend"
            : Majority("security") ? "security" : "cloud";
        return $" data-frame-tone=\"{tone}\"";
    }

    static string BoundaryId(ArchBoundary b) => b.Source.ContainsKey("id") ? $" data-boundary-id=\"{Utils.Esc(Js.PrimitiveString(b.Source["id"]))}\"" : "";

    string RenderBoundaryFrame(ArchBoundary b, int index)
    {
        var cls = b.Kind == "security-group" ? "c-security-group" : "c-region";
        var rx = BoundaryRadius(b);
        return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"{Utils.Esc(FrameKind(b))}\" data-composition-frame-id=\"{Js.Num(index)}\" data-composition-frame-label=\"{Utils.Esc(b.Label)}\"{BoundaryId(b)}{RegionTone(b)}{ChangeMarks.ChangeFrameAttrs(changeReview, b.Source)} x=\"{Js.Num(b.X)}\" y=\"{Js.Num(b.Y)}\" width=\"{Js.Num(b.Width)}\" height=\"{Js.Num(b.Height)}\" rx=\"{Js.Num(rx)}\" class=\"{cls}\" stroke-width=\"1\"/>";
    }

    string RenderBoundaryLabel(ArchBoundary b, int index, ReadingFonts? fonts)
    {
        var labelCls = b.Kind == "security-group" ? "t-security" : "t-cloud";
        var title = b.Title!;
        var badgePos = ChangeMarks.FrameChangeBadgePos(title,
            maxRight: b.X + b.Width - Layout.BoundaryLabelFrameInset,
            fallback: ChangeMarks.NodeChangeBadgePos(b, rx: BoundaryRadius(b)));
        var badge = ChangeMarks.RenderChangeBadge(b.Source, badgePos.X, badgePos.Y);
        var straddles = title.StraddlesTop;
        var x = straddles ? title.X + title.Width / 2 : title.X + 4;
        var anchor = straddles ? " text-anchor=\"middle\"" : "";
        var lineCount = title.Lines?.Count ?? 1;
        var maxFont = Math.Max(title.FontSize, Math.Floor(title.Height / lineCount / 1.3 * 10) / 10);
        var font = Math.Min(Math.Max(title.FontSize, fonts?.Region ?? 0), maxFont);
        var leading = fonts is not null ? Math.Min(Math.Ceiling(font * 1.3), title.Height / lineCount) : title.LineHeight;
        // Keep the painted mask inside the clearance-checked title box so reader
        // scaling never grows over a route verified by finishFrameTitles.
        var baseline = fonts is not null || straddles ? title.Y + (title.Height - leading * (lineCount - 1)) / 2 + font * 0.35
            : title.Y + title.BaselineOffset;
        string Fit(string? text) => font != title.FontSize && TextFit.FitCardText(text ?? "", title.Width - (straddles ? 20 : 8), font, font).Length is > 0 and var length
            ? $" textLength=\"{Js.Num(length)}\" lengthAdjust=\"spacingAndGlyphs\"" : "";
        var label = title.Lines is { } lines
            ? string.Concat(lines.Select((line, i) => $"<tspan x=\"{Js.Num(x)}\" dy=\"{Js.Num(i > 0 ? leading : 0)}\"{Fit(line)}>{Utils.Esc(line)}</tspan>"))
            : Utils.Esc(b.Label);
        return $"        <g data-graph-role=\"structural-frame-label\" data-composition-frame-id=\"{Js.Num(index)}\" data-composition-frame-kind=\"{Utils.Esc(FrameKind(b))}\" data-composition-frame-label=\"{Utils.Esc(b.Label)}\"{BoundaryId(b)}{RegionTone(b)}{ChangeMarks.ChangeFrameAttrs(changeReview, b.Source)}>\n"
            + $"          <rect data-graph-role=\"structural-frame-label-mask\" x=\"{Js.Num(title.X)}\" y=\"{Js.Num(title.Y)}\" width=\"{Js.Num(title.Width)}\" height=\"{Js.Num(title.Height)}\" rx=\"{(straddles ? 8 : 3)}\" class=\"c-mask\"/>\n"
            + $"          <text data-boundary-label=\"\" x=\"{Js.Num(x)}\" y=\"{Js.Num(baseline)}\" class=\"{labelCls}\" font-size=\"{Js.Num(font)}\"{anchor}{(title.Lines is null ? Fit(b.Label) : "")} font-weight=\"600\">{label}</text>{(badge.Length > 0 ? $"\n          {badge}" : "")}\n"
            + "        </g>";
    }

    static (string Path, string Marker) ArrowClass(JsonObject conn) =>
        Geometry.ArrowClassMap.TryGetValue(string.IsNullOrEmpty(conn.Str("variant")) ? "default" : conn.Str("variant")!, out var arrow) ? arrow : Geometry.ArrowClassMap["default"];

    string ConnectionMarker(JsonObject conn, int index, List<string> definitions)
    {
        var marker = ChangeMarks.ChangeMarkerFor(conn, ArrowClass(conn).Marker, changeReview)!;
        var stroke = RoutingGeometry.RouteStrokeWidth(conn);
        var scale = RouteMarkerScale(PathFor(conn).Points, stroke);
        if (scale == stroke) return marker;
        var id = $"arrowhead-bounded-{Js.Num(index)}";
        var tone = ChangeMarks.ChangeMarkerTone(marker);
        definitions.Add($"\n          <marker id=\"{id}\" markerUnits=\"userSpaceOnUse\" viewBox=\"0 0 10 7\" markerWidth=\"{Js.Num(10 * scale)}\" markerHeight=\"{Js.Num(7 * scale)}\" refX=\"9\" refY=\"3.5\" orient=\"auto\">\n"
            + $"            {ConnectorStyle.ChevronMarkerShape(tone)}\n"
            + "          </marker>");
        return id;
    }

    static string S(string? s) => s ?? "undefined";

    string? PortMarker(JsonObject conn) => ChangeMarks.ChangeMarkerFor(conn, ArrowClass(conn).Marker, changeReview);

    string RenderConnectionPath(JsonObject conn, int index, string marker, IReadOnlySet<int> ports)
    {
        var cls = ArrowClass(conn).Path;
        var routed = PathFor(conn);
        var strokeWidth = RoutingGeometry.RouteStrokeWidth(conn);
        var automaticRoute = HasAutomaticRouteGeometry(conn);
        var underlay = automaticRoute
            ? $"          <path data-graph-role=\"automatic-crossover-underlay\" d=\"{routed.D}\" fill=\"none\" stroke=\"var(--mask)\" stroke-width=\"{Js.Num(strokeWidth + 4)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" pointer-events=\"none\"/>\n"
            : "";
        var crossover = automaticRoute
            ? $" data-composition-crossover=\"halo\"{(conn["labelAt"].Truthy() ? "" : " data-composition-independent=\"true\"")}" : "";
        var edge = $"        <path {SvgAttrs.FocusEdgeAttrs(S(conn.Str("from")), S(conn.Str("to")), conn.Str("label"), Js.Num(index), conn.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, conn)} data-composition-points=\"{Geometry.RoutePointsValue(routed.Points)}\"{crossover}{Geometry.AuthoredStraightRouteAttrs(conn, routed.Points)} d=\"{routed.D}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{Js.Num(strokeWidth)}\"{ConnectorStyle.PortMarkerAttr(ports, index, PortMarker(conn))} marker-end=\"url(#{marker})\"/>";
        if (!automaticRoute) return edge;
        // The wrapper is presentation-only: viewer state remains on the one semantic
        // edge, while CSS can keep its preceding mask underlay at the same opacity.
        return $"        <g data-graph-role=\"automatic-crossover\" style=\"--step:{Js.Num(index)}\">\n{underlay}{"          " + edge[8..]}\n        </g>";
    }

    string RenderConnectionLabel(JsonObject conn, int index)
    {
        var box = ConnectionLabelBox(conn);
        if (box is null) return "";
        var (fontSize, fit) = ConnectionLabelTextFit(conn, box.Width, box.Lines, box.Leading, adaptiveGrid);
        var weight = fontSize > 8 ? " font-weight=\"500\"" : "";
        var multiline = box.Lines?.Count > 1;
        // On a multi-line label a semicircular end would cut behind the
        // first and last rows. Keep a full capsule on single-line grid pills.
        var pill = ConnectorStyle.EdgeLabelPillAttrs(!multiline ? box.Height : adaptiveGrid ? 16 : box.Leading is not null ? 22 : 14, conn.Str("variant"));
        var textY = adaptiveGrid && !multiline ? box.Y + box.Height / 2 + fontSize * 0.35 : box.Ly!.Value;
        var caption = WrappedLines.EdgeCaptionText(conn, new(box, box.Lx!.Value, box.Ly!.Value, box.Lines, box.Leading), box.Leading ?? 11);
        return $"        <g data-detail=\"context\" {SvgAttrs.FocusEdgeAttrs(S(conn.Str("from")), S(conn.Str("to")), conn.Str("label"), Js.Num(index), conn.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, conn)}>\n"
            + $"          <rect x=\"{Js.Num(box.X)}\" y=\"{Js.Num(box.Y)}\" width=\"{Js.Num(box.Width)}\" height=\"{Js.Num(box.Height)}\" rx=\"{Js.Num(pill.Rx)}\" class=\"{pill.ClassName}\"{(multiline ? " data-pill-multiline=\"\"" : "")}/>\n"
            + $"          <text x=\"{Js.Num(box.Lx!.Value)}\" y=\"{Js.Num(textY)}\" class=\"{Geometry.EdgeLabelAccent(conn.Str("variant"))}\" font-size=\"{Js.Num(fontSize)}\"{weight}{fit} text-anchor=\"middle\">{caption}</text>\n"
            + "        </g>";
    }

    string RenderComponent(Box c, ReadingFonts? fonts) => NodeCard.Render(ctx, c.Source, c,
        fonts is null ? ComponentTextRows(c) : ArchitectureReading.Card(c, ComponentTextRows(c), fonts), changeReview, ComponentContext(c),
        componentSteps.Has(c.Id) ? componentSteps.Get(c.Id) : null, c.Brand, rx: SpaciousCard(c) ? 10 : NodeCard.Radius);

    // renderLegend(onFixedLegendFailure) (output:201-237). The callback gets (diagnostic, height, offersHeight) and returns the
    // diagnostic to throw (Legend.cs's shape of upstream's in-place edit).
    public string RenderLegend(Func<Diagnostic, double, bool, Diagnostic>? onFixedLegendFailure = null)
    {
        var obstacles = Legend.RelationshipLegendObstacles(connections,
            pointsFor: (connection, _) => PathFor(connection).Points,
            labelRectFor: (connection, _) => ConnectionLabelBox(connection) is { } box ? (Rect?)box : null);
        // A taller fixed canvas can move inferred boxes and reroute their links.
        var reflowAutoPositions = auto && arch["components"].AsArrayOrEmpty().Any(component => !((component as JsonObject)?["pos"]).Truthy());
        Func<double, bool>? verifyFixedHeight = discoverFixes && meta["viewBox"].Truthy() && reflowAutoPositions ? height =>
        {
            const int maxComponentsForLegendHeightProbe = 24;
            const int maxConnectionsForLegendHeightProbe = 48;
            if (arch["components"].AsArrayOrEmpty().Count() > maxComponentsForLegendHeightProbe
                || connections.Count > maxConnectionsForLegendHeightProbe) return false;
            try
            {
                return ctx.Diagnostics.WithIsolatedRecording(() =>
                {
                    // `{ ...arch, meta: { ...arch.meta, viewBox: [viewBox[0], height] } }`
                    var candidate = ctx.Brands.CloneDiagramWithBrandMarks(DiagramType.Architecture, arch);
                    candidate["meta"]!["viewBox"] = new JsonArray(viewBox[0], height);
                    return new ArchitectureCompiler(ctx.ForCandidate(candidate), discoverFixes: false).HasValidFixedLegendLayout();
                });
            }
            catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
            {
                return false;
            }
        } : null;
        return Legend.RenderLegend(ctx, architectureLegendEntries,
            ArchitectureLegendLayout(composition, obstacles) with
            {
                FixedMinimumTextPx = meta["viewBox"].Truthy() && !reflowAutoPositions ? MinimumArchitectureSourceTextPx(composition) : null,
                VerifyFixedHeight = verifyFixedHeight,
                OnFixedLegendFailure = onFixedLegendFailure,
            },
            renderSwatch: entry => ChangeMarks.RenderChangeLegendSwatch(entry) ?? $"<rect x=\"{Js.Num(entry.X)}\" y=\"{Js.Num(entry.Baseline - 9)}\" width=\"16\" height=\"10\" rx=\"2.5\" class=\"{(Geometry.ComponentFill.TryGetValue(entry.Kind, out var swatch) ? swatch : "c-external")}\" stroke-width=\"1\"/>",
            locale: locale);
    }

    public string RenderSvg() => RenderSvg(null);

    public string RenderSvg(Func<Diagnostic, double, bool, Diagnostic>? onFixedLegendFailure)
    {
        var fonts = ReaderFonts();
        var markerDefinitions = new List<string> { ChangeMarks.ChangeMarkerDefinitions(changeReview, connector: true) };
        var routes = connections.Select(conn => PathFor(conn).Points).ToList();
        var ports = adaptiveGrid ? [] : ConnectorStyle.PortDotRoutes(routes);
        var paths = connections.Select((conn, index) => RenderConnectionPath(conn, index, ConnectionMarker(conn, index, markerDefinitions), ports)).ToList();
        var junctions = ConnectorStyle.RenderConnectorJunctions(ConnectorStyle.ConnectorJunctions(connections.Select((conn, index) =>
            new ConnectorRoute(routes[index], ConnectorStyle.MarkerTone(PortMarker(conn)), Js.Num(index)))));
        // An automatic architecture canvas is compiler-measured geometry. Let the
        // Reader spend the real desktop height budget on it, including when an
        // outer route makes the canvas taller than the ordinary wide-diagram
        // threshold. Authored viewBoxes keep their geometry and existing Reader width policy;
        // their declared height may use readable document scrolling without reflow.
        var authoredViewBox = meta["viewBox"].Truthy();
        var readerFit = authoredViewBox
            ? " data-diagram-type=\"architecture\" data-reader-fit=\"authored-height\""
            : " data-reader-fit=\"intrinsic-height\"";
        // A complete repository architecture is allowed to use normal page scroll;
        // keep its common-desktop text at a comfortable reading size instead of
        // shrinking a semantically rich graph to the universal emergency floor.
        var readerMinimumText = authoredViewBox ? "" : $" data-reader-min-text=\"{Js.Num(fonts is null ? ReaderMinimumTextPx : ArchitectureReading.DetailFloor)}\"";
        var readerPrimaryText = authoredViewBox ? "" : " data-reader-primary-text=\"14\"";
        var boundaries = composition.Titles.Boundaries;
        var sb = new StringBuilder();
        // A short automatic drawing can share the first screen with its notes.
        // The Reader measures the actual bottom cards and enforces its text floor.
        var fitCards = arch["cards"].AsArrayOrEmpty().Any() && viewBox[0] <= DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH
            && viewBox[1] <= DesktopReadability.DESKTOP_READABILITY_VIEWPORT.Height / 2 && composition.Titles.Boundaries.Count == 0
            && qualityProfile == "showcase" && AutomaticGeometry(arch) ? " data-reader-fit-cards=\"\"" : "";
        var degraded = composition.ChannelFont is not null || composition.Boxes.Values.Any(c => c.ChannelRows is not null) ? " data-degradation-rung=\"1\"" : "";
        sb.Append($"      <svg viewBox=\"0 0 {Js.Num(viewBox[0])} {Js.Num(viewBox[1])}\" {SvgAttrs.SvgRootAttrs(ctx)} {NodeCardStyle.NODE_CARD_ATTR}{(StudioCraft ? $" {NodeCardStyle.GRID_CRAFT_ATTR}" : "")}{readerFit}{readerMinimumText}{readerPrimaryText}{fitCards}{degraded}>\n");
        sb.Append(SvgAttrs.SvgAccessibleText(ctx, "architecture")).Append('\n');
        sb.Append(Utils.RenderDefinitions(string.Concat(markerDefinitions), connector: true)).Append('\n');
        sb.Append(NodeCardStyle.Style()).Append('\n');
        if (StudioCraft) sb.Append(NodeCardStyle.AdaptiveGridStyle()).Append('\n');
        else if (ToneRegions)
            sb.Append("        <style>\n"
                + "          svg[data-node-ui] [data-frame-tone=\"database\"] { --cloud-stroke: var(--database-stroke); }\n"
                + "          svg[data-node-ui] [data-frame-tone=\"external\"] { --cloud-stroke: var(--messagebus-stroke); }\n"
                + "        </style>\n");
        if (fonts is not null)
            sb.Append($"        <style>svg[data-node-ui] [data-legend] text {{ font-size: {Js.Num(composition.ChannelFont ?? fonts.Detail)}px }} svg[data-node-ui] [data-legend] > text {{ font-size: {Js.Num(Math.Max(fonts.Detail, 12))}px }}</style>\n");
        sb.Append('\n');
        sb.Append("        <!-- Background Grid -->\n");
        sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
        sb.Append('\n');
        sb.Append("        <!-- Boundaries (behind everything) -->\n");
        sb.Append(string.Join("\n\n", boundaries.Select(RenderBoundaryFrame))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Connection paths (before components for correct z-order) -->\n");
        sb.Append(string.Join("\n", paths)).Append('\n');
        if (junctions.Length > 0) sb.Append(junctions).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Components -->\n");
        sb.Append(string.Join("\n\n", components.Values.Select(c => RenderComponent(c, fonts)))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Connection labels -->\n");
        sb.Append(string.Join("\n", connections.Select(RenderConnectionLabel))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Boundary labels (foreground masks keep routes out of titles) -->\n");
        sb.Append(string.Join("\n\n", boundaries.Select((b, index) => RenderBoundaryLabel(b, index, fonts)))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Legend -->\n");
        sb.Append(RenderLegend(onFixedLegendFailure)).Append('\n');
        sb.Append("      </svg>");
        return sb.ToString();
    }
}
