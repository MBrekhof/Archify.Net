using System.Text.Json.Nodes;

namespace Archify.Net;

// render-erd.mjs at v3.3.5: compileErd, then the CLI branch. `--layout-json` becomes the LayoutReport on the result and
// writeDiagram's HTML is returned by the facade. compileErd runs here at `discoverFixes: false` (decision 2).
public sealed class ErdRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var compiled = new ErdCompiler(ctx);
        compiled.Validate();
        var svg = compiled.RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(compiled.BuildLayoutReport()));
    }

    // The `--layout-json` branch: validation, then the report, and no SVG.
    internal static JsonObject BuildLayoutReport(RenderContext ctx)
    {
        var compiled = new ErdCompiler(ctx);
        compiled.Validate();
        return compiled.BuildLayoutReport();
    }
}

sealed partial class ErdCompiler
{
    // ponytail: the report's leading `ok: true` is C9 (PORT-027).
    public JsonObject BuildLayoutReport() => new()
    {
        ["diagram_type"] = "erd",
        ["viewBox"] = ViewBoxJson(viewBox),
        ["layout"] = Layout.ToJson(),
        ["entities"] = new JsonArray([.. entities.Values.Select(entity => (JsonNode?)LayoutReport.EntityBox(entity))]),
        ["relationships"] = new JsonArray([.. relationships.Where(RenderableRelationship).Select(relationship =>
        {
            // `relationship.labelAt || resolvedLabelPoints.get(relationship)`: an authored point is always truthy.
            Pt? labelAt = relationship["labelAt"].Truthy() && relationship["labelAt"] is JsonArray at ? new Pt(Elem(at, 0), Elem(at, 1))
                : relationshipPlan.ResolvedLabelPoints.Has(relationship) ? relationshipPlan.ResolvedLabelPoints.Get(relationship) : null;
            var path = LayoutReport.ConnectionPath(relationship, relationshipPlan.PathFor(relationship).Points, labelAt);
            path["fromCardinality"] = CardinalityOf(relationship, "from");
            path["toCardinality"] = CardinalityOf(relationship, "to");
            return (JsonNode?)path;
        })]),
    };
}
