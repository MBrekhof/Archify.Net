using System.Text.Json.Nodes;

namespace Archify.Net;

// frame-attachment-placement.mjs at v3.5.0: peripheralFramePlacement and the placeFrameAttachments family.
// sharedFrameTargetPlacements is in StructuredCandidates.cs.
static partial class FrameAttachmentPlacement
{
    const double AttachmentGap = 40;

    // `{ member, target, peer, variant }`: one end of a group edge seen from a sibling.
    sealed record Link(AutoNode Member, AutoNode Target, AutoNode Peer, string? Variant);
    sealed record Leaf(AutoNode Item, double Desired);
    // `[across, span, inset, along, depth]`
    readonly record struct Axes(string Across, string Span, string Inset, string Along, string Depth);

    static double Sum(IEnumerable<double> values) => values.Aggregate(0.0, (sum, value) => sum + value);

    // A card under the frame: `{ box, targets, neighbors }`.
    sealed class Trailing(Box box)
    {
        public readonly Box Box = box;
        public readonly List<Box> Targets = [];
        public readonly List<Trailing> Neighbors = [];
    }

    // Fold a trailing group beside its frame. Only unambiguous exits choose
    // the side. A shared sink can follow its peer without pulling it across
    // the frame toward a second source.
    public static JsMap<string, Box>? PeripheralFramePlacement(ArchScene scene)
    {
        var (boxes, frames) = (scene.Boxes, scene.Titles.Boundaries);
        if (scene.ViewBox[0] >= scene.ViewBox[1] || frames.Count == 0) return null;
        // Nested frames travel together. Never treat a sibling frame as loose cards.
        var members = frames.SelectMany(item => item.Wraps).ToHashSet();
        var frame = frames.Find(item => item.Wraps.Count() == members.Count);
        if (frame is null || frame.Wraps.Any(id => !boxes.Has(id))) return null;
        var outside = boxes.Values.Where(box => !members.Contains(box.Id)).ToList();
        var below = new JsMap<string, Trailing>();
        foreach (var box in outside) if (box.Y >= frame.Y + frame.Height) below.Set(box.Id, new(box));
        if (below.Count == 0) return null;

        var gap = ArchitectureCompiler.Layout.Margin;
        void Attach(string id, string peer, JsonObject relation)
        {
            if (below.Get(id) is not { } entry) return;
            if (below.Get(peer) is { } neighbor) entry.Neighbors.Add(neighbor);
            if (!members.Contains(peer)) return;
            entry.Targets.Add(boxes.Get(peer)!);
            gap = Math.Max(gap, RoutingGeometry.HorizontalLabelClearance(relation));
        }
        foreach (var route in scene.Routes)
        {
            var (from, to) = (route.Relation.Str("from")!, route.Relation.Str("to")!);
            Attach(from, to, route.Relation);
            Attach(to, from, route.Relation);
        }

        var middle = frame.X + frame.Width / 2;
        var exits = new List<(Trailing Entry, double Cy)>();
        var side = 0;
        foreach (var entry in below.Values)
        {
            var targets = entry.Targets;
            if (targets.Count == 0) continue;
            var direction = targets.All(box => box.X + box.Width <= middle) ? -1 : targets.All(box => box.X >= middle) ? 1 : 0;
            if (direction == 0) continue;
            if (side != 0 && side != direction) return null;
            side = direction;
            exits.Add((entry, Js.MinOf(targets.Select(box => box.Cy))));
        }
        if (exits.Count == 0) return null;
        Js.Sort(exits, (a, b) => a.Cy - b.Cy);
        // Walk from the frame outward. Leave unrelated cards in their own layout.
        var stack = exits.Select(exit => exit.Entry).ToList();
        for (var i = 0; i < stack.Count; i++)
            foreach (var peer in stack[i].Neighbors) if (!stack.Contains(peer)) stack.Add(peer);
        if (stack.Count != below.Count) return null;

        var moved = boxes.Clone();
        var width = Js.MaxOf(stack.Select(entry => entry.Box.Width));
        var cx = middle + side * (frame.Width / 2 + gap + width / 2);
        var bottom = Js.MaxOf(frame.Wraps.Select(id => boxes.Get(id)!.Cy));
        var cy = exits[0].Cy;
        var pitch = (bottom - cy) / Math.Max(1, stack.Count - 1);
        foreach (var entry in stack)
        {
            moved.Set(entry.Box.Id, PlacementCandidates.Position(entry.Box, cx, cy));
            cy += pitch;
        }

        var above = outside.Where(box => box.Y + box.Height <= frame.Y).ToList();
        if (above.Count == 0) return moved;
        var titleSpace = ArchitectureCompiler.Layout.BoundaryLabelFrameInset + frame.Title!.Height + ArchitectureCompiler.Layout.BoundaryLabelClearance;
        var topGap = Math.Max(frame.MemberTop - frame.Y, titleSpace);
        var shift = frame.Y - topGap - Js.MaxOf(above.Select(box => box.Y + box.Height));
        if (shift > 0) foreach (var box in above) moved.Set(box.Id, PlacementCandidates.At(box, box.X, box.Y + shift, box.Cx, box.Cy + shift));
        return moved;
    }

