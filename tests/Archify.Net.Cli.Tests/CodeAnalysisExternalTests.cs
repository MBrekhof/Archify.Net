using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-041: single functions of the external import against tests/fixtures/code-analysis/units.json (upstream's own functions and
// Node's URL), and what no golden can hold: an absolute path inside the analysed root. The import itself is replayed by
// CodeAnalysisReplayTests (group `external`).
public class CodeAnalysisExternalTests
{
    static readonly JsonObject Units = DiagramLoader.ParseNode(CliTestHost.ReadLf(Path.Combine(CodeAnalysisGoldens.Root, "units.json")))!.AsObject();
    static IEnumerable<JsonNode> Rows(string name) => Units[name]!.AsArray().Select(r => r!);

    // Every row in one fact: a failing table prints all its differences at once.
    static void AssertRows(IEnumerable<(string row, string expected, string actual)> rows)
    {
        var wrong = rows.Where(r => r.expected != r.actual).Select(r => $"{r.row}\n  expected {r.expected}\n  actual   {r.actual}").ToList();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Urls_resolve_as_node() => AssertRows(Rows("urls").Select(r =>
        (Js.Stringify(r["args"]), r.Str("href") ?? "throws", FileUrl.Parse(r["args"]![0]!.GetValue<string>(), r["args"]!.AsArray().ElementAtOrDefault(1)?.GetValue<string>())?.Href ?? "throws")));

    [Fact]
    public void Line_fingerprints_match() => AssertRows(Rows("fingerprints").Select(r => (Js.Stringify(r["text"]), Js.Stringify(r["lines"]),
        Js.Stringify(new JsonObject(LineFingerprints.Of(r.Str("text")!).OrderBy(l => l.Key).Select(l => KeyValuePair.Create(l.Key.ToString(), (JsonNode?)l.Value)))))));

    [Fact]
    public void Sources_decode_as_their_extractor() => AssertRows(Rows("sources").Select(r =>
        ($"{r.Str("file")} {r.Str("base64")}", Js.Stringify(r["text"]), Js.Stringify(SourceText.Decode(Convert.FromBase64String(r.Str("base64")!), r.Str("file")!)))));

    [Fact]
    public void Sarif_formats_accept_the_same_strings() => AssertRows(Rows("formats").Select(r =>
    {
        var (value, run) = (r.Str("value"), new JsonObject { ["tool"] = new JsonObject { ["driver"] = new JsonObject { ["name"] = "x" } } });
        switch (r.Str("format"))
        {
            case "uri": run["tool"]!["driver"]!["informationUri"] = value; break;
            case "uri-reference": run["artifacts"] = new JsonArray(new JsonObject { ["location"] = new JsonObject { ["uri"] = value } }); break;
            default: run["invocations"] = new JsonArray(new JsonObject { ["executionSuccessful"] = true, ["startTimeUtc"] = value }); break;
        }
        var valid = true;
        try { Sarif.Parse(new JsonObject { ["version"] = "2.1.0", ["runs"] = new JsonArray(run) }); } catch (CodeAnalysisException) { valid = false; }
        return ($"{r.Str("format")} {value}", r["valid"]!.ToJsonString(), valid ? "true" : "false");
    }));

    // Round 2 finding 1: `ruleId ||= rule.id` leaves no rule id when the descriptor's id is empty.
    [Fact]
    public void Empty_sarif_rule_id_is_no_rule_id() => Assert.Null(Sarif.Parse(JsonNode.Parse(
        """{"version":"2.1.0","runs":[{"tool":{"driver":{"name":"x","rules":[{"id":""}]}},"results":[{"ruleIndex":0,"message":{"text":"m"}}]}]}"""))[0].Records[0].RuleId);

    // PORT-068: a control character in a report path would reach the terminal, the task text and the page.
    [Theory]
    [InlineData("src/a\u001b[31m.ts"), InlineData("src/a\nb.ts"), InlineData("src/a\u009bb.ts"), InlineData("src/\u007f.ts")]
    [InlineData("file:///C:/r/src/a%1Bb.ts"), InlineData("file:///C:/r/src/a%0Ab.ts"), InlineData("file:///C:/r/src/a%C2%9Bb.ts")]
    public void Paths_with_control_characters_are_refused(string raw)
    {
        var (file, reason) = ExternalImport.RepoPath(raw, ".", new JsonArray(new JsonObject { ["from"] = "C:/r", ["to"] = "." }), Path.GetFullPath(Path.GetTempPath()));
        Assert.Null(file);
        Assert.DoesNotContain(reason!, char.IsControl);
        Assert.Null(ExternalImport.RepoPath("a.ts", "sub\u009b", null, Path.GetFullPath(Path.GetTempPath())).file);
    }

    [Fact]
    public void Absolute_paths_inside_the_root_are_repository_paths()
    {
        var root = Path.GetFullPath(Path.Join(Path.GetTempPath(), "archify-ca-root"));
        Assert.Equal(("src/a.ts", null), ExternalImport.RepoPath(Path.Join(root, "src", "a.ts"), ".", null, root));
        Assert.Equal(("src/a b.ts", null), ExternalImport.RepoPath(new Uri(Path.Join(root, "src", "a b.ts")).AbsoluteUri, "packages/api", null, root));
        Assert.Null(ExternalImport.RepoPath(root + "-other/a.ts", ".", null, root).file);
        Assert.Null(ExternalImport.RepoPath(root, ".", null, root).file);
    }
}
