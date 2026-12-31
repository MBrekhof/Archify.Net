using System.Text;

namespace Archify.Net;

// structured-subtree-candidates.mjs at v3.5.0: sharedFrameFanCandidates, spineFanOutCandidates, pendantSubtreeCandidates
// (the last two yield `{ boxes }`).
public static partial class PlacementCandidates
{
    const double subtreeBoundsTolerance = 0.0001;
    const double subtreeHorizontalSlack = 48.0001;
    const double upperPocketMinimumTop = 200;

    static (JsMap<string, JsSet<string>> Neighbors, JsMap<string, JsSet<string>> Outgoing) RouteAdjacency(JsMap<string, Box> boxes, List<SceneRoute> routes)
    {
        var neighbors = new JsMap<string, JsSet<string>>();
        var outgoing = new JsMap<string, JsSet<string>>();
        foreach (var id in boxes.Keys)
        {
            neighbors.Set(id, []);
            outgoing.Set(id, []);
        }
        foreach (var route in routes)
        {
            var (from, to) = (route.Relation.Str("from")!, route.Relation.Str("to")!);
            if (from == to) continue;
            neighbors.Get(from)!.Add(to);
            neighbors.Get(to)!.Add(from);
            outgoing.Get(from)!.Add(to);
        }
        return (neighbors, outgoing);
    }

    // Several members use a common service outside their frame. Face them
    // toward it, with any private continuation directly behind its owner.
    // A connection from beyond the service needs the outside lane so it can
    // reach its branch without cutting across the other service connections.
    internal static IEnumerable<JsMap<string, Box>> SharedFrameFanCandidates(ArchScene scene, List<CrossingPair> pairs)
    {
        var boxes = scene.Boxes;
        var (neighbors, outgoing) = RouteAdjacency(boxes, scene.Routes);
        var cards = boxes.Values.ToList();
        List<Box> Peers(Box card) => neighbors.Get(card.Id)!.Select(id => boxes.Get(id)!).ToList();
        var crossed = pairs.SelectMany(pair => new[] { pair.Relation, pair.Other }).Distinct().ToList();
        var framed = scene.Titles.Boundaries.SelectMany(frame => frame.Wraps).ToHashSet();
        foreach (var frame in scene.Titles.Boundaries)
        {
            var members = cards.Where(card => Wraps(frame, card.Id)).ToList();
            if (members.Count < 3 || members.Count != frame.Wraps.Count()) continue;
            foreach (var hub in cards)
            {
                var hubAbove = hub.Y + hub.Height <= frame.Y;
                if (!hubAbove && hub.Y < frame.Y + frame.Height) continue;
                var front = members.Where(card => neighbors.Get(hub.Id)!.Has(card.Id)).ToList();
                if (front.Count < 3) continue;
                var back = members.Where(card => !front.Contains(card)).ToList();
                var attached = back.Select(card => Peers(card).Where(front.Contains).ToList()).ToList();
                if (attached.Any(row => row.Count != 1)) continue;
                bool Beyond(Box peer) => hubAbove ? peer.Cy < hub.Y : peer.Cy > hub.Y + hub.Height;
                Box? Outside(Box card) => Peers(card).Find(Beyond);
                // Use the order of the other incoming lanes. A bypass near the hub's
                // center can still be the leftmost entry into the group.
                var entries = Peers(hub).Where(Beyond).Select(card => card.Cx).ToList();
                var split = entries.Count < 2 ? hub.Cx : (Js.MinOf(entries) + Js.MaxOf(entries)) / 2;
                int Lane(Box card) => Outside(card) is { } peer ? (peer.Cx < split ? -1 : 1) : 0;
                // No branch can move outside the others if all follow the same lane.
                if (front.Select(Lane).Distinct().Count() < 2) continue;
                if (!crossed.Any(relation => front.Any(card => Outside(card) is { } peer
                    && ((card.Id == From(relation) && peer.Id == To(relation)) || (card.Id == To(relation) && peer.Id == From(relation)))))) continue;
                var ends = cards.Where(card => !framed.Contains(card.Id) && neighbors.Get(card.Id)!.Count == 1
                    && members.Contains(Peers(card)[0]) && outgoing.Get(card.Id)!.Count == 0).ToList();
                // A local move can leave one terminal stranded on the service side.
                // Only return it to the opposite side if a terminal row already exists.
                var terminalRow = ends.Where(card => hubAbove ? card.Y >= frame.Y + frame.Height : card.Y + card.Height <= frame.Y).ToList();
                if (ends.Count > 0 && terminalRow.Count == 0) continue;
                const double gap = 56;
                var width = front.Aggregate(0.0, (sum, card) => sum + card.Width) + gap * (front.Count - 1);
                var top = Js.MinOf(members.Select(card => card.Y));
                var bottom = Js.MaxOf(members.Select(card => card.Y + card.Height));
                double Y(Box card, bool first) => first == hubAbove ? top : bottom - card.Height;
                // Both sorts work in place: the second round starts from the order the first one left `ends` in.
                foreach (var seed in new[] { front.ToList(), Enumerable.Reverse(front).ToList() })
                {
                    var moved = boxes.Clone();
                    var x = Math.Max(Js.MinOf(members.Select(card => card.X)), frame.X + (frame.Width - width) / 2);
                    Js.Sort(seed, (a, b) => Lane(a) - Lane(b));
                    foreach (var card in seed)
                    {
                        moved.Set(card.Id, Move(card, x, Y(card, true)));
                        x += card.Width + gap;
                    }
                    for (var i = 0; i < back.Count; i++)
                    {
                        var parent = moved.Get(attached[i][0].Id)!;
                        moved.Set(back[i].Id, Move(back[i], parent.Cx - back[i].Width / 2, Y(back[i], false)));
                    }
                    double OwnerX(Box card) => moved.Get(Peers(card)[0].Id)!.Cx;
                    var right = double.NegativeInfinity;
                    Js.Sort(ends, (a, b) => OwnerX(a) - OwnerX(b));
                    foreach (var card in ends)
                    {
                        var left = Math.Max(right + 40, OwnerX(card) - card.Width / 2);
                        var row = terminalRow.Contains(card) ? card : terminalRow[0];
                        moved.Set(card.Id, Move(card, left, row.Cy - card.Height / 2));
                        right = left + card.Width;
                    }
                    yield return moved;
                }
            }
        }
    }

