using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-rescue.mjs: every card on one rail, every relationship on a track beside it.
internal static class WorkflowRescue
{
    sealed class Face(int sign)
    {
        public int Sign { get; } = sign;
        public Stack<int> Free { get; } = new();
        public JsSet<ChannelTrack> Active { get; } = [];
        public ChannelTrack? Last { get; set; }
        public int Count { get; set; }
        public double Width { get; set; }
    }

    // One sweep over the canonical lane/rank order. Retire a track only
    // after both ports have been placed, including for loops and parallel
    // edges. There is no route search, backtracking or shared solver state.
    static (JsMap<JsonObject, ChannelTrack> Channels, double[] Extents) RouteTracks(List<JsonObject> nodes, List<JsonObject> edges)
    {
        var opened = nodes.Select(_ => new List<ChannelTrack>()).ToList();
        var closed = nodes.Select(_ => new List<ChannelTrack>()).ToList();
        var up = nodes.Select(_ => new List<(ChannelTrack Track, int Row, bool Start)>()).ToList();
        var down = nodes.Select(_ => new List<(ChannelTrack Track, int Row, bool Start)>()).ToList();
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        for (var i = 0; i < nodes.Count; i++) rank[IdKey(nodes[i]["id"])] = i;
        var channels = new JsMap<JsonObject, ChannelTrack>();
        foreach (var edge in edges)
        {
            int a = rank[IdKey(edge["from"])], b = rank[IdKey(edge["to"])];
            int lo = Math.Min(a, b), hi = Math.Max(a, b);
            var track = new ChannelTrack(edge, LaneChannels.ChannelStation(edge, 16)) { Hi = hi };
            channels.Set(edge, track);
            opened[lo].Add(track);
            closed[hi].Add(track);
            // Endpoint buckets give ports in remote rank order without sorting.
            down[hi].Add((track, lo, a <= b));
            up[lo].Add((track, hi, a > b));
        }
        Face[] faces = [new(-1), new(1)];
        var slots = new Dictionary<ChannelTrack, int>();   // lookup only
        for (var row = 0; row < nodes.Count; row++)
        {
            foreach (var track in opened[row])
            {
                // An interval ending inside the new one would interleave. Prefer
                // the other face, then the less congested side.
                int Cost(Face f) => (f.Last is { } last && last.Hi < track.Hi && f.Active.Has(last) ? edges.Count : 0) + f.Active.Count;
                var face = Cost(faces[0]) <= Cost(faces[1]) ? faces[0] : faces[1];
                face.Active.Add(track);
                face.Last = track;
                face.Width = Math.Max(face.Width, track.Width);
                slots[track] = face.Free.TryPop(out var slot) ? slot : face.Count++;
                track.Sign = face.Sign;
            }
            foreach (var track in closed[row])
            {
                var face = faces[track.Sign > 0 ? 1 : 0];
                face.Free.Push(slots[track]);
                face.Active.Delete(track);
            }
        }
        var ports = nodes.Select(_ => new List<(ChannelTrack Track, bool Start)>[] { [], [] }).ToList();
        foreach (var direction in new[] { up, down })
        {
            for (var i = nodes.Count - 1; i >= 0; i--)
                foreach (var (track, row, start) in direction[i]) ports[row][track.Sign > 0 ? 1 : 0].Add((track, start));
        }
        for (var i = 0; i < nodes.Count; i++)
        {
            foreach (var side in ports[i])
            {
                static double Pitch((ChannelTrack Track, bool Start) p) => p.Start ? p.Track.Height + 18 : 26;
                var total = side.Aggregate(0.0, (sum, p) => sum + Pitch(p));
                nodes[i]["height"] = Math.Max(nodes[i].Num("height")!.Value, total + 20);
                var y = -total / 2;
                foreach (var p in side)
                {
                    var at = y + Pitch(p) / 2;
                    if (p.Start) p.Track.Start = at; else p.Track.End = at;
                    y += Pitch(p);
                }
            }
        }
        // Earlier intervals run farther out, so nested returns need not cross.
        foreach (var track in channels.Values)
        {
            var face = faces[track.Sign > 0 ? 1 : 0];
            track.Distance = face.Width + 40 + (face.Count - slots[track] - 1) * 10;
        }
        return (channels, [.. faces.Select(f => f.Count > 0 ? f.Width + 56 + f.Count * 10 : 24)]);
    }

