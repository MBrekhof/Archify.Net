using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/complexity/function.mjs: functions whose cyclomatic complexity or block nesting reaches the configured
// thresholds. A maintenance signal, not a defect, so the strongest level is a warning. Runs only when the extractor
// measured functions (facts.functions present). Thresholds: rules.complexity.function.{info,warning}.{complexity,nesting}.
public static class ComplexityFunction
{
    public const string Code = "complexity/function";
    const string Dimension = "complexity", Severity = "warning";
    const double Confidence = 1;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, null, Enabled, Run);

    public sealed record Level(double Complexity, double Nesting)
    {
        public JsonObject ToJson() => new() { ["complexity"] = Complexity, ["nesting"] = Nesting };
    }

    public static bool Enabled(JsonObject config, JsonObject? facts) => facts is not null && facts["functions"] is JsonArray;

    // A threshold must be a whole number of 0 or more; anything else would compare as NaN and silently match nothing.
    static double WholeNumber(JsonNode? value, string where)
    {
        if (Ca.IsInteger(value) && value!.D() >= 0) return value!.D();
        throw Ca.Fail("config/threshold-invalid", $"The complexity threshold \"{where}\" must be a whole number of 0 or more, got {Js.Stringify(value)}.",
            new JsonObject { ["option"] = where }, new JsonObject { ["value"] = R.Clone(value) }, "set it to a whole number, or remove it to use the default");
    }

    public static (Level info, Level warning) Thresholds(JsonObject? config)
    {
        var custom = R.Path(config, "rules", "complexity", "function");
        Level Of(string name, Level defaults)
        {
            var source = custom is JsonObject o ? o[name] : null;
            return new(
                R.Has(source, "complexity") ? WholeNumber(source!["complexity"], $"rules.complexity.function.{name}.complexity") : defaults.Complexity,
                R.Has(source, "nesting") ? WholeNumber(source!["nesting"], $"rules.complexity.function.{name}.nesting") : defaults.Nesting);
        }
        return (Of("info", new(15, 5)), Of("warning", new(25, 6)));
    }

    public static List<JsonObject> Run(JsonObject graph, JsonObject config, JsonObject? facts)
    {
        if (!Enabled(config, facts)) return [];
        var (info, warning) = Thresholds(config);
        var excluded = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var skip = facts!["files"].AsArrayOrEmpty().Where(f => f!.Str("role") is { } role && excluded.Contains(role)).Select(f => f!.Str("path")!).ToHashSet();
        static bool Reaches(JsonObject fn, Level level) => fn["complexity"]!.D() >= level.Complexity || fn["nesting"]!.D() >= level.Nesting;
        // Keep a function that reaches either level: a warning threshold may sit below the info threshold.
        var functions = facts["functions"]!.AsArray().Cast<JsonObject>()
            .Where(fn => !skip.Contains(fn.Str("file")!) && (Reaches(fn, info) || Reaches(fn, warning))).ToList();
        Js.Sort(functions, (a, b) => b["complexity"]!.D() - a["complexity"]!.D() is var c and not 0 ? c
            : b["nesting"]!.D() - a["nesting"]!.D() is var n and not 0 ? n
            : Ca.CompareText(a.Str("file")!, b.Str("file")!) is var t and not 0 ? t
            : a["line"]!.D() - b["line"]!.D());
        return [.. functions.Select(fn =>
        {
            var isWarning = Reaches(fn, warning);
            var level = isWarning ? warning : info;
            var length = fn["endLine"]!.D() - fn["line"]!.D() + 1;
            var why = string.Join(" and ", new[]
            {
                fn["complexity"]!.D() >= level.Complexity ? $"cyclomatic complexity {Js.String(fn["complexity"])}" : null,
                fn["nesting"]!.D() >= level.Nesting ? $"nesting depth {Js.String(fn["nesting"])}" : null,
            }.Where(s => s is not null));
            return new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = isWarning ? "warning" : "info", ["confidence"] = Confidence,
                ["message"] = $"{Js.String(fn["qualname"])} in {fn.Str("file")} has {why} ({Js.Num(length)} lines). More independent paths make it harder to read and to test fully; this is a maintenance signal, not a defect.",
                ["subject"] = new JsonObject { ["file"] = fn.Str("file"), ["function"] = R.Clone(fn["qualname"]), ["line"] = R.Clone(fn["line"]), ["endLine"] = R.Clone(fn["endLine"]) },
                ["evidence"] = new JsonObject
                {
                    ["threshold"] = level.ToJson(),
                    // Both levels: the finding goes away only below both levels, whatever level it was reported at.
                    ["thresholds"] = new JsonObject { ["info"] = info.ToJson(), ["warning"] = warning.ToJson() },
                    ["complexity"] = R.Clone(fn["complexity"]),
                    ["nesting"] = R.Clone(fn["nesting"]),
                    ["deepestLine"] = R.Clone(fn["deepestLine"]),
                    ["length"] = length,
                },
                ["supportedFixes"] = Ca.Strings([
                    "start at the deepest nested block: extract it into a named helper with its own tests",
                    "replace long if/elif chains on one value with a lookup table or dispatch",
                    "return early for edge cases so the main path is not nested",
                    "if the branching is inherent, raise the threshold in the analysis config rather than splitting artificially",
                ]),
            };
        })];
    }
}
