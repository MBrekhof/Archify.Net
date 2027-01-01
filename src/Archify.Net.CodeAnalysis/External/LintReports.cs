using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// One diagnostic of a source tool's report, before paths are mapped into the repository. Locations are the native ones
// ({ path, columnKind, line, … }, or a report's own location object when it names no file).
internal sealed class ReportRecord
{
    public required string Message { get; init; }
    public string? RuleId { get; init; }
    public JsonNode? OriginalSeverity { get; init; }
    public required string Severity { get; init; }
    public bool SeverityDefaulted { get; init; }
    public List<JsonObject> Locations { get; init; } = [];
    public string? HelpUri { get; init; }
    public string? Fingerprint { get; init; }
    public bool FingerprintPartial { get; init; }
    public JsonObject? Origin { get; init; }
    public List<string> Suggestions { get; init; } = [];
    public required string Pointer { get; init; }
}

internal sealed class ReportRun
{
    public string Key { get; init; } = "";
    public required string Tool { get; init; }
    public string? Version { get; init; }
    public List<ReportRecord> Records { get; } = [];
    public List<string> Files { get; } = [];
    public List<(string Path, string Text)> SourceTexts { get; } = [];
    public List<(string Path, string Sha256)> SourceHashes { get; } = [];
    public List<(string Code, string Message)> Notices { get; } = [];
    public int Suppressed { get; set; }
    public bool Incomplete { get; set; }
    public JsonObject? RuleOutcomes { get; set; }

    public void Notice(string code, string message) => Notices.Add((code, message));
}

// import/common.mjs, eslint.mjs, ruff.mjs, github-review.mjs. `x !== undefined` is a key's presence (an explicit null fails
// it); `x != null` and `?.` read an absent key and null alike.
internal static class LintReports
{
    const string FixSupplied = "The source tool supplied a fix; ";

    public static CodeAnalysisException Invalid(string message, string pointer = "/", JsonObject? details = null)
    {
        var evidence = new JsonObject { ["pointer"] = pointer };
        foreach (var (key, value) in details ?? []) evidence[key] = R.Clone(value);
        return Ca.Fail("external/report-invalid", message, null, evidence, "regenerate the report in the configured structured format");
    }

    public static string? SourceSeverity(JsonNode? value)
    {
        if (value is null) return null;
        if (R.IsNumber(value))
            switch (value.D()) { case 2: return "error"; case 1: return "warning"; case 0: return "info"; }
        if (Ca.IsString(value))
            switch (value.GetValue<string>())
            {
                case "error" or "fatal": return "error";
                case "warning" or "warn": return "warning";
                case "info" or "information" or "note" or "none" or "hint": return "info";
            }
        throw Invalid("Unsupported source severity.", "/", new JsonObject { ["value"] = R.Clone(value) });
    }

    public static JsonObject LineLocation(string file, JsonNode? line, JsonNode? column, JsonNode? endLine, JsonNode? endColumn, string columnKind = "utf16CodeUnits")
    {
        var output = new JsonObject { ["path"] = file, ["columnKind"] = columnKind };
        foreach (var (key, value) in new[] { ("line", line), ("column", column), ("endLine", endLine), ("endColumn", endColumn) })
        {
            if (value is null) continue;
            if (!Ca.IsInteger(value) || value.D() < 1) throw Invalid($"Invalid {key}; locations must use positive integer positions.");
            output[key] = value.D();
        }
        return output;
    }

    static string? TruthyString(JsonNode? value) => value.Truthy() && Ca.IsString(value) ? value!.GetValue<string>() : null;
    static JsonNode? Get(JsonNode? node, string key) => node is JsonObject o ? o[key] : null;
    static bool OptionalString(JsonNode node, string key) => node[key] is null || Ca.IsString(node[key]);
    static bool OptionalObject(JsonNode node, string key) => node[key] is null or JsonObject;

