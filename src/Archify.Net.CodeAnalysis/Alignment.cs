using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// overlay/inject.mjs alignDiagram + findingModules, and lib/diagram-mapping.mjs resolveMapping: which modules each diagram
// component owns, the component-level edges, and every finding with the modules and components it touches.
public static partial class Alignment
{
    // alignDiagram({ ir, graph, map, facts, findings, run }) → { components, edges, undeclaredEdges, unmapped, listed, mapped,
    // ambiguousModules } (`mapped` a number). Component `findings` and fileList `findings` hold copies of the findings.
    public static JsonObject AlignDiagram(JsonObject? ir, JsonObject graph, JsonObject? map, JsonObject? facts, JsonArray findings, JsonObject run)
    {
        var graphModules = graph["modules"]!.AsArray().Select(m => m!.AsObject()).ToList();
        var graphEdges = graph["edges"]!.AsArray().Select(e => e!.AsObject()).ToList();
        var fs = findings.Select(f => f!.AsObject()).ToList();
        var modules = new Dictionary<string, JsonObject>();
        foreach (var m in graphModules) modules[Overview.Id(m)] = m;
        var mapping = ir is not null ? ResolveMapping(ir, graph, map) : new JsMap<string, List<string>>();
        var claimed = mapping.Values.SelectMany(ids => ids).ToHashSet();
        var owners = new JsMap<string, List<string>>();
        foreach (var (cid, ids) in mapping.Entries)
            foreach (var id in ids)
            {
                if (!owners.Has(id)) owners.Set(id, []);
                owners.Get(id)!.Add(cid);
            }
        var ambiguous = owners.Entries.Where(o => o.Value.Count > 1).ToList();
        foreach (var o in ambiguous) Js.SortDefault(o.Value); // `ids.sort()` sorts the owners list in place
        Js.Sort(ambiguous, (a, b) => Js.LocaleCompare(a.Key, b.Key));
        var ambiguousModules = new JsonArray([.. ambiguous.Select(o => (JsonNode)new JsonObject { ["id"] = o.Key, ["components"] = Ca.Strings(o.Value) })]);
        var uniqueOwner = owners.Entries.Where(o => o.Value.Count == 1).ToDictionary(o => o.Key, o => o.Value[0]);
        var fileIndex = IndexFiles(graph, facts);
        var findingsByFile = new Dictionary<string, List<JsonObject>>();
        foreach (var f in fs)
            foreach (var file in FindingFiles(f))
                (findingsByFile.TryGetValue(file, out var list) ? list : findingsByFile[file] = []).Add(f);

        // Indicators show open findings: one accepted in the baseline stays listed but does not colour the diagram. An accepted
        // error keeps its red ring: the baseline stops it from failing CI, it does not make the structure sound.
        var accepted = (run["review"]?["findings"] as JsonObject ?? []).Where(p => p.Value.Str("status") == "accepted").Select(p => p.Key).ToHashSet();
        var openFindings = fs.Where(f => !accepted.Contains(Overview.Id(f)) || f.Str("severity") == "error").ToList();
        var componentFindingSets = new List<List<JsonObject>>();
        var components = new List<JsonObject>();
        foreach (var c in ir?["components"].AsArrayOrEmpty().Select(c => c!.AsObject()) ?? [])
        {
            var cid = Js.String(c["id"]);
            var ids = mapping.Get(cid) ?? [];
            var mods = ids.Select(id => modules.GetValueOrDefault(id)).OfType<JsonObject>().ToList();
            var set = ids.ToHashSet();
            var unique = ids.Where(id => uniqueOwner.GetValueOrDefault(id) == cid).ToHashSet();
            var filePaths = ids.SelectMany(id => fileIndex.GetValueOrDefault(id) ?? []).Select(f => Js.String(f["path"])).ToHashSet();
            var outgoing = Aggregate(graphEdges.Where(e => unique.Contains(Js.String(e["from"])) && !unique.Contains(Js.String(e["to"]))), "to", uniqueOwner, owners);
            var incoming = Aggregate(graphEdges.Where(e => unique.Contains(Js.String(e["to"])) && !unique.Contains(Js.String(e["from"]))), "from", uniqueOwner, owners);
            var internalImports = graphEdges.Where(e => unique.Contains(Js.String(e["from"])) && unique.Contains(Js.String(e["to"]))).Sum(e => e["weight"]!.D());
            var componentFindings = fs.Where(f => Touches(f, set, cid, filePaths)).ToList();
            componentFindingSets.Add(componentFindings);
            var component = new JsonObject();
            Overview.Put(component, "id", c, "id");
            Overview.Put(component, "label", c, "label");
            var ambiguousHere = ids.Where(id => owners.Get(id)?.Count > 1).ToList();
            Js.SortDefault(ambiguousHere);
            component["ambiguousModules"] = Ca.Strings(ambiguousHere);
            component["modules"] = new JsonArray([.. mods.Select(m => (JsonNode)Pick(m, "id", "label", "path", "files", "loc", "fanIn", "fanOut", "instability", "entry"))]);
            component["files"] = mods.Sum(m => m["files"]!.D());
            component["loc"] = mods.Sum(m => m["loc"]!.D());
            component["internalImports"] = internalImports;
            component["outgoing"] = outgoing;
            component["incoming"] = incoming;
            component["fileList"] = new JsonArray([.. ids.SelectMany(id => (fileIndex.GetValueOrDefault(id) ?? []).Select(f =>
            {
                var item = (JsonObject)f.DeepClone();
                item["module"] = id;
                item["findings"] = Copies(findingsByFile.GetValueOrDefault(Js.String(f["path"])) ?? []);
                return (JsonNode)item;
            }))]);
            component["findings"] = Copies(componentFindings);
            component["indicators"] = Indicators(set, mods, openFindings, uniqueOwner, filePaths, run, componentFindings, accepted, graph["repository"].Str("language"));
            components.Add(component);
        }

        // Component-level edges (deduplicated, both directions kept separately).
        var edgeMap = new JsMap<string, JsonObject>();
        foreach (var c in components)
            foreach (var o in c["outgoing"]!.AsArray())
                if (o!["component"].Truthy())
                {
                    var to = Js.String(o["component"]);
                    edgeMap.Set($"{Js.String(c["id"])}>{to}", new JsonObject
                    {
                        ["from"] = c["id"]!.DeepClone(), ["to"] = to, ["weight"] = o["weight"]!.DeepClone(), ["evidence"] = o["evidence"]!.DeepClone(),
                    });
                }
        var edges = edgeMap.Values.ToList();
        Js.Sort(edges, (a, b) =>
        {
            string af = Js.String(a["from"]), bf = Js.String(b["from"]);
            return string.CompareOrdinal(af, bf) < 0 ? -1 : string.CompareOrdinal(af, bf) > 0 ? 1 : string.CompareOrdinal(Js.String(a["to"]), Js.String(b["to"])) < 0 ? -1 : 1;
        });
        var declared = ir?["connections"].AsArrayOrEmpty()
            .Where(c => c is JsonObject && Ca.IsString(c["from"]) && Ca.IsString(c["to"]))
            .Select(c => $"{Js.String(c!["from"])}>{Js.String(c["to"])}").ToHashSet() ?? [];
        // Whether the diagram draws each code-level edge: the analysis page marks the ones it does not.
        foreach (var e in edges) e["declared"] = declared.Contains($"{Js.String(e["from"])}>{Js.String(e["to"])}");
        var undeclaredEdges = new JsonArray([.. edges.Where(e => !e["declared"]!.GetValue<bool>()).Select(e => e.DeepClone())]);
        var unmapped = new JsonArray([.. graphModules.Where(m => !claimed.Contains(Overview.Id(m))).Select(m =>
        {
            var u = Pick(m, "id", "label", "path", "files", "loc", "fanIn", "fanOut");
            u["fileList"] = new JsonArray([.. (fileIndex.GetValueOrDefault(Overview.Id(m)) ?? []).Select(f =>
            {
                var item = (JsonObject)f.DeepClone();
                item["module"] = Overview.Id(m);
                return (JsonNode)item;
            })]);
            return (JsonNode)u;
        })]);
        var fileModule = facts is not null
            ? fileIndex.SelectMany(kv => kv.Value.Select(f => (path: Js.String(f["path"]), id: kv.Key))).GroupBy(p => p.path).ToDictionary(g => g.Key, g => g.Last().id)
            : FileModules(graph);
        var reviewed = run["review"].Truthy() ? run["review"]!["findings"] as JsonObject : null;
        var listed = new JsonArray();
        for (var i = 0; i < fs.Count; i++)
        {
            var f = fs[i];
            var item = new JsonObject();
            if (reviewed?[Overview.Id(f)].Truthy() == true) item["review"] = reviewed[Overview.Id(f)]!.DeepClone();
            foreach (var (key, value) in f) item[key] = value?.DeepClone();
            item["reviewTarget"] = Review.ReviewTargetDigest(f);
            item["moduleIds"] = FindingModules(f, fileModule);
            item["componentIds"] = Ca.Strings(components.Where((c, ci) => componentFindingSets[ci].Contains(f)).Select(c => Js.String(c["id"])));
            listed.Add(item);
        }
        return new JsonObject
        {
            ["components"] = new JsonArray([.. components]),
            ["edges"] = new JsonArray([.. edges]),
            ["undeclaredEdges"] = undeclaredEdges,
            ["unmapped"] = unmapped,
            ["listed"] = listed,
            ["mapped"] = components.Count(c => c["modules"]!.AsArray().Count > 0),
            ["ambiguousModules"] = ambiguousModules,
        };
    }