    static bool HasClearAttachment(AutoNode item, JsMap<AutoNode, List<Link>> links, Axes axes)
    {
        var (across, span, inset, along, depth) = axes;
        // Edges leaving an enclosing frame live on the common ancestor.
        for (var group = item.Parent?.Parent; group is not null; group = group.Parent)
            if (group.Edges.Any(edge => edge.OriginalFrom == item || edge.OriginalTo == item)) return false;
        var (_, endpoint, peer, _) = links.Get(item)![0];
        var before = item[along] + item[depth] <= peer[along];
        if (!before && item[along] < peer[along] + peer[depth]) return false;
        if (links.Get(peer)!.Any(link => link.Member == endpoint && link.Peer != item
            && link.Peer[along] < peer[along] == before)) return false;

        var track = endpoint[across] + endpoint[span] / 2;
        bool Covers(AutoNode box, double center) => center >= box[across] && center <= box[across] + box[span];
        if (peer.Children!.Any(other => other != endpoint && Covers(other, track)
            && (before ? other[along] < endpoint[along] : other[along] > endpoint[along]))) return false;
        var near = before ? item[along] + item[depth] : peer[along] + peer[depth];
        var far = before ? peer[along] : item[along];
        return !links.Keys.Any(other => other[along] < far && other[along] + other[depth] > near
            && Covers(other, peer[across] + peer[inset] + track));
    }

