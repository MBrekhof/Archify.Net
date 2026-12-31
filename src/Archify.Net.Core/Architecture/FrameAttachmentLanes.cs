using System.Text.Json.Nodes;

namespace Archify.Net;

// frame-attachment-lanes.mjs at v3.5.0.
static class FrameAttachmentLanes
{
    static string From(JsonObject edge) => edge.Str("from")!;
    static string To(JsonObject edge) => edge.Str("to")!;
    static double Pad(ArchBoundary frame) => frame.Source.Num("pad") ?? 30;

    // Two independent frames share a service. Putting that service beyond
    // either frame sends the other frame's connections through unrelated
    // components. Put it between the groups and face their leaves outwards.
    public static FramePlan? SharedHubPlacement(ArchScene scene, IReadOnlyList<JsonObject> connections, bool compact = false)
    {
        var (boxes, frames) = (scene.Boxes, scene.Titles.Boundaries);
        if (frames.Count != 2 || boxes.Count > 18 || connections.Count != boxes.Count - 1) return null;
        var wraps = frames.ToDictionary(frame => frame, frame => frame.Wraps.ToList());
        if (wraps.Values.Any(list => list.Count > 4)) return null;
        var members = wraps.Values.SelectMany(list => list).ToHashSet();
        if (members.Count != wraps.Values.Sum(list => list.Count) || members.Any(id => !boxes.Has(id))) return null;
        var links = new JsMap<string, List<string>>();
        foreach (var id in boxes.Keys) links.Set(id, []);
        foreach (var edge in connections)
        {
            var (from, to) = (From(edge), To(edge));
            if (!links.Has(from) || !links.Has(to) || from == to) return null;
            links.Get(from)!.Add(to);
            links.Get(to)!.Add(from);
        }
        var hubs = links.Keys.Where(id => !members.Contains(id)
            && frames.All(frame => wraps[frame].Count(links.Get(id)!.Contains) >= 2)).ToList();
        if (hubs.Count != 1) return null;
        var hub = hubs[0];
        var arms = links.Get(hub)!;
        var outside = arms.Where(id => !members.Contains(id)).ToList();
        List<string> Leaves(string id) => links.Get(id)!.Where(peer => peer != hub).ToList();
        // Only move a complete two-level tree. A bare star already has a
        // shorter placement, and a cross-link may need a different order.
        if (outside.Count > 2 || arms.Count == connections.Count || arms.Distinct().Count() != arms.Count
            || arms.Any(id => Leaves(id).Count > 2 || Leaves(id).Any(peer => links.Get(peer)!.Count != 1))
            || arms.Count + arms.Sum(id => Leaves(id).Count) != connections.Count) return null;

        double Width(string id) => boxes.Get(id)!.Width;
        double Height(string id) => boxes.Get(id)!.Height;
        List<string> External(string id) => Leaves(id).Where(peer => !members.Contains(peer)).ToList();
        List<string> Attached(ArchBoundary frame) => wraps[frame].Where(arms.Contains).ToList();
        int OuterCount(ArchBoundary frame) => Attached(frame).Sum(id => External(id).Count);
        var paired = outside.Count == 2;
        var frameGap = compact ? 60 : 72;
        var leafGap = compact ? 40 : 48;
        double gap = compact ? 24 : 36;
        // When both frames fill four slots, keep the full side lanes for
        // captions between the upper and lower elbow on each side.
        var sideGap = compact && frames.Any(frame => Attached(frame).Count < 4) ? 48 : 72;
        double Span(List<string> ids)
        {
            double sum = 0;
            for (var i = 0; i < ids.Count; i++) sum = sum + Width(ids[i]) + (i > 0 ? gap : 0);
            return sum;
        }
        double HorizontalPitch(string a, string b)
        {
            var edge = connections.First(e => (From(e) == a && To(e) == b) || (From(e) == b && To(e) == a));
            return (Width(a) + Width(b)) / 2 + Math.Max(56, RoutingGeometry.HorizontalLabelClearance(edge));
        }
        var moved = new JsMap<string, Box>();
        void Place(string id, double x, double y) =>
            moved.Set(id, PlacementCandidates.Move(boxes.Get(id)!, x - Width(id) / 2, y - Height(id) / 2));
        Place(hub, 0, 0);
        var wideFan = paired && frames.Any(frame => Attached(frame).Count > 3);
        var flanks = new Dictionary<string, string>();
        var ordered = frames.ToList();
        Js.Sort(ordered, (a, b) => OuterCount(a) - OuterCount(b));
        for (var index = 0; index < ordered.Count; index++)
        {
            var frame = ordered[index];
            // Put the two largest branches on opposite ends. Align the middle
            // member (or gap between members) with the shared service.
            var row = Attached(frame);
            Js.Sort(row, (a, b) => Leaves(b).Count - Leaves(a).Count);
            if (row.Count > 2)
            {
                var second = row[1];
                row.RemoveAt(1);
                row.Add(second);
            }
            // A wide row needs the top or bottom ports for its middle members.
            // Approach the service from the sides for the two outermost members.
            if (wideFan && row.Count >= 3)
            {
                flanks[row[0]] = "left";
                flanks[row[^1]] = "right";
            }
            var centers = new List<double> { 0 };
            for (var j = 1; j < row.Count; j++)
            {
                var (a, b) = (row[j - 1], row[j]);
                centers.Add(centers[^1] + gap + Math.Max(Width(a) + Width(b), Span(External(a)) + Span(External(b))) / 2);
            }
            var mid = (centers[(row.Count - 1) / 2] + centers[row.Count / 2]) / 2;
            var sign = index > 0 ? 1 : -1;
            var half = Js.MaxOf(wraps[frame].Select(Height)) / 2 + Pad(frame);
            var y = sign * (Height(hub) / 2 + half + frameGap);
            for (var j = 0; j < row.Count; j++)
            {
                var id = row[j];
                var x = centers[j] - mid;
                Place(id, x, y);
                var inner = Leaves(id).Where(members.Contains).ToList();
                if (inner.Count > 0)
                {
                    var peer = inner[0];
                    if (inner.Count > 1 || !wraps[frame].Contains(peer) || (j > 0 && j != row.Count - 1)) return null;
                    Place(peer, x + (j > 0 ? 1 : -1) * HorizontalPitch(id, peer), y);
                }
                var extras = External(id);
                var left = x - Span(extras) / 2;
                foreach (var peer in extras)
                {
                    Place(peer, left + Width(peer) / 2, y + sign * (half + Height(peer) / 2 + leafGap));
                    left += Width(peer) + gap;
                }
            }
        }
        // Two independent branches can read straight through the service.
        // Put the input first when only one is upstream of the shared node.
        bool Incoming(string id) => connections.Any(edge => From(edge) == id && To(edge) == hub);
        if (paired && Incoming(outside[1]) && !Incoming(outside[0])) outside.Reverse();
        for (var i = 0; i < outside.Count; i++)
        {
            var id = outside[i];
            var sign = paired && i == 0 ? -1 : 1;
            var ends = External(id);
            if (paired && !wideFan && ends.Count <= 1)
            {
                var near = sign * HorizontalPitch(hub, id);
                Place(id, near, 0);
                foreach (var peer in ends) Place(peer, near + sign * HorizontalPitch(id, peer), 0);
                continue;
            }
            // Leave the approach to the service open for wider fans.
            var extent = Js.MaxOf(moved.Values.Select(box => sign * box.Cx + box.Width / 2));
            var x = sign * (extent + sideGap + Js.MaxOf(ends.Select(Width), Width(id)) / 2);
            Place(id, x, 0);
            for (var index = 0; index < ends.Count; index++)
                Place(ends[index], x, (index > 0 ? 1 : -1) * ((Height(id) + Height(ends[index])) / 2 + 72));
        }
        if (moved.Count != boxes.Count) return null;
        if (flanks.Count == 0) return new(moved, Paired: paired);
        return new(moved, new RouterOptions(SideFor: (edge, end) => end == "source" && From(edge) == hub ? flanks.GetValueOrDefault(To(edge))
            : end == "target" && To(edge) == hub ? flanks.GetValueOrDefault(From(edge)) : null), Paired: paired);
    }

