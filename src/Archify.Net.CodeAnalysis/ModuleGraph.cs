using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// graphs/module.mjs: fold file-level import edges into modules, plus lib/analysis.mjs buildGraph / validateFacts.
// Grouping precedence: explicit `modules.groups` > package boundary (a directory holding package.json / pyproject.toml /
// __init__.py) > directory depth. Java and Kotlin have no package marker files: unless `modules.depth` is configured, their modules are
// Maven/Gradle modules, or packages in a single-module build. Files whose role is listed in `modules.excludeRoles`
// (default test, generated) are dropped from the graph but counted, so the omission stays visible.
// ponytail: regexes use \z for JS `$`, and `.` also matches \r/\u2028/\u2029 in .NET (a repo path never holds one).
public static partial class ModuleGraph
{
    // extract/shared/files.mjs PACKAGE_MARKERS / JAVA_BUILD_MARKERS
    static readonly HashSet<string> PackageMarkerSet = ["package.json", "pyproject.toml", "__init__.py"];
    static readonly HashSet<string> JavaBuildMarkerSet = ["pom.xml", "build.gradle", "build.gradle.kts"];

    // PORT-017 decision 8, PORT-048: csharp and declared languages count no eager imports, like Java. BuildModuleGraph and ValidateFacts must agree.
    static bool CountsEager(string? language) => language is not ("c" or "cpp") && Languages.StructuralName(language) is null;

    sealed class Mod(string label, string path)
    {
        public readonly string Label = label, Path = path;
        public readonly List<string> Files = [];
        public double Loc;
        public int FanIn, FanOut;
        public readonly Dictionary<Mod, Edge> OutEdges = [];
        public string Id = "";
    }

    sealed class Edge(string from, string to)
    {
        public readonly string From = from, To = to;
        public double Weight;
        public readonly Dictionary<string, double> Kinds = new() { ["eager"] = 0 };
        public readonly JsonArray Evidence = [];
    }

    // lib/analysis.mjs buildGraph (stage 2: raw facts → module graph)
    public static JsonObject BuildGraph(JsonObject facts, JsonObject? config)
    {
        var factErrors = Schemas.Errors("raw-facts", facts);
        if (factErrors.Count > 0) throw Ca.Fail("graphs/input-schema-invalid", "Input does not conform to raw-facts.schema.json.", null,
            new JsonObject { ["errors"] = Schemas.First20(factErrors) }, "regenerate the raw facts");
        var graph = BuildModuleGraph(facts, config);
        var errors = Schemas.Errors("module-graph", graph);
        if (errors.Count > 0) throw Ca.Fail("graphs/schema-invalid", "Module graph violates module-graph.schema.json.", [],
            new JsonObject { ["errors"] = Schemas.First20(errors) }, "this is an analyzer bug; report it with the evidence");
        return graph;
    }

