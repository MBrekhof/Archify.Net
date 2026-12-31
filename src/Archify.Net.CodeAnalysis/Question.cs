using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/explain.mjs, lib/question-calls.mjs and lib/question-incoming.mjs: where to start reading for a question about one file or function.
// Input for an agent, not an analysis. PORT-038 decision 2: for csharp and the languages a facts file declares (PORT-048); upstream's
// call models are refused. Upstream's shape; the limitation texts are the port's (tools/code-analysis-question-seeds.mjs has them too).
static class Question
{
    const int Limit = 40;
    public const string Workflow = "references/function-analysis.md";

    static readonly string[] CSharpCallLimits =
    [
        "Records are the method invocations contained in the selected source range, including lambdas and local functions; they are not necessarily direct or executed calls of the selected function. Constructors, operators, property accessors and methods passed without calling them are not recorded.",
        "csharp-source-method names the statically bound source method. csharp-bodyless-method names an interface, abstract or extern declaration; its implementations are not listed, search for the types that implement or override it. A virtual call names the declared method, not an override. Calls are bound without restore: one that involves a NuGet type can stay unresolved (csharp-unbound). csharp-ambiguous means that several declarations fit, such as overloads with an argument of unknown type or the same type in two projects; csharp-not-in-source means a method declared outside the captured files.",
        "Each factIndex identifies the unchanged record in raw-facts.calls of this snapshot. Coordinates are one-based UTF-16 columns with an exclusive end. Use targetNavigation.location only when its status is valid; it verifies the captured target text, not a new binding.",
        "At most 40 records are included in source order; total/included/omitted describe only the selected range.",
    ];
    static readonly string[] DeclaredCallLimits =
    [
        "Records are the calls contained in the selected source range, as the facts file lists them; whether a call runs is not known.",
        "The producer of the facts file (provenance.adapter) named the targets; nothing here checked the binding. declared-target names the called function, declared-background-target one that the caller does not wait for. A call whose target is only known at run time stays unresolved (declared-dynamic-target), and so does one to a function outside the captured files (declared-target-not-captured).",
        "Each factIndex identifies the unchanged record in raw-facts.calls of this snapshot. Coordinates are one-based UTF-16 columns with an exclusive end. Use targetNavigation.location only when its status is valid; it verifies the captured target text, not a new binding.",
        "At most 40 records are included in source order; total/included/omitted describe only the selected range.",
    ];

    sealed class Reader(string root, string entry, JsonObject? facts)
    {
        readonly string realRoot = SourceText.RealPath(root) ?? root;
        readonly Dictionary<string, JsonObject> cache = [];
        public Dictionary<string, JsonNode> Captured { get; } =
            (facts?["files"]).AsArrayOrEmpty().DistinctBy(f => f.Str("path")).ToDictionary(f => f.Str("path") ?? "", f => f!);
        public Dictionary<string, string> Texts { get; } = [];

        // Is the file still what the facts captured? Evidence objects are shared: callers clone them into the brief.
        public JsonObject Inspect(string file)
        {
            if (cache.TryGetValue(file, out var known)) return known;
            if (file != entry && !Captured.ContainsKey(file))
                return cache[file] = new JsonObject { ["file"] = file, ["currentStatus"] = "not-checked", ["factsStatus"] = "unverifiable", ["parseErrors"] = new JsonArray(), ["reason"] = "target-not-captured" };
            var current = SourceText.ReadInside(realRoot, file);
            var result = new JsonObject
            {
                ["file"] = file, ["currentStatus"] = current.Status,
                ["parseErrors"] = new JsonArray([.. (facts?["parse_errors"]).AsArrayOrEmpty().Where(e => e.Str("path") == file).Select(e => e!.DeepClone())]),
            };
            if (current.Reason is not null) result["reason"] = current.Reason;
            result["factsStatus"] = current.Status != "ok" ? current.Status : Captured.GetValueOrDefault(file).Str("sourceText") is not { } captured ? "unverifiable" : captured == current.Text ? "valid" : "changed";
            if (current.Status == "ok") { result["currentSha256"] = current.TextSha256; Texts[file] = current.Text!; }
            return cache[file] = result;
        }
    }

