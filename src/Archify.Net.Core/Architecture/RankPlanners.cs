using System.Text.Json.Nodes;

namespace Archify.Net;

// `frameEntry`'s answer: which leading tier the sources ask for. One group of properties is set, the rest stays null.
sealed record FrameEntry
{
    public RankNode? Start { get; init; }
    public List<List<RankNode>>? Flanks { get; init; }
    public CallerGroup? Subscribers { get; init; }
    public List<RankNode>? Path { get; init; }
    public List<RankNode>? Side { get; init; }
    public RankGateway? Inlet { get; init; }
    public List<RankNode>? Terminal { get; init; }
    public List<RankEdge>? Returns { get; init; }
    public List<RankNode>? Clients { get; init; }
    public RankNode? Gateway { get; init; }
    public List<List<RankNode>>? Inputs { get; init; }
    public bool SingleInput { get; init; }
    public List<RankNode>? Pipeline { get; init; }
    public RankNode? Peer { get; init; }
}

sealed record CallerGroup(RankNode Start, RankNode Gateway, List<RankNode> Callers, List<RankNode> Owner, List<RankNode> Other, List<RankNode> Loose, RankNode? Reply);

// component-ranks.mjs at v3.5.0, the planners: each recognises one shape of graph and seeds (or skips) the exchange search.
static partial class ComponentRanks
{
    static RankCell Place(RankNode n, double x) => new() { Id = n.Id!, Frame = n.Frame, X = x };

    // Two callers of the same pair of services cannot both run straight down
    // to both services. Split the services above and below the callers instead.
    // Their common sink can then receive both paths around the outside.
    public static List<List<RankCell>>? SplitPairRanks(RankGraph graph)
    {
        foreach (var sink in graph.Nodes)
        {
            if (!sink.Sink || sink.In.Count != 2) continue;
            var (upper, lower) = (sink.In[0], sink.In[1]);
            var callers = Sorted(upper.In.Where(lower.In.Contains), (a, b) => a.Index - b.Index);
            if (callers.Count != 2) continue;
            var (left, right) = (callers[0], callers[1]);
            List<RankNode> middle = [.. left.In, left, right, .. right.In, sink];
            if (middle.Count + 2 != graph.Nodes.Count || middle.Append(upper).Append(lower).Distinct().Count() != graph.Nodes.Count) continue;
            // Splitting the two inputs around the handlers would enclose the
            // handlers in their clients' frame. Alternate callers and services
            // instead, leaving only the closing link to go around the store.
            if (left.In.Count == 1 && right.In.Count == 1 && left.In[0].Frame is { } frame && frame == right.In[0].Frame && frame != left.Frame)
                return [[Place(left.In[0], 0), Place(right.In[0], 2)], [Place(left, 0), Place(upper, 1), Place(right, 2), Place(lower, 3)], [Place(sink, 2)]];
            var x = middle.IndexOf(right);
            return [[Place(upper, x)], [.. middle.Select((n, i) => Place(n, i))], [Place(lower, x)]];
        }
        return null;
    }

    // A standalone sink used by both the entry and service bands can sit
    // beside the callers. Otherwise the direct write cuts through the entire
    // service frame. Keep the two writers on that flank and their peers nearby.
    public static List<List<RankCell>>? SharedSinkRanks(RankGraph graph, int cols)
    {
        var groups = graph.Groups;
        if (graph.Nested || groups.Count < 3 || groups.Any(row => row[0].Frame is null || row.Count > cols)) return null;
        var (callers, services, rest) = (groups[0], groups[1], groups.Skip(2).ToList());
        if (callers.Count >= cols) return null;
        var single = rest.Find(row => row.Count == 1 && row[0].Sink && row[0].In.Any(callers.Contains) && row[0].In.Any(services.Contains)
            && row[0].In.All(n => callers.Contains(n) || services.Contains(n)));
        if (single is null) return null;
        var writers = single[0].In;
        int Priority(RankNode n) => writers.Contains(n) ? 2 : writers.Any(w => w.Frame == n.Frame && (n.In.Contains(w) || n.Out.Contains(w))) ? 1 : 0;
        double ByWriter(RankNode a, RankNode b) => Priority(a) - Priority(b);
        List<List<RankNode>> rows = [[.. Sorted(callers, ByWriter), .. single], Sorted(services, ByWriter), .. rest.Where(group => group != single)];
        var columns = new Dictionary<RankNode, double>();
        // Start each downstream band in the order of the services feeding it.
        double Parent(RankNode n) => Js.MinOf(n.In.Select(p => columns.TryGetValue(p, out var x) ? x : cols), cols);
        return [.. rows.Select((row, rank) =>
        {
            var ordered = rank < 2 ? row : Sorted(row, (a, b) => Parent(a) - Parent(b));
            return ordered.Select((node, i) => Place(node, columns[node] = i + (cols - row.Count) / 2.0)).ToList();
        })];
    }

    // Mixed bands have no designated entry frame. Start with the busiest
    // outside callers and give loose sinks the spare slots beside their peers.
    static List<List<RankNode>>? MixedBands(RankGraph graph, int maxCols)
    {
        List<List<RankNode>> services = [], sinks = [];
        foreach (var group in graph.Groups)
            if (group[0].Frame is not null) (group.All(n => n.Sink) ? sinks : services).Add(Sorted(group, ByDegree));
        // A component declared first can promote its whole frame in regions().
        // Pack the smallest independent frames first regardless of that order.
        Js.Sort(sinks, (a, b) => a.Count != b.Count ? a.Count - b.Count : ByDegree(a[0], b[0]));
        if (sinks.Count < 2 || sinks[0].Count + sinks[1].Count > maxCols) return null;
        var peers = Sorted(graph.Nodes.Where(n => n.Frame is null), ByDegree);
        List<List<RankNode>> bands = [[.. peers.Where(n => !n.Sink)], .. services, .. sinks, .. peers.Where(n => n.Sink).Select(n => new List<RankNode> { n })];
        return [.. bands.Where(row => row.Count > 0)];
    }

    // Independent sibling frames can share a tier. Give a branching frame
    // only as many rows as it needs, then let the usual exchange pass align
    // the dependencies with their callers.
    public static List<List<RankCell>>? PackedFrameRanks(RankGraph graph, int maxCols, bool clearSpans = false)
    {
        if (graph.Nested || graph.Groups.Count < 2 || graph.Groups.Any(group => group.Count == 0)) return null;
        var mixed = graph.Groups.Any(group => group[0].Frame is null);
        var bands = mixed ? MixedBands(graph, maxCols) : [.. graph.Groups.Select(group => Sorted(group, ByDegree))];
        if (bands is null) return null;
        var groups = new List<List<RankNode>>();
        foreach (var group in bands)
        {
            if (groups.LastOrDefault() is { } previous && previous.Count + group.Count <= maxCols
                && (!mixed || (previous.All(n => n.Sink) && group.All(n => n.Sink)))
                && !group.Any(n => n.In.Concat(n.Out).Any(previous.Contains))) previous.AddRange(group);
            else groups.Add([.. group]);
        }
        if (groups.Count == bands.Count) return null;
        // Drop spare columns only when every band keeps its minimum row count.
        var cols = groups.Max(group => CeilDiv(group.Count, CeilDiv(group.Count, maxCols)));
        // Keep the callers of a shared terminal tier close to it. Skipping a
        // service row forces their transfers through another branch's fan-out.
        var siblings = groups.Where(group => group.Any(n => n.Frame != group[0].Frame)).ToList();
        var packedSinks = siblings.Where(group => group.All(n => n.Sink)).SelectMany(group => group).ToHashSet();
        bool Eligible()
        {
            // Each merged group fits one row. A frame cannot surround a sibling.
            foreach (var group in siblings)
            {
                var row = Sorted(group, (a, b) => a.X - b.X);
                var runs = row.Where((n, i) => n.Frame is not null && (i == 0 || n.Frame != row[i - 1].Frame)).ToList();
                if (runs.Select(n => n.Frame).Distinct().Count() != runs.Count) return false;
            }
            return true;
        }
        var nodes = mixed ? groups.SelectMany(group => group).ToList() : graph.Nodes;
        return CompactRanks(graph with { Nodes = nodes, Groups = groups, PackedSinks = packedSinks }, cols, 0, 2, 0,
            new RankOptions { Eligible = Eligible, ClearSpans = clearSpans || mixed });
    }

