using System.Text.Json.Nodes;

namespace Archify.Net;

// nearAlignmentCandidates' `{ relation, boxes }`.
internal sealed record NearAlignmentProposal(JsonObject Relation, JsMap<string, Box> Boxes);
// reflowSmallDiagrams' proposals: sharedSinkColumnCandidates `{ boxes, sideFor, fan }`, chainReflowCandidates
// `{ boxes, axis }`, directLinkCandidates `{ boxes, links, sideFor? }`.
internal sealed record ReflowProposal(JsMap<string, Box> Boxes, Func<JsonObject, string, string?>? SideFor = null,
    JsSet<JsonObject>? Fan = null, int Axis = 0, List<JsonObject>? Links = null);

// automatic-placement-candidates.mjs at v3.3.5: the generators of the local refinement passes (nearAlignmentCandidates,
// sharedSinkColumnCandidates, chainReflowCandidates, obstructedAxis, blockedLinkCount, directLinkCandidates).
public static partial class PlacementCandidates
{
    const double chainReflowWideWidth = 1050;
    const double chainReflowTallHeight = 720;
    const double chainReflowWideLaneExtra = 110;
    const double directLinkWideGap = 104;

    static string FromId(SceneRoute route) => route.Relation.Str("from") ?? "undefined";
    static string ToId(SceneRoute route) => route.Relation.Str("to") ?? "undefined";

    internal static IEnumerable<NearAlignmentProposal> NearAlignmentCandidates(ArchScene scene)
    {
        var boxes = scene.Boxes;
        // Open a lane between the legal port ranges with a small perpendicular
        // nudge. Avoid repacking cards or changing a frame's membership.
        foreach (var route in scene.Routes)
        {
            if (route.Points.Count <= 2) continue;
            var relation = route.Relation;
            var from = boxes.Get(FromId(route))!;
            var to = boxes.Get(ToId(route))!;
            var corridor = RoutingGeometry.FacingPortCorridor(from, to);
            if (corridor is null || corridor.Offset == 0 || double.IsNaN(corridor.Offset)) continue;
            var (axis, low, high, offset) = (corridor.Axis, corridor.Low, corridor.High, corridor.Offset);
            var distance = 8 - (high - low);
            if (distance <= 0 || distance > 24 || distance > Math.Abs(offset)) continue;
            foreach (var (box, change) in new[] { (from, -Math.Sign(offset) * distance), (to, Math.Sign(offset) * distance) })
            {
                if (box.Source["pos"].Truthy()) continue;
                var moved = Move(box, box.X + (axis != 0 ? 0 : change), box.Y + (axis != 0 ? change : 0));
                if (moved.X < 0 || moved.Y < 0 || boxes.Values.Any(other => !ReferenceEquals(other, box) && Geometry.RectsOverlap(other, moved, 12))
                    || scene.Titles.Boundaries.Any(frame => !frame.Wraps.Contains(box.Id)
                        && Geometry.RectsOverlap(frame, moved, 12) && !Geometry.RectsOverlap(frame, box, 12))) continue;
                yield return new(relation, boxes.With(box.Id, moved));
            }
        }
    }

