using System.Numerics;
using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// lane-channels.mjs, the part for layout.mode auto: ranks folded inside their lanes, with the ordinary router or with side channels.
internal static class LaneGrids
{
    const int RunSize = 3;
    const double ColumnGap = 108;

    sealed class Cell(JsonObject node, int col)
    {
        public JsonObject Node { get; } = node;
        public int Col { get; set; } = col;
        public string Id => IdKey(Node["id"]);
        public double Width => Node.Num("width")!.Value;
        public double Height => Node.Num("height")!.Value;
    }

    // Keep semantic ranks and lane membership. Each lane starts left to right,
    // then reverses direction on each new baseline. Only the measured centers change.
    public static void WrapLaneRanks(WorkflowDoc w, ReadableLayout layout, int limit)
    {
        var ranks = layout.ColXs.Length;
        var columns = Math.Min(limit, ranks);
        var width = Js.MaxOf(w.Nodes.Select(node => node.Num("width") ?? double.NaN), layout.NodeW);
        var labelGap = Js.MaxOf(w.Edges.Select(edge => WorkflowLabelWidth(edge.Str("label"), edge) + 40), 72);
        double maximumGap = limit == 3 ? 112 : layout.AutomaticSpacing ? 92 : 72;
        var pitch = width + Math.Min(labelGap, maximumGap);
        var left = layout.LaneX + LaneChannels.ChannelHeadingReserve(w.Lanes) + 36 + width / 2;
        layout.ColXs = [.. layout.ColXs.Select((_, rank) => left + (rank / columns % 2 != 0 ? columns - 1 - rank % columns : rank % columns) * pitch)];
        layout.LaneW = left + (columns - 1) * pitch + width / 2 + 40 - layout.LaneX;
        layout.DefaultViewBoxWidth = layout.LaneX + layout.LaneW + 16;
        layout.CompactLaneWidth = null;
        if (columns == ranks) return;
        var bands = Members(w);
        if (layout.AutomaticSpacing)
        {
            // The fold may fall between lanes. When no lane uses all columns,
            // line up their right edges and reclaim the empty outer column.
            var extents = bands.Select(cards =>
            {
                var xs = cards.Select(node => ColAt(layout.ColXs, Col(node))).ToList();
                return (Cards: cards, Left: Js.MinOf(xs), Right: Js.MaxOf(xs));
            }).ToList();
            var span = Js.MaxOf(extents.Select(band => band.Right - band.Left));
            if (span < (columns - 1) * pitch - 0.001)
            {
                ShiftLaneRanks(layout, extents.Select(band => (band.Cards, left + span - band.Right)));
                layout.LaneW = 2 * (left - layout.LaneX) + span;
                layout.DefaultViewBoxWidth = layout.LaneX + layout.LaneW + 16;
            }
        }
        var nodeOffsets = layout.NodeOffsets = new();
        layout.StackExits = [];
        layout.LaneHeights = [.. bands.Select(members =>
        {
            var rows = new List<(double Rank, List<JsonObject> Nodes, double Height)>();
            foreach (var node in members)
            {
                var rank = Math.Floor(Col(node) / columns);
                if (rows.Count == 0 || rows[^1].Rank != rank || Col(rows[^1].Nodes[^1]) == Col(node)) rows.Add((rank, [], 0));
                var row = rows[^1];
                row.Nodes.Add(node);
                rows[^1] = row with { Height = Math.Max(row.Height, Js.Or(node.Num("height"), node["tag"].Truthy() ? 68 : layout.NodeH)) };
            }
            var height = rows.Aggregate(0.0, (sum, row) => sum + row.Height + 52);
            var y = -height / 2 + 26;
            foreach (var row in rows)
            {
                foreach (var node in row.Nodes) nodeOffsets.Set(IdKey(node["id"]), y + row.Height / 2);
                y += row.Height + 52;
            }
            return layout.LaneTitleH + Math.Max(74, height);
        })];
    }

