using System.Text.Json.Nodes;

namespace Archify.Net;

// One `sizes` entry of the column stack (withLabelGutters, withStageSpace); null is an absent key.
internal sealed class ColumnSize
{
    public double? Center, Width, CardWidth, CardOffset, FlankInset, RowGap;
    public double Gutter;
    public List<GutterBranch> Branches = [];
    public JsMap<JsonObject, double> Rails = new();
    // `{ ...size, cardWidth, gutter: 0, branches: [], rails: new Map() }`.
    public ColumnSize Fresh() => new()
    {
        Center = Center, Width = Width, CardWidth = DataflowCompilation.Layout.NodeW, CardOffset = CardOffset, FlankInset = FlankInset, RowGap = RowGap,
    };
}

// A captioned flow through the gap right of a stage.
internal sealed record GutterBranch(JsonObject Flow, double Rise, double X, double Slot, (double Low, double High)? Band, bool Crossed);

// A store on the column stack.
internal sealed record ColumnSpace(List<ColumnSize> Sizes)
{
    public JsMap<JsonObject, IReadOnlyList<string>>? Wraps { get; init; }
    public double? Floor { get; init; }
    public bool FitCaption { get; init; }
    public double? CardMinimum { get; init; }
    public JsMap<string, double>? Tops { get; init; }
    public bool Expanded { get; init; }
    public double? Gutter { get; init; }
}

// dataflow-layout.mjs at v3.5.0 (with the stage-rows.mjs constants it re-exports). The module's exported constants and
// helpers are DataflowCompilation statics; measureDataflow is DataflowGeometry, built once per compileDataflowScene.
internal sealed partial class DataflowCompilation
{
    // `layout` (:19-28), `diagramAreaTop` (:29), `maxReportedOverlapPairs` (:31), MAX_OWN_ROUTE_DISTANCE (:33) and
    // stage-rows.mjs `rowTops` / `nodeGap` (:4-5).
    internal static class Layout
    {
        public const double StageY = 46, StageH = 36, StageBottomPad = 74, LeftX = 100, ColGap = 215, StageW = 168, NodeW = 112;
        public const double LabelH = LabelCapacity.FlowLabelHeight;
        public static readonly double[] RowTops = [128, 242, 356, 470, 584];
        public const double NodeGap = 10;
        public const double CardInset = 14, LabelInset = 8, PortInset = 16, TrackGap = 14, MinimumFlowLength = 34;
        public const double DiagramAreaTop = StageY + StageH + 22;
        public const int MaxReportedOverlapPairs = 256;
        // Allow a clearance gutter beyond two 16px label heights.
        public const double MaxOwnRouteDistance = 36;
    }
    // nodeTextFit (:9-14): the minimums are the shared contextFontMinimum at every use site.
    const double SublabelPreferred = 7, TagPreferred = 7;

    // :16-17 layoutFailure.
    internal static bool LayoutFailure(Exception error) => error is ArchifyDiagnosticException { Diagnostics.Count: > 0 } carrier
        && carrier.Message.StartsWith("Data-flow layout validation failed:", StringComparison.Ordinal);

    // Every route search, including nested validation probes, must see the
    // same column centers. Isolate alternate measurements per compile with a
    // synchronous stack; a render stays on one thread.
    [ThreadStatic] static Stack<ColumnSpace>? columnStack;
    internal static ColumnSpace? Columns => columnStack is { Count: > 0 } stack ? stack.Peek() : null;
    static T RunColumns<T>(ColumnSpace store, Func<T> compile)
    {
        (columnStack ??= new()).Push(store);
        try { return compile(); }
        finally { columnStack.Pop(); }
    }
    // `sizes[index]`: undefined for a fraction or an index off the list.
    static ColumnSize? SizeAt(IReadOnlyList<ColumnSize>? sizes, double index) =>
        sizes is not null && index >= 0 && index < sizes.Count && index == Math.Floor(index) ? sizes[(int)index] : null;
    internal static ColumnSize? ColumnAt(double index) => SizeAt(Columns?.Sizes, index);

