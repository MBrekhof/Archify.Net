using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net;

// erd/erd-layout.mjs at v3.5.0: measure, place and size the scene. The module's shared locals are the compiler's fields; its
// closures that later modules read are members.
sealed partial class ErdCompiler
{
    // `layout` (:79-92); the report prints it in this key order.
    static class Layout
    {
        public const double Margin = 24;
        public const double LegendH = 34;
        public const double PadX = 12;
        public const double KeyWidth = 30;
        public const double KeyFont = 9;
        public const double HeaderFont = 13;
        public const double HeaderFontMinimum = 10;
        public const double RowFont = 11;
        public const double RowFontMinimum = 9;
        public const double TypeFont = 10.5;
        public const double TypeFontMinimum = 9;
        public const double MinRelationshipLength = 24;

        public static JsonObject ToJson() => new()
        {
            ["margin"] = Margin, ["legendH"] = LegendH, ["padX"] = PadX, ["keyWidth"] = KeyWidth, ["keyFont"] = KeyFont,
            ["headerFont"] = HeaderFont, ["headerFontMinimum"] = HeaderFontMinimum, ["rowFont"] = RowFont, ["rowFontMinimum"] = RowFontMinimum,
            ["typeFont"] = TypeFont, ["typeFontMinimum"] = TypeFontMinimum, ["minRelationshipLength"] = MinRelationshipLength,
        };
    }

    const double READER_MINIMUM_TEXT_PX = 7.5;
    const double ENTITY_OVERLAP_PADDING = 0;

    // ---- Key badges (:94-141) ------------------------------------------------------
    // KEY_ACCENT[role] || 't-muted'.
    static string? KeyAccent(string role) => role switch { "pk" => "t-database", "fk" => "t-messagebus", "uk" => "t-muted", _ => null };
    const double KEY_BADGE_W = 22;
    const double KEY_BADGE_GAP = 3;
    const double KEY_BADGE_INSET = 2;
    const double DOMAIN_CAPTION_FONT = 9;
    const double ROW_CHANGE_BADGE_FONT = 9;
    const double KEY_ROLE_GAP = 5;

    // A role or a list of roles; a role named twice still draws once (`[...new Set(roles)]`).
    static List<string> KeyRoles(JsonNode? attribute)
    {
        var key = attribute is JsonObject a ? a["key"] : null;
        IEnumerable<string> roles = key is JsonValue v && v.GetValueKind() == JsonValueKind.String
            ? [v.GetValue<string>()]
            : key.AsArrayOrEmpty().Select(Js.PrimitiveString);
        var unique = new JsSet<string>();
        foreach (var role in roles) unique.Add(role);
        return [.. unique];
    }

    static double KeyGlyphWidth(List<string> roles) =>
        roles.Count == 0 ? 0 : roles.Count * KEY_BADGE_W + (roles.Count - 1) * KEY_BADGE_GAP - KEY_BADGE_INSET;

    static double KeyColumnWidth(JsonObject entity)
    {
        double widest = 0;
        foreach (var attribute in entity["attributes"].AsArrayOrEmpty()) widest = Math.Max(widest, KeyGlyphWidth(KeyRoles(attribute)));
        return Math.Max(Layout.KeyWidth, widest != 0 ? widest + KEY_ROLE_GAP : 0);
    }

    static string RenderKeyBadge(string role, double x, double baseline) =>
        $"<rect x=\"{N(x)}\" y=\"{N(baseline - 10)}\" width=\"{N(KEY_BADGE_W)}\" height=\"13\" rx=\"3\" class=\"er-key-badge\" data-er-badge=\"{Utils.Esc(role)}\"/><text data-detail=\"context\" x=\"{N(x + KEY_BADGE_W / 2)}\" y=\"{N(baseline)}\" class=\"{KeyAccent(role) ?? "t-muted"}\" font-size=\"{N(Layout.KeyFont)}\" font-weight=\"600\">{Utils.Esc(role.ToUpperInvariant())}</text>";

    static string RenderKeyGlyphs(JsonNode? attribute, double x0, double baseline) =>
        string.Concat(KeyRoles(attribute).Select((role, index) => RenderKeyBadge(role, x0 - KEY_BADGE_INSET + index * (KEY_BADGE_W + KEY_BADGE_GAP), baseline)));

    // ---- Rows (:17-71, :157-169) -----------------------------------------------------
    static string AttributeTypeText(JsonNode? attribute)
    {
        if (!Field(attribute, "type").Truthy()) return "";
        return Field(attribute, "previousType").Truthy() ? $"{attribute.Str("previousType")} → {attribute.Str("type")}" : attribute.Str("type") ?? "";
    }

    static JsonNode? Field(JsonNode? item, string key) => (item as JsonObject)?[key];

    static double RowTextWidth(JsonNode? attribute)
    {
        var nameWidth = Utils.TextUnits(attribute.Str("name")) * NodeTextFit.WidthFactor * Layout.RowFont;
        var typeWidth = Utils.TextUnits(AttributeTypeText(attribute)) * NodeTextFit.WidthFactor * Layout.TypeFont;
        return nameWidth + (JsTruthy(typeWidth) ? typeWidth + 8 : 0);
    }

    static double EntityDiffGutter(JsonObject entity) =>
        entity["attributes"].AsArrayOrEmpty().Any(attribute => ChangeMarks.IsChangeMarked(attribute as JsonObject)) ? 18 : 0;