    // The cards of each lane in rank order.
    static List<List<JsonObject>> Members(WorkflowDoc w) => [.. w.Lanes.Select(lane =>
    {
        var members = w.Nodes.Where(node => StrictEquals(node["lane"], lane["id"])).ToList();
        Js.Sort(members, (a, b) => Col(a) - Col(b));
        return members;
    })];

    // Give successive lanes a common handoff column. One spare column lets
    // a short run continue to the right after a three-card run. Longer paths
    // fold back only at a row boundary. The ordinary router can use facing
    // ports for the aligned steps and still find outside paths for bypasses.
    static List<double> PhaseColumns(WorkflowDoc w, ReadableLayout layout, List<List<List<Cell>>> rows,
        (JsMap<JsonObject, PhaseSpan> PhaseSpans, JsMap<double, JsonObject> PhaseFor, double Width) key, double header, WorkflowWidths cardWidths)
    {
        var spine = w.MainPath.AsArrayOrEmpty().Select(IdKey).ToHashSet(StringComparer.Ordinal);
        var widths = new List<double>();   // a column without cards stays NaN, as a hole of upstream's array adds up to
        var handoff = 0;
        layout.PhaseSpans = key.PhaseSpans;
        layout.PhaseStarts = new();
        foreach (var line in rows.SelectMany(lines => lines))
        {
            var first = line.FindIndex(cell => spine.Contains(cell.Id));
            var start = first < 0 ? 0 : Math.Max(0, Math.Min(handoff - first, RunSize + 1 - line.Count));
            if (key.PhaseFor.Get(Col(line[0].Node)) is { } phase) layout.PhaseStarts.Set(line[0].Id, phase);
            foreach (var cell in line)
            {
                cell.Col += start;
                while (widths.Count <= cell.Col) widths.Add(double.NaN);
                widths[cell.Col] = double.IsNaN(widths[cell.Col]) ? cell.Width : Math.Max(widths[cell.Col], cell.Width);
                if (spine.Contains(cell.Id)) handoff = cell.Col;
            }
        }
        var labelWidth = Js.MaxOf(key.PhaseSpans.Values.Select(span => span.Width), header);
        layout.PhaseLabelX = layout.LaneX + labelWidth / 2;
        var left = layout.LaneX + labelWidth + 16;
        // Spend spare margin on the label stations while keeping room for
        // the last card's 32px inset and the 16px outer margin.
        var spare = WorkflowCards.SublabelCanvasLimit - left - 48 - widths.Where(width => !double.IsNaN(width)).Sum();
        var gap = Math.Max(72, Math.Min(ColumnGap, Math.Floor(spare / Math.Max(1, widths.Count - 1))));
        var centers = widths.Select(width =>
        {
            if (double.IsNaN(width)) return double.NaN;
            var center = left + width / 2;
            left += width + gap;
            return center;
        }).ToList();
        layout.LaneW = Math.Max(key.Width, centers[^1] + widths[^1] / 2 + 32 - layout.LaneX);
        foreach (var cell in rows.SelectMany(lines => lines).SelectMany(line => line))
        {
            layout.ColXs[(int)Col(cell.Node)] = centers[cell.Col];
            // Ranks can share a physical column after folding. Remeasure the
            // narrower cards at that column's width, retaining their row height.
            if (!layout.AutomaticSpacing || cell.Width >= widths[cell.Col]) continue;
            var open = cell.Node.DeepClone().AsObject();
            open.Remove("height");
            var card = WorkflowCards.MeasureSemanticCard(open, cardWidths, "all", widths[cell.Col]);
            cell.Node["width"] = card.Num("width");
            cardWidths.SetCard(cell.Node, cardWidths.Card(card)!);
        }
        return centers;
    }

