using System.Text.Json.Nodes;

namespace Archify.Net;

// A measured boundary: `{ ...boundary, authoredIndex, x, y, width, height, memberTop }`, later `{ ...boundary, y, height, title }`.
// A class: spreads are copies (Clone), and frames are compared by identity (`other !== frame`).
public sealed class ArchBoundary
{
    public required JsonObject Source { get; init; }
    public int AuthoredIndex { get; init; }
    public double X, Y, Width, Height, MemberTop, TitleGap;
    // Set on an adaptive grid only: the title's preferred font size and a region title centred on the top border.
    public double? TitleFont;
    public bool StraddlesTop;
    public BoundaryTitle? Title;
    public string? Label => Source.Str("label");
    public string? Kind => Source.Str("kind");
    // `frame.wraps.includes(box.id)`: the authored ids, compared as strings.
    public IEnumerable<string> Wraps => Source["wraps"].AsArrayOrEmpty().Select(id => id.Str0()).OfType<string>();
    public ArchBoundary Clone() => (ArchBoundary)MemberwiseClone();
    public static implicit operator Rect(ArchBoundary b) => new(b.X, b.Y, b.Width, b.Height);
}

public sealed class BoundaryTitle
{
    public double X, Y, Width, Height, FontSize, MinimumFontSize, BaselineOffset, AvailableWidth, MinimumWidth, LineHeight;
    // Two lines (wrappedTitle); null is the label on one line.
    public IReadOnlyList<string>? Lines;
    public bool StraddlesTop;
    public BoundaryTitle Clone() => (BoundaryTitle)MemberwiseClone();
    public static implicit operator Rect(BoundaryTitle t) => new(t.X, t.Y, t.Width, t.Height);
}

// `{ boundaries, readabilityProblem }` as resolveBoundaryTitles returns it.
public sealed record BoundaryTitles(List<ArchBoundary> Boundaries, string? ReadabilityProblem);

// The options frameBounds (architecture-boundaries.mjs) and its nesting pass read. The tiers of `layout.mode: auto` measure
// with whollyInferred and enforcesBoundaryTitleComposition alone.
sealed record FrameOptions(bool WhollyInferred, bool EnforcesTitle, bool AdaptiveGrid = false, bool FitCanvas = false,
    bool ChangeMarked = false, bool RequiresNested = false);

// The scene the boundary-title layout reads: `{ boxes, connectionLabels, titleRouteSegments, fixedMarkers, arrowBounds, allowBottomRail, clearsInk }`.
sealed record TitleScene(JsMap<string, Box> Boxes, IReadOnlyList<LabelRect> ConnectionLabels, IReadOnlyList<Segment> TitleRouteSegments,
    IReadOnlyList<ArrowheadMarker>? FixedMarkers = null, IReadOnlyList<Rect>? ArrowBounds = null, bool? AllowBottomRail = null, Func<Rect, bool>? ClearsInk = null);

// architecture-boundaries.mjs at v3.5.0, and boundaryInsets (automatic-placement.mjs).
public sealed partial class ArchitectureCompiler
{
    public static bool RectContains(Rect outer, Rect inner)
    {
        const double epsilon = 1e-9;
        return outer.X <= inner.X + epsilon
            && outer.Y <= inner.Y + epsilon
            && outer.X + outer.Width + epsilon >= inner.X + inner.Width
            && outer.Y + outer.Height + epsilon >= inner.Y + inner.Height;
    }

    internal static class Layout
    {
        public const double DefaultW = 120;
        public const double DefaultH = 60;
        public const double Margin = 40;
        public const double BoundaryLabelClearance = 4;
        public const double BoundaryLabelFontPreferred = 9;
        public const double BoundaryLabelFontMinimum = 6;
        public const double BoundaryLabelMaskHeight = 16;
        public const double BoundaryLabelRailGap = 2;
        public const double BoundaryLabelFrameInset = 4;
        public const double AutomaticTitleGap = 10;
        public const double NestedFrameGap = 18;
        public const double LegendH = 28;
    }