    // Contract disjoint frames and cancel traffic in opposite directions
    // before sorting. A busy dispatcher can have more outgoing links than
    // its caller. Only incoming links from *remaining* frames block a rank.
    static List<List<RankNode>> OrderedFrames(RankGraph graph, Func<RankNode, RankNode, double>? tie = null)
    {
        var pending = graph.Groups.Where(row => row[0].Frame is not null).ToList();
        if (pending.Count > LandscapeRows) return [];
        var incoming = pending.ToDictionary(row => row[0].Frame!, _ => new Dictionary<JsonObject, int>());
        void Add(JsonObject? from, JsonObject? to, int weight)
        {
            if (from is null || to is null || from == to) return;
            incoming[to][from] = incoming[to].GetValueOrDefault(from) + weight;
            incoming[from][to] = incoming[from].GetValueOrDefault(to) - weight;
        }
        foreach (var link in graph.Links) Add(link.A.Frame, link.B.Frame, link.Direction);
        foreach (var n in graph.Nodes)
        {
            if (n.Frame is not null) continue;
            foreach (var a in n.In) foreach (var b in n.Out) Add(a.Frame, b.Frame, 1);
        }
        var rows = new List<List<RankNode>>();
        static int Inputs(List<RankNode> row) => row.Sum(n => n.ExternalInputs);
        // Among equally busy peers, start with the side branches and work
        // toward the main path. Keep callers of a common gateway together.
        var highlighted = graph.Main.SelectMany(e => new[] { e.A, e.B }).ToHashSet();
        int Proximity(RankNode n) => (highlighted.Contains(n) ? 1 : 0) + (n.Out.Any(highlighted.Contains) ? 1 : 0);
        while (pending.Count > 0)
        {
            // Keep a shared sink near its callers when two bands become ready
            // together. Break a cycle at the least costly return.
            var weights = pending.ToDictionary(row => row, row => pending.Sum(other => Math.Max(0, incoming[row[0].Frame!].GetValueOrDefault(other[0].Frame!))));
            Js.Sort(pending, (a, b) => weights[a] != weights[b] ? weights[a] - weights[b]
                : Inputs(b) != Inputs(a) ? Inputs(b) - Inputs(a) : a[0].Index - b[0].Index);
            rows.Add(Sorted(pending[0], (a, b) =>
                ByExternalInputs(a, b, Proximity(a) != Proximity(b) ? Proximity(a) - Proximity(b) : tie?.Invoke(a, b) ?? 0)));
            pending.RemoveAt(0);
        }
        return rows;
    }

    static double ByIndex(RankNode a, RankNode b) => a.Index - b.Index;

    // When all traffic between frames goes through one service, put its
    // busiest request/reply peers on opposite faces. Stacking those frames
    // makes their return paths compete for the same outside track.
    public static List<List<RankCell>>? HubFrameRanks(RankGraph graph)
    {
        if (graph.Nested || graph.Groups.Any(row => row[0].Frame is null)) return null;
        // Seed each band with the least dependent cards first, independent of
        // the order in which the components were declared.
        var groups = graph.Groups.Select(row => Sorted(row, (a, b) => ByExternalInputs(b, a))).ToList();
        var traffic = graph.Links.Where(link => link.A.Frame != link.B.Frame).ToList();
        var hub = groups.Find(row => traffic.All(link => link.A.Frame == row[0].Frame || link.B.Frame == row[0].Frame));
        if (hub is null) return null;
        int Replies(List<RankNode> row) => traffic.Count(link => link.Reciprocal && (link.A.Frame == row[0].Frame || link.B.Frame == row[0].Frame));
        var peers = Sorted(groups.Where(row => row != hub), (a, b) => Replies(b) - Replies(a));
        if (peers.Count < 2 || Replies(peers[1]) == 0) return null;
        var (left, right, others) = (peers[0], peers[1], peers.Skip(2).ToList());
        var middle = EntryLanes[1..^1];
        var height = Math.Max(Math.Max(left.Count, right.Count), CeilDiv(hub.Count, middle.Length));
        var top = others.Count;
        if (height + top > LandscapeRows || others.Any(row => row.Count > EntryLanes.Length)) return null;
        List<List<RankNode>> bands = [.. FrameBands(others, EntryLanes, 0), Cells(hub, middle, height, top), Cells(left, [0], height, top),
            Cells(right, [EntryLanes[^1]], height, top)];
        return ExchangeRanks(WithEntry(graph, PrimaryEntry(graph)), bands, EntryLanes.Length, 1, 0, new RankOptions { Anchor = true });
    }

    // A full service row has no spare cell for its upstream path. Reserve
    // the approach first and let the smaller downstream frames share rows
    // with their relays, keeping their enclosures disjoint.
    public static List<List<RankCell>>? ApproachRanks(RankGraph graph)
    {
        var start = PrimaryEntry(graph);
        if (start is not { Source: true } || start.Frame is not null || graph.Nested) return null;
        var path = MainChain(start, graph.Main);
        var depth = path.FindIndex(n => n.Frame is not null);
        var cols = EntryLanes.Length;
        if (depth < 1 || depth > cols) return null;
        var frames = OrderedFrames(graph);
        if (frames.Count == 0 || frames[0].Count != cols || !frames[0].Contains(path[depth])) return null;
        var entry = path[..depth];
        List<RankNode> tail = [.. frames.Skip(1).SelectMany(row => row),
            .. Sorted(graph.Nodes.Where(n => n.Frame is null && !entry.Contains(n)), ByExternalInputs)];
        var height = CeilDiv(tail.Count, cols);
        if (height == 0 || height + 2 > LandscapeRows) return null;
        Cells(entry, EntryLanes, 1, 0);
        return ExchangeRanks(WithEntry(graph, start), [Cells(frames[0], EntryLanes, 1, 1), Cells(tail, EntryLanes, height, 2)], cols, 0.5, 2,
            new RankOptions { Anchor = true, EntryRow = true, Eligible = SeparateFrames(tail) });
    }

