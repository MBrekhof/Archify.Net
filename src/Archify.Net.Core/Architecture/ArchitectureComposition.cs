using System.Text.Json.Nodes;

namespace Archify.Net;

// `{ relation, relationIndex, ...routed }`: one routed relationship of a scene. A class: `other === owner` compares identity,
// and `{ ...route, ...routed }` is a new route (Rerouted), never a mutation.
public sealed class SceneRoute(JsonObject relation, int relationIndex, RoutedPath routed)
{
    public JsonObject Relation { get; } = relation;
    public int RelationIndex { get; } = relationIndex;
    public string D { get; } = routed.D;
    public List<Pt> Points { get; } = routed.Points;
    public Pt? LabelAt { get; } = routed.LabelAt;
    public SceneRoute Rerouted(RoutedPath next) => new(Relation, RelationIndex, next);
}

// `{ routes, labels, titles, viewBox, boxes, protectedEndpoints, arrowheads }` (resolveConnectionComposition). A record for
// `{ ...scene, labels }` (`with`); scenes are compared by identity (ReferenceEquals), never by the record's value equality.
// `routingOptions` rides on an automatic composition (chooseAutomaticPlacement, evaluateCandidateScene) and `with` keeps it,
// as the spread does; a freshly resolved scene has none.
public sealed record ArchScene(List<SceneRoute> Routes, List<LabelRect> Labels, BoundaryTitles Titles, double[] ViewBox,
    JsMap<string, Box> Boxes, JsMap<int, IReadOnlyList<Rect>> ProtectedEndpoints, List<LabelArrowhead> Arrowheads,
    RouterOptions? RoutingOptions = null);

// One text row of a component card (componentTextRows): x and y are relative to the card.
public sealed record ComponentTextRow(string Key, string? Text, double Y, double Font, double Minimum, double X = 0, double Width = 0);
public sealed record ComponentTextLayout(JsMap<string, ComponentTextRow> Rows, bool Fits, bool Compact = false)
{
    public ComponentTextRow Title => Rows.Get("title")!;
    public ComponentTextRow? Sublabel => Rows.Get("sublabel");
    public ComponentTextRow? Tag => Rows.Get("tag");
}

// A straight shaft a label may sit beside (labelShaftSlots).
sealed record ShaftSlot(Pt Start, Pt End, int Axis, double Low, double High);

// architecture-composition.mjs at v3.3.5. The measures only the automatic passes read (spacingDebt .. betterScore,
// measureCandidateScene, pinnedLabelsPreserved) and drawnLabelProblems are in ArchitectureMeasures.cs.
public sealed partial class ArchitectureCompiler
{
    static class ComponentTextFit
    {
        public const double TitleCornerClearance = 40;
        public const double DrilldownInset = 19;
        public const double SublabelScalable = 10.5;
        public const double SublabelPreferred = 9;
        public const double SublabelMinimum = 6;
        public const double TagPreferred = 7;
        public const double TagMinimum = 6;
    }

    public const double ReaderMinimumTextPx = 7.5;

    // /^[ -~·←↑→↓、。！？：；「」，“”\p{Unified_Ideograph}ぁ-ゖァ-ヺ가-힣]+$/u. `.test(undefined)` tests
    // "undefined", which matches.
    static bool ScalableComponentText(string? text) => CjkText(text ?? "undefined", withSemicolon: true);

