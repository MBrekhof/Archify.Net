using System.Text.Json.Nodes;

namespace Archify.Net;

// Per-render state that upstream keeps in module globals and process.env.
public sealed class RenderContext(DiagramType type, JsonObject diagram, RenderOptions options)
{
    public DiagramType Type { get; } = type;
    public JsonObject Diagram { get; } = diagram;
    public JsonObject? Meta => Diagram["meta"] as JsonObject;
    public DiagnosticSink Diagnostics { get; private init; } = new();
    public LocaleCatalog Locale { get; private init; } = new();
    public BrandMarkResolver Brands { get; private init; } = new();
    public RenderOptions Options { get; } = options;
    public JsonNode? SourceEvidence { get; internal set; }   // verifyRepositoryEvidence's result, set by DiagramLoader.Load
    internal GitRunner Git { get; init; } = new();

    // A repair probe's compile of an edited clone (reference-repair.mjs referenceProbe): upstream's module state (the diagnostic
    // recording, the registered locale, the brand marks the clone carries) is shared, only the diagram differs.
    internal RenderContext ForCandidate(JsonObject candidate) => new(Type, candidate, Options)
    {
        Diagnostics = Diagnostics, Locale = Locale, Brands = Brands, SourceEvidence = SourceEvidence, Git = Git,
    };
}