    // `{ boxes, group, main, sender, receiver, outside, neighbors, clearance, replies }`.
    sealed record Fan(JsMap<string, Box> Boxes, ArchBoundary Group, ArchBoundary Main, string Sender, string Receiver, List<string> Outside, int Replies,
        IReadOnlyList<JsonObject> Connections)
    {
        public readonly List<string> Peers = Group.Wraps.ToList(), Core = Main.Wraps.ToList();
        public List<string> Neighbors(string id) =>
            [.. Connections.Where(edge => To(edge) == id).Select(From), .. Connections.Where(edge => From(edge) == id).Select(To)];
        public IEnumerable<JsonObject> Between(string? a, string? b) =>
            Connections.Where(edge => (From(edge) == a && To(edge) == b) || (From(edge) == b && To(edge) == a));
        public double Clearance(string? a, string? b) => Js.MaxOf(Between(a, b).Select(RoutingGeometry.HorizontalLabelClearance), 0);
        public double Width(string? id) => id is null ? 0 : Boxes.Get(id)?.Width ?? 0;
        public double Height(string? id) => id is null ? 0 : Boxes.Get(id)?.Height ?? 0;
        static string From(JsonObject edge) => edge.Str("from")!;
        static string To(JsonObject edge) => edge.Str("to")!;
    }

