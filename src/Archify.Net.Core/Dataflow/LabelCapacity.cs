using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// label-capacity.mjs at v3.5.0. `reflow` is always false here (no ARCHIFY_AUTOMATIC_REFLOW), so flowMaskMinimum is 0 and
// flowLabelSplits never adds identifier rows.
internal static class LabelCapacity
{
    public const double FlowLabelHeight = 16;
    public const double FlowLabelFont = 10;
    public const double FlowLabelPadding = 6;

    // `classified: false` is the call with `{ ...flow, classification: '' }`.
    public static (double Width, double Height) FlowLabelSize(JsonObject flow, IReadOnlyList<string?>? lines = null, bool fitCaption = false, bool classified = true)
    {
        lines ??= [flow.Str("label")];
        var classification = classified ? flow.Str("classification") : null;
        var longestLine = (double)Utils.TextUnits(classification ?? "");   // `flow.classification || ''`
        foreach (var line in lines) longestLine = Math.Max(longestLine, Utils.TextUnits(line));
        // Fit the same regular-weight text in both Read and Fine. A change
        // prefix has its own smaller, fixed type and width allowance.
        var required = fitCaption && !flow["change"].Truthy()
            ? Math.Ceiling(Js.MaxOf(lines.Select(line => TextFit.ConservativeHeaderTextWidth(line, FlowLabelFont))) * 10) / 10 + FlowLabelPadding
            : 0;
        return (
            Js.Round((Math.Max(Math.Max(required, 34), longestLine * 4.9 + 12) + ChangeMarks.ChangeEdgeLabelExtraWidth(flow)) * 10) / 10,
            FlowLabelHeight + 11 * (lines.Count - 1 + (string.IsNullOrEmpty(classification) ? 0 : 1)));
    }

    static readonly Regex EndpointPath = JsRegex.Rx(@"(?<!\S)\/\S+");

    // `[...segment(text)].slice(1).map(({ index }) => …)`: each word after the first starts a candidate split.
    public static List<string[]> FlowLabelSplits(string text)
    {
        var splits = new List<string[]>();
        // Word segmentation can break at punctuation inside an endpoint.
        var paths = EndpointPath.Matches(text);
        var split = 0;
        foreach (var word in Js.WordBreaks(text))
        {
            if (split > 0 && !paths.Any(path => path.Index < split && split < path.Index + path.Length)) splits.Add([text[..split], text[split..]]);
            split += word.Length;
        }
        return splits;
    }

    // `/^[、，,.:;。：；！？)）]/u.test(line.trimStart())`.
    public static bool StartsWithPunctuation(string line) =>
        line.FirstOrDefault(c => !Js.IsSpace(c)) is var first && first != '\0' && "、，,.:;。：；！？)）".Contains(first);

    public sealed record Shape(IReadOnlyList<string> Lines, double Width, double Height);

    // Keep identifiers and path prefixes intact when borrowing a second
    // line. Preserve every character, including the space at a word break.
    public static Shape? BalancedCaption(JsonObject flow, bool fitCaption)
    {
        Shape? best = null;
        foreach (var lines in FlowLabelSplits(flow.Str("label") ?? ""))
        {
            var (a, b) = (lines[0], lines[1]);
            if (Js.Trim(a) == "" || Js.Trim(b) == "" || a.EndsWith('/') || (b.StartsWith('/') && !Js.IsSpace(a[^1])) || StartsWithPunctuation(b)) continue;
            var (width, height) = FlowLabelSize(flow, lines, fitCaption);
            if (best is null || width < best.Width) best = new(lines, width, height);
        }
        return best;
    }

    readonly record struct RouteSegment(int RelationIndex, Pt Start, Pt End)
    {
        public Segment Seg => new(Start, End);
    }

    static readonly string[] PinKeys = ["labelAt", "labelDx", "labelDy", "labelSegment"];

