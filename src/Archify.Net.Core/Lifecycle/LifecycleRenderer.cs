using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// render-lifecycle.mjs at v3.3.5. compileLifecycle becomes one Scene built per compile (the compactSpine retry and every
// repair probe build another); its inner functions are the Scene's methods. No layout report (C9).
//
// Lifecycle v3 draws one shape: the main path as a left-to-right row, loops
// back to earlier phases as arcs above it, and every other state (exits,
// waiting or recovery states) in one row below the phase it branches from.
// Geometry is derived from that structure alone; there are no routing controls.
public sealed class LifecycleRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var svg = new Scene(ctx).RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(LayoutReport.FromSvg(svg, "lifecycle")));   // :1720-1734
    }

    static class Layout
    {
        public const double LabelPreferred = 12, LabelMinimum = 10, SublabelPreferred = 9, SublabelMinimum = 8, TagPreferred = 8, TagMinimum = 7, StepFont = 8;
        public const double LABEL_FONT = 10;
        public const double NOTE_FONT = 9;
        public const double STATE_H = 64;
        public const double STATE_MIN_W = 140;
        public const double STATE_MAX_W = 220;
        public const double MARGIN_X = 56;
        public const double MARGIN_TOP = 28;
        public const double PORT_PAD = 22;
        public const double PORT_STEP = 26;
        public const double CORNER = 12;
        public const double FRAME_PAD = 10;
        public const double ARC_BASE = 30;
        public const double ARC_STEP = 24;
        public const double TRACK_STEP = 18;
        public const double LABEL_GAP = 6;
        public const double CLEARANCE = 5;
        public const int SPACING_ROUNDS = 5;
    }

    static readonly IReadOnlyDictionary<string, string> TypeClass = new Dictionary<string, string>(StringComparer.Ordinal)   // lookup only
    {
        ["start"] = "c-frontend", ["active"] = "c-frontend", ["waiting"] = "c-cloud", ["decision"] = "c-database",
        ["success"] = "c-backend", ["failure"] = "c-security", ["neutral"] = "c-external", ["external"] = "c-external",
    };
    // Ordinary states carry no default corner sigil, so the ones a reader should
    // notice (waiting, decision, outcomes, external) stand out. An ordinary state
    // that ends the lifecycle is still an outcome and gets a stop sigil.
    static readonly HashSet<string> QuietTypes = new(StringComparer.Ordinal) { "start", "active", "neutral" };   // lookup only
    static readonly IReadOnlyDictionary<string, string> TextClass = new Dictionary<string, string>(StringComparer.Ordinal)   // lookup only
    {
        ["start"] = "t-frontend", ["active"] = "t-frontend", ["waiting"] = "t-cloud", ["decision"] = "t-database",
        ["success"] = "t-backend", ["failure"] = "t-security", ["neutral"] = "t-muted", ["external"] = "t-muted",
    };
    static readonly string[] LegendKinds = ["start", "active", "waiting", "decision", "success", "failure", "neutral", "external"];

    const char NUL = (char)0;

    // `{ ...state }` (render-lifecycle.mjs:59) plus the width/height/x/cx/y/cy/offset the layout writes onto it.
    sealed class State
    {
        public required JsonObject Source { get; init; }
        public required string Id { get; init; }
        public string? Type => Source.Str("type");
        public string? Label => Source.Str("label");
        public string? Sublabel => Source.Str("sublabel");
        public string? Tag => Source.Str("tag");
        public string? Step => Source.Str("step");
        public string? Icon => Source.Str("icon");
        public ResolvedBrand? Brand;
        public double Width, Height, X, Cx, Y, Cy, Offset;
        public Rect Rect => new(X, Y, Width, Height);
    }

    sealed class Transition
    {
        public required JsonObject Source { get; init; }
        public required int Index { get; init; }
        public string? Id => Source.Str("id");
        // `${transition.from}` of a missing field prints `undefined`; states.has(undefined) is false.
        public string From => Source.Str("from") ?? "undefined";
        public string To => Source.Str("to") ?? "undefined";
        public string? Label => Source.Str("label");
        public string? Note => Source.Str("note");
        public string? Variant => Source.Str("variant");
    }

    sealed class Bracket
    {
        public required string Key;
        public required List<string> Sources;
        public List<string> Targets = [];
        public List<Transition> Transitions = [];
        public (int Lo, int Hi)? Frame;
    }

    sealed class Connector
    {
        public required string Kind;
        public Transition? Transition;
        public bool Down;
        public string? UpperId, LowerId;
        public int Gap, Order;
        public Bracket? Bracket;
        public Rect Rect;
        public double? ExitX;
    }

    sealed class Port
    {
        public required object Key;   // a Connector, or the string key of a loop/arc riser
        public double OtherX;
        public int Order;
        public double X;
    }

    sealed class Arc
    {
        public required Transition Transition;
        public required string Key;
        public int Lo, Hi, Index;
        public double Rank;
        public double? Rise;   // null = unassigned (`other.rise !== undefined`)
        public double LabelHeight;
    }

    sealed class Run
    {
        public required Connector Connector;
        public required List<double> Tops, Bottoms;
        public double Lo, Hi;
        public bool Straight;
        public int? Track;
    }

    sealed class Route
    {
        public required List<Pt> Points;
        public int Segment;
        public required string LabelMode;
        public Bracket? Bracket;
        public bool AlignLoopLabel;
    }

    readonly record struct Placed(double X, double Y, double Width, double Height, double Cx, double Cy)
    {
        public static implicit operator Rect(Placed p) => new(p.X, p.Y, p.Width, p.Height);
    }

    sealed class Block
    {
        public required List<State> Members;
        public double Ideal, Weight;
        public int Order;
    }

    sealed class Pool { public double Sum; public int Count; }

    readonly record struct Spacing(double SpineGap, double RowGap, double Drop, double FirstTrack);

    // layout()'s options object. `SpineGaps` null is the default argument (minimumSpineGaps).
    sealed class LayoutOptions
    {
        public required Spacing Spacing;
        public required string Ports;
        public List<double>? SpineGaps;
        public bool ClearanceRetry, LoopLanes;
        public JsSet<Transition>? TopSelfLoops;
        public double LeftPad, RightPad;
    }

    sealed class Geometry2
    {
        public required string Ports;
        public required JsMap<Transition, Route> Routes;
        public required List<(Pt Point, Bracket Bracket)> Junctions;   // `[x, y, bracket]`
        public required List<Rect> Frames;
        public double ContentBottom, ContentRight;
        public required JsMap<Transition, Placed> PlacedLabels;
        public required List<Transition> UnplacedLabels;
        public required JsSet<Transition> HorizontalOnly;
        // `{ ...scene }`
        public Geometry2 Copy() => (Geometry2)MemberwiseClone();
    }

    // `[...states.values()].map(state => ({ ...state }))`: the layout fields a later Object.assign writes back.
    readonly record struct StateSnapshot(State State, double Width, double Height, double X, double Cx, double Y, double Cy, double Offset);

    // compileLifecycle's `{ renderSvg, hasVisibleLegend }` is the Scene itself, also the repair probe's compiled object.
    sealed class Scene : IRepairCompiled
    {
        readonly RenderContext ctx;
        readonly bool discoverFixes;
        readonly JsonObject lifecycle;
        readonly JsonObject meta;
        readonly string? locale;
        readonly List<Transition> transitions;
        readonly List<string> mainPath;
        readonly List<State> authoredStates;
        readonly JsMap<string, State> states = new();
        readonly JsMap<string, int> spineIndex = new();
        readonly double smallestText;
        readonly double readableWidthBudget;
        readonly JsMap<int, Transition> spineEdges = new();
        readonly double mainPathStateWidth;
        readonly List<double> minimumSpineGaps;
        readonly JsMap<string, int> depth = new();
        readonly int rowCount;
        readonly List<List<State>> rows;
        readonly List<State> offStates;
        readonly JsMap<Transition, string> kindOf = new();
        readonly JsMap<string, Bracket> brackets = new();
        readonly JsMap<Transition, Bracket> bracketOf = new();
        readonly JsMap<string, Bracket> bracketTargets = new();
        readonly JsSet<string> outgoing = new();
        readonly bool compactSpine;
        readonly string? qualityProfile;
        readonly double spineFloorPx;
        readonly Spacing baseSpacing;
        Spacing spacing;
        Geometry2 geometry = null!;
        readonly JsSet<Transition> spacingWideners = new();
        readonly List<LegendEntry> legendEntries;
        readonly ChangeReview changeReview;
        readonly JsMap<string, double> transitionMarkerScales;
        double[] viewBox = [];
        readonly JsMap<string, int> stateSteps = new();
        // `{ renderSvg: () => svg }`: a recovered render keeps the SVG that passed its checks.
        readonly string? recoveredSvg;
        // compileLifecycle's `return null` (a compact-spine candidate whose scene is not clear).
        public bool Rejected { get; }
        public bool HasVisibleLegend { get; }

        static string N(double v) => Js.Num(v);
        static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
        static double Mean(IEnumerable<double> xs)
        {
            double sum = 0; var count = 0;
            foreach (var x in xs) { sum += x; count++; }
            return sum / count;
        }
        bool OnSpine(string id) => spineIndex.Has(id);
        int DepthOf(string id) => depth.Get(id);
        State Get(string id) => states.Get(id)!;
        double CxOf(string id) => Get(id).Cx;
        bool IsFinal(State state) => !outgoing.Has(state.Id);
        List<Transition> OfKind(string kind) => transitions.Where(t => kindOf.Get(t) == kind).ToList();
        static bool HasLabel(Transition t) => Truthy(t.Label) || Truthy(t.Note);
        // `transition.label || transition.note`
        static string? LabelOrNote(Transition t) => Truthy(t.Label) ? t.Label : Truthy(t.Note) ? t.Note : null;
        // sourceEvidence?.nodes?.[state.id]?.length — null until phase 4 ports repository evidence.
        bool SourceBadgeFor(string id) => ctx.SourceEvidence.Obj("nodes").Arr(id) is { Count: > 0 };

        public Scene(RenderContext ctx, bool compactSpine = false, bool discoverFixes = true)
        {
            this.ctx = ctx;
            this.compactSpine = compactSpine;
            this.discoverFixes = discoverFixes;
            lifecycle = ctx.Diagram;
            meta = ctx.Meta!;
            locale = meta.Str("locale");
            // `process.env.ARCHIFY_QUALITY_PROFILE || diagram.meta?.quality_profile`: the option replaces the variable.
            qualityProfile = ctx.Options.Quality?.Name() ?? meta.Str("quality_profile");
            transitions = lifecycle["transitions"].AsArrayOrEmpty().Select((node, index) => new Transition { Source = (JsonObject)node!, Index = index }).ToList();
            mainPath = lifecycle["mainPath"].AsArrayOrEmpty().Select(node => Js.PrimitiveString(node)).ToList();
            authoredStates = lifecycle["states"].AsArrayOrEmpty().Select(node => (JsonObject)node!)
                .Select(state => new State { Source = state, Id = state.Str("id") ?? "undefined", Brand = ctx.Brands.BrandMarkFor(state) }).ToList();
            foreach (var state in authoredStates) states.Set(state.Id, state);
            for (var index = 0; index < mainPath.Count; index++) spineIndex.Set(mainPath[index], index);
            foreach (var transition in transitions) outgoing.Add(transition.From);
            changeReview = ChangeMarks.ChangeReviewFor(lifecycle["states"].AsArrayOrEmpty(), lifecycle["transitions"].AsArrayOrEmpty());
            legendEntries = LegendCatalog();
            transitionMarkerScales = Arrowhead.FixedArrowheadScales(ChangeMarks.ChangeMarkerDefinitions(changeReview));

            ValidateStructure();

            // ---------------------------------------------------------------- measure
            foreach (var state in states.Values)
            {
                state.Width = PreferredWidth(state);
                state.Height = Layout.STATE_H;
            }
            smallestText = Js.MinOf(states.Values.SelectMany(state =>
            {
                var fitted = Fonts(state, state.Width);
                return (double[])[fitted.Label, Truthy(state.Sublabel) ? fitted.Sublabel : double.PositiveInfinity];
            }), Layout.LABEL_FONT);
            readableWidthBudget = Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * smallestText / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);

            // ---------------------------------------------------------------- classify

            // The first forward transition between consecutive main-path states is the
            // row itself; any other main-path pair is an arc above the row.
            foreach (var transition in transitions)
            {
                if (!spineIndex.Has(transition.From) || !spineIndex.Has(transition.To)) continue;
                var from = spineIndex.Get(transition.From);
                var to = spineIndex.Get(transition.To);
                if (to == from + 1 && !spineEdges.Has(from)) spineEdges.Set(from, transition);
            }
            mainPathStateWidth = mainPath.Sum(id => Get(id).Width);
            minimumSpineGaps = mainPath.Take(Math.Max(0, mainPath.Count - 1)).Select((_, index) =>
            {
                var edge = spineEdges.Get(index);
                return (edge is not null && HasLabel(edge) ? LabelBox(edge).Width : 0) + 26;
            }).ToList();
            spineFloorPx = 2 * Layout.MARGIN_X + mainPathStateWidth + minimumSpineGaps.Sum();

            // Every other state sits in a row below the main path at its distance from
            // it, so each transition stays within one row or joins two adjacent rows.
            foreach (var id in mainPath) depth.Set(id, 0);
            for (var frontier = mainPath.ToList(); frontier.Count > 0;)
            {
                var next = new List<string>();
                foreach (var id in frontier)
                {
                    foreach (var transition in transitions)
                    {
                        var other = transition.From == id ? transition.To : transition.To == id ? transition.From : null;
                        if (Truthy(other) && states.Has(other!) && !depth.Has(other!))
                        {
                            depth.Set(other!, depth.Get(id) + 1);
                            next.Add(other!);
                        }
                    }
                }
                frontier = next;
            }
            foreach (var id in states.Keys.ToList()) if (!depth.Has(id)) depth.Set(id, 1);
            rowCount = (int)Math.Max(0, Js.MaxOf(depth.Values.Select(d => (double)d)) + 1);
            rows = Enumerable.Range(0, rowCount).Select(row => row == 0
                ? mainPath.Select(Get).ToList()
                : states.Values.Where(state => DepthOf(state.Id) == row).ToList()).ToList();
            offStates = rows.Skip(1).SelectMany(row => row).ToList();

            foreach (var transition in transitions)
            {
                var (from, to) = (DepthOf(transition.From), DepthOf(transition.To));
                if (from == 0 && to == 0) kindOf.Set(transition, spineEdges.Get(spineIndex.Get(transition.From)) == transition ? "spine" : "arc");
                else kindOf.Set(transition, from == to ? "same" : "between");
            }

            // Exits that leave several main-path phases for one state are drawn once:
            // from a composite frame around consecutive phases, or from a shared bus.
            var downByTarget = new JsMap<string, List<Transition>>();
            foreach (var transition in OfKind("between"))
            {
                if (DepthOf(transition.From) != 0) continue;
                if (!downByTarget.Has(transition.To)) downByTarget.Set(transition.To, []);
                downByTarget.Get(transition.To)!.Add(transition);
            }
            // A merged exit promises one meaning. Only a target with one eligible
            // complete-signature bucket joins a bracket; all other exits stay singles.
            foreach (var (target, list) in downByTarget.Entries)
            {
                var buckets = new JsMap<string, List<Transition>>();
                foreach (var transition in list)
                {
                    var signature = ExitSignature(transition);
                    if (!buckets.Has(signature)) buckets.Set(signature, []);
                    buckets.Get(signature)!.Add(transition);
                }
                var eligible = buckets.Values.Where(bucket => DistinctOrdered(bucket.Select(transition => transition.From)).Count >= 2).ToList();
                if (eligible.Count != 1) continue;
                var group = eligible[0];
                var sources = DistinctOrdered(group.Select(transition => transition.From));
                Js.Sort(sources, (a, b) => spineIndex.Get(a) - spineIndex.Get(b));
                var key = string.Join(NUL, sources);
                if (!brackets.Has(key)) brackets.Set(key, new Bracket { Key = key, Sources = sources });
                brackets.Get(key)!.Targets.Add(target);
                brackets.Get(key)!.Transitions.AddRange(group);
            }
            foreach (var bracket in brackets.Values)
            {
                foreach (var transition in bracket.Transitions) bracketOf.Set(transition, bracket);
            }
            // Consecutive main-path phases form a composite state: one frame around them
            // and one exit per target, like a UML superstate transition. Frames never
            // partially overlap; such a bracket keeps a shared bus under its phases.
            var frameSpans = new List<(int Lo, int Hi)>();
            foreach (var bracket in brackets.Values)
            {
                var indexes = bracket.Sources.Select(id => spineIndex.Get(id)).ToList();
                var lo = indexes.Min();
                var hi = indexes.Max();
                if (hi - lo + 1 != indexes.Count || frameSpans.Any(span => span.Lo <= hi && lo <= span.Hi)) continue;
                bracket.Frame = (lo, hi);
                frameSpans.Add((lo, hi));
            }
            foreach (var bracket in brackets.Values) foreach (var target in bracket.Targets) bracketTargets.Set(target, bracket);

            // ---------------------------------------------------------------- layout

            // Each round tries ports pulled toward their partners and ports spread evenly,
            // and keeps the placed layout with the fewest bends and short jogs.
            baseSpacing = new(compactSpine ? 40 : 72, 44, 58, 34);
            spacing = baseSpacing;
            // Labels that could not be placed at tighter spacing and prompted retries.
            Geometry2? chosen = null;
            Geometry2? round0Geometry = null;
            for (var round = 0; round < Layout.SPACING_ROUNDS; round += 1)
            {
                var candidates = PortModes.Select(ports => LayoutScene(new LayoutOptions { Spacing = spacing, Ports = ports })).ToList();
                var placed = candidates.Where(candidate => candidate.UnplacedLabels.Count == 0).ToList();
                Js.Sort(placed, (a, b) => RouteCost(a.Routes) - RouteCost(b.Routes));
                var best = placed.Count > 0 ? placed[0] : candidates[0];
                // layout() positions the shared states, so the winner is laid out again.
                chosen = best == candidates[^1] ? best : LayoutScene(new LayoutOptions { Spacing = spacing, Ports = best.Ports });
                if (round == 0) round0Geometry = chosen;
                if (placed.Count > 0) break;
                if (round == 0)
                {
                    var closest = candidates.ToList();
                    Js.Sort(closest, (a, b) => a.UnplacedLabels.Count - b.UnplacedLabels.Count);
                    foreach (var transition in closest[0].UnplacedLabels) spacingWideners.Add(transition);
                }
                var nextSpineGap = spacing.SpineGap + 28;
                // The canvas includes this whole row. Widening beyond its text budget
                // cannot succeed; keep its current gaps while other spacing still grows.
                var nextMainPathWidth = Layout.MARGIN_X * 2 + mainPathStateWidth
                    + minimumSpineGaps.Sum(minimum => Math.Max(nextSpineGap, minimum));
                spacing = new(nextMainPathWidth > readableWidthBudget ? spacing.SpineGap : nextSpineGap,
                    spacing.RowGap + 28, spacing.Drop + 14, spacing.FirstTrack + 6);
            }
            geometry = chosen!;

            if (geometry.UnplacedLabels.Count > 0)
            {
                var originalFailureGeometry = geometry;
                var originalStates = SnapshotStates();
                geometry = RetryLabelClearance(round0Geometry!) ?? originalFailureGeometry;
                if (geometry == originalFailureGeometry) RestoreStates(originalStates);
            }

            // ---------------------------------------------------------------- canvas
            if (geometry.UnplacedLabels.Any(IsSelfLoopArc)) geometry = RetryTopSelfLoop(geometry);

            var canvasWidth = WidthFor(geometry);
            var legend = LegendFor(canvasWidth);
            double HeightFor(double bottom) => HeightWithLegend(bottom, legend);
            viewBox = [canvasWidth, HeightFor(geometry.ContentBottom)];
            HasVisibleLegend = legendEntries.Count > 0 && meta.Obj("legend").Str("mode") != "hidden";
            if (!compactSpine && canvasWidth > readableWidthBudget && spineFloorPx <= readableWidthBudget
                && geometry.UnplacedLabels.Count == 0)
            {
                var recovered = ctx.Diagnostics.WithIsolatedRecording(() =>
                {
                    try
                    {
                        // Each compile measures and positions its own states. A rejected
                        // candidate leaves the original width failure and geometry intact.
                        var candidate = new Scene(ctx, compactSpine: true, discoverFixes: false);
                        if (candidate.Rejected) return null;
                        var svg = candidate.RenderSvg();
                        if (candidate.HasVisibleLegend && !svg.Contains(" data-legend=\"\"", StringComparison.Ordinal)) return null;
                        if (!RepairOutputIsClean(RenderDiagramHtml(svg))) return null;
                        return ((string Svg, bool HasVisibleLegend)?)(svg, candidate.HasVisibleLegend);
                    }
                    catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
                    {
                        return null;
                    }
                });
                if (recovered is { } kept)
                {
                    (recoveredSvg, HasVisibleLegend) = kept;
                    return;
                }
            }
            for (var index = 0; index < mainPath.Count; index++) stateSteps.Set(mainPath[index], index);
            foreach (var transition in transitions)
            {
                if (!stateSteps.Has(transition.To)) stateSteps.Set(transition.To, transition.Index + 1);
            }

            var failedLoops = geometry.UnplacedLabels.Where(IsSelfLoopArc).ToList();
            if (!compactSpine && failedLoops.Count > 0 && transitions.Count <= 80)
            {
                var original = geometry;
                var originalViewBox = viewBox;
                var originalStates = SnapshotStates();
                foreach (var ports in PortModes)
                {
                    var svg = ctx.Diagnostics.WithIsolatedRecording(() =>
                    {
                        try
                        {
                            var candidate = LayoutLoopLanes(ports, failedLoops);
                            var width = WidthFor(candidate);
                            if (candidate.UnplacedLabels.Count > 0 || width > readableWidthBudget) return null;
                            var candidateLegend = LegendFor(width);
                            double Height(double bottom) => HeightWithLegend(bottom, candidateLegend);
                            geometry = TerminalExitBypass(candidate, [width, Height(candidate.ContentBottom)], Height) ?? candidate;
                            viewBox = [width, Height(geometry.ContentBottom)];
                            if (!RouteSceneIsClear(geometry, viewBox, DrawnRoutes(geometry.Routes))) return null;
                            var rendered = RenderScene();
                            if (legendEntries.Count > 0 && !rendered.Contains(" data-legend=\"\"", StringComparison.Ordinal)) return null;
                            if (!RepairOutputIsClean(RenderDiagramHtml(rendered))) return null;
                            return rendered;
                        }
                        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
                        {
                            return null;
                        }
                    });
                    // `if (svg)`: an empty string is falsy; a rendered scene never is.
                    if (svg is not null)
                    {
                        recoveredSvg = svg;
                        HasVisibleLegend = legendEntries.Count > 0;
                        return;
                    }
                }
                geometry = original;
                viewBox = originalViewBox;
                RestoreStates(originalStates);
            }
            ValidateLayout();
            var bypass = TerminalExitBypass(geometry, viewBox, HeightFor);
            if (bypass is not null)
            {
                geometry = bypass;
                viewBox = [canvasWidth, HeightFor(geometry.ContentBottom)];
            }
            if (compactSpine && !RouteSceneIsClear(geometry, viewBox, DrawnRoutes(geometry.Routes))) Rejected = true;
        }

        static readonly string[] PortModes = ["partner", "even"];

        bool IsSelfLoopArc(Transition edge) => edge.From == edge.To && kindOf.Get(edge) == "arc";

        List<StateSnapshot> SnapshotStates() => states.Values.Select(state =>
            new StateSnapshot(state, state.Width, state.Height, state.X, state.Cx, state.Y, state.Cy, state.Offset)).ToList();

        static void RestoreStates(List<StateSnapshot> snapshots)
        {
            foreach (var (state, width, height, x, cx, y, cy, offset) in snapshots)
            {
                (state.Width, state.Height, state.X, state.Cx, state.Y, state.Cy, state.Offset) = (width, height, x, cx, y, cy, offset);
            }
        }

        double WidthFor(Geometry2 scene) => Math.Max(640, Math.Ceiling(scene.ContentRight + Layout.MARGIN_X));
        LegendFootprintResult LegendFor(double width) => Legend.LegendFootprint(legendEntries, width - 80);
        double HeightWithLegend(double bottom, LegendFootprintResult legend) => Math.Ceiling(bottom + (legendEntries.Count > 0 ? 78 + legend.ExtraHeight : 32));

        // `new Map([...routes].map(([edge, route]) => [edge, drawnTransition(edge, route.points)]))`
        JsMap<Transition, RouteInk> DrawnRoutes(JsMap<Transition, Route> routes)
        {
            var paths = new JsMap<Transition, RouteInk>();
            foreach (var (edge, route) in routes.Entries) paths.Set(edge, DrawnTransition(edge, route.Points));
            return paths;
        }

        string RenderDiagramHtml(string svg) => ArchifyNet.RenderDiagramHtml(ctx, svg, Utils.RenderCards(lifecycle.Arr("cards")));

        bool RepairOutputIsClean(string html) => ReferenceRepair.RepairOutputIsClean(html, qualityProfile);

        // [...new Set(values)]
        static List<string> DistinctOrdered(IEnumerable<string> values)
        {
            var set = new JsSet<string>();
            foreach (var value in values) set.Add(value);
            return [.. set];
        }

        // ---------------------------------------------------------------- measure

        (double Label, double Sublabel, double Tag) Fonts(State state, double width) => (
            TextFit.FittedNodeFontSize(state.Label, BrandMarks.BrandLabelFitWidth(state.Brand, width), Layout.LabelPreferred, Layout.LabelMinimum),
            TextFit.FittedNodeFontSize(state.Sublabel, width, Layout.SublabelPreferred, Layout.SublabelMinimum),
            TextFit.FittedNodeFontSize(state.Tag, width, Layout.TagPreferred, Layout.TagMinimum));

        // Wide enough for every row at its preferred size; the label also clears the
        // top-rail decorations (sigil or step, brand, source badge) that share its row.
        double PreferredWidth(State state)
        {
            static double Need(string? text, double font) => Truthy(text) ? Utils.TextUnits(text) * font * NodeTextFit.WidthFactor + NodeTextFit.HorizontalPadding + 36 : 0;
            var left = Math.Max(Utils.SemanticSigilFootprint + 2, Truthy(state.Step) ? 26 + TextFit.MinimumNodeTextWidth(state.Step, Layout.StepFont) : 0);
            var right = (state.Brand is not null ? 26 : 4) + (SourceBadgeFor(state.Id) ? Utils.SourceBadgeFootprint : 0);
            var label = TextFit.MinimumNodeTextWidth(state.Label, Layout.LabelPreferred) + left + right + 4;
            return Math.Ceiling(Math.Min(Layout.STATE_MAX_W, Math.Max(Math.Max(Layout.STATE_MIN_W, label),
                Math.Max(Need(state.Sublabel, Layout.SublabelPreferred), Need(state.Tag, Layout.TagPreferred)))));
        }

        static (double Width, double Height) LabelBox(Transition transition)
        {
            var text = transition.Label ?? "";
            var note = transition.Note ?? "";
            var width = Math.Ceiling(Math.Max(
                text.Length > 0 ? Utils.TextUnits(text) * Layout.LABEL_FONT * 0.6 : 0,
                note.Length > 0 ? Utils.TextUnits(note) * Layout.NOTE_FONT * 0.6 : 0) + 12
                + ChangeMarks.ChangeEdgeLabelExtraWidth(transition.Source));
            return (width, text.Length > 0 && note.Length > 0 ? 28 : 16);
        }

        string ExitSignature(Transition transition) => string.Join(NUL, (string[])[transition.Label ?? "", transition.Note ?? "", VariantOf(transition)]);

        // ---------------------------------------------------------------- layout

        static double RouteCost(JsMap<Transition, Route> routes)
        {
            double cost = 0;
            foreach (var route in routes.Values)
            {
                var points = route.Points;
                cost += Math.Max(0, points.Count - 2) * 10;
                for (var index = 1; index < points.Count; index += 1)
                {
                    var run = Math.Abs(points[index].X - points[index - 1].X);
                    if (points.Count > 2 && Math.Abs(points[index].Y - points[index - 1].Y) < 0.5) cost += run * 0.1 + (run < 30 ? 40 : 0);
                }
            }
            return cost;
        }

        Geometry2? RetryLabelClearance(Geometry2 initialGeometry)
        {
            var minMainPathWidth = 2 * Layout.MARGIN_X + mainPathStateWidth
                + minimumSpineGaps.Sum(gap => Math.Max(baseSpacing.SpineGap, gap));
            if (minMainPathWidth > readableWidthBudget) return null;

            var spineGaps = minimumSpineGaps.ToList();
            var spineGap = baseSpacing.SpineGap;
            foreach (var edge in initialGeometry.UnplacedLabels)
            {
                if (kindOf.Get(edge) != "arc") continue;
                var from = spineIndex.Get(edge.From);
                var to = spineIndex.Get(edge.To);
                if (Math.Abs(from - to) != 1) continue;
                var (p, q) = (initialGeometry.Routes.Get(edge)!.Points[1], initialGeometry.Routes.Get(edge)!.Points[2]);
                var delta = LabelBox(edge).Width + 2 * Layout.CORNER - Math.Abs(p.X - q.X);
                if (delta <= 0) continue;
                var index = Math.Min(from, to);
                var baseGap = Math.Max(spineGap, minimumSpineGaps[index]);
                var requiredGap = Math.Ceiling(baseGap + delta);
                var widerGap = Math.Max(spineGaps[index], requiredGap);
                var width = 2 * Layout.MARGIN_X + mainPathStateWidth
                    + spineGaps.Select((gap, i) => Math.Max(spineGap, i == index ? widerGap : gap)).Sum();
                if (width <= readableWidthBudget) spineGaps[index] = widerGap;
            }

            var retrySpacing = baseSpacing;
            for (var round = 0; round < Layout.SPACING_ROUNDS; round += 1)
            {
                LayoutOptions Options(string ports) => new() { Spacing = retrySpacing, Ports = ports, SpineGaps = spineGaps, ClearanceRetry = true };
                var candidates = PortModes.Select(ports => LayoutScene(Options(ports))).ToList();
                var fitting = candidates.Where(candidate => candidate.UnplacedLabels.Count == 0
                    && Math.Max(640, Math.Ceiling(candidate.ContentRight + Layout.MARGIN_X)) <= readableWidthBudget).ToList();
                Js.Sort(fitting, (a, b) => RouteCost(a.Routes) - RouteCost(b.Routes));
                if (fitting.Count > 0) return fitting[0] == candidates[^1] ? fitting[0] : LayoutScene(Options(fitting[0].Ports));
                var nextSpineGap = retrySpacing.SpineGap + 28;
                var nextWidth = 2 * Layout.MARGIN_X + mainPathStateWidth
                    + spineGaps.Sum(gap => Math.Max(nextSpineGap, gap));
                retrySpacing = new(nextWidth <= readableWidthBudget ? nextSpineGap : retrySpacing.SpineGap,
                    retrySpacing.RowGap + 28, retrySpacing.Drop + 14, retrySpacing.FirstTrack + 6);
            }
            return null;
        }

        Geometry2 RetryTopSelfLoop(Geometry2 original)
        {
            var originalStates = SnapshotStates();
            var failedLoops = original.UnplacedLabels.Where(IsSelfLoopArc).ToList();
            foreach (var ports in PortModes)
            {
                var candidate = ctx.Diagnostics.WithIsolatedRecording(() =>
                {
                    try
                    {
                        return LayoutTopSelfLoop(ports, failedLoops);
                    }
                    // Different gap widths can reorder the lower row and crowd a side.
                    catch (ArchifyDiagnosticException error) when (error.Diagnostics.Any(diagnostic => diagnostic.Code == "lifecycle/crowded-side-transitions"))
                    {
                        return null;
                    }
                });
                if (candidate is null || candidate.UnplacedLabels.Count > 0) continue;
                var width = WidthFor(candidate);
                if (width > readableWidthBudget) continue;
                var height = HeightWithLegend(candidate.ContentBottom, LegendFor(width));
                if (RouteSceneIsClear(candidate, [width, height], DrawnRoutes(candidate.Routes))) return candidate;
            }
            RestoreStates(originalStates);
            return original;
        }

        Geometry2 LayoutTopSelfLoop(string ports, List<Transition> failedLoops)
        {
            var topSelfLoops = new JsSet<Transition>();
            foreach (var edge in failedLoops) topSelfLoops.Add(edge);
            var options = new LayoutOptions { Spacing = baseSpacing, Ports = ports, ClearanceRetry = true, TopSelfLoops = topSelfLoops };
            var candidate = LayoutScene(options);
            foreach (var edge in candidate.UnplacedLabels) if (IsSelfLoopArc(edge)) topSelfLoops.Add(edge);
            if (topSelfLoops.Count > failedLoops.Count) candidate = LayoutScene(options);
            var spineGaps = minimumSpineGaps.ToList();
            foreach (var (edge, route) in candidate.Routes.Entries)
            {
                if (kindOf.Get(edge) != "arc" || route.LabelMode != "on" || !HasLabel(edge)) continue;
                var (a, b) = (spineIndex.Get(edge.From), spineIndex.Get(edge.To));
                if (Math.Abs(a - b) != 1) continue;
                var (p, q) = (route.Points[1], route.Points[2]);
                var shortfall = Math.Ceiling(LabelBox(edge).Width + Layout.CORNER * 2 + 16 - Math.Abs(q.X - p.X));
                if (shortfall <= 0) continue;
                var gap = Math.Min(a, b);
                var baselineGap = Math.Max(baseSpacing.SpineGap, minimumSpineGaps[gap]);
                spineGaps[gap] = Math.Max(spineGaps[gap], baselineGap + shortfall);
            }
            return spineGaps.Where((gap, index) => gap > minimumSpineGaps[index]).Any()
                ? LayoutScene(new LayoutOptions { Spacing = baseSpacing, Ports = ports, ClearanceRetry = true, TopSelfLoops = topSelfLoops, SpineGaps = spineGaps })
                : candidate;
        }

        Geometry2 LayoutLoopLanes(string ports, List<Transition> failedLoops)
        {
            var failedStates = new JsSet<string>();
            foreach (var edge in failedLoops) failedStates.Add(edge.From);
            var topSelfLoops = new JsSet<Transition>();
            foreach (var edge in OfKind("arc").Where(edge => edge.From == edge.To && HasLabel(edge) && failedStates.Has(edge.From))) topSelfLoops.Add(edge);
            var options = new LayoutOptions
            {
                Spacing = baseSpacing, Ports = ports, ClearanceRetry = true, TopSelfLoops = topSelfLoops, LoopLanes = true,
                SpineGaps = [.. minimumSpineGaps.Select(gap => Math.Max(baseSpacing.SpineGap, gap))], LeftPad = 0, RightPad = 0,
            };
            Geometry2 scene = null!;
            for (var round = 0; round < Layout.SPACING_ROUNDS; round++)
            {
                scene = LayoutScene(options);
                double leftDelta = 0, rightDelta = 0;
                var nextGaps = options.SpineGaps.ToList();
                var right = Js.MaxOf(states.Values.Select(state => state.X + state.Width));
                foreach (var edge in scene.HorizontalOnly)
                {
                    var (x, width) = (scene.PlacedLabels.Get(edge).X, scene.PlacedLabels.Get(edge).Width);
                    leftDelta = Math.Max(leftDelta, Math.Ceiling(8 - x));
                    rightDelta = Math.Max(rightDelta, Math.Ceiling(x + width + 8 - right - Layout.MARGIN_X - options.RightPad));
                }
                if (round == 0)
                {
                    foreach (var (edge, route) in scene.Routes.Entries)
                    {
                        if (kindOf.Get(edge) != "arc" || !HasLabel(edge)) continue;
                        var (from, to) = (spineIndex.Get(edge.From), spineIndex.Get(edge.To));
                        if (Math.Abs(from - to) != 1) continue;
                        var gap = Math.Min(from, to);
                        var (start, end) = (route.Points[1], route.Points[2]);
                        var deficit = Math.Ceiling(LabelBox(edge).Width + 2 * Layout.CORNER + 16 - Math.Abs(start.X - end.X));
                        nextGaps[gap] = Math.Max(nextGaps[gap], options.SpineGaps[gap] + deficit);
                    }
                }
                if (WidthFor(scene) > readableWidthBudget
                    || (leftDelta == 0 && rightDelta == 0 && nextGaps.Select((gap, index) => gap == options.SpineGaps[index]).All(same => same))) break;
                options.LeftPad += leftDelta;
                options.RightPad += rightDelta;
                options.SpineGaps = nextGaps;
            }
            return scene;
        }

        Geometry2? TerminalExitBypass(Geometry2 scene, double[] viewBox, Func<double, double> heightFor)
        {
            if (rowCount < 2 || transitions.Count > 80 || scene.UnplacedLabels.Count > 0) return null;
            var eligible = OfKind("between").Where(transition => !bracketOf.Has(transition)
                && !outgoing.Has(transition.To) && DepthOf(transition.To) == rowCount - 1
                && DepthOf(transition.From) == rowCount - 2).ToList();
            if (eligible.Count == 0) return null;

            var drawn = DrawnRoutes(scene.Routes);
            var proposals = new List<(Transition Transition, List<Pt> Points, RouteInk Ink, int Reduction)>();
            var rail = scene.ContentBottom + 28;
            static double Distance(Pt a, Pt b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
            foreach (var transition in eligible)
            {
                var peers = drawn.Entries.Where(entry => entry.Key != transition).ToList();
                List<int> Crossings(CrossingPath path) => peers.Select(peer => RouteCrossings.VisibleCrossings(path, peer.Value.Path).Count).ToList();
                var before = Crossings(drawn.Get(transition)!.Path);
                if (before.Sum() < 3) continue;
                var from = Get(transition.From);
                var to = Get(transition.To);
                var (startX, startY) = scene.Routes.Get(transition)!.Points[0];
                var end = new Pt(to.Cx, to.Y + to.Height);
                bool PortIsFree(string id, Pt port) => peers.All(peer =>
                {
                    var other = peer.Key;
                    var points = scene.Routes.Get(other)!.Points;
                    return new (string Node, Pt Point)[] { (other.From, points[0]), (other.To, points[^1]) }
                        .All(entry => entry.Node != id || entry.Point.Y != port.Y || Math.Abs(entry.Point.X - port.X) >= 16);
                });
                if (!PortIsFree(to.Id, end)) continue;
                var startXs = new JsSet<double>();
                foreach (var x in (double[])[startX, from.X + Layout.PORT_PAD, from.X + from.Width - Layout.PORT_PAD]) startXs.Add(x);
                foreach (var x in startXs)
                {
                    var start = new Pt(x, startY);
                    if (!PortIsFree(from.Id, start)) continue;
                    List<Pt> points = [start, new Pt(x, rail), new Pt(end.X, rail), end];
                    var lengths = points.Skip(1).Select((point, index) => Distance(point, points[index])).ToList();
                    if (lengths.Any(length => length < 16) || lengths.Sum() > Distance(start, end) * 1.35) continue;
                    var ink = DrawnTransition(transition, points);
                    var after = Crossings(ink.Path);
                    var reduction = before.Select((count, index) => count - after[index]).Sum();
                    if (reduction > 0 && after.Select((count, index) => count <= before[index]).All(ok => ok))
                    {
                        proposals.Add((transition, points, ink, reduction));
                    }
                }
            }

            var stateRight = Js.MaxOf(states.Values.Select(state => state.X + state.Width));
            Js.Sort(proposals, (left, right) => right.Reduction - left.Reduction);
            foreach (var (transition, points, ink, _) in proposals.Take(4))
            {
                var routes = CopyOf(scene.Routes);
                routes.Set(transition, new Route { Points = points, Segment = 1, LabelMode = "above" });
                var placed = PlaceLabels(routes, stateRight);
                if (placed.UnplacedLabels.Count > 0) continue;
                var labels = placed.PlacedLabels.Values.ToList();
                var contentRight = Js.MaxOf(labels.Select(label => label.X + label.Width), stateRight);
                if (contentRight > scene.ContentRight) continue;
                var contentBottom = Js.MaxOf(labels.Select(label => label.Y + label.Height), rail);
                var candidate = scene.Copy();
                (candidate.PlacedLabels, candidate.UnplacedLabels, candidate.HorizontalOnly) = placed;
                (candidate.Routes, candidate.ContentRight, candidate.ContentBottom) = (routes, contentRight, contentBottom);
                double[] candidateViewBox = [viewBox[0], heightFor(contentBottom)];
                var paths = CopyOf(drawn);
                paths.Set(transition, ink);
                if (RouteSceneIsClear(candidate, candidateViewBox, paths, transition)) return candidate;
            }
            return null;
        }

        // `new Map(map)`
        static JsMap<TKey, TValue> CopyOf<TKey, TValue>(JsMap<TKey, TValue> map) where TKey : notnull
        {
            var copy = new JsMap<TKey, TValue>();
            foreach (var (key, value) in map.Entries) copy.Set(key, value);
            return copy;
        }

        RouteInk DrawnTransition(Transition transition, List<Pt> points)
        {
            var stroke = TransitionStrokeWidth(transition);
            var (_, marker) = Geometry.ArrowClassMap.TryGetValue(VariantOf(transition), out var arrow) ? arrow : Geometry.ArrowClassMap["default"];
            var markerId = ChangeMarks.ChangeMarkerFor(transition.Source, marker, changeReview)!;
            var markerScale = transitionMarkerScales.Has(markerId) ? transitionMarkerScales.Get(markerId) : stroke;
            return RouteProposalClearance.PrepareRouteInk(Geometry.RoundedPathSegments(points, Layout.CORNER), stroke + 4, markerScale);
        }

        // The `id`-less boxes routeInkStaysClear receives next to the states (`node.id === from` is never true for them).
        static Box Obstacle(Rect rect, string? id = null) =>
            new() { Id = id!, X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height, Source = new JsonObject() };

        bool RouteSceneIsClear(Geometry2 scene, double[] viewBox, JsMap<Transition, RouteInk> paths, Transition? changedRoute = null)
        {
            var (width, height) = (viewBox[0], viewBox[1]);
            // Lifecycle uses intrinsic-height Reader fit. Its text budget depends on canvas width.
            if (width > readableWidthBudget || !double.IsFinite(height)) return false;
            bool Contains(Rect rect, double inset = 0) =>
                rect.X >= inset && rect.Y >= inset && rect.X + rect.Width <= width - inset && rect.Y + rect.Height <= height - inset;
            var boxes = states.Values.ToList();
            var junctions = scene.Junctions.Select(junction =>
                (Rect: new Rect(junction.Point.X - 2.6, junction.Point.Y - 2.6, 5.2, 5.2), junction.Bracket)).ToList();
            var initial = Get(mainPath[0]);
            var initialMarker = new Rect(initial.X - 30.5, initial.Cy - 4.5, 29.5, 9);
            List<Rect> labelObstacles = [.. boxes.Select(state => state.Rect), .. junctions.Select(junction => junction.Rect), initialMarker];
            if (labelObstacles.Concat(scene.Frames).Any(box => !Contains(box))) return false;
            var routedRelations = scene.Routes.Entries.Select(entry =>
            {
                // `{ ...edge, junction: route.bracket?.key }`
                var relation = entry.Key.Source.DeepClone().AsObject();
                if (entry.Value.Bracket is { } bracket) relation["junction"] = bracket.Key;
                else relation.Remove("junction");
                return new RoutedRelation(entry.Value.Points, relation);
            }).ToList();
            if (Geometry.CollectRouteRhythmIssues(routedRelations).Count > 0
                || Geometry.CollectAmbiguousCorridors(routedRelations, includeSharedEndpoints: (_, _) => true).Count > 0) return false;

            var labels = scene.PlacedLabels.Entries.ToList();
            bool OwnsLabel(Transition edge, Transition owner)
            {
                var route = scene.Routes.Get(owner)!;
                return owner == edge || (route.Bracket is not null && route.Bracket == scene.Routes.Get(edge)!.Bracket && owner.To == edge.To);
            }
            static bool Clears(CrossingPath path, Rect rect, double gap) => RouteCrossings.DrawnPathRectClearance(path, rect, gap) + 0.0001 >= gap;
            var entries = paths.Entries.ToList();
            // A terminal bypass checks its changed route against peers. A self-loop
            // retry lays out the whole diagram again, so every pair must be clear.
            for (var index = 0; index < entries.Count; index++)
            {
                var (edge, ink) = entries[index];
                var (left, top, right, bottom) = (ink.Path.Bounds[0], ink.Path.Bounds[1], ink.Path.Bounds[2], ink.Path.Bounds[3]);
                if (!Contains(new Rect(left, top, right - left, bottom - top), ink.Stroke / 2)
                    || (ink.Marker is not null && !Contains(ink.Marker.Bounds))) return false;
                if (changedRoute is not null && changedRoute != edge) continue;
                var edgeRoute = scene.Routes.Get(edge)!;
                var foreignJunctions = edgeRoute.Bracket is not null ? junctions.Where(junction => junction.Bracket != edgeRoute.Bracket).ToList() : junctions;
                List<Box> obstacles = [.. boxes.Select(state => Obstacle(state.Rect, state.Id)), .. foreignJunctions.Select(junction => Obstacle(junction.Rect)),
                    Obstacle(initialMarker), .. (changedRoute is not null ? scene.Frames : []).Select(frame => Obstacle(frame))];
                if (!RouteProposalClearance.RouteInkStaysClear(ink, edge.From, edge.To, obstacles,
                    changedRoute is not null ? [] : scene.Frames.Select(frame => new Frame(frame.X, frame.Y, frame.Width, frame.Height)),
                    labels.Select(label => new RouteInkLabel(label.Value, OwnsLabel(edge, label.Key), scene.Routes.Get(label.Key)!.LabelMode == "on")))) return false;
                var peers = changedRoute is not null ? entries : entries.Skip(index + 1).ToList();
                foreach (var (other, peer) in peers)
                {
                    if (other == edge) continue;
                    var otherRoute = scene.Routes.Get(other)!;
                    var sharedBracket = edgeRoute.Bracket is not null && edgeRoute.Bracket == otherRoute.Bracket;
                    if (sharedBracket && edge.To == other.To) continue;
                    if ((changedRoute is null && !sharedBracket && RouteCrossings.VisibleCrossings(ink.Path, peer.Path, 1).Count > 0)
                        || (!sharedBracket && !Clears(peer.Path, ink.Marker!.Bounds, peer.Stroke / 2))
                        || (peer.Marker is not null && ((!sharedBracket && !Clears(ink.Path, peer.Marker.Bounds, ink.Stroke / 2))
                            || Arrowhead.MaskCoversArrowhead(peer.Marker.Bounds, ink.Marker)
                            || (changedRoute is null && Arrowhead.MaskCoversArrowhead(ink.Marker!.Bounds, peer.Marker))))) return false;
                }
            }
            for (var index = 0; index < labels.Count; index++)
            {
                var (owner, placed) = labels[index];
                Rect rect = placed;
                if (!Contains(rect) || labelObstacles.Any(box => Geometry.RectsOverlap(rect, box, 4))
                    || labels.Skip(index + 1).Any(other => Geometry.RectsOverlap(rect, other.Value, 4))) return false;
                var route = scene.Routes.Get(owner)!;
                foreach (var (edge, ink) in paths.Entries)
                {
                    if (Arrowhead.MaskCoversArrowhead(rect, ink.Marker) || ((!OwnsLabel(edge, owner) || route.LabelMode != "on") && !Clears(ink.Path, rect, 4))) return false;
                }
            }
            return true;
        }

        static string Slot(string id, string side) => $"{id}|{side}";

        Geometry2 LayoutScene(LayoutOptions options)
        {
            var (spineGap, rowGap, drop, firstTrack) = options.Spacing;
            var portMode = options.Ports;
            var spineGaps = options.SpineGaps ?? minimumSpineGaps;
            var (clearanceRetry, topSelfLoops, loopLanes) = (options.ClearanceRetry, options.TopSelfLoops, options.LoopLanes);
            // Main-path x positions: each gap fits its row label.
            var cursor = Layout.MARGIN_X;
            for (var index = 0; index < mainPath.Count; index++)
            {
                var state = Get(mainPath[index]);
                state.X = cursor;
                state.Cx = cursor + state.Width / 2;
                cursor += state.Width + Math.Max(spineGap, index < spineGaps.Count ? spineGaps[index] : 26);
            }
            for (var row = 1; row < rowCount; row += 1) PlaceRow(row, rowGap);

            // Shift horizontally so the leftmost element keeps the margin.
            var minX = Js.MinOf(states.Values.Select(state => state.X));
            var dx = Layout.MARGIN_X - minX + options.LeftPad;
            foreach (var state in states.Values) { state.X += dx; state.Cx += dx; }

            var arcs = AssignArcHeights(clearanceRetry, topSelfLoops, loopLanes);
            var arcRise = Js.MaxOf(arcs.Select(arc => arc.Rise!.Value), 0);
            var arcLabelReserve = arcs.Any(arc => HasLabel(arc.Transition)) ? 12 : 0;
            var spineTop = Layout.MARGIN_TOP + arcRise + arcLabelReserve;

            var ports = new JsMap<string, JsMap<object, Port>>();
            Port? PortOf(string id, string side, object key) => ports.Get(Slot(id, side))?.Get(key);
            void RequestPort(string id, string side, object key, double otherX, int order)
            {
                var slot = Slot(id, side);
                if (!ports.Has(slot)) ports.Set(slot, new JsMap<object, Port>());
                if (!ports.Get(slot)!.Has(key)) ports.Get(slot)!.Set(key, new Port { Key = key, OtherX = otherX, Order = order, X = 0 });
            }

            // Connectors cross the gap below row `gap`: single transitions between two
            // rows, composite frame exits, shared buses, and loops between two
            // non-adjacent states of one row.
            var connectors = new List<Connector>();
            foreach (var transition in OfKind("between"))
            {
                if (bracketOf.Has(transition)) continue;
                var down = DepthOf(transition.From) < DepthOf(transition.To);
                var upperId = down ? transition.From : transition.To;
                var lowerId = down ? transition.To : transition.From;
                connectors.Add(new Connector { Kind = "single", Transition = transition, Down = down, UpperId = upperId, LowerId = lowerId, Gap = DepthOf(upperId), Order = transition.Index });
            }
            var frames = new List<Rect>();
            foreach (var bracket in brackets.Values)
            {
                var order = bracket.Transitions[0].Index;
                if (bracket.Frame is not { } frame)
                {
                    connectors.Add(new Connector { Kind = "bracket", Bracket = bracket, Gap = 0, Order = order });
                    continue;
                }
                var first = Get(mainPath[frame.Lo]);
                var last = Get(mainPath[frame.Hi]);
                var rect = new Rect(first.X - Layout.FRAME_PAD, spineTop - Layout.FRAME_PAD, last.X + last.Width - first.X + Layout.FRAME_PAD * 2, Layout.STATE_H + Layout.FRAME_PAD * 2);
                frames.Add(rect);
                foreach (var target in bracket.Targets) connectors.Add(new Connector { Kind = "frame", Bracket = bracket, Rect = rect, LowerId = target, Gap = 0, Order = order });
            }
            // Neighbours in one lower row connect side to side; others loop underneath.
            var rowOrder = rows.Select(list =>
            {
                var sorted = list.ToList();
                Js.Sort(sorted, (a, b) => a.X - b.X);
                return sorted.Select(state => state.Id).ToList();
            }).ToList();
            bool Adjacent(Transition transition) => transition.From != transition.To
                && Math.Abs(rowOrder[DepthOf(transition.From)].IndexOf(transition.From) - rowOrder[DepthOf(transition.From)].IndexOf(transition.To)) == 1;
            var sides = OfKind("same").Where(Adjacent).ToList();
            // Side labels ride on the line for groups of three or more. Reserve their
            // actual height before placing rows: horizontal gap growth cannot clear a
            // label trapped between two full-width parallel strokes.
            var sideGroups = new JsMap<string, List<Transition>>();
            foreach (var transition in sides)
            {
                var pair = new List<string> { transition.From, transition.To };
                Js.SortDefault(pair);
                var key = string.Join(NUL, pair);
                if (!sideGroups.Has(key)) sideGroups.Set(key, []);
                sideGroups.Get(key)!.Add(transition);
            }
            var sideLanes = new List<(List<Transition> Ordered, double Step)>();
            var rowHeights = rows.Select(_ => Layout.STATE_H).ToList();
            foreach (var group in sideGroups.Values)
            {
                bool Rightward(Transition transition) => Get(transition.From).X < Get(transition.To).X;
                var ordered = group.Where(Rightward).Concat(group.Where(transition => !Rightward(transition))).ToList();
                if (ordered.Count > 5)
                {
                    var message = $"{N(ordered.Count)} transitions between the neighbouring states \"{ordered[0].From}\" and \"{ordered[0].To}\" cannot spread apart on the shared edge; at most five stay legible.";
                    throw ctx.Diagnostics.ThrowDiagnosticProblems("Lifecycle validation failed", [message],
                        subject: new JsonObject { ["diagramType"] = "lifecycle" },
                        details: [StructureProblem("lifecycle/crowded-side-transitions", message,
                            new JsonObject { ["collection"] = "transitions", ["from"] = ordered[0].From, ["to"] = ordered[0].To },
                            ["merge the triggers into one transition label"])]);
                }
                var step = Math.Min(20, 48 / (double)(ordered.Count - 1));
                if (ordered.Count > 2)
                {
                    var heights = ordered.Select(transition => HasLabel(transition) ? LabelBox(transition).Height : 0).ToList();
                    step = Math.Max(step, Math.Max(
                        Js.MaxOf(heights.Select(height => height != 0 ? height / 2 + Layout.CLEARANCE : 0)),
                        Js.MaxOf(heights.Skip(1).Select((height, index) => height != 0 && heights[index] != 0 ? (height + heights[index]) / 2 + 4 : 0))));
                    var row = DepthOf(ordered[0].From);
                    // Keep every side port eight pixels inside the rounded state corners.
                    rowHeights[row] = Math.Max(rowHeights[row], step * (ordered.Count - 1) + 16);
                }
                sideLanes.Add((ordered, step));
            }
            foreach (var transition in OfKind("same").Where(transition => !Adjacent(transition)))
            {
                connectors.Add(new Connector { Kind = "loop", Transition = transition, Gap = DepthOf(transition.From), Order = transition.Index });
            }

            foreach (var connector in connectors)
            {
                if (connector.Kind == "single")
                {
                    RequestPort(connector.UpperId!, "bottom", connector, CxOf(connector.LowerId!), connector.Order);
                    RequestPort(connector.LowerId!, "top", connector, CxOf(connector.UpperId!), connector.Order);
                }
                else if (connector.Kind == "frame")
                {
                    RequestPort(connector.LowerId!, "top", connector, connector.Rect.X + connector.Rect.Width / 2, connector.Order);
                }
                else if (connector.Kind == "loop")
                {
                    var (from, to) = (connector.Transition!.From, connector.Transition.To);
                    if (from == to)
                    {
                        RequestPort(from, "bottom", $"{N(connector.Order)}:out", double.PositiveInfinity, 0);
                        RequestPort(from, "bottom", $"{N(connector.Order)}:in", double.PositiveInfinity, 1);
                    }
                    else
                    {
                        RequestPort(from, "bottom", $"{N(connector.Order)}:out", CxOf(to), connector.Order);
                        RequestPort(to, "bottom", $"{N(connector.Order)}:in", CxOf(from), connector.Order);
                    }
                }
                else
                {
                    var (sources, targets) = (connector.Bracket!.Sources, connector.Bracket.Targets);
                    var dropCenter = targets.Sum(CxOf) / targets.Count;
                    var sourceCenter = sources.Sum(CxOf) / sources.Count;
                    foreach (var id in sources) RequestPort(id, "bottom", connector, dropCenter, connector.Order);
                    foreach (var id in targets) RequestPort(id, "top", connector, sourceCenter, connector.Order);
                }
            }
            foreach (var arc in arcs)
            {
                var transition = arc.Transition;
                if (transition.From == transition.To)
                {
                    RequestPort(transition.From, "top", $"{arc.Key}:out", double.PositiveInfinity, 0);
                    RequestPort(transition.From, "top", $"{arc.Key}:in", double.PositiveInfinity, 1);
                }
                else
                {
                    RequestPort(transition.From, "top", $"{arc.Key}:out", CxOf(transition.To), 0);
                    RequestPort(transition.To, "top", $"{arc.Key}:in", CxOf(transition.From), 0);
                }
            }
            DistributePorts(ports, arcs, portMode);
            PlaceFrameExits(connectors, ports, PortOf);

            // Each gap assigns its horizontal runs to tracks, then the next row follows.
            var runs = connectors.Select(connector =>
            {
                if (connector.Kind == "loop")
                {
                    var (from, to) = (connector.Transition!.From, connector.Transition.To);
                    var tops = new List<double> { PortOf(from, "bottom", $"{N(connector.Order)}:out")!.X, PortOf(to, "bottom", $"{N(connector.Order)}:in")!.X };
                    return new Run { Connector = connector, Tops = tops, Bottoms = [], Lo = Js.MinOf(tops), Hi = Js.MaxOf(tops), Straight = false };
                }
                if (connector.Kind == "bracket")
                {
                    var (sources, targets) = (connector.Bracket!.Sources, connector.Bracket.Targets);
                    var tops = sources.Select(id => PortOf(id, "bottom", connector)!.X).ToList();
                    var bottoms = targets.Select(id => PortOf(id, "top", connector)!.X).ToList();
                    var xs = tops.Concat(bottoms).ToList();
                    return new Run { Connector = connector, Tops = tops, Bottoms = bottoms, Lo = Js.MinOf(xs), Hi = Js.MaxOf(xs), Straight = false };
                }
                var top = connector.Kind == "frame" ? connector.ExitX!.Value : PortOf(connector.UpperId!, "bottom", connector)!.X;
                var bottom = PortOf(connector.LowerId!, "top", connector)!.X;
                return new Run { Connector = connector, Tops = [top], Bottoms = [bottom], Lo = Math.Min(top, bottom), Hi = Math.Max(top, bottom), Straight = Math.Abs(top - bottom) < 0.5 };
            }).ToList();
            var rowTop = new List<double> { spineTop };
            var trackY = new List<Func<int, double>>();
            for (var row = 0; row < rowCount; row += 1)
            {
                foreach (var state in rows[row])
                {
                    state.Y = rowTop[row];
                    state.Height = rowHeights[row];
                    state.Cy = rowTop[row] + state.Height / 2;
                }
                var bottom = rowTop[row] + rowHeights[row];
                var active = runs.Where(run => run.Connector.Gap == row).ToList();
                var count = AssignTracks(active);
                if (clearanceRetry && count != 0)
                {
                    var heights = new double[count];
                    foreach (var run in active)
                    {
                        if (run.Connector.Kind == "loop" && HasLabel(run.Connector.Transition!))
                        {
                            heights[run.Track!.Value] = Math.Max(heights[run.Track.Value], LabelBox(run.Connector.Transition!).Height);
                        }
                    }
                    var y = new List<double> { bottom + Math.Max(firstTrack, heights[0] / 2 + Layout.CLEARANCE) };
                    for (var i = 1; i < count; i += 1)
                    {
                        y.Add(y[i - 1] + Math.Max(Math.Max(Layout.TRACK_STEP, (heights[i - 1] + heights[i]) / 2 + 4),
                            Math.Max(heights[i - 1], heights[i]) / 2 + Layout.CLEARANCE));
                    }
                    trackY.Add(track => y[track]);
                    if (row + 1 < rowCount) rowTop.Add(y[^1] + Math.Max(drop, heights[^1] / 2 + Layout.CLEARANCE));
                    continue;
                }
                trackY.Add(track => bottom + firstTrack + track * Layout.TRACK_STEP);
                if (row + 1 < rowCount) rowTop.Add((count != 0 ? trackY[row](count - 1) : bottom + firstTrack) + drop);
            }
            double RowBottom(int row) => rowTop[row] + rowHeights[row];

            // Routes, keyed by transition.
            var routes = new JsMap<Transition, Route>();
            var junctions = new List<(Pt Point, Bracket Bracket)>();
            foreach (var (index, transition) in spineEdges.Entries)
            {
                var from = Get(mainPath[index]);
                var to = Get(mainPath[index + 1]);
                routes.Set(transition, new Route { Points = [new Pt(from.X + from.Width, from.Cy), new Pt(to.X, to.Cy)], Segment = 0, LabelMode = "above" });
            }
            foreach (var arc in arcs)
            {
                var transition = arc.Transition;
                var @out = PortOf(transition.From, "top", $"{arc.Key}:out")!.X;
                var inn = PortOf(transition.To, "top", $"{arc.Key}:in")!.X;
                var y = spineTop - arc.Rise!.Value;
                var raised = topSelfLoops is not null && topSelfLoops.Has(transition);
                routes.Set(transition, new Route
                {
                    Points = [new Pt(@out, spineTop), new Pt(@out, y), new Pt(inn, y), new Pt(inn, spineTop)],
                    Segment = 1,
                    LabelMode = raised ? "above" : "on",
                    AlignLoopLabel = loopLanes && raised,
                });
            }
            foreach (var run in runs)
            {
                var connector = run.Connector;
                var gap = connector.Gap;
                var y = trackY[gap](run.Track ?? 0);
                var upper = RowBottom(gap);
                var lower = gap + 1 < rowTop.Count ? rowTop[gap + 1] : double.NaN;
                if (connector.Kind == "loop")
                {
                    var (a, b) = (run.Tops[0], run.Tops[1]);
                    routes.Set(connector.Transition!, new Route { Points = [new Pt(a, upper), new Pt(a, y), new Pt(b, y), new Pt(b, upper)], Segment = 1, LabelMode = "on" });
                    continue;
                }
                if (connector.Kind is "single" or "frame")
                {
                    var top = run.Tops[0];
                    var bottom = run.Bottoms[0];
                    var start = connector.Kind == "frame" ? connector.Rect.Y + connector.Rect.Height : upper;
                    List<Pt> down = run.Straight
                        ? [new Pt(top, start), new Pt(top, lower)]
                        : [new Pt(top, start), new Pt(top, y), new Pt(bottom, y), new Pt(bottom, lower)];
                    if (connector.Kind == "single")
                    {
                        var points = connector.Down ? down : Enumerable.Reverse(down).ToList();
                        routes.Set(connector.Transition!, new Route { Points = points, Segment = connector.Down ? points.Count - 2 : 0, LabelMode = "beside" });
                    }
                    else
                    {
                        var index = 0;
                        foreach (var transition in connector.Bracket!.Transitions.Where(transition => transition.To == connector.LowerId))
                        {
                            routes.Set(transition, new Route { Points = down, Segment = down.Count - 2, LabelMode = index != 0 ? "none" : "beside", Bracket = connector.Bracket });
                            index++;
                        }
                    }
                    continue;
                }
                var bracket = connector.Bracket!;
                var labelled = new JsSet<string>();
                foreach (var transition in bracket.Transitions)
                {
                    var tick = PortOf(transition.From, "bottom", connector)!.X;
                    var dropX = PortOf(transition.To, "top", connector)!.X;
                    List<Pt> points = Math.Abs(tick - dropX) < 0.5
                        ? [new Pt(tick, upper), new Pt(tick, lower)]
                        : [new Pt(tick, upper), new Pt(tick, y), new Pt(dropX, y), new Pt(dropX, lower)];
                    var owner = !labelled.Has(transition.To);
                    labelled.Add(transition.To);
                    routes.Set(transition, new Route { Points = points, Segment = points.Count - 2, LabelMode = owner ? "beside" : "none", Bracket = bracket });
                }
                foreach (var x in run.Tops.Concat(run.Bottoms))
                {
                    if (x > run.Lo + 0.5 && x < run.Hi - 0.5) junctions.Add((new Pt(x, y), bracket));
                }
            }
            // Parallel transitions between two neighbours spread symmetrically around
            // the shared edge, left-to-right ones first; a reciprocal pair lands at ±10.
            foreach (var (ordered, step) in sideLanes)
            {
                for (var index = 0; index < ordered.Count; index++)
                {
                    var transition = ordered[index];
                    var from = Get(transition.From);
                    var to = Get(transition.To);
                    var y = from.Cy + (index - (ordered.Count - 1) / 2.0) * step;
                    List<Pt> points = from.X < to.X ? [new Pt(from.X + from.Width, y), new Pt(to.X, y)] : [new Pt(from.X, y), new Pt(to.X + to.Width, y)];
                    // With three or more parallels the inner strokes leave no lane for a
                    // floating label, so their labels ride on the line like arc labels.
                    routes.Set(transition, new Route { Points = points, Segment = 0, LabelMode = ordered.Count > 2 ? "on" : "above" });
                }
            }

            var stateRight = Js.MaxOf(states.Values.Select(state => state.X + state.Width));
            var (placedLabels, unplacedLabels, horizontalOnly) = PlaceLabelsWithOutsideReturn(routes, frames, stateRight + options.RightPad);
            var boxes = states.Values.Select(state => state.Rect).Concat(placedLabels.Values.Select(placed => (Rect)placed)).ToList();
            var contentBottom = Math.Max(
                Js.MaxOf(boxes.Select(box => box.Y + box.Height)),
                Js.MaxOf(routes.Values.SelectMany(route => route.Points.Select(point => point.Y))));
            var contentRight = Js.MaxOf(boxes.Select(box => box.X + box.Width));
            return new Geometry2
            {
                Ports = portMode, Routes = routes, Junctions = junctions, Frames = frames, ContentBottom = contentBottom, ContentRight = contentRight,
                PlacedLabels = placedLabels, UnplacedLabels = unplacedLabels, HorizontalOnly = horizontalOnly,
            };
        }

        // A return from the last row to the initial state can avoid crossing the
        // branches by using the outside margin. Keep ordinary returns in their gap.
        (JsMap<Transition, Placed> PlacedLabels, List<Transition> UnplacedLabels, JsSet<Transition> HorizontalOnly) PlaceLabelsWithOutsideReturn(
            JsMap<Transition, Route> routes, List<Rect> frames, double contentRight)
        {
            if (rowCount < 2) return PlaceLabels(routes, contentRight);
            var initial = Get(mainPath[0]);
            var returns = OfKind("between").Where(transition => transition.To == initial.Id && DepthOf(transition.From) == rowCount - 1).ToList();
            if (returns.Count != 1) return PlaceLabels(routes, contentRight);
            var transition = returns[0];
            var original = routes.Get(transition);
            if (original is null || original.Points.Count < 4) return PlaceLabels(routes, contentRight);

            // `new Set(points)`: the routes of one frame exit share a points array.
            var distinctPoints = new List<List<Pt>>();
            foreach (var route in routes.Values)
            {
                if (route != original && !distinctPoints.Any(points => ReferenceEquals(points, route.Points))) distinctPoints.Add(route.Points);
            }
            var obstacles = distinctPoints.Select(points => Geometry.PolylineSegments(points)).ToList();
            var originalSegments = Geometry.PolylineSegments(original.Points);
            var crossed = obstacles.Count(route => originalSegments.Any(a =>
                route.Any(b => Geometry.ProperSegmentIntersection(a.Start, a.End, b.Start, b.End) is not null)));
            if (crossed < 3) return PlaceLabels(routes, contentRight);

            var from = Get(transition.From);
            var routeBoxes = obstacles.SelectMany(route => route).Select(segment => new Rect(
                Math.Min(segment.Start.X, segment.End.X), Math.Min(segment.Start.Y, segment.End.Y),
                Math.Abs(segment.Start.X - segment.End.X), Math.Abs(segment.Start.Y - segment.End.Y))).ToList();
            var lowest = Js.MaxOf(routeBoxes.Select(box => box.Y + box.Height), from.Y + from.Height);
            var bottom = lowest + 28;
            const double rail = 18;
            if (HasLabel(transition) && from.Cx - rail < LabelBox(transition).Width + 2 * Layout.CORNER) return PlaceLabels(routes, contentRight);
            // Enter below the UML initial marker; the left rail is outside its dot.
            var entry = initial.Cy + 18;
            List<Pt> points = [new Pt(from.Cx, from.Y + from.Height), new Pt(from.Cx, bottom), new Pt(rail, bottom), new Pt(rail, entry), new Pt(initial.X, entry)];
            var obstaclesOutside = states.Values.Where(state => state != from && state != initial).Select(state => state.Rect)
                .Concat(frames).Concat(routeBoxes).ToList();
            // `segmentRectClearance(segment, box) < CLEARANCE`: a null clearance compares as 0.
            if (Geometry.PolylineSegments(points).Any(segment => obstaclesOutside.Any(box => (Geometry.SegmentRectClearance(segment, box) ?? 0) < Layout.CLEARANCE)))
                return PlaceLabels(routes, contentRight);

            routes.Set(transition, new Route { Points = points, Segment = 1, LabelMode = "on" });
            var placed = PlaceLabels(routes, contentRight);
            if (placed.UnplacedLabels.Count == 0) return placed;
            routes.Set(transition, original);
            return PlaceLabels(routes, contentRight);
        }

        // A composite exit leaves the frame directly above its target when possible,
        // clear of the inner phases' own connectors and of sibling exits.
        void PlaceFrameExits(List<Connector> connectors, JsMap<string, JsMap<object, Port>> ports, Func<string, string, object, Port?> portOf)
        {
            var frameConnectors = connectors.Where(connector => connector.Kind == "frame").ToList();
            foreach (var connector in frameConnectors)
            {
                var (rect, bracket) = (connector.Rect, connector.Bracket!);
                var inner = mainPath.Skip(bracket.Frame!.Value.Lo).Take(bracket.Frame.Value.Hi - bracket.Frame.Value.Lo + 1)
                    .SelectMany(id => (ports.Get(Slot(id, "bottom"))?.Values ?? []).Select(port => port.X)).ToList();
                // `other.rect === rect`: frame connectors of one bracket share its rect object.
                var taken = inner.Concat(frameConnectors.Where(other => other.Bracket == bracket && other.ExitX is not null).Select(other => other.ExitX!.Value)).ToList();
                var target = portOf(connector.LowerId!, "top", connector)!;
                var low = rect.X + 16;
                var high = rect.X + rect.Width - 16;
                var wanted = Math.Min(high, Math.Max(low, target.X));
                bool Free(double x) => x >= low && x <= high && taken.All(other => Math.Abs(other - x) >= 14);
                var exitX = wanted;
                for (var step = 0; step <= 40 && !Free(exitX); step += 1)
                {
                    exitX = ((double[])[wanted + step * 7, wanted - step * 7]).Cast<double?>().FirstOrDefault(x => Free(x!.Value)) ?? exitX;
                }
                connector.ExitX = exitX;
                // Snap the target's port to the exit when that keeps its spacing.
                var delta = Math.Abs(exitX - target.X);
                if (delta >= 0.5 && delta < 24)
                {
                    var state = Get(connector.LowerId!);
                    var others = ports.Get(Slot(connector.LowerId!, "top"))!.Values.Where(port => port != target).ToList();
                    if (exitX >= state.X + 12 && exitX <= state.X + state.Width - 12 && others.All(port => Math.Abs(port.X - exitX) >= 12))
                    {
                        target.X = exitX;
                    }
                    else if (delta < 16)
                    {
                        connector.ExitX = ((double[])[target.X, exitX + Math.Sign(Js.Or(exitX - target.X, 1)) * (16 - delta)]).Cast<double?>().FirstOrDefault(x => Free(x!.Value)) ?? exitX;
                    }
                }
            }
        }

        // Each lower row starts every state under the states it connects to in the
        // row above; overlapping blocks merge and centre on their combined ideal.
        void PlaceRow(int row, double rowGap)
        {
            var members = rows[row];
            var ideal = new JsMap<string, double>();
            foreach (var state in members)
            {
                var xs = transitions.SelectMany(transition =>
                {
                    var other = transition.To == state.Id ? transition.From : transition.From == state.Id ? transition.To : null;
                    return Truthy(other) && depth.Has(other!) && DepthOf(other!) == row - 1 ? (double[])[Get(other!).Cx] : [];
                }).ToList();
                if (xs.Count > 0) ideal.Set(state.Id, xs.Sum() / xs.Count);
            }
            if (row == 1)
            {
                foreach (var bracket in brackets.Values)
                {
                    var center = bracket.Sources.Sum(id => Get(id).Cx) / bracket.Sources.Count;
                    foreach (var id in bracket.Targets) ideal.Set(id, center);
                }
            }
            var fallback = Js.MaxOf(mainPath.Select(id => Get(id).Cx)) + 1;
            var blocks = new List<Block>();
            var grouped = new JsSet<string>();
            foreach (var state in members)
            {
                if (grouped.Has(state.Id)) continue;
                var bracket = row == 1 ? bracketTargets.Get(state.Id) : null;
                var list = bracket is not null ? bracket.Targets.Select(Get).ToList() : [state];
                foreach (var member in list) grouped.Add(member.Id);
                blocks.Add(new Block { Members = list, Ideal = ideal.Has(state.Id) ? ideal.Get(state.Id) : fallback, Weight = ideal.Has(state.Id) ? list.Count : 0.05, Order = members.IndexOf(state) });
            }
            // Neighbours joined by a labelled transition keep room for its label.
            double GapBetween(State left, State right) => Js.MaxOf(transitions
                .Where(transition => HasLabel(transition) && ((transition.From == left.Id && transition.To == right.Id)
                    || (transition.From == right.Id && transition.To == left.Id)))
                .Select(transition => LabelBox(transition).Width + 32), rowGap);
            Js.Sort(blocks, (a, b) => Js.Or(a.Ideal - b.Ideal, a.Order - b.Order));
            // Lay a cluster of blocks side by side and return each block's centre offset.
            (double Width, List<double> Offsets) Arrange(List<Block> list)
            {
                var offsets = new List<double>();
                double x = 0;
                State? previous = null;
                foreach (var block in list)
                {
                    var start = x;
                    foreach (var member in block.Members)
                    {
                        if (previous is not null) x += GapBetween(previous, member);
                        member.Offset = x;
                        x += member.Width;
                        previous = member;
                    }
                    offsets.Add((start + x) / 2);
                }
                return (x, offsets.Select(offset => offset - x / 2).ToList());
            }
            // A cluster's centre is the weighted mean of (ideal - offset) over its
            // blocks, which minimises their squared drift.
            (double Width, double X) Centre(List<Block> list)
            {
                var (width, offsets) = Arrange(list);
                var weight = list.Sum(block => block.Weight);
                return (width, list.Select((block, index) => block.Weight * (block.Ideal - offsets[index])).Sum() / weight);
            }
            var clusters = new List<List<Block>>();
            foreach (var block in blocks)
            {
                clusters.Add([block]);
                while (clusters.Count > 1)
                {
                    var last = clusters[^1];
                    var previous = clusters[^2];
                    var a = Centre(previous);
                    var b = Centre(last);
                    if (a.X + a.Width / 2 + GapBetween(previous[^1].Members[^1], last[0].Members[0]) <= b.X - b.Width / 2) break;
                    clusters.RemoveRange(clusters.Count - 2, 2);
                    clusters.Add([.. previous, .. last]);
                }
            }
            foreach (var cluster in clusters)
            {
                var (width, x) = Centre(cluster);
                Arrange(cluster);
                foreach (var block in cluster)
                {
                    foreach (var member in block.Members)
                    {
                        member.X = x - width / 2 + member.Offset;
                        member.Cx = member.X + member.Width / 2;
                    }
                }
            }
        }

        // Arcs nest by span: a shorter arc stays lower; overlapping spans never share a level.
        List<Arc> AssignArcHeights(bool clearanceRetry, JsSet<Transition>? topSelfLoops, bool loopLanes)
        {
            var arcs = OfKind("arc").Select((transition, index) =>
            {
                var a = spineIndex.Get(transition.From);
                var b = spineIndex.Get(transition.To);
                return new Arc { Transition = transition, Key = $"arc{N(transition.Index)}", Lo = Math.Min(a, b), Hi = Math.Max(a, b), Index = index };
            }).ToList();
            static bool IsLoop(Arc arc) => arc.Lo == arc.Hi;
            bool IsRaised(Arc arc) => IsLoop(arc) && topSelfLoops is not null && topSelfLoops.Has(arc.Transition);
            static int Span(Arc arc) => arc.Hi - arc.Lo;
            static bool Encloses(Arc outer, Arc inner) => outer.Lo < inner.Lo && inner.Hi < outer.Hi;
            // Keep each raised loop above short incident arcs and below the shortest enclosing arc.
            if (loopLanes)
            {
                foreach (var arc in arcs)
                {
                    arc.Rank = IsRaised(arc)
                        ? Js.MinOf(arcs.Where(other => Encloses(other, arc)).Select(other => Span(other) - 0.5), mainPath.Count)
                        : Span(arc);
                }
            }
            var sorted = arcs.ToList();
            Js.Sort(sorted, (left, right) => Js.Or(Js.Or(Js.Or(
                loopLanes ? left.Rank - right.Rank : (IsRaised(left) ? 1 : 0) - (IsRaised(right) ? 1 : 0),
                Span(left) - Span(right)), left.Lo - right.Lo), left.Index - right.Index));
            foreach (var arc in sorted)
            {
                var blocking = sorted.Where(other => other.Rise is not null
                    && ((loopLanes && IsRaised(other) && Encloses(arc, other))
                        || (IsRaised(arc) && other.Lo <= arc.Lo && arc.Lo <= other.Hi)
                        || (other.Lo < arc.Hi && arc.Lo < other.Hi) || (IsLoop(other) && !IsRaised(other) && arc.Lo < other.Lo && other.Lo < arc.Hi)
                        || (other.Lo == arc.Lo && other.Hi == arc.Hi)
                        || (clearanceRetry && ((other.Lo == other.Hi && !IsRaised(other) && arc.Lo <= other.Lo && other.Lo <= arc.Hi)
                            || ((other.Hi == arc.Lo || arc.Hi == other.Lo) && HasLabel(other.Transition) && HasLabel(arc.Transition)))))).ToList();
                arc.LabelHeight = HasLabel(arc.Transition) ? LabelBox(arc.Transition).Height : 0;
                arc.Rise = Js.MaxOf(blocking.Select(other =>
                {
                    var centeredClearance = (other.LabelHeight + arc.LabelHeight) / 2 + 4;
                    // A raised loop reserves its entire mask above the lower rail.
                    var aboveClearance = loopLanes && IsRaised(other) ? Layout.LABEL_GAP + other.LabelHeight + arc.LabelHeight / 2 + Layout.CORNER : 0;
                    return other.Rise!.Value + Math.Max(Math.Max(Layout.ARC_STEP, centeredClearance), aboveClearance);
                }), Layout.ARC_BASE);
            }
            return arcs;
        }

        // Port order on one side avoids crossings: connections toward the left use
        // the left part of the side, connections toward the right the right part.
        // Nested arcs put the outer (higher) arc's port furthest out and spread evenly;
        // every other port moves toward its partner so connectors can drop straight.
        void DistributePorts(JsMap<string, JsMap<object, Port>> ports, List<Arc> arcs, string mode)
        {
            var arcRise = new JsMap<string, double>();
            foreach (var arc in arcs) { arcRise.Set($"{arc.Key}:out", arc.Rise!.Value); arcRise.Set($"{arc.Key}:in", arc.Rise!.Value); }
            // Lower-row tops follow the upper ports they connect to, so place them last.
            bool LowerTop(string slot) => slot.EndsWith("|top", StringComparison.Ordinal) && !OnSpine(slot.Split('|')[0]);
            var slots = ports.Entries.ToList();
            Js.Sort(slots, (a, b) => (LowerTop(a.Key) ? 1 : 0) - (LowerTop(b.Key) ? 1 : 0));
            foreach (var (slot, entries) in slots)
            {
                var id = slot.Split('|')[0];
                var state = Get(id);
                var list = entries.Values.ToList();
                if (LowerTop(slot))
                {
                    foreach (var port in list)
                    {
                        var upper = port.Key is Connector { Kind: "single" } connector ? ports.Get(Slot(connector.UpperId!, "bottom"))?.Get(port.Key) : null;
                        if (upper is not null) port.OtherX = upper.X;
                    }
                }
                Js.Sort(list, (left, right) =>
                {
                    var leftDirection = Math.Sign(left.OtherX - state.Cx);
                    var rightDirection = Math.Sign(right.OtherX - state.Cx);
                    if (leftDirection != rightDirection) return leftDirection - rightDirection;
                    double? leftRise = left.Key is string leftKey && arcRise.Has(leftKey) ? arcRise.Get(leftKey) : null;
                    double? rightRise = right.Key is string rightKey && arcRise.Has(rightKey) ? arcRise.Get(rightKey) : null;
                    if (leftRise is { } ll && rightRise is { } rl && ll != rl)
                    {
                        // An outer arc's riser must stay outside every inner span it rises past.
                        return leftDirection < 0 ? ll - rl : rl - ll;
                    }
                    return Js.Or(left.OtherX - right.OtherX, left.Order - right.Order);
                });
                var usable = state.Width - Layout.PORT_PAD * 2;
                var step = list.Count > 1 ? Math.Min(Layout.PORT_STEP, usable / (list.Count - 1)) : 0;
                var xs = mode == "even" || (OnSpine(id) && slot.EndsWith("|top", StringComparison.Ordinal))
                    ? list.Select((_, index) => state.Cx - (step * (list.Count - 1)) / 2 + index * step).ToList()
                    : FitPorts(list.Select(port => port.OtherX).ToList(), step, state.X + Layout.PORT_PAD, state.X + state.Width - Layout.PORT_PAD);
                for (var index = 0; index < list.Count; index++) list[index].X = Js.Round(xs[index] * 10) / 10;
            }
            SnapPorts(ports, mode);
        }

        // Ordered ports as close to their wanted x as the step and side allow: a pool
        // of adjacent violators (isotonic regression on wanted - index * step).
        static List<double> FitPorts(List<double> wanted, double step, double low, double high)
        {
            var n = wanted.Count;
            var top = high - step * (n - 1);
            double Clamp(double x) => Math.Min(Math.Max(x, low), Math.Max(low, top));
            var pools = new List<Pool>();
            for (var index = 0; index < n; index++)
            {
                var x = wanted[index];
                pools.Add(new Pool { Sum = (double.IsFinite(x) ? x : x > 0 ? high : low) - index * step, Count = 1 });
                while (pools.Count > 1 && pools[^2].Sum / pools[^2].Count > pools[^1].Sum / pools[^1].Count)
                {
                    var last = pools[^1];
                    pools.RemoveAt(pools.Count - 1);
                    pools[^1].Sum += last.Sum;
                    pools[^1].Count += last.Count;
                }
            }
            return pools.SelectMany(pool => Enumerable.Repeat(Clamp(pool.Sum / pool.Count), pool.Count)).Select((x, index) => x + index * step).ToList();
        }

        // A nearly vertical connector becomes exactly vertical when a port can move
        // without crowding its neighbours; otherwise its jog widens to a readable run.
        void SnapPorts(JsMap<string, JsMap<object, Port>> ports, string mode)
        {
            bool Fits(string id, string side, Port moving, double x)
            {
                var state = Get(id);
                return x >= state.X + Layout.PORT_PAD - 8 && x <= state.X + state.Width - Layout.PORT_PAD + 8
                    && ports.Get(Slot(id, side))!.Values.All(other => other == moving || Math.Abs(other.X - x) >= 12);
            }
            foreach (var (slot, entries) in ports.Entries)
            {
                if (!slot.EndsWith("|top", StringComparison.Ordinal)) continue;
                var lowerId = slot.Split('|')[0];
                if (OnSpine(lowerId)) continue;
                // Validate the final group, since neighboring ports may move together.
                var group = entries.Values.ToList();
                Js.Sort(group, (a, b) => a.X - b.X);
                var state = Get(lowerId);
                var targets = group.Select(port => port.Key is Connector { Kind: "single" } connector
                    ? ports.Get(Slot(connector.UpperId!, "bottom"))?.Get(port.Key)?.X : null).ToList();
                if (targets.Select((x, index) => x is { } value && double.IsFinite(value)
                    && value >= state.X + Layout.PORT_PAD - 8 && value <= state.X + state.Width - Layout.PORT_PAD + 8
                    && (index == 0 || value - targets[index - 1]!.Value >= 12)).All(ok => ok))
                {
                    for (var index = 0; index < group.Count; index++) group[index].X = targets[index]!.Value;
                    continue;
                }
                foreach (var port in entries.Values)
                {
                    var connector = port.Key as Connector;
                    if (connector?.Kind == "single")
                    {
                        var upperPort = ports.Get(Slot(connector.UpperId!, "bottom"))!.Get(connector)!;
                        var delta = Math.Abs(upperPort.X - port.X);
                        if (delta < 0.5 || (delta >= 16 && mode == "even")) continue;
                        if (Fits(lowerId, "top", port, upperPort.X)) port.X = upperPort.X;
                        else if (delta >= 16) continue;
                        else if (Fits(connector.UpperId!, "bottom", upperPort, port.X)) upperPort.X = port.X;
                        else
                        {
                            var away = Js.Or(Math.Sign(port.X - upperPort.X), 1);
                            var pushed = ((double[])[upperPort.X + away * 16, upperPort.X - away * 16]).Cast<double?>().FirstOrDefault(x => Fits(lowerId, "top", port, x!.Value));
                            if (pushed is { } value) port.X = value;
                        }
                    }
                    else if (connector?.Kind == "bracket")
                    {
                        // A drop next to a tick would leave a micro run on the shared bus.
                        var ticks = connector.Bracket!.Sources.Select(id => ports.Get(Slot(id, "bottom"))!.Get(connector)!.X).ToList();
                        var near = ticks.Cast<double?>().FirstOrDefault(x => Math.Abs(x!.Value - port.X) >= 0.5 && Math.Abs(x.Value - port.X) < 16);
                        if (near is { } value && Fits(lowerId, "top", port, value)) port.X = value;
                    }
                }
            }
        }

        // Greedy interval tracks for one gap, trying several orderings and keeping
        // the one with the fewest crossings.
        static int AssignTracks(List<Run> runs)
        {
            var needs = runs.Where(run => !run.Straight).ToList();
            if (needs.Count == 0) return 0;
            static double Direction(Run run) => run.Bottoms.Count > 0 ? Math.Sign(Mean(run.Bottoms) - Mean(run.Tops)) : 0;
            static double Start(Run run) => Mean(run.Tops);
            static double ByStart(Run a, Run b) => Direction(a) >= 0 ? Start(b) - Start(a) : Start(a) - Start(b);
            static double LoopsFirst(Run a, Run b) => (a.Bottoms.Count > 0 ? 1 : 0) - (b.Bottoms.Count > 0 ? 1 : 0);
            List<Run> Sorted(Func<Run, Run, double> compare)
            {
                var copy = needs.ToList();
                Js.Sort(copy, compare);
                return copy;
            }
            var orderings = new List<List<Run>>
            {
                Sorted((a, b) => Js.Or(Direction(b) - Direction(a), ByStart(a, b))),
                Sorted((a, b) => Js.Or(Direction(a) - Direction(b), ByStart(a, b))),
                Sorted((a, b) => (a.Hi - a.Lo) - (b.Hi - b.Lo)),
                Sorted((a, b) => Js.Or(LoopsFirst(a, b), (a.Hi - a.Lo) - (b.Hi - b.Lo))),
                Sorted((a, b) => Js.Or(-LoopsFirst(a, b), (a.Hi - a.Lo) - (b.Hi - b.Lo))),
            };
            (JsMap<Run, int> Assignment, int Crossings, int Count)? best = null;
            foreach (var ordering in orderings)
            {
                var tracks = new List<List<Run>>();
                var assignment = new JsMap<Run, int>();
                foreach (var run in ordering)
                {
                    var track = 0;
                    while (track < tracks.Count && tracks[track].Any(other => other.Lo - 10 < run.Hi && run.Lo < other.Hi + 10)) track += 1;
                    if (track == tracks.Count) tracks.Add([]);
                    tracks[track].Add(run);
                    assignment.Set(run, track);
                }
                var crossings = CountCrossings(runs, assignment);
                if (best is null || crossings < best.Value.Crossings || (crossings == best.Value.Crossings && tracks.Count < best.Value.Count))
                {
                    best = (assignment, crossings, tracks.Count);
                }
            }
            foreach (var run in needs) run.Track = best!.Value.Assignment.Get(run);
            return best!.Value.Count;
        }

        static int CountCrossings(List<Run> runs, JsMap<Run, int> assignment)
        {
            // Verticals run from the upper row (y 0) to a track, then on to the lower row (y 1000).
            var pieces = runs.Select(run =>
            {
                if (!assignment.Has(run)) return (Verticals: new List<(double X, double Y1, double Y2)> { (run.Tops[0], 0, 1000) }, Horizontals: new List<(double Y, double X1, double X2)>());
                var y = 10 + (double)assignment.Get(run);
                return (
                    Verticals: run.Tops.Select(x => (X: x, Y1: 0.0, Y2: y)).Concat(run.Bottoms.Select(x => (X: x, Y1: y, Y2: 1000.0))).ToList(),
                    Horizontals: new List<(double Y, double X1, double X2)> { (y, run.Lo, run.Hi) });
            }).ToList();
            var count = 0;
            for (var left = 0; left < pieces.Count; left += 1)
            {
                for (var right = 0; right < pieces.Count; right += 1)
                {
                    if (left == right) continue;
                    foreach (var (x, y1, y2) in pieces[left].Verticals)
                    {
                        foreach (var (y, x1, x2) in pieces[right].Horizontals)
                        {
                            if (x > x1 + 0.5 && x < x2 - 0.5 && y > y1 && y < y2) count += 1;
                        }
                    }
                }
            }
            return count;
        }

        // Labels sit beside the segment that enters the target (or leaves the lower
        // row), above main-path arrows, and on arc and lower-loop runs. Every
        // candidate keeps clear of other routes, states and labels.
        (JsMap<Transition, Placed> PlacedLabels, List<Transition> UnplacedLabels, JsSet<Transition> HorizontalOnly) PlaceLabels(JsMap<Transition, Route> routes, double contentRight)
        {
            var placedLabels = new JsMap<Transition, Placed>();
            var unplacedLabels = new List<Transition>();
            var horizontalOnly = new JsSet<Transition>();
            JsMap<Transition, ArrowheadMarker?>? arrowheads = null;
            if (compactSpine)
            {
                arrowheads = new();
                foreach (var (edge, route) in routes.Entries) arrowheads.Set(edge, DrawnTransition(edge, route.Points).Marker);
            }
            var markers = arrowheads?.Values.ToList();
            List<Segment> SegmentsOf(Transition transition) => Geometry.PolylineSegments(routes.Get(transition)?.Points ?? []);
            List<Transition> Siblings(Transition transition)
            {
                var bracket = routes.Get(transition)?.Bracket;
                return bracket is not null ? bracket.Transitions.Where(other => other.To == transition.To).ToList() : [transition];
            }
            List<Transition> Others(Transition transition)
            {
                var siblings = Siblings(transition);
                return transitions.Where(other => !siblings.Contains(other)).ToList();
            }
            foreach (var transition in transitions)
            {
                var route = routes.Get(transition);
                if (route is null || route.LabelMode == "none" || !HasLabel(transition)) continue;
                var (width, height) = LabelBox(transition);
                var (start, end) = (route.Points[route.Segment], route.Points[route.Segment + 1]);
                var candidates = new List<Placed>();
                Placed At(double cx, double cy) => new(cx - width / 2, cy - height / 2, width, height, cx, cy);
                if (route.LabelMode == "above")
                {
                    var mid = (start.X + end.X) / 2;
                    candidates.Add(At(mid, start.Y - Layout.LABEL_GAP - height / 2));
                    candidates.Add(At(mid, start.Y + Layout.LABEL_GAP + height / 2));
                    if (route.AlignLoopLabel)
                    {
                        // Align the mask with either end of the rail to clear taller risers.
                        var shift = Math.Max(0, (width - Math.Abs(end.X - start.X)) / 2);
                        if (shift != 0) foreach (var x in (double[])[mid - shift, mid + shift]) candidates.Add(At(x, start.Y - Layout.LABEL_GAP - height / 2));
                    }
                    // A short spine gap can put the label beside the wide end of the
                    // arrowhead. In the compact layout, also try beyond the marker.
                    var marker = arrowheads?.Get(transition);
                    if (marker is not null)
                    {
                        var top = marker.Bounds.Y;
                        var bottom = top + marker.Bounds.Height;
                        if (top <= start.Y - Layout.LABEL_GAP) candidates.Add(At(mid, top - 1 - height / 2));
                        if (bottom >= start.Y + Layout.LABEL_GAP) candidates.Add(At(mid, bottom + 1 + height / 2));
                    }
                }
                else if (route.LabelMode == "on")
                {
                    foreach (var fraction in (double[])[0.5, 0.35, 0.65, 0.2, 0.8])
                    {
                        candidates.Add(At(start.X + (end.X - start.X) * fraction, start.Y));
                    }
                }
                else
                {
                    // `a !== start` compares point arrays by reference: only the segment's own start index is excluded.
                    var verticals = route.Points.Skip(1).Select((point, index) => (A: route.Points[index], B: point, Index: index))
                        .Where(pair => Math.Abs(pair.A.X - pair.B.X) < 0.5).ToList();
                    var preferred = new List<(Pt A, Pt B)> { (start, end) };
                    preferred.AddRange(verticals.Where(pair => pair.Index != route.Segment).Select(pair => (pair.A, pair.B)));
                    var rowState = Get(DepthOf(transition.To) < DepthOf(transition.From) ? transition.From : transition.To);
                    foreach (var (a, b) in preferred)
                    {
                        var x = a.X;
                        var mid = (a.Y + b.Y) / 2;
                        var sides = x <= rowState.Cx ? (int[])[-1, 1] : [1, -1];
                        foreach (var side in sides)
                        {
                            foreach (var shift in (double[])[0, -10, 10]) candidates.Add(At(x + side * (Layout.LABEL_GAP + width / 2), mid + shift));
                        }
                    }
                    var horizontal = route.Points.Skip(1).Select((point, index) => (A: route.Points[index], B: point)).Cast<(Pt A, Pt B)?>()
                        .FirstOrDefault(pair => Math.Abs(pair!.Value.A.Y - pair.Value.B.Y) < 0.5 && Math.Abs(pair.Value.A.X - pair.Value.B.X) > width + 8);
                    if (horizontal is { } h) candidates.Add(At((h.A.X + h.B.X) / 2, h.A.Y));
                }
                var otherSegments = Others(transition).SelectMany(SegmentsOf).ToList();
                var ownSegments = Siblings(transition).SelectMany(SegmentsOf).ToList();
                bool InX(Placed rect) => rect.X >= 8 && rect.X + rect.Width <= contentRight + Layout.MARGIN_X - 8;
                bool Clear(Placed rect) => rect.Y >= 4
                    && states.Values.All(state => !Geometry.RectsOverlap(rect, state.Rect, 4))
                    && placedLabels.Values.All(other => !Geometry.RectsOverlap(rect, other, 4))
                    && !(markers?.Any(marker => Arrowhead.MaskCoversArrowhead(rect, marker)) ?? false)
                    && otherSegments.All(segment => (Geometry.SegmentRectClearance(segment, rect) ?? double.PositiveInfinity) >= Layout.CLEARANCE)
                    && (route.LabelMode == "on" || ownSegments.All(segment => (Geometry.SegmentRectClearance(segment, rect) ?? double.PositiveInfinity) >= Layout.LABEL_GAP - 1));
                var chosen = candidates.Cast<Placed?>().FirstOrDefault(candidate => InX(candidate!.Value) && Clear(candidate.Value));
                var clearLoopLabel = chosen is null && route.AlignLoopLabel ? candidates.Cast<Placed?>().FirstOrDefault(candidate => Clear(candidate!.Value)) : null;
                if (chosen is { } placed) placedLabels.Set(transition, placed);
                else
                {
                    unplacedLabels.Add(transition);
                    if (clearLoopLabel is not null) horizontalOnly.Add(transition);
                    placedLabels.Set(transition, clearLoopLabel ?? candidates[0]);
                }
            }
            return (placedLabels, unplacedLabels, horizontalOnly);
        }

        // ---------------------------------------------------------------- validate

        static Diagnostic StructureProblem(string code, string message, JsonObject subject, IReadOnlyList<string> supportedFixes, JsonObject? evidence = null)
        {
            var fullSubject = new JsonObject { ["diagramType"] = "lifecycle" };
            foreach (var (key, value) in subject) fullSubject[key] = value?.DeepClone();
            return new Diagnostic(code, Severity.Error, message, fullSubject, evidence ?? new JsonObject(), [.. supportedFixes], null);
        }

        // render-lifecycle.mjs:1175-1268. The repairs edit the raw `diagnostics` before throwDiagnosticProblems normalises them,
        // so a verifiedRepairIndex counts the raw list as upstream's does.
        void ValidateStructure()
        {
            var diagnostics = new List<Diagnostic>();
            var problems = new List<string>();
            void Add(string code, string message, JsonObject subject, IReadOnlyList<string> supportedFixes, JsonObject? evidence = null)
            {
                var diagnostic = StructureProblem(code, message, subject, supportedFixes, evidence);
                diagnostics.Add(diagnostic);
                problems.Add(diagnostic.Message);
            }
            if (states.Count != authoredStates.Count)
            {
                foreach (var duplicate in DiagnosticSink.DuplicateDeclarationDiagnostics("lifecycle", "states",
                    [.. authoredStates.Select(state => state.Source.Str("id"))], _ => "State ids must be unique."))
                {
                    var evidence = new JsonObject();
                    if (duplicate.Evidence["duplicateId"] is { } duplicateId) evidence["id"] = duplicateId.DeepClone();
                    evidence["firstPath"] = duplicate.Evidence["firstPath"]!.DeepClone();
                    evidence["duplicatePath"] = duplicate.Evidence["duplicatePath"]!.DeepClone();
                    Add("lifecycle/duplicate-state", duplicate.Message, new JsonObject { ["collection"] = "states", ["path"] = duplicate.Path },
                        ["give every state a unique id"], evidence);
                }
            }
            for (var index = 0; index < mainPath.Count; index++)
            {
                var id = mainPath[index];
                if (!states.Has(id))
                {
                    Add("lifecycle/unknown-main-path-state", $"mainPath[{N(index)}] \"{id}\" is not a state.", new JsonObject { ["path"] = $"/mainPath/{N(index)}" },
                        ["Check the source for the intended main-path state before replacing this reference."],
                        new JsonObject { ["unknownStateId"] = lifecycle.Arr("mainPath")![index]?.DeepClone(), ["candidates"] = new JsonArray() });
                }
            }
            var distinctPath = DistinctOrdered(mainPath);
            var repeated = distinctPath.Count != mainPath.Count;
            var connected = repeated && distinctPath.Select((id, index) => states.Has(id) && (index == 0
                || transitions.Any(transition => transition.From == distinctPath[index - 1] && transition.To == id))).All(ok => ok);
            if (repeated)
            {
                Add("lifecycle/repeated-main-path-state", "mainPath lists a state more than once; a return to an earlier phase is a transition, not a repeated step.",
                    new JsonObject { ["path"] = "/mainPath" }, ["Check the source for the intended happy path. Each state needs one position, and returning to a state needs a transition."],
                    new JsonObject { ["distinctMainPath"] = new JsonArray([.. distinctPath.Select(id => (JsonNode?)id)]) });
            }
            foreach (var transition in transitions)
            {
                var index = transition.Index;
                foreach (var (field, value) in (ValueTuple<string, string>[])[("from", transition.From), ("to", transition.To)])
                {
                    if (states.Has(value)) continue;
                    var endpoint = field == "from" ? "source" : "target";
                    var subject = new JsonObject { ["collection"] = "transitions", ["path"] = $"/transitions/{N(index)}/{field}", ["transition"] = transition.Source["id"]?.DeepClone() };
                    // `from: transition.from, to: transition.to`: an undefined value drops its key.
                    if (transition.Source.ContainsKey("from")) subject["from"] = transition.Source["from"]?.DeepClone();
                    if (transition.Source.ContainsKey("to")) subject["to"] = transition.Source["to"]?.DeepClone();
                    var evidence = new JsonObject { ["endpoint"] = endpoint };
                    if (transition.Source.ContainsKey(field)) evidence["unknownNodeId"] = transition.Source[field]?.DeepClone();
                    evidence["candidates"] = new JsonArray();
                    Add("lifecycle/unknown-endpoint", $"Transition {N(index)} references unknown {endpoint} \"{value}\".",
                        subject, ["Check the source for the intended state before replacing this endpoint."], evidence);
                }
            }
            for (var index = 0; index + 1 < mainPath.Count; index += 1)
            {
                var (from, to) = (mainPath[index], mainPath[index + 1]);
                if (!states.Has(from) || !states.Has(to)) continue;
                if (!transitions.Any(transition => transition.From == from && transition.To == to))
                {
                    Add("lifecycle/main-path-gap", $"mainPath step \"{from}\" -> \"{to}\" has no transition.", new JsonObject { ["path"] = $"/mainPath/{N(index)}" },
                        [$"add a transition from \"{from}\" to \"{to}\"", "remove the state from mainPath if it is not on the happy path"]);
                }
            }
            for (var index = 0; index < authoredStates.Count; index++)
            {
                var state = authoredStates[index];
                var brandRail = BrandMarks.BrandTopRailProblem(state.Brand, state.Id, state.Label, PreferredWidth(state), Layout.LabelMinimum, "State");
                if (brandRail is not null) problems.Add(brandRail);
                foreach (var (field, name, minimum) in (ValueTuple<string, string, double>[])[("label", "Label", Layout.LabelMinimum), ("sublabel", "Sublabel", Layout.SublabelMinimum), ("tag", "Tag", Layout.TagMinimum)])
                {
                    var value = state.Source.Str(field);
                    var needed = Math.Ceiling(TextFit.MinimumNodeTextWidth(value ?? "", minimum));
                    var available = TextFit.AvailableNodeTextWidth(Layout.STATE_MAX_W) - (field == "label" && state.Brand is not null ? 26 : 0);
                    if (Truthy(value) && needed > available)
                    {
                        Add("lifecycle/state-text-too-long",
                            $"{name} \"{value}\" of state \"{state.Id}\" is wider than the widest {N(Layout.STATE_MAX_W)}px state: it needs ~{N(needed)}px at the {N(minimum)}px legible minimum, but {N(available)}px fit.",
                            new JsonObject { ["collection"] = "states", ["path"] = $"/states/{N(index)}/{field}" },
                            [$"To fit this text on the state, shorten the {field} while preserving its meaning and keeping any detail that readers need there."]);
                    }
                }
            }
            if (problems.Count == 0) return;
            if (discoverFixes)
            {
                var probe = ReferenceRepair.ReferenceProbe(lifecycle, "transitions",
                    candidate => new Scene(candidate, discoverFixes: false), new ProbeOptions(ctx, qualityProfile));
                AddReferenceRepairs(diagnostics, probe);
                ReferenceRepair.AddCardBackedLabelRepair(lifecycle, "states",
                    [.. diagnostics.Where(diagnostic => diagnostic.Code == "lifecycle/state-text-too-long" && (diagnostic.Path ?? "").EndsWith("/label", StringComparison.Ordinal))],
                    "state",
                    fits: (state, _) => TextFit.MinimumNodeTextWidth(state.Str("id"), Layout.LabelMinimum)
                        <= TextFit.AvailableNodeTextWidth(Layout.STATE_MAX_W) - (ctx.Brands.BrandMarkFor(state) is not null ? 26 : 0),
                    verifyReference: probe.Verify);
                var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
                if (errors.Count == 1 && errors[0].Code == "lifecycle/repeated-main-path-state" && distinctPath.Count >= 2 && connected)
                {
                    IReadOnlyList<RepairChange> changes = [RepairChange.Replace("/mainPath", new JsonArray([.. distinctPath.Select(id => (JsonNode?)id)]))];
                    if (probe.Verify(changes))
                    {
                        ReferenceRepair.AddVerifiedSceneRepair(lifecycle, diagnostics, "source-confirmed-main-path", changes,
                            "If first-visit order is the intended happy path in the source, ", errors);
                    }
                }
                if (errors.Count > 0 && errors.All(diagnostic => diagnostic.Code == "lifecycle/state-text-too-long" && (diagnostic.Path ?? "").EndsWith("/sublabel", StringComparison.Ordinal)))
                {
                    ReferenceRepair.AddCardBackedSublabelRepair(lifecycle, "states", diagnostics, "state", probe.Verify, errors);
                }
            }
            throw ctx.Diagnostics.ThrowDiagnosticProblems("Lifecycle validation failed", problems, subject: new JsonObject { ["diagramType"] = "lifecycle" }, details: diagnostics);
        }

        // render-lifecycle.mjs:1270-1312.
        void AddReferenceRepairs(List<Diagnostic> diagnostics, ReferenceProbe verifyReference)
        {
            if (!diagnostics.Any(diagnostic => diagnostic.Code is "lifecycle/unknown-endpoint" or "lifecycle/unknown-main-path-state")) return;
            var (ids, repairSearchSkipped) = ReferenceRepair.EndpointReferenceSearch(lifecycle, "states");
            static ReferenceRepair.ReferenceSite Reference(Diagnostic diagnostic) => diagnostic.Code switch
            {
                "lifecycle/unknown-endpoint" => new(diagnostic.Evidence.Str("unknownNodeId"), VerifiedEvidence: id => new JsonObject { ["verifiedNodeId"] = id }),
                "lifecycle/unknown-main-path-state" => new(diagnostic.Evidence.Str("unknownStateId")),
                _ => new(null),
            };
            var skipVerify = ReferenceRepair.GroupedReferenceDiagnostics(diagnostics, Reference);
            foreach (var diagnostic in diagnostics)
            {
                if (diagnostic.Code != "lifecycle/unknown-main-path-state") continue;
                var path = diagnostic.Path ?? "undefined";
                var evidence = diagnostic.Evidence;
                if (repairSearchSkipped is not null)
                {
                    evidence["repairSearchSkipped"] = repairSearchSkipped;
                    continue;
                }
                var index = (int)Js.ToNumber(path.Split('/')[^1]);
                var unknownStateId = evidence.Str("unknownStateId");
                var candidates = ids.Where(id => !spineIndex.Has(id) && unknownStateId is not null && ReferenceCandidates.OneEditAway(unknownStateId, id)).ToList();
                evidence["candidates"] = new JsonArray([.. candidates.Select(id => (JsonNode?)id)]);
                if (candidates.Count > 1)
                {
                    diagnostic.SupportedFixes.Insert(0, $"Check the source to distinguish the declared ids {string.Join(", ", candidates.Select(id => Js.Stringify(id)))}.");
                    continue;
                }
                if (candidates.Count == 1 && !skipVerify.Contains(diagnostic)
                    && verifyReference.Verify(candidates[0], (candidate, value) => { candidate["mainPath"]![index] = value; return true; }))
                {
                    var id = candidates[0];
                    evidence["verifiedStateId"] = id;
                    diagnostic.SupportedFixes.Insert(0, $"if {Js.Stringify(id)} is the intended main-path state in the source, set {path} to {Js.Stringify(id)}");
                }
            }
            ReferenceRepair.AddEndpointReferenceRepairs(diagnostics, "lifecycle", ids, repairSearchSkipped, verifyReference.Verify,
                rank: (eligible, _, field, otherId) =>
                {
                    var adjacent = otherId is not null && spineIndex.Has(otherId)
                        ? mainPath.ElementAtOrDefault(spineIndex.Get(otherId) + (field == "from" ? -1 : 1)) : null;
                    var sorted = eligible.ToList();
                    Js.Sort(sorted, (a, b) => (b == adjacent ? 1 : 0) - (a == adjacent ? 1 : 0));
                    return sorted;
                },
                allowSelfEdges: true, skipVerify: skipVerify);
            ReferenceRepair.AddReferenceBundles(lifecycle, "states", diagnostics, Reference, "state", "verifiedStateId",
                (changes, mutate) => verifyReference.Verify(changes, mutate));
        }

        void ValidateLayout()
        {
            var problems = new List<string>();
            var diagnostics = new List<Diagnostic>();
            // The common width factor cancels when comparing the two text lines.
            static string WidthDriver(Transition transition)
            {
                var label = Utils.TextUnits(transition.Label ?? "") * Layout.LABEL_FONT;
                var note = Utils.TextUnits(transition.Note ?? "") * Layout.NOTE_FONT;
                return label == note ? "label+note" : label > note ? "label" : "note";
            }
            const string preserveConditions = "preserve every condition; shorten wording only, or move complete detail to a card explicitly associated with the same transition; shorter wording may not resolve other layout constraints";
            if (viewBox[0] > readableWidthBudget)
            {
                // A labelled main-path step widens its gap past the default spacing.
                var wideStepLabels = mainPath.Take(Math.Max(0, mainPath.Count - 1)).SelectMany((_, index) =>
                {
                    var edge = spineEdges.Get(index);
                    var excessPx = edge is not null && HasLabel(edge) ? Js.Round(LabelBox(edge).Width + 26 - spacing.SpineGap) : 0;
                    return excessPx > 0 ? (List<(string From, string To, string? Label, double ExcessPx, string WidthDriver)>)[(edge!.From, edge.To, LabelOrNote(edge), excessPx, WidthDriver(edge))] : [];
                }).ToList();
                Js.Sort(wideStepLabels, (a, b) => b.ExcessPx - a.ExcessPx);
                var widenerLabels = spacingWideners.Select(transition => $"\"{LabelOrNote(transition)}\"").ToList();
                var labelFixes = new List<string>();
                if (widenerLabels.Count > 0) labelFixes.Add($"relieve the routes crowding {string.Join(", ", widenerLabels)}: those label/note boxes found no clear spot at the base spacing, so lower-row and route spacing grew; main-path gap growth is bounded by the text readability budget. Only equivalent exits with identical labels, notes and variants can share an arrow; keep distinct notes separate, or move a secondary transition elsewhere");
                if (wideStepLabels.Count > 0) labelFixes.Add($"review the width-driving main-path transition text: {string.Join(", ", wideStepLabels.Select(step => $"\"{step.From}\" -> \"{step.To}\" {Js.ReplaceFirst(step.WidthDriver, "+", _ => " and ")} (+{N(step.ExcessPx)}px)"))}; {preserveConditions}");
                var message = $"The lifecycle is {N(viewBox[0])}px wide; at {N(smallestText)}px text it stays readable on a desktop only up to {N(readableWidthBudget)}px.{(wideStepLabels.Count > 0 ? " Transition labels or notes widen their main-path gaps." : "")}";
                diagnostics.Add(new("lifecycle/too-wide", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "lifecycle", ["path"] = "/mainPath" },
                    new JsonObject
                    {
                        ["viewBoxWidth"] = viewBox[0], ["budgetPx"] = readableWidthBudget, ["spineFloorPx"] = spineFloorPx, ["mainPathStates"] = mainPath.Count, ["lowerRowStates"] = offStates.Count,
                        ["wideStepLabels"] = new JsonArray([.. wideStepLabels.Select(step => (JsonNode)new JsonObject
                        {
                            ["from"] = step.From, ["to"] = step.To, ["label"] = step.Label, ["excessPx"] = step.ExcessPx, ["widthDriver"] = step.WidthDriver,
                        })]),
                        ["spacingWideners"] = new JsonArray([.. spacingWideners.Select(transition => (JsonNode)new JsonObject
                        {
                            ["from"] = transition.From, ["to"] = transition.To, ["label"] = LabelOrNote(transition), ["widthDriver"] = WidthDriver(transition),
                        })]),
                    },
                    [.. labelFixes, "shorten state labels and sublabels", "move secondary phases off mainPath or merge adjacent phases", "split the lifecycle into two diagrams"], null));
                problems.Add(message);
            }
            foreach (var transition in geometry.UnplacedLabels)
            {
                var message = $"Transition \"{transition.From}\" -> \"{transition.To}\" label \"{LabelOrNote(transition)}\" cannot be placed clear of nearby routes.{(Truthy(transition.Note) ? " Its note contributes to the label box; the box size and nearby geometry both affect placement." : "")}";
                diagnostics.Add(new("lifecycle/label-unplaced", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "lifecycle", ["collection"] = "transitions", ["index"] = transition.Index, ["from"] = transition.From, ["to"] = transition.To },
                    new JsonObject { ["widthDriver"] = WidthDriver(transition) },
                    [$"review the transition {(Truthy(transition.Note) ? Truthy(transition.Label) ? "label and note" : "note" : "label")} wording; {preserveConditions}", "only equivalent exits with identical labels, notes and variants can share one arrow; keep distinct notes on separate exits without removing them to force sharing"], null));
                problems.Add(message);
            }
            if (problems.Count > 0) throw ctx.Diagnostics.ThrowDiagnosticProblems("Lifecycle layout validation failed", problems, subject: new JsonObject { ["diagramType"] = "lifecycle" }, details: diagnostics);
        }

        // ---------------------------------------------------------------- canvas

        List<LegendEntry> LegendCatalog()
        {
            var catalog = LegendKinds.Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.lifecycle.{kind}"), SwatchWidth: kind == "start" ? 26 : null)).ToList();
            var presentKinds = new JsSet<string>();
            foreach (var state in states.Values) if (state.Type is { } type) presentKinds.Add(type);
            presentKinds.Add("start");
            var config = meta.Obj("legend");
            // The start marker and final ring remain meaningful in a change review.
            var entries = ChangeMarks.ReviewLegendEntries(changeReview, Legend.ResolveLegend(config, catalog, presentKinds), config,
                LegendKinds.Where(kind => kind != "start")).ToList();
            var changeEntries = ChangeMarks.ChangeLegendEntries(changeReview, config, ctx.Locale, locale);
            // By default the final ring only joins other entries; an explicit visible: true keeps it alone.
            var final = config.Obj("entries").Obj("final");
            var finalVisible = final.Bool("visible");
            if ((entries.Count > 0 || changeEntries.Count > 0 || finalVisible == true) && config.Str("mode") != "hidden"
                && finalVisible != false && states.Values.Any(IsFinal))
            {
                var label = Truthy(final.Str("label")) ? final.Str("label")! : ctx.Locale.Translate(locale, "legend.lifecycle.final");
                entries.Add(new LegendEntry("final", label, Present: true, Interactive: false, SwatchWidth: 16));
            }
            return [.. entries, .. changeEntries];
        }

        // ---------------------------------------------------------------- render

        string RenderState(State state)
        {
            var fill = state.Type is { } fillType && TypeClass.TryGetValue(fillType, out var f) ? f : TypeClass["neutral"];
            var accent = state.Type is { } accentType && TextClass.TryGetValue(accentType, out var a) ? a : "t-muted";
            var hasSub = state.Sublabel is not null && state.Sublabel != "";
            var (labelFont, sublabelFont, tagFont) = Fonts(state, state.Width);
            // Baselines keep each row's full glyph box (ascent and descent) separate.
            var (labelY, sublabelY, tagY) = hasSub && Truthy(state.Tag) ? (23.0, 40.0, 55.0) : hasSub ? (27, 45, 0) : Truthy(state.Tag) ? (29, 0, 50) : (37, 0, 0);
            var textOffset = (state.Height - Layout.STATE_H) / 2;
            var textRows = new List<LabelRow> { new(state.Label ?? "", labelFont, labelY + textOffset) };
            if (hasSub) textRows.Add(new(state.Sublabel!, sublabelFont, sublabelY + textOffset));
            if (Truthy(state.Tag)) textRows.Add(new(state.Tag!, tagFont, tagY + textOffset));
            var labelLayout = TextFit.NodeLabelLayout(state.Width, state.Height, textRows, "left",
                brand: state.Brand is not null, source: SourceBadgeFor(state.Id), step: state.Step ?? "");
            var sub = hasSub
                ? $"\n          <text data-detail=\"context\" x=\"{N(state.Cx)}\" y=\"{N(state.Y + labelLayout.Ys[1])}\" class=\"t-muted\" font-size=\"{N(sublabelFont)}\" text-anchor=\"middle\">{Utils.Esc(state.Sublabel)}</text>"
                : "";
            var tag = Truthy(state.Tag)
                ? $"\n          <text data-detail=\"fine\" x=\"{N(state.Cx)}\" y=\"{N(state.Y + labelLayout.Ys[hasSub ? 2 : 1])}\" class=\"{accent}\" font-size=\"{N(tagFont)}\" text-anchor=\"middle\">{Utils.Esc(state.Tag)}</text>"
                : "";
            var icon = state.Icon ?? (state.Type is { } quietType && QuietTypes.Contains(quietType) ? (IsFinal(state) ? "stop" : "none") : null);
            var step = Truthy(state.Step)
                ? $"\n          <text data-detail=\"fine\" x=\"{N(state.X + 23)}\" y=\"{N(state.Y + 14)}\" class=\"{accent}\" font-size=\"{N(Layout.StepFont)}\" font-weight=\"700\">{Utils.Esc(state.Step)}</text>"
                : "";
            var brand = state.Brand is { } mark ? BrandMarks.RenderBrandMark(mark, state.X + state.Width - 22, state.Y + 6) : "";
            var initial = state.Id == (mainPath.Count > 0 ? mainPath[0] : null)
                ? $"\n          <g aria-hidden=\"true\" data-lifecycle-initial-marker=\"\">{InitialMarkerShape(state.X - 26, state.X - 1, state.Cy)}</g>"
                : "";
            var finalBorder = IsFinal(state)
                ? $"\n          <rect x=\"{N(state.X + 3)}\" y=\"{N(state.Y + 3)}\" width=\"{N(state.Width - 6)}\" height=\"{N(state.Height - 6)}\" rx=\"5\" class=\"{fill}\" style=\"fill: none\" stroke-width=\"1\"/>"
                : "";
            var drilldowns = SvgAttrs.ResolveNodeDrilldowns(state.Source["drilldowns"], state.Source["href"], state.Source["label"]);
            var passport = new JsonObject { ["drilldowns"] = drilldowns.DeepClone() };
            if (state.Source["href"] is { } href) passport["href"] = href.DeepClone();
            if (state.Source["type"] is { } kind) passport["kind"] = kind.DeepClone();
            if (state.Source["sublabel"] is { } sublabelNode) passport["sublabel"] = sublabelNode.DeepClone();
            if (state.Source["tag"] is { } tagNode) passport["tag"] = tagNode.DeepClone();
            passport["context"] = ctx.Locale.Translate(locale, "node.context.lifecycle");
            if (BrandMarks.BrandMetadataFor(state.Brand) is { } brandMetadata)
                foreach (var (key, value) in brandMetadata) passport[key] = value?.DeepClone();
            var drilldownMark = drilldowns.Count > 0 ? $"\n          {SvgAttrs.RenderDrilldownMark(state.X, state.Y, state.Width, state.Height)}" : "";
            var badgePos = ChangeMarks.NodeChangeBadgePos(new Rect(state.X, state.Y, state.Width, state.Height), rx: 8, rightInset: brand.Length > 0 ? 26 : 0);
            var changeBadge = ChangeMarks.RenderChangeBadge(state.Source, badgePos.X, badgePos.Y);
            var badge = changeBadge.Length > 0 ? $"\n          {changeBadge}" : "";
            var label = state.Label ?? "";
            return SvgAttrs.WrapSingleChildAnchor($"        <g {SvgAttrs.FocusNodeAttrs(state.Id, label, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, state.Source)}>\n"
                + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
                + $"          <rect x=\"{N(state.X)}\" y=\"{N(state.Y)}\" width=\"{N(state.Width)}\" height=\"{N(state.Height)}\" rx=\"8\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(state.X)}\" y=\"{N(state.Y)}\" width=\"{N(state.Width)}\" height=\"{N(state.Height)}\" rx=\"8\" class=\"{fill}\"{SvgAttrs.AnimateAttr(meta, "node", stateSteps.Has(state.Id) ? stateSteps.Get(state.Id) : null)} stroke-width=\"1.5\"/>{finalBorder}{initial}\n"
                + $"          {Utils.RenderSemanticSigil(state.Type ?? "", state.X + 6, state.Y + labelLayout.SigilY, labelLayout.SigilSize, icon)}{(brand.Length > 0 ? $"\n          {brand}" : "")}{step}\n"
                + $"          <text data-node-label=\"\"{(hasSub ? " data-detail-anchor=\"\"" : "")} x=\"{N(state.X + labelLayout.X)}\" y=\"{N(state.Y + labelLayout.Ys[0])}\" class=\"t-primary\" font-size=\"{N(labelFont)}\" font-weight=\"600\" text-anchor=\"middle\">{Utils.Esc(state.Label)}</text>{sub}{tag}{drilldownMark}{badge}\n"
                + "        </g>", drilldowns);
        }

        string VariantOf(Transition transition)
        {
            if (Truthy(transition.Variant)) return transition.Variant!;
            return kindOf.Get(transition) == "spine" ? "emphasis" : "default";
        }

        double TransitionStrokeWidth(Transition transition) => VariantOf(transition) == "emphasis" ? 1.8 : 1.2;

        string RenderTransition(Transition transition, int index)
        {
            var route = geometry.Routes.Get(transition)!;
            var variant = VariantOf(transition);
            var (cls, marker) = Geometry.ArrowClassMap.TryGetValue(variant, out var arrow) ? arrow : Geometry.ArrowClassMap["default"];
            var strokeWidth = TransitionStrokeWidth(transition);
            var d = Geometry.RoundedPath(route.Points, Layout.CORNER);
            var junction = route.Bracket is not null ? $" data-composition-junction=\"{Utils.Esc(route.Bracket.Key.Replace(NUL, '+'))}\"" : "";
            var edge = $"          <path {SvgAttrs.FocusEdgeAttrs(transition.From, transition.To, LabelOrNote(transition), N(index), transition.Id)}{ChangeMarks.ChangeEdgeAttrs(changeReview, transition.Source)} data-composition-points=\"{Geometry.RoutePointsValue(route.Points)}\" data-composition-crossover=\"halo\" data-composition-independent=\"true\"{junction} d=\"{d}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\" marker-end=\"url(#{ChangeMarks.ChangeMarkerFor(transition.Source, marker, changeReview)})\"/>";
            var underlay = $"          <path data-graph-role=\"automatic-crossover-underlay\" d=\"{d}\" fill=\"none\" stroke=\"var(--mask)\" stroke-width=\"{N(strokeWidth + 4)}\" stroke-linecap=\"round\" stroke-linejoin=\"round\" pointer-events=\"none\"/>";
            return $"        <g data-graph-role=\"automatic-crossover\" style=\"--step:{N(index)}\">\n{underlay}\n{edge}\n        </g>";
        }

        string RenderLabel(Transition transition, int index)
        {
            if (!geometry.PlacedLabels.Has(transition)) return "";
            var rect = geometry.PlacedLabels.Get(transition);
            var variant = VariantOf(transition);
            var accent = variant == "default" ? "t-muted" : Geometry.EdgeLabelAccent(variant);
            var baseline = rect.Y + (Truthy(transition.Label) ? 11.5 : 11);
            var prefix = ChangeMarks.RenderChangeEdgePrefix(transition.Source);
            var label = Truthy(transition.Label)
                ? $"\n          <text x=\"{N(rect.Cx)}\" y=\"{N(baseline)}\" class=\"{accent}\" font-size=\"{N(Layout.LABEL_FONT)}\" text-anchor=\"middle\">{prefix}{Utils.Esc(transition.Label)}</text>"
                : "";
            var note = Truthy(transition.Note)
                ? $"\n          <text data-detail=\"fine\" x=\"{N(rect.Cx)}\" y=\"{N(baseline + (Truthy(transition.Label) ? 12 : 0))}\" class=\"t-muted\" font-size=\"{N(Layout.NOTE_FONT)}\" text-anchor=\"middle\">{(!Truthy(transition.Label) ? prefix : "")}{Utils.Esc(transition.Note)}</text>"
                : "";
            return $"        <g data-detail=\"{(Truthy(transition.Label) ? "context" : "fine")}\" {SvgAttrs.FocusEdgeAttrs(transition.From, transition.To, LabelOrNote(transition), N(index), transition.Id)}{ChangeMarks.ChangeEdgeAttrs(changeReview, transition.Source)}>\n"
                + $"          <rect x=\"{N(rect.X)}\" y=\"{N(rect.Y)}\" width=\"{N(rect.Width)}\" height=\"{N(rect.Height)}\" rx=\"4\" class=\"c-mask\"/>{label}{note}\n"
                + "        </g>";
        }

        static string InitialMarkerShape(double dotX, double tipX, double y) =>
            $"<circle cx=\"{N(dotX)}\" cy=\"{N(y)}\" r=\"4.5\" style=\"fill: var(--arrow-emphasis)\"/><path d=\"M {N(dotX + 4.5)} {N(y)} L {N(tipX - 6)} {N(y)}\" class=\"a-emphasis\" stroke-width=\"1.4\"/><path d=\"M {N(tipX - 7)} {N(y - 3.5)} L {N(tipX)} {N(y)} L {N(tipX - 7)} {N(y + 3.5)} Z\" style=\"fill: var(--arrow-emphasis)\"/>";

        static string RenderSwatch(LegendEntry entry)
        {
            if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } changeSwatch) return changeSwatch;
            if (entry.Kind == "start") return InitialMarkerShape(entry.X + 4.5, entry.X + 24, entry.Baseline - 3.5);
            if (entry.Kind == "final")
            {
                return $"<rect x=\"{N(entry.X)}\" y=\"{N(entry.Baseline - 8)}\" width=\"14\" height=\"9\" rx=\"2\" class=\"c-external\" stroke-width=\"1\"/><rect x=\"{N(entry.X + 2.5)}\" y=\"{N(entry.Baseline - 5.5)}\" width=\"9\" height=\"4\" rx=\"1\" class=\"c-external\" style=\"fill: none\" stroke-width=\"0.8\"/>";
            }
            return $"<rect x=\"{N(entry.X)}\" y=\"{N(entry.Baseline - 8)}\" width=\"14\" height=\"9\" rx=\"2\" class=\"{(TypeClass.TryGetValue(entry.Kind, out var swatch) ? swatch : "c-external")}\" stroke-width=\"1\"/>";
        }

        string RenderLegend() => Legend.RenderLegend(ctx, legendEntries, new LegendLayout(
            X: 40,
            BaselineY: viewBox[1] - 32,
            Width: viewBox[0] - 80,
            MinTitleY: geometry.ContentBottom + 12,
            Unfit: !meta.ContainsKey("legend") ? "hide" : "error",
            DiagramType: "lifecycle"), RenderSwatch, locale);

        // compileLifecycle's `renderSvg`: the recovered SVG when a retry replaced this scene.
        public string RenderSvg() => recoveredSvg ?? RenderScene();

        string RenderScene()
        {
            var junctions = string.Join("\n", geometry.Junctions.Select(junction => $"        <circle cx=\"{N(junction.Point.X)}\" cy=\"{N(junction.Point.Y)}\" r=\"2.6\" data-lifecycle-junction=\"\" style=\"fill: var(--arrow)\" aria-hidden=\"true\"/>"));
            var frames = string.Join("\n", geometry.Frames.Select(rect => $"        <rect x=\"{N(rect.X)}\" y=\"{N(rect.Y)}\" width=\"{N(rect.Width)}\" height=\"{N(rect.Height)}\" rx=\"14\" data-lifecycle-frame=\"\" fill=\"none\" stroke=\"var(--arrow)\" stroke-opacity=\"0.55\" stroke-width=\"1\" stroke-dasharray=\"1.5 3.5\" stroke-linecap=\"round\" aria-hidden=\"true\"/>"));
            var fitCards = lifecycle.Arr("cards") is { Count: > 0 } ? " data-reader-fit-cards=\"\"" : "";
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" data-reader-fit=\"intrinsic-height\"{fitCards} data-lifecycle-layout=\"main-path-v3\" {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"walk\">\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "lifecycle")).Append('\n');
            sb.Append(Utils.RenderDefinitions(ChangeMarks.ChangeMarkerDefinitions(changeReview))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append('\n');
            sb.Append("        <!-- Composite phases -->\n");
            sb.Append(frames).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Transition paths -->\n");
            sb.Append(string.Join("\n", transitions.Select(RenderTransition))).Append('\n');
            sb.Append(junctions).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- States -->\n");
            sb.Append(string.Join("\n\n", states.Values.Select(RenderState))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Transition labels -->\n");
            sb.Append(string.Join("\n", transitions.Select(RenderLabel).Where(label => label.Length > 0))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Legend -->\n");
            sb.Append(RenderLegend()).Append('\n');
            sb.Append("      </svg>");
            return sb.ToString();
        }
    }
}
