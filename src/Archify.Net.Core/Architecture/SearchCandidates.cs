using System.Text.Json.Nodes;

namespace Archify.Net;

// A structured proposal (`{ boxes, sideFor, portOrderFor }`): the routing hints ride on the candidate.
sealed record StructuredProposal(JsMap<string, Box> Boxes, Func<JsonObject, string, string?>? SideFor = null,
    Func<JsonObject, string, string, double?>? PortOrderFor = null);

// automatic-placement-candidates.mjs at v3.3.5: the generators of chooseAutomaticPlacement (centeredFanOutCandidates,
// terminalBranchCandidates, sharedNeighborCandidates, foldedChain, the group-move route checks, compactTerminalPlacement,
// strongestLayerOrder, frameEnclosureCandidates) and of refineStructuredPlacement (directedColumnCandidates,
// spineShortcutCandidates).
public static partial class PlacementCandidates
{
    const double fanOutRankTolerance = 0.0001;
    const double groupRouteLengthTolerance = 0.0001;
    const double contentBoundsTolerance = 0.0001;
    const double groupRouteExtraLength = 200;
    const double terminalBranchMinimumLength = 240;
    const double sharedNeighborMinimumLength = 280;
    const double foldedChainMinimumHeight = 850;

    internal sealed record TerminalMove(JsMap<string, Box> Moved, double Gain, double Longest, string Attach);
    internal sealed record GroupMove(JsMap<string, Box> Moved, double Gain);

    static double JsSign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;
    static double RPos(Rect rect, int axis) => axis == 0 ? rect.X : rect.Y;
    static double RSize(Rect rect, int axis) => axis == 0 ? rect.Width : rect.Height;
    static string From(JsonObject relation) => relation.Str("from") ?? "undefined";
    static string To(JsonObject relation) => relation.Str("to") ?? "undefined";
    static bool HasPos(Box box) => box.Source["pos"].Truthy();
    static string MoveKey(IEnumerable<Box> changed) =>
        Js.Stringify(new JsonArray([.. changed.Select(box => (JsonNode?)new JsonArray(box.Id, box.X, box.Y))]));

    static JsMap<string, JsSet<string>> EmptySets(JsMap<string, Box> boxes)
    {
        var sets = new JsMap<string, JsSet<string>>();
        foreach (var id in boxes.Keys) sets.Set(id, []);
        return sets;
    }

    internal static IEnumerable<JsMap<string, Box>> CenteredFanOutCandidates(ArchScene scene)
    {
        var (boxes, routes) = (scene.Boxes, scene.Routes);
        var neighbors = EmptySets(boxes);
        foreach (var route in routes)
        {
            neighbors.Get(From(route.Relation))!.Add(To(route.Relation));
            neighbors.Get(To(route.Relation))!.Add(From(route.Relation));
        }
        foreach (var (id, peers) in neighbors.Entries)
        {
            if (peers.Count < 4 || peers.Any(peer => neighbors.Get(peer)!.Count != 1)) continue;
            var hub = boxes.Get(id)!;
            if (HasPos(hub)) continue;
            var leaves = peers.Select(peer => boxes.Get(peer)!).ToList();
            foreach (var along in new[] { 0, 1 })
            {
                // A one-sided rank of leaves can pull its hub to the end of the
                // rank when the layout aligns the hub with the selected main path.
                if (!leaves.All(leaf => Pos(leaf, along) >= Pos(hub, along) + Size(hub, along))
                    && !leaves.All(leaf => Pos(leaf, along) + Size(leaf, along) <= Pos(hub, along))) continue;
                if (leaves.Any(leaf => Math.Abs(Center(leaf, along) - Center(leaves[0], along)) > fanOutRankTolerance)) continue;
                var ordered = leaves.Select(leaf => Center(leaf, 1 - along)).ToList();
                Js.Sort(ordered, (a, b) => a - b);
                var shift = ordered[(ordered.Count - 1) / 2] - Center(hub, 1 - along);
                if (Math.Abs(shift) < 60) continue;
                var moved = along == 0 ? Move(hub, hub.X, hub.Y + shift) : Move(hub, hub.X + shift, hub.Y);
                if (boxes.Values.Any(box => !ReferenceEquals(box, hub) && Geometry.RectsOverlap(box, moved, 28))) continue;
                yield return boxes.With(id, moved);
            }
        }
    }

    static double GroupRouteLengthLimit(double length) => Math.Max(length * 2, length + groupRouteExtraLength);

