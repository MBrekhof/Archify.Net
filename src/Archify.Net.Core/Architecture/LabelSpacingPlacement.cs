using System.Text.Json.Nodes;

namespace Archify.Net;

// facingLabelSpacingCandidate's `{ moved, relations }`.
internal sealed record FacingLabelSpacing(JsMap<string, Box> Moved, JsSet<JsonObject> Relations);

// label-spacing-placement.mjs at v3.5.0: openBands, availableSlots, sideCardPortPreferences, facingLabelSpacingCandidate.
// labelBesideStraightShaft is in PlacementCandidates.Shared.cs.
public static partial class PlacementCandidates
{
    const double labelSpacingEndpointClearance = 14;
    const double labelSpacingFrameClearance = 2;
    const double labelSpacingEpsilon = 0.0001;

    static List<double> OpenBands(JsMap<string, Box> boxes, int axis)
    {
        var bands = new List<double>();
        var end = double.NegativeInfinity;
        var sorted = boxes.Values.ToList();
        Js.Sort(sorted, (a, b) => Pos(a, axis) - Pos(b, axis));
        foreach (var box in sorted)
        {
            if (double.IsFinite(end) && end < Pos(box, axis)) bands.Add((end + Pos(box, axis)) / 2);
            end = Math.Max(end, Pos(box, axis) + Size(box, axis));
        }
        return bands;
    }

    sealed record LabelSlot(double Start, double End, double Capacity);

    // `along`/`size` are the axis' position and size, `across`/`breadth` the other axis'.
    static List<LabelSlot> AvailableSlots(IReadOnlyList<ArchBoundary> frames, int axis, double track, double near, double far)
    {
        static double Start(Rect frame, int axis) => axis == 0 ? frame.X : frame.Y;
        static double Extent(Rect frame, int axis) => axis == 0 ? frame.Width : frame.Height;
        var borders = new List<double>();
        foreach (var frame in frames)
        {
            if (track < Start(frame, 1 - axis) || track > Start(frame, 1 - axis) + Extent(frame, 1 - axis)) continue;
            foreach (var edge in new[] { Start(frame, axis), Start(frame, axis) + Extent(frame, axis) })
                if (edge > near && edge < far) borders.Add(edge);
        }
        Js.Sort(borders, (a, b) => a - b);
        var slots = new List<LabelSlot>();
        var start = near;
        var inset = labelSpacingEndpointClearance;
        foreach (var edge in borders.Append(far))
        {
            var exitInset = edge == far ? labelSpacingEndpointClearance : labelSpacingFrameClearance;
            slots.Add(new(start, edge, edge - start - inset - exitInset));
            start = edge;
            inset = labelSpacingFrameClearance;
        }
        return slots;
    }

    sealed record IncidentLink(JsonObject Relation, Box Peer, string Endpoint);

    internal static Func<JsonObject, string, string?>? SideCardPortPreferences(ArchScene scene, JsSet<JsonObject> relations)
    {
        var boxes = scene.Boxes;
        var incident = new JsMap<string, List<IncidentLink>>();
        foreach (var route in scene.Routes)
        {
            var relation = route.Relation;
            var (from, to) = (relation.Str("from") ?? "undefined", relation.Str("to") ?? "undefined");
            if (from == to) continue;
            foreach (var (id, peer, endpoint) in new[] { (from, to, "source"), (to, from, "target") })
            {
                if (!incident.Has(id)) incident.Set(id, []);
                incident.Get(id)!.Add(new(relation, boxes.Get(peer)!, endpoint));
            }
        }
        var preferences = new JsMap<JsonObject, JsMap<string, string>>();
        void Prefer(JsonObject relation, string endpoint, string side)
        {
            if (!preferences.Has(relation)) preferences.Set(relation, new());
            preferences.Get(relation)!.Set(endpoint, side);
        }
        foreach (var relation in relations)
        {
            var from = boxes.Get(relation.Str("from") ?? "undefined")!;
            var to = boxes.Get(relation.Str("to") ?? "undefined")!;
            var facing = RoutingGeometry.FacingPortCorridor(from, to);
            if (facing?.Axis != 1) continue;
            foreach (var (side, level, toward, facingSide) in new[] { (from, to, "source", facing.FromSide), (to, from, "target", facing.ToSide) })
            {
                bool InColumn(Box peer)
                {
                    var lane = RoutingGeometry.FacingPortCorridor(level, peer);
                    return lane?.Axis == 0 && lane.Low <= lane.High;
                }
                if (!incident.Get(level.Id)!.Any(link => InColumn(link.Peer))) continue;
                var peers = incident.Get(side.Id)!.Where(link => InColumn(link.Peer)).ToList();
                if (peers.Count == 0) continue;
                var entrySide = toward == "source" ? facing.ToSide : facing.FromSide;
                Prefer(relation, toward, facingSide);
                Prefer(relation, toward == "source" ? "target" : "source", entrySide);
                // Widening the column gap changes the dominant axis. Keep links to
                // other rows on the near vertical face of the side card, with a
                // sideways approach to the chain so its vertical ports stay free.
                foreach (var (peerRelation, peer, endpoint) in peers)
                {
                    if (peer.X < side.X + side.Width && side.X < peer.X + peer.Width) continue;
                    Prefer(peerRelation, endpoint, peer.Cy < side.Cy ? "top" : "bottom");
                    Prefer(peerRelation, endpoint == "source" ? "target" : "source", entrySide);
                }
            }
        }
        if (preferences.Count > 0) return (relation, endpoint) => preferences.Get(relation)?.Get(endpoint);
        return null;
    }

