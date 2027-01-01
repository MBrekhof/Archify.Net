using System.Text.Json.Nodes;

namespace Archify.Net;

// assignStageRows' `{ baseline, ordered, unshifted, alternative, distribute }`; null is an absent key or upstream's undefined.
internal sealed record StageRowPlan(List<JsonObject> Baseline, List<JsonObject>? Ordered = null)
{
    public List<JsonObject>? Unshifted { get; init; }
    public Func<List<JsonObject>?>? Alternative { get; init; }
    public Func<List<JsonObject>?>? Distribute { get; init; }
}

// stage-rows.mjs at v3.5.0: rows for nodes authored without one. The visit order is copied exactly (plan trap): which
// assignment wins at the maxSearchStates limit depends on it.
internal static class StageRows
{
    const int MaxSearchStates = 2048;
    const int MaxPlacementProbes = 4;
    static double NodeGap => DataflowCompilation.Layout.NodeGap;
    static double[] RowTops => DataflowCompilation.Layout.RowTops;

    // A measured candidate box: measureNode's `{ ...node, row, width, height, cx, cy, x, y }`, the fields this module reads.
    sealed record Slot(string Id, double? Stage, double? Row, double X, double Y, double Width, double Height)
    {
        public Rect Rect => new(X, Y, Width, Height);
    }

    sealed record Failure(int Index, List<Slot> Others);

    sealed class Span(double left, double right, List<int> indices)
    {
        public double Left = left, Right = right;
        public List<int> Indices = indices;
    }

    // :12 sameSlot.
    static bool SameSlot(Slot a, Slot b) => a.Stage == b.Stage && a.Row == b.Row;

    // `{ ...node, row }` or `{ ...node, row, yOffset }`: a fresh object with the keys appended (or replaced in place); the
    // brand mark travels with it. A null offset leaves the node's own.
    internal static JsonObject WithRow(RenderContext ctx, JsonObject node, double? row, double? yOffset = null)
    {
        var copy = node.DeepClone().AsObject();
        copy["row"] = row is { } r ? JsonValue.Create(r) : null;
        if (yOffset is { } offset) copy["yOffset"] = offset;
        ctx.Brands.CopyMark(node, copy);
        return copy;
    }

    // :14-40 placementGroups. Independent stages need no backtracking across one another. Use the horizontal extent of the
    // movable boxes to group stages that can interact.
    static List<List<int>> PlacementGroups(JsMap<double, List<int>> stages, List<Slot>?[] candidates)
    {
        var spans = new List<Span>();
        foreach (var indices in stages.Values)
        {
            var movable = indices.Where(i => candidates[i] is not null).ToList();
            if (movable.Count == 0) continue;
            double left = double.PositiveInfinity, right = double.NegativeInfinity;
            foreach (var i in movable)
            {
                var first = candidates[i]![0];
                left = Math.Min(left, first.X);
                right = Math.Max(right, first.X + first.Width);
            }
            spans.Add(new(left, right, movable));
        }
        var groups = new List<Span>();
        Js.Sort(spans, (a, b) => a.Left - b.Left);
        foreach (var span in spans)
        {
            var last = groups.Count > 0 ? groups[^1] : null;
            if (last is not null && span.Left < last.Right + NodeGap)
            {
                last.Right = Math.Max(last.Right, span.Right);
                last.Indices = [.. last.Indices, .. span.Indices];
            }
            else groups.Add(span);
        }
        return groups.Select(group => { var sorted = group.Indices; Js.Sort(sorted, (a, b) => a - b); return sorted; }).ToList();
    }

    sealed class ForkRank(string id, double? stage)
    {
        public readonly string Id = id;
        public readonly double? Stage = stage;
        public bool Main;
        public readonly HashSet<ForkRank> Incoming = [], Outgoing = [];
    }

