using System.Text.Json.Nodes;

namespace Archify.Net;

// A card or an empty slot (`{}`, no id) of a placement grid.
sealed class GridCell(string? id, double x = 0, double y = 0)
{
    public readonly string? Id = id;
    public double X = x, Y = y;
    public GridCell Clone() => new(Id, X, Y);
}

// banded-frames.mjs at v3.5.0.
static class BandedFrames
{
    const double crossingCost = 46;

    // Fold and Sinks are null and Sides empty where upstream leaves them out.
    sealed record Plan(List<string> Core, List<List<string>> Peers, List<string> Above, List<string> Below, int Width,
        JsMap<string, JsSet<string>> Adjacent, List<List<string>>? Fold = null, List<List<string>>? Sinks = null, List<string>? Sides = null);

    static string From(JsonObject edge) => edge.Str("from")!;
    static string To(JsonObject edge) => edge.Str("to")!;

    // Fold a tall chain of disjoint frames into a grid, or line up clients
    // and downstream groups on opposite sides of their shared frame.
    // Leave nested frames and authored geometry to the existing placement.
    static Plan? FrameBands(ArchScene scene, IReadOnlyList<JsonObject> connections)
    {
        var boxes = scene.Boxes;
        var (widthPx, heightPx) = (scene.ViewBox[0], scene.ViewBox[1]);
        var groups = scene.Titles.Boundaries.Select(frame => frame.Wraps.ToList()).ToList();
        Js.Sort(groups, (a, b) => b.Count - a.Count);
        var members = groups.SelectMany(group => group).ToList();
        if (groups.Count == 0 || members.Count != members.Distinct().Count() || members.Any(id => !boxes.Has(id))) return null;
        var adjacent = new JsMap<string, JsSet<string>>();
        foreach (var id in boxes.Keys) adjacent.Set(id, []);
        foreach (var edge in connections)
        {
            var (from, to) = (From(edge), To(edge));
            if (from == to || !boxes.Has(from) || !boxes.Has(to)) return null;
            adjacent.Get(from)!.Add(to);
            adjacent.Get(to)!.Add(from);
        }
        var core = groups[0];
        if (groups.Count == 1 && core.Count is >= 4 and <= 10)
        {
            // Rank the inside of the frame together with its clients and stores.
            // Contracting it to a single vertex hides which paths share a sink.
            var clients = new List<string>();
            var targets = new List<string>();
            foreach (var (id, links) in adjacent.Entries)
            {
                if (core.Contains(id)) continue;
                if (links.Count == 0 || links.Any(peer => !core.Contains(peer))) return null;
                var receives = connections.Any(c => To(c) == id);
                if (receives && connections.Any(c => From(c) == id)) return null;
                (receives ? targets : clients).Add(id);
            }
            var shared = targets.Where(id => adjacent.Get(id)!.Count > 1).ToList();
            Js.Sort(shared, (a, b) => adjacent.Get(b)!.Count - adjacent.Get(a)!.Count);
            var sides = shared.Take(2).ToList();
            var rest = targets.Where(id => !sides.Contains(id)).ToList();
            var columns = Math.Max(Math.Max(clients.Count, rest.Count), (int)Math.Ceiling(Math.Sqrt(core.Count)));
            if (clients.Count == 0 || sides.Count == 0 || columns > 4 || columns >= core.Count) return null;
            return new(core, clients.Select(id => new List<string> { id }).ToList(), [], rest, columns, adjacent, Sides: sides);
        }
        if (core.Count <= 2 && heightPx > 880 && heightPx > widthPx * 1.35
            && boxes.Count is >= 7 and <= 14 && connections.Count <= boxes.Count + 3)
            return new(boxes.Keys.ToList(), [], [], [], (int)Math.Ceiling(Math.Sqrt(boxes.Count)), adjacent, Fold: groups);
        if (groups.Count is < 3 or > 6 || core.Count is < 4 or > 10 || groups[1].Count > 3) return null;
        var peers = groups.Skip(1).ToList();
        var front = peers.SelectMany(group => group).ToList();
        var width = Math.Max(front.Count, (int)Math.Ceiling(Math.Sqrt(1.2 * core.Count)));
        if (peers.Any(group => !group.Any(id => core.Any(adjacent.Get(id)!.Has)))) return null;
        if (core.Count <= width)
        {
            // The outer groups would dictate the width. A group that calls back
            // into the service needs access to the client side of the row.
            if (core.Count > 5 || members.Count != boxes.Count) return null;
            var clients = new List<List<string>>();
            var sinks = new List<List<string>>();
            foreach (var group in peers)
                (connections.Any(edge => group.Contains(From(edge)) && !group.Contains(To(edge))) ? clients : sinks).Add(group);
            var row = sinks.SelectMany(group => group).ToList();
            if (row.Count == 0 || clients.Count == 0 || Math.Max(row.Count, clients.Sum(group => group.Count)) > core.Count) return null;
            return new(core, clients, [], row, core.Count, adjacent, Sinks: sinks);
        }
        if (width > 5) return null;
        var above = new List<string>();
        var below = new List<string>();
        foreach (var id in boxes.Keys)
        {
            if (front.Contains(id) || core.Contains(id)) continue;
            (front.Any(adjacent.Get(id)!.Has) ? above : below).Add(id);
        }
        if (Math.Max(above.Count, below.Count) > width) return null;
        return new(core, peers, above, below, width, adjacent);
    }

