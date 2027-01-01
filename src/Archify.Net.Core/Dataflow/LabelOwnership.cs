using System.Text.Json.Nodes;
using static Archify.Net.DataflowCompilation;
using static Archify.Net.DataflowFields;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;

namespace Archify.Net;

// label-ownership.mjs at v3.5.0. `reflow` is always false here (no ARCHIFY_AUTOMATIC_REFLOW).
internal static class LabelOwnership
{
    // Match the 8px font floor and two 3.5px insets used by renderFlowLabel.
    static double MinimumWidth(string text) => Math.Max(34, Math.Ceiling(TextFit.ConservativeHeaderTextWidth(text, 8, bold: true) + 7));
    static bool Movable(JsonObject flow, RouteMetrics route) => route.Rect is { Lines: null }
        && string.IsNullOrEmpty(flow.Str("classification")) && ChangeMarks.ChangeEdgeLabelExtraWidth(flow) == 0 && !HasPinnedFlowGeometry(flow);

    readonly record struct Shape(IReadOnlyList<string>? Lines, double Width, double Height);

    static (LabelRect Rect, double Gap) Place(LabelRect label, double lx, double center, double gap, Shape shape)
    {
        var top = center - shape.Height / 2;
        var rect = label.Clone();
        (rect.Lines, rect.Width, rect.Height) = (shape.Lines ?? label.Lines, shape.Width, shape.Height);
        (rect.Lx, rect.Ly, rect.X, rect.Y) = (lx, top + 11, lx - shape.Width / 2, top);
        return (rect, gap);
    }

