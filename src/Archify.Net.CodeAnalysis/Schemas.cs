using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// schemas/validate.mjs + schemas/semantics.mjs: shape (ajv, through Core's SchemaValidator), then identity and reference
// invariants. Errors are { path, message, params } in that key order; [] when valid.
public static partial class Schemas
{
    static readonly Dictionary<string, string> Ids = new[] { "raw-facts", "module-graph", "findings", "baseline", "ai-task" }
        .ToDictionary(name => name, name => SchemaValidator.Register(Resource($"schemas/{name}.schema.json")));

    public static string Resource(string path)
    {
        using var stream = typeof(Schemas).Assembly.GetManifestResourceStream($"code-analysis/{path}")
            ?? throw new FileNotFoundException($"Embedded resource code-analysis/{path} missing");
        using var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }

    public static JsonArray Errors(string name, JsonNode? data)
    {
        var errors = SchemaValidator.Errors(Ids[name], data);
        if (errors.Count == 0) return Semantics.Errors(name, data!.AsObject());
        return [.. errors.Select(e => (JsonNode?)new JsonObject
        {
            ["path"] = e.InstancePath.Length > 0 ? e.InstancePath : "/", ["message"] = e.Message, ["params"] = e.Params.DeepClone(),
        })];
    }

    // errors.slice(0, 20)
    public static JsonArray First20(JsonArray errors) => [.. errors.Take(20).Select(e => e?.DeepClone())];
}

// core/source-range.mjs: exact captured spans, UTF-16 columns and the producer's line-break policy.
public static partial class SourceRange
{
    [GeneratedRegex(@"\n")] private static partial Regex LfBreak();
    [GeneratedRegex(@"\r\n?|\n")] private static partial Regex CrlfBreak();
    [GeneratedRegex(@"\r\n?|[\n\u2028\u2029]")] private static partial Regex TsBreak();

    static (List<int> lengths, List<int> offsets) LineIndex(string text, Regex policy)
    {
        List<int> lengths = [], offsets = [0];
        var offset = 0;
        foreach (Match ending in policy.Matches(text))
        {
            lengths.Add(ending.Index - offset);
            offset = ending.Index + ending.Length;
            offsets.Add(offset);
        }
        lengths.Add(text.Length - offset);
        // The original line matcher also matched an empty string at EOF. A trailing break already contributes that line.
        if (offset < text.Length) { offsets.Add(text.Length); lengths.Add(0); }
        return (lengths, offsets);
    }

    public static string? RangeText(string? text, JsonNode? range, string? language)
    {
        if (text is null || range is not JsonObject) return null;
        JsonNode?[] parts = [range["line"], range["column"], range["endLine"], range["endColumn"]];
        if (!parts.All(v => Ca.IsInteger(v) && v!.D() > 0)) return null;
        var (line, column, endLine, endColumn) = ((int)parts[0]!.D(), (int)parts[1]!.D(), (int)parts[2]!.D(), (int)parts[3]!.D());
        if (endLine < line || (endLine == line && endColumn <= column)) return null;
        var policy = language == "ts" ? TsBreak() : language is "go" or "rust" ? LfBreak() : CrlfBreak();
        var (lengths, offsets) = LineIndex(text, policy);
        if (endLine > lengths.Count || column > lengths[line - 1] + 1 || endColumn > lengths[endLine - 1] + 1) return null;
        var start = offsets[line - 1] + column - 1;
        var end = offsets[endLine - 1] + endColumn - 1;
        return end > start ? text[start..end] : "";
    }

    public static bool ValidSourceRange(string? text, JsonNode? fn, string? language)
    {
        var range = fn?["sourceRange"];
        if (range is null || !Same(range["line"], fn!["line"]) || !Same(range["endLine"], fn["endLine"])) return false;
        var slice = RangeText(text, range, language);
        return slice is not null && Ca.Sha256(slice) == range.Str("sha256");
    }

    // `a === b` over JSON scalars (undefined === undefined).
    internal static bool Same(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonValue x, JsonValue y) when x.TryGetValue<string>(out var s) => y.TryGetValue<string>(out var t) && s == t,
        (JsonValue x, JsonValue y) when x.GetValueKind() == System.Text.Json.JsonValueKind.Number =>
            y.GetValueKind() == System.Text.Json.JsonValueKind.Number && x.D() == y.D(),
        (JsonValue x, JsonValue y) => x.GetValueKind() == y.GetValueKind(),
        _ => ReferenceEquals(a, b),
    };
}