    // Use one row per frame and exchange loose cards in the spare columns.
    // A relay between frames gets a row between its callers and consumers.
    public static List<List<RankCell>>? FlowFrameRanks(RankGraph graph, int cols, bool relaxed = false)
    {
        var frames = OrderedFrames(graph);
        if (frames.Count < 3 || frames.Any(row => row.Count > cols)) return null;
        var loose = Sorted(graph.Nodes.Where(n => n.Frame is null), ByExternalInputs);
        var lanes = Lanes(cols);
        int? FrameIndex(RankNode n) => n.Frame is null ? null : frames.FindIndex(row => row[0].Frame == n.Frame) is >= 0 and var i ? i : null;
        var destinations = new List<int>();
        foreach (var n in loose)
        {
            // A relay can reply to a caller and forward to another card in the same frame.
            var firstCaller = Js.MinOf(n.In.Select(p => FrameIndex(p) ?? double.PositiveInfinity));
            var down = n.Out.Where(p => !n.In.Contains(p)).Select(FrameIndex).Where(i => i is not null && i > firstCaller).ToList();
            if (down.Count > 0) destinations.Add(down.Min()!.Value);
        }
        var relayRows = destinations.ToHashSet();
        var sharedRow = relayRows.Count < destinations.Count;
        if (relaxed && !sharedRow) return null;
        List<List<RankNode>> bands = [];
        List<RankNode> free = [];
        var y = 0;
        double[]? previous = null;
        for (var i = 0; i < frames.Count; i++)
        {
            var row = frames[i];
            if (i > 0 && relayRows.Contains(i)) free.AddRange(Cells([], lanes, 1, y++));
            // When two sibling sink frames need interleaved inputs, the later
            // frame can take the outside lanes left open by the centered one.
            // When a band widens by a column, grow to the right of its callers.
            var offset = (cols - row.Count) / 2.0;
            var start = (int)(i > 0 && frames[i - 1].Count < row.Count ? Math.Ceiling(offset) : Math.Floor(offset));
            var sink = row.All(n => n.Sink);
            double[] inside = sink && previous is not null && previous.Length + row.Count == cols
                ? [.. lanes.Where(x => !previous.Contains(x))] : [.. lanes.Skip(start).Take(row.Count)];
            double[] outside = [.. lanes.Where(x => !inside.Contains(x))];
            bands.Add(Cells(row, inside, 1, y));
            free.AddRange(Cells([], outside, 1, y++));
            previous = sink ? inside : null;
        }
        if (free.Count < loose.Count || y > LandscapeRows) return null;
        if (loose.Count > 0) bands.Add(Fill(loose, free));
        // When relays share a tier, a bypass around a sibling can cut
        // through both dispatch lanes before they reach the worker.
        // If that search cannot route, try a different exchange order
        // and let the router decide which spans can take a detour.
        return ExchangeRanks(WithEntry(graph, graph.Entries.FirstOrDefault()), bands, cols, 0.5, relaxed ? 2 : 0,
            new RankOptions { Anchor = true, ClearSpans = sharedRow && !relaxed });
    }

    // A fork reaching different frames can end up behind its caller when
    // the sinks share columns. Open one more lane on the forward side of
    // the caller, carrying the separation down through the receiving tiers.
    public static List<List<RankCell>>? ForwardForkRanks(RankGraph graph, List<List<RankCell>> rows)
    {
        foreach (var e in graph.Main)
        {
            var (a, b) = (e.A, e.B);
            if (a.Frame is null || a.Frame != b.Frame) continue;
            if (b.Out.Select(n => n.Frame).Where(f => f is not null && f != b.Frame).Distinct().Count() < 2) continue;
            var tier = rows.FindIndex(row => row.Any(n => n.Id == a.Id));
            var x = rows[tier].Find(n => n.Id == a.Id)!.X;
            if (!rows[tier].Any(n => n.Id == b.Id && n.X < x)) continue;
            return [.. rows.Select((row, i) => i < tier ? row : Sorted(row.Select(n =>
                n.Id == b.Id ? n.At(x + 1) : n.Id != a.Id && n.X >= x ? n.At(n.X + 1) : n), (u, v) => u.X - v.X))];
        }
        return null;
    }

    // With an independent service band, the callers and the consumers can
    // face opposite sides of the same frame. Keep the longest uninterrupted
    // entry chain on the left, stopping at the first fork, merge or frame.
    public static List<List<RankCell>>? ThroughFrameRanks(RankGraph graph)
    {
        var (nodes, main) = (graph.Nodes, graph.Main);
        var frame = nodes.Where(n => n.Frame is not null).ToList();
        var height = frame.Count;
        if (height < 2 || height > LandscapeRows || frame.Any(n => n.Out.Any(p => p.Frame is not null))) return null;
        var sinks = nodes.Where(n => n.Sink && n.Frame is null && n.In.All(p => p.Frame is not null)).ToList();
        if (sinks.Count == 0 || sinks.Count > height) return null;
        var paths = graph.Entries.Where(n => n.Frame is null).Select(start =>
        {
            var path = MainChain(start, main).Take(height).ToList();
            var stop = path.FindIndex(n => n.Frame is not null || main.Any(e => e.B == n && (path[0] == n || e.A != path[path.IndexOf(n) - 1])));
            return stop < 0 ? path : path[..stop];
        });
        var entry = Sorted(paths, (a, b) => b.Count - a.Count).FirstOrDefault();
        if (entry is null || entry.Count < 2) return null;
        var peers = Sorted(nodes.Where(n => n.Frame is null && !entry.Contains(n) && !sinks.Contains(n)), ByExternalInputs);
        static bool AdjacentToFrame(RankNode n) => n.In.Concat(n.Out).Any(p => p.Frame is not null);
        List<RankNode> near = [.. peers.Where(AdjacentToFrame)], far = [.. peers.Where(n => !AdjacentToFrame(n))];
        if (near.Count == 0 || near.Count > height || far.Count > height) return null;
        // Start at the entry's attachment, then keep services that share
        // a caller or handler together. A common sink is on the far side.
        var line = new List<RankNode>();
        List<RankNode> adjacent = [entry[0]];
        List<RankNode> Neighbors(RankNode n) => [.. n.In.Concat(n.Out).Where(p => !sinks.Contains(p))];
        int Affinity(RankNode n) => Neighbors(n).Count(adjacent.Contains);
        while (frame.Count > 0)
        {
            Js.Sort(frame, (a, b) => Affinity(b) - Affinity(a));
            line.Add(frame[0]);
            frame.RemoveAt(0);
            adjacent = Neighbors(line[^1]);
        }
        var cols = far.Count > 0 ? 5 : 4;
        Cells(entry, [0], entry.Count, 0);
        Cells(line, [cols - 2], height, 0);
        List<List<RankNode>> bands = [Cells(near, [cols - 3], height, 0)];
        if (far.Count > 0) bands.Add(Cells(far, [1], height, 0));
        bands.Add(Cells(sinks, [cols - 1], height, 0));
        return ExchangeRanks(graph with { Nodes = [.. entry, .. peers, .. line, .. sinks] }, bands, cols, 0.25, 0, new RankOptions { Anchor = true, EntryRow = true });
    }

