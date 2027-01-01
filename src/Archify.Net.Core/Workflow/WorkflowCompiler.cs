using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// compileWorkflow's result. `Receipt` carries every receipt key but `diagnostics`
// (a C# Diagnostic has no JSON form); `Diagnostics` is that key. The repair layer edits those diagnostics in place, as upstream's
// wrappers edit the array the receipt shares. The init properties are repair plumbing that never reaches a receipt.
internal sealed record WorkflowCompileResult(bool Ok, string? Svg, JsonObject Receipt, string? Error, IReadOnlyList<Diagnostic> Diagnostics)
{
    public Func<WorkflowRepairGeometry?>? MeasureRepairGeometry { get; init; }
    public bool ExpectsVisibleLegend { get; init; }
    public WorkflowRepairGeometry? RepairGeometry { get; init; }
    // The problems left by a label edit whose own label is clear; null when it still collides or validation never finished.
    public IReadOnlyList<string>? LabelRepairProblems { get; init; }
    // The measured cards behind a workflow/node-overlap failure.
    public JsMap<string, Box>? MeasuredNodes { get; init; }
    // The cards whose title takes two lines: the chooser charges for the avoidable ones.
    public int SplitTitles { get; init; }
    // The edge index of each label in the receipt (upstream: a hidden symbol on the label), for layout report v2.
    public int[] LabelEdges { get; init; } = [];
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

// The solver starts a plan of the chooser may still make. A trial owns its counter: every attempt below it takes one, and a copy starts a new trial.
internal sealed class TrialBudget(int remaining)
{
    public int Remaining { get; set; } = remaining;
    public TrialBudget Copy() => new(Remaining);
}

// The budget ran out. Not a verdict on the document.
internal sealed class TrialLimit : Exception;

// compileWorkflowInternal's options bag plus the per-top-level-compile width table (R8). The retries forward it whole
// (`{ ...options, … }` is a `with` copy); FixResults is the one cache of a top-level compileWorkflow call. LabelRepairIndex is the
// relationship whose label edit the compile probes.
internal sealed record WorkflowCompileOptions(WorkflowDoc Workflow, string? QualityProfile, JsonObject? SourceEvidence, WorkflowWidths Widths,
    bool DiscoverFixes = true, WorkflowFeedback? LayoutFeedback = null, JsMap<string, double>? WidthOverrides = null,
    WorkflowSvgVerifier? VerifyRenderedSvg = null, JsMap<string, WorkflowRepairGeometry?>? FixResults = null,
    WorkflowBaselineRouting? BaselineRouting = null, int? LabelRepairIndex = null, bool VerifyingRepair = false,
    TrialBudget? TrialBudget = null, bool TwoDimensional = false, bool NativeOnly = false);

// workflow-compiler.mjs: the public entry, the repair wrappers and the feedback wrappers around compileWorkflowInternal.

internal static class WorkflowCompiler
{
    internal const int MaxFixProbes = 8;
    internal const int MaxEndpointFixProbes = 6;
    internal const int MaxEndpointSuggestions = 3;
    const double MaxPinnedLabelRouteDistance = 20;

    // compileWorkflow. The success-path recordDiagnostic of group-caption-obscured runs inside the
    // renderer's isolated scope and is discarded (WorkflowRenderer records the receipt's warnings).
    public static WorkflowCompileResult Compile(RenderContext ctx, WorkflowDoc workflow, string? qualityProfile, JsonObject? sourceEvidence,
        WorkflowSvgVerifier? verifyRenderedSvg = null, bool nativeOnly = false)
    {
        var options = new WorkflowCompileOptions(workflow, qualityProfile, sourceEvidence, new WorkflowWidths(),
            VerifyRenderedSvg: verifyRenderedSvg, FixResults: new(), NativeOnly: nativeOnly);
        var result = AddVerifiedPlacementRepair(ctx, AddVerifiedCrossingRepair(ctx, CompileWorkflowWithFeedback(ctx, options), options), options);
        AddVerifiedWorkflowPresentationRepair(ctx, result, options);
        return result;
    }

    // compileWorkflow({ twoDimensional: true, layoutFeedback }): one plan of the chooser, without repairs.
    public static WorkflowCompileResult CompilePlan(RenderContext ctx, WorkflowDoc workflow, string? qualityProfile, JsonObject? sourceEvidence,
        WorkflowSvgVerifier verifyRenderedSvg, WorkflowFeedback feedback)
    {
        var trial = new WorkflowCompileOptions(workflow, qualityProfile, sourceEvidence, new WorkflowWidths(), DiscoverFixes: false,
            LayoutFeedback: feedback, VerifyRenderedSvg: verifyRenderedSvg, FixResults: new(), TwoDimensional: true);
        if (feedback.Rescue || feedback.Wrap is not (null or 0) || feedback.Channels || feedback.Grid is not null) return CompileFolded(ctx, trial);
        // Bound native re-solves by the number of node/edge comparisons
        // per epoch. An exhausted trial is not a verdict on the document.
        var remaining = Math.Max(1, 1024 / (Math.Max(1, workflow.Nodes.Count) * Math.Max(1, workflow.Edges.Count)));
        try
        {
            return CompileWorkflowWithFeedback(ctx, trial with { TrialBudget = new(remaining) });
        }
        catch (TrialLimit)
        {
            return CompilerFailure("readable-v2", [new("workflow/solver-budget-exhausted", Severity.Error, "Native routing reached its independent feedback limit.",
                [], new JsonObject { ["attempts"] = remaining }, [], null)]);
        }
    }


    internal static WorkflowRepairGeometry? VerifiedCandidateGeometry(WorkflowCompileResult candidate, Func<string, bool>? verifyRenderedSvg)
    {
        if (!candidate.Ok || (verifyRenderedSvg is not null && !verifyRenderedSvg(candidate.Svg!))) return null;
        return candidate.MeasureRepairGeometry!();
    }



