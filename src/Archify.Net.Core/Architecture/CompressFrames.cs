using System.Text.Json.Nodes;

namespace Archify.Net;

// compress-frames.mjs at v3.5.0.
static class CompressFrames
{
    sealed class Row
    {
        public double Bottom, Left = double.PositiveInfinity, Right = double.NegativeInfinity;
        public readonly JsSet<string> Ids = [];
        public readonly List<List<string>> Groups = [];
    }

    // Keep a frame and anything alongside it in a single horizontal band.
    // Shared or nested frames do not form independent rows.
    static List<Row> FrameRows(JsMap<string, Box> boxes, List<(Rect Rect, List<string> Wraps)> frames)
    {
        var members = frames.SelectMany(frame => frame.Wraps).ToList();
        var inside = members.ToHashSet();
        if (inside.Count != members.Count || members.Any(id => !boxes.Has(id))) return [];
        var blocks = frames.ToList();
        foreach (var (id, box) in boxes.Entries) if (!inside.Contains(id)) blocks.Add((box, [id]));
        Js.Sort(blocks, (a, b) => a.Rect.Y - b.Rect.Y);
        var rows = new List<Row>();
        foreach (var (rect, wraps) in blocks)
        {
            if (rows.Count == 0 || rect.Y >= rows[^1].Bottom) rows.Add(new());
            var row = rows[^1];
            row.Left = Math.Min(row.Left, rect.X);
            row.Right = Math.Max(row.Right, rect.X + rect.Width);
            row.Bottom = Math.Max(row.Bottom, rect.Y + rect.Height);
            row.Groups.Add(wraps);
            foreach (var id in wraps) row.Ids.Add(id);
        }
        return rows;
    }

