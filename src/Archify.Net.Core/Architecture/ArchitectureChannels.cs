using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-channels.mjs at v3.5.0: wrapped cards in one stack or two facing banks, with every relationship on a side
// channel of its own.
static class ArchitectureChannels
{
    // A wide natural layout can require larger source fonts than the cards
    // actually have room for. Measure before emitting the desktop reader SVG.
    public static bool NeedsTextChannels(ArchScene scene)
    {
        var fonts = ArchitectureReading.Fonts(scene.ViewBox, false)!;
        return scene.Boxes.Values.Any(card =>
        {
            var rows = 1 + (card.Source["sublabel"].Truthy() ? 1 : 0) + (card.Source["tag"].Truthy() ? 1 : 0);
            return fonts.Title * 1.45 + (rows - 1) * fonts.Detail * 1.45 + 8 > card.Height
                || TextFit.MinimumNodeTextWidth(card.Source.Str("sublabel"), 6) > card.Width - 8;
        });
    }

    // Keep boundary members contiguous (inner groups first), leaving a
    // separate title strip wherever two neighbouring groups meet.
    static List<JsonObject> GroupFrames(List<JsonObject> components, List<HashSet<string>> frames)
    {
        var cards = components.ToList();
        var inner = frames.ToList();
        Js.Sort(inner, (a, b) => a.Count - b.Count);
        foreach (var ids in inner)
        {
            var members = cards.Where(c => ids.Contains(c.Str("id")!)).ToList();
            var index = cards.IndexOf(members[0]);
            foreach (var member in members) cards.Remove(member);
            cards.InsertRange(index, members);
        }
        return cards;
    }

    // Score interleaving intervals in either outer rail and inversions
    // between the two banks. Keep the cut fixed, including bank sizes.
    static double ArrangeBanks(List<Box> cards, int cut, List<JsonObject> edges, List<HashSet<string>> frames, bool sweepRanks = false)
    {
        var index = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        for (var i = 0; i < cards.Count; i++) index[cards[i].Id] = i;
        var pairs = edges.Select(e => (A: index[e.Str("from")!], B: index[e.Str("to")!])).ToList();
        var order = Enumerable.Range(0, cards.Count).ToArray();
        double Cost()
        {
            List<(int U, int V)>[] rails = [[], [], []];
            double total = 0;
            foreach (var (a, b) in pairs)
            {
                var (x, y) = (Math.Min(order[a], order[b]), Math.Max(order[a], order[b]));
                var rail = y < cut ? 0 : x >= cut ? 1 : 2;
                foreach (var (u, v) in rails[rail])
                    if (rail == 2 ? (x - u) * (y - v) < 0 : (x < u && u < y && y < v) || (u < x && x < v && v < y)) total += 100;
                rails[rail].Add((x, y));
                total += rail == 2 ? Math.Abs(x - (y - cut)) + 1 : y - x;
            }
            return total;
        }
        var membership = cards.Select(c => string.Concat(frames.Select(f => f.Contains(c.Id) ? '1' : '0'))).ToList();
        var best = Cost();
        if (sweepRanks)
        {
            // Sweep both banks, retaining only improvements. Equal frame signatures
            // allow siblings to move without enclosing a non-member.
            var neighbors = cards.Select(_ => new List<int>()).ToList();
            foreach (var (a, b) in pairs)
            {
                neighbors[a].Add(b);
                neighbors[b].Add(a);
            }
            int Local(int x) => x < cut ? x : x - cut;
            foreach (var side in new[] { 0, 1, 1, 0 })
            {
                var groups = new JsMap<string, List<int>>();
                for (var i = 0; i < order.Length; i++)
                {
                    if ((order[i] >= cut ? 1 : 0) != side) continue;
                    if (!groups.Has(membership[i])) groups.Set(membership[i], []);
                    groups.Get(membership[i])!.Add(i);
                }
                foreach (var members in groups.Values)
                {
                    var previous = order.ToArray();
                    var slots = members.Select(i => order[i]).Order().ToList();
                    double Center(int i) => neighbors[i].Count > 0
                        ? neighbors[i].Aggregate(0.0, (sum, j) => sum + Local(order[j])) / neighbors[i].Count : Local(order[i]);
                    Js.Sort(members, (a, b) => Center(a) - Center(b));
                    for (var j = 0; j < members.Count; j++) order[members[j]] = slots[j];
                    var score = Cost();
                    if (score < best) best = score;
                    else previous.CopyTo(order, 0);
                }
            }
        }
        for (var sweep = 0; sweep < 3; sweep++)
        {
            var before = best;
            for (var i = 0; i < cards.Count; i++)
            {
                for (var j = i + 1; j < cards.Count; j++)
                {
                    if (membership[i] != membership[j]) continue;
                    (order[i], order[j]) = (order[j], order[i]);
                    var score = Cost();
                    if (score < best) best = score;
                    else (order[i], order[j]) = (order[j], order[i]);
                }
            }
            if (before == best) break;
        }
        var original = cards.ToList();
        for (var i = 0; i < order.Length; i++) cards[order[i]] = original[i];
        return best;
    }

