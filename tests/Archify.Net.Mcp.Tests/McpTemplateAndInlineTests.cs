using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Archify.Net.Cli;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Archify.Net.Mcp.Tests;

// MCP-002: archify_get_template, and documents given in the call instead of as a file. All through a real client, except Scrub.
public sealed class McpTemplateAndInlineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("archify-net-mcp002-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<string> Types => [.. DraftGuide.Types];

    private async Task<(bool Failed, string Text)> CallAsync(McpTestHost host, string tool, Dictionary<string, object?> arguments)
    {
        host.Tools.TempRoot = Path.Combine(_dir, "own temp");
        var result = await host.Client.CallToolAsync(tool, arguments);
        var text = McpTestHost.ExtractSingleText(result);
        Assert.DoesNotContain("archify-mcp-inline-", text, StringComparison.Ordinal);
        if (Directory.Exists(host.Tools.TempRoot)) Assert.Empty(Directory.GetFileSystemEntries(host.Tools.TempRoot));
        return (result.IsError == true, text);
    }

    private async Task<JsonObject> TemplateAsync(McpTestHost host, string type)
    {
        var (failed, text) = await CallAsync(host, "archify_get_template", new() { ["type"] = type });
        Assert.False(failed, text);
        return JsonNode.Parse(text)!["template"]!.AsObject();
    }

    // The calls a template names must be this server's own: upstream calls `output` `outputPath`, and has no archify_finalize here.
    [Fact]
    public async Task Template_NextStepsNameThisServersToolsAndParameters()
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        var tools = (await host.Client.ListToolsAsync()).ToDictionary(tool => tool.Name);
        foreach (var detail in new[] { "minimal", "full" })
        {
            var (failed, text) = await CallAsync(host, "archify_get_template", new() { ["type"] = "workflow", ["detail"] = detail });
            Assert.False(failed, text);
            var reply = JsonNode.Parse(text)!.AsObject();
            Assert.Equal(detail, (string?)reply["detailLevel"]);
            Assert.Equal("nextStep", reply.Last().Key);
            string[] steps = detail == "full" ? ["validate", "render", "finalize"] : ["validate", "render", "finalize", "fullSchema"];
            Assert.Equal(steps, reply["nextStep"]!.AsObject().Select(step => step.Key));
            foreach (var (_, step) in reply["nextStep"]!.AsObject())
            {
                var parameters = tools[(string)step!["tool"]!].JsonSchema.GetProperty("properties");
                Assert.All(step["arguments"]!.AsObject(), argument => Assert.True(parameters.TryGetProperty(argument.Key, out _), argument.Key));
            }
            if (detail == "full") continue;
            Assert.Equal(["ok", "mode", "type", "detailLevel", "examplePath", "template", "textBudgets", "detailGuidance", "authoringTips", "schemaPath", "nextStep"],
                reply.Select(field => field.Key));
            Assert.Equal(2, reply["authoringTips"]!.AsArray().Count);
        }
    }

    private static string Code(string text) => (string)JsonNode.Parse(text)!["diagnostics"]![0]!["code"]!;

    [Theory]
    [MemberData(nameof(Types))]
    public async Task Template_SentBackAsDiagram_PassesShowcase(string type)
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        var template = await TemplateAsync(host, type);
        var (failed, text) = await CallAsync(host, "archify_validate", new() { ["type"] = type, ["diagram"] = template, ["quality"] = "showcase" });
        Assert.False(failed, text);

        // Compact and without a final newline, so that finalize never repairs the temporary file (CandidateRepair.RepairSourceRanges).
        var written = template.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Assert.Equal(Encoding.UTF8.GetByteCount(written), (int)JsonNode.Parse(text)!["candidate"]!["bytes"]!);
        Assert.Equal("(inline)", (string?)JsonNode.Parse(text)!["input"]);
    }

    [Trait("Category", "Browser")]
    [Theory]
    [MemberData(nameof(Types))]
    public async Task Template_Finalized_PassesTheBrowserGate(string type)
    {
        Assert.True(CliServices.Default.HeadlessShell() is not null, "Playwright Chromium is not installed: run `archify install-browser`.");
        await using var host = await McpTestHost.StartAsync(_dir);
        var (failed, text) = await CallAsync(host, "archify_finalize",
            new() { ["type"] = type, ["diagram"] = await TemplateAsync(host, type), ["output"] = "page.html" });
        Assert.False(failed, text);
        Assert.Equal("pass", (string?)JsonNode.Parse(text)!["gates"]!["browser-check"]);
        Assert.True(File.Exists(Path.Combine(_dir, "page.html")));
    }

    [Fact]
    public async Task Template_FullCarriesTheSchemas_AndUnknownValuesAreRefused()
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        var (failed, text) = await CallAsync(host, "archify_get_template", new() { ["type"] = "erd", ["detail"] = "full" });
        Assert.False(failed, text);
        var full = JsonNode.Parse(text)!;
        Assert.NotNull(full["schema"]!["properties"]!["entities"]);
        Assert.NotNull(full["definitions"]);

        (failed, text) = await CallAsync(host, "archify_get_template", new() { ["type"] = "flowchart" });
        Assert.True(failed);
        Assert.Equal("template/type", Code(text));
        Assert.Contains("workflow", text, StringComparison.Ordinal);

        (failed, text) = await CallAsync(host, "archify_get_template", new() { ["type"] = "explainer" });
        Assert.True(failed);
        Assert.Contains("Markdown", text, StringComparison.Ordinal);

        (failed, text) = await CallAsync(host, "archify_get_template", new() { ["type"] = "erd", ["detail"] = "huge" });
        Assert.True(failed);
        Assert.Equal("template/detail", Code(text));
    }

    [Fact]
    public async Task InlineRender_WritesTheSameBytesAsAFile_AndResolvesOutputAgainstCwd()
    {
        var source = Path.Combine(McpTestHost.RepoRoot, "upstream", "examples", "web-app.architecture.json");
        Directory.CreateDirectory(Path.Combine(_dir, "sub"));
        await using var host = await McpTestHost.StartAsync(_dir);
        var (failed, text) = await CallAsync(host, "archify_render", new()
        {
            ["type"] = "architecture", ["diagram"] = JsonNode.Parse(await File.ReadAllTextAsync(source)), ["output"] = "inline.html", ["cwd"] = "sub",
        });
        Assert.False(failed, text);
        Assert.Equal(Path.Combine(_dir, "sub", "inline.html"), text);
        (failed, text) = await CallAsync(host, "archify_render", new() { ["type"] = "architecture", ["input"] = source, ["output"] = "file.html" });
        Assert.False(failed, text);
        Assert.Equal(await File.ReadAllBytesAsync(Path.Combine(_dir, "file.html")), await File.ReadAllBytesAsync(Path.Combine(_dir, "sub", "inline.html")));
    }

    [Fact]
    public async Task DiagramSentAsText_IsParsed_AndAnythingElseIsRefusedWithAReason()
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        Task<(bool Failed, string Text)> Validate(object? diagram) =>
            CallAsync(host, "archify_validate", new() { ["type"] = "tree", ["diagram"] = diagram });
        var (failed, text) = await Validate((await TemplateAsync(host, "tree")).ToJsonString());
        Assert.False(failed, text);
        foreach (var wrong in new object[] { "{ \"a\": ", "[1]", new[] { 1 }, 7 })
        {
            (failed, text) = await Validate(wrong);
            Assert.True(failed);
            Assert.Equal("input/diagram-json", Code(text));
        }

        (failed, text) = await Validate(" ");
        Assert.True(failed);
        Assert.Equal("input/source", Code(text));
    }

    [Fact]
    public async Task InlineFailures_NameNoTemporaryPath()
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        // JSON on stdout, and the plain text archify_render writes to stderr; CallAsync checks the path and the folder.
        var broken = new JsonObject { ["schema_version"] = 1, ["diagram_type"] = "tree" };
        var (failed, text) = await CallAsync(host, "archify_validate", new() { ["type"] = "tree", ["diagram"] = broken });
        Assert.True(failed);
        Assert.Equal("schema/required", Code(text));
        (failed, text) = await CallAsync(host, "archify_render", new() { ["type"] = "tree", ["diagram"] = broken });
        Assert.True(failed);
        Assert.Contains("nodes", text, StringComparison.Ordinal);
        (failed, _) = await CallAsync(host, "archify_finalize", new() { ["type"] = "tree", ["diagram"] = broken, ["output"] = "x.html" });
        Assert.True(failed);

        // A local image resolves beside the draft, which has no folder of its own here.
        (failed, text) = await CallAsync(host, "archify_validate", new()
        {
            ["type"] = "explainer", ["markdown"] = (await DraftAsync()) + "\n\n@image fig.png \"A figure\"\n",
        });
        Assert.True(failed, text);
    }

    private static Task<string> DraftAsync() =>
        File.ReadAllTextAsync(Path.Combine(McpTestHost.RepoRoot, "showcase", "explainer", "first-rental.archify.md"));

    [Fact]
    public async Task InlineMarkdown_FinalizesAnExplainer_ThatCanBePatchedWithItsDraft()
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        var (failed, text) = await CallAsync(host, "archify_validate", new() { ["type"] = "explainer", ["markdown"] = await DraftAsync(), ["quality"] = "standard" });
        Assert.False(failed, text);
        (failed, text) = await CallAsync(host, "archify_finalize",
            new() { ["type"] = "explainer", ["markdown"] = await DraftAsync(), ["output"] = "answer.html", ["quality"] = "standard" });
        Assert.False(failed, text);

        await File.WriteAllTextAsync(Path.Combine(_dir, "panel.md"), "## 合同里必须写清哪些条款？ {#clauses}\n\n只看三条：租金、押金、租期。\n");
        // v3.5.0: the page carries no draft, so a patch needs the draft file beside it.
        Dictionary<string, object?> patch = new() { ["artifact"] = "answer.html", ["panelId"] = "clauses", ["replacement"] = "panel.md", ["output"] = "patched.html", ["quality"] = "standard" };
        (failed, text) = await CallAsync(host, "archify_patch", patch);
        Assert.True(failed, text);
        Assert.Contains("no matching draft file was found next to it", text, StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(_dir, "answer.md"), await DraftAsync());
        (failed, text) = await CallAsync(host, "archify_patch", patch);
        Assert.False(failed, text);
        Assert.Contains("只看三条", await File.ReadAllTextAsync(Path.Combine(_dir, "patched.html")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("archify_validate")]
    [InlineData("archify_render")]
    [InlineData("archify_finalize")]
    public async Task ExactlyOneSource_IsRequired(string tool)
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        Dictionary<string, object?> Arguments(string type, params (string Key, object? Value)[] more)
        {
            var arguments = new Dictionary<string, object?> { ["type"] = type };
            if (tool != "archify_validate") arguments["output"] = "x.html";
            foreach (var (key, value) in more) arguments[key] = value;
            return arguments;
        }

        var diagram = new JsonObject();
        var (failed, text) = await CallAsync(host, tool, Arguments("tree"));
        Assert.True(failed);
        Assert.Equal("input/source", Code(text));
        (failed, text) = await CallAsync(host, tool, Arguments("tree", ("input", " "), ("markdown", "")));
        Assert.True(failed);
        Assert.Equal("input/source", Code(text));
        (failed, text) = await CallAsync(host, tool, Arguments("tree", ("input", "a.json"), ("diagram", diagram)));
        Assert.True(failed);
        Assert.Equal("input/source", Code(text));
        (failed, text) = await CallAsync(host, tool, Arguments("explainer", ("markdown", "# x"), ("diagram", diagram)));
        Assert.True(failed);
        Assert.Equal("input/source", Code(text));
        (failed, text) = await CallAsync(host, tool, Arguments("tree", ("markdown", "# x")));
        Assert.True(failed);
        Assert.Equal("input/markdown-type", Code(text));
        Assert.False(File.Exists(Path.Combine(_dir, "x.html")));
    }

    [Fact]
    public async Task InputSchemas_DeclareTheThreeSourcesOptional()
    {
        await using var host = await McpTestHost.StartAsync(_dir);
        var tools = (await host.Client.ListToolsAsync()).ToDictionary(tool => tool.Name, tool => tool.JsonSchema);
        foreach (var name in new[] { "archify_validate", "archify_render", "archify_finalize" })
        {
            string[] expected = name == "archify_finalize" ? ["output", "type"] : ["type"];
            Assert.Equal(expected, tools[name].GetProperty("required").EnumerateArray().Select(entry => entry.GetString()!).Order(StringComparer.Ordinal));
            // Without a declared object type a client sends the document as text.
            var types = tools[name].GetProperty("properties").GetProperty("diagram").GetProperty("type");
            Assert.Contains("object", types.EnumerateArray().Select(entry => entry.GetString()));
            Assert.Contains("archify_get_template", tools[name].GetProperty("properties").GetProperty("diagram").GetProperty("description").GetString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(@"C:\Users\O'Brien Smith\AppData\Local\Temp\{0}\input.json", "(inline)")]
    [InlineData(@"C:\\Users\\MARTI~1\\Temp\\{0}\\input.md", "(inline)")]
    [InlineData(@"{""stdout"":""{\""input\"":\""C:\\\\Temp\\\\{0}\\\\input.json\""}""}", @"{""stdout"":""{\""input\"":\""(inline)\""}""}")]
    [InlineData(@"wrote C:\a\x.html from C:\Temp\{0}\input.json", @"wrote C:\a\x.html from (inline)")]
    [InlineData(@"open 'C:\Temp\{0}\fig.png'", @"open '(inline)\fig.png'")]
    [InlineData("open '/tmp/{0}/input.md'", "open '(inline)'")]
    [InlineData("See https://example.com/a and /tmp/{0}/input.json", "See https://example.com/a and (inline)")]
    [InlineData(@"See https://example.com/a and C:\Temp\{0}\input.json", "See https://example.com/a and (inline)")]
    [InlineData("(/out/a.html,/tmp/{0}/input.json)", "(/out/a.html,(inline))")]
    [InlineData(@"""failed:\nC:\\Temp\\{0}\\input.json""", @"""failed:\n(inline)""")]
    [InlineData(@"[""archify"",""start"",""C:\\repo"",""--ir"",""C:\\Temp\\{0}\\input.json"",""--quality"",""showcase""]",
        @"[""archify"",""start"",""C:\\repo"",""--quality"",""showcase""]")]
    [InlineData(@"C:\Temp\archify-mcp-inline-notes\input.json", @"C:\Temp\archify-mcp-inline-notes\input.json")]
    public void Scrub_HidesEverySpellingOfTheTemporaryPath(string text, string expected) =>
        Assert.Equal(expected, ArchifyTools.Scrub(text.Replace("{0}", "archify-mcp-inline-" + new string('a', 32), StringComparison.Ordinal)));
}