    internal static bool GroupMoveCanPreserveRoutes(JsMap<string, Box> moved, IReadOnlyList<SceneRoute> routes, IReadOnlyList<RouteSpan> spans)
    {
        for (var index = 0; index < routes.Count; index++)
        {
            var relation = routes[index].Relation;
            var a = moved.Get(From(relation))!;
            var b = moved.Get(To(relation))!;
            // The shortest possible orthogonal route is bounded by the gaps
            // between the card rectangles, regardless of ports or obstacles.
            var dx = Math.Max(Math.Max(0, b.X - a.X - a.Width), a.X - b.X - b.Width);
            var dy = Math.Max(Math.Max(0, b.Y - a.Y - a.Height), a.Y - b.Y - b.Height);
            if (!(dx + dy <= GroupRouteLengthLimit(spans[index].Length) + groupRouteLengthTolerance)) return false;
        }
        return true;
    }

    internal static bool GroupMovePreservesRoutes(IReadOnlyList<RouteSpan> before, IReadOnlyList<RouteSpan> after)
    {
        for (var index = 0; index < after.Count; index++)
        {
            var (next, old) = (after[index], before[index]);
            // Keep straight links intact, including every straight main-path link.
            if (!(next.Bends <= (old.Bends != 0 ? old.Bends + 1 : 0)
                && next.Length <= GroupRouteLengthLimit(old.Length) + groupRouteLengthTolerance)) return false;
        }
        return true;
    }

    // Pull a terminal branch toward the layer beside its first shared card.
    // Preserve the spacing inside a short unary chain when it moves as a unit.
    internal static List<TerminalMove> TerminalBranchCandidates(ArchScene scene, IReadOnlyList<RouteSpan> spans)
    {
        var (boxes, routes, viewBox) = (scene.Boxes, scene.Routes, scene.ViewBox);
        var neighbors = EmptySets(boxes);
        var incoming = EmptySets(boxes);
        var outgoing = EmptySets(boxes);
        foreach (var route in routes)
        {
            var (from, to) = (From(route.Relation), To(route.Relation));
            neighbors.Get(from)!.Add(to);
            neighbors.Get(to)!.Add(from);
            incoming.Get(to)!.Add(from);
            outgoing.Get(from)!.Add(to);
        }
        var frames = scene.Titles.Boundaries;
        static bool InScope(ArchBoundary frame, Box box) => frame.Wraps.Contains(box.Id);
        var moves = new List<TerminalMove>();
        var seen = new JsSet<string>();
        var contentRight = Js.MaxOf(boxes.Values.Select(box => box.X + box.Width));
        var contentBottom = Js.MaxOf(boxes.Values.Select(box => box.Y + box.Height));
        foreach (var (id, peers) in neighbors.Entries)
        {
            if (peers.Count != 1 || peers.Has(id)) continue;
            var branch = new JsSet<string> { id };
            var attach = id;
            var neighbor = peers.First();
            while (branch.Count < 3 && neighbors.Get(neighbor)!.Count == 2
                && incoming.Get(neighbor)!.Count == 1 && outgoing.Get(neighbor)!.Count == 1)
            {
                branch.Add(neighbor);
                var next = neighbors.Get(neighbor)!.FirstOrDefault(other => other != attach)!;
                attach = neighbor;
                neighbor = next;
            }
            if (neighbors.Get(neighbor)!.Count < 2 || branch.Has(neighbor)) continue;
            var links = routes.Where(route => (From(route.Relation) == attach && To(route.Relation) == neighbor)
                || (To(route.Relation) == attach && From(route.Relation) == neighbor)).ToList();
            var longest = Js.MaxOf(links.Select(link => spans[routes.IndexOf(link)].Length));
            if (longest < Math.Max(terminalBranchMinimumLength, Js.Hypot(viewBox[0], viewBox[1]) / 3)) continue;
            var box = boxes.Get(attach)!;
            var target = boxes.Get(neighbor)!;
            var (left, right) = (target.X, target.X + target.Width);
            var (top, bottom) = (target.Y, target.Y + target.Height);
            var x = target.Cx - box.Width / 2;
            var y = target.Cy - box.Height / 2;
            const double gap = 28;
            var horizontal = Js.MaxOf(links.Select(link => (double)(link.Relation.Str("label")?.Length ?? 0) * 7 + 24), 52);
            var inner = branch.Select(member => boxes.Get(member)!).ToList();
            var others = boxes.Values.Where(other => !branch.Has(other.Id)).ToList();
            var xs = new[] { x, left, right - box.Width, box.X, left - box.Width - gap, right + gap };
            var ys = new[] { y, top, bottom - box.Height, box.Y, top - box.Height - gap, bottom + gap };
            var positions = new List<(double X, double Y)>();
            foreach (var value in xs)
            {
                positions.Add((value, top - box.Height - 48));
                positions.Add((value, bottom + 48));
            }
            foreach (var value in ys)
            {
                positions.Add((left - box.Width - horizontal, value));
                positions.Add((right + horizontal, value));
            }
            foreach (var frame in frames.Where(frame => InScope(frame, target) && !InScope(frame, box)))
            {
                positions.Add((x, frame.Y - box.Height - gap));
                positions.Add((x, frame.Y + frame.Height + gap));
                positions.Add((frame.X - box.Width - gap, y));
                positions.Add((frame.X + frame.Width + gap, y));
            }
            foreach (var other in others)
            {
                // Existing slots one band away can have a clearer approach than the
                // closest strip. Include their edges, but keep the neighbor alignment.
                if (Math.Abs(other.Cx - target.Cx) < target.Width * 1.5)
                {
                    positions.Add((x, other.Y - box.Height - gap));
                    positions.Add((x, other.Y + other.Height + gap));
                }
                if (Math.Abs(other.Cy - target.Cy) < target.Height * 2)
                {
                    positions.Add((other.X - box.Width - gap, y));
                    positions.Add((other.X + other.Width + gap, y));
                }
            }
            var oldGap = Math.Abs(target.Cx - box.Cx) + Math.Abs(target.Cy - box.Cy);
            foreach (var (cx, cy) in positions)
            {
                var gain = oldGap - (Math.Abs(cx + box.Width / 2 - target.Cx) + Math.Abs(cy + box.Height / 2 - target.Cy));
                if (gain < 48) continue;
                var changed = inner.Select(member => Move(member, member.X + cx - box.X, member.Y + cy - box.Y)).ToList();
                if (changed.Select((member, index) => (member, index)).Any(entry => entry.member.X < 40 || entry.member.Y < 40
                    || entry.member.X + entry.member.Width > contentRight + contentBoundsTolerance
                    || entry.member.Y + entry.member.Height > contentBottom + contentBoundsTolerance
                    || others.Any(other => Geometry.RectsOverlap(other, entry.member, gap))
                    || frames.Any(frame => !InScope(frame, entry.member) && Geometry.RectsOverlap(frame, entry.member, 12)
                        && !Geometry.RectsOverlap(frame, inner[entry.index], 12)))) continue;
                var key = MoveKey(changed);
                if (seen.Has(key)) continue;
                seen.Add(key);
                var moved = boxes.Clone();
                foreach (var member in changed) moved.Set(member.Id, member);
                moves.Add(new(moved, gain, longest, attach));
            }
            if (inner.Count != 1) continue;
            // Peers of equal size can exchange slots inside a packed frame. This
            // gives a shared interface a shorter approach without moving its frame.
            foreach (var peer in others)
            {
                if (ReferenceEquals(peer, target) || peer.Width != box.Width || peer.Height != box.Height
                    || !frames.All(frame => InScope(frame, peer) == InScope(frame, box))) continue;
                if (!frames.Any(frame => InScope(frame, box))) continue;
                var gain = oldGap - (Math.Abs(target.Cx - peer.Cx) + Math.Abs(target.Cy - peer.Cy));
                if (gain < 48) continue;
                var moved = boxes.With(box.Id, Move(box, peer.X, peer.Y));
                moved.Set(peer.Id, Move(peer, box.X, box.Y));
                moves.Add(new(moved, gain, longest, attach));
            }
        }
        Js.Sort(moves, (a, b) => Js.Or(b.Longest - a.Longest, b.Gain - a.Gain));
        return moves;
    }

