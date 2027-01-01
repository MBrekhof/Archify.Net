using System.Text.Json.Nodes;

namespace Archify.Net;

// render-architecture.mjs at v3.5.0: the chosen proposal (ArchitectureChoice), or compile and validateWithRepairs
// (ArchitectureRepairs). `--layout-json` becomes the LayoutReport on the result and writeDiagram's HTML is returned by the facade.
public sealed class ArchitectureRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var choice = ArchitectureChoice.Choose(ctx);
        var compiled = choice?.Plan ?? new ArchitectureCompiler(ctx);
        var baselineSvg = choice?.Svg ?? ArchitectureRepairs.ValidateWithRepairs(ctx, compiled, layoutJsonMode: false)!;
        var adjusted = ArchitectureChoice.TryFrameChannel(ctx, compiled, baselineSvg, choice?.Checked);
        var svg = adjusted?.Svg ?? baselineSvg;
        if (choice is not null) svg = choice.Annotate(ctx, svg, adjusted);
        var final = adjusted?.Plan ?? compiled;
        // Upstream prints them when it writes the file: a refused or merely measured diagram has none.
        foreach (var advisory in final.RouteAdvisories()) ctx.Diagnostics.Record(advisory);
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(final.BuildLayoutReport()));
    }

    // layoutJsonMode (render-architecture.mjs:26-40): no renderSvg. A diagnostic rejection inside validation still returns the
    // partial report as repair evidence; anything else, and everything thrown before (compilation included), propagates to
    // the renderer failure boundary.
    internal static LayoutOutcome LayoutMode(RenderContext ctx, bool v2)
    {
        var choice = ArchitectureChoice.Choose(ctx);
        var compiled = choice?.Plan ?? new ArchitectureCompiler(ctx);
        JsonObject Report(ArchitectureCompiler plan) => v2 ? plan.BuildLayoutReportV2() : plan.BuildLayoutReport();
        try
        {
            if (choice is null) ArchitectureRepairs.ValidateWithRepairs(ctx, compiled, layoutJsonMode: true);
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            return LayoutReport.Failed(ctx, Report(compiled), error, "archify-architecture-layout-v1");
        }
        var adjusted = ArchitectureChoice.TryFrameChannel(ctx, compiled, choice?.Svg, choice?.Checked);
        return new(true, Report(adjusted?.Plan ?? compiled), null, ctx.Diagnostics.Recorded);
    }
}
