using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// compileWorkflow's result (workflow-compiler.mjs:56-63, :969, :979-995). `Receipt` carries every receipt key but `diagnostics`
// (a C# Diagnostic has no JSON form); `Diagnostics` is that key. The repair layer edits those diagnostics in place, as upstream's
// wrappers edit the array the receipt shares. `MeasureRepairGeometry`, `ExpectsVisibleLegend` (:980-981) and the baseline
// compile's `RepairGeometry` (:956) are repair plumbing that never reaches a receipt.
internal sealed record WorkflowCompileResult(bool Ok, string? Svg, JsonObject Receipt, string? Error, IReadOnlyList<Diagnostic> Diagnostics)
{
    public Func<WorkflowRepairGeometry?>? MeasureRepairGeometry { get; init; }
    public bool ExpectsVisibleLegend { get; init; }
    public WorkflowRepairGeometry? RepairGeometry { get; init; }
}

// The rendered-SVG verifier render-workflow.mjs:27-34 passes: `(svg, { complete = false, diagram = workflow })`; a null diagram is
// the authored one.
internal delegate bool WorkflowSvgVerifier(string svg, bool complete = false, JsonObject? diagram = null);

// routedRepairGeometry's pinned label entry `{ rect, halfStroke, distance }` (workflow-compiler.mjs:839, :853-855).
internal sealed class WorkflowPinnedLabel(LabelRect rect, double halfStroke)
{
    public LabelRect Rect { get; } = rect;
    public double HalfStroke { get; } = halfStroke;
    public double Distance { get; set; }
}

// routedRepairGeometry's `{ arrowheadMasks, pinnedLabels, paths }`, keyed by authored edge index (workflow-compiler.mjs:842).
internal sealed class WorkflowRepairGeometry(JsMap<int, WorkflowPinnedLabel> pinnedLabels, JsMap<int, CrossingPath> paths)
{
    public HashSet<string> ArrowheadMasks { get; set; } = new(StringComparer.Ordinal);
    public JsMap<int, WorkflowPinnedLabel> PinnedLabels { get; } = pinnedLabels;
    public JsMap<int, CrossingPath> Paths { get; } = paths;
}

// `baselineRouting: { pathCache, readableSideCache }` (workflow-compiler.mjs:870): the routes an attempt already chose.
internal sealed record WorkflowBaselineRouting(JsMap<JsonObject, WorkflowCompilation.RoutedPath> PathCache,
    JsMap<JsonObject, WorkflowCompilation.Sides?> ReadableSideCache);

// compileWorkflowInternal's options bag (workflow-compiler.mjs:262-272) plus the per-top-level-compile width table (R8). The retries
// forward it whole (`{ ...options, … }` is a `with` copy): LayoutFeedback carries keepLaneTitleShift and reverseSourcePorts, FixResults
// is the one cache of a top-level compileWorkflow call.
internal sealed record WorkflowCompileOptions(WorkflowDoc Workflow, string? QualityProfile, JsonObject? SourceEvidence, WorkflowWidths Widths,
    bool DiscoverFixes = true, JsonObject? LayoutFeedback = null, JsMap<string, double>? WidthOverrides = null,
    WorkflowSvgVerifier? VerifyRenderedSvg = null, JsMap<string, WorkflowRepairGeometry?>? FixResults = null,
    WorkflowBaselineRouting? BaselineRouting = null);

// workflow-compiler.mjs: the public entry (:1459-1471), the repair wrappers (:238-260, :1231-1457) and the feedback wrappers around
// compileWorkflowInternal (:999-1229).
internal static class WorkflowCompiler
{
    internal const int MaxFixProbes = 8;
    internal const int MaxEndpointFixProbes = 6;
    internal const int MaxEndpointSuggestions = 3;
    const double MaxPinnedLabelRouteDistance = 20;

    // compileWorkflow (:1459-1471). The success-path recordDiagnostic of group-caption-obscured (:1463-1466) runs inside the
    // renderer's isolated scope and is discarded (WorkflowRenderer records the receipt's warnings).
    public static WorkflowCompileResult Compile(RenderContext ctx, WorkflowDoc workflow, string? qualityProfile, JsonObject? sourceEvidence,
        WorkflowSvgVerifier? verifyRenderedSvg = null)
    {
        var options = new WorkflowCompileOptions(workflow, qualityProfile, sourceEvidence, new WorkflowWidths(),
            VerifyRenderedSvg: verifyRenderedSvg, FixResults: new());
        var result = AddVerifiedPlacementRepair(ctx, AddVerifiedCrossingRepair(ctx, CompileWorkflowWithFeedback(ctx, options), options), options);
        AddVerifiedWorkflowPresentationRepair(ctx, result, options);
        return result;
    }