    internal static double StageX(double index) => ColumnAt(index)?.Center ?? Layout.LeftX + index * Layout.ColGap;
    internal static double StageWidth(double index) => ColumnAt(index)?.Width ?? Layout.StageW;
    internal static bool HasStageSpace() => Columns?.Expanded == true;
    internal static bool HasLabelGutters() => Columns?.Wraps is not null;
    internal static double? CaptionRail(JsonObject flow, double index) => ColumnAt(index)?.Rails is { } rails && rails.Has(flow) ? rails.Get(flow) : null;
    internal static IReadOnlyList<string>? CaptionLines(JsonObject flow) => Columns?.Wraps?.Get(flow);
    // When rows tighten, give the captions a full track gap horizontally.
    internal static double CaptionInset(JsonObject flow, Bypass? outside, JsMap<string, double>? tops = null) =>
        (tops ?? Columns?.Tops) is not null || (outside?.Inner is { } inner && ReferenceEquals(flow, inner)) ? Layout.TrackGap : Layout.LabelInset;
    internal static (double Left, double Right, double Center) StageGap(double index)
    {
        var left = StageX(index) + StageWidth(index) / 2;
        var right = StageX(index + 1) - StageWidth(index + 1) / 2;
        return (left, right, (left + right) / 2);
    }

    // Put the risers beside a fan's common endpoint. Preserve the order
    // of the routed tracks. On a shared track, turn the longer branch
    // closer to the hub, leaving the opposite legs for captions.
    static void ReserveCaptionRails(ColumnSize stage, int index, JsMap<string, Box> boxes, Bypass? outside, double minGutter)
    {
        var (branches, rails) = (stage.Branches, stage.Rails);
        var elbows = branches.Where(b => b.Rise != 0).ToList();
        if (elbows.Count == 0) return;
        var end = branches.Select(b => b.Flow.From()).Distinct().Count() < branches.Select(b => b.Flow.To()).Distinct().Count() ? "from" : "to";
        // A return in the same gap must not choose which side of the
        // crossover carries the captions just by being declared first.
        var hub = boxes.Get((elbows.FirstOrDefault(b => b.Crossed) ?? elbows[0]).Flow.Str(end)!)!.Stage();
        var sign = hub == index ? 1 : -1;
        var flank = sign > 0 ? "right" : "left";
        var bypass = outside is { Internal: false }
            && ((boxes.Get(outside.Flow.From())!.Stage() == hub && (outside.Sides?.FromSide ?? outside.Side) == flank)
                || (boxes.Get(outside.Flow.To())!.Stage() == hub && (outside.Sides?.ToSide ?? outside.Side) == flank));
        var first = Layout.TrackGap * (bypass ? 2 : 1);
        var pinned = branches.Count(b => HasPinnedFlowGeometry(b.Flow));
        // Center a lone riser as far as its caption permits. A crossing
        // caption also needs the full horizontal slot on the same side.
        if (elbows.Count == 1 && !bypass && pinned == 0)
        {
            var slot = elbows[0].Crossed ? stage.Gutter : elbows[0].Slot;
            stage.Gutter = Math.Max(Math.Max(minGutter, stage.Gutter), slot + first);
            rails.Set(elbows[0].Flow, sign * Math.Min(stage.Gutter / 2, stage.Gutter - slot));
            return;
        }
        foreach (var (flow, rise, x, _, band, _) in elbows)
        {
            var outer = elbows.Count(other =>
            {
                // An ordered lane keeps its vertical interval across refits.
                // Disjoint turns with enough clearance can use the same riser.
                if (band is { } own && other.Band is { } peer && (peer.Low >= own.High + Layout.TrackGap || own.Low >= peer.High + Layout.TrackGap)) return false;
                return other.X == x ? other.Rise * rise > 0 && Math.Abs(other.Rise) > Math.Abs(rise)
                    : sign * (x - other.X) > 0;
            });
            rails.Set(flow, sign * (first + Layout.TrackGap * outer));
        }
        stage.Gutter += rails.Values.Max(Math.Abs);
        // Mixed free and prescribed ports may already use the central track.
        if (pinned > 0 && pinned < branches.Count) stage.Rails = new();
    }

    static bool GrazesCard(JsonObject flow, List<Pt> points, JsMap<string, Box> boxes)
    {
        var segments = Geometry.PolylineSegments(points);
        return boxes.Values.Any(node => node.Id != flow.From() && node.Id != flow.To()
            && segments.Any(s => DataflowFields.Clearance(s, node, Layout.TrackGap) < Layout.TrackGap));
    }

