using System.Text.Json.Nodes;

namespace Archify.Net;

internal sealed class PhaseSpan
{
    public double X { get; set; }
    public double Width { get; set; }
    public double Cx { get; set; }
}

internal sealed class GroupSpan
{
    public double X { get; set; }
    public double Width { get; set; }
    public double Top { get; set; }
    public double? Height { get; set; }
}

// The last phase, folded under the lane that holds all its cards.
internal sealed record FoldedPhase(JsonObject Phase, JsonNode? Lane);

// createReadableLayout's result; createLegacyLayout and rescueLayout leave the fields they have no key for null, which is what
// upstream's `layout.laneHeights?.[i] ?? layout.laneH` style reads see. Mutable: the legend footprint, the side channels and the
// compiler change it after it is built.
internal sealed class ReadableLayout
{
    public required string Contract { get; init; }
    public bool Craft { get; init; }
    public FoldedPhase? FoldedPhase { get; init; }
    public bool AutomaticSpacing { get; init; }
    public double LaneX { get; init; } = 40;
    public double LaneY { get; init; } = 52;
    public double LaneW { get; set; }
    public double LaneH { get; init; } = 104;
    public List<double>? LaneHeights { get; set; }
    public double LaneGap { get; init; } = 20;
    public double LaneTitleH { get; set; } = 30;
    public List<double>? GroupHeaderHeights { get; init; }
    public List<double>? GroupFooterHeights { get; init; }
    public bool InsetBottomTracks { get; init; }
    public double? ReturnPitch { get; init; }
    public List<JsonObject?> TopTracks { get; init; } = [];
    public double? TopPitch { get; init; }
    // Centre offsets by node id: a stack in one column, or the two rows of a lane that a shortcut passes.
    public JsMap<string, double>? NodeOffsets { get; set; }
    public JsMap<string, double>? RowOffsets { get; init; }
    public List<JsonObject> StackExits { get; set; } = [];
    public double ReturnGap { get; set; }
    public double? CompactLaneWidth { get; set; }
    // null for the legacy layout (the key is absent there).
    public double? LaneLabelWidth { get; init; }
    public double[] ColXs { get; set; } = [];
    public double NodeW { get; init; } = 92;
    public double NodeH { get; init; } = 52;
    public double DefaultViewBoxWidth { get; set; }
    public JsSet<string>? ChannelLabelEdgeKeys { get; init; }
    public List<string>? WidthContributors { get; init; }
    public List<string>? HeightContributors { get; init; }
    public bool CompactFirstColumn { get; set; }

    // Folded layouts. Keys: node id, relationship, phase, group, lane id.
    public JsMap<string, double>? SpineOffsets { get; set; }
    public JsMap<string, Pt>? GridCenters { get; set; }
    public JsMap<JsonObject, ChannelTrack>? Channels { get; set; }
    public JsMap<JsonObject, PhaseSpan>? PhaseSpans { get; set; }
    public JsMap<string, JsonObject>? PhaseStarts { get; set; }
    public double? PhaseLabelX { get; set; }
    public JsMap<JsonObject, GroupSpan>? GroupSpans { get; set; }
    public JsMap<string, (double X, double Width)>? ColumnFrames { get; set; }
}

// workflow-layout.mjs: the rank layout. Ids are IdKey strings.
internal static partial class WorkflowModel
{
    public const double LaneLeftMargin = 40, LaneRightMargin = 16, AutomaticLaneInset = 14, MinimumLaneInset = 8, SpareLaneMargin = LaneLeftMargin - LaneRightMargin,
        BaseReadableLaneHeight = 104, BaselinePitch = 120, InlineLabelInset = 12, LaneLabelGap = 8, OuterTrackInset = 8, ExceptionFrameInset = 6;
    const double MinimumReadableLaneWidth = 640, GroupNaturalSpan = 100;

    // Reserve the same clear approach inside either kind of lane, measured
    // from the exact outline used by both routing and SVG painting.
    public static double WorkflowLaneInset(JsonObject lane) => HardRouteRhythm.Interior + (lane.Str("variant") == "exception" ? ExceptionFrameInset : 0);

    public static Rect ExceptionLaneBounds(double x, double y, double width, double height) =>
        new(x + ExceptionFrameInset, y + ExceptionFrameInset, width - 2 * ExceptionFrameInset, height - 2 * ExceptionFrameInset);

    public static string LaneHeaderText(JsonObject lane, int index) =>
        $"{(lane.Str("variant") == "exception" ? "EX" : Js.Num(index + 1).PadLeft(2, '0'))} / {Tpl(lane, "label")}";

    public const double CraftLaneTitleFont = 11.5, CraftLaneTitleInset = 10;
    public static double LaneHeaderWidth(JsonObject lane, int index, bool craft = false) => craft
        ? Math.Ceiling(TextFit.ConservativeHeaderTextWidth(LaneHeaderText(lane, index), CraftLaneTitleFont)) + 2 * CraftLaneTitleInset
        : Utils.TextUnits(LaneHeaderText(lane, index)) * 6.2;

    internal static JsMap<string, JsonObject> ById(IEnumerable<JsonObject> items)
    {
        var map = new JsMap<string, JsonObject>();
        foreach (var item in items) map.Set(IdKey(item["id"]), item);
        return map;
    }

    internal static JsMap<string, int> LaneOrder(WorkflowDoc w)
    {
        var order = new JsMap<string, int>();
        for (var index = 0; index < w.Lanes.Count; index++) order.Set(IdKey(w.Lanes[index]["id"]), index);
        return order;
    }
    static int? RowOf(JsMap<string, int> laneOrder, JsonObject? node) => node is not null && laneOrder.Has(IdKey(node["lane"])) ? laneOrder.Get(IdKey(node["lane"])) : null;

    // A straight handoff between neighbouring lanes crosses the lower
    // lane's heading. Only consider the first column and actual detours.
    // `routed`: the receipt's edges with their number of points, and its first column; null when a failed router stopped
    // before it could report any paths.
    public static JsSet<int> BlockedLaneEntries(WorkflowDoc w, IEnumerable<(string From, string To, int Points)>? routed, double firstColumn = 0)
    {
        var order = LaneOrder(w);
        var first = new JsMap<string, int>();
        foreach (var node in w.Nodes) if (Col(node) == 0 && RowOf(order, node) is { } row) first.Set(IdKey(node["id"]), row);
        var entries = new JsSet<int>();
        foreach (var (from, to, points) in routed ?? w.Edges.Select(edge => (IdKey(edge["from"]), IdKey(edge["to"]), 0)))
        {
            if (points == 2 || !first.Has(from) || !first.Has(to)) continue;
            int a = first.Get(from), b = first.Get(to);
            if (Math.Abs(a - b) != 1) continue;
            var index = Math.Max(a, b);
            var right = LaneLeftMargin + 14 + LaneHeaderWidth(w.Lanes[index], index);
            if (routed is null || right + HardRouteRhythm.Endpoint > firstColumn) entries.Add(index);
        }
        return entries;
    }

