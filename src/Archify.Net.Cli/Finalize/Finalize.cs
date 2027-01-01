using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Archify.Net.Cli.Browser;
using Archify.Net.Cli.Commands;
using Archify.Net.Cli.Delivery;
using Archify.Net.Cli.Paths;
using static Archify.Net.Cli.Receipts;

namespace Archify.Net.Cli.Finalize;

// finalize's stage seam (Q2): upstream's runCommand and runBrowserCheck (finalize.mjs:486-497, :820-856). One stage, with the argv
// stageArguments built; the answer is what a child process gives back.
public interface IStageRunner
{
    Task<StageResult> RunAsync(string stage, IReadOnlyList<string> args, StageContext context);
}

// The run a stage belongs to: the cwd and seams of the finalize command, the resolved artifact and --out-dir.
public sealed record StageContext(string Cwd, CliServices Services, string Output, string? OutDir)
{
    // An explainer's prepared bundle, upstream's ARCHIFY_EXPLAINER_PREPARED in each stage's environment (A:5933), passed in memory.
    public JsonObject? Prepared { get; init; }
}

// A child's {status, stdout, stderr}. Error is execFile's error.message, set for a non-zero exit; InProcess marks the browser gate
// run in this process (upstream's `execution: 'in-process'`).
public sealed record StageResult(int Status, string Stdout, string Stderr = "")
{
    public string? Error { get; init; }
    public bool InProcess { get; init; }
}

// The default runner: deliver and check through Cli.Run in this process (D8), browser-check through Task 11's browser gate with the
// browser resolved only now, after deliver and check passed (finalize.mjs:794-856).
public sealed class StageRunner : IStageRunner
{
    public async Task<StageResult> RunAsync(string stage, IReadOnlyList<string> args, StageContext context)
    {
        if (stage == "browser-check") return await BrowserCheck(context);
        var (stdout, stderr) = (new StringWriter(), new StringWriter());
        int status;
        try { status = Cli.Run([.. args], new CliIo(stdout, stderr, context.Cwd, context.Services), context.Prepared); }
        catch (Exception error)
        {
            // a child that crashes: Program.Main prints the stack and exits 1
            stderr.Write(error.ToString().ReplaceLineEndings("\n") + "\n");
            status = 1;
        }
        var err = stderr.ToString();
        return new StageResult(status, stdout.ToString(), err)
        {
            // execFile's `Command failed: <file> <args>\n<stderr>`, the command being ["archify", …args] (D8)
            Error = status == 0 ? null : $"Command failed: {string.Join(" ", ["archify", .. args])}\n{err}",
        };
    }

    static async Task<StageResult> BrowserCheck(StageContext context)
    {
        var browsers = context.Services.BrowserInspectors;
        string? executable;
        try { executable = browsers.ResolveExecutable(); }
        catch (Exception error)
        {
            // A discovery error has no executable to launch: a failed gate, not a missing browser (finalize.mjs:834-848).
            var failure = new JsonObject
            {
                ["schemaVersion"] = 1, ["ok"] = false, ["command"] = "browser-check", ["status"] = "fail", ["evidenceKind"] = "automated-browser",
                ["visualReview"] = "not-requested", ["error"] = error.Message,
                ["diagnostics"] = new JsonArray(BrowserReceipt.Failure("viewer/browser-check-runtime", "browser-check could not discover Chrome.",
                    new JsonObject { ["artifact"] = context.Output }, new JsonObject { ["reason"] = error.Message },
                    ["resolve the reported Chrome discovery error, then rerun browser-check"]).ToJson()),
            };
            var persisted = BrowserEvidence.PersistFailure(context.Output, failure, context.OutDir, "browser-check", capture: false);
            return new StageResult(1, Js.Stringify(persisted.Receipt)) { InProcess = true };
        }
        var (result, _) = await BrowserEvidenceCommand.ExecuteAsync(context.Output, context.OutDir, requireProvenance: true, "browser-check",
            capture: false, new Resolved(browsers, executable));
        return new StageResult(result.ExitCode, Js.Stringify(result.Receipt)) { InProcess = true };
    }

    // `resolveChrome: () => chromePath`: the browser found once, launched by the gate.
    sealed class Resolved(IBrowserInspectorFactory inner, string? executable) : IBrowserInspectorFactory
    {
        public string? ResolveExecutable() => executable;
        public Task<IBrowserInspector> LaunchAsync(string path) => inner.LaunchAsync(path);
    }
}

// The four paths of a delivery that finalize's receipts must not replace (finalize.mjs:530-544).
internal sealed record DeliveryPaths(string Provenance, string Pending, string Lock, string DirectoryLock)
{
    public IEnumerable<string> All => [Provenance, Pending, Lock, DirectoryLock];
}

// runFinalize's options. The defaults are runFinalize's own; the finalize command passes the CLI's delivery paths and provenance
// inspection (A:5814-5828). ReadFile is the read behind every identity and the final provenance read (T:794 patches fs.readFileSync).
internal sealed record FinalizeRequest(string Type, string Input, string Output, string Cwd)
{
    public string Quality { get; init; } = "showcase";
    public string? RepoRoot { get; init; }
    public string? WritingMode { get; init; }
    // --browser-check: only an explainer can leave the browser gate out (finalize.mjs:746).
    public bool BrowserCheck { get; init; }
    // prepareCandidate (finalize-command.mjs:126-135): the explainer's prepared bundle from the candidate bytes read once and its path,
    // run inside the finalize run after the first receipt is written (finalize.mjs:1103-1125).
    public Func<byte[], string, JsonObject>? Prepare { get; init; }
    public string? CandidateSha256 { get; init; }
    public string? OutDir { get; init; }
    public string? ReceiptPath { get; init; }
    public Func<string, DeliveryPaths> DeliveryPaths { get; init; } = FinalizeGate.DefaultDeliveryPaths;
    public Func<string, Provenance>? InspectDelivery { get; init; }
    public Func<string, byte[]> ReadFile { get; init; } = File.ReadAllBytes;
}

internal sealed record FinalizeResult(int ExitCode, JsonObject Receipt, JsonObject Summary);

// An error carrying upstream's finalizeCode and finalizeEvidence (finalize.mjs:733-742).
internal sealed class FinalizeException(string message, string code, JsonObject evidence) : Exception(message)
{
    public string Code { get; } = code;
    public JsonObject Evidence { get; } = evidence;
}

// declaredExplainerInputPaths' diagnostic error: its archifyDiagnostics are reported as they are, not spread as an OutputPathError's.
internal sealed class FinalizeInputsException(ArchifyDiagnosticException inner) : Exception(inner.Message, inner)
{
    public IReadOnlyList<Diagnostic> Diagnostics { get; } = inner.Diagnostics;
}

// UP/bin/finalize.mjs: runFinalize, compactFinalizeReceipt and the receipt paths. Stage receipts are parsed JSON read with JS
// semantics: a missing key is undefined, `===` compares a type and a value, `x || y` and `x ? :` follow JS truthiness. After the cut
// (Q5 D1): receipts are written through DeliveryStore.PublishFile without atomic-output's capture and hard-link checks, and the
// `update` block is gone (D7).
internal static partial class FinalizeGate
{
    public static readonly IReadOnlyList<string> Stages = ["validate", "deliver", "check", "browser-check"];
    static readonly UTF8Encoding Utf8 = new(false);
    static OutputPaths Paths => OutputPaths.Native;

    [GeneratedRegex(@"^\[[^\]]+\]\s*")]
    private static partial Regex DetailCode();

    // Route failures call for a connected-scene repair; size and text failures do not (finalize.mjs:569).
    [GeneratedRegex(@"^(clean-flow/|composition/(proper-crossing|ambiguous-corridor|border-run|container-border-run|excessive-route-detour|route-rhythm|arrowhead-collision))")]
    private static partial Regex RouteDiagnostic();

    // --- JS reads ---