    // A distant stack may need an intermediate row that a sparse stage
    // only traverses. Keep logical rows and aligned runs intact. Tighten
    // the physical spacing only for a bottom card reached entirely from
    // above the gap. An authored row pins its slot in the original grid.
    internal static JsMap<string, double>? CompactStageTops(DataflowDoc dataflow, BypassCapture plan)
    {
        var (nodes, stages, flows) = (dataflow.Nodes, dataflow.Stages, dataflow.Flows);
        var boxes = plan.Boxes!;
        if (plan.Crossings != 0 || Columns is not null || stages.Count == 0 || flows.Any(HasPinnedFlowGeometry)
            || nodes.Any(node => node.ContainsKey("row"))) return null;
        var stacks = stages.Select(_ => new List<Box>()).ToList();
        var ranks = new JsMap<string, double>();
        var peers = new JsMap<string, List<Box>>();
        foreach (var node in boxes.Values)
        {
            if (node.Y != RowY(node.Row())) return null;
            stacks[(int)node.Stage()].Add(node);
            ranks.Set(node.Id, node.Row());
            peers.Set(node.Id, []);
        }
        if (stacks.All(stack => stack.Count < 3)) return null;
        foreach (var (flow, route) in plan.Routes!.Entries)
        {
            Box a = boxes.Get(flow.From())!, b = boxes.Get(flow.To())!;
            if (Math.Abs(a.Stage() - b.Stage()) > 1 || route.Bends > 2) return null;
            peers.Get(a.Id)!.Add(b);
            peers.Get(b.Id)!.Add(a);
        }
        var compact = false;
        foreach (var stack in stacks)
        {
            if (stack.Count < 2) continue;
            Js.Sort(stack, (a, b) => a.Row() - b.Row());
            var (last, upper) = (stack[^1], stack[^2]);
            var next = upper.Row() + 1;
            var attached = peers.Get(last.Id)!;
            if (last.Row() <= next || attached.Count == 0 || attached.Any(n => n.Row() > upper.Row())) continue;
            // An empty row across the entire drawing may be intentional.
            if (!stacks.Any(other => new[] { upper.Row(), next, last.Row() }.All(row => other.Any(n => n.Row() == row)))) continue;
            ranks.Set(last.Id, next);
            compact = true;
        }
        return compact ? CompactRowTops(ranks, boxes, flows) : null;
    }

    internal static JsMap<string, double> CompactRowTops(JsMap<string, double> ranks, JsMap<string, Box> boxes, IReadOnlyList<JsonObject> flows)
    {
        // Leave a full caption slot between vertically connected cards.
        // Independent cards need just the two facing track clearances.
        var tops = new List<double> { Layout.RowTops[0] };
        var pitch = Layout.RowTops[1] - Layout.RowTops[0];
        var tallest = Js.MaxOf(boxes.Values.Select(node => node.Height));
        var tight = Math.Min(pitch, tallest + 2 * Layout.TrackGap);
        for (var row = 1; row < Layout.RowTops.Length; row++)
        {
            var linked = flows.Any(flow => boxes.Get(flow.From())!.Stage() == boxes.Get(flow.To())!.Stage()
                && (ranks.Get(flow.From()) < row) != (ranks.Get(flow.To()) < row));
            tops.Add(tops[^1] + (linked ? pitch : tight));
        }
        var result = new JsMap<string, double>();
        foreach (var (id, row) in ranks.Entries) result.Set(id, tops[(int)row]);
        return result;
    }