    // A terminal branch can use the free end of its own lane. Keep logical
    // rank IDs, and move its heading with the cards. A phase on the main path
    // or spanning multiple lanes must retain its original horizontal interval.
    static FoldedPhase? FoldTerminalPhase(WorkflowDoc w, double[] colXs, double clearance, WorkflowWidths widths)
    {
        var phase = w.Phases?.LastOrDefault();
        if (phase is null || !(phase.Num("fromCol") > 0) || phase.Num("toCol") != colXs.Length - 1
            || w.Groups is { Count: > 0 } || w.MainPath is not { Count: > 0 }) return null;
        var fromCol = phase.Num("fromCol")!.Value;
        var branch = w.Nodes.Where(node => Col(node) >= fromCol).ToList();
        var lane = branch.FirstOrDefault()?["lane"];
        var mainPathIds = w.MainPath.Select(IdKey).ToHashSet(StringComparer.Ordinal);
        if (!lane.Truthy() || branch.Any(node => !StrictEquals(node["lane"], lane) || mainPathIds.Contains(IdKey(node["id"])))) return null;
        var index = w.Lanes.FindIndex(item => StrictEquals(item["id"], lane));
        if (index < 0) return null;
        var prior = w.Nodes.Where(node => Col(node) < fromCol).ToList();
        double Right(IEnumerable<JsonObject> cards) => Js.MaxOf(cards.Select(node => ColAt(colXs, Col(node)) + AuthoredNodeWidth(node, widths) / 2));
        var shift = Right(branch) - Right(prior);
        var left = Js.MinOf(branch.Select(node => ColAt(colXs, Col(node)) - AuthoredNodeWidth(node, widths) / 2)) - shift;
        var heading = LaneLeftMargin + LaneHeaderWidth(w.Lanes[index], index) + 24;
        if (shift <= 0 || left < heading || left < Right(prior.Where(node => StrictEquals(node["lane"], lane))) + clearance) return null;
        for (var col = (int)fromCol; col < colXs.Length; col++) colXs[col] -= shift;
        return new(phase, lane);
    }

    // A horizontal shortcut and a vertical handoff cannot both pass through
    // the same card. Separate the two paths inside their lane, leaving the
    // other lanes at their measured heights.
    static JsMap<string, double>? BypassRowOffsets(WorkflowDoc w, JsMap<string, JsonObject> byId, JsMap<string, int> laneOrder)
    {
        if (w.MainPath is not { Count: > 0 } mainPath) return null;
        JsonObject? Node(JsonNode? id) => byId.Get(IdKey(id));
        int? Row(JsonObject? node) => RowOf(laneOrder, node);
        var lower = new JsMap<string, JsSet<string>>();
        for (var i = 1; i + 1 < mainPath.Count; i++)
        {
            var (before, step, after) = (Node(mainPath[i - 1]), Node(mainPath[i]), Node(mainPath[i + 1]));
            if (before is null || step is null || after is null || lower.Has(IdKey(step["lane"]))) continue;
            var row = Row(step);
            if (StrictEquals(before["lane"], step["lane"]) && Row(after) > row && Col(step) < Col(after)
                && w.Edges.Any(e => StrictEquals(e["from"], before["id"]) && StrictEquals(e["to"], after["id"]))
                && w.Edges.Any(e => StrictEquals(e["from"], step["id"]) && Node(e["to"]) is { } target && Col(target) == Col(step) && Row(target) > row))
            {
                // Leave the direct exit above the decision and its downward branch.
                lower.Set(IdKey(step["lane"]), [IdKey(step["id"])]);
            }
            else if (Row(before) < row && Row(after) < row)
            {
                // Keep an upward return above a branch spanning its column.
                var span = w.Edges.Find(e => Node(e["from"]) is { } a && Node(e["to"]) is { } b && StrictEquals(a["lane"], step["lane"])
                    && StrictEquals(b["lane"], step["lane"]) && Col(a) < Col(step) && Col(step) < Col(b));
                if (span is not null) lower.Set(IdKey(step["lane"]), [IdKey(span["from"]), IdKey(span["to"])]);
            }
        }
        if (lower.Count == 0) return null;
        var halfPitch = new JsMap<string, double>();
        foreach (var node in w.Nodes)
        {
            // A horizontal shaft passes the other row at card-centre height.
            var pitch = AuthoredNodeHeight(node) / 2 + HardRouteRhythm.Direct;
            halfPitch.Set(IdKey(node["lane"]), Math.Max(halfPitch.Get(IdKey(node["lane"])), pitch / 2));
        }
        var offsets = new JsMap<string, double>();
        foreach (var node in w.Nodes)
        {
            var lane = IdKey(node["lane"]);
            if (lower.Get(lane) is { } ids) offsets.Set(IdKey(node["id"]), ids.Has(IdKey(node["id"])) ? halfPitch.Get(lane) : -halfPitch.Get(lane));
        }
        return offsets;
    }

    sealed record TrackSpace(JsSet<string> Bottom, bool Right, bool Drop, JsMap<string, List<(double Left, double Right)>> Skips);

    // Reserve space inside the frame when another card or handoff blocks
    // the direct approach. Leave unobstructed rows and columns unchanged.
    static TrackSpace RankedTrackSpace(WorkflowDoc w, JsMap<string, JsonObject> nodesById, JsMap<string, int> laneOrder, double lastCol)
    {
        int? Row(JsonObject node) => RowOf(laneOrder, node);
        var last = w.Nodes.Where(node => Col(node) == lastCol).ToList();
        var occupied = new JsSet<JsonObject>();
        var bypassed = new JsSet<string>();
        var bottom = new JsSet<string>();
        JsSet<JsonObject> fromLeft = [], fromRight = [];
        var skips = new JsMap<string, List<(double Left, double Right)>>();
        bool right = false, drop = false;
        foreach (var edge in w.Edges)
        {
            if (nodesById.Get(IdKey(edge["from"])) is not { } from || nodesById.Get(IdKey(edge["to"])) is not { } to || StrictEquals(from["lane"], to["lane"])) continue;
            var (a, b) = (Row(from), Row(to));
            if (a > b) occupied.Add(from);
            else if (Col(from) == Col(to)) occupied.Add(to);
            // A diagonal descent can need the same track as a climb to the
            // last column. An aligned drop can still turn on the left.
            if (Col(to) == lastCol && (a > b + 1 || (Col(from) < lastCol && b > a + 1))
                && last.Any(node => Row(node) > Math.Min(a!.Value, b!.Value) && Row(node) < Math.Max(a.Value, b.Value))) right = true;
            if (Col(from) == lastCol && Col(to) == lastCol && b > a + 1)
            {
                foreach (var node in last)
                    if (Row(node) > a && Row(node) < b) bypassed.Add(IdKey(node["id"]));
            }
        }
        foreach (var edge in w.Edges)
        {
            if (nodesById.Get(IdKey(edge["from"])) is not { } from || nodesById.Get(IdKey(edge["to"])) is not { } to) continue;
            // An arrival from the left can seal a drop's approach across lanes too.
            if (bypassed.Has(IdKey(to["id"])) && Col(from) < Col(to)) drop = true;
            if (!StrictEquals(from["lane"], to["lane"])) continue;
            if (Math.Abs(Col(from) - Col(to)) < 2) continue;
            // Two skips into the same face cannot share the upper arch.
            var arrivals = Col(from) < Col(to) ? fromLeft : fromRight;
            if (arrivals.Has(to)) bottom.Add(IdKey(to["lane"]));
            arrivals.Add(to);
            // A rise or a straight drop in the middle of a skip blocks the upper arch.
            foreach (var node in occupied)
                if (StrictEquals(node["lane"], from["lane"]) && (Col(node) - Col(from)) * (Col(node) - Col(to)) < 0) bottom.Add(IdKey(node["lane"]));
            var lane = IdKey(from["lane"]);
            if (!skips.Has(lane)) skips.Set(lane, []);
            skips.Get(lane)!.Add((Math.Min(Col(from), Col(to)), Math.Max(Col(from), Col(to))));
        }
        // Nested or disjoint arches can pass above the cards. Interleaved
        // endpoints (a < c < b < d) need a second track below the row.
        foreach (var (lane, spans) in skips.Entries)
        {
            if (bottom.Has(lane) || spans.Count < 2) continue;
            var ends = new Stack<double>();
            Js.Sort(spans, (a, b) => Js.Or(a.Left - b.Left, b.Right - a.Right));
            foreach (var (spanLeft, spanRight) in spans)
            {
                while (ends.Count > 0 && ends.Peek() <= spanLeft) ends.Pop();
                if (ends.Count > 0 && spanRight > ends.Peek())
                {
                    bottom.Add(lane);
                    break;
                }
                ends.Push(spanRight);
            }
        }
        return new(bottom, right, drop, skips);
    }