    sealed class NeighborGroup(string anchor)
    {
        public string Anchor { get; } = anchor;
        public JsMap<string, double> Peers { get; } = new();
    }

    // Compact several long links to the same card. Keep their spatial order
    // along the new strip. An existing frame moves as a unit so its membership
    // and internal layout do not interfere with the shared approach.
    internal static List<GroupMove> SharedNeighborCandidates(ArchScene scene, IReadOnlyList<RouteSpan> spans)
    {
        var (boxes, routes, viewBox) = (scene.Boxes, scene.Routes, scene.ViewBox);
        var groups = new JsMap<string, NeighborGroup>();
        var threshold = Math.Max(sharedNeighborMinimumLength, Js.Hypot(viewBox[0], viewBox[1]) / 4);
        for (var index = 0; index < routes.Count; index++)
        {
            var relation = routes[index].Relation;
            if (spans[index].Length < threshold || relation.Str("from") == relation.Str("to")) continue;
            foreach (var (anchor, peer, direction) in new[] { (To(relation), From(relation), "in"), (From(relation), To(relation), "out") })
            {
                var key = Js.Stringify(new JsonArray(anchor, direction));
                if (!groups.Has(key)) groups.Set(key, new NeighborGroup(anchor));
                var peers = groups.Get(key)!.Peers;
                peers.Set(peer, Math.Max(peers.Has(peer) ? peers.Get(peer) : 0, spans[index].Length));
            }
        }
        var frames = scene.Titles.Boundaries;
        var moves = new List<GroupMove>();
        var seen = new JsSet<string>();
        static double Distance(Box a, Box b) => Math.Abs(a.Cx - b.Cx) + Math.Abs(a.Cy - b.Cy);
        double oldLength = 0;
        foreach (var route in routes) oldLength += Distance(boxes.Get(From(route.Relation))!, boxes.Get(To(route.Relation))!);
        var contentRight = Js.MaxOf(boxes.Values.Select(box => box.X + box.Width));
        var contentBottom = Js.MaxOf(boxes.Values.Select(box => box.Y + box.Height));
        const double gap = 28;

        void Propose(List<Box> changed, IReadOnlyList<string> group, Box anchor, IReadOnlyList<Rect>? movedFrames = null)
        {
            if (changed.Any(box => HasPos(box) || box.X < 40 || box.Y < 40
                || box.X + box.Width > contentRight + contentBoundsTolerance || box.Y + box.Height > contentBottom + contentBoundsTolerance)) return;
            var moved = boxes.Clone();
            var ids = new JsSet<string>();
            foreach (var box in changed) ids.Add(box.Id);
            var others = boxes.Values.Where(box => !ids.Has(box.Id)).ToList();
            foreach (var box in changed)
            {
                if (others.Any(other => Geometry.RectsOverlap(box, other, gap))
                    || frames.Any(frame => !frame.Wraps.Contains(box.Id) && Geometry.RectsOverlap(box, frame, 12))) return;
                moved.Set(box.Id, box);
            }
            if ((movedFrames ?? []).Any(frame => others.Any(box => Geometry.RectsOverlap(frame, box, 12)))) return;
            double sharedGain = 0;
            foreach (var id in group) sharedGain = sharedGain + Distance(anchor, boxes.Get(id)!) - Distance(anchor, moved.Get(id)!);
            if (sharedGain < 48) return;
            double newLength = 0;
            foreach (var route in routes) newLength += Distance(moved.Get(From(route.Relation))!, moved.Get(To(route.Relation))!);
            var gain = oldLength - newLength;
            var key = MoveKey(changed);
            if (gain < 48 || seen.Has(key)) return;
            seen.Add(key);
            moves.Add(new(moved, gain));
        }

        foreach (var (anchorId, peers) in groups.Values.Select(group => (group.Anchor, group.Peers)))
        {
            if (peers.Count < 2) continue;
            var anchor = boxes.Get(anchorId)!;
            var ranked = peers.Entries.ToList();
            Js.Sort(ranked, (a, b) => b.Value - a.Value);
            var ids = ranked.Take(4).Select(entry => entry.Key).ToList();
            var peerFrames = ids.Select(id => frames.Where(frame => frame.Wraps.Contains(id)).ToList()).ToList();
            var anchorFrames = frames.Where(frame => frame.Wraps.Contains(anchorId)).ToList();
            Js.Sort(anchorFrames, (a, b) => b.Width * b.Height - a.Width * a.Height);
            object outerRef = anchorFrames.Count > 0 ? anchorFrames[0] : anchor;
            var outer = anchorFrames.Count > 0 ? (Rect)anchorFrames[0] : (Rect)anchor;
            if (peerFrames.All(list => list.Count == 1 && ReferenceEquals(list[0], peerFrames[0][0])) && !ReferenceEquals(peerFrames[0][0], outerRef))
            {
                var frame = peerFrames[0][0];
                var members = frame.Wraps.Select(id => boxes.Get(id)).ToList();
                if (members.Any(member => member is null)) continue; // Layout validation reports the unknown member.
                foreach (var (x, y) in new[]
                {
                    (outer.X - frame.Width - gap, frame.Y),
                    (outer.X + outer.Width + gap, frame.Y),
                    (frame.X, outer.Y - frame.Height - gap),
                    (frame.X, outer.Y + outer.Height + gap),
                })
                {
                    var moved = members.Select(box => Move(box!, box!.X + x - frame.X, box.Y + y - frame.Y)).ToList();
                    Propose(moved, ids, anchor, [new Rect(x, y, frame.Width, frame.Height)]);
                }

                // A nearby card or frame can block translation of the whole scope.
                // In that case line up the peers on the face already toward the
                // anchor, retaining their order and leaving the other members put.
                var horizontal = Math.Abs(anchor.Cy - (frame.Y + frame.Height / 2))
                    >= Math.Abs(anchor.Cx - (frame.X + frame.Width / 2));
                var along = horizontal ? 0 : 1;
                var across = 1 - along;
                var boundary = horizontal ? contentRight : contentBottom;
                var peerBoxes = ids.Select(id => boxes.Get(id)!).ToList();
                Js.Sort(peerBoxes, (a, b) => Js.Or(Pos(a, along) - Pos(b, along), Pos(a, across) - Pos(b, across)));
                var run = (peerBoxes.Count - 1) * gap;
                foreach (var box in peerBoxes) run += Size(box, along);
                var near = (horizontal ? anchor.Cy : anchor.Cx) < RPos(frame, across) + RSize(frame, across) / 2;
                var rail = near ? Js.MinOf(peerBoxes.Select(box => Pos(box, across)))
                    : Js.MaxOf(peerBoxes.Select(box => Pos(box, across) + Size(box, across)));
                var midpoint = horizontal ? anchor.Cx : anchor.Cy;
                var starts = new JsSet<double> { Pos(peerBoxes[0], along), RPos(frame, along) + gap, Math.Min(boundary - run, midpoint - run / 2) };
                foreach (var start in starts)
                {
                    var at = start;
                    var moved = peerBoxes.Select(box =>
                    {
                        var lane = near ? rail : rail - Size(box, across);
                        var candidate = Move(box, horizontal ? at : lane, horizontal ? lane : at);
                        at += Size(box, along) + gap;
                        return candidate;
                    }).ToList();
                    Propose(moved, ids, anchor);
                }
            }
            var unframed = ids.Where((_, index) => peerFrames[index].Count == 0).ToList();
            var sets = new List<List<string>>();
            for (var index = 0; index < unframed.Count; index++)
                for (var second = index + 1; second < unframed.Count; second++) sets.Add([unframed[index], unframed[second]]);
            if (unframed.Count > 2) sets.Insert(0, unframed);
            foreach (var set in sets)
            {
                foreach (var horizontal in new[] { true, false })
                {
                    var along = horizontal ? 0 : 1;
                    var across = 1 - along;
                    var members = set.Select(id => boxes.Get(id)!).ToList();
                    Js.Sort(members, (a, b) => Js.Or(Pos(a, along) - Pos(b, along), Pos(a, across) - Pos(b, across)));
                    var run = (members.Count - 1) * gap;
                    foreach (var box in members) run += Size(box, along);
                    var near = Js.MaxOf(members.Select(box => Size(box, across)));
                    var clearance = horizontal ? 48 : Js.MaxOf(routes.Where(route =>
                            (set.Contains(From(route.Relation)) && To(route.Relation) == anchorId)
                            || (set.Contains(To(route.Relation)) && From(route.Relation) == anchorId))
                        .Select(route => RoutingGeometry.HorizontalLabelClearance(route.Relation)), 52);
                    var low = RPos(outer, along);
                    var high = low + RSize(outer, along);
                    foreach (var start in new[] { low - run, low, (low + high - run) / 2, high - run, high })
                    {
                        foreach (var lane in new[] { RPos(outer, across) - near - clearance, RPos(outer, across) + RSize(outer, across) + clearance })
                        {
                            var at = start;
                            var changed = members.Select(box =>
                            {
                                var candidate = Move(box, horizontal ? at : lane, horizontal ? lane : at);
                                at += Size(box, along) + gap;
                                return candidate;
                            }).ToList();
                            Propose(changed, set, anchor);
                        }
                    }
                }
            }
        }
        Js.Sort(moves, (a, b) => b.Gain - a.Gain);
        return moves;
    }