    static IEnumerable<(LabelRect Rect, double Gap)> Placements(LabelRect label, Pt from, Pt to, string part = "straight")
    {
        var (x, y, endX, endY) = (from.X, from.Y, to.X, to.Y);
        var terminal = part == "end";
        var horizontal = y == endY;
        if (!horizontal && (terminal || x != endX)) yield break;
        double cx = (x + endX) / 2, cy = (y + endY) / 2;
        var (width, height) = (label.Width, label.Height);
        var text = label.Label ?? "";
        var whole = new Shape(null, width, height);
        int[] bothSides = [-1, 1];
        if (part == "bridge")
        {
            // A crossing in the middle leaves space on either side of it.
            // Keep the label off both bends, even on a reversed connection.
            var inset = ConnectorStyle.CornerRadius + 3 + width / 2;
            if (Math.Abs(endX - x) >= 2 * inset)
            {
                foreach (var lx in new[] { Math.Min(x, endX) + inset, Math.Max(x, endX) - inset })
                    foreach (var side in bothSides) yield return Place(label, lx, cy + side * (height / 2 + 5), 5, whole);
            }
            yield break;
        }
        if (!horizontal)
        {
            foreach (var side in bothSides) yield return Place(label, cx + side * (width / 2 + 6), cy, 6, whole);
            // A nearby turn can occupy the midpoint. Slide the plate towards
            // its own shaft at the existing height before trimming spare width.
            var center = label.Y + height / 2;
            var current = Sign((label.Lx ?? double.NaN) - cx);
            if (current is 1 or -1 && center >= Math.Min(y, endY) && center <= Math.Max(y, endY))
            {
                if (center != cy) yield return Place(label, cx + current * (width / 2 + 6), center, 6, whole);
                var span = Math.Max(MinimumWidth(text), width - 4);
                if (span < width) yield return Place(label, cx + current * (span / 2 + 5), center, 5, new(null, span, height));
            }
        }
        else
        {
            double gap = terminal ? 5 : 6;
            var span = terminal ? Math.Min(width, Math.Abs(endX - x) - 8) : width;
            if (!terminal || span >= MinimumWidth(text))
            {
                foreach (var side in bothSides) yield return Place(label, cx, cy + side * (height / 2 + gap), gap, new(null, span, height));
                // Leave room for a wide chevron on short, emphasized arrows.
                if (!terminal) foreach (var side in bothSides) yield return Place(label, cx, cy + side * (height / 2 + 9), 9, whole);
            }
        }

        // A single-line plate can interrupt the shaft. Keep the departure dot,
        // a visible stretch of line and the entire chevron approach at the ends.
        const double departure = 10, approach = ConnectorStyle.CornerApproach;
        const double offset = (approach - departure) / 2;
        if (!horizontal)
        {
            if (Math.Abs(endY - y) >= height + departure + approach) yield return Place(label, cx, cy - offset * Sign(endY - y), 0, whole);
            yield break;
        }
        var available = Math.Min(width, Math.Abs(endX - x) - departure - approach);
        if (!terminal && available >= MinimumWidth(text))
            yield return Place(label, cx - offset * Sign(endX - x), cy, 0, new(null, available, height));

        // A crossing in the middle can leave a pocket on either side. Keep both
        // words and the crossing legible, even when the line is read in reverse.
        // At an elbow the free end of the plate can extend past the turn.
        // Use the same mono/proportional estimate as card text. Check the
        // whole mask against the rounded path before accepting either side.
        double LineWidth(string line) => terminal
            ? Math.Max(34, Math.Ceiling(TextFit.FitCardText(line, double.PositiveInfinity, 8, 8).Advance + 7))
            : MinimumWidth(line);
        var shapes = LabelCapacity.FlowLabelSplits(text)
            .Where(lines => lines.All(line => Js.Trim(line).Length > 1) && !LabelCapacity.StartsWithPunctuation(lines[1]))
            .Select(lines => new Shape(lines, Js.MaxOf(lines.Select(LineWidth), 0), LabelCapacity.FlowLabelSize(label.Relation, lines).Height))
            .Where(shape => shape.Width < width && shape.Width + (terminal ? 0 : 8) <= Math.Abs(endX - x)).ToList();
        Js.Sort(shapes, (a, b) => a.Width - b.Width);
        foreach (var shape in shapes.Take(2))
        {
            // Try the space between frames before borrowing a card's inset
            // for a wrapped caption beside a crossing.
            const double margin = Layout.CardInset + Layout.LabelInset;
            var fits = !terminal && HasLabelGutters() && shape.Width + 2 * margin <= Math.Abs(endX - x);
            foreach (var pad in fits ? new[] { margin, 4 } : [4])
            {
                var inset = pad + shape.Width / 2;
                foreach (var side in bothSides)
                    foreach (var lx in new[] { Math.Min(x, endX) + inset, Math.Max(x, endX) - inset })
                        yield return Place(label, lx, cy + side * (shape.Height / 2 + 4), 4, shape);
            }
        }
    }

    static IEnumerable<(LabelRect Rect, double Gap)> OwnerPlacements(RouteMetrics owner, bool bridge)
    {
        var (rect, points) = (owner.Rect!, owner.Points);
        if (points.Count == 2) return Placements(rect, points[0], points[1]);
        // On a crowded vertical track, use a free horizontal end. A caption
        // beside a bend must leave the whole rounded turn visible.
        if (points.Count == 4 && points[1].X == points[2].X)
            return Placements(rect, points[0], points[1], "end").Concat(Placements(rect, points[2], points[3], "end"));
        if (bridge && points.Count == 4 && points[1].Y == points[2].Y) return Placements(rect, points[1], points[2], "bridge");
        return [];
    }