    internal static IEnumerable<ReflowProposal> SharedSinkColumnCandidates(ArchScene scene)
    {
        var boxes = scene.Boxes;
        var incoming = new JsMap<string, JsSet<string>>();
        var outgoing = new JsMap<string, List<JsonObject>>();
        foreach (var id in boxes.Keys)
        {
            incoming.Set(id, []);
            outgoing.Set(id, []);
        }
        foreach (var route in scene.Routes)
        {
            incoming.Get(ToId(route))!.Add(FromId(route));
            outgoing.Get(FromId(route))!.Add(route.Relation);
        }
        var shared = boxes.Values.Where(box => outgoing.Get(box.Id)!.Count == 0 && incoming.Get(box.Id)!.Count >= 2).ToList();
        if (shared.Count < 3 || shared.Count > 5) yield break;
        var hubIds = new JsSet<string>();
        foreach (var sink in shared)
            foreach (var id in incoming.Get(sink.Id)!) hubIds.Add(id);
        if (hubIds.Count < 2 || hubIds.Count > 3) yield break;
        var hubs = hubIds.Select(id => boxes.Get(id)!).ToList();
        Js.Sort(hubs, (a, b) => a.Cy - b.Cy);
        if (hubs.Any(hub => shared.Count(sink => incoming.Get(sink.Id)!.Has(hub.Id)) < 3)) yield break;
        var sinks = boxes.Values.Where(box => outgoing.Get(box.Id)!.Count == 0
            && incoming.Get(box.Id)!.Count > 0 && incoming.Get(box.Id)!.All(id => hubIds.Has(id))).ToList();
        if (sinks.Count > shared.Count + 1) yield break;
        var sinkIds = new JsSet<string>();
        foreach (var sink in sinks) sinkIds.Add(sink.Id);
        var fan = new JsSet<JsonObject>();
        foreach (var hub in hubs)
            foreach (var relation in outgoing.Get(hub.Id)!)
                if (sinkIds.Has(relation.Str("to") ?? "undefined")) fan.Add(relation);
        var entry = boxes.Values.Where(box => incoming.Get(box.Id)!.Count == 0 && outgoing.Get(box.Id)!.Count == 1
            && hubIds.Has(outgoing.Get(box.Id)![0].Str("to") ?? "undefined")).ToList();
        if (hubs.Count + sinks.Count + entry.Count != boxes.Count || entry.Count > 1
            || hubs.Any(hub => outgoing.Get(hub.Id)!.Any(relation => !fan.Has(relation)))) yield break;
        double labelGap = 84;
        foreach (var relation in fan) labelGap = Math.Max(labelGap, RoutingGeometry.HorizontalLabelClearance(relation));
        var withEntry = entry.Count > 0 ? outgoing.Get(entry[0].Id)![0] : null;
        var leftHub = withEntry is not null ? hubs.Find(hub => hub.Id == withEntry.Str("to")) : hubs[0];
        var rightHub = hubs.FindLast(hub => !ReferenceEquals(hub, leftHub))!;
        var leftHubs = hubs.Where(hub => !ReferenceEquals(hub, rightHub)).ToList();
        var leftEdge = Js.MaxOf(leftHubs.Select(hub => hub.Width)) + 48
            + (withEntry is not null ? entry[0].Width + Math.Max(84, RoutingGeometry.HorizontalLabelClearance(withEntry)) : 0);
        var sinkWidth = Js.MaxOf(sinks.Select(sink => sink.Width));

        // A hub on the far side of the column gives its links their own corridor.
        // Keep the entry on the outside so its link does not pass through the fan.
        // Two hubs on one side need separate paths past each other. Set the
        // lower hub closer to the sinks and leave enough space for both lanes.
        var corridors = hubs.Count == 2
            ? new (double Gap, double Stagger)[] { (labelGap - 36, 0), (labelGap, 0) }
            : [(labelGap, 36), (labelGap, 60)];
        foreach (var rowGap in new double[] { 40, 64 })
        {
            foreach (var (gap, stagger) in corridors)
            {
                foreach (var centered in new[] { false, true })
                {
                    var moved = boxes.Clone();
                    var height = rowGap * (sinks.Count - 1);
                    foreach (var sink in sinks) height += sink.Height;
                    foreach (var group in new List<Box>[] { leftHubs, [rightHub] })
                    {
                        for (var index = 0; index < group.Count; index++)
                        {
                            var hub = group[index];
                            var cy = group.Count == 1
                                ? 48 + height * (centered ? (ReferenceEquals(hub, leftHub) ? 0.375 : 0.625) : 0.5)
                                : 48 + height * (index + 0.5) / group.Count;
                            moved.Set(hub.Id, Move(hub, ReferenceEquals(hub, rightHub) ? leftEdge + 2 * gap + sinkWidth : leftEdge - hub.Width + (index != 0 ? stagger : 0),
                                Math.Max(48, cy - hub.Height / 2)));
                        }
                    }
                    if (withEntry is not null)
                    {
                        var box = entry[0];
                        moved.Set(box.Id, Move(box, 48, moved.Get(leftHub!.Id)!.Cy - box.Height / 2));
                    }
                    double Barycenter(Box sink)
                    {
                        double sum = 0;
                        foreach (var id in incoming.Get(sink.Id)!) sum += moved.Get(id)!.Cy;
                        return sum / incoming.Get(sink.Id)!.Count;
                    }
                    var ordered = sinks.ToList();
                    Js.Sort(ordered, (a, b) => Js.Or(Barycenter(a) - Barycenter(b), a.Cy - b.Cy));
                    double y = 48;
                    foreach (var sink in ordered)
                    {
                        moved.Set(sink.Id, Move(sink, leftEdge + gap + (sinkWidth - sink.Width) / 2, y));
                        y += sink.Height + rowGap;
                    }
                    if (!CardsHaveClearance(moved)) continue;
                    foreach (var elbow in new[] { true, false })
                    {
                        string? SideFor(JsonObject relation, string endpoint)
                        {
                            if (!fan.Has(relation)) return null;
                            var source = moved.Get(relation.Str("from") ?? "undefined")!;
                            var sink = moved.Get(relation.Str("to") ?? "undefined")!;
                            var right = source.Cx < sink.Cx;
                            if (endpoint == "source") return right ? "right" : "left";
                            if (elbow && Math.Abs(source.Cy - sink.Cy) >= (source.Height + sink.Height) / 2 - 18)
                                return source.Cy < sink.Cy ? "top" : "bottom";
                            return right ? "left" : "right";
                        }
                        yield return new(moved, SideFor, fan);
                    }
                }
            }
        }
    }

