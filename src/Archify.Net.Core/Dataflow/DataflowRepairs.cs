using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-repairs.mjs at v3.5.0: nodeEditPreservesLabels and createDataflowRepairs (addReferenceRepairs,
// addVerifiedStageRowRepair, addPresentationRepair), with compileRepairCandidate (dataflow-compiler.mjs). One
// instance per failed top-level compileDataflow; `options` is ctx (template, sourceEvidence), the authored dataflow
// (ctx.Diagram), the quality profile and the CLI's verifier. The failed compile's `error.visibleLegend`,
// `error.measureNodeEditGeometry` and `error.referenceLabelGeometry` travel in Exception.Data (DataflowProposals.cs).
internal sealed class DataflowRepairs(RenderContext ctx, JsonObject dataflow, string? qualityProfile, DataflowSvgVerifier? verifyRenderedSvg)
{
    const string STAGE_WIDTH_CODE = "dataflow/stage-canvas-width";
    const string HORIZONTAL_BOUNDS_CODE = "layout/constraint";
    const string Undefined = "\0undefined";   // a Map/Set key for an absent id

    readonly List<JsonObject> nodes = dataflow["nodes"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
    readonly List<JsonObject> flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();

    static string IdKey(string? id) => id ?? Undefined;
    static double StageOf(JsonObject node) => node.Num("stage") ?? double.NaN;
    bool VisibleLegend(ArchifyDiagnosticException error) => error.Data["visibleLegend"] is true;
    static void Scene(IReadOnlyList<Diagnostic> diagnostics, string kind, IReadOnlyList<RepairChange> changes, string condition,
        JsonObject diagram, IReadOnlyList<Diagnostic>? affected = null, Diagnostic? primary = null) =>
        ReferenceRepair.AddVerifiedSceneRepair(diagram, diagnostics, kind, changes, condition, affected, primary);

    // The probe compiles stay out of the DataflowModelTests recording (captured at discoverFixes: false, where none runs).
    internal static T Unrecorded<T>(Func<T> callback)
    {
        var saved = DataflowModelRecorder.Current.Value;
        if (saved is null) return callback();
        DataflowModelRecorder.Current.Value = null;
        try { return callback(); }
        finally { DataflowModelRecorder.Current.Value = saved; }
    }

    // nodeEditPreservesLabels; `before` is null when no baseline was routed.
    internal static bool NodeEditPreservesLabels(DataflowCompilation.NodeEditGeometry? before, DataflowCompilation.NodeEditGeometry after)
    {
        foreach (var pair in after.ArrowheadMasks)
        {
            if (before?.ArrowheadMasks.Contains(pair) != true) return false;
        }
        // Failed row assignment has no routed baseline to compare against.
        if (before is null)
        {
            // Standard SVG checks allow warnings, but a suggested slot must keep
            // every label clear of other routes and separate incoming arrowheads.
            var routed = after.RoutedRelations();
            if (Geometry.CollectArrowheadCollisions(routed).Count > 0 || Geometry.CollectLabelRouteClearance(after.Labels, routed, 4).Count > 0) return false;
            return after.PinnedLabels.Entries.All(entry => RouteCrossings.PinnedLabelFitsNewRoute(entry.Key,
                new PinnedLabelScene<int>(entry.Value.Rect, entry.Value.Distance, after.Paths), entry.Value.HalfStroke, DataflowCompilation.Layout.MaxOwnRouteDistance));
        }
        foreach (var (index, label) in before.PinnedLabels.Entries)
        {
            var next = after.PinnedLabels.Get(index);
            if (next is null || (label.Distance <= DataflowCompilation.Layout.MaxOwnRouteDistance && next.Distance > Math.Max(16, label.Distance + 2))
                || (label.Distance >= label.HalfStroke && next.Distance < label.HalfStroke)
                || RouteCrossings.HasNewPinnedLabelCompetitor(index, new PinnedLabelScene<int>(label.Rect, label.Distance, before.Paths),
                    new PinnedLabelScene<int>(next.Rect, next.Distance, after.Paths))) return false;
        }
        return true;
    }

    // compileRepairCandidate: `compileDataflowScene({ ...options, dataflow })` with the probe's
    // discoverFixes: false. `verifier` is what the caller's options carry (addEndpointSideRepair's do, addReferenceRepairs' do not).
    internal Func<RenderContext, IRepairCompiled?> CompileRepairCandidate(DataflowSvgVerifier? verifier) => candidateCtx =>
        new RepairCompiled(Unrecorded(() =>
            new DataflowCompiler(candidateCtx, candidateCtx.Diagram, qualityProfile, verifier, discoverFixes: false).CompileDataflowScene()!));

    // `{ renderSvg, referenceLabelGeometry, endpointRoute }`: no hasVisibleLegend key.
    sealed class RepairCompiled(DataflowCompilation.Result result) : IRepairCompiled
    {
        public string RenderSvg() => result.Svg;
        public bool HasVisibleLegend => false;
        public Archify.Net.ReferenceLabelGeometry? ReferenceLabelGeometry() => result.LabelGeometry?.Invoke();
        public Archify.Net.EndpointRoute EndpointRoute(int index) => result.EndpointRoute!(index);
    }


    internal void AddReferenceRepairs(ArchifyDiagnosticException error)
    {
        var diagnostics = error.Diagnostics;
        if (!diagnostics.Any(diagnostic => diagnostic.Code == "dataflow/unknown-endpoint")) return;
        var (ids, repairSearchSkipped) = ReferenceRepair.EndpointReferenceSearch(dataflow, "nodes");
        // `new Map(nodes.map(({ id, stage }) => [id, stage]))`; null is an undefined stage.
        var stageById = new JsMap<string, double?>();
        foreach (var node in nodes) stageById.Set(IdKey(node.Str("id")), node.ContainsKey("stage") ? StageOf(node) : null);
        var verifyReference = ReferenceRepair.ReferenceProbe(dataflow, "flows", CompileRepairCandidate(null), new ProbeOptions(ctx, qualityProfile)
        {
            HasVisibleLegend = error.Data["visibleLegend"] as bool?,
            BaselineLabelGeometry = error.Data["referenceLabelGeometry"] as Func<ReferenceLabelGeometry?>,
        });
        static ReferenceRepair.ReferenceSite? Reference(Diagnostic diagnostic) =>
            diagnostic.Code == "dataflow/unknown-endpoint" ? new(diagnostic.Evidence.Str("unknownNodeId")) : null;
        var skipVerify = ReferenceRepair.GroupedReferenceDiagnostics(diagnostics, Reference);
        IEnumerable<string> Rank(IReadOnlyList<string> eligible, int index, string field, string? otherId)
        {
            var anchorStage = stageById.Get(IdKey(otherId));
            double Delta(string id) => anchorStage is null ? 0 : ((stageById.Get(id) ?? double.NaN) - anchorStage.Value) * (field == "to" ? 1 : -1);
            var ranked = eligible.ToList();
            Js.Sort(ranked, (a, b) => Js.Or((Delta(b) > 0 ? 1 : 0) - (Delta(a) > 0 ? 1 : 0), Delta(a) - Delta(b)));
            return ranked;
        }
        ReferenceRepair.AddEndpointReferenceRepairs(diagnostics, "dataflow", ids, repairSearchSkipped,
            (candidates, index, field) => verifyReference.Verify(candidates, index, field), Rank, allowSelfEdges: true, skipVerify: skipVerify);
        ReferenceRepair.AddReferenceBundles(dataflow, "nodes", diagnostics, Reference, "node", "verifiedNodeId",
            (changes, mutate) => verifyReference.Verify(changes, mutate));
    }

    sealed record RowEdit(int Index, double Row);


    internal void AddVerifiedStageRowRepair(ArchifyDiagnosticException error)
    {
        var diagnostics = error.Diagnostics;
        var overlaps = diagnostics.All(diagnostic => diagnostic.Code == "dataflow/node-overlap" && diagnostic.SupportedFixes.Count == 0);
        var routeConflicts = diagnostics.All(diagnostic => diagnostic.Code is "composition/proper-crossing" or "composition/ambiguous-corridor");
        if (diagnostics.Count == 0 || (!overlaps && !routeConflicts)) return;

        var involvedNodes = new JsSet<string>();
        void AddFlowEndpoints(JsonNode? relation)
        {
            involvedNodes.Add(IdKey(relation.Str("from")));
            involvedNodes.Add(IdKey(relation.Str("to")));
        }
        foreach (var diagnostic in diagnostics)
        {
            if (overlaps)
            {
                involvedNodes.Add(IdKey(diagnostic.Subject.Str("node")));
                involvedNodes.Add(IdKey(diagnostic.Evidence.Str("otherId")));
            }
            else
            {
                AddFlowEndpoints(diagnostic.Subject);
                AddFlowEndpoints(diagnostic.Evidence["otherRelationship"]);
            }
        }
        var involvedStages = new JsSet<double>();
        foreach (var node in nodes.Where(node => involvedNodes.Has(IdKey(node.Str("id"))))) involvedStages.Add(StageOf(node));
        var baseline = ((Func<DataflowCompilation.NodeEditGeometry>)error.Data["measureNodeEditGeometry"]!)();
        var tested = new HashSet<string>(StringComparer.Ordinal);
        var visibleLegend = VisibleLegend(error);

        bool VerifyChanges(List<RowEdit> edits)
        {
            // Apply exactly the emitted operations to the original input. Missing rows
            // stay missing and must compile with the new authored rows in place.
            var patched = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, dataflow);
            foreach (var (index, row) in edits) patched["nodes"]![index]!["row"] = row;
            try
            {
                var result = ctx.Diagnostics.WithIsolatedRecording(() => Unrecorded(() =>
                    new DataflowCompiler(ctx.ForCandidate(patched), patched, qualityProfile, null, discoverFixes: false, measureNodeEditGeometry: true)
                        .CompileDataflowScene()!));
                return (!visibleLegend || result.Svg.Contains(" data-legend=\"\"", StringComparison.Ordinal))
                    && NodeEditPreservesLabels(baseline, result.NodeEditGeometry!)
                    && verifyRenderedSvg!(result.Svg, patched, complete: true);
            }
            catch (ArchifyDiagnosticException proposalError) when (proposalError.Diagnostics.Count > 0)
            {
                return false;
            }
        }

        List<RowEdit>? FindVerifiedPlacement(JsSet<double> movableStages, JsSet<string>? movableNodes = null)
        {
            var unplaced = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, dataflow);
            foreach (var node in unplaced["nodes"].AsArrayOrEmpty().Select(node => (JsonObject)node!))
            {
                if (!movableStages.Has(StageOf(node)) || (movableNodes is not null && !movableNodes.Has(IdKey(node.Str("id"))))) continue;
                node.Remove("row");   // `{ ...node, row: undefined }`
            }
            StageRowPlan assignments;
            try
            {
                // The repair gate excludes geometry pins. Replay still uses the authored routes.
                assignments = ctx.Diagnostics.WithIsolatedRecording(() => Unrecorded(() =>
                {
                    var unplacedCtx = ctx.ForCandidate(unplaced);
                    return new DataflowCompiler(unplacedCtx, unplaced, qualityProfile, null)
                        .AssignMissingStageRows(new DataflowGeometry(unplacedCtx, unplaced, qualityProfile), canReorderOption: true);
                }));
            }
            catch (ArchifyDiagnosticException proposalError) when (DataflowCompilation.LayoutFailure(proposalError))
            {
                return null;
            }
            foreach (var placement in new[] { assignments.Ordered, assignments.Baseline })
            {
                if (placement is null) continue;
                var edits = new List<RowEdit>();
                for (var index = 0; index < nodes.Count; index++)
                {
                    if (!nodes[index].ContainsKey("row")) continue;
                    var row = placement[index].Num("row") ?? double.NaN;
                    if (nodes[index].Num("row") != row) edits.Add(new(index, row));
                }
                var key = "[" + string.Join(",", edits.Select(edit => $"{{\"index\":{Js.Num(edit.Index)},\"row\":{Js.Num(edit.Row)}}}")) + "]";
                if (edits.Count == 0 || !tested.Add(key)) continue;
                if (VerifyChanges(edits)) return edits;
            }
            return null;
        }

        var edits = involvedNodes.Count > 0 ? FindVerifiedPlacement(involvedStages, involvedNodes) : null;
        edits ??= FindVerifiedPlacement(involvedStages);
        if (edits is null)
        {
            // Follow flow endpoints so two unrelated flows in one stage cannot join their components.
            var connectedNodes = new JsSet<string>();
            var order = involvedNodes.ToList();
            foreach (var id in order) connectedNodes.Add(id);
            for (var at = 0; at < order.Count; at++)
            {
                var id = order[at];
                foreach (var flow in flows)
                {
                    var (from, to) = (IdKey(flow.Str("from")), IdKey(flow.Str("to")));
                    if (from == id && !connectedNodes.Has(to)) { connectedNodes.Add(to); order.Add(to); }
                    if (to == id && !connectedNodes.Has(from)) { connectedNodes.Add(from); order.Add(from); }
                }
            }
            var connectedStages = new JsSet<double>();
            foreach (var node in nodes.Where(node => connectedNodes.Has(IdKey(node.Str("id"))))) connectedStages.Add(StageOf(node));
            if (connectedStages.Count > involvedStages.Count)
            {
                var movable = new JsSet<string>();
                foreach (var node in nodes.Where(node => involvedStages.Has(StageOf(node)) || connectedNodes.Has(IdKey(node.Str("id")))))
                    movable.Add(IdKey(node.Str("id")));
                edits = FindVerifiedPlacement(connectedStages, movable);
            }
        }
        if (edits is null) return;

        void TryReverting(Func<RowEdit, bool> shouldRevert)
        {
            var smaller = edits.Where(edit => !shouldRevert(edit)).ToList();
            if (smaller.Count > 0 && VerifyChanges(smaller)) edits = smaller;
        }

        var editedStages = new JsSet<double>();
        foreach (var edit in edits) editedStages.Add(StageOf(nodes[edit.Index]));
        if (editedStages.Count <= 5)
        {
            var restoreOrder = editedStages.ToList();
            Js.Sort(restoreOrder, (a, b) => (involvedStages.Has(a) ? 1 : 0) - (involvedStages.Has(b) ? 1 : 0));
            foreach (var stage in restoreOrder) TryReverting(edit => StageOf(nodes[edit.Index]) == stage);
        }
        if (edits.Count <= 8)
        {
            double Priority(RowEdit edit)
            {
                var node = nodes[edit.Index];
                return involvedNodes.Has(IdKey(node.Str("id"))) ? 2 : involvedStages.Has(StageOf(node)) ? 1 : 0;
            }
            var ordered = edits.ToList();
            Js.Sort(ordered, (a, b) => Priority(a) - Priority(b));
            foreach (var edit in ordered) TryReverting(other => ReferenceEquals(other, edit));
        }

        List<RepairChange> changes = [.. edits.Select(edit => RepairChange.Replace($"/nodes/{Js.Num(edit.Index)}/row", edit.Row))];
        var primary = diagnostics[0];
        primary.Evidence["verifiedRepair"] = new JsonObject
        {
            ["kind"] = "optional-stage-row-placement", ["scope"] = "complete-dataflow-compile", ["changes"] = RepairChange.ToJson(changes),
        };
        primary.SupportedFixes.Insert(0, "If the authored rows are flexible, apply these edits together: "
            + string.Join(", ", changes.Select(change => $"set {change.Path} to {Js.PrimitiveString(change.Value)}"))
            + ". Then run finalize for browser verification");
    }


    internal void AddPresentationRepair(ArchifyDiagnosticException error)
    {
        if (verifyRenderedSvg is null || error.Data["measureNodeEditGeometry"] is not Func<DataflowCompilation.NodeEditGeometry> measureNodeEditGeometry
            || !ReferenceRepair.CanProbeSceneRepairs(dataflow, discoverFixes: true)) return;
        var diagnostics = error.Diagnostics;
        var widthProblems = diagnostics.Where(diagnostic => DataflowCompilation.IsNodeWidthCode(diagnostic.Code)).ToList();
        var stageProblem = diagnostics.FirstOrDefault(diagnostic => diagnostic.Code == STAGE_WIDTH_CODE);
        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
        var verticalOnly = errors.Count > 0 && errors.Count <= 8
            && errors.All(diagnostic => DataflowCompilation.IsVerticalBoundsCode(diagnostic.Code))
            && !flows.Any(DataflowCompilation.HasPinnedFlowGeometry);
        if (widthProblems.Count == 0 && stageProblem is null && !verticalOnly) return;
        static bool IsHorizontalOverflow(Diagnostic diagnostic) =>
            diagnostic.Code == HORIZONTAL_BOUNDS_CODE && diagnostic.Evidence["requiredViewBoxWidthPx"].Truthy();
        var baseline = measureNodeEditGeometry();
        var visibleLegend = VisibleLegend(error);

        bool Verify(IReadOnlyList<RepairChange> changes, Action? onViewportHeightIssue = null)
        {
            var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, dataflow);
            ReferenceRepair.ApplyRepairChanges(candidate, changes);
            try
            {
                return ctx.Diagnostics.WithIsolatedRecording(() =>
                {
                    SchemaValidator.Validate(ctx.Type, candidate, ctx.Diagnostics);
                    DiagramLoader.ValidateCrossCollectionContracts(ctx.Type, candidate, ctx.Diagnostics);
                    EngineeringProfiles.Validate(ctx.Type, candidate, ctx.Diagnostics);
                    var result = Unrecorded(() => new DataflowCompiler(ctx.ForCandidate(candidate), candidate, qualityProfile, verifyRenderedSvg,
                        discoverFixes: false, measureNodeEditGeometry: true).CompileDataflowScene()!);
                    return (!visibleLegend || result.Svg.Contains(" data-legend=\"\"", StringComparison.Ordinal))
                        && NodeEditPreservesLabels(baseline, result.NodeEditGeometry!)
                        && verifyRenderedSvg(result.Svg, candidate, complete: true, onViewportHeightIssue);
                });
            }
            catch (ArchifyDiagnosticException proposalError) when (proposalError.Diagnostics.Count > 0)
            {
                return false;
            }
        }

        if (verticalOnly)
        {
            var paths = new JsSet<string>();
            foreach (var diagnostic in errors) paths.Add(diagnostic.Path ?? "undefined");
            if (paths.All(pointer => pointer.EndsWith("/yOffset", StringComparison.Ordinal)))
            {
                var sorted = paths.ToList();
                Js.Sort(sorted, (a, b) => Js.ToNumber(a.Split('/')[2]) - Js.ToNumber(b.Split('/')[2]));
                List<RepairChange> changes = [.. sorted.Select(RepairChange.Remove)];
                if (Verify(changes))
                {
                    Scene(diagnostics, "optional-y-offset-removal", changes, "If the authored vertical offsets are flexible, ", dataflow, errors);
                    return;
                }
            }
            if (ctx.Meta?["viewBox"] is JsonArray viewBox && errors.All(diagnostic => diagnostic.Code == "dataflow/node-below-area"))
            {
                var height = J.Coord(viewBox[1]);
                var nextHeight = Js.MaxOf(errors.Select(diagnostic => Math.Ceiling(diagnostic.Evidence.Num("requiredViewBoxHeight") ?? double.NaN)), double.NegativeInfinity);
                if (nextHeight > height && DesktopReadability.PredictedFixedWidthOverflow(J.Coord(viewBox[0]), nextHeight) is null)
                {
                    List<RepairChange> changes = [RepairChange.Replace("/meta/viewBox", new JsonArray(viewBox[0]?.DeepClone(), nextHeight))];
                    if (Verify(changes)) Scene(diagnostics, "optional-viewbox-height", changes, "If the authored canvas height is flexible, ", dataflow, errors);
                }
            }
            return;
        }

        List<RepairChange>? VerifyCanvasWidth(double floor, IReadOnlyList<RepairChange>? widthEdits = null)
        {
            var viewBox = (JsonArray)ctx.Meta!["viewBox"]!;
            List<RepairChange> Edit(double width) => [.. widthEdits ?? [], RepairChange.Replace("/meta/viewBox", new JsonArray(width, viewBox[1]?.DeepClone()))];
            var sawViewportHeightIssue = false;
            var changes = Edit(floor);
            if (Verify(changes, () => sawViewportHeightIssue = true)) return changes;
            if (qualityProfile != "showcase" || !sawViewportHeightIssue) return null;
            var wider = Math.Max(floor, Math.Ceiling(DesktopReadability.DECLARED_WIDE_READER_RATIO * J.Coord(viewBox[1])));
            if (wider == floor) return null;
            var retry = Edit(wider);
            return Verify(retry) ? retry : null;
        }

        var widths = new JsMap<int, double>();
        foreach (var diagnostic in widthProblems)
        {
            var index = (int)Js.ToNumber(diagnostic.Path!.Split('/')[2]);
            var required = diagnostic.Evidence.Num("requiredWidthPx") ?? diagnostic.Evidence.Num("minimumWidthPx") ?? double.NaN;
            widths.Set(index, Math.Max(widths.Has(index) ? widths.Get(index) : 0, required));
        }
        if (widths.Count > 0 && widths.Count <= 8)
        {
            var sortedWidths = widths.Entries.ToList();
            Js.Sort(sortedWidths, (a, b) => a.Key - b.Key);
            List<RepairChange> changes = [.. sortedWidths.Select(entry =>
                new RepairChange(nodes[entry.Key].ContainsKey("width") ? "replace" : "add", $"/nodes/{Js.Num(entry.Key)}/width", entry.Value))];
            var widthSawViewportIssue = false;
            if (stageProblem is null && Verify(changes, () => widthSawViewportIssue = true))
            {
                var singleBrand = changes.Count == 1 && changes[0].Op == "replace"
                    ? widthProblems.FirstOrDefault(diagnostic => diagnostic.Code == "layout/brand-top-rail") : null;
                Scene(diagnostics, "optional-node-width", changes, "If the authored node widths are flexible, ", dataflow, widthProblems, singleBrand);
                // Preserve the existing single brand-width instruction for callers that use it.
                if (singleBrand is not null)
                {
                    singleBrand.SupportedFixes.Clear();
                    singleBrand.SupportedFixes.Add($"set {changes[0].Path} to {Js.PrimitiveString(changes[0].Value)}");
                }
                return;
            }
            if (ctx.Meta?["viewBox"] is JsonArray viewBox && errors.All(diagnostic =>
                widthProblems.Any(problem => ReferenceEquals(problem, diagnostic)) || ReferenceEquals(diagnostic, stageProblem) || IsHorizontalOverflow(diagnostic)))
            {
                var oldWidth = J.Coord(viewBox[0]);
                var height = J.Coord(viewBox[1]);
                var horizontalFloors = errors.Where(IsHorizontalOverflow).Select(diagnostic => diagnostic.Evidence.Num("requiredViewBoxWidthPx") ?? double.NaN);
                var canvasFloor = Js.MaxOf([oldWidth, stageProblem?.Evidence.Num("requiredWidthPx") ?? 0,
                    .. horizontalFloors,
                    .. widths.Entries.Select(entry => Math.Ceiling(DataflowCompilation.StageX(StageOf(nodes[entry.Key])) + entry.Value / 2 + 24)),
                    widthSawViewportIssue && qualityProfile == "showcase" ? Math.Ceiling(DesktopReadability.DECLARED_WIDE_READER_RATIO * height) : 0],
                    double.NegativeInfinity);
                if (canvasFloor > oldWidth)
                {
                    var combined = VerifyCanvasWidth(canvasFloor, changes);
                    if (combined is not null)
                    {
                        Scene(diagnostics, "optional-node-and-canvas-width", combined, "If the authored node and canvas widths are flexible, ", dataflow,
                            errors, stageProblem ?? widthProblems[0]);
                        return;
                    }
                }
            }
        }

        if (errors.Count > 0 && errors.All(diagnostic => diagnostic.Code == "dataflow/node-label-overflow"))
        {
            ReferenceRepair.AddCardBackedLabelRepair(dataflow, "nodes", errors, "node", (_, _) => true, changes => Verify(changes));
        }
        else if (errors.Count > 0 && errors.All(diagnostic => diagnostic.Code == "dataflow/node-sublabel-overflow"))
        {
            ReferenceRepair.AddCardBackedSublabelRepair(dataflow, "nodes", diagnostics, "node", changes => Verify(changes), errors);
        }

        if (stageProblem is null || ctx.Meta?["viewBox"] is not JsonArray) return;
        var stageChanges = VerifyCanvasWidth(stageProblem.Evidence.Num("requiredWidthPx") ?? double.NaN);
        if (stageChanges is null) return;
        Scene(diagnostics, "optional-viewbox-width", stageChanges, "If the authored canvas width is flexible, ", dataflow,
            [.. diagnostics.Where(diagnostic => ReferenceEquals(diagnostic, stageProblem) || IsHorizontalOverflow(diagnostic))], stageProblem);
    }
}
