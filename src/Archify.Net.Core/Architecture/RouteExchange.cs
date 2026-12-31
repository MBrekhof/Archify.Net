using System.Text.Json.Nodes;

namespace Archify.Net;

// `{ left, top, right, bottom }`: a card, a frame border, a segment of a path (Forward, Vertical, Tip) or a caption slot
// (VerticalTrackGap, Cost). A class: upstream sets the extra keys on the same object.
sealed class LaneRect(double left, double top, double right, double bottom)
{
    public double Left = left, Top = top, Right = right, Bottom = bottom;
    public bool Forward, Vertical, Tip;
    public double VerticalTrackGap, Cost;
}

// One path of a relationship with the caption slots it leaves; Slot is the chosen one (null: no caption).
sealed record RouteChoice(double Cost, List<Pt> Points, List<LaneRect> Segments, List<LaneRect?> Slots, LaneRect Bounds, LaneRect? Slot = null, double Score = 0);

// A relationship in the plan: `{ edge, label, paired, routes, choice, index }`.
sealed class PlannedEdge
{
    public required JsonObject Edge { get; init; }
    public CaptionStation? Label { get; init; }
    public bool Paired { get; init; }
    public required List<RouteChoice> Routes { get; set; }
    public RouteChoice? Choice { get; set; }
    public int Index { get; set; }
}

// route-exchange.mjs at v3.5.0: gives every relationship one of its paths, so that they cross and crowd each other least.
static class RouteExchange
{
    public const double CrossingCost = 130;
    public const double BendCost = 12;

    // All segments and caption boxes use the same bounds, including zero-width
    // verticals and zero-height horizontals.
    public static bool Near(LaneRect a, LaneRect b, double gap) =>
        a.Left < b.Right + gap && a.Right + gap > b.Left && a.Top < b.Bottom + gap && a.Bottom + gap > b.Top;

    static bool CrowdsCaption(LaneRect segment, LaneRect slot) => Near(segment, slot, segment.Vertical ? slot.VerticalTrackGap : 6);

    static double Interference(RouteChoice route, RouteChoice other)
    {
        // The widest exclusion is between two arrowheads. A caption can
        // extend beyond the surrounding route, so check it independently.
        var slot = other.Slot;
        if (!Near(route.Bounds, other.Bounds, 13) && (slot is null || !Near(route.Bounds, slot, slot.VerticalTrackGap))) return 0;
        double cost = 0;
        foreach (var a in route.Segments)
        {
            if (slot is not null && CrowdsCaption(a, slot)) return double.PositiveInfinity;
            // The bounds enclose every segment, so a segment clear of them is clear of each one.
            if (!Near(a, other.Bounds, 13)) continue;
            foreach (var b in other.Segments)
            {
                if (a.Vertical == b.Vertical)
                {
                    if (Near(a, b, a.Tip && b.Tip ? 13 : 9)) return double.PositiveInfinity;
                    continue;
                }
                if (!Near(a, b, 9)) continue;
                // Cross only on straight sections, away from ports and elbows.
                var (x, y) = a.Vertical ? (a, b) : (b, a);
                if (x.Left - y.Left < 10 || y.Right - x.Left < 10 || y.Top - x.Top < 10 || x.Bottom - y.Top < 10) return double.PositiveInfinity;
                cost += CrossingCost;
            }
        }
        return cost;
    }

    static bool Blocked(LaneRect slot, RouteChoice other) =>
        (other.Slot is not null && Near(slot, other.Slot, 6))
            || (Near(slot, other.Bounds, slot.VerticalTrackGap) && other.Segments.Any(s => CrowdsCaption(s, slot)));

    sealed record Alternative(RouteChoice Choice, double Score, List<PlannedEdge> Clashes);

