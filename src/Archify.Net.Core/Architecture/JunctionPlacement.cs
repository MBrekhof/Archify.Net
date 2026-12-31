using System.Text.Json.Nodes;

namespace Archify.Net;

// junctionCandidates' `{ boxes, junction, sideFor }`.
internal sealed record JunctionProposal(JsMap<string, Box> Boxes, string Junction, Func<JsonObject, string, string?> SideFor);
// denseTerminalCandidates' `{ boxes, terminal?, compactedSink? }`.
internal sealed record DenseTerminalProposal(JsMap<string, Box> Boxes, string? Terminal = null, bool CompactedSink = false);

// junction-placement.mjs at v3.5.0: junctionCandidates and denseTerminalCandidates (with clearsFrames, compactSinkSlots,
// transposeFrame). junctionBends, projectedPath and segments are in PlacementCandidates.Shared.cs; junction-placement's
// `move(box, cx, cy)` is Position, its `length` is RoutingGeometry.RouteLength.
public static partial class PlacementCandidates
{
    // The score combines route cost, crossings, neighbor distance, and port room.
    const double junctionLongLinkThreshold = 180;
    const double junctionCrossingCost = 100;
    const double junctionNeighborDistanceWeight = 0.12;
    const double junctionLaneOrderCost = 0.045;

    sealed record JunctionCandidate(Box Moved, JsMap<JsonObject, (string Source, string Target)> Sides, double Score);