    static void PlaceLeavesByAttachment(List<AutoNode> frames, JsMap<AutoNode, List<Link>> links, AutoLayout layout,
        HashSet<AutoNode> adjustedPeers, Axes axes)
    {
        var (across, span, inset, along, depth) = axes;
        var ranks = new JsMap<AutoNode, JsMap<string, List<Leaf>>>();
        foreach (var (item, attachments) in links.Entries)
        {
            if (item.Children is not null || attachments.Count == 0) continue;
            var (member, target, peer, _) = attachments[0];
            if (!frames.Contains(peer) || adjustedPeers.Contains(peer) || member != item || target.Parent != peer
                || attachments.Any(link => link.Target != target)) continue;
            if (!ranks.Has(peer)) ranks.Set(peer, new JsMap<string, List<Leaf>>());
            // Keep round trips out of the slot exchange for single connections.
            var key = attachments.Count == 1 ? $"{Js.Num(item[along])}:{Js.Num(item[depth])}:{Js.Num(item[span])}" : $"#{Js.Num(item.Index)}";
            var byRank = ranks.Get(peer)!;
            if (!byRank.Has(key)) byRank.Set(key, []);
            var desired = peer[across] + peer[inset] + target[across] + (target[span] - item[span]) / 2;
            byRank.Get(key)!.Add(new Leaf(item, desired));
        }

        // Keep the rank and card sizes. Allocate its existing slots in the same
        // order as the real attachment points, then translate the rank as a unit.
        var sameSizeRanks = ranks.Values.SelectMany(byRank => byRank.Values).ToList();
        foreach (var leaves in sameSizeRanks)
        {
            if (leaves.Count > 1 && leaves.All(leaf => leaf.Desired == leaves[0].Desired)) continue;
            Js.Sort(leaves, (a, b) => a.Item[across] - b.Item[across]);
            var byPosition = leaves;
            var slots = byPosition.Select(leaf => leaf.Item[across]).ToList();
            var ordered = byPosition.ToList();
            Js.Sort(ordered, (a, b) => a.Desired - b.Desired);
            var item = ordered[0].Item;
            var items = ordered.Select(leaf => leaf.Item).ToHashSet();
            var blockers = links.Keys.Where(other => !items.Contains(other)
                && other[along] < item[along] + item[depth] + AttachmentGap
                && other[along] + other[depth] + AttachmentGap > item[along]).ToList();

            var lower = -slots[0];
            var upper = layout[span] - slots[^1] - item[span];
            if (leaves.Count == 1)
            {
                var desired = leaves[0].Desired;
                var offset = desired - item[across];
                if (offset == 0 || double.IsNaN(offset) || offset < lower || offset > upper || item.HasSelfConnection
                    || item.HasOmittedBoundary || !HasClearAttachment(item, links, axes)) continue;

                // Check the whole slide, even when the destination itself is open.
                var start = Math.Min(item[across], desired);
                var end = Math.Max(item[across], desired) + item[span];
                if (blockers.Any(other => start < other[across] + other[span] + AttachmentGap
                    && end + AttachmentGap > other[across])) continue;
                item[across] = desired;
                continue;
            }
            var candidates = new List<double> { 0, lower, upper };
            candidates.AddRange(ordered.Select((leaf, i) => leaf.Desired - slots[i]));
            foreach (var other in blockers)
            {
                foreach (var slot in slots)
                {
                    candidates.Add(other[across] - AttachmentGap - item[span] - slot);
                    candidates.Add(other[across] + other[span] + AttachmentGap - slot);
                }
            }
            var initial = Sum(byPosition.Select((leaf, index) => Math.Abs(leaf.Desired - slots[index])));
            double bestOffset = 0;
            var bestCost = double.PositiveInfinity;
            foreach (var offset in candidates)
            {
                if (offset < lower || offset > upper || slots.Any(slot => blockers.Any(other =>
                    slot + offset + item[span] + AttachmentGap > other[across] && slot + offset < other[across] + other[span] + AttachmentGap))) continue;
                var cost = Sum(ordered.Select((leaf, index) => Math.Abs(leaf.Desired - slots[index] - offset)));
                if (cost < bestCost || (cost == bestCost && Math.Abs(offset) < Math.Abs(bestOffset)))
                {
                    bestCost = cost;
                    bestOffset = offset;
                }
            }
            if (bestCost >= initial) continue;
            for (var index = 0; index < ordered.Count; index++) ordered[index].Item[across] = slots[index] + bestOffset;
        }
    }

    // The parent layout measures frames as boxes. The original endpoints let
    // a shallow peer face the part of a frame it actually connects to.
    public static void PlaceFrameAttachments(AutoNode group, AutoLayout layout, double leadingAllowance, bool relocatesLabels = false)
    {
        if (group.Children!.Count > 24 || group.Edges.Count > 36) return;
        var frames = group.Children.Where(item => item.Children is not null && item.Children.Count <= 64).ToList();
        if (frames.Count == 0) return;

        var axes = layout.Vertical
            ? new Axes("x", "width", "leftInset", "y", "height")
            : new Axes("y", "height", "topPad", "x", "width");
        var (across, span, inset, _, _) = axes;
        var links = new JsMap<AutoNode, List<Link>>();
        foreach (var item in group.Children) links.Set(item, []);
        foreach (var edge in group.Edges)
        {
            links.Get(edge.From)!.Add(new Link(edge.OriginalFrom, edge.OriginalTo, edge.To, edge.Variant));
            links.Get(edge.To)!.Add(new Link(edge.OriginalTo, edge.OriginalFrom, edge.From, edge.Variant));
        }

        double LocalCenter(AutoNode item) => item[across] + item[span] / 2;
        double FrameOrigin(AutoNode item) => item[across] + item[inset];
        var adjustedPeers = new HashSet<AutoNode>();
        foreach (var frame in frames)
        {
            var attachments = links.Get(frame)!;
            if (frame.Parallel || attachments.Count < 2 || frame.Children!.Any(item => item.Children is not null)) continue;
            var peer = attachments[0].Peer;
            if (!frames.Contains(peer) || peer.Children!.Count <= frame.Children!.Count ||
                attachments.Any(link => link.Peer != peer || link.Member.Parent != frame || link.Target.Parent != peer)) continue;

            var near = Js.MinOf(frame.Children!.Select(item => item[across]));
            var far = Js.MaxOf(frame.Children!.Select(item => item[across] + item[span]));
            var origin = FrameOrigin(frame);
            double improvement = 0;
            foreach (var (member, target, _, _) in attachments)
            {
                var center = LocalCenter(member);
                var destination = FrameOrigin(peer) + LocalCenter(target);
                improvement += Math.Abs(origin + center - destination)
                    - Math.Abs(origin + near + far - center - destination);
            }
            // Reflect across the occupied extent to keep the frame and rank the same size.
            if (improvement < 48) continue;
            foreach (var item in frame.Children!) item[across] = near + far - item[across] - item[span];
            adjustedPeers.Add(peer);
        }
        PlaceLeavesByAttachment(frames, links, layout, adjustedPeers, axes);
        if (adjustedPeers.Count > 0) PlaceIsolatedPeers(group, layout, axes, links, adjustedPeers);
        if (group.Members is not null || leadingAllowance == 0 || layout.Parallel) return;
        PlaceOptionalFrames(group, layout, axes, leadingAllowance);
        PlaceTerminalCards(group, layout, axes, links, relocatesLabels);
    }

