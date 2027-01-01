using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// evaluate/index.mjs: the rule engine. A rule that is not configured, or whose input the extractor did not produce, does
// not run and is left out of `rules`, so "not checked" is never reported as "clean". Rules are independent, and every
// threshold they use is echoed in the finding's evidence. Plus lib/analysis.mjs evaluateGraph (stage 3).
public static partial class Evaluate
{
    static readonly JsonObject Package = DiagramLoader.ParseNode(Schemas.Resource("package.json"))!.AsObject();

    // lib/analysis.mjs evaluateGraph: module graph (+ facts) → validated findings. `validateFacts` is lib/analysis.mjs
    // validateFacts (ported elsewhere as ModuleGraph.ValidateFacts); null skips it.
    public static JsonObject EvaluateGraph(JsonObject graph, JsonObject config, JsonObject? facts, Action<JsonObject, JsonObject?>? validateFacts = null,
        string? root = null)
    {
        var graphErrors = Schemas.Errors("module-graph", graph);
        if (graphErrors.Count > 0) throw Ca.Fail("evaluate/input-schema-invalid", "Input does not conform to module-graph.schema.json.", null,
            new JsonObject { ["errors"] = Schemas.First20(graphErrors) }, "regenerate the module graph");
        validateFacts?.Invoke(graph, facts);
        var findings = Run(graph, config, facts);
        if (config["external"] is not null) AddExternal(findings, config, facts, root);
        var errors = Schemas.Errors("findings", findings);
        if (errors.Count > 0) throw Ca.Fail("evaluate/schema-invalid", "Findings violate findings.schema.json.", null,
            new JsonObject { ["errors"] = Schemas.First20(errors) }, "this is an analyzer bug; report it with the evidence");
        return findings;
    }

    // lib/analysis.mjs:109-126: imported diagnostics join the findings under the same schema, sort order and summary.
    static void AddExternal(JsonObject findings, JsonObject config, JsonObject? facts, string? root)
    {
        if (root is null) throw Ca.Fail("external/root-required", "External diagnostic imports need the analyzed repository root.", null, null,
            "pass { root } to evaluateGraph, or use code-analysis check/serve");
        var imported = ExternalImport.Import(root, config, facts);
        if (imported.Sources.Count > 0)
        {
            var ignored = Ignored(config);
            var analysis = findings["analysis"]!.AsObject();
            analysis["external"] = R.Arr(imported.Sources);
            var diagnostics = findings["diagnostics"]!.AsArray().Select(d => d!.DeepClone().AsObject())
                .Concat(imported.Diagnostics.Where(d => !ignored.Contains(d.Str("code")!))).ToList();
            Js.Sort(diagnostics, (a, b) => Js.LocaleCompare(a.Str("code")!, b.Str("code")!) is var c and not 0 ? c : Js.LocaleCompare(a.Str("id")!, b.Str("id")!));
            findings["diagnostics"] = R.Arr(diagnostics);
            var codes = imported.Sources.Select(s => s.Str("code")!).ToList();
            findings["rules"] = Ca.Strings(R.Sorted(Ca.StringItems(findings["rules"]).Concat(codes).Distinct()));
            var summary = findings["summary"]!.AsObject();
            foreach (var code in codes.Distinct())
            {
                if (ignored.Contains(code)) { summary["suppressed"] = summary["suppressed"]!.D() + 1; continue; }
                analysis["ruleVersions"]![code] = R.Clone(imported.Sources.First(s => s.Str("code") == code)["adapterRevision"]);
            }
            foreach (var (key, severity) in new[] { ("errors", "error"), ("warnings", "warning"), ("info", "info") })
                summary[key] = diagnostics.Count(d => d.Str("severity") == severity);
        }
        if (imported.EvidenceFiles.Count > 0) findings["externalEvidence"] = R.Arr(imported.EvidenceFiles);
    }

    static HashSet<string> Ignored(JsonObject? config) => [.. (config?["ignore"]).AsArrayOrEmpty().Where(Ca.IsString).Select(v => v!.GetValue<string>())];

