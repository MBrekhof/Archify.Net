using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/import-cycle.mjs: file-level dependency cycles, with conservative load-time risk estimates.
// Type-only edges are structural facts, not runtime imports. Module-scope cycles are errors (structure to fix, not a
// proven runtime failure); cycles that only close through deferred or conditional imports are warnings. Java class
// cycles are warnings (version 3), Rust file cycles info. Test and generated files follow the graph's exclusion policy.
public static class ImportCycle
{
    public const string Code = "coupling/import-cycle";
    const string Dimension = "coupling", Severity = "error";
    const double Confidence = 0.7;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, 3, null, (graph, _, facts) => Run(graph, facts));

    // Canonicalize ties before choosing candidates or truncating evidence (import-cycle.mjs:26).
    static string Canonical(JsonNode? v) => v switch
    {
        JsonArray a => Js.Stringify(R.Arr(a.Select(x => (JsonNode?)Canonical(x)))),
        JsonObject o => Js.Stringify(R.Arr(R.Sorted(o.Select(kv => kv.Key)).Select(k => (JsonNode?)new JsonArray(k, Canonical(o[k]))))),
        _ => Js.Stringify(v),
    };

    // PORT-017 decision 8: C# and LimsBasic raw facts take Java's structural branch, under their own display name.
    static readonly Dictionary<string, string> Structural = new() { ["java"] = "Java", ["rust"] = "Rust", ["csharp"] = "C#", ["limsbasic"] = "LimsBasic" };

    public static List<JsonObject> Run(JsonObject graph, JsonObject? facts)
    {
        if (facts is null) return [];
        var language = facts["repository"].Str("language");
        if (language is not ("c" or "cpp")) return Scoped(graph, facts, language, facts["imports"].AsArrayOrEmpty().Cast<JsonObject>().ToList());
        var contexts = R.Sorted(facts["imports"].AsArrayOrEmpty().SelectMany(edge => Ca.StringItems(edge!["contexts"])).Distinct());
        var byFiles = new JsMap<string, JsonObject>();
        foreach (var context in contexts)
        {
            // `run({ graph, facts: { ...facts, repository: { ...repository, language: 'java' }, imports: <this context's> } })`
            var imports = facts["imports"].AsArrayOrEmpty().Cast<JsonObject>().Where(edge => Ca.StringItems(edge["contexts"]).Contains(context)).ToList();
            foreach (var finding in Scoped(graph, facts, "java", imports))
            {
                var files = finding["subject"]!["files"]!.AsArray();
                var key = Js.Stringify(files);
                if (byFiles.Get(key) is { } previous) { previous["evidence"]!["contexts"]!.AsArray().Add(context); continue; }
                var path = Ca.StringItems(finding["evidence"]!["path"]).ToList();
                finding["message"] = $"{files.Count} C/C++ files form an active include cycle in recorded translation-unit contexts. Example from {context}: {string.Join(" → ", path)} → {path[0]}. This is a structural preprocessor relationship, not runtime initialization evidence.";
                finding["evidence"]!["contexts"] = new JsonArray(context);
                finding["evidence"]!["exampleContext"] = context;
                finding["evidence"]!["risk"]!["loadingNote"] = "Preprocessor include relationships do not establish runtime loading order or partial initialization.";
                finding["supportedFixes"] = Ca.Strings(["review include guards and whether the mutual header dependency is intentional", "use a forward declaration when it removes an unnecessary include"]);
                byFiles.Set(key, finding);
            }
        }
        var result = byFiles.Values.ToList();
        Js.Sort(result, (a, b) => CompareCanonical(a["subject"]!["files"], b["subject"]!["files"]));
        return result;
    }

    static int CompareCanonical(JsonNode? a, JsonNode? b) => Ca.CompareText(Canonical(a), Canonical(b));

    // run() below the C/C++ branch, with the (possibly scoped) language and imports.
    static List<JsonObject> Scoped(JsonObject graph, JsonObject facts, string? language, List<JsonObject> imports)
    {
        var excluded = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var skip = facts["files"].AsArrayOrEmpty().Where(f => f!.Str("role") is { } role && excluded.Contains(role)).Select(f => f!.Str("path")!).ToHashSet();
        var keyed = imports
            .Where(i => i["resolved"].Truthy() && !(language == "rust" && i.Str("from") == i.Str("to")) && !i["typeOnly"].Truthy()
                && !skip.Contains(i.Str("from")!) && !skip.Contains(i.Str("to")!))
            .Select(e =>
            {
                var copy = e.DeepClone().AsObject();
                if (e["names"].Truthy()) copy["names"] = Ca.Strings(R.Sorted(e["names"].AsArrayOrEmpty().Select(Js.String)));
                return (key: Canonical(copy), edge: copy);
            }).ToList();
        Js.Sort(keyed, (a, b) => Ca.CompareText(a.key, b.key));
        var edges = keyed.Select(k => k.edge).ToList();
        var files = R.Sorted(edges.SelectMany(e => new[] { e.Str("from")!, e.Str("to")! }).Distinct());
        var all = Scc.CyclicComponents(files, edges, true);
        var allParts = CycleGraph.PartitionEdges(all, edges);
        IEnumerable<string> Targets(Dictionary<string, Dictionary<string, JsonObject>> pathEdges, string node) =>
            pathEdges.TryGetValue(node, out var row) ? R.Sorted(row.Keys) : [];

        if (language is not null && Structural.TryGetValue(language, out var display)) return [.. all.Select(scc =>
        {
            var rust = language == "rust";
            var internalEdges = allParts[scc[0]];
            var pathEdges = CycleGraph.IndexPathEdges(internalEdges);
            var path = CycleGraph.ShortestCycle(scc[0], node => Targets(pathEdges, node));
            return new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["confidence"] = Confidence, ["severity"] = rust ? "info" : "warning",
                ["message"] = $"{scc.Count} {display} files form a structural dependency cycle: {string.Join(" → ", path)} → {path[0]}. {(rust ? "Rust mod/use declarations are compile-time source relationships, not runtime imports or partial initialization." : "Imports and type references do not establish class initialization order or runtime failure.")}",
                ["subject"] = new JsonObject { ["files"] = Ca.Strings(scc) },
                ["evidence"] = new JsonObject
                {
                    ["kind"] = "structural",
                    ["risk"] = new JsonObject
                    {
                        ["loading"] = "not-assessed", ["coupling"] = "present",
                        ["loadingNote"] = rust ? "Rust source dependencies do not imply runtime loading order or partial initialization." : "Class initialization order and runtime failure were not assessed.",
                    },
                    ["path"] = Ca.Strings(path),
                    ["pathImports"] = R.Arr(path.Select((from, i) => (JsonNode?)new JsonObject
                    {
                        ["file"] = from, ["to"] = path[(i + 1) % path.Count], ["line"] = R.Clone(pathEdges[from][path[(i + 1) % path.Count]]["line"]),
                    })),
                    ["imports"] = R.Arr(internalEdges.Take(16).Select(e => (JsonNode?)new JsonObject
                    {
                        ["file"] = e.Str("from"), ["to"] = e.Str("to"), ["line"] = R.Clone(e["line"]), ["kind"] = R.Clone(e["kind"]),
                    })),
                    ["totalImports"] = internalEdges.Count, ["lazyImports"] = 0, ["threshold"] = null,
                },
                ["supportedFixes"] = Ca.Strings(["review whether the mutual source dependency is intentional", "extract a shared interface or value type if it separates responsibilities", "preserve public APIs and initialization behavior when changing dependencies"]),
            };
        })];

        bool Dynamic(JsonObject e) => language == "ts" && e.Str("kind") == "dynamic";
        var eagerEdges = edges.Where(e => !e["lazy"].Truthy() && !e["conditional"].Truthy() && !Dynamic(e)).ToList();
        var eager = eagerEdges.Count == edges.Count ? all : Scc.CyclicComponents(files, eagerEdges, true);
        var eagerParts = ReferenceEquals(eager, all) ? allParts : CycleGraph.PartitionEdges(eager, eagerEdges);
        var eagerKeys = eager.Select(scc => string.Join("\n", scc)).ToHashSet();
        var eagerSet = eagerEdges.ToHashSet(ReferenceEqualityComparer.Instance as IEqualityComparer<JsonObject>);
        var bindings = IndexBindings(facts["symbols"].AsArrayOrEmpty().Cast<JsonObject>());

        var findings = new List<JsonObject>();
        var seen = new HashSet<string>();
        void Emit(List<string> scc, bool isEager)
        {
            if (!seen.Add(string.Join("\n", scc))) return;
            var internalEdges = (isEager ? eagerParts : allParts)[scc[0]];
            var pathEdges = CycleGraph.IndexPathEdges(internalEdges, eagerSet);
            var path = CycleGraph.ShortestCycle(scc[0], node => Targets(pathEdges, node));
            var candidate = isEager ? FindPartialInitCandidate(scc.ToHashSet(), internalEdges, bindings) : null;
            var tier = isEager ? Severity : "warning";
            var cycleText = $"{string.Join(" → ", path)} → {path[0]}";
            string C(string key) => Js.String(candidate![key]);
            var imports = internalEdges.Select(e =>
            {
                var item = new JsonObject { ["file"] = e.Str("from"), ["line"] = R.Clone(e["line"]), ["to"] = e.Str("to") };
                if (e["names"] is JsonArray { Count: > 0 } names) item["names"] = names.DeepClone();
                R.Flags(item, e, "lazy", "conditional", "implicit");
                item["kind"] = R.Clone(e["kind"]);
                if (Dynamic(e)) item["deferred"] = true;
                return item;
            }).ToList();
            Js.Sort(imports, (a, b) => Ca.CompareText(a.Str("file")!, b.Str("file")!) is var c and not 0 ? c
                : Js.Or(a["line"]!.D() - b["line"]!.D(), CompareCanonical(a, b)));
            var evidence = new JsonObject
            {
                ["kind"] = isEager ? "eager" : "deferred",
                ["risk"] = new JsonObject
                {
                    ["loading"] = candidate is not null ? "potential-partial-init" : isEager ? "potential-at-import" : "not-proven",
                    ["coupling"] = "present",
                    ["loadingNote"] = candidate is not null
                        ? $"inspect the candidate order starting with {C("entry")}; failure is not proven"
                        : isEager
                            ? "module-scope dependency cycle; execution and attribute reads are not fully modeled"
                            : "call timing and conditional execution are not modeled; no import-safety guarantee",
                },
                ["path"] = Ca.Strings(path),
                ["pathImports"] = R.Arr(path.Select((from, i) =>
                {
                    var edge = pathEdges[from][path[(i + 1) % path.Count]];
                    return (JsonNode?)new JsonObject { ["file"] = from, ["to"] = path[(i + 1) % path.Count], ["line"] = R.Clone(edge["line"]), ["deferred"] = !eagerSet.Contains(edge) };
                })),
                ["imports"] = R.Arr(imports.Take(16)),
                ["lazyImports"] = internalEdges.Count(e => e["lazy"].Truthy()),
                ["totalImports"] = internalEdges.Count,
            };
            if (candidate is not null) evidence["partialInitCandidate"] = candidate;
            evidence["threshold"] = null;
            findings.Add(new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["confidence"] = Confidence,
                ["severity"] = tier,
                ["message"] = candidate is not null
                    ? $"{scc.Count} files form a module-scope import cycle with a possible partial-initialization read: {C("importer")}:{C("line")} imports {C("name")} from {C("entry")}, whose recorded binding is at line {C("boundAt")}, after its line-{C("viaLine")} import. Inspect the candidate load order starting with {C("entry")}; static line ordering alone does not prove failure."
                    : isEager
                        ? $"{scc.Count} files form a module-scope import cycle: {cycleText}. Load-time behavior is not verified; accesses to partially initialized modules may depend on import order."
                        : $"{scc.Count} files form a dependency cycle containing deferred or conditional imports: {cycleText}. Initialization-time behavior is not proven: functions can be called during import, and dynamic imports or guards need execution context. Any module-scope subcycles are reported separately.",
                ["subject"] = new JsonObject { ["files"] = Ca.Strings(scc) },
                ["evidence"] = evidence,
                ["supportedFixes"] = candidate is not null
                    ? Ca.Strings([$"verify the load order and binding of `{C("name")}` in {C("entry")} before changing code", "move shared definitions into a module both sides import if the cycle is unintended", "pass the dependency in as a parameter instead of importing it"])
                    : isEager
                        ? Ca.Strings(["prefer `import module` + attribute access at call time over `from module import name` inside the cycle", "move the shared definitions into a new module both sides import", "turn one direction into a function-scope import if the dependency is only needed at call time"])
                        : Ca.Strings(["keep the lazy import if the call-back is intentional, and say so in a comment at the import", "if the two sides should be testable in isolation, inject the callee (a callback or protocol) from the composition root instead of importing it"]),
            });
        }
        foreach (var scc in all) Emit(scc, eagerKeys.Contains(string.Join("\n", scc)));
        // Eager sub-cycles that are strict subsets of a lazy-closed SCC are their own, sharper fact.
        foreach (var scc in eager) Emit(scc, true);
        static int Rank(string? severity) => severity switch { "error" => 0, "warning" => 1, _ => 2 };
        Js.Sort(findings, (a, b) => Rank(a.Str("severity")) - Rank(b.Str("severity")) is var r and not 0 ? r
            : Ca.CompareText(a["subject"]!["files"]![0]!.GetValue<string>(), b["subject"]!["files"]![0]!.GetValue<string>()));
        return findings;
    }

    // file -> (name -> line where it is first bound at module scope)
    static Dictionary<string, Dictionary<string, double>> IndexBindings(IEnumerable<JsonObject> symbols)
    {
        var byFile = new Dictionary<string, Dictionary<string, double>>();
        foreach (var s in symbols)
        {
            var file = s.Str("file")!;
            if (!byFile.TryGetValue(file, out var m)) byFile[file] = m = [];
            var name = s.Str("name")!;
            var line = s["line"]!.D();
            if (!m.TryGetValue(name, out var bound) || bound > line) m[name] = line;
        }
        return byFile;
    }

    // Candidate search (import-cycle.mjs:158): for every module-scope `from A import X` (importer B, X bound in A at
    // boundAt), is there an eager path A → … → B whose first hop leaves A before boundAt? Returns the first candidate.
    static JsonObject? FindPartialInitCandidate(HashSet<string> set, List<JsonObject> internalEdges, Dictionary<string, Dictionary<string, double>> bindings)
    {
        var output = new Dictionary<string, List<JsonObject>>();
        foreach (var e in internalEdges)
        {
            if (!output.TryGetValue(e.Str("from")!, out var list)) output[e.Str("from")!] = list = [];
            list.Add(e);
        }
        foreach (var list in output.Values) Js.Sort(list, (a, b) => Js.Or(a["line"]!.D() - b["line"]!.D(), string.CompareOrdinal(a.Str("to"), b.Str("to")) < 0 ? -1 : 1));
        var sorted = internalEdges.ToList();
        Js.Sort(sorted, (a, b) => Ca.CompareText(a.Str("from")!, b.Str("from")!) is var c and not 0 ? c : a["line"]!.D() - b["line"]!.D());
        foreach (var e in sorted)
        {
            if (e["names"] is not JsonArray { Count: > 0 } names || names[0] is JsonValue first && first.TryGetValue<string>(out var star) && star == "*") continue;
            if (!bindings.TryGetValue(e.Str("to")!, out var bound)) continue;
            foreach (var name in names.Select(Js.String))
            {
                if (!bound.TryGetValue(name, out var boundAt)) continue; // not a module-scope binding we know (submodule, __getattr__, star import)
                if (Reaches(e.Str("to")!, e.Str("from")!, output, set, boundAt) is not { } hit) continue;
                return new JsonObject
                {
                    ["entry"] = e.Str("to"), ["module"] = R.Clone(e["specifier"]), ["name"] = name, ["boundAt"] = boundAt, ["viaLine"] = hit.viaLine,
                    ["importer"] = e.Str("from"), ["line"] = R.Clone(e["line"]), ["chain"] = Ca.Strings(hit.chain),
                };
            }
        }
        return null;
    }

    // BFS from `start` to `target` through eager edges inside the SCC; the first hop out of `start` must sit above `beforeLine`.
    static (double viaLine, List<string> chain)? Reaches(string start, string target, Dictionary<string, List<JsonObject>> output, HashSet<string> set, double beforeLine)
    {
        foreach (var first in output.GetValueOrDefault(start) ?? [])
        {
            var line = first["line"]!.D();
            if (line >= beforeLine) continue;
            var firstTo = first.Str("to")!;
            if (firstTo == start)
            {
                if (target == start) return (line, [start, start]);
                continue;
            }
            // `start` is already in sys.modules (half-built); re-importing it returns at once, so never walk through it again.
            var prev = new Dictionary<string, string?> { [start] = null, [firstTo] = start };
            var queue = new Queue<string>([firstTo]);
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                if (v == target)
                {
                    var chain = new List<string> { v };
                    for (var p = prev[v]; p is not null; p = prev[p]) chain.Insert(0, p);
                    return (line, chain);
                }
                foreach (var e in output.GetValueOrDefault(v) ?? [])
                {
                    var to = e.Str("to")!;
                    if (set.Contains(to) && prev.TryAdd(to, v)) queue.Enqueue(to);
                }
            }
        }
        return null;
    }
}
