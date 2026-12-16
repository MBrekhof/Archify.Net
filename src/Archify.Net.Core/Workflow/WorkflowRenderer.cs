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
    internal static LayoutOutcome LayoutMode(RenderContext ctx)
    {
        var compiled = Compile(ctx);
        return compiled.Ok
            ? new(true, Receipt(compiled), null, ctx.Diagnostics.Recorded)
            : new(false, Receipt(compiled), string.IsNullOrEmpty(compiled.Error) ? "Workflow compilation failed." : compiled.Error, compiled.Diagnostics);
    }

    static WorkflowCompileResult Compile(RenderContext ctx)
    {
        // `process.env.ARCHIFY_QUALITY_PROFILE || workflow.meta?.quality_profile` (R4).
        var qualityProfile = ctx.Options.Quality?.Name() ?? ctx.Meta!.Str("quality_profile");
        // verifyRenderedSvg (:27-34): the candidate page through the artifact checker; `complete` also demands a clean composition.
        bool VerifyRenderedSvg(string candidateSvg, bool complete = false, JsonObject? diagram = null)
        {
            var candidateCtx = diagram is null ? ctx : ctx.ForCandidate(diagram);
            var html = ArchifyNet.RenderDiagramHtml(candidateCtx, candidateSvg, Utils.RenderCards(candidateCtx.Diagram["cards"] as JsonArray));
            var report = ArtifactChecker.Check(html);
            var composition = report.Obj("composition");
            var metrics = composition.Obj("metrics");
            return report["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var passed) && passed
                && (!complete || (!composition.Arr("issues").AsArrayOrEmpty().Any()
                    && metrics.Num("desktopReadabilityIssues") == 0 && metrics.Num("viewportHeightIssues") == 0));
        }
        try
        {
            return ctx.Diagnostics.WithIsolatedRecording(() =>
                WorkflowCompiler.Compile(ctx, WorkflowDoc.From(ctx.Diagram), qualityProfile, ctx.SourceEvidence as JsonObject, VerifyRenderedSvg));
        }
        catch (ArchifyDiagnosticException error)
        {
            // :21-28 — the scope has restored the caller's recording; keep a typed escape visible.
            foreach (var diagnostic in error.Diagnostics) ctx.Diagnostics.Record(diagnostic);
            throw;
        }
    }

    // Upstream's receipt holds the result's diagnostics array by reference and the repair wrappers edit it in place, so the
    // port fills `diagnostics` from the final result here. A failed measured receipt already has the key (before `ok`).
    // layoutReport (render-workflow.mjs:46): `{ ok, diagram_type: 'workflow', ...compiled.receipt }`; a receipt key of the same
    // name overwrites in place, as the spread does.
    static JsonObject Receipt(WorkflowCompileResult compiled)
    {
        var report = new JsonObject { ["ok"] = compiled.Ok, ["diagram_type"] = "workflow" };
        foreach (var (key, value) in compiled.Receipt) report[key] = value?.DeepClone();
        report["diagnostics"] = new JsonArray([.. compiled.Diagnostics.Select(d => (JsonNode?)d.ToJson())]);
        return report;
    }
}
