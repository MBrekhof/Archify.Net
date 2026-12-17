using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// layout-report.mjs: serialize computed layout for dry-run / inspect (#9). The renderer assembles the report object
// (render-architecture.mjs buildLayoutReport); this class carries it and owns the four row builders.
// A key JS would leave `undefined` is omitted, as JSON.stringify would drop it.
public sealed partial class LayoutReport(JsonObject report)
{
    public JsonObject Report { get; } = report;

    static bool IsInteger(double? d) => d is { } v && double.IsFinite(v) && v == Math.Floor(v);
    static JsonArray RoundedPos(JsonArray pos) => [.. pos.Select(p => (JsonNode?)JsonValue.Create(Js.Round(p!.D())))];

    public static JsonObject ComponentBox(Box c)
    {
        var box = new JsonObject { ["id"] = c.Id };
        if (c.Source["type"] is { } type) box["type"] = type.DeepClone();
        if (c.Source["label"] is { } label) box["label"] = label.DeepClone();
        box["x"] = Js.Round(c.X);
        box["y"] = Js.Round(c.Y);
        box["width"] = c.Width;
        box["height"] = c.Height;
        if (IsInteger(c.Source.Num("row"))) box["row"] = c.Source.Num("row");
        if (IsInteger(c.Source.Num("col"))) box["col"] = c.Source.Num("col");
        if (c.Source.Arr("pos") is { } pos) box["pos"] = RoundedPos(pos);
        return box;
    }

    public static JsonObject EntityBox(Box e)
    {
        var box = new JsonObject { ["id"] = e.Id };
        if (e.Source["label"] is { } label) box["label"] = label.DeepClone();
        box["x"] = Js.Round(e.X);
        box["y"] = Js.Round(e.Y);
        box["width"] = e.Width;
        box["height"] = e.Height;
        box["attributes"] = new JsonArray([.. e.Source.Arr("attributes").AsArrayOrEmpty().Select(attribute => attribute?["name"]?.DeepClone())]);
        if (IsInteger(e.Source.Num("row"))) box["row"] = e.Source.Num("row");
        if (IsInteger(e.Source.Num("col"))) box["col"] = e.Source.Num("col");
        if (e.Source.Arr("pos") is { } pos) box["pos"] = RoundedPos(pos);
        return box;
    }

    // `b` is the measured boundary: its authored object (kind, label, wraps) plus the frame rect.
    public static JsonObject BoundaryBox(JsonObject boundary, Rect frame)
    {
        var box = new JsonObject();
        if (boundary["kind"] is { } kind) box["kind"] = kind.DeepClone();
        if (boundary["label"] is { } label) box["label"] = label.DeepClone();
        box["x"] = Js.Round(frame.X);
        box["y"] = Js.Round(frame.Y);
        box["width"] = Js.Round(frame.Width);
        box["height"] = Js.Round(frame.Height);
        if (boundary["wraps"] is { } wraps) box["wraps"] = wraps.DeepClone();
        return box;
    }