    static double RowInsets(JsonObject entity) => Layout.PadX * 2 + EntityDiffGutter(entity) + KeyColumnWidth(entity);

    static double AttributeNameX(Box entity) => AttributeNameX(entity, EntityDiffGutter(entity.Source));
    static double AttributeNameX(Box entity, double diffGutter) => entity.X + Layout.PadX + diffGutter + KeyColumnWidth(entity.Source);

    static double AttributeNameFont(Box entity, JsonNode? attribute, string typeText, double nameX)
    {
        var typeSpace = typeText != "" ? Utils.TextUnits(typeText) * Layout.TypeFont * NodeTextFit.WidthFactor : 0;
        var available = Math.Max(40, entity.X + entity.Width - Layout.PadX - typeSpace - (JsTruthy(typeSpace) ? 8 : 0) - nameX);
        return TextFit.FittedNodeFontSize(attribute.Str("name"), available + NodeTextFit.HorizontalPadding, Layout.RowFont, Layout.RowFontMinimum);
    }

    sealed record EntityHeaderFit(bool Problem, double TitleWidth, double? RequiredEntityWidth = null, double? LabelFont = null, double LabelY = 0, double LabelX = 0);

    // The header carries one string: the table title. A domain that earns a band is named by the band, and a tagged table
    // the renderer cannot band is refused outright, so nothing depends on the header to carry a name.
    static EntityHeaderFit EntityHeader(Box entity)
    {
        const double titleInset = 30;
        var label = entity.Source.Str("label");
        var titleWidth = entity.Width - titleInset - Layout.PadX;
        var labelFont = TextFit.FittedNodeFontSize(label, titleWidth + NodeTextFit.HorizontalPadding, Layout.HeaderFont, Layout.HeaderFontMinimum);
        var labelWidth = Utils.TextUnits(label) * labelFont * NodeTextFit.WidthFactor;
        if (labelWidth > titleWidth) return new(true, titleWidth, RequiredEntityWidth: Math.Ceiling(titleInset + labelWidth + Layout.PadX));
        // Centered on the table's own center line, held inside the interval between the sigil porch and the right padding.
        var leftEdge = entity.X + titleInset;
        var rightEdge = leftEdge + titleWidth;
        var labelX = Js.Round(Math.Min(Math.Max(entity.X + entity.Width / 2, leftEdge + labelWidth / 2), rightEdge - labelWidth / 2) * 10) / 10;
        return new(false, titleWidth, LabelFont: labelFont, LabelY: 19, LabelX: labelX);
    }

    double MinimumErSourceTextPx(JsMap<string, Box> tables, List<DomainGroup> groups)
    {
        var minimumFont = groups.Count > 0 ? DOMAIN_CAPTION_FONT : double.PositiveInfinity;
        if (relationships.Where(RenderableRelationship).Any(relationship => relationship["label"].Truthy())) minimumFont = Math.Min(minimumFont, RELATIONSHIP_LABEL_FONT);
        foreach (var table in tables.Values)
        {
            // An overfull header on another table has no fitted label font.
            minimumFont = Math.Min(minimumFont, EntityHeader(table).LabelFont ?? double.PositiveInfinity);
            var nameX = AttributeNameX(table);
            foreach (var attribute in table.Source["attributes"].AsArrayOrEmpty())
            {
                var typeText = AttributeTypeText(attribute);
                minimumFont = Math.Min(minimumFont, AttributeNameFont(table, attribute, typeText, nameX));
                if (typeText != "") minimumFont = Math.Min(minimumFont, Layout.TypeFont);
                if (KeyRoles(attribute).Count > 0) minimumFont = Math.Min(minimumFont, Layout.KeyFont);
                if (ChangeMarks.IsChangeMarked(attribute as JsonObject)) minimumFont = Math.Min(minimumFont, ROW_CHANGE_BADGE_FONT);
            }
        }
        return minimumFont;
    }

    // ---- Relationship labels -------------------------------------------------------
    const double RELATIONSHIP_LABEL_FONT = 9;
    const double RELATIONSHIP_LABEL_ADVANCE = 0.62;
    static double RelationshipLabelWidth(string? label, JsonObject? relationship) =>
        Math.Max(30, Utils.TextUnits(label) * RELATIONSHIP_LABEL_FONT * RELATIONSHIP_LABEL_ADVANCE + 10) + ChangeMarks.ChangeEdgeLabelExtraWidth(relationship);
    const double LABEL_GLYPH_CLEARANCE = MARKER_GLYPH_WIDTH + 4;
    static double LabelGap(JsonObject edge) =>
        edge["label"].Truthy() ? Math.Ceiling(RelationshipLabelWidth(edge.Str("label"), edge) + LABEL_GLYPH_CLEARANCE * 2) : 0;

    // ---- Domain bands (:236-372) ---------------------------------------------------
    const double DOMAIN_PAD_X = 12;
    const double DOMAIN_PAD_TOP = 18;
    const double DOMAIN_PAD_BOTTOM = 8;
    const double DOMAIN_CAPTION_GAP = 4;
    static readonly string[] DOMAIN_HUES = ["database", "frontend", "backend", "cloud", "messagebus", "security"];

    sealed record DomainGroup(string Tag, List<Box> Members);
    sealed record UnlabelableDomain(string Tag, List<Box> Members, string Reason, List<string> OffGrid);

    // `layoutScene`'s value (:634-644). rebuildScene builds the width-repair candidates.
    sealed record ErdScene(List<GridEntity> MeasuredEntities, Bands? Bands, JsMap<string, Box> Entities, List<DomainGroup> DomainGroups,
        List<Rect> DomainCaptions, double[] ViewBox);

