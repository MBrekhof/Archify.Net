using System.Text.Json.Nodes;

namespace Archify.Net;

// A card in the rank graph, or an empty grid cell (`{}` upstream: no id). All searches write X and Y on the same nodes, and
// a later search can read what an earlier one left there, so an unset coordinate is NaN like `undefined` in arithmetic.
sealed class RankNode
{
    public string? Id;
    public int Index;
    public readonly List<RankNode> In = [], Out = [];
    public JsonObject? Frame;
    public bool Source, Sink;
    public int ExternalInputs;
    public double X = double.NaN, Y = double.NaN, Depth = double.NaN;
}

// One entry per pair of cards. A class: the same edge can occur twice and is told apart by reference.
sealed class RankLink(RankNode a, RankNode b)
{
    public RankNode A { get; } = a;
    public RankNode B { get; } = b;
    public int Repeated;
    public bool Reciprocal, Main;
    public int Direction;
}

// One entry per relationship.
sealed class RankEdge(RankNode a, RankNode b, bool main)
{
    public RankNode A { get; } = a;
    public RankNode B { get; } = b;
    public bool Main { get; } = main;
}

sealed record RankGraph(List<RankNode> Nodes, List<RankLink> Links, List<RankEdge> Directed, List<RankEdge> Main,
    List<RankNode> Entries, List<List<RankNode>> Groups, bool Nested, bool HasCallbacks)
{
    public HashSet<RankNode>? PackedSinks { get; init; }
}

// `{ id, x, y, frame }` of a finished rank. Some planners leave Y out; the row it stands in is its rank.
sealed class RankCell
{
    public required string Id { get; init; }
    public JsonObject? Frame { get; init; }
    public double X { get; set; }
    public double Y { get; init; } = double.NaN;
    public RankCell At(double x) => new() { Id = Id, Frame = Frame, X = x, Y = Y };
}

// `{ a, b, inlineSingles }`: a caller that reaches a service through a gateway outside its frame.
sealed record RankGateway(RankNode A, RankNode B, bool InlineSingles = false);

sealed record RankOptions
{
    public string? Side { get; init; }
    public bool Anchor { get; init; }
    public RankGateway? Entry { get; init; }
    public bool EntryRow { get; init; }
    public Func<bool>? Eligible { get; init; }
    public bool ClearSpans { get; init; }
    public bool Alternate { get; init; }
}

// What a frame entry asks of the plan that measures it. Null: the caller's default.
sealed record EntryPlanOptions(double? Pitch = null, bool? Compact = null, bool OuterLane = false, bool NoAlternate = false);
sealed record EntryPlan(string Name, List<List<RankCell>>? Ranks, EntryPlanOptions? Options = null);

// component-ranks.mjs at v3.5.0: which card stands on which tier. The planners that seed a search are in RankPlanners.cs.
static partial class ComponentRanks
{
    const int LandscapeRows = 4;
    static readonly double[] EntryLanes = [0, 1, 2, 3];
    static readonly double[] WideEntryLanes = [0, 1, 2, 3, 4];
    const int PipelineRows = 3;

    static double[] Lanes(int cols) => [.. Enumerable.Range(0, cols).Select(i => (double)i)];
    static int WrapCount(JsonObject frame) => frame.Arr("wraps")?.Count ?? 0;
    static List<T> Sorted<T>(IEnumerable<T> items, Func<T, T, double> compare)
    {
        var list = items.ToList();
        Js.Sort(list, compare);
        return list;
    }

