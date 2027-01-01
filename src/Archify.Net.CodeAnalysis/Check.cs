using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// bin/check.mjs: headless analysis for terminals and CI with the baseline, comparison, optional diagram alignment (--ir) and
// an exit code a pipeline can gate on. PORT-040: facts come from --facts (decision 1), not from a source extractor.
public static partial class Check
{
    public static readonly string Usage = """
        Usage:
          archify code-analysis check <repo-root> [--facts raw-facts.json] [--language csharp|ts|py|java|kotlin|go|rust|c|cpp] [--config file.json]
                                      [--ir architecture.json [--map overlay-map.json]]
                                      [--baseline baseline.json] [--compare findings.json] [--out dir]
                                      [--fail-on error|warning|info|never] [--new-only]
                                      [--update-baseline | --accept finding-id | --revoke finding-id]
                                      [--reason text] [--json]

        Analyzes <repo-root> headlessly and exits 1 when an open finding reaches
        --fail-on (default: warning). With --ir (and optional --map), also maps code
        modules and findings onto the architecture diagram components and reports
        unmapped modules and undeclared component-level imports without changing the gate.
        Findings accepted in --baseline do not fail the run unless their evidence changed
        since they were accepted. --new-only fails only on
        findings that are new since --compare (or since the previous run in --out);
        without a previous run to compare with, every open finding counts as new.
        --update-baseline writes every current finding to --baseline (keeping existing
        reasons; new entries get --reason) and exits 0.
        --accept accepts one current finding with a required --reason. --revoke removes
        one accepted id without re-running analysis. Both require --baseline.
        Exit codes: 0 passed, 1 gate failed, 2 analysis or usage error.
        Outputs with --out: raw-facts, module-graph, findings, review, overview (.json).
        """.ReplaceLineEndings("\n");   // a CRLF checkout must not reach the output

    public static readonly string UsageSuffix = "\n" + Usage;
    static readonly string[] ValueOptions = ["--facts", "--language", "--config", "--ir", "--map", "--baseline", "--compare", "--out", "--fail-on", "--reason", "--accept", "--revoke"];
    static readonly string[] FlagOptions = ["--new-only", "--update-baseline", "--json"];
    static readonly Dictionary<string, int> Severity = new() { ["error"] = 0, ["warning"] = 1, ["info"] = 2 };

    public sealed record Host(string Cwd, bool Windows, Action<string> Warn);

    public sealed record Result(int ExitCode, JsonObject Receipt);

    static CodeAnalysisException UsageError(string message) => Ca.Fail("cli/usage", message + UsageSuffix, null, null, "see the usage above");

    public static (string repo, Dictionary<string, string> options) ParseCheckArgs(string[] argv)
    {
        var repo = argv.Length > 0 ? argv[0] : null;
        if (repo is null || repo.StartsWith('-')) throw UsageError("check requires a <repo-root>.");
        var options = new Dictionary<string, string> { ["--fail-on"] = "warning" };
        for (var i = 1; i < argv.Length; i++)
        {
            var key = argv[i];
            if (FlagOptions.Contains(key)) { options[key] = "true"; continue; }
            if (!ValueOptions.Contains(key) || i + 1 >= argv.Length || argv[i + 1].StartsWith("--", StringComparison.Ordinal)) throw UsageError($"Invalid option: {key}");
            options[key] = argv[i + 1];
            i++;
        }
        string? Get(string key) => options.GetValueOrDefault(key);
        bool Truthy(string key) => !string.IsNullOrEmpty(Get(key));
        if (Get("--fail-on") is not ("error" or "warning" or "info" or "never")) throw UsageError($"--fail-on must be error, warning, info or never (got {Get("--fail-on")}).");
        if (Truthy("--map") && !Truthy("--ir")) throw UsageError("--map requires --ir <architecture.json>.");
        if (Truthy("--update-baseline") && !Truthy("--baseline")) throw UsageError("--update-baseline needs --baseline <file> to write.");
        if ((Truthy("--accept") || Truthy("--revoke")) && !Truthy("--baseline")) throw UsageError("--accept and --revoke require --baseline <file>.");
        if (new[] { "--update-baseline", "--accept", "--revoke" }.Count(Truthy) > 1) throw UsageError("Choose one baseline action: --update-baseline, --accept or --revoke.");
        if (Truthy("--accept") && Js.Trim(Get("--reason") ?? "").Length == 0) throw UsageError("--accept requires a non-empty --reason.");
        return (repo, options);
    }

