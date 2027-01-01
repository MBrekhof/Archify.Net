using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// schemas/semantics.mjs. The checks run in a fixed order and callers keep the first 20 errors, so the order is the contract.
// JSON reads mirror JS: a missing key and a wrong-typed value both read as absent.
static partial class Semantics
{
    sealed class Report
    {
        public readonly JsonArray Errors = [];
        public void Add(string path, string message, JsonObject? parameters = null) =>
            Errors.Add(new JsonObject { ["path"] = path, ["message"] = message, ["params"] = parameters ?? [] });
        // `seen` holds each item's `item[key]`, compared as JS Set members (strings here).
        public HashSet<string> Unique(JsonNode? items, string key, string prefix)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var i = 0;
            foreach (var item in items.AsArrayOrEmpty())
            {
                var value = item?[key];
                var text = Key(value);
                if (seen.Contains(text)) Add($"{prefix}/{i}/{key}", $"must be unique: {Js.String(value)}", new JsonObject { ["value"] = value?.DeepClone() });
                seen.Add(text);
                i++;
            }
            return seen;
        }
    }

    // A JS Set key for a JSON scalar; strings stay as they are so `files.has(path)` reads naturally.
    static string Key(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : "\0" + Js.Stringify(value);

    public static JsonArray Errors(string name, JsonObject data)
    {
        var report = new Report();
        if (name == "baseline") report.Unique(data["accepted"], "id", "/accepted");
        if (name == "raw-facts") RawFactsErrors(data, report);
        if (name == "module-graph") ModuleGraphErrors(data, report);
        if (name == "findings") report.Unique(data["diagnostics"], "id", "/diagnostics");
        return report.Errors;
    }

    static string PointKey(string? file, JsonNode? point) => Js.Stringify(new JsonArray(file, point?["name"]?.DeepClone(), point?["line"]?.DeepClone(), point?["column"]?.DeepClone()));
    static bool IsPoint(JsonNode? point) => Ca.IsInteger(point?["line"]) && point!["line"]!.D() >= 1 && Ca.IsInteger(point["column"]) && point["column"]!.D() >= 1;
    static double N(JsonNode? n) => n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? v.D() : double.NaN;
    static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string StringifyList(params JsonNode?[] items) => Js.Stringify(new JsonArray([.. items.Select(i => i?.DeepClone())]));

    const string Declared = "declared";
    static readonly Dictionary<string, (string prefix, int latest)> CallModels = new()
    {
        ["py"] = ("python-lexical", 2), ["java"] = ("java-static-lexical", 6), ["kotlin"] = ("kotlin-static-lexical", 2), ["go"] = ("go-source-direct", 4),
        ["rust"] = ("rust-source-direct", 15), ["c"] = ("cpp-source-direct", 1), ["cpp"] = ("cpp-source-direct", 1),
        ["csharp"] = ("csharp-source", 1),     // the port's own (PORT-038)
        [Declared] = ("declared-calls", 1),    // every language the facts file declares (PORT-048)
    };

    sealed record Model(int Py, int Java, int Kotlin, int Go, int Rust, int C, int Cpp, int CSharp, int DeclaredCalls)
    {
        public int Of(string language) => language switch { "py" => Py, "java" => Java, "kotlin" => Kotlin, "go" => Go, "rust" => Rust, "c" => C, "cpp" => Cpp, "csharp" => CSharp, Declared => DeclaredCalls, _ => 0 };
        public bool Any => Py != 0 || Java != 0 || Kotlin != 0 || Go != 0 || Rust != 0 || C != 0 || Cpp != 0 || CSharp != 0 || DeclaredCalls != 0;
    }

    static Model CallModelVersions(JsonObject data)
    {
        var versions = new Dictionary<string, int> { ["py"] = 0, ["java"] = 0, ["kotlin"] = 0, ["go"] = 0, ["rust"] = 0, ["c"] = 0, ["cpp"] = 0, ["csharp"] = 0, [Declared] = 0 };
        var language = data["repository"].Str("language") is var id && Languages.IsDeclared(id) ? Declared : id;
        var callModel = data.Str("callModel");
        if (language is not null && CallModels.TryGetValue(language, out var model))
        {
            for (var version = 1; version <= model.latest; version++)
                if (callModel == $"{model.prefix}-v{version}") versions[language] = version;
            if (language == "py" && callModel == "python-source-v1") versions["py"] = 3;
            if (language == "py" && callModel == "python-source-v2") versions["py"] = 4;
            if (language == "py" && callModel == "python-source-v3") versions["py"] = 5;
        }
        return new(versions["py"], versions["java"], versions["kotlin"], versions["go"], versions["rust"], versions["c"], versions["cpp"], versions["csharp"], versions[Declared]);
    }

    static readonly Dictionary<string, (string language, int version, string message)> ResolutionModels = new()
    {
        ["python-source-declaration"] = ("py", 3, "requires the Python source declaration model"),
        ["java-qualified-static-method"] = ("java", 2, "requires the Java v2 source model"),
        ["java-compiler-source-method"] = ("java", 6, "requires the Java v6 compiler binding model"),
        ["kotlin-scope-function"] = ("kotlin", 1, "requires the Kotlin static lexical model"),
        ["rust-inherent-source-candidate"] = ("rust", 2, "requires the Rust v2 inherent source-candidate model"),
        ["rust-specialized-inherent-source-candidate"] = ("rust", 3, "requires the Rust v3 concrete-specialization source-candidate model"),
        ["rust-lifetime-inherent-source-candidate"] = ("rust", 4, "requires the Rust v4 lifetime-only inherent source-candidate model"),
        ["rust-direct-function"] = ("rust", 1, "requires the Rust source-direct model"),
        ["rust-trait-impl"] = ("rust", 5, "requires the Rust v5 trait impl model"),
        ["rust-trait-method-candidate"] = ("rust", 5, "requires the Rust v5 trait candidate model"),
        ["go-direct-method"] = ("go", 2, "requires the Go v2 concrete-method model"),
        ["go-interface-method"] = ("go", 3, "requires the Go v3 interface-declaration model"),
        ["go-direct-function"] = ("go", 1, "requires the Go source-direct model"),
        ["cpp-direct-source"] = ("cpp", 1, "requires the C/C++ source-direct model"),
        ["csharp-source-method"] = ("csharp", 1, "requires the C# source model"),
        ["csharp-bodyless-method"] = ("csharp", 1, "requires the C# source model"),
        ["declared-target"] = (Declared, 1, "requires the declared-calls-v1 call model and a language the facts file declares"),
        ["declared-background-target"] = (Declared, 1, "requires the declared-calls-v1 call model and a language the facts file declares"),
    };

    static void RawFactsErrors(JsonObject data, Report report)
    {
        var imports = data["imports"]!.AsArray();
        var unresolved = imports.Count(edge => !edge!["resolved"].Truthy());
        if (data["unresolved"]!.AsObject().Sum(p => p.Value!.D()) != unresolved) report.Add("/unresolved", "counter total must match unresolved imports");
        var files = report.Unique(data["files"], "path", "/files");
        RecordedFileErrors(data, files, report);

        var repository = data["repository"]!;
        var language = repository.Str("language");
        var languageScope = data["languageScope"];
        var adapterRevision = N(repository["adapterRevision"]);
        // Dev revision 23 recorded exact ranges before SDK provenance was added.
        var hasTsSdkProvenance = language == "ts" && (adapterRevision >= 24 || languageScope.Str("language") == "ts");
        if (hasTsSdkProvenance) TypeScriptProvenance(data, files, report, adapterRevision);

        var model = CallModelVersions(data);
        if (languageScope.Str("language") == "py")
        {
            if (model.Py < 5) report.Add("/languageScope", "requires the Python v3 source model");
            report.Unique(languageScope!["declarations"], "module", "/languageScope/declarations");
            var index = 0;
            foreach (var input in languageScope["declarations"].AsArrayOrEmpty())
                report.Unique(input!["files"], "file", $"/languageScope/declarations/{index++}/files");
        }
        if (model.Go >= 3 && !(languageScope?["standardLibrary"]).Truthy()) report.Add("/languageScope/standardLibrary", "requires recorded Go v3 SDK scope");
        if (model.Java >= 6 && (!(languageScope?["semantic"]).Truthy() || data["methodDeclarations"] is not JsonArray))
            report.Add("/languageScope/semantic", "requires recorded Java v6 semantic scope and method declarations");
        var sourceTexts = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var file in data["files"].AsArrayOrEmpty()) sourceTexts[Key(file!["path"])] = S(file["sourceText"]);
        var metadata = JavaProjectMetadata(data, files, model, report);

        FunctionRangeErrors(data, sourceTexts, model, report);
        CppContextErrors(data, report);
        MethodDeclarationErrors(data, sourceTexts, model, report);
        // Java build metadata is not a source file, but call evidence may point into it.
        foreach (var input in metadata.Values) sourceTexts[Key(input["file"])] = S(input["sourceText"]);

        var traitDeclarations = TraitDeclarationPoints(data, files, sourceTexts, model, report);
        var context = new CallContext(data, files, model, sourceTexts, metadata, traitDeclarations, report);
        var i = 0;
        foreach (var call in data["calls"].AsArrayOrEmpty()) CallErrors(call!, $"/calls/{i++}", context);
        i = 0;
        foreach (var error in data["parse_errors"].AsArrayOrEmpty())
        {
            if (!files.Contains(Key(error!["path"]))) report.Add($"/parse_errors/{i}/path", "must reference a recorded file");
            i++;
        }
    }

    static void TypeScriptProvenance(JsonObject data, HashSet<string> files, Report report, double adapterRevision)
    {
        var repository = data["repository"]!;
        var languageScope = data["languageScope"];
        var tsScope = languageScope.Str("language") == "ts" ? languageScope : null;
        var sdk = tsScope?["sdk"];
        if (sdk is null || repository.Str("adapter") != $"typescript@{Js.String(sdk["version"])}")
            report.Add("/languageScope/sdk", "TS revision 23 requires the selected SDK version to match repository.adapter");
        var projects = languageScope?["projects"].AsArrayOrEmpty().ToList() ?? [];
        var owners = projects.SelectMany(project => project!["files"].AsArrayOrEmpty().Select(f => Key(f))).ToList();
        if (owners.Count != files.Count || owners.Distinct().Count() != files.Count || owners.Any(file => !files.Contains(file)))
            report.Add("/languageScope/projects", "must assign every recorded source to exactly one TypeScript project");
        var excluded = languageScope?["excludedByProject"].AsArrayOrEmpty().Select(item => Key(item!["file"])).ToList() ?? [];
        if (excluded.Distinct().Count() != excluded.Count || excluded.Any(files.Contains))
            report.Add("/languageScope/excludedByProject", "must list unique source files outside the recorded project facts");
        if (adapterRevision >= 24)
        {
            var sdks = languageScope?["sdks"].AsArrayOrEmpty().ToList() ?? [];
            var adapter = repository.Str("adapter");
            if (sdks.Count == 0 || (sdks.Count == 1 && adapter != $"typescript@{Js.String(sdks[0]!["version"])}") || (sdks.Count > 1 && adapter != "typescript@multi"))
                report.Add("/languageScope/sdks", "TS revision 24 requires every selected SDK and the matching adapter identity");
            if (sdks.Count == 1 && (!SourceRange.Same(sdk?["version"], sdks[0]!["version"]) || !SourceRange.Same(sdk?["source"], sdks[0]!["source"]) || !SourceRange.Same(sdk?["status"], sdks[0]!["status"])))
                report.Add("/languageScope/sdk", "single-SDK provenance must match its selected SDK record");
            if (sdks.Count > 1 && (sdk.Str("version") != "multi" || sdk.Str("source") != "multi" || sdk.Str("status") != "matched"))
                report.Add("/languageScope/sdk", "multi-SDK provenance must use the explicit multi marker");
            var selectedSdks = projects.Select(project => Key(project!["sdkIndex"])).ToHashSet();
            for (var index = 0; index < sdks.Count; index++)
                if (selectedSdks.Count > 0 && !selectedSdks.Contains(Key(index))) report.Add($"/languageScope/sdks/{index}", "each recorded SDK must own a captured project");
            for (var i = 0; i < projects.Count; i++)
            {
                var project = projects[i]!;
                var sdkIndex = project["sdkIndex"];
                var at = Ca.IsInteger(sdkIndex) ? sdkIndex!.D() : -1;
                var selected = at >= 0 && at < sdks.Count ? sdks[(int)at] : null;
                if (!Ca.IsInteger(sdkIndex) || selected is null || !SourceRange.Same(selected["version"], project["sdkVersion"]))
                    report.Add($"/languageScope/projects/{i}/sdkIndex", "must identify the SDK used for this project");
            }
        }
        if (adapterRevision >= 28)
        {
            var sdkByFile = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var project in projects) foreach (var file in project!["files"].AsArrayOrEmpty()) sdkByFile[Key(file)] = Key(project["sdkIndex"]);
            for (var i = 0; i < projects.Count; i++)
            {
                var project = projects[i]!;
                var members = project["members"] is JsonArray m ? m.Select(Key).ToHashSet() : [];
                if (project["members"] is not JsonArray list || project["files"].AsArrayOrEmpty().Any(file => !members.Contains(Key(file)))
                    || list.Any(file => !files.Contains(Key(file)) || sdkByFile.GetValueOrDefault(Key(file)) != Key(project["sdkIndex"])))
                    report.Add($"/languageScope/projects/{i}/members", "requires captured caller Program members including owned files, all under the same SDK");
            }
        }
    }

    static void CppContextErrors(JsonObject data, Report report)
    {
        if (data["repository"].Str("language") is not ("c" or "cpp")) return;
        var scope = data["languageScope"];
        var parsed = scope?["build"]?["units"].AsArrayOrEmpty().Where(unit => unit.Str("status") == "parsed").Select(unit => Key(unit!["file"])).ToHashSet() ?? [];
        var fileContexts = scope?["fileContexts"] as JsonObject;
        void Check(JsonNode? rows, string path, Func<JsonNode, JsonNode?> fileOf)
        {
            var index = 0;
            foreach (var row in rows.AsArrayOrEmpty())
            {
                var file = fileOf(row!);
                var contexts = row!["contexts"] as JsonArray;
                var captured = fileContexts?[Js.String(file)] as JsonArray;
                if (contexts is null || contexts.Count == 0 || contexts.Any(context => !parsed.Contains(Key(context)) || captured?.Any(c => Key(c) == Key(context)) != true))
                    report.Add($"{path}/{index}/contexts", "must identify parsed translation units that captured this file");
                index++;
            }
        }
        Check(data["imports"], "/imports", row => row["from"]);
        Check(data["functions"], "/functions", row => row["file"]);
        Check(data["calls"], "/calls", row => row["file"]);
        var functions = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var fn in data["functions"].AsArrayOrEmpty())
            functions[PointKey(S(fn!["file"]), new JsonObject { ["name"] = fn["name"]?.DeepClone(), ["line"] = fn["sourceRange"]?["line"]?.DeepClone(), ["column"] = fn["sourceRange"]?["column"]?.DeepClone() })] = fn;
        var i = 0;
        foreach (var call in data["calls"].AsArrayOrEmpty())
        {
            if (call!["target"] is JsonNode target)
            {
                var found = functions.GetValueOrDefault(PointKey(S(target["file"]) ?? S(call["file"]), target));
                if (found is null || call["contexts"].AsArrayOrEmpty().Any(context => found["contexts"] is not JsonArray fc || !fc.Any(c => Key(c) == Key(context))))
                    report.Add($"/calls/{i}/target", "must identify a captured definition active in every call context");
            }
            i++;
        }
    }

    static void RecordedFileErrors(JsonObject data, HashSet<string> files, Report report)
    {
        var i = 0;
        foreach (var edge in data["imports"].AsArrayOrEmpty())
        {
            if (!files.Contains(Key(edge!["from"]))) report.Add($"/imports/{i}/from", "must reference a recorded file");
            if (edge["resolved"].Truthy() && !files.Contains(Key(edge["to"]))) report.Add($"/imports/{i}/to", "must reference a recorded file");
            i++;
        }
        i = 0;
        foreach (var symbol in data["symbols"].AsArrayOrEmpty())
        {
            if (!files.Contains(Key(symbol!["file"]))) report.Add($"/symbols/{i}/file", "must reference a recorded file");
            i++;
        }
        i = 0;
        foreach (var fn in data["functions"].AsArrayOrEmpty())
        {
            if (!files.Contains(Key(fn!["file"]))) report.Add($"/functions/{i}/file", "must reference a recorded file");
            if (N(fn["endLine"]) < N(fn["line"])) report.Add($"/functions/{i}/endLine", "must not precede line");
            if (N(fn["deepestLine"]) < N(fn["line"]) || N(fn["deepestLine"]) > N(fn["endLine"])) report.Add($"/functions/{i}/deepestLine", "must lie inside the function");
            i++;
        }
    }

    // Java v5+ records the build files that declare project scope, separately from source files.
    static Dictionary<string, JsonNode> JavaProjectMetadata(JsonObject data, HashSet<string> files, Model model, Report report)
    {
        var metadata = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        if (model.Java < 5) return metadata;
        var scope = data["languageScope"];
        if (scope.Str("language") != "java") report.Add("/languageScope", "requires Java v5 declared project scope");
        report.Unique(scope?["metadata"], "file", "/languageScope/metadata");
        foreach (var input in scope?["metadata"].AsArrayOrEmpty() ?? []) metadata[Key(input!["file"])] = input;   // a later duplicate wins, as Map does
        foreach (var input in metadata.Values)
            if (files.Contains(Key(input["file"])) || Ca.Sha256(S(input["sourceText"]) ?? "undefined") != S(input["sha256"]))
                report.Add("/languageScope/metadata", "must contain separate captured metadata with matching hashes");
        return metadata;
    }

    static readonly Dictionary<string, string> DefinitionLanguage = new()
    {
        ["FunctionDef"] = "py", ["AsyncFunctionDef"] = "py", ["FuncDecl"] = "go", ["InterfaceMethod"] = "go", ["RustItemFn"] = "rust",
        ["KtNamedFunction"] = "kotlin", ["KtSecondaryConstructor"] = "kotlin", ["KtClassInitializer"] = "kotlin", ["KtProperty"] = "kotlin",
    };

    static void FunctionRangeErrors(JsonObject data, Dictionary<string, string?> sourceTexts, Model model, Report report)
    {
        var language = data["repository"].Str("language");
        var adapterRevision = N(data["repository"]?["adapterRevision"]);
        var exactRanges = model.Any || (language == "ts" && adapterRevision >= 23);
        var i = 0;
        foreach (var fn in data["functions"].AsArrayOrEmpty())
        {
            var text = sourceTexts.GetValueOrDefault(Key(fn!["file"]));
            if ((exactRanges || fn["sourceRange"].Truthy()) && !SourceRange.ValidSourceRange(text, fn, language))
                report.Add($"/functions/{i}/sourceRange", "must match exact captured definition range and digest");
            if (language == "ts" && (adapterRevision >= 24 || data["languageScope"].Str("language") == "ts") && !fn["syntaxKind"].Truthy())
                report.Add($"/functions/{i}/syntaxKind", "TypeScript SDK captures require a captured syntax kind");
            if (fn["definition"].Truthy() && !ValidDefinitionExtent(fn, text, language))
                report.Add($"/functions/{i}/definition/sourceRange", "must match exact captured owned definition extent and digest");
            i++;
        }
    }

    static void MethodDeclarationErrors(JsonObject data, Dictionary<string, string?> sourceTexts, Model model, Report report)
    {
        if (data["methodDeclarations"].Truthy() && model.Java < 6 && model.CSharp == 0) report.Add("/methodDeclarations", "requires the Java v6 compiler binding model");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var i = 0;
        foreach (var declaration in data["methodDeclarations"].AsArrayOrEmpty())
        {
            var at = $"/methodDeclarations/{i++}";
            if (!SourceRange.ValidSourceRange(sourceTexts.GetValueOrDefault(Key(declaration!["file"])), declaration, "java"))
                report.Add($"{at}/sourceRange", "must match exact captured declaration range and digest");
            var key = StringifyList(declaration["file"], declaration["name"], declaration["sourceRange"]?["line"], declaration["sourceRange"]?["column"]);
            if (!seen.Add(key)) report.Add(at, "must be a unique method declaration");
        }
    }

    // The owned extent must hash to its recorded digest, belong to this language, and enclose the function range.
    static bool ValidDefinitionExtent(JsonNode fn, string? sourceText, string? language)
    {
        var definition = fn["definition"]!;
        var kind = S(definition["kind"]);
        var range = definition["sourceRange"];
        var slice = SourceRange.RangeText(sourceText, range, language);
        if (slice is null || Ca.Sha256(slice) != range.Str("sha256")) return false;
        if (N(range!["line"]) > N(fn["line"]) || !SourceRange.Same(range["endLine"], fn["endLine"])) return false;
        string?[] expected = kind == "ClangFunction" ? ["c", "cpp"] : [kind is not null && DefinitionLanguage.TryGetValue(kind, out var own) ? own : "java"];
        if (!expected.Contains(language)) return false;
        var inner = fn["sourceRange"];
        if (inner is null) return true;
        var startsAfter = N(range["line"]) > N(inner["line"]) || (N(range["line"]) == N(inner["line"]) && N(range["column"]) > N(inner["column"]));
        return !startsAfter && SourceRange.Same(range["endLine"], inner["endLine"]) && SourceRange.Same(range["endColumn"], inner["endColumn"]);
    }

    static HashSet<string> TraitDeclarationPoints(JsonObject data, HashSet<string> files, Dictionary<string, string?> sourceTexts, Model model, Report report)
    {
        var declarations = new HashSet<string>(StringComparer.Ordinal);
        bool Captured(JsonNode? point) => point is not null && files.Contains(Key(point["file"])) && IsPoint(point);
        var i = 0;
        foreach (var decl in data["traits"].AsArrayOrEmpty())
        {
            if (!Captured(decl!["declaration"])) report.Add($"/traits/{i}/declaration", "must reference a valid captured declaration point");
            var j = 0;
            foreach (var method in decl["methods"].AsArrayOrEmpty())
            {
                if (!Captured(method)) report.Add($"/traits/{i}/methods/{j}", "must reference a valid captured declaration point");
                if (model.Rust >= 15)
                {
                    var text = sourceTexts.GetValueOrDefault(Key(method!["file"]));
                    var probe = method.DeepClone().AsObject();
                    probe["endLine"] = method["sourceRange"]?["endLine"]?.DeepClone();
                    if (!SourceRange.ValidSourceRange(text, probe, "rust") || !SourceRange.Same(method["sourceRange"]?["column"], method["column"])
                        || SourceRange.RangeText(text, method["sourceRange"], "rust") != S(method["name"]))
                        report.Add($"/traits/{i}/methods/{j}/sourceRange", "must match the exact captured trait method name and digest");
                }
                declarations.Add(PointKey(S(method!["file"]), method));
                j++;
            }
            i++;
        }
        i = 0;
        foreach (var edge in data["traitImplementations"].AsArrayOrEmpty())
        {
            foreach (var part in new[] { "trait", "traitMethod", "implementation" })
                if (!Captured(edge![part])) report.Add($"/traitImplementations/{i}/{part}", "must reference a valid captured declaration point");
            if (edge!["traitMethod"].Truthy()) declarations.Add(PointKey(S(edge["traitMethod"]!["file"]), edge["traitMethod"]));
            i++;
        }
        return declarations;
    }

    [GeneratedRegex(@"\n")] private static partial Regex GoBreak();
    [GeneratedRegex(@"\r\n|[\n\r]")] private static partial Regex PyBreak();
    [GeneratedRegex(@"\r\n|[\n\r\u2028\u2029]")] private static partial Regex OtherBreak();
    [GeneratedRegex("^typescript@")] private static partial Regex TypeScriptAdapter();

    // Lookups shared by every call check, built once per document.
    sealed class CallContext
    {
        public readonly Report Report;
        public readonly HashSet<string> Files;
        public readonly Model Model;
        public readonly Dictionary<string, JsonNode> Metadata;
        public readonly HashSet<string> TraitDeclarations;
        public readonly HashSet<string> BrokenFiles;
        public readonly Dictionary<string, List<string>> StaticImports = new(StringComparer.Ordinal);   // insertion order kept: `[...set]` iterates it
        public readonly Dictionary<string, HashSet<string>> RequireImports = new(StringComparer.Ordinal);
        public readonly bool ForwardingModel, CommonJsModel;
        public readonly HashSet<string>? ValueImportLines;
        public readonly Dictionary<string, HashSet<string>>? ProgramMembers;
        public readonly HashSet<string> FunctionStarts, FunctionPoints, MethodDeclarationPoints;
        readonly Dictionary<string, string?> sourceTexts;
        readonly Dictionary<string, string[]?> sourceLines = new(StringComparer.Ordinal);
        readonly Regex lineBreak;

        public CallContext(JsonObject data, HashSet<string> files, Model model, Dictionary<string, string?> texts, Dictionary<string, JsonNode> metadata,
            HashSet<string> traitDeclarations, Report report)
        {
            (Report, Files, Model, sourceTexts, Metadata, TraitDeclarations) = (report, files, model, texts, metadata, traitDeclarations);
            // Each producer counts lines by its own language's line terminators.
            lineBreak = model.Go != 0 || model.Rust != 0 ? GoBreak() : model.Py != 0 || model.CSharp != 0 || model.DeclaredCalls != 0 ? PyBreak() : OtherBreak();
            BrokenFiles = data["parse_errors"].AsArrayOrEmpty().Select(error => Key(error!["path"])).ToHashSet();
            foreach (var edge in data["imports"].AsArrayOrEmpty())
                if (edge!["resolved"].Truthy() && edge.Str("kind") == "static" && !edge["typeOnly"].Truthy())
                {
                    var from = Key(edge["from"]);
                    if (!StaticImports.TryGetValue(from, out var set)) StaticImports[from] = set = [];
                    if (!set.Contains(Key(edge["to"]))) set.Add(Key(edge["to"]));
                }
            foreach (var edge in data["imports"].AsArrayOrEmpty())
                if (edge!["resolved"].Truthy() && edge.Str("kind") == "require" && !edge["typeOnly"].Truthy())
                {
                    var from = Key(edge["from"]);
                    if (!RequireImports.TryGetValue(from, out var set)) RequireImports[from] = set = [];
                    set.Add(Key(edge["to"]));
                }
            var tsAdapter = data["repository"].Str("language") == "ts" && TypeScriptAdapter().IsMatch(data["repository"].Str("adapter") ?? "undefined");
            var callModel = data.Str("callModel");
            ForwardingModel = tsAdapter && callModel is "js-ts-lexical-v5" or "js-ts-lexical-v6";
            CommonJsModel = tsAdapter && callModel == "js-ts-lexical-v6";
            ValueImportLines = ForwardingModel
                ? data["imports"].AsArrayOrEmpty().Where(edge => edge!["resolved"].Truthy() && edge.Str("kind") is "static" or "export" && !edge["typeOnly"].Truthy())
                    .Select(edge => StringifyList(edge!["from"], edge["line"], edge["to"])).ToHashSet()
                : null;
            var functions = data["functions"].AsArrayOrEmpty().ToList();
            if (tsAdapter && N(data["repository"]?["adapterRevision"]) >= 28)
            {
                ProgramMembers = new(StringComparer.Ordinal);
                foreach (var project in data["languageScope"]?["projects"].AsArrayOrEmpty() ?? [])
                {
                    var members = project!["members"] is JsonArray m ? m.Select(Key).ToHashSet() : [];
                    foreach (var file in project["files"].AsArrayOrEmpty()) ProgramMembers[Key(file)] = members;
                }
            }
            FunctionStarts = functions.Select(fn => StringifyList(fn!["file"], fn["name"], fn["line"])).ToHashSet();
            FunctionPoints = functions.Select(fn => StringifyList(fn!["file"], fn["name"], fn["sourceRange"]?["line"], fn["sourceRange"]?["column"])).ToHashSet();
            MethodDeclarationPoints = data["methodDeclarations"].AsArrayOrEmpty()
                .Select(decl => StringifyList(decl!["file"], decl["name"], decl["sourceRange"]?["line"], decl["sourceRange"]?["column"])).ToHashSet();
        }

        public bool ValidPoint(string? file, JsonNode? line, JsonNode? column, bool exclusive = false)
        {
            var key = file ?? "\0undefined";
            if (!sourceLines.TryGetValue(key, out var lines))
                sourceLines[key] = lines = file is not null && sourceTexts.GetValueOrDefault(file) is string text ? lineBreak.Split(text) : null;
            if (lines is null) return false;
            var (l, c) = (N(line), N(column));
            // `lines[point.line - 1].length`: an out-of-range or fractional index reads undefined, and undefined.length throws in JS;
            // l <= lines.length guards the top. A line below 1 would throw upstream; the schema requires >= 1.
            if (!(l <= lines.Length)) return false;
            return c <= lines[(int)l - 1].Length + (exclusive ? 1 : 0);
        }

        // A point in a captured, parse-valid file that lies inside its source.
        public bool CapturedPoint(JsonNode? point) => point is not null && Files.Contains(Key(point["file"])) && !BrokenFiles.Contains(Key(point["file"]))
            && ValidPoint(S(point["file"]), point["line"], point["column"]);
    }

    static void CallErrors(JsonNode call, string at, CallContext context)
    {
        CallSiteErrors(call, at, context);
        if (call["defaultMethod"].Truthy()) DefaultMethodErrors(call, at, context);
        if (call["macroTemplate"].Truthy()) MacroTemplateErrors(call, at, context);
        if (call["closure"].Truthy()) ClosureErrors(call, at, context);
        CallProvenanceErrors(call, at, context);
        if (call["target"].Truthy()) CallTargetErrors(call, at, context);
    }

    static void CallSiteErrors(JsonNode call, string at, CallContext c)
    {
        var file = S(call["file"]);
        if (!c.Files.Contains(Key(call["file"]))) c.Report.Add($"{at}/file", "must reference a recorded file");
        else if (!c.ValidPoint(file, call["line"], call["column"])) c.Report.Add(at, "callsite must lie inside captured source");
        if (!c.ValidPoint(file, call["endLine"], call["endColumn"], true)) c.Report.Add(at, "call end must lie inside captured source or at EOF");
        if (N(call["endLine"]) < N(call["line"]) || (N(call["endLine"]) == N(call["line"]) && N(call["endColumn"]) <= N(call["column"]))) c.Report.Add(at, "call end must follow its start");
        if (c.BrokenFiles.Contains(Key(call["file"]))) c.Report.Add(at, "calls must be omitted for files with parse errors");
    }

    static void DefaultMethodErrors(JsonNode call, string at, CallContext c)
    {
        var method = call["defaultMethod"];
        if (c.Model.Rust < 6) c.Report.Add($"{at}/defaultMethod", "requires the Rust v6+ trait default-body model");
        else if (!c.CapturedPoint(method) || !c.TraitDeclarations.Contains(PointKey(S(method!["file"]), method))) c.Report.Add($"{at}/defaultMethod", "must match a captured trait method declaration");
    }

    static void MacroTemplateErrors(JsonNode call, string at, CallContext c)
    {
        var template = call["macroTemplate"]!;
        if (c.Model.Rust < 12) c.Report.Add($"{at}/macroTemplate", "requires the Rust v12+ impl-body macro provenance model");
        if (!c.CapturedPoint(template["definition"])) c.Report.Add($"{at}/macroTemplate/definition", "must reference a valid captured macro definition point");
        var origins = new HashSet<string>(StringComparer.Ordinal);
        var j = 0;
        foreach (var expansion in template["expansions"].AsArrayOrEmpty())
        {
            var origin = StringifyList(expansion!["file"], expansion["line"], expansion["column"], expansion["implLine"], expansion["implColumn"]);
            if (!origins.Add(origin)) c.Report.Add($"{at}/macroTemplate/expansions/{j}", "must contain distinct expansion origins");
            if (!c.CapturedPoint(expansion) || !c.ValidPoint(S(expansion["file"]), expansion["implLine"], expansion["implColumn"]))
                c.Report.Add($"{at}/macroTemplate/expansions/{j}", "must reference valid captured invocation and impl points");
            j++;
        }
    }

    static void ClosureErrors(JsonNode call, string at, CallContext c)
    {
        if (c.Model.Rust < 13) c.Report.Add($"{at}/closure", "requires the Rust v13+ closure-parameter model");
        var point = call["closure"]!;
        if (!c.Files.Contains(Key(point["file"])) || Key(point["file"]) != Key(call["file"]) || c.BrokenFiles.Contains(Key(point["file"]))
            || !c.ValidPoint(S(point["file"]), point["line"], point["column"]))
            c.Report.Add($"{at}/closure", "must reference a valid closure point in the callsite file");
    }

    // Evidence about how a call was reached, each tied to the model that records it.
    static void CallProvenanceErrors(JsonNode call, string at, CallContext c)
    {
        if (call["directCaller"].Str("kind") == "macro-generated-method" && c.Model.Rust < 11) c.Report.Add($"{at}/directCaller/kind", "requires the Rust v11+ impl-body macro model");
        var reason = S(call["reason"]);
        if (reason == "java-inherited-build-scope" && c.Model.Java < 4) c.Report.Add($"{at}/reason", "requires the Java v4 inherited-context model");
        if (reason is "java-compiler-build-scope" or "java-compiler-conflict" && c.Model.Java < 6) c.Report.Add($"{at}/reason", "requires the Java v6 compiler binding model");
        var resolution = S(call["resolution"]);
        var qualified = resolution == "java-qualified-static-method";
        var compiled = resolution == "java-compiler-source-method";
        if (call["buildEvidence"].Truthy())
        {
            if (c.Model.Java < 5 || !(qualified || compiled)) c.Report.Add($"{at}/buildEvidence", "requires a Java v5+ project-source candidate");
            foreach (var point in call["buildEvidence"].AsArrayOrEmpty())
                if (!c.Metadata.ContainsKey(Key(point!["file"])) || !c.ValidPoint(S(point["file"]), point["line"], point["column"])) c.Report.Add($"{at}/buildEvidence", "must reference a captured POM source point");
        }
        if (call["qualifierAncestry"].Truthy())
        {
            if (c.Model.Java < 4 || !qualified) c.Report.Add($"{at}/qualifierAncestry", "requires a qualified call under Java v4");
            var points = new HashSet<string>(StringComparer.Ordinal);
            foreach (var point in call["qualifierAncestry"].AsArrayOrEmpty())
            {
                var key = Js.Stringify(point);
                if (points.Contains(key) || !c.CapturedPoint(point)) c.Report.Add($"{at}/qualifierAncestry", "must contain distinct valid captured ancestor points");
                points.Add(key);
            }
        }
        if (call["via"].Truthy() && (!c.ForwardingModel || resolution != "imported-function")) c.Report.Add($"{at}/via", "requires an imported call under the JS/TS v5 forwarding model");
    }

    static void CallTargetErrors(JsonNode call, string at, CallContext c)
    {
        var target = call["target"]!;
        var targetFile = S(target["file"]) ?? S(call["file"]);
        var callFile = Key(call["file"]);
        var members = c.ProgramMembers?.GetValueOrDefault(callFile);
        if (c.ProgramMembers is not null && (members?.Contains(targetFile ?? "") != true
            || call["via"].AsArrayOrEmpty().Any(point => members?.Contains(Key(point!["file"])) != true)))
            c.Report.Add($"{at}/target", "target and forwarding sources must be members of the caller Program");
        var resolution = S(call["resolution"]);
        var traitCandidate = resolution == "rust-trait-method-candidate";
        if (resolution is not null && ResolutionModels.TryGetValue(resolution, out var required)
            && (required.language == "cpp" ? Math.Max(c.Model.C, c.Model.Cpp) : c.Model.Of(required.language)) < required.version)
            c.Report.Add($"{at}/resolution", required.message);
        if (resolution == "imported-function") ImportedTargetErrors(call, at, targetFile, c);
        if (resolution == "commonjs-function") CommonJsTargetErrors(call, at, targetFile, c);
        if (traitCandidate && !c.TraitDeclarations.Contains(PointKey(targetFile, target))) c.Report.Add($"{at}/target", "must match a captured trait method declaration");
        if (!c.ValidPoint(targetFile, target["line"], target["column"])) c.Report.Add($"{at}/target", "target must lie inside captured source");
        // A trait candidate points at a declaration, which need not be a measured function.
        if (traitCandidate) return;
        var point = StringifyList(targetFile, target["name"], target["line"], target["column"]);
        var abstractMethod = (c.Model.Java >= 6 && resolution == "java-compiler-source-method" || resolution == "csharp-bodyless-method") && c.MethodDeclarationPoints.Contains(point);
        if (c.Model.Any && !c.FunctionPoints.Contains(point) && !abstractMethod) c.Report.Add($"{at}/target", "must match a captured definition start");
        if (!c.FunctionStarts.Contains(StringifyList(targetFile, target["name"], target["line"])) && !abstractMethod) c.Report.Add($"{at}/target", "target must reference a recorded function in its target file");
    }

    static void CommonJsTargetErrors(JsonNode call, string at, string? targetFile, CallContext c)
    {
        if (!c.CommonJsModel) c.Report.Add($"{at}/resolution", "requires the JS/TS v6 CommonJS call model");
        if (call["target"]!["file"] is null || c.RequireImports.GetValueOrDefault(Key(call["file"]))?.Contains(targetFile ?? "") != true)
            c.Report.Add($"{at}/target/file", "must follow a recorded CommonJS require to its captured target file");
        if (!c.FunctionPoints.Contains(StringifyList(targetFile, call["target"]!["name"], call["target"]!["line"], call["target"]!["column"]))) c.Report.Add($"{at}/target", "must match a captured CommonJS definition start");
        if (c.BrokenFiles.Contains(targetFile ?? "")) c.Report.Add($"{at}/target", "target file must have no parse errors");
    }

    // An imported target must be reachable from the call's file: directly, through one Python v2 re-export, or along the
    // recorded JS/TS v5 forwarding path.
    static void ImportedTargetErrors(JsonNode call, string at, string? targetFile, CallContext c)
    {
        var callFile = Key(call["file"]);
        var direct = c.StaticImports.GetValueOrDefault(callFile)?.Contains(targetFile ?? "") == true;
        var forwarded = c.Model.Py >= 2 && (c.StaticImports.GetValueOrDefault(callFile) ?? [])
            .Any(via => !c.BrokenFiles.Contains(via) && c.StaticImports.GetValueOrDefault(via)?.Contains(targetFile ?? "") == true);
        if (call["via"].Truthy() && c.ForwardingModel)
        {
            forwarded = FollowsForwardingPath(call, targetFile, c);
            if (!forwarded) c.Report.Add($"{at}/via", "must follow an acyclic recorded value import/export path at captured source points");
        }
        if (targetFile == S(call["file"]) || (!direct && !forwarded)) c.Report.Add($"{at}/target/file", "must follow a recorded static import or supported reexport to another captured file");
        if (c.BrokenFiles.Contains(targetFile ?? "")) c.Report.Add($"{at}/target", "target file must have no parse errors");
    }

    static bool FollowsForwardingPath(JsonNode call, string? targetFile, CallContext c)
    {
        var via = call["via"]!.AsArray();
        List<string> route = [Key(call["file"]), .. via.Select(point => Key(point!["file"])), targetFile ?? "\0undefined"];
        if (route.Distinct().Count() != route.Count || c.StaticImports.GetValueOrDefault(route[0])?.Contains(route[1]) != true) return false;
        return via.Select((point, index) => (point, index)).All(p => c.CapturedPoint(p.point)
            && c.ValueImportLines!.Contains(StringifyList(p.point!["file"], p.point["line"], route[p.index + 2])));
    }

    static void ModuleGraphErrors(JsonObject data, Report report)
    {
        var ids = report.Unique(data["modules"], "id", "/modules");
        var pairs = new HashSet<string>(StringComparer.Ordinal);
        var fanIn = new Dictionary<string, int>(StringComparer.Ordinal);
        var fanOut = new Dictionary<string, int>(StringComparer.Ordinal);
        var i = 0;
        foreach (var edge in data["edges"].AsArrayOrEmpty())
        {
            foreach (var key in new[] { "from", "to" }) if (!ids.Contains(Key(edge![key]))) report.Add($"/edges/{i}/{key}", "must reference an existing module");
            if (Key(edge!["from"]) == Key(edge["to"])) report.Add($"/edges/{i}", "must connect two distinct modules");
            if (!pairs.Add(StringifyList(edge["from"], edge["to"]))) report.Add($"/edges/{i}", "must be aggregated into one edge per module pair");
            fanIn[Key(edge["to"])] = fanIn.GetValueOrDefault(Key(edge["to"])) + 1;
            fanOut[Key(edge["from"])] = fanOut.GetValueOrDefault(Key(edge["from"])) + 1;
            i++;
        }
        i = 0;
        foreach (var module in data["modules"].AsArrayOrEmpty())
        {
            if (N(module!["fanIn"]) != fanIn.GetValueOrDefault(Key(module["id"]))) report.Add($"/modules/{i}/fanIn", "must match graph edge counts");
            if (N(module["fanOut"]) != fanOut.GetValueOrDefault(Key(module["id"]))) report.Add($"/modules/{i}/fanOut", "must match graph edge counts");
            i++;
        }
        if (data["fileModules"] is not JsonObject fileModules) return;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (file, id) in fileModules.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!ids.Contains(Key(id))) report.Add("/fileModules", "must reference an existing module", new JsonObject { ["file"] = file, ["id"] = id?.DeepClone() });
            counts[Key(id)] = counts.GetValueOrDefault(Key(id)) + 1;
        }
        i = 0;
        foreach (var m in data["modules"].AsArrayOrEmpty())
        {
            if (counts.GetValueOrDefault(Key(m!["id"])) != N(m["files"])) report.Add($"/modules/{i}/files", "must match fileModules ownership count");
            if (m["entry"].AsArrayOrEmpty().Any(file => Key(fileModules[Js.String(file)]) != Key(m["id"]))) report.Add($"/modules/{i}/entry", "must belong to this module");
            i++;
        }
        i = 0;
        foreach (var e in data["edges"].AsArrayOrEmpty())
        {
            var j = 0;
            foreach (var v in e!["evidence"].AsArrayOrEmpty())
            {
                if (Key(fileModules[Js.String(v!["file"])]) != Key(e["from"]) || Key(fileModules[Js.String(v["to"])]) != Key(e["to"]))
                    report.Add($"/edges/{i}/evidence/{j}", "must agree with fileModules ownership");
                j++;
            }
            i++;
        }
    }
}