    static int FoldedRank(int index, int split, int length)
    {
        // Align the turn at the bottom even when the return lane is longer.
        var rank = index < split ? index : 2 * split - index - 1;
        return rank + Math.Max(0, length - 2 * split);
    }

    internal static IEnumerable<JsMap<string, Box>> FoldedChain(ArchScene scene)
    {
        var (boxes, routes, viewBox) = (scene.Boxes, scene.Routes, scene.ViewBox);
        if (boxes.Count < 7 || scene.Titles.Boundaries.Count > 0 || routes.Count != boxes.Count - 1
            || viewBox[1] < foldedChainMinimumHeight || viewBox[1] < viewBox[0] * 2.6) yield break;
        var outgoing = new JsMap<string, JsonObject>();
        foreach (var route in routes) outgoing.Set(From(route.Relation), route.Relation);
        var targets = new JsSet<string>();
        foreach (var route in routes) targets.Add(To(route.Relation));
        if (outgoing.Count != routes.Count || targets.Count != routes.Count) yield break;
        var order = new List<Box>();
        var seen = new JsSet<string>();
        var id = boxes.Keys.FirstOrDefault(key => !targets.Has(key));
        while (!string.IsNullOrEmpty(id) && !seen.Has(id))
        {
            seen.Add(id);
            order.Add(boxes.Get(id)!);
            id = outgoing.Get(id)?.Str("to");
        }
        if (order.Count != boxes.Count) yield break;
        var midpoint = (int)Math.Ceiling(order.Count / 2.0);
        var height = Js.MaxOf(order.Select(box => box.Height));
        foreach (var split in new[] { midpoint, midpoint - 1, midpoint + 1 })
        {
            var leftWidth = Js.MaxOf(order.Take(split).Select(box => box.Width));
            var rightWidth = Js.MaxOf(order.Skip(split).Select(box => box.Width));
            var gap = Math.Max(72, RoutingGeometry.HorizontalLabelClearance(outgoing.Get(order[split - 1].Id)!));
            var moved = boxes.Clone();
            for (var index = 0; index < order.Count; index++)
            {
                var box = order[index];
                var y = FoldedRank(index, split, order.Count);
                moved.Set(box.Id, Move(box, 48 + (index < split ? (leftWidth - box.Width) / 2
                    : leftWidth + gap + (rightWidth - box.Width) / 2), 48 + y * (height + 60)));
            }
            yield return moved;
        }
    }

