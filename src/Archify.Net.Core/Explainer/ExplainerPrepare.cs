using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// prepareExplainer's options. WritingMode is `options.writingMode || 'warn'`.
public sealed record PrepareOptions(string InputPath, string? BaseDir = null, string? RepoRoot = null, string? Quality = null,
    string WritingMode = "warn", string? Output = null);

// readPreparedBundle's options; ExpectedInputPath is the caller's input path unless it names another.
public sealed record ReadPreparedOptions(string ExpectedInputPath, bool CheckDependencies = true, string? Quality = null, string? WritingMode = null);

// patch.mjs replacementSpan: the lines a replacement panel occupies in the assembled draft, and where it came from.
internal sealed record ReplacementSpan(int StartLine, int EndLine, int FirstLineColumnOffset, string SourcePath, string PointerPrefix, string? PanelId, string? Format);

// archify 3.3.5 explainer/prepare.mjs: the prepared bundle, a draft frozen with its resolved sources and native diagrams, and
// the checks that bind a bundle to the draft it came from. The bundle file itself (writePreparedBundle, readPreparedBundle's
// read) is the CLI's: here a bundle is an in-memory JsonObject. The CLI's too: declaredExplainerInputPaths and
// explainerDeliveryEvidence (called only from bin/). Not ported (C14): addVerifiedStepEdgeDeduplication.
internal static partial class ExplainerPrepare
{
    const int MaxBundleBytes = 64 * 1024 * 1024, MaxSourceBytes = 16 * 1024 * 1024;
    static readonly HashSet<string> Skipped = new(StringComparer.Ordinal) { "spec", "source", "path", "language", "target", "changes" };

