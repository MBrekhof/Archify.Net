using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// bin/task.mjs: AI tasks from a finished analysis, their evidence check, and the orientation for a question.
// Not ported: --base-root with --config (PORT-047) and --context (C/C++ facts).
public static class TaskRun
{
    public static readonly string Usage = """
        Usage:
          archify code-analysis task <analysis-dir> --finding <id> [--finding <id> …]
                                     [--root <repo-root>] [--command <cmd> …]
                                     [--format md|json] [--out <file>] [--require-valid]
          archify code-analysis task [<analysis-dir>] --question <text> --entry <file>
                                     --root <repo-root> [--function <name>] [--format md|json] [--out file]
          archify code-analysis task --verify <task.json> --root <repo-root>
                                     [--format md|json] [--out <file>] [--require-valid]

        <analysis-dir> is a directory with findings.json and raw-facts.json of one run
        (the analysis/ folder written by prepare, or --out of check). The task contains
        the findings, their code locations and captured excerpts, what to keep, when it
        is done, and what is still to confirm. With --root the cited code is compared
        with the current working tree (valid, changed, missing, unverifiable);
        without it the task is marked as captured, not checked.
        Imported findings carry their original tool/rule, report provenance and any
        supplemental source captured in findings.json. Checking current source bytes
        does not establish that an imported report was generated from those bytes;
        unverified report binding also fails --require-valid. Regenerate reports with
        their original tools/settings before importing and comparing updated results.
        --command adds a verification command you know is right for the project
        (repeatable); none is guessed. --require-valid exits 1 unless the evidence is valid.
        Question mode prepares source orientation for an agent, not a completed analysis:
        the calls in a C# file or function, who calls it, its dependencies, and whether
        the captured facts still match the source. It needs no finding. Run check --out or
        prepare first and pass that directory; without it, or when the entry changed or
        does not parse, the orientation is incomplete and the exit code is 1. Then follow
        references/function-analysis.md. --function takes a name or a qualname from
        raw-facts.json, such as "Store.Save(Order)". C# works here, and so does any language
        that only a facts file declares; facts of ts, py, java, kotlin, go, rust, c and cpp do
        not, and neither does upstream's --base-root, which compares two checkouts.
        Callers are bounded source references, not complete runtime impact: calls through an
        interface are listed for the interface's file.
        Output: Markdown by default, the JSON task with --format json; to --out or stdout.
        --json prints a machine-readable receipt instead of the task (use with --out).
        Exit codes: 0 prepared/written, 1 incomplete question orientation or invalid evidence
        with --require-valid, 2 usage or input error.
        """.ReplaceLineEndings("\n");

    static readonly string[] Value = ["--finding", "--root", "--command", "--format", "--out", "--verify", "--question", "--entry", "--function"];

    public sealed record Result(int ExitCode, string? Body, JsonObject Receipt);

    sealed class Arguments
    {
        public string? Dir;
        public bool RequireValid;
        public readonly List<string> Findings = [], Commands = [];
        public readonly Dictionary<string, string> Options = new() { ["--format"] = "md" };
        public string? this[string key] => Options.GetValueOrDefault(key) is { Length: > 0 } value ? value : null;
    }

    static Arguments Parse(string[] argv)
    {
        static CodeAnalysisException Bad(string message) => Ca.Fail("cli/usage", $"{message}\n{Usage}", null, null, "see the usage above");
        var a = new Arguments();
        for (var i = 0; i < argv.Length; i++)
        {
            var key = argv[i];
            if (!key.StartsWith("--", StringComparison.Ordinal))
            {
                if (a.Dir is not null) throw Bad($"Unexpected argument: {key}");
                a.Dir = key;
                continue;
            }
            if (key is "--require-valid" or "--json") { a.RequireValid |= key == "--require-valid"; continue; }
            if (key is "--base-root" or "--config") throw Ca.Fail("cli/not-ported", $"{key} is not available in Archify.Net (PORT-047).", null, null, "run the question on each checkout and compare them with git diff");
            if (!Value.Contains(key) || i + 1 >= argv.Length || argv[i + 1].StartsWith("--", StringComparison.Ordinal)) throw Bad($"Invalid option: {key}");
            var value = argv[++i];
            if (key == "--finding") a.Findings.Add(value);
            else if (key == "--command") a.Commands.Add(value);
            else a.Options[key] = value;
        }
        if (a.Options["--format"] is not ("md" or "json")) throw Bad($"--format must be md or json (got {a.Options["--format"]}).");
        if (a.Options.ContainsKey("--question"))
        {
            if (a["--root"] is null || a["--entry"] is null) throw Bad("--question needs --root and --entry.");
            if (a["--verify"] is not null || a.Findings.Count > 0 || a.Commands.Count > 0 || a.RequireValid) throw Bad("Question mode is separate from finding/verify/command/require-valid options.");
        }
        else if (a["--entry"] is not null || a["--function"] is not null) throw Bad("--entry, --function and --context require --question.");
        else if (a["--verify"] is not null)
        {
            if (a.Dir is not null || a.Findings.Count > 0) throw Bad("--verify takes a task file, not an analysis directory or --finding.");
            if (a["--root"] is null) throw Bad("--verify needs --root <repo-root> to compare with.");
        }
        else
        {
            if (a.Dir is null) throw Bad("task requires an <analysis-dir> (or --verify <task.json>).");
            if (a.Findings.Count == 0) throw Bad("task requires at least one --finding <id>.");
        }
        if (a.RequireValid && a["--root"] is null) throw Bad("--require-valid needs --root to check against.");
        return a;
    }