    // `boundaryInsets(pad = 30, composedTitle)`: the composed title rail needs 16px plus 4px on either side.
    internal static (double Side, double Top, double Bottom) BoundaryInsets(double pad, bool composedTitle) =>
        (pad, Math.Max(pad, composedTitle ? 24 : 22), 20);

    // gridBoundaryInsets (grid-metrics.mjs).
    internal static (double Side, double Top, double Bottom) GridBoundaryInsets(double? pad) =>
        pad is { } side ? (side, Math.Max(side, 24), 18) : (18, 26, 18);

    static double BoundaryLabelWidth(string? label, double fontSize, double padding = 10) =>
        Math.Max(30, Utils.TextUnits(label) * fontSize * 0.6 + padding);

    internal static BoundaryTitle MeasureBoundaryTitle(ArchBoundary boundary, double minimumFontSize)
    {
        double pillPad = boundary.StraddlesTop ? 32 : 10;
        var availableWidth = Math.Max(0, boundary.Width - Layout.BoundaryLabelFrameInset * 2);
        var units = Utils.TextUnits(boundary.Label);
        var fitted = units > 0
            ? (availableWidth - pillPad) / (units * 0.6)
            : Layout.BoundaryLabelFontPreferred;
        var preferredFontSize = Math.Max(boundary.TitleFont ?? Layout.BoundaryLabelFontPreferred, minimumFontSize);
        var fontSize = Math.Max(minimumFontSize, Math.Min(preferredFontSize, fitted));
        var desiredWidth = BoundaryLabelWidth(boundary.Label, fontSize, pillPad);
        var width = Math.Min(availableWidth, desiredWidth);
        var title = new BoundaryTitle
        {
            Width = width,
            FontSize = fontSize,
            MinimumFontSize = minimumFontSize,
            AvailableWidth = availableWidth,
            MinimumWidth = BoundaryLabelWidth(boundary.Label, minimumFontSize, pillPad),
        };
        if (boundary.StraddlesTop)
        {
            title.Height = Math.Max(24, Math.Ceiling(fontSize + 12));
            title.X = boundary.X + Math.Max(Layout.BoundaryLabelFrameInset, (boundary.Width - width) / 2);
            title.Y = boundary.Y - title.Height / 2;
            title.BaselineOffset = title.Height / 2 + fontSize * 0.35;
            title.StraddlesTop = true;
            return title;
        }
        title.Height = Math.Max(Layout.BoundaryLabelMaskHeight, Math.Ceiling(fontSize + 7));
        // Spend spare title-rail space above the first card without moving the
        // frame into a neighboring lane when the desktop font floor grows.
        var space = boundary.MemberTop - boundary.Y - Layout.BoundaryLabelFrameInset - title.Height;
        var gap = Math.Max(Layout.BoundaryLabelClearance, Math.Min(boundary.TitleGap, space));
        title.X = boundary.X + Layout.BoundaryLabelFrameInset;
        title.Y = boundary.MemberTop - gap - title.Height;
        title.BaselineOffset = fontSize + 4;
        return title;
    }

    // A centred entrance and exits can divide both title rails. Keep the
    // font size and fit two complete lines in the existing top inset.
    static BoundaryTitle? WrappedTitle(ArchBoundary boundary, BoundaryTitle title)
    {
        var fontSize = title.FontSize;
        var lineHeight = Math.Ceiling(fontSize + 2);
        var height = 2 * lineHeight + 2;
        var y = boundary.MemberTop - Layout.BoundaryLabelClearance - height;
        if (!double.IsFinite(y) || y < boundary.Y + Layout.BoundaryLabelRailGap || boundary.Label is not { Length: > 0 } label) return null;
        double Measure(string line) => TextFit.FitCardText(line, double.PositiveInfinity, fontSize, fontSize).Advance;
        if (Measure(label) > 2 * (title.Width - 10)) return null;
        BoundaryTitle? best = null;
        var index = 0;
        foreach (var segment in Js.WordBreaks(label))
        {
            string[] lines = [label[..index], label[index..]];
            index += segment.Length;
            if (lines.Any(line => Utils.TextUnits(Js.Trim(line)) <= 2) || Js.IsPunctuation(Js.CodePointOf(Js.TrimStart(lines[1])))) continue;
            var width = Math.Max(30, Math.Ceiling(lines.Max(Measure)) + 10);
            if (width >= (best?.Width ?? title.Width)) continue;
            best = title.Clone();
            (best.Y, best.Width, best.Height, best.Lines, best.LineHeight, best.BaselineOffset) = (y, width, height, lines, lineHeight, lineHeight);
        }
        return best;
    }