    // When even two side columns would overflow, put the independent
    // services along one edge. Use the spare end of the row for their
    // busiest writers and let the remaining callers fill the whole grid.
    public static List<List<RankCell>>? ServiceRowRanks(RankGraph graph, int cols)
    {
        var nodes = graph.Nodes;
        var frame = nodes.Where(n => n.Frame is not null).ToList();
        var loose = Sorted(nodes.Where(n => n.Frame is null), ByDegree);
        var height = CeilDiv(nodes.Count, cols);
        if (loose.Count <= 2 * LandscapeRows || height > LandscapeRows
            || frame.Count < 2 || frame.Count > cols || frame.Any(n => n.Out.Any(p => p.Frame is not null))) return null;
        static int Calls(RankNode n) => n.Out.Count(p => p.Frame is not null);
        var writers = Sorted(loose.Where(n => Calls(n) > 0), (a, b) => Calls(b) - Calls(a)).Take(cols - frame.Count).ToList();
        if (frame.Count + writers.Count < cols) return null;
        int Shared(RankNode n) => writers.Count(p => p.Out.Contains(n));
        Js.Sort(frame, (a, b) => Shared(a) != Shared(b) ? Shared(a) - Shared(b) : ByDegree(a, b));
        var lanes = Lanes(cols);
        var services = Cells([.. frame, .. writers], lanes, 1, height - 1).Take(frame.Count).ToList();
        var free = Cells([.. loose.Where(n => !writers.Contains(n))], lanes, height - 1, 0);
        // Feedback through the frame has no single forward direction.
        var rows = ExchangeRanks(graph, [services, free], cols, 0, 0, new RankOptions { EntryRow = true })!;
        // Stagger aligned endpoints of a long return. This opens a straight
        // port past the intervening cards without circling the entire stack.
        foreach (var first in new[] { true, false })
        {
            var (source, target) = first ? (rows[^1][0], rows[0][0]) : (rows[^1][^1], rows[0][^1]);
            if (source.Frame is null || source.X != target.X) continue;
            if (!graph.Directed.Any(e => e.A.Id == source.Id && e.B.Id == target.Id)) continue;
            if (!rows.Skip(1).SkipLast(1).Any(row => row.Any(n => n.X == source.X))) continue;
            source.X += first ? -0.5 : 0.5;
            target.X = source.X;
        }
        return rows;
    }

    // A long entry path ending in a fan can turn at the end of each row.
    // Keep successive steps adjacent and each terminal frame in one run.
    public static List<List<RankCell>>? FoldedPathRanks(RankGraph graph, int cols)
    {
        var path = graph.Nodes.Where(n => n.Source).ToList();
        if (cols < 2 || path.Count != 1 || path[0].Frame is not null) return null;
        while (path[^1].Out.Count == 1)
        {
            var next = path[^1].Out[0];
            if (next.Frame is not null || next.In.Count != 1) break;
            path.Add(next);
        }
        var leaves = path[^1].Out;
        if (path.Count <= LandscapeRows || path.Count + leaves.Count != graph.Nodes.Count || leaves.Count > cols || !leaves.All(n => n.Sink)) return null;
        var rows = new List<List<RankCell>>();
        for (var start = 0; start < path.Count; start += cols)
        {
            var row = path.Skip(start).Take(cols).ToList();
            var back = rows.Count % 2 != 0;
            if (back) row.Reverse();
            rows.Add([.. row.Select((n, i) => Place(n, i + (back ? cols - row.Count : 0)))]);
        }
        if (leaves.Count > 0)
        {
            var ordered = Sorted(leaves, ByDegree);
            var row = ordered.Select(n => n.Frame).Distinct().SelectMany(frame => ordered.Where(n => n.Frame == frame)).ToList();
            rows.Add([.. row.Select((n, i) => Place(n, i + (cols - row.Count) / 2.0))]);
        }
        return rows;
    }

    // A highlighted path may start at the gateway shared by several clients.
    // Reserve the leading cells for their source frame, including clients
    // that receive updates, and leave the rest of the row open for returns.
    public static List<List<RankCell>>? SourceFrameRanks(RankGraph graph, int cols)
    {
        var nodes = graph.Nodes;
        var sources = nodes.Where(n => n.Source).ToList();
        var frame = sources.Find(n => n.Frame is not null)?.Frame;
        if (frame is null || sources.Any(n => n.Frame is not null && n.Frame != frame) || nodes.Count > cols * LandscapeRows) return null;
        var row = nodes.Where(n => n.Frame == frame).ToList();
        if (row.Count < 2 || row.Count + sources.Count(n => n.Frame is null) > cols
            || !row[0].Out.Any(p => p.Frame is null && row.All(n => n.Out.Contains(p)))) return null;
        var rest = Sorted(nodes.Where(n => n.Frame != frame), ByDegree);
        var free = Cells([.. row, .. rest], Lanes(cols), CeilDiv(nodes.Count, cols), 0).Skip(row.Count).ToList();
        // Allow independent sources to exchange columns beside the clients.
        // A return may climb back to its caller, but the main path reads down.
        var forward = graph.Main.Where(e => e.B.Frame != frame && !e.B.Out.Contains(e.A)).ToList();
        return ExchangeRanks(graph, [free], cols, 1, 0, new RankOptions
        {
            Anchor = true, EntryRow = true, Eligible = () => sources.All(n => n.Y == 0) && forward.All(e => e.A.Y <= e.B.Y),
        });
    }

    // A relay outside a frame connects two members. Putting it on the
    // caller side and a private leaf of its writer on the opposite side
    // interleaves the two bypasses. Give the leaf the near side instead.
    static FrameEntry? FlankingEntry(RankGraph graph, List<RankNode> frame)
    {
        var entries = graph.Entries;
        var outside = graph.Nodes.Where(n => n.Frame is null).ToList();
        var writers = outside.Where(n => !entries.Contains(n) && n.In.Count == 1 && n.In[0].Frame is not null
            && n.Out.Count == 1 && n.Out[0].Frame is not null && n.Out[0] != n.In[0]).Select(n => n.In[0]).ToHashSet();
        var leaves = outside.Where(n => n.Sink && n.In.Count == 1 && writers.Contains(n.In[0])).ToList();
        if (leaves.Count == 0) return null;
        var left = outside.Where(n => n.Source || entries.Contains(n) || leaves.Contains(n)).ToList();
        return new FrameEntry { Flanks = [left, frame, [.. outside.Where(n => !left.Contains(n))]] };
    }

