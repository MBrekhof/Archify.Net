using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// lane-channels.mjs: routes beside one or two columns of cards. The grids are in LaneGrids.
internal static class LaneChannels
{
    public static ChannelMeasure ChannelStation(JsonObject edge, double units)
    {
        var parts = WrappedLines.StationLines(edge.Str("label") ?? "", units);
        double height = 14 + 11 * Math.Max(0, parts.Count - 1);
        var measured = Math.Ceiling(Js.MaxOf(parts.Select(line => WorkflowLabelWidth(line, edge, wrap: false)), 0)) + 8;
        return new(Math.Max(Math.Max(measured, height * 2), parts.Count > 1 ? 96 : 0), height, parts);
    }

    // Folded and rescue layouts use the original caption allowance to position
    // their rails. Sizing these tracks from the Showcase pill moves automatic cards.
    public static double ChannelHeadingReserve(IReadOnlyList<JsonObject> lanes, int first = 0) =>
        Math.Ceiling(Js.MaxOf(lanes.Select((lane, index) => (double)Utils.TextUnits(LaneHeaderText(lane, index))).Skip(first)) * 5.6) + 20;

    // A vertical rail crosses the heading of each lane it enters. Reserve
    // that space before distributing the spare width over the staircase.
    public static double LeftChannelExtent(WorkflowDoc w, JsMap<JsonObject, ChannelTrack> channels, double extent)
    {
        var nodes = ById(w.Nodes);
        double distance = 0;
        foreach (var (edge, track) in channels.Entries)
        {
            if (track.Sign < 0 && !track.Across && !StrictEquals(nodes.Get(IdKey(edge["from"]))?["lane"], nodes.Get(IdKey(edge["to"]))?["lane"]))
                distance = Math.Max(distance, track.Distance);
        }
        if (!Truthy(distance)) return extent;
        var heading = ChannelHeadingReserve(w.Lanes, 1);
        return Math.Max(extent, distance + 14 + heading + LaneLabelGap);
    }

    // After folding, logical ranks no longer determine horizontal positions.
    // Keep an ordered phase key and label the start of each run in its lane.
    public static (JsMap<JsonObject, PhaseSpan> PhaseSpans, JsMap<double, JsonObject> PhaseFor, double Width) PhaseKey(IEnumerable<JsonObject> phases, int columns, double left)
    {
        var phaseSpans = new JsMap<JsonObject, PhaseSpan>();
        var phaseFor = new JsMap<double, JsonObject>();
        var x = left;
        foreach (var phase in phases)
        {
            var width = Math.Ceiling(WorkflowLabelWidth(phase.Str("label")) * 1.2) + 24;
            phaseSpans.Set(phase, new() { X = x, Width = width, Cx = x + width / 2 });
            x += width;
            for (var col = phase.Num("fromCol") ?? double.NaN; col <= Math.Min(columns - 1, phase.Num("toCol") ?? double.NaN); col++) phaseFor.Set(col, phase);
        }
        return (phaseSpans, phaseFor, x - left);
    }

    // The nodes are measured cards; a card grows when its side needs more ports.
    static T WithBoxes<T>(IEnumerable<JsonObject> nodes, Func<Func<JsonObject, Box>, T> plan)
    {
        var boxes = nodes.Select(node => new Box { Id = IdKey(node["id"]), Source = node, Width = node.Num("width")!.Value, Height = node.Num("height")!.Value }).ToList();
        var byNode = boxes.ToDictionary(box => box.Source);
        var result = plan(node => byNode[node]);
        foreach (var box in boxes) box.Source["height"] = box.Height;
        return result;
    }

    public static ChannelPlan Paired(IReadOnlyList<List<JsonObject>> banks, IReadOnlyList<JsonObject> edges, Func<JsonObject, ChannelMeasure> measure, SharedRail sharedRail) =>
        WithBoxes(banks.SelectMany(bank => bank), box => SideChannels.Paired([.. banks.Select(bank => bank.Select(box).ToList())], edges, measure, sharedRail));

