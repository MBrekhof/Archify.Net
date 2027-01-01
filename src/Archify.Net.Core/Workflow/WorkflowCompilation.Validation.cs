using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-validation.mjs createWorkflowValidation: validateWorkflow and the helpers it shares with the readable-v2 input gate
// (validateReadableInputsBeforeRouting, in WorkflowCompilation.Inputs.cs). validateReadableNodeText is in WorkflowCompilation.Svg.cs; the readable pinned-geometry driver is in WorkflowCompilation.Routing.cs, its per-edge pin checks in
// WorkflowCompilation.Pins.cs.
internal sealed partial class WorkflowCompilation
{
    // workflow-validation.mjs:19
    const string ENDPOINT_FIX_VERIFICATION = "Returned suggestions were verified by applying all repoints for each suggested ID together and recompiling.";

    List<string> SortedNodeIds()
    {
        var ids = nodes.Keys.ToList();
        Js.Sort(ids, StableCompare);
        return ids;
    }

    static JsonArray StringArray(IEnumerable<string> values) => new([.. values.Select(value => (JsonNode?)value)]);

    // verifiedEndpointFixes (workflow-compiler.mjs:540-591): the candidates ranked, at most six probed, three suggested.
    List<string> VerifiedEndpointFixes(JsonNode? unknownId, List<string> candidates)
    {
        if (!discoverFixes) return [];
        bool IsUnknown(JsonNode? id) => StrictEquals(id, unknownId);
        var affectedEdges = workflow.Edges.Where(edge => IsUnknown(edge["from"]) || IsUnknown(edge["to"])).ToList();
        var invalidSelfLoopEndpoints = new JsSet<string>();
        foreach (var edge in affectedEdges)
        {
            if (workflow.SchemaVersion != 1 || edge.Str("route") != "return-left")
                invalidSelfLoopEndpoints.Add(IdKey(IsUnknown(edge["from"]) ? edge["to"] : edge["from"]));
        }
        if (workflow.SchemaVersion != 1 && invalidSelfLoopEndpoints.Has(IdKey(unknownId))) return [];

        var mainPath = workflow.MainPath.AsArrayOrEmpty().ToList();
        var onMainPath = steps.MainPathSteps.Has(IdKey(unknownId));
        var pathPairs = onMainPath
            ? Enumerable.Range(0, Math.Max(0, mainPath.Count - 1)).Select(index => (From: mainPath[index], To: mainPath[index + 1]))
                .Where(pair => IsUnknown(pair.From) || IsUnknown(pair.To)).ToList()
            : [];
        static string EdgeKey(string from, string to) => $"{from}\0{to}";
        var edgePairs = new JsSet<string>();
        if (onMainPath) foreach (var edge in workflow.Edges) edgePairs.Add(EdgeKey(IdKey(edge["from"]), IdKey(edge["to"])));
        var directions = affectedEdges.Select(edge => (
            Other: NodeOf(IsUnknown(edge["from"]) ? edge["to"] : edge["from"]),
            Direction: (IsUnknown(edge["from"]) ? 1 : -1) * (edge.Str("route") == "return-left" ? -1 : 1))).ToList();
        static double Sign(double value) => double.IsNaN(value) ? double.NaN : Math.Sign(value);
        var unknownText = unknownId is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

        var ranked = candidates.Select(id =>
        {
            var col = Col(nodes.Get(id)!);
            var pathConflicts = pathPairs.Count(pair =>
            {
                var source = IsUnknown(pair.From) ? id : IdKey(pair.From);
                var target = IsUnknown(pair.To) ? id : IdKey(pair.To);
                double? sourceCol = NodeOf(source) is { } s ? Col(s) : null;
                double? targetCol = NodeOf(target) is { } t ? Col(t) : null;
                return sourceCol > targetCol
                    || (!edgePairs.Has(EdgeKey(IdKey(pair.From), IdKey(pair.To))) && !edgePairs.Has(EdgeKey(source, target)));
            });
            // Same-column routes are plausible, but a route with room to run in
            // its expected direction should reach the verifier first.
            var directionScore = directions.Aggregate(0.0, (score, entry) => score + (entry.Other is not null ? Sign(Col(entry.Other) - col) * entry.Direction : 0));
            var prefix = 0;
            while (prefix < unknownText.Length && prefix < id.Length && id[prefix] == unknownText[prefix]) prefix += 1;
            return (Id: id, PathConflicts: pathConflicts, RepeatsStep: onMainPath && steps.MainPathSteps.Has(id), DirectionScore: directionScore, Prefix: prefix);
        }).ToList();
        static int Flag(bool value) => value ? 1 : 0;
        Js.Sort(ranked, (a, b) => Js.Or(a.PathConflicts - b.PathConflicts,
            Js.Or(Flag(a.RepeatsStep) - Flag(b.RepeatsStep),
            Js.Or(Flag(invalidSelfLoopEndpoints.Has(a.Id)) - Flag(invalidSelfLoopEndpoints.Has(b.Id)),
            Js.Or(b.DirectionScore - a.DirectionScore,
            Js.Or(b.Prefix - a.Prefix, StableCompare(a.Id, b.Id)))))));

        var verified = new List<string>();
        foreach (var candidate in ranked.Take(WorkflowCompiler.MaxEndpointFixProbes))
        {
            if (!AcceptsFix(document => RepointReferences(document, unknownId, candidate.Id))) continue;
            verified.Add(candidate.Id);
            if (verified.Count == WorkflowCompiler.MaxEndpointSuggestions) break;
        }
        return [.. verified.SelectMany(nodeId => UnknownIdReferenceFixes(unknownId, nodeId))];
    }