    static void PlaceIsolatedPeers(AutoNode group, AutoLayout layout, Axes axes, JsMap<AutoNode, List<Link>> links,
        HashSet<AutoNode> adjustedPeers)
    {
        var (across, span, inset, along, depth) = axes;
        double LocalCenter(AutoNode item) => item[across] + item[span] / 2;
        double FrameOrigin(AutoNode item) => item[across] + item[inset];

        var isolated = new List<(AutoNode Item, double Desired, bool Emphasized)>();
        foreach (var (item, attachments) in links.Entries)
        {
            if (attachments.Count == 0 || (item.Children is not null && item.Children.Count != 1)) continue;
            var (member, _, peer, _) = attachments[0];
            if (!adjustedPeers.Contains(peer) ||
                attachments.Any(link => link.Peer != peer || link.Target.Parent != peer || link.Member != member)) continue;
            var average = attachments.Aggregate(0.0, (total, link) => total + LocalCenter(link.Target)) / attachments.Count;
            var anchor = member == item ? item[span] / 2 : item[inset] + LocalCenter(member);
            var emphasized = attachments.Any(link => link.Variant == "emphasis");
            isolated.Add((item, FrameOrigin(peer) + average - anchor, emphasized));
        }
        Js.Sort(isolated, (a, b) => (b.Emphasized ? 1 : 0) - (a.Emphasized ? 1 : 0));

        // Keep each isolated peer on its rank. Move it only to an open slot with
        // enough room for routes, and keep the strongest flow nearest its endpoint.
        var limit = layout[span];
        foreach (var (item, desired, _) in isolated)
        {
            var blockers = group.Children!.Where(other => other != item
                && other[along] < item[along] + item[depth] + AttachmentGap
                && other[along] + other[depth] + AttachmentGap > item[along]).ToList();
            var clamped = Math.Min(Math.Max(0, desired), limit - item[span]);
            var slots = new List<double> { clamped };
            foreach (var other in blockers)
            {
                slots.Add(other[across] - item[span] - AttachmentGap);
                slots.Add(other[across] + other[span] + AttachmentGap);
            }
            var best = item[across];
            foreach (var position in slots)
            {
                if (position < 0 || position + item[span] > limit ||
                    Math.Abs(position - desired) >= Math.Abs(best - desired)) continue;
                if (blockers.All(other => position + item[span] + AttachmentGap <= other[across]
                    || position >= other[across] + other[span] + AttachmentGap)) best = position;
            }
            if (Math.Abs(item[across] - desired) > Math.Abs(best - desired) + AttachmentGap) item[across] = best;
        }
    }