    // A three-way vertical fork or a shortcut over a two-step chain needs
    // a bypass. Seed independent cards before the fork, then sources before
    // sinks, so declaration order cannot choose the main path's direct port.
    static Func<int, int, double>? VerticalForkOrder(IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> flows)
    {
        var rank = nodes.Select(node => new ForkRank(node.Str("id") ?? "undefined", node.Num("stage"))).ToList();
        var links = new Dictionary<string, ForkRank>(StringComparer.Ordinal);
        foreach (var node in rank) links[node.Id] = node;
        var main = new List<(ForkRank A, ForkRank B)>();
        foreach (var flow in flows)
        {
            if (!links.TryGetValue(flow.Str("from") ?? "", out var a) || !links.TryGetValue(flow.Str("to") ?? "", out var b)) continue;
            if (flow.Emphasis())
            {
                a.Main = b.Main = true;
                if (a.Stage == b.Stage) main.Add((a, b));
            }
            if (a.Stage != b.Stage) continue;
            a.Outgoing.Add(b);
            b.Incoming.Add(a);
        }
        if (!main.Any(pair => pair.A.Outgoing.Count > 2 || pair.B.Incoming.Count > 2 || pair.B.Outgoing.Overlaps(pair.A.Outgoing))) return null;
        return (i, j) =>
        {
            var (a, b) = (rank[i], rank[j]);
            return Js.Or(Js.Or(a.Incoming.Count - b.Incoming.Count, a.Outgoing.Count - b.Outgoing.Count),
                Js.Or((b.Main ? 1 : 0) - (a.Main ? 1 : 0), string.CompareOrdinal(a.Id, b.Id)));
        };
    }