    internal static JsMap<string, Box>? CompactTerminalPlacement(JsMap<string, Box> boxes, IReadOnlyList<JsonObject> connections)
    {
        var incoming = new JsMap<string, int>();
        var outgoing = new JsMap<string, List<string>>();
        foreach (var id in boxes.Keys)
        {
            incoming.Set(id, 0);
            outgoing.Set(id, []);
        }
        foreach (var conn in connections)
        {
            incoming.Set(To(conn), incoming.Get(To(conn)) + 1);
            outgoing.Get(From(conn))!.Add(To(conn));
        }
        var sources = boxes.Values.Where(box => incoming.Get(box.Id) == 0 && outgoing.Get(box.Id)!.Count == 1).ToList();
        if (sources.Count < 6) return null;
        var targets = sources.Select(box => boxes.Get(outgoing.Get(box.Id)![0])!).ToList();
        var origin = sources[0].Cx;
        var track = targets[0].Cy;
        // A vertical spine gives a wide diagram room for one incoming source on
        // either side of each target and keeps the terminal routes independent.
        if (sources.Any(source => source.Cx != origin)
            || targets.Any(target => target.Cy != track || target.Cx <= origin)
            || targets.Distinct().Count() < 3) return null;
        var byTarget = new JsMap<Box, List<Box>>();
        foreach (var box in targets) byTarget.Set(box, []);
        for (var index = 0; index < sources.Count; index++) byTarget.Get(targets[index])!.Add(sources[index]);
        var spine = boxes.Values.Where(box => incoming.Get(box.Id) != 0).ToList();
        Js.Sort(spine, (a, b) => a.Cx - b.Cx);
        if (sources.Count + spine.Count == boxes.Count && spine.Select((box, index) => (box, index)).All(entry =>
                entry.box.Cy == track && outgoing.Get(entry.box.Id)!.Count == (entry.index < spine.Count - 1 ? 1 : 0)
                && outgoing.Get(entry.box.Id)!.ElementAtOrDefault(0) == (entry.index + 1 < spine.Count ? spine[entry.index + 1].Id : null))
            && byTarget.Values.All(group => group.Count <= 2))
        {
            const double gap = 96;
            var moved = boxes.Clone();
            double rowY = 0;
            foreach (var target in spine)
            {
                var group = byTarget.Get(target) ?? [];
                Js.Sort(group, (a, b) => a.Cy - b.Cy);
                var (left, right) = (group.ElementAtOrDefault(0), group.ElementAtOrDefault(1));
                var rowHeight = Math.Max(Math.Max(target.Height, left?.Height ?? 0), right?.Height ?? 0);
                Box Place(Box box, double x) => Move(box, x, rowY + (rowHeight - box.Height) / 2);
                moved.Set(target.Id, Place(target, -target.Width / 2));
                if (left is not null) moved.Set(left.Id, Place(left, -target.Width / 2 - gap - left.Width));
                if (right is not null) moved.Set(right.Id, Place(right, target.Width / 2 + gap));
                rowY += rowHeight + gap;
            }
            return moved;
        }
        return null;
    }