    static bool PlacedByGrid(Box entity) =>
        IsInteger(entity.Source.Num("row")) && IsInteger(entity.Source.Num("col")) && entity.Source["pos"] is not JsonArray { Count: 2 };

    static string CellKey(Box entity) => $"{N(entity.Source.Num("row") ?? double.NaN)}:{N(entity.Source.Num("col") ?? double.NaN)}";

    // Every cell of the members' bounding box holds one of them.
    bool GridRunIsContiguous(List<Box> members)
    {
        var cells = new JsSet<string>();
        foreach (var entity in members) cells.Add(CellKey(entity));
        if (cells.Count != members.Count) return false;
        // A table that spans both columns of a flowed domain fills two cells.
        var spanning = flow ? members.Where(entity => entity.Source.Num("span") == 2).ToList() : [];
        foreach (var entity in spanning)
        {
            var second = $"{N(entity.Source.Num("row")!.Value)}:1";
            if (cells.Has(second)) return false;
            cells.Add(second);
        }
        double minCol = double.PositiveInfinity, maxCol = double.NegativeInfinity, minRow = double.PositiveInfinity, maxRow = double.NegativeInfinity;
        foreach (var entity in members)
        {
            var col = entity.Source.Num("col")!.Value;
            var row = entity.Source.Num("row")!.Value;
            minCol = Math.Min(minCol, col); maxCol = Math.Max(maxCol, col);
            minRow = Math.Min(minRow, row); maxRow = Math.Max(maxRow, row);
        }
        if (spanning.Count > 0) { minCol = Math.Min(minCol, 1); maxCol = Math.Max(maxCol, 1); }
        var spans = fan is not null && minCol != maxCol ? members.Count(member => fan.Spans.Contains(member.Source.Num("row")!.Value)) : 0;
        return cells.Count + spans == (maxCol - minCol + 1) * (maxRow - minRow + 1);
    }

    static Rect DomainBandBox(List<Box> members)
    {
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        foreach (var entity in members)
        {
            minX = Math.Min(minX, entity.X);
            minY = Math.Min(minY, entity.Y);
            maxX = Math.Max(maxX, entity.X + entity.Width);
            maxY = Math.Max(maxY, entity.Y + entity.Height);
        }
        return new Rect(minX - DOMAIN_PAD_X, minY - DOMAIN_PAD_TOP, maxX - minX + DOMAIN_PAD_X * 2, maxY - minY + DOMAIN_PAD_TOP + DOMAIN_PAD_BOTTOM);
    }

    static Pt DomainBandCaption(Rect box) => new(box.X + 10, box.Y + 13);

    static Rect DomainCaptionRect(Rect box, string tag) =>
        new(DomainBandCaption(box).X - 2, box.Y - 7, DomainCaptionWidth(tag), 15);

    static double DomainCaptionWidth(string? tag) => Math.Ceiling(Utils.TextUnits(tag) * (DOMAIN_CAPTION_FONT * NodeTextFit.WidthFactor + 0.8) + 14);

    static bool RectContains(Rect outer, Rect inner)
    {
        const double epsilon = 1e-9;
        return outer.X <= inner.X + epsilon && outer.Y <= inner.Y + epsilon
            && outer.X + outer.Width + epsilon >= inner.X + inner.Width && outer.Y + outer.Height + epsilon >= inner.Y + inner.Height;
    }

    string HueClassOf(string? tag) => $"er-hue-{(Truthy(tag) && domainHue.Has(tag!) ? domainHue.Get(tag!) : "database")}";

    string RenderDomainBands()
    {
        if (domainGroups.Count == 0) return "";
        return string.Join("\n", domainGroups.Select(group =>
        {
            var box = DomainBandBox(group.Members);
            var caption = DomainBandCaption(box);
            var pill = DomainCaptionRect(box, group.Tag);
            return $"        <g data-domain-band=\"{Utils.Esc(group.Tag)}\" class=\"{HueClassOf(group.Tag)}\">\n"
                + $"          <rect x=\"{N(box.X)}\" y=\"{N(box.Y)}\" width=\"{N(box.Width)}\" height=\"{N(box.Height)}\" rx=\"12\" class=\"c-lane er-band\" stroke-width=\"1\"/>\n"
                + $"          <rect x=\"{N(pill.X)}\" y=\"{N(pill.Y)}\" width=\"{N(pill.Width)}\" height=\"{N(pill.Height)}\" rx=\"7.5\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(pill.X)}\" y=\"{N(pill.Y)}\" width=\"{N(pill.Width)}\" height=\"{N(pill.Height)}\" rx=\"7.5\" class=\"er-band-pill\"/>\n"
                + $"          <text data-domain-label=\"\" x=\"{N(caption.X + 5)}\" y=\"{N(box.Y + 3.6)}\" class=\"t-muted er-band-label\" font-size=\"{N(DOMAIN_CAPTION_FONT)}\" font-weight=\"700\">{Utils.Esc(group.Tag)}</text>\n"
                + "        </g>";
        }));
    }

    // ---- Cardinality (:383-498) ----------------------------------------------------
    const double MARKER_GLYPH_WIDTH = ErdGrid.MARKER_GLYPH_WIDTH;
    const double MARKER_TOE_X = 22;
    const double MARKER_APEX_X = 8;
    const double MARKER_CIRCLE_X = 3.5;
    const double MARKER_HEIGHT = 14;
    const double MARKER_STROKE_WIDTH = 1.75;

