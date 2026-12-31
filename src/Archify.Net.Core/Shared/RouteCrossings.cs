namespace Archify.Net;

// One drawn command prepared for crossing tests: a line, or a quadratic when Control is set. A class: route-proposal-clearance
// compares segments by identity. Box is [left, top, right, bottom].
public sealed class CrossingSegment
{
    public required Pt Start { get; init; }
    public required Pt End { get; init; }
    public Pt? Control { get; init; }
    public int? SourceSegment { get; init; }
    public int? NextSourceSegment { get; init; }
    public double[] Box { get; internal set; } = [];
}

public sealed record CrossingPath(List<CrossingSegment> Segments, double[] Bounds);

// A pinned label and the drawn paths around it, keyed by route (hasNewPinnedLabelCompetitor, pinnedLabelFitsNewRoute).
public sealed record PinnedLabelScene<TRoute>(Rect Rect, double Distance, JsMap<TRoute, CrossingPath> Paths) where TRoute : notnull;

// route-crossings.mjs at v3.5.0. Tests visible path commands, including the quadratic arcs used for corner rounding.
// A junction between commands is interior to the path.
public static class RouteCrossings
{
    const double Epsilon = 1e-9;
    const double NumberEpsilon = 2.220446049250313e-16;   // Number.EPSILON, 2^-52 (double.Epsilon is the smallest denormal)
    const double RoundOff = 16 * NumberEpsilon;

