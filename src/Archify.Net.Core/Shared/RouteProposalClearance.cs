using System.Text.Json.Nodes;

namespace Archify.Net;

// prepareRouteInk's result: the drawn commands, their strokes, the prepared path and the arrowhead.
public sealed record RouteInk(IReadOnlyList<PathCommand> Segments, double Stroke, double MarkerStroke, CrossingPath Path, ArrowheadMarker? Marker);

// A label the proposed route must respect: `{ rect, belongsToRoute, mayInterrupt }`.
public sealed record RouteInkLabel(Rect Rect, bool BelongsToRoute = false, bool MayInterrupt = false);

// route-proposal-clearance.mjs at v3.3.5.
public static class RouteProposalClearance
{
    const double Epsilon = 1e-6;   // route-crossings uses 1e-9

    public static double PaintedRouteStrokeWidth(JsonObject edge, double width, bool removedOverridesEmphasis = false)
    {
        // The Viewer template's emphasis rule follows the change rules at equal
        // specificity. Class has a more specific rule for removed relationships.
        var change = edge["change"] is JsonValue c && c.TryGetValue<string>(out var text) ? text : null;
        if (edge["emphasis"] is JsonValue e && e.TryGetValue<bool>(out var emphasis) && emphasis && !(removedOverridesEmphasis && change == "removed")) return 2.4;
        return change switch { "added" or "modified" => 1.75, "removed" => 1.6, _ => width };
    }

    // `markerStroke = stroke` applies when the argument is undefined: null here.
    public static RouteInk PrepareRouteInk(IReadOnlyList<PathCommand> segments, double stroke, double? markerStroke = null) =>
        new(segments, stroke, markerStroke ?? stroke, RouteCrossings.PrepareCrossingPath(segments), Arrowhead.ArrowheadForPath(segments, markerStroke ?? stroke));

    public static bool RouteInkStaysClear(RouteInk ink, string? from, string? to, IEnumerable<Box> nodes, IEnumerable<Frame> frames,
        IEnumerable<RouteInkLabel> labels, IReadOnlyList<double>? viewBox = null, bool requireMarkerStub = true) =>
        StaysClear(ink.Segments, ink.Stroke, ink.MarkerStroke, ink.Path, ink.Marker, from, to, nodes, frames, labels, viewBox, requireMarkerStub);

    // The `{ segments, stroke, markerStroke }` form, without a prepared ink.
    public static bool RouteInkStaysClear(IReadOnlyList<PathCommand> segments, double stroke, double? markerStroke, string? from, string? to,
        IEnumerable<Box> nodes, IEnumerable<Frame> frames, IEnumerable<RouteInkLabel> labels, IReadOnlyList<double>? viewBox = null, bool requireMarkerStub = true) =>
        // Upstream tests `!segments.length` before it measures anything; an empty list has no marker either.
        segments.Count != 0 && StaysClear(segments, stroke, markerStroke ?? stroke, RouteCrossings.PrepareCrossingPath(segments),
            Arrowhead.ArrowheadForPath(segments, markerStroke ?? stroke), from, to, nodes, frames, labels, viewBox, requireMarkerStub);

    static bool StaysClear(IReadOnlyList<PathCommand> segments, double stroke, double markerStroke, CrossingPath path, ArrowheadMarker? marker,
        string? from, string? to, IEnumerable<Box> nodes, IEnumerable<Frame> frames, IEnumerable<RouteInkLabel> labels, IReadOnlyList<double>? viewBox, bool requireMarkerStub)
    {
        if (segments.Count == 0) return false;
        var first = segments[0];
        var last = segments[^1];
        if (marker is null || last.Control is not null
            || (requireMarkerStub && Js.Hypot(last.End.X - last.Start.X, last.End.Y - last.Start.Y) + Epsilon < 9 * markerStroke)) return false;

        var halfWidth = stroke / 2;
        if (viewBox is not null)
        {
            var (left, top, right, bottom) = (path.Bounds[0], path.Bounds[1], path.Bounds[2], path.Bounds[3]);
            var (width, height) = (viewBox[0], viewBox[1]);
            if (left < halfWidth || top < halfWidth || right > width - halfWidth || bottom > height - halfWidth
                || marker.Bounds.X < 0 || marker.Bounds.Y < 0 || marker.Bounds.X + marker.Bounds.Width > width
                || marker.Bounds.Y + marker.Bounds.Height > height) return false;
        }
        // `+ EPSILON >= clearance` is false for NaN.
        static bool Clear(CrossingPath drawn, Rect rect, double clearance) => RouteCrossings.DrawnPathRectClearance(drawn, rect, clearance) + Epsilon >= clearance;
        foreach (var node in nodes)
        {
            // Endpoint segments may touch their cards, including both ends of a loop.
            var drawn = node.Id == from || node.Id == to
                ? RouteCrossings.PrepareCrossingPath(segments.Where(segment =>
                    !(ReferenceEquals(segment, first) && node.Id == from) && !(ReferenceEquals(segment, last) && node.Id == to)))
                : path;
            if (drawn.Segments.Count != 0 && !Clear(drawn, node, halfWidth + 0.75 + 2)) return false;
            if (node.Id != to && Arrowhead.MaskCoversArrowhead(node, marker)) return false;
        }

        var margin = halfWidth + 0.5;
        bool CoversBorder(Rect rect) => Arrowhead.MaskCoversArrowhead(new Rect(rect.X - 0.5, rect.Y - 0.5, rect.Width + 1, rect.Height + 1), marker);
        foreach (var frame in frames)
        {
            // Reserve the rounded corners. Allow clean perpendicular crossings only
            // through the straight part of a border.
            var radius = Math.Min(Math.Min(frame.Radius, frame.Width / 2), frame.Height / 2);
            if (radius > 0)
            {
                foreach (var x in new[] { frame.X, frame.X + frame.Width - radius })
                {
                    foreach (var y in new[] { frame.Y, frame.Y + frame.Height - radius })
                    {
                        var corner = new Rect(x, y, radius, radius);
                        if (CoversBorder(corner) || !Clear(path, corner, margin)) return false;
                    }
                }
            }
            foreach (var border in Geometry.FrameBorderSegments(frame))
            {
                var (start, end) = (border.Start, border.End);
                var rect = new Rect(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));
                if (CoversBorder(rect)) return false;
                var horizontal = rect.Height == 0;
                var across = horizontal ? rect.Y : rect.X;
                // axis: 0 for a horizontal border (the coordinate along it is x), 1 for a vertical one
                static double Along(Pt p, bool alongX) => alongX ? p.X : p.Y;
                foreach (var segment in path.Segments)
                {
                    var (a, b) = (Along(segment.Start, !horizontal), Along(segment.End, !horizontal));
                    var coordinate = Along(segment.Start, horizontal);
                    if (segment.Control is null && coordinate == Along(segment.End, horizontal) && Math.Min(a, b) < across && across < Math.Max(a, b)
                        && coordinate >= Math.Min(Along(start, horizontal), Along(end, horizontal)) + margin
                        && coordinate <= Math.Max(Along(start, horizontal), Along(end, horizontal)) - margin) continue;
                    if (!Clear(new CrossingPath([segment], segment.Box), rect, margin)) return false;
                }
            }
        }

        return labels.All(label =>
        {
            if (Arrowhead.MaskCoversArrowhead(label.Rect, marker)) return false;
            if (label.BelongsToRoute && label.MayInterrupt) return true;
            return Clear(path, label.Rect, halfWidth + (label.BelongsToRoute ? 0 : 4));
        });
    }
}