    // Only reserve a leading tier when the sources identify an unambiguous
    // entrance. The highlighted path can start just *after* a client frame.
    static FrameEntry? FrameEntryOf(RankGraph graph)
    {
        var (nodes, entries, main) = (graph.Nodes, graph.Entries, graph.Main);
        if (graph.Nested || nodes.Count > WideEntryLanes.Length * LandscapeRows) return null;
        var frames = graph.Groups.Where(row => row[0].Frame is not null).ToList();
        if (frames.Count == 1) return FlankingEntry(graph, frames[0]);
        var sources = nodes.Where(n => n.Source).ToList();
        if (sources.Count == 0 && entries.Count == 1 && CallerGroupOf(graph) is { Reply: not null } group && group.Owner.Count < EntryLanes.Length)
            return new FrameEntry { Start = group.Start, Subscribers = group };
        if (sources.Count == 1 && entries.Contains(sources[0]))
        {
            var only = sources[0];
            var chain = MainChain(only, main);
            var privateFans = frames.Where(row => row.All(n => n.Sink && n.In.Count == 1 && n.In[0] == row[0].In[0])).ToList();
            // An earlier fork can hide the writer from a forward walk. Trace
            // the unique highlighted approach backwards from a common fan.
            var column = Sorted(privateFans.Where(row => row.Count <= LandscapeRows), (a, b) => b.Count - a.Count).FirstOrDefault();
            if (column?[0].In[0] is { } writerOfAll && !chain.Contains(writerOfAll) && frames.All(row => row.All(n => n.Sink && n.In.Contains(writerOfAll))))
            {
                var approach = MainChain(writerOfAll, [.. main.Select(e => new RankEdge(e.B, e.A, true))]);
                approach.Reverse();
                if (approach[0] == only) return new FrameEntry { Start = only, Path = approach, Side = column };
            }
            // A shared terminal store can already sit beside its writer. When
            // the store feeds an earlier stage, reserve a row for the private
            // leaves so that the return can take the opposite side of the hub.
            var terminal = privateFans.Find(row => row.Count >= 3 && row.Count <= EntryLanes.Length && chain.Contains(row[0].In[0]));
            if (terminal is not null)
            {
                var writer = terminal[0].In[0];
                var returns = main.Where(e => e.A == writer && Reachable(e.B, graph.Directed).Contains(writer) && !Reachable(e.B, main).Contains(writer)).ToList();
                if (returns.Count > 0) return new FrameEntry { Start = only, Terminal = terminal, Returns = returns };
            }
        }
        if (sources.Count < 2) return null;
        var clients = frames.Find(row => row.Count == sources.Count && row.All(n => n.Source));
        if (clients is not null && entries.Find(n => n.Frame is null && clients.All(p => p.Out.Contains(n))) is { } shared)
            return new FrameEntry { Clients = clients, Gateway = shared };
        var roots = entries.Where(n => n.Source).ToList();
        if (roots.Count != 1) return null;
        var start = roots[0];
        // Single inputs can use spare grid cells even when an independent
        // source frame also qualifies for contiguous lanes beside the entry.
        var singleInput = sources.Any(n => n != start && (n.Frame is null || WrapCount(n.Frame) == 1));
        if (start.Frame is not null && nodes.All(n => n.Frame is not null || n.Source || n.Sink))
        {
            var inputs = frames.Where(row => !row.Contains(start) && row.All(n => n.Source && n.Out.All(p => p.Frame != start.Frame))).ToList();
            if (inputs.Any(row => row.Count > 1)) return new FrameEntry { Start = start, Inputs = inputs, SingleInput = singleInput };
        }
        if (!singleInput) return null;
        if (start.Frame is not null) return new FrameEntry { Start = start };
        var path = MainChain(start, main);
        var firstFrame = path.FindIndex(n => n.Frame is not null);
        // Two loose inputs can use adjacent faces of the same gateway. Follow
        // the local pipeline even when the highlighted path leaves and rejoins it.
        if (firstFrame == 1 && sources.Count == 2)
        {
            var gateway = path[1];
            var peer = sources.Find(n => n != start)!;
            var cols = WideEntryLanes.Length;
            if (peer.Frame is not null || !peer.Out.Contains(gateway) || nodes.Count > cols * PipelineRows
                || WrapCount(gateway.Frame!) >= cols || frames.Any(row => row.Count > cols)) return null;
            var pipeline = MainChain(gateway, [.. graph.Directed.Where(e => e.B.Frame == gateway.Frame)]);
            if (pipeline.Count > 1 && pipeline.Count == WrapCount(gateway.Frame!)) return new FrameEntry { Start = start, Pipeline = pipeline, Peer = peer };
        }
        // Single-card boundaries can use the same outside lanes as loose
        // callers, leaving a rectangular block for the gateway's service.
        var inlet = firstFrame == 2 && WrapCount(path[firstFrame].Frame!) > 1 && frames.All(row => row.Count == 1 || row.Contains(path[firstFrame]))
            ? new RankGateway(start, path[1], InlineSingles: true) : null;
        if (firstFrame >= 0) path = path[..firstFrame];
        if (path.Count < 2) return null;
        var fan = path[^1];
        var terminals = frames.Where(row => row.All(n => n.Sink && n.In.Contains(fan))).ToList();
        var side = terminals.Count > 1 ? Sorted(terminals, (a, b) => b.Count - a.Count)[0] : null;
        return inlet is not null || side is not null ? new FrameEntry { Start = start, Inlet = inlet, Path = path, Side = side } : null;
    }

    // Bottom-align independent inputs with the last row of the entry
    // frame. Their links can then enter the next tier without spanning
    // the height of the entire entry. Loose sinks share the final tier.
    static List<List<RankCell>>? ParallelInputRanks(RankGraph graph, RankNode start, List<List<RankNode>> inputs, RankOptions fixedOptions)
    {
        var peers = inputs.SelectMany(row => row).ToList();
        var frames = OrderedFrames(graph, ByIndex).Where(row => !peers.Contains(row[0])).ToList();
        if (frames.Count < 2 || !frames[0].Contains(start)) return null;
        var entry = frames[0];
        frames.RemoveAt(0);
        foreach (var n in graph.Nodes) if (n.Frame is null) (n.Sink ? frames[^1] : peers).Add(n);
        var lanes = new[] { EntryLanes, WideEntryLanes }.FirstOrDefault(row =>
            entry.Count <= (row.Length - peers.Count) * (LandscapeRows - frames.Count) && frames.All(group => group.Count <= row.Length));
        if (lanes is null) return null;
        var lead = lanes[..^peers.Count];
        var height = CeilDiv(entry.Count, lead.Length);
        List<List<RankNode>> bands = [Cells(entry, lead, height, 0), Cells(peers, lanes[lead.Length..], 1, height - 1),
            .. frames.Select((row, i) => Cells(row, lanes, 1, height + i))];
        return ExchangeRanks(WithEntry(graph, start), bands, lanes.Length, 1, 0, new RankOptions
        {
            EntryRow = true, Eligible = () => start.X == 0 && start.Y == 0 && fixedOptions.Eligible!(),
        });
    }

    // Use the open ends of the first and last frames for independent
    // inputs and sinks. A hub with three internal neighbors cannot face
    // them all on one row. Give it a spare tier, keeping the left lane
    // clear for links that bypass the frame.
    static List<List<RankNode>>? InputBands(RankGraph graph, RankNode start, double[] lanes)
    {
        var frames = OrderedFrames(graph, ByIndex);
        if (frames.Count == 0 || !frames[0].Contains(start)) return null;
        // With no loose inputs competing for space, seed the first row in
        // entry order. A fork can then put its main continuation beside it.
        if (graph.Nodes.All(n => n.Frame is not null)) Js.Sort(frames[0], ByIndex);
        var branch = frames.Count < LandscapeRows ? frames.Skip(1).FirstOrDefault(row => row.Any(n =>
            n.In.Concat(n.Out).Where(p => p.Frame == n.Frame).Distinct().Count() > 2)) : null;
        foreach (var n in graph.Nodes) if (n.Frame is null) (n.Sink ? frames[^1] : frames[0]).Add(n);
        if (frames.Any(row => row.Count > (row == branch ? 2 * (lanes.Length - 1) : lanes.Length))) return null;
        var y = 0;
        var bands = new List<List<RankNode>>();
        foreach (var row in frames)
        {
            var height = row == branch ? 2 : 1;
            bands.Add(Cells(row, row == branch ? lanes[1..] : lanes, height, y));
            y += height;
        }
        return bands;
    }