    // Keep the cheapest placement for each set of displaced neighbors. During
    // initial assignment prefer a free path. During an exchange the caller
    // can price the actual replacement for the displaced path.
    static List<Alternative> Replacements(PlannedEdge edge, List<PlannedEdge> plan, HashSet<PlannedEdge> pinned, int limit, bool exchange = false)
    {
        var alternatives = new JsMap<string, Alternative>();
        var peers = plan.Where(p => !ReferenceEquals(p, edge) && p.Choice is not null).ToList();
        double penalty = exchange ? 0 : 1000;
        var best = double.PositiveInfinity;
        foreach (var r in edge.Routes)
        {
            if (r.Cost >= best) break;
            if (Displaced(r) is var (cost, lost) && lost is not null) TrySlots(r, cost, lost);
        }
        if (!exchange && alternatives.Get("") is { } free) return [free];
        var sorted = alternatives.Values.ToList();
        Js.Sort(sorted, (a, b) => a.Score - b.Score);
        return sorted;

        // The peers this path pushes away; null when there are too many or the path costs more than the best.
        (double Cost, List<PlannedEdge>? Lost) Displaced(RouteChoice r)
        {
            var cost = r.Cost;
            var lost = new List<PlannedEdge>();
            foreach (var peer in peers)
            {
                var value = Interference(r, peer.Choice!);
                if (!double.IsFinite(value))
                {
                    if (lost.Count >= limit || pinned.Contains(peer)) return (cost, null);
                    lost.Add(peer);
                    cost += penalty;
                }
                else cost += value;
                if (cost >= best) return (cost, null);
            }
            return (cost, lost);
        }

        void TrySlots(RouteChoice r, double cost, List<PlannedEdge> lost)
        {
            foreach (var slot in r.Slots)
            {
                var score = cost + (slot?.Cost ?? 0);
                if (score >= best) break;
                var clashes = lost;
                if (slot is not null && !ClearSlot(slot, lost, ref clashes, ref score)) continue;
                var key = string.Join('-', clashes.Select(e => e.Index));
                if (score < (alternatives.Get(key)?.Score ?? double.PositiveInfinity))
                {
                    alternatives.Set(key, new(r with { Slot = slot }, score, clashes));
                    if (clashes.Count == 0) best = score;
                }
            }
        }

        bool ClearSlot(LaneRect slot, List<PlannedEdge> lost, ref List<PlannedEdge> clashes, ref double score)
        {
            foreach (var peer in peers)
            {
                if (!Blocked(slot, peer.Choice!) || lost.Contains(peer)) continue;
                if (clashes.Count >= limit || pinned.Contains(peer)) return false;
                if (ReferenceEquals(clashes, lost)) clashes = [.. lost];
                clashes.Add(peer);
                score += penalty;
                if (score >= best) return false;
            }
            return true;
        }
    }

    static double Price(RouteChoice route, List<PlannedEdge> peers, double ceiling = double.PositiveInfinity)
    {
        var cost = route.Cost + (route.Slot?.Cost ?? 0);
        foreach (var p in peers)
        {
            cost += Interference(route, p.Choice!);
            if (cost >= ceiling) break;
        }
        return cost;
    }

    static List<RouteChoice> Options(PlannedEdge edge, List<PlannedEdge> peers, double ceiling)
    {
        var result = new List<RouteChoice>();
        foreach (var route in edge.Routes)
        {
            if (route.Cost >= ceiling) break;
            var cost = Price(route, peers, ceiling);
            if (cost >= ceiling) continue;
            var count = 0;
            foreach (var slot in route.Slots)
            {
                var score = cost + (slot?.Cost ?? 0);
                if (score >= ceiling) break;
                if (slot is not null && peers.Any(p => Blocked(slot, p.Choice!))) continue;
                result.Add(route with { Slot = slot, Score = score });
                if (++count >= 2) break;
            }
            if (result.Count >= 96) break;
        }
        Js.Sort(result, (a, b) => a.Score - b.Score);
        return result[..Math.Min(48, result.Count)];
    }

    // One path cannot exchange ports with a neighbor without first colliding
    // with it. Compare the two paths together against all other fixed peers.
    static void Untangle(List<PlannedEdge> plan)
    {
        for (var pass = 0; pass < 2; pass++)
        {
            var changed = false;
            for (var i = 0; i < plan.Count; i++)
                for (var j = 0; j < i; j++)
                {
                    var (a, b) = (plan[i], plan[j]);
                    var cross = Interference(a.Choice!, b.Choice!);
                    if (cross == 0) continue;
                    var peers = plan.Where(p => !ReferenceEquals(p, a) && !ReferenceEquals(p, b)).ToList();
                    var best = Price(a.Choice!, peers) + Price(b.Choice!, peers) + cross;
                    var left = Options(a, peers, best - b.Routes[0].Cost);
                    var right = Options(b, peers, best - a.Routes[0].Cost);
                    foreach (var x in left)
                    {
                        if (right.Count == 0 || x.Score + right[0].Score >= best) break;
                        foreach (var y in right)
                        {
                            if (x.Score + y.Score >= best) break;
                            var score = x.Score + y.Score + Interference(x, y);
                            if (score >= best || (x.Slot is not null && Blocked(x.Slot, y))) continue;
                            a.Choice = x;
                            b.Choice = y;
                            best = score;
                            changed = true;
                        }
                    }
                }
            if (!changed) break;
        }
    }