    // Keep lane and rank order, folding ranks down the page. A separate
    // horizontal departure for each label keeps it clear of every return.
    public static void Apply(WorkflowDoc w, ReadableLayout layout, bool paired = false, bool stepped = false)
    {
        var split = (layout.ColXs.Length + 1) / 2;
        ChannelMeasure Measure(JsonObject edge) => ChannelStation(edge, paired ? 16 : 23);
        var plan = paired
            ? Paired([[.. w.Nodes.Where(node => !(Col(node) >= split))], [.. w.Nodes.Where(node => Col(node) >= split)]], w.Edges, Measure, SharedRail.None)
            : WithBoxes(w.Nodes, box => SideChannels.Side([.. w.Nodes.Select(box)], w.Edges, Measure));
        var (channels, extents, cardWidth) = (plan.Channels, plan.Extents, plan.CardWidth);
        extents[0] = LeftChannelExtent(w, channels, extents[0]);
        List<string> spine = stepped ? [.. w.MainPath.AsArrayOrEmpty().Select(IdKey)] : [];
        var available = WorkflowCards.SublabelCanvasLimit - layout.LaneX - 16 - extents[0] - extents[1] - cardWidth;
        var pitch = spine.Count > 1 ? Math.Max(0, Math.Min(72, Math.Floor(available / (spine.Count - 1)))) : 0;
        var run = Math.Max(0, spine.Count - 1) * pitch;
        var offsets = new JsMap<string, double>();
        for (var i = 0; i < spine.Count; i++) offsets.Set(spine[i], i * pitch);
        double Offset(string id) => offsets.Has(id) ? offsets.Get(id) : run / 2;
        // Keep vertical tracks outside the entire staircase, even for a
        // connection departing from the opposite end of the main path.
        foreach (var track in channels.Values) track.Distance += track.Sign < 0 ? Offset(track.From) : run - Offset(track.From);
        var content = extents[0] + cardWidth + run + extents[1];
        var header = Math.Max(0, ChannelHeadingReserve(w.Lanes) - content);
        var center = layout.LaneX + header + extents[0] + cardWidth / 2;
        layout.LaneW = header + content;
        layout.DefaultViewBoxWidth = layout.LaneX + layout.LaneW + 16;
        layout.CompactLaneWidth = null;
        layout.ColXs = [.. layout.ColXs.Select((_, rank) => paired && rank >= split ? center + cardWidth + plan.Gap : center)];
        if (paired)
        {
            layout.LaneW += cardWidth + plan.Gap;
            layout.DefaultViewBoxWidth += cardWidth + plan.Gap;
        }
        layout.GridCenters = new();
        layout.StackExits = [];
        layout.LaneHeights = [.. w.Lanes.Select(lane =>
        {
            var top = layout.LaneTitleH + 20;
            foreach (var node in w.Nodes.Where(node => StrictEquals(node["lane"], lane["id"])))
            {
                var (id, height) = (IdKey(node["id"]), node.Num("height")!.Value);
                layout.GridCenters.Set(id, new(ColAt(layout.ColXs, Col(node)) + Offset(id), top + height / 2));
                top += height + 36;
            }
            return Math.Max(layout.LaneTitleH + 74, top - 36 + Math.Max(20, WorkflowLaneInset(lane)));
        })];
        layout.Channels = channels;
    }

    public static bool UsesNativeGridRoutes(string? mode) => mode is "bands" or "columns" or "phases";

    // The automatic router can use measured cards. Side tracks require
    // equal widths so both ends reach the same vertical channel.
    public static Func<JsonObject, JsonObject>? FoldedCardMeasure(WorkflowFeedback feedback, WorkflowWidths widths)
    {
        if (feedback.Wrap is not (null or 0) || UsesNativeGridRoutes(feedback.Grid)) return node => WorkflowCards.MeasureSemanticCard(node, widths, "all");
        if (!feedback.Rescue && !feedback.Channels && feedback.Grid is null) return null;
        double width = feedback.Rescue ? 240 : feedback.Channels && !feedback.Paired ? 280 : 200;
        return node => WorkflowCards.MeasureChannelCard(node, width, widths);
    }
}
