using System.Text.Json.Nodes;

namespace Archify.Net;

// What a caller measures of one edge's caption. `LabelPitch` and `PortPitch` override the defaults of the port reservation.
public sealed record ChannelMeasure(double Width, double Height, IReadOnlyList<string>? Parts = null, double? LabelPitch = null, double? PortPitch = null,
    bool LabelAtEnd = false);

// The corner a route leaves or enters a card by when its side is full (stacked-routes.mjs fanPorts).
public sealed record ChannelTurn(double Inset, int Dy);

// The top or bottom of a card an outer port of a wrapped layout is folded to (architecture-channels.mjs fitPorts).
public sealed record ChannelCorner(double X, int Direction);

public sealed class ChannelTrack(JsonObject edge, ChannelMeasure measure)
{
    public JsonObject Edge { get; } = edge;
    public double Width { get; } = measure.Width;
    public double Height { get; } = measure.Height;
    public IReadOnlyList<string>? Parts { get; } = measure.Parts;
    public double? LabelPitch { get; } = measure.LabelPitch;
    public double? PortPitch { get; } = measure.PortPitch;
    public bool LabelAtEnd { get; set; } = measure.LabelAtEnd;
    // Positions of both ends in the stack (sideChannels), and their span.
    public int A { get; init; }
    public int B { get; init; }
    public int Lo { get; set; }
    public int Hi { get; set; }
    public int Sign { get; set; }
    public bool Across { get; set; }
    public double Distance { get; set; }
    // Port offsets from the centre of the card at either end.
    public double Start { get; set; }
    public double End { get; set; }
    public ChannelTurn? StartTurn { get; set; }
    public ChannelTurn? EndTurn { get; set; }
    public ChannelCorner? StartCorner { get; set; }
    public ChannelCorner? EndCorner { get; set; }

    public string From => Edge.Str("from")!;
    public string To => Edge.Str("to")!;
}

public sealed class ChannelLabel
{
    public double? Lx { get; set; }
    public double? Ly { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public IReadOnlyList<string>? Parts { get; init; }
}

public sealed class ChannelPath
{
    public string? FromSide { get; init; }
    public string? ToSide { get; init; }
    public required List<Pt> Points { get; init; }
    public required ChannelLabel Label { get; init; }
    public int? Segment { get; set; }
}

// pairedChannels' `sharedRail`: false, true (which reads as the left bank's rail) or 'right'.
public enum SharedRail { None, Left, Right }

public sealed record ChannelPlan(JsMap<JsonObject, ChannelTrack> Channels, double[] Extents, double CardWidth, double Gap = 0);

// side-channels.mjs at v3.5.0: routes beside a vertical stack of cards, or between two facing banks. Every edge names two known cards.
public static class SideChannels
{
    static double Or(double left, double right) => left != 0 && !double.IsNaN(left) ? left : right;   // `left || right` on numbers
    static double Max(double floor, IEnumerable<double> values) => values.Aggregate(floor, Math.Max);

    // The end carrying the caption needs its full mask height. The opposite
    // end only needs enough room to distinguish adjacent ports.
    static void ReservePorts(Box node, List<ChannelTrack> ports, bool tight = false)
    {
        double Pitch(ChannelTrack t) => (t.LabelAtEnd ? t.To : t.From) == node.Id
            ? t.LabelPitch ?? (t.Height + (tight ? 10 : 16)) : t.PortPitch ?? (tight ? 18 : 24);
        var total = ports.Aggregate(0.0, (sum, t) => sum + Pitch(t));
        node.Height = Math.Max(node.Height, total + 16);
        var y = -total / 2;
        foreach (var port in ports)
        {
            var at = y + Pitch(port) / 2;
            if (port.From == node.Id) port.Start = at; else port.End = at;
            y += Pitch(port);
        }
    }

