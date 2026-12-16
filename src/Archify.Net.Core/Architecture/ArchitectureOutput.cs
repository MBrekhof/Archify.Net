using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-output.mjs at v3.3.5.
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
            ["height"] = 14,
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

    static string FrameKind(ArchBoundary b) => string.IsNullOrEmpty(b.Kind) ? "boundary" : b.Kind;

    string RenderBoundaryFrame(ArchBoundary b, int index)
    {
        var cls = b.Kind == "security-group" ? "c-security-group" : "c-region";
        var rx = b.Kind == "security-group" ? 8 : 12;
        return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"{Utils.Esc(FrameKind(b))}\" data-composition-frame-id=\"{Js.Num(index)}\" data-composition-frame-label=\"{Utils.Esc(b.Label)}\"{ChangeMarks.ChangeFrameAttrs(changeReview, b.Source)} x=\"{Js.Num(b.X)}\" y=\"{Js.Num(b.Y)}\" width=\"{Js.Num(b.Width)}\" height=\"{Js.Num(b.Height)}\" rx=\"{Js.Num(rx)}\" class=\"{cls}\" stroke-width=\"1\"/>";
    }

    string RenderBoundaryLabel(ArchBoundary b, int index)
    {
        var labelCls = b.Kind == "security-group" ? "t-security" : "t-cloud";
        var rx = b.Kind == "security-group" ? 8 : 12;
        var title = b.Title!;
        var badgePos = ChangeMarks.FrameChangeBadgePos(title,
            maxRight: b.X + b.Width - Layout.BoundaryLabelFrameInset,
            fallback: ChangeMarks.NodeChangeBadgePos(b, rx: rx));
        var badge = ChangeMarks.RenderChangeBadge(b.Source, badgePos.X, badgePos.Y);
        return $"        <g data-graph-role=\"structural-frame-label\" data-composition-frame-id=\"{Js.Num(index)}\" data-composition-frame-kind=\"{Utils.Esc(FrameKind(b))}\" data-composition-frame-label=\"{Utils.Esc(b.Label)}\"{ChangeMarks.ChangeFrameAttrs(changeReview, b.Source)}>\n"
            + $"          <rect data-graph-role=\"structural-frame-label-mask\" x=\"{Js.Num(title.X)}\" y=\"{Js.Num(title.Y)}\" width=\"{Js.Num(title.Width)}\" height=\"{Js.Num(title.Height)}\" rx=\"3\" class=\"c-mask\"/>\n"
            + $"          <text data-boundary-label=\"\" x=\"{Js.Num(title.X + 4)}\" y=\"{Js.Num(title.Y + title.BaselineOffset)}\" class=\"{labelCls}\" font-size=\"{Js.Num(title.FontSize)}\" font-weight=\"600\">{Utils.Esc(b.Label)}</text>{(badge.Length > 0 ? $"\n          {badge}" : "")}\n"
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
            + $"            <polygon points=\"0 0, 10 3.5, 0 7\" class=\"m-{tone}\" />\n"
            + "          </marker>");
        return id;
    }

    static string S(string? s) => s ?? "undefined";

    string RenderConnectionPath(JsonObject conn, int index, string marker)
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
        var edge = $"        <path {SvgAttrs.FocusEdgeAttrs(S(conn.Str("from")), S(conn.Str("to")), conn.Str("label"), Js.Num(index), conn.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, conn)} data-composition-points=\"{Geometry.RoutePointsValue(routed.Points)}\"{crossover}{Geometry.AuthoredStraightRouteAttrs(conn, routed.Points)} d=\"{routed.D}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{Js.Num(strokeWidth)}\" marker-end=\"url(#{marker})\"/>";
        if (!automaticRoute) return edge;
        // The wrapper is presentation-only: viewer state remains on the one semantic
        // edge, while CSS can keep its preceding mask underlay at the same opacity.
        return $"        <g data-graph-role=\"automatic-crossover\" style=\"--step:{Js.Num(index)}\">\n{underlay}{"          " + edge[8..]}\n        </g>";
    }

    string RenderConnectionLabel(JsonObject conn, int index)
    {
        var box = ConnectionLabelBox(conn);
        if (box is null) return "";
        var (fontSize, fit) = ConnectionLabelTextFit(conn, box.Width);
        var weight = fontSize > 8 ? " font-weight=\"500\"" : "";
        return $"        <g data-detail=\"context\" {SvgAttrs.FocusEdgeAttrs(S(conn.Str("from")), S(conn.Str("to")), conn.Str("label"), Js.Num(index), conn.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, conn)}>\n"
            + $"          <rect x=\"{Js.Num(box.X)}\" y=\"{Js.Num(box.Y)}\" width=\"{Js.Num(box.Width)}\" height=\"{Js.Num(box.Height)}\" rx=\"3\" class=\"c-mask\"/>\n"
            + $"          <text x=\"{Js.Num(box.Lx!.Value)}\" y=\"{Js.Num(box.Ly!.Value)}\" class=\"{Geometry.EdgeLabelAccent(conn.Str("variant"))}\" font-size=\"{Js.Num(fontSize)}\"{weight}{fit} text-anchor=\"middle\">{ChangeMarks.RenderChangeEdgePrefix(conn)}{Utils.Esc(conn.Str("label"))}</text>\n"
            + "        </g>";
    }

    string RenderComponent(Box c)
    {
        var type = c.Source.Str("type") ?? "";
        var fill = Geometry.ComponentFill.TryGetValue(type, out var f) ? f : "c-external";
        var accent = Geometry.ComponentText.TryGetValue(type, out var a) ? a : "t-muted";
        var drilldowns = Drilldowns(c);
        var layout = ComponentTextRows(c, drilldowns);
        var (rows, compact) = (layout, layout.Compact);
        var hasSub = rows.Sublabel is not null;
        var label = c.Source.Str("label") ?? "";
        var sub = rows.Sublabel is { } sublabel
            ? $"\n        <text data-detail=\"context\" x=\"{Js.Num(c.X + sublabel.X)}\" y=\"{Js.Num(c.Y + sublabel.Y)}\" class=\"t-muted\" font-size=\"{Js.Num(sublabel.Font)}\" text-anchor=\"middle\">{Utils.Esc(c.Source.Str("sublabel"))}</text>"
            : "";
        var tag = rows.Tag is { } tagRow
            ? $"\n        <text data-detail=\"fine\" x=\"{Js.Num(c.X + tagRow.X)}\" y=\"{Js.Num(c.Y + tagRow.Y)}\" class=\"{accent}\" font-size=\"{Js.Num(tagRow.Font)}\" text-anchor=\"middle\">{Utils.Esc(c.Source.Str("tag"))}</text>"
            : "";
        var brandYInset = ComponentBrandY(c.Height);
        var brand = c.Brand is { } mark ? BrandMarks.RenderBrandMark(mark, c.X + c.Width - 22, c.Y + brandYInset) : "";
        var passport = new JsonObject();
        if (c.Source["type"] is { } kind) passport["kind"] = kind.DeepClone();
        if (c.Source["sublabel"] is { } sublabelNode) passport["sublabel"] = sublabelNode.DeepClone();
        if (c.Source["tag"] is { } tagNode) passport["tag"] = tagNode.DeepClone();
        passport["context"] = ComponentContext(c);
        passport["drilldowns"] = drilldowns.DeepClone();
        if (c.Source["href"] is { } href) passport["href"] = href.DeepClone();
        // BrandMetadataFor returns null for upstream's `{}`; the brand keys spread last either way.
        if (BrandMarks.BrandMetadataFor(c.Brand) is { } brandMetadata)
            foreach (var (key, value) in brandMetadata) passport[key] = value?.DeepClone();
        var drilldownMark = drilldowns.Count > 0 ? $"\n          {SvgAttrs.RenderDrilldownMark(c.X, c.Y, c.Width, c.Height)}" : "";
        // Compact rows can reach the top edge. Leave room for the badge outside
        // the card, including the taller labeled version used in PR exports.
        var badgeY = c.Y;
        if (compact && c.Y >= 20) badgeY -= 9;
        else if (compact && c.Y + c.Height + 20 <= viewBox[1]) badgeY += c.Height + 9;
        Rect?[] textBoxes =
        [
            ChangeMarks.CentredTextBox(c.X + rows.Title.X, c.Y + rows.Title.Y, rows.Title.Font, label),
            rows.Sublabel is { } subBox ? (Rect?)ChangeMarks.CentredTextBox(c.X + subBox.X, c.Y + subBox.Y, subBox.Font, c.Source.Str("sublabel")) : null,
            rows.Tag is { } tagBox ? (Rect?)ChangeMarks.CentredTextBox(c.X + tagBox.X, c.Y + tagBox.Y, tagBox.Font, c.Source.Str("tag")) : null,
        ];
        var badgePosition = ChangeMarks.NodeChangeBadgePos(new Rect(c.X, badgeY, c.Width, c.Height), rx: 8,
            rightInset: brand.Length > 0 ? 26 : 0, avoid: badgeY == c.Y ? textBoxes : null);
        var changeBadge = ChangeMarks.RenderChangeBadge(c.Source, badgePosition.X, badgePosition.Y);
        var badge = changeBadge.Length > 0 ? $"\n          {changeBadge}" : "";
        return SvgAttrs.WrapSingleChildAnchor($"        <g {SvgAttrs.FocusNodeAttrs(c.Id, label, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, c.Source)}>\n"
            + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
            + $"          <rect x=\"{Js.Num(c.X)}\" y=\"{Js.Num(c.Y)}\" width=\"{Js.Num(c.Width)}\" height=\"{Js.Num(c.Height)}\" rx=\"8\" class=\"c-mask\"/>\n"
            + $"          <rect x=\"{Js.Num(c.X)}\" y=\"{Js.Num(c.Y)}\" width=\"{Js.Num(c.Width)}\" height=\"{Js.Num(c.Height)}\" rx=\"8\" class=\"{fill}\"{SvgAttrs.AnimateAttr(meta, "node", componentSteps.Has(c.Id) ? componentSteps.Get(c.Id) : null)} stroke-width=\"1.5\"/>\n"
            + $"          {Utils.RenderSemanticSigil(type, c.X + 6, c.Y + 6, icon: c.Source.Str("icon"))}{(brand.Length > 0 ? $"\n          {brand}" : "")}\n"
            + $"          <text data-node-label=\"\"{(hasSub && !compact ? " data-detail-anchor=\"\"" : "")} x=\"{Js.Num(c.X + rows.Title.X)}\" y=\"{Js.Num(c.Y + rows.Title.Y)}\" class=\"t-primary\" font-size=\"{Js.Num(rows.Title.Font)}\" font-weight=\"600\" text-anchor=\"middle\">{Utils.Esc(label)}</text>{sub}{tag}{drilldownMark}{badge}\n"
            + "        </g>", drilldowns);
    }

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
        var markerDefinitions = new List<string> { ChangeMarks.ChangeMarkerDefinitions(changeReview) };
        var paths = connections.Select((conn, index) => RenderConnectionPath(conn, index, ConnectionMarker(conn, index, markerDefinitions))).ToList();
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
        var readerMinimumText = authoredViewBox ? "" : $" data-reader-min-text=\"{Js.Num(ReaderMinimumTextPx)}\"";
        var readerPrimaryText = authoredViewBox ? "" : " data-reader-primary-text=\"14\"";
        var boundaries = composition.Titles.Boundaries;
        var sb = new StringBuilder();
        sb.Append($"      <svg viewBox=\"0 0 {Js.Num(viewBox[0])} {Js.Num(viewBox[1])}\" {SvgAttrs.SvgRootAttrs(ctx)} {NodeCardStyle.NODE_CARD_ATTR}{readerFit}{readerMinimumText}{readerPrimaryText}>\n");
        sb.Append(SvgAttrs.SvgAccessibleText(ctx, "architecture")).Append('\n');
        sb.Append(Utils.RenderDefinitions(string.Concat(markerDefinitions))).Append('\n');
        sb.Append(NodeCardStyle.Style()).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Background Grid -->\n");
        sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
        sb.Append('\n');
        sb.Append("        <!-- Boundaries (behind everything) -->\n");
        sb.Append(string.Join("\n\n", boundaries.Select(RenderBoundaryFrame))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Connection paths (before components for correct z-order) -->\n");
        sb.Append(string.Join("\n", paths)).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Components -->\n");
        sb.Append(string.Join("\n\n", components.Values.Select(RenderComponent))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Connection labels -->\n");
        sb.Append(string.Join("\n", connections.Select(RenderConnectionLabel))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Boundary labels (foreground masks keep routes out of titles) -->\n");
        sb.Append(string.Join("\n\n", boundaries.Select(RenderBoundaryLabel))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Legend -->\n");
        sb.Append(RenderLegend(onFixedLegendFailure)).Append('\n');
        sb.Append("      </svg>");
        return sb.ToString();
    }
}