    static JsonNode? ReadJson(string file, string what)
    {
        try { return DiagramLoader.ParseNode(Config.ReadUtf8(file)); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            throw Ca.Fail("task/input-invalid", $"{what} could not be read: {file}", new JsonObject { ["file"] = file }, new JsonObject { ["reason"] = error.Message }, "pass the analysis output directory of a completed run");
        }
    }

    public static Result Run(string[] argv, string cwd, DateTime now)
    {
        var a = Parse(argv);
        string Resolve(string path) => Path.GetFullPath(path, cwd);
        var root = a["--root"] is { } given ? Path.TrimEndingDirectorySeparator(Resolve(given)) : null;
        if (root is not null && !Directory.Exists(root)) throw Ca.Fail("cli/root-invalid", $"Not a directory: {a["--root"]}", new JsonObject { ["option"] = "--root" }, null, "pass the directory that was analyzed");
        var @out = a["--out"] is { } target ? Resolve(target) : null;
        var json = a.Options["--format"] == "json";
        if (a.Options.TryGetValue("--question", out var question)) return RunQuestion(a, question, root!, @out, json, Resolve);

        JsonObject task;
        if (a["--verify"] is { } exported)
        {
            var file = Resolve(exported);
            if (!File.Exists(file) && !Directory.Exists(file)) throw Ca.Fail("cli/input-invalid", $"Not a file: {exported}", new JsonObject { ["option"] = "--verify" }, null, "pass an exported task JSON");
            var document = ReadJson(file, "task");
            var errors = Schemas.Errors("ai-task", document);
            if (errors.Count > 0) throw Ca.Fail("task/invalid", $"The task {file} does not match ai-task.schema.json.", new JsonObject { ["file"] = file }, new JsonObject { ["errors"] = Schemas.First20(errors) }, "regenerate the task from the analysis");
            task = document!.AsObject();
        }
        else
        {
            var analysis = Resolve(a.Dir!);
            JsonObject Need(string name)
            {
                var file = Path.Join(analysis, name);
                if (!File.Exists(file) && !Directory.Exists(file)) throw Ca.Fail("task/analysis-incomplete", $"{name} is missing in {a.Dir}.", new JsonObject { ["dir"] = a.Dir }, new JsonObject { ["missing"] = name },
                    "pass the analysis/ directory of a completed run", "run `archify code-analysis check <repo> --out <dir>` first");
                return ReadJson(file, name) as JsonObject ?? [];
            }
            var findings = Need("findings.json");
            var facts = Need("raw-facts.json");
            var reviewFile = Path.Join(analysis, "review.json");
            var review = File.Exists(reviewFile) ? Review.SavedReviewFor(ReadJson(reviewFile, "review.json"), findings) : null;
            task = AiTask.Create(findings, facts, a.Findings, a.Commands, review);
        }
        if (root is not null) task = Evidence.Verify(task, SourceText.RealPath(root) ?? root, now);

        var body = json ? Ca.StableJson(task) : AiTask.RenderMarkdown(task);
        Write(@out, body);
        var status = task["evidence"].Str("status");
        var exitCode = a.RequireValid && status != "valid" ? 1 : 0;
        var receipt = new JsonObject
        {
            ["command"] = "task", ["action"] = a["--verify"] is null ? "create" : "verify", ["taskId"] = task["taskId"]!.DeepClone(),
            ["findings"] = new JsonArray([.. task["findings"]!.AsArray().Select(f => f!["id"]!.DeepClone())]), ["evidence"] = status, ["locations"] = task["locations"]!.AsArray().Count,
        };
        if (task["source"]!["external"] is JsonArray external)
            receipt["external"] = new JsonArray([.. external.Select(s => (JsonNode?)new JsonObject { ["id"] = s!["id"]?.DeepClone(), ["tool"] = s["tool"]?.DeepClone(), ["binding"] = s["binding"]?.DeepClone() })]);
        receipt["out"] = @out;
        receipt["format"] = a.Options["--format"];
        return new(exitCode, @out is null ? body : null, Ca.Receipt(exitCode == 0 ? "ok" : "failed", receipt));
    }