    // Keep the layout search independent of declaration order. Start with
    // real sources. When a feedback loop reaches every source, use the
    // highlighted path to distinguish a caller from its downstream peers.
    public static (RankGraph? Graph, List<JsonObject> Connections, List<EntryPlan>? EntryPlans) LayeredGraph(
        List<JsonObject> components, List<JsonObject> boundaries, List<JsonObject> authored, bool offsets)
    {
        var main = authored.Where(edge => edge.Str("variant") == "emphasis").ToList();
        if (offsets || boundaries.Count == 0 || main.Count == 0) return (ArchitectureGraph(components, boundaries, authored), authored, null);
        (RankGraph?, List<JsonObject>, List<EntryPlan>?)? Ordered(List<JsonObject> cards, bool allowPipeline = false)
        {
            var connections = AutomaticPlacement.ConnectionPlan(cards, boundaries, authored, true).Select(p => p.Relation).ToList();
            var graph = ArchitectureGraph(cards, boundaries, connections);
            // Ordering can change which of two tied terminal frames comes first.
            var entry = graph is null ? null : FrameEntryOf(graph);
            if (entry is null || (entry.Pipeline is not null && !allowPipeline)) return (graph, connections, null);
            var entryPlans = FrameEntryRanks(graph!, entry).Where(plan => plan.Ranks is not null).ToList();
            // Only a pipeline needs to fit before its ordering can seed other layouts.
            if (entry.Pipeline is not null && entryPlans.Count == 0) return null;
            return (graph, connections, entryPlans);
        }
        if (EntryComponents(components, boundaries, authored) is { } ranked && Ordered(ranked, allowPipeline: true) is { } plan) return plan;
        var incoming = authored.Select(e => e.Str("to")).ToHashSet();
        var starts = authored.Select(e => e.Str("from")).Where(id => !incoming.Contains(id)).ToHashSet();
        if (starts.Count == 0)
            foreach (var edge in main)
                if (!main.Any(e => e.Str("to") == edge.Str("from"))) starts.Add(edge.Str("from"));
        return Ordered(Sorted(components, (a, b) =>
            (starts.Contains(b.Str("id")) ? 1 : 0) - (starts.Contains(a.Str("id")) ? 1 : 0) is var order && order != 0 ? order
                : string.CompareOrdinal(a.Str("id"), b.Str("id"))))!.Value;
    }

    // A frame occupies consecutive ranks. Unframed callers and dependencies can
    // then sit immediately above and below it, facing the services they use.
    static List<List<RankNode>> Regions(List<RankNode> nodes, AutoNode root, Dictionary<AutoNode, RankNode> leaves, List<RankNode> callers)
    {
        if (!nodes.Any(n => n.Frame is not null)) return [nodes];
        List<RankNode> above = [], below = [];
        foreach (var node in nodes)
        {
            if (node.Frame is not null) continue;
            var calls = node.Out.Count(peer => peer.Frame is not null);
            var receives = node.In.Count(peer => peer.Frame is not null);
            // Replies from several services can outnumber the highlighted request.
            var source = callers.Contains(node) || calls > receives
                || (calls == receives && node.Out.Count > 0 && (node.In.Count == 0 || node.Out[0].Index > node.Index));
            (source ? above : below).Add(node);
        }
        // Rank only siblings against one another. Direct members form one
        // sibling alongside the child subtrees, even in a deeply nested frame.
        List<List<RankNode>> Subtree(AutoNode parent)
        {
            var children = parent.Children!.Where(child => child.Children is not null).Select(Subtree).ToList();
            var direct = parent.Children!.Where(child => child.Children is null).Select(child => leaves[child]).ToList();
            if (parent != root && direct.Count > 0) children.Add([direct]);
            var ranked = children.Select(groups =>
            {
                var members = groups.SelectMany(group => group).ToHashSet();
                bool External(RankNode peer) => peer.Frame is not null && !members.Contains(peer);
                var priority = members.Sum(node => node.Out.Count(External) - node.In.Count(External));
                return (Groups: groups, Priority: priority, First: members.Contains(nodes[0]) ? 1 : 0);
            }).ToList();
            Js.Sort(ranked, (a, b) => b.First != a.First ? b.First - a.First : b.Priority != a.Priority ? b.Priority - a.Priority
                : a.Groups[0][0].Index - b.Groups[0][0].Index);
            return [.. ranked.SelectMany(child => child.Groups)];
        }
        return [.. new[] { above }.Concat(Subtree(root)).Append(below).Where(group => group.Count > 0)];
    }