    // Siblings all receive from one endpoint and report to another. A
    // reply to the sender is a separate edge from the report. Identify the
    // roles from adjacency, including when both frames have the same size.
    public static IEnumerable<FramePlan> FrameReturnPlacements(ArchScene scene, IReadOnlyList<JsonObject> connections)
    {
        var (boxes, frames) = (scene.Boxes, scene.Titles.Boundaries);
        if (frames.Count != 2 || boxes.Count > 16 || frames[0].Wraps.Any(frames[1].Wraps.Contains)) yield break;
        List<JsonObject> Incoming(string id) => connections.Where(edge => To(edge) == id).ToList();
        List<JsonObject> Outgoing(string id) => connections.Where(edge => From(edge) == id).ToList();
        foreach (var group in frames)
        {
            var main = frames.Find(frame => frame != group)!;
            var peers = group.Wraps.ToList();
            if (peers.Count is < 2 or > 4) continue;
            var sender = Incoming(peers[0]).FirstOrDefault()?.Str("from");
            var receiver = Outgoing(peers[0]).Find(edge => To(edge) != sender)?.Str("to");
            if (sender is null || !main.Wraps.Contains(sender) || receiver is null || !boxes.Has(receiver) || peers.Contains(receiver)) continue;
            if (!peers.All(id =>
            {
                var requests = Incoming(id);
                var reports = Outgoing(id);
                return requests.Count == 1 && From(requests[0]) == sender && reports.Count(edge => To(edge) == receiver) == 1
                    && reports.Count <= 2 && reports.All(edge => To(edge) == sender || To(edge) == receiver);
            })) continue;
            var outside = boxes.Keys.Where(id => !peers.Contains(id) && !main.Wraps.Contains(id)).ToList();
            var replies = peers.Count(id => Outgoing(id).Count == 2);
            var fan = new Fan(boxes, group, main, sender, receiver, outside, replies, connections);
            if (replies > 0)
            {
                if (SharedReturnPlacement(fan) is { } shared) yield return shared;
                // Reports may reach the core through a single outside collector.
                var relay = outside.Contains(receiver) ? receiver : null;
                if (relay is null || (Outgoing(relay).Count == 1 && Incoming(relay).Count == peers.Count))
                {
                    var entry = relay is not null ? To(Outgoing(relay)[0]) : receiver;
                    if (AdjacentFrameReturns(fan, entry, relay) is { } beside) yield return beside;
                }
            }
            if (main.Wraps.Contains(receiver) && StackedFrameReturns(fan) is { } stacked) yield return stacked;
            yield break;
        }
    }

