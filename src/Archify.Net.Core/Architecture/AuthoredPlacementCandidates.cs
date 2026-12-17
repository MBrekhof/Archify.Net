using System.Text.Json.Nodes;
using static Archify.Net.RoutingGeometry;

namespace Archify.Net;

// automatic-placement-candidates.mjs at v3.3.5: the authored-side generators the route refinements try
// (overBudgetPerpendicularRoutes, perpendicularSideFoldCandidates, coordinatedFrameSwapCandidates,
// authoredFacePlacementCandidates).
public static partial class PlacementCandidates
{
    static bool LateralSide(string? side) => side is "left" or "right";
    static bool VerticalSide(string? side) => side is "top" or "bottom";

    public static List<SceneRoute> OverBudgetPerpendicularRoutes(IEnumerable<SceneRoute> routes) =>
        routes.Where(route =>
        {
            var (fromSide, toSide) = (route.Relation.Str("fromSide"), route.Relation.Str("toSide"));
            return ((LateralSide(fromSide) && VerticalSide(toSide)) || (VerticalSide(fromSide) && LateralSide(toSide)))
                && Geometry.NormalizeRoutePoints(route.Points).Count > 4;
        }).ToList();

    public static IEnumerable<JsMap<string, Box>> PerpendicularSideFoldCandidates(ArchScene scene, IReadOnlyList<SceneRoute> overBudget)
    {
        var boxes = scene.Boxes;
        var links = scene.Routes.Select(route => route.Relation).ToList();
        foreach (var route in overBudget)
        {
            var relation = route.Relation;
            var horizontalFrom = LateralSide(relation.Str("fromSide"));
            var horizontalEnd = boxes.Get(horizontalFrom ? relation.Str("from")! : relation.Str("to")!)!;
            var verticalEnd = boxes.Get(horizontalFrom ? relation.Str("to")! : relation.Str("from")!)!;
            var columnDirection = (horizontalFrom ? relation.Str("fromSide") : relation.Str("toSide")) == "right" ? 1 : -1;
            var rowDirection = (horizontalFrom ? relation.Str("toSide") : relation.Str("fromSide")) == "bottom" ? 1 : -1;
            // Trace the aligned spine back from the vertical port. Exclude lateral
            // links and stop when the predecessor cannot be identified uniquely.
            var spine = new List<Box> { verticalEnd };
            for (;;)
            {
                var next = spine[0];
                var predecessors = links.Where(link =>
                {
                    if (link.Str("to") != next.Id || LateralSide(link.Str("fromSide")) || LateralSide(link.Str("toSide"))) return false;
                    var box = boxes.Get(link.Str("from")!)!;
                    return rowDirection * (next.Cy - box.Cy) >= (box.Height + next.Height) / 2
                        && Math.Abs(next.Cx - box.Cx) <= Math.Min(box.Width, next.Width) / 4;
                }).ToList();
                if (predecessors.Count != 1) break;
                spine.Insert(0, boxes.Get(predecessors[0].Str("from")!)!);
            }
            // A return moves its old spine junction to the last slot. A side branch
            // keeps its junction and takes that slot itself.
            var returnIndex = spine.FindIndex(box => ReferenceEquals(box, horizontalEnd));
            var junctionIndex = returnIndex >= 0 ? returnIndex : spine.FindIndex(box =>
                links.Any(link => !ReferenceEquals(link, relation) && link.Str("from") == box.Id && link.Str("to") == horizontalEnd.Id));
            if (junctionIndex < 0 || junctionIndex == spine.Count - 1) continue;
            var fixedBoxes = spine.Take(junctionIndex + (returnIndex < 0 ? 1 : 0)).ToList();
            if (fixedBoxes.Count == 0) continue;
            var folded = spine.Skip(junctionIndex + 1).ToList();
            List<Box> ordered = [.. fixedBoxes, .. folded, horizontalEnd];
            var spineX = Js.MinOf(spine.Select(box => box.X));
            var fixedWidth = Js.MaxOf(fixedBoxes.Append(horizontalEnd).Select(box => box.Width));
            var foldWidth = Js.MaxOf(folded.Select(box => box.Width));
            var gap = Js.MinOf(spine.Skip(1).Select((box, index) =>
                Math.Abs(box.Cy - spine[index].Cy) - (box.Height + spine[index].Height) / 2));
            var crossLinks = links.Where(link =>
                folded.Any(box => box.Id == link.Str("from")) != folded.Any(box => box.Id == link.Str("to"))).ToList();
            var labelGap = Js.MaxOf(crossLinks.Select(HorizontalLabelClearance), 28);
            foreach (var rowGap in new[] { Math.Max(48, gap - READABLE_PORT_GAP), Math.Max(48, gap) }.Distinct())
            {
                foreach (var columnGap in new[] { labelGap, Math.Max(labelGap, Js.Round(gap / 2)) }.Distinct())
                {
                    var foldX = spineX + (columnDirection > 0 ? fixedWidth + columnGap : -foldWidth - columnGap);
                    var moved = boxes.Clone();
                    var row = rowDirection > 0 ? ordered[0].Y : ordered[0].Y + ordered[0].Height;
                    foreach (var box in ordered)
                    {
                        moved.Set(box.Id, Move(box, folded.Any(other => ReferenceEquals(other, box)) ? foldX : spineX,
                            rowDirection > 0 ? row : row - box.Height));
                        row += rowDirection * (box.Height + rowGap);
                    }
                    if (CardsHaveClearance(moved)) yield return moved;
                }
            }
        }
    }