    public static RankGraph? ArchitectureGraph(List<JsonObject> components, List<JsonObject> frames, List<JsonObject> connections)
    {
        var byId = new JsMap<string, AutoNode>();
        var nodeOf = new Dictionary<string, RankNode>(StringComparer.Ordinal);
        for (var index = 0; index < components.Count; index++)
        {
            var id = components[index].Str("id")!;
            byId.Set(id, new AutoNode { Index = index });
            nodeOf[id] = new RankNode { Id = id, Index = index };
        }
        if (byId.Count != components.Count) return null;
        if (AutomaticPlacement.BoundaryHierarchy(frames, byId, strict: true) is not { } root) return null;
        var leaves = byId.Entries.ToDictionary(e => e.Value, e => nodeOf[e.Key]);
        foreach (var (auto, node) in leaves) node.Frame = auto.Parent!.Frame;
        List<RankLink> links = [];
        List<RankEdge> directed = [];
        foreach (var edge in connections)
        {
            if (nodeOf.GetValueOrDefault(edge.Str("from") ?? "") is not { } a || nodeOf.GetValueOrDefault(edge.Str("to") ?? "") is not { } b || a == b) return null;
            var emphasis = edge.Str("variant") == "emphasis";
            directed.Add(new RankEdge(a, b, emphasis));
            if (!a.Out.Contains(b))
            {
                a.Out.Add(b);
                b.In.Add(a);
            }
            var weight = emphasis ? 3 : 1;
            if (links.Find(link => (link.A == a && link.B == b) || (link.A == b && link.B == a)) is { } other)
            {
                other.Repeated++;
                other.Main |= emphasis;
                other.Direction += other.A == a ? weight : -weight;
                if (other.A == b) other.Reciprocal = true;
            }
            else links.Add(new RankLink(a, b) { Main = emphasis, Direction = weight });
        }
        var nodes = components.Select(c => nodeOf[c.Str("id")!]).ToList();
        foreach (var n in nodes)
        {
            n.Source = n.In.Count == 0 && n.Out.Count > 0;
            n.Sink = n.Out.Count == 0 && n.In.Count > 0;
            n.ExternalInputs = n.In.Count(p => p.Frame != n.Frame);
        }
        var main = directed.Where(link => link.Main).ToList();
        var entries = nodes.Where(n => main.Any(e => e.A == n) && !main.Any(e => e.B == n)).ToList();
        var callers = entries.Where(n => n.Frame is null && main.Any(e => e.A == n && e.B.Frame is not null)).ToList();
        return new RankGraph(nodes, links, directed, main, entries, Regions(nodes, root, leaves, callers),
            Nested: leaves.Keys.Any(auto => auto.Parent!.Parent?.Frame is not null),
            HasCallbacks: callers.Any(n => n.In.Any(peer => peer.Frame is not null)));
    }

    static double ByDegree(RankNode a, RankNode b) => ByDegree(a, b, 0);
    static double ByDegree(RankNode a, RankNode b, double tie) =>
        b.Out.Count != a.Out.Count ? b.Out.Count - a.Out.Count : b.In.Count != a.In.Count ? b.In.Count - a.In.Count
            : tie != 0 ? tie : Js.LocaleCompare(a.Id!, b.Id!);

    static double ByExternalInputs(RankNode a, RankNode b) => ByExternalInputs(a, b, 0);
    static double ByExternalInputs(RankNode a, RankNode b, double tie) =>
        b.ExternalInputs != a.ExternalInputs ? b.ExternalInputs - a.ExternalInputs : ByDegree(a, b, tie);

    static bool InLinkBounds(RankNode a, RankNode b, RankNode p) =>
        p != a && p != b && (a.X - p.X) * (b.X - p.X) <= 0 && (a.Y - p.Y) * (b.Y - p.Y) <= 0;