    static bool HorizontalOverlap(Rect left, Rect right) => left.X < right.X + right.Width && left.X + left.Width > right.X;

    // `forRouting`: `{ ...boundary, radius }`.
    static List<Frame> ForRouting(IEnumerable<ArchBoundary> boundaries) => boundaries.Select(boundary => new Frame(
        boundary.X, boundary.Y, boundary.Width, boundary.Height,
        Radius: boundary.Kind == "security-group" ? 8 : 12, Kind: boundary.Kind, Label: boundary.Label, Id: boundary.Source["id"]?.DeepClone())).ToList();

    // ---- Boundaries computed from the `wraps` id list ---------------------------
    static ArchBoundary? BoundaryRect(JsonObject boundary, int authoredIndex, JsMap<string, Box> boxes, FrameOptions options, IReadOnlyList<SceneRoute>? internalRoutes)
    {
        var (whollyInferred, enforcesTitle, adaptiveGrid, fitCanvas, changeMarkedDiagram, _) = options;
        var members = boundary["wraps"].AsArrayOrEmpty().Select(id => id.Str0() is { } key ? boxes.Get(key) : null).OfType<Box>().ToList();
        if (members.Count == 0 || members.Any(m => !Geometry.IsFinitePoint(m.X, m.Y, m.Width, m.Height))) return null;
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;
        foreach (var member in members)
        {
            minX = Math.Min(minX, member.X);
            minY = Math.Min(minY, member.Y);
            maxX = Math.Max(maxX, member.X + member.Width);
            maxY = Math.Max(maxY, member.Y + member.Height);
        }
        // `pad = 30` defaults only an absent pad; an explicit null reads as 0 in the arithmetic.
        double? authoredPad = boundary.ContainsKey("pad") ? (boundary["pad"] is null ? 0 : boundary["pad"]!.D()) : null;
        var (pad, top, bottom) = adaptiveGrid ? GridBoundaryInsets(authoredPad) : BoundaryInsets(authoredPad ?? 30, enforcesTitle);
        // Once a bypass has a lane around an intervening card, its turns are
        // also contents of the frame. Leave the top title rail above that lane.
        if (internalRoutes is not null && whollyInferred && authoredPad is null)
        {
            var bottomOfCards = maxY;
            var wraps = boundary["wraps"].AsArrayOrEmpty().Select(id => id.Str0()).ToList();
            foreach (var route in internalRoutes)
            {
                if (!wraps.Contains(route.Relation.Str("from")) || !wraps.Contains(route.Relation.Str("to"))) continue;
                for (var index = 1; index < route.Points.Count - 1; index++)
                {
                    var (x, y) = route.Points[index];
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    if (y > bottomOfCards) maxY = Math.Max(Math.Max(maxY, y), bottomOfCards + RoutingGeometry.BYPASS_CLEARANCE);
                }
            }
        }
        var left = fitCanvas ? Math.Max(0, minX - pad) : minX - pad;
        var upper = fitCanvas ? Math.Max(0, minY - top) : minY - top;
        var straddlesTop = adaptiveGrid && boundary.Str("kind") == "region" && authoredPad is null && !changeMarkedDiagram && upper >= 14;
        return new ArchBoundary
        {
            Source = boundary,
            AuthoredIndex = authoredIndex,
            X = left,
            Y = upper,
            Width = maxX + pad - left,
            Height = maxY + bottom - upper,
            MemberTop = minY,
            TitleFont = adaptiveGrid && authoredPad is null ? straddlesTop ? 12 : 11 : null,
            StraddlesTop = straddlesTop,
            TitleGap = (whollyInferred || adaptiveGrid) && authoredPad is null ? Layout.AutomaticTitleGap : Layout.BoundaryLabelClearance,
        };
    }