    // A vertically ordered stack of equal-width cards can use both sides for
    // routes. Each edge gets a horizontal label station and two distinct ports.
    public static ChannelPlan Side(IReadOnlyList<Box> nodes, IEnumerable<JsonObject> edges, Func<JsonObject, ChannelMeasure> measure)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        for (var i = 0; i < nodes.Count; i++) order[nodes[i].Id] = i;
        var tracks = edges.Select(edge =>
        {
            var (a, b) = (order[edge.Str("from")!], order[edge.Str("to")!]);
            return new ChannelTrack(edge, measure(edge)) { A = a, B = b, Lo = Math.Min(a, b), Hi = Math.Max(a, b) };
        }).ToList();
        List<ChannelTrack>[] sides = [[], []];
        // Interleaved intervals must cross on the same face. Put the longest
        // intervals first, then nest shorter spans inside them.
        static int Conflicts(List<ChannelTrack> side, ChannelTrack track) =>
            side.Count(peer => (peer.Lo < track.Lo && track.Lo < peer.Hi && peer.Hi < track.Hi)
                || (track.Lo < peer.Lo && peer.Lo < track.Hi && track.Hi < peer.Hi));
        Js.Sort(tracks, (a, b) => (b.Hi - b.Lo) - (a.Hi - a.Lo));
        foreach (var track in tracks)
        {
            int Cost(List<ChannelTrack> side) => Conflicts(side, track) * (tracks.Count + 1) + side.Count;
            sides[Cost(sides[1]) < Cost(sides[0]) ? 1 : 0].Add(track);
        }
        // Move a track across the spine only for a strict crossing reduction.
        for (var sweep = 0; sweep < 4; sweep++)
        {
            var changed = false;
            foreach (var track in tracks)
            {
                var i = sides[1].Contains(track) ? 1 : 0;
                if (Conflicts(sides[i], track) <= Conflicts(sides[1 - i], track)) continue;
                sides[i].Remove(track);
                sides[1 - i].Add(track);
                changed = true;
            }
            if (!changed) break;
        }
        var cardWidth = Max(double.NegativeInfinity, nodes.Select(node => node.Width));
        var extents = new double[2];
        for (var index = 0; index < 2; index++)
        {
            var side = sides[index];
            var reserve = Max(0, side.Select(t => t.Width)) + 46;
            Js.Sort(side, (a, b) => (a.Hi - a.Lo) - (b.Hi - b.Lo));   // in place: the port loop below sees this order
            for (var i = 0; i < side.Count; i++)
            {
                var track = side[i];
                track.Sign = index == 1 ? 1 : -1;
                track.Distance = Max(reserve, side.Take(i).Where(peer => peer.Hi >= track.Lo && track.Hi >= peer.Lo).Select(peer => peer.Distance + 16));
            }
            extents[index] = Max(0, side.Select(t => t.Distance)) + 26;
        }
        for (var i = 0; i < nodes.Count; i++)
        {
            foreach (var side in sides)
            {
                var ports = side.Where(t => t.A == i || t.B == i).ToList();
                int Offset(ChannelTrack t) => (t.A == i ? t.B : t.A) - i;
                // Farther destinations take the outside port on each half.
                Js.Sort(ports, (a, b) => Or(Or(Math.Sign(Offset(a)) - Math.Sign(Offset(b)), Offset(b) - Offset(a)),
                    Math.Sign(Offset(a)) * (b.Distance - a.Distance)));
                ReservePorts(nodes[i], ports);
            }
        }
        return new(Keyed(tracks), extents, cardWidth);
    }

    static JsMap<JsonObject, ChannelTrack> Keyed(IEnumerable<ChannelTrack> tracks)
    {
        var channels = new JsMap<JsonObject, ChannelTrack>();
        foreach (var track in tracks) channels.Set(track.Edge, track);
        return channels;
    }

    public static ChannelPath Route(ChannelTrack track, Box from, Box to)
    {
        var (sign, width, height) = (track.Sign, track.Width, track.Height);
        var x = from.Cx + sign * (from.Width / 2 + track.Distance);
        var side = sign > 0 ? "right" : "left";
        double sx = from.Cx + sign * from.Width / 2, sy = from.Cy + track.Start, ty = to.Cy + track.End;
        List<Pt> points = [new(sx, sy), new(x, sy), new(x, ty), new(to.Cx + (track.Across ? -sign : sign) * to.Width / 2, ty)];
        var (anchor, baseline) = track.LabelAtEnd ? points[^1] : points[0];
        var lx = anchor + (track.LabelAtEnd && track.Across ? -sign : sign) * (width / 2 + 20);
        return new()
        {
            FromSide = side, ToSide = track.Across ? (sign > 0 ? "left" : "right") : side, Points = points,
            Label = new() { Lx = lx, Ly = baseline + 3, X = lx - width / 2, Y = baseline - height / 2, Width = width, Height = height, Parts = track.Parts },
        };
    }