    // bin/check.mjs: `new Map(Object.entries(graph.fileModules || {}))`
    public static Dictionary<string, string> FileModules(JsonObject graph) =>
        (graph["fileModules"] as JsonObject ?? []).ToDictionary(kv => kv.Key, kv => Js.String(kv.Value));

    // Modules a finding is about: named directly, or owning one of its files. Files outside the graph contribute nothing.
    public static JsonArray FindingModules(JsonObject f, IReadOnlyDictionary<string, string> fileModule)
    {
        var sub = f["subject"] as JsonObject ?? [];
        var ids = new List<string>();
        void Add(string id) { if (!ids.Contains(id)) ids.Add(id); }
        if (Ca.IsString(sub["module"])) Add(Js.String(sub["module"]));
        if (sub["modules"] is JsonArray modules) foreach (var m in modules) Add(Js.String(m)); // ponytail: module ids are strings
        foreach (var file in FindingFiles(f)) if (fileModule.TryGetValue(file, out var id)) Add(id);
        Js.Sort(ids, (a, b) => Ca.CompareText(a, b));
        return Ca.Strings(ids);
    }

    // A boundary finding is about both ends of every import that crosses it.
    static IEnumerable<JsonNode?> BoundaryFiles(JsonObject f)
    {
        if (!f["subject"].Truthy() || !f["subject"]!["boundary"].Truthy()) return [];
        return (f["evidence"].Truthy() && f["evidence"]!["imports"].Truthy() ? f["evidence"]!["imports"] : null).AsArrayOrEmpty()
            .SelectMany(i => new[] { i?["file"], i?["to"] });
    }

