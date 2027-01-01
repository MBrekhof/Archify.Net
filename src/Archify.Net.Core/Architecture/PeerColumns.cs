using System.Text.Json.Nodes;

namespace Archify.Net;

// Cards on their final places and the source of their routes: `{ boxes, router }`. `ChannelFont` null is upstream's null;
// a plan that does not mention it draws its captions at 11.
sealed record PreparedPlacement(JsMap<string, Box> Boxes, RouteSource Router, double? ChannelFont = 11);

// `{ groups, entry, through }`.
sealed record PeerGroups(List<List<RankNode>> Groups, RankNode? Entry = null, bool Through = false);

sealed record SharedSplit(List<RankNode> First, List<RankNode> Last, RankNode Left, RankNode Right, List<RankNode> Shared,
    List<RankNode> Branch, List<RankNode> Leaves);

// `{ channels, gap, sign }` of one gutter.
sealed record PeerTrackSet(JsMap<JsonObject, ChannelTrack> Channels, double Gap, int Sign);

// peer-columns.mjs at v3.5.0: one service (or two) between columns of its peers.
static class PeerColumns
{
    static int Degree(RankNode n) => n.In.Count + n.Out.Count;

    // Large fan-outs have a natural order. Put the hub between balanced
    // banks of leaves, or face a bank of workers toward their shared sinks.
    public static PeerGroups? FanColumns(RankGraph graph)
    {
        var (nodes, links) = (graph.Nodes, graph.Links);
        var hub = nodes.Find(n => links.All(l => l.A == n || l.B == n)) ?? nodes.Find(n => n.Out.Count >= 8 && n.In.Count <= 1);
        if (hub is null) return null;
        var peers = nodes.Where(n => n != hub && (n.In.Contains(hub) || n.Out.Contains(hub))).ToList();
        var callers = peers.Where(n => n.Source).ToList();
        var entry = callers.Count == 1 && callers[0] is { Frame: null, Out.Count: 1 } caller
            && links.Any(l => l.A == caller && l.Repeated == 0) ? caller : null;
        var arms = peers.Where(n => n != entry).ToList();
        if (arms.Any(n => n.Frame != hub.Frame)) return null;
        var sinks = nodes.Where(n => n != hub && !peers.Contains(n)).ToList();
        if (sinks.Count == 0 && links.Count == peers.Count)
        {
            var middle = (arms.Count + 1) / 2;
            return new([arms[..middle], [hub], arms[middle..]], entry);
        }
        if (sinks.Count == 0 || sinks.Any(n => !n.Sink || n.Frame != sinks[0].Frame)
            || arms.Any(n => n.In.Count != 1 || n.In[0] != hub || n.Out.Any(p => !sinks.Contains(p)))) return null;
        double Center(RankNode n) => n.Out.Aggregate(0.0, (sum, p) => sum + sinks.IndexOf(p)) / Math.Max(1, n.Out.Count);
        Js.Sort(arms, (a, b) => Center(a) - Center(b));
        return new([[hub], arms, sinks], entry, Through: true);
    }

    // Some diagrams describe just one service group and its dependencies.
    // Keep intact outer frames on opposite sides. Without outer frames, split
    // peers by the inversions they introduce among the service ports.
    public static List<List<RankNode>>? Facing(RankGraph graph, RankNode a, RankNode b)
    {
        var (nodes, frame) = (graph.Nodes, a.Frame);
        if (frame is null || b.Frame != frame) return null;
        var center = nodes.Where(n => n.Frame == frame).ToList();
        var others = nodes.Where(n => n.Frame != frame).ToList();
        if (others.Count < 2 || nodes.Any(n => (n.In.Count == 0 && n.Out.Count == 0)
            || n.Out.Any(peer => (n.Frame == frame) == (peer.Frame == frame)))) return null;

        var positions = others.ToDictionary(n => n, n => n.In.Concat(n.Out).Select(peer => center.IndexOf(peer)).ToList());
        double Mean(RankNode n) => positions[n].Aggregate(0.0, (x, y) => x + y) / positions[n].Count;
        List<List<RankNode>> sides;
        if (others.All(n => n.Frame is not null) && graph.Groups.Count == 3)
        {
            sides = [.. graph.Groups.Where(g => g[0].Frame != frame).Select(g => g.ToList())];
            Js.Sort(sides, (u, v) => u.Count - v.Count);
        }
        else if (others.All(n => n.Frame is null))
        {
            sides = [[], []];
            Js.Sort(others, (u, v) => positions[v].Count - positions[u].Count);
            foreach (var n in others)
            {
                int Cost(List<RankNode> bank)
                {
                    var crossings = 0;
                    foreach (var peer in bank)
                    {
                        var order = Math.Sign(Mean(n) - Mean(peer)) is not 0 and var sign ? sign : 1;
                        crossings += positions[n].Sum(i => positions[peer].Count(j => (i - j) * order < 0));
                    }
                    return crossings + bank.Count;
                }
                sides[Cost(sides[1]) < Cost(sides[0]) ? 1 : 0].Add(n);
            }
        }
        else return null;
        if (sides[1].Contains(nodes[0])) sides.Reverse();
        foreach (var side in sides) Js.Sort(side, (u, v) => Mean(u) - Mean(v));
        return [sides[0], center, sides[1]];
    }