    sealed class NestedFrame(ArchBoundary boundary, JsSet<string> members)
    {
        public ArchBoundary Boundary = boundary;
        public JsSet<string> Members { get; } = members;
    }

    static List<ArchBoundary> ContainNestedBoundaryFrames(List<ArchBoundary> boundaries, FrameOptions options)
    {
        if (!options.WhollyInferred || boundaries.Count < 2) return boundaries;
        var entries = boundaries.Select(boundary =>
        {
            var members = new JsSet<string>();
            foreach (var id in boundary.Wraps) members.Add(id);
            return new NestedFrame(boundary, members);
        }).ToList();
        var innerFirst = entries.ToList();
        Js.Sort(innerFirst, (a, b) => a.Members.Count - b.Members.Count);
        foreach (var child in innerFirst)
        {
            foreach (var parent in entries)
            {
                if (child.Members.Count >= parent.Members.Count) continue;
                if (!child.Members.All(id => parent.Members.Has(id))) continue;
                var outer = parent.Boundary;
                var inner = child.Boundary;
                // Explicit padding keeps the deployment profile's existing overflow repair only.
                var autoPad = !outer.Source.ContainsKey("pad");
                if (!autoPad && (!options.RequiresNested || RectContains(outer, inner))) continue;
                var gap = autoPad ? Layout.NestedFrameGap : 2 * Layout.BoundaryLabelFrameInset;
                var titleSpace = Layout.BoundaryLabelFrameInset + Layout.BoundaryLabelMaskHeight + outer.TitleGap;
                var x = Math.Min(outer.X, inner.X - gap);
                var y = Math.Min(outer.Y, inner.Y - (autoPad ? titleSpace : gap));
                var right = Math.Max(outer.X + outer.Width, inner.X + inner.Width + gap);
                var bottom = Math.Max(outer.Y + outer.Height, inner.Y + inner.Height + gap);
                var grown = outer.Clone();
                grown.X = x;
                grown.Y = y;
                grown.Width = right - x;
                grown.Height = bottom - y;
                // Treat the child frame as content so the parent's title clears its top edge.
                if (autoPad) grown.MemberTop = Math.Min(outer.MemberTop, inner.Y);
                parent.Boundary = grown;
            }
        }
        return entries.Select(entry => entry.Boundary).ToList();
    }

    double[] AutoViewBoxFor(JsMap<string, Box> boxes, IEnumerable<Rect> candidateBoundaries, IEnumerable<Rect> extraRects)
    {
        double maxX = 0;
        double maxY = 0;
        var candidates = candidateBoundaries.ToList();
        foreach (var rects in new[] { boxes.Values.Select(b => (Rect)b), candidates, extraRects })
        {
            foreach (var rect in rects)
            {
                if (!Geometry.IsFinitePoint(rect.X, rect.Y, rect.Width, rect.Height)) continue;
                maxX = Math.Max(maxX, rect.X + rect.Width);
                maxY = Math.Max(maxY, rect.Y + rect.Height);
            }
        }
        var width = Math.Ceiling(maxX + (adaptiveGrid && candidates.Count > 0 ? 22 : Layout.Margin));
        double inlineTitleWidth = adaptiveGrid ? 62 : 0;
        var footprint = Legend.LegendFootprint(architectureLegendEntries, Math.Max(1, width - Layout.Margin * 2), inlineTitleWidth: inlineTitleWidth);
        if (footprint.MinWidth > width - Layout.Margin * 2)
        {
            width = Math.Ceiling(footprint.MinWidth + Layout.Margin * 2);
            footprint = Legend.LegendFootprint(architectureLegendEntries, width - Layout.Margin * 2, inlineTitleWidth: inlineTitleWidth);
        }
        var bottomReserve = adaptiveGrid && architectureLegendEntries.Count > 0 ? 58 + footprint.ExtraHeight : Layout.Margin + Layout.LegendH + footprint.ExtraHeight;
        return [width, Math.Ceiling(maxY + bottomReserve)];
    }

