using System.Text.Json.Nodes;

namespace Archify.Net;

// hub-trunks.mjs at v3.5.0: two services with three common peers, drawn as bands of parallel traces.
static class HubTrunks
{
    // `{ hub, sink, conn, sy, ty, lane, corner }`.
    sealed class Trace(Box hub, Box sink, JsonObject conn)
    {
        public readonly Box Hub = hub, Sink = sink;
        public readonly JsonObject Conn = conn;
        public double Sy, Ty;
        public double? Lane;
        public int Corner;
    }

    // An unpinned service tier can face two independent groups of peers.
    // Order each bank by the mean position of the services it talks to.
    static JsMap<string, Box>? StackBanks(JsMap<string, Box> boxes, List<ArchBoundary> frames, IReadOnlyList<JsonObject> connections, string[] hubs)
    {
        if (frames.Count != 3 || boxes.Values.Any(b => b.Source["pos"].Truthy() || b.Source["size"].Truthy())) return null;
        var wraps = frames.ToDictionary(frame => frame, frame => frame.Wraps.ToList());
        var center = frames.Find(frame => hubs.All(wraps[frame].Contains));
        var ids = frames.SelectMany(frame => wraps[frame]).ToList();
        if (center is null || ids.Count != boxes.Count || ids.Distinct().Count() != ids.Count
            || ids.Any(id => !boxes.Has(id)) || frames.Any(frame => wraps[frame].Count < 2)) return null;
        var members = wraps[center];
        var peers = ids.ToDictionary(id => id, _ => new List<string>());
        foreach (var conn in connections)
        {
            var (from, to) = (conn.Str("from")!, conn.Str("to")!);
            if (members.Contains(from) == members.Contains(to)) return null;
            peers[from].Add(to);
            peers[to].Add(from);
        }
        if (peers.Values.Any(group => group.Count == 0)) return null;
        var sides = frames.Where(frame => frame != center).ToList();
        Js.Sort(sides, (a, b) => wraps[b].Count - wraps[a].Count);
        double Order(string id) => peers[id].Aggregate(0.0, (sum, p) => sum + members.IndexOf(p)) / peers[id].Count;
        var moved = boxes.Clone();
        double x = 80;
        foreach (var frame in new[] { sides[1], center, sides[0] })
        {
            var group = wraps[frame].ToList();
            if (frame != center) Js.Sort(group, (a, b) => Order(a) - Order(b));
            var width = Js.MaxOf(group.Select(id => boxes.Get(id)!.Width));
            var heights = group.Select(id => boxes.Get(id)!.Height).ToList();
            var gap = Math.Max(26, (680 - heights.Aggregate((a, b) => a + b)) / (group.Count - 1));
            double y = 84;
            for (var i = 0; i < group.Count; i++)
            {
                var box = boxes.Get(group[i])!;
                moved.Set(group[i], new Box
                {
                    Id = box.Id, X = x, Y = y, Width = width, Height = heights[i], Cx = x + width / 2, Cy = y + heights[i] / 2,
                    Source = box.Source, Brand = box.Brand, Relation = box.Relation, ChannelRows = box.ChannelRows,
                });
                y += heights[i] + gap;
            }
            x += width + 330;
        }
        return moved;
    }

    static JsMap<Box, List<Trace>> GroupBy(List<Trace> edges, Func<Trace, Box> key)
    {
        var groups = new JsMap<Box, List<Trace>>();
        foreach (var edge in edges)
        {
            if (!groups.Has(key(edge))) groups.Set(key(edge), []);
            groups.Get(key(edge))!.Add(edge);
        }
        return groups;
    }