    // Label stations occupy the row, not the card. Fold the outermost ports
    // around the corners in order so their short vertical stems never cross.
    public static double FitPorts(Box box, IEnumerable<ChannelTrack> channels, bool framed, double margin = 8)
    {
        var height = box.Height;
        var groups = new JsMap<int, List<(ChannelTrack Track, bool Start, int Sign, int Direction, double Offset)>>();
        foreach (var track in channels)
        {
            if (track.From != box.Id && track.To != box.Id) continue;
            var start = track.From == box.Id;
            var at = start ? track.Start : track.End;
            if (Math.Abs(at) <= box.Height / 2 - margin) continue;
            var sign = !start && track.Across ? -track.Sign : track.Sign;
            var direction = Math.Sign(at);
            var corner = sign * 2 + direction;
            if (!groups.Has(corner)) groups.Set(corner, []);
            groups.Get(corner)!.Add((track, start, sign, direction, Math.Abs(at)));
        }
        foreach (var ports in groups.Values)
        {
            Js.Sort(ports, (a, b) => a.Offset - b.Offset);
            var shift = Math.Max(0, box.Height / 2 + (framed ? 40 : 20) - ports[0].Offset);
            var pitch = Math.Min(22, (box.Width / 2 - 7) / ports.Count);
            for (var i = 0; i < ports.Count; i++)
            {
                var (track, start, sign, direction, offset) = ports[i];
                var corner = new ChannelCorner(box.Cx + sign * (box.Width / 2 - pitch * (i + 1)), direction);
                if (start) (track.Start, track.StartCorner) = (direction * (offset + shift), corner);
                else (track.End, track.EndCorner) = (direction * (offset + shift), corner);
                var label = track.LabelAtEnd != start;
                height = Math.Max(height, 2 * (offset + shift) + (label ? track.Height : 0) + 12);
            }
        }
        return height;
    }

    static string AttachCorner(List<Pt> points, Box box, ChannelCorner corner, bool start)
    {
        var (x, direction) = corner;
        var tip = new Pt(x, box.Cy + direction * box.Height / 2);
        if (start)
        {
            points[0] = points[0] with { X = x };
            points.Insert(0, tip);
        }
        else
        {
            points[^1] = points[^1] with { X = x };
            points.Add(tip);
        }
        return direction > 0 ? "bottom" : "top";
    }

    // Slide a whole bank, preserving local order and label clearance. An
    // inter-bank jog either disappears or needs room for two rounded bends.
    // `signOf` overrides the side a track counts on (dependency-columns.mjs alignColumn).
    public static double BankShift(JsMap<string, Box> boxes, IEnumerable<ChannelTrack> channels, double shiftCost = 2, Func<ChannelTrack, int>? signOf = null)
    {
        var deltas = channels.Where(track => track.Across).Select(track => (signOf?.Invoke(track) ?? track.Sign)
            * (boxes.Get(track.From)!.Cy + track.Start - boxes.Get(track.To)!.Cy - track.End)).ToList();
        double shift = 0;
        var best = double.PositiveInfinity;
        foreach (var step in deltas.SelectMany(d => new[] { d, d - 16, d + 16 }).Prepend(0))
        {
            if (Math.Abs(step) > 100) continue;
            var spans = deltas.Select(d => Math.Abs(d - step)).ToList();
            if (spans.Any(d => d != 0 && d < 16)) continue;
            var cost = Math.Abs(step) * shiftCost + spans.Aggregate(0.0, (sum, d) => sum + (d != 0 ? 64 + d : 0));
            if (cost < best) (shift, best) = (step, cost);
        }
        return shift;
    }

    static bool WholeFrames(List<HashSet<string>> frames, HashSet<string> left) =>
        !frames.Any(f => f.Any(left.Contains) && f.Any(id => !left.Contains(id)));