    static Result RunQuestion(Arguments a, string question, string root, string? @out, bool json, Func<string, string> resolve)
    {
        var file = a.Dir is null ? null : Path.Join(resolve(a.Dir), "raw-facts.json");
        var facts = file is not null && File.Exists(file) ? ReadJson(file, "raw-facts.json") : null;
        // The facts write forward slashes; a Windows shell completes with backslashes.
        var entry = a["--entry"]!.Replace('\\', '/');
        if (entry.StartsWith("./", StringComparison.Ordinal)) entry = entry[2..];
        var brief = Question.Build(question, entry, a["--function"], root, facts, file);
        var body = json ? Ca.StableJson(brief) : Question.RenderMarkdown(brief);
        if (@out is not null)
        {
            static string Real(string path) => SourceText.RealPath(path) ?? path;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (new[] { Path.GetFullPath(entry, root), file }.Any(path => path is not null && Real(path).Equals(Real(@out), comparison)))
                throw Ca.Fail("task/output-conflict", "Question output must not replace its entry or raw facts.");
            Write(@out, body);
        }
        var evidence = brief["entry"].Str("factsStatus");
        var parseErrors = brief["entry"]!["parseErrors"]!.AsArray().Count;
        var exitCode = evidence == "valid" && parseErrors == 0 ? 0 : 1;
        var calls = brief["calls"]!;
        return new(exitCode, @out is null ? body : null, Ca.Receipt(exitCode == 0 ? "ok" : "incomplete", new JsonObject
        {
            ["command"] = "task", ["action"] = "question", ["stage"] = brief["stage"]!.DeepClone(), ["evidence"] = evidence, ["parseErrors"] = parseErrors,
            ["calls"] = new JsonObject
            {
                ["coverage"] = calls["coverage"]!.DeepClone(), ["reason"] = calls["reason"]?.DeepClone(), ["model"] = calls["provenance"]!["callModel"]?.DeepClone(),
                ["total"] = calls["total"]?.DeepClone(), ["included"] = calls["included"]!.DeepClone(), ["omitted"] = calls["omitted"]?.DeepClone(),
            },
            ["out"] = @out, ["workflow"] = brief["workflow"]!.DeepClone(),
        }));
    }

    static void Write(string? file, string body)
    {
        if (file is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, body, new UTF8Encoding(false));
    }
}

// bin/verify-change.mjs: is a finding from an earlier task still there in the current analysis? Without pull requests (PORT-019).
public static class VerifyChange
{
    public const string Usage = "Usage: archify code-analysis verify-change <analysis-dir> --task <task.json> [--checks <checks.json> | --checks-template] [--unverified-baseline <findings.json>]";

    const string OriginalTask = "export the task again from the matching earlier analysis";
    const string ChecksTemplate = "generate a new checks template for the same task and analysis pair";
    public const string Reanalyze = "run analysis again in the same output directory and keep both captures";

    static readonly Dictionary<string, (string Input, string Message, string Fix)> Failures = new()
    {
        ["no-comparison"] = ("analysis", "No usable before and after analysis captures were found.", Reanalyze),
        ["invalid-task"] = ("task", "The task does not have the expected format.", OriginalTask),
        ["wrong-task-snapshot"] = ("task", "The task does not match a retained analysis capture.", OriginalTask),
        ["wrong-task-findings"] = ("task", "The selected findings do not match the task baseline.", OriginalTask),
        ["wrong-task-id"] = ("task", "The task ID does not match the selected findings.", OriginalTask),
        ["invalid-checks"] = ("checks", "The project check results do not have the expected format.", ChecksTemplate),
        ["wrong-checks-snapshot"] = ("checks", "The project check results do not match this task and analysis pair.", ChecksTemplate),
    };

