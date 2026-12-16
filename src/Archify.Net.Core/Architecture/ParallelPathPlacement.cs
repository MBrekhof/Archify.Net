namespace Archify.Net;

// parallel-path-placement.mjs at v3.3.5.
static class ParallelPathPlacement
{
    static readonly (int X, int Y) Before = (-1, 0);
    static readonly (int X, int Y) Above = (0, -1);
    static readonly (int X, int Y) After = (1, 0);
    static readonly (int X, int Y) Below = (0, 1);
    static readonly (int Depth, int Offset)[] BranchSlots = [(1, 0), (1, 1), (1, -1), (0, 1), (0, -1), (1, 2), (1, -2)];

    static string Key(double x, double y) => $"{Js.Num(x)}:{Js.Num(y)}";

    static double RelationshipWeight(AutoEdge edge) => edge.Variant == "emphasis" ? 2 : edge.Variant == "dashed" ? 0.25 : 1;

    static double PathDirection(List<AutoNode> path, Dictionary<AutoNode, Dictionary<AutoNode, double>> scores)
    {
        double Score(AutoNode from, AutoNode to) => scores.TryGetValue(from, out var byTarget) && byTarget.TryGetValue(to, out var score) ? score : 0;
        double total = 0;
        for (var index = 1; index < path.Count; index += 1)
        {
            var previous = path[index - 1];
            var current = path[index];
            total += Score(previous, current) - Score(current, previous);
        }
        return total;
    }

    static (List<List<AutoNode>> Paths, JsSet<AutoNode> Core)? FindParallelPaths(List<AutoNode> items, List<AutoEdge> edges,
        Dictionary<AutoNode, List<AutoNode>> neighbors)
    {
        // Peel off branches to expose the 2-core. Two degree-three junctions joined
        // by three routes can share a primary axis without forcing a crossover.
        var core = new JsSet<AutoNode>();
        foreach (var item in items) core.Add(item);
        var degree = items.ToDictionary(item => item, item => neighbors[item].Count);
        var leaves = items.Where(item => degree[item] < 2).ToList();
        for (var i = 0; i < leaves.Count; i++)
        {
            var leaf = leaves[i];
            core.Delete(leaf);
            foreach (var adjacent in neighbors[leaf])
            {
                if (!core.Has(adjacent)) continue;
                var remaining = degree[adjacent] - 1;
                degree[adjacent] = remaining;
                if (remaining == 1) leaves.Add(adjacent);
            }
        }
        var poles = core.Where(item => degree[item] > 2).ToList();
        // Keep a few ranks around one loop. Ordinary diamonds and larger rings
        // retain the layered layout, which uses fewer lanes for those shapes.
        var simpleCycle = poles.Count == 0 && core.Count >= 5 && core.Count <= 8
            && items.Count > core.Count && items.Count <= 18
            && items.All(item => item.Parent?.Members is null);
        if (simpleCycle)
        {
            var outgoing = core.ToDictionary(item => item, _ => 0.0);
            foreach (var edge in edges)
            {
                if (!core.Has(edge.From) || !core.Has(edge.To)) continue;
                var weight = RelationshipWeight(edge);
                outgoing[edge.From] = outgoing[edge.From] + weight;
                outgoing[edge.To] = outgoing[edge.To] - weight;
            }
            var byFlow = core.ToList();
            Js.Sort(byFlow, (a, b) => Js.Or(Js.Or(outgoing[b] - outgoing[a],
                neighbors[b].Count - neighbors[a].Count), a.Index - b.Index));
            var first = byFlow[0];
            var cycle = new List<AutoNode> { first };
            var next = neighbors[first].First(core.Has);
            while (next != first)
            {
                var prior = cycle[^1];
                cycle.Add(next);
                next = neighbors[next].First(item => item != prior && core.Has(item));
            }
            var opposite = cycle.Count / 2.0;
            var ends = new List<AutoNode> { cycle[(int)Math.Floor(opposite)], cycle[(int)Math.Ceiling(opposite)] };
            Js.Sort(ends, (a, b) => Js.Or(outgoing[a] - outgoing[b], a.Index - b.Index));
            poles.Add(first);
            poles.Add(ends[0]);
        }
        else if (poles.Count != 2 || poles.Any(item => degree[item] != 3)) return null;

        var (start, end) = (poles[0], poles[1]);
        var paths = new List<List<AutoNode>>();
        foreach (var branch in neighbors[start].Where(core.Has).ToList())
        {
            var next = branch;
            var path = new List<AutoNode> { start };
            while (next != end)
            {
                if (next == start) return null;
                var former = path[^1];
                path.Add(next);
                next = neighbors[next].First(item => item != former && core.Has(item));
            }
            paths.Add([.. path, end]);
        }
        return (paths, core);
    }