    // Subject files and source-tool related locations refer to the same owned files.
    static List<string> FindingFiles(JsonObject f)
    {
        var subject = f["subject"].Truthy() ? f["subject"]! : new JsonObject();
        var external = f["external"];
        static bool Primary(JsonNode? location) => location.Str("role") != "related";
        // A source may mark its related locations as references (the target of a forbidden dependency). Then only primary locations own the
        // finding, even when none resolved to a repository file: nativeLocations keeps the role of each one the report gave.
        var primaryOnly = external.Str("relatedLocations") == "reference"
            && external!["locations"].AsArrayOrEmpty().Concat((external["origin"]?["nativeLocations"]).AsArrayOrEmpty()).Any(Primary);
        IEnumerable<JsonNode?> Owned(JsonNode? locations) => locations.AsArrayOrEmpty().Where(l => !primaryOnly || Primary(l)).Select(l => l?["file"]);
        IEnumerable<JsonNode?> all = [
            .. Ca.IsString(subject["file"]) ? [subject["file"]] : Array.Empty<JsonNode?>(),
            .. subject["files"].AsArrayOrEmpty(),
            .. Owned(subject["locations"]),
            .. Owned(external?["locations"]),
            .. BoundaryFiles(f),
        ];
        return all.Where(Ca.IsString).Select(n => n!.GetValue<string>()).Distinct().ToList();
    }

    // A finding touches a component when its subject names the component, one of its modules, a cycle containing one of its
    // modules, or a file on either end of an import crossing a declared boundary.
    static bool Touches(JsonObject f, HashSet<string> set, string componentId, HashSet<string> filePaths)
    {
        var sub = f["subject"] as JsonObject ?? [];
        if (Ca.IsString(sub["component"]) && Js.String(sub["component"]) == componentId) return true;
        if (FindingFiles(f).Any(filePaths.Contains)) return true;
        if (sub["module"].Truthy() && Ca.IsString(sub["module"]) && set.Contains(Js.String(sub["module"]))) return true;
        if (sub["modules"] is JsonArray modules && modules.Any(m => Ca.IsString(m) && set.Contains(Js.String(m)))) return true;
        return false;
    }

