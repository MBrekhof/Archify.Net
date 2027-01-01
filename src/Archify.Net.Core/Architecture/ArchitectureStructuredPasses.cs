using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-placement.mjs at v3.5.0: the structured passes refineStructuredPlacement and harmonizeColumnWidths.
public sealed partial class ArchitectureCompiler
{
    Placed RefineStructuredPlacement(Placed finished)
    {
        const int structuredAttemptLimit = 8;
        const double uncrossedLimit = 0.9;
        var initial = finished.Next;
        if (!inferredStructure || automaticComposition is null || components.Count > 16 || planningOrder.Count > 24) return finished;
        var baseline = MeasureCandidateScene(initial);
        var proposals = PlacementCandidates.SpineFanOutCandidates(initial).ToList();
        if (baseline.Crossings.Count == 0 && proposals.Count == 0) return finished;
        var checkLabels = CandidateLabelCheck(initial);
        // Nested lanes may need the renderer's ordinary straight-shaft label
        // placement. The corners, arrowheads and other lanes still stay clear.
        var checkNestedLabels = CandidateLabelCheck(initial, scene => DrawnLabelProblems(scene, allowOwnShaftMask: true));
        var orderedLinks = columnGroups.SelectMany(group => group.Links).ToList();
        double[] ScoreFor(SceneMeasures measures, JsMap<string, Box> boxes) =>
        [
            measures.Crossings.Count,
            orderedLinks.Count(link =>
            {
                var from = boxes.Get(link.Str("from") ?? "undefined")!;
                return from.X + from.Width > boxes.Get(link.Str("to") ?? "undefined")!.X;
            }),
            measures.Imbalance.Score, measures.Area, measures.Bends, measures.Spans.Length,
        ];
        var best = finished;
        var score = ScoreFor(baseline, initial.Boxes);
        if (baseline.Crossings.Count > 0) proposals.AddRange(PlacementCandidates.SharedFrameTargetPlacements(initial, baseline.Crossings).Select(boxes => new StructuredProposal(boxes))
            .Concat(PlacementCandidates.SpineShortcutCandidates(initial, baseline.Crossings))
            .Concat(columnGroups.SelectMany(group => PlacementCandidates.DirectedColumnCandidates(initial.Boxes, inferredBoxes!, group)))
            .Concat(columnGroups.Count > 0 ? [] : PlacementCandidates.DualHubBipartiteCandidates(initial)));
        foreach (var (moved, sideFor, portOrderFor) in proposals)
        {
            if (routedStructuredCandidates >= structuredAttemptLimit) break;
            if (!PreservesDirectedColumns(moved) || !PlacementCandidates.CardsHaveClearance(moved)) continue;
            var boxes = ReferenceEquals(moved, initial.Boxes) ? moved : RefitBoxesToMargin(moved, BoundsFor(moved).Select(frame => (Rect)frame));
            routedStructuredCandidates += 1;
            var proposal = EvaluateCandidateScene(boxes, portOrderFor is not null ? checkNestedLabels : checkLabels,
                routingOptions: new RouterOptions(SeparateRuns: true, SideFor: sideFor, PortOrderFor: portOrderFor),
                checkDesktopFloor: true, checkEnclosures: true, earlyReject: true);
            if (proposal is null) continue;
            // Replacing an uncrossed layout must save at least 10% in both measures.
            if (baseline.Crossings.Count == 0 && (proposal.Crossings.Count > 0 || proposal.Bends > baseline.Bends
                || proposal.Spans.Length > baseline.Spans.Length * uncrossedLimit
                || proposal.Area > baseline.Area * uncrossedLimit)) continue;
            var nextScore = ScoreFor(proposal.Measures, proposal.Next.Boxes);
            if (ExceedsRouteBudget(baseline.Budget, proposal.Budget)
                || !BetterScore(nextScore, score) || !proposal.IsValid()) continue;
            best = proposal;
            score = nextScore;
        }
        return best;
    }

    sealed class WidthColumn(double cx, string id)
    {
        public double Cx = cx;
        public List<string> Ids { get; } = [id];
    }

