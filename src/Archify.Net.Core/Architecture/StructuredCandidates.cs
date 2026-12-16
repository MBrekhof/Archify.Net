using System.Text.Json.Nodes;

namespace Archify.Net;

// structured-subtree-candidates.mjs dualHubBipartiteCandidates and frame-attachment-placement.mjs
// sharedFrameTargetPlacements at v3.3.5: proposals of refineStructuredPlacement.
public static partial class PlacementCandidates
{
    const double compactSpokeColumnGap = 112;
    const double interleavedColumnGap = 116;

    // Planar embedding for unframed cyclic graphs built around two hubs sharing
    // three spokes (K_{2,3}) with optional degree-1/2 satellites between spokes.
    internal static IEnumerable<StructuredProposal> DualHubBipartiteCandidates(ArchScene scene)
    {
        var boxes = scene.Boxes;
        if (scene.Titles.Boundaries.Count > 0 || boxes.Count < 5 || boxes.Count > 10) yield break;
        var ids = boxes.Keys.ToList();
        var adj = new JsMap<string, JsSet<string>>();
        var netOut = new JsMap<string, double>();
        foreach (var id in ids)
        {
            adj.Set(id, []);
            netOut.Set(id, 0);
        }
        foreach (var route in scene.Routes)
        {
            var (from, to) = (route.Relation.Str("from"), route.Relation.Str("to"));
            if (from is null || to is null || !adj.Has(from) || !adj.Has(to) || from == to) continue;
            adj.Get(from)!.Add(to);
            adj.Get(to)!.Add(from);
            netOut.Set(from, netOut.Get(from) + 1);
            netOut.Set(to, netOut.Get(to) - 1);
        }

        for (var i = 0; i < ids.Count; i += 1)
        {
            for (var j = i + 1; j < ids.Count; j += 1)
            {
                var a = ids[i];
                var b = ids[j];
                if (adj.Get(a)!.Has(b)) continue;
                var common = adj.Get(a)!.Where(id => id != b && adj.Get(b)!.Has(id)).ToList();
                if (common.Count != 3) continue;
                if (common.Any(u => common.Any(v => u != v && adj.Get(u)!.Has(v)))) continue;
                var others = ids.Where(id => id != a && id != b && !common.Contains(id)).ToList();
                if (others.Any(id =>
                {
                    var deg = adj.Get(id)!.Count;
                    return deg < 1 || deg > 2 || !adj.Get(id)!.All(common.Contains);
                })) continue;

                var sortedCommon = common.ToList();
                Js.Sort(sortedCommon, (u, v) => boxes.Get(u)!.Cy - boxes.Get(v)!.Cy);
                var perms = new[]
                {
                    new[] { sortedCommon[0], sortedCommon[1], sortedCommon[2] },
                    new[] { sortedCommon[0], sortedCommon[2], sortedCommon[1] },
                    new[] { sortedCommon[1], sortedCommon[0], sortedCommon[2] },
                    new[] { sortedCommon[1], sortedCommon[2], sortedCommon[0] },
                    new[] { sortedCommon[2], sortedCommon[0], sortedCommon[1] },
                    new[] { sortedCommon[2], sortedCommon[1], sortedCommon[0] },
                };
                var order = perms.FirstOrDefault(perm =>
                {
                    var (p0, p1, p2) = (perm[0], perm[1], perm[2]);
                    var pair01 = 0;
                    var pair12 = 0;
                    foreach (var sat in others)
                    {
                        var ns = adj.Get(sat)!;
                        if (ns.Count == 2)
                        {
                            if (ns.Has(p0) && ns.Has(p1)) pair01 += 1;
                            else if (ns.Has(p1) && ns.Has(p2)) pair12 += 1;
                            else return false;
                        }
                    }
                    return pair01 <= 1 && pair12 <= 1;
                });
                if (order is null) continue;

                var (s0, s1, s2) = (order[0], order[1], order[2]);
                var sat01 = others.Find(id => adj.Get(id)!.Count == 2 && adj.Get(id)!.Has(s0) && adj.Get(id)!.Has(s1));
                var sat12 = others.Find(id => adj.Get(id)!.Count == 2 && adj.Get(id)!.Has(s1) && adj.Get(id)!.Has(s2));
                var deg1 = others.Where(id => adj.Get(id)!.Count == 1).ToList();
                var (leftHub, rightHub) = netOut.Get(b) <= netOut.Get(a) ? (a, b) : (b, a);

                // Candidate 1: Compact 3-row spine with degree-2 satellites nestled in a sub-column.
                if ((!string.IsNullOrEmpty(sat01) || !string.IsNullOrEmpty(sat12)) && deg1.Count == 0)
                {
                    var leftBox = boxes.Get(leftHub)!;
                    var rightBox = boxes.Get(rightHub)!;
                    var spokeBoxes = new[] { s0, s1, s2 }.Select(id => boxes.Get(id)!).ToList();
                    var satBoxes = new[] { sat01, sat12 }.Where(id => !string.IsNullOrEmpty(id)).Select(id => boxes.Get(id!)!).ToList();
                    var spokeW = Js.MaxOf(spokeBoxes.Select(box => box.Width));
                    var satW = Js.MaxOf(satBoxes.Select(box => box.Width));
                    var maxSatH = Js.MaxOf(satBoxes.Select(box => box.Height));
                    var rowGap = Math.Max(76, maxSatH + 14);
                    const double col0X = 48;
                    var col1Center = col0X + leftBox.Width + compactSpokeColumnGap + spokeW / 2;
                    var col2Center = col1Center + spokeW / 2 + 96 + satW / 2;
                    var col3X = col2Center + satW / 2 + 96;

                    const double y0 = 48;
                    var y1 = y0 + spokeBoxes[0].Height + rowGap;
                    var y2 = y1 + spokeBoxes[1].Height + rowGap;
                    var moved = boxes.Clone();
                    moved.Set(s0, Move(spokeBoxes[0], col1Center - spokeBoxes[0].Width / 2, y0));
                    moved.Set(s1, Move(spokeBoxes[1], col1Center - spokeBoxes[1].Width / 2, y1));
                    moved.Set(s2, Move(spokeBoxes[2], col1Center - spokeBoxes[2].Width / 2, y2));
                    var c0 = moved.Get(s0)!.Cy;
                    var c1 = moved.Get(s1)!.Cy;
                    var c2 = moved.Get(s2)!.Cy;
                    moved.Set(leftHub, Move(leftBox, col0X, c1 - leftBox.Height / 2));
                    moved.Set(rightHub, Move(rightBox, col3X, c1 - rightBox.Height / 2));
                    if (!string.IsNullOrEmpty(sat01))
                    {
                        var sb = boxes.Get(sat01)!;
                        moved.Set(sat01, Move(sb, col2Center - sb.Width / 2, (c0 + c1) / 2 - sb.Height / 2));
                    }
                    if (!string.IsNullOrEmpty(sat12))
                    {
                        var sb = boxes.Get(sat12)!;
                        moved.Set(sat12, Move(sb, col2Center - sb.Width / 2, (c1 + c2) / 2 - sb.Height / 2));
                    }
                    yield return new(moved);
                }

                // Candidate 2: 3-column interleaved chain (leftHub | spokes + satellites | rightHub).
                {
                    var chain = new List<string>();
                    chain.AddRange(deg1.Where(id => adj.Get(id)!.Has(s0)));
                    chain.Add(s0);
                    if (!string.IsNullOrEmpty(sat01)) chain.Add(sat01);
                    chain.AddRange(deg1.Where(id => adj.Get(id)!.Has(s1)));
                    chain.Add(s1);
                    if (!string.IsNullOrEmpty(sat12)) chain.Add(sat12);
                    chain.Add(s2);
                    chain.AddRange(deg1.Where(id => adj.Get(id)!.Has(s2)));
                    var leftBox = boxes.Get(leftHub)!;
                    var rightBox = boxes.Get(rightHub)!;
                    var chainBoxes = chain.Select(id => boxes.Get(id)!).ToList();
                    var midW = Js.MaxOf(chainBoxes.Select(box => box.Width));
                    const double col0X = 48;
                    var midCenter = col0X + leftBox.Width + interleavedColumnGap + midW / 2;
                    var col2X = midCenter + midW / 2 + interleavedColumnGap;
                    var moved = boxes.Clone();
                    double cursorY = 48;
                    foreach (var box in chainBoxes)
                    {
                        moved.Set(box.Id, Move(box, midCenter - box.Width / 2, cursorY));
                        cursorY += box.Height + 54;
                    }
                    var midCy = (48 + cursorY - 54) / 2;
                    moved.Set(leftHub, Move(leftBox, col0X, midCy - leftBox.Height / 2));
                    moved.Set(rightHub, Move(rightBox, col2X, midCy - rightBox.Height / 2));
                    yield return new(moved);
                }
                yield break;
            }
        }
    }