    // Stack the entry, sender and collector between the outside dependency
    // and the two peers. Stagger the peers so the upper one's report can
    // pass the lower card and reach the collector underneath both frames.
    static FramePlan? SharedReturnPlacement(Fan fan)
    {
        const double portGutter = RoutingGeometry.AUTOMATIC_PORT_CORNER_GUTTER;
        var (boxes, sender, receiver, outside) = (fan.Boxes, fan.Sender, fan.Receiver, fan.Outside);
        if (fan.Peers.Count != 2 || !fan.Core.Contains(receiver) || fan.Core.Count != 3) return null;
        var shared = outside.Find(id => fan.Neighbors(id).Contains(sender) && fan.Neighbors(id).Contains(receiver));
        if (shared is null || outside.Count > 2 || fan.Neighbors(shared).Any(id => id != sender && id != receiver)) return null;
        var entry = fan.Core.Find(id => id != sender && id != receiver)!;
        var source = outside.Find(id => id != shared);
        if (!fan.Neighbors(entry).Contains(sender)) return null;
        if (source is not null && (fan.Neighbors(source).Count == 0 || fan.Neighbors(source).Any(id => id != entry))) return null;

        var widest = fan.Peers.ToList();
        Js.Sort(widest, (a, b) => fan.Width(b) - fan.Width(a));
        var (first, last) = (widest[0], widest[1]);
        var pad = Pad(fan.Main);
        double LabelWidth(string? a, string? b) => Js.MaxOf(fan.Between(a, b).Where(edge => edge["label"].Truthy())
            .Select(edge => RoutingGeometry.ConnectionLabelBoxAt(edge, new Pt(0, 0)).Width), 0);
        // Allow captions on both sides of the vertical request/reply pair.
        var entryWidth = boxes.Get(entry)!.Source["size"].Truthy() ? fan.Width(entry)
            : Math.Max(fan.Width(entry), Math.Ceiling(2 * (LabelWidth(entry, sender) + portGutter - pad)));
        var core = Math.Max(Math.Max(fan.Width(sender), fan.Width(receiver)), entryWidth);
        double Reach(string? id, string peer) => fan.Width(id) / 2 + Math.Max(72, LabelWidth(id, peer) + 20);
        var x = core / 2 + pad + Math.Max(Reach(source, entry), Reach(shared, receiver));
        var fanPad = Pad(fan.Group);
        var caption = Math.Max(LabelWidth(sender, first), LabelWidth(receiver, last));
        var gap = pad + fanPad + Math.Max(72, caption + portGutter);
        var fanX = x + gap + (core + fan.Width(last)) / 2;
        var offset = fan.Width(last) / 2 + portGutter;
        const double rowGap = 2 * portGutter + RoutingGeometry.READABLE_PORT_GAP;
        var upper = Math.Max(fan.Height(sender), fan.Height(first));
        var lower = Math.Max(fan.Height(receiver), fan.Height(last));
        var top = (Math.Max(fan.Height(source), fan.Height(entry)) + upper) / 2 + rowGap;
        var bottom = top + (upper + lower) / 2 + rowGap + RoutingGeometry.READABLE_FRAME_GAP;
        var moved = boxes.Clone();
        void Place(string id, double cx, double cy)
        {
            var box = moved.Get(id)!;
            moved.Set(id, PlacementCandidates.Move(box, cx - box.Width / 2, cy - box.Height / 2));
        }
        if (source is not null) Place(source, 0, 0);
        moved.Set(entry, Resized(boxes.Get(entry)!, entryWidth));
        Place(entry, x, 0);
        Place(sender, x, top);
        Place(first, fanX + offset, top);
        Place(receiver, x, bottom);
        Place(last, fanX, bottom);
        Place(shared, 0, bottom);
        // Reserve facing ports for horizontal transfers. Between rows,
        // requests and replies share the middle, and the remaining report
        // passes beyond the two frame borders.
        var reservedSides = new JsMap<JsonObject, Sides>();
        void Reserve(string a, string b, string fromSide, string toSide)
        {
            foreach (var edge in fan.Between(a, b)) reservedSides.Set(edge, From(edge) == a ? new(fromSide, toSide) : new(toSide, fromSide));
        }
        if (source is not null) Reserve(source, entry, "right", "left");
        Reserve(entry, sender, "bottom", "top");
        Reserve(shared, receiver, "right", "left");
        Reserve(sender, shared, "left", "top");
        Reserve(sender, first, "right", "left");
        Reserve(receiver, last, "right", "left");
        Reserve(sender, last, "bottom", "top");
        Reserve(first, receiver, "bottom", "bottom");
        IReadOnlyList<List<Pt>>? PreferredCandidates(PreferredCandidateContext context)
        {
            if (From(context.Conn) != first || To(context.Conn) != receiver) return null;
            var y = context.To!.Cy + lower / 2 + Math.Max(pad, fanPad) + RoutingGeometry.READABLE_FRAME_GAP;
            return [[new(context.Start.X, y), new(context.End.X, y)]];
        }
        return new(moved, new RouterOptions(ReservedSides: reservedSides, PreferredCandidates: PreferredCandidates));
    }

