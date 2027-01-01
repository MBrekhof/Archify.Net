using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// render-class.mjs. The module-level flow (line 57 to the final writeDiagram call) becomes one Scene built per render;
// `--layout-json` becomes the LayoutReport on the result and writeDiagram's HTML is returned by the facade.
public sealed class ClassRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var scene = Scene.Compile(ctx);
        scene.ValidateClassDiagram();
        var svg = scene.RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(scene.BuildLayoutReport()));
    }

    // layoutJsonMode (render-class.mjs:1897-1909): validation, then the report; a diagnostic rejection prints the partial report.
    internal static LayoutOutcome LayoutMode(RenderContext ctx)
    {
        var scene = Scene.Compile(ctx);
        try { scene.ValidateClassDiagram(); }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            return LayoutReport.Failed(ctx, scene.BuildLayoutReport(), error, "archify-class-layout-v1");
        }
        return new(true, scene.BuildLayoutReport(), null, ctx.Diagnostics.Recorded);
    }

    static class Layout
    {
        public const double Margin = 24;
        public const double LegendH = 34;
        public const double PadX = 12;
        public const double HeaderH = 44;
        public const double HeaderPlainH = 34;
        public const double NameFont = 13.5;
        public const double StereotypeFont = 9.5;
        public const double MemberFont = 11;
        public const double MemberChangeBadgeFont = 9;
        public const double RowH = 20;
        public const double CompartmentPad = 5;
        public const double MinRelationshipLength = 28;
    }

    // ---- Type kinds --------------------------------------------------------------
    // KIND_TONE (:89) in source order: `[...new Set(Object.values(KIND_TONE))]` drives the hue rules.
    static readonly (string Kind, string Tone)[] KIND_TONE =
    [
        ("class", "backend"),
        ("abstract", "backend"),
        ("interface", "frontend"),
        ("enum", "messagebus"),
        ("record", "database"),
    ];

    static string? Stereotype(string? kind) => kind switch
    {
        "abstract" => "«abstract»",
        "interface" => "«interface»",
        "enum" => "«enumeration»",
        "record" => "«record»",
        _ => null,
    };

    // VISIBILITY_GLYPH[member.visibility]: an unknown visibility is `undefined` (schema-unreachable: visibility is an enum).
    static string? VisibilityGlyph(string visibility) => visibility switch
    {
        "public" => "+", "protected" => "#", "package" => "~", "private" => "-", _ => null,
    };

    static string? VisibilityClass(string glyph) => glyph switch
    {
        "+" => "public", "#" => "protected", "~" => "package", "-" => "private", _ => null,
    };

    // Member rows are set in a monospace face, whose ASCII advance is the shared
    // 0.6em estimate; wide glyphs count as two units, so the measurement never
    // under-reserves space and a member is never clipped by its own box.
    const double MEMBER_ADVANCE = Layout.MemberFont * NodeTextFit.WidthFactor;
    const double CONTINUATION_INDENT = 2;
    const double VIS_CHIP = 14;
    const double VIS_GAP = 6;
    static readonly double VIS_EXTRA = Math.Ceiling(VIS_CHIP + VIS_GAP - 2 * MEMBER_ADVANCE);
    const double PARAMETER_INDENT = 4;
    const double BADGE_SIZE = 16;
    const double BADGE_PORCH = BADGE_SIZE + 8;

    // ---- Relationship notation -----------------------------------------------------
    sealed record Notation(string Kind, bool Dashed, string? End, string? Start);
    static readonly Notation[] NOTATION =
    [
        new("dependency", true, "open", null),
        new("association", false, "open", null),
        new("inheritance", false, "triangle", null),
        new("realization", true, "triangle", null),
        new("composition", false, null, "diamond-filled"),
        new("aggregation", false, null, "diamond-hollow"),
    ];
    static Notation? NotationOf(string? kind) => NOTATION.FirstOrDefault(n => n.Kind == kind);
    static bool IsGeneralization(string? kind) => kind is "inheritance" or "realization";

    // Marker glyphs, in marker space (:295), plus `triangle-start` appended at :303.
    sealed record Glyph(string Id, double Width, double Height, double RefX, double RefY, string? Orient, string Body);
    static readonly Glyph[] GLYPH =
    [
        new("open", 12, 12, 11, 6, null, "<path d=\"M 1 1 L 11 6 L 1 11\" fill=\"none\"/>"),
        new("triangle", 16, 16, 15, 8, null, "<path d=\"M 1 1.5 L 15 8 L 1 14.5 Z\" class=\"cl-marker-hollow\"/>"),
        new("diamond-filled", 20, 12, 1, 6, null, "<path d=\"M 1 6 L 10 1 L 19 6 L 10 11 Z\" class=\"cl-marker-filled\"/>"),
        new("diamond-hollow", 20, 12, 1, 6, null, "<path d=\"M 1 6 L 10 1 L 19 6 L 10 11 Z\" class=\"cl-marker-hollow\"/>"),
        new("triangle-start", 16, 16, 15, 8, "auto-start-reverse", "<path d=\"M 1 1.5 L 15 8 L 1 14.5 Z\" class=\"cl-marker-hollow\"/>"),
    ];
    const double MARKER_HEIGHT = 16;
    const double PORT_INSET = 16;
    const double PORT_SPACING = 26;
    const double BUS_MIN_GAP = 40;
    const double LEGEND_SWATCH = 34;
    const double LEGEND_BASELINE_GAP = 16;
    const double LEGEND_FONT_SIZE = 10;
    // A box that ends exactly on the canvas edge leaves a float residual (80.4 + 240.3 - 320.7 is 5.7e-14), so the overflow
    // comparison uses the same epsilon as the architecture renderer's rectContains.
    const double EDGE_EPSILON = 1e-9;
    const double MARKER_REACH = 20;
    const double MARKER_HALF = 10;

    sealed record MemberRow(JsonObject Member, string Text);
    sealed record Compartment(string Kind, List<MemberRow> Rows);
    sealed record Line(string Text, double Indent);
    sealed record WrappedRow(JsonObject Member, string Text, List<Line> Lines);
    sealed record WrappedCompartment(string Kind, List<WrappedRow> Rows);
    sealed record Route(JsonObject Relation, List<Pt> Points);
    sealed record RouteOverride(RoutedPath Routed, Sides Sides);
    sealed record LabelPlacement(List<LabelRect> Labels, List<Box> Markers);

    // grid (:88): the defaults, overridden by cd.layout. Gaps are wider than the ERD's because a relationship here carries a
    // marker at one end and usually a label, and both need a corridor to sit in.
    sealed record ClassGrid(double OriginX, double OriginY, double GapX, double GapY, double TypeW, double TypeMaxW)
    {
        public static ClassGrid Of(JsonObject cd, double? compactGap = null)
        {
            var layout = cd["layout"] as JsonObject;
            var origin = layout.Arr("origin");
            return new(origin is null ? 32 : Scene.Elem(origin, 0), origin is null ? 40 : Scene.Elem(origin, 1), layout.Num("gapX") ?? compactGap ?? 128,
                layout.Num("gapY") ?? 84, layout.Num("typeW") ?? 180, layout.Num("typeMaxW") ?? 300);
        }

        public ErGrid Er => new(OriginX: OriginX, OriginY: OriginY, GapX: GapX, GapY: GapY, EntityW: TypeW);

        public JsonObject ToJson() => new()
        {
            ["mode"] = "grid", ["origin"] = new JsonArray(OriginX, OriginY), ["gapX"] = GapX, ["gapY"] = GapY, ["typeW"] = TypeW, ["typeMaxW"] = TypeMaxW,
        };
    }

    sealed class Scene : IRepairCompiled, IGridCandidate
    {
        readonly RenderContext ctx;
        readonly bool discoverFixes;
        readonly JsonObject cd;
        readonly JsonObject meta;
        readonly string? locale;
        readonly string? gateProfile;
        readonly ClassGrid grid;
        readonly double? compactGap;
        // gridSizing (:435): how an automatic placement sized its columns; null on an authored grid.
        readonly string? sizing;
        // A header-only type can be shorter than two marker slots: the second compile adds this height per type.
        readonly JsMap<string, double>? headerGrowth;
        // The types in input order; the Source of an automatically placed type is a copy that carries its cell.
        readonly List<Box> measuredTypes;
        readonly Bands bands;
        readonly JsMap<string, Box> types = new();
        readonly List<JsonObject> relationships;
        readonly JsMap<string, double> typeSteps = new();
        readonly List<LegendEntry> legendEntries;
        readonly HashSet<string> typesWithChangedMembers = new(StringComparer.Ordinal);
        readonly ChangeReview changeReview;
        readonly double[] viewBox;
        readonly List<JsonObject> routable;
        readonly double labelFont;
        readonly ClassPlan plan;
        JsMap<JsonObject, List<Pt>> busPaths => plan.BusPaths;
        LabelPlacement labelPlacement => plan.LabelPlacement;
        RoutedPath PathFor(JsonObject relationship) => plan.PathFor(relationship);
        string ConnectionEndpointSide(JsonObject relationship, string endpoint) => plan.ConnectionEndpointSide(relationship, endpoint);
        readonly JsMap<JsonObject, LabelRect> finalLabelRects = new();
        static readonly JsonObject NoSource = new();

        static string N(double v) => Js.Num(v);
        static string S(string? s) => s ?? "undefined";
        static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
        Box? TypeOf(string? id) => id is null ? null : types.Get(id);
        List<Pt> PointsFor(JsonObject relationship) => PathFor(relationship).Points;

        // compileClass: a diagram without any position is compiled once per candidate placement, and the best drawing is returned.
        // A repair probe compiles its candidate with discoverFixes off.
        public static Scene Compile(RenderContext ctx, bool discoverFixes = true)
        {
            var cd = ctx.Diagram;
            var inputTypes = cd["types"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
            if (!GridPlacement.NeedsGridPlacement(cd, inputTypes)) return Build(ctx, discoverFixes);
            var grid = ClassGrid.Of(cd);
            var measured = inputTypes.Select(type => MeasuredItem(type, grid, grid.TypeMaxW)).ToList();
            var edges = cd["relationships"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
            Scene? Compact(bool clusterHubs = false)
            {
                if ((cd["layout"] as JsonObject)?.ContainsKey("gapX") == true) return null;
                // Keep measured label gaps even on the tighter grid.
                var gapX = grid.GapX / 2;
                var alternate = GridPlacement.CompactGridPlacement(measured, edges, grid.Er with { GapX = gapX }, 9.5, clusterHubs);
                return alternate is null ? null : Build(ctx, discoverFixes, alternate, gapX);
            }
            var selected = GridPlacement.SelectGridPlan(GridPlacement.PlacementCandidates(measured, edges, grid.Er, 9.5, 10),
                cells => Build(ctx, discoverFixes, cells), () => Compact(), () => Compact(clusterHubs: true));
            if (WiderMemberPlan(ctx, selected, inputTypes, edges) is { } wider) return wider;
            if (selected.GridConflicts() > 0 && edges.Count >= inputTypes.Count
                && GridCrossings.CanSearchGrid(inputTypes.Count + 2, edges.Count) && selected.AutomaticGridFits())
            {
                // A packed hierarchy can leave no room for a branch to turn. Reserve one vacant cell per bank during the search
                // only, never in the scene.
                var vacant = new GridItem("", 0, 0);
                foreach (var proposal in GridPlacement.PlacementCandidates([.. measured, vacant, vacant], edges, grid.Er, 9.5, 10))
                {
                    var cells = proposal.Take(inputTypes.Count).ToList();
                    if (cells.All(cell => cell.Col <= 1)) continue;
                    var rows = new JsMap<string, double>();
                    for (var i = 0; i < cells.Count; i++) rows.Set(measured[i].Id, cells[i].Row);
                    // Both ends exist: AutomaticGridFits has every relationship drawn.
                    if (edges.Any(edge => IsGeneralization(edge.Str("kind")) && rows.Get(edge.Str("from")!) <= rows.Get(edge.Str("to")!))) continue;
                    if (VerifyShorterGrid(ctx, ctx, cells, selected.viewBox[1], grid) is { } candidate) return candidate;
                }
            }
            return selected;
        }

        // A header-only type can be shorter than two marker slots. Re-measure the band once, using the actual port demand on
        // each face.
        static Scene Build(RenderContext ctx, bool discoverFixes, List<PlacedCell>? cells = null, double? compactGap = null)
        {
            var scene = new Scene(ctx, discoverFixes, cells, compactGap, null);
            if (scene.sizing is null) return scene;
            var growth = new JsMap<string, double>();
            scene.HasMarkerCapacityViolation(scene.types, scene.plan, (typeId, side, count, _, extent) =>
            {
                if (side is not ("left" or "right")) return;
                growth.Set(typeId, Math.Max(growth.Get(typeId), PORT_INSET * 2 + (count - 1) * MARKER_HEIGHT - extent));
            });
            return growth.Count > 0 ? new Scene(ctx, discoverFixes, cells, compactGap, growth) : scene;
        }

        static GridItem MeasuredItem(JsonObject type, ClassGrid grid, double maxWidth)
        {
            var width = ResolvedWidth(type, grid, maxWidth);
            return new(S(type.Str("id")), width, TypeHeight(type, width, 0));
        }

        static Scene? WiderMemberPlan(RenderContext ctx, Scene selected, List<JsonObject> inputTypes, List<JsonObject> edges)
        {
            var cd = ctx.Diagram;
            var grid = ClassGrid.Of(cd);
            if (selected.gateProfile != "showcase" || !GridCrossings.CanSearchGrid(inputTypes.Count, edges.Count)
                || (cd["layout"] as JsonObject)?.Any(pair => pair.Key != "mode") == true
                || inputTypes.Any(type => type.ContainsKey("width"))) return null;
            // Only spend another routing pass when continuation lines account for at least half the member text and the current
            // grid needs scrolling.
            var rows = inputTypes.SelectMany(type => Compartments(type, ResolvedWidth(type, grid, grid.TypeMaxW))).SelectMany(group => group.Rows).ToList();
            if (rows.Count == 0 || rows.Sum(row => row.Lines.Count) < 2 * rows.Count) return null;
            var height = selected.viewBox[1];
            var (body, header, diagram) = DesktopReadability.DESKTOP_FIXED_VERTICAL_CHROME_PX;
            if (height * READER_MINIMUM_TEXT_PX / Layout.MemberFont
                <= DesktopReadability.DESKTOP_READABILITY_VIEWPORT.Height - (body + header + diagram)) return null;

            // Let the widest signatures use a column's share of the Reader budget. Shorter types still shrink to their measured
            // demand. Recheck the full canvas with its real column gaps, marker clearances and legend below.
            var columns = Math.Max(2, Js.MaxOf(selected.types.Values.Select(type => Math.Ceiling(type.Source.Num("col")!.Value) + 1)));
            var budget = DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * Layout.StereotypeFont / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX;
            var typeMaxW = Math.Floor((budget - grid.OriginX) / columns);
            if (typeMaxW <= grid.TypeMaxW) return null;
            const double gapY = Layout.MinRelationshipLength + 2 * MARKER_HEIGHT;
            var wider = inputTypes.Select(type => MeasuredItem(type, grid, typeMaxW)).ToList();
            if (GridPlacement.PlacementCandidates(wider, edges, grid.Er with { GapY = gapY }, Layout.StereotypeFont, 10).FirstOrDefault() is not { } cells) return null;
            var resized = (JsonObject)cd.DeepClone();
            if (resized["layout"] is not JsonObject layout) resized["layout"] = layout = new JsonObject();
            layout["typeMaxW"] = typeMaxW;
            layout["gapY"] = gapY;
            return VerifyShorterGrid(ctx, ctx.ForCandidate(resized), cells, height, grid);
        }

        // `ctx` is the author's diagram, for the page; `candidateCtx` the one that is compiled.
        static Scene? VerifyShorterGrid(RenderContext ctx, RenderContext candidateCtx, List<PlacedCell> cells, double height, ClassGrid grid)
        {
            try
            {
                return ctx.Diagnostics.WithIsolatedRecording(() =>
                {
                    var candidate = Build(candidateCtx, discoverFixes: false, cells);
                    if (!candidate.AutomaticGridFits() || candidate.viewBox[1] + grid.GapY > height) return null;
                    if (candidate.InspectRoutes() is not { Crossings: 0, MaxBends: <= 4 } routes || routes.MaxStretch > 1.6) return null;
                    candidate.ValidateClassDiagram();
                    var page = ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(ctx, candidate.RenderSvg(), Utils.RenderCards(ctx.Diagram["cards"] as JsonArray)));
                    return page["ok"].Truthy() && page.Obj("composition").Arr("issues").AsArrayOrEmpty().Count() == 0 ? candidate : null;
                });
            }
            catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
            {
                return null;
            }
        }

        static JsonObject WithCell(JsonObject type, PlacedCell cell)
        {
            var placed = (JsonObject)type.DeepClone();
            placed["row"] = cell.Row;
            placed["col"] = cell.Col;
            return placed;
        }

        // labelColumnGaps (:448): a measured gap between two columns for the labels that run straight between neighbours.
        JsMap<double, double>? LabelColumnGaps()
        {
            if (sizing is null or "fixed-gap") return null;
            var byId = new JsMap<string, JsonObject>();
            foreach (var type in measuredTypes) byId.Set(type.Id, type.Source);
            var gaps = new JsMap<double, double>();
            foreach (var edge in cd["relationships"].AsArrayOrEmpty().Select(node => (JsonObject)node!))
            {
                if (!edge["label"].Truthy()) continue;
                if (edge.Str("from") is not { } from || edge.Str("to") is not { } to || byId.Get(from) is not { } left || byId.Get(to) is not { } right) continue;
                var (leftCol, rightCol) = (left.Num("col")!.Value, right.Num("col")!.Value);
                if (left.Num("row") != right.Num("row") || Math.Abs(leftCol - rightCol) != 1) continue;
                var gap = Math.Min(leftCol, rightCol);
                // Leave one marker and a clear gap on both sides of the mask.
                gaps.Set(gap, Math.Max(gaps.Get(gap), Math.Ceiling(RelationshipLabelWidth(edge, 10) + 32)));
            }
            return gaps;
        }

        // One arrangement: the authored one, or the given cells.
        Scene(RenderContext ctx, bool discoverFixes, List<PlacedCell>? cells, double? compactGap, JsMap<string, double>? headerGrowth)
        {
            this.ctx = ctx;
            this.discoverFixes = discoverFixes;
            cd = ctx.Diagram;
            meta = ctx.Meta!;
            locale = meta.Str("locale");
            gateProfile = ctx.Options.Quality?.Name() ?? (Truthy(meta.Str("quality_profile")) ? meta.Str("quality_profile") : null);

            // The grid is always on: a type without `pos` is placed by its row/col cell.
            this.compactGap = compactGap;
            this.headerGrowth = headerGrowth;
            grid = ClassGrid.Of(cd, compactGap);
            sizing = cells is null ? null : (cd["layout"] as JsonObject)?.ContainsKey("gapX") == true ? "fixed-gap" : compactGap is not null ? "compact" : "auto";

            measuredTypes = cd["types"].AsArrayOrEmpty().Select((node, index) =>
            {
                // Only the measured copy receives cells. The diagram used for evidence, source edits and repair probes remains
                // exactly the author's input.
                var type = cells is null ? (JsonObject)node! : WithCell((JsonObject)node!, cells[index]);
                var width = ResolvedWidth(type, grid, grid.TypeMaxW);
                return new Box { Id = S(type.Str("id")), Source = type, X = double.NaN, Y = double.NaN, Width = width, Height = TypeHeight(type, width, Growth(type)) };
            }).ToList();
            var erGrid = grid.Er;
            bands = ErdGrid.BandedLayout(measuredTypes.Select(t => GridEntity.From(t.Source, t.Height, t.Width)).ToList(), erGrid, LabelColumnGaps());
            // Types are centred in their row band, so a relationship between two types of
            // one row runs straight across instead of jogging between their centres.
            foreach (var type in measuredTypes)
            {
                var (x, top) = ErdGrid.ResolveEntityPos(GridEntity.From(type.Source, type.Height, type.Width), erGrid, bands);
                var row = type.Source.Num("row");
                var bandHeight = row is { } r && bands.Heights.Has(r) ? bands.Heights.Get(r) : type.Height;
                type.X = x;
                type.Y = PlacedByGrid(type.Source) ? top + (bandHeight - type.Height) / 2 : top;
                types.Set(type.Id, type);
            }

            // Routing runs at module load, so a type without a position is reported before
            // any geometry is computed from it.
            var unplaced = types.Values.Where(type => !double.IsFinite(type.X) || !double.IsFinite(type.Y)).ToList();
            if (unplaced.Count > 0)
            {
                throw ctx.Diagnostics.ThrowDiagnosticProblems("Class diagram placement failed",
                    unplaced.Select(type => $"Type \"{type.Id}\" needs grid row/col or an absolute pos [x,y]."),
                    "layout/constraint", new JsonObject { ["diagramType"] = "class" });
            }

            relationships = cd["relationships"].AsArrayOrEmpty().Select(node =>
            {
                var relationship = (JsonObject)node!;
                if (relationship["via"] is not JsonArray { Count: 0 }) return relationship;
                // An empty path equals an omitted one for the bus and the ordinary router alike; the author's document is kept.
                var automatic = relationship.DeepClone().AsObject();
                automatic.Remove("via");
                return automatic;
            }).ToList();

            for (var index = 0; index < relationships.Count; index++)
            {
                var relationship = relationships[index];
                if (relationship.Str("to") is { } to && !typeSteps.Has(to)) typeSteps.Set(to, index);
                if (relationship.Str("from") is { } from && !typeSteps.Has(from)) typeSteps.Set(from, index + 1);
            }
            var typeIndex = 0;
            foreach (var node in cd["types"].AsArrayOrEmpty())
            {
                if (node.Str("id") is { } id && !typeSteps.Has(id)) typeSteps.Set(id, typeIndex);
                typeIndex++;
            }

            // A type whose members changed is part of the change: the review sees it as modified (a clone, :383-388).
            foreach (var type in types.Values)
                if (HasChangedMembers(type.Source)) typesWithChangedMembers.Add(type.Id);
            changeReview = ChangeMarks.ChangeReviewFor(
                types.Values.Select(type => type.Source["change"].Truthy() || !typesWithChangedMembers.Contains(type.Id)
                    ? type.Source
                    : WithChange(type.Source, "modified")),
                relationships);

            var legendCatalog = NOTATION.Select(n => new LegendEntry(n.Kind, ctx.Locale.Translate(locale, $"legend.class.{n.Kind}"), Interactive: false)).ToList();
            legendEntries = Legend.ResolveLegend(meta.Obj("legend"), legendCatalog, relationships.Select(r => r.Str("kind")).OfType<string>())
                .Select(entry => entry with { SwatchWidth = LEGEND_SWATCH }).ToList();
            legendEntries.AddRange(ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale));

            viewBox = meta["viewBox"] is JsonArray authored ? [Elem(authored, 0), Elem(authored, 1)] : AutoViewBox();

            routable = relationships.Where(RenderableRelationship).ToList();

            // Use the spare height in the 14px mask when a tall grid would shrink captions below the desktop floor. Measure
            // placement with the same font.
            bool Readable(double font) => DesktopReadability.MeetsDesktopReadabilityFloor(viewBox[0], viewBox[1], font, READER_MINIMUM_TEXT_PX);
            labelFont = gateProfile == "showcase" && !meta["viewBox"].Truthy() && !Readable(9.5) && Readable(10) ? 10 : 9.5;

            plan = new ClassPlan(this, types, viewBox);
            if (!meta["viewBox"].Truthy() && routable.Count == relationships.Count && GridCrossings.CanReplanGridRoutes(relationships, types))
            {
                plan = GridCrossings.ResolveGridCrossings(plan, relationships, types,
                    pointsFor: (candidate, relation) => candidate.PathFor(relation).Points,
                    replan: reservedSides => new ClassPlan(this, types, viewBox, reservedSides),
                    accepts: (candidate, _) => ClassRelationshipSceneFits(candidate, types, viewBox),
                    canMove: relation => !IsGeneralization(relation.Str("kind")));
                plan.SeparateBranches();
            }
            foreach (var rect in labelPlacement.Labels) finalLabelRects.Set(rect.Relation, rect);
        }

        // A JS array element in arithmetic: anything but a number reads as NaN (undefined, or a non-number).
        internal static double Elem(JsonArray a, int i) => i < a.Count && a[i] is JsonValue v && v.GetValueKind() == JsonValueKind.Number ? v.D() : double.NaN;

        // ---- Members -------------------------------------------------------------------
        static string VisibilityPrefix(JsonObject member) =>
            member["visibility"].Truthy() ? $"{VisibilityGlyph(S(member.Str("visibility"))) ?? "undefined"} " : "";   // template prints `undefined`

        // attributeTypeText (:125): a changed type reads `old → new`.
        static string? AttributeTypeText(JsonObject attribute) => !attribute["type"].Truthy() ? null
            : attribute["previousType"].Truthy() ? $"{Js.PrimitiveString(attribute["previousType"])} → {Js.PrimitiveString(attribute["type"])}"
            : Js.PrimitiveString(attribute["type"]);

        static string AttributeText(JsonObject attribute) =>
            $"{VisibilityPrefix(attribute)}{S(attribute.Str("name"))}{(AttributeTypeText(attribute) is { } typeText ? $": {typeText}" : "")}";

        static string MethodText(JsonObject method) =>
            $"{VisibilityPrefix(method)}{S(method.Str("name"))}({(method["parameters"] is { } parameters ? Js.PrimitiveString(parameters) : "")}){(method["returns"].Truthy() ? $": {Js.PrimitiveString(method["returns"])}" : "")}";

        // Bold display text runs wider than the regular estimate.
        static double NameWidth(JsonObject type) => Utils.TextUnits(type.Str("label")) * Layout.NameFont * NodeTextFit.WidthFactor * 1.08;

        static List<Compartment> MemberRows(JsonObject type) => new List<Compartment>
        {
            new("attributes", type["attributes"].AsArrayOrEmpty().Select(node => { var attribute = (JsonObject)node!; return new MemberRow(attribute, AttributeText(attribute)); }).ToList()),
            new("methods", type["methods"].AsArrayOrEmpty().Select(node => { var method = (JsonObject)node!; return new MemberRow(method, MethodText(method)); }).ToList()),
        }.Where(compartment => compartment.Rows.Count > 0).ToList();

        // A member longer than its box wraps instead of being cut (:149).
        static List<Line> FillLines(IReadOnlyList<string> pieces, double limit, double firstIndent, double indent)
        {
            var lines = new List<Line>();
            var current = "";
            double Room() => limit - (lines.Count > 0 ? indent : firstIndent);
            void Push(string text) => lines.Add(new Line(text, lines.Count > 0 ? indent : firstIndent));
            // Keep whole parameters when they fit. Within oversized pieces, prefer annotation and generic boundaries, keeping a
            // visibility prefix attached.
            var tokens = pieces.SelectMany((piece, index) => Utils.TextUnits(Js.TrimEnd(piece)) <= limit - (index > 0 ? indent : firstIndent)
                ? [piece] : AnnotationTokens(piece));
            foreach (var piece in tokens)
            {
                if (Utils.TextUnits(Js.TrimEnd(current + piece)) <= Room())
                {
                    current += piece;
                    continue;
                }
                if (current.Length > 0) Push(Js.TrimEnd(current));
                current = Js.TrimStart(piece);
                if (Utils.TextUnits(current) > Room())
                {
                    // A single token longer than a whole line is split at grapheme boundaries, never dropped.
                    // `!/[^\x20-\x7e]/.test(current)`: printable ASCII never reaches the segmenter.
                    var ascii = current.All(ch => ch is >= '\x20' and <= '\x7e');
                    var chunks = ascii ? current.Select(ch => ch.ToString()).ToList() : Js.Graphemes(current);
                    current = "";
                    double units = 0;
                    foreach (var grapheme in chunks)
                    {
                        double chunkUnits = ascii ? 1 : Utils.TextUnits(grapheme);
                        if (current.Length > 0 && units + chunkUnits > Room())
                        {
                            Push(current);
                            current = "";
                            units = 0;
                        }
                        current += grapheme;
                        units += chunkUnits;
                        if (units > Room())
                        {
                            Push(current);
                            current = "";
                            units = 0;
                        }
                    }
                }
            }
            if (current.Length > 0) Push(Js.TrimEnd(current));
            return lines;
        }

        // piece.split(/(?<!^[+#~-] )(?<=[\s:,\[])(?=\S)/u)
        static List<string> AnnotationTokens(string piece)
        {
            var parts = new List<string>();
            var start = 0;
            for (var i = 1; i < piece.Length; i++)
            {
                if (!(Js.IsSpace(piece[i - 1]) || piece[i - 1] is ':' or ',' or '[') || Js.IsSpace(piece[i])
                    || (i == 2 && piece[0] is '+' or '#' or '~' or '-' && piece[1] == ' ')) continue;
                parts.Add(piece[start..i]);
                start = i;
            }
            parts.Add(piece[start..]);
            return parts;
        }

        // The matching closing quote for a literal starting at `start`, or -1 when unclosed. Rust lifetime apostrophes
        // (`&'a str`) are no quotes.
        static int FindClosingQuote(string text, int start)
        {
            var quote = text[start];
            if (quote == '\'' && start > 0 && text[start - 1] == '&') return -1;
            var escaped = false;
            for (var i = start + 1; i < text.Length; i += 1)
            {
                if (escaped) escaped = false;
                else if (text[i] == '\\') escaped = true;
                else if (text[i] == quote && !(quote == '\'' && text[i - 1] == '&')) return i;
            }
            return -1;
        }

        // The end of a quoted literal that starts at `i`, else `i` itself.
        static int SkipQuoted(string text, int i) => text[i] is '"' or '\'' && FindClosingQuote(text, i) is var close and not -1 ? close : i;

        // splitOutsideQuotes(text, { requireTrailingSpace: true }): after each `, ` outside a quoted literal.
        static List<string> SplitAfterCommaSpace(string text)
        {
            var parts = new List<string>();
            var start = 0;
            for (var i = 0; i < text.Length; i += 1)
            {
                if (SkipQuoted(text, i) is var close && close != i) { i = close; continue; }
                if (text[i] != ',' || i + 1 >= text.Length || text[i + 1] != ' ') continue;
                parts.Add(text[start..(i + 2)]);
                i += 1;
                start = i + 1;
            }
            if (start < text.Length) parts.Add(text[start..]);
            return parts;
        }

        // splitOutsideQuotes(text): a comma with the exact authored whitespace after it is a part of its own.
        static List<(string Text, bool IsDelimiter)> SplitKeepingCommas(string text)
        {
            var parts = new List<(string, bool)>();
            var start = 0;
            for (var i = 0; i < text.Length; i += 1)
            {
                if (SkipQuoted(text, i) is var close && close != i) { i = close; continue; }
                if (text[i] != ',') continue;
                if (i > start) parts.Add((text[start..i], false));
                var end = i + 1;
                while (end < text.Length && Js.IsSpace(text[end])) end += 1;
                parts.Add((text[i..end], true));
                i = end - 1;
                start = end;
            }
            if (start < text.Length) parts.Add((text[start..], false));
            return parts;
        }

        static int FindColonOutsideQuotes(string text)
        {
            for (var i = 0; i < text.Length; i += 1)
            {
                if (SkipQuoted(text, i) is var close && close != i) i = close;
                else if (text[i] == ':') return i;
            }
            return -1;
        }

        static List<Line> WrapMember(string text, double availablePx)
        {
            var limit = Math.Max(8, Math.Floor(availablePx / MEMBER_ADVANCE));
            if (Utils.TextUnits(text) <= limit) return [new Line(text, 0)];
            var open = text.IndexOf('(');
            var close = text.LastIndexOf(')');
            if (open == -1 || close < open) return FillLines(SplitAfterCommaSpace(text), limit, 0, CONTINUATION_INDENT);
            var head = text[..(open + 1)];
            var parameters = SplitAfterCommaSpace(text[(open + 1)..close]);
            var tail = text[close..];
            return
            [
                .. FillLines([head], limit, 0, CONTINUATION_INDENT),
                .. FillLines(parameters, limit, PARAMETER_INDENT, PARAMETER_INDENT),
                .. FillLines([tail], limit, CONTINUATION_INDENT, CONTINUATION_INDENT),
            ];
        }

        double Growth(JsonObject type) => headerGrowth?.Get(S(type.Str("id"))) ?? 0;
        static double HeaderHeight(JsonObject type, double growth) => (Stereotype(type.Str("kind")) is not null ? Layout.HeaderH : Layout.HeaderPlainH) + growth;
        double HeaderHeight(JsonObject type) => HeaderHeight(type, Growth(type));

        static double HeaderWidth(JsonObject type)
        {
            var stereotype = Stereotype(type.Str("kind"));
            return Math.Ceiling(Layout.PadX * 2 + BADGE_PORCH * 2 + Math.Max(
                NameWidth(type),
                stereotype is not null ? Utils.TextUnits(stereotype) * Layout.StereotypeFont * NodeTextFit.WidthFactor : 0));
        }

        // An authored width is authoritative. An omitted one grows to the widest
        // member up to `maxWidth` (`layout.typeMaxW`); past that, members wrap.
        static double ResolvedWidth(JsonObject type, ClassGrid grid, double maxWidth)
        {
            if (type.Num("width") is { } authored && double.IsFinite(authored)) return authored;
            double members = 0;
            foreach (var row in MemberRows(type).SelectMany(compartment => compartment.Rows))
                members = Math.Max(members, Utils.TextUnits(row.Text) * MEMBER_ADVANCE);
            var wanted = Math.Ceiling(members + Layout.PadX * 2 + VIS_EXTRA + TypeDiffGutter(type));
            return Math.Max(HeaderWidth(type), Math.Min(maxWidth, Math.Max(grid.TypeW, wanted)));
        }

        // typeDiffGutter (:243): room for the row badges when any member is change-marked.
        static double TypeDiffGutter(JsonObject type) => HasChangedMembers(type) ? 18 : 0;

        static bool HasChangedMembers(JsonObject type) =>
            type["attributes"].AsArrayOrEmpty().Concat(type["methods"].AsArrayOrEmpty()).Any(member => ChangeMarks.IsChangeMarked(member as JsonObject));

        static List<WrappedCompartment> Compartments(JsonObject type, double width)
        {
            var available = width - Layout.PadX * 2 - VIS_EXTRA - TypeDiffGutter(type);
            return MemberRows(type).Select(compartment => new WrappedCompartment(compartment.Kind,
                compartment.Rows.Select(row => new WrappedRow(row.Member, row.Text, WrapMember(row.Text, available))).ToList())).ToList();
        }

        static double TypeHeight(JsonObject type, double width, double growth)
        {
            double sum = 0;
            foreach (var compartment in Compartments(type, width))
            {
                double lines = 0;
                foreach (var row in compartment.Rows) lines += row.Lines.Count;
                sum += lines * Layout.RowH + Layout.CompartmentPad * 2;
            }
            return HeaderHeight(type, growth) + sum;
        }

        // ---- Layout --------------------------------------------------------------------
        static bool PlacedByGrid(JsonObject type) => type["pos"] is not JsonArray { Count: 2 };

        (double MaxX, double MaxY) ContentBounds(JsMap<string, Box>? boxes = null)
        {
            double maxX = 0, maxY = 0;
            foreach (var type in (boxes ?? types).Values)
            {
                if (!double.IsFinite(type.X) || !double.IsFinite(type.Y)) continue;
                maxX = Math.Max(maxX, type.X + type.Width);
                maxY = Math.Max(maxY, type.Y + type.Height);
            }
            return (maxX, maxY);
        }

        LegendLayout LegendLayoutFor(double width, double height, IReadOnlyList<LegendObstacle>? obstacles = null, string unfit = "error",
            double? contentBottom = null, Func<bool>? canRemoveViewBox = null) => new(
            X: Layout.Margin,
            BaselineY: height - LEGEND_BASELINE_GAP,
            Width: width - Layout.Margin * 2,
            FontSize: LEGEND_FONT_SIZE,
            MinTitleY: (contentBottom ?? ContentBounds().MaxY) + 8,
            Obstacles: obstacles ?? [],
            Unfit: unfit,
            DiagramType: "class")
        {
            FixedViewBox = meta["viewBox"] is JsonArray authored ? [Elem(authored, 0), Elem(authored, 1)] : null,
            QualityProfile = gateProfile,
            CanRemoveViewBox = canRemoveViewBox,
        };

        // minimumClassSourceTextPx (:905). `labels` is the number of drawn relationship labels.
        double MinimumClassSourceTextPx(int labels) => Math.Min(
            Math.Min(Layout.NameFont, types.Values.Any(type => type.Height > HeaderHeight(type.Source)) ? Layout.MemberFont : double.PositiveInfinity),
            Math.Min(typesWithChangedMembers.Count > 0 ? Layout.MemberChangeBadgeFont : double.PositiveInfinity,
                labels > 0 ? labelFont : double.PositiveInfinity));

        // typeChangeAttrs (:390-395): `!type.change` tests the document's type, never the review's synthetic clone.
        string TypeChangeAttrs(Box type)
        {
            if (!type.Source["change"].Truthy() && typesWithChangedMembers.Contains(type.Id))
                return $"{(type.Source.Bool("emphasis") == true ? " data-emphasis=\"\"" : "")} data-change-context=\"neighbour\"";
            return ChangeMarks.ChangeNodeAttrs(changeReview, type.Source);
        }

        static JsonObject WithChange(JsonObject item, string change)
        {
            var clone = item.DeepClone().AsObject();
            clone["change"] = change;
            return clone;
        }

        double[] AutoViewBox(JsMap<string, Box>? boxes = null)
        {
            var (maxX, maxY) = ContentBounds(boxes);
            var width = Math.Ceiling(maxX + Layout.Margin);
            var footprint = Legend.LegendFootprint(legendEntries, Math.Max(1, width - Layout.Margin * 2));
            if (footprint.MinWidth > width - Layout.Margin * 2)
            {
                width = Math.Ceiling(footprint.MinWidth + Layout.Margin * 2);
                footprint = Legend.LegendFootprint(legendEntries, width - Layout.Margin * 2);
            }
            var height = Math.Ceiling(maxY + Layout.Margin + (legendEntries.Count > 0 ? Layout.LegendH + footprint.ExtraHeight : 0));
            for (var attempt = 0; legendEntries.Count > 0 && attempt < 4; attempt += 1)
            {
                if (Legend.MeasureLegend(ctx.Diagnostics, legendEntries, LegendLayoutFor(width, height, unfit: "hide", contentBottom: maxY)) is not null) break;
                height += Layout.LegendH;
            }
            return [Math.Max(320, width), Math.Max(240, height)];
        }

        // ---- Routing -------------------------------------------------------------------
        bool RenderableRelationship(JsonObject relationship) =>
            TypeOf(relationship.Str("from")) is not null && TypeOf(relationship.Str("to")) is not null && relationship.Str("from") != relationship.Str("to");

        static bool AutoRouted(JsonObject relationship) =>
            relationship["via"] is not JsonArray { Count: > 0 }
            && (!relationship["route"].Truthy() || relationship.Str("route") == "auto")
            && !relationship["fromSide"].Truthy() && !relationship["toSide"].Truthy() && !relationship["labelAt"].Truthy();

        static bool BusRouteConflict(Route left, Route right)
        {
            foreach (var (leftField, leftPoint) in new[] { ("from", left.Points[0]), ("to", left.Points[^1]) })
            {
                foreach (var (rightField, rightPoint) in new[] { ("from", right.Points[0]), ("to", right.Points[^1]) })
                {
                    if (left.Relation.Str(leftField) == right.Relation.Str(rightField)
                        && Js.Hypot(leftPoint.X - rightPoint.X, leftPoint.Y - rightPoint.Y) < MARKER_HEIGHT - 0.0001) return true;
                }
            }
            if (Geometry.CollectAmbiguousCorridors([new RoutedRelation(left.Points, left.Relation), new RoutedRelation(right.Points, right.Relation)],
                includeSharedEndpoints: (_, _) => true).Count > 0) return true;
            for (var index = 0; index < left.Points.Count - 1; index++)
                for (var otherIndex = 0; otherIndex < right.Points.Count - 1; otherIndex++)
                    if (Geometry.ProperSegmentIntersection(left.Points[index], left.Points[index + 1], right.Points[otherIndex], right.Points[otherIndex + 1]) is not null) return true;
            return false;
        }

        static bool RouteFitsCanvas(List<Pt> points, double[] canvas)
        {
            const double halfStroke = 0.75;
            return points.All(point => point.X >= halfStroke && point.X <= canvas[0] - halfStroke
                && point.Y >= halfStroke && point.Y <= canvas[1] - halfStroke);
        }

        static IEnumerable<Segment> Segments(List<Pt> points) => points.Skip(1).Select((end, index) => new Segment(points[index], end));
        static double Coord(Pt point, int axis) => axis == 0 ? point.X : point.Y;
        static Pt Shifted(Pt point, int axis, double value) => axis == 0 ? point with { X = value } : point with { Y = value };

        // endpointMarkerBoxes (:679): a box only at an end that draws a marker.
        static List<Box> EndpointMarkerBoxes(JsonObject relationship, Func<JsonObject, RoutedPath> routeFor, Func<JsonObject, string, string> sideFor)
        {
            var points = routeFor(relationship).Points;
            if (points.Count < 2) return [];
            var notation = NotationOf(relationship.Str("kind"));
            var boxes = new List<Box>();
            if (notation?.Start is not null) boxes.Add(MarkerBox(points[0], sideFor(relationship, "source"), S(relationship.Str("from"))));
            if (notation?.End is not null) boxes.Add(MarkerBox(points[^1], sideFor(relationship, "target"), S(relationship.Str("to"))));
            return boxes;
        }

        static double RelationshipLabelWidth(JsonObject relationship, double font) =>
            Math.Max(30, Utils.TextUnits(relationship.Str("label")) * font * 0.62 + 10) + ChangeMarks.ChangeEdgeLabelExtraWidth(relationship);

        // A label sits on the segment with the most room unless the author picks one:
        // above a horizontal run, beside a vertical one.
        Pt DefaultRelationshipLabelPoint(JsonObject relationship, Func<JsonObject, RoutedPath> routes)
        {
            if (relationship["labelAt"].Truthy() && relationship["labelAt"] is JsonArray at) return new Pt(Elem(at, 0), Elem(at, 1));
            var points = routes(relationship).Points;
            var width = RelationshipLabelWidth(relationship, labelFont);
            bool Vertical(int index) => Math.Abs(points[index].X - points[index + 1].X) < Math.Abs(points[index].Y - points[index + 1].Y);
            double Room(int index)
            {
                var length = Js.Hypot(points[index + 1].X - points[index].X, points[index + 1].Y - points[index].Y);
                return length - (Vertical(index) ? 22 : width + 8);
            }
            int index;
            if (relationship.Num("labelSegment") is { } segment && double.IsInteger(segment))
            {
                index = (int)Math.Min(points.Count - 2, segment);
            }
            else
            {
                index = 0;
                for (var candidate = 0; candidate < points.Count - 1; candidate++) if (Room(candidate) > Room(index)) index = candidate;
            }
            var (a, b) = (points[index], points[index + 1]);
            var dx = relationship.Num("labelDx") ?? 0;
            var dy = relationship.Num("labelDy") ?? 0;
            if (Vertical(index)) return new Pt(a.X + width / 2 + 6 + dx, (a.Y + b.Y) / 2 + 4 + dy);
            return new Pt((a.X + b.X) / 2 + dx, a.Y - 6 + dy);
        }

        // `{ relation, relationIndex, label, ...relationshipLabelBox(relationship), lx, ly }`.
        LabelRect LabelRectAt(JsonObject relationship, int relationIndex, double lx, double ly)
        {
            var width = RelationshipLabelWidth(relationship, labelFont);
            return new LabelRect
            {
                Relation = relationship, RelationIndex = relationIndex, Label = relationship.Str("label"),
                X = lx - width / 2, Y = ly - 10, Width = width, Height = 14, Lx = lx, Ly = ly,
            };
        }

        // `typeId` (the type the end enters) rides in the box Id.
        static Box MarkerBox(Pt point, string side, string typeId)
        {
            var (x, y) = point;
            var (bx, by, bw, bh) = side switch
            {
                "left" => (x - MARKER_REACH, y - MARKER_HALF, MARKER_REACH, MARKER_HALF * 2),
                "right" => (x, y - MARKER_HALF, MARKER_REACH, MARKER_HALF * 2),
                "top" => (x - MARKER_HALF, y - MARKER_REACH, MARKER_HALF * 2, MARKER_REACH),
                _ => (x - MARKER_HALF, y, MARKER_HALF * 2, MARKER_REACH),
            };
            return new Box { Id = typeId, Source = NoSource, X = bx, Y = by, Width = bw, Height = bh };
        }

        // planClassRelationships (:721) with buildClassRouter (:525): the scene's plan, and the probes' re-plans on moved boxes
        // (moveClearsRelationships) or on the automatic canvas (canRemoveViewBox).
        sealed class ClassPlan
        {
            readonly Scene s;
            public readonly JsMap<string, Box> Boxes;
            public readonly double[] Canvas;
            readonly JsMap<JsonObject, Sides>? reservedSides;
            public readonly JsMap<JsonObject, List<Pt>> BusPaths = new();
            readonly JsMap<JsonObject, List<JsonObject>> busGroups = new();
            bool separateFallbackRoutes;
            Router router = null!;
            // A shortened bypass or a split corridor the plan installed over the router's route.
            JsMap<JsonObject, RouteOverride> routeOverrides = new();
            public LabelPlacement LabelPlacement { get; private set; } = null!;

            Box? TypeOf(string? id) => id is null ? null : Boxes.Get(id);

            public ClassPlan(Scene s, JsMap<string, Box> boxes, double[] canvas, JsMap<JsonObject, Sides>? reservedSides = null)
            {
                this.s = s;
                this.reservedSides = reservedSides;
                Boxes = boxes;
                Canvas = canvas;
                // ---- Hierarchy bus -------------------------------------------------------------
                // Two or more automatic generalizations of one kind into one supertype, all
                // from subtypes placed below it, draw as one tree: a single triangle and trunk
                // under the supertype, a horizontal bus, and a drop to each subtype.
                {
                    var groups = new JsMap<string, List<JsonObject>>();
                    foreach (var relationship in s.routable)
                    {
                        if (!IsGeneralization(relationship.Str("kind")) || !AutoRouted(relationship)) continue;
                        var key = $"{S(relationship.Str("to"))}\0{S(relationship.Str("kind"))}";
                        if (!groups.Has(key)) groups.Set(key, []);
                        groups.Get(key)!.Add(relationship);
                    }
                    foreach (var members in groups.Values)
                    {
                        if (members.Count < 2) continue;
                        var target = TypeOf(members[0].Str("to"))!;
                        var bottom = target.Y + target.Height;
                        var sources = members.Select(relationship => TypeOf(relationship.Str("from"))!).ToList();
                        var firstTop = double.PositiveInfinity;
                        foreach (var source in sources) firstTop = Math.Min(firstTop, source.Y);
                        if (firstTop - bottom < BUS_MIN_GAP) continue;
                        // A short supertype can sit next to a taller card in the same band. If the midpoint cuts through it, use
                        // the open strip below the card. The complete path and marker checks still apply.
                        var left = Math.Min(target.Cx, Js.MinOf(sources.Select(type => type.Cx)));
                        var right = Math.Max(target.Cx, Js.MaxOf(sources.Select(type => type.Cx)));
                        var middle = (bottom + firstTop) / 2;
                        var ceiling = bottom;
                        foreach (var type in Boxes.Values)
                        {
                            if (ReferenceEquals(type, target) || type.Y >= firstTop || type.X > right + 10 || type.X + type.Width < left - 10) continue;
                            var edge = type.Y + type.Height;
                            if (edge + 10 > middle && firstTop - edge >= BUS_MIN_GAP) ceiling = Math.Max(ceiling, edge);
                        }
                        var busY = Js.Round((ceiling + firstTop) / 2);
                        var paths = members.Select((relationship, index) =>
                        {
                            var source = sources[index];
                            return Math.Abs(source.Cx - target.Cx) < 0.5
                                ? new List<Pt> { new(source.Cx, source.Y), new(target.Cx, bottom) }
                                : [new(source.Cx, source.Y), new(source.Cx, busY), new(target.Cx, busY), new(target.Cx, bottom)];
                        }).ToList();
                        // Each drop may touch only its own subtype and the supertype; a deeper
                        // subtype's drop must not run through a sibling placed above it.
                        var clear = paths.Select((points, member) =>
                        {
                            var others = Boxes.Values.Where(type => !ReferenceEquals(type, target) && !ReferenceEquals(type, sources[member])).ToList();
                            return points.Skip(1).Select((point, index) => others
                                .All(type => !Geometry.SegmentIntersectsRect(new Segment(points[index], point), type))).All(ok => ok);
                        }).All(ok => ok);
                        if (!clear) continue;
                        for (var index = 0; index < members.Count; index++)
                        {
                            BusPaths.Set(members[index], paths[index]);
                            busGroups.Set(members[index], members);
                        }
                    }
                }

                for (; ; )
                {
                    router = OrdinaryRouter();
                    if (BusPaths.Count == 0) break;
                    var routes = s.routable.Select(relation => new Route(relation, BusPaths.Get(relation) ?? router.PathFor(relation).Points)).ToList();
                    var rejected = new JsSet<List<JsonObject>>();
                    for (var leftIndex = 0; leftIndex < routes.Count; leftIndex += 1)
                    {
                        var left = routes[leftIndex];
                        var leftGroup = busGroups.Get(left.Relation);
                        for (var rightIndex = leftIndex + 1; rightIndex < routes.Count; rightIndex += 1)
                        {
                            var right = routes[rightIndex];
                            var rightGroup = busGroups.Get(right.Relation);
                            // Only one bus group may share ports and segments; other routes keep their own relationship markers.
                            if ((leftGroup is null && rightGroup is null) || ReferenceEquals(leftGroup, rightGroup)) continue;
                            if (!BusRouteConflict(left, right)) continue;
                            if (leftGroup is not null) rejected.Add(leftGroup);
                            if (rightGroup is not null) rejected.Add(rightGroup);
                        }
                    }
                    if (rejected.Count == 0) break;
                    // Relationships that fell back stay separate even when they share a target: no corridor without a bus.
                    separateFallbackRoutes = true;
                    // Re-plan after the whole group falls back so new routes do not hit the remaining buses; bounded by groups.
                    foreach (var group in rejected)
                    {
                        foreach (var relationship in group)
                        {
                            BusPaths.Delete(relationship);
                            busGroups.Delete(relationship);
                        }
                    }
                }

                LabelPlacement = PlaceRelationshipLabels(PathFor, ConnectionEndpointSide);
                router.SimplifyFinishedRoutes(Canvas, [], (conn, routed, sides, _, _) =>
                    routed.Points.Count < PathFor(conn).Points.Count && AcceptsClassRoute(conn, routed, sides), null, (conn, points) =>
                    points.Count > 4 && !BusPaths.Has(conn)
                    && new[] { "fromSide", "toSide", "labelAt", "labelDx", "labelDy", "labelSegment" }.All(key => !conn.ContainsKey(key)));
                ImproveClassCorridors();
            }

            // A generalization is drawn vertically whenever the two types are not side by
            // side: the supertype above, its subtypes below. Other relationships keep the
            // shared horizontal-first inference, and stacked types always use their facing sides.
            string? SideFor(JsonObject relationship, string endpoint)
            {
                var from = TypeOf(relationship.Str("from"));
                var to = TypeOf(relationship.Str("to"));
                if (from is null || to is null) return null;
                var overlapX = from.X < to.X + to.Width && to.X < from.X + from.Width;
                var overlapY = from.Y < to.Y + to.Height && to.Y < from.Y + from.Height;
                var vertical = overlapX || (!overlapY && IsGeneralization(relationship.Str("kind")));
                if (!vertical) return endpoint == "source" ? Geometry.LegacyDefaultFromSide(from, to) : Geometry.LegacyDefaultToSide(from, to);
                var down = to.Cy > from.Cy;
                if (endpoint == "source") return down ? "bottom" : "top";
                return down ? "top" : "bottom";
            }

            Router OrdinaryRouter() => Routing.CreateRouter(Boxes, s.routable.Where(relationship => !BusPaths.Has(relationship)).ToList(), new RouterOptions(
                SideFor: SideFor,
                MaxPortSpacing: PORT_SPACING,
                DistinctAutomaticPorts: separateFallbackRoutes,
                // As for the ERD: re-plan a route against the complete scene when it crosses
                // or bends needlessly, and look for a detour that crosses nothing first.
                PreferReadableRoutes: true,
                CrossingFreeGridFirst: true,
                // A detour keeps a readable gap from every type it only passes.
                ComponentGapPx: 10,
                ReservedSides: reservedSides,
                PortOrderFor: s.compactGap is not null ? GridCrossings.DepthOrderedPorts(Boxes) : null,
                MinimumPortSpacing: s.headerGrowth is not null ? MARKER_HEIGHT : 0));

            public RoutedPath PathFor(JsonObject relationship)
            {
                if (routeOverrides.Get(relationship) is { } routeOverride) return routeOverride.Routed;
                var points = BusPaths.Get(relationship);
                return points is not null ? new RoutedPath(Geometry.RoundedPath(points, 8), points) : router.PathFor(relationship);
            }

            // A bus drop leaves the subtype's top and the trunk enters the supertype's
            // bottom; every other relationship keeps the router's resolved sides.
            public string ConnectionEndpointSide(JsonObject relationship, string endpoint)
            {
                if (routeOverrides.Get(relationship) is { } routeOverride) return routeOverride.Sides.Of(endpoint == "source" ? "fromSide" : "toSide");
                if (BusPaths.Has(relationship)) return endpoint == "source" ? "top" : "bottom";
                return router.ConnectionEndpointSide(relationship, endpoint);
            }

            // acceptsClassRoute (:724): a simplified or re-cornered route is kept only when the whole scene stays clean with it.
            // With `reflow` other labels may move too, as long as each keeps following its own route.
            bool AcceptsClassRoute(JsonObject relationship, RoutedPath candidate, Sides sides, bool reflow = false)
            {
                RoutedPath Routes(JsonObject other) => ReferenceEquals(other, relationship) ? candidate : PathFor(other);
                string Endpoints(JsonObject other, string end) => ReferenceEquals(other, relationship)
                    ? sides.Of(end == "source" ? "fromSide" : "toSide") : ConnectionEndpointSide(other, end);
                const double halfStroke = 0.75;
                if (!RouteFitsCanvas(candidate.Points, Canvas)) return false;
                var foreignTypes = Boxes.Values.Where(type => type.Id != relationship.Str("from") && type.Id != relationship.Str("to")).ToList();
                if (Segments(candidate.Points).Any(segment => foreignTypes.Any(type => Geometry.SegmentIntersectsRect(segment, type, 10)))) return false;
                var moved = new Route(relationship, candidate.Points);
                static CrossingPath Drawn(List<Pt> points) => RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(points, 8));
                var path = Drawn(candidate.Points);
                var markerBoxes = EndpointMarkerBoxes(relationship, Routes, Endpoints);
                if (markerBoxes.Any(box => foreignTypes.Any(type => Geometry.RectsOverlap(box, type)))) return false;
                foreach (var relation in s.routable)
                {
                    if (ReferenceEquals(relation, relationship)) continue;
                    var points = PathFor(relation).Points;
                    if (BusRouteConflict(moved, new Route(relation, points))) return false;
                    var peer = Drawn(points);
                    if (RouteCrossings.VisibleCrossings(path, peer, 1).Count > 0
                        || markerBoxes.Any(box => RouteCrossings.DrawnPathViolatesClearance(peer, box, halfStroke))) return false;
                    if (EndpointMarkerBoxes(relation, PathFor, ConnectionEndpointSide).Any(box => RouteCrossings.DrawnPathViolatesClearance(path, box, halfStroke)
                        || markerBoxes.Any(marker => Geometry.RectsOverlap(marker, box)))) return false;
                }
                var placement = PlaceRelationshipLabels(Routes, Endpoints);
                var labels = placement.Labels;
                if (reflow)
                {
                    bool Follows(LabelRect rect, Func<JsonObject, RoutedPath> route) => RoutingGeometry.LabelFollowsRoute(rect, route(rect.Relation).Points,
                        s.routable.Where(other => !ReferenceEquals(other, rect.Relation)).Select(other => route(other).Points));
                    if (labels.Where((rect, index) => !Follows(rect, Routes) && Follows(LabelPlacement.Labels[index], PathFor)).Any()) return false;
                }
                else if (labels.Where((rect, index) => !ReferenceEquals(rect.Relation, relationship)
                    && (rect.Lx != LabelPlacement.Labels[index].Lx || rect.Ly != LabelPlacement.Labels[index].Ly)).Any()) return false;
                List<Rect> obstacles = [.. Boxes.Values.Select(type => (Rect)type), .. placement.Markers.Select(marker => (Rect)marker)];
                var ownLabel = labels.FirstOrDefault(rect => ReferenceEquals(rect.Relation, relationship));
                if ((ownLabel is not null && (RouteCrossings.DrawnPathViolatesClearance(path, ownLabel, halfStroke)
                        || labels.Any(rect => !ReferenceEquals(rect, ownLabel) && Geometry.RectsOverlap(rect, ownLabel))))
                    || labels.Any(rect => obstacles.Any(box => Geometry.RectsOverlap(rect, box)))
                    || Geometry.CollectLabelCanvasOverflow(labels, Canvas).Count > 0
                    || Geometry.CollectLabelRouteClearance(labels,
                        s.routable.Select(relation => new RoutedRelation(Routes(relation).Points, relation, s.relationships.IndexOf(relation))), 4).Count > 0) return false;
                var legendObstacles = Legend.RelationshipLegendObstacles(s.routable,
                    pointsFor: (relation, _) => Routes(relation).Points,
                    labelRectFor: (relation, _) => labels.FirstOrDefault(rect => ReferenceEquals(rect.Relation, relation)) is { } rect ? (Rect?)rect : null);
                if (s.legendEntries.Count > 0
                    && Legend.MeasureLegend(s.ctx.Diagnostics, s.legendEntries, s.LegendLayoutFor(Canvas[0], Canvas[1], legendObstacles, "hide", s.ContentBounds(Boxes).MaxY)) is null) return false;
                LabelPlacement = placement;
                return true;
            }

            // improveClassCorridors (:779): shorten an automatic obstacle bypass or separate two independent corridor
            // lines without moving a type or putting either relationship on an authored port.
            void ImproveClassCorridors()
            {
                static double Length(List<Pt> points)
                {
                    double sum = 0;
                    for (var index = 1; index < points.Count; index++)
                        sum = sum + Math.Abs(points[index].X - points[index - 1].X) + Math.Abs(points[index].Y - points[index - 1].Y);
                    return sum;
                }
                static double Sign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;
                static bool AutoSide(JsonObject conn, string key) => !conn[key].Truthy() || conn.Str(key) == "auto";
                var eligible = s.routable.Where(conn => !BusPaths.Has(conn)
                    && (!conn["route"].Truthy() || conn.Str("route") == "auto") && !conn["via"].Truthy()
                    && !conn.ContainsKey("channelX") && !conn.ContainsKey("channelY")
                    && AutoSide(conn, "fromSide") && AutoSide(conn, "toSide") && !Geometry.HasAuthoredLabelPlacement(conn)).ToList();
                foreach (var conn in eligible)
                {
                    var before = PathFor(conn).Points;
                    if (before.Count < 4) continue;
                    var currentSides = new Sides(ConnectionEndpointSide(conn, "source"), ConnectionEndpointSide(conn, "target"));
                    var candidates = new List<(List<Pt> Points, Sides Sides)>();
                    var from = TypeOf(conn.Str("from"))!;
                    var to = TypeOf(conn.Str("to"))!;
                    // A same-side bypass would change a stacked generalization's endpoint faces.
                    var verticalGeneralization = IsGeneralization(conn.Str("kind")) && currentSides.FromSide is "top" or "bottom";
                    if (before.Count > 4 && !verticalGeneralization)
                    {
                        foreach (var (side, axis, sign) in new[] { ("top", 1, -1), ("bottom", 1, 1), ("left", 0, -1), ("right", 0, 1) })
                        {
                            var start = Geometry.Anchor(from, side);
                            var end = Geometry.Anchor(to, side);
                            var corridor = (sign < 0 ? Math.Min(Coord(start, axis), Coord(end, axis)) : Math.Max(Coord(start, axis), Coord(end, axis))) + sign * MARKER_REACH;
                            var near = 1 - axis;
                            Pt Contact(Pt point, Box type, Pt peer)
                            {
                                var size = near == 1 ? type.Height : type.Width;
                                return Shifted(point, near, Coord(point, near) + Sign(Coord(peer, near) - Coord(point, near)) * Math.Max(0, size / 2 - MARKER_HEIGHT));
                            }
                            foreach (var (first, last) in new[] { (start, end), (Contact(start, from, end), Contact(end, to, start)) })
                                candidates.Add(([first, Shifted(first, axis, corridor), Shifted(last, axis, corridor), last], new Sides(side, side)));
                        }
                    }
                    if (before.Count == 4 && s.routable.Any(peer => !ReferenceEquals(peer, conn) && !BusPaths.Has(peer)
                        && Geometry.CollectAmbiguousCorridors([new RoutedRelation(before, conn), new RoutedRelation(PathFor(peer).Points, peer)],
                            includeSharedEndpoints: (_, _) => true).Count > 0))
                    {
                        var axis = before[1].Y == before[2].Y ? 1 : 0;
                        foreach (var offset in new[] { -MARKER_HEIGHT, MARKER_HEIGHT })
                        {
                            var lane = Coord(before[1], axis) + offset;
                            candidates.Add(([before[0], Shifted(before[1], axis, lane), Shifted(before[2], axis, lane), before[3]], currentSides));
                        }
                    }
                    Js.Sort(candidates, (a, b) => Length(a.Points) - Length(b.Points));
                    foreach (var (raw, sides) in candidates)
                    {
                        var points = Geometry.NormalizeRoutePoints(raw);
                        if ((before.Count > 4 && Length(points) > Length(before) + 0.0001)
                            || !Geometry.RouteHonorsEndpointSides(points, sides.FromSide, sides.ToSide)
                            || Geometry.CollectRouteRhythmIssues([new RoutedRelation(points)]).Count > 0
                            || Segments(points).Select((segment, index) => (segment, index)).Any(entry => new[] { from, to }.Select((type, endpoint) => (type, endpoint))
                                .Any(pair => entry.index != (pair.endpoint == 0 ? 0 : points.Count - 2) && Geometry.SegmentIntersectsRect(entry.segment, pair.type)))) continue;
                        var routed = new RoutedPath(Geometry.RoundedPath(points, 8), points);
                        if (!AcceptsClassRoute(conn, routed, sides)) continue;
                        routeOverrides.Set(conn, new RouteOverride(routed, sides));
                        break;
                    }
                }
            }

            // separateBranches (:1060): only the selected grid needs this pass. Leave hierarchy buses intact.
            public void SeparateBranches()
            {
                const int maxProbes = 48;
                var (previousRoutes, previousLabels) = (routeOverrides.Clone(), LabelPlacement);
                var probes = 0;
                foreach (var relation in s.routable)
                {
                    if (IsGeneralization(relation.Str("kind"))) continue;
                    var points = PathFor(relation).Points;
                    var others = s.routable.Where(other => !ReferenceEquals(other, relation)).ToList();
                    if (points.Count <= 2 || !others.Any(other => RoutingGeometry.RelationshipsShareEndpoint(relation, other)
                        && BusRouteConflict(new Route(relation, points), new Route(other, PathFor(other).Points)))) continue;
                    foreach (var (trial, sides, _) in BranchCorridors.Find(TypeOf(relation.Str("from"))!, TypeOf(relation.Str("to"))!, points,
                        [.. others.Select(other => new BranchCorridors.Peer(other, PathFor(other).Points))], [.. Boxes.Values], Canvas, PORT_SPACING, MARKER_HEIGHT))
                    {
                        if (++probes > maxProbes) break;
                        var routed = new RoutedPath(Geometry.RoundedPath(trial, 8), trial);
                        if (!AcceptsClassRoute(relation, routed, sides, reflow: true)) continue;
                        routeOverrides.Set(relation, new RouteOverride(routed, sides));
                        break;
                    }
                    if (probes >= maxProbes) break;
                }
                if (ReferenceEquals(LabelPlacement, previousLabels) || s.ClassRelationshipSceneFits(this, Boxes, Canvas)) return;
                (routeOverrides, LabelPlacement) = (previousRoutes, previousLabels);
            }

            // placeRelationshipLabels (:693): the default point picks the roomiest segment but knows nothing about other
            // routes, markers, or types near it. A colliding unpinned label goes through the shared bounded placer, with
            // the rendered markers reserved, so it moves beside its own route instead of failing the gate.
            LabelPlacement PlaceRelationshipLabels(Func<JsonObject, RoutedPath> routeFor, Func<JsonObject, string, string> sideFor)
            {
                var labels = s.routable.Where(relationship => relationship["label"].Truthy()).Select(relationship =>
                {
                    var (lx, ly) = s.DefaultRelationshipLabelPoint(relationship, routeFor);
                    return s.LabelRectAt(relationship, s.relationships.IndexOf(relationship), lx, ly);
                }).ToList();
                var markers = s.routable.SelectMany(relationship => EndpointMarkerBoxes(relationship, routeFor, sideFor)).ToList();
                if (labels.Count == 0) return new(labels, markers);
                var footprint = s.legendEntries.Count > 0
                    ? Layout.LegendH + Legend.LegendFootprint(s.legendEntries, Math.Max(1, Canvas[0] - Layout.Margin * 2)).ExtraHeight
                    : 0;
                var routes = s.routable.Select(relationship => new LabelRoute(s.relationships.IndexOf(relationship), routeFor(relationship).Points)).ToList();
                List<LabelRect> Place(List<LabelRect> from, double ownershipMargin = 0, bool repairOwnership = false) => AutomaticLabels.PlaceAutomaticLabels(
                    labels: from,
                    routes: routes,
                    components: [.. Boxes.Values, .. markers],
                    titles: [],
                    viewBox: Canvas,
                    placementBottom: Canvas[1] - footprint,
                    keepFallbackNearRoute: true,
                    ownershipMargin: ownershipMargin,
                    repairOwnership: repairOwnership);
                // First find a clear position, then improve attribution where space permits. A strict first search can strand a
                // mask inside a type.
                var placed = Place(labels);
                if (s.sizing is not null && s.routable.Count > 1) placed = Place(placed, ownershipMargin: 2, repairOwnership: true);
                return new(placed, markers);
            }

        }

        // ---- Validation ----------------------------------------------------------------
        static Diagnostic Detail(string code, string message, JsonObject subject, JsonObject evidence, IReadOnlyList<string> supportedFixes)
        {
            var full = new JsonObject { ["diagramType"] = "class" };
            foreach (var (key, value) in subject) full[key] = value?.DeepClone();
            return new Diagnostic(code, Severity.Error, message, full, evidence, [.. supportedFixes], null);
        }

        List<string>? GeneralizationCycle()
        {
            var parents = new JsMap<string, List<string>>();
            foreach (var relationship in relationships)
            {
                if (relationship.Str("kind") != "inheritance" || !RenderableRelationship(relationship)) continue;
                var from = relationship.Str("from")!;
                if (!parents.Has(from)) parents.Set(from, []);
                parents.Get(from)!.Add(relationship.Str("to")!);
            }
            var state = new JsMap<string, string>();
            var stack = new List<string>();
            List<string>? Visit(string id)
            {
                if (state.Get(id) == "done") return null;
                if (state.Get(id) == "open") return [.. stack.Skip(stack.IndexOf(id)), id];
                state.Set(id, "open");
                stack.Add(id);
                foreach (var parent in parents.Get(id) ?? [])
                {
                    var cycle = Visit(parent);
                    if (cycle is not null) return cycle;
                }
                stack.RemoveAt(stack.Count - 1);
                state.Set(id, "done");
                return null;
            }
            foreach (var id in parents.Keys.ToList())
            {
                var cycle = Visit(id);
                if (cycle is not null) return cycle;
            }
            return null;
        }

        // ---- Verified repair (render-class.mjs:914-1182) --------------------------------
        const int maxClassRepairProbes = 8;
        const int maxBoxSeparationPairs = 16;
        const double READER_MINIMUM_TEXT_PX = 7.5;
        const double RELATIONSHIP_STROKE_WIDTH = 1.5;
        const double NEW_PINNED_LABEL_ROUTE_DISTANCE = 20;
        int routedOverlapProbes;
        int exactEditProbes;
        int ClassRepairProbes() => routedOverlapProbes + exactEditProbes;
        int boxSeparationPairs;

        sealed record ClassRepair(string Kind, IReadOnlyList<RepairChange> Changes, string Condition);
        sealed record EndpointCandidate(string From, string To, IReadOnlyList<RepairChange> Changes, bool Exact, bool Verified)
        {
            public string Of(string endpoint) => endpoint == "from" ? From : To;
        }
        sealed record ReferenceIssue(List<string> From, List<string> To, List<Diagnostic> Issues)
        {
            public List<string> Of(string endpoint) => endpoint == "from" ? From : To;
        }
        sealed record PinnedClearance(LabelRect Label, int Index, double Own, JsMap<int, double> CompetingRoutes);

        // :1376 `Object.keys(cd.relationships[index])` endpoint and the evidence string it names.
        static string Endpoint(Diagnostic issue) => issue.Evidence.Str("endpoint") ?? "undefined";

        // :922 moveClearsRelationships
        bool MoveClearsRelationships(Box moved, double? minimumSourceTextPx, bool needsScene)
        {
            if (!needsScene && minimumSourceTextPx is null) return true;
            var boxes = new JsMap<string, Box>();
            foreach (var (id, box) in types.Entries) boxes.Set(id, box);
            boxes.Set(moved.Id, moved);
            var fixedCanvas = meta["viewBox"] is JsonArray;
            var canvas = fixedCanvas ? viewBox : AutoViewBox(boxes);
            if (gateProfile == "showcase" && fixedCanvas
                && DesktopReadability.PredictedFixedWidthOverflow(canvas[0], canvas[1]) is not null) return false;
            if (minimumSourceTextPx is { } minimum)
            {
                var readable = fixedCanvas
                    ? DesktopReadability.ProjectedNodeTextPx(minimum, canvas[0]) >= DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX
                    : DesktopReadability.MeetsDesktopReadabilityFloor(canvas[0], canvas[1], minimum, READER_MINIMUM_TEXT_PX);
                if (!readable) return false;
            }

            // An unrelated box can change routing or block a hierarchy bus.
            if (!needsScene) return true;
            routedOverlapProbes += 1;
            return ctx.Diagnostics.WithIsolatedRecording(() =>
                ClassRelationshipSceneFits(new ClassPlan(this, boxes, canvas), boxes, canvas));
        }

        // :943 routeForPinnedLabel
        static Func<JsonObject, RoutedPath?> RouteForPinnedLabel(Func<JsonObject, RoutedPath> pathFor, List<JsonObject> routedRelationships)
        {
            var routed = new HashSet<JsonObject>(routedRelationships, ReferenceEqualityComparer.Instance);
            return relationship => routed.Contains(relationship) ? pathFor(relationship) : null;
        }

        // :949 pinnedClassLabelsPreserved. `candidateRelationships` null is upstream's default (the scene's own list), whose
        // route lookup is narrowed to the scene's routable relationships here.
        List<PinnedClearance>? pinnedLabelClearances;
        bool PinnedClassLabelsPreserved(Func<JsonObject, RoutedPath?> candidatePathFor, IReadOnlyList<LabelRect> candidateLabels,
            List<JsonObject>? candidateRelationships = null, int? movedLabelIndex = null)
        {
            var sameRelationships = candidateRelationships is null || ReferenceEquals(candidateRelationships, relationships);
            var nextRelationships = candidateRelationships ?? relationships;
            var pinned = labelPlacement.Labels.Where(label => Geometry.HasAuthoredLabelPlacement(label.Relation)).ToList();
            var newPins = new List<int>();
            if (!sameRelationships)
            {
                for (var index = 0; index < nextRelationships.Count; index++)
                {
                    var relation = nextRelationships[index];
                    // ponytail: a candidate with more relationships than the scene throws upstream (renderableRelationship(undefined));
                    // no class repair adds one.
                    if (relation["label"].Truthy() && Geometry.HasAuthoredLabelPlacement(relation)
                        && (index >= relationships.Count || !RenderableRelationship(relationships[index]))) newPins.Add(index);
                }
            }
            if (pinned.Count == 0 && newPins.Count == 0 && movedLabelIndex is null) return true;
            static double HalfStrokeFor(JsonObject relation) =>
                RouteProposalClearance.PaintedRouteStrokeWidth(relation, RELATIONSHIP_STROKE_WIDTH, removedOverridesEmphasis: true) / 2;
            const double tieTolerance = 0.0001;
            static JsMap<int, CrossingPath> Paths(Func<JsonObject, RoutedPath?> routeFor, List<JsonObject> relations)
            {
                var paths = new JsMap<int, CrossingPath>();
                for (var index = 0; index < relations.Count; index++)
                {
                    var route = routeFor(relations[index]);
                    if (route is not null && route.Points.Count >= 2)
                        paths.Set(index, RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(route.Points, 8)));
                }
                return paths;
            }
            if (pinnedLabelClearances is null)
            {
                var baseline = Paths(RouteForPinnedLabel(PathFor, routable), relationships);
                pinnedLabelClearances = pinned.Select(label =>
                {
                    var index = relationships.FindLastIndex(relation => ReferenceEquals(relation, label.Relation));
                    var own = RouteCrossings.DrawnPathRectClearance(baseline.Get(index)!, label);
                    var competingRoutes = new JsMap<int, double>();
                    foreach (var (relation, path) in baseline.Entries)
                    {
                        if (relation == index) continue;
                        var gap = RouteCrossings.DrawnPathRectClearance(path, label, own + tieTolerance);
                        if (gap <= own + tieTolerance) competingRoutes.Set(relation, gap);
                    }
                    return new PinnedClearance(label, index, own, competingRoutes);
                }).ToList();
            }
            var nextPaths = Paths(sameRelationships ? RouteForPinnedLabel(relation => candidatePathFor(relation)!, routable) : candidatePathFor,
                nextRelationships);
            var nextLabels = new JsMap<JsonObject, LabelRect>();
            foreach (var label in candidateLabels) nextLabels.Set(label.Relation, label);
            // An intentional label move may be far from its own route. Keep the mask clear of the painted line and competing
            // routes without ranking distances.
            if (movedLabelIndex is { } moved)
            {
                var relation = nextRelationships[moved];
                if (nextLabels.Get(relation) is not { } rect || !nextPaths.Has(moved)) return false;
                if (nextPaths.Entries.Any(entry => RouteCrossings.DrawnPathViolatesClearance(entry.Value, rect, entry.Key == moved ? HalfStrokeFor(relation) : 4))) return false;
            }
            foreach (var index in newPins)
            {
                var relation = nextRelationships[index];
                var rect = nextLabels.Get(relation);
                var path = nextPaths.Get(index);
                if (rect is null || path is null) return false;
                var distance = RouteCrossings.DrawnPathRectClearance(path, rect, NEW_PINNED_LABEL_ROUTE_DISTANCE);
                if (!RouteCrossings.PinnedLabelFitsNewRoute(index, new PinnedLabelScene<int>(rect, distance, nextPaths),
                    HalfStrokeFor(relation), NEW_PINNED_LABEL_ROUTE_DISTANCE)) return false;
            }
            return pinnedLabelClearances.All(clearance =>
            {
                var (label, index, own, competingRoutes) = clearance;
                if (index == movedLabelIndex) return true;
                var next = index >= 0 && index < nextRelationships.Count ? nextLabels.Get(nextRelationships[index]) : null;
                var fixedPosition = label.Relation["labelAt"] is JsonArray;
                if (next is null || (fixedPosition && (next.Lx != label.Lx || next.Ly != label.Ly))) return false;
                var nearOwnRoute = own <= AutomaticLabels.FallbackLabelRouteDistance(label);
                var limit = nearOwnRoute ? Math.Max(own + 0.5, 16) : own + 0.5;
                // ponytail: upstream reads a missing own route as a TypeError (the probe rejects); the port rejects directly.
                if (nextPaths.Get(index) is not { } nextOwnPath) return false;
                var nextOwn = RouteCrossings.DrawnPathRectClearance(nextOwnPath, next, limit);
                var halfStroke = HalfStrokeFor(label.Relation);
                if ((own >= halfStroke && nextOwn < halfStroke) || nextOwn > limit) return false;
                var nextLimit = nextOwn + tieTolerance;
                foreach (var (relation, nextPath) in nextPaths.Entries)
                {
                    if (relation == index) continue;
                    if (competingRoutes.Has(relation))
                    {
                        var gap = competingRoutes.Get(relation);
                        var wasTied = gap + tieTolerance >= own;
                        var nextGap = RouteCrossings.DrawnPathRectClearance(nextPath, next, wasTied ? Math.Max(gap, nextOwn) : gap);
                        if (nextGap + tieTolerance < gap || (wasTied && nextGap + tieTolerance < nextOwn)) return false;
                    }
                    else if (RouteCrossings.DrawnPathRectClearance(nextPath, next, nextLimit) <= nextLimit)
                    {
                        return false;
                    }
                }
                return true;
            });
        }

        // renderedGlyphBox (:666), as a label record for collectLabelCanvasOverflow.
        static LabelRect RenderedGlyphBox(JsonObject relationship, Pt point, string side, string glyphId)
        {
            var glyph = GLYPH.First(entry => entry.Id == glyphId);
            var (x, y) = point;
            var reach = Math.Max(glyph.RefX, glyph.Width - glyph.RefX);
            var half = glyph.Height / 2;
            var (bx, by, bw, bh) = side switch
            {
                "left" => (x - reach, y - half, reach, glyph.Height),
                "right" => (x, y - half, reach, glyph.Height),
                "top" => (x - half, y - reach, glyph.Height, reach),
                _ => (x - half, y, glyph.Height, reach),
            };
            return new LabelRect { Relation = relationship, X = bx, Y = by, Width = bw, Height = bh };
        }

        // :1015 classRelationshipSceneFits
        bool ClassRelationshipSceneFits(ClassPlan candidate, JsMap<string, Box> boxes, double[] canvas, int? movedLabelIndex = null)
        {
            var (labels, markers) = (candidate.LabelPlacement.Labels, candidate.LabelPlacement.Markers);
            if (HasMarkerCapacityViolation(boxes, candidate)) return false;
            foreach (var relationship in routable)
            {
                var routed = candidate.PathFor(relationship);
                var points = routed.Points;
                if (points.Count < 2 || !RouteFitsCanvas(points, canvas) || !SvgPathAnalysis.SvgPathIsOrthogonal(routed.D)) return false;
                var (sx, sy) = points[0];
                var (tx, ty) = points[^1];
                if (Js.Hypot(sx - tx, sy - ty) < Layout.MinRelationshipLength) return false;
                var notation = NotationOf(relationship.Str("kind"));
                var glyphs = new List<LabelRect>();
                if (notation?.Start is { } start) glyphs.Add(RenderedGlyphBox(relationship, points[0], candidate.ConnectionEndpointSide(relationship, "source"), start));
                if (notation?.End is { } end) glyphs.Add(RenderedGlyphBox(relationship, points[^1], candidate.ConnectionEndpointSide(relationship, "target"), end));
                if (Geometry.CollectLabelCanvasOverflow(glyphs, canvas, 0).Count > 0) return false;
            }
            var typeBoxes = boxes.Values.ToList();
            var movedLabel = movedLabelIndex is null ? null : labels.Find(label => label.RelationIndex == movedLabelIndex);
            double Gap(LabelRect label, LabelRect? other = null) => movedLabel is not null && (label == movedLabel || other == movedLabel) ? 0 : -2;
            // A marker box's Id is the type its relationship end enters (upstream's `typeId`).
            if (markers.Any(marker => typeBoxes.Any(box => box.Id != marker.Id && Geometry.RectsOverlap(marker, box)))) return false;
            if (Geometry.CollectLabelCanvasOverflow(labels, canvas, 0).Count > 0
                || labels.Select((label, index) => (label, index)).Any(entry => typeBoxes.Any(box => Geometry.RectsOverlap(entry.label, box, Gap(entry.label)))
                    || markers.Any(box => Geometry.RectsOverlap(entry.label, box))
                    || labels.Skip(entry.index + 1).Any(other => Geometry.RectsOverlap(entry.label, other, Gap(entry.label, other))))) return false;
            var sink = ctx.Diagnostics;
            var endpointIds = new JsSet<string>();
            foreach (var id in boxes.Keys) endpointIds.Add(id);
            List<Pt> Points(JsonObject relationship) => candidate.PathFor(relationship).Points;
            var hasRouteProblems = sink.WithIsolatedRecording(() =>
                Geometry.CleanEndpointSideProblems(sink, routable, endpointIds, Points, "class", "relationships",
                    relationship => candidate.ConnectionEndpointSide(relationship, "source"),
                    relationship => candidate.ConnectionEndpointSide(relationship, "target")).Count > 0
                || Geometry.CleanFlowProblems(sink, routable, boxes.Values, Points, "class", "relationships", "type").Count > 0
                || Geometry.CleanCrossingProblems(sink, routable, endpointIds, Points, "class", "relationships", profile: gateProfile).Count > 0
                || Geometry.CleanCrossingProblems(sink, routable, endpointIds, Points, "class", "relationships", profile: gateProfile,
                    visiblePathFor: (points, _) => RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(points, 8)),
                    visibleCrossingFor: (left, right) => RouteCrossings.VisibleCrossings((CrossingPath)left, (CrossingPath)right, 1).FirstOrDefault()).Count > 0
                || Geometry.CleanAmbiguousCorridorProblems(sink, routable, endpointIds, Points, "class", "relationships", profile: gateProfile).Count > 0
                || Geometry.CleanRouteRhythmProblems(sink, routable, endpointIds, Points, "class", "relationships", gateProfile).Count > 0
                || Geometry.CleanLabelRouteClearanceProblems(sink, routable, movedLabel is not null && gateProfile != "showcase" ? [movedLabel] : labels,
                    endpointIds, Points, "class", "relationships", gateProfile, showcaseOnly: movedLabel is null).Count > 0);
            if (hasRouteProblems || !PinnedClassLabelsPreserved(candidate.PathFor, labels)) return false;
            if (gateProfile == "showcase"
                && Geometry.CollectArrowheadCollisions(routable
                    .Where(relation => NotationOf(relation.Str("kind"))?.End is not null && !candidate.BusPaths.Has(relation))
                    .Select(relation => new RoutedRelation(candidate.PathFor(relation).Points, relation))).Count > 0) return false;

            if (legendEntries.Count > 0)
            {
                var labelsByRelationship = new JsMap<JsonObject, LabelRect>();
                foreach (var label in labels) labelsByRelationship.Set(label.Relation, label);
                return LegendVisible(boxes, canvas, ClassLegendObstacles(candidate.PathFor, labelsByRelationship));
            }
            return true;
        }

        // :1077 canVerifyClassRepair
        bool CanVerifyClassRepair() =>
            discoverFixes && types.Count <= 24 && relationships.Count <= 48 && ClassRepairProbes() < maxClassRepairProbes;

        // :1082 compileRepairCandidate
        Scene? CompileRepairCandidate(RenderContext candidateCtx, int? movedLabelIndex = null)
        {
            var candidate = Compile(candidateCtx, discoverFixes: false);
            candidate.ValidateClassDiagram();
            return candidate.RepairSceneFits(movedLabelIndex)
                && PinnedClassLabelsPreserved(RouteForPinnedLabel(candidate.PathFor, candidate.routable), candidate.labelPlacement.Labels, candidate.relationships, movedLabelIndex)
                ? candidate : null;
        }

        // :1088 verifyClassChanges
        ProbeResult VerifyClassChanges(IReadOnlyList<RepairChange> changes, bool requireVisibleLegend = false, int? movedLabelIndex = null)
        {
            if (!CanVerifyClassRepair()) return default;
            exactEditProbes += 1;
            var probe = ReferenceRepair.ReferenceProbe(cd, "relationships", candidateCtx => CompileRepairCandidate(candidateCtx, movedLabelIndex),
                new ProbeOptions(ctx, gateProfile) { HasVisibleLegend = requireVisibleLegend || LegendVisible(), IncludeExactResult = true });
            return probe.Run(changes, (candidate, edits) => { ReferenceRepair.ApplyRepairChanges(candidate, edits); return true; });
        }

        // :1101 openClassCellFix
        (List<string> Fixes, ClassRepair? Repair) OpenClassCellFix(JsonObject type, int index, HashSet<string> occupied)
        {
            if (!CanVerifyClassRepair()) return ([], null);
            var typeRow = type.Num("row") ?? double.NaN;
            var typeCol = type.Num("col") ?? double.NaN;
            var open = new List<(int Row, int Col, double Distance)>();
            for (var row = 0; row <= 12; row += 1)
            {
                for (var col = 0; col <= 12; col += 1)
                {
                    if (occupied.Contains($"{row},{col}")) continue;
                    open.Add((row, col, Math.Abs(typeRow - row) + Math.Abs(typeCol - col)));
                }
            }
            Js.Sort(open, (a, b) => a.Distance != b.Distance ? a.Distance - b.Distance : a.Row != b.Row ? a.Row - b.Row : a.Col - b.Col);
            foreach (var (row, col, _) in open.Take(4))
            {
                var changes = new List<RepairChange>();
                foreach (var (field, value) in new[] { ("row", row), ("col", col) })
                {
                    if (type[field] is JsonValue current && current.GetValueKind() == JsonValueKind.Number && current.D() == value) continue;
                    changes.Add(new RepairChange(type.ContainsKey(field) ? "replace" : "add", $"/types/{N(index)}/{field}", value));
                }
                var (exact, verified) = VerifyClassChanges(changes);
                if (exact)
                {
                    return ([$"set /types/{N(index)}/row to {N(row)} and set /types/{N(index)}/col to {N(col)}"],
                        verified ? new ClassRepair("optional-type-grid-cell", changes, "If the authored grid cell placement is flexible, ") : null);
                }
            }
            return ([], null);
        }

        // :1128 verifiedClassEndpoints
        List<EndpointCandidate> VerifiedClassEndpoints(ReferenceIssue choices, List<Diagnostic> issues)
        {
            if (!CanVerifyClassRepair()) return [];
            var candidates = new List<EndpointCandidate>();
            var attempted = 0;
            foreach (var from in choices.From)
            {
                foreach (var to in choices.To)
                {
                    if (from == to) continue;
                    string EndpointValue(string endpoint) => endpoint == "from" ? from : to;
                    var changes = issues.Where(issue => !(issue.Evidence["unknownTypeId"] is JsonValue unknown
                            && unknown.GetValueKind() == JsonValueKind.String && unknown.GetValue<string>() == EndpointValue(Endpoint(issue))))
                        .Select(issue => RepairChange.Replace(issue.Path ?? "undefined", EndpointValue(Endpoint(issue)))).ToList();
                    if (changes.Count == 0) continue;
                    if (attempted == 4) return candidates;
                    attempted += 1;
                    var (exact, verified) = VerifyClassChanges(changes);
                    candidates.Add(new EndpointCandidate(from, to, changes, exact, verified));
                }
            }
            return candidates;
        }

        // :1147 addRelationshipRepairs
        void AddRelationshipRepairs(List<ReferenceIssue> referenceIssues)
        {
            if (referenceIssues.Count == 0 || !CanVerifyClassRepair()) return;
            var verifyReference = ReferenceRepair.ReferenceProbe(cd, "relationships", candidateCtx =>
            {
                exactEditProbes += 1;
                return CompileRepairCandidate(candidateCtx);
            }, new ProbeOptions(ctx, gateProfile) { HasVisibleLegend = LegendVisible() });
            var repeated = ReferenceRepair.AddReferenceBundles(cd, "types", [.. referenceIssues.SelectMany(entry => entry.Issues)],
                reference: issue => new ReferenceRepair.ReferenceSite(issue.Evidence.Str("unknownTypeId"),
                    VerifiedEvidence: id => new JsonObject { ["verifiedTypeIds"] = new JsonArray(id) }),
                role: "type", verifiedField: "verifiedTarget",
                verifyReference: (changes, mutate) => CanVerifyClassRepair() && verifyReference.Verify(changes, mutate),
                bundleDistinctIds: referenceIssues.Count > 1);
            // A single relationship edit cannot resolve a typo elsewhere. A repeated
            // typo on both ends of one relationship would create a self-relationship.
            if (repeated.Count > 0) return;
            foreach (var choices in referenceIssues)
            {
                var issues = choices.Issues;
                var results = VerifiedClassEndpoints(choices, issues);
                var candidates = results.Where(result => result.Exact).ToList();
                var fixes = candidates.Select(edits => string.Join(" and ", issues.Select(issue =>
                    $"set {issue.Path ?? "undefined"} to {Js.Stringify(JsonValue.Create(edits.Of(Endpoint(issue))))}"))).ToList();
                foreach (var issue in issues)
                {
                    var verifiedTypeIds = new JsSet<string>();
                    foreach (var edits in candidates) verifiedTypeIds.Add(edits.Of(Endpoint(issue)));
                    issue.Evidence["verifiedTypeIds"] = new JsonArray([.. verifiedTypeIds.Select(id => (JsonNode?)id)]);
                    if (issues.Count == 2)
                    {
                        issue.Evidence["verifiedPairs"] = new JsonArray([.. candidates.Select(edits =>
                            (JsonNode?)new JsonObject { ["from"] = edits.From, ["to"] = edits.To })]);
                    }
                    issue.SupportedFixes.AddRange(fixes);
                }
                var verified = results.FirstOrDefault(result => result.Verified);
                if (verified is not null && issues.All(issue => choices.Of(Endpoint(issue)).Count == 1))
                {
                    ReferenceRepair.AddVerifiedSceneRepair(cd, issues, "source-confirmed-reference", verified.Changes,
                        "If confirmed by the source model, ", issues);
                }
            }
        }

        // Busy sides can leave less room than a marker is tall. A bus uses a
        // shared trunk, so only ordinary relationship ends count separately (:882).
        bool HasMarkerCapacityViolation(JsMap<string, Box> boxes, ClassPlan candidate, Action<string, string, double, double, double>? reportViolation = null)
        {
            // A route can change sides after the initial placement. Count where it actually meets the type, including any
            // subsequent branch override.
            var counts = new JsMap<string, JsMap<string, double>>();
            void Add(string id, string side)
            {
                if (!counts.Has(id)) counts.Set(id, new());
                var sides = counts.Get(id)!;
                sides.Set(side, sides.Get(side) + 1);
            }
            foreach (var relationship in routable)
            {
                if (candidate.BusPaths.Has(relationship)) continue;
                Add(relationship.Str("from")!, candidate.ConnectionEndpointSide(relationship, "source"));
                Add(relationship.Str("to")!, candidate.ConnectionEndpointSide(relationship, "target"));
            }
            var violation = false;
            foreach (var (typeId, type) in boxes.Entries)
            {
                foreach (var (side, count) in counts.Get(typeId)?.Entries ?? [])
                {
                    if (count < 2) continue;
                    var extent = side is "left" or "right" ? type.Height : type.Width;
                    var spacing = Math.Min(PORT_SPACING, Math.Max(0, extent - PORT_INSET * 2) / (count - 1));
                    if (spacing >= MARKER_HEIGHT) continue;
                    if (reportViolation is null) return true;
                    reportViolation(typeId, side, count, spacing, extent);
                    violation = true;
                }
            }
            return violation;
        }

        // :1184 validateClassDiagram
        public void ValidateClassDiagram()
        {
            var problems = new List<string>();
            var details = new List<Diagnostic>();
            var labels = labelPlacement.Labels;
            var markers = labelPlacement.Markers;
            var checkReadability = gateProfile == "showcase";
            double? minimumSourceTextPx = checkReadability ? MinimumClassSourceTextPx(labels.Count) : null;
            void Fail(Diagnostic entry, ClassRepair? repair = null)
            {
                if (repair is not null) ReferenceRepair.AddVerifiedSceneRepair(cd, [entry], repair.Kind, repair.Changes, repair.Condition);
                problems.Add(entry.Message);
                details.Add(entry);
            }

            foreach (var duplicate in DiagnosticSink.DuplicateDeclarationDiagnostics("class", "types",
                cd["types"].AsArrayOrEmpty().Select(node => node.Str("id")).ToList(),
                id => $"Type ids must be unique; \"{S(id)}\" is declared twice.")) Fail(duplicate);
            // gridColumns / gridKey (:1098): `${row},${col}` over the floor and ceiling of a (half) column.
            static string GridKey(double row, double col) => $"{N(row)},{N(col)}";
            static double[] GridColumns(double col) => Math.Floor(col) == Math.Ceiling(col) || double.IsNaN(col) ? [Math.Floor(col)] : [Math.Floor(col), Math.Ceiling(col)];
            var cells = new JsMap<string, string>();
            var occupied = new HashSet<string>(StringComparer.Ordinal);   // lookup only
            foreach (var type in measuredTypes.Select(box => box.Source))
            {
                if (!PlacedByGrid(type)) continue;
                // ponytail: a non-number row prints "undefined" upstream, never an open cell's key; NaN is as unmatchable.
                foreach (var col in GridColumns(type.Num("col") ?? double.NaN)) occupied.Add(GridKey(type.Num("row") ?? double.NaN, col));
            }
            var index = -1;
            foreach (var type in measuredTypes.Select(box => box.Source))
            {
                index++;
                var typeId = S(type.Str("id"));
                if (PlacedByGrid(type))
                {
                    var row = type.Num("row");
                    var col = type.Num("col");
                    if (!(row is { } r && double.IsInteger(r)) || !(col is { } c && double.IsInteger(c * 2)))
                    {
                        problems.Add($"Type \"{typeId}\" needs grid row/col (col may be a half step, e.g. 1.5) or an absolute pos [x,y].");
                    }
                    else
                    {
                        // A half column straddles the two columns beside it.
                        var sharedCells = new List<(double Col, string OccupiedBy)>();
                        foreach (var column in GridColumns(c))
                        {
                            var key = GridKey(r, column);
                            if (cells.Has(key)) sharedCells.Add((column, cells.Get(key)!));
                            else cells.Set(key, typeId);
                        }
                        if (sharedCells.Count > 0)
                        {
                            var (sharedCol, occupiedBy) = sharedCells[0];
                            var (fixes, repair) = OpenClassCellFix(type, index, occupied);
                            Fail(Detail("class/shared-grid-cell",
                                $"Types \"{occupiedBy}\" and \"{typeId}\" share grid cell row {N(r)} col {N(sharedCol)}. Choose an open cell and preserve the relationship layout.",
                                new JsonObject { ["path"] = $"/types/{N(index)}/col", ["typeId"] = type["id"]?.DeepClone() },
                                new JsonObject
                                {
                                    ["sharedCells"] = new JsonArray([.. sharedCells.Select(cell =>
                                        (JsonNode?)new JsonObject { ["row"] = r, ["col"] = cell.Col, ["occupiedBy"] = cell.OccupiedBy })]),
                                },
                                fixes), repair);
                        }
                    }
                }
                var attributeNames = new JsSet<string>();
                foreach (var attribute in type["attributes"].AsArrayOrEmpty())
                {
                    var name = S(attribute.Str("name"));
                    if (attributeNames.Has(name)) problems.Add($"Type \"{typeId}\" declares attribute \"{name}\" twice.");
                    attributeNames.Add(name);
                }
                // Members wrap, but the title is one line: a box must be wide enough for it.
                var placed = types.Get(typeId);
                var needed = HeaderWidth(type);
                if (placed is not null && needed > placed.Width)
                {
                    var widthPath = $"/types/{N(index)}/width";
                    var fixes = new List<string>();
                    IReadOnlyList<RepairChange>? changes = null;
                    if (type.ContainsKey("width"))
                    {
                        IReadOnlyList<RepairChange> remove = [RepairChange.Remove(widthPath)];
                        var (removeExact, removeVerified) = VerifyClassChanges(remove);
                        if (removeExact) fixes.Add($"remove {widthPath}");
                        if (removeVerified) changes = remove;
                    }
                    IReadOnlyList<RepairChange> set = [new RepairChange(type.ContainsKey("width") ? "replace" : "add", widthPath, needed)];
                    var (exact, verified) = VerifyClassChanges(set);
                    if (exact) fixes.Add($"set {widthPath} to {N(needed)}");
                    if (verified) changes ??= set;
                    if (fixes.Count == 0) fixes.Add("Adjust the type width and surrounding layout to fit the title, or shorten a display-only title.");
                    Fail(Detail("class/title-text-capacity",
                        $"Type \"{typeId}\" title \"{S(type.Str("label"))}\" needs {N(needed)}px but the type is {N(placed.Width)}px wide. Preserve the title and adjust the width and surrounding layout together if needed.",
                        new JsonObject { ["path"] = widthPath, ["typeId"] = type["id"]?.DeepClone() },
                        new JsonObject { ["label"] = type["label"]?.DeepClone(), ["width"] = placed.Width, ["requiredWidth"] = needed },
                        fixes), changes is null ? null : new ClassRepair("optional-type-width", changes, "If the authored type widths are flexible, "));
                }
            }

            var needsScene = routable.Count > 0 || legendEntries.Count > 0;
            var canProbeScene = types.Count <= 24 && relationships.Count <= 48;
            var typeBoxes = types.Values.ToList();
            var finiteTypeGeometry = typeBoxes.All(box => Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height));
            var canProbeBoxSeparation = finiteTypeGeometry && types.Count <= 64 && (!needsScene || canProbeScene);
            // `new Map(measuredTypes.map(({ id }, index) => [id, index]))`: a repeated id keeps its last index.
            var typeIndexes = new JsMap<string, int>();
            for (var typeIndex = 0; typeIndex < measuredTypes.Count; typeIndex++) typeIndexes.Set(measuredTypes[typeIndex].Id, typeIndex);
            var fixedCanvas = meta["viewBox"] is JsonArray;
            if (fixedCanvas || gateProfile == "showcase")
            {
                foreach (var box in typeBoxes)
                {
                    if (!Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height)) continue;
                    var (left, top, right, bottom) = (Math.Max(0, -box.X), Math.Max(0, -box.Y),
                        Math.Max(0, box.X + box.Width - viewBox[0]), Math.Max(0, box.Y + box.Height - viewBox[1]));
                    if (!(left > EDGE_EPSILON || top > EDGE_EPSILON || right > EDGE_EPSILON || bottom > EDGE_EPSILON)) continue;
                    var typeIndex = typeIndexes.Get(box.Id);
                    var path = $"/types/{N(typeIndex)}{(measuredTypes[typeIndex].Source["pos"] is JsonArray ? "/pos" : "")}";
                    Fail(Detail("class/type-outside-canvas",
                        $"Type \"{box.Id}\" is clipped by the {(fixedCanvas ? "fixed " : "")}canvas.",
                        new JsonObject { ["typeId"] = box.Id, ["path"] = path },
                        new JsonObject
                        {
                            ["bounds"] = new JsonObject { ["x"] = box.X, ["y"] = box.Y, ["width"] = box.Width, ["height"] = box.Height },
                            ["overflow"] = new JsonObject { ["left"] = left, ["top"] = top, ["right"] = right, ["bottom"] = bottom },
                        },
                        ["Place the full type inside the canvas and revalidate its relationships."]));
                }
            }
            // `JSON.stringify(from < to ? [from, to] : [to, from])`: an unordered pair, compared by UTF-16 code unit.
            static (string?, string?) PairKey(string? from, string? to) => string.CompareOrdinal(from, to) < 0 ? (from, to) : (to, from);
            var connectedPairKeys = new HashSet<(string?, string?)>();   // lookup only
            var incidentByType = new JsMap<string, List<JsonObject>>();
            var pinnedTypeIds = new HashSet<string?>();                   // lookup only
            foreach (var relationship in relationships)
            {
                var (from, to) = (relationship.Str("from"), relationship.Str("to"));
                connectedPairKeys.Add(PairKey(from, to));
                if (relationship["via"] is JsonArray { Count: > 0 } || relationship["labelAt"] is JsonArray)
                {
                    pinnedTypeIds.Add(from);
                    pinnedTypeIds.Add(to);
                }
                if (!canProbeScene || !RenderableRelationship(relationship)) continue;
                foreach (var id in new[] { from!, to! })
                {
                    if (!incidentByType.Has(id)) incidentByType.Set(id, []);
                    incidentByType.Get(id)!.Add(relationship);
                }
            }
            bool Linked(string left, string right) => connectedPairKeys.Contains(PairKey(left, right));
            const int maxReportedOverlapPairs = 256;
            var totalOverlaps = 0;
            foreach (var type in types.Values)
            {
                foreach (var other in types.Values)
                {
                    if (string.CompareOrdinal(type.Id, other.Id) >= 0 || !Geometry.RectsOverlap(type, other, 0)) continue;
                    totalOverlaps += 1;
                    if (totalOverlaps > maxReportedOverlapPairs) continue;
                    var gap = Linked(type.Id, other.Id) ? Layout.MinRelationshipLength : 8;
                    var absoluteTypes = new[] { other, type }.Where(box => !PlacedByGrid(box.Source)).ToList();
                    var movableTypes = absoluteTypes.Where(box => !pinnedTypeIds.Contains(box.Id)).ToList();
                    var target = movableTypes.FirstOrDefault() ?? absoluteTypes.FirstOrDefault() ?? other;
                    var options = new List<Pt>();
                    var probePair = discoverFixes && canProbeBoxSeparation && movableTypes.Count > 0 && boxSeparationPairs < maxBoxSeparationPairs
                        && (!needsScene || ClassRepairProbes() < maxClassRepairProbes);
                    if (probePair) boxSeparationPairs += 1;
                    foreach (var moving in probePair ? movableTypes : [])
                    {
                        if (needsScene && ClassRepairProbes() >= maxClassRepairProbes) break;
                        var stationary = ReferenceEquals(moving, other) ? type : other;
                        var foreignSegments = routable
                            .Where(relationship => relationship.Str("from") != moving.Id && relationship.Str("to") != moving.Id)
                            .SelectMany(relationship => Geometry.PolylineSegments(PathFor(relationship).Points)).ToList();
                        bool Fits(Pt pos)
                        {
                            if (needsScene && ClassRepairProbes() >= maxClassRepairProbes) return false;
                            var (x, y) = pos;
                            var moved = new Box
                            {
                                Id = moving.Id, Source = moving.Source, Brand = moving.Brand,
                                X = x, Y = y, Width = moving.Width, Height = moving.Height, Cx = x + moving.Width / 2, Cy = y + moving.Height / 2,
                            };
                            var clearsObstacles = Geometry.IsFinitePoint(x, y) && x >= 0 && y >= 0
                                && (!fixedCanvas || (x + moved.Width <= viewBox[0] && y + moved.Height <= viewBox[1]))
                                && typeBoxes.All(box => ReferenceEquals(box, moving)
                                    || !Geometry.RectsOverlap(moved, box, Linked(moving.Id, box.Id) ? Layout.MinRelationshipLength : 8))
                                && !foreignSegments.Any(segment => Geometry.SegmentIntersectsRect(segment, moved, 2));
                            if (!clearsObstacles) return false;
                            return MoveClearsRelationships(moved, minimumSourceTextPx, needsScene);
                        }
                        options = Geometry.ComponentSeparationOptions(stationary, moving, gap).Select(option => option.Pos).Where(Fits).ToList();
                        if (options.Count == 0 && (incidentByType.Get(moving.Id)?.Any(relationship => relationship.Str("route") == "straight"
                            && relationship["via"] is not JsonArray { Count: > 0 }
                            && (relationship.Str("from") == stationary.Id || relationship.Str("to") == stationary.Id)) ?? false))
                        {
                            // `{ ...moving, x, y }` keeps the moving box's centre.
                            var aligned = new Box
                            {
                                Id = moving.Id, Source = moving.Source, Brand = moving.Brand,
                                X = stationary.Cx - moving.Width / 2, Y = stationary.Cy - moving.Height / 2,
                                Width = moving.Width, Height = moving.Height, Cx = moving.Cx, Cy = moving.Cy,
                            };
                            var separation = Geometry.ComponentSeparationOptions(stationary, aligned, gap);
                            var (right, below) = (separation[0], separation[1]);
                            options = new[]
                            {
                                new Pt(right.Pos.X, aligned.Y),
                                new Pt(aligned.X, below.Pos.Y),
                                new Pt(Math.Floor(stationary.X - moving.Width - gap), aligned.Y),
                                new Pt(aligned.X, Math.Floor(stationary.Y - moving.Height - gap)),
                            }.Where(Fits).ToList();
                        }
                        if (options.Count == 0)
                        {
                            options = new[]
                            {
                                new Pt(Math.Floor(stationary.X - moving.Width - gap), Js.Round(moving.Y)),
                                new Pt(Js.Round(moving.X), Math.Floor(stationary.Y - moving.Height - gap)),
                            }.Where(Fits).ToList();
                        }
                        if (options.Count > 0)
                        {
                            target = moving;
                            break;
                        }
                    }
                    var blockedBy = ReferenceEquals(target, other) ? type : other;
                    var path = $"/types/{N(typeIndexes.Get(target.Id))}/{(PlacedByGrid(target.Source) ? "row" : "pos")}";
                    var supportedFixes = options.Select(pos => $"set {path} to [{N(pos.X)}, {N(pos.Y)}]").ToList();
                    var message = $"Type \"{type.Id}\" overlaps type \"{other.Id}\"."
                        + (supportedFixes.Count > 0 ? $" Separate the boxes: {string.Join(" or ", supportedFixes)}."
                            : " Separate the boxes while preserving any authored route coordinates.");
                    Fail(Detail("class/type-overlap", message,
                        new JsonObject { ["path"] = path, ["typeId"] = target.Id },
                        new JsonObject
                        {
                            ["blockedBy"] = blockedBy.Id,
                            ["bounds"] = new JsonArray(target.X, target.Y, target.Width, target.Height),
                            ["minimumGap"] = gap,
                        },
                        supportedFixes));
                }
            }
            if (totalOverlaps > maxReportedOverlapPairs)
            {
                var omittedOverlapPairs = totalOverlaps - maxReportedOverlapPairs;
                Fail(Detail("class/type-overlap-summary",
                    $"{N(omittedOverlapPairs)} additional type overlap pairs omitted. Separate the affected types and validate again.",
                    new JsonObject(), new JsonObject { ["totalOverlaps"] = totalOverlaps, ["omittedOverlapPairs"] = omittedOverlapPairs }, []));
            }

            // classEndpointChoices (:1124): the default `.sort()` is UTF-16 code-unit order.
            List<string> ClassEndpointChoices(string? id) => id is not null && types.Has(id)
                ? [id]
                : [.. types.Keys.Where(typeId => ReferenceCandidates.OneEditAway(S(id), typeId)).Order(StringComparer.Ordinal).Take(3)];

            var referenceIssues = new List<ReferenceIssue>();
            for (var relationIndex = 0; relationIndex < relationships.Count; relationIndex++)
            {
                var relationship = relationships[relationIndex];
                var id = relationship["id"].Truthy() ? $" id \"{Js.PrimitiveString(relationship["id"])}\"" : "";
                var from = TypeOf(relationship.Str("from"));
                var to = TypeOf(relationship.Str("to"));
                if (from is null || to is null)
                {
                    // `Object.keys(cd.relationships[index])`: the authored key order decides which endpoint is reported first.
                    var unknown = ((JsonObject)cd["relationships"]![relationIndex]!).Select(pair => pair.Key)
                        .Where(field => field is "from" or "to" && TypeOf(relationship.Str(field)) is null).ToList();
                    var choices = new ReferenceIssue(ClassEndpointChoices(relationship.Str("from")), ClassEndpointChoices(relationship.Str("to")), []);
                    foreach (var field in unknown)
                    {
                        var evidence = new JsonObject
                        {
                            ["endpoint"] = field,
                            ["unknownTypeId"] = relationship[field]?.DeepClone(),
                            ["candidates"] = new JsonArray([.. choices.Of(field).Select(choice => (JsonNode?)choice)]),
                            ["verifiedTypeIds"] = new JsonArray(),
                        };
                        if (unknown.Count == 2) evidence["verifiedPairs"] = new JsonArray();
                        choices.Issues.Add(Detail("class/unknown-endpoint",
                            $"Relationship {N(relationIndex)}{id} references unknown type \"{S(relationship.Str(field))}\" in {field}. Confirm the intended type before editing.",
                            new JsonObject { ["path"] = $"/relationships/{N(relationIndex)}/{field}", ["relationshipIndex"] = relationIndex },
                            evidence, []));
                    }
                    referenceIssues.Add(choices);
                    foreach (var issue in choices.Issues) Fail(issue);
                    continue;
                }
                if (relationship.Str("from") == relationship.Str("to"))
                {
                    problems.Add($"Relationship {N(relationIndex)}{id} connects type \"{S(relationship.Str("from"))}\" to itself — describe the self-reference as a member type or in a card.");
                    continue;
                }
                Box fromBox = from, toBox = to;
                var fromKind = fromBox.Source.Str("kind");
                var toKind = toBox.Source.Str("kind");
                JsonObject KindEvidence()
                {
                    var evidence = new JsonObject { ["from"] = relationship["from"]?.DeepClone() };
                    if (fromBox.Source["kind"] is { } fk) evidence["fromKind"] = fk.DeepClone();
                    evidence["to"] = relationship["to"]?.DeepClone();
                    if (toBox.Source["kind"] is { } tk) evidence["toKind"] = tk.DeepClone();
                    return evidence;
                }
                // The hollow triangle claims a supertype; the claim has to agree with the
                // kinds, or the diagram states an impossible hierarchy.
                if (relationship.Str("kind") == "realization" && (toKind != "interface" || fromKind == "interface"))
                {
                    static bool Extendable(string? kind) => kind is "class" or "abstract";
                    var canExtend = (fromKind == "interface" && toKind == "interface") || (Extendable(fromKind) && Extendable(toKind));
                    IReadOnlyList<RepairChange> changes = [RepairChange.Replace($"/relationships/{N(relationIndex)}/kind", "inheritance")];
                    var verified = canExtend && VerifyClassChanges(changes).Verified;
                    Fail(Detail("class/realization-target",
                        $"Relationship {N(relationIndex)}{id} \"{S(relationship.Str("from"))}\" realizes \"{S(relationship.Str("to"))}\", but realization runs from a non-interface type to an interface (here {S(fromKind)} -> {S(toKind)}). Use inheritance for class-to-class or interface-to-interface extension.",
                        new JsonObject { ["path"] = $"/relationships/{N(relationIndex)}", ["relationshipIndex"] = relationIndex },
                        KindEvidence(),
                        ["Use kind \"inheritance\" for extension between two classes or two interfaces.", "Point the realization at the interface it implements."]),
                        verified ? new ClassRepair("source-confirmed-supertype", changes, "If the source confirms that these same endpoints express extension, ") : null);
                }
                if (relationship.Str("kind") == "inheritance" && (fromKind == "interface") != (toKind == "interface"))
                {
                    var canRealize = toKind == "interface";
                    var advice = canRealize
                        ? "Use realization if the source type implements the interface."
                        : "An interface cannot realize a class. Confirm the intended endpoints and relationship.";
                    IReadOnlyList<RepairChange> changes = [RepairChange.Replace($"/relationships/{N(relationIndex)}/kind", "realization")];
                    var (exact, verified) = canRealize ? VerifyClassChanges(changes) : default;
                    Fail(Detail("class/inheritance-kind",
                        $"Relationship {N(relationIndex)}{id} \"{S(relationship.Str("from"))}\" inherits from \"{S(relationship.Str("to"))}\" across an interface boundary ({S(fromKind)} -> {S(toKind)}). {advice}",
                        new JsonObject { ["path"] = $"/relationships/{N(relationIndex)}", ["relationshipIndex"] = relationIndex },
                        KindEvidence(),
                        exact ? [$"set /relationships/{N(relationIndex)}/kind to \"realization\""] : []),
                        verified ? new ClassRepair("source-confirmed-supertype", changes, "If the source confirms that this type implements the target interface, ") : null);
                }
                var routed = PathFor(relationship);
                var (start, end) = (routed.Points[0], routed.Points[^1]);
                var distance = Js.Hypot(end.X - start.X, end.Y - start.Y);
                if (distance < Layout.MinRelationshipLength)
                {
                    problems.Add($"Relationship {N(relationIndex)}{id} \"{S(relationship.Str("from"))}\" -> \"{S(relationship.Str("to"))}\" is too short ({N(Js.Round(distance))}px; minimum {N(Layout.MinRelationshipLength)}px) — place the types farther apart.");
                }
            }

            var cycle = GeneralizationCycle();
            if (cycle is not null)
            {
                Fail(Detail("class/inheritance-cycle",
                    $"Inheritance forms a cycle: {string.Join(" -> ", cycle.Select(id => $"\"{id}\""))}. A type cannot be its own supertype.",
                    new JsonObject { ["path"] = "/relationships", ["typeId"] = cycle[0] },
                    new JsonObject { ["cycle"] = new JsonArray([.. cycle.Select(id => (JsonNode?)id)]) },
                    ["Remove or reverse one inheritance relationship in the cycle."]));
            }

            HasMarkerCapacityViolation(types, plan, (typeId, side, count, spacing, extent) =>
            {
                Fail(Detail("layout/marker-capacity",
                    $"Type \"{typeId}\" shares its {side} side with {N(count)} relationship ends {N(Js.Round(spacing))}px apart, under the {N(MARKER_HEIGHT)}px a relationship marker needs, so the markers overlap. Spread the relationships across sides or place the related types so they arrive from different directions.",
                    new JsonObject { ["path"] = $"/types/{typeId}" },
                    new JsonObject
                    {
                        ["type"] = typeId, ["side"] = side, ["relationshipEnds"] = count, ["spacingPx"] = Js.Round(spacing),
                        ["markerHeightPx"] = MARKER_HEIGHT, ["sideExtentPx"] = extent,
                    },
                    ["Spread the relationships across sides with room.", "Move related types so they approach from different sides."]));
            });

            var sink = ctx.Diagnostics;
            var endpointIds = new JsSet<string>();
            foreach (var id in types.Keys) endpointIds.Add(id);
            problems.AddRange(Geometry.CleanEndpointSideProblems(sink, routable, endpointIds, PointsFor, "class", "relationships",
                relationship => ConnectionEndpointSide(relationship, "source"),
                relationship => ConnectionEndpointSide(relationship, "target"),
                routeHint: "keep automatic routing, or set truthful fromSide/toSide"));
            problems.AddRange(Geometry.CleanFlowProblems(sink, routable, types.Values, PointsFor, "class", "relationships", "type",
                routeHint: "adjust fromSide/toSide, set route/via, or move the type"));
            problems.AddRange(Geometry.CleanCrossingProblems(sink, routable, endpointIds, PointsFor, "class", "relationships",
                profile: gateProfile, routeHint: "move the types so unrelated relationships use separate corridors"));
            problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, routable, endpointIds, PointsFor, "class", "relationships",
                profile: gateProfile, routeHint: "give the relationships different sides, or move a type so their corridors differ"));
            problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, routable, endpointIds, PointsFor, "class", "relationships",
                gateProfile, routeHint: "widen layout.gapX/gapY so every turn has room to read"));

            List<Box> labelObstacles = [.. types.Values, .. markers];
            var remainingLabelProbes = 4;
            bool CanProbeLabel() => remainingLabelProbes > 0 && CanVerifyClassRepair();
            foreach (var rect in labels)
            {
                foreach (var type in types.Values)
                {
                    if (!Geometry.RectsOverlap(rect, type, -2)) continue;
                    var relationIndex = rect.RelationIndex!.Value;
                    var path = $"/relationships/{N(relationIndex)}";
                    var supportedFixes = new List<string>();
                    bool RepairFits(JsonObject edit)
                    {
                        if (!CanProbeLabel()) return false;
                        remainingLabelProbes -= 1;
                        // labelAt overrides offsets and segment selection. Leave every field outside this particular suggestion
                        // exactly as the author supplied it.
                        List<RepairChange> changes = [.. edit.Select(field => new RepairChange(rect.Relation.ContainsKey(field.Key) ? "replace" : "add",
                            $"{path}/{field.Key}", field.Value?.DeepClone()))];
                        if (!VerifyClassChanges(changes, movedLabelIndex: relationIndex).Verified) return false;
                        supportedFixes.Add(string.Join(" and ", changes.Select(change => $"set {change.Path} to {(change.Value is JsonArray at
                            ? $"[{string.Join(", ", at.Select(Js.PrimitiveString))}]" : Js.PrimitiveString(change.Value))}")));
                        return true;
                    }
                    var hint = finiteTypeGeometry
                        ? "\n" + Geometry.MeasureLabelObstacleFix(rect, rect.Lx!.Value, rect.Ly!.Value, type, "type", viewBox, labelObstacles,
                            strictObstacles: true, exactOnly: !CanProbeLabel(), repairFits: RepairFits).Message
                        : "";
                    Fail(Detail("layout/constraint",
                        $"Label \"{S(rect.Label)}\" overlaps type \"{type.Id}\" — adjust labelDx/labelDy/labelSegment or set labelAt.{hint}",
                        new JsonObject { ["path"] = path, ["relationshipIndex"] = relationIndex }, new JsonObject { ["typeId"] = type.Id }, supportedFixes));
                }
            }
            problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, routable, labels, endpointIds, PointsFor, "class", "relationships", gateProfile));

            if (problems.Count > 0)
            {
                AddRelationshipRepairs(referenceIssues);
                throw sink.ThrowDiagnosticProblems("Class diagram validation failed", problems, "layout/constraint",
                    new JsonObject { ["diagramType"] = "class" }, details, diagnostics =>
                    {
                        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
                        if (!finiteTypeGeometry || !CanVerifyClassRepair() || errors.Count == 0) return;
                        if (!fixedCanvas)
                        {
                            GridPlacement.OfferGridRepair(cd, "types", errors, changes => VerifyClassChanges(changes).Verified);
                            if (relationships.Count > 0 || errors.Count > 8 || !errors.All(error => error.Code == "class/type-outside-canvas"
                                && (error.Path ?? "undefined").EndsWith("/pos", StringComparison.Ordinal)
                                && (Evidence(error, "overflow", "left") > 0 || Evidence(error, "overflow", "top") > 0)
                                && Evidence(error, "overflow", "right") == 0 && Evidence(error, "overflow", "bottom") == 0)) return;
                            List<RepairChange> clamps = [.. errors.Select(error =>
                            {
                                var path = error.Path!;
                                var pos = cd["types"]![int.Parse(path.Split('/')[2], CultureInfo.InvariantCulture)].Arr("pos")!;
                                return RepairChange.Replace(path, new JsonArray([.. pos.Select(value =>
                                    value is JsonValue number && number.GetValueKind() == JsonValueKind.Number && number.D() < 0 ? JsonValue.Create(2d) : value?.DeepClone())]));
                            })];
                            if (VerifyClassChanges(clamps, legendEntries.Count > 0).Verified)
                            {
                                ReferenceRepair.AddVerifiedSceneRepair(cd, diagnostics, "optional-position-clamp", clamps,
                                    "If the negative positions are flexible, ", errors);
                            }
                            return;
                        }
                        if (errors.Any(error => error.Code != "class/type-outside-canvas"
                            || Evidence(error, "bounds", "x") < 0 || Evidence(error, "bounds", "y") < 0)) return;
                        var (nextWidth, nextHeight) = (viewBox[0], viewBox[1]);
                        foreach (var box in typeBoxes)
                        {
                            // Include the outer half of the type outline, which is wider for emphasis.
                            var margin = box.Source["emphasis"] is JsonValue emphasis && emphasis.GetValueKind() == JsonValueKind.True ? 1.2 : 1;
                            nextWidth = Math.Max(nextWidth, Math.Ceiling(box.X + box.Width + margin));
                            nextHeight = Math.Max(nextHeight, Math.Ceiling(box.Y + box.Height + margin));
                        }
                        if (legendEntries.Count > 0)
                        {
                            var footprint = Legend.LegendFootprint(legendEntries, Math.Max(1, nextWidth - Layout.Margin * 2));
                            if (footprint.MinWidth > nextWidth - Layout.Margin * 2)
                            {
                                nextWidth = Math.Ceiling(footprint.MinWidth + Layout.Margin * 2);
                                footprint = Legend.LegendFootprint(legendEntries, nextWidth - Layout.Margin * 2);
                            }
                            var clearTop = ContentBounds().MaxY + 8;
                            foreach (var obstacle in ClassLegendObstacles(PathFor, finalLabelRects))
                            {
                                clearTop = Math.Max(clearTop, (obstacle.Segment is { } segment
                                    ? Math.Max(segment.Start.Y, segment.End.Y)
                                    : obstacle.Rect!.Value.Y + obstacle.Rect.Value.Height) + 8);
                            }
                            nextHeight = Math.Max(nextHeight, Math.Ceiling(clearTop + LEGEND_BASELINE_GAP + footprint.ExtraHeight + 30));
                        }
                        IReadOnlyList<RepairChange> grow = [RepairChange.Replace("/meta/viewBox", new JsonArray(nextWidth, nextHeight))];
                        if (VerifyClassChanges(grow, legendEntries.Count > 0).Verified)
                        {
                            ReferenceRepair.AddVerifiedSceneRepair(cd, diagnostics, "optional-viewbox-size", grow, "If the canvas can grow, ", errors);
                        }
                    });
            }
        }

        // `error.evidence[key][field]` in a comparison: a missing value reads as NaN (every comparison false).
        static double Evidence(Diagnostic error, string key, string field) => error.Evidence.Obj(key).Num(field) ?? double.NaN;

        // :1876 repairSceneFits, on the scene's plan (`routeForPinnedLabel` changes nothing for a routable relationship).
        public bool RepairSceneFits(int? movedLabelIndex = null) =>
            types.Values.All(box => Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height)
                && box.X >= -EDGE_EPSILON && box.Y >= -EDGE_EPSILON
                && box.X + box.Width <= viewBox[0] + EDGE_EPSILON && box.Y + box.Height <= viewBox[1] + EDGE_EPSILON)
            && ClassRelationshipSceneFits(plan, types, viewBox, movedLabelIndex);

        public bool AutomaticGridFits() => routable.Count == relationships.Count
            && DesktopReadability.MeetsDesktopReadabilityFloor(viewBox[0], viewBox[1], MinimumClassSourceTextPx(labelPlacement.Labels.Count), READER_MINIMUM_TEXT_PX)
            && RepairSceneFits();

        public GridRoutes? InspectRoutes() => GridCrossings.InspectGridRoutes(edge => PathFor(edge).Points, relationships);

        // Keep a readable two-column stack as a fallback, but let the selector compare the remaining candidates at the same
        // crossing count.
        public int GridConflicts() => gateProfile == "showcase" && viewBox[1] > viewBox[0] && measuredTypes.Count >= 6
            && measuredTypes.All(type => type.Source.Num("col") <= 1) ? 1 : 0;

        // :1763 classLegendObstacles
        List<LegendObstacle> ClassLegendObstacles(Func<JsonObject, RoutedPath> routeFor, JsMap<JsonObject, LabelRect> labelsByRelationship) =>
            Legend.RelationshipLegendObstacles(routable,
                pointsFor: (relationship, _) => routeFor(relationship).Points,
                labelRectFor: (relationship, _) => labelsByRelationship.Get(relationship) is { } rect ? (Rect?)rect : null);

        // :1770 hasVisibleLegend
        bool LegendVisible(JsMap<string, Box>? boxes = null, double[]? canvas = null, List<LegendObstacle>? obstacles = null)
        {
            boxes ??= types;
            canvas ??= viewBox;
            obstacles ??= ClassLegendObstacles(PathFor, finalLabelRects);
            return legendEntries.Count > 0 && Legend.MeasureLegend(ctx.Diagnostics, legendEntries,
                LegendLayoutFor(canvas[0], canvas[1], obstacles, "hide", ContentBounds(boxes).MaxY)) is not null;
        }

        public bool HasVisibleLegend => LegendVisible();

        public JsonObject BuildLayoutReport()
        {
            // `{ mode: 'grid', origin, …, ...cd.layout }`
            var layout = grid.ToJson();
            foreach (var (key, value) in cd["layout"] as JsonObject ?? []) layout[key] = value?.DeepClone();
            var report = new JsonObject
            {
                ["ok"] = true,
                ["diagram_type"] = "class",
                ["viewBox"] = meta["viewBox"] is JsonArray authored ? authored.DeepClone() : new JsonArray(viewBox[0], viewBox[1]),
                ["layout"] = layout,
            };
            if (sizing is not null) report["replay"] = sizing;
            foreach (var (key, value) in SceneReport().ToList()) report[key] = value?.DeepClone();
            return report;
        }

        JsonObject SceneReport() => new()
        {
            ["routedOverlapProbes"] = routedOverlapProbes,
            ["boxSeparationPairs"] = boxSeparationPairs,
            ["types"] = new JsonArray([.. types.Values.Select(type =>
            {
                var box = new JsonObject();
                if (type.Source["id"] is { } id) box["id"] = id.DeepClone();
                if (type.Source["label"] is { } label) box["label"] = label.DeepClone();
                if (type.Source["kind"] is { } kind) box["kind"] = kind.DeepClone();
                box["x"] = Js.Round(type.X);
                box["y"] = Js.Round(type.Y);
                box["width"] = type.Width;
                box["height"] = type.Height;
                if (type.Source.Num("row") is { } row && double.IsInteger(row)) box["row"] = row;
                if (type.Source.Num("col") is { } col && double.IsInteger(col * 2)) box["col"] = col;
                return (JsonNode?)box;
            })]),
            ["relationships"] = new JsonArray([.. routable.Select(relationship =>
            {
                Pt? labelAt = relationship["labelAt"].Truthy() && relationship["labelAt"] is JsonArray at ? new Pt(Elem(at, 0), Elem(at, 1)) : null;
                var path = LayoutReport.ConnectionPath(relationship, PathFor(relationship).Points, labelAt);
                path["kind"] = relationship["kind"]?.DeepClone();
                return (JsonNode?)path;
            })]),
        };

        // ---- Rendering -----------------------------------------------------------------
        // A member reads like a signature in an editor: the visibility glyph and every
        // type annotation are quiet, so the names carry the row.
        static string Punctuated(string? text)
        {
            var sb = new StringBuilder();
            foreach (var mark in Utils.Esc(text))
            {
                if (mark is '(' or ')' or ',') sb.Append("<tspan class=\"t-muted cl-punct\">").Append(mark).Append("</tspan>");
                else sb.Append(mark);
            }
            return sb.ToString();
        }

        static readonly Regex VisibilityGlyphPattern = new("^([+#~-]) ", RegexOptions.ECMAScript | RegexOptions.CultureInvariant);

        static string MemberSpans(string text, bool first)
        {
            var out_ = new StringBuilder();
            var rest = text;
            // A continuation line with no annotation of its own is the rest of a type
            // (`PaymentProcessor>`), so it is set like the start of that type.
            if (!first && !rest.Contains(':') && !rest.StartsWith(')')) return $"<tspan class=\"t-muted cl-type-ref\">{Utils.Esc(rest)}</tspan>";
            var glyph = first ? VisibilityGlyphPattern.Match(rest) : null;
            if (glyph is { Success: true })
            {
                out_.Append($"<tspan class=\"t-muted cl-vis cl-vis-{S(VisibilityClass(glyph.Groups[1].Value))}\">{Utils.Esc(glyph.Groups[1].Value)}</tspan> ");
                rest = rest[2..];
            }
            var last = 0;
            for (var i = 0; i < rest.Length; i += 1)
            {
                if (rest[i] != ':') continue;
                var spaceEnd = i + 1;
                while (spaceEnd < rest.Length && Js.IsSpace(rest[spaceEnd])) spaceEnd += 1;
                var typeEnd = spaceEnd;
                while (typeEnd < rest.Length && rest[typeEnd] is not (',' or '(' or ')')) typeEnd = SkipQuoted(rest, typeEnd) + 1;
                if (typeEnd == spaceEnd) continue;
                out_.Append($"{Punctuated(rest[last..i])}<tspan class=\"t-muted cl-punct\">:</tspan>{Utils.Esc(rest[(i + 1)..spaceEnd])}<tspan class=\"t-muted cl-type-ref\">{Utils.Esc(rest[spaceEnd..typeEnd])}</tspan>");
                last = typeEnd;
                i = typeEnd - 1;
            }
            return out_.Append(Punctuated(rest[last..])).ToString();
        }

        // The visibility glyph is set as a chip in its own column, like a key badge in an ERD.
        static string VisibilityChip(string glyph, double x, double baseline)
        {
            var kind = S(VisibilityClass(glyph));
            return $"<rect x=\"{N(x)}\" y=\"{N(baseline - 10.5)}\" width=\"{N(VIS_CHIP)}\" height=\"{N(VIS_CHIP)}\" rx=\"4\" class=\"cl-vis-chip cl-vis-{kind}\"/><text x=\"{N(x + VIS_CHIP / 2)}\" y=\"{N(baseline)}\" class=\"t-muted cl-vis cl-vis-{kind}\" font-size=\"{N(Layout.MemberFont)}\" text-anchor=\"middle\">{Utils.Esc(glyph)}</text>";
        }

        static (string Left, string? Right) MemberColumns(JsonObject member, string kind)
        {
            if (kind == "attributes") return (Punctuated(member.Str("name")), AttributeTypeText(member));
            var parameters = member["parameters"].Truthy()
                ? string.Concat(SplitKeepingCommas(Js.PrimitiveString(member["parameters"])).Select(entry =>
                {
                    var (part, isDelimiter) = entry;
                    if (isDelimiter) return $"<tspan class=\"t-muted cl-punct\">,</tspan>{Utils.Esc(part[1..])}";
                    var colon = FindColonOutsideQuotes(part);
                    return colon != -1
                        ? $"<tspan class=\"cl-param\">{Utils.Esc(part[..colon])}</tspan><tspan class=\"t-muted cl-punct\">:</tspan><tspan class=\"t-muted cl-type-ref\">{Utils.Esc(part[(colon + 1)..])}</tspan>"
                        : $"<tspan class=\"cl-param\">{Utils.Esc(part)}</tspan>";
                }))
                : "";
            return ($"{Utils.Esc(member.Str("name"))}<tspan class=\"t-muted cl-punct\">(</tspan>{parameters}<tspan class=\"t-muted cl-punct\">)</tspan>",
                member["returns"].Truthy() ? Js.PrimitiveString(member["returns"]) : null);
        }

        string RenderMembers(Box type)
        {
            var top = type.Y + HeaderHeight(type.Source);
            var stripe = 0;
            var diffGutter = TypeDiffGutter(type.Source);
            var blocks = new List<string>();
            foreach (var compartment in Compartments(type.Source, type.Width))
            {
                var rule = $"<line x1=\"{N(type.X)}\" y1=\"{N(top)}\" x2=\"{N(type.X + type.Width)}\" y2=\"{N(top)}\" class=\"cl-rule\" stroke-width=\"1\"/>";
                double line = 0;
                var rows = new List<string>();
                foreach (var (member, _, lines) in compartment.Rows)
                {
                    var style = string.Join("; ", new[]
                    {
                        member["static"].Truthy() ? "text-decoration: underline" : "",
                        member["abstract"].Truthy() ? "font-style: italic" : "",
                    }.Where(Truthy));
                    var styleAttr = style.Length > 0 ? $" style=\"{style}\"" : "";
                    var rowTop = top + Layout.CompartmentPad + line * Layout.RowH;
                    var zebra = stripe++ % 2 == 1
                        ? $"<rect x=\"{N(type.X + 4)}\" y=\"{N(rowTop + 1)}\" width=\"{N(type.Width - 8)}\" height=\"{N(lines.Count * Layout.RowH - 2)}\" rx=\"4\" class=\"cl-zebra\"/>"
                        : "";
                    var glyph = member["visibility"].Truthy() ? VisibilityGlyph(S(member.Str("visibility"))) ?? "" : "";   // `undefined` is falsy: no chip
                    var x0 = type.X + Layout.PadX + diffGutter;
                    var chip = glyph.Length > 0 ? VisibilityChip(glyph, x0, rowTop + Layout.RowH - 5) : "";
                    var textX = glyph.Length > 0 ? x0 + VIS_CHIP + VIS_GAP : x0;
                    var itemAttrs = ChangeMarks.ChangeItemAttrs(member);
                    var rowBadge = ChangeMarks.RenderChangeBadge(member, type.X + Layout.PadX + 7, rowTop + Layout.RowH - 9, "row", Layout.MemberChangeBadgeFont);
                    string WrapRow(string content) => itemAttrs != "" ? $"<g data-class-row=\"\"{itemAttrs}>{content}{rowBadge}</g>" : content;
                    if (lines.Count == 1)
                    {
                        var baseline = top + Layout.CompartmentPad + (line += 1) * Layout.RowH - 5;
                        var (left, right) = MemberColumns(member, compartment.Kind);
                        var typeText = right is not null
                            ? $"<text data-detail=\"context\" x=\"{N(type.X + type.Width - Layout.PadX)}\" y=\"{N(baseline)}\" class=\"t-muted cl-member cl-type-ref\" font-size=\"{N(Layout.MemberFont)}\" text-anchor=\"end\"{styleAttr}>{Utils.Esc(right)}</text>"
                            : "";
                        rows.Add(WrapRow($"{zebra}{chip}<text data-detail=\"context\" data-class-member=\"{compartment.Kind}\" x=\"{N(textX)}\" y=\"{N(baseline)}\" class=\"t-primary cl-member\" font-size=\"{N(Layout.MemberFont)}\"{styleAttr}>{left}</text>{typeText}"));
                        continue;
                    }
                    var rendered = new List<string>();
                    for (var index = 0; index < lines.Count; index++)
                    {
                        var entry = lines[index];
                        var baseline = top + Layout.CompartmentPad + (line += 1) * Layout.RowH - 5;
                        var text = index > 0 || glyph.Length == 0 ? entry.Text : entry.Text.Length >= 2 ? entry.Text[2..] : "";
                        var x = index > 0 || glyph.Length == 0 ? x0 + (glyph.Length > 0 ? VIS_CHIP + VIS_GAP - 2 * MEMBER_ADVANCE : 0) + entry.Indent * MEMBER_ADVANCE : textX;
                        var continued = index > 0 ? " data-class-continuation=\"\"" : "";
                        rendered.Add($"{(index > 0 ? "" : $"{zebra}{chip}")}<text data-detail=\"context\" data-class-member=\"{compartment.Kind}\"{continued} x=\"{N(x)}\" y=\"{N(baseline)}\" class=\"t-primary cl-member\" font-size=\"{N(Layout.MemberFont)}\"{styleAttr}>{MemberSpans(text, index == 0)}</text>");
                    }
                    if (itemAttrs != "") rows.Add(WrapRow(string.Concat(rendered)));
                    else rows.AddRange(rendered);
                }
                top += line * Layout.RowH + Layout.CompartmentPad * 2;
                blocks.Add($"          <g data-detail=\"context\" data-class-compartment=\"{compartment.Kind}\">\n            {rule}\n            {string.Join("\n            ", rows)}\n          </g>");
            }
            return string.Join("\n", blocks);
        }

        string RenderType(Box type)
        {
            var source = type.Source;
            var kind = source.Str("kind");
            var tone = KIND_TONE.FirstOrDefault(entry => entry.Kind == kind).Tone ?? "backend";
            var header = HeaderHeight(source);
            var stereotype = Stereotype(kind);
            var kindLabel = ctx.Locale.Translate(locale, $"node.context.class.{S(kind)}");
            var passport = new JsonObject();
            if (source["kind"] is { } kindNode) passport["kind"] = kindNode.DeepClone();
            if (source["sublabel"] is { } sublabel) passport["sublabel"] = sublabel.DeepClone();
            passport["context"] = kindLabel;
            var cx = type.X + type.Width / 2;
            var headerTop = type.Y + Growth(source) / 2;
            var nameY = headerTop + (stereotype is not null ? 34 : 22);
            var badgeX = type.X + Layout.PadX;
            var badgeY = headerTop + (stereotype is not null ? 14 : 9);
            var italic = kind == "abstract" ? " font-style=\"italic\"" : "";
            const double r = 8;
            var label = S(source.Str("label"));
            var letter = kind is { Length: > 0 } ? char.ToUpperInvariant(kind[0]).ToString() : "";
            // The source-evidence badge holds the top-right corner, so the change badge keeps clear of it.
            var badgePos = ChangeMarks.NodeChangeBadgePos(type, rx: r, rightInset: ctx.SourceEvidence.Obj("nodes").Arr(type.Id) is { Count: > 0 } ? 28 : 0);
            var changeBadge = ChangeMarks.RenderChangeBadge(source, badgePos.X, badgePos.Y);
            return $"        <g {SvgAttrs.FocusNodeAttrs(type.Id, label, passport, locale, ctx)}{TypeChangeAttrs(type)} data-class-kind=\"{Utils.Esc(kind)}\" class=\"cl-hue-{tone}\">\n"
                + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
                + $"          <rect x=\"{N(type.X)}\" y=\"{N(type.Y)}\" width=\"{N(type.Width)}\" height=\"{N(type.Height)}\" rx=\"{N(r)}\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(type.X)}\" y=\"{N(type.Y)}\" width=\"{N(type.Width)}\" height=\"{N(type.Height)}\" rx=\"{N(r)}\" class=\"c-{tone} cl-type\"{SvgAttrs.AnimateAttr(meta, "node", typeSteps.Has(type.Id) ? typeSteps.Get(type.Id) : null)} stroke-width=\"1.2\"/>\n"
                + $"          <path class=\"cl-header c-{tone}\" stroke=\"none\" d=\"M {N(type.X + r)} {N(type.Y)} H {N(type.X + type.Width - r)} A {N(r)} {N(r)} 0 0 1 {N(type.X + type.Width)} {N(type.Y + r)} V {N(type.Y + header)} H {N(type.X)} V {N(type.Y + r)} A {N(r)} {N(r)} 0 0 1 {N(type.X + r)} {N(type.Y)} Z\"/>\n"
                + $"          <path class=\"cl-cap\" d=\"M {N(type.X + 12)} {N(type.Y + 1.4)} H {N(type.X + type.Width - 12)}\" stroke-width=\"2.6\" stroke-linecap=\"round\" fill=\"none\"/>\n"
                + "          <g aria-hidden=\"true\" class=\"cl-badge\">\n"
                + $"            <rect x=\"{N(badgeX)}\" y=\"{N(badgeY)}\" width=\"{N(BADGE_SIZE)}\" height=\"{N(BADGE_SIZE)}\" rx=\"{N(BADGE_SIZE * 0.3)}\" class=\"cl-badge-chip\"/>\n"
                + $"            <text x=\"{N(badgeX + BADGE_SIZE / 2)}\" y=\"{N(badgeY + BADGE_SIZE / 2 + 3.5)}\" class=\"t-{tone} cl-badge-letter\" font-size=\"10\" font-weight=\"800\" text-anchor=\"middle\">{Utils.Esc(letter)}</text>\n"
                + "          </g>\n"
                + $"          {(stereotype is not null ? $"<text x=\"{N(cx)}\" y=\"{N(headerTop + 16)}\" class=\"t-muted cl-stereotype\" font-size=\"{N(Layout.StereotypeFont)}\" text-anchor=\"middle\">{Utils.Esc(stereotype)}</text>" : "")}\n"
                + $"          <text data-node-label=\"\" x=\"{N(cx)}\" y=\"{N(nameY)}\" class=\"t-primary\" font-size=\"{N(Layout.NameFont)}\" font-weight=\"700\" text-anchor=\"middle\"{italic}>{Utils.Esc(label)}</text>\n"
                + $"{RenderMembers(type)}{(changeBadge != "" ? $"\n          {changeBadge}" : "")}\n"
                + "        </g>";
        }

        // markerAttrs (:1715-1721): a legend swatch passes its kind (no suffix); a relationship passes itself.
        static string MarkerAttrs(string? kind, JsonObject? relationship = null, bool reversed = false)
        {
            var suffix = ChangeMarks.IsChangeMarked(relationship) ? $"-{relationship.Str("change")}" : "";
            var notation = NotationOf(kind)!;
            if (reversed) return $" marker-start=\"url(#cl-{notation.End}-start{suffix})\"";
            return $"{(notation.Start is not null ? $" marker-start=\"url(#cl-{notation.Start}{suffix})\"" : "")}{(notation.End is not null ? $" marker-end=\"url(#cl-{notation.End}{suffix})\"" : "")}";
        }

        static string RelationshipClass(string? kind) => $"a-default cl-relationship{(NotationOf(kind)!.Dashed ? " cl-dashed" : "")}";

        string RenderMarkerDefs()
        {
            var used = new JsSet<string>();
            foreach (var relationship in relationships)
            {
                var notation = NotationOf(relationship.Str("kind"));
                var suffix = ChangeMarks.IsChangeMarked(relationship) ? $"-{relationship.Str("change")}" : "";
                if (notation?.End is { } end) used.Add($"{end}{suffix}");
                if (notation?.Start is { } start) used.Add($"{start}{suffix}");
            }
            // Fixed upstream defect (docs/deviations.md): upstream iterates the busPaths Map itself (:355), whose entries are
            // [relationship, points] pairs, so the suffix is always '' and a changed bus member's `cl-triangle-start-<change>`
            // is never defined. The port reads each bus relationship.
            foreach (var relationship in busPaths.Keys)
                used.Add($"triangle-start{(ChangeMarks.IsChangeMarked(relationship) ? $"-{relationship.Str("change")}" : "")}");
            // Fixed upstream defect (docs/deviations.md): a legend swatch draws its kind's plain marker (`cl-open`, ...), which
            // upstream defines only when an unmarked relationship of that kind uses it. When every relationship of the kind is
            // change-marked, or `legend.mode: all` shows a kind no relationship has, the swatch's marker is undefined. The port
            // defines it.
            // ponytail: covers every entry, also one the legend later drops as unfit (an unused definition, nothing drawn).
            foreach (var entry in legendEntries)
            {
                if (NotationOf(entry.Kind) is not { } notation) continue;   // change entries draw their own swatch
                if (notation.End is { } end) used.Add(end);
                if (notation.Start is { } start) used.Add(start);
            }
            var markup = GLYPH.SelectMany(glyph => new[] { "", "-added", "-modified", "-removed" }
                    .Where(suffix => used.Has($"{glyph.Id}{suffix}")).Select(suffix => (glyph, suffix))).Select(entry =>
                $"          <marker id=\"cl-{entry.glyph.Id}{entry.suffix}\" markerWidth=\"{N(entry.glyph.Width)}\" markerHeight=\"{N(entry.glyph.Height)}\" refX=\"{N(entry.glyph.RefX)}\" refY=\"{N(entry.glyph.RefY)}\" orient=\"{entry.glyph.Orient ?? "auto"}\" markerUnits=\"userSpaceOnUse\" class=\"{(entry.suffix != "" ? $"cl-marker cl-marker{entry.suffix}" : "cl-marker")}\" stroke-width=\"1.5\" stroke-linejoin=\"round\">\n"
                + $"            {entry.glyph.Body}\n"
                + "          </marker>").ToList();
            return markup.Count > 0 ? $"\n          <!-- UML relationship markers -->\n{string.Join("\n", markup)}" : "";
        }

        // Bus members share their trunk and bus, so each is drawn starting at the
        // supertype: the overlapping stretches then begin at one point and their dash
        // patterns coincide instead of beating into a smeared line.
        string RenderRelationshipPath(JsonObject relationship, int index)
        {
            var routed = PathFor(relationship);
            var reversed = busPaths.Has(relationship);
            var d = reversed ? Geometry.RoundedPath(routed.Points.AsEnumerable().Reverse().ToList(), 8) : routed.D;
            var bus = reversed ? $" data-class-bus=\"{Utils.Esc(relationship.Str("to"))}\" data-motion-path=\"{Utils.Esc(routed.D)}\"" : "";
            var kind = relationship.Str("kind");
            return $"        <path {SvgAttrs.FocusEdgeAttrs(S(relationship.Str("from")), S(relationship.Str("to")), relationship.Str("label"), N(index), relationship.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, relationship)} data-class-relationship=\"{S(kind)}\"{bus} data-composition-points=\"{Geometry.RoutePointsValue(routed.Points)}\" d=\"{d}\" class=\"{RelationshipClass(kind)}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"1.5\"{MarkerAttrs(kind, relationship, reversed)}/>";
        }

        string RenderRelationshipLabel(JsonObject relationship, int index)
        {
            if (finalLabelRects.Get(relationship) is not { } box) return "";
            var (lx, ly) = (box.Lx!.Value, box.Ly!.Value);
            return $"        <g data-detail=\"context\" {SvgAttrs.FocusEdgeAttrs(S(relationship.Str("from")), S(relationship.Str("to")), relationship.Str("label"), N(index), relationship.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, relationship)} data-class-relationship=\"{S(relationship.Str("kind"))}\">\n"
                + $"          <rect x=\"{N(box.X)}\" y=\"{N(box.Y)}\" width=\"{N(box.Width)}\" height=\"{N(box.Height)}\" rx=\"{N(box.Height / 2)}\" class=\"c-mask cl-label-box\"/>\n"
                + $"          <text x=\"{N(lx)}\" y=\"{N(ly)}\" class=\"t-muted\" font-size=\"{N(labelFont)}\" text-anchor=\"middle\">{ChangeMarks.RenderChangeEdgePrefix(relationship)}{Utils.Esc(relationship.Str("label"))}</text>\n"
                + "        </g>";
        }

        // A swatch is a short relationship drawn in the same notation: dash, line, and
        // the marker at the end it belongs to.
        static string LegendSwatch(LegendEntry entry)
        {
            if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } changeSwatch) return changeSwatch;
            var y = entry.Baseline - 4;
            var x0 = entry.X + 2;
            var x1 = entry.X + LEGEND_SWATCH - 2;
            var hit = $"<rect class=\"cl-legend-hit\" tabindex=\"0\" role=\"img\" aria-label=\"{Utils.Esc(entry.Label)}\" x=\"{N(entry.X - 6)}\" y=\"{N(entry.Baseline - 15)}\" width=\"{N(entry.Width + 12)}\" height=\"22\" rx=\"11\"/>";
            return $"{hit}<path d=\"M {N(x0)} {N(y)} L {N(x1)} {N(y)}\" class=\"{RelationshipClass(entry.Kind)}\" stroke-width=\"1.5\"{MarkerAttrs(entry.Kind)}/>";
        }

        // renderLegend (:1776)
        string RenderLegend()
        {
            var obstacles = ClassLegendObstacles(PathFor, finalLabelRects);
            bool CanRemoveViewBox() => ctx.Diagnostics.WithIsolatedRecording(() =>
            {
                var autoCanvas = AutoViewBox(types);
                var autoPlan = new ClassPlan(this, types, autoCanvas);
                return ClassRelationshipSceneFits(autoPlan, types, autoCanvas)
                    && DesktopReadability.PredictedFixedWidthOverflow(autoCanvas[0], autoCanvas[1], "intrinsic-height", "class") is null
                    && (gateProfile != "showcase"
                        || DesktopReadability.MeetsDesktopReadabilityFloor(autoCanvas[0], autoCanvas[1],
                            MinimumClassSourceTextPx(autoPlan.LabelPlacement.Labels.Count), READER_MINIMUM_TEXT_PX));
            });
            var layout = LegendLayoutFor(viewBox[0], viewBox[1], obstacles, canRemoveViewBox: discoverFixes ? CanRemoveViewBox : null) with
            {
                FixedMinimumTextPx = meta["viewBox"].Truthy() ? MinimumClassSourceTextPx(labelPlacement.Labels.Count) : null,
                OnFixedLegendFailure = (diagnostic, measured, _) =>
                {
                    if (!CanVerifyClassRepair()) return diagnostic;
                    ReferenceRepair.AddFixedLegendRepair(cd, diagnostic, measured,
                        changes => VerifyClassChanges(changes, requireVisibleLegend: true).Verified);
                    return diagnostic;
                },
            };
            return Legend.RenderLegend(ctx, legendEntries, layout, LegendSwatch, locale);
        }

        public string RenderSvg()
        {
            // Like the ERD, an automatic canvas lets the reader scroll a tall model
            // instead of shrinking member rows past legibility.
            var readerFit = meta["viewBox"].Truthy() ? "" : " data-reader-fit=\"intrinsic-height\" data-reader-min-text=\"7.5\"";
            var hueRules = new JsSet<string>();
            foreach (var (_, tone) in KIND_TONE) hueRules.Add(tone);
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" {SvgAttrs.SvgRootAttrs(ctx)} data-class-ui=\"\"{readerFit}>\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "class")).Append('\n');
            sb.Append(Utils.RenderDefinitions(RenderMarkerDefs())).Append('\n');
            sb.Append("        <style>\n");
            sb.Append("          svg[data-class-ui] .cl-zebra { fill: color-mix(in srgb, var(--cl-hue) 6%, transparent); }\n");
            sb.Append("          svg[data-class-ui] .cl-param { fill: color-mix(in srgb, var(--text) 72%, var(--text-muted)); }\n");
            sb.Append(string.Join("\n", hueRules.Select(tone => $"          svg[data-class-ui] .cl-hue-{tone} {{ --cl-hue: var(--{tone}-stroke); }}"))).Append('\n');
            sb.Append("          svg[data-class-ui] .cl-type { fill: var(--mask); stroke: color-mix(in srgb, var(--cl-hue) 46%, var(--lane-stroke)); }\n");
            sb.Append("          svg[data-class-ui] [data-class-kind=\"abstract\"] .cl-type { stroke-dasharray: 5 3; stroke: color-mix(in srgb, var(--cl-hue) 64%, var(--lane-stroke)); }\n");
            sb.Append("          svg[data-class-ui] .cl-header { stroke: none; }\n");
            sb.Append("          svg[data-class-ui] .cl-cap { stroke: var(--cl-hue); pointer-events: none; }\n");
            sb.Append("          svg[data-class-ui] .cl-badge-chip { fill: var(--cl-hue); }\n");
            sb.Append("          svg[data-class-ui] .cl-badge-letter { fill: var(--mask); }\n");
            sb.Append("          svg[data-class-ui] .cl-stereotype { fill: var(--text-muted); letter-spacing: .04em; }\n");
            sb.Append("          svg[data-class-ui] .cl-rule { stroke: color-mix(in srgb, var(--cl-hue) 22%, var(--lane-stroke)); }\n");
            sb.Append("          svg[data-class-ui] .cl-vis { font-weight: 700; }\n");
            sb.Append("          svg[data-class-ui] .cl-vis-chip { fill: color-mix(in srgb, var(--text) 6%, transparent); }\n");
            sb.Append("          svg[data-class-ui] .cl-type-ref { fill: var(--text-muted); }\n");
            sb.Append("          svg[data-class-ui] .cl-punct { fill: var(--text-muted); opacity: .8; }\n");
            sb.Append("          svg[data-class-ui] .cl-label-box { stroke: var(--lane-stroke); stroke-width: .8; }\n");
            sb.Append("          svg[data-class-ui] .cl-member { font-family: 'JetBrains Mono', ui-monospace, SFMono-Regular, Menlo, Consolas, 'DejaVu Sans Mono', 'Liberation Mono', 'Noto Sans Mono CJK SC', 'PingFang SC', 'Microsoft YaHei', monospace; }\n");
            sb.Append("          svg[data-class-ui] .cl-dashed { stroke-dasharray: 6 4; }\n");
            sb.Append("          svg[data-class-ui] .cl-marker { stroke: var(--arrow); }\n");
            sb.Append("          svg[data-class-ui] .cl-marker-hollow { fill: var(--mask); }\n");
            sb.Append("          svg[data-class-ui] .cl-marker-filled { fill: var(--arrow); }\n");
            sb.Append("          svg[data-class-ui] .cl-legend-hit { fill: transparent; transition: fill .15s; }\n");
            sb.Append("          svg[data-class-ui] .cl-legend-hit:focus { outline: none; }\n");
            sb.Append("          svg[data-class-ui] .cl-legend-hit:focus-visible { stroke: var(--arrow); stroke-width: 1.5; }\n");
            sb.Append("          svg[data-class-ui] [data-legend-semantic-kind]:is(:hover, :focus-within) .cl-legend-hit { fill: var(--lane-fill); }\n");
            sb.Append("          svg[data-class-ui] [data-class-relationship] { transition: opacity .15s; }\n");
            sb.Append(string.Join("\n", NOTATION.Select(n => $"          svg[data-class-ui]:has([data-legend-semantic-kind=\"{n.Kind}\"]:is(:hover, :focus-within)) [data-class-relationship]:not([data-class-relationship=\"{n.Kind}\"]) {{ opacity: .15; }}"))).Append('\n');
            if (changeReview.Active)
            {
                sb.Append("          svg[data-class-ui] [data-node-id][data-change-context] { --cl-hue: var(--text-dim); }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-change=\"added\"] { --cl-hue: var(--backend-stroke); }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-change=\"modified\"] { --cl-hue: var(--cloud-stroke); }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-change=\"removed\"] { --cl-hue: var(--security-stroke); }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-class-kind][data-change] > .cl-type { fill: color-mix(in srgb, var(--cl-hue) 9%, var(--mask)); }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-class-kind][data-change=\"added\"] > .cl-type { stroke: var(--backend-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-class-kind][data-change=\"modified\"] > .cl-type { stroke: var(--cloud-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-class-ui] [data-node-id][data-class-kind][data-change=\"removed\"] > .cl-type { stroke: var(--security-stroke); stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }\n");
                sb.Append("          svg[data-class-ui] path[data-edge-from][data-change=\"removed\"] { stroke: var(--security-stroke); stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }\n");
                sb.Append("          svg[data-class-ui] .cl-marker-added { stroke: var(--backend-stroke); }\n");
                sb.Append("          svg[data-class-ui] .cl-marker-added .cl-marker-filled { fill: var(--backend-stroke); }\n");
                sb.Append("          svg[data-class-ui] .cl-marker-modified { stroke: var(--cloud-stroke); }\n");
                sb.Append("          svg[data-class-ui] .cl-marker-modified .cl-marker-filled { fill: var(--cloud-stroke); }\n");
                sb.Append("          svg[data-class-ui] .cl-marker-removed { stroke: var(--security-stroke); }\n");
                sb.Append("          svg[data-class-ui] .cl-marker-removed .cl-marker-filled { fill: var(--security-stroke); }\n");
            }
            sb.Append("          svg[data-class-ui] [data-node-id][data-class-kind][data-emphasis] > .cl-type { stroke-width: 2.4; }\n");
            sb.Append("          @media (prefers-reduced-motion: reduce) { svg[data-class-ui] * { transition: none !important; } }\n");
            sb.Append("        </style>\n");
            sb.Append('\n');
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append('\n');
            sb.Append("        <!-- Relationships (before types for correct z-order) -->\n");
            sb.Append(string.Join("\n", relationships.Select((relationship, index) => RenderableRelationship(relationship) ? RenderRelationshipPath(relationship, index) : "").Where(Truthy))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Types -->\n");
            sb.Append(string.Join("\n\n", types.Values.Select(RenderType))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Relationship labels -->\n");
            sb.Append(string.Join("\n", relationships.Select((relationship, index) => RenderableRelationship(relationship) ? RenderRelationshipLabel(relationship, index) : "").Where(Truthy))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Legend -->\n");
            sb.Append(RenderLegend()).Append('\n');
            sb.Append("      </svg>");
            return sb.ToString();
        }
    }
}