    static void AssignPorts(JsMap<Box, List<Trace>> sources, JsMap<Box, List<Trace>> targets, bool transpose)
    {
        foreach (var (box, group) in targets.Entries)
        {
            Js.Sort(group, (a, b) => a.Hub.Cy - b.Hub.Cy);
            // Put the outer pair around the corners if the facing side is full.
            var spill = group.Count >= 4 && box.Height - 12 < 16 * (group.Count - 1);
            var pitch = Math.Min(transpose ? 96 : 24, (box.Height - 12) / Math.Max(1, group.Count - (spill ? 3 : 1)));
            for (var i = 0; i < group.Count; i++)
            {
                var edge = group[i];
                edge.Ty = box.Cy + (i - (group.Count - 1) / 2.0) * pitch;
                if (!spill || (i != 0 && i != group.Count - 1)) continue;
                edge.Corner = i == 0 ? -1 : 1;
                edge.Ty = box.Cy + edge.Corner * (box.Height / 2 + 18);
            }
        }
        foreach (var (box, group) in sources.Entries)
        {
            Js.Sort(group, (a, b) => a.Sink.Cy - b.Sink.Cy);
            var slots = group.Count - 1;
            var pitch = Math.Min(20, (box.Height - 14) / Math.Max(1, slots));
            var step = Math.Min(6, (box.Height - 10) / Math.Max(1, slots));
            var low = box.Y + 5;
            for (var i = 0; i < group.Count; i++)
            {
                var edge = group[i];
                var high = box.Y + box.Height - 5 - step * (slots - i);
                var preferred = box.Cy + (i - slots / 2.0) * pitch;
                var straight = Math.Abs(preferred - edge.Ty) < 16;
                edge.Sy = Math.Min(high, Math.Max(low, straight ? edge.Ty : preferred));
                if (Math.Abs(edge.Sy - edge.Ty) < 16) edge.Ty = edge.Sy;
                low = edge.Sy + step;
            }
        }
    }

    static void AssignLanes(List<Trace> edges, List<Box> sources, int sign)
    {
        // Each source has a band of parallel traces, not one painted path.
        // Allocate from the outside target inward so siblings never cross.
        foreach (var down in new[] { false, true })
        {
            var lanes = edges.Where(e => e.Ty != e.Sy && (e.Ty > e.Sy) == down).ToList();
            Js.Sort(lanes, (a, b) => down ? b.Sy - a.Sy : a.Sy - b.Sy);
            var lane = double.NegativeInfinity;
            (double Lo, double Hi)? previous = null;
            foreach (var edge in lanes)
            {
                var lo = Math.Min(edge.Sy, edge.Ty);
                var hi = Math.Max(edge.Sy, edge.Ty);
                var front = Js.MaxOf(sources.Where(b => b.Y - 6 < hi && b.Y + b.Height + 6 > lo).Select(b => sign * b.Cx + b.Width / 2));
                if (previous is { } last && (hi < last.Lo || lo > last.Hi)) lane = double.NegativeInfinity;
                previous = (lo, hi);
                lane = Math.Max(lane + 7, front + (down ? 19 : 16));
                edge.Lane = sign * lane;
            }
        }
    }

    static void Bundle(List<Trace> edges, int sign, JsMap<JsonObject, RoutedPath> routes, bool transpose, bool packed)
    {
        var sources = GroupBy(edges, edge => edge.Hub);
        AssignPorts(sources, GroupBy(edges, edge => edge.Sink), transpose);
        AssignLanes(edges, sources.Keys.ToList(), sign);
        Pt Orient(Pt p) => transpose ? new(p.Y, p.X) : p;
        foreach (var edge in edges)
        {
            var (hub, sink, conn) = (edge.Hub, edge.Sink, edge.Conn);
            var start = hub.Cx + sign * hub.Width / 2;
            var end = sink.Cx - sign * sink.Width / 2;
            var path = new List<Pt> { new(start, edge.Sy) };
            if (edge.Lane is { } lane) path.AddRange([new(lane, edge.Sy), new(lane, edge.Ty)]);
            if (edge.Corner != 0)
            {
                var x = end + sign * 20;
                path.AddRange([new(x, edge.Ty), new(x, sink.Cy + edge.Corner * sink.Height / 2)]);
            }
            else path.Add(new(end, edge.Ty));
            if (conn.Str("from") != hub.Id) path.Reverse();
            var points = path.Select(Orient).ToList();
            Pt? labelAt = null;
            if (conn["label"].Truthy())
            {
                var label = RoutingGeometry.ConnectionLabelBoxAt(conn, new Pt(0, 0));
                var gap = (packed ? 42 : 22) + (transpose ? label.Height : label.Width) / 2;
                var at = Orient(new(end - sign * gap, edge.Ty));
                labelAt = at with { Y = at.Y + 3 };
            }
            routes.Set(conn, new(ConnectorStyle.ConnectorPath(points), points, labelAt));
        }
    }