    static string CardinalityOf(JsonObject relationship, string endpoint)
    {
        var value = endpoint == "from" ? relationship.Str("fromCardinality") : relationship.Str("toCardinality");
        if (value is "one" or "many") return value;
        return endpoint == "from" ? "many" : "one";
    }

    static bool OptionalOf(JsonObject relationship, string endpoint) =>
        relationship.Bool(endpoint == "from" ? "fromOptional" : "toOptional") == true;

    // `identifying: false` owns the dash; otherwise `variant ?? 'default'` (an empty string stays empty).
    static string MarkerStyleOf(JsonObject relationship)
    {
        if (relationship.Bool("identifying") == false) return "dashed";
        return relationship.Str("variant") ?? "default";
    }

    static string CardinalityMarkerId(JsonObject relationship, string endpoint) =>
        $"er-{CardinalityOf(relationship, endpoint)}{(OptionalOf(relationship, endpoint) ? "-optional" : "")}-{(endpoint == "from" ? "start" : "end")}"
        + (ChangeMarks.ChangeStrokeVar(relationship) is not null ? $"-change-{relationship.Str("change")}" : "");

    static List<string> CardinalityGlyphParts(string? cardinality, bool optional, bool mirror = false)
    {
        double Flip(double x) => mirror ? MARKER_TOE_X - x : x;
        var parts = new List<string>();
        if (cardinality == "many")
            parts.Add($"<path d=\"M {N(Flip(MARKER_APEX_X))} 8 L {N(Flip(MARKER_TOE_X))} 1 M {N(Flip(MARKER_APEX_X))} 8 L {N(Flip(MARKER_TOE_X))} 8 M {N(Flip(MARKER_APEX_X))} 8 L {N(Flip(MARKER_TOE_X))} 15\"/>");
        else if (cardinality == "one")
            parts.Add($"<path d=\"M {N(Flip(17))} 1 L {N(Flip(17))} 15\"/>");
        if (optional)
        {
            parts.Add($"<circle cx=\"{N(Flip(MARKER_CIRCLE_X))}\" cy=\"8\" r=\"2.6\" class=\"c-mask\"/>");
            parts.Add($"<circle cx=\"{N(Flip(MARKER_CIRCLE_X))}\" cy=\"8\" r=\"2.6\"/>");
        }
        return parts;
    }

    static string CardinalityMarkerMarkup(string id, string cardinality, bool optional, bool mirror, string strokeVar = "--text-muted")
    {
        var refX = mirror ? 0 : MARKER_TOE_X;
        return $"          <marker id=\"{Utils.Esc(id)}\" markerWidth=\"{N(MARKER_GLYPH_WIDTH)}\" markerHeight=\"18\" refX=\"{N(refX)}\" refY=\"8\" orient=\"auto\" markerUnits=\"userSpaceOnUse\" class=\"a-default\" style=\"stroke: var({strokeVar})\" stroke-width=\"{N(MARKER_STROKE_WIDTH)}\">\n"
            + $"            {string.Join("\n            ", CardinalityGlyphParts(cardinality, optional, mirror))}\n"
            + "          </marker>";
    }

    string RenderCardinalityDefs()
    {
        static string Flag(bool optional) => optional ? "true" : "false";
        var used = new JsSet<string>();
        foreach (var relationship in relationships)
        {
            used.Add($"{CardinalityOf(relationship, "from")}|{Flag(OptionalOf(relationship, "from"))}|start");
            used.Add($"{CardinalityOf(relationship, "to")}|{Flag(OptionalOf(relationship, "to"))}|end");
        }
        var markup = new List<string>();
        foreach (var cardinality in new[] { "one", "many" })
            foreach (var optional in new[] { false, true })
                foreach (var end in new[] { "start", "end" })
                {
                    if (!used.Has($"{cardinality}|{Flag(optional)}|{end}")) continue;
                    markup.Add(CardinalityMarkerMarkup($"er-{cardinality}{(optional ? "-optional" : "")}-{end}", cardinality, optional, end == "start"));
                }
        // One recoloured marker per changed id, in first-use order (`new Map()`).
        var changed = new JsMap<string, string>();
        foreach (var relationship in relationships)
        {
            if (ChangeMarks.ChangeStrokeVar(relationship) is not { } strokeVar) continue;
            foreach (var endpoint in new[] { "from", "to" })
            {
                var id = CardinalityMarkerId(relationship, endpoint);
                if (changed.Has(id)) continue;
                changed.Set(id, CardinalityMarkerMarkup(id, CardinalityOf(relationship, endpoint), OptionalOf(relationship, endpoint), endpoint == "from", strokeVar));
            }
        }
        markup.AddRange(changed.Values);
        if (markup.Count == 0) return "";
        return $"\n          <!-- Cardinality symbols -->\n{string.Join("\n", markup)}";
    }

    // ---- Legend (:500-612) ---------------------------------------------------------
    static readonly string[] LEGEND_KINDS = ["pk", "fk", "uk", "one", "many", "optional"];
    static readonly HashSet<string> KEY_KINDS = new(StringComparer.Ordinal) { "pk", "fk", "uk" };   // lookup only
    const double LEGEND_BASELINE_GAP = 16;
    const double LEGEND_FONT_SIZE = 10;
    const double LEGEND_KEY_SWATCH = 22;
    const double LEGEND_END_SWATCH = 30;
    const double LEGEND_GROUP_LEAD = 10;