    internal static JsMap<string, Box>? StrongestLayerOrder(JsMap<string, Box> components, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames)
    {
        var candidates = new[] { true, false }.SelectMany(vertical => LayerOrder(components, connections, frames, vertical, true)).ToList();
        Js.Sort(candidates, (a, b) => b.Improvement - a.Improvement);
        return candidates.Count > 0 ? candidates[0].Moved : null;
    }

    internal static IEnumerable<StructuredProposal> DirectedColumnCandidates(JsMap<string, Box> boxes, JsMap<string, Box> original,
        DirectedColumnGroup group)
    {
        var (columns, links) = (group.Columns, group.Links);
        var sinks = columns[^1].Select(id => original.Get(id)!).ToList();
        Js.Sort(sinks, (a, b) => a.Cy - b.Cy);
        var branches = columns[^2].Select(id => original.Get(id)!).ToList();
        Js.Sort(branches, (a, b) => a.Cy - b.Cy);
        if (sinks.Count < 2 || sinks.Count > 5 || branches.Count < 3 || branches.Count > 5) yield break;
        List<JsonObject> Incoming(string id) => links.Where(edge => edge.Str("to") == id).ToList();
        var orders = new List<List<Box>> { sinks };
        for (var i = 1; i < sinks.Count; i++)
        {
            if (Incoming(sinks[i - 1].Id).Count < 2 || Incoming(sinks[i].Id).Count < 2) continue;
            var swapped = sinks.ToList();
            (swapped[i - 1], swapped[i]) = (swapped[i], swapped[i - 1]);
            orders.Insert(0, swapped);
        }
        var center = (branches[0].Cy + branches[^1].Cy) / 2;
        var middle = branches.Aggregate((best, box) => Math.Abs(box.Cy - center) < Math.Abs(best.Cy - center) ? box : best);
        var centerLink = Incoming(middle.Id).Find(edge => edge.Str("from") == columns[^3][0]);
        string? CenterPorts(JsonObject edge, string end) => ReferenceEquals(edge, centerLink) ? (end == "source" ? "right" : "left") : null;
        var gap = Js.MaxOf(sinks.Select(box => box.Height)) + 84;
        foreach (var ordered in orders)
        {
            var insets = ordered.Select((box, index) => (box, index)).Any(entry =>
                Incoming(entry.box.Id).Count == 1 && entry.index != (ordered.Count - 1) / 2.0) ? new double[] { 40, 0 } : [0];
            foreach (var inset in insets)
            {
                var moved = boxes.Clone();
                foreach (var id in columns.SelectMany(ids => ids)) moved.Set(id, original.Get(id)!);
                for (var index = 0; index < ordered.Count; index++)
                {
                    var box = ordered[index];
                    var offset = (index - (ordered.Count - 1) / 2.0) * gap;
                    // Pull in singly owned satellites while leaving room for the shared
                    // sinks' side approaches in the middle of the column.
                    var trim = Incoming(box.Id).Count == 1 ? JsSign(offset) * inset : 0;
                    moved.Set(box.Id, Move(box, box.X + 8, center + offset - trim - box.Height / 2));
                }
                foreach (var ids in columns.Take(Math.Max(0, columns.Count - 2)))
                {
                    if (ids.Count != 1) continue;
                    var box = original.Get(ids[0])!;
                    moved.Set(box.Id, Move(box, box.X, center - 24 - box.Height / 2));
                }
                yield return new(moved, CenterPorts);
            }
        }
    }