    internal static IEnumerable<ReflowProposal> ChainReflowCandidates(ArchScene scene)
    {
        var (boxes, width, height) = (scene.Boxes, scene.ViewBox[0], scene.ViewBox[1]);
        var horizontal = width > chainReflowWideWidth && width > height * 1.9;
        if (!horizontal && (height < chainReflowTallHeight || height < width * 1.3)) yield break;
        var axis = horizontal ? 0 : 1;
        // `along`/`depth` are the long axis' position and size, `across`/`breadth` the other axis'.
        double Along(Box box) => Pos(box, axis);
        double Across(Box box) => Pos(box, 1 - axis);
        double Depth(Box box) => Size(box, axis);
        double Breadth(Box box) => Size(box, 1 - axis);
        double AlongCenter(Box box) => Along(box) + Depth(box) / 2;
        double AcrossCenter(Box box) => Across(box) + Breadth(box) / 2;
        Box Place(Box box, double depthPosition, double breadthPosition) => horizontal
            ? Move(box, depthPosition, breadthPosition) : Move(box, breadthPosition, depthPosition);
        var cards = boxes.Values.ToList();
        Js.Sort(cards, (a, b) => AlongCenter(a) - AlongCenter(b));
        var outgoing = new JsMap<string, List<string>>();
        foreach (var card in cards) outgoing.Set(card.Id, []);
        foreach (var route in scene.Routes)
        {
            var from = boxes.Get(FromId(route))!;
            var to = boxes.Get(ToId(route))!;
            if (Along(to) > Along(from) + Depth(from)) outgoing.Get(from.Id)!.Add(to.Id);
        }
        // Forward edges are acyclic on the long axis, even when the full graph
        // includes return links. Find the longest forward chain in one sweep.
        var tails = new JsMap<string, List<Box>>();
        foreach (var box in Enumerable.Reverse(cards))
        {
            List<Box> tail = [];
            foreach (var next in outgoing.Get(box.Id)!)
                if (tails.Get(next)!.Count > tail.Count) tail = tails.Get(next)!;
            tails.Set(box.Id, [box, .. tail]);
        }
        var chains = tails.Values.ToList();
        Js.Sort(chains, (a, b) => b.Count - a.Count);
        var order = chains[0];
        var aligned = 0;
        for (var index = 0; index + 1 < order.Count; index++)
            if (Math.Abs(AcrossCenter(order[index + 1]) - AcrossCenter(order[index])) < Breadth(order[index + 1]) / 2) aligned++;
        if (order.Count < 6 || order.Count > 9 || boxes.Count - order.Count > 3 || aligned < order.Count - 2) yield break;
        var sides = cards.Where(box => !order.Contains(box)).ToList();
        if (!horizontal && sides.Count == 0) yield break; // The earlier pure-chain fold handles this shape.
        var slotDepth = Js.MaxOf(cards.Select(Depth));
        var laneBreadth = Js.MaxOf(order.Select(Breadth));
        double labelGap = 84;
        foreach (var route in scene.Routes) labelGap = Math.Max(labelGap, RoutingGeometry.HorizontalLabelClearance(route.Relation));
        var sideGap = horizontal ? 56 : labelGap;
        Func<Box, Box, double> OrderByRank(Box box) => (a, b) => Math.Abs(AlongCenter(a) - AlongCenter(box)) - Math.Abs(AlongCenter(b) - AlongCenter(box));
        var peerRanks = sides.Select(box =>
        {
            var peers = new JsSet<string>();
            foreach (var route in scene.Routes)
            {
                if (FromId(route) == box.Id) peers.Add(ToId(route));
                else if (ToId(route) == box.Id) peers.Add(FromId(route));
            }
            var ranked = order.Where(card => peers.Has(card.Id)).ToList();
            Js.Sort(ranked, OrderByRank(box));
            return ranked.Count > 0 ? ranked[0] : null;
        }).ToList();
        // A side card needs its own attachment to the chain. Moving an entire
        // side branch would change its internal spacing and label slots.
        if (peerRanks.Any(peer => peer is null)) yield break;
        var nearestRanks = sides.Select(box =>
        {
            var ranked = order.ToList();
            Js.Sort(ranked, OrderByRank(box));
            return ranked[0];
        }).ToList();
        IEnumerable<ReflowProposal> Fit(JsMap<string, Box> moved)
        {
            var inset = Js.MinOf(moved.Values.Select(Across));
            foreach (var (id, box) in moved.Entries.ToList()) moved.Set(id, Place(box, Along(box), Across(box) - inset + 48));
            if (CardsHaveClearance(moved)) yield return new(moved, Axis: axis);
        }
        if (!horizontal)
        {
            // Shorten a chain in place when folding would complicate its extra links.
            foreach (var gap in new double[] { 36, 44 })
            {
                var moved = boxes.Clone();
                for (var rank = 0; rank < order.Count; rank++)
                    moved.Set(order[rank].Id, Place(order[rank], 48 + rank * (slotDepth + gap), Across(order[rank])));
                for (var i = 0; i < sides.Count; i++)
                {
                    var box = sides[i];
                    var peer = peerRanks[i]!;
                    var anchor = moved.Get(peer.Id)!;
                    var pos = AcrossCenter(box) >= AcrossCenter(peer)
                        ? Across(anchor) + Breadth(anchor) + sideGap : Across(anchor) - Breadth(box) - sideGap;
                    moved.Set(box.Id, Place(box, AlongCenter(anchor) - Depth(box) / 2, pos));
                }
                foreach (var proposal in Fit(moved)) yield return proposal;
            }
        }
        var midpoint = (int)Math.Ceiling(order.Count / 2.0);
        foreach (var split in new[] { midpoint, midpoint + 1, midpoint - 1 })
        {
            foreach (var laneGap in new[] { sideGap + 32, sideGap + chainReflowWideLaneExtra })
            {
                foreach (var usePeerRank in new[] { true, false })
                {
                    var step = slotDepth + (horizontal ? labelGap : 56);
                    var moved = boxes.Clone();
                    for (var index = 0; index < order.Count; index++)
                    {
                        var box = order[index];
                        var firstLane = index < split;
                        var rank = FoldedRank(index, split, order.Count);
                        moved.Set(box.Id, Place(box, 48 + rank * step + (slotDepth - Depth(box)) / 2,
                            48 + (firstLane ? 0 : laneBreadth + laneGap) + (laneBreadth - Breadth(box)) / 2));
                    }
                    for (var i = 0; i < sides.Count; i++)
                    {
                        var box = sides[i];
                        var peer = (usePeerRank ? peerRanks[i] : null) ?? nearestRanks[i];
                        var anchor = moved.Get(peer.Id)!;
                        var outer = AcrossCenter(anchor) > 48 + laneBreadth;
                        var pos = outer ? Across(anchor) + Breadth(anchor) + sideGap + 24 : Across(anchor) - Breadth(box) - sideGap - 24;
                        moved.Set(box.Id, Place(box, AlongCenter(anchor) - Depth(box) / 2 + (usePeerRank ? 0 : i * step), pos));
                    }
                    foreach (var proposal in Fit(moved)) yield return proposal;
                }
            }
        }
    }