    internal static bool PreservesRepairGeometry(WorkflowRepairGeometry? candidate, Func<WorkflowRepairGeometry?>? measureBaseline, int? movedLabelIndex = null)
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
            // The pin being replaced may need to move away from its own route
            // to clear the node. Keep proximity checks for every unchanged pin.
            if (index == movedLabelIndex) continue;
            if (before.Distance > MaxPinnedLabelRouteDistance) continue;
            if (after.Distance > Math.Max(16, before.Distance + 2)
                || RouteCrossings.HasNewPinnedLabelCompetitor(index, new PinnedLabelScene<int>(before.Rect, before.Distance, baseline!.Paths),
                    new PinnedLabelScene<int>(after.Rect, after.Distance, candidate.Paths))) return false;
        }
        return true;
    }

    static bool VerifiesWorkflowRepair(RenderContext ctx, WorkflowDoc candidate, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        var verified = ctx.Diagnostics.WithRecordingSuppressed(() => CompileWorkflowWithFeedback(ctx,
            options with { Workflow = candidate, DiscoverFixes = false, VerifyingRepair = true }));
        var geometry = VerifiedCandidateGeometry(verified, options.VerifyRenderedSvg is not { } verify ? null
            : svg => verify(svg, complete: true, diagram: candidate.ToJson()));
        return PreservesRepairGeometry(geometry, result.MeasureRepairGeometry);
    }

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
            if (!VerifiesWorkflowRepair(ctx, candidate, result, options)) continue;
            List<RepairChange> changes = [.. removals.Select(removal => RepairChange.Remove($"/edges/{removal.Index}/{removal.Field}"))];
            var fix = $"if these endpoint sides and route presets are optional, remove {string.Join(", ", changes.Select(change => change.Path))} together; this complete workflow passes compilation with those edits (browser verification still required)";
            diagnostic.Evidence["verifiedRepair"] = new JsonObject { ["scope"] = "complete-workflow-compile", ["changes"] = RepairChange.ToJson(changes) };
            diagnostic.SupportedFixes.Insert(0, fix);
            return result;
        }
        return result;
    }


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
        if (options.VerifyRenderedSvg is not null)
        {
            // Lazy: a later proposal is built only after the one before it failed its compile.
            var candidates = nodeOverlap
                ? WorkflowPlacementRepair.ProposeNodeOverlapRepairs(ctx, workflow, errors, result.MeasuredNodes)
                : WorkflowPlacementRepair.ProposeStackExitRepairs(ctx, workflow, errors);
            var triedStackRepair = false;
            foreach (var proposal in candidates)
            {
                if (proposal.Changes.Count == 0) continue;
                if (routeConflict) triedStackRepair = true;
                if (!VerifiesWorkflowRepair(ctx, proposal.Proposed, result, options)) continue;
                if (nodeOverlap)
                {
                    ReferenceRepair.AddVerifiedSceneRepair(workflow.ToJson(), errors, "optional-node-placement", proposal.Changes,
                        proposal.Condition ?? "If the authored row offsets are flexible, ");
                }
                else
                {
                    errors[0].Evidence["verifiedRepair"] = new JsonObject
                    {
                        ["scope"] = "complete-workflow-compile", ["kind"] = proposal.Kind, ["changes"] = RepairChange.ToJson(proposal.Changes),
                    };
                    errors[0].SupportedFixes.Insert(0, $"{proposal.Instruction} All branches are preserved. Rerun finalize and review the result.");
                }
                return result;
            }
            // A failed stack search must not fall back to repositioning the entire workflow.
            if (triedStackRepair) return result;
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
            if (!VerifiesWorkflowRepair(ctx, proposal.Proposed!, result, options)) continue;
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
        if (invariant == "edge-label node clearance" && EffectiveCaption(edge) is { Length: > 0 }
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

    const string ArrowCollision = "composition/arrowhead-collision";
    static readonly string[] RouteOrderCodes = ["composition/ambiguous-corridor", "composition/proper-crossing", ArrowCollision];
    const int MaxRouteOrderRetries = 3;
    const int MaxParallelTracks = 4;

    // Automatic routes are planned in canonical order, each against those already
    // placed, so an earlier edge can take the only clear corridor of a later one
    // (a long cross-lane branch dropping between two same-lane neighbours). When
    // two automatic edges share a corridor, cross or crowd an arrow, plan the later edge first
    // and keep the retry only if it removes errors. The document stays unchanged.
    static int ErrorCount(WorkflowCompileResult result) => result.Ok ? 0 : result.Diagnostics.Count(diagnostic => diagnostic.Severity != Severity.Warning);

    // Routing cannot change column order or phase membership. Leave those
    // errors in the result, but don't let them prevent automatic route retries.
    static List<Diagnostic> LayoutErrors(WorkflowCompileResult result) => [.. result.Diagnostics.Where(diagnostic =>
        diagnostic.Severity != Severity.Warning && diagnostic.Code is not ("workflow/main-path-backward-step" or "workflow/phase-overlap"))];

    static bool RoutesResolved(WorkflowCompileResult result) => result.Ok || (result.Receipt["edges"] is JsonArray && LayoutErrors(result).Count == 0);

    static double? IntegerAt(JsonNode? value) => value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && IsInteger(v.D()) ? v.D() : null;


    static double? RouteOrderRetryIndex(WorkflowCompileResult result, WorkflowFeedback layoutFeedback, WorkflowDoc workflow)
    {
        var conflicts = result.Ok ? result.Diagnostics : LayoutErrors(result);
        if (conflicts.Count == 0 || !conflicts.All(diagnostic => RouteOrderCodes.Contains(diagnostic.Code))) return null;
        static List<double> RelationshipIndexes(Diagnostic diagnostic) =>
            [.. new[] { IntegerAt(diagnostic.Subject["index"]), IntegerAt(diagnostic.Evidence["otherRelationship"]?["index"]) }.OfType<double>()];
        // Standard quality can accept a merged corridor with a warning.
        // Reserve the longest bypass first, independent of diagnostic order.
        List<Diagnostic> merged = result.Ok ? [.. conflicts.Where(diagnostic => diagnostic.Code == "composition/ambiguous-corridor")] : [];
        // For a short contact at a port, give the later arrival the same
        // retry it would receive in Showcase, not the longest bypass.
        if (merged.Count > 0 && merged.All(diagnostic => diagnostic.Evidence.Num("overlapLengthPx") >= 8))
        {
            var centers = new JsMap<string, double>();
            foreach (var node in (JsonArray)result.Receipt["nodes"]!) centers.Set(IdKey(node!["id"]), J.Coord(node["y"]) + J.Coord(node["height"]) / 2);
            double Span(double index) => Math.Abs(centers.Get(IdKey(workflow.Edges[(int)index]["from"])) - centers.Get(IdKey(workflow.Edges[(int)index]["to"])));
            var longest = merged.SelectMany(RelationshipIndexes).ToList();
            Js.Sort(longest, (a, b) => Span(b) - Span(a) is var spans and not 0 ? spans : CompareWorkflowEdges(workflow.Edges[(int)a], workflow.Edges[(int)b]));
            return longest.Count > 0 ? longest[0] : null;
        }
        var tried = new JsSet<double>();
        foreach (var index in layoutFeedback.RouteFirst ?? []) tried.Add(index);
        foreach (var diagnostic in conflicts)
        {
            var indexes = RelationshipIndexes(diagnostic);
            if (indexes.Count != 2) continue;
            if (diagnostic.Code == ArrowCollision && indexes.All(index => WorkflowCompilation.HasAuthoredRouteAssertions(workflow.Edges[(int)index]))) continue;
            // Diagnostic indexes identify the authored array, not routing priority.
            Js.Sort(indexes, (a, b) => CompareWorkflowEdges(workflow.Edges[(int)a], workflow.Edges[(int)b]));
            var later = indexes[^1];
            if (!tried.Has(later)) return later;
        }
        return null;
    }

    static List<(string From, string To, List<Pt> Points)> ReceiptEdges(WorkflowCompileResult result) =>
        [.. ((JsonArray)result.Receipt["edges"]!).Select(edge => (IdKey(edge!["from"]), IdKey(edge["to"]),
            ((JsonArray)edge["points"]!).Select(point => new Pt(J.Coord(point![0]), J.Coord(point[1]))).ToList()))];

    static WorkflowFeedback Feedback(WorkflowCompileOptions options) => options.LayoutFeedback ?? WorkflowFeedback.None;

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
            return width > measuredWidth && width <= WorkflowCards.MaximumAutomaticNodeWidth;
        });
    }


    static WorkflowCompileResult CompileWithRouteOrderFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        var layoutFeedback = Feedback(options);
        var trackProbe = new WorkflowTrackProbe();
        var first = WorkflowCompilation.CompileWorkflowInternal(ctx, layoutFeedback.CardGrid
            ? options with { LayoutFeedback = layoutFeedback with { TrackProbe = trackProbe } } : options);
        if (workflow.SchemaVersion != 2 || layoutFeedback.NestStackExits || layoutFeedback.ParallelTracks is not null) return first;
        var fixedGeometry = WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow);
        if (first.Ok)
        {
            // A drop can leave a later route hugging it or detouring through
            // an exception lane. Give the trapped edge first pick once.
            if (layoutFeedback.CardGrid && (RouteOrderRetryIndex(first, layoutFeedback, workflow) ?? trackProbe.Index) is { } crowded
                && layoutFeedback.RouteFirst is not { Count: > 0 } && options.TrialBudget is not { Remaining: <= 0 })
            {
                var retry = new WorkflowTrackProbe();
                var candidate = ctx.Diagnostics.WithIsolatedRecording(() => CompileFolded(ctx, options with
                {
                    LayoutFeedback = layoutFeedback with { TrackProbe = retry, RouteFirst = [crowded] },
                }));
                if (retry.Index is null && VerifiedWorkflowPlan(candidate, options)
                    && (first.Diagnostics.Any(diagnostic => diagnostic.Code == "composition/ambiguous-corridor")
                        || WorkflowReturnFan.ShorterWorkflowPlan(ReceiptEdges(first).Select(edge => edge.Points),
                            ReceiptEdges(candidate).Select(edge => edge.Points), separateTracks: true))
                    && CanvasSize(candidate, 0) <= CanvasSize(first, 0) && CanvasSize(candidate, 1) <= CanvasSize(first, 1)) return candidate;
            }
            // A valid path with six or more bends can be trapped behind two returns.
            // Do not replan ordinary scenes or disturb explicit geometry.
            if (Profile(options) != "showcase" || fixedGeometry) return first;
            var detours = ReceiptEdges(first).Where(edge => edge.Points.Count >= 8).Select(edge => (edge.From, edge.To)).ToList();
            if (detours.Count == 0) return first;
            return ctx.Diagnostics.WithRecordingSuppressed(() => TryReturnFans(ctx, options, detours, first)) ?? first;
        }
        // A relative drop preset leaves endpoint positions to the renderer. When
        // ordinary routing fails, test the other ordering at most four times.
        // Keep the measured result with any independent errors still attached.
        var errors = LayoutErrors(first);
        if (errors.Count > 0 && errors.All(diagnostic => RouteOrderCodes.Contains(diagnostic.Code)
                || diagnostic.Code is "workflow/explicit-pin-conflict" or "workflow/route-preset-conflict") && !fixedGeometry)
        {
            var forks = workflow.Nodes.Where(node =>
            {
                var outgoing = workflow.Edges.Where(edge => StrictEquals(edge["from"], node["id"])).ToList();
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
                        DiscoverFixes = false, LayoutFeedback = layoutFeedback with { ReverseSourcePorts = node["id"] },
                    });
                    if (RoutesResolved(candidate)) return candidate;
                }
                catch (WorkflowLayoutFeedback)
                {
                }
            }
        }
        // Reordering alone cannot undo straight paths reserved before the retry.
        // Try at most two implicated return pairs with their shared slots assigned
        // together. Incomplete geometry must keep the original diagnostics.
        if (!fixedGeometry && errors.Count > 0 && errors.All(diagnostic => RouteOrderCodes.Contains(diagnostic.Code)
                || diagnostic.Code == "composition/reversed-entry-overlap"
                || (diagnostic.Code == "workflow/solver-budget-exhausted" && diagnostic.Subject["from"].Truthy())))
        {
            var affected = errors.SelectMany(diagnostic => new[] { diagnostic.Subject, diagnostic.Evidence["otherRelationship"] as JsonObject })
                .OfType<JsonObject>().Select(relation => (IdKey(relation["from"]), IdKey(relation["to"]))).ToList();
            if (TryReturnFans(ctx, options, affected) is { } candidate) return candidate;
        }
        // One retry can separate two arrivals on the same face. Reserve the
        // remaining route-order search for the compact plan.
        var retries = options.VerifyingRepair || layoutFeedback.CardProbe is { Used: true } ? 1 : MaxRouteOrderRetries;
        var best = first;
        var current = first;
        for (var retry = 0; retry < retries && ErrorCount(best) > 0; retry++)
        {
            if (RouteOrderRetryIndex(current, layoutFeedback, workflow) is not { } index) break;
            layoutFeedback = layoutFeedback with { FanInLabelClearance = true, RouteFirst = [.. layoutFeedback.RouteFirst ?? [], index] };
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
        // If strict exception-outline shifts or local-drop preferences left
        // unresolved crossings or overlaps, retry once without those soft biases
        // while keeping all overlap, crossing and border-run checks enforced.
        if (ErrorCount(best) == 0 || !workflow.Auto || Feedback(options) is { RelaxExceptionOutline: true } or { RelaxLaneEscape: true }) return best;
        // Without an exception frame, relaxing its outline repeats the same solve.
        var hasOutline = workflow.Lanes.Any(lane => lane.Str("variant") == "exception");
        foreach (var relaxLaneEscape in hasOutline ? (bool[])[false, true] : [true])
        {
            if (options.TrialBudget is { Remaining: <= 0 }) break;
            try
            {
                var relaxed = ctx.Diagnostics.WithIsolatedRecording(() => CompileWithRouteOrderFeedback(ctx, options with
                {
                    TrialBudget = options.TrialBudget is { } budget ? new(Math.Min(budget.Remaining, 6)) : null,
                    LayoutFeedback = Feedback(options) with { RelaxExceptionOutline = true, RelaxLaneEscape = relaxLaneEscape },
                }));
                if (ErrorCount(relaxed) < ErrorCount(best)) best = relaxed;
                if (ErrorCount(best) == 0) break;
            }
            catch (Exception error) when (error is WorkflowLayoutFeedback or TrialLimit)
            {
            }
        }
        return best;
    }

    static double CanvasSize(WorkflowCompileResult result, int axis) => J.Coord(result.Receipt["viewBox"]![axis]);

    static WorkflowCompileResult? TryReturnFans(RenderContext ctx, WorkflowCompileOptions options, IEnumerable<(string From, string To)> affected,
        WorkflowCompileResult? original = null)
    {
        var widthOverrides = options.WidthOverrides ?? options.LayoutFeedback?.CardProbe?.Widths;
        foreach (var fan in WorkflowReturnFan.ReturnFans(options.Workflow, affected))
        {
            try
            {
                var sizing = WorkflowReturnFan.SizeReturnFan(ctx, options.Workflow, widthOverrides, fan);
                WorkflowCompileResult Route(IReadOnlyList<double> routeFirst) => WorkflowCompilation.CompileWorkflowInternal(ctx, options with
                {
                    Workflow = sizing.Workflow ?? options.Workflow, WidthOverrides = sizing.WidthOverrides, DiscoverFixes = false,
                    LayoutFeedback = Feedback(options) with { ReturnFan = fan, RouteFirst = routeFirst },
                });
                double[] order = [fan.NearIndex, fan.FarIndex];
                var candidate = Route(order);
                if (original is not null)
                {
                    if (candidate.Ok && WorkflowReturnFan.ShorterWorkflowPlan(ReceiptEdges(original).Select(edge => edge.Points),
                        ReceiptEdges(candidate).Select(edge => edge.Points))) return candidate;
                    continue;
                }
                if (RoutesResolved(candidate) || CanRepairAutomaticSublabels(candidate, options)) return candidate;
                if (WorkflowReturnFan.BlockedReturnBranch(options.Workflow, fan, candidate.Diagnostics) is { } branch)
                {
                    var retry = Route([.. order, branch]);
                    if (RoutesResolved(retry) || CanRepairAutomaticSublabels(retry, options)) return retry;
                }
            }
            catch (WorkflowLayoutFeedback)
            {
            }
        }
        return null;
    }

    // Seeded from options.layoutFeedback, so keepLaneTitleShift survives.
    static WorkflowCompileResult CompileWithLayoutFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var layoutFeedback = options.LayoutFeedback ?? WorkflowFeedback.None;
        for (var attempt = 0; attempt <= MaxReadableLayoutFeedbackRounds; attempt++)
        {
            try
            {
                return CompileWithRouteOrderFeedback(ctx, options with { LayoutFeedback = layoutFeedback });
            }
            catch (WorkflowLayoutFeedback error)
            {
                var request = error.Request;
                WorkflowFeedback? nextFeedback = null;
                var name = request["edge"].Truthy() ? Js.PrimitiveString(request["edge"]) : $"{Tpl(request, "from")}->{Tpl(request, "to")}";
                var minimum = request.Num("minimum");
                if (error.Kind == "rank-gap-minimum" && IntegerAt(request["fromCol"]) is { } fromCol && IntegerAt(request["toCol"]) is { } toCol
                    && minimum is { } rankMinimum && double.IsFinite(rankMinimum))
                {
                    var key = $"{Js.Num(fromCol)}:{Js.Num(toCol)}";
                    var minimums = layoutFeedback.RankGapMinimums ?? new();
                    var current = minimums.Has(key) ? minimums.Get(key) : double.NegativeInfinity;
                    if (rankMinimum > current + 0.0001)
                    {
                        nextFeedback = layoutFeedback with
                        {
                            RankGapMinimums = minimums.With(key, rankMinimum),
                            RankGapContributors = (layoutFeedback.RankGapContributors ?? new())
                                .With(key, [$"rank {Js.Num(fromCol)}→{Js.Num(toCol)} route clearance", $"edge {name} route"]),
                        };
                    }
                }
                else if (error.Kind == "lane-gap-minimum" && minimum is { } laneMinimum && double.IsFinite(laneMinimum)
                    && laneMinimum > (layoutFeedback.LaneGapMin ?? double.NegativeInfinity) + 0.0001)
                {
                    nextFeedback = layoutFeedback with { LaneGapMin = laneMinimum, LaneGapContributors = [$"edge {name} lane-gap route clearance"] };
                }
                if (nextFeedback is null || attempt == MaxReadableLayoutFeedbackRounds) return FeedbackFailure(request);
                layoutFeedback = nextFeedback;
            }
        }
        throw new InvalidOperationException("unreachable readable-v2 layout feedback state");
    }

    static WorkflowCompileResult AcceptInwardGapOrRestore(RenderContext ctx, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        // An inward gap skips lane-title clearance. Keep that narrow plan only when
        // its compile passes. One retry puts the clearance back and is used only
        // when the restored document passes, so a label or a neighboring route that
        // needed the old columns gets them back.
        if (result.Ok || !DocumentExemptsInwardGap(options.Workflow, options.LayoutFeedback)) return result;
        var restored = CompileWithAutomaticSizing(ctx, options with { LayoutFeedback = Feedback(options) with { KeepLaneTitleShift = true } });
        return restored.Ok ? restored : result;
    }

    // For adjacent outcomes, look for an exit to the left one both inside and
    // below the right one's incoming span. The lower exit can pass through the
    // next column gap and return underneath. Indexes survive text-sizing clones.
    static StackExitPassage? FindStackExitPassage(WorkflowDoc workflow, SingleColumnChainResult chain)
    {
        var stages = new JsMap<string, int>();
        for (var i = 0; i < chain.Nodes.Count; i++) stages.Set(IdKey(chain.Nodes[i]["id"]), i);
        var row = workflow.Nodes.Where(node => !stages.Has(IdKey(node["id"]))).ToList();
        Js.Sort(row, (a, b) => Col(a) - Col(b));
        if (!StrictEquals(chain.Nodes[0]["lane"], workflow.Lanes[0]["id"]) || row.Any(node => !StrictEquals(node["lane"], row[0]["lane"]))) return null;
        var arrivals = new JsMap<string, List<int>>();
        foreach (var node in row) arrivals.Set(IdKey(node["id"]), []);
        for (var index = 0; index < workflow.Edges.Count; index++) arrivals.Get(IdKey(workflow.Edges[index]["to"]))?.Add(index);
        double Stage(int index) => stages.Has(IdKey(workflow.Edges[index]["from"])) ? stages.Get(IdKey(workflow.Edges[index]["from"])) : double.NaN;
        foreach (var group in arrivals.Values) Js.Sort(group, (a, b) => Stage(b) - Stage(a));
        for (var i = 1; i < row.Count - 1; i++)
        {
            var left = arrivals.Get(IdKey(row[i - 1]["id"]))!;
            var fan = arrivals.Get(IdKey(row[i]["id"]))!;
            if (left.Count < 2 || fan.Count < 2 || Stage(left[0]) <= Stage(fan[0])) continue;
            var outer = left.Skip(1).Where(index => Stage(index) > Stage(fan[^1]) && Stage(index) < Stage(fan[0])).ToList();
            if (outer.Count > 0) return new(left[0], fan, outer, IdKey(row[i]["id"]), IdKey(row[i + 1]["id"]));
        }
        return null;
    }

    static WorkflowCompileResult CompileFolded(RenderContext ctx, WorkflowCompileOptions options)
    {
        try
        {
            return WorkflowCompilation.CompileWorkflowInternal(ctx, options);
        }
        catch (WorkflowLayoutFeedback error)
        {
            return FeedbackFailure(error.Request);
        }
    }

    static bool VerifiedWorkflowPlan(WorkflowCompileResult result, WorkflowCompileOptions options) =>
        result.Ok && result.Diagnostics.Count == 0 && (options.VerifyRenderedSvg is not { } verify || verify(result.Svg!, complete: true));

    static bool ExceedsReaderWidth(Diagnostic diagnostic) => diagnostic.Code == "workflow/sublabel-readability"
        && diagnostic.Evidence.Num("canvasWidthPx") > diagnostic.Evidence.Num("maximumCanvasWidthPx");

    // Automatic measurements may only replace a layout without authored coordinates, widths or line controls.
    internal static bool UnpinnedWorkflowEdges(IEnumerable<JsonObject> edges) => edges.All(edge => !WorkflowCompilation.HasAuthoredRouteAssertions(edge)
        && !Geometry.HasAuthoredLabelPlacement(edge) && !edge.ContainsKey("width") && !edge.ContainsKey("bias"));

    // Authored columns describe rank order. Absolute positions, card dimensions
    // and edge controls cannot be carried over to a new channel layout.
    internal static bool CanFoldWorkflow(WorkflowDoc workflow)
    {
        if (workflow.SchemaVersion != 2 || workflow.Nodes.Any(node => node.ContainsKey("width") || node.ContainsKey("height") || node.ContainsKey("yOffset"))) return false;
        var ids = workflow.Nodes.Select(node => IdKey(node["id"])).ToHashSet(StringComparer.Ordinal);
        if (!workflow.Edges.All(edge => ids.Contains(IdKey(edge["from"])) && ids.Contains(IdKey(edge["to"])))) return false;
        // Semantic placement discards legacy geometry before routing.
        return workflow.Auto ? workflow.Nodes.All(node => workflow.Lanes.Any(lane => StrictEquals(lane["id"], node["lane"]))) : (UnpinnedWorkflowEdges(workflow.Edges) && !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow));
    }

    // Standalone callers have no plan chooser. Alternating bands can reverse
    // a forward path even when an exit is the only card in another lane.
    static WorkflowCompileResult? FoldWideRun(RenderContext ctx, WorkflowCompileResult result, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        if (options.TwoDimensional || options.NativeOnly || workflow.Groups is { Count: > 0 } || workflow.Meta["viewBox"].Truthy()
            || (result.Ok ? CanvasSize(result, 0) <= WorkflowCards.SublabelCanvasLimit : !result.Diagnostics.All(ExceedsReaderWidth))
            || workflow.Edges.Count == 0 || !CanFoldWorkflow(workflow) || workflow.Edges.Any(edge => StrictEquals(edge["from"], edge["to"]))) return null;
        WorkflowCompileResult? TryGrid(string grid)
        {
            var folded = CompileFolded(ctx, options with
            {
                DiscoverFixes = false, TwoDimensional = true,
                LayoutFeedback = new() { Grid = grid, BalanceMargins = true, ExitColumns = grid == "bands" ? LaneGrids.AlignedExitColumns(ctx, workflow) : null },
            });
            return folded.Ok && CanvasSize(folded, 0) <= WorkflowCards.SublabelCanvasLimit
                && WorkflowOrder.Measure(folded.Svg!, workflow, folded.Receipt).Failure is null
                && VerifiedWorkflowPlan(folded, options) ? folded : null;
        }
        if (workflow.Phases is { Count: > 0 }) return TryGrid("phases");
        var spine = workflow.Lanes.Count > 1 && workflow.MainPath is { Count: > 1 };
        if (spine && workflow.MainPath!.Count == workflow.Nodes.Count) return TryGrid("columns");
        var bands = TryGrid("bands");
        return bands is not null || !spine || workflow.Lanes.Count > 5 ? bands : TryGrid("columns");
    }

    // A clear return for one branch is useful only if neither handoff has
    // to go around the other. Allow a single track above the source card.
    static bool LocalHandoffs(WorkflowCompileResult result, JsMap<string, IReadOnlyList<string>>? handoffs)
    {
        if (handoffs is null) return true;
        var cards = new JsMap<string, Rect>();
        foreach (var node in (JsonArray)result.Receipt["nodes"]!)
            cards.Set(IdKey(node!["id"]), new(J.Coord(node["x"]), J.Coord(node["y"]), J.Coord(node["width"]), J.Coord(node["height"])));
        return ReceiptEdges(result).All(edge =>
        {
            if (handoffs.Get(edge.From)?.Contains(edge.To) != true) return true;
            Rect a = cards.Get(edge.From)!, b = cards.Get(edge.To)!;
            return edge.Points.All(point => point.X >= Math.Min(a.X, b.X) && point.X <= Math.Max(a.X + a.Width, b.X + b.Width)
                && point.Y >= a.Y - HardRouteRhythm.Interior && point.Y <= b.Y + b.Height);
        });
    }

    // Give the regular grid an independent routing budget. Only a fully
    // checked, warning-free plan can replace compact measurements.
    public static WorkflowCompileResult CompileWorkflowWithFeedback(RenderContext ctx, WorkflowCompileOptions options) =>
        (options.Workflow.Auto ? ctx.Diagnostics.WithIsolatedRecording(() => TryCardGrid(ctx, options)) : null) ?? CompileRanked(ctx, options);

    static WorkflowCompileResult? TryCardGrid(RenderContext ctx, WorkflowCompileOptions options)
    {
        var (workflow, feedback) = (options.Workflow, Feedback(options));
        var trial = options with
        {
            DiscoverFixes = false, TwoDimensional = true, TrialBudget = options.TrialBudget?.Copy(), LayoutFeedback = feedback with { CardGrid = true },
        };
        WorkflowFeedback gridFeedback = trial.LayoutFeedback!;
        try
        {
            // A forward join can occupy a shortcut or shared recovery's only
            // corridor. Keep the ordinary grid available until verification.
            var joinProbe = new WorkflowJoinProbe();
            var probeBudget = trial.TrialBudget?.Copy();
            WorkflowCompileResult? result = null;
            try
            {
                result = CompileRanked(ctx, trial with { TrialBudget = probeBudget, LayoutFeedback = gridFeedback with { JoinProbe = joinProbe } });
            }
            catch (TrialLimit) when (joinProbe.Used)
            {
            }
            if (joinProbe.Used)
            {
                if (result is not null && VerifiedWorkflowPlan(result, options) && LocalHandoffs(result, joinProbe.Handoffs))
                    return FoldWideRun(ctx, result, options) ?? result;
                result = CompileRanked(ctx, trial);
            }
            // Without a special placement this was the ordinary grid.
            else if (probeBudget is not null) trial.TrialBudget!.Remaining = probeBudget.Remaining;
            if (FoldWideRun(ctx, result!, options) is { } folded) return folded;
            if (VerifiedWorkflowPlan(result!, options)) return result;
            // Standard quality can accept a merged corridor or crossing with a warning.
            // Give the original columns one pass, without another feedback loop.
            if (workflow.MainPath is not { Count: > 0 } || workflow.Phases is { Count: > 0 }
                || !result!.Diagnostics.Any(diagnostic => diagnostic.Code is "composition/ambiguous-corridor" or "composition/proper-crossing")) return null;
            if (!feedback.ReverseReadyTies)
            {
                try
                {
                    var alternate = CompileRanked(ctx, trial with
                    {
                        TrialBudget = options.TrialBudget?.Copy(), LayoutFeedback = gridFeedback with { ReverseReadyTies = true },
                    });
                    if (VerifiedWorkflowPlan(alternate, options)) return FoldWideRun(ctx, alternate, options) ?? alternate;
                }
                catch (TrialLimit)
                {
                }
            }
            if (feedback.AlignExceptions && workflow.Lanes.Any(lane => lane.Str("variant") == "exception"))
            {
                var alternate = CompileFolded(ctx, trial with { LayoutFeedback = gridFeedback with { AlignExceptions = false } });
                if (VerifiedWorkflowPlan(alternate, options)) return alternate;
            }
        }
        catch (TrialLimit)
        {
        }
        return null;
    }

    static readonly System.Text.RegularExpressions.Regex NodeLabelFont = new("data-node-label=\"\"[^>]*\\bfont-size=\"([0-9.]+)\"",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // A label can push an exterior shaft far beyond an otherwise compact
    // drawing. Replan the tracks first, then free the margin and lift expensive
    // inline labels into channels only if the measured result exceeds the budget.
    static WorkflowCompileResult? TryColumnTracks(RenderContext ctx, WorkflowCompileResult original, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        if (workflow.SchemaVersion != 2 || workflow.Auto || Profile(options) != "showcase"
            || original.Receipt["nodes"] is null || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)) return null;
        static double Size(WorkflowCompileResult result, int axis) =>
            (result.Receipt["requiredViewBox"] ?? result.Receipt["viewBox"]) is JsonArray box && axis < box.Count ? box[axis]?.D() ?? double.PositiveInfinity : double.PositiveInfinity;
        static bool TooWide(WorkflowCompileResult result) => Size(result, 0) > WorkflowCards.SublabelCanvasLimit;
        if (original.Ok ? !TooWide(original) : !original.Diagnostics.All(diagnostic =>
            RouteOrderCodes.Contains(diagnostic.Code) || ExceedsReaderWidth(diagnostic))) return null;

        WorkflowCompileResult? best = null;
        bool IsBetter(WorkflowCompileResult candidate)
        {
            if (best is null) return true;
            if (TooWide(candidate) != TooWide(best)) return !TooWide(candidate);
            return Size(candidate, 0) != Size(best, 0) ? Size(candidate, 0) < Size(best, 0) : Size(candidate, 1) < Size(best, 1);
        }
        bool MeetsFallbackReadability(WorkflowCompileResult candidate)
        {
            if (!TooWide(candidate) || options.VerifyRenderedSvg is not null) return true;
            var viewBoxWidth = (candidate.Receipt["viewBox"] as JsonArray)?[0]?.D() ?? double.NaN;
            if (!double.IsFinite(viewBoxWidth)) return false;
            if (candidate.Receipt["labels"] is JsonArray { Count: > 0 } || workflow.Nodes.Any(node => node["sublabel"].Truthy())) return false;
            var labelFonts = NodeLabelFont.Matches(candidate.Svg!).Select(match => double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            return DesktopReadability.ProjectedNodeTextPx(labelFonts.Count > 0 ? Js.MinOf(labelFonts) : 11, viewBoxWidth) >= DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX;
        }
        void Consider(WorkflowCompileResult candidate)
        {
            if (!candidate.Ok || (original.Ok && TooWide(candidate)) || !IsBetter(candidate)) return;
            if (!MeetsFallbackReadability(candidate) || !VerifiedWorkflowPlan(candidate, options)) return;
            best = candidate;
        }
        WorkflowCompileResult Retry(Func<WorkflowFeedback, WorkflowFeedback> with) => ctx.Diagnostics.WithIsolatedRecording(() => CompileWithAutomaticSizing(ctx, options with
        {
            DiscoverFixes = false, LayoutFeedback = with(Feedback(options) with { ParallelTracks = MaxParallelTracks, FanInLabelClearance = true }),
        }));
        var first = Retry(feedback => feedback with { CardProbe = new() });
        Consider(first);
        if (TooWide(first) || (!first.Ok && TooWide(original))) Consider(Retry(feedback => feedback with { BalanceMargins = true, CompactLabels = true }));
        return best;
    }

    static WorkflowCompileResult CompileRanked(RenderContext ctx, WorkflowCompileOptions options)
    {
        var diagnostics = new List<Diagnostic>();
        var cardProbe = new WorkflowCardProbe();
        var original = ctx.Diagnostics.WithIsolatedRecording(() => CompileWithOptionalProbe(ctx, options, cardProbe,
            feedback => feedback with { CardProbe = cardProbe }, CompileWithBypassFeedback), diagnostics);
        if (ctx.Diagnostics.WithRecordingSuppressed(() => TryLaneEntries(ctx, original, options)) is { } open) return open;
        if (TryColumnTracks(ctx, original, options) is { } tracks) return tracks;
        var input = options.Workflow;
        // A return spanning several ranks can lose its only corridor to a
        // shorter branch. Give that return first pick before folding the lanes.
        if (!original.Ok && input.Auto && input.Phases is { Count: > 0 }
            && LayoutErrors(original).Find(diagnostic => diagnostic.Code == "composition/ambiguous-corridor") is { } conflict)
        {
            double? index = new[] { IntegerAt(conflict.Subject["index"]), IntegerAt(conflict.Evidence["otherRelationship"]?["index"]) }
                .FirstOrDefault(value => value is { } at && at >= 0 && at < input.Edges.Count && input.Edges[(int)at].Str("role") == "return");
            if (index is { } first)
            {
                var retry = ctx.Diagnostics.WithRecordingSuppressed(() => CompileWithBypassFeedback(ctx,
                    options with { LayoutFeedback = Feedback(options) with { RouteFirst = [first] } }));
                if (retry.Ok) return retry;
            }
        }
        if (!original.Ok && input.Auto && input.MainPath is { Count: > 0 } && input.Phases is not { Count: > 0 } && !Feedback(options).ReverseReadyTies
            && LayoutErrors(original).Any(diagnostic => RouteOrderCodes.Contains(diagnostic.Code)))
        {
            var retryProbe = new WorkflowCardProbe();
            var retry = ctx.Diagnostics.WithRecordingSuppressed(() => CompileWithOptionalProbe(ctx,
                options with { DiscoverFixes = false, LayoutFeedback = Feedback(options) with { ReverseReadyTies = true } },
                retryProbe, feedback => feedback with { CardProbe = retryProbe }, CompileWithBypassFeedback));
            if (retry.Ok) return retry;
        }
        if (!original.Ok && !options.TwoDimensional && !options.NativeOnly && input.Edges.Count > 0 && CanFoldWorkflow(input))
        {
            if (Profile(options) == "showcase" && LayoutErrors(original).Any(diagnostic => diagnostic.Code == "workflow/solver-budget-exhausted"))
                return WorkflowCompilation.CompileWorkflowInternal(ctx, options with { DiscoverFixes = false, LayoutFeedback = new() { Rescue = true } });
            if (input.Groups is not { Count: > 0 } && input.Phases is not { Count: > 0 } && input.Edges.All(edge => !StrictEquals(edge["from"], edge["to"]))
                && LayoutErrors(original).Any(diagnostic => diagnostic.Code is "workflow/solver-budget-exhausted" or "composition/ambiguous-corridor"))
            {
                var resolved = ctx.Diagnostics.WithRecordingSuppressed(() => WorkflowCompilation.CompileWorkflowInternal(ctx,
                    options with { DiscoverFixes = false, LayoutFeedback = new() { Channels = true } }));
                if (resolved.Ok) return resolved;
            }
        }
        foreach (var diagnostic in diagnostics) ctx.Diagnostics.Record(diagnostic);
        return original;
    }

    // A heading can force both directions around the first column. Try one
    // more plan after ordinary feedback, reusing the measured card widths.
    static WorkflowCompileResult? TryLaneEntries(RenderContext ctx, WorkflowCompileResult original, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        if (original.Receipt.Str("contract") != "readable-v2" || Profile(options) != "showcase") return null;
        if (!original.Ok)
        {
            var errors = LayoutErrors(original);
            if (errors.Count == 0 || errors.Any(diagnostic => !RouteOrderCodes.Contains(diagnostic.Code) && diagnostic.Code != "workflow/solver-budget-exhausted")) return null;
        }
        if (WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow) || workflow.Edges.Any(edge =>
            WorkflowCompilation.HasAuthoredRouteAssertions(edge) || Geometry.HasAuthoredLabelPlacement(edge) || edge.ContainsKey("bias"))) return null;
        var routed = original.Ok ? ReceiptEdges(original) : null;
        var entryLanes = BlockedLaneEntries(workflow, routed?.Select(edge => (edge.From, edge.To, edge.Points.Count)),
            original.Ok ? J.Coord(original.Receipt["columns"]![0]) : 0);
        if (entryLanes.Count == 0) return null;
        JsMap<string, double>? widths = null;
        if (original.Ok)
        {
            widths = new();
            foreach (var node in (JsonArray)original.Receipt["nodes"]!) widths.Set(IdKey(node!["id"]), J.Coord(node["width"]));
        }
        WorkflowCompileResult candidate;
        try
        {
            candidate = WorkflowCompilation.CompileWorkflowInternal(ctx, options with
            {
                DiscoverFixes = false, WidthOverrides = widths, LayoutFeedback = Feedback(options) with { EntryLanes = entryLanes, BalanceMargins = true },
            });
        }
        catch (WorkflowLayoutFeedback)
        {
            return null;
        }
        if (!candidate.Ok) return null;
        if (routed is null) return candidate;
        double Size(WorkflowCompileResult result, int axis) => J.Coord(result.Receipt["viewBox"]![axis]);
        if (Size(candidate, 0) > Size(original, 0) * 1.1 || Size(candidate, 1) > Size(original, 1)
            || !WorkflowReturnFan.ShorterWorkflowPlan(routed.Select(edge => edge.Points), ReceiptEdges(candidate).Select(edge => edge.Points), straighten: true)
            || !PreservesRepairGeometry(candidate.MeasureRepairGeometry!(), original.MeasureRepairGeometry)) return null;
        return candidate;
    }

    // Exhaust ordinary routing feedback before restoring the original tracks
    // and rightward recovery for all bottom bypasses.
    static WorkflowCompileResult CompileWithBypassFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var probe = new WorkflowProbe();
        return CompileWithOptionalProbe(ctx, options, probe, feedback => feedback with { BottomBypassProbe = probe }, CompileWithPortFeedback);
    }

    static WorkflowCompileResult CompileWithPortFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var probe = new WorkflowProbe();
        return CompileWithOptionalProbe(ctx, options, probe, feedback => feedback with { PortProbe = probe }, CompileWithStackExitFeedback);
    }

    // A locally clear port or bypass can crowd a later route. Replay once without
    // the probe only if it affected the search and the complete plan failed.
    static WorkflowCompileResult CompileWithOptionalProbe(RenderContext ctx, WorkflowCompileOptions options, WorkflowProbe probe,
        Func<WorkflowFeedback, WorkflowFeedback> withProbe, Func<RenderContext, WorkflowCompileOptions, WorkflowCompileResult> compile)
    {
        var diagnostics = new List<Diagnostic>();
        var first = ctx.Diagnostics.WithIsolatedRecording(() => compile(ctx, options with { LayoutFeedback = withProbe(Feedback(options)) }), diagnostics);
        if (!first.Ok && probe.Used && !options.VerifyingRepair && options.LayoutFeedback?.CardProbe is not { Used: true } && LayoutErrors(first).Count > 0)
        {
            if (probe is WorkflowCardProbe { LabelOffset: not true }) return compile(ctx, options);
            var fallback = ctx.Diagnostics.WithRecordingSuppressed(() => compile(ctx, options with { DiscoverFixes = false }));
            if (RoutesResolved(fallback)) return fallback;
        }
        foreach (var diagnostic in diagnostics) ctx.Diagnostics.Record(diagnostic);
        return first;
    }

    static WorkflowCompileResult CompileWithStackExitFeedback(RenderContext ctx, WorkflowCompileOptions options)
    {
        var first = CompileWithAutomaticSizing(ctx, options);
        var workflow = options.Workflow;
        if (first.Ok || workflow.SchemaVersion != 2) return first;
        var errors = LayoutErrors(first);
        if (errors.Count == 0) return first;
        WorkflowCompileResult Attempt(Func<WorkflowFeedback, WorkflowFeedback> with) => ctx.Diagnostics.WithRecordingSuppressed(() =>
            CompileWithAutomaticSizing(ctx, options with { DiscoverFixes = false, LayoutFeedback = with(Feedback(options)) }));
        // The wider left margin allows bypasses outside a lane. Only spend it
        // when it can cover the measured overflow, then revalidate all the routes
        // and text at the new width. Keep the original failure if a bypass needs it.
        if (errors.All(error => ExceedsReaderWidth(error)
                && error.Evidence.Num("canvasWidthPx") - error.Evidence.Num("maximumCanvasWidthPx") <= SpareLaneMargin)
            && !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow))
        {
            var balanced = Attempt(feedback => feedback with { BalanceMargins = true });
            return balanced.Ok ? balanced : first;
        }
        if (errors.Any(diagnostic => !RouteOrderCodes.Contains(diagnostic.Code))) return first;
        if (SingleColumnChain(workflow) is not { } chain || chain.Exits.Count < 2
            || workflow.Edges.Any(edge => WorkflowCompilation.HasAuthoredRouteAssertions(edge)
                || edge.ContainsKey("labelAt") || edge.ContainsKey("labelSegment") || edge.ContainsKey("bias"))) return first;

        // Short exits can crowd out other arrowheads. Retry in canonical order
        // for those collisions, or nest the exits to separate crossing routes.
        var canonical = errors.Any(diagnostic => diagnostic.Code == ArrowCollision);
        WorkflowFeedback Ordered(WorkflowFeedback feedback) => canonical ? feedback with { CanonicalStackExits = true } : feedback with { NestStackExits = true };
        var candidate = Attempt(Ordered);
        if (RoutesResolved(candidate)) return candidate;
        if (canonical || FindStackExitPassage(workflow, chain) is not { } passage) return first;
        // A direct run leaves room for the horizontal label above each track
        // (10px baseline offset + 10px ascent) and an endpoint's worth of clearance.
        var laneGapMin = (passage.Fan.Count + 1) * HardRouteRhythm.Direct + HardRouteRhythm.Endpoint;
        var alternate = Attempt(feedback => Ordered(feedback) with { Passage = passage, LaneGapMin = laneGapMin });
        return RoutesResolved(alternate) ? alternate : first;
    }

    static WorkflowCompileResult CompileWithAutomaticSizing(RenderContext ctx, WorkflowCompileOptions options)
    {
        var workflow = options.Workflow;
        var result = CompileWithLayoutFeedback(ctx, options);
        // Keep successful output and authored geometry exactly as before.
        if (result.Ok || workflow.SchemaVersion != 2 || Profile(options) != "showcase" || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow))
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
                var width = Math.Min(WorkflowCards.MaximumAutomaticNodeWidth, Math.Ceiling((needed + padding) / 4) * 4);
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
