using System.Text.Json.Nodes;

namespace Archify.Net;

// render-architecture.mjs at v3.5.0: compile, then validateWithRepairs (ArchitectureRepairs). `--layout-json` becomes the
// LayoutReport on the result and writeDiagram's HTML is returned by the facade.
public sealed class ArchitectureRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var compiled = new ArchitectureCompiler(ctx);
        var svg = ArchitectureRepairs.ValidateWithRepairs(ctx, compiled, layoutJsonMode: false)!;
        // Upstream prints them when it writes the file: a refused or merely measured diagram has none.
        foreach (var advisory in compiled.RouteAdvisories()) ctx.Diagnostics.Record(advisory);
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(compiled.BuildLayoutReport()));
    }

    // layoutJsonMode (render-architecture.mjs:26-40): no renderSvg. A diagnostic rejection inside validation still returns the
    // partial report as repair evidence; anything else, and everything thrown before (compilation included), propagates to
    // the renderer failure boundary.
    internal static LayoutOutcome LayoutMode(RenderContext ctx)
    {
        var compiled = new ArchitectureCompiler(ctx);
        try
        {
            ArchitectureRepairs.ValidateWithRepairs(ctx, compiled, layoutJsonMode: true);
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            return LayoutReport.Failed(ctx, compiled.BuildLayoutReport(), error, "archify-architecture-layout-v1");
        }
        return new(true, compiled.BuildLayoutReport(), null, ctx.Diagnostics.Recorded);
    }
}
