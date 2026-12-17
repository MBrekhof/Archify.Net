using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/architecture/boundary.mjs: layers are declared as path globs, with rules saying which layers may not
// depend on which; every resolved file-level import between layers is checked. Opt-in: without `boundaries` the rule
// does not run (reported as not checked, never clean). A rule lists `disallow` or `allow`; a file matching several
// layers belongs to the first declared. Type-only imports count (the evidence marks them).
public static class Boundary
{
    public const string Code = "architecture/boundary";
    const string Dimension = "architecture", Severity = "warning";
    const double Confidence = 1;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, null, (config, _) => Enabled(config), Run);

    public static bool Enabled(JsonObject? config) => config is not null && config["boundaries"].Truthy();

    public static List<JsonObject> Run(JsonObject graph, JsonObject config, JsonObject? facts)
    {
        if (facts is null || !Enabled(config)) return [];
        var spec = ParseBoundaries(config["boundaries"]);
        var layerOf = LayerResolver(spec["layers"]!.AsArray());
        var rules = spec["rules"]!.AsArray().Cast<JsonObject>().ToList();
        var excluded = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var skip = facts["files"].AsArrayOrEmpty().Where(f => f!.Str("role") is { } role && excluded.Contains(role)).Select(f => f!.Str("path")!).ToHashSet();

        var violations = new Dictionary<string, (string from, string to, JsonObject rule, List<JsonObject> imports)>();
        foreach (var imp in facts["imports"].AsArrayOrEmpty().Cast<JsonObject>())
        {
            if (!imp["resolved"].Truthy() || skip.Contains(imp.Str("from")!) || skip.Contains(imp.Str("to")!)) continue;
            var from = layerOf(imp.Str("from")!);
            var to = layerOf(imp.Str("to")!);
            if (from is null || to is null || from == to) continue;
            var rule = rules.FirstOrDefault(r => r.Str("from") == from && Forbids(r, to));
            if (rule is null) continue;
            var key = $"{from}\0{to}";
            if (!violations.ContainsKey(key)) violations[key] = (from, to, rule, []);
            var item = new JsonObject { ["file"] = imp.Str("from"), ["line"] = R.Clone(imp["line"]), ["to"] = imp.Str("to") };
            R.Flags(item, imp, "typeOnly", "lazy", "conditional");
            violations[key].imports.Add(item);
        }

        var ordered = violations.Values.ToList();
        Js.Sort(ordered, (a, b) => Ca.CompareText(a.from, b.from) is var c and not 0 ? c : Ca.CompareText(a.to, b.to));
        return [.. ordered.Select(v =>
        {
            var (from, to, rule, imports) = v;
            Js.Sort(imports, (a, b) => Ca.CompareText(a.Str("file")!, b.Str("file")!) is var c and not 0 ? c
                : a["line"]!.D() - b["line"]!.D() is var d and not 0 ? d : Ca.CompareText(a.Str("to")!, b.Str("to")!));
            var files = R.SortedText(imports.Select(i => i.Str("file")!).Distinct());
            var reason = rule["reason"].Truthy() ? Js.String(rule["reason"]) : $"{from} must not depend on {to}";
            var n = imports.Count;
            return new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = Severity, ["confidence"] = Confidence,
                ["message"] = $"{n} import{(n == 1 ? "" : "s")} in {files.Count} file{(files.Count == 1 ? "" : "s")} of layer \"{from}\" depend{(n == 1 ? "s" : "")} on layer \"{to}\", which the configured rule forbids: {reason}.",
                ["subject"] = new JsonObject { ["boundary"] = new JsonObject { ["from"] = from, ["to"] = to } },
                ["evidence"] = new JsonObject
                {
                    ["threshold"] = null,
                    ["rule"] = RuleEcho(rule),
                    ["totalImports"] = n,
                    ["files"] = Ca.Strings(files),
                    ["imports"] = R.Arr(imports),
                },
                ["supportedFixes"] = Ca.Strings([
                    $"move what {from} needs behind an interface owned by {from} or by a layer it may depend on",
                    $"move the shared code into a layer both {from} and {to} may depend on",
                    "if the dependency is intended, update the boundary rule in the analysis config",
                ]),
            };
        })];
    }

    // { from, ...(allow ? { allow } : { disallow }), ...(reason ? { reason } : {}) }
    static JsonObject RuleEcho(JsonObject rule)
    {
        var echo = new JsonObject { ["from"] = R.Clone(rule["from"]) };
        if (rule["allow"].Truthy()) echo["allow"] = R.Clone(rule["allow"]); else echo["disallow"] = R.Clone(rule["disallow"]);
        if (rule["reason"].Truthy()) echo["reason"] = R.Clone(rule["reason"]);
        return echo;
    }

    static bool Forbids(JsonObject rule, string to) =>
        rule["allow"] is JsonArray allow ? !Ca.StringItems(allow).Contains(to) : Ca.StringItems(rule["disallow"]).Contains(to);

    // Files per declared layer (first matching layer wins), for coverage: a layer matching nothing usually means a
    // mistyped glob, not a clean boundary.
    public static JsonObject LayerCounts(JsonNode? raw, JsonArray files)
    {
        var spec = ParseBoundaries(raw);
        var layers = spec["layers"]!.AsArray();
        var layerOf = LayerResolver(layers);
        var counts = layers.ToDictionary(l => l!.Str("name")!, _ => 0);
        foreach (var f in Ca.StringItems(files)) if (layerOf(f) is { } layer) counts[layer] += 1;
        return new JsonObject
        {
            ["layers"] = R.Arr(layers.Select(l => (JsonNode?)new JsonObject { ["name"] = l!.Str("name"), ["files"] = counts[l.Str("name")!] })),
            ["rules"] = spec["rules"]!.AsArray().Count,
        };
    }

    static Func<string, string?> LayerResolver(JsonArray layers)
    {
        var matchers = layers.Select(l => (name: l!.Str("name")!, match: Glob.Matcher(Ca.StringItems(l!["globs"])))).ToList();
        var cache = new Dictionary<string, string?>();
        return file =>
        {
            if (!cache.TryGetValue(file, out var layer)) cache[file] = layer = matchers.FirstOrDefault(m => m.match(file)).name;
            return layer;
        };
    }

    // Validates the config and returns { layers: [{ name, globs }], rules }. Invalid configuration stops the analysis
    // with a diagnostic rather than silently checking less than the reader asked for.
    public static JsonObject ParseBoundaries(JsonNode? raw)
    {
        static Exception Invalid(string message, JsonObject? evidence = null) => Ca.Fail("config/boundaries-invalid", message,
            new JsonObject { ["option"] = "boundaries" }, evidence,
            "see \"Architecture boundaries\" in the code-analysis usage guide for the expected shape");
        if (raw is not JsonObject spec) throw Invalid("\"boundaries\" must be an object with \"layers\" and \"rules\".");
        if (spec["layers"] is not JsonObject rawLayers || rawLayers.Count == 0) throw Invalid("\"boundaries.layers\" must name at least one layer.");
        // ponytail: Object.entries puts integer-like layer names first in V8; JsonObject keeps document order.
        var layers = new JsonArray();
        foreach (var (name, globs) in rawLayers)
        {
            JsonNode? list = Ca.IsString(globs) ? new JsonArray(globs!.GetValue<string>()) : globs;
            if (list is not JsonArray items || items.Count == 0 || !items.All(g => Ca.IsString(g) && g!.GetValue<string>().Length > 0))
                throw Invalid($"Layer \"{name}\" needs one or more path globs.", new JsonObject { ["layer"] = name });
            layers.Add(new JsonObject { ["name"] = name, ["globs"] = items.DeepClone() });
        }
        var names = rawLayers.Select(kv => kv.Key).ToList();
        JsonArray Known() => Ca.Strings(names);
        if (spec["rules"] is not JsonArray rawRules || rawRules.Count == 0) throw Invalid("\"boundaries.rules\" must list at least one rule.");
        var rules = new JsonArray();
        for (var index = 0; index < rawRules.Count; index++)
        {
            var r = rawRules[index];
            if (r is not (JsonObject or JsonArray)) throw Invalid($"Rule {index + 1} must be an object.", new JsonObject { ["rule"] = index });
            // An array passes `typeof r === 'object'`; every property read on it is undefined.
            var o = r as JsonObject;
            var fromNode = o?["from"];
            if (!(Ca.IsString(fromNode) && names.Contains(fromNode!.GetValue<string>())))
                throw Invalid($"Rule {index + 1} names unknown layer \"{(R.Has(o, "from") ? Js.String(fromNode) : "undefined")}\" in \"from\".", new JsonObject { ["rule"] = index, ["known"] = Known() });
            var hasAllow = R.Has(o, "allow");
            var hasDisallow = R.Has(o, "disallow");
            if (hasAllow == hasDisallow) throw Invalid($"Rule {index + 1} must have exactly one of \"allow\" or \"disallow\".", new JsonObject { ["rule"] = index });
            var listNode = hasAllow ? o!["allow"] : o!["disallow"];
            if (listNode is not JsonArray list || !list.All(Ca.IsString))
                throw Invalid($"Rule {index + 1}: \"{(hasAllow ? "allow" : "disallow")}\" must be a list of layer names.", new JsonObject { ["rule"] = index });
            var unknown = Ca.StringItems(list).Where(n => !names.Contains(n)).ToList();
            if (unknown.Count > 0)
                throw Invalid($"Rule {index + 1} names unknown layer{(unknown.Count == 1 ? "" : "s")} {string.Join(", ", unknown.Select(n => $"\"{n}\""))}.",
                    new JsonObject { ["rule"] = index, ["unknown"] = Ca.Strings(unknown), ["known"] = Known() });
            if (R.Has(o, "reason") && !Ca.IsString(o["reason"])) throw Invalid($"Rule {index + 1}: \"reason\" must be text.", new JsonObject { ["rule"] = index });
            var parsed = new JsonObject { ["from"] = R.Clone(fromNode) };
            parsed[hasAllow ? "allow" : "disallow"] = list.DeepClone();
            if (o["reason"].Truthy()) parsed["reason"] = R.Clone(o["reason"]);
            rules.Add(parsed);
        }
        return new JsonObject { ["layers"] = layers, ["rules"] = rules };
    }
}