    static Pt Subtract(Pt a, Pt b) => new(a.X - b.X, a.Y - b.Y);
    static double Cross(Pt a, Pt b) => a.X * b.Y - a.Y * b.X;
    static Pt Interpolate(Pt a, Pt b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    static bool InUnit(double t) => t >= -Epsilon && t <= 1 + Epsilon;
    static bool Coincides(Pt a, Pt b) => Math.Abs(a.X - b.X) <= Epsilon && Math.Abs(a.Y - b.Y) <= Epsilon;
    static double Hypot(Pt v) => Js.Hypot(v.X, v.Y);
    static double Axis(Pt p, int axis) => axis == 0 ? p.X : p.Y;
    // Math.sign: NaN stays NaN (Math.Sign throws), a zero keeps its sign.
    static double Sign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;

    static double[] BoxOf(Pt start, Pt? control, Pt end)
    {
        var mid = control ?? start;
        return [Math.Min(Math.Min(start.X, mid.X), end.X), Math.Min(Math.Min(start.Y, mid.Y), end.Y),
            Math.Max(Math.Max(start.X, mid.X), end.X), Math.Max(Math.Max(start.Y, mid.Y), end.Y)];
    }

    static bool Overlaps(double[] a, double[] b) =>
        a[0] <= b[2] + Epsilon && b[0] <= a[2] + Epsilon
        && a[1] <= b[3] + Epsilon && b[1] <= a[3] + Epsilon;

    public static CrossingPath PrepareCrossingPath(IEnumerable<PathCommand> commands)
    {
        var segments = new List<CrossingSegment>();
        foreach (var command in commands)
        {
            var (start, end, control) = (command.Start, command.End, command.Control);
            CrossingSegment Part(Pt from, Pt to, Pt? via) => new()
            {
                Start = from, End = to, Control = via, SourceSegment = command.SourceSegment, NextSourceSegment = command.NextSourceSegment,
                Box = BoxOf(from, via, to),
            };
            var chord = Subtract(end, start);
            var length = Hypot(chord);
            var truthyLength = length != 0 && !double.IsNaN(length);   // JS truthiness: 0 and NaN are both false
            if (control is not { } controlPoint)
            {
                if (truthyLength) segments.Add(Part(start, end, null));
                continue;
            }
            var direction = Subtract(controlPoint, start);
            if (!truthyLength && Coincides(start, controlPoint)) continue;
            if (truthyLength && Math.Abs(Cross(chord, direction)) > RoundOff * length * Hypot(direction))
            {
                segments.Add(Part(start, end, controlPoint));
                continue;
            }

            // A straight quadratic with a monotone trace has the same centerline
            // as a line, including when it came from an explicit via.
            var axis = Math.Abs(chord.X) >= Math.Abs(chord.Y) ? 0 : 1;
            var fraction = truthyLength ? Axis(direction, axis) / Axis(chord, axis) : double.PositiveInfinity;
            if (fraction >= 0 && fraction <= 1)
            {
                segments.Add(Part(start, end, null));
                continue;
            }
            var turn = truthyLength ? fraction / (2 * fraction - 1) : 0.5;
            var middle = Interpolate(Interpolate(start, controlPoint, turn), Interpolate(controlPoint, end, turn), turn);
            segments.Add(Part(start, middle, null));
            segments.Add(Part(middle, end, null));
        }
        double[] bounds = [double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity];
        foreach (var segment in segments)
        {
            bounds[0] = Math.Min(bounds[0], segment.Box[0]);
            bounds[1] = Math.Min(bounds[1], segment.Box[1]);
            bounds[2] = Math.Max(bounds[2], segment.Box[2]);
            bounds[3] = Math.Max(bounds[3], segment.Box[3]);
        }
        return new(segments, bounds);
    }

    static List<(double T, double S, bool ChangesSide)> LineRoots(CrossingSegment a, CrossingSegment b)
    {
        var u = Subtract(a.End, a.Start);
        var v = Subtract(b.End, b.Start);
        var den = Cross(u, v);
        if (Math.Abs(den) <= RoundOff * Hypot(u) * Hypot(v)) return [];
        var delta = Subtract(b.Start, a.Start);
        var t = Cross(delta, v) / den;
        var s = Cross(delta, u) / den;
        return InUnit(t) && InUnit(s) ? [(t, s, true)] : [];
    }

    static Pt PointAt(CrossingSegment segment, double t)
    {
        if (segment.Control is not { } control) return Interpolate(segment.Start, segment.End, t);
        return Interpolate(Interpolate(segment.Start, control, t), Interpolate(control, segment.End, t), t);
    }

    // Isolate real roots by partitioning at the derivative's extrema.
    // A degree-four polynomial has only a constant number of monotone intervals.
    // Endpoint roots still need the incoming and outgoing path directions below.
    // `consume` keeps upstream's exact call points: the checker's budget counts them.
    static List<(double T, bool ChangesSide)> PolynomialRoots(IReadOnlyList<double> coefficients, Func<bool>? consume, bool includeTouches = true)
    {
        var norm = 0.0;
        foreach (var value in coefficients) norm += Math.Abs(value);
        if (norm == 0 || double.IsNaN(norm)) return [];
        var terms = coefficients.Select(value => value / norm).ToList();
        while (terms.Count > 0 && Math.Abs(terms[^1]) <= RoundOff) terms.RemoveAt(terms.Count - 1);
        if (terms.Count < 2) return [];
        if (consume is not null && !consume()) return [];
        if (terms.Count == 2)
        {
            var root = -terms[0] / terms[1];
            return InUnit(root) ? [(Math.Max(0, Math.Min(1, root)), true)] : [];
        }

        var derivative = terms.Skip(1).Select((value, index) => value * (index + 1)).ToList();
        var derivativeRoots = PolynomialRoots(derivative, consume, false);
        var cuts = new List<double> { 0 };
        foreach (var (t, _) in derivativeRoots) if (t > 0 && t < 1) cuts.Add(t);
        cuts.Add(1);
        double Evaluate(double t)
        {
            var value = 0.0;
            for (var index = terms.Count - 1; index >= 0; index--) value = value * t + terms[index];
            return value;
        }
        var signs = cuts.Select(t =>
        {
            var value = Evaluate(t);
            return Math.Abs(value) <= RoundOff ? 0 : Sign(value);
        }).ToList();
        // Upstream reads past both ends of signs[] on purpose: the product is NaN and every comparison false.
        double SignAt(int index) => index >= 0 && index < signs.Count ? signs[index] : double.NaN;
        var roots = new List<(double, bool)>();
        for (var i = 0; i < cuts.Count; i++)
        {
            if (consume is not null && !consume()) return roots;
            var changesSide = SignAt(i - 1) * SignAt(i + 1) < 0;
            if ((signs[i] == 0 || double.IsNaN(signs[i])) && (includeTouches || changesSide || i == 0 || i == cuts.Count - 1))
            {
                roots.Add((cuts[i], changesSide));
            }
            if (signs[i] * SignAt(i + 1) != -1) continue;
            var low = cuts[i];
            var high = cuts[i + 1];
            for (var step = 0; step < 52 && high - low > 8 * NumberEpsilon; step++)
            {
                if (consume is not null && !consume()) return roots;
                var mid = (low + high) / 2;
                var value = Evaluate(mid);
                if (value == 0 || double.IsNaN(value)) { low = high = mid; break; }
                if (Sign(value) == signs[i]) low = mid;
                else high = mid;
            }
            roots.Add(((low + high) / 2, true));
        }
        return roots;
    }

    static (Pt Linear, Pt Quadratic) CurveTerms(Pt start, Pt control, Pt end)
    {
        var first = Subtract(control, start);
        var last = Subtract(end, control);
        return (new(2 * first.X, 2 * first.Y), Subtract(last, first));
    }

    // How often a drawn path passes from one side of a rounded frame to the other.
    public static int CountRoundedRectCrossings(CrossingPath path, Rect frame, double radius = 0)
    {
        var (x, y, width, height) = (frame.X, frame.Y, frame.Width, frame.Height);
        double[] rect = [x, y, x + width, y + height];
        if (width <= 0 || height <= 0 || !Overlaps(path.Bounds, rect)) return 0;
        // SVG copies rx to the missing ry, then clamps each to its own axis.
        var (rx, ry) = (Math.Min(radius, width / 2), Math.Min(radius, height / 2));
        var (left, right, top, bottom) = (x + rx, rect[2] - rx, y + ry, rect[3] - ry);
        (Pt Center, double[] Quadrant)[] corners = rx > 0 && ry > 0 ?
        [
            (new(left, top), [x, y, left, top]), (new(right, top), [right, y, rect[2], top]),
            (new(left, bottom), [x, bottom, left, rect[3]]), (new(right, bottom), [right, bottom, rect[2], rect[3]]),
        ] : [];
        int SideAt(Pt p)
        {
            var edge = Math.Min(Math.Min(p.X - x, p.Y - y), Math.Min(rect[2] - p.X, rect[3] - p.Y));
            if (edge < -Epsilon) return -1;
            // Use the flat-edge distance between the corners.
            if (corners.Length > 0 && (p.X < left || p.X > right) && (p.Y < top || p.Y > bottom))
            {
                var dx = Math.Max(left - p.X, p.X - right) / rx;
                var dy = Math.Max(top - p.Y, p.Y - bottom) / ry;
                var distance = dx * dx + dy * dy;
                if (distance > 1 + RoundOff) return -1;
                if (distance >= 1 - RoundOff) return 0;
            }
            return edge > Epsilon ? 1 : 0;
        }
        static double Dot(Pt a, Pt b) => a.X * b.X + a.Y * b.Y;
        var count = 0;
        var previous = 0;   // undefined upstream
        foreach (var segment in path.Segments)
        {
            var cuts = new List<double> { 0, 1 };
            if (Overlaps(segment.Box, rect))
            {
                var (linear, quadratic) = segment.Control is { } control ? CurveTerms(segment.Start, control, segment.End)
                    : (Subtract(segment.End, segment.Start), new Pt(0, 0));
                void AddRoots(double[] terms) => cuts.AddRange(PolynomialRoots(terms, null).Select(root => root.T));
                for (var index = 0; index < 4; index++)
                {
                    var axis = index % 2;
                    AddRoots([Axis(segment.Start, axis) - rect[index], Axis(linear, axis), Axis(quadratic, axis)]);
                }
                foreach (var (center, quadrant) in corners)
                {
                    if (!Overlaps(segment.Box, quadrant)) continue;
                    Pt Scaled(Pt p) => new(p.X / rx, p.Y / ry);
                    var (a, b, c) = (Scaled(Subtract(segment.Start, center)), Scaled(linear), Scaled(quadratic));
                    AddRoots([Dot(a, a) - 1, 2 * Dot(a, b), Dot(b, b) + 2 * Dot(a, c), 2 * Dot(b, c), Dot(c, c)]);
                }
                cuts.Sort();   // finite parameters in [0, 1], as in DrawnPathRectClearance
            }
            // Between roots the path stays on one side. Carry that side across
            // command joins and ignore intervals that lie on the border.
            for (var i = 1; i < cuts.Count; i++)
            {
                if (cuts[i] - cuts[i - 1] <= RoundOff) continue;
                var side = SideAt(PointAt(segment, (cuts[i - 1] + cuts[i]) / 2));
                if (side == 0) continue;
                if (previous != 0 && previous != side) count++;
                previous = side;
            }
        }
        return count;
    }

    public static bool DrawnPathViolatesClearance(CrossingPath path, Rect rect, double clearance) =>
        DrawnPathRectClearance(path, rect, clearance) < clearance - 0.0001;

    public static double DrawnPathRectClearance(CrossingPath path, Rect rect, double limit = double.PositiveInfinity)
    {
        double[] low = [rect.X, rect.Y];
        double[] high = [rect.X + rect.Width, rect.Y + rect.Height];
        bool Beyond(double[] box, double distance) =>
            Math.Max(Math.Max(low[0] - box[2], low[1] - box[3]), Math.Max(box[0] - high[0], box[1] - high[1])) > distance;
        var nearest = double.PositiveInfinity;
        if (Beyond(path.Bounds, limit)) return nearest;
        foreach (var segment in path.Segments)
        {
            var cutoff = Math.Min(nearest, limit);
            if (Beyond(segment.Box, cutoff)) continue;
            if (segment.Control is not { } control)
            {
                // Math.min(nearest, null) is 0: a non-finite segment or a negative-size rect reads as touching.
                nearest = Math.Min(nearest, Geometry.SegmentRectClearanceWithin(new Segment(segment.Start, segment.End), rect, cutoff) ?? 0);
            }
            else
            {
                var (linear, quadratic) = CurveTerms(segment.Start, control, segment.End);
                var cuts = new List<double> { 0, 1 };
                for (var axis = 0; axis < 2; axis++)
                {
                    foreach (var bound in new[] { low[axis], high[axis] })
                    {
                        cuts.AddRange(PolynomialRoots([Axis(segment.Start, axis) - bound, Axis(linear, axis), Axis(quadratic, axis)], null)
                            .Select(root => root.T));
                    }
                }
                cuts.Sort();   // finite parameters in [0, 1]: equal doubles are indistinguishable, so stability does not matter
                double DistanceAt(double t)
                {
                    var firstX = segment.Start.X + (control.X - segment.Start.X) * t;
                    var firstY = segment.Start.Y + (control.Y - segment.Start.Y) * t;
                    var secondX = control.X + (segment.End.X - control.X) * t;
                    var secondY = control.Y + (segment.End.Y - control.Y) * t;
                    var x = firstX + (secondX - firstX) * t;
                    var y = firstY + (secondY - firstY) * t;
                    return Js.Hypot(Math.Max(Math.Max(0, low[0] - x), x - high[0]), Math.Max(Math.Max(0, low[1] - y), y - high[1]));
                }
                for (var index = 0; index < cuts.Count; index++)
                {
                    var start = cuts[index];
                    nearest = Math.Min(nearest, DistanceAt(start));
                    if (index + 1 >= cuts.Count) continue;
                    var end = cuts[index + 1];
                    if (!(end > start) || nearest == 0 || double.IsNaN(nearest)) continue;
                    // Between rectangle-side intersections, the axes contributing to the
                    // squared distance are fixed. Its extrema solve a cubic.
                    double[] derivative = [0, 0, 0, 0];
                    var midpoint = PointAt(segment, (start + end) / 2);
                    for (var axis = 0; axis < 2; axis++)
                    {
                        var value = Axis(midpoint, axis);
                        if (value >= low[axis] && value <= high[axis]) continue;
                        var a = Axis(segment.Start, axis) - (value < low[axis] ? low[axis] : high[axis]);
                        var b = Axis(linear, axis);
                        var c = Axis(quadratic, axis);
                        derivative[0] += a * b;
                        derivative[1] += b * b + 2 * a * c;
                        derivative[2] += 3 * b * c;
                        derivative[3] += 2 * c * c;
                    }
                    foreach (var (t, _) in PolynomialRoots(derivative, null))
                    {
                        if (t > start && t < end) nearest = Math.Min(nearest, DistanceAt(t));
                    }
                }
            }
            if (nearest == 0 || double.IsNaN(nearest)) return nearest;
        }
        return nearest;
    }

    // `route === owner`: the architecture router keys the paths by route object, so the C# test is the reference, never a
    // record's value equality. reference-repair.mjs keys them by relationship index (a value type, compared by value).
    static bool SameRoute<TRoute>(TRoute route, TRoute owner) where TRoute : notnull =>
        typeof(TRoute).IsValueType ? EqualityComparer<TRoute>.Default.Equals(route, owner) : ReferenceEquals(route, owner);

    public static bool HasNewPinnedLabelCompetitor<TRoute>(TRoute owner, PinnedLabelScene<TRoute> before, PinnedLabelScene<TRoute> after) where TRoute : notnull
    {
        const double tolerance = 0.0001;
        var beforeLimit = before.Distance + tolerance;
        var afterLimit = after.Distance + tolerance;
        foreach (var (route, path) in after.Paths.Entries)
        {
            if (SameRoute(route, owner)) continue;
            var nextGap = DrawnPathRectClearance(path, after.Rect, afterLimit);
            if (nextGap > afterLimit) continue;
            var previous = before.Paths.Get(route);
            var prevGap = previous is not null ? DrawnPathRectClearance(previous, before.Rect, beforeLimit) : double.PositiveInfinity;
            if (prevGap > beforeLimit || nextGap + tolerance < prevGap
                || (prevGap + tolerance >= before.Distance && nextGap + tolerance < after.Distance)) return true;
        }
        return false;
    }

    public static bool PinnedLabelFitsNewRoute<TRoute>(TRoute owner, PinnedLabelScene<TRoute> scene, double halfStroke, double maxDistance) where TRoute : notnull
    {
        if (scene.Distance < halfStroke || scene.Distance > maxDistance) return false;
        var limit = scene.Distance + 0.0001;
        foreach (var (route, path) in scene.Paths.Entries)
        {
            if (!SameRoute(route, owner) && DrawnPathRectClearance(path, scene.Rect, limit) <= limit) return false;
        }
        return true;
    }

    // [line parameter, curve parameter, changesSide]
    static List<(double T, double S, bool ChangesSide)> LineCurveRoots(CrossingSegment line, CrossingSegment curve, Func<bool>? consume)
    {
        var u = Subtract(line.End, line.Start);
        var axis = Math.Abs(u.X) >= Math.Abs(u.Y) ? 0 : 1;
        var (linear, quadratic) = CurveTerms(curve.Start, curve.Control!.Value, curve.End);
        double[] terms = [Cross(u, Subtract(curve.Start, line.Start)), Cross(u, linear), Cross(u, quadratic)];
        var roots = new List<(double, double, bool)>();
        foreach (var (t, changesSide) in PolynomialRoots(terms, consume))
        {
            var s = (Axis(PointAt(curve, t), axis) - Axis(line.Start, axis)) / Axis(u, axis);
            if (InUnit(s)) roots.Add((s, t, changesSide));
        }
        return roots;
    }

    static List<(double T, double S, bool ChangesSide)> CurveRoots(CrossingSegment first, CrossingSegment second, Func<bool>? consume)
    {
        var (linear, quadratic) = CurveTerms(first.Start, first.Control!.Value, first.End);
        var det = Cross(linear, quadratic);
        var (secondLinear, secondQuadratic) = CurveTerms(second.Start, second.Control!.Value, second.End);
        Pt[] terms = [Subtract(second.Start, first.Start), secondLinear, secondQuadratic];
        // In the first curve's affine basis its coordinates are (t, t²).
        // Substituting the second curve into y - x² gives a univariate quartic.
        var x = terms.Select(vector => Cross(vector, quadratic) / det).ToArray();
        var y = terms.Select(vector => Cross(linear, vector) / det).ToArray();
        var implicitTerms = new double[5];
        for (var degree = 0; degree < 5; degree++)
        {
            var parts = new List<double> { degree < 3 ? y[degree] : 0 };
            for (var index = 0; index < 3; index++)
            {
                var other = degree - index;
                parts.Add(-x[index] * (other >= 0 && other < 3 ? x[other] : 0));
            }
            double value = 0, magnitude = 0;
            foreach (var term in parts) { value += term; magnitude += Math.Abs(term); }
            implicitTerms[degree] = Math.Abs(value) <= RoundOff * magnitude ? 0 : value;
        }
        var roots = new List<(double, double, bool)>();
        foreach (var (s, changesSide) in PolynomialRoots(implicitTerms, consume))
        {
            var t = (x[2] * s + x[1]) * s + x[0];
            if (InUnit(t)) roots.Add((t, s, changesSide));
        }
        return roots;
    }

    sealed record Ray(double Angle, double Curvature, double Slope) { public bool Left { get; init; } }

    static Ray Branch(CrossingSegment segment, double t, double sign)
    {
        var (linear, quadratic) = segment.Control is { } control
            ? CurveTerms(segment.Start, control, segment.End)
            : (Subtract(segment.End, segment.Start), new Pt(0, 0));
        var direction = new Pt(sign * (linear.X + 2 * t * quadratic.X), sign * (linear.Y + 2 * t * quadratic.Y));
        var speed = Hypot(direction);
        if (speed == 0 || double.IsNaN(speed)) return new(JsMath.Atan2(quadratic.Y, quadratic.X), 0, 0);
        var (x, y) = (direction.X / speed, direction.Y / speed);
        var curvature = Cross(new Pt(x, y), quadratic) / (speed * speed);
        var along = x * quadratic.X + y * quadratic.Y;
        return new(JsMath.Atan2(y, x), curvature, -2 * along * curvature / (speed * speed));
    }

    static Ray[]? RaysAt(List<CrossingSegment> segments, int index, double t)
    {
        var segment = segments[index];
        if (t <= Epsilon) return index != 0 ? [Branch(segments[index - 1], 1, -1), Branch(segment, 0, 1)] : null;
        if (t >= 1 - Epsilon) return index + 1 < segments.Count ? [Branch(segment, 1, -1), Branch(segments[index + 1], 0, 1)] : null;
        return [Branch(segment, t, -1), Branch(segment, t, 1)];
    }

    // V8's Array.prototype.sort for fewer than 32 elements (array-sort.tq: CountAndMakeRun, then BinaryInsertionSort). The
    // tangent comparator below is not transitive, so the result depends on this exact sequence of comparisons.
    // ponytail: short arrays only (the four rays); a longer array needs the port's Js.Sort or a full TimSort.
    internal static void SortShort<T>(T[] array, Func<T, T, double> order)
    {
        if (array.Length < 2) return;
        double compare(T a, T b) { var result = order(a, b); return double.IsNaN(result) ? 0 : result; } // V8 reads NaN as 0
        var runLength = 2;
        var isDescending = compare(array[1], array[0]) < 0;
        var previous = array[1];
        for (var index = 2; index < array.Length; index++)
        {
            var step = compare(array[index], previous);
            if (isDescending ? step >= 0 : step < 0) break;
            previous = array[index];
            runLength++;
        }
        if (isDescending) Array.Reverse(array, 0, runLength);
        for (var start = runLength; start < array.Length; start++)
        {
            var (left, right) = (0, start);
            var pivot = array[right];
            while (left < right)
            {
                var mid = left + ((right - left) >> 1);
                if (compare(pivot, array[mid]) < 0) right = mid;
                else left = mid + 1;
            }
            for (var p = start; p > left; p--) array[p] = array[p - 1];
            array[left] = pivot;
        }
    }

    static bool Alternating(Ray[]? left, Ray[]? right)
    {
        if (left is null || right is null) return false;
        // Put the angular cut in the largest gap so coincident tangents sort
        // together. For a tangent, compare the first two normal coefficients as
        // a function of distance along the shared tangent. Equal coefficients
        // describe the same local line or parabola and do not separate the rays.
        Ray[] rays = [left[0] with { Left = true }, left[1] with { Left = true }, right[0] with { Left = false }, right[1] with { Left = false }];
        SortShort(rays, (a, b) => a.Angle - b.Angle);
        const double turn = 2 * Math.PI;
        var gaps = rays.Select((ray, index) => rays[(index + 1) % 4].Angle - ray.Angle + (index == 3 ? turn : 0)).ToArray();
        // Math.max(...gaps) is NaN when any gap is; indexOf then misses and the origin is rays[0].
        var widestAt = gaps.Any(double.IsNaN) ? -1 : Array.IndexOf(gaps, gaps.Max());
        var origin = rays[(widestAt + 1) % 4].Angle;
        static bool Tolerance(double a, double b) => Math.Abs(a - b) <= RoundOff * Math.Max(Math.Abs(a), Math.Abs(b));
        double Order(Ray a, Ray b)
        {
            var angle = ((a.Angle - origin + turn) % turn) - ((b.Angle - origin + turn) % turn);
            if (Math.Abs(angle) > RoundOff) return angle;
            if (!Tolerance(a.Curvature, b.Curvature)) return a.Curvature - b.Curvature;
            return Tolerance(a.Slope, b.Slope) ? 0 : a.Slope - b.Slope;
        }
        SortShort(rays, Order);
        for (var index = 0; index < 4; index++)
        {
            var next = rays[(index + 1) % 4];
            if (rays[index].Left == next.Left || Order(rays[index], next) == 0) return false;
        }
        return true;
    }

    public static List<CrossingHit> VisibleCrossings(CrossingPath left, CrossingPath right, double limit = double.PositiveInfinity, Func<bool>? consume = null)
    {
        var hits = new List<CrossingHit>();
        if (!Overlaps(left.Bounds, right.Bounds)) return hits;
        for (var i = 0; i < left.Segments.Count; i++)
        {
            var a = left.Segments[i];
            for (var j = 0; j < right.Segments.Count; j++)
            {
                var b = right.Segments[j];
                if (consume is not null && !consume()) return hits;
                if (!Overlaps(a.Box, b.Box)) continue;
                var roots = a.Control is not null && b.Control is not null ? CurveRoots(a, b, consume)
                    : b.Control is not null ? LineCurveRoots(a, b, consume)
                    : a.Control is not null ? [.. LineCurveRoots(b, a, consume).Select(root => (root.S, root.T, root.ChangesSide))]
                    : LineRoots(a, b);
                foreach (var (t, s, changesSide) in roots)
                {
                    // The solver admits interior roots only when the paths change
                    // sides. At command boundaries use both adjacent directions.
                    var direct = t > Epsilon && t < 1 - Epsilon && s > Epsilon && s < 1 - Epsilon;
                    if (direct ? !changesSide : !Alternating(RaysAt(left.Segments, i, t), RaysAt(right.Segments, j, s))) continue;
                    var point = PointAt(a, t);
                    if (hits.Any(hit => Coincides(point, hit.Point))) continue;
                    hits.Add(new(point,
                        (t > 0.5 ? a.NextSourceSegment : null) ?? a.SourceSegment ?? i,
                        (s > 0.5 ? b.NextSourceSegment : null) ?? b.SourceSegment ?? j));
                    if (hits.Count >= limit) return hits;
                }
            }
        }
        return hits;
    }
}
