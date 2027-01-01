using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/internal-leak.mjs: other modules import a module's internal files instead of going through one
// entry point. Entry files are, in order of authority, files matching `rules.coupling.internalLeak.entries`, else an
// index.* (JS/TS) or __init__.py directly in the module's folder. warning: configured entries are bypassed; info: a
// detected entry is bypassed, or a module without entry has `minFiles`+ internal files reached. Vendored modules are not
// judged. Java (and C/C++) is not checked: no entry-file convention.
public static partial class InternalLeak
{
    public const string Code = "coupling/internal-leak";
    const string Dimension = "coupling", Severity = "warning";
    const double Confidence = 1;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, 1, Enabled, Run);

    [GeneratedRegex(@"^(index\.(?:[cm]?[jt]sx?)|__init__\.py)$")] private static partial Regex EntryFile();
    // Bundled third-party code is imported the way its bundler laid it out.
    [GeneratedRegex(@"(^|/)(vendor|vendored|third_party|third-party)/")] private static partial Regex Vendored();

    // Upstream switches java, kotlin, c and cpp off: no entry-file convention to compare against. Nor have csharp (PORT-043) and declared languages (PORT-048).
    public static bool Enabled(JsonObject config, JsonObject? facts) =>
        facts is not null && facts["imports"] is JsonArray && facts["repository"].Str("language") is var language
        && language is not ("java" or "kotlin" or "c" or "cpp" or "csharp") && !Languages.IsDeclared(language);

    public static (List<string>? entries, double minFiles) Options(JsonObject? config)
    {
        var coupling = R.Path(config, "rules", "coupling");
        if (!R.Has(coupling, "internalLeak")) return (null, 3);
        var raw = coupling!["internalLeak"];
        Exception Invalid(string message) => Ca.Fail("config/internal-leak-invalid", message,
            new JsonObject { ["option"] = "rules.coupling.internalLeak" }, new JsonObject { ["value"] = R.Clone(raw) },
            "see \"Entry points\" in the code-analysis usage guide for the expected shape");
        if (raw is not JsonObject o) throw Invalid("\"rules.coupling.internalLeak\" must be an object.");
        // `raw.entries === undefined ? null : typeof raw.entries === 'string' ? [raw.entries] : raw.entries` (a null stays null)
        var entriesNode = o["entries"];
        List<string>? entries = null;
        if (Ca.IsString(entriesNode)) entries = [entriesNode!.GetValue<string>()];
        else if (entriesNode is not null)
        {
            if (entriesNode is not JsonArray list || list.Count == 0 || !list.All(g => Ca.IsString(g) && g!.GetValue<string>().Length > 0))
                throw Invalid("\"entries\" must be one or more path globs.");
            entries = [.. Ca.StringItems(list)];
        }
        var minFilesNode = o["minFiles"] ?? JsonValue.Create(3);
        if (!Ca.IsInteger(minFilesNode) || minFilesNode.D() < 1) throw Invalid("\"minFiles\" must be a whole number of at least 1.");
        return (entries, minFilesNode.D());
    }

    sealed class Reached { public List<JsonObject> Imports = []; public HashSet<string> Internal = []; public HashSet<string> Consumers = []; public int ViaEntry; }

    public static List<JsonObject> Run(JsonObject graph, JsonObject config, JsonObject? facts)
    {
        if (!Enabled(config, facts)) return [];
        var (entryGlobs, minFiles) = Options(config);
        var isConfiguredEntry = entryGlobs is not null ? Glob.Matcher(entryGlobs) : null;
        var fileModule = (graph["fileModules"] as JsonObject ?? []).Select(kv => (file: kv.Key, id: Js.String(kv.Value))).ToList();
        var moduleOf = fileModule.ToDictionary(kv => kv.file, kv => kv.id);
        var excluded = Ca.StringItems(graph["excluded"]?["roles"]).ToHashSet();
        var skip = facts!["files"].AsArrayOrEmpty().Where(f => f!.Str("role") is { } role && excluded.Contains(role)).Select(f => f!.Str("path")!).ToHashSet();
        var modules = new Dictionary<string, JsonObject>();
        foreach (var m in graph["modules"].AsArrayOrEmpty().Cast<JsonObject>()) modules[m.Str("id")!] = m;

        // Files per module, and each module's entry files with where they came from.
        var filesOf = new JsMap<string, List<string>>();
        foreach (var (file, id) in fileModule)
        {
            if (skip.Contains(file)) continue;
            if (!filesOf.Has(id)) filesOf.Set(id, []);
            filesOf.Get(id)!.Add(file);
        }
        var entriesOf = new Dictionary<string, (List<string> files, string source)>();
        foreach (var (id, files) in filesOf.Entries)
        {
            var folder = modules.GetValueOrDefault(id)?.Str("path") ?? "";
            var configured = isConfiguredEntry is not null ? files.Where(isConfiguredEntry).ToList() : [];
            var detected = files.Where(f => EntryFile().IsMatch(f.Split('/')[^1]) && ParentOf(f) == folder).ToList();
            entriesOf[id] = configured.Count > 0 ? (R.SortedText(configured), "config") : detected.Count > 0 ? (R.SortedText(detected), "detected") : ([], "none");
        }

        var reached = new Dictionary<string, Reached>();
        foreach (var imp in facts["imports"].AsArrayOrEmpty().Cast<JsonObject>())
        {
            if (!imp["resolved"].Truthy() || skip.Contains(imp.Str("from")!) || skip.Contains(imp.Str("to")!)) continue;
            var from = moduleOf.GetValueOrDefault(imp.Str("from")!);
            var to = moduleOf.GetValueOrDefault(imp.Str("to")!);
            if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || from == to) continue;
            if (!reached.TryGetValue(to, out var r)) reached[to] = r = new();
            if (entriesOf[to].files.Contains(imp.Str("to")!)) { r.ViaEntry += 1; continue; }
            r.Internal.Add(imp.Str("to")!); r.Consumers.Add(from);
            var item = new JsonObject { ["file"] = imp.Str("from"), ["line"] = R.Clone(imp["line"]), ["to"] = imp.Str("to") };
            R.Flags(item, imp, "typeOnly", "lazy", "conditional");
            r.Imports.Add(item);
        }

        var output = new List<JsonObject>();
        foreach (var id in R.SortedText(reached.Keys))
        {
            var r = reached[id];
            if (r.Imports.Count == 0) continue;
            var entry = entriesOf[id];
            var m = modules.GetValueOrDefault(id);
            var label = m?["label"] is { } l ? Js.String(l) : id;
            var total = filesOf.Get(id)?.Count ?? 0;
            if (entry.source == "none" && r.Internal.Count < minFiles) continue;
            if (Vendored().IsMatch($"{m?.Str("path") ?? ""}/")) continue;
            var level = entry.source == "config" ? "warning" : "info";
            Js.Sort(r.Imports, (a, b) => Ca.CompareText(a.Str("file")!, b.Str("file")!) is var c and not 0 ? c
                : a["line"]!.D() - b["line"]!.D() is var d and not 0 ? d : Ca.CompareText(a.Str("to")!, b.Str("to")!));
            var internalFiles = R.SortedText(r.Internal);
            var consumers = R.SortedText(r.Consumers);
            var n = r.Imports.Count;
            var message = entry.source == "none"
                ? $"{label} has no entry file: {consumers.Count} module{(consumers.Count == 1 ? " imports" : "s import")} {internalFiles.Count} of its {total} files directly ({n} import{(n == 1 ? "" : "s")})."
                : $"{label} has an entry point ({string.Join(", ", entry.files)}), but {n} import{(n == 1 ? "" : "s")} from {consumers.Count} module{(consumers.Count == 1 ? "" : "s")} reach {internalFiles.Count} of its internal files directly.";
            var path = m?.Str("path");
            output.Add(new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = level, ["confidence"] = Confidence, ["message"] = message,
                ["subject"] = new JsonObject { ["module"] = id },
                ["evidence"] = new JsonObject
                {
                    ["entries"] = Ca.Strings(entry.files), ["entrySource"] = entry.source,
                    ["internalFiles"] = Ca.Strings(internalFiles), ["moduleFiles"] = total, ["consumers"] = Ca.Strings(consumers),
                    ["viaEntry"] = r.ViaEntry, ["totalImports"] = n,
                    ["files"] = Ca.Strings(R.SortedText(r.Imports.Select(i => i.Str("file")!).Distinct())),
                    ["imports"] = R.Arr(r.Imports),
                    ["threshold"] = new JsonObject { ["minFiles"] = minFiles },
                },
                ["supportedFixes"] = entry.source == "none"
                    ? Ca.Strings([$"add an entry file to {(string.IsNullOrEmpty(path) ? label : path)} that re-exports what other modules use, and import from it",
                        "if deep imports are the project convention, set rules.coupling.internalLeak.entries or ignore the rule in the analysis config"])
                    : Ca.Strings([$"export what consumers need from {entry.files[0]} and change the cited imports to use it",
                        "if a file is meant to be public, add it to rules.coupling.internalLeak.entries"]),
            });
        }
        return output;
    }

    static string ParentOf(string file) { var i = file.LastIndexOf('/'); return i == -1 ? "" : file[..i]; }
}
