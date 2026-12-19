using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/cycle.mjs: module-level (package / directory) strongly connected components. A module cycle
// says two directories each need something from the other; coupling/import-cycle checks whether a file cycles.
// Severity (version 2): error when every edge has a module-scope import or the language is Java (structural); warning
// when the component only closes through deferred, conditional or type-only edges; info for Rust.
public static class Cycle
{
    public const string Code = "coupling/cycle";
    const string Dimension = "coupling", Severity = "error";
    const double Confidence = 1.0;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, 2, null, (graph, _, facts) => Run(graph, facts));

    // An edge is "lazy-only" when every import behind it sits inside a function body (lexical evidence only).
    static bool LazyOnly(JsonObject e) => Js.Or(e["kinds"].Num("lazy"), 0) > 0 && e["kinds"].Num("lazy") == e.Num("weight");

    // Explicit counts take precedence; legacy mixed flags remain conservatively unverified.
    static bool IsEager(JsonObject e) => R.Has(e["kinds"], "eager") ? e["kinds"].Num("eager") > 0
        : !new[] { "lazy", "typeOnly", "conditional" }.Any(flag => e["kinds"].Num(flag) > 0);

    // PORT-017 decision 8: C# and LimsBasic module cycles are structural, like Java's, under their own display name.
    static readonly Dictionary<string, string> Structural = new() { ["java"] = "Java", ["rust"] = "Rust", ["csharp"] = "C#", ["limsbasic"] = "LimsBasic" };

    public static List<JsonObject> Run(JsonObject graph, JsonObject? facts)
    {
        var language = graph["repository"].Str("language");
        if (language is not ("c" or "cpp")) return Scoped(graph, language, graph["edges"].AsArrayOrEmpty().Cast<JsonObject>().ToList());
        if (facts is null) return [];
        var contexts = R.Sorted(facts["imports"].AsArrayOrEmpty().SelectMany(edge => Ca.StringItems(edge!["contexts"])).Distinct());
        var findings = new JsMap<string, JsonObject>();
        foreach (var context in contexts)
        {
            var edges = new JsMap<string, JsonObject>();
            foreach (var imp in facts["imports"].AsArrayOrEmpty().Cast<JsonObject>())
            {
                if (!imp["resolved"].Truthy() || !Ca.StringItems(imp["contexts"]).Contains(context)) continue;
                var from = graph["fileModules"].Str(imp.Str("from") ?? ""); var to = graph["fileModules"].Str(imp.Str("to") ?? "");
                if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) continue;
                var key = Js.Stringify(new JsonArray(from, to));
                if (!edges.Has(key)) edges.Set(key, new JsonObject { ["from"] = from, ["to"] = to, ["weight"] = 0, ["kinds"] = new JsonObject { ["eager"] = 0, ["static"] = 0 }, ["evidence"] = new JsonArray() });
                var edge = edges.Get(key)!;
                edge["weight"] = edge["weight"]!.D() + 1; edge["kinds"]!["static"] = edge["kinds"]!["static"]!.D() + 1;
                var evidence = edge["evidence"]!.AsArray();
                if (evidence.Count < 5) evidence.Add(new JsonObject { ["file"] = imp.Str("from"), ["line"] = R.Clone(imp["line"]), ["to"] = imp.Str("to") });
            }
            // `run({ graph: { ...graph, repository: { ...repository, language: 'java' }, edges } })`
            foreach (var finding in Scoped(graph, "java", [.. edges.Values]))
            {
                var modules = Ca.StringItems(finding["subject"]!["modules"]).ToList();
                var key = Js.Stringify(finding["subject"]!["modules"]);
                if (findings.Get(key) is { } previous) { previous["evidence"]!["contexts"]!.AsArray().Add(context); continue; }
                var labels = Ca.StringItems(finding["evidence"]!["path"]).Select(id =>
                    graph["modules"].AsArrayOrEmpty().FirstOrDefault(m => m!.Str("id") == id)?["label"] is { } label && label.Truthy() ? Js.String(label) : id);
                finding["message"] = $"{modules.Count} C/C++ modules form an include dependency cycle in recorded translation-unit contexts. Example from {context}: {string.Join(" → ", labels)}. This is a structural relationship, not runtime loading evidence.";
                finding["severity"] = "warning";
                finding["evidence"]!["contexts"] = new JsonArray(context);
                finding["evidence"]!["exampleContext"] = context;
                finding["supportedFixes"] = Ca.Strings(["review whether the mutual include dependency is intentional", "move shared declarations or use forward declarations where possible"]);
                findings.Set(key, finding);
            }
        }
        var result = findings.Values.ToList();
        Js.Sort(result, (a, b) => Js.LocaleCompare(Js.Stringify(a["subject"]), Js.Stringify(b["subject"])));
        return result;
    }

    // run() below the C/C++ branch, with the (possibly scoped) language and edges.
    static List<JsonObject> Scoped(JsonObject graph, string? language, List<JsonObject> graphEdges)
    {
        var java = language is not null && Structural.ContainsKey(language);
        var rust = language == "rust";
        var modules = graph["modules"].AsArrayOrEmpty().Cast<JsonObject>().ToList();
        var ids = R.Sorted(modules.Select(m => m.Str("id")!));
        var all = Scc.CyclicComponents(ids, graphEdges);
        var eagerEdges = graphEdges.Where(IsEager).ToList();
        var eager = eagerEdges.Count == graphEdges.Count ? all : Scc.CyclicComponents(ids, eagerEdges);
        var eagerKey = eager.Select(scc => string.Join(" ", scc)).ToHashSet();
        var parts = CycleGraph.PartitionEdges(all, graphEdges);

        var labelOf = new Dictionary<string, string>();
        foreach (var m in modules) labelOf[m.Str("id")!] = Js.String(m["label"]);
        string Label(string id) => labelOf.TryGetValue(id, out var label) ? label : "undefined";
        Js.Sort(all, (a, b) => b.Count - a.Count is var d and not 0 ? d : string.CompareOrdinal(a[0], b[0]) < 0 ? -1 : 1);
        return [.. all.Select(scc =>
        {
            var internalEdges = parts[scc[0]];
            // Check this whole component: a smaller module-scope SCC may still be nested inside it.
            var eagerSurvives = eagerKey.Contains(string.Join(" ", scc));
            var lazyEdges = internalEdges.Where(LazyOnly).ToList();
            var kind = java ? "structural" : eagerSurvives ? "eager" : "mixed";
            var level = rust ? "info" : kind == "mixed" ? "warning" : Severity;
            var pathEdges = eagerSurvives ? internalEdges.Where(IsEager) : internalEdges;
            var pathOut = scc.ToDictionary(id => id, _ => new List<string>());
            foreach (var edge in pathEdges) pathOut[edge.Str("from")!].Add(edge.Str("to")!);
            foreach (var targets in pathOut.Values) Js.SortDefault(targets);
            var path = CycleGraph.ShortestCycle(scc[0], node => pathOut[node]);
            var route = $"{string.Join(" → ", path.Select(Label))} → {Label(path[0])}";
            return new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = level, ["confidence"] = Confidence,
                ["message"] = java
                    ? $"{scc.Count} modules form a structural {Structural[language!]} dependency cycle: {route}. {(rust ? "Source references do not establish runtime import order or partial initialization." : "Directory grouping does not establish file cycles or class initialization behavior.")}"
                    : eagerSurvives
                    ? $"{scc.Count} modules depend on each other at package level: {route}. See coupling/import-cycle for whether any file actually cycles."
                    : $"{scc.Count} modules form a package-level dependency component containing deferred, conditional, or type-only edges: {route}. This grouping does not establish initialization behavior; it may also contain module-scope subcycles.",
                ["subject"] = new JsonObject { ["modules"] = Ca.Strings(scc) },
                ["evidence"] = new JsonObject
                {
                    ["kind"] = kind,
                    ["path"] = Ca.Strings(path),
                    ["edges"] = R.Arr(internalEdges.Select(e =>
                    {
                        var item = new JsonObject { ["from"] = e.Str("from"), ["to"] = e.Str("to"), ["weight"] = R.Clone(e["weight"]), ["lazy"] = Js.Or(e["kinds"].Num("lazy"), 0) };
                        if (!java) item["deferred"] = !IsEager(e);
                        return (JsonNode?)item;
                    })),
                    ["closingLazyImports"] = R.Arr(lazyEdges.SelectMany(e => e["evidence"].AsArrayOrEmpty().Select(v => (JsonNode?)new JsonObject
                    {
                        ["file"] = R.Clone(v!["file"]), ["line"] = R.Clone(v["line"]), ["to"] = R.Clone(v["to"]),
                    })).Take(8)),
                    ["imports"] = R.Arr(internalEdges.SelectMany(e => e["evidence"].AsArrayOrEmpty().Take(2).Select(v =>
                    {
                        var item = new JsonObject { ["file"] = R.Clone(v!["file"]), ["line"] = R.Clone(v["line"]), ["to"] = R.Clone(v["to"]) };
                        R.Flags(item, v.AsObject(), "lazy", "conditional", "typeOnly", "deferred");
                        return (JsonNode?)item;
                    })).Take(12)),
                    ["totalImports"] = internalEdges.Sum(e => e["weight"]!.D()),
                    ["threshold"] = null,
                },
                ["supportedFixes"] = Ca.Strings([
                    "move the shared piece both sides need into a new leaf module",
                    "invert one edge by passing the dependency in as a parameter",
                    java ? "review package boundaries and public APIs before moving types" : "if one direction is a single import, check whether it is a convenience re-export that can be dropped",
                ]),
            };
        })];
    }
}