    // Another path can occupy the only port that avoids a crossing or an
    // excursion outside a frame. Include the detour in the cost of staying put.
    static void ShiftNeighbor(PlannedEdge edge, List<PlannedEdge> plan, HashSet<PlannedEdge> pinned)
    {
        var previous = edge.Choice!;
        var peers = plan.Where(p => !ReferenceEquals(p, edge)).ToList();
        var current = Price(previous, peers);
        // A diagonal can push a direct link to the corners or force a reply
        // onto a detour. Try trading ports even without a crossing.
        var threshold = previous.Points.Count == 2 || edge.Paired ? BendCost : CrossingCost;
        if (current < edge.Routes[0].Cost + threshold) return;
        foreach (var (choice, _, clashes) in Replacements(edge, plan, pinned, 1, true).Take(5))
        {
            if (clashes.Count == 0) continue;
            var peer = clashes[0];
            var rest = peers.Where(p => !ReferenceEquals(p, peer)).ToList();
            var before = current + Price(peer.Choice!, rest);
            var @base = Price(choice, rest);
            if (@base + peer.Routes[0].Cost >= before) continue;
            edge.Choice = choice;
            var next = Replacements(peer, plan, pinned, 0).FirstOrDefault();
            if (next is not null && @base + next.Score < before)
            {
                peer.Choice = next.Choice;
                return;
            }
            edge.Choice = previous;
        }
    }

    // `neighbors`: the number of relationships at each card. Reorders `plan`.
    public static bool AssignRoutes(List<PlannedEdge> plan, Func<string, int> neighbors)
    {
        // Route the most constrained hub connections first. Bound the *total*
        // number of retries, including every branch of a failed port exchange.
        double Rank(PlannedEdge p) => JsMath.Cbrt(p.Routes.Count) / ((double)neighbors(p.Edge.Str("from")!) * neighbors(p.Edge.Str("to")!));
        static int Emphasis(PlannedEdge p) => p.Edge.Str("variant") == "emphasis" ? 1 : 0;
        Js.Sort(plan, (a, b) => Rank(a) - Rank(b) is var rank && rank != 0 ? rank : Emphasis(b) - Emphasis(a));
        for (var i = 0; i < plan.Count; i++) plan[i].Index = i;
        var budget = Math.Min(240, plan.Count * 10);
        var pinned = new HashSet<PlannedEdge>();
        bool Assign(PlannedEdge edge, int depth)
        {
            var limit = depth < 2 ? 2 : depth < 5 ? 1 : 0;
            var list = Replacements(edge, plan, pinned, limit);
            if (list.Count == 0) return false;
            if (list[0].Clashes.Count == 0)
            {
                edge.Choice = list[0].Choice;
                return true;
            }
            var previous = plan.Select(e => e.Choice).ToList();
            foreach (var (choice, _, clashes) in list.Take(depth > 1 ? 3 : 7))
            {
                if (budget <= 0) break;
                budget--;
                edge.Choice = choice;
                pinned.Add(edge);
                foreach (var p in clashes) p.Choice = null;
                var success = clashes.All(p => Assign(p, depth + 1));
                pinned.Remove(edge);
                if (success) return true;
                for (var i = 0; i < plan.Count; i++) plan[i].Choice = previous[i];
            }
            return false;
        }
        if (!plan.All(edge => Assign(edge, 0))) return false;
        // Revisit earlier decisions once their neighbors have been assigned.
        for (var pass = 0; pass < 3; pass++)
        {
            // Untangle and shift once right after initial placement so a constrained
            // hub edge resolves a crossing by nudging a peer instead of pushing an
            // earlier direct edge onto a detour during pass 0.
            if (pass is 0 or 2)
            {
                Untangle(plan);
                foreach (var edge in plan) ShiftNeighbor(edge, plan, pinned);
            }
            plan.Reverse();
            foreach (var edge in plan) edge.Choice = Replacements(edge, plan, pinned, 0)[0].Choice;
        }
        return true;
    }
}