    double ResolvedViewBoxWidth(JsMap<string, Box> boxes, IEnumerable<Rect> candidateBoundaries, IEnumerable<Rect> connectionGeometry)
    {
        if (meta.Arr("viewBox") is { Count: > 0 } authored && authored[0] is JsonValue first
            && first.GetValueKind() == System.Text.Json.JsonValueKind.Number && double.IsFinite(first.D()))
            return first.D();
        return AutoViewBoxFor(boxes, candidateBoundaries, connectionGeometry)[0];
    }

    ArchBoundary ExpandBoundaryForReadableTitle(ArchBoundary boundary, double minimumFontSize)
    {
        if (!enforcesBoundaryTitleComposition) return boundary;
        var requiredWidth = BoundaryLabelWidth(boundary.Label, minimumFontSize) + Layout.BoundaryLabelFrameInset * 2;
        var extra = Math.Max(0, requiredWidth - boundary.Width);
        if (extra == 0 || double.IsNaN(extra)) return boundary;
        var expanded = boundary.Clone();
        expanded.X = Math.Max(0, boundary.X - extra / 2);
        expanded.Width = boundary.Width + extra;
        return expanded;
    }

    // A route through a title disappears under its mask and reads as struck-through
    // text. Keep a clear title in place and favour the centre of the rail
    // over squeezing an automatic badge against the next entrance.
    void SlideTitleOffRoutes(ArchBoundary boundary, BoundaryTitle title, IReadOnlyList<BoundaryTitle> placedTitles, TitleScene scene)
    {
        if (!enforcesBoundaryTitleComposition && !changeMarkedDiagram) return;
        var allowBottomRail = scene.AllowBottomRail ?? (whollyInferred || changeMarkedDiagram);
        var arrowBounds = scene.ArrowBounds ?? [];
        var segments = scene.TitleRouteSegments;
        var badgeWidth = ChangeMarks.ChangeFrameBadgeWidth(boundary.Source);
        var roomyRail = whollyInferred || adaptiveGrid;
        List<Rect> obstacles = [.. placedTitles.Select(t => (Rect)t), .. scene.Boxes.Values.Select(b => (Rect)b), .. scene.ConnectionLabels.Select(l => (Rect)l)];
        bool Clear(double x, double y, BoundaryTitle shape)
        {
            var rect = new Rect(x, y, shape.Width + badgeWidth, shape.Height);
            return !segments.Any(segment => Geometry.SegmentIntersectsRect(segment, rect, 2))
                && !arrowBounds.Any(bounds => Geometry.RectsOverlap(rect, bounds, Layout.BoundaryLabelClearance))
                && !obstacles.Any(other => Geometry.RectsOverlap(rect, other))
                && (scene.ClearsInk is null || scene.ClearsInk(rect));
        }
        var inset = adaptiveGrid ? 12 : Layout.BoundaryLabelFrameInset;
        var left = boundary.X + inset;
        var endOfRail = boundary.X + boundary.Width - inset - badgeWidth;
        // A rail can have a wide clear interval between two outgoing routes
        // even when the left, centre and right positions are all occupied.
        double? GapOnRail(double y, BoundaryTitle shape, bool bottom = false)
        {
            var footprint = shape.Width + badgeWidth;
            var right = endOfRail - shape.Width;
            var centre = (left + right) / 2;
            double[] anchors = bottom ? [left, centre, right] : [shape.X];
            bool Fits(double x) => Clear(x, y, shape);
            if (!roomyRail && Fits(anchors[0])) return anchors[0];
            // Project only the ink crossing this rail onto its horizontal axis.
            // A nearby pill or arrowhead also needs room alongside the badge.
            const double captionGap = 12;
            var blockers = new List<(double Low, double High, double Gap)>();
            foreach (var (start, end) in segments)
            {
                if (Math.Max(start.Y, end.Y) < y - 2 || Math.Min(start.Y, end.Y) > y + shape.Height + 2) continue;
                blockers.Add((Math.Min(start.X, end.X), Math.Max(start.X, end.X), RoutingGeometry.BYPASS_CLEARANCE));
            }
            foreach (var label in scene.ConnectionLabels.Select(l => (Rect)l).Concat(arrowBounds))
            {
                var room = roomyRail ? captionGap : 0;
                if (label.Y >= y + shape.Height + room || label.Y + label.Height + room <= y) continue;
                blockers.Add((label.X, label.X + label.Width, captionGap));
            }
            List<double> Slots(double limit)
            {
                var slots = new List<double> { right };
                foreach (var (low, high, gap) in blockers)
                {
                    slots.Add(high + Math.Min(limit, gap));
                    slots.Add(low - Math.Min(limit, gap) - footprint);
                }
                slots = slots.Where(x => x >= left && x <= right).ToList();
                Js.Sort(slots, (a, b) => a - b);
                return slots;
            }
            static double? Find(IEnumerable<double> values, Func<double, bool> test)
            {
                foreach (var value in values) if (test(value)) return value;
                return null;
            }
            if (roomyRail && left <= right)
            {
                foreach (var limit in new[] { RoutingGeometry.BYPASS_CLEARANCE, 14 })
                {
                    bool Roomy(double x) => blockers.All(blocker =>
                        Math.Max(x - blocker.High, blocker.Low - x - footprint) >= Math.Min(limit, blocker.Gap)) && Fits(x);
                    // The final route pass can free the original left inset after a
                    // provisional label pushed the title towards the centre.
                    if (adaptiveGrid)
                    {
                        if (Roomy(centre)) return centre;
                        // Pick the valid clear position closest to exact geometric center
                        // (minimal nudge past any crossing vertical connector rather than
                        // jumping all the way to the leftmost interval).
                        var intervalSlots = Slots(limit);
                        List<double> ends = [left, .. intervalSlots];
                        var candidates = intervalSlots.Concat(ends.Skip(1).Select((x, i) => (x + ends[i]) / 2)).Append(left).Append(right).Where(Roomy).ToList();
                        Js.Sort(candidates, (a, b) => Math.Abs(a - centre) - Math.Abs(b - centre));
                        if (candidates.Count > 0) return candidates[0];
                    }
                    if ((Find([left, anchors[0], centre], Roomy) ?? Find(Slots(limit), Roomy)) is { } preferred) return preferred;
                }
            }
            // A constrained rail can still fit the original collision-free badge.
            return Find(anchors, Fits) ?? Find(Slots(8), Fits);
        }
        if (GapOnRail(title.Y, title) is { } top)
        {
            title.X = top;
            return;
        }
        if (!allowBottomRail) return;
        // Wide titles sometimes cannot fit on either side of a route on the top
        // rail. Try the unused bottom inset before changing the frame's footprint.
        var bottomRail = boundary.Y + boundary.Height - title.Height - Layout.BoundaryLabelRailGap;
        if (GapOnRail(bottomRail, title, true) is { } bottomX)
        {
            title.X = bottomX;
            title.Y = bottomRail;
            title.StraddlesTop = false;
            return;
        }
        if (scene.ClearsInk is null || changeMarkedDiagram) return;
        if (WrappedTitle(boundary, title) is not { } wrapped) return;
        // A shifted title can fit back at the inset even when the blocker
        // offsets would put its shorter, wrapped mask outside the frame.
        if ((GapOnRail(wrapped.Y, wrapped) ?? (Clear(left, wrapped.Y, wrapped) ? left : null)) is not { } wrappedX) return;
        (title.X, title.Y, title.Width, title.Height, title.Lines, title.LineHeight, title.BaselineOffset) =
            (wrappedX, wrapped.Y, wrapped.Width, wrapped.Height, wrapped.Lines, wrapped.LineHeight, wrapped.BaselineOffset);
        title.StraddlesTop = false;
    }