    static JsMap<double, double> LabelRankOffsets(JsMap<AutoNode, (double X, double Y)> sites, HashSet<string> occupied,
        List<AutoEdge> edges, bool vertical, double pitch)
    {
        // The vertical pitch already leaves at least 42px for a 14px label.
        // Account for the transposed packing coordinates when the island rotates.
        var axis = vertical ? 1 : 0;
        var size = vertical ? "height" : "width";
        static double At((double X, double Y) site, int index) => index == 0 ? site.X : site.Y;
        var slots = new Dictionary<double, List<(double Left, double Deficit)>>();
        double first = 0;
        double last = 0;
        foreach (var site in sites.Values)
        {
            first = Math.Min(first, At(site, axis));
            last = Math.Max(last, At(site, axis));
        }
        foreach (var edge in edges)
        {
            if (!edge.Label) continue;
            var from = sites.Get(edge.From);
            var to = sites.Get(edge.To);
            var lane = At(from, 1 - axis);
            if (lane != At(to, 1 - axis) || At(from, axis) == At(to, axis)) continue;
            var left = Math.Min(At(from, axis), At(to, axis));
            var right = Math.Max(At(from, axis), At(to, axis));
            var gap = (right - left) * pitch - (edge.From[size] + edge.To[size]) / 2;
            var deficit = RoutingGeometry.HorizontalLabelClearance(edge.Conn) - gap;
            if (deficit <= 0) continue;
            var clear = true;
            for (var rank = left + 1; rank < right && clear; rank += 1)
                clear = !occupied.Contains(vertical ? Key(lane, rank) : Key(rank, lane));
            if (!clear) continue;
            if (!slots.ContainsKey(right)) slots[right] = [];
            slots[right].Add((left, deficit));
        }

        var offsets = new JsMap<double, double>();
        double shift = 0;
        for (var rank = first; rank <= last; rank += 1)
        {
            // Share any space already inserted between the endpoints. Keep ranks
            // in order and put the remaining deficit immediately before the target rank.
            if (slots.TryGetValue(rank, out var pending))
                foreach (var (left, deficit) in pending) shift = Math.Max(shift, offsets.Get(left) + deficit);
            offsets.Set(rank, shift);
        }
        return offsets;
    }

