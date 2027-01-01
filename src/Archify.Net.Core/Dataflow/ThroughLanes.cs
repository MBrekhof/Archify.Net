using System.Text.Json.Nodes;

namespace Archify.Net;

// through-lanes.mjs at v3.5.0.
internal static class ThroughLanes
{
    static readonly double Pitch = DataflowCompilation.Layout.RowTops[1] - DataflowCompilation.Layout.RowTops[0];
    const double Bend = 48, Crossing = 160;
    // As in orderStages, charge three crossings for an order inversion.
    // A displaced lane needs both an approach and a departure.
    const double Inversion = 3 * Crossing, Turn = 2 * Bend;
    static readonly int LastRow = DataflowCompilation.Layout.RowTops.Length - 1;

    sealed class Edge(int from, int to, int left, int right)
    {
        public readonly int From = from, To = to, Left = left, Right = right;
        // The lane laneCost chose last; it stays when a later call finds none.
        public double Lane = double.NaN;
        public int[] Obstacles = [];
        public Edge[] Vertical = [], Earlier = [];
    }

    // The stage solver sees the prefix on the left. Once both ends are
    // known, price a long flow on each free row or half-row it could use
    // all the way across. Account for the crossings on entry and exit too.
    static double LaneCost(Edge edge, double[] rows, bool reserve)
    {
        var (left, right, earlier) = (edge.Left, edge.Right, edge.Earlier);
        double a = rows[edge.From], b = rows[edge.To];
        var best = double.PositiveInfinity;
        for (var lane = -0.5; lane <= LastRow + 0.5; lane += 0.5)
        {
            var turns = (lane == a ? 0 : 2) + (lane == b ? 0 : 2);
            var cost = (Math.Abs(a - lane) + Math.Abs(b - lane)) * Pitch + turns * Turn;
            // A vertical fork consumes the half-row tracks at its branches.
            // Prefer an empty row or the outer gutters for passing traffic.
            if (reserve)
            {
                var between = lane != Math.Floor(lane);
                if (between && lane > 0 && lane < LastRow) continue;
                if (Array.Exists(earlier, other => other.Lane == lane)) continue;
                if (between && a != b) cost += Crossing;
            }
            if (cost >= best || Array.Exists(edge.Obstacles, i => rows[i] == lane)) continue;
            foreach (var side in edge.Vertical)
                if ((rows[side.From] - lane) * (rows[side.To] - lane) < 0) cost += reserve ? Crossing : Inversion;
            foreach (var other in earlier)
            {
                if (other.Lane == lane) cost += 2 * Crossing;
                int start = Math.Max(left, other.Left), end = Math.Min(right, other.Right);
                for (var i = start; i < end; i++)
                {
                    var p = i == left ? a : lane;
                    var q = i + 1 == right ? b : lane;
                    var x = i == other.Left ? rows[other.From] : other.Lane;
                    var y = i + 1 == other.Right ? rows[other.To] : other.Lane;
                    if ((p - x) * (q - y) < 0) cost += Inversion;
                }
            }
            if (cost < best)
            {
                best = cost;
                edge.Lane = lane;
            }
        }
        return best;
    }

    static bool CrowdedFork(List<Edge> vertical, List<Edge> longs)
    {
        if (vertical.Count < 3 || longs.Count < 2) return false;
        var branches = new Dictionary<int, HashSet<int>>();
        foreach (var edge in vertical)
        {
            if (!branches.TryGetValue(edge.From, out var targets)) branches[edge.From] = targets = [];
            targets.Add(edge.To);
            if (targets.Count >= 3 && longs.Count(other => other.Left < edge.Left && edge.Left < other.Right) >= 2) return true;
        }
        return false;
    }