    // verifiedCandidateGeometry (:238-241)
    internal static WorkflowRepairGeometry? VerifiedCandidateGeometry(WorkflowCompileResult candidate, Func<string, bool>? verifyRenderedSvg)
    {
        if (!candidate.Ok || (verifyRenderedSvg is not null && !verifyRenderedSvg(candidate.Svg!))) return null;
        return candidate.MeasureRepairGeometry!();
    }

    static Func<string, bool>? Plain(WorkflowSvgVerifier? verify) => verify is null ? null : svg => verify(svg);

    // preservesRepairGeometry (:243-260)
    internal static bool PreservesRepairGeometry(WorkflowRepairGeometry? candidate, Func<WorkflowRepairGeometry?>? measureBaseline)
    {
        if (candidate is null) return false;
        if (candidate.ArrowheadMasks.Count == 0 && candidate.PinnedLabels.Count == 0) return true;
        var baseline = measureBaseline?.Invoke();
        foreach (var pair in candidate.ArrowheadMasks)
        {
            if (baseline?.ArrowheadMasks.Contains(pair) != true) return false;
        }
        foreach (var (index, after) in candidate.PinnedLabels.Entries)
        {
            var before = baseline?.PinnedLabels.Get(index);
            if (before is null) continue;
            if (before.Distance >= before.HalfStroke && after.Distance < after.HalfStroke) return false;
            if (before.Distance > MaxPinnedLabelRouteDistance) continue;
            if (after.Distance > Math.Max(16, before.Distance + 2)
                || RouteCrossings.HasNewPinnedLabelCompetitor(index, new PinnedLabelScene<int>(before.Rect, before.Distance, baseline!.Paths),
                    new PinnedLabelScene<int>(after.Rect, after.Distance, candidate.Paths))) return false;
        }
        return true;
    }