    static bool HasParseErrors(JsonObject evidence) => evidence["parseErrors"]!.AsArray().Count > 0;
    static string SourceStatus(JsonObject evidence) => evidence.Str("factsStatus") == "valid" && HasParseErrors(evidence) ? "parse-error" : evidence.Str("factsStatus")!;

    public static JsonObject Build(string? question, string entry, string? symbol, string root, JsonNode? document, string? factsPath)
    {
        if (string.IsNullOrEmpty(Js.Trim(question ?? ""))) throw Ca.Fail("task/question-empty", "Provide the question to investigate.");
        var facts = document as JsonObject;
        var language = facts?["repository"].Str("language");
        // A C# file also works without facts: the brief then says what is missing. Any other file has to be one the facts captured.
        if (!entry.EndsWith(".cs", StringComparison.Ordinal) && !(Languages.IsDeclared(language) && (facts!["files"] as JsonArray)?.Any(f => f.Str("path") == entry) == true))
            throw Ca.Fail("task/entry-invalid", "Question mode needs a supported implementation file captured by matching raw facts.", new JsonObject { ["entry"] = entry }, null,
                "pass a C# source file, or a captured file of a language that only the facts file declares");
        if (document is not null && (facts is null || new[] { "files", "functions", "imports" }.Any(key => facts[key] is not JsonArray)))
            throw Ca.Fail("task/facts-invalid", "Expected raw facts with files, functions and imports.", null, null, "regenerate raw-facts.json with code-analysis check");

        var reader = new Reader(root, entry, facts);
        var selected = reader.Inspect(entry);
        if (selected.Str("currentStatus") != "ok") throw Ca.Fail("task/entry-unreadable", $"Cannot read entry: {entry}", new JsonObject { ["entry"] = entry }, selected.DeepClone().AsObject(), "select an existing file inside --root");
        var matches = (facts?["functions"]).AsArrayOrEmpty().Where(f => f.Str("file") == entry && (f.Str("qualname") == symbol || f.Str("name") == symbol)).Select(f => f!).ToList();
        JsonObject? location = null;
        if (!string.IsNullOrEmpty(symbol) && SourceStatus(selected) == "valid")
        {
            var subject = new JsonObject { ["entry"] = entry, ["symbol"] = symbol };
            if (matches.Count != 1) throw Ca.Fail("task/function-unresolved", $"Expected one captured function named {symbol}; found {matches.Count}.", subject, null,
                "use an exact qualname from raw-facts.json, or omit --function and inspect the file");
            var f = matches[0];
            if (!Ca.IsInteger(f["line"]) || !Ca.IsInteger(f["endLine"]) || f["line"]!.D() < 1 || f["endLine"]!.D() < f["line"]!.D() || f["endLine"]!.D() > SourceText.SplitLines(reader.Texts[entry]).Length)
                throw Ca.Fail("task/facts-invalid", "Function range is outside the captured file.", subject);
            location = new JsonObject { ["file"] = entry, ["symbol"] = f["qualname"]?.DeepClone(), ["startLine"] = f["line"]!.DeepClone(), ["endLine"] = f["endLine"]!.DeepClone() };
        }
        // The facts hold one import record per type and line; the brief names each type once, at its first line (plan, imports).
        var imports = (facts?["imports"]).AsArrayOrEmpty().Where(i => i.Str("from") == entry).DistinctBy(i => (i.Str("specifier"), i.Str("to"))).Select(i =>
        {
            var import = i!.DeepClone().AsObject();
            import["originStatus"] = selected["factsStatus"]!.DeepClone();
            if (import.Str("to") is { Length: > 0 } to) import["target"] = reader.Inspect(to).DeepClone();
            return import;
        }).ToList();
        var function = matches.Count == 1 ? matches[0] : null;
        var calls = Calls(facts, factsPath, reader, selected, location, symbol, function);
        var (importers, callers) = Incoming(facts, reader, selected, symbol, function, calls);

        var entryRecord = selected.DeepClone().AsObject();
        if (!string.IsNullOrEmpty(symbol)) entryRecord["requestedFunction"] = symbol;
        entryRecord["location"] = location;
        return new JsonObject
        {
            ["kind"] = "archify-function-question", ["question"] = Js.Trim(question!),
            ["stage"] = "orientation-only", ["root"] = root,
            ["entry"] = entryRecord,
            ["snapshotId"] = facts?["repository"]?["snapshotId"]?.DeepClone(),
            ["factsAvailable"] = facts is not null, ["imports"] = new JsonArray([.. imports]),
            ["calls"] = calls, ["importers"] = importers, ["callers"] = callers,
            ["scope"] = Scope(root, facts),
            ["limitations"] = new JsonArray(
                "Locations and imports are captured static facts, usable only where factsStatus/originStatus is valid; dependency targets have separate freshness checks.",
                "Missing facts or changed source require current-source reading and fresh extraction before reusing captured function ranges.",
                "Empty calls and unresolved/computed imports do not mean no calls or dependencies. Follow current source, subprocesses and configuration as the question requires.",
                "Valid factsStatus means source freshness, not parse completeness; inspect parseErrors before trusting recovered syntax. Import lists cover the entry file, not only the selected function.",
                "Freshness checks cover the entry, its direct import/call targets, displayed incoming sources and binding support. Omitted records and unrelated files were not checked; this is not whole-repository freshness or a semantic analysis.",
                "C# imports are type references, each type listed once at its first line; types reached only through var or new(), and those in Razor, XAML and NuGet packages, are not seen. The imports of any other language are the dependencies the producer of the facts file recorded."),
            ["workflow"] = Workflow,
        };
    }

