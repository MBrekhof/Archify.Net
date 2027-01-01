using System.Text.Json.Nodes;

namespace Archify.Net;

// `{ ...card, rank }`: a measured card and the row (tier) it stands in.
sealed record LayerCard(Box Box, double Rank)
{
    public string Id => Box.Id;
    public double X => Box.X;
    public double Y => Box.Y;
    public double Width => Box.Width;
    public double Height => Box.Height;
    public double Cx => Box.Cx;
    public double Cy => Box.Cy;
}

// layered-routing.mjs at v3.5.0: ports, paths and captions of all relationships planned together on rows of cards. The
// adaptive grid calls it with `grid: true`. The tiers of `layout.mode: auto` (LayeredPlacement) call it without, and pass
// their own measured frames.
static class LayeredRouting
{
    const double OuterGap = 24;

    public static bool HasReplyCaption(JsonObject edge, IReadOnlyList<JsonObject> edges) =>
        edge["label"].Truthy() && !Geometry.HasAuthoredLabelPlacement(edge)
            && edges.Any(other => RoutingGeometry.ReciprocalPair(edge, other) && other["label"].Truthy() && !Geometry.HasAuthoredLabelPlacement(other));

    // `{ x, y, width, height, wraps }` of a frame, with `wraps` as a set.
    sealed record LayerFrame(ArchBoundary Boundary, HashSet<string> Members)
    {
        public double X => Boundary.X;
        public double Y => Boundary.Y;
        public double Width => Boundary.Width;
        public double Height => Boundary.Height;
        public bool Wraps(string id) => Members.Contains(id);
    }

    sealed record OuterLane(double Left, double Right, double Top);

    sealed class Scene
    {
        public required List<LaneRect> Cards { get; init; }
        public required List<LaneRect> Borders { get; init; }
        public required List<LayerFrame> Frames { get; init; }
        public required List<LaneRect> TitleTracks { get; init; }
        public required List<LaneRect> TitleInsets { get; init; }
        public required double Right { get; init; }
        public required double MinLeft { get; init; }
        public required double MinTop { get; init; }
        public required bool Grid { get; init; }
        public required double BypassClearance { get; init; }
        public required JsMap<string, List<LayerCard>> Peers { get; init; }
        public required List<double> XTracks { get; init; }
        public required List<double> YTracks { get; init; }
        public OuterLane? OuterLane { get; init; }
    }