    List<ArchBoundary> LayoutBoundaryTitles(List<ArchBoundary> rawBoundaries, double minimumFontSize, TitleScene scene)
    {
        var placedTitles = new List<BoundaryTitle>();
        var measured = new JsMap<int, (ArchBoundary Boundary, BoundaryTitle Title)>();
        var ordered = rawBoundaries.Select((boundary, index) => (Boundary: boundary, Index: index)).ToList();
        Js.Sort(ordered, (left, right) =>
        {
            var areaDelta = left.Boundary.Width * left.Boundary.Height - right.Boundary.Width * right.Boundary.Height;
            return areaDelta != 0 && !double.IsNaN(areaDelta) ? areaDelta : left.Index - right.Index;
        });

        foreach (var entry in ordered)
        {
            var index = entry.Index;
            var boundary = ExpandBoundaryForReadableTitle(entry.Boundary, minimumFontSize);
            var title = MeasureBoundaryTitle(boundary, minimumFontSize);
            var guard = 0;
            while (guard < rawBoundaries.Count + scene.Boxes.Count + 1)
            {
                guard += 1;
                var blockers = placedTitles.Select(t => (Rect)t).Concat(scene.Boxes.Values.Select(b => (Rect)b))
                    .Where(candidate => HorizontalOverlap(title, candidate) && Geometry.RectsOverlap(title, candidate)).ToList();
                if (blockers.Count == 0) break;
                var min = double.PositiveInfinity;
                foreach (var blocker in blockers) min = Math.Min(min, blocker.Y - Layout.BoundaryLabelRailGap - title.Height);
                title.Y = min;
                title.StraddlesTop = false;
            }
            // The top rail can run out of space even after reducing its inset,
            // e.g. a pinned card or multiple titles stacked over the same card.
            if (fitCanvas && title.Y < Layout.BoundaryLabelFrameInset)
            {
                const double inset = Layout.BoundaryLabelFrameInset;
                title.Y = boundary.Y + boundary.Height - title.Height - inset;
                title.StraddlesTop = false;
                var below = scene.Boxes.Values.Select(b => (Rect)b).Concat(placedTitles.Select(t => (Rect)t)).ToList();
                Js.Sort(below, (a, b) => a.Y - b.Y);
                foreach (var blocker in below)
                    if (Geometry.RectsOverlap(title, blocker, inset)) title.Y = blocker.Y + blocker.Height + inset;
                boundary = boundary.Clone();
                boundary.Height = Math.Max(boundary.Height, title.Y + title.Height + inset - boundary.Y);
            }
            SlideTitleOffRoutes(boundary, title, placedTitles, scene);
            placedTitles.Add(title);
            measured.Set(index, (boundary, title));
        }

        var measuredFrames = rawBoundaries.Select((_, index) =>
        {
            var (boundary, title) = measured.Get(index);
            var bottom = boundary.Y + boundary.Height;
            // Profile-less schema-v1 inputs keep their legacy boundary geometry. A
            // quality profile opts into the stricter title-composition contract and
            // may expand the frame to contain an adapted title rail. A straddling
            // region title intentionally centers on the top border line.
            var y = enforcesBoundaryTitleComposition && !title.StraddlesTop
                ? Math.Min(boundary.Y, title.Y - Layout.BoundaryLabelFrameInset)
                : boundary.Y;
            var result = boundary.Clone();
            result.Y = y;
            result.Height = bottom - y;
            result.Title = title;
            return result;
        }).ToList();
        // Resolve stacked titles first. Otherwise the parent of a moved
        // title can take its old slot and obscure exactly the same arrow.
        if (scene.FixedMarkers is { Count: > 0 } markers)
        {
            var retry = scene with { AllowBottomRail = true, ArrowBounds = markers.Select(marker => marker.Bounds).ToList() };
            foreach (var frame in measuredFrames)
                if (markers.Any(marker => Arrowhead.MaskCoversArrowhead(frame.Title!, marker)))
                    SlideTitleOffRoutes(frame, frame.Title!, placedTitles.Where(title => !ReferenceEquals(title, frame.Title)).ToList(), retry);
        }
        return ContainNestedBoundaryFrames(measuredFrames, FrameOptionsOf);
    }