    public static JsonObject BuildModuleGraph(JsonObject facts, JsonObject? config = null)
    {
        // `{ depth: 2, excludeRoles: [...], groups: {}, packageBoundaries: true, ...(config.modules || {}) }`
        var custom = config?["modules"] as JsonObject;
        JsonNode? Option(string key, JsonNode? fallback) => custom is not null && custom.TryGetPropertyValue(key, out var v) ? v : fallback;
        var depth = Option("depth", 2);
        var packageBoundaries = Option("packageBoundaries", true).Truthy();
        var depthConfigured = custom?.ContainsKey("depth") == true;   // config.modules?.depth !== undefined
        // ponytail: excludeRoles is an array of strings and groups an object (a string/array would spread index keys upstream).
        var excludeRoles = new JsSet<string>();
        foreach (var role in Option("excludeRoles", new JsonArray("test", "generated")).AsArrayOrEmpty()) excludeRoles.Add(Js.String(role));
        var groups = Option("groups", new JsonObject()) as JsonObject ?? [];

        var lang = facts["repository"].Str("language");
        var isTs = lang == "ts";
        var countEager = CountsEager(lang);
        var files = facts["files"]!.AsArray().Select(f => f!.AsObject()).ToList();
        var groupMatchers = groups.Select(g => (Id: g.Key, Match: Glob.Matcher(g.Value is JsonArray a ? a.Select(Js.String) : [Js.String(g.Value)]))).ToList();
        bool Grouped(string path) => groupMatchers.Any(g => g.Match(path));
        string PathOf(JsonObject f) => f.Str("path")!;
        bool Excluded(JsonObject f) => f.Str("role") is { } role && excludeRoles.Has(role);
        var markers = Ca.StringItems(facts["packageMarkers"]).ToList();

        // Adapters list only parsed sources in `files`; marker files arrive separately in `packageMarkers`.
        var packageDirs = packageBoundaries && JsNumber(depth) > 0
            ? CollectBoundaryDirs(markers, PackageMarkerSet, files.Select(PathOf)) : [];
        packageDirs.Remove("");   // A root package never refines directory grouping.
        var java = lang is "java" or "kotlin" && packageBoundaries && !depthConfigured
            ? JavaModules([.. files.Where(f => !Excluded(f) && !Grouped(PathOf(f))).Select(PathOf)], markers, lang) : null;

        // The innermost JS/TS source root is a sub-application boundary: split at its first child (module.mjs:30).
        var tsKeys = new Dictionary<string, string?>();
        if (isTs && packageBoundaries && !depthConfigured)
        {
            foreach (var file in files)
            {
                if (Excluded(file) || Grouped(PathOf(file))) continue;
                var key = NestedTsSourceKey(PathOf(file));
                if (key is not null) tsKeys[PathOf(file)] = key;
            }
        }

        Dictionary<string, string?>? goKeys = null;
        if (lang == "go" && packageBoundaries && !depthConfigured)
        {
            goKeys = [];
            foreach (var pkg in facts["languageScope"].Arr("packages").AsArrayOrEmpty())
                foreach (var file in Ca.StringItems(pkg!["files"])) goKeys[file] = pkg.Str("path");
        }
        if (lang == "rust" && packageBoundaries && !depthConfigured)
        {
            var owners = new Dictionary<string, JsSet<string>>();
            var order = new List<string>();
            foreach (var crate in facts["languageScope"].Arr("crates").AsArrayOrEmpty())
                foreach (var file in Ca.StringItems(crate!["files"]))
                {
                    if (!owners.TryGetValue(file, out var keys)) { owners[file] = keys = new JsSet<string>(); order.Add(file); }
                    keys.Add($"rust:{Js.String(crate["id"])}");
                }
            goKeys = order.ToDictionary(file => file, file => (string?)(owners[file].Count == 1 ? owners[file].First() : $"rust-shared-source:{file}"));
        }

        var fileModule = new Dictionary<string, Mod>();
        var modules = new Dictionary<string, Mod>();
        var languageKeys = goKeys ?? java?.Keys ?? tsKeys;
        var excludedFiles = 0;
        foreach (var file in files)
        {
            if (Excluded(file)) { excludedFiles += 1; continue; }
            var key = ModuleKey(PathOf(file), groupMatchers, packageDirs, depth, languageKeys);
            // A root-level file is its own module (main.py, config.py): folding entry points and shared constants
            // together manufactures cycles that the code does not have.
            if (!modules.TryGetValue(key, out var mod))
            {
                var rootFile = key.StartsWith("file:", StringComparison.Ordinal);
                mod = new Mod(rootFile ? key[5..] : key == "" ? "(root)" : key, rootFile ? "" : key);
                modules[key] = mod;
            }
            mod.Files.Add(PathOf(file));
            mod.Loc += file["loc"]!.D();
        }

        var ids = UniqueModuleIds([.. modules.Keys]);
        foreach (var (key, mod) in modules)
        {
            mod.Id = ids[key];
            foreach (var file in mod.Files) fileModule[file] = mod;
        }

        var edgeList = new List<Edge>();
        var incoming = new Dictionary<string, int>();   // file -> count of cross-module incoming edges (entry selection)
        foreach (var node in facts["imports"]!.AsArray())
        {
            var imp = node!.AsObject();
            if (!imp["resolved"].Truthy()) continue;
            var from = imp.Str("from"); var to = imp.Str("to");
            if (from is null || to is null || !fileModule.TryGetValue(from, out var fromMod) || !fileModule.TryGetValue(to, out var toMod) || fromMod == toMod) continue;
            if (!fromMod.OutEdges.TryGetValue(toMod, out var edge))
            {
                edge = new Edge(fromMod.Id, toMod.Id);
                fromMod.OutEdges[toMod] = edge;
                edgeList.Add(edge);
                fromMod.FanOut += 1;
                toMod.FanIn += 1;
            }
            edge.Weight += 1;
            var kind = Js.String(imp["kind"]);
            bool lazy = imp["lazy"].Truthy(), typeOnly = imp["typeOnly"].Truthy(), conditional = imp["conditional"].Truthy(), implicitImport = imp["implicit"].Truthy();
            Bump(edge.Kinds, kind);
            if (lazy) Bump(edge.Kinds, "lazy");
            if (typeOnly) Bump(edge.Kinds, "typeOnly");
            if (conditional) Bump(edge.Kinds, "conditional");
            if (implicitImport) Bump(edge.Kinds, "implicit");
            var deferred = isTs && kind == "dynamic";
            if (countEager && !lazy && !typeOnly && !conditional && !deferred) Bump(edge.Kinds, "eager");
            if (edge.Evidence.Count < 5)
            {
                var evidence = new JsonObject { ["file"] = from };
                if (imp.TryGetPropertyValue("line", out var line)) evidence["line"] = line?.DeepClone();
                evidence["to"] = to;
                if (imp["contexts"].Truthy()) evidence["contexts"] = imp["contexts"]!.DeepClone();
                if (lazy) evidence["lazy"] = true;
                if (typeOnly) evidence["typeOnly"] = true;
                if (conditional) evidence["conditional"] = true;
                if (implicitImport) evidence["implicit"] = true;
                if (deferred) evidence["deferred"] = true;
                edge.Evidence.Add(evidence);
            }
            incoming[to] = incoming.GetValueOrDefault(to) + 1;
        }

        var moduleList = modules.Values.Select(m => new JsonObject
        {
            ["id"] = m.Id, ["label"] = m.Label, ["path"] = m.Path, ["files"] = m.Files.Count, ["loc"] = m.Loc,
            ["fanIn"] = m.FanIn, ["fanOut"] = m.FanOut,
            ["instability"] = m.FanIn + m.FanOut == 0 ? null : Js.Round((double)m.FanOut / (m.FanIn + m.FanOut) * 1000) / 1000,
            ["entry"] = Ca.Strings(PickEntries(m.Files, incoming)),
        }).ToList();
        Js.Sort(moduleList, (a, b) => Ca.CompareText(a.Str("id")!, b.Str("id")!));

        var edges = edgeList.ToList();
        Js.Sort(edges, (a, b) => Ca.CompareText(a.From, b.From) is var c && c != 0 ? c : Ca.CompareText(a.To, b.To));

        var grouping = new JsonObject
        {
            ["depth"] = depth?.DeepClone(), ["packageBoundaries"] = Option("packageBoundaries", true)?.DeepClone(),
            ["groups"] = Ca.Strings(Sorted(groups.Select(g => g.Key))),
        };
        if (java is not null) grouping[lang!] = java.Value.Strategy;
        if (tsKeys.Count > 0) grouping["typescript"] = "nested-source-roots-v2";

        var fileModules = new JsonObject();
        var fileOrder = fileModule.ToList();
        Js.Sort(fileOrder, (a, b) => Ca.CompareText(a.Key, b.Key));
        // ponytail: an integer-like file path ("123") would come first in V8's object order; a source path never is one.
        foreach (var (file, mod) in fileOrder) fileModules[file] = mod.Id;

        return new JsonObject
        {
            ["schema_version"] = 1,
            ["repository"] = facts["repository"]?.DeepClone(),
            ["grouping"] = grouping,
            ["excluded"] = new JsonObject { ["roles"] = Ca.Strings(Sorted(excludeRoles)), ["files"] = excludedFiles },
            ["modules"] = new JsonArray([.. moduleList]),
            ["fileModules"] = fileModules,
            ["edges"] = new JsonArray([.. edges.Select(e => (JsonNode?)new JsonObject
            {
                ["from"] = e.From, ["to"] = e.To, ["weight"] = e.Weight, ["kinds"] = SortedKinds(e.Kinds), ["evidence"] = e.Evidence,
            })]),
            ["unresolved"] = facts["unresolved"]?.DeepClone(),
        };
    }