    // A pair of frame members can reach a stack of common targets from opposite
    // sides. Split the targets across the frame so each stack needs fewer lanes.
    internal static IEnumerable<JsMap<string, Box>> SharedFrameTargetPlacements(ArchScene scene, IReadOnlyList<CrossingPair> crossings)
    {
        var boxes = scene.Boxes;
        var relations = scene.Routes.Select(route => route.Relation).ToList();
        var crossed = new JsSet<JsonObject>();
        foreach (var pair in crossings)
        {
            crossed.Add(pair.Relation);
            crossed.Add(pair.Other);
        }
        var framed = new JsSet<string>();
        foreach (var frame in scene.Titles.Boundaries)
            foreach (var id in frame.Wraps) framed.Add(id);
        foreach (var frame in scene.Titles.Boundaries)
        {
            var wraps = frame.Wraps.ToList();
            if (wraps.Count != 2) continue;
            var members = new JsSet<string>();
            foreach (var id in wraps) members.Add(id);
            bool Member(string? id) => id is not null && members.Has(id);
            var attachments = relations.Where(relation => Member(relation.Str("from")) || Member(relation.Str("to"))).ToList();
            var targetSet = new JsSet<string>();
            foreach (var relation in attachments)
                if (Member(relation.Str("from")) && !framed.Has(To(relation))) targetSet.Add(To(relation));
            var targets = targetSet.Where(id =>
            {
                var incoming = relations.Where(relation => relation.Str("from") == id || relation.Str("to") == id).ToList();
                return incoming.Count == 2 && incoming.All(relation => relation.Str("to") == id && Member(relation.Str("from")))
                    && incoming[0].Str("from") != incoming[1].Str("from");
            }).ToList();
            if (targets.Count < 2 || targets.Count > 6
                || !attachments.Any(edge => crossed.Has(edge) && targets.Contains(To(edge)))) continue;
            var entries = attachments.Where(edge => !targets.Contains(To(edge))).ToList();
            var entry = entries.Count > 0 ? entries[0] : null;
            if (entries.Count > 1 || (entry is not null && (!Member(entry.Str("to")) || framed.Has(From(entry))
                || relations.Any(edge => !ReferenceEquals(edge, entry) && (edge.Str("from") == entry.Str("from") || edge.Str("to") == entry.Str("from")))))) continue;
            var pairIds = entry is not null ? [To(entry), .. wraps.Where(id => id != entry.Str("to"))] : wraps;
            var first = boxes.Get(pairIds[0])!;
            var second = boxes.Get(pairIds[1])!;
            var sinks = targets.Select(id => boxes.Get(id)!).ToList();
            foreach (var vertical in new[] { false, true })
            {
                var span = vertical ? 1 : 0;
                var depth = 1 - span;
                var pad = frame.Source["pad"] is { } authoredPad ? authoredPad.D() : 30;
                var separation = (Size(first, span) + Size(second, span)) / 2 + Js.MaxOf(sinks.Select(box => Size(box, span))) + 16;
                var frameDepth = Math.Max(Size(first, depth), Size(second, depth)) / 2 + pad;
                foreach (var reverse in new[] { false, true })
                {
                    var moved = boxes.Clone();
                    void Place(Box box, double u, double v)
                    {
                        var cx = frame.X + frame.Width / 2 + (vertical ? v : u);
                        var cy = frame.Y + frame.Height / 2 + (vertical ? u : v);
                        moved.Set(box.Id, At(box, cx - box.Width / 2, cy - box.Height / 2, cx, cy));
                    }
                    Place(first, -separation / 2, 0);
                    Place(second, separation / 2, 0);
                    if (entry is not null)
                    {
                        var source = boxes.Get(From(entry))!;
                        var leadingInset = vertical ? Math.Max(pad, 24) : pad;
                        var externalGap = vertical ? 38 : Math.Max(62, RoutingGeometry.HorizontalLabelClearance(entry) - 30);
                        var gap = Math.Max(leadingInset + externalGap, vertical ? 68 : Math.Max(92, RoutingGeometry.HorizontalLabelClearance(entry)));
                        Place(source, -separation / 2 - (Size(first, span) + Size(source, span)) / 2 - gap, 0);
                    }
                    var ordered = reverse ? Enumerable.Reverse(sinks).ToList() : sinks;
                    var split = (int)Math.Ceiling(sinks.Count / 2.0);
                    foreach (var (stack, direction) in new[] { (ordered.Take(split).ToList(), -1), (ordered.Skip(split).ToList(), 1) })
                    {
                        var offset = frameDepth + 12;
                        foreach (var sink in stack)
                        {
                            Place(sink, 0, direction * (offset + Size(sink, depth) / 2));
                            offset += Size(sink, depth) + 36;
                        }
                    }
                    yield return moved;
                }
            }
        }
    }
}