    static List<List<RankCell>>? GatewayBlockRanks(RankGraph graph, RankNode start, RankGateway inlet, RankOptions fixedOptions)
    {
        var bands = GatewayBands(graph, EntryLanes, inlet);
        if (bands.Any(band => band.Any(n => n.Y >= LandscapeRows))) return null;
        var ranks = ExchangeRanks(WithEntry(graph, start), bands, EntryLanes.Length, 1, 0, fixedOptions);
        // Center shorter runs under the service header. This leaves space
        // on both flanks for links that skip the intervening tier.
        foreach (var row in ranks ?? [])
        {
            if (!row.All(n => n.Frame == row[0].Frame) || row[0].Frame is not { } frame || WrapCount(frame) <= 1) continue;
            var shift = (EntryLanes.Length - row[0].X - row[^1].X) / 2;
            foreach (var n in row) n.X += shift;
        }
        return ranks;
    }

    static List<List<RankCell>>? TerminalRowRanks(RankGraph graph, RankNode start, List<RankNode> terminal, RankOptions fixedOptions)
    {
        var hub = terminal[0].In[0];
        var peers = graph.Nodes.Where(n => !terminal.Contains(n)).ToList();
        var cols = Math.Max(terminal.Count, CeilDiv(peers.Count, LandscapeRows - 1));
        if (cols > EntryLanes.Length) return null;
        var height = CeilDiv(peers.Count, cols);
        var lanes = EntryLanes[..cols];
        Cells(terminal, [.. lanes.Select(x => x + (cols - terminal.Count) / 2.0)], 1, height);
        var free = Cells(peers, lanes, height, 0);
        return ExchangeRanks(WithEntry(graph, start), [free], cols, 1, 0, fixedOptions with
        {
            ClearSpans = true, Eligible = () => start.Y == 0 && hub.Y == height - 1 && fixedOptions.Eligible!(),
        });
    }

    // Align subscribers above their common gateway and return. Offset
    // the service frames so their unframed sinks can take opposite sides.
    static List<List<RankCell>>? SubscriberRanks(RankGraph graph, CallerGroup group, RankOptions fixedOptions)
    {
        var (start, callers, owner, other, loose) = (group.Start, group.Callers, group.Owner, group.Other, group.Loose);
        var top = EntryLanes[^owner.Count..];
        var bottom = EntryLanes[..Math.Min(EntryLanes.Length, CeilDiv(other.Count, 2))];
        List<RankNode> free = [.. Cells([], EntryLanes[..^owner.Count], 1, 1), .. Cells([], EntryLanes[bottom.Length..], 2, 2)];
        if (other.Count > 2 * bottom.Length || loose.Count > free.Count) return null;
        List<List<RankNode>> bands = [Cells(callers, EntryLanes, 1, 0), Cells(owner, top, 1, 1), Cells(other, bottom, 2, 2), Fill(loose, free)];
        return ExchangeRanks(WithEntry(graph, start), bands, EntryLanes.Length, 0.5, 0, fixedOptions with
        {
            ClearSpans = true, Eligible = () => callers.All(n => n == start || start.X < n.X) && fixedOptions.Eligible!(),
        });
    }

    // Keep the service row intact. Use the simpler input on the left so
    // the other caller can run a parallel branch from the adjacent tier.
    static List<List<RankCell>>? PipelineRanks(RankGraph graph, FrameEntry entry, double[] lanes)
    {
        var (start, peer, pipeline) = (entry.Start!, entry.Peer!, entry.Pipeline!);
        var (left, side) = start.Out.Count <= peer.Out.Count ? (start, peer) : (peer, start);
        List<RankNode> row = [left, .. pipeline];
        foreach (var n in MainChain(row[^1], graph.Main).Skip(1))
        {
            if (n.Frame is not null || row.Count == lanes.Length) break;
            row.Add(n);
        }
        // For a return from another frame, leave room below that frame for
        // its peers. Otherwise, a fan and a store can flank the same writer.
        var rejoin = graph.Main.Any(e => e.A.Frame is not null && e.A.Frame != e.B.Frame && pipeline.Contains(e.B));
        var (tier, inputTier) = rejoin ? (0, 1) : (1, 0);
        var peers = graph.Nodes.Where(n => n != side && !row.Contains(n)).ToList();
        var free = Cells([], lanes, PipelineRows, 0).Where(cell => (cell.Y != tier || cell.X >= row.Count) && (cell.Y != inputTier || cell.X != 1)).ToList();
        Cells([side], [1], 1, inputTier);
        Cells(row, lanes, 1, tier);
        var band = Fill(peers, free);
        // A contiguous run cannot enclose a foreign card or a hollow column.
        var frames = graph.Groups.Where(group => group[0].Frame is not null && group[0].Frame != pipeline[0].Frame).ToList();
        static bool Contiguous(List<RankNode> group) => group.All(n => n.Y == group[0].Y) && group.Max(n => n.X) - group.Min(n => n.X) == group.Count - 1;
        // Leave at least one elbow open on each highlighted diagonal.
        bool Open(double x, double y) => !graph.Nodes.Any(n => n.X == x && n.Y == y);
        return ExchangeRanks(graph, [band], lanes.Length, 1, 0, new RankOptions
        {
            Anchor = true, EntryRow = true, ClearSpans = true,
            Eligible = () => frames.All(Contiguous) && graph.Main.All(e =>
                e.A.X == e.B.X || e.A.Y == e.B.Y || Open(e.A.X, e.B.Y) || Open(e.B.X, e.A.Y)),
        });
    }

    // automatic-placement.mjs#depthFirstOrder, `backward` only: the edges that return to an active ancestor.
    static HashSet<RankEdge> BackwardEdges(IEnumerable<RankNode> starts, List<RankEdge> main)
    {
        var active = new Dictionary<RankNode, bool>();
        var backward = new HashSet<RankEdge>();
        void Visit(RankNode node)   // at most 20 cards deep
        {
            active[node] = true;
            foreach (var edge in main)
            {
                if (edge.A != node) continue;
                if (active.TryGetValue(edge.B, out var open)) { if (open) backward.Add(edge); }
                else Visit(edge.B);
            }
            active[node] = false;
        }
        foreach (var start in starts) if (!active.ContainsKey(start)) Visit(start);
        return backward;
    }