    // evaluate(graph, config, facts)
    public static JsonObject Run(JsonObject graph, JsonObject config, JsonObject? facts = null)
    {
        var suppressed = Ignored(config);
        var diagnostics = new List<JsonObject>();
        var suppressedCount = 0;
        var active = Rule.All.Where(rule => rule.Enabled is null || rule.Enabled(config, facts)).ToList();
        // Port decision (PORT-040): upstream runs the jscpd scan here (analyzeDuplicates); it is not ported.
        if (active.Contains(DuplicateBlock.Rule) && !suppressed.Contains(DuplicateBlock.Code))
            throw Ca.Fail("duplicates/not-ported", "Duplicate detection (jscpd) is not available in Archify.Net; set duplicates.enabled to false.", null, null,
                "set duplicates.enabled to false");
        foreach (var rule in active)
        {
            if (suppressed.Contains(rule.Code)) { suppressedCount += 1; continue; }
            foreach (var finding in rule.Run(graph, config, facts))
            {
                // { id: '', ...finding }
                var diagnostic = new JsonObject { ["id"] = "" };
                foreach (var (key, value) in finding.ToList()) { finding.Remove(key); diagnostic[key] = value; }
                diagnostics.Add(diagnostic);
            }
        }
        // Deterministic output order; ids do not depend on it (see AssignIds).
        var keyed = diagnostics.Select(d => (code: d.Str("code")!, subject: Js.Stringify(d["subject"]), d)).ToList();
        Js.Sort(keyed, (a, b) => Ca.CompareText(a.code, b.code) is var c and not 0 ? c : Ca.CompareText(a.subject, b.subject));
        diagnostics = [.. keyed.Select(k => k.d)];
        AssignIds(diagnostics, graph);
        if (facts is not null) AttachEvidenceDigests(diagnostics, graph, facts);
        int errors = 0, warnings = 0, info = 0;
        foreach (var d in diagnostics)
        {
            switch (d.Str("severity")) { case "error": errors++; break; case "warning": warnings++; break; case "info": info++; break; }
        }
        return new JsonObject
        {
            ["schema_version"] = 1,
            ["repository"] = R.Clone(graph["repository"]),
            ["rules"] = Ca.Strings(active.Select(r => r.Code)),
            ["summary"] = new JsonObject { ["errors"] = errors, ["warnings"] = warnings, ["info"] = info, ["suppressed"] = suppressedCount },
            ["analysis"] = AnalysisContext(graph, config, facts, active, suppressed),
            ["diagnostics"] = R.Arr(diagnostics),
        };
    }