    sealed record SpineBranch(List<string> Ids, bool Incoming, bool Reciprocal, int Depth, string? External);

    // Removing the hub must leave disjoint paths. Walk through the frame edge
    // before ranking them so an exclusive external successor counts too.
    static (string Hub, SpineBranch Entry, SpineBranch Tail, List<SpineBranch> Leaves, List<SpineBranch> Returns)? SpineBranches(ArchScene scene)
    {
        var (boxes, boundaries) = (scene.Boxes, scene.Titles.Boundaries);
        if (boundaries.Count > 1 || scene.Routes.Any(route => From(route.Relation) == To(route.Relation))) return null;
        var (neighbors, outgoing) = RouteAdjacency(boxes, scene.Routes);
        var members = (boundaries.Count > 0 ? boundaries[0].Wraps : boxes.Keys).ToHashSet();
        var hub = boxes.Keys.FirstOrDefault(id => members.Contains(id) && outgoing.Get(id)!.Count >= 4);
        if (hub is null) return null;

        var seen = new HashSet<string> { hub };
        var branches = new List<SpineBranch>();
        foreach (var first in neighbors.Get(hub)!)
        {
            var incoming = !outgoing.Get(hub)!.Has(first);
            var reciprocal = !incoming && outgoing.Get(first)!.Has(hub);
            var ids = new List<string>();
            var previous = hub;
            string? current = first;
            while (current is not null)
            {
                if (seen.Contains(current) || neighbors.Get(current)!.Count > 2) return null;
                if (incoming ? !outgoing.Get(current)!.Has(previous) : !outgoing.Get(previous)!.Has(current)) return null;
                seen.Add(current);
                ids.Add(current);
                var next = neighbors.Get(current)!.FirstOrDefault(id => id != previous);
                if (!members.Contains(current) && next is not null) return null;
                previous = current;
                current = next;
            }
            var depth = ids.Count;
            string? external = null;
            if (!members.Contains(ids[^1]))
            {
                external = ids[^1];
                ids.RemoveAt(ids.Count - 1);
            }
            if (ids.Count == 0) return null;
            branches.Add(new(ids, incoming, reciprocal, depth, external));
        }
        if (seen.Count != boxes.Count) return null;
        var entries = branches.Where(branch => branch.Incoming).ToList();
        var forward = branches.Where(branch => !branch.Incoming && !branch.Reciprocal).ToList();
        if (entries.Count != 1 || forward.Count == 0) return null;
        var tail = forward.Aggregate((best, branch) => branch.Depth > best.Depth ? branch : best);
        var leaves = forward.Where(branch => branch != tail).ToList();
        var returns = branches.Where(branch => branch.Reciprocal).ToList();
        if (leaves.Concat(returns).Any(branch => branch.Ids.Count > 2)) return null;
        return (hub, entries[0], tail, leaves, returns);
    }

