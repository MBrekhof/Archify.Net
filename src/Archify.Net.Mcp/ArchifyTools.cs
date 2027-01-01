using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Archify.Net.Cli;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Archify.Net.Mcp;

[McpServerToolType]
public sealed partial class ArchifyTools : IDisposable
{
    private const string DiagramDescription =
        "The diagram itself as a JSON object, instead of a file in input. Call archify_get_template first for a valid start.";
    private const string MarkdownDescription =
        "The explainer draft itself as Markdown text, instead of a file in input (type 'explainer' only). It has no folder, so it cannot embed local images, data or diagram files, and neither can a later archify_patch of the page; use input for those. The page does not carry the draft: to patch it later, save this exact text as <page name>.md beside the page.";
    private const string InputDescription =
        "Path to the input JSON specification file, or the explainer draft (.md or .json) (resolved relative to cwd when not absolute). Give exactly one of input, diagram and markdown.";

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _defaultCwd;
    private readonly CliServices _services;

    public ArchifyTools(string? defaultCwd = null, CliServices? services = null)
    {
        _defaultCwd = string.IsNullOrWhiteSpace(defaultCwd)
            ? Directory.GetCurrentDirectory()
            : Path.GetFullPath(defaultCwd);
        _services = services ?? CliServices.Default;
    }

    public string DefaultCwd => _defaultCwd;

    // A test looks for leftovers here; the machine's temp folder also holds those of other running servers.
    internal string TempRoot { get; set; } = Path.GetTempPath();

    [McpServerTool(
        Name = "archify_guide",
        Title = "Archify Scenario Guide",
        ReadOnly = true,
        Idempotent = true,
        Destructive = false,
        OpenWorld = false)]
    [Description("Recommend an Archify diagram type and scenario recipe for a plain-language scenario or question, or list all scenario recipes when query is omitted.")]
    public Task<CallToolResult> GuideAsync(
        [Description("Optional scenario or question in plain language (for example, 'approval gate for leave requests' or 'Show an API request with Redis cache miss'). Omit to list all scenario recipes.")]
        string? query = null,
        [Description("Optional output language: 'en' or 'zh'. When omitted, detected from query or defaults to 'en'.")]
        string? lang = null,
        CancellationToken cancellationToken = default)
    {
        var argv = new List<string> { "guide" };
        if (!string.IsNullOrWhiteSpace(query))
        {
            argv.Add(query.Trim());
        }

        argv.Add("--json");
        if (!string.IsNullOrWhiteSpace(lang))
        {
            argv.Add("--lang");
            argv.Add(lang.Trim());
        }

        return ExecuteCliAsync(argv, cwd: null, cancellationToken);
    }

    [McpServerTool(
        Name = "archify_get_template",
        Title = "Get Archify Diagram Template",
        ReadOnly = true,
        Idempotent = true,
        Destructive = false,
        OpenWorld = false)]
    [Description("Return a valid starting JSON document for a diagram type, with text length budgets, authoring tips and the next calls. Call this before writing diagram JSON.")]
    public CallToolResult GetTemplate(
        [Description("Diagram type: architecture, workflow, sequence, dataflow, lifecycle, erd, tree, class, timeline or waterfall.")]
        string type,
        [Description("'minimal' (default) or 'full', which adds the JSON schema with every field and legal value.")]
        string? detail = null)
    {
        var name = type?.Trim() ?? string.Empty;
        if (DraftGuide.For(name) is not { } guide)
        {
            return CreateErrorResult(BuildErrorJson(
                "template/type",
                name == "explainer"
                    ? "An explainer is a Markdown page and has no template. Templates exist for the diagram types."
                    : $"There is no template for type \"{name}\".",
                ("type", name),
                $"use one of: {string.Join(", ", DraftGuide.Types)}"));
        }

        var level = string.IsNullOrWhiteSpace(detail) ? "minimal" : detail.Trim();
        if (level is not ("minimal" or "full"))
        {
            return CreateErrorResult(BuildErrorJson("template/detail", $"Unknown detail \"{level}\".", ("detail", level), "use minimal or full"));
        }

        return new CallToolResult
        {
            IsError = false,
            Content = [new TextContentBlock { Text = TemplateReply(guide, level == "full").ToJsonString(Relaxed) }],
        };
    }

