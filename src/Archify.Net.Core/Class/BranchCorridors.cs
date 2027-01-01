using System.Text.Json.Nodes;
using static Archify.Net.RoutingGeometry;

namespace Archify.Net;

// class/branch-corridors.mjs at v3.5.0. Two independent branches can share a first segment or cross even when they share a
// type. Try a straight segment, one elbow or a two-turn lane; keeping the old ports would leave the coincident first segment
// in place.
static class BranchCorridors
{
    public sealed record Peer(JsonObject Relation, List<Pt> Points);
    public sealed record Candidate(List<Pt> Points, Sides Sides, double Length);

    static (double Position, double Size) Extent(Box box, int axis) => axis == 0 ? (box.X, box.Width) : (box.Y, box.Height);
    static (string Low, string High) Faces(int axis) => axis == 0 ? ("left", "right") : ("top", "bottom");

    public static IEnumerable<Candidate> Find(Box from, Box to, List<Pt> before, IReadOnlyList<Peer> peers, IReadOnlyList<Box> boxes,
        double[] canvas, double spacing, double clearance)
    {
        var candidates = new List<Candidate>();
        List<Pt> Occupied(string id) => [.. peers.Where(peer => peer.Relation.Str("from") == id || peer.Relation.Str("to") == id)
            .Select(peer => peer.Relation.Str("from") == id ? peer.Points[0] : peer.Points[^1])];
        var (fromPorts, toPorts) = (Occupied(from.Id), Occupied(to.Id));
        bool Free(Box box, Pt point) => (ReferenceEquals(box, from) ? fromPorts : toPorts)
            .All(other => Js.Hypot(other.X - point.X, other.Y - point.Y) >= clearance);
        var lengthLimit = RouteLength(before) * 1.3 + 2 * clearance;
        void Add(List<Pt> points, Sides sides)
        {
            var length = RouteLength(points);
            if (length <= lengthLimit && length <= 1.6 * RouteLength([points[0], points[^1]])) candidates.Add(new(points, sides, length));
        }
        string? SideAt(Box box, int axis, double lane)
        {
            var (position, size) = Extent(box, axis);
            if (lane <= position - clearance) return Faces(axis).Low;
            return lane >= position + size + clearance ? Faces(axis).High : null;
        }
        JsSet<double> Slots(Box box, int axis)
        {
            var (first, last) = PortLaneLimits(box, axis);
            var middle = (first + last) / 2;
            return Set([.. new[] { middle, first, last, middle - spacing, middle + spacing, middle - 2 * spacing, middle + 2 * spacing,
                first + spacing, last - spacing }.Where(value => value >= first && value <= last)]);
        }
        foreach (var axis in new[] { 0, 1 })
        {
            var (low, high) = Faces(axis);
            Pt At(double lane, double contact) => axis != 0 ? new(contact, lane) : new(lane, contact);
            var (starts, finishes) = (Slots(from, 1 - axis), Slots(to, 1 - axis));
            List<Pt> Contacts(Box box, string side, Pt old)
            {
                var face = Coord(Geometry.Anchor(box, side), axis);
                var options = ReferenceEquals(box, from) ? starts : finishes;
                var values = Coord(old, axis) == face ? Set([Coord(old, 1 - axis), .. options]) : options;
                return [.. values.Select(value => At(face, value)).Where(point => Free(box, point))];
            }
            var lanes = Set([Coord(before[1], axis), Coord(before[^2], axis)]);
            foreach (var box in new[] { from, to })
            {
                var (position, size) = Extent(box, axis);
                foreach (var gap in new[] { clearance, clearance + spacing })
                {
                    lanes.Add(position - gap);
                    lanes.Add(position + size + gap);
                }
            }
            var ((fromPosition, fromSize), (toPosition, toSize)) = (Extent(from, axis), Extent(to, axis));
            var start = Math.Min(fromPosition + fromSize, toPosition + toSize);
            var end = Math.Max(fromPosition, toPosition);
            if (start < end)
            {
                lanes.Add((start + end) / 2);
                var (a, b) = PortLaneLimits(from, 1 - axis);
                var (c, d) = PortLaneLimits(to, 1 - axis);
                var (first, last) = (Math.Max(a, c), Math.Min(b, d));
                var forward = fromPosition < toPosition;
                var sides = forward ? new Sides(high, low) : new Sides(low, high);
                foreach (var contact in Set([(first + last) / 2, first, last, .. starts, .. finishes]))
                {
                    if (contact < first || contact > last) continue;
                    List<Pt> points = forward ? [At(start, contact), At(end, contact)] : [At(end, contact), At(start, contact)];
                    if (Free(from, points[0]) && Free(to, points[1])) Add(points, sides);
                }
            }
            // An elbow can enter the adjacent face before meeting a return. The two ports fix the corner, so no search along the
            // corridor is needed.
            foreach (var lane in Slots(to, axis))
            {
                if (SideAt(from, axis, lane) is not { } fromSide) continue;
                var face = Coord(Geometry.Anchor(from, fromSide), axis);
                foreach (var contact in starts)
                {
                    if (SideAt(to, 1 - axis, contact) is not { } toSide) continue;
                    var (a, b) = (At(face, contact), At(lane, Coord(Geometry.Anchor(to, toSide), 1 - axis)));
                    if (Free(from, a) && Free(to, b)) Add([a, At(lane, contact), b], new(fromSide, toSide));
                }
            }
            if (before.Count < 4) continue;
            foreach (var lane in lanes)
            {
                if (lane < 8 || lane > canvas[axis] - 8) continue;
                if (SideAt(from, axis, lane) is not { } fromSide || SideAt(to, axis, lane) is not { } toSide) continue;
                var ends = Contacts(to, toSide, before[^1]);
                foreach (var a in Contacts(from, fromSide, before[0]))
                {
                    foreach (var b in ends)
                    {
                        if (Math.Abs(Coord(a, 1 - axis) - Coord(b, 1 - axis)) < clearance) continue;
                        Add([a, At(lane, Coord(a, 1 - axis)), At(lane, Coord(b, 1 - axis)), b], new(fromSide, toSide));
                    }
                }
            }
        }
        // Reject obvious collisions before invoking the label and marker checks.
        var segments = peers.SelectMany(peer => Legs(peer.Points)).ToList();
        var tight = new List<Candidate>();
        Js.Sort(candidates, (a, b) => a.Points.Count != b.Points.Count ? a.Points.Count - b.Points.Count : a.Length - b.Length);
        foreach (var candidate in candidates)
        {
            var legs = Legs(candidate.Points).ToList();
            if (legs.Where((leg, i) => segments.Any(other => Geometry.ProperSegmentIntersection(leg.Start, leg.End, other.Start, other.End) is not null)
                || boxes.Any(box => !(i == 0 && ReferenceEquals(box, from)) && !(i == legs.Count - 1 && ReferenceEquals(box, to))
                    && Geometry.SegmentIntersectsRect(leg, box, 10))).Any()) continue;
            // Prefer open lanes to running parallel against a box or another branch. Keep tighter candidates for a crowded but
            // usable corridor.
            if (peers.Any(peer => CloseParallelRuns(candidate.Points, peer.Points, clearance).Any(run => run.Overlap >= 32))
                || legs.Any(leg => boxes.Any(box => !ReferenceEquals(box, from) && !ReferenceEquals(box, to)
                    && Geometry.SegmentIntersectsRect(leg, box, clearance)))) tight.Add(candidate);
            else yield return candidate;
        }
        foreach (var candidate in tight) yield return candidate;
    }

    static IEnumerable<Segment> Legs(List<Pt> points) => points.Skip(1).Select((end, index) => new Segment(points[index], end));

    static JsSet<double> Set(IEnumerable<double> values)
    {
        var set = new JsSet<double>();
        foreach (var value in values) set.Add(value);
        return set;
    }
}
