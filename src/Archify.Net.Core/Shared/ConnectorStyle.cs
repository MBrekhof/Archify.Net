using System.Text.RegularExpressions;

namespace Archify.Net;

// One route of connectorJunctions: its points, tone, edge key, and the corner radius and clamp its renderer draws with.
public sealed record ConnectorRoute(IReadOnlyList<Pt> Points, string Tone, string Key,
    double Radius = ConnectorStyle.CornerRadius, double Clamp = ConnectorStyle.CornerClamp, double Approach = ConnectorStyle.CornerApproach);

// ClassName and Attrs are set by a renderer that paints a junction its own way; null keeps the tone class.
public sealed record ConnectorJunction(Pt Point, Pt Vertex, Pt Back, double Limit, JsSet<string> Keys, string Tone, string End,
    string? ClassName = null, string? Attrs = null);

// connector-style.mjs (v3.5.0), whole.
public static class ConnectorStyle
{
    // Corner radius for orthogonal bends. Each corner is clamped to a fraction
    // of its shorter neighbouring segment so that two corners sharing a segment
    // can never meet, loop or kink.
    public const double CornerRadius = 12;
    // CONNECTOR_CORNER_CLAMP { segment, approach }: the final corner also leaves a straight approach for the chevron.
    public const double CornerClamp = 0.48, CornerApproach = 20;

    public const double PortDotRadius = 2.4;
    // The dot sits just outside the card border along the departure direction:
    // edges paint beneath cards, so a centred dot would be half hidden.
    const double PortDotOffset = 3;
    // Departure ports closer than this to another route end read as clutter.
    const double PortDotClearance = 8;

    public const double JunctionDotRadius = 3.2;
    public const double JunctionHaloWidth = 1.8;
    // A shared run shorter than this is not a visible stem.
    const double MinimumSharedRun = 4;
    // Distance a junction keeps from the shared port dot or arrowhead tip.
    const double ForwardClearance = PortDotOffset + PortDotRadius + 3.2 + 2, BackwardClearance = 15;
    static readonly string[] BaseTones = ["default", "emphasis", "security", "dashed"];

    public static string ConnectorPath(IReadOnlyList<Pt> points, double radius = CornerRadius, double clamp = CornerClamp, double approach = CornerApproach) =>
        Geometry.RoundedPath(points, radius, clamp, approach);

    public static List<PathCommand> ConnectorPathSegments(IReadOnlyList<Pt> points, double radius = CornerRadius, double clamp = CornerClamp,
        double approach = CornerApproach) => Geometry.RoundedPathSegments(points, radius, clamp, approach);

    public static List<double> ConnectorCornerRadius(IReadOnlyList<Pt> points, double radius = CornerRadius, double clamp = CornerClamp,
        double approach = CornerApproach)
    {
        var corners = new List<double>();
        for (var index = 1; index < points.Count - 1; index += 1)
        {
            var nextLength = Distance(points[index], points[index + 1]);
            var r = Math.Min(Math.Min(radius, Distance(points[index - 1], points[index]) * clamp), nextLength * clamp);
            if (approach != 0 && index == points.Count - 2) r = Math.Min(r, Math.Max(nextLength - approach, nextLength * 0.25));
            corners.Add(r < 1 ? 0 : r);
        }
        return corners;
    }

    public static string ChevronMarkerShape(string tone) => $"<polygon points=\"{Arrowhead.ChevronPolygon}\" class=\"m-{tone}\" />";

    public static string PortMarkerId(string tone) => $"edge-port-{tone}";

    static string PortMarker(string tone)
    {
        const double size = 2 * (PortDotRadius + 0.6), center = size / 2;
        var (s, c) = (Js.Num(size), Js.Num(center));
        return $"\n          <marker id=\"{PortMarkerId(tone)}\" data-connector-port=\"\" markerUnits=\"userSpaceOnUse\" viewBox=\"0 0 {s} {s}\" markerWidth=\"{s}\" markerHeight=\"{s}\" refX=\"{Js.Num(center - PortDotOffset)}\" refY=\"{c}\" orient=\"auto\">\n"
            + $"            <circle cx=\"{c}\" cy=\"{c}\" r=\"{Js.Num(PortDotRadius)}\" class=\"m-{tone}\" />\n"
            + "          </marker>";
    }

    public static string PortMarkerDefinitions(IEnumerable<string>? tones = null) => string.Concat((tones ?? BaseTones).Select(PortMarker));