    // `compose` is resolveConnectionComposition; `compact` None is upstream's false.
    public static (ArchScene Next, RouteSource Candidate)? TextChannels(List<JsonObject> components, List<JsonObject> connections,
        List<JsonObject> boundaries, Func<JsMap<string, Box>, Func<JsonObject, RoutedPath?>, ArchScene> compose,
        Func<JsonObject, ResolvedBrand?> brandOf, bool paired, SharedRail compact, bool ordered, bool tight)
    {
        var compacted = compact != SharedRail.None;
        var frames = boundaries.Select(f => f["wraps"].AsArrayOrEmpty().Select(id => id.Str0()!).ToHashSet()).ToList();
        // Keep primary titles to three baselines. Include the icon rail when
        // growing the card, reserving the rest of the width for both channels.
        var width = paired ? LayeredText.TierWidth(components, compacted ? 216 : 248) : 340;
        var depth = components.Aggregate(0, (most, c) => Math.Max(most, frames.Count(f => f.Contains(c.Str("id")!))));
        double inset = depth * 36;
        var cards = GroupFrames(components, frames).Select(c => new Box { Id = c.Str("id")!, Source = c, Width = width, Brand = brandOf(c) }).ToList();
        var boxes = new JsMap<string, Box>();
        foreach (var card in cards) boxes.Set(card.Id, card);
        // Validation reports a repeated id later.
        var degree = cards.DistinctBy(c => c.Id).ToDictionary(c => c.Id, c => connections.Count(e => e.Str("from") == c.Id || e.Str("to") == c.Id));
        double stationUnits = paired ? 16 : depth > 0 ? 22 : 28;
        ChannelMeasure Measure(JsonObject edge)
        {
            var parts = WrappedLines.StationLines(edge.Str("label") ?? "", stationUnits);
            var text = Math.Ceiling(parts.Aggregate(0.0, (most, line) => Math.Max(most, TextFit.MinimumNodeTextWidth(line, 11) * 1.05)));
            double height = parts.Count * 16 + 6;
            var mask = Math.Max(Math.Max(text + 16, 2 * height), parts.Count > 1 ? 112 : 0);
            // Put local captions by the less crowded end. The rails between
            // banks have their own shared reservation and choose a side together.
            return new(mask + inset + ChangeMarks.ChangeEdgeLabelExtraWidth(edge), height, parts, LabelPitch: height + 6, PortPitch: 15,
                LabelAtEnd: degree[edge.Str("to")!] < degree[edge.Str("from")!]);
        }
        // Do not split a frame across banks. Prefer a cut that balances the
        // banks while keeping as many links as possible within each bank.
        var cut = cards.Count;
        if (paired)
        {
            var best = double.PositiveInfinity;
            // A large middle frame can prevent every prefix cut. Consider
            // moving each whole frame to the first bank as well.
            List<Box>? order = null;
            var cuts = new List<(List<Box> Sequence, int I, double Cost)>();
            var starts = new List<List<Box>> { cards };
            foreach (var ids in frames)
            {
                var sequence = cards.ToList();
                Js.Sort(sequence, (a, b) => (ids.Contains(b.Id) ? 1 : 0) - (ids.Contains(a.Id) ? 1 : 0));
                starts.Add(sequence);
            }
            foreach (var sequence in starts)
            {
                for (var i = (cards.Count + 2) / 3; i <= cards.Count * 2 / 3.0; i++)
                {
                    var left = sequence.Take(i).Select(c => c.Id).ToHashSet();
                    if (!WholeFrames(frames, left)) continue;
                    double cost = Math.Abs(2 * i - cards.Count) + connections.Count(e => left.Contains(e.Str("from")!) != left.Contains(e.Str("to")!));
                    if (ordered) cuts.Add((sequence, i, cost));
                    if (cost < best) (cut, best, order) = (i, cost, sequence);
                }
            }
            if (order is null) return null;
            if (ordered)
            {
                // A balanced prefix with few links across it can still interleave
                // most local routes. Compare a bounded set of whole-frame cuts.
                var lowest = double.PositiveInfinity;
                Js.Sort(cuts, (a, b) => a.Cost - b.Cost);
                foreach (var (sequence, i, cost) in cuts.Take(6))
                {
                    var trial = sequence.ToList();
                    var score = ArrangeBanks(trial, i, connections, frames, true) + cost;
                    if (score < lowest) (lowest, cut, order) = (score, i, trial);
                }
            }
            cards = order.ToList();
            if (!ordered && frames.Count == 0) ArrangeBanks(cards, cut, connections, []);
        }
        List<Box>[] banks = [cards[..cut], cards[cut..]];
        var plan = paired ? SideChannels.Paired(banks, connections, Measure, compact, ordered, tight)
            : SideChannels.Side(cards, connections, Measure);
        var channels = plan.Channels;
        // Only pay for frame rims at a boundary change. Siblings can
        // share the same frame without repeating its title clearance.
        double RowGap(Box a, Box? b)
        {
            if (!tight) return (compacted ? 24 : 36) + 2 * inset;
            return 28 + frames.Count(f => f.Contains(a.Id) != (b is not null && f.Contains(b.Id))) * 36;
        }
        var top = 36 + inset;
        var heights = new Dictionary<Box, double>();
        for (var index = 0; index < cards.Count; index++)
        {
            var box = cards[index];
            if (index == cut) top = 52 + inset;
            var reserved = box.Height;
            box.Height = LayeredText.CardHeight(box.Source);
            if (!LayeredText.StackCardRows(box, 14)) return null;
            box.X = Math.Max(plan.Extents[0], inset) + 24 + (index < cut ? 0 : width + plan.Gap);
            box.Cx = box.X + box.Width / 2;
            var height = Math.Max(reserved, FitPorts(box, channels.Values, inset != 0));
            heights[box] = height;
            if (compacted) continue;
            box.Cy = top + height / 2;
            box.Y = box.Cy - box.Height / 2;
            top += height + RowGap(box, index + 1 < cards.Count ? cards[index + 1] : null);
        }
        if (compacted)
        {
            // Align opposite cards into rows, leaving staggered port baselines.
            var y = 36 + inset;
            for (var i = 0; i < Math.Max(banks[0].Count, banks[1].Count); i++)
            {
                var full = banks.Where(bank => i < bank.Count).ToList();
                var height = full.Max(bank => heights[bank[i]]);
                for (var j = 0; j < full.Count; j++)
                {
                    var box = full[j][i];
                    box.Cy = y + j * 20 + height / 2;
                    box.Y = box.Cy - box.Height / 2;
                }
                y += height + full.Max(bank => RowGap(bank[i], i + 1 < bank.Count ? bank[i + 1] : null));
            }
            var bottoms = banks.Select(bank => bank[^1].Cy + heights[bank[^1]] / 2).ToList();
            for (var i = 0; i < banks.Length; i++)
            {
                var delta = Math.Floor((bottoms.Max() - bottoms[i]) / 2);
                foreach (var box in banks[i]) Lower(box, delta);
            }
        }
        if (paired)
        {
            var shift = BankShift(boxes, channels.Values);
            foreach (var box in banks[shift > 0 ? 1 : 0]) Lower(box, Math.Abs(shift));
        }
        if (ordered) SideChannels.RefineTracks(channels, plan.Gap, id => boxes.Get(id)!.Cy);
        var router = ChannelPaths(channels, boxes, inset);
        var next = compose(boxes, router.PathFor);
        var fonts = ArchitectureReading.Fonts(next.ViewBox, false)!;
        return fonts.Title <= 14 && fonts.Detail <= 11 ? (next with { ChannelFont = 11 }, router) : null;
    }