    public static JsonObject ConnectionPath(JsonObject conn, IReadOnlyList<Pt> points, Pt? labelAt)
    {
        var path = new JsonObject
        {
            ["from"] = conn["from"]?.DeepClone(),
            ["to"] = conn["to"]?.DeepClone(),
            ["label"] = conn["label"]?.DeepClone(),
            ["variant"] = conn["variant"]?.DeepClone() ?? "default",
            ["route"] = conn["route"]?.DeepClone() ?? "auto",
            // These points are repair inputs: rounding a fractional port makes a
            // reused waypoint diagonal relative to the actual endpoint.
            ["points"] = new JsonArray([.. points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y))]),
        };
        if (labelAt is { } at) path["labelAt"] = new JsonArray(Js.Round(at.X), Js.Round(at.Y));
        return path;
    }

    // layoutReportFromSvg (layout-report.mjs:73-147): the report read back from the rendered SVG, for dataflow, lifecycle and
    // sequence. Every node reports the box of its first drawn rect, every edge the points its route publishes.
    public static JsonObject FromSvg(string svg, string diagramType)
    {
        var viewBoxMatch = SvgViewBox().Match(svg);
        var nodes = new JsonArray();
        var seenNodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in NodeGroup().Matches(svg))
        {
            var group = TagAttributes(match.Groups[1].Value);
            var id = DecodeEntities(group["data-node-id"]);
            if (!seenNodes.Add(id)) continue;
            var rectTag = FirstRect().Match(match.Groups[2].Value);
            var rect = rectTag.Success ? TagAttributes(rectTag.Value) : [];
            var box = new[] { "x", "y", "width", "height" }.Select(key => rect.TryGetValue(key, out var v) ? Js.ToNumber(v) : double.NaN).ToArray();
            var node = new JsonObject
            {
                ["id"] = id,
                ["label"] = DecodeEntities(group.TryGetValue("data-node-label", out var label) && label.Length > 0 ? label : id),
            };
            if (group.TryGetValue("data-node-kind", out var kind) && kind.Length > 0) node["kind"] = DecodeEntities(kind);
            if (box.All(double.IsFinite)) { node["x"] = box[0]; node["y"] = box[1]; node["width"] = box[2]; node["height"] = box[3]; }
            nodes.Add(node);
        }
        var edges = new JsonArray();
        var seenEdges = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<Dictionary<string, string>?>();
        foreach (Match match in GOrPathTag().Matches(svg))
        {
            var closing = match.Groups[1].Value.Length > 0;
            var attributes = match.Groups[3].Value;
            if (match.Groups[2].Value.Equals("g", StringComparison.OrdinalIgnoreCase))
            {
                if (closing) { if (groups.Count > 0) groups.RemoveAt(groups.Count - 1); }
                else if (!SelfClosing().IsMatch(match.Value))
                {
                    var values = TagAttributes(attributes);
                    groups.Add(values.ContainsKey("data-edge-from") && values.ContainsKey("data-edge-to") ? values : null);
                }
                continue;
            }
            if (closing) continue;
            var path = TagAttributes(attributes);
            if (!path.TryGetValue("data-composition-points", out var route)) continue;
            var from = Get(path, "data-edge-from") ?? Get(path, "data-composition-edge-from");
            var to = Get(path, "data-edge-to") ?? Get(path, "data-composition-edge-to");
            Dictionary<string, string>? parentEdge = null;
            for (var index = groups.Count - 1; index >= 0; index--)
            {
                var group = groups[index];
                if (group is not null && (from is null || from == group["data-edge-from"]) && (to is null || to == group["data-edge-to"]))
                {
                    parentEdge = group;
                    break;
                }
            }
            from ??= Get(parentEdge, "data-edge-from");
            to ??= Get(parentEdge, "data-edge-to");
            if (from is null || to is null) continue;
            var pathId = Get(path, "data-edge-id") ?? Get(path, "data-composition-edge-id");
            var edgeKey = pathId ?? Get(path, "data-edge-key") ?? Get(parentEdge, "data-edge-id") ?? Get(parentEdge, "data-edge-key") ?? $"{from}~{to}";
            if (!seenEdges.Add(edgeKey)) continue;
            var edgeLabel = Get(path, "data-edge-label") ?? Get(parentEdge, "data-edge-label");
            var edge = new JsonObject
            {
                ["id"] = DecodeEntities(pathId ?? Get(parentEdge, "data-edge-id") ?? edgeKey),
                ["from"] = DecodeEntities(from),
                ["to"] = DecodeEntities(to),
            };
            if (edgeLabel is not null) edge["label"] = DecodeEntities(edgeLabel);
            edge["points"] = new JsonArray([.. route.Split(';').Where(point => point.Length > 0)
                .Select(point => (JsonNode?)new JsonArray([.. point.Split(',').Select(n => (JsonNode?)JsonValue.Create(Js.ToNumber(n)))]))]);
            edges.Add(edge);
        }
        var report = new JsonObject { ["ok"] = true, ["diagram_type"] = diagramType, ["contract"] = $"archify-{diagramType}-layout-v1" };
        if (viewBoxMatch.Success)
            report["viewBox"] = new JsonArray([.. Whitespace().Split(viewBoxMatch.Groups[1].Value.Trim()).Skip(2).Select(n => (JsonNode?)JsonValue.Create(Js.ToNumber(n)))]);
        report["nodes"] = nodes;
        report["edges"] = edges;
        return report;
    }

    // `{ ...buildLayoutReport(), ...rendererFailure(error), contract }` (render-architecture.mjs, render-class.mjs): `ok` keeps
    // its slot at index 0.
    internal static LayoutOutcome Failed(RenderContext ctx, JsonObject report, ArchifyDiagnosticException error, string contract)
    {
        var (message, diagnostics, _) = ctx.Diagnostics.RendererFailure(error);
        report["schemaVersion"] = 1;
        report["ok"] = false;
        report["source"] = "renderer";
        report["error"] = message;
        report["diagnostics"] = new JsonArray([.. diagnostics.Select(d => (JsonNode?)d.ToJson())]);
        report["contract"] = contract;
        return new(false, report, message, diagnostics);
    }

    static string? Get(Dictionary<string, string>? values, string key) => values is not null && values.TryGetValue(key, out var value) ? value : null;

    // A later duplicate attribute overwrites the earlier one, as the object assignment does.
    static Dictionary<string, string> TagAttributes(string tag)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Attribute().Matches(tag)) values[match.Groups[1].Value] = match.Groups[2].Value;
        return values;
    }

    static string DecodeEntities(string value) =>
        value.Replace("&quot;", "\"").Replace("&#39;", "'").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&");

    [GeneratedRegex(@"<svg[^>]*\sviewBox=""([^""]*)""")] private static partial Regex SvgViewBox();
    [GeneratedRegex(@"<g\b([^>]*\bdata-node-id=""[^""]*""[^>]*)>([\s\S]*?)</g>")] private static partial Regex NodeGroup();
    [GeneratedRegex(@"<rect\b[^>]*>")] private static partial Regex FirstRect();
    [GeneratedRegex(@"<(/?)(g|path)\b([^>]*)>", RegexOptions.IgnoreCase)] private static partial Regex GOrPathTag();
    [GeneratedRegex(@"/\s*>$")] private static partial Regex SelfClosing();
    [GeneratedRegex(@"([a-zA-Z_:][-a-zA-Z0-9_:.]*)=""([^""]*)""")] private static partial Regex Attribute();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}