    internal static List<JunctionProposal> JunctionCandidates(ArchScene scene, int limit)
    {
        var (boxes, routes, viewBox) = (scene.Boxes, scene.Routes, scene.ViewBox);
        var incoming = new JsMap<string, JsSet<string>>();
        var outgoing = new JsMap<string, JsSet<string>>();
        static void Add(JsMap<string, JsSet<string>> map, string id, string peer)
        {
            if (!map.Has(id)) map.Set(id, []);
            map.Get(id)!.Add(peer);
        }
        foreach (var route in routes)
        {
            var (from, to) = (route.Relation.Str("from") ?? "undefined", route.Relation.Str("to") ?? "undefined");
            if (from == to || route.Relation.Str("variant") == "dashed") continue;
            Add(outgoing, from, to);
            Add(incoming, to, from);
        }
        var cards = boxes.Values.ToList();
        var proposals = new List<JunctionCandidate>();
        var frames = scene.Titles.Boundaries;
        var routeSegments = routes.Select(route => Segments(route.Points)).ToList();
        var routeLengths = routes.Select(route => RoutingGeometry.RouteLength(route.Points)).ToList();
        static bool Touches(SceneRoute route, string id) => route.Relation.Str("from") == id || route.Relation.Str("to") == id;
        foreach (var direction in new[] { incoming, outgoing })
        {
            foreach (var (id, peers) in direction.Entries)
            {
                if (peers.Count < 3) continue;
                var hub = boxes.Get(id)!;
                var links = routes.Where(route => Touches(route, id)).ToList();
                if (links.Count(link => RoutingGeometry.RouteLength(link.Points) >= junctionLongLinkThreshold) < 2) continue;
                var neighbors = peers.Select(peer => boxes.Get(peer)!).ToList();
                var otherCards = cards.Where(box => !ReferenceEquals(box, hub)).ToList();
                double labelGap = 92;
                foreach (var link in links) labelGap = Math.Max(labelGap, RoutingGeometry.HorizontalLabelClearance(link.Relation));
                var centers = new[] { 0, 1 }.Select(axis =>
                {
                    double sum = 0;
                    foreach (var box in neighbors) sum += Center(box, axis);
                    var coordinates = new JsSet<double> { Center(hub, axis), sum / neighbors.Count };
                    foreach (var box in neighbors)
                    {
                        coordinates.Add(Center(box, axis));
                        // To run a vertical shaft past a neighbor, the hub's outermost
                        // usable port must reach beyond the neighbor's edge.
                        var offset = axis != 0 ? 20 : Math.Max(20,
                            (box.Width - hub.Width) / 2 + RoutingGeometry.AUTOMATIC_PORT_CORNER_GUTTER + RoutingGeometry.BYPASS_CLEARANCE);
                        coordinates.Add(Center(box, axis) + offset);
                        coordinates.Add(Center(box, axis) - offset);
                        foreach (var gap in axis != 0 ? new double[] { 40, 68 } : [92, labelGap])
                        {
                            coordinates.Add(Pos(box, axis) - gap - Size(hub, axis) / 2);
                            coordinates.Add(Pos(box, axis) + Size(box, axis) + gap + Size(hub, axis) / 2);
                        }
                    }
                    // Adjacent lanes may both reach the junction through overlapping
                    // ports even when the mean of the whole group misses their span.
                    var ordered = neighbors.ToList();
                    Js.Sort(ordered, (a, b) => Center(a, axis) - Center(b, axis));
                    for (var i = 1; i < ordered.Count; i++) coordinates.Add((Center(ordered[i - 1], axis) + Center(ordered[i], axis)) / 2);
                    foreach (var box in otherCards)
                    {
                        var gap = axis != 0 ? 68 : labelGap;
                        coordinates.Add(Pos(box, axis) - gap - Size(hub, axis) / 2);
                        coordinates.Add(Pos(box, axis) + Size(box, axis) + gap + Size(hub, axis) / 2);
                    }
                    return coordinates;
                }).ToList();
                var fixedSegments = routeSegments.Where((_, i) => !Touches(routes[i], id)).SelectMany(segments => segments).ToList();
                double before = 0;
                for (var i = 0; i < routeLengths.Count; i++) before = before + (Touches(routes[i], id) ? routeLengths[i] : 0);
                var candidates = new List<JunctionCandidate>();
                foreach (var x in centers[0])
                {
                    foreach (var y in centers[1])
                    {
                        if (x == hub.Cx && y == hub.Cy) continue;
                        var moved = Position(hub, x, y);
                        if (moved.X < 48 || moved.Y < 48 || moved.X + moved.Width > viewBox[0] - 40
                            || moved.Y + moved.Height > viewBox[1] - 40 || otherCards.Any(box => Geometry.RectsOverlap(moved, box, 32))
                            || frames.Any(frame => !frame.Wraps.Contains(id) && Geometry.RectsOverlap(moved, frame, 12))) continue;
                        var occupied = fixedSegments.ToList();
                        double estimate = 0;
                        var crossings = 0;
                        double portRoom = 0;
                        var sides = new JsMap<JsonObject, (string, string)>();
                        foreach (var link in links)
                        {
                            var relation = link.Relation;
                            var from = relation.Str("from") == id ? moved : boxes.Get(relation.Str("from") ?? "undefined")!;
                            var to = relation.Str("to") == id ? moved : boxes.Get(relation.Str("to") ?? "undefined")!;
                            var others = otherCards.Where(box => !ReferenceEquals(box, from) && !ReferenceEquals(box, to)).ToList();
                            var path = ProjectedPath(from, to, others) ?? ReversedPath(ProjectedPath(to, from, others));
                            if (path is null)
                            {
                                estimate += Math.Abs(from.Cx - to.Cx) + Math.Abs(from.Cy - to.Cy) + 60;
                                continue;
                            }
                            estimate += RoutingGeometry.RouteLength(path) + (path.Count - 2) * 20;
                            if (path.Count == 2)
                            {
                                var axis = path[0].X == path[1].X ? 0 : 1;
                                portRoom += Math.Min(60, Math.Min(Pos(from, axis) + Size(from, axis), Pos(to, axis) + Size(to, axis))
                                    - Math.Max(Pos(from, axis), Pos(to, axis)));
                            }
                            foreach (var (a, b) in Segments(path))
                            {
                                foreach (var (c, d) in occupied)
                                    if (Geometry.ProperSegmentIntersection(a, b, c, d) is not null) crossings++;
                                occupied.Add((a, b));
                            }
                            static string Side(Pt point, Box box) => point.X == box.X ? "left" : point.X == box.X + box.Width ? "right"
                                : point.Y == box.Y ? "top" : "bottom";
                            sides.Set(relation, (Side(path[0], from), Side(path[^1], to)));
                        }
                        if (estimate >= before - 48) continue;
                        double distance = 0;
                        foreach (var box in neighbors) distance = distance + Math.Abs(x - box.Cx) + Math.Abs(y - box.Cy);
                        var score = (estimate + crossings * junctionCrossingCost + distance * junctionNeighborDistanceWeight - portRoom) / before;
                        candidates.Add(new(moved, sides, score));
                    }
                }
                Js.Sort(candidates, (a, b) => a.Score - b.Score);
                double Spread(int axis)
                {
                    var low = double.PositiveInfinity;
                    var high = double.NegativeInfinity;
                    foreach (var box in neighbors)
                    {
                        low = Math.Min(low, Center(box, axis));
                        high = Math.Max(high, Center(box, axis));
                    }
                    return high - low;
                }
                var along = Spread(0) < Spread(1) ? 0 : 1;
                var across = 1 - along;
                var seen = new JsSet<string>();
                var testedPerLane = new JsMap<double, int>();
                foreach (var (moved, sides, score) in candidates)
                {
                    var lane = Math.Floor(Center(moved, along) / 64);
                    var key = $"{Js.Num(lane)}:{Js.Num(Js.Round(Center(moved, across) / 16))}";
                    if (seen.Has(key)) continue;
                    seen.Add(key);
                    var order = testedPerLane.Has(lane) ? testedPerLane.Get(lane) : 0;
                    testedPerLane.Set(lane, order + 1);
                    proposals.Add(new(moved, sides, score + order * junctionLaneOrderCost));
                }
            }
        }
        Js.Sort(proposals, (a, b) => a.Score - b.Score);
        return proposals.Take(limit).Select(proposal => new JunctionProposal(boxes.With(proposal.Moved.Id, proposal.Moved), proposal.Moved.Id,
            (relation, endpoint) => proposal.Sides.Has(relation)
                ? endpoint == "source" ? proposal.Sides.Get(relation).Source : proposal.Sides.Get(relation).Target
                : null)).ToList();
    }

