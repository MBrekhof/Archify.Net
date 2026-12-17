using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/redundancy/duplicate-block.mjs + the config half of redundancy/jscpd.mjs (duplicateOptions,
// DUPLICATE_RULE). Port decision (PORT-040): the jscpd scan is not ported; Evaluate fails with duplicates/not-ported
// where upstream would run it. Config validation keeps upstream's duplicates/config-invalid diagnostics.
public static class DuplicateBlock
{
    public const string Code = "redundancy/duplicate-block";   // jscpd.mjs DUPLICATE_RULE
    const string Dimension = "redundancy", Severity = "warning";
    const double Confidence = 1;

    // ponytail: Run gets no scan result (the scan is not ported, and Evaluate fails before running an active rule).
    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, 1, (config, _) => Enabled(config), (_, _, _) => Run(null));

    public static bool Enabled(JsonObject config) => DuplicateOptions(config) is not null;

    // jscpd.mjs DEFAULTS
    static readonly JsonObject Defaults = new() { ["executable"] = "jscpd", ["minTokens"] = 50, ["minLines"] = 5, ["identifiers"] = "exact", ["timeoutMs"] = 30000, ["maxFileBytes"] = 1000000 };

    public static JsonObject? DuplicateOptions(JsonObject? config)
    {
        if (!R.Has(config, "duplicates")) return null;
        var raw = config!["duplicates"];
        static Exception Invalid(string field, string message) => Ca.Fail("duplicates/config-invalid", $"duplicates.{field} {message}",
            new JsonObject { ["setting"] = $"duplicates.{field}" }, null, "correct the duplicate detection configuration");
        if (raw is not JsonObject o) throw Invalid("enabled", "must be configured in an object.");
        if (o["enabled"] is not JsonValue enabledValue || !enabledValue.TryGetValue<bool>(out var enabled)) throw Invalid("enabled", "must be true or false.");
        if (!enabled) return null;
        // ponytail: Object.keys puts integer-like keys first in V8; JsonObject keeps document order.
        foreach (var (key, _) in o) if (key != "enabled" && !Defaults.ContainsKey(key)) throw Invalid(key, "is not a supported setting.");
        var options = Defaults.DeepClone().AsObject();
        foreach (var (key, value) in o) options[key] = R.Clone(value);
        foreach (var (key, max) in new[] { ("minTokens", 1000000), ("minLines", 1000000), ("timeoutMs", 300000), ("maxFileBytes", 100000000) })
            if (!R.IsSafeInteger(options[key]) || options[key]!.D() < 1 || options[key]!.D() > max) throw Invalid(key, $"must be a whole number from 1 to {max}.");
        if (options.Str("identifiers") is not ("exact" or "consistent")) throw Invalid("identifiers", "must be \"exact\" or \"consistent\".");
        if (options.Str("executable") is not { } executable || Js.Trim(executable).Length == 0 || executable.Contains('\0')) throw Invalid("executable", "must name the jscpd executable.");
        // ponytail: upstream resolves a relative executable path against the cwd here; without the scan nothing runs it.
        return options;
    }

    public static List<JsonObject> Run(JsonObject? duplicates) => [.. duplicates.Arr("pairs").AsArrayOrEmpty().Select(p =>
    {
        var pair = p!.AsObject();
        var locations = pair["locations"]!.AsArray();
        var settings = duplicates!["analysis"]!["settings"]!;
        return new JsonObject
        {
            ["code"] = Code, ["dimension"] = Dimension, ["severity"] = Severity, ["confidence"] = Confidence,
            ["message"] = $"{Js.String(pair["tokens"])} tokens match in {string.Join(" and ", locations.Select(l => $"{Js.String(l!["file"])}:{Js.String(l["line"])}"))} ({Js.String(pair["kind"])}). Review whether the repeated code should change together; a match does not prove a defect.",
            ["subject"] = new JsonObject { ["files"] = Ca.Strings(R.Sorted(locations.Select(l => l!.Str("file")!).Distinct())), ["locations"] = locations.DeepClone() },
            ["evidence"] = new JsonObject
            {
                ["threshold"] = new JsonObject { ["minTokens"] = R.Clone(settings["minTokens"]), ["minLines"] = R.Clone(settings["minLines"]) },
                ["engine"] = R.Clone(duplicates["analysis"]!["engine"]), ["identifiers"] = R.Clone(settings["identifiers"]),
                ["kind"] = R.Clone(pair["kind"]), ["tokens"] = R.Clone(pair["tokens"]), ["lines"] = R.Clone(pair["lines"]),
            },
            ["supportedFixes"] = Ca.Strings([
                "compare both source ranges and their callers before deciding whether the repetition is intentional",
                "if both copies implement the same contract, share that behavior with tests preserving the differences that matter",
                "retain intentional copies with an explained baseline acceptance instead of changing detection settings to hide them",
            ]),
        };
    })];
}
