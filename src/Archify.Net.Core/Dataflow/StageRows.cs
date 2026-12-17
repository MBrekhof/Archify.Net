using System.Text.Json.Nodes;

namespace Archify.Net;

// stage-rows.mjs at v3.3.5: rows for nodes authored without one. The visit order is copied exactly (plan trap): which
// assignment wins at the maxSearchStates limit depends on it.
internal static class StageRows
{
    const int MaxSearchStates = 2048;   // :11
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

    // `{ ...node, row }`: a fresh object with the row appended (or replaced in place); the brand mark travels with it.
    internal static JsonObject WithRow(RenderContext ctx, JsonObject node, double? row)
    {
        var copy = node.DeepClone().AsObject();
        copy["row"] = row is { } r ? JsonValue.Create(r) : null;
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

    // :42-223 assignStageRows. Returns `{ baseline, ordered }`; `ordered` is null for upstream's undefined.
    internal static (List<JsonObject> Baseline, List<JsonObject>? Ordered) AssignStageRows(RenderContext ctx, IReadOnlyList<JsonObject> nodes,
        IReadOnlyList<JsonObject> flows, bool canReorder, Func<JsonObject, double?, Box> measureNode, double areaTop, double areaBottom,
        Action<int, bool>? searched = null)   // DataflowModelTests only: (states, limited) where the fixture's hook reports them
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
            if (freeSlot is not null)
            {
                IEnumerable<double> tops = [areaTop, .. others.Select(other => other.Y + other.Height + NodeGap)];
                double? y = null;
                foreach (var top in tops) if (CanPlace(freeSlot with { Y = top }, others)) { y = top; break; }
                if (y is { } found) supportedFixes.Add($"Set row to {Js.Num(freeSlot.Row!.Value)} and yOffset to {Js.Num(found - RowTops[(int)freeSlot.Row!.Value])} on node \"{id}\".");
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

        var baseline = nodes.Select((node, i) => node.ContainsKey("row") ? node : WithRow(ctx, node, placed.Get(i)!.Row)).ToList();
        // Keep the same bounded scene size as the finished-route search.
        if (!canReorder || flows.Count > 48) return (baseline, null);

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
                                || !CanPlace(box, placed.Values)) continue;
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
        return (baseline, best < initial
            ? baseline.Select((node, i) => placed.Get(i)!.Row == node.Num("row") ? node : WithRow(ctx, node, placed.Get(i)!.Row)).ToList()
            : null);
    }

    // `${node.stage}`.
    static string RawValue(JsonObject node, string key) => node.ContainsKey(key) ? Js.PrimitiveString(node[key]) : "undefined";
}