    // `box.y += delta; box.cy += delta`.
    public static void Lower(Box box, double delta)
    {
        var cy = box.Cy + delta;
        box.Y += delta;
        box.Cy = cy;
    }

    // A caption in place: `{ ...label, x, y, lx, ly }`.
    public static LabelRect Station(JsonObject edge, IReadOnlyList<string>? parts, double x, double y, double width, double height, double lx, double ly) => new()
    {
        Relation = edge, Label = edge.Str("label"), Lines = parts, Width = width, Height = height, X = x, Y = y, Lx = lx, Ly = ly, CaptionBox = true,
    };

    // A finished path and the card sides it leaves and enters by.
    public sealed record SidedPath(RoutedPath Path, string Side, string ToSide);

    public static RouteSource ChannelPaths(JsMap<JsonObject, ChannelTrack> channels, JsMap<string, Box> boxes, double inset,
        JsMap<JsonObject, SidedPath>? paths = null)
    {
        paths ??= new();
        foreach (var (edge, track) in channels.Entries)
        {
            var (from, to) = (boxes.Get(track.From)!, boxes.Get(track.To)!);
            var route = SideChannels.Route(track, from, to);
            var (points, label) = (route.Points, route.Label);
            if (track.Across && points[0].Y == points[^1].Y) points.RemoveRange(1, 2);
            if (inset != 0)
            {
                // Station reservation includes the frame rim. Keep the actual
                // opaque caption entirely outside it.
                label.Width -= inset;
                label.Lx += (track.LabelAtEnd && track.Across ? -track.Sign : track.Sign) * inset / 2;
                label.X = label.Lx!.Value - label.Width / 2;
            }
            var side = track.StartCorner is { } first ? AttachCorner(points, from, first, true) : route.FromSide!;
            var end = track.EndCorner is { } last ? AttachCorner(points, to, last, false) : route.ToSide!;
            var station = Station(edge, label.Parts, label.X, label.Y, label.Width, label.Height, label.Lx!.Value, label.Ly!.Value);
            paths.Set(edge, new(new(ConnectorStyle.ConnectorPath(points), points, Station: station), side, end));
        }
        return new(edge => paths.Get(edge)!.Path, (edge, end) => end == "target" ? paths.Get(edge)!.ToSide : paths.Get(edge)!.Side);
    }
}
