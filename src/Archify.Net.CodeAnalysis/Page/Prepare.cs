using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// bin/prepare.mjs over bin/serve.mjs (parseArgs, createAnalysisSession, runSessionAnalysis) and overlay/page.mjs analyzeRepository:
// one analysis written as <out>/analysis, the run before kept in <out>/analysis.previous. Everything runs in this process; facts
// come from --facts. Pull requests (PORT-019) and pinned commits (PORT-039) are refused.
public static partial class Prepare
{
    public const string Usage = "Usage: archify code-analysis prepare <repo-root> [--facts raw-facts.json] --out <dir> [--ir <architecture.json>] [--locale en|zh-CN] [--pr <GitHub-URL-or-number> [--repository OWNER/REPO] | --base <commit> --head <commit>] [--scope path] [--language csharp|ts|py|java|go|rust|c|cpp] [--config file] [--map file] [--baseline file] [--quality standard|showcase]\nPrepare an offline analysis view (optionally with an authored diagram) with captured tasks, and exit. Output: <dir>/analysis/repo.analysis.html. No local server is left running.";

    const string ServeUsage = """
        Usage:
          archify code-analysis serve <repo-root> [--facts raw-facts.json] --out <dir> [--ir <architecture.json>] [--locale en|zh-CN]
                                      [--pr <GitHub-URL-or-number> [--repository OWNER/REPO] | --base <commit> --head <commit>] [--scope path] [--language csharp|ts|py|java|go|rust|c|cpp] [--map overlay-map.json] [--config file.json]
                                      [--baseline baseline.json] [--quality standard|showcase]

        Without --ir, opens a standalone workbench with Atlas and analyzes on page load.
        With --ir, delivers the authored diagram and waits for a Code Analysis click.
        Re-analyze runs again after source changes; --locale overrides the IR locale.
        The page can request an AI optimization task for selected findings (POST /task),
        checked against the current working tree.
        Output: with --ir, <dir>/architecture.html (Archify's artifact, untouched); always
        <dir>/analysis/{raw-facts,module-graph,findings,review,overview}.json + repo.analysis.html;
        the run before is kept in <dir>/analysis.previous and compared with.
        """;

    static readonly string[] Options = ["--facts", "--ir", "--out", "--language", "--config", "--map", "--quality", "--baseline", "--locale", "--pr", "--repository", "--scope", "--base", "--head"];

    [GeneratedRegex(@"^\[[^\]]+\]\s*")] private static partial Regex CodePrefix();

    // Runs `archify <args>` in this process: its exit code and what it printed.
    public delegate (int Exit, string Stdout, string Stderr) RunArchify(string[] args);