    static JsonNode? P(JsonNode? node, string key) => node is JsonObject o && o.TryGetPropertyValue(key, out var value) ? value : null;
    static bool Has(JsonNode? node, string key) => node is JsonObject o && o.ContainsKey(key);
    static bool IsTrue(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.True;
    static bool Is(JsonNode? node, string text) => Text(node) == text;
    static bool Is(JsonNode? node, double number) => Number(node) == number;
    static bool IsInteger(double value) => double.IsFinite(value) && Math.Floor(value) == value;
    static bool IsSafeInteger(double value) => IsInteger(value) && Math.Abs(value) <= 9007199254740991;

    // `${value}` of a present value
    static string Template(JsonNode? value) => value switch
    {
        null => "null",
        JsonObject => "[object Object]",
        JsonArray array => string.Join(",", array.Select(item => item is null ? "" : Template(item))),
        _ when Text(value) is { } text => text,
        _ when Number(value) is { } number => Js.Num(number),
        _ => IsTrue(value) ? "true" : "false",
    };

    // `${node.key}`: undefined when the key is missing
    static string T(JsonNode? node, string key) => Has(node, key) ? Template(P(node, key)) : "undefined";

    // `{ key: source.key }`: the key only when the source has it (JSON.stringify drops undefined)
    static void CopyIfPresent(JsonObject target, string key, JsonNode? source, string? sourceKey = null)
    {
        if (source is JsonObject o && o.TryGetPropertyValue(sourceKey ?? key, out var value)) target[key] = value?.DeepClone();
    }

    // `{ ...target, ...source }`: a key the target has keeps its place
    static JsonObject Spread(JsonObject target, JsonNode? source)
    {
        if (source is JsonObject o) foreach (var (key, value) in o) target[key] = value?.DeepClone();
        return target;
    }

    static JsonArray Items(IEnumerable<JsonNode?> items) => new([.. items.Select(item => item?.DeepClone())]);

    static string Iso(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    static long Elapsed(long started) => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    // --- receipt validation (finalize.mjs:89-209) ---

    static JsonNode? ParsedReceipt(string stdout)
    {
        var source = Js.Trim(stdout);
        if (source.Length == 0) return null;
        try { return JsonNode.Parse(source); }
        catch (JsonException) { return null; }
    }

    // The candidate is a user file: as with JSON.parse, a duplicate key keeps its last value.
    static JsonNode? ParsedCandidate(byte[] bytes)
    {
        try { return DiagramLoader.ParseNode(Js.Trim(Utf8.GetString(bytes))); }
        catch (JsonException) { return null; }
    }

    static bool ValidIdentity(JsonNode? value) =>
        value is JsonObject && Text(P(value, "sha256")) is { } sha && Sha256Hex().IsMatch(sha) && Number(P(value, "bytes")) is { } bytes && IsSafeInteger(bytes) && bytes >= 0;

    static bool IdentitiesMatch(JsonNode? left, JsonNode? right) =>
        ValidIdentity(left) && ValidIdentity(right) && Text(P(left, "sha256")) == Text(P(right, "sha256")) && Number(P(left, "bytes")) == Number(P(right, "bytes"));

    static bool ValidReceiptId(JsonNode? value) => Text(value) is { } id && UuidV4().IsMatch(id);

    static bool AllChecksPassed(JsonNode? checks) => checks is JsonArray array && array.Count > 0 && array.All(check => check is JsonObject && IsTrue(P(check, "ok")));

    // finalize.mjs codeAnalysisOffer. The command is `archify`, not this process: the MCP server finalizes as well. Nothing can be missing.
    static JsonObject CodeAnalysisOffer(byte[] bytes, string root, string candidate, string quality)
    {
        var doc = DiagramLoader.ParseNode(Encoding.UTF8.GetString(bytes));
        var offer = new JsonObject
        {
            ["action"] = "offer-code-analysis",
            ["reason"] = "Archify’s built-in Architecture Diagnosis adds component findings, a radial star map, and a rotatable 3D view of repository dependencies.",
            ["instruction"] = "Use the referenced pitch once per repository and wait for consent before starting.",
            ["dependencies"] = "installed",
            ["diagramButton"] = P(P(doc, "meta"), "repository").Truthy(),
            ["quality"] = quality,
            ["start"] = new JsonObject { ["argv"] = new JsonArray("archify", "start", root, "--ir", candidate, "--quality", quality) },
        };
        if (P(P(doc, "meta"), "parentHref").Truthy() || P(doc, "components") is JsonArray components && components.Any(c => P(c, "href").Truthy() || P(c, "drilldowns") is JsonArray { Count: > 0 }))
            offer["linkedDiagrams"] = true;
        offer["reference"] = "references/delivery-contract.md#architecture-diagnosis-offer";
        return offer;
    }

    static bool ValidCheckComposition(JsonNode? receipt, string quality)
    {
        var composition = P(receipt, "composition");
        var summary = P(composition, "summary");
        return composition is JsonObject && Is(P(composition, "schemaVersion"), 1) && Is(P(composition, "profile"), quality) && Is(P(composition, "status"), "pass")
            && Is(P(summary, "errors"), 0) && (quality != "showcase" || Is(P(summary, "warnings"), 0));
    }

    static bool ExactViewportCoverage(JsonNode? entries, IReadOnlyList<(int Width, int Height, string? Theme)> viewports, Func<JsonNode, string?, bool> predicate) =>
        entries is JsonArray array && array.Count == viewports.Count && viewports.All(expected =>
        {
            var matching = array.Where(entry => entry is JsonObject && Is(P(entry, "width"), expected.Width) && Is(P(entry, "height"), expected.Height)
                && (expected.Theme is null || Is(P(entry, "requestedTheme"), expected.Theme))).ToList();
            return matching.Count == 1 && predicate(matching[0]!, expected.Theme);
        });

    static bool ValidBrowserEvidence(JsonNode receipt)
    {
        if (Is(P(receipt, "family"), "explainer"))
        {
            // finalize.mjs:156-186 at v3.3.5: each width at 900 in both themes, an entry's requestedTheme || theme as its theme
            int[] widths = [1280, 1440];
            string[] explainerThemes = ["light", "dark"];
            List<(int, int, string?)> viewports = [.. widths.SelectMany(width => explainerThemes.Select(theme => (width, 900, (string?)theme)))];
            static string? ThemeOf(JsonNode? entry) => P(entry, "requestedTheme").Truthy() ? Js.String(P(entry, "requestedTheme")) : P(entry, "theme") is { } t ? Js.String(t) : null;
            bool ViewportGroup(string name, Func<JsonNode, string?, bool> predicate) => Is(P(P(receipt, name), "status"), "pass")
                && P(P(receipt, name), "viewports") is JsonArray entries
                && ExactViewportCoverage(new JsonArray([.. entries.Select(entry =>
                    {
                        var mapped = entry is JsonObject o ? o.DeepClone().AsObject() : [];
                        if (ThemeOf(entry) is { } theme) mapped["requestedTheme"] = theme;
                        else mapped.Remove("requestedTheme");
                        return (JsonNode)mapped;
                    })]), viewports, (entry, theme) => IsTrue(P(entry, "ok")) && predicate(entry, theme));
            bool ThemedObservations(string name, Func<JsonNode, bool> predicate) => Is(P(P(receipt, name), "status"), "pass")
                && P(P(receipt, name), "observations") is JsonArray rows && rows.Count == viewports.Count
                && viewports.All(v => rows.Any(row => Is(P(row, "width"), v.Item1) && Is(P(row, "theme"), v.Item3!) && IsTrue(P(row, "ok")) && predicate(row!)));
            var print = P(P(receipt, "print"), "observations");
            return Is(P(receipt, "viewportPolicy"), "explainer-desktop-v1")
                && ViewportGroup("containment", (_, _) => true)
                && ViewportGroup("readability", (entry, _) => IsTrue(P(entry, "readabilityOk")))
                && ViewportGroup("viewerChrome", (entry, _) => IsTrue(P(entry, "viewerChromeOk")))
                && ViewportGroup("themeStates", (entry, theme) => Is(P(entry, "resolvedTheme"), theme!))
                && new[] { "commonQa", "interactions", "references" }.All(name => ThemedObservations(name, _ => true))
                && ThemedObservations("noJavaScript", row => P(row, "states") is JsonArray states && states.Count == explainerThemes.Length
                    && explainerThemes.All(theme => states.Any(state => Is(P(state, "theme"), theme) && IsTrue(P(state, "ok")))))
                && Is(P(P(receipt, "print"), "status"), "pass") && print is JsonArray rows
                && rows.All(row => IsTrue(P(row, "ok")) && widths.Any(width => Is(P(row, "width"), width)))
                && widths.All(width => rows.Any(row => Is(P(row, "width"), width)));
        }
        var light = BrowserEvidence.VisualCheckViewports.Select(v => (v.Width, v.Height, (string?)null)).ToList();
        var themes = BrowserEvidence.VisualCheckViewports.Select(v => (v.Width, v.Height, (string?)"light"))
            .Concat(BrowserEvidence.CaptureViewports.Select(v => (v.Width, v.Height, (string?)"dark"))).ToList();
        return ExactViewportCoverage(P(P(receipt, "containment"), "viewports"), light, (entry, _) => Is(P(entry, "theme"), "light") && IsTrue(P(entry, "ok")))
            && ExactViewportCoverage(P(P(receipt, "readability"), "viewports"), light,
                (entry, _) => Is(P(entry, "theme"), "light") && IsTrue(P(entry, "ok")) && IsTrue(P(entry, "readabilityOk")))
            && ExactViewportCoverage(P(P(receipt, "viewerChrome"), "viewports"), light,
                (entry, _) => Is(P(entry, "theme"), "light") && IsTrue(P(entry, "ok")) && IsTrue(P(entry, "viewerChromeOk")))
            && ExactViewportCoverage(P(P(receipt, "themeStates"), "viewports"), themes,
                (entry, theme) => IsTrue(P(entry, "ok")) && Is(P(entry, "requestedTheme"), theme!) && Is(P(entry, "resolvedTheme"), theme!));
    }

    static bool ValidDeliveryValidation(JsonNode? receipt, string quality, bool allowShowcaseWarnings)
    {
        var validation = P(receipt, "validation");
        return validation is JsonObject && Number(P(validation, "checkCount")) is { } count && IsInteger(count) && count > 0
            && Number(P(validation, "checksPassed")) == count && Is(P(validation, "compositionStatus"), "pass") && Is(P(validation, "errors"), 0)
            && Is(P(validation, "compositionProfile"), quality) && (quality != "showcase" || allowShowcaseWarnings || Is(P(validation, "warnings"), 0));
    }

    static bool ValidStageReceipt(string stage, JsonNode? receipt, string quality, bool allowShowcaseWarnings = false)
    {
        if (receipt is not JsonObject || !IsTrue(P(receipt, "ok"))) return false;
        if (P(receipt, "status").Truthy() && !Is(P(receipt, "status"), "pass")) return false;
        if (stage == "deliver")
            return Is(P(receipt, "command"), "deliver") && Is(P(receipt, "schemaVersion"), 1) && ValidReceiptId(P(receipt, "receiptId"))
                && P(receipt, "specification") is JsonObject && ValidIdentity(P(receipt, "specification")) && ValidIdentity(P(receipt, "artifact"))
                && ValidDeliveryValidation(receipt, quality, allowShowcaseWarnings);
        if (stage == "check")
            return ValidIdentity(P(receipt, "artifact")) && AllChecksPassed(P(receipt, "checks")) && Is(P(receipt, "provenance"), "current")
                && ValidReceiptId(P(receipt, "deliveryReceiptId")) && ValidCheckComposition(receipt, quality);
        return Is(P(receipt, "command"), "browser-check") && Is(P(receipt, "schemaVersion"), 1) && Is(P(receipt, "status"), "pass")
            && Is(P(receipt, "evidenceKind"), "automated-browser") && ValidIdentity(P(receipt, "artifact")) && Is(P(receipt, "provenance"), "current")
            && ValidReceiptId(P(receipt, "deliveryReceiptId")) && Is(P(P(receipt, "containment"), "status"), "pass")
            && Is(P(P(receipt, "themeStates"), "status"), "pass") && Is(P(P(receipt, "readability"), "status"), "pass")
            && Is(P(P(receipt, "viewerChrome"), "status"), "pass") && ValidBrowserEvidence(receipt);
    }

    static string StageStatus(string stage, int exitCode, JsonNode? receipt, string quality) =>
        exitCode == 2 || Is(P(receipt, "status"), "skipped") ? "skipped" : exitCode == 0 && ValidStageReceipt(stage, receipt, quality) ? "pass" : "fail";

    // --- binding diagnostics (finalize.mjs:211-367) ---

    static JsonObject Diagnostic(string code, string message, JsonObject subject, JsonObject evidence, string fix) => new()
    {
        ["code"] = code, ["severity"] = "error", ["message"] = message, ["subject"] = subject, ["evidence"] = evidence, ["supportedFixes"] = new JsonArray(fix),
    };

    // identityMismatchDiagnostic; a null artifact is undefined (dropped)
    static JsonObject IdentityMismatch(string stage, string output, JsonNode? expected, JsonNode? actual, JsonNode? expectedReceiptId, JsonNode? actualReceiptId)
    {
        var evidence = new JsonObject();
        if (expected is not null) evidence["expectedArtifact"] = expected.DeepClone();
        if (actual is not null) evidence["actualArtifact"] = actual.DeepClone();
        if (expectedReceiptId.Truthy()) evidence["expectedDeliveryReceiptId"] = expectedReceiptId!.DeepClone();
        if (actualReceiptId.Truthy()) evidence["actualDeliveryReceiptId"] = actualReceiptId!.DeepClone();
        return Diagnostic("finalize/artifact-binding-mismatch", $"The {stage} receipt does not prove the artifact delivered by this finalize run.",
            new JsonObject { ["stage"] = stage, ["artifact"] = output }, evidence,
            "finish other delivery attempts for this output, then rerun finalize from the frozen candidate");
    }

    static List<JsonNode?> ShowcaseWarningDiagnostics(JsonNode receipt)
    {
        var issues = P(P(receipt, "validation"), "compositionIssues");
        var warnings = Number(P(P(receipt, "validation"), "warnings"))!.Value;
        if (issues is not JsonArray list || list.Count != warnings || !list.All(issue => issue is JsonObject && Is(P(issue, "severity"), "warning")
                && Text(P(issue, "code")) is { } code && code.StartsWith("composition/", StringComparison.Ordinal)
                && Text(P(issue, "detail")) is { } detail && Js.Trim(detail).Length > 0))
        {
            return [Diagnostic("finalize/showcase-warnings",
                $"Showcase delivery reported {Js.Num(warnings)} composition warning(s), but did not provide matching issue details.",
                new JsonObject { ["stage"] = "deliver", ["check"] = "composition" },
                new JsonObject { ["warnings"] = warnings, ["reportedIssues"] = issues is JsonArray array ? array.Count : null },
                "run validate on the frozen candidate to inspect the composition warnings, repair them, then rerun finalize")];
        }
        return [.. list.Select(issue =>
        {
            var code = Text(P(issue, "code"))!;
            var evidence = new JsonObject { ["reportedSeverity"] = P(issue, "severity")!.DeepClone() };
            foreach (var (key, value) in issue!.AsObject())
                if (key is not ("code" or "severity" or "detail")) evidence[key] = value?.DeepClone();
            var subject = new JsonObject { ["stage"] = "deliver", ["check"] = "composition" };
            if (P(issue, "nodeId").Truthy()) subject["nodeId"] = P(issue, "nodeId")!.DeepClone();
            return (JsonNode?)Diagnostic(code, $"Showcase delivery reported {code}; zero warnings are required.", subject, evidence,
                DetailCode().Replace(Text(P(issue, "detail"))!, "", 1));
        })];
    }

    static JsonObject? StageBindingDiagnostic(string stage, JsonNode? receipt, JsonNode? expectedArtifact, JsonNode? expectedReceiptId, string output,
        JsonObject specification, string type, JsonNode? deliveryValidation, Func<string, JsonObject> identity, JsonObject? expectedExplainer)
    {
        if (stage == "deliver")
        {
            if (!Is(P(receipt, "type"), type))
            {
                var evidence = new JsonObject { ["expectedType"] = type };
                CopyIfPresent(evidence, "actualType", receipt, "type");
                return Diagnostic("finalize/delivery-type-mismatch", "The delivery command reported a different diagram type than finalize requested.",
                    new JsonObject { ["stage"] = "deliver", ["artifact"] = output }, evidence,
                    "rerun finalize with a delivery command for the requested diagram type");
            }
            // the receipt must echo the frozen input spelling (finalize.mjs:307-324)
            if (!JsonNode.DeepEquals(P(receipt, "input"), specification["path"]) || !Has(receipt, "input") || !IdentitiesMatch(P(receipt, "specification"), specification))
            {
                var evidence = new JsonObject { ["expectedInput"] = specification["path"]!.DeepClone() };
                CopyIfPresent(evidence, "actualInput", receipt, "input");
                CopyIfPresent(evidence, "expectedSha256", specification, "sha256");
                CopyIfPresent(evidence, "actualSha256", P(receipt, "specification"), "sha256");
                CopyIfPresent(evidence, "expectedBytes", specification, "bytes");
                CopyIfPresent(evidence, "actualBytes", P(receipt, "specification"), "bytes");
                return Diagnostic("finalize/candidate-changed-during-delivery", "The delivery command froze a different candidate than finalize started with.",
                    new JsonObject { ["stage"] = "validate", ["candidate"] = specification["path"]!.DeepClone() }, evidence,
                    "restore the frozen candidate and rerun finalize");
            }
            // the receipt must name the bundle and dependencies finalize prepared (finalize.mjs:325-338 at v3.3.5)
            if (expectedExplainer is not null && !JsonNode.DeepEquals(P(receipt, "explainer"), expectedExplainer))
            {
                var evidence = new JsonObject { ["expectedDigest"] = expectedExplainer["preparedSha256"]?.DeepClone() };
                CopyIfPresent(evidence, "actualDigest", P(receipt, "explainer"), "preparedSha256");
                evidence["dependenciesMatch"] = JsonNode.DeepEquals(P(P(receipt, "explainer"), "dependencies"), expectedExplainer["dependencies"]);
                return Diagnostic("finalize/prepared-evidence-mismatch",
                    "The delivery receipt does not identify the Explainer bundle and dependencies that finalize prepared.",
                    new JsonObject { ["stage"] = stage, ["candidate"] = specification["path"]!.DeepClone() }, evidence, "prepare the current draft and rerun finalize");
            }
            if (Text(P(receipt, "output")) is not { Length: > 0 } recorded || !Paths.PathsAlias(recorded, output) || !IdentitiesMatch(P(receipt, "artifact"), identity(output)))
                return IdentityMismatch(stage, output, P(receipt, "artifact"), identity(output), P(receipt, "receiptId"), null);
            return null;
        }
        if (stage == "browser-check" && (type == "explainer") != Is(P(receipt, "family"), "explainer"))
        {
            var evidence = new JsonObject { ["expectedType"] = type };
            CopyIfPresent(evidence, "actualFamily", receipt, "family");
            return Diagnostic("finalize/browser-family-mismatch", "Browser evidence covers a different artifact family.",
                new JsonObject { ["stage"] = stage, ["artifact"] = output }, evidence, "Rerun browser-check for the delivered artifact.");
        }
        var checks = P(receipt, "checks") as JsonArray;
        if (stage == "check" && Number(P(deliveryValidation, "checkCount")) != checks!.Count)
        {
            var evidence = new JsonObject();
            CopyIfPresent(evidence, "deliveryCheckCount", deliveryValidation, "checkCount");
            evidence["checkerCheckCount"] = checks.Count;
            return Diagnostic("finalize/delivery-validation-mismatch",
                "The delivery validation count does not match the complete checker receipt for the delivered artifact.",
                new JsonObject { ["stage"] = "check", ["artifact"] = output }, evidence,
                "restore the complete delivery validation receipt and rerun finalize from the frozen candidate");
        }
        var path = stage == "check" ? Text(P(receipt, "file")) : Text(P(P(receipt, "artifact"), "path"));
        if (path is null || !Paths.PathsAlias(path, output) || !IdentitiesMatch(P(receipt, "artifact"), expectedArtifact)
            || Text(P(receipt, "deliveryReceiptId")) != Text(expectedReceiptId))
            return IdentityMismatch(stage, output, expectedArtifact, P(receipt, "artifact"), expectedReceiptId, P(receipt, "deliveryReceiptId"));
        return null;
    }

    // --- failure diagnostics (finalize.mjs:374-451) ---

    // slimEvidence; returns false for undefined (an absent key)
    static bool Slim(JsonNode? entry, out JsonNode? slim)
    {
        slim = null;
        if (!Has(entry, "evidence")) return false;
        var evidence = P(entry, "evidence");
        if (evidence is not JsonObject o)
        {
            slim = evidence?.DeepClone();
            return true;
        }
        var rest = new JsonObject();
        foreach (var (key, value) in o)
            if (key is not ("innerWidth" or "innerHeight" or "readerLayout" or "readerOverflow" or "readerFit")) rest[key] = value?.DeepClone();
        slim = rest;
        return true;
    }

    // `const { artifact, ...subject } = entry.subject || {}`
    static JsonObject SubjectWithoutArtifact(JsonNode? entry)
    {
        var subject = new JsonObject();
        if (P(entry, "subject") is JsonObject o)
            foreach (var (key, value) in o)
                if (key != "artifact") subject[key] = value?.DeepClone();
        return subject;
    }

    static JsonArray Consolidate(IEnumerable<JsonNode?> diagnostics)
    {
        var result = new List<JsonNode?>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var overflow = new List<JsonNode?>();
        var overflowIndex = -1;
        foreach (var diagnostic in diagnostics)
        {
            if (Is(P(diagnostic, "code"), "viewer/viewport-overflow"))
            {
                if (overflowIndex < 0) overflowIndex = result.Count;
                overflow.Add(diagnostic);
                continue;
            }
            if (!seen.Add(T(diagnostic, "code") + T(diagnostic, "message") + Js.Stringify(P(diagnostic, "subject")))) continue;
            result.Add(diagnostic);
        }
        if (overflow.Count > 1)
        {
            var first = overflow[0];
            var viewports = overflow.Select(entry => P(P(entry, "subject"), "viewport")).Where(viewport => viewport.Truthy()).ToList();
            static double Area(JsonNode? viewport) => (Number(P(viewport, "width")) ?? double.NaN) * (Number(P(viewport, "height")) ?? double.NaN);
            Js.Sort(viewports, (a, b) => Area(a) - Area(b));
            var tightest = viewports.FirstOrDefault();
            var fixes = tightest is not null
                ? new JsonArray($"contain the rendered layout within {T(tightest, "width")}x{T(tightest, "height")} (smallest reported viewport), then rerun browser-check")
                : Items(overflow.SelectMany(entry => P(entry, "supportedFixes") switch
                {
                    JsonArray list => list.AsEnumerable(),
                    { } fix when fix.Truthy() => [fix],
                    _ => [],
                }).DistinctBy(fix => Js.Stringify(fix)));
            var subject = new JsonObject();
            CopyIfPresent(subject, "diagramType", P(first, "subject"));
            var merged = Spread(new JsonObject(), first);
            merged["message"] = $"The rendered artifact overflows {overflow.Count} viewport/theme combinations.";
            merged["subject"] = subject;
            merged["supportedFixes"] = fixes;
            merged["evidence"] = new JsonObject
            {
                ["overflows"] = new JsonArray([.. overflow.Select(entry =>
                {
                    var item = new JsonObject
                    {
                        // validate's prediction carries estimatedTextWidthPx; the browser measurement carries scroll geometry
                        ["detection"] = P(P(entry, "evidence"), "estimatedTextWidthPx") is not null ? "validate-prediction" : "browser-measurement",
                        ["subject"] = SubjectWithoutArtifact(entry),
                    };
                    if (Slim(entry, out var slim)) item["evidence"] = slim;
                    return (JsonNode)item;
                })]),
            };
            result.Insert(overflowIndex, merged);
        }
        else if (overflow.Count == 1)
        {
            var entry = Spread(new JsonObject(), overflow[0]);
            entry["subject"] = SubjectWithoutArtifact(overflow[0]);
            if (Slim(overflow[0], out var slim)) entry["evidence"] = slim;
            result.Insert(overflowIndex, entry);
        }
        return Items(result);
    }

    static IEnumerable<JsonNode?> FailureDiagnostics(string stage, StageResult result, JsonNode? receipt, string quality)
    {
        if (P(receipt, "diagnostics") is JsonArray { Count: > 0 } diagnostics) return diagnostics;
        var invalidReceipt = result.Status == 0 && !ValidStageReceipt(stage, receipt, quality);
        var evidence = new JsonObject { ["exitCode"] = result.Status };
        if (!string.IsNullOrEmpty(result.Error)) evidence["reason"] = result.Error;
        foreach (var (key, text) in new[] { ("stdout", result.Stdout), ("stderr", result.Stderr) })
            if (Js.Trim(text) is { Length: > 0 } trimmed) evidence[key] = trimmed[..Math.Min(trimmed.Length, 2000)];
        return [Diagnostic(invalidReceipt ? "finalize/invalid-stage-receipt" : "finalize/stage-failure",
            invalidReceipt ? $"The {stage} stage exited successfully without a valid passing receipt." : $"The {stage} stage did not complete successfully.",
            new JsonObject { ["stage"] = stage }, evidence,
            invalidReceipt ? $"restore the {stage} JSON receipt contract before retrying finalize"
                : "use the compact finalize summary to repair the named subject in place, then rerun finalize once")];
    }

    // --- paths (finalize.mjs:499-544) ---

    static List<string> StageArguments(string stage, string type, string input, string output, string quality, string? repoRoot, string? outDir,
        string? writingMode) => stage switch
    {
        "deliver" => ["deliver", type, input, output, "--quality", quality, .. repoRoot is null ? Array.Empty<string>() : ["--repo-root", repoRoot],
            .. type == "explainer" && !string.IsNullOrEmpty(writingMode) ? ["--writing", writingMode] : Array.Empty<string>(), "--json"],
        "check" => ["check", output, "--require-provenance"],
        _ => ["browser-check", output, "--json", "--require-provenance", .. outDir is null ? Array.Empty<string>() : ["--out-dir", outDir]],
    };

    // defaultFinalizeReceiptPath: browser evidence's physical artifact namespace, then a stem bounded for both finalize suffixes.
    public static string DefaultReceiptPath(string output, string? outDir)
    {
        var browserReceipt = BrowserEvidence.SidecarPaths(output, outDir, "browser-check", false).Receipt;
        var stem = Path.GetFileName(browserReceipt)[..^".browser-check.json".Length];
        return Path.Join(Path.GetDirectoryName(browserReceipt), SidecarPath.BoundedSidecarStem(stem, [".finalize.json", ".finalize-summary.json"]) + ".finalize.json");
    }

    public static string DefaultSummaryPath(string receiptPath)
    {
        var receipt = NodePath.Resolve(receiptPath);
        var component = Path.GetFileName(receipt);
        var isDefault = component.EndsWith(".finalize.json", StringComparison.OrdinalIgnoreCase);
        var removed = isDefault ? ".finalize.json".Length : component.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? ".json".Length : 0;
        var stem = component[..^removed];
        var suffix = isDefault ? ".finalize-summary.json" : "-summary.json";
        // already bounded default stems share the receipt's namespace: no second hash
        var summaryStem = Utf8.GetByteCount(stem + suffix) <= 255 && (stem + suffix).Length <= 255 ? stem : SidecarPath.BoundedSidecarStem(stem, [suffix]);
        return Path.Join(Path.GetDirectoryName(receipt), summaryStem + suffix);
    }

    // runFinalize's own default (finalize.mjs:530-539)
    public static DeliveryPaths DefaultDeliveryPaths(string output)
    {
        var artifact = Paths.CanonicalFuturePath(output);
        var delivery = HtmlExtension().Replace(artifact, ".delivery.json");
        var stem = delivery.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? delivery[..^".json".Length] : null;
        return new(delivery, stem is null ? delivery : stem + "-pending.json", stem is null ? delivery : stem + "-lock.json",
            Path.Join(Path.GetDirectoryName(artifact), DeliveryStore.DirectoryLockName));
    }

    // the CLI's (A:5816-5821): the bounded delivery sidecars, and the directory lock beside the provenance
    public static DeliveryPaths CliDeliveryPaths(string artifact) => new(DeliveryStore.ProvenancePath(artifact), DeliveryStore.PendingPath(artifact),
        SidecarPath.DeliverySidecarPath(artifact, ".delivery-lock.json"), Path.Join(Path.GetDirectoryName(DeliveryStore.ProvenancePath(artifact)), DeliveryStore.DirectoryLockName));

    // --- runFinalize (finalize.mjs:706-1009) ---

    public static async Task<FinalizeResult> RunAsync(FinalizeRequest request, CliServices services)
    {
        var started = Stopwatch.GetTimestamp();
        var startedAt = Iso(services.Now());
        var (type, quality, cwd) = (request.Type, request.Quality, request.Cwd);
        var needsBrowser = type != "explainer" || request.BrowserCheck;
        JsonObject Identity(string file)
        {
            var path = NodePath.Resolve(cwd, file);
            try
            {
                return IdentityOf(path, request.ReadFile(path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return IdentityOf(path, null); }
        }
        static JsonObject IdentityOf(string path, byte[]? bytes) => bytes is null ? new JsonObject { ["path"] = path }
            : new JsonObject { ["path"] = path, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)), ["bytes"] = bytes.Length };

        var resolvedInput = NodePath.Resolve(cwd, request.Input);
        // readFileIdentity (finalize.mjs:33-45): the candidate read once; its bytes feed the preparation and the repair's capture.
        byte[]? candidateBytes = null;
        try { candidateBytes = request.ReadFile(resolvedInput); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        var specification = IdentityOf(resolvedInput, candidateBytes);
        if (request.CandidateSha256 is { Length: > 0 } candidate && Text(specification["sha256"]) != candidate)
        {
            var evidence = new JsonObject { ["candidate"] = resolvedInput, ["expectedSha256"] = candidate };
            CopyIfPresent(evidence, "actualSha256", specification, "sha256");
            throw new FinalizeException(
                $"The candidate changed after validation: expected sha256 {candidate}, found {Text(specification["sha256"]) ?? "unreadable"}.", "finalize/candidate-changed", evidence);
        }
        // an explainer's declared inputs (finalize.mjs:1035-1037 at v3.3.5): an unreadable or unparsable draft cannot start
        List<string> inputPaths = [resolvedInput];
        if (request.Prepare is not null)
        {
            candidateBytes ??= request.ReadFile(resolvedInput);
            try { inputPaths = ExplainerPipeline.DeclaredInputPaths(ExplainerInput.Utf8Text(candidateBytes, resolvedInput), resolvedInput); }   // a Buffer here
            catch (ArchifyDiagnosticException error) { throw new FinalizeInputsException(error); }
        }
        var resolvedOutput = Paths.ResolveOutputPath(new OutputRequest(cwd, request.Output, null) { InputPaths = inputPaths }).OutputPath;
        var resolvedOutDir = request.OutDir is null ? null : OutputPaths.ResolveNativeOutputDirectory(request.OutDir, cwd);
        // Raw native CLI paths are validated before any directory is created.
        if (request.ReceiptPath is not null)
            Paths.ResolveOutputPath(new OutputRequest(cwd, request.ReceiptPath, null) { InputPaths = inputPaths, RequiredExtension = ".json" });
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.CanonicalFuturePath(resolvedOutput))!);
        var resolvedReceipt = Paths.ResolveOutputPath(new OutputRequest(cwd, request.ReceiptPath ?? DefaultReceiptPath(resolvedOutput, resolvedOutDir), null)
        {
            InputPaths = inputPaths, RequiredExtension = ".json",
        }).OutputPath;
        var resolvedSummary = Paths.ResolveOutputPath(new OutputRequest(cwd, DefaultSummaryPath(resolvedReceipt), null)
        {
            InputPaths = inputPaths, RequiredExtension = ".json",
        }).OutputPath;
        void AssertReceiptPaths()
        {
            // an explainer's gate sidecars may not name one of its inputs (finalize.mjs:1052-1058)
            if (type == "explainer")
                foreach (var target in request.DeliveryPaths(resolvedOutput).All.Concat(needsBrowser ? [BrowserEvidence.SidecarPaths(resolvedOutput, resolvedOutDir, "browser-check", false).Receipt] : []))
                    Paths.ResolveOutputPath(new OutputRequest(cwd, target, null) { InputPaths = inputPaths, RequiredExtension = ".json", InputDescription = "an Explainer input" });
            List<string> reserved = [resolvedInput, .. inputPaths, resolvedOutput, .. request.DeliveryPaths(resolvedOutput).All,
                BrowserEvidence.SidecarPaths(resolvedOutput, resolvedOutDir, "browser-check", false).Receipt];
            if (reserved.FirstOrDefault(file => Paths.PathsAlias(resolvedReceipt, file)) is { } receiptCollision)
                throw new InvalidOperationException($"The finalize receipt must be distinct from the specification, artifact, and gate sidecars: \"{receiptCollision}\".");
            if (reserved.Prepend(resolvedReceipt).FirstOrDefault(file => Paths.PathsAlias(resolvedSummary, file)) is { } summaryCollision)
                throw new InvalidOperationException($"The finalize summary must be distinct from the full receipt, specification, artifact, and gate sidecars: \"{summaryCollision}\".");
        }
        AssertReceiptPaths();
        // ponytail: captureReceipt is the directory only; atomic-output's regular-file capture and hard-link checks are cut (Q5 D1).
        Directory.CreateDirectory(Path.GetDirectoryName(resolvedReceipt)!);
        Directory.CreateDirectory(Path.GetDirectoryName(resolvedSummary)!);

        var receipt = new JsonObject
        {
            ["schemaVersion"] = 1, ["ok"] = false, ["command"] = "finalize", ["status"] = "running", ["type"] = type, ["quality"] = quality,
            ["startedAt"] = startedAt, ["specification"] = specification.DeepClone(), ["artifact"] = new JsonObject { ["path"] = resolvedOutput },
            ["stages"] = needsBrowser ? new JsonObject() : new JsonObject { ["browser-check"] = new JsonObject { ["status"] = "not-run", ["execution"] = "not-requested" } },
            ["browserCheck"] = new JsonObject { ["requested"] = needsBrowser, ["ran"] = false }, ["diagnostics"] = new JsonArray(),
            ["evidence"] = new JsonObject { ["receipt"] = resolvedReceipt, ["summaryReceipt"] = resolvedSummary }, ["visualReview"] = "not-requested",
        };
        var stages = receipt["stages"]!.AsObject();
        JsonObject? prepared = null;
        JsonObject PersistReceipts(byte[]? finalBytes = null)
        {
            if (type == "explainer") receipt["diagnostics"] = Located(receipt["diagnostics"], prepared, resolvedInput);
            AssertReceiptPaths();
            DeliveryStore.PublishFile(resolvedReceipt, Utf8.GetBytes(Js.Stringify(receipt, 2) + "\n"), null);
            var summary = Compact(receipt, frozen: request.CandidateSha256 is { Length: > 0 }, finalBytes);
            DeliveryStore.PublishFile(resolvedSummary, Utf8.GetBytes(Js.Stringify(summary, 2) + "\n"), null);
            return summary;
        }
        PersistReceipts();
        if (request.Prepare is not null)
        {
            try { prepared = request.Prepare(candidateBytes!, resolvedInput); }
            catch (Exception error)
            {
                // a failed preparation is the validate gate's failure, with the full receipt and summary (finalize.mjs:1108-1123)
                var diagnostics = error is ArchifyDiagnosticException { Diagnostics.Count: > 0 } diagnosed
                    ? Consolidate(diagnosed.Diagnostics.Select(d => (JsonNode?)d.ToJson()))
                    : new JsonArray(ErrorDiagnostic(error));
                receipt["status"] = "fail";
                receipt["failedStage"] = "validate";
                receipt["diagnostics"] = diagnostics;
                stages["validate"] = new JsonObject { ["status"] = "fail", ["exitCode"] = 1, ["execution"] = "prepare", ["diagnostics"] = diagnostics.DeepClone() };
                receipt["artifact"] = Identity(resolvedOutput);
                receipt["finishedAt"] = Iso(services.Now());
                receipt["durationMs"] = Elapsed(started);
                return new FinalizeResult(1, receipt, PersistReceipts());
            }
        }

        var expectedExplainer = prepared is null ? null : ExplainerInput.DeliveryEvidence(prepared);   // finalize.mjs:1126
        var exitCode = 0;
        Repair? repair = null;
        void RestoreRepair()
        {
            if (repair is null || Text(P(P(receipt, "autoRepair"), "outcome")) is "reverted" or "restore-failed") return;
            try
            {
                InvalidateRepairedDelivery(resolvedOutput, P(stages["deliver"], "receipt"), request.DeliveryPaths);
                ReplaceCandidate(resolvedInput, repair.OriginalBytes, repair.RepairedBytes);
                receipt["autoRepair"] = repair.Outcome("reverted");
            }
            catch (Exception error)
            {
                var record = repair.Outcome("restore-failed");
                record["reason"] = error.Message;
                receipt["autoRepair"] = record;
            }
        }
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                foreach (var stage in Stages.Skip(1).Where(stage => needsBrowser || stage != "browser-check"))
                {
                    var stageStarted = Stopwatch.GetTimestamp();
                    var args = StageArguments(stage, type, resolvedInput, resolvedOutput, quality, request.RepoRoot, resolvedOutDir, request.WritingMode);
                    // The original resources must be unchanged before each gate and after a passing one (finalize.mjs:849-856, :898-905).
                    var result = DependenciesChanged(prepared, stage)
                        ?? await services.StageRunner.RunAsync(stage, args, new StageContext(cwd, services, resolvedOutput, resolvedOutDir) { Prepared = prepared });
                    if (result.Status == 0 && DependenciesChanged(prepared, stage) is { } changed) result = changed;
                    var stageReceipt = ParsedReceipt(result.Stdout);
                    if (stage == "browser-check") receipt["browserCheck"]!["ran"] = P(P(stageReceipt, "containment"), "viewports") is JsonArray { Count: > 0 };
                    var code = result.Status;
                    var status = StageStatus(stage, code, stageReceipt, quality);
                    List<JsonNode?>? stageDiagnostics = null;
                    var command = new JsonArray(["archify", .. args.Select(arg => (JsonNode?)arg)]);   // D8
                    var elapsed = Elapsed(stageStarted);
                    if (status == "pass")
                    {
                        var deliveryReceipt = stage == "deliver" ? stageReceipt : P(stages["deliver"], "receipt");
                        if (StageBindingDiagnostic(stage, stageReceipt, P(deliveryReceipt, "artifact"), P(deliveryReceipt, "receiptId"), resolvedOutput, specification, type,
                                P(deliveryReceipt, "validation"), Identity, expectedExplainer) is { } binding)
                            stageDiagnostics = [binding];
                    }
                    else if (stage == "deliver" && code == 0 && quality == "showcase" && Number(P(P(stageReceipt, "validation"), "warnings")) is { } warnings
                        && IsSafeInteger(warnings) && warnings > 0 && ValidStageReceipt(stage, stageReceipt, quality, allowShowcaseWarnings: true))
                    {
                        stageDiagnostics = StageBindingDiagnostic(stage, stageReceipt, null, null, resolvedOutput, specification, type, null, Identity, expectedExplainer) is { } binding
                            ? [binding] : ShowcaseWarningDiagnostics(stageReceipt!);
                    }
                    if (stageDiagnostics is not null) status = "fail";
                    var stageEntry = new JsonObject { ["status"] = status, ["exitCode"] = code, ["durationMs"] = elapsed, ["command"] = command };
                    if (result.InProcess) stageEntry["execution"] = "in-process";
                    if (stageReceipt.Truthy()) stageEntry["receipt"] = stageReceipt!.DeepClone();
                    else if (Js.Trim(result.Stdout) is { Length: > 0 } stdout) stageEntry["stdout"] = stdout;
                    if (Js.Trim(result.Stderr) is { Length: > 0 } stderr) stageEntry["stderr"] = stderr;

                    if (stage == "deliver" && status == "pass")
                    {
                        // non-blocking warnings (locale fallbacks) stay visible in a passing receipt; a later failing gate replaces them
                        receipt["diagnostics"] = Items((P(stageReceipt, "diagnostics") as JsonArray ?? []).Where(entry => Is(P(entry, "severity"), "warning")));
                        var validate = new JsonObject { ["schemaVersion"] = 1, ["ok"] = true, ["command"] = "validate" };
                        CopyIfPresent(validate, "specification", stageReceipt);
                        CopyIfPresent(validate, "validation", stageReceipt);
                        stages["validate"] = new JsonObject
                        {
                            ["status"] = "pass", ["exitCode"] = 0, ["durationMs"] = null, ["execution"] = "embedded-in-deliver", ["command"] = command.DeepClone(), ["receipt"] = validate,
                        };
                        stages["deliver"] = stageEntry;
                    }
                    else if (stage == "deliver")
                    {
                        var validationFailed = stageDiagnostics?.Any(d => Is(P(d, "code"), "finalize/candidate-changed-during-delivery")) == true
                            || Text(P(stageReceipt, "stage")) is "input" or "render" or "check";
                        if (validationFailed)
                        {
                            var validate = Spread(new JsonObject(), stageEntry);
                            validate["status"] = "fail";
                            validate["durationMs"] = null;
                            validate["execution"] = "embedded-in-deliver";
                            stages["validate"] = validate;
                            stages["deliver"] = new JsonObject { ["status"] = "not-run", ["execution"] = "blocked-by-validate" };
                        }
                        else
                        {
                            stages["validate"] = new JsonObject { ["status"] = "not-run", ["execution"] = "embedded-in-deliver" };
                            stages["deliver"] = stageEntry;
                        }
                    }
                    else stages[stage] = stageEntry;

                    if (stage == "deliver" && P(stageReceipt, "artifact").Truthy())
                        receipt["artifact"] = Spread(new JsonObject { ["path"] = resolvedOutput }, P(stageReceipt, "artifact"));
                    if (stage == "browser-check")
                    {
                        var evidence = new JsonObject { ["receipt"] = resolvedReceipt, ["summaryReceipt"] = resolvedSummary };
                        if (stageReceipt.Truthy() && P(P(stageReceipt, "sidecars"), "receipt").Truthy())
                        {
                            var directory = P(P(stageReceipt, "sidecars"), "directory").Truthy()
                                ? NodePath.Resolve(cwd, Text(P(P(stageReceipt, "sidecars"), "directory")) ?? "")
                                : Path.GetDirectoryName(resolvedOutput)!;
                            evidence["browserCheckReceipt"] = NodePath.Resolve(directory, Text(P(P(stageReceipt, "sidecars"), "receipt")) ?? "");
                        }
                        receipt["evidence"] = evidence;
                    }

                    if (status != "pass")
                    {
                        exitCode = status == "skipped" ? 2 : code != 0 ? code : 1;
                        receipt["status"] = status;
                        receipt["diagnostics"] = Consolidate(stageDiagnostics ?? FailureDiagnostics(stage, result, stageReceipt, quality));
                        receipt["failedStage"] = stage == "deliver" && Is(P(stages["validate"], "status"), "fail") ? "validate" : stage;
                        break;
                    }
                    PersistReceipts();
                }
                // autoRepair: without a frozen candidate, a validate failure made only of past-EOF end lines is narrowed in place and rerun once
                if (request.CandidateSha256 is not { Length: > 0 } && attempt == 0 && exitCode != 0 && Is(receipt["failedStage"], "validate")
                    && RepairSourceRanges(resolvedInput, receipt["diagnostics"], specification, candidateBytes, request.ReadFile) is { } repaired)
                {
                    repair = repaired;
                    specification = new JsonObject
                    {
                        ["path"] = resolvedInput, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(repaired.RepairedBytes)), ["bytes"] = repaired.RepairedBytes.Length,
                    };
                    stages = needsBrowser ? new JsonObject() : new JsonObject { ["browser-check"] = new JsonObject { ["status"] = "not-run", ["execution"] = "not-requested" } };
                    receipt["status"] = "running";
                    receipt["specification"] = specification.DeepClone();
                    receipt["stages"] = stages;
                    receipt["diagnostics"] = new JsonArray();
                    receipt["artifact"] = new JsonObject { ["path"] = resolvedOutput };
                    receipt["autoRepair"] = repair.Outcome("retrying");
                    receipt.Remove("failedStage");
                    exitCode = 0;
                    PersistReceipts();
                    continue;
                }
                break;
            }