    static readonly Regex FixedSuffix = JsRegex.Rx("-fixed$");
    static readonly Regex ToneOfMarker = JsRegex.Rx("^arrowhead-(change-(?:added|modified|removed)|emphasis|security|dashed)$");

    // The port dot follows the tone of the arrowhead marker the edge ends with.
    public static string MarkerTone(string? markerId) =>
        ToneOfMarker.Match(FixedSuffix.Replace(markerId ?? "", "", 1)) is { Success: true } match ? match.Groups[1].Value : "default";

    static double Round2(double value) => Js.Round(value * 100) / 100;
    static Pt Round2(Pt p) => new(Round2(p.X), Round2(p.Y));
    static string PointKey(Pt p) => $"{Js.Num(Round2(p.X))},{Js.Num(Round2(p.Y))}";
    static double Distance(Pt a, Pt b) => Js.Hypot(b.X - a.X, b.Y - a.Y);

    // Decide which routes receive a departure dot. Coincident starts share one
    // visual dot; a start crowded by a different route end stays plain so
    // parallel ports never collide. A null entry is a relationship without a route.
    public static HashSet<int> PortDotRoutes(IReadOnlyList<IReadOnlyList<Pt>?> routes)
    {
        var allowed = new HashSet<int>();
        for (var index = 0; index < routes.Count; index++)
        {
            if (routes[index] is not { Count: >= 2 } route) continue;
            var start = route[0];
            var key = PointKey(start);
            var crowded = routes.Where((other, otherIndex) => otherIndex != index && other is { Count: >= 2 }
                && ((PointKey(other[0]) != key && Distance(start, other[0]) < PortDotClearance) || Distance(start, other[^1]) < PortDotClearance)).Any();
            if (!crowded) allowed.Add(index);
        }
        return allowed;
    }

    public static string PortMarkerAttr(IReadOnlySet<int> allowed, int index, string? markerId) =>
        allowed.Contains(index) ? $" marker-start=\"url(#{PortMarkerId(MarkerTone(markerId))})\"" : "";

    static (double X, double Y, double Length)? Direction(Pt a, Pt b)
    {
        var length = Distance(a, b);
        return length != 0 ? ((b.X - a.X) / length, (b.Y - a.Y) / length, length) : null;
    }

    sealed record Split(Pt Point, Pt Vertex, Pt Back, List<double> Limits, double Shared);

    // Walk two polylines from their common start while they stay collinear and
    // return the point where the first of them leaves the shared stem: the
    // divergence vertex pulled back by the larger drawn corner radius there.
    static Split? Divergence(IReadOnlyList<Pt> a, IReadOnlyList<Pt> b, IReadOnlyList<double> cornersA, IReadOnlyList<double> cornersB, double clearance)
    {
        static bool Same(Pt p, Pt q) => Math.Abs(p.X - q.X) < 1e-6 && Math.Abs(p.Y - q.Y) < 1e-6;
        var (i, j, point, shared) = (0, 0, a[0], 0.0);
        Pt? lastDirection = null;
        while (i < a.Count - 1 && j < b.Count - 1)
        {
            if (Direction(point, a[i + 1]) is not { } da) { i += 1; continue; }
            if (Direction(point, b[j + 1]) is not { } db) { j += 1; continue; }
            if (Math.Abs(da.X - db.X) > 1e-6 || Math.Abs(da.Y - db.Y) > 1e-6) break;
            var step = Math.Min(da.Length, db.Length);
            point = new(point.X + da.X * step, point.Y + da.Y * step);
            shared += step;
            lastDirection = new(da.X, da.Y);
            if (Same(point, a[i + 1])) i += 1;
            if (Same(point, b[j + 1])) j += 1;
        }
        // A route that ends on the stem is an endpoint, not a branch.
        if (lastDirection is not { } back || i >= a.Count - 1 || j >= b.Count - 1 || shared < MinimumSharedRun) return null;
        var (turnA, turnB) = (i > 0 && Same(point, a[i]), j > 0 && Same(point, b[j]));
        var offset = Math.Max(turnA ? cornersA[i - 1] : 0, turnB ? cornersB[j - 1] : 0);
        // Keep the dot clear of the departure port dot or the arrowhead.
        if (shared - offset < clearance) return null;
        // The shorter neighbouring segment of each turning route bounds the corner a
        // differently-styled surface (the hand-drawn presets) may draw there.
        static double Span(IReadOnlyList<Pt> route, int k) => Math.Min(Distance(route[k - 1], route[k]), Distance(route[k], route[k + 1]));
        var limits = new List<double>();
        if (turnA) limits.Add(Span(a, i));
        if (turnB) limits.Add(Span(b, j));
        return new(new(point.X - back.X * offset, point.Y - back.Y * offset), point, back, limits, shared);
    }

