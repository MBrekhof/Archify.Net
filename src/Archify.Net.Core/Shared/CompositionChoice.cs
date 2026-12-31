using System.Text.Json.Nodes;

namespace Archify.Net;

// `Coverage` is reported for architecture only.
public sealed record CompositionCost(double Score, double? Coverage, double Crossings, double Bends, double Length, double Stretch);

// What a renderer knows beyond the drawing: its own layout report, the edges that carry the reading order, and workflow's two penalties.
public sealed record CompositionReadability(JsonObject? Layout = null, IEnumerable<JsonNode?>? Flow = null, double StartLag = 0, double Handoffs = 0);

// composition-choice.mjs at v3.5.0: one number per finished drawing, for the renderers that try several layouts.
public static class CompositionChoice
{
    static double Round(double n) => Js.Round(n * 100) / 100;
    static double N(JsonNode? value) => value?.D() ?? double.NaN;

    // Measure the final routed drawing, not the initial placement. Length is
    // normalized by diagram size for scoring but reported in SVG coordinates.
    public static CompositionCost Cost(string svg, JsonObject diagram, JsonObject metrics, CompositionReadability? readability = null)
    {
        readability ??= new();
        var type = diagram.Str("diagram_type")!;
        var layout = readability.Layout ?? LayoutReport.FromSvg(svg, type);
        var (w, h) = (N(layout.Arr("viewBox")![0]), N(layout.Arr("viewBox")![1]));
        var aspect = w / h;
        var boxes = layout.Arr("nodes").AsArrayOrEmpty().Where(node => double.IsFinite(N(node?["x"])))
            .Select(node => (Id: node.Str("id")!, Rect: new Rect(N(node!["x"]), N(node["y"]), N(node["width"]), N(node["height"])))).ToList();
        var centers = new Dictionary<string, Pt>(StringComparer.Ordinal);   // lookup only
        foreach (var (id, box) in boxes) centers[id] = new(box.X + box.Width / 2, box.Y + box.Height / 2);
        var architecture = type == "architecture";
        var bundles = new JsMap<string, (int Size, int Bends)>();
        double length = 0, direct = 0;
        var (bends, edgeCount) = (0, 0);
        foreach (var edge in layout.Arr("edges").AsArrayOrEmpty())
        {
            edgeCount++;
            var points = edge.Arr("points")!.Select(point => new Pt(N(point![0]), N(point[1]))).ToList();
            var priorBends = bends;
            Pt? last = null;
            for (var i = 1; i < points.Count; i++)
            {
                var (x, y) = (points[i].X - points[i - 1].X, points[i].Y - points[i - 1].Y);
                if (x == 0 && y == 0) continue;
                length += Js.Hypot(x, y);
                if (last is { } previous && previous.X * y != previous.Y * x) bends++;
                last = new(x, y);
            }
            if (architecture)
            {
                var (from, to) = (edge.Str("from")!, edge.Str("to")!);
                var pair = string.CompareOrdinal(from, to) < 0 ? $"{from}\0{to}" : $"{to}\0{from}";
                var group = bundles.Get(pair);
                bundles.Set(pair, (group.Size + 1, group.Bends + bends - priorBends));
            }
            direct += Math.Abs(points[0].X - points[^1].X) + Math.Abs(points[0].Y - points[^1].Y);
        }
        // A request and its reply are harder to associate if one takes a
        // detour. Keep the pair legible even among many unrelated links.
        int parallelBends = 0, parallelEdges = 0;
        foreach (var bundle in bundles.Values)
        {
            if (bundle.Size < 2) continue;
            parallelBends += bundle.Bends;
            parallelEdges += bundle.Size;
        }
        var stretch = length / Math.Max(1, direct);
        var flow = (architecture ? diagram.Arr("connections") : readability.Flow ?? diagram.Arr("edges"))?.ToList() ?? [];
        int back = 0, upward = 0, turns = 0;
        foreach (var edge in flow)
        {
            if (!centers.TryGetValue(edge.Str("from") ?? "", out var a) || !centers.TryGetValue(edge.Str("to") ?? "", out var b)) continue;
            if (b.X < a.X - 2 || (Math.Abs(b.X - a.X) <= 2 && b.Y < a.Y)) back++;
            if (b.Y < a.Y - 2 || (Math.Abs(b.Y - a.Y) <= 2 && b.X < a.X)) upward++;
            if (Math.Abs(b.X - a.X) > 2 && Math.Abs(b.Y - a.Y) > 2) turns++;
        }
        // A service tier can fan out to either side. Choose a single reading
        // axis for the drawing, so a downward link to the left is still forward.
        var discontinuity = ((architecture ? Math.Min(back, upward) : back) + 0.35 * turns) / Math.Max(1, flow.Count);
        var area = boxes.Aggregate(0.0, (sum, box) => sum + box.Rect.Width * box.Rect.Height);
        double Lean(double size, Func<Pt, double> axis) => Math.Abs(boxes.Aggregate(0.0, (sum, box) =>
            sum + (axis(centers[box.Id]) / size - 0.5) * box.Rect.Width * box.Rect.Height)) / Math.Max(1, area);
        var imbalance = Lean(w, p => p.X) + Lean(h, p => p.Y);
        var coverage = area / (w * h);
        double? Metric(string key) => metrics[key]?.D();
        var crossings = Metric("rawCrossings") ?? (Metric("properCrossings") ?? 0) + (architecture ? Metric("resolvedCrossovers") ?? 0 : 0);
        var minFont = Metric("minProjectedNodeTextPx") ?? 0;
        double n = Math.Max(1, edgeCount);
        // Tall side columns and long bypasses cost space and reading time.
        // Coverage stays diagnostic: enlarging a card cannot earn a better score.
        var meanEdgeLength = length / n;
        var score = architecture
            ? 24 * crossings + 12 * bends / n + meanEdgeLength / 12 + 10 * Math.Max(0, stretch - 1)
                + 14 * (double)parallelBends / Math.Max(1, parallelEdges)
                + 32 * discontinuity + w / 100 + h / 20 + 4 * Math.Max(0, 12 - minFont)
            : 34 * Math.Abs(JsMath.Log(aspect / Math.Max(1.3, Math.Min(1.9, aspect))))
                + 4 * Math.Max(0, 12 - minFont) + 24 * crossings + 6 * bends / n
                + 10 * Math.Max(0, stretch - 1) + length / (30 * n)
                + 40 * imbalance
                + 14 * discontinuity + 120 * readability.StartLag + 24 * readability.Handoffs;
        return new(Round(score), architecture ? Round(coverage) : null, crossings, bends, Round(length), Round(stretch));
    }

    // The first of the rows with the fewest crossings, then the lowest score.
    public static T? Best<T>(IEnumerable<T> rows, Func<T, CompositionCost> costOf) where T : class
    {
        T? best = null;
        foreach (var row in rows)
        {
            if (best is not null)
            {
                var (cost, lead) = (costOf(row), costOf(best));
                if (!(cost.Crossings < lead.Crossings || (cost.Crossings == lead.Crossings && cost.Score < lead.Score))) continue;
            }
            best = row;
        }
        return best;
    }
}