    // Key indicators shown on the diagram and at the top of the panel: what was checked and the value found, as red / amber / blue /
    // green / neutral.
    static JsonObject Indicators(HashSet<string> set, List<JsonObject> mods, List<JsonObject> findings, Dictionary<string, string> owner, HashSet<string> filePaths,
        JsonObject run, List<JsonObject> componentFindings, HashSet<string> accepted, string? language)
    {
        if (mods.Count == 0) return new JsonObject { ["status"] = "grey", ["items"] = new JsonArray() };
        static string Plural(int n) => n == 1 ? "" : "s";
        static string S(JsonNode? node) => Js.String(node);
        static string Files(IEnumerable<JsonObject> cycles) => string.Join(", ", cycles.Select(f => f["subject"]!["files"]!.AsArray().Count));
        static string Colour(string? severity) => severity switch { "error" => "red", "warning" => "amber", _ => "blue" };
        static string? Worst(IEnumerable<JsonObject> group) => new[] { "error", "warning", "info" }.FirstOrDefault(level => group.Any(f => f.Str("severity") == level));
        bool Measured(string code) => !run["suppressed"].AsArrayOrEmpty().Any(c => S(c) == code) && (run["rules"] is not JsonArray rules || rules.Any(c => S(c) == code));
        bool InModule(JsonObject f) => (f["subject"]!["module"]).Truthy() && set.Contains(S(f["subject"]!["module"]));
        bool InFile(JsonObject f) => (f["subject"]!["file"]).Truthy() && filePaths.Contains(S(f["subject"]!["file"]));
        bool IsFileCycle(JsonObject f) => f.Str("code") == "coupling/import-cycle" && f["subject"]!["files"]!.AsArray().Any(p => filePaths.Contains(S(p)));
        bool IsModuleCycle(JsonObject f) => f.Str("code") == "coupling/cycle" && f["subject"]!["modules"]!.AsArray().Any(m => set.Contains(S(m)));
        var items = new JsonArray();
        void Item(string key, string label, string status, string value, IEnumerable<JsonObject> of, IEnumerable<string>? detail = null) => items.Add((JsonNode)new JsonObject
        {
            ["key"] = key, ["label"] = label, ["status"] = status, ["value"] = value, ["detail"] = Ca.Strings(detail ?? []), ["findings"] = Ca.Strings(of.Select(Overview.Id)),
        });

        // The colour follows the highest severity among the cycles here, the text the kind of cycle. Neither a deferred cycle nor a
        // missing finding establishes import safety.
        bool fileChecked = Measured("coupling/import-cycle"), moduleChecked = Measured("coupling/cycle");
        List<JsonObject> fileCycles = findings.Where(IsFileCycle).ToList(), cycles = findings.Where(IsModuleCycle).ToList();
        static string? Kind(JsonObject f) => f["evidence"].Str("kind");
        List<JsonObject> eager = fileCycles.Where(f => Kind(f) == "eager").ToList(), structural = fileCycles.Where(f => Kind(f) == "structural").ToList();
        var lazy = fileCycles.Where(f => Kind(f) is not ("eager" or "structural")).ToList();
        bool acceptedFile = componentFindings.Any(f => accepted.Contains(Overview.Id(f)) && IsFileCycle(f)), acceptedModule = componentFindings.Any(f => accepted.Contains(Overview.Id(f)) && IsModuleCycle(f));
        var fileConclusion = !fileChecked ? "file cycles not checked" : acceptedFile ? "no open file-cycle findings" : "no file cycles";
        var moduleConclusion = !moduleChecked ? "module cycles not checked" : acceptedModule ? "no open module-cycle findings" : "no module cycles";
        var partners = cycles.SelectMany(f => f["subject"]!["modules"]!.AsArray()).Select(S).Where(m => !set.Contains(m))
            .Select(m => owner.TryGetValue(m, out var id) ? $"component:{id}" : $"module:{m}").Distinct().ToList();
        Js.SortDefault(partners);
        var worst = Worst([.. fileCycles, .. cycles]);
        var cycleStatus = worst is not null ? Colour(worst) : fileChecked || moduleChecked ? "green" : "neutral";
        // PORT-042 decision 8: C#, Kotlin (PORT-068) and declared languages (PORT-048) under their own name, where upstream knows Rust and Java.
        var (name, note) = language switch
        {
            "rust" => ("Rust", "runtime loading order not implied"), "csharp" => ("C#", "type initialization not assessed"),
            "kotlin" => ("Kotlin", "class initialization not assessed"),
            _ when Languages.IsDeclared(language) => (language!, "runtime loading not assessed"), _ => ("Java", "class initialization not assessed"),
        };
        Item("cycle", "Circular dependency", cycleStatus,
            eager.Count > 0 ? $"module-scope import cycle ({Files(eager)} files); load-time behavior unverified"
            : structural.Count > 0 ? $"structural {name} dependency cycle ({Files(structural)} files); {note}"
            : lazy.Count > 0 ? $"cycle with deferred or conditional imports ({Files(lazy)} files); initialization behavior not proven"
            : cycles.Count > 0 ? $"{(partners.Count == 0 ? "package-level cycle inside this component" : $"package-level cycle with {partners.Count} other{Plural(partners.Count)}")}; {fileConclusion}"
            : fileChecked && moduleChecked ? acceptedFile || acceptedModule ? "no open cycle findings" : "none"
            : fileChecked ? $"{fileConclusion}; {moduleConclusion}" : moduleChecked ? $"{moduleConclusion}; {fileConclusion}" : "not checked",
            [.. fileCycles, .. cycles], cycleStatus == "green" ? [] : partners);
        var hubs = findings.Where(f => f.Str("code") == "coupling/hub" && InModule(f)).ToList();
        var hubChecked = Measured("coupling/hub");
        Item("hub", "Hub module", hubs.Count > 0 ? "amber" : hubChecked ? "green" : "neutral",
            hubs.Count > 0 ? string.Join(", ", hubs.Select(h => $"{S(h["subject"]!["module"])} (in {S(h["evidence"]!["fanIn"])} · out {S(h["evidence"]!["fanOut"])})")) : hubChecked ? "none" : "not checked", hubs);
        // The rest is present only when the rule reported something here: an unconfigured check must not read as a green "no violations".
        var concentrated = findings.Where(f => f.Str("code") == "coupling/concentration" && (InModule(f) || InFile(f))).ToList();
        if (concentrated.Count > 0) Item("concentration", "Concentration", concentrated.Any(f => f.Str("severity") == "warning") ? "amber" : "blue", string.Join("; ", concentrated.Select(f =>
        {
            JsonNode s = f["subject"]!, ev = f["evidence"]!;
            if (s["file"].Truthy()) return $"{S(s["file"])}: {S(ev["loc"])} lines";
            var parts = new List<string>();
            if (ev["reach"].Truthy()) parts.Add($"{S(ev["reach"]!["dependents"])} of {S(ev["reach"]!["modules"])} other modules depend on it");
            if (ev["size"].Truthy()) parts.Add($"{Js.Num(Js.Round(ev["size"]!["share"]!.D() * 100))}% of the analyzed lines");
            return $"{S(s["module"])}: {string.Join(", ", parts)}";
        })), concentrated);
        var boundaries = findings.Where(f => f.Str("code") == "architecture/boundary" && BoundaryFiles(f).Any(p => p is not null && filePaths.Contains(S(p)))).ToList();
        if (boundaries.Count > 0) Item("boundary", "Architecture boundary", boundaries.Any(f => f.Str("severity") == "error") ? "red" : "amber",
            string.Join(", ", boundaries.Select(f => $"{S(f["subject"]!["boundary"]!["from"])} → {S(f["subject"]!["boundary"]!["to"])} ({S(f["evidence"]!["totalImports"])} import{(f["evidence"].Num("totalImports") == 1 ? "" : "s")})")) + " cross a configured boundary", boundaries);
        var leaks = findings.Where(f => f.Str("code") == "coupling/internal-leak" && InModule(f)).ToList();
        if (leaks.Count > 0) Item("entry", "Entry point", leaks.Any(f => f.Str("severity") == "warning") ? "amber" : "blue", string.Join("; ", leaks.Select(f =>
        {
            var ev = f["evidence"]!;
            int consumers = ev["consumers"]!.AsArray().Count, internals = ev["internalFiles"]!.AsArray().Count;
            return $"{S(f["subject"]!["module"])}: {consumers} module{Plural(consumers)} import {internals} internal file{Plural(internals)}{(ev["entries"]!.AsArray().Count > 0 ? ", bypassing its entry point" : ", no entry file")}";
        })), leaks);
        var complex = findings.Where(f => f.Str("code") == "complexity/function" && InFile(f)).ToList();
        static double Measure(JsonObject f, string key) => f["evidence"]![key]!.D();
        Js.Sort(complex, (a, b) => Measure(b, "complexity") - Measure(a, "complexity") is var c && c != 0 ? c : Measure(b, "nesting") - Measure(a, "nesting"));
        if (complex.Count > 0) Item("complexity", "Complex functions", complex.Any(f => f.Str("severity") == "warning") ? "amber" : "blue",
            $"{complex.Count} function{Plural(complex.Count)} over the threshold; highest {S(complex[0]["subject"]!["function"])} (complexity {S(complex[0]["evidence"]!["complexity"])}, nesting {S(complex[0]["evidence"]!["nesting"])})", complex);
        var imported = findings.Where(f => f["external"].Truthy() && FindingFiles(f).Any(filePaths.Contains)).ToList();
        static string Group(JsonObject f) => f["external"].Str("category") == "architecture/boundary" ? "imported-boundary" : f.Str("dimension") == "external-review" ? "external-review" : "conventions";
        foreach (var (key, label) in new[] { ("imported-boundary", "Architecture boundary"), ("conventions", "Project conventions"), ("external-review", "External review") })
        {
            var group = imported.Where(f => Group(f) == key).ToList();
            if (group.Count == 0) continue;
            var tools = group.Select(f => S(f["external"]!["tool"])).Distinct().ToList();
            Js.SortDefault(tools);
            Item(key, label, Colour(Worst(group)), $"{group.Count} finding{Plural(group.Count)} from {string.Join(", ", tools)}", group);
        }
        double fanIn = mods.Sum(m => m["fanIn"]!.D()), fanOut = mods.Sum(m => m["fanOut"]!.D());
        double? instability = fanIn + fanOut == 0 ? null : Js.Round(fanOut / (fanIn + fanOut) * 100) / 100;
        Item("instability", "Instability", "neutral", instability is { } v ? $"{Js.Num(v)} (in {Js.Num(fanIn)} · out {Js.Num(fanOut)})" : "n/a (no edges)", []);
        var last = items[^1]!;
        last["fanIn"] = fanIn; last["fanOut"] = fanOut; last["instability"] = instability;
        return new JsonObject { ["status"] = new[] { "red", "amber", "blue" }.FirstOrDefault(t => items.Any(i => i.Str("status") == t)) ?? "green", ["items"] = items };
    }

