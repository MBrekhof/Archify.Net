using System.Text.Json.Nodes;

namespace Archify.Net;

// A measured boundary: `{ ...boundary, authoredIndex, x, y, width, height, memberTop }`, later `{ ...boundary, y, height, title }`.
// A class: spreads are copies (Clone), and frames are compared by identity (`other !== frame`).
public sealed class ArchBoundary
{
    public required JsonObject Source { get; init; }
    public int AuthoredIndex { get; init; }
    public double X, Y, Width, Height, MemberTop;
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
    public double X, Y, Width, Height, FontSize, MinimumFontSize, BaselineOffset, AvailableWidth, MinimumWidth;
    public BoundaryTitle Clone() => (BoundaryTitle)MemberwiseClone();
    public static implicit operator Rect(BoundaryTitle t) => new(t.X, t.Y, t.Width, t.Height);
}

// `{ boundaries, readabilityProblem }` as resolveBoundaryTitles returns it.
public sealed record BoundaryTitles(List<ArchBoundary> Boundaries, string? ReadabilityProblem);

// The scene the boundary-title layout reads: `{ boxes, connectionLabels, titleRouteSegments }`.
sealed record TitleScene(JsMap<string, Box> Boxes, IReadOnlyList<LabelRect> ConnectionLabels, IReadOnlyList<Segment> TitleRouteSegments);