    public static string RenderMarkdown(JsonObject brief) =>
        $"# Function analysis question\n\n{brief.Str("question")}\n\nOrientation only. Complete the host Agent workflow in [FUNCTION-ANALYSIS.md]({brief.Str("workflow")}) before delivering an analysis.\n\n"
        + "The following JSON records tool observations, not semantic conclusions. Read current source at the recorded root; check each dependency when following it.\n\n"
        + $"```json\n{Js.Stringify(brief, 2)}\n```\n";

    // Index metadata of Git: no working-tree traversal, no mutations.
    static JsonObject Scope(string root, JsonObject? facts)
    {
        var git = new JsonObject { ["status"] = "unknown", ["repositoryRoot"] = null, ["analysisPath"] = null, ["trackedPathCount"] = null, ["outsideAnalysisRoot"] = null };
        FillGit(git, root);
        var files = (facts?["files"]).AsArrayOrEmpty().Select(f => f.Str("path")!).Distinct().Order(StringComparer.Ordinal);
        return new JsonObject
        {
            ["analysisRoot"] = root,
            ["facts"] = facts is null ? new JsonObject { ["status"] = "unknown", ["language"] = null, ["files"] = null }
                : new JsonObject { ["status"] = "captured", ["language"] = facts["repository"].Str("language"), ["files"] = Ca.Strings(files) },
            ["git"] = git,
            ["limitations"] = new JsonArray(
                "Facts file paths are relative to analysisRoot and describe the captured selection, not current whole-repository coverage; language, include/exclude and parse limits still apply when both roots match.",
                "Git scope uses indexed paths only: untracked files and submodule contents are not enumerated; indexed paths may be deleted or changed in the working tree.",
                "Outside regions group repository-relative paths by their first directory (root files keep their names). These are path facts, not subsystem responsibilities."),
        };
    }

