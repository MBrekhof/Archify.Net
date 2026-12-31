using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net;

// The packing tree automatic-placement.mjs builds: a component card (`{ index, width, height, pin }`) or a frame group
// (`{ members, children, edges, index, pad, topPad, titleWidth }`, the root without members). Both later get x, y and
// the groups width, height, leftInset, parallel, vertical. Unset numbers are NaN, as `undefined` arithmetic is in JS.
// The frame-attachment family reads its coordinates by name (`item[across]`), hence the indexer.
sealed class AutoNode
{
    public double Index = double.NaN;
    public double X = double.NaN, Y = double.NaN, Width = double.NaN, Height = double.NaN;
    public Pt? Pin;
    public AutoNode? Parent;
    public List<AutoNode>? Children;   // frames and the root: `item.children` is truthy
    public readonly List<AutoEdge> Edges = [];
    public JsSet<AutoNode>? Members;    // frames only
    public double Pad, TopPad = double.NaN, TitleWidth, LeftInset = double.NaN;
    public bool Parallel, Vertical, HasSelfConnection;
    // The authored boundary of a frame group and its kind; a member of a boundary the tree cannot hold.
    public JsonObject? Frame;
    public string? Kind;
    public bool HasOmittedBoundary;

    public Rect Rect => new(X, Y, Width, Height);

    public double this[string key]
    {
        get => key switch
        {
            "x" => X, "y" => Y, "width" => Width, "height" => Height, "leftInset" => LeftInset, "topPad" => TopPad,
            _ => throw new ArgumentOutOfRangeException(nameof(key)),
        };
        set
        {
            switch (key)
            {
                case "x": X = value; break;
                case "y": Y = value; break;
                case "width": Width = value; break;
                case "height": Height = value; break;
                case "leftInset": LeftInset = value; break;
                case "topPad": TopPad = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(key));
            }
        }
    }
}

// `{ ...edge, from, to, originalFrom, originalTo }` (distributeEdges): the authored relation with its endpoints lifted to
// the siblings of one packing group. A class: the layout keys Sets by the edge (`backward.has(edge)`).
sealed class AutoEdge(JsonObject conn, AutoNode from, AutoNode to, AutoNode originalFrom, AutoNode originalTo)
{
    public readonly JsonObject Conn = conn;
    public readonly AutoNode From = from, To = to, OriginalFrom = originalFrom, OriginalTo = originalTo;
    public string? Variant => Conn.Str("variant");
    public bool Label => Conn["label"].Truthy();
}

// An island or sibling layout: `{ items, width, height, top, parallel, vertical, edges }`.
sealed class AutoLayout
{
    public List<AutoNode> Items = [];
    public double Width, Height, Top;
    public bool Parallel, Vertical;
    public List<AutoEdge> Edges = [];
    public double this[string key] => key switch
    {
        "width" => Width, "height" => Height, _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };
}

// layOutIsland's options bag.
readonly record struct IslandOptions(bool AlternateTies = false, bool CenterDependency = false, bool AlignExternalSource = false,
    bool BalanceFanOut = false, bool OrderTerminalSources = false, bool OrderFrames = false, bool AlternateAxis = false,
    bool MedianOrder = false, bool CompactLayers = false);

// One entry of the plan: the relation with the index it was declared at.
public sealed record PlannedRelation(JsonObject Relation, int RelationIndex);

// automatic-placement.mjs at v3.5.0, all but boundaryInsets (ArchitectureBoundaries.cs). The result records
// (DirectedColumnGroup, SharedSink) live in ArchitectureMeasures.cs.
public static class AutomaticPlacement
{
    const double CanvasMargin = 48;
    const double FrameBottomReserve = 50;
    const double HorizontalGap = 92;
    const double VerticalGap = 96;
    const double IslandGap = 72;
    const double ComfortableWidth = 1040;
    const double MaximumRowWidth = 1000;
    const double DefaultComponentWidth = 120;
    const double EmphasisPriority = 2;


    static bool IsPoint(JsonNode? value) => value is JsonArray a && a.Count == 2
        && a.All(v => v is JsonValue n && n.GetValueKind() == JsonValueKind.Number && double.IsFinite(n.D()));

    // JS truthiness of a number, and of `object?.key` (false for a missing object).
    static bool IsTruthy(double v) => v != 0 && !double.IsNaN(v);
    static bool IsTruthy(JsonObject? o, string key) => (o?[key]).Truthy();

    static List<List<T>> MembersOf<T>(IEnumerable<T> items, Func<T, IEnumerable<T>> neighbors) where T : notnull
    {
        var seen = new HashSet<T>();
        var groups = new List<List<T>>();
        foreach (var item in items)
        {
            if (seen.Contains(item)) continue;
            var group = new List<T> { item };
            seen.Add(item);
            for (var i = 0; i < group.Count; i++)
            {
                foreach (var neighbor in neighbors(group[i]))
                {
                    if (seen.Contains(neighbor)) continue;
                    seen.Add(neighbor);
                    group.Add(neighbor);
                }
            }
            groups.Add(group);
        }
        return groups;
    }

    // A weak component whose original edges all run between disjoint columns
    // has a left-to-right topological order. Record it before local repairs.
    public static List<DirectedColumnGroup> DirectedColumns(JsMap<string, Box> boxes, IReadOnlyList<JsonObject> connections)
    {
        var neighbors = new Dictionary<string, JsSet<string>>();
        var incoming = new Dictionary<string, List<JsonObject>>();
        foreach (var id in boxes.Keys)
        {
            neighbors[id] = new JsSet<string>();
            incoming[id] = [];
        }
        foreach (var edge in connections)
        {
            if (edge.Str("from") is not { } from || edge.Str("to") is not { } to || !boxes.Has(from) || !boxes.Has(to)) continue;
            neighbors[from].Add(to);
            neighbors[to].Add(from);
            incoming[to].Add(edge);
        }
        var groups = new List<DirectedColumnGroup>();
        foreach (var ids in MembersOf(boxes.Keys, id => neighbors[id]))
        {
            if (ids.Count < 5) continue;
            var links = ids.SelectMany(id => incoming[id]).ToList();
            if (links.Any(link => boxes.Get(link.Str("from")!)!.X + boxes.Get(link.Str("from")!)!.Width > boxes.Get(link.Str("to")!)!.X)) continue;
            var rank = new Dictionary<string, int>();
            var columns = new List<List<string>>();
            Js.Sort(ids, (a, b) => boxes.Get(a)!.X - boxes.Get(b)!.X);
            foreach (var id in ids)
            {
                // ponytail: every parent is ranked first (links all point right), so `rank.get(from) + 1` is never NaN here.
                var level = incoming[id].Aggregate(0, (max, link) => Math.Max(max, rank[link.Str("from")!] + 1));
                rank[id] = level;
                while (columns.Count <= level) columns.Add([]);
                columns[level].Add(id);
            }
            if (columns.Count < 4) continue;
            var sources = links.Select(link => link.Str("from")!).ToHashSet();
            var sharedSinks = new List<SharedSink>();
            foreach (var id in ids)
            {
                if (sources.Contains(id)) continue;
                var parents = new JsSet<string>();
                foreach (var link in incoming[id]) parents.Add(link.Str("from")!);
                if (parents.Count > 1) sharedSinks.Add(new SharedSink(id, parents));
            }
            if (sharedSinks.Count > 0) groups.Add(new DirectedColumnGroup(columns, links, sharedSinks));
        }
        return groups;
    }

    static double EdgePriority(AutoEdge edge) => EdgePriority(edge.Conn);

    static double EdgePriority(JsonObject edge) => edge.Str("variant") switch
    {
        "emphasis" => EmphasisPriority,
        "dashed" => 0,
        _ => 1,
    };

    static List<string> WrapsOf(JsonObject boundary) => boundary["wraps"].AsArrayOrEmpty().Select(id => id.Str0() ?? "undefined").ToList();