    // Keep the regular column pitch for short captions. In a crowded gap
    // reserve the full pill plus air on both sides of the stage borders.
    // The card inset also clears the port dot and the six-unit chevron.
    // Null when nothing is crowded (upstream's undefined), else what `compile` returns.
    internal static T? WithLabelGutters<T>(DataflowDoc dataflow, BypassCapture plan, Bypass? outside, Func<T?> compile, bool force = false,
        JsMap<JsonObject, LaneTrack>? lanes = null, JsMap<string, double>? tops = null, double gutter = 0, JsMap<JsonObject, RouteMetrics>? previous = null)
        where T : class
    {
        var (nodes, stages, flows) = (dataflow.Nodes, dataflow.Stages, dataflow.Flows);
        var (boxes, routes) = (plan.Boxes!, plan.Routes!);
        if (HasLabelGutters() || dataflow.AuthoredViewBox || stages.Count == 0
            || nodes.Any(n => n.ContainsKey("width") || n.ContainsKey("height") || n.ContainsKey("yOffset"))
            || flows.Any(JointLabelRouting.HasPinnedFlowPosition)) return null;
        var space = Columns;
        var fitCaption = plan.Width > DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH;
        var sizes = stages.Select((_, i) => (SizeAt(space?.Sizes, i) ?? new()).Fresh()).ToList();
        var wraps = new JsMap<JsonObject, IReadOnlyList<string>>();
        foreach (var node in boxes.Values)
        {
            if (SizeAt(sizes, node.Stage()) is not { } stage) return null;
            stage.CardWidth = Math.Max(stage.CardWidth!.Value, node.Width);
        }
        double? flank = outside is { Internal: true } ? boxes.Get(outside.Flow.From())!.Stage() : null;
        double shortCaption = 0;
        var crowded = outside is not null || force || tops is not null;
        foreach (var (flow, route) in routes.Entries)
        {
            var (rect, points) = (route.Rect, route.Points);
            crowded = crowded || GrazesCard(flow, points, boxes);
            if (rect is null) continue;
            double from = boxes.Get(flow.From())!.Stage(), to = boxes.Get(flow.To())!.Stage();
            // The compact grid may have forced a short caption onto two lines.
            // Size the new gutter for the full pill before retaining an elbow break.
            var labelWidth = LabelCapacity.FlowLabelSize(flow, fitCaption: fitCaption).Width;
            if (from == flank && from == to && ShortVertical(flow, points, rect.Height)
                && labelWidth <= sizes[(int)from].CardWidth / 2 + Layout.CardInset) shortCaption = Math.Max(shortCaption, Math.Ceiling(labelWidth));
            if (Math.Abs(from - to) != 1)
            {
                // The midpoint of a vertical handoff or an even-length skip is
                // inside a stage. Reserve room there before fitting the gutters.
                if (lanes is not null && SizeAt(sizes, (from + to) / 2) is { } middle && lanes.Get(flow)?.Wrap is null)
                    middle.Width = Math.Max(middle.Width ?? 0, Math.Ceiling(labelWidth) + 2 * Layout.LabelInset);
                continue;
            }
            var stage = sizes[(int)Math.Min(from, to)];
            // Moving the outer diagonal frees one rail for the inner one,
            // even if that route previously needed a four-turn detour.
            var elbow = ReferenceEquals(flow, outside?.Inner) || (!ReferenceEquals(flow, outside?.Flow) && !ReferenceEquals(flow, outside?.Onward)
                && points.Count == 4 && points[1].X == points[2].X);
            var rise = elbow ? points[0].Y - points[^1].Y : 0;
            var inset = Math.Max(CaptionInset(flow, outside, tops), Math.Ceiling(6 * route.MarkerScale) + 10 - Layout.CardInset);
            if (points.Count == 3 || labelWidth + Layout.LabelInset > Layout.ColGap - Layout.StageW) crowded = true;
            // An alternate grid cannot introduce a new line break. Size its
            // gutter for the unbroken caption instead of rejecting it later.
            var canWrap = labelWidth > Layout.NodeW && string.IsNullOrEmpty(flow.Str("classification")) && (previous is null || previous.Get(flow)!.Rect?.Lines is not null);
            if (canWrap && rise != 0 && rect.Lines is { } lines)
            {
                wraps.Set(flow, lines);
                labelWidth = LabelCapacity.FlowLabelSize(flow, lines, fitCaption).Width;
            }
            else if (canWrap && rect.Lines is null && labelWidth <= 2 * Layout.NodeW
                && LabelCapacity.BalancedCaption(flow, fitCaption) is { } split && split.Width <= Layout.NodeW)
            {
                wraps.Set(flow, split.Lines);
                labelWidth = split.Width;
            }
            var slot = Math.Ceiling(labelWidth + 2 * inset);
            stage.Gutter = Math.Max(stage.Gutter, slot);
            (double, double)? band = lanes is null ? null : (Math.Min(points[0].Y, points[^1].Y), Math.Max(points[0].Y, points[^1].Y));
            stage.Branches.Add(new(flow, rise, points[1].X, slot, band, plan.CrossedFlows!.Has(flow)));
        }
        if (!crowded) return null;
        foreach (var stage in sizes) stage.Width = Math.Max(stage.Width ?? 0, stage.CardWidth!.Value + 2 * Layout.CardInset);
        // Include the rail and its clearance in the frame it rounds, including
        // the terminal fallback when the ordered grid cannot fit the captions.
        void ReserveFlank(int index, double reach)
        {
            var edge = sizes[index < 0 ? sizes.Count + index : index];
            edge.FlankInset = Math.Max(edge.FlankInset ?? 0, reach + Layout.LabelInset);
            edge.Width = Math.Max(edge.Width!.Value, edge.CardWidth!.Value + 2 * edge.FlankInset.Value);
        }
        if (outside?.Inner is not null)
        {
            var (fromSide, toSide) = outside.Sides!.Value;
            ReserveFlank(fromSide == "left" || toSide == "left" ? 0 : -1, Layout.CardInset + Layout.TrackGap);
        }
        if (flank is { } column)
        {
            // Give the bypass its own caption margin. Short vertical transfers
            // use the opposite side so their pills can't be read as its label.
            if (routes.Get(outside!.Flow)?.Rect is not { Lines: null }) return null;
            var caption = LabelCapacity.FlowLabelSize(outside.Flow, fitCaption: fitCaption).Width;
            if (caption > Layout.NodeW) return null;
            var stage = sizes[(int)column];
            double width = stage.Width!.Value, cardWidth = stage.CardWidth!.Value;
            const double margin = 2 * Layout.LabelInset;
            var inset = Layout.PortInset + Math.Ceiling(caption) + margin;
            var near = Math.Max(0, inset - (width - cardWidth) / 2);
            var far = Math.Max(0, shortCaption + margin - width / 2);
            stage.Width = width + (near + far);
            stage.CardOffset = (outside.Side == "left" ? near - far : far - near) / 2;
            stage.FlankInset = (stage.Width - cardWidth) / 2;
        }
        foreach (var track in lanes?.Values ?? [])
        {
            if (track.Wrap is not null || (track.Reach ?? 0) != 0)
                ReserveFlank((int)(track.Flank ?? (track.Wrap == "left" ? 0 : -1)), track.Reach ?? Layout.TrackGap);
        }
        sizes[0].Center = Math.Max(Layout.LeftX, 24 + sizes[0].Width!.Value / 2);
        for (var i = 1; i < sizes.Count; i++)
        {
            var (a, b) = (sizes[i - 1], sizes[i]);
            var halfWidths = (a.Width!.Value + b.Width!.Value) / 2;
            var minGutter = Math.Max(Math.Max(Layout.ColGap - (lanes is not null ? Layout.StageW : halfWidths), space?.Gutter ?? 0), gutter);
            ReserveCaptionRails(a, i - 1, boxes, outside, minGutter);
            b.Center = a.Center!.Value + halfWidths + Math.Max(a.Gutter, minGutter);
            foreach (var (flow, offset) in a.Rails.Entries.ToList())
                a.Rails.Set(flow, (offset > 0 ? a.Center.Value + a.Width.Value / 2 : b.Center.Value - b.Width.Value / 2) + offset);
        }
        // Preserve the original text floor when the intrinsic-height reader
        // can display it. Otherwise let the new canvas set its normal minimum.
        var last = sizes[^1];
        var canvas = Math.Ceiling(last.Center!.Value + last.Width!.Value / 2 + 24);
        var original = DesktopReadability.MinimumReadableSourceTextPx(plan.Width);
        var minimum = Math.Ceiling(original * 10) / 10;
        double? floor = DesktopReadability.MeetsDesktopReadabilityFloor(canvas, plan.Height + 24, minimum, 10) ? minimum : null;
        // Compensate for the extra downscaling up to the normal subtitle size.
        var scale = DesktopReadability.MinimumReadableSourceTextPx(canvas) / original;
        var cardMinimum = Math.Min(9.5, Math.Ceiling(SublabelPreferred * scale * 10) / 10);
        return RunColumns(new(sizes)
        {
            Wraps = wraps, Floor = floor, FitCaption = fitCaption, CardMinimum = cardMinimum, Tops = tops, Expanded = space?.Expanded == true,
        }, compile);
    }