    public static List<ReportRun> Eslint(JsonNode? report)
    {
        if ((report is JsonArray ? report : Get(report, "results")) is not JsonArray results) throw Invalid("ESLint input must be a JSON results array or a json-with-metadata object.");
        var rules = R.Path(report, "metadata", "rulesMeta");
        var run = new ReportRun { Tool = "ESLint" };
        for (var fileIndex = 0; fileIndex < results.Count; fileIndex++)
        {
            var pointer = report is JsonArray ? $"/{fileIndex}" : $"/results/{fileIndex}";
            if (results[fileIndex] is not JsonObject result || result.Str("filePath") is not { } file || result["messages"] is not JsonArray messages) throw Invalid("Each ESLint result needs filePath and messages.", pointer);
            run.Files.Add(file);
            if (result.Str("source") is { } source) run.SourceTexts.Add((file, source));
            if (result.ContainsKey("suppressedMessages") && result["suppressedMessages"] is not JsonArray) throw Invalid("ESLint suppressedMessages must be an array.", $"{pointer}/suppressedMessages");
            run.Suppressed += result["suppressedMessages"].AsArrayOrEmpty().Count();
            for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
            {
                var at = $"{pointer}/messages/{messageIndex}";
                if (messages[messageIndex] is not JsonObject message || string.IsNullOrEmpty(message.Str("message"))) throw Invalid("Each ESLint message needs non-empty message text.", at);
                if (!OptionalString(message, "ruleId")) throw Invalid("ESLint ruleId must be a string or null.", at);
                if (message.ContainsKey("suggestions") && (message["suggestions"] is not JsonArray list || list.Any(s => s is not JsonObject))) throw Invalid("ESLint suggestions must be an array of suggestion objects.", at);
                var (text, ruleId, fatal) = (message.Str("message")!, message.Str("ruleId"), message["fatal"].Truthy());
                var severity = fatal ? "error" : SourceSeverity(message["severity"]);
                if (fatal || ruleId is null)
                {
                    run.Incomplete = true;
                    run.Notice("external/tool-diagnostic", $"{file}: {text}");
                }
                var suggestions = message["suggestions"].AsArrayOrEmpty().Select(s => s!["desc"].Truthy() ? s["desc"] : s["messageId"]).Where(Ca.IsString).Select(s => s!.GetValue<string>()).ToList();
                if (message["fix"].Truthy()) suggestions.Add(FixSupplied + "regenerate the original report to inspect and apply it with project checks.");
                run.Records.Add(new()
                {
                    Message = text, RuleId = ruleId, OriginalSeverity = message["severity"], Severity = severity ?? "warning", SeverityDefaulted = severity is null,
                    Locations = [LineLocation(file, message["line"] ?? message["row"], message["column"], message["endLine"], message["endColumn"])],
                    HelpUri = ruleId is null ? null : R.Path(rules, ruleId, "docs").Str("url"),
                    Origin = message.Str("messageId") is { } messageId ? new JsonObject { ["messageId"] = messageId } : null,
                    Suggestions = suggestions, Pointer = at,
                });
            }
        }
        return [run];
    }

    public static List<ReportRun> Ruff(JsonNode? report)
    {
        if (report is not JsonArray items) throw Invalid("Ruff input must be the JSON array produced by ruff check --output-format json.");
        var run = new ReportRun { Tool = "Ruff" };
        for (var index = 0; index < items.Count; index++)
        {
            var pointer = $"/{index}";
            if (items[index] is not JsonObject item || string.IsNullOrEmpty(item.Str("message"))) throw Invalid("Each Ruff diagnostic needs non-empty message text.", pointer);
            if (!OptionalString(item, "filename")) throw Invalid("Ruff filename must be a string or null.", pointer);
            if (!OptionalString(item, "code")) throw Invalid("Ruff code must be a string or null.", pointer);
            if (!OptionalString(item, "name")) throw Invalid("Ruff name must be a string or null.", pointer);
            if (!OptionalObject(item, "location") || !OptionalObject(item, "end_location")) throw Invalid("Ruff locations must be position objects or null.", pointer);
            if (!OptionalObject(item, "fix")) throw Invalid("Ruff fix must be an object or null.", pointer);
            var (message, file) = (item.Str("message")!, TruthyString(item["filename"]));
            var ruleId = TruthyString(item["code"]) ?? TruthyString(item["name"]);
            var severity = SourceSeverity(item["severity"]);
            var notebook = item["cell"] is not null;
            if (file is not null) run.Files.Add(file);
            if (ruleId == "invalid-syntax")
            {
                run.Incomplete = true;
                run.Notice("external/parse-error", $"{file ?? "(no file)"}: {message}");
            }
            JsonObject? origin = null;
            if (notebook)
            {
                run.Incomplete = true;
                run.Notice("external/notebook-location", "Ruff notebook positions are cell coordinates; no JSON-file line evidence is inferred.");
                origin = [];
                foreach (var key in new[] { "cell", "location", "end_location" }) if (item.ContainsKey(key)) origin[key] = R.Clone(item[key]);
            }
            var (start, end) = (item["location"], item["end_location"]);
            run.Records.Add(new()
            {
                Message = message, RuleId = ruleId, OriginalSeverity = item["severity"], Severity = severity ?? "warning", SeverityDefaulted = severity is null,
                Locations = file is null ? [] : [notebook ? new JsonObject { ["path"] = file, ["noSource"] = true }
                    : LineLocation(file, start?["line"] ?? start?["row"], start?["column"], end?["line"] ?? end?["row"], end?["column"], "unicodeCodePoints")],
                HelpUri = item.Str("url"), Origin = origin,
                Suggestions = item["fix"] is { } fix ? [TruthyString(fix["message"]) ?? FixSupplied + "inspect its applicability and verify project behavior."] : [],
                Pointer = pointer,
            });
        }
        return [run];
    }

