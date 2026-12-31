namespace Archify.Net;

// automatic-labels.mjs at v3.5.0, whole.
public sealed record LabelRoute(int RelationIndex, IReadOnlyList<Pt> Points);

// One `arrowheads` entry: `{ relationIndex, marker }` (routeArrowheads in architecture-composition.mjs); the marker may be null.
public sealed record LabelArrowhead(int? RelationIndex, ArrowheadMarker? Marker);

public static class AutomaticLabels
{
    // A route segment indexed in the spatial grid; a class so the grid's `seen` set keys by identity like a JS Set.
    sealed class RouteSegment(int relationIndex, Pt start, Pt end)
    {
        public int RelationIndex { get; } = relationIndex;
        public Pt Start { get; } = start;
        public Pt End { get; } = end;
        public Segment Seg => new(Start, End);
    }

    public static double FallbackLabelRouteDistance(Rect label) => label.Height * 2;

    static double Get(Rect rect, string key) => key switch { "x" => rect.X, "y" => rect.Y, "width" => rect.Width, _ => rect.Height };

    // A bounded fallback for an unpinned label whose usual position collides.
    // It never routes an edge, moves a node, expands the canvas, or rewrites input.
    public static List<LabelRect> PlaceAutomaticLabels(IReadOnlyList<LabelRect> labels, IReadOnlyList<LabelRoute> routes, IReadOnlyList<Box> components,
        IReadOnlyList<Rect> titles, IReadOnlyList<double> viewBox, double? placementBottom = null, bool fallbackRing = true,
        bool keepFallbackNearRoute = false, bool gridSweep = false, double maxOwnRouteDistance = double.PositiveInfinity,
        Func<LabelRect, bool>? canMove = null, Func<LabelRect, bool>? allowsPlacement = null, Func<LabelRect, bool>? requiresPlacement = null,
        JsMap<int, IReadOnlyList<Rect>>? protectedEndpoints = null, bool onlyProtectedEndpoints = false, IReadOnlyList<LabelArrowhead>? arrowheads = null,
        IReadOnlyList<Segment>? clearanceBorders = null, double ownershipMargin = 0, bool repairOwnership = false, bool searchBand = false,
        Func<LabelRect, bool>? coversRouteStroke = null, Func<LabelRect, bool>? coversOwnShaft = null, Func<LabelRect, bool>? coversFrame = null,
        bool preferShaftAttachment = false, Func<Rect, int?, Func<LabelRect, bool>>? coversRouteStrokeForBand = null,
        JsMap<int, IReadOnlyList<Rect>>? blockedShafts = null, bool pureBandChecks = false, bool preferClearOwnerSide = false,
        Func<LabelRect, IReadOnlyList<Pt>?>? preferredPositions = null)
    {
        var bottom = placementBottom ?? viewBox[1];
        arrowheads ??= [];
        clearanceBorders ??= [];
        var preferRouteMidpoint = coversOwnShaft is not null;
        var hasMargin = ownershipMargin != 0 && !double.IsNaN(ownershipMargin);   // `if (ownershipMargin)`
        var placed = labels.ToList();
        var obstacles = components.Select(c => (Rect)c).Concat(titles).ToList();
        var segments = new List<RouteSegment>();
        foreach (var route in routes)
        {
            var normalized = Geometry.NormalizeRoutePoints(route.Points);
            for (var index = 1; index < normalized.Count; index++) segments.Add(new(route.RelationIndex, normalized[index - 1], normalized[index]));
        }
        bool Inside(Rect rect) =>
            rect.X >= 0 && rect.Y >= 0
            && rect.X + rect.Width <= viewBox[0] && rect.Y + rect.Height <= viewBox[1];
        // The mask test asked every segment about every candidate position. Segments
        // go into a uniform grid once, and a candidate only asks the cells it covers.
        var segmentGrid = SpatialGrid<RouteSegment>.IndexSegments(segments, segment => segment.Seg);
        List<RouteSegment> SegmentsNear(Rect rect, double margin) => segmentGrid.Query(new(
            rect.X - margin, rect.X + rect.Width + margin,
            rect.Y - margin, rect.Y + rect.Height + margin));
        bool MasksRoute(LabelRect rect, List<RouteSegment>? candidates = null)
        {
            foreach (var segment in candidates ?? SegmentsNear(rect, 4))
            {
                if (segment.RelationIndex == rect.RelationIndex) continue;
                if ((Geometry.SegmentRectClearanceWithin(segment.Seg, rect, 4) ?? 0) + 0.0001 < 4) return true;   // `null + 0.0001`
            }
            return false;
        }
        bool OverlapsLabel(Rect rect, int index, double gap = 0) => placed.Where((_, otherIndex) => otherIndex != index).Any(other => Geometry.RectsOverlap(rect, other, gap));
        bool CoversEndpoint(LabelRect rect) =>
            (rect.RelationIndex is { } key && protectedEndpoints?.Get(key) is { } zones && zones.Any(zone => Geometry.RectsOverlap(rect, zone)))
            || arrowheads.Any(entry => Arrowhead.MaskCoversArrowhead(rect, entry.Marker));
        bool TouchesBorder(LabelRect rect, IReadOnlyList<Segment>? borders = null) =>
            (coversFrame?.Invoke(rect) ?? false)
            || (borders ?? clearanceBorders).Any(part => (Geometry.SegmentRectClearanceWithin(part, rect, 2) ?? 0) < 2 - 0.0001);
        // ponytail: a HashSet, not a JsSet: only `.has` reads it, so order is moot, and it takes the undefined key.
        var mustKeepOwner = labels.Where(label => TouchesBorder(label) || arrowheads.Any(entry =>
            entry.RelationIndex != label.RelationIndex && Arrowhead.MaskCoversArrowhead(label, entry.Marker))).Select(label => label.RelationIndex).ToHashSet();
        bool KeepsOwner(LabelRect rect)
        {
            if (!hasMargin && !mustKeepOwner.Contains(rect.RelationIndex)) return true;
            var own = double.PositiveInfinity;
            foreach (var segment in segments) if (segment.RelationIndex == rect.RelationIndex)
            {
                own = Math.Min(own, Geometry.SegmentRectClearanceWithin(segment.Seg, rect, own) ?? 0);
            }
            var limit = own + ownershipMargin;
            return double.IsFinite(limit) && SegmentsNear(rect, limit).All(segment =>
            {
                if (segment.RelationIndex == rect.RelationIndex) return true;
                var gap = Geometry.SegmentRectClearanceWithin(segment.Seg, rect, limit) ?? 0;
                return hasMargin ? gap + 0.0001 >= limit : gap > own;
            });
        }
        double DistanceToOwner(LabelRect rect, List<RouteSegment> ownSegments)
        {
            var distance = double.PositiveInfinity;
            foreach (var segment in ownSegments)
            {
                distance = Math.Min(distance, Geometry.SegmentRectClearanceWithin(segment.Seg, rect, distance) ?? 0);
            }
            return distance;
        }
        bool CloserToOtherRoute(LabelRect rect, List<RouteSegment> ownSegments)
        {
            var ownGap = DistanceToOwner(rect, ownSegments);
            return SegmentsNear(rect, ownGap).Any(segment => segment.RelationIndex != rect.RelationIndex
                && (Geometry.SegmentRectClearanceWithin(segment.Seg, rect, ownGap) ?? 0) < ownGap);
        }
        double CardDistance(LabelRect rect, double limit)
        {
            var distance = limit;
            foreach (var component in components)
            {
                var dx = Math.Max(Math.Max(rect.X - component.X - component.Width, component.X - rect.X - rect.Width), 0);
                var dy = Math.Max(Math.Max(rect.Y - component.Y - component.Height, component.Y - rect.Y - rect.Height), 0);
                distance = Math.Min(distance, Js.Hypot(dx, dy));
            }
            return distance;
        }
        bool CheapBounds(LabelRect rect, int index) =>
            Inside(rect) && rect.Y + rect.Height <= bottom
            && !obstacles.Any(obstacle => Geometry.RectsOverlap(rect, obstacle, 2))
            && !OverlapsLabel(rect, index, 2) && !CoversEndpoint(rect);
        bool Cheap(LabelRect rect, int index) => CheapBounds(rect, index) && (allowsPlacement?.Invoke(rect) ?? true);
        bool Deep(LabelRect rect, List<RouteSegment>? maskCandidates = null, IReadOnlyList<Segment>? borderCandidates = null, Func<LabelRect, bool>? strokeCheck = null) =>
            !MasksRoute(rect, maskCandidates) && !((strokeCheck ?? coversRouteStroke)?.Invoke(rect) ?? false) && !TouchesBorder(rect, borderCandidates) && KeepsOwner(rect)
            && (!double.IsFinite(maxOwnRouteDistance) || segments.Any(segment =>
                segment.RelationIndex == rect.RelationIndex
                && (Geometry.SegmentRectClearanceWithin(segment.Seg, rect, maxOwnRouteDistance) ?? 0) <= maxOwnRouteDistance));
        bool Clear(LabelRect rect, int index) => Cheap(rect, index) && Deep(rect);
        // Wrapped captions keep their editing anchor midway between baselines.
        static double Ascent(LabelRect label) => label.Ly is { } ly && double.IsFinite(ly) ? ly - label.Y : 10;
        static LabelRect RectAt(LabelRect label, double lx, double ly)
        {
            var copy = label.Clone();
            copy.Lx = lx; copy.Ly = ly; copy.X = lx - label.Width / 2; copy.Y = ly - Ascent(label);
            return copy;
        }
        // Fixed fractions can miss a narrow free slot. Try the ends of the free
        // intervals beside an orthogonal segment, using obstacle edges rather
        // than a finer sampling grid. The ordinary clearance test still decides
        // whether a candidate is usable; this search never changes geometry.
        List<LabelRect> SlidingCandidates(LabelRect label, int index, RouteSegment segment)
        {
            var (a, b) = (segment.Start, segment.End);
            var horizontal = Math.Abs(a.Y - b.Y) < 0.0001;
            if (!horizontal && Math.Abs(a.X - b.X) >= 0.0001) return [];
            var axis = horizontal ? "x" : "y";
            var size = horizontal ? "width" : "height";
            var across = horizontal ? "y" : "x";
            var crossSize = horizontal ? "height" : "width";
            Rect labelRect = label;
            var low = Math.Min(horizontal ? a.X : a.Y, horizontal ? b.X : b.Y) + 8;
            var high = Math.Max(horizontal ? a.X : a.Y, horizontal ? b.X : b.Y) - Get(labelRect, size) - 8;
            if (high < low) return [];
            var offsets = horizontal
                ? new[] { a.Y - 20, a.Y + 10, a.Y - 28, a.Y + 18 }
                : [a.X - label.Width - 6, a.X + 6, a.X - label.Width - 14, a.X + 14];
            var results = new List<LabelRect>();
            foreach (var offset in offsets)
            {
                // { ...label, [axis]: low, [size]: high - low + label[size], [across]: offset }
                var band = horizontal
                    ? new Rect(low, offset, high - low + label.Width, label.Height)
                    : new Rect(offset, low, label.Width, high - low + label.Height);
                var blockers = new List<(Rect Rect, double Gap)>();
                foreach (var rect in obstacles) blockers.Add((rect, 2));
                for (var otherIndex = 0; otherIndex < placed.Count; otherIndex++) if (otherIndex != index) blockers.Add((placed[otherIndex], 2));
                foreach (var other in SegmentsNear(band, 4))
                {
                    if (other.RelationIndex == label.RelationIndex) continue;
                    blockers.Add((new Rect(
                        Math.Min(other.Start.X, other.End.X), Math.Min(other.Start.Y, other.End.Y),
                        Math.Abs(other.End.X - other.Start.X), Math.Abs(other.End.Y - other.Start.Y)), 4));
                }
                var positions = new JsSet<double>();
                positions.Add(Math.Max(low, Math.Min(high, Get(labelRect, axis))));
                positions.Add(low);
                positions.Add(high);
                foreach (var (rect, gap) in blockers)
                {
                    if (offset + Get(labelRect, crossSize) + gap <= Get(rect, across)
                        || Get(rect, across) + Get(rect, crossSize) + gap <= offset) continue;
                    positions.Add(Get(rect, axis) - gap - Get(labelRect, size));
                    positions.Add(Get(rect, axis) + Get(rect, size) + gap);
                }
                var ordered = positions.Where(position => position >= low && position <= high).ToList();
                Js.Sort(ordered, (left, right) => Math.Abs(left - Get(labelRect, axis)) - Math.Abs(right - Get(labelRect, axis)));
                foreach (var position in ordered)
                {
                    // { ...label, [axis]: position, [across]: offset } → rectAt(label, rect.x + width / 2, rect.y + ascent)
                    var (rx, ry) = horizontal ? (position, offset) : (offset, position);
                    results.Add(RectAt(label, rx + label.Width / 2, ry + Ascent(label)));
                }
            }
            return results;
        }
        // When the usual slots fail, sweep both sides and the centerline of
        // each owned segment. Clip the band to the canvas and bound the sampling
        // density on very long shafts. Retain the old anchor as a possible slot.
        static List<double> Stations(double low, double high, double preferred, double maximum)
        {
            if (high < low) return [];
            var values = new JsSet<double> { Math.Max(low, Math.Min(high, preferred)), high };
            var step = Math.Max(1, (high - low) / maximum);
            for (var at = low; at <= high; at += step) values.Add(at);
            var sorted = values.ToList();
            Js.Sort(sorted, (a, b) => Math.Abs(a - preferred) - Math.Abs(b - preferred));
            return sorted;
        }

        var remainingBandProbes = 100_000;
        LabelRect? SearchOwnedBand(LabelRect label, int index, List<RouteSegment> ownSegments)
        {
            // Rank only a label that needs repair. The current clear positions
            // are already reserved and do not need another search.
            var anchorX = label.X + label.Width / 2;
            var anchorY = label.Y + label.Height / 2;
            if (preferRouteMidpoint)
            {
                var lengths = ownSegments.Select(s => Js.Hypot(s.End.X - s.Start.X, s.End.Y - s.Start.Y)).ToList();
                var length = lengths.Aggregate(0.0, (sum, value) => sum + value) / 2;
                for (var i = 0; i < ownSegments.Count; i++)
                {
                    var (start, end) = (ownSegments[i].Start, ownSegments[i].End);
                    if (length <= lengths[i] && lengths[i] > 0)
                    {
                        var ratio = length / lengths[i];
                        anchorX = start.X + (end.X - start.X) * ratio;
                        anchorY = start.Y + (end.Y - start.Y) * ratio;
                        break;
                    }
                    length -= lengths[i];
                }
            }

            var reach = label.Height * 3;
            // A feasible slot can extend just past a short segment's endpoint.
            var endReach = preferRouteMidpoint ? reach : 0;
            LabelRect? best = null;
            var bestDistance = double.PositiveInfinity;
            var bestGap = double.PositiveInfinity;
            var bestCardGap = double.PositiveInfinity;
            // Permit a shaft interruption only if the current label has a hard
            // collision. A candidate that leaves the shaft clear always wins.
            var bestMasksShaft = coversOwnShaft is null || NeedsPlacement(label, index);
            bool Accept(LabelRect rect, RouteSegment segment, bool rowClear = false, List<RouteSegment>? rowMaskSegments = null,
                IReadOnlyList<Segment>? rowBorders = null, Func<LabelRect, bool>? rowCoversStroke = null)
            {
                bool OutOfReach() => (Geometry.SegmentRectClearanceWithin(segment.Seg, rect, reach) ?? 0) > reach;
                if (!(allowsPlacement?.Invoke(rect) ?? true)) return false;
                if (coversOwnShaft is null)
                {
                    if ((!rowClear && !CheapBounds(rect, index))
                        || (pureBandChecks && OutOfReach())
                        || !Deep(rect, rowMaskSegments, rowBorders, rowCoversStroke)
                        || (!pureBandChecks && OutOfReach())) return false;
                    best = rect.Clone();
                    return true;
                }
                var dx = rect.X + rect.Width / 2 - anchorX;
                var dy = rect.Y + rect.Height / 2 - anchorY;
                var distance = dx * dx + dy * dy;
                if (!bestMasksShaft && bestCardGap == 0 && bestGap == 0 && distance >= bestDistance) return false;
                var gap = preferShaftAttachment ? DistanceToOwner(rect, ownSegments) : 0;
                if (!bestMasksShaft && bestCardGap == 0 && gap > bestGap) return false;
                var cardGap = preferShaftAttachment ? Math.Max(0, gap - CardDistance(rect, gap)) : 0;
                var order = JsOr(JsOr(cardGap - bestCardGap, gap - bestGap), distance - bestDistance);
                if (!bestMasksShaft && order >= 0) return false;
                if (!rowClear && !CheapBounds(rect, index)) return false;
                var masksShaft = coversOwnShaft(rect);
                if ((masksShaft && !bestMasksShaft) || (masksShaft == bestMasksShaft && order >= 0)
                    || (pureBandChecks && OutOfReach())
                    || !Deep(rect, rowMaskSegments, rowBorders, rowCoversStroke)
                    || (!pureBandChecks && OutOfReach())) return false;
                best = rect.Clone();
                bestDistance = distance;
                bestGap = gap;
                bestCardGap = cardGap;
                bestMasksShaft = masksShaft;
                return false;
            }
            var blockers = obstacles.Concat(placed.Where((_, i) => i != index).Select(other => (Rect)other)).ToList();
            // In side-only placement, crossing a straight part of the drawn
            // shaft always fails the exact stroke test. Use just its centerline
            // here. The full stroke and rounded corners are still checked below.
            IReadOnlyList<Rect> Of(JsMap<int, IReadOnlyList<Rect>>? map) => label.RelationIndex is { } key && map?.Get(key) is { } own ? own : [];
            List<Rect> zones = [.. Of(protectedEndpoints), .. Of(blockedShafts)];
            var labelAscent = Ascent(label);
            var perSegment = Math.Max(1, Math.Floor(24_000.0 / ownSegments.Count));
            foreach (var segment in ownSegments)
            {
                var (start, end) = (segment.Start, segment.End);
                var horizontal = start.Y == end.Y;
                if (!horizontal && start.X != end.X)
                {
                    var (dx, dy) = (end.X - start.X, end.Y - start.Y);
                    var length = Js.Hypot(dx, dy);
                    var (ux, uy) = (dx / length, dy / length);
                    var halfWidth = label.Width / 2;
                    var halfHeight = label.Height / 2;
                    var (x, y) = (anchorX - start.X, anchorY - start.Y);
                    var normalReach = Math.Abs(uy) * halfWidth + Math.Abs(ux) * halfHeight + reach;
                    var across = Stations(-normalReach, normalReach, -uy * x + ux * y,
                        Math.Max(2, Math.Floor(Math.Sqrt(perSegment)) - 3));
                    var along = Stations(-endReach, length + endReach, ux * x + uy * y, Math.Max(2, Math.Floor(perSegment / across.Count) - 3));
                    foreach (var offset in across) foreach (var position in along)
                    {
                        if (remainingBandProbes == 0) return best;
                        remainingBandProbes -= 1;
                        var rect = RectAt(label, start.X + position * ux - offset * uy,
                            start.Y + position * uy + offset * ux - halfHeight + labelAscent);
                        if (Accept(rect, segment)) return best;
                    }
                    continue;
                }
                var span = horizontal ? label.Width : label.Height;
                var thickness = horizontal ? label.Height : label.Width;
                double[] extent = [viewBox[0], bottom];
                Pt preferred = preferRouteMidpoint
                    ? new(anchorX - label.Width / 2, anchorY - label.Height / 2) : new(label.X, label.Y);
                var (axis, cross) = horizontal ? (0, 1) : (1, 0);
                var samples = Math.Max(2, Math.Floor(Math.Sqrt(perSegment)) - 3);
                var offsets = Stations(Math.Max(0, Coord(start, cross) - thickness - reach),
                    Math.Min(extent[cross] - thickness, Coord(start, cross) + reach), Coord(preferred, cross), samples);
                if (offsets.Count == 0) continue;
                var low = Math.Max(0, Math.Min(Coord(start, axis), Coord(end, axis)) - span / 2 - endReach);
                var high = Math.Min(extent[axis] - span, Math.Max(Coord(start, axis), Coord(end, axis)) - span / 2 + endReach);
                var run = Stations(low, high, Coord(preferred, axis), Math.Max(2, Math.Floor(perSegment / offsets.Count) - 3));
                if (run.Count == 0) continue;
                // Round the far edge outward so building the band cannot lose an overlap
                // at the last station. The sample checks use the exact plate dimensions.
                var bandSpan = high - low + span + 2 * NumberEpsilon * (high + span);
                // With an unmasked winner and no attachment penalty, squared
                // distance is the last tie-breaker. The perpendicular component
                // alone can rule out a row. Charge every station even on a miss:
                // subsequent segments and labels share the same probe allowance.
                var straight = preferShaftAttachment && ownSegments.Count == 1
                    && Math.Abs(Coord(end, axis) - Coord(start, axis)) >= 1 && thickness >= 1 && span >= 1;
                var (anchorAlong, anchorAcross) = horizontal ? (anchorX, anchorY) : (anchorY, anchorX);
                foreach (var offset in offsets)
                {
                    var across = offset + thickness / 2 - anchorAcross;
                    var acrossSquared = across * across;
                    // On a single straight shaft the perpendicular gap is also a
                    // lower bound on the attachment distance. Stay outside the
                    // segment intersection tolerance and keep equality for ties.
                    var line = Coord(start, cross);
                    var gap = straight ? Math.Max(offset - line, line - (offset + thickness)) : 0;
                    if (pureBandChecks && !bestMasksShaft && bestCardGap == 0
                        && ((bestGap == 0 && acrossSquared >= bestDistance) || gap > Math.Max(1, bestGap)))
                    {
                        remainingBandProbes -= Math.Min(remainingBandProbes, run.Count);
                        if (remainingBandProbes == 0) return best;
                        continue;
                    }
                    var band = horizontal
                        ? new Rect(low, offset, bandSpan, thickness)
                        : new Rect(offset, low, thickness, bandSpan);
                    var markers = arrowheads.Where(entry => entry.Marker is not null && Geometry.RectsOverlap(band, entry.Marker.Bounds)).ToList();
                    var nearZones = zones.Where(zone => Geometry.RectsOverlap(band, zone)).ToList();
                    var nearby = blockers.Where(obstacle => Geometry.RectsOverlap(band, obstacle, 2)).ToList();
                    var bandMaskSegments = SegmentsNear(band, 4).Where(other => other.RelationIndex != label.RelationIndex
                        && (Geometry.SegmentRectClearanceWithin(other.Seg, band, 4) ?? 0) + 0.0001 < 4).ToList();
                    var bandBorders = clearanceBorders.Where(part => (Geometry.SegmentRectClearanceWithin(part, band, 2) ?? 0) < 2 - 0.0001).ToList();
                    var bandCoversStroke = coversRouteStrokeForBand?.Invoke(band, label.RelationIndex);   // null: coversRouteStroke
                    var sample = label.Clone();
                    foreach (var position in run)
                    {
                        if (remainingBandProbes == 0) return best;
                        remainingBandProbes -= 1;
                        if (pureBandChecks && !bestMasksShaft && bestGap == 0 && bestCardGap == 0)
                        {
                            var along = position + span / 2 - anchorAlong;
                            if (along * along + acrossSquared >= bestDistance) continue;
                        }
                        sample.X = horizontal ? position : offset;
                        sample.Y = horizontal ? offset : position;
                        if (!Inside(sample) || sample.Y + sample.Height > bottom) continue;
                        if (nearby.Any(obstacle => Geometry.RectsOverlap(sample, obstacle, 2))) continue;
                        if (nearZones.Any(zone => Geometry.RectsOverlap(sample, zone))) continue;
                        if (markers.Any(entry => Arrowhead.MaskCoversArrowhead(sample, entry.Marker))) continue;
                        sample.Lx = sample.X + label.Width / 2;
                        sample.Ly = sample.Y + labelAscent;
                        if (Accept(sample, segment, true, bandMaskSegments, bandBorders, bandCoversStroke))
                        {
                            return RectAt(label, best!.Lx!.Value, best.Ly!.Value);
                        }
                    }
                }
            }
            return best;
        }

        // A close parallel of another relationship on one side (a reciprocal
        // pair) makes a label on that side read as the neighbour's: prefer the
        // far side.
        double? ParallelDistance(int? relationIndex, Pt a, Pt b, int axis)
        {
            var across = 1 - axis;
            var (low, high) = (Math.Min(Coord(a, axis), Coord(b, axis)), Math.Max(Coord(a, axis), Coord(b, axis)));
            double? nearest = null;
            foreach (var other in segments)
            {
                if (other.RelationIndex == relationIndex) continue;
                if (Math.Abs(Coord(other.Start, across) - Coord(other.End, across)) > 0.0001) continue;
                var distance = Coord(other.Start, across) - Coord(a, across);
                if (Math.Abs(distance) < 0.0001 || Math.Abs(distance) > 36) continue;
                var overlap = Math.Min(high, Math.Max(Coord(other.Start, axis), Coord(other.End, axis)))
                    - Math.Max(low, Math.Min(Coord(other.Start, axis), Coord(other.End, axis)));
                if (overlap <= 0) continue;
                if (nearest is null || Math.Abs(distance) < Math.Abs(nearest.Value)) nearest = distance;
            }
            return nearest;
        }
        bool ParallelOnLowSide(int? relationIndex, Pt a, Pt b, int axis) => ParallelDistance(relationIndex, a, b, axis) is < 0;

        // Keep labels on the same side of a multi-step vertical spine when one
        // side fits strictly more of its labels without collision.
        var preferRightSpine = new HashSet<int?>();   // ponytail: only `.has` reads it, like mustKeepOwner
        if (repairOwnership && !onlyProtectedEndpoints)
        {
            var verticalEntries = new List<(LabelRect Label, double X, double Y)>();
            foreach (var label in placed)
            {
                var own = segments.Where(segment => segment.RelationIndex == label.RelationIndex).ToList();
                if (own.Count != 1) continue;
                var (a, b) = (own[0].Start, own[0].End);
                if (Math.Abs(a.X - b.X) >= 0.0001 || Math.Abs(a.Y - b.Y) < label.Height + 16) continue;
                if (ParallelDistance(label.RelationIndex, a, b, 1) is not null) continue;
                verticalEntries.Add((label, a.X, (a.Y + b.Y) / 2 + 3));
            }
            Js.Sort(verticalEntries, (left, right) => left.X - right.X);
            var spines = new List<(double X, List<(LabelRect Label, double X, double Y)> Entries)>();
            foreach (var entry in verticalEntries)
            {
                if (spines.Count > 0 && Math.Abs(entry.X - spines[^1].X) <= 24)
                {
                    var entries = spines[^1].Entries;
                    entries.Add(entry);
                    spines[^1] = (entries.Aggregate(0.0, (sum, item) => sum + item.X) / entries.Count, entries);
                }
                else
                {
                    spines.Add((entry.X, [entry]));
                }
            }
            bool StaticClear(LabelRect rect) =>
                (allowsPlacement?.Invoke(rect) ?? true) && Inside(rect) && rect.Y + rect.Height <= bottom
                && !obstacles.Any(obstacle => Geometry.RectsOverlap(rect, obstacle, 2))
                && !MasksRoute(rect) && !(coversRouteStroke?.Invoke(rect) ?? false)
                && !CoversEndpoint(rect) && !TouchesBorder(rect) && KeepsOwner(rect);
            foreach (var (_, entries) in spines)
            {
                if (entries.Count < 2) continue;
                var leftCount = 0;
                var rightCount = 0;
                foreach (var (label, x, y) in entries)
                {
                    if (StaticClear(RectAt(label, x - label.Width / 2 - 6, y))) leftCount += 1;
                    if (StaticClear(RectAt(label, x + label.Width / 2 + 6, y))) rightCount += 1;
                }
                if (rightCount > leftCount)
                {
                    foreach (var (label, _, _) in entries) preferRightSpine.Add(label.RelationIndex);
                }
            }
        }

        // An opted-in grid layout runs parallel lines through shared gaps. Rank
        // every position along all of the label's own segments: beside the line
        // first, then centred on its own line (the plate interrupts only that
        // line), then stepping outward past neighbouring parallels.
        List<Pt> GridCandidates(LabelRect label)
        {
            double[] fractions = [0.5, 0.25, 0.75, 0.375, 0.625, 0.125, 0.875];
            var ranked = new List<(double Tier, double Lx, double Ly)>();
            foreach (var segment in segments.Where(segment => segment.RelationIndex == label.RelationIndex))
            {
                var (a, b) = (segment.Start, segment.End);
                if (Math.Abs(a.Y - b.Y) < 0.0001 && Math.Abs(a.X - b.X) >= label.Width + 16)
                {
                    var (above, below) = ParallelOnLowSide(label.RelationIndex, a, b, 0) ? (1.0, 0.0) : (0.0, 1.0);
                    foreach (var fraction in fractions)
                    {
                        var x = a.X + (b.X - a.X) * fraction;
                        if (Math.Min(Math.Abs(x - a.X), Math.Abs(x - b.X)) < label.Width / 2 + 6) continue;
                        ranked.Add((above, x, a.Y - 10)); ranked.Add((below, x, a.Y + 20)); ranked.Add((2, x, a.Y + 3)); ranked.Add((3, x, a.Y - 18)); ranked.Add((3, x, a.Y + 28));
                    }
                }
                else if (Math.Abs(a.X - b.X) < 0.0001 && Math.Abs(a.Y - b.Y) >= label.Height + 16)
                {
                    var leftFirst = !ParallelOnLowSide(label.RelationIndex, a, b, 1) && !preferRightSpine.Contains(label.RelationIndex);
                    foreach (var fraction in fractions)
                    {
                        var y = a.Y + (b.Y - a.Y) * fraction;
                        if (Math.Min(Math.Abs(y - a.Y), Math.Abs(y - b.Y)) < label.Height / 2 + 6) continue;
                        ranked.Add((2, a.X, y + 3));
                        double[] offsets = [6, 14, 22, 30, 38, 46, 54];
                        for (var step = 0; step < offsets.Length; step++)
                        {
                            var offset = offsets[step];
                            var tier = step == 0 ? 0 : step == 1 ? 1 : 2 + step;
                            ranked.Add((tier + (leftFirst ? 0 : 0.5), a.X - label.Width / 2 - offset, y + 3));
                            ranked.Add((tier + (leftFirst ? 0.5 : 0), a.X + label.Width / 2 + offset, y + 3));
                        }
                    }
                }
            }
            var withOrder = ranked.Select((entry, order) => (entry.Tier, entry.Lx, entry.Ly, Order: (double)order)).ToList();
            Js.Sort(withOrder, (left, right) => left.Tier - right.Tier is var d && d != 0 ? d : left.Order - right.Order);
            return withOrder.Select(e => new Pt(e.Lx, e.Ly)).ToList();
        }

        bool NeedsPlacement(LabelRect label, int index) => (requiresPlacement?.Invoke(label) ?? false)
            || CoversEndpoint(label) || TouchesBorder(label) || (coversRouteStroke?.Invoke(label) ?? false)
            || (repairOwnership && !KeepsOwner(label)) || (!onlyProtectedEndpoints && (!Inside(label)
            || components.Any(component => Geometry.RectsOverlap(label, component, -2))
            || titles.Any(title => Geometry.RectsOverlap(label, title))
            || OverlapsLabel(label, index) || MasksRoute(label)));
        void PlaceLabel(int index, bool rerank)
        {
            var label = placed[index];
            // Match actual defect thresholds before searching; a valid placement is
            // not a reason to restyle the diagram. New placements leave extra space.
            // The grid ranking already starts from the preferred position, so it
            // also re-ranks labels whose default spot is merely valid.
            if (!rerank && !NeedsPlacement(label, index) && !(coversOwnShaft?.Invoke(label) ?? false))
            {
                if (repairOwnership && !onlyProtectedEndpoints)
                {
                    var own = segments.Where(segment => segment.RelationIndex == label.RelationIndex).ToList();
                    if (own.Count == 1)
                    {
                        var (a, b) = (own[0].Start, own[0].End);
                        if (Math.Abs(a.Y - b.Y) < 0.0001 && label.Y + label.Height <= a.Y
                            && ParallelOnLowSide(label.RelationIndex, a, b, 0))
                        {
                            var outer = RectAt(label, label.Lx ?? double.NaN, a.Y + 16);   // undefined lx: NaN x, which Clear refuses
                            if (Clear(outer, index)) placed[index] = outer;
                        }
                    }
                }
                return;
            }
            foreach (var point in preferredPositions?.Invoke(label) ?? [])
            {
                var candidate = RectAt(label, point.X, point.Y);
                if (!Clear(candidate, index)) continue;
                placed[index] = candidate;
                return;
            }
            if (preferRouteMidpoint)
            {
                var midpoint = SearchOwnedBand(label, index, segments.Where(segment => segment.RelationIndex == label.RelationIndex).ToList());
                if (midpoint is not null) placed[index] = midpoint;
                return;
            }
            if (rerank)
            {
                // Callers measure the plate one pixel higher than rectAt; test with a
                // pixel of slack so the chosen position also passes their clearance.
                var replacement = GridCandidates(label).Select(p => RectAt(label, p.X, p.Y))
                    .FirstOrDefault(rect =>
                    {
                        var slack = rect.Clone();
                        slack.X = rect.X - 1; slack.Y = rect.Y - 1; slack.Width = rect.Width + 2; slack.Height = rect.Height + 2;
                        return Clear(slack, index);
                    });
                if (replacement is not null)
                {
                    placed[index] = replacement;
                    return;
                }
            }
            foreach (var segment in segments.Where(segment => segment.RelationIndex == label.RelationIndex))
            {
                var (a, b) = (segment.Start, segment.End);
                var candidates = new List<Pt>();
                // These candidates sit beside the line. They need the same 2px node
                // clearance checked by clear(), not 8px reserved at each endpoint.
                // Extra endpoint padding can hide a valid outer slot for a reciprocal
                // pair and make the planner send its other arrow around both nodes.
                if (Math.Abs(a.Y - b.Y) < 0.0001 && Math.Abs(a.X - b.X) >= label.Width + 4)
                {
                    var belowFirst = repairOwnership && !onlyProtectedEndpoints && ParallelOnLowSide(label.RelationIndex, a, b, 0);
                    foreach (var fraction in new[] { 0.5, 0.25, 0.75, 0.125, 0.875 })
                    {
                        var x = a.X + (b.X - a.X) * fraction;
                        if (Math.Min(Math.Abs(x - a.X), Math.Abs(x - b.X)) < 8) continue;
                        if (belowFirst)
                        {
                            candidates.Add(new(x, a.Y + 20));
                            candidates.Add(new(x, a.Y - 10));
                            candidates.Add(new(x, a.Y + 28));
                            candidates.Add(new(x, a.Y - 18));
                        }
                        else
                        {
                            candidates.Add(new(x, a.Y - 10));
                            candidates.Add(new(x, a.Y + 20));
                            candidates.Add(new(x, a.Y - 18));
                            candidates.Add(new(x, a.Y + 28));
                        }
                    }
                }
                else if (Math.Abs(a.X - b.X) < 0.0001 && Math.Abs(a.Y - b.Y) >= label.Height + 16)
                {
                    var rightFirst = repairOwnership && !onlyProtectedEndpoints
                        && (ParallelOnLowSide(label.RelationIndex, a, b, 1) || preferRightSpine.Contains(label.RelationIndex));
                    foreach (var fraction in new[] { 0.5, 0.25, 0.75, 0.125, 0.875 })
                    {
                        var y = a.Y + (b.Y - a.Y) * fraction;
                        if (Math.Min(Math.Abs(y - a.Y), Math.Abs(y - b.Y)) < 8) continue;
                        if (rightFirst)
                        {
                            candidates.Add(new(a.X + label.Width / 2 + 6, y + 3));
                            candidates.Add(new(a.X - label.Width / 2 - 6, y + 3));
                            candidates.Add(new(a.X + label.Width / 2 + 14, y + 3));
                            candidates.Add(new(a.X - label.Width / 2 - 14, y + 3));
                        }
                        else
                        {
                            candidates.Add(new(a.X - label.Width / 2 - 6, y + 3));
                            candidates.Add(new(a.X + label.Width / 2 + 6, y + 3));
                            candidates.Add(new(a.X - label.Width / 2 - 14, y + 3));
                            candidates.Add(new(a.X + label.Width / 2 + 14, y + 3));
                        }
                    }
                }
                if (hasMargin)
                {
                    // Try a tighter attachment before placing a mask directly on its
                    // shaft. In a narrow corridor these are still held to the neighbor
                    // clearance, owner margin and marker checks below.
                    if (a.X == b.X && Math.Abs(a.Y - b.Y) >= label.Height + 16)
                    {
                        foreach (var fraction in new[] { 0.5, 0.625, 0.375, 0.75, 0.25 })
                        {
                            var y = a.Y + (b.Y - a.Y) * fraction + 3;
                            candidates.Add(new(a.X - label.Width / 2 - 2, y));
                            candidates.Add(new(a.X + label.Width / 2 + 2, y));
                        }
                    }
                    var middle = new Pt((a.X + b.X) / 2, (a.Y + b.Y) / 2 + 3);
                    if (Js.Hypot(a.X - b.X, a.Y - b.Y) >= 28) candidates.Add(middle);
                }
                var replacement = candidates.Select(p => RectAt(label, p.X, p.Y)).FirstOrDefault(rect => Clear(rect, index));
                if (replacement is not null)
                {
                    // Only break a tie between existing mirror positions on this segment.
                    // Horizontal baseline offsets need not be symmetric for a tall plate.
                    var chosen = replacement;
                    var owned = preferClearOwnerSide ? segments.Where(other => other.RelationIndex == label.RelationIndex).ToList() : [];
                    if (preferClearOwnerSide && CloserToOtherRoute(chosen, owned))
                    {
                        // The chosen position is never its own mirror: a mirror lies on the other side of the line, or on the line itself.
                        var first = candidates.FindIndex(p => p.X == chosen.Lx && p.Y == chosen.Ly);
                        var opposite = candidates.Where((_, i) => i != first).Select(p => RectAt(label, p.X, p.Y)).FirstOrDefault(rect => a.X == b.X
                            ? rect.Ly == chosen.Ly && Math.Abs(rect.Lx!.Value + chosen.Lx!.Value - 2 * a.X) < 0.0001
                            : rect.Lx == chosen.Lx && Math.Abs(rect.Y + chosen.Y + rect.Height - 2 * a.Y) < 0.0001);
                        if (opposite is not null && Clear(opposite, index) && !CloserToOtherRoute(opposite, owned)) replacement = opposite;
                    }
                    placed[index] = replacement;
                    break;
                }
            }
            if (!ReferenceEquals(placed[index], label)) return;
            var sliding = segments.Where(segment => segment.RelationIndex == label.RelationIndex)
                .SelectMany(segment => SlidingCandidates(label, index, segment)).FirstOrDefault(rect => Clear(rect, index));
            if (sliding is not null)
            {
                placed[index] = sliding;
                return;
            }
            if (searchBand)
            {
                var fromBand = SearchOwnedBand(label, index, segments.Where(segment => segment.RelationIndex == label.RelationIndex).ToList());
                if (fromBand is not null)
                {
                    placed[index] = fromBand;
                    return;
                }
            }
            if (!fallbackRing) return;

            // Dense but valid topologies can leave every point directly beside the
            // relationship occupied by another route. Search a small deterministic
            // ring around the current anchor and the relationship's segment centres.
            // A collision-free island above a node is not a readable edge label.
            // Architecture opts into keeping the mask within two label heights of
            // its own route; shared callers retain their existing policy. If no nearby
            // slot fits, retain the collision so validation can request more space.
            var ownSegments = segments.Where(segment => segment.RelationIndex == label.RelationIndex).ToList();
            var baseAnchors = new List<Pt> { new(label.Lx ?? double.NaN, label.Ly ?? double.NaN) }; // undefined lx/ly: a NaN anchor that no check accepts
            baseAnchors.AddRange(ownSegments.Select(segment => new Pt(
                (segment.Start.X + segment.End.X) / 2,
                (segment.Start.Y + segment.End.Y) / 2)));
            var horizontalStep = label.Width / 2 + 12;
            Pt[] ringOffsets =
            [
                new(0, -28), new(0, 38),
                new(-horizontalStep, -28), new(horizontalStep, -28),
                new(-horizontalStep, 38), new(horizontalStep, 38),
                new(-(label.Width + 20), -52), new(label.Width + 20, -52),
                new(-(label.Width + 20), 62), new(label.Width + 20, 62),
                new(-(label.Width + 20), -76), new(label.Width + 20, -76),
                new(-(label.Width + 20), 86), new(label.Width + 20, 86),
            ];
            var fallbackDistance = FallbackLabelRouteDistance(label);
            var fallback = baseAnchors.SelectMany(anchor => ringOffsets.Select(d => RectAt(label, anchor.X + d.X, anchor.Y + d.Y)))
                .FirstOrDefault(rect => Clear(rect, index) && (!keepFallbackNearRoute || ownSegments.Any(segment =>
                    (Geometry.SegmentRectClearanceWithin(segment.Seg, rect, fallbackDistance) ?? 0) <= fallbackDistance)));
            if (fallback is not null) placed[index] = fallback;
        }
        var misses = pureBandChecks && preferRouteMidpoint ? new Dictionary<int, int>() : null;   // lookup only
        var pending = Enumerable.Range(0, placed.Count).Where(index => !Geometry.HasAuthoredLabelPlacement(placed[index].Relation) && (canMove?.Invoke(placed[index]) ?? true)).ToList();
        // A later label can vacate the only slot available to an earlier one.
        // Retry only unresolved labels after a move; accepted placements clear all
        // current labels and fixed geometry, so each success retires one label.
        // A stalled pass ends the search, with at most one pass per input label.
        for (var pass = 0; pass < labels.Count && pending.Count > 0; pass++)
        {
            var moved = false;
            foreach (var index in pending)
            {
                var before = placed[index];
                // A failed midpoint search is deterministic until another label
                // moves. A shorter remaining budget can only visit a prefix of the
                // same failed probes. Debit that prefix on every retry.
                if (misses is not null && misses.TryGetValue(index, out var miss))
                {
                    remainingBandProbes -= Math.Min(remainingBandProbes, miss);
                    continue;
                }
                var available = remainingBandProbes;
                PlaceLabel(index, gridSweep && pass == 0);
                if (!ReferenceEquals(placed[index], before))
                {
                    misses?.Clear();
                    moved = true;
                }
                else if (misses is not null && available > remainingBandProbes) misses[index] = available - remainingBandProbes;
            }
            if (!moved) break;
            pending = pending.Where(index => NeedsPlacement(placed[index], index) || (coversOwnShaft?.Invoke(placed[index]) ?? false)).ToList();
        }
        return placed;
    }