    static void FillGit(JsonObject scope, string root)
    {
        static string? Git(string cwd, params string[] args) => new GitRunner { Timeout = TimeSpan.FromSeconds(2) }.Run(cwd, args, 16 * 1024 * 1024) is { Error: null, Status: 0 } run ? run.Text : null;
        var top = Js.Trim(Git(root, "rev-parse", "--show-toplevel") ?? "");
        if (top.Length == 0 || SourceText.RealPath(top) is not { } repoRoot) { scope["reason"] = "Git repository root unavailable (no repository, Git unavailable, or query failed)."; return; }
        var relative = Path.GetRelativePath(repoRoot, SourceText.RealPath(root) ?? root).Replace('\\', '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative)) { scope["reason"] = "Git root does not contain the analysis root."; return; }
        scope["repositoryRoot"] = repoRoot;
        scope["analysisPath"] = relative;
        if (Git(repoRoot, "ls-files", "--cached", "--full-name", "-z") is not { } listed) { scope["reason"] = "Git tracked-path query failed or exceeded its time/output limit."; return; }
        var paths = listed.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
        scope["status"] = "known";
        scope["trackedPathCount"] = paths.Count;
        scope["outsideAnalysisRoot"] = new JsonArray([.. paths.Where(p => relative != "." && !p.StartsWith(relative + "/", StringComparison.Ordinal))
            .GroupBy(p => p.IndexOf('/') is var slash and >= 0 ? p[..(slash + 1)] : p).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => (JsonNode?)new JsonObject { ["region"] = g.Key, ["trackedPaths"] = g.Count() })]);
    }

    // ---- calls in the selected range ----

    static JsonObject Calls(JsonObject? facts, string? factsPath, Reader reader, JsonObject entry, JsonObject? location, string? symbol, JsonNode? function)
    {
        var repository = facts?["repository"];
        var language = repository.Str("language");
        var model = facts.Str("callModel");
        var coverage = language == "csharp" && Regex.IsMatch(repository.Str("adapter") ?? "", "^roslyn@") && model == "csharp-source-v1" ? "roslyn-static-method-bindings-without-restore"
            : Languages.IsDeclared(language) && model == "declared-calls-v1" ? "declared-by-the-facts-file" : null;
        var selection = new JsonObject { ["file"] = entry["file"]!.DeepClone(), ["kind"] = string.IsNullOrEmpty(symbol) ? "entry-file" : "function-source-range", ["range"] = null };
        var result = new JsonObject
        {
            ["coverage"] = "unavailable", ["reason"] = null,
            ["provenance"] = new JsonObject
            {
                ["rawFactsPath"] = factsPath, ["adapter"] = repository?["adapter"]?.DeepClone(), ["adapterRevision"] = repository?["adapterRevision"]?.DeepClone(),
                ["snapshotId"] = repository?["snapshotId"]?.DeepClone(), ["callModel"] = facts?["callModel"]?.DeepClone(),
            },
            ["bindingCoverage"] = coverage ?? "unknown",
            ["factRole"] = "captured-evidence; use targetNavigation for current target locations",
            ["selection"] = selection,
            ["total"] = null, ["included"] = 0, ["omitted"] = null, ["limit"] = Limit, ["records"] = new JsonArray(),
            ["limitations"] = Ca.Strings(Languages.IsDeclared(language) ? DeclaredCallLimits : CSharpCallLimits),
        };
        JsonNode? range = null;
        var reason = entry.Str("factsStatus") != "valid" ? $"entry-{entry.Str("factsStatus")}" : HasParseErrors(entry) ? "entry-parse-errors"
            : coverage is null ? "unsupported-or-unknown-call-model" : facts!["calls"] is not JsonArray ? "calls-not-captured"
            : !string.IsNullOrEmpty(symbol) && (location is null || !SourceRange.ValidSourceRange(reader.Texts[entry.Str("file")!], function, language)) ? "function-range-unavailable" : null;
        if (reason is not null) { result["reason"] = reason; return result; }
        if (!string.IsNullOrEmpty(symbol))
        {
            range = function!["sourceRange"]!.DeepClone();
            range.AsObject().Remove("sha256");
            selection["range"] = range;
        }
        var records = facts!["calls"]!.AsArray().Select((fact, index) => (Fact: fact!, Index: index)).Where(r => r.Fact.Str("file") == entry.Str("file")
            && (range is null || Before(range["line"], range["column"], r.Fact["line"], r.Fact["column"]) && Before(r.Fact["endLine"], r.Fact["endColumn"], range["endLine"], range["endColumn"])))
            .OrderBy(r => r.Fact["line"]!.D()).ThenBy(r => r.Fact["column"]!.D()).ThenBy(r => r.Fact["endLine"]!.D()).ThenBy(r => r.Fact["endColumn"]!.D()).ToList();
        var navigate = Navigator(facts, reader);
        result["coverage"] = "available";
        Count(result, records.Count);
        result["records"] = new JsonArray([.. records.Take(Limit).Select(r =>
            (JsonNode?)new JsonObject { ["factIndex"] = r.Index, ["fact"] = r.Fact.DeepClone(), ["targetNavigation"] = navigate(r.Fact) })]);
        return result;
    }