    static double TrackPitch(IEnumerable<JsonObject?> edges)
    {
        var pitch = HardRouteRhythm.Direct;
        foreach (var edge in edges)
            if (edge!["label"].Truthy()) pitch = Math.Max(pitch, WrappedLines.EdgeCaptionBox(edge, new(0, 0)).Rect.Height + LaneLabelGap);
        return pitch;
    }

    // A logical rank can straddle a fold. Keep its first center for the
    // column report and record the displacement of each subsequent card.
    internal static void ShiftLaneRanks(ReadableLayout layout, IEnumerable<(List<JsonObject> Cards, double Shift)> bands)
    {
        var centers = new JsMap<double, double>();
        layout.SpineOffsets = new();
        foreach (var (cards, shift) in bands)
        {
            foreach (var card in cards)
            {
                var col = Col(card);
                var x = ColAt(layout.ColXs, col) + shift;
                if (!centers.Has(col)) centers.Set(col, x);
                if (x != centers.Get(col)) layout.SpineOffsets.Set(IdKey(card["id"]), x - centers.Get(col));
            }
        }
        layout.ColXs = [.. layout.ColXs.Select((x, rank) => centers.Has(rank) ? centers.Get(rank) : x)];
    }

    // Preserve the measured gaps within each run. Only turn when the next
    // lane would overflow, then carry that shift through later handoffs.
    static void FoldLaneRuns(WorkflowDoc w, ReadableLayout layout, JsMap<string, int> laneOrder, JsMap<string, JsonObject> nodesById,
        Func<JsonObject, double> sideExtent, double rightInset)
    {
        var (colXs, laneX) = (layout.ColXs, layout.LaneX);
        var canvasLimit = WorkflowCards.SublabelCanvasLimit;
        var overflow = layout.DefaultViewBoxWidth - canvasLimit;
        if (overflow <= 0 || layout.LaneLabelWidth > canvasLimit - laneX - LaneRightMargin) return;
        var count = w.Lanes.Count;
        var cards = Enumerable.Range(0, count).Select(_ => new List<JsonObject>()).ToList();
        var room = Enumerable.Repeat(double.PositiveInfinity, count).ToArray();
        var right = new double[count];
        // Only a sequence of descending runs can reuse the space this way.
        // A return visit would put a later step before an earlier one.
        int lastRow = -1, runs = 0;
        foreach (var id in w.MainPath.AsArrayOrEmpty())
        {
            var entry = nodesById.Get(IdKey(id));
            if (RowOf(laneOrder, entry) is not { } row || row < lastRow) return;
            if (row == lastRow) continue;
            lastRow = row;
            runs++;
            if (runs == 1) continue;
            var heading = laneX + 14 + LaneHeaderWidth(w.Lanes[row], row);
            room[row] = ColAt(colXs, Col(entry!)) - heading - HardRouteRhythm.Endpoint;
        }
        if (runs < 3) return;
        foreach (var node in w.Nodes)
        {
            if (RowOf(laneOrder, node) is not { } row) continue;
            var x = ColAt(colXs, Col(node));
            cards[row].Add(node);
            room[row] = Math.Min(room[row], x - sideExtent(node) - laneX - AutomaticLaneInset);
            right[row] = Math.Max(right[row], x + sideExtent(node) + rightInset + LaneRightMargin);
        }
        double shift = 0;
        var bands = new List<(List<JsonObject>, double)>();
        for (var row = 0; row < count; row++)
        {
            if (right[row] - shift > canvasLimit) shift = Math.Min(overflow, Math.Floor(room[row]));
            if (shift < 0 || shift > room[row] || right[row] - shift > canvasLimit) return;
            bands.Add((cards[row], -shift));
        }
        ShiftLaneRanks(layout, bands);
        layout.LaneW -= overflow;
        layout.DefaultViewBoxWidth -= overflow;
    }

    // `{ from, to, minimum, contributors }`; from/to stay doubles because feedback keys and node cols are filtered after the fact.
    sealed record RankConstraint(double From, double To, double Minimum, IReadOnlyList<string> Contributors);