    const double NumberEpsilon = 2.220446049250313e-16;   // Number.EPSILON, 2^-52 (double.Epsilon is the smallest denormal)

    static double Coord(Pt p, int axis) => axis == 0 ? p.X : p.Y;

    // JS `a || b` on numbers: a unless it is 0 or NaN.
    static double JsOr(double a, double b) => a != 0 && !double.IsNaN(a) ? a : b;

    // The rect a single unpinned label would occupy given only its own route and
    // the nodes: what the planner reserves before the remaining routes are laid.
    // Only a placement beside the route itself is worth reserving; a label that
    // would already need the fallback ring is left to the final placement pass.
    public static LabelRect? ReservedLabelRect(LabelRect label, IReadOnlyList<Pt> points, IReadOnlyList<Box> components, IReadOnlyList<LabelRoute>? routes = null,
        IReadOnlyList<LabelRect>? labels = null, IReadOnlyList<double>? viewBox = null, double placementBottom = double.PositiveInfinity)
    {
        var own = label.Clone(); own.RelationIndex = -1;
        var others = (labels ?? []).Select(other => { var copy = other.Clone(); copy.RelationIndex = -2; return copy; });
        var rect = PlaceAutomaticLabels(
            [own, .. others],
            [new LabelRoute(-1, points), .. routes ?? []],
            components,
            [],
            viewBox ?? [double.PositiveInfinity, double.PositiveInfinity],
            placementBottom,
            fallbackRing: false)[0];
        return components.Any(component => Geometry.RectsOverlap(rect, component, -2)) ? null : rect;
    }
}