            var ok = exitCode == 0;
            receipt["ok"] = ok;
            if (ok) receipt["status"] = "pass";
            else if (Is(receipt["status"], "running")) receipt["status"] = "fail";
            void Fail(JsonNode diagnostic)
            {
                (exitCode, ok) = (1, false);
                receipt["ok"] = false;
                receipt["status"] = "fail";
                receipt["failedStage"] = "finalize";
                receipt["diagnostics"] = new JsonArray(diagnostic);
            }
            if (ok)
            {
                var deliveryReceipt = P(stages["deliver"], "receipt");
                if (FinalArtifactDiagnostic(request, resolvedOutput, deliveryReceipt, Identity) is { } diagnostic)
                    Fail(diagnostic);
            }
            byte[]? finalBytes = null;
            if (ok)
            {
                try { finalBytes = request.ReadFile(resolvedInput); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            var finalIdentity = IdentityOf(resolvedInput, finalBytes);
            if (ok && !IdentitiesMatch(specification, finalIdentity))
                Fail(Diagnostic("finalize/candidate-changed", "The frozen candidate changed before the final handoff.", new JsonObject { ["candidate"] = resolvedInput },
                    new JsonObject { ["expected"] = specification.DeepClone(), ["actual"] = finalIdentity },
                    "restore the frozen candidate, or finalize the edited candidate as a new attempt"));
            if (repair is not null)
            {
                if (ok) receipt["autoRepair"] = repair.Outcome("applied");
                else RestoreRepair();
            }
            // finalize.mjs:1407-1425
            if (ok && request.RepoRoot is { Length: > 0 } && type != "explainer")
            {
                var source = P(P(stages["deliver"], "receipt"), "evidence");
                var references = new JsonObject();
                if (P(source, "verified").Truthy())
                {
                    references["status"] = "verified";
                    CopyIfPresent(references, "revision", source);
                    CopyIfPresent(references, "count", source, "references");
                }
                else
                {
                    references["status"] = "not-declared";
                    references["count"] = 0;
                    references["guidance"] = "For a repository diagram, pin meta.repository and cite the source ranges on its primary elements, then rerun finalize.";
                }
                receipt["repositoryReferences"] = references;
                // The optional offer must never invalidate a successful delivery.
                try
                {
                    var root = NodePath.Resolve(request.Cwd, request.RepoRoot);
                    if (type == "architecture" && CodeAnalysis.CSharpAdapter.HasDefaultSources(root)) receipt["codeAnalysisOffer"] = CodeAnalysisOffer(finalBytes!, root, resolvedInput, quality);
                }
                catch (Exception) { }
            }
            receipt["artifact"] = ok ? Spread(new JsonObject { ["path"] = resolvedOutput }, P(P(stages["deliver"], "receipt"), "artifact")) : Identity(resolvedOutput);
            receipt["finishedAt"] = Iso(services.Now());
            receipt["durationMs"] = Elapsed(started);
            return new FinalizeResult(exitCode, receipt, PersistReceipts(finalBytes));
        }
        catch (Exception error)
        {
            RestoreRepair();
            if (repair is null || error is ArchifyDiagnosticException) throw;
            // error.finalizeEvidence = {...error.finalizeEvidence, autoRepair} (finalize.mjs:1437)
            var evidence = (error as FinalizeException)?.Evidence.DeepClone().AsObject() ?? [];
            evidence["autoRepair"] = receipt["autoRepair"]?.DeepClone();
            throw new FinalizeException(error.Message, (error as FinalizeException)?.Code ?? "finalize/runtime", evidence);
        }
    }