    // `layoutFeedback = {}`: null is the default.
    public static ReadableLayout CreateReadableLayout(WorkflowDoc w, WorkflowFeedback? layoutFeedback, WorkflowWidths widths)
    {
        const double columnStart = 94;
        const int maxLayoutIterations = 3;
        var feedback = layoutFeedback ?? WorkflowFeedback.None;
        var nodes = w.Nodes;
        var hasPhases = w.Phases is { Count: > 0 };
        var hasGroups = w.Groups is { Count: > 0 };
        var hasViewBox = w.Meta["viewBox"].Truthy();
        var semantic = w.Auto;
        var craft = UsesWorkflowCraft(w);
        var automatic = semantic && (feedback.RankPitch is not null || feedback.Wrap is not (null or 0) || feedback.Grid is not null);
        var columnCount = semantic ? (int)Js.MaxOf(nodes.Select(node => Col(node) + 1), 1) : 6;
        var pack = automatic && feedback.RankPitch == 0;
        // Keep distinct phase headings separated even when handoffs can align.
        var pitch = pack && hasPhases ? 64 : feedback.RankPitch ?? BaselinePitch;
        var laneInset = craft || (automatic && !feedback.TightMargins) ? AutomaticLaneInset : MinimumLaneInset;
        var channelDetourBudgetPx = craft || !feedback.CompactLabels ? 4 * HardRouteRhythm.Direct : semantic ? HardRouteRhythm.Direct : HardRouteRhythm.Interior;
        var constraints = new List<RankConstraint>();
        var feedbackConstraints = new List<RankConstraint>();
        var channelLabelEdgeKeys = new JsSet<string>();
        var widthContributors = new JsSet<string>();
        var heightContributors = new JsSet<string>();
        var nodesById = ById(nodes);
        JsonObject? NodeOf(JsonNode? id) => nodesById.Get(IdKey(id));
        double W(JsonObject node) => AuthoredNodeWidth(node, widths);
        double H(JsonObject node) => AuthoredNodeHeight(node, craft);
        string Nwc(JsonObject node) => NodeWidthContributor(node, widths);
        double LabelWidth(JsonObject edge) => WorkflowLabelWidth(edge.Str("label"), edge, craft: craft);
        var chain = SingleColumnChain(w, nodesById);
        var nodeOffsets = SingleColumnOffsets(chain, craft);
        var stackExits = chain?.Exits ?? [];
        var canPackFirstColumn = nodeOffsets is not null && stackExits.Count == 0 && nodes[0].Num("col") == 0
            && !hasPhases
            && (w.Groups ?? []).All(group => group.Num("fromCol") == 0 && group.Num("toCol") == 0)
            && !w.Edges.Any(edge =>
            {
                if (!edge["label"].Truthy()) return false;
                var centerDistance = nodeOffsets.Get(IdKey(edge["to"])) - nodeOffsets.Get(IdKey(edge["from"]));
                var combinedHalfHeights = (H(NodeOf(edge["from"])!) + H(NodeOf(edge["to"])!)) / 2;
                // Keep the established width when a short authored gap needs space for
                // a detour and its label outside the stack.
                return centerDistance - combinedHalfHeights + 0.0001 < HardRouteRhythm.Direct;
            });
        var keepsAbsoluteGeometry = WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(w);
        double nodeClearance = keepsAbsoluteGeometry ? 8 : 32;
        var laneOrder = LaneOrder(w);
        int? Row(JsonObject? node) => RowOf(laneOrder, node);
        var rowOffsets = automatic && chain is null && feedback.Grid is null && feedback.Wrap is null or 0
            && !hasGroups && !hasPhases && !keepsAbsoluteGeometry ? BypassRowOffsets(w, nodesById, laneOrder) : null;
        var tracks = feedback.CardGrid && !keepsAbsoluteGeometry && nodeOffsets is null && rowOffsets is null
            ? RankedTrackSpace(w, nodesById, laneOrder, columnCount - 1) : null;

        var joinProbe = feedback.JoinProbe;
        var (sharedDrops, rising, recoveryJoins, bottomBypass, topBypass, finalJoin, branchTracks) = (joinProbe?.SharedDrops, joinProbe?.Rising,
            joinProbe?.RecoveryJoins, joinProbe?.BottomBypass, joinProbe?.TopBypass, joinProbe?.FinalJoin, joinProbe?.BranchTracks);
        // Packed ranks can overlap across lanes. Reserve enough of the join's
        // bottom face beyond the intervening cards for every incoming arrow.
        if (finalJoin is not null)
        {
            var join = nodesById.Get(finalJoin.Id)!;
            var count = recoveryJoins!.Get(finalJoin.Id)!.Count;
            var span = count * RecoveryPortSpacing(W(join), count, feedback.Compact);
            foreach (var id in finalJoin.Blockers)
            {
                var card = nodesById.Get(id)!;
                constraints.Add(new(Col(card), Col(join), (W(card) - W(join)) / 2 + span + HardRouteRhythm.Interior, [Nwc(card), Nwc(join)]));
            }
        }
        var extraTrack = rising?.Entry is not null ? HardRouteRhythm.Direct : 0;
        if (rising is not null)
        {
            // Only a shaft runs beside the first main-path card. Its center
            // column needs clearance from the card even on a compact grid.
            var risingNode = nodesById.Get(rising.From);
            var entry = NodeOf(w.MainPath![0]);
            if (risingNode is not null && entry is not null && Col(risingNode) < Col(entry))
                constraints.Add(new(Col(risingNode), Col(entry), W(entry) / 2 + HardRouteRhythm.Direct + extraTrack, [Nwc(entry)]));
        }
        foreach (var drop in sharedDrops?.Values ?? [])
        {
            var last = nodesById.Get(drop.Sources[^1])!;
            // A rising branch and the drop around the next main-path step use
            // the same gutter. Leave room for the branch's centered caption.
            foreach (var id in drop.Branches)
            {
                var branch = nodesById.Get(id)!;
                if (Col(branch) + 1 != Col(last)) continue;
                var edge = w.Edges.First(e => IdKey(e["from"]) == id && StrictEquals(e["to"], last["id"]));
                var gap = WorkflowLabelWidth(edge.Str("label"), edge) + 2 * (HardRouteRhythm.Interior + LaneLabelGap);
                constraints.Add(new(Col(branch), Col(last), W(branch) / 2 + gap + W(last) / 2, [$"edge {WorkflowEdgeName(edge)} return clearance"]));
            }
        }

        for (var col = 0; col < columnCount - 1; col++) constraints.Add(new(col, col + 1, pitch, []));
        if (craft)
        {
            var colHalf = new JsMap<double, double>();
            foreach (var node in nodes)
                if (IsInteger(node.Num("col"))) colHalf.Set(Col(node), Math.Max(colHalf.Get(Col(node)), W(node) / 2));
            for (var col = 0; col < columnCount - 1; col++)
            {
                if (colHalf.Has(col) && colHalf.Has(col + 1))
                    constraints.Add(new(col, col + 1, colHalf.Get(col) + 24 + colHalf.Get(col + 1), [$"rank {col}→{col + 1} craft column separation"]));
            }
        }
        // Object.entries(...).sort(): the default sort compares String([key, value]).
        var rankGapEntries = (feedback.RankGapMinimums?.Entries ?? []).ToList();
        Js.Sort(rankGapEntries, (a, b) => string.CompareOrdinal($"{a.Key},{Js.Num(a.Value)}", $"{b.Key},{Js.Num(b.Value)}"));
        foreach (var (key, minimum) in rankGapEntries)
        {
            var parts = key.Split(':');   // `key.split(':').map(Number)`
            var (from, to) = (Js.ToNumber(parts[0]), Js.ToNumber(parts[1]));
            constraints.Add(new(from, to, minimum, feedback.RankGapContributors?.Get(key) ?? [$"rank {Js.Num(from)}→{Js.Num(to)} route clearance"]));
        }

        for (var leftIndex = 0; leftIndex < nodes.Count; leftIndex++)
        {
            for (var rightIndex = leftIndex + 1; rightIndex < nodes.Count; rightIndex++)
            {
                var leftNode = nodes[leftIndex];
                var rightNode = nodes[rightIndex];
                if (!StrictEquals(leftNode["lane"], rightNode["lane"]) || StrictEquals(leftNode["col"], rightNode["col"])) continue;
                if (!VerticalIntervalsOverlap(leftNode, rightNode, 8)) continue;
                var fromNode = Col(leftNode) < Col(rightNode) ? leftNode : rightNode;
                var toNode = ReferenceEquals(fromNode, leftNode) ? rightNode : leftNode;
                // Unpinned drafts reserve a route corridor; absolute assertions keep
                // their existing rank plan, including migration planning projections.
                constraints.Add(new(Col(fromNode), Col(toNode), W(fromNode) / 2 + nodeClearance + W(toNode) / 2, [
                    $"rank {Tpl(fromNode, "col")}→{Tpl(toNode, "col")} node width clearance",
                    Nwc(fromNode),
                    Nwc(toNode),
                ]));
            }
        }

        foreach (var edge in w.Edges)
        {
            var fromNode = NodeOf(edge["from"]);
            var toNode = NodeOf(edge["to"]);
            if (fromNode is null || toNode is null || StrictEquals(fromNode["col"], toNode["col"])) continue;
            var (fromId, toId) = (IdKey(edge["from"]), IdKey(edge["to"]));
            var sameLane = StrictEquals(fromNode["lane"], toNode["lane"]);
            var inset = feedback.Compact ? LaneLabelGap : InlineLabelInset;
            // At zero pitch a new rank alone cannot keep a downward
            // continuation off the bottom ports of the returning branches.
            if (pack && recoveryJoins?.Get(fromId) is { } returns && Col(fromNode) < Col(toNode) && !sameLane)
            {
                var spacing = RecoveryPortSpacing(W(fromNode), returns.Count, feedback.Compact);
                constraints.Add(new(Col(fromNode), Col(toNode), (W(toNode) - W(fromNode)) / 2 + returns.Count * spacing + HardRouteRhythm.Endpoint,
                    [$"edge {WorkflowEdgeName(edge)} return clearance"]));
            }
            // Nested returns need room for the innermost caption and turn
            // even when the join is in the immediately preceding lane.
            var recoveryReturn = recoveryJoins?.Get(toId)?.Contains(fromId) == true;
            var topTurn = topBypass is not null && topBypass.Turns.Get(toId) == fromId;
            var recoveryExit = sharedDrops?.Has(fromId) == true && Col(fromNode) < Col(toNode);
            if (!sameLane && !recoveryReturn && !topTurn && !recoveryExit
                && !(feedback.CardProbe is { Used: true } && Math.Abs(Col(fromNode) - Col(toNode)) == 1)) continue;
            var route = RouteOrAuto(edge);
            if (edge["via"].Truthy() || edge.ContainsKey("channelX") || edge.ContainsKey("channelY") || (route != "auto" && route != "straight")) continue;
            if (NumberOr0(fromNode["yOffset"]) != NumberOr0(toNode["yOffset"])) continue;
            var earlier = Col(fromNode) < Col(toNode) ? fromNode : toNode;
            var later = ReferenceEquals(earlier, fromNode) ? toNode : fromNode;
            var labeled = edge["label"].Truthy();
            var placeable = labeled && !edge["labelAt"].Truthy();
            // Wider cards can close the column gap for an arrival from another
            // lane. Leave a full turn on either side of the vertical segment.
            if (!sameLane)
            {
                // A shared recovery exits beside its incoming arrow. Its inset
                // departure already supplies the padding for a vertical caption.
                var gap = (recoveryReturn || recoveryExit) && labeled ? Math.Max(nodeClearance, LabelWidth(edge) + (recoveryExit ? 0 : 2 * inset)) : nodeClearance;
                if (craft && placeable && Col(later) - Col(earlier) == 1) gap = Math.Max(gap, LabelWidth(edge) + 30);
                constraints.Add(new(Col(earlier), Col(later), W(earlier) / 2 + gap + W(later) / 2, [Nwc(earlier), Nwc(later)]));
                continue;
            }
            // The measured mask includes the rounded pill's padding. Leave stems
            // beside it for the departure dot and the incoming chevron.
            var craftStems = Math.Max(26, Math.Ceiling(9 * (edge.Str("variant") == "emphasis" ? CraftEmphasisStroke : WorkflowEdgeStrokeWidth(edge))) + 12);
            var labeledDirectClearance = placeable ? Math.Max(28, LabelWidth(edge) + (craft ? craftStems : automatic ? 2 * inset : 8)) : 28;
            if (joinProbe?.ForkRows?.Get(fromId) is { } fork && fork.Join == toId)
            {
                var side = nodesById.Get(fork.Side)!;
                // Split the shortcut span evenly. Each lower elbow needs a visible
                // stem between the side card and the vertical through the endpoint.
                var minimum = Math.Max(W(side) / 2 + HardRouteRhythm.Direct, (W(earlier) / 2 + labeledDirectClearance + W(later) / 2) / 2);
                constraints.Add(new(Col(earlier), Col(side), minimum, []));
                constraints.Add(new(Col(side), Col(later), minimum, []));
            }
            var directLabelExpansionCost = Math.Max(0, labeledDirectClearance - 28);
            var canUseAutomaticLabelChannel = placeable && route == "auto" && !edge["fromSide"].Truthy() && !edge["toSide"].Truthy();
            // A shortcut already uses the arch over its intermediate steps.
            // Lifting the inner labels onto that arch would double back over it.
            var preferLabelChannel = canUseAutomaticLabelChannel && directLabelExpansionCost > channelDetourBudgetPx
                && !(feedback.CompactLabels && tracks?.Skips.Get(IdKey(earlier["lane"]))?.Any(skip =>
                    skip.Left <= Col(earlier) && Col(later) <= skip.Right && (skip.Left < Col(earlier) || Col(later) < skip.Right)) == true);
            if (preferLabelChannel) channelLabelEdgeKeys.Add(StableValueKey(edge));
            var rank = $"rank {Tpl(earlier, "col")}→{Tpl(later, "col")}";
            constraints.Add(new(Col(earlier), Col(later), W(earlier) / 2 + 28 + W(later) / 2, [
                $"{rank} direct clearance",
                $"{rank} node width clearance",
                Nwc(earlier),
                Nwc(later),
            ]));
            if (!preferLabelChannel && labeledDirectClearance > 28)
            {
                var labelConstraintMinimum = W(earlier) / 2 + labeledDirectClearance + W(later) / 2;
                feedbackConstraints.Add(new(Col(earlier), Col(later), labelConstraintMinimum, [
                    $"{rank} direct clearance",
                    $"edge {WorkflowEdgeName(edge)} label mask",
                    Nwc(earlier),
                    Nwc(later),
                ]));
            }
        }

        // Phases and groups reserve their label span: (label width allowance, label padding).
        void SpanConstraints(List<JsonObject>? spans, string kind, double padding, double allowance)
        {
            foreach (var span in spans ?? [])
            {
                var fromCol = span.Num("fromCol");
                var toCol = span.Num("toCol");
                if (!IsInteger(fromCol) || !IsInteger(toCol) || fromCol < 0 || fromCol > toCol || toCol >= columnCount) continue;
                var minimumWidth = Utils.TextUnits(span.Str("label")) * 5.6 + padding;
                string[] contributors = [$"{kind} {TplOr(span, "id", "label")} label span"];
                if (fromCol == toCol)
                {
                    if (toCol < columnCount - 1)
                        constraints.Add(new(toCol!.Value, toCol.Value + 1, BaselinePitch + Math.Max(0, minimumWidth - allowance), contributors));
                    continue;
                }
                constraints.Add(new(fromCol!.Value, toCol!.Value, Math.Max(0, minimumWidth - allowance), contributors));
            }
        }
        SpanConstraints(w.Phases, "phase", 8, 92);
        SpanConstraints(w.Groups, "group", 20, GroupNaturalSpan);

        var activeConstraints = new List<RankConstraint>(constraints);
        double[] colXs = [];
        JsSet<string>[] colProvenance = [];
        for (var iteration = 0; iteration < maxLayoutIterations; iteration++)
        {
            colXs = [.. Enumerable.Range(0, columnCount).Select(col => columnStart + col * pitch)];
            colProvenance = [.. Enumerable.Range(0, columnCount).Select(_ => new JsSet<string>())];
            var orderedConstraints = activeConstraints.Where(c => IsInteger(c.From) && IsInteger(c.To)
                && c.From >= 0 && c.From < c.To && c.To < columnCount && double.IsFinite(c.Minimum)).ToList();
            Js.Sort(orderedConstraints, (a, b) => Js.Or(a.To - b.To, Js.Or(a.From - b.From, a.Minimum - b.Minimum)));
            for (var to = 1; to < columnCount; to++)
            {
                foreach (var constraint in orderedConstraints)
                {
                    if (constraint.To != to) continue;
                    var candidate = colXs[(int)constraint.From] + constraint.Minimum;
                    var candidateProvenance = Union(colProvenance[(int)constraint.From], constraint.Contributors);
                    if (candidate > colXs[to] + 0.0001)
                    {
                        colXs[to] = candidate;
                        colProvenance[to] = candidateProvenance;
                    }
                    else if (Math.Abs(candidate - colXs[to]) <= 0.0001 && candidate > columnStart + to * pitch + 0.0001)
                    {
                        foreach (var contributor in candidateProvenance) colProvenance[to].Add(contributor);
                    }
                }
            }
            if (iteration > 0 || feedbackConstraints.Count == 0) break;
            activeConstraints = [.. activeConstraints, .. feedbackConstraints];
        }

        // Count the inset outline only where an exception card sets a side
        // of the lane. Interior outcomes do not consume any extra width.
        var dashedInsets = new JsMap<string, double>();
        if (semantic)
        {
            foreach (var lane in w.Lanes)
                if (lane.Str("variant") == "exception") dashedInsets.Set(IdKey(lane["id"]), WorkflowLaneInset(lane) - laneInset);
        }
        double SideExtent(JsonObject node) => W(node) / 2 + dashedInsets.Get(IdKey(node["lane"]));
        var firstRankNodes = nodes.Where(node => node.Num("col") == 0).ToList();
        var firstExtent = Js.MaxOf(firstRankNodes.Select(SideExtent), 46);
        // Leave room for the horizontal label of an exit around the first column.
        var leftInset = laneInset;
        foreach (var edge in stackExits)
        {
            if (edge["label"].Truthy() && Col(NodeOf(edge["from"])!) == 0 && Col(NodeOf(edge["to"])!) == 0)
                leftInset = Math.Max(leftInset, 8 + Math.Ceiling(WorkflowLabelWidth(edge.Str("label"), edge)));
        }
        void ShiftColumns(double shift)
        {
            for (var col = 0; col < colXs.Length; col++) colXs[col] += shift;
        }
        var leftShift = Math.Max(0, LaneLeftMargin + leftInset + firstExtent - colXs[0]);
        if (Truthy(leftShift))
        {
            ShiftColumns(leftShift);
            foreach (var node in firstRankNodes)
            {
                if (Math.Abs(SideExtent(node) - firstExtent) > 0.0001) continue;
                foreach (var provenance in colProvenance) provenance.Add(Nwc(node));
            }
        }

        double VerticalCenter(JsonObject node) => (nodeOffsets ?? rowOffsets) is { } offsets && offsets.Has(IdKey(node["id"]))
            ? offsets.Get(IdKey(node["id"])) : NumberOr0(node["yOffset"]);
        // The top port of an inward same-column gap faces the other card, not the
        // lane title. Reserve heading clearance only for the remaining top ports.
        // A document with absolute geometry already keeps its historical plan, and
        // its authored points are placed against those column positions, so leave
        // the shift in place there instead of relocating its columns.
        bool SameColumnInwardGap(JsonObject edge) => !keepsAbsoluteGeometry && !feedback.KeepLaneTitleShift
            && EdgeIsSameColumnInwardGap(edge, nodesById, VerticalCenter);
        var unpinnedTopEndpointIds = new JsSet<string>();
        foreach (var edge in w.Edges)
        {
            var preservesHorizontalPins = edge["via"] is JsonArray || edge.ContainsKey("channelX");
            if (preservesHorizontalPins || SameColumnInwardGap(edge)) continue;
            if (edge.Str("fromSide") == "top") unpinnedTopEndpointIds.Add(IdKey(edge["from"]));
            if (edge.Str("toSide") == "top") unpinnedTopEndpointIds.Add(IdKey(edge["to"]));
        }
        // The outer return and an entry need separate tracks beyond the lane title.
        var returnFan = feedback.ReturnFan;
        double laneHeaderShift = returnFan is not null && Col(returnFan.Source) == 0 ? HardRouteRhythm.Interior + HardRouteRhythm.Endpoint : 0;
        var laneHeaderShiftContributors = new JsSet<string>();
        void ClearLaneHeader(int? lanePosition, double routeX, double gap)
        {
            if (lanePosition is not { } position || position >= w.Lanes.Count) return;
            var lane = w.Lanes[position];
            var laneHeaderRight = LaneLeftMargin + 14 + LaneHeaderWidth(lane, position);
            var requiredShift = laneHeaderRight + gap - routeX;
            if (requiredShift > laneHeaderShift + 0.0001)
            {
                laneHeaderShift = requiredShift;
                laneHeaderShiftContributors = [$"lane {Tpl(lane, "id")} label width"];
            }
            else if (requiredShift > 0 && Math.Abs(requiredShift - laneHeaderShift) <= 0.0001)
            {
                laneHeaderShiftContributors.Add($"lane {Tpl(lane, "id")} label width");
            }
        }
        foreach (var nodeId in unpinnedTopEndpointIds)
        {
            var node = nodesById.Get(nodeId);
            var col = node?.Num("col");
            if (node is null || !IsInteger(col) || col < 0 || col >= columnCount) continue;
            ClearLaneHeader(Row(node), colXs[(int)col!.Value], 2);
        }
        // A retry into the first column or a drop past another card in it
        // can turn beside the left face. Keep that shaft clear of headings.
        if (automatic && feedback.CardGrid && !keepsAbsoluteGeometry)
        {
            var routeX = colXs[0] - firstExtent - HardRouteRhythm.Interior;
            foreach (var edge in w.Edges)
            {
                if (NodeOf(edge["from"]) is not { } from || NodeOf(edge["to"]) is not { } to || Col(to) != 0) continue;
                if (Row(from) is not { } a || Row(to) is not { } b) continue;
                var blocked = Col(from) == 0 && b > a + 1 && firstRankNodes.Any(node => a < Row(node) && Row(node) < b);
                var retry = edge.Str("role") == "return" && a > b;
                if (!blocked && !retry) continue;
                for (var i = Math.Min(a, b) + 1; i <= Math.Max(a, b); i++) ClearLaneHeader(i, routeX, HardRouteRhythm.Endpoint);
            }
        }
        if (returnFan?.Side == "left")
        {
            var far = returnFan.Far;
            var first = Row(far)!.Value;
            var column = nodes.Where(node => Col(node) == Col(far) && Row(node) >= first);
            var routeX = ColAt(colXs, Col(far)) - Js.MaxOf(column.Select(node => W(node) / 2)) - HardRouteRhythm.Interior;
            for (var i = first + 1; i < w.Lanes.Count; i++) ClearLaneHeader(i, routeX, HardRouteRhythm.Endpoint);
            laneHeaderShift = Math.Ceiling(laneHeaderShift);
        }
        foreach (var id in joinProbe?.Returns?.Keys ?? [])
        {
            var node = nodesById.Get(id)!;
            ClearLaneHeader(Row(node), ColAt(colXs, Col(node)), HardRouteRhythm.Endpoint);
        }
        foreach (var (id, drop) in sharedDrops?.Entries ?? [])
        {
            if (drop.Local is null) continue;
            ClearLaneHeader(Row(nodesById.Get(id)), ColAt(colXs, Col(nodesById.Get(drop.Sources[0])!)), HardRouteRhythm.Endpoint);
        }
        if (rising is not null)
        {
            var branch = nodesById.Get(rising.From)!;
            for (var i = 0; i <= Row(branch); i++) ClearLaneHeader(i, ColAt(colXs, Col(branch)), HardRouteRhythm.Interior);
        }
        foreach (var lane in feedback.EntryLanes ?? []) ClearLaneHeader(lane, colXs[0], HardRouteRhythm.Endpoint);
        if (pack || (automatic && (feedback.AlignHandoffs || finalJoin is not null || branchTracks is not null)))
        {
            // Collapsing unused inter-rank space can put an entire handoff on
            // the first column. Its vertical shaft must pass the lower heading.
            foreach (var edge in w.Edges)
            {
                if (NodeOf(edge["from"]) is not { } from || NodeOf(edge["to"]) is not { } to || StrictEquals(from["lane"], to["lane"])
                    || ColAt(colXs, Col(from)) != ColAt(colXs, Col(to)) || Row(from) is not { } a || Row(to) is not { } b) continue;
                ClearLaneHeader(Math.Max(a, b), ColAt(colXs, Col(from)), HardRouteRhythm.Endpoint);
            }
        }
        if (feedback.EntryLanes is not null) laneHeaderShift = Math.Ceiling(laneHeaderShift);
        if (laneHeaderShift > 0)
        {
            ShiftColumns(laneHeaderShift);
            foreach (var provenance in colProvenance)
                foreach (var contributor in laneHeaderShiftContributors) provenance.Add(contributor);
        }

        double measuredContentLeftShift = 0;
        foreach (var edge in w.Edges)
        {
            if (!channelLabelEdgeKeys.Has(StableValueKey(edge))) continue;
            if (NodeOf(edge["from"]) is not { } fromNode || NodeOf(edge["to"]) is not { } toNode) continue;
            var labelCenter = (ColAt(colXs, Col(fromNode)) + ColAt(colXs, Col(toNode))) / 2;
            var labelLeft = labelCenter - WorkflowLabelWidth(edge.Str("label"), edge) / 2;
            measuredContentLeftShift = Math.Max(measuredContentLeftShift, 16 - labelLeft);
        }
        foreach (var phase in w.Phases ?? [])
        {
            var fromCol = phase.Num("fromCol");
            var toCol = phase.Num("toCol");
            if (!IsInteger(fromCol) || !IsInteger(toCol)) continue;
            var width = Math.Max(ColAt(colXs, toCol) - ColAt(colXs, fromCol) + 92, Utils.TextUnits(phase.Str("label")) * 5.6 + 8);
            var left = fromCol == toCol
                ? ColAt(colXs, fromCol) - 46
                : (ColAt(colXs, fromCol) + ColAt(colXs, toCol) - width) / 2;
            measuredContentLeftShift = Math.Max(measuredContentLeftShift, 16 - left);
        }
        foreach (var group in w.Groups ?? [])
        {
            if (!IsInteger(group.Num("fromCol")) || !IsInteger(group.Num("toCol"))) continue;
            var bounds = ReadableGroupBounds(w, group, colXs, widths);
            measuredContentLeftShift = Math.Max(measuredContentLeftShift, LaneLeftMargin + 4 - bounds.X);
        }
        if (measuredContentLeftShift > 0) ShiftColumns(measuredContentLeftShift);

        var foldedPhase = pack ? FoldTerminalPhase(w, colXs, nodeClearance, widths) : null;
        var compactHalfWidth = firstExtent;
        var rightmost = colXs[^1] + 50;
        var rightmostContributors = Union(colProvenance[^1], []);
        foreach (var node in nodes)
        {
            var col = node.Num("col");
            if (!IsInteger(col) || col < 0 || col >= columnCount) continue;
            var nodeRight = colXs[(int)col!.Value] + SideExtent(node);
            var nodeContributors = Union(colProvenance[(int)col.Value], [Nwc(node)]);
            if (nodeRight > rightmost + 0.0001)
            {
                rightmost = nodeRight;
                rightmostContributors = nodeContributors;
            }
            else if (Math.Abs(nodeRight - rightmost) <= 0.0001)
            {
                foreach (var contributor in nodeContributors) rightmostContributors.Add(contributor);
            }
        }
        foreach (var group in w.Groups ?? [])
        {
            var fromCol = group.Num("fromCol");
            var toCol = group.Num("toCol");
            if (!IsInteger(fromCol) || !IsInteger(toCol)) continue;
            var bounds = ReadableGroupBounds(w, group, colXs, widths);
            var groupRight = bounds.X + bounds.Width;
            if (canPackFirstColumn) compactHalfWidth = Math.Max(Math.Max(compactHalfWidth, colXs[0] - bounds.X), groupRight - colXs[0]);
            var groupContributors = Union(colProvenance[(int)fromCol!.Value], [
                .. colProvenance[(int)toCol!.Value],
                $"group {TplOr(group, "id", "label")} label span",
                .. nodes.Where(node => StrictEquals(node["lane"], group["lane"]) && node.Num("col") >= fromCol && node.Num("col") <= toCol).Select(Nwc),
            ]);
            if (groupRight > rightmost + 0.0001)
            {
                rightmost = groupRight;
                rightmostContributors = groupContributors;
            }
            else if (Math.Abs(groupRight - rightmost) <= 0.0001)
            {
                foreach (var contributor in groupContributors) rightmostContributors.Add(contributor);
            }
        }
        double laneLabelWidth = 0;
        JsonObject? widestLane = null;
        for (var index = 0; index < w.Lanes.Count; index++)
        {
            var width = LaneHeaderWidth(w.Lanes[index], index, craft) + (craft ? 20 : 30);
            if (width > laneLabelWidth) (laneLabelWidth, widestLane) = (width, w.Lanes[index]);
        }
        var rightInset = tracks is { Right: true } ? 2 * HardRouteRhythm.Interior : laneInset + (tracks is { Drop: true } ? HardRouteRhythm.Interior : 0);
        var rightmostLaneWidth = Math.Ceiling(rightmost - LaneLeftMargin + rightInset);
        if (canPackFirstColumn)
        {
            foreach (var edge in w.Edges)
                if (edge["label"].Truthy()) compactHalfWidth = Math.Max(compactHalfWidth, WorkflowLabelWidth(edge.Str("label"), edge) / 2);
        }
        // Allow room on both sides for an automatic route around a short stack gap.
        var stackLaneWidth = Math.Ceiling(2 * (compactHalfWidth + 2 * HardRouteRhythm.Interior));
        double? compactLaneWidth = canPackFirstColumn ? Math.Max(stackLaneWidth, Math.Ceiling(laneLabelWidth)) : null;
        var laneW = Math.Max(Math.Max(MinimumReadableLaneWidth, rightmostLaneWidth), Math.Ceiling(laneLabelWidth));
        if (laneW > MinimumReadableLaneWidth)
        {
            if (rightmostLaneWidth == laneW)
            {
                foreach (var contributor in rightmostContributors) widthContributors.Add(contributor);
            }
            if (Math.Ceiling(laneLabelWidth) == laneW && widestLane is not null)
            {
                widthContributors.Add($"lane {TplOr(widestLane, "id", "label")} label width");
            }
        }
        // verticalExtent(laneId): `laneId !== undefined` filters by lane; the shared call passes nothing.
        (double Maximum, JsSet<string> Contributors) VerticalExtent(JsonObject? lane)
        {
            double maximum = 0;
            var contributors = new JsSet<string>();
            foreach (var node in nodes)
            {
                if (lane is not null && lane.ContainsKey("id") && !StrictEquals(node["lane"], lane["id"])) continue;
                var yOffset = VerticalCenter(node);
                var extent = H(node) / 2 + Math.Abs(yOffset);
                var contributor = $"node {Tpl(node, "id")} height {Js.Num(H(node))}px{(yOffset != 0 ? $" with yOffset {Js.Num(yOffset)}px" : "")}";
                if (extent > maximum + 0.0001)
                {
                    maximum = extent;
                    contributors = [contributor];
                }
                else if (Math.Abs(extent - maximum) <= 0.0001)
                {
                    contributors.Add(contributor);
                }
            }
            return (maximum, contributors);
        }
        var sharedVerticalExtent = VerticalExtent(null);
        // A five-lane grid with dedicated recovery columns has the same
        // vertical pressure as a taller stack. Keep a full endpoint on each
        // side and budget the actual arches and return tracks separately.
        var denseLaneCount = tracks is not null && joinProbe?.Drops is { Count: > 0 } ? 5 : 6;
        var dense = automatic && w.Lanes.Count >= denseLaneCount && !hasGroups && !hasPhases && !keepsAbsoluteGeometry;
        var compactLanes = automatic && feedback.Compact && w.Lanes.Count >= 5 && !hasGroups;
        var craftCompact = craft && w.Lanes.Count >= 5;
        double laneTitleH = craft ? (craftCompact ? 28 : 30) : dense ? 22 : compactLanes ? 24 : semantic ? 28 : 30;
        double lanePadding = craft ? (craftCompact ? 14 : 18) : dense ? 2 * HardRouteRhythm.Endpoint : semantic ? 2 * HardRouteRhythm.Interior : 8;
        double HeightFor((double Maximum, JsSet<string>) extent) =>
            laneTitleH + Math.Max(craft ? 76 : dense ? 68 : 74, Math.Ceiling(extent.Maximum * 2 + lanePadding));
        var laneH = HeightFor(sharedVerticalExtent);
        var independentLaneMeasurement = craft || semantic || nodeOffsets is not null || rowOffsets is not null || UsesIndependentLaneMeasurement(w);
        var laneBaseHeights = new List<double>();
        foreach (var lane in w.Lanes)
        {
            if (!independentLaneMeasurement) { laneBaseHeights.Add(laneH); continue; }
            var ownVerticalExtent = VerticalExtent(lane);
            var height = HeightFor(ownVerticalExtent);
            if (height > BaseReadableLaneHeight)
            {
                foreach (var contributor in ownVerticalExtent.Contributors) heightContributors.Add(contributor);
            }
            laneBaseHeights.Add(height);
        }
        if (!independentLaneMeasurement && laneH > BaseReadableLaneHeight)
        {
            foreach (var contributor in sharedVerticalExtent.Contributors) heightContributors.Add(contributor);
        }
        var groupsByLane = new JsMap<string, List<JsonObject>>();
        foreach (var group in w.Groups ?? [])
            groupsByLane.Set(IdKey(group["lane"]), [.. groupsByLane.Get(IdKey(group["lane"])) ?? [], group]);
        // The shorter skip gets the inner track and first choice of port
        // when a retry leaves from the same card.
        List<JsonObject?> topTracks = topBypass is null ? [] : [
            w.Edges.Find(e => IdKey(e["from"]) == topBypass.Entry && IdKey(e["to"]) == topBypass.Side),
            w.Edges.Find(e => IdKey(e["from"]) == topBypass.From && IdKey(e["to"]) == topBypass.To),
        ];
        var topPitch = topBypass is null ? extraTrack : TrackPitch(topTracks);
        // The nearest recovery can turn directly up. Keep a labeled track
        // inside the exception outline for each of the remaining returns.
        var returnPitch = TrackPitch(recoveryJoins is null && bottomBypass is null ? [] : w.Edges.Where(e =>
            recoveryJoins?.Get(IdKey(e["to"]))?.Contains(IdKey(e["from"])) == true
            || (bottomBypass is not null && bottomBypass.From == IdKey(e["from"]) && bottomBypass.To == IdKey(e["to"]))));
        var nestedTracks = Js.MaxOf((recoveryJoins?.Entries ?? []).Select(entry =>
            (double)(entry.Key == bottomBypass?.OuterJoin ? entry.Value.Count : entry.Value.Count - 1)), 0);
        var returnSpace = (nestedTracks + (bottomBypass is null ? 0 : 1)) * returnPitch;
        var groupHeaderHeights = new List<double>();
        var groupFooterHeights = new List<double>();
        for (var laneIndex = 0; laneIndex < w.Lanes.Count; laneIndex++)
        {
            var lane = w.Lanes[laneIndex];
            var laneKey = IdKey(lane["id"]);
            var baseContentH = laneBaseHeights[laneIndex] - laneTitleH;
            var header = laneIndex == 0 ? topPitch : 0;
            if (dense && tracks?.Skips.Has(laneKey) == true) header += HardRouteRhythm.Interior;
            double footer = 0;
            foreach (var group in groupsByLane.Get(laneKey) ?? [])
            {
                var bounds = ReadableGroupBounds(w, group, colXs, widths);
                var labelLeft = bounds.X + 10;
                var labelRight = labelLeft + Utils.TextUnits(group.Str("label")) * 5.6;
                var fromCol = group.Num("fromCol");
                var toCol = group.Num("toCol");
                foreach (var node in nodes)
                {
                    var col = node.Num("col");
                    if (!StrictEquals(node["lane"], group["lane"]) || !IsInteger(col) || col < fromCol || col > toCol || col < 0 || col >= colXs.Length) continue;
                    var halfWidth = W(node) / 2;
                    var nodeLeft = colXs[(int)col!.Value] - halfWidth;
                    var nodeRight = colXs[(int)col.Value] + halfWidth;
                    var overlapsLabel = nodeRight > labelLeft && nodeLeft < labelRight;
                    // The craft height is not used here (upstream calls authoredNodeHeight without it).
                    var topOffset = (baseContentH - AuthoredNodeHeight(node)) / 2 + VerticalCenter(node);
                    double minimumTopOffset = overlapsLabel ? 11 : 9;
                    header = Math.Max(header, Math.Ceiling(minimumTopOffset - topOffset));
                    var bottomMargin = baseContentH - GroupFrameBottomInset - topOffset - AuthoredNodeHeight(node);
                    footer = Math.Max(footer, Math.Ceiling(1 - bottomMargin));
                }
            }
            // The heading already clears the top inset of a dashed frame.
            // Reserve its bottom inset outside the centered card area.
            var inset = semantic ? WorkflowLaneInset(lane) - HardRouteRhythm.Interior : 0;
            var bypass = tracks?.Bottom.Has(laneKey) == true ? returnPitch : 0;
            var returns = laneIndex == w.Lanes.Count - 1 && Truthy(returnSpace) ? returnSpace + (dense ? HardRouteRhythm.Endpoint : 0) : 0;
            groupHeaderHeights.Add(Math.Max(0, header));
            groupFooterHeights.Add(Math.Max(inset + Math.Max(bypass, returns), footer));
        }
        var laneHeights = groupHeaderHeights.Select((header, index) => laneBaseHeights[index] + header + groupFooterHeights[index]).ToList();
        var laneGap = Math.Max(craft ? (craftCompact ? 34 : 36) : automatic ? EdgeLabelHeight + (compactLanes ? 1 : 2) * LaneLabelGap : 20,
            Math.Ceiling(Js.Or(feedback.LaneGapMin, 0)));
        for (var index = 0; index < groupHeaderHeights.Count; index++)
        {
            if (!Truthy(groupHeaderHeights[index])) continue;
            heightContributors.Add($"lane {TplOr(w.Lanes[index], "id", "label")} group label clearance {Js.Num(groupHeaderHeights[index])}px");
        }
        for (var index = 0; index < groupFooterHeights.Count; index++)
        {
            if (!Truthy(groupFooterHeights[index])) continue;
            heightContributors.Add($"lane {TplOr(w.Lanes[index], "id", "label")} group frame containment {Js.Num(groupFooterHeights[index])}px");
        }
        if (laneGap > 20)
        {
            foreach (var contributor in feedback.LaneGapContributors ?? []) heightContributors.Add(contributor);
        }
        var laneX = feedback.BalanceMargins && !keepsAbsoluteGeometry ? LaneRightMargin : LaneLeftMargin;
        if (laneX != LaneLeftMargin) colXs = [.. colXs.Select(x => x - SpareLaneMargin)];

        var layout = new ReadableLayout
        {
            Contract = "readable-v2",
            Craft = craft,
            FoldedPhase = foldedPhase,
            AutomaticSpacing = automatic,
            LaneX = laneX,
            LaneY = craft ? (hasPhases ? 48 : craftCompact ? 14 : 16) : dense ? LaneRightMargin : automatic && !hasPhases ? 24 : 52,
            LaneW = laneW,
            LaneH = laneH,
            LaneHeights = laneHeights,
            LaneGap = laneGap,
            LaneTitleH = laneTitleH,
            GroupHeaderHeights = groupHeaderHeights,
            GroupFooterHeights = groupFooterHeights,
            InsetBottomTracks = automatic && tracks is not null && feedback.Grid is null && feedback.Wrap is null or 0 && !feedback.Channels && !hasViewBox && !hasGroups,
            ReturnPitch = returnPitch,
            TopTracks = topTracks,
            TopPitch = topPitch,
            NodeOffsets = nodeOffsets,
            RowOffsets = rowOffsets,
            StackExits = stackExits,
            ReturnGap = returnFan is null ? 0 : HardRouteRhythm.Direct,
            CompactLaneWidth = compactLaneWidth,
            LaneLabelWidth = laneLabelWidth,
            ColXs = colXs,
            DefaultViewBoxWidth = laneX + laneW + LaneRightMargin + (foldedPhase is null ? 0 : OuterTrackInset + HardRouteRhythm.Interior),
            ChannelLabelEdgeKeys = channelLabelEdgeKeys,
            WidthContributors = SortedStable(widthContributors),
            HeightContributors = SortedStable(heightContributors),
        };
        if (feedback.FoldAtHandoffs && !keepsAbsoluteGeometry && nodeOffsets is null && rowOffsets is null)
            FoldLaneRuns(w, layout, laneOrder, nodesById, SideExtent, rightInset);
        if (branchTracks is not null)
        {
            // Keep the planned vertical handoffs aligned when stepping ranks.
            // Stagger only the lower worker so its input clears the upper card.
            var offsets = layout.SpineOffsets ??= new();
            foreach (var (id, track) in branchTracks.Entries)
                if (track.Below is { } below) offsets.Set(below, offsets.Get(id) + W(nodesById.Get(id)!) / 2 + HardRouteRhythm.Interior);
        }
        return layout;
    }

    public static double RecoveryPortSpacing(double nodeWidth, int count, bool compact) => compact ? HardRouteRhythm.Interior
        : Math.Min(HardRouteRhythm.Interior + HardRouteRhythm.Endpoint, nodeWidth / (count + 1));

    // `new Set([...a, ...b])`
    static JsSet<string> Union(IEnumerable<string> first, IEnumerable<string> second)
    {
        var set = new JsSet<string>();
        foreach (var item in first) set.Add(item);
        foreach (var item in second) set.Add(item);
        return set;
    }

    static List<string> SortedStable(IEnumerable<string> items)
    {
        var list = items.ToList();
        Js.Sort(list, StableCompare);
        return list;
    }

    // `edge.route || 'auto'`
    static string RouteOrAuto(JsonObject edge) => edge["route"].Truthy() ? Js.PrimitiveString(edge["route"]) : "auto";
}
