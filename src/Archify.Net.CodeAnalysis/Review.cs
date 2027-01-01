using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/review.mjs, plus lib/analysis.mjs loadBaseline / saveBaseline / loadPrevious / reviewSummary.
// How this run's findings relate to the baseline (what the team already accepted) and to the previous run (the comparison).
// Both rely on the stable finding id; the evidence digest tells "same problem, same code" from "same problem, code changed since".
// Review status per finding: open (not in the baseline), accepted (evidence unchanged), accepted-changed (re-review).
// "No longer detected" is not "fixed": the comparison carries `comparable` with the reasons and a `likelyCause` per entry.
// `fixed` is kept as a deprecated alias of `notDetected`.
//
// Upstream reads optional chains (`a?.b`) and compares with `!==`, where a missing key (undefined) differs from null. `G` returns
// the `Missing` sentinel for an absent key so `Eq` keeps that distinction; `Put` drops a Missing value as JSON.stringify drops undefined.
public static class Review
{
    // review.mjs:129-130. JS `$` without the m flag matches only at the very end, hence `\z`.
    static readonly Regex StableId = new(@"^[A-Z]{2,4}-[0-9a-f]{12}\z", RegexOptions.CultureInvariant);
    static readonly Regex LegacyId = new(@"^[A-Z]{2,4}-[0-9]{4,}\z", RegexOptions.CultureInvariant);

    // ---- review.mjs ------------------------------------------------------------------------------------------------------------

    // An acceptance must refer to the claim the page displayed (review.mjs:47): the reviewed fields, keys sorted at every depth.
    public static string ReviewTargetDigest(JsonNode diagnostic)
    {
        var picked = new JsonObject();
        foreach (var key in new[] { "id", "code", "dimension", "severity", "confidence", "message", "subject", "evidence", "evidenceDigest", "external", "supportedFixes" })
            Put(picked, key, G(diagnostic, key));
        return Ca.Sha256(Js.Stringify(SortKeys(picked)));
    }