    // `projectedPath(...)?.reverse()`.
    static List<Pt>? ReversedPath(List<Pt>? path)
    {
        if (path is null) return null;
        path.Reverse();
        return path;
    }

    // Try open slots for terminals on crossing routes or beside their hubs. Projected
    // paths only prioritize the slots. The renderer routes and checks each finalist.
    static bool ClearsFrames(Box box, IReadOnlyList<ArchBoundary> frames) => frames.All(frame => !Geometry.RectsOverlap(frame, box, 20));

    static List<Box> CompactSinkSlots(Box box, List<Box> parents, List<Box> cards, IReadOnlyList<ArchBoundary> frames)
    {
        List<double> Distances(double cx, double cy) => parents.Select(parent => Math.Abs(parent.Cx - cx) + Math.Abs(parent.Cy - cy)).ToList();
        var before = Distances(box.Cx, box.Cy);
        var xs = new JsSet<double>();
        foreach (var card in cards) xs.Add(card.Cx);
        var ys = new JsSet<double>();
        foreach (var card in cards) ys.Add(card.Cy);
        var slots = new List<(Box Moved, double Total)>();
        foreach (var cx in xs)
        {
            foreach (var cy in ys)
            {
                if (!parents.Any(parent => parent.Cx == cx || parent.Cy == cy)) continue;
                var savings = Distances(cx, cy).Select((distance, i) => before[i] - distance).ToList();
                if (savings.Any(delta => delta < -8)) continue;
                double total = 0;
                foreach (var delta in savings) total += delta;
                if (total < 96) continue;
                var moved = Position(box, cx, cy);
                if (moved.X < 40 || moved.Y < 40 || !ClearsFrames(moved, frames)
                    || cards.Any(card => !ReferenceEquals(card, box) && Geometry.RectsOverlap(card, moved, 28))) continue;
                slots.Add((moved, total));
            }
        }
        Js.Sort(slots, (a, b) => b.Total - a.Total);
        return slots.Take(2).Select(slot => slot.Moved).ToList();
    }

