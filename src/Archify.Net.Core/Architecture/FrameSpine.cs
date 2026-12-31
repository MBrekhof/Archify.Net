using System.Text.Json.Nodes;

namespace Archify.Net;

// A proposal of the frame passes: `{ moved, routingOptions, avoidTransit, paired, sides, fold, split }`.
sealed record FramePlan(JsMap<string, Box> Moved, RouterOptions? RoutingOptions = null, bool AvoidTransit = false,
    bool Paired = false, bool Sides = false, bool Fold = false, bool Split = false);

// frame-spine.mjs at v3.5.0. Each row considers at most 6! assignments. Rank up to eight paths
// without running the router, then route just the best placement.
static class FrameSpine
{
    const int maxColumns = 6;
    const int pathLimit = 8;

    sealed record FramePath(List<string> Path, int Focus, int Pairs);
    // The columns of one frame on the path and the rows its members use.
    sealed record Interval(List<double> Columns, double Low, double High);

    // Try short paths through the frames, starting and ending anywhere.
    // Favor paths that carry the highlighted links and their return traffic.
    static List<FramePath> FramePaths(JsMap<string, Box> boxes, IReadOnlyList<JsonObject> edges, Dictionary<string, ArchBoundary> owner, int frameCount)
    {
        var links = new JsMap<string, JsMap<string, bool>>();
        foreach (var id in boxes.Keys) links.Set(id, new());
        foreach (var edge in edges)
        {
            var targets = links.Get(edge.Str("from")!)!;
            var to = edge.Str("to")!;
            targets.Set(to, targets.Get(to) || edge.Str("variant") == "emphasis");
        }
        var candidates = new List<FramePath>();
        void Extend(List<string> chain, HashSet<ArchBoundary> frames, int focus, int pairs)
        {
            var last = chain[^1];
            if (chain.Count >= 3 && frames.Count == frameCount) candidates.Add(new(chain, focus, pairs));
            if (chain.Count >= maxColumns) return;
            foreach (var (peer, strong) in links.Get(last)!.Entries)
            {
                if (chain.Contains(peer)) continue;
                var frame = owner.GetValueOrDefault(peer);
                if (frame is not null && frame != owner.GetValueOrDefault(last) && frames.Contains(frame)) continue;
                Extend([.. chain, peer], frame is null ? frames : [.. frames, frame], focus + (strong ? 1 : 0),
                    pairs + (links.Get(peer)!.Has(last) ? 1 : 0));
            }
        }
        foreach (var id in boxes.Keys) Extend([id], owner.TryGetValue(id, out var frame) ? [frame] : [], 0, 0);
        Js.Sort(candidates, (a, b) => Js.Or(Js.Or(b.Focus - a.Focus, b.Pairs - a.Pairs), b.Path.Count - a.Path.Count));
        return candidates.Take(pathLimit).ToList();
    }

