using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// The candidate generators and measures more than one automatic pass shares, at v3.3.5: automatic-placement-candidates.mjs
// (measuredCrossingPairs, compositionImbalance, routeSpanMeasures, cardsHaveClearance, layerOrder, alignedLeafPositions,
// crossingPlacementCandidates, frameAttachmentCandidates), structured-subtree-candidates.mjs `move`, junction-placement.mjs
// junctionBends (with projectedPath and segments), label-spacing-placement.mjs labelBesideStraightShaft and
// frame-lane-placement.mjs frameLanePlacements. Each task adds its own generators in another partial file of this class.
// Generators stay lazy (`function*` is an iterator); `new Map(boxes).set(id, moved)` keeps the key's position (JsMap.With).
public static partial class PlacementCandidates
{
    // `{ ...box, x, y, cx, cy }`: a moved copy that stores its centre as computed by the caller.
    internal static Box At(Box box, double x, double y, double cx, double cy) => new()
    {
        Id = box.Id, X = x, Y = y, Width = box.Width, Height = box.Height, Cx = cx, Cy = cy,
        Source = box.Source, Brand = box.Brand, Relation = box.Relation, ChannelRows = box.ChannelRows,
    };

    // structured-subtree-candidates.mjs `move(box, x, y)`.
    internal static Box Move(Box box, double x, double y) => At(box, x, y, x + box.Width / 2, y + box.Height / 2);

    // `{ ...box, cx, cy, x: cx - box.width / 2, y: cy - box.height / 2 }` (frame-lane-placement `position`,
    // junction-placement `move`).
    internal static Box Position(Box box, double cx, double cy) => At(box, cx - box.Width / 2, cy - box.Height / 2, cx, cy);

    internal static double Pos(Box box, int axis) => axis == 0 ? box.X : box.Y;
    internal static double Size(Box box, int axis) => axis == 0 ? box.Width : box.Height;
    internal static double Center(Box box, int axis) => axis == 0 ? box.Cx : box.Cy;