    // Read ranks within their own lane. A global modulo would leave holes
    // where a different lane owns a rank. Rows have independent heights and
    // alternate direction so a turn stays on the same side of the lane.
    static List<List<List<Cell>>> GridRows(WorkflowDoc w, int size, JsMap<double, JsonObject>? phaseFor = null) => [.. Members(w).Select(members =>
    {
        var lines = new List<List<Cell>>();
        foreach (var node in members)
        {
            if (lines.Count == 0 || lines[^1].Count == size
                || (phaseFor is not null && phaseFor.Get(Col(lines[^1][0].Node)) != phaseFor.Get(Col(node)))) lines.Add([]);
            var row = lines[^1];
            var reverse = phaseFor is null && lines.Count % 2 == 0;
            row.Add(new(node, reverse ? size - row.Count - 1 : row.Count));
        }
        return lines;
    })];

    // Mirror at most one row of independent exits. Count every incoming link
    // against the actual folded columns, never the author's logical ranks.
    public static JsMap<string, int>? AlignedExitColumns(RenderContext ctx, WorkflowDoc w)
    {
        if (!w.Auto || w.Meta["viewBox"].Truthy() || w.Lanes.Count < 2
            || w.Groups is { Count: > 0 } || w.Phases is { Count: > 0 } || !WorkflowCompiler.UnpinnedWorkflowEdges(w.Edges)) return null;
        var ranked = w.Spread();
        ranked.Nodes = SemanticPlacement.RankWorkflow(ctx, w);
        var incoming = new JsMap<string, List<string>>();
        foreach (var node in w.Nodes) incoming.Set(IdKey(node["id"]), []);
        var pinned = w.MainPath.AsArrayOrEmpty().Select(IdKey).ToHashSet(StringComparer.Ordinal);
        foreach (var edge in w.Edges)
        {
            pinned.Add(IdKey(edge["from"]));
            if (edge.Str("role") is "return" or "main") pinned.Add(IdKey(edge["to"]));
            incoming.Get(IdKey(edge["to"]))!.Add(IdKey(edge["from"]));
        }
        var upstream = new JsMap<string, int>();
        JsMap<string, int>? best = null;
        var saved = 0;
        foreach (var lines in GridRows(ranked, RunSize))
        {
            foreach (var line in lines)
            {
                if (line.Count < 2 || line.Any(cell => pinned.Contains(cell.Id) || incoming.Get(cell.Id)!.Count == 0
                    || incoming.Get(cell.Id)!.Any(from => !upstream.Has(from)))) continue;
                var gain = 0;
                var reversed = new JsMap<string, int>();
                for (var i = 0; i < line.Count; i++)
                {
                    var next = line[line.Count - 1 - i].Col;
                    reversed.Set(line[i].Id, next);
                    foreach (var source in incoming.Get(line[i].Id)!.Select(upstream.Get)) gain += Math.Abs(source - line[i].Col) - Math.Abs(source - next);
                }
                if (gain <= saved) continue;
                (best, saved) = (reversed, gain);
            }
            foreach (var cell in lines.SelectMany(line => line)) upstream.Set(cell.Id, cell.Col);
        }
        return best;
    }