    // identity (:13): {sha256, bytes}
    internal static JsonObject Identity(byte[] bytes) => new() { ["sha256"] = ExplainerSources.Sha256(bytes), ["bytes"] = bytes.Length };
    internal static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);   // Buffer.from: a lone surrogate becomes EF BF BD

    /// <summary>digest (:14): sha256 of JSON.stringify(bundle) without its digest.</summary>
    internal static string Digest(JsonObject bundle)
    {
        var unsigned = bundle.DeepClone().AsObject();
        unsigned.Remove("digest");
        return ExplainerSources.Sha256(Utf8(Js.Stringify(unsigned)));
    }

    // fail (:15-18)
    static Exception Fail(string code, string message, string? input, string reason, string example = "Retry from the unchanged original draft and local resources.")
    {
        var subject = new JsonObject();
        if (input is not null) subject["input"] = input;
        subject["line"] = 1;
        subject["component"] = "document";
        return new ArchifyDiagnosticException(message, [Diagnostic.Normalize(new($"explainer/{code}", Severity.Error, message, subject,
            new JsonObject { ["reason"] = reason, ["example"] = example }, [example], null))]);
    }
    static Exception Throw(string message, IEnumerable<Diagnostic> diagnostics) => new ArchifyDiagnosticException(message, [.. diagnostics.Select(Diagnostic.Normalize)]);

    /// <summary>assertExplainerSourceBudget (:21-24)</summary>
    internal static void AssertSourceBudget(string sourceText, string? inputPath)
    {
        if (Encoding.UTF8.GetByteCount(sourceText) > MaxSourceBytes)
            throw Fail("source-limit", "Explainer draft exceeds the 16 MiB source budget.", inputPath, "source-byte-limit",
                "Reduce the draft below 16 MiB and use relative native diagram sources for large specifications.");
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![A-Za-z0-9_])line ([0-9]+)(?![A-Za-z0-9_])")] private static partial System.Text.RegularExpressions.Regex LineMention();

    /// <summary>replacementDiagnostic (:26-44): a diagnostic inside a patch's replacement panel, re-pointed at the replacement
    /// file's own lines and pointer; anything outside the panel is returned as it is.</summary>
    internal static Diagnostic ReplacementDiagnostic(Diagnostic entry, ReplacementSpan? span)
    {
        // Native schema diagnostics already use the replacement's source map.
        if (span is null || (entry.Subject.Str("input") == span.SourcePath && entry.Evidence["assembledPath"].Truthy())) return entry;
        var path = entry.Subject.Str("path");
        var line = entry.Subject["line"] is JsonValue l && l.GetValueKind() == System.Text.Json.JsonValueKind.Number ? l.D() : double.NaN;
        var column = entry.Subject["column"];
        var subjectPanelId = entry.Subject.Str("panelId");
        if (!string.IsNullOrEmpty(subjectPanelId) && !string.IsNullOrEmpty(span.PanelId) && subjectPanelId != span.PanelId) return entry;
        var inPanel = path is not null && (path == span.PointerPrefix || path.StartsWith(span.PointerPrefix + "/", StringComparison.Ordinal));
        if (!string.IsNullOrEmpty(path) && path != "/" && !inPanel) return entry;
        var matchedPanel = inPanel || (!string.IsNullOrEmpty(subjectPanelId) && subjectPanelId == span.PanelId);
        bool InSpan(double number) => (matchedPanel || span.Format != "json") && number >= span.StartLine && number <= span.EndLine;
        if (!matchedPanel && !InSpan(line)) return entry;
        var subject = entry.Subject.DeepClone().AsObject();
        subject["input"] = span.SourcePath;
        subject["line"] = Math.Max(1, line - span.StartLine + 1);   // NaN when the subject has no line, as Math.max gives
        if (inPanel) subject["path"] = path!.Length > span.PointerPrefix.Length ? path[span.PointerPrefix.Length..] : "/";
        if (line == span.StartLine && column.Truthy()) subject["column"] = Math.Max(1, column!.D() - span.FirstLineColumnOffset);
        var evidence = entry.Evidence;
        if (inPanel)
        {
            evidence = evidence.DeepClone().AsObject();
            evidence["assembledPath"] = path;
        }
        return entry with
        {
            Subject = subject, Evidence = evidence,
            SupportedFixes = [.. entry.SupportedFixes.Select(fix => LineMention().Replace(fix, mention =>
                double.TryParse(mention.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture, out var number) && InSpan(number)
                    ? $"line {Js.Num(number - span.StartLine + 1)}" : mention.Value))],
        };
    }

    /// <summary>parseValidatedExplainer (:46-57): the parse, then validation; either failing throws. A front-matter
    /// PeleException from a chart fence propagates. A patch passes its replacement span and diagram origins.</summary>
    public static ExplainerParse ParseValidated(string sourceText, string? inputPath, string? output, string writingMode = "warn", string? quality = null)
        => ParseValidated(sourceText, inputPath, output, writingMode, quality, null, null);
    internal static ExplainerParse ParseValidated(string sourceText, string? inputPath, string? output, string writingMode, string? quality,
        IReadOnlyDictionary<string, DiagramOrigin>? diagramOrigins, ReplacementSpan? span)
    {
        AssertSourceBudget(sourceText, inputPath);
        Diagnostic Locate(Diagnostic entry) => ReplacementDiagnostic(entry, span);
        var parsed = ExplainerParser.Parse(sourceText, inputPath, output);
        if (!parsed.Document.Truthy() || parsed.Diagnostics.Any(entry => entry.Severity != Severity.Warning))   // `!parsed.document`: a `false` draft too
            throw Throw("Explainer draft could not be parsed.", parsed.Diagnostics.Select(Locate));
        var (ok, diagnostics) = ExplainerValidator.Validate(parsed.Document!, parsed.SourceMap, inputPath, writingMode, quality, diagramOrigins);
        if (!ok) throw Throw("Explainer draft is invalid.", diagnostics.Select(Locate));
        return parsed with { Diagnostics = [.. parsed.Diagnostics.Concat(diagnostics).Select(Locate)] };
    }

    static JsonNode? Take(JsonObject from, string key)
    {
        var value = from[key];
        from.Remove(key);
        return value;
    }

    /// <summary>prepareExplainer (:85-112): the draft parsed and validated, its sources resolved and its native diagrams
    /// rendered, bound by a digest. Returns the bundle. Not ported (C14): addVerifiedStepEdgeDeduplication on a failed parse.</summary>
    public static JsonObject Prepare(string sourceText, PrepareOptions o)
    {
        var inputPath = Path.GetFullPath(o.InputPath);
        var parsed = ParseValidated(sourceText, inputPath, o.Output, o.WritingMode, o.Quality);
        var document = parsed.Document!.AsObject();   // validated: an object
        var baseDir = string.IsNullOrEmpty(o.BaseDir) ? Path.GetDirectoryName(inputPath)! : o.BaseDir;
        var quality = !string.IsNullOrEmpty(o.Quality) ? o.Quality : document["meta"].Str("quality_profile") is { Length: > 0 } authored ? authored : "standard";
        var common = new ResourceOptions(o.RepoRoot, baseDir, parsed.SourceMap, inputPath, quality);
        var sources = ExplainerSources.Resolve(document, common);
        var diagrams = ExplainerDiagrams.Prepare(document, common);
        ValidatePreparedTargets(document, diagrams["diagrams"]!.AsObject(), common);
        var dependencies = new JsonArray();
        foreach (var entry in sources["dependencies"]!.AsArray().Concat(diagrams["dependencies"]!.AsArray()).Select(e => e!.AsObject()))
        {
            var copy = entry.DeepClone().AsObject();
            copy["id"] = (entry["id"].Truthy() ? entry["id"] : entry["blockId"])?.DeepClone();
            if (!(entry.Str("kind") == "repository" || entry["inline"].Truthy())) copy["path"] = Path.GetFullPath(Path.Combine(baseDir, entry.Str("path")!));
            dependencies.Add(copy);
        }
        var bundle = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "archify-explainer-prepared" };
        var json = parsed.ToJson();
        foreach (var key in json.Select(kv => kv.Key).ToList()) bundle[key] = Take(json, key);
        bundle["sourcePath"] = inputPath;
        bundle["baseDir"] = baseDir;
        bundle["quality"] = quality;
        bundle["writingMode"] = string.IsNullOrEmpty(o.WritingMode) ? "warn" : o.WritingMode;
        bundle["source"] = Identity(Utf8(sourceText));
        var preparedSources = new JsonObject { ["sources"] = Take(sources, "sources"), ["assets"] = Take(sources, "assets") };
        if (sources["charts"]!.AsObject().Count > 0) preparedSources["charts"] = Take(sources, "charts");
        if (sources["repository"] is not null) preparedSources["repository"] = Take(sources, "repository");
        bundle["preparedSources"] = preparedSources;
        bundle["preparedDiagrams"] = new JsonObject { ["diagrams"] = Take(diagrams, "diagrams") };
        bundle["dependencies"] = dependencies;
        bundle["digest"] = Digest(bundle);
        AssertDependencies(bundle);
        return bundle;
    }

    // An fs error's code. ponytail: the four a frozen file meets in practice; anything else reads as read-failed.
    static string ErrorCode(Exception error, string path) => error switch
    {
        _ when Directory.Exists(path) => "EISDIR",
        FileNotFoundException or DirectoryNotFoundException => "ENOENT",
        UnauthorizedAccessException => "EPERM",
        IOException => "EBUSY",
        _ => "read-failed",
    };

    /// <summary>assertPreparedDependencies (:48-66): frozen bytes match their identity, and each file a bundle was frozen from
    /// is unchanged on disk.</summary>
    public static void AssertDependencies(JsonObject bundle)
    {
        var input = bundle.Str("sourcePath");
        foreach (var dependency in bundle["dependencies"].AsArrayOrEmpty().OfType<JsonObject>())
        {
            // Repository excerpts were read from the pinned Git object, never the mutable checkout.
            if (dependency.Str("kind") == "repository" || dependency["inline"].Truthy() || dependency["retained"].Truthy())
            {
                if (dependency["contentBase64"] is JsonValue content && content.TryGetValue<string>(out var base64))
                {
                    // ponytail: Buffer.from(…, 'base64') skips characters outside the alphabet; invalid base64 here is a mismatch.
                    var bytes = new byte[base64.Length];
                    var frozen = Convert.TryFromBase64String(base64, bytes, out var length) ? bytes[..length] : null;
                    if (frozen is null || ExplainerSources.Sha256(frozen) != dependency.Str("sha256") || dependency.Num("bytes") != frozen.Length)
                        throw Fail("prepared-mismatch", "Frozen resource bytes do not match their identity.", input, "frozen-resource-byte-mismatch");
                }
                else if (dependency["retained"].Truthy()) throw Fail("prepared-invalid", "Retained resources require their original frozen bytes.", input, "missing-frozen-resource");
                continue;
            }
            var path = dependency.Str("path");
            byte[] actual;
            try { actual = path is null ? throw new ArgumentNullException(nameof(path)) : File.ReadAllBytes(path); }
            catch (Exception error)
            {
                throw Fail("dependency-changed", "A frozen explainer resource is no longer readable.", input, path is null ? "ERR_INVALID_ARG_TYPE" : ErrorCode(error, path));
            }
            if (ExplainerSources.Sha256(actual) != dependency.Str("sha256") || dependency.Num("bytes") != actual.Length)
                throw Fail("dependency-changed", "An explainer resource changed during preparation.", input, "frozen-resource-byte-mismatch");
        }
    }

    /// <summary>writePreparedBundle's resource limit (:67-73), without the file: the serialised bundle stays within 64 MiB.</summary>
    public static void CheckBundleSize(JsonObject bundle)
    {
        if (Encoding.UTF8.GetByteCount(Js.Stringify(bundle)) > MaxBundleBytes)
            throw Fail("resource-limit", "Prepared explainer exceeds the resource budget.", bundle.Str("sourcePath"), "bundle-byte-limit");
    }

    // realpathSync.native(path.resolve(value)), falling back to path.resolve: an existing file is its real path, so two
    // spellings of one file compare equal. ponytail: on Windows existing paths compare ignoring case, which is what the real
    // on-disk name gives Node; an 8.3 short name is not expanded.
    static (string Path, bool Exists) Canonical(string value)
    {
        var full = Path.GetFullPath(value);
        if (!File.Exists(full) && !Directory.Exists(full)) return (full, false);
        var info = new FileInfo(full);
        return ((info.ResolveLinkTarget(returnFinalTarget: true) ?? info).FullName, true);
    }
    static bool SamePath(string left, string right)
    {
        var (a, b) = (Canonical(left), Canonical(right));
        return string.Equals(a.Path, b.Path, a.Exists && b.Exists && OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>readPreparedBundle (:74-96) on an in-memory bundle: a deep copy, as the file's JSON round trip makes one, checked
    /// against the draft it must belong to. Returns that copy.</summary>
    public static JsonObject ReadPrepared(JsonObject bundle, string sourceText, string inputPath, ReadPreparedOptions o)
    {
        bundle = bundle.DeepClone().AsObject();
        var recorded = (bundle["inputPath"].Truthy() ? bundle["inputPath"] : bundle["sourcePath"]) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        if (recorded is null || !SamePath(recorded, o.ExpectedInputPath))
            throw Fail("prepared-mismatch", "Prepared explainer belongs to a different author input path.", inputPath, "draft-path-mismatch");
        var source = Identity(Utf8(sourceText));
        if (bundle.Str("kind") != "archify-explainer-prepared" || bundle.Num("schemaVersion") != 1 || bundle.Str("digest") != Digest(bundle)
            || source.Str("sha256") != bundle["source"].Str("sha256") || source.Num("bytes") != bundle["source"].Num("bytes") || bundle.Str("sourceText") != sourceText)
            throw Fail("prepared-mismatch", "Prepared explainer does not match the original draft bytes.", inputPath, "draft-or-bundle-digest-mismatch");
        if (!string.IsNullOrEmpty(o.Quality) && o.Quality != bundle.Str("quality"))
            throw Fail("prepared-mismatch", "Prepared explainer uses a different quality profile.", inputPath, "quality-profile-mismatch",
                "Prepare the original draft again under the requested quality profile.");
        var writingMode = bundle["writingMode"].Truthy() ? bundle.Str("writingMode") : "warn";
        if (!string.IsNullOrEmpty(o.WritingMode) && o.WritingMode != writingMode)
            throw Fail("prepared-mismatch", "Prepared explainer uses a different writing check mode.", inputPath, "writing-mode-mismatch",
                "Prepare the original draft again under the requested writing check mode.");
        var parsed = ParseValidated(sourceText, bundle.Str("sourcePath"), null, writingMode ?? "warn", bundle.Str("quality"));
        if (Js.Stringify(parsed.Document) != Js.Stringify(bundle["document"]))
            throw Fail("prepared-mismatch", "Prepared document differs from the authored draft.", inputPath, "normalized-document-mismatch");
        if (o.CheckDependencies) AssertDependencies(bundle);
        return bundle;
    }

    /// <summary>rebindPreparedBundle (:97-101): the bundle with a new parse of its draft, signed again.</summary>
    public static JsonObject Rebind(JsonObject bundle, ExplainerParse parsed)
    {
        var next = bundle.DeepClone().AsObject();
        var json = parsed.ToJson();
        foreach (var key in json.Select(kv => kv.Key).ToList()) next[key] = Take(json, key);
        next["source"] = Identity(Utf8(parsed.SourceText));
        next["digest"] = Digest(next);
        return next;
    }

    /// <summary>validatePreparedTargets (:254-259) over visitExplainerDiagramTargets (diagrams.mjs:852-897): every node and route
    /// link in the document's text, every node source or block, and every step target, resolved against the native diagrams.
    /// Throws on the first that does not resolve.</summary>
    public static void ValidatePreparedTargets(JsonObject document, JsonObject diagrams, ResourceOptions o)
    {
        void OnTarget(JsonObject? target, string pointer, string prefix, string? linePointer = null, string? fallbackPointer = null)
        {
            var own = o.SourceMap?[linePointer ?? pointer]?["line"];
            var fallback = fallbackPointer is null ? null : o.SourceMap?[fallbackPointer]?["line"];
            var line = (own.Truthy() ? (int)own!.D() : fallback.Truthy() ? (int)fallback!.D() : 1) + prefix.Count(c => c == '\n');
            ExplainerDiagrams.ValidateTarget(diagrams, target, new TargetOptions(o.SourceMap, o.SourcePath, pointer, line));
        }
        void Visit(JsonNode? value, string pointer, string? component)
        {
            switch (value)
            {
                case JsonValue v when v.TryGetValue<string>(out var text):
                    foreach (var reference in ExplainerInline.Parse(text, new InlineOptions(1, component, null, null)).References.OfType<JsonObject>())
                    {
                        var kind = reference.Str("kind");
                        if (kind is not ("node" or "route")) continue;
                        var target = kind == "node"
                            ? new JsonObject { ["diagram"] = reference["diagram"]?.DeepClone(), ["node"] = reference["node"]?.DeepClone() }
                            : new JsonObject { ["diagram"] = reference["diagram"]?.DeepClone(), ["route"] = new JsonArray(reference["from"]?.DeepClone(), reference["to"]?.DeepClone()) };
                        OnTarget(target, pointer, text[..(int)(reference.Num("offset") ?? 0)]);
                    }
                    break;
                case JsonArray array:
                    for (var index = 0; index < array.Count; index++) Visit(array[index], $"{pointer}/{index}", component);
                    break;
                case JsonObject obj:
                    foreach (var (key, entry) in obj)
                    {
                        if (Skipped.Contains(key) || (component is "diff" or "snippet" && key == "text")) continue;
                        Visit(entry, $"{pointer}/{key}", component);
                    }
                    break;
            }
        }
        void VisitBlock(JsonNode? block, string pointer)
        {
            Visit(block, pointer, block.Str("type"));
            if (block.Str("type") == "diagram")
                foreach (var key in (string[])["nodeSources", "nodeBlocks"])
                    foreach (var (node, _) in block?[key] as JsonObject ?? [])
                    {
                        var nodePointer = $"{pointer}/{key}/{node}";
                        OnTarget(new JsonObject { ["diagram"] = block!["id"]?.DeepClone(), ["node"] = node }, nodePointer, "", nodePointer, pointer);
                    }
            if (block.Str("type") == "steps")
                foreach (var (item, index) in block.Arr("items").AsArrayOrEmpty().Select((x, i) => (x, i)))
                    if (item?["target"].Truthy() == true) OnTarget(item["target"] as JsonObject, $"{pointer}/items/{index}/target", "", $"{pointer}/items/{index}");
        }
        Visit(document["meta"]?["title"], "/meta/title", "title");
        Visit(document["answer"], "/answer", "answer");
        foreach (var (panel, index) in document["panels"].AsArrayOrEmpty().Select((p, i) => (p, i)))
        {
            Visit(panel?["title"], $"/panels/{index}/title", "panel");
            foreach (var (block, blockIndex) in panel.Arr("blocks").AsArrayOrEmpty().Select((b, i) => (b, i))) VisitBlock(block, $"/panels/{index}/blocks/{blockIndex}");
        }
        foreach (var (block, index) in document["blocks"].AsArrayOrEmpty().Select((b, i) => (b, i))) VisitBlock(block, $"/blocks/{index}");
    }
}