    // assignStageRows. `verifyPlacement(index, row, yOffset)`: does this edit of one node compile.
    internal static StageRowPlan AssignStageRows(RenderContext ctx, IReadOnlyList<JsonObject> nodes,
        IReadOnlyList<JsonObject> flows, bool canReorder, Func<JsonObject, double?, Box> measureNode, double areaTop, double areaBottom,
        Action<int, bool>? searched = null,   // DataflowModelTests only: (states, limited) where the fixture's hook reports them
        Func<int, double, double, bool>? verifyPlacement = null, bool compareStages = false)
    {
        Slot Measure(JsonObject node, double? row)
        {
            var box = measureNode(node, row);
            return new(box.Id, node.Num("stage"), row, box.X, box.Y, box.Width, box.Height);
        }
        var stages = new JsMap<double, List<int>>();
        var placed = new JsMap<int, Slot>();
        var candidates = new List<Slot>?[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var stage = node.Num("stage") ?? double.NaN;
            if (!stages.Has(stage)) stages.Set(stage, []);
            stages.Get(stage)!.Add(i);
            if (!node.ContainsKey("row")) { candidates[i] = RowTops.Select((_, row) => Measure(node, row)).ToList(); continue; }
            placed.Set(i, Measure(node, node.Num("row")));
        }
        bool CanPlace(Slot box, IEnumerable<Slot> others)
        {
            if (box.Y < areaTop || box.Y + box.Height > areaBottom) return false;
            foreach (var other in others)
                if (SameSlot(box, other) || Geometry.RectsOverlap(box.Rect, other.Rect, NodeGap)) return false;
            return true;
        }

        var states = 0;
        Failure? failure = null;
        foreach (var indices in PlacementGroups(stages, candidates))
        {
            var prefix = indices.Where(i => failure is null || i < failure.Index).ToList();
            // The longest reachable prefix identifies the first node that cannot be
            // placed even after retrying all preceding choices in this group.
            Failure? deepest = null;
            var limited = false;
            bool Search(int depth)
            {
                if (depth == prefix.Count) return true;
                var index = prefix[depth];
                if (states == MaxSearchStates)
                {
                    limited = true;
                    deepest = new(index, [.. placed.Values]);
                    return false;
                }
                states++;
                foreach (var box in candidates[index]!)
                {
                    if (!CanPlace(box, placed.Values)) continue;
                    placed.Set(index, box);
                    if (Search(depth + 1)) return true;
                    placed.Delete(index);
                    if (limited) return false;
                }
                if (deepest is null || index > deepest.Index) deepest = new(index, [.. placed.Values]);
                return false;
            }
            if (!Search(0)) failure = deepest;
            if (limited)
            {
                searched?.Invoke(states, true);
                throw ReportFailure(failure!, true);
            }
        }
        searched?.Invoke(states, false);
        if (failure is not null) throw ReportFailure(failure, false);

        // :92-129 reportFailure.
        Exception ReportFailure(Failure failed, bool limited)
        {
            var (index, others) = (failed.Index, failed.Others);
            var node = nodes[index];
            var stage = node.Num("stage");
            var first = candidates[index]![0];
            var occupiedSet = new JsSet<double>();
            foreach (var other in others.Where(other => other.Stage == stage)) occupiedSet.Add(other.Row ?? double.NaN);
            var occupiedRows = occupiedSet.ToList();
            Js.Sort(occupiedRows, (a, b) => a - b);
            var id = node.Str("id") ?? "undefined";
            var supportedFixes = new List<string> { $"Move node \"{id}\" to a stage with a free row and at least {Js.Num(NodeGap)}px of node clearance." };
            var freeSlot = candidates[index]!.FirstOrDefault(box => !occupiedRows.Contains(box.Row ?? double.NaN));
            if (freeSlot is not null && verifyPlacement is not null)
            {
                var row = freeSlot.Row!.Value;
                var tops = new JsSet<double>();
                tops.Add(areaTop);
                foreach (var other in others) tops.Add(other.Y + other.Height + NodeGap);
                var probes = 0;
                foreach (var y in tops)
                {
                    if (!CanPlace(freeSlot with { Y = y }, others)) continue;
                    var yOffset = y - RowTops[(int)row];
                    if (verifyPlacement(index, row, yOffset))
                    {
                        supportedFixes.Add($"Set row to {Js.Num(row)} and yOffset to {Js.Num(yOffset)} on node \"{id}\".");
                        break;
                    }
                    if (++probes == MaxPlacementProbes) break;
                }
            }
            var stageText = RawValue(node, "stage");
            var reason = limited ? $"Automatic row search reached {Js.Num(MaxSearchStates)} states at node \"{id}\" in stage {stageText}."
                : $"No free row for node \"{id}\" in stage {stageText}.";
            var message = $"{reason} {string.Join(" ", supportedFixes)}";
            var subject = new JsonObject { ["diagramType"] = "dataflow", ["path"] = $"/nodes/{Js.Num(index)}" };
            if (node.ContainsKey("id")) subject["nodeId"] = node["id"]?.DeepClone();
            var evidence = new JsonObject();
            if (node.ContainsKey("stage")) evidence["stage"] = node["stage"]?.DeepClone();
            evidence["occupiedRows"] = new JsonArray([.. occupiedRows.Select(row => (JsonNode?)row)]);
            evidence["x"] = first.X;
            evidence["width"] = first.Width;
            evidence["height"] = first.Height;
            evidence["areaTop"] = areaTop;
            if (double.IsFinite(areaBottom)) evidence["areaBottom"] = areaBottom;
            evidence["minimumVerticalGap"] = NodeGap;
            evidence["candidateRows"] = new JsonArray([.. candidates[index]!.Select(box => (JsonNode?)new JsonObject
            {
                ["row"] = box.Row, ["y"] = box.Y, ["bottom"] = box.Y + box.Height,
                ["occupiedBy"] = new JsonArray([.. others.Where(other => SameSlot(box, other)).Select(other => (JsonNode?)other.Id)]),
                ["overlaps"] = new JsonArray([.. others.Where(other => Geometry.RectsOverlap(box.Rect, other.Rect, NodeGap)).Select(other => (JsonNode?)other.Id)]),
            })]);
            if (limited) evidence["searchStates"] = states;
            return ctx.Diagnostics.ThrowDiagnosticProblems("Data-flow layout validation failed", [message],
                details: [new Diagnostic(limited ? "dataflow/stage-row-search-limit" : "dataflow/stage-capacity", Severity.Error, message,
                    subject, evidence, supportedFixes, null)]);
        }

        // Keep capacity diagnostics in the authored order. Only reorder
        // interchangeable slots on an entirely automatic grid.
        if (compareStages && canReorder && flows.Count <= 48
            && nodes.All(n => !n.ContainsKey("row") && !n.ContainsKey("yOffset") && !n.ContainsKey("height"))
            && flows.All(f => !f.ContainsKey("fromSide") && !f.ContainsKey("toSide"))
            && VerticalForkOrder(nodes, flows) is { } byFork)
        {
            foreach (var group in stages.Values)
            {
                Js.Sort(group, byFork);
                for (var row = 0; row < group.Count; row++) placed.Set(group[row], candidates[group[row]]![row]);
            }
        }

        var baseline = nodes.Select((node, i) => node.ContainsKey("row") ? node : WithRow(ctx, node, placed.Get(i)!.Row)).ToList();
        // Keep the same bounded scene size as the finished-route search.
        if (!canReorder || flows.Count == 0 || flows.Count > 48) return new(baseline);

        List<JsonObject>? Local() => OrderNeighbours(ctx, nodes, flows, baseline, stages, candidates, placed, CanPlace);
        if (!compareStages) return new(baseline, Local());
        (List<JsonObject>? Rows, List<JsonObject>? Unshifted)? Order(bool distribute) =>
            OrderStages(ctx, nodes, flows, baseline, stages, candidates, placed.Clone(), CanPlace, distribute);
        var (ordered, unshifted) = Order(false) ?? default;
        if (ordered is null) return new(baseline, Local()) { Unshifted = unshifted };
        // On a crowded grid, neighbouring columns can have a better local
        // solution. Defer that search until the finished global routes need it.
        List<JsonObject>? Alternative() => Local() is { } rows && rows.Where((node, i) => node.Row() != ordered[i].Row()).Any() ? rows : null;
        List<JsonObject>? spread = null;
        return new(baseline, ordered) { Unshifted = unshifted, Alternative = Alternative, Distribute = () => spread ??= Order(true)?.Rows };
    }