    // A saved GET /repos/{owner}/{repo}/pulls/{number}/comments response, or { comments, headCommit?, author? }.
    public static List<ReportRun> GithubReview(JsonNode? report, JsonObject source, JsonObject? facts)
    {
        if ((report is JsonArray ? report : Get(report, "comments")) is not JsonArray comments) throw Invalid("GitHub review input must be an exported review-comments array or { comments, headCommit?, author? }.");
        var wrapper = report as JsonObject;
        var prefix = wrapper is null ? "" : "/comments";
        var authorNode = source["author"].Truthy() ? source["author"] : wrapper?["author"].Truthy() == true ? wrapper["author"] : null;
        if (authorNode is not null && !Ca.IsString(authorNode)) throw Invalid("GitHub review author must be a login string.");
        var author = authorNode?.GetValue<string>();
        var head = wrapper?["headCommit"].Truthy() == true ? wrapper["headCommit"] : null;
        var analyzedHead = TruthyString(R.Path(facts, "repository", "baseRevision")) ?? TruthyString(R.Path(facts, "repository", "revision"));
        for (var i = 0; i < comments.Count; i++) if (comments[i] is not JsonObject) throw Invalid("Each GitHub review comment must be an object.", $"{prefix}/{i}");
        var run = new ReportRun { Tool = TruthyString(source["tool"]) ?? author ?? "GitHub review", Incomplete = true };
        run.Notice("external/review-scope", "An exported review-comment list is not proof that every file was reviewed; comments remain source claims.");
        for (var index = 0; index < comments.Count; index++)
        {
            var comment = comments[index]!.AsObject();
            // Discussion replies are context, not additional findings.
            if (comment["in_reply_to_id"] is not null || author is not null && Login(comment) != author) continue;
            var pointer = $"{prefix}/{index}";
            if (!(Ca.IsString(comment["id"]) || R.IsNumber(comment["id"])) || comment.Str("body") is not { } body || Js.Trim(body).Length == 0) throw Invalid("Each review comment needs id and non-empty body.", pointer);

            if (!OptionalString(comment, "path")) throw Invalid("Review comment path must be a string or null.", pointer);
            var path = TruthyString(comment["path"]);
            var current = comment.Str("side") == "RIGHT" && !comment["outdated"].Truthy() && Ca.IsString(head) && head!.GetValue<string>() == analyzedHead
                && comment.Str("commit_id") == analyzedHead && Ca.IsInteger(comment["line"]) && comment["line"]!.D() > 0;
            JsonObject? location = null;
            if (path is not null)
            {
                location = new JsonObject { ["path"] = path, ["noSource"] = !current };
                if (current)
                {
                    var start = comment["start_line"];
                    location["line"] = R.Clone(Ca.IsInteger(start) && start!.D() > 0 && start!.D() <= comment["line"]!.D() ? start : comment["line"]);
                    location["endLine"] = R.Clone(comment["line"]);
                }
                run.Files.Add(path);
            }
            var origin = new JsonObject { ["commentId"] = R.Clone(comment["id"]) };
            if (comment["html_url"].Truthy()) origin["url"] = R.Clone(comment["html_url"]);
            if (Get(comment["user"], "login").Truthy()) origin["author"] = R.Clone(comment["user"]!["login"]);
            foreach (var (name, key) in new[] { ("commit", "commit_id"), ("originalCommit", "original_commit_id"), ("side", "side"), ("line", "line"), ("originalLine", "original_line"), ("startLine", "start_line") })
                origin[name] = R.Clone(comment[key]);
            foreach (var key in new[] { "outdated", "resolved" }) if (comment[key] is { } flag) origin[key] = R.Clone(flag);
            if (head is not null) origin["headCommit"] = R.Clone(head);
            origin["replies"] = R.Arr(comments.Where(c => c!["in_reply_to_id"] is { } to && SourceRange.Same(to, comment["id"])).Select(c =>
            {
                var reply = new JsonObject { ["id"] = R.Clone(c!["id"]), ["body"] = R.Clone(c["body"]), ["author"] = R.Clone(Get(c["user"], "login")), ["url"] = R.Clone(c["html_url"]) };
                foreach (var key in new[] { "id", "body" }) if (!R.Has(c, key)) reply.Remove(key);
                return (JsonNode?)reply;
            }));
            run.Records.Add(new()
            {
                Message = body, Severity = "warning", Locations = location is null ? [] : [location], Pointer = pointer,
                Fingerprint = $"github-comment/v1:{Js.String(comment["id"])}", Origin = origin,
            });
        }
        return [run];
    }

    static string? Login(JsonObject comment) => Get(comment["user"], "login") is { } login && Ca.IsString(login) ? login.GetValue<string>() : null;
}