    static void Bump(Dictionary<string, double> kinds, string kind) => kinds[kind] = kinds.GetValueOrDefault(kind) + 1;

    static List<string> Sorted(IEnumerable<string> values) { var list = values.ToList(); Js.SortDefault(list); return list; }

    // Object.fromEntries(Object.entries(kinds).sort()): the default sort compares the "key,value" strings.
    static JsonObject SortedKinds(Dictionary<string, double> kinds)
    {
        var entries = kinds.Select(k => (Text: $"{k.Key},{Js.Num(k.Value)}", k.Key, k.Value)).ToList();
        Js.Sort(entries, (a, b) => string.CompareOrdinal(a.Text, b.Text));
        var result = new JsonObject();
        foreach (var (_, key, value) in entries) result[key] = value;
        return result;
    }

    // JS Number(x) for a config value compared with `>` / Math.trunc. ponytail: arrays/objects are NaN (Number([3]) is 3).
    static double JsNumber(JsonNode? value) => value switch
    {
        null => 0,
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.D(),
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? 1 : 0,
        JsonValue v when v.TryGetValue<string>(out var s) => Js.ToNumber(s),
        _ => double.NaN,
    };

    static HashSet<string> CollectBoundaryDirs(IEnumerable<string> paths, HashSet<string> markerSet, IEnumerable<string>? files = null)
    {
        var dirs = new HashSet<string>();
        foreach (var p in paths.Concat(files ?? [])) AddBoundaryDir(p, markerSet, dirs);
        return dirs;
    }