    sealed record SpacingDemand(JsonObject Relation, LabelSlot Slot, double Missing);

    // Use the finished placement so rank rotation, frame attachments and
    // later placement candidates all reserve space in the same coordinates.
    internal static FacingLabelSpacing? FacingLabelSpacingCandidate(ArchScene scene, bool horizontal)
    {
        var axis = horizontal ? 0 : 1;
        var boxes = scene.Boxes;
        var byRelation = new JsMap<JsonObject, LabelRect>();
        foreach (var label in scene.Labels) byRelation.Set(label.Relation, label);
        var demands = new List<SpacingDemand>();
        foreach (var route in scene.Routes)
        {
            var relation = route.Relation;
            var label = byRelation.Get(relation);
            if (label is null || (!horizontal && LabelBesideStraightShaft(route, label))) continue;
            var from = boxes.Get(relation.Str("from") ?? "undefined")!;
            var to = boxes.Get(relation.Str("to") ?? "undefined")!;
            var corridor = RoutingGeometry.FacingPortCorridor(from, to);
            if (corridor is null || corridor.Axis != (horizontal ? 1 : 0) || corridor.High < corridor.Low) continue;
            var (first, last) = Pos(from, axis) < Pos(to, axis) ? (from, to) : (to, from);
            var near = Pos(first, axis) + Size(first, axis);
            var far = Pos(last, axis);
            var track = (corridor.Low + corridor.High) / 2;
            var length = horizontal ? label.Width : label.Height;
            var slots = AvailableSlots(scene.Titles.Boundaries, axis, track, near, far);
            Js.Sort(slots, (a, b) => b.Capacity - a.Capacity);
            var slot = slots[0];
            if (slot.Capacity >= length - labelSpacingEpsilon) continue;
            var segment = horizontal ? new Segment(new(near, track), new(far, track)) : new Segment(new(track, near), new(track, far));
            if (boxes.Values.Any(box => !ReferenceEquals(box, from) && !ReferenceEquals(box, to)
                && (Geometry.SegmentRectClearanceWithin(segment, box, 8) ?? 0) < 8)) continue;
            demands.Add(new(relation, slot, length - slot.Capacity));
        }
        if (demands.Count == 0) return null;

        // Prefer whitespace that already spans the whole placement. In a staggered
        // layout another row can straddle that space, so keep the card center order.
        // Moving later centers farther away preserves every existing card separation.
        var bands = OpenBands(boxes, axis);
        var increases = new JsMap<double, double>();
        Js.Sort(demands, (a, b) => a.Slot.End - b.Slot.End);
        foreach (var (_, (start, end, _), missing) in demands)
        {
            var remaining = missing;
            foreach (var (cut, increase) in increases.Entries)
                if (cut >= start && cut <= end) remaining -= increase;
            if (remaining <= labelSpacingEpsilon) continue;
            var inside = bands.FindLastIndex(band => band > start && band < end);
            var at = inside >= 0 ? bands[inside] : (start + end) / 2;
            increases.Set(at, (increases.Has(at) ? increases.Get(at) : 0) + remaining);
        }
        var moved = boxes.Clone();
        foreach (var (id, box) in boxes.Entries)
        {
            double shift = 0;
            foreach (var (cut, increase) in increases.Entries)
                if (Center(box, axis) >= cut) shift += increase;
            if (shift != 0 && !double.IsNaN(shift))
                moved.Set(id, horizontal ? At(box, box.X + shift, box.Y, box.Cx + shift, box.Cy) : At(box, box.X, box.Y + shift, box.Cx, box.Cy + shift));
        }
        var relations = new JsSet<JsonObject>();
        foreach (var demand in demands) relations.Add(demand.Relation);
        return new(moved, relations);
    }
}