    internal static IEnumerable<StructuredProposal> SpineShortcutCandidates(ArchScene scene, IReadOnlyList<CrossingPair> crossings)
    {
        if (scene.Titles.Boundaries.Count > 0) yield break;
        var boxes = scene.Boxes;
        var relations = scene.Routes.Select(route => route.Relation).ToList();
        var crossed = new JsSet<JsonObject>();
        foreach (var pair in crossings)
        {
            crossed.Add(pair.Relation);
            crossed.Add(pair.Other);
        }
        List<JsonObject> Outgoing(string? id) => relations.Where(relation => relation.Str("from") == id).ToList();
        static bool Follows(Box a, Box b) => a.Y + a.Height <= b.Y && Math.Abs(a.Cx - b.Cx) <= Math.Min(a.Width, b.Width) / 4;
        foreach (var shortcut in relations)
        {
            var start = boxes.Get(From(shortcut))!;
            var end = boxes.Get(To(shortcut))!;
            if (!Follows(start, end)) continue;
            foreach (var step in Outgoing(start.Id))
            {
                var middle = boxes.Get(To(step))!;
                if (!Follows(start, middle) || !Follows(middle, end)
                    || !Outgoing(middle.Id).Any(edge => edge.Str("to") == end.Id)) continue;
                var branches = Outgoing(middle.Id).Where(edge => edge.Str("to") != end.Id).ToList();
                if (branches.Count == 0) continue;
                if (crossed.Has(shortcut))
                {
                    foreach (var side in new[] { "left", "right" })
                        yield return new(boxes, (edge, _) => ReferenceEquals(edge, shortcut) ? side : null);
                }

                var feedback = Outgoing(end.Id).Find(edge => Follows(boxes.Get(To(edge))!, start));
                var bypasses = branches.Where(edge => Outgoing(edge.Str("to")).Any(next => next.Str("to") == end.Id)).ToList();
                var leaves = branches.Where(edge => Outgoing(edge.Str("to")).Count == 0).ToList();
                var startBranches = Outgoing(start.Id).Where(edge => !ReferenceEquals(edge, shortcut) && !ReferenceEquals(edge, step)).ToList();
                if (feedback is null || bypasses.Count != 1 || leaves.Count != 1 || branches.Count != 2
                    || startBranches.Count > 1 || startBranches.Any(edge => Outgoing(edge.Str("to")).Count > 0)) continue;
                // A previous routing pass may clear the shortcut by pushing a branch
                // into the bypass's arrival, leaving a crossing in the same corridor.
                var bypassExit = Outgoing(bypasses[0].Str("to")).Find(edge => edge.Str("to") == end.Id)!;
                if (!new[] { shortcut, feedback, bypassExit }.Concat(branches).Any(crossed.Has)) continue;
                var bypass = boxes.Get(To(bypasses[0]))!;
                var leaf = boxes.Get(To(leaves[0]))!;
                // Put the lateral branches together and reserve the opposite side for
                // the nested shortcut and return. At their shared card the outer
                // return departs below the inner shortcut's arrival.
                var direction = Js.Or(JsSign(bypass.Cx - middle.Cx), 1);
                var side2 = direction > 0 ? "left" : "right";
                string? SideFor(JsonObject edge, string _) => ReferenceEquals(edge, shortcut) || ReferenceEquals(edge, feedback) ? side2 : null;
                double? PortOrderFor(JsonObject edge, string endpoint, string face)
                {
                    if (face != side2) return null;
                    if (ReferenceEquals(edge, shortcut) && endpoint == "target") return double.NegativeInfinity;
                    if (ReferenceEquals(edge, feedback) && endpoint == "source") return double.PositiveInfinity;
                    return null;
                }
                double Outside(Box box, double gap) => middle.Cx + direction * ((middle.Width + box.Width) / 2 + gap);
                static void Put(JsMap<string, Box> moved, Box box, double cx, double cy) => moved.Set(box.Id, Move(box, cx - box.Width / 2, cy - box.Height / 2));
                foreach (var bypassGap in new double[] { 44, -44 })
                {
                    var moved = boxes.Clone();
                    Put(moved, leaf, Outside(leaf, 60), middle.Cy - 12);
                    var bypassY = middle.Y + middle.Height + 28 + bypass.Height / 2;
                    Put(moved, bypass, Outside(bypass, bypassGap), bypassY);
                    Put(moved, end, end.Cx, bypassY + (bypass.Height + end.Height) / 2 + 28);
                    foreach (var edge in startBranches)
                    {
                        var branch = boxes.Get(To(edge))!;
                        Put(moved, branch, Outside(branch, 64), start.Cy + 28);
                    }
                    yield return new(moved, SideFor, PortOrderFor);
                }
            }
        }
    }

