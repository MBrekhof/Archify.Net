using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// overlay/inject.mjs alignDiagram + findingModules, and lib/diagram-mapping.mjs resolveMapping: which modules each diagram
// component owns, the component-level edges, and every finding with the modules and components it touches.
// Port decision (PORT-040): each component's `indicators` and the listed findings' `reviewTarget` are left out; `check`
// serializes neither (overview.json and the receipt read other fields), only the HTML overlay payload does.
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

        // ponytail: `accepted`/`openFindings` (inject.mjs:69-70) only feed `indicators`, which is left out.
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
            // ponytail: `reviewTarget: reviewTargetDigest(f)` left out (port decision above).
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
        IEnumerable<JsonNode?> all = [
            .. Ca.IsString(subject["file"]) ? [subject["file"]] : Array.Empty<JsonNode?>(),
            .. subject["files"].AsArrayOrEmpty(),
            .. subject["locations"].AsArrayOrEmpty().Select(l => l?["file"]),
            .. (f["external"]?["locations"].Truthy() == true ? f["external"]!["locations"] : null).AsArrayOrEmpty().Select(l => l?["file"]),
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
