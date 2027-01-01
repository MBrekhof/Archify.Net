using System.Text.Json.Nodes;

namespace Archify.Net;

// A star arranged in two columns around its hub.
public sealed record FanLayout(List<PlacedCell> Cells, JsMap<JsonObject, Sides> ReservedSides, HashSet<double> Spans, JsonObject Hub,
    JsonObject? Extra, JsonObject? Partner, int PortCount, int BesideCaption);

// erd/fan-grid.mjs at v3.5.0. Tables and relationships are the authored objects, compared by reference.
public static class FanGrid
{
    static string? Id(JsonObject table) => table.Str("id");
    static string? Tag(JsonObject table) => table.Str("tag");
    static double? Flag(bool value) => value ? 1 : 0;

    // Partition a star at its hub. A domain can cross that row only if it contains the hub. Keep a single extra foreign key
    // near the split.
    static (List<JsonObject> Above, List<JsonObject> Below) SplitPeers(List<JsonObject> peers, JsonObject hub, double fixedWidth, Func<JsonObject, bool> linked)
    {
        static string Key(JsonObject table) => Tag(table) is { } tag ? $"t{tag}" : "";
        var byTag = new JsMap<string, List<JsonObject>>();
        foreach (var peer in peers)
        {
            if (!byTag.Has(Key(peer))) byTag.Set(Key(peer), []);
            byTag.Get(Key(peer))!.Add(peer);
        }
        var above = byTag.Get(Key(hub)) ?? [];
        if (above.Count == peers.Count)
        {
            var below = peers.ToList();
            Js.Sort(below, (a, b) => Flag(linked(b))!.Value - Flag(linked(a))!.Value);
            // Split after a complete pair, placing the hub near the middle.
            var split = Math.Min(2 * (int)Math.Ceiling(peers.Count / 4.0), below.Count);
            return (below[split..], below[..split]);
        }
        if (above.Count == 0 && (fixedWidth == 0 || double.IsNaN(fixedWidth)) && byTag.Count > 1)
        {
            // The upper ports need space next to the hub's own caption. Only move another domain there when the hub is free
            // to grow.
            double Imbalance(List<JsonObject> group) => Math.Abs(group.Count - peers.Count / 2.0);
            var groups = byTag.Values.ToList();
            Js.Sort(groups, (a, b) =>
            {
                var extra = Flag(b.Any(linked))!.Value - Flag(a.Any(linked))!.Value;
                return extra != 0 ? extra : Imbalance(a) - Imbalance(b);
            });
            above = groups[0];
        }
        return (above, peers.Where(peer => !above.Contains(peer)).ToList());
    }

    static List<List<JsonObject>> DomainGroups(List<JsonObject> peers)
    {
        var groups = new JsMap<string, List<JsonObject>>();
        for (var i = 0; i < peers.Count; i++)
        {
            var key = DomainPlacement.Key(Tag(peers[i]), i);
            if (!groups.Has(key)) groups.Set(key, []);
            groups.Get(key)!.Add(peers[i]);
        }
        return groups.Values.ToList();
    }