    static double Turn(RankNode a, RankNode b, RankNode p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    // Compare cheap projections before doing any text layout or routing. Give
    // priority to a visible entry, forward edges and uncluttered short spans.
    // A straight shot through a third card will need at least two extra turns.
    // In a tight arrangement, anchor the first caller to the leading
    // edge and keep emphasized paths as close to straight as possible.
    static double Cost(RankGraph graph, int cols, double flow, bool anchor = false)
    {
        var (nodes, links, packedSinks) = (graph.Nodes, graph.Links, graph.PackedSinks);
        double total = 0;
        foreach (var n in nodes)
        {
            if (n.Source) total += (25 + n.Out.Count * 8) * n.Y;
            total += Math.Abs(2 * n.X + 1 - cols) * 4;
            if (n == nodes[0])
            {
                if (!n.Sink) total += (anchor ? 190 : 85) * n.Y;
                total += n.X * (anchor ? 40 : 8);
            }
        }
        for (var i = 0; i < links.Count; i++)
        {
            var link = links[i];
            var (a, b, repeated) = (link.A, link.B, link.Repeated);
            double dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
            bool sideways = IsNonZero(dx), across = IsNonZero(dy);
            var span = dx * 1.6 + dy;
            total += span * (11 + repeated * 5) + span * span * 1.5;
            if (dy > 1 && packedSinks?.Contains(b) == true) total += 85 * (dy - 1);
            if (sideways && across) total += 8;
            if (anchor && link.Main && !link.Reciprocal) total += (span - 1) * 32 + (sideways && across ? 25 : 0);
            if (repeated > 0) total += (dx + dy - 1) * 140 * repeated + (sideways && cols > 4 ? 65 : 0);
            if (repeated > 1 && across && cols <= 4) total += 240;
            if (!link.Reciprocal)
            {
                double backward = a.Y > b.Y ? 110 : a.Y == b.Y ? (a.X > b.X ? 94 : cols > 4 ? 42 : 26) : 0;
                total += backward * flow * (link.Main ? 1.6 : 1);
            }
            if (dx > 1 || dy > 1)
            {
                foreach (var p in nodes)
                {
                    if (!InLinkBounds(a, b, p)) continue;
                    var area = Math.Abs(Turn(a, b, p));
                    if (!IsNonZero(area)) total += 85;
                    else if (area < 0.4 * span) total += 17;
                }
            }
            for (var j = 0; j < i; j++)
            {
                RankNode u = links[j].A, v = links[j].B;
                if (Turn(a, b, u) * Turn(a, b, v) < 0 && Turn(u, v, a) * Turn(u, v, b) < 0) total += 170;
            }
        }
        return total;
    }

    // JS truthiness of a number.
    static bool IsNonZero(double value) => value != 0 && !double.IsNaN(value);

    static List<RankNode> Cells(IReadOnlyList<RankNode> items, IReadOnlyList<double> lanes, int height, double start)
    {
        var cells = new List<RankNode>();
        for (var i = 0; i < lanes.Count * height; i++)
        {
            var node = i < items.Count ? items[i] : new RankNode();
            node.X = lanes[i % lanes.Count];
            node.Y = start + i / lanes.Count;
            cells.Add(node);
        }
        return cells;
    }

    // `slots.map((slot, i) => Object.assign(items[i] ?? {}, slot))`
    static List<RankNode> Fill(IReadOnlyList<RankNode> items, IReadOnlyList<RankNode> slots) => [.. slots.Select((slot, i) =>
    {
        var node = i < items.Count ? items[i] : new RankNode();
        (node.X, node.Y) = (slot.X, slot.Y);
        return node;
    })];

    static List<List<RankNode>> FrameBands(IReadOnlyList<List<RankNode>> groups, IReadOnlyList<double> lanes, int extra, double start = 0) => [.. groups.Select(group =>
    {
        var count = CeilDiv(group.Count, lanes.Count);
        var dense = group.Count >= 4 && (double)group.Count / count > 0.6 * lanes.Count;
        var height = count + (dense && (group[0].Frame is not null || groups.Count == 1) ? extra : 0);
        var band = Cells(group, lanes, height, start);
        start += height;
        return band;
    })];

    static int CeilDiv(int a, int b) => (int)Math.Ceiling((double)a / b);

    // The first node carries the upper-left preference in the exchange cost.
    static RankGraph WithEntry(RankGraph graph, RankNode? entry) =>
        entry is null ? graph : graph with { Nodes = [entry, .. graph.Nodes.Where(n => n != entry)] };

    static void Swap(RankNode a, RankNode b) => (a.X, a.Y, b.X, b.Y) = (b.X, b.Y, a.X, a.Y);

    // A caller can reach a service via a gateway outside its frame. Keep
    // those two together at the upper left. The remaining outside peers
    // can trade places along the top and left edges of the framed tiers.
    static List<List<RankNode>> GatewayBands(RankGraph graph, double[] lanes, RankGateway gateway)
    {
        bool Inside(RankNode n) => n.Frame is not null && (!gateway.InlineSingles || WrapCount(n.Frame) > 1);
        var frames = graph.Groups.Where(g => Inside(g[0])).ToList();
        var bands = FrameBands(frames, lanes[1..], 0, 1);
        var free = graph.Nodes.Where(n => !Inside(n)).ToList();
        var tail = free.Skip(lanes.Length).ToList();
        var height = Math.Max((int)bands[^1][^1].Y, tail.Count);
        List<RankNode> outside = [.. Cells(free, lanes, 1, 0), .. Cells(tail, [0], height, 1)];
        var y = 0;
        foreach (var node in new[] { gateway.A, gateway.B })
        {
            Swap(node, outside.First(p => p.X == 0 && p.Y == y));
            var at = outside.IndexOf(node);
            outside.RemoveAt(at < 0 ? outside.Count - 1 : at);   // splice(-1, 1) takes the last one
            y++;
        }
        bands.Add(outside);
        return bands;
    }

    // Links are upstream's `main`/`directed` lists, or a reversed copy of one.
    static HashSet<RankNode> Reachable(RankNode start, List<RankEdge> links)
    {
        var seen = new HashSet<RankNode> { start };
        var queue = new List<RankNode> { start };
        for (var i = 0; i < queue.Count; i++)
            foreach (var link in links)
                if (link.A == queue[i] && seen.Add(link.B)) queue.Add(link.B);
        return seen;
    }

    // Parallel requests to one destination still describe a single step.
    static List<RankNode> MainChain(RankNode start, List<RankEdge> main)
    {
        List<RankNode> path = [start];
        while (true)
        {
            var next = main.Where(e => e.A == path[^1]).ToList();
            if (next.Count == 0 || next.Any(e => e.B != next[0].B) || path.Contains(next[0].B)) return path;
            path.Add(next[0].B);
        }
    }

    static RankNode? PrimaryEntry(RankGraph graph) =>
        // If two callers lead to the same chain, leave the one with extra
        // dependencies below the first so those links can continue down.
        Sorted(graph.Entries, (a, b) =>
        {
            var order = Reachable(b, graph.Main).Count - Reachable(a, graph.Main).Count;
            return order != 0 ? order : a.Out.Count - b.Out.Count;
        }).FirstOrDefault();

    // Seed the exchanges and route order from the same graph. A loose
    // input can otherwise precede the main caller just because of its ID.
    // Use visible card content only to break ties such as twin clients.
    static List<JsonObject>? EntryComponents(List<JsonObject> components, List<JsonObject> boundaries, List<JsonObject> connections)
    {
        var graph = ArchitectureGraph(components, boundaries, connections);
        if (graph is null || graph.Nested) return null;
        if (FrameEntryOf(graph) is null && (boundaries.Count < 2 || SplitPairRanks(graph) is null)) return null;
        var keys = graph.Nodes.Select(n =>
        {
            var c = components[n.Index];
            return (Outgoing: graph.Main.Count(e => e.A == n), Incoming: graph.Main.Count(e => e.B == n),
                Upstream: n.In.Sum(p => p.In.Count), Siblings: n.In.Sum(p => p.Out.Count - 1),
                FrameSize: n.Frame is null ? 0 : WrapCount(n.Frame),
                Display: Js.Stringify(new JsonArray(c["type"]?.DeepClone(), c["label"]?.DeepClone(), c["sublabel"]?.DeepClone(), c["tag"]?.DeepClone())));
        }).ToList();
        return [.. Sorted(graph.Nodes, (a, b) =>
        {
            var (u, v) = (keys[a.Index], keys[b.Index]);
            if (a.Source != b.Source) return b.Source ? 1 : -1;
            if (u.Outgoing != v.Outgoing) return v.Outgoing - u.Outgoing;
            return ByDegree(a, b, v.Incoming != u.Incoming ? v.Incoming - u.Incoming : v.Upstream != u.Upstream ? v.Upstream - u.Upstream
                : u.Siblings != v.Siblings ? u.Siblings - v.Siblings : v.FrameSize != u.FrameSize ? v.FrameSize - u.FrameSize
                : Js.LocaleCompare(u.Display, v.Display));
        }).Select(n => components[n.Index])];
    }

    // Give the leading path a straight first row. A reply into the caller
    // does not make it a downstream dependency. At a fork prefer continuing
    // through the same frame over leaving it for a worker or a store.
    static List<List<RankNode>>? EntryRowBands(RankGraph graph, double[] lanes, bool alternate)
    {
        List<RankNode> row = [graph.Entries.FirstOrDefault() ?? graph.Nodes.Find(n => n.Source) ?? graph.Nodes[0]];
        while (row.Count < lanes.Length)
        {
            var last = row[^1];
            var next = graph.Directed.Where(e => e.A == last && !row.Contains(e.B)).ToList();
            if (next.Count == 0) break;
            var main = next.Where(link => link.Main).ToList();
            var choices = main.Count == 0 ? next : main;
            if (main.Count > 0) Js.Sort(main, (u, v) => Reachable(v.B, graph.Main).Count - Reachable(u.B, graph.Main).Count);
            var preferred = choices.Find(e => e.B.Frame == last.Frame) ?? choices[0];
            var other = alternate ? main.Find(e => e.B != preferred.B) : null;
            row.Add((other ?? preferred).B);
            if (other is not null) alternate = false;
        }
        if (row.Count < 2 || alternate) return null;
        List<RankNode> ordered = [.. row, .. graph.Nodes.Where(n => !row.Contains(n))];
        return [[.. Cells(ordered, lanes, CeilDiv(graph.Nodes.Count, lanes.Length), 0).Skip(row.Count)]];
    }

    static Func<bool> SeparateFrames(List<RankNode> peers)
    {
        var byFrame = peers.Where(n => n.Frame is not null).Select(n => n.Frame!).Distinct()
            .Select(frame => (Frame: frame, Members: peers.Where(n => n.Frame == frame).ToList())).ToList();
        return () =>
        {
            var boxes = byFrame.Select(f => (f.Frame, MinX: Js.MinOf(f.Members.Select(n => n.X)), MaxX: Js.MaxOf(f.Members.Select(n => n.X)),
                MinY: Js.MinOf(f.Members.Select(n => n.Y)), MaxY: Js.MaxOf(f.Members.Select(n => n.Y)))).ToList();
            foreach (var box in boxes)
                if (peers.Any(n => n.Frame != box.Frame && n.X >= box.MinX && n.X <= box.MaxX && n.Y >= box.MinY && n.Y <= box.MaxY)) return false;
            for (var i = 0; i < boxes.Count; i++)
                for (var j = i + 1; j < boxes.Count; j++)
                {
                    var (a, b) = (boxes[i], boxes[j]);
                    if (a.MinX <= b.MaxX && b.MinX <= a.MaxX && a.MinY <= b.MaxY && b.MinY <= a.MaxY) return false;
                }
            return true;
        };
    }

    // Keep outside services beside the frame they serve. A small third frame
    // can also sit beside the other two without breaking its membership.
    static List<List<RankNode>>? SideBands(RankGraph graph, double[] lanes, int extra, bool left, string mode)
    {
        var (nodes, nested) = (graph.Nodes, graph.Nested);
        var owners = graph.Groups.Where(g => g[0].Frame is not null).ToList();
        if (owners.Count == 0) return null;
        var free = nodes.Where(n => n.Frame is null).ToList();
        List<RankNode> top, side;
        // A dependency of both callers and services needs a face on each
        // band. Keep it beside the services so the direct call can avoid them.
        if (mode == "adjacent")
        {
            if (nested || owners.Count < 3) return null;
            var callers = owners[0];
            owners.RemoveAt(0);
            var peer = owners.FindIndex(group => group.Count <= CeilDiv(nodes.Count, lanes.Length)
                && group.Any(n => n.In.Any(callers.Contains))
                && group.Any(n => n.In.Any(p => p.Frame is not null && p.Frame != n.Frame && !callers.Contains(p))));
            if (peer < 0) return null;
            top = [.. callers, .. free];
            side = owners[peer];
            owners.RemoveAt(peer);
            left = true;
        }
        else
        {
            // Leave an entry beside its destination when the alternative is a
            // full-width row with a single distant caller.
            top = mode == "inline" && free.Count > 1 ? [] : [.. free.Where(n => n.Index == 0 || (n.Source && n.Out.Count > 1))];
            side = [.. free.Where(n => !top.Contains(n))];
        }
        if (side.Count == 0 && !nested && owners.Count >= 3)
        {
            var small = Sorted(owners, (a, b) => a.Count - b.Count)[0];
            if (small.Count * 4 > nodes.Count) return null;
            owners.Remove(small);
            side.AddRange(small);
        }
        if (side.Count == 0 || top.Count > lanes.Length) return null;
        var split = side.Count >= (mode == "split" ? 4 : 6);
        double[] outside = split ? [0, lanes[^1]] : [left ? 0 : lanes[^1]];
        double[] inside = [.. lanes.Where(lane => !outside.Contains(lane))];
        var bands = new List<List<RankNode>>();
        if (top.Count > 0) bands.Add(Cells(top, lanes, 1, 0));
        var start = bands.Count;
        var y = start;
        foreach (var group in owners)
        {
            var add = group.Count >= 6 && extra > 0 ? 1 : 0;
            extra -= add;
            var height = CeilDiv(group.Count, inside.Length) + add;
            bands.Add(Cells(group, inside, height, y));
            y += height;
        }
        var sideHeight = CeilDiv(side.Count, outside.Length);
        bands.Add(Cells(side, outside, Math.Max(y - start, sideHeight), start));
        return bands;
    }

    public static List<List<RankCell>>? CompactRanks(RankGraph graph, int cols, int extra, double flow, int seed, RankOptions? options = null)
    {
        options ??= new RankOptions();
        var lanes = Lanes(cols);
        var bands = options.EntryRow ? EntryRowBands(graph, lanes, options.Alternate)
            : options.Entry is { } entry ? GatewayBands(graph, lanes, entry)
            : options.Side is { } side ? SideBands(graph, lanes, extra, seed % 2 != 0, side) : FrameBands(graph.Groups, lanes, extra);
        return bands is null ? null : ExchangeRanks(graph, bands, cols, flow, seed, options);
    }

    static List<List<RankCell>>? ExchangeRanks(RankGraph graph, List<List<RankNode>> bands, int cols, double flow, int seed, RankOptions options)
    {
        // A fixed cooling schedule permits an exchange that temporarily costs
        // more, e.g. moving a whole branch across its parent one node at a time.
        var state = (uint)(9311 + 73 * seed);
        double Random()
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return state / 4294967296.0;
        }
        var (anchor, eligible, clearSpans) = (options.Anchor, options.Eligible, options.ClearSpans);
        var steps = anchor ? 3600 : options.Side is not null || options.Entry is not null ? 4400 : 3000;
        // Constrain only the recorded minimum. Intermediate exchanges can still
        // move whole frames past one another on the original cooling schedule.
        double previous = Cost(graph, cols, flow, anchor), best = double.PositiveInfinity;
        List<RankCell>? result = null;
        void Record(double score)
        {
            if (score >= best || (eligible is not null && !eligible())) return;
            // Detouring around an intervening card can cut across its branches
            // even when the projected straight lines have no intersections.
            if (clearSpans && graph.Links.Any(link => (link.A.X == link.B.X || link.A.Y == link.B.Y)
                && graph.Nodes.Any(p => InLinkBounds(link.A, link.B, p)))) return;
            result = [.. graph.Nodes.Select(n => new RankCell { Id = n.Id!, Frame = n.Frame, X = n.X, Y = n.Y })];
            best = score;
        }
        Record(previous);
        for (var i = 0; i < steps; i++)
        {
            var band = bands[(int)(Random() * bands.Count)];
            int first = (int)(Random() * band.Count), second = (int)(Random() * band.Count);
            if (band.Count == 0) continue;
            RankNode a = band[first], b = band[second];
            if (a == b || (a.Id is null && b.Id is null)) continue;
            Swap(a, b);
            var score = Cost(graph, cols, flow, anchor);
            Record(score);
            var left = 1 - (double)i / steps;
            var temperature = 60 * (left * left);
            if (score <= previous || Random() < JsMath.Exp((previous - score) / temperature)) previous = score;
            else Swap(a, b);
        }
        if (result is null) return null;
        // Mirror layouts that settled into net right-to-left flow (preserving exact
        // planarity, frame membership, and side-lane separation without disturbing
        // the annealing basin or explicit gateway pinning).
        if (options.Entry is null && !options.EntryRow)
        {
            var byId = result.ToDictionary(n => n.Id, StringComparer.Ordinal);
            double flowX = 0;
            foreach (var link in graph.Links) flowX += (byId[link.B.Id!].X - byId[link.A.Id!].X) * link.Direction;
            // A single long return must not flip the entire highlighted path.
            double primary = 0;
            if (graph.Nodes.Any(n => n.Frame is not null)) foreach (var e in graph.Main) primary = primary + byId[e.B.Id!].X - byId[e.A.Id!].X;
            if ((IsNonZero(primary) ? primary : flowX) < 0) foreach (var n in result) n.X = cols - 1 - n.X;
        }
        return [.. result.Select(n => n.Y).Distinct().Order().Select(y => Sorted(result.Where(n => n.Y == y), (a, b) => a.X - b.X))];
    }