    // A wide row may be two unrelated frames placed side by side. Turn the
    // smaller one into a column beside the stack. Keep all other groups in
    // their original vertical order and compare both ends of each row.
    public static IEnumerable<FramePlan> StackFrames(ArchScene scene, IReadOnlyList<JsonObject> connections, IEnumerable<string> componentIds)
    {
        var (boxes, boundaries) = (scene.Boxes, scene.Titles.Boundaries);
        if (boundaries.Count is < 4 or > 6) yield break;
        // The validator reports repeated and unknown ids after this pass: the last index wins, and FrameRows refuses an unknown member.
        var rank = new Dictionary<string, int>();
        foreach (var (id, i) in componentIds.Select((id, i) => (id, i))) rank[id] = i;
        var frames = boundaries.Select(frame =>
        {
            var wraps = frame.Wraps.ToList();
            Js.Sort(wraps, (a, b) => rank.GetValueOrDefault(a) - rank.GetValueOrDefault(b));
            return (Rect: (Rect)frame, Wraps: wraps);
        }).ToList();
        var rows = FrameRows(boxes, frames);
        var shared = rows.Where(row => row.Groups.Count > 1).ToList();
        if (rows.Count < 3 || shared.Count != 1 || shared[0].Groups.Count != 2 || boundaries.Count != rows.Count + 1) yield break;
        var pair = shared[0].Groups.ToList();
        Js.Sort(pair, (a, b) => a.Count - b.Count);
        var (column, main) = (pair[0], pair[1]);
        var stack = rows.Select(row => row == shared[0] ? main : row.Groups[0]).ToList();
        var width = stack.Max(group => group.Count);
        if (width > 6 || column.Count > stack.Count || column.Count < 2) yield break;
        var top = Math.Min(rows.IndexOf(shared[0]), rows.Count - column.Count);
        bool Beside(int y) => y >= top && y < top + column.Count;
        if (stack.Where((group, y) => Beside(y) && group.Count >= width).Any()) yield break;

        var compact = new JsMap<string, Box>();
        foreach (var (id, box) in boxes.Entries)
        {
            var c = box.Source;
            if (c["size"].Truthy() || c["tag"].Truthy() || c["change"].Truthy() || c["brand"].Truthy() || !c["sublabel"].Truthy()
                || SvgAttrs.ResolveNodeDrilldowns(c["drilldowns"], c["href"], c["label"]).Count > 0)
            {
                compact.Set(id, box);
                continue;
            }
            // Use whole-pixel centers for facing ports. Budget two full text lines
            // and measure the actual phrase breaks when checking the final scene.
            var target = Math.Max(Math.Max(160, TextFit.MinimumNodeTextWidth(c.Str("label"), 11) + 44),
                TextFit.MinimumNodeTextWidth(c.Str("sublabel"), 9.5) / 2 + 12);
            compact.Set(id, new Box
            {
                Id = box.Id, X = box.X, Y = box.Y, Width = Math.Min(box.Width, 4 * Math.Ceiling(target / 4)), Height = 74,
                Cx = box.Cx, Cy = box.Cy, Source = c, Brand = box.Brand, Relation = box.Relation, ChannelRows = box.ChannelRows,
            });
        }
        var variants = new List<(double Score, JsMap<string, GridCell> Positions)>();
        foreach (var right in new[] { false, true })
        {
            foreach (var align in new[] { 0.5, 0, 1 })
            {
                var cells = new JsMap<string, GridCell>();
                for (var i = 0; i < column.Count; i++) cells.Set(column[i], new(column[i], right ? width - 1 : 0, top + i));
                for (var y = 0; y < stack.Count; y++)
                {
                    var slack = width - stack[y].Count - (Beside(y) ? 1 : 0);
                    var left = (Beside(y) && !right ? 1 : 0) + Js.Round(slack * align);
                    for (var i = 0; i < stack[y].Count; i++) cells.Set(stack[y][i], new(stack[y][i], left + i, y));
                }
                var bands = frames.Select(frame => frame.Wraps.Select(id => cells.Get(id)!).ToList()).ToList();
                var edges = connections.Select(c => (cells.Get(c.Str("from")!)!, cells.Get(c.Str("to")!)!)).ToList();
                var all = cells.Values.ToList();
                (double Score, JsMap<string, GridCell> Positions)? best = null;
                // There are no holes in these rows. A permutation of n members
                // needs at most n - 1 exchanges, so cap the search at one such pass.
                foreach (var score in BandedFrames.ImproveGrid(bands, () => BandedFrames.GridCost(all, edges), boxes.Count - frames.Count))
                {
                    if (best is { } previous && score >= previous.Score) continue;
                    var positions = new JsMap<string, GridCell>();
                    foreach (var c in all) positions.Set(c.Id!, c.Clone());
                    best = (score, positions);
                }
                if (best is { } found) variants.Add(found);
            }
        }
        var gap = Math.Min(14 * RoutingGeometry.READABLE_FRAME_GAP, Js.MaxOf(connections.Select(RoutingGeometry.HorizontalLabelClearance), 96));
        Js.Sort(variants, (a, b) => a.Score - b.Score);
        foreach (var (_, positions) in variants)
            yield return new(BandedFrames.PackGrid(compact, positions, gap, 10 * RoutingGeometry.READABLE_FRAME_GAP));
    }

    // Estimate the spacing available between the outermost card centers.
    // The cards, margins and fonts keep their sizes. The finished composition
    // still needs to pass the actual desktop text and route checks.
    static IEnumerable<FramePlan> FitWidth(JsMap<string, Box> boxes, double width, double limit)
    {
        if (width <= limit)
        {
            yield return new(boxes);
            yield break;
        }
        var centers = boxes.Values.Select(box => box.Cx).ToList();
        var span = Js.MaxOf(centers) - Js.MinOf(centers);
        if (span <= 0) yield break;
        var ratio = 1 - (width - limit) / span;
        if (ratio < 0.74) yield break;
        // Leave a little room for the enclosing frames and rounded titles.
        foreach (var scale in new[] { ratio - 0.01, ratio - 0.04 })
        {
            var moved = new JsMap<string, Box>();
            foreach (var (id, box) in boxes.Entries) moved.Set(id, PlacementCandidates.Move(box, scale * box.Cx - box.Width / 2, box.Y));
            yield return new(moved);
        }
    }