    // The station travels with its path. Reserve the arrow approach and both
    // rounded corners. Only interrupt the straight part of its own shaft.
    static List<LaneRect?> Stations(List<LaneRect> segments, CaptionStation? label, Scene scene, Pt? anchor, bool paired, bool sideEntry)
    {
        if (label is null) return [null];
        var (width, height) = (label.Width, label.Height);
        var straight = segments.Count == 1;
        var results = new List<LaneRect>();
        var gaps = scene.Grid ? GridMeasures.GridStationGaps : GridMeasures.StationGaps;
        void TryAt(double x, double y, double cost)
        {
            var box = new LaneRect(x - width / 2, y - height / 2, x + width / 2, y + height / 2);
            if (box.Left < 12 || box.Right > scene.Right || box.Top < 12
                || scene.Cards.Any(c => RouteExchange.Near(c, box, 10))
                || scene.Borders.Any(b => RouteExchange.Near(b, box, gaps.Border))) return;
            // A third track beside a request/reply pair can make either caption
            // look attached to the wrong shaft. Reserve the same gap on both sides.
            box.VerticalTrackGap = paired && straight ? 10 : 8;
            box.Cost = cost;
            results.Add(box);
        }
        bool ClearOfCorners(LaneRect box) => segments.All(s => !RouteExchange.Near(box, s, 4)
            || (s.Top == s.Bottom ? s.Left < box.Left && s.Right > box.Right : s.Top < box.Top && s.Bottom > box.Bottom));
        if (anchor is { } pinned)
        {
            // The editor stores the middle text baseline, three units below
            // the mask center. Never slide a relative caption off its anchor.
            TryAt(pinned.X, pinned.Y - 3, 0);
            return [.. results.Where(box => segments.Any(s => RouteExchange.Near(box, s, 5)) && ClearOfCorners(box))];
        }
        // Matching end insets put both captions on the same baseline and leave
        // the departure dot as much space as the opposing arrowhead.
        var verticalStart = paired ? gaps.VerticalTip : gaps.VerticalStart;
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            var horizontal = s.Top == s.Bottom;
            var start = i == 0 ? (horizontal ? gaps.Start : verticalStart) : 9;
            var end = i + 1 == segments.Count ? (horizontal ? gaps.Tip : gaps.VerticalTip) : 9;
            var half = (horizontal ? width : height) / 2;
            var (min, max) = horizontal ? (s.Left, s.Right) : (s.Top, s.Bottom);
            var low = min + half + (s.Forward ? start : end);
            var high = max - half - (s.Forward ? end : start);
            if (high < low) continue;
            var x = horizontal ? (low + high) / 2 : s.Left;
            var y = horizontal ? s.Top : (low + high) / 2;
            // A straight link can use any open strip between frames. On a bent
            // link, recenter only a vertical caption already tight against a rim.
            if ((straight || !horizontal) && scene.Frames.Count > 0)
            {
                var rims = scene.Borders.Where(b => (b.Left == b.Right) == horizontal && RouteExchange.Near(b, s, 1))
                    .Select(b => horizontal ? b.Left : b.Top).Order().ToList();
                // On an approach with one rim, try the clear strip from the end
                // of the curve to the rim before falling back to either extreme.
                if (!straight && rims.Count == 1 && (i == 0 || s.Tip))
                {
                    var tangent = s.Forward == s.Tip ? min + ConnectorStyle.CornerRadius : max - ConnectorStyle.CornerRadius;
                    var middle = (tangent + rims[0]) / 2;
                    if (middle >= low && middle <= high) TryAt(x, middle, 2);
                }
                // Allow for the marker on either end of the open strip. For a
                // vertical pair, leave the rim free for a same-tier approach.
                if (straight && rims.Count == 1 && (horizontal || sideEntry || scene.Grid))
                {
                    var outer = rims[0] - min > max - rims[0] ? min : max;
                    var middle = (rims[0] + outer) / 2;
                    if (Math.Abs(middle - outer) >= half + Math.Max(start, end)) TryAt(horizontal ? middle : x, horizontal ? y : middle, 0);
                }
                for (var j = 1; j < rims.Count; j++)
                {
                    if (!straight)
                    {
                        var gap = Math.Min(y - rims[j - 1], rims[j] - y) - half;
                        if (gap < 0 || gap >= RoutingGeometry.READABLE_FRAME_GAP) continue;
                    }
                    var middle = (rims[j - 1] + rims[j]) / 2;
                    if (middle >= low && middle <= high) TryAt(horizontal ? middle : x, horizontal ? y : middle, straight && !scene.Grid ? 1 : 0);
                }
            }
            if (straight && scene.Grid)
            {
                // Keep paired masks centered unless that would cover an arrow tip.
                var middle = Math.Max(low, Math.Min(high, (min + max) / 2));
                TryAt(horizontal ? middle : x, horizontal ? y : middle, 0);
            }
            TryAt(x, y, 0);
            if (high > low && (high - low >= 28 || straight || results.Count == 0))
            {
                TryAt(horizontal ? low : x, horizontal ? y : low, 3);
                TryAt(horizontal ? high : x, horizontal ? y : high, 3);
            }
            if (horizontal)
            {
                TryAt(x, y + height / 2 + 4, 7);
                TryAt(x, y - height / 2 - 4, 7);
            }
            else
            {
                var cost = paired && straight ? RouteExchange.BendCost : 6;
                TryAt(x + width / 2 + 4, y, cost);
                TryAt(x - width / 2 - 4, y, cost);
            }
        }
        var clear = results.Where(ClearOfCorners).ToList();
        Js.Sort(clear, (a, b) => a.Cost - b.Cost);
        return [.. clear];
    }

    static List<double> AxisTracks(IEnumerable<(double Start, double End)> cards, bool horizontal, bool grid)
    {
        var tracks = new HashSet<double>();
        double[] offsets = horizontal ? (grid ? [26, 40, 54, 68] : [20, 35, 50, 65]) : (grid ? [26, 40, 54] : [20, 40, 54]);
        foreach (var (start, end) in cards)
            foreach (var d in offsets)
            {
                if (start - d >= 12) tracks.Add(start - d);
                tracks.Add(end + d);
            }
        return [.. tracks.Order()];
    }

    // Retain a tight lane when a row track just misses a rim. Move only the
    // nearest track to each clearance limit so other port choices keep their rank.
    static IEnumerable<double> StepTracks(List<double> tracks, List<LayerFrame> frames, double clearance)
    {
        if (frames.Count == 0) return tracks;
        return tracks.Select(track =>
        {
            var y = track;
            foreach (var frame in frames)
            {
                var bottom = frame.Y + frame.Height;
                if (y < frame.Y) y = Math.Min(y, frame.Y - clearance);
                else if (y > bottom) y = Math.Max(y, bottom + clearance);
            }
            var shift = Math.Abs(y - track);
            return shift != 0 && tracks.Any(t => Math.Abs(t - y) < shift) ? track : y;
        }).Distinct().ToList();
    }

    static bool Exits(Pt from, Pt to, LayerCard c)
    {
        var ((x, y), (u, v)) = (from, to);
        return (x == u && (y == c.Y ? v < y : y == c.Y + c.Height && v > y))
            || (y == v && (x == c.X ? u < x : x == c.X + c.Width && u > x));
    }

    static double[] HorizontalPorts(LayerCard a, double direction)
    {
        var sign = direction != 0 ? direction : 1;
        var quarter = sign * Js.Round(a.Width / 4);
        var corner = sign * (a.Width / 2 - 14);
        return [0, quarter, -quarter, corner, -corner];
    }

    static double[] VerticalPorts(LayerCard a, LayerCard b)
    {
        var border = Math.Floor(Math.Min(a.Height, b.Height) / 2 - 8);
        return [0, border, -border];
    }

    // Generate only orthogonal paths that approach the correct face, with
    // room for rounded corners, a visible marker and a caption on this path.
    static List<RouteChoice> Routes(LayerCard a, LayerCard b, CaptionStation? label, Scene scene, JsonObject edge, bool paired)
    {
        var candidates = new List<RouteChoice>();
        var pinned = Geometry.HasAuthoredLabelPlacement(edge);
        var shared = scene.Frames.Where(f => f.Wraps(a.Id) && f.Wraps(b.Id)).ToList();
        double dx = Math.Sign(b.Cx - a.Cx), dy = Math.Sign(b.Cy - a.Cy);
        double sx = a.Cx + dx * a.Width / 2, ex = b.Cx - dx * b.Width / 2;
        double sy = a.Cy + dy * a.Height / 2, ey = b.Cy - dy * b.Height / 2;
        var xs = HorizontalPorts(a, dx);
        var faces = VerticalPorts(a, b);
        // Mirror the two shafts across the card centre. The middle port would
        // displace a wide reply caption to the very end of the opposite shaft.
        // A grid pair has space reserved across its column. Keep wide
        // captions inside that column even when it sits against a frame.
        var pairOffset = paired && scene.Grid
            ? Math.Max(a.Width / 4, (label!.Width + GridMeasures.GridStationGaps.Border) / 2)
            : Js.Round(a.Width / 3);
        var preferred = paired ? -dy * pairOffset : 0;
        var sideOffset = paired && dy == 0 ? dx * Math.Min(faces[1], label!.Height / 2 + 4) : 0;
        var sideEntry = paired && new[] { a, b }.Any(c => scene.Peers.Get(c.Id)!.Any(p => p.Cy == c.Cy));
        double PortCost(Pt port, LayerCard card) => port.X == card.X || port.X == card.X + card.Width
            ? (dy != 0 ? 5 : 0) + Math.Abs(port.Y - card.Cy - sideOffset) / 3 : Math.Abs(port.X - card.Cx - preferred) / 12;

        void Offer(List<Pt> points, double penalty = 0)
        {
            if (!Exits(points[0], points[1], a) || !Exits(points[^1], points[^2], b)) return;
            // Grid columns can differ in width. A mirrored corner port on the
            // wider card must not land outside the narrower card's face.
            static bool Outside(LayerCard box, Pt p) => p.X < box.X || p.X > box.X + box.Width || p.Y < box.Y || p.Y > box.Y + box.Height;
            if (scene.Grid && (Outside(a, points[0]) || Outside(b, points[^1]))) return;
            double length = 0;
            var segments = new List<LaneRect>();
            var bounds = new LaneRect(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
            for (var i = 1; i < points.Count; i++)
            {
                var ((x, y), (u, v)) = (points[i - 1], points[i]);
                var span = Math.Abs(u - x) + Math.Abs(v - y);
                if (span < (i == 1 ? 14 : i == points.Count - 1 ? 20 : 16)) return;
                length += span;
                var s = new LaneRect(Math.Min(x, u), Math.Min(y, v), Math.Max(x, u), Math.Max(y, v))
                {
                    Forward = u > x || v > y,
                    Vertical = x == u,
                    Tip = i == points.Count - 1,
                };
                foreach (var c in scene.Cards)
                {
                    var source = c.Left == a.X && c.Top == a.Y;
                    var target = c.Left == b.X && c.Top == b.Y;
                    if ((i == 1 && source) || (i == points.Count - 1 && target)) continue;
                    if (RouteExchange.Near(c, s, !scene.Grid && (source || target) ? 10 : scene.BypassClearance)) return;
                }
                foreach (var border in scene.Borders)
                    if ((s.Top == s.Bottom) == (border.Top == border.Bottom) && RouteExchange.Near(s, border, 5)) return;
                bounds.Left = Math.Min(bounds.Left, s.Left);
                bounds.Top = Math.Min(bounds.Top, s.Top);
                bounds.Right = Math.Max(bounds.Right, s.Right);
                bounds.Bottom = Math.Max(bounds.Bottom, s.Bottom);
                segments.Add(s);
            }
            if (bounds.Left < scene.MinLeft || bounds.Top < scene.MinTop) return;
            var slots = Stations(segments, label, scene, pinned ? Geometry.LabelPoint(edge, points) : null, paired, sideEntry);
            if (slots.Count == 0) return;
            var bends = points.Count - 2;
            // A two-bend bypass can use one track just outside a shared rim.
            // Charge more for leaving the frame and turning around another face.
            bool ClearsInset(double gap) => shared.All(f => bounds.Left >= f.X + gap && bounds.Top >= f.Y + gap
                && bounds.Right <= f.X + f.Width - gap && bounds.Bottom <= f.Y + f.Height - gap);
            var frameCost = ClearsInset(RoutingGeometry.BYPASS_CLEARANCE) ? 0
                : ClearsInset(0) || bends == 2 ? RouteExchange.CrossingCost : 2 * RouteExchange.CrossingCost;
            var blocksTitle = scene.TitleTracks.Any(t => segments.Any(s => RouteExchange.Near(t, s, 2)));
            // An elbow can often take a different port on the same face and
            // leave the title at its usual inset. Keep straight shafts aligned.
            var crowdsInset = bends > 0 && scene.TitleInsets.Any(t => segments.Any(s => RouteExchange.Near(t, s, RoutingGeometry.BYPASS_CLEARANCE)));
            var cost = penalty + length / 9 + bends * RouteExchange.BendCost + PortCost(points[0], a) + PortCost(points[^1], b)
                + frameCost + (blocksTitle ? RouteExchange.BendCost : crowdsInset ? RouteExchange.BendCost / 2 : 0);
            candidates.Add(new(cost, points, segments, slots, bounds));
        }

        void OfferEitherWay(List<Pt> points, bool flip)
        {
            if (flip) points.Reverse();
            Offer(points);
        }

        if (dx == 0)
        {
            List<double> ports = paired ? [preferred, .. xs] : [.. xs];
            if (paired)
            {
                // A diagonal can take the corner port. Leave a full gap beside its
                // shaft without pushing the centered caption across the return lane.
                bool Diagonal(LayerCard card, double sign) => scene.Peers.Get(card.Id)!.Any(p => p.Cx != card.Cx && (p.Cy - card.Cy) * sign > 0);
                var inner = Math.Floor(xs.Max() - label!.Width / 2 - RoutingGeometry.READABLE_PORT_GAP);
                if (inner > 0 && (Diagonal(a, dy) || Diagonal(b, -dy))) ports.Add(-dy * inner);
            }
            foreach (var off in ports) Offer([new(a.Cx + off, sy), new(a.Cx + off, ey)]);
        }
        if (dy == 0)
        {
            double[] ports = sideOffset != 0 && !faces.Contains(sideOffset) ? [sideOffset, .. faces] : faces;
            foreach (var off in ports) Offer([new(sx, a.Cy + off), new(ex, b.Cy + off)]);
        }
        if (dx != 0 && dy != 0)
        {
            // Staggered members of a frame can still share a straight shaft
            // if their facing ports overlap by at least the caption width.
            var overlap = a.Width - Math.Abs(a.Cx - b.Cx);
            if (shared.Count > 0 && !pinned && overlap >= Math.Max(2 * RoutingGeometry.READABLE_PORT_GAP, label?.Width ?? 0))
            {
                var x = (a.Cx + b.Cx) / 2;
                Offer([new(x, sy), new(x, ey)]);
            }
            // A caption on the vertical leg may need more inset from the frame
            // than the corner port provides, while leaving the central ports free.
            double[] elbowPorts = label is not null && scene.Frames.Count > 0 ? [.. xs, dx * Js.Round(a.Width / 3)] : xs;
            foreach (var x in elbowPorts)
                foreach (var y in faces)
                {
                    Offer([new(a.Cx + x, sy), new(a.Cx + x, b.Cy - y), new(ex, b.Cy - y)]);
                    Offer([new(sx, a.Cy + y), new(b.Cx - x, a.Cy + y), new(b.Cx - x, ey)]);
                }
        }
        var xTracks = scene.XTracks.Where(x => dx != 0 ? (x - sx) * dx > 0 && (ex - x) * dx > 0 : Math.Abs(x - a.Cx) < a.Width / 2 + 80).ToList();
        var yTracks = scene.YTracks.Where(y => dy != 0 ? (y - sy) * dy > 0 && (ey - y) * dy > 0 : Math.Abs(y - a.Cy) < a.Height / 2 + 80).ToList();
        var elbowTracks = scene.XTracks;
        var rankGap = Math.Abs(a.Rank - b.Rank);
        bool BetweenEnds(LayerCard p) => (p.Cx - a.Cx) * (p.Cx - b.Cx) < 0;
        if (dy == 0 && shared.Count > 0 && !pinned)
        {
            // At a fork the side caption may fit only in the middle of the
            // gutter. Give the longer link a way around the nearer branch.
            var branches = scene.Peers.Get(a.Id)!.Where(p => p.Rank == a.Rank && BetweenEnds(p)).ToList();
            Js.Sort(branches, (p, q) => dx * (p.Cx - q.Cx));
            if (branches.Count > 0 && label is not null) elbowTracks = [.. scene.XTracks, (a.Cx + branches[0].Cx) / 2];
            // A same-tier link can close a cycle around a common dependency.
            // The usual near-row tracks cut across one of its approaches.
            foreach (var peer in scene.Peers.Get(b.Id)!)
            {
                if (peer.Rank != b.Rank + 1 || !BetweenEnds(peer) || shared.Any(f => f.Wraps(peer.Id))) continue;
                if (scene.Peers.Get(peer.Id)!.Any(p => p.Rank == b.Rank && BetweenEnds(p))) yTracks.Add(peer.Y + peer.Height + OuterGap);
            }
        }
        var canBypass = scene.OuterLane is not null && dx != 0 && !pinned && shared.Count == 0;
        // A second peer in the same row may occupy the direct elbow. Try
        // facing both ports toward the gap just beyond that peer's row.
        if (canBypass && rankGap == 1)
            foreach (var card in new[] { a, b })
            {
                if (!scene.Peers.Get(card.Id)!.Any(p => p.Rank == card.Rank && BetweenEnds(p))) continue;
                var sign = ReferenceEquals(card, a) ? -dy : dy;
                foreach (var y in scene.YTracks)
                {
                    var distance = (y - card.Cy) * sign - card.Height / 2;
                    if (distance > 0 && distance < 80) yTracks.Add(y);
                }
            }
        var walls = scene.Frames.Where(f => (scene.Grid || !shared.Contains(f))
            && f.X < Math.Max(a.Cx, b.Cx) && f.X + f.Width > Math.Min(a.Cx, b.Cx)).ToList();
        foreach (var y in StepTracks(yTracks, walls, scene.BypassClearance))
        {
            double from = Math.Sign(y - a.Cy);
            double to = Math.Sign(y - b.Cy);
            foreach (var x in xs)
                foreach (var u in xs)
                {
                    if ((x * dx < 0 || u * dx < 0) && x != 0 && u != 0) continue;
                    if (dx == 0 && (x == -u || Math.Abs(x + u) > a.Width - 45)) continue;
                    Offer([new(a.Cx + x, a.Cy + from * a.Height / 2), new(a.Cx + x, y), new(b.Cx - u, y), new(b.Cx - u, b.Cy + to * b.Height / 2)]);
                }
        }
        foreach (var x in xTracks)
        {
            var from = dx != 0 ? dx : Math.Sign(x - a.Cx);
            var to = dx != 0 ? -dx : from;
            foreach (var y in faces)
                foreach (var v in faces)
                    Offer([new(a.Cx + from * a.Width / 2, a.Cy + y), new(x, a.Cy + y), new(x, b.Cy - v), new(b.Cx + to * b.Width / 2, b.Cy - v)]);
        }
        // Nearby connections may be crowded around a hub. Leave either
        // endpoint vertically and arrive through a side channel.
        void Elbows(LayerCard start, LayerCard end, bool flip)
        {
            double sign = Math.Sign(end.Cx - start.Cx), up = Math.Sign(end.Cy - start.Cy);
            var nearTracks = scene.YTracks.Where(y =>
            {
                var dist = Math.Abs(y - start.Cy) - start.Height / 2;
                return dist < 84 && dist > 14 && (up == 0 || (y - start.Cy) * up > 0);
            }).ToList();
            foreach (var x in elbowTracks)
            {
                var dist = Math.Abs(x - end.Cx) - end.Width / 2;
                if (dist < 16 || dist > 66 || (end.Cx - x) * sign < 0) continue;
                foreach (var y in nearTracks)
                {
                    if (up != 0 && (end.Cy - y) * up < 20) continue;
                    foreach (var off in xs.Take(3))
                    {
                        var ax = start.Cx + off;
                        var ay = start.Cy + Math.Sign(y - start.Cy) * start.Height / 2;
                        var bx = end.Cx + Math.Sign(x - end.Cx) * end.Width / 2;
                        foreach (var v in faces)
                        {
                            if (v != 0 && (off != 0 || (up == 0 && Math.Sign(v) != Math.Sign(y - end.Cy)))) continue;
                            OfferEitherWay([new(ax, ay), new(ax, y), new(x, y), new(x, end.Cy + v), new(bx, end.Cy + v)], flip);
                        }
                    }
                }
            }
        }
        Elbows(a, b, false);
        Elbows(b, a, true);
        // If both diagonals are busy, one link can leave by the opposite
        // face and approach its peer from the side. Try either end first,
        // so that a return path has the same choices as a request.
        void OutsideLane(LayerCard start, LayerCard end, bool flip)
        {
            double sign = Math.Sign(end.Cx - start.Cx);
            var from = start.Cx + sign * xs.Max();
            var to = end.Cx + sign * end.Width / 2;
            Rect Around(LayerCard card) => scene.Frames.Find(f => f.Wraps(card.Id)) is { } frame ? (Rect)frame.Boundary : new(card.X, card.Y, card.Width, card.Height);
            var (source, target) = (Around(start), Around(end));
            var x = sign > 0 ? target.X + target.Width + OuterGap : target.X - OuterGap;
            var above = start.Cy < end.Cy;
            var port = above ? start.Y : start.Y + start.Height;
            var y = start.Rank == 0 ? scene.OuterLane!.Top
                : above ? source.Y - OuterGap : source.Y + source.Height + OuterGap;
            if (x < 12 || x > scene.Right || y < 12) return;
            OfferEitherWay([new(from, port), new(from, y), new(x, y), new(x, end.Cy), new(to, end.Cy)], flip);
        }
        if (canBypass && (rankGap == 1 || (rankGap == 2 && scene.Frames.Any(f =>
            f.Y > Math.Min(a.Cy, b.Cy) && f.Y + f.Height < Math.Max(a.Cy, b.Cy)))))
        {
            OutsideLane(a, b, false);
            OutsideLane(b, a, true);
        }
        // An edge across two busy entrances can go around one adjacent caller
        // and enter the service from the outside. Prefer a short direct approach
        // on adjacent tiers, but a skip over a tier already needs a detour.
        if (scene.OuterLane is { } lane && a.Rank == 0 && b.Rank is 1 or 2 && scene.OuterLane is not null && a.Rank == 0 && dx != 0 && shared.Count == 0)
        {
            var (left, right, y) = scene.OuterLane;
            var start = a.Cx + dx * xs.Max();
            // A shared service can take a direct approach from above the
            // intervening caller without sending the edge around the whole frame.
            if (b.Rank == 1 && !pinned && !scene.Frames.Any(f => f.Wraps(a.Id))
                && scene.Peers.Get(b.Id)!.Any(p => p.Rank == 0 && BetweenEnds(p)))
                Offer([new(start, a.Y), new(start, y), new(b.Cx, y), new(b.Cx, b.Y)]);
            var side = b.Cx + dx * b.Width / 2;
            var x = dx < 0 ? left : right;
            if (Math.Abs(a.Cx - b.Cx) <= 2 * a.Width && x >= 12 && x <= scene.Right && Math.Abs(side - x) < b.Width / 2)
                Offer([new(start, a.Y), new(start, y), new(x, y), new(x, b.Cy), new(side, b.Cy)], b.Rank == 1 ? RouteExchange.CrossingCost : 0);
        }
        // Allow a bypass around an intervening rank.
        if (rankGap >= 2)
        {
            // A busy diagonal may need one track beyond an outside peer.
            // Aligned endpoints can bypass the intervening card in their own
            // column's side lanes, without encircling the peer.
            if (dx != 0 && shared.Count > 0 && !pinned)
            {
                var peer = scene.Peers.Get(b.Id)!.Find(p => (p.Cx - b.Cx) * dx > 0
                    && (p.Cy - a.Cy) * (p.Cy - b.Cy) < 0 && !shared.Any(f => f.Wraps(p.Id)));
                if (peer is not null)
                {
                    var x = peer.Cx + dx * (peer.Width / 2 + OuterGap);
                    var start = a.Cy - dy * a.Height / 2;
                    var y = dy > 0 ? shared.Min(f => f.Y) - OuterGap
                        : shared.Max(f => f.Y + f.Height) + OuterGap;
                    if (x >= 12 && y >= 12)
                        foreach (var off in faces)
                        {
                            var to = new Pt(b.Cx + dx * b.Width / 2, b.Cy + off);
                            Offer([new(a.Cx, start), new(a.Cx, y), new(x, y), new(x, to.Y), to]);
                        }
                }
            }
            var starts = yTracks.Where(y => Math.Abs(y - sy) <= 75).ToList();
            var ends = yTracks.Where(y => Math.Abs(y - ey) <= 75).ToList();
            foreach (var x in scene.XTracks)
            {
                if (x <= Math.Min(a.X, b.X) - 56 || x >= Math.Max(a.X, b.X) + a.Width + 56) continue;
                foreach (var y in starts)
                    foreach (var v in ends)
                        Offer([new(a.Cx, sy), new(a.Cx, y), new(x, y), new(x, v), new(b.Cx, v), new(b.Cx, ey)]);
            }
        }
        Js.Sort(candidates, (p, q) => p.Cost - q.Cost);
        return candidates;
    }

    static string Side(Pt tip, Pt next) =>
        tip.X == next.X ? (tip.Y < next.Y ? "bottom" : "top") : (tip.X < next.X ? "right" : "left");

    static bool ClearsFrameWalls(RouteChoice route, JsonObject edge, Scene scene) => scene.Frames.All(frame =>
    {
        var (from, to) = (frame.Wraps(edge.Str("from")!), frame.Wraps(edge.Str("to")!));
        if (from && to && !scene.Grid) return true;
        return route.Segments.All(s =>
        {
            if (s.Vertical ? s.Bottom <= frame.Y || s.Top >= frame.Y + frame.Height
                : s.Right <= frame.X || s.Left >= frame.X + frame.Width) return true;
            var inset = s.Vertical ? Math.Min(s.Left - frame.X, frame.X + frame.Width - s.Left)
                : Math.Min(s.Top - frame.Y, frame.Y + frame.Height - s.Top);
            // Only an endpoint can enter this frame. Its approach must be
            // clearly inside or outside, never along the edge of the wall.
            return inset <= -scene.BypassClearance || ((from || to) && inset >= RoutingGeometry.BYPASS_CLEARANCE);
        });
    });

    // `rows`: top and bottom of every row; `frames`: the frames as they are drawn. Null when a relationship finds no path.
    public static RouteSource? RouteLayers(JsMap<string, LayerCard> boxes, IReadOnlyList<(double Y, double Bottom)> rows,
        JsMap<JsonObject, CaptionStation> stations, bool outerLane, bool grid, IReadOnlyList<JsonObject> edges, IReadOnlyList<ArchBoundary> frames)
    {
        var peers = new JsMap<string, List<LayerCard>>();
        foreach (var id in boxes.Keys) peers.Set(id, []);
        foreach (var edge in edges)
        {
            var (from, to) = (edge.Str("from")!, edge.Str("to")!);
            peers.Get(from)!.Add(boxes.Get(to)!);
            peers.Get(to)!.Add(boxes.Get(from)!);
        }
        // Two edges cannot leave through the same port. A shorter neighbor
        // may introduce extra side ports.
        // Leave overloaded tiers to the bank router before searching for paths.
        foreach (var (id, neighbors) in peers.Entries)
        {
            var box = boxes.Get(id)!;
            var sides = neighbors.SelectMany(peer => VerticalPorts(box, peer)).ToHashSet();
            if (neighbors.Count > 2 * (HorizontalPorts(box, 1).Length + sides.Count)) return null;
        }
        var cards = boxes.Values.Select(c => new LaneRect(c.X, c.Y, c.X + c.Width, c.Y + c.Height)).ToList();
        var right = cards.Max(c => c.Right) + 60;
        var minimumFont = DesktopReadability.MinimumReadableSourceTextPx(right);
        var entries = frames.Select(frame => new LayerFrame(frame, [.. frame.Wraps])).ToList();
        var (titleTracks, titleInsets) = (new List<LaneRect>(), new List<LaneRect>());
        foreach (var frame in entries)
        {
            var title = ArchitectureCompiler.MeasureBoundaryTitle(frame.Boundary, minimumFont);
            if (frame.Boundary.Wraps.Count() > 1) titleInsets.Add(new(title.X, title.Y, title.X + title.Width, title.Y + title.Height));
            // A central entrance on a short rail can block the title on both sides.
            var space = title.Width + ArchitectureCompiler.Layout.BoundaryLabelFrameInset + 4;
            if (space * 2 > frame.Width) titleTracks.Add(new(frame.X + frame.Width - space, title.Y, frame.X + space, title.Y + title.Height));
        }
        var scene = new Scene
        {
            Cards = cards,
            Borders = [.. entries.SelectMany(frame =>
            {
                var (x, y, r, b) = (frame.X, frame.Y, frame.X + frame.Width, frame.Y + frame.Height);
                return new LaneRect[] { new(x, y, x, b), new(r, y, r, b), new(x, y, r, y), new(x, b, r, b) };
            })],
            Frames = entries,
            TitleTracks = titleTracks,
            TitleInsets = titleInsets,
            Right = right,
            MinLeft = Math.Max(0, Math.Min(12, cards.Min(c => c.Left))),
            MinTop = Math.Max(0, Math.Min(12, cards.Min(c => c.Top))),
            Grid = grid,
            BypassClearance = grid ? RoutingGeometry.OUTLINE_RUN_GAP + 1 : RoutingGeometry.BYPASS_CLEARANCE,
            Peers = peers,
            XTracks = AxisTracks(boxes.Values.Select(c => (c.X, c.X + c.Width)), false, grid),
            YTracks = AxisTracks(rows, true, grid),
            OuterLane = outerLane ? new(
                entries.Min(f => f.X) - OuterGap,
                entries.Max(f => f.X + f.Width) + OuterGap,
                rows.Select(r => r.Y).Concat(entries.Select(f => f.Y)).Min() - OuterGap) : null,
        };
        var plan = new List<PlannedEdge>();
        foreach (var edge in edges)
        {
            var (a, b) = (boxes.Get(edge.Str("from")!)!, boxes.Get(edge.Str("to")!)!);
            var span = Math.Abs(b.Cx - a.Cx) - a.Width;
            var narrow = span < 142;
            var label = stations.Get(edge) ?? LayeredText.LabelStation(edge, !narrow && span < 204 ? span : 0);
            // Even a wide gutter can lose both side slots to the frame rims.
            // Reserve aligned request and reply captions on their own shafts.
            var tightRow = a.Cy == b.Cy && (grid || narrow || entries.Any(f => f.Wraps(a.Id) != f.Wraps(b.Id)));
            var paired = (a.Cx == b.Cx || tightRow) && HasReplyCaption(edge, edges);
            var options = Routes(a, b, label, scene, edge, paired);
            if (options.Count == 0) return null;
            plan.Add(new() { Edge = edge, Label = label, Paired = paired, Routes = options });
        }
        int Neighbors(string id) => peers.Get(id)!.Count;
        if (!RouteExchange.AssignRoutes(plan, Neighbors)) return null;
        // Removing alternatives changes hub priority. Preserve a clear assignment
        // and only reallocate ports if an actual bypass borrows a frame's inset.
        if (scene.Frames.Count > 0 && plan.Any(p => !ClearsFrameWalls(p.Choice!, p.Edge, scene)))
        {
            foreach (var item in plan)
            {
                item.Choice = null;
                item.Routes = item.Routes.Where(r => ClearsFrameWalls(r, item.Edge, scene)).ToList();
                if (item.Routes.Count == 0) return null;
            }
            if (!RouteExchange.AssignRoutes(plan, Neighbors)) return null;
        }
        var paths = new JsMap<JsonObject, RoutedPath>();
        foreach (var item in plan)
        {
            var (_, points, _, _, _, slot, _) = item.Choice!;
            var station = slot is null ? null : new LabelRect
            {
                Relation = item.Edge, Label = item.Edge.Str("label"), Lines = item.Label!.Parts, Width = item.Label.Width, Height = item.Label.Height,
                X = slot.Left, Y = slot.Top, Lx = slot.Left + item.Label.Width / 2, Ly = slot.Top + item.Label.Height / 2 + 3, CaptionBox = true,
            };
            paths.Set(item.Edge, new RoutedPath(ConnectorStyle.ConnectorPath(points), points, Station: station));
        }
        return new RouteSource(edge => paths.Get(edge)!, (edge, end) =>
        {
            var points = paths.Get(edge)!.Points;
            return end == "source" ? Side(points[0], points[1]) : Side(points[^1], points[^2]);
        });
    }
}