    // `ordered` of orderNeighbours, null for undefined. Moves the boxes in `placed`.
    static List<JsonObject>? OrderNeighbours(RenderContext ctx, IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> flows, List<JsonObject> baseline,
        JsMap<double, List<int>> stages, List<Slot>?[] candidates, JsMap<int, Slot> placed, Func<Slot, IEnumerable<Slot>, bool> canPlace)
    {
        double RowOf(int i) => placed.Get(i)!.Row ?? double.NaN;
        var indexOf = new JsMap<string, int>();
        for (var i = 0; i < nodes.Count; i++) if (nodes[i].Str("id") is { } nodeId) indexOf.Set(nodeId, i);
        var boundaries = new JsMap<double, List<(int Left, int Right)>>();
        var neighbors = nodes.Select(_ => new List<int>()).ToList();
        foreach (var flow in flows)
        {
            if (flow.Str("from") is not { } fromId || flow.Str("to") is not { } toId || !indexOf.Has(fromId) || !indexOf.Has(toId)) continue;
            var (from, to) = (indexOf.Get(fromId), indexOf.Get(toId));
            var delta = (nodes[to].Num("stage") ?? double.NaN) - (nodes[from].Num("stage") ?? double.NaN);
            if (Math.Abs(delta) != 1) continue;
            var (left, right) = delta > 0 ? (from, to) : (to, from);
            var boundary = nodes[left].Num("stage")!.Value;
            if (!boundaries.Has(boundary)) boundaries.Set(boundary, []);
            boundaries.Get(boundary)!.Add((left, right));
            neighbors[left].Add(right);
            neighbors[right].Add(left);
        }
        int Inversions()
        {
            var count = 0;
            foreach (var edges in boundaries.Values)
            {
                for (var i = 0; i < edges.Count; i++)
                {
                    var (a, b) = edges[i];
                    for (var j = 0; j < i; j++)
                    {
                        var (c, d) = edges[j];
                        if ((RowOf(a) - RowOf(c)) * (RowOf(b) - RowOf(d)) < 0) count++;
                    }
                }
            }
            return count;
        }

        var best = Inversions();
        var initial = best;
        var stageOrder = stages.Keys.ToList();
        Js.Sort(stageOrder, (a, b) => a - b);
        foreach (var direction in new[] { 1, -1 })
        {
            // Start with the receiving layer so ties keep the input stage's order.
            var sequence = direction > 0 ? stageOrder : Enumerable.Reverse(stageOrder).ToList();
            foreach (var stage in sequence.Skip(1))
            {
                if (best == 0) break;
                var movable = stages.Get(stage)!.Where(i => candidates[i] is not null && neighbors[i].Count > 0).ToList();
                if (movable.Count < 2) continue;
                Js.Sort(movable, (a, b) => RowOf(a) - RowOf(b));
                var order = movable;
                bool TryOrder(List<int> proposed)
                {
                    var previous = order.Select(i => placed.Get(i)!).ToList();
                    foreach (var i in order) placed.Delete(i);
                    List<Slot>? improved = null;
                    void Search(int depth, double firstRow)
                    {
                        if (depth == proposed.Count)
                        {
                            var score = Inversions();
                            if (score < best)
                            {
                                best = score;
                                improved = proposed.Select(i => placed.Get(i)!).ToList();
                            }
                            return;
                        }
                        var i = proposed[depth];
                        var preferred = previous[depth].Row;
                        // Keep the current slots on a tie, but allow any ascending assignment.
                        var boxes = candidates[i]!;
                        var preferredBox = preferred is { } p && p >= 0 && p < boxes.Count && p == Math.Floor(p) ? boxes[(int)p] : null;
                        foreach (var box in preferredBox is null ? boxes.Where(box => box.Row != preferred) : [preferredBox, .. boxes.Where(box => box.Row != preferred)])
                        {
                            if (best == 0) break;
                            if (box.Row < firstRow || box.Row > RowTops.Length - (proposed.Count - depth)
                                || !canPlace(box, placed.Values)) continue;
                            placed.Set(i, box);
                            Search(depth + 1, box.Row!.Value + 1);
                            placed.Delete(i);
                        }
                    }
                    Search(0, 0);
                    if (improved is not null) order = proposed;
                    for (var depth = 0; depth < order.Count; depth++) placed.Set(order[depth], (improved ?? previous)[depth]);
                    return improved is not null;
                }
                double Center(int id)
                {
                    var peers = neighbors[id].Where(i => nodes[i].Num("stage") == stage - direction).ToList();
                    return peers.Count > 0 ? peers.Aggregate(0.0, (sum, i) => sum + RowOf(i)) / peers.Count : RowOf(id);
                }
                var byCenter = order.ToList();
                Js.Sort(byCenter, (a, b) => Center(a) - Center(b));
                TryOrder(byCenter);
                for (var pass = 0; pass < order.Count && best != 0; pass++)
                {
                    var changed = false;
                    for (var i = 1; i < order.Count; i++)
                    {
                        var proposed = order.ToList();
                        (proposed[i - 1], proposed[i]) = (order[i], order[i - 1]);
                        if (TryOrder(proposed)) changed = true;
                    }
                    if (!changed) break;
                }
            }
        }
        return best < initial
            ? baseline.Select((node, i) => placed.Get(i)!.Row == node.Num("row") ? node : WithRow(ctx, node, placed.Get(i)!.Row)).ToList()
            : null;
    }