    internal static T? WithStageSpace<T>(DataflowDoc dataflow, double gutter, double rowGap, Func<T?> compile) where T : class
    {
        var sizes = dataflow.Stages.Select(_ => new ColumnSize { Width = Layout.StageW, RowGap = rowGap }).ToList();
        foreach (var n in dataflow.Nodes)
        {
            if (SizeAt(sizes, n.Stage()) is not { } size) return null;
            var required = Math.Ceiling(Math.Max(Math.Max(Utils.TextUnits(n.Str("label")) * 6.2 - 6,
                TextFit.MinimumNodeTextWidth(n.Str("sublabel"), 8) + 8), TextFit.MinimumNodeTextWidth(n.Str("tag"), 8) + 8));
            size.Width = Math.Max(size.Width!.Value, required + 16);
        }
        double x = 24;
        foreach (var size in sizes)
        {
            size.Center = x + size.Width!.Value / 2;
            x += size.Width.Value + gutter;
        }
        return RunColumns(new(sizes) { Expanded = true, Gutter = gutter }, compile);
    }

    // flowStrokeWidth (dataflow-svg.mjs has the same body).
    internal static double FlowStrokeWidth(JsonObject flow) => Js.Or(flow.Num("width"), flow.Str("variant") == "emphasis" ? 1.8 : 1.4);