    // When the frames partition the graph they give us a second reading order.
    // Prefer the one with fewer backward links. Preserve ties and leave nested
    // or partial frames to the normal ranking pass.
    public static List<JsonObject> FrameComponentOrder(List<JsonObject> components, List<JsonObject> boundaries, IReadOnlyList<JsonObject> connections)
    {
        if (boundaries.Count is < 4 or > 6 || components.Count > 20 || connections.Count > 28) return components;
        var ids = boundaries.SelectMany(WrapsOf).ToList();
        if (ids.Count != components.Count || ids.Distinct().Count() != ids.Count) return components;
        var byId = new Dictionary<string, JsonObject>();
        foreach (var c in components) byId[c.Str("id")!] = c;
        if (ids.Any(id => !byId.ContainsKey(id))) return components;
        var grouped = ids.Select(id => byId[id]).ToList();
        int Backward(List<JsonObject> order)
        {
            var rank = new Dictionary<string, int>();
            for (var i = 0; i < order.Count; i++) rank[order[i].Str("id")!] = i;
            return connections.Count(edge => rank.TryGetValue(edge.Str("from") ?? "", out var from)
                && rank.TryGetValue(edge.Str("to") ?? "", out var to) && from > to);
        }
        return Backward(grouped) < Backward(components) ? grouped : components;
    }

    // Keep each source index attached to its relation through placement, routing
    // and label search. Only the private plan may change order.
    public static List<PlannedRelation> ConnectionPlan(IEnumerable<JsonObject> components, List<JsonObject> boundaries,
        List<JsonObject> connections, bool inferredStructure)
    {
        var plan = connections.Select((relation, relationIndex) => new PlannedRelation(relation, relationIndex)).ToList();
        if (!inferredStructure) return plan;

        var positions = new Dictionary<string, int>();
        foreach (var (id, index) in components.Select((c, index) => (c.Str("id")!, index))) positions[id] = index;
        double CompareIds(string a, string b) => Js.Or(positions.GetValueOrDefault(a, positions.Count) - positions.GetValueOrDefault(b, positions.Count),
            string.CompareOrdinal(a, b));
        var framed = boundaries.SelectMany(WrapsOf).ToHashSet();
        var incoming = new Dictionary<string, int>();
        foreach (var conn in connections)
        {
            var (from, to) = (conn.Str("from")!, conn.Str("to")!);
            if (framed.Count > 0 && (!framed.Contains(from) || framed.Contains(to))) continue;
            incoming[to] = incoming.GetValueOrDefault(to) + 1;
        }

        // A frame can collapse several sources into one placement vertex. Keep
        // individual attachments ahead of shared ones, then prefer the target
        // reached by more frame members.
        double CompareAttachments(JsonObject a, JsonObject b)
        {
            var left = incoming.GetValueOrDefault(a.Str("to")!);
            var right = incoming.GetValueOrDefault(b.Str("to")!);
            if (left > 1 && right > 1) return right - left;
            return (left > 1 ? 1 : 0) - (right > 1 ? 1 : 0);
        }

        // Reverse postorder puts the last child on the main path. Visit a fork
        // of independent leaves backwards so its first component continues it.
        var sources = connections.Select(edge => edge.Str("from")!).ToHashSet();
        var nonTerminalForks = connections.Where(edge => sources.Contains(edge.Str("to")!) || incoming.GetValueOrDefault(edge.Str("to")!) > 1)
            .Select(edge => edge.Str("from")!).ToHashSet();
        static string ParallelKey(JsonObject edge) => Js.Stringify(new JsonArray(
            [.. new[] { "variant", "label", "width", "change", "emphasis", "id" }.Select(key => edge[key]?.DeepClone())]));
        Js.Sort(plan, (p, q) =>
        {
            var (a, b) = (p.Relation, q.Relation);
            var (from, to) = (a.Str("from")!, a.Str("to")!);
            var bySource = Js.Or(framed.Count > 0 ? CompareAttachments(a, b) : 0, CompareIds(from, b.Str("from")!));
            if (bySource != 0) return bySource;
            var byTarget = CompareIds(to, b.Str("to")!);
            if (byTarget != 0) return framed.Count > 0 || nonTerminalForks.Contains(from) ? byTarget : -byTarget;
            return Js.Or(EdgePriority(b) - EdgePriority(a), string.CompareOrdinal(ParallelKey(a), ParallelKey(b)));
        });
        if (framed.Count == 0) PrioritizeReciprocalPairs(plan);
        return plan;
    }

    // A reciprocal pair competes for both ranking direction and the first free port.
    // Plan the stronger direction first. Break ties by following a one-way path
    // before preferring the endpoint fed by a stronger one-way link.
    static void PrioritizeReciprocalPairs(List<PlannedRelation> plan)
    {
        var connections = plan.Select(entry => entry.Relation).ToList();
        var pairs = new JsMap<(string, string), List<int>>();
        for (var index = 0; index < connections.Count; index++)
        {
            var (from, to) = (connections[index].Str("from")!, connections[index].Str("to")!);
            if (from == to) continue;
            var key = string.CompareOrdinal(from, to) <= 0 ? (from, to) : (to, from);
            if (!pairs.Has(key)) pairs.Set(key, []);
            pairs.Get(key)!.Add(index);
        }
        var incoming = new Dictionary<string, double>();
        var oneWay = new Dictionary<string, List<string>>();
        var reciprocal = new List<List<int>>();
        foreach (var indices in pairs.Values)
        {
            var edge = connections[indices[0]];
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            if (indices.Count == 2 && RoutingGeometry.ReciprocalPair(edge, connections[indices[1]])) reciprocal.Add(indices);
            else if (indices.All(index => connections[index].Str("from") == from))
            {
                if (!oneWay.ContainsKey(from)) oneWay[from] = [];
                oneWay[from].Add(to);
                var best = Js.MaxOf(indices.Select(index => EdgePriority(connections[index])));
                incoming[to] = Math.Max(incoming.GetValueOrDefault(to, -1), best);
            }
        }

        int HasOneWayPath(JsonObject edge)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            // The walk visits nodes added on the way, each one only once.
            var visited = new List<string> { from };
            for (var i = 0; i < visited.Count; i++)
            {
                foreach (var next in oneWay.GetValueOrDefault(visited[i]) ?? [])
                {
                    if (next == to) return 1;
                    if (!visited.Contains(next)) visited.Add(next);
                }
            }
            return 0;
        }

