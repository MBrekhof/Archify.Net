using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// overlay/atlas.mjs: the file- and function-level view of the same analysis, as compact arrays indexed by position.
static partial class Atlas
{
    [GeneratedRegex(@"<(?:callback of |anonymous(?:#[0-9]+)?>|(?:static|instance) initializer>)")] private static partial Regex Unstable();

    // PORT-017: an anonymous function expression that is the value of one top-level variable is named by re-parsing the file with
    // the TypeScript compiler upstream; the port has no TypeScript parser, so such a name counts as unstable.
    static bool StableFunctionName(JsonNode fn)
    {
        var kind = fn.Str("syntaxKind");
        if (kind == "FunctionExpression") return false;
        var own = fn["name"].Truthy() ? Js.String(fn["name"]) : "";
        var name = Name(fn);
        var owner = kind is "MethodDeclaration" or "GetAccessor" or "SetAccessor" && own.Length > 0 && name.EndsWith(own, StringComparison.Ordinal) ? name[..^own.Length] : name;
        return !Unstable().IsMatch(owner);
    }

    static string Name(JsonNode fn) => Js.String(fn["qualname"].Truthy() ? fn["qualname"] : fn["name"]);

    // The fewest trailing path segments that no other module shares (`executor`, `cache/decorators`).
    internal static string[] ModuleLabels(IReadOnlyList<string> paths)
    {
        var labels = new string[paths.Count];
        var cursors = new int[paths.Count];
        var tails = new string[paths.Count];
        var counts = new Dictionary<string, int>();
        var active = new List<int>();
        void Count(string tail) => counts[tail] = counts.GetValueOrDefault(tail) + 1;
        void Take(int i, int slash)
        {
            cursors[i] = slash;
            tails[i] = paths[i][(slash + 1)..];
            Count(tails[i]);
        }
        for (var i = 0; i < paths.Count; i++)
        {
            // An empty path still reserves the empty trailing segment against `dir/` or `/`.
            if (paths[i].Length == 0) { labels[i] = "."; Count(""); continue; }
            Take(i, paths[i].LastIndexOf('/'));
            active.Add(i);
        }
        while (active.Count > 0)
        {
            var next = new List<int>();
            foreach (var i in active)
            {
                if (counts[tails[i]] == 1) labels[i] = tails[i];
                else if (cursors[i] == -1) labels[i] = paths[i];
                else next.Add(i);
            }
            counts.Clear();
            foreach (var i in next) Take(i, cursors[i] > 0 ? paths[i].LastIndexOf('/', cursors[i] - 1) : -1);
            active = next;
        }
        return labels;
    }

    static string Title(JsonObject f, Func<string, string> labelOf)
    {
        var s = f["subject"];
        string Label() => labelOf(Js.String(s!["module"]));
        if (f["external"].Truthy())
            return $"{Js.String(f["external"]!["tool"])}{(f["external"]!["ruleId"].Truthy() ? $" / {Js.String(f["external"]!["ruleId"])}" : "")} · {Js.String(f["message"])}";
        return f.Str("code") switch
        {
            "complexity/function" when (s?["function"]).Truthy() => Js.String(s!["function"]) is var name && name.EndsWith(')') ? name : name + "()",
            "coupling/import-cycle" when s?["files"] is JsonArray files => $"Import cycle · {files.Count} files",
            "coupling/cycle" when s?["modules"] is JsonArray modules => $"Module cycle · {modules.Count} modules",
            "coupling/hub" when (s?["module"]).Truthy() => $"Hub · {Label()}",
            "coupling/concentration" => (s?["file"]).Truthy() ? $"Large file · {Js.String(s!["file"]).Split('/')[^1]}" : $"Concentration · {Label()}",
            "coupling/internal-leak" when (s?["module"]).Truthy() => $"Internal imports · {Label()}",
            "architecture/boundary" when (s?["boundary"]).Truthy() => $"{Js.String(s!["boundary"]!["from"])} → {Js.String(s["boundary"]!["to"])}",
            var code => code!,
        };
    }

