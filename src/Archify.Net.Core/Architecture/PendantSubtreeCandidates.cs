using System.Text;

namespace Archify.Net;

// structured-subtree-candidates.mjs at v3.3.5: pendantSubtreeCandidates (yields `{ boxes }`).
public static partial class PlacementCandidates
{
    const double subtreeBoundsTolerance = 0.0001;
    const double subtreeHorizontalSlack = 48.0001;
    const double upperPocketMinimumTop = 200;

    internal static IEnumerable<JsMap<string, Box>> PendantSubtreeCandidates(ArchScene scene)
    {
        var (boxes, routes) = (scene.Boxes, scene.Routes);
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