    // A connected pair needs room for departures from both ends and its label.
    // Unconnected neighbors in a fan only need one lane between their cards.
    const double spineLaneGap = 2 * RoutingGeometry.MIN_PARALLEL_DEPARTURE;

    // Center the spine on its hub and each fan on the span of its cards.
    static (double Height, List<(Box Box, double X)> Cards) SpineRow(List<string> ids, JsMap<string, Box> boxes,
        Dictionary<(string, string), double> gaps, string? pivot = null)
    {
        double width = 0;
        double? pivotX = null;
        var cards = new List<(Box Box, double X)>();
        for (var index = 0; index < ids.Count; index++)
        {
            var box = boxes.Get(ids[index])!;
            if (index > 0) width += gaps.GetValueOrDefault((ids[index - 1], ids[index]), RoutingGeometry.MIN_PARALLEL_DEPARTURE);
            if (ids[index] == pivot) pivotX = width + box.Width / 2;
            cards.Add((box, width));
            width += box.Width;
        }
        var center = pivotX ?? width / 2;
        return (Js.MaxOf(cards.Select(card => card.Box.Height)), cards.Select(card => (card.Box, card.X - center)).ToList());
    }

    internal static IEnumerable<StructuredProposal> SpineFanOutCandidates(ArchScene scene)
    {
        if (SpineBranches(scene) is not { } branches) yield break;
        var (hub, entry, tail, leaves, returns) = branches;
        var boxes = scene.Boxes;
        var gaps = new Dictionary<(string, string), double>();
        foreach (var route in scene.Routes)
        {
            var (from, to) = (From(route.Relation), To(route.Relation));
            var gap = Math.Max(gaps.GetValueOrDefault((from, to), spineLaneGap), RoutingGeometry.HorizontalLabelClearance(route.Relation));
            gaps[(from, to)] = gap;
            gaps[(to, from)] = gap;
        }
        var insets = scene.Titles.Boundaries.Count > 0
            ? ArchitectureCompiler.BoundaryInsets(scene.Titles.Boundaries[0].Source.Num("pad") ?? 30, true) : default;
        var spine = SpineRow([.. Enumerable.Reverse(entry.Ids), hub, .. tail.Ids], boxes, gaps, hub);
        var positions = new Dictionary<string, (double X, double Cy)>();
        var externals = new Dictionary<string, (double X, int Sign, double Extent)>();
        void PlaceRow((double Height, List<(Box Box, double X)> Cards) row, double cy)
        {
            foreach (var (box, x) in row.Cards) positions[box.Id] = (x, cy);
        }
        PlaceRow(spine, 0);

        foreach (var (group, end, sign) in new[] { (leaves, tail, 1), (returns, entry, -1) })
        {
            var extent = spine.Height / 2;
            if (group.Count > 0)
            {
                // Extend short chains away from the center so their heads face the hub.
                var ids = group.SelectMany((branch, i) => i < group.Count / 2.0 ? Enumerable.Reverse(branch.Ids) : branch.Ids).ToList();
                var row = SpineRow(ids, boxes, gaps);
                PlaceRow(row, sign * (extent + spineLaneGap + row.Height / 2));
                extent += spineLaneGap + row.Height;
            }
            foreach (var branch in group.Prepend(end))
            {
                if (string.IsNullOrEmpty(branch.External)) continue;
                var anchor = boxes.Get(branch.Ids[^1])!;
                externals[branch.External] = (positions[anchor.Id].X + (anchor.Width - boxes.Get(branch.External)!.Width) / 2, sign, extent);
            }
        }

        // Reflect around the spine before the common margin and frame refit.
        foreach (var side in new[] { 1, -1 })
        {
            var moved = new JsMap<string, Box>();
            foreach (var (id, box) in boxes.Entries)
            {
                if (externals.TryGetValue(id, out var ext))
                {
                    var finalSign = side * ext.Sign;
                    var inset = finalSign < 0 ? insets.Top : insets.Bottom;
                    var gap = Math.Max(spineLaneGap, inset + RoutingGeometry.MIN_PARALLEL_DEPARTURE);
                    var cy = finalSign * (ext.Extent + gap + box.Height / 2);
                    moved.Set(id, Move(box, ext.X, cy - box.Height / 2));
                }
                else moved.Set(id, Move(box, positions[id].X, side * positions[id].Cy - box.Height / 2));
            }
            yield return new(moved);
        }
    }

