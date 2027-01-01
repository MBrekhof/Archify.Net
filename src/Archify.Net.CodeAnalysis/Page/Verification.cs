using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/verification-context.mjs and lib/verification-history.mjs: earlier captures kept next to the analysis, so the page can tell
// whether a finding selected from one of them is still there. Without matchingPreviousPullRequest (PORT-019).
static partial class Verification
{
    const string HistoryName = "verification-history.json", OwnerName = "verification-owner.json";
    const int MaxCaptures = 6, MaxBytes = 4 * 1024 * 1024;

    // Supplemental source is already bound by the evidence and report digests.
    // A category mapping only regroups imported findings: the identity is the one the source has without a mapping.
    public static string TaskAnalysisDigest(JsonObject doc)
    {
        var capture = new JsonObject(doc.Where(p => p.Key != "externalEvidence").Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));
        foreach (var source in (capture["analysis"]?["external"]).AsArrayOrEmpty()) (source as JsonObject)?.Remove("categories");
        foreach (var diagnostic in capture["diagnostics"].AsArrayOrEmpty())
            if (diagnostic?["external"] is JsonObject external && external.Remove("category")) diagnostic["dimension"] = "conventions";
        return Ca.DocumentDigest(capture);
    }

    static bool IsSha(JsonNode? node) => Ca.IsString(node) && node!.GetValue<string>() is { Length: 64 } s && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    static bool Same(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    static JsonObject? Context(JsonObject previous, JsonObject current, JsonObject review)
    {
        JsonNode? before = previous["repository"]?["snapshotId"], after = current["repository"]?["snapshotId"];
        if (review["comparison"] is not JsonObject comparison || !IsSha(before) || !IsSha(after) || !Same(comparison["previousSnapshot"], before)
            || !Same(previous["repository"]!["root"], current["repository"]!["root"])) return null;
        static JsonObject Snapshot(JsonObject doc) => new() { ["snapshotId"] = doc["repository"]!["snapshotId"]!.DeepClone(), ["analysisSha256"] = Ca.DocumentDigest(doc) };
        static Dictionary<string, JsonNode?> Reports(JsonObject doc) =>
            (doc["analysis"]?["external"]).AsArrayOrEmpty().ToDictionary(s => Js.String(s!["id"]), s => s!["reportSha256"]);
        Dictionary<string, JsonNode?> beforeReports = Reports(previous), afterReports = Reports(current);
        var currentIds = current["diagnostics"]!.AsArray().Select(d => Js.String(d!["id"])).ToHashSet();
        var absent = comparison["notDetected"]!.AsArray().ToDictionary(row => Js.String(row!["id"]), row => row!["likelyCause"]);
        var changed = Ca.StringItems(comparison["evidenceChanged"]).Concat(Ca.StringItems(comparison["new"])).ToHashSet();
        return new JsonObject
        {
            ["before"] = Snapshot(previous),
            ["taskAnalysisSha256"] = TaskAnalysisDigest(previous),
            ["after"] = Snapshot(current),
            ["root"] = previous["repository"]!["root"]?.DeepClone(),
            ["configDigest"] = previous["analysis"]?["configDigest"]?.DeepClone(),
            ["comparable"] = comparison["comparable"]?.DeepClone(),
            ["reasons"] = new JsonArray([.. comparison["reasons"]!.AsArray().Select(r => r!["code"]?.DeepClone())]),
            ["newCount"] = comparison["new"]!.AsArray().Count,
            ["selectedFrom"] = new JsonObject(previous["diagnostics"]!.AsArray().DistinctBy(d => Js.String(d!["id"])).Select(d =>
            {
                var id = Js.String(d!["id"]);
                var sourceId = d["external"].Str("sourceId");
                JsonNode? oldReport = beforeReports.GetValueOrDefault(sourceId ?? ""), newReport = afterReports.GetValueOrDefault(sourceId ?? "");
                return KeyValuePair.Create(id, (JsonNode?)new JsonObject
                {
                    ["code"] = d["code"]?.DeepClone(), ["evidence"] = d["evidenceDigest"]?["sha256"]?.DeepClone(),
                    ["claim"] = d["external"]?["reviewDigest"]?.DeepClone(), ["sourceId"] = sourceId,
                    ["outcome"] = absent.ContainsKey(id) ? "not-detected" : changed.Contains(id) || !currentIds.Contains(id) ? "evidence-changed" : "still-detected",
                    ["limitation"] = absent.GetValueOrDefault(id)?.DeepClone(),
                    ["report"] = sourceId is null ? null : !IsSha(oldReport) || !IsSha(newReport) ? "unknown" : Same(oldReport, newReport) ? "same-bytes" : "different-bytes",
                });
            })),
        };
    }

    // PORT-042 decision 6: real path and creation time; upstream adds device and inode, which .NET does not expose. A directory
    // younger than a second stays unattributed, as upstream.
    static string? RepositoryIdentity(string root)
    {
        var resolved = SourceText.RealPath(root) ?? root;
        var created = Directory.GetCreationTimeUtc(resolved);
        if (created.Ticks <= DateTime.UnixEpoch.Ticks || DateTime.UtcNow.AddSeconds(-1) <= created) return null;
        return Ca.Sha256(Js.Stringify(new JsonArray(OperatingSystem.IsWindows() ? resolved.ToLowerInvariant() : resolved, created.Ticks.ToString())));
    }

    static string? Owner(string? dir)
    {
        try { return dir is not null && DiagramLoader.ParseNode(Config.ReadUtf8(Path.Join(dir, OwnerName)))?["identity"] is { } identity && IsSha(identity) ? identity.GetValue<string>() : null; }
        catch (Exception) { return null; }
    }

    public static bool SameRepository(string currentDir, string previousDir) => Owner(currentDir) is { } identity && identity == Owner(previousDir);

    public static List<JsonObject> ReadHistory(string dir)
    {
        try
        {
            var file = new FileInfo(Path.Join(dir, HistoryName));
            if (Owner(dir) is null || !file.Exists || file.Length > MaxBytes || DiagramLoader.ParseNode(Config.ReadUtf8(file.FullName)) is not JsonArray { Count: <= MaxCaptures } history) return [];
            return [.. history.OfType<JsonObject>().Where(capture => Schemas.Errors("findings", capture).Count == 0)];
        }
        catch (Exception) { return []; }
    }

    static bool SameSource(JsonObject capture, JsonObject current)
    {
        static string Kind(JsonObject doc) => doc["repository"].Str("sourceKind") ?? "working-tree";
        return Same(capture["repository"]!["root"], current["repository"]!["root"]) && Kind(capture) == Kind(current);
    }

    // Writes inside the staged run. Unchanged runs occupy one slot, and a failed scan never updates the published history.
    public static List<JsonObject> Retain(string dir, string previousDir, JsonObject? previous, JsonObject current, string root)
    {
        File.WriteAllText(Path.Join(dir, OwnerName), Js.Stringify(new JsonObject { ["identity"] = RepositoryIdentity(root) }));
        if (!SameRepository(dir, previousDir)) return [];
        var history = ReadHistory(previousDir);
        // Keep the earlier byte-exact representative of an existing task identity: checks exported against it must survive
        // supplemental-only edits.
        var prior = previous is null ? null : TaskAnalysisDigest(previous);
        var duplicate = prior is null ? null : history.Find(capture => TaskAnalysisDigest(capture) == prior);
        var saved = new List<JsonObject>();
        var seen = new HashSet<string>();
        var bytes = 2;
        foreach (var capture in (IEnumerable<JsonObject?>)[duplicate ?? previous, previous, .. history])
        {
            if (capture is null || !SameSource(capture, current)) continue;
            var digest = TaskAnalysisDigest(capture);
            if (seen.Contains(digest)) continue;
            var size = Encoding.UTF8.GetByteCount(Js.Stringify(capture)) + 1;
            if (bytes + size > MaxBytes) continue;
            bytes += size;
            saved.Add(capture);
            seen.Add(digest);
            if (saved.Count == MaxCaptures) break;
        }
        if (saved.Count > 0) File.WriteAllText(Path.Join(dir, HistoryName), $"[{string.Join(",", saved.Select(capture => Js.Stringify(capture)))}]");
        return saved;
    }

    // `facts` is read only when there is a capture to compare with.
    public static JsonArray? Contexts(JsonObject? previous, JsonObject current, Func<JsonObject> facts, List<JsonObject> history)
    {
        var captures = history.Append(previous).OfType<JsonObject>().Where(capture => SameSource(capture, current)).DistinctBy(TaskAnalysisDigest).ToList();
        if (captures.Count == 0) return null;
        var files = facts()["files"]!.AsArray().Concat(current["externalEvidence"].AsArrayOrEmpty()).Select(f => Js.String(f!["path"])).ToList();
        var contexts = captures.Select(capture => Context(capture, current,
            Review.ReviewFindings(current["diagnostics"]!.AsArray(), null, capture, current["analysis"], current["repository"], files))).OfType<JsonObject>().ToList();
        return contexts.Count > 0 ? new JsonArray([.. contexts]) : null;
    }

    [GeneratedRegex(@"^TASK-[a-f0-9]{12}\z")] private static partial Regex TaskIdFormat();
    [GeneratedRegex(@"[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]")] private static partial Regex Control();

    // lib/verification.mjs evaluateVerification: what became of a task's findings between the capture it was made from and the current one.
    public static (string? Error, JsonObject? Template, JsonObject? Receipt) Evaluate(JsonArray? contexts, JsonNode? task, JsonNode? reported, bool hasReport)
    {
        if (contexts is null) return ("no-comparison", null, null);
        static bool IsOne(JsonNode? node) => Same(node, JsonValue.Create(1));
        if (task is not JsonObject || !IsOne(task["schema_version"]) || task.Str("kind") != "archify-code-analysis-task" || !TaskIdFormat().IsMatch(task.Str("taskId") ?? "")
            || task["findings"] is not JsonArray { Count: > 0 and <= 100 } findings) return ("invalid-task", null, null);
        var source = task["source"] as JsonObject;
        var matches = contexts.Where(capture => Same(source?["snapshotId"], capture!["before"]!["snapshotId"]) && Same(source?["root"], capture["root"]) && Same(source?["configDigest"], capture["configDigest"])
            && (source?.ContainsKey("analysisSha256") != true || Same(source["analysisSha256"], capture["taskAnalysisSha256"]))).ToList();
        if (matches.Count != 1) return ("wrong-task-snapshot", null, null);
        var context = matches[0]!;

        var comparable = context["comparable"] is JsonValue value && value.TryGetValue<bool>(out var yes) && yes;
        var selected = new JsonArray();
        var ids = new HashSet<string>();
        foreach (var finding in findings)
        {
            if (finding.Str("id") is not { } id || context["selectedFrom"]![id] is not { } old || !ids.Add(id)) return ("wrong-task-findings", null, null);
            if (!Same(finding!["code"], old["code"]) || !Same(finding["evidenceDigest"]?["sha256"], old["evidence"]) || finding["external"].Truthy() != (old["sourceId"] is not null)
                || !Same(finding["external"]?["reviewDigest"], old["claim"]) || !Same(finding["external"]?["sourceId"], old["sourceId"])) return ("wrong-task-findings", null, null);
            var limitation = old["limitation"].Truthy() ? old["limitation"]!.DeepClone() : IsSha(old["evidence"]) ? null : JsonValue.Create("missing-evidence");
            var report = old.Str("report");
            selected.Add(new JsonObject
            {
                ["id"] = id, ["code"] = old["code"]?.DeepClone(), ["sourceId"] = old["sourceId"]?.DeepClone(), ["externalReport"] = report,
                ["outcome"] = !comparable || limitation is not null || report is not (null or "different-bytes") ? "inconclusive" : old["outcome"]!.DeepClone(),
                ["observed"] = old["outcome"]!.DeepClone(), ["limitation"] = limitation,
            });
        }
        if (AiTask.TaskId([.. findings.Select(f => f!.AsObject())]) != task.Str("taskId")) return ("wrong-task-id", null, null);

        JsonObject Identified(string kind)
        {
            return new JsonObject
            {
                ["schema_version"] = 1, ["kind"] = kind, ["taskId"] = task["taskId"]!.DeepClone(), ["findingIds"] = Ca.Strings(ids.Order(StringComparer.Ordinal)),
                ["before"] = context["before"]!.DeepClone(), ["after"] = context["after"]!.DeepClone(),
            };
        }
        var template = Identified("archify-code-analysis-project-checks");
        template["checks"] = new JsonArray(new JsonObject { ["name"] = "Project check", ["status"] = "not-run" });
        var checks = new JsonArray();
        if (hasReport)
        {
            if (reported is not JsonObject || !IsOne(reported["schema_version"]) || reported.Str("kind") != template.Str("kind") || reported["checks"] is not JsonArray { Count: > 0 and <= 40 } rows) return ("invalid-checks", null, null);
            bool SameSide(string key) => Same(reported[key]?["snapshotId"], template[key]!["snapshotId"]) && Same(reported[key]?["analysisSha256"], template[key]!["analysisSha256"]);
            if (!Same(reported["taskId"], template["taskId"]) || !SameSide("before") || !SameSide("after") || !Same(reported["findingIds"], template["findingIds"])) return ("wrong-checks-snapshot", null, null);
            var names = new HashSet<string>();
            foreach (var row in rows)
            {
                var name = Js.Trim(row.Str("name") ?? "");
                if (name.Length is 0 or > 120 || Control().IsMatch(name) || row.Str("status") is not ("passed" or "failed" or "skipped" or "not-run") || !names.Add(name)) return ("invalid-checks", null, null);
                checks.Add(new JsonObject { ["name"] = name, ["status"] = row.Str("status") });
            }
        }
        var receipt = Identified("archify-code-analysis-verification");
        receipt["analysis"] = new JsonObject
        {
            ["comparable"] = context["comparable"]?.DeepClone(), ["reasons"] = context["reasons"]!.DeepClone(), ["newCount"] = comparable ? context["newCount"]?.DeepClone() : null, ["selected"] = selected,
        };
        receipt["projectChecks"] = new JsonObject { ["status"] = hasReport ? "reported-not-independently-verified" : "not-reported", ["checks"] = checks };
        return (null, template, receipt);
    }
}