    // Rows are ordered from the hub outwards. Two peers in one row face the central corridor. An odd last peer spans both
    // columns and has a straight connection to the middle port.
    static List<List<JsonObject?>> PeerRows(List<JsonObject> peers, Func<JsonObject, bool> linked, bool bridge)
    {
        var groups = DomainGroups(peers);
        var rows = new List<List<JsonObject?>>();
        if (groups.Count <= 1 || !peers.Any(peer => !string.IsNullOrEmpty(Tag(peer))))
        {
            static double Height(JsonObject table) => table.Arr("attributes")?.Count ?? 0;
            var ordered = peers.ToList();
            Js.Sort(ordered, (a, b) => Height(a) - Height(b));
            var items = ordered.Where(peer => !linked(peer)).ToList();
            var ends = ordered.Where(linked).ToList();
            if (ends.Count > 0) items.Insert(0, ends[0]);
            if (ends.Count > 1) items.Insert(Math.Min(2, items.Count), ends[1]);   // Same column, adjacent row.
            for (var i = 0; i < items.Count; i += 2) rows.Add([.. items.Skip(i).Take(2)]);
            return rows;
        }

        // Each domain stays in a solid block. A cross-domain key can run vertically when both linked tables are nearest the
        // hub on the left.
        List<JsonObject> left = [], right = [];
        Js.Sort(groups, (a, b) => b.Count - a.Count);
        foreach (var group in groups)
        {
            var column = left.Count <= right.Count ? left : right;
            Js.Sort(group, (a, b) => Flag(linked(a))!.Value - Flag(linked(b))!.Value);
            if (bridge)
            {
                if (group.Any(linked)) { group.Reverse(); column.InsertRange(0, group); }
                else column.AddRange(group);
            }
            else if (!group.Any(linked)) column.InsertRange(0, group);
            else
            {
                if (column.Any(linked)) group.Reverse();
                column.AddRange(group);
            }
        }
        if (bridge && right.Any(linked)) (left, right) = (right, left);
        for (var i = 0; i < Math.Max(left.Count, right.Count); i++) rows.Add([left.ElementAtOrDefault(i), right.ElementAtOrDefault(i)]);
        return rows;
    }

    static Sides? LinkSides((int Row, int Col) from, (int Row, int Col) to, HashSet<double> spans, int hubRow)
    {
        if (spans.Contains(from.Row) != spans.Contains(to.Row))
        {
            var fromCenter = spans.Contains(from.Row);
            var (center, peer) = fromCenter ? (from, to) : (to, from);
            var side = peer.Col == 0 ? "left" : "right";
            var face = center.Row < peer.Row ? "top" : "bottom";
            return fromCenter ? new(side, face) : new(face, side);
        }
        if (from.Col != to.Col && from.Row < hubRow == to.Row < hubRow)
        {
            var side = from.Row < hubRow ? "top" : "bottom";
            return new(side, side);
        }
        return null;
    }

    sealed record Fan(List<JsonObject> Tables, IReadOnlyList<JsonObject> Relationships, JsonObject Hub, double FixedWidth, JsonObject? Extra,
        Func<JsonObject, bool> Linked);

    // Short tables can have more relationships than their vertical faces can carry. Try at most two arrangements, with at
    // most 13 peers and one link between them. The caller checks the complete routed scene.
    public static IEnumerable<FanLayout> FanGrids(List<JsonObject> tables, IReadOnlyList<JsonObject> relationships, double? entityW)
    {
        var count = tables.Count;
        if (count is < 5 or > 14 || relationships.Count < count - 1 || relationships.Count > count) yield break;
        var adjacent = new JsMap<string, HashSet<string>>();
        foreach (var table in tables) adjacent.Set(Id(table)!, []);
        foreach (var edge in relationships)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            if (from == to || !adjacent.Has(from) || !adjacent.Has(to) || adjacent.Get(from)!.Contains(to)) yield break;
            adjacent.Get(from)!.Add(to);
            adjacent.Get(to)!.Add(from);
        }
        var hub = tables.Find(table => adjacent.Get(Id(table)!)!.Count == count - 1);
        if (hub is null) yield break;
        var extra = relationships.FirstOrDefault(edge => edge.Str("from") != Id(hub) && edge.Str("to") != Id(hub));
        bool Linked(JsonObject table) => extra is not null && (Id(table) == extra.Str("from") || Id(table) == extra.Str("to"));
        // `hub.width ?? entityW`: undefined makes every comparison with it false.
        var fixedWidth = hub.Num("width") ?? entityW ?? double.NaN;
        var (above, below) = SplitPeers(tables.Where(table => table != hub).ToList(), hub, fixedWidth, Linked);
        var fan = new Fan(tables, relationships, hub, fixedWidth, extra, Linked);
        yield return ArrangeFan(fan, above, below, [], null);