    Placed HarmonizeColumnWidths(Placed finished)
    {
        const double maxColumnWidth = 256;
        const double minColumnWidth = 128;
        var initial = finished.Next;
        if (automaticComposition is null || !whollyInferred || components.Count < 2 || components.Count > 24
            || planningOrder.Any(conn => conn.ContainsKey("fromSide") || conn.ContainsKey("toSide"))) return finished;
        var authoredSizedIds = new JsSet<string>();
        foreach (var node in arch["components"].AsArrayOrEmpty())
            if ((node as JsonObject)?["size"].Truthy() == true) authoredSizedIds.Add(node.Str("id") ?? "undefined");
        double ComfortableWidthFor(Box box)
        {
            if (authoredSizedIds.Has(box.Id)) return box.Width;
            var sublabelFont = ScalableComponentText(box.Source.Str("sublabel") ?? "")
                ? ComponentTextFit.SublabelScalable : ComponentTextFit.SublabelPreferred;
            return Math.Min(maxColumnWidth, Math.Ceiling(Math.Max(Math.Max(
                minColumnWidth, box.Width), TextFit.MinimumNodeTextWidth(box.Source.Str("sublabel"), sublabelFont) + 18) / 8) * 8);
        }
        var sorted = initial.Boxes.Values.ToList();
        Js.Sort(sorted, (a, b) => Js.Or(a.Cx - b.Cx, a.Y - b.Y));
        var columns = new List<WidthColumn>();
        foreach (var box in sorted)
        {
            var column = columns.Count > 0 ? columns[^1] : null;
            if (column is not null && Math.Abs(box.Cx - column.Cx) <= 6)
            {
                column.Ids.Add(box.Id);
                double sum = 0;
                foreach (var id in column.Ids) sum += initial.Boxes.Get(id)!.Cx;
                column.Cx = sum / column.Ids.Count;
            }
            else
            {
                columns.Add(new WidthColumn(box.Cx, box.Id));
            }
        }
        var eligibleColumns = columns.Where(column => column.Ids.Count >= 2
            || column.Ids.Any(id => ComfortableWidthFor(initial.Boxes.Get(id)!) > initial.Boxes.Get(id)!.Width)).ToList();
        if (eligibleColumns.Count == 0) return finished;

        var frames = initial.Titles.Boundaries;
        List<Box> WidenColumn(JsMap<string, Box> baseBoxes, List<string> ids, double? targetColWidth = null)
        {
            var colSet = new JsSet<string>();
            foreach (var id in ids) colSet.Add(id);
            var group = ids.Select(id => baseBoxes.Get(id)!).ToList();
            var others = baseBoxes.Values.Where(box => !colSet.Has(box.Id)).ToList();
            var maxColWidth = targetColWidth ?? Js.MaxOf(group.Select(ComfortableWidthFor));
            var updates = new List<Box>();
            var peerNudges = new JsMap<string, Box>();
            foreach (var box in group)
            {
                if (authoredSizedIds.Has(box.Id) || box.Width >= maxColWidth) continue;
                var desired = Math.Min(maxColWidth, ComfortableWidthFor(box) + 64);
                var limit = Math.Min(desired, 2 * (box.Cx - Layout.Margin));
                foreach (var other in others)
                {
                    if (other.Y + other.Height + 12 <= box.Y || box.Y + box.Height + 12 <= other.Y) continue;
                    var currentOther = peerNudges.Get(other.Id) ?? other;
                    var available = 2 * (Math.Abs(currentOther.Cx - box.Cx) - currentOther.Width / 2 - 28);
                    if (ids.Count >= 2 && available < desired && desired - available <= 40)
                    {
                        var dir = currentOther.Cx < box.Cx ? -1 : 1;
                        var shift = Math.Ceiling((desired - available) / 2);
                        var nx = currentOther.X + dir * shift;
                        var nudged = PlacementCandidates.At(currentOther, nx, currentOther.Y, nx + currentOther.Width / 2, currentOther.Cy);
                        if (nx >= Layout.Margin
                            && !baseBoxes.Values.Any(peer => peer.Id != other.Id && !colSet.Has(peer.Id) && Geometry.RectsOverlap(peer, nudged, 28))
                            && !frames.Any(frame => !frame.Wraps.Contains(other.Id) && Geometry.RectsOverlap(frame, nudged, 12)))
                        {
                            peerNudges.Set(other.Id, nudged);
                            available = desired;
                        }
                    }
                    limit = Math.Min(limit, available);
                }
                foreach (var frame in frames)
                {
                    if (frame.Wraps.Contains(box.Id)) continue;
                    if (frame.Y + frame.Height + 12 <= box.Y || box.Y + box.Height + 12 <= frame.Y) continue;
                    if (box.Cx <= frame.X) limit = Math.Min(limit, 2 * (frame.X - box.Cx - 12));
                    else if (box.Cx >= frame.X + frame.Width) limit = Math.Min(limit, 2 * (box.Cx - frame.X - frame.Width - 12));
                }
                var width = Math.Floor(limit / 8) * 8;
                // `{ ...box, x: box.cx - width / 2, width }`: the centre stays.
                if (width > box.Width) updates.Add(new Box
                {
                    Id = box.Id, X = box.Cx - width / 2, Y = box.Y, Width = width, Height = box.Height, Cx = box.Cx, Cy = box.Cy,
                    Source = box.Source, Brand = box.Brand, Relation = box.Relation, ChannelRows = box.ChannelRows,
                });
            }
            return updates.Count > 0 ? [.. updates, .. peerNudges.Values] : [];
        }

        // `currentFinished.crossings ? currentFinished : measureCandidateScene(cur)`: an accepted proposal carries its measures.
        CandidateEvaluation? TryMoved(Placed currentFinished, SceneMeasures? measures, JsMap<string, Box> moved)
        {
            var cur = currentFinished.Next;
            var @base = measures ?? MeasureCandidateScene(cur);
            var oldCorridors = CorridorMeasures(cur);
            var oldDebt = SpacingDebt(cur);
            var oldLabels = new JsMap<JsonObject, LabelRect>();
            foreach (var label in cur.Labels) oldLabels.Set(label.Relation, label);
            var labelSlots = new JsSet<JsonObject>();
            foreach (var route in cur.Routes)
                if (PlacementCandidates.LabelBesideStraightShaft(route, oldLabels.Get(route.Relation))) labelSlots.Add(route.Relation);
            // Growing cards around their centers consumes both neighboring label
            // slots. Re-measure the facing gaps before rerouting the wider columns.
            if (inferredStructure && cur.Labels.Count > 0
                && PlacementCandidates.FacingLabelSpacingCandidate(cur with
                {
                    Boxes = moved, Routes = cur.Routes.Where(route => route.Points.Count == 2).ToList(),
                    Titles = new(BoundsFor(moved), null),
                }, true) is { } spacing) moved = spacing.Moved;
            var bounds = BoundsFor(moved);
            if (FrameEnclosures(moved, bounds).Count > 0) return null;
            var proposal = EvaluateCandidateScene(moved, CandidateLabelCheck(cur), bounds: bounds,
                routingOptions: new RouterOptions(SeparateRuns: true), checkDesktopFloor: true, checkEnclosures: true, earlyReject: true);
            if (proposal is null) return null;
            var next = proposal.Next;
            var corridors = CorridorMeasures(next);
            var newLabels = new JsMap<JsonObject, LabelRect>();
            foreach (var label in next.Labels) newLabels.Set(label.Relation, label);
            if (proposal.Crossings.Count > @base.Crossings.Count || AddsCrossings(@base.Crossings, proposal.Crossings)
                || proposal.Bends > @base.Bends || proposal.Avoidable > @base.Avoidable
                || ExceedsRouteBudget(@base.Budget, proposal.Budget)
                || SpacingDebt(next).PortDebt > oldDebt.PortDebt + portDebtTolerance
                || corridors.Border > oldCorridors.Border + borderDebtTolerance
                || next.Routes.Select((route, index) => (route, index)).Any(entry =>
                    (cur.Routes[entry.index].Points.Count == 2 && entry.route.Points.Count > 2)
                    || (labelSlots.Has(entry.route.Relation)
                        && !PlacementCandidates.LabelBesideStraightShaft(entry.route, newLabels.Get(entry.route.Relation))))
                || !proposal.IsValid()) return null;
            return proposal;
        }

        var draft = initial.Boxes.Clone();
        var changedCount = 0;
        foreach (var column in eligibleColumns)
        {
            var updates = WidenColumn(draft, column.Ids);
            if (updates.Count == 0) continue;
            changedCount += 1;
            foreach (var box in updates) draft.Set(box.Id, box);
        }
        if (changedCount == 0) return finished;
        if (changedCount > 1)
        {
            var combined = TryMoved(finished, null, draft);
            if (combined is not null) return combined;
        }
        var current = finished;
        SceneMeasures? currentMeasures = null;
        foreach (var column in eligibleColumns)
        {
            var tierSet = new JsSet<double>();
            foreach (var id in column.Ids)
            {
                var box = current.Next.Boxes.Get(id)!;
                tierSet.Add(ComfortableWidthFor(box));
                tierSet.Add(box.Width);
            }
            var tiers = tierSet.ToList();
            Js.Sort(tiers, (a, b) => b - a);
            foreach (var tier in tiers)
            {
                var updates = WidenColumn(current.Next.Boxes, column.Ids, tier);
                if (updates.Count == 0) continue;
                var moved = current.Next.Boxes.Clone();
                foreach (var box in updates) moved.Set(box.Id, box);
                var accepted = TryMoved(current, currentMeasures, moved);
                if (accepted is not null)
                {
                    current = accepted;
                    currentMeasures = accepted.Measures;
                    break;
                }
            }
        }
        return current;
    }
}