    // What a run's findings depend on besides the source itself. Two runs are directly comparable only when these match
    // (lib/review.mjs compares two of these). Defaults: every rule active, suppressed = config.ignore.
    public static JsonObject AnalysisContext(JsonObject? graph, JsonObject? config, JsonObject? facts = null, IReadOnlyList<Rule>? active = null, ISet<string>? suppressed = null)
    {
        active ??= Rule.All;
        suppressed ??= Ignored(config);
        var excludedRoles = Ca.StringItems(graph?["excluded"]?["roles"]).Distinct().ToList();
        var language = graph?["repository"]?["language"];
        var lang = graph?["repository"].Str("language");
        // Imported report transport is provenance; it must not change the internal analyzer's context.
        var settings = new JsonObject();
        foreach (var (key, value) in config ?? []) if (key is not ("schema_version" or "external")) settings[key] = R.Clone(value);
        if (lang != "ts") settings.Remove("typescript");
        // Kotlin globs cannot affect another language's facts. Without this the Kotlin defaults would read as a config change for every
        // run that is compared with one from before them.
        if (lang != "kotlin")
            foreach (var key in new[] { "include", "exclude" })
                if (settings[key] is JsonArray globs)
                    settings[key] = R.Arr(globs.Where(g => !(Ca.IsString(g) && g!.GetValue<string>().EndsWith("*.kt", StringComparison.Ordinal))).Select(R.Clone));
        var goBuild = lang == "go" ? R.Path(facts, "languageScope", "build") : null;
        var tsProjects = lang == "ts" ? R.Path(facts, "languageScope", "projects") : null;
        var tsSdks = lang == "ts" ? R.Path(facts, "languageScope", "sdks") : null;
        var tsCompiledOutputs = lang == "ts" ? R.Path(facts, "languageScope", "compiledOutputs") : null;
        var cppBuild = lang is "c" or "cpp" ? R.Path(facts, "languageScope", "build") : null;
        var grouping = R.Path(graph, "grouping", "typescript");
        // Key order is kept, not sorted: boundary layers and module groups are first-match maps, so reordering any key
        // reads as a config change, which errs toward "not comparable".
        var digested = grouping.Truthy() ? new JsonObject { ["settings"] = settings.DeepClone(), ["moduleGrouping"] = grouping!.DeepClone() } : settings;
        var versions = active.Where(r => !suppressed.Contains(r.Code)).Select(r => (r.Code, version: r.Version ?? 1)).ToList();
        Js.Sort(versions, (a, b) => Ca.CompareText(a.Code, b.Code));
        var ruleVersions = new JsonObject();
        foreach (var (code, version) in versions) ruleVersions[code] = version;
        var context = new JsonObject
        {
            ["analyzer"] = new JsonObject { ["name"] = R.Clone(Package["name"]), ["version"] = R.Clone(Package["version"]) },
            ["language"] = R.Clone(language),
            ["adapter"] = R.Clone(graph?["repository"]?["adapter"]),
            ["adapterRevision"] = R.Clone(graph?["repository"]?["adapterRevision"]),
            ["configDigest"] = Ca.Sha256(Js.Stringify(digested)),
            ["ruleVersions"] = ruleVersions,
        };
        if (tsProjects.Truthy()) context["tsProjects"] = tsProjects!.DeepClone();
        if (tsSdks.Truthy()) context["tsSdks"] = tsSdks!.DeepClone();
        if (tsCompiledOutputs.Truthy()) context["tsCompiledOutputs"] = tsCompiledOutputs!.DeepClone();
        if (goBuild.Truthy())
        {
            var scope = new JsonObject();
            foreach (var key in new[] { "goos", "goarch", "cgo", "tests" }) if (R.Has(goBuild, key)) scope[key] = R.Clone(goBuild![key]);
            foreach (var key in new[] { "tags", "releaseTags", "toolTags" }) scope[key] = Ca.Strings(R.SortedText(goBuild![key].AsArrayOrEmpty().Select(Js.String).Distinct()));
            context["goBuildScope"] = scope;
        }
        if (cppBuild.Truthy())
        {
            var scope = new JsonObject();
            foreach (var key in new[] { "databaseSha256", "sysroot", "libclang" }) if (R.Has(cppBuild, key)) scope[key] = R.Clone(cppBuild![key]);
            scope["commands"] = R.Arr(cppBuild!["units"].AsArrayOrEmpty().Select(unit =>
            {
                var command = new JsonObject();
                foreach (var key in new[] { "file", "commandSha256", "status" }) if (R.Has(unit, key)) command[key] = R.Clone(unit![key]);
                return (JsonNode?)command;
            }));
            scope["excludedFiles"] = R.Arr(R.Path(facts, "languageScope", "excludedFiles").AsArrayOrEmpty().Select(item => R.Clone(item?["file"])));
            context["cppBuildScope"] = scope;
        }
        context["coverage"] = new JsonObject
        {
            ["files"] = facts is null ? null : facts["files"].AsArrayOrEmpty().Count(f => !(f!.Str("role") is { } role && excludedRoles.Contains(role))),
            ["excludedRoles"] = Ca.Strings(R.SortedText(excludedRoles)),
            ["parseErrors"] = facts?["parse_errors"].Truthy() == true
                ? Ca.Strings(R.SortedText(facts["parse_errors"].AsArrayOrEmpty().Select(e => Js.String(e!["path"]))))
                : new JsonArray(),
        };
        return context;
    }

