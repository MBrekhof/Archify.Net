using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

internal sealed record PlacementComponent(List<string> Ids, bool Cyclic);
// `{ eligible: false, reason }` or `{ eligible: true, proposed, changes, components, rails: { left, right } }`; rankedWorkflowPlacement's
// has no reason, components or rails.
internal sealed record PlacementProposal(bool Eligible, string? Reason, WorkflowDoc? Proposed = null, List<RepairChange>? Changes = null,
    List<PlacementComponent>? Components = null, bool LeftRail = false, bool RightRail = false);

// workflow-placement-repair.mjs: optional placement proposals for a failed readable workflow. Never applied to the authored
// input; the compiler verifies the complete result.
internal static class WorkflowPlacementRepair
{
    static readonly string[] PinKeys = ["via", "channelX", "channelY", "labelAt"];

    // cloneWorkflowForRepair (:100-113): structuredClone (From(ToJson()) keeps -0) plus the own Symbols: the geometry policy and
    // the nodes' resolved brand marks (BrandMarkResolver.CopyMark, the primitive of CloneDiagramWithBrandMarks).
    public static WorkflowDoc CloneWorkflowForRepair(RenderContext ctx, WorkflowDoc input) => WithRepairSymbols(ctx, input, input.ToJson());

    // A clone already serialised (and possibly patched by applyRepairChanges) gets the input's Symbols back.
    public static WorkflowDoc WithRepairSymbols(RenderContext ctx, WorkflowDoc input, JsonObject clone)
    {
        var copy = WorkflowDoc.From(clone);
        copy.AbsoluteGeometryPolicy = input.AbsoluteGeometryPolicy;
        for (var index = 0; index < input.Nodes.Count && index < copy.Nodes.Count; index++) ctx.Brands.CopyMark(input.Nodes[index], copy.Nodes[index]);
        return copy;
    }

    // separateWorkflowCellPeers (:115-156): null is upstream's bare `return`.
    public static (WorkflowDoc Proposed, List<RepairChange> Changes)? SeparateWorkflowCellPeers(RenderContext ctx, WorkflowDoc input, IReadOnlyList<Diagnostic> overlaps)
    {
        var nodes = input.Nodes;
        var edges = input.Edges;
        var phases = input.Phases ?? [];
        var groups = input.Groups ?? [];
        var mainPath = input.MainPath.AsArrayOrEmpty().ToList();
        if (nodes.Count > 40 || edges.Count > 64 || edges.Any(Geometry.HasAuthoredLabelPlacement)) return null;
        static double Number(JsonObject item, string key) => item.Num(key) ?? double.NaN;
        // The overlap receipt already covers intersecting phases and missing links.
        // Check the remaining region and main-path constraints before moving peers.
        bool DuplicateOrInverted(List<JsonObject> regions)
        {
            var ids = new JsSet<string>();
            foreach (var region in regions) ids.Add(IdKey(region["id"]));
            return ids.Count != regions.Count || regions.Any(region => Number(region, "fromCol") > Number(region, "toCol"));
        }
        if (DuplicateOrInverted(phases) || DuplicateOrInverted(groups)
            || groups.Any(group => !nodes.Any(node => StrictEquals(node["lane"], group["lane"])
                && Number(node, "col") >= Number(group, "fromCol") && Number(node, "col") <= Number(group, "toCol")))) return null;
        var byId = new JsMap<string, (JsonObject Node, int Index)>();
        for (var index = 0; index < nodes.Count; index++) byId.Set(IdKey(nodes[index]["id"]), (nodes[index], index));
        var spine = mainPath.Select(id => byId.Has(IdKey(id)) ? byId.Get(IdKey(id)).Node : null).ToList();
        for (var index = 0; index < spine.Count; index++)
        {
            if (spine[index] is not { } node || (index > 0 && Number(node, "col") < Number(spine[index - 1]!, "col"))) return null;
        }

        var cells = new JsMap<string, JsMap<string, double>>();
        foreach (var overlap in overlaps)
        {
            var evidenceNodes = overlap.Evidence["nodes"].AsArrayOrEmpty().ToList();
            var first = byId.Get(IdKey(evidenceNodes[0]!["id"])).Node;
            if (!StrictEquals(first["col"], byId.Get(IdKey(evidenceNodes[1]!["id"])).Node["col"])) return null;
            var key = Js.Stringify(new JsonArray(first["lane"]?.DeepClone(), first["col"]?.DeepClone()));
            if (!cells.Has(key)) cells.Set(key, new());
            foreach (var entry in evidenceNodes) cells.Get(key)!.Set(IdKey(entry!["id"]), entry["rect"]?["height"]?.D() ?? double.NaN);
        }

        var proposed = CloneWorkflowForRepair(ctx, input);
        const double gap = 40;
        foreach (var cell in cells.Values)
        {
            var peers = cell.Entries.Select(entry => (byId.Get(entry.Key).Node, byId.Get(entry.Key).Index, Height: entry.Value)).ToList();
            Js.Sort(peers, (a, b) => Js.Or((a.Node.Num("yOffset") ?? 0) - (b.Node.Num("yOffset") ?? 0), a.Index - b.Index));
            var height = gap * (peers.Count - 1);
            foreach (var peer in peers) height += peer.Height;
            var top = -height / 2;
            foreach (var peer in peers)
            {
                proposed.Nodes[peer.Index]["yOffset"] = top + peer.Height / 2;
                top += peer.Height + gap;
            }
        }
        var changes = new List<RepairChange>();
        for (var index = 0; index < proposed.Nodes.Count; index++)
        {
            var yOffset = proposed.Nodes[index]["yOffset"];
            if (StrictEquals(yOffset, nodes[index]["yOffset"])) continue;
            changes.Add(new(nodes[index].ContainsKey("yOffset") ? "replace" : "add", $"/nodes/{index}/yOffset", yOffset?.DeepClone()));
        }
        return (proposed, changes);
    }