    static bool Before(JsonNode? aLine, JsonNode? aColumn, JsonNode? bLine, JsonNode? bColumn) => (aLine!.D(), aColumn!.D()).CompareTo((bLine!.D(), bColumn!.D())) <= 0;

    static void Count(JsonObject list, int total)
    {
        list["total"] = total;
        list["included"] = Math.Min(total, Limit);
        list["omitted"] = Math.Max(0, total - Limit);
    }

    static (string?, string?, double?, double?) PointOf(JsonNode? file, JsonNode? name, JsonNode? at) => ((string?)file, (string?)name, at?["line"]?.D(), at?["column"]?.D());

    // Where a captured target is now. Verifies its text and coordinates, not a new binding.
    static Func<JsonNode, JsonObject> Navigator(JsonObject facts, Reader reader)
    {
        var language = facts["repository"].Str("language");
        var functions = facts["functions"].AsArrayOrEmpty().ToLookup(f => PointOf(f!["file"], f["name"], f["sourceRange"]));
        var declarations = facts["methodDeclarations"].AsArrayOrEmpty().ToLookup(d => PointOf(d!["file"], d["name"], d["sourceRange"]));
        static JsonObject Nowhere(string status, JsonNode? reason) => new() { ["status"] = status, ["location"] = null, ["reason"] = reason?.DeepClone() };
        return fact =>
        {
            if (fact["target"] is not JsonObject target) return Nowhere("unresolved", fact["reason"]);
            var file = target.Str("file") ?? fact.Str("file")!;
            if (!reader.Captured.TryGetValue(file, out var captured)) return Nowhere("unverifiable", "target-not-captured");
            var point = PointOf(file, target["name"], target);
            var candidates = functions[point].Concat(fact.Str("resolution") == "csharp-bodyless-method" ? declarations[point] : []).ToList();
            if (candidates.Count != 1 || !SourceRange.ValidSourceRange(captured.Str("sourceText"), candidates[0], language)) return Nowhere("unverifiable", "target-range-unavailable");
            var evidence = reader.Inspect(file);
            var status = SourceStatus(evidence);
            var navigation = new JsonObject { ["status"] = status, ["location"] = null };
            if (status == "valid")
            {
                navigation["location"] = target.DeepClone();
                navigation["location"]!["file"] = file;
            }
            else navigation["reason"] = status == "parse-error" ? "captured-target-parse-errors" : $"target-{status}";
            navigation["evidence"] = evidence.DeepClone();
            return navigation;
        };
    }

    // ---- who refers to the entry ----

