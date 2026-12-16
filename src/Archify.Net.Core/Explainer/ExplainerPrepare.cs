using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// prepareExplainer's options. WritingMode is `options.writingMode || 'warn'`.
public sealed record PrepareOptions(string InputPath, string? BaseDir = null, string? RepoRoot = null, string? Quality = null,
    string WritingMode = "warn", string? Output = null, bool DiscoverFixes = true);

// readPreparedBundle's options; ExpectedInputPath is the caller's input path unless it names another.
public sealed record ReadPreparedOptions(string ExpectedInputPath, bool CheckDependencies = true, string? Quality = null, string? WritingMode = null);

// patch.mjs replacementSpan: the lines a replacement panel occupies in the assembled draft, and where it came from.
internal sealed record ReplacementSpan(int StartLine, int EndLine, int FirstLineColumnOffset, string SourcePath, string PointerPrefix, string? PanelId, string? Format);

// archify 3.3.5 explainer/prepare.mjs: the prepared bundle, a draft frozen with its resolved sources and native diagrams, and
// the checks that bind a bundle to the draft it came from. The bundle file itself (writePreparedBundle, readPreparedBundle's
// read) is the CLI's: here a bundle is an in-memory JsonObject. The CLI's too: declaredExplainerInputPaths and
// explainerDeliveryEvidence (called only from bin/).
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
    /// rendered, bound by a digest. Returns the bundle. A failed parse first gets its verified step-edge deduplication.</summary>
    public static JsonObject Prepare(string sourceText, PrepareOptions o)
    {
        var inputPath = Path.GetFullPath(o.InputPath);
        ExplainerParse parsed;
        try { parsed = ParseValidated(sourceText, inputPath, o.Output, o.WritingMode, o.Quality); }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            if (o.DiscoverFixes)
                AddVerifiedStepEdgeDeduplication(sourceText, error.Diagnostics, inputPath, o.Output, null,
                    candidate => Prepare(candidate, o with { InputPath = inputPath, DiscoverFixes = false }));
            throw Throw(error.Message, error.Diagnostics);
        }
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

    [System.Text.RegularExpressions.GeneratedRegex(@"\A(/panels/[0-9]+/blocks/[0-9]+/items/[0-9]+/target/edges)/[0-9]+\z")]
    private static partial System.Text.RegularExpressions.Regex StepEdgePointer();
    // The step row's final cell; `$` without the m flag is the end of the row.
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<prefix>\|[ \t]*)(?<edges>[^|\r\n]*?)(?<suffix>[ \t]*\|?[ \t]*(?:\r?\n)?\z)")]
    private static partial System.Text.RegularExpressions.Regex LastCell();

    // Array.prototype.join's parts: null becomes "".
    static string JoinPart(JsonNode? value) => value is null ? "" : Js.String(value);

    /// <summary>addVerifiedStepEdgeDeduplication (:114-189): when every error is a repeated step edge, one edit per edge list keeps
    /// each edge once in its first order, verified by preparing, rendering and checking the whole corrected draft. Edits the
    /// diagnostics in place. <paramref name="prepareCandidate"/> is prepareExplainer at discoverFixes: false, or the patch's
    /// candidate; withAsyncDiagnosticSuppression has no counterpart (the explainer path records nothing).</summary>
    internal static void AddVerifiedStepEdgeDeduplication(string sourceText, IReadOnlyList<Diagnostic> diagnostics, string inputPath, string? output,
        ReplacementSpan? replacementSpan, Func<string, JsonObject?> prepareCandidate)
    {
        var errors = diagnostics.Where(entry => entry.Severity == Severity.Error).ToList();
        string? EdgesPath(Diagnostic entry)
        {
            var pointer = replacementSpan is not null ? entry.Evidence.Str("assembledPath") : entry.Subject.Str("path");
            if (replacementSpan is not null && (entry.Subject.Str("input") != replacementSpan.SourcePath
                || pointer?.StartsWith(replacementSpan.PointerPrefix + "/", StringComparison.Ordinal) != true)) return null;
            return pointer is not null && StepEdgePointer().Match(pointer) is { Success: true } match ? match.Groups[1].Value : null;
        }
        if (errors.Count == 0 || !errors.All(entry => entry.Code == "explainer/duplicate-reference" && EdgesPath(entry) is not null)) return;
        var uniquePaths = errors.Select(entry => EdgesPath(entry)!).Distinct(StringComparer.Ordinal).ToList();
        if (uniquePaths.Count > 8) return;

        var parsed = ExplainerParser.Parse(sourceText, inputPath, output);
        var (document, format, sourceMap) = (parsed.Document, parsed.Format, parsed.SourceMap);
        if (format == "markdown" && uniquePaths.Count != 1) return;
        if (uniquePaths.Any(pointer => !sourceMap[pointer].Truthy())) return;
        var changes = uniquePaths.Select(path =>
        {
            var edges = path[1..].Split('/').Aggregate(document, (value, key) => value is JsonArray list ? list[int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)] : value![key]);
            // [...new Set(edges)]: primitives by value, objects never equal another.
            var seen = new HashSet<string>(StringComparer.Ordinal);   // lookup only
            var unique = edges.AsArrayOrEmpty().Where(edge => edge is not JsonValue && edge is not null || seen.Add(Js.Stringify(edge))).Select(edge => edge?.DeepClone());
            return RepairChange.Replace(path, new JsonArray([.. unique]));
        }).ToList();
        var candidate = sourceText;
        if (format == "markdown")
        {
            var (path, value) = (changes[0].Path, changes[0].Value!.AsArray());
            var (start, end) = ((int)sourceMap[path]!["start"]!.D(), (int)sourceMap[path]!["end"]!.D());
            // The source map covers the step row. Edge IDs occupy its final cell.
            var row = sourceText[start..end];
            if (LastCell().Match(row) is not { Success: true } cell) return;
            var replacement = row[..cell.Index] + cell.Groups["prefix"].Value + string.Join(", ", value.Select(JoinPart)) + cell.Groups["suffix"].Value
                + row[(cell.Index + cell.Length)..];
            candidate = sourceText[..start] + replacement + sourceText[end..];
        }
        else
        {
            var replacements = changes.Select(change => (Start: (int)sourceMap[change.Path]!["start"]!.D(), End: (int)sourceMap[change.Path]!["end"]!.D(), change.Value)).ToList();
            Js.Sort(replacements, (a, b) => b.Start - a.Start);
            var boundary = sourceText.Length;
            foreach (var (start, end, value) in replacements)
            {
                if (end > boundary) return;
                candidate = candidate[..start] + Js.Stringify(value) + candidate[end..];
                boundary = start;
            }
        }
        bool verified;
        try
        {
            var prepared = prepareCandidate(candidate);
            verified = prepared is not null && Encoding.UTF8.GetByteCount(Js.Stringify(prepared)) <= MaxBundleBytes
                && prepared.Obj("preparedDiagrams").Obj("diagrams")?.All(entry => CleanChild(entry.Value, prepared["quality"])) != false
                && ExplainerCheck.Check(Utf8(ExplainerRender.Render(prepared["document"] as JsonObject ?? [], RenderExplainerOptions.FromBundle(prepared, null))),
                    checkNative: false)["ok"].Truthy();
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            verified = false;
        }
        if (!verified) return;
        var panelPrefix = replacementSpan?.PointerPrefix;
        JsonObject repairRoot;
        if (panelPrefix is null) repairRoot = document!.AsObject();
        else
        {
            repairRoot = document!["panels"]![int.Parse(panelPrefix.Split('/')[^1], System.Globalization.CultureInfo.InvariantCulture)]!.DeepClone().AsObject();
            if (document["diagram_type"] is { } diagramType) repairRoot["diagram_type"] = diagramType.DeepClone();   // undefined stays absent
        }
        List<RepairChange> authoredChanges = panelPrefix is null ? changes : [.. changes.Select(change => change with { Path = change.Path[panelPrefix.Length..] })];
        ReferenceRepair.AddVerifiedSceneRepair(repairRoot, diagnostics, "optional-step-edge-dedup", authoredChanges,
            "To keep each selected edge once in its original order, ", errors);
        // `({path, ...change}) => ({...change, path})` moves path after value in each panel-local change.
        if (panelPrefix is not null)
            foreach (var change in errors.SelectMany(entry => entry.Evidence.Obj("verifiedRepair")?["changes"].AsArrayOrEmpty() ?? []).OfType<JsonObject>())
                if (change.Remove("path", out var moved)) change["path"] = moved;
        if (format == "markdown")
        {
            var primary = errors.First(entry => entry.Evidence["verifiedRepair"].Truthy());
            primary.SupportedFixes.Add($"Set the edge IDs cell on line {Js.String(primary.Subject["line"])} to {string.Join(", ", changes[0].Value!.AsArray().Select(JoinPart))}.");
        }
    }

    // A prepared child whose native receipt is clean for the bundle's quality (:159-168).
    static bool CleanChild(JsonNode? child, JsonNode? quality)
    {
        var receipt = child?["checks"]?["check"];
        var composition = receipt?["composition"];
        var (issues, metrics) = (composition?["issues"], composition?["metrics"]);
        static bool Zero(JsonNode? value) => value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && v.D() == 0;
        return receipt?["ok"].Truthy() == true && JsonNode.DeepEquals(receipt["artifact"]?["sha256"], child!["sha256"])
            && JsonNode.DeepEquals(composition?["profile"], quality)
            && !(Js.String(quality) == "showcase"
                && (issues is not JsonArray { Count: 0 } || !Zero(metrics?["desktopReadabilityIssues"]) || !Zero(metrics?["viewportHeightIssues"])));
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
    public static void ValidatePreparedTargets(JsonObject document, JsonObject diagrams, ResourceOptions o) =>
        VisitDiagramTargets(document, (target, pointer, prefix, linePointer, fallbackPointer) =>
        {
            var own = o.SourceMap?[linePointer ?? pointer]?["line"];
            var fallback = fallbackPointer is null ? null : o.SourceMap?[fallbackPointer]?["line"];
            var line = (own.Truthy() ? (int)own!.D() : fallback.Truthy() ? (int)fallback!.D() : 1) + prefix.Count(c => c == '\n');
            ExplainerDiagrams.ValidateTarget(diagrams, target, new TargetOptions(o.SourceMap, o.SourcePath, pointer, line));
        });

    /// <summary>visitExplainerDiagramTargets (diagrams.mjs:852-897): `onTarget(target, pointer, prefix, linePointer?, fallbackPointer?)`.</summary>
    internal static void VisitDiagramTargets(JsonObject document, Action<JsonObject?, string, string, string?, string?> onTarget)
    {
        void OnTarget(JsonObject? target, string pointer, string prefix, string? linePointer = null, string? fallbackPointer = null) =>
            onTarget(target, pointer, prefix, linePointer, fallbackPointer);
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