    // Ignore the return half of a request/reply while ranking. Start with
    // callers, admitting the earliest ready vertex in declaration order. A
    // feedback arc closes an already visited loop and cannot deepen its entry.
    static double Depths(List<RankNode> group)
    {
        List<RankNode> todo = [.. group], ordered = [];
        while (todo.Count > 0)
        {
            var best = int.MaxValue;
            var first = todo[0];
            foreach (var node in todo)
            {
                var unmet = node.In.Count(n => todo.Contains(n) && !node.Out.Contains(n));
                if (unmet < best) (best, first) = (unmet, node);
            }
            todo.Remove(first);
            first.Depth = Js.MaxOf(first.In.Where(n => ordered.Contains(n) && !first.Out.Contains(n)).Select(n => n.Depth + 1), 0);
            ordered.Add(first);
        }
        // A caller with no other work belongs next to its first consumer.
        ordered.Reverse();
        foreach (var node in ordered)
        {
            if (node.Depth != 0 || node.Index == 0) continue;
            var later = node.Out.Where(n => group.Contains(n) && n.Depth > 0).ToList();
            if (later.Count > 0) node.Depth = Math.Max(0, later.Min(n => n.Depth) - 1);
        }
        return group.Max(n => n.Depth) + 1;
    }

    public static List<List<RankCell>> LayeredRanks(RankGraph graph, int cols, int relax, List<RankNode>? entryColumn = null)
    {
        var rows = new List<List<RankNode>>();
        if (entryColumn is not null) rows.Add(entryColumn);
        foreach (var group in graph.Groups)
        {
            var depth = Depths(group);
            var min = CeilDiv(group.Count, cols);
            var count = Math.Max(min, (int)Math.Min(depth, min + relax));
            var bands = Enumerable.Range(0, count).Select(_ => new List<RankNode>()).ToList();
            foreach (var n in group)
            {
                var y = depth <= 1 ? 0 : Js.Round(n.Depth * (count - 1) / (depth - 1));
                var closest = bands.Select((band, i) => band.Count == cols ? double.PositiveInfinity : Math.Abs(i - y)).ToList();
                bands[closest.IndexOf(closest.Min())].Add(n);
            }
            for (var i = 0; i < bands.Count; i++)
            {
                var row = bands[i];
                if (row.Count == 0) continue;
                var prior = rows.LastOrDefault();
                if (i > 0 && prior is not null && relax <= 2 && row.Count + prior.Count <= Math.Min(3, cols - 1) && prior[0].Frame == row[0].Frame) prior.AddRange(row);
                else rows.Add(row);
            }
        }
        // A transposed grid needs whole row indices. Keep the outside source
        // at the end of its column so the callers' frame cannot enclose it.
        var movable = entryColumn is not null ? rows.Skip(1).ToList() : rows;
        double Inset(List<RankNode> row) => entryColumn is not null ? Math.Floor((cols - row.Count) / 2.0) : (cols - row.Count) / 2.0;
        for (var i = 0; i < rows.Count; i++)
            for (var j = 0; j < rows[i].Count; j++) (rows[i][j].X, rows[i][j].Y) = (j + Inset(rows[i]), i);
        static double Average(RankNode n, int dir)
        {
            double sum = 0;
            var count = 0;
            foreach (var p in n.In.Concat(n.Out)) if ((p.Y - n.Y) * dir > 0) { sum += p.X; count++; }
            return count == 0 ? n.X : sum / count;
        }
        foreach (var dir in new[] { -1, 1, -1 })
            foreach (var row in dir > 0 ? movable.AsEnumerable().Reverse() : movable)
            {
                Js.Sort(row, (a, b) => Average(a, dir) - Average(b, dir));
                for (var j = 0; j < row.Count; j++) row[j].X = j + Inset(row);
            }
        // Slide or exchange neighbors while keeping the rank intact.
        var best = Cost(graph, cols, 2);
        for (var pass = 0; pass < 4; pass++)
        {
            var previous = best;
            foreach (var row in movable)
                foreach (var n in row)
                {
                    foreach (var p in row)
                    {
                        if (p == n) continue;
                        (p.X, n.X) = (n.X, p.X);
                        var score = Cost(graph, cols, 2);
                        if (score < best) best = score;
                        else (p.X, n.X) = (n.X, p.X);
                    }
                    for (double x = 0; x < cols; x += entryColumn is not null ? 1 : 0.5)
                    {
                        if (x == n.X || x > cols - 1 || row.Any(p => p != n && Math.Abs(p.X - x) < 1)) continue;
                        var old = n.X;
                        n.X = x;
                        var score = Cost(graph, cols, 2);
                        if (score < best) best = score;
                        else n.X = old;
                    }
                }
            if (previous == best) break;
        }
        // The winning ranks may be measured again after other plans move these nodes.
        return [.. rows.Select(row =>
        {
            Js.Sort(row, (a, b) => a.X - b.X);
            return row.Select(n => new RankCell { Id = n.Id!, Frame = n.Frame, X = n.X }).ToList();
        })];
    }
}
