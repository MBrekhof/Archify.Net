using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// `code-analysis prepare`, the parts without an upstream oracle (PORT-042 decisions 3, 4 and 8). Parity is in CodeAnalysisReplayTests.
public class CodeAnalysisPrepareTests
{
    static (int Exit, JsonNode Receipt, string Work) Prepare(Action<JsonObject>? change, params string[] more)
    {
        var work = Directory.CreateTempSubdirectory("archify-prepare-").FullName;
        Directory.CreateDirectory(Path.Join(work, "repo"));
        var facts = CodeAnalysisGoldens.Facts(CodeAnalysisGoldens.Steps("prepare/java-cycle").Single().FactsId!);
        change?.Invoke(facts);
        File.WriteAllText(Path.Join(work, "facts.json"), Ca.StableJson(facts));
        StringWriter stdout = new(), stderr = new();
        var exit = Cli.Run(["code-analysis", "prepare", "repo", "--facts", "facts.json", "--out", "out", .. more], new CliIo(stdout, stderr, work, CliServices.Default));
        Assert.Equal("", stderr.ToString());
        return (exit, DiagramLoader.ParseNode(stdout.ToString())!, work);
    }

    [Theory]
    [InlineData("csharp", "C#", "type initialization order")]
    [InlineData("limsbasic", "LimsBasic", "runtime failure was not assessed")]
    public void A_structural_cycle_reads_like_javas_under_the_languages_own_name(string language, string name, string impact)
    {
        var (exit, receipt, work) = Prepare(facts =>
        {
            facts["repository"]!["language"] = language;
            facts["functions"] = new JsonArray();   // their definition ranges are Java-shaped
        });
        try
        {
            Assert.True(exit == 0, receipt.ToJsonString());
            var page = File.ReadAllText(receipt["html"]!.GetValue<string>());
            const string open = "<script type=\"application/json\" id=\"bauify-analysis\">";
            var start = page.IndexOf(open, StringComparison.Ordinal) + open.Length;
            var payload = DiagramLoader.ParseNode(page[start..page.IndexOf("</script>", start, StringComparison.Ordinal)])!;
            var cycle = payload["findings"]!.AsArray().First(f => f.Str("code") == "coupling/import-cycle")!;
            var markdown = payload["tasks"]![cycle.Str("id")!].Str("markdown")!;
            Assert.Contains($"These {name} files", markdown);
            Assert.Contains(impact, markdown);
            Assert.DoesNotContain("Java", markdown);
            Assert.DoesNotContain("import time", markdown);
        }
        finally { Directory.Delete(work, recursive: true); }
    }

    [Theory]
    [InlineData("cli/not-ported", "PORT-019", "--pr", "1")]
    [InlineData("cli/not-ported", "PORT-039", "--base", "a", "--head", "b")]
    [InlineData("cli/usage", "--language must match", "--language", "py")]
    public void Refuses_what_the_port_cannot_do(string code, string message, params string[] more)
    {
        var (exit, receipt, work) = Prepare(null, more);
        try
        {
            Assert.Equal(2, exit);
            Assert.Equal(code, receipt["diagnostics"]![0].Str("code"));
            Assert.Contains(message, receipt["diagnostics"]![0].Str("message"));
            Assert.False(Path.Exists(Path.Join(work, "out", "analysis")));
        }
        finally { Directory.Delete(work, recursive: true); }
    }
}
