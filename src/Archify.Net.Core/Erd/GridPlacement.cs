using System.Text.Json.Nodes;

namespace Archify.Net;

// A measured table or type without a position. A class: the order of two equal boxes is found by reference.
public sealed class GridItem(string id, double width, double height, string? tag = null)
{
    public string Id { get; } = id;
    public double Width { get; } = width;
    public double Height { get; } = height;
    public string? Tag { get; } = tag;
}

// A compiled drawing that SelectGridPlan compares.
public interface IGridCandidate
{
    bool AutomaticGridFits();
    GridRoutes? InspectRoutes();
    int GridConflicts();
}

// erd/grid-placement.mjs at v3.5.0: cells for a diagram without any position, for the erd and class renderers.
public static class GridPlacement
{
    // The Class and ER schemas admit rows and columns 0 through 12. A partial placement still belongs to the author,
    // including a single coordinate.
    public const int MAX_GRID_BANDS = 13;
    const int HUB_DEGREE = 4;

    sealed record Link(int From, int To, double? Gap, bool Generalization);

    // The router treats any via array as a complete path, even if it is empty.
    public static JsonObject WithoutEmptyVia(JsonObject edge)
    {
        if (edge["via"] is not JsonArray { Count: 0 }) return edge;
        var automatic = (JsonObject)edge.DeepClone();
        automatic.Remove("via");
        return automatic;
    }

    static List<JsonObject> Relationships(JsonObject diagram) => diagram["relationships"].AsArrayOrEmpty().OfType<JsonObject>().ToList();

    public static bool HasViewBox(JsonObject diagram)
    {
        var viewBox = (diagram["meta"] as JsonObject)?["viewBox"];
        return viewBox.Truthy();
    }

    static bool FreeGrid(JsonObject diagram, IReadOnlyList<JsonObject> boxes) =>
        !HasViewBox(diagram) && boxes.Count is > 0 and <= MAX_GRID_BANDS * MAX_GRID_BANDS
        && boxes.All(box => !box.ContainsKey("pos"))
        && Relationships(diagram).All(edge => !RoutingGeometry.HasAuthoredRouteGeometry(WithoutEmptyVia(edge))
            && !Geometry.HasAuthoredLabelPlacement(edge) && GridCrossings.FreeSides(edge));

    public static bool NeedsGridPlacement(JsonObject diagram, IReadOnlyList<JsonObject> boxes) =>
        boxes.All(box => !box.ContainsKey("row") && !box.ContainsKey("col")) && FreeGrid(diagram, boxes);

    // The original grid remains authoritative. Offer a single verified alternative only when a full set of cells is the only
    // geometry the author would release.
    public static void OfferGridRepair(JsonObject diagram, string collection, IReadOnlyList<Diagnostic> errors, Func<IReadOnlyList<RepairChange>, bool> verify)
    {
        var boxes = diagram[collection].AsArrayOrEmpty().OfType<JsonObject>().ToList();
        static bool Integer(JsonObject box, string field) => box.Num(field) is { } value && double.IsInteger(value);
        if (!GridCrossings.CanSearchGrid(boxes.Count, Relationships(diagram).Count) || !FreeGrid(diagram, boxes)
            || !boxes.All(box => Integer(box, "row") && Integer(box, "col"))
            || errors.Any(issue => !issue.Code.StartsWith("composition/", StringComparison.Ordinal) || issue.Evidence["verifiedRepair"].Truthy())) return;
        if (errors.FirstOrDefault(issue => issue.Code == "composition/proper-crossing") is not { } crossing) return;
        List<RepairChange> changes = [.. boxes.SelectMany((_, index) => new[] { "row", "col" }.Select(field => RepairChange.Remove($"/{collection}/{index}/{field}")))];
        if (!verify(changes)) return;
        ReferenceRepair.AddVerifiedSceneRepair(diagram, [crossing], "optional-grid-placement", changes,
            $"If every grid cell is flexible, use automatic placement for all {collection}. To remove row and col, ");
    }

