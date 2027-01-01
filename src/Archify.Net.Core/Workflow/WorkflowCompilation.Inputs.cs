using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-validation.mjs (v3.3.5) validateReadableInputsBeforeRouting (:653-875), the v2-only typed input diagnostics. Every
// supported fix is verified by recompiling the candidate (AcceptsFix, workflow-compiler.mjs:485).
internal sealed partial class WorkflowCompilation
{
    string UnusedWorkflowId(string collection, string @base) => UnusedWorkflowId(workflow, collection, @base);

    // unusedWorkflowId (workflow-validation.mjs:21-38): unresolved references are reserved too, so the rename cannot take them over.
    internal static string UnusedWorkflowId(WorkflowDoc workflow, string collection, string @base)
    {
        var used = new JsSet<string>();
        foreach (var item in collection == "lanes" ? workflow.Lanes : workflow.Nodes) used.Add(IdKey(item["id"]));
        if (collection == "lanes")
        {
            foreach (var node in workflow.Nodes) used.Add(IdKey(node["lane"]));
            foreach (var group in workflow.Groups ?? []) used.Add(IdKey(group["lane"]));
        }
        else
        {
            foreach (var edge in workflow.Edges)
            {
                used.Add(IdKey(edge["from"]));
                used.Add(IdKey(edge["to"]));
            }
            foreach (var id in workflow.MainPath.AsArrayOrEmpty()) used.Add(IdKey(id));
        }
        for (var suffix = 2; ; suffix += 1)
        {
            var candidate = $"{@base}-{N(suffix)}";
            if (!used.Has(candidate)) return candidate;
        }
    }

    void ValidateReadableInputsBeforeRouting()
    {
        if (workflow.SchemaVersion != 2) return;
        Exception Fail(Diagnostic diagnostic) => ctx.Diagnostics.ThrowDiagnosticError(diagnostic.Message, [diagnostic]);
        static JsSet<string> IdSet(IEnumerable<JsonObject> items)
        {
            var set = new JsSet<string>();
            foreach (var item in items) set.Add(IdKey(item["id"]));
            return set;
        }
        // Sorted by the authored element's own index (an identity lookup, :3047-3055).
        var authoredLanes = workflow.Lanes.ToList();
        Js.Sort(authoredLanes, (left, right) => sourceLanes.Get(left) - sourceLanes.Get(right));
        var authoredNodes = workflow.Nodes.ToList();
        Js.Sort(authoredNodes, (left, right) => sourceNodes.Get(left) - sourceNodes.Get(right));
        var authoredEdges = workflow.Edges.ToList();
        Js.Sort(authoredEdges, (left, right) => sourceEdges.Get(left) - sourceEdges.Get(right));

        var firstLaneIndex = new JsMap<string, int>();
        foreach (var lane in authoredLanes)
        {
            var laneIndex = sourceLanes.Get(lane);
            if (firstLaneIndex.Has(IdKey(lane["id"])))
            {
                var message = $"Workflow lane id \"{Tpl(lane, "id")}\" is duplicated.";
                var replacement = UnusedWorkflowId("lanes", Tpl(lane, "id"));
                var canonicalLaneIndex = workflow.Lanes.FindIndex(candidate => ReferenceEquals(candidate, lane));
                List<string> supportedFixes = AcceptsFix(document => document.Lanes[canonicalLaneIndex]["id"] = replacement)
                    ? [$"rename /lanes/{N(laneIndex)}/id to verified unique id \"{replacement}\""] : [];
                throw Fail(new("workflow/duplicate-lane-id", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "workflow", ["lane"] = lane["id"]?.DeepClone(), ["path"] = $"/lanes/{N(laneIndex)}/id" },
                    new JsonObject
                    {
                        ["duplicateLaneId"] = lane["id"]?.DeepClone(),
                        ["firstPath"] = $"/lanes/{N(firstLaneIndex.Get(IdKey(lane["id"])))}/id",
                        ["duplicatePath"] = $"/lanes/{N(laneIndex)}/id",
                    },
                    supportedFixes, null));
            }
            firstLaneIndex.Set(IdKey(lane["id"]), laneIndex);
        }