    sealed record Obstruction(int Axis, List<Box> Blockers);

    static Obstruction? ObstructedAxis(Box from, Box to, JsMap<string, Box> boxes)
    {
        for (var axis = 0; axis < 2; axis++)
        {
            var across = 1 - axis;
            var low = Math.Min(Pos(from, axis) + Size(from, axis), Pos(to, axis) + Size(to, axis));
            var high = Math.Max(Pos(from, axis), Pos(to, axis));
            var lane = (Center(from, across) + Center(to, across)) / 2;
            if (low >= high || Math.Abs(Center(from, across) - Center(to, across)) > 12) continue;
            var blockers = boxes.Values.Where(box => Pos(box, axis) >= low
                && Pos(box, axis) + Size(box, axis) <= high
                && Pos(box, across) < lane && Pos(box, across) + Size(box, across) > lane).ToList();
            if (blockers.Count > 0) return new(axis, blockers);
        }
        return null;
    }

    internal static int BlockedLinkCount(ArchScene scene) => scene.Routes.Count(route => route.Points.Count > 2
        && ObstructedAxis(scene.Boxes.Get(FromId(route))!, scene.Boxes.Get(ToId(route))!, scene.Boxes) is not null);

    sealed record DirectTarget(List<JsonObject> Links, Obstruction? Obstruction, Box First, Box Second);