    // Run only on the chosen routes. Moving labels during row/port selection
    // changes which paths win, sometimes introducing coincident turns.
    public static List<LabelRect> PlaceDetachedLabels(IEnumerable<JsonObject> detached, JsMap<JsonObject, RouteMetrics> routes, IReadOnlyList<Box> nodes,
        IReadOnlyList<LabelRect> labels, double[] viewBox, Channels? channels)
    {
        var placed = labels.ToList();
        List<(RouteMetrics Route, List<Segment> Raw, RouteInk Ink)>? paths = null;
        foreach (var flow in detached)
        {
            var owner = routes.Get(flow)!;
            if (!Movable(flow, owner)) continue;
            var index = placed.FindIndex(rect => ReferenceEquals(rect, owner.Rect));
            foreach (var (label, gap) in OwnerPlacements(owner, channels?.Has(flow) == true))
            {
                Rect rect = label;
                if (rect.X < 0 || rect.Y < Layout.DiagramAreaTop || rect.X + rect.Width > viewBox[0]
                    || rect.Y + rect.Height > viewBox[1] - Layout.StageBottomPad
                    || nodes.Any(node => Geometry.RectsOverlap(node, rect, 4))
                    || placed.Where((other, i) => i != index && Geometry.RectsOverlap(other, rect, 4)).Any()) continue;
                paths ??= routes.Values.Select(route => (route, Geometry.PolylineSegments(route.Points),
                    RouteProposalClearance.PrepareRouteInk(ConnectorStyle.ConnectorPathSegments(route.Points), route.Stroke, route.MarkerScale))).ToList();
                var padded = new Rect(rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2);
                var blocked = paths.Any(entry =>
                {
                    var (route, raw, ink) = entry;
                    if (Arrowhead.MaskCoversArrowhead(padded, ink.Marker)) return true;
                    var own = ReferenceEquals(route, owner);
                    if (own && owner.Points.Count == 2) return false;
                    var clearance = own ? 4 : Math.Max(gap + 2, 4 + ink.Stroke / 2);
                    return RouteCrossings.DrawnPathRectClearance(ink.Path, rect, clearance) < clearance
                        || raw.Any(segment => Clearance(segment, rect, clearance) < clearance);
                });
                if (blocked) continue;
                placed[index] = label;
                break;
            }
        }
        return placed;
    }

    // If the middle of a two-turn route splits the usable space in half, slide
    // that segment along its existing legs. Submit the label and the shift as
    // one bypass so the ordinary path, pin, ink and crossing checks still run.
    public static IEnumerable<Proposal> CaptionBypasses(IEnumerable<JsonObject> detached, JsMap<JsonObject, RouteMetrics> routes)
    {
        const double stub = ConnectorStyle.CornerRadius + ConnectorStyle.CornerApproach;
        foreach (var flow in detached)
        {
            var route = routes.Get(flow)!;
            if (route.Points.Count != 2 || !Movable(flow, route)) continue;
            Pt tail = route.Points[0], head = route.Points[1];
            var y = tail.Y;
            if (y != head.Y) continue;
            double left = Math.Min(tail.X, head.X), right = Math.Max(tail.X, head.X);
            List<Rect>? captions = null;
            List<LabelRect>? captionLabels = null;
            foreach (var (peer, other) in routes.Entries)
            {
                var points = other.Points;
                if (points.Count != 4 || HasPinnedFlowGeometry(peer)) continue;
                Pt start = points[0], end = points[3];
                double rail = points[1].X, a = points[1].Y, b = points[2].Y;
                if (rail != points[2].X || rail <= left || rail >= right || (a - y) * (b - y) >= 0
                    || (rail - start.X) * (rail - end.X) >= 0) continue;
                captionLabels ??= Placements(route.Rect!, tail, head).Select(entry => entry.Rect).Where(rect => rect.Lines is not null).ToList();
                captions ??= captionLabels.Select(rect => (Rect)rect).ToList();
                var margin = Math.Max(6, Math.Ceiling(4 + other.Stroke / 2));
                for (var i = 0; i < captions.Count; i++)
                {
                    var (rect, caption) = (captions[i], captionLabels[i]);
                    var moveRight = caption.Lx < (left + right) / 2;
                    var next = moveRight ? rect.X + rect.Width + margin : rect.X - margin;
                    if ((moveRight ? next <= rail : next >= rail) || Math.Abs(next - rail) > 2 * ConnectorStyle.CornerRadius) continue;
                    // Leave a full corner at either end and the straight arrow approach.
                    if (next < Math.Min(start.X, end.X) + stub || next > Math.Max(start.X, end.X) - stub) continue;
                    yield return new(peer, [start, new(next, a), new(next, b), end]) { Sides = other.Sides, Caption = caption };
                }
            }
        }
    }
}