    // rankedWorkflowPlacement (:158-228)
    public static PlacementProposal RankedWorkflowPlacement(RenderContext ctx, WorkflowDoc input, bool resetMovedOffsets = false)
    {
        if (input.SchemaVersion != 2 || input.Nodes.Count > 64 || input.Meta["viewBox"].Truthy()
            || input.Groups is { Count: > 0 } || input.Phases is { Count: > 0 }
            || input.Edges.Any(edge => PinKeys.Any(edge.ContainsKey)))
        {
            return new(false, null);
        }

        var proposed = CloneWorkflowForRepair(ctx, input);
        static string Id(JsonObject node) => IdKey(node["id"]);
        var nodeById = new JsMap<string, JsonObject>();
        foreach (var node in proposed.Nodes) nodeById.Set(Id(node), node);
        var laneIndex = new JsMap<string, int>();
        for (var index = 0; index < proposed.Lanes.Count; index++) laneIndex.Set(IdKey(proposed.Lanes[index]["id"]), index);
        double LaneIndexOf(JsonNode? lane) => laneIndex.Has(IdKey(lane)) ? laneIndex.Get(IdKey(lane)) : double.NaN;
        var successors = new JsMap<string, List<string>>();
        var remainingParents = new JsMap<string, double>();
        foreach (var node in proposed.Nodes)
        {
            successors.Set(Id(node), []);
            remainingParents.Set(Id(node), 0);
        }
        foreach (var edge in proposed.Edges)
        {
            var (from, to) = (IdKey(edge["from"]), IdKey(edge["to"]));
            if (!nodeById.Has(from) || !nodeById.Has(to)) return new(false, null);
            successors.Get(from)!.Add(to);
            remainingParents.Set(to, remainingParents.Get(to) + 1);
        }

        var ordered = proposed.Nodes.Where(node => remainingParents.Get(Id(node)) == 0).ToList();
        var ranks = new JsMap<string, double>();
        foreach (var node in proposed.Nodes) ranks.Set(Id(node), 0);
        var laneRanks = ranks.Clone();
        for (var at = 0; at < ordered.Count; at++)
        {
            var node = ordered[at];
            foreach (var child in successors.Get(Id(node))!)
            {
                ranks.Set(child, Math.Max(ranks.Get(child), ranks.Get(Id(node)) + 1));
                var lowerLane = LaneIndexOf(nodeById.Get(child)!["lane"]) > LaneIndexOf(node["lane"]);
                laneRanks.Set(child, Math.Max(laneRanks.Get(child), laneRanks.Get(Id(node)) + (lowerLane ? 0 : 1)));
                remainingParents.Set(child, remainingParents.Get(child) - 1);
                if (remainingParents.Get(child) == 0) ordered.Add(nodeById.Get(child)!);
            }
        }
        if (ordered.Count != proposed.Nodes.Count) return new(false, null);
        // Only downward lane changes may share a column with their predecessors.
        var columns = Js.MaxOf(ranks.Values, double.NegativeInfinity) <= 5 ? ranks : laneRanks;
        if (Js.MaxOf(columns.Values, double.NegativeInfinity) > 5) return new(false, null);

        var groups = new JsMap<string, List<(JsonObject Node, JsonObject Original)>>();
        for (var index = 0; index < proposed.Nodes.Count; index++)
        {
            var node = proposed.Nodes[index];
            node["col"] = columns.Get(Id(node));
            var key = $"{Tpl(node, "lane")}:{Tpl(node, "col")}";
            if (!groups.Has(key)) groups.Set(key, []);
            groups.Get(key)!.Add((node, input.Nodes[index]));
        }
        var resetOffset = false;
        foreach (var peers in groups.Values)
        {
            if (peers.Count == 1)
            {
                var (node, original) = peers[0];
                if (resetMovedOffsets && !StrictEquals(node["col"], original["col"]) && Truthy(Js.Or(original.Num("yOffset"), 0)))
                {
                    node["yOffset"] = 0;
                    resetOffset = true;
                }
                continue;
            }
            var total = 40.0 * (peers.Count - 1);
            foreach (var (node, _) in peers) total += Js.Or(node.Num("height"), 52);
            var top = -total / 2;
            foreach (var (node, _) in peers)
            {
                var height = Js.Or(node.Num("height"), 52);
                node["yOffset"] = top + height / 2;
                top += height + 40;
            }
        }
        if (resetMovedOffsets && !resetOffset) return new(false, null);
        var changes = new List<RepairChange>();
        for (var index = 0; index < proposed.Nodes.Count; index++)
        {
            foreach (var field in (string[])["col", "yOffset"])
            {
                var original = input.Nodes[index];
                var value = proposed.Nodes[index][field];
                if (StrictEquals(original[field], value)) continue;
                changes.Add(new(original.ContainsKey(field) ? "replace" : "add", $"/nodes/{index}/{field}", value?.DeepClone()));
            }
        }
        return new(true, null, proposed, changes);
    }