    // ---- Routing state ----------------------------------------------------------
    // Routing reads components, connections and the member-derived boundary frames (so an
    // automatic route never borrows a frame border as its corridor), never the
    // title-expanded frames or the viewBox.
    FrameOptions FrameOptionsOf => new(whollyInferred, enforcesBoundaryTitleComposition, adaptiveGrid, fitCanvas, changeMarkedDiagram, requiresNestedBoundaryMembership);

    List<ArchBoundary> BoundsFor(JsMap<string, Box> boxes, IReadOnlyList<SceneRoute>? internalRoutes = null) =>
        FrameBounds(arch["boundaries"].AsArrayOrEmpty(), boxes, FrameOptionsOf, internalRoutes);

    internal static List<ArchBoundary> FrameBounds(IEnumerable<JsonNode?> boundaries, JsMap<string, Box> boxes, FrameOptions options,
        IReadOnlyList<SceneRoute>? internalRoutes = null)
    {
        var bounds = new List<ArchBoundary>();
        var authoredIndex = 0;
        foreach (var node in boundaries)
        {
            if (node is JsonObject boundary && BoundaryRect(boundary, authoredIndex, boxes, options, internalRoutes) is { } rect) bounds.Add(rect);
            authoredIndex++;
        }
        return ContainNestedBoundaryFrames(bounds, options);
    }