    internal static IEnumerable<JsMap<string, Box>> FrameEnclosureCandidates(JsMap<string, Box> components,
        IReadOnlyList<(ArchBoundary Frame, Box Box)> enclosures)
    {
        const double gap = 24;
        var seen = new JsSet<string>();
        JsMap<string, Box>? Clear(Box box, double x, double y)
        {
            var key = Js.Stringify(new JsonArray(box.Id, x, y));
            if (seen.Has(key)) return null;
            seen.Add(key);
            var candidate = Move(box, x, y);
            return x >= 0 && y >= 0 && (x != box.X || y != box.Y)
                && components.Values.All(other => ReferenceEquals(other, box) || !Geometry.RectsOverlap(candidate, other, gap))
                ? components.With(box.Id, candidate) : null;
        }
        foreach (var (frame, box) in enclosures)
        {
            foreach (var (x, y) in new[]
            {
                (frame.X - box.Width - gap, box.Y),
                (frame.X + frame.Width + gap, box.Y),
                (box.X, frame.Y - box.Height - gap),
                (box.X, frame.Y + frame.Height + gap),
            })
            {
                var moved = Clear(box, x, y);
                if (moved is not null) yield return moved;
            }
        }

        var frames = new JsSet<ArchBoundary>();
        foreach (var (frame, _) in enclosures) frames.Add(frame);
        foreach (var frame in frames)
        {
            var wraps = new JsSet<string>();
            foreach (var id in frame.Wraps) wraps.Add(id);
            var members = wraps.Select(id => components.Get(id)).OfType<Box>().ToList();
            if (members.Count < 2) continue;
            // Bringing an outer member beside its nearest sibling can remove an
            // entire empty bay from the frame, including several enclosed outsiders.
            var extremes = new JsSet<Box>();
            foreach (var order in new Func<Box, Box, double>[]
            {
                (a, b) => a.X - b.X,
                (a, b) => b.X + b.Width - a.X - a.Width,
                (a, b) => a.Y - b.Y,
                (a, b) => b.Y + b.Height - a.Y - a.Height,
            })
            {
                var sorted = members.ToList();
                Js.Sort(sorted, order);
                extremes.Add(sorted[0]);
            }
            foreach (var box in extremes)
            {
                double Distance(Box other) => Math.Abs(other.Cx - box.Cx) + Math.Abs(other.Cy - box.Cy);
                var peers = members.Where(other => !ReferenceEquals(other, box)).ToList();
                Js.Sort(peers, (a, b) => Distance(a) - Distance(b));
                var peer = peers[0];
                foreach (var (x, y) in new[]
                {
                    (peer.X - box.Width - gap, peer.Y),
                    (peer.X + peer.Width + gap, peer.Y),
                    (peer.X, peer.Y - box.Height - gap),
                    (peer.X, peer.Y + peer.Height + gap),
                })
                {
                    var moved = Clear(box, x, y);
                    if (moved is not null) yield return moved;
                }
            }
        }
    }
}
