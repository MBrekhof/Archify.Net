using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/concentration.mjs: too much of the project sits in, or hangs off, one place.
//   reach  a module most other modules depend on, directly or transitively;
//   size   a module holding a large share of the analyzed source lines;
//   file   a single source file longer than `fileLines`.
// Static facts with raw numbers, not a verdict. High reach alone in a module with no dependencies of its own is info
// (a shared kernel, which is what the cycle rules recommend). reach/size need `minModules` modules to mean anything.
public static class Concentration
{
    public const string Code = "coupling/concentration";
    const string Dimension = "coupling", Severity = "warning";
    const double Confidence = 1.0;
    const int Sample = 12;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, null, null, Run);

    public sealed record Limits(double ReachShare, double SizeShare, double FileLines, double MinModules);

    static Exception Invalid(string where, JsonNode? value, string expected) =>
        Ca.Fail("config/threshold-invalid", $"The concentration threshold \"{where}\" must be {expected}, got {Js.Stringify(value)}.",
            new JsonObject { ["option"] = where }, new JsonObject { ["value"] = R.Clone(value) }, "fix the value, or remove it to use the default");

    // A misconfigured threshold would compare as NaN and silently match nothing, so a broken config stops the run.
    public static Limits Thresholds(JsonObject? config)
    {
        var custom = R.Path(config, "rules", "coupling", "concentration");
        double Share(string name, double fallback)
        {
            if (!R.Has(custom, name)) return fallback;
            var value = custom![name];
            if (!R.IsNumber(value) || !(value!.D() > 0 && value!.D() <= 1)) throw Invalid($"rules.coupling.concentration.{name}", value, "a number above 0 and at most 1");
            return value!.D();
        }
        double Whole(string name, double fallback, int min)
        {
            if (!R.Has(custom, name)) return fallback;
            var value = custom![name];
            if (!Ca.IsInteger(value) || value!.D() < min) throw Invalid($"rules.coupling.concentration.{name}", value, $"a whole number of {min} or more");
            return value!.D();
        }
        return new(Share("reachShare", 0.5), Share("sizeShare", 0.4), Whole("fileLines", 1500, 1), Whole("minModules", 6, 2));
    }

    static double Round2(double value) => Js.Round(value * 100) / 100;
    static string Percent(double value) => $"{Js.Num(Js.Round(value * 100))}%";

    // Every module that reaches `target` by following dependency edges.
    static List<string> TransitiveDependents(string target, Dictionary<string, List<string>> dependentsOf)
    {
        var seen = new JsSet<string>();
        seen.Add(target);
        var queue = new Queue<string>([target]);
        while (queue.Count > 0)
            foreach (var from in dependentsOf.GetValueOrDefault(queue.Dequeue()) ?? [])
                if (!seen.Has(from)) { seen.Add(from); queue.Enqueue(from); }
        seen.Delete(target);
        return R.SortedText(seen);
    }

    public static List<JsonObject> Run(JsonObject graph, JsonObject config, JsonObject? facts)
    {
        var limits = Thresholds(config);
        return [.. ModuleFindings(graph, limits), .. FileFindings(graph, facts, limits)];
    }

    static List<JsonObject> ModuleFindings(JsonObject graph, Limits limits)
    {
        var modules = graph["modules"].AsArrayOrEmpty().Cast<JsonObject>().ToList();
        if (modules.Count < limits.MinModules) return [];
        var others = modules.Count - 1;
        var totalLoc = modules.Sum(m => m["loc"]!.D());
        var dependentsOf = new Dictionary<string, List<string>>();
        foreach (var edge in graph["edges"].AsArrayOrEmpty())
        {
            var to = edge.Str("to")!;
            if (!dependentsOf.TryGetValue(to, out var list)) dependentsOf[to] = list = [];
            list.Add(edge.Str("from")!);
        }
        var findings = new List<JsonObject>();
        var ordered = modules.ToList();
        Js.Sort(ordered, (a, b) => Ca.CompareText(a.Str("id")!, b.Str("id")!));
        foreach (var m in ordered)
        {
            var dependents = TransitiveDependents(m.Str("id")!, dependentsOf);
            var reachShare = (double)dependents.Count / others;
            var loc = m["loc"]!.D();
            var sizeShare = totalLoc > 0 ? loc / totalLoc : 0;
            var reasons = new List<string>();
            if (reachShare >= limits.ReachShare) reasons.Add("reach");
            if (sizeShare >= limits.SizeShare) reasons.Add("size");
            if (reasons.Count == 0) continue;
            var kernel = reasons is ["reach"] && m["fanOut"]!.D() == 0;
            var files = m["files"]!.D();
            var statements = new Dictionary<string, string>
            {
                ["reach"] = $"{dependents.Count} of the other {others} modules depend on it directly or through other modules ({Percent(reachShare)})",
                ["size"] = $"it holds {Percent(sizeShare)} of the analyzed source lines ({Js.String(m["loc"])} of {Js.Num(totalLoc)}, in {Js.String(m["files"])} file{(files == 1 ? "" : "s")})",
            };
            var evidence = new JsonObject { ["reasons"] = Ca.Strings(reasons) };
            if (reasons.Contains("reach")) evidence["reach"] = new JsonObject
            {
                ["dependents"] = dependents.Count, ["direct"] = R.Clone(m["fanIn"]), ["dependencies"] = R.Clone(m["fanOut"]), ["modules"] = others,
                ["share"] = Round2(reachShare), ["sample"] = Ca.Strings(dependents.Take(Sample)),
            };
            if (reasons.Contains("size")) evidence["size"] = new JsonObject { ["loc"] = R.Clone(m["loc"]), ["totalLoc"] = totalLoc, ["files"] = R.Clone(m["files"]), ["share"] = Round2(sizeShare) };
            evidence["threshold"] = new JsonObject { ["reachShare"] = limits.ReachShare, ["sizeShare"] = limits.SizeShare, ["minModules"] = limits.MinModules };
            var fixes = new List<string>();
            if (reasons.Contains("reach")) fixes.AddRange([
                "keep what dependents use small and stable: every change to it has to be checked against all of them",
                "check whether most dependents need everything in it; a part only one or two modules use can live next to them",
            ]);
            if (reasons.Contains("size")) fixes.Add("list the reasons this module changes; parts that change for different reasons are candidates to separate");
            fixes.Add("if this concentration is intended (a shared kernel, one cohesive responsibility), accept the finding with that reason");
            findings.Add(new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = kernel ? "info" : Severity, ["confidence"] = Confidence,
                ["message"] = $"{Js.String(m["label"])}: {string.Join("; ", reasons.Select(r => statements[r]))}. {(kernel
                    ? "It depends on no other module, the usual shape of a shared kernel: keep it small and stable."
                    : "This is a static fact about where the project is concentrated, not proof that the module should be split.")}",
                ["subject"] = new JsonObject { ["module"] = m.Str("id") },
                ["evidence"] = evidence,
                ["supportedFixes"] = Ca.Strings(fixes),
            });
        }
        return findings;
    }

    static List<JsonObject> FileFindings(JsonObject graph, JsonObject? facts, Limits limits)
    {
        if (facts is null) return [];
        var excluded = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var files = facts["files"].AsArrayOrEmpty().Cast<JsonObject>()
            .Where(f => !(f.Str("role") is { } role && excluded.Contains(role)) && f["loc"]!.D() >= limits.FileLines).ToList();
        Js.Sort(files, (a, b) => b["loc"]!.D() - a["loc"]!.D() is var d and not 0 ? d : Ca.CompareText(a.Str("path")!, b.Str("path")!));
        return [.. files.Select(f =>
        {
            var path = f.Str("path")!;
            var evidence = new JsonObject { ["reasons"] = new JsonArray("file"), ["loc"] = R.Clone(f["loc"]) };
            if (graph["fileModules"]?[path].Truthy() == true) evidence["module"] = R.Clone(graph["fileModules"]![path]);
            evidence["threshold"] = new JsonObject { ["fileLines"] = limits.FileLines };
            return new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = Severity, ["confidence"] = Confidence,
                ["message"] = $"{path} is {Js.String(f["loc"])} lines long (threshold {Js.Num(limits.FileLines)}). A file this size is hard to review and to find things in; whether to split it depends on what it is responsible for.",
                ["subject"] = new JsonObject { ["file"] = path },
                ["evidence"] = evidence,
                ["supportedFixes"] = Ca.Strings([
                    "look for groups of functions that are used together and by the same callers; each group can become its own file",
                    "if the file is one cohesive unit (a generated-like table, one long algorithm), accept the finding with that reason",
                ]),
            };
        })];
    }
}
