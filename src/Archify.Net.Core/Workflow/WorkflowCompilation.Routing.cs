using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-routing.mjs: readable-v2 automatic routing (sides, straight reservations, ports, repairs, detours, free space, the route
// search and the caption pass after it), with the pin predicates and the routing driver of workflow-pins.mjs. Feasibility, cost and
// the candidate families are in WorkflowCompilation.Candidates.cs; the pin-conflict throwers these reach (only an authored pin —
// labelAt, via, channelX/Y, a non-auto route or side — does) are in WorkflowCompilation.Pins.cs.
internal sealed partial class WorkflowCompilation
{
    // A cost record as its dimensions in READABLE_CANDIDATE_COST_PRIORITY order.
    internal sealed class Cost(double[] v)
    {
        public readonly double[] V = v;
        public double ProperCrossingCount => V[0];
        public double UnrelatedBendContactCount => V[1];
        public double SharedCorridorPx => V[2];
        public double LaterArrivalBlockCount => V[3];
        public double LaneEscapePx => V[5];
        public double LabelRouteClearanceDeficit => V[7];
        public double ParallelTrackDeficit => V[8];
        public double StableCandidateOrdinal => V[17];
        public bool Collides => WorkflowModel.Truthy(ProperCrossingCount) || WorkflowModel.Truthy(SharedCorridorPx) || WorkflowModel.Truthy(UnrelatedBendContactCount);
        // `{ ...cost, portDisplacementMilli: 0 }`
        public Cost WithoutPortDisplacement()
        {
            double[] v = [.. V];
            v[15] = 0;
            return new(v);
        }
    }

    // A candidate or plan: `{ family, via, points, ordinal, cost, fromSide, toSide }`. `With` is `{ ...plan, points, cost }`.
    internal sealed class Plan
    {
        public required List<Pt> Points { get; init; }
        public required string FromSide { get; init; }
        public required string ToSide { get; init; }
        public string? Family { get; init; }
        public List<Pt>? Via { get; init; }
        public Cost Cost { get; init; } = null!;
        public bool Crowded { get; init; }
        // A straight reservation made together with its counterflow.
        public JsonObject? Other { get; init; }
        public Plan? Reverse { get; init; }
        public Plan With(List<Pt> points, Cost cost) => new() { Points = points, FromSide = FromSide, ToSide = ToSide, Family = Family, Via = Via, Cost = cost };
    }

    internal sealed record CandidateSet(List<Plan> RawCandidates, List<Plan> Candidates, double OutsideRight);

    // CANDIDATE_ORDINALS
    const int SidePairStride = 9, PortStride = 144, InternalDetourBase = 10000, FreeSpaceBase = 20000, BypassBase = 30000;

    static readonly string[] SideOrder = ["right", "bottom", "left", "top"];
    static double Ax(Pt p, int axis) => axis == 0 ? p.X : p.Y;
    static Pt Shift(Pt p, int axis, double offset) => axis == 0 ? p with { X = p.X + offset } : p with { Y = p.Y + offset };
    static Rect RectOf(SceneObstacle o) => new(o.X, o.Y, o.Width, o.Height);
    // `edge.fromSide && edge.fromSide !== 'auto' ? edge.fromSide : null`
    static string? AuthoredSide(JsonObject edge, string field) => edge[field].Truthy() && edge.Str(field) != "auto" ? edge.Str(field) : null;
    static bool HasAny(JsonObject edge, params string[] fields) => fields.Any(edge.ContainsKey);
    bool SharesEndpoint(JsonObject edge, JsonObject other) =>
        ((JsonNode?[])[edge["from"], edge["to"]]).Any(id => StrictEquals(id, other["from"]) || StrictEquals(id, other["to"]));
    static double StrokeWidth(JsonObject relation) => WorkflowEdgeStrokeWidth(relation);
    static JsonObject ArrowRelation(JsonObject relation)
    {
        var copy = relation.DeepClone().AsObject();
        copy["width"] = StrokeWidth(relation);
        return copy;
    }

    // ---------------------------------------------------------------- F: readableAutomaticSides (:1267-1352)
    Sides? ReadableAutomaticSides(JsonObject edge, Box from, Box to)
    {
        var automaticRoute = !edge["via"].Truthy() && !edge.ContainsKey("channelX") && !edge.ContainsKey("channelY")
            && (!edge["route"].Truthy() || edge.Str("route") == "auto");
        var authoredFrom = AuthoredSide(edge, "fromSide");
        var authoredTo = AuthoredSide(edge, "toSide");
        if (!automaticRoute || authoredFrom is not null && authoredTo is not null) return null;
        if (readableSideCache.Has(edge)) return readableSideCache.Get(edge);

        var preferred = new List<Sides>();
        if (LegacyAutomaticOneBendSides(edge, from, to) is { } legacyPreferred) preferred.Add(legacyPreferred);
        preferred.Add(new(authoredFrom ?? Geometry.LegacyDefaultFromSide(from, to), authoredTo ?? Geometry.LegacyDefaultToSide(from, to)));
        foreach (var fromSide in authoredFrom is not null ? [authoredFrom] : SideOrder)
            foreach (var toSide in authoredTo is not null ? [authoredTo] : SideOrder)
                preferred.Add(new(fromSide, toSide));

        var seen = new JsSet<string>();
        var sidePairs = new List<Sides>();
        foreach (var candidate in preferred)
        {
            if (authoredFrom is not null && candidate.FromSide != authoredFrom) continue;
            if (authoredTo is not null && candidate.ToSide != authoredTo) continue;
            var key = $"{candidate.FromSide}:{candidate.ToSide}";
            if (seen.Has(key)) continue;
            seen.Add(key);
            sidePairs.Add(candidate);
        }

        var naturalFromSide = authoredFrom ?? Geometry.LegacyDefaultFromSide(from, to);
        var naturalToSide = authoredTo ?? Geometry.LegacyDefaultToSide(from, to);
        CandidateSet PlanFor(Sides candidate, int pairOrdinal) => ReadableAutomaticCandidateSet(edge, from, to,
            Geometry.Anchor(from, candidate.FromSide), Geometry.Anchor(to, candidate.ToSide), candidate.FromSide, candidate.ToSide,
            pairOrdinal * 9, naturalFromSide, naturalToSide);

        if (sidePairs.Count > 0)
        {
            var primary = sidePairs[0];
            if (PlanFor(primary, 0).Candidates.Count > 0)
            {
                readableSideCache.Set(edge, primary);
                return primary;
            }
        }

        var candidates = new List<Plan>();
        for (var pairOrdinal = 0; pairOrdinal < sidePairs.Count; pairOrdinal++) candidates.AddRange(PlanFor(sidePairs[pairOrdinal], pairOrdinal).Candidates);
        Js.Sort(candidates, (left, right) => CompareCost(left.Cost, right.Cost));
        if (candidates.Count > 0)
        {
            var selected = new Sides(candidates[0].FromSide, candidates[0].ToSide);
            readableSideCache.Set(edge, selected);
            return selected;
        }
        readableSideCache.Set(edge, null);
        return null;
    }

    // ---------------------------------------------------------------- H1/H3 pin predicates (:1724-1737, :1872-1876, :2193-2334)
    static List<string> AuthoredRouteAssertionFields(JsonObject? edge)
    {
        var fields = new List<string>();
        if (edge is null) return fields;
        if (edge["via"] is JsonArray) fields.Add("via");
        if (edge.ContainsKey("channelX")) fields.Add("channelX");
        if (edge.ContainsKey("channelY")) fields.Add("channelY");
        if (edge["route"].Truthy() && edge.Str("route") != "auto") fields.Add("route");
        if (edge["fromSide"].Truthy() && edge.Str("fromSide") != "auto") fields.Add("fromSide");
        if (edge["toSide"].Truthy() && edge.Str("toSide") != "auto") fields.Add("toSide");
        return fields;
    }

    internal static bool HasAuthoredRouteAssertions(JsonObject? edge) => AuthoredRouteAssertionFields(edge).Count > 0;

    static bool HasAbsoluteRoutePins(JsonObject? edge) => edge is not null && (edge["via"] is JsonArray || edge.ContainsKey("channelX") || edge.ContainsKey("channelY"));

    static readonly Dictionary<string, string[]> ReadablePresetPinFields = new()   // lookup only
    {
        ["straight"] = [], ["drop"] = ["channelY"], ["outside-right"] = ["channelX"], ["return-left"] = ["channelX"],
        ["bottom-channel"] = ["channelY"], ["up-channel"] = ["channelY"],
    };

    static List<string> PresentChannelPins(JsonObject edge) => [.. ((string[])["channelX", "channelY"]).Where(edge.ContainsKey)];

    void ValidateReadableRouteControls(JsonObject edge)
    {
        var channelPins = PresentChannelPins(edge);
        var preset = RouteOrAuto(edge);
        if (preset == "auto") return;
        var allowedPins = ReadablePresetPinFields.GetValueOrDefault(preset) ?? [];
        var conflictingPins = channelPins.Where(field => !allowedPins.Contains(field)).ToList();
        if (conflictingPins.Count == 0) return;
        throw RouteControlsConflict(edge, preset, allowedPins, conflictingPins);
    }

    static string SegmentOrientation(Pt start, Pt end) =>
        Math.Abs(start.X - end.X) <= 0.0001 ? "vertical" : Math.Abs(start.Y - end.Y) <= 0.0001 ? "horizontal" : "diagonal";

    static List<(Pt Start, Pt End, string Orientation)> RouteSegments(IReadOnlyList<Pt> points) =>
        [.. Enumerable.Range(0, Math.Max(0, points.Count - 1)).Select(index => (points[index], points[index + 1], SegmentOrientation(points[index], points[index + 1])))];

    static bool EndpointSideIsHonored(IReadOnlyList<Pt> points, string? side, string endpoint)
    {
        if (string.IsNullOrEmpty(side) || side == "auto" || points.Count < 2) return true;
        var source = endpoint == "source";
        var from = source ? points[0] : points[^2];
        var to = source ? points[1] : points[^1];
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        if (source)
        {
            return side switch
            {
                "right" => dx > 0 && Math.Abs(dy) <= 0.0001,
                "left" => dx < 0 && Math.Abs(dy) <= 0.0001,
                "bottom" => dy > 0 && Math.Abs(dx) <= 0.0001,
                "top" => dy < 0 && Math.Abs(dx) <= 0.0001,
                _ => false,
            };
        }
        return side switch
        {
            "right" => dx < 0 && Math.Abs(dy) <= 0.0001,
            "left" => dx > 0 && Math.Abs(dy) <= 0.0001,
            "bottom" => dy < 0 && Math.Abs(dx) <= 0.0001,
            "top" => dy > 0 && Math.Abs(dx) <= 0.0001,
            _ => false,
        };
    }

    static bool CorridorTopologyMatches(IReadOnlyList<Pt> points, string axis, double coordinate)
    {
        var collapsed = Geometry.NormalizeRoutePoints(points);
        var start = collapsed[0];
        var end = collapsed[^1];
        List<Pt> via = axis == "x" ? [new(coordinate, start.Y), new(coordinate, end.Y)] : [new(start.X, coordinate), new(end.X, coordinate)];
        var expected = Geometry.JoinRoutePoints(start, via, end);
        var actualPattern = RouteSegments(collapsed).Select(segment => segment.Orientation).ToList();
        var expectedPattern = RouteSegments(expected).Select(segment => segment.Orientation).ToList();
        return actualPattern.Count == expectedPattern.Count
            && actualPattern.SequenceEqual(expectedPattern)
            && RouteContainsChannelPin(collapsed, axis == "x" ? "channelX" : "channelY", coordinate);
    }

    static bool RouteMatchesPresetFamily(string? preset, IReadOnlyList<Pt> points, Box from, Box to)
    {
        var collapsed = Geometry.NormalizeRoutePoints(points);
        var segments = RouteSegments(collapsed);
        if (preset == "straight") return collapsed.Count == 2;
        if (preset == "drop")
        {
            if (StrictEquals(from.Source["lane"], to.Source["lane"])) return false;
            if (collapsed.Count == 2 && segments.Count > 0 && segments[0].Orientation == "vertical") return true;
            var upper = from.Cy <= to.Cy ? from : to;
            var lower = ReferenceEquals(upper, from) ? to : from;
            return segments.Any(segment => segment.Orientation == "horizontal"
                && segment.Start.Y >= upper.Y + upper.Height - 0.0001
                && segment.Start.Y <= lower.Y + 0.0001
                && CorridorTopologyMatches(points, "y", segment.Start.Y));
        }
        if (preset is "outside-right" or "return-left")
        {
            var boundary = preset == "outside-right" ? Math.Max(from.X + from.Width, to.X + to.Width) : Math.Min(from.X, to.X);
            return segments.Any(segment => segment.Orientation == "vertical"
                && (preset == "outside-right" ? segment.Start.X > boundary + 0.0001 : segment.Start.X < boundary - 0.0001)
                && CorridorTopologyMatches(points, "x", segment.Start.X));
        }
        if (preset is "bottom-channel" or "up-channel")
        {
            var boundary = preset == "bottom-channel" ? Math.Max(from.Y + from.Height, to.Y + to.Height) : Math.Min(from.Y, to.Y);
            return segments.Any(segment => segment.Orientation == "horizontal"
                && (preset == "bottom-channel" ? segment.Start.Y > boundary + 0.0001 : segment.Start.Y < boundary - 0.0001)
                && CorridorTopologyMatches(points, "y", segment.Start.Y));
        }
        return false;
    }

    static bool RouteContainsChannelPin(IReadOnlyList<Pt> points, string field, double value)
    {
        for (var index = 0; index < points.Count - 1; index++)
        {
            var start = points[index];
            var end = points[index + 1];
            if (field == "channelX" ? start.X == value && end.X == value && Math.Abs(end.Y - start.Y) > 0.0001
                : start.Y == value && end.Y == value && Math.Abs(end.X - start.X) > 0.0001) return true;
        }
        return false;
    }

    static Pt? ProperOrthogonalIntersection(Pt leftStart, Pt leftEnd, Pt rightStart, Pt rightEnd)
    {
        var leftOrientation = SegmentOrientation(leftStart, leftEnd);
        var rightOrientation = SegmentOrientation(rightStart, rightEnd);
        if (leftOrientation == rightOrientation || leftOrientation == "diagonal" || rightOrientation == "diagonal") return null;
        var horizontalStart = leftOrientation == "horizontal" ? leftStart : rightStart;
        var horizontalEnd = leftOrientation == "horizontal" ? leftEnd : rightEnd;
        var verticalStart = leftOrientation == "vertical" ? leftStart : rightStart;
        var verticalEnd = leftOrientation == "vertical" ? leftEnd : rightEnd;
        var point = new Pt(verticalStart.X, horizontalStart.Y);
        const double epsilon = 0.0001;
        var insideHorizontal = point.X > Math.Min(horizontalStart.X, horizontalEnd.X) + epsilon && point.X < Math.Max(horizontalStart.X, horizontalEnd.X) - epsilon;
        var insideVertical = point.Y > Math.Min(verticalStart.Y, verticalEnd.Y) + epsilon && point.Y < Math.Max(verticalStart.Y, verticalEnd.Y) - epsilon;
        return insideHorizontal && insideVertical ? point : null;
    }

    // The pin-conflict throwers (:1942-2010) are in WorkflowCompilation.Pins.cs.
    // classifyFailedAutomaticCandidatePins (:2012-2058): only reached when an edge carries labelAt or an absolute route pin.
    void ClassifyFailedAutomaticCandidatePins(JsonObject edge, List<Plan> rawCandidates)
    {
        var relationIndex = CanonicalIndex(edge);
        var priorRoutes = pathCache.Entries.Where(entry => !ReferenceEquals(entry.Key, edge))
            .Select(entry => new RoutedRelation(entry.Value.Points, entry.Key, CanonicalIndex(entry.Key))).ToList();
        if (priorRoutes.Count == 0) return;
        var priorLabels = priorRoutes.Select(route => LabelRectFor(route.Relation!, route.RelationIndex!.Value)).OfType<LabelRect>().ToList();

        foreach (var raw in rawCandidates)
        {
            var candidateRect = CandidateLabelRect(edge, raw.Points);
            if (candidateRect is { } rect)
            {
                var candidateLabel = new LabelRect
                {
                    Relation = edge, RelationIndex = relationIndex, Label = edge.Str("label"), X = rect.X, Y = rect.Y, Width = rect.Width, Height = rect.Height,
                };
                var priorLabel = priorLabels.FirstOrDefault(otherLabel => Geometry.RectsOverlap(candidateLabel, otherLabel, -2)
                    && (edge["labelAt"] is JsonArray || otherLabel.Relation["labelAt"] is JsonArray));
                if (priorLabel is not null) ThrowReadableLabelLabelPinConflict(candidateLabel, priorLabel);

                var labelRouteHit = Geometry.CollectLabelRouteClearance([candidateLabel], priorRoutes, 4)
                    .FirstOrDefault(hit => edge["labelAt"] is JsonArray || HasAbsoluteRoutePins(hit.OtherRelation));
                if (labelRouteHit is not null)
                {
                    var collidedRoute = priorRoutes.FirstOrDefault(route => ReferenceEquals(route.Relation, labelRouteHit.OtherRelation));
                    ThrowReadableLabelRoutePinConflict(labelRouteHit, collidedRoute?.Points);
                }
            }
            var reverseHit = Geometry.CollectLabelRouteClearance(priorLabels, [new RoutedRelation(raw.Points, edge, relationIndex)], 4)
                .FirstOrDefault(hit => hit.LabelRelation["labelAt"] is JsonArray);
            if (reverseHit is not null) ThrowReadableLabelRoutePinConflict(reverseHit, raw.Points);
        }
    }

    // ---------------------------------------------------------------- H2: validateReadablePairwisePinConflicts (:2060-2192)
    void ValidateReadablePairwisePinConflicts()
    {
        var labels = new List<LabelRect>();
        for (var relationIndex = 0; relationIndex < workflow.Edges.Count; relationIndex++)
            if (LabelRectFor(workflow.Edges[relationIndex], relationIndex) is { } label) labels.Add(label);
        var routedRelations = new List<RoutedRelation>();
        for (var relationIndex = 0; relationIndex < workflow.Edges.Count; relationIndex++)
        {
            var edge = workflow.Edges[relationIndex];
            if (Has(edge["from"]) && Has(edge["to"])) routedRelations.Add(new(PathFor(edge).Points, edge, relationIndex));
        }

        var labelRouteHit = Geometry.CollectLabelRouteClearance(labels, routedRelations, 4)
            .FirstOrDefault(hit => hit.LabelRelation["labelAt"] is JsonArray || HasAuthoredRouteAssertions(hit.OtherRelation));
        if (labelRouteHit is not null) ThrowReadableLabelRoutePinConflict(labelRouteHit);

        for (var leftIndex = 0; leftIndex < labels.Count; leftIndex++)
        {
            for (var rightIndex = leftIndex + 1; rightIndex < labels.Count; rightIndex++)
            {
                if (!Geometry.RectsOverlap(labels[leftIndex], labels[rightIndex], -2)) continue;
                ThrowReadableLabelLabelPinConflict(labels[leftIndex], labels[rightIndex]);
            }
        }

        if (workflow.Meta.Str("quality_profile") != "showcase") return;
        for (var leftIndex = 0; leftIndex < routedRelations.Count; leftIndex++)
        {
            var left = routedRelations[leftIndex];
            for (var rightIndex = leftIndex + 1; rightIndex < routedRelations.Count; rightIndex++)
            {
                var right = routedRelations[rightIndex];
                if (!HasAuthoredRouteAssertions(left.Relation) && !HasAuthoredRouteAssertions(right.Relation)) continue;
                if (SharesEndpoint(left.Relation!, right.Relation!)) continue;
                foreach (var leftSegment in Geometry.ForwardCollinearAnalysisSegments(left.Points))
                {
                    foreach (var rightSegment in Geometry.ForwardCollinearAnalysisSegments(right.Points))
                    {
                        if (ProperOrthogonalIntersection(leftSegment.Start, leftSegment.End, rightSegment.Start, rightSegment.End) is not { } point) continue;
                        throw RouteRouteCrossingConflict(left, right, leftSegment, rightSegment, point);
                    }
                }
            }
        }

        var corridorHit = Geometry.CollectAmbiguousCorridors(routedRelations, 8)
            .FirstOrDefault(hit => HasAuthoredRouteAssertions(hit.Left.Relation) || HasAuthoredRouteAssertions(hit.Right.Relation));
        if (corridorHit is not null) throw RouteRouteCorridorConflict(corridorHit);
    }

    // Filling the centre first leaves neither side of a 52px node enough
    // room for the counterflow. Test both paths together before reserving one.
    Plan? ReciprocalStraightPlan(JsonObject edge, Box from, Box to)
    {
        if (fixedGeometry || (from.Cy != to.Cy && from.Cx != to.Cx)) return null;
        var peers = workflow.Edges.Where(e => !ReferenceEquals(e, edge)
            && ((StrictEquals(e["from"], edge["to"]) && StrictEquals(e["to"], edge["from"]))
                || (StrictEquals(e["from"], edge["from"]) && StrictEquals(e["to"], edge["to"])))).ToList();
        if (peers.Count != 1) return null;
        var other = peers[0];
        if (!StrictEquals(other["from"], edge["to"]) || pathCache.Has(other) || !IndependentAutomaticRoute(other)
            || HasAny(edge, "labelSegment", "bias") || HasAny(other, "labelSegment", "bias")) return null;
        var horizontal = from.Cy == to.Cy;
        var axis = horizontal ? 1 : 0;
        var direction = Math.Sign(horizontal ? to.Cx - from.Cx : to.Cy - from.Cy);
        var gap = Math.Max(layout.Craft && !horizontal ? 28 : HardRouteRhythm.Interior, 3.5 * (StrokeWidth(edge) + StrokeWidth(other)));
        Plan? PlanFor(JsonObject relation, Box a, Box b, double offset, JsonObject? pair = null, Plan? reverse = null)
        {
            var fromSide = Geometry.LegacyDefaultFromSide(a, b);
            var toSide = Geometry.LegacyDefaultToSide(a, b);
            List<Pt> points = [Shift(Geometry.Anchor(a, fromSide), axis, offset), Shift(Geometry.Anchor(b, toSide), axis, offset)];
            foreach (var (index, node, side) in ((int, Box, string)[])[(0, a, fromSide), (1, b, toSide)])
            {
                var extent = horizontal ? node.Height : node.Width;
                if (extent / 2 - Math.Abs(offset) < 16) return null;
                if (!AutomaticPortClearance(relation, node, side)(points[index])) return null;
            }
            OutsideStraightLabel(relation, points, offset);
            if (!ReadableCandidateIsFeasible(relation, points, a, b, fromSide, toSide)) return null;
            var cost = ReadableCandidateCost(relation, points, -1, fromSide, toSide);
            if (cost.Collides || WorkflowModel.Truthy(cost.LabelRouteClearanceDeficit) || WorkflowModel.Truthy(cost.LaterArrivalBlockCount)
                || WorkflowModel.Truthy(cost.ParallelTrackDeficit)) return null;
            return new() { Points = points, FromSide = fromSide, ToSide = toSide };
        }
        var primary = PlanFor(edge, from, to, -direction * gap / 2);
        if (primary is null || PlanFor(other, to, from, direction * gap / 2) is not { } reverse) return null;
        return new() { Points = primary.Points, FromSide = primary.FromSide, ToSide = primary.ToSide, Other = other, Reverse = reverse };
    }

    // ---------------------------------------------------------------- H4: clearStraightAutomaticPlan
    Plan? ClearStraightAutomaticPlan(JsonObject edge)
    {
        if (!IndependentAutomaticRoute(edge) || StrictEquals(edge["from"], edge["to"])) return null;
        // A return must not reserve the shared facing corridor before its main
        // relationship. It can still use a clear straight route in ordinary routing.
        if (edge.Str("role") != "main" && workflow.Edges.Any(other => other.Str("role") == "main"
            && StrictEquals(other["from"], edge["to"]) && StrictEquals(other["to"], edge["from"]) && !pathCache.Has(other))) return null;
        // A labelSegment pin participates in placed-label conflict evidence, so
        // reserving a straight path for it first can change which edge owns the
        // corridor and scramble supportedFixes.
        if (edge.ContainsKey("labelSegment")) return null;
        var from = NodeOf(edge["from"])!;
        var to = NodeOf(edge["to"])!;
        var start = Geometry.Anchor(from, Geometry.LegacyDefaultFromSide(from, to));
        var end = Geometry.Anchor(to, Geometry.LegacyDefaultToSide(from, to));
        var aligned = Math.Abs(start.X - end.X) < 0.0001 || Math.Abs(start.Y - end.Y) < 0.0001;
        if (!aligned || !RouteClearsUnrelatedNodes(edge, [start, end])) return null;
        if (ReciprocalStraightPlan(edge, from, to) is { } paired) return paired;
        // Facing centres are only a cheap filter. Port selection, labels and route
        // costs can still select a bent route; reserving that route first would let
        // a long branch displace a shorter one. Preview the ordinary planner and
        // reserve only its selected straight route, without registering obstacles.
        var hadSides = readableSideCache.Has(edge);
        var previousSides = readableSideCache.Get(edge);
        try
        {
            var plan = ctx.Diagnostics.WithRecordingSuppressed(() => ReadableAutomaticRoute(edge, from, to, EdgeSides(edge), automaticPorts.Get(edge)));
            return plan.Points.Count == 2 ? plan : null;
        }
        // A preview does not own layout feedback or failure diagnostics. Let the
        // ordinary routing order establish them with its complete preceding scene.
        catch (WorkflowLayoutFeedback)
        {
            return null;
        }
        catch (ArchifyDiagnosticException)
        {
            return null;
        }
        finally
        {
            if (hadSides) readableSideCache.Set(edge, previousSides);
            else readableSideCache.Delete(edge);
        }
    }

    // Both bends of a return to the original lane can use the same face.
    // Reserve the outgoing bend first if it goes back to an earlier rank
    // or closes a loop over a straight connection.
    void ReserveReturnTurns()
    {
        var backward = new JsMap<Box, Box>();
        var inputs = new JsMap<string, List<Box>>();
        var pending = new List<JsonObject>();
        foreach (var edge in workflow.Edges)
        {
            if (NodeOf(edge["from"]) is not { } from || NodeOf(edge["to"]) is not { } to || Col(from) == Col(to)) continue;
            var path = pathCache.Get(edge);
            if (path?.Points.Count == 2 && SameLane(from, to) && Col(from) > Col(to)) backward.Set(from, to);
            if (path is not null || SameLane(from, to) || !IndependentAutomaticRoute(edge)) continue;
            if (!inputs.Has(to.Id)) inputs.Set(to.Id, []);
            inputs.Get(to.Id)!.Add(from);
            pending.Add(edge);
        }
        var turns = pending.Where(edge =>
        {
            var end = NodeOf(edge["to"])!;
            return inputs.Get(IdKey(edge["from"]))?.Any(start => SameLane(start, end)
                && (Col(start) > Col(end) || ReferenceEquals(backward.Get(end), start))) ?? false;
        }).ToList();
        SortByEnds(turns, (a, b) => Chain(b.From.Cx - a.From.Cx, a.To.Cx - b.To.Cx, a.From.Cy - b.From.Cy, a.To.Cy - b.To.Cy));
        foreach (var edge in turns) PathFor(edge);
    }

    static double Chain(params double[] terms) => terms.Select(term => Js.Or(term, 0)).FirstOrDefault(term => term != 0);
    void SortByEnds(List<JsonObject> edges, Func<(Box From, Box To), (Box From, Box To), double> compare)
    {
        (Box, Box) Ends(JsonObject edge) => (NodeOf(edge["from"])!, NodeOf(edge["to"])!);
        Js.Sort(edges, (a, b) => compare(Ends(a), Ends(b)));
    }

    // Semantic placement (layout.mode auto) plans joins and recoveries; their paths are reserved from the inside out.
    void ReserveJoinTracks(WorkflowJoinProbe probe)
    {
        // Reserve the paired turns around a branch before any of the
        // shorter drops can take the outside ports they need.
        if (probe.BranchTracks is { } branchTracks)
            foreach (var edge in workflow.Edges) if (branchTracks.Get(IdKey(edge["from"])) is { } track && StrictEquals(track.To, edge["to"])) PathFor(edge);
        // The return needs the port between two departures on the same face.
        if (probe.InnerArrivals is { } innerArrivals)
            foreach (var edge in workflow.Edges) if (innerArrivals.Get(IdKey(edge["from"])) is { } inner && StrictEquals(inner, edge["to"])) PathFor(edge);
        // If one sibling can rise straight to the join, the other's turn
        // must clear it before a longer drop comes across from the fork.
        foreach (var (join, exits) in probe.SiblingReturns?.Entries ?? [])
        {
            var returns = workflow.Edges.Where(e => StrictEquals(join, e["to"]) && exits.Contains(IdKey(e["from"]))).ToList();
            if (!returns.Any(e => RoutedPoints(e)?.Count == 2)) continue;
            foreach (var edge in returns) PathFor(edge);
        }
        // A return rising between two adjacent outcomes can block the
        // shorter drop into its sibling. Reserve the drops before the fan.
        if (probe.Drops is { } drops)
        {
            // Reserve the deepest drops first, then the rising arrivals from
            // below. The short turn must keep its port beside the longer one.
            var reserved = workflow.Edges.Where(e => drops.Has(IdKey(e["to"]))).ToList();
            SortByEnds(reserved, (a, b) => Chain(b.To.Cy - a.To.Cy, a.To.Cx - b.To.Cx, b.From.Cy - a.From.Cy, a.From.Cx - b.From.Cx));
            foreach (var edge in reserved) PathFor(edge);
            // Reserve the outer turns before a shorter return can take a
            // middle slot on the join's bottom face.
            if (probe.RecoveryJoins is { } joins)
            {
                var returns = workflow.Edges.Where(e => joins.Has(IdKey(e["to"])) && drops.Has(IdKey(e["from"]))).ToList();
                SortByEnds(returns, (a, b) => a.From.Cx - b.From.Cx);
                foreach (var edge in returns) PathFor(edge);
                // The upward turn into the outer join shares its source face
                // with the arriving main path. Leave the wider port for the turn.
                if (probe.BottomBypass is { OuterJoin: { } outerJoin } bypass
                    && workflow.Edges.FirstOrDefault(e => StrictEquals(bypass.To, e["from"]) && StrictEquals(outerJoin, e["to"])) is { } turn) PathFor(turn);
            }
        }
        foreach (var (target, drop) in probe.SharedDrops?.Entries ?? [])
        {
            // An upward alternative has to get past the shorter drops. Route
            // the inside branch first, then nest the failures from left to right.
            var rising = workflow.Edges.Where(e => StrictEquals(drop.Sources[^1], e["to"]) && drop.Branches.Contains(IdKey(e["from"]))).ToList();
            SortByEnds(rising, (a, b) => b.From.Cx - a.From.Cx);
            foreach (var edge in rising) PathFor(edge);
            var arrivals = workflow.Edges.Where(e => StrictEquals(target, e["to"])).ToList();
            SortByEnds(arrivals, (a, b) => a.From.Cx - b.From.Cx);
            foreach (var edge in arrivals) PathFor(edge);
            // Reserve the inside turn back past the diamond before a later
            // terminal drop can take its port on the join.
            if (Truthy(drop.Local)) foreach (var edge in workflow.Edges) if (StrictEquals(target, edge["from"])) PathFor(edge);
        }
    }

    // ---------------------------------------------------------------- H5: validateReadablePinnedGeometry
    // The routing driver: pinned and straight paths first, then the reserved families, then all edges with their pin checks and H2.
    void ValidateReadablePinnedGeometry()
    {
        if (workflow.SchemaVersion != 2) return;
        // Reserve absolute geometry at contested nodes before automatic routing,
        // independently of IDs. Unrelated routes retain their diagnostic ordering.
        foreach (var edge in workflow.Edges)
        {
            if (!HasAbsoluteRoutePins(edge) || !Has(edge["from"]) || !Has(edge["to"])) continue;
            if (!workflow.Edges.Any(other => !HasAbsoluteRoutePins(other)
                && ((JsonNode?[])[edge["from"], edge["to"]]).Any(id => StrictEquals(id, other["from"]) || StrictEquals(id, other["to"])))) continue;
            ValidateReadableRouteControls(edge);
            PathFor(edge);
        }
        // Reserve clear straight automatic routes before ID-ordered bending edges so
        // a later edge cannot steal a corridor that already has one good straight path.
        // Fix probes use the same reservation policy as public compilation. A
        // verified labelAt replacement retains causal label-pin evidence even when
        // deleting that pin lets automatic routing recreate its collision.
        // Skip when an edge carries labelAt or labelSegment: straight-first would
        // reorder corridors and scramble placed-label conflict evidence.
        var hasLabelAtOrSegment = workflow.Edges.Any(edge => HasAny(edge, "labelAt", "labelSegment"));
        if (!hasLabelAtOrSegment)
        {
            // A same-lane branch can bypass a reserved vertical, but routing that
            // branch first can seal both approaches to a nested return.
            bool Vertical(JsonObject edge) => NodeOf(edge["from"]) is var from && NodeOf(edge["to"]) is var to
                && (from is null || to is null ? from is null && to is null : Col(from) == Col(to));
            List<JsonObject> edges = [.. workflow.Edges];
            if (layoutFeedback.ReturnFan is not null) Js.Sort(edges, (a, b) => (Vertical(b) ? 1 : 0) - (Vertical(a) ? 1 : 0));
            foreach (var edge in edges)
            {
                if (pathCache.Has(edge) || !Has(edge["from"]) || !Has(edge["to"])) continue;
                var plan = ClearStraightAutomaticPlan(edge);
                if (plan is null) continue;
                ValidateReadableRouteControls(edge);
                PathFor(edge, plan);
                if (plan.Reverse is not null) PathFor(plan.Other!, plan.Reverse);
            }
        }
        // Keep the straight reservations centred. Fit local turns before spanning
        // drops, then work inward from the side with room for the outer wraps.
        if (ParallelTracks)
        {
            var pending = workflow.Edges.Where(edge => !pathCache.Has(edge) && IndependentAutomaticRoute(edge)).ToList();
            static int SkipsColumn((Box From, Box To) ends) => Math.Abs(Col(ends.From) - Col(ends.To)) > 1 ? 1 : 0;
            SortByEnds(pending, (a, b) => Chain(Math.Abs(a.From.Cy - a.To.Cy) - Math.Abs(b.From.Cy - b.To.Cy), SkipsColumn(a) - SkipsColumn(b),
                b.To.Cx - a.To.Cx, b.From.Cx - a.From.Cx));
            foreach (var edge in pending) PathFor(edge);
        }
        // Routing order feedback: an automatic edge that an earlier automatic edge
        // forced into a shared corridor or crossing is planned first on a retry.
        foreach (var index in layoutFeedback.RouteFirst ?? [])
        {
            // Diagnostics name source indexes; the canonical edge order differs.
            var edge = workflow.Edges.FirstOrDefault(candidate => sourceEdges.Has(candidate) && sourceEdges.Get(candidate) == index);
            if (edge is null || !Has(edge["from"]) || !Has(edge["to"]) || !IndependentAutomaticRoute(edge)) continue;
            PathFor(edge);
        }
        // The inner skip and outer retry can share a card's top face.
        // Assign their ports from inside out, independent of edge IDs.
        foreach (var edge in layout.TopTracks) PathFor(edge!);
        if (layoutFeedback.JoinProbe is { } joinProbe) ReserveJoinTracks(joinProbe);
        if (layout.InsetBottomTracks && !hasLabelAtOrSegment) ReserveReturnTurns();
        // Nest the short exits next to the stack before longer branches take
        // their only clear approach. When nesting right-hand wraps, reserve
        // the innermost turn for the rightmost outcome at a fork.
        if (layout.StackExits.Count > 1 && !layoutFeedback.CanonicalStackExits)
        {
            List<JsonObject> exits = [.. layout.StackExits];
            SortByEnds(exits, (a, b) => Chain(Math.Abs(a.From.Cy - a.To.Cy) - Math.Abs(b.From.Cy - b.To.Cy),
                layoutFeedback.NestStackExits ? b.To.Cx - a.To.Cx : 0));
            foreach (var edge in exits)
            {
                ValidateReadableRouteControls(edge);
                PathFor(edge);
            }
        }
        foreach (var edge in workflow.Edges)
        {
            if (!Has(edge["from"]) || !Has(edge["to"])) continue;
            ValidateReadableRouteControls(edge);
            // labelAt origin, negative route pins, the pinned-route checks and labelAt clearance (:2422-2688), in Pins.cs.
            ValidateReadableEdgePins(edge);
        }
        SettleLabelSlides();
        ValidateReadablePairwisePinConflicts();
    }

    // A drop or a local skip belongs inside the exception outline. Keep
    // the outside tracks of a return fan leading back to an earlier row.
    bool InsetBottomTrack(JsonObject edge)
    {
        var last = LastLane;
        return layout.InsetBottomTracks && (last.Str("variant") != "exception" || StrictEquals(Lane(NodeOf(edge["to"])!), last["id"]));
    }

    // Only lower the two bends carrying the automatic label. A different
    // horizontal run (including a lane gap) must keep its original track.
    List<Pt>? LowerBottomBypass(JsonObject edge, Box from, Box to, List<Pt> points, string fromSide, string toSide, Cost? cost = null)
    {
        if (InsetBottomTrack(edge) || layoutFeedback.BottomBypassProbe is not { } probe || !HasLabel(edge) || points.Count < 4 || !UnpinnedRoute(edge)) return null;
        var lastLaneBottom = LaneBottom(LastLane["id"]);
        for (var i = 1; i < points.Count - 2; i++)
        {
            var (x, y) = points[i];
            var (endX, endY) = points[i + 1];
            if (y <= lastLaneBottom || y != endY || points[i - 1].Y >= y || points[i + 2].Y >= y) continue;
            var label = CandidateCaption(edge, points)!;
            var (lx, ly) = LabelPointAt([], points, i);
            var craftCentered = layout.Craft && lx == label.Lx && ly + 13 == label.Ly;
            if (!craftCentered && (lx != label.Lx || ly != label.Ly)) continue;

            var clearTop = lastLaneBottom + (workflow.Auto ? 10 : 4);
            var delta = Math.Max(0, clearTop - label.Rect.Y);
            if (!WorkflowModel.Truthy(delta) || fixedGeometry) return null;
            List<Pt> shifted = [.. points];
            shifted[i] = new(x, y + delta);
            shifted[i + 1] = new(endX, y + delta);
            if (CandidateLabelRect(edge, shifted)!.Value.Y < clearTop
                || !ReadableCandidateIsFeasible(edge, shifted, from, to, fromSide, toSide)) return null;

            // Extra length is intentional. Protect each interaction independently
            // so a gain on one metric cannot hide a regression on another.
            var before = cost ?? ReadableCandidateCost(edge, points, 0, fromSide, toSide);
            var after = ReadableCandidateCost(edge, shifted, 0, fromSide, toSide);
            if (after.ProperCrossingCount > before.ProperCrossingCount
                || after.SharedCorridorPx > before.SharedCorridorPx
                || after.UnrelatedBendContactCount > before.UnrelatedBendContactCount
                || after.LabelRouteClearanceDeficit > before.LabelRouteClearanceDeficit) return null;
            probe.Used = true;
            return shifted;
        }
        return null;
    }

    // ---------------------------------------------------------------- K2: readableAutomaticVia
    List<Pt> ReadableAutomaticVia(JsonObject edge, Box from, Box to, Pt start, Pt end, string fromSide, string toSide)
    {
        var (rawCandidates, candidates, outsideRight) = ReadableAutomaticCandidateSet(edge, from, to, start, end, fromSide, toSide);
        if (candidates.Count > 0) return candidates[0].Points[1..^1];
        var outsideRightCandidate = rawCandidates.FirstOrDefault(candidate => candidate.Family == "outside-right");
        if (outsideRightCandidate is not null)
        {
            var currentPoints = outsideRightCandidate.Points;
            var labelRect = CandidateLabelRect(edge, currentPoints);
            var outsideRightMinX = outsideRight;
            if (labelRect is { } label)
            {
                // Only obstacles whose box can reach the label rect can push the corridor.
                var labelQuery = new GridBox(label.X - 4, label.X + label.Width + 4, label.Y - 4, label.Y + label.Height + 4);
                foreach (var item in obstacleGrid.Query(labelQuery))
                {
                    if (item.Kind == "node")
                    {
                        if (!Geometry.RectsOverlap(label, item.Node!, -2)) continue;
                        var rightwardLabelDeficit = item.Node!.X + item.Node.Width - 2 - label.X;
                        if (rightwardLabelDeficit > 0) outsideRightMinX = Math.Max(outsideRightMinX, outsideRight + rightwardLabelDeficit * 2);
                    }
                    else if (item.Kind == "label")
                    {
                        var placed = item.Rect!.Value;
                        if (!Geometry.RectsOverlap(label, placed, -2)) continue;
                        var rightwardLabelDeficit = placed.X + placed.Width - 2 - label.X;
                        if (rightwardLabelDeficit > 0) outsideRightMinX = Math.Max(outsideRightMinX, outsideRight + rightwardLabelDeficit * 2);
                    }
                    else if (item.Kind == "route")
                    {
                        var otherPoints = item.Routed!.Points;
                        for (var index = 0; index < otherPoints.Count - 1; index++)
                        {
                            var clearance = Geometry.SegmentRectClearance(new(otherPoints[index], otherPoints[index + 1]), label);
                            if (clearance is null || clearance + 0.0001 >= 4) continue;
                            var rightwardLabelDeficit = Math.Max(otherPoints[index].X, otherPoints[index + 1].X) + 4 - label.X;
                            if (rightwardLabelDeficit > 0) outsideRightMinX = Math.Max(outsideRightMinX, outsideRight + rightwardLabelDeficit * 2);
                        }
                    }
                }
                // Before expanding right, try the space below a last-lane arrival
                // whose label straddles the target's bottom edge.
                if (outsideRightMinX > outsideRight && fromSide == "right" && toSide == "bottom" && StrictEquals(Lane(to), LastLane["id"])
                    && label.Y < end.Y && label.Y + label.Height > end.Y
                    && LowerBottomBypass(edge, from, to, currentPoints, fromSide, toSide) is { } lowered) return lowered[1..^1];
            }
            outsideRightMinX = Math.Ceiling(outsideRightMinX * 1000) / 1000;
            var rightmostPlacedX = Math.Max(outsideRight, Math.Max(rightmostNodeEdge, rightmostRoutedEdge));
            var probeGrowth = Math.Max(32, Math.Max(labelRect?.Width ?? 0, rightmostPlacedX + 16 - outsideRightMinX));
            var lastInfeasibleX = outsideRight;
            for (var probe = 0; probe < 7; probe++)
            {
                if (outsideRightMinX > outsideRight + 0.0001)
                {
                    var expandedPoints = Geometry.NormalizeRoutePoints([start, .. CorridorViaX(start, end, fromSide, toSide, outsideRightMinX), end]);
                    if (ReadableCandidateIsFeasible(edge, expandedPoints, from, to, fromSide, toSide))
                    {
                        var feasibleX = outsideRightMinX;
                        var feasiblePoints = expandedPoints;
                        var infeasibleX = lastInfeasibleX;
                        for (var refinement = 0; refinement < 53 && feasibleX - infeasibleX > 0.001; refinement++)
                        {
                            var midpointX = Math.Ceiling((infeasibleX + feasibleX) / 2 * 1000) / 1000;
                            if (midpointX >= feasibleX - 0.0001) break;
                            var midpointPoints = Geometry.NormalizeRoutePoints([start, .. CorridorViaX(start, end, fromSide, toSide, midpointX), end]);
                            if (ReadableCandidateIsFeasible(edge, midpointPoints, from, to, fromSide, toSide))
                            {
                                feasibleX = midpointX;
                                feasiblePoints = midpointPoints;
                            }
                            else
                            {
                                infeasibleX = midpointX;
                            }
                        }
                        return feasiblePoints[1..^1];
                    }
                    lastInfeasibleX = outsideRightMinX;
                }
                outsideRightMinX = Math.Ceiling((outsideRightMinX + probeGrowth) * 1000) / 1000;
                probeGrowth *= 2;
            }
        }
        var hasRelevantAbsolutePin = edge["labelAt"] is JsonArray
            || pathCache.Keys.Any(otherEdge => otherEdge["labelAt"] is JsonArray || HasAbsoluteRoutePins(otherEdge));
        if (hasRelevantAbsolutePin) ClassifyFailedAutomaticCandidatePins(edge, rawCandidates);
        var families = new JsonArray([.. rawCandidates.Select(candidate => (JsonNode?)candidate.Family)]);
        var horizontallyFacing = (fromSide == "right" && toSide == "left" && end.X > start.X)
            || (fromSide == "left" && toSide == "right" && start.X > end.X);
        if (horizontallyFacing && Col(from) != Col(to))
        {
            var fromCol = Math.Min(Col(from), Col(to));
            var toCol = Math.Max(Col(from), Col(to));
            var requiredRankGap = from.Width / 2 + 32 + to.Width / 2;
            var actualRankGap = ColAt(layout.ColXs, toCol) - ColAt(layout.ColXs, fromCol);
            if (actualRankGap + 0.0001 < requiredRankGap)
            {
                throw new WorkflowLayoutFeedback(new JsonObject
                {
                    ["kind"] = "rank-gap-minimum", ["fromCol"] = fromCol, ["toCol"] = toCol, ["minimum"] = Math.Ceiling(requiredRankGap * 1000) / 1000,
                    ["edge"] = edge["id"]?.DeepClone(), ["from"] = edge["from"]?.DeepClone(), ["to"] = edge["to"]?.DeepClone(),
                    ["attemptedCandidateFamilies"] = families, ["candidateCount"] = rawCandidates.Count,
                });
            }
        }
        if (!StrictEquals(Lane(from), Lane(to)) && layout.LaneGap < 32)
        {
            throw new WorkflowLayoutFeedback(new JsonObject
            {
                ["kind"] = "lane-gap-minimum", ["minimum"] = 32,
                ["edge"] = edge["id"]?.DeepClone(), ["from"] = edge["from"]?.DeepClone(), ["to"] = edge["to"]?.DeepClone(),
                ["attemptedCandidateFamilies"] = families, ["candidateCount"] = rawCandidates.Count,
            });
        }
        var message = $"Workflow edge \"{WorkflowEdgeName(edge)}\" has no feasible readable-v2 automatic route.";
        throw ctx.Diagnostics.ThrowDiagnosticError(message, [new Diagnostic("workflow/solver-budget-exhausted", Severity.Error, message,
            new JsonObject { ["diagramType"] = "workflow", ["edge"] = edge["id"]?.DeepClone(), ["from"] = edge["from"]?.DeepClone(), ["to"] = edge["to"]?.DeepClone() },
            new JsonObject { ["attemptedCandidateFamilies"] = families, ["candidateCount"] = rawCandidates.Count },
            [], null)]);
    }

    // ---------------------------------------------------------------- K5: ports, endpoint repairs, detours, free space (:4470-4691)
    // automaticPortClearance: whether a port point keeps clear of the routed endpoints on this face.
    Func<Pt, bool> AutomaticPortClearance(JsonObject edge, Box node, string side)
    {
        var axis = side is "left" or "right" ? 1 : 0;
        var center = Geometry.Anchor(node, side);
        // A dot can use one track pitch. Reserving the full arrowhead slot
        // for it can exhaust a short face and force two ports only 7px apart.
        var minimum = layout.AutomaticSpacing && StrictEquals(node.Id, edge["from"]) ? TrackPitch : 16;
        var occupied = new List<(double Coordinate, double Clearance)>();
        foreach (var (other, routed) in nodeRoutes.Get(node.Id)?.Entries ?? [])
        {
            foreach (var endpoint in (string[])["from", "to"])
            {
                if (!StrictEquals(other[endpoint], node.Id)) continue;
                var point = endpoint == "from" ? routed.Points[0] : routed.Points[^1];
                var ownWidth = StrokeWidth(edge);
                var otherWidth = StrokeWidth(other);
                if (Math.Abs(Ax(point, 1 - axis) - Ax(center, 1 - axis)) < 0.0001)
                    occupied.Add((Ax(point, axis), Math.Max(minimum, 3.5 * (ownWidth + otherWidth))));
            }
        }
        return point => occupied.All(entry => Math.Abs(entry.Coordinate - Ax(point, axis)) >= entry.Clearance - 0.0001);
    }

    // automaticPortCandidates. The fork retry (reverseSourcePorts) also slides ports of edges that
    // are not independent. The probe walk keeps the port's NextProbeOffset (PERF-003 deviation, archify#1072).
    List<Pt> AutomaticPortCandidates(JsonObject edge, Box node, string side, Pt preferred, Box counterpart)
    {
        var independent = IndependentAutomaticRoute(edge);
        if ((!independent && !layoutFeedback.ReverseSourcePorts.Truthy())
            || !IsReadableAutomaticRoute(edge) || edge["labelAt"].Truthy()) return [preferred];
        var Clear = AutomaticPortClearance(edge, node, side);
        if (Clear(preferred)) return [preferred];
        var verticalSide = side is "left" or "right";
        var axis = verticalSide ? 1 : 0;
        var center = Geometry.Anchor(node, side);
        var candidates = new List<Pt>();
        var extent = verticalSide ? node.Height : node.Width;
        var departs = layout.AutomaticSpacing && StrictEquals(node.Id, edge["from"]);
        var recovery = edge.Str("role") == "error" && (layoutFeedback.JoinProbe?.RecoveryJoins is not null || layoutFeedback.JoinProbe?.SharedDrops is not null);
        // A descending branch can leave beside an incoming arrow. Use the
        // corner allowance for a dot so the two tracks can sit a full pitch apart.
        var drop = !SameLane(node, counterpart) && node.Cy < counterpart.Cy;
        var cornerGutter = !departs || !verticalSide ? 16 : recovery || drop ? HardRouteRhythm.Endpoint : TrackPitch;
        var limit = extent / 2 - cornerGutter;
        var direction = (verticalSide ? counterpart.Cy : counterpart.Cx) >= Ax(center, axis) ? 1 : -1;
        void TryOffset(double offset)
        {
            foreach (var sign in (int[])[direction, -direction])
            {
                var point = Shift(center, axis, sign * offset);
                if (Clear(point) && !candidates.Any(candidate => Ax(candidate, axis) == Ax(point, axis))) candidates.Add(point);
            }
        }
        // A 12px step skips the first 16px slot beside a straight arrival.
        // Two reciprocal turns need both slots on the same half of the face.
        var pitch = ParallelTracks && !verticalSide ? HardRouteRhythm.Interior : TrackPitch;
        for (double offset = 0; offset <= limit; offset = NextProbeOffset(Ax(center, axis), offset, limit, pitch))
        {
            TryOffset(offset);
            // Space a departure away from the incoming arrow. On a wide face
            // leave the middle tracks for the handoff and its label. Fall back
            // to the ordinary slots if the wider pair is occupied.
            if (offset == 0 && departs && limit > TrackPitch) TryOffset(Math.Min(limit, verticalSide ? HardRouteRhythm.Interior : 3 * TrackPitch));
            if (candidates.Count >= 2) return candidates[..2];
        }
        // A late change of side can stack arrows on a short face.
        // Try one full slot either side, clear of the rounded corners.
        if (candidates.Count == 0 && layout.AutomaticSpacing && independent && verticalSide
            && StrictEquals(node.Id, edge["to"]) && extent / 2 >= HardRouteRhythm.Interior + HardRouteRhythm.Endpoint)
        {
            var straightArrival = (nodeRoutes.Get(node.Id)?.Entries ?? []).Any(entry =>
                StrictEquals(node.Id, entry.Key["to"]) && entry.Value.Points.Count == 2 && SameLane(NodeOf(entry.Key["from"])!, node));
            if (edge.Str("role") == "error" || straightArrival) TryOffset(HardRouteRhythm.Interior);
        }
        // A clear slot can lie entirely between the last pitch and the corner gutter.
        if (layoutFeedback.PortProbe is { } probe && candidates.Count == 0 && limit > 0 && limit % TrackPitch != 0
            && independent && !Geometry.HasAuthoredLabelPlacement(edge))
        {
            TryOffset(limit);
            if (candidates.Count > 0) probe.Used = true;
        }
        return candidates.Count > 0 ? candidates : [preferred];
    }

    // The next offset of AutomaticPortCandidates' probe walk (upstream `offset += pitch`). On a node around 1e17 wide and up,
    // `center ± offset` rounds back to the same double for many steps; such a step tests the same two points as the step before,
    // so it cannot change the result. Upstream walks them one by one (1e25: seconds, 1e30: never ends, archify#1072); the port
    // jumps to the first later multiple of the pitch whose rounded probe points differ (PERF-003). `fl(center + s·o)` is monotone in o,
    // so the first moving step is found by doubling, then bisection. Returns a value above `limit` when no step up to it moves.
    internal static double NextProbeOffset(double center, double offset, double limit, double pitch = TrackPitch)
    {
        // Defensive: the pre-routing gate (`workflow/non-finite-node-geometry`) keeps non-finite geometry out of the walk. A NaN or
        // infinite centre gives the same probe point at every finite offset, and nothing follows an infinite offset: no later
        // step can add a candidate, so the walk ends here. NaN ends the loop whatever the bound, +Infinity included.
        if (!double.IsFinite(center) || !double.IsFinite(offset)) return double.NaN;
        var next = offset + pitch;
        var plus = center + offset;
        var minus = center - offset;
        bool Moves(double o) => center + o != plus || center - o != minus;
        if (next > limit || Moves(next)) return next;
        double lo = next, step = 2 * pitch, hi = lo + step;
        while (hi <= limit && !Moves(hi)) { lo = hi; step *= 2; hi = lo + step; }
        if (!Moves(hi)) return hi;   // past the bound: the walk ends
        while (hi - lo > pitch)
        {
            var mid = lo + pitch * Math.Floor((hi - lo) / (2 * pitch));
            if (mid == lo || mid == hi) break;   // adjacent doubles more than a pitch apart (offsets past 2^55)
            if (Moves(mid)) hi = mid; else lo = mid;
        }
        return hi;
    }

    List<Plan> AutomaticEndpointRepairs(JsonObject edge, Plan selected, Box from, Box to, string naturalFromSide, string naturalToSide, bool narrowSlots = false)
    {
        if (!IndependentAutomaticRoute(edge)
            || HasAny(edge, "labelSegment", "bias")
            || selected.Cost.ProperCrossingCount != 0
            || (!WorkflowModel.Truthy(selected.Cost.SharedCorridorPx) && !WorkflowModel.Truthy(selected.Cost.UnrelatedBendContactCount))
            || selected.Points.Count < 3) return [];
        List<CorridorHit> CorridorHits(List<Pt> points)
        {
            var hits = new List<CorridorHit>();
            foreach (var (relation, routed) in pathCache.Entries.ToList())
            {
                hits.AddRange(Geometry.CollectAmbiguousCorridors([new RoutedRelation(points, edge), new RoutedRelation(routed.Points, relation)],
                    workflow.Auto ? 0 : 8, includeSharedEndpoints: (_, _) => true, allowShortWorkflowTrunks: !workflow.Auto));
            }
            return hits;
        }
        var originalHits = CorridorHits(selected.Points);
        var originalNeighbours = originalHits.Select(hit => hit.Right.Relation).ToList();
        var contacts = new List<Pt>();
        if (WorkflowModel.Truthy(selected.Cost.UnrelatedBendContactCount))
        {
            foreach (var (other, routed) in pathCache.Entries.ToList())
                if (!SharesEndpoint(edge, other)) contacts.AddRange(Geometry.PolylineBendContacts(selected.Points, routed.Points));
        }
        var ownArrow = ArrowRelation(edge);
        var incoming = (nodeRoutes.Get(IdKey(edge["to"]))?.Entries ?? []).Select(entry => new RoutedRelation(entry.Value.Points, ArrowRelation(entry.Key))).ToList();
        var repairs = new List<Plan>();
        foreach (var endpoint in (string[])["from", "to"])
        {
            var first = endpoint == "from";
            var endpointIndex = first ? 0 : selected.Points.Count - 1;
            var segmentIndex = first ? 0 : selected.Points.Count - 2;
            var corner = selected.Points[first ? 1 : selected.Points.Count - 2];
            var touchingCorner = contacts.Any(point => Js.Hypot(point.X - corner.X, point.Y - corner.Y) <= 0.0001);
            if (!touchingCorner && !originalHits.Any(hit => hit.LeftSegment == segmentIndex)) continue;
            var node = first ? from : to;
            var side = first ? selected.FromSide : selected.ToSide;
            var axis = side is "left" or "right" ? 1 : 0;
            var minimum = (axis == 1 ? node.Y : node.X) + 16;
            var maximum = (axis == 1 ? node.Y + node.Height : node.X + node.Width) - 16;
            // Keep the side, its perpendicular stub, and the existing corner gutter.
            // Small slides can separate source strokes or a source from an arrow even
            // when the normal 12px port-spread step cannot fit on a 52px node side.
            var offsets = new List<double> { -8, 8, -10, 10 };
            if (narrowSlots)
            {
                var ownFootprint = (first ? 0.5 : 3.5) * StrokeWidth(edge);
                var slots = new List<(double Start, double End)> { (minimum, maximum) };
                foreach (var (relation, routed) in nodeRoutes.Get(node.Id)?.Entries ?? [])
                {
                    foreach (var otherEndpoint in (string[])["from", "to"])
                    {
                        if (!StrictEquals(relation[otherEndpoint], node.Id)) continue;
                        var point = otherEndpoint == "from" ? routed.Points[0] : routed.Points[^1];
                        if (Math.Abs(Ax(point, 1 - axis) - Ax(selected.Points[endpointIndex], 1 - axis)) > 0.0001) continue;
                        var radius = ownFootprint + (otherEndpoint == "from" ? 0.5 : 3.5) * StrokeWidth(relation);
                        var low = Ax(point, axis) - radius;
                        var high = Ax(point, axis) + radius;
                        var next = new List<(double Start, double End)>();
                        foreach (var slot in slots)
                        {
                            if (high <= slot.Start || low >= slot.End) { next.Add(slot); continue; }
                            if (Math.Min(slot.End, low) > slot.Start) next.Add((slot.Start, Math.Min(slot.End, low)));
                            if (slot.End > Math.Max(slot.Start, high)) next.Add((Math.Max(slot.Start, high), slot.End));
                        }
                        slots = next;
                    }
                }
                var slotOffsets = slots.Select(slot => (slot.Start + slot.End) / 2 - Ax(selected.Points[endpointIndex], axis)).ToList();
                Js.Sort(slotOffsets, (a, b) => Js.Or(Math.Abs(a) - Math.Abs(b), a - b));
                offsets.AddRange(slotOffsets.Take(4));
            }
            foreach (var offset in offsets)
            {
                var points = new List<Pt>(selected.Points);
                points[endpointIndex] = Shift(points[endpointIndex], axis, offset);
                var cornerIndex = first ? 1 : points.Count - 2;
                points[cornerIndex] = Shift(points[cornerIndex], axis, offset);
                if (Ax(points[endpointIndex], axis) < minimum || Ax(points[endpointIndex], axis) > maximum) continue;
                var endpointFootprint = (first ? 0.5 : 3.5) * StrokeWidth(edge);
                var clearPort = (nodeRoutes.Get(node.Id)?.Entries ?? []).All(entry => ((string[])["from", "to"]).All(otherEndpoint =>
                {
                    if (!StrictEquals(entry.Key[otherEndpoint], node.Id)) return true;
                    var point = otherEndpoint == "from" ? entry.Value.Points[0] : entry.Value.Points[^1];
                    if (Math.Abs(Ax(point, 1 - axis) - Ax(points[endpointIndex], 1 - axis)) > 0.0001) return true;
                    var otherFootprint = (otherEndpoint == "from" ? 0.5 : 3.5) * StrokeWidth(entry.Key);
                    return Math.Abs(Ax(point, axis) - Ax(points[endpointIndex], axis)) + 0.0001 >= endpointFootprint + otherFootprint;
                }));
                if (!clearPort) continue;
                if (!ReadableCandidateIsFeasible(edge, points, from, to, selected.FromSide, selected.ToSide)) continue;
                var cost = ReadableCandidateCost(edge, points, selected.Cost.StableCandidateOrdinal, naturalFromSide, naturalToSide);
                if (cost.ProperCrossingCount != 0
                    || cost.UnrelatedBendContactCount > selected.Cost.UnrelatedBendContactCount
                    || cost.SharedCorridorPx > selected.Cost.SharedCorridorPx
                    || (cost.SharedCorridorPx == selected.Cost.SharedCorridorPx && cost.UnrelatedBendContactCount == selected.Cost.UnrelatedBendContactCount)) continue;
                if (CorridorHits(points).Any(hit => !originalNeighbours.Any(neighbour => ReferenceEquals(neighbour, hit.Right.Relation)))) continue;
                if (Geometry.CollectArrowheadCollisions([new RoutedRelation(points, ownArrow), .. incoming], allowShortWorkflowTrunks: true)
                    .Any(hit => ReferenceEquals(hit.Left.Relation, ownArrow) || ReferenceEquals(hit.Right.Relation, ownArrow))) continue;
                repairs.Add(selected.With(points, cost));
            }
        }
        return repairs;
    }

    // The fixed center/offset tracks can miss the open space beside a column.
    // Only expand a severe vertical detour: try at most 24 nearby node-side tracks,
    // preserving the existing feasibility, port and interaction checks.
    List<Plan> ReadableInternalDetourPlans(JsonObject edge, Plan selected, Box from, Box to, string naturalFromSide, string naturalToSide)
    {
        if (!IndependentAutomaticRoute(edge) || Col(from) != Col(to)) return [];
        double length = 0;
        for (var index = 1; index < selected.Points.Count; index++)
            length += Math.Abs(selected.Points[index].X - selected.Points[index - 1].X) + Math.Abs(selected.Points[index].Y - selected.Points[index - 1].Y);
        var direct = Math.Abs(to.Cx - from.Cx) + Math.Abs(to.Cy - from.Cy);
        if (length <= direct * 2 || length - direct <= 64) return [];
        var down = to.Cy > from.Cy;
        var fromSide = down ? "bottom" : "top";
        var toSide = down ? "top" : "bottom";
        var starts = AutomaticPortCandidates(edge, from, fromSide, Geometry.Anchor(from, fromSide), to);
        var ends = AutomaticPortCandidates(edge, to, toSide, Geometry.Anchor(to, toSide), from);
        var midX = (from.Cx + to.Cx) / 2;
        var lowY = Math.Min(from.Cy, to.Cy);
        var highY = Math.Max(from.Cy, to.Cy);
        var span = new Segment(new(from.Cx, from.Cy), new(to.Cx, to.Cy));
        bool Blocked(Box node) => !ReferenceEquals(node, from) && !ReferenceEquals(node, to) && Geometry.SegmentIntersectsRect(span, node);
        var canSlide = HasLabel(edge) && !fixedGeometry && !Geometry.HasAuthoredLabelPlacement(edge) && !edge.ContainsKey("bias") && nodes.Values.Any(Blocked);
        var trackSet = new JsSet<double>();
        foreach (var node in nodes.Values)
        {
            if (!(node.Y <= highY && node.Y + node.Height >= lowY)) continue;
            trackSet.Add(node.X - HardRouteRhythm.Endpoint);
            trackSet.Add(node.X + node.Width + HardRouteRhythm.Endpoint);
            if (!canSlide || !Blocked(node)) continue;
            trackSet.Add(node.X - HardRouteRhythm.Direct);
            trackSet.Add(node.X + node.Width + HardRouteRhythm.Direct);
        }
        var tracks = trackSet.Where(x => x >= layout.LaneX + 4 && x <= layout.LaneX + layout.LaneW - 4).ToList();
        Js.Sort(tracks, (a, b) => Js.Or(Math.Abs(a - midX) - Math.Abs(b - midX), a - b));
        if (tracks.Count > 24) tracks.RemoveRange(24, tracks.Count - 24);
        // A turn just past the card's bottom inset would follow the lane
        // outline. Extend the stubs into free space on inter-lane detours.
        var stub = HardRouteRhythm.Interior + (layout.AutomaticSpacing && !SameLane(from, to) ? LaneLabelGap : 0);
        var plans = new List<Plan>();
        foreach (var start in starts)
        {
            foreach (var end in ends)
            {
                foreach (var x in tracks)
                {
                    var points = Geometry.JoinRoutePoints(start, CorridorViaX(start, end, fromSide, toSide, x, stub), end);
                    if (!(canSlide ? VerticalBypassIsFeasible(edge, points, from, to, fromSide, toSide)
                        : ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide))) continue;
                    plans.Add(new Plan
                    {
                        Points = points, FromSide = fromSide, ToSide = toSide, Family = "internal-detour",
                        Cost = ReadableCandidateCost(edge, points, InternalDetourBase + plans.Count, naturalFromSide, naturalToSide),
                    });
                }
            }
        }
        return plans;
    }

    // For an aligned pair, try two tracks around the crossing route or the
    // intervening cards. Each face has at most five legal port probes.
    List<Plan> CrossingBypasses(JsonObject edge, Plan selected, Box from, Box to, string naturalFromSide, string naturalToSide)
    {
        var horizontal = from.Cy == to.Cy;
        if (fixedGeometry || (!horizontal && from.Cx != to.Cx) || !UnpinnedRoute(edge) || (selected.Points.Count < 6 && !selected.Cost.Collides)) return [];
        Pt a = new(from.Cx, from.Cy), b = new(to.Cx, to.Cy);
        var blockers = new List<Box>();
        foreach (var (other, routed) in pathCache.Entries)
        {
            if (routed.Points.Count != 2 || !ProperAxisCrossing(a, b, routed.Points[0], routed.Points[1])) continue;
            blockers.Add(NodeOf(other["from"])!);
            blockers.Add(NodeOf(other["to"])!);
        }
        var gap = HardRouteRhythm.Direct;
        if (blockers.Count == 0)
        {
            blockers.AddRange(nodes.Values.Where(node => !ReferenceEquals(node, from) && !ReferenceEquals(node, to) && Geometry.SegmentIntersectsRect(new(a, b), node)));
            if (blockers.Count == 0) return [];
            // Clear all the cards, including both endpoint stubs, without
            // overshooting into a phase heading or the next lane.
            blockers.AddRange([from, to]);
            gap = HardRouteRhythm.Interior;
        }
        (string Side, double Track)[] tracks = horizontal
            ? [("bottom", Js.MaxOf(blockers.Select(n => n.Y + n.Height)) + gap), ("top", Js.MinOf(blockers.Select(n => n.Y)) - gap)]
            : [("right", Js.MaxOf(blockers.Select(n => n.X + n.Width)) + gap), ("left", Js.MinOf(blockers.Select(n => n.X)) - gap)];
        var axis = horizontal ? 0 : 1;
        List<Pt> Slots(Box node, string side, int towards)
        {
            var center = Geometry.Anchor(node, side);
            var limit = Math.Max(0, (horizontal ? node.Width : node.Height) / 2 - HardRouteRhythm.Interior);
            var near = towards * Math.Min(2 * TrackPitch, limit);
            var offsets = new JsSet<double>();
            foreach (var offset in (double[])[0, near, -near, -limit, limit]) offsets.Add(offset);
            return [.. offsets.Select(offset => Shift(center, axis, offset)).Where(AutomaticPortClearance(edge, node, side))];
        }
        var direction = Math.Sign(Ax(b, axis) - Ax(a, axis));
        var plans = new List<Plan>();
        foreach (var (side, track) in tracks)
        {
            if (!(track < 0)) SearchTrack(side, track);
        }
        return plans;

        void SearchTrack(string side, double track)
        {
            Pt Corner(Pt point) => horizontal ? new(point.X, track) : new(track, point.Y);
            var ends = Slots(to, side, -direction);
            foreach (var start in Slots(from, side, direction))
            {
                foreach (var end in ends)
                {
                    List<Pt> points = [start, Corner(start), Corner(end), end];
                    if (!(horizontal ? ReadableCandidateIsFeasible(edge, points, from, to, side, side)
                        : VerticalBypassIsFeasible(edge, points, from, to, side, side))) continue;
                    var cost = ReadableCandidateCost(edge, points, BypassBase + plans.Count, naturalFromSide, naturalToSide);
                    if (cost.Collides) continue;
                    plans.Add(new Plan { Points = points, FromSide = side, ToSide = side, Cost = cost });
                    if (!WorkflowModel.Truthy(cost.LabelRouteClearanceDeficit) && !WorkflowModel.Truthy(cost.ParallelTrackDeficit)) return;
                }
            }
        }
    }

    // Fixed offset tracks can miss a free corridor around several occupied rows.
    // Search only after the cheaper automatic plans still collide; explicit route
    // pins, labelAt, labelSegment and bias keep their existing paths. Four side
    // pairs and explicit grid budgets bound work.
    List<Plan> ReadableFreeSpacePlans(JsonObject edge, Plan selected, Box from, Box to, string naturalFromSide, string naturalToSide)
    {
        if (!IndependentAutomaticRoute(edge) || StrictEquals(Lane(from), Lane(to))
            || HasAny(edge, "labelSegment", "bias") || !selected.Cost.Collides) return [];
        var obstacles = new List<Rect>();
        void Add(double x, double y, double width, double height, double padding) =>
            obstacles.Add(new(x - padding, y - padding, width + padding * 2, height + padding * 2));
        foreach (var node in nodes.Values) Add(node.X, node.Y, node.Width, node.Height, 8);
        SceneLabelObstacles();
        foreach (var item in obstacleGrid.Query(new GridBox(0, layout.LaneX + layout.LaneW + 64, 0, lanes.AutoHeight + 64)))
        {
            if (item.Kind is "label" or "scene")
            {
                var rect = item.Rect ?? RectOf(item.Obstacle!);
                Add(rect.X, rect.Y, rect.Width, rect.Height, 4);
            }
            else if (item.Kind == "route" && !ReferenceEquals(item.Edge, edge))
            {
                var routePoints = item.Routed!.Points;
                for (var index = 1; index < routePoints.Count; index++)
                {
                    var a = routePoints[index - 1];
                    var b = routePoints[index];
                    Add(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y), 8);
                }
            }
        }
        var down = to.Cy > from.Cy;
        Sides[] pairs = [new(down ? "bottom" : "top", down ? "top" : "bottom"), new("left", "left"), new("right", "right"), new(selected.FromSide, selected.ToSide)];
        var plans = new List<Plan>();
        var seen = new JsSet<string>();
        for (var ordinal = 0; ordinal < pairs.Length; ordinal++)
        {
            var (fromSide, toSide) = pairs[ordinal];
            var key = $"{fromSide}:{toSide}";
            if (seen.Has(key)) continue;
            seen.Add(key);
            var start = AutomaticPortCandidates(edge, from, fromSide, Geometry.Anchor(from, fromSide), to)[0];
            var end = AutomaticPortCandidates(edge, to, toSide, Geometry.Anchor(to, toSide), from)[0];
            var pairOrdinal = ordinal;
            var candidate = RouteQuality.ShortestOrthogonalGridRoute(start, end, selected.Points, obstacles, fromSide, toSide,
                new GridRouteOptions(Clearance: 0, MaximumObstacleCount: 200, EndpointStubPx: 16, MaximumGridNodes: 25600,
                    // Keep nearby coordinate candidates: coalescing can erase a whole gap.
                    // Workflow's feasibility check still rejects short or reversing segments.
                    MinimumSegmentPx: 0, BendPenaltyPx: 24,
                    Accept: points =>
                    {
                        if (!ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide)) return false;
                        var cost = ReadableCandidateCost(edge, points, FreeSpaceBase + pairOrdinal, naturalFromSide, naturalToSide);
                        return !cost.Collides && !WorkflowModel.Truthy(cost.LabelRouteClearanceDeficit);
                    }));
            if (candidate is null) continue;
            plans.Add(new Plan
            {
                Points = candidate.Points, FromSide = fromSide, ToSide = toSide, Family = "free-space",
                Cost = ReadableCandidateCost(edge, candidate.Points, FreeSpaceBase + ordinal, naturalFromSide, naturalToSide),
            });
        }
        return plans;
    }

    Plan? StackExitPlan(JsonObject edge, Box from, Box to, int index, StackExitPassage passage)
    {
        // The lowest source has the innermost rail. Each higher source turns
        // farther left and lower, arriving to the left of the occupied top ports.
        var rank = passage.Fan.ToList().IndexOf(index) + 1;
        if (rank == 0 && index != passage.Lower) return null;
        const double interior = HardRouteRhythm.Interior;
        var start = AutomaticPortCandidates(edge, from, "left", Geometry.Anchor(from, "left"), to)[0];
        var toSide = rank > 0 ? "top" : "bottom";
        List<Pt> ends = [.. AutomaticPortCandidates(edge, to, toSide, Geometry.Anchor(to, toSide), from)];
        Js.Sort(ends, (a, b) => a.X - b.X);
        var end = ends[0];
        var x = leftmostNodeEdge - interior - rank * HardRouteRhythm.Endpoint;
        var y = LaneBottom(Lane(from)) + (rank + 1) * HardRouteRhythm.Direct;
        List<Pt> points = [start, new(x, start.Y), new(x, y)];
        if (index == passage.Lower)
        {
            var far = nodes.Get(passage.Turn)!;
            var gap = (far.X + far.Width + nodes.Get(passage.Next)!.X) / 2;
            var below = Math.Max(end.Y, far.Y + far.Height) + interior;
            points.AddRange([new(gap, y), new(gap, below), new(end.X, below)]);
        }
        else points.Add(new(end.X, y));
        points.Add(end);
        return ReadableCandidateIsFeasible(edge, points, from, to, "left", toSide) ? new() { Points = points, FromSide = "left", ToSide = toSide } : null;
    }

    int ReturnRank(JsonObject edge) => layoutFeedback.ReturnFan is not { } fan || !sourceEdges.Has(edge) ? -1
        : sourceEdges.Get(edge) is var index && index == fan.NearIndex ? 0 : index == fan.FarIndex ? 1 : -1;

    // ---------------------------------------------------------------- K6: readableAutomaticRoute
    Plan ReadableAutomaticRoute(JsonObject edge, Box from, Box to, Sides primarySides, SpreadPorts? primaryPorts)
    {
        // Recovery already considered bottom clearance before expanding right.
        // Keep its fallback intact, including when a label offset is present.
        Plan Finish(Plan selected) => new()
        {
            Points = selected.Family == "outside-right-recovery" ? selected.Points
                : CenteredArch(edge, from, to, selected.Points, selected.FromSide, selected.ToSide)
                    ?? LowerBottomBypass(edge, from, to, selected.Points, selected.FromSide, selected.ToSide, selected.Cost) ?? selected.Points,
            FromSide = selected.FromSide, ToSide = selected.ToSide,
            Crowded = selected.Cost is { } cost && (cost.ParallelTrackDeficit > 0 || cost.LaneEscapePx > 0),
        };
        var rank = ReturnRank(edge);
        if (rank >= 0)
        {
            var side = layoutFeedback.ReturnFan!.Side;
            var points = WorkflowReturnFan.NestedReturnPoints(from, to, primaryPorts?.From, primaryPorts?.To, side, rank, nodes);
            if (ReadableCandidateIsFeasible(edge, points, from, to, "bottom", side)) return new() { Points = points, FromSide = "bottom", ToSide = side };
        }
        var passage = layoutFeedback.Passage;
        var index = sourceEdges.Has(edge) ? sourceEdges.Get(edge) : -1;
        if (passage is not null && StackExitPlan(edge, from, to, index, passage) is { } exit) return Finish(exit);
        var authoredFrom = AuthoredSide(edge, "fromSide");
        var authoredTo = AuthoredSide(edge, "toSide");
        var sidePairs = new List<Sides> { primarySides };
        foreach (var fromSide in authoredFrom is not null ? [authoredFrom] : SideOrder)
            foreach (var toSide in authoredTo is not null ? [authoredTo] : SideOrder)
                sidePairs.Add(new(fromSide, toSide));

        var naturalFromSide = authoredFrom ?? Geometry.LegacyDefaultFromSide(from, to);
        var naturalToSide = authoredTo ?? Geometry.LegacyDefaultToSide(from, to);
        var seen = new JsSet<string>();
        var plans = new List<Plan>();
        var feedback = new List<(WorkflowLayoutFeedback Error, int PairOrdinal)>();
        Exception? firstFailure = null;
        // Spreading ports for provisional sides can offset an otherwise clear
        // facing pair. Keep the aligned route in the same feasibility/cost contest.
        // Error and return roles do not imply a detour when that corridor is clear.
        var alignedStart = AutomaticPortCandidates(edge, from, naturalFromSide, Geometry.Anchor(from, naturalFromSide), to)[0];
        var alignedEnd = AutomaticPortCandidates(edge, to, naturalToSide, Geometry.Anchor(to, naturalToSide), from)[0];
        List<Pt> alignedPoints = [alignedStart, alignedEnd];
        if (!edge["fromSide"].Truthy() && !edge["toSide"].Truthy() && !edge["labelAt"].Truthy()
            && ReadableCandidateIsFeasible(edge, alignedPoints, from, to, naturalFromSide, naturalToSide))
        {
            plans.Add(new Plan
            {
                Family = "aligned-facing", Points = alignedPoints, FromSide = naturalFromSide, ToSide = naturalToSide,
                Cost = ReadableCandidateCost(edge, alignedPoints, -1, naturalFromSide, naturalToSide),
            });
        }
        foreach (var candidateSides in sidePairs)
        {
            if (authoredFrom is not null && candidateSides.FromSide != authoredFrom) continue;
            if (authoredTo is not null && candidateSides.ToSide != authoredTo) continue;
            var key = $"{candidateSides.FromSide}:{candidateSides.ToSide}";
            if (seen.Has(key)) continue;
            var pairOrdinal = seen.Count;
            seen.Add(key);
            var primary = pairOrdinal == 0;
            // On a nested return, a straight arrival shares its destination with
            // the returning arrows. Align the source only if its actual slot is free.
            var followTarget = layoutFeedback.ReturnFan is not null && primary && primaryPorts?.To is not null && SameLane(from, to)
                && IndependentAutomaticRoute(edge) && !Geometry.HasAuthoredLabelPlacement(edge);
            var ports = followTarget ? new SpreadPorts { To = primaryPorts!.To } : primaryPorts;
            var preferredStart = ports?.From is { } portFrom && primary ? portFrom : Geometry.Anchor(from, candidateSides.FromSide);
            var preferredEnd = primaryPorts?.To is { } portTo && primary ? portTo : Geometry.Anchor(to, candidateSides.ToSide);
            // A side pin selects a face, not its midpoint. Keep the shared slot
            // and let the free end meet it instead of detouring around a tiny offset.
            if (primary && ports is not null && !Geometry.HasAuthoredLabelPlacement(edge) && !fixedGeometry)
            {
                var (fromSide, toSide) = candidateSides;
                // The aligned pair is new arrays upstream, also where the coordinates stay the same: `accept` tells.
                var moved = false;
                var aligned = Geometry.AlignAutomaticFacingPorts(edge, from, to, preferredStart, preferredEnd, fromSide, toSide, ports,
                    accept: pair => moved = ports.From is not null ? AutomaticPortClearance(edge, to, toSide)(pair[1]) : AutomaticPortClearance(edge, from, fromSide)(pair[0]));
                List<Pt> points = [aligned.Start, aligned.End];
                if (moved && ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide))
                {
                    var cost = ReadableCandidateCost(edge, points, -1, naturalFromSide, naturalToSide);
                    // On a conflict retry, don't let a centred straight line reclaim
                    // another arrival's space. Prefer the spread target when the free
                    // source can follow it without losing any higher-priority clearance.
                    if (layoutFeedback.RouteFirst is { Count: > 0 } && ports.To is not null && ports.From is null
                        && plans.LastOrDefault() is { Family: "aligned-facing" } centered
                        && CompareCost(cost.WithoutPortDisplacement(), centered.Cost) <= 0) plans.RemoveAt(plans.Count - 1);
                    plans.Add(new Plan { Family = "aligned-facing", Points = points, FromSide = fromSide, ToSide = toSide, Cost = cost });
                }
            }
            var starts = AutomaticPortCandidates(edge, from, candidateSides.FromSide, preferredStart, to);
            var ends = AutomaticPortCandidates(edge, to, candidateSides.ToSide, preferredEnd, from);
            var start = starts[0];
            var end = ends[0];
            var planned = ReadableAutomaticCandidateSet(edge, from, to, start, end, candidateSides.FromSide, candidateSides.ToSide,
                pairOrdinal * SidePairStride, naturalFromSide, naturalToSide);
            plans.AddRange(planned.Candidates);
            var portOrdinal = 0;
            for (var i = 0; i < starts.Count; i++)
            {
                for (var j = 0; j < ends.Count; j++)
                {
                    // `alternativeStart === start && alternativeEnd === end`: index identity (R9).
                    if (i == 0 && j == 0) continue;
                    portOrdinal += 1;
                    var alternativeStart = starts[i];
                    var alternativeEnd = ends[j];
                    var alternative = ReadableAutomaticCandidateSet(edge, from, to, alternativeStart, alternativeEnd,
                        candidateSides.FromSide, candidateSides.ToSide, pairOrdinal * SidePairStride + portOrdinal * PortStride, naturalFromSide, naturalToSide);
                    plans.AddRange(alternative.Candidates);
                    if (alternative.Candidates.Count > 0) continue;
                    try
                    {
                        var via = ctx.Diagnostics.WithRecordingSuppressed(() => ReadableAutomaticVia(
                            edge, from, to, alternativeStart, alternativeEnd, candidateSides.FromSide, candidateSides.ToSide));
                        var points = Geometry.JoinRoutePoints(alternativeStart, via, alternativeEnd);
                        plans.Add(new Plan
                        {
                            Family = "outside-right-recovery", Points = points, FromSide = candidateSides.FromSide, ToSide = candidateSides.ToSide,
                            Cost = ReadableCandidateCost(edge, points, pairOrdinal * SidePairStride + portOrdinal * PortStride + 6, naturalFromSide, naturalToSide),
                        });
                    }
                    // R10: every non-feedback error, a C# bug included, is a candidate failure here (:4784-4787).
                    catch (WorkflowLayoutFeedback error)
                    {
                        feedback.Add((error, pairOrdinal));
                    }
                    catch (Exception error)
                    {
                        firstFailure ??= error;
                    }
                }
            }
            if (planned.Candidates.Count > 0) continue;
            try
            {
                var expandedVia = ctx.Diagnostics.WithRecordingSuppressed(() => ReadableAutomaticVia(
                    edge, from, to, start, end, candidateSides.FromSide, candidateSides.ToSide));
                var expandedPoints = Geometry.JoinRoutePoints(start, expandedVia, end);
                var outsideRightOrdinal = planned.RawCandidates.FindIndex(candidate => candidate.Family == "outside-right");
                var ordinal = pairOrdinal * SidePairStride + Math.Max(0, outsideRightOrdinal);
                plans.Add(new Plan
                {
                    Family = "outside-right-recovery", Points = expandedPoints, FromSide = candidateSides.FromSide, ToSide = candidateSides.ToSide,
                    Cost = ReadableCandidateCost(edge, expandedPoints, ordinal, naturalFromSide, naturalToSide),
                });
            }
            catch (WorkflowLayoutFeedback error)
            {
                feedback.Add((error, pairOrdinal));
            }
            catch (Exception error)
            {
                firstFailure ??= error;
            }
        }

        Js.Sort(plans, (left, right) => CompareCost(left.Cost, right.Cost));
        if (plans.Count > 0)
        {
            // Before paying for a long outside detour, try the existing bounded port
            // slides on up to four otherwise viable plans with a false bend junction.
            // Pins never enter this repair; every slide keeps route and label checks.
            var touchingPlans = plans.Where(plan => WorkflowModel.Truthy(plan.Cost.UnrelatedBendContactCount) && !WorkflowModel.Truthy(plan.Cost.ProperCrossingCount)).Take(4).ToList();
            foreach (var plan in touchingPlans) plans.AddRange(AutomaticEndpointRepairs(edge, plan, from, to, naturalFromSide, naturalToSide));
            Js.Sort(plans, (left, right) => CompareCost(left.Cost, right.Cost));
            plans.AddRange(ReadableInternalDetourPlans(edge, plans[0], from, to, naturalFromSide, naturalToSide));
            Js.Sort(plans, (a, b) => CompareCost(a.Cost, b.Cost));
            var endpointRepairs = AutomaticEndpointRepairs(edge, plans[0], from, to, naturalFromSide, naturalToSide);
            // `String(point) === String(other)` (workflow-routing.mjs:1046): "x,y" in JS number text, so NaN matches NaN.
            static string PointText(Pt point) => $"{N(point.X)},{N(point.Y)}";
            var repairSeeds = plans[0].Cost.SharedCorridorPx > 0
                ? plans.Where((plan, index) => plans.FindIndex(other => other.FromSide == plan.FromSide && other.ToSide == plan.ToSide
                    && PointText(other.Points[0]) == PointText(plan.Points[0]) && PointText(other.Points[^1]) == PointText(plan.Points[^1])) == index).Take(8).ToList()
                : [];
            // A crowded fan-out can exhaust the fixed corridor coordinates even with
            // distinct ports. Repair only interior segments of this automatic route;
            // One pass over at most eight seeds and six offsets bounds the search.
            // The 8px step clears a short reversed entry without moving the endpoint.
            foreach (var selected in repairSeeds)
            {
                if (selected.Cost.SharedCorridorPx == 0) continue;
                var alternatives = new List<Plan>();
                for (var segment = 1; segment < selected.Points.Count - 2; segment++)
                {
                    var a = selected.Points[segment];
                    var b = selected.Points[segment + 1];
                    var axis = a.X == b.X ? 0 : 1;
                    foreach (var offset in (double[])[-8, 8, -16, 16, -32, 32])
                    {
                        var points = new List<Pt>(selected.Points);
                        points[segment] = Shift(points[segment], axis, offset);
                        points[segment + 1] = Shift(points[segment + 1], axis, offset);
                        if (!ReadableCandidateIsFeasible(edge, points, from, to, selected.FromSide, selected.ToSide)) continue;
                        var cost = ReadableCandidateCost(edge, points, selected.Cost.StableCandidateOrdinal, naturalFromSide, naturalToSide);
                        if (CompareCost(cost, selected.Cost) < 0) alternatives.Add(selected.With(points, cost));
                    }
                }
                Js.Sort(alternatives, (a, b) => CompareCost(a.Cost, b.Cost));
                if (alternatives.Count > 0) plans.Add(alternatives[0]);
            }
            plans.AddRange(endpointRepairs);
            Js.Sort(plans, (a, b) => CompareCost(a.Cost, b.Cost));
            // A corner repair can expose a usable port slot that the original route
            // could not reach. Try at most four measured gaps per endpoint, retaining
            // stroke/arrow footprints and every route/label feasibility check.
            if (plans[0].Cost.SharedCorridorPx > 0)
            {
                plans.AddRange(AutomaticEndpointRepairs(edge, plans[0], from, to, naturalFromSide, naturalToSide, true));
                Js.Sort(plans, (a, b) => CompareCost(a.Cost, b.Cost));
            }
            var bypasses = CrossingBypasses(edge, plans[0], from, to, naturalFromSide, naturalToSide);
            plans.AddRange(bypasses);
            Js.Sort(plans, (a, b) => CompareCost(a.Cost, b.Cost));
            plans.AddRange(ReadableFreeSpacePlans(edge, plans[0], from, to, naturalFromSide, naturalToSide));
            Js.Sort(plans, (a, b) => CompareCost(a.Cost, b.Cost));
            // A departure between the fan's sources would cut across its left rails.
            // Use the best existing wrap on the opposite side for this retry.
            if (passage is not null && passage.Outer.Contains(index)
                && plans.FirstOrDefault(plan => plan is { FromSide: "right", ToSide: "bottom" }) is { } wrap) return Finish(wrap);
            var best = plans[0];
            // A same-column cross-lane route that bends three or more times also tries a straight vertical inside both nodes'
            // shared span. `new Set([from.cx, to.cx, low, high])`: ordered, de-duplicated.
            if (IndependentAutomaticRoute(edge) && best.Points.Count > 4 && !SameLane(from, to)
                && StrictEquals(from.Source["col"], to.Source["col"]) && !HasAny(edge, "labelSegment", "bias"))
            {
                var low = Math.Max(from.X, to.X) + 16;
                var high = Math.Min(from.X + from.Width, to.X + to.Width) - 16;
                var down = to.Cy > from.Cy;
                var fromSide = down ? "bottom" : "top";
                var toSide = down ? "top" : "bottom";
                var startY = Geometry.Anchor(from, fromSide).Y;
                var endY = Geometry.Anchor(to, toSide).Y;
                var clearsSourcePort = AutomaticPortClearance(edge, from, fromSide);
                var clearsTargetPort = AutomaticPortClearance(edge, to, toSide);
                var xs = new JsSet<double>();
                foreach (var x in (double[])[from.Cx, to.Cx, low, high]) xs.Add(x);
                foreach (var x in xs)
                {
                    if (x < low || x > high) continue;
                    List<Pt> points = [new(x, startY), new(x, endY)];
                    if (!clearsSourcePort(points[0]) || !clearsTargetPort(points[1])
                        || !ReadableCandidateIsFeasible(edge, points, from, to, fromSide, toSide)) continue;
                    var cost = ReadableCandidateCost(edge, points, best.Cost.StableCandidateOrdinal, naturalFromSide, naturalToSide);
                    if (CompareCost(cost, best.Cost) < 0) best = new Plan { Points = points, FromSide = fromSide, ToSide = toSide, Cost = cost };
                }
            }
            return Finish(best);
        }

        static double FeedbackPriority(WorkflowLayoutFeedback error) => error.Kind switch { "rank-gap-minimum" => 0, "lane-gap-minimum" => 1, _ => 99 };
        Js.Sort(feedback, (left, right) => Js.Or(FeedbackPriority(left.Error) - FeedbackPriority(right.Error), left.PairOrdinal - right.PairOrdinal));
        if (feedback.Count > 0) throw feedback[0].Error;
        List<string> authoredSideFields = [.. authoredFrom is not null ? ["fromSide"] : Array.Empty<string>(), .. authoredTo is not null ? ["toSide"] : Array.Empty<string>()];
        if (authoredSideFields.Count > 0) throw AuthoredSideRouteConflict(edge, from, to, primarySides, primaryPorts, authoredSideFields, firstFailure);
        if (firstFailure is not null) throw firstFailure;
        throw new InvalidOperationException("readable-v2 automatic route enumeration produced no result");
    }

    // ---------------------------------------------------------------- the caption pass over the committed routes
    JsMap<JsonObject, Pt>? settledSlides;

    void SettleLabelSlides()
    {
        if (layout.Channels is not null) return;
        var chosen = new JsMap<JsonObject, Pt>();
        foreach (var edge in workflow.Edges)
        {
            if (!HasLabel(edge) || !Has(edge["from"]) || !Has(edge["to"]) || pathCache.Get(edge) is not { } routed) continue;
            chosen.Set(edge, WorkflowEdgeLabelPoint(edge, routed.Points));
            labelRectCache.Delete(routed);
        }
        foreach (var edge in chosen.Keys.ToList()) chosen.Set(edge, WorkflowEdgeLabelPoint(edge, pathCache.Get(edge)!.Points, true, chosen));
        settledSlides = chosen;
        if (!fixedGeometry) SimplifyLaneChanges(chosen);
        if (chosen.Count > 0 && !workflow.Meta["viewBox"].Truthy()) ClearLabelObstacles(chosen);
    }

    // Wait until every other edge has a route. Taking a shorter turn during
    // initial placement can force a later edge to go around a whole lane.
    void SimplifyLaneChanges(JsMap<JsonObject, Pt> chosen)
    {
        foreach (var edge in pathCache.Keys.ToList())
        {
            var points = pathCache.Get(edge)!.Points;
            if (points.Count != 6 || !IndependentAutomaticRoute(edge) || HasAny(edge, "labelSegment", "bias")) continue;
            Pt start = points[0], first = points[1], last = points[4], end = points[5];
            // Two horizontal steps with no reversal on either axis. Keep return
            // paths and detours around obstacles out of this pass.
            if (start.X != first.X || end.X != last.X) continue;
            double dx = end.X - start.X, dy = end.Y - start.Y;
            if (!WorkflowModel.Truthy(dx) || !WorkflowModel.Truthy(dy) || Enumerable.Range(1, 5).Any(i =>
                (points[i].X - points[i - 1].X) * dx < 0 || (points[i].Y - points[i - 1].Y) * dy < 0)) continue;

            // The routing grid contains the old path and pre-slide captions. Use
            // the actual positions of the other paths and their settled captions.
            var grid = NodeGrid();
            foreach (var (other, routed) in pathCache.Entries.ToList())
            {
                if (ReferenceEquals(other, edge)) continue;
                var index = edgeIndexByEdge.Get(other);
                IndexRoute(grid, other, routed, index, LabelRectFor(other, index) is { } label ? (Rect?)(Rect)label : null);
            }
            var sides = EdgeSides(edge);
            var routing = search;
            search = new(grid);
            try
            {
                if (SingleLaneChange(edge, points, sides) is not { } simpler) continue;
                pathCache.Set(edge, new RoutedPath(Geometry.PolylinePath(simpler), simpler));
                if (HasLabel(edge)) chosen.Set(edge, WorkflowEdgeLabelPoint(edge, simpler));
            }
            finally
            {
                search = routing;
            }
            if (HasLabel(edge)) LabelRectFor(edge, edgeIndexByEdge.Get(edge));
        }
    }

    // A label can clear every other route and still mask its own arrow or
    // straddle a lane outline. Once all paths are known, keep them fixed.
    void ClearLabelObstacles(JsMap<JsonObject, Pt> chosen)
    {
        var labels = chosen.Keys.Select(edge => LabelRectFor(edge, edgeIndexByEdge.Get(edge))!).ToList();
        var routes = new List<LabelRoute>();
        var arrowheads = new List<LabelArrowhead>();
        foreach (var (edge, routed) in pathCache.Entries)
        {
            var index = edgeIndexByEdge.Get(edge);
            routes.Add(new(index, routed.Points));
            arrowheads.Add(new(index, Arrowhead.ChevronArrowhead(routed.Points[^1], routed.Points[^2], MarkerScaleFor(edge))));
        }
        var automatic = workflow.Auto;
        var components = nodes.Values.ToList();
        var frames = automatic || layout.Craft ? WorkflowCompositionFrames().Where(frame => frame.Kind != "group").ToList() : [];
        var laneFrames = frames.Where(frame => frame.Kind == "lane").ToList();
        var gap = layout.Craft ? 4 : LaneLabelGap;
        bool CoversFrame(LabelRect rect) => frames.Any(frame => Geometry.RectsOverlap(rect, RectOf(frame), gap)
            && (rect.X < frame.X + gap || rect.Y < frame.Y + gap
                || rect.X + rect.Width > frame.X + frame.Width - gap || rect.Y + rect.Height > frame.Y + frame.Height - gap));
        // A pill wider than its horizontal run can mask the vertical leg
        // just as it rounds the corner. Leave centered inline pills alone.
        bool MasksTurn(LabelRect rect)
        {
            var points = pathCache.Get(rect.Relation)!.Points;
            return Enumerable.Range(1, Math.Max(0, points.Count - 2)).Any(i =>
            {
                var (x, y) = points[i];
                if (y <= rect.Y - gap || y >= rect.Y + rect.Height + gap) return false;
                var vertical = points[i - 1].X == x ? points[i - 1] : points[i + 1];
                return Geometry.SegmentIntersectsRect(new(points[i], vertical), rect);
            });
        }
        // A small overlap tolerated by validation can hide the entire run
        // from the source to its first bend. Repair it after routing.
        bool Crowded(LabelRect rect) => automatic
            ? MasksTurn(rect) || components.Any(node => Geometry.RectsOverlap(rect, node, InlineLabelInset - 0.0001))
            : layout.Craft && Geometry.RectsOverlap(rect, NodeOf(rect.Relation["from"])!) && MasksTurn(rect);
        if (!labels.Any(label => CoversFrame(label) || Crowded(label) || arrowheads.Any(entry => Arrowhead.MaskCoversArrowhead(label, entry.Marker)))) return;

        IReadOnlyList<Pt>? PreferredPositions(LabelRect label)
        {
            double lx = label.Lx!.Value, ly = label.Ly!.Value, width = label.Width, height = label.Height;
            var routeIndex = routes.FindIndex(route => route.RelationIndex == label.RelationIndex);
            var points = routes[routeIndex].Points;
            var marker = arrowheads[routeIndex].Marker;
            var ascent = ly - label.Y;
            if (layout.ColumnFrames is not null && automatic && points.Count > 2)
            {
                // In column layouts the long section between lanes is vertical.
                var positions = new List<Pt>();
                for (var i = 1; i < points.Count; i++)
                {
                    var ((startX, startY), (x, y)) = (points[i - 1], points[i]);
                    if (x == startX && Math.Abs(y - startY) >= height + 2 * gap) positions.Add(new(x, (y + startY) / 2 + ascent - height / 2));
                }
                return positions;
            }
            if ((automatic || Crowded(label)) && layout.ColumnFrames is null && (points.Count != 2 || points[0].Y != points[1].Y))
            {
                // Put a drop caption beside the shaft, centered in the nearest
                // crossed gutter. The anchor is a text baseline, not a center.
                List<Pt> inline = [], inset = [];
                var beside = new List<Pt>();
                var margin = gap + height / 2;
                void ShaftPositions(List<Pt> list, double x, double center)
                {
                    // A long condition may only fit across its own shaft.
                    var offset = width / 2 + gap;
                    var baseline = center + ascent - height / 2;
                    list.AddRange([new(x + offset, baseline), new(x - offset, baseline), new(x, baseline)]);
                }
                for (var i = 1; i < points.Count; i++)
                {
                    var ((x, y), (endX, endY)) = (points[i - 1], points[i]);
                    for (var j = 1; j < laneFrames.Count; j++)
                    {
                        var middle = (laneFrames[j - 1].Y + laneFrames[j - 1].Height + laneFrames[j].Y) / 2;
                        if (y == endY)
                        {
                            if (Math.Abs(endX - x) >= width + 16 && Math.Abs(middle - y) <= height + gap) inline.Add(new((x + endX) / 2, middle + ascent - height / 2));
                            continue;
                        }
                        if (middle < Math.Min(y, endY) || middle > Math.Max(y, endY)) continue;
                        ShaftPositions(beside, x, middle);
                    }
                    // A short gutter cannot fit the pill and both clearances.
                    // Try the first usable position inside each crossed frame,
                    // including the inset dashed outline of an exception lane.
                    if (x != endX) continue;
                    foreach (var frame in frames)
                    {
                        foreach (var center in (double[])[frame.Y + margin, frame.Y + frame.Height - margin])
                        {
                            if (center < Math.Min(y, endY) + margin || center > Math.Max(y, endY) - margin) continue;
                            ShaftPositions(inset, x, center);
                        }
                    }
                }
                double Nearest(Pt a, Pt b) => Math.Abs(a.Y - ly) - Math.Abs(b.Y - ly);
                List<Pt> near = [.. inline, .. beside];
                Js.Sort(near, Nearest);
                Js.Sort(inset, Nearest);
                return [.. near, .. inset];
            }
            // On a straight run, keep the caption centered on its original
            // side if the marker and the pill's half-pixel border fit.
            if (marker is null || points.Count != 2 || points[0].Y != points[1].Y) return null;
            var level = points[0].Y;
            var markerGap = Math.Max(8, Math.Ceiling(marker.Bounds.Height / 2 + 0.5));
            Pt above = new(lx, level - markerGap - (height - ascent)), below = new(lx, level + markerGap + ascent);
            return ly < level ? [above, below] : [below, above];
        }
        var adjusted = AutomaticLabels.PlaceAutomaticLabels(labels, routes, components,
            [.. SceneLabelObstacles().Select(RectOf), .. WorkflowLegendRects().Select(entry => entry.Rect)], viewBox,
            coversFrame: CoversFrame, requiresPlacement: Crowded, allowsPlacement: rect => !Crowded(rect), arrowheads: arrowheads, onlyProtectedEndpoints: true,
            maxOwnRouteDistance: layout.Craft ? CraftEdgeHeight : EdgeLabelHeight, ownershipMargin: 2, fallbackRing: false,
            canMove: label => IndependentAutomaticRoute(label.Relation) && !Geometry.HasAuthoredLabelPlacement(label.Relation),
            preferredPositions: PreferredPositions);
        for (var i = 0; i < adjusted.Count; i++)
        {
            var label = adjusted[i];
            if (ReferenceEquals(label, labels[i])) continue;
            chosen.Set(label.Relation, new(label.Lx!.Value, label.Ly!.Value));
            labelRectCache.Set(pathCache.Get(label.Relation)!, label);
        }
    }
}
