using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/external.mjs: existing tool reports → ordinary findings with explicit source provenance. Reads reports, manifests and
// bounded source snapshots; never runs a linter.
internal static partial class ExternalImport
{
    const long MaxReportBytes = 32 * 1024 * 1024, MaxSourceBytes = 2 * 1024 * 1024, MaxCaptureBytes = 32 * 1024 * 1024;
    const int MaxRecords = 100000;
    static readonly string[] Formats = ["eslint", "ruff", "sarif", "github-review"];

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.:-]{0,127}\z")] private static partial Regex SourceIdPattern();
    [GeneratedRegex(@"^[a-f0-9]{64}\z")] private static partial Regex Sha256Pattern();
    [GeneratedRegex("[^a-z-]+")] private static partial Regex NotSlug();

    internal sealed record Result(List<JsonObject> Diagnostics, List<JsonObject> Sources, List<JsonObject> EvidenceFiles);

    // config.external is present and not null (an explicit null is "no external sources").
    public static Result Import(string root, JsonObject config, JsonObject? facts)
    {
        var sources = ReadSettings(config["external"]);
        string? absRoot;
        try { absRoot = SourceText.RealPath(root); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { absRoot = null; }
        if (absRoot is null) throw ConfigError("External imports require a readable analysis root.");
        return new Importer(absRoot, config, facts).Run(sources);
    }

    static List<JsonObject> ReadSettings(JsonNode? external)
    {
        if (external is not JsonObject settings || settings["sources"] is not JsonArray list
            || settings.ContainsKey("severity") && settings.Str("severity") is not ("source" or "warning"))
            throw ConfigError("external must contain sources[] and an optional severity policy (source or warning).");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var sources = new List<JsonObject>();
        foreach (var node in list)
        {
            if (node is not JsonObject source || source.Str("id") is not { } id || !SourceIdPattern().IsMatch(id) || !ids.Add(id))
                throw ConfigError("Every external source needs a unique stable id (letters, digits, underscore, dot, colon or hyphen).");
            bool Blank(string key) => source.ContainsKey(key) && (source.Str(key) is not { } text || Js.Trim(text).Length == 0);
            if (!Formats.Contains(source.Str("format")) || string.IsNullOrEmpty(source.Str("file"))) throw ConfigError("Every external source needs a supported format and report file.", id);
            if (source.ContainsKey("pathBase") && source.Str("pathBase") is null) throw ConfigError("External pathBase must be a path string.", id);
            if (Blank("tool")) throw ConfigError("External tool must be a non-empty string.", id);
            if (Blank("author")) throw ConfigError("GitHub review author must be a non-empty login string.", id);
            if (source.ContainsKey("pathMappings") && (source["pathMappings"] is not JsonArray mappings
                || mappings.Any(m => m is not JsonObject || string.IsNullOrEmpty(m.Str("from")) || m.Str("to") is null)))
                throw ConfigError("External pathMappings must be an array of { from, to } path strings.", id);
            if (source.ContainsKey("relatedLocations") && source.Str("relatedLocations") is not ("owner" or "reference")) throw ConfigError("External relatedLocations must be \"owner\" or \"reference\".", id);
            if (source.ContainsKey("categories") && (source["categories"] is not JsonObject categories || categories.Any(c => c.Key != BoundaryCategory || !RuleIds(c.Value))))
                throw ConfigError($"External categories must map {BoundaryCategory} to a non-empty list of unique source rule ids.", id);
            sources.Add(source);
        }
        return sources;
    }

    // The one Archify category an imported rule may be counted under; its findings get the dimension architecture.
    const string BoundaryCategory = "architecture/boundary";

    static bool RuleIds(JsonNode? value) => value is JsonArray { Count: > 0 } rules && rules.All(r => !string.IsNullOrEmpty(r.Str())) && rules.Select(r => r.Str()).Distinct().Count() == rules.Count;

    static CodeAnalysisException ConfigError(string message, string? sourceId = null) =>
        Ca.Fail("external/config-invalid", message, new JsonObject { ["sourceId"] = sourceId }, null, "check config.external.sources and the versioned source manifest");

    static (JsonNode? data, string digest) ReadJson(string file, string sourceId, string kind)
    {
        JsonObject Subject() => new() { ["sourceId"] = sourceId, ["file"] = file };
        byte[] bytes;
        try
        {
            if (!Path.Exists(file)) throw new IOException($"ENOENT: no such file or directory, stat '{file}'");
            if (!File.Exists(file) || new FileInfo(file).Length > MaxReportBytes) throw new IOException("not a file, or exceeds the 32 MiB input limit");
            bytes = File.ReadAllBytes(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw Ca.Fail("external/input-unreadable", $"External {kind} cannot be read: {file}", Subject(), new JsonObject { ["reason"] = error.Message },
                "provide the configured report or manifest file", "split reports larger than 32 MiB");
        }
        var text = Encoding.UTF8.GetString(bytes);
        try { return (DiagramLoader.ParseNode(text.StartsWith('\uFEFF') ? text[1..] : text), Convert.ToHexStringLower(SHA256.HashData(bytes))); }
        catch (JsonException error)
        {
            throw Ca.Fail("external/input-not-json", $"External {kind} is not valid JSON: {file}", Subject(), new JsonObject { ["reason"] = error.Message }, "regenerate the structured report");
        }
    }

    static JsonObject? ReadManifest(JsonObject source, string root, string id)
    {
        if (!source.TryGetPropertyValue("manifest", out var value)) return null;
        var data = value.Str() is { } file ? ReadJson(Resolve(root, file), id, "manifest").data : value;
        if (data is not JsonObject manifest || !(R.IsNumber(manifest["schema_version"]) && manifest["schema_version"]!.D() == 1)) throw ConfigError("External manifests need schema_version: 1.", id);
        if (manifest["toolVersion"] is { } version && (version.Str() is not { } text || Js.Trim(text).Length == 0)) throw ConfigError("Manifest toolVersion must be a non-empty string or null.", id);
        if (manifest["configDigest"] is { } digest && !IsSha256(digest)) throw ConfigError("Manifest configDigest must be a lowercase SHA-256 digest or null.", id);
        if (manifest.ContainsKey("command") && manifest.Str("command") is null) throw ConfigError("Manifest command must be a string.", id);
        if (manifest.ContainsKey("exitCode") && !(Ca.IsInteger(manifest["exitCode"]) && manifest["exitCode"]!.D() >= 0)) throw ConfigError("Manifest exitCode must be a non-negative integer.", id);
        if (manifest.ContainsKey("scope") && (manifest["scope"] is not JsonObject scope || scope["files"] is not JsonArray files || files.Any(f => string.IsNullOrEmpty(f.Str()))
            || scope["complete"]?.GetValueKind() is not (JsonValueKind.True or JsonValueKind.False))) throw ConfigError("Manifest scope needs files[] and complete boolean.", id);
        if (manifest.ContainsKey("files") && (manifest["files"] is not JsonObject hashes || hashes.Any(entry => entry.Key.Length == 0 || !IsSha256(entry.Value))))
            throw ConfigError("Manifest files must map paths to lowercase SHA-256 hashes of the generated-time source.", id);
        return manifest;
    }

    static bool IsSha256(JsonNode? value) => value.Str() is { } text && Sha256Pattern().IsMatch(text);
    static string? Str(this JsonNode? value) => Ca.IsString(value) ? value!.GetValue<string>() : null;

    // path.resolve(base, path)
    static string Resolve(string @base, string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, @base));

    [GeneratedRegex("^file:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex FileScheme();
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]*:")] private static partial Regex AnyScheme();
    [GeneratedRegex(@"^[A-Za-z]:[\\/]")] private static partial Regex DrivePath();
    [GeneratedRegex("^/([A-Za-z]:/)")] private static partial Regex SlashDrive();

    // A producer's path → the repository-relative POSIX path, or why there is none.
    internal static (string? file, string? reason) RepoPath(string? raw, string pathBase, JsonArray? pathMappings, string root)
    {
        // A control character (a line break, an escape sequence) would reach the terminal, the task text and the page with the path.
        if (string.IsNullOrEmpty(raw) || raw.Any(char.IsControl)) return (null, "The source location has no supported file path.");
        var file = raw;
        if (FileScheme().IsMatch(file))
        {
            if (FileUrl.Parse(file) is not { } uri) return (null, "The source file URI could not be decoded.");
            if (uri.HasSearch || uri.HasHash) return (null, "File URIs with query or fragment components need an explicit local path.");
            if (Js.DecodeUriComponent(uri.PathName) is not { } decoded) return (null, "The source file URI could not be decoded.");
            if (decoded.Any(char.IsControl)) return (null, "The source file URI contains a control character.");
            file = SlashDrive().Replace(uri.Host.Length > 0 ? $"//{uri.Host}{decoded}" : decoded, "$1");
        }
        else if (AnyScheme().IsMatch(file) && !DrivePath().IsMatch(file)) return (null, "Non-file source URIs are retained in the original report; no network content is read.");
        file = file.Replace('\\', '/');
        static string Plain(string path) { path = path.Replace('\\', '/'); return path.EndsWith('/') ? path[..^1] : path; }
        foreach (var mapping in pathMappings.AsArrayOrEmpty().OrderByDescending(m => m.Str("from")!.Length))
        {
            var from = Plain(mapping.Str("from")!);
            if (file != from && !file.StartsWith($"{from}/", StringComparison.Ordinal)) continue;
            file = Plain(mapping.Str("to")!) + file[from.Length..];
            break;
        }
        if (DrivePath().IsMatch(file) && !OperatingSystem.IsWindows()) return (null, $"Producer path {raw} needs an explicit pathMappings root.");
        var relative = Path.GetRelativePath(root, Resolve(Resolve(root, pathBase), file));
        if (relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || Path.IsPathRooted(relative))
            return (null, $"Source path {raw} resolves outside the analyzed repository; configure its producer root explicitly.");
        // pathBase and pathMappings are the user's own, but they end up in the same places.
        if (relative.Any(char.IsControl)) return (null, "The configured pathBase or pathMappings put a control character in the path.");
        return (relative.Replace(Path.DirectorySeparatorChar, '/'), null);
    }

    // A native location in UTF-16 coordinates of the captured source (`lines`, null when the source is not available).
    internal static (JsonObject location, string? reason) NormalizedLocation(string file, JsonObject native, string[]? lines)
    {
        var location = new JsonObject { ["file"] = file };
        double? Number(string key) => native[key]?.D();
        if (Number("line") is not { } line)
            return (location, native.ContainsKey("column") || native.ContainsKey("endLine") || native.ContainsKey("endColumn") ? "positions without a start line cannot be mapped" : null);
        var endLine = Number("endLine") ?? line;
        if (endLine < line) return (location, "endLine precedes startLine");
        if (lines is not null && (line > lines.Length || endLine > lines.Length)) return (location, "reported line range is outside the captured source");
        location["line"] = line;
        location["endLine"] = endLine;
        var codePoints = native.Str("columnKind") == "unicodeCodePoints";
        var mapped = true;
        double? Convert(double? column, double at)
        {
            if (column is not { } c) return null;
            if (lines is null) { mapped &= !codePoints; return c; }
            var text = lines[(int)at - 1];
            if (codePoints)
            {
                var points = Js.CodePoints(text);
                if (c > points.Count + 1) { mapped = false; return null; }
                return points.Take((int)c - 1).Sum(p => p.Length) + 1;
            }
            mapped &= c <= text.Length + 1;
            return c;
        }
        var (column, endColumn) = (Convert(Number("column"), line), Convert(Number("endColumn"), endLine));
        if (!mapped || endLine == line && endColumn < column) return (location, "source columns cannot be mapped to a valid UTF-16 range");
        if (column is { } start) location["column"] = start;
        if (endColumn is { } end) location["endColumn"] = end;
        return (location, null);
    }

    static string RecordPosition(ReportRecord record)
    {
        static string Pad(JsonNode? value) => (value.Truthy() ? Js.String(value) : "0").PadLeft(12, '0');
        var parts = new JsonArray([.. record.Locations.Select(l => (JsonNode?)new JsonArray(l.Str("path"), Pad(l["line"]), Pad(l["column"])))]);
        parts.Add(new JsonArray(record.RuleId, record.Message, record.Pointer));
        return Js.Stringify(parts);
    }

    static JsonObject? ReviewOrigin(JsonObject? origin)
    {
        if (origin is null) return null;
        var output = new JsonObject();
        foreach (var key in new[] { "commentId", "commit", "originalCommit", "side", "messageId", "ruleGuid" }) if (origin.ContainsKey(key)) output[key] = R.Clone(origin[key]);
        if (origin["toolComponent"] is { } component) output["toolComponent"] = component.DeepClone();
        return output;
    }

    static string ToolSlug(string tool) => NotSlug().Replace(Js.ToLowerCase(tool), "-").Trim('-') is { Length: > 0 } slug ? slug : "tool";
    static JsonArray Clones(IEnumerable<JsonNode?> nodes) => R.Arr(nodes.Select(R.Clone));
    static JsonObject HashMap(IEnumerable<(string file, string hash)> entries) =>
        new(entries.OrderBy(e => e.file, StringComparer.Ordinal).Select(e => KeyValuePair.Create(e.file, (JsonNode?)e.hash)));

    sealed class Importer
    {
        readonly string root;
        readonly JsonObject? facts;
        readonly string? configuredSeverity;
        readonly Func<string, bool> excluded;
        readonly Dictionary<string, string> captured = new(StringComparer.Ordinal);
        readonly Dictionary<string, JsonObject> supplemental = new(StringComparer.Ordinal);
        readonly Dictionary<string, SourceText.Read> files = new(StringComparer.Ordinal);
        readonly Dictionary<string, Dictionary<int, string>> fingerprints = new(StringComparer.Ordinal);
        readonly List<JsonObject> diagnostics = [], contexts = [];
        long capturedBytes;

        public Importer(string root, JsonObject config, JsonObject? facts)
        {
            (this.root, this.facts) = (root, facts);
            configuredSeverity = config["external"].Str("severity");
            excluded = Glob.Matcher(Ca.StringItems(config["exclude"]));
            foreach (var f in facts?["files"].AsArrayOrEmpty() ?? []) if (f.Str("sourceText") is { } text) captured[f.Str("path")!] = text;
        }

        // A file's text as the facts captured it, or a bounded read of its own; `persist` publishes that read as evidence.
        SourceText.Read Source(string file, bool persist = false)
        {
            if (!files.TryGetValue(file, out var value)) files[file] = value = ReadSource(file);
            if (persist && value.Status == "ok" && !captured.ContainsKey(file))
                supplemental.TryAdd(file, new JsonObject { ["path"] = file, ["sourceText"] = value.Text, ["sha256"] = value.TextSha256 });
            return value;
        }

        SourceText.Read ReadSource(string file)
        {
            if (excluded(file)) return new("unverifiable", Reason: "file matches the analysis exclusion patterns");
            if (captured.TryGetValue(file, out var text))
            {
                var current = SourceText.ReadInside(root, file);
                return current.Text == text ? current : new("ok", text);
            }
            var target = Path.GetFullPath(file, root);
            var size = File.Exists(target) ? new FileInfo(target).Length : 0;
            if (size > MaxSourceBytes || capturedBytes + size > MaxCaptureBytes) return new("unverifiable", Reason: "supplemental source capture exceeds the per-file or per-run byte limit");
            var value = SourceText.ReadInside(root, file);
            if (value.Status != "ok") return value;
            if (value.Text!.Contains('\0')) return new("unverifiable", Reason: "binary source text is not captured");
            capturedBytes += Encoding.UTF8.GetByteCount(value.Text);
            return value;
        }

        public Result Run(List<JsonObject> sources)
        {
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            var recordCount = 0;
            foreach (var source in sources)
            {
                var (id, format) = (source.Str("id")!, source.Str("format")!);
                var (data, digest) = ReadJson(Resolve(root, source.Str("file")!), id, "report");
                var manifest = ReadManifest(source, root, id);
                var runs = format switch
                {
                    "eslint" => LintReports.Eslint(data),
                    "ruff" => LintReports.Ruff(data),
                    "sarif" => Sarif.Parse(data),
                    _ => LintReports.GithubReview(data, source, facts),
                };
                if (runs.Count == 0) throw ConfigError("A SARIF report with no runs cannot identify a checked source; regenerate a report containing its tool run.", id);
                var runKeys = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var run in runs)
                {
                    if (source.Str("tool") is { } expected && format != "github-review" && Js.ToLowerCase(expected) != Js.ToLowerCase(run.Tool))
                        throw Ca.Fail("external/tool-mismatch", $"Expected {expected}, but the report identifies {run.Tool}.", new JsonObject { ["sourceId"] = id }, null,
                            "select the correct report or update the expected tool in config.external.sources");
                    if (manifest.Str("toolVersion") is { } version && run.Version is not null && version != run.Version) throw ConfigError("The manifest tool version conflicts with the report tool version.", id);
                    recordCount += run.Records.Count;
                    if (recordCount > MaxRecords) throw ConfigError($"External reports exceed the {MaxRecords} diagnostic limit; split the configured sources into smaller runs.", id);
                    var occurrence = runKeys[run.Key] = runKeys.GetValueOrDefault(run.Key) + 1;
                    var sourceId = format == "sarif" ? $"{id}:run-{Ca.Sha256(run.Key)[..12]}{(occurrence > 1 ? $"-{occurrence}" : "")}" : id;
                    if (!usedIds.Add(sourceId)) throw ConfigError("Derived external source ids collide; choose distinct configured source ids.", id);
                    new RunImport(this, source, manifest, run, sourceId, occurrence, digest).Import();
                }
            }
            static List<JsonObject> By(string key, IEnumerable<JsonObject> items) => [.. items.OrderBy(i => i.Str(key), StringComparer.Ordinal)];
            return new(By("id", diagnostics), By("id", contexts), By("path", supplemental.Values));
        }

        // One tool run: its binding to the captured source, its records as findings and its context for analysis.external.
        sealed class RunImport(Importer owner, JsonObject source, JsonObject? manifest, ReportRun run, string sourceId, int occurrence, string digest)
        {
            readonly string format = source.Str("format")!;
            readonly List<(string Code, string Message)> notices = [.. run.Notices];
            readonly Dictionary<string, List<(bool bytes, string hash)>> evidence = new(StringComparer.Ordinal);
            readonly List<string> evidenceOrder = [];
            bool incomplete = run.Incomplete || occurrence > 1;

            bool Ai => format == "github-review";
            // Category mappings change how findings are grouped and counted, not their identity, severity or review digests.
            readonly List<string> boundaryRules = source.Str("format") == "github-review" ? [] : [.. Ca.StringItems(source["categories"]?[BoundaryCategory])];
            readonly bool referenceOnly = source.Str("relatedLocations") == "reference";

            void Notice(string code, string message) { if (notices.Count < 128 && !notices.Contains((code, message))) notices.Add((code, message)); }

            string? Normalize(string? raw)
            {
                var (file, reason) = RepoPath(raw, source.Str("pathBase") is { Length: > 0 } pathBase ? pathBase : ".", source["pathMappings"] as JsonArray, owner.root);
                if (file is not null) return file;
                incomplete = true;
                Notice("external/path-unresolved", reason!);
                return null;
            }

            // Manifest paths describe this repository, not the producer's cwd, so the report's pathBase does not apply to them.
            string ManifestPath(string raw) => RepoPath(raw, ".", null, owner.root).file
                ?? throw ConfigError("Manifest source and scope paths must identify files inside the analyzed repository.", source.Str("id"));

            void Expect(string? file, string hash, bool bytes)
            {
                if (file is null) return;
                if (!evidence.TryGetValue(file, out var list)) { evidence[file] = list = []; evidenceOrder.Add(file); }
                list.Add((bytes, hash));
            }

            string BindingFor(IReadOnlyList<string> files)
            {
                if (files.Count == 0) return "unverified";
                var verified = true;
                foreach (var file in files)
                {
                    var value = owner.Source(file);
                    if (value.Status != "ok" || !evidence.TryGetValue(file, out var expected)) { verified = false; continue; }
                    foreach (var (bytes, hash) in expected)
                    {
                        if (bytes && value.ByteSha256 is null) { verified = false; continue; }
                        if (bytes ? hash != value.ByteSha256 : !value.MatchesText(hash)) return "changed";
                    }
                    // The text with and without its signature both match; a report that names both has no single source.
                    if (expected.Where(e => !e.bytes).Select(e => e.hash).Distinct().Count() > 1) verified = false;
                }
                return verified ? "verified" : "unverified";
            }

            public void Import()
            {
                if (occurrence > 1) Notice("external/run-identity-ambiguous", "Multiple SARIF runs have the same tool and automation identity; their order disambiguates them.");
                if (manifest?["exitCode"] is { } exitCode && exitCode.D() > 1)
                {
                    incomplete = true;
                    Notice("external/tool-failed", $"The source manifest records exit code {Js.String(exitCode)}.");
                }
                foreach (var (path, text) in run.SourceTexts) Expect(Normalize(path), Ca.Sha256(text), bytes: false);
                foreach (var (path, hash) in run.SourceHashes) Expect(Normalize(path), hash, bytes: true);
                foreach (var (path, hash) in manifest?["files"] as JsonObject ?? []) Expect(ManifestPath(path), hash.Str()!, bytes: true);
                var reported = R.Sorted(run.Files.Select(Normalize).OfType<string>().Distinct());
                var scope = manifest?["scope"] as JsonObject;
                var scopeFiles = scope is null ? reported : R.Sorted(Ca.StringItems(scope["files"]).Select(ManifestPath).Distinct());
                if (scope is not null && reported.Except(scopeFiles).Any())
                {
                    incomplete = true;
                    Notice("external/scope-mismatch", "A reported file is outside the source manifest scope.");
                }
                var complete = scope?["complete"]!.GetValue<bool>();
                List<string> allFiles = [.. scopeFiles.Concat(evidenceOrder).Distinct()];
                var binding = BindingFor(allFiles);
                if (allFiles.Count == 0 && complete == true && manifest!["files"] is JsonObject) binding = "verified";

                var code = $"{(Ai ? "external" : "conventions")}/{ToolSlug(run.Tool)}";
                var severityPolicy = Ai ? "warning" : owner.configuredSeverity ?? "warning";
                var settingsDigest = Ca.Sha256(Js.Stringify(new JsonObject
                {
                    ["format"] = format, ["tool"] = run.Tool, ["severityPolicy"] = severityPolicy, ["pathBase"] = source.Str("pathBase") is { Length: > 0 } pathBase ? pathBase : ".",
                    ["pathMappings"] = R.Clone(source["pathMappings"]) ?? new JsonArray(), ["author"] = R.Clone(source["author"]),
                }));
                var revision = format == "sarif" ? 2 : 1;
                var toolVersion = manifest.Str("toolVersion") ?? run.Version;
                ImportRecords(code, severityPolicy, settingsDigest, revision, toolVersion, binding);

                if (binding == "changed") Notice("external/source-changed", "The captured source differs from the source bound to the report.");
                else if (binding != "verified") Notice("external/source-unverified", "The report does not prove it was generated from this captured source snapshot.");
                if (complete is null) Notice("external/scope-unknown", "The report does not establish its full scan scope or successful coverage.");
                var context = new JsonObject
                {
                    ["id"] = sourceId, ["code"] = code, ["format"] = format, ["tool"] = run.Tool, ["toolVersion"] = toolVersion,
                    ["adapterRevision"] = revision, ["identityRevision"] = revision, ["reportSha256"] = digest,
                    ["severityPolicy"] = severityPolicy, ["importSettingsDigest"] = settingsDigest, ["configDigest"] = R.Clone(manifest?["configDigest"]),
                    ["status"] = incomplete ? "partial" : "imported",
                    ["coverage"] = new JsonObject { ["files"] = Ca.Strings(scopeFiles), ["complete"] = incomplete ? false : complete },
                    ["binding"] = binding, ["suppressed"] = run.Suppressed,
                    ["notices"] = R.Arr(notices.Select(n => new JsonObject { ["code"] = n.Code, ["message"] = n.Message })),
                };
                // A file whose report and manifest name different hashes has no single generated-time hash to publish.
                foreach (var (key, bytes) in new[] { ("sourceHashes", true), ("sourceTextHashes", false) })
                {
                    var single = evidence.Select(e => (e.Key, hashes: e.Value.Where(a => a.bytes == bytes).Select(a => a.hash).Distinct().ToList())).Where(e => e.hashes.Count == 1).ToList();
                    if (single.Count > 0) context[key] = HashMap(single.Select(e => (e.Key, e.hashes[0])));
                }
                if (manifest.Str("command") is { Length: > 0 } command) context["command"] = command;
                context["reportFile"] = source.Str("file");
                if (boundaryRules.Count > 0) context["categories"] = new JsonObject { [BoundaryCategory] = Ca.Strings(R.Sorted(boundaryRules)) };
                if (run.RuleOutcomes is { } outcomes) context["ruleOutcomes"] = outcomes;
                owner.contexts.Add(context);
            }

            void ImportRecords(string code, string severityPolicy, string settingsDigest, int revision, string? toolVersion, string binding)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var seenDuplicates = new HashSet<string>(StringComparer.Ordinal);
                var identities = new Dictionary<string, int>(StringComparer.Ordinal);
                // Sort physical occurrences so a report's output ordering does not reassign ids.
                foreach (var record in run.Records.OrderBy(RecordPosition, StringComparer.Ordinal))
                {
                    var (locations, usable) = MapLocations(record);
                    var nativeLocations = Clones(record.Locations);
                    var suggestions = Ca.Strings(record.Suggestions);
                    var review = ReviewOrigin(record.Origin);
                    var duplicateKey = Js.Stringify(new JsonArray(record.RuleId, record.Message, R.Clone(record.OriginalSeverity), locations.Count > 0 ? Clones(locations) : nativeLocations.DeepClone(),
                        record.Fingerprint, suggestions.DeepClone(), record.HelpUri, R.Clone(review)));
                    // Under reference ownership a related-only result and one whose primary failed to resolve own different components, so
                    // they are not duplicates even when their resolved locations agree.
                    static bool HasPrimary(List<JsonObject> list) => list.Any(l => l.Str("role") != "related");
                    if (!seen.Add(referenceOnly && !HasPrimary(locations) ? Js.Stringify(new JsonArray(duplicateKey, HasPrimary(record.Locations))) : duplicateKey)) continue;
                    // A result kept only because of that split is numbered apart: every other finding keeps its id in both modes.
                    var ownershipSplit = !seenDuplicates.Add(duplicateKey);
                    var recordFiles = locations.Select(l => l.Str("file")!).ToList();
                    var recordBinding = binding == "changed" ? "changed" : usable ? BindingFor(recordFiles) : "unverified";
                    var fingerprint = !string.IsNullOrEmpty(record.Fingerprint) ? record.Fingerprint : FallbackFingerprint(locations, record);
                    var component = record.Origin?["toolComponent"];
                    var ambiguous = component?["identityAmbiguous"].Truthy() == true;
                    var identityParts = new JsonArray(sourceId);
                    if (component is not null) identityParts.Add(ambiguous ? new JsonArray(component.Str("name"), R.Clone(component["index"])) : JsonValue.Create(component.Str("guid") ?? component.Str("name")));
                    identityParts.Add(record.RuleId);
                    identityParts.Add(Ca.Strings(recordFiles));
                    identityParts.Add(record.FingerprintPartial ? new JsonArray(fingerprint, FallbackFingerprint(locations, record)) : JsonValue.Create(fingerprint));
                    var identity = Js.Stringify(identityParts);
                    if (ownershipSplit) identity = Js.Stringify(new JsonArray("ownership-split", identity));
                    var ordinal = identities[identity] = identities.GetValueOrDefault(identity) + 1;
                    var id = $"{(Ai ? "EXT" : "CONV")}-{Ca.Sha256($"{identity}:{ordinal}")[..12]}";
                    var severity = severityPolicy == "warning" ? (record.Severity == "info" && !Ai ? "info" : "warning") : record.Severity;
                    var primary = locations.Find(l => l.Str("role") != "related")?.DeepClone().AsObject() ?? [];
                    primary.Remove("role");

                    var external = new JsonObject { ["sourceId"] = sourceId, ["tool"] = run.Tool, ["ruleId"] = record.RuleId, ["originalSeverity"] = R.Clone(record.OriginalSeverity) };
                    if (record.SeverityDefaulted) external["severityDefaulted"] = true;
                    if (!string.IsNullOrEmpty(record.HelpUri)) external["helpUri"] = record.HelpUri;
                    external["reportPointer"] = record.Pointer;
                    external["identityRevision"] = revision;
                    external["fingerprint"] = fingerprint;
                    external["binding"] = recordBinding;
                    if (ComparisonLine(record, recordBinding, locations, primary) is { } comparisonLine) external["comparisonLineSha256"] = comparisonLine;
                    if (referenceOnly) external["relatedLocations"] = "reference";
                    var boundary = record.RuleId is not null && boundaryRules.Contains(record.RuleId);
                    if (boundary) external["category"] = BoundaryCategory;
                    var claim = new JsonArray(run.Tool, toolVersion, R.Clone(manifest?["configDigest"]), revision, revision, settingsDigest, record.RuleId, record.Message,
                        R.Clone(record.OriginalSeverity), severity, record.HelpUri, suggestions.DeepClone(), R.Clone(review));
                    if (format == "sarif") claim.Add(Clones(locations));
                    if (ambiguous) claim.Add(digest);
                    external["reviewDigest"] = Ca.Sha256(Js.Stringify(claim));
                    external["locations"] = Clones(locations);
                    var origin = record.Origin?.DeepClone().AsObject() ?? [];
                    origin["nativeLocations"] = nativeLocations;
                    external["origin"] = origin;
                    if (record.Suggestions.Count > 0) external["suggestions"] = suggestions.DeepClone();

                    var subject = primary;
                    if (locations.Count > 1 || locations.Any(l => l.Str("role") == "related")) subject["locations"] = Clones(locations);
                    var diagnostic = new JsonObject
                    {
                        ["id"] = id, ["code"] = code, ["dimension"] = Ai ? "external-review" : boundary ? "architecture" : "conventions", ["severity"] = severity, ["confidence"] = null,
                        ["message"] = record.Message, ["subject"] = subject, ["evidence"] = new JsonObject { ["sourceId"] = sourceId, ["reportPointer"] = record.Pointer },
                        ["supportedFixes"] = suggestions, ["external"] = external,
                    };
                    // A lint rule may depend on other lines of its cited files: snippets locate it, acceptance hashes whole files.
                    var cited = R.Sorted(recordFiles.Distinct());
                    if (usable && cited.Count > 0 && cited.All(f => owner.Source(f).Status == "ok"))
                        diagnostic["evidenceDigest"] = new JsonObject
                        {
                            ["files"] = Ca.Strings(cited), ["sha256"] = Ca.Sha256(Js.Stringify(R.Arr(cited.Select(f => new JsonArray(f, owner.Source(f).TextSha256))))),
                        };
                    owner.diagnostics.Add(diagnostic);
                }
            }

            (List<JsonObject> locations, bool usable) MapLocations(ReportRecord record)
            {
                var usable = record.Locations.Any(l => l.Str("role") != "related");
                var locations = new List<JsonObject>();
                foreach (var native in record.Locations)
                {
                    if (Normalize(native.Str("path")) is not { } file) { usable = false; continue; }
                    JsonObject mapped;
                    if (native["noSource"].Truthy()) { mapped = new JsonObject { ["file"] = file }; usable = false; }
                    else
                    {
                        var value = owner.Source(file, persist: true);
                        if (value.Status != "ok") { usable = false; Notice("external/evidence-unavailable", $"{file}: {value.Reason}"); }
                        (mapped, var reason) = NormalizedLocation(file, native, value.Status == "ok" ? value.Lines : null);
                        if (reason is not null) { usable = false; incomplete = true; Notice("external/location-unverifiable", $"{file}: {reason}"); }
                    }
                    if (native.Str("role") is { } role) mapped["role"] = role;
                    locations.Add(mapped);
                }
                return (locations, usable);
            }

            // A comparison-only anchor, kept apart from finding ids and approval digests.
            string? ComparisonLine(ReportRecord record, string binding, List<JsonObject> locations, JsonObject primary)
            {
                if (format != "eslint" || binding != "verified" || locations.Count != 1 || primary["line"] is not { } line || primary["column"] is null || primary["endLine"]!.D() != line.D()) return null;
                var value = owner.Source(primary.Str("file")!);
                return value.Status == "ok" && line.D() <= value.Lines.Length ? Ca.Sha256(value.Lines[(int)line.D() - 1]) : null;
            }

            string FallbackFingerprint(List<JsonObject> locations, ReportRecord record)
            {
                var anchors = R.Arr(locations.Select(location =>
                {
                    var file = location.Str("file")!;
                    var value = owner.Source(file);
                    if (value.Status != "ok" || location["line"] is not { } lineNode) return new JsonArray(file, "unlocated");
                    if (!owner.fingerprints.TryGetValue(file, out var hashes)) owner.fingerprints[file] = hashes = LineFingerprints.Of(value.Text!);
                    var line = (int)lineNode.D();
                    var text = line <= value.Lines.Length ? value.Lines[line - 1] : "";
                    JsonNode? column = location["column"] is { } c ? text[..Math.Min((int)c.D() - 1, text.Length)].Count(ch => ch is not (' ' or '\t')) : null;
                    return new JsonArray(file, hashes.GetValueOrDefault(line) ?? "unlocated", column);
                }));
                return $"archify-line-context/v1:{Ca.Sha256(Js.Stringify(new JsonArray(anchors, anchors.Count > 0 ? null : record.Message)))}";
            }
        }
    }
}