    static DenseTerminalProposal? TransposeFrame(ArchBoundary frame, JsMap<string, Box> boxes, IReadOnlyList<SceneRoute> routes,
        JsSet<JsonObject> affected)
    {
        var wraps = frame.Wraps.ToList();
        if (wraps.Count < 2 || wraps.Count > 3) return null;
        var members = new JsSet<string>();
        foreach (var id in wraps) members.Add(id);
        var peers = wraps.Select(id => boxes.Get(id)).ToList();
        if (peers.Any(peer => peer is null)) return null;
        bool Touches(JsonObject relation) => members.Has(relation.Str("from") ?? "undefined") || members.Has(relation.Str("to") ?? "undefined");
        if (!affected.Any(Touches)
            || routes.Any(route => members.Has(route.Relation.Str("from") ?? "undefined") && members.Has(route.Relation.Str("to") ?? "undefined"))) return null;
        var along = Array.FindIndex([0, 1], axis => peers.All(peer => Math.Abs(Center(peer!, 1 - axis) - Center(peers[0]!, 1 - axis)) <= 8)
            && peers.Any(peer => Center(peer!, axis) != Center(peers[0]!, axis)));
        if (along == -1) return null;
        var acrossAxis = along;
        var axis = 1 - along;
        double Barycenter(Box peer)
        {
            var neighbors = new List<Box>();
            foreach (var route in routes)
            {
                var (from, to) = (route.Relation.Str("from"), route.Relation.Str("to"));
                if (from == peer.Id) neighbors.Add(boxes.Get(to ?? "undefined")!);
                else if (to == peer.Id) neighbors.Add(boxes.Get(from ?? "undefined")!);
            }
            if (neighbors.Count == 0) return Center(peer, axis);
            double sum = 0;
            foreach (var box in neighbors) sum += Center(box, axis);
            return sum / neighbors.Count;
        }
        var origin = Js.MinOf(peers.Select(peer => Pos(peer!, axis)));
        var lane = Js.MinOf(peers.Select(peer => Pos(peer!, acrossAxis))) + Js.MaxOf(peers.Select(peer => Size(peer!, acrossAxis))) / 2;
        var ordered = peers.Select(peer => (Peer: peer!, Order: Barycenter(peer!))).ToList();
        Js.Sort(ordered, (a, b) => a.Order - b.Order);
        var moved = boxes.Clone();
        var start = origin;
        foreach (var (peer, _) in ordered)
        {
            var nextCenter = start + Size(peer, axis) / 2;
            moved.Set(peer.Id, along == 0 ? Position(peer, lane, nextCenter) : Position(peer, nextCenter, lane));
            start += Size(peer, axis) + 64;
        }
        return CardsHaveClearance(moved) ? new(moved) : null;
    }

    sealed record RankedSlot(Box Moved, int Conflicts, double Span);
    sealed record OrderedDense(DenseTerminalProposal Proposal, int Order, int Conflicts, double Span);
    sealed record PairedDense(DenseTerminalProposal Proposal, double Distance, double Span);