    // `{ ...box, width }`: the position and the centre stay as they were.
    static Box Resized(Box box, double width) => new()
    {
        Id = box.Id, X = box.X, Y = box.Y, Width = width, Height = box.Height, Cx = box.Cx, Cy = box.Cy,
        Source = box.Source, Brand = box.Brand, Relation = box.Relation,
    };

    // Put reciprocal peers in a row below the sender. A bounded width can
    // expose two pairs of facing ports without stretching the sender to match
    // a whole column of peers. Leave room on the left for their reports.
    static FramePlan? AdjacentFrameReturns(Fan fan, string entry, string? relay)
    {
        var (boxes, sender) = (fan.Boxes, fan.Sender);
        if (!fan.Core.Contains(entry) || entry == sender || fan.Core.Count > 3) return null;
        var bridge = fan.Core.Find(id => id != entry && id != sender);
        if (bridge is not null && !(fan.Neighbors(bridge).Contains(sender) && fan.Neighbors(bridge).Contains(entry))) return null;
        var peers = fan.Outside.Where(id => id != relay).ToList();
        var above = peers.Where(id => fan.Neighbors(id).All(peer => peer == entry)).ToList();
        var others = peers.Where(id => !above.Contains(id)).ToList();
        if (above.Count > 1 || others.Count > 1
            || peers.Any(id => fan.Neighbors(id).Count == 0 || fan.Neighbors(id).Any(peer => !fan.Core.Contains(peer)))) return null;
        var (top, bottom) = (above.FirstOrDefault(), others.FirstOrDefault());
        const double gap = 2 * RoutingGeometry.READABLE_FRAME_GAP;
        var span = fan.Peers.Aggregate(-gap, (x, id) => x + fan.Width(id) + gap);
        var hubWidth = boxes.Get(sender)!.Source["size"].Truthy() ? fan.Width(sender) : Math.Max(fan.Width(sender), Math.Min(span, 216));
        var left = Math.Max(Math.Max(fan.Width(entry), fan.Width(relay)), fan.Width(top));
        var middle = Math.Max(fan.Width(bridge), fan.Width(bottom));
        var lane = left + Math.Max(72, fan.Clearance(entry, bridge ?? sender));
        var turn = Math.Max(72, fan.Clearance(bridge, sender));
        var hubX = lane + Math.Max(span / 2, (bridge is not null ? middle + turn : 0) + hubWidth / 2);
        var outer = Math.Max(fan.Height(top), fan.Height(bottom));
        var core = Js.MaxOf(fan.Core.Select(id => fan.Height(id)));
        var pad = Pad(fan.Main);
        var coreY = (outer != 0 ? outer + pad + 48 : 0) + core / 2;
        // Drop the sender slightly so its return can pass underneath the bridge.
        var hubY = coreY + (bridge is not null ? 2 * RoutingGeometry.AUTOMATIC_PORT_CORNER_GUTTER : 0);
        var peerGap = pad + Pad(fan.Group) + 2 * RoutingGeometry.READABLE_PORT_GAP;
        var peerY = hubY + core / 2 + peerGap + Js.MaxOf(fan.Peers.Select(id => fan.Height(id)), fan.Height(relay)) / 2;
        var moved = boxes.Clone();
        void Place(string? id, double cx, double cy, double? width = null)
        {
            if (id is null) return;
            var w = width ?? fan.Width(id);
            var card = boxes.Get(id)!;
            moved.Set(id, PlacementCandidates.Move(Resized(card, w), cx - w / 2, cy - card.Height / 2));
        }
        Place(top, left / 2, outer / 2);
        Place(entry, left / 2, coreY);
        Place(relay, left / 2, peerY);
        Place(bottom, bridge is not null ? lane + middle / 2 : hubX, outer / 2);
        Place(bridge, lane + middle / 2, coreY);
        Place(sender, hubX, hubY, hubWidth);
        var at = hubX - span / 2;
        foreach (var id in fan.Peers)
        {
            Place(id, at + fan.Width(id) / 2, peerY);
            at += fan.Width(id) + gap;
        }
        var reservedSides = new JsMap<JsonObject, Sides>();
        if (bridge is not null)
            foreach (var edge in fan.Connections)
                if (From(edge) == sender && To(edge) == entry) reservedSides.Set(edge, new("left", "bottom"));
        return new(moved, new RouterOptions(ReservedSides: reservedSides,
            SideFor: (edge, end) => end == "source" && To(edge) == entry && fan.Peers.Contains(From(edge)) ? "bottom" : null));
    }