    // A finding id names the problem, not its position in the list: dimension prefix + a hash of the rule code and what
    // the finding is about, so ids compare across runs. Modules are identified by grouping path, not generated id.
    static void AssignIds(List<JsonObject> diagnostics, JsonObject graph)
    {
        var anchors = ModuleAnchors(graph);
        var taken = new HashSet<string>();
        foreach (var d in diagnostics)
        {
            var identity = Js.Stringify(new JsonArray(d.Str("code"), IdentityOf(d["subject"]!, anchors)));
            // Two findings with the same rule and subject should not exist; a later one is disambiguated.
            var id = IdFor(d.Str("dimension")!, identity);
            for (var n = 2; taken.Contains(id); n += 1) id = IdFor(d.Str("dimension")!, $"{identity}#{n}");
            taken.Add(id);
            d["id"] = id;
        }
    }

    // evidenceDigest pins a finding to the source it was computed from: a hash over the text of only the files the
    // finding is about (for a function, only its lines), so editing an unrelated file leaves it unchanged.
    static void AttachEvidenceDigests(List<JsonObject> diagnostics, JsonObject graph, JsonObject facts)
    {
        var text = new Dictionary<string, string?>();
        foreach (var f in facts["files"].AsArrayOrEmpty()) text[f!.Str("path")!] = f.Str("sourceText");
        var moduleFiles = new Dictionary<string, List<string>>();
        foreach (var (file, idNode) in graph["fileModules"] as JsonObject ?? [])
        {
            var id = Js.String(idNode);
            if (!moduleFiles.TryGetValue(id, out var list)) moduleFiles[id] = list = [];
            list.Add(file);
        }
        var sourceDigests = new Dictionary<string, string>();
        // ponytail: upstream keeps an 8-file LRU of split lines (memory bound); this keeps the last file only.
        (string file, string[] lines)? lastLines = null;
        foreach (var d in diagnostics)
        {
            // ponytail: upstream's redundancy/duplicate-block branch (createRangeDigest) is unreachable: the scan is not ported.
            var files = R.SortedText(SubjectFiles(d, moduleFiles).Distinct());
            if (files.Count == 0) continue;
            var sub = d["subject"] as JsonObject ?? [];
            // A function finding covers only the function's own lines: edits elsewhere in the file keep it current.
            var span = Ca.IsString(sub["function"]) && Ca.IsInteger(sub["line"]) && Ca.IsInteger(sub["endLine"]) ? (start: sub["line"]!.D(), end: sub["endLine"]!.D()) : ((double start, double end)?)null;
            var parts = new JsonArray();
            foreach (var f in files)
            {
                if (text.GetValueOrDefault(f) is not { } source) { parts.Add(new JsonArray(f, null)); continue; }
                if (span is { } s)
                {
                    // Keep the original split, including a final empty line, for digest parity.
                    if (lastLines?.file != f) lastLines = (f, LineBreak().Split(source));
                    parts.Add(new JsonArray(f, Ca.Sha256(string.Join("\n", Slice(lastLines!.Value.lines, s.start - 1, s.end)))));
                    continue;
                }
                if (!sourceDigests.TryGetValue(f, out var digest)) sourceDigests[f] = digest = Ca.Sha256(source);
                parts.Add(new JsonArray(f, digest));
            }
            var evidenceDigest = new JsonObject { ["files"] = Ca.Strings(files) };
            if (span is { } sp) evidenceDigest["lines"] = new JsonArray(sp.start, sp.end);
            evidenceDigest["sha256"] = Ca.Sha256(Js.Stringify(parts));
            d["evidenceDigest"] = evidenceDigest;
        }
    }

    [GeneratedRegex(@"\r?\n")] private static partial Regex LineBreak();