        // When one side is much longer, move one whole domain across the hub. Complete the last pair of the hub's own domain
        // beside it.
        var groups = DomainGroups(below.Where(table => Tag(table) != Tag(hub)).ToList());
        if (groups.Count == 0) yield break;
        var partner = above.Count % 2 != 0 && Tag(above[0]) == Tag(hub) ? above.Find(table => !Linked(table)) ?? above[0] : null;
        var inner = above.Where(table => table != partner).ToList();
        var target = (below.Count - inner.Count) / 2.0;
        double Distance(List<JsonObject> group) => Math.Abs(target - group.Count);
        Js.Sort(groups, (a, b) => Distance(a) - Distance(b));
        var moved = Distance(groups[0]) < target ? groups[0] : [];
        if (partner is not null || moved.Count > 0)
            yield return ArrangeFan(fan, inner, below.Where(table => !moved.Contains(table)).ToList(), moved, partner);
    }

    static FanLayout ArrangeFan(Fan fan, List<JsonObject> above, List<JsonObject> below, List<JsonObject> moved, JsonObject? partner)
    {
        var (tables, relationships, hub, fixedWidth, extra, linked) = fan;
        var bridge = above.Concat(moved).Count(linked) == 1;
        List<List<JsonObject?>> upper = [.. PeerRows(above, linked, bridge), .. PeerRows(moved, linked, bridge)];
        upper.Reverse();
        var hubRow = upper.Count;
        List<List<JsonObject?>> rows = [.. upper, partner is not null ? [partner, hub] : [hub], .. PeerRows(below, linked, bridge)];
        // The straight cross-domain link needs the column opposite the partner.
        if (partner is not null && bridge)
            foreach (var pair in rows) if (!pair.Contains(hub)) pair.Reverse();
        var positions = new Dictionary<string, (int Row, int Col)>();   // lookup only
        var spans = new HashSet<double>();
        for (var row = 0; row < rows.Count; row++)
        {
            if (rows[row].Count == 1) spans.Add(row);
            for (var col = 0; col < rows[row].Count; col++)
                if (rows[row][col] is { } table) positions[Id(table)!] = (row, col);
        }
        var reservedSides = new JsMap<JsonObject, Sides>();
        foreach (var edge in relationships)
        {
            if (edge == extra)
            {
                if (LinkSides(positions[edge.Str("from")!], positions[edge.Str("to")!], spans, hubRow) is { } sides) reservedSides.Set(edge, sides);
                continue;
            }
            var incoming = edge.Str("to") == Id(hub);
            var (row, col) = positions[edge.Str(incoming ? "from" : "to")!];
            var depth = row - hubRow;
            var side = depth < 0 ? "top" : "bottom";
            var facing = spans.Contains(row) ? (depth < 0 ? "bottom" : "top") : col == 0 ? "right" : "left";
            // For a fixed narrow hub, divert the nearest pair(s) to its sides.
            var remaining = below.Count - 2 * (depth - 1);
            if (depth == 0)
            {
                side = "left";
                facing = "right";
            }
            else if (partner is null && depth is > 0 and <= 2
                && fixedWidth < 2 * (ErdGrid.PORT_INSET + (remaining - 1) * ErdGrid.GLYPH_HALF_HEIGHT))
            {
                side = col == 0 ? "left" : "right";
                if (depth == 1) facing = "top";
            }
            reservedSides.Set(edge, incoming ? new(facing, side) : new(side, facing));
        }
        return new(tables.Select(table => positions[Id(table)!]).Select(at => new PlacedCell(at.Row, at.Col)).ToList(), reservedSides, spans, hub, extra, partner,
            Math.Max(above.Count + moved.Count, below.Count),
            !string.IsNullOrEmpty(Tag(hub)) && partner is null && Tag(above.FirstOrDefault() ?? []) != Tag(hub) ? above.Count + moved.Count : 0);
    }
}
