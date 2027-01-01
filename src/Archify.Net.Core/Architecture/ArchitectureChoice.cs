using System.Text.Json.Nodes;

namespace Archify.Net;

// One entry of `candidates` in data-layout-choice: `{ strategy, ...cost, rejected }`.
sealed class ChoiceRow(string strategy)
{
    public string Strategy { get; } = strategy;
    public CompositionCost? Cost { get; set; }
    public string? Rejected { get; set; }

    public JsonObject ToJson()
    {
        var row = new JsonObject { ["strategy"] = Strategy };
        if (Cost is not null) AddCost(row, Cost);
        if (Rejected is not null) row["rejected"] = Rejected;
        return row;
    }

    public static JsonObject AddCost(JsonObject row, CompositionCost cost)
    {
        static JsonNode? Number(double value) => double.IsFinite(value) ? value : null;
        (row["score"], row["coverage"], row["crossings"], row["bends"], row["length"], row["stretch"]) =
            (Number(cost.Score), Number(cost.Coverage!.Value), Number(cost.Crossings), Number(cost.Bends), Number(cost.Length), Number(cost.Stretch));
        return row;
    }
}

// chooseArchitecture and tryFrameChannel (render-architecture.mjs at v3.5.0): every proposal is compiled, validated, rendered and
// checked like the published artifact, and the drawing with the fewest crossings, then the lowest score, wins.
sealed record ArchitectureChoice(ArchitectureCompiler Plan, string Svg, JsonObject Checked, ChoiceRow Row, double PathCost, List<ChoiceRow> Candidates)
{
    static bool ExceedsReadingHeight(double[] viewBox)
    {
        var scale = ArchitectureReading.DetailFloor / ArchitectureReading.Fonts(viewBox, false)!.Detail;
        return viewBox[1] * scale > ArchitectureReading.AreaHeight;
    }

