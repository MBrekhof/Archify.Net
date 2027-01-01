using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Archify.Net.Cli.Paths;

namespace Archify.Net.Cli.Commands;

static partial class ValidateCommand
{
    // commandValidate (artifact-commands.mjs:284-560 at v3.3.5). `inspect architecture …` arrives here as `[...args, '--layout-json']`
    // named inspect.
    // `prepared` is upstream's ARCHIFY_EXPLAINER_PREPARED for an explainer: the bundle checked against the draft instead of a new one.
    public static int Run(string[] args, CliIo io, string command = "validate", JsonObject? prepared = null)
    {
        var (afterQuality, quality) = Args.Quality(args);
        var (afterRepoRoot, repoRoot) = Args.RepoRoot(afterQuality, io.Cwd);
        var (afterWriting, writingMode) = Args.ExtractExplainerWritingArgs(afterRepoRoot);
        var (options, layoutFormat) = Args.LayoutFormat(afterWriting);
        string[] knownOptions = command == "validate" ? ["--json", "--layout-json", "--with-layout"] : ["--json", "--layout-json"];
        if (options.FirstOrDefault(arg => arg.StartsWith("--", StringComparison.Ordinal) && !knownOptions.Contains(arg)) is { } unknown)
            throw new CliArgumentException($"Unknown {command} option \"{unknown}\".", "cli/unknown-option", new JsonObject { ["option"] = unknown },
                supportedFixes: ["remove the unknown option and retry"]);
        var json = options.Contains("--json");
        var layoutJson = options.Contains("--layout-json");
        var withLayout = options.Contains("--with-layout");
        var rest = options.Where(arg => !knownOptions.Contains(arg)).ToArray();
        if (rest.Length != 2 || rest[0].Length == 0 || rest[1].Length == 0)
            throw new CliArgumentException(Cli.Usage(), "cli/usage", supportedFixes: [$"use: archify {command} <type> <input.json> [options]"]);
        var typeName = rest[0];
        var type = Args.DiagramType(typeName);
        if ((withLayout || layoutJson) && type == DiagramType.Explainer)
        {
            var option = withLayout ? "--with-layout" : "--layout-json";
            throw new CliArgumentException($"{option} is supported for native diagram types; explainer has no layout report.", "cli/unsupported-option",
                new JsonObject { ["command"] = command, ["option"] = option, ["type"] = typeName },
                supportedFixes: withLayout && !layoutJson && json
                    ? ["remove --with-layout for explainer documents"] : ["use validate explainer <input> --json for explainer validation"]);
        }
        // --with-layout adds the --layout-json report to a passing --json verdict (:322-335).
        if (withLayout && (layoutJson || !json))
            throw new CliArgumentException(layoutJson
                    ? "--with-layout adds the layout to the --json verdict; it cannot be combined with --layout-json."
                    : "--with-layout requires --json.", "cli/unsupported-option",
                new JsonObject { ["command"] = command, ["option"] = "--with-layout" },
                supportedFixes: layoutJson
                    ? ["use --json --with-layout for the verdict and layout together", "use --layout-json alone for the layout only"]
                    : ["add --json"]);
        if (layoutFormat is not null && !layoutJson)
            throw new CliArgumentException("--layout-format requires --layout-json.", "cli/unsupported-option",
                new JsonObject { ["command"] = command, ["option"] = "--layout-format" }, supportedFixes: ["add --layout-json"]);
        if (layoutFormat is not null && type is not (DiagramType.Architecture or DiagramType.Workflow))
            throw new CliArgumentException($"--layout-format is currently supported for architecture and workflow; got \"{typeName}\".", "cli/unsupported-option",
                new JsonObject { ["command"] = command, ["option"] = "--layout-format", ["type"] = typeName },
                supportedFixes: [$"use validate {typeName} <input.json> --layout-json without --layout-format"]);

        var explainer = type == DiagramType.Explainer;
        var inputPath = NodePath.Resolve(io.Cwd, rest[1]);
        ArtifactFailure Failure(string error, IReadOnlyList<Diagnostic> diagnostics) =>
            new(command, Cli.InputOrRender(diagnostics), error, Cli.WithInput(diagnostics, inputPath)) { Type = typeName, Input = inputPath };

        // The in-CLI pre-gate (A:7001-7024): bytes parsed without stripping a BOM (an explainer draft prepared instead), then the
        // schema when meta.output is undefined (never for an explainer), otherwise only the authored output path.
        byte[] specification = [];
        JsonObject document;
        JsonObject? bundle = null;
        var authoredOutput = false;
        try
        {
            if (explainer)
            {
                specification = RenderCommand.ReadInput(inputPath);
                bundle = ExplainerInput.Prepare(specification, inputPath, repoRoot, quality, writingMode, prepared);
                document = bundle["document"]!.AsObject();
            }
            else document = RenderCommand.ReadDiagram(inputPath, out specification);
            JsonNode? output = null;
            authoredOutput = document["meta"] is JsonObject meta && meta.TryGetPropertyValue("output", out output);
            if (authoredOutput) OutputPaths.Native.ValidateAuthoredOutputPath(output, io.Cwd);
            else if (!explainer) SchemaValidator.Validate(type, document, new DiagnosticSink());
        }
        catch (ArchifyDiagnosticException error)
        {
            // inputDiagnostic (A:2646-2661): `error` is Node's own message; only the diagnostic prefixes it.
            var message = error.Diagnostics is [{ Code: "input/read" or "input/json-parse" } input] ? input.Evidence["reason"]!.GetValue<string>() : error.Message;
            // An authored-output failure is an OutputPathError, reported with its spread key order (pinned by validate/bad-meta-output-json).
            return Cli.ReportArtifactFailure(io, json, Failure(message, error.Diagnostics) with { SpreadOrdered = authoredOutput ? error.Diagnostics : [] });
        }
        catch (Exception error) when (explainer && error is not (CliArgumentException or CliFailException))
        {
            // An explainer error without diagnostics (Pele's front-matter error, Review Focus 1): inputDiagnostic, stage input.
            return Cli.ReportArtifactFailure(io, json, Failure(error.Message, [ExplainerInput.InputDiagnostic(error, inputPath)]));
        }

        var renderOptions = Args.RenderOptions(quality, repoRoot);
        if (layoutJson)
        {
            // A:7026-7059: the layout report on success; on failure the renderer's own receipt when it has a contract and diagnostics.
            var layoutOutcome = ArchifyNet.Layout(type, document, renderOptions, v2: layoutFormat == "v2");
            if (layoutOutcome.Report is { } report && (layoutOutcome.Ok || report["contract"].Truthy() && report["diagnostics"] is JsonArray))
            {
                if (command == "inspect") report["textBudgets"] = TextBudgets.For(typeName);
                io.Out(Js.Stringify(report, 2));
                return layoutOutcome.Ok ? 0 : 1;
            }
            return Cli.ReportArtifactFailure(io, json, Failure(layoutOutcome.Error!, layoutOutcome.Diagnostics));
        }

        // The render into the owned temporary directory (A:7061-7093), in memory. The explainer page's directory is that directory.
        var page = Path.Join(Path.GetTempPath(), $"archify-validate-{Path.GetRandomFileName().Replace(".", "")[..6]}", $"{typeName}.html");
        string html;
        List<JsonObject> warnings;
        JsonObject? layout = null;
        if (bundle is not null)
        {
            try { html = ExplainerPipeline.Render(bundle, Path.GetDirectoryName(page)); }
            catch (Exception error) when (error is not (CliArgumentException or CliFailException))
            {
                var (message, diagnostics, _) = new DiagnosticSink().RendererFailure(error);
                return Cli.ReportArtifactFailure(io, json, Failure(message, diagnostics));
            }
            warnings = ExplainerInput.Warnings(specification, bundle);
        }
        else
        {
            var result = ArchifyNet.Render(type, document, renderOptions);
            if (result.Error is not null) return Cli.ReportArtifactFailure(io, json, Failure(result.Error, result.Diagnostics));
            html = result.Html;
            layout = result.Layout?.Report;
            // rendererWarnings and specificationLocaleDiagnostics (A:1877-1887): disclosed before the check, kept in the receipt.
            warnings = Cli.SuccessWarnings(type, result);
        }
        foreach (var warning in warnings) io.Err($"archify: {warning.Str("message")}");
        var check = Cli.CheckArtifact(new UTF8Encoding(false).GetBytes(html), page);
        if (!check.Ok) return Cli.ReportArtifactFailure(io, json, CheckFailure(command, typeName, inputPath, check.Report, document));

        // engineeringProfileFromArtifact (A:4394-4397)
        var profileMatch = EngineeringProfile().Match(html);
        var engineeringProfile = profileMatch.Success ? profileMatch.Groups[1].Value : null;
        var composition = check.Report["composition"]!;
        // :484-513: the recorded report must be a successful one of this type with a two-number viewBox.
        if (withLayout && !(layout?["ok"] is JsonValue ok && ok.GetValueKind() == System.Text.Json.JsonValueKind.True
            && layout.Str("diagram_type") == typeName && layout["viewBox"] is JsonArray { Count: 2 }))
        {
            var message = $"The renderer did not record a readable layout report: Expected a successful {typeName} layout report with a viewBox.";
            return Cli.ReportArtifactFailure(io, json, new ArtifactFailure(command, "render", message,
                [new Diagnostic("validate/layout-report-unavailable", Severity.Error, message, new JsonObject { ["type"] = typeName },
                    new JsonObject { ["reason"] = "Error" }, ["run validate <type> <input.json> --layout-json for the layout alone", "report the renderer failure"], null)])
                { Type = typeName, Input = inputPath });
        }
        if (json)
        {
            var sha256 = Convert.ToHexStringLower(SHA256.HashData(specification));   // artifactIdentity
            var resolvedQuality = quality ?? (composition["profile"].Truthy() ? composition["profile"]!.GetValue<string>() : "standard");
            JsonArray arguments = [typeName, inputPath, "<output.html>", "--quality", resolvedQuality];
            if (repoRoot is not null) { arguments.Add("--repo-root"); arguments.Add(repoRoot); }
            arguments.Add("--candidate-sha256");
            arguments.Add(sha256);
            arguments.Add("--json");
            var receipt = new JsonObject
            {
                ["schemaVersion"] = 1, ["ok"] = true, ["command"] = "validate", ["type"] = typeName, ["input"] = inputPath,
                ["candidate"] = new JsonObject { ["path"] = inputPath, ["sha256"] = sha256, ["bytes"] = specification.Length },
                ["candidateFrozen"] = true,
                ["nextAction"] = new JsonObject { ["command"] = "finalize", ["arguments"] = arguments },
                ["checks"] = check.Report["checks"]!.DeepClone(),
                ["composition"] = composition.DeepClone(),
            };
            if (engineeringProfile is not null) receipt["engineeringProfile"] = engineeringProfile;
            if (warnings.Count > 0) receipt["diagnostics"] = new JsonArray([.. warnings]);
            if (withLayout) receipt["layout"] = layout!.DeepClone();
            io.Out(Js.Stringify(receipt, 2));
        }
        else
        {
            var engineering = engineeringProfile is not null ? $"; engineering {engineeringProfile}: pass" : "";
            var summary = composition["summary"]!;
            io.Out($"ok {typeName} {inputPath} ({check.Report["checks"]!.AsArray().Count} artifact checks; composition {composition["profile"]!.GetValue<string>()}: " +
                $"{Js.Num(summary["errors"]!.D())} errors, {Js.Num(summary["warnings"]!.D())} warnings{engineering})");
        }
        return 0;
    }

    // The check stage (A:7111-7132): the checker's report with `file` naming the input (in place of the checked page at key index
    // 1), and its failures classified by checkerDiagnostics.
    internal static ArtifactFailure CheckFailure(string command, string type, string inputPath, JsonObject checker, JsonObject? specification = null)
    {
        if (checker.ContainsKey("file")) checker["file"] = inputPath;
        else checker.Insert(1, "file", inputPath);
        return new(command, "check", "Final artifact check failed.", CheckerDiagnostics.From(checker, Args.DiagramType(type), specification)) { Type = type, Input = inputPath, Checker = checker };
    }

    [GeneratedRegex(@"<svg[^>]*\sdata-engineering-profile=""([^""]+)""")]
    internal static partial Regex EngineeringProfile();
}