    // Branch (shared start) and merge (shared end) dots for routes that run
    // together on one stem before separating.
    public static List<ConnectorJunction> ConnectorJunctions(IEnumerable<ConnectorRoute?> routes)
    {
        var junctions = new JsMap<string, ConnectorJunction>();
        var prepared = routes.OfType<ConnectorRoute>().Where(route => route.Points.Count >= 2)
            .Select(route => (Route: route, Corners: ConnectorCornerRadius(route.Points, route.Radius, route.Clamp, route.Approach))).ToList();
        foreach (var forward in new[] { true, false })
        {
            var groups = new JsMap<string, List<(ConnectorRoute Route, IReadOnlyList<Pt> Points, IReadOnlyList<double> Corners)>>();
            foreach (var (route, corners) in prepared)
            {
                IReadOnlyList<Pt> points = forward ? route.Points : [.. route.Points.Reverse()];
                IReadOnlyList<double> cornersFrom = forward ? corners : [.. Enumerable.Reverse(corners)];
                var key = PointKey(points[0]);
                if (groups.Get(key) is not { } members) groups.Set(key, members = []);
                members.Add((route, points, cornersFrom));
            }
            foreach (var group in groups.Values)
            {
                for (var x = 0; x < group.Count; x += 1)
                {
                    for (var y = x + 1; y < group.Count; y += 1)
                    {
                        var (a, b) = (group[x], group[y]);
                        if (Divergence(a.Points, b.Points, a.Corners, b.Corners, forward ? ForwardClearance : BackwardClearance) is not { } split) continue;
                        var key = PointKey(split.Point);
                        var existing = junctions.Get(key);
                        // Reuse the member set in place: wide fans revisit one junction per
                        // pair, so copying it each time made discovery cubic in group size.
                        var keys = existing?.Keys ?? new JsSet<string>();
                        keys.Add(a.Route.Key);
                        keys.Add(b.Route.Key);
                        var tone = (existing is null || existing.Tone == a.Route.Tone) && a.Route.Tone == b.Route.Tone ? a.Route.Tone : "default";
                        var limit = Math.Min(existing?.Limit ?? double.PositiveInfinity, split.Limits.Append(split.Shared).Min());
                        junctions.Set(key, new(Round2(split.Point), Round2(split.Vertex), Round2(split.Back), Round2(limit), keys, tone, forward ? "start" : "end"));
                    }
                }
            }
        }
        return [.. junctions.Values];
    }

    public static string RenderConnectorJunctions(IReadOnlyList<ConnectorJunction> junctions, string indent = "        ")
    {
        if (junctions.Count == 0) return "";
        static string Pair(Pt p) => $"{Js.Num(p.X)} {Js.Num(p.Y)}";
        var dots = junctions.Select(j =>
        {
            var paintClass = string.IsNullOrEmpty(j.ClassName) ? $"m-{j.Tone}" : j.ClassName;
            var extra = string.IsNullOrEmpty(j.Attrs) ? "" : $" {j.Attrs}";
            return $"{indent}  <circle data-connector-junction=\"{(j.End == "start" ? "branch" : "merge")}\" data-junction-keys=\"{string.Join(" ", j.Keys)}\" data-junction-vertex=\"{Pair(j.Vertex)}\" data-junction-back=\"{Pair(j.Back)}\" data-junction-limit=\"{Js.Num(j.Limit)}\"{extra} cx=\"{Js.Num(j.Point.X)}\" cy=\"{Js.Num(j.Point.Y)}\" r=\"{Js.Num(JunctionDotRadius)}\" class=\"{paintClass}\" stroke=\"var(--mask)\" stroke-width=\"{Js.Num(JunctionHaloWidth * 2)}\" paint-order=\"stroke\"/>";
        });
        return $"{indent}<g data-graph-role=\"connector-junctions\" aria-hidden=\"true\" pointer-events=\"none\">\n{string.Join("\n", dots)}\n{indent}</g>";
    }

    // Full pill plates: the radius is half the plate height. The tone class
    // tints the hairline border towards the edge colour.
    public static (double Rx, string ClassName) EdgeLabelPillAttrs(double height, string? variant) =>
        (Round2(height / 2), $"c-mask c-pill c-pill-{(BaseTones.Contains(variant) ? variant : "default")}");
}