    // The rail folds the time axis, not actor ownership. Keep a phase key
    // above the lanes and repeat the phase at each run of its member cards.
    // The nodes are measured cards; a card grows when its side needs more ports.
    public static ReadableLayout RescueLayout(WorkflowDoc w)
    {
        var (lanes, nodes, mainPath) = (w.Lanes, w.Nodes, w.MainPath.AsArrayOrEmpty().Select(IdKey).ToList());
        var (channels, extents) = RouteTracks(nodes, w.Edges);
        extents[0] = LaneChannels.LeftChannelExtent(w, channels, extents[0]);
        var columns = w.Auto ? (int)Js.MaxOf(nodes.Select(n => Col(n) + 1), 1) : 6;
        var (phaseSpans, phaseFor, keyWidth) = LaneChannels.PhaseKey(w.Phases ?? [], columns, 16);
        var phaseStarts = new JsMap<string, JsonObject>();
        var spare = WorkflowCards.SublabelCanvasLimit - 32 - extents[0] - extents[1];
        var cardWidth = nodes[0].Num("width")!.Value;
        var pitch = mainPath.Count > 1 ? Math.Max(0, Math.Min(72, Math.Floor((spare - cardWidth) / (mainPath.Count - 1)))) : 0;
        var run = pitch * Math.Max(0, mainPath.Count - 1);
        var offset = new JsMap<string, double>();
        for (var i = 0; i < mainPath.Count; i++) offset.Set(mainPath[i], i * pitch);
        double Offset(string id) => offset.Has(id) ? offset.Get(id) : run / 2;
        foreach (var (edge, track) in channels.Entries)
        {
            var dx = Offset(IdKey(edge["from"]));
            track.Distance += track.Sign < 0 ? dx : run - dx;
        }
        var laneLabelWidth = LaneChannels.ChannelHeadingReserve(lanes) + 32;
        var laneW = Math.Max(Math.Max(keyWidth, laneLabelWidth), extents[0] + cardWidth + run + extents[1]);
        double left = 16 + extents[0], cx = left + cardWidth / 2;
        var members = new JsMap<string, List<JsonObject>>();
        foreach (var lane in lanes) members.Set(IdKey(lane["id"]), []);
        foreach (var node in nodes) members.Get(IdKey(node["lane"]))?.Add(node);
        var firstAt = new JsMap<string, JsMap<double, JsonObject>>();
        foreach (var (lane, list) in members.Entries)
        {
            var first = new JsMap<double, JsonObject>();
            foreach (var node in list) if (!first.Has(Col(node))) first.Set(Col(node), node);
            firstAt.Set(lane, first);
        }
        var gridCenters = new JsMap<string, Pt>();
        var groupSpans = new JsMap<JsonObject, GroupSpan>();
        var groupStarts = new JsMap<JsonObject, List<JsonObject>>();
        foreach (var group in w.Groups ?? [])
        {
            JsonObject? first = null;
            for (var col = group.Num("fromCol") ?? double.NaN; col <= group.Num("toCol") && first is null; col++) first = firstAt.Get(IdKey(group["lane"]))?.Get(col);
            if (first is null) continue;
            if (!groupStarts.Has(first)) groupStarts.Set(first, []);
            groupStarts.Get(first)!.Add(group);
        }
        var laneHeights = lanes.Select(lane =>
        {
            double top = 50;
            JsonObject? previous = null;
            var bottoms = new JsMap<double, double>();
            var cards = members.Get(IdKey(lane["id"]))!;
            foreach (var node in cards)
            {
                foreach (var group in groupStarts.Get(node) ?? [])
                {
                    top += 24;
                    groupSpans.Set(group, new() { X = left - 10, Width = cardWidth + run + 20, Top = top });
                    top += 16;
                }
                var (id, height) = (IdKey(node["id"]), node.Num("height")!.Value);
                var phase = phaseFor.Get(Col(node));
                if (phase is not null && !ReferenceEquals(phase, previous))
                {
                    phaseStarts.Set(id, phase);
                    top += 26;
                }
                previous = phase;
                gridCenters.Set(id, new(cx + Offset(id), top + height / 2));
                bottoms.Set(Col(node), top + height + 10);
                top += height + 36;
            }
            // Native groups have at most six columns. A group ends at its
            // last member, not at the bottom of the surrounding lane.
            foreach (var group in cards.SelectMany(node => groupStarts.Get(node) ?? []))
            {
                var span = groupSpans.Get(group)!;
                for (var col = group.Num("toCol")!.Value; col >= group.Num("fromCol"); col--)
                {
                    if (!bottoms.Has(col)) continue;
                    span.Height = bottoms.Get(col) - span.Top;
                    break;
                }
            }
            return Math.Max(104, top - 36 + Math.Max(20, WorkflowLaneInset(lane)));
        }).ToList();
        return new()
        {
            Contract = "readable-v2", LaneX = 16, LaneY = 52, LaneGap = 20, LaneTitleH = 30,
            LaneW = laneW, LaneHeights = laneHeights, LaneLabelWidth = laneLabelWidth, DefaultViewBoxWidth = laneW + 32,
            ColXs = [.. Enumerable.Repeat(cx, columns)], NodeW = cardWidth, NodeH = 72,
            Channels = channels, GridCenters = gridCenters, PhaseSpans = phaseSpans, PhaseStarts = phaseStarts, GroupSpans = groupSpans,
        };
    }
}