    public static void LaneGrid(WorkflowDoc w, ReadableLayout layout, string mode, JsMap<string, int>? exitColumns, WorkflowWidths cardWidths)
    {
        var columns = mode == "columns";
        var compact = mode == "compact";
        var native = LaneChannels.UsesNativeGridRoutes(mode);
        var phased = mode == "phases";
        var key = phased ? LaneChannels.PhaseKey(w.Phases!, layout.ColXs.Length, layout.LaneX) : default;
        var size = columns || compact || mode == "staggered" ? 1 : native ? RunSize : 2;
        var rows = GridRows(w, size, phased ? key.PhaseFor : null);
        var width = Js.MaxOf(w.Nodes.Select(node => node.Num("width") ?? double.NaN));
        var header = LaneChannels.ChannelHeadingReserve(w.Lanes) + 24;
        var start = layout.LaneX;
        List<double> centers;
        double gap = 0;
        if (phased)
        {
            centers = PhaseColumns(w, layout, rows, key, header, cardWidths);
            // The first column already reserves the full lane and phase titles.
            // These lanes need no second heading strip above the cards.
            if (layout.AutomaticSpacing)
            {
                layout.LaneTitleH = 0;
                var shift = (layout.LaneW - key.Width) / 2;
                foreach (var span in key.PhaseSpans.Values)
                {
                    span.X += shift;
                    span.Cx += shift;
                }
            }
        }
        else if (columns)
        {
            var cell = Math.Max(header, width + 48);
            var lanes = ById(w.Nodes);
            var handoffs = w.Edges.Where(edge => edge["label"].Truthy()
                && !StrictEquals(lanes.Get(IdKey(edge["from"]))?["lane"], lanes.Get(IdKey(edge["to"]))?["lane"]));
            var gutter = layout.AutomaticSpacing
                ? Js.MaxOf(handoffs.Select(edge => Math.Ceiling(WorkflowLabelWidth(edge.Str("label"), edge) + 2 * LaneLabelGap)), 60) : 60;
            var pitch = cell + gutter;
            var frames = layout.ColumnFrames = new();
            for (var i = 0; i < w.Lanes.Count; i++) frames.Set(IdKey(w.Lanes[i]["id"]), (start + i * pitch, cell));
            layout.LaneW = pitch * w.Lanes.Count - gutter;
            centers = [.. w.Lanes.Select(lane => frames.Get(IdKey(lane["id"])).X + cell / 2)];
        }
        else if (native)
        {
            var inset = layout.AutomaticSpacing ? Js.Round((header + 32) / 2) : header;
            var room = (WorkflowCards.SublabelCanvasLimit - start - 16 - 2 * inset - RunSize * width) / (RunSize - 1);
            var captions = w.Edges.Where(edge => edge["label"].Truthy()).Select(edge => WorkflowLabelWidth(edge.Str("label"), edge) + 2 * InlineLabelInset);
            var spacing = layout.AutomaticSpacing
                ? Math.Max(ColumnGap, Math.Min(Math.Floor(room), Math.Ceiling(Js.MaxOf(captions)))) : ColumnGap;
            centers = [.. Enumerable.Range(0, RunSize).Select(i => start + inset + width / 2 + i * (width + spacing))];
            layout.LaneW = centers[^1] + width / 2 + (layout.AutomaticSpacing ? inset : 32) - start;
        }
        else
        {
            if (mode != "serpentine") BalanceBands(rows, w, mode);
            if (compact)
            {
                // Consecutive ranks assigned to opposite faces can share a row.
                // Their vertical order relative to all other cards is unchanged.
                foreach (var lines in rows)
                {
                    for (var i = 0; i < lines.Count - 1; i++)
                    {
                        if (lines[i][0].Col == lines[i + 1][0].Col) continue;
                        lines[i].AddRange(lines[i + 1]);
                        lines.RemoveAt(i + 1);
                    }
                }
            }
            List<JsonObject>[] banks = [[], []];
            foreach (var cell in rows.SelectMany(lines => lines).SelectMany(line => line)) banks[cell.Col].Add(cell.Node);
            var plan = LaneChannels.Paired(banks, w.Edges, edge => LaneChannels.ChannelStation(edge, 16), SharedRail.Left);
            layout.Channels = plan.Channels;
            gap = plan.Gap;
            var first = start + header + plan.Extents[0] + width / 2;
            centers = [first, first + width + plan.Gap];
            layout.LaneW = centers[1] + width / 2 + plan.Extents[1] - start;
        }
        layout.DefaultViewBoxWidth = start + layout.LaneW + 16;
        layout.CompactLaneWidth = null;
        var gridCenters = layout.GridCenters = new();
        var rankCenters = new JsMap<double, double>();
        var spacious = phased && layout.AutomaticSpacing;
        layout.LaneHeights = [.. rows.Select((lines, i) =>
        {
            var inset = spacious ? WorkflowLaneInset(w.Lanes[i]) : 0;
            var top = layout.LaneTitleH + (spacious ? inset : phased ? 10 : 24);
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                if (index > 0) top += 48;
                var height = Js.MaxOf(line.Select(cell => cell.Height));
                var offset = native ? 0 : RowOffset(line, layout.Channels!);
                foreach (var cell in line)
                {
                    var shift = Math.Max(0, cell.Col != 0 ? offset : -offset);
                    var column = columns ? i : exitColumns is not null && exitColumns.Has(cell.Id) ? exitColumns.Get(cell.Id) : cell.Col;
                    if (native && layout.AutomaticSpacing && !phased && !rankCenters.Has(Col(cell.Node))) rankCenters.Set(Col(cell.Node), centers[column]);
                    gridCenters.Set(cell.Id, new(centers[column], top + height / 2 + shift));
                }
                top += height + Math.Abs(offset);
            }
            return Math.Max(layout.LaneTitleH + 74, top + (spacious ? inset : phased ? 12 : 32));
        })];
        if (rankCenters.Count > 0) layout.ColXs = [.. layout.ColXs.Select((x, i) => rankCenters.Has(i) ? rankCenters.Get(i) : x)];
        if (columns)
        {
            var tallest = Js.MaxOf(layout.LaneHeights);
            layout.LaneHeights = [.. layout.LaneHeights.Select(_ => tallest)];
        }
        if (gap == 0) return;
        var baselines = new JsMap<string, double>();
        double y = 0;
        for (var index = 0; index < rows.Count; index++)
        {
            foreach (var cell in rows[index].SelectMany(line => line)) baselines.Set(cell.Id, y + gridCenters.Get(cell.Id).Y);
            y += layout.LaneHeights[index] + layout.LaneGap;
        }
        SideChannels.RefineTracks(layout.Channels!, gap, baselines.Get);
    }

    // Avoid a tiny middle jog when ports on the same baseline almost align.
    // Reserve the extra height before placing the next row.
    static double RowOffset(List<Cell> line, JsMap<JsonObject, ChannelTrack> tracks)
    {
        if (line.Count != 2) return 0;
        var (left, right) = line[0].Col <= line[1].Col ? (line[0].Id, line[1].Id) : (line[1].Id, line[0].Id);
        var gaps = new List<double>();
        foreach (var track in tracks.Values)
        {
            if (track.From == left && track.To == right) gaps.Add(track.End - track.Start);
            if (track.From == right && track.To == left) gaps.Add(track.Start - track.End);
        }
        for (var offset = 0; ; offset += 2)
        {
            foreach (var dy in (int[])[offset, -offset]) if (gaps.All(gap => Math.Abs(gap + dy) >= 20)) return dy;
        }
    }

    // Each whole lane can be mirrored independently. Order inversions
    // between banks and interleaved intervals on outer rails lower-bound
    // the number of intersections, regardless of the eventual card sizes.
    static void BalanceBands(List<List<List<Cell>>> rows, WorkflowDoc w, string mode)
    {
        var positions = new JsMap<string, (Cell Cell, int Index)>();
        var lineIndex = 0;
        foreach (var line in rows.SelectMany(lines => lines))
        {
            foreach (var cell in line) positions.Set(cell.Id, (cell, lineIndex));
            lineIndex++;
        }
        if (w.Edges.Any(edge => !positions.Has(IdKey(edge["from"])) || !positions.Has(IdKey(edge["to"])))) return;
        var pairs = w.Edges.Select(edge => (A: positions.Get(IdKey(edge["from"])), B: positions.Get(IdKey(edge["to"])))).ToList();
        int Cost()
        {
            List<(int X, int Y)>[] rails = [[], [], []];
            var value = 0;
            foreach (var (a, b) in pairs)
            {
                var cross = a.Cell.Col != b.Cell.Col;
                var (x, y) = (cross ? a.Cell.Col != 0 : a.Index > b.Index) ? (b.Index, a.Index) : (a.Index, b.Index);
                var rail = rails[cross ? 2 : a.Cell.Col];
                foreach (var (u, v) in rail)
                {
                    if (cross ? (x - u) * (y - v) < 0 : (x < u && u < y && y < v) || (u < x && x < v && v < y)) value += 100;
                }
                if (cross) value += Math.Abs(x - y);
                rail.Add((x, y));
            }
            return value;
        }
        static void Flip(List<List<Cell>> lane)
        {
            foreach (var cell in lane.SelectMany(line => line)) cell.Col = 1 - cell.Col;
        }
        var best = Cost();
        if (mode == "compact")
        {
            // Only change faces. Lane positions encode the author's reading order.
            int PackedCost()
            {
                var count = 0;
                foreach (var lane in rows)
                {
                    for (var i = 0; i + 1 < lane.Count; i++)
                    {
                        if (lane[i][0].Col == lane[i + 1][0].Col) continue;
                        count++;
                        i++;
                    }
                }
                return Cost() - 4 * count;
            }
            var score = PackedCost();
            for (var sweep = 0; sweep < 3; sweep++)
            {
                foreach (var line in rows.SelectMany(lines => lines))
                {
                    line[0].Col = 1 - line[0].Col;
                    var next = PackedCost();
                    if (next < score) score = next;
                    else line[0].Col = 1 - line[0].Col;
                }
            }
            return;
        }
        if (mode == "directions" && rows.Count <= 9)
        {
            // Global reflection has the same intersections. Fix lane one and
            // walk the other orientations in Gray-code order, one flip per step.
            int mask = 0, winner = 0;
            for (var i = 1; i < 1 << (rows.Count - 1); i++)
            {
                var next = i ^ (i >> 1);
                Flip(rows[1 + BitOperations.Log2((uint)(next ^ mask))]);
                mask = next;
                var score = Cost();
                if (score < best) (winner, best) = (mask, score);
            }
            for (var j = 1; j < rows.Count; j++) if (((mask ^ winner) & (1 << (j - 1))) != 0) Flip(rows[j]);
            return;
        }
        var order = rows.ToList();
        for (var sweep = 0; sweep < 3; sweep++)
        {
            foreach (var lane in order)
            {
                Flip(lane);
                var score = Cost();
                if (score < best) best = score;
                else Flip(lane);
            }
            order.Reverse();
        }
    }

    // Multiple actors can share one semantic rank. Fan those handoffs out
    // horizontally inside their own rank when a later actor is above an
    // earlier one. Keep all lane, phase and group memberships unchanged.
    public static void StepMainPath(WorkflowDoc w, ReadableLayout layout, double pitch)
    {
        // Folded rows already place the spine independently in each lane.
        // Moving those centers again can close a handoff or undo the fold.
        if (layout.SpineOffsets is not null) return;
        var nodes = ById(w.Nodes);
        var ranks = new JsMap<double, List<string>>();
        foreach (var id in w.MainPath.AsArrayOrEmpty().Select(IdKey))
        {
            var col = nodes.Get(id) is { } node ? Col(node) : double.NaN;
            if (!ranks.Has(col)) ranks.Set(col, []);
            ranks.Get(col)!.Add(id);
        }
        layout.SpineOffsets = new();
        foreach (var ids in ranks.Values)
        {
            var gap = Math.Min(pitch, 96 / Math.Max(1.0, ids.Count - 1));
            for (var i = 0; i < ids.Count; i++) layout.SpineOffsets.Set(ids[i], Js.Round((i - (ids.Count - 1) / 2.0) * gap));
        }
    }
}