    // phaseIntervalConflicts (workflow-validation.mjs:167-216): one `workflow/phase-overlap` per overlapping pair of valid phase
    // ranges, at most 32; the first carries the number of pairs left out.
    List<Diagnostic> PhaseIntervalConflicts()
    {
        const int MAX_CONFLICTS = 32, MAX_SHARED_NODES = 24;
        var authored = qualityResolvedWorkflow.Phases ?? [];
        var phases = new List<(JsonObject Phase, double FromCol, double ToCol, string Path)>();
        for (var index = 0; index < authored.Count; index++)
        {
            var (fromCol, toCol) = (authored[index].Num("fromCol"), authored[index].Num("toCol"));
            if (IsInteger(fromCol) && IsInteger(toCol) && fromCol >= 0 && toCol < layout.ColXs.Length && fromCol <= toCol)
                phases.Add((authored[index], fromCol!.Value, toCol!.Value, $"/phases/{N(index)}"));
        }
        Js.Sort(phases, (a, b) => Js.Or(a.FromCol - b.FromCol, Js.Or(a.ToCol - b.ToCol, StableCompare(a.Phase["id"], b.Phase["id"]))));
        // Keyed by the authored col; only integer columns are ever looked up.
        var nodesByCol = new Dictionary<double, List<JsonNode?>>();
        foreach (var node in qualityResolvedWorkflow.Nodes)
        {
            if (node.Num("col") is not { } col) continue;
            if (!nodesByCol.TryGetValue(col, out var ids)) nodesByCol[col] = ids = [];
            ids.Add(node["id"]);
        }
        JsonObject PhaseJson((JsonObject Phase, double FromCol, double ToCol, string Path) entry)
        {
            var json = new JsonObject();
            if (entry.Phase.ContainsKey("id")) json["id"] = entry.Phase["id"]?.DeepClone();
            json["fromCol"] = entry.FromCol;
            json["toCol"] = entry.ToCol;
            json["path"] = entry.Path;
            return json;
        }
        var conflicts = new List<Diagnostic>();
        var totalPairs = 0;
        for (var index = 0; index < phases.Count; index++)
        {
            var earlier = phases[index];
            for (var next = index + 1; next < phases.Count; next++)
            {
                var later = phases[next];
                if (later.FromCol > earlier.ToCol) break;
                totalPairs += 1;
                if (conflicts.Count >= MAX_CONFLICTS) continue;
                var end = Math.Min(earlier.ToCol, later.ToCol);
                var shared = new List<JsonNode?>();
                for (var col = later.FromCol; col <= end; col++)
                {
                    if (nodesByCol.TryGetValue(col, out var ids)) shared.AddRange(ids);
                }
                var evidence = new JsonObject
                {
                    ["phases"] = new JsonArray(PhaseJson(earlier), PhaseJson(later)),
                    ["sharedColumns"] = new JsonArray(later.FromCol, end),
                    ["sharedNodeIds"] = new JsonArray([.. shared.Take(MAX_SHARED_NODES).Select(id => id?.DeepClone())]),
                };
                if (shared.Count > MAX_SHARED_NODES) evidence["sharedNodeCount"] = shared.Count;
                var (earlierId, laterId) = (Tpl(earlier.Phase, "id"), Tpl(later.Phase, "id"));
                List<string> supportedFixes = ["Check which phase owns the shared steps and update the authored phase ranges to match."];
                if (earlier.ToCol < later.ToCol)
                    supportedFixes.Add($"To keep the shared steps in \"{earlierId}\", start at col {N(earlier.ToCol + 1)} or later for \"{laterId}\".");
                if (earlier.FromCol < later.FromCol)
                    supportedFixes.Add($"To keep the shared steps in \"{laterId}\", end \"{earlierId}\" at col {N(later.FromCol - 1)} or earlier.");
                conflicts.Add(new("workflow/phase-overlap", Severity.Error,
                    $"Phase \"{laterId}\" ({N(later.FromCol)}..{N(later.ToCol)}) overlaps phase \"{earlierId}\" ({N(earlier.FromCol)}..{N(earlier.ToCol)}) — phase ranges are inclusive and must be disjoint.",
                    new JsonObject { ["diagramType"] = "workflow", ["path"] = later.Path }, evidence, supportedFixes, null));
            }
        }
        if (totalPairs > MAX_CONFLICTS) conflicts[0].Evidence["omittedConflictPairs"] = totalPairs - MAX_CONFLICTS;
        return conflicts;
    }

    // unknownMainPathDiagnostics (workflow-validation.mjs:218-231). The caller fills supportedFixes.
    List<Diagnostic> UnknownMainPathDiagnostics(List<string> availableNodeIds)
    {
        var diagnostics = new List<Diagnostic>();
        var mainPath = workflow.MainPath.AsArrayOrEmpty().ToList();
        for (var index = 0; index < mainPath.Count; index++)
        {
            var id = mainPath[index];
            if (Has(id)) continue;
            diagnostics.Add(new("workflow/unknown-endpoint", Severity.Error, $"mainPath references unknown node \"{Js.PrimitiveString(id)}\".",
                new JsonObject { ["diagramType"] = "workflow", ["mainPath"] = id?.DeepClone(), ["path"] = $"/mainPath/{N(index)}" },
                new JsonObject { ["unknownNodeId"] = id?.DeepClone(), ["availableNodeIds"] = StringArray(availableNodeIds), ["fixVerification"] = ENDPOINT_FIX_VERIFICATION },
                [], null));
        }
        return diagnostics;
    }

    // addReadableReferenceFixes (workflow-validation.mjs:233-249): the replacement list sits on the first diagnostic only.
    void AddReadableReferenceFixes(List<Diagnostic> diagnostics, List<string> availableNodeIds)
    {
        if (diagnostics.Count == 0) return;
        var primary = diagnostics[0];
        var primaryPath = primary.Subject["path"];
        foreach (var sibling in diagnostics.Skip(1))
        {
            sibling.Evidence.Remove("availableNodeIds");
            sibling.Evidence["availableNodeIdsAt"] = primaryPath?.DeepClone();
            sibling.Evidence["availableNodeCount"] = availableNodeIds.Count;
        }
        var unknownNodeId = primary.Evidence["unknownNodeId"];
        // A complete repoint for one ID still leaves any other missing IDs unresolved.
        if (diagnostics.Skip(1).Any(sibling => !StrictEquals(sibling.Evidence["unknownNodeId"], unknownNodeId))) return;
        diagnostics[0] = primary with { SupportedFixes = VerifiedEndpointFixes(unknownNodeId, availableNodeIds) };
        if (diagnostics[0].SupportedFixes.Count == 0) return;
        for (var index = 1; index < diagnostics.Count; index++)
            diagnostics[index] = diagnostics[index] with { SupportedFixes = [$"See the complete replacement list on {Js.PrimitiveString(primaryPath)}."] };
    }