    // Nest returns around a single stack between the two core endpoints.
    // Each sibling receives on the right and reports to the left.
    static FramePlan? StackedFrameReturns(Fan fan)
    {
        var (boxes, sender, receiver, outside) = (fan.Boxes, fan.Sender, fan.Receiver, fan.Outside);
        var entries = outside.SelectMany(fan.Neighbors).Distinct().ToList();
        if (entries.Count == 0 || entries.Contains(sender) || entries.Any(id => !fan.Core.Contains(id))) return null;
        // Walk up from the two endpoints. Keep the cards that interact with
        // outsiders on the exposed flank and the private continuation opposite.
        var left = new HashSet<string>([receiver, .. entries, .. fan.Neighbors(receiver).Where(id => fan.Core.Contains(id) && id != sender)]);
        List<string> Column(string start, bool exposed)
        {
            var seen = new List<string> { start };
            for (var i = 0; i < seen.Count; i++)
                foreach (var peer in fan.Neighbors(seen[i]))
                    if (fan.Core.Contains(peer) && left.Contains(peer) == exposed && !seen.Contains(peer)) seen.Add(peer);
            return seen;
        }
        List<string>[] columns = [Column(receiver, true), Column(sender, false)];
        if (columns[0].Count + columns[1].Count != fan.Core.Count) return null;
        var first = Js.MaxOf(columns[0].Select(id => fan.Width(id)));
        var second = Js.MaxOf(columns[1].Select(id => fan.Width(id)));
        var row = new Dictionary<string, int>();
        foreach (var ids in columns) for (var i = 0; i < ids.Count; i++) row[ids[i]] = i;
        var height = Enumerable.Range(0, columns.Max(ids => ids.Count)).Select(i =>
            Js.MaxOf(columns.Select(ids => fan.Height(ids.ElementAtOrDefault(i))))).ToList();
        var rowGap = fan.Replies > 0 ? 48 : 68;
        var top = height.Select((_, i) => height.Skip(i + 1).Aggregate(0.0, (y, h) => y + h + rowGap)).ToList();
        var moved = boxes.Clone();
        void Place(string id, double cx, int i)
        {
            var card = boxes.Get(id)!;
            moved.Set(id, PlacementCandidates.Move(card, cx - card.Width / 2, top[i] + (height[i] - card.Height) / 2));
        }
        double edge = 0;
        foreach (var id in outside)
        {
            var peers = fan.Neighbors(id);
            if (peers.Count == 0) return null;
            // Indent short branches so the longer approach can pass behind them.
            var inset = peers.Count == 1 ? 48 : 0;
            Place(id, inset + fan.Width(id) / 2, peers.Max(peer => row[peer]));
            edge = Math.Max(edge, inset + fan.Width(id) + Js.MaxOf(peers.Select(peer => fan.Clearance(id, peer)), 72));
        }
        var gap = Js.MaxOf(columns[0].Select((id, i) => fan.Clearance(id, columns[1].ElementAtOrDefault(i))), 72);
        double[] centers = [edge + first / 2, edge + first + gap + second / 2];
        for (var side = 0; side < 2; side++) for (var i = 0; i < columns[side].Count; i++) Place(columns[side][i], centers[side], i);
        // Balance the stack by its number of attachments on each side. A
        // reciprocal fan needs more room beside the opposite report labels.
        var reports = fan.Peers.Count;
        var requests = reports + fan.Replies;
        var center = (centers[0] * reports + centers[1] * requests) / (reports + requests);
        var at = top[0] + height[0] + 100;
        foreach (var id in fan.Peers)
        {
            var card = boxes.Get(id)!;
            moved.Set(id, PlacementCandidates.Move(card, center - card.Width / 2, at));
            at += card.Height + 48;
        }
        return new(moved);
    }

