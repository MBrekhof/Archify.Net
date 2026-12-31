using System.Text.Json.Nodes;

namespace Archify.Net;

public sealed record StackPlan(JsMap<JsonObject, ChannelPath> Paths, double ContentRight, double ContentBottom);

// stacked-routes.mjs at v3.5.0: all cards in one column, every route in the channels beside it.
public static class StackedRoutes
{
    // Insert secondary nodes without changing the primary reading order.
    // Prefer positions that keep mutually interleaved spans on opposite pages.
    static List<string> OrderStack(IReadOnlyList<string> spine, IReadOnlyList<Box> nodes, List<JsonObject> edges)
    {
        var order = spine.ToList();
        int Neighbours(string id) => edges.Count(e => e.Str("from") == id || e.Str("to") == id);
        var pending = nodes.Select(n => n.Id).Where(id => !order.Contains(id)).ToList();
        Js.Sort(pending, (a, b) => Neighbours(b) - Neighbours(a));
        foreach (var id in pending)
        {
            var (best, place) = (double.PositiveInfinity, order.Count);
            for (var i = 0; i <= order.Count; i++)
            {
                List<string> ids = [.. order[..i], id, .. order[i..]];
                var spans = edges.Select(e => (A: ids.IndexOf(e.Str("from")!), B: ids.IndexOf(e.Str("to")!)))
                    .Select(span => span.A <= span.B ? span : (A: span.B, B: span.A)).Where(span => span.A >= 0).ToList();
                double cost = 0;
                foreach (var (a, b) in spans)
                {
                    cost += b - a;
                    foreach (var (c, d) in spans) if (a < c && c < b && b < d) cost += nodes.Count;
                }
                if (cost < best) (best, place) = (cost, i);
            }
            order.Insert(place, id);
        }
        return order;
    }