    // assertPreparedDependencies as a failed stage: {ok:false, status:'fail', command, stage:'prepare', diagnostics}.
    static StageResult? DependenciesChanged(JsonObject? prepared, string stage)
    {
        if (prepared is null) return null;
        try
        {
            ExplainerPipeline.AssertDependencies(prepared);
            return null;
        }
        catch (Exception error)
        {
            var diagnostics = error is ArchifyDiagnosticException diagnosed ? new JsonArray([.. diagnosed.Diagnostics.Select(d => (JsonNode)d.ToJson())]) : [];
            return new StageResult(1, Js.Stringify(new JsonObject
            {
                ["ok"] = false, ["status"] = "fail", ["command"] = stage, ["stage"] = "prepare", ["diagnostics"] = diagnostics,
            }));
        }
    }

    // An explainer receipt's diagnostics located in the draft (finalize.mjs:802-806): {input, line, component, ...subject} and
    // {reason: code, example: the first fix, ...evidence}.
    static JsonArray Located(JsonNode? diagnostics, JsonObject? prepared, string input) => new([.. diagnostics.AsArrayOrEmpty().Select(entry =>
    {
        // finalize's own codes stay as they are (finalize.mjs:1089)
        if (Text(P(entry, "code"))?.StartsWith("finalize/", StringComparison.Ordinal) == true) return entry?.DeepClone();
        var path = P(P(entry, "subject"), "path");
        var location = path is null ? null : P(P(prepared, "sourceMap"), Js.String(path));
        var subject = new JsonObject
        {
            ["input"] = input, ["line"] = P(location, "line").Truthy() ? P(location, "line")!.DeepClone() : 1, ["component"] = "document",
        };
        Spread(subject, P(entry, "subject"));
        var evidence = new JsonObject();
        CopyIfPresent(evidence, "reason", entry, "code");
        var firstFix = P(entry, "supportedFixes") is JsonArray { Count: > 0 } fixes ? fixes[0] : null;
        evidence["example"] = firstFix.Truthy() ? firstFix!.DeepClone() : "Repair the named original draft component and rerun finalize.";
        Spread(evidence, P(entry, "evidence"));
        var located = Spread(new JsonObject(), entry);
        located["subject"] = subject;
        located["evidence"] = evidence;
        return (JsonNode?)located;
    })]);