    // ponytail: ordinal key order; V8 would still print integer-like keys first (no reviewed field has one).
    static JsonNode? SortKeys(JsonNode? value) => value switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, SortKeys(p.Value)))),
        JsonArray a => new JsonArray([.. a.Select(SortKeys)]),
        _ => value?.DeepClone(),
    };

    public static JsonNode? ValidateBaseline(JsonNode? doc, string? file = null)
    {
        var errors = Schemas.Errors("baseline", doc);
        if (errors.Count > 0) throw Ca.Fail("baseline/invalid", $"The baseline{(string.IsNullOrEmpty(file) ? "" : $" {file}")} does not match baseline.schema.json.",
            new JsonObject { ["file"] = file }, new JsonObject { ["errors"] = Schemas.First20(errors) },
            "fix the listed fields", "regenerate it with `archify code-analysis check --update-baseline`");
        return doc;
    }

    public static JsonObject ReviewAnalysis(JsonNode findings, JsonNode facts, JsonNode? baseline = null, JsonNode? previous = null)
    {
        // [...facts.files, ...(findings.externalEvidence || [])].map((f) => f.path); only string paths can match an evidence file.
        var files = Items(G(facts, "files")).Concat(Items(Or(G(findings, "externalEvidence")))).Select(f => StrOf(G(f, "path"))).OfType<string>().ToList();
        var review = ReviewFindings(findings["diagnostics"]!.AsArray(), baseline, previous, Node(G(findings, "analysis")), Node(G(findings, "repository")), files);
        review["findingsSha256"] = Ca.DocumentDigest(findings);
        return review;
    }

    public static JsonNode? SavedReviewFor(JsonNode? review, JsonNode findings)
    {
        var digest = G(review, "findingsSha256");
        if (ReferenceEquals(digest, Missing)) return null;
        if (!EqS(digest, Ca.DocumentDigest(findings))) throw Ca.Fail("review/analysis-mismatch", "The saved review does not match findings.json.", null, null,
            "regenerate the review and findings in the same analysis run");
        return review;
    }

    public static JsonObject ReviewFindings(JsonArray diagnostics, JsonNode? baseline = null, JsonNode? previous = null, JsonNode? analysis = null,
        JsonNode? repository = null, IReadOnlyCollection<string>? files = null)
    {
        var accepted = new JsMap<string, JsonNode>();
        foreach (var entry in Items(Or(G(baseline, "accepted")))) accepted.Set(Key(G(entry, "id")), entry);
        var diags = diagnostics.Select(d => d!).ToList();
        var current = new JsMap<string, JsonNode>();
        foreach (var d in diags) current.Set(Key(G(d, "id")), d);
        JsMap<string, JsonNode>? before = null;
        if (Tr(previous))
        {
            before = new JsMap<string, JsonNode>();
            foreach (var d in Items(Or(G(previous, "diagnostics")))) before.Set(Key(G(d, "id")), d);
        }

        var measurement = before is null ? default : ComparabilityCore(Node(Or(G(previous, "analysis"))), analysis, Node(Or(G(previous, "repository"))), repository);
        var pairs = before is null ? null : PairOccurrences(before, current, measurement.Comparable == true);
        var findings = new JsonObject();
        foreach (var d in diags)
        {
            var id = Key(G(d, "id"));
            var entry = accepted.Get(id);
            var digest = Or(G(G(d, "evidenceDigest"), "sha256"));
            var external = G(d, "external");
            // External acceptance binds two independent facts: the captured code and the source's claim about it (review.mjs:97).
            var changed = Tr(external)
                ? !ExternalAcceptable(d) || !Eq(G(entry, "code"), G(d, "code")) || !Eq(G(entry, "sha256"), digest)
                  || !Eq(G(entry, "externalReviewDigest"), G(external, "reviewDigest"))
                : Tr(G(entry, "sha256")) && Tr(digest) && !Eq(G(entry, "sha256"), digest);
            var status = entry is null ? "open" : changed ? "accepted-changed" : "accepted";
            var prior = pairs?.PreviousByCurrent.Get(id);
            var claimChanged = !Eq(G(G(prior, "external"), "sourceId"), G(external, "sourceId"))
                || !Eq(G(G(prior, "external"), "reviewDigest"), G(external, "reviewDigest"))
                || !Eq(G(G(prior, "external"), "binding"), G(external, "binding"));
            var since = before is null ? null : prior is null ? "new"
                : !Eq(G(prior, "id"), G(d, "id")) || !Eq(Or(G(G(prior, "evidenceDigest"), "sha256")), digest) || claimChanged ? "evidence-changed" : "unchanged";
            var item = new JsonObject { ["status"] = status };
            if (entry is not null) Put(item, "reason", G(entry, "reason"));
            if (since is not null) item["since"] = since;
            findings[id] = item;
        }

        JsonArray Ids(Func<JsonNode, bool> filter)
        {
            var list = diags.Where(filter).Select(d => Key(G(d, "id"))).ToList();
            Js.Sort(list, Cmp);
            return Ca.Strings(list);
        }
        string? Field(JsonNode d, string key) => StrOf(G(findings[Key(G(d, "id"))], key));

        JsonObject? baselineReview = null;
        if (Tr(baseline))
        {
            var stale = accepted.Values.Where(e => !current.Has(Key(G(e, "id")))).Select(e =>
            {
                var o = new JsonObject();
                Put(o, "id", G(e, "id")); Put(o, "code", G(e, "code")); Put(o, "reason", G(e, "reason"));
                return o;
            }).ToList();
            Js.Sort(stale, (a, b) => Ca.CompareText(Key(G(a, "id")), Key(G(b, "id"))));
            baselineReview = new JsonObject
            {
                ["entries"] = accepted.Count,
                ["accepted"] = Ids(d => Field(d, "status") == "accepted"),
                ["changed"] = Ids(d => Field(d, "status") == "accepted-changed"),
                ["stale"] = new JsonArray([.. stale]),
            };
        }
        return new JsonObject
        {
            ["schema_version"] = 1,
            ["baseline"] = baselineReview,
            ["comparison"] = before is null ? null
                : ComparisonOf(previous!, before, current, findings, Ids, Field, analysis, files, measurement.Comparable, measurement.Reasons, pairs!.MatchedBefore),
            ["findings"] = findings,
        };
    }

    sealed record Pairs(JsMap<string, JsonNode> PreviousByCurrent, HashSet<string> MatchedBefore);

    // Prefer a unique exact ESLint occurrence before matching IDs: a repeated diagnostic can inherit a former ID when a surrounding
    // context moves (review.mjs:132).
    static Pairs PairOccurrences(JsMap<string, JsonNode> before, JsMap<string, JsonNode> current, bool comparable)
    {
        var previousByCurrent = new JsMap<string, JsonNode>();
        var matchedBefore = new HashSet<string>();
        void Pair(JsonNode prior, JsonNode next)
        {
            previousByCurrent.Set(Key(G(next, "id")), prior);
            matchedBefore.Add(Key(G(prior, "id")));
        }
        if (comparable)
        {
            var left = UniqueEslintLocations(before);
            var right = UniqueEslintLocations(current);
            foreach (var (key, next) in right.Entries)
                if (left.Get(key) is { } prior && next is not null) Pair(prior, next);
        }
        foreach (var (id, next) in current.Entries)
            if (before.Get(id) is { } prior && !matchedBefore.Contains(id) && !previousByCurrent.Has(id)) Pair(prior, next);
        return new(previousByCurrent, matchedBefore);
    }

    static JsMap<string, JsonNode?> UniqueEslintLocations(JsMap<string, JsonNode> findings)
    {
        var locations = new JsMap<string, JsonNode?>();
        foreach (var d in findings.Values)
        {
            var e = G(d, "external");
            var s = G(d, "subject");
            if (!EqS(G(d, "code"), "conventions/eslint") || !EqS(G(e, "binding"), "verified") || !Tr(G(e, "comparisonLineSha256")) || !Tr(G(e, "reviewDigest"))
                || !Tr(G(s, "file")) || !Tr(G(s, "line")) || !Tr(G(s, "column"))) continue;
            var key = Js.Stringify(new JsonArray(Arg(G(e, "sourceId")), Arg(G(e, "reviewDigest")), Arg(G(s, "file")), Arg(G(s, "line")),
                Arg(Nullish(G(s, "endLine")) ? G(s, "line") : G(s, "endLine")), Arg(G(s, "column")), Arg(G(s, "endColumn")), Arg(G(e, "comparisonLineSha256"))));
            locations.Set(key, locations.Has(key) ? null : d);
        }
        return locations;
    }

    static JsonObject ComparisonOf(JsonNode previous, JsMap<string, JsonNode> before, JsMap<string, JsonNode> current, JsonObject findings,
        Func<Func<JsonNode, bool>, JsonArray> ids, Func<JsonNode, string, string?> field, JsonNode? analysis, IReadOnlyCollection<string>? files,
        bool? comparable, JsonArray reasons, HashSet<string> matchedBefore)
    {
        // Position-numbered ids (before stable ids) never match a current id: every finding would read as new.
        if (before.Keys.Any(id => !StableId.IsMatch(id) && LegacyId.IsMatch(id))) reasons.Add(Reason("legacy-ids",
            "The previous run used position-numbered finding ids, which cannot be matched to the current stable ids; new and no-longer-detected lists are not meaningful for this comparison."));
        var ran = Tr(analysis) ? ((JsonObject)G(analysis, "ruleVersions")!).Select(p => p.Key).ToHashSet() : null;
        var known = files is null ? null : files.ToHashSet();
        var parseErrors = Items(Or(G(G(analysis, "coverage"), "parseErrors"))).Select(StrOf).OfType<string>().ToHashSet();
        var added = current.Values.Where(d => field(d, "since") == "new").ToList();
        var notDetected = new List<JsonObject>();
        foreach (var d in before.Values)
        {
            if (matchedBefore.Contains(Key(G(d, "id")))) continue;
            var involved = Items(Or(G(G(d, "evidenceDigest"), "files"))).ToList();
            var dExternal = G(d, "external");
            var candidates = added.Where(n => Eq(G(n, "code"), G(d, "code"))
                    && (!Tr(dExternal) || (Eq(G(G(n, "external"), "sourceId"), G(dExternal, "sourceId")) && Eq(G(G(n, "external"), "ruleId"), G(dExternal, "ruleId"))))
                    && Items(Or(G(G(n, "evidenceDigest"), "files"))).Any(f => involved.Any(i => Eq(i, f))))
                .Select(n => Key(G(n, "id"))).ToList();
            Js.Sort(candidates, Cmp);
            // An empty external report has no current citations to capture: its declared scan scope explains whether an old item was
            // checked (review.mjs:180).
            var likelyCause = Tr(dExternal) ? ExternalAbsenceCause(d, analysis, reasons) ?? (candidates.Count > 0 ? "possibly-renamed" : null)
                : ran is not null && !(StrOf(G(d, "code")) is { } code && ran.Contains(code)) ? "rule-not-run"
                : involved.Any(f => StrOf(f) is { } p && parseErrors.Contains(p)) ? "parse-error"
                : known is not null && involved.Any(f => !(StrOf(f) is { } p && known.Contains(p))) ? "files-missing"
                : candidates.Count > 0 ? "possibly-renamed" : null;
            var entry = new JsonObject();
            Put(entry, "id", G(d, "id")); Put(entry, "code", G(d, "code")); Put(entry, "severity", G(d, "severity")); Put(entry, "message", G(d, "message"));
            if (Tr(dExternal)) Put(entry, "sourceId", G(dExternal, "sourceId"));
            if (likelyCause is not null) entry["likelyCause"] = likelyCause;
            if (likelyCause == "possibly-renamed") entry["candidates"] = Ca.Strings(candidates);
            notDetected.Add(entry);
        }
        Js.Sort(notDetected, (a, b) => Ca.CompareText(Key(G(a, "id")), Key(G(b, "id"))));
        var notDetectedArray = new JsonArray([.. notDetected]);
        var snapshot = Or(G(G(previous, "repository"), "snapshotId"));
        return new JsonObject
        {
            ["previousSnapshot"] = Node(snapshot)?.DeepClone(),
            ["comparable"] = reasons.Any(r => EqS(G(r, "code"), "legacy-ids")) ? false : Bool(comparable),
            ["reasons"] = reasons,
            ["new"] = ids(d => field(d, "since") == "new"),
            ["evidenceChanged"] = ids(d => field(d, "since") == "evidence-changed"),
            ["notDetected"] = notDetectedArray,
            ["fixed"] = notDetectedArray.DeepClone(),
            ["unchanged"] = current.Keys.Count(id => StrOf(G(findings[id], "since")) == "unchanged"),
        };
    }

    public static bool RepositoryScopeChanged(JsonNode? before, JsonNode? after)
    {
        // Extraction strips URL user info before recording the origin (review.mjs:202).
        static ParsedRemote? RecordedRemote(object? value) =>
            StrOf(value) is { } s ? RepositoryLocation.Parse(AddSshUser(Js.Trim(s)), authored: false, provider: null) : null;
        var older = RecordedRemote(G(before, "url"));
        var newer = RecordedRemote(G(after, "url"));
        return (older is not null && newer is not null && older.Identity != newer.Identity)
            || (Tr(G(before, "root")) && Tr(G(after, "root")) && !Eq(G(before, "root"), G(after, "root")));
    }

    // value.replace(/^ssh:\/\/(?![^/@\s]+@)/iu, 'ssh://git@'). Under /iu, `s` also matches U+017F (simple case folding).
    static string AddSshUser(string s)
    {
        static bool IsS(char c) => c is 's' or 'S' or '\u017F';
        if (s.Length < 6 || !IsS(s[0]) || !IsS(s[1]) || s[2] is not ('h' or 'H') || !s.AsSpan(3, 3).SequenceEqual("://")) return s;
        var i = 6;
        while (i < s.Length && s[i] is not ('/' or '@') && !Js.IsSpace(s[i])) i++;
        return i > 6 && i < s.Length && s[i] == '@' ? s : "ssh://git@" + s[6..];
    }

    // Whether two runs measured the same way: { comparable, reasons[] }. comparable is null when required context is unrecorded,
    // unless another known difference already establishes that the runs are not comparable.
    public static JsonObject Comparability(JsonNode? before, JsonNode? after, JsonNode? beforeRepository = null, JsonNode? afterRepository = null)
    {
        var (comparable, reasons) = ComparabilityCore(before, after, beforeRepository, afterRepository);
        return new JsonObject { ["comparable"] = Bool(comparable), ["reasons"] = reasons };
    }

    static (bool? Comparable, JsonArray Reasons) ComparabilityCore(JsonNode? before, JsonNode? after, JsonNode? beforeRepository, JsonNode? afterRepository)
    {
        var reasons = new JsonArray();
        void Add(string code, string message) => reasons.Add(Reason(code, message));
        if (RepositoryScopeChanged(beforeRepository, afterRepository)) Add("repository-scope-changed", "The analyzed repository origin or root subtree changed.");
        if (!Tr(before) || !Tr(after))
        {
            bool? missing = reasons.Count > 0 ? false : null;
            Add("context-missing", $"The {(Tr(before) ? "current" : "previous")} run recorded no analysis context (written by an older version); differences cannot be attributed to code changes alone.");
            return (missing, reasons);
        }
        var language = (Before: G(before, "language"), After: G(after, "language"));
        if (!Eq(language.Before, language.After)) Add("language-changed", $"Language changed from {Tpl(language.Before)} to {Tpl(language.After)}.");
        var analyzer = (Before: G(G(before, "analyzer"), "version"), After: G(G(after, "analyzer"), "version"));
        if (!Eq(analyzer.Before, analyzer.After)) Add("analyzer-changed", $"Analyzer version changed from {Tpl(analyzer.Before)} to {Tpl(analyzer.After)}.");
        // The extractor decides what parses and how dependencies resolve: both its parser/runtime (adapter) and its own logic
        // (adapterRevision). A run that recorded no revision cannot be matched to one that did.
        static object? Revision(JsonNode? context) => Nullish(G(context, "adapterRevision")) ? null : G(context, "adapterRevision");
        static string RevisionText(object? revision) => revision is null ? "unrecorded" : Tpl(revision);
        var changes = new List<string>();
        if (!Eq(G(before, "adapter"), G(after, "adapter"))) changes.Add($"Extractor changed from {Tpl(G(before, "adapter"))} to {Tpl(G(after, "adapter"))}.");
        if (!Eq(Revision(before), Revision(after))) changes.Add($"Extraction logic changed from revision {RevisionText(Revision(before))} to {RevisionText(Revision(after))}.");
        if (changes.Count > 0) Add("adapter-changed", string.Join(" ", changes));
        if (!Eq(G(before, "configDigest"), G(after, "configDigest"))) Add("config-changed", "The analysis configuration or module grouping changed (thresholds, include/exclude, roles, boundaries or ignored rules).");
        var bothTs = EqS(language.Before, "ts") && EqS(language.After, "ts");
        if (bothTs && (Tr(G(before, "tsProjects")) || Tr(G(after, "tsProjects"))) && TypescriptProjectsChanged(before!, after!))
            Add("typescript-project-scope-changed", "The TypeScript project ownership, configuration or Program scope changed.");
        if (bothTs && (Tr(G(before, "tsSdks")) || Tr(G(after, "tsSdks"))) && !SameList(SdkIdentities(before), SdkIdentities(after)))
            Add("typescript-sdk-scope-changed", "The selected TypeScript SDK packages or their provenance changed.");
        if (bothTs && CompiledOutputsChanged(G(before, "tsCompiledOutputs"), G(after, "tsCompiledOutputs")))
            Add("typescript-compiled-outputs-changed", "A shared compiled package output changed presence or source correspondence between runs.");
        if (EqS(language.Before, "go") && EqS(language.After, "go"))
        {
            var left = G(before, "goBuildScope");
            var right = G(after, "goBuildScope");
            if (!Tr(left) || !Tr(right)) Add("go-build-scope-missing", "At least one Go run recorded no effective build scope; platform and build-tag selection cannot be compared.");
            else if (!new[] { "goos", "goarch", "cgo", "tests", "tags", "releaseTags", "toolTags" }.All(key => SameJson(G(left, key), G(right, key))))
                Add("go-build-scope-changed", "The effective Go platform, build tags, test or cgo selection changed.");
        }
        if ((EqS(language.Before, "c") || EqS(language.Before, "cpp")) && Eq(language.Before, language.After))
        {
            if (!Tr(G(before, "cppBuildScope")) || !Tr(G(after, "cppBuildScope"))) Add("cpp-build-scope-missing", "At least one C/C++ run lacks its compilation database and parser scope.");
            else if (!SameJson(G(before, "cppBuildScope"), G(after, "cppBuildScope"))) Add("cpp-build-scope-changed", "The C/C++ compilation database, selected commands, parser or sysroot changed.");
        }
        // ponytail: `r in rules` also sees Object.prototype names (e.g. "constructor"); no rule code is one.
        var rulesBefore = G(before, "ruleVersions") as JsonObject ?? [];
        var rulesAfter = G(after, "ruleVersions") as JsonObject ?? [];
        var removed = rulesBefore.Select(p => p.Key).Where(r => !rulesAfter.ContainsKey(r)).ToList();
        var addedRules = rulesAfter.Select(p => p.Key).Where(r => !rulesBefore.ContainsKey(r)).ToList();
        var changedRules = rulesAfter.Select(p => p.Key).Where(r => rulesBefore.ContainsKey(r) && !Eq(rulesBefore[r], rulesAfter[r])).ToList();
        Js.Sort(removed, Cmp); Js.Sort(addedRules, Cmp); Js.Sort(changedRules, Cmp);
        if (removed.Count > 0) Add("rules-removed", $"Rules that ran before did not run now: {string.Join(", ", removed)}.");
        if (addedRules.Count > 0) Add("rules-added", $"Rules ran now that did not before: {string.Join(", ", addedRules)}.");
        if (changedRules.Count > 0) Add("rules-changed", $"Rule logic changed: {string.Join(", ", changedRules)}.");
        const string duplicateRule = "redundancy/duplicate-block";
        if (rulesBefore.ContainsKey(duplicateRule) || rulesAfter.ContainsKey(duplicateRule))
        {
            var left = G(before, "duplicates");
            var right = G(after, "duplicates");
            if (!Tr(left) || !Tr(right)) Add("duplicates-context-missing", "Duplicate detection did not record its engine and coverage in both runs.");
            else
            {
                if (!SameJson(G(left, "engine"), G(right, "engine"))) Add("duplicates-engine-changed", "The duplicate detector version or adapter changed.");
                if (!SameJson(G(left, "settings"), G(right, "settings"))) Add("duplicates-settings-changed", "The effective duplicate detection settings changed.");
                if (!Tr(G(G(left, "coverage"), "complete")) || !Tr(G(G(right, "coverage"), "complete")))
                    Add("duplicates-coverage-incomplete", "At least one duplicate scan omitted selected files or had no eligible input; absence of a clone does not establish a fix.");
                string Paths(object? c, string field) => SortedJson(Items(Or(G(G(c, "coverage"), field))), distinct: false);
                if (Paths(left, "selected") != Paths(right, "selected") || Paths(left, "analyzed") != Paths(right, "analyzed"))
                    Add("duplicates-scope-changed", "The selected or analyzed files for duplicate detection changed.");
            }
        }
        static string Roles(object? c) => Tr(G(c, "excludedRoles")) ? Js.String(Node(G(c, "excludedRoles"))) : "";
        if (Roles(G(before, "coverage")) != Roles(G(after, "coverage"))) Add("scope-changed", "Excluded file roles changed.");
        var beforeParseErrors = Items(Or(G(G(before, "coverage"), "parseErrors"))).ToList();
        var newParseErrors = Items(Or(G(G(after, "coverage"), "parseErrors"))).Where(f => !beforeParseErrors.Any(b => Eq(b, f))).ToList();
        if (newParseErrors.Count > 0)
            Add("parse-errors", $"{newParseErrors.Count} file{(newParseErrors.Count == 1 ? "" : "s")} failed to parse this time: {Join(newParseErrors.Take(5), ", ")}{(newParseErrors.Count > 5 ? ", …" : "")}.");
        foreach (var reason in ExternalComparisonReasons(G(before, "external"), G(after, "external"))) reasons.Add(reason);
        bool? comparable = reasons.Any(r => !EqS(G(r, "code"), "go-build-scope-missing")) ? false : reasons.Count > 0 ? null : true;
        return (comparable, reasons);
    }

    // JSON.stringify([sdk?.version, sdk?.source, sdk?.status, sdk?.packagePath])
    static string TypescriptSdkIdentity(object? sdk) =>
        Js.Stringify(new JsonArray(Arg(G(sdk, "version")), Arg(G(sdk, "source")), Arg(G(sdk, "status")), Arg(G(sdk, "packagePath"))));

    // A new import can consult a new path without any change to the build: only paths that both runs consulted are compared.
    static bool CompiledOutputsChanged(object? before, object? after)
    {
        var previous = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        foreach (var output in Items(before)) previous[Key(G(output, "path"))] = output;
        return Items(after).Any(output => previous.TryGetValue(Key(G(output, "path")), out var old)
            && (!Eq(G(old, "present"), G(output, "present")) || !Eq(G(old, "source"), G(output, "source"))));
    }

    // context.tsSdks?.map(typescriptSdkIdentity).sort(); null stands for undefined.
    // ponytail: a non-array tsSdks reads as undefined (upstream's .map would throw on it).
    static List<string>? SdkIdentities(JsonNode? context)
    {
        if (G(context, "tsSdks") is not JsonArray sdks) return null;
        var list = sdks.Select(s => TypescriptSdkIdentity(s)).ToList();
        Js.SortDefault(list);
        return list;
    }

    sealed record TsProject(object? Options, object? Selection, JsSet<string>? Members);

    static bool TypescriptProjectsChanged(JsonNode before, JsonNode after)
    {
        if (!Tr(G(before, "tsProjects")) || !Tr(G(after, "tsProjects"))) return true;
        static (JsMap<string, string> Files, JsMap<string, TsProject> Projects) Describe(JsonNode context)
        {
            var files = new JsMap<string, string>();
            var projects = new JsMap<string, TsProject>();
            foreach (var project in Items(G(context, "tsProjects")))
            {
                // context.tsSdks?.[project.sdkIndex] || { version: project.sdkVersion }
                object? sdk = G(context, "tsSdks") is JsonArray sdks && G(project, "sdkIndex") is JsonValue index && index.GetValueKind() == JsonValueKind.Number
                    && index.D() is var n && n >= 0 && n < sdks.Count && Math.Floor(n) == n ? sdks[(int)n] : Missing;
                if (!Tr(sdk))
                {
                    var fallback = new JsonObject();
                    Put(fallback, "version", G(project, "sdkVersion"));
                    sdk = fallback;
                }
                var key = Js.Stringify(new JsonArray(Arg(G(project, "config")), TypescriptSdkIdentity(sdk)));
                var members = G(project, "members");
                JsSet<string>? memberSet = null;
                if (Tr(members))
                {
                    memberSet = new JsSet<string>();
                    foreach (var m in Items(members)) memberSet.Add(Key(m));
                }
                projects.Set(key, new TsProject(G(project, "optionsDigest"), G(project, "config") is null ? null : G(project, "selectionDigest"), memberSet));
                var owner = Js.Stringify(new JsonArray(key, Arg(G(project, "optionsDigest"))));
                foreach (var file in Items(G(project, "files"))) files.Set(Key(file), owner);
            }
            return (files, projects);
        }
        var left = Describe(before);
        var right = Describe(after);
        if (left.Files.Entries.Any(e => right.Files.Has(e.Key) && right.Files.Get(e.Key) != e.Value)) return true;
        foreach (var (key, project) in left.Projects.Entries)
        {
            var other = right.Projects.Get(key);
            if (other is null) continue;
            if (!Eq(project.Options, other.Options)) return true;
            var hasSelection = !ReferenceEquals(project.Selection, Missing) && !ReferenceEquals(other.Selection, Missing);
            if (hasSelection && !Eq(project.Selection, other.Selection)) return true;
            if (project.Members is null || other.Members is null) continue;
            // Added or deleted members can change which shared dependencies a Program pulls in, even with the same effective
            // config selection.
            var previousMembers = project.Members.ToList();
            var currentMembers = other.Members.ToList();
            if (hasSelection && (previousMembers.Any(file => !right.Files.Has(file)) || currentMembers.Any(file => !left.Files.Has(file)))) continue;
            if (previousMembers.Any(file => right.Files.Has(file) && !other.Members.Has(file))
                || currentMembers.Any(file => left.Files.Has(file) && !project.Members.Has(file))) return true;
        }
        return false;
    }

    // Source contexts describe how an external report was produced. The changing report bytes are deliberately not an equality key:
    // fixing one warning should produce a different report without making the two scans incomparable.
    static List<JsonObject> ExternalComparisonReasons(object? beforeSources, object? afterSources)
    {
        var previous = new JsMap<string, JsonNode>();
        foreach (var source in Items(beforeSources)) previous.Set(Key(G(source, "id")), source);
        var current = new JsMap<string, JsonNode>();
        foreach (var source in Items(afterSources)) current.Set(Key(G(source, "id")), source);
        var ids = new JsSet<string>();
        foreach (var id in previous.Keys.Concat(current.Keys)) ids.Add(id);
        var sourceIds = ids.ToList();
        Js.Sort(sourceIds, Cmp);
        var reasons = new List<JsonObject>();
        foreach (var sourceId in sourceIds)
        {
            var left = previous.Get(sourceId);
            var right = current.Get(sourceId);
            void Add(string code, string message) => reasons.Add(new JsonObject { ["code"] = code, ["sourceId"] = sourceId, ["message"] = $"{sourceId}: {message}" });
            if (left is null) { Add("external-source-added", "this source was not recorded in the previous analysis."); continue; }
            if (right is null) { Add("external-source-missing", "this source was not imported in the current analysis; its absent findings were not checked."); continue; }
            object? Complete(JsonNode s) => G(G(s, "coverage"), "complete");
            if (!EqS(G(left, "status"), "imported") || !EqS(G(right, "status"), "imported") || EqB(Complete(left), false) || EqB(Complete(right), false))
                Add("external-coverage-incomplete", "at least one report has incomplete coverage; absence of a finding does not establish a fix.");
            else if (!EqB(Complete(left), true) || !EqB(Complete(right), true))
                Add("external-coverage-unknown", "the reports do not both establish complete scan coverage.");
            if (EqS(G(left, "binding"), "changed") || EqS(G(right, "binding"), "changed")) Add("external-binding-changed", "at least one report does not match the captured source.");
            else if (!EqS(G(left, "binding"), "verified") || !EqS(G(right, "binding"), "verified")) Add("external-binding-unverified", "the reports were not both verified against the source they claim to check.");
            if (!Tr(G(left, "tool")) || !Tr(G(right, "tool")) || !Tr(G(left, "toolVersion")) || !Tr(G(right, "toolVersion")))
                Add("external-tool-unknown", "the tool and its version were not recorded in both reports.");
            else if (!Eq(G(left, "tool"), G(right, "tool")) || !Eq(G(left, "toolVersion"), G(right, "toolVersion"))) Add("external-tool-changed", "the tool or its version changed.");
            if (!Tr(G(left, "configDigest")) || !Tr(G(right, "configDigest"))) Add("external-config-unknown", "the effective external rule configuration was not recorded in both reports.");
            else if (!Eq(G(left, "configDigest"), G(right, "configDigest"))) Add("external-config-changed", "the effective external rule configuration changed.");
            if (!Eq(G(left, "severityPolicy"), G(right, "severityPolicy")) || !Eq(G(left, "importSettingsDigest"), G(right, "importSettingsDigest")))
                Add("external-import-settings-changed", "the severity mapping or source import settings changed.");
            else if (!Tr(G(left, "severityPolicy")) || !Tr(G(left, "importSettingsDigest")))
                Add("external-import-settings-unknown", "the severity mapping or source import settings were not recorded.");
            if (!Eq(G(left, "format"), G(right, "format")) || !Eq(G(left, "adapterRevision"), G(right, "adapterRevision")) || !Eq(G(left, "identityRevision"), G(right, "identityRevision")))
                Add("external-adapter-changed", "the report format, import logic or identity algorithm changed.");
            else if (!Ca.IsInteger(Node(G(left, "adapterRevision"))) || !Ca.IsInteger(Node(G(left, "identityRevision"))))
                Add("external-context-missing", "the import logic or identity algorithm version was not recorded.");
            string Paths(JsonNode s) => SortedJson(Items(Or(G(G(s, "coverage"), "files"))), distinct: true);
            if (Paths(left) != Paths(right)) Add("external-scope-changed", "the files selected for the external check changed.");
        }
        return reasons;
    }

    static string? ExternalAbsenceCause(JsonNode diagnostic, JsonNode? analysis, JsonArray reasons)
    {
        if (!Tr(analysis)) return "external-context-missing";
        var source = Items(G(analysis, "external")).FirstOrDefault(entry => Eq(G(entry, "id"), G(G(diagnostic, "external"), "sourceId")));
        if (source is null) return "external-source-missing";
        var reason = reasons.FirstOrDefault(entry => Eq(G(entry, "sourceId"), G(source, "id")));
        return Tr(G(reason, "code")) ? Js.String(Node(G(reason, "code"))) : null;
    }

    static bool ExternalAcceptable(JsonNode diagnostic)
    {
        static bool Sha256(object? value)
        {
            var s = Tr(value) ? Js.String(Node(value)) : "";   // SHA256.test(value || '')
            return s.Length == 64 && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        }
        var binding = G(G(diagnostic, "external"), "binding");
        return Sha256(G(G(diagnostic, "evidenceDigest"), "sha256")) && Sha256(G(G(diagnostic, "external"), "reviewDigest"))
            && (EqS(binding, "verified") || EqS(binding, "unverified"));
    }

    static JsonObject BaselineEntry(JsonNode diagnostic, object? reason)
    {
        var external = G(diagnostic, "external");
        if (Tr(external) && !ExternalAcceptable(diagnostic))
        {
            var subject = new JsonObject();
            Put(subject, "id", G(diagnostic, "id"));
            Put(subject, "sourceId", G(external, "sourceId"));
            throw Ca.Fail("baseline/evidence-unverifiable", "An external finding needs captured source evidence and a current source claim before it can be accepted.",
                subject, null, "regenerate the external report for the current source and import it again", "capture the cited source before reviewing the finding");
        }
        var entry = new JsonObject();
        Put(entry, "id", G(diagnostic, "id"));
        Put(entry, "code", G(diagnostic, "code"));
        Put(entry, "reason", reason);
        var sha256 = G(G(diagnostic, "evidenceDigest"), "sha256");
        if (Tr(sha256)) Put(entry, "sha256", sha256);
        if (Tr(external)) Put(entry, "externalReviewDigest", G(external, "reviewDigest"));
        return entry;
    }

    // A finding counts against a gate unless it is accepted with unchanged evidence.
    public static bool IsOpen(JsonNode? review, string id)
    {
        var finding = G(G(review, "findings"), id);
        return !Tr(review) || !Tr(finding) || !EqS(G(finding, "status"), "accepted");
    }

    // A baseline that accepts every current finding. Reasons of entries that are still current are kept; new entries get `reason`.
    // Stale entries are dropped.
    public static JsonObject BaselineFrom(JsonArray diagnostics, JsonNode? existing = null, string? reason = null)
    {
        var kept = new JsMap<string, JsonNode>();
        foreach (var entry in Items(Or(G(existing, "accepted")))) kept.Set(Key(G(entry, "id")), entry);
        var sorted = diagnostics.Select(d => d!).ToList();
        Js.Sort(sorted, (a, b) => Ca.CompareText(Key(G(a, "id")), Key(G(b, "id"))));
        var accepted = new JsonArray();
        foreach (var d in sorted)
        {
            var keptReason = G(kept.Get(Key(G(d, "id"))), "reason");
            accepted.Add(BaselineEntry(d, Tr(keptReason) ? keptReason : reason is null ? Missing : JsonValue.Create(reason)));
        }
        return new JsonObject { ["schema_version"] = 1, ["accepted"] = accepted };
    }

    // Single-item operations preserve unrelated and stale entries. They perform no filesystem writes and never change the finding's
    // source binding.
    public static JsonObject AcceptFinding(JsonNode? diagnostic, JsonNode? existing = null, string? reason = null)
    {
        if (reason is null || Js.Trim(reason).Length == 0)
        {
            var subject = new JsonObject();
            Put(subject, "id", G(diagnostic, "id"));
            throw Ca.Fail("baseline/reason-required", "Explain why this finding is accepted.", subject, null, "provide a non-empty reason after reviewing the evidence");
        }
        if (!Tr(G(diagnostic, "id")) || !Tr(G(diagnostic, "code")))
            throw Ca.Fail("baseline/finding-invalid", "A finding with a stable id and rule code is required.", null, null, "select a finding from the current analysis");
        if (Tr(existing)) ValidateBaseline(existing);
        var entry = BaselineEntry(diagnostic!, JsonValue.Create(Js.Trim(reason)));
        var accepted = Items(Or(G(existing, "accepted"))).Where(item => !Eq(G(item, "id"), G(diagnostic, "id"))).Select(item => item.DeepClone()).Append(entry).ToList();
        Js.Sort(accepted, (a, b) => Ca.CompareText(Key(G(a, "id")), Key(G(b, "id"))));
        return ValidateBaseline(new JsonObject { ["schema_version"] = 1, ["accepted"] = new JsonArray([.. accepted]) })!.AsObject();
    }

    public static JsonObject RevokeFinding(string? id, JsonNode? existing = null)
    {
        if (id is null || !StableId.IsMatch(id)) throw Ca.Fail("baseline/finding-invalid", "A stable finding id is required.", null, null, "select a current or accepted finding");
        if (Tr(existing)) ValidateBaseline(existing);
        var accepted = Items(Or(G(existing, "accepted"))).Where(entry => !EqS(G(entry, "id"), id)).Select(entry => entry.DeepClone());
        return ValidateBaseline(new JsonObject { ["schema_version"] = 1, ["accepted"] = new JsonArray([.. accepted]) })!.AsObject();
    }

    // ---- analysis.mjs ----------------------------------------------------------------------------------------------------------

    // Counts for receipts and the CLI summary; the full lists are in review.json.
    public static JsonObject ReviewSummary(JsonNode review)
    {
        var baseline = G(review, "baseline");
        var comparison = G(review, "comparison");
        int Count(object? n, string key) => Node(G(n, key))!.AsArray().Count;
        return new JsonObject
        {
            ["baseline"] = !Tr(baseline) ? null : new JsonObject
            {
                ["entries"] = Node(G(baseline, "entries"))?.DeepClone(), ["accepted"] = Count(baseline, "accepted"),
                ["changed"] = Count(baseline, "changed"), ["stale"] = Count(baseline, "stale"),
            },
            ["comparison"] = !Tr(comparison) ? null : new JsonObject
            {
                ["comparable"] = Node(G(comparison, "comparable"))?.DeepClone(), ["new"] = Count(comparison, "new"),
                ["notDetected"] = Count(comparison, "notDetected"), ["fixed"] = Count(comparison, "notDetected"),
                ["evidenceChanged"] = Count(comparison, "evidenceChanged"), ["unchanged"] = Node(G(comparison, "unchanged"))?.DeepClone(),
            },
        };
    }

    // Baseline file → validated document, or null when none was given. `file` is already resolved.
    public static JsonNode? LoadBaseline(string? file) =>
        string.IsNullOrEmpty(file) ? null : ValidateBaseline(Config.ReadJsonInput(file, "analysis --baseline"), file);

    // Publish a complete, validated baseline so a failed write preserves the old one (temp file + rename).
    public static void SaveBaseline(string file, JsonNode document)
    {
        ValidateBaseline(document, file);
        // ponytail: fs.realpathSync resolves every link on the path; this resolves a link at the final component only.
        var target = File.Exists(file) || Directory.Exists(file)
            ? new FileInfo(file).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? Path.GetFullPath(file)
            : Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = $"{target}.next-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))   // flag 'wx'
                stream.Write(new UTF8Encoding(false).GetBytes(Ca.StableJson(document)));
            File.Move(temporary, target, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    // Previous findings.json → document, or null when there is none or it is not a readable findings document (a comparison is
    // optional, never a failure). With `strict` (an explicitly requested comparison), an unreadable or invalid file is an input error:
    // silently comparing with nothing would let a `--new-only` gate pass on a corrupted artifact.
    public static JsonNode? LoadPrevious(string? file, bool strict = false)
    {
        if (strict)
        {
            var doc = Config.ReadJsonInput(file, "check --compare");
            var errors = Schemas.Errors("findings", doc);
            if (errors.Count > 0) throw Ca.Fail("cli/input-invalid", $"{file} is not a findings.json document.",
                new JsonObject { ["option"] = "--compare", ["file"] = file }, new JsonObject { ["errors"] = Schemas.First20(errors) },
                "pass the findings.json written by an earlier analysis run");
            return doc;
        }
        if (string.IsNullOrEmpty(file) || (!File.Exists(file) && !Directory.Exists(file))) return null;
        try
        {
            var doc = DiagramLoader.ParseNode(Config.ReadUtf8(file));
            return Schemas.Errors("findings", doc).Count > 0 ? null : doc;
        }
        catch (Exception) { return null; }
    }

    // ---- JS value semantics over JsonNode --------------------------------------------------------------------------------------

    // `undefined`: an absent key, or a property read through a missing/non-object value (`a?.b`).
    static readonly object Missing = new();

    static object? G(object? node, string key) => node is JsonObject o && o.TryGetPropertyValue(key, out var value) ? value : Missing;
    static JsonNode? Node(object? value) => value as JsonNode;
    static bool Tr(object? value) => value is JsonNode n && n.Truthy();
    // `x || null`
    static object? Or(object? value) => Tr(value) ? value : null;
    // `x ?? fallback` tests this
    static bool Nullish(object? value) => value is null || ReferenceEquals(value, Missing);
    // A value inside an array JSON.stringify prints: undefined becomes null.
    static JsonNode? Arg(object? value) => Node(value)?.DeepClone();
    static void Put(JsonObject target, string key, object? value)
    {
        if (!ReferenceEquals(value, Missing)) target[key] = Node(value)?.DeepClone();
    }
    static string? StrOf(object? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    // `${value}`
    static string Tpl(object? value) => ReferenceEquals(value, Missing) ? "undefined" : Js.String(Node(value));
    // Array.prototype.join: null items print as ''.
    static string Join(IEnumerable<JsonNode?> items, string separator) => string.Join(separator, items.Select(i => i is null ? "" : Js.String(i)));
    static JsonValue? Bool(bool? value) => value is { } b ? JsonValue.Create(b) : null;
    static JsonObject Reason(string code, string message) => new() { ["code"] = code, ["message"] = message };
    static double Cmp(string a, string b) => Ca.CompareText(a, b);

    // ponytail: ids, paths and source ids are strings (schemas); any other value keys by its String() form, which would merge 1 and
    // "1" where a JS Map keeps them apart.
    static string Key(object? value) => StrOf(value) ?? Tpl(value);

    // ponytail: a truthy non-array where upstream spreads or iterates (`[...(x || [])]`) reads as empty here; upstream would throw or
    // spread a string's characters. The schemas rule both out.
    static IEnumerable<JsonNode> Items(object? value) => value is JsonArray a ? a.Select(item => item!) : [];

    // `a === b`: undefined only equals undefined, null only null; primitives by value; objects and arrays by reference.
    static bool Eq(object? a, object? b)
    {
        if (ReferenceEquals(a, Missing) || ReferenceEquals(b, Missing)) return ReferenceEquals(a, b);
        if (a is null || b is null) return a is null && b is null;
        if (a is JsonValue x && b is JsonValue y)
        {
            var kind = x.GetValueKind();
            if (kind != y.GetValueKind()) return false;
            return kind switch
            {
                JsonValueKind.String => x.GetValue<string>() == y.GetValue<string>(),
                JsonValueKind.Number => x.D() == y.D(),
                _ => kind is JsonValueKind.True or JsonValueKind.False,
            };
        }
        return ReferenceEquals(a, b);
    }
    static bool EqS(object? a, string s) => StrOf(a) == s;
    static bool EqB(object? a, bool b) => a is JsonValue v && v.GetValueKind() == (b ? JsonValueKind.True : JsonValueKind.False);

    // JSON.stringify(a) === JSON.stringify(b), where JSON.stringify(undefined) is undefined.
    static bool SameJson(object? a, object? b) =>
        ReferenceEquals(a, Missing) || ReferenceEquals(b, Missing) ? ReferenceEquals(a, b) : Js.Stringify(Node(a)) == Js.Stringify(Node(b));
    static bool SameList(List<string>? a, List<string>? b) => a is null || b is null ? a is null && b is null : a.SequenceEqual(b);

    // JSON.stringify([...(distinct ? new Set(items) : items)].sort(compareText))
    static string SortedJson(IEnumerable<JsonNode> items, bool distinct)
    {
        var list = items.ToList();
        if (distinct) list = list.DistinctBy(i => Js.Stringify(i)).ToList();
        Js.Sort(list, (a, b) => Ca.CompareText(Key(a), Key(b)));
        return Js.Stringify(new JsonArray([.. list.Select(i => i.DeepClone())]));
    }
}