    static JsMap<string, double>? BandsAround(List<string> path, JsMap<string, Box> boxes, IReadOnlyList<JsonObject> edges, Dictionary<string, ArchBoundary> owner)
    {
        var row = new JsMap<string, double>();
        foreach (var id in path) row.Set(id, 0);
        var neighbors = boxes.Keys.ToDictionary(id => id, _ => new List<(string Peer, int Sign)>());
        foreach (var edge in edges)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            neighbors[from].Add((to, -1));
            neighbors[to].Add((from, 1));
        }
        // Follow a side branch until it turns back, then keep siblings
        // together. External dependencies clear the rows used by their frame.
        while (row.Count < boxes.Count)
        {
            var band = new List<(string Id, double Y)>();
            foreach (var id in boxes.Keys)
            {
                if (row.Has(id)) continue;
                var near = neighbors[id].Where(link => row.Has(link.Peer)).ToList();
                if (near.Count == 0) continue;
                var signed = near.Aggregate(0.0, (sum, link) => sum + Js.Or(Math.Sign(row.Get(link.Peer)), link.Sign));
                var direction = signed < 0 ? -1 : 1;
                var distance = Js.MaxOf(near.Select(link => row.Get(link.Peer) * direction + (link.Sign == direction ? 1 : 0)), 1);
                band.Add((id, direction * distance));
            }
            if (band.Count == 0) return null;
            foreach (var (id, y) in band) row.Set(id, y);
        }
        foreach (var id in row.Keys.ToList())
        {
            var y = row.Get(id);
            if (y == 0 || owner.ContainsKey(id)) continue;
            var frames = neighbors[id].Select(link => owner.GetValueOrDefault(link.Peer)).OfType<ArchBoundary>().Distinct().Count();
            if (frames > 1)
            {
                // Keep a shared entry above the stage it feeds. When the stage
                // has enough room, put its attached services on the other side.
                foreach (var (peer, _) in neighbors[id])
                {
                    if (!owner.TryGetValue(peer, out var frame) || row.Get(peer) != 0) continue;
                    var wraps = frame.Wraps.ToList();
                    var members = wraps.Where(member => row.Get(member) != 0).ToList();
                    if (2 * members.Count > wraps.Count) continue;
                    foreach (var member in members) if (row.Get(member) == y) row.Set(member, -y);
                }
            }
            if (frames != 1) continue;
            var sign = Math.Sign(y);
            foreach (var (peer, _) in neighbors[id])
                if (owner.ContainsKey(peer) && row.Get(peer) * sign >= Math.Abs(row.Get(id))) row.Set(id, row.Get(peer) + sign);
        }
        return row;
    }

    static bool PlaceBand(JsMap<string, List<double>> available, JsMap<string, double> column, JsMap<string, double> row,
        IReadOnlyList<JsonObject> edges, Dictionary<string, ArchBoundary> owner, Dictionary<ArchBoundary, Interval> intervals)
    {
        var ids = available.Keys.ToList();
        List<double>? best = null;
        double[]? score = null;
        var links = edges.Select(edge => (From: edge.Str("from")!, To: edge.Str("to")!))
            .Where(link => (available.Has(link.From) || available.Has(link.To))
                && (available.Has(link.From) || column.Has(link.From)) && (available.Has(link.To) || column.Has(link.To))).ToList();
        var used = new HashSet<double>();
        void Visit(int index)
        {
            if (index < ids.Count)
            {
                var id = ids[index];
                foreach (var x in available.Get(id)!)
                {
                    if (!used.Add(x)) continue;
                    column.Set(id, x);
                    Visit(index + 1);
                    used.Remove(x);
                    column.Delete(id);
                }
                return;
            }
            double length = 0, bends = 0, blocked = 0;
            foreach (var (from, to) in links)
            {
                var (x1, x2, y1, y2) = (column.Get(from), column.Get(to), row.Get(from), row.Get(to));
                length += Math.Abs(x1 - x2);
                // Leaving a frame across a corner can send the elbow through
                // the next group. Prefer a free slot directly beyond its own frame.
                if (x1 != x2 && y1 != y2 && owner.ContainsKey(from) != owner.ContainsKey(to))
                {
                    var home = intervals[owner.GetValueOrDefault(from) ?? owner[to]];
                    if (!home.Columns.Contains(owner.ContainsKey(from) ? x2 : x1)) blocked++;
                }
                if (x1 != x2 && y1 != y2) bends += Math.Abs(y1 - y2);
                else if (Math.Abs(x1 - x2) + Math.Abs(y1 - y2) > 1)
                {
                    foreach (var (id, x) in column.Entries)
                    {
                        var y = row.Get(id);
                        if (x1 == x2 ? x == x1 && (y - y1) * (y - y2) < 0 : y == y1 && (x - x1) * (x - x2) < 0) blocked++;
                    }
                }
            }
            double[] next = [blocked, bends, length];
            if (score is not null && !ArchitectureCompiler.BetterScore(next, score)) return;
            score = next;
            best = ids.Select(column.Get).ToList();
        }
        Visit(0);
        if (best is null) return false;
        for (var i = 0; i < ids.Count; i++) column.Set(ids[i], best[i]);
        return true;
    }

    public static JsMap<double, double> Centers(JsMap<string, Box> boxes, IEnumerable<KeyValuePair<string, double>> positions, int axis, double gap)
    {
        var sizes = new JsMap<double, double>();
        foreach (var (id, i) in positions) sizes.Set(i, Math.Max(sizes.Get(i), PlacementCandidates.Size(boxes.Get(id)!, axis)));
        double offset = 48;
        var centers = new JsMap<double, double>();
        var keys = sizes.Keys.ToList();
        Js.Sort(keys, (a, b) => a - b);
        foreach (var i in keys)
        {
            centers.Set(i, offset + sizes.Get(i) / 2);
            offset += sizes.Get(i) + gap;
        }
        return centers;
    }

    static JsMap<string, Box>? Pack(ArchScene scene, IReadOnlyList<JsonObject> connections, List<string> path, Dictionary<string, ArchBoundary> owner,
        double dx, double dy)
    {
        var boxes = scene.Boxes;
        var column = new JsMap<string, double>();
        for (var index = 0; index < path.Count; index++) column.Set(path[index], index);
        if (BandsAround(path, boxes, connections, owner) is not { } row) return null;
        var intervals = scene.Titles.Boundaries.ToDictionary(frame => frame, frame =>
        {
            var wraps = frame.Wraps.ToList();
            var rows = wraps.Select(row.Get).ToList();
            return new Interval(wraps.Where(column.Has).Select(column.Get).ToList(), Js.MinOf(rows), Js.MaxOf(rows));
        });
        var bands = row.Values.Distinct().Where(y => y != 0).ToList();
        Js.Sort(bands, (a, b) => Js.Or(Math.Abs(a) - Math.Abs(b), a - b));
        var all = column.Values.ToList();
        foreach (var y in bands)
        {
            var ids = row.Keys.Where(id => row.Get(id) == y).ToList();
            var free = all.Where(x => !intervals.Values.Any(f => f.Columns.Contains(x) && f.Low <= y && f.High >= y)).ToList();
            var available = new JsMap<string, List<double>>();
            foreach (var id in ids) available.Set(id, owner.TryGetValue(id, out var frame) ? intervals[frame].Columns : free);
            if (ids.Count > path.Count || !PlaceBand(available, column, row, connections, owner, intervals)) return null;
        }
        var xs = Centers(boxes, column.Entries, 0, dx);
        var ys = Centers(boxes, row.Entries, 1, dy);
        var moved = new JsMap<string, Box>();
        foreach (var (id, box) in boxes.Entries)
            moved.Set(id, PlacementCandidates.Move(box, xs.Get(column.Get(id)) - box.Width / 2, ys.Get(row.Get(id)) - box.Height / 2));
        return moved;
    }

    public static FramePlan? FrameSpinePlacement(ArchScene initial, IReadOnlyList<JsonObject> connections)
    {
        var (boxes, boundaries) = (initial.Boxes, initial.Titles.Boundaries);
        var owner = new Dictionary<string, ArchBoundary>();
        foreach (var frame in boundaries)
            foreach (var id in frame.Wraps)
                if (!boxes.Has(id) || !owner.TryAdd(id, frame)) return null;
        if (connections.Any(edge => edge.Str("from") == edge.Str("to"))) return null;
        if (!connections.Any(edge => owner.TryGetValue(edge.Str("from")!, out var from) && owner.TryGetValue(edge.Str("to")!, out var to) && from != to)) return null;
        // Span both frame insets, then make room for longer edge captions.
        var gap = Math.Min(144, Js.MaxOf(connections.Select(RoutingGeometry.HorizontalLabelClearance), 80));
        var dx = Math.Ceiling(gap / 4) * 4;
        var dy = Math.Min(100, Math.Max(72, Math.Ceiling(gap * 0.8)));
        JsMap<string, Box>? moved = null;
        double[]? score = null;
        foreach (var (path, focus, _) in FramePaths(boxes, connections, owner, boundaries.Count))
        {
            if (Pack(initial, connections, path, owner, dx, dy) is not { } next) continue;
            var links = connections.Select(edge => (From: next.Get(edge.Str("from")!)!, To: next.Get(edge.Str("to")!)!)).ToList();
            var interference = FrameRowOrder.DirectRouteInterference(next.Values.ToList(), links, box => box);
            var bends = links.Count(link => link.From.Cx != link.To.Cx && link.From.Cy != link.To.Cy);
            var distance = links.Aggregate(0.0, (n, link) => n + Math.Abs(link.From.Cx - link.To.Cx) + Math.Abs(link.From.Cy - link.To.Cy));
            double[] rank = [interference, -focus, bends, distance];
            if (score is not null && !ArchitectureCompiler.BetterScore(rank, score)) continue;
            score = rank;
            moved = next;
        }
        if (moved is null) return null;
        // Reserve facing ports for aligned cards. Keep forward and reverse
        // lanes in geometric order regardless of relation or component IDs.
        var reservedSides = new JsMap<JsonObject, Sides>();
        foreach (var edge in connections)
        {
            var from = moved.Get(edge.Str("from")!)!;
            var to = moved.Get(edge.Str("to")!)!;
            if (from.Cx == to.Cx || from.Cy == to.Cy) reservedSides.Set(edge, new(Geometry.DefaultFromSide(from, to), Geometry.DefaultToSide(from, to)));
        }
        double? PortOrderFor(JsonObject edge, string endpoint, string side)
        {
            if (!reservedSides.Has(edge)) return null;
            var from = moved.Get(edge.Str("from")!)!;
            var to = moved.Get(edge.Str("to")!)!;
            return from.Cy == to.Cy ? from.Cy + Math.Sign(from.Cx - to.Cx) : from.Cx + Math.Sign(to.Cy - from.Cy);
        }
        return new(moved, new RouterOptions(ReservedSides: reservedSides, PortOrderFor: PortOrderFor), AvoidTransit: true);
    }
}