    static JsonObject CheckArchitecture(RenderContext ctx, string svg) =>
        ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(ctx, svg, Utils.RenderCards(ctx.Diagram["cards"] as JsonArray)));

    static JsonArray Issues(JsonObject report) => report["composition"]!.Arr("issues")!;
    static bool Passes(JsonObject report) => report["ok"].Truthy() && Issues(report).Count == 0;
    static JsonObject Metrics(JsonObject report) => report["composition"]!["metrics"]!.AsObject();

    // A downward fan may spread either way. A horizontal step against the
    // highlighted path, or a bypass around a card on it, interrupts reading.
    static double MainPathCost(ArchScene scene)
    {
        double penalty = 0, advance = 0;
        var upward = new List<(string From, string To)>();
        static (string From, string To) Ends(SceneRoute route) => (route.Relation.Str("from")!, route.Relation.Str("to")!);
        foreach (var route in scene.Routes)
        {
            if (route.Relation.Str("variant") != "emphasis") continue;
            var (from, to) = Ends(route);
            var (a, b) = (scene.Boxes.Get(from)!, scene.Boxes.Get(to)!);
            advance += b.Cx - a.Cx;
            if (a.Cy == b.Cy && a.Cx > b.Cx) penalty += 2;
            if (a.Cx == b.Cx && a.Cy > b.Cy) upward.Add((from, to));
            penalty += 3 * Math.Max(0, route.Points.Count - 4);
        }
        // A side input can climb into a merge. Two steps straight up from
        // a source through its own first stage invert the entry itself.
        if (upward.Any(step => upward.Any(next => next.From == step.To)
            && !scene.Routes.Select(Ends).Any(e => e.To == step.From || (e.To == step.To && e.From != step.From)))) penalty += 6;
        return Math.Max(penalty, advance < 0 ? 2 : 0);
    }

    static (CompositionCost Cost, double PathCost) ArchitectureCost(RenderContext ctx, string svg, ArchitectureCompiler plan, JsonObject report)
    {
        var cost = CompositionChoice.Cost(svg, ctx.Diagram, Metrics(report));
        var pathCost = MainPathCost(plan.Composition);
        return (cost with { Score = cost.Score + pathCost }, pathCost);
    }

    bool NeedsLandscape()
    {
        var scene = Plan.Composition;
        var (width, height) = (scene.ViewBox[0], scene.ViewBox[1]);
        // Reserve the reader controls on an 820px-tall laptop display.
        if (Row.Cost!.Crossings != 0 || PathCost != 0 || Plan.LegendRows > 1 || ExceedsReadingHeight(scene.ViewBox)
            || (height > 820 - 160 && width < 0.85 * height)) return true;
        // A short frame can strand the remaining cards in two long side
        // columns. Check for a hollow middle only if both stacks are present.
        var cards = scene.Boxes.Values.ToList();
        var (left, right) = (cards.Min(c => c.Cx), cards.Max(c => c.Cx));
        var (top, bottom) = (cards.Min(c => c.Cy), cards.Max(c => c.Cy));
        if (new[] { left, right }.Any(x => cards.Count(c => c.Cx == x) < 3)) return false;
        var inner = cards.Where(c => c.Cx > left && c.Cx < right).ToList();
        return inner.Count > 0 && inner.All(c => Math.Abs(c.Cy - (top + bottom) / 2) > (bottom - top) / 6);
    }

    static string? QualityOf(RenderContext ctx) => ctx.Options.Quality?.Name() ?? ctx.Meta.Str("quality_profile");

    // Inspect the same checked drawing for --layout-json and publication.
    // A rejected proposal must never leak diagnostics into the fallback.
    public static ArchitectureChoice? Choose(RenderContext ctx)
    {
        var arch = ctx.Diagram;
        var components = arch["components"].AsArrayOrEmpty().ToList();
        var connections = arch["connections"].AsArrayOrEmpty().ToList();
        if (QualityOf(ctx) != "showcase" || components.Count > 40 || connections.Count > 64) return null;
        var tiers = LayeredPlacement.Plans(arch, ctx.Brands.BrandMarkFor);
        var candidates = new List<ChoiceRow>();
        var placementCache = new Dictionary<string, ChoiceRow>(StringComparer.Ordinal);   // lookup only
        ArchitectureChoice? winner = null;
        void Consider(string strategy, Func<CompileOptions?> options)
        {
            var row = new ChoiceRow(strategy);
            candidates.Add(row);
            var memo = new PlacementMemo(placementCache);
            try
            {
                var diagnostics = new List<Diagnostic>();
                var result = ctx.Diagnostics.WithIsolatedRecording<(ArchitectureCompiler Plan, string Svg)?>(() =>
                {
                    if (options() is not { } placement || ArchitectureCompiler.TryCreate(ctx, placement with { Memo = memo }) is not { } plan) return null;
                    plan.ValidateArchitecture();
                    return (plan, plan.RenderSvg());
                }, diagnostics);
                if (memo.Hit)
                {
                    var cached = placementCache[memo.Key!];
                    (row.Cost, row.Rejected) = (cached.Cost, cached.Rejected);
                    return;
                }
                if (result is not var (drawn, svg) || diagnostics.Count > 0) row.Rejected = diagnostics.FirstOrDefault()?.Code ?? "unavailable";
                else
                {
                    var report = CheckArchitecture(ctx, svg);
                    if (!Passes(report)) row.Rejected = Issues(report).FirstOrDefault().Str("code") ?? "artifact";
                    else
                    {
                        (row.Cost, var pathCost) = ArchitectureCost(ctx, svg, drawn, report);
                        if (!double.IsFinite(row.Cost.Score)) row.Rejected = "invalid-cost";
                        // Best uses strict improvement, so a duplicate successful
                        // placement with an identical cost can never replace the earlier winner.
                        else if (winner is null || CompositionChoice.Best([winner.Row, row], entry => entry.Cost!) == row)
                            winner = new(drawn, svg, report, row, pathCost, candidates);
                    }
                }
            }
            catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
            {
                row.Rejected = error.Diagnostics[0].Code;
            }
            if (memo.Key is not null) placementCache[memo.Key] = row;
        }
        void ConsiderTiers(string name, Func<PreparedPlacement?> place) => Consider(name, () => place() is { } prepared ? new(Prepared: prepared) : null);
        foreach (var (name, place, _) in tiers) ConsiderTiers(name, place);
        // Only retry the winning rank order and card width. Compare at the same
        // detail-text floor and desktop height allowance used by readingFonts.
        if (winner is not null && tiers.Find(tier => tier.Name == winner.Row.Strategy)?.Tight is { } retry && ExceedsReadingHeight(winner.Plan.Composition.ViewBox))
            ConsiderTiers(winner.Row.Strategy + "-tight", retry);
        var automatic = ArchitectureCompiler.AutomaticGeometry(arch);
        if (winner is null && automatic && tiers.Count > 0)
        {
            List<string> alternatives = ["ranked", "alternate-axis", "median-ranks", "compact-layers", "balanced-hub",
                arch["boundaries"].AsArrayOrEmpty().Any() ? "packed-frames" : "wrapped-ranks"];
            if (connections.All(e => e.Str("from") != e.Str("to"))) alternatives.AddRange(["paired-banks", "ordered-banks", "compact-banks"]);
            foreach (var strategy in alternatives) Consider(strategy, () => new(strategy, AlternateAxis: strategy == "alternate-axis"));
        }
        // Trees can miss the dense tier planner entirely. Compare their actual
        // automatic drawing with the same validated, routed proposals as a DAG.
        if (winner is null && tiers.Count == 0 && automatic && components.Count >= 5 && connections.Count >= components.Count - 1)
            Consider("automatic", () => new());
        if (winner is not null && automatic && winner.NeedsLandscape())
        {
            foreach (var (name, place, tight) in LayeredPlacement.Plans(arch, ctx.Brands.BrandMarkFor, landscape: true))
            {
                ConsiderTiers(name, place);
                // A fourth row of tall cards can overflow even after transposing.
                if (tight is not null && ExceedsReadingHeight(winner.Plan.Composition.ViewBox)) ConsiderTiers(name + "-tight", tight);
            }
        }
        return winner;
    }

    // The same drawing with a wider band between two frames, or null when that is not better.
    public static (ArchitectureCompiler Plan, string Svg, JsonObject Checked)? TryFrameChannel(RenderContext ctx, ArchitectureCompiler plan,
        string? baselineSvg = null, JsonObject? baseline = null)
    {
        var arch = ctx.Diagram;
        if (QualityOf(ctx) != "showcase" || ctx.Meta.Str("engineering_profile") != "deployment-ownership" || arch["boundaries"].AsArrayOrEmpty().Count() < 2
            || arch["components"].AsArrayOrEmpty().Count() > 40 || arch["connections"] is not JsonArray { Count: <= 64 }
            || !ArchitectureCompiler.AutomaticGeometry(arch)) return null;
        var diagnostics = new List<Diagnostic>();
        try
        {
            var result = ctx.Diagnostics.WithIsolatedRecording<(ArchitectureCompiler, string, JsonObject)?>(() =>
            {
                if (plan.FrameChannelCandidate() is not { } adjusted
                    || (ExceedsReadingHeight(adjusted.Composition.ViewBox) && !ExceedsReadingHeight(plan.Composition.ViewBox))) return null;
                baseline ??= CheckArchitecture(ctx, baselineSvg ?? plan.RenderSvg());
                if (!Passes(baseline)) return null;
                var svg = adjusted.RenderSvg();
                var after = CheckArchitecture(ctx, svg);
                // `undefined >= undefined` is false.
                bool Keeps(string metric) => (Metrics(after)[metric]?.D() ?? double.NaN) >= (Metrics(baseline)[metric]?.D() ?? double.NaN);
                return Passes(after) && Keeps("minProjectedNodeTextPx") && Keeps("minLabelRouteClearance") ? (adjusted, svg, after) : null;
            }, diagnostics);
            return diagnostics.Count == 0 ? result : null;
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            return null;
        }
    }

    // The svg with its data-layout-choice; the ordinary automatic drawing carries none.
    public string Annotate(RenderContext ctx, string svg, (ArchitectureCompiler Plan, string Svg, JsonObject Checked)? adjusted)
    {
        if (Row.Strategy == "automatic") return svg;
        var choice = new JsonObject { ["strategy"] = Row.Strategy, ["candidates"] = new JsonArray([.. Candidates.Select(row => row.ToJson())]) };
        if (adjusted is var (plan, drawn, report))
            choice["postSelectionAdjustment"] = new JsonObject
            {
                ["kind"] = "frame-channel",
                ["baseline"] = Row.ToJson(),
                ["delivered"] = ChoiceRow.AddCost([], ArchitectureCost(ctx, drawn, plan, report).Cost),
            };
        var at = svg.IndexOf("<svg ", StringComparison.Ordinal);
        return $"{svg[..at]}<svg data-layout-choice=\"{Js.EncodeUriComponent(Js.Stringify(choice))}\" {svg[(at + 5)..]}";
    }
}