    static Box Copy(Box c) => new() { Id = c.Id, Source = c.Source, Width = c.Width, Height = c.Height };

    public static PeerTrackSet PeerTracks(List<Box> center, List<Box> bank, int sign, List<JsonObject> edges, double rim)
    {
        var peers = bank.Select(c => c.Id).ToHashSet();
        ChannelMeasure Measure(JsonObject edge)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            var hub = peers.Contains(from) ? to : from;
            var count = edges.Count(p => p.Str("from") == hub || p.Str("to") == hub);
            var label = LayeredText.LabelStation(edge, 192) ?? new([], 0, 6);
            // Reserve extra clearance for arrows arriving at a crowded hub.
            var span = center.Find(c => c.Id == hub)!.Height - 12;
            var portPitch = hub == to ? 16 : Math.Max(10, Math.Min(18, Math.Floor(span / Math.Max(1, count - 1))));
            return new(label.Width + rim, label.Height, label.Parts, label.Height + 5, portPitch);
        }
        // Separate measurement rows keep the central cards independent of the
        // label reservations on both sides.
        var rows = (sign > 0 ? [center, bank] : new[] { bank, center }).Select(group => group.Select(Copy).ToList()).ToList();
        var plan = SideChannels.Paired(rows, edges, Measure, sign > 0 ? SharedRail.Right : SharedRail.Left, tight: true);
        return new(plan.Channels, plan.Gap, sign);
    }

    public static bool CompactTracks(PeerTrackSet pair, JsMap<string, Box> boxes, double space)
    {
        SideChannels.RefineTracks(pair.Channels, pair.Gap, id => boxes.Get(id)!.Cy);
        // Disjoint vertical spans can reuse a track on the service side,
        // leaving the opposite end clear for the full caption.
        double Pos(ChannelTrack t) => t.Sign > 0 ? t.Distance : pair.Gap - t.Distance;
        var tracks = pair.Channels.Values.ToList();
        Js.Sort(tracks, (a, b) => (Pos(a) - Pos(b)) * pair.Sign);
        var limit = space - tracks.Aggregate(24.0, (most, t) => Math.Max(most, t.Width + 32));
        // Keep labelled elbows distinct. Even the tightest pitch must leave
        // the entire mask, approach and arrowhead reservation untouched.
        foreach (var step in tracks.Any(t => t.Edge["label"].Truthy()) ? new[] { 16, 12 } : [16, 12, 8])
        {
            var placed = new List<(double Lo, double Hi, double X)>();
            double maxX = 20;
            var assigned = new List<double>();
            foreach (var t in tracks)
            {
                var (start, end) = (boxes.Get(t.From)!.Cy + t.Start, boxes.Get(t.To)!.Cy + t.End);
                var (lo, hi) = (Math.Min(start, end), Math.Max(start, end));
                var x = placed.Where(p => p.Lo <= hi + step && p.Hi >= lo - step).Aggregate(20.0, (most, p) => Math.Max(most, p.X + step));
                if (lo != hi) placed.Add((lo, hi, x));
                maxX = Math.Max(maxX, x);
                assigned.Add(t.LabelAtEnd ? x : space - x);
            }
            if (!(maxX <= limit)) continue;
            for (var i = 0; i < tracks.Count; i++) tracks[i].Distance = assigned[i];
            return true;
        }
        return false;
    }

    // Center sparse columns beside the longest bank. When a column
    // represents downstream dependencies, align each with its own workers.
    static void AlignColumns(List<List<Box>> columns, Dictionary<Box, double> heights, JsMap<string, Box> boxes, List<RankNode>? sinks)
    {
        const double gap = 18;
        var spans = columns.Select(col => col.Aggregate(0.0, (sum, n) => sum + heights[n]) is var total ? AddGaps(col, heights) : total).ToList();
        var height = Js.MaxOf(spans);
        for (var index = 0; index < columns.Count; index++)
        {
            var col = columns[index];
            double y = 0;
            var spare = height - spans[index];
            var pitch = spare / Math.Max(1, col.Count - 1);
            for (var j = 0; j < col.Count; j++)
            {
                var box = col[j];
                var half = heights[box] / 2;
                if (sinks is not null && index == 2)
                {
                    // Leave room for the remaining sinks even if their spans interleave.
                    var sources = sinks[j].In;
                    var center = sources.Aggregate(0.0, (s, n) => s + boxes.Get(n.Id!)!.Cy) / sources.Count;
                    var skip = Math.Max(0, Math.Min(spare, center - y - half));
                    y += skip;
                    spare -= skip;
                }
                else if (col.Count == 1) y += spare / 2;
                else if (j > 0) y += pitch;
                box.Cy = y + half;
                box.Y = box.Cy - box.Height / 2;
                y += heights[box] + gap;
            }
        }
        // The sum starts at the gaps, as upstream's reduce does.
        static double AddGaps(List<Box> col, Dictionary<Box, double> heights) => col.Aggregate(gap * (col.Count - 1), (sum, n) => sum + heights[n]);
    }

    public static PreparedPlacement? Place(List<JsonObject> components, List<JsonObject> connections, PeerGroups plan, double width,
        Func<JsonObject, ResolvedBrand?> brandOf)
    {
        var (groups, entry, through) = plan;
        if (LayeredText.TierCards(components, width, brandOf) is not { } boxes) return null;
        var columns = groups.Select(group => group.Select(n => boxes.Get(n.Id!)!).ToList()).ToList();
        const double rim = 36;
        var pairs = new[] { 0, 2 }.Select(i =>
        {
            var ids = columns[i].Select(c => c.Id).ToHashSet();
            var edges = connections.Where(e => e.Str("from") != entry?.Id && (ids.Contains(e.Str("from")!) || ids.Contains(e.Str("to")!))).ToList();
            var tracks = through ? PeerTracks(columns[i], columns[1], 1 - i, edges, rim) : PeerTracks(columns[1], columns[i], i - 1, edges, rim);
            return (Tracks: tracks, Outer: columns[i], Direction: i - 1);
        }).ToList();
        var channels = new JsMap<JsonObject, ChannelTrack>();
        foreach (var pair in pairs) foreach (var (edge, track) in pair.Tracks.Channels.Entries) channels.Set(edge, track);
        var heights = new Dictionary<Box, double>();
        var gap = Math.Min(Math.Floor((1316 - width * 3) / 2), Math.Max(Math.Max(124, pairs[0].Tracks.Gap), pairs[1].Tracks.Gap));
        for (var i = 0; i < columns.Count; i++)
        {
            for (var j = 0; j < columns[i].Count; j++)
            {
                var box = columns[i][j];
                box.X = 70 + (width + gap) * i;
                box.Cx = box.X + width / 2;
                heights[box] = ArchitectureChannels.FitPorts(box, channels.Values, j == 0 || j == columns[i].Count - 1, 6);
            }
        }
        AlignColumns(columns, heights, boxes, through ? groups[2] : null);
        foreach (var (tracks, outer, direction) in pairs)
        {
            var delta = direction * ArchitectureChannels.BankShift(boxes, tracks.Channels.Values, 100);
            foreach (var b in outer) ArchitectureChannels.Lower(b, delta);
            if (!CompactTracks(tracks, boxes, gap)) return null;
        }
        var caller = entry is null ? null : boxes.Get(entry.Id!);
        var link = caller is null ? null : connections.First(e => e.Str("from") == caller.Id);
        var label = link is null ? null : LayeredText.LabelStation(link, 0);
        var top = 54 + (caller is null ? 0 : caller.Height + (label?.Height ?? 0) + 74);
        var cards = columns.SelectMany(col => col).ToList();
        var dy = top - Js.MinOf(cards.Select(c => c.Cy - heights[c] / 2));
        foreach (var b in cards) ArchitectureChannels.Lower(b, dy);
        var paths = new JsMap<JsonObject, ArchitectureChannels.SidedPath>();
        if (caller is not null && link is not null)
        {
            var hub = boxes.Get(link.Str("to")!)!;
            (caller.X, caller.Cx, caller.Y, caller.Cy) = (hub.X, hub.Cx, 54, 54 + caller.Height / 2);
            var start = caller.Y + caller.Height;
            var y = start + 18;
            var station = label is null ? null
                : ArchitectureChannels.Station(link, label.Parts, hub.Cx - label.Width / 2, y, label.Width, label.Height, hub.Cx, y + label.Height / 2 + 3);
            List<Pt> points = [new(hub.Cx, start), new(hub.Cx, hub.Y)];
            paths.Set(link, new(new(ConnectorStyle.ConnectorPath(points), points, Station: station), "bottom", "top"));
        }
        return new(boxes, ArchitectureChannels.ChannelPaths(channels, boxes, rim, paths));
    }

    // Two services that share many dependencies can face each other across
    // those dependencies. Keep private satellites on the outside and leave
    // the busiest shared node an open face for its own branch.
    public static SharedSplit? SharedDependencies(RankGraph graph, RankNode right, RankNode left, List<RankNode> common)
    {
        static bool Adjacent(RankNode a, RankNode b) => a.In.Contains(b) || a.Out.Contains(b);
        var shared = common.ToList();
        Js.Sort(shared, (a, b) => Degree(a) - Degree(b));
        var busy = shared[^1];
        var peers = graph.Nodes.Where(n => n != left && n != right && !shared.Contains(n)).ToList();
        var first = peers.Where(n => Adjacent(n, left)).ToList();
        var last = peers.Where(n => Adjacent(n, right)).ToList();
        var extra = peers.Where(n => !first.Contains(n) && !last.Contains(n)).ToList();
        var branch = extra.Where(n => Adjacent(n, busy)).ToList();
        Js.Sort(branch, (a, b) => Degree(b) - Degree(a));
        var leaves = extra.Where(n => !branch.Contains(n)).ToList();
        return first.Any(last.Contains) ? null : new(first, last, left, right, shared, branch, leaves);
    }

    // When the shared dependencies feed one outside sink, putting both
    // callers above them forces a lattice of crossings. Give the highlighted
    // path the horizontal axis. Flank the second caller with shared services
    // above and below, so it never has to reach around the outside sink.
    public static List<List<RankCell>>? SharedFrameRanks(RankGraph graph, SharedSplit split, bool aligned = false)
    {
        var (first, last, left, right, shared, branch, leaves) = split;
        if (branch.Count != 1) return null;
        var sink = branch[0];
        if (!sink.Sink || sink.Frame is not null || left.Frame is null || left.Frame != right.Frame
            || !shared.All(n => n.Frame == left.Frame && n.Out.Contains(sink))) return null;
        var path = graph.Main.Find(e => (e.A == left || e.A == right) && shared.Contains(e.B));
        if (path is null) return null;
        var (callers, peers, other) = path.A == left ? (first, last, right) : (last, first, left);
        var rest = shared.Where(n => n != path.B).ToList();
        var (near, above) = (rest[0], rest[1..]);
        List<RankNode> entry = [.. leaves, .. callers];
        var y = Math.Max(Math.Max(above.Count + 1, entry.Count - 1), peers.Count);
        var rows = Enumerable.Range(0, y + (aligned ? 2 : 1)).Select(_ => new List<RankCell>()).ToList();
        void Add(RankNode n, double x, int rank) => rows[rank].Add(new() { Id = n.Id!, Frame = n.Frame, X = x });
        for (var i = 0; i < entry.Count; i++) Add(entry[i], 0, y + 1 - entry.Count + i);
        // Stagger the middle pair to leave a channel on the left for the
        // primary handler and one on the right for writes to the sink.
        // When captions need four aligned columns, move the nearest service
        // below the handler to keep its approach to the upper services clear.
        var inset = aligned ? 0 : 0.25;
        for (var i = 0; i < above.Count; i++) Add(above[i], 2 + inset, y - 2 - i);
        Add(path.A, 1, y);
        Add(path.B, 2 + inset, y);
        Add(sink, 3 + 2 * inset, y);
        Add(near, 1 + inset, aligned ? y + 1 : y - 1);
        Add(other, 2 + inset, y - 1);
        for (var i = 0; i < peers.Count; i++) Add(peers[i], 3 + inset, y - 1 - i);
        return rows;
    }

    public static List<List<RankCell>>? SharedRanks(SharedSplit split, int inset)
    {
        var (first, last, left, right, shared, branch, leaves) = split;
        var @base = Math.Max(Math.Max(first.Count + 2, shared.Count - 1), last.Count / 2);
        if (branch.Count > 3 || leaves.Count > 4 || last.Count < inset || inset >= @base) return null;
        var rows = Enumerable.Range(0, Math.Max(last.Count, @base + 3)).Select(_ => new List<RankCell>()).ToList();
        void Add(RankNode n, double x, int y) => rows[y].Add(new() { Id = n.Id!, X = x });
        for (var k = 0; k < first.Count; k++) Add(first[k], 0, k + @base - 1 - first.Count);
        Add(left, 0, @base - 1);
        for (var k = 0; k < shared.Count; k++) Add(shared[k], 1, k + @base + 1 - shared.Count);
        Add(right, 2, @base - 1);
        for (var k = 0; k < last.Count - inset; k++) Add(last[k + inset], 3, k);
        for (var k = 0; k < inset; k++) Add(last[k], 2, k);
        for (var k = 0; k < branch.Count; k++) Add(branch[k], k, @base + 1);
        for (var k = 0; k < leaves.Count; k++) Add(leaves[k], k, @base + 2);
        if (rows.Any(row => row.Select(n => n.X).Distinct().Count() != row.Count)) return null;
        return [.. rows.Where(row => row.Count > 0)];
    }
}
