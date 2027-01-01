using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-order.mjs. Both the showcase chooser and a standalone fold must check the final
// card positions. Logical ranks alone cannot detect a reversed folded run.
internal sealed partial record WorkflowOrder(int Reversals, double StartLag, int LaneErrors, int Handoffs)
{
    [GeneratedRegex("<rect\\b[^>]*data-composition-frame-kind=\"lane\"[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex LaneFrame();
    [GeneratedRegex(" (x|y|width|height)=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex FrameAttribute();

    public string? Failure => Reversals > 0 ? "composition/reading-order" : LaneErrors > 0 ? "composition/frame-order" : null;

    static Rect RectOf(JsonNode node) => new(J.Coord(node["x"]), J.Coord(node["y"]), J.Coord(node["width"]), J.Coord(node["height"]));

    static Rect FrameOf(string tag)
    {
        var values = FrameAttribute().Matches(tag).DistinctBy(match => match.Groups[1].Value)
            .ToDictionary(match => match.Groups[1].Value, match => Js.ToNumber(match.Groups[2].Value), StringComparer.Ordinal);
        double Value(string key) => values.TryGetValue(key, out var value) ? value : double.NaN;
        return new(Value("x"), Value("y"), Value("width"), Value("height"));
    }

    static bool Earlier(Rect a, Rect b, bool vertical) => vertical ? a.Y + a.Height <= b.Y : a.X + a.Width <= b.X;
    static bool Backwards(Rect a, Rect b, bool vertical) => Earlier(b, a, vertical) || (!Earlier(a, b, vertical) && Earlier(b, a, !vertical));

    // orderMetrics: `layout` is a layout report or a receipt.
    public static WorkflowOrder Measure(string svg, WorkflowDoc w, JsonObject layout)
    {
        var boxes = layout.Arr("nodes").AsArrayOrEmpty().Select(node => (Id: IdKey(node!["id"]), Rect: RectOf(node))).ToList();
        var byId = new JsMap<string, Rect>();
        foreach (var (id, rect) in boxes) byId.Set(id, rect);
        var frames = LaneFrame().Matches(svg).Select(match => FrameOf(match.Value)).ToList();
        var columns = frames.Any(frame => frame.X != frames[0].X);
        // Ranked workflows can advance horizontally across lanes. Wrapped
        // bands advance vertically. Choose one consistent axis for the whole
        // path, never a different axis to excuse each individual reversal.
        var owners = new JsMap<string, string>();
        foreach (var node in w.Nodes) owners.Set(IdKey(node["id"]), IdKey(node["lane"]));
        var path = w.MainPath.AsArrayOrEmpty().Select(IdKey).Where(byId.Has).Select(id => (Id: id, Rect: byId.Get(id)!, Lane: owners.Get(id))).ToList();
        var steps = path.Skip(1).Select((b, i) => (A: path[i], B: b)).ToList();
        int Count(bool vertical) => steps.Count(step => Backwards(step.A.Rect, step.B.Rect, vertical));
        // The workflow contract allows a same-rank handoff across actors.
        // Only a genuinely left-to-right sequence can use that convention.
        // A one-column stack must still read strictly from top to bottom.
        static double Cx(Rect box) => box.X + box.Width / 2;
        var edges = layout.Arr("edges").AsArrayOrEmpty().ToList();
        // Straight vertical handoffs come back up a column without a detour.
        var handoffs = steps.Count(step => Cx(step.B.Rect) == Cx(step.A.Rect) && step.B.Lane != step.A.Lane && Earlier(step.B.Rect, step.A.Rect, true)
            && !edges.Any(edge => IdKey(edge!["from"]) == step.A.Id && IdKey(edge["to"]) == step.B.Id && edge["points"] is JsonArray { Count: 2 }));
        var ranked = path.Count > 1 && Cx(path[^1].Rect) > Cx(path[0].Rect) && steps.All(step => Cx(step.B.Rect) >= Cx(step.A.Rect));
        // A wider card in a different lane may extend back into the previous
        // card's x range even though its rank center advances.
        var horizontalBack = ranked
            ? steps.Count(step => Cx(step.B.Rect) == Cx(step.A.Rect) && step.B.Lane == step.A.Lane && Earlier(step.B.Rect, step.A.Rect, true))
            : Count(false);
        var vertical = !columns && Count(true) <= horizontalBack;
        var reversals = vertical ? Count(true) : horizontalBack;
        var incoming = w.Edges.Where(edge => edge.Str("role") != "return").Select(edge => IdKey(edge["to"])).ToHashSet(StringComparer.Ordinal);
        var root = w.Nodes.Find(node => !incoming.Contains(IdKey(node["id"]))) ?? w.Nodes.FirstOrDefault();
        Rect? start = path.Count > 0 ? path[0].Rect : root is not null && byId.Has(IdKey(root["id"])) ? byId.Get(IdKey(root["id"])) : (Rect?)null;
        var startLag = start is not { } entry ? 0 : (double)boxes.Count(box => Backwards(entry, box.Rect, vertical)) / boxes.Count;
        var laneErrors = frames.Skip(1).Where((frame, i) => columns ? frame.X <= frames[i].X : frame.Y <= frames[i].Y).Count();
        foreach (var node in w.Nodes)
        {
            var lane = w.Lanes.FindIndex(lane => StrictEquals(lane["id"], node["lane"]));
            if (!byId.Has(IdKey(node["id"])) || lane < 0 || lane >= frames.Count) continue;
            var (box, frame) = (byId.Get(IdKey(node["id"])), frames[lane]);
            if (box.X < frame.X || box.X + box.Width > frame.X + frame.Width || box.Y < frame.Y || box.Y + box.Height > frame.Y + frame.Height) laneErrors++;
        }
        return new(reversals, startLag, laneErrors, handoffs);
    }
}

// workflow-choice.mjs: compile every plan, check it like the published page, score the drawings that pass and publish the best one.
internal static partial class WorkflowChoice
{
    sealed record Captions(int Labels, int Strips, int MaxLines, double? MinRatio);

    sealed class Row(string strategy)
    {
        public string Strategy { get; } = strategy;
        public WorkflowOrder? Order { get; set; }
        public Captions? Captions { get; set; }
        public int NarrowCards { get; set; }
        public CompositionCost? Cost { get; set; }
        public string? Rejected { get; set; }

        public string? ReadabilityFailure => NarrowCards > 0 ? "composition/narrow-card" : Captions!.Strips > 0 ? "composition/edge-label-shape" : Order!.Failure;

        public JsonObject ToJson()
        {
            static JsonNode? Number(double value) => double.IsFinite(value) ? value : null;
            var row = new JsonObject { ["strategy"] = Strategy };
            if (Cost is not null)
            {
                (row["reversals"], row["startLag"], row["laneErrors"], row["handoffs"]) = (Order!.Reversals, Number(Order.StartLag), Order.LaneErrors, Order.Handoffs);
                (row["labels"], row["strips"], row["maxLines"]) = (Captions!.Labels, Captions.Strips, Captions.MaxLines);
                row["minRatio"] = Captions.MinRatio is { } ratio ? Number(ratio) : null;
                row["narrowCards"] = NarrowCards;
                (row["score"], row["crossings"], row["bends"], row["length"], row["stretch"]) =
                    (Number(Cost.Score), Number(Cost.Crossings), Number(Cost.Bends), Number(Cost.Length), Number(Cost.Stretch));
            }
            if (Rejected is not null) row["rejected"] = Rejected;
            return row;
        }
    }

    [GeneratedRegex("<rect\\b([^>]*\\bc-pill\\b[^>]*)>\\s*<text\\b([^>]*)>([\\s\\S]*?)</text>", RegexOptions.CultureInvariant)]
    private static partial Regex CaptionPill();
    [GeneratedRegex("\\bwidth=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex WidthAttribute();
    [GeneratedRegex("\\bheight=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex HeightAttribute();
    [GeneratedRegex("font-size=\"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex FontSize();
    [GeneratedRegex("<tspan\\b", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    // Use the final mask and actual line spans, including after station changes.
    // Short complete labels need no extra line capacity. A continuation needs
    // room for at least eight full-width glyphs (or fourteen Latin advances).
    static Captions CaptionMetrics(string svg)
    {
        int labels = 0, strips = 0, maxLines = 0;
        var minRatio = double.PositiveInfinity;
        static double Value(Regex attribute, string tag) => attribute.Match(tag) is { Success: true } match ? Js.ToNumber(match.Groups[1].Value) : double.NaN;
        foreach (Match match in CaptionPill().Matches(svg))
        {
            var width = Value(WidthAttribute(), match.Groups[1].Value);
            var height = Value(HeightAttribute(), match.Groups[1].Value);
            var font = Value(FontSize(), match.Groups[2].Value);
            var lines = Math.Max(1, Line().Count(match.Groups[3].Value));
            labels++;
            if (width < height * 2 || lines > 4 || (lines > 1 && width < 9 * font + 8)) strips++;
            minRatio = Math.Min(minRatio, width / height);
            maxLines = Math.Max(maxLines, lines);
        }
        return new(labels, strips, maxLines, labels > 0 ? minRatio : null);
    }

    static void MeasureWorkflow(RenderContext ctx, Row row, string svg, WorkflowDoc w, JsonObject metrics)
    {
        var layout = LayoutReport.FromSvg(svg, "workflow");
        row.Order = WorkflowOrder.Measure(svg, w, layout);
        row.Captions = CaptionMetrics(svg);
        row.NarrowCards = layout.Arr("nodes").AsArrayOrEmpty().Count(node => node.Num("width") < 92);
        List<JsonNode?> spine = w.MainPath is { Count: > 0 } path
            ? [.. path.Skip(1).Select((to, i) => new JsonObject { ["from"] = path[i]?.DeepClone(), ["to"] = to?.DeepClone() })]
            : [.. w.Edges.Where(edge => edge.Str("variant") == "emphasis" || edge.Str("role") == "main")];
        row.Cost = CompositionChoice.Cost(svg, ctx.Diagram, metrics, new(layout, spine.Count > 0 ? spine : w.Edges, row.Order.StartLag, row.Order.Handoffs));
    }

    // A straight link can still lead the reader a long way back down a lane.
    // Compare logical ranks even without a mainPath, excluding real returns.
    // Charge only for space and travel another checked layout could save.
    static void ScoreAlternatives(List<(Row Row, WorkflowCompileResult Result)> passing, WorkflowDoc w)
    {
        if (passing.Count < 2) return;
        static double Canvas(WorkflowCompileResult result) => J.Coord(result.Receipt["viewBox"]![1]);
        var useful = new JsMap<string, double>();
        var widths = new WorkflowWidths();
        foreach (var node in w.Nodes) useful.Set(IdKey(node["id"]), WorkflowCards.MeasureSemanticCard(node, widths, "all").Num("width")!.Value);
        var shortest = Js.MinOf(passing.Select(entry => entry.Row.Cost!.Length));
        var lowest = Js.MinOf(passing.Select(entry => Canvas(entry.Result)));
        foreach (var (row, result) in passing)
        {
            var nodes = ((JsonArray)result.Receipt["nodes"]!).Select(node => (Id: IdKey(node!["id"]), Lane: IdKey(node["lane"]), Col: J.Coord(node["col"]),
                X: J.Coord(node["x"]), Y: J.Coord(node["y"]), Width: J.Coord(node["width"]), Height: J.Coord(node["height"]))).ToList();
            var byId = nodes.DistinctBy(node => node.Id).ToDictionary(node => node.Id, StringComparer.Ordinal);   // lookup only
            double backward = 0;
            foreach (var edge in w.Edges)
            {
                var (a, b) = (byId[IdKey(edge["from"])], byId[IdKey(edge["to"])]);
                if (edge.Str("role") == "return" || a.Col >= b.Col) continue;
                // A folded row can continue back along the same lane. A handoff
                // across lanes pays for the whole trip back to an earlier column.
                var allowance = a.Lane == b.Lane ? useful.Get(b.Id) : 0;
                backward += Math.Max(0, a.X - (b.X + b.Width) - allowance);
            }
            // Normalizing short labels to a common card is useful space. Count
            // the cost of irregular rows as well as avoidable title breaks.
            var excess = nodes.Aggregate(0.0, (sum, node) => sum + Math.Max(0, node.Width / Math.Max(WorkflowCards.WorkflowCardWidth, useful.Get(node.Id)) - 1));
            static double RowCenter(double y, double height) => y + height / 2;
            var irregular = Math.Max(0, nodes.Select(node => node.Width).Distinct().Count() - 2)
                + nodes.Select(node => (RowCenter(node.Y, node.Height), node.Height)).Distinct().Count()
                - nodes.Select(node => RowCenter(node.Y, node.Height)).Distinct().Count();
            var extraTravel = (row.Cost!.Length - shortest) / Math.Max(1, w.Edges.Count);
            // Balanced margins sometimes allow an unbroken title that the first
            // ranked plan could not fit. Charge only for avoidable breaks.
            var avoidableSplits = 0;
            foreach (var other in passing)
            {
                if (other.Row.Cost!.Crossings == row.Cost.Crossings
                    && WorkflowReturnFan.WithinTitleRoutingBudget((other.Row.Cost.Bends, other.Row.Cost.Length), (row.Cost.Bends, row.Cost.Length)))
                    avoidableSplits = Math.Max(avoidableSplits, result.SplitTitles - other.Result.SplitTitles);
            }
            // Price a long reversal or excess height by distance. Normalize
            // card waste and route length so larger diagrams stay comparable.
            var penalty = backward / 32 + 8 * excess / nodes.Count + (Canvas(result) - lowest) / 32
                + extraTravel / 24 + 2 * (avoidableSplits + irregular);
            row.Cost = row.Cost with { Score = Js.Round((row.Cost.Score + penalty) * 100) / 100 };
        }
    }

    // Only compete checked drawings. Keep the constructive rail independent of
    // all search budgets, and keep the native diagnostics if no rescue works.
    public static WorkflowCompileResult Choose(RenderContext ctx, WorkflowDoc w, Func<string, JsonObject> check,
        IEnumerable<(string Strategy, Func<WorkflowCompileResult> Build)> plans, Func<WorkflowCompileResult> fallback, Func<WorkflowCompileResult>? rescue)
    {
        var candidates = new List<Row>();
        var passing = new List<(Row Row, WorkflowCompileResult Result)>();
        void Consider(string strategy, Func<WorkflowCompileResult> build)
        {
            var row = new Row(strategy);
            candidates.Add(row);
            var result = ctx.Diagnostics.WithIsolatedRecording(build);
            if (!result.Ok || result.Diagnostics.Count > 0)
            {
                row.Rejected = result.Diagnostics.Count > 0 ? result.Diagnostics[0].Code : "unavailable";
                return;
            }
            var report = check(result.Svg!);
            var composition = report.Obj("composition")!;
            var issues = composition.Arr("issues").AsArrayOrEmpty().ToList();
            if (!report["ok"].Truthy() || issues.Count > 0)
            {
                row.Rejected = issues.FirstOrDefault().Str("code") ?? "artifact";
                return;
            }
            MeasureWorkflow(ctx, row, result.Svg!, w, composition.Obj("metrics")!);
            row.Rejected = row.ReadabilityFailure ?? (double.IsFinite(row.Cost!.Score) ? null : "invalid-cost");
            if (row.Rejected is null) passing.Add((row, result));
        }
        foreach (var (strategy, build) in plans) Consider(strategy, build);
        if (passing.Count == 0 && rescue is not null) Consider("ordered-rail-rescue", rescue);
        if (passing.Count == 0) return fallback();
        ScoreAlternatives(passing, w);
        var winner = CompositionChoice.Best(passing.Select(entry => entry.Row), row => row.Cost!)!;
        var chosen = passing.Find(entry => entry.Row == winner).Result;
        var choice = new JsonObject { ["strategy"] = winner.Strategy, ["candidates"] = new JsonArray([.. candidates.Select(row => row.ToJson())]) };
        if (chosen.Receipt["mode"].Truthy()) (choice["mode"], choice["rung"]) = (chosen.Receipt["mode"]!.DeepClone(), chosen.Receipt["rung"]?.DeepClone());
        var receipt = chosen.Receipt.DeepClone().AsObject();
        receipt["diagnostics"] = null;   // the slot WorkflowRenderer fills: upstream's receipt has it before the choice
        foreach (var (key, value) in choice) receipt[key] = value?.DeepClone();
        var (svg, at) = (chosen.Svg!, chosen.Svg!.IndexOf("<svg ", StringComparison.Ordinal));
        return chosen with
        {
            Receipt = receipt,
            Svg = $"{svg[..at]}<svg data-layout-choice=\"{Js.EncodeUriComponent(Js.Stringify(choice))}\" {svg[(at + 5)..]}",
        };
    }
}