    // A last capacity repair after routing: two complete text rows can fit beside
    // a short arrow where one wide row cannot. Never move a route or a valid label.
    public static List<LabelRect> WrapBlockedFlowLabels(IReadOnlyList<LabelRect> labels, IReadOnlyList<LabelRoute> routes, IReadOnlyList<Box> components,
        IReadOnlyList<Rect> titles, IReadOnlyList<double> viewBox, double placementBottom)
    {
        var placed = labels.ToList();
        var segments = new List<RouteSegment>();
        foreach (var route in routes)
            for (var index = 0; index < route.Points.Count - 1; index++) segments.Add(new(route.RelationIndex, route.Points[index], route.Points[index + 1]));
        bool Inside(Rect rect) => rect.X >= 0 && rect.Y >= 0
            && rect.X + rect.Width <= viewBox[0] && rect.Y + rect.Height <= placementBottom;
        static bool Masks(RouteSegment segment, Rect rect) => (Geometry.SegmentRectClearanceWithin(segment.Seg, rect, 4) ?? 0) + 0.0001 < 4;   // `null + 0.0001`
        var obstacles = components.Select(c => (Rect)c).Concat(titles).ToList();
        for (var index = 0; index < placed.Count; index++)
        {
            var label = placed[index];
            if (PinKeys.Any(label.Relation.ContainsKey)) continue;   // `!== undefined`: a JSON null still counts
            if (Inside(label) && !components.Any(rect => Geometry.RectsOverlap(label, rect, -2))
                && !titles.Any(rect => Geometry.RectsOverlap(label, rect))
                && !placed.Where((_, i) => i != index).Any(rect => Geometry.RectsOverlap(label, rect))
                && !segments.Any(segment => segment.RelationIndex != label.RelationIndex && Masks(segment, label))) continue;
            var text = label.Label ?? "";
            var shapes = new List<Shape>();
            foreach (var lines in FlowLabelSplits(text))
            {
                var (width, height) = FlowLabelSize(label.Relation, lines);
                if (lines.All(line => Js.Trim(line) != "") && width < label.Width) shapes.Add(new(lines, width, height));
            }
            Js.Sort(shapes, (a, b) => a.Width - b.Width);
            if (shapes.Count > 8) shapes.RemoveRange(8, shapes.Count - 8);
            var blockers = obstacles.Select(rect => (Rect: rect, Gap: 2.0))
                .Concat(placed.Where((_, i) => i != index).Select(rect => (Rect: (Rect)rect, Gap: 2.0)))
                .Concat(segments.Select(segment => (Rect: new Rect(
                    Math.Min(segment.Start.X, segment.End.X), Math.Min(segment.Start.Y, segment.End.Y),
                    Math.Abs(segment.End.X - segment.Start.X), Math.Abs(segment.End.Y - segment.Start.Y)), Gap: 4.0)))
                .ToList();
            if (Search(label, index, shapes, blockers) is { } found) placed[index] = found;
        }
        return placed;

        // The labelled `search:` loop; `break search` is a return.
        LabelRect? Search(LabelRect label, int index, List<Shape> shapes, List<(Rect Rect, double Gap)> blockers)
        {
            var lx = label.Lx ?? double.NaN;
            var probes = 0;
            var seen = new HashSet<string>();   // ponytail: membership only, never enumerated
            foreach (var shape in shapes)
            {
                foreach (var segment in segments.Where(segment => segment.RelationIndex == label.RelationIndex))
                {
                    var (a, b) = (segment.Start, segment.End);
                    if (Math.Abs(a.Y - b.Y) > 0.0001) continue;
                    double low = Math.Min(a.X, b.X) + 8, high = Math.Max(a.X, b.X) - shape.Width - 8;
                    if (high < low) continue;
                    double[] ys = [a.Y - shape.Height - 4, a.Y + 4];
                    if (label.Y > a.Y) Array.Reverse(ys);
                    foreach (var y in ys)
                    {
                        var positions = new List<double> { Math.Max(low, Math.Min(high, lx - shape.Width / 2)), low, high };
                        foreach (var (rect, gap) in blockers)
                        {
                            if (y + shape.Height + gap <= rect.Y || rect.Y + rect.Height + gap <= y) continue;
                            positions.Add(rect.X - gap - shape.Width);
                            positions.Add(rect.X + rect.Width + gap);
                        }
                        var unique = new JsSet<double>();
                        foreach (var position in positions) unique.Add(position);
                        var xs = unique.Where(x => x >= low && x <= high).ToList();
                        Js.Sort(xs, (p, q) => Math.Abs(p + shape.Width / 2 - lx) - Math.Abs(q + shape.Width / 2 - lx));
                        foreach (var x in xs)
                        {
                            if (!seen.Add($"{Js.Num(x)},{Js.Num(y)},{Js.Num(shape.Width)},{Js.Num(shape.Height)}")) continue;
                            if (probes++ >= 64) return null;
                            var rect = label.Clone();   // `{ ...label, ...shape, x, y, lx, ly }`
                            rect.Lines = shape.Lines; rect.Width = shape.Width; rect.Height = shape.Height;
                            rect.X = x; rect.Y = y; rect.Lx = x + shape.Width / 2; rect.Ly = y + 11;
                            if (!Inside(rect) || obstacles.Any(other => Geometry.RectsOverlap(rect, other, 2))
                                || placed.Where((_, i) => i != index).Any(other => Geometry.RectsOverlap(rect, other, 2))
                                || segments.Any(s => Masks(s, rect))) continue;
                            return rect;
                        }
                    }
                }
            }
            return null;
        }
    }

