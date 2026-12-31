using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-placement.mjs at v3.5.0: the passes that place whole frames (orderedFramePlacement, tryFrameOrder,
// fitFrameBands, recoverWideFrames) and the caption passes (improveCaptions, spaceCaptions, attachCaptions, compactionLabels).
public sealed partial class ArchitectureCompiler
{
    const double minimumLabelGap = 8;

    // Provable lower bound on the final [width, height] and area of a candidate
    // placement before routing/title expansion:
    // - resolveBoundaryTitles only widens frames symmetrically and never lowers
    //   a frame's bottom edge; extra route/label rects only raise maxX and maxY.
    // - autoViewBoxFor's width is monotonically non-decreasing in maxX.
    // - autoViewBoxFor's height adds legendFootprint.extraHeight >= 0, which can
    //   shrink if wider routes allow the legend to wrap onto fewer rows; using
    //   extraHeight = 0 guarantees minHeight <= finalViewBox[1] unconditionally.
    // Upstream's arm for an authored viewBox is left out: every caller needs an automatic composition, which has none.
    (double Width, double Height, double Area) MinimumFinalViewBox(JsMap<string, Box> boxes, List<ArchBoundary> rawBounds)
    {
        var width = AutoViewBoxFor(boxes, FrameRects(rawBounds), [])[0];
        double maxY = 0;
        foreach (var rect in boxes.Values.Select(box => (Rect)box).Concat(FrameRects(rawBounds)))
            if (Geometry.IsFinitePoint(rect.X, rect.Y, rect.Width, rect.Height)) maxY = Math.Max(maxY, rect.Y + rect.Height);
        var height = Math.Ceiling(maxY + Layout.Margin + Layout.LegendH);
        return (width, height, width * height);
    }

    // `new Map(sizedComponents.map(([component, size]) => [component.id, measureComponent(component, size, positions)]))`.
    JsMap<string, Box> MeasuredAt(JsMap<string, Pt> positions)
    {
        var boxes = new JsMap<string, Box>();
        foreach (var (component, width, height) in sizedComponents)
            boxes.Set(component.Str("id") ?? "undefined", MeasureComponent(component, width, height, positions));
        return boxes;
    }

    // Compare a coordinated frame order with the original projected layout
    // before spending the local move allowance on one endpoint at a time.
    ArchScene? OrderedFramePlacement(ArchScene initial, List<CrossingPair> pairs)
    {
        if (!inferredStructure || components.Count > 20 || planningOrder.Count > 28 || pairs.Count < 2) return null;
        // A single entry into an otherwise independent group gives its members
        // no competing external peers to order against.
        if (!initial.Titles.Boundaries.Any(frame => planningOrder
            .Select(conn => (From: conn.Str("from")!, To: conn.Str("to")!))
            .Where(link => frame.Wraps.Contains(link.From) != frame.Wraps.Contains(link.To))
            .Select(link => frame.Wraps.Contains(link.From) ? link.From : link.To).Distinct().Skip(1).Any())) return null;
        return TryFrameOrder(initial, pairs, new(MeasuredAt(AutomaticPlacement.AutomaticComponentPositions(placementInput!, orderFrames: true))));
    }

    // A path may miss every component but still run through a group it
    // never visits. Ignore contacts within the rounded border of the frame.
    static bool CrossesUnrelatedFrame(ArchScene scene) => scene.Routes.Any(route => scene.Titles.Boundaries.Any(frame =>
        !frame.Wraps.Contains(route.Relation.Str("from")!) && !frame.Wraps.Contains(route.Relation.Str("to")!)
        && Geometry.PolylineSegments(route.Points).Any(segment =>
            Geometry.SegmentIntersectsRect(segment, frame, -ConnectorStyle.CornerRadius))));

    (JsMap<string, Box> Boxes, List<ArchBoundary> Bounds)? FrameLayout(JsMap<string, Box> moved, double maxArea)
    {
        var raw = BoundsFor(moved);
        if (FrameConflicts(moved, raw) || !PlacementCandidates.CardsHaveClearance(moved)) return null;
        var boxes = RefitBoxesToMargin(moved, FrameRects(raw));
        var bounds = BoundsFor(boxes);
        return MinimumFinalViewBox(boxes, bounds).Area > maxArea ? null : (boxes, bounds);
    }

    ArchScene AdoptFrameLayout(JsMap<string, Box> boxes, List<ArchBoundary> bounds, CandidateEvaluation proposal)
    {
        router = proposal.Candidate;
        rawBoundaries = bounds;
        foreach (var (id, box) in boxes.Entries) components.Set(id, box);
        return proposal.Next;
    }

    ArchScene? TryFrameOrder(ArchScene initial, List<CrossingPair> pairs, FramePlan plan)
    {
        if (plan.Moved.Entries.All(entry => Math.Abs(entry.Value.X - components.Get(entry.Key)!.X) < 1
            && Math.Abs(entry.Value.Y - components.Get(entry.Key)!.Y) < 1)) return null;
        if (FrameLayout(plan.Moved, initial.ViewBox[0] * initial.ViewBox[1]) is not { } frame) return null;
        var baseline = MeasureCandidateScene(initial, pairs);
        var checkLabels = CandidateLabelCheck(FinishAutomaticLabels(initial),
            placed => DrawnLabelProblems(placed, allowOwnShaftMask: true, checkTitleStrokes: true));
        // A rejected frame order must not displace a local repair at the end
        // of the ordinary routing allowance.
        routedFrameLaneCandidates += 1;
        var proposal = EvaluateCandidateScene(frame.Boxes, checkLabels, frame.Bounds, plan.RoutingOptions, checkEnclosures: true,
            earlyReject: true, checkDesktopFloor: true, tryIncidentRepairs: true);
        if (proposal is null || proposal.Crossings.Count > 0 || proposal.Bends > baseline.Bends
            || (plan.AvoidTransit && CrossesUnrelatedFrame(proposal.Next))
            || proposal.Spans.Length > baseline.Spans.Length * 0.95 || proposal.Area > baseline.Area
            || ExceedsRouteBudget(baseline.Budget, proposal.Budget) || !proposal.IsValid()) return null;
        return AdoptFrameLayout(frame.Boxes, frame.Bounds, proposal);
    }

    // Use the same frame and card clearances as the two-frame order pass.
    // Explore a few complete routings without consuming local repair slots.
    ArchScene? FitFrameBands(ArchScene initial, List<CrossingPair> pairs, bool fitWidth = false)
    {
        if (rawBoundaries.Count == 0 || components.Count > 20 || planningOrder.Count > 28
            || (!fitWidth && pairs.Count < 4 && initial.ViewBox[1] <= 880)) return null;
        var baseline = MeasureCandidateScene(initial, pairs);
        bool CheckLabels(ArchScene next) =>
            DrawnLabelProblems(next, allowOwnShaftMask: true, checkDrawnOwnership: true, checkTitleStrokes: true).Count == 0;
        (CandidateEvaluation Proposal, double[] Score, JsMap<string, Box> Boxes, List<ArchBoundary> Bounds)? best = null;
        var attempts = 0;
        IEnumerable<FramePlan> Plans()
        {
            if (fitWidth)
            {
                foreach (var plan in CompressFrames.AlignFrameRows(initial, planningOrder, MinimumArchitectureSourceTextPx(initial))) yield return plan;
                yield break;
            }
            foreach (var plan in BandedFrames.FrameBandPlacements(initial, planningOrder)) yield return plan;
            if (qualityProfile != "showcase" || pairs.Count < 4) yield break;
            var retried = false;
            foreach (var plan in CompressFrames.StackFrames(initial, planningOrder,
                placementInput!["components"]!.AsArray().Select(component => component.Str("id")!)))
            {
                var previous = best?.Proposal;
                yield return plan;
                // A return path may detour around an already straight request.
                // Try separating the pair only on a validated layout, and keep
                // the original candidate if moving the ports hurts another route.
                if (!retried && !ReferenceEquals(best?.Proposal, previous) && best!.Value.Proposal.Next.Routes.Any(route =>
                    route.Points.Count > 2 && planningOrder.Any(c => RoutingGeometry.ReciprocalPair(c, route.Relation))))
                {
                    retried = true;
                    yield return plan with { RoutingOptions = new RouterOptions(SeparateRuns: true) };
                }
            }
        }
        foreach (var plan in Plans())
        {
            if (FrameLayout(plan.Moved, baseline.Area * (plan.Fold || plan.Sides ? 1.25 : 1)) is not { } frame) continue;
            if (++attempts > 6) break;
            routedFrameLaneCandidates++;
            var proposal = EvaluateCandidateScene(frame.Boxes, CheckLabels, frame.Bounds, plan.RoutingOptions, checkEnclosures: true,
                checkRoundedComponents: true, earlyReject: true, checkDesktopFloor: true, tryIncidentRepairs: true, countAllCrossings: true);
            if (proposal is null) continue;
            var count = proposal.Crossings.Sum(pair => pair.Count!.Value);
            if (fitWidth)
            {
                // A readable layout can spend a few extra corners, but should
                // never add crossings or sprawl onto a larger canvas.
                if (count > pairs.Count || proposal.Bends > baseline.Bends + 4
                    || proposal.Spans.Length > baseline.Spans.Length * 1.2 || proposal.Area > baseline.Area) continue;
            }
            else if (!BandedFrames.ImprovesFrameBands(proposal, baseline, count, plan, initial.ViewBox[1])) continue;
            double[] score = [count, CrossesUnrelatedFrame(proposal.Next) ? 1 : 0, proposal.Budget.MaxBends,
                proposal.Bends, -proposal.Next.Routes.Count(route => route.Points.Count == 2), proposal.Spans.Length];
            if (best is { } leader && !BetterScore(score, leader.Score)) continue;
            if (!CheckLabels(proposal.Next)) FinishFrameTitles(proposal.Next);
            if (!proposal.IsValid()) continue;
            best = (proposal, score, frame.Boxes, frame.Bounds);
            if (count == 0 && !plan.Fold && !fitWidth) break;
        }
        if (best is not { } chosen) return null;
        if (!fitWidth) placementSettled = true;
        return AdoptFrameLayout(chosen.Boxes, chosen.Bounds, chosen.Proposal);
    }

    Placed? RecoverWideFrames(ArchScene scene)
    {
        if (qualityProfile != "showcase" || !inferredStructure || automaticComposition is null
            || rawBoundaries.Count == 0 || MeetsDesktopTextFloor(scene)) return null;
        return FitFrameBands(scene, PlacementCandidates.MeasuredCrossingPairs(scene.Routes), true) is { } next ? new(next, router) : null;
    }

    // The frame placements chooseAutomaticPlacement tries before any local move.
    ArchScene? PlaceWholeFrames(ArchScene initial, List<CrossingPair> crossings, bool small)
    {
        if (inferredStructure && FitFrameBands(initial, crossings) is { } fitted) return fitted;
        if (inferredStructure && rawBoundaries.Count == 2)
        {
            var lanes = FrameAttachmentLanes.SharedHubPlacement(initial, planningOrder);
            if (lanes is not null && TryFrameOrder(initial, crossings, lanes) is { } ordered) return ordered;
            // With branches on both sides, the middle row can exceed the area
            // budget or place a label between two parallel runs. Try a tighter
            // row before sending either branch around the entire frame.
            if (lanes?.Paired == true && FrameAttachmentLanes.SharedHubPlacement(initial, planningOrder, compact: true) is { } compact
                && TryFrameOrder(initial, crossings, compact) is { } tighter) return tighter;
        }
        if (inferredStructure && crossings.Count > 0 && planningOrder.Count <= 24)
        {
            IEnumerable<FramePlan> placements = rawBoundaries.Count == 1
                ? FrameAttachmentLanes.AttachmentLanes(initial, planningOrder) is { } single ? [single] : []
                : crossings.Count >= 2 ? FrameAttachmentLanes.FrameReturnPlacements(initial, planningOrder) : [];
            foreach (var lanes in placements)
                if (TryFrameOrder(initial, crossings, lanes) is { } ordered) return ordered;
        }
        if (rawBoundaries.Count > 1)
        {
            if (OrderedFramePlacement(initial, crossings) is { } ordered) return ordered;
            if (small && inferredStructure && rawBoundaries.Count <= 3
                && (crossings.Count > 0 || initial.Routes.Any(route => route.Points.Count > 3))
                && FrameSpine.FrameSpinePlacement(initial, planningOrder) is { } axis
                && TryFrameOrder(initial, crossings, axis) is { } packed) return packed;
        }
        return null;
    }

    // Judge the same branches before and after centering the ranks. A local
    // fork can be nested in several frames or have multiple links to one peer.
    static Func<JsMap<string, Box>, double> FramedFanOffset(ArchScene scene)
    {
        var fans = new JsMap<string, JsSet<string>>();
        foreach (var frame in scene.Titles.Boundaries)
        {
            foreach (var route in scene.Routes)
            {
                var (from, to) = (route.Relation.Str("from")!, route.Relation.Str("to")!);
                if (from == to || !frame.Wraps.Contains(from) || !frame.Wraps.Contains(to)) continue;
                if (!fans.Has(from)) fans.Set(from, []);
                fans.Get(from)!.Add(to);
            }
        }
        var branches = fans.Entries.Where(fan => fan.Value.Count > 1
            && fan.Value.Select(id => scene.Boxes.Get(id)!.Cx).Distinct().Count() == 1).ToList();
        return placement => branches.Aggregate(0.0, (sum, fan) =>
        {
            var centers = fan.Value.Select(id => placement.Get(id)!.Cy).ToList();
            return sum + Math.Abs(placement.Get(fan.Key)!.Cy - (Js.MinOf(centers) + Js.MaxOf(centers)) / 2);
        });
    }

    // A caption centered on an elbow can appear to belong to a neighboring
    // route. Try the middle of a complete horizontal run and then either side
    // of the midpoint, keeping the plate clear of both turns.
    static List<Pt> HorizontalCaptionPositions(List<ShaftSlot> slots, LabelRect label)
    {
        var half = label.Height / 2;
        var baseline = label.Ly!.Value - label.Y - half;
        var offset = half + 4;
        var positions = new List<Pt>();
        foreach (var slot in slots.Where(slot => slot.Axis == 0))
        {
            var y = slot.Start.Y + baseline;
            foreach (var fraction in new[] { 0.5, 1.0 / 3, 2.0 / 3 })
            {
                var x = slot.Low + (slot.High - slot.Low) * fraction;
                if (Math.Min(x - slot.Low, slot.High - x) < label.Width / 2 + minimumLabelGap) continue;
                positions.Add(new(x, y - offset));
                positions.Add(new(x, y + offset));
            }
        }
        return positions;
    }

    ArchScene ImproveCaptions(ArchScene current, List<Box> boxes, List<BorderSegment> borders)
    {
        var improved = SpaceCaptions(current, boxes, borders);
        return !ReferenceEquals(improved, current) && CandidateLabelCheck(current)(improved) ? improved : current;
    }

    // Keep a caption beside its straight shaft when looking for a roomier
    // slot. Once ports settle, include the actual frame rims in the check.
    ArchScene SpaceCaptions(ArchScene scene, List<Box> cards, List<BorderSegment> borders, JsMap<JsonObject, List<ShaftSlot>>? overhangs = null)
    {
        bool Clear(LabelRect rect) => !cards.Any(card => Geometry.RectsOverlap(rect, card, 10))
            && !borders.Any(border => (Geometry.SegmentRectClearanceWithin(new(border.Start, border.End), rect, minimumLabelGap) ?? 0) < minimumLabelGap);
        bool CanMove(LabelRect label) => overhangs?.Has(label.Relation) == true || !Clear(label);
        if (!scene.Labels.Any(CanMove)) return scene;
        var routes = new JsMap<JsonObject, SceneRoute>();
        foreach (var route in scene.Routes) routes.Set(route.Relation, route);
        return FinishAutomaticLabels(scene, true, CanMove, enforceSlot: true, sideOnly: true,
            preferredPositions: overhangs is null ? null : label => HorizontalCaptionPositions(overhangs.Get(label.Relation) ?? [], label),
            requiresSlot: label =>
            {
                if (overhangs?.Get(label.Relation) is { } slots) return Clear(label) && slots.Any(slot => LabelFitsShaft(label, slot));
                var route = routes.Get(label.Relation)!;
                return Clear(label) && (route.Points.Count != 2 || PlacementCandidates.LabelBesideStraightShaft(route, label));
            });
    }

    // Attach overhanging captions only after selecting the route plan. Shifting
    // one across a bend in a trial can displace a crossing-free placement.
    Placed AttachCaptions(Placed finished)
    {
        var (scene, candidate) = finished;
        if (scene.Labels.Count == 0) return finished;
        var labels = new JsMap<JsonObject, LabelRect>();
        foreach (var label in scene.Labels) labels.Set(label.Relation, label);
        var overhangs = new JsMap<JsonObject, List<ShaftSlot>>();
        foreach (var route in scene.Routes)
        {
            if (labels.Get(route.Relation) is not { } label || route.Points.Count <= 2) continue;
            var slots = LabelShaftSlots(route.Points, label);
            if (slots.Count > 0 && !slots.Any(slot => LabelFitsShaft(label, slot))) overhangs.Set(route.Relation, slots);
        }
        var borders = ForRouting(scene.Titles.Boundaries).SelectMany(frame => Geometry.FrameBorderSegments(frame)).ToList();
        var next = SpaceCaptions(scene, scene.Boxes.Values.ToList(), borders, overhangs);
        return !ReferenceEquals(next, scene) && CandidateLabelCheck(scene)(next) && ValidatesCandidateScene(next, RouteSource.Of(candidate))
            ? new(next, candidate) : finished;
    }

    // A frame divides the gap between cards into separate caption slots.
    // Compact only if the labels crossing its rim can still fit on one side.
    (Func<ArchScene, bool> CheckLabels, Func<ArchScene, ArchScene?>? RepairLabels) CompactionLabels(ArchScene scene,
        Func<ArchScene, JsMap<string, double>>? measure = null)
    {
        var checkLabels = CandidateLabelCheck(scene, measure);
        if (!inferredStructure || scene.Titles.Boundaries.Count == 0) return (checkLabels, null);
        static bool Clear(LabelRect label, List<Box> cards) => !cards.Any(card => Geometry.RectsOverlap(label, card, minimumLabelGap));
        var cards = scene.Boxes.Values.ToList();
        var preserve = scene.Labels.Where(label => Clear(label, cards) && scene.Titles.Boundaries.Any(frame =>
            frame.Wraps.Contains(label.Relation.Str("from")!) != frame.Wraps.Contains(label.Relation.Str("to")!)))
            .Select(label => label.Relation).ToHashSet();
        return (checkLabels, next =>
        {
            var moved = next.Boxes.Values.ToList();
            bool Fits(LabelRect label) => !preserve.Contains(label.Relation) || Clear(label, moved);
            if (next.Labels.All(Fits)) return next;
            var improved = SpaceCaptions(next, moved, []);
            return improved.Labels.All(Fits) ? improved : null;
        });
    }
}