    // moduleId -> [{ path, loc, role, importsOut, importedBy }] from raw-facts (per-file counts are resolved in-tree edges only).
    static Dictionary<string, List<JsonObject>> IndexFiles(JsonObject graph, JsonObject? facts)
    {
        var index = new Dictionary<string, List<JsonObject>>();
        if (facts is null) return index;
        var graphModules = graph["modules"]!.AsArray().Select(m => m!.AsObject()).ToList();
        var byDepth = graphModules.ToList();
        Js.Sort(byDepth, (a, b) => Js.String(b["path"]).Split('/').Length - Js.String(a["path"]).Split('/').Length);
        var excluded = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var fileModules = graph["fileModules"].Truthy() ? graph["fileModules"] as JsonObject : null;
        string? ModuleOf(string file)
        {
            if (fileModules is not null) return fileModules[file].Truthy() ? Js.String(fileModules[file]) : null;
            foreach (var m in byDepth)
            {
                var p = Js.String(m["path"]);
                if (p == "") continue;
                if (file == p || file.StartsWith(p + "/", StringComparison.Ordinal)) return Overview.Id(m);
            }
            if (file.Contains('/')) return null;
            var root = graphModules.FirstOrDefault(m => Js.String(m["path"]) == "" && m["entry"].AsArrayOrEmpty().Any(e => Js.String(e) == file));
            return root?["id"].Truthy() == true ? Overview.Id(root) : null;
        }
        var outCount = new Dictionary<string, int>();
        var inCount = new Dictionary<string, int>();
        foreach (var i in facts["imports"].AsArrayOrEmpty())
            if (i!["resolved"].Truthy())
            {
                var from = Js.String(i["from"]); var to = Js.String(i["to"]);
                outCount[from] = outCount.GetValueOrDefault(from) + 1;
                inCount[to] = inCount.GetValueOrDefault(to) + 1;
            }
        foreach (var f in facts["files"].AsArrayOrEmpty().Select(f => f!.AsObject()))
        {
            if (f["role"] is { } role && excluded.Contains(Js.String(role))) continue;
            var path = Js.String(f["path"]);
            var id = ModuleOf(path);
            if (id is null) continue;
            var item = new JsonObject { ["path"] = path };
            Overview.Put(item, "loc", f, "loc");
            Overview.Put(item, "role", f, "role");
            item["importsOut"] = outCount.GetValueOrDefault(path);
            item["importedBy"] = inCount.GetValueOrDefault(path);
            (index.TryGetValue(id, out var list) ? list : index[id] = []).Add(item);
        }
        foreach (var list in index.Values) Js.Sort(list, (a, b) => string.CompareOrdinal(Js.String(a["path"]), Js.String(b["path"])) < 0 ? -1 : 1);
        return index;
    }