    List<Diagnostic> MainPathStepDiagnostics()
    {
        var mainPath = workflow.MainPath.AsArrayOrEmpty().ToList();
        var edges = qualityResolvedWorkflow.Edges;
        var diagnostics = new List<Diagnostic>();
        for (var index = 0; index < mainPath.Count - 1; index++)
        {
            var (from, to) = (mainPath[index], mainPath[index + 1]);
            if (NodeOf(from) is not { } source || NodeOf(to) is not { } target) continue;
            var fromPath = $"/mainPath/{N(index)}";
            var toPath = $"/mainPath/{N(index + 1)}";
            var step = $"mainPath step \"{Js.PrimitiveString(from)}\" -> \"{Js.PrimitiveString(to)}\"";
            JsonObject Subject(string path) => new() { ["diagramType"] = "workflow", ["from"] = from?.DeepClone(), ["to"] = to?.DeepClone(), ["path"] = path };
            if (!edges.Any(edge => StrictEquals(edge["from"], from) && StrictEquals(edge["to"], to)))
            {
                var adjacentEdges = new JsonArray();
                for (var edgeIndex = 0; edgeIndex < edges.Count; edgeIndex++)
                {
                    var edge = edges[edgeIndex];
                    if (StrictEquals(edge["from"], from) || StrictEquals(edge["to"], to))
                        adjacentEdges.Add(new JsonObject { ["from"] = edge["from"]?.DeepClone(), ["to"] = edge["to"]?.DeepClone(), ["path"] = $"/edges/{N(edgeIndex)}" });
                }
                diagnostics.Add(new("workflow/main-path-missing-edge", Severity.Error,
                    $"{step} has no matching edge — consecutive mainPath entries require a direct edge.", Subject(fromPath),
                    new JsonObject { ["fromPath"] = fromPath, ["toPath"] = toPath, ["adjacentEdges"] = adjacentEdges },
                    ["Check the source for the intended mainPath steps and direct relationships."], null));
            }
            var (fromCol, toCol) = (source.Source["col"], target.Source["col"]);
            if (Col(target) < Col(source))
                diagnostics.Add(new("workflow/main-path-backward-step", Severity.Error,
                    $"{step} moves backward from col {Tpl(source.Source, "col")} to {Tpl(target.Source, "col")}.", Subject(toPath),
                    new JsonObject { ["fromPath"] = fromPath, ["toPath"] = toPath, ["fromCol"] = fromCol?.DeepClone(), ["toCol"] = toCol?.DeepClone() },
                    ["Keep the transition in edges. Place consecutive mainPath steps in the same or a later column, even across lanes. If the story wraps to the left, limit the optional mainPath to a continuous forward section."],
                    null));
        }
        return diagnostics;
    }

    List<SceneObstacle> RenderedHeadingObstacles() =>
    [
        .. WorkflowSceneLabelObstacles().Where(obstacle => obstacle.Kind != "phase-header"),
        .. (workflow.Phases ?? []).Where(phase => ValidSpan(phase, layout.ColXs.Length)).SelectMany(phase =>
        {
            var paint = PhasePaint(phase);
            return new[] { paint.Chip, paint.Rule };
        }),
    ];

    static int ReceiptSegmentIndex(IReadOnlyList<Pt> points, Pt start, Pt end)
    {
        const double epsilon = 0.0001;
        var span = Js.Hypot(end.X - start.X, end.Y - start.Y);
        var bestIndex = points.Count - 2;
        double bestLength = 0;
        for (var index = 0; index < points.Count - 1; index++)
        {
            var (a, b) = (points[index], points[index + 1]);
            var horizontal = Math.Abs(a.Y - b.Y) <= epsilon && Math.Abs(start.Y - end.Y) <= epsilon && Math.Abs(a.Y - start.Y) <= epsilon;
            var vertical = Math.Abs(a.X - b.X) <= epsilon && Math.Abs(start.X - end.X) <= epsilon && Math.Abs(a.X - start.X) <= epsilon;
            if (!horizontal && !vertical) continue;
            var axis = horizontal ? 0 : 1;
            var low = Math.Max(Math.Min(Ax(a, axis), Ax(b, axis)), Math.Min(Ax(start, axis), Ax(end, axis)));
            var high = Math.Min(Math.Max(Ax(a, axis), Ax(b, axis)), Math.Max(Ax(start, axis), Ax(end, axis)));
            var length = high - low;
            if (length + epsilon >= span) return index;
            if (length > bestLength) (bestLength, bestIndex) = (length, index);
        }
        return bestIndex;
    }

