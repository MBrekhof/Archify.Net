using System.Text.Json.Nodes;

namespace Archify.Net;

// node-card.mjs (v3.5.0): one node of the five connector families, drawn from a CardLayout (TextFit.NodeLabelLayout).
public static class NodeCard
{
    public const double Radius = 8;

    // Keep each row and the semantic glyph as direct children of the node so
    // Viewer editing, selection, animation and offline exports share one scene.
    // `box` is the node's placed rectangle (upstream: node.x, y, width, height); `fill` and `accent` null take the visual kind's class.
    public static string Render(RenderContext ctx, JsonObject node, Rect box, CardLayout layout, ChangeReview changeReview, string? context, double? animationStep,
        ResolvedBrand? brand = null, double? changeFontSize = null, double rx = Radius, string extra = "", string? stepDetail = null,
        string? fill = null, string? accent = null)
    {
        var (id, label, type) = (node.Str("id") ?? "", node.Str("label") ?? "", node.Str("type"));
        var visualKind = Geometry.NodeVisualKind(node);
        var resolvedFill = fill ?? Geometry.ComponentFill.GetValueOrDefault(visualKind ?? "", "c-external");
        var resolvedAccent = accent ?? Geometry.ComponentText.GetValueOrDefault(visualKind ?? "", "t-muted");
        var (x, y, width, height) = box;
        var (rows, sigil) = (layout.Rows, layout.Sigil);
        var passport = new JsonObject
        {
            ["kind"] = type, ["sublabel"] = node.Str("sublabel"), ["tag"] = node.Str("tag"), ["context"] = context, ["drilldowns"] = layout.Drilldowns.DeepClone(),
            ["href"] = node["href"]?.DeepClone(),
        };
        foreach (var (key, value) in BrandMarks.BrandMetadataFor(brand) ?? []) passport[key] = value?.DeepClone();
        var bounds = $"x=\"{Js.Num(x)}\" y=\"{Js.Num(y)}\" width=\"{Js.Num(width)}\" height=\"{Js.Num(height)}\" rx=\"{Js.Num(rx)}\"";
        var brandMark = brand is null ? "" : BrandMarks.RenderBrandMark(brand, x + width - 22, y + Math.Min(6, (height - 16) / 2));
        var icon = Utils.RenderSemanticSigil(type ?? "", x + sigil.X, y + sigil.Y, icon: sigil.Icon, badgeSize: sigil.BadgeSize, tone: visualKind != type ? visualKind : null);
        var mark = layout.Drilldowns.Count > 0 ? SvgAttrs.RenderDrilldownMark(x - layout.DrilldownOffset, y, width, height) : "";

        static double ExtraHeight(CardRow row) => row.Leading * ((row.Parts?.Count ?? 1) - 1);
        Rect Avoid(CardRow row) => new(x + row.X, y + row.Y - row.Font * 1.1 - ExtraHeight(row) / 2, row.Advance, row.Font * 1.45 + ExtraHeight(row));
        // Leave the corner free for an inside change badge. On very short cards
        // even the top edge cuts into the first line, so move it just above.
        var gap = ChangeMarks.NodeBadgeClearance;
        var badgeBox = Avoid(rows.Title).Y < y + gap.Y ? box with { Y = y - gap.Y } : box;
        Pt? change = ChangeMarks.IsChangeMarked(node)
            ? ChangeMarks.NodeChangeBadgePos(badgeBox, rx, layout.TopInset, avoid: [.. rows.All.Select(row => (Rect?)Avoid(row))])
            : null;

        string Text(CardRow? row, string role, string cls, double? weight = null)
        {
            if (row is null) return "";
            // An edited or relabeled value must respect the same corner clearance.
            var limit = change is { } badge && Avoid(row).Y < badge.Y + gap.Y && x + row.X < badge.X + gap.X
                ? Math.Max(1, Math.Min(row.Limit, badge.X - gap.X - x - row.X)) : row.Limit;
            var fit = row.Length is not null || row.Advance > limit ? $" textLength=\"{Js.Num(limit)}\" lengthAdjust=\"spacingAndGlyphs\"" : "";
            var bold = weight is { } w ? $" font-weight=\"{Js.Num(w)}\"" : "";
            var content = row.Parts is { } parts
                ? string.Concat(parts.Select((part, i) => $"<tspan x=\"{Js.Num(x + row.X)}\" dy=\"{Js.Num(i > 0 ? row.Leading : -ExtraHeight(row) / 2)}\">{Utils.Esc(part)}</tspan>"))
                : Utils.Esc(row.Text);
            return $"<text {role} x=\"{Js.Num(x + row.X)}\" y=\"{Js.Num(y + row.Y)}\" class=\"{cls}\" font-size=\"{Js.Num(row.Font)}\"{bold} text-anchor=\"start\" data-card-width=\"{Js.Num(limit)}\"{fit}>{content}</text>";
        }

        var anchor = layout.Lines == 3 ? " data-detail-anchor=\"stack\""
            : rows.Sublabel is not null ? " data-detail-anchor=\"\"" : rows.Tag is not null ? " data-detail-anchor=\"tag\"" : "";
        var contents = string.Join("\n          ", new[]
        {
            SvgAttrs.FocusNodeTitle(label, passport),
            $"<rect {bounds} class=\"c-mask\"/>",
            $"<rect {bounds} class=\"{resolvedFill}\"{SvgAttrs.AnimateAttr(ctx.Meta!, "node", animationStep)} stroke-width=\"1.5\"/>{extra}",
            sigil.TitleAnchor ? $"<g data-sigil-anchor=\"\"{anchor}>{icon}</g>" : icon,
            brandMark,
            Text(rows.Step, $"data-node-step=\"\" data-detail=\"{stepDetail ?? (sigil.Icon == "none" ? "context" : "fine")}\"", resolvedAccent, 700),
            Text(rows.Title, "data-node-label=\"\"" + anchor, "t-primary", 600),
            Text(rows.Sublabel, "data-detail=\"context\"" + (layout.Lines == 3 ? anchor : ""), "t-muted"),
            Text(rows.Tag, "data-detail=\"fine\"", resolvedAccent),
            mark,
            change is { } at ? ChangeMarks.RenderChangeBadge(node, at.X, at.Y, fontSize: changeFontSize) : "",
        }.Where(part => part.Length > 0));
        return SvgAttrs.WrapSingleChildAnchor(
            $"        <g {SvgAttrs.FocusNodeAttrs(id, label, passport, ctx.Meta.Str("locale"), ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, node)} data-node-card=\"\">\n"
            + $"          {contents}\n"
            + "        </g>", layout.Drilldowns);
    }
}