    internal static List<DenseTerminalProposal> DenseTerminalCandidates(ArchScene scene, IReadOnlyList<CrossingPair> crossingPairs, int limit,
        string? refine)
    {
        var (boxes, routes) = (scene.Boxes, scene.Routes);
        var cards = boxes.Values.ToList();
        var frames = scene.Titles.Boundaries;
        bool Unframed(Box box) => frames.All(frame => !frame.Wraps.Contains(box.Id));
        var affected = new JsSet<JsonObject>();
        foreach (var pair in crossingPairs)
        {
            affected.Add(pair.Relation);
            affected.Add(pair.Other);
        }
        var crossedCards = new JsSet<string>();
        foreach (var relation in affected)
        {
            crossedCards.Add(relation.Str("from") ?? "undefined");
            crossedCards.Add(relation.Str("to") ?? "undefined");
        }
        var crossedFrameMembers = new JsSet<string>();
        foreach (var frame in frames.Where(frame => frame.Wraps.Any(id => crossedCards.Has(id))))
            foreach (var id in frame.Wraps) crossedFrameMembers.Add(id);
        var crossingEndpoints = affected.Select(relation =>
            (From: boxes.Get(relation.Str("from") ?? "undefined")!, To: boxes.Get(relation.Str("to") ?? "undefined")!)).ToList();
        bool NearCrossing(Box hub) => crossingEndpoints.Any(pair => ReferenceEquals(hub, pair.From) || ReferenceEquals(hub, pair.To)
            || new[] { 0, 1 }.All(axis => Center(hub, axis) >= Math.Min(Center(pair.From, axis), Center(pair.To, axis)) - 24
                && Center(hub, axis) <= Math.Max(Center(pair.From, axis), Center(pair.To, axis)) + 24));
        var proposals = new List<OrderedDense>();
        var refinements = new List<DenseTerminalProposal>();
        var paired = new List<PairedDense>();
        var compacted = new JsMap<Box, List<Box>>();
        var terminals = cards.Where(Unframed).Select(box => (Box: box, Links: routes.Where(route =>
                route.Relation.Str("to") == box.Id || route.Relation.Str("from") == box.Id).ToList()))
            .Where(entry => entry.Links.Count > 0 && !entry.Links.Any(link => link.Relation.Str("variant") == "emphasis")).ToList();
        double right = 0;
        foreach (var card in cards) right = Math.Max(right, card.X + card.Width);
        double bottom = 0;
        foreach (var card in cards) bottom = Math.Max(bottom, card.Y + card.Height);
        foreach (var (box, links) in terminals)
        {
            if (links.Any(link => link.Relation.Str("from") == box.Id || affected.Has(link.Relation))) continue;
            var parents = links.Select(link => boxes.Get(link.Relation.Str("from") ?? "undefined")!).ToList();
            var slots = CompactSinkSlots(box, parents, cards, frames);
            if (slots.Count > 0) compacted.Set(box, slots);
        }
        foreach (var (box, links) in terminals)
        {
            Box PeerFor(JsonObject relation) => boxes.Get((relation.Str("from") == box.Id ? relation.Str("to") : relation.Str("from")) ?? "undefined")!;
            var crosses = links.Any(link => affected.Has(link.Relation));
            // A shared sink can occupy a usable frame exit even when its own routes
            // do not cross. Include it when the crossing reaches one of its peers' frames.
            var sink = links.All(link => link.Relation.Str("from") != box.Id)
                && (crosses || (links.Count > 1 && links.Any(link => crossedFrameMembers.Has(link.Relation.Str("from") ?? "undefined"))));
            var secondarySource = links.Any(link => link.Relation.Str("from") == box.Id
                    && link.Relation.Str("to") != box.Id && affected.Has(link.Relation))
                && links.All(link => link.Relation.Str("to") != box.Id || link.Relation.Str("variant") == "dashed");
            var hub = !crosses && links.Count == 1 ? PeerFor(links[0].Relation) : null;
            var corridorLeaf = hub is not null && !ReferenceEquals(hub, box) && NearCrossing(hub);
            if (!sink && !secondarySource && !corridorLeaf) continue;
            var otherCards = cards.Where(other => !ReferenceEquals(other, box)).ToList();
            var fixedSegments = routes.Where(route => !links.Contains(route)).SelectMany(route => Segments(route.Points)).ToList();
            var xs = new JsSet<double>();
            foreach (var card in cards) xs.Add(Math.Min(card.Cx, right - box.Width / 2));
            var ys = new JsSet<double>();
            foreach (var card in cards) ys.Add(card.Cy);
            void AddSlots(Rect rect, double gap)
            {
                xs.Add(rect.X - gap - box.Width / 2);
                xs.Add(rect.X + rect.Width + gap + box.Width / 2);
                ys.Add(rect.Y - 64 - box.Height / 2);
                ys.Add(rect.Y + rect.Height + 64 + box.Height / 2);
            }
            double frameGap = 64;
            foreach (var link in links)
            {
                var gap = Math.Max(64, RoutingGeometry.HorizontalLabelClearance(link.Relation));
                AddSlots(PeerFor(link.Relation), gap);
                frameGap = Math.Max(frameGap, gap);
            }
            foreach (var frame in frames) AddSlots(frame, frameGap);
            bool OpensSlot(Box moved)
            {
                var extraX = moved.X + box.Width - right;
                var extraY = moved.Y + box.Height - bottom;
                var swapsRight = corridorLeaf && box.Cx < hub!.Cx && moved.Cx > hub.Cx;
                var swapsDown = corridorLeaf && box.Cy < hub!.Cy && moved.Cy > hub.Cy;
                return moved.X >= 40 && moved.Y >= 40
                    && extraX <= (swapsRight ? box.Width : 0)
                    && extraY <= (frames.Count > 0 ? box.Height + 96 : swapsDown ? box.Width : 0)
                    && ClearsFrames(moved, frames);
            }
            DenseTerminalProposal ProposalFor(Box moved) => new(boxes.With(box.Id, moved), box.Id);
            // An accepted move can open a route but leave a narrow port lane. Save
            // a few nearby slots for the same terminal if it still crosses a route.
            if (box.Id == refine && crosses)
            {
                foreach (var dx in new double[] { -24, 24 })
                    foreach (var dy in new double[] { -24, 24 })
                    {
                        var moved = Position(box, box.Cx + dx, box.Cy + dy);
                        if (OpensSlot(moved) && otherCards.All(other => !Geometry.RectsOverlap(other, moved, 28))) refinements.Add(ProposalFor(moved));
                    }
            }
            var ranked = new List<RankedSlot>();
            foreach (var cx in xs)
            {
                foreach (var cy in ys)
                {
                    if (cx == box.Cx && cy == box.Cy) continue;
                    var moved = Position(box, cx, cy);
                    if (!OpensSlot(moved)) continue;
                    var blockers = otherCards.Where(other => Geometry.RectsOverlap(other, moved, 28)).ToList();
                    if (blockers.Count > 0)
                    {
                        var blocker = blockers[0];
                        if (!crosses || blockers.Count != 1 || !Geometry.RectsOverlap(blocker, moved)) continue;
                        foreach (var compact in compacted.Get(blocker) ?? [])
                        {
                            if (Geometry.RectsOverlap(compact, moved, 28)) continue;
                            var distance = Math.Abs(blocker.Cx - cx) + Math.Abs(blocker.Cy - cy);
                            double pairedSpan = 0;
                            foreach (var link in links)
                            {
                                var peer = PeerFor(link.Relation);
                                pairedSpan = pairedSpan + Math.Abs(peer.Cx - cx) + Math.Abs(peer.Cy - cy);
                            }
                            var pairedBoxes = boxes.With(box.Id, moved);
                            pairedBoxes.Set(compact.Id, compact);
                            paired.Add(new(new(pairedBoxes, box.Id, true), distance, pairedSpan));
                        }
                        continue;
                    }
                    var misses = 0;
                    var crossings = 0;
                    double span = 0;
                    foreach (var link in links)
                    {
                        var peer = PeerFor(link.Relation);
                        var obstacles = otherCards.Where(other => !ReferenceEquals(other, peer)).ToList();
                        var path = ProjectedPath(peer, moved, obstacles) ?? ProjectedPath(moved, peer, obstacles);
                        if (path is null) misses++;
                        else
                        {
                            foreach (var (a, b) in Segments(path))
                                foreach (var (c, d) in fixedSegments)
                                    if (Geometry.ProperSegmentIntersection(a, b, c, d) is not null) crossings++;
                        }
                        span += Math.Abs(peer.Cx - cx) + Math.Abs(peer.Cy - cy);
                    }
                    // Leave room for the fixed routes when possible. The real router
                    // can still find a better route around a displaced obstacle.
                    var blocks = fixedSegments.Count(segment => Geometry.SegmentIntersectsRect(new Segment(segment.Start, segment.End), moved, 6));
                    ranked.Add(new(moved, misses + crossings + blocks, span));
                }
            }
            var seen = new JsSet<string>();
            Js.Sort(ranked, (a, b) => Js.Or(a.Conflicts - b.Conflicts, a.Span - b.Span));
            foreach (var (moved, conflicts, span) in ranked)
            {
                var slot = $"{Js.Num(Js.Round(moved.Cx / 48))}:{Js.Num(Js.Round(moved.Cy / 48))}";
                if (seen.Has(slot)) continue;
                seen.Add(slot);
                proposals.Add(new(ProposalFor(moved), seen.Count, conflicts, span));
                if (seen.Count == 10) break;
            }
        }
        Js.Sort(proposals, (a, b) => Js.Or(Js.Or(a.Order - b.Order, a.Conflicts - b.Conflicts), a.Span - b.Span));
        var transposed = frames.Select(frame => TransposeFrame(frame, boxes, routes, affected)).OfType<DenseTerminalProposal>().ToList();
        Js.Sort(paired, (a, b) => Js.Or(a.Distance - b.Distance, a.Span - b.Span));
        return [.. JsSlice(proposals.Select(entry => entry.Proposal).ToList(), limit - refinements.Count), .. refinements, .. transposed,
            .. paired.Take(4).Select(entry => entry.Proposal)];
    }

    // `list.slice(0, end)`: a negative end counts from the back.
    static IEnumerable<T> JsSlice<T>(List<T> list, int end) => list.Take(end < 0 ? Math.Max(0, list.Count + end) : end);
}