    sealed record StageEdge(int A, int B, double Left, double Right, bool Main, int Direction);
    sealed record Prefix(double[] Rows, double Cost, int Order);

    // `{ rows, unshifted }`, or null for undefined. `placed` is the caller's copy.
    static (List<JsonObject>? Rows, List<JsonObject>? Unshifted)? OrderStages(RenderContext ctx, IReadOnlyList<JsonObject> nodes, IReadOnlyList<JsonObject> flows,
        List<JsonObject> baseline, JsMap<double, List<int>> stages, List<Slot>?[] candidates, JsMap<int, Slot> placed, Func<Slot, IEnumerable<Slot>, bool> canPlace, bool distribute)
    {
        // Keep the best prefix ending at each possible assignment of a stage.
        // Five rows bound this to 5! states per stage. Adjacent stages are solved
        // jointly; a longer flow is scored against the actual prefix it traverses.
        var indices = new JsMap<string, int>();
        for (var i = 0; i < nodes.Count; i++) indices.Set(nodes[i].Str("id") ?? "undefined", i);
        var linked = new HashSet<int>();
        var edges = new List<StageEdge>();
        foreach (var flow in flows)
        {
            if (flow.Str("from") is not { } fromId || flow.Str("to") is not { } toId || !indices.Has(fromId) || !indices.Has(toId)) continue;
            int from = indices.Get(fromId), to = indices.Get(toId);
            if (from == to) continue;
            var (a, b) = nodes[from].Stage() <= nodes[to].Stage() ? (from, to) : (to, from);
            linked.Add(a);
            linked.Add(b);
            string? fromSide = flow.Str("fromSide"), toSide = flow.Str("toSide");
            bool up = fromSide == "top" || toSide == "bottom", down = fromSide == "bottom" || toSide == "top";
            edges.Add(new(a, b, nodes[a].Stage(), nodes[b].Stage(), flow.Emphasis(), up == down ? 0 : up ? -1 : 1));
        }
        var pitch = RowTops[1] - RowTops[0];
        // Use the router's pixel costs. An order inversion is especially costly
        // here: fixing it later may require leaving and re-entering the gap.
        const double bend = 48, crossing = 160;
        const double inversion = 3 * crossing;
        var original = baseline.Select(node => node.Row()).ToArray();
        List<Prefix> prefixes = [new(original, 0, 0)];
        var stageOrder = stages.Keys.ToList();
        Js.Sort(stageOrder, (a, b) => a - b);
        foreach (var stage in stageOrder)
        {
            var group = stages.Get(stage)!;
            var movable = group.Where(i => candidates[i] is not null && linked.Contains(i)).ToList();
            // Account for a stage-skipping flow as it passes each intermediate
            // column, instead of discovering at the target that its lane is blocked.
            var vertical = edges.Where(edge => edge.Left == stage && edge.Right == stage).ToList();
            var tracks = edges.Where(edge => edge.Left < stage && edge.Right >= stage).Select(edge => (edge.A, edge.B, Skip: edge.Right != stage)).ToArray();
            // Only the congestion retry spends spare rows to separate parallel
            // approaches. Reserve both sides of a long incoming trunk when it
            // splits into three or more destinations in this stage.
            var crowded = distribute && tracks.Length > group.Count;
            var fans = new JsMap<int, JsSet<int>>();
            if (distribute)
            {
                foreach (var (a, b, skip) in tracks)
                {
                    if (skip || nodes[b].Stage() - nodes[a].Stage() < 2) continue;
                    if (!fans.Has(a)) fans.Set(a, new());
                    fans.Get(a)!.Add(b);
                }
            }
            var branches = fans.Entries.Where(entry => entry.Value.Count >= 3).Select(entry => (A: entry.Key, Ends: entry.Value.ToArray())).ToList();

            // Evaluate cheap prefixes first. Keep their original enumeration
            // order as the tiebreaker so pruning cannot change the chosen rows.
            Js.Sort(prefixes, (a, b) => a.Cost - b.Cost);
            var current = (double[])original.Clone();
            double StageCost()
            {
                var score = 0.0;
                if (crowded)
                {
                    var span = group.Max(i => current[i]) - group.Min(i => current[i]);
                    score += crossing * (RowTops.Length - 1 - span);
                }
                foreach (var (a, b, _, _, main, direction) in vertical)
                {
                    score += Math.Abs(current[a] - current[b]) * pitch;
                    if (direction == 0 && current[a] > current[b]) score += bend;
                    foreach (var i in group)
                    {
                        // Prefer to spend an unavoidable detour on a secondary branch.
                        if ((current[i] - current[a]) * (current[i] - current[b]) < 0) score += inversion + (main ? bend : 0);
                    }
                }
                return score;
            }

            var hasSkips = tracks.Any(track => track.Skip);
            double SkipCost(int row)
            {
                var score = 0.0;
                if (group.Any(i => current[i] == row)) score += 4 * bend + 2 * crossing;
                if (vertical.Any(edge => (current[edge.A] - row) * (current[edge.B] - row) < 0)) score += 2 * crossing;
                return score;
            }

            double ApproachCost(Prefix prefix, double[]? skipCosts, double best)
            {
                var (rows, score, _) = prefix;
                foreach (var (a, ends) in branches)
                    if (ends.All(i => current[i] >= rows[a]) || ends.All(i => current[i] <= rows[a])) score += 2 * crossing;
                for (var i = 0; i < tracks.Length; i++)
                {
                    if (score > best) break;
                    var (a, b, skip) = tracks[i];
                    var target = skip ? rows[a] : current[b];
                    if (skip) score += skipCosts![(int)target];
                    else if (rows[a] != target) score += Math.Abs(rows[a] - target) * pitch + 2 * bend;
                    for (var j = 0; j < i; j++)
                    {
                        var prior = tracks[j];
                        // A flow skipping this stage still uses its source row as a
                        // placeholder. On the congestion retry it can turn before the
                        // stage. Charge for blocked lanes above, but defer crossings
                        // with that placeholder to the finished routes.
                        if (distribute && (skip || prior.Skip)) continue;
                        var previous = prior.Skip ? rows[prior.A] : current[prior.B];
                        if ((rows[a] - rows[prior.A]) * (target - previous) < 0) score += inversion;
                    }
                }
                return score;
            }

            var next = new List<Prefix>();
            foreach (var i in movable) placed.Delete(i);
            void Search(int depth)
            {
                if (depth == movable.Count)
                {
                    // A vertical attachment can determine which end must be above
                    // the other. Do not spend this stage's best prefix on a reversed pair.
                    if (vertical.Any(edge => edge.Direction != 0
                        && DataflowFields.Sign((placed.Get(edge.B)!.Row ?? double.NaN) - (placed.Get(edge.A)!.Row ?? double.NaN)) != edge.Direction)) return;
                    // Each arrangement pays its own vertical and movement penalties
                    // once, regardless of which preceding column wins.
                    var movement = 0.0;
                    foreach (var i in movable)
                    {
                        current[i] = placed.Get(i)!.Row!.Value;
                        movement += Math.Abs(current[i] - original[i]);
                    }
                    var skipCosts = hasSkips ? RowTops.Select((_, row) => SkipCost(row)).ToArray() : null;
                    var best = double.PositiveInfinity;
                    Prefix? winner = null;
                    foreach (var prefix in prefixes)
                    {
                        // All remaining penalties are nonnegative.
                        if (prefix.Cost > best) break;
                        var score = ApproachCost(prefix, skipCosts, best);
                        if (score < best || (score == best && prefix.Order < winner!.Order))
                        {
                            best = score;
                            winner = prefix;
                        }
                    }
                    var rows = (double[])winner!.Rows.Clone();
                    foreach (var i in movable) rows[i] = current[i];
                    next.Add(new(rows, best + StageCost() + movement, next.Count));
                    return;
                }
                var index = movable[depth];
                foreach (var box in candidates[index]!)
                {
                    if (!canPlace(box, placed.Values)) continue;
                    placed.Set(index, box);
                    Search(depth + 1);
                    placed.Delete(index);
                }
            }
            Search(0);
            foreach (var i in movable) placed.Set(i, candidates[i]![(int)original[i]]);
            if (next.Count == 0) return null;
            prefixes = next;
        }
        var chosen = prefixes.Aggregate((a, b) => a.Cost <= b.Cost ? a : b).Rows;
        // A terminal vertical link can point either way. Prefer a spare slot
        // above its parent over adding a row solely for the last leaf.
        var bottom = chosen.Max();
        var tip = Array.IndexOf(chosen, bottom);
        if (bottom > original.Max() && candidates[tip] is not null && Array.LastIndexOf(chosen, bottom) == tip)
        {
            var links = edges.Where(edge => edge.A == tip || edge.B == tip).ToList();
            if (links.Count == 1 && links[0] is { Direction: 0 } link && link.Left == link.Right && link.B == tip
                && chosen[link.A] == bottom - 1 && bottom >= 2
                && stages.Get(link.Right)!.All(i => chosen[i] != bottom - 2)) chosen[tip] = bottom - 2;
        }
        List<JsonObject>? Materialize(double[] candidate)
        {
            if (candidate.SequenceEqual(original)) return null;
            // Two unusually wide automatic boxes can reach across a stage boundary.
            var verified = new List<Slot>();
            for (var i = 0; i < candidate.Length; i++)
            {
                var box = candidates[i] is { } boxes && candidate[i] >= 0 && candidate[i] < boxes.Count ? boxes[(int)candidate[i]] : placed.Get(i)!;
                if (!canPlace(box, verified)) return null;
                verified.Add(box);
            }
            return baseline.Select((node, i) => candidate[i] == node.Row() ? node : WithRow(ctx, node, candidate[i])).ToList();
        }
        // Prefix scoring can leave the entire grid below unused rows. Translate
        // all stages together so internal gaps for through routes stay intact,
        // keeping the unshifted layout as a fallback when wrapped headings need room.
        var first = chosen.Min();
        if (first > 0 && nodes.All(node => !node.ContainsKey("row") && !node.ContainsKey("yOffset")))
        {
            var unshifted = Materialize(chosen);
            for (var i = 0; i < chosen.Length; i++) chosen[i] -= first;
            return (Materialize(chosen), unshifted);
        }
        return (Materialize(chosen), null);
    }

    // `${node.stage}`.
    static string RawValue(JsonObject node, string key) => node.ContainsKey(key) ? Js.PrimitiveString(node[key]) : "undefined";
}