    // The final barrier (finalize.mjs:327-367): the delivery barriers (journal, locks, provenance) once more, then the artifact and its
    // provenance record re-read against the delivery receipt.
    static JsonObject? FinalArtifactDiagnostic(FinalizeRequest request, string output, JsonNode? deliveryReceipt, Func<string, JsonObject> identity)
    {
        var (expectedArtifact, expectedReceiptId) = (P(deliveryReceipt, "artifact"), P(deliveryReceipt, "receiptId"));
        if (request.InspectDelivery?.Invoke(output) is { } provenance && (!provenance.Ok || provenance.ReceiptId != Text(expectedReceiptId)))
        {
            return provenance.Diagnostics.Count > 0 ? provenance.Diagnostics[0].ToJson()
                : IdentityMismatch("finalize", output, expectedArtifact, null, expectedReceiptId, provenance.ReceiptId);
        }
        var currentArtifact = identity(output);
        JsonNode? delivery;
        try { delivery = DiagramLoader.ParseNode(Utf8.GetString(request.ReadFile(request.DeliveryPaths(output).Provenance))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { delivery = null; }
        var preparedEvidenceMatches = JsonNode.DeepEquals(P(delivery, "explainer"), P(deliveryReceipt, "explainer"));
        if (IdentitiesMatch(currentArtifact, expectedArtifact) && Is(P(delivery, "schemaVersion"), 1) && Is(P(delivery, "command"), "deliver")
            && Is(P(delivery, "status"), "current") && Text(P(delivery, "receiptId")) == Text(expectedReceiptId) && Is(P(delivery, "type"), request.Type)
            && JsonNode.DeepEquals(P(delivery, "input"), P(deliveryReceipt, "input"))
            && IdentitiesMatch(P(delivery, "specification"), P(deliveryReceipt, "specification")) && preparedEvidenceMatches
            && Text(P(delivery, "output")) is { } recorded && Paths.PathsAlias(recorded, output) && IdentitiesMatch(P(delivery, "artifact"), expectedArtifact))
            return null;
        var evidence = new JsonObject
        {
            ["expectedArtifact"] = expectedArtifact?.DeepClone(), ["currentArtifact"] = currentArtifact, ["expectedDeliveryReceiptId"] = expectedReceiptId?.DeepClone(),
            ["expectedType"] = request.Type, ["expectedInput"] = P(deliveryReceipt, "input")?.DeepClone(), ["currentInput"] = P(delivery, "input")?.DeepClone(),
            ["expectedSpecification"] = P(deliveryReceipt, "specification")?.DeepClone(), ["currentSpecification"] = P(delivery, "specification")?.DeepClone(),
            ["preparedEvidenceMatches"] = preparedEvidenceMatches,
        };
        foreach (var (key, source) in new[] { ("currentDeliveryReceiptId", "receiptId"), ("currentType", "type"), ("currentDeliveryArtifact", "artifact") })
            if (P(delivery, source).Truthy()) evidence[key] = P(delivery, source)!.DeepClone();
        return Diagnostic("finalize/final-artifact-mismatch", "The artifact or delivery receipt changed after the final gate completed.",
            new JsonObject { ["stage"] = "finalize", ["artifact"] = output }, evidence,
            "finish other delivery attempts for this output, then rerun finalize from the frozen candidate");
    }

    // --- compactFinalizeReceipt (finalize.mjs:546-704) ---

    // Node moves that remove the measured crossings and detours, most specific first.
    static List<string> PlacementHints(JsonNode routeReview)
    {
        static string Name(JsonNode? relation) => $"{T(relation, "from")} → {T(relation, "to")}";
        static string Other(JsonNode? relation, JsonNode shared) =>
            JsonNode.DeepEquals(P(relation, "from"), shared) && Has(relation, "from") ? T(relation, "to") : T(relation, "from");
        var hints = new List<string>();
        foreach (var side in P(routeReview, "crowdedSides").AsArrayOrEmpty())
        {
            var ports = Math.Max(1, Math.Floor(((Number(P(side, "sidePx")) ?? double.NaN) - 32) / 14) + 1);
            hints.Add($"{T(side, "node")} has {T(side, "relationships")} relationships facing its {T(side, "side")} side, which fits {Js.Num(ports)} ports: " +
                $"make that side at least {T(side, "neededPx")}px, or move some of those neighbours so they face another side of {T(side, "node")}.");
        }
        foreach (var crossing in P(routeReview, "crossings").AsArrayOrEmpty())
        {
            var shared = P(crossing, "sharedNode");
            var (left, right) = (P(crossing, "left"), P(crossing, "right"));
            if (!shared.Truthy())
            {
                hints.Add($"{Name(left)} crosses {Name(right)}. If the arrows are hard to follow, try moving a branch or return to an open lane across the main path.");
                continue;
            }
            var (leftNeighbour, rightNeighbour) = (Other(left, shared!), Other(right, shared!));
            var location = $"{Name(left)} and {Name(right)} cross next to {Template(shared)}";
            hints.Add(leftNeighbour == rightNeighbour
                ? $"{location}: trace both routes near {Template(shared)} and check whether each has room for a separate approach."
                : $"{location}. If the approaches are hard to distinguish, move node {leftNeighbour} or {rightNeighbour} so the two reach {Template(shared)} from different sides.");
        }
        foreach (var detour in P(routeReview, "detours").AsArrayOrEmpty())
        {
            if (P(detour, "directCorridorBlockers") is JsonArray { Count: > 0 } || Text(P(detour, "directCorridorBlockers")) is { Length: > 0 }) continue;
            var relationship = P(detour, "relationship");
            hints.Add($"{Name(relationship)} needs {T(detour, "bends")} bends. If the detour is confusing, move node {T(relationship, "from")} or {T(relationship, "to")} to align their centers on one row or column.");
        }
        return [.. hints.Distinct().Take(8)];
    }

    // A class diagram or dataflow with optional rows or cells: let the renderer place them.
    static string? GridReleaseAdvice(JsonNode? type, JsonNode? candidate)
    {
        var isClass = Is(type, "class");
        if (!isClass && !Is(type, "dataflow")) return null;
        if (P(candidate, isClass ? "types" : "nodes") is not JsonArray items
            || !items.Any(item => Number(P(item, "row")) is not null || isClass && Number(P(item, "col")) is not null)) return null;
        var edit = isClass
            ? "If all cells are optional and no pos, canvas, route, side or label is pinned, remove types[].row and types[].col from every type together."
            : "Remove optional nodes[].row values in the affected stages, including those crossed by a bypass. Keep each node in its stage.";
        return $"For an unclear path, try automatic placement on a copy. {edit} Preserve user-fixed geometry and every relationship, member and source. Rerun finalize once and compare the routes.";
    }

    // A JS Set/Map key: SameValueZero for the strings, null and undefined that codes are.
    static string Key(JsonNode? node, string key) => !Has(node, key) ? "\0undefined" : P(node, key) is null ? "\0null" : Js.Stringify(P(node, key));

    static string? SubjectKey(JsonNode? entry)
    {
        var subject = P(entry, "subject");
        if (!subject.Truthy()) return null;
        if (Text(subject) is { } text) return text;
        if (subject is not JsonObject o) return Js.Stringify(subject);
        foreach (var key in new[] { "id", "edge", "connection", "relationship", "component", "node", "path", "stage" })
            if (o.TryGetPropertyValue(key, out var value)) return $"{key}:{Js.Stringify(value)}";
        return Js.Stringify(subject);
    }

    static bool HasKeys(JsonNode? value) => value switch
    {
        JsonObject o => o.Count > 0,
        JsonArray a => a.Count > 0,
        _ => Text(value) is { Length: > 0 },
    };

    // `frozen`: the caller named the candidate by its hash, so no hint may ask for an edit. `candidateBytes` are known once it is final.
    public static JsonObject Compact(JsonObject receipt, bool frozen = false, byte[]? candidateBytes = null)
    {
        var finalCandidate = candidateBytes is null ? null : ParsedCandidate(candidateBytes);
        var gates = new JsonObject();
        foreach (var stage in Stages) gates[stage] = P(P(P(receipt, "stages"), stage), "status") is { } status && status.Truthy() ? status.DeepClone() : "not-run";
        var all = P(receipt, "diagnostics") as JsonArray ?? [];
        const int limit = 8;
        // selectedIndexes is a live JS Set: a deletion leaves a tombstone so an iteration in flight visits later additions.
        var order = new List<int?>();
        var selectedIndexes = new HashSet<int>();
        bool IsRepairOwner(int index) => index >= 0 && index < all.Count && P(P(all[index], "evidence"), "verifiedRepair").Truthy();
        void AddIndex(int index)
        {
            if (selectedIndexes.Count < limit && selectedIndexes.Add(index)) order.Add(index);
        }
        // selectDistinct (finalize.mjs:701-710): per key the first diagnostic, or the first verified-repair owner after a non-owner.
        void SelectDistinct(Func<JsonNode?, string?> keyFor)
        {
            var preferred = new List<(string Key, int Index)>();
            for (var index = 0; index < all.Count; index++)
            {
                if (keyFor(all[index]) is not { } key) continue;
                var at = preferred.FindIndex(p => p.Key == key);
                if (at < 0) preferred.Add((key, index));
                else if (IsRepairOwner(index) && !IsRepairOwner(preferred[at].Index)) preferred[at] = (key, index);
            }
            foreach (var (_, index) in preferred) AddIndex(index);
        }
        SelectDistinct(entry => P(entry, "code") is null && Has(entry, "code") ? null : Key(entry, "code"));   // a null code is skipped
        SelectDistinct(SubjectKey);
        for (var index = 0; index < all.Count; index++) AddIndex(index);

        // A selected sibling keeps the diagnostic that owns its verified repair (:712-731).
        var ownersByPath = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < all.Count; index++)
            if (P(P(all[index], "subject"), "path") is { } path && IsRepairOwner(index)) ownersByPath.TryAdd(Js.Stringify(path), index);
        int? OwnerAt(JsonNode? path) => ownersByPath.TryGetValue(Js.Stringify(path), out var owner) ? owner : null;
        void RetainOwner(int? index, int requester)
        {
            if (index is not { } owner || !IsRepairOwner(owner) || selectedIndexes.Contains(owner)) return;
            if (selectedIndexes.Count == limit)
            {
                var replace = order.LastOrDefault(selected => selected is { } s && s != requester && !IsRepairOwner(s));
                if (replace is not { } removed) return;
                selectedIndexes.Remove(removed);
                order[order.LastIndexOf(removed)] = null;
            }
            AddIndex(owner);
        }
        static int? IntegerIndex(JsonNode? value) => value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number
            && double.IsInteger(v.D()) ? (int)v.D() : null;   // Number.isInteger
        for (var at = 0; at < order.Count; at++)
        {
            if (order[at] is not { } index) continue;
            var evidence = P(all[index], "evidence");
            if (IntegerIndex(P(evidence, "verifiedRepairIndex")) is { } repairIndex) RetainOwner(repairIndex, index);
            if (Has(evidence, "verifiedRepairAt")) RetainOwner(OwnerAt(P(evidence, "verifiedRepairAt")), index);
        }

        var selectedOrder = order.OfType<int>().ToList();
        var fullToCompact = selectedOrder.Select((index, compactIndex) => (index, compactIndex)).ToDictionary(p => p.index, p => p.compactIndex);
        var selected = new JsonArray();
        foreach (var index in selectedOrder)
        {
            var entry = all[index];
            var source = P(entry, "evidence");
            var evidence = source is JsonObject o ? o.DeepClone().AsObject() : null;   // {...entry.evidence}
            var fixes = (P(entry, "supportedFixes") as JsonArray)?.Select(fix => fix?.DeepClone()).ToList() ?? [];
            static bool EndsWith(JsonNode? fix, string suffix) => fix is JsonValue v && v.TryGetValue<string>(out var s) && s.EndsWith(suffix, StringComparison.Ordinal);
            if (evidence is not null && IntegerIndex(evidence["verifiedRepairIndex"]) is { } originalIndex)
            {
                int? newIndex = IsRepairOwner(originalIndex) && fullToCompact.TryGetValue(originalIndex, out var mapped) ? mapped : null;
                var reference = $"diagnostics[{originalIndex}] together.";
                if (newIndex is null)
                {
                    evidence.Remove("verifiedRepairIndex");
                    fixes = [.. fixes.Where(fix => !EndsWith(fix, reference))];
                }
                else
                {
                    evidence["verifiedRepairIndex"] = newIndex;
                    fixes = [.. fixes.Select(fix => EndsWith(fix, reference)
                        ? JsonValue.Create(fix!.GetValue<string>()[..^reference.Length] + $"diagnostics[{newIndex}] together.") : fix)];
                }
            }
            if (evidence is not null && evidence.ContainsKey("verifiedRepairAt") && !(OwnerAt(evidence["verifiedRepairAt"]) is { } atOwner && fullToCompact.ContainsKey(atOwner)))
            {
                var repairPath = Js.String(evidence["verifiedRepairAt"]);
                evidence.Remove("verifiedRepairAt");
                fixes = [.. fixes.Where(fix => !EndsWith(fix, $"on {repairPath} together."))];
            }
            var diagnostic = new JsonObject();
            CopyIfPresent(diagnostic, "code", entry);
            diagnostic["severity"] = P(entry, "severity").Truthy() ? P(entry, "severity")!.DeepClone() : "error";
            CopyIfPresent(diagnostic, "message", entry);
            if (P(entry, "subject").Truthy()) diagnostic["subject"] = P(entry, "subject")!.DeepClone();
            if (evidence is not null ? evidence.Count > 0 : source.Truthy() && HasKeys(source)) diagnostic["evidence"] = evidence ?? source!.DeepClone();
            // verified repairs may require every edit in the set to be applied together
            if (fixes.Count > 0) diagnostic["supportedFixes"] = new JsonArray([.. fixes]);
            selected.Add(diagnostic);
        }
        var truncated = all.Count > selected.Count;

        var compact = new JsonObject { ["schemaVersion"] = 1 };
        CopyIfPresent(compact, "ok", receipt);
        compact["command"] = "finalize";
        foreach (var key in new[] { "status", "type", "quality", "specification", "artifact" }) CopyIfPresent(compact, key, receipt);
        compact["gates"] = gates;
        if (P(receipt, "failedStage").Truthy()) compact["failedStage"] = P(receipt, "failedStage")!.DeepClone();
        if (P(receipt, "autoRepair").Truthy()) compact["autoRepair"] = P(receipt, "autoRepair")!.DeepClone();
        compact["diagnostics"] = selected;
        var summary = new JsonObject { ["total"] = all.Count, ["shown"] = selected.Count, ["truncated"] = truncated };
        if (truncated)
        {
            // a Map in insertion order, keyed by the code value; Object.fromEntries names a key by String(code)
            var omitted = new List<(string Key, string Name, int Count)>();
            for (var index = 0; index < all.Count; index++)
            {
                var key = Key(all[index], "code");
                var at = omitted.FindIndex(o => o.Key == key);
                if (at < 0) omitted.Add((key, T(all[index], "code"), 0));
                at = at < 0 ? omitted.Count - 1 : at;
                if (!selectedIndexes.Contains(index)) omitted[at] = omitted[at] with { Count = omitted[at].Count + 1 };
            }
            var byCode = new JsonObject();
            foreach (var (_, name, count) in omitted.Where(o => o.Count > 0)) byCode[name] = count;
            summary["omittedByCode"] = byCode;
        }
        compact["diagnosticSummary"] = summary;
        CopyIfPresent(compact, "evidence", receipt);
        if (P(receipt, "repositoryReferences").Truthy()) compact["repositoryReferences"] = P(receipt, "repositoryReferences")!.DeepClone();
        if (P(receipt, "codeAnalysisOffer").Truthy()) compact["codeAnalysisOffer"] = P(receipt, "codeAnalysisOffer")!.DeepClone();
        compact["visualReview"] = P(receipt, "visualReview").Truthy() ? P(receipt, "visualReview")!.DeepClone() : "not-requested";
        CopyIfPresent(compact, "durationMs", receipt);
        if (P(receipt, "browserCheck").Truthy()) compact["browserCheck"] = P(receipt, "browserCheck")!.DeepClone();

        var ok = P(receipt, "ok").Truthy();
        var type = P(receipt, "type");
        var composition = P(P(P(P(receipt, "stages"), "check"), "receipt"), "composition");
        var signals = new JsonObject();
        foreach (var key in new[] { "resolvedCrossovers", "routesOverSuggestedBends", "routesOverSuggestedStretch", "coincidentCardinalityPorts" })
            if (Number(P(P(composition, "metrics"), key)) is { } value && double.IsFinite(value) && value > 0) signals[key] = value;
        if (ok && signals.Count > 0)
        {
            var routeReview = P(composition, "routeReview");
            // Modes without free node placement cannot act on node-move hints.
            var canMoveNodes = !frozen && (!type.Truthy() || Is(type, "architecture"));
            var hints = routeReview.Truthy() && canMoveNodes ? PlacementHints(routeReview!) : [];
            var gridAdvice = !frozen && signals.Any(signal => signal.Key != "coincidentCardinalityPorts") ? GridReleaseAdvice(type, finalCandidate) : null;
            var cardinalityPorts = P(routeReview, "coincidentCardinalityPorts").AsArrayOrEmpty().ToList();
            var recommendation = new JsonObject
            {
                ["action"] = "inspect-route-readability", ["signals"] = signals,
                ["reason"] = cardinalityPorts.Count > 0 ? "Separate ERD relationships draw cardinality glyphs at the same table port."
                    : "Automated gates passed, but crossings or detours still need perceptual review before claiming visual quality.",
            };
            if (routeReview.Truthy())
            {
                var crossings = P(routeReview, "crossings").AsArrayOrEmpty().ToList();
                var detours = P(routeReview, "detours").AsArrayOrEmpty().ToList();
                var affected = new JsonObject { ["crossings"] = Items(crossings.Take(8)), ["detours"] = Items(detours.Take(8)) };
                if (cardinalityPorts.Count > 0)
                    affected["coincidentCardinalityPorts"] = new JsonArray([.. cardinalityPorts.Take(8).Select(port =>
                    {
                        var copy = Spread(new JsonObject(), port);
                        copy["ends"] = Items(P(port, "ends").AsArrayOrEmpty().Take(8));
                        return (JsonNode?)copy;
                    })]);
                affected["truncated"] = crossings.Count > 8 || detours.Count > 8 || cardinalityPorts.Count > 8
                    || cardinalityPorts.Any(port => P(port, "ends").AsArrayOrEmpty().Count() > 8);
                recommendation["affectedRoutes"] = affected;
                if (hints.Count > 0) recommendation["hints"] = new JsonArray([.. hints.Select(h => (JsonNode?)h)]);
            }
            if (routeReview.Truthy() || gridAdvice is not null)
                recommendation["repair"] = frozen
                    ? "Trace these relationships at desktop size. Keep the frozen candidate unchanged and report any unclear paths."
                    : canMoveNodes
                    ? "Trace each path to its arrowhead at desktop size. Keep clear paths and user-fixed geometry. Only if a path is hard to follow in an editable draft, try one placement repair from references/architecture-layout-repair.md and rerun finalize."
                    : gridAdvice ?? (cardinalityPorts.Count > 0
                        ? "Trace the named relationships. If a free side has a clear route, set the named fromSide or toSide on one relationship to use it and check both ends. If that would tangle the routes, move the adjacent tables to open a clear corridor. Keep the relationships and cardinalities, then rerun finalize."
                        : "Advisory only: this mode places or routes these relationships itself. Report them; do not remove relationships or meaning to reduce crossings.");
            compact["visualReviewRecommendation"] = recommendation;
        }
        if (ok && Is(type, "waterfall") && WaterfallGap.Largest(finalCandidate) is { } gap)
        {
            var duration = Js.Num(Js.ToNumber(Js.ToPrecision(gap.Num("duration")!.Value, 12)));
            compact["timingReviewRecommendation"] = new JsonObject
            {
                ["action"] = "inspect-unattributed-time", ["evidence"] = gap,
                ["reason"] = $"Direct children leave {T(gap, "start")}–{T(gap, "end")} {T(gap, "unit")} unattributed ({duration} {T(gap, "unit")}, {Js.ToFixed(gap.Num("share")!.Value * 100, 2)}% of {T(gap, "parentId")}).",
                ["repair"] = "Verify instrumentation or explain the unattributed time. Preserve measured spans. Do not infer idle time or hidden work."
                    + (frozen ? " Keep the frozen candidate unchanged." : ""),
            };
        }
        var leadingSpace = P(composition, "leadingSpace");
        if (ok && IsTrue(P(leadingSpace, "reviewSuggested")))
            compact["layoutReviewRecommendation"] = new JsonObject
            {
                ["action"] = "inspect-leading-space", ["evidence"] = leadingSpace!.DeepClone(),
                ["reason"] = "Measured content, including routes and labels, leaves a large empty area above the diagram. This is a composition suggestion, not a failed gate.",
                ["repair"] = "Check whether that leading space is intentional. If not, reposition the connected scene nearer the canvas origin while retaining room for its actual boundaries, labels and return routes. Preserve all meaning and user-fixed geometry, then rerun finalize. No screenshot is required.",
            };
        var sequenceColumnSpace = P(composition, "sequenceColumnSpace");
        if (ok && Is(type, "sequence") && IsTrue(P(sequenceColumnSpace, "reviewSuggested")))
            compact["layoutReviewRecommendation"] = new JsonObject
            {
                ["action"] = "inspect-sequence-width", ["evidence"] = sequenceColumnSpace!.DeepClone(),
                ["reason"] = "Fixed participant columns leave substantial unused space on the right, after accounting for message labels and notes. This is a layout suggestion, not a failed gate.",
                ["repair"] = "Check whether the explicit fixed column geometry is intentional. Only when changing that geometry is authorized, save the passing fixed candidate, set only meta.column_fit to \"spread\", and rerun the complete finalize once with --out-dir <folder>/width-review. If that attempt fails, restore the saved candidate and finalize it with --out-dir <folder>/width-restore; report the remaining suggestion instead of iterating. Preserve participant order, every message, its y position, labels, notes, sources and canvas dimensions. Retain intentional fixed layouts; report the suggestion instead of changing them automatically.",
            };
        if (frozen && compact["layoutReviewRecommendation"] is JsonObject layoutReview)
            layoutReview["repair"] = "Check whether the unused space is intentional. Keep the frozen candidate unchanged and report any readability issue.";
        if (!frozen && !ok && Is(P(receipt, "status"), "fail") && Is(P(receipt, "failedStage"), "validate") && !all.Any(entry => Is(P(entry, "code"), "input/read")))
        {
            var nextAction = new JsonObject { ["action"] = "edit-in-place" };
            CopyIfPresent(nextAction, "candidate", P(receipt, "specification"), "path");
            nextAction["constraint"] = Is(type, "architecture") && all.Any(entry => RouteDiagnostic().IsMatch(Text(P(entry, "code")) ?? ""))
                ? "Preserve all semantics and user-fixed geometry. Use references/architecture-layout-repair.md to choose a local repair or connected-scene reflow; edit the existing candidate."
                : "Preserve unaffected semantics and geometry; apply each diagnostic's supportedFixes, or the fix its message names, and do not replace the whole candidate.";
            nextAction["then"] = "finalize-once";
            compact["nextAction"] = nextAction;
        }
        return compact;
    }
}
