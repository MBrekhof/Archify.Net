using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// erd/erd-svg.mjs at v3.3.5.
sealed partial class ErdCompiler
{
    string RenderEntityColumnRows(Box entity)
    {
        var diffGutter = EntityDiffGutter(entity.Source);
        var nameX = AttributeNameX(entity, diffGutter);
        return string.Join("\n", entity.Source["attributes"].AsArrayOrEmpty().Select((attribute, index) =>
        {
            var rowTop = entity.Y + metrics.HeaderH + index * metrics.RowH;
            var baseline = rowTop + metrics.RowH - 5;
            // Each text repeats `data-detail="context"`: the Viewer's reader sizes the diagram from the texts that declare
            // the level themselves.
            var keyGlyph = RenderKeyGlyphs(attribute, entity.X + Layout.PadX + diffGutter, baseline);
            var typeText = AttributeTypeText(attribute);
            var changeBadge = ChangeMarks.RenderChangeBadge(attribute as JsonObject, entity.X + Layout.PadX + 7, baseline - 4, "row", ROW_CHANGE_BADGE_FONT);
            var nameFontSize = AttributeNameFont(entity, attribute, typeText, nameX);
            var type = typeText != ""
                ? $"<text data-detail=\"context\" x=\"{N(entity.X + entity.Width - Layout.PadX)}\" y=\"{N(baseline)}\" class=\"er-type\"{(Field(attribute, "previousType").Truthy() ? " data-er-type-change=\"\"" : "")} font-size=\"{N(Layout.TypeFont)}\" text-anchor=\"end\">{Utils.Esc(typeText)}</text>"
                : "";
            var zebra = index % 2 != 0
                ? $"<rect x=\"{N(entity.X + 4)}\" y=\"{N(rowTop + 1)}\" width=\"{N(entity.Width - 8)}\" height=\"{N(metrics.RowH - 2)}\" rx=\"4\" class=\"er-zebra\"/>"
                : "";
            var primary = KeyRoles(attribute).Contains("pk");
            return Utils.TrailingBlanks.Replace(
                $"          <g data-detail=\"context\" data-er-row=\"{N(index)}\"{ChangeMarks.ChangeItemAttrs(attribute as JsonObject)}>\n"
                + $"            <line x1=\"{N(entity.X)}\" y1=\"{N(rowTop)}\" x2=\"{N(entity.X + entity.Width)}\" y2=\"{N(rowTop)}\" class=\"c-grid er-row-rule\" stroke-width=\"0.5\"/>\n"
                + $"            {zebra}\n"
                + $"            {keyGlyph}\n"
                + $"            <text data-detail=\"context\" x=\"{N(nameX)}\" y=\"{N(baseline)}\" class=\"t-primary{(primary ? " er-name-pk" : "")}\" font-size=\"{N(nameFontSize)}\">{Utils.Esc(attribute.Str("name"))}</text>\n"
                + $"            {type}{(changeBadge != "" ? $"\n            {changeBadge}" : "")}\n"
                + "          </g>", "");
        }));
    }

    string RenderEntity(Box entity)
    {
        var header = entity.Y + metrics.HeaderH;
        var fit = EntityHeader(entity);
        var passport = new JsonObject { ["kind"] = "database" };
        if (entity.Source["sublabel"] is { } sublabel) passport["sublabel"] = sublabel.DeepClone();
        if (entity.Source["tag"] is { } tagNode) passport["tag"] = tagNode.DeepClone();
        passport["context"] = ctx.Locale.Translate(locale, "node.context.erd");
        var rows = RenderEntityColumnRows(entity);
        const double r = 8;
        var label = S(entity.Source.Str("label"));
        var tag = entity.Source["tag"].Truthy() ? Js.PrimitiveString(entity.Source["tag"]) : null;
        var badgePos = ChangeMarks.NodeChangeBadgePos(entity, rx: 8);
        var changeBadge = ChangeMarks.RenderChangeBadge(entity.Source, badgePos.X, badgePos.Y);
        return $"        <g {SvgAttrs.FocusNodeAttrs(entity.Id, label, passport, locale, ctx)}{EntityChangeAttrs(entity)} class=\"{HueClassOf(tag)}\">\n"
            + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
            + $"          <rect x=\"{N(entity.X)}\" y=\"{N(entity.Y)}\" width=\"{N(entity.Width)}\" height=\"{N(entity.Height)}\" rx=\"{N(r)}\" class=\"c-mask\"/>\n"
            + $"          <rect x=\"{N(entity.X)}\" y=\"{N(entity.Y)}\" width=\"{N(entity.Width)}\" height=\"{N(entity.Height)}\" rx=\"{N(r)}\" class=\"c-database er-table\"{SvgAttrs.AnimateAttr(meta, "node", entitySteps.Has(entity.Id) ? entitySteps.Get(entity.Id) : null)} stroke-width=\"1.2\"/>\n"
            + $"          <path class=\"er-table-header\" d=\"M {N(entity.X + r)} {N(entity.Y)} H {N(entity.X + entity.Width - r)} A {N(r)} {N(r)} 0 0 1 {N(entity.X + entity.Width)} {N(entity.Y + r)} V {N(header)} H {N(entity.X)} V {N(entity.Y + r)} A {N(r)} {N(r)} 0 0 1 {N(entity.X + r)} {N(entity.Y)} Z\"/>\n"
            + $"          <path class=\"er-table-cap\" d=\"M {N(entity.X + 12)} {N(entity.Y + 1.4)} H {N(entity.X + entity.Width - 12)}\" stroke-width=\"2.6\" stroke-linecap=\"round\" fill=\"none\"/>\n"
            + $"          {Utils.RenderSemanticSigil("database", entity.X + 8, entity.Y + 7, 14)}\n"
            + $"          <text data-node-label=\"\" x=\"{N(fit.LabelX)}\" y=\"{N(entity.Y + fit.LabelY)}\" class=\"t-primary er-title\" font-size=\"{N(fit.LabelFont ?? double.NaN)}\" font-weight=\"700\" text-anchor=\"middle\">{Utils.Esc(label)}</text>\n"
            + $"          <line x1=\"{N(entity.X)}\" y1=\"{N(header)}\" x2=\"{N(entity.X + entity.Width)}\" y2=\"{N(header)}\" class=\"c-grid er-header-rule\" stroke-width=\"1\"/>\n"
            + $"{rows}{(changeBadge != "" ? $"\n          {changeBadge}" : "")}\n"
            + "        </g>";
    }

    string RenderRelationshipPath(JsonObject relationship, int index)
    {
        // `arrowClassMap[k] || arrowClassMap.default`
        var cls = (Geometry.ArrowClassMap.TryGetValue(MarkerStyleOf(relationship), out var mapped) ? mapped : Geometry.ArrowClassMap["default"]).Path;
        var routed = relationshipPlan.PathFor(relationship);
        var d = BundledRelationshipD(routed, relationshipPlan.TrunkRunsFor(relationship));
        var strokeWidth = RelationshipStrokeWidth(relationship);
        return $"        <path {SvgAttrs.FocusEdgeAttrs(S(relationship.Str("from")), S(relationship.Str("to")), relationship.Str("label"), N(index), relationship.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, relationship)} data-er-ends=\"{string.Join(" ", RelationshipEnds(relationship))}\" data-composition-points=\"{Geometry.RoutePointsValue(routed.Points)}\" d=\"{d}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\" marker-start=\"url(#{CardinalityMarkerId(relationship, "from")})\" marker-end=\"url(#{CardinalityMarkerId(relationship, "to")})\"/>";
    }

    string RenderRelationshipLabel(JsonObject relationship, int index)
    {
        if (!relationship["label"].Truthy()) return "";
        // `const [lx, ly] = erLabelPoint(...)`: a collapsed route has no point and throws, as the destructuring does.
        var point = relationshipPlan.ErLabelPoint(relationship)!.Value;
        var box = RelationshipLabelBox(relationship, point);
        return $"        <g data-detail=\"context\" {SvgAttrs.FocusEdgeAttrs(S(relationship.Str("from")), S(relationship.Str("to")), relationship.Str("label"), N(index), relationship.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, relationship)} data-er-ends=\"{string.Join(" ", RelationshipEnds(relationship))}\">\n"
            + $"          <rect x=\"{N(box.X)}\" y=\"{N(box.Y)}\" width=\"{N(box.Width)}\" height=\"{N(box.Height)}\" rx=\"3\" class=\"c-mask\"/>\n"
            + $"          <text x=\"{N(point.X)}\" y=\"{N(box.Y + 10)}\" class=\"{Geometry.VariantAccent(relationship.Str("variant"))}\" font-size=\"{N(RELATIONSHIP_LABEL_FONT)}\" text-anchor=\"middle\">{ChangeMarks.RenderChangeEdgePrefix(relationship)}{Utils.Esc(relationship.Str("label"))}</text>\n"
            + "        </g>";
    }

    // A key swatch is the badge a field row draws; a relationship swatch is a short route meeting a table edge with the
    // marker's own glyph, ink and weight.
    static string LegendSwatch(LegendEntry entry)
    {
        if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } changeSwatch) return changeSwatch;
        var x = entry.X + entry.Lead;
        var centerY = entry.Baseline - 4;
        var hit = $"<rect class=\"er-legend-hit\" tabindex=\"0\" role=\"img\" aria-label=\"{Utils.Esc(entry.Label)}\" x=\"{N(x - 6)}\" y=\"{N(entry.Baseline - 15)}\" width=\"{N(entry.Width - entry.Lead + 12)}\" height=\"22\" rx=\"11\"/>";
        var divider = entry.Lead != 0 && entry.X > Layout.Margin
            ? $"<line x1=\"{N(entry.X - 4)}\" y1=\"{N(centerY - 8)}\" x2=\"{N(entry.X - 4)}\" y2=\"{N(centerY + 8)}\" class=\"er-legend-divider\" stroke-width=\"1\"/>"
            : "";
        if (KEY_KINDS.Contains(entry.Kind))
        {
            return $"{hit}<rect x=\"{N(x)}\" y=\"{N(entry.Baseline - 10)}\" width=\"{N(LEGEND_KEY_SWATCH)}\" height=\"13\" rx=\"3\" class=\"er-key-badge\" data-er-badge=\"{entry.Kind}\"/><text x=\"{N(x + LEGEND_KEY_SWATCH / 2)}\" y=\"{N(entry.Baseline)}\" class=\"{KeyAccent(entry.Kind)}\" text-anchor=\"middle\" font-size=\"{N(Layout.KeyFont)}\" font-weight=\"600\">{Utils.Esc(entry.Kind.ToUpperInvariant())}</text>";
        }
        var edgeX = x + LEGEND_END_SWATCH - 2;
        var glyph = CardinalityGlyphParts(entry.Kind == "optional" ? null : entry.Kind, entry.Kind == "optional");
        return $"{divider}{hit}<line x1=\"{N(x)}\" y1=\"{N(centerY)}\" x2=\"{N(edgeX)}\" y2=\"{N(centerY)}\" class=\"er-legend-route\" stroke-width=\"1.5\"/><line x1=\"{N(edgeX)}\" y1=\"{N(centerY - 7)}\" x2=\"{N(edgeX)}\" y2=\"{N(centerY + 7)}\" class=\"er-legend-edge\" stroke-width=\"2\"/><g class=\"er-legend-glyph\" transform=\"translate({N(edgeX - MARKER_TOE_X)} {N(centerY - 8)})\" style=\"stroke: var(--text-muted)\" stroke-width=\"1.75\" fill=\"none\">{string.Concat(glyph)}</g>";
    }

    // The ring a highlighted badge takes, in the ink of the role's own text.
    static readonly (string Kind, string Ring)[] KEY_RING = [("pk", "var(--database-stroke)"), ("fk", "var(--messagebus-stroke)"), ("uk", "var(--text-muted)")];

    static readonly string LEGEND_HOVER_RULES = string.Join("\n", KEY_RING.Select(entry =>
            $"          svg[data-erd-ui=\"cards\"]:has([data-legend-semantic-kind=\"{entry.Kind}\"]:is(:hover, :focus-within)) [data-er-row]:not(:has([data-er-badge=\"{entry.Kind}\"])) {{ opacity: .22; }}\n"
            + $"          svg[data-erd-ui=\"cards\"]:has([data-legend-semantic-kind=\"{entry.Kind}\"]:is(:hover, :focus-within)) [data-er-row] [data-er-badge=\"{entry.Kind}\"] {{ stroke: {entry.Ring}; stroke-width: 1.25; }}")
        // Most schemas carry one and many on every route, so the matching glyph itself takes the accent ink.
        .Concat(new (string Kind, string Marker)[] { ("one", "[id^=\"er-one\"]"), ("many", "[id^=\"er-many\"]"), ("optional", "[id*=\"-optional\"]") }.Select(entry =>
            $"          svg[data-erd-ui=\"cards\"]:has([data-legend-semantic-kind=\"{entry.Kind}\"]:is(:hover, :focus-within)) [data-er-ends]:not([data-er-ends~=\"{entry.Kind}\"]) {{ opacity: .12; }}\n"
            + $"          svg[data-erd-ui=\"cards\"]:has([data-legend-semantic-kind=\"{entry.Kind}\"]:is(:hover, :focus-within)) marker{entry.Marker} {{ stroke: var(--database-stroke) !important; stroke-width: 2.25; }}")));

    List<LegendObstacle> ErLegendObstacles(ErdPlan plan) =>
        Legend.RelationshipLegendObstacles(relationships.Cast<JsonNode?>(),
            pointsFor: (relationship, _) => RenderableRelationship(relationship) ? plan.PathFor(relationship).Points : [],
            labelRectFor: (relationship, _) => relationship["label"].Truthy() && RenderableRelationship(relationship) && !plan.CollapsedRoutes.Has(relationship)
                ? RelationshipLabelBox(relationship, plan.ErLabelPoint(relationship)!.Value)
                : (Rect?)null);

    LegendLayout RelationshipLegendLayout(ErdPlan plan, ErdScene current)
    {
        var relationshipObstacles = ErLegendObstacles(plan);
        double contentBottom = 0;   // Math.max(0, ...): NaN propagates
        foreach (var entity in current.Entities.Values) contentBottom = Math.Max(contentBottom, entity.Y + entity.Height);
        // :141-177. Removing the canvas can enable grid remeasurement. This probe uses the current table geometry, so only
        // verify the edit when that geometry stays fixed.
        bool CanRemoveViewBox() => ctx.Diagnostics.WithIsolatedRecording(() =>
        {
            if (!discoverFixes || gridOwnsGeometry) return false;
            var autoCanvas = AutoViewBox([.. current.Entities.Values], [], []);
            var autoScene = current with { ViewBox = autoCanvas };
            var canvas = new Rect(0, 0, autoCanvas[0], autoCanvas[1]);
            if (autoScene.DomainCaptions.Any(caption => !RectContains(canvas, caption))
                || autoScene.DomainGroups.Any(group => !RectContains(canvas, DomainBandBox(group.Members)))) return false;
            var autoPlan = BuildRelationshipPlan(autoScene);
            if (autoPlan.CollapsedRoutes.Count > 0) return false;
            var labelAndGlyphBoxes = new List<LabelRect>();
            foreach (var relationship in relationships.Where(RenderableRelationship))
            {
                var points = autoPlan.PathFor(relationship).Points;
                if (!RelationshipPathIsOrthogonal(autoPlan, relationship)) return false;
                var trunkWidth = autoPlan.TrunkRunsFor(relationship).Count > 0 ? DEFAULT_RELATIONSHIP_STROKE_WIDTH : 0;
                var halfStroke = Math.Max(RelationshipStrokeWidth(relationship), trunkWidth) / 2;
                if (!points.All(point => point.X >= halfStroke && point.X <= autoCanvas[0] - halfStroke
                    && point.Y >= halfStroke && point.Y <= autoCanvas[1] - halfStroke)) return false;
                labelAndGlyphBoxes.Add(LabelBox(relationship, CardinalityGlyphBox(points[0], autoPlan.ConnectionEndpointSide(relationship, "source"))));
                labelAndGlyphBoxes.Add(LabelBox(relationship, CardinalityGlyphBox(points[^1], autoPlan.ConnectionEndpointSide(relationship, "target"))));
                if (relationship["label"].Truthy())
                    labelAndGlyphBoxes.Add(LabelBox(relationship, RelationshipLabelBox(relationship, autoPlan.ErLabelPoint(relationship)!.Value)));
            }
            if (Geometry.CollectLabelCanvasOverflow(labelAndGlyphBoxes, autoCanvas, 0).Count > 0
                || !ctx.Diagnostics.WithRecordingSuppressed(() => ValidateEr(autoPlan, autoScene, probe: true))
                || DesktopReadability.PredictedFixedWidthOverflow(autoCanvas[0], autoCanvas[1], "intrinsic-height", "erd") is not null) return false;
            return Legend.MeasureLegend(ctx.Diagnostics, legendEntries,
                    LegendLayoutFor(autoCanvas[0], autoCanvas[1], contentBottom, ErLegendObstacles(autoPlan), "hide") with { FixedViewBox = null }) is not null
                && (qualityProfile != "showcase"
                    || DesktopReadability.MeetsDesktopReadabilityFloor(autoCanvas[0], autoCanvas[1],
                        MinimumErSourceTextPx(autoScene.Entities, autoScene.DomainGroups), READER_MINIMUM_TEXT_PX));
        });
        return LegendLayoutFor(current.ViewBox[0], current.ViewBox[1], contentBottom, relationshipObstacles, canRemoveViewBox: CanRemoveViewBox);
    }

    // A glyph or label box as collectLabelCanvasOverflow reads it (only its rect counts).
    static LabelRect LabelBox(JsonObject relationship, Rect rect) =>
        new() { Relation = relationship, X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height };

    public string RenderLegend() =>
        Legend.RenderLegend(ctx, legendEntries, RelationshipLegendLayout(relationshipPlan, scene) with
        {
            FixedMinimumTextPx = meta["viewBox"].Truthy() ? MinimumErSourceTextPx(scene.Entities, scene.DomainGroups) : null,
            OnFixedLegendFailure = (diagnostic, height, _) =>
            {
                if (!discoverFixes || !WithinSceneRepairBudget(scene)) return diagnostic;
                var verify = SceneProbe(false);
                ReferenceRepair.AddFixedLegendRepair(er, diagnostic, height, verify.Verify);
                return diagnostic;
            },
        }, LegendSwatch, locale, labelClass: "t-primary", labelWeight: 600);

    public string RenderSvg()
    {
        // An automatic canvas declares its height as intrinsic so the reader scrolls instead of shrinking the tables; an
        // authored meta.viewBox stays authoritative.
        var readerFit = meta["viewBox"].Truthy() ? "" : " data-reader-fit=\"intrinsic-height\"";
        var readerMinimumText = meta["viewBox"].Truthy() ? "" : $" data-reader-min-text=\"{N(READER_MINIMUM_TEXT_PX)}\"";
        var sb = new StringBuilder();
        sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" {SvgAttrs.SvgRootAttrs(ctx)} data-erd-ui=\"cards\"{readerFit}{readerMinimumText}>\n");
        sb.Append(SvgAttrs.SvgAccessibleText(ctx, "erd")).Append('\n');
        sb.Append(Utils.RenderDefinitions(RenderCardinalityDefs())).Append('\n');
        sb.Append("        <style>\n");
        sb.Append(string.Join("\n", DOMAIN_HUES.Select(hue => $"          svg[data-erd-ui=\"cards\"] .er-hue-{hue} {{ --er-hue: var(--{hue}-stroke); --er-wash: var(--{hue}-fill); }}"))).Append('\n');
        if (changeReview.Active)
        {
            sb.Append("          svg[data-erd-ui=\"cards\"] [data-domain-band] { --er-hue: var(--text-dim); --er-wash: color-mix(in srgb, var(--text-dim) 10%, var(--mask)); }\n");
            sb.Append("          svg[data-erd-ui=\"cards\"] [data-node-id][data-change-context] { --er-hue: var(--text-dim); --er-wash: color-mix(in srgb, var(--text-dim) 8%, var(--mask)); }\n");
            sb.Append("          svg[data-erd-ui=\"cards\"] [data-node-id][data-change=\"added\"] { --er-hue: var(--backend-stroke); --er-wash: color-mix(in srgb, var(--backend-stroke) 14%, var(--mask)); }\n");
            sb.Append("          svg[data-erd-ui=\"cards\"] [data-node-id][data-change=\"modified\"] { --er-hue: var(--cloud-stroke); --er-wash: color-mix(in srgb, var(--cloud-stroke) 15%, var(--mask)); }\n");
            sb.Append("          svg[data-erd-ui=\"cards\"] [data-node-id][data-change=\"removed\"] { --er-hue: var(--security-stroke); --er-wash: color-mix(in srgb, var(--security-stroke) 9%, var(--mask)); }\n");
        }
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-band { fill: color-mix(in srgb, var(--er-hue) 4%, transparent); stroke: color-mix(in srgb, var(--er-hue) 20%, transparent); stroke-dasharray: none; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-band-pill { fill: var(--er-wash); stroke: color-mix(in srgb, var(--er-hue) 30%, transparent); stroke-width: .8; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-band-label { fill: var(--er-hue); letter-spacing: .08em; text-transform: uppercase; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-table { fill: var(--mask); stroke: color-mix(in srgb, var(--er-hue) 34%, var(--lane-stroke)); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-table-header { fill: var(--er-wash); stroke: none; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-table-cap { stroke: var(--er-hue); pointer-events: none; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-header-rule { stroke: color-mix(in srgb, var(--er-hue) 30%, var(--lane-stroke)); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] [class*=\"er-hue-\"] .semantic-sigil { color: var(--er-hue); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-row-rule { stroke-opacity: 0; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-zebra { fill: color-mix(in srgb, var(--er-hue) 6%, transparent); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-name-pk { font-weight: 700; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-type { fill: var(--text-muted); opacity: .86; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-key-badge { fill: var(--database-fill); stroke: none; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-key-badge[data-er-badge=\"fk\"] { fill: var(--messagebus-fill); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-key-badge[data-er-badge=\"uk\"] { fill: none; stroke: var(--lane-stroke); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-key-badge + text { text-anchor: middle; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] [data-legend] text.t-primary { fill: var(--text); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] [data-legend] > text.t-primary { fill: var(--text-muted); font-size: 10px; letter-spacing: .08em; text-transform: uppercase; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-legend-hit { fill: transparent; transition: fill .15s; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-legend-hit:focus { outline: none; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-legend-hit:focus-visible { stroke: var(--database-stroke); stroke-width: 1.5; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] [data-legend-semantic-kind]:is(:hover, :focus-within) .er-legend-hit { fill: var(--database-fill); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] [data-legend-semantic-kind]:is(:hover, :focus-within) .er-legend-glyph { stroke: var(--database-stroke) !important; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-legend-route { stroke: var(--text-muted); stroke-opacity: .55; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-legend-edge { stroke: var(--lane-stroke); stroke-linecap: round; }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] .er-legend-divider { stroke: var(--lane-stroke); }\n");
        sb.Append("          svg[data-erd-ui=\"cards\"] [data-er-row], svg[data-erd-ui=\"cards\"] [data-er-ends] { transition: opacity .15s; }\n");
        sb.Append(LEGEND_HOVER_RULES).Append('\n');
        sb.Append("          @media (prefers-reduced-motion: reduce) { svg[data-erd-ui=\"cards\"] * { transition: none !important; } }\n");
        sb.Append("        </style>\n");
        sb.Append('\n');
        sb.Append("        <!-- Background Grid -->\n");
        sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
        sb.Append('\n');
        sb.Append("        <!-- Domain bands (behind the routes so a channel is never washed out) -->\n");
        sb.Append(RenderDomainBands()).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Bundled relationship trunks (under the branches: a bus runs close\n");
        sb.Append("             to the shared side, so a cardinality glyph that reaches further out\n");
        sb.Append("             has to stay readable over it, and the ring's mask has to be able to\n");
        sb.Append("             punch through) -->\n");
        sb.Append(BundledTrunkPaths()).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Relationship paths (before entities for correct z-order) -->\n");
        sb.Append(string.Join("\n", relationships.Select((relationship, index) => RenderableRelationship(relationship) ? RenderRelationshipPath(relationship, index) : "").Where(Truthy))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Entities -->\n");
        sb.Append(string.Join("\n\n", entities.Values.Select(RenderEntity))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Relationship labels -->\n");
        sb.Append(string.Join("\n", relationships.Select((relationship, index) => RenderableRelationship(relationship) ? RenderRelationshipLabel(relationship, index) : "").Where(Truthy))).Append('\n');
        sb.Append('\n');
        sb.Append("        <!-- Legend -->\n");
        sb.Append(RenderLegend()).Append('\n');
        sb.Append("      </svg>");
        return sb.ToString();
    }
}