    // The automatic corridor check includes even the shortest reversed
    // entry. Authored geometry retains its separate sub-8px diagnostic.
    void CheckReversedEntries(List<JsonObject> edges, List<string> problems)
    {
        static bool Pinned(JsonObject edge) => HasAbsoluteRoutePins(edge) || (edge.Str("route") is { } route && route != "auto");
        static string Name(JsonObject edge) => edge["id"].Truthy() ? Js.PrimitiveString(edge["id"]) : $"{Tpl(edge, "from")}->{Tpl(edge, "to")}";
        static string Rounded(Pt point) => $"{N(Js.Round(point.X * 10) / 10)}, {N(Js.Round(point.Y * 10) / 10)}";
        var routed = edges.Select(PathPoints).ToList();
        for (var leftIndex = 0; leftIndex < routed.Count; leftIndex++)
        {
            for (var rightIndex = 0; rightIndex < routed.Count; rightIndex++)
            {
                if (leftIndex == rightIndex) continue;
                var hits = Geometry.ReversedEntryOverlaps(routed[leftIndex], routed[rightIndex]);
                if (hits.Count == 0) continue;
                var reverseHits = Geometry.ReversedEntryOverlaps(routed[rightIndex], routed[leftIndex]);
                foreach (var hit in hits)
                {
                    if (hit.Length + 0.0001 >= 8) continue;
                    if (reverseHits.Any(other => Geometry.SameReversedEntrySpan(hit, other)) && rightIndex < leftIndex) continue;
                    var (left, right) = (edges[leftIndex], edges[rightIndex]);
                    var pinned = Pinned(left) || Pinned(right);
                    var severity = pinned || resolvedQualityProfile == "showcase" ? Severity.Error : Severity.Warning;
                    var length = Js.Round(hit.Length * 10) / 10;
                    var message = $"[composition/reversed-entry-overlap] {Name(left)} runs against the entry of {Name(right)} for {N(length)}px at [{Rounded(hit.Start)}] -> [{Rounded(hit.End)}].";
                    workflowDiagnostics.Add(new("composition/reversed-entry-overlap", severity, message,
                        Geometry.RelationshipSubject("workflow", "edges", leftIndex, left),
                        new JsonObject
                        {
                            ["otherRelationship"] = Geometry.RelationshipSubject("workflow", "edges", rightIndex, right),
                            ["otherSegmentIndex"] = ReceiptSegmentIndex(routed[rightIndex], hit.Start, hit.End),
                            ["overlapLengthPx"] = length,
                            ["from"] = PtJson(hit.Start),
                            ["to"] = PtJson(hit.End),
                            ["segmentIndex"] = ReceiptSegmentIndex(routed[leftIndex], hit.Start, hit.End),
                            ["pinned"] = pinned,
                        },
                        ["keep the authored port and choose a corridor that does not reverse along the other edge's entry"], null));
                    if (severity == Severity.Error) problems.Add(message);
                }
            }
        }
    }

    // A label over a card or a heading, with the problem it raised and everything a moved label has to clear.
    sealed record LabelOverlap(int Index, int EdgeIndex, LabelRect Rect, Box Obstacle, string Kind, IReadOnlyList<Box> Blockers);

    static Box ObstacleBox(SceneObstacle obstacle) => new()
    {
        Id = obstacle.Id is null ? "undefined" : Js.PrimitiveString(obstacle.Id), Source = [], X = obstacle.X, Y = obstacle.Y, Width = obstacle.Width, Height = obstacle.Height,
    };

    // Collect the whole scene before probing any edit. Identify collisions
    // by authored edge and obstacle, since text can repeat and pinning a
    // label can change the coordinates in another diagnostic.
    void SuggestLabelRepairs(List<LabelOverlap> overlaps, JsMap<int, string> labelProblemKeys, List<string> problems)
    {
        if (overlaps.Count == 0 && labelRepairIndex is null) return;
        var keys = problems.Select((message, index) => labelProblemKeys.Get(index) ?? message).ToList();
        if (labelRepairIndex is { } repaired && !overlaps.Any(hit => hit.EdgeIndex == repaired)) labelRepairProblems = keys;
        var preExistingProblems = keys.ToHashSet(StringComparer.Ordinal);
        // Separate budgets keep a batch of node collisions from crowding out
        // heading repairs. Each label has at most four independent edits.
        int nodeProbes = 8, headingProbes = 8;
        foreach (var (index, edgeIndex, rect, obstacle, kind, blockers) in overlaps)
        {
            var isNode = kind == "node";
            bool RepairFits(JsonObject edit)
            {
                if (!discoverFixes || (isNode ? nodeProbes : headingProbes) == 0) return false;
                if (isNode) nodeProbes--; else headingProbes--;
                return CompileLabelRepair(edgeIndex, edit, preExistingProblems);
            }
            var hint = Geometry.MeasureLabelObstacleFix(rect, rect.Lx ?? double.NaN, rect.Ly ?? double.NaN, obstacle, kind, viewBox, blockers,
                exactOnly: !discoverFixes || (isNode ? nodeProbes : headingProbes) == 0, repairFits: RepairFits);
            problems[index] += $"\n{hint.Message}";
            if (isNode) continue;
            workflowDiagnostics.Add(new("workflow/label-heading-overlap", Severity.Error, problems[index],
                new JsonObject
                {
                    ["diagramType"] = "workflow", ["path"] = $"/edges/{N(edgeIndex)}", ["edge"] = rect.Relation["id"]?.DeepClone(), ["label"] = rect.Label,
                    ["obstacle"] = kind, ["obstacleId"] = obstacle.Id,
                },
                new JsonObject
                {
                    ["labelRect"] = new JsonArray(rect.X, rect.Y, rect.Width, rect.Height),
                    ["obstacleRect"] = new JsonArray(obstacle.X, obstacle.Y, obstacle.Width, obstacle.Height),
                },
                [], null));
        }
    }

