namespace Archify.Net;

// frame-row-order.mjs at v3.5.0.
static class FrameRowOrder
{
    static double CenterX(AutoNode item) => item.X + item.Width / 2;
    static double CenterY(AutoNode item) => item.Y + item.Height / 2;

    // Items and link ends are compared by identity, as upstream's objects are.
    public static int DirectRouteInterference<T>(List<T> items, IEnumerable<(T From, T To)> edges, Func<T, Rect> rect) where T : class
    {
        Pt Center(T item) => rect(item) is var r ? new Pt(r.X + r.Width / 2, r.Y + r.Height / 2) : default;
        var segments = edges.Select(edge => (edge.From, edge.To, Segment: new Segment(Center(edge.From), Center(edge.To)))).ToList();
        var score = 0;
        for (var index = 0; index < segments.Count; index++)
        {
            var segment = segments[index];
            foreach (var item in items)
                if (item != segment.From && item != segment.To && Geometry.SegmentIntersectsRect(segment.Segment, rect(item))) score++;
            for (var i = 0; i < index; i++)
            {
                var other = segments[i];
                if (Geometry.ProperSegmentIntersection(segment.Segment.Start, segment.Segment.End, other.Segment.Start, other.Segment.End) is not null) score++;
            }
        }
        return score;
    }

    // Once all frames are placed, both ends of each attachment are known. Sweep
    // from the innermost rows to their parents. Exchanges keep the row extent,
    // all its gaps and nested membership, even when two cards differ in size.
    public static void OrderFrameRows(List<AutoNode> groups)
    {
        var root = groups[0];
        var items = groups.SelectMany(group => group.Children!.Where(child => child.Children is null)).ToList();
        var links = groups.SelectMany(group => group.Edges.Select(edge =>
            (From: edge.OriginalFrom, To: edge.OriginalTo, Clearance: RoutingGeometry.HorizontalLabelClearance(edge.Conn)))).ToList();
        // The outer reading direction determines which attachment lanes can
        // trade places, including inside a frame with a different internal flow.
        var (axis, size) = root.Vertical ? ("x", "width") : ("y", "height");
        double Level(AutoNode item) => root.Vertical ? CenterY(item) : CenterX(item);
        var rows = new List<List<AutoNode>>();
        foreach (var group in Enumerable.Reverse(groups))
        {
            var levels = new JsMap<double, List<AutoNode>>();
            foreach (var item in group.Children!)
            {
                var key = Level(item);
                if (!levels.Has(key)) levels.Set(key, []);
                levels.Get(key)!.Add(item);
            }
            foreach (var row in levels.Values)
            {
                if (row.Count <= 1) continue;
                Js.Sort(row, (a, b) => a[axis] - b[axis]);
                rows.Add(row);
            }
        }

        double Cost()
        {
            // Rank cheap center-line proxies only. The caller checks actual
            // strokes, bends, lengths, label clearance and final bounds.
            double total = DirectRouteInterference(items, links.Select(link => (link.From, link.To)), item => item.Rect) * 150;
            foreach (var (from, to, _) in links)
            {
                var dx = Math.Abs(from.X + from.Width / 2 - to.X - to.Width / 2);
                var dy = Math.Abs(from.Y + from.Height / 2 - to.Y - to.Height / 2);
                total += dx + dy;
                if (dx > (from.Width + to.Width) / 2 && dy > (from.Height + to.Height) / 2) total += 60;
            }
            return total;
        }
        void Shift(AutoNode item, double distance)
        {
            item[axis] += distance;
            if (item.Children is not null) foreach (var child in item.Children) Shift(child, distance);
        }
        var best = Cost();
        for (var pass = 0; pass < 3; pass++)
        {
            var changed = false;
            foreach (var row in rows)
            {
                var left = row[0][axis];
                var gaps = row.Select((item, i) => i > 0 ? item[axis] - row[i - 1][axis] - row[i - 1][size] : 0).ToList();
                void Place(List<AutoNode> order)
                {
                    var pos = left;
                    for (var index = 0; index < order.Count; index++)
                    {
                        var item = order[index];
                        pos += gaps[index];
                        Shift(item, pos - item[axis]);
                        pos += item[size];
                    }
                }
                var winner = row;
                for (var i = 0; i < row.Count; i++)
                {
                    for (var j = i + 1; j < row.Count; j++)
                    {
                        var trial = row.ToList();
                        (trial[i], trial[j]) = (trial[j], trial[i]);
                        Place(trial);
                        var score = Cost();
                        if (score < best - 1)
                        {
                            best = score;
                            winner = trial;
                        }
                    }
                }
                Place(winner);
                if (ReferenceEquals(winner, row)) continue;
                row.Clear();
                row.AddRange(winner);
                changed = true;
            }
            if (!changed) break;
        }
        // Now that adjacency is settled, transfer spare room to the matching
        // label. This keeps a facing link from having to leave the row to turn.
        if (axis != "x") return;
        foreach (var row in rows)
        {
            var gaps = row.Select((item, i) => i > 0 ? item.X - row[i - 1].X - row[i - 1].Width : 0).ToList();
            var required = row.Select((item, i) => Js.MaxOf(links.Where(link => i > 0
                && ((link.From == item && link.To == row[i - 1]) || (link.To == item && link.From == row[i - 1])))
                .Select(link => link.Clearance), 0)).ToList();
            for (var i = 1; i < row.Count; i++)
            {
                if (gaps[i] + 0.0001 >= required[i]) continue;
                var spare = -1;
                for (var j = 0; j < gaps.Count && spare < 0; j++)
                    if (gaps[j] + 0.0001 >= required[i] && required[j] == 0) spare = j;
                if (spare > 0) (gaps[spare], gaps[i]) = (gaps[i], gaps[spare]);
            }
            for (var i = 1; i < row.Count; i++) Shift(row[i], row[i - 1].X + row[i - 1].Width + gaps[i] - row[i].X);
        }
    }
}