    public static JsonObject Build(JsonObject graph, JsonObject facts, JsonArray findings, JsonObject? review)
    {
        // graph.fileModules always exists here: the graph is built in this run.
        var fileModule = Alignment.FileModules(graph);
        var graphModules = graph["modules"]!.AsArray().Select(m => m!.AsObject()).ToList();
        Js.Sort(graphModules, (a, b) => Ca.CompareText(Js.String(a["path"]), Js.String(b["path"])) is var c and not 0 ? c : Ca.CompareText(Overview.Id(a), Overview.Id(b)));
        var excludedRoles = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var byModule = new Dictionary<string, List<JsonNode>>();
        foreach (var f in facts["files"]!.AsArray())
        {
            if (f.Str("role") is { } role && excludedRoles.Contains(role) || !fileModule.TryGetValue(Js.String(f!["path"]), out var id)) continue;
            (byModule.TryGetValue(id, out var group) ? group : byModule[id] = []).Add(f);
        }
        var modules = graphModules.Where(m => byModule.ContainsKey(Overview.Id(m))).ToList();
        // A file at the selected scope root can form its own module with an empty directory path.
        var labels = ModuleLabels([.. modules.Select(m => m["path"].Truthy() ? Js.String(m["path"]) : m.Str("label") == "(root)" ? "" : Js.String(m["label"]))]);
        var moduleIndex = modules.Select((m, i) => (Id: Overview.Id(m), i)).ToDictionary(p => p.Id, p => p.i);
        string LabelOf(string id) => moduleIndex.TryGetValue(id, out var i) ? labels[i] : id;

        var files = new JsonArray();
        var fileIndex = new Dictionary<string, int>();
        foreach (var (m, mi) in modules.Select((m, mi) => (m, mi)))
            foreach (var f in byModule[Overview.Id(m)].OrderBy(f => Js.String(f["path"]), StringComparer.Ordinal))
            {
                fileIndex[Js.String(f["path"])] = files.Count;
                files.Add(new JsonArray(f["path"]!.DeepClone(), mi, f["loc"]?.DeepClone()));
            }

        var pairs = new HashSet<(int From, int To)>();
        var resolved = 0;
        foreach (var i in facts["imports"]!.AsArray())
        {
            if (!i!["resolved"].Truthy()) continue;
            resolved++;
            if (fileIndex.TryGetValue(Js.String(i["from"]), out var from) && fileIndex.TryGetValue(Js.String(i["to"]), out var to) && from != to) pairs.Add((from, to));
        }

        var accepted = (review?["findings"] as JsonObject ?? []).Where(p => p.Value.Str("status") == "accepted").Select(p => p.Key).ToHashSet();
        var listed = new List<JsonObject>();
        // A qualified name can identify multiple declarations in one file: link only a unique finding and function with the same range.
        static string? FunctionKey(JsonNode? file, string? name, JsonNode? line, JsonNode? endLine) =>
            file.Truthy() && !string.IsNullOrEmpty(name) && Ca.IsInteger(line) && Ca.IsInteger(endLine) && endLine!.D() >= line!.D()
                ? $"{Js.String(file)}\0{name}\0{Js.String(line)}\0{Js.String(endLine)}" : null;
        var functionFinding = new Dictionary<string, int>();
        JsonArray Indexes(IEnumerable<JsonNode?> paths) => new([.. paths.Where(p => Ca.IsString(p) && fileIndex.ContainsKey(Js.String(p))).Select(p => (JsonNode?)fileIndex[Js.String(p)])]);
        foreach (var f in findings.Select(f => f!.AsObject()))
        {
            JsonNode? s = f["subject"], ev = f["evidence"];
            var code = f.Str("code");
            var entry = new JsonObject
            {
                ["id"] = f["id"]!.DeepClone(), ["code"] = code, ["severity"] = f["severity"]?.DeepClone(), ["title"] = Title(f, LabelOf), ["accepted"] = accepted.Contains(Overview.Id(f)),
            };
            var module = Ca.IsString(s?["module"]) && moduleIndex.TryGetValue(Js.String(s!["module"]), out var mi) ? mi : -1;
            var file = Ca.IsString(s?["file"]) && fileIndex.TryGetValue(Js.String(s!["file"]), out var fi) ? fi : -1;
            JsonArray ImportEdges() => new([.. (ev?["imports"]).AsArrayOrEmpty().Where(i => fileIndex.ContainsKey(Js.String(i!["file"])) && fileIndex.ContainsKey(Js.String(i["to"])))
                .Select(i => (JsonNode?)new JsonArray(fileIndex[Js.String(i!["file"])], fileIndex[Js.String(i["to"])]))]);
            if (f["external"].Truthy())
            {
                var indexes = Indexes(new[] { s?["file"] }.Concat(f["external"]!["locations"].AsArrayOrEmpty().Select(l => l?["file"])).Where(Ca.IsString).DistinctBy(Js.String));
                entry["kind"] = indexes.Count > 0 ? "file" : "other";
                if (indexes.Count > 0) { entry["file"] = indexes[0]!.DeepClone(); entry["files"] = indexes; }
            }
            else if (code == "complexity/function" && file >= 0)
            {
                entry["kind"] = "function";
                if (FunctionKey(s!["file"], s.Str("function"), s["line"], s["endLine"]) is { } key) functionFinding[key] = functionFinding.ContainsKey(key) ? -1 : listed.Count;
            }
            else if (code == "coupling/import-cycle" && s?["files"] is JsonArray cycleFiles)
            {
                entry["kind"] = "cycle";
                entry["files"] = Indexes(cycleFiles);
                var path = Indexes((ev?["path"]).AsArrayOrEmpty());
                entry["path"] = path.Count > 1 ? path : entry["files"]!.DeepClone();
            }
            else if (code == "coupling/cycle" && s?["modules"] is JsonArray cycleModules)
            {
                entry["kind"] = "modules";
                entry["modules"] = new JsonArray([.. cycleModules.Select(Js.String).Where(moduleIndex.ContainsKey).Select(id => (JsonNode?)moduleIndex[id])]);
            }
            // An area highlights the module like a hub, without being counted as one.
            else if (code is "coupling/hub" or "coupling/concentration" && module >= 0) { entry["kind"] = code == "coupling/hub" ? "module" : "area"; entry["module"] = module; }
            else if (code == "coupling/concentration" && file >= 0) { entry["kind"] = "file"; entry["file"] = file; }
            else if (code == "coupling/internal-leak" && module >= 0)
            {
                // Drawn like a boundary finding, plus the module whose internals the imports reach and its entry files.
                entry["kind"] = "edges"; entry["module"] = module; entry["edges"] = ImportEdges(); entry["entries"] = Indexes((ev?["entries"]).AsArrayOrEmpty());
            }
            else if (code == "architecture/boundary") { entry["kind"] = "edges"; entry["edges"] = ImportEdges(); }
            else entry["kind"] = "other";
            listed.Add(entry);
        }

        // [file, name, line, complexity, nesting, length, finding, range, digest, stable name]
        var facted = facts["functions"].AsArrayOrEmpty().Select(fn => (Fn: fn!, Key: FunctionKey(fn!["file"], Name(fn), fn["line"], fn["endLine"]))).ToList();
        var functionCounts = facted.Where(p => p.Key is not null).GroupBy(p => p.Key!).ToDictionary(g => g.Key, g => g.Count());
        var rows = new List<(int File, double Line, string Name, int Finding, JsonArray Row)>();
        foreach (var (fn, key) in facted)
        {
            if (!fileIndex.TryGetValue(Js.String(fn["file"]), out var fi)) continue;
            var finding = key is not null && functionCounts[key] == 1 && functionFinding.TryGetValue(key, out var index) ? index : -1;
            JsonNode? range = fn["sourceRange"], digest = (fn["definition"].Truthy() ? fn["definition"]!["sourceRange"] : range)?["sha256"];
            rows.Add((fi, fn["line"]!.D(), Name(fn), finding, new JsonArray(fi, Name(fn), fn["line"]!.DeepClone(), fn["complexity"]?.DeepClone(), fn["nesting"]?.DeepClone() ?? 0,
                (fn["endLine"] ?? fn["line"])!.D() - fn["line"]!.D() + 1, finding,
                range.Truthy() ? new JsonObject { ["column"] = range!["column"]?.DeepClone(), ["endLine"] = range["endLine"]?.DeepClone(), ["endColumn"] = range["endColumn"]?.DeepClone() } : null,
                digest.Truthy() ? digest!.DeepClone() : null, StableFunctionName(fn))));
        }
        Js.Sort(rows, (a, b) => a.File != b.File ? a.File - b.File : a.Line != b.Line ? a.Line - b.Line : Ca.CompareText(a.Name, b.Name));
        for (var i = 0; i < rows.Count; i++) if (rows[i].Finding != -1) listed[rows[i].Finding]["fn"] = i;

        var unresolved = facts["unresolved"].Truthy() ? facts["unresolved"] : graph["unresolved"];
        double Unresolved(string key) => unresolved.Num(key) ?? 0;
        var language = facts["repository"].Str("language");
        var coverage = new JsonObject
        {
            ["records"] = facts["imports"]!.AsArray().Count, ["resolved"] = resolved, ["external"] = Unresolved("external"), ["unknown"] = Unresolved("unknown") + Unresolved("opaque"),
            ["outside"] = Unresolved("outside"), ["parseErrors"] = facts["parse_errors"].AsArrayOrEmpty().Count(),
        };
        if (language is "c" or "cpp") coverage["notCompiled"] = (facts["languageScope"]?["excludedFiles"]).AsArrayOrEmpty().Count();
        coverage["excluded"] = graph["excluded"].Num("files") ?? 0;
        return new JsonObject
        {
            ["language"] = language,
            ["measured"] = facts["functions"] is JsonArray,
            ["modules"] = new JsonArray([.. modules.Select((m, i) => (JsonNode?)new JsonObject
            {
                ["id"] = m["id"]!.DeepClone(), ["label"] = labels[i], ["path"] = m["path"]?.DeepClone(), ["rootGroup"] = m.Str("path") == "" && m.Str("label") == "(root)",
                ["fanIn"] = m["fanIn"]?.DeepClone(), ["fanOut"] = m["fanOut"]?.DeepClone(),
            })]),
            ["files"] = files,
            ["edges"] = new JsonArray([.. pairs.Order().Select(p => (JsonNode?)new JsonArray(p.From, p.To))]),
            ["functions"] = new JsonArray([.. rows.Select(r => r.Row)]),
            ["findings"] = new JsonArray([.. listed]),
            ["coverage"] = coverage,
        };
    }

    // Atlas 3D draws the same payload; its side panel also quotes each finding's message and first suggested fix.
    public static JsonObject Detail3d(JsonObject findings) => new()
    {
        ["detail"] = new JsonObject(findings["diagnostics"]!.AsArray().DistinctBy(f => Js.String(f!["id"])).Select(f => KeyValuePair.Create(Js.String(f!["id"]), (JsonNode?)new JsonObject
        {
            ["message"] = f["message"].Truthy() ? f["message"]!.DeepClone() : "", ["fix"] = f["supportedFixes"].AsArrayOrEmpty().FirstOrDefault() is var fix && fix.Truthy() ? fix!.DeepClone() : null,
        }))),
        ["run"] = new JsonObject { ["summary"] = findings["summary"]?.DeepClone() },
    };
}