    static List<string> RelationshipEnds(JsonObject relationship)
    {
        var ends = new JsSet<string>();
        ends.Add(CardinalityOf(relationship, "from"));
        ends.Add(CardinalityOf(relationship, "to"));
        if (OptionalOf(relationship, "from") || OptionalOf(relationship, "to")) ends.Add("optional");
        return [.. ends];
    }

    // `legendLayout(width, height, { obstacles, unfit, contentBottom, canRemoveViewBox })`.
    LegendLayout LegendLayoutFor(double width, double height, double contentBottom, IReadOnlyList<LegendObstacle>? obstacles = null, string unfit = "error",
        Func<bool>? canRemoveViewBox = null) =>
        new(X: Layout.Margin, BaselineY: height - LEGEND_BASELINE_GAP, Width: width - Layout.Margin * 2, FontSize: LEGEND_FONT_SIZE,
            MinTitleY: contentBottom + 8, Obstacles: obstacles ?? [], Unfit: unfit, DiagramType: "erd")
        {
            FixedViewBox = meta["viewBox"] is JsonArray authored ? [Elem(authored, 0), Elem(authored, 1)] : null,
            QualityProfile = qualityProfile,
            CanRemoveViewBox = canRemoveViewBox,
        };

    double[] SizeAutoCanvas(double initialWidth, double maxY)
    {
        var width = initialWidth;
        var footprint = Legend.LegendFootprint(legendEntries, Math.Max(1, width - Layout.Margin * 2));
        if (footprint.MinWidth > width - Layout.Margin * 2)
        {
            width = Math.Ceiling(footprint.MinWidth + Layout.Margin * 2);
            footprint = Legend.LegendFootprint(legendEntries, width - Layout.Margin * 2);
        }
        var height = Math.Ceiling(maxY + Layout.Margin + Layout.LegendH + footprint.ExtraHeight);
        for (var attempt = 0; attempt < 4; attempt += 1)
        {
            if (Legend.MeasureLegend(ctx.Diagnostics, legendEntries, LegendLayoutFor(width, height, maxY, unfit: "hide")) is not null) break;
            height += Layout.LegendH;
        }
        return [width, height];
    }

    double[] AutoViewBox(IReadOnlyList<Box> tables, List<DomainGroup> groups, List<Rect> captions)
    {
        double maxX = 0, maxY = 0;   // Math.max(0, ...): NaN propagates
        foreach (var entity in tables)
        {
            maxX = Math.Max(maxX, entity.X + entity.Width);
            maxY = Math.Max(maxY, entity.Y + entity.Height);
        }
        var @base = SizeAutoCanvas(Math.Ceiling(maxX + Layout.Margin), maxY);
        if (!showcaseQuality || groups.Count == 0) return @base;
        var domainRight = @base[0];
        foreach (var group in groups)
        {
            var band = DomainBandBox(group.Members);
            domainRight = Math.Max(domainRight, Math.Ceiling(band.X + band.Width + 4));
        }
        foreach (var caption in captions) domainRight = Math.Max(domainRight, Math.Ceiling(caption.X + caption.Width + Layout.Margin));
        if (domainRight <= @base[0]) return @base;
        var grown = SizeAutoCanvas(domainRight, maxY);
        return DesktopReadability.MeetsDesktopReadabilityFloor(grown[0], grown[1], MinimumErSourceTextPx(entities, groups), READER_MINIMUM_TEXT_PX)
            ? grown : @base;
    }

    ErdScene LayoutScene(List<GridEntity> measured, Bands? placedBands, JsMap<string, Box> placed, List<DomainGroup> groups)
    {
        var captions = groups.Select(group => DomainCaptionRect(DomainBandBox(group.Members), group.Tag)).ToList();
        return new(measured, placedBands, placed, groups, captions,
            meta["viewBox"] is JsonArray authored ? [Elem(authored, 0), Elem(authored, 1)] : AutoViewBox([.. placed.Values], groups, captions));
    }

    // The scene's canvas as upstream's evidence prints it: the authored array itself, or the automatic one.
    JsonNode ViewBoxJson(double[] canvas) => meta["viewBox"] is JsonArray authored ? authored.DeepClone() : new JsonArray(canvas[0], canvas[1]);

    // ---- Measure and place ---------------------------------------------------------
    static GridEntity MeasureEntity(JsonObject entity, ErGrid? grid, bool growRows, FanLayout? hubOf = null)
    {
        var width = ErdGrid.ResolvedEntityWidth(GridEntity.From(entity, 0), grid);
        if (growRows && !entity.ContainsKey("width"))
        {
            var widestRow = entity["attributes"].AsArrayOrEmpty().Aggregate(0d, (max, attribute) => Math.Max(max, RowTextWidth(attribute)));
            width = Math.Max(width, Math.Ceiling(widestRow + RowInsets(entity)));
            if (hubOf is not null)
            {
                width = Math.Max(width, 2 * PORT_INSET + (hubOf.PortCount - 1) * (2 * GLYPH_HALF_HEIGHT + 1));
                if (hubOf.BesideCaption > 0)
                {
                    var inset = DomainCaptionWidth(entity.Str("tag")) + GLYPH_HALF_HEIGHT;
                    width = Math.Max(width, 2 * inset + (hubOf.BesideCaption - 1) * ERD_PORT_SPACING);
                }
            }
        }
        return GridEntity.From(entity, ErdGrid.EntityHeight(entity, grid ?? ErdGrid.DefaultErGrid), width);
    }

