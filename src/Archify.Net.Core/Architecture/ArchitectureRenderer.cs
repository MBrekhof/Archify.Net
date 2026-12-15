using System.Text.Json.Nodes;

namespace Archify.Net;

// render-architecture.mjs at v3.3.5: compile, then validateWithRepairs (architecture-repairs.mjs) reduced to "validate, throw
// the diagnostics". The repair probes and bundles are C14 (PORT-032). `--layout-json` becomes the LayoutReport on the result
// and writeDiagram's HTML is returned by the facade.
public sealed class ArchitectureRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var compiled = new ArchitectureCompiler(ctx);
        var svg = ValidateWithRepairs(ctx, compiled, () => compiled.RenderSvg());
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(compiled.BuildLayoutReport()));
    }

    // validateWithRepairs (architecture-repairs.mjs:647-688): with legacy or scene discovery the validation runs in an isolated
    // recording, so a success records nothing and a failure records only its own diagnostics. Scene discovery needs a
    // template, which every library render has.
    static T ValidateWithRepairs<T>(RenderContext ctx, ArchitectureCompiler compiled, Func<T> afterValidation)
    {
        T Validate()
        {
            compiled.ValidateArchitecture();
            return afterValidation();
        }
        var arch = ctx.Diagram;
        var components = arch["components"].AsArrayOrEmpty().ToList();
        var connections = arch["connections"].AsArrayOrEmpty().ToList();
        var effectiveProfile = ctx.Options.Quality?.Name() ?? arch["meta"].Str("quality_profile");
        var canProbeFrameRepair = effectiveProfile == "showcase" && arch["boundaries"].AsArrayOrEmpty().Any()
            && components.Count <= 40 && connections.Count <= 64 && components.All(component => component?["pos"] is JsonArray);
        var legacyDiscovery = components.Count <= 40 && connections.Count <= 64
            && (canProbeFrameRepair || connections.Any(conn => conn is JsonObject o && o.ContainsKey("labelAt")));
        var sceneDiscovery = ReferenceCandidates.ReferenceSceneSize(arch) <= 200;
        if (!legacyDiscovery && !sceneDiscovery) return Validate();
        try { return ctx.Diagnostics.WithIsolatedRecording(Validate); }
        // ponytail: probeFrameRepair, addVerifiedLabelAnchorRelease and the scene repairs (architecture-repairs.mjs:674-685)
        // are C14 (PORT-032); the diagnostics are recorded and thrown as validation found them.
        catch (ArchifyDiagnosticException error) { throw ctx.Diagnostics.ThrowDiagnosticError(error.Message, error.Diagnostics); }
    }

    // layoutJsonMode (render-architecture.mjs:26-40): no renderSvg. A diagnostic rejection inside validation still returns the
    // partial report as repair evidence; anything else, and everything thrown before (compilation included), propagates to
    // the renderer failure boundary.
    internal static LayoutOutcome LayoutMode(RenderContext ctx)
    {
        var compiled = new ArchitectureCompiler(ctx);
        try
        {
            ValidateWithRepairs(ctx, compiled, () =>
            {
                if (ctx.Meta?["viewBox"] is JsonArray && ctx.Meta.ContainsKey("legend")) compiled.RenderLegend();
                return 0;
            });
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            // { ...buildLayoutReport(), ...rendererFailure(error), contract }: `ok` keeps its slot at index 0.
            var (message, diagnostics, _) = ctx.Diagnostics.RendererFailure(error);
            var report = compiled.BuildLayoutReport();
            report["schemaVersion"] = 1;
            report["ok"] = false;
            report["source"] = "renderer";
            report["error"] = message;
            report["diagnostics"] = new JsonArray([.. diagnostics.Select(d => (JsonNode?)d.ToJson())]);
            report["contract"] = "archify-architecture-layout-v1";
            return new(false, report, message, diagnostics);
        }
        return new(true, compiled.BuildLayoutReport(), null, ctx.Diagnostics.Recorded);
    }
}
