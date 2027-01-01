namespace Archify.Net;

// `{ row, col, span? }`. A class: a centred parent moves the cell its own parent already holds.
public sealed class PlacedCell(double row, double col, bool spans = false)
{
    public double Row { get; } = row;
    public double Col { get; set; } = col;
    // `span: 2`
    public bool Spans { get; } = spans;
}

// erd/domain-placement.mjs at v3.5.0. `tags` holds the `tag` of each table in declaration order.
public static class DomainPlacement
{
    sealed record Partial(double[] Heights, List<(List<int> Members, double Row, int Col, int Width)> Blocks, double Score);

    // A domain must fill a rectangle of cells. Pack whole rectangles onto the current column heights, leaving any holes
    // outside the labelled blocks.
    static List<List<int>> Pack(List<List<int>> groups, int cols, int maxRows, int keep)
    {
        List<Partial> partial = [new(new double[cols], [], 0)];
        foreach (var members in groups)
        {
            var next = new List<Partial>();
            for (var width = 1; width <= cols; width++)
            {
                if (members.Count % width != 0) continue;
                var height = members.Count / width;
                if (height > maxRows) continue;
                foreach (var (heights, blocks, _) in partial)
                {
                    for (var col = 0; col + width <= cols; col++)
                    {
                        var row = heights[col..(col + width)].Max();
                        if (row + height > maxRows) continue;
                        var raised = (double[])heights.Clone();
                        Array.Fill(raised, row + height, col, width);
                        next.Add(new(raised, [.. blocks, (members, row, col, width)], raised.Max() * cols + raised.Sum()));
                    }
                }
            }
            if (next.Count == 0) return [];
            Js.Sort(next, (a, b) => a.Score - b.Score);
            partial = next.Take(keep).ToList();
        }
        return partial.Select(packed =>
        {
            var order = Enumerable.Repeat(-1, (int)(cols * packed.Heights.Max())).ToList();
            foreach (var (members, row, col, width) in packed.Blocks)
                for (var i = 0; i < members.Count; i++) order[((int)row + i / width) * cols + col + i % width] = members[i];
            return order;
        }).ToList();
    }

    static List<List<int>> DomainMembers(IReadOnlyList<string?> tags)
    {
        var domains = new JsMap<string, List<int>>();
        for (var index = 0; index < tags.Count; index++)
        {
            var key = Key(tags[index], index);
            if (!domains.Has(key)) domains.Set(key, []);
            domains.Get(key)!.Add(index);
        }
        return domains.Values.ToList();
    }

    // `tag || table`: a table without a domain is one of its own.
    internal static string Key(string? tag, int index) => string.IsNullOrEmpty(tag) ? $"#{index}" : $"t{tag}";

    public static IEnumerable<(List<int> Order, int Cols)> DomainOrders(IReadOnlyList<string?> tags, int minCols, int maxCols, int maxRows, bool search)
    {
        var groups = DomainMembers(tags);
        var largestFirst = groups.ToList();
        Js.Sort(largestFirst, (a, b) => b.Count - a.Count);
        List<List<List<int>>> orders = search ? [largestFirst, groups, [.. largestFirst.AsEnumerable().Reverse()]] : [largestFirst];
        for (var cols = minCols; cols <= maxCols; cols++)
        {
            var seen = new HashSet<string>();
            foreach (var sequence in orders)
                foreach (var order in Pack(sequence, cols, maxRows, search ? 12 : 1))
                    if (seen.Add(string.Join(',', order))) yield return (order, cols);
        }
    }

    // A tall domain need not factor into a whole number of rows. Fold the single column into pairs, reserving the full last
    // row for an odd member. If no rectangle fit, group by membership before pairing the tables.
    public static List<PlacedCell>? FoldDomains(IReadOnlyList<string?> tags, IReadOnlyList<PlacedCell>? cells = null)
    {
        var ordered = Enumerable.Range(0, tags.Count).ToList();
        if (cells is not null) Js.Sort(ordered, (a, b) => cells[a].Row - cells[b].Row);
        else ordered = DomainMembers(tags).SelectMany(members => members).ToList();
        var folded = new PlacedCell[tags.Count];
        var row = 0;
        for (var i = 0; i < ordered.Count; row++)
        {
            var first = ordered[i++];
            var pair = !string.IsNullOrEmpty(tags[first]) && i < ordered.Count && tags[first] == tags[ordered[i]];
            folded[first] = new(row, 0, spans: !pair);
            if (pair) folded[ordered[i++]] = new(row, 1);
        }
        return row < tags.Count ? [.. folded] : null;
    }

    // Each domain starts below every column it uses. Within a domain, short tables can flow upward without pulling a
    // neighbouring column with them.
    public static JsMap<string, double> FlowDomainTops(IReadOnlyList<(string Id, string? Tag, PlacedCell Cell, double Height)> tables, ErGrid grid)
    {
        var groups = new JsMap<string, List<(string Id, string? Tag, PlacedCell Cell, double Height)>>();
        var byRow = tables.Select((table, index) => (table, index)).ToList();
        Js.Sort(byRow, (a, b) => a.table.Cell.Row - b.table.Cell.Row);
        foreach (var (table, index) in byRow)
        {
            var key = Key(table.Tag, index);
            if (!groups.Has(key)) groups.Set(key, []);
            groups.Get(key)!.Add(table);
        }
        var tops = new JsMap<string, double>();
        var next = new Dictionary<double, double>();   // lookup only
        foreach (var members in groups.Values)
        {
            var cols = members.SelectMany(table => table.Cell.Spans ? [0, 1] : new[] { table.Cell.Col }).Distinct().ToList();
            double Bottom() => Js.MaxOf(cols.Select(col => next.TryGetValue(col, out var y) ? y : grid.OriginY));
            var start = Bottom();
            foreach (var col in cols) next[col] = start;
            foreach (var (id, _, cell, height) in members)
            {
                var y = cell.Spans ? Bottom() : next[cell.Col];
                tops.Set(id, y);
                next[cell.Col] = y + height + grid.GapY;
                if (cell.Spans) next[1] = next[cell.Col];
            }
            var end = Bottom();
            foreach (var col in cols) next[col] = end;
        }
        return tops;
    }
}