    // The dot and chevron consume both ends of a short vertical shaft.
    internal static bool ShortVertical(JsonObject flow, IReadOnlyList<Pt> points, double height)
    {
        if (points.Count != 2 || points[0].X != points[1].X || height != Layout.LabelH) return false;
        var shaft = Math.Abs(points[1].Y - points[0].Y) - 6 - 6 * FlowStrokeWidth(flow);
        return shaft - height < 2 * Layout.TrackGap;
    }

    internal readonly record struct PortItem(JsonObject? Flow, bool Incoming, double Width);

    // Arrowheads are seven stroke-width units tall. Reserve two units of clear ink within the automatic spread's 18px limit.
    internal static double PortPitch(double width, bool incoming) => Math.Ceiling(width * (incoming ? 7 : 1)) + 2;

    internal static double PortSpan(IReadOnlyList<PortItem> items, double minimumPitch = 0) => 2 * Layout.PortInset
        + Math.Max(0, items.Count - 1) * Math.Min(18, Js.MaxOf(items.Select(item => PortPitch(item.Width, item.Incoming)), minimumPitch));

    // stage-rows.mjs:7-9 stageRowBounds: `rowTops[row] + (node.yOffset ?? 0)`, `node.height ?? 58`.
    internal static (double Y, double Height) StageRowBounds(JsonObject node, double? row) =>
        (RowY(row) + (node.Num("yOffset") ?? 0), node.Num("height") ?? 58);

    // `rowTops[row]`: undefined (NaN in arithmetic) off the five rows.
    static double RowY(double? row) => row is { } r && r >= 0 && r < Layout.RowTops.Length && r == Math.Floor(r) ? Layout.RowTops[(int)r] : double.NaN;

    // joint-label-routing.mjs:10-12 hasPinnedFlowGeometry.
    internal static bool HasPinnedFlowGeometry(JsonObject flow) => JointLabelRouting.HasPinnedFlowGeometry(flow);
}

// measureDataflow: the geometry every candidate row set of one scene shares.
internal sealed class DataflowGeometry
{
    readonly RenderContext ctx;
    readonly bool unpinnedFlows;
    public bool AutomaticShowcase { get; }
    public double[] InitialViewBox { get; }
    public double ContextFontMinimum { get; }
    public bool FitCaption { get; }
    public double? CardMinimum { get; }

