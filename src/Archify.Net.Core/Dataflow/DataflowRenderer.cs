using System.Text.Json.Nodes;

namespace Archify.Net;

// render-dataflow.mjs at v3.3.5. The layout report is read back from the SVG (layoutReportFromSvg, :44-47).
public sealed class DataflowRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        // `process.env.ARCHIFY_QUALITY_PROFILE || dataflow.meta?.quality_profile` (R4): one resolved value for automaticShowcase and the gates.
        var qualityProfile = ctx.Options.Quality?.Name() ?? ctx.Meta.Str("quality_profile");
        var cards = Utils.RenderCards(ctx.Diagram.Arr("cards"));
        // :30-38 verifyRenderedSvg on the port's checker (still the v3.2.0 checker until chain card C11). Only the spread
        // fallback calls it, always with the scene's own diagram, so `diagram` is ctx.Diagram.
        // ponytail: onViewportHeightIssue feeds the repair layer only (C14).
        bool VerifyRenderedSvg(string candidateSvg, bool complete)
        {
            var report = ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(ctx, candidateSvg, cards));
            var composition = report.Obj("composition")!;
            var metrics = composition.Obj("metrics");
            var issues = composition["issues"].AsArrayOrEmpty();
            return report["ok"]!.GetValue<bool>() && (qualityProfile != "showcase" || metrics.Num("viewportHeightIssues") == 0)
                && (!complete || (metrics.Num("desktopReadabilityIssues") == 0 && !issues.Any()));
        }
        string svg;
        try { svg = new DataflowCompiler(ctx, ctx.Diagram, qualityProfile, VerifyRenderedSvg).Compile(); }
        catch (ArchifyDiagnosticException error)
        {
            // :39-41 — the attempt's diagnostics were recorded under isolation; publish them before the facade's rendererFailure reads the sink.
            foreach (var diagnostic in error.Diagnostics) ctx.Diagnostics.Record(diagnostic);
            throw;
        }
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(LayoutReport.FromSvg(svg, "dataflow")));
    }
}
