using System.Text.Json.Nodes;

namespace Archify.Net;

// The parts of a relationship plan that a branch move replaces.
public sealed record BranchPlan(Func<JsonObject, RoutedPath> PathFor, Func<JsonObject, string, string> ConnectionEndpointSide,
    Func<JsonObject, Sides> InferredSides);

// erd/branch-lanes.mjs at v3.5.0.
public static class BranchLanes
{
    // A solid line painted over a dashed line changes the meaning of a key. Only branches of the same kind at a common table
    // may share a bus.
    public static bool HasAmbiguousRuns(Func<JsonObject, RoutedPath> pathFor, IReadOnlyList<JsonObject> relationships, Func<JsonObject, string> styleOf)
    {
        for (var i = 0; i < relationships.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                var (edge, other) = (relationships[i], relationships[j]);
                if (RoutingGeometry.RelationshipsShareEndpoint(edge, other) && styleOf(edge) == styleOf(other)) continue;
                if (RoutingGeometry.CloseParallelRuns(pathFor(edge).Points, pathFor(other).Points, 1).Any(run => run.Overlap >= 8)) return true;
            }
        }
        return false;
    }

    // `path` runs from the peer to the common table, whichever end that is.
    sealed record Branch(JsonObject Edge, string End, string Side, List<Pt> Path, int Axis, double Sign, string Style)
    {
        public Pt Peer => Path[0];
        public Pt Port => Path[^1];
        public double Lane { get; init; }
        public double Direction { get; init; }
        public bool TurnBack { get; init; }
        public double Outward { get; init; }
        public int Departure { get; init; }
    }

    delegate void Move(Branch branch, List<Pt> path, string? nextSide = null);

    static double At(Pt point, int axis) => axis == 0 ? point.X : point.Y;
    static Pt With(Pt point, int axis, double value) => axis == 0 ? point with { X = value } : point with { Y = value };
    static double Sign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;

    static bool NeedsLanes(List<Branch> items)
    {
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            foreach (var other in items.Take(index))
            {
                if (item.Lane == other.Lane)
                {
                    if (item.Style != other.Style) return true;
                    continue;
                }
                for (var i = 1; i < item.Path.Count; i++)
                    for (var j = 1; j < other.Path.Count; j++)
                        if (Geometry.ProperSegmentIntersection(item.Path[i - 1], item.Path[i], other.Path[j - 1], other.Path[j]) is not null) return true;
            }
        }
        return false;
    }

    // Viewed towards the common face, the closest peer takes the inside lane of a U. In a Z the order reverses. Assign lanes
    // and existing ports together so neither set of turns cuts across the other branches.
    static void NestFace(List<Branch> items, Move move, double glyph, double step)
    {
        if (!NeedsLanes(items)) return;
        var (axis, sign, direction, turnBack) = (items[0].Axis, items[0].Sign, items[0].Direction, items[0].TurnBack);
        var along = 1 - axis;
        Js.Sort(items, (a, b) => (At(a.Peer, along) - At(b.Peer, along)) * direction * (turnBack ? 1 : -1));
        var ports = items.Select(item => item.Port).ToList();
        Js.Sort(ports, (a, b) => (At(b, along) - At(a, along)) * direction);
        if (items.Where((item, i) => (At(item.Peer, along) - At(ports[i], along)) * direction < 2 * step).Any()) return;

        var face = At(ports[0], axis);
        double Distance(double x) => (x - face) * sign;
        var room = items.Select((item, i) => Distance(At(item.Peer, axis)) - i * step).ToList();
        var offset = turnBack
            ? Math.Max(Math.Max(glyph, glyph + Js.MaxOf(room)), Js.MaxOf(items.Select(item => Distance(item.Lane))) - (items.Count - 1) * step)
            : Math.Min(glyph + step / 2, Js.MinOf(room) - glyph);
        if (offset < glyph) return;
        for (var i = 0; i < items.Count; i++)
        {
            var lane = face + sign * (offset + i * step);
            move(items[i], [items[i].Peer, With(items[i].Peer, axis, lane), With(ports[i], axis, lane), ports[i]]);
        }
    }

    // A bypass around intervening tables can hide a second key on both its long rail and its return. Separate the two turns,
    // keeping the nearer peer on the inside and the outside branch closest to the common table.
    static void NestBypass(List<Branch> items, Move move, double step)
    {
        if (items.Count != 2 || items[0].Style == items[1].Style) return;
        var (axis, sign, outward) = (items[0].Axis, items[0].Sign, items[0].Outward);
        var along = 1 - axis;
        Js.Sort(items, (a, b) => (At(b.Path[2], axis) - At(a.Path[2], axis)) * sign);
        var ports = items.Select(item => item.Port).ToList();
        Js.Sort(ports, (a, b) => (At(b, along) - At(a, along)) * outward);
        for (var i = 0; i < items.Count; i++)
        {
            var (rail, turn, end) = (items[i].Path[2], items[i].Path[3], items[i].Path[4]);
            var railAlong = At(rail, along) + outward * (1 - i) * step;
            var turnAxis = At(turn, axis) + sign * i * step;
            rail = With(rail, along, railAlong);
            turn = With(With(turn, along, railAlong), axis, turnAxis);
            end = With(With(end, axis, turnAxis), along, At(ports[i], along));
            move(items[i], [items[i].Peer, items[i].Path[1], rail, turn, end, ports[i]]);
        }
    }

    // An elbow and a dogleg leaving aligned peers can land on adjacent sides of one table in the wrong order. Exchange their
    // approaches only.
    static void SwapCorner(List<Branch> items, Move move, Func<JsonObject, bool> moved)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (moved(item.Edge)) continue;
            foreach (var other in items.Skip(i + 1))
            {
                if (moved(other.Edge) || item.Path.Count == other.Path.Count) continue;
                if (Geometry.ProperSegmentIntersection(item.Peer, item.Path[1], other.Path[1], other.Path[2]) is null
                    && Geometry.ProperSegmentIntersection(other.Path[0], other.Path[1], item.Path[1], item.Path[2]) is null) continue;
                foreach (var (from, to) in new[] { (item, other), (other, item) })
                {
                    var bend = With(to.Path[1], 1 - item.Departure, At(from.Peer, 1 - item.Departure));
                    move(from, [from.Peer, bend, .. to.Path.Skip(2)], to.Side);
                }
                break;
            }
        }
    }

    public static BranchPlan? NestBranchLanes(BranchPlan plan, IReadOnlyList<JsonObject> relationships, Func<JsonObject, string> styleOf, double glyph, double step)
    {
        var (faces, rails, corners) = (new JsMap<string, List<Branch>>(), new JsMap<string, List<Branch>>(), new JsMap<string, List<Branch>>());
        static void Add(JsMap<string, List<Branch>> groups, string key, Branch item)
        {
            if (!groups.Has(key)) groups.Set(key, []);
            groups.Get(key)!.Add(item);
        }
        static string N(double value) => Js.Num(value);
        foreach (var edge in relationships)
        {
            var points = plan.PathFor(edge).Points;
            if (points.Count is not (3 or 4 or 6)) continue;
            foreach (var end in new[] { "target", "source" })
            {
                var side = plan.ConnectionEndpointSide(edge, end);
                var axis = side is "left" or "right" ? 0 : 1;
                var along = 1 - axis;
                var sign = side is "right" or "bottom" ? 1 : -1;
                var path = end == "target" ? points : points.AsEnumerable().Reverse().ToList();
                var (peer, p, q, port) = (path[0], path[1], path[2], path[^1]);
                var id = edge.Str(end == "target" ? "to" : "from");
                var item = new Branch(edge, end, side, path, axis, sign, styleOf(edge));
                if (path.Count == 6)
                {
                    var (turn, last) = (path[3], path[4]);
                    var outward = Sign(At(turn, along) - At(port, along));
                    if (At(q, along) != At(turn, along) || At(last, along) != At(port, along) || At(p, axis) != At(q, axis) || At(turn, axis) != At(last, axis)
                        || (At(q, axis) - At(turn, axis)) * sign <= 2 * step || (At(q, along) - At(peer, along)) * outward <= 0) continue;
                    Add(rails, $"{id}:{side}:{N(outward)}:{N(turn.X)}:{N(turn.Y)}", item with { Outward = outward });
                    continue;
                }
                var departure = peer.X == p.X ? 1 : 0;
                Add(corners, $"{id}:{end}:{departure}:{N(At(peer, departure))}", item with { Departure = departure });
                if (path.Count != 4 || At(p, axis) != At(q, axis) || At(peer, along) != At(p, along) || At(port, along) != At(q, along)) continue;
                var turnBack = (At(p, axis) - At(peer, axis)) * sign > 0;
                var direction = Sign(At(peer, along) - At(port, along));
                Add(faces, $"{id}:{side}:{turnBack}:{N(direction)}", item with { Lane = At(p, axis), Direction = direction, TurnBack = turnBack });
            }
        }
        var moved = new JsMap<JsonObject, (string End, string Side, RoutedPath Path)>();
        void MoveBranch(Branch branch, List<Pt> path, string? nextSide = null)
        {
            if (branch.End == "source") path.Reverse();
            moved.Set(branch.Edge, (branch.End, nextSide ?? branch.Side, new(Geometry.RoundedPath(path, 8), path)));
        }
        bool Free(List<Branch> items) => items.Count >= 2 && items.All(item => !moved.Has(item.Edge));
        foreach (var items in faces.Values) if (Free(items)) NestFace(items, MoveBranch, glyph, step);
        foreach (var items in rails.Values) if (Free(items)) NestBypass(items, MoveBranch, step);
        foreach (var items in corners.Values) if (items.Count >= 2) SwapCorner(items, MoveBranch, moved.Has);
        if (moved.Count == 0) return null;
        string SideFor(JsonObject edge, string end) => moved.Has(edge) && moved.Get(edge).End == end ? moved.Get(edge).Side : plan.ConnectionEndpointSide(edge, end);
        return new(edge => moved.Has(edge) ? moved.Get(edge).Path : plan.PathFor(edge), SideFor,
            edge => moved.Has(edge) ? new(SideFor(edge, "source"), SideFor(edge, "target")) : plan.InferredSides(edge));
    }
}