    static bool HasEntityW(JsonObject er) => er["layout"] is JsonObject authored && authored.ContainsKey("entityW");

    // createErdLayout's `placements`: what a diagram without any position is measured for. Its grid owns every coordinate.
    static List<List<PlacedCell>> Placements(JsonObject er, IReadOnlyList<JsonObject> tables, IReadOnlyList<JsonObject> relationships)
    {
        var grid = ErdGrid.ErGridLayout(er) ?? ErdGrid.DefaultErGrid;
        var measured = tables.Select(table => MeasureEntity(table, grid, !HasEntityW(er))).ToList();
        return GridPlacement.PlacementCandidates(
            [.. measured.Select((table, index) => new GridItem(S(table.Id), table.Width!.Value, table.Height, tables[index].Str("tag")))],
            relationships, grid, RELATIONSHIP_LABEL_FONT, RELATIONSHIP_LABEL_FONT, LabelGap);
    }

    // Each gap between two neighbouring columns widens just enough for its widest label to clear both glyphs, when the grid
    // owns every coordinate.
    JsMap<double, double>? LabelColumnGaps()
    {
        if (!autoGridGeometry) return null;
        if (fan is not null)
        {
            // The innermost lanes carry the farthest peers. Leave room for a label between either table and the nearest lane
            // on its side.
            var reach = Js.MaxOf(relationships.Select(LabelGap), 2 * MARKER_GLYPH_WIDTH + 2);
            var channel = 2 * reach + (fan.PortCount - 1) * ERD_PORT_SPACING;
            if (fan.Partner?.Str("id") is { } partnerId)
            {
                var direct = relationships.First(edge => edge != fan.Extra && (edge.Str("from") == partnerId || edge.Str("to") == partnerId));
                var hub = measuredEntities.First(table => table.Id == fan.Hub.Str("id"));
                channel = Math.Max(channel, hub.Width!.Value + 2 * LabelGap(direct));
            }
            var single = new JsMap<double, double>();
            single.Set(0, channel);
            return single;
        }
        var byId = new JsMap<string, JsonObject>();
        foreach (var entity in rawEntities) byId.Set(S(entity.Str("id")), entity);
        var gaps = new JsMap<double, double>();
        var tracks = new JsMap<double, int>();
        foreach (var relationship in relationships)
        {
            if (!relationship["label"].Truthy()) continue;
            var from = relationship.Str("from") is { } fromId ? byId.Get(fromId) : null;
            var to = relationship.Str("to") is { } toId ? byId.Get(toId) : null;
            var fromCol = from?.Num("col");
            var toCol = to?.Num("col");
            if (!IsInteger(fromCol) || !IsInteger(toCol) || Math.Abs(fromCol!.Value - toCol!.Value) != 1) continue;
            var gap = Math.Min(fromCol.Value, toCol.Value);
            // Offset rows need independent tracks for bent, labelled links.
            if (flow && from!.Num("row") != to!.Num("row")) tracks.Set(gap, tracks.Get(gap) + 1);
            gaps.Set(gap, Math.Max(gaps.Get(gap), LabelGap(relationship)));   // `gaps.get(gap) || 0`: a missing key reads 0
        }
        foreach (var (gap, count) in tracks.Entries) gaps.Set(gap, gaps.Get(gap) + (count - 1) * ERD_PORT_SPACING);
        return gaps.Count > 0 ? gaps : null;
    }

    // `new Map(tables.map(...))`: a duplicate id keeps its first position with the last value.
    JsMap<string, Box> PlaceEntities(List<GridEntity> tables, Bands? placedBands)
    {
        var placed = new JsMap<string, Box>();
        bool Spans(int index) => rawEntities[index].Num("span") == 2;
        var tops = flow
            ? DomainPlacement.FlowDomainTops([.. tables.Select((table, index) => (S(table.Id), rawEntities[index].Str("tag"),
                new PlacedCell(table.Row!.Value, table.Col!.Value, Spans(index)), table.Height))], grid!)
            : null;
        for (var index = 0; index < tables.Count; index++)
        {
            var entity = tables[index];
            // An automatic spanning row has one cell covering both columns: reuse the midpoint calculation of a half column.
            var centered = (flow && Spans(index)) || (fan is not null && (fan.Spans.Contains(entity.Row!.Value) || fan.Hub.Str("id") == entity.Id));
            var (x, y) = ErdGrid.ResolveEntityPos(centered ? entity with { Col = 0.5 } : entity, grid, placedBands);
            if (tops is not null) y = tops.Get(S(entity.Id));
            placed.Set(S(entity.Id), new Box { Id = S(entity.Id), Source = rawEntities[index], X = x, Y = y, Width = entity.Width!.Value, Height = entity.Height });
        }
        return placed;
    }