    static double Side(GridCell a, GridCell b, GridCell p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    // Approximate the cost before routing. Count a blocked straight shot
    // separately from a true crossing. A detour around a third box has to
    // spend two extra turns even when it crosses no other connector.
    public static double GridCost(List<GridCell> cells, List<(GridCell From, GridCell To)> edges, bool fold = false)
    {
        double result = 0;
        for (var i = 0; i < edges.Count; i++)
        {
            var (a, b) = edges[i];
            var (dx, dy) = (Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            var distance = dx * 1.4 + dy;
            result += distance * 6 + distance * distance * 0.6 + (dx != 0 && dy != 0 ? 10 : 0);
            if (fold) result += (a.X > b.X ? 13 : 0) + (a.Y > b.Y ? 10 : 0);
            var near = 0.36 * Math.Sqrt(dx * dx + dy * dy);
            foreach (var p in cells)
            {
                if (p == a || p == b || (p.X - a.X) * (p.X - b.X) > 0 || (p.Y - a.Y) * (p.Y - b.Y) > 0) continue;
                var area = Math.Abs(Side(a, b, p));
                if (area == 0) result += 47;
                else if (area <= near) result += 18;
            }
            for (var j = 0; j < i; j++)
            {
                var (p, q) = edges[j];
                if (Side(a, b, p) * Side(a, b, q) < 0 && Side(p, q, a) * Side(p, q, b) < 0) result += crossingCost;
            }
        }
        return result;
    }

    // Compare complete orders without routing every swap. Consecutive moves
    // may cross a local minimum. Only expose new bests to the caller.
    public static IEnumerable<double> ImproveGrid(List<List<GridCell>> bands, Func<double> cost, int limit = 22)
    {
        var swaps = bands.SelectMany(row => row.SelectMany((a, i) => row.Skip(i + 1).Select(b => (a, b)))).ToList();
        void Exchange(int index)
        {
            var (a, b) = swaps[index];
            (a.X, b.X) = (b.X, a.X);
            (a.Y, b.Y) = (b.Y, a.Y);
        }
        var recent = new List<int>();
        var best = double.PositiveInfinity;
        for (var step = 0; step < limit; step++)
        {
            var low = double.PositiveInfinity;
            var chosen = -1;
            for (var pair = 0; pair < swaps.Count; pair++)
            {
                var (a, b) = swaps[pair];
                if (string.IsNullOrEmpty(a.Id) && string.IsNullOrEmpty(b.Id)) continue;
                Exchange(pair);
                var score = cost();
                Exchange(pair);
                if (score < low && (score < best || !recent.Contains(pair)))
                {
                    low = score;
                    chosen = pair;
                }
            }
            if (chosen < 0) break;
            Exchange(chosen);
            recent.Add(chosen);
            if (recent.Count > 5) recent.RemoveAt(0);
            if (low > best + 0.001) continue;
            best = low;
            yield return low;
        }
    }

    // Swap cells within a band, including its empty slots. Try both orientations
    // and rotate the initial degree order to escape local minima. Keep client
    // frames contiguous. Only the cheapest distinct grids reach the router.
    static List<JsMap<string, GridCell>> Orders(Plan plan, IReadOnlyList<JsonObject> connections)
    {
        var (width, adjacent, fold, sinks) = (plan.Width, plan.Adjacent, plan.Fold, plan.Sinks);
        var cells = new JsMap<string, GridCell>();
        foreach (var id in adjacent.Keys) cells.Set(id, new(id));
        var edges = connections.Select(c => (From: cells.Get(From(c))!, To: cells.Get(To(c))!)).ToList();
        var front = plan.Peers.SelectMany(group => group).ToList();
        var runs = sinks is not null ? [.. plan.Peers, .. sinks, front, plan.Below] : fold ?? plan.Peers;
        var groups = runs.Where(group => group.Count > 1).Select(group => group.Select(id => cells.Get(id)!).ToList()).ToList();
        var all = cells.Values.ToList();
        var entries = sinks is not null ? all.Where(c => !edges.Any(edge => edge.To == c)).ToList() : [];
        var variants = new JsMap<string, (double Score, JsMap<string, GridCell> Pos)>();
        List<GridCell> Layer(List<string> list) => Enumerable.Range(0, (list.Count + width - 1) / width * width)
            .Select(i => i < list.Count ? cells.Get(list[i])! : new GridCell(null)).ToList();
        var bands = new List<List<GridCell>> { Layer(plan.Above), Layer(front), Layer(plan.Core), Layer(plan.Below) };
        // Reserve the sides of the frame for the most heavily shared targets.
        // The paths inside the frame are free to approach them from either row.
        for (var i = 0; i < (plan.Sides?.Count ?? 0); i++)
        {
            var cell = cells.Get(plan.Sides![i])!;
            (cell.X, cell.Y) = (i > 0 ? width : -1, 2 + ((double)bands[2].Count / width - 1) / 2);
        }
        double Cost()
        {
            double penalty = 0;
            // Favor a left-hand entry, charging one crossing per displaced column.
            foreach (var entry in entries) penalty += crossingCost * entry.X;
            foreach (var group in groups)
            {
                if (fold is not null)
                {
                    var (a, b) = (group[0], group[1]);
                    penalty += 32 * (Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) - 1);
                    continue;
                }
                var xs = group.Select(c => c.X).ToList();
                if (Js.MaxOf(xs) - Js.MinOf(xs) >= group.Count) return double.PositiveInfinity;
            }
            return penalty + GridCost(all, edges, fold is not null);
        }
        int Degree(GridCell cell) => cell.Id is null ? 0 : adjacent.Get(cell.Id)!.Count;
        for (var pass = 0; pass < 12; pass++)
        {
            for (var index = 0; index < bands.Count; index++)
            {
                var row = bands[index];
                var shift = index == 1 ? 0 : pass / 2;
                if (index != 1)
                {
                    row = row.ToList();
                    Js.Sort(row, (a, b) => Degree(b) - Degree(a));
                }
                for (var i = 0; i < row.Count; i++)
                {
                    var c = row[(i + shift) % row.Count];
                    c.X = pass % 2 != 0 ? width - 1 - i % width : i % width;
                    c.Y = index + i / width + (index == 3 ? bands[2].Count / width - 1 : 0);
                }
            }
            foreach (var score in ImproveGrid(bands, Cost))
            {
                var key = string.Join(",", all.Select(c => Js.Num(c.X + c.Y * width)));
                if (variants.Has(key)) continue;
                var pos = new JsMap<string, GridCell>();
                foreach (var c in all) pos.Set(c.Id!, c.Clone());
                variants.Set(key, (score, pos));
            }
        }
        var ranked = variants.Values.ToList();
        Js.Sort(ranked, (a, b) => a.Score - b.Score);
        return ranked.Select(variant => variant.Pos).ToList();
    }

    public static JsMap<string, Box> PackGrid(JsMap<string, Box> boxes, JsMap<string, GridCell> positions, double gapX, double gapY)
    {
        var x = FrameSpine.Centers(boxes, positions.Entries.Select(entry => KeyValuePair.Create(entry.Key, entry.Value.X)), 0, gapX);
        var y = FrameSpine.Centers(boxes, positions.Entries.Select(entry => KeyValuePair.Create(entry.Key, entry.Value.Y)), 1, gapY);
        var moved = new JsMap<string, Box>();
        foreach (var (id, box) in boxes.Entries)
        {
            var cell = positions.Get(id)!;
            moved.Set(id, PlacementCandidates.Move(box, x.Get(cell.X) - box.Width / 2, y.Get(cell.Y) - box.Height / 2));
        }
        return moved;
    }

    static JsMap<string, Box> PackSharedTargets(JsMap<string, Box> boxes, JsMap<string, GridCell> pos, Plan plan)
    {
        var sides = plan.Sides!;
        var inner = new JsMap<string, Box>();
        foreach (var (id, box) in boxes.Entries) if (!sides.Contains(id)) inner.Set(id, box);
        var cells = new JsMap<string, GridCell>();
        foreach (var (id, cell) in pos.Entries) if (inner.Has(id)) cells.Set(id, cell);
        const double lane = 88;
        var moved = PackGrid(inner, cells, 8 * RoutingGeometry.READABLE_FRAME_GAP, lane);
        var cards = plan.Core.Select(id => moved.Get(id)!).ToList();
        var left = Js.MinOf(cards.Select(b => b.X));
        var right = Js.MaxOf(cards.Select(b => b.X + b.Width));
        var cy = (Js.MinOf(cards.Select(b => b.Cy)) + Js.MaxOf(cards.Select(b => b.Cy))) / 2;
        for (var i = 0; i < sides.Count; i++)
        {
            var box = boxes.Get(sides[i])!;
            moved.Set(sides[i], PlacementCandidates.Move(box, i > 0 ? right + lane : left - lane - box.Width, cy - box.Height / 2));
        }
        // Peers with one common endpoint can face separate ports on that card.
        foreach (var row in new[] { plan.Peers.SelectMany(group => group).ToList(), plan.Below })
        {
            if (row.Count < 2) continue;
            var anchors = row.SelectMany(id => plan.Adjacent.Get(id)!).Distinct().ToList();
            if (anchors.Count != 1) continue;
            const double gap = 4 * RoutingGeometry.READABLE_FRAME_GAP;
            var width = row.Aggregate(-gap, (sum, id) => sum + moved.Get(id)!.Width + gap);
            var x = moved.Get(anchors[0])!.Cx - width / 2;
            foreach (var id in row)
            {
                var box = moved.Get(id)!;
                moved.Set(id, PlacementCandidates.Move(box, x, box.Y));
                x += box.Width + gap;
            }
        }
        return moved;
    }

    // A single caller may face a side port instead of going through a title.
    static RouterOptions ReserveClientPorts(IReadOnlyList<JsonObject> connections, JsMap<string, Box> moved, List<string> above, HashSet<string> singles)
    {
        var reservedSides = new JsMap<JsonObject, Sides>();
        foreach (var c in connections)
        {
            var a = moved.Get(From(c))!;
            var b = moved.Get(To(c))!;
            if (a.Cx == b.Cx) continue;
            if (above.Contains(From(c)) && singles.Contains(To(c))) reservedSides.Set(c, new("bottom", a.Cx < b.Cx ? "left" : "right"));
            else if (above.Contains(To(c)) && singles.Contains(From(c))) reservedSides.Set(c, new(a.Cx < b.Cx ? "right" : "left", "bottom"));
        }
        return new RouterOptions(ReservedSides: reservedSides);
    }

    public static IEnumerable<FramePlan> FrameBandPlacements(ArchScene scene, IReadOnlyList<JsonObject> connections)
    {
        if (FrameBands(scene, connections) is not { } plan) yield break;
        var boxes = scene.Boxes;
        var candidates = Orders(plan, connections);
        var seen = new HashSet<string>();
        bool Repeated(JsMap<string, Box> moved) =>
            !seen.Add(string.Join("|", moved.Values.Select(box => Js.Num(box.Cx) + "," + Js.Num(box.Cy))));
        if (plan.Sides is not null)
        {
            foreach (var pos in candidates.Take(24))
            {
                var moved = PackSharedTargets(boxes, pos, plan);
                if (!Repeated(moved)) yield return new(moved, Sides: true);
            }
            yield break;
        }
        if (plan.Fold is not null || plan.Sinks is not null)
        {
            var split = plan.Sinks is not null;
            var spacing = split ? 8 * RoutingGeometry.READABLE_FRAME_GAP
                : Math.Min(112, Js.MaxOf(connections.Select(RoutingGeometry.HorizontalLabelClearance), 88));
            foreach (var pos in candidates.Take(24))
                yield return new(PackGrid(boxes, pos, spacing, split ? spacing : 84), Fold: plan.Fold is not null, Split: split);
            yield break;
        }
        var front = plan.Peers.SelectMany(group => group).ToList();
        var pitch = Js.MaxOf(boxes.Values.Select(b => b.Width)) + 5 * RoutingGeometry.READABLE_FRAME_GAP;
        var gap = Js.MaxOf(boxes.Values.Select(b => b.Height)) + 9 * RoutingGeometry.READABLE_FRAME_GAP;
        var singles = plan.Peers.Where(group => group.Count == 1).SelectMany(group => group).ToHashSet();
        foreach (var pos in candidates.Take(8))
        {
            foreach (var inset in new[] { false, true })
            {
                var moved = new JsMap<string, Box>();
                foreach (var (id, box) in boxes.Entries)
                {
                    var (x, y) = (pos.Get(id)!.X, pos.Get(id)!.Y);
                    if (plan.Above.Contains(id))
                    {
                        var xs = front.Where(plan.Adjacent.Get(id)!.Has).Select(peer => pos.Get(peer)!.X).ToList();
                        x = (Js.MinOf(xs) + Js.MaxOf(xs)) / 2;
                        if (xs.Count == 1 && inset) x += Math.Sign((plan.Width - 1) / 2.0 - x) / 2.0;
                    }
                    moved.Set(id, PlacementCandidates.Move(box, x * pitch - box.Width / 2, y * gap - box.Height / 2));
                }
                if (!Repeated(moved)) yield return new(moved, ReserveClientPorts(connections, moved, plan.Above, singles));
            }
        }
    }

    // A fold is useful only if it substantially reduces scrolling and keeps
    // every path clear. For a busy shared frame, require less ink as well as
    // fewer crossings, even if one more route needs a third or fourth bend.
    public static bool ImprovesFrameBands(CandidateEvaluation proposal, SceneMeasures baseline, int crossings, FramePlan plan, double originalHeight)
    {
        var (budget, spans, area, height) = (proposal.Budget, proposal.Spans, proposal.Area, proposal.Next.ViewBox[1]);
        if (proposal.Bends > baseline.Bends + 2) return false;
        // A single service row can use facing ports on both sides. Reject a
        // compact grid if it needs a perimeter route or leaves a busy junction.
        if (plan.Split && (crossings > 2 || budget.MaxBends > 2 || proposal.Bends > baseline.Bends)) return false;
        // Spend extra width only for a clear, shorter drawing with no long detours.
        if (plan.Sides && area > baseline.Area)
            return baseline.Crossings.Count >= 4 && crossings == 0 && budget.MaxBends <= 2
                && proposal.Bends < baseline.Bends && spans.Length <= baseline.Spans.Length * 0.8
                && height <= originalHeight && area <= baseline.Area * 1.25;
        if (plan.Fold)
            return crossings == 0 && budget.MaxBends <= 2 && height <= originalHeight * 0.75
                && area <= baseline.Area * 1.25 && spans.Length <= baseline.Spans.Length * 1.1 && spans.Longest <= 0.45;
        return baseline.Crossings.Count >= 4 && crossings <= Math.Ceiling(baseline.Crossings.Count / 3.0)
            && spans.Length <= baseline.Spans.Length * 0.8 && area <= baseline.Area
            && budget.MaxBends <= Math.Max(4, baseline.Budget.MaxBends)
            && budget.RoutesOverSuggestedStretch <= baseline.Budget.RoutesOverSuggestedStretch
            && budget.RoutesOverSuggestedBends <= baseline.Budget.RoutesOverSuggestedBends + 1;
    }
}
