using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// core/diagnostics.mjs DiagnosticError: every failure is a list of structured diagnostics (code, severity, message, subject,
// evidence, supportedFixes), in that key order.
public sealed class CodeAnalysisException(string message, JsonArray diagnostics) : Exception(message)
{
    public JsonArray Diagnostics { get; } = diagnostics;
}

public static class Ca
{
    // core/diagnostics.mjs fail
    public static CodeAnalysisException Fail(string code, string message, JsonObject? subject = null, JsonObject? evidence = null, params string[] supportedFixes) =>
        new(message, [new JsonObject
        {
            ["code"] = code, ["severity"] = "error", ["message"] = message,
            ["subject"] = subject ?? [], ["evidence"] = evidence ?? [],
            ["supportedFixes"] = new JsonArray([.. supportedFixes.Select(f => (JsonNode?)f)]),
        }]);

    // core/diagnostics.mjs receipt: { schemaVersion: 1, status, ...extra }
    public static JsonObject Receipt(string status, JsonObject extra)
    {
        var receipt = new JsonObject { ["schemaVersion"] = 1, ["status"] = status };
        foreach (var (key, value) in extra.ToList()) { extra.Remove(key); receipt[key] = value; }
        return receipt;
    }

    // lib/snapshot.mjs
    public static string StableJson(JsonNode? value) => Js.Stringify(value, 2) + "\n";
    public static string DocumentDigest(JsonNode? value) => Sha256(StableJson(value));
    public static string FactsSnapshotId(JsonObject facts)
    {
        // `const { snapshotId, ...repository } = facts.repository; documentDigest({ ...facts, repository })`
        var copy = new JsonObject();
        foreach (var (key, value) in facts)
        {
            if (key != "repository") { copy[key] = value?.DeepClone(); continue; }
            var repository = new JsonObject();
            foreach (var (k, v) in value!.AsObject()) if (k != "snapshotId") repository[k] = v?.DeepClone();
            copy[key] = repository;
        }
        return DocumentDigest(copy);
    }

    // lib/snapshot.mjs assertFactsMatch with requireSnapshotId: a saved pair must be one intact capture.
    public static void AssertFactsMatch(JsonObject findings, JsonObject facts, string code)
    {
        JsonNode? reported = findings["repository"], captured = facts["repository"];
        var actual = captured?["snapshotId"];
        var recomputed = actual is null ? null : FactsSnapshotId(facts);
        var metadata = new[] { "root", "revision", "language", "sourceKind", "baseRevision" };
        if (actual is null || recomputed != captured.Str("snapshotId") || !JsonNode.DeepEquals(reported?["snapshotId"], actual)
            || metadata.Any(key => reported is JsonObject r && captured is JsonObject c && r.ContainsKey(key) && c.ContainsKey(key) && !JsonNode.DeepEquals(r[key], c[key])))
            throw Fail(code, "findings.json and raw-facts.json do not describe the same intact source capture.", null,
                new JsonObject { ["findings"] = reported?["snapshotId"]?.DeepClone(), ["facts"] = actual?.DeepClone(), ["recomputed"] = recomputed }, "regenerate both files together and retry");
    }

    // createHash('sha256').update(text): UTF-8, a lone surrogate as U+FFFD (as Node and Encoding.UTF8 both do).
    public static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // a < b ? -1 : a > b ? 1 : 0 over UTF-16 code units
    public static int CompareText(string a, string b) => Math.Sign(string.CompareOrdinal(a, b));

    public static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode?)v)]);
    public static IEnumerable<string> StringItems(JsonNode? array) => array.AsArrayOrEmpty().Select(v => v!.GetValue<string>());
    public static bool IsString(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out _);
    public static bool IsPlainObject(JsonNode? n) => n is JsonObject;
    public static bool IsInteger(JsonNode? n) => n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
        && double.IsFinite(v.D()) && Math.Floor(v.D()) == v.D();
}

// core/glob.mjs: minimal glob → RegExp (**, *, ?, {a,b}); paths are POSIX, repo-relative.
public static class Glob
{
    static readonly Dictionary<string, Regex> Cache = [];

    public static Regex ToRegex(string glob)
    {
        lock (Cache) if (Cache.TryGetValue(glob, out var cached)) return cached;
        var re = new StringBuilder();
        var depth = 0;
        for (var i = 0; i < glob.Length; i++)
        {
            var ch = glob[i];
            if (ch == '*')
            {
                if (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    var slashAfter = i + 2 < glob.Length && glob[i + 2] == '/';
                    re.Append(slashAfter ? "(?:.*/)?" : ".*");
                    i += slashAfter ? 2 : 1;
                }
                else re.Append("[^/]*");
            }
            else if (ch == '?') re.Append("[^/]");
            else if (ch == '{') { depth++; re.Append("(?:"); }
            else if (ch == '}' && depth > 0) { depth--; re.Append(')'); }
            else if (ch == ',' && depth > 0) re.Append('|');
            else if (ch == '\\' && i + 1 < glob.Length) re.Append(Escape(glob[++i]));
            else re.Append(Escape(ch));
        }
        if (depth > 0) throw Ca.Fail("cli/config-invalid", "Unclosed brace in glob pattern.", new JsonObject { ["pattern"] = glob }, null,
            "close the brace in the configured glob pattern");
        // ponytail: JsRegex covers `$` and code-point classes; `.` keeps code-unit semantics (a path never holds a line break).
        var regex = JsRegex.Translate($"^{re}$");
        lock (Cache) Cache[glob] = regex;
        return regex;
    }

    static string Escape(char ch) => ".*?{}+^$()|[]\\".Contains(ch) ? "\\" + ch : ch.ToString();

    public static Func<string, bool> Matcher(IEnumerable<string>? globs)
    {
        var regexps = (globs ?? []).Select(ToRegex).ToList();
        return p => regexps.Any(re => re.IsMatch(p));
    }
}
