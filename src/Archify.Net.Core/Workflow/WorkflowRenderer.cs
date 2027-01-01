using System.Text.Json.Nodes;

namespace Archify.Net;

// render-workflow.mjs. The layout report is the compiler's receipt (R5): `--layout-json` prints exactly that.
public sealed class WorkflowRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var compiled = Compile(ctx);
        // render-workflow.mjs:51-55 — a failed compile re-records its diagnostics and throws; a successful one records the
        // receipt's warnings once (decision 7). compileWorkflow's own re-recording of group-caption-obscured
        // (workflow-compiler.mjs:1464-1466) ran inside the isolated scope and is discarded.
        if (!compiled.Ok) throw ctx.Diagnostics.ThrowDiagnosticError(string.IsNullOrEmpty(compiled.Error) ? "Workflow compilation failed." : compiled.Error, compiled.Diagnostics);
        foreach (var diagnostic in compiled.Diagnostics)
        {
            if (diagnostic.Severity == Severity.Warning) ctx.Diagnostics.Record(diagnostic);
        }
        return (compiled.Svg!, ctx.Diagram.Arr("cards"), new LayoutReport(Receipt(compiled)));
    }

    // :32-34 — layout mode prints the receipt whether or not the compile succeeded, and records nothing.
    internal static LayoutOutcome LayoutMode(RenderContext ctx, bool v2)
    {
        var compiled = Compile(ctx);
        return compiled.Ok
            ? new(true, Receipt(compiled, v2), null, ctx.Diagnostics.Recorded)
            : new(false, Receipt(compiled, v2), string.IsNullOrEmpty(compiled.Error) ? "Workflow compilation failed." : compiled.Error, compiled.Diagnostics);
    }

    static WorkflowCompileResult Compile(RenderContext ctx)
    {
        // `process.env.ARCHIFY_QUALITY_PROFILE || workflow.meta?.quality_profile` (R4).
        var qualityProfile = ctx.Options.Quality?.Name() ?? ctx.Meta!.Str("quality_profile");
        // verifyRenderedSvg (:27-34): the candidate page through the artifact checker; `complete` also demands a clean composition.
        static JsonObject Check(RenderContext candidateCtx, string candidateSvg) =>
            ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(candidateCtx, candidateSvg, Utils.RenderCards(candidateCtx.Diagram["cards"] as JsonArray)));
        bool VerifyRenderedSvg(string candidateSvg, bool complete = false, JsonObject? diagram = null)
        {
            var report = Check(diagram is null ? ctx : ctx.ForCandidate(diagram), candidateSvg);
            var composition = report.Obj("composition");
            var metrics = composition.Obj("metrics");
            return report["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var passed) && passed
                && (!complete || (!composition.Arr("issues").AsArrayOrEmpty().Any()
                    && metrics.Num("desktopReadabilityIssues") == 0 && metrics.Num("viewportHeightIssues") == 0));
        }
        try
        {
            var workflow = WorkflowDoc.From(ctx.Diagram);
            var sourceEvidence = ctx.SourceEvidence as JsonObject;
            WorkflowCompileResult Trial(WorkflowFeedback feedback) =>
                WorkflowCompiler.CompilePlan(ctx, workflow, qualityProfile, sourceEvidence, VerifyRenderedSvg, feedback);
            // ponytail: upstream also plans documents without layout.mode when ARCHIFY_AUTOMATIC_REFLOW is set.
            var automatic = workflow.Auto && qualityProfile == "showcase" && WorkflowCompiler.CanFoldWorkflow(workflow);
            var withinBudget = workflow.Nodes.Count <= 40 && workflow.Edges.Count <= 64;
            Func<WorkflowCompileResult>? rescue = automatic && workflow.Edges.Count > 0 ? () => Trial(new() { Rescue = true }) : null;
            // Once the chooser has checked the rail, fallback is only for native
            // routing and its diagnostics. Never rebuild a rejected rail unchecked.
            var compiled = WorkflowChoice.Choose(ctx, workflow, svg => Check(ctx, svg),
                (automatic && withinBudget ? Plans(ctx, workflow) : []).Select(plan => (plan.Strategy, (Func<WorkflowCompileResult>)(() => Trial(plan.Feedback)))),
                () => ctx.Diagnostics.WithIsolatedRecording(() =>
                    WorkflowCompiler.Compile(ctx, workflow, qualityProfile, sourceEvidence, VerifyRenderedSvg, nativeOnly: rescue is not null)), rescue);
            // Authoring advice must not disqualify a valid layout during selection.
            return compiled.Ok && qualityProfile == "showcase"
                ? compiled with { Diagnostics = [.. compiled.Diagnostics, .. WorkflowScene.ExceptionLaneAdvisories(workflow)] } : compiled;
        }
        catch (ArchifyDiagnosticException error)
        {
            // :21-28 — the scope has restored the caller's recording; keep a typed escape visible.
            foreach (var diagnostic in error.Diagnostics) ctx.Diagnostics.Record(diagnostic);
            throw;
        }
    }

    // The plan list of render-workflow.mjs, in its order.
    static List<(string Strategy, WorkflowFeedback Feedback)> Plans(RenderContext ctx, WorkflowDoc workflow)
    {
        var (hasGroups, hasPhases, lanes) = (workflow.Groups is { Count: > 0 }, workflow.Phases is { Count: > 0 }, workflow.Lanes.Count);
        List<(string, WorkflowFeedback)> plans = [("ranked-lanes", new())];
        if (lanes > 1 && !hasGroups) plans.Add(("aligned-handoffs", new() { AlignHandoffs = true, BalanceMargins = true }));
        var hasSpine = workflow.MainPath is { Count: > 1 };
        if (hasSpine) foreach (var pitch in (int[])[48, 24]) plans.Add(($"stepped-ranks-{pitch}", new() { SpinePitch = pitch, BalanceMargins = true }));
        var loops = workflow.Edges.Any(edge => WorkflowModel.StrictEquals(edge["from"], edge["to"]));
        if (!hasGroups && !hasPhases)
        {
            foreach (var wrap in (int[])[3, 4]) plans.Add(($"lanes-{wrap}", new() { Wrap = wrap }));
            if (workflow.Edges.Count == 0 || loops) return plans;
            foreach (var grid in (string[])["bands", "columns", "serpentine", "balanced", "directions", "staggered", "compact"])
            {
                if (grid == "directions" && lanes is < 2 or > 9 || grid == "columns" && lanes is < 2 or > 5) continue;
                plans.Add(($"lane-{grid}", new() { Grid = grid, BalanceMargins = true }));
            }
            plans.Add(("single-column-rescue", new() { Channels = true }));
            if (hasSpine) plans.Add(("stepped-rail", new() { Channels = true, Stepped = true }));
            plans.Add(("split-lanes", new() { Paired = true, BalanceMargins = true, Channels = true }));
            if (LaneGrids.AlignedExitColumns(ctx, workflow) is { } exitColumns)
                plans.Add(("aligned-exits", new() { Grid = "bands", ExitColumns = exitColumns, BalanceMargins = true }));
            return plans;
        }
        plans.Add(("balanced-lanes", new() { BalanceMargins = true }));
        if (hasPhases && !hasGroups && !workflow.Meta["viewBox"].Truthy() && workflow.Edges.Count > 0 && !loops && WorkflowCompiler.UnpinnedWorkflowEdges(workflow.Edges))
            plans.Add(("folded-phases", new() { Grid = "phases", BalanceMargins = true }));
        return plans;
    }

    // Upstream's receipt holds the result's diagnostics array by reference and the repair wrappers edit it in place, so the
    // port fills `diagnostics` from the final result here. A failed measured receipt already has the key (before `ok`).
    // layoutReport (render-workflow.mjs:46): `{ ok, diagram_type: 'workflow', ...compiled.receipt }`; a receipt key of the same
    // name overwrites in place, as the spread does.
    static JsonObject Receipt(WorkflowCompileResult compiled, bool v2 = false)
    {
        var report = new JsonObject { ["ok"] = compiled.Ok, ["diagram_type"] = "workflow" };
        foreach (var (key, value) in compiled.Receipt) report[key] = value?.DeepClone();
        report["diagnostics"] = new JsonArray([.. compiled.Diagnostics.Select(d => (JsonNode?)d.ToJson())]);
        return v2 ? LayoutReport.WorkflowV2(report, compiled.LabelEdges) : report;
    }
}
