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
        if (boundary["id"] is { } id) box["id"] = id.DeepClone();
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

    // layoutReportFromSvg: the report read back from the rendered SVG, for dataflow, lifecycle and
    // sequence. Every node reports its shape bounds, every edge the points its route publishes.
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
            var node = new JsonObject
            {
                ["id"] = id,
                ["label"] = DecodeEntities(group.TryGetValue("data-node-label", out var label) && label.Length > 0 ? label : id),
            };
            if (group.TryGetValue("data-node-kind", out var kind) && kind.Length > 0) node["kind"] = DecodeEntities(kind);
            if (NodeBounds(match.Groups[2].Value) is { } box) { node["x"] = box.X; node["y"] = box.Y; node["width"] = box.Width; node["height"] = box.Height; }
            nodes.Add(node);
        }
        var edges = new JsonArray();
        var byId = new Dictionary<string, JsonObject>(StringComparer.Ordinal);   // lookup only
        var groups = new List<(string From, string To, string? Id, string? Key, string? Label)?>();
        foreach (Match match in GOrPathTag().Matches(svg))
        {
            var isGroup = match.Groups[2].Value.Equals("g", StringComparison.OrdinalIgnoreCase);
            if (match.Groups[1].Value.Length > 0)
            {
                if (isGroup && groups.Count > 0) groups.RemoveAt(groups.Count - 1);
                continue;
            }
            var values = TagAttributes(match.Groups[3].Value);
            var from = Get(values, "data-edge-from") ?? Get(values, "data-composition-edge-from");
            var to = Get(values, "data-edge-to") ?? Get(values, "data-composition-edge-to");
            var id = Get(values, "data-edge-id") ?? Get(values, "data-composition-edge-id");
            var edgeLabel = Get(values, "data-edge-label");
            if (isGroup)
            {
                if (!SelfClosing().IsMatch(match.Value)) groups.Add(from is not null && to is not null ? (from, to, id, Get(values, "data-edge-key"), edgeLabel) : null);
            }
            else
            {
                for (var index = groups.Count - 1; index >= 0; index--)
                {
                    if (groups[index] is not { } parent || (from is not null && from != parent.From) || (to is not null && to != parent.To)) continue;
                    from ??= parent.From;
                    to ??= parent.To;
                    id ??= parent.Id ?? Get(values, "data-edge-key") ?? parent.Key;
                    edgeLabel ??= parent.Label;
                    break;
                }
            }
            if (from is null || to is null) continue;
            var route = Get(values, "data-composition-points");
            if (route is null && edgeLabel is null) continue;
            // A separate label group can precede or follow the routed path.
            id ??= Get(values, "data-edge-key") ?? $"{from}~{to}";
            if (!byId.TryGetValue(id, out var edge))
                byId[id] = edge = new JsonObject { ["id"] = DecodeEntities(id), ["from"] = DecodeEntities(from), ["to"] = DecodeEntities(to) };
            if (edgeLabel is not null) edge["label"] = DecodeEntities(edgeLabel);
            if (route is null || edge.ContainsKey("points")) continue;
            edge["points"] = new JsonArray([.. route.Split(';').Where(point => point.Length > 0)
                .Select(point => (JsonNode?)new JsonArray([.. point.Split(',').Select(n => (JsonNode?)JsonValue.Create(Js.ToNumber(n)))]))]);
            edges.Add(edge);
        }
        var report = new JsonObject { ["ok"] = true, ["diagram_type"] = diagramType, ["contract"] = $"archify-{diagramType}-layout-v1" };
        if (viewBoxMatch.Success)
            report["viewBox"] = new JsonArray([.. Separators().Split(viewBoxMatch.Groups[1].Value.Trim()).Skip(2).Select(n => (JsonNode?)JsonValue.Create(Js.ToNumber(n)))]);
        report["nodes"] = nodes;
        report["edges"] = edges;
        return report;
    }

    internal const string V2Contract = "archify-layout/v2";

    // The edge id of a v2 report: a repeated id gets `#1`, `#2`, …
    internal static string EdgeId(Dictionary<string, int> counts, string baseId)
    {
        var seen = counts.GetValueOrDefault(baseId);
        counts[baseId] = seen + 1;
        return seen == 0 ? baseId : $"{baseId}#{Js.Num(seen)}";
    }

    // layoutReportToV2 for its one caller, the workflow receipt: nodes and edges without labels, no groups, and labels that are
    // placed by their text anchor. `labelEdges` holds the edge index of each label.
    internal static JsonObject WorkflowV2(JsonObject report, int[] labelEdges)
    {
        // Match workflow-layout.mjs (EDGE_LABEL_ASCENT=10, EDGE_LABEL_HEIGHT=14) and wrapped-lines.mjs.
        const double ascent = 10, lineHeight = 14;
        var labels = report["labels"].AsArrayOrEmpty().OfType<JsonObject>().Zip(labelEdges)
            .Where(pair => ((string[])["x", "y", "width", "height"]).All(key => pair.First.Num(key) is { } value && double.IsFinite(value)))
            .ToDictionary(pair => pair.Second, pair => pair.First);
        var nodes = new JsonArray();
        foreach (var (index, source) in report["nodes"].AsArrayOrEmpty().OfType<JsonObject>().Index())
        {
            var id = source["id"] is { } given ? Js.String(given) : $"node-{Js.Num(index)}";
            var node = new JsonObject { ["id"] = id, ["external_id"] = id, ["kind"] = source["lane"].Truthy() ? "lane-node" : "node", ["label"] = id };
            foreach (var key in (string[])["x", "y", "width", "height"]) if (source.Num(key) is { } value && double.IsFinite(value)) node[key] = value;
            if (IsInteger(source.Num("col"))) node["col"] = source.Num("col");
            nodes.Add(node);
        }
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
        var edges = new JsonArray();
        foreach (var (index, source) in report["edges"].AsArrayOrEmpty().OfType<JsonObject>().Index())
        {
            var (from, to) = (Js.String(source["from"]), Js.String(source["to"]));
            var authoredId = source["id"] is { } given && Js.String(given) is { Length: > 0 } text ? text : null;
            var id = EdgeId(counts, authoredId ?? $"{from}->{to}");
            var edge = new JsonObject { ["id"] = id, ["external_id"] = authoredId ?? id, ["from"] = from, ["to"] = to, ["variant"] = "default" };
            var label = labels.GetValueOrDefault(index);
            if (label is not null) edge["label"] = Js.String(label["label"]);
            edge["points"] = source["points"]?.DeepClone() ?? new JsonArray();
            if (label is not null)
            {
                var (x, y, width, height) = (label.Num("x")!.Value, label.Num("y")!.Value, label.Num("width")!.Value, label.Num("height")!.Value);
                edge["label_rect"] = new JsonObject
                {
                    ["x"] = x - width / 2, ["y"] = y - ascent - (height - lineHeight) / 2, ["width"] = width, ["height"] = height, ["anchor"] = new JsonArray(x, y),
                };
            }
            edges.Add(edge);
        }
        return new()
        {
            ["contract"] = V2Contract, ["ok"] = report["ok"]!.DeepClone(), ["diagram_type"] = "workflow", ["quality_profile"] = "standard",
            ["viewBox"] = report["viewBox"] is JsonArray { Count: >= 2 } box ? new JsonArray(box[0]!.DeepClone(), box[1]!.DeepClone()) : null,
            ["layout_meta"] = new JsonObject { ["mode"] = "auto" }, ["nodes"] = nodes, ["groups"] = new JsonArray(), ["edges"] = edges,
            ["diagnostics"] = report["diagnostics"]!.DeepClone(),
        };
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
        if (!report.ContainsKey("contract")) report["contract"] = contract;
        return new(false, report, message, diagnostics);
    }

    // svgNodeBounds: the first rect, else the first circle, else the first polygon.
    static Rect? NodeBounds(string body)
    {
        double[]? Numbers(Regex shape, params string[] keys)
        {
            if (shape.Match(body) is not { Success: true } tag) return null;
            var values = TagAttributes(tag.Value);
            var numbers = keys.Select(key => values.TryGetValue(key, out var v) ? Js.ToNumber(v) : double.NaN).ToArray();
            return numbers.All(double.IsFinite) ? numbers : null;
        }
        if (Numbers(FirstRect(), "x", "y", "width", "height") is { } rect) return new(rect[0], rect[1], rect[2], rect[3]);
        if (Numbers(FirstCircle(), "cx", "cy", "r") is { } circle) return new(circle[0] - circle[2], circle[1] - circle[2], 2 * circle[2], 2 * circle[2]);
        if (FirstPolygon().Match(body) is not { Success: true } polygon || Get(TagAttributes(polygon.Value), "points") is not { } list) return null;
        var points = Separators().Split(Js.Trim(list)).Select(Js.ToNumber).ToList();
        if (points.Count % 2 != 0 || !points.All(double.IsFinite)) return null;
        var (xs, ys) = (points.Where((_, index) => index % 2 == 0).ToList(), points.Where((_, index) => index % 2 == 1).ToList());
        var (x, y) = (xs.Min(), ys.Min());
        return new(x, y, Math.Max(1, xs.Max() - x), Math.Max(1, ys.Max() - y));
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
    [GeneratedRegex(@"<circle\b[^>]*>")] private static partial Regex FirstCircle();
    [GeneratedRegex(@"<polygon\b[^>]*>")] private static partial Regex FirstPolygon();
    [GeneratedRegex(@"[\s,]+")] private static partial Regex Separators();
}