        var firstNodeIndex = new JsMap<string, int>();
        foreach (var node in authoredNodes)
        {
            var nodeIndex = sourceNodes.Get(node);
            if (firstNodeIndex.Has(IdKey(node["id"])))
            {
                var message = $"Workflow node id \"{Tpl(node, "id")}\" is duplicated.";
                var replacement = UnusedWorkflowId("nodes", Tpl(node, "id"));
                var canonicalNodeIndex = workflow.Nodes.FindIndex(candidate => ReferenceEquals(candidate, node));
                List<string> supportedFixes = AcceptsFix(document => document.Nodes[canonicalNodeIndex]["id"] = replacement)
                    ? [$"rename /nodes/{N(nodeIndex)}/id to verified unique id \"{replacement}\""] : [];
                throw Fail(new("workflow/duplicate-node-id", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "workflow", ["node"] = node["id"]?.DeepClone(), ["path"] = $"/nodes/{N(nodeIndex)}/id" },
                    new JsonObject
                    {
                        ["duplicateNodeId"] = node["id"]?.DeepClone(),
                        ["firstPath"] = $"/nodes/{N(firstNodeIndex.Get(IdKey(node["id"])))}/id",
                        ["duplicatePath"] = $"/nodes/{N(nodeIndex)}/id",
                    },
                    supportedFixes, null));
            }
            firstNodeIndex.Set(IdKey(node["id"]), nodeIndex);
        }

        // :718-750: unknown edge endpoints and unknown mainPath nodes are reported together.
        var availableNodeIds = SortedNodeIds();
        var references = new List<Diagnostic>();
        foreach (var edge in authoredEdges)
        {
            var edgeIndex = sourceEdges.Get(edge);
            foreach (var (field, endpoint) in ((string, string)[])[("from", "source"), ("to", "target")])
            {
                if (Has(edge[field])) continue;
                var message = $"Workflow edge \"{WorkflowEdgeName(edge)}\" references unknown {endpoint} \"{Tpl(edge, field)}\".";
                references.Add(new("workflow/unknown-edge-endpoint", Severity.Error, message,
                    new JsonObject
                    {
                        ["diagramType"] = "workflow", ["edge"] = edge["id"]?.DeepClone(), ["path"] = $"/edges/{N(edgeIndex)}/{field}",
                        ["from"] = edge["from"]?.DeepClone(), ["to"] = edge["to"]?.DeepClone(),
                    },
                    new JsonObject
                    {
                        ["endpoint"] = endpoint,
                        ["unknownNodeId"] = edge[field]?.DeepClone(),
                        ["availableNodeIds"] = StringArray(availableNodeIds),
                        ["fixVerification"] = ENDPOINT_FIX_VERIFICATION,
                    },
                    [], null));
            }
        }
        references.AddRange(UnknownMainPathDiagnostics(availableNodeIds));
        if (references.Count > 0)
        {
            AddReadableReferenceFixes(references, availableNodeIds);
            throw ctx.Diagnostics.ThrowDiagnosticError(string.Join("\n", references.Select(reference => reference.Message)), references);
        }
        var laneIds = IdSet(workflow.Lanes);
        var availableLaneIds = new List<JsonNode?>();
        foreach (var lane in workflow.Lanes)
        {
            if (!availableLaneIds.Any(seen => StrictEquals(seen, lane["id"]))) availableLaneIds.Add(lane["id"]);
        }
        Js.Sort(availableLaneIds, StableCompare);
        var nodeSourceIndexes = new JsMap<string, int>();
        foreach (var node in authoredNodes) nodeSourceIndexes.Set(IdKey(node["id"]), sourceNodes.Get(node));

        var byLane = new JsMap<string, (JsonNode? Lane, List<Box> Nodes)>();
        foreach (var authoredNode in authoredNodes)
        {
            var nodeIndex = sourceNodes.Get(authoredNode);
            var node = NodeOf(authoredNode["id"])!;
            if (!laneIds.Has(IdKey(Lane(node))))
            {
                var message = $"Workflow node \"{node.Id}\" uses unknown lane \"{Tpl(node.Source, "lane")}\".";
                var canonicalNodeIndex = workflow.Nodes.FindIndex(candidate => StrictEquals(candidate["id"], node.Source["id"]));
                // Prefer lanes where this column and vertical band have room. Recompile
                // only a short list because changing lanes can affect routing anywhere (:765-777).
                var occupiedLanes = new JsSet<string>();
                foreach (var other in nodes.Values)
                {
                    if (other.Id != node.Id && Col(other) == Col(node) && MeasuredIntervalsOverlap(node, other, 8)) occupiedLanes.Add(IdKey(Lane(other)));
                }
                var candidates = availableLaneIds.ToList();
                // `occupiedLanes.has(a) - occupiedLanes.has(b)`: booleans as 0 / 1 (review F6).
                Js.Sort(candidates, (a, b) => (occupiedLanes.Has(IdKey(a)) ? 1 : 0) - (occupiedLanes.Has(IdKey(b)) ? 1 : 0));
                var supportedFixes = candidates.Take(6).SelectMany(laneId =>
                    AcceptsFix(document => document.Nodes[canonicalNodeIndex]["lane"] = laneId?.DeepClone())
                        ? (string[])[$"set /nodes/{N(nodeIndex)}/lane to verified lane id \"{Js.PrimitiveString(laneId)}\""]
                        : []).ToList();
                throw Fail(new("workflow/unknown-node-lane", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "workflow", ["node"] = node.Source["id"]?.DeepClone(), ["path"] = $"/nodes/{N(nodeIndex)}/lane" },
                    new JsonObject
                    {
                        ["unknownLaneId"] = Lane(node)?.DeepClone(),
                        ["availableLaneIds"] = new JsonArray([.. availableLaneIds.Select(laneId => laneId?.DeepClone())]),
                    },
                    supportedFixes, null));
            }
            // ponytail: dead after the schema gate (col is an integer >= 0 there, and measurement keeps it finite); ported, untested.
            if (!IsInteger(Col(node)) || Col(node) < 0 || Col(node) >= layout.ColXs.Length)
            {
                var message = $"Workflow node \"{node.Id}\" uses column {Tpl(node.Source, "col")}, but valid columns are integers 0..{N(layout.ColXs.Length - 1)}.";
                var canonicalNodeIndex = workflow.Nodes.FindIndex(candidate => StrictEquals(candidate["id"], node.Source["id"]));
                var supportedFixes = Enumerable.Range(0, layout.ColXs.Length).SelectMany(col =>
                    AcceptsFix(document => document.Nodes[canonicalNodeIndex]["col"] = col)
                        ? (string[])[$"set /nodes/{N(nodeIndex)}/col to verified column {N(col)}"]
                        : []).ToList();
                throw Fail(new("workflow/invalid-node-column", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "workflow", ["node"] = node.Source["id"]?.DeepClone(), ["path"] = $"/nodes/{N(nodeIndex)}/col" },
                    new JsonObject { ["actualColumn"] = node.Source["col"]?.DeepClone(), ["minimumColumn"] = 0, ["maximumColumn"] = layout.ColXs.Length - 1 },
                    supportedFixes, null));
            }
            if (!Geometry.IsFinitePoint(node.X, node.Y, node.Cx, node.Cy))
            {
                var message = $"Workflow node \"{node.Id}\" produced non-finite coordinates.";
                // `col: authoredNode.col` is dropped by JSON when undefined; the others are `?? null`.
                var authored = new JsonObject();
                if (authoredNode["col"] is { } authoredCol) authored["col"] = authoredCol.DeepClone();
                authored["width"] = authoredNode["width"]?.DeepClone();
                authored["height"] = authoredNode["height"]?.DeepClone();
                authored["yOffset"] = authoredNode["yOffset"]?.DeepClone();
                throw Fail(new("workflow/non-finite-node-geometry", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "workflow", ["node"] = node.Source["id"]?.DeepClone(), ["path"] = $"/nodes/{N(nodeIndex)}" },
                    new JsonObject
                    {
                        ["measuredRect"] = new JsonObject { ["x"] = node.X, ["y"] = node.Y, ["width"] = node.Width, ["height"] = node.Height },
                        ["authored"] = authored,
                    },
                    [], null));
            }
            var key = IdKey(Lane(node));
            byLane.Set(key, (Lane(node), [.. byLane.Get(key).Nodes ?? [], node]));
        }
        // Every overlapping pair is reported at once. Failing on the first pair
        // made an author who stacked two groups of nodes fix one, rerun, and only
        // then learn about the other; the draft already contained both.
        var overlaps = new List<Diagnostic>();
        foreach (var (lane, laneNodes) in byLane.Values)
        {
            for (var left = 0; left < laneNodes.Count; left += 1)
            {
                for (var right = left + 1; right < laneNodes.Count; right += 1)
                {
                    if (!Geometry.RectsOverlap(laneNodes[left], laneNodes[right], 8)) continue;
                    var leftNode = laneNodes[left];
                    var rightNode = laneNodes[right];
                    var rightIndex = nodeSourceIndexes.Get(IdKey(rightNode.Source["id"]));
                    var canonicalNodeIndex = workflow.Nodes.FindIndex(candidate => StrictEquals(candidate["id"], rightNode.Source["id"]));
                    var supportedFixes = Enumerable.Range(0, layout.ColXs.Length).SelectMany(col =>
                        col == Col(rightNode) ? []
                        : AcceptsFix(document => document.Nodes[canonicalNodeIndex]["col"] = col)
                            ? (string[])[$"set /nodes/{N(rightIndex)}/col to verified free column {N(col)}"]
                            : []).ToList();
                    var message = $"Workflow nodes \"{leftNode.Id}\" and \"{rightNode.Id}\" are less than 8px apart in lane \"{Js.PrimitiveString(lane)}\".";
                    static JsonObject Entry(Box node) => new()
                    {
                        ["id"] = node.Source["id"]?.DeepClone(),
                        ["rect"] = new JsonObject { ["x"] = node.X, ["y"] = node.Y, ["width"] = node.Width, ["height"] = node.Height },
                    };
                    overlaps.Add(new("workflow/node-overlap", Severity.Error, message,
                        new JsonObject { ["diagramType"] = "workflow", ["node"] = rightNode.Source["id"]?.DeepClone(), ["path"] = $"/nodes/{N(rightIndex)}" },
                        new JsonObject
                        {
                            ["lane"] = lane?.DeepClone(),
                            ["minimumClearancePx"] = 8,
                            ["nodes"] = new JsonArray(Entry(leftNode), Entry(rightNode)),
                        },
                        supportedFixes, null));
                }
            }
        }
        if (overlaps.Count > 0)
        {
            List<Diagnostic> diagnostics = [.. overlaps, .. PhaseIntervalConflicts(), .. MainPathStepDiagnostics()];
            throw ctx.Diagnostics.ThrowDiagnosticError(diagnostics.Count == 1
                ? diagnostics[0].Message
                : $"Workflow layout validation failed:\n- {string.Join("\n- ", diagnostics.Select(entry => entry.Message))}", diagnostics);
        }
    }

    // verticalIntervalsOverlap (workflow-layout.mjs:294-299) over measured nodes: `{ ...node }` keeps the authored yOffset, and
    // authoredNodeHeight reads the measured height.
    static bool MeasuredIntervalsOverlap(Box a, Box b, double clearance)
    {
        static double Height(Box node) => double.IsFinite(node.Height) ? node.Height : node.Source["tag"].Truthy() ? 68 : 52;
        return Math.Abs(NumberOr0(a.Source["yOffset"]) - NumberOr0(b.Source["yOffset"])) < Height(a) / 2 + Height(b) / 2 + clearance;
    }
}