    // entityChangeAttrs (:553-558): `!entity.change` tests the document's entity, never the review's synthetic clone.
    string EntityChangeAttrs(Box entity)
    {
        if (!entity.Source["change"].Truthy() && entitiesWithChangedColumns.Contains(entity.Id))
            return $"{(entity.Source.Bool("emphasis") == true ? " data-emphasis=\"\"" : "")} data-change-context=\"neighbour\"";
        return ChangeMarks.ChangeNodeAttrs(changeReview, entity.Source);
    }

    static JsonObject WithChange(JsonObject item, string change)
    {
        var clone = item.DeepClone().AsObject();
        clone["change"] = change;
        return clone;
    }

    // A geometry pin can disable automatic placement, also in a repair probe. Keep unplaced tables for validation, but never
    // route through NaN.
    bool RenderableRelationship(JsonObject relationship) =>
        EntityOf(relationship.Str("from")) is { } from && double.IsFinite(from.X) && double.IsFinite(from.Y)
        && EntityOf(relationship.Str("to")) is { } to && double.IsFinite(to.X) && double.IsFinite(to.Y);

    Box? EntityOf(string? id) => id is null ? null : entities.Get(id);

    // ---- State ---------------------------------------------------------------------
    readonly RenderContext ctx;
    readonly bool discoverFixes;
    readonly JsonObject er;
    readonly JsonObject meta;
    readonly string? locale;
    // `process.env.ARCHIFY_QUALITY_PROFILE || er.meta?.quality_profile` (decision 4): the option, else the document's profile.
    readonly string? qualityProfile;
    readonly bool showcaseQuality;
    readonly ErGrid? grid;
    readonly ErGrid metrics;
    readonly bool gridOwnsGeometry;
    readonly bool autoGridGeometry;
    readonly List<JsonObject> rawEntities;
    readonly List<GridEntity> measuredEntities;
    readonly Bands? bands;
    readonly JsMap<string, Box> entities;
    readonly List<JsonObject> relationships;
    readonly List<DomainGroup> domainGroups = [];
    readonly List<UnlabelableDomain> unlabelableDomains = [];
    readonly JsMap<string, string> domainHue = new();
    readonly JsMap<string, double> entitySteps = new();
    readonly List<LegendEntry> legendEntries;
    readonly HashSet<string> entitiesWithChangedColumns = new(StringComparer.Ordinal);
    readonly ChangeReview changeReview;
    readonly ErdScene scene;
    readonly double[] viewBox;
    // render-erd.mjs's `relationshipPlan`, read late by the svg and validation stages.
    ErdPlan relationshipPlan;
    // The cells of an automatic placement, one per table, or null.
    readonly IReadOnlyList<PlacedCell>? cells;
    readonly FanLayout? fan;
    readonly bool flow;

    // compileErd for one placement: createErdLayout's module body, then the relationship plan. `Compile` chooses the placement.
    ErdCompiler(RenderContext ctx, List<JsonObject> relationships, bool discoverFixes, IReadOnlyList<PlacedCell>? cells = null,
        FanLayout? fan = null, bool flow = false)
    {
        this.ctx = ctx;
        this.discoverFixes = discoverFixes;
        this.relationships = relationships;
        this.cells = cells;
        this.fan = fan;
        this.flow = flow;
        er = ctx.Diagram;
        meta = ctx.Meta!;
        locale = meta.Str("locale");
        qualityProfile = ctx.Options.Quality?.Name() ?? (Truthy(meta.Str("quality_profile")) ? meta.Str("quality_profile") : null);
        showcaseQuality = qualityProfile == "showcase";
        grid = ErdGrid.ErGridLayout(er) ?? (cells is not null ? ErdGrid.DefaultErGrid : null);
        // A direct link between adjacent peers needs room for two glyphs.
        if (fan?.Extra is not null && !(er["layout"] is JsonObject authored && authored.ContainsKey("gapY")))
            grid = grid! with { GapY = Math.Max(grid.GapY, 2 * MARKER_GLYPH_WIDTH + 8) };
        metrics = grid ?? ErdGrid.DefaultErGrid;
        var tables = TablesOf(er);
        // `{ ...entity, ...cells?.[index] }`
        rawEntities = cells is null ? tables : [.. tables.Select((table, index) => WithCell(table, cells[index]))];

        // Widening a table moves grid columns and route endpoints; leave them alone when coordinates are pinned.
        gridOwnsGeometry = grid is not null
            && !rawEntities.Any(entity => entity["pos"] is JsonArray)
            && !relationships.Any(relationship => relationship["via"] is JsonArray { Count: > 0 } || relationship["labelAt"].Truthy()
                || (relationship["route"].Truthy() && relationship.Str("route") != "auto")
                // ponytail: schema-unreachable (no channelX/channelY on a relationship); kept as the `!== undefined` read.
                || relationship.ContainsKey("channelX") || relationship.ContainsKey("channelY"));
        autoGridGeometry = gridOwnsGeometry && meta["viewBox"] is not JsonArray;

        var growRows = autoGridGeometry && !HasEntityW(er);
        measuredEntities = rawEntities.Select((entity, index) => MeasureEntity(entity, grid, growRows, tables[index] == fan?.Hub ? fan : null)).ToList();
        bands = grid is not null ? ErdGrid.BandedLayout(measuredEntities, grid, LabelColumnGaps()) : null;
        entities = PlaceEntities(measuredEntities, bands);

        // ---- Domain bands ----
        {
            var byTag = new JsMap<string, List<Box>>();
            foreach (var entity in entities.Values)
            {
                if (!entity.Source["tag"].Truthy()) continue;
                var tag = Js.PrimitiveString(entity.Source["tag"]);
                if (!byTag.Has(tag)) byTag.Set(tag, []);
                byTag.Get(tag)!.Add(entity);
            }
            foreach (var (tag, members) in byTag.Entries)
            {
                if (!members.All(PlacedByGrid)) continue;
                if (!GridRunIsContiguous(members)) continue;
                domainGroups.Add(new DomainGroup(tag, members));
            }
        }
        {
            var banded = new JsSet<string>();
            foreach (var group in domainGroups) banded.Add(group.Tag);
            var byTag = new JsMap<string, List<Box>>();
            foreach (var entity in entities.Values)
            {
                if (!entity.Source["tag"].Truthy()) continue;
                var tag = Js.PrimitiveString(entity.Source["tag"]);
                if (banded.Has(tag)) continue;
                if (!byTag.Has(tag)) byTag.Set(tag, []);
                byTag.Get(tag)!.Add(entity);
            }
            foreach (var (tag, members) in byTag.Entries)
            {
                var gridPlaced = members.All(PlacedByGrid);
                var ownCells = new JsSet<string>();
                foreach (var entity in members) ownCells.Add(CellKey(entity));
                var sharedCell = gridPlaced && ownCells.Count != members.Count;
                unlabelableDomains.Add(new UnlabelableDomain(tag, members, sharedCell ? "shared-cell" : gridPlaced ? "scattered" : "no-grid",
                    members.Where(entity => !PlacedByGrid(entity)).Select(entity => entity.Id).ToList()));
            }
        }
        foreach (var entity in entities.Values)
        {
            if (!entity.Source["tag"].Truthy()) continue;
            var tag = Js.PrimitiveString(entity.Source["tag"]);
            if (!domainHue.Has(tag)) domainHue.Set(tag, DOMAIN_HUES[domainHue.Count % DOMAIN_HUES.Length]);
        }

        for (var index = 0; index < relationships.Count; index++)
        {
            var relationship = relationships[index];
            if (relationship.Str("from") is { } from && !entitySteps.Has(from)) entitySteps.Set(from, index);
            if (relationship.Str("to") is { } to && !entitySteps.Has(to)) entitySteps.Set(to, index + 1);
        }
        for (var index = 0; index < rawEntities.Count; index++)
        {
            if (rawEntities[index].Str("id") is { } id && !entitySteps.Has(id)) entitySteps.Set(id, index);
        }

        // A table whose columns changed is itself part of the change, so the review treats it as modified for context
        // purposes even without an authored mark. Here the test is `change && change !== 'unchanged'`, not isChangeMarked.
        foreach (var entity in entities.Values)
            if (entity.Source["attributes"].AsArrayOrEmpty().Any(attribute => Field(attribute, "change").Truthy() && attribute.Str("change") != "unchanged"))
                entitiesWithChangedColumns.Add(entity.Id);
        // `{ ...entity, change: 'modified' }`: a clone, so the document keeps its own (absent) mark.
        changeReview = ChangeMarks.ChangeReviewFor(
            entities.Values.Select(entity => entity.Source["change"].Truthy() || !entitiesWithChangedColumns.Contains(entity.Id)
                ? entity.Source
                : WithChange(entity.Source, "modified")),
            relationships);

        // ---- Legend ----
        var catalog = LEGEND_KINDS.Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.erd.{kind}"), Interactive: false)).ToList();
        var presentKinds = new JsSet<string>();
        foreach (var entity in entities.Values)
            foreach (var attribute in entity.Source["attributes"].AsArrayOrEmpty())
                foreach (var role in KeyRoles(attribute)) presentKinds.Add(role);
        foreach (var relationship in relationships)
            foreach (var kind in RelationshipEnds(relationship)) presentKinds.Add(kind);
        var resolved = Legend.ResolveLegend(meta.Obj("legend"), catalog, presentKinds);
        legendEntries = resolved.Select((entry, index) =>
        {
            var isKey = KEY_KINDS.Contains(entry.Kind);
            var lead = !isKey && index > 0 && KEY_KINDS.Contains(resolved[index - 1].Kind) ? LEGEND_GROUP_LEAD : 0;
            return entry with
            {
                Lead = lead,
                SwatchWidth = (isKey ? LEGEND_KEY_SWATCH : LEGEND_END_SWATCH) + lead,
                TrailingWidth = Math.Ceiling(Utils.TextUnits(entry.Label) * 2 * 0.62),
            };
        }).ToList();
        legendEntries.AddRange(ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale)
            .Select(entry => entry with { Lead = 0, TrailingWidth = Math.Ceiling(Utils.TextUnits(entry.Label) * 2 * 0.62) }));

        scene = LayoutScene(measuredEntities, bands, entities, domainGroups);
        viewBox = scene.ViewBox;

        relationshipPlan = BuildRelationshipPlan(scene, fan?.ReservedSides);
    }

    static List<JsonObject> TablesOf(JsonObject er) => er["entities"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();

    static JsonObject WithCell(JsonObject table, PlacedCell cell)
    {
        var placed = (JsonObject)table.DeepClone();
        placed["row"] = cell.Row;
        placed["col"] = cell.Col;
        if (cell.Spans) placed["span"] = 2d;
        return placed;
    }

    // ---- Small JS readings -----------------------------------------------------------
    static string N(double v) => Js.Num(v);
    static string S(string? s) => s ?? "undefined";
    static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
    static bool JsTruthy(double v) => v != 0 && !double.IsNaN(v);
    static bool IsInteger(double? v) => v is { } d && double.IsInteger(d);
    static double Coord(Pt p, int axis) => axis == 0 ? p.X : p.Y;
    // Math.sign: NaN stays NaN (C#'s Math.Sign throws on it).
    static double JsSign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;
    // A JS array element in arithmetic: anything but a number reads as NaN (undefined, or a non-number).
    static double Elem(JsonArray a, int i) => i < a.Count && a[i] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.D() : double.NaN;
}