    public static IEnumerable<JsMap<string, Box>> CoordinatedFrameSwapCandidates(JsMap<string, Box> boxes, IReadOnlyList<JsonObject> connections,
        IReadOnlyList<ArchBoundary> frames, IReadOnlyList<CrossingPair> crossingPairs)
    {
        if (crossingPairs.Count == 0) yield break;
        var crossed = new HashSet<JsonObject>(crossingPairs.SelectMany(pair => new[] { pair.Relation, pair.Other }));
        List<JsonObject> Outgoing(string? id) => connections.Where(link => link.Str("from") == id).ToList();
        bool SameFrames(string? a, string? b) => frames.All(frame => Wraps(frame, a) == Wraps(frame, b));
        static bool SameRow(Box a, Box b) => Math.Abs(a.Cy - b.Cy) <= Math.Min(a.Height, b.Height) / 4;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var frame in frames)
        {
            var members = frame.Wraps.Select(id => boxes.Get(id)).OfType<Box>().ToList();
            Js.Sort(members, (a, b) => a.Cx - b.Cx);
            foreach (var left in members)
            {
                var right = members.FirstOrDefault(box => box.Cx > left.Cx && SameRow(left, box));
                if (right is null || !SameFrames(left.Id, right.Id)) continue;
                List<JsonObject> links = [.. Outgoing(left.Id), .. Outgoing(right.Id)];
                var terminals = links.Select(link => link.Str("to")).Distinct()
                    .Where(id => !Wraps(frame, id) && Outgoing(id).Count == 0).ToList();
                for (var index = 0; index < terminals.Count; index++)
                {
                    var first = terminals[index];
                    foreach (var second in terminals.Skip(index + 1))
                    {
                        if (!SameFrames(first, second)) continue;
                        List<JsonObject> Feeds(string id) => Outgoing(id).Where(link => link.Str("to") == first || link.Str("to") == second).ToList();
                        bool FeedsBoth(List<JsonObject> edges) => edges.Any(link => link.Str("to") == first) && edges.Any(link => link.Str("to") == second);
                        var a = Feeds(left.Id);
                        var b = Feeds(right.Id);
                        if (a.Count == 0 || b.Count == 0 || (!FeedsBoth(a) && !FeedsBoth(b))) continue;
                        var fanOut = new JsSet<string>();
                        fanOut.Add(left.Id);
                        fanOut.Add(right.Id);
                        List<JsonObject> fanLinks = [.. a, .. b];
                        // A third source in the frame can complete the fan-out when one
                        // of the two adjacent sources only reaches one terminal.
                        var peers = members.Where(box => !fanOut.Has(box.Id) && FeedsBoth(Feeds(box.Id))).ToList();
                        if (!(FeedsBoth(a) && FeedsBoth(b)) && peers.Count == 0) continue;
                        foreach (var peer in peers)
                        {
                            fanOut.Add(peer.Id);
                            fanLinks.AddRange(Feeds(peer.Id));
                        }
                        if (!fanLinks.Any(crossed.Contains)) continue;
                        if (!connections.Any(link =>
                        {
                            var (from, to) = (link.Str("from"), link.Str("to"));
                            return ((from is not null && fanOut.Has(from)) || (to is not null && fanOut.Has(to)))
                                && ((link.Str("fromSide") == "bottom" && link.Str("toSide") == "bottom")
                                    || (from != to && SameRow(boxes.Get(from!)!, boxes.Get(to!)!)));
                        })) continue;
                        var pair = new List<string> { first!, second! };
                        Js.SortDefault(pair);
                        var key = string.Join("\u0000", [left.Id, right.Id, .. pair]);
                        if (!seen.Add(key)) continue;
                        // Swap the full terminal slots, including their rows when staggered.
                        var moved = boxes.Clone();
                        foreach (var (one, two) in new[] { (left, right), (boxes.Get(first!)!, boxes.Get(second!)!) })
                        {
                            moved.Set(one.Id, Move(one, two.X, two.Y));
                            moved.Set(two.Id, Move(two, one.X, one.Y));
                        }
                        yield return moved;
                    }
                }
            }
        }
    }

    public static IEnumerable<JsMap<string, Box>> AuthoredFacePlacementCandidates(ArchScene scene)
    {
        var (boxes, routes) = (scene.Boxes, scene.Routes);
        var degree = new JsMap<string, int>();
        foreach (var route in routes)
        {
            var (from, to) = (route.Relation.Str("from") ?? "undefined", route.Relation.Str("to") ?? "undefined");
            degree.Set(from, degree.Get(from) + 1);
            degree.Set(to, degree.Get(to) + 1);
        }
        foreach (var route in routes)
        {
            var relation = route.Relation;
            var (fromSide, toSide) = (relation.Str("fromSide"), relation.Str("toSide"));
            if (relation.Str("from") == relation.Str("to") || Geometry.NormalizeRoutePoints(route.Points).Count <= 4
                || !new[] { fromSide, toSide }.All(side => LateralSide(side) || VerticalSide(side))) continue;
            var fromBox = boxes.Get(relation.Str("from")!)!;
            var toBox = boxes.Get(relation.Str("to")!)!;
            var horizontalFrom = LateralSide(fromSide);
            if (horizontalFrom == LateralSide(toSide))
            {
                if (fromSide == toSide) continue;
                // If two opposing faces point away from the other box, move only an
                // unshared terminal onto the side its peer's port actually faces.
                var axis = horizontalFrom ? 0 : 1;
                var direction = fromSide is "right" or "bottom" ? 1 : -1;
                if ((Center(toBox, axis) - Center(fromBox, axis)) * direction >= 0) continue;
                var gap = horizontalFrom ? Math.Max(92, HorizontalLabelClearance(relation)) : 96;
                foreach (var (box, peer, sign) in new[] { (toBox, fromBox, direction), (fromBox, toBox, -direction) })
                {
                    if (degree.Get(box.Id) != 1) continue;
                    var position = sign > 0 ? Pos(peer, axis) + Size(peer, axis) + gap : Pos(peer, axis) - Size(box, axis) - gap;
                    var moved = boxes.With(box.Id, Move(box, horizontalFrom ? position : box.X, horizontalFrom ? box.Y : position));
                    if (CardsHaveClearance(moved)) yield return moved;
                }
            }
            else
            {
                var horizontal = horizontalFrom ? fromBox : toBox;
                var vertical = horizontalFrom ? toBox : fromBox;
                var verticalSign = (horizontalFrom ? toSide : fromSide) == "bottom" ? 1 : -1;
                var horizontalSign = (horizontalFrom ? fromSide : toSide) == "right" ? 1 : -1;
                // A one-corner route needs a clear line along both authored faces.
                var edgeY = verticalSign > 0 ? vertical.Y + vertical.Height : vertical.Y;
                var targetY = edgeY + verticalSign * 24 - horizontal.Height / 2;
                var y = verticalSign * (horizontal.Cy - edgeY) >= 24 ? horizontal.Y : targetY;
                var edgeX = horizontalSign > 0 ? vertical.X : vertical.X + vertical.Width;
                var labelGap = Math.Max(24, HorizontalLabelClearance(relation));
                double X(double gap) => horizontalSign > 0 ? edgeX - horizontal.Width - gap : edgeX + gap;
                foreach (var movedX in new[] { X(labelGap), X(24), horizontal.X }.Distinct())
                {
                    if (horizontalSign * (vertical.Cx - (movedX + horizontal.Width / 2)) <= 0
                        || (movedX == horizontal.X && y == horizontal.Y)) continue;
                    var moved = boxes.With(horizontal.Id, Move(horizontal, movedX, y));
                    if (CardsHaveClearance(moved)) yield return moved;
                }
            }
        }
    }
}