    // A stack of disjoint frames can grow diagonally even when each row
    // fits the reader on its own. Slide rows into a common horizontal span.
    // Keep vertical ranks and try to line up linked cards across rows.
    public static IEnumerable<FramePlan> AlignFrameRows(ArchScene scene, IReadOnlyList<JsonObject> connections, double font)
    {
        var (boxes, viewBox) = (scene.Boxes, scene.ViewBox);
        var rows = FrameRows(boxes, scene.Titles.Boundaries.Select(frame => ((Rect)frame, frame.Wraps.ToList())).ToList());
        if (rows.Count is 0 or > 6 || connections.Any(edge => !boxes.Has(edge.Str("from")!) || !boxes.Has(edge.Str("to")!))) yield break;
        double Limit(double width) => width / viewBox[1] >= DesktopReadability.DECLARED_WIDE_READER_RATIO
            ? DesktopReadability.MaxWideReaderCanvasWidth(font)
            : Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * font / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);
        foreach (var plan in FitWidth(boxes, viewBox[0], Limit(viewBox[0]))) yield return plan;
        if (rows.Count < 2) yield break;
        var width = Js.MaxOf(rows.Select(row => row.Right - row.Left));
        var current = Js.MaxOf(rows.Select(row => row.Right)) - Js.MinOf(rows.Select(row => row.Left));
        var alignedWidth = viewBox[0] - current + width;
        var variants = new List<(JsMap<string, Box> Moved, double Score)>();
        var seen = new HashSet<string>();
        void Add(JsMap<string, Box> moved)
        {
            if (!seen.Add(string.Join(",", moved.Values.Select(b => Js.Num(Js.Round(b.Cx)))))) return;
            var links = connections.Select(edge => (From: moved.Get(edge.Str("from")!)!, To: moved.Get(edge.Str("to")!)!)).ToList();
            // Rank unobstructed approaches first, then horizontal travel and turns.
            // Only the best few rows will be routed and measured in full.
            var score = FrameRowOrder.DirectRouteInterference(moved.Values.ToList(), links, box => box) * 800
                + links.Aggregate(0.0, (s, link) => s + Math.Abs(link.From.Cx - link.To.Cx)
                    + (link.From.Cy != link.To.Cy && link.From.Cx != link.To.Cx ? 108 : 0));
            variants.Add((moved, score));
        }

        foreach (var align in new[] { 0.5, 0, 1 })
        {
            var initial = new JsMap<string, Box>();
            foreach (var row in rows)
            {
                var shift = align * (width - row.Right + row.Left) - row.Left;
                foreach (var id in row.Ids)
                {
                    var box = boxes.Get(id)!;
                    initial.Set(id, PlacementCandidates.Move(box, box.X + shift, box.Y));
                }
            }
            foreach (var flip in new[] { false, true })
            {
                var moved = initial.Clone();
                foreach (var row in rows)
                {
                    if (!flip || row.Ids.Count != 2) continue;
                    var ids = row.Ids.ToList();
                    var u = initial.Get(ids[0])!;
                    var v = initial.Get(ids[1])!;
                    if (u.Cy != v.Cy) continue;
                    moved.Set(ids[0], PlacementCandidates.Move(u, v.Cx - u.Width / 2, u.Y));
                    moved.Set(ids[1], PlacementCandidates.Move(v, u.Cx - v.Width / 2, v.Y));
                }
                Add(moved);
                foreach (var row in rows)
                {
                    if (row.Right - row.Left == width) continue;
                    var x0 = align * (width - row.Right + row.Left);
                    foreach (var edge in connections)
                    {
                        var (from, to) = (edge.Str("from")!, edge.Str("to")!);
                        if (row.Ids.Has(from) == row.Ids.Has(to)) continue;
                        var dx = (moved.Get(to)!.Cx - moved.Get(from)!.Cx) * (row.Ids.Has(from) ? 1 : -1);
                        if (x0 + dx < -16 || x0 + dx + (row.Right - row.Left) > width + 16) continue;
                        var alternative = moved.Clone();
                        foreach (var id in row.Ids)
                        {
                            var b = moved.Get(id)!;
                            alternative.Set(id, PlacementCandidates.Move(b, b.X + dx, b.Y));
                        }
                        Add(alternative);
                    }
                }
            }
        }
        Js.Sort(variants, (a, b) => a.Score - b.Score);
        foreach (var (moved, _) in variants)
            foreach (var plan in FitWidth(moved, alignedWidth, Limit(alignedWidth))) yield return plan;
    }
}