    // An optional terminal frame may be ranked below its source frame even
    // though the attachment is beside that source's incoming edges. Reuse
    // space on the leading side when the endpoint is clear in that direction.
    static void PlaceOptionalFrames(AutoNode group, AutoLayout layout, Axes axes, double leadingAllowance)
    {
        var (across, span, inset, along, depth) = axes;
        var depthInset = layout.Vertical ? "topPad" : "leftInset";
        foreach (var edge in group.Edges)
        {
            var (peer, frame, member, originalTo, variant) = (edge.From, edge.To, edge.OriginalFrom, edge.OriginalTo, edge.Variant);
            if (variant != "dashed" || peer.Children is null || frame.Children?.Count != 1
                || member.Parent != peer || originalTo.Parent != frame || frame[along] < peer[along] + peer[depth]
                || group.Edges.Any(other => other != edge && (other.From == frame || other.To == frame))) continue;

            static double Center(AutoNode box, string axis, string size) => box[axis] + box[size] / 2;
            var track = Center(member, across, span);
            var leading = peer[along] - frame[depth];
            if (leading < -leadingAllowance || peer.Children.Any(other => other != member
                && other[along] < member[along] && track >= other[across] && track <= other[across] + other[span])) continue;

            var onlyChild = frame.Children[0];
            var target = peer[across] + peer[inset] + track;
            var anchor = frame[inset] + Center(onlyChild, across, span);
            var memberAlong = peer[along] + peer[depthInset] + Center(member, along, depth);
            var childAlong = frame[depthInset] + Center(onlyChild, along, depth);
            var oldDistance = Math.Abs(frame[across] + anchor - target) + Math.Abs(frame[along] + childAlong - memberAlong);
            var desired = target - anchor;
            var blockers = group.Children!.Where(other => other != frame
                && other[along] < leading + frame[depth] && other[along] + other[depth] > leading).ToList();
            var candidates = new List<double> { desired };
            foreach (var other in blockers)
            {
                candidates.Add(other[across] - frame[span] - AttachmentGap);
                candidates.Add(other[across] + other[span] + AttachmentGap);
            }
            double? best = null;
            var bestDistance = oldDistance / 2;
            foreach (var candidate in candidates)
            {
                if (candidate < 0 || candidate + frame[span] > layout[span]
                    || blockers.Any(other => candidate < other[across] + other[span] + AttachmentGap
                        && candidate + frame[span] + AttachmentGap > other[across])) continue;
                var distance = Math.Abs(candidate - desired) + Math.Abs(leading + childAlong - memberAlong);
                if (distance < bestDistance)
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }
            if (best is { } chosen)
            {
                frame[across] = chosen;
                frame[along] = leading;
            }
        }
    }

    // Bring a detached card to a clear exit on the side that already faces it.
    static void PlaceTerminalCards(AutoNode group, AutoLayout layout, Axes axes, JsMap<AutoNode, List<Link>> links, bool relocatesLabels)
    {
        var (across, span, inset, along, depth) = axes;
        foreach (var edge in group.Edges)
        {
            var (peer, card, member, variant) = (edge.From, edge.To, edge.OriginalFrom, edge.Variant);
            if (variant != "dashed" || peer.Children is null || card.Children is not null || member.Parent != peer
                || links.Get(card)!.Count != 1) continue;
            // A straight downward route anchors its default label above its start,
            // inside the source card. Showcase can relocate that label.
            if (layout.Vertical && edge.Label && !relocatesLabels) continue;
            // Keep the label corridor beyond the frame, where the title cannot use it.
            var exit = peer[along] + peer[depth] + (layout.Vertical ? 0 : RoutingGeometry.HorizontalLabelClearance(edge.Conn));
            if (card[along] < exit) continue;
            var track = member[across] + member[span] / 2;
            if (peer.Children.Any(other => other != member && other[along] > member[along]
                && track >= other[across] - 8 && track <= other[across] + other[span] + 8)) continue;
            var desired = peer[across] + peer[inset] + track - card[span] / 2;
            if (desired < 0 || desired + card[span] > layout[span]
                || card[along] - exit + Math.Abs(card[across] - desired) < 2 * AttachmentGap) continue;
            if (group.Children!.Any(other => other != card && other != peer
                && other[along] < exit + card[depth] && other[along] + other[depth] > exit
                && other[across] < desired + card[span] + AttachmentGap
                && other[across] + other[span] + AttachmentGap > desired)) continue;
            card[across] = desired;
            card[along] = exit;
        }
    }
}