    void ValidateWorkflow()
    {
        // Report edges by their authored index; the canonical order is internal.
        var authoredEdges = qualityResolvedWorkflow.Edges;
        var problems = new List<string>();
        // ponytail: the nodes/edges/phases/groups/mainPath/cards array checks (:2709-2726) are the WorkflowDoc's types.
        if (workflow.SchemaVersion != 1 && workflow.SchemaVersion != 2) problems.Add("Workflow files must set \"schema_version\" to 1 or 2.");
        if (workflow.DiagramType != "workflow") problems.Add($"Unsupported diagram_type \"{workflow.DiagramType ?? "undefined"}\". Expected \"workflow\".");
        if (!workflow.Meta["title"].Truthy()) problems.Add("Workflow files must include meta.title.");
        if (workflow.Lanes.Count == 0) problems.Add("Workflow files must include at least one lane.");
        // Unreachable (TEST-004 survey; argued, not probed): every check above is a schema rule (schema_version enum, diagram_type const,
        // meta.title required minLength 1, lanes minItems 1, array types) and validateSchema runs first (workflow-compiler.mjs:1388),
        // returning compilerFailure before validateWorkflow (:1405-1410). canonicalReadableWorkflow (:1411) changes none of those fields.
        // The later problem list throws at :3031 instead of this site (:2728).
        if (problems.Count > 0)
            throw ctx.Diagnostics.ThrowDiagnosticProblems("Workflow layout validation failed", problems, subject: new JsonObject { ["diagramType"] = "workflow" });

        EnforceLegacyColumnCapacity();

        var laneIds = new JsSet<string>();
        foreach (var lane in workflow.Lanes) laneIds.Add(IdKey(lane["id"]));
        if (laneIds.Count != workflow.Lanes.Count) problems.Add("Lane ids must be unique.");
        if (nodes.Count != workflow.Nodes.Count) problems.Add("Node ids must be unique.");
        var phaseIds = new JsSet<string>();
        foreach (var phase in workflow.Phases ?? []) phaseIds.Add(IdKey(phase["id"]));
        if (phaseIds.Count != (workflow.Phases?.Count ?? 0)) problems.Add("Phase ids must be unique.");
        var groupIds = new JsSet<string>();
        foreach (var group in workflow.Groups ?? []) groupIds.Add(IdKey(group["id"]));
        if (groupIds.Count != (workflow.Groups?.Count ?? 0)) problems.Add("Group ids must be unique.");

        var brandRailFailures = new List<(Box Node, BrandMarks.BrandTopRail Rail, string Message, double RequiredWidthPx, List<string> TextFitProblems)>();
        foreach (var node in nodes.Values)
        {
            var source = node.Source;
            if (!laneIds.Has(IdKey(source["lane"])))
            {
                problems.Add($"Node \"{node.Id}\" uses unknown lane \"{Tpl(source, "lane")}\".");
                continue;
            }
            var col = source.Num("col");
            if (!IsInteger(col) || col < 0 || col >= layout.ColXs.Length)
            {
                problems.Add($"Node \"{node.Id}\" uses column {Tpl(source, "col")}, but valid columns are integers 0..{N(layout.ColXs.Length - 1)}.");
                continue;
            }
            if (!Geometry.IsFinitePoint(node.X, node.Y, node.Cx, node.Cy))
            {
                problems.Add($"Node \"{node.Id}\" produced non-finite coordinates — check col, width, height, and yOffset are numbers.");
                continue;
            }
            // workflow-validation.mjs:342-365: a brand top-rail failure carries the other text problems in one message; otherwise
            // each overflow is also a typed diagnostic.
            var text = WorkflowScene.MeasureWorkflowNodeText(source, node.Width, node.Brand, node.Card, WorkflowScene.NodeFonts(layout));
            if (text.BrandRail is { } rail)
            {
                var requiredWidthPx = Math.Max(rail.MinimumWidthPx, text.OrdinaryRequiredWidthPx);
                var message = string.Join("\n  ", [rail.Message, .. text.SecondaryProblems]);
                brandRailFailures.Add((node, rail, message, requiredWidthPx, text.SecondaryProblems));
                problems.Add(message);
            }
            else
            {
                problems.AddRange(text.Problems);
                if (text.Overflows.Count > 0)
                {
                    var index = workflow.Nodes.FindLastIndex(candidate => StrictEquals(candidate["id"], source["id"]));
                    string? authoredPath = index >= 0 && sourceNodes.Has(workflow.Nodes[index]) ? $"/nodes/{N(sourceNodes.Get(workflow.Nodes[index]))}" : null;
                    foreach (var overflow in text.Overflows)
                    {
                        var subject = new JsonObject { ["diagramType"] = "workflow", ["node"] = source["id"]?.DeepClone() };
                        if (authoredPath is not null) subject["path"] = $"{authoredPath}/{overflow.Field}";
                        workflowDiagnostics.Add(new($"workflow/node-{overflow.Field}-overflow", Severity.Error, overflow.Message, subject,
                            new JsonObject { ["widthPx"] = node.Width, ["requiredWidthPx"] = overflow.RequiredWidthPx }, [], null));
                    }
                }
            }

            var top = lanes.LaneTop(source["lane"]);
            var contentTop = top + layout.LaneTitleH + lanes.LaneGroupHeaderH(source["lane"]);
            var (laneLeft, laneWidth) = layout.ColumnFrames?.Has(IdKey(source["lane"])) == true ? layout.ColumnFrames.Get(IdKey(source["lane"])) : (layout.LaneX, layout.LaneW);
            if (node.X < laneLeft || node.X + node.Width > laneLeft + laneWidth)
                problems.Add($"Node \"{node.Id}\" exceeds the horizontal bounds of lane \"{Tpl(source, "lane")}\".");
            if (node.Y < contentTop || node.Y + node.Height > top + lanes.LaneHeight(source["lane"]))
                problems.Add($"Node \"{node.Id}\" collides with the title or boundary of lane \"{Tpl(source, "lane")}\".");
        }

        foreach (var phase in workflow.Phases ?? [])
        {
            var fromCol = phase.Num("fromCol");
            var toCol = phase.Num("toCol");
            if (!IsInteger(fromCol) || !IsInteger(toCol))
            {
                problems.Add($"Phase \"{Tpl(phase, "id")}\" must use integer fromCol/toCol values.");
                continue;
            }
            if (fromCol < 0 || toCol >= layout.ColXs.Length || fromCol > toCol)
                problems.Add($"Phase \"{Tpl(phase, "id")}\" uses invalid columns {Tpl(phase, "fromCol")}..{Tpl(phase, "toCol")}; use an ordered range within 0..{N(layout.ColXs.Length - 1)}.");
            var estLabelW = Utils.TextUnits(phase.Str("label")) * 5.6;
            var width = PhaseSpan(phase).Width;
            if (estLabelW > width + 8)
                problems.Add($"Phase label \"{Tpl(phase, "label")}\" (~{N(Js.Round(estLabelW))}px) is wider than its {N(Js.Round(width))}px span — shorten the label or widen the phase range.");
        }
        foreach (var diagnostic in PhaseIntervalConflicts())
        {
            problems.Add(diagnostic.Message);
            workflowDiagnostics.Add(diagnostic);
        }

        foreach (var group in workflow.Groups ?? [])
        {
            if (!laneIds.Has(IdKey(group["lane"])))
            {
                problems.Add($"Group \"{Tpl(group, "id")}\" uses unknown lane \"{Tpl(group, "lane")}\".");
                continue;
            }
            var fromCol = group.Num("fromCol");
            var toCol = group.Num("toCol");
            if (!IsInteger(fromCol) || !IsInteger(toCol))
            {
                problems.Add($"Group \"{Tpl(group, "id")}\" must use integer fromCol/toCol values.");
                continue;
            }
            if (fromCol < 0 || toCol >= layout.ColXs.Length || fromCol > toCol)
                problems.Add($"Group \"{Tpl(group, "id")}\" uses invalid columns {Tpl(group, "fromCol")}..{Tpl(group, "toCol")}; use an ordered range within 0..{N(layout.ColXs.Length - 1)}.");
            var contained = nodes.Values.Any(node => StrictEquals(Lane(node), group["lane"]) && Col(node) >= fromCol && Col(node) <= toCol);
            if (!contained)
                problems.Add($"Group \"{Tpl(group, "id")}\" does not contain any nodes — align its lane/columns with the parallel or branch work it frames.");
        }

        var byLane = new JsMap<string, (JsonNode? Lane, List<Box> Nodes)>();
        foreach (var node in nodes.Values)
        {
            var key = IdKey(Lane(node));
            byLane.Set(key, (Lane(node), [.. byLane.Get(key).Nodes ?? [], node]));
        }
        foreach (var (lane, laneNodes) in byLane.Values)
        {
            for (var i = 0; i < laneNodes.Count; i++)
            {
                for (var j = i + 1; j < laneNodes.Count; j++)
                {
                    if (Geometry.RectsOverlap(laneNodes[i], laneNodes[j], 8))
                        problems.Add($"Nodes \"{laneNodes[i].Id}\" and \"{laneNodes[j].Id}\" are less than 8px apart in lane \"{Js.PrimitiveString(lane)}\" — move one to another col, adjust yOffset, or reduce width/height.");
                }
            }
        }

        var shortStackGaps = new List<JsonObject>();
        foreach (var edge in workflow.Edges)
        {
            if (!Has(edge["from"])) problems.Add($"Edge \"{TplOr(edge, "label", "from")}\" references unknown source \"{Tpl(edge, "from")}\".");
            if (!Has(edge["to"])) problems.Add($"Edge \"{TplOr(edge, "label", "to")}\" references unknown target \"{Tpl(edge, "to")}\".");
            if (Has(edge["from"]) && Has(edge["to"]))
            {
                var routed = PathFor(edge);
                // A single-column stack whose authored gap is too short for a straight arrow.
                if (layout.NodeOffsets is { } offsets && offsets.Has(IdKey(edge["from"])) && offsets.Has(IdKey(edge["to"])) && routed.Points.Count > 2)
                {
                    var from = NodeOf(edge["from"])!;
                    var to = NodeOf(edge["to"])!;
                    var gapPx = to.Y - (from.Y + from.Height);
                    if (gapPx < HardRouteRhythm.Direct)
                        shortStackGaps.Add(new JsonObject { ["from"] = from.Source["id"]?.DeepClone(), ["to"] = to.Source["id"]?.DeepClone(), ["gapPx"] = gapPx, ["requiredGapPx"] = AutomaticStackGap(edge) });
                }
                if (routed.Points.Count == 2)
                {
                    var (start, end) = (routed.Points[0], routed.Points[1]);
                    var segmentLength = Js.Hypot(end.X - start.X, end.Y - start.Y);
                    if (segmentLength < 28)
                        problems.Add($"Edge \"{Tpl(edge, "from")}\" -> \"{Tpl(edge, "to")}\" is too short ({N(Js.Round(segmentLength))}px; minimum 28px) — move the nodes farther apart or use a verified orthogonal route with readable clearance.");
                }
            }
        }
        if (shortStackGaps.Count > 0)
        {
            const double requiredGapPx = HardRouteRhythm.Direct;
            var gaps = string.Join("; ", shortStackGaps.Select(gap => $"{Tpl(gap, "from")} -> {Tpl(gap, "to")}: {N(gap.Num("requiredGapPx")!.Value)}px"));
            workflowDiagnostics.Add(new("workflow/vertical-stack-clearance", Severity.Warning,
                $"{N(shortStackGaps.Count)} connection(s) in the vertical stack bend around nodes because the authored gaps are below the {N(requiredGapPx)}px straight-arrow minimum.",
                new JsonObject { ["diagramType"] = "workflow", ["lane"] = Lane(NodeOf(shortStackGaps[0]["from"])!)?.DeepClone() },
                new JsonObject { ["requiredGapPx"] = requiredGapPx, ["connections"] = new JsonArray([.. shortStackGaps]) },
                [
                    "If spacing is flexible, omit yOffset from every node so the compiler places the steps in edge order with room for straight arrows.",
                    $"To control the spacing yourself, increase each reported border-to-border gap to its requiredGapPx ({gaps}) and revalidate.",
                ], null));
        }

        var sink = ctx.Diagnostics;
        var endpointIds = new JsSet<string>();
        foreach (var id in nodes.Keys) endpointIds.Add(id);
        var profile = workflow.Meta.Str("quality_profile");
        problems.AddRange(Geometry.CleanEndpointSideProblems(sink, authoredEdges, endpointIds, PathPoints, "workflow", "edges",
            edge => EdgeSides(edge).FromSide, edge => EdgeSides(edge).ToSide,
            routeHint: "keep automatic routing, or choose fromSide/toSide and via points whose first and final segments cross node borders perpendicularly"));
        // Shared checks name any controls present on their relations. Keep
        // routing on the original objects while exposing only logical choices.
        var manual = authoredEdges.Any(HasAbsoluteRoutePins);
        var relations = manual ? authoredEdges : [.. authoredEdges.Select((edge, index) =>
        {
            var logical = new JsonObject();
            foreach (var key in (string[])["id", "from", "to", "label", "role", "variant", "width"])
                if (edge.ContainsKey(key)) logical[key] = edge[key]?.DeepClone();
            logical["index"] = index;
            return logical;
        })];
        List<Pt> Points(JsonObject relation) => PathPoints(manual ? relation : authoredEdges[(int)relation.Num("index")!.Value]);
        problems.AddRange(Geometry.CleanFlowProblems(sink, relations, nodes.Values, Points, "workflow", "edges", "node",
            routeHint: manual
                ? "adjust fromSide/toSide, set route/via or channel coordinates, or move the node to a clearer lane/column"
                : "move the node to a clearer lane/column or reorder independent steps within their lanes"));
        problems.AddRange(Geometry.CleanCrossingProblems(sink, relations, endpointIds, Points, "workflow", "edges",
            profile: profile, profileIsAuthoritative: true,
            mergeForwardCollinearWaypoints: V2,
            includeSharedEndpoints: (_, _) => V2,
            warnInStandard: V2,
            onDiagnostic: V2 ? workflowDiagnostics.Add : null,
            routeHint: manual
                ? "adjust route/via, bias, or channel coordinates so the edges use separate lane corridors"
                : "order independent branches consistently across lanes so their edges do not cross"));
        problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, relations, endpointIds, Points, "workflow", "edges",
            profile: profile, profileIsAuthoritative: true,
            minOverlapPx: workflow.Auto ? 0 : 8,
            includeSharedEndpoints: (_, _) => V2,
            allowShortWorkflowTrunks: V2 && (!workflow.Auto || profile != "showcase"),
            onDiagnostic: workflowDiagnostics.Add,
            routeHint: manual
                ? "adjust route/via, bias, or channel coordinates so unrelated edges do not visually merge"
                : "separate unrelated handoffs into different columns or reorder independent steps within their lanes"));
        if (V2 && !workflow.Auto) CheckReversedEntries(authoredEdges, problems);
        if (V2)
        {
            var routedRelations = authoredEdges.Select((relation, relationIndex) =>
            {
                // `{ ...relation, width: workflowEdgeStrokeWidth(relation) }`
                var copy = relation.DeepClone().AsObject();
                copy["width"] = WorkflowEdgeStrokeWidth(relation);
                return new RoutedRelation(PathFor(relation).Points, copy, relationIndex);
            }).ToList();
            foreach (var hit in Geometry.CollectArrowheadCollisions(routedRelations, allowShortWorkflowTrunks: true))
            {
                var severity = resolvedQualityProfile == "showcase" ? Severity.Error : Severity.Warning;
                static string Name(ArrowheadEntry entry) => WorkflowEdgeName(entry.Relation);
                var message = $"[composition/arrowhead-collision] workflow arrows \"{Name(hit.Left)}\" and \"{Name(hit.Right)}\" overlap at their destination (clearance {N(hit.Distance)}px; minimum {N(hit.Minimum)}px).";
                var subject = Geometry.RelationshipSubject("workflow", "edges", hit.Left.RelationIndex!.Value, hit.Left.Relation);
                subject["edge"] = Name(hit.Left);
                workflowDiagnostics.Add(new("composition/arrowhead-collision", severity, message, subject,
                    new JsonObject
                    {
                        ["otherRelationship"] = Geometry.RelationshipSubject("workflow", "edges", hit.Right.RelationIndex!.Value, hit.Right.Relation),
                        ["otherEdge"] = Name(hit.Right), ["distancePx"] = hit.Distance, ["minimumPx"] = hit.Minimum,
                    },
                    ["use separate destination sides or ports with clearance for both arrow markers"], null));
                if (severity == Severity.Error) problems.Add(message);
            }
        }
        problems.AddRange(Geometry.CleanBorderRunProblems(sink, relations, endpointIds, WorkflowCompositionFrames(), Points, "workflow", "edges",
            profile, profileIsAuthoritative: true,
            routeHint: manual
                ? "adjust route/via, bias, or channel coordinates so the edge crosses the lane or group perpendicularly instead of following its border"
                : "align the connected steps across the lane or group boundary by adjusting their column or order"));
        problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, relations, endpointIds, Points, "workflow", "edges",
            profile, profileIsAuthoritative: true,
            routeHint: manual
                ? "adjust route/via, bias, or channel coordinates so each turn has a readable run-up"
                : "leave more columns between the connected steps or place their lanes next to each other"));

        if (workflow.MainPath is not null)
        {
            // Schema 2 rejects unknown mainPath nodes before routing.
            if (workflow.SchemaVersion != 2)
            {
                var availableNodeIds = SortedNodeIds();
                foreach (var diagnostic in UnknownMainPathDiagnostics(availableNodeIds))
                {
                    var fixedDiagnostic = diagnostic with { SupportedFixes = VerifiedEndpointFixes(diagnostic.Evidence["unknownNodeId"], availableNodeIds) };
                    problems.Add(fixedDiagnostic.Message);
                    workflowDiagnostics.Add(fixedDiagnostic);
                }
            }
            foreach (var diagnostic in MainPathStepDiagnostics())
            {
                problems.Add(diagnostic.Message);
                workflowDiagnostics.Add(diagnostic);
            }
        }

        var labelRects = new List<LabelRect>();
        for (var edgeIndex = 0; edgeIndex < workflow.Edges.Count; edgeIndex++)
        {
            if (LabelRectFor(workflow.Edges[edgeIndex], edgeIndex) is { } labelRect) labelRects.Add(labelRect);
        }
        var overlaps = new List<LabelOverlap>();
        var labelProblemKeys = new JsMap<int, string>();
        void AddOverlap(LabelRect rect, Box obstacle, string kind, IReadOnlyList<Box> blockers)
        {
            var edgeIndex = sourceEdges.Get(rect.Relation);
            overlaps.Add(new(problems.Count, edgeIndex, rect, obstacle, kind, blockers));
            labelProblemKeys.Set(problems.Count, Js.Stringify(new JsonArray(edgeIndex, kind, obstacle.Id)));
            problems.Add($"Label \"{rect.Label}\" overlaps {kind} \"{obstacle.Id}\" — adjust labelDx/labelDy/labelSegment or set labelAt.");
        }
        List<Box> cards = [.. nodes.Values];
        foreach (var rect in labelRects)
        {
            foreach (var node in cards)
                if (Geometry.RectsOverlap(rect, node, -2)) AddOverlap(rect, node, "node", cards);
        }
        for (var i = 0; i < labelRects.Count; i++)
        {
            for (var j = i + 1; j < labelRects.Count; j++)
            {
                if (!Geometry.RectsOverlap(labelRects[i], labelRects[j], -2)) continue;
                var (first, second) = (sourceEdges.Get(labelRects[i].Relation), sourceEdges.Get(labelRects[j].Relation));
                labelProblemKeys.Set(problems.Count, Js.Stringify(new JsonArray("pair", Math.Min(first, second), Math.Max(first, second))));
                problems.Add($"Labels \"{labelRects[i].Label}\" and \"{labelRects[j].Label}\" overlap — adjust labelDx/labelDy/labelSegment or route one relationship through a separate corridor.\n{Geometry.SuggestLabelPairFix(labelRects[i], labelRects[j])}");
            }
        }
        // V1 standard keeps its acceptance policy. Require the edited label
        // alone to pass the same 4px clearance check during a repair probe.
        var probeV1 = labelRepairIndex is not null && workflow.SchemaVersion == 1 && resolvedQualityProfile != "showcase";
        LabelRect Logical(LabelRect rect)
        {
            var index = sourceEdges.Get(rect.Relation);
            var relation = relations[index];
            if (!manual && Geometry.HasAuthoredLabelPlacement(rect.Relation))
            {
                // Keep release advice for an explicitly placed label only.
                relation = relation.DeepClone().AsObject();
                foreach (var key in (string[])["labelAt", "labelDx", "labelDy", "labelSegment"])
                    if (rect.Relation.ContainsKey(key)) relation[key] = rect.Relation[key]?.DeepClone();
            }
            return rect.WithRelation(relation, index);
        }
        problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, relations,
            [.. labelRects.Select(Logical).Where(rect => !probeV1 || rect.RelationIndex == labelRepairIndex)], endpointIds, Points, "workflow", "edges",
            profile, profileIsAuthoritative: true,
            routeHint: manual ? null : "reorder independent steps or separate the labeled edge and the other handoff into different columns",
            showcaseOnly: !V2 && !probeV1,
            onDiagnostic: diagnostic =>
            {
                if (!manual && Geometry.HasAuthoredLabelPlacement(authoredEdges[(int)diagnostic.Subject.Num("index")!.Value]))
                    diagnostic.SupportedFixes.Add("adjust the authored label position with labelAt, labelDx, labelDy, or labelSegment");
                workflowDiagnostics.Add(diagnostic);
            }));
        if (V2)
        {
            var headings = RenderedHeadingObstacles();
            List<Box> blockers = [.. headings.Select(ObstacleBox)];
            foreach (var rect in labelRects)
            {
                var hit = blockers.FindIndex(blocker => Geometry.RectsOverlap(rect, blocker));
                if (hit >= 0) AddOverlap(rect, blockers[hit], headings[hit].Kind, blockers);
            }
        }

        if (workflow.SchemaVersion == 1)
        {
            if (viewBox[0] < layout.LaneX + layout.LaneW + 16)
                problems.Add($"viewBox width {N(viewBox[0])} clips the {N(layout.LaneW)}px lanes — set meta.viewBox[0] to at least {N(layout.LaneX + layout.LaneW + 16)}.");
            if (lanes.LegendY() + 18 > viewBox[1])
                problems.Add($"Legend exceeds viewBox height {N(viewBox[1])} — set meta.viewBox[1] to at least {N(lanes.LegendY() + 18)}.");
            // v1 only; see collectLabelCanvasOverflow in shared/geometry.mjs.
            problems.AddRange(Geometry.CleanLabelCanvasContainmentProblems(sink, labelRects, viewBox, "workflow", "edges", profile, profileIsAuthoritative: true));
        }

        SuggestLabelRepairs(overlaps, labelProblemKeys, problems);

        foreach (var (node, rail, message, requiredWidthPx, textFitProblems) in brandRailFailures)
        {
            var index = workflow.Nodes.FindLastIndex(candidate => StrictEquals(candidate["id"], node.Source["id"]));
            var path = $"/nodes/{N(sourceNodes.Get(workflow.Nodes[index]))}/width";
            // The 48px brand reserve already exceeds the Workflow schema's 32px
            // minimum, and the schema sets no upper bound. Verify the resulting layout.
            var repair = brandRailFailures.Count == 1 && AcceptsFix(document => document.Nodes[index]["width"] = requiredWidthPx);
            var evidence = new JsonObject { ["widthPx"] = rail.WidthPx, ["minimumWidthPx"] = requiredWidthPx };
            if (textFitProblems.Count > 0) evidence["textFitProblems"] = new JsonArray([.. textFitProblems.Select(problem => (JsonNode?)problem)]);
            workflowDiagnostics.Add(new("layout/brand-top-rail", Severity.Error, message,
                new JsonObject { ["diagramType"] = "workflow", ["node"] = node.Source["id"]?.DeepClone(), ["path"] = path },
                evidence, repair ? [$"set {path} to {N(requiredWidthPx)}"] : [], null));
        }

        measuredPlanReady = HasCompleteMeasuredPlan();
        if (problems.Count > 0)
        {
            throw ctx.Diagnostics.ThrowDiagnosticProblems("Workflow layout validation failed", problems,
                subject: new JsonObject { ["diagramType"] = "workflow" }, details: workflowDiagnostics);
        }
    }
}