    // Keep the inlet fixed while exchanging the other cards. A centered
    // frame may leave holes, but none of them can hold a foreign card.
    static List<EntryPlan> FrameEntryRanks(RankGraph graph, FrameEntry entry)
    {
        // The groups already pin the callers to the left. Let the return
        // compete with the highlighted links for the nearest row.
        if (entry.Flanks is { } flanks) return [new("flanking-columns", ColumnRanks(graph with { Groups = flanks }, EntryLanes.Length, anchor: false))];
        if (entry.Pipeline is not null) return [new("pipeline", PipelineRanks(graph, entry, WideEntryLanes), new(Pitch: 72))];
        var (nodes, main, start, side) = (graph.Nodes, graph.Main, entry.Start, entry.Side);
        var separate = SeparateFrames(nodes);
        // Follow the entrance first, then the other highlighted roots in
        // canonical flow order. Only cycle-closing edges may read backward.
        var backward = BackwardEdges([start ?? entry.Gateway!, .. graph.Entries, .. nodes], main);
        // Include writes whose cycle closes through an unhighlighted read.
        backward.UnionWith(entry.Returns ?? []);
        var forward = main.Where(edge => !backward.Contains(edge)).ToList();
        // A fan can reach both above and below its writer when the entire
        // destination column lies to its right.
        bool Eligible(List<RankNode>? column = null) => forward.All(e => column?.Contains(e.B) == true
            ? e.A.X < e.B.X : e.A.Y < e.B.Y || (e.A.Y == e.B.Y && e.A.X < e.B.X)) && separate();
        var fixedOptions = new RankOptions { Anchor = true, EntryRow = true, Eligible = () => Eligible() };
        var gutters = new EntryPlanOptions(Pitch: 78, Compact: false);
        if (entry.Terminal is { } terminal) return [new("terminal-row", TerminalRowRanks(graph, start!, terminal, fixedOptions))];
        // Keep the return above the callers and preserve the natural
        // height of both service rows when their labels fit at full width.
        if (entry.Subscribers is { } subscribers)
            return [new("subscriber-tier", SubscriberRanks(graph, subscribers, fixedOptions), new(OuterLane: true, NoAlternate: true))];
        if (entry.Clients is { } clients)
        {
            var peers = nodes.Where(n => !clients.Contains(n)).ToList();
            if (clients.Count > EntryLanes.Length || peers.Count > EntryLanes.Length * (LandscapeRows - 1)) return [];
            Cells(clients, EntryLanes, 1, 0);
            var free = Cells(peers, EntryLanes, LandscapeRows - 1, 1);
            return [new("client-tier", ExchangeRanks(graph, [free], EntryLanes.Length, 1, 0,
                fixedOptions with { Eligible = () => entry.Gateway!.Y == 1 && Eligible() }))];
        }
        var plans = new List<EntryPlan>();
        if (entry.Path is { } path)
        {
            // A gateway block and a terminal column can fit the same fan.
            // Let the showcase selector compare both after routing.
            if (entry.Inlet is { } inlet && GatewayBlockRanks(graph, start!, inlet, fixedOptions) is { } block) plans.Add(new("gateway-block", block));
            if (side is null || side.Count > LandscapeRows) return plans;
            // Turn a long chain down before its fan. The largest terminal
            // frame can face the fan along the outside column.
            var inner = EntryLanes[..^1];
            List<RankNode> order = [.. path, .. nodes.Where(n => !path.Contains(n))];
            var inside = order.Where(n => !side.Contains(n)).ToList();
            if (inside.Count > inner.Length * LandscapeRows) return plans;
            // Wrap only when the path cannot fit by moving down and right.
            // The forward check still orders each tier from left to right.
            var mustWrap = path.Count > LandscapeRows + inner.Length - 1;
            var grid = Cells(inside, inner, LandscapeRows, 0);
            // Seed the continuation down the last column beside the fan.
            if (!mustWrap)
            {
                var column = grid.Where(n => n.X == inner[^1] && n.Y > 0).ToList();
                for (var i = inner.Length; i < path.Count; i++) Swap(path[i], column[i - inner.Length]);
            }
            List<List<RankNode>> gridBands = [[.. grid.Skip(Math.Min(path.Count, inner.Length))], Cells(side, [inner.Length], side.Count, LandscapeRows - side.Count)];
            var ranks = ExchangeRanks(graph with { Nodes = order }, gridBands, inner.Length + 1, 1, 0, fixedOptions with
            {
                Eligible = () => Eligible(side) && (mustWrap || Enumerable.Range(1, path.Count - 1).All(i => path[i].X >= path[i - 1].X)),
            });
            if (ranks is not null) plans.Add(new("terminal-column", ranks, mustWrap ? null : gutters));
            return plans;
        }
        if (entry.Inputs is { } inputs)
        {
            plans.Add(new("parallel-inputs", ParallelInputRanks(graph, start!, inputs, fixedOptions), gutters));
            if (!entry.SingleInput) return plans;
        }
        var lanes = WideEntryLanes;
        var ordered = WithEntry(graph, start);
        plans.Add(new("entry-grid", CompactRanks(ordered, lanes.Length, 0, 1, 0, fixedOptions)));
        if (InputBands(ordered, start!, lanes) is { } bands)
            plans.Add(new("input-bands", ExchangeRanks(ordered, bands, lanes.Length, 2, 0, fixedOptions with { Eligible = () => start!.X == 0 && Eligible() })));
        return plans;
    }

    static CallerGroup? CallerGroupOf(RankGraph graph)
    {
        var frames = graph.Groups.Where(row => row[0].Frame is not null).ToList();
        if (frames.Count != 2) return null;
        var start = PrimaryEntry(graph);
        var gateway = start is null ? null : MainChain(start, graph.Main).ElementAtOrDefault(1);
        if (gateway is null || start!.Frame is null == gateway.Frame is null) return null;
        List<RankNode> callers = [start, .. gateway.In.Where(n => n != start && n.Frame == start.Frame && !gateway.Out.Contains(n))];
        if (callers.Count < 2 || callers.Count >= LandscapeRows) return null;
        var owner = frames.Find(row => row.Contains(start) || row.Contains(gateway))!;
        var other = frames.Find(row => row != owner)!;
        var loose = graph.Nodes.Where(n => n.Frame is null && n != gateway && !callers.Contains(n)).ToList();
        var reply = start.Frame is not null ? null : start.In.Find(n => n != gateway && owner.Contains(n) && callers.All(p => p.In.Contains(n)));
        if (start.Frame is null && (reply is null || loose.Any(n => !n.Sink))) return null;
        return new CallerGroup(start, gateway, callers, owner, other, loose, reply);
    }

    // Stack callers on the left of their common gateway. Keep the other
    // frame intact while exchanging its members independently of the callers.
    public static List<List<RankCell>>? CallerRanks(RankGraph graph, int cols)
    {
        if (CallerGroupOf(graph) is not { } group) return null;
        var (start, gateway, callers, owner, other, loose, reply) = group;
        var height = callers.Count;
        var bands = new List<List<RankNode>>();
        if (start.Frame is not null)
        {
            if (owner.Count != height) return null;
            // The gateway and downstream frame leave an L-shaped space for
            // unframed dependencies, including those shared across frames.
            var inside = Lanes(cols)[2..];
            var rows = Math.Max(height, CeilDiv(other.Count, inside.Length) + 1);
            if (rows > LandscapeRows) return null;
            List<RankNode> free = [.. Cells([], inside, 1, 0), .. Cells([], [1], rows - 1, 1), .. Cells([], [0], rows - height, height)];
            if (loose.Count > free.Count) return null;
            Cells([gateway], [1], 1, 0);
            bands.Add(Cells(Sorted(other, ByDegree), inside, rows - 1, 1));
            // Seed the open cells beside the gateway with its direct dependencies.
            Js.Sort(loose, (a, b) => b.In.Contains(gateway) != a.In.Contains(gateway) ? (b.In.Contains(gateway) ? 1 : -1) : ByDegree(a, b));
            bands.Add(Fill(loose, free));
        }
        else
        {
            // A common return needs a separate row facing the callers. Flank
            // the downstream frame with the return's sinks and the other sinks.
            var peers = owner.Where(n => n != gateway && n != reply).ToList();
            List<RankNode> left = [.. loose.Where(n => n.In.Contains(reply!))], right = [.. loose.Where(n => !n.In.Contains(reply!))];
            var rows = LandscapeRows - height;
            var inside = Lanes(cols)[1..];
            if (peers.Count > height || other.Count > rows * inside.Length || Math.Max(left.Count, right.Count) > rows) return null;
            Cells([gateway, reply!], [1], height, 0);
            bands.Add(Cells(peers, [2], height, 0));
            bands.Add(Cells(other, inside, rows, height));
            Cells(left, [0], rows, height);
            Cells(right, [cols], right.Count, LandscapeRows - right.Count);
        }
        Cells(callers, [0], height, 0);
        var ranks = ExchangeRanks(WithEntry(graph, start), bands, start.Frame is not null ? cols : cols + 1, 0, 0,
            new RankOptions { EntryRow = true, Anchor = start.Frame is null })!;
        // Offset the second caller so the return can pass it on the inside
        // and approach the first caller from below.
        if (start.Frame is null)
            foreach (var row in ranks.Take(height)) foreach (var n in row) if (n.Id != start.Id) n.X += 0.5;
        return ranks;
    }