    // `JSON.stringify([...boxes.values()].map(({ x, y }) => [x, y]))`, the dedupe key of a placement.
    internal static string PositionSignature(JsMap<string, Box> boxes)
    {
        static string N(double value) => double.IsFinite(value) ? Js.Num(value) : "null";
        var sb = new StringBuilder("[");
        var first = true;
        foreach (var box in boxes.Values)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append('[').Append(N(box.X)).Append(',').Append(N(box.Y)).Append(']');
        }
        return sb.Append(']').ToString();
    }

    static bool Wraps(ArchBoundary frame, string? id) => id is not null && frame.Wraps.Contains(id);

    // ---- automatic-placement-candidates.mjs ----------------------------------------------------------------------------

    public static List<CrossingPair> MeasuredCrossingPairs(IReadOnlyList<SceneRoute> routes, bool countAll = false)
    {
        var paths = routes.Select(route => SvgPathAnalysis.AnalyzeSvgPath(route.D).Subpaths
            .Select(subpath => RouteCrossings.PrepareCrossingPath(subpath.Commands)).ToList()).ToList();
        var pairs = new List<CrossingPair>();
        for (var index = 0; index < routes.Count; index++)
        {
            for (var other = index + 1; other < routes.Count; other++)
            {
                var count = 0;
                var early = false;
                foreach (var a in paths[index])
                {
                    foreach (var b in paths[other])
                    {
                        count += RouteCrossings.VisibleCrossings(a, b, countAll ? double.PositiveInfinity : 1).Count;
                        if (count != 0 && !countAll) { early = true; break; }
                    }
                    if (early) break;
                }
                if (early) pairs.Add(new(routes[index].Relation, routes[other].Relation));
                else if (count != 0) pairs.Add(new(routes[index].Relation, routes[other].Relation, count));
            }
        }
        return pairs;
    }

    const double minimumLeadingVoidWidth = 420;
    const double minimumLeadingVoidHeight = 360;

    public static Imbalance CompositionImbalance(ArchScene scene)
    {
        var balanced = new Imbalance(0, 0, 0);
        var boxes = scene.Boxes;
        if (boxes.Count < 6 || scene.Titles.Boundaries.Count > 0) return balanced;
        var cards = boxes.Values.ToList();
        if (cards.Any(card => card.Source["pos"].Truthy())) return balanced;

        var minX = Js.MinOf(cards.Select(card => card.X));
        var minY = Js.MinOf(cards.Select(card => card.Y));
        var spanX = Js.MaxOf(cards.Select(card => card.X + card.Width)) - minX;
        var spanY = Js.MaxOf(cards.Select(card => card.Y + card.Height)) - minY;
        var leading = new Rect(minX, minY, spanX * 0.42, spanY * 0.42);
        var leadingVoid = spanX >= minimumLeadingVoidWidth && spanY >= minimumLeadingVoidHeight && !cards.Any(card => Geometry.RectsOverlap(card, leading))
            ? leading.Width * leading.Height / (scene.ViewBox[0] * scene.ViewBox[1]) : 0;

        var incoming = new JsSet<string>();
        var outgoing = new JsSet<string>();
        foreach (var route in scene.Routes)
        {
            var (from, to) = (route.Relation.Str("from"), route.Relation.Str("to"));
            if (from == to || route.Relation.Str("variant") == "dashed") continue;
            incoming.Add(to ?? "undefined");
            outgoing.Add(from ?? "undefined");
        }
        var roots = outgoing.Where(id => !incoming.Has(id)).Select(id => boxes.Get(id)!).ToList();
        var bottomBand = minY + spanY * 0.68;
        var sunkenRoots = roots.Count > 0 && roots.All(card => card.Cy > bottomBand)
            && cards.Any(card => card.Y == minY && !roots.Contains(card)) ? 1 : 0;
        return new(leadingVoid, sunkenRoots, leadingVoid + sunkenRoots);
    }

    public static SpanMeasures RouteSpanMeasures(IReadOnlyList<SceneRoute> routes, JsMap<string, Box> boxes, double[] viewBox)
    {
        var spans = routes.Select(route =>
        {
            var from = boxes.Get(route.Relation.Str("from") ?? "undefined")!;
            var to = boxes.Get(route.Relation.Str("to") ?? "undefined")!;
            var separation = Math.Abs(to.Cx - from.Cx) + Math.Abs(to.Cy - from.Cy);
            var length = RoutingGeometry.RouteLength(route.Points);
            return new RouteSpan(length, Math.Max(0, Geometry.NormalizeRoutePoints(route.Points).Count - 2),
                separation != 0 && !double.IsNaN(separation) ? length / separation : null);
        }).ToList();
        double total = 0;
        foreach (var span in spans) total += span.Length;
        return new(spans, total, Js.MaxOf(spans.Select(span => span.Length), 0) / Js.Hypot(viewBox[0], viewBox[1]));
    }

    public static bool CardsHaveClearance(JsMap<string, Box> boxes)
    {
        var cards = boxes.Values.ToList();
        for (var index = 0; index < cards.Count; index++)
            for (var other = index + 1; other < cards.Count; other++)
                if (Geometry.RectsOverlap(cards[index], cards[other], 24)) return false;
        return true;
    }

    sealed class Layer(Box box)
    {
        public List<Box> Boxes { get; } = [box];
        public double Start;
        public double End;
    }

    sealed class Band(string key)
    {
        public string Key { get; } = key;
        public List<Box> Slots { get; } = [];
        public List<Box> Order { get; } = [];
    }

    // `layerOrder(...)` returns `[{ moved, improvement }]`.
    internal sealed record LayerCandidate(JsMap<string, Box> Moved, int Improvement);

    internal static List<LayerCandidate> LayerOrder(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, bool vertical, bool bestOnly = false)
    {
        var along = vertical ? 1 : 0;
        var across = 1 - along;
        double AlongCenter(Box box) => Pos(box, along) + Size(box, along) / 2;
        double AcrossCenter(Box box) => Pos(box, across) + Size(box, across) / 2;
        string Scope(Box box) => string.Concat(frames.Select(frame => frame.Wraps.Contains(box.Id) ? "1" : "0"));
        var layers = new List<Layer>();
        var rank = new JsMap<string, int>();
        var baseline = new JsMap<string, double>();
        var sorted = components.Values.ToList();
        Js.Sort(sorted, (a, b) => AlongCenter(a) - AlongCenter(b));
        foreach (var box in sorted)
        {
            var layer = layers.Count > 0 ? layers[^1] : null;
            if (layer is not null && Pos(box, along) < layer.End && Pos(box, along) + Size(box, along) > layer.Start)
            {
                layer.Boxes.Add(box);
                layer.Start = Math.Max(layer.Start, Pos(box, along));
                layer.End = Math.Min(layer.End, Pos(box, along) + Size(box, along));
            }
            else
            {
                layers.Add(new Layer(box) { Start = Pos(box, along), End = Pos(box, along) + Size(box, along) });
            }
            rank.Set(box.Id, layers.Count - 1);
            baseline.Set(box.Id, AcrossCenter(box));
        }
        if (layers.Count < 2) return [];
        // Only exchange sibling slots. A structural frame still owns the same
        // cards, and a layer cannot trade slots across a frame interface.
        var bands = layers.Select(layer =>
        {
            var groups = new List<Band>();
            Js.Sort(layer.Boxes, (a, b) => AcrossCenter(a) - AcrossCenter(b));
            foreach (var box in layer.Boxes)
            {
                var key = Scope(box);
                if (groups.Count == 0 || groups[^1].Key != key) groups.Add(new Band(key));
                groups[^1].Slots.Add(box);
                groups[^1].Order.Add(box);
            }
            return groups;
        }).ToList();
        if (!bands.Any(groups => groups.Any(band => band.Slots.Count > 1))) return [];

        var neighbors = new JsMap<string, List<string>>();
        foreach (var id in components.Keys) neighbors.Set(id, []);
        foreach (var conn in connections)
        {
            var (from, to) = (conn.Str("from"), conn.Str("to"));
            if (from == to) continue;
            neighbors.Get(from!)!.Add(to!);
            neighbors.Get(to!)!.Add(from!);
        }
        var cross = baseline.Clone();
        void Update(Band band)
        {
            var position = Pos(band.Slots[0], across);
            for (var index = 0; index < band.Order.Count; index++)
            {
                var box = band.Order[index];
                cross.Set(box.Id, position + Size(box, across) / 2);
                if (index + 1 < band.Slots.Count)
                {
                    var next = band.Slots[index + 1];
                    position += Size(box, across) + Pos(next, across) - Pos(band.Slots[index], across) - Size(band.Slots[index], across);
                }
            }
        }
        int Score()
        {
            // A skipped layer is a virtual point on the line between the real
            // endpoints. Intersecting the lines includes every strip they cross.
            Pt Position(string? id) => id is not null && rank.Has(id) ? new(rank.Get(id), cross.Get(id)) : new(double.NaN, double.NaN);
            var total = 0;
            for (var index = 0; index < connections.Count; index++)
            {
                var conn = connections[index];
                for (var other = index + 1; other < connections.Count; other++)
                    if (Geometry.ProperSegmentIntersection(Position(conn.Str("from")), Position(conn.Str("to")),
                        Position(connections[other].Str("from")), Position(connections[other].Str("to"))) is not null) total += 1;
            }
            return total;
        }
        var candidates = new List<LayerCandidate>();
        var initial = bestOnly ? Score() : 0;
        var best = initial;
        void Snapshot()
        {
            var crossings = bestOnly ? Score() : 0;
            if (bestOnly && crossings >= best) return;
            var moved = components.Clone();
            foreach (var (id, center) in cross.Entries)
            {
                if (center == baseline.Get(id)) continue;
                var box = components.Get(id)!;
                moved.Set(id, vertical ? Move(box, center - box.Width / 2, box.Y) : Move(box, box.X, center - box.Height / 2));
            }
            if (moved.Entries.Any(entry => !ReferenceEquals(entry.Value, components.Get(entry.Key))))
            {
                if (bestOnly)
                {
                    candidates.Clear();
                    best = crossings;
                }
                candidates.Add(new(moved, initial - best));
            }
        }

        foreach (var direction in new[] { 1, -1, 1, -1 })
        {
            var order = direction == 1 ? bands : Enumerable.Reverse(bands).ToList();
            foreach (var layer in order)
            {
                foreach (var band in layer)
                {
                    if (band.Order.Count < 2) continue;
                    var preferred = new JsMap<string, double>();
                    foreach (var box in band.Order)
                    {
                        var id = box.Id;
                        var peers = neighbors.Get(id)!.Where(other => (rank.Get(id) - rank.Get(other)) * direction > 0).ToList();
                        var start = cross.Get(id);
                        double total = 0;
                        foreach (var other in peers) total = total + start + (cross.Get(other) - start) / Math.Abs(rank.Get(id) - rank.Get(other));
                        preferred.Set(id, peers.Count > 0 ? total / peers.Count : baseline.Get(id));
                    }
                    Js.Sort(band.Order, (a, b) => Js.Or(preferred.Get(a.Id) - preferred.Get(b.Id), baseline.Get(a.Id) - baseline.Get(b.Id)));
                    Update(band);
                }
            }
            Snapshot();
        }

        var crossingCount = Score();
        foreach (var groups in bands)
        {
            foreach (var band in groups)
            {
                for (var index = 1; index < band.Order.Count && crossingCount != 0; index += 1)
                {
                    void Swap()
                    {
                        (band.Order[index - 1], band.Order[index]) = (band.Order[index], band.Order[index - 1]);
                        Update(band);
                    }
                    Swap();
                    var next = Score();
                    if (next < crossingCount) crossingCount = next;
                    else Swap();
                }
            }
        }
        Snapshot();
        return candidates;
    }

    static IEnumerable<JsMap<string, Box>> AlignedLeafPositions(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, IReadOnlyList<CrossingPair> crossingPairs)
    {
        var right = Js.MaxOf(components.Values.Select(box => box.X + box.Width));
        var bottom = Js.MaxOf(components.Values.Select(box => box.Y + box.Height));
        const double gap = 24;
        static double Beside(double start, double span, double origin, double depth) => start + span <= origin ? origin - span - gap
            : start >= origin + depth ? origin + depth + gap : start;
        var flat = new JsSet<JsonObject>();
        foreach (var pair in crossingPairs)
        {
            flat.Add(pair.Relation);
            flat.Add(pair.Other);
        }
        foreach (var conn in flat)
        {
            foreach (var (id, peerId) in new[] { (conn.Str("from"), conn.Str("to")), (conn.Str("to"), conn.Str("from")) })
            {
                if (connections.Any(other => !ReferenceEquals(other, conn) && (other.Str("from") == id || other.Str("to") == id))) continue;
                var box = components.Get(id ?? "undefined")!;
                var peer = components.Get(peerId ?? "undefined")!;
                if (frames.Any(frame => Wraps(frame, id) != Wraps(frame, peerId))) continue;
                var centeredX = peer.Cx - box.Width / 2;
                var centeredY = peer.Cy - box.Height / 2;
                var nearX = Beside(box.X, box.Width, peer.X, peer.Width);
                var nearY = Beside(box.Y, box.Height, peer.Y, peer.Height);
                foreach (var candidate in new[]
                {
                    Move(box, centeredX, box.Y),
                    Move(box, box.X, centeredY),
                    // Try the corners of the adjacent lane when direct alignment still
                    // puts the branch across a route which skips this peer's layer.
                    Move(box, peer.X - box.Width - gap, nearY),
                    Move(box, peer.X + peer.Width + gap, nearY),
                    Move(box, nearX, peer.Y - box.Height - gap),
                    Move(box, nearX, peer.Y + peer.Height + gap),
                })
                {
                    if (candidate.X == box.X && candidate.Y == box.Y) continue;
                    if (candidate.X < 0 || candidate.Y < 0 || candidate.X + candidate.Width > right || candidate.Y + candidate.Height > bottom
                        || components.Values.Any(other => !ReferenceEquals(other, box) && Geometry.RectsOverlap(candidate, other, gap))) continue;
                    yield return components.With(id ?? "undefined", candidate);
                }
            }
        }
    }

    public static IEnumerable<JsMap<string, Box>> CrossingPlacementCandidates(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, IReadOnlyList<CrossingPair> crossingPairs)
    {
        var seen = new JsSet<string>();
        foreach (var candidates in new[]
        {
            LayerOrder(components, connections, frames, true).Select(candidate => candidate.Moved).ToList(),
            LayerOrder(components, connections, frames, false).Select(candidate => candidate.Moved).ToList(),
            AlignedLeafPositions(components, connections, frames, crossingPairs),
        })
        {
            foreach (var moved in candidates)
            {
                var signature = PositionSignature(moved);
                if (seen.Has(signature)) continue;
                seen.Add(signature);
                yield return moved;
            }
        }
    }

    public static IEnumerable<JsMap<string, Box>> FrameAttachmentCandidates(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, IReadOnlyList<CrossingPair> crossingPairs)
    {
        const double gap = 16;
        var endpoints = new JsSet<string>();
        foreach (var pair in crossingPairs)
            foreach (var relation in new[] { pair.Relation, pair.Other })
            {
                endpoints.Add(relation.Str("from") ?? "undefined");
                endpoints.Add(relation.Str("to") ?? "undefined");
            }
        foreach (var id in endpoints)
        {
            var neighbors = new JsSet<string>();
            foreach (var conn in connections)
            {
                if (conn.Str("from") == id) neighbors.Add(conn.Str("to") ?? "undefined");
                else if (conn.Str("to") == id) neighbors.Add(conn.Str("from") ?? "undefined");
            }
            if (neighbors.Count < 2 || neighbors.Has(id)) continue;
            var box = components.Get(id)!;
            foreach (var frame in frames)
            {
                if (frame.Wraps.Contains(id) || !neighbors.All(peer => frame.Wraps.Contains(peer))) continue;
                var peers = neighbors.Select(peer => components.Get(peer)!).ToList();
                double Mean(Func<Box, double> key)
                {
                    double total = 0;
                    foreach (var peer in peers) total += key(peer);
                    return total / peers.Count;
                }
                // A shared dependency can approach its own frame from the spare lane
                // before the next layer. Keep it on the same side of the frame.
                var options = new List<Box>();
                if (box.Y >= frame.Y + frame.Height) options.Add(Move(box, Mean(peer => peer.Cx) - box.Width / 2, frame.Y + frame.Height + gap));
                if (box.Y + box.Height <= frame.Y) options.Add(Move(box, Mean(peer => peer.Cx) - box.Width / 2, frame.Y - box.Height - gap));
                if (box.X >= frame.X + frame.Width) options.Add(Move(box, frame.X + frame.Width + gap, Mean(peer => peer.Cy) - box.Height / 2));
                if (box.X + box.Width <= frame.X) options.Add(Move(box, frame.X - box.Width - gap, Mean(peer => peer.Cy) - box.Height / 2));
                foreach (var candidate in options)
                {
                    if (candidate.X < 0 || candidate.Y < 0
                        || components.Values.Any(other => !ReferenceEquals(other, box) && Geometry.RectsOverlap(candidate, other, gap))) continue;
                    yield return components.With(id, candidate);
                }
            }
        }
    }

    // ---- junction-placement.mjs ----------------------------------------------------------------------------------------

    internal static List<(Pt Start, Pt End)> Segments(IReadOnlyList<Pt> points)
    {
        var segments = new List<(Pt, Pt)>();
        for (var index = 1; index < points.Count; index++) segments.Add((points[index - 1], points[index]));
        return segments;
    }

    // The first clear straight (or, unless straightOnly, one-bend) path between two cards; null when there is none.
    internal static List<Pt>? ProjectedPath(Box from, Box to, IReadOnlyList<Box> others, bool straightOnly = false)
    {
        bool Clear(Pt start, Pt end) => others.All(box => !Geometry.SegmentIntersectsRect(new Segment(start, end), box, 6));
        var paths = new List<List<Pt>>();
        foreach (var axis in new[] { 0, 1 })
        {
            var across = 1 - axis;
            var forward = Center(from, axis) < Center(to, axis);
            var start = Pos(from, axis) + (forward ? Size(from, axis) : 0);
            var end = Pos(to, axis) + (forward ? 0 : Size(to, axis));
            if (forward ? end <= start : end >= start) continue;
            Pt Point(double a, double b) => axis != 0 ? new(b, a) : new(a, b);
            var lo = Math.Max(Pos(from, across), Pos(to, across)) + 8;
            var hi = Math.Min(Pos(from, across) + Size(from, across), Pos(to, across) + Size(to, across)) - 8;
            if (lo <= hi)
            {
                foreach (var lane in new[] { (lo + hi) / 2, lo, hi })
                {
                    var a = Point(start, lane);
                    var b = Point(end, lane);
                    if (Clear(a, b)) return [a, b];
                }
            }
            if (straightOnly) continue;
            {
                var lane = Center(from, across);
                var corner = Point(Center(to, axis), lane);
                var a = Point(start, lane);
                var b = Point(Center(to, axis), Pos(to, across) + (lane > Center(to, across) ? Size(to, across) : 0));
                if (Math.Abs(lane - Center(to, across)) > Size(to, across) / 2 && Clear(a, corner) && Clear(corner, b))
                    paths.Add([a, corner, b]);
            }
        }
        return paths.Count > 0 ? paths[0] : null;
    }

    public static (int Bends, int Avoidable) JunctionBends(ArchScene scene)
    {
        var bends = 0;
        var avoidable = 0;
        foreach (var route in scene.Routes)
        {
            var steps = Segments(Geometry.NormalizeRoutePoints(route.Points));
            var count = Math.Max(0, steps.Count - 1);
            bends += count;
            var relation = route.Relation;
            if (count == 0 || relation.Str("from") == relation.Str("to")) continue;
            var from = scene.Boxes.Get(relation.Str("from") ?? "undefined")!;
            var to = scene.Boxes.Get(relation.Str("to") ?? "undefined")!;
            var others = scene.Boxes.Values.Where(box => !ReferenceEquals(box, from) && !ReferenceEquals(box, to)).ToList();
            if (ProjectedPath(from, to, others, true) is not null
                || (count > 1 && (ProjectedPath(from, to, others) is not null || ProjectedPath(to, from, others) is not null))) avoidable++;
            for (var i = 1; i + 1 < steps.Count; i++)
            {
                var (start, end) = steps[i];
                var before = (X: steps[i - 1].End.X - steps[i - 1].Start.X, Y: steps[i - 1].End.Y - steps[i - 1].Start.Y);
                var after = (X: steps[i + 1].End.X - steps[i + 1].Start.X, Y: steps[i + 1].End.Y - steps[i + 1].Start.Y);
                if (Math.Abs(start.X - end.X) + Math.Abs(start.Y - end.Y) < 28 && (before.X * after.X > 0 || before.Y * after.Y > 0))
                {
                    avoidable++;
                    break;
                }
            }
        }
        return (bends, avoidable);
    }

    // ---- label-spacing-placement.mjs -----------------------------------------------------------------------------------

    public static bool LabelBesideStraightShaft(SceneRoute? route, LabelRect? label)
    {
        const double epsilon = 0.0001;
        if (label is null || route is null || route.Points.Count != 2) return false;
        var (start, end) = (route.Points[0], route.Points[1]);
        var horizontal = start.Y == end.Y;
        if (!horizontal && start.X != end.X) return false;
        var axis = horizontal ? 0 : 1;
        var low = horizontal ? label.X : label.Y;
        var high = low + (horizontal ? label.Width : label.Height);
        if (low < Math.Min(RoutingGeometry.Coord(start, axis), RoutingGeometry.Coord(end, axis)) - epsilon
            || high > Math.Max(RoutingGeometry.Coord(start, axis), RoutingGeometry.Coord(end, axis)) + epsilon) return false;
        var gap = Geometry.SegmentRectClearanceWithin(new(start, end), label, 6 + epsilon);
        return gap is { } value && value > 0 && value <= 6 + epsilon;
    }

    // ---- frame-lane-placement.mjs --------------------------------------------------------------------------------------

    sealed record LaneMove(JsMap<string, Box> Moved, double Cost);

    // Rank inexpensive geometric proxies first. The caller routes only a few
    // proposals and checks the finished scene, including labels and frame titles.
    public static List<JsMap<string, Box>> FrameLanePlacements(ArchScene scene, IReadOnlyList<JsonObject> connections,
        IEnumerable<string> affected, Func<JsMap<string, Box>, List<ArchBoundary>> boundsFor)
    {
        const double gap = 40;
        // Proxy costs trade route distance against card hits and crossings.
        const double cardHitCost = 180;
        const double crossingCost = 300;
        var (boxes, viewBox) = (scene.Boxes, scene.ViewBox);
        var neighbors = new JsMap<string, JsSet<string>>();
        foreach (var id in boxes.Keys) neighbors.Set(id, []);
        foreach (var conn in connections)
        {
            var (from, to) = (conn.Str("from"), conn.Str("to"));
            if (from == to) continue;
            neighbors.Get(from!)!.Add(to!);
            neighbors.Get(to!)!.Add(from!);
        }
        var scope = new JsMap<string, string>();
        foreach (var id in boxes.Keys)
            scope.Set(id, string.Concat(scene.Titles.Boundaries.Select(frame => frame.Wraps.Contains(id) ? "1" : "0")));
        bool SameScope(Box a, Box b) => scope.Get(a.Id) == scope.Get(b.Id);
        bool DirectlyLinked(Box a, Box b) => neighbors.Get(a.Id)!.Has(b.Id);
        // Preserve a downward chain inside a frame when it ends at an external
        // leaf. A single-row group does not imply a vertical reading direction.
        var sources = connections.Select(conn => conn.Str("from")!).ToHashSet();
        static bool Above(Box a, Box b) => a.Y + a.Height <= b.Y;
        var drops = connections.Where(conn =>
        {
            var (from, to) = (boxes.Get(conn.Str("from")!)!, boxes.Get(conn.Str("to")!)!);
            return !sources.Contains(to.Id) && neighbors.Get(to.Id)!.Count == 1 && !SameScope(from, to) && Above(from, to)
                && connections.Any(edge => edge.Str("to") == from.Id && boxes.Get(edge.Str("from")!)! is var source
                    && SameScope(source, from) && Above(source, from));
        }).ToList();
        double Score(JsMap<string, Box> moved)
        {
            double cost = 0;
            var segments = connections.Select(conn =>
            {
                var a = moved.Get(conn.Str("from")!)!;
                var b = moved.Get(conn.Str("to")!)!;
                return (A: a, B: b, Start: new Pt(a.Cx, a.Cy), End: new Pt(b.Cx, b.Cy));
            }).ToList();
            for (var index = 0; index < segments.Count; index++)
            {
                var (a, b, start, end) = segments[index];
                cost += Math.Abs(a.Cx - b.Cx) + Math.Abs(a.Cy - b.Cy);
                foreach (var box in moved.Values)
                    if (!ReferenceEquals(box, a) && !ReferenceEquals(box, b) && Geometry.SegmentIntersectsRect(new Segment(start, end), box, 8)) cost += cardHitCost;
                for (var other = 0; other < index; other += 1)
                    if (Geometry.ProperSegmentIntersection(start, end, segments[other].Start, segments[other].End) is not null) cost += crossingCost;
            }
            return cost;
        }
        var seen = new JsSet<string>();
        seen.Add(PositionSignature(boxes));
        List<LaneMove> Proposals(JsMap<string, Box> current)
        {
            var moves = new List<LaneMove>();
            void Offer(params Box[] replacements)
            {
                var moved = current.Clone();
                foreach (var box in replacements) moved.Set(box.Id, box);
                if (drops.Any(edge => Above(moved.Get(edge.Str("to")!)!, moved.Get(edge.Str("from")!)!))) return;
                foreach (var box in replacements)
                {
                    if (box.X < 24 || box.Y < 24 || box.X + box.Width > viewBox[0] - 24 || box.Y + box.Height > viewBox[1] - 24
                        || moved.Values.Any(other => !ReferenceEquals(other, box) && Geometry.RectsOverlap(box, other, 24))) return;
                    // Keep the reading direction of links that were aligned before the move.
                    var previous = boxes.Get(box.Id)!;
                    foreach (var id in neighbors.Get(box.Id)!)
                    {
                        var old = boxes.Get(id)!;
                        var peer = moved.Get(id)!;
                        if (!SameScope(previous, old)) continue;
                        if ((previous.Cx == old.Cx && (previous.Cy - old.Cy) * (box.Cy - peer.Cy) <= 0)
                            || (previous.Cy == old.Cy && (previous.Cx - old.Cx) * (box.Cx - peer.Cx) <= 0)) return;
                    }
                }
                var key = PositionSignature(moved);
                if (seen.Has(key)) return;
                seen.Add(key);
                if (boundsFor(moved).Any(frame => moved.Values.Any(box =>
                    !frame.Wraps.Contains(box.Id) && Geometry.RectsOverlap(box, frame, 12)))) return;
                moves.Add(new(moved, Score(moved)));
            }
            var frames = boundsFor(current);
            foreach (var id in affected)
            {
                var box = current.Get(id)!;
                var peers = neighbors.Get(id)!.Select(peer => current.Get(peer)!).ToList();
                foreach (var other in current.Values.ToList())
                {
                    if (ReferenceEquals(other, box) || DirectlyLinked(box, other) || !SameScope(box, other)) continue;
                    if (Math.Abs(box.Cx - other.Cx) > 8 && Math.Abs(box.Cy - other.Cy) > 8) continue;
                    Offer(Position(box, other.Cx, other.Cy), Position(other, box.Cx, box.Cy));
                }
                foreach (var peer in peers)
                {
                    Offer(Position(box, box.Cx, peer.Cy));
                    Offer(Position(box, peer.Cx, box.Cy));
                }
                foreach (var frame in frames)
                {
                    if (frame.Wraps.Contains(id) || !peers.Any(peer => frame.Wraps.Contains(peer.Id))) continue;
                    foreach (var peer in peers)
                    {
                        if (!frame.Wraps.Contains(peer.Id)) continue;
                        var sideGap = Js.MaxOf(drops.Where(edge => edge.Str("from") == peer.Id && edge.Str("to") == id)
                            .Select(RoutingGeometry.HorizontalLabelClearance), gap);
                        Offer(Position(box, frame.X - sideGap - box.Width / 2, peer.Cy));
                        // Align along the existing side as well, keeping its label corridor.
                        if (box.X + box.Width <= frame.X || box.X >= frame.X + frame.Width) Offer(Position(box, box.Cx, peer.Cy));
                        if (box.Y + box.Height <= frame.Y || box.Y >= frame.Y + frame.Height) Offer(Position(box, peer.Cx, box.Cy));
                        Offer(Position(box, frame.X + frame.Width + sideGap + box.Width / 2, peer.Cy));
                        Offer(Position(box, peer.Cx, frame.Y - gap - box.Height / 2));
                        Offer(Position(box, peer.Cx, frame.Y + frame.Height + gap + box.Height / 2));
                    }
                }
            }
            return moves;
        }
        var beam = new List<LaneMove> { new(boxes, 0) };
        var ordered = new List<LaneMove>();
        for (var round = 0; round < 4; round += 1)
        {
            var next = beam.SelectMany(move => Proposals(move.Moved)).ToList();
            Js.Sort(next, (a, b) => a.Cost - b.Cost);
            beam = next.Take(6).ToList();
            ordered.AddRange(beam);
        }
        Js.Sort(ordered, (a, b) => a.Cost - b.Cost);
        var ranked = ordered.Select(move => move.Moved).ToList();
        if (drops.Count == 0) return ranked;
        // Several nearly identical alignments of one leaf can consume the whole
        // routing allowance. Try a different side or peer order before a third
        // minor adjustment to the same arrangement.
        var groups = new List<List<JsMap<string, Box>>>();
        var later = new List<JsMap<string, Box>>();
        foreach (var moved in ranked)
        {
            var peers = groups.Find(group => moved.Entries.All(entry =>
                Math.Abs(entry.Value.Cx - group[0].Get(entry.Key)!.Cx) < gap && Math.Abs(entry.Value.Cy - group[0].Get(entry.Key)!.Cy) < gap));
            if (peers is null) groups.Add([moved]);
            else (peers.Count < 2 ? peers : later).Add(moved);
        }
        return [.. groups.SelectMany(group => group), .. later];
    }
}