    static string[]? SharedHubs(IReadOnlyList<JsonObject> connections)
    {
        var targets = new JsMap<string, JsSet<string>>();
        foreach (var conn in connections)
        {
            var from = conn.Str("from")!;
            if (!targets.Has(from)) targets.Set(from, []);
            targets.Get(from)!.Add(conn.Str("to")!);
        }
        var hubs = targets.Entries.Where(entry => entry.Value.Count >= 3).ToList();
        for (var i = 0; i < hubs.Count; i++)
            for (var j = i + 1; j < hubs.Count; j++)
                if (hubs[i].Value.Count(hubs[j].Value.Has) >= 3) return [hubs[i].Key, hubs[j].Key];
        return null;
    }

    public static (JsMap<string, Box> Boxes, RouteSource Router)? Plan(JsMap<string, Box> initial, List<ArchBoundary> frames,
        IReadOnlyList<JsonObject> connections, Router router)
    {
        if (SharedHubs(connections) is not { } hubs) return null;
        var packedBoxes = StackBanks(initial, frames, connections, hubs);
        var packed = packedBoxes is not null;
        var boxes = packedBoxes ?? initial;
        var (first, second) = (boxes.Get(hubs[0])!, boxes.Get(hubs[1])!);
        var transpose = first.X != second.X && first.Cx != second.Cx;
        if (transpose && first.Y != second.Y && first.Cy != second.Cy) return null;
        var oriented = boxes;
        if (transpose)
        {
            oriented = new();
            foreach (var (id, b) in boxes.Entries)
                oriented.Set(id, new Box
                {
                    Id = b.Id, X = b.Y, Y = b.X, Width = b.Height, Height = b.Width, Cx = b.Cy, Cy = b.Cx,
                    Source = b.Source, Brand = b.Brand, Relation = b.Relation, ChannelRows = b.ChannelRows,
                });
        }
        var peer = oriented.Get(first.Id)!;
        static bool SameColumn(Box a, Box b) => a.X == b.X || a.Cx == b.Cx;
        // Leave split banks to the placement search so private sinks can
        // reflow into the same column as the shared ones.
        if (!packed && !first.Source["pos"].Truthy() && !second.Source["pos"].Truthy())
        {
            var sinks = connections.Where(c => hubs.Contains(c.Str("from"))).Select(c => oriented.Get(c.Str("to")!)!).ToList();
            if (!sinks.All(b => SameColumn(b, sinks[0]))) return null;
        }
        var routes = new JsMap<JsonObject, RoutedPath>();
        foreach (var sign in new[] { 1, -1 })
        {
            var edges = new List<Trace>();
            foreach (var conn in connections)
            {
                var from = oriented.Get(conn.Str("from")!)!;
                var to = oriented.Get(conn.Str("to")!)!;
                if (SameColumn(from, peer) == SameColumn(to, peer)) continue;
                var (hub, sink) = SameColumn(from, peer) ? (from, to) : (to, from);
                if (sign * (sink.Cx - hub.Cx) > 0) edges.Add(new(hub, sink, conn));
            }
            if (edges.Count >= 3 && edges.All(edge => SameColumn(edge.Sink, edges[0].Sink))) Bundle(edges, sign, routes, transpose, packed);
        }
        if (routes.Count == 0 || (packed && routes.Count != connections.Count)) return null;
        return (boxes, new RouteSource(conn => routes.Get(conn) ?? router.PathFor(conn), (conn, endpoint) =>
        {
            if (routes.Get(conn) is not { } route) return router.ConnectionEndpointSide(conn, endpoint);
            var points = route.Points;
            var (a, b) = endpoint == "source" ? (points[0], points[1]) : (points[^1], points[^2]);
            if (a.X == b.X) return a.Y < b.Y ? "bottom" : "top";
            return a.X < b.X ? "right" : "left";
        }));
    }
}
