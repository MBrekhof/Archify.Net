using System.Text.Json.Nodes;

namespace Archify.Net;

// render-erd.mjs at v3.5.0: compileErd, then the CLI branch. `--layout-json` becomes the LayoutReport on the result and
// writeDiagram's HTML is returned by the facade. compileErd's `discoverFixes` defaults to true; a repair probe compiles its
// candidate at false.
public sealed class ErdRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var compiled = ErdCompiler.Compile(ctx);
        compiled.Validate();
        var svg = compiled.RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(compiled.BuildLayoutReport()));
    }

    // The `--layout-json` branch: validation, then the report, and no SVG.
    internal static JsonObject BuildLayoutReport(RenderContext ctx)
    {
        var compiled = ErdCompiler.Compile(ctx);
        compiled.Validate();
        return compiled.BuildLayoutReport();
    }
}

// compileErd's value as a repair probe reads it: `renderSvg` (sceneProbe passes `hasVisibleLegend` itself).
sealed partial class ErdCompiler : IRepairCompiled, IGridCandidate
{
    // compileErd: a diagram without any position is compiled once per candidate placement, and the best drawing is returned.
    public static ErdCompiler Compile(RenderContext ctx, bool discoverFixes = true)
    {
        var er = ctx.Diagram;
        var relationships = er["relationships"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        if (!GridPlacement.HasViewBox(er))
            relationships = [.. relationships.Select(edge => GridCrossings.FreeSides(edge) ? GridPlacement.WithoutEmptyVia(edge) : edge)];
        var tables = TablesOf(er);
        if (!GridPlacement.NeedsGridPlacement(er, tables)) return new(ctx, relationships, discoverFixes);

        var selected = GridPlacement.SelectGridPlan(Placements(er, tables, relationships), cells => new ErdCompiler(ctx, relationships, discoverFixes, cells));
        selected.RefineApproaches();
        selected = PreferFlowedDomains([.. tables.Select(table => table.Str("tag"))], selected,
            cells => new ErdCompiler(ctx, relationships, discoverFixes, cells, flow: true));
        // A two-column fan can clear the hub without stretching the whole domain into a single vertical stack.
        var fans = FanGrid.FanGrids(tables, relationships, (er["layout"] as JsonObject).Num("entityW")).ToList();
        if (fans.Count == 0 || double.IsFinite(selected.RoutedGridCost())) return selected;
        var bestCost = double.PositiveInfinity;
        foreach (var fan in fans)
        {
            var candidate = new ErdCompiler(ctx, relationships, discoverFixes, fan.Cells, fan);
            var cost = candidate.RoutedGridCost();
            if (cost < bestCost) (selected, bestCost) = (candidate, cost);
        }
        return selected;
    }

    // Compare complete routed drawings. A failed probe must never replace the original layout or its diagnostic.
    static ErdCompiler PreferFlowedDomains(List<string?> tags, ErdCompiler selected, Func<List<PlacedCell>, ErdCompiler> compile)
    {
        if (selected.unlabelableDomains.Count > 0)
        {
            // A prime-sized domain may only fit as pairs with a spanning last row. Require a clear drawing before replacing
            // the failed grid.
            var pairs = DomainPlacement.FoldDomains(tags);
            if (pairs is null || pairs.Any(cell => cell.Row >= GridPlacement.MAX_GRID_BANDS)) return selected;
            var folded = compile(pairs);
            folded.RefineApproaches();
            return double.IsFinite(folded.RoutedGridCost()) ? folded : selected;
        }
        if (tags.All(string.IsNullOrEmpty) || selected.viewBox[1] <= selected.viewBox[0] || !selected.AutomaticGridFits()) return selected;
        var cells = selected.cells!.All(cell => cell.Col == 0) ? DomainPlacement.FoldDomains(tags, selected.cells) : [.. selected.cells!];
        if (cells is null) return selected;

        var flowed = compile(cells);
        static double Distance(double[] canvas) => Math.Abs(Math.Log(canvas[0] / canvas[1] / 1.5));
        if (flowed.viewBox[1] >= selected.viewBox[1] || Distance(flowed.viewBox) >= Distance(selected.viewBox)) return selected;
        flowed.RefineApproaches();
        if (!flowed.AutomaticGridFits() || flowed.GridConflicts() > selected.GridConflicts()) return selected;
        return flowed.InspectRoutes()?.Crossings <= selected.InspectRoutes()?.Crossings ? flowed : selected;
    }

    void RefineApproaches() => relationshipPlan = SeparateCrossedBranches(relationshipPlan, scene);

    public GridRoutes? InspectRoutes() => GridCrossings.InspectGridRoutes(edge => relationshipPlan.PathFor(edge).Points, relationships);

    public bool AutomaticGridFits() => relationships.All(RenderableRelationship)
        && DesktopReadability.MeetsDesktopReadabilityFloor(viewBox[0], viewBox[1], MinimumErSourceTextPx(scene.Entities, scene.DomainGroups), READER_MINIMUM_TEXT_PX)
        && ctx.Diagnostics.WithRecordingSuppressed(() => ValidateEr(relationshipPlan, scene, probe: true, rejectCrossingsOption: showcaseQuality));

    // Among clear candidates: the canvas height plus the mean route length. Crossings between links that share an end count too.
    double RoutedGridCost()
    {
        if (!AutomaticGridFits() || BranchLanes.HasAmbiguousRuns(relationshipPlan.PathFor, relationships, MarkerStyleOf)
            || SceneGeometryConflicts(relationshipPlan, scene, true).Any()) return double.PositiveInfinity;
        return InspectRoutes() is { Crossings: 0 } routes ? viewBox[1] + routes.Length / Math.Max(1, relationships.Count) : double.PositiveInfinity;
    }

    // Glyphs, domain headings and the legend, for the tie-break. Visible crossings are already ranked by SelectGridPlan.
    public int GridConflicts() => SceneGeometryConflicts(relationshipPlan, scene, false).Count();

    public bool HasVisibleLegend => legendEntries.Count > 0;

    public JsonObject BuildLayoutReport() => new()
    {
        ["ok"] = true,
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