    public static PlacementProposal ProposeWorkflowPlacement(RenderContext ctx, WorkflowDoc input)
    {
        if (input.SchemaVersion != 2 || input.Meta["viewBox"].Truthy()
            || input.Groups is { Count: > 0 } || input.Phases is { Count: > 0 }
            || input.MainPath is not { Count: > 0 } || input.Nodes.Count > 64
            || input.Edges.Any(e => PinKeys.Any(e.ContainsKey)))
        {
            return new(false, "Needs unpinned v2, complete mainPath, no authored regions, <=64 nodes.");
        }
        List<string> main = [.. input.MainPath.Select(IdKey)];
        var mainIndex = new JsMap<string, int>();
        for (var i = 0; i < main.Count; i++) mainIndex.Set(main[i], i);
        static string Id(JsonObject n) => IdKey(n["id"]);
        var nodes = new JsMap<string, JsonObject>();
        foreach (var n in input.Nodes) nodes.Set(Id(n), n);
        var laneIndex = new JsMap<string, int>();
        for (var i = 0; i < input.Lanes.Count; i++) laneIndex.Set(IdKey(input.Lanes[i]["id"]), i);
        if (main.Any(id => !nodes.Has(id)) || main.Distinct().Count() != main.Count)
            return new(false, "Invalid mainPath.");
        var @out = new JsMap<string, List<string>>();
        foreach (var n in input.Nodes) @out.Set(Id(n), [.. input.Edges.Where(e => IdKey(e["from"]) == Id(n)).Select(e => IdKey(e["to"]))]);
        JsSet<string> Reachable(string id)
        {
            var found = new JsSet<string>();
            var todo = new List<string>(@out.Get(id)!);
            while (todo.Count > 0)
            {
                var next = todo[^1];
                todo.RemoveAt(todo.Count - 1);
                if (found.Has(next) || !nodes.Has(next)) continue;
                found.Add(next);
                todo.AddRange(@out.Get(next)!);
            }
            return found;
        }
        var reach = new JsMap<string, JsSet<string>>();
        foreach (var n in input.Nodes) reach.Set(Id(n), Reachable(Id(n)));
        var offMain = input.Nodes.Where(n => !mainIndex.Has(Id(n))).ToList();
        var offIds = new JsSet<string>();
        foreach (var n in offMain) offIds.Add(Id(n));
        var components = new List<PlacementComponent>();
        var assigned = new JsSet<string>();
        foreach (var n in offMain)
        {
            if (assigned.Has(Id(n))) continue;
            var component = new List<string>();
            var todo = new List<string> { Id(n) };
            while (todo.Count > 0)
            {
                var id = todo[^1];
                todo.RemoveAt(todo.Count - 1);
                if (assigned.Has(id)) continue;
                assigned.Add(id);
                component.Add(id);
                foreach (var e in input.Edges)
                {
                    if (IdKey(e["from"]) == id && offIds.Has(IdKey(e["to"]))) todo.Add(IdKey(e["to"]));
                    if (IdKey(e["to"]) == id && offIds.Has(IdKey(e["from"]))) todo.Add(IdKey(e["from"]));
                }
            }
            var cyclic = component.Any(id => main.Any(m => reach.Get(id)!.Has(m) && reach.Get(m)!.Has(id)));
            components.Add(new(component, cyclic));
        }
        var leftRail = components.Any(c => c.Cyclic);
        // workflow-placement-repair.mjs:48-50: a branch to the main path no longer needs a return rail.
        if (!leftRail && !input.Edges.Any(e => mainIndex.Has(IdKey(e["from"])) && offIds.Has(IdKey(e["to"]))))
            return new(false, "No branch connected to the main path.");
        var rightRail = components.Any(c => !c.Cyclic && c.Ids.Count > 1);
        double start = leftRail ? 1 : 0, end = rightRail ? 4 : 5;
        var proposed = CloneWorkflowForRepair(ctx, input);
        var moved = new JsMap<string, JsonObject>();
        foreach (var n in proposed.Nodes) moved.Set(Id(n), n);
        int? LaneOf(JsonObject n) => laneIndex.Has(IdKey(n["lane"])) ? laneIndex.Get(IdKey(n["lane"])) : null;
        double Height(JsonObject n) => Js.Or(n.Num("height"), 52);
        var col = start;
        for (var i = 0; i < main.Count; i++)
        {
            var current = moved.Get(main[i])!;
            var previous = i > 0 ? moved.Get(main[i - 1]) : null;   // `moved.get(main[-1])` is undefined
            if (previous is not null && LaneOf(current) <= LaneOf(previous)) col = Math.Min(col + 1, end);
            current["col"] = col;
        }
        foreach (var component in components)
        {
            foreach (var id in component.Ids)
            {
                var n = moved.Get(id)!;
                var parents = input.Edges.Where(e => IdKey(e["to"]) == id && mainIndex.Has(IdKey(e["from"]))).Select(e => moved.Get(IdKey(e["from"]))!).ToList();
                n["col"] = component.Cyclic ? 0 : component.Ids.Count > 1 ? 5
                    : Math.Min(end, Js.MaxOf(parents.Select(p => p.Num("col")!.Value + 1), start));
                // Place same-lane failure branches below their main-path source row.
                if (component.Cyclic && parents.Any(p => StrictEquals(p["lane"], n["lane"])))
                {
                    var sameLane = main.Select(m => moved.Get(m)!).Where(m => StrictEquals(m["lane"], n["lane"]));
                    n["yOffset"] = Js.MaxOf(sameLane.Select(m => Js.Or(m.Num("yOffset"), 0) + Height(m) / 2), double.NegativeInfinity) + Height(n) / 2 + 40;
                }
            }
        }
        var groups = new JsMap<string, List<JsonObject>>();
        foreach (var n in proposed.Nodes)
        {
            var key = Tpl(n, "lane") + ":" + Tpl(n, "col");
            groups.Set(key, [.. groups.Get(key) ?? [], n]);
        }
        double Order(JsonObject n)
        {
            if (mainIndex.Has(Id(n))) return mainIndex.Get(Id(n));
            var incoming = input.Edges.Where(e => IdKey(e["to"]) == Id(n) && mainIndex.Has(IdKey(e["from"]))).Select(e => (double)mainIndex.Get(IdKey(e["from"]))).ToList();
            return incoming.Count > 0 ? incoming.Min() + 0.5 : main.Count;
        }
        foreach (var group in groups.Values)
        {
            if (group.Count < 2) continue;
            Js.Sort(group, (a, b) => Js.Or(Order(a) - Order(b), Js.LocaleCompare(a.Str("id") ?? "", b.Str("id") ?? "")));
            double total = 0;
            foreach (var n in group) total += Height(n);
            total += 40 * (group.Count - 1);
            var top = -total / 2;
            foreach (var n in group)
            {
                n["yOffset"] = top + Height(n) / 2;
                top += Height(n) + 40;
            }
        }
        var changes = new List<RepairChange>();
        for (var i = 0; i < input.Nodes.Count; i++)
        {
            foreach (var field in (string[])["col", "yOffset"])
            {
                var before = input.Nodes[i];
                var after = proposed.Nodes[i];
                if (before.ContainsKey(field) == after.ContainsKey(field) && StrictEquals(before[field], after[field])) continue;
                changes.Add(new(before.ContainsKey(field) ? "replace" : "add", $"/nodes/{i}/{field}", after[field]?.DeepClone()));
            }
        }
        return new(true, null, proposed, changes, components, leftRail, rightRail);
    }
}