    static void AddBoundaryDir(string filePath, HashSet<string> markerSet, HashSet<string> dirs)
    {
        var slash = filePath.LastIndexOf('/');
        if (markerSet.Contains(filePath[(slash + 1)..])) dirs.Add(filePath[..Math.Max(0, slash)]);
    }

    static string? NearestBoundary(string dir, HashSet<string> boundaries)
    {
        if (boundaries.Count == 0) return null;
        for (; ; )
        {
            if (boundaries.Contains(dir)) return dir;
            if (dir == "") return null;
            dir = dir[..Math.Max(0, dir.LastIndexOf('/'))];
        }
    }

    static string? NestedTsSourceKey(string filePath)
    {
        var lastSlash = filePath.LastIndexOf('/');
        if (lastSlash <= 0) return null;
        var dir = filePath[..lastSlash];
        if (dir.EndsWith("/src", StringComparison.Ordinal)) return dir;
        var srcPos = dir.LastIndexOf("/src/", StringComparison.Ordinal);
        if (srcPos == -1) return null;
        var nextSlash = IndexOf(dir, '/', srcPos + 5);
        return nextSlash == -1 ? dir : dir[..nextSlash];
    }

    // JS str.indexOf(ch, from): -1 past the end instead of throwing.
    static int IndexOf(string s, char ch, int from) => from > s.Length ? -1 : s.IndexOf(ch, from);

    // JS str.slice(start, end) for 0 <= start, end <= length.
    static string Slice(string s, int start, int end) => end <= start ? "" : s[start..end];

    // A Maven/Gradle module is Java's build unit at any depth. A single build module is split by package: within each
    // conventional source root `src/<set>/java`, at the first directory below the one that root's files share. Files
    // outside those roots keep directory depth. A tree without conventional roots splits below its shared prefix.
    [GeneratedRegex(@"^(?:.*/)?src/[^/]+/java(?=/)")]
    private static partial Regex SourceRoot();

    [GeneratedRegex(@"^(?:.*/)?src/[^/]+/kotlin(?=/)")]
    private static partial Regex KotlinSourceRoot();

    [GeneratedRegex(@"^/+|/+\z|/(?=/)")]
    private static partial Regex RedundantSlashes();

