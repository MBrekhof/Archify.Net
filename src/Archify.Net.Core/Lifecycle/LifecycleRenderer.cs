using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// render-lifecycle.mjs at v3.5.0, with lifecycle-captions.mjs, lifecycle-underpasses.mjs and terminal-grid.mjs. compileLifecycle
// becomes one Scene built per compile (every fit mode and every repair probe builds another); its inner functions are the Scene's methods.
// Not ported: everything that needs ARCHIFY_AUTOMATIC_REFLOW=1 (leader captions, serpentine, stacked routes, the `layered` fit, badges).
//
// Lifecycle v3 draws one shape: the main path as a left-to-right row, loops
// back to earlier phases as arcs above it, and every other state (exits,
// waiting or recovery states) below its source, packing wide terminal fans into a grid.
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
        public const double LabelPreferred = 12, LabelMinimum = 12, SublabelPreferred = 10, SublabelMinimum = 10, TagPreferred = 10, TagMinimum = 10, StepFont = 10;
        public const double LABEL_FONT = 10;
        public const double NOTE_FONT = 10;
        public const double LINE_STEP = 12;
        public const double MAX_WRAP_WIDTH = 320;
        public const int MAX_LINES = 6;
        public const double BASE_STATE_HEIGHT = 64;
        public const double STATE_MIN_W = 140;
        public const double STATE_MAX_W = 220;
        public const double MARGIN_TOP = 28;
        public const double PORT_PAD = 22;
        public const double PORT_STEP = 26;
        public const double CORNER = ConnectorStyle.CornerRadius;
        public const double FRAME_PAD = 10;
        public const double ARC_BASE = 30;
        public const double ARC_STEP = 24;
        public const double TRACK_STEP = 18;
        public const double ROW_GAP = 44;
        public const double LABEL_GAP = 6;
        public const double CLEARANCE = 5;
        public const int SPACING_ROUNDS = 5;
    }

    static readonly IReadOnlyDictionary<string, string> TypeClass = new Dictionary<string, string>(StringComparer.Ordinal)   // lookup only
    {
        ["start"] = "c-frontend", ["active"] = "c-frontend", ["waiting"] = "c-cloud", ["decision"] = "c-database",
        ["success"] = "c-backend", ["failure"] = "c-security", ["neutral"] = "c-external", ["external"] = "c-external",
    };
    // Ordinary states carry no default sigil, so the ones a reader should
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

    // A connector that passes the row and enters its state from below: the lane, its x and the run under the row.
    sealed class Underpass
    {
        public double Low, High, X;
        public Run? Run;
    }

    // One dashed frame: around main-path phases, or around a terminal grid (then with its direction). Compared by reference.
    sealed record FrameBox(Rect Rect, string? Direction = null)
    {
        public bool Equals(FrameBox? other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }

    sealed class Connector
    {
        public required string Kind;
        public Transition? Transition;
        public bool Down;
        public string? UpperId, LowerId;
        public int Gap, Order;
        public Bracket? Bracket;
        public FrameBox? Frame;
        public double? ExitX;
        public Underpass? Underpass;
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
        public bool Short;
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
        public FrameBox? SourceFrame;
        public bool AlignLoopLabel;
    }

    readonly record struct Placed(double X, double Y, double Width, double Height, double Cx, double Cy, bool OnRoute, int Side = 0, bool OutsideReturn = false)
    {
        public static implicit operator Rect(Placed p) => new(p.X, p.Y, p.Width, p.Height);
    }

    // measureCaption's result: the full plate and the part of it that shows the trigger alone.
    sealed record Caption(double Width, double Height, List<string> Labels, List<string> Notes, double ReadWidth, double ReadHeight);

    sealed class GridSlot
    {
        public required State State;
        public int Col, Row;
        public double X, Y, Inset;
    }

    sealed record Grid(List<GridSlot> Slots, double Width, double Height, string Direction, double Score);

    sealed class Block
    {
        public required List<State> Members;
        public double Ideal, Weight;
        public int Order;
    }

    sealed class Pool { public double Sum; public int Count; }

    readonly record struct Spacing(double SpineGap, double RowGap, double Drop, double FirstTrack);

    // layout()'s options object. `SpineGaps` and `AvoidMarkers` null are the default arguments.
    sealed class LayoutOptions
    {
        public required Spacing Spacing;
        public required string Ports;
        public List<double>? SpineGaps;
        public bool ClearanceRetry, LoopLanes;
        public JsSet<Transition>? TopSelfLoops;
        public double LeftPad, RightPad;
        public JsSet<Transition>? Blocked;
        public bool? AvoidMarkers;
        public LayoutOptions With(string ports) { var copy = (LayoutOptions)MemberwiseClone(); copy.Ports = ports; return copy; }
        public LayoutOptions With(Spacing spacing, bool avoidMarkers) { var copy = (LayoutOptions)MemberwiseClone(); (copy.Spacing, copy.AvoidMarkers) = (spacing, avoidMarkers); return copy; }
    }

    sealed class Geometry2
    {
        public required JsMap<Transition, Route> Routes;
        public required List<(Pt Point, Bracket Bracket, JsSet<Transition> Members)> Junctions;   // `[x, y, bracket, members]`
        public required List<FrameBox> Frames;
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
        readonly JsMap<string, string?> groupLabels = new();
        readonly JsMap<string, JsMap<string, CardRow>> wrapped = new();
        readonly JsMap<Transition, Caption> captions = new();
        readonly bool needsSpineClearance;
        readonly Grid? grid;
        readonly JsMap<string, GridSlot> slots = new();
        readonly List<(int Lo, int Hi)> frameSpans = [];
        double stateHeight = Layout.BASE_STATE_HEIGHT;   // STATE_H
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
        // The fit mode: normal, compact, reflow, packed, shortRows, fullContext or fitSublabels.
        readonly bool compactSpine, packed, shortRows, fitSublabels, fullContext, reflow, canReflow, tightRows;
        readonly double marginX, framePad;
        readonly CardFonts fonts;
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
        readonly double length;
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
        Caption LabelBox(Transition transition) => captions.Get(transition)!;
        // Leave eight visible pixels on both sides of an inline return caption.
        static double InlineReturnSpan(double width) => width + 2 * (Layout.CORNER + 8);

        public Scene(RenderContext ctx, bool discoverFixes = true, string fit = "normal")
        {
            this.ctx = ctx;
            compactSpine = fit != "normal";
            packed = fit == "packed";
            shortRows = fit == "shortRows";
            fitSublabels = fit == "fitSublabels";
            fonts = new(Layout.LabelPreferred, Layout.LabelMinimum, fitSublabels ? 9 : Layout.SublabelPreferred, fitSublabels ? 8 : Layout.SublabelMinimum,
                Layout.TagPreferred, Layout.TagMinimum, Layout.StepFont);
            fullContext = fit == "fullContext" || fitSublabels;
            reflow = fit == "reflow" || fullContext || packed || shortRows;
            marginX = fullContext ? 40 : 56;
            framePad = reflow ? 18 : Layout.FRAME_PAD;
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
            foreach (var group in lifecycle["groups"].AsArrayOrEmpty()) groupLabels.Set(group.Str("id") ?? "undefined", group.Str("label"));
            for (var index = 0; index < mainPath.Count; index++) spineIndex.Set(mainPath[index], index);
            foreach (var transition in transitions) outgoing.Add(transition.From);
            changeReview = ChangeMarks.ChangeReviewFor(lifecycle["states"].AsArrayOrEmpty(), lifecycle["transitions"].AsArrayOrEmpty());
            legendEntries = LegendCatalog();
            transitionMarkerScales = Arrowhead.FixedArrowheadScales(ChangeMarks.ChangeMarkerDefinitions(changeReview, connector: true));

            ValidateStructure();

            // ---------------------------------------------------------------- measure
            // Keep three-row cards within their usual width by wrapping details at
            // whole words. Reserve the extra baselines before computing any ports.
            foreach (var state in states.Values)
            {
                if (!Truthy(state.Source.Str("tag"))) continue;
                var rows = StateLabels(state, Layout.STATE_MAX_W, Layout.BASE_STATE_HEIGHT).Rows;
                var lines = new JsMap<string, CardRow>();
                foreach (var (key, row) in (ValueTuple<string, CardRow?>[])[("sublabel", rows.Sublabel), ("tag", rows.Tag)])
                {
                    if (row?.Length is null) continue;
                    if (TextFit.TwoLineText(row, row.Font, row.Font, row.Font) is { } split) lines.Set(key, split);
                }
                if (lines.Count > 0)
                {
                    wrapped.Set(state.Id, lines);
                    stateHeight = Math.Max(stateHeight, Layout.BASE_STATE_HEIGHT + 17 * lines.Count);
                }
            }
            foreach (var state in states.Values)
            {
                state.Width = PreferredWidth(state);
                state.Height = stateHeight;
            }
            smallestText = fitSublabels
                ? Js.MinOf(states.Values.Select(state => StateLabels(state).Rows.Sublabel?.Font ?? double.PositiveInfinity), Layout.LABEL_FONT)
                : Math.Min(Layout.LABEL_FONT, Layout.SublabelMinimum);
            // State text is already at its minimum, so the reader cannot scale it down.
            readableWidthBudget = DesktopReadability.DESKTOP_READABILITY_VIEWPORT.Width - DesktopReadability.DECLARED_WIDE_REFERENCE_BODY_HORIZONTAL_PX
                - DesktopReadability.DECLARED_WIDE_REFERENCE_DIAGRAM_HORIZONTAL_PX;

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
            var roomPerStep = Math.Floor((readableWidthBudget - 2 * marginX - mainPathStateWidth) / Math.Max(1, mainPath.Count - 1)) - 26;
            foreach (var edge in transitions)
            {
                var isStep = spineIndex.Has(edge.From) && spineEdges.Get(spineIndex.Get(edge.From)) == edge;
                if (!reflow)
                {
                    var natural = MeasureCaption(edge);
                    // Keep the visible trigger intact. Notes between states have less room
                    // than branch notes, which only need wrapping to prevent long detours.
                    var limit = Math.Max(isStep ? 160 : Layout.MAX_WRAP_WIDTH, natural.ReadWidth);
                    captions.Set(edge, Truthy(edge.Note) && natural.Width > limit ? MeasureCaption(edge, limit) : natural);
                    continue;
                }
                captions.Set(edge, MeasureCaption(edge, isStep ? Math.Min(200, Math.Max(84, roomPerStep))
                    : OnSpine(edge.From) && OnSpine(edge.To) ? 200
                        : Math.Min(200, Math.Max(104, 36 + (Utils.TextUnits(edge.Note ?? "") / 5.0) * Layout.NOTE_FONT * 0.6))));
            }
            needsSpineClearance = reflow || spineEdges.Values.Any(edge => LabelBox(edge).Notes.Count > 1);
            minimumSpineGaps = mainPath.Take(Math.Max(0, mainPath.Count - 1)).Select((_, index) =>
            {
                var edge = spineEdges.Get(index);
                return (edge is not null && HasLabel(edge) ? LabelBox(edge).Width : 0) + 26;
            }).ToList();
            spineFloorPx = 2 * marginX + mainPathStateWidth + minimumSpineGaps.Sum();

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
            var lowerBudget = readableWidthBudget - 2 * marginX;
            grid = !compactSpine && rows.Count > 1 && rows[1].Aggregate(-Layout.ROW_GAP, (sum, state) => sum + state.Width + Layout.ROW_GAP) > lowerBudget
                ? TerminalGrid(rows[1], lowerBudget) : null;
            foreach (var slot in grid?.Slots ?? []) slots.Set(slot.State.Id, slot);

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
            canReflow = !compactSpine && transitions.Count <= 80;
            // Do not widen rows five times when even the minimum spine cannot fit.
            if (canReflow && spineFloorPx > readableWidthBudget && FitBranches() is { } narrow)
            {
                (recoveredSvg, HasVisibleLegend) = (narrow.RenderSvg(), narrow.HasVisibleLegend);
                return;
            }
            tightRows = grid is not null || shortRows || (rowCount >= 4 && lifecycle.Arr("cards") is { Count: > 0 });
            baseSpacing = CompactTracks(new(compactSpine ? 40 : 72, Layout.ROW_GAP, 58, 34), tightRows);
            spacing = baseSpacing;
            Geometry2? round0Geometry = null;
            for (var round = 0; round < (shortRows ? 3 : Layout.SPACING_ROUNDS); round += 1)
            {
                geometry = LayoutWithPorts(new LayoutOptions { Spacing = spacing, Ports = "" }, round == 0);
                if (round == 0) round0Geometry = geometry;
                if (geometry.UnplacedLabels.Count == 0) break;
                var nextSpineGap = spacing.SpineGap + 28;
                // The canvas includes this whole row. Widening beyond its text budget
                // cannot succeed; keep its current gaps while other spacing still grows.
                var nextMainPathWidth = marginX * 2 + mainPathStateWidth
                    + minimumSpineGaps.Sum(minimum => Math.Max(nextSpineGap, minimum));
                spacing = new(nextMainPathWidth > readableWidthBudget ? spacing.SpineGap : nextSpineGap,
                    spacing.RowGap + 28, spacing.Drop + 14, spacing.FirstTrack + (shortRows ? 0 : 6));
            }

            // More vertical spacing cannot free a caption trapped between parallel
            // legs. Before discarding a compact layout, offset just those branches
            // at the original row spacing. The full scene still has to pass below.
            if (reflow && geometry.UnplacedLabels.Any(edge => kindOf.Get(edge) == "between"))
            {
                var blocked = new JsSet<Transition>();
                foreach (var edge in geometry.UnplacedLabels) blocked.Add(edge);
                geometry = LayoutWithPorts(new LayoutOptions { Spacing = baseSpacing, Ports = "", Blocked = blocked });
            }

            if (!reflow && geometry.UnplacedLabels.Count > 0)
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
            for (var index = 0; index < mainPath.Count; index++) stateSteps.Set(mainPath[index], index);
            foreach (var transition in transitions)
            {
                if (!stateSteps.Has(transition.To)) stateSteps.Set(transition.To, transition.Index + 1);
            }

            if (!compactSpine && canvasWidth > readableWidthBudget && spineFloorPx <= readableWidthBudget
                && geometry.UnplacedLabels.Count == 0 && FitCandidate("compact") is { } compact)
            {
                (recoveredSvg, HasVisibleLegend) = (compact.RenderSvg(), compact.HasVisibleLegend);
                return;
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
                            ExposeReturnRails(Height);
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
            if (canReflow && spineFloorPx <= readableWidthBudget
                && (canvasWidth > readableWidthBudget || geometry.UnplacedLabels.Count > 0) && FitBranches() is { } fitted)
            {
                (recoveredSvg, HasVisibleLegend) = (fitted.RenderSvg(), fitted.HasVisibleLegend);
                return;
            }
            // Preserve the preferred detail size through every normal layout. Only
            // Standard may fit long sublabels within the original v3 card width.
            if (!compactSpine && qualityProfile != "showcase" && canvasWidth > readableWidthBudget
                && states.Values.Any(state => Truthy(state.Source.Str("sublabel"))) && FitCandidate("fitSublabels") is { } smaller)
            {
                (recoveredSvg, HasVisibleLegend) = (smaller.RenderSvg(), smaller.HasVisibleLegend);
                return;
            }
            ValidateLayout();
            var bypass = TerminalExitBypass(geometry, viewBox, HeightFor);
            if (bypass is not null)
            {
                geometry = bypass;
                viewBox = [canvasWidth, HeightFor(geometry.ContentBottom)];
            }
            if (compactSpine && !RouteSceneIsClear(geometry, viewBox, DrawnRoutes(geometry.Routes)))
            {
                Rejected = true;
                return;
            }

            if (canReflow && rowCount > 1 && bypass is null)
            {
                var paths = OfKind("between").Where(edge => !bracketOf.Has(edge)).Select(edge => DrawnTransition(edge, geometry.Routes.Get(edge)!.Points).Path).ToList();
                var crossings = 0;
                for (var i = 0; i < paths.Count && crossings < 2; i++)
                {
                    for (var j = 0; j < i; j++) crossings += RouteCrossings.VisibleCrossings(paths[i], paths[j], 2).Count;
                }
                // When the original already fits, avoid trading a crossing for a
                // diagram full of long detours. Try tighter rows only when necessary.
                if (crossings >= 2 && FitBranches(RouteLength(geometry.Routes) * 1.5) is { } tighter)
                {
                    (recoveredSvg, HasVisibleLegend) = (tighter.RenderSvg(), tighter.HasVisibleLegend);
                    return;
                }
            }

            // Apply these moves last. Allocating space for a long retry label
            // first can push another caption out of an otherwise clear scene.
            ExposeReturnRails(HeightFor);
            length = reflow ? RouteLength(geometry.Routes) : 0;
        }

        // With three or more gaps, budgeting for a long vertical caption in
        // every gap can push a whole row off screen. Try the shorter tracks
        // first, with the same ink, label and arrowhead checks as full spacing.
        Scene? FitBranches(double maxLength = double.PositiveInfinity)
        {
            var modes = new List<string>();
            if (rowCount >= 4) modes.Add("shortRows");
            if (states.Values.Any(state => Truthy(state.Source.Str("sublabel")))) modes.Add("fullContext");
            modes.AddRange(["reflow", "packed"]);
            foreach (var mode in modes)
            {
                if (FitCandidate(mode) is { } candidate && candidate.length <= maxLength) return candidate;
            }
            return null;
        }

        Scene? FitCandidate(string mode) => ctx.Diagnostics.WithIsolatedRecording(() =>
        {
            try
            {
                // Each compile measures and positions its own states. A rejected
                // candidate leaves the original width failure and geometry intact.
                var candidate = new Scene(ctx, discoverFixes: false, fit: mode);
                if (candidate.Rejected) return null;
                var svg = candidate.RenderSvg();
                if (candidate.HasVisibleLegend && !svg.Contains(" data-legend=\"\"", StringComparison.Ordinal)) return null;
                return RepairOutputIsClean(RenderDiagramHtml(svg)) ? candidate : null;
            }
            catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
            {
                return null;
            }
        });

        // `{ ...spacing, ...compactTracks }`
        Spacing CompactTracks(Spacing original, bool apply = true) => apply ? original with { Drop = stateHeight / 2, FirstTrack = Layout.PORT_PAD } : original;

        Geometry2 LayoutWithPorts(LayoutOptions options, bool firstRound = false)
        {
            var candidates = PortModes.Select(ports => (Ports: ports, Scene: LayoutScene(options.With(ports)))).ToList();
            var placed = candidates.Where(candidate => candidate.Scene.UnplacedLabels.Count == 0).ToList();
            Js.Sort(placed, (a, b) => RouteCost(a.Scene.Routes) - RouteCost(b.Scene.Routes));
            var best = placed.Count > 0 ? placed[0] : candidates[0];
            if (firstRound && placed.Count == 0)
            {
                var closest = candidates.ToList();
                Js.Sort(closest, (a, b) => a.Scene.UnplacedLabels.Count - b.Scene.UnplacedLabels.Count);
                foreach (var transition in closest[0].Scene.UnplacedLabels) spacingWideners.Add(transition);
            }
            // Try only a shorter descent on multi-row branches. Reuse the winning
            // ports and horizontal spacing so straight rollback paths stay straight.
            if (firstRound && canReflow && !tightRows && rowCount >= 3 && placed.Count > 0)
            {
                var shorter = LayoutScene(options.With(best.Ports).With(CompactTracks(options.Spacing), avoidMarkers: true));
                if (shorter.ContentBottom < best.Scene.ContentBottom && WidthFor(shorter) <= WidthFor(best.Scene)
                    && RouteCost(shorter.Routes) <= RouteCost(best.Scene.Routes) && ClearLayout(shorter)) return shorter;
                return LayoutScene(options.With(best.Ports));
            }
            // layout() positions the shared states, so restore the first plan if it won.
            return best.Scene == candidates[^1].Scene ? best.Scene : LayoutScene(options.With(best.Ports));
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

        double WidthFor(Geometry2 scene)
        {
            var width = Math.Max(640, Math.Ceiling(scene.ContentRight + marginX));
            if (!reflow || width <= readableWidthBudget) return width;
            // An outer caption can extend past the last state. Keep at least
            // half the right margin instead of widening past the desktop limit
            // for empty space alone. The complete ink still has to fit.
            return Math.Max(readableWidthBudget, Math.Ceiling(scene.ContentRight + marginX / 2));
        }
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

        CardLayout StateLabels(State state) => StateLabels(state, state.Width, state.Height);

        CardLayout StateLabels(State state, double width, double height)
        {
            var icon = state.Icon ?? (state.Type is { } type && QuietTypes.Contains(type) ? (IsFinal(state) ? "stop" : "none") : null);
            var layout = TextFit.NodeLabelLayout(state.Source, width, height, fonts, icon: icon);
            var rows = layout.Rows;
            // Detail rows need a full line of clearance at fractional zoom.
            if (rows.Sublabel is { } above && rows.Tag is { } below) rows = rows with { Tag = below with { Y = above.Y + 1.5 * below.Font } };
            if (wrapped.Get(state.Id) is { } lines)
            {
                var offset = -lines.Count * 8.5;
                CardRow? Move(string key, CardRow? row)
                {
                    if (row is null) return null;
                    var y = row.Y;
                    if (lines.Get(key) is { } split)
                    {
                        row = row with { Parts = split.Parts, Leading = 17, PreferredWidth = split.PreferredWidth, Advance = split.Advance, Length = null };
                        y += 8.5;
                    }
                    row = row with { Y = y + offset };
                    if (lines.Has(key)) offset += 17;
                    return row;
                }
                var title = Move("title", rows.Title)!;
                var sublabel = Move("sublabel", rows.Sublabel);
                rows = rows with { Title = title, Sublabel = sublabel, Tag = Move("tag", rows.Tag) };
            }
            return layout with { Rows = rows };
        }

        double PreferredWidth(State state)
        {
            var layout = StateLabels(state, Layout.STATE_MAX_W, stateHeight);
            // A main path keeps its compact width: a long context line may use the
            // space below the icon rather than widen every gap.
            static double Need(CardRow? row, double inset = 0) => row is null ? 0 : row.PreferredWidth + Layout.STATE_MAX_W - row.Limit - inset;
            double minWidth = !reflow ? Layout.STATE_MIN_W : OnSpine(state.Id) && !packed && !fullContext ? 124 : 104;
            var inset = fullContext ? layout.SecondaryInset : 0;
            var detail = Need(layout.Rows.Sublabel, inset);
            return Math.Ceiling(Math.Max(Math.Max(minWidth, Need(layout.Rows.Title)),
                Math.Max(Need(layout.Rows.Tag, inset), fitSublabels ? Math.Min(Layout.STATE_MAX_W, detail) : detail)));
        }

        // lifecycle-captions.mjs. Break at word boundaries, keeping code identifiers, paths and closing
        // punctuation together. An indivisible token still costs its full width.
        static List<string>? Wrap(string? text, double limit)
        {
            if (!Truthy(text)) return [];
            var units = Utils.TextUnits(text);
            if (units <= limit) return [text!];
            if (units > Layout.MAX_LINES * limit) return null;
            static bool Path(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '/' or '-';
            var breaks = new List<int> { 0 };
            var index = 0;
            foreach (var segment in Js.WordBreaks(text!))
            {
                var at = index;
                index += segment.Length;
                if (at == 0 || Js.IsSpace(text![at]) || ".,;:!?，。；、：！？）)]】".Contains(text[at]) || "（([【".Contains(text[at - 1])) continue;
                if (Path(text[at - 1]) && Path(text[at])) continue;
                breaks.Add(at);
            }
            breaks.Add(text!.Length);
            // Fewest lines first. Among equal counts minimise raggedness, including
            // the last line, so a long condition doesn't end on a single character.
            var best = new (int Count, double Cost, int Start, string Line)?[breaks.Count];
            best[0] = (0, 0, 0, "");
            for (var end = 1; end < breaks.Count; end++)
            {
                for (var start = end - 1; start >= 0; start--)
                {
                    var line = text[breaks[start]..breaks[end]];
                    double width = Utils.TextUnits(line);
                    if (width > limit && start != end - 1) break;
                    var count = best[start]!.Value.Count + 1;
                    var cost = best[start]!.Value.Cost + (width - limit) * (width - limit);
                    if (best[end] is not { } known || count < known.Count || (count == known.Count && cost < known.Cost)) best[end] = (count, cost, start, line);
                }
            }
            var lines = new List<string>();
            for (var i = breaks.Count - 1; i > 0; i = best[i]!.Value.Start) lines.Insert(0, best[i]!.Value.Line);
            return lines;
        }

        // ponytail: upstream's `identifiers` and `lines` arguments are only used by the reflow that is not ported.
        static Caption MeasureCaption(Transition edge, double maxWidth = double.PositiveInfinity)
        {
            var padding = 12 + ChangeMarks.ChangeEdgeLabelExtraWidth(edge.Source);
            var available = maxWidth - padding;
            var labels = Wrap(edge.Label, Math.Floor(available / (Layout.LABEL_FONT * 0.6)));
            var notes = Wrap(edge.Note, Math.Floor(available / (Layout.NOTE_FONT * 0.6)));
            if (labels is null || notes is null || labels.Count + notes.Count > Layout.MAX_LINES)
            {
                // Give a dense caption extra horizontal room before falling back to its
                // natural width. Bound both the number of trials and the text we segment.
                return MeasureCaption(edge, available > 0 && maxWidth < Layout.MAX_WRAP_WIDTH
                    ? Math.Min(Layout.MAX_WRAP_WIDTH, Math.Ceiling(maxWidth * 1.25)) : double.PositiveInfinity);
            }
            var labelWidth = Math.Ceiling(padding + Js.MaxOf(labels.Select(line => Utils.TextUnits(line) * Layout.LABEL_FONT * 0.6), 0));
            // Reserve 0.4em for spaces in proportional notes, 0.6em per other unit.
            static double NoteWidth(string line) => (Utils.TextUnits(line) * 0.6 - line.Count(c => c == ' ') * 0.2) * Layout.NOTE_FONT;
            var width = Math.Max(labelWidth, Math.Ceiling(padding + Js.MaxOf(notes.Select(NoteWidth), 0)));
            static double Height(int count) => 16 + Math.Max(0, count - 1) * Layout.LINE_STEP;
            return new(width, Height(labels.Count + notes.Count), labels, notes, labelWidth, Height(labels.Count));
        }

        string ExitSignature(Transition transition) => string.Join(NUL, (string[])[transition.Label ?? "", transition.Note ?? "", VariantOf(transition)]);

        // ---------------------------------------------------------------- layout

        static double RouteLength(JsMap<Transition, Route> routes)
        {
            double total = 0;
            foreach (var route in routes.Values)
            {
                for (var i = 1; i < route.Points.Count; i++)
                    total += Math.Abs(route.Points[i].X - route.Points[i - 1].X) + Math.Abs(route.Points[i].Y - route.Points[i - 1].Y);
            }
            return total;
        }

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
            var minMainPathWidth = 2 * marginX + mainPathStateWidth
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
                var width = 2 * marginX + mainPathStateWidth
                    + spineGaps.Select((gap, i) => Math.Max(spineGap, i == index ? widerGap : gap)).Sum();
                if (width <= readableWidthBudget) spineGaps[index] = widerGap;
            }

            var retrySpacing = baseSpacing;
            for (var round = 0; round < Layout.SPACING_ROUNDS; round += 1)
            {
                LayoutOptions Options(string ports) => new() { Spacing = retrySpacing, Ports = ports, SpineGaps = spineGaps, ClearanceRetry = true };
                var candidates = PortModes.Select(ports => LayoutScene(Options(ports))).ToList();
                var fitting = candidates.Where(candidate => candidate.UnplacedLabels.Count == 0
                    && Math.Max(640, Math.Ceiling(candidate.ContentRight + marginX)) <= readableWidthBudget).ToList();
                Js.Sort(fitting, (a, b) => RouteCost(a.Routes) - RouteCost(b.Routes));
                if (fitting.Count > 0) return fitting[0] == candidates[^1] ? fitting[0] : LayoutScene(Options(PortModes[candidates.IndexOf(fitting[0])]));
                var nextSpineGap = retrySpacing.SpineGap + 28;
                var nextWidth = 2 * marginX + mainPathStateWidth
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
                if (candidate is not null && ClearLayout(candidate)) return candidate;
            }
            RestoreStates(originalStates);
            return original;
        }

        bool ClearLayout(Geometry2 candidate)
        {
            if (candidate.UnplacedLabels.Count > 0) return false;
            var width = WidthFor(candidate);
            if (width > readableWidthBudget) return false;
            var height = HeightWithLegend(candidate.ContentBottom, LegendFor(width));
            return RouteSceneIsClear(candidate, [width, height], DrawnRoutes(candidate.Routes));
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
                var shortfall = Math.Ceiling(InlineReturnSpan(LabelBox(edge).Width) - Math.Abs(q.X - p.X));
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
                    rightDelta = Math.Max(rightDelta, Math.Ceiling(x + width + 8 - right - marginX - options.RightPad));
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
                        var deficit = Math.Ceiling(InlineReturnSpan(LabelBox(edge).Width) - Math.Abs(start.X - end.X));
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
                var placed = PlaceLabels(routes, stateRight, compactSpine);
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
            return RouteProposalClearance.PrepareRouteInk(ConnectorStyle.ConnectorPathSegments(points, Layout.CORNER), stroke + 4, markerScale);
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
            if (labelObstacles.Concat(scene.Frames.Select(frame => frame.Rect)).Any(box => !Contains(box))) return false;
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
                    Obstacle(initialMarker), .. (changedRoute is not null ? scene.Frames : []).Select(frame => Obstacle(frame.Rect))];
                // A shared exit starts on the frame itself. Test it as an endpoint,
                // including the full clearance check on every segment after the first.
                if (edgeRoute.SourceFrame is { } sourceFrame) obstacles.Add(Obstacle(sourceFrame.Rect, edge.From));
                if (!RouteProposalClearance.RouteInkStaysClear(ink, edge.From, edge.To, obstacles,
                    changedRoute is not null ? [] : scene.Frames.Where(frame => frame != edgeRoute.SourceFrame).Select(frame => new Frame(frame.Rect.X, frame.Rect.Y, frame.Rect.Width, frame.Rect.Height)),
                    labels.Select(label => new RouteInkLabel(label.Value, OwnsLabel(edge, label.Key), label.Value.OnRoute)))) return false;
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
                foreach (var (edge, ink) in paths.Entries)
                {
                    if (Arrowhead.MaskCoversArrowhead(rect, ink.Marker) || ((!OwnsLabel(edge, owner) || !placed.OnRoute) && !Clears(ink.Path, rect, 4))) return false;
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
            var (clearanceRetry, topSelfLoops, loopLanes, leftPad) = (options.ClearanceRetry, options.TopSelfLoops, options.LoopLanes, options.LeftPad);
            // Main-path x positions: each gap fits its row label.
            var cursor = marginX;
            for (var index = 0; index < mainPath.Count; index++)
            {
                var state = Get(mainPath[index]);
                state.X = cursor;
                state.Cx = cursor + state.Width / 2;
                cursor += state.Width + Math.Max(spineGap, index < spineGaps.Count ? spineGaps[index] : 26);
            }
            for (var row = 1; row < rowCount; row += 1) PlaceRow(row, rowGap, options.Blocked);

            // Shift horizontally so the leftmost element keeps the margin.
            var minX = Js.MinOf(states.Values.Select(state => state.X));
            if (reflow)
            {
                // Offset the diagram only within spare horizontal room. An outer
                // return can then carry a short caption on its left.
                var slack = readableWidthBudget - Js.MaxOf(states.Values.Select(state => state.X + state.Width)) - marginX;
                leftPad = Math.Max(0, Math.Min(14, slack / 2));
            }
            var dx = marginX - minX + leftPad;
            foreach (var state in states.Values) { state.X += dx; state.Cx += dx; }

            if (reflow)
            {
                topSelfLoops = new JsSet<Transition>();
                foreach (var edge in OfKind("arc")) if (edge.From == edge.To && HasLabel(edge)) topSelfLoops.Add(edge);
                loopLanes = true;
                clearanceRetry = true;
            }
            var arcs = AssignArcHeights(clearanceRetry, topSelfLoops, loopLanes);
            var spineClearance = needsSpineClearance
                ? Js.MaxOf(OfKind("spine").Select(edge => LabelBox(edge).Height + Layout.LABEL_GAP - stateHeight / 2), 0) : 0;
            var frameClearance = reflow && frameSpans.Count > 0 ? framePad : 0;
            foreach (var arc in arcs) arc.Rise += spineClearance + frameClearance;
            var minSpineTop = needsSpineClearance
                ? Layout.MARGIN_TOP + Js.MaxOf(arcs.Select(arc => arc.Rise!.Value
                    + (topSelfLoops is not null && topSelfLoops.Has(arc.Transition) ? Layout.LABEL_GAP + arc.LabelHeight : arc.LabelHeight / 2)), spineClearance)
                : Layout.MARGIN_TOP + Js.MaxOf(arcs.Select(arc => arc.Rise!.Value), 0) + (arcs.Any(arc => HasLabel(arc.Transition)) ? 12 : 0);
            var spineTop = Js.MaxOf(arcs.Where(arc => arc.Short).Select(arc => arc.Rise!.Value + arc.LabelHeight + Layout.LABEL_GAP + 4), minSpineTop);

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
            var frames = new List<FrameBox>();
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
                var box = new FrameBox(new(first.X - framePad, spineTop - framePad - spineClearance,
                    last.X + last.Width - first.X + framePad * 2, stateHeight + framePad * 2 + spineClearance));
                frames.Add(box);
                foreach (var target in bracket.Targets) connectors.Add(new Connector { Kind = "frame", Bracket = bracket, Frame = box, LowerId = target, Gap = 0, Order = order });
            }
            // Neighbours in one lower row connect side to side; others loop underneath.
            var rowOrder = rows.Select(list =>
            {
                var sorted = list.ToList();
                Js.Sort(sorted, (a, b) => a.X - b.X);
                return sorted.Select(state => state.Id).ToList();
            }).ToList();
            bool Adjacent(Transition transition)
            {
                var order = rowOrder[DepthOf(transition.From)];
                if (Math.Abs(order.IndexOf(transition.From) - order.IndexOf(transition.To)) != 1) return false;
                if (!reflow || !HasLabel(transition)) return true;
                // A compact row can still have room between two neighbours.
                // Keeping both directions on their facing sides avoids interleaved
                // loops and leaves the bottom ports free for the next row.
                var (a, b) = (Get(transition.From), Get(transition.To));
                var gap = Math.Abs(a.Cx - b.Cx) - (a.Width + b.Width) / 2;
                return gap >= LabelBox(transition).Width + 2 * Layout.CORNER;
            }
            // Side labels ride on the line for groups of three or more. Reserve their
            // actual height before placing rows: horizontal gap growth cannot clear a
            // label trapped between two full-width parallel strokes.
            var sideGroups = new JsMap<string, List<Transition>>();
            void AddLoop(Transition transition, int row) => connectors.Add(new Connector { Kind = "loop", Transition = transition, Gap = row, Order = transition.Index });
            foreach (var transition in OfKind("same"))
            {
                if (!Adjacent(transition))
                {
                    AddLoop(transition, DepthOf(transition.From));
                    continue;
                }
                var pair = new List<string> { transition.From, transition.To };
                Js.SortDefault(pair);
                var key = string.Join(NUL, pair);
                if (!sideGroups.Has(key)) sideGroups.Set(key, []);
                sideGroups.Get(key)!.Add(transition);
            }
            var sideLanes = new List<(List<Transition> Ordered, List<double> Offsets)>();
            var rowHeights = rows.Select(_ => stateHeight).ToList();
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
                // A tall note only needs clearance from its immediate neighbours.
                // Send overflow down a separate return rail instead of stretching
                // every card in the row to accommodate the largest caption.
                var row = DepthOf(ordered[0].From);
                var limit = Js.MinOf(rows[row].Select(HeightLimit));
                var offsets = new List<double> { 0 };
                var heights = ordered.Select(edge => HasLabel(edge) ? LabelBox(edge).Height : 0).ToList();
                for (var i = 1; i < heights.Count; i++)
                {
                    var (a, b) = (heights[i - 1], heights[i]);
                    var pitch = ordered.Count == 2 ? 20 : Math.Max(Math.Max(Math.Min(20, 48 / (double)(ordered.Count - 1)),
                        Math.Max(a, b) / 2 + Layout.CLEARANCE), a != 0 && b != 0 ? (a + b) / 2 + 4 : 0);
                    if (offsets[^1] + pitch + 16 > limit)
                    {
                        foreach (var transition in ordered.Skip(i)) AddLoop(transition, row);
                        ordered.RemoveRange(i, ordered.Count - i);
                        break;
                    }
                    offsets.Add(offsets[^1] + pitch);
                }
                rowHeights[row] = Math.Max(rowHeights[row], offsets[^1] + 16);
                sideLanes.Add((ordered, offsets));
            }
            if (reflow)
            {
                for (var row = 1; row < rowCount; row++) PlanUnderpasses(connectors, rows[row], row);
            }

            foreach (var connector in connectors)
            {
                if (connector.Underpass is { } lane)
                {
                    RequestPort(connector.UpperId!, "bottom", connector, lane.X, connector.Order);
                    RequestPort(connector.LowerId!, "bottom", connector, lane.X, connector.Order);
                }
                else if (connector.Kind == "single")
                {
                    var slot = slots.Get(connector.LowerId!);
                    RequestPort(connector.UpperId!, "bottom", connector, slot is { Row: > 0 } ? slot.State.X - slot.Inset : CxOf(connector.LowerId!), connector.Order);
                    RequestPort(connector.LowerId!, "top", connector, CxOf(connector.UpperId!), connector.Order);
                }
                else if (connector.Kind == "frame")
                {
                    RequestPort(connector.LowerId!, "top", connector, connector.Frame!.Rect.X + connector.Frame.Rect.Width / 2, connector.Order);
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
                var pass = connector.Underpass;
                if (pass is not null)
                {
                    pass.X = Math.Max(pass.Low, Math.Min(pass.High, top));
                    if (pass.X != top && Math.Abs(pass.X - top) < 16) pass.X = Math.Max(pass.Low, Math.Min(pass.High, top + Math.Sign(pass.X - top) * 16));
                }
                var slot = slots.Get(connector.LowerId!);
                var bottom = slot is { Row: > 0 } ? slot.State.X - slot.Inset : pass is not null ? pass.X : PortOf(connector.LowerId!, "top", connector)!.X;
                return new Run { Connector = connector, Tops = [top], Bottoms = [bottom], Lo = Math.Min(top, bottom), Hi = Math.Max(top, bottom), Straight = Math.Abs(top - bottom) < 0.5 };
            }).ToList();
            foreach (var connector in connectors.Where(connector => connector.Underpass is not null))
            {
                var a = connector.Underpass!.X;
                var b = PortOf(connector.LowerId!, "bottom", connector)!.X;
                var run = new Run
                {
                    Connector = new Connector { Kind = "underpass", Transition = connector.Transition, Gap = connector.Gap + 1 },
                    Tops = [a, b], Bottoms = [], Lo = Math.Min(a, b), Hi = Math.Max(a, b), Straight = false,
                };
                connector.Underpass.Run = run;
                runs.Add(run);
            }
            // A separate branch can descend beside a terminal fan. Keep the full
            // frame clearance if a state or a horizontal track enters its columns.
            bool BesideFan()
            {
                var left = grid!.Slots[0].State.X - grid.Slots[0].X - framePad;
                var right = left + grid.Width + 2 * framePad;
                bool Outside(double lo, double hi) => hi + Layout.CLEARANCE <= left || lo - Layout.CLEARANCE >= right;
                return rows[2].All(state => Outside(state.X, state.X + state.Width))
                    && runs.All(run => run.Connector.Gap < 1 || Outside(run.Lo, run.Hi));
            }
            var rowTop = new List<double> { spineTop };
            var trackY = new List<Func<int, double>>();
            for (var row = 0; row < rowCount; row += 1)
            {
                foreach (var state in rows[row])
                {
                    var slot = slots.Get(state.Id);
                    state.Y = rowTop[row] + (slot?.Y ?? 0);
                    // Only branch cards need the extra side lanes. Grid offsets and
                    // the enclosing frame were both packed with STATE_H.
                    state.Height = slot is not null ? stateHeight : rowHeights[row];
                    state.Cy = state.Y + state.Height / 2;
                }
                var besideFan = row == 1 && grid is not null && rowCount == 3 && BesideFan();
                var bottom = rowTop[row] + Math.Max(rowHeights[row], row == 1 && grid is not null && !besideFan ? grid.Height : 0);
                // The compact option reserves frame padding only below the main
                // path. Lower tracks already reserve the measured caption heights.
                var inset = firstTrack + (shortRows && row > 0 ? 0 : frameClearance);
                var active = runs.Where(run => run.Connector.Gap == row).ToList();
                var count = AssignTracks(active);
                if (clearanceRetry && count != 0)
                {
                    var heights = new double[count];
                    foreach (var run in active)
                    {
                        // `heights[undefined]` of a straight run: upstream writes a property that nothing reads.
                        if (run.Track is { } track && (run.Connector.Kind is "loop" or "underpass" || (reflow && run.Connector.Kind == "single")) && HasLabel(run.Connector.Transition!))
                        {
                            heights[track] = Math.Max(heights[track], LabelBox(run.Connector.Transition!).Height);
                        }
                    }
                    var y = new List<double> { bottom + Math.Max(inset, heights[0] / 2 + Layout.CLEARANCE) };
                    for (var i = 1; i < count; i += 1)
                    {
                        y.Add(y[i - 1] + Math.Max(Math.Max(Layout.TRACK_STEP, (heights[i - 1] + heights[i]) / 2 + 4),
                            Math.Max(heights[i - 1], heights[i]) / 2 + Layout.CLEARANCE));
                    }
                    trackY.Add(track => y[track]);
                    if (row + 1 < rowCount) rowTop.Add(y[^1] + Math.Max(drop, heights[^1] / 2 + Layout.CLEARANCE));
                    continue;
                }
                trackY.Add(track => bottom + inset + track * Layout.TRACK_STEP);
                if (row + 1 < rowCount) rowTop.Add((count != 0 ? trackY[row](count - 1) : bottom + inset) + drop);
            }
            if (grid is not null)
            {
                var first = grid.Slots[0].State;
                frames.Add(new(new(first.X - grid.Slots[0].X - framePad, first.Y - framePad,
                    grid.Width + 2 * framePad, grid.Height + 2 * framePad), grid.Direction));
            }
            double RowBottom(int row) => rowTop[row] + rowHeights[row];

            // Routes, keyed by transition.
            var routes = new JsMap<Transition, Route>();
            var junctions = new List<(Pt Point, Bracket Bracket, JsSet<Transition> Members)>();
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
                if (connector.Kind == "underpass") continue;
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
                    var start = connector.Frame is { } box ? box.Rect.Y + box.Rect.Height : upper;
                    List<Pt> down = run.Straight
                        ? [new Pt(top, start), new Pt(top, lower)]
                        : [new Pt(top, start), new Pt(top, y), new Pt(bottom, y), new Pt(bottom, lower)];
                    var slot = slots.Get(connector.LowerId!);
                    if (slot is { Row: > 0 })
                    {
                        down.RemoveAt(down.Count - 1);
                        down.AddRange([new Pt(bottom, slot.State.Cy), new Pt(slot.State.X, slot.State.Cy)]);
                        routes.Set(connector.Transition!, new Route { Points = down, Segment = down.Count - 3, LabelMode = "beside" });
                    }
                    else if (connector.Underpass is { } pass)
                    {
                        var last = pass.Run!;
                        var endX = last.Tops[1];
                        var railY = trackY[gap + 1](last.Track!.Value);
                        down.RemoveAt(down.Count - 1);
                        down.AddRange([new Pt(bottom, railY), new Pt(endX, railY), new Pt(endX, RowBottom(gap + 1))]);
                        var points = connector.Down ? down : Enumerable.Reverse(down).ToList();
                        routes.Set(connector.Transition!, new Route { Points = points, Segment = connector.Down ? points.Count - 3 : 1, LabelMode = "on" });
                    }
                    else if (connector.Kind == "single")
                    {
                        var points = connector.Down ? down : Enumerable.Reverse(down).ToList();
                        routes.Set(connector.Transition!, new Route { Points = points, Segment = connector.Down ? points.Count - 2 : 0, LabelMode = "beside" });
                    }
                    else
                    {
                        var index = 0;
                        foreach (var transition in connector.Bracket!.Transitions.Where(transition => transition.To == connector.LowerId))
                        {
                            routes.Set(transition, new Route { Points = down, Segment = down.Count - 2, LabelMode = index != 0 ? "none" : "beside", Bracket = connector.Bracket, SourceFrame = connector.Frame });
                            index++;
                        }
                    }
                    continue;
                }
                var bracket = connector.Bracket!;
                var labelled = new JsSet<string>();
                var junctionMembers = new JsMap<double, JsSet<Transition>>();
                foreach (var x in run.Tops.Concat(run.Bottoms))
                {
                    if (x > run.Lo + 0.5 && x < run.Hi - 0.5) junctionMembers.Set(x, new JsSet<Transition>());
                }
                foreach (var transition in bracket.Transitions)
                {
                    var tick = PortOf(transition.From, "bottom", connector)!.X;
                    var dropX = PortOf(transition.To, "top", connector)!.X;
                    junctionMembers.Get(tick)?.Add(transition);
                    junctionMembers.Get(dropX)?.Add(transition);
                    List<Pt> points = Math.Abs(tick - dropX) < 0.5
                        ? [new Pt(tick, upper), new Pt(tick, lower)]
                        : [new Pt(tick, upper), new Pt(tick, y), new Pt(dropX, y), new Pt(dropX, lower)];
                    var owner = !labelled.Has(transition.To);
                    labelled.Add(transition.To);
                    routes.Set(transition, new Route { Points = points, Segment = points.Count - 2, LabelMode = owner ? "beside" : "none", Bracket = bracket });
                }
                foreach (var (x, members) in junctionMembers.Entries) junctions.Add((new Pt(x, y), bracket, members));
            }
            // Parallel transitions between two neighbours spread symmetrically around
            // the shared edge, left-to-right ones first; a reciprocal pair lands at ±10.
            foreach (var (ordered, offsets) in sideLanes)
            {
                for (var index = 0; index < ordered.Count; index++)
                {
                    var transition = ordered[index];
                    var from = Get(transition.From);
                    var to = Get(transition.To);
                    var y = from.Cy + offsets[index] - offsets[^1] / 2;
                    List<Pt> points = from.X < to.X ? [new Pt(from.X + from.Width, y), new Pt(to.X, y)] : [new Pt(from.X, y), new Pt(to.X + to.Width, y)];
                    // With three or more parallels the inner strokes leave no lane for a
                    // floating label, so their labels ride on the line like arc labels.
                    routes.Set(transition, new Route { Points = points, Segment = 0, LabelMode = ordered.Count > 2 ? "on" : "above" });
                }
            }

            var stateRight = Js.MaxOf(states.Values.Select(state => state.X + state.Width));
            var (placedLabels, unplacedLabels, horizontalOnly) = PlaceLabelsWithOutsideReturn(routes, frames, stateRight + options.RightPad,
                options.AvoidMarkers ?? (compactSpine || needsSpineClearance));
            var boxes = states.Values.Select(state => state.Rect).Concat(placedLabels.Values.Select(placed => (Rect)placed)).ToList();
            var contentBottom = Math.Max(
                Math.Max(Js.MaxOf(boxes.Select(box => box.Y + box.Height)), Js.MaxOf((grid is not null ? frames : []).Select(frame => frame.Rect.Y + frame.Rect.Height))),
                Js.MaxOf(routes.Values.SelectMany(route => route.Points.Select(point => point.Y))));
            var contentRight = Js.MaxOf(boxes.Select(box => box.X + box.Width));
            return new Geometry2
            {
                Routes = routes, Junctions = junctions, Frames = frames, ContentBottom = contentBottom, ContentRight = contentRight,
                PlacedLabels = placedLabels, UnplacedLabels = unplacedLabels, HorizontalOnly = horizontalOnly,
            };
        }

        // A return from the last row to the initial state can avoid crossing the
        // branches by using the outside margin. Keep ordinary returns in their gap.
        (JsMap<Transition, Placed> PlacedLabels, List<Transition> UnplacedLabels, JsSet<Transition> HorizontalOnly) PlaceLabelsWithOutsideReturn(
            JsMap<Transition, Route> routes, List<FrameBox> frames, double contentRight, bool avoidMarkers)
        {
            if (rowCount < 2) return PlaceLabels(routes, contentRight, avoidMarkers);
            var initial = Get(mainPath[0]);
            var returns = OfKind("between").Where(transition => transition.To == initial.Id && DepthOf(transition.From) == rowCount - 1).ToList();
            if (returns.Count != 1) return PlaceLabels(routes, contentRight, avoidMarkers);
            var transition = returns[0];
            var original = routes.Get(transition);
            if (original is null || original.Points.Count < 4) return PlaceLabels(routes, contentRight, avoidMarkers);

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
            if (crossed < 3) return PlaceLabels(routes, contentRight, avoidMarkers);

            var from = Get(transition.From);
            var routeBoxes = obstacles.SelectMany(route => route).Select(segment => new Rect(
                Math.Min(segment.Start.X, segment.End.X), Math.Min(segment.Start.Y, segment.End.Y),
                Math.Abs(segment.Start.X - segment.End.X), Math.Abs(segment.Start.Y - segment.End.Y))).ToList();
            var lowest = Js.MaxOf(routeBoxes.Select(box => box.Y + box.Height), from.Y + from.Height);
            var bottom = lowest + 28;
            const double rail = 18;
            if (HasLabel(transition) && from.Cx - rail < LabelBox(transition).Width + 2 * Layout.CORNER) return PlaceLabels(routes, contentRight, avoidMarkers);
            // Enter below the UML initial marker; the left rail is outside its dot.
            var entry = initial.Cy + 18;
            List<Pt> points = [new Pt(from.Cx, from.Y + from.Height), new Pt(from.Cx, bottom), new Pt(rail, bottom), new Pt(rail, entry), new Pt(initial.X, entry)];
            var obstaclesOutside = states.Values.Where(state => state != from && state != initial).Select(state => state.Rect)
                .Concat(frames.Select(frame => frame.Rect)).Concat(routeBoxes).ToList();
            // `segmentRectClearance(segment, box) < CLEARANCE`: a null clearance compares as 0.
            if (Geometry.PolylineSegments(points).Any(segment => obstaclesOutside.Any(box => (Geometry.SegmentRectClearance(segment, box) ?? 0) < Layout.CLEARANCE)))
                return PlaceLabels(routes, contentRight, avoidMarkers);

            routes.Set(transition, new Route { Points = points, Segment = 1, LabelMode = "on" });
            var placed = PlaceLabels(routes, contentRight, avoidMarkers);
            if (placed.UnplacedLabels.Count == 0) return placed;
            routes.Set(transition, original);
            return PlaceLabels(routes, contentRight, avoidMarkers);
        }

        // A composite exit leaves the frame directly above its target when possible,
        // clear of the inner phases' own connectors and of sibling exits.
        void PlaceFrameExits(List<Connector> connectors, JsMap<string, JsMap<object, Port>> ports, Func<string, string, object, Port?> portOf)
        {
            var frameConnectors = connectors.Where(connector => connector.Kind == "frame").ToList();
            foreach (var connector in frameConnectors)
            {
                var (rect, bracket) = (connector.Frame!.Rect, connector.Bracket!);
                var inner = mainPath.Skip(bracket.Frame!.Value.Lo).Take(bracket.Frame.Value.Hi - bracket.Frame.Value.Lo + 1)
                    .SelectMany(id => (ports.Get(Slot(id, "bottom"))?.Values ?? []).Select(port => port.X)).ToList();
                var taken = inner.Concat(frameConnectors.Where(other => other.Frame == connector.Frame && other.ExitX is not null).Select(other => other.ExitX!.Value)).ToList();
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
                // The exit now has a real x, which can be on the other side of
                // a single transition from the same group. Match the existing
                // receiving ports to that order without changing their spacing.
                if (reflow)
                {
                    var group = ports.Get(Slot(connector.LowerId!, "top"))!.Values.ToList();
                    double Source(Port port) => port.Key == connector ? connector.ExitX!.Value : portOf(((Connector)port.Key).UpperId!, "bottom", port.Key)!.X;
                    var xs = group.Select(port => port.X).ToList();
                    Js.Sort(xs, (a, b) => a - b);
                    Js.Sort(group, (a, b) => Source(a) - Source(b));
                    for (var i = 0; i < group.Count; i++) group[i].X = xs[i];
                }
            }
        }

        // Each lower row starts every state under the states it connects to in the
        // row above; overlapping blocks merge and centre on their combined ideal.
        void PlaceRow(int row, double rowGap, JsSet<Transition>? blocked)
        {
            var members = rows[row].Where(state => !slots.Has(state.Id)).ToList();
            // Lay out the frame as one block alongside its neighbours.
            var gridBlock = grid is not null && row == 1 ? new State { Source = new JsonObject(), Id = grid.Slots[0].State.Id, Width = grid.Width } : null;
            if (gridBlock is not null) members.Add(gridBlock);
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
            Js.Sort(blocks, (a, b) => Js.Or(a.Ideal - b.Ideal, a.Order - b.Order));
            if (reflow)
            {
                var free = readableWidthBudget - 2 * marginX - members.Sum(state => state.Width);
                // Keep two port widths open on crowded rows. Sparse rows with long
                // captions benefit from room between whole states.
                var cap = packed ? 20 : members.Count > 5 ? Layout.PORT_STEP * 2 : Layout.STATE_MIN_W;
                rowGap = Math.Max(20, Math.Min(cap, Math.Floor(free / (members.Count + 3))));
            }
            // Neighbours joined by a labelled transition keep room for its label.
            double GapBetween(State left, State right) => reflow ? rowGap : Js.MaxOf(transitions
                .Where(transition => HasLabel(transition) && ((transition.From == left.Id && transition.To == right.Id)
                    || (transition.From == right.Id && transition.To == left.Id)))
                .Select(transition => LabelBox(transition).Width + 32), rowGap);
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
            if (reflow)
            {
                var (width, _) = Arrange(blocks);
                var ordered = blocks.SelectMany(block => block.Members).ToList();
                var targets = blocks.SelectMany(block => block.Members.Select(member => block.Ideal - member.Offset - member.Width / 2)).ToList();
                var high = readableWidthBudget - marginX - width;
                var positions = FitPorts(targets, 0, marginX, high);
                // A third parallel arrow cannot use either outside vertical for
                // its label. Leave a horizontal run long enough for the middle text.
                var parallel = new JsMap<(string Upper, string Lower), List<Transition>>();
                foreach (var edge in OfKind("between"))
                {
                    if (bracketOf.Has(edge)) continue;
                    var key = DepthOf(edge.From) < DepthOf(edge.To) ? (edge.From, edge.To) : (edge.To, edge.From);
                    if (DepthOf(key.Item2) != row) continue;
                    if (!parallel.Has(key)) parallel.Set(key, []);
                    parallel.Get(key)!.Add(edge);
                }
                foreach (var ((upper, lower), edges) in parallel.Entries)
                {
                    var pair = edges.Count == 2 && blocked is not null && edges.Any(blocked.Has);
                    if (!pair && edges.Count < 3) continue;
                    var span = Js.MaxOf(edges.Select(edge => LabelBox(edge).Width))
                        + (pair ? 2 * Layout.PORT_STEP : 2 * Layout.CORNER + Layout.PORT_STEP * (edges.Count + 1));
                    var member = Get(lower);
                    var index = ordered.IndexOf(member);
                    var center = Get(upper).Cx - member.Offset - member.Width / 2;
                    var moreRoomOnRight = center - marginX < span && high - center > center - marginX;
                    if ((pair && positions[index] >= center) || ((packed || pair) && moreRoomOnRight))
                    {
                        var right = Math.Min(center + span, high);
                        for (var i = index; i < positions.Count; i++) positions[i] = Math.Max(positions[i], right);
                    }
                    else
                    {
                        var left = Math.Max(center - span, marginX);
                        for (var i = 0; i <= index; i++) positions[i] = Math.Min(positions[i], left);
                    }
                }
                for (var i = 0; i < ordered.Count; i++)
                {
                    ordered[i].X = positions[i] + ordered[i].Offset;
                    ordered[i].Cx = ordered[i].X + ordered[i].Width / 2;
                }
                return;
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
            if (gridBlock is not null)
            {
                foreach (var slot in grid!.Slots)
                {
                    slot.State.X = gridBlock.X + slot.X;
                    slot.State.Cx = slot.State.X + slot.State.Width / 2;
                }
            }
        }

        // terminal-grid.mjs. A terminal fan has no outgoing edges to thread through its columns. Give
        // each deeper row its own vertical lane, outermost lane to deepest state.
        Grid? TerminalGrid(List<State> row, double budget)
        {
            var incoming = new JsMap<string, string?>();
            foreach (var edge in transitions) incoming.Set(edge.To, incoming.Has(edge.To) ? null : edge.From);
            var fans = new JsMap<string, List<State>>();
            foreach (var state in row)
            {
                if (incoming.Get(state.Id) is not { Length: > 0 } source || outgoing.Has(state.Id)) continue;
                if (!fans.Has(source)) fans.Set(source, []);
                fans.Get(source)!.Add(state);
            }
            var sorted = fans.Values.ToList();
            Js.Sort(sorted, (a, b) => b.Count - a.Count);
            if (sorted.Count == 0 || sorted[0].Count < 3) return null;
            var members = sorted[0];
            var otherWidth = row.Aggregate(0.0, (sum, state) => sum + (members.Contains(state) ? 0 : state.Width + Layout.ROW_GAP));
            const double lane = 20;
            var maxColumns = Math.Floor((budget - otherWidth + lane) / (Js.MinOf(members.Select(state => state.Width)) + lane));
            Grid? best = null;
            foreach (var direction in (string[])["RIGHT", "DOWN"])
            {
                for (var columns = 1; columns <= Math.Min(Math.Ceiling(members.Count / 2.0), maxColumns); columns++)
                {
                    var rowsNeeded = (int)Math.Ceiling(members.Count / (double)columns);
                    var gridSlots = members.Select((state, i) => new GridSlot
                    {
                        State = state,
                        Col = direction == "RIGHT" ? i % columns : i / rowsNeeded,
                        Row = direction == "RIGHT" ? i / columns : i % rowsNeeded,
                    }).ToList();
                    var reserve = (rowsNeeded - 1) * lane;
                    double width = 0;
                    for (var col = 0; col < columns; col++)
                    {
                        var stack = gridSlots.Where(slot => slot.Col == col).ToList();
                        if (stack.Count == 0) break;
                        foreach (var slot in stack)
                        {
                            slot.X = width + reserve;
                            slot.Y = slot.Row * (stateHeight + lane);
                            slot.Inset = slot.Row * lane;
                        }
                        width += reserve + Js.MaxOf(stack.Select(slot => slot.State.Width)) + lane;
                    }
                    width -= lane;
                    if (width + otherWidth > budget) continue;
                    var gridHeight = rowsNeeded * (stateHeight + lane) - lane;
                    // Balance the terminal block against the horizontal path. A single
                    // column always flows down even when both enumerations coincide.
                    var score = Math.Max(width + otherWidth, gridHeight * 3);
                    if (best is null || score < best.Score || (score == best.Score && width < best.Width))
                        best = new(gridSlots, width, gridHeight, columns == 1 ? "DOWN" : direction, score);
                }
            }
            return best;
        }

        // lifecycle-underpasses.mjs. A pair of transitions in opposite endpoint order must cross somewhere in
        // the strip between rows. Extend one through a free gap and let it approach
        // the lower row from below. Its return must nest with all existing loops.
        void PlanUnderpasses(List<Connector> connectors, List<State> lowerRow, int rowIndex)
        {
            static bool Interleaves((double Lo, double Hi) a, (double Lo, double Hi) b) =>
                (a.Lo < b.Lo && b.Lo < a.Hi && a.Hi < b.Hi) || (b.Lo < a.Lo && a.Lo < b.Hi && b.Hi < a.Hi);
            static (double Lo, double Hi) Interval(double a, double b) => (Math.Min(a, b), Math.Max(a, b));
            var edges = connectors.Where(c => c.Kind == "single" && c.Gap == rowIndex - 1).ToList();
            var fixedLoops = connectors.Where(c => c.Kind == "loop" && c.Gap == rowIndex)
                .Select(c => Interval(CxOf(c.Transition!.From), CxOf(c.Transition.To))).ToList();
            // A drop to the next row has to pass through this same strip. Shared
            // exits originate on the spine only, so these drops are all singles.
            var drops = connectors.Where(c => c.Kind == "single" && c.Gap == rowIndex).Select(c => CxOf(c.UpperId!)).ToList();
            bool Inverted(Connector a, double ax, Connector b, double bx) => (CxOf(a.UpperId!) - CxOf(b.UpperId!)) * (ax - bx) < 0;
            var conflicts = new List<Connector[]>();
            for (var i = 0; i < edges.Count; i++)
            {
                foreach (var b in edges.Skip(i + 1))
                {
                    if (Inverted(edges[i], CxOf(edges[i].LowerId!), b, CxOf(b.LowerId!))) conflicts.Add([edges[i], b]);
                }
            }
            if (conflicts.Count == 0) return;

            var row = lowerRow.ToList();
            Js.Sort(row, (a, b) => a.X - b.X);
            var lanes = new List<(double Low, double High)>();
            for (var i = 0; i <= row.Count; i++)
            {
                var low = i > 0 ? row[i - 1].X + row[i - 1].Width + 10 : marginX / 2;
                var high = i < row.Count ? row[i].X - 10 : readableWidthBudget - marginX / 2;
                if (low <= high) lanes.Add((low, high));
            }

            (double Cost, List<(Connector Edge, int Lane, double X, (double Lo, double Hi) Span)> Plan)? best = null;
            void Assign(List<Connector> moved, List<(Connector Edge, int Lane, double X, (double Lo, double Hi) Span)> plan, double cost)
            {
                if (plan.Count == moved.Count)
                {
                    if (best is null || cost < best.Value.Cost) best = (cost, plan);
                    return;
                }
                var edge = moved[plan.Count];
                var (from, to) = (CxOf(edge.UpperId!), CxOf(edge.LowerId!));
                for (var lane = 0; lane < lanes.Count; lane++)
                {
                    var x = Math.Max(lanes[lane].Low, Math.Min(lanes[lane].High, from));
                    var span = Interval(x, to);
                    if (drops.Any(drop => span.Lo < drop && drop < span.Hi) || fixedLoops.Any(loop => Interleaves(loop, span))
                        || plan.Any(item => item.Lane == lane || Interleaves(item.Span, span) || Inverted(edge, x, item.Edge, item.X))
                        || edges.Any(other => !moved.Contains(other) && Inverted(edge, x, other, CxOf(other.LowerId!)))) continue;
                    var extra = Math.Abs(x - from) + Math.Abs(x - to) - Math.Abs(from - to);
                    Assign(moved, [.. plan, (edge, lane, x, span)], cost + 100 + extra + Math.Abs(x - from) / 4);
                }
            }

            // Only an endpoint of the first remaining inversion can resolve it.
            // Two moves bound the search at four subsets, even on a dense graph.
            void Cover(List<Connector> moved)
            {
                var first = conflicts.FirstOrDefault(pair => pair.All(edge => !moved.Contains(edge)));
                if (first is null) Assign(moved, [], 0);
                else if (moved.Count < 2) foreach (var edge in first) Cover([.. moved, edge]);
            }
            Cover([]);
            foreach (var (edge, lane, x, _) in best?.Plan ?? []) edge.Underpass = new() { Low = lanes[lane].Low, High = lanes[lane].High, X = x };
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
                // Ports can slide towards one another. Reserve vertical room
                // when even an adjacent return might need its caption outside.
                var (from, to) = (Get(arc.Transition.From), Get(arc.Transition.To));
                var minimum = Math.Abs(from.Cx - to.Cx) - (from.Width + to.Width) / 2 + 2 * Layout.PORT_PAD;
                arc.Short = arc.LabelHeight > 0 && !IsRaised(arc) && minimum < InlineReturnSpan(LabelBox(arc.Transition).Width);
                arc.Rise = Js.MaxOf(blocking.Select(other =>
                {
                    var routeGap = reflow ? 7 : Layout.CLEARANCE;
                    var centeredClearance = (other.LabelHeight + arc.LabelHeight) / 2 + routeGap;
                    // A raised loop reserves its entire mask above the lower rail.
                    var aboveClearance = loopLanes && IsRaised(other) ? Layout.LABEL_GAP + other.LabelHeight + arc.LabelHeight / 2 + Layout.CORNER : 0;
                    var outside = other.Short ? Layout.LABEL_GAP + other.LabelHeight + Math.Max(7, arc.LabelHeight / 2 + routeGap) : 0;
                    return other.Rise!.Value + Math.Max(Math.Max(Layout.ARC_STEP, centeredClearance), Math.Max(aboveClearance, outside));
                }), Math.Max(Layout.ARC_BASE, reflow ? arc.LabelHeight / 2 + Layout.CORNER : 0));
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
                    // A shorter bottom loop must sit inside a longer one on the
                    // same side. A through port sits between the two groups of loops.
                    if (reflow && !OnSpine(id) && slot.EndsWith("|bottom", StringComparison.Ordinal))
                    {
                        bool Inner(Port port) => port.Key is Connector through && through.UpperId == id;
                        if (Inner(left) != Inner(right)) return Inner(left) ? -leftDirection : leftDirection;
                        if (!Inner(left)) return Js.Or(right.OtherX - left.OtherX, left.Order - right.Order);
                    }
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
                if (!slot.EndsWith("|top", StringComparison.Ordinal))
                {
                    foreach (var port in entries.Values)
                    {
                        if (port.Key is not Connector { Underpass: { } lane } through || slot != Slot(through.UpperId!, "bottom")) continue;
                        var vertical = Math.Max(lane.Low, Math.Min(lane.High, port.X));
                        if (Fits(through.UpperId!, "bottom", port, vertical)) port.X = vertical;
                    }
                    continue;
                }
                var lowerId = slot.Split('|')[0];
                if (OnSpine(lowerId)) continue;
                // Validate the final group, since neighboring ports may move together.
                var group = entries.Values.ToList();
                Js.Sort(group, (a, b) => a.X - b.X);
                var state = Get(lowerId);
                var targets = group.Select(port => port.Key is Connector { Kind: "single" } connector
                    ? ports.Get(Slot(connector.UpperId!, "bottom"))?.Get(port.Key)?.X : null).ToList();
                // Move a complete bundle within the overlap of both cards before
                // introducing bends. Keep the upper ports clear of unrelated exits.
                if (group.Count > 1 && targets.All(x => x is { } value && double.IsFinite(value))
                    && group.All(port => ((Connector)port.Key).UpperId == ((Connector)group[0].Key).UpperId))
                {
                    var upperId = ((Connector)group[0].Key).UpperId!;
                    var shift = Math.Max(state.X + Layout.PORT_PAD - targets[0]!.Value,
                        Math.Min(0, state.X + state.Width - Layout.PORT_PAD - targets[^1]!.Value));
                    var upperPorts = ports.Get(Slot(upperId, "bottom"))!;
                    var upper = Get(upperId);
                    if (shift != 0 && targets.Select((target, i) => target!.Value is var x
                        && x + shift >= upper.X + Layout.PORT_PAD && x + shift <= upper.X + upper.Width - Layout.PORT_PAD
                        && x + shift >= state.X + Layout.PORT_PAD && x + shift <= state.X + state.Width - Layout.PORT_PAD
                        && upperPorts.Values.All(port => group.Any(own => own.Key == port.Key) || Math.Abs(port.X - x - shift) >= 12)
                        && (i == 0 || x - targets[i - 1]!.Value >= 12)).All(ok => ok))
                    {
                        for (var i = 0; i < group.Count; i++) group[i].X = upperPorts.Get(group[i].Key)!.X = targets[i]!.Value + shift;
                        continue;
                    }
                }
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
        int AssignTracks(List<Run> runs)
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
                    bool Overlaps(Run other) => other.Lo - 10 < run.Hi && run.Lo < other.Hi + 10;
                    // Backfilling a track above an overlapping peer can cross both
                    // of its risers. Preserve the chosen order when reflowing.
                    if (reflow)
                    {
                        foreach (var (peer, earlier) in assignment.Entries) if (Overlaps(peer)) track = Math.Max(track, earlier + 1);
                    }
                    else while (track < tracks.Count && tracks[track].Any(Overlaps)) track += 1;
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
        (JsMap<Transition, Placed> PlacedLabels, List<Transition> UnplacedLabels, JsSet<Transition> HorizontalOnly) PlaceLabels(
            JsMap<Transition, Route> routes, double contentRight, bool avoidMarkers)
        {
            var placedLabels = new JsMap<Transition, Placed>();
            var unplacedLabels = new List<Transition>();
            var horizontalOnly = new JsSet<Transition>();
            JsMap<Transition, ArrowheadMarker?>? arrowheads = null;
            if (avoidMarkers)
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
                var box = LabelBox(transition);
                var (width, height) = (box.Width, box.Height);
                var (start, end) = (route.Points[route.Segment], route.Points[route.Segment + 1]);
                var candidates = new List<Placed>();
                // A route may be shared with a rejected bypass candidate. Keep the
                // plate's permission to cover its own stroke local to this placement.
                Placed At(double cx, double cy, bool? onRoute = null) => new(cx - width / 2, cy - height / 2, width, height, cx, cy, onRoute ?? route.LabelMode == "on");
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
                            foreach (var shift in reflow ? (double[])[0, -10, 10, -22, 22, -36, 36, -52, 52, -68, 68] : [0, -10, 10])
                            {
                                if (reflow && Math.Abs(shift) > Math.Abs(b.Y - a.Y) / 2 - Layout.LABEL_GAP) continue;
                                candidates.Add(At(x + side * (Layout.LABEL_GAP + width / 2), mid + shift) with { Side = side });
                            }
                        }
                    }
                    var horizontal = route.Points.Skip(1).Select((point, index) => (A: route.Points[index], B: point)).Cast<(Pt A, Pt B)?>()
                        .FirstOrDefault(pair => Math.Abs(pair!.Value.A.Y - pair.Value.B.Y) < 0.5 && Math.Abs(pair.Value.A.X - pair.Value.B.X) > width + 8);
                    if (horizontal is var (from, to) && reflow && route.Bracket is null && Math.Abs(from.X - to.X) > width + 2 * Layout.CORNER)
                    {
                        foreach (var fraction in (double[])[0.5, 0.35, 0.65, 0.2, 0.8])
                        {
                            var cx = from.X + (to.X - from.X) * fraction;
                            if (Math.Min(Math.Abs(from.X - cx), Math.Abs(to.X - cx)) < width / 2 + Layout.CORNER) continue;
                            candidates.Add(At(cx, from.Y, true));
                        }
                    }
                }
                var otherSegments = Others(transition).SelectMany(SegmentsOf).ToList();
                var ownSegments = Siblings(transition).SelectMany(SegmentsOf).ToList();
                bool InX(Placed rect) => rect.X >= 8 && rect.X + rect.Width <= contentRight + marginX - 8;
                bool Clear(Placed rect) => rect.Y >= 4
                    && states.Values.All(state => !Geometry.RectsOverlap(rect, state.Rect, 4))
                    && placedLabels.Values.All(other => !Geometry.RectsOverlap(rect, other, 4))
                    && !(markers?.Any(marker => Arrowhead.MaskCoversArrowhead(rect, marker)) ?? false)
                    && otherSegments.All(segment => (Geometry.SegmentRectClearance(segment, rect) ?? double.PositiveInfinity) >= (reflow ? 7 : Layout.CLEARANCE))
                    && (rect.OnRoute || ownSegments.All(segment => (Geometry.SegmentRectClearance(segment, rect) ?? double.PositiveInfinity) >= Layout.LABEL_GAP - 1));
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
            void AddDuplicates(string collection, string code, string rule, string fix, List<string?> ids)
            {
                foreach (var duplicate in DiagnosticSink.DuplicateDeclarationDiagnostics("lifecycle", collection, ids, _ => rule))
                {
                    var evidence = new JsonObject();
                    if (duplicate.Evidence["duplicateId"] is { } duplicateId) evidence["id"] = duplicateId.DeepClone();
                    evidence["firstPath"] = duplicate.Evidence["firstPath"]!.DeepClone();
                    evidence["duplicatePath"] = duplicate.Evidence["duplicatePath"]!.DeepClone();
                    Add(code, duplicate.Message, new JsonObject { ["collection"] = collection, ["path"] = duplicate.Path }, [fix], evidence);
                }
            }
            if (states.Count != authoredStates.Count)
                AddDuplicates("states", "lifecycle/duplicate-state", "State ids must be unique.", "give every state a unique id", [.. authoredStates.Select(state => state.Source.Str("id"))]);
            var authoredGroups = lifecycle["groups"].AsArrayOrEmpty().ToList();
            if (groupLabels.Count != authoredGroups.Count)
                AddDuplicates("groups", "lifecycle/duplicate-group", "Group ids must be unique.", "give every group a unique id", [.. authoredGroups.Select(group => group.Str("id"))]);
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
                if (state.Source.ContainsKey("group") && !groupLabels.Has(state.Source.Str("group") ?? "undefined"))
                {
                    Add("lifecycle/unknown-group", $"State \"{state.Id}\" uses unknown group \"{state.Source.Str("group")}\".",
                        new JsonObject { ["collection"] = "states", ["path"] = $"/states/{N(index)}/group" },
                        ["declare the group in groups[], or remove the group reference from this state"],
                        new JsonObject { ["unknownGroupId"] = state.Source["group"]?.DeepClone() });
                }
                var brandRail = BrandMarks.BrandTopRailProblem(state.Brand, state.Id, state.Label, PreferredWidth(state), Layout.LabelMinimum, "State");
                if (brandRail is not null) problems.Add(brandRail);
                // Preserve the v3 input limits independently of the larger rendered cards.
                foreach (var (field, name, minimum) in (ValueTuple<string, string, double>[])[("label", "Label", 10), ("sublabel", "Sublabel", 8), ("tag", "Tag", 7)])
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

        double ContentHeight(State state) => Layout.BASE_STATE_HEIGHT + 17 * (wrapped.Get(state.Id)?.Count ?? 0);

        double HeightLimit(State state) => Math.Max(ContentHeight(state) * 1.6, ContentHeight(state) + 2 * Layout.PORT_STEP);

        void ValidateLayout()
        {
            var problems = new List<string>();
            var diagnostics = new List<Diagnostic>();
            if (states.Values.FirstOrDefault(state => state.Height > HeightLimit(state)) is { } tall)
            {
                var message = $"Transition ports exceed the height budget for state \"{tall.Id}\".";
                problems.Add(message);
                diagnostics.Add(new("lifecycle/crowded-side-transitions", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "lifecycle", ["collection"] = "states", ["id"] = tall.Id }, new JsonObject(), [], null));
            }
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
            var presentKinds = new JsSet<string>();
            foreach (var state in states.Values) if (state.Type is { } type) presentKinds.Add(type);
            // The initial marker is always present, but only a real state can drive a Lens.
            var catalog = LegendKinds.Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.lifecycle.{kind}"),
                Interactive: presentKinds.Has(kind), SwatchWidth: kind == "start" ? 26 : null)).ToList();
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

        void ExposeReturnRails(Func<double, double> heightForBottom)
        {
            var (placedLabels, routes) = (geometry.PlacedLabels, geometry.Routes);
            List<RouteInk>? paths = null;
            foreach (var (edge, rect) in placedLabels.Entries.ToList())
            {
                if (!rect.OnRoute) continue;
                var route = routes.Get(edge)!;
                if (route.Points.Count != 4 || route.Segment != 1) continue;
                var (a, b, c, d) = (route.Points[0], route.Points[1], route.Points[2], route.Points[3]);
                var side = Math.Sign(b.Y - a.Y);
                if (side == 0 || side != Math.Sign(c.Y - d.Y) || Math.Abs(b.X - c.X) >= InlineReturnSpan(rect.Width)) continue;
                var cy = b.Y + side * (Layout.LABEL_GAP + rect.Height / 2);
                var next = rect with { Cy = cy, Y = cy - rect.Height / 2, OnRoute = false, OutsideReturn = true };
                if (next.Y < 4 || states.Values.Select(state => state.Rect).Concat(geometry.Frames.Select(frame => frame.Rect)).Any(box => Geometry.RectsOverlap(next, box, 4))
                    || placedLabels.Entries.Any(other => other.Key != edge && Geometry.RectsOverlap(next, other.Value, 4))) continue;
                paths ??= routes.Entries.Select(entry => DrawnTransition(entry.Key, entry.Value.Points)).ToList();
                if (paths.Any(ink => Arrowhead.MaskCoversArrowhead(next, ink.Marker)
                    || RouteCrossings.DrawnPathRectClearance(ink.Path, next, Layout.LABEL_GAP) < Layout.LABEL_GAP - 0.0001)) continue;
                placedLabels.Set(edge, next);
                if (next.Y + next.Height > geometry.ContentBottom)
                {
                    geometry.ContentBottom = next.Y + next.Height;
                    viewBox = [viewBox[0], heightForBottom(geometry.ContentBottom)];
                }
            }
        }

        string RenderState(State state)
        {
            var fill = state.Type is { } fillType && TypeClass.TryGetValue(fillType, out var f) ? f : TypeClass["neutral"];
            var accent = state.Type is { } accentType && TextClass.TryGetValue(accentType, out var a) ? a : "t-muted";
            var initial = state.Id == mainPath[0]
                ? $"\n          <g aria-hidden=\"true\" data-lifecycle-initial-marker=\"\">{InitialMarkerShape(state.X - 26, state.X - 1, state.Cy)}</g>"
                : "";
            var finalBorder = IsFinal(state)
                ? $"\n          <rect data-lifecycle-final-ring=\"\" x=\"{N(state.X + 3)}\" y=\"{N(state.Y + 3)}\" width=\"{N(state.Width - 6)}\" height=\"{N(state.Height - 6)}\" rx=\"5\" class=\"{fill}\" style=\"fill: none\" stroke-width=\"1\"/>"
                : "";
            var group = state.Source.Str("group") is { } id ? groupLabels.Get(id) : null;
            return NodeCard.Render(ctx, state.Source, state.Rect, StateLabels(state), changeReview,
                Truthy(group) ? group : ctx.Locale.Translate(locale, "node.context.lifecycle"),
                stateSteps.Has(state.Id) ? stateSteps.Get(state.Id) : null, state.Brand,
                extra: finalBorder + initial, stepDetail: "context", fill: fill, accent: accent);
        }

        string VariantOf(Transition transition)
        {
            if (Truthy(transition.Variant)) return transition.Variant!;
            return kindOf.Get(transition) == "spine" ? "emphasis" : "default";
        }

        double TransitionStrokeWidth(Transition transition) => VariantOf(transition) == "emphasis" ? 1.8 : 1.2;

        string RenderTransition(Transition transition, int index, IReadOnlySet<int> ports)
        {
            var route = geometry.Routes.Get(transition)!;
            var variant = VariantOf(transition);
            var (cls, fallback) = Geometry.ArrowClassMap.TryGetValue(variant, out var arrow) ? arrow : Geometry.ArrowClassMap["default"];
            var marker = ChangeMarks.ChangeMarkerFor(transition.Source, fallback, changeReview);
            var strokeWidth = TransitionStrokeWidth(transition);
            var d = ConnectorStyle.ConnectorPath(route.Points, Layout.CORNER);
            var junction = route.Bracket is not null ? $" data-composition-junction=\"{Utils.Esc(route.Bracket.Key.Replace(NUL, '+'))}\"" : "";
            var edge = $"          <path {SvgAttrs.FocusEdgeAttrs(transition.From, transition.To, LabelOrNote(transition), N(index), transition.Id)}{ChangeMarks.ChangeEdgeAttrs(changeReview, transition.Source)} data-composition-points=\"{Geometry.RoutePointsValue(route.Points)}\" data-composition-crossover=\"halo\" data-composition-independent=\"true\"{junction} d=\"{d}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\"{ConnectorStyle.PortMarkerAttr(ports, index, marker)} marker-end=\"url(#{marker})\"/>";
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
            var box = LabelBox(transition);
            var (labels, notes) = (box.Labels, box.Notes);
            var both = labels.Count > 0 && notes.Count > 0;
            var label = labels.Count > 0
                ? $"\n          <text x=\"{N(rect.Cx)}\" y=\"{N(baseline)}\" class=\"{accent}\" font-size=\"{N(Layout.LABEL_FONT)}\" text-anchor=\"middle\">{WrappedLines.LineSpans(labels, rect.Cx, Layout.LINE_STEP, prefix)}</text>"
                : "";
            var note = notes.Count > 0
                ? $"\n          <text data-detail=\"fine\" x=\"{N(rect.Cx)}\" y=\"{N(baseline + labels.Count * Layout.LINE_STEP)}\" class=\"t-muted\" font-size=\"{N(Layout.NOTE_FONT)}\" text-anchor=\"middle\">{WrappedLines.LineSpans(notes, rect.Cx, Layout.LINE_STEP, labels.Count > 0 ? "" : prefix)}</text>"
                : "";
            var clip = both ? SvgAttrs.ReadLabelClipAttr(rect.Width, rect.Height, box.ReadWidth, box.ReadHeight,
                reflow || notes.Count > 1 || rect.OutsideReturn ? ReadOffset(geometry.Routes.Get(transition)!, rect, box) : null) : "";
            var readPill = both ? SvgAttrs.ReadLabelPillAttr(rect, box.ReadWidth, box.ReadHeight) : "";
            var pill = ConnectorStyle.EdgeLabelPillAttrs(rect.Height, variant);
            return $"        <g data-detail=\"{(Truthy(transition.Label) ? "context" : "fine")}\" {SvgAttrs.FocusEdgeAttrs(transition.From, transition.To, LabelOrNote(transition), N(index), transition.Id)}{ChangeMarks.ChangeEdgeAttrs(changeReview, transition.Source)}{clip}>\n"
                + $"          <rect x=\"{N(rect.X)}\" y=\"{N(rect.Y)}\" width=\"{N(rect.Width)}\" height=\"{N(rect.Height)}\" rx=\"{N(pill.Rx)}\" class=\"{pill.ClassName}\"{readPill}/>{label}{note}\n"
                + "        </g>";
        }

        // Hide the note without leaving the trigger floating several lines from
        // the stroke. The read plate always remains inside the full measured box.
        static Pt ReadOffset(Route route, Placed rect, Caption box)
        {
            var dy = rect.Height - box.ReadHeight;
            if (route.LabelMode == "above" || rect.OutsideReturn) return new(0, rect.Cy < route.Points[route.Segment].Y ? dy : 0);
            return new(-rect.Side * (rect.Width - box.ReadWidth) / 2, dy / 2);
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
            var junctions = string.Join("\n", geometry.Junctions.Select(junction => $"        <circle cx=\"{N(junction.Point.X)}\" cy=\"{N(junction.Point.Y)}\" r=\"{N(ConnectorStyle.JunctionDotRadius)}\" data-lifecycle-junction=\"\" data-connector-junction=\"branch\" data-junction-keys=\"{string.Join(" ", junction.Members.Select(member => N(member.Index)))}\" class=\"m-default\" stroke=\"var(--mask)\" stroke-width=\"{N(ConnectorStyle.JunctionHaloWidth * 2)}\" paint-order=\"stroke\" aria-hidden=\"true\"/>"));
            var ports = ConnectorStyle.PortDotRoutes([.. transitions.Select(transition => geometry.Routes.Get(transition)?.Points)]);
            var frames = string.Join("\n", geometry.Frames.Select(frame => $"        <rect x=\"{N(frame.Rect.X)}\" y=\"{N(frame.Rect.Y)}\" width=\"{N(frame.Rect.Width)}\" height=\"{N(frame.Rect.Height)}\" rx=\"14\" data-lifecycle-frame=\"\"{(frame.Direction is { } direction ? $" data-terminal-flow=\"{direction}\"" : "")} fill=\"none\" stroke=\"var(--arrow)\" stroke-opacity=\"0.55\" stroke-width=\"1\" stroke-dasharray=\"1.5 3.5\" stroke-linecap=\"round\" aria-hidden=\"true\"/>"));
            var fitCards = grid is null && lifecycle.Arr("cards") is { Count: > 0 } ? " data-reader-fit-cards=\"\"" : "";
            var reading = $" data-reader-min-text=\"{N(smallestText)}\" data-reader-primary-text=\"{N(Layout.LabelMinimum)}\"";
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" data-reader-fit=\"width-first\"{fitCards}{reading} data-lifecycle-layout=\"main-path-v3\" {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"walk\">\n");
            if (legendEntries.Count > 0) sb.Append("        <style>svg[data-lifecycle-layout] [data-legend-count-badge] text { font-size: 10px }</style>");
            sb.Append('\n');
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "lifecycle")).Append('\n');
            sb.Append(Utils.RenderDefinitions(ChangeMarks.ChangeMarkerDefinitions(changeReview, connector: true), connector: true)).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append('\n');
            sb.Append("        <!-- Composite phases -->\n");
            sb.Append(frames).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Transition paths -->\n");
            sb.Append(string.Join("\n", transitions.Select((transition, index) => RenderTransition(transition, index, ports)))).Append('\n');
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