    public static AutoLayout? LayOutParallelPaths(List<AutoNode> items, List<AutoEdge> edges,
        Dictionary<AutoNode, List<AutoNode>> neighbors, bool vertical)
    {
        if (items.Count < 4 || items.Count > 64 || items.Any(item => item.Children is not null)) return null;
        if (FindParallelPaths(items, edges, neighbors) is not { } result) return null;
        var (paths, core) = result;
        var scores = new Dictionary<AutoNode, Dictionary<AutoNode, double>>();
        foreach (var edge in edges)
        {
            if (!core.Has(edge.From) || !core.Has(edge.To)) continue;
            if (!scores.TryGetValue(edge.From, out var fromScores)) scores[edge.From] = fromScores = [];
            var weight = RelationshipWeight(edge);
            fromScores[edge.To] = fromScores.GetValueOrDefault(edge.To) + weight;
        }
        var direction = paths.ToDictionary(path => path, path => PathDirection(path, scores));
        var flow = paths.Aggregate(0.0, (sum, path) => sum + direction[path]) < 0 ? -1 : 1;
        if (flow < 0) foreach (var path in paths) path.Reverse();
        Js.Sort(paths, (a, b) => Js.Or(a.Count - b.Count, flow * (direction[b] - direction[a])));
        int[] lanes = paths.Count == 3 ? [0, -1, 1] : [-1, 1];
        var start = paths[0][0];
        var end = paths[0][^1];
        var xLength = paths.Max(path => path.Count - 1);
        var sites = new JsMap<AutoNode, (double X, double Y)>();
        var occupied = new HashSet<string>();
        void Place(AutoNode item, double x, double y)
        {
            sites.Set(item, (x, y));
            occupied.Add(Key(x, y));
        }
        Place(start, 0, 0);
        Place(end, xLength, 0);
        for (var index = 0; index < paths.Count; index++)
        {
            var path = paths[index];
            var lane = lanes[index];
            for (var i = 0; i < path.Count - 2; i++)
            {
                var x = Js.Round((double)(i + 1) * xLength / (path.Count - 1));
                Place(path[i + 1], x, lane);
            }
        }

        // Put branches on the outer sides of the parallel paths. Place a branch
        // with descendants first so it has room to continue straight.
        var branchQueue = core.Select(item => (Item: item,
            Outward: item == start ? Before : item == end ? After : sites.Get(item).Y > 0 ? Below : Above)).ToList();
        for (var q = 0; q < branchQueue.Count; q++)
        {
            var (item, (dx, dy)) = branchQueue[q];
            var (x, y) = sites.Get(item);
            var children = neighbors[item].Where(adjacent => !sites.Has(adjacent)).ToList();
            Js.Sort(children, (a, b) => Js.Or(neighbors[b].Count - neighbors[a].Count, a.Index - b.Index));
            foreach (var child in children)
            {
                for (var tier = 0; !sites.Has(child); tier += 1)
                {
                    foreach (var (depth, offset) in BranchSlots)
                    {
                        var distance = tier + depth;
                        var candidateX = x + dx * distance - dy * offset;
                        var candidateY = y + dy * distance + dx * offset;
                        if (occupied.Contains(Key(candidateX, candidateY))) continue;
                        Place(child, candidateX, candidateY);
                        var outward = distance == 0 ? (-dy * Math.Sign(offset), dx * Math.Sign(offset)) : (dx, dy);
                        branchQueue.Add((child, outward));
                        break;
                    }
                }
            }
        }

        var width = Js.MaxOf(items.Select(item => item.Width));
        var height = Js.MaxOf(items.Select(item => item.Height));
        var xGap = vertical ? 42 : 60;
        var yGap = vertical ? 56 : 62;
        var offsets = LabelRankOffsets(sites, occupied, edges, vertical, vertical ? height + yGap : width + xGap);
        double left = 0;
        double top = 0;
        double right = 0;
        double bottom = 0;
        foreach (var (item, (x, y)) in sites.Entries)
        {
            item.X = x * (width + xGap) - item.Width / 2 + (vertical ? 0 : offsets.Get(x));
            item.Y = y * (height + yGap) - item.Height / 2 + (vertical ? offsets.Get(y) : 0);
            left = Math.Min(left, item.X);
            top = Math.Min(top, item.Y);
            right = Math.Max(right, item.X + item.Width);
            bottom = Math.Max(bottom, item.Y + item.Height);
        }
        foreach (var item in items) item.X -= left;
        return new AutoLayout { Items = items, Width = right - left, Height = bottom - top, Top = top, Parallel = paths.Count == 3 };
    }
}