    // Sources are filesystem paths; module paths may be Go import paths, Rust crate identities or group names, so use captured
    // file ownership.
    static JsonArray Aggregate(IEnumerable<JsonObject> edges, string side, Dictionary<string, string> owner, JsMap<string, List<string>> owners)
    {
        var acc = new JsMap<string, JsonObject>();
        foreach (var e in edges)
        {
            var other = Js.String(e[side]);
            var ownerId = owner.GetValueOrDefault(other);
            var key = ownerId ?? $"module:{other}";
            if (!acc.Has(key))
            {
                var entry = new JsonObject { ["component"] = ownerId, ["module"] = ownerId is not null ? null : other };
                if (owners.Get(other)?.Count > 1) entry["ambiguous"] = true;
                entry["weight"] = 0d;
                entry["evidence"] = new JsonArray();
                acc.Set(key, entry);
            }
            var a = acc.Get(key)!;
            a["weight"] = a["weight"]!.D() + e["weight"]!.D();
            a["evidence"] = new JsonArray([.. a["evidence"]!.AsArray().Concat(e["evidence"].AsArrayOrEmpty()).Take(6).Select(n => n?.DeepClone())]);
        }
        var list = acc.Values.ToList();
        Js.Sort(list, (a, b) => b["weight"]!.D() - a["weight"]!.D());
        return new JsonArray([.. list]);
    }

