using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-validation.mjs at v3.5.0, createDataflowValidation.
internal sealed partial class DataflowCompilation
{
    // Mirrors the authored minimum in schemas/dataflow.schema.json: a repair that
    // would need a node shorter than the schema allows cannot be offered.
    const double MinimumNodeHeight = 36;
    const string STAGE_WIDTH_CODE = "dataflow/stage-canvas-width";
    const string HORIZONTAL_BOUNDS_CODE = "layout/constraint";

    static bool HasExplicitSelfLoopDetour(JsonNode? via)
    {
        if (via is not JsonArray points) return false;
        var distinct = new List<Pt>();
        foreach (var node in points)
        {
            if (node is not JsonArray { Count: 2 } pair || !Geometry.IsFinitePoint(J.Coord(pair[0]), J.Coord(pair[1]))) continue;
            Pt point = new(J.Coord(pair[0]), J.Coord(pair[1]));
            if (distinct.Any(p => Math.Abs(point.X - p.X) <= 0.0001 && Math.Abs(point.Y - p.Y) <= 0.0001)) continue;
            distinct.Add(point);
            if (distinct.Count >= 2) return true;
        }
        return false;
    }

    // validateDataflow. `placedLabels`: finishLabels' proposed plates instead of the resolved ones.
    void ValidateDataflow(List<LabelRect>? placedLabels = null)
    {
        var problems = new List<string>();
        var diagnostics = new List<Diagnostic>();
        var duplicateNodeIds = new JsSet<string>();
        if (nodes.Count != authoredNodes.Count)
        {
            var duplicates = DiagnosticSink.DuplicateDeclarationDiagnostics("dataflow", "nodes", authoredNodes.Select(node => node.Str("id")).ToList(),
                _ => "Node ids must be unique.");
            foreach (var duplicate in duplicates)
                if (duplicate.Evidence["duplicateId"]?.GetValue<string>() is { } id) duplicateNodeIds.Add(id);
            diagnostics.AddRange(duplicates);
            problems.AddRange(duplicates.Select(duplicate => duplicate.Message));
        }

        var stageCount = stages.Count;
        // Plan decision 5: the effective quality profile.
        if (qualityProfile == "showcase")
        {
            for (var index = 0; index < stages.Count; index++)
            {
                var header = MeasureStageHeader(stages[index], index);
                if (header.FitsWrapped) continue;
                var requiredSingleLineWidthPx = Math.Ceiling(TextFit.MinimumNodeTextWidth(header.Text, header.Font));
                var lastLineBottomY = Math.Ceiling(header.LastLineBottom);
                var path = $"/stages/{N(index)}/label";
                var message = $"Stage {N(index + 1)} heading \"{header.Text}\" overflows its {N(header.StageWidthPx)}px stage header area: single-line text needs ~{N(requiredSingleLineWidthPx)}px ({N(header.Available)}px available), and wrapping into {N(header.Lines.Count)} lines reaches y={N(lastLineBottomY)} into node area starting at y={N(header.FirstNodeY)}.";
                problems.Add(message);
                diagnostics.Add(new("dataflow/stage-header-overflow", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "dataflow", ["stageIndex"] = index, ["path"] = path },
                    new JsonObject
                    {
                        ["text"] = header.Text, ["fontSize"] = header.Font, ["stageWidthPx"] = header.StageWidthPx, ["availableWidthPx"] = header.Available,
                        ["requiredSingleLineWidthPx"] = requiredSingleLineWidthPx, ["wrappedLines"] = header.Lines.Count,
                        ["lastLineBottomY"] = lastLineBottomY, ["firstNodeY"] = header.FirstNodeY,
                    },
                    [$"Shorten {path} while preserving its meaning, or leave vertical room above the topmost node in stage {N(index + 1)} so the wrapped heading fits."], null));
            }
        }
        // `new Map(dataflow.nodes.map(({ id }, index) => [id, index]))`: the last index of an id wins.
        var nodeIndices = new JsMap<string, int>();
        for (var i = 0; i < authoredNodes.Count; i++) nodeIndices.Set(authoredNodes[i].Str("id") ?? "undefined", i);
        foreach (var node in nodes.Values)
        {
            var index = nodeIndices.Get(node.Id);
            var stage = node.Source.Num("stage");
            if (stage is null || stage < 0 || stage >= stageCount)
                problems.Add($"Node \"{node.Id}\" uses invalid stage {RawValue(node.Source, "stage")} — valid stages are 0..{N(stageCount - 1)}.");
            var row = node.Source.Num("row");
            if (row is null || row < 0 || row >= Layout.RowTops.Length)
                problems.Add($"Node \"{node.Id}\" uses invalid row {RawValue(node.Source, "row")} — valid rows are 0..{N(Layout.RowTops.Length - 1)}.");
            if (!Geometry.IsFinitePoint(node.X, node.Y, node.Cx, node.Cy))
            {
                problems.Add($"Node \"{node.Id}\" produced non-finite coordinates — check stage, row, width, height, and yOffset are numbers.");
                continue;
            }
            if (node.X < 24 || node.X + node.Width > viewBox[0] - 24)
            {
                var message = $"Node \"{node.Id}\" exceeds the horizontal bounds of the viewBox — reduce node.width or increase meta.viewBox[0].";
                problems.Add(message);
                diagnostics.Add(new(HORIZONTAL_BOUNDS_CODE, Severity.Error, message,
                    new JsonObject { ["diagramType"] = "dataflow", ["node"] = node.Id, ["path"] = $"/nodes/{N(index)}/width" },
                    node.X >= 24 ? new JsonObject { ["requiredViewBoxWidthPx"] = Math.Ceiling(node.X + node.Width + 24) } : new JsonObject(),
                    [], null));
            }
            var diagramAreaTop = Layout.DiagramAreaTop;
            var diagramAreaBottom = viewBox[1] - Layout.StageBottomPad;
            var yOffsetPath = $"/nodes/{N(index)}{(authoredNodes[index].ContainsKey("yOffset") ? "/yOffset" : "")}";
            // y is the node's top edge, so the top bound moves only with yOffset —
            // height cannot repair it. Both bounds are reported independently, because
            // a node tall enough to cross the whole area violates both at once.
            if (node.Y < diagramAreaTop)
            {
                var message = $"Node \"{node.Id}\" starts above the readable diagram area — keep y at or above {N(diagramAreaTop)}.";
                diagnostics.Add(new("dataflow/node-above-area", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "dataflow", ["node"] = node.Id, ["path"] = yOffsetPath },
                    new JsonObject { ["y"] = node.Y, ["areaTop"] = diagramAreaTop, ["yOffset"] = Js.Or(node.Source.Num("yOffset"), 0) },
                    [$"raise or remove the negative yOffset on node \"{node.Id}\""], null));
                problems.Add(message);
            }
            if (node.Y + node.Height > diagramAreaBottom)
            {
                var nodeBottom = node.Y + node.Height;
                var requiredViewBoxHeight = nodeBottom + Layout.StageBottomPad;
                // Only offer a repair that can clear this bound on its own. Lowering
                // yOffset moves the whole node, which reaches the bound only while the
                // node is short enough to fit between them at all; reducing height moves
                // only the bottom edge, and only reaches the bound while a node short
                // enough to do it is still legal to author.
                var supportedFixes = new List<string>();
                var roomForNode = diagramAreaBottom - diagramAreaTop;
                // The height that clears the bound at the node's current y. The room
                // between the bounds is the cap only while the node can still move; once
                // it sits below the area, the cap is what remains below it.
                var heightCapAtY = Math.Min(roomForNode, diagramAreaBottom - node.Y);
                if (node.Height <= roomForNode) supportedFixes.Add($"lower yOffset on node \"{node.Id}\"");
                if (heightCapAtY >= MinimumNodeHeight) supportedFixes.Add($"reduce node \"{node.Id}\" height to at most {N(heightCapAtY)}");
                // A dataflow canvas with an authored meta.viewBox gets no readable-scroll
                // exception, so the raised canvas is offered as a standalone repair only
                // while the delivered page still fits the target viewport — the same
                // page-fit math the checker applies for composition/viewport-height. The
                // raise is bounded above too: growing the height lowers the canvas ratio,
                // and under the wide threshold the Reader can no longer narrow the page,
                // so advice that stopped at the minimum let an author overshoot into a
                // certain visual-check failure.
                var raisedOverflow = DesktopReadability.PredictedFixedWidthOverflow(viewBox[0], requiredViewBoxHeight);
                var raisedCanvasFits = raisedOverflow is null;
                var maximumViewBoxHeight = Math.Floor(viewBox[0] / DesktopReadability.DECLARED_WIDE_READER_RATIO);
                // The ratio boundary can land between integers; step down until the same
                // predicate the checker uses accepts the height.
                while (maximumViewBoxHeight > 1 && DesktopReadability.PredictedFixedWidthOverflow(viewBox[0], maximumViewBoxHeight) is not null)
                    maximumViewBoxHeight -= 1;
                var raiseTarget = maximumViewBoxHeight > requiredViewBoxHeight
                    ? $"to at least {N(requiredViewBoxHeight)} and at most {N(maximumViewBoxHeight)}"
                    : $"to {N(requiredViewBoxHeight)}";
                if (raisedCanvasFits) supportedFixes.Add($"raise meta.viewBox[1] {raiseTarget}, then rerun deliver and visual-check");
                // The bound belongs to y + height, so name the y that satisfies it. The
                // unadjusted "keep y between 104 and areaBottom" let an author follow the
                // message exactly and still fail.
                var extent = node.Height <= roomForNode
                    ? $"keep y within [{N(diagramAreaTop)}, {N(diagramAreaBottom - node.Height)}] so that y + height does not pass {N(diagramAreaBottom)}"
                    : heightCapAtY >= MinimumNodeHeight
                        ? $"it is taller than the area from y = {N(diagramAreaTop)} to y = {N(diagramAreaBottom)}, so no yOffset can fit it — reduce node height to at most {N(heightCapAtY)} and keep y within [{N(diagramAreaTop)}, {N(diagramAreaBottom - heightCapAtY)}] so that y + height does not pass {N(diagramAreaBottom)}"
                        : $"it is taller than the area from y = {N(diagramAreaTop)} to y = {N(diagramAreaBottom)} and sits too low for any legal height, so no single change clears this bound — reduce node height to at most {N(roomForNode)} and move it up so that y + height does not pass {N(diagramAreaBottom)}";
                var raiseClause = raisedCanvasFits
                    ? $" Raising meta.viewBox[1] {raiseTarget} also fits it and still fits the target viewport."
                    : $" Raising meta.viewBox[1] to {N(requiredViewBoxHeight)} would fit the node, but the page then reaches at least ~{N(raisedOverflow!.PageHeightPx)}px in the 1440x900 viewport, so the raise cannot stand on its own — compact the node instead.";
                var message = $"Node \"{node.Id}\" exceeds the readable diagram area — {extent}.{raiseClause}";
                var evidence = new JsonObject
                {
                    ["y"] = node.Y, ["height"] = node.Height, ["areaBottom"] = diagramAreaBottom,
                    ["requiredViewBoxHeight"] = requiredViewBoxHeight, ["requiredViewBoxFitsViewport"] = raisedCanvasFits,
                    ["maximumViewBoxHeight"] = maximumViewBoxHeight,
                };
                if (!raisedCanvasFits) evidence["requiredViewBoxPageHeightPx"] = raisedOverflow!.PageHeightPx;
                evidence["viewBoxHeight"] = viewBox[1];
                diagnostics.Add(new("dataflow/node-below-area", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "dataflow", ["node"] = node.Id, ["path"] = yOffsetPath }, evidence, supportedFixes, null));
                problems.Add(message);
            }
            var label = node.Source.Str("label");
            var estLabelW = Utils.TextUnits(label) * 6.2;
            var ordinaryRequiredWidthPx = estLabelW - 6;
            void WidthProblem(string field, string message, double requiredWidthPx)
            {
                problems.Add(message);
                diagnostics.Add(new($"dataflow/node-{field}-overflow", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "dataflow", ["node"] = node.Id, ["path"] = $"/nodes/{N(index)}/{field}" },
                    new JsonObject { ["widthPx"] = node.Width, ["requiredWidthPx"] = Math.Ceiling(requiredWidthPx) }, [], null));
            }
            if (estLabelW > node.Width + 6)
                WidthProblem("label", $"Label \"{label ?? "undefined"}\" (~{N(Js.Round(estLabelW))}px) is wider than component \"{node.Id}\" ({N(node.Width)}px) — shorten the label or increase node.width.", ordinaryRequiredWidthPx);
            var rail = BrandMarks.MeasureBrandTopRailProblem(node.Brand, node.Id, label, node.Width, 8);
            if (rail is not null) problems.Add(rail.Message);
            // sublabel and tag render as single unwrapped <text> elements; shrink-to-fit
            // handles the ordinary case, this rejects what it cannot rescue.
            var availableTextW = TextFit.AvailableNodeTextWidth(node.Width);
            foreach (var (field, value, minimum) in new[]
            {
                ("Sublabel", node.Source.Str("sublabel"), contextFontMinimum),
                ("Tag", node.Source.Str("tag"), contextFontMinimum),
            })
            {
                if (!Truthy(value)) continue;
                var minimumW = TextFit.MinimumNodeTextWidth(value, minimum);
                if (minimumW > availableTextW)
                {
                    var required = minimumW + (node.Width - availableTextW);
                    ordinaryRequiredWidthPx = Math.Max(ordinaryRequiredWidthPx, required);
                    WidthProblem(field.ToLowerInvariant(), $"{field} \"{value}\" needs ~{N(Math.Ceiling(minimumW))}px at the {N(minimum)}px legible minimum, but node \"{node.Id}\" provides {N(availableTextW)}px — shorten the {field.ToLowerInvariant()} or increase node.width.", required);
                }
            }
            if (rail is not null)
            {
                var requiredWidthPx = Math.Max(rail.MinimumWidthPx, Math.Ceiling(ordinaryRequiredWidthPx));
                diagnostics.Add(new("layout/brand-top-rail", Severity.Error, rail.Message,
                    new JsonObject { ["diagramType"] = "dataflow", ["node"] = node.Id, ["path"] = $"/nodes/{N(index)}/width" },
                    new JsonObject { ["widthPx"] = rail.WidthPx, ["minimumWidthPx"] = requiredWidthPx }, [], null));
            }
        }

        // Node overlaps.
        var overlaps = new List<(Box A, Box B, int SecondIndex)>();
        var totalOverlaps = 0;
        var sharedCandidates = new List<int>();
        for (var i = 0; i < authoredNodes.Count; i += 1)
        {
            var a = NodeOf(authoredNodes[i].Str("id") ?? "undefined")!;
            for (var j = i + 1; j < authoredNodes.Count; j += 1)
            {
                var b = NodeOf(authoredNodes[j].Str("id") ?? "undefined")!;
                if (!Geometry.RectsOverlap(a, b, Layout.NodeGap)) continue;
                // A single row edit must move a node shared by every overlapping pair.
                if (totalOverlaps == 0) sharedCandidates = [j, i];
                else if (sharedCandidates.Count > 0) sharedCandidates = sharedCandidates.Where(index => index == i || index == j).ToList();
                totalOverlaps += 1;
                if (totalOverlaps <= Layout.MaxReportedOverlapPairs) overlaps.Add((a, b, j));
            }
        }

        (int Index, double Row)? verifiedEdit = null;
        if (scene.VerifyNodeRowEdit is { } verifyNodeRowEdit)
        {
            foreach (var index in sharedCandidates)
            {
                var node = NodeOf(authoredNodes[index].Str("id") ?? "undefined")!;
                var nodeRow = node.Source.Num("row") ?? double.NaN;
                var rows = Layout.RowTops.Select((_, row) => (double)row).Where(row => row != nodeRow).ToList();
                Js.Sort(rows, (left, right) => Math.Abs(left - nodeRow) - Math.Abs(right - nodeRow));
                double? found = null;
                foreach (var row in rows)
                {
                    if (verifyNodeRowEdit(index, row, NodeEditGeometryOf)) { found = row; break; }
                }
                if (found is null) continue;
                verifiedEdit = (index, found.Value);
                break;
            }
        }
        foreach (var (a, b, secondIndex) in overlaps)
        {
            var targetIndex = verifiedEdit?.Index ?? secondIndex;
            var row = verifiedEdit?.Row;
            var target = NodeOf(authoredNodes[targetIndex].Str("id") ?? "undefined")!;
            var otherId = ReferenceEquals(target, b) ? a.Id : b.Id;
            var path = $"/nodes/{N(targetIndex)}/row";
            var message = $"Nodes \"{a.Id}\" and \"{b.Id}\" are less than {N(Layout.NodeGap)}px apart. "
                + (row is null
                    ? "Move one node in each overlapping pair to another stage/row or adjust yOffset, then revalidate."
                    : $"Node \"{target.Id}\" can move to row {N(row.Value)} in its current stage.");
            var evidence = new JsonObject { ["otherId"] = otherId, ["minimumGapPx"] = Layout.NodeGap };
            if (target.Source.ContainsKey("stage")) evidence["stage"] = target.Source["stage"]?.DeepClone();
            if (target.Source.ContainsKey("row")) evidence["row"] = target.Source["row"]?.DeepClone();
            diagnostics.Add(new("dataflow/node-overlap", Severity.Error, message,
                new JsonObject { ["diagramType"] = "dataflow", ["node"] = target.Id, ["path"] = path }, evidence,
                row is null ? [] : [$"set {path} to verified row {N(row.Value)}"], null));
            problems.Add(message);
        }
        if (totalOverlaps > Layout.MaxReportedOverlapPairs)
        {
            var omittedOverlapPairs = totalOverlaps - Layout.MaxReportedOverlapPairs;
            var message = $"{N(omittedOverlapPairs)} additional node overlap pairs omitted. Separate the affected nodes and validate again.";
            diagnostics.Add(new("dataflow/node-overlap-summary", Severity.Error, message,
                new JsonObject { ["diagramType"] = "dataflow" },
                new JsonObject { ["totalOverlaps"] = totalOverlaps, ["omittedOverlapPairs"] = omittedOverlapPairs }, [], null));
            problems.Add(message);
        }

        var selfLoopFlows = new JsSet<JsonObject>();
        for (var flowIndex = 0; flowIndex < flows.Count; flowIndex++)
        {
            var flow = flows[flowIndex];
            foreach (var (field, endpoint) in new[] { ("from", "source"), ("to", "target") })
            {
                if (Has(flow.Str(field))) continue;
                var problem = $"Flow \"{(Truthy(flow.Str("label")) ? flow.Str("label") : RawValue(flow, field))}\" references unknown {endpoint} \"{RawValue(flow, field)}\".";
                var subject = new JsonObject { ["diagramType"] = "dataflow", ["flow"] = flow["id"]?.DeepClone(), ["path"] = $"/flows/{N(flowIndex)}/{field}" };
                if (flow.ContainsKey("from")) subject["from"] = flow["from"]?.DeepClone();
                if (flow.ContainsKey("to")) subject["to"] = flow["to"]?.DeepClone();
                var evidence = new JsonObject { ["endpoint"] = endpoint };
                if (flow.ContainsKey(field)) evidence["unknownNodeId"] = flow[field]?.DeepClone();
                diagnostics.Add(new("dataflow/unknown-endpoint", Severity.Error, problem, subject, evidence, [], null));
                problems.Add(problem);
            }
            if (!Truthy(flow.Str("label"))) problems.Add($"Flow \"{RawValue(flow, "from")}\" -> \"{RawValue(flow, "to")}\" must include a short data label.");
            if (Has(flow.Str("from")) && Has(flow.Str("to")))
            {
                if (flow.Str("from") == flow.Str("to") && !HasExplicitSelfLoopDetour(flow["via"]))
                {
                    selfLoopFlows.Add(flow);
                    var flowId = Truthy(flow.Str("id")) ? $" id \"{flow.Str("id")}\"" : "";
                    var flowLabel = Truthy(flow.Str("label")) ? $" \"{flow.Str("label")}\"" : "";
                    var (at, id) = (N(flowIndex), flow.Str("from")!);
                    var message = $"Flow {at}{flowId}{flowLabel} connects node \"{id}\" to itself without an explicit detour — automatic Dataflow routing cannot lay out a self-loop; connect two distinct nodes, provide explicit via waypoints with fromSide/toSide around the node, or describe the internal loop in a node sublabel; alternatively, move the loop description into a card.";
                    var subject = Geometry.RelationshipSubject("dataflow", "flows", flowIndex, flow);
                    subject["path"] = $"/flows/{at}";
                    diagnostics.Add(new("dataflow/self-loop", Severity.Error, message, subject, new JsonObject { ["node"] = id },
                    [
                        $"Update /flows/{at}/from or /flows/{at}/to to connect two distinct nodes.",
                        $"Add explicit via waypoints and fromSide/toSide on /flows/{at} that route outside node \"{id}\".",
                        $"Remove /flows/{at} and describe the internal loop in a node sublabel.",
                        $"Remove /flows/{at} and describe the internal loop in a card.",
                    ], null));
                    problems.Add(message);
                    continue;
                }
                var routed = PathFor(flow);
                var (start, end) = (routed.Points[0], routed.Points[^1]);
                var distance = Js.Hypot(end.X - start.X, end.Y - start.Y);
                if (distance < Layout.MinimumFlowLength) problems.Add($"Flow \"{flow.Str("label") ?? "undefined"}\" is too short ({N(Js.Round(distance))}px; minimum {N(Layout.MinimumFlowLength)}px) — route it through a channel or spread its nodes.");
                if (flow["via"] is JsonArray via)
                {
                    for (var segmentIndex = 0; segmentIndex < routed.Points.Count - 1; segmentIndex += 1)
                    {
                        var segmentStart = routed.Points[segmentIndex];
                        var segmentEnd = routed.Points[segmentIndex + 1];
                        var isDiagonal = Math.Abs(segmentStart.X - segmentEnd.X) > 0.01 && Math.Abs(segmentStart.Y - segmentEnd.Y) > 0.01;
                        if (!isDiagonal) continue;
                        // Routed points omit consecutive duplicates. Find the authored waypoint by identity.
                        int? ViaAt(int point) => routed.ViaIndex is { } tags && tags[point] >= 0 ? tags[point] : null;
                        var viaIndex = ViaAt(segmentIndex + 1) ?? ViaAt(segmentIndex) ?? (via.Count > 0 ? 0 : null);
                        var viaPath = $"/flows/{N(flowIndex)}/via";
                        var ambiguous = (flow.Str("from") is { } fromId && duplicateNodeIds.Has(fromId)) || (flow.Str("to") is { } toId && duplicateNodeIds.Has(toId));
                        var guidance = viaIndex is null
                            ? "add a waypoint that makes both segments horizontal or vertical"
                            : $"align via[{N(viaIndex.Value)}] with its adjacent point by sharing the same x or y coordinate";
                        var message = $"Flow \"{flow.Str("label") ?? "undefined"}\" has a diagonal segment from ({N(segmentStart.X)}, {N(segmentStart.Y)}) to ({N(segmentEnd.X)}, {N(segmentEnd.Y)}) — {(ambiguous ? "give every node a unique id first" : guidance)}.";
                        var fix = ambiguous ? "Give every node a unique id before adjusting route waypoints."
                            : viaIndex is null ? "Add a waypoint in via that forms one horizontal segment and one vertical segment."
                                : "Align the waypoint in via with its adjacent route point so they share the same x or y coordinate.";
                        var subject = new JsonObject
                        {
                            ["diagramType"] = "dataflow", ["collection"] = "flows", ["index"] = flowIndex,
                            ["path"] = viaIndex is null ? viaPath : $"{viaPath}/{N(viaIndex.Value)}",
                        };
                        if (flow["id"].Truthy()) subject["id"] = flow["id"]!.DeepClone();
                        if (flow.ContainsKey("from")) subject["from"] = flow["from"]?.DeepClone();
                        if (flow.ContainsKey("to")) subject["to"] = flow["to"]?.DeepClone();
                        diagnostics.Add(new("dataflow/diagonal-via-segment", Severity.Error, message, subject,
                            new JsonObject
                            {
                                ["segmentIndex"] = segmentIndex, ["viaIndex"] = viaIndex,
                                ["start"] = new JsonArray(segmentStart.X, segmentStart.Y), ["end"] = new JsonArray(segmentEnd.X, segmentEnd.Y),
                            },
                            [fix], null));
                        problems.Add(message);
                    }
                }
            }
        }

        var sink = ctx.Diagnostics;
        // Report self-loops above instead of letting downstream route and label
        // geometry checks emit misleading port-direction or length errors.
        var relations = flows.Select(flow => selfLoopFlows.Has(flow) ? null : (JsonNode?)flow).ToList();
        var endpointIds = new JsSet<string>();
        foreach (var id in nodes.Keys) endpointIds.Add(id);
        // Plan decision 5 (R4): `profile` is the effective quality profile where upstream reads meta.quality_profile.
        problems.AddRange(Geometry.CleanEndpointSideProblems(sink, relations, endpointIds, PathPoints, "dataflow", "flows",
            flow => FlowSides(flow).FromSide, flow => FlowSides(flow).ToSide,
            routeHint: "keep automatic routing, or choose fromSide/toSide and via points whose first and final segments cross node borders perpendicularly"));
        problems.AddRange(Geometry.CleanFlowProblems(sink, relations, nodes.Values, PathPoints, "dataflow", "flows", "node",
            routeHint: "adjust fromSide/toSide, set route/via or channelX/channelY, or move the node to another stage/row"));
        problems.AddRange(Geometry.CleanCrossingProblems(sink, relations, endpointIds, PathPoints, "dataflow", "flows",
            profile: qualityProfile, profileIsAuthoritative: true, mergeForwardCollinearWaypoints: true,
            crossingResolved: (left, right, _) => resolvedCrossoverFlows.Has(left) && resolvedCrossoverFlows.Has(right),
            routeHint: "adjust route/via or channelX/channelY so the flows use separate stage corridors"));
        problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, relations, endpointIds, PathPoints, "dataflow", "flows",
            profile: qualityProfile, profileIsAuthoritative: true,
            routeHint: "adjust route/via or channelX/channelY so unrelated flows do not visually merge"));
        problems.AddRange(Geometry.CleanBorderRunProblems(sink, relations, endpointIds, compositionFrames, PathPoints, "dataflow", "flows",
            qualityProfile, profileIsAuthoritative: true,
            routeHint: "adjust route/via or channelX/channelY so the flow crosses the stage perpendicularly instead of following its border"));
        problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, relations, endpointIds, PathPoints, "dataflow", "flows",
            qualityProfile, profileIsAuthoritative: true,
            routeHint: "adjust route/via or channelX/channelY so each turn uses a clear inter-stage corridor"));

        var labelRects = (placedLabels ?? resolvedLabelRects).Where(rect => !selfLoopFlows.Has(rect.Relation)).ToList();
        ReferenceLabelGeometry? baseline = null;
        ReferenceLabelGeometry MeasureBaseline() => baseline ??= ReferenceLabelGeometryOf();
        foreach (var rect in labelRects)
        {
            foreach (var node in nodes.Values)
            {
                if (!Geometry.RectsOverlap(rect, node, -2)) continue;
                var index = rect.RelationIndex ?? -1;
                var path = $"/flows/{N(index)}";
                var supportedFixes = new List<string>();
                bool RepairFits(JsonObject edit)
                {
                    if (!scene.VerifyLabelEdit!(index, edit, MeasureBaseline)) return false;
                    supportedFixes.Add(string.Join(" and ", edit.Select(field => $"set {path}/{field.Key} to {Js.Stringify(field.Value)}")));
                    return true;
                }
                var measured = scene.VerifyLabelEdit is null ? null : Geometry.MeasureLabelObstacleFix(rect, rect.Lx ?? double.NaN, rect.Ly ?? double.NaN,
                    node, "node", viewBox, nodes.Values, repairFits: RepairFits);
                var hint = supportedFixes.Count > 0 ? measured!.Message
                    : "Move the label to an open area beside its flow with labelAt or labelDx/labelDy, or move the node and revalidate.";
                var message = $"Label \"{rect.Label}\" overlaps node \"{node.Id}\".\n{hint}";
                var subject = Geometry.RelationshipSubject("dataflow", "flows", index, rect.Relation);
                subject["path"] = path;
                diagnostics.Add(new("layout/constraint", Severity.Error, message, subject, new JsonObject { ["obstacleId"] = node.Id }, supportedFixes, null));
                problems.Add(message);
            }
        }
        for (var i = 0; i < labelRects.Count; i += 1)
        {
            for (var j = i + 1; j < labelRects.Count; j += 1)
            {
                if (Geometry.RectsOverlap(labelRects[i], labelRects[j], -2))
                    problems.Add($"Labels \"{labelRects[i].Label}\" and \"{labelRects[j].Label}\" overlap — adjust labelDx/labelDy.\n{Geometry.SuggestLabelPairFix(labelRects[i], labelRects[j])}");
            }
        }
        problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, relations, labelRects, endpointIds, PathPoints, "dataflow", "flows",
            qualityProfile, profileIsAuthoritative: true,
            routeHint: "adjust labelAt, labelDx, labelDy, or labelSegment; otherwise adjust the other flow route/via/channelX/channelY"));
        problems.AddRange(Geometry.CleanLabelCanvasContainmentProblems(sink, labelRects, viewBox, "dataflow", "flows", qualityProfile, profileIsAuthoritative: true));

        var lastStageRight = StageX(stageCount - 1) + StageWidth(stageCount - 1) / 2;
        if (lastStageRight > viewBox[0] - 24)
        {
            var requiredWidthPx = Math.Ceiling(lastStageRight + 24);
            var message = $"Stages exceed viewBox width — set meta.viewBox[0] to at least {N(requiredWidthPx)}.";
            problems.Add(message);
            diagnostics.Add(new(STAGE_WIDTH_CODE, Severity.Error, message,
                new JsonObject { ["diagramType"] = "dataflow", ["path"] = "/meta/viewBox" },
                new JsonObject { ["widthPx"] = viewBox[0], ["requiredWidthPx"] = requiredWidthPx }, [], null));
        }

        if (problems.Count > 0)
        {
            throw ctx.Diagnostics.ThrowDiagnosticProblems("Data-flow layout validation failed", problems,
                subject: new JsonObject { ["diagramType"] = "dataflow" }, details: diagnostics);
        }
    }

    // `${node.stage}` of a value that failed `typeof === 'number'`.
    static string RawValue(JsonObject node, string key) => node.ContainsKey(key) ? Js.PrimitiveString(node[key]) : "undefined";
}
