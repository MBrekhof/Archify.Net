using System.Text.Json.Nodes;
using Archify.Net.Cli.Commands;
using Archify.Net.CodeAnalysis;
using Microsoft.Playwright;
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
    [InlineData("kotlin", "Kotlin", "class initialization order")]
    [InlineData("COBOL", "COBOL", "runtime failure was not assessed")]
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

    // The page texts of a declared language in Chromium. Screenshots go to prepare-screens/ beside the test.
    [Trait("Category", "Browser")]
    [Theory, InlineData(ColorScheme.Dark), InlineData(ColorScheme.Light)]
    public async Task The_page_names_a_declared_language(ColorScheme scheme)
    {
        Assert.True(DoctorCommand.HeadlessShell() is not null, "Playwright Chromium is not installed: run `archify install-browser`.");
        var config = Path.GetTempFileName();
        File.WriteAllText(config, """{"boundaries":{"layers":{"orders":["**/orders/**"],"billing":["**/billing/**"]},"rules":[{"from":"orders","disallow":["billing"],"reason":"orders stay independent"}]}}""");
        var (exit, receipt, work) = Prepare(facts =>
        {
            facts["repository"]!["language"] = "COBOL";
            facts["functions"] = new JsonArray();
            var missing = facts["imports"]![0]!.DeepClone().AsObject();
            missing.Remove("to");
            (missing["specifier"], missing["resolved"]) = ("MISSING", false);
            facts["imports"]!.AsArray().Add(missing);
            facts["unresolved"]!["unknown"] = facts["unresolved"]!["unknown"]!.GetValue<double>() + 1;
        }, "--config", config);
        try
        {
            Assert.True(exit == 0, receipt.ToJsonString());
            var findings = Config.ReadJsonInput(Path.Join(work, "out", "analysis", "findings.json"), "test")!["diagnostics"]!.AsArray();
            string Id(string code) => findings.First(d => d.Str("code") == code).Str("id")!;
            using var playwright = await Playwright.CreateAsync();
            await using var browser = await playwright.Chromium.LaunchAsync(new() { ExecutablePath = DoctorCommand.HeadlessShell(), Headless = true });
            var page = await browser.NewPageAsync(new() { ColorScheme = scheme, ViewportSize = new() { Width = 1440, Height = 900 } });
            var errors = new List<string>();
            page.PageError += (_, error) => errors.Add(error);
            await page.GotoAsync(new Uri(receipt["html"]!.GetValue<string>()).AbsoluteUri);
            var scope = page.Locator("details.coverage").First;
            var coverage = await scope.TextContentAsync();
            Assert.Contains("Analysis scope · COBOL", coverage);
            Assert.Contains("1 dependency record could not be resolved", coverage);
            if (scheme == ColorScheme.Light) await page.ClickAsync("#btn-theme");
            var screens = Directory.CreateDirectory(Path.Join(AppContext.BaseDirectory, "prepare-screens")).FullName;
            foreach (var (code, text) in new[] { ("architecture/boundary", "· COBOL source dependency"), ("coupling/import-cycle", "· COBOL source dependency · solid") })
            {
                await page.EvaluateAsync("id => { window.__archifyShowFinding(id, 'evidence'); document.querySelectorAll('details').forEach(d => d.open = true); }", Id(code));
                var caption = page.Locator("em", new() { HasText = text }).First;
                await caption.WaitForAsync(new() { Timeout = 10000 });
                Assert.DoesNotContain("Java", await page.Locator("#bauify-reader").InnerTextAsync());   // the files are *.java
                await caption.ScrollIntoViewIfNeededAsync();
                await page.ScreenshotAsync(new() { Path = Path.Join(screens, $"declared-{scheme}-{code[(code.IndexOf('/') + 1)..]}.png"), Animations = ScreenshotAnimations.Disabled });
            }
            Assert.Empty(errors);
        }
        finally { Directory.Delete(work, recursive: true); File.Delete(config); }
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