    // mcp/server.mjs archify_get_template over `guide --draft --json`. The next calls name this server's parameters, and finalize, which
    // is how a page is delivered here.
    static JsonObject TemplateReply(JsonObject guide, bool full)
    {
        var type = guide["type"]!.GetValue<string>();
        JsonObject Call(string tool, params (string Key, string Value)[] arguments) => new()
        {
            ["tool"] = tool,
            ["arguments"] = new JsonObject([KeyValuePair.Create("type", (JsonNode?)type), .. arguments.Select(a => KeyValuePair.Create(a.Key, (JsonNode?)a.Value))]),
        };
        const string authored = "<authored-json>", page = "<output-path>.html";
        var nextStep = new JsonObject
        {
            ["validate"] = Call("archify_validate", ("diagram", authored)),
            ["render"] = Call("archify_render", ("diagram", authored), ("output", page)),
            ["finalize"] = Call("archify_finalize", ("diagram", authored), ("output", page)),
        };
        if (full)
        {
            guide["detailLevel"] = "full";
            guide["nextStep"] = nextStep;
            return guide;
        }
        nextStep["fullSchema"] = Call("archify_get_template", ("detail", "full"));
        return new()
        {
            ["ok"] = true, ["mode"] = "draft", ["type"] = type, ["detailLevel"] = "minimal", ["examplePath"] = guide["examplePath"]!.DeepClone(),
            ["template"] = guide["example"]!.DeepClone(), ["textBudgets"] = guide["textBudgets"]!.DeepClone(), ["detailGuidance"] = guide["detail"]!.DeepClone(),
            ["authoringTips"] = new JsonArray([.. guide["checklist"]!.GetValue<string>().Split("\n\n").Take(2).Select(tip => (JsonNode?)tip)]),
            ["schemaPath"] = guide["schemaPath"]!.DeepClone(), ["nextStep"] = nextStep,
        };
    }

    [McpServerTool(
        Name = "archify_validate",
        Title = "Validate Archify Specification",
        ReadOnly = true,
        Idempotent = true,
        Destructive = false,
        OpenWorld = false)]
    [Description("Validate an Archify JSON specification against schema, layout, and composition rules without writing an HTML file, or emit the resolved layout geometry report when layoutJson is true.")]
    public Task<CallToolResult> ValidateAsync(
        [Description("Diagram type: architecture, workflow, sequence, dataflow, lifecycle, erd, tree, class, timeline, waterfall, or explainer (a one-page answer from a .md or .json draft).")]
        string type,
        [Description(InputDescription)]
        string? input = null,
        [Description(DiagramDescription)]
        JsonNode? diagram = null,
        [Description(MarkdownDescription)]
        string? markdown = null,
        [Description("When true, emit the resolved layout geometry report (--layout-json, every type except explainer) instead of the validation receipt.")]
        bool layoutJson = false,
        [Description("When true, add the layout geometry report to a passing validation receipt as its `layout` key (--with-layout). Not with layoutJson or explainer.")]
        bool withLayout = false,
        [Description("Optional quality profile override: 'standard' or 'showcase'.")]
        string? quality = null,
        [Description("Optional repository root path (--repo-root) for verifying source references.")]
        string? repoRoot = null,
        [Description("Optional explainer writing-check mode: 'warn' (default), 'strict' or 'off'. Pass it only with type 'explainer': the other types refuse it (cli/unsupported-option).")]
        string? writing = null,
        [Description("Optional working directory used to resolve relative paths.")]
        string? cwd = null,
        CancellationToken cancellationToken = default)
    {
        var argv = new List<string> { "validate", type ?? string.Empty, InputSlot, "--json" };
        if (layoutJson)
        {
            argv.Add("--layout-json");
        }

        if (withLayout)
        {
            argv.Add("--with-layout");
        }

        if (!string.IsNullOrWhiteSpace(quality))
        {
            argv.Add("--quality");
            argv.Add(quality.Trim());
        }

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            argv.Add("--repo-root");
            argv.Add(repoRoot.Trim());
        }