    // addVerifiedCrossingRepair (:1231-1267)
    static WorkflowCompileResult AddVerifiedCrossingRepair(RenderContext ctx, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        if (result.Ok || workflow.SchemaVersion != 2 || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)) return result;
        var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity != Severity.Warning).ToList();
        if (errors.Count == 0 || errors.Any(diagnostic => diagnostic.Code != "composition/proper-crossing")) return result;
        var diagnostic = errors[0];
        var indexes = new List<int>();
        foreach (var value in (JsonNode?[])[diagnostic.Subject["index"], diagnostic.Evidence["otherRelationship"]?["index"]])
        {
            if (IntegerAt(value) is not { } index || index < 0 || index >= workflow.Edges.Count) return result;
            indexes.Add((int)index);
        }
        var groups = indexes.Select(index => ((string[])["fromSide", "toSide", "route"])
            .Where(field => workflow.Edges[index][field].Truthy() && !StrictEquals(workflow.Edges[index][field], "auto"))
            .Select(field => (Index: index, Field: field)).ToList()).ToList();
        // Try each complete set of optional side/preset constraints, then the pair.
        // At most three full compiler probes; do not search every field combination.
        var seen = new JsSet<string>();
        foreach (var removals in (List<(int Index, string Field)>[])[.. groups, [.. groups.SelectMany(group => group)]])
        {
            var key = string.Join(",", removals.Select(removal => $"{removal.Index}/{removal.Field}"));   // JSON.stringify(removals)
            if (removals.Count == 0 || seen.Has(key)) continue;
            seen.Add(key);
            var candidate = WorkflowPlacementRepair.CloneWorkflowForRepair(ctx, workflow);
            foreach (var (index, field) in removals) candidate.Edges[index].Remove(field);
            var verified = ctx.Diagnostics.WithRecordingSuppressed(() => CompileWorkflowWithFeedback(ctx, options with { Workflow = candidate, DiscoverFixes = false }));
            var geometry = VerifiedCandidateGeometry(verified, Plain(options.VerifyRenderedSvg));
            if (!PreservesRepairGeometry(geometry, result.MeasureRepairGeometry)) continue;
            List<RepairChange> changes = [.. removals.Select(removal => RepairChange.Remove($"/edges/{removal.Index}/{removal.Field}"))];
            var fix = $"if these endpoint sides and route presets are optional, remove {string.Join(", ", changes.Select(change => change.Path))} together; this complete workflow passes compilation with those edits (browser verification still required)";
            diagnostic.Evidence["verifiedRepair"] = new JsonObject { ["scope"] = "complete-workflow-compile", ["changes"] = RepairChange.ToJson(changes) };
            diagnostic.SupportedFixes.Insert(0, fix);
            return result;
        }
        return result;
    }

    // addVerifiedPlacementRepair (:1269-1325)
    static WorkflowCompileResult AddVerifiedPlacementRepair(RenderContext ctx, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        if (result.Ok || workflow.SchemaVersion != 2 || Profile(options) != "showcase" || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)) return result;
        var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity != Severity.Warning).ToList();
        if (errors.Count == 0 || errors.Any(diagnostic => diagnostic.Evidence["verifiedRepair"].Truthy())) return result;
        // Node overlaps stop validation before the routing pass, so they are
        // reported separately from route conflicts.
        var routeConflict = errors.All(diagnostic => RouteOrderCodes.Contains(diagnostic.Code));
        var nodeOverlap = errors.All(diagnostic => diagnostic.Code == "workflow/node-overlap");
        if (!routeConflict && !nodeOverlap) return result;
        if (nodeOverlap && options.VerifyRenderedSvg is { } verify)
        {
            var peers = WorkflowPlacementRepair.SeparateWorkflowCellPeers(ctx, workflow, errors);
            if (peers is { } separated && separated.Changes.Count > 0)
            {
                var verified = ctx.Diagnostics.WithRecordingSuppressed(() => CompileWorkflowWithFeedback(ctx, options with { Workflow = separated.Proposed, DiscoverFixes = false }));
                var geometry = VerifiedCandidateGeometry(verified, svg => verify(svg, complete: true));
                if (PreservesRepairGeometry(geometry, result.MeasureRepairGeometry))
                {
                    ReferenceRepair.AddVerifiedSceneRepair(workflow.ToJson(), errors, "optional-node-placement", separated.Changes,
                        "If the authored row offsets are flexible, ");
                    return result;
                }
            }
        }
        Func<WorkflowDoc, PlacementProposal>[] proposals =
        [
            input => WorkflowPlacementRepair.ProposeWorkflowPlacement(ctx, input),
            input => WorkflowPlacementRepair.RankedWorkflowPlacement(ctx, input),
            input => WorkflowPlacementRepair.RankedWorkflowPlacement(ctx, input, resetMovedOffsets: true),
        ];
        foreach (var propose in proposals)
        {
            var proposal = propose(workflow);
            if (!proposal.Eligible || proposal.Changes!.Count == 0 || (nodeOverlap && proposal.LeftRail)) continue;
            var verified = ctx.Diagnostics.WithRecordingSuppressed(() => CompileWorkflowWithFeedback(ctx, options with { Workflow = proposal.Proposed!, DiscoverFixes = false }));
            var geometry = VerifiedCandidateGeometry(verified, Plain(options.VerifyRenderedSvg));
            if (!PreservesRepairGeometry(geometry, result.MeasureRepairGeometry)) continue;
            var diagnostic = errors[0];
            diagnostic.Evidence["verifiedRepair"] = new JsonObject
            {
                ["scope"] = "complete-workflow-compile", ["kind"] = "optional-node-placement", ["changes"] = RepairChange.ToJson(proposal.Changes),
            };
            diagnostic.SupportedFixes.Insert(0,
                "if node columns and row offsets are flexible, apply the complete optional-node-placement changes in evidence.verifiedRepair together; this workflow then passes compilation with every node, relationship, lane, condition and mainPath preserved (browser verification and visual review still required)");
            break;
        }
        return result;
    }

    static string? Profile(WorkflowCompileOptions options) =>
        !string.IsNullOrEmpty(options.QualityProfile) ? options.QualityProfile : options.Workflow.Meta.Str("quality_profile");

    static readonly string[] WorkflowNodeOverflowCodes = ["workflow/node-label-overflow", "workflow/node-sublabel-overflow", "workflow/node-tag-overflow"];

    // sublabelFitsFontBudget (:1331-1333)
    static bool SublabelFitsFontBudget(Diagnostic error) =>
        error.Code == "workflow/sublabel-readability" && error.Evidence.Num("requiredFontPx") <= error.Evidence.Num("maximumSlotFontPx");

    // requiredWorkflowNodeWidth (:1335-1342): null is `undefined`.
    static double? RequiredWorkflowNodeWidth(Diagnostic error)
    {
        var evidence = error.Evidence;
        if (error.Code == "layout/brand-top-rail") return evidence.Num("minimumWidthPx");
        if (WorkflowNodeOverflowCodes.Contains(error.Code)) return evidence.Num("requiredWidthPx");
        if (SublabelFitsFontBudget(error))
            return Math.Ceiling((evidence.Num("requiredTextWidthPx") ?? double.NaN) + ((evidence.Num("widthPx") ?? double.NaN) - (evidence.Num("availableTextWidthPx") ?? double.NaN)));
        return null;
    }

    static readonly System.Text.RegularExpressions.Regex NodeTextPath = new(@"^/nodes/(0|[1-9][0-9]*)/(?:width|label|sublabel|tag)\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // addVerifiedWorkflowPresentationRepair (:1344-1457). `workflow` is the authored document (options.workflow); the shared
    // repairs read its JSON for pointer order, declarations and cards.
    static void AddVerifiedWorkflowPresentationRepair(RenderContext ctx, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        var verifyRenderedSvg = options.VerifyRenderedSvg;
        if (result.Ok || verifyRenderedSvg is null) return;
        var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
        if (errors.Count == 0 || errors.Any(diagnostic => diagnostic.Evidence["verifiedRepair"].Truthy())) return;

        var showcase = Profile(options) == "showcase";
        var document = workflow.ToJson();
        var remainingProbes = 6;
        bool VerifyCompleteFix(IReadOnlyList<RepairChange> changes)
        {
            if (remainingProbes == 0) return false;
            remainingProbes -= 1;
            // Structured repairs must verify the authored patch independently of the
            // weaker prose probes cached by acceptsFix.
            return ctx.Diagnostics.WithRecordingSuppressed(() =>
            {
                var candidateJson = workflow.ToJson();
                ReferenceRepair.ApplyRepairChanges(candidateJson, changes);
                try
                {
                    EngineeringProfiles.Validate(DiagramType.Workflow, candidateJson, ctx.Diagnostics);
                }
                catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
                {
                    return false;
                }
                var candidate = WorkflowPlacementRepair.WithRepairSymbols(ctx, workflow, candidateJson);
                var verified = CompileWorkflowWithFeedback(ctx, options with { Workflow = candidate, DiscoverFixes = false });
                var geometry = VerifiedCandidateGeometry(verified, svg =>
                    (!result.ExpectsVisibleLegend || svg.Contains(" data-legend=\"\"", StringComparison.Ordinal))
                    && verifyRenderedSvg(svg, showcase, candidateJson));
                return PreservesRepairGeometry(geometry, result.MeasureRepairGeometry);
            });
        }

        bool Offer(string kind, IReadOnlyList<RepairChange> changes, string condition)
        {
            if (!VerifyCompleteFix(changes)) return false;
            ReferenceRepair.AddVerifiedSceneRepair(document, result.Diagnostics, kind, changes, condition, errors);
            return true;
        }

        static bool IsUnknownReference(Diagnostic diagnostic) => diagnostic.Code is "workflow/unknown-edge-endpoint" or "workflow/unknown-endpoint";
        var referenceIds = new JsSet<string>();
        if (workflow.SchemaVersion == 2)
            foreach (var diagnostic in errors.Where(IsUnknownReference)) referenceIds.Add(IdKey(diagnostic.Evidence["unknownNodeId"]));
        if (referenceIds.Count > 1)
        {
            ReferenceRepair.AddReferenceBundles(document, "nodes", result.Diagnostics,
                diagnostic => IsUnknownReference(diagnostic) ? new ReferenceRepair.ReferenceSite(diagnostic.Evidence.Str("unknownNodeId")) : null,
                "node", "verifiedNodeId", (changes, _) => VerifyCompleteFix(changes));
            if (errors.Any(diagnostic => diagnostic.Evidence["verifiedRepair"].Truthy())) return;
        }

        var error = errors[0];
        if (errors.Count == 1 && error.SupportedFixes.Count > 0 && error.Code is "workflow/duplicate-lane-id" or "workflow/duplicate-node-id")
        {
            var path = error.Path ?? "undefined";
            var parts = path.Split('/');
            var collection = parts[1];
            var declarations = collection == "lanes" ? workflow.Lanes : workflow.Nodes;
            var value = WorkflowCompilation.UnusedWorkflowId(workflow, collection, Tpl(declarations[int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)], "id"));
            if (Offer("source-confirmed-duplicate-id-rename", [RepairChange.Replace(path, value)], "If the first declaration should keep the ID and its references, "))
                error.SupportedFixes.RemoveRange(1, error.SupportedFixes.Count - 1);
            return;
        }
        if (errors.Count == 1 && error.Code == "workflow/viewbox-capacity" && workflow.Meta["viewBox"] is JsonArray authoredViewBox)
        {
            var required = error.Evidence["requiredViewBox"] as JsonArray;
            var value = new JsonArray([.. authoredViewBox.Select((dim, index) =>
                (JsonNode?)Math.Max(dim?.D() ?? double.NaN, required is not null && index < required.Count ? required[index]?.D() ?? double.NaN : double.NaN))]);
            if (!Offer("optional-viewbox-size", [RepairChange.Replace("/meta/viewBox", value)], "If the canvas can grow, "))
                Offer("optional-viewbox-removal", [RepairChange.Remove("/meta/viewBox")], "If the canvas dimensions can change, ");
            return;
        }

        var nodeList = workflow.Nodes;
        var nodeIds = new JsSet<string>();
        foreach (var node in nodeList) nodeIds.Add(IdKey(node["id"]));
        var duplicateNodes = nodeIds.Count != nodeList.Count;
        var brandOnly = errors.Count <= 4 && errors.All(diagnostic => diagnostic.Code == "layout/brand-top-rail");
        var withinTextSceneLimit = nodeList.Count <= 32 && workflow.Edges.Count <= 48;
        var nodeIndexes = errors.Select(diagnostic =>
        {
            var match = NodeTextPath.Match(diagnostic.Subject.Str("path") ?? "undefined");
            return match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
        }).ToList();
        if (!duplicateNodes && (brandOnly || withinTextSceneLimit) && nodeIndexes.All(index => index >= 0 && index < nodeList.Count))
        {
            var requiredWidths = errors.Select(RequiredWorkflowNodeWidth).ToList();
            if (errors.Count <= 8 && requiredWidths.All(width => width is { } value && double.IsFinite(value)))
            {
                var widths = new JsMap<int, double>();
                for (var offset = 0; offset < nodeIndexes.Count; offset++)
                {
                    var index = nodeIndexes[offset];
                    widths.Set(index, Math.Max(widths.Has(index) ? widths.Get(index) : 0, requiredWidths[offset]!.Value));
                }
                var entries = widths.Entries.ToList();
                Js.Sort(entries, (a, b) => a.Key - b.Key);
                List<RepairChange> changes = [.. entries.Select(entry =>
                    new RepairChange(nodeList[entry.Key].ContainsKey("width") ? "replace" : "add", $"/nodes/{entry.Key}/width", entry.Value))];
                if (Offer("optional-node-width", changes, "If the authored node widths are flexible, ")) return;
            }
            if (!withinTextSceneLimit) return;
            if (errors.All(diagnostic => diagnostic.Code == "workflow/node-label-overflow"))
            {
                ReferenceRepair.AddCardBackedLabelRepair(document, "nodes", errors, "node", (_, _) => true, VerifyCompleteFix);
            }
            else if (errors.All(diagnostic => diagnostic.Code == "workflow/node-sublabel-overflow" || SublabelFitsFontBudget(diagnostic)))
            {
                ReferenceRepair.AddCardBackedSublabelRepair(document, "nodes", result.Diagnostics, "node", VerifyCompleteFix, errors);
            }
            return;
        }

        if (errors.Count != 1 || error.Code != "workflow/route-preset-conflict") return;
        var presetPath = error.Subject.Str("path") ?? "undefined";
        var invariant = error.Evidence.Str("invariant");
        var edge = workflow.Edges[int.Parse(presetPath.Split('/')[2], System.Globalization.CultureInfo.InvariantCulture)];
        if (invariant == "edge-label node clearance" && edge["label"].Truthy()
            && ((string[])["labelAt", "labelDx", "labelDy", "labelSegment"]).All(field => !edge.ContainsKey(field)))
        {
            var pointCount = (error.Evidence["points"] as JsonArray)?.Count ?? 0;
            for (var value = 0; value < Math.Min(pointCount - 1, 3); value += 1)
            {
                var segmentPath = presetPath.EndsWith("/route", StringComparison.Ordinal) ? presetPath[..^"/route".Length] + "/labelSegment" : presetPath;
                if (Offer("optional-label-segment", [RepairChange.Add(segmentPath, value)], "If the connection label segment is flexible, ")) return;
            }
        }
        if (edge.ContainsKey("route"))
            Offer("optional-route-preset", [RepairChange.Remove(presetPath)], "If the authored route preset is flexible, ");
    }

    // compilerFailure (:663-671)
    public static WorkflowCompileResult CompilerFailure(string contract, IReadOnlyList<Diagnostic> diagnostics, string? error = null) =>
        new(false, null, new JsonObject { ["contract"] = contract }, error ?? string.Join("\n", diagnostics.Select(d => d.Message)), diagnostics);

    // feedbackFailure (:5646-5665)
    static WorkflowCompileResult FeedbackFailure(JsonObject request)
    {
        var name = request["edge"].Truthy() ? Js.PrimitiveString(request["edge"]) : $"{Tpl(request, "from")}->{Tpl(request, "to")}";
        var message = $"Workflow edge \"{name}\" exhausted bounded readable-v2 layout feedback without a feasible automatic route.";
        Diagnostic[] diagnostics = [new("workflow/solver-budget-exhausted", Severity.Error, message,
            new JsonObject
            {
                ["diagramType"] = "workflow", ["edge"] = request["edge"]?.DeepClone(), ["from"] = request["from"]?.DeepClone(), ["to"] = request["to"]?.DeepClone(),
            },
            new JsonObject
            {
                ["attemptedCandidateFamilies"] = request["attemptedCandidateFamilies"]?.DeepClone(), ["candidateCount"] = request["candidateCount"]?.DeepClone(),
            },
            [], null)];
        return CompilerFailure("readable-v2", diagnostics, message);
    }

    static readonly string[] RouteOrderCodes = ["composition/ambiguous-corridor", "composition/proper-crossing"];
    const int MaxRouteOrderRetries = 3;

    // Automatic routes are planned in canonical order, each against those already
    // placed, so an earlier edge can take the only clear corridor of a later one
    // (a long cross-lane branch dropping between two same-lane neighbours). When
    // the readable result fails only because two automatic edges share a corridor
    // or cross, plan the later edge first and keep the retry only if it removes
    // errors; the document itself is never changed.
    static int ErrorCount(WorkflowCompileResult result) => result.Ok ? 0 : result.Diagnostics.Count(diagnostic => diagnostic.Severity != Severity.Warning);

    static double? IntegerAt(JsonNode? value) => value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && IsInteger(v.D()) ? v.D() : null;

    static double? RouteOrderRetryIndex(WorkflowCompileResult result, JsonObject layoutFeedback, WorkflowDoc workflow)
    {
        if (result.Ok) return null;
        var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity != Severity.Warning).ToList();
        if (errors.Count == 0 || !errors.All(diagnostic => RouteOrderCodes.Contains(diagnostic.Code))) return null;
        var tried = new JsSet<double>();
        foreach (var index in layoutFeedback["routeFirst"].AsArrayOrEmpty()) if (index is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number) tried.Add(v.D());
        foreach (var diagnostic in errors)
        {
            var indexes = new List<double>();
            foreach (var value in (JsonNode?[])[diagnostic.Subject["index"], diagnostic.Evidence["otherRelationship"]?["index"]])
                if (IntegerAt(value) is { } index) indexes.Add(index);
            if (indexes.Count != 2) continue;
            // Diagnostic indexes identify the authored array, not routing priority.
            Js.Sort(indexes, (a, b) => CompareWorkflowEdges(workflow.Edges[(int)a], workflow.Edges[(int)b]));
            var later = indexes[^1];
            if (!tried.Has(later)) return later;
        }
        return null;
    }

    static bool CanRepairAutomaticSublabels(WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        var profile = !string.IsNullOrEmpty(options.QualityProfile) ? options.QualityProfile : workflow.Meta.Str("quality_profile");
        if (workflow.SchemaVersion != 2 || profile != "showcase" || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)
            || result.Receipt.Str("contract") != "readable-v2" || result.Receipt["nodes"] is not JsonArray receiptNodes) return false;
        var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity != Severity.Warning).ToList();
        return errors.Count > 0 && errors.All(diagnostic =>
        {
            if (diagnostic.Code != "workflow/sublabel-readability") return false;
            var subjectNode = diagnostic.Subject["node"];
            var node = workflow.Nodes.FirstOrDefault(candidate => StrictEquals(candidate["id"], subjectNode));
            var measured = receiptNodes.OfType<JsonObject>().FirstOrDefault(candidate => StrictEquals(candidate["id"], subjectNode));
            if (node is null || !node["sublabel"].Truthy() || node.Num("width") is { } authored && double.IsFinite(authored) || measured is null) return false;
            var minimum = diagnostic.Evidence.Num("requiredFontPx") ?? double.NaN;
            if (!double.IsFinite(minimum) || minimum > Math.Min(8, diagnostic.Evidence.Num("maximumSlotFontPx") ?? double.NaN)) return false;
            var measuredWidth = measured.Num("width") ?? double.NaN;
            var padding = measuredWidth - TextFit.AvailableNodeTextWidth(measuredWidth);
            var width = Math.Ceiling((TextFit.MinimumNodeTextWidth(node.Str("sublabel"), minimum) + padding) / 4) * 4;
            return width > measuredWidth && width <= 200;
        });
    }

    // `{ ...layoutFeedback, ...extra }`: a fresh object (a JsonNode has one parent), later keys win in place.
    static JsonObject Spread(JsonObject source, params (string Key, JsonNode? Value)[] extra)
    {
        var copy = (JsonObject)source.DeepClone();
        foreach (var (key, value) in extra) copy[key] = value;
        return copy;
    }

    // compileWithRouteOrderFeedback (workflow-compiler.mjs:1068-1118)
    static WorkflowCompileResult CompileWithRouteOrderFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var first = WorkflowCompilation.CompileWorkflowInternal(ctx, options);
        if (options.Workflow.SchemaVersion != 2) return first;
        // A relative drop preset leaves endpoint positions to the renderer. When
        // ordinary routing fails, test the other ordering at at most four forks.
        // Keep an alternative only after the complete compile passes unchanged
        // validation; successful scenes and absolute authored geometry stay intact.
        var firstErrors = first.Ok ? [] : first.Diagnostics.Where(diagnostic => diagnostic.Severity != Severity.Warning).ToList();
        if (firstErrors.Count > 0 && firstErrors.All(diagnostic => RouteOrderCodes.Contains(diagnostic.Code)
                || diagnostic.Code is "workflow/explicit-pin-conflict" or "workflow/route-preset-conflict")
            && !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(options.Workflow))
        {
            var forks = options.Workflow.Nodes.Where(node =>
            {
                var outgoing = options.Workflow.Edges.Where(edge => StrictEquals(edge["from"], node["id"])).ToList();
                return outgoing.Count > 1 && outgoing.Any(edge => edge.Str("route") == "drop"
                    && !edge["via"].Truthy() && !edge.ContainsKey("channelX") && !edge.ContainsKey("channelY") && !edge["labelAt"].Truthy());
            }).ToList();
            Js.Sort(forks, (left, right) => StableCompare(left["id"], right["id"]));
            foreach (var node in forks.Take(4))
            {
                try
                {
                    var candidate = WorkflowCompilation.CompileWorkflowInternal(ctx, options with
                    {
                        DiscoverFixes = false,
                        LayoutFeedback = Spread(options.LayoutFeedback ?? [], ("reverseSourcePorts", node["id"]?.DeepClone())),
                    });
                    if (candidate.Ok) return candidate;
                }
                catch (WorkflowLayoutFeedback)
                {
                }
            }
        }
        var best = first;
        var current = first;
        var layoutFeedback = options.LayoutFeedback ?? [];
        for (var retry = 0; retry < MaxRouteOrderRetries && ErrorCount(best) > 0; retry++)
        {
            if (RouteOrderRetryIndex(current, layoutFeedback, options.Workflow) is not { } index) break;
            var routeFirst = new JsonArray([.. layoutFeedback["routeFirst"].AsArrayOrEmpty().Select(value => value?.DeepClone()), index]);
            layoutFeedback = Spread(layoutFeedback, ("fanInLabelClearance", true), ("routeFirst", routeFirst));
            try
            {
                current = WorkflowCompilation.CompileWorkflowInternal(ctx, options with { LayoutFeedback = layoutFeedback });
            }
            catch (WorkflowLayoutFeedback)
            {
                break;
            }
            // Removing a crossing may expose several text-width errors on a wider
            // canvas. Let the existing bounded sizing loop finish that automatic plan;
            // counting errors alone would discard it before sizing could run.
            if (ErrorCount(current) < ErrorCount(best) || CanRepairAutomaticSublabels(current, options)) best = current;
        }
        return best;
    }

    // compileWithLayoutFeedback (workflow-compiler.mjs:1120-1169): seeded from options.layoutFeedback, so keepLaneTitleShift survives.
    static WorkflowCompileResult CompileWithLayoutFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var layoutFeedback = (JsonObject?)options.LayoutFeedback?.DeepClone() ?? [];
        for (var attempt = 0; attempt <= MaxReadableLayoutFeedbackRounds; attempt++)
        {
            try
            {
                return CompileWithRouteOrderFeedback(ctx, options with { LayoutFeedback = layoutFeedback });
            }
            catch (WorkflowLayoutFeedback error)
            {
                var request = error.Request;
                JsonObject? nextFeedback = null;
                var name = request["edge"].Truthy() ? Js.PrimitiveString(request["edge"]) : $"{Tpl(request, "from")}->{Tpl(request, "to")}";
                var minimum = request.Num("minimum");
                if (error.Kind == "rank-gap-minimum" && IntegerAt(request["fromCol"]) is { } fromCol && IntegerAt(request["toCol"]) is { } toCol
                    && minimum is { } rankMinimum && double.IsFinite(rankMinimum))
                {
                    var key = $"{Js.Num(fromCol)}:{Js.Num(toCol)}";
                    var current = layoutFeedback.Obj("rankGapMinimums")?.Num(key) ?? double.NegativeInfinity;
                    if (rankMinimum > current + 0.0001)
                    {
                        var minimums = (JsonObject?)layoutFeedback.Obj("rankGapMinimums")?.DeepClone() ?? [];
                        minimums[key] = rankMinimum;
                        var contributors = (JsonObject?)layoutFeedback.Obj("rankGapContributors")?.DeepClone() ?? [];
                        contributors[key] = new JsonArray($"rank {Js.Num(fromCol)}→{Js.Num(toCol)} route clearance", $"edge {name} route");
                        nextFeedback = Spread(layoutFeedback, ("rankGapMinimums", minimums), ("rankGapContributors", contributors));
                    }
                }
                else if (error.Kind == "lane-gap-minimum" && minimum is { } laneMinimum && double.IsFinite(laneMinimum)
                    && laneMinimum > (layoutFeedback.Num("laneGapMin") ?? double.NegativeInfinity) + 0.0001)
                {
                    nextFeedback = Spread(layoutFeedback, ("laneGapMin", laneMinimum),
                        ("laneGapContributors", new JsonArray($"edge {name} lane-gap route clearance")));
                }
                if (nextFeedback is null || attempt == MaxReadableLayoutFeedbackRounds) return FeedbackFailure(request);
                layoutFeedback = nextFeedback;
            }
        }
        throw new InvalidOperationException("unreachable readable-v2 layout feedback state");
    }

    // acceptInwardGapOrRestore (workflow-compiler.mjs:1171-1182)
    static WorkflowCompileResult AcceptInwardGapOrRestore(RenderContext ctx, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        // An inward gap skips lane-title clearance. Keep that narrow plan only when
        // its compile passes. One retry puts the clearance back and is used only
        // when the restored document passes, so a label or a neighboring route that
        // needed the old columns gets them back.
        if (result.Ok || !DocumentExemptsInwardGap(options.Workflow, options.LayoutFeedback)) return result;
        var restored = CompileWorkflowWithFeedback(ctx, options with { LayoutFeedback = Spread(options.LayoutFeedback ?? [], ("keepLaneTitleShift", true)) });
        return restored.Ok ? restored : result;
    }

    // compileWorkflowWithFeedback (workflow-compiler.mjs:1184-1229). The options bag passes through whole (layoutFeedback included).
    public static WorkflowCompileResult CompileWorkflowWithFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        var result = CompileWithLayoutFeedback(ctx, options);
        // Keep successful output and authored geometry exactly as before.
        var profile = !string.IsNullOrEmpty(options.QualityProfile) ? options.QualityProfile : workflow.Meta.Str("quality_profile");
        if (result.Ok || workflow.SchemaVersion != 2 || profile != "showcase" || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow))
            return AcceptInwardGapOrRestore(ctx, result, options);

        WorkflowDoc? repairWorkflow = null;
        var widthOverrides = new JsMap<string, double>();
        double minimumTick = 60;
        // Each of the 6.1..8.0 minimum-font ticks can trigger at most one batch.
        // Widths are fixed throughout a route/rank solver epoch; every new epoch
        // starts with empty geometry feedback and measures its own final canvas.
        // Only a complete measured receipt carries nodes; early diagnostic-only
        // failures must never start sizing feedback.
        while (!result.Ok && result.Receipt.Str("contract") == "readable-v2" && result.Receipt["nodes"] is JsonArray receiptNodes)
        {
            var errors = result.Diagnostics.Where(diagnostic => diagnostic.Severity != Severity.Warning).ToList();
            if (errors.Count == 0 || errors.Any(diagnostic => diagnostic.Code != "workflow/sublabel-readability")) break;
            var minimum = Js.MaxOf(errors.Select(diagnostic => diagnostic.Evidence.Num("requiredFontPx") ?? double.NaN), double.NegativeInfinity);
            var maximum = errors.Select(diagnostic => diagnostic.Evidence.Num("maximumSlotFontPx") ?? double.NaN).Aggregate(double.PositiveInfinity, Math.Min);
            if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum) break;
            var tick = Js.Round(minimum * 10);
            if (tick <= minimumTick || tick > 80) break;
            minimumTick = tick;

            var measuredWidths = new JsMap<string, double>();
            foreach (var measured in receiptNodes.OfType<JsonObject>()) measuredWidths.Set(IdKey(measured["id"]), measured.Num("width") ?? double.NaN);
            var changed = false;
            foreach (var node in workflow.Nodes)
            {
                if (node.Num("width") is { } authored && double.IsFinite(authored) || !node["sublabel"].Truthy()) continue;
                var currentWidth = measuredWidths.Has(IdKey(node["id"])) ? measuredWidths.Get(IdKey(node["id"])) : double.NaN;
                var needed = TextFit.MinimumNodeTextWidth(node.Str("sublabel"), minimum);
                if (needed <= TextFit.AvailableNodeTextWidth(currentWidth)) continue;
                var padding = currentWidth - TextFit.AvailableNodeTextWidth(currentWidth);
                var width = Math.Min(200, Math.Ceiling((needed + padding) / 4) * 4);
                if (width <= currentWidth) continue;
                widthOverrides.Set(IdKey(node["id"]), width);
                changed = true;
            }
            if (!changed) break;
            repairWorkflow ??= WorkflowPlacementRepair.CloneWorkflowForRepair(ctx, workflow);
            result = CompileWithLayoutFeedback(ctx, options with { Workflow = repairWorkflow, WidthOverrides = widthOverrides });
        }
        return AcceptInwardGapOrRestore(ctx, result, options);
    }
}