    static IEnumerable<List<Box>> RowOrders(List<Box> cards)
    {
        if (cards.Count <= 1) yield return cards;
        else foreach (var card in cards)
            foreach (var rest in RowOrders(cards.Where(other => other != card).ToList())) yield return [card, .. rest];
    }

    sealed record LaneInterval(int I, int Low, int High);
    sealed record LanePlan(List<Box> Order, List<LaneInterval> Intervals, int[] Side, JsonObject? Bypass, double[] Score);

    // Each outside card covers an interval of slots along the frame. On either
    // side, disjoint intervals (or a shared endpoint) admit parallel approaches.
    // At most one outer return can pass behind the row instead of through it.
    static LanePlan? RankLanes(List<Box> order, List<List<JsonObject>> links, Func<JsonObject, string> endpoint, List<int[]> sides, int[] original,
        List<JsonObject> returns)
    {
        var index = order.Select((card, i) => (card.Id, i)).ToDictionary(entry => entry.Id, entry => entry.i);
        LanePlan? best = null;
        foreach (var bypass in returns.Prepend<JsonObject?>(null))
        {
            if (bypass is not null && index[endpoint(bypass)] is var at && at != 0 && at != order.Count - 1) continue;
            var intervals = links.Select((edges, i) =>
            {
                var slots = edges.Where(edge => edge != bypass).Select(edge => index[endpoint(edge)]).ToList();
                return new LaneInterval(i, slots.Min(), slots.Max());
            }).ToList();
            Js.Sort(intervals, (a, b) => Js.Or(a.Low - b.Low, a.High - b.High));
            var reach = intervals.Sum(interval => (interval.High - interval.Low) * links[interval.I].Count);
            foreach (var side in sides)
            {
                int[] end = [-1, -1];
                if (!intervals.All(interval =>
                {
                    if (interval.Low < end[side[interval.I]]) return false;
                    end[side[interval.I]] = interval.High;
                    return true;
                })) continue;
                // Keep the earliest declared entry points in place when costs tie.
                var changed = side.Select((value, i) => value != original[i] ? 1.0 : 0).ToList();
                var imbalance = Math.Abs(side.Length - 2 * side.Sum());
                double[] score = [bypass is not null ? 1 : 0, reach, imbalance, changed.Sum(), .. changed];
                if (best is null || ArchitectureCompiler.BetterScore(score, best.Score)) best = new(order, intervals, side, bypass, score);
            }
        }
        return best;
    }