    static Func<double[], double, double> ScoreGrid(List<List<int>> groups, List<Edge> vertical, List<Edge> adjacent, List<Edge> longs, bool reserve)
    {
        // An aligned transfer beside the fork must share a face with a
        // through path departing from (or arriving at) the same card.
        var branches = vertical.SelectMany(v => new[] { v.From, v.To }).ToHashSet();
        var shared = reserve ? adjacent.Where(edge =>
            (branches.Contains(edge.To) && longs.Any(e => e.From == edge.From))
            || (branches.Contains(edge.From) && longs.Any(e => e.To == edge.To))).ToList() : [];
        var pairs = new List<(Edge A, Edge B)>();
        for (var i = 0; i < adjacent.Count; i++)
            for (var j = 0; j < i; j++) if (adjacent[i].Left == adjacent[j].Left) pairs.Add((adjacent[i], adjacent[j]));
        for (var i = 0; i < longs.Count; i++)
        {
            var edge = longs[i];
            edge.Obstacles = [.. groups.Skip(edge.Left + 1).Take(edge.Right - edge.Left - 1).SelectMany(group => group)];
            edge.Vertical = [.. vertical.Where(v => v.Left > edge.Left && v.Left < edge.Right)];
            edge.Earlier = [.. adjacent.Concat(longs.Take(i)).Where(e => e.Right > edge.Left && e.Left < edge.Right)];
        }
        return (rows, limit) =>
        {
            var cost = 0.0;
            foreach (var edge in vertical)
            {
                double a = rows[edge.From], b = rows[edge.To];
                cost += Math.Abs(b - a) * Pitch + (a > b ? Bend : 0);
                foreach (var i in groups[edge.Left]) if ((rows[i] - a) * (rows[i] - b) < 0) cost += Inversion;
            }
            foreach (var edge in adjacent)
            {
                var span = Math.Abs(rows[edge.From] - rows[edge.To]);
                if (span != 0) cost += span * Pitch + 2 * Turn;
            }
            foreach (var edge in shared)
                if (rows[edge.From] == rows[edge.To]) cost += 2 * Crossing;
            foreach (var (a, b) in pairs)
            {
                double x = rows[a.From], y = rows[a.To], u = rows[b.From], v = rows[b.To];
                if ((x - u) * (y - v) < 0) cost += Inversion;
                else if ((a.From == b.From || a.To == b.To) && (x - y) * (u - v) > 0) cost += Crossing;
            }
            foreach (var edge in longs)
            {
                if (cost >= limit) break;
                cost += LaneCost(edge, rows, reserve);
            }
            return cost;
        };
    }

    // A swap of two nodes (`B` set) or a move of one to `Row` within its group.
    sealed record Move(int A, int? B, double Row, List<int>? Group);

    // Try moves within one stage, including unused slots. A short tabu
    // list permits a temporary regression without immediately undoing it.
    static double[]? Explore(double[] rows, List<List<int>> groups, Func<double[], double, double> score)
    {
        var moves = new List<Move>();
        foreach (var group in groups)
        {
            for (var i = 0; i < group.Count; i++)
                for (var j = 0; j < i; j++) moves.Add(new(group[i], group[j], 0, null));
            if (group.Count <= LastRow)
                foreach (var a in group) for (var row = 0; row <= LastRow; row++) moves.Add(new(a, null, row, group));
        }
        var freeAt = rows.Select(_ => new int[LastRow + 1]).ToArray();
        var best = score(rows, double.PositiveInfinity);
        double[]? order = null;
        for (var step = 0; step < 20; step++)
        {
            (int A, int? B, double From, double To)? next = null;
            var lowest = double.PositiveInfinity;
            foreach (var (a, b, row, group) in moves)
            {
                if (group is not null && group.Exists(i => rows[i] == row)) continue;
                double from = rows[a], to = b is { } peer ? rows[peer] : row;
                rows[a] = to;
                if (b is { } swapped) rows[swapped] = from;
                var cost = score(rows, lowest);
                rows[a] = from;
                if (b is { } restored) rows[restored] = to;
                if (cost >= lowest || (cost >= best && (freeAt[a][(int)to] > step || (b is { } tabu && freeAt[tabu][(int)from] > step)))) continue;
                next = (a, b, from, to);
                lowest = cost;
            }
            if (next is not { } move) break;
            freeAt[move.A][(int)move.From] = step + 4;
            rows[move.A] = move.To;
            if (move.B is { } other)
            {
                freeAt[other][(int)move.To] = step + 4;
                rows[other] = move.From;
            }
            if (lowest < best)
            {
                best = lowest;
                order = [.. rows];
            }
        }
        return order;
    }

    public static IEnumerable<List<JsonObject>> ThroughLaneOrders(RenderContext ctx, IReadOnlyList<JsonObject> nodes, DataflowDoc dataflow, bool reserve = false)
    {
        var groups = dataflow.Stages.Select(_ => new List<int>()).ToList();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < nodes.Count; i++)
        {
            index[nodes[i].Id()] = i;
            groups[(int)nodes[i].Stage()].Add(i);
        }
        List<Edge> vertical = [], adjacent = [], longs = [];
        foreach (var flow in dataflow.Flows)
        {
            if (!index.TryGetValue(flow.From(), out var a) || !index.TryGetValue(flow.To(), out var b) || a == b) continue;
            var (from, to) = nodes[a].Stage() <= nodes[b].Stage() ? (a, b) : (b, a);
            int left = (int)nodes[from].Stage(), right = (int)nodes[to].Stage();
            (left == right ? vertical : left + 1 == right ? adjacent : longs).Add(new(from, to, left, right));
        }
        if (longs.Count == 0) yield break;
        if (reserve && !CrowdedFork(vertical, longs)) yield break;
        var score = ScoreGrid(groups, vertical, adjacent, longs, reserve);
        if (Explore([.. nodes.Select(node => node.Row())], groups, score) is not { } plan) yield break;
        // End slots, label clearance, and rounded turns break mirror symmetry.
        yield return nodes.Select((node, i) => StageRows.WithRow(ctx, node, plan[i])).ToList();
        yield return nodes.Select((node, i) => StageRows.WithRow(ctx, node, LastRow - plan[i])).ToList();
    }
}