    static (string Repo, Dictionary<string, string> Options) ParseArgs(string[] argv)
    {
        var usage = ServeUsage.ReplaceLineEndings("\n");
        if (argv.Length == 0 || argv[0].Length == 0 || argv[0].StartsWith('-')) throw new ArgumentException(usage);
        var options = new Dictionary<string, string>();
        for (var i = 1; i < argv.Length; i += 2)
        {
            var key = argv[i];
            if (!Options.Contains(key) || i + 1 >= argv.Length || argv[i + 1].Length == 0 || argv[i + 1].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Invalid option: {key}\n{usage}");
            if (key is "--base" or "--head" && options.ContainsKey(key)) throw new ArgumentException("Pass each pinned commit option once.");
            options[key] = argv[i + 1];
        }
        bool Has(string key) => options.ContainsKey(key);
        if (!Has("--out")) throw new ArgumentException($"serve requires --out\n{usage}");
        if (Has("--map") && !Has("--ir")) throw new ArgumentException("--map requires --ir: mapping belongs to an authored architecture diagram.");
        if (Has("--locale") && options["--locale"] is not ("en" or "zh-CN")) throw new ArgumentException("--locale must be en or zh-CN.");
        if (Has("--base") != Has("--head")) throw new ArgumentException("--base and --head must be provided together.");
        if (Has("--base") && Has("--pr")) throw new ArgumentException("Choose either --pr or --base with --head.");
        if (!Has("--pr") && Has("--repository")) throw new ArgumentException("--repository requires --pr.");
        if (!Has("--pr") && !Has("--base") && Has("--scope")) throw new ArgumentException("--scope requires --pr or --base with --head.");
        if (Has("--pr")) throw Ca.Fail("cli/not-ported", "--pr is not available in Archify.Net (PORT-019).", null, null, "check out the pull request and run prepare on the working tree");
        if (Has("--base")) throw Ca.Fail("cli/not-ported", "--base and --head are not available in Archify.Net (PORT-039).", null, null, "check out the commit and run prepare on the working tree");
        return (argv[0], options);
    }

    public static JsonObject Run(string[] argv, Check.Host host, RunArchify archify)
    {
        var (repo, options) = ParseArgs(argv);
        string? Opt(string key) => options.GetValueOrDefault(key);
        string? Resolved(string key) => Opt(key) is { } value ? Check.Resolve(host.Cwd, value) : null;
        string root = Check.Resolve(host.Cwd, repo), @out = Resolved("--out")!;
        var ir = Resolved("--ir");
        byte[]? irBytes = null;
        JsonObject? doc = null;
        string? authored = null;
        if (ir is not null)
        {
            if (!Path.Exists(ir)) throw new FileNotFoundException($"ENOENT: no such file or directory, open '{ir}'");
            irBytes = File.ReadAllBytes(ir);
            // ponytail: IR that is JSON but no object has no meta to read here; deliver refuses it.
            doc = DiagramLoader.ParseNode(new UTF8Encoding(false).GetString(irBytes)) as JsonObject ?? [];
            authored = doc["meta"].Str("locale");
        }
        var locale = Translator.Locale(Opt("--locale") ?? authored);
        if (doc is not null)
        {
            if (doc["meta"] is not JsonObject) doc["meta"] = new JsonObject();
            doc["meta"]!["locale"] = locale;
        }
        return Output.WithAnalysisOutput(@out, lockPath =>
        {
            var quality = Opt("--quality") ?? (doc?["meta"].Str("quality_profile") is { Length: > 0 } profile ? profile : "standard");
            var delivered = ir is null ? null : Deliver(root, ir, irBytes!, doc!, Opt("--locale") is not null, quality, @out, host.Cwd, archify);
            var baseline = Resolved("--baseline") ?? Path.Join(@out, "baseline.json");
            var resume = new JsonObject
            {
                ["command"] = TaskCommand.Start(root, ir, @out, locale, Opt("--language"), Resolved("--config"), Resolved("--map"), baseline, quality, host.Windows),
                ["shell"] = host.Windows ? "cmd.exe" : "POSIX sh",
            };
            string analysisDir = Path.Join(@out, "analysis"), previousDir = Path.Join(@out, "analysis.previous"), next = Path.Join(lockPath, "next");
            bool current = Output.OutputEntry(analysisDir, directory: true), previous = Output.OutputEntry(previousDir, directory: true);
            Directory.CreateDirectory(next);
            JsonObject overview;
            try
            {
                overview = Analyze(root, doc, delivered, next, locale, Opt("--language"), Resolved("--config"), Resolved("--map"), Opt("--facts"),
                    File.Exists(baseline) ? baseline : null, current ? analysisDir : previousDir, resume, host.Cwd);
            }
            // Upstream's worker process reports any other failure under this code.
            catch (Exception error) when (error is not CodeAnalysisException) { throw Ca.Fail("internal/unclassified", error.Message); }
            var moves = new List<(string from, string to)>();
            if (current)
            {
                if (previous) moves.Add((previousDir, Path.Join(lockPath, "previous")));
                moves.Add((analysisDir, previousDir));
            }
            moves.Add((next, analysisDir));
            Output.PublishAnalysisMoves(moves, lockPath);
            return Ca.Receipt("ok", new JsonObject
            {
                ["command"] = "prepare",
                ["summary"] = new JsonObject { ["counts"] = overview["counts"]!.DeepClone(), ["coverage"] = overview["coverage"]!.DeepClone(), ["leads"] = overview["investigation"]!["leads"]!.DeepClone() },
                ["diagram"] = delivered, ["html"] = Path.Join(analysisDir, "repo.analysis.html"), ["resume"] = resume.DeepClone(),
            });
        }, host.Warn);
    }

    // Delivers exactly the bytes read for this run, without touching the authored IR.
    static string Deliver(string root, string ir, byte[] bytes, JsonObject doc, bool relocated, string quality, string @out, string cwd, RunArchify archify)
    {
        var delivered = Path.Join(@out, "architecture.html");
        string? top = null;
        if (doc["meta"]!["repository"].Truthy())
        {
            var git = new GitRunner().Run(root, ["rev-parse", "--show-toplevel"], 1024 * 1024);
            if (git.Error is not null || git.Status != 0) throw new IOException(git.Error ?? $"Command failed: git -C {root} rev-parse --show-toplevel");
            top = Js.Trim(git.Text);
        }
        var input = Path.Join(@out, $".analysis-input-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}.json");
        File.WriteAllBytes(input, relocated ? new UTF8Encoding(false).GetBytes(Js.Stringify(doc)) : bytes);
        try
        {
            var (exit, stdout, stderr) = archify(["deliver", "architecture", input, delivered, "--quality", quality, .. top is null ? [] : new[] { "--repo-root", top }, "--json"]);
            if (exit == 0) return delivered;
            // Show Archify's receipt: the IR needs repair before it can be delivered.
            JsonNode? receipt = null;
            try { receipt = DiagramLoader.ParseNode(stdout); } catch (System.Text.Json.JsonException) { }
            var lines = receipt.Arr("diagnostics") is { Count: > 0 } diagnostics
                ? diagnostics.Select(d => $"  - [{Js.String(d!["code"])}] {CodePrefix().Replace(Js.String(d["message"]), "")}").ToList()
                : [$"  {(receipt.Str("error") is { Length: > 0 } error ? error : stderr).Replace("\n", "\n  ")}"];
            throw new InvalidOperationException(string.Join("\n", [
                $"Archify did not deliver {Path.GetFileName(ir)} ({receipt.Str("stage") ?? "deliver"} failed, quality \"{quality}\"). The diagram must pass before it can be served:",
                .. lines.Take(12),
                .. lines.Count > 12 ? new[] { $"  … {lines.Count - 12} more" } : [],
                "Repair the IR, then check with:",
                $"  archify validate architecture {Path.GetRelativePath(cwd, ir)} --quality {quality}{(top is null ? "" : $" --repo-root {top}")} --json",
            ]));
        }
        finally { File.Delete(input); }
    }

    // analyzeRepository: each stage written to `dir`; returns the overview.
    static JsonObject Analyze(string root, JsonObject? ir, string? delivered, string dir, string locale, string? language, string? configFile, string? mapFile, string? factsFile,
        string? baseline, string previousDir, JsonObject resume, string cwd)
    {
        void Write(string name, JsonNode document) => File.WriteAllText(Path.Join(dir, name), Ca.StableJson(document));
        var (facts, config, otherLanguages) = Check.ExtractFacts(root, language, configFile, factsFile, cwd, "prepare");
        Write("raw-facts.json", facts);
        var graph = ModuleGraph.BuildGraph(facts, config);
        Write("module-graph.json", graph);
        var findings = Evaluate.EvaluateGraph(graph, config, facts, ModuleGraph.ValidateFacts, root);
        Write("findings.json", findings);
        var prior = Review.LoadPrevious(Path.Join(previousDir, "findings.json")) as JsonObject;
        var review = Review.ReviewAnalysis(findings, facts, Review.LoadBaseline(baseline), prior);
        var history = Verification.Retain(dir, previousDir, prior, findings, root);
        var map = mapFile is null ? null : Config.ReadJsonInput(mapFile, "analysis --map");
        var run = new JsonObject
        {
            ["locale"] = locale, ["openAnalysis"] = true, ["resume"] = resume.DeepClone(),
            ["suppressed"] = config["ignore"].Truthy() ? config["ignore"]!.DeepClone() : new JsonArray(),
            ["exclude"] = config["exclude"].Truthy() ? config["exclude"]!.DeepClone() : new JsonArray(),
            ["otherLanguages"] = otherLanguages.DeepClone(), ["boundaries"] = config["boundaries"].Truthy() ? config["boundaries"]!.DeepClone() : null,
        };
        Write("view-context.json", new JsonObject
        {
            ["schema_version"] = 1, ["mode"] = ir is null ? "standalone" : "diagram", ["ir"] = ir?.DeepClone(), ["map"] = map?.DeepClone(),
            ["inputs"] = new JsonObject { ["graphSha256"] = Ca.DocumentDigest(graph), ["findingsSha256"] = review["findingsSha256"]!.DeepClone() }, ["run"] = run.DeepClone(),
        });
        var analysis = findings["analysis"];
        run["rules"] = findings["rules"]!.DeepClone();
        run["duplicates"] = (analysis?["duplicates"]).Truthy() ? analysis!["duplicates"]!.DeepClone() : null;
        run["external"] = (analysis?["external"]).Truthy() ? analysis!["external"]!.DeepClone() : new JsonArray();
        run["review"] = review.DeepClone();
        run["verification"] = Verification.Contexts(Verification.SameRepository(dir, previousDir) ? prior : null, findings, () => facts, history);
        var (html, overview) = Overlay.Build(ir, delivered is null ? null : Config.ReadUtf8(delivered), graph, facts, findings, map as JsonObject, root, run);
        Write("review.json", review);
        Write("overview.json", overview);
        File.WriteAllText(Path.Join(dir, "repo.analysis.html"), html);
        return overview;
    }
}