    internal static string Resolve(string cwd, string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, cwd));

    public static Result RunCheck(string[] argv, Host host)
    {
        var (repo, options) = ParseCheckArgs(argv);
        string? Opt(string key) => options.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
        var @out = Opt("--out") is { } o ? Resolve(host.Cwd, o) : null;
        var root = Resolve(host.Cwd, repo);
        var baselineFile = Opt("--baseline") is { } b ? Resolve(host.Cwd, b) : null;
        Result WriteBaseline(JsonObject doc, string action, string id)
        {
            Review.SaveBaseline(baselineFile!, doc);
            return new(0, Ca.Receipt("ok", new JsonObject
            {
                ["command"] = "check", ["action"] = action, ["baseline"] = baselineFile, ["id"] = id, ["entries"] = doc["accepted"]!.AsArray().Count,
            }));
        }
        if (Opt("--revoke") is { } revoke) return WriteBaseline(Review.RevokeFinding(revoke, Review.LoadBaseline(baselineFile)), "revoke-finding", revoke);
        JsonObject? irDoc = null, mapDoc = null;
        if (Opt("--ir") is { } ir)
        {
            var irNode = Config.ReadJsonInput(Resolve(host.Cwd, ir), "check --ir");
            if (irNode is not JsonObject irObject || irObject.Str("diagram_type") != "architecture" || irObject["components"] is not JsonArray)
                throw Ca.Fail("cli/input-invalid", $"Not an Archify architecture IR: {ir}", new JsonObject { ["option"] = "--ir", ["file"] = ir }, null,
                    "pass an architecture JSON file with diagram_type \"architecture\" and components");
            irDoc = irObject;
            try { SchemaValidator.Validate(DiagramType.Architecture, irDoc, new DiagnosticSink(), sourceReferencesOnly: true); }
            catch (ArchifyDiagnosticException error) { throw new CodeAnalysisException(error.Message, [.. error.Diagnostics.Select(d => (JsonNode?)d.ToJson())]); }
            if (Opt("--map") is { } map)
            {
                var mapNode = Config.ReadJsonInput(Resolve(host.Cwd, map), "check --map");
                if (mapNode is not JsonObject mapObject)
                    throw Ca.Fail("cli/input-invalid", $"Overlay map must be a JSON object: {map}", new JsonObject { ["option"] = "--map", ["file"] = map }, null,
                        "pass a JSON object mapping componentId to [moduleId, ...]");
                mapDoc = mapObject;
            }
        }
        var compare = Opt("--compare") is { } c ? Resolve(host.Cwd, c) : null;
        if (compare is not null && !File.Exists(compare) && !Directory.Exists(compare))
            throw Ca.Fail("cli/input-invalid", $"Not a file: {Opt("--compare")}", new JsonObject { ["option"] = "--compare" }, null, "pass the findings.json of an earlier run");
        var explicitPrevious = compare is not null ? Review.LoadPrevious(compare, strict: true) as JsonObject : null;

        var (facts, config, otherLanguages) = ExtractFacts(root, Opt("--language"), Opt("--config"), Opt("--facts"), host.Cwd, "check");
        var graph = ModuleGraph.BuildGraph(facts, config);
        var findings = Evaluate.EvaluateGraph(graph, config, facts, ModuleGraph.ValidateFacts, root);
        if (Opt("--accept") is { } accept)
        {
            var diagnostic = findings["diagnostics"]!.AsArray().FirstOrDefault(d => d.Str("id") == accept)?.AsObject()
                ?? throw Ca.Fail("baseline/finding-unknown", "The requested finding is not in the current analysis.", new JsonObject { ["id"] = accept }, null,
                    "use an id from the current findings.json");
            var existing = File.Exists(baselineFile) || Directory.Exists(baselineFile) ? Review.LoadBaseline(baselineFile) : null;
            return WriteBaseline(Review.AcceptFinding(diagnostic, existing, Opt("--reason")), "accept-finding", diagnostic.Str("id")!);
        }
        if (Opt("--update-baseline") is not null)
        {
            if (findings["analysis"]?["external"] is JsonArray { Count: > 0 } && Js.Trim(Opt("--reason") ?? "").Length == 0)
                throw Ca.Fail("baseline/reason-required", "Accepting external diagnostics requires an explicit reason.", null, null, "provide --reason explaining the review decision");
            var existing = baselineFile is not null && (File.Exists(baselineFile) || Directory.Exists(baselineFile)) ? Review.LoadBaseline(baselineFile) : null;
            var doc = Review.BaselineFrom(findings["diagnostics"]!.AsArray(), existing,
                Opt("--reason") ?? "Accepted as existing when the baseline was written; review before relying on it.");
            Review.SaveBaseline(baselineFile!, doc);
            var accepted = doc["accepted"]!.AsArray();
            var kept = existing is not null ? accepted.Count(e => existing["accepted"]!.AsArray().Any(x => x.Str("id") == e.Str("id"))) : 0;
            return new(0, Ca.Receipt("ok", new JsonObject
            {
                ["command"] = "check", ["action"] = "update-baseline", ["baseline"] = baselineFile, ["entries"] = accepted.Count, ["kept"] = kept,
                ["added"] = accepted.Count - kept, ["dropped"] = existing is not null ? existing["accepted"]!.AsArray().Count - kept : 0,
            }));
        }
        Result Finish(string? lockPath) => FinishCheck(root, @out, options, irDoc, mapDoc, baselineFile, explicitPrevious, facts, config, otherLanguages, graph, findings, lockPath, host);
        return @out is not null ? Output.WithAnalysisOutput(@out, Finish, host.Warn) : Finish(null);
    }

    // lib/analysis.mjs extractFacts with the PORT-040 facts input (decision 1) in place of selectAdapter + adapter.extract.
    internal static (JsonObject facts, JsonObject config, JsonArray otherLanguages) ExtractFacts(string root, string? language, string? configOption, string? factsOption, string cwd, string command)
    {
        if (!Directory.Exists(root)) throw Ca.Fail("cli/root-invalid", $"Not a directory: {root}", new JsonObject { ["root"] = root }, null, "pass an existing directory");
        var config = Config.Load(configOption, cwd);
        // Without --facts the C# adapter reads the tree (PORT-043); upstream's seven adapters are not ported.
        var node = factsOption is not null ? Config.ReadJsonInput(Resolve(cwd, factsOption), $"{command} --facts") : language is null or "csharp" ? CSharpAdapter.Extract(root, config) : null;
        if (node is null && factsOption is null) throw Ca.Fail("extract/adapter-unavailable",
            $"Archify.Net extracts facts from C# sources only, and {(language is null or "csharp" ? "found none here" : $"not from {language}")}; pass --facts <raw-facts.json> written by a language tool.",
            new JsonObject { ["root"] = root }, null, "pass --facts <raw-facts.json>");
        if (node is JsonObject withRepository && withRepository["repository"] is JsonObject repository) repository["snapshotId"] = Ca.FactsSnapshotId(withRepository);
        var errors = Schemas.Errors("raw-facts", node);
        if (errors.Count > 0) throw factsOption is null
            ? Ca.Fail("extract/facts-invalid", "The C# adapter produced facts that violate raw-facts.schema.json.", null,
                new JsonObject { ["errors"] = Schemas.First20(errors) }, "this is an analyzer bug; report it with the evidence")
            : Ca.Fail("input/facts-invalid", "The --facts file violates raw-facts.schema.json.", null,
                new JsonObject { ["errors"] = Schemas.First20(errors) }, "regenerate the raw facts with the tool that wrote them");
        var facts = node!.AsObject();
        var factsLanguage = facts["repository"].Str("language")!;
        if (language is not null && language != factsLanguage)
        {
            var message = $"--language must match the language of the --facts file (got {language}, facts are {factsLanguage}).";
            throw command == "check" ? UsageError(message) : Ca.Fail("cli/usage", message, null, null, "drop --language or pass the matching facts");
        }
        return (facts, config, SourceInventory.OtherLanguageFiles(root, config, factsLanguage));
    }

    static Result FinishCheck(string root, string? @out, Dictionary<string, string> options, JsonObject? irDoc, JsonObject? mapDoc, string? baselineFile,
        JsonObject? explicitPrevious, JsonObject facts, JsonObject config, JsonArray otherLanguages, JsonObject graph, JsonObject findings, string? lockPath, Host host)
    {
        string? Opt(string key) => options.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
        var previous = explicitPrevious;
        if (previous is null && @out is not null)
        {
            var file = Path.Join(@out, "findings.json");
            if (Output.OutputEntry(file)) previous = Review.LoadPrevious(file) as JsonObject;
        }
        var newOnly = Opt("--new-only") is not null;
        if (previous is not null && newOnly && Review.RepositoryScopeChanged(previous["repository"], findings["repository"]))
            throw Ca.Fail("check/comparison-source-mismatch", "The previous findings refer to a different analyzed repository or subtree.", null, null,
                "compare findings from the same repository and analysis root");
        var review = Review.ReviewAnalysis(findings, facts, Review.LoadBaseline(baselineFile), previous);
        var diagnostics = findings["diagnostics"]!.AsArray();
        var comparison = review["comparison"] as JsonObject;
        var externalReports = findings["analysis"]?["external"] is JsonArray { Count: > 0 } || previous?["analysis"]?["external"] is JsonArray { Count: > 0 };
        if (newOnly && comparison is not null && externalReports && !(comparison["comparable"] is JsonValue comparable && comparable.TryGetValue<bool>(out var isComparable) && isComparable))
            throw Ca.Fail("external/comparison-unverified", "New-only gating requires comparable external reports.", null,
                new JsonObject { ["reasons"] = comparison!["reasons"]?.DeepClone() }, "provide matching tool versions, rule configuration, complete scan scope and source-bound reports",
                "run a full check without --new-only to inspect the available diagnostics");
        var run = new JsonObject
        {
            ["rules"] = findings["rules"]!.DeepClone(), ["suppressed"] = config["ignore"]?.DeepClone() ?? new JsonArray(),
            ["exclude"] = config["exclude"]?.DeepClone() ?? new JsonArray(), ["otherLanguages"] = otherLanguages.DeepClone(),
            ["boundaries"] = config["boundaries"].Truthy() ? config["boundaries"]!.DeepClone() : null,
            ["duplicates"] = findings["analysis"]?["duplicates"].Truthy() == true ? findings["analysis"]!["duplicates"]!.DeepClone() : null,
            ["external"] = findings["analysis"]?["external"].Truthy() == true ? findings["analysis"]!["external"]!.DeepClone() : new JsonArray(),
            ["review"] = review.DeepClone(),
        };
        var alignment = irDoc is not null ? Alignment.AlignDiagram(irDoc, graph, mapDoc, facts, diagnostics, run) : null;
        var fileModule = Alignment.FileModules(graph);
        var reviewFindings = review["findings"]!.AsObject();
        var listed = alignment is not null ? alignment["listed"]!.AsArray() : new JsonArray([.. diagnostics.Select(d =>
        {
            var entry = d!.DeepClone().AsObject();
            if (reviewFindings[d.Str("id")!] is { } r) entry["review"] = r.DeepClone();
            entry["moduleIds"] = Alignment.FindingModules(d.AsObject(), fileModule);
            entry["componentIds"] = new JsonArray();
            return (JsonNode?)entry;
        })]);
        var overview = Overview.BuildOverview(listed, graph, facts, alignment is not null ? alignment["unmapped"]!.AsArray() : [],
            alignment is not null ? alignment["ambiguousModules"]!.AsArray() : [], run, alignment is not null, Boundary.LayerCounts);

        var failOn = Opt("--fail-on")!;
        var failing = failOn == "never" ? [] : diagnostics.Where(d => Severity[d.Str("severity")!] <= Severity[failOn]
            && Review.IsOpen(review, d.Str("id")!)
            // Without a comparison nothing can be shown to be old, so every open finding counts as new: a missing artifact must
            // not pass the gate.
            && (!newOnly || comparison is null || reviewFindings[d.Str("id")!]?.Str("since") == "new")).Select(d => d!.AsObject()).ToList();
        var status = failing.Count > 0 ? "failed" : "ok";
        var counts = overview["counts"]!;
        var receipt = new JsonObject
        {
            ["command"] = "check", ["root"] = root, ["out"] = @out, ["language"] = facts["repository"]!["language"]!.DeepClone(),
            ["files"] = facts["files"]!.AsArray().Count, ["rules"] = findings["rules"]!.DeepClone(),
        };
        if (findings["analysis"]?["duplicates"].Truthy() == true) receipt["duplicates"] = findings["analysis"]!["duplicates"]!.DeepClone();
        receipt["verdict"] = overview["verdict"]!.DeepClone();
        receipt["counts"] = counts.DeepClone();
        if (alignment is not null)
        {
            var components = alignment["components"]!.AsArray();
            receipt["diagram"] = new JsonObject
            {
                ["components"] = components.Count, ["mappedComponents"] = alignment["mapped"]!.DeepClone(),
                ["emptyComponents"] = new JsonArray([.. components.Where(x => x!["modules"]!.AsArray().Count == 0).Select(x => x!["id"]!.DeepClone())]),
                ["unmappedModules"] = overview["coverage"]!["unmappedModules"]!.DeepClone(),
                ["ambiguousModules"] = alignment["ambiguousModules"]!.DeepClone(),
                ["offDiagramFindings"] = counts["offDiagram"]?.DeepClone(),
                ["undeclaredEdges"] = new JsonArray([.. alignment["undeclaredEdges"]!.AsArray().Select(e => (JsonNode?)new JsonObject
                {
                    ["from"] = e!["from"]!.DeepClone(), ["to"] = e["to"]!.DeepClone(), ["weight"] = e["weight"]!.DeepClone(),
                    ["sample"] = Overview.Sample(e.AsObject()),
                })]),
            };
        }
        var gate = new JsonObject { ["failOn"] = failOn, ["newOnly"] = newOnly };
        if (newOnly && comparison is null) gate["note"] = "no previous run to compare with: every open finding counts as new";
        // A first run, or a run after a rule became stricter, fails on findings that already existed. Without a baseline, say how
        // to record them once.
        if (failing.Count > 0 && baselineFile is null)
            gate["adopt"] = TaskCommand.Baseline(root, Opt("--facts"), Opt("--language"), Opt("--config"), host.Windows);
        gate["failing"] = new JsonArray([.. failing.Select(d => (JsonNode?)new JsonObject
        {
            ["id"] = d["id"]!.DeepClone(), ["code"] = d["code"]!.DeepClone(), ["severity"] = d["severity"]!.DeepClone(),
            ["where"] = Overview.FindingWhere(d), ["message"] = d["message"]!.DeepClone(),
        })]);
        receipt["gate"] = gate;
        receipt["review"] = Review.ReviewSummary(review);
        receipt["comparisonReasons"] = comparison is not null ? comparison["reasons"]!.DeepClone() : new JsonArray();
        receipt["staleBaseline"] = review["baseline"] is JsonObject baselineReview ? baselineReview["stale"]!.DeepClone() : new JsonArray();
        receipt["priorities"] = overview["priorities"]!.DeepClone();
        // How the open findings divide by rule, so a dominant rule is visible before choosing a lead.
        receipt["ruleCounts"] = OpenRuleCounts(overview["findings"]!.AsArray());
        // The same three leads as `priorities`, with message, location and a ready-to-run task command attached.
        var investigation = overview["investigation"]!;
        var architecture = investigation["architecture"]!.DeepClone().AsObject();
        architecture["structuralSignals"] = new JsonArray([.. investigation["architecture"]!["structuralSignals"]!.AsArray().Select(signal =>
        {
            var copy = signal!.DeepClone().AsObject();
            copy["task"] = TaskCommand.Task(signal.Str("id")!, root, @out, host.Windows);
            return (JsonNode?)copy;
        })]);
        receipt["investigation"] = new JsonObject
        {
            ["shell"] = host.Windows ? "cmd.exe" : "POSIX sh",
            ["leads"] = new JsonArray([.. investigation["leads"]!.AsArray().Select(lead =>
            {
                var copy = lead!.DeepClone().AsObject();
                copy["task"] = TaskCommand.Task(lead.Str("id")!, root, @out, host.Windows);
                return (JsonNode?)copy;
            })]),
            ["architecture"] = architecture,
            ["drillDown"] = @out is not null ? TaskCommand.Task("<id>", root, @out, host.Windows) : "Re-run with --out <dir> to drill down with the task command.",
        };
        // Already computed for the overview; repeated so a reader of the CLI output sees what was not analyzed. The gate does not read it.
        var files = overview["coverage"]!["files"]!;
        var parseErrors = files["parseErrors"]!.AsArray();
        var excludedByRole = files["excludedByRole"];
        var coverage = new JsonObject { ["parseErrors"] = parseErrors.DeepClone() };
        if (parseErrors.Count > 0 || excludedByRole.Truthy()) coverage["analyzedFiles"] = files["analyzed"]?.DeepClone();
        if (excludedByRole.Truthy())
        {
            coverage["excludedByRole"] = excludedByRole!.DeepClone();
            coverage["excludedRoleCounts"] = CountExcludedRoles(facts["files"]!.AsArray(), graph["excluded"]?["roles"]);
        }
        if (findings["analysis"]?["external"] is JsonArray { Count: > 0 } external) coverage["external"] = external.DeepClone();
        if (facts["languageScope"].Truthy()) coverage["languageScope"] = facts["languageScope"]!.DeepClone();
        coverage["otherLanguages"] = overview["coverage"]!["otherLanguages"]!.DeepClone();
        receipt["coverage"] = coverage;
        var result = new Result(failing.Count > 0 ? 1 : 0, Ca.Receipt(status, receipt));
        if (lockPath is not null)
        {
            // The implicit comparison reads findings.json. Publish it last, after every other artifact and the CLI receipt are ready.
            (string name, JsonNode doc)[] documents = [("raw-facts", facts), ("module-graph", graph), ("review", review), ("overview", overview), ("findings", findings)];
            Output.WriteCheckOutputs(@out!, lockPath, documents.Select(d => ($"{d.name}.json", Ca.StableJson(d.doc))));
        }
        return result;
    }

    static JsonObject CountExcludedRoles(JsonArray files, JsonNode? excludedRoles)
    {
        var excluded = excludedRoles.AsArrayOrEmpty().Select(r => Js.String(r)).ToHashSet();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            var role = f.Str("role");
            if (role is not null && excluded.Contains(role)) counts[role] = counts.GetValueOrDefault(role) + 1;
        }
        var result = new JsonObject();
        foreach (var (role, count) in counts.OrderBy(p => p.Key, StringComparer.Ordinal)) result[role] = count;
        return result;
    }

    static JsonArray OpenRuleCounts(JsonArray findings)
    {
        var byCode = new JsMap<string, JsonObject>();
        foreach (var f in findings)
        {
            if (f.Str("status") == "accepted") continue;
            var code = f.Str("code")!;
            var entry = byCode.Get(code) ?? new JsonObject { ["code"] = code, ["severity"] = f.Str("severity"), ["count"] = 0 };
            entry["count"] = entry["count"]!.D() + 1;
            if (Severity[f.Str("severity")!] < Severity[entry.Str("severity")!]) entry["severity"] = f.Str("severity");
            byCode.Set(code, entry);
        }
        var list = byCode.Values.ToList();
        Js.Sort(list, (a, b) => Severity[a.Str("severity")!] - Severity[b.Str("severity")!] is var s && s != 0 ? s
            : b["count"]!.D() - a["count"]!.D() is var n && n != 0 ? n : Ca.CompareText(a.Str("code")!, b.Str("code")!));
        return [.. list];
    }

    // --- terminal output ---

    [GeneratedRegex(@"[\u0000-\u001f\u007f-\u009f]")] private static partial Regex TerminalControls();
    [GeneratedRegex(@"[\u007f-\u009f]")] private static partial Regex DelAndC1();

    static string EscapeTerminalControl(Match m) => $"\\u{(int)m.Value[0]:x4}";

    static string FormatTerminalText(string text)
    {
        var escaped = TerminalControls().Replace(text, EscapeTerminalControl);
        return escaped == text ? text : $"{escaped}\n  Control characters escaped. Use --json for the exact value.";
    }

    static string FormatTerminalCommand(string command, string jsonField) => !TerminalControls().IsMatch(command) ? command
        : $"  Command omitted because it contains control characters. See {jsonField} in --json.";

    public static string FormatTerminalDiagnostic(JsonNode diagnostic)
    {
        var code = diagnostic.Str("code");
        var message = diagnostic.Str("message") ?? "";
        var usage = code == "cli/usage" && message.EndsWith(UsageSuffix, StringComparison.Ordinal) ? UsageSuffix : "";
        return FormatTerminalText($"[{code}] {message[..(message.Length - usage.Length)]}") + usage;
    }

    // JSON.stringify escapes C0 controls inside strings. Escape DEL and C1 too.
    public static string FormatTerminalJson(JsonNode document) => DelAndC1().Replace(Js.Stringify(document, 2), EscapeTerminalControl);

    static string S(int n, string one, string many) => n == 1 ? one : many;

    static readonly Dictionary<string, string> LanguageLabels = new()
    {
        ["py"] = "Python", ["ts"] = "JS/TS", ["java"] = "Java", ["kotlin"] = "Kotlin", ["go"] = "Go", ["rust"] = "Rust", ["c"] = "C", ["cpp"] = "C++",
        ["csharp"] = "C#",   // PORT-040 decision 2; a declared language prints its id
    };

    public static string FormatText(JsonObject r)
    {
        string Str(JsonNode? n, string key) => Js.String(n?[key]);
        int Int(JsonNode? n, string key) => (int)(n?[key]?.D() ?? 0);
        var action = r.Str("action");
        if (action is "accept-finding" or "revoke-finding") return string.Join("\n", new[]
        {
            $"{(action == "accept-finding" ? "Accepted" : "Revoked acceptance for")} {Str(r, "id")}",
            $"  Baseline: {Str(r, "baseline")} ({Str(r, "entries")} accepted entries)",
        }.Select(FormatTerminalText));
        if (action == "update-baseline") return string.Join("\n", new[]
        {
            $"Baseline written: {Str(r, "baseline")}",
            $"  {Str(r, "entries")} accepted findings ({Str(r, "kept")} kept, {Str(r, "added")} added, {Str(r, "dropped")} no longer found and dropped)",
        }.Select(FormatTerminalText));
        var lines = new List<string>();
        var c = r["counts"]!;
        var findingCount = Int(c, "findings");
        lines.Add($"Code analysis: {Str(r, "verdict")} — {findingCount} finding{S(findingCount, "", "s")} ({Str(c, "error")} error, {Str(c, "warning")} warning, {Str(c, "info")} info open; {Str(c, "accepted")} accepted)");
        var acceptedErrors = Int(c, "acceptedErrors");
        if (acceptedErrors != 0)
            lines.Add($"  {acceptedErrors} accepted error{S(acceptedErrors, " is", "s are")} still present: the baseline keeps {S(acceptedErrors, "it", "them")} from failing this run, the finding{S(acceptedErrors, "", "s")} remain{S(acceptedErrors, "s", "")}.");
        var language = Str(r, "language");
        lines.Add($"  {LanguageLabels.GetValueOrDefault(language, language)} · {Str(r, "files")} files · rules: {string.Join(", ", r["rules"]!.AsArray().Select(Js.String))}");
        var scope = r["coverage"]?["languageScope"];
        var scopeLanguage = scope.Str("language");
        if (scopeLanguage is "c" or "cpp")
        {
            lines.Add($"  Compilation database: {scope!["build"]!["units"]!.AsArray().Count} translation units · {scope["excludedFiles"]!.AsArray().Count} source files without commands · {r["coverage"]!["parseErrors"]!.AsArray().Count} parse failures");
            lines.Add("  Active includes, source definitions and bounded same-unit calls; inspect coverage.languageScope for configuration and exclusions.");
        }
        if (scopeLanguage == "go")
        {
            var build = scope!["build"]!;
            var tags = string.Join(", ", build["tags"]!.AsArray().Select(Js.String));
            lines.Add($"  Go module: {Str(scope, "module")} · {Str(build, "goos")}/{Str(build, "goarch")} · cgo disabled · tests {(build["tests"].Truthy() ? "included" : "excluded")} · tags {(tags.Length > 0 ? tags : "(none)")}");
            if (scope["standardLibrary"].Truthy())
                lines.Add($"  SDK standard types: {(scope["standardLibrary"].Str("mode") == "disabled" ? "disabled" : $"{scope["standardLibrary"]!["packages"]!.AsArray().Count} compiler exports read; SDK source not analyzed")}");
            lines.Add($"  Not analyzed: {scope["excludedFiles"]!.AsArray().Count} excluded Go files; external types not loaded: {scope["typing"]!["externalPackagesNotLoaded"]!.AsArray().Count}; source typing errors: {Str(scope["typing"], "errorCount")}");
            lines.Add("  Source bindings only; read coverage.languageScope/raw-facts.json for exclusions and incomplete typing.");
        }
        if (scopeLanguage == "rust")
        {
            lines.Add($"  Rust: {scope!["crates"]!.AsArray().Count} Cargo targets · {scope["selectedFiles"]!.AsArray().Count} source files · tests {(scope["build"]!["tests"].Truthy() ? "included" : "excluded")} · build scripts/proc macros disabled");
            lines.Add($"  Not analyzed: {scope["excludedFiles"]!.AsArray().Count} Rust files; opaque macros {scope["opaqueMacros"]!.AsArray().Count}; missing modules {scope["missingModules"]!.AsArray().Count}");
            lines.Add("  Source profile only; inspect coverage.languageScope for cfg/features, omissions and unknown dispatch.");
        }
        var uncovered = r["coverage"] ?? new JsonObject { ["parseErrors"] = new JsonArray(), ["otherLanguages"] = new JsonArray() };
        if (uncovered.AsObject().ContainsKey("analyzedFiles"))
        {
            var analyzed = Int(uncovered, "analyzedFiles");
            var scopeLine = $"  Graph/rule scope: {Str(uncovered, "analyzedFiles")} source file{S(analyzed, "", "s")} analyzed";
            var breakdown = string.Join(", ", (uncovered["excludedRoleCounts"] as JsonObject ?? []).Select(p => $"{Js.String(p.Value)} {p.Key}"));
            lines.Add(uncovered["excludedByRole"].Truthy() ? $"{scopeLine}, {Str(uncovered, "excludedByRole")} excluded by role{(breakdown.Length > 0 ? $" ({breakdown})" : "")}" : scopeLine);
        }
        var parseErrors = uncovered["parseErrors"]!.AsArray();
        if (parseErrors.Count > 0) lines.Add($"  Not analyzed, parse failed: {string.Join(", ", parseErrors.Select(Js.String))}");
        var otherLanguages = uncovered["otherLanguages"]!.AsArray();
        if (otherLanguages.Count > 0) lines.Add($"  Not analyzed, other language: {string.Join(", ", otherLanguages.Select(l => $"{Str(l, "files")} {Str(l, "adapter")}"))}");
        foreach (var source in uncovered["external"].AsArrayOrEmpty())
        {
            var complete = source!["coverage"]!["complete"];
            var coverageText = complete is JsonValue cv && cv.TryGetValue<bool>(out var cbool) ? (cbool ? "complete" : "incomplete") : "unknown";
            var count = source["coverage"]!["files"]!.AsArray().Count;
            lines.Add($"  External {Str(source, "id")}: {Str(source, "tool")} {(source["toolVersion"].Truthy() ? Str(source, "toolVersion") : "(version unknown)")} · coverage {coverageText} ({count} declared file{S(count, "", "s")}) · source binding {Str(source, "binding")}");
        }
        if (uncovered["external"].AsArrayOrEmpty().Any(source => source!["coverage"]!["complete"] is not JsonValue v || !v.TryGetValue<bool>(out var b) || !b
            || source.Str("status") != "imported" || source.Str("binding") != "verified"))
            lines.Add("  Empty external reports with incomplete coverage or unverified/changed source binding do not establish a clean scan.");
        if (r["duplicates"].Truthy())
        {
            var engine = r["duplicates"]!["engine"]!;
            var dupCoverage = r["duplicates"]!["coverage"]!;
            var complete = dupCoverage["complete"].Truthy();
            lines.Add($"  Duplicate detection: {Str(engine, "name")} {Str(engine, "version")} · {dupCoverage["analyzed"]!.AsArray().Count}/{dupCoverage["selected"]!.AsArray().Count} selected files analyzed{(complete ? "" : " · incomplete coverage")}");
            if (!complete) lines.Add("  Duplicate detection did not cover every selected file. Empty findings do not mean the full scope was checked; see duplicates.coverage in --json.");
        }
        if (r["diagram"] is JsonObject diagram)
        {
            var unmapped = diagram["unmappedModules"]!.AsArray();
            var offDiagram = Int(diagram, "offDiagramFindings");
            lines.Add($"  Diagram alignment: {Str(diagram, "mappedComponents")}/{Str(diagram, "components")} components mapped · {unmapped.Count} unmapped module{S(unmapped.Count, "", "s")} · {Str(diagram, "offDiagramFindings")} finding{S(offDiagram, "", "s")} off diagram");
            if (unmapped.Count > 0)
                lines.Add($"    unmapped modules: {string.Join(", ", unmapped.Take(12).Select(Js.String))}{(unmapped.Count > 12 ? $" (+{unmapped.Count - 12} more)" : "")}");
            if (diagram["ambiguousModules"] is JsonArray { Count: > 0 } ambiguous)
                lines.Add($"    ambiguous component mapping: {string.Join("; ", ambiguous.Select(m => $"{Str(m, "id")} ({string.Join(", ", m!["components"]!.AsArray().Select(Js.String))})"))}. Imports involving these modules retain module-level evidence.");
            var undeclared = diagram["undeclaredEdges"]!.AsArray();
            if (undeclared.Count > 0)
                lines.Add($"    undeclared component imports: {string.Join(", ", undeclared.Take(8).Select(e => $"{Str(e, "from")} -> {Str(e, "to")} ({Str(e, "weight")})"))}{(undeclared.Count > 8 ? $" (+{undeclared.Count - 8} more)" : "")}");
        }
        var investigation = r["investigation"];
        if (investigation?["leads"] is JsonArray { Count: > 0 } leads)
        {
            lines.Add($"Start here: {leads.Count} ranked lead{S(leads.Count, "", "s")}. Each is static evidence, not a proven defect; read the cited source first.");
            for (var i = 0; i < leads.Count; i++)
                lines.Add($"  {i + 1}. {Str(leads[i], "severity").PadRight(7)} {Str(leads[i], "code")}  {(leads[i]!["where"] is { } w ? Js.String(w) : Str(leads[i], "id"))}  [{Str(leads[i], "id")}]");
            if (investigation["architecture"]?["structuralSignals"] is JsonArray { Count: > 0 } signals)
            {
                lines.Add("  Architecture signals (outside top leads):");
                foreach (var sig in signals)
                    lines.Add($"    - {Str(sig, "severity").PadRight(7)} {Str(sig, "code")}  {(sig!["where"] is { } w ? Js.String(w) : Str(sig, "id"))}  [{Str(sig, "id")}]");
            }
            if (investigation["drillDown"].Truthy())
            {
                var label = $"  Drill down ({Str(investigation, "shell")}):";
                if (r["out"].Truthy()) { lines.Add(label); lines.Add(FormatTerminalCommand(Str(investigation, "drillDown"), "investigation.drillDown")); }
                else lines.Add($"{label} {Str(investigation, "drillDown")}");
            }
        }
        if (r["review"]?["comparison"] is JsonObject comparison)
        {
            lines.Add($"  Since the previous run: {Str(comparison, "new")} new, {Str(comparison, "notDetected")} no longer detected, {Str(comparison, "evidenceChanged")} with changed evidence");
            var comparable = comparison["comparable"];
            if (comparable is JsonValue v && v.TryGetValue<bool>(out var isComparable) && !isComparable)
                lines.Add($"  Not directly comparable: {string.Join(" ", r["comparisonReasons"]!.AsArray().Select(x => Str(x, "message")))} \"No longer detected\" does not mean fixed.");
            else if (comparable is null)
                lines.Add("  Comparability unknown: the previous run recorded no analysis context. \"No longer detected\" does not mean fixed.");
        }
        if (r["review"]?["baseline"] is JsonObject baseline)
            lines.Add($"  Baseline: {Str(baseline, "accepted")} accepted, {Str(baseline, "changed")} changed since accepted, {Str(baseline, "stale")} stale entr{S(Int(baseline, "stale"), "y", "ies")}");
        foreach (var s in r["staleBaseline"]!.AsArray()) lines.Add($"    stale: {Str(s, "id")} ({Str(s, "code")}) no longer found — remove it from the baseline");
        var gate = r["gate"]!;
        if (gate["note"].Truthy()) lines.Add($"  Note: {Str(gate, "note")}");
        if (r.Str("status") == "failed")
        {
            var failing = gate["failing"]!.AsArray();
            lines.Add($"FAILED: {failing.Count} open finding{S(failing.Count, "", "s")} at or above {Str(gate, "failOn")}{(gate["newOnly"].Truthy() ? " (new only)" : "")}:");
            foreach (var f in failing.Take(20)) lines.Add($"  {Str(f, "severity").PadRight(7)} {Str(f, "code")}  {Str(f, "where")}  [{Str(f, "id")}]");
            if (failing.Count > 20) lines.Add($"  … {failing.Count - 20} more (use --json for all)");
            if (gate["adopt"].Truthy())
            {
                lines.Add("  First run, or a rule became stricter? To record what exists now and fail only on new findings, run once and commit the file:");
                lines.Add(FormatTerminalCommand(Str(gate, "adopt"), "gate.adopt"));
                lines.Add("  Then pass --baseline analysis-baseline.json on every run. Accepted errors stay listed as still to fix.");
            }
        }
        else lines.Add($"PASSED: no open finding at or above {Str(gate, "failOn")}{(gate["newOnly"].Truthy() ? " among new findings" : "")}.");
        return string.Join("\n", lines.Select(FormatTerminalText));
    }
}