    static (string Strategy, Dictionary<string, string?> Keys)? JavaModules(List<string> paths, List<string> markers, string language)
    {
        // No analyzed file below the root is left after explicit groups: no Java default applies.
        if (!paths.Any(p => p.Contains('/'))) return null;
        var buildDirs = CollectBoundaryDirs(markers, JavaBuildMarkerSet);
        var nested = paths.Where(p => p.Contains('/')).ToList();
        if (buildDirs.Count > 1)
        {
            var owner = new Dictionary<string, string?>();
            foreach (var p in nested) owner[p] = NearestBoundary(p[..p.LastIndexOf('/')], buildDirs);
            // Files outside every build module keep directory-depth grouping.
            if (owner.Values.Where(dir => dir is not null).Distinct().Count() > 1) return ("build-modules", owner);
        }
        var roots = new Dictionary<string, List<string>>();
        foreach (var p in nested)
        {
            var match = (language == "kotlin" ? KotlinSourceRoot() : SourceRoot()).Match(p);
            if (!match.Success) continue;
            if (!roots.TryGetValue(match.Value, out var list)) roots[match.Value] = list = [];
            list.Add(p);
        }
        var keys = new Dictionary<string, string?>();
        void Split(string @base, List<string> files)
        {
            var offset = @base.Length > 0 ? @base.Length + 1 : 0;
            var dirs = files.Select(p => RedundantSlashes().Replace(Slice(p, Math.Min(offset, p.Length), p.LastIndexOf('/')), "")).ToList();
            // Files directly in the base (module-info.java, default-package classes) form its own module and do not narrow the split.
            string? shared = null;
            foreach (var dir in dirs)
            {
                if (dir == "") continue;
                shared ??= dir;
                while (shared.Length > 0 && !(dir.StartsWith(shared, StringComparison.Ordinal) && (dir.Length == shared.Length || dir[shared.Length] == '/')))
                    shared = shared[..Math.Max(0, shared.LastIndexOf('/'))];
            }
            var firstChild = !string.IsNullOrEmpty(shared) ? shared.Length + 1 : 0;
            for (var i = 0; i < files.Count; i++)
            {
                var slash = IndexOf(dirs[i], '/', firstChild);
                var dir = slash == -1 ? dirs[i] : dirs[i][..slash];
                keys[files[i]] = @base.Length > 0 && dir.Length > 0 ? $"{@base}/{dir}" : @base.Length > 0 ? @base : dir;
            }
        }
        if (roots.Count > 0) foreach (var (root, files) in roots) Split(root, files);
        else Split("", nested);
        return ("packages", keys);
    }

    static string ModuleKey(string filePath, List<(string Id, Func<string, bool> Match)> groupMatchers, HashSet<string> packageDirs, JsonNode? depth,
        Dictionary<string, string?> languageKeys)
    {
        foreach (var (id, match) in groupMatchers) if (match(filePath)) return id;
        if (languageKeys.TryGetValue(filePath, out var languageKey) && languageKey is not null) return languageKey;
        var dir = filePath[..Math.Max(0, filePath.LastIndexOf('/'))];
        if (dir == "") return $"file:{filePath}";
        // A package boundary only refines grouping within the depth budget: a deeper package folds into its depth-level ancestor.
        var byDepth = PrefixAtDepth(dir, depth);
        return NearestBoundary(byDepth, packageDirs) ?? byDepth;
    }

    static string PrefixAtDepth(string dir, JsonNode? depth)
    {
        // `depth === undefined || depth === Infinity` cannot come from JSON; an infinite depth ends at the last slash below.
        var segments = Math.Truncate(JsNumber(depth));
        if (!(segments > 0)) return "";
        var slash = -1;
        for (var i = 0; i < segments; i += 1)
        {
            slash = IndexOf(dir, '/', slash + 1);
            if (slash == -1) return dir;
        }
        return dir[..slash];
    }

    [GeneratedRegex(@"\.[^.]+\z")]
    private static partial Regex Extension();

    [GeneratedRegex("[^A-Za-z0-9_]+")]
    private static partial Regex NonWord();