    public static FramePlan? AttachmentLanes(ArchScene scene, IReadOnlyList<JsonObject> connections)
    {
        const double portGutter = RoutingGeometry.AUTOMATIC_PORT_CORNER_GUTTER;
        var (boxes, frames) = (scene.Boxes, scene.Titles.Boundaries);
        if (frames.Count != 1 || boxes.Count > 10) return null;
        var frame = frames[0];
        var wraps = frame.Wraps.ToList();
        if (wraps.Any(id => !boxes.Has(id))) return null;
        var inner = wraps.Select(id => boxes.Get(id)!).ToList();
        var outer = boxes.Values.Where(card => !inner.Contains(card)).ToList();
        if (inner.Count is < 3 or > 6 || outer.Count is < 3 or > 6 || inner.Any(card => card.Cy != inner[0].Cy)) return null;
        var levels = outer.Select(card => card.Cy).Distinct().ToList();
        Js.Sort(levels, (a, b) => a - b);
        if (levels.Count != 2 || levels[0] >= frame.Y || levels[1] <= frame.Y + frame.Height) return null;
        bool Inside(string id) => wraps.Contains(id);
        if (connections.Any(edge => From(edge) == To(edge) || (!Inside(From(edge)) && !Inside(To(edge))))) return null;
        var inward = connections.Where(edge => Inside(From(edge)) && Inside(To(edge))).ToList();
        var links = outer.Select(card => connections.Where(edge => From(edge) == card.Id || To(edge) == card.Id).ToList()).ToList();
        if (links.Any(edges => edges.Count == 0)) return null;
        var mixed = outer.Select((card, i) => links[i].Any(edge => From(edge) == card.Id) && links[i].Any(edge => To(edge) == card.Id)).ToList();
        if (mixed.Count(value => value) < 2) return null;
        var original = outer.Select(card => levels.IndexOf(card.Cy)).ToArray();
        var sides = new List<int[]>();
        // Keep both rows occupied. Only peers that both send and receive
        // may switch sides, so sources and terminals stay put.
        for (var mask = 1; mask < (1 << outer.Count) - 1; mask++)
        {
            var candidate = outer.Select((_, i) => (mask >> i) & 1).ToArray();
            if (candidate.Select((s, i) => mixed[i] || s == original[i]).All(fits => fits)) sides.Add(candidate);
        }
        string Endpoint(JsonObject edge) => Inside(From(edge)) ? From(edge) : To(edge);
        var returns = links.SelectMany(edges => edges.Select(Endpoint).Distinct().Count() < 3 ? []
            : edges.Where(edge => edges.All(other => other == edge || Endpoint(other) != Endpoint(edge)))).ToList();
        LanePlan? best = null;
        // Only the winning assignment is routed. Keep internal neighbors
        // adjacent, so their own link never has to cut through these intervals.
        foreach (var candidate in RowOrders(inner))
        {
            int At(string id) => candidate.FindIndex(card => card.Id == id);
            if (inward.Any(edge => Math.Abs(At(From(edge)) - At(To(edge))) != 1)) continue;
            var plan = RankLanes(candidate, links, Endpoint, sides, original, returns);
            if (plan is not null && (best is null || ArchitectureCompiler.BetterScore(plan.Score, best.Score))) best = plan;
        }
        if (best is null) return null;
        var (order, intervals, side, bypass, _) = best;
        var row = inner.ToList();
        Js.Sort(row, (a, b) => a.X - b.X);
        // A narrow peer centered over two neighbors must reach beyond the gap
        // by both port insets on each side, plus space for any return arrows.
        var room = intervals.Where(interval => interval.High == interval.Low + 1).Select(interval =>
        {
            var extra = links[interval.I].Count(edge => edge != bypass) - 2;
            return outer[interval.I].Width - 4 * portGutter - extra * RoutingGeometry.READABLE_PORT_GAP;
        });
        var gap = Math.Max(40, Js.MinOf([.. room, .. row.Skip(1).Select((card, i) => card.X - row[i].X - row[i].Width)]));
        var moved = boxes.Clone();
        var x = row[0].X;
        for (var i = 0; i < order.Count; i++)
        {
            var card = order[i];
            if (i > 0)
            {
                string[] pair = [card.Id, order[i - 1].Id];
                x += Js.MaxOf(inward.Where(edge => pair.Contains(From(edge)) && pair.Contains(To(edge))).Select(RoutingGeometry.HorizontalLabelClearance), gap);
            }
            moved.Set(card.Id, PlacementCandidates.Move(card, x, card.Y));
            x += card.Width;
        }
        double Center(int i) => moved.Get(order[i].Id)!.Cx;
        foreach (var (i, low, high) in intervals)
        {
            var card = outer[i];
            moved.Set(card.Id, PlacementCandidates.Move(card, (Center(low) + Center(high) - card.Width) / 2, levels[side[i]] - card.Height / 2));
        }
        if (bypass is null) return new(moved);
        var rail = side[links.FindIndex(edges => edges.Contains(bypass))] != 0 ? "bottom" : "top";
        return new(moved, new RouterOptions(SideFor: (edge, _) => edge == bypass ? rail : null));
    }
}