    // Preserve a straight approach to a frame even when other inputs join
    // partway along it. A source feeding the first caller can sit above it,
    // leaving the whole second row for the request and its dependencies.
    public static List<List<RankCell>>? EntryLaneRanks(RankGraph graph, int cols)
    {
        var nodes = graph.Nodes;
        if (nodes.Count > cols * LandscapeRows) return null;
        var start = PrimaryEntry(graph);
        if (start is null || start.Frame is not null) return null;
        var chain = MainChain(start, graph.Main);
        var depth = chain.FindIndex(n => n.Frame is not null);
        if (depth < 1) return null;
        var path = start.Source ? chain[..depth] : chain;
        var peers = nodes.Where(n => !path.Contains(n)).ToList();
        var lanes = Lanes(cols);
        List<RankNode> free;
        if (start.Source)
        {
            if (depth < 3 || depth > LandscapeRows || nodes.Count > depth * cols) return null;
            // Seed the continuation beside the entry before adding side inputs.
            Js.Sort(peers, (a, b) => chain.Contains(b) != chain.Contains(a) ? (chain.Contains(b) ? 1 : -1) : ByDegree(a, b, b.ExternalInputs - a.ExternalInputs));
            Cells(path, [0], depth, 0);
            free = Cells(peers, lanes[1..], depth, 0);
        }
        else
        {
            if (path.Count > cols || peers.Count > cols || !start.In.Any(n => n.Source && n.Frame is null)) return null;
            Cells(path, lanes, 1, 1);
            free = Cells(peers, lanes, 1, 0);
        }
        return ExchangeRanks(WithEntry(graph, start), [free], cols, 0.25, 0,
            new RankOptions { Anchor = true, EntryRow = true, Eligible = SeparateFrames(nodes) });
    }

    // A highlighted chain that feeds back into its first row can turn down
    // the last column. Keep the return below the framed dependencies, so the
    // writer and its destination stay on the same side of the frame.
    public static List<List<RankCell>>? FeedbackRanks(RankGraph graph, int cols)
    {
        if (graph.Nested || cols < 2) return null;
        var next = new JsMap<RankNode, RankNode>();
        foreach (var e in graph.Directed)
        {
            if (!e.Main || e.A.Frame is not null || e.B.Frame is not null) continue;
            if (next.Has(e.A) && next.Get(e.A) != e.B) return null;
            next.Set(e.A, e.B);
        }
        if (next.Count < cols) return null;
        var targets = next.Values.ToHashSet();
        var path = next.Keys.Where(n => !targets.Contains(n)).ToList();
        if (path.Count != 1) return null;
        var closed = false;
        while (next.Get(path[^1]) is { } n)
        {
            var index = path.IndexOf(n);
            if (index >= 0)
            {
                if (index >= cols - 1 || path.Count <= cols) return null;
                closed = true;
                break;
            }
            path.Add(n);
        }
        if (path.Count <= cols || path.Count != next.Count + (closed ? 0 : 1) || !path.Any(n => n.Out.Any(p => p.Frame is not null))) return null;
        List<RankNode> row = path[..cols], tail = path[cols..^1];
        if (!row.SkipLast(1).Any(path[^1].Out.Contains)) return null;
        var peers = Sorted(graph.Nodes.Where(n => !path.Contains(n)), (a, b) => Js.LocaleCompare(a.Id!, b.Id!));
        var inside = Lanes(cols - 1);
        var height = Math.Max(tail.Count, CeilDiv(peers.Count, inside.Length));
        Cells(row, Lanes(cols), 1, 0);
        Cells(tail, [cols - 1], tail.Count, 1);
        Cells([path[^1]], [cols - 1], 1, height + 1);
        return ExchangeRanks(graph with { Nodes = [.. path, .. peers] }, [Cells(peers, inside, height, 1)], cols, 0.5, 0,
            new RankOptions { Anchor = true, EntryRow = true, Eligible = SeparateFrames(peers) });
    }

    // Rank consecutive frame bands as columns. Transpose the grid before
    // measuring so text, gutters, frame titles and ports keep their own axes.
    public static List<List<RankCell>>? ColumnRanks(RankGraph graph, int columns, bool anchor = true)
    {
        // Allow a slightly taller grid to absorb the remainder of each frame.
        int[] heights = [CeilDiv(graph.Nodes.Count, columns), CeilDiv(graph.Nodes.Count, columns - 1)];
        static int Count(IEnumerable<List<RankNode>> groups, int h) => groups.Sum(group => CeilDiv(group.Count, h));
        var height = heights.FirstOrDefault(h => Count(graph.Groups, h) <= columns);
        List<List<RankCell>>? bands;
        if (height > 0) bands = CompactRanks(graph, height, 0, 1, 0, new RankOptions { Anchor = anchor });
        else
        {
            // A lone source can sit above the callers it serves in the same
            // column. Keep them together while ranking the services by depth.
            var (head, rest) = (graph.Groups[0], graph.Groups.Skip(1).ToList());
            var source = head.FirstOrDefault();
            if (head.Count != 1 || source!.Frame is not null || !source.Source) return null;
            var callers = rest.Find(group => group.Count > 0 && group[0].Frame is not null && source.Out.All(group.Contains));
            if (callers is null) return null;
            var groups = rest.Where(group => group != callers).ToList();
            height = heights.FirstOrDefault(h => callers.Count < h && Count(groups, h) < columns);
            if (height == 0) return null;
            bands = LayeredRanks(graph with { Groups = groups }, height, 0, [source, .. source.Out, .. callers.Where(n => !source.Out.Contains(n))]);
        }
        if (bands is null) return null;
        var rows = Enumerable.Range(0, height).Select(_ => new List<RankCell>()).ToList();
        for (var x = 0; x < bands.Count; x++)
            foreach (var node in bands[x]) rows[(int)node.X].Add(new RankCell { Id = node.Id, Frame = node.Frame, X = x });
        return [.. rows.Where(row => row.Count > 0)];
    }
}