    public DataflowGeometry(RenderContext ctx, JsonObject dataflow, string? qualityProfile)
    {
        this.ctx = ctx;
        var meta = ctx.Meta!;
        var nodes = dataflow["nodes"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        var flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        // Authored geometry preserves established node sizing and canvas height.
        AutomaticShowcase = qualityProfile == "showcase"
            && !meta.ContainsKey("viewBox")
            && !nodes.Any(node => node.ContainsKey("width"));
        unpinnedFlows = AutomaticShowcase && !flows.Any(DataflowCompilation.HasPinnedFlowGeometry);
        var lastStage = dataflow["stages"].AsArrayOrEmpty().Count() - 1;
        var stageRight = DataflowCompilation.StageX(lastStage) + DataflowCompilation.StageWidth(lastStage) / 2;
        var nodeRights = nodes.Select(node => DataflowCompilation.StageX(node.Num("stage") ?? double.NaN) + Js.Or(node.Num("width"), DataflowCompilation.Layout.NodeW) / 2)
            .Where(double.IsFinite).ToList();
        var pinnedLabelRights = flows
            .Where(flow => !string.IsNullOrEmpty(flow.Str("label")) && flow["labelAt"] is JsonArray at && Geometry.IsFinitePoint([.. at.Select(J.Coord)]))
            .Select(flow => J.Coord(flow["labelAt"]![0]) + LabelCapacity.FlowLabelSize(flow).Width / 2).ToList();
        var contentWidth = Math.Ceiling(Js.MaxOf([stageRight, .. nodeRights, .. pinnedLabelRights, 0], double.NegativeInfinity) + 24);
        InitialViewBox = meta["viewBox"] is JsonArray authored
            ? [.. authored.Select(J.Coord)]
            : [Math.Max(480, contentWidth), 720];
        ContextFontMinimum = AutomaticShowcase
            ? DataflowCompilation.Columns?.Floor ?? Math.Max(6, Math.Ceiling(DesktopReadability.MinimumReadableSourceTextPx(InitialViewBox[0]) * 10) / 10)
            : 6;
        FitCaption = DataflowCompilation.Columns?.FitCaption == true;
        CardMinimum = DataflowCompilation.Columns?.CardMinimum;
    }

    // :59 `measureNode(node, row = node.row)`.
    public Box MeasureNode(JsonObject node) => MeasureNode(node, node.Num("row"));

    // :59-72 measureNode.
    public Box MeasureNode(JsonObject node, double? row)
    {
        var column = DataflowCompilation.ColumnAt(node.Stage());
        var cx = DataflowCompilation.StageX(node.Stage()) + (column?.CardOffset ?? 0);
        // Refitting the text must not consume the space reserved for a bypass.
        var available = DataflowCompilation.StageWidth(node.Stage()) - 2 * (column?.FlankInset ?? 0);
        // Expand only automatic showcase widths, within the stage and canvas.
        var contextWidth = Js.MaxOf(new[] { node.Str("sublabel"), node.Str("tag") }.Select(text =>
            !string.IsNullOrEmpty(text) ? TextFit.MinimumNodeTextWidth(text, Math.Max(7, ContextFontMinimum)) + 8 : 0), 0);
        var maxAutoWidth = Math.Min(Math.Min(available, (cx - 24) * 2), (InitialViewBox[0] - 24 - cx) * 2);
        var brand = node["brand"].Truthy();
        var requiredLabel = unpinnedFlows && !brand ? Math.Ceiling(Utils.TextUnits(node.Str("label")) * 6.2 - 6) : 0;
        var labelWidth = unpinnedFlows && !brand && requiredLabel <= maxAutoWidth ? requiredLabel : 0;
        var width = Js.Or(node.Num("width"), AutomaticShowcase
            ? Math.Max(Math.Max(column?.CardWidth ?? DataflowCompilation.Layout.NodeW, labelWidth), Math.Min(maxAutoWidth, Math.Ceiling(contextWidth)))
            : DataflowCompilation.Layout.NodeW);
        var (rowTop, height) = DataflowCompilation.StageRowBounds(node, row);
        double? top = row == node.Num("row") && DataflowCompilation.Columns?.Tops is { } tops && tops.Has(node.Str("id") ?? "undefined")
            ? tops.Get(node.Str("id") ?? "undefined") : null;
        var y = top ?? rowTop + (column?.RowGap ?? 0) * (row ?? double.NaN);
        return new Box
        {
            Id = node.Str("id") ?? "undefined", Source = node, Brand = ctx.Brands.BrandMarkFor(node),
            Width = width, Height = height, X = cx - width / 2, Y = y, Cx = cx, Cy = y + height / 2,
        };
    }
}