        AddWriting(argv, writing);
        return ExecuteWithInputAsync(argv, input, diagram, markdown, cwd, cancellationToken);
    }

    [McpServerTool(
        Name = "archify_render",
        Title = "Render Archify HTML Diagram",
        ReadOnly = false,
        Idempotent = true,
        Destructive = false,
        OpenWorld = false)]
    [Description("Render an Archify JSON specification directly to a standalone interactive HTML file without provenance sidecars or browser gates. Returns the resolved output HTML path written by the CLI.")]
    public Task<CallToolResult> RenderAsync(
        [Description("Diagram type: architecture, workflow, sequence, dataflow, lifecycle, erd, tree, class, timeline, waterfall, or explainer (a one-page answer from a .md or .json draft).")]
        string type,
        [Description(InputDescription)]
        string? input = null,
        [Description(DiagramDescription)]
        JsonNode? diagram = null,
        [Description(MarkdownDescription)]
        string? markdown = null,
        [Description("Optional output HTML file path. When omitted, uses meta.output from the JSON specification or <type>.html.")]
        string? output = null,
        [Description("Optional quality profile override: 'standard' or 'showcase'.")]
        string? quality = null,
        [Description("Optional repository root path (--repo-root) for verifying source references.")]
        string? repoRoot = null,
        [Description("Optional working directory used to resolve relative paths.")]
        string? cwd = null,
        CancellationToken cancellationToken = default)
    {
        var argv = new List<string> { "render", type ?? string.Empty, InputSlot };
        if (!string.IsNullOrWhiteSpace(output))
        {
            argv.Add(output.Trim());
        }

        if (!string.IsNullOrWhiteSpace(quality))
        {
            argv.Add("--quality");
            argv.Add(quality.Trim());
        }

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            argv.Add("--repo-root");
            argv.Add(repoRoot.Trim());
        }

        return ExecuteWithInputAsync(argv, input, diagram, markdown, cwd, cancellationToken);
    }

    [McpServerTool(
        Name = "archify_finalize",
        Title = "Finalize Archify Diagram",
        ReadOnly = false,
        Idempotent = true,
        Destructive = false,
        OpenWorld = false)]
    [Description("Run the complete Archify delivery pipeline (validate, deliver with provenance sidecar, strict artifact check, and headless Chromium browser-check) and return the compact JSON finalize receipt. An explainer runs the browser check only on request (browserCheck).")]
    public Task<CallToolResult> FinalizeAsync(
        [Description("Diagram type: architecture, workflow, sequence, dataflow, lifecycle, erd, tree, class, timeline, waterfall, or explainer (a one-page answer from a .md or .json draft).")]
        string type,
        [Description("Required output HTML file path (resolved relative to cwd when not absolute).")]
        string output,
        [Description(InputDescription)]
        string? input = null,
        [Description(DiagramDescription)]
        JsonNode? diagram = null,
        [Description(MarkdownDescription)]
        string? markdown = null,
        [Description("Optional path for the full finalize receipt JSON (--receipt).")]
        string? receipt = null,
        [Description("Optional directory for browser-check and finalize sidecars (--out-dir).")]
        string? outDir = null,
        [Description("Optional quality profile: 'standard' or 'showcase' (defaults to 'showcase').")]
        string? quality = null,
        [Description("Optional repository root path (--repo-root) for verifying source references.")]
        string? repoRoot = null,
        [Description("Optional expected SHA-256 hex digest of the input candidate file (--candidate-sha256). For a file in input; leave it out with diagram or markdown.")]
        string? candidateSha256 = null,
        [Description("Optional explainer writing-check mode: 'warn' (default), 'strict' or 'off'. Pass it only with type 'explainer': the other types refuse it (cli/unsupported-option).")]
        string? writing = null,
        [Description("For an explainer, also run the headless browser check (--browser-check); an explainer skips it otherwise. The other types always run it.")]
        bool browserCheck = false,
        [Description("Optional working directory used to resolve relative paths.")]
        string? cwd = null,
        CancellationToken cancellationToken = default)
    {
        var argv = new List<string> { "finalize", type ?? string.Empty, InputSlot, output ?? string.Empty, "--json" };
        if (!string.IsNullOrWhiteSpace(receipt))
        {
            argv.Add("--receipt");
            argv.Add(receipt.Trim());
        }

        if (!string.IsNullOrWhiteSpace(outDir))
        {
            argv.Add("--out-dir");
            argv.Add(outDir.Trim());
        }

        if (!string.IsNullOrWhiteSpace(quality))
        {
            argv.Add("--quality");
            argv.Add(quality.Trim());
        }

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            argv.Add("--repo-root");
            argv.Add(repoRoot.Trim());
        }

        if (!string.IsNullOrWhiteSpace(candidateSha256))
        {
            argv.Add("--candidate-sha256");
            argv.Add(candidateSha256.Trim());
        }

        AddWriting(argv, writing);
        if (browserCheck)
        {
            argv.Add("--browser-check");
        }

        return ExecuteWithInputAsync(argv, input, diagram, markdown, cwd, cancellationToken);
    }

    [McpServerTool(
        Name = "archify_patch",
        Title = "Patch Archify Explainer Panel",
        ReadOnly = false,
        Idempotent = true,
        Destructive = false,
        OpenWorld = false)]
    [Description("Replace one panel of a delivered explainer page: the original page is checked, the panel with the given stable id is swapped for the replacement (a Markdown file holding one '##' panel with the same id), and the result is delivered to a new output page. The page does not carry its draft: the draft file must lie in the page's folder or in the folder it was rendered from. The patched draft is saved beside the new page (draft in the receipt), so that page can be patched again. Returns the JSON patch receipt.")]
    public Task<CallToolResult> PatchAsync(
        [Description("Path to the delivered explainer HTML page to patch (resolved relative to cwd when not absolute).")]
        string artifact,
        [Description("Stable id of the panel to replace (the {#id} on its '##' heading).")]
        string panelId,
        [Description("Path to the replacement Markdown file holding one '##' panel with the same id.")]
        string replacement,
        [Description("Output HTML file path for the patched page (resolved relative to cwd when not absolute).")]
        string output,
        [Description("Optional quality profile: 'standard' or 'showcase'.")]
        string? quality = null,
        [Description("Optional repository root path (--repo-root) for verifying source references.")]
        string? repoRoot = null,
        [Description("Optional writing-check mode: 'warn' (default), 'strict' or 'off'.")]
        string? writing = null,
        [Description("Optional working directory used to resolve relative paths.")]
        string? cwd = null,
        CancellationToken cancellationToken = default)
    {
        var argv = new List<string> { "patch", "explainer", artifact ?? string.Empty, panelId ?? string.Empty, replacement ?? string.Empty, output ?? string.Empty, "--json" };
        if (!string.IsNullOrWhiteSpace(quality))
        {
            argv.Add("--quality");
            argv.Add(quality.Trim());
        }

        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            argv.Add("--repo-root");
            argv.Add(repoRoot.Trim());
        }

        AddWriting(argv, writing);
        return ExecuteCliAsync(argv, cwd, cancellationToken);
    }

    private static void AddWriting(List<string> argv, string? writing)
    {
        if (!string.IsNullOrWhiteSpace(writing))
        {
            argv.Add("--writing");
            argv.Add(writing.Trim());
        }
    }

    // argv position 2 of the three commands that read a document: replaced by the input path once it is known.
    private const string InputSlot = "";

    /// <summary>Runs a command on the one source the client gave. An inline document is written to a directory of its own for the
    /// run; Scrub hides that path in the reply.</summary>
    private async Task<CallToolResult> ExecuteWithInputAsync(
        List<string> argv,
        string? input,
        JsonNode? diagram,
        string? markdown,
        string? cwd,
        CancellationToken cancellationToken)
    {
        // Some clients send the object as text; it is then parsed here.
        var diagramText = diagram is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        string?[] given = [string.IsNullOrWhiteSpace(input) ? null : "input", diagram is null || diagramText?.Trim() == "" ? null : "diagram", string.IsNullOrWhiteSpace(markdown) ? null : "markdown"];
        var sources = given.OfType<string>().ToArray();
        if (sources.Length != 1)
        {
            return CreateErrorResult(BuildErrorJson(
                "input/source",
                sources.Length == 0 ? "No document was given." : $"More than one document was given: {string.Join(", ", sources)}.",
                ("given", string.Join(", ", sources)),
                "give exactly one of input (a file path), diagram (a JSON object) and markdown (an explainer draft)"));
        }

        if (sources[0] == "markdown" && argv[1] != "explainer")
        {
            return CreateErrorResult(BuildErrorJson(
                "input/markdown-type",
                $"markdown is for type \"explainer\" only, not \"{argv[1]}\".",
                ("type", argv[1]),
                "pass the diagram as a JSON object in diagram"));
        }

        if (sources[0] == "diagram")
        {
            var reason = "it is another kind of value";
            try
            {
                diagram = diagramText is null ? diagram : JsonNode.Parse(diagramText);
            }
            catch (JsonException error)
            {
                diagram = null;
                reason = error.Message;
            }

            if (diagram is not JsonObject)
            {
                return CreateErrorResult(BuildErrorJson(
                    "input/diagram-json", $"diagram is not a JSON object: {reason}", ("type", argv[1]), "pass the diagram as a JSON object"));
            }
        }

        if (sources[0] == "input")
        {
            argv[2] = input!;
            return await ExecuteCliAsync(argv, cwd, cancellationToken).ConfigureAwait(false);
        }

        var directory = Path.Combine(TempRoot, $"archify-mcp-inline-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(directory);
            argv[2] = Path.Combine(directory, sources[0] == "markdown" ? "input.md" : "input.json");
            // Compact, without a final newline: finalize's repair of source ranges rewrites only a file in upstream's own format, and a
            // repair of this file would be lost.
            await File.WriteAllTextAsync(argv[2], sources[0] == "markdown" ? markdown : diagram!.ToJsonString(Relaxed), cancellationToken).ConfigureAwait(false);
            return await ExecuteCliAsync(argv, cwd, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A leftover in the temp folder must not replace the result.
            }
        }
    }

    // The path of an inline document in a reply: from its drive or temp root, with any number of backslashes per separator (a JSON
    // string, or JSON quoted inside JSON) and in a short or long spelling. Also in the reply of a later archify_patch, whose page
    // remembers its draft. A path starts after a delimiter, or after an escaped line break in a JSON string: the "s:/" of an earlier
    // URL is no drive.
    [GeneratedRegex(@"(?:(?:(?<![A-Za-z0-9_])|(?<=\\[nrt]))[A-Za-z]:[\\/][^"":\r\n]*?|(?:(?<![^\s""'=(,\[])|(?<=\\[nrt]))/(?:[^"":\s,]*/)?)archify-mcp-inline-[0-9a-f]{32}(?:[\\/]+input\.(?:json|md))?")]
    private static partial Regex InlinePath();

    internal static string Scrub(string text) =>
        InlinePath().Replace(text, "(inline)")
            // finalize's codeAnalysisOffer: the command works without the diagram, not with a path that is gone.
            .Replace("\"--ir\",\"(inline)\",", string.Empty, StringComparison.Ordinal);

    internal async Task<CallToolResult> ExecuteCliAsync(
        IReadOnlyList<string> argv,
        string? cwd,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string effectiveCwd;
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            try
            {
                effectiveCwd = Path.GetFullPath(cwd.Trim(), _defaultCwd);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return CreateErrorResult(BuildErrorJson("input/cwd-invalid", ex.Message, ("cwd", cwd)));
            }

            if (File.Exists(effectiveCwd))
            {
                return CreateErrorResult(BuildErrorJson("input/cwd-invalid", $"Working directory is a file, not a directory: {effectiveCwd}", ("cwd", cwd)));
            }

            if (!Directory.Exists(effectiveCwd))
            {
                return CreateErrorResult(BuildErrorJson("input/cwd-invalid", $"Working directory does not exist: {effectiveCwd}", ("cwd", cwd)));
            }
        }
        else
        {
            effectiveCwd = _defaultCwd;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var stdoutBuilder = new StringBuilder();
            var stderrBuilder = new StringBuilder();
            int exitCode;
            await using (var stdout = new StringWriter(stdoutBuilder, CultureInfo.InvariantCulture) { NewLine = "\n" })
            await using (var stderr = new StringWriter(stderrBuilder, CultureInfo.InvariantCulture) { NewLine = "\n" })
            {
                var io = new CliIo(stdout, stderr, effectiveCwd, _services);
                var argsArray = argv.ToArray();
                exitCode = await Task.Run(() => Archify.Net.Cli.Cli.Run(argsArray, io), cancellationToken).ConfigureAwait(false);
            }

            var outText = Scrub(stdoutBuilder.ToString().TrimEnd('\r', '\n'));
            var errText = Scrub(stderrBuilder.ToString().TrimEnd('\r', '\n'));

            if (exitCode == 0)
            {
                return new CallToolResult
                {
                    IsError = false,
                    Content = [new TextContentBlock { Text = outText }],
                };
            }

            var errorPayload = !string.IsNullOrWhiteSpace(outText)
                ? outText
                : (!string.IsNullOrWhiteSpace(errText) ? errText : Scrub($"Command '{string.Join(' ', argv)}' exited with code {exitCode}."));

            return CreateErrorResult(errorPayload);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static CallToolResult CreateErrorResult(string text) =>
        new()
        {
            IsError = true,
            Content = [new TextContentBlock { Text = text }],
        };

    private static string BuildErrorJson(string code, string message, (string Name, string Value) subject, params string[] supportedFixes)
    {
        var diagnostic = new JsonObject
        {
            ["code"] = code, ["severity"] = "error", ["subject"] = new JsonObject { [subject.Name] = subject.Value }, ["message"] = message,
        };
        if (supportedFixes.Length > 0)
        {
            diagnostic["supportedFixes"] = new JsonArray([.. supportedFixes.Select(fix => (JsonNode)fix)]);
        }

        return new JsonObject { ["ok"] = false, ["stage"] = "input", ["error"] = message, ["diagnostics"] = new JsonArray(diagnostic) }.ToJsonString(Relaxed);
    }

    public void Dispose()
    {
        _gate.Dispose();
    }
}