    // lib/diagram-mapping.mjs: shared ownership resolution for diagram alignment and pinned comparison.
    static string? NormalizeRelPath(JsonNode? rawPath, JsonNode? repoRoot)
    {
        if (!Ca.IsString(rawPath) || rawPath!.GetValue<string>() == "") return null;
        static string Norm(string p) => TrailingSlashes().Replace(LeadingDotSlash().Replace(p.Replace('\\', '/'), ""), "");
        var norm = Norm(rawPath.GetValue<string>());
        var root = repoRoot.Truthy() ? Js.String(repoRoot) : null;
        var rootPrefix = root is not null && root != "." ? Norm(root) : "";
        if (norm == "" || norm == ".") return "";
        if (rootPrefix != "" && norm == rootPrefix) return "";
        return rootPrefix != "" && norm.StartsWith(rootPrefix + "/", StringComparison.Ordinal) ? norm[(rootPrefix.Length + 1)..] : norm;
    }

    [GeneratedRegex(@"^(?:\./)+")] private static partial Regex LeadingDotSlash();
    [GeneratedRegex(@"/+\z")] private static partial Regex TrailingSlashes();

    public static JsMap<string, List<string>> ResolveMapping(JsonObject ir, JsonObject graph, JsonObject? map)
    {
        var graphModules = graph["modules"]!.AsArray().Select(m => m!.AsObject()).ToList();
        var result = new JsMap<string, List<string>>();
        var files = new Dictionary<string, List<string>>();
        var modulesById = new Dictionary<string, JsonObject>();
        foreach (var m in graphModules)
        {
            files[Overview.Id(m)] = [];
            modulesById.TryAdd(Overview.Id(m), m);
        }
        var hasFileModules = graph["fileModules"].Truthy();
        var fileModules = FileModules(graph);
        foreach (var (file, id) in fileModules) files.GetValueOrDefault(id)?.Add(file);
        // Historical graph exports lack fileModules; retain their entry-file anchors and the directory-path fallback.
        foreach (var m in graphModules)
            if (files[Overview.Id(m)].Count == 0)
            {
                var entry = m["entry"].Truthy() ? Ca.StringItems(m["entry"]).ToList() : [];
                files[Overview.Id(m)] = entry;
                foreach (var file in entry) fileModules[file] = Overview.Id(m);
            }
        var prefixes = new List<(string cid, string prefix, int depth)>();
        var seenPrefix = new HashSet<string>();
        void AddPrefix(string cid, string prefix)
        {
            if (!seenPrefix.Add($"{cid}\0{prefix}")) return;
            prefixes.Add((cid, prefix, prefix != "" ? prefix.Split('/').Length : 0));
        }
        List<JsonObject>? byDepth = null;
        foreach (var c in ir["components"]!.AsArray().Select(c => c!.AsObject()))
        {
            var cid = Js.String(c["id"]);
            if (map?[cid] is JsonArray explicitIds) { result.Set(cid, [.. explicitIds.Select(Js.String).Distinct()]); continue; }
            var ids = new List<string>();
            var sources = c["sources"].Truthy() ? c["sources"].AsArrayOrEmpty().ToList() : [];
            foreach (var s in sources)
            {
                var rel = NormalizeRelPath(s?["path"], graph["repository"]?["root"]);
                if (rel is null) continue;
                var id = fileModules.GetValueOrDefault(rel);
                if (string.IsNullOrEmpty(id) && !hasFileModules && rel != "")
                {
                    if (byDepth is null)
                    {
                        byDepth = graphModules.ToList();
                        Js.Sort(byDepth, (a, b) => Js.String(b["path"]).Split('/').Length - Js.String(a["path"]).Split('/').Length);
                    }
                    var exact = byDepth.FirstOrDefault(m => Js.String(m["path"]) == rel);
                    var hasChildren = byDepth.Any(m => Js.String(m["path"]).StartsWith(rel + "/", StringComparison.Ordinal));
                    var enclosing = hasChildren ? null : byDepth.FirstOrDefault(m => m["path"].Truthy() && rel.StartsWith(Js.String(m["path"]) + "/", StringComparison.Ordinal));
                    id = (exact ?? enclosing) is { } found ? Overview.Id(found) : null;
                }
                if (!string.IsNullOrEmpty(id)) { if (!ids.Contains(id)) ids.Add(id); }
                else AddPrefix(cid, rel);
            }
            // A component with no sources whose id is a module id (the bridge IR, or an IR reusing module ids) maps to that module.
            if (ids.Count == 0 && sources.Count == 0 && modulesById.ContainsKey(cid)) ids.Add(cid);
            foreach (var id in ids)
            {
                var p = modulesById.GetValueOrDefault(id);
                var path = p?["path"].Truthy() == true ? Js.String(p["path"]) : null;
                if (path is not null && files[id].Any(file => file.StartsWith(path + "/", StringComparison.Ordinal))) AddPrefix(cid, path);
            }
            result.Set(cid, ids);
        }
        // A file anchor or explicit map claims its whole module. Other modules follow the most specific directory for each
        // captured file. A split module or tied prefixes retain every owner, so component order cannot decide the result.
        var claimed = result.Values.SelectMany(ids => ids).ToHashSet();
        Js.Sort(prefixes, (a, b) => b.depth - a.depth);
        foreach (var m in graphModules)
        {
            if (claimed.Contains(Overview.Id(m))) continue;
            var owners = new List<string>();
            foreach (var file in files[Overview.Id(m)])
            {
                var matches = prefixes.Where(p => p.prefix == "" || file.StartsWith(p.prefix + "/", StringComparison.Ordinal)).ToList();
                foreach (var match in matches)
                {
                    if (match.depth != matches[0].depth) break;
                    if (!owners.Contains(match.cid)) owners.Add(match.cid);
                }
            }
            foreach (var cid in owners) result.Get(cid)!.Add(Overview.Id(m));
        }
        foreach (var ids in result.Values) Js.SortDefault(ids);
        return result;
    }

    static JsonObject Pick(JsonObject from, params string[] keys)
    {
        var o = new JsonObject();
        foreach (var key in keys) Overview.Put(o, key, from, key);
        return o;
    }

    static JsonArray Copies(IEnumerable<JsonObject> nodes) => new([.. nodes.Select(n => n.DeepClone())]);
}