    internal static IEnumerable<ReflowProposal> DirectLinkCandidates(ArchScene scene)
    {
        var boxes = scene.Boxes;
        var neighbors = new JsMap<string, JsMap<string, JsonObject>>();
        foreach (var id in boxes.Keys) neighbors.Set(id, new());
        foreach (var route in scene.Routes) neighbors.Get(FromId(route))!.Set(ToId(route), route.Relation);
        List<string> Peers(string id) => boxes.Keys.Where(other => id != other
            && (neighbors.Get(id)!.Has(other) || neighbors.Get(other)!.Has(id))).ToList();
        var considered = new JsSet<JsonObject>();
        var targets = new List<DirectTarget>();
        foreach (var route in scene.Routes)
        {
            var relation = route.Relation;
            var (from, to) = (FromId(route), ToId(route));
            if (from == to || route.Points.Count <= 2 || considered.Has(relation)) continue;
            var reverse = neighbors.Get(to)!.Get(from);
            var obstruction = ObstructedAxis(boxes.Get(from)!, boxes.Get(to)!, boxes);
            if (obstruction is null && reverse is null) continue;
            List<JsonObject> links = reverse is not null ? [relation, reverse] : [relation];
            foreach (var link in links) considered.Add(link);
            targets.Add(new(links, obstruction, boxes.Get(from)!, boxes.Get(to)!));
        }
        // Spend the routing budget on blocked reciprocal links first, then
        // blocked one-way links, then pairs that only need alignment.
        static int Priority(DirectTarget target) => target.Obstruction is not null ? target.Links.Count : 0;
        Js.Sort(targets, (a, b) => Priority(b) - Priority(a));
        foreach (var (links, obstruction, first, second) in targets)
        {
            double gap = 96;
            foreach (var link in links) gap = Math.Max(gap, RoutingGeometry.HorizontalLabelClearance(link));
            if (obstruction is null)
            {
                for (var axis = 0; axis < 2; axis++)
                {
                    var across = 1 - axis;
                    foreach (var (anchor, peer) in new[] { (first, second), (second, first) })
                    {
                        var pos = Center(peer, axis) < Center(anchor, axis)
                            ? Pos(anchor, axis) - Size(peer, axis) : Pos(anchor, axis) + Size(anchor, axis);
                        var direction = Center(peer, axis) < Center(anchor, axis) ? -1 : 1;
                        foreach (var start in new[] { Pos(peer, axis), pos + direction * (axis != 0 ? 76 : gap) })
                        {
                            var aligned = Center(anchor, across) - Size(peer, across) / 2;
                            var moved = boxes.With(peer.Id, axis != 0 ? Move(peer, aligned, start) : Move(peer, start, aligned));
                            if (CardsHaveClearance(moved)) yield return new(moved, Links: links);
                        }
                    }
                }
                continue;
            }
            if (obstruction.Blockers.Count != 1) continue;
            var blocker = obstruction.Blockers[0];
            // A separate one-way input enters this flow at the intermediate card.
            // Keep that entry path in place instead of moving it with the shortcut.
            if (Peers(blocker.Id).Any(id => id != first.Id && id != second.Id
                && neighbors.Get(id)!.Has(blocker.Id) && !neighbors.Get(blocker.Id)!.Has(id))) continue;
            var alongAxis = obstruction.Axis;
            var acrossAxis = 1 - alongAxis;
            Box Place(Box box, double a, double b) => alongAxis != 0 ? Move(box, b, a) : Move(box, a, b);
            var (leading, trailing) = Pos(first, alongAxis) < Pos(second, alongAxis) ? (first, second) : (second, first);
            List<string> LeavesOf(string id) => Peers(id).Where(peer => Peers(peer).Count == 1).ToList();
            var leaves = LeavesOf(blocker.Id).Select(id => boxes.Get(id)!).ToList();
            var partner = leaves.Find(box => neighbors.Get(box.Id)!.Has(blocker.Id) && neighbors.Get(blocker.Id)!.Has(box.Id));
            var (leadingSide, trailingSide) = alongAxis != 0 ? ("top", "bottom") : ("left", "right");
            var acrossSides = alongAxis != 0 ? new[] { "left", "right" } : ["top", "bottom"];
            IEnumerable<ReflowProposal> Fit(JsMap<string, Box> moved, int direction)
            {
                string? SideFor(JsonObject link, string endpoint)
                {
                    var id = endpoint == "source" ? link.Str("from") : link.Str("to");
                    if (links.Contains(link)) return id == leading.Id ? trailingSide : leadingSide;
                    var peer = endpoint == "source" ? link.Str("to") : link.Str("from");
                    if (id == blocker.Id && (peer == leading.Id || peer == trailing.Id)) return peer == leading.Id ? leadingSide : trailingSide;
                    if (peer == blocker.Id && (id == leading.Id || id == trailing.Id)) return acrossSides[direction > 0 ? 1 : 0];
                    return null;
                }
                if (!CardsHaveClearance(moved)) yield break;
                yield return new(moved, SideFor, Links: links);
                var aligned = moved.Clone();
                foreach (var endpoint in new[] { leading, trailing })
                {
                    foreach (var id in LeavesOf(endpoint.Id))
                    {
                        var anchor = moved.Get(endpoint.Id)!;
                        var leaf = moved.Get(id)!;
                        if (Math.Abs(Center(leaf, acrossAxis) - Center(anchor, acrossAxis)) < (Size(leaf, acrossAxis) + Size(anchor, acrossAxis)) / 2 + 24) continue;
                        var next = Place(leaf, Center(anchor, alongAxis) - Size(leaf, alongAxis) / 2, Pos(leaf, acrossAxis));
                        if (Pos(next, alongAxis) == Pos(leaf, alongAxis)
                            || aligned.Values.Any(box => box.Id != id && Geometry.RectsOverlap(box, next, 24))) continue;
                        aligned.Set(id, next);
                    }
                }
                if (aligned.Values.Any(box => !ReferenceEquals(moved.Get(box.Id), box))) yield return new(aligned, SideFor, Links: links);
            }
            var originalGap = Pos(trailing, alongAxis) - Pos(leading, alongAxis) - Size(leading, alongAxis);
            var minimumGap = alongAxis != 0 ? 72 : gap;
            var gaps = new JsSet<double>();
            foreach (var value in new[] { minimumGap, Size(blocker, alongAxis) + 20, Size(blocker, alongAxis) + 56, originalGap })
                gaps.Add(Math.Min(originalGap, Math.Max(minimumGap, value)));
            var adjacentGaps = alongAxis != 0 ? new double[] { 56, 88 } : [72, directLinkWideGap];
            foreach (var targetGap in gaps)
            {
                foreach (var direction in new[] { 1, -1 })
                {
                    foreach (var spacing in adjacentGaps)
                    {
                        var moved = boxes.Clone();
                        var shift = targetGap - originalGap;
                        foreach (var (id, box) in boxes.Entries)
                            if (Center(box, alongAxis) >= Center(trailing, alongAxis))
                                moved.Set(id, Place(box, Pos(box, alongAxis) + shift, Pos(box, acrossAxis)));
                        var near = direction > 0
                            ? Math.Max(Pos(leading, acrossAxis) + Size(leading, acrossAxis), Pos(trailing, acrossAxis) + Size(trailing, acrossAxis))
                            : Math.Min(Pos(leading, acrossAxis), Pos(trailing, acrossAxis)) - Size(blocker, acrossAxis);
                        // Center the displaced card between the facing edges. With unequal
                        // endpoint widths, centering between the cards can crowd one elbow.
                        var blockerAlong = (Pos(leading, alongAxis) + Size(leading, alongAxis) + Pos(moved.Get(trailing.Id)!, alongAxis)
                            - Size(blocker, alongAxis)) / 2;
                        var blockerAcross = near + direction * spacing;
                        moved.Set(blocker.Id, Place(blocker, blockerAlong, blockerAcross));
                        foreach (var proposal in Fit(moved.Clone(), direction)) yield return proposal;
                        // Overlap the first two cards along the flow so the first hop can run straight.
                        if (links.Count == 2 && targetGap == minimumGap
                            && neighbors.Get(leading.Id)!.Has(blocker.Id) && neighbors.Get(blocker.Id)!.Has(trailing.Id))
                        {
                            var start = Pos(leading, alongAxis) + Size(leading, alongAxis) - Size(blocker, alongAxis) / 2;
                            var aligned = moved.With(blocker.Id, Place(blocker, start, blockerAcross));
                            if (CardsHaveClearance(aligned)) yield return new(aligned, Links: links);
                        }
                        if (partner is null) continue;
                        var beyond = direction > 0 ? blockerAcross + Size(blocker, acrossAxis) : blockerAcross - Size(partner, acrossAxis);
                        moved.Set(partner.Id, Place(partner, blockerAlong + (Size(blocker, alongAxis) - Size(partner, alongAxis)) / 2,
                            beyond + direction * spacing));
                        foreach (var proposal in Fit(moved, direction)) yield return proposal;
                        foreach (var other in leaves)
                        {
                            if (ReferenceEquals(other, partner)) continue;
                            var otherGap = Math.Max(96, RoutingGeometry.HorizontalLabelClearance(neighbors.Get(blocker.Id)!.Get(other.Id)
                                ?? neighbors.Get(other.Id)!.Get(blocker.Id)!));
                            var side = Center(other, alongAxis) < Center(blocker, alongAxis) ? -1 : 1;
                            var pos = side > 0 ? blockerAlong + Size(blocker, alongAxis) + otherGap : blockerAlong - Size(other, alongAxis) - otherGap;
                            var alternate = moved.With(other.Id, Place(other, pos,
                                blockerAcross + (Size(blocker, acrossAxis) - Size(other, acrossAxis)) / 2));
                            foreach (var proposal in Fit(alternate, direction)) yield return proposal;
                        }
                    }
                }
            }
        }
    }
}