    [GeneratedRegex(@"^-|-\z")]
    private static partial Regex EdgeDash();

    static string ModuleId(string key)
    {
        if (key == "") return "root";
        var @base = key.StartsWith("file:", StringComparison.Ordinal) ? Extension().Replace(key[5..], "", 1) : key;
        var slug = EdgeDash().Replace(NonWord().Replace(@base, "-"), "").ToLowerInvariant();
        return slug.Length == 0 ? "module" : slug[0] is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? slug : $"module-{slug}";
    }

    static Dictionary<string, string> UniqueModuleIds(List<string> keys)
    {
        var bases = new Dictionary<string, string>();
        var counts = new Dictionary<string, int>();
        foreach (var key in keys)
        {
            var @base = ModuleId(key);
            bases[key] = @base;
            counts[@base] = counts.GetValueOrDefault(@base) + 1;
        }
        // Reserve every readable base, including names that look like a suffix we might generate.
        var used = new HashSet<string>(counts.Keys);
        var ids = new Dictionary<string, string>();
        var sorted = keys.ToList();
        Js.Sort(sorted, (a, b) => Ca.CompareText(a, b));
        foreach (var key in sorted)
        {
            var @base = bases[key];
            if (counts[@base] == 1) { ids[key] = @base; continue; }
            var id = $"{@base}-{Ca.Sha256(key)[..12]}";
            while (used.Contains(id)) id += "-x";
            used.Add(id); ids[key] = id;
        }
        return ids;
    }

    [GeneratedRegex(@"^(index|__init__|main|cli|app)\z")]
    private static partial Regex EntryName();

    static List<string> PickEntries(List<string> files, Dictionary<string, int> incoming)
    {
        if (files.Count <= 1) return [.. files];
        var ranked = files.Select(file =>
        {
            var @base = Extension().Replace(file[(file.LastIndexOf('/') + 1)..], "", 1);
            return (File: file, Imports: incoming.GetValueOrDefault(file), Named: EntryName().IsMatch(@base) ? 1 : 0);
        }).ToList();
        Js.Sort(ranked, (a, b) => b.Imports - a.Imports is var d && d != 0 ? d : b.Named - a.Named is var n && n != 0 ? n : Ca.CompareText(a.File, b.File));
        return [.. ranked.Take(3).Select(r => r.File)];
    }