    // A vertical spine trades height for a bounded canvas width. Ports on
    // both faces are spaced by actual caption height, including long notes.
    // Moves and sizes `nodes`; null when the drawing is too large or a card's faces are full. `initial` asks for cards no higher than
    // `heightLimit`, with the outer ports turned onto the top and bottom faces.
    public static StackPlan? Plan(IReadOnlyList<Box> nodes, IReadOnlyList<string> spine, IReadOnlyList<JsonObject> edges,
        Func<JsonObject, ChannelMeasure> measure, string? initial = null, Func<Box, double>? heightLimit = null)
    {
        if (nodes.Count > 48 || edges.Count > 80) return null;
        var loops = new JsMap<string, JsonObject>();
        var links = new List<JsonObject>();
        foreach (var edge in edges)
        {
            var from = edge.Str("from")!;
            if (from != edge.Str("to")) links.Add(edge);
            else if (loops.Has(from)) return null;
            else loops.Set(from, edge);
        }
        var fan = !string.IsNullOrEmpty(initial);
        var cards = OrderStack(spine, nodes, links).Select(id => nodes.First(node => node.Id == id)).ToList();
        var width = cards.Select(n => n.Width).Concat(loops.Values.Select(e => measure(e).Width + 96)).Aggregate(double.NegativeInfinity, Math.Max);
        // A label station owns a row in the gutter, not space inside the
        // state. Keep inner stations on the sides and turn the others onto
        // the top and bottom faces, nearest to farthest from each corner.
        var rows = fan ? cards.Select(c => new Box { Id = c.Id, Source = c.Source, Width = c.Width, Height = c.Height }).ToList() : cards;
        var plan = SideChannels.Side(rows, links, measure);
        var (above, below) = (new double[cards.Count], new double[cards.Count]);
        for (var i = 0; i < cards.Count; i++)
        {
            if (fan) cards[i].Height = Math.Min(heightLimit!(cards[i]), rows[i].Height);
            above[i] = below[i] = cards[i].Height / 2;
            if (!fan) continue;
            foreach (var sign in new[] { -1, 1 })
            {
                var ports = plan.Channels.Values.Where(t => t.Sign == sign && (t.A == i || t.B == i)).ToList();
                if (ports.Count == 0) continue;
                if (!FanPorts(ports, i, ref above[i], ref below[i], width, cards[i].Height, cards[i].Id == initial && sign < 0)) return null;
            }
        }
        var left = Math.Max(48, plan.Extents[0]);
        var paths = new JsMap<JsonObject, ChannelPath>();
        var gap = fan ? 18 : 36;
        double y = gap;
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            var loop = loops.Get(card.Id);
            // The self-loop sits above the card between the two banks.
            // Its caption can share a row with the outer stations.
            if (loop is not null) y += fan ? Math.Max(0, measure(loop).Height + 44 + card.Height / 2 - above[i]) : measure(loop).Height + 60;
            var cy = y + above[i];
            (card.X, card.Y, card.Width, card.Cx, card.Cy) = (left, cy - card.Height / 2, width, left + width / 2, cy);
            if (loop is not null)
            {
                var (w, height) = (measure(loop).Width, measure(loop).Height);
                var inset = fan ? 44 : 24;
                double top = card.Y - height / 2 - (fan ? 22 : 30), a = left + inset, b = left + width - inset;
                paths.Set(loop, new()
                {
                    Points = [new(a, card.Y), new(a, top), new(b, top), new(b, card.Y)], Segment = 1,
                    Label = new() { X = card.Cx - w / 2, Y = top - height / 2, Width = w, Height = height },
                });
            }
            y = cy + below[i] + gap;
        }
        foreach (var (edge, track) in plan.Channels.Entries)
        {
            var route = SideChannels.Route(track, cards[track.A], cards[track.B]);
            foreach (var start in new[] { true, false })
            {
                if ((start ? track.StartTurn : track.EndTurn) is not { } turn) continue;
                var at = start ? 0 : route.Points.Count - 1;
                var point = route.Points[at] = route.Points[at] with { X = route.Points[at].X - track.Sign * turn.Inset };
                var card = cards[start ? track.A : track.B];
                var port = new Pt(point.X, card.Cy + turn.Dy * card.Height / 2);
                if (start)
                {
                    route.Points.Insert(0, port);
                    route.Segment = 1;
                }
                else route.Points.Add(port);
            }
            paths.Set(edge, route);
        }
        return new(paths, left + width + plan.Extents[1], y);
    }

    // Keep the side-channel order but center the span of port baselines.
    // Above and below the center, fan outwards from the nearest corner.
    static bool FanPorts(List<ChannelTrack> ports, int index, ref double above, ref double below, double width, double height, bool marker)
    {
        var stations = ports.Select(track => (Track: track, Start: track.A == index, Radius: track.A == index ? track.Height / 2 : 6)).ToList();
        Js.Sort(stations, (a, b) => (a.Start ? a.Track.Start : a.Track.End) - (b.Start ? b.Track.Start : b.Track.End));
        var offsets = new double[stations.Count];
        double y = 0;
        for (var i = 0; i < stations.Count; i++)
        {
            offsets[i] = y + stations[i].Radius;
            y += 2 * stations[i].Radius + 10;
        }
        var center = (offsets[0] + offsets[^1]) / 2;
        var limit = height / 2 - 8;
        foreach (var dy in new[] { -1, 1 })
        {
            var half = Enumerable.Range(0, stations.Count).Where(i => (offsets[i] < center ? -1 : 1) == dy).ToList();
            if (dy < 0) half.Reverse();
            double next = marker ? 10 : double.NegativeInfinity, inset = 18;
            foreach (var i in half)
            {
                var (track, start, radius) = stations[i];
                var distance = Math.Max(Math.Abs(offsets[i] - center), next + radius);
                if (distance > limit)
                {
                    if (inset > width / 2 - 10) return false;
                    distance = Math.Max(distance, height / 2 + 36);
                    var turn = new ChannelTurn(inset, dy);
                    if (start) track.StartTurn = turn; else track.EndTurn = turn;
                    inset += 18;
                }
                if (start) track.Start = dy * distance; else track.End = dy * distance;
                next = distance + radius + 10;
                if (dy > 0) below = Math.Max(below, distance + radius);
                else above = Math.Max(above, distance + radius);
            }
        }
        return true;
    }
}
