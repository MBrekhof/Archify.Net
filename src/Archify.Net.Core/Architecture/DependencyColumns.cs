using System.Text.Json.Nodes;

namespace Archify.Net;

// dependency-columns.mjs at v3.5.0: two services on either side of the stores they share, in four columns.
static class DependencyColumns
{
    // `{ edge, down, label }`: a request or reply between two cards of one column.
    sealed record Shaft(JsonObject Edge, bool Down, CaptionStation? Label);

    // Two facing services flank their common stores. For long, parallel
    // requests reserve three distinct sets of tracks. Private dependencies
    // can then use the far side of the larger hub without crossing its peers.
    static (List<PeerTrackSet> Pairs, JsMap<Box, List<Shaft>> Vertical)? Corridors(List<JsonObject> connections, List<List<Box>> columns)
    {
        var column = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        for (var i = 0; i < columns.Count; i++) foreach (var box in columns[i]) column[box.Id] = i;
        List<JsonObject>[] across = [[], [], []];
        var vertical = new JsMap<Box, List<Shaft>>();
        foreach (var edge in connections)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            var (i, j) = (column[from], column[to]);
            if (i != j)
            {
                if (Math.Abs(i - j) != 1) return null;
                across[Math.Min(i, j)].Add(edge);
                continue;
            }
            var a = columns[i].FindIndex(n => n.Id == from);
            var b = columns[i].FindIndex(n => n.Id == to);
            if (Math.Abs(a - b) != 1) return null;
            var upper = columns[i][Math.Min(a, b)];
            if (!vertical.Has(upper)) vertical.Set(upper, []);
            var edges = vertical.Get(upper)!;
            if (edges.Count == 2) return null;
            edges.Add(new(edge, a < b, LayeredText.LabelStation(edge, 192)));
        }
        var pairs = new[] { (0, 1), (2, 1), (2, 3) }.Select((pair, i) =>
            PeerColumns.PeerTracks(columns[pair.Item1], columns[pair.Item2], pair.Item2 - pair.Item1, across[i], 0)).ToList();
        return (pairs, vertical);
    }

    // Two opposing shafts can carry wider captions at staggered heights.
    // Offset each mask away from the other shaft, keeping it on its own.
    static JsMap<JsonObject, ArchitectureChannels.SidedPath> VerticalPaths(JsMap<Box, List<Shaft>> vertical, JsMap<string, Box> boxes)
    {
        var paths = new JsMap<JsonObject, ArchitectureChannels.SidedPath>();
        foreach (var (upper, edges) in vertical.Entries)
        {
            var (width, cx) = (upper.Width, upper.Cx);
            var top = upper.Y + upper.Height;
            Js.Sort(edges, (a, b) => (b.Label?.Width ?? 0) - (a.Label?.Width ?? 0));
            for (var i = 0; i < edges.Count; i++)
            {
                var (edge, down, label) = edges[i];
                var bottom = boxes.Get(edge.Str(down ? "to" : "from")!)!.Y;
                var side = edges.Count == 1 ? 0 : i > 0 ? 1 : -1;
                var port = cx + side * (width / 2 - 12);
                List<Pt> points = [new(port, top), new(port, bottom)];
                if (!down) points.Reverse();
                LabelRect? station = null;
                if (label is not null)
                {
                    var spare = (width - label.Width) / 2;
                    var lx = cx + side * Math.Max(spare + 4, 22 - spare);
                    var other = 1 - i < edges.Count ? edges[1 - i].Label?.Height ?? 0 : 0;
                    var cy = (top + bottom) / 2 + side * (other + 14) / 2;
                    station = ArchitectureChannels.Station(edge, label.Parts, lx - label.Width / 2, cy - label.Height / 2, label.Width, label.Height, lx, cy + 3);
                }
                paths.Set(edge, new(new(ConnectorStyle.ConnectorPath(points), points, Station: station), down ? "bottom" : "top", down ? "top" : "bottom"));
            }
        }
        return paths;
    }

    static void AlignColumn(List<Box> column, JsMap<string, Box> boxes, JsMap<JsonObject, ChannelTrack> channels)
    {
        var ids = column.Select(c => c.Id).ToHashSet();
        var delta = ArchitectureChannels.BankShift(boxes, channels.Values.Where(t => ids.Contains(t.From) || ids.Contains(t.To)), 100,
            t => ids.Contains(t.To) ? 1 : -1);
        foreach (var b in column) ArchitectureChannels.Lower(b, delta);
    }

    public static PreparedPlacement? Place(List<JsonObject> components, List<JsonObject> connections, SharedSplit split,
        Func<JsonObject, ResolvedBrand?> brandOf)
    {
        var (first, last, left, right, shared, branch, leaves) = split;
        if (last.Count == 0) return null;
        int Degree(RankNode n) => connections.Count(e => e.Str("from") == n.Id || e.Str("to") == n.Id);
        var middle = shared.ToList();
        Js.Sort(middle, (a, b) => Degree(a) - Degree(b));
        List<List<RankNode>> groups = [[.. first, left, .. branch.Take(1), .. leaves], middle, [right, .. branch.Skip(1)], last];
        var widest = Js.MaxOf(connections.Select(e => LayeredText.LabelStation(e, 192)?.Width ?? 0));
        // Allow 20px at either end plus a short run of parallel tracks.
        var width = Math.Min(224, Math.Floor((1364 - 3 * (widest + 65)) / 8) * 2);
        if (width < 148) return null;
        if (LayeredText.TierCards(components, width, brandOf) is not { } boxes) return null;
        var columns = groups.Select(group => group.Select(n => boxes.Get(n.Id!)!).ToList()).ToList();
        if (Corridors(connections, columns) is not var (pairs, vertical)) return null;
        var channels = new JsMap<JsonObject, ChannelTrack>();
        foreach (var pair in pairs) foreach (var (edge, track) in pair.Channels.Entries) channels.Set(edge, track);
        var gap = (1364 - 4 * width) / 3;
        var (heights, spacing) = (new Dictionary<Box, double>(), new Dictionary<Box, double>());
        var totals = columns.Select((col, i) =>
        {
            double total = 0;
            foreach (var b in col)
            {
                b.X = 54 + i * (width + gap);
                b.Cx = b.X + width / 2;
                var clear = vertical.Get(b) is { } paths ? 48 + paths.Aggregate(0.0, (sum, p) => sum + (p.Label?.Height ?? 0)) + (paths.Count - 1) * 8
                    : i % 2 == 1 ? 24 : 56;
                heights[b] = ArchitectureChannels.FitPorts(b, channels.Values, false);
                spacing[b] = b == col[^1] ? 0 : clear;
                total += heights[b] + spacing[b];
            }
            return total;
        }).ToList();
        var height = Js.MaxOf(totals);
        for (var i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var extra = height - totals[i];
            var hub = boxes.Get((i > 0 ? right : left).Id!);
            double y = 56;
            foreach (var b in col)
            {
                if (b == hub) y += extra * (i > 0 ? 0.5 : 0.25);
                b.Cy = y + heights[b] / 2;
                b.Y = b.Cy - b.Height / 2;
                y += heights[b] + spacing[b];
                if (b == hub) y += extra * (i > 0 ? 0.5 : 0.75);
                if (i % 2 == 1 && col.Count > 1) y += extra / (col.Count - 1);
            }
        }
        foreach (var i in new[] { 0, 2, 3 }) AlignColumn(columns[i], boxes, channels);
        foreach (var pair in pairs) if (!PeerColumns.CompactTracks(pair, boxes, gap)) return null;
        return new(boxes, ArchitectureChannels.ChannelPaths(channels, boxes, 0, VerticalPaths(vertical, boxes)));
    }
}