        foreach (var pair in reciprocal)
        {
            var (i, j) = (pair[0], pair[1]);
            var first = connections[i];
            var second = connections[j];
            var priority = Js.Or(Js.Or(EdgePriority(second) - EdgePriority(first), HasOneWayPath(second) - HasOneWayPath(first)),
                incoming.GetValueOrDefault(second.Str("from")!, -1) - incoming.GetValueOrDefault(first.Str("from")!, -1));
            if (priority > 0) (plan[i], plan[j]) = (plan[j], plan[i]);
        }
    }

    sealed record Relationships(Dictionary<AutoNode, List<AutoEdge>> Outgoing, Dictionary<AutoNode, List<AutoEdge>> Incoming,
        Dictionary<AutoNode, List<AutoNode>> Neighbors);

    static Relationships DirectedRelationships(List<AutoNode> items, List<AutoEdge> edges, bool orderFrames)
    {
        var pairs = new JsMap<string, AutoEdge>();
        var balance = new Dictionary<string, int>();
        foreach (var edge in edges)
        {
            if (edge.From == edge.To) continue;
            var a = Math.Min(edge.From.Index, edge.To.Index);
            var b = Math.Max(edge.From.Index, edge.To.Index);
            var key = $"{Js.Num(a)}:{Js.Num(b)}";
            var previous = pairs.Get(key);
            if (previous is null || EdgePriority(edge) > EdgePriority(previous))
            {
                pairs.Set(key, edge);
                balance[key] = 1;
            }
            else if (orderFrames && (edge.From.Children ?? edge.To.Children) is not null && EdgePriority(edge) == EdgePriority(previous))
            {
                // Several distinct attachments can collapse to the same pair of
                // sibling frames. Rank by the prevailing direction at equal priority.
                var votes = balance[key] + (previous.From == edge.From ? 1 : -1);
                if (votes < 0) pairs.Set(key, edge);
                balance[key] = Math.Abs(votes);
            }
        }

        var outgoing = items.ToDictionary(item => item, _ => new List<AutoEdge>());
        var incoming = items.ToDictionary(item => item, _ => new List<AutoEdge>());
        var neighbors = items.ToDictionary(item => item, _ => new List<AutoNode>());
        foreach (var edge in pairs.Values)
        {
            outgoing[edge.From].Add(edge);
            incoming[edge.To].Add(edge);
            neighbors[edge.From].Add(edge.To);
            neighbors[edge.To].Add(edge.From);
        }
        foreach (var list in outgoing.Values) Js.Sort(list, (a, b) => EdgePriority(b) - EdgePriority(a));
        return new Relationships(outgoing, incoming, neighbors);
    }

    // A depth-first walk ignores edges that return to an active ancestor for ranking.
    // Those relationships still reach the router with their original directions.
    static (List<AutoNode> Order, HashSet<AutoEdge> Backward) ForwardOrder(List<AutoNode> items,
        Dictionary<AutoNode, List<AutoEdge>> incoming, Dictionary<AutoNode, List<AutoEdge>> outgoing)
    {
        var roots = items.Where(item => incoming[item].Count == 0).ToList();
        var feedbackTargets = items.Where(item => incoming[item].Count > 0
            && incoming[item].All(edge => edge.Variant == "dashed")).ToList();
        var active = new Dictionary<AutoNode, bool>();   // true: 'active', false: 'finished'
        var backward = new HashSet<AutoEdge>();
        var finished = new List<AutoNode>();
        foreach (var root in roots.Concat(feedbackTargets).Concat(items).ToList())
        {
            if (active.ContainsKey(root)) continue;
            active[root] = true;
            var stack = new List<(AutoNode Item, int Next)> { (root, 0) };
            while (stack.Count > 0)
            {
                var (item, next) = stack[^1];
                var edges = outgoing[item];
                if (next == edges.Count)
                {
                    active[item] = false;
                    finished.Add(item);
                    stack.RemoveAt(stack.Count - 1);
                    continue;
                }
                stack[^1] = (item, next + 1);
                var edge = edges[next];
                if (active.TryGetValue(edge.To, out var isActive) && isActive) backward.Add(edge);
                if (active.ContainsKey(edge.To)) continue;
                active[edge.To] = true;
                stack.Add((edge.To, 0));
            }
        }
        finished.Reverse();
        return (finished, backward);
    }

    // Keep shared targets between the outer branches when their preferred lanes
    // leave enough clearance for all cards in the rank.
    static bool FitBalancedColumn(List<AutoNode> column, Dictionary<AutoNode, double> preferred, double crossGap)
    {
        if (column.Count < 2) return false;
        var first = column[0];
        var tail = column[^1];
        var desiredSpan = preferred[tail] - preferred[first];
        var interiorHeight = column.Skip(1).Take(column.Count - 2).Aggregate(0.0, (sum, item) => sum + item.Height);
        var fittingGap = (desiredSpan - interiorHeight - (first.Height + tail.Height) / 2) / (column.Count - 1);
        if (fittingGap < 40) return false;

        var gap = Math.Min(crossGap, fittingGap);
        tail.Y = preferred[tail] - tail.Height / 2;
        for (var i = column.Count - 2; i > 0; i--)
        {
            var item = column[i];
            item.Y = column[i + 1].Y - gap - item.Height;
        }
        first.Y = preferred[first] - first.Height / 2;
        for (var i = 1; i < column.Count - 1; i++)
        {
            var item = column[i];
            var previous = column[i - 1];
            item.Y = Math.Max(previous.Y + previous.Height + gap, Math.Min(item.Y, preferred[item] - item.Height / 2));
        }
        return true;
    }

    // Alternate median sweeps across neighbouring ranks. Each island is
    // scoped to one parent frame. Reuse the existing gaps and total height
    // even when exchanging cards of unlike sizes.
    static void SweepColumns(List<List<AutoNode>> columns, Dictionary<AutoNode, List<AutoEdge>> incoming,
        Dictionary<AutoNode, List<AutoEdge>> outgoing, Dictionary<AutoNode, int> rank)
    {
        static double Center(AutoNode item) => item.Y + item.Height / 2;
        foreach (var forward in new[] { true, false, true, false })
        {
            foreach (var column in forward ? columns : Enumerable.Reverse(columns).ToList())
            {
                if (column.Count < 2) continue;
                var gaps = column.Select((item, i) => i > 0 ? item.Y - column[i - 1].Y - column[i - 1].Height : 0).ToList();
                var target = new Dictionary<AutoNode, double>();
                foreach (var item in column)
                {
                    var neighbors = (forward ? incoming : outgoing)[item].Select(edge => forward ? edge.From : edge.To)
                        .Where(peer => forward ? rank[peer] < rank[item] : rank[peer] > rank[item]).Select(Center).ToList();
                    Js.Sort(neighbors, (a, b) => a - b);
                    target[item] = neighbors.Count > 0
                        ? (neighbors[neighbors.Count / 2] + neighbors[(neighbors.Count + 1) / 2 - 1]) / 2 : Center(item);
                }
                var y = column[0].Y;
                Js.Sort(column, (a, b) => target[a] - target[b]);
                for (var i = 0; i < column.Count; i++)
                {
                    column[i].Y = y + gaps[i];
                    y = column[i].Y + column[i].Height;
                }
            }
        }
    }

    static AutoLayout LayOutIsland(List<AutoNode> items, List<AutoEdge> edges, Dictionary<AutoNode, List<AutoEdge>> incoming,
        Dictionary<AutoNode, List<AutoEdge>> outgoing, bool vertical, IslandOptions options)
    {
        var (order, backward) = ForwardOrder(items, incoming, outgoing);
        var parents = new Dictionary<AutoNode, List<AutoEdge>>();
        var rank = new Dictionary<AutoNode, int>();
        var pathWeight = new Dictionary<AutoNode, double>();
        var predecessor = new Dictionary<AutoNode, AutoNode>();
        var columns = new List<List<AutoNode>>();
        AutoNode? last = null;
        foreach (var item in order)
        {
            var column = 0;
            double weight = 0;
            var usable = incoming[item].Where(edge => !backward.Contains(edge)).ToList();
            var strong = usable.Where(edge => edge.Variant != "dashed").ToList();
            parents[item] = strong.Count > 0 ? strong : usable;
            foreach (var edge in parents[item])
            {
                var nextColumn = rank[edge.From] + 1;
                var nextWeight = pathWeight[edge.From] + EdgePriority(edge);
                if (nextColumn > column || (nextColumn == column && nextWeight > weight))
                {
                    column = nextColumn;
                    weight = nextWeight;
                    predecessor[item] = edge.From;
                }
            }
            rank[item] = column;
            pathWeight[item] = weight;
            while (columns.Count <= column) columns.Add([]);
            columns[column].Add(item);
            if (last is null || column > rank[last] || (column == rank[last] && weight > pathWeight[last])) last = item;
        }

        var spine = new HashSet<AutoNode>();
        for (var item = last; item is not null; item = predecessor.GetValueOrDefault(item)) spine.Add(item);
        if (options.OrderFrames)
        {
            // A source used by just one frame needn't cross every earlier layer.
            foreach (var item in columns[0].ToList())
            {
                var exits = outgoing[item];
                if (item.Children is not null || spine.Contains(item) || incoming[item].Count > 0
                    || exits.Count != 1 || exits[0].To.Children is null) continue;
                var target = rank[exits[0].To] - 1;
                if (target <= 0) continue;
                columns[0].Remove(item);
                columns[target].Add(item);
                rank[item] = target;
            }
        }
        var roots = columns[0];
        var terminalTargets = options.OrderTerminalSources && roots.Count >= 6
            && roots.All(item => incoming[item].Count == 0 && outgoing[item].Count == 1 && spine.Contains(outgoing[item][0].To))
            ? roots.ToDictionary(item => item, item => rank[outgoing[item][0].To]) : null;
        // Keep sources that join the same point on the main path together when
        // their document order would otherwise take a later branch first.
        var orderSources = false;
        if (terminalTargets is not null && terminalTargets.Values.Distinct().Count() >= 3)
        {
            var documentOrder = roots.ToList();
            Js.Sort(documentOrder, (a, b) => a.Index - b.Index);
            orderSources = documentOrder.Where((item, index) =>
                index > 0 && terminalTargets[item] < terminalTargets[documentOrder[index - 1]]).Any();
        }
        var gaps = Enumerable.Repeat(options.CompactLayers ? 52 : vertical ? 68 : HorizontalGap, columns.Count).ToArray();
        foreach (var edge in vertical ? new List<AutoEdge>() : edges)
        {
            if (!edge.Label) continue;
            var first = Math.Min(rank[edge.From], rank[edge.To]);
            if (first == Math.Max(rank[edge.From], rank[edge.To])) continue;
            gaps[first] = Math.Max(gaps[first], RoutingGeometry.HorizontalLabelClearance(edge.Conn));
        }

        var crossGap = options.CompactLayers ? 40 : vertical ? 64 : VerticalGap;
        double columnX = 0;
        double right = 0;
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            var preferred = new Dictionary<AutoNode, double>();
            double columnWidth = 0;
            foreach (var item in column)
            {
                columnWidth = Math.Max(columnWidth, item.Width);
                var predecessors = parents[item];
                var desiredY = predecessors.Count > 0
                    ? predecessors.Aggregate(0.0, (sum, edge) => sum + edge.From.Y + edge.From.Height / 2) / predecessors.Count
                    : 0;
                preferred[item] = !options.BalanceFanOut && spine.Contains(item) ? 0 : desiredY;
            }
            // Try putting every other tied sibling across the main path. The
            // normal order stays authoritative unless it needlessly blocks routes.
            var anchorOrder = column.FirstOrDefault(spine.Contains)?.Index ?? 0;
            double Side(AutoNode item) => options.AlternateTies ? Math.Abs(item.Index - anchorOrder) % 2 : 0;
            var sortsSources = index == 0 && orderSources;
            Js.Sort(column, (a, b) => Js.Or(Js.Or(Js.Or(sortsSources ? terminalTargets![a] - terminalTargets[b] : 0,
                preferred[a] - preferred[b]), Side(a) - Side(b)), a.Index - b.Index));

            if (index == 0 && options.AlignExternalSource)
            {
                // A root that joins the main path partway through can be separated
                // from that path by an earlier branch. Try it beside the path while
                // keeping it on the same side and preserving the other roots' order.
                var sources = column.Where(item =>
                {
                    var exits = outgoing[item];
                    var edge = exits.Count > 0 ? exits[0] : null;
                    return !spine.Contains(item) && incoming[item].Count == 0 && edge is not null && exits.Count < 2
                        && spine.Contains(edge.To) && edge.To != last && rank[edge.To] > 1;
                }).ToList();
                if (sources.Count == 1)
                {
                    var sourceIndex = column.IndexOf(sources[0]);
                    var spineIndex = column.FindIndex(spine.Contains);
                    var source = column[sourceIndex];
                    column.RemoveAt(sourceIndex);
                    column.Insert(sourceIndex < spineIndex ? spineIndex - 1 : spineIndex + 1, source);
                }
            }
            if (!options.BalanceFanOut || !FitBalancedColumn(column, preferred, crossGap))
            {
                var anchorIndex = Math.Max(0, column.FindIndex(spine.Contains));
                var anchor = column[anchorIndex];
                anchor.Y = preferred[anchor] - anchor.Height / 2;
                for (var i = anchorIndex + 1; i < column.Count; i++)
                {
                    var previous = column[i - 1];
                    var item = column[i];
                    item.Y = Math.Max(previous.Y + previous.Height + crossGap, preferred[item] - item.Height / 2);
                }
                for (var i = anchorIndex - 1; i >= 0; i--)
                {
                    var next = column[i + 1];
                    var item = column[i];
                    item.Y = Math.Min(next.Y - item.Height - crossGap, preferred[item] - item.Height / 2);
                }
                if (options.BalanceFanOut && column.Count > 1)
                {
                    var first = column[0];
                    var tail = column[^1];
                    var midpoint = (first.Y + first.Height / 2 + tail.Y + tail.Height / 2) / 2;
                    var desired = (preferred[first] + preferred[tail]) / 2;
                    foreach (var item in column) item.Y += desired - midpoint;
                }
            }
            foreach (var item in column) item.X = columnX + (columnWidth - item.Width) / 2;
            right = columnX + columnWidth;
            columnX = right + gaps[index];
        }
        if (options.MedianOrder) SweepColumns(columns, incoming, outgoing, rank);
        if (options.BalanceFanOut)
        {
            for (var index = columns.Count - 2; index >= 0; index--)
            {
                if (columns[index].Count != 1) continue;
                var item = columns[index][0];
                var targets = outgoing[item].Where(edge => !backward.Contains(edge) && rank[edge.To] == index + 1).ToList();
                if (targets.Count < 2) continue;
                item.Y = targets.Aggregate(0.0, (sum, edge) => sum + edge.To.Y + edge.To.Height / 2) / targets.Count - item.Height / 2;
            }
        }
        var top = double.PositiveInfinity;
        var bottom = double.NegativeInfinity;
        foreach (var item in items)
        {
            top = Math.Min(top, item.Y);
            bottom = Math.Max(bottom, item.Y + item.Height);
        }
        var emphasizedSpine = pathWeight[last!] == EmphasisPriority * rank[last!];
        if (options.CenterDependency && emphasizedSpine) PlaceSharedDependency(items, edges, spine, rank, right);
        return new AutoLayout { Items = items, Width = right, Height = bottom - top, Top = top };
    }

    static void PlaceSharedDependency(List<AutoNode> items, List<AutoEdge> edges, HashSet<AutoNode> spine,
        Dictionary<AutoNode, int> rank, double width)
    {
        if (spine.Count != items.Count - 1) return;
        var dependency = items.First(item => !spine.Contains(item));
        if (edges.Any(edge => edge.From == dependency)) return;
        var links = edges.Where(edge => edge.To == dependency).ToList();
        if (links.Count < 2 || links.Any(edge => edge.Variant == "emphasis")) return;

        // A single shared dependency can sit beside the phases that use it,
        // instead of extending the time-ordered path after the last phase.
        var ranks = links.Select(link => rank[link.From]).ToList();
        if (ranks.Max() - ranks.Min() < 2) return;
        var centers = links.Select(link => link.From.X + link.From.Width / 2).ToList();
        var x = (Js.MinOf(centers) + Js.MaxOf(centers) - dependency.Width) / 2;
        if (x < 0 || x + dependency.Width > width) return;
        const double clearance = 24;
        var space = new Rect(x - clearance, dependency.Y - clearance, dependency.Width + clearance * 2, dependency.Height + clearance * 2);
        if (items.All(item => item == dependency || !Geometry.RectsOverlap(item.Rect, space))) dependency.X = x;
    }

    // Math.sign: NaN for NaN.
    static double Sign(double v) => double.IsNaN(v) ? double.NaN : Math.Sign(v);

    static AutoLayout? LayOutReciprocalPeers(List<AutoNode> items, List<AutoEdge> edges, Dictionary<AutoNode, List<AutoEdge>> incoming,
        Dictionary<AutoNode, List<AutoEdge>> outgoing, double allowedWidth)
    {
        if (items.Any(item => item.HasSelfConnection)) return null;
        var hub = items.FirstOrDefault(item => incoming[item].Count + outgoing[item].Count == 2);
        if (hub is null) return null;
        var peers = items.Where(item => item != hub).ToList();
        var links = peers.Select(peer => edges.Where(edge =>
            (edge.From == hub && edge.To == peer) || (edge.From == peer && edge.To == hub)).ToList()).ToList();
        if (links[0].Count + links[1].Count != edges.Count) return null;
        // A standard card has room for three horizontal ports on one side.
        if (links.Any(pair => pair.Count > 3 || !pair.Any(edge => edge.From == hub) || !pair.Any(edge => edge.To == hub))) return null;

        // The ranked layout already picked the main path by edge priority.
        // Keep that peer facing the same way and give the off-row peer the free side.
        double Cy(AutoNode item) => item.Y + item.Height / 2;
        var (first, second) = (peers[0], peers[1]);
        if (Sign(first.X - hub.X) != Sign(second.X - hub.X)) return null;
        var primary = peers.FirstOrDefault(peer => Cy(peer) == Cy(hub));
        if (primary is null) return null;
        var secondary = primary == first ? second : first;
        var (left, right) = primary.X > hub.X ? (secondary, primary) : (primary, secondary);
        var gaps = new Dictionary<AutoNode, double>();
        for (var i = 0; i < peers.Count; i++)
            gaps[peers[i]] = Js.MaxOf(links[i].Select(edge => RoutingGeometry.HorizontalLabelClearance(edge.Conn)), HorizontalGap);
        var width = left.Width + gaps[left] + hub.Width + gaps[right] + right.Width;
        if (width > allowedWidth) return null;
        left.X = 0;
        hub.X = left.Width + gaps[left];
        right.X = width - right.Width;
        var height = Js.MaxOf(items.Select(item => item.Height));
        foreach (var item in items) item.Y = (height - item.Height) / 2;
        return new AutoLayout { Items = items, Width = width, Height = height, Top = 0 };
    }

    static AutoLayout ChooseIslandLayout(List<AutoNode> items, List<AutoEdge> edges, Dictionary<AutoNode, List<AutoEdge>> incoming,
        Dictionary<AutoNode, List<AutoEdge>> outgoing, bool vertical, bool allowAlternate, double allowedWidth, IslandOptions given)
    {
        var small = items.Count >= 4 && items.Count <= 24 && edges.Count <= 36;
        var threeNodeCandidate = !vertical && items.Count == 3 && edges.Count >= 4 && edges.Count <= 6;
        var allowsAlternatives = allowAlternate && (small || threeNodeCandidate)
            && items.All(item => item.Children is null && item.Parent!.Members is null);
        var smallUnframed = small && allowsAlternatives;
        // For an unframed merge, keep the branch nearest the terminal in component
        // order on the spine when both the column and path weight tie.
        if (smallUnframed)
        {
            foreach (var target in items)
            {
                var parents = incoming[target];
                if (outgoing[target].Count > 0 || parents.Count < 2) continue;
                double Distance(AutoEdge edge) => Math.Abs(edge.From.Index - target.Index);
                Js.Sort(parents, (a, b) => Distance(a) - Distance(b));
            }
        }
        var options = new IslandOptions(CenterDependency: smallUnframed, BalanceFanOut: given.BalanceFanOut,
            OrderFrames: given.OrderFrames, MedianOrder: given.MedianOrder, CompactLayers: given.CompactLayers);
        var layout = LayOutIsland(items, edges, incoming, outgoing, vertical, options);
        if (allowsAlternatives && threeNodeCandidate)
        {
            var reciprocal = LayOutReciprocalPeers(items, edges, incoming, outgoing, allowedWidth);
            if (reciprocal is not null) return reciprocal;
        }
        var tryTerminalOrder = given.OrderTerminalSources && !vertical && items.Count >= 24;
        if (!smallUnframed && !tryTerminalOrder) return layout;
        int Interference() => FrameRowOrder.DirectRouteInterference(items, edges.Select(edge => (edge.From, edge.To)), item => item.Rect);
        var score = Interference();
        if (score < (tryTerminalOrder ? 1 : 2)) return layout;
        var positions = items.Select(item => (item.X, item.Y)).ToList();
        var alternatives = new List<IslandOptions>();
        if (tryTerminalOrder) alternatives.Add(options with { OrderTerminalSources = true });
        if (smallUnframed && score >= 2)
        {
            alternatives.Add(options with { AlternateTies = true });
            if (vertical) alternatives.Add(options with { AlignExternalSource = true });
        }
        foreach (var alternative in alternatives)
        {
            var alternate = LayOutIsland(items, edges, incoming, outgoing, vertical, alternative);
            var minimumImprovement = alternative.OrderTerminalSources ? 1 : 2;
            if (alternate.Width <= layout.Width && alternate.Height <= layout.Height
                && Interference() <= score - minimumImprovement) return alternate;
        }
        for (var index = 0; index < items.Count; index++) (items[index].X, items[index].Y) = positions[index];
        return layout;
    }

    static AutoLayout LayOutSiblings(List<AutoNode> items, List<AutoEdge> edges, bool vertical, bool allowParallel, double allowedWidth,
        IslandOptions options)
    {
        if (items.Count == 0) return new AutoLayout();
        var (outgoing, incoming, neighbors) = DirectedRelationships(items, edges, options.OrderFrames);
        var islands = MembersOf(items, item => neighbors[item]).Select(group => (Group: group, Edges: new List<AutoEdge>())).ToList();
        var islandFor = new Dictionary<AutoNode, List<AutoEdge>>();
        foreach (var island in islands)
            foreach (var item in island.Group) islandFor[item] = island.Edges;
        foreach (var edge in edges) islandFor[edge.From].Add(edge);
        var layouts = islands.Select(island =>
        {
            var (group, islandEdges) = island;
            var direction = StraightChainPlacement.StraightChainPlacementDirection(group, islandEdges);
            var islandVertical = direction?.Vertical ?? vertical;
            if (islandVertical)
                foreach (var item in group) (item.Width, item.Height) = (item.Height, item.Width);
            var layout = (allowParallel && direction is null ? ParallelPathPlacement.LayOutParallelPaths(group, islandEdges, neighbors, islandVertical) : null)
                ?? ChooseIslandLayout(group, islandEdges, incoming, outgoing, islandVertical, allowParallel, allowedWidth, options);
            foreach (var item in group)
            {
                item.Y -= layout.Top;
                if (direction?.Reverse == true) item.X = layout.Width - item.X - item.Width;
                if (islandVertical)
                {
                    (item.X, item.Y) = (item.Y, item.X);
                    (item.Width, item.Height) = (item.Height, item.Width);
                }
            }
            if (islandVertical) (layout.Width, layout.Height) = (layout.Height, layout.Width);
            layout.Edges = islandEdges;
            return layout;
        }).ToList();
        Js.Sort(layouts, (a, b) => b.Items.Count - a.Items.Count);
        var rowLimit = Math.Max(Math.Min(MaximumRowWidth, allowedWidth), layouts[0].Width);
        double x = 0;
        double y = 0;
        double rowHeight = 0;
        double width = 0;
        for (var index = 0; index < layouts.Count; index++)
        {
            var layout = layouts[index];
            if (x > 0 && x + layout.Width > rowLimit)
            {
                x = 0;
                y += rowHeight + IslandGap;
                rowHeight = 0;
            }
            // Fit a disconnected pair across its own final row. Its direction is
            // independent of the main flow, and earlier rows keep their geometry.
            if (allowParallel && vertical && x == 0 && y > 0 && index == layouts.Count - 1
                && layout.Items[0].Parent!.Members is null
                && layout.Items.Count == 2 && layout.Edges.Count == 1
                && layout.Items.All(item => item.Children is null))
            {
                var edge = layout.Edges[0];
                var gap = Math.Max(HorizontalGap, RoutingGeometry.HorizontalLabelClearance(edge.Conn));
                if (edge.From.Width + gap + edge.To.Width <= Math.Min(rowLimit, width))
                {
                    layout = LayOutIsland(layout.Items, layout.Edges, incoming, outgoing, false, default);
                    foreach (var item in layout.Items) item.Y -= layout.Top;
                }
            }
            foreach (var item in layout.Items)
            {
                item.X += x;
                item.Y += y;
            }
            width = Math.Max(width, x + layout.Width);
            rowHeight = Math.Max(rowHeight, layout.Height);
            x += layout.Width + IslandGap;
        }
        return new AutoLayout { Width = width, Height = y + rowHeight, Parallel = layouts.Count == 1 && layouts[0].Parallel, Vertical = vertical };
    }

    static AutoLayout FitSiblingLayout(List<AutoNode> items, List<AutoEdge> edges, bool allowParallel, double[]? viewBox, IslandOptions options)
    {
        var allowedWidth = viewBox is not null ? viewBox[0] - CanvasMargin : ComfortableWidth;
        var allowedHeight = viewBox is not null ? viewBox[1] - CanvasMargin : double.PositiveInfinity;
        double Overflow(AutoLayout layout) => Math.Max(0, layout.Width - allowedWidth) + Math.Max(0, layout.Height - allowedHeight);
        // A wide fan inside a frame can face its upstream and downstream groups
        // directly, instead of running a second axis across their attachments.
        if (options.OrderFrames && items.Count > 0 && items[0].Parent!.Members is not null && edges.Count > 1)
            return LayOutSiblings(items, edges, true, allowParallel, allowedWidth, options);
        var horizontal = LayOutSiblings(items, edges, false, allowParallel, allowedWidth, options);
        if (!IsTruthy(Overflow(horizontal)) && !options.AlternateAxis) return horizontal;

        var positions = items.Select(item => (item.X, item.Y)).ToList();
        var vertical = LayOutSiblings(items, edges, true, allowParallel, allowedWidth, options);
        if (Overflow(vertical) < Overflow(horizontal) != options.AlternateAxis) return vertical;
        for (var index = 0; index < items.Count; index++) (items[index].X, items[index].Y) = positions[index];
        return horizontal;
    }

    static double PadOf(JsonObject boundary) => boundary.Num("pad") ?? 30;

    static AutoNode? Member(JsMap<string, AutoNode> byId, JsonNode? id) => id.Str0() is { } key ? byId.Get(key) : null;

    // Build boxes for disjoint/nested frames first, then place those boxes among
    // their peer components. A boundary that shares only some members with another
    // can still be rendered, but cannot be represented in this packing tree.
    // With `strict` (speculative tiers) anything but an exact partition gives null.
    internal static AutoNode? BoundaryHierarchy(List<JsonObject> boundaries, JsMap<string, AutoNode> byId, bool strict = false)
    {
        var root = new AutoNode { Children = [], Pad = 0, TopPad = 0, TitleWidth = 0 };
        var groups = boundaries.Select(boundary =>
        {
            var members = new JsSet<AutoNode>();
            foreach (var id in boundary["wraps"].AsArrayOrEmpty())
                if (Member(byId, id) is { } item) members.Add(item);
            return new AutoNode
            {
                Frame = boundary,
                Kind = boundary.Str("kind") ?? "region",
                Members = members,
                Children = [],
                Index = double.PositiveInfinity,
                Pad = PadOf(boundary),
                TitleWidth = Utils.TextUnits(boundary.Str("label")) * 5.4 + 18,
            };
        }).Where(group => group.Members!.Count > 0).ToList();
        if (strict && (groups.Count != boundaries.Count
            || groups.Any(group => group.Members!.Count != group.Frame!["wraps"].AsArrayOrEmpty().Count()))) return null;
        Js.Sort(groups, (a, b) => b.Members!.Count - a.Members!.Count);
        var owners = new Dictionary<AutoNode, AutoNode>();
        foreach (var group in groups)
        {
            var first = group.Members!.First();
            var parent = owners.GetValueOrDefault(first) ?? root;
            if (group.Members!.Any(item => (owners.GetValueOrDefault(item) ?? root) != parent))
            {
                if (strict) return null;
                // Moving a member can still expand the rendered boundary around a non-member.
                foreach (var item in group.Members!) item.HasOmittedBoundary = true;
                continue;
            }
            if (parent.Members?.Count == group.Members!.Count)
            {
                if (strict) return null;
                parent.Pad = Math.Max(parent.Pad, group.Pad);
                parent.TopPad = Math.Max(parent.Pad, 24);
                parent.TitleWidth = Math.Max(parent.TitleWidth, group.TitleWidth);
                continue;
            }
            group.Parent = parent;
            group.TopPad = Math.Max(group.Pad, 24);
            parent.Children!.Add(group);
            foreach (var item in group.Members!)
            {
                owners[item] = group;
                group.Index = Math.Min(group.Index, item.Index);
            }
        }
        foreach (var item in byId.Values)
        {
            item.Parent = owners.GetValueOrDefault(item) ?? root;
            item.Parent.Children!.Add(item);
        }
        return root;
    }

    static void DistributeEdges(JsMap<string, AutoNode> byId, List<JsonObject?> connections)
    {
        foreach (var edge in connections)
        {
            var originalFrom = Member(byId, edge?["from"]);
            var originalTo = Member(byId, edge?["to"]);
            var from = originalFrom;
            var to = originalTo;
            if (from is null || to is null) continue;
            if (from == to)
            {
                from.HasSelfConnection = true;
                continue;
            }
            var ancestors = new Dictionary<AutoNode, AutoNode>();
            for (var item = from; item.Parent is not null; item = item.Parent) ancestors[item.Parent] = item;
            while (!ancestors.ContainsKey(to.Parent!)) to = to.Parent!;
            from = ancestors[to.Parent!];
            to.Parent!.Edges.Add(new AutoEdge(edge!, from, to, originalFrom!, originalTo!));
        }
    }

    // Align an isolated peer with its actual endpoint inside a parallel-path
    // region. A clear perpendicular exit keeps that route outside the branch lanes.
    static (double Width, double Height)? PlaceParallelPeer(AutoNode group)
    {
        if (group.Children!.Count != 2 || group.Edges.Count != 1) return null;
        var edge = group.Edges[0];
        var inner = new[] { edge.From, edge.To }.FirstOrDefault(item => item.Parallel);
        if (inner is null) return null;
        var (member, other, peer) = inner == edge.From
            ? (edge.OriginalFrom, edge.OriginalTo, edge.To)
            : (edge.OriginalTo, edge.OriginalFrom, edge.From);
        if (member.Parent != inner || (other != peer &&
            (other.Parent != peer || peer.Children!.Count != 1))) return null;

        var (axis, length, across, span, inset, acrossInset) = inner.Vertical
            ? ("x", "width", "y", "height", "leftInset", "topPad")
            : ("y", "height", "x", "width", "topPad", "leftInset");
        var track = member[across] + inner[acrossInset] + member[span] / 2;
        var center = member[axis] + inner[inset] + member[length] / 2;
        bool Clear(int direction) => inner.Children!.All(child =>
        {
            if (child == member) return true;
            var from = child[axis] + inner[inset];
            var near = child[across] + inner[acrossInset];
            return (direction > 0 ? from + child[length] <= center : from >= center)
                || track < near - 8 || track > near + child[span] + 8;
        });
        int[] directions = center <= inner[length] / 2 ? [-1, 1] : [1, -1];
        var side = directions.FirstOrDefault(Clear);
        if (side == 0) return null;

        var gap = Math.Max(IslandGap, edge.Label ? RoutingGeometry.ConnectionLabelBoxAt(edge.Conn, new Pt(0, 0)).Width + 20 : 0);
        var peerCenter = other == peer ? other[span] / 2
            : other[across] + peer[acrossInset] + other[span] / 2;
        inner[axis] = side < 0 ? peer[length] + gap : 0;
        peer[axis] = side > 0 ? inner[length] + gap : 0;
        inner[across] = Math.Max(0, peerCenter - track);
        peer[across] = Math.Max(0, track - peerCenter);
        return (Math.Max(inner.X + inner.Width, peer.X + peer.Width), Math.Max(inner.Y + inner.Height, peer.Y + peer.Height));
    }

    // Sibling regions in the packing tree are disjoint. Anchoring the spine
    // on another target can push the upstream center outside the downstream span.
    static bool RegionsOutOfProjection(List<AutoEdge> edges) => edges.Any(edge =>
    {
        var (from, to) = (edge.From, edge.To);
        if (from.Kind != "region" || to.Kind != "region" || from.Y + from.Height > to.Y) return false;
        var center = from.X + from.Width / 2;
        return center < to.X || center > to.X + to.Width;
    });

    static void IdealPositions(AutoNode root, bool allowParallel, double[]? viewBox, bool relocatesLabels, bool balanceRegions, IslandOptions options)
    {
        var groups = new List<AutoNode> { root };
        for (var i = 0; i < groups.Count; i++)
            foreach (var child in groups[i].Children!)
                if (child.Children is not null) groups.Add(child);
        foreach (var group in Enumerable.Reverse(groups).ToList())
        {
            Js.Sort(group.Children!, (a, b) => a.Index - b.Index);
            var layout = FitSiblingLayout(group.Children!, group.Edges, allowParallel, viewBox, options);
            if (group == root && balanceRegions && layout.Vertical && RegionsOutOfProjection(group.Edges))
            {
                var positions = group.Children!.Select(item => (item.X, item.Y)).ToList();
                var balanced = FitSiblingLayout(group.Children!, group.Edges, allowParallel, viewBox, options with { BalanceFanOut = true });
                if (balanced.Width < layout.Width && balanced.Height <= layout.Height && !RegionsOutOfProjection(group.Edges)) layout = balanced;
                else for (var index = 0; index < positions.Count; index++) (group.Children![index].X, group.Children[index].Y) = positions[index];
            }
            group.Parallel = layout.Parallel;
            group.Vertical = layout.Vertical;
            var parallelPeer = PlaceParallelPeer(group);
            if (allowParallel && parallelPeer is null)
                FrameAttachmentPlacement.PlaceFrameAttachments(group, layout, CanvasMargin / 2, relocatesLabels);
            var (width, height) = parallelPeer ?? (layout.Width, layout.Height);
            group.Width = Math.Max(width + group.Pad * 2, group.TitleWidth);
            group.LeftInset = (group.Width - width) / 2;
            group.Height = height + group.TopPad + (group == root ? 0 : FrameBottomReserve);
        }

        root.X = CanvasMargin;
        root.Y = CanvasMargin;
        static bool OneRow(List<AutoNode> children) => children.All(item =>
            item.Y + item.Height / 2 == children[0].Y + children[0].Height / 2);
        foreach (var group in groups)
        {
            var singleRow = OneRow(group.Children!);
            foreach (var child in group.Children!)
            {
                // Parent ranks use the center of the reserved frame, including its
                // trailing routing space. Align the visible row with that center.
                if (allowParallel && child.Frame is not null && !child.Frame.ContainsKey("pad")
                    && (options.BalanceFanOut || (singleRow && OneRow(child.Children!))))
                    child.TopPad = (child.TopPad + FrameBottomReserve) / 2;
                child.X += group.X + group.LeftInset;
                child.Y += group.Y + group.TopPad;
            }
        }
        if (options.OrderFrames) FrameRowOrder.OrderFrameRows(groups);
    }

    readonly record struct Interval(double Left, double Right, double Top, double Bottom);

    // Search the intended column first and then obstacle sides. Within a column,
    // one sweep in each direction finds the nearest gap between occupied intervals.
    static Pt? NearestFreePosition(double x, double y, double minX, double minY, List<Interval> obstacles,
        double maxX = double.PositiveInfinity, double maxY = double.PositiveInfinity)
    {
        if (maxX < minX || maxY < minY) return null;
        var startY = Math.Min(y, maxY);
        var columns = new JsSet<double>();
        columns.Add(Math.Min(x, maxX));
        if (double.IsFinite(maxX))
        {
            columns.Add(minX);
            columns.Add(maxX);
        }
        foreach (var (left, right, _, _) in obstacles)
        {
            if (double.IsFinite(left) && left >= minX && left <= maxX) columns.Add(left);
            if (double.IsFinite(right) && right >= minX && right <= maxX) columns.Add(right);
        }
        var intervals = obstacles.ToList();
        Js.Sort(intervals, (a, b) => a.Top - b.Top);
        Pt? closest = null;
        var distance = double.PositiveInfinity;
        var ordered = columns.ToList();
        Js.Sort(ordered, (a, b) => Math.Abs(a - x) - Math.Abs(b - x));
        foreach (var column in ordered)
        {
            var dx = Math.Abs(column - x);
            if (dx >= distance) break;
            var blocked = intervals.Where(box => column > box.Left && column < box.Right).ToList();
            var below = startY;
            var above = startY;
            foreach (var box in blocked) if (below > box.Top && below < box.Bottom) below = box.Bottom;
            // Upper ends, rather than lower ends, order the upward sweep when the
            // forbidden intervals overlap or contain each other.
            Js.Sort(blocked, (a, b) => b.Bottom - a.Bottom);
            foreach (var box in blocked) if (above > box.Top && above < box.Bottom) above = box.Top;
            foreach (var row in new[] { below, above })
            {
                var drift = dx + Math.Abs(row - y);
                if (double.IsFinite(row) && row >= minY && row <= maxY && drift < distance)
                {
                    closest = new Pt(column, row);
                    distance = drift;
                }
            }
        }
        return closest;
    }

    static void AvoidPinnedComponents(JsMap<string, AutoNode> byId, List<JsonObject?> connections, List<JsonObject> boundaries,
        double[]? viewBox, bool composedTitle, string? fixedCanvasRecovery)
    {
        var items = byId.Values.ToList();
        var pinned = items.Where(item => item.Pin is not null).ToList();
        var fixedRoutes = connections.Where(edge => edge?["via"].AsArrayOrEmpty().Any() == true
            && Member(byId, edge["from"])?.Pin is not null && Member(byId, edge["to"])?.Pin is not null).Select(edge => edge!).ToList();
        Router? anchoredRouter = null;
        if (fixedRoutes.Count > 0)
        {
            var anchors = new JsMap<string, Box>();
            foreach (var (id, item) in byId.Entries)
            {
                if (item.Pin is not { } pin) continue;
                anchors.Set(id, new Box { Id = id, Source = new JsonObject { ["id"] = id }, X = pin.X, Y = pin.Y, Width = item.Width, Height = item.Height });
            }
            anchoredRouter = Routing.CreateArchitectureRouter(anchors, fixedRoutes);
        }
        var anchoredEdges = fixedRoutes.ToHashSet();
        var authoredGeometry = new List<Rect>();
        foreach (var edge in connections)
        {
            // When both endpoints are pinned, reserve the approach to the ordered
            // waypoints too. With inferred endpoints only the authored points and
            // the segments between them are known at placement time.
            var points = edge is not null && anchoredEdges.Contains(edge) ? anchoredRouter!.PathFor(edge).Points
                : edge?["via"].AsArrayOrEmpty().Where(IsPoint).Select(J.PtOf).ToList() ?? [];
            for (var index = 0; index + 1 < points.Count; index++)
            {
                var (x, y) = points[index + 1];
                var (a, b) = points[index];
                authoredGeometry.Add(new Rect(Math.Min(x, a), Math.Min(y, b), Math.Abs(x - a), Math.Abs(y - b)));
            }
            if (points.Count == 1) authoredGeometry.Add(new Rect(points[0].X, points[0].Y, 0, 0));
            if (edge is not null && edge["label"].Truthy() && IsPoint(edge["labelAt"]))
                authoredGeometry.Add(RoutingGeometry.ConnectionLabelBoxAt(edge, J.PtOf(edge["labelAt"])));
        }
        if (pinned.Count == 0 && authoredGeometry.Count == 0)
        {
            // Frames with partially overlapping memberships cannot all be packing
            // groups. Keep every authored frame inside the origin without changing
            // relative placement or converting any inferred coordinates into pins.
            double dx = 0;
            double dy = 0;
            foreach (var boundary in boundaries)
            {
                var pad = PadOf(boundary);
                foreach (var id in boundary["wraps"].AsArrayOrEmpty())
                {
                    var item = Member(byId, id);
                    if (item is null) continue;
                    dx = Math.Max(dx, pad - item.X);
                    dy = Math.Max(dy, Math.Max(pad, 24) - item.Y);
                }
            }
            if (IsTruthy(dx) || IsTruthy(dy))
            {
                foreach (var item in items)
                {
                    item.X += dx;
                    item.Y += dy;
                }
            }
            if (viewBox is null || fixedCanvasRecovery == "card-bounds") return;
            var (right, bottom) = (viewBox[0], viewBox[1]);
            var cardsFit = items.All(item => item.X + item.Width <= right && item.Y + item.Height <= bottom);
            var framesFit = boundaries.All(boundary => boundary["wraps"].AsArrayOrEmpty().All(id =>
            {
                var item = Member(byId, id);
                var padding = ArchitectureCompiler.BoundaryInsets(PadOf(boundary), composedTitle);
                return item is null || (item.X + item.Width + padding.Side <= right && item.Y + item.Height + padding.Bottom <= bottom);
            }));
            if (string.IsNullOrEmpty(fixedCanvasRecovery) && cardsFit && framesFit) return;
        }

        // Let each inferred box follow the nearest anchor along the relationship
        // graph. A disconnected box keeps its inferred location.
        var neighbors = items.ToDictionary(item => item, _ => new List<AutoNode>());
        foreach (var edge in connections)
        {
            var from = Member(byId, edge?["from"]);
            var to = Member(byId, edge?["to"]);
            if (from is null || to is null) continue;
            neighbors[from].Add(to);
            neighbors[to].Add(from);
        }
        var offset = pinned.ToDictionary(item => item, item => new Pt(item.Pin!.Value.X - item.X, item.Pin!.Value.Y - item.Y));
        var queue = new List<AutoNode>(pinned);
        for (var q = 0; q < queue.Count; q++)
        {
            var item = queue[q];
            foreach (var other in neighbors[item])
            {
                if (offset.ContainsKey(other)) continue;
                offset[other] = offset[item];
                queue.Add(other);
            }
        }

        const double clearance = 24;
        var canvasInsets = new Dictionary<AutoNode, (double Side, double Top, double Bottom)>();
        if (viewBox is not null && fixedCanvasRecovery != "card-bounds")
        {
            foreach (var boundary in boundaries)
            {
                var padding = ArchitectureCompiler.BoundaryInsets(PadOf(boundary), composedTitle);
                foreach (var id in boundary["wraps"].AsArrayOrEmpty())
                {
                    var item = Member(byId, id);
                    if (item is null) continue;
                    var had = canvasInsets.TryGetValue(item, out var old);
                    canvasInsets[item] = (Math.Max(padding.Side, had ? old.Side : 0), Math.Max(padding.Top, had ? old.Top : 0), padding.Bottom);
                }
            }
        }
        var ownedGroups = items.ToDictionary(item => item, item =>
        {
            var groups = new List<AutoNode>();
            for (var group = item.Parent; group?.Members is not null; group = group.Parent) groups.Add(group);
            return groups;
        });
        var frames = new JsMap<AutoNode, Rect>();
        var placed = new JsMap<AutoNode, Rect>();
        void Place(AutoNode item, double x, double y)
        {
            placed.Set(item, new Rect(x, y, item.Width, item.Height));
            foreach (var group in ownedGroups[item])
            {
                var has = frames.Has(group);
                var existing = frames.Get(group);
                var left = Math.Min(has ? existing.X : double.PositiveInfinity, x - group.Pad);
                var top = Math.Min(has ? existing.Y : double.PositiveInfinity, y - group.TopPad);
                var right = Math.Max(has ? existing.X + existing.Width : double.NegativeInfinity, x + item.Width + group.Pad);
                var bottom = Math.Max(has ? existing.Y + existing.Height : double.NegativeInfinity, y + item.Height + FrameBottomReserve);
                frames.Set(group, new Rect(left, top, right - left, bottom - top));
            }
        }
        foreach (var item in pinned) Place(item, item.Pin!.Value.X, item.Pin!.Value.Y);

        foreach (var item in items)
        {
            if (item.Pin is not null) continue;
            var (dx, dy) = offset.TryGetValue(item, out var shift) ? shift : new Pt(0, 0);
            var groups = ownedGroups[item];
            var minX = groups.Aggregate(CanvasMargin, (bound, group) => Math.Max(bound, group.Pad + clearance));
            var minY = groups.Aggregate(CanvasMargin, (bound, group) => Math.Max(bound, group.TopPad + clearance));
            var x = Math.Max(minX, item.X + dx);
            var y = Math.Max(minY, item.Y + dy);
            Interval BlockedBy(Rect other, AutoNode? group = null) => new(
                other.X - item.Width - clearance - (group?.Pad ?? 0),
                other.X + other.Width + clearance + (group?.Pad ?? 0),
                other.Y - item.Height - clearance - (group is not null ? FrameBottomReserve : 0),
                other.Y + other.Height + clearance + (group?.TopPad ?? 0));
            var basic = placed.Values.Concat(authoredGeometry).Select(box => BlockedBy(box)).ToList();
            var obstacles = new List<Interval>(basic);
            foreach (var (group, frame) in frames.Entries)
                if (!group.Members!.Has(item)) obstacles.Add(BlockedBy(frame));
            foreach (var group in groups)
            {
                var hasCurrent = frames.Has(group);
                var current = frames.Get(group);
                foreach (var (other, box) in placed.Entries)
                {
                    if (group.Members!.Has(other)) continue;
                    var excluded = BlockedBy(box, group);
                    if (!hasCurrent)
                    {
                        obstacles.Add(excluded);
                        continue;
                    }
                    // An expanding frame can stay separate only on an axis where it is
                    // separate already. If fixed members already cross the outsider, let
                    // validation describe that authored conflict.
                    var left = current.X + current.Width <= box.X;
                    var right = current.X >= box.X + box.Width;
                    var above = current.Y + current.Height <= box.Y;
                    var below = current.Y >= box.Y + box.Height;
                    if (!left && !right && !above && !below) continue;
                    obstacles.Add(new Interval(
                        left ? excluded.Left : double.NegativeInfinity,
                        right ? excluded.Right : double.PositiveInfinity,
                        above ? excluded.Top : double.NegativeInfinity,
                        below ? excluded.Bottom : double.PositiveInfinity));
                }
            }
            // Prefer a clear slot on the authored canvas. Retain the unbounded
            // fallback so genuinely impossible constraints still reach validation.
            // The outer bounds are those of the wrapped frame, not just the card.
            var (side, top, bottom) = fixedCanvasRecovery == "packing"
                ? (Js.MaxOf(groups.Select(group => group.Pad), 0), 0.0, groups.Count > 0 ? 20.0 : 0.0)
                : canvasInsets.TryGetValue(item, out var insets) ? insets : (0.0, 0.0, 0.0);
            var maxX = viewBox is not null ? viewBox[0] - item.Width - side : double.PositiveInfinity;
            var maxY = viewBox is not null ? viewBox[1] - item.Height - bottom : double.PositiveInfinity;
            var onCanvas = viewBox is not null && fixedCanvasRecovery != "packing" && fixedCanvasRecovery != "card-bounds";
            var lowerX = onCanvas ? side : minX;
            var lowerY = onCanvas ? top : minY;
            var position = NearestFreePosition(x, y, lowerX, lowerY, obstacles, maxX, maxY)
                ?? NearestFreePosition(x, y, lowerX, lowerY, basic, maxX, maxY)
                ?? (viewBox is not null ? NearestFreePosition(x, y, minX, minY, obstacles) : null)
                ?? (viewBox is not null ? NearestFreePosition(x, y, minX, minY, basic) : null) ?? new Pt(x, y);
            (item.X, item.Y) = (position.X, position.Y);
            Place(item, item.X, item.Y);
        }
    }

    // `automaticComponentPositions(arch, defaultSize = [120, 60], { fixedCanvasRecovery, balanceFanOut, .. })`: id to
    // `[x, y]`. `arch` is the placement input (`{ ...arch, components: [{ ...c, size }] }`); fixedCanvasRecovery is
    // undefined, 'card-bounds', 'insets' or 'packing'.
    public static JsMap<string, Pt> AutomaticComponentPositions(JsonObject arch, double[]? defaultSize = null,
        string? fixedCanvasRecovery = null, bool balanceFanOut = false, bool orderFrames = false, bool alternateAxis = false,
        bool medianOrder = false, bool compactLayers = false)
    {
        defaultSize ??= [DefaultComponentWidth, 60];
        var byId = new JsMap<string, AutoNode>();
        var index = 0;
        foreach (var node in arch["components"].AsArrayOrEmpty().Where(component => component.Truthy()))
        {
            var component = node as JsonObject;
            var size = component?["size"];
            var (width, height) = IsPoint(size) ? (size![0]!.D(), size[1]!.D()) : (defaultSize[0], defaultSize[1]);
            var pos = component?["pos"];
            byId.Set(component.Str("id") ?? "undefined", new AutoNode
            {
                Index = index++, Width = width, Height = height, Pin = IsPoint(pos) ? J.PtOf(pos) : null,
            });
        }
        if (byId.Values.All(item => item.Pin is not null))
        {
            var pins = new JsMap<string, Pt>();
            foreach (var (id, item) in byId.Entries) pins.Set(id, item.Pin!.Value);
            return pins;
        }
        var boundaries = arch["boundaries"].AsArrayOrEmpty().Where(boundary => boundary.Truthy()).OfType<JsonObject>().ToList();
        var root = BoundaryHierarchy(boundaries, byId)!;
        var connections = arch["connections"].AsArrayOrEmpty().Select(edge => edge as JsonObject).ToList();
        DistributeEdges(byId, connections);
        var meta = arch["meta"] as JsonObject;
        var allowParallel = !IsTruthy(meta, "viewBox") && byId.Values.All(item => item.Pin is null)
            && connections.All(edge => !IsTruthy(edge, "fromSide") && !IsTruthy(edge, "toSide") && !IsTruthy(edge, "via")
                && !IsTruthy(edge, "labelAt") && edge?["labelDx"] is null && edge?["labelDy"] is null && edge?["labelSegment"] is null
                && (!IsTruthy(edge, "route") || edge!.Str("route") == "auto"));
        var viewBox = IsPoint(meta?["viewBox"]) ? new[] { meta!["viewBox"]![0]!.D(), meta["viewBox"]![1]!.D() } : null;
        var unconstrained = allowParallel && !balanceFanOut
            && connections.All(edge => edge is null || (!edge.ContainsKey("channelX") && !edge.ContainsKey("channelY")));
        var orderTerminalSources = unconstrained && boundaries.Count == 0 && byId.Count >= 24 && byId.Count <= 40 && connections.Count <= 64;
        var completeHierarchy = !byId.Values.Any(item => item.HasOmittedBoundary);
        IdealPositions(root, allowParallel, viewBox, (arch.Str("qualityProfile") ?? meta.Str("quality_profile")) == "showcase",
            balanceRegions: unconstrained && boundaries.Count > 1 && completeHierarchy,
            new IslandOptions(BalanceFanOut: balanceFanOut, OrderTerminalSources: orderTerminalSources,
                OrderFrames: orderFrames && unconstrained && completeHierarchy && boundaries.Count > 0,
                AlternateAxis: alternateAxis, MedianOrder: medianOrder, CompactLayers: compactLayers));
        AvoidPinnedComponents(byId, connections, boundaries, viewBox, IsTruthy(meta, "quality_profile"),
            viewBox is not null ? fixedCanvasRecovery : null);
        var positions = new JsMap<string, Pt>();
        foreach (var (id, item) in byId.Entries) positions.Set(id, item.Pin ?? new Pt(item.X, item.Y));
        return positions;
    }
}