    internal static IEnumerable<JsMap<string, Box>> PendantSubtreeCandidates(ArchScene scene)
    {
        var (boxes, routes) = (scene.Boxes, scene.Routes);
        var (neighbors, outgoing) = RouteAdjacency(boxes, routes);
        var frames = scene.Titles.Boundaries;
        string ScopeOf(string id) => string.Concat(frames.Select(frame => frame.Wraps.Contains(id) ? "1" : "0"));
        var contentRight = Js.MaxOf(boxes.Values.Select(box => box.X + box.Width));
        var contentBottom = Js.MaxOf(boxes.Values.Select(box => box.Y + box.Height));
        var seenBridges = new JsSet<string>();
        var seenMoves = new JsSet<string>();

        foreach (var route in routes)
        {
            var (anchorId, rootId) = (route.Relation.Str("from")!, route.Relation.Str("to")!);
            if (anchorId == rootId) continue;
            var bridgeKey = $"{anchorId}->{rootId}";
            if (seenBridges.Has(bridgeKey)) continue;
            seenBridges.Add(bridgeKey);

            var subtree = new JsSet<string> { rootId };
            var queue = new List<string> { rootId };
            var isBridge = true;
            for (var head = 0; head < queue.Count; head++)
            {
                var current = queue[head];
                foreach (var next in neighbors.Get(current)!)
                {
                    if ((current == rootId && next == anchorId) || (current == anchorId && next == rootId)) continue;
                    if (next == anchorId)
                    {
                        isBridge = false;
                        break;
                    }
                    if (!subtree.Has(next))
                    {
                        subtree.Add(next);
                        queue.Add(next);
                    }
                }
                if (!isBridge || subtree.Count > 6) break;
            }
            var fanOutChildren = outgoing.Get(rootId)!.Count(id => subtree.Has(id));
            if (!isBridge || subtree.Count < 3 || subtree.Count > 6 || subtree.Count > boxes.Count - 2
                || fanOutChildren < 2 || frames.Count > 0) continue;
            var rootScope = ScopeOf(rootId);
            var inner = subtree.Select(id => boxes.Get(id)!).ToList();
            if (inner.Any(box => box.Source["pos"].Truthy() || ScopeOf(box.Id) != rootScope)) continue;

            var anchor = boxes.Get(anchorId)!;
            var root = boxes.Get(rootId)!;
            if (Math.Abs(root.Cx - anchor.Cx) < 48 || Math.Abs(root.Cy - anchor.Cy) < 48) continue;

            var links = routes.Where(link => (link.Relation.Str("from") == anchorId && link.Relation.Str("to") == rootId)
                || (link.Relation.Str("from") == rootId && link.Relation.Str("to") == anchorId)).ToList();
            var others = boxes.Values.Where(box => !subtree.Has(box.Id)).ToList();
            var minBridgeGapX = Js.MaxOf(links.Select(link => RoutingGeometry.HorizontalLabelClearance(link.Relation)), 72);
            const double gap = 28;

            var subTop = Js.MinOf(inner.Select(member => member.Y));
            var subBottom = Js.MaxOf(inner.Select(member => member.Y + member.Height));
            var subHeight = subBottom - subTop;
            var side = root.Cx - anchor.Cx > 0 ? 1 : -1;
            var sideBlockers = others.Where(other => side > 0
                ? other.X + other.Width > anchor.X + anchor.Width + 24
                : other.X < anchor.X - 24).ToList();
            var firstSideBlockerTop = sideBlockers.Count > 0 ? Js.MinOf(sideBlockers.Select(other => other.Y)) : double.PositiveInfinity;
            double? upperPocketRootCy = subTop > upperPocketMinimumTop && firstSideBlockerTop - 36 - subHeight >= 40
                ? root.Cy + (firstSideBlockerTop - 36 - subBottom)
                : null;

            var shifts = new List<(double Dx, double Dy)>();
            var targets = new List<double> { anchor.Cy };
            if (upperPocketRootCy is { } pocket) targets.Add(pocket);
            if (root.Cy > anchor.Cy + 80)
            {
                targets.Add(anchor.Cy - anchor.Height - 68);
                targets.Add(anchor.Cy - 96);
            }
            foreach (var targetCy in targets)
            {
                var dy = targetCy - root.Cy;
                var dxCandidates = new JsSet<double> { 0 };
                if (side > 0)
                {
                    var minRootX = targetCy == anchor.Cy ? anchor.X + anchor.Width + minBridgeGapX : anchor.X + anchor.Width + 72;
                    var minShiftForOthers = double.NegativeInfinity;
                    foreach (var member in inner)
                    {
                        var top = member.Y + dy;
                        var bottom = top + member.Height;
                        foreach (var other in others)
                        {
                            if (other.Y + other.Height + gap <= top || bottom + gap <= other.Y) continue;
                            if (other.Cx <= member.Cx + 80)
                                minShiftForOthers = Math.Max(minShiftForOthers, other.X + other.Width + 44 - member.X);
                        }
                    }
                    var pulledDx = Math.Max(minRootX - root.X, minShiftForOthers);
                    if (double.IsFinite(pulledDx)) dxCandidates.Add(pulledDx);
                    if (minShiftForOthers > 0) dxCandidates.Add(minShiftForOthers);
                }
                else
                {
                    var maxRootX = targetCy == anchor.Cy ? anchor.X - root.Width - minBridgeGapX : anchor.X - root.Width - 72;
                    var maxShiftForOthers = double.PositiveInfinity;
                    foreach (var member in inner)
                    {
                        var top = member.Y + dy;
                        var bottom = top + member.Height;
                        foreach (var other in others)
                        {
                            if (other.Y + other.Height + gap <= top || bottom + gap <= other.Y) continue;
                            if (other.Cx >= member.Cx - 80)
                                maxShiftForOthers = Math.Min(maxShiftForOthers, other.X - 44 - member.Width - member.X);
                        }
                    }
                    var pulledDx = Math.Min(maxRootX - root.X, maxShiftForOthers);
                    if (double.IsFinite(pulledDx)) dxCandidates.Add(pulledDx);
                    if (maxShiftForOthers < 0) dxCandidates.Add(maxShiftForOthers);
                }
                foreach (var dx in dxCandidates) shifts.Add((dx, dy));
            }
            {
                var dx = anchor.Cx - root.Cx;
                shifts.Add((dx, 0));
                var vSide = root.Cy - anchor.Cy > 0 ? 1 : -1;
                var targetRootY = vSide > 0 ? anchor.Y + anchor.Height + 72 : anchor.Y - root.Height - 72;
                shifts.Add((dx, targetRootY - root.Y));
            }

            foreach (var (dx, dy) in shifts)
            {
                if (Math.Abs(dx) + Math.Abs(dy) < 48) continue;
                var changed = inner.Select(member => Move(member, member.X + dx, member.Y + dy)).ToList();
                if (changed.Where((member, index) => member.X < 40 || member.Y < 40
                    || member.X + member.Width > contentRight + subtreeHorizontalSlack
                    || member.Y + member.Height > contentBottom + subtreeBoundsTolerance
                    || others.Any(other => Geometry.RectsOverlap(other, member, gap))
                    || frames.Any(frame => !frame.Wraps.Contains(member.Id) && Geometry.RectsOverlap(frame, member, 12)
                        && !Geometry.RectsOverlap(frame, inner[index], 12))).Any()) continue;
                // JSON.stringify(changed.map(({ id, x, y }) => [id, Math.round(x), Math.round(y)]))
                var key = new StringBuilder("[");
                for (var index = 0; index < changed.Count; index++)
                {
                    if (index > 0) key.Append(',');
                    key.Append('[').Append(Js.Quote(changed[index].Id)).Append(',').Append(JsonNumber(Js.Round(changed[index].X)))
                        .Append(',').Append(JsonNumber(Js.Round(changed[index].Y))).Append(']');
                }
                var signature = key.Append(']').ToString();
                if (seenMoves.Has(signature)) continue;
                seenMoves.Add(signature);
                var moved = boxes.Clone();
                foreach (var member in changed) moved.Set(member.Id, member);
                yield return moved;
            }
        }

        static string JsonNumber(double value) => double.IsFinite(value) ? Js.Num(value) : "null";
    }
}