    // Compare complete drawings, including markers and labels, only when the estimated best arrangement still has a problem.
    // If none passes, the ordinary validator reports the best estimate's actual errors.
    public static T SelectGridPlan<T>(IReadOnlyList<List<PlacedCell>> placements, Func<List<PlacedCell>, T> compile, Func<T?>? retry = null,
        Func<T?>? fallback = null) where T : class, IGridCandidate
    {
        T? best = null;
        double fewest = double.PositiveInfinity, conflicts = double.PositiveInfinity;
        T? TryAlternate(Func<T?>? build)
        {
            var next = build?.Invoke();
            if (next?.AutomaticGridFits() != true) return null;
            // Count all visible crossings, even at branches with a common end.
            if (next.InspectRoutes() is not { Crossings: 0 } routes) return null;
            if (double.IsPositiveInfinity(fewest)) return next;
            var previous = best!.InspectRoutes()!;
            return routes.Bends <= previous.Bends && routes.MaxBends <= previous.MaxBends ? next : null;
        }
        for (var index = 0; index < placements.Count; index++)
        {
            // If both leading estimates fail, try a different search before routing more permutations of the same grid.
            if (index == 2 && retry is not null && double.IsPositiveInfinity(fewest))
            {
                var alternate = TryAlternate(retry);
                retry = null;
                if (alternate is not null) return alternate;
            }
            var candidate = compile(placements[index]);
            if (placements.Count == 1) return candidate;
            best ??= candidate;
            if (!candidate.AutomaticGridFits()) continue;
            var crossings = candidate.InspectRoutes()?.Crossings ?? double.PositiveInfinity;
            if (crossings > fewest) continue;
            var obstacles = candidate.GridConflicts();
            if (crossings < fewest || obstacles < conflicts)
            {
                fewest = crossings;
                conflicts = obstacles;
                best = candidate;
            }
            if (fewest == 0 && conflicts == 0) break;
        }
        // Reserve the narrower grid for layouts that still fail or cross.
        return fewest != 0 ? TryAlternate(retry) ?? TryAlternate(fallback) ?? best! : best!;
    }