    static JsonNode? ReadInput(string file, string input)
    {
        CodeAnalysisException Fail(string code, string message) => Ca.Fail(code, message, new JsonObject { ["input"] = input }, null, input == "task" ? OriginalTask : ChecksTemplate);
        string text;
        try
        {
            if (Directory.Exists(file)) throw Fail("cli/input-invalid", "Select a JSON file.");
            if (new FileInfo(file).Length > 2 * 1024 * 1024) throw Fail("cli/input-invalid", "Select a JSON file up to 2 MiB.");
            text = Config.ReadUtf8(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw Fail("cli/input-invalid", "Could not read the selected JSON file."); }
        try { return DiagramLoader.ParseNode(text); } catch (JsonException) { throw Fail("cli/input-not-json", "The selected file is not valid JSON."); }
    }

    static JsonObject ReadFacts(string dir, string given, JsonObject findings)
    {
        CodeAnalysisException Fail(string message, JsonArray? errors = null) => Ca.Fail("verification/facts-invalid", message,
            new JsonObject { ["input"] = "analysis", ["file"] = Path.Join(given, "raw-facts.json").Replace('/', Path.DirectorySeparatorChar) }, errors is null ? null : new JsonObject { ["errors"] = Schemas.First20(errors) }, Reanalyze);
        JsonNode? facts;
        try { facts = DiagramLoader.ParseNode(Config.ReadUtf8(Path.Join(dir, "raw-facts.json"))); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { throw Fail("Could not read the current raw facts as JSON."); }
        var errors = Schemas.Errors("raw-facts", facts);
        if (errors.Count > 0) throw Fail("The current raw facts are invalid.", errors);
        Ca.AssertFactsMatch(findings, facts!.AsObject(), "verification/snapshot-mismatch");
        return facts.AsObject();
    }

    static JsonObject ReadUnverifiedBaseline(string file)
    {
        try
        {
            if (new FileInfo(file) is { Exists: true, Length: <= 64 * 1024 * 1024 } && DiagramLoader.ParseNode(Config.ReadUtf8(file)) is JsonObject doc
                && Schemas.Errors("findings", doc).Count == 0 && (doc["repository"].Str("sourceKind") ?? "working-tree") == "working-tree") return doc;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        throw Ca.Fail("cli/input-invalid", "Select a valid findings.json file up to 64 MiB.", new JsonObject { ["option"] = "--unverified-baseline" }, null, "pass a saved findings.json from the earlier analysis");
    }

    // The receipt, or the checks template.
    public static JsonObject Run(string[] argv, string cwd)
    {
        static CodeAnalysisException Bad() => Ca.Fail("cli/usage", Usage, null, null, "pass an analysis directory and --task, with either --checks or --checks-template if needed");
        var options = new Dictionary<string, string>();
        for (var i = 1; i < argv.Length; i++)
        {
            var key = argv[i];
            if (options.ContainsKey(key) || key is not ("--task" or "--checks" or "--checks-template" or "--unverified-baseline")) throw Bad();
            if (key == "--checks-template") { options[key] = ""; continue; }
            if (++i >= argv.Length || argv[i].Length == 0 || argv[i].StartsWith("--", StringComparison.Ordinal)) throw Bad();
            options[key] = argv[i];
        }
        if (!options.ContainsKey("--task") || options.ContainsKey("--checks") && options.ContainsKey("--checks-template")) throw Bad();
        string Resolve(string path) => Path.GetFullPath(path, cwd);
        var dir = Resolve(argv[0]);
        var current = Review.LoadPrevious(Path.Join(dir, "findings.json")) as JsonObject;
        var baseline = options.GetValueOrDefault("--unverified-baseline");
        if (baseline is not null && (current?["repository"].Str("sourceKind") ?? "working-tree") != "working-tree") throw Bad();
        var previousDir = Path.GetFullPath(Path.Join(dir, "..", "analysis.previous"));
        var previous = Verification.SameRepository(dir, previousDir) ? Review.LoadPrevious(Path.Join(previousDir, "findings.json")) as JsonObject : null;
        JsonObject Facts() => ReadFacts(dir, argv[0], current!);
        var contexts = current is null ? null : baseline is null ? Verification.Contexts(previous, current, Facts, Verification.ReadHistory(dir))
            : Verification.Contexts(ReadUnverifiedBaseline(Resolve(baseline)), current, Facts, []);
        if (baseline is not null)
            foreach (var capture in contexts ?? [])
            {
                capture!["comparable"] = false;
                capture["reasons"]!.AsArray().Add("legacy-owner-unverified");
                capture["newCount"] = null;
            }
        var task = ReadInput(Resolve(options["--task"]), "task");
        var (error, template, receipt) = Verification.Evaluate(contexts, task, options.TryGetValue("--checks", out var checks) ? ReadInput(Resolve(checks), "checks") : null, options.ContainsKey("--checks"));
        if (error is not null)
        {
            var (input, message, fix) = Failures[error];
            throw Ca.Fail("verification/" + error, message, new JsonObject { ["input"] = input }, null, fix);
        }
        return options.ContainsKey("--checks-template") ? template! : receipt!;
    }
}