    // Two facing banks. Local traffic stays on the outside of its bank and
    // inter-bank links share a central gutter with separate label rails.
    public static ChannelPlan Paired(IReadOnlyList<IReadOnlyList<Box>> banks, IReadOnlyList<JsonObject> edges, Func<JsonObject, ChannelMeasure> measure,
        SharedRail sharedRail = SharedRail.None, bool? ordered = null, bool tight = false)
    {
        var shared = sharedRail != SharedRail.None;
        // Only the bare vertical tracks get closer. Leave label reservations,
        // card width and the clearance around the outermost bend intact.
        var pitch = tight ? 9 : 12;
        var column = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);    // lookup only
        for (var i = 0; i < banks.Count; i++)
            for (var index = 0; index < banks[i].Count; index++) (column[banks[i][index].Id], ranks[banks[i][index].Id]) = (i, index);
        var channels = new JsMap<JsonObject, ChannelTrack>();
        double[] reserves = [0, 0];
        var cross = new List<ChannelTrack>();
        var width = Max(double.NegativeInfinity, banks.SelectMany(bank => bank).Select(node => node.Width));
        var extents = new double[banks.Count];
        for (var i = 0; i < banks.Count; i++)
        {
            var local = new List<ChannelTrack>();
            foreach (var edge in edges)
            {
                if (column[edge.Str("from")!] != i) continue;
                var track = new ChannelTrack(edge, measure(edge)) { Sign = i == 1 ? 1 : -1 };
                channels.Set(edge, track);
                if (column[track.To] != i)
                {
                    track.Sign *= -1;
                    track.Across = true;
                    cross.Add(track);
                    // Both directions can share one label rail. Reserve the mask
                    // on the arrival port when travelling towards that bank.
                    var labelRail = sharedRail == SharedRail.Right ? 1 : shared ? 0 : i;
                    track.LabelAtEnd = labelRail != i;
                    reserves[labelRail] = Math.Max(reserves[labelRail], track.Width + (shared ? 32 : 40));
                    if (shared) reserves[1 - labelRail] = 24;
                }
                else
                {
                    track.Lo = Math.Min(ranks[track.From], ranks[track.To]);
                    track.Hi = Math.Max(ranks[track.From], ranks[track.To]);
                    local.Add(track);
                }
            }
            var rail = Max(0, local.Select(t => t.Width)) + (shared ? 32 : 36);
            Js.Sort(local, (a, b) => a.Hi - a.Lo - (b.Hi - b.Lo));
            for (var index = 0; index < local.Count; index++)
            {
                var track = local[index];
                track.Distance = Max(rail, local.Take(index).Where(p => p.Hi >= track.Lo && p.Lo <= track.Hi).Select(p => p.Distance + pitch));
            }
            extents[i] = 12 + Max(0, local.Select(t => t.Distance));
        }
        // A descending link leaves the left bank early and bends near
        // the right bank. Ascending links do the reverse.
        int Slope(ChannelTrack t) => t.Sign * (ranks[t.To] - ranks[t.From]);
        Js.Sort(cross, (a, b) => Slope(a) - Slope(b));
        var gap = reserves[0] + reserves[1] + pitch * (cross.Count + 1);
        for (var index = 0; index < cross.Count; index++)
        {
            var x = reserves[0] + (index + 1) * pitch;
            cross[index].Distance = cross[index].Sign > 0 ? x : gap - x;
        }
        foreach (var node in banks.SelectMany(bank => bank))
        {
            foreach (var across in new[] { true, false })
            {
                var ports = channels.Values.Where(t => t.Across == across && (t.From == node.Id || t.To == node.Id)).ToList();
                int Peer(ChannelTrack t) => ranks[t.From == node.Id ? t.To : t.From];
                int Offset(ChannelTrack t) => Peer(t) - ranks[node.Id];
                Js.Sort(ports, (a, b) => across ? Peer(a) - Peer(b)
                    : Or(Or(Math.Sign(Offset(a)) - Math.Sign(Offset(b)), Offset(b) - Offset(a)), Math.Sign(Offset(a)) * (b.Distance - a.Distance)));
                ReservePorts(node, ports, tight);
            }
        }
        if (ordered ?? shared) OrderTracks(cross, gap, (id, dy) => ranks[id] + JsMath.Atan(dy / 64) / Math.PI);
        return new(channels, extents, width, gap);
    }

    // Ascending tracks bend from the top down, descending tracks from the
    // bottom up. For two overlapping spans with the same endpoint order this
    // puts the nested elbows on the inside. An inversion crosses exactly once
    // regardless of which track bends first.
    static void OrderTracks(List<ChannelTrack> tracks, double gap, Func<string, double, double> height)
    {
        var slots = tracks.Select(t => t.Sign > 0 ? t.Distance : gap - t.Distance).ToList();
        Js.Sort(slots, (a, b) => a - b);
        var order = tracks.Select(track =>
        {
            var (a, b) = (height(track.From, track.Start), height(track.To, track.End));
            var (left, right) = track.Sign > 0 ? (a, b) : (b, a);
            var direction = right > left ? 1 : -1;
            return (Track: track, Direction: direction, Rank: -direction * left);
        }).ToList();
        Js.Sort(order, (a, b) => Or(a.Direction - b.Direction, a.Rank - b.Rank));
        for (var i = 0; i < order.Count; i++) order[i].Track.Distance = order[i].Track.Sign > 0 ? slots[i] : gap - slots[i];
    }

    // Repeat with the actual baselines. Tall cards, uneven rows and frames
    // can invert the estimated slope between different banks.
    public static void RefineTracks(JsMap<JsonObject, ChannelTrack> channels, double gap, Func<string, double> centerY) =>
        OrderTracks(channels.Values.Where(track => track.Across).ToList(), gap, (id, dy) => centerY(id) + dy);
}
