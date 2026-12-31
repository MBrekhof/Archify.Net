using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// element-details.mjs (v3.5.0): the authored `detail` of nodes and relationships, written into the drawing's hooks and description.
public static class ElementDetails
{
    static readonly Regex Hook = JsRegex.Rx("<[^<>]*? (data-(node-id|edge-key)=\"([^\"]+)\")[^<>]*>");
    static readonly Regex AuthoredIndex = JsRegex.Rx(" data-edge-authored-index=\"(\\d+)\"");

    static string? Truthy(string? value) => string.IsNullOrEmpty(value) ? null : value;

    public static string ClaimText(JsonObject item) => string.Join(" — ", new[]
    {
        item.Str("label") ?? item.Str("title") ?? item.Str("name"), item.Str("condition"), item.Str("note"), item.Str("detail"),
    }.Where(part => Truthy(part) is not null));

    // Match only the renderer's semantic hooks. Labels need not be unique and
    // parallel relationships need not have authored IDs.
    public static string WithElementDetails(string svg, DiagramType type, JsonObject diagram)
    {
        var (nodes, edges) = (new Dictionary<string, string>(StringComparer.Ordinal), new Dictionary<string, string>(StringComparer.Ordinal));
        var descriptions = new List<string>();
        foreach (var node in (NodeCollections.Of(type.Name()) is { } nodeKey ? diagram[nodeKey] : null).AsArrayOrEmpty().OfType<JsonObject>())
        {
            if (Truthy(node.Str("detail")) is not { } detail || node.Str("id") is not { } id) continue;
            nodes[id] = detail;
            descriptions.Add($"{id} · {ClaimText(node)}");
        }
        var index = -1;
        foreach (var entry in (type.RelationshipCollection() is { } edgeKey ? diagram[edgeKey] : null).AsArrayOrEmpty())
        {
            index++;
            if (entry is not JsonObject edge || Truthy(edge.Str("detail")) is not { } detail) continue;
            edges[Js.Num(index)] = detail;
            descriptions.Add($"{edge.Str("id") ?? $"#{Js.Num(index + 1)}"} · {edge.Str("from")} → {edge.Str("to")} · {ClaimText(edge)}");
        }
        if (descriptions.Count == 0) return svg;
        var detailed = Hook.Replace(svg, match =>
        {
            var (tag, hook, id) = (match.Value, match.Groups[1].Value, match.Groups[3].Value);
            var node = match.Groups[2].Value == "node-id";
            var key = !node && AuthoredIndex.Match(tag) is { Success: true } authored ? authored.Groups[1].Value : id;
            if (!(node ? nodes : edges).TryGetValue(key, out var value)) return tag;
            var escaped = Utils.Esc(value).Replace("\r", "&#13;", StringComparison.Ordinal).Replace("\n", "&#10;", StringComparison.Ordinal);
            return ReplaceFirst(tag, hook, $"{hook} data-{(node ? "node" : "edge")}-detail=\"{escaped}\"");
        });
        return ReplaceFirst(detailed, "</desc>", $"\n{Utils.Esc(string.Join("\n", descriptions))}</desc>");
    }

    static string ReplaceFirst(string text, string old, string replacement) =>
        text.IndexOf(old, StringComparison.Ordinal) is >= 0 and var at ? $"{text[..at]}{replacement}{text[(at + old.Length)..]}" : text;
}