    // Reverses the captured edges. No name matching, source search or runtime dispatch.
    static (JsonObject Importers, JsonObject Callers) Incoming(JsonObject? facts, Reader reader, JsonObject entry, string? symbol, JsonNode? function, JsonObject calls)
    {
        JsonObject Unavailable(string? reason) => new()
        {
            ["coverage"] = "unavailable", ["reason"] = reason, ["limit"] = Limit, ["total"] = null, ["included"] = 0, ["omitted"] = null, ["records"] = new JsonArray(),
            ["limitations"] = new JsonArray(
                "Reverse lookup covers only resolved imports and bound calls in this captured selection. Unknown, dynamic, external, excluded or uncollected paths are not a known zero or a complete impact graph.",
                "Counts include captured records whose source is now stale; use navigation only when its status is valid. Only displayed origins, their targets and binding support are freshness-checked, not the entire repository.",
                "Calls target source declarations under the recorded call model. Callers that go through an interface or a base class are not listed for the implementing method: ask about the file of that interface or base class as well. A callsite is not proof of execution, reachability or runtime dispatch; directCaller is present only when captured by the adapter.",
                "Records are sorted by source path and exact call range; at most 40 of each list are shown. total/included/omitted refer to captured records, not distinct source files."),
        };
        var file = entry.Str("file")!;
        JsonObject Bounded(JsonObject list, string key, string from, Func<JsonNode, bool> selects, Func<JsonNode, JsonObject, JsonObject> read)
        {
            var records = facts![key].AsArrayOrEmpty().Select((fact, index) => (Fact: fact!, Index: index)).Where(r => selects(r.Fact)).ToList();
            static double At(JsonNode fact, string name) => fact[name]?.D() ?? 0;
            Js.Sort(records, (a, b) => Ca.CompareText(a.Fact.Str(from)!, b.Fact.Str(from)!) is var c and not 0 ? c
                : new[] { "line", "column", "endLine", "endColumn" }.Select(name => At(a.Fact, name) - At(b.Fact, name)).FirstOrDefault(d => d != 0));
            list["coverage"] = "available";
            Count(list, records.Count);
            list["records"] = new JsonArray([.. records.Take(Limit).Select(r => (JsonNode?)read(r.Fact, new JsonObject { ["fact"] = r.Fact.DeepClone(), ["factIndex"] = r.Index }))]);
            return list;
        }

        var entryReason = facts is null ? "facts-not-captured" : SourceStatus(entry) != "valid" ? $"entry-{SourceStatus(entry)}" : null;
        var importers = Unavailable(entryReason);
        if (entryReason is null) Bounded(importers, "imports", "from", fact => fact["resolved"].Truthy() && fact.Str("to") == file, (fact, record) =>
        {
            var origin = reader.Inspect(fact.Str("from")!);
            var status = SourceStatus(origin);
            record["origin"] = origin.DeepClone();
            record["navigation"] = new JsonObject { ["status"] = status, ["location"] = status == "valid" ? new JsonObject { ["file"] = fact.Str("from"), ["line"] = fact["line"]!.DeepClone() } : null };
            return record;
        });

        var reason = entryReason ?? (calls.Str("coverage") != "available" ? calls.Str("reason") : null);
        var callers = Unavailable(reason);
        if (reason is not null) return (importers, callers);
        var target = string.IsNullOrEmpty(symbol) ? null : new JsonObject
        {
            ["name"] = function!["name"]!.DeepClone(), ["line"] = calls["selection"]!["range"]!["line"]!.DeepClone(), ["column"] = calls["selection"]!["range"]!["column"]!.DeepClone(),
        };
        callers["provenance"] = calls["provenance"]!.DeepClone();
        callers["bindingCoverage"] = calls["bindingCoverage"]!.DeepClone();
        callers["selection"] = new JsonObject { ["file"] = file, ["kind"] = target is null ? "entry-file-bound-targets" : "exact-function-declaration", ["target"] = target };
        var navigate = Navigator(facts!, reader);
        Bounded(callers, "calls", "file", fact => fact["target"] is { } to && (to.Str("file") ?? fact.Str("file")) == file
            && (target is null || PointOf(null, to["name"], to) == PointOf(null, target["name"], target)), (fact, record) =>
        {
            var origin = reader.Inspect(fact.Str("file")!);
            var checkedTarget = navigate(fact);
            var status = SourceStatus(origin) != "valid" ? SourceStatus(origin) : checkedTarget.Str("status");
            record["targetNavigation"] = checkedTarget;
            record["origin"] = origin.DeepClone();
            record["navigation"] = new JsonObject
            {
                ["status"] = status,
                ["location"] = status == "valid" ? new JsonObject(new[] { "file", "line", "column", "endLine", "endColumn" }.Select(key => KeyValuePair.Create(key, fact[key]?.DeepClone()))) : null,
            };
            return record;
        });
        return (importers, callers);
    }
}
