using System.Text.Json.Nodes;

namespace Archify.Net;

// render-dataflow.mjs at v3.5.0. The layout report is read back from the SVG (layoutReportFromSvg).
// ponytail: ARCHIFY_AUTOMATIC_REFLOW (the composition choice over compileStageCandidate) is not ported.
public sealed class DataflowRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        // `process.env.ARCHIFY_QUALITY_PROFILE || dataflow.meta?.quality_profile` (R4): one resolved value for automaticShowcase and the gates.
        var qualityProfile = ctx.Options.Quality?.Name() ?? ctx.Meta.Str("quality_profile");
        var cards = Utils.RenderCards(ctx.Diagram.Arr("cards"));
        // verifyRenderedSvg: the page of `diagram` (its meta and cards) around the candidate SVG.
        bool VerifyRenderedSvg(string candidateSvg, JsonObject diagram, bool complete = false, Action? onViewportHeightIssue = null)
        {
            var page = ReferenceEquals(diagram, ctx.Diagram) ? ctx : ctx.ForCandidate(diagram);
            var report = ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(page, candidateSvg,
                ReferenceEquals(diagram, ctx.Diagram) ? cards : Utils.RenderCards(diagram.Arr("cards"))));
            var composition = report.Obj("composition")!;
            var metrics = composition.Obj("metrics");
            var issues = composition["issues"].AsArrayOrEmpty();
            if (metrics.Num("viewportHeightIssues") > 0) onViewportHeightIssue?.Invoke();
            return report["ok"]!.GetValue<bool>() && (qualityProfile != "showcase" || metrics.Num("viewportHeightIssues") == 0)
                && (!complete || (metrics.Num("desktopReadabilityIssues") == 0 && !issues.Any()));
        }
        string svg;
        try { svg = new DataflowCompiler(ctx, ctx.Diagram, qualityProfile, VerifyRenderedSvg).Compile(); }
        catch (ArchifyDiagnosticException error)
        {
            // The attempt's diagnostics were recorded under isolation; publish them before the facade's rendererFailure reads the sink.
            foreach (var diagnostic in error.Diagnostics) ctx.Diagnostics.Record(diagnostic);
            throw;
        }
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(LayoutReport.FromSvg(svg, "dataflow")));
    }
}
