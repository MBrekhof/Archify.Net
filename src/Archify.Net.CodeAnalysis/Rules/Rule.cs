using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/index.mjs: every rule is { code, dimension, severity, confidence, version?, enabled?(config, facts),
// run({ graph, config, facts }) -> Finding[] }. A rule without `enabled` always runs.
public sealed record Rule(string Code, string Dimension, string Severity, double Confidence, int? Version,
    Func<JsonObject, JsonObject?, bool>? Enabled, Func<JsonObject, JsonObject, JsonObject?, List<JsonObject>> Run)
{
    // RULES: the order rules run in; findings are sorted afterwards, so it never changes an id.
    public static readonly IReadOnlyList<Rule> All =
        [ImportCycle.Rule, Cycle.Rule, Hub.Rule, Concentration.Rule, InternalLeak.Rule, Boundary.Rule, ComplexityFunction.Rule, DuplicateBlock.Rule];
}

// Small JS idioms the rules share.
internal static class R
{
    // `[...xs].sort()` (default sort, UTF-16 code units)
    public static List<string> Sorted(IEnumerable<string> values) { var list = values.ToList(); Js.SortDefault(list); return list; }

    // `.sort(compareText)` (stable)
    public static List<string> SortedText(IEnumerable<string> values) { var list = values.ToList(); Js.Sort(list, (a, b) => Ca.CompareText(a, b)); return list; }

    public static JsonArray Arr(IEnumerable<JsonNode?> items) => new([.. items]);

    // `...Object.fromEntries(flags.filter((flag) => source[flag]).map((flag) => [flag, true]))`
    public static void Flags(JsonObject target, JsonObject source, params string[] flags)
    {
        foreach (var flag in flags) if (source[flag].Truthy()) target[flag] = true;
    }

    public static JsonNode? Clone(JsonNode? node) => node?.DeepClone();

    // `a?.b?.c`: an object path, null when a step is missing or not an object.
    public static JsonNode? Path(JsonNode? node, params string[] keys)
    {
        foreach (var key in keys) node = node is JsonObject o ? o[key] : null;
        return node;
    }

    // `key in obj` / `obj[key] !== undefined` for a JSON object (a present null counts).
    public static bool Has(JsonNode? node, string key) => node is JsonObject o && o.ContainsKey(key);

    public static bool IsNumber(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number;

    // Number.isSafeInteger
    public static bool IsSafeInteger(JsonNode? n) => Ca.IsInteger(n) && Math.Abs(n!.D()) <= 9007199254740991;

    public static string Plural(double n, string one, string many) => n == 1 ? one : many;
}