    // The same class without `；`: connectionLabelTextFit's East Asian test.
    static bool CjkText(string text, bool withSemicolon)
    {
        if (text.Length == 0) return false;
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            var ok = cp is >= 0x20 and <= 0x7E or 0xB7 or >= 0x2190 and <= 0x2193 or 0x3001 or 0x3002 or 0xFF01 or 0xFF1F or 0xFF1A
                or 0x300C or 0x300D or 0xFF0C or 0x201C or 0x201D
                or >= 0x3041 and <= 0x3096 or >= 0x30A1 and <= 0x30FA or >= 0xAC00 and <= 0xD7A3
                || (withSemicolon && cp == 0xFF1B) || Js.IsUnifiedIdeograph(cp);
            if (!ok) return false;
        }
        return true;
    }

    // /^[!-~·]+(?: [!-~·]+)*$/u
    static bool MonoLabel(string text)
    {
        if (text.Length == 0) return false;
        var previousSpace = true;
        foreach (var rune in text.EnumerateRunes())
        {
            var cp = rune.Value;
            if (cp == 0x20)
            {
                if (previousSpace) return false;
                previousSpace = true;
                continue;
            }
            if (cp is not (>= 0x21 and <= 0x7E or 0xB7)) return false;
            previousSpace = false;
        }
        return !previousSpace;
    }

    public static bool HasAutomaticRouteGeometry(JsonObject connection) =>
        connection["via"] is not JsonArray
        && (!connection["route"].Truthy() || connection.Str("route") == "auto")
        && !connection.ContainsKey("channelX")
        && !connection.ContainsKey("channelY");

    static double RouteMarkerScale(IReadOnlyList<Pt> points, double stroke)
    {
        // Keep the standard markers and their short approaches unchanged.
        const double maxScale = 2.4;
        if (stroke <= maxScale || points.Count < 2) return stroke;
        var tip = points[^1];
        var previous = DistinctNeighbor(points, "end");
        var lastLeg = Js.Hypot(tip.X - previous.X, tip.Y - previous.Y);
        // Preserve the marker's aspect ratio. Reserve 60% of the drawn approach
        // for the shaft and limit the full triangle to 24 × 16.8 SVG units.
        if (lastLeg == 0 || double.IsNaN(lastLeg) || lastLeg - 8 >= 25 * maxScale) return maxScale;
        var last = Geometry.RoundedPathSegments(points, 8).FindLast(segment => segment.Start.X != segment.End.X || segment.Start.Y != segment.End.Y)!;
        return Math.Min(maxScale, Js.Hypot(last.End.X - last.Start.X, last.End.Y - last.Start.Y) / 25);
    }

    static List<Rect> EndpointLabelZones(SceneRoute route)
    {
        var points = route.Points;
        var stroke = RoutingGeometry.RouteStrokeWidth(route.Relation);
        Rect? Zone(Pt tip, Pt next, double along, double across, double overhang = 0)
        {
            var distance = Js.Hypot(next.X - tip.X, next.Y - tip.Y);
            if (distance == 0 || double.IsNaN(distance)) return null;
            var (ux, uy) = ((next.X - tip.X) / distance, (next.Y - tip.Y) / distance);
            var x = tip.X + ux * along;
            var y = tip.Y + uy * along;
            var dx = Math.Abs(uy) * across;
            var dy = Math.Abs(ux) * across;
            var sx = tip.X - ux * overhang;
            var sy = tip.Y - uy * overhang;
            return new Rect(Math.Min(sx, x) - dx, Math.Min(sy, y) - dy, Math.Abs(x - sx) + 2 * dx, Math.Abs(y - sy) + 2 * dy);
        }
        // Reserve the full stroke-scaled approach, even when the rendered marker
        // is smaller. Keep the routing and label clearances independent of the cap.
        var first = DistinctNeighbor(points, "start");
        return new[]
        {
            Zone(points[0], first, Math.Min(8, Js.Hypot(first.X - points[0].X, first.Y - points[0].Y)), stroke),
            Zone(points[^1], DistinctNeighbor(points, "end"), 9 * stroke, 3.5 * stroke, stroke),
        }.OfType<Rect>().ToList();
    }

    // SVG orients a marker from the last nonzero segment, so skip authored
    // waypoints that repeat an endpoint.
    static Pt DistinctNeighbor(IReadOnlyList<Pt> points, string end)
    {
        var tip = end == "start" ? points[0] : points[^1];
        var ordered = end == "start" ? points.Skip(1) : points.Take(points.Count - 1).Reverse();
        foreach (var point in ordered) if (point.X != tip.X || point.Y != tip.Y) return point;
        return tip;
    }

    static List<ShaftSlot> LabelShaftSlots(IReadOnlyList<Pt> points, Rect label, int? transverseAxis = null)
    {
        var slots = new List<ShaftSlot>();
        for (var index = 0; index + 1 < points.Count; index++)
        {
            var start = points[index];
            var end = points[index + 1];
            var axis = start.Y == end.Y ? 0 : 1;
            if (RoutingGeometry.Coord(start, 1 - axis) != RoutingGeometry.Coord(end, 1 - axis)) continue;
            if (transverseAxis is { } transverse && axis != transverse) continue;
            var low = Math.Min(RoutingGeometry.Coord(start, axis), RoutingGeometry.Coord(end, axis));
            var high = Math.Max(RoutingGeometry.Coord(start, axis), RoutingGeometry.Coord(end, axis));
            var size = axis == 0 ? label.Width : label.Height;
            if (high - low >= size + 16) slots.Add(new(start, end, axis, low, high));
        }
        return slots;
    }

    static bool LabelFitsShaft(Rect rect, ShaftSlot slot)
    {
        var (edge, size) = slot.Axis == 0 ? (rect.X, rect.Width) : (rect.Y, rect.Height);
        var reach = rect.Height * 2;
        // `null <= reach` is true in JS: an invalid segment reads as touching.
        return edge >= slot.Low && edge + size <= slot.High
            && (Geometry.SegmentRectClearanceWithin(new(slot.Start, slot.End), rect, reach) ?? 0) <= reach;
    }

    static JsMap<int, CrossingPath> RoundedRoutePaths(IEnumerable<SceneRoute> routes)
    {
        var paths = new JsMap<int, CrossingPath>();
        foreach (var route in routes) paths.Set(route.RelationIndex, RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(route.Points, 8)));
        return paths;
    }

    static JsMap<string, double> LabelProblems(ArchScene scene, double ownershipMargin = 0, JsMap<int, CrossingPath>? drawn = null,
        double? pinnedOwnershipTieTolerance = null)
    {
        const double ownershipGapTolerance = 0.0001;
        var (routes, labels) = (scene.Routes, scene.Labels);
        var problems = new JsMap<string, double>();
        // Use the same measurements as the composition gate. Compare distances
        // per label and relationship so an existing defect cannot mask a new one.
        foreach (var hit in Geometry.CollectLabelRouteClearance(labels,
            routes.Select(route => new RoutedRelation(route.Points, route.Relation, route.RelationIndex)), 4))
            problems.Set($"clearance/{hit.LabelRelationIndex}/{hit.OtherRelationIndex}", 4 - hit.Clearance);
        var byIndex = new JsMap<int, SceneRoute>();
        foreach (var route in routes) byIndex.Set(route.RelationIndex, route);
        var canvas = new Rect(0, 0, scene.ViewBox[0], scene.ViewBox[1]);
        for (var index = 0; index < labels.Count; index++)
        {
            var label = labels[index];
            var relationIndex = label.RelationIndex!.Value;
            if (scene.ProtectedEndpoints.Get(relationIndex)?.Any(zone => Geometry.RectsOverlap(label, zone)) == true)
                problems.Set($"endpoint/{relationIndex}", 1);
            foreach (var arrowhead in scene.Arrowheads)
                if (Arrowhead.MaskCoversArrowhead(label, arrowhead.Marker)) problems.Set($"marker/{relationIndex}/{Js.Num(arrowhead.RelationIndex ?? double.NaN)}", 1);
            var owner = byIndex.Get(relationIndex)!;
            var own = RoutingGeometry.RouteLabelDistance(owner.Points, label, double.PositiveInfinity);
            var pinned = Geometry.HasAuthoredLabelPlacement(label.Relation);
            var margin = pinned ? 0 : ownershipMargin;
            var required = own + margin;
            var drawnRequired = drawn is not null ? RouteCrossings.DrawnPathRectClearance(drawn.Get(relationIndex)!, label) + margin : 0;
            var tieTolerance = pinned ? pinnedOwnershipTieTolerance : null;
            bool Competes(double gap, double requiredGap) => tieTolerance is not { } tolerance
                ? gap + ownershipGapTolerance < requiredGap : gap <= requiredGap + tolerance;
            foreach (var other in routes)
            {
                if (ReferenceEquals(other, owner)) continue;
                var gap = RoutingGeometry.RouteLabelDistance(other.Points, label, required + (tieTolerance ?? 0));
                if (Competes(gap, required)) problems.Set($"ownership/{relationIndex}/{other.RelationIndex}", Math.Max(0, required - gap));
                if (drawn is null) continue;
                var drawnGap = RouteCrossings.DrawnPathRectClearance(drawn.Get(other.RelationIndex)!, label, drawnRequired + (tieTolerance ?? 0));
                if (Competes(drawnGap, drawnRequired))
                    problems.Set($"drawn-ownership/{relationIndex}/{other.RelationIndex}", Math.Max(0, drawnRequired - drawnGap));
            }
            foreach (var box in scene.Boxes.Values)
                if (Geometry.RectsOverlap(label, box, -2)) problems.Set($"component/{relationIndex}/{box.Id}", 1);
            for (var frameIndex = 0; frameIndex < scene.Titles.Boundaries.Count; frameIndex++)
                if (Geometry.RectsOverlap(label, scene.Titles.Boundaries[frameIndex].Title!)) problems.Set($"title/{relationIndex}/{frameIndex}", 1);
            for (var otherIndex = index + 1; otherIndex < labels.Count; otherIndex++)
                if (Geometry.RectsOverlap(label, labels[otherIndex])) problems.Set($"label/{relationIndex}/{labels[otherIndex].RelationIndex}", 1);
            if (!RectContains(canvas, label)) problems.Set($"canvas/{relationIndex}", 1);
        }
        return problems;
    }

    static bool PreservesLabels(JsMap<string, double> before, JsMap<string, double> after)
    {
        const double labelSeverityTolerance = 0.0001;
        return after.Entries.All(entry => entry.Value <= (before.Has(entry.Key) ? before.Get(entry.Key) : 0) + labelSeverityTolerance);
    }

    static List<(ArchBoundary Frame, Box Box)> FrameEnclosures(JsMap<string, Box> boxes, IEnumerable<ArchBoundary> boundaries) =>
        boundaries.SelectMany(frame => boxes.Values.Where(box => !frame.Wraps.Contains(box.Id) && RectContains(frame, box)).Select(box => (frame, box))).ToList();

    static CrossingPath FrameOutline(Frame frame)
    {
        var edges = Geometry.FrameBorderSegments(frame);
        var segments = new List<PathCommand>();
        for (var index = 0; index < edges.Count; index++)
        {
            var edge = edges[index];
            var next = edges[(index + 1) % edges.Count];
            var control = edge.Side is "top" or "bottom" ? new Pt(next.Start.X, edge.End.Y) : new Pt(edge.End.X, next.Start.Y);
            segments.Add(new PathCommand(edge.Start, edge.End));
            segments.Add(new PathCommand(edge.End, next.Start, control));
        }
        return RouteCrossings.PrepareCrossingPath(segments);
    }

    double MinimumArchitectureSourceTextPx(ArchScene scene)
    {
        var minimumFont = double.PositiveInfinity;
        foreach (var box in scene.Boxes.Values)
        {
            var rows = ComponentTextRows(box, Drilldowns(box));
            minimumFont = Math.Min(minimumFont, Math.Min(rows.Title.Font, rows.Sublabel?.Font ?? double.PositiveInfinity));
        }
        foreach (var label in scene.Labels) minimumFont = Math.Min(minimumFont, ConnectionLabelTextFit(label.Relation, label.Width).FontSize);
        foreach (var boundary in scene.Titles.Boundaries) minimumFont = Math.Min(minimumFont, boundary.Title!.FontSize);
        return minimumFont;
    }

    // `requestedMinimumTextPx` null (an authored canvas) fails declaredWideReadabilityBudget's finite check: NaN here.
    bool MeetsDesktopTextFloor(ArchScene scene, double? requestedMinimumTextPx = ReaderMinimumTextPx)
    {
        var (width, height) = (scene.ViewBox[0], scene.ViewBox[1]);
        var minimumFont = MinimumArchitectureSourceTextPx(scene);
        var declared = DesktopReadability.DeclaredWideReadabilityBudget(width, height, minimumFont, requestedMinimumTextPx ?? double.NaN);
        return declared?.HardFloorMet ?? (minimumFont >= DesktopReadability.MinimumReadableSourceTextPx(width));
    }

    static (double FontSize, string Fit) ConnectionLabelTextFit(JsonObject conn, double width)
    {
        var label = conn.Str("label") ?? "";
        var mono = MonoLabel(label);
        var availableWidth = width - 4 - ChangeMarks.ChangeEdgeLabelExtraWidth(conn);
        const double preferredSize = 10;
        // Fit the bundled monospace glyphs to the existing mask. Keep CJK glyphs at
        // their natural proportions and leave other fallback text at its old size.
        var fontSize = mono ? preferredSize : 8;
        if (!mono && CjkText(label, withSemicolon: false))
        {
            // East Asian fallback glyphs typically use a full em. Leave extra room
            // for platform font differences and round the fitted size down.
            const int lastLatin1CodePoint = 0xff;
            double widthInEms = 0;
            foreach (var glyph in label.EnumerateRunes()) widthInEms += glyph.Value <= lastLatin1CodePoint ? 0.6 : 1.1;
            fontSize = Math.Max(8, Math.Min(preferredSize, Math.Floor(10 * availableWidth / widthInEms) / 10));
        }
        var fit = mono && TextFit.MinimumNodeTextWidth(label, preferredSize) > availableWidth
            ? $" textLength=\"{Js.Num(availableWidth)}\" lengthAdjust=\"spacingAndGlyphs\""
            : "";
        return (fontSize, fit);
    }

    static double ComponentBrandY(double height) => Math.Min(6, Math.Max(0, (height - 16) / 2));

    static JsonArray Drilldowns(Box c) => SvgAttrs.ResolveNodeDrilldowns(c.Source["drilldowns"], c.Source["href"], c.Source["label"]);

    // The normal card keeps its authored geometry and familiar baseline spacing.
    static ComponentTextLayout ComponentTextRows(Box c, JsonArray drilldowns)
    {
        var sublabel = c.Source.Str("sublabel");
        var tag = c.Source.Str("tag");
        var label = c.Source.Str("label");
        var hasSub = c.Source["sublabel"].Truthy();
        var hasTag = c.Source["tag"].Truthy();
        var bottom = c.Y + c.Height;
        var labelY = hasSub ? c.Y + c.Height / 2 - 2 : c.Y + c.Height / 2 + 4;
        var sublabelY = c.Y + c.Height / 2 + 14;
        // Keep the larger sublabel's descenders above the tag or drilldown mark.
        var sublabelLimit = bottom - (hasTag || drilldowns.Count > 0 ? 18 : 6);
        var sublabelPreferred = hasSub && sublabelY + 3.5 <= sublabelLimit && ScalableComponentText(sublabel)
            ? ComponentTextFit.SublabelScalable
            : ComponentTextFit.SublabelPreferred;
        var labelWidth = BrandMarks.BrandLabelFitWidth(c.Brand, c.Width);
        var originalFontSize = TextFit.FittedNodeFontSize(label, labelWidth, 11, 8);
        var titleRoom = labelY - c.Y >= 22 && (!hasTag || bottom - 8 - labelY >= 14)
            && (drilldowns.Count == 0 || labelY + 4 <= bottom - 17);
        // A title close to the top row needs clearance from the corner icons.
        var titleWidth = labelY - c.Y < 38 ? Math.Min(labelWidth, c.Width - ComponentTextFit.TitleCornerClearance) : labelWidth;
        var labelFontSize = titleRoom && ScalableComponentText(label)
            ? Math.Max(originalFontSize, TextFit.FittedNodeFontSize(label, titleWidth, 14, 8))
            : originalFontSize;
        var rows = new List<ComponentTextRow> { new("title", label, labelY - c.Y, labelFontSize, 8) };
        if (hasSub) rows.Add(new("sublabel", sublabel, sublabelY - c.Y,
            TextFit.FittedNodeFontSize(sublabel, c.Width, sublabelPreferred, ComponentTextFit.SublabelMinimum), ComponentTextFit.SublabelMinimum));
        if (hasTag) rows.Add(new("tag", tag, c.Height - 8,
            TextFit.FittedNodeFontSize(tag, c.Width, ComponentTextFit.TagPreferred, ComponentTextFit.TagMinimum), ComponentTextFit.TagMinimum));
        var normal = new JsMap<string, ComponentTextRow>();
        foreach (var row in rows) normal.Set(row.Key, row with { X = c.Width / 2 });
        var needsFit = rows.Select((row, index) =>
        {
            var top = row.Y - row.Font * 0.8;
            var rowBottom = row.Y + row.Font * 0.15;
            return top < 1 || rowBottom > c.Height - 1
                || (index > 0 && top < rows[index - 1].Y + rows[index - 1].Font * 0.15);
        }).Any(fails => fails);
        if (!needsFit) return new(normal, true);

        // Fit a compact stack first, then put both secondary values on one row.
        // Reserve each corner mark only on lines that pass through it.
        var brandY = ComponentBrandY(c.Height);
        foreach (var fonts in new[] { rows.Select(row => row.Font).ToList(), rows.Select(row => row.Minimum).ToList() })
        {
            var entries = rows.Select((row, index) => row with { Font = fonts[index], Width = TextFit.MinimumNodeTextWidth(row.Text, fonts[index]) }).ToList();
            var stacks = new List<List<List<ComponentTextRow>>> { entries.Select(row => new List<ComponentTextRow> { row }).ToList() };
            if (entries.Count == 3) stacks.Add([[entries[0]], entries.GetRange(1, 2)]);
            foreach (var lines in stacks)
            {
                var lineFonts = lines.Select(line => line.Max(row => row.Font)).ToList();
                double height = lines.Count - 1;
                foreach (var font in lineFonts) height += font * 1.25;
                if (height > c.Height - 4) continue;
                var y = (c.Height - height) / 2;
                var fitted = new JsMap<string, ComponentTextRow>();
                for (var index = 0; index < lines.Count; index++)
                {
                    var line = lines[index];
                    var font = lineFonts[index];
                    var lineBottom = y + font * 1.25;
                    bool Intersects(double top, double lowest) => y < lowest && lineBottom > top;
                    var left = c.Source.Str("icon") != "none" && Intersects(4, 19) ? 20 : 4;
                    var rightInset = Math.Max(Math.Max(4,
                        labelWidth < c.Width && Intersects(brandY - 2, brandY + 18) ? 24 : 0),
                        drilldowns.Count > 0 && Intersects(c.Height - ComponentTextFit.DrilldownInset, c.Height - 3) ? ComponentTextFit.DrilldownInset : 0);
                    var right = c.Width - rightInset;
                    var width = (line.Count - 1) * 6.0;
                    foreach (var row in line) width += row.Width;
                    if (width > right - left) break;
                    var x = Math.Max(left, Math.Min(right - width, (c.Width - width) / 2));
                    foreach (var row in line)
                    {
                        fitted.Set(row.Key, row with { X = x + row.Width / 2, Y = y + font });
                        x += row.Width + 6;
                    }
                    y = lineBottom + 1;
                }
                if (fitted.Count < rows.Count) continue;
                return new(fitted, true, true);
            }
        }
        return new(normal, false);
    }

    // ---- createArchitectureComposition ---------------------------------------------------------------------------------
    JsMap<string, double>? fixedConnectionMarkerScales;

    // routeArrowheads (composition:446-462): the rendered scale also reads the fixed change/emphasis marker scales.
    List<LabelArrowhead> RouteArrowheads(IEnumerable<SceneRoute> routes, bool useRenderedScale = false)
    {
        if (useRenderedScale) fixedConnectionMarkerScales ??= Arrowhead.FixedArrowheadScales(ChangeMarks.ChangeMarkerDefinitions(changeReview));
        return routes.Select(route =>
        {
            var stroke = RoutingGeometry.RouteStrokeWidth(route.Relation);
            var scale = stroke;
            if (useRenderedScale)
            {
                scale = RouteMarkerScale(route.Points, stroke);
                if (scale == stroke && fixedConnectionMarkerScales!.Count > 0)
                {
                    var marker = ChangeMarks.ChangeMarkerFor(route.Relation, ArrowClass(route.Relation).Marker, changeReview);
                    scale = marker is not null && fixedConnectionMarkerScales.Has(marker) ? fixedConnectionMarkerScales.Get(marker) : stroke;
                }
            }
            return new LabelArrowhead(route.RelationIndex,
                Arrowhead.ArrowheadTriangle(route.Points[^1], DistinctNeighbor(route.Points, "end"), scale, Arrowhead.StandardArrowhead));
        }).ToList();
    }

    Func<LabelRect, bool>? FacingGapLabelPlacement(List<SceneRoute> routes, List<LabelRect> labels, JsMap<string, Box> boxes)
    {
        if (qualityProfile != "showcase") return null;
        var sideSlots = new JsMap<int, List<ShaftSlot>>();
        var labelsByIndex = new JsMap<int, LabelRect>();
        foreach (var label in labels) labelsByIndex.Set(label.RelationIndex!.Value, label);
        foreach (var route in routes)
        {
            var (relation, relationIndex, points) = (route.Relation, route.RelationIndex, route.Points);
            var label = labelsByIndex.Get(relationIndex);
            if (label is null || !HasAutomaticRouteGeometry(relation)) continue;
            var from = boxes.Get(relation.Str("from")!)!;
            var to = boxes.Get(relation.Str("to")!)!;
            var (start, next) = (points[0], points[1]);
            var end = points[^1];
            var previous = points[^2];
            var axis = start.Y == next.Y ? 0 : 1;
            var across = 1 - axis;
            double C(Pt p, int a) => RoutingGeometry.Coord(p, a);
            if (C(start, axis) == C(next, axis) || C(start, across) != C(next, across) || C(previous, across) != C(end, across)
                || (C(next, axis) - C(start, axis)) * (C(end, axis) - C(previous, axis)) <= 0) continue;
            var low = Math.Min(C(start, axis), C(end, axis));
            var high = Math.Max(C(start, axis), C(end, axis));
            if ((axis == 0 ? label.Width : label.Height) <= high - low) continue;
            var crossLow = axis == 0 ? Math.Min(from.Y, to.Y) : Math.Min(from.X, to.X);
            var crossHigh = axis == 0 ? Math.Max(from.Y + from.Height, to.Y + to.Height)
                : Math.Max(from.X + from.Width, to.X + to.Width);
            if (!points.All(point => C(point, axis) >= low && C(point, axis) <= high
                    && C(point, across) >= crossLow && C(point, across) <= crossHigh)) continue;
            sideSlots.Set(relationIndex, LabelShaftSlots(points, label, across));
        }
        if (sideSlots.Count == 0) return null;
        // In a short gap, only a full slot beside a transverse shaft still
        // reads as a relationship label. Keep the collision when no slot fits.
        return rect =>
        {
            var slots = sideSlots.Get(rect.RelationIndex!.Value);
            return slots is null || slots.Any(slot => LabelFitsShaft(rect, slot));
        };
    }

    double PlacementBottom(double[] viewBox) => architectureLegendEntries.Count > 0
        ? viewBox[1] - 48 - Legend.LegendFootprint(architectureLegendEntries, viewBox[0] - Layout.Margin * 2).ExtraHeight
        : viewBox[1];

    static List<LabelRoute> LabelRoutes(IEnumerable<SceneRoute> routes) => routes.Select(route => new LabelRoute(route.RelationIndex, route.Points)).ToList();

    // Run the same title, canvas and label placement for a route proposal and
    // for the SVG. The router's provisional label reservations only prune probes.
    ArchScene ResolveConnectionComposition(JsMap<string, Box> boxes, Func<JsonObject, RoutedPath?> routeFor,
        List<ArchBoundary>? measuredBoundaries = null, ArchScene? fixedScene = null)
    {
        measuredBoundaries ??= BoundsFor(boxes);
        var routes = new List<SceneRoute>();
        for (var relationIndex = 0; relationIndex < connections.Count; relationIndex++)
        {
            var relation = connections[relationIndex];
            if (relation.Str("from") is not { } from || !boxes.Has(from) || relation.Str("to") is not { } to || !boxes.Has(to)) continue;
            var routed = routeFor(relation);
            if (routed is null || routed.Points.Count < 2) continue;
            routes.Add(new SceneRoute(relation, relationIndex, routed));
        }
        var labels = new List<LabelRect>();
        foreach (var route in routes)
        {
            if (!route.Relation["label"].Truthy()) continue;
            var rect = RoutingGeometry.ConnectionLabelBoxAt(route.Relation, route.LabelAt ?? Geometry.LabelPoint(route.Relation, route.Points));
            rect.RelationIndex = route.RelationIndex;
            labels.Add(rect);
        }
        var (titles, viewBox) = (fixedScene?.Titles, fixedScene?.ViewBox);
        if (titles is null || viewBox is null)
        {
            // Include route extents too. Fitting cards and labels alone can clip an
            // explicit via route even when every browser overflow check passes.
            List<Rect> geometry = [.. labels.Select(label => (Rect)label), .. routes.SelectMany(route => route.Points.Select(p => new Rect(p.X, p.Y, 0, 0)))];
            titles ??= ResolveBoundaryTitles(new TitleScene(boxes, labels, routes.SelectMany(route => Geometry.PolylineSegments(route.Points)).ToList()),
                geometry, measuredBoundaries);
            viewBox ??= AuthoredViewBox() ?? AutoViewBoxFor(boxes, titles.Boundaries.Select(b => (Rect)b), geometry);
        }
        var boundaries = titles.Boundaries;
        var protectedEndpoints = new JsMap<int, IReadOnlyList<Rect>>();
        if (whollyInferred)
            foreach (var route in routes.Where(route => route.Relation["label"].Truthy() && HasAutomaticRouteGeometry(route.Relation)))
                protectedEndpoints.Set(route.RelationIndex, EndpointLabelZones(route));
        List<LabelArrowhead> arrowheads = auto && !meta["viewBox"].Truthy() ? RouteArrowheads(routes) : [];
        var showcase = meta.Str("quality_profile") == "showcase";
        var hitEndpoint = !showcase && labels.Any(label =>
            protectedEndpoints.Get(label.RelationIndex!.Value)?.Any(zone => Geometry.RectsOverlap(label, zone)) == true
            || arrowheads.Any(arrowhead => Arrowhead.MaskCoversArrowhead(label, arrowhead.Marker)));
        var placed = showcase || hitEndpoint ? AutomaticLabels.PlaceAutomaticLabels(
            keepFallbackNearRoute: true,
            allowsPlacement: FacingGapLabelPlacement(routes, labels, boxes),
            labels: labels,
            routes: LabelRoutes(routes),
            protectedEndpoints: protectedEndpoints,
            arrowheads: arrowheads,
            ownershipMargin: auto && !whollyInferred && !meta["viewBox"].Truthy() ? automaticLabelOwnershipMargin : 0,
            onlyProtectedEndpoints: !showcase,
            components: boxes.Values.ToList(),
            titles: boundaries.Select(boundary => (Rect)boundary.Title!).ToList(),
            viewBox: viewBox,
            // Resolve labels inside the fitted canvas, above its legend.
            placementBottom: PlacementBottom(viewBox)) : labels;
        return new ArchScene(routes, placed, titles, viewBox, boxes, protectedEndpoints, arrowheads);
    }

    double[]? AuthoredViewBox() => meta["viewBox"].Truthy() ? [meta["viewBox"]![0]!.D(), meta["viewBox"]![1]!.D()] : null;

    ArchScene FinishAutomaticLabels(ArchScene scene, bool repairFixedCanvas = false, Func<LabelRect, bool>? canMove = null,
        bool sideOnly = false, Func<LabelRect, bool>? requiresSlot = null, bool enforceSlot = false)
    {
        if ((!auto && canMove is null) || scene.Labels.Count == 0) return scene;
        // A standard diagram with authored layout and canvas keeps its default
        // label, so a collision still reaches the placement diagnostic.
        if (sideOnly && !auto && meta["viewBox"].Truthy() && qualityProfile == "standard") return scene;
        var clearanceBorders = whollyInferred
            ? ForRouting(scene.Titles.Boundaries).SelectMany(frame => Geometry.FrameBorderSegments(frame)).Select(border => new Segment(border.Start, border.End)).ToList()
            : [];
        var arrowheads = scene.Arrowheads.Count > 0 ? scene.Arrowheads : RouteArrowheads(scene.Routes);
        var frameOutlines = repairFixedCanvas ? ForRouting(scene.Titles.Boundaries).Select(FrameOutline).ToList() : [];
        var strokes = scene.Routes.Select(route =>
        {
            var path = RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(route.Points, 8));
            return (Path: path, route.RelationIndex, Corners: path with { Segments = path.Segments.Where(segment => segment.Control is not null).ToList() },
                HalfWidth: RoutingGeometry.RouteStrokeWidth(route.Relation) / 2);
        }).ToList();
        var strokesByIndex = new JsMap<int, (CrossingPath Path, int RelationIndex, CrossingPath Corners, double HalfWidth)>();
        if (repairFixedCanvas) foreach (var stroke in strokes) strokesByIndex.Set(stroke.RelationIndex, stroke);
        var allowsGapPlacement = FacingGapLabelPlacement(scene.Routes, scene.Labels, scene.Boxes);
        var labels = AutomaticLabels.PlaceAutomaticLabels(
            labels: scene.Labels,
            routes: LabelRoutes(scene.Routes),
            viewBox: scene.ViewBox,
            protectedEndpoints: scene.ProtectedEndpoints,
            canMove: canMove,
            allowsPlacement: requiresSlot is not null
                ? rect => requiresSlot(rect) && (allowsGapPlacement is null || allowsGapPlacement(rect))
                : allowsGapPlacement,
            requiresPlacement: enforceSlot ? rect => !requiresSlot!(rect) : null,
            arrowheads: arrowheads,
            clearanceBorders: clearanceBorders,
            // The quadratic outline approximates the SVG's round corners within
            // the same two-pixel frame clearance used for straight borders.
            coversFrame: frameOutlines.Count > 0 ? label => frameOutlines.Any(path => RouteCrossings.DrawnPathViolatesClearance(path, label, 2)) : null,
            coversOwnShaft: repairFixedCanvas ? label =>
            {
                var stroke = strokesByIndex.Get(label.RelationIndex!.Value);
                return RouteCrossings.DrawnPathRectClearance(stroke.Path, label, stroke.HalfWidth) < stroke.HalfWidth;
            } : null,
            ownershipMargin: automaticLabelOwnershipMargin,
            repairOwnership: true,
            searchBand: true,
            preferShaftAttachment: sideOnly,
            keepFallbackNearRoute: true,
            // A wholly inferred scene can exhaust its provisional label slots.
            // Check its final masks against cards and corridors as well as ports.
            onlyProtectedEndpoints: !sideOnly && !whollyInferred,
            // A label can interrupt its own straight shaft where space is tight.
            // Keep its bends, and every part of every competing route, visible.
            coversRouteStroke: label => strokes.Any(stroke =>
                RouteCrossings.DrawnPathRectClearance(!sideOnly && stroke.RelationIndex == label.RelationIndex ? stroke.Corners : stroke.Path, label, stroke.HalfWidth) < stroke.HalfWidth),
            components: scene.Boxes.Values.ToList(),
            titles: scene.Titles.Boundaries.Select(frame => (Rect)frame.Title!).ToList(),
            placementBottom: PlacementBottom(scene.ViewBox));
        return repairFixedCanvas || labels.Where((label, index) => !ReferenceEquals(label, scene.Labels[index])).Any()
            ? scene with { Arrowheads = arrowheads, Labels = labels } : scene;
    }

    LegendLayout ArchitectureLegendLayout(ArchScene scene, IReadOnlyList<LegendObstacle> obstacles)
    {
        double contentBottom = 0;
        foreach (var component in scene.Boxes.Values) contentBottom = Math.Max(contentBottom, component.Y + component.Height);
        foreach (var boundary in scene.Titles.Boundaries) contentBottom = Math.Max(contentBottom, boundary.Y + boundary.Height);
        return new LegendLayout(
            X: Layout.Margin,
            BaselineY: scene.ViewBox[1] - 16,
            Width: scene.ViewBox[0] - Layout.Margin * 2,
            MinTitleY: contentBottom + 8,
            Obstacles: obstacles,
            Unfit: meta.ContainsKey("legend") ? "error" : "hide",
            DiagramType: "architecture")
        {
            FixedViewBox = AuthoredViewBox(),
            // `process.env.ARCHIFY_QUALITY_PROFILE || qualityProfile` inside measureLegend: the effective profile.
            QualityProfile = qualityProfile,
        };
    }

    bool LegendFits(ArchScene scene, Func<JsonObject, RoutedPath?> routeFor, List<LabelRect>? labels = null)
    {
        if (architectureLegendEntries.Count == 0) return true;
        var byRelation = new JsMap<JsonObject, LabelRect>();
        foreach (var label in labels ?? scene.Labels) byRelation.Set(label.Relation, label);
        var obstacles = Legend.RelationshipLegendObstacles(connections,
            pointsFor: (conn, _) => routeFor(conn)?.Points ?? [],
            labelRectFor: (conn, _) => byRelation.Get(conn) is { } rect ? (Rect?)rect : null);
        return Legend.MeasureLegend(ctx.Diagnostics, architectureLegendEntries, ArchitectureLegendLayout(scene, obstacles) with { Unfit = "hide" }) is not null;
    }
}