    static List<Link> IndexedEdges(IReadOnlyList<GridItem> boxes, IReadOnlyList<JsonObject> relationships, Func<JsonObject, double>? labelGap = null)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        for (var i = 0; i < boxes.Count; i++) ids[boxes[i].Id] = i;
        int Index(JsonObject edge, string end) => edge.Str(end) is { } id && ids.TryGetValue(id, out var i) ? i : -1;
        return relationships.Select(edge => new Link(Index(edge, "from"), Index(edge, "to"), labelGap?.Invoke(edge),
            edge.Str("kind") is "realization" or "inheritance")).Where(link => link.From >= 0 && link.To >= 0 && link.From != link.To).ToList();
    }

    sealed record Seed(List<int> Order, bool CentreHubs = false);

    // Stable breadth-first orders put disconnected components together and give hubs a chance to sit on either side of their
    // neighbours.
    static List<Seed> InitialOrders(int count, List<Link> links)
    {
        var input = Enumerable.Range(0, count).ToList();
        var neighbours = input.Select(_ => new List<int>()).ToList();
        foreach (var (from, to, _, _) in links)
        {
            neighbours[from].Add(to);
            neighbours[to].Add(from);
        }
        double ByDegree(int a, int b) => neighbours[b].Count - neighbours[a].Count;
        var seen = new List<int>();
        var found = new bool[count];
        var roots = input.ToList();
        Js.Sort(roots, ByDegree);
        foreach (var root in roots)
        {
            if (found[root]) continue;
            var start = seen.Count;
            seen.Add(root);
            found[root] = true;
            // `seen` from here on is the queue of this component.
            for (var at = start; at < seen.Count; at++)
            {
                // In place: the depth-first walk below reads the sorted lists.
                Js.Sort(neighbours[seen[at]], ByDegree);
                foreach (var next in neighbours[seen[at]])
                {
                    if (found[next]) continue;
                    found[next] = true;
                    seen.Add(next);
                }
            }
        }
        List<Seed> orders = [new(input), new(seen), new([.. seen.AsEnumerable().Reverse()])];
        if (links.Count >= count && GridCrossings.CanSearchGrid(count, links.Count))
        {
            // Depth first keeps chains close when a breadth-first layer is crowded with unrelated leaves.
            var visited = new JsSet<int>();
            void Visit(int i)
            {
                if (visited.Has(i)) return;
                visited.Add(i);
                foreach (var next in neighbours[i]) Visit(next);
            }
            foreach (var i in seen) Visit(i);
            orders.Add(new([.. visited], CentreHubs: true));
        }
        return orders;
    }

    delegate double Cost(List<int> order, double cutoff = double.PositiveInfinity);

    // Compare cells cheaply before doing actual port, marker and label work. A crossed pair costs more than several diagonal
    // links, and putting a supertype below its children costs more than any one crossing. The order of the additions decides
    // the last bit of the sum, and with it which order wins.
    static Cost GridCost(IReadOnlyList<GridItem> boxes, List<Link> links, ErGrid grid, int cols, int rows, double widthLimit,
        bool centreHubs = false, double sameRowPenalty = 110, bool clusterHubs = false)
    {
        var (x, y, degree) = (new int[boxes.Count], new int[boxes.Count], new int[boxes.Count]);
        var (widths, heights) = (new double[cols], new double[rows]);
        var gaps = links.Any(link => link.Gap is { } gap && gap != 0) ? new double[cols - 1] : null;
        var children = new JsMap<int, List<int>>();
        var pairs = new List<(int, int)>();
        for (var i = 0; i < links.Count; i++)
        {
            var (from, to, _, generalization) = links[i];
            degree[from]++;
            degree[to]++;
            if (generalization)
            {
                if (!children.Has(to)) children.Set(to, []);
                children.Get(to)!.Add(from);
            }
            for (var j = 0; j < i; j++)
            {
                var other = links[j];
                if (from != other.From && from != other.To && to != other.From && to != other.To) pairs.Add((i, j));
            }
        }
        var busy = links.Select(link => clusterHubs && degree[link.From] >= HUB_DEGREE && degree[link.To] >= HUB_DEGREE).ToArray();
        var families = children.Entries.Where(entry => entry.Value.Count >= 2).ToList();
        // Each link's ends and bounds, refreshed per order for the crossing pass.
        var ends = new double[links.Count * 8];
        var stepCost = clusterHubs ? 4 : 2.5;
        var turnCost = clusterHubs ? 10 : 5.5;
        return (order, cutoff) =>
        {
            Array.Clear(heights);
            Array.Clear(widths);
            double cost = 0;
            for (int slot = 0, col = 0, row = 0; slot < order.Count; slot++, col++)
            {
                if (col == cols)
                {
                    col = 0;
                    row++;
                }
                var i = order[slot];
                if (i < 0) continue;
                x[i] = col;
                y[i] = row;
                widths[col] = Math.Max(widths[col], boxes[i].Width);
                heights[row] = Math.Max(heights[row], boxes[i].Height);
                cost += Math.Abs(i - slot) * 0.01;
                if (centreHubs && degree[i] >= 4)
                    cost += (Math.Abs(2 * col - cols + 1) + Math.Abs(2 * row - rows + 1)) * Math.Min(5, degree[i] - 2);
            }
            if (gaps is not null)
            {
                Array.Fill(gaps, grid.GapX);
                foreach (var (from, to, gap, _) in links)
                {
                    if (gap is { } room && room != 0 && Math.Abs(x[from] - x[to]) == 1)
                    {
                        var index = Math.Min(x[from], x[to]);
                        gaps[index] = Math.Max(gaps[index], room);
                    }
                }
            }
            double gapSum = 0, widthSum = 0, heightSum = 0;
            if (gaps is not null) foreach (var gap in gaps) gapSum += gap;
            foreach (var w in widths) widthSum += w;
            foreach (var h in heights) heightSum += h;
            var width = grid.OriginX + 24 + (gaps is not null ? gapSum : (cols - 1) * grid.GapX) + widthSum;
            var height = grid.OriginY + 58 + (rows - 1) * grid.GapY + heightSum;
            cost += Math.Max(0, width - widthLimit) * 1.5 + Math.Max(0, height - width * 0.76) * 0.035
                + width * height / 90000 + (order.Count - boxes.Count) * 1.5;
            // Every term is non-negative, so a partial sum past the cutoff is final.
            if (cost >= cutoff) return cost;
            for (var l = 0; l < links.Count; l++)
            {
                var (from, to, _, general) = links[l];
                int x1 = x[from], y1 = y[from], x2 = x[to], y2 = y[to];
                int dx = x2 - x1, dy = y2 - y1;
                int across = Math.Abs(dx), down = Math.Abs(dy);
                var distance = across + down;
                // A long connection between two busy types competes with the branches at both ends. Prefer short links and
                // direct approaches.
                if (busy[l]) cost += 2 * stepCost * distance;
                cost += distance * stepCost + (across != 0 && down != 0 ? turnCost : 0) + 3 * (Math.Max(0, across - 1) + Math.Max(0, down - 1));
                if ((across == 0 || down == 0) && distance > 1)
                {
                    var step = dx != 0 ? Math.Sign(dx) : Math.Sign(dy) * cols;
                    var start = y1 * cols + x1;
                    for (var j = 1; j < distance; j++) if (order[start + j * step] >= 0) cost += 17;
                }
                if (general) cost += (dy > 0 ? 110 + dy * 18 : dy == 0 ? sameRowPenalty : 0) + across * 1.5;
                else cost += (dx < 0 ? 0.25 : 0) + (dy < 0 ? 0.18 : 0);
                if (cost >= cutoff) return cost;
                var e = l * 8;
                ends[e] = x1;
                ends[e + 1] = y1;
                ends[e + 2] = x2;
                ends[e + 3] = y2;
                ends[e + 4] = Math.Min(x1, x2);
                ends[e + 5] = Math.Max(x1, x2);
                ends[e + 6] = Math.Min(y1, y2);
                ends[e + 7] = Math.Max(y1, y2);
            }
            foreach (var (parent, group) in families)
            {
                double first = rows, last = 0, sum = 0;
                foreach (var child in group)
                {
                    first = Math.Min(y[child], first);
                    last = Math.Max(y[child], last);
                    sum += x[child];
                }
                cost += 18 * (last - first) + Math.Abs(sum / group.Count - x[parent]) * 10;
            }
            // Crossings can only add cost. During a swap trial skip the remaining pairs as soon as the candidate cannot beat
            // the best order so far.
            if (cost >= cutoff) return cost;
            foreach (var (left, right) in pairs)
            {
                int p = left * 8, q = right * 8;
                // Segments that properly cross always have overlapping bounds.
                if (ends[p + 5] < ends[q + 4] || ends[q + 5] < ends[p + 4] || ends[p + 7] < ends[q + 6] || ends[q + 7] < ends[p + 6]) continue;
                double ax = ends[p], ay = ends[p + 1], bx = ends[p + 2], by = ends[p + 3];
                double cx = ends[q], cy = ends[q + 1], dx = ends[q + 2], dy = ends[q + 3];
                if (((bx - ax) * (cy - ay) - (by - ay) * (cx - ax)) * ((bx - ax) * (dy - ay) - (by - ay) * (dx - ax)) < 0
                    && ((dx - cx) * (ay - cy) - (dy - cy) * (ax - cx)) * ((dx - cx) * (by - cy) - (dy - cy) * (bx - cx)) < 0)
                {
                    cost += 38;
                    if (cost >= cutoff) return cost;
                }
            }
            return cost;
        };
    }

    static void Improve(List<int> order, Cost cost, Func<int, int, bool>? canSwap = null)
    {
        var best = cost(order);
        for (var pass = 0; pass < 6; pass++)
        {
            var changed = false;
            for (var a = 0; a < order.Count; a++)
            {
                var partner = a;
                for (var b = a + 1; b < order.Count; b++)
                {
                    if (canSwap is not null && !canSwap(order[a], order[b])) continue;
                    (order[a], order[b]) = (order[b], order[a]);
                    var next = cost(order, best);
                    (order[a], order[b]) = (order[b], order[a]);
                    if (next < best - 0.0001)
                    {
                        best = next;
                        partner = b;
                    }
                }
                if (a != partner)
                {
                    (order[a], order[partner]) = (order[partner], order[a]);
                    changed = true;
                }
            }
            if (!changed) break;
        }
    }

    static List<PlacedCell> AssignCells(List<int> order, int cols)
    {
        var cells = new PlacedCell[order.Count(index => index >= 0)];
        for (var slot = 0; slot < order.Count; slot++) if (order[slot] >= 0) cells[order[slot]] = new(slot / cols, slot % cols);
        return [.. cells];
    }

    // A greedy swap can't free two occupied lanes if the first move costs more than it saves. Use a short tabu search: allow
    // uphill moves, but keep the two moved types in place for the next two steps.
    static List<int> ExploreSwaps(List<int> order, Cost cost)
    {
        var freeAt = new Dictionary<int, int>();   // lookup only
        bool Held(int item, int step) => freeAt.TryGetValue(item, out var free) && free > step;
        var best = order.ToList();
        var lowest = cost(order);
        for (var step = 0; step < 64; step++)
        {
            int left = -1, right = -1;
            var value = double.PositiveInfinity;
            for (var a = 0; a < order.Count; a++)
            {
                if (Held(order[a], step)) continue;
                for (var b = a + 1; b < order.Count; b++)
                {
                    if (order[a] == order[b] || Held(order[b], step)) continue;
                    (order[a], order[b]) = (order[b], order[a]);
                    var next = cost(order, value);
                    (order[a], order[b]) = (order[b], order[a]);
                    if (next < value - 0.0001) (left, right, value) = (a, b, next);
                }
            }
            if (left < 0) break;
            foreach (var i in new[] { order[left], order[right] }) if (i >= 0) freeAt[i] = step + 3;
            (order[left], order[right]) = (order[right], order[left]);
            if (value < lowest)
            {
                lowest = value;
                best = order.ToList();
            }
        }
        Improve(best, cost);
        return best;
    }

    static double WidthLimit(double font) => font * DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX;

    public static List<PlacedCell>? CompactGridPlacement(IReadOnlyList<GridItem> boxes, IReadOnlyList<JsonObject> relationships, ErGrid grid,
        double minimumFont, bool clusterHubs = false)
    {
        var count = boxes.Count;
        if (relationships.Count < count || !GridCrossings.CanSearchGrid(count, relationships.Count)) return null;
        var degree = new Dictionary<string, (int Total, int Outgoing)>(StringComparer.Ordinal);   // lookup only
        foreach (var box in boxes) degree[box.Id] = default;
        if (degree.Count != count) return null;
        foreach (var edge in relationships)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            if (from == to || !degree.ContainsKey(from) || !degree.ContainsKey(to)) return null;
            degree[from] = (degree[from].Total + 1, degree[from].Outgoing + 1);
            degree[to] = (degree[to].Total + 1, degree[to].Outgoing);
        }
        // Long labels can crowd out the fourth column between two hubs. Only explore a narrower arrangement if a link joins
        // two busy types.
        var columns = Math.Min(4, (int)Math.Ceiling(Math.Sqrt(count)));
        if (clusterHubs && (columns <= 3 || !relationships.Any(edge =>
            degree[edge.Str("from")!].Total >= HUB_DEGREE && degree[edge.Str("to")!].Total >= HUB_DEGREE))) return null;
        // Put hubs and the largest types first so declaration order doesn't choose which side of a busy corridor gets the
        // most space.
        var sorted = boxes.ToList();
        Js.Sort(sorted, (a, b) =>
        {
            var (left, right) = (degree[a.Id], degree[b.Id]);
            if (right.Total != left.Total) return right.Total - left.Total;
            if (right.Outgoing != left.Outgoing) return right.Outgoing - left.Outgoing;
            return b.Height != a.Height ? b.Height - a.Height : b.Width - a.Width;
        });
        var links = IndexedEdges(sorted, relationships);
        Js.Sort(links, (a, b) => a.From != b.From ? a.From - b.From : a.To - b.To);
        var cols = clusterHubs ? 3 : columns;
        var rows = count / cols + 1;   // leave at least one empty slot
        var order = InitialOrders(count, links)[1].Order;
        while (order.Count < rows * cols) order.Add(-1);
        // A subtype may temporarily pass beside its parent during a swap, but the finished plan must still have every parent
        // above its children.
        var cost = GridCost(sorted, links, grid, cols, rows, WidthLimit(minimumFont), centreHubs: true, sameRowPenalty: 8, clusterHubs: clusterHubs);
        var cells = CentreParents(AssignCells(ExploreSwaps(order, cost), cols), links);
        if (links.Any(link => link.Generalization && cells[link.From].Row <= cells[link.To].Row)) return null;
        return boxes.Select(box => cells[sorted.IndexOf(box)]).ToList();
    }

    // With an even number of siblings the centre of a hierarchy can be between two columns. Only span columns still empty in
    // the parent row.
    static List<PlacedCell> CentreParents(List<PlacedCell> cells, List<Link> links)
    {
        var children = new JsMap<int, List<PlacedCell>>();
        foreach (var (from, to, _, generalization) in links)
        {
            if (!generalization) continue;
            if (!children.Has(to)) children.Set(to, []);
            children.Get(to)!.Add(cells[from]);
        }
        foreach (var (parent, group) in children.Entries)
        {
            var cell = cells[parent];
            if (group.Count < 2 || group[0].Row <= cell.Row || !group.All(c => c.Row == group[0].Row)) continue;
            var centre = (group.Min(child => child.Col) + group.Max(child => child.Col)) / 2;
            if (Math.Abs(centre - cell.Col) == 0.5 && !cells.Any(c => c != cell && c.Row == cell.Row
                && Math.Floor(c.Col) <= Math.Ceiling(centre) && Math.Ceiling(c.Col) >= Math.Floor(centre))) cell.Col = centre;
        }
        return cells;
    }

    // `list.splice(1, 0, ...list.splice(list.indexOf(item), 1))`
    static void MoveToSecond<T>(List<T> list, T item) where T : class
    {
        list.RemoveAt(list.IndexOf(item));
        list.Insert(Math.Min(1, list.Count), item);
    }

    sealed class Ranked(int cols, double value, List<int> order)
    {
        public int Cols { get; } = cols;
        public double Value { get; } = value;
        public List<int> Order { get; } = order;
    }

    static List<List<PlacedCell>> DomainCandidates(IReadOnlyList<GridItem> boxes, List<Link> links, ErGrid grid, int minCols, int maxCols,
        double widthLimit, bool search)
    {
        var candidates = new JsMap<string, Ranked>();
        bool CanSwap(int a, int b) => a >= 0 && b >= 0 && boxes[a].Tag == boxes[b].Tag;
        foreach (var (order, cols) in DomainPlacement.DomainOrders(boxes.Select(box => box.Tag).ToList(), minCols, maxCols, MAX_GRID_BANDS, search))
        {
            if (!search) return [AssignCells(order, cols)];
            var cost = GridCost(boxes, links, grid, cols, order.Count / cols, widthLimit);
            Improve(order, cost, CanSwap);
            candidates.Set($"{cols}:{string.Join(',', order)}", new(cols, cost(order), order));
        }
        var ranked = candidates.Values.ToList();
        Js.Sort(ranked, (a, b) => a.Value - b.Value);
        if (ranked.Find(item => item.Cols != ranked[0].Cols) is { } alternate && alternate.Value <= ranked[0].Value + 100) MoveToSecond(ranked, alternate);
        return ranked.Take(8).Select(item => AssignCells(item.Order, item.Cols)).ToList();
    }

    // Two hubs with many shared peers need a channel on each side of the peers. Keep their own row clear for a direct
    // relationship. Private branches stay in their hub's column, outside the shared corridors.
    static IEnumerable<List<PlacedCell>> PairedHubGrids(int count, List<Link> links)
    {
        if (count > MAX_GRID_BANDS || links.Count < count) yield break;
        var neighbours = Enumerable.Range(0, count).Select(_ => new JsSet<int>()).ToList();
        foreach (var (from, to, _, _) in links)
        {
            neighbours[from].Add(to);
            neighbours[to].Add(from);
        }
        var hubs = Enumerable.Range(0, count).ToList();
        Js.Sort(hubs, (a, b) => neighbours[b].Count - neighbours[a].Count);
        hubs = hubs.Take(2).ToList();
        var shared = Enumerable.Range(0, count).Where(i => hubs.All(hub => neighbours[hub].Has(i))).ToList();
        if (shared.Count < 3) yield break;
        var row = (int)Math.Ceiling(shared.Count / 2.0);
        var cells = new PlacedCell?[count];
        for (var i = 0; i < shared.Count; i++) cells[shared[i]] = new(i < row ? i : i + 1, 1);
        for (var i = 0; i < hubs.Count; i++) cells[hubs[i]] = new(row, i * 2);
        foreach (var direction in new[] { 1, -1 })
        {
            var grid = (PlacedCell?[])cells.Clone();
            foreach (var hub in hubs)
            {
                List<int> queue = [hub];
                var next = row;
                for (var at = 0; at < queue.Count; at++)
                {
                    foreach (var id in neighbours[queue[at]])
                    {
                        if (grid[id] is not null) continue;
                        next += direction;
                        grid[id] = new(next, cells[hub]!.Col);
                        queue.Add(id);
                    }
                }
            }
            if (grid.All(cell => cell is { Row: >= 0 and < MAX_GRID_BANDS })) yield return [.. grid.Select(cell => cell!)];
        }
    }

    sealed record Candidate(int Cols, double Value, List<PlacedCell> Cells, int Inverted, bool CentreHubs);

    public static List<List<PlacedCell>> PlacementCandidates(IReadOnlyList<GridItem> boxes, IReadOnlyList<JsonObject> relationships, ErGrid grid,
        double minimumFont, double? maximumFont = null, Func<JsonObject, double>? labelGap = null)
    {
        var count = boxes.Count;
        var links = IndexedEdges(boxes, relationships, labelGap);
        var seeds = InitialOrders(count, links);
        var widths = boxes.Select(box => box.Width).ToList();
        var (narrow, wide) = (WidthLimit(minimumFont), WidthLimit(maximumFont ?? minimumFont));
        var minCols = (int)Math.Ceiling(count / (double)MAX_GRID_BANDS);
        var maxCols = Math.Min(Math.Min(count, 5), (int)Math.Ceiling(Math.Sqrt(count * 1.75)));
        var search = GridCrossings.CanSearchGrid(count, links.Count);
        var tags = boxes.Select(box => box.Tag).Where(tag => !string.IsNullOrEmpty(tag)).ToList();
        if (tags.Distinct().Count() < tags.Count)
        {
            var placements = DomainCandidates(boxes, links, grid, minCols, Math.Max(minCols, maxCols), narrow, search);
            if (placements.Count > 0) return placements;
        }
        // Keep pairwise search bounded. Large catalogues retain adjacent components and the same measured grid without paying
        // for a swap search.
        if (!search)
        {
            var cols = Math.Max(minCols, Math.Min(4, Math.Floor((narrow - grid.OriginX - 24 + grid.GapX) / (Js.MaxOf(widths) + grid.GapX))));
            return [AssignCells(seeds[1].Order, (int)cols)];
        }
        var candidates = new List<Candidate>();
        for (var cols = minCols; cols <= maxCols; cols++)
        {
            if (cols == 1 && (count > 4 || links.Count >= count) && !links.All(link => link.Generalization)) continue;
            var leastWidth = grid.OriginX + 24 + Js.MaxOf(widths) + (cols - 1) * (grid.GapX + Js.MinOf(widths));
            if (cols > Math.Max(2, minCols) && leastWidth > wide) continue;
            var rowsNeeded = (int)Math.Ceiling(count / (double)cols);
            var spareRow = links.Count >= count && count % cols == 0;
            for (var rows = rowsNeeded; rows <= Math.Min(MAX_GRID_BANDS, rowsNeeded + (spareRow ? 1 : 0)); rows++)
            {
                var cost = GridCost(boxes, links, grid, cols, rows, narrow);
                foreach (var seed in seeds)
                {
                    List<int> order = [.. seed.Order, .. Enumerable.Repeat(-1, rows * cols - count)];
                    // Explore a second objective on the chain order only. Rank the resulting layout on the same scale as the
                    // three other orders.
                    Improve(order, seed.CentreHubs ? GridCost(boxes, links, grid, cols, rows, narrow, centreHubs: true) : cost);
                    var value = cost(order);
                    var cells = CentreParents(AssignCells(order, cols), links);
                    var inverted = links.Count(link => link.Generalization && cells[link.From].Row <= cells[link.To].Row);
                    candidates.Add(new(cols, value, cells, inverted, seed.CentreHubs));
                }
            }
        }
        Js.Sort(candidates, (a, b) => a.Inverted != b.Inverted ? a.Inverted - b.Inverted : a.Value - b.Value);
        // A later equal layout replaces the earlier one in its place.
        var byCells = new JsMap<string, Candidate>();
        foreach (var item in candidates) byCells.Set(string.Join(';', item.Cells.Select(cell => $"{Js.Num(cell.Row)},{Js.Num(cell.Col)}")), item);
        var unique = byCells.Values.ToList();
        var ranked = unique.Where(item => item.Inverted == unique[0].Inverted).ToList();
        var ordinary = ranked.Where(item => !item.CentreHubs).ToList();
        var best = ordinary.Count > 0 ? ordinary[0] : ranked[0];
        if (ordinary.Find(item => item.Cols != best.Cols) is { } alternate) MoveToSecond(ordinary, alternate);
        var choices = ordinary.Take(4).ToList();
        if (ranked.Find(item => item.CentreHubs) is { } balanced) choices.Insert(Math.Min(balanced.Value < best.Value ? 0 : 1, choices.Count), balanced);
        var options = choices.Select(item => item.Cells).ToList();
        if (labelGap is not null) options.AddRange(PairedHubGrids(count, links));
        var cyclic = links.Count >= count && !links.Any(link => link.Generalization);
        // Rotating a cyclic or dense grid can expose a free port for the longest return without changing neighbours. Never
        // invert a hierarchy.
        if (cyclic)
        {
            var lastRow = Js.MaxOf(best.Cells.Select(cell => cell.Row));
            options.Add(best.Cells.Select(cell => new PlacedCell(lastRow - cell.Row, best.Cols - 1 - cell.Col)).ToList());
        }
        // A wide middle channel gives dense two-bank graphs an alternative to weaving through intermediate tables. Fold each
        // bank's last peer onto the opposite side so the long return links can use the outside faces.
        if (count % 2 == 0 && count >= 4 && cyclic)
        {
            var half = count / 2;
            var sum = grid.OriginX;
            for (var i = 0; i < half; i++) sum = sum + Math.Max(widths[i], widths[count - i - 1]) + grid.GapX;
            if (sum <= wide)
            {
                var cells = boxes.Select((_, i) => i < half ? new PlacedCell(0, i) : new PlacedCell(2, count - i - 1)).ToList();
                (cells[half - 1], cells[half]) = (cells[half], cells[half - 1]);
                options.Add(cells);
            }
        }
        return options;
    }
}