    BoundaryTitles ResolveBoundaryTitles(TitleScene scene, IReadOnlyList<Rect> connectionGeometry, List<ArchBoundary> rawBoundaries)
    {
        var boxes = scene.Boxes;
        if (!enforcesBoundaryTitleComposition || rawBoundaries.Count == 0)
            return new(LayoutBoundaryTitles(rawBoundaries, Layout.BoundaryLabelFontMinimum, scene), null);

        const int maximumIterations = 32;
        const double minimumFontSizeBuffer = 1e-6;
        var candidateBoundaries = rawBoundaries;
        for (var iteration = 0; iteration < maximumIterations; iteration += 1)
        {
            var budgetViewBoxWidth = ResolvedViewBoxWidth(boxes, candidateBoundaries.Select(b => (Rect)b), connectionGeometry);
            var minimumFontSize = Math.Max(
                Layout.BoundaryLabelFontMinimum,
                DesktopReadability.MinimumReadableSourceTextPx(budgetViewBoxWidth) + minimumFontSizeBuffer);
            var nextBoundaries = LayoutBoundaryTitles(rawBoundaries, minimumFontSize, scene);
            var finalViewBoxWidth = ResolvedViewBoxWidth(boxes, nextBoundaries.Select(b => (Rect)b), connectionGeometry);
            var finalMinimumFontSize = Math.Max(
                Layout.BoundaryLabelFontMinimum,
                DesktopReadability.MinimumReadableSourceTextPx(finalViewBoxWidth));
            if (minimumFontSize >= finalMinimumFontSize) return new(nextBoundaries, null);
            candidateBoundaries = nextBoundaries;
        }

        var lastViewBoxWidth = ResolvedViewBoxWidth(boxes, candidateBoundaries.Select(b => (Rect)b), connectionGeometry);
        return new(candidateBoundaries,
            $"[composition/desktop-readability] Boundary title layout did not converge after {Js.Num(maximumIterations)} iterations for the final {Js.Num(lastViewBoxWidth)}px viewBox — shorten boundary labels, provide a wider authored viewBox, or move wrapped components closer to the left edge.");
    }
}