    // Array.prototype.slice(start, end) for integer bounds.
    static IEnumerable<string> Slice(string[] items, double start, double end)
    {
        int Bound(double x) => (int)(x < 0 ? Math.Max(items.Length + x, 0) : Math.Min(x, items.Length));
        int from = Bound(start), to = Bound(end);
        return from < to ? items[from..to] : [];
    }

    static IEnumerable<string> SubjectFiles(JsonObject finding, Dictionary<string, List<string>> moduleFiles)
    {
        var subject = finding["subject"];
        if (subject?["files"] is JsonArray files) return files.Select(Js.String);
        if (Ca.IsString(subject?["file"])) return [subject!["file"]!.GetValue<string>()];
        // A boundary or internal-leak finding is about the imports it cites: both ends of each.
        if (subject?["boundary"].Truthy() == true || finding.Str("code") == InternalLeak.Code)
            return finding["evidence"]?["imports"].AsArrayOrEmpty().SelectMany(i => new[] { Js.String(i!["file"]), Js.String(i["to"]) }) ?? [];
        IEnumerable<string> modules = subject?["modules"] is JsonArray list ? list.Select(Js.String)
            : Ca.IsString(subject?["module"]) ? [subject!["module"]!.GetValue<string>()] : [];
        return modules.SelectMany(id => moduleFiles.GetValueOrDefault(id) ?? []);
    }

    static string IdFor(string dimension, string identity)
    {
        var prefix = dimension.ToUpperInvariant();
        return $"{prefix[..Math.Min(4, prefix.Length)]}-{Ca.Sha256(identity)[..12]}";
    }

    static JsonNode? IdentityOf(JsonNode subject, Dictionary<string, string> anchors)
    {
        string Anchor(string id) => anchors.TryGetValue(id, out var anchor) ? anchor : $"id:{id}";
        if (subject["locations"] is JsonArray locations && locations.All(l => Ca.IsString(l?["identity"])))
            return new JsonObject { ["locations"] = Ca.Strings(R.SortedText(locations.Select(l => l!["identity"]!.GetValue<string>()))) };
        // A function is identified by file and qualified name, not by its lines, so edits above it keep its id.
        if (Ca.IsString(subject["file"]) && Ca.IsString(subject["function"]))
            return new JsonObject { ["file"] = R.Clone(subject["file"]), ["function"] = R.Clone(subject["function"]) };
        if (subject["files"] is JsonArray files) return new JsonObject { ["files"] = Ca.Strings(R.SortedText(files.Select(Js.String))) };
        if (subject["modules"] is JsonArray modules) return new JsonObject { ["modules"] = Ca.Strings(R.SortedText(modules.Select(m => Anchor(Js.String(m))))) };
        if (Ca.IsString(subject["module"])) return new JsonObject { ["module"] = Anchor(subject["module"]!.GetValue<string>()) };
        return Canonical(subject);
    }

    static Dictionary<string, string> ModuleAnchors(JsonObject graph)
    {
        var groups = Ca.StringItems(R.Path(graph, "grouping", "groups")).ToHashSet();
        var anchors = new Dictionary<string, string>();
        foreach (var m in graph["modules"].AsArrayOrEmpty())
        {
            // path '' is either a single root-level file (label = its path) or the root directory.
            var path = m!.Str("path");
            anchors[m.Str("id")!] = !string.IsNullOrEmpty(path) ? (groups.Contains(path) ? $"group:{path}" : $"dir:{path}")
                : m.Str("label") == "(root)" ? "root" : $"file:{Js.String(m!["label"])}";
        }
        return anchors;
    }

    // ponytail: Object.fromEntries would put integer-like keys first in V8; no subject reaching here has one.
    static JsonNode? Canonical(JsonNode? value) => value switch
    {
        JsonArray a => R.Arr(a.Select(Canonical)),
        JsonObject o => new JsonObject(R.SortedText(o.Select(kv => kv.Key)).Select(k => KeyValuePair.Create(k, Canonical(o[k])))),
        _ => R.Clone(value),
    };
}