// architecture-boundaries.mjs at v3.3.5, and boundaryInsets (automatic-placement.mjs).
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

    static class Layout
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
        public const double LegendH = 28;
    }

    // `boundaryInsets(pad = 30, composedTitle)`: the composed title rail needs 16px plus 4px on either side.
    internal static (double Side, double Top, double Bottom) BoundaryInsets(double pad, bool composedTitle) =>
        (pad, Math.Max(pad, composedTitle ? 24 : 22), 20);

    static double BoundaryLabelWidth(string? label, double fontSize) => Math.Max(30, Utils.TextUnits(label) * fontSize * 0.6 + 10);

    static BoundaryTitle MeasureBoundaryTitle(ArchBoundary boundary, double minimumFontSize)
    {
        var availableWidth = Math.Max(0, boundary.Width - Layout.BoundaryLabelFrameInset * 2);
        var units = Utils.TextUnits(boundary.Label);
        var fitted = units > 0
            ? (availableWidth - 10) / (units * 0.6)
            : Layout.BoundaryLabelFontPreferred;
        var preferredFontSize = Math.Max(Layout.BoundaryLabelFontPreferred, minimumFontSize);
        var fontSize = Math.Max(minimumFontSize, Math.Min(preferredFontSize, fitted));
        var desiredWidth = BoundaryLabelWidth(boundary.Label, fontSize);
        var height = Math.Max(Layout.BoundaryLabelMaskHeight, Math.Ceiling(fontSize + 7));
        return new BoundaryTitle
        {
            X = boundary.X + Layout.BoundaryLabelFrameInset,
            Y = boundary.MemberTop - Layout.BoundaryLabelClearance - height,
            Width = Math.Min(availableWidth, desiredWidth),
            Height = height,
            FontSize = fontSize,
            MinimumFontSize = minimumFontSize,
            BaselineOffset = fontSize + 4,
            AvailableWidth = availableWidth,
            MinimumWidth = BoundaryLabelWidth(boundary.Label, minimumFontSize),
        };
    }

    static bool HorizontalOverlap(Rect left, Rect right) => left.X < right.X + right.Width && left.X + left.Width > right.X;

    // `forRouting`: `{ ...boundary, radius }`.
    static List<Frame> ForRouting(IEnumerable<ArchBoundary> boundaries) => boundaries.Select(boundary => new Frame(
        boundary.X, boundary.Y, boundary.Width, boundary.Height,
        Radius: boundary.Kind == "security-group" ? 8 : 12, Kind: boundary.Kind, Label: boundary.Label, Id: boundary.Source["id"]?.DeepClone())).ToList();

    // ---- Boundaries computed from the `wraps` id list ---------------------------
    ArchBoundary? BoundaryRect(JsonObject boundary, int authoredIndex, JsMap<string, Box> boxes)
    {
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
        var authoredPad = boundary.ContainsKey("pad") ? (boundary["pad"] is null ? 0 : boundary["pad"]!.D()) : 30;
        var (pad, topPad, bottom) = BoundaryInsets(authoredPad, enforcesBoundaryTitleComposition);
        return new ArchBoundary
        {
            Source = boundary,
            AuthoredIndex = authoredIndex,
            X = minX - pad,
            Y = minY - topPad,
            Width = maxX - minX + pad * 2,
            Height = maxY - minY + topPad + bottom,
            MemberTop = minY,
        };
    }

    sealed class NestedFrame(ArchBoundary boundary, JsSet<string> members)
    {
        public ArchBoundary Boundary = boundary;
        public JsSet<string> Members { get; } = members;
    }

    List<ArchBoundary> ContainNestedBoundaryFrames(List<ArchBoundary> boundaries)
    {
        if (!fitInferredBoundaryNesting) return boundaries;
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
                if (child.Members.Count >= parent.Members.Count || RectContains(parent.Boundary, child.Boundary)) continue;
                if (!child.Members.All(id => parent.Members.Has(id))) continue;
                // The child may request more padding than its parent. Leave a visible
                // gap between the frames without moving any inferred component.
                const double gap = 8;
                var outer = parent.Boundary;
                var inner = child.Boundary;
                var x = Math.Min(outer.X, inner.X - gap);
                var y = Math.Min(outer.Y, inner.Y - gap);
                var right = Math.Max(outer.X + outer.Width, inner.X + inner.Width + gap);
                var bottom = Math.Max(outer.Y + outer.Height, inner.Y + inner.Height + gap);
                var grown = outer.Clone();
                grown.X = x;
                grown.Y = y;
                grown.Width = right - x;
                grown.Height = bottom - y;
                parent.Boundary = grown;
            }
        }
        return entries.Select(entry => entry.Boundary).ToList();
    }

    double[] AutoViewBoxFor(JsMap<string, Box> boxes, IEnumerable<Rect> candidateBoundaries, IEnumerable<Rect> extraRects)
    {
        double maxX = 0;
        double maxY = 0;
        foreach (var rects in new[] { boxes.Values.Select(b => (Rect)b), candidateBoundaries, extraRects })
        {
            foreach (var rect in rects)
            {
                if (!Geometry.IsFinitePoint(rect.X, rect.Y, rect.Width, rect.Height)) continue;
                maxX = Math.Max(maxX, rect.X + rect.Width);
                maxY = Math.Max(maxY, rect.Y + rect.Height);
            }
        }
        var width = Math.Ceiling(maxX + Layout.Margin);
        var footprint = Legend.LegendFootprint(architectureLegendEntries, Math.Max(1, width - Layout.Margin * 2));
        if (footprint.MinWidth > width - Layout.Margin * 2)
        {
            width = Math.Ceiling(footprint.MinWidth + Layout.Margin * 2);
            footprint = Legend.LegendFootprint(architectureLegendEntries, width - Layout.Margin * 2);
        }
        return [width, Math.Ceiling(maxY + Layout.Margin + Layout.LegendH + footprint.ExtraHeight)];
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
        expanded.X = boundary.X - extra / 2;
        expanded.Width = boundary.Width + extra;
        return expanded;
    }

    // A route through a title disappears under its mask and reads as struck-through
    // text. Keep the left rail position when it is clear; otherwise slide the title
    // along its rail to the nearest clear position inside the frame.
    void SlideTitleOffRoutes(ArchBoundary boundary, BoundaryTitle title, IReadOnlyList<BoundaryTitle> placedTitles, TitleScene scene,
        bool? allowBottomRail = null)
    {
        var bottomRailAllowed = allowBottomRail ?? (whollyInferred || changeMarkedDiagram);
        if (!enforcesBoundaryTitleComposition && !changeMarkedDiagram) return;
        var footprint = title.Width + ChangeMarks.ChangeFrameBadgeWidth(boundary.Source);
        var segments = scene.TitleRouteSegments;
        bool Clear(double x, double y)
        {
            var rect = new Rect(x, y, footprint, title.Height);
            return !segments.Any(segment => Geometry.SegmentIntersectsRect(segment, rect, 2))
                && !placedTitles.Select(t => (Rect)t).Concat(scene.Boxes.Values.Select(b => (Rect)b)).Concat(scene.ConnectionLabels.Select(l => (Rect)l))
                    .Any(other => Geometry.RectsOverlap(rect, other));
        }
        if (Clear(title.X, title.Y)) return;
        var left = boundary.X + Layout.BoundaryLabelFrameInset;
        var right = boundary.X + boundary.Width - Layout.BoundaryLabelFrameInset - footprint;
        var band = segments.Where(segment =>
            Math.Max(segment.Start.Y, segment.End.Y) >= title.Y - 2 && Math.Min(segment.Start.Y, segment.End.Y) <= title.Y + title.Height + 2).ToList();
        var labelBlockers = scene.ConnectionLabels.Where(label => label.Y < title.Y + title.Height && label.Y + label.Height > title.Y).ToList();
        var candidates = new List<double> { right };
        foreach (var segment in band)
        {
            candidates.Add(Math.Max(segment.Start.X, segment.End.X) + 8);
            candidates.Add(Math.Min(segment.Start.X, segment.End.X) - 8 - footprint);
        }
        foreach (var label in labelBlockers)
        {
            candidates.Add(label.X + label.Width + 8);
            candidates.Add(label.X - 8 - footprint);
        }
        candidates = candidates.Where(value => value >= left && value <= right).ToList();
        Js.Sort(candidates, (a, b) => a - b);
        foreach (var x in candidates)
        {
            if (!Clear(x, title.Y)) continue;
            title.X = x;
            return;
        }
        if (!bottomRailAllowed) return;
        // Wide titles sometimes cannot fit on either side of a route on the top
        // rail. Try the unused bottom inset before changing the frame's footprint.
        var bottomRail = boundary.Y + boundary.Height - title.Height - Layout.BoundaryLabelFrameInset;
        foreach (var value in new[] { left, (left + right) / 2, right })
        {
            if (!Clear(value, bottomRail)) continue;
            title.X = value;
            title.Y = bottomRail;
            return;
        }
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
            // may expand the frame to contain an adapted title rail.
            var y = enforcesBoundaryTitleComposition
                ? Math.Min(boundary.Y, title.Y - Layout.BoundaryLabelFrameInset)
                : boundary.Y;
            var result = boundary.Clone();
            result.Y = y;
            result.Height = bottom - y;
            result.Title = title;
            return result;
        }).ToList();
        return ContainNestedBoundaryFrames(measuredFrames);
    }

    // ---- Routing state ----------------------------------------------------------
    // Routing reads components, connections and the member-derived boundary frames (so an
    // automatic route never borrows a frame border as its corridor), never the
    // title-expanded frames or the viewBox.
    List<ArchBoundary> BoundsFor(JsMap<string, Box> boxes)
    {
        var bounds = new List<ArchBoundary>();
        var authoredIndex = 0;
        foreach (var node in arch["boundaries"].AsArrayOrEmpty())
        {
            if (node is JsonObject boundary && BoundaryRect(boundary, authoredIndex, boxes) is { } rect) bounds.Add(rect);
            authoredIndex++;
        }
        return ContainNestedBoundaryFrames(bounds);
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