    // The route is fixed at this point. A short perpendicular stem can reach
    // a free station even when the label cannot fit along the shaft itself.
    public static LabelRect? CallOutBlockedFlow(IReadOnlyList<LabelRect> labels, IReadOnlyList<(JsonObject Relation, List<Pt> Points)> routes,
        IReadOnlyList<Rect> obstacles, IReadOnlyList<double> viewBox, double bottom)
    {
        var segments = routes.SelectMany(route => route.Points.Skip(1).Select((end, i) => (route.Relation, Seg: new Segment(route.Points[i], end)))).ToList();
        static bool Hits(Segment segment, Rect box, double gap) => (Geometry.SegmentRectClearanceWithin(segment, box, gap) ?? 0) + 0.0001 < gap;
        var blocked = labels.Where(label => obstacles.Any(node => Geometry.RectsOverlap(node, label, -2))
            || segments.Any(s => !ReferenceEquals(s.Relation, label.Relation) && Hits(s.Seg, label, 4))).ToList();
        if (blocked.Count != 1) return null;
        var label = blocked[0];
        var flow = label.Relation;
        if (PinKeys.Any(flow.ContainsKey)) return null;
        var fixedRects = obstacles.Concat(labels.Where(other => !ReferenceEquals(other, label)).Select(other => (Rect)other)).ToList();
        var text = flow.Str("label") ?? "";
        List<string[]> shapes = [[text], .. FlowLabelSplits(text).Take(6)];
        var classification = flow.Str("classification");
        for (var index = 0; index < segments.Count; index++)
        {
            if (!ReferenceEquals(segments[index].Relation, flow)) continue;
            double x = segments[index].Seg.Start.X, y = segments[index].Seg.Start.Y, u = segments[index].Seg.End.X, v = segments[index].Seg.End.Y;
            if (Js.Hypot(u - x, v - y) < 32 || (x != u && y != v)) continue;
            foreach (var lines in shapes)
            {
                List<string> detail = string.IsNullOrEmpty(classification) ? []
                    : WrappedLines.IdentifierLines(classification, 16, Math.Max(1, 4 - lines.Length));
                var size = FlowLabelSize(flow, lines, classified: false);
                var height = size.Height + detail.Count * 11;
                var width = Js.MaxOf(detail.Select(line => Math.Ceiling(Utils.TextUnits(line) * 4.9 + 12)), size.Width);
                foreach (var t in new[] { 0.5, 0.33, 0.67 })
                {
                    double mx = x + (u - x) * t, my = y + (v - y) * t;
                    foreach (var gap in new double[] { 10, -10, 18, -18, 28, -28 })
                    {
                        double dx = x == u ? gap : 0, dy = y == v ? gap : 0;
                        var stem = new Rect(Math.Min(mx, mx + dx) - 1, Math.Min(my, my + dy) - 1, Math.Abs(dx) + 2, Math.Abs(dy) + 2);
                        var lx = mx + dx + Math.Sign(dx) * width / 2;
                        var top = my + dy + Math.Sign(dy) * height / 2 - height / 2;
                        var box = new Rect(lx - width / 2, top, width, height);
                        if (box.X < 4 || box.X + width > viewBox[0] - 4 || top < 4 || top + height > bottom) continue;
                        if (fixedRects.Any(b => Geometry.RectsOverlap(b, box, 4) || Geometry.RectsOverlap(b, stem, 4))
                            || segments.Where((s, i) => Hits(s.Seg, box, 5) || (i != index && Hits(s.Seg, stem, 4))).Any()) continue;
                        var rect = label.Clone();
                        (rect.X, rect.Y, rect.Width, rect.Height) = (box.X, box.Y, box.Width, box.Height);
                        (rect.Lx, rect.Ly, rect.Lines, rect.Detail, rect.Leader) = (lx, top + 11, lines, detail, [mx, my, mx + dx, my + dy]);
                        return rect;
                    }
                }
            }
        }
        return null;
    }
}