    // lib/analysis.mjs validateFacts: raw facts must match the module graph they are evaluated with.
    public static void ValidateFacts(JsonObject graph, JsonObject? facts)
    {
        if (facts is null) return;
        var errors = Schemas.Errors("raw-facts", facts);
        if (errors.Count > 0) throw Ca.Fail("input/facts-incompatible", "Raw facts violate the schema or reference invariants.", null,
            new JsonObject { ["errors"] = Schemas.First20(errors) }, "regenerate raw-facts and module-graph together");
        var graphRepository = graph["repository"] as JsonObject;
        var factsRepository = facts["repository"] as JsonObject;
        foreach (var key in new[] { "root", "revision", "language", "sourceKind", "baseRevision", "snapshotId" })
        {
            if (graphRepository is null || !graphRepository.TryGetPropertyValue(key, out var expected)) continue;
            JsonNode? actual = null;
            var present = factsRepository is not null && factsRepository.TryGetPropertyValue(key, out actual);
            if (!present || !StrictEqual(expected, actual)) errors.Add(Error($"/repository/{key}", "must match module-graph input"));
        }
        if (graph["fileModules"].Truthy() && facts["files"] is JsonArray factFiles)
        {
            var fileModules = graph["fileModules"] as JsonObject ?? [];
            var roles = new HashSet<string>(Ca.StringItems(graph["excluded"]?["roles"]));
            var files = new HashSet<string>();
            var linesByModule = new Dictionary<string, double>();
            foreach (var node in factFiles)
            {
                if (node.Str("role") is { } role && roles.Contains(role)) continue;
                var path = node.Str("path")!;
                files.Add(path);
                // ponytail: a file the graph does not own sums under `undefined` upstream; no module id can match it.
                if (fileModules.Str(path) is { } id) linesByModule[id] = linesByModule.GetValueOrDefault(id) + node!["loc"]!.D();
            }
            if (graph["excluded"].Num("files") != factFiles.Count - files.Count)
                errors.Add(Error("/excluded/files", "must match excluded raw-facts files"));
            var index = 0;
            foreach (var module in graph["modules"].AsArrayOrEmpty())
            {
                var id = module.Str("id");
                if ((id is null ? 0 : linesByModule.GetValueOrDefault(id)) != module.Num("loc"))
                    errors.Add(Error($"/modules/{index}/loc", "must match raw-facts lines in owned files"));
                index++;
            }
            var ownership = fileModules.Select(e => e.Key).ToList();
            // Reconcile dependency aggregates using the supplied ownership map; evidence samples and ordering are not compared.
            var language = facts["repository"].Str("language");
            var aggregates = new Dictionary<(string, string), (double Weight, Dictionary<string, double> Kinds)>();
            foreach (var node in facts["imports"].AsArrayOrEmpty())
            {
                var imp = node!.AsObject();
                if (!imp["resolved"].Truthy()) continue;
                var from = imp.Str("from") is { } f ? fileModules.Str(f) : null;
                var to = imp.Str("to") is { } t ? fileModules.Str(t) : null;
                if (from is null || to is null || from == to) continue;
                if (!aggregates.TryGetValue((from, to), out var aggregate)) aggregate = (0, new() { ["eager"] = 0 });
                aggregate.Weight += 1;
                var kind = Js.String(imp["kind"]);
                Bump(aggregate.Kinds, kind);
                foreach (var flag in new[] { "lazy", "conditional", "typeOnly", "implicit" }) if (imp[flag].Truthy()) Bump(aggregate.Kinds, flag);
                // PORT-017 decision 8: the same no-eager languages as BuildModuleGraph (graphs/module.mjs:19).
                if (CountsEager(language) && !imp["lazy"].Truthy() && !imp["conditional"].Truthy() && !imp["typeOnly"].Truthy()
                    && !(language == "ts" && kind == "dynamic")) aggregate.Kinds["eager"] += 1;
                aggregates[(from, to)] = aggregate;
            }
            var edges = graph["edges"].AsArrayOrEmpty().ToList();
            var mismatch = edges.Count != aggregates.Count || edges.Any(edge =>
            {
                if (edge.Str("from") is not { } from || edge.Str("to") is not { } to || !aggregates.TryGetValue((from, to), out var expected)
                    || expected.Weight != edge.Num("weight")) return true;
                // Legacy graphs may omit eager; compare every other count and explicit eager counts.
                var kinds = edge.Obj("kinds") ?? [];
                var keys = expected.Kinds.Keys.Concat(kinds.Select(k => k.Key)).Distinct();
                return keys.Any(key => !(key == "eager" && !kinds.ContainsKey("eager"))
                    && OrZero(expected.Kinds.GetValueOrDefault(key)) != OrZero(kinds.Num(key) ?? 0));
            });
            if (mismatch) errors.Add(Error("/edges", "must match aggregated raw-facts imports"));
            if (ownership.Count != files.Count || ownership.Any(f => !files.Contains(f))) errors.Add(Error("/files", "must match module-graph file ownership"));
        }
        if (errors.Count > 0) throw Ca.Fail("input/facts-incompatible", "Raw facts are invalid or do not match the module graph.", null,
            new JsonObject { ["errors"] = Schemas.First20(errors) }, "regenerate raw-facts and module-graph together");
    }

    static JsonObject Error(string path, string message) => new() { ["path"] = path, ["message"] = message };

    static double OrZero(double value) => double.IsNaN(value) ? 0 : value;   // `x || 0`

    // JS `a !== b` negated, for two present JSON values: objects and arrays from different documents are never identical.
    static bool StrictEqual(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonValue x, JsonValue y) when x.GetValueKind() == y.GetValueKind() => x.GetValueKind() switch
        {
            JsonValueKind.String => x.GetValue<string>() == y.GetValue<string>(),
            JsonValueKind.Number => x.D() == y.D(),
            _ => true,   // true/true, false/false
        },
        _ => false,
    };
}
