using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

/// <summary>
/// Port of renderers/shared/repository-evidence.mjs: verifies <c>meta.repository</c>, node <c>sources</c> and relationship
/// <c>citations</c> against a local clone
/// and returns the <c>sourceEvidence</c> payload the template embeds.
/// </summary>
/// <remarks>
/// Root identity (path-semantics.mjs <c>sameEntry</c>) is asked of git: after <c>rev-parse --show-toplevel</c>, an empty
/// <c>rev-parse --show-prefix</c> means the root is the top level. Stated deviation: <c>repository-evidence/root-identity-indeterminate</c>
/// is unreachable here; upstream reaches it only through a mocked <c>fs.statSync</c>.
/// </remarks>
internal static class RepositoryEvidence
{
    const RegexOptions Es = RegexOptions.ECMAScript | RegexOptions.CultureInvariant;
    const int MaxSourceBytes = 16 * 1024 * 1024;
    const int MaxBatchBytes = 64 * 1024 * 1024;
    static readonly Regex FullSha = new(@"^[a-fA-F0-9]{40}\z", Es);
    static readonly Regex FilesystemPath = new(@"^(?:[\\/]|~|\.{1,2}(?:[\\/]|\z)|[A-Za-z]:[\\/])", Es);
    static readonly Regex GitlabWebPath = new(@"^[A-Za-z0-9_.-]+(?:\/[A-Za-z0-9_.-]+)+\z", Es);
    static readonly Regex WebPath = new(@"^[A-Za-z0-9_.-]+\/[A-Za-z0-9_.-]+\z", Es);
    static readonly Regex TreeObject = new(@"^\d+ (?:blob|tree) [a-f0-9]+\z", Es);
    static readonly Regex LineBreak = new(@"\r\n?|\n", Es);
    static readonly Regex Backticked = new("`([^`]+)`", Es);
    static readonly Regex LabelPrefix = new(@"^(?:https?:\/\/|ssh:\/\/git@|git@)", Es);

    sealed record Blob(bool Missing, string? Type, double Size, string? Content);

    static Exception EvidenceFailure(DiagnosticSink sink, string code, string message, JsonObject? subject = null, JsonObject? evidence = null,
        IReadOnlyList<string>? supportedFixes = null)
    {
        var full = new JsonObject { ["surface"] = "repository-evidence" };
        foreach (var (key, value) in subject ?? []) full[key] = value?.DeepClone();
        return sink.ThrowDiagnosticError(message, [new(code, Severity.Error, message, full, evidence ?? new JsonObject(), [.. supportedFixes ?? []], null)]);
    }

    static GitRunner.Result RunGit(GitRunner git, DiagnosticSink sink, string root, params string[] args)
    {
        var result = git.Run(root, args, MaxSourceBytes);
        if (result.Error is { } error)
            throw EvidenceFailure(sink, "repository-evidence/git-unavailable", $"Could not run Git: {error}",
                evidence: new JsonObject { ["reason"] = error }, supportedFixes: ["install Git and ensure it is available on PATH"]);
        return result;
    }

    // Check types in one session, then read only blobs whose cited lines need
    // verification. Path-only references never require loading the file contents.
    static Dictionary<string, Blob>? PrefetchBlobs(GitRunner git, string root, JsMap<string, bool> objectNeedsContent)
    {
        var blobs = ReadBatchObjects(git, root, [.. objectNeedsContent.Keys], false);
        if (blobs is null) return null;
        var readable = objectNeedsContent.Entries
            .Where(e => e.Value && blobs.TryGetValue(e.Key, out var blob) && blob.Type == "blob" && blob.Size <= MaxSourceBytes)
            .Select(e => e.Key).ToList();
        var contents = ReadBatchObjects(git, root, readable, true);
        if (contents is not null) foreach (var (key, blob) in contents) blobs[key] = blob;
        // Failed or oversized reads fall back in source order to the original
        // per-file path, preserving its size limit and diagnostic behavior.
        return blobs;
    }

    static Dictionary<string, Blob>? ReadBatchObjects(GitRunner git, string root, List<string> objects, bool includeContent)
    {
        if (objects.Count == 0) return new(StringComparer.Ordinal);
        var result = git.Run(root, ["cat-file", includeContent ? "--batch" : "--batch-check"], MaxBatchBytes, string.Join('\n', objects) + "\n");
        if (result.Error is not null || result.Status != 0) return null;
        var buffer = result.Stdout;
        var utf8 = new UTF8Encoding(false);
        var blobs = new Dictionary<string, Blob>(StringComparer.Ordinal);   // lookup only, never enumerated
        var cursor = 0;
        foreach (var obj in objects)
        {
            var newline = Array.IndexOf(buffer, (byte)0x0a, cursor);
            if (newline < 0) return null;
            var header = utf8.GetString(buffer, cursor, newline - cursor);
            cursor = newline + 1;
            if (header.EndsWith(" missing", StringComparison.Ordinal)) { blobs[obj] = new(true, null, 0, null); continue; }
            var parts = header.Split(' ');
            var size = parts.Length > 2 ? Js.ToNumber(parts[2]) : double.NaN;
            if (parts.Length != 3 || !IsSafeInteger(size) || size < 0) return null;
            string? content = null;
            if (includeContent)
            {
                if (cursor + size >= buffer.Length || buffer[cursor + (int)size] != 0x0a) return null;
                content = utf8.GetString(buffer, cursor, (int)size);
                cursor += (int)size + 1;
            }
            blobs[obj] = new(false, parts[1], size, content);
        }
        return blobs;
    }

    static bool IsSafeInteger(double d) => double.IsFinite(d) && d == Math.Floor(d) && Math.Abs(d) <= 9007199254740991;

    static string GitValue(GitRunner git, DiagnosticSink sink, string root, string[] args, string failure)
    {
        var result = RunGit(git, sink, root, args);
        if (result.Status != 0)
            throw EvidenceFailure(sink, "repository-evidence/git-command", failure,
                evidence: new JsonObject { ["gitArgs"] = new JsonArray([.. args.Select(a => (JsonNode)a)]), ["exitCode"] = result.Status },
                supportedFixes: ["use the intended local Git repository and verify its origin and revision"]);
        // Removes Git's record terminator without changing whitespace in a path (`replace(/\n$/, '')`: one \n, \r kept).
        var text = result.Text;
        return text.EndsWith('\n') ? text[..^1] : text;
    }

    static string VerifiedSourcePath(DiagnosticSink sink, JsonNode? value, string where)
    {
        var authoredPath = value.Truthy() ? Js.PrimitiveString(value) : "";   // String(value || '')
        if (authoredPath is "." or "./") return ".";
        // Match code-analysis directory anchors while keeping internal dot/parent
        // segments forbidden. These are syntax aliases, not filesystem traversal.
        var sourcePath = authoredPath.StartsWith("./", StringComparison.Ordinal) ? authoredPath[2..] : authoredPath;
        if (sourcePath.EndsWith('/')) sourcePath = sourcePath[..^1];
        // path-contract-allow: git-path -- Git tree entries use repository-relative POSIX syntax.
        if (sourcePath.Length == 0 || sourcePath.StartsWith('/') || sourcePath.Contains('\\') || sourcePath.Any(c => c is < ' ' or '\u007f'))
            throw EvidenceFailure(sink, "repository-evidence/path-invalid", $"{where} must be a repo-relative POSIX path.",
                new JsonObject { ["path"] = where }, new JsonObject { ["authoredPath"] = sourcePath },
                ["use a repository-relative path with forward slashes"]);
        var segments = sourcePath.Split('/');
        if (segments.Any(segment => segment is "" or "." or "..") || segments[0] == ".git")
            throw EvidenceFailure(sink, "repository-evidence/path-escape", $"{where} must stay inside the repository and may not address .git.",
                new JsonObject { ["path"] = where }, new JsonObject { ["authoredPath"] = sourcePath },
                ["remove empty, dot, parent, or .git path segments"]);
        return string.Join('/', segments);
    }

    static string SourceObject(string revision, string sourcePath) => $"{revision}:{(sourcePath == "." ? "" : sourcePath)}";

    static string[] SourceLines(string content)
    {
        var lines = LineBreak.Split(content);
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    // ---- comment-only citations -------------------------------------------------------------------------------------
    sealed record CommentSyntax(string[] Line, string? Open, string? Close, bool Strings = true);

    static readonly (Regex Pattern, CommentSyntax Syntax)[] CommentSyntaxes =
    [
        (JsRegex.Rx(@"\.(?:[cm]?[jt]sx?|rs|go|c|h|cc|cpp|cxx|hpp|java|cs|kt|kts|swift|php|scala|dart|groovy|zig|proto|scss|less)$", true), new(["//"], "/*", "*/")),
        (JsRegex.Rx(@"\.css$", true), new([], "/*", "*/")),
        (JsRegex.Rx(@"\.(?:py|pyi|sh|bash|zsh|rb|pl|pm|r|ex|exs|ya?ml|toml|dockerfile|mk|cmake)$", true), new(["#"], null, null)),
        (JsRegex.Rx(@"^(?:Dockerfile(?:\.[^/]+)?|Makefile|GNUmakefile)$", true), new(["#"], null, null)),
        (JsRegex.Rx(@"\.sql$", true), new(["--"], "/*", "*/")),
        (JsRegex.Rx(@"\.(?:lua|hs)$", true), new(["--"], null, null)),
        (JsRegex.Rx(@"\.(?:html?|xml|svg|vue|svelte)$", true), new([], "<!--", "-->", false)),
    ];
    static readonly Regex RustFile = JsRegex.Rx(@"\.rs$", true);
    static readonly Regex JavaScriptFile = JsRegex.Rx(@"\.[cm]?[jt]sx?$", true);

    // LastCode[n]: the last line up to line n that holds code; null for a format without an entry above.
    sealed record LineIndex(string[] Lines, int[]? LastCode)
    {
        public bool CommentOnly(double start, double end) => LastCode is not null && start >= 1 && end >= start && end < LastCode.Length && LastCode[(int)end] < start;
    }

    static bool IsWord(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '$';   // [\w$]
    static bool StartsAt(string line, string? token, int at) => token is not null && string.CompareOrdinal(line, at, token, 0, token.Length) == 0;

    // indexLines: one pass per pinned file. A range contains no code when the last code line at its end precedes its start.
    static LineIndex IndexLines(string sourcePath, string content, bool classify)
    {
        var lines = SourceLines(content);
        var name = sourcePath[(sourcePath.LastIndexOf('/') + 1)..];
        var syntax = classify ? CommentSyntaxes.FirstOrDefault(entry => entry.Pattern.IsMatch(name)).Syntax : null;
        if (syntax is null) return new(lines, null);
        var (rust, javascript) = (RustFile.IsMatch(name), JavaScriptFile.IsMatch(name));
        var lastCode = new int[lines.Length + 1];
        var depth = 0;
        char? quote = null;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var code = quote is not null;
            var canStartRegex = true;
            for (var i = 0; i < line.Length;)
            {
                var ch = line[i];
                if (depth > 0)
                {
                    if (StartsAt(line, syntax.Close, i)) { depth--; i += syntax.Close!.Length; }
                    else if (rust && StartsAt(line, syntax.Open, i)) { depth++; i += syntax.Open!.Length; }
                    else i++;
                    continue;
                }
                if (quote is not null)
                {
                    if (ch == quote) quote = null;
                    i += ch == '\\' ? 2 : 1;
                    canStartRegex = false;
                    continue;
                }
                if (Js.IsSpace(ch)) { i++; continue; }
                if (StartsAt(line, syntax.Open, i)) { depth++; i += syntax.Open!.Length; continue; }
                if (syntax.Line.Any(prefix => StartsAt(line, prefix, i))) break;
                code = true;
                var singleQuote = ch == '\'' && (!rust || line.ElementAtOrDefault(i + 2) == '\'' || line.ElementAtOrDefault(i + 1) == '\\');
                if (syntax.Strings && (ch is '"' or '`' || singleQuote)) quote = ch;
                else if (javascript)
                {
                    // Skip escaped slashes and character classes in regex literals.
                    // A division operator must leave following comments visible.
                    if (ch == '/' && canStartRegex)
                    {
                        var inClass = false;
                        for (var j = i + 1; j < line.Length; j++)
                        {
                            if (line[j] == '\\') j++;
                            else if (line[j] == '[') inClass = true;
                            else if (line[j] == ']') inClass = false;
                            else if (line[j] == '/' && !inClass) { i = j; break; }
                        }
                        canStartRegex = false;
                    }
                    else if (char.IsAsciiLetter(ch) || ch is '_' or '$')
                    {
                        var start = i;
                        while (i + 1 < line.Length && IsWord(line[i + 1])) i++;
                        canStartRegex = line[start..(i + 1)] is "return" or "throw" or "case" or "yield" or "await" or "typeof" or "void" or "delete" or "new" or "in" or "of";
                    }
                    else canStartRegex = "({[,:;=!?&|+*%~^<>/-".Contains(ch);
                }
                i++;
            }
            if (quote != '`' || !javascript) quote = null;
            lastCode[index + 1] = code ? index + 1 : lastCode[index];
        }
        return new(lines, lastCode);
    }

    internal static bool IsCommentOrBlankRange(string sourcePath, string content, double start, double end) => IndexLines(sourcePath, content, true).CommentOnly(start, end);

    static Diagnostic CommentOnlyWarning(string at, JsonObject subject, JsonObject source, string revision)
    {
        var (line, endLine) = (source["line"]!.D(), source["endLine"]?.D());
        var span = endLine is { } end && end != line ? $"{Js.Num(line)}-{Js.Num(end)}" : Js.Num(line);
        var path = source.Str("path");
        var evidence = new JsonObject { ["sourcePath"] = path, ["line"] = source["line"]!.DeepClone() };
        if (endLine is not null) evidence["endLine"] = source["endLine"]!.DeepClone();
        evidence["revision"] = revision;
        var full = new JsonObject { ["surface"] = "repository-evidence" };
        foreach (var (key, value) in subject) full[key] = value?.DeepClone();
        return new("repository-evidence/comment-only-citation", Severity.Warning,
            $"{at} cites only comments or blank lines ({path}:{span}); cite executable code or a live call site for behavior claims.",
            full, evidence, ["expand or move the cited range to include executable code or the live call site"], null);
    }

    // /(?<![\w$])<symbol>(?![\w$])/ over the cited lines.
    static bool Names(string excerpt, string symbol)
    {
        for (var at = excerpt.IndexOf(symbol, StringComparison.Ordinal); at >= 0; at = excerpt.IndexOf(symbol, at + 1, StringComparison.Ordinal))
            if ((at == 0 || !IsWord(excerpt[at - 1])) && (at + symbol.Length == excerpt.Length || !IsWord(excerpt[at + symbol.Length]))) return true;
        return false;
    }

    sealed record Entry(JsonObject Node, int Index, string Collection, string Field, JsonArray Sources)
    {
        public bool Citations => Field == "citations";
    }

    // evidenceEntries: the `sources` of nodes, then the `citations` of relationships.
    static List<Entry> EvidenceEntries(DiagramType type, JsonObject diagram)
    {
        var entries = new List<Entry>();
        foreach (var (collection, field) in new[] { (type.SemanticCollection(), "sources"), (type.RelationshipCollection(), "citations") })
        {
            if (collection is null) continue;
            var index = -1;
            foreach (var item in diagram[collection].AsArrayOrEmpty())
            {
                index++;
                if (item is JsonObject node && node.Arr(field) is { Count: > 0 } sources) entries.Add(new(node, index, collection, field, sources));
            }
        }
        return entries;
    }

    /// <param name="warnings">Receives the comment-only citations; null skips that check.</param>
    public static JsonObject? Verify(DiagramType type, JsonObject diagram, string? repoRoot, DiagnosticSink sink, GitRunner? git = null, List<Diagnostic>? warnings = null)
    {
        var entries = EvidenceEntries(type, diagram);
        if (entries.Count == 0 && diagram.Obj("meta")?["repository"].Truthy() != true) return null;
        git ??= new GitRunner();
        var collection = type.SemanticCollection();

        var repository = diagram.Obj("meta")?.Obj("repository");
        if (repository is null)
            throw EvidenceFailure(sink, "repository-evidence/repository-required", "Repository evidence requires /meta/repository.",
                new JsonObject { ["path"] = "/meta/repository", ["diagramType"] = type.Name(), ["collection"] = collection },
                supportedFixes: ["add the pinned repository metadata or remove unpinned sources and citations"]);
        if (!FullSha.IsMatch(repository["revision"].Truthy() ? Js.PrimitiveString(repository["revision"]) : ""))
            throw EvidenceFailure(sink, "repository-evidence/revision-invalid", "/meta/repository/revision must be a full 40-character commit SHA.",
                new JsonObject { ["path"] = "/meta/repository/revision" }, new JsonObject { ["revision"] = repository["revision"]?.DeepClone() },
                ["pin one full 40-character commit SHA"]);
        var url = repository.Str("url");
        var provider = repository.Str("provider");
        if (RepositoryLocation.Parse(url, authored: true, provider) is not { } location)
        {
            // A filesystem path is the common authoring mistake: the field carries the
            // remote origin identity, which `git remote get-url origin` reports.
            var filesystemPath = FilesystemPath.IsMatch(repository["url"] is null ? "" : Js.PrimitiveString(repository["url"]));
            throw EvidenceFailure(sink, "repository-evidence/url-invalid",
                "/meta/repository/url must be a credential-free HTTP(S) or Git SSH repository address without query, fragment, or dot segments.",
                new JsonObject { ["path"] = "/meta/repository/url" },
                filesystemPath ? new JsonObject { ["authoredValueLooksLike"] = "local filesystem path; the expected value is the remote origin address" } : new JsonObject(),
                ["run `git remote get-url origin` inside --repo-root and declare that credential-free address", "use link_mode: local-only for internal repositories"]);
        }
        var linkMode = repository["link_mode"] is null ? "web" : repository.Str("link_mode");   // ?? 'web'
        if (linkMode is not ("web" or "local-only"))
            throw EvidenceFailure(sink, "repository-evidence/link-mode-invalid", "Repository link_mode must be web or local-only.");
        if (repository.ContainsKey("provider") && (provider is not ("github" or "gitee" or "gitlab") || provider != location.Provider))
            throw EvidenceFailure(sink, "repository-evidence/provider-invalid",
                "Repository provider must match its supported public host (github.com, gitee.com or gitlab.com); gitlab also names a self-managed GitLab host.",
                new JsonObject { ["path"] = "/meta/repository/provider" },
                supportedFixes: ["use the matching provider or omit provider and select link_mode: local-only"]);
        // GitLab projects may sit in nested groups; GitHub and Gitee are owner/repository.
        var webPath = location.Provider == "gitlab" ? GitlabWebPath : WebPath;
        var webUrl = webPath.IsMatch(location.Path) ? location.WebUrl : null;
        if (linkMode == "web" && webUrl is null)
            throw EvidenceFailure(sink, "repository-evidence/links-unsupported",
                "Web source links require a supported HTTPS URL or standard SSH on github.com, gitee.com or gitlab.com.",
                new JsonObject { ["path"] = "/meta/repository/url" },
                supportedFixes: ["use a canonical GitHub, Gitee, or GitLab HTTPS URL; declare provider: gitlab for a self-managed GitLab host",
                    "select link_mode: local-only to retain local verification without web links"]);
        if (string.IsNullOrEmpty(repoRoot))
            throw EvidenceFailure(sink, "repository-evidence/root-required",
                "This diagram declares source evidence. Pass --repo-root <repository> so Archify can verify it before rendering.",
                new JsonObject { ["path"] = "/meta/repository" }, supportedFixes: ["pass --repo-root with the matching local Git checkout"]);

        var requestedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));   // path.resolve
        // fs.realpathSync for diagnostic text: git resolves the physical root itself. ponytail: only a link on the final directory is
        // resolved; resolve every component if a diagnostic ever has to name a root reached through an intermediate link.
        string realRoot;
        if (Directory.Exists(requestedRoot) || File.Exists(requestedRoot))
            realRoot = new DirectoryInfo(requestedRoot).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? requestedRoot;
        else
        {
            // Node's message names the lstat that failed; exact when the missing component is the last one.
            var reason = $"ENOENT: no such file or directory, lstat '{requestedRoot}'";
            throw EvidenceFailure(sink, "repository-evidence/root-unreadable", $"Could not resolve evidence repository root \"{requestedRoot}\": {reason}",
                new JsonObject { ["repoRoot"] = requestedRoot }, new JsonObject { ["reason"] = reason }, ["pass one readable local repository directory"]);
        }
        var notRepository = $"Evidence root \"{realRoot}\" is not a Git repository.";
        var gitRoot = GitValue(git, sink, realRoot, ["rev-parse", "--show-toplevel"], notRepository);
        // Port-only call (sameEntry's stand-in): git prints "\n" at the top level, empty once the terminator is gone.
        if (GitValue(git, sink, realRoot, ["rev-parse", "--show-prefix"], notRepository).Length > 0)
            throw EvidenceFailure(sink, "repository-evidence/root-not-top-level", $"Evidence root must be the Git top-level directory: {gitRoot}",
                new JsonObject { ["repoRoot"] = realRoot }, new JsonObject { ["gitTopLevel"] = gitRoot }, [$"pass --repo-root {gitRoot}"]);
        var origin = Js.Trim(GitValue(git, sink, realRoot, ["remote", "get-url", "origin"], "Evidence repository must have an origin remote."));
        if (RepositoryLocation.Parse(origin, authored: false, provider)?.Identity != location.Identity)
        {
            var safeOrigin = RepositoryLocation.Redact(origin);
            throw EvidenceFailure(sink, "repository-evidence/origin-mismatch",
                $"Evidence repository origin {Js.Quote(safeOrigin)} does not match {Js.Quote(url!)}.",
                new JsonObject { ["repoRoot"] = realRoot }, new JsonObject { ["localOrigin"] = safeOrigin, ["authoredRepository"] = url },
                ["use the matching local checkout or correct the authored repository URL"]);
        }

        var revision = repository.Str("revision")!.ToLowerInvariant();   // FULL_SHA_RE passed: ASCII hex
        var commit = RunGit(git, sink, realRoot, "cat-file", "-t", revision);
        if (commit.Status != 0)
            throw EvidenceFailure(sink, "repository-evidence/revision-unavailable", $"Evidence revision {revision} is not available in the local repository.",
                new JsonObject { ["repoRoot"] = realRoot }, new JsonObject { ["revision"] = revision },
                ["fetch the pinned commit or pin an available full commit SHA"]);
        // Removed nodes and relationships describe code that no longer exists at `revision`; their
        // citations are checked against the declared merge-base instead.
        string? baseRevision = null;
        if (repository.ContainsKey("base_revision"))   // !== undefined
        {
            if (!FullSha.IsMatch(repository["base_revision"].Truthy() ? Js.PrimitiveString(repository["base_revision"]) : ""))
                throw EvidenceFailure(sink, "repository-evidence/base-revision-invalid", "/meta/repository/base_revision must be a full 40-character commit SHA.",
                    new JsonObject { ["path"] = "/meta/repository/base_revision" }, new JsonObject { ["baseRevision"] = repository["base_revision"]?.DeepClone() },
                    ["pin the merge-base as one full 40-character commit SHA"]);
            baseRevision = repository.Str("base_revision")!.ToLowerInvariant();
            if (RunGit(git, sink, realRoot, "cat-file", "-e", $"{baseRevision}^{{commit}}").Status != 0)
                throw EvidenceFailure(sink, "repository-evidence/base-revision-unavailable",
                    $"Evidence base revision {baseRevision} is not available in the local repository.",
                    new JsonObject { ["repoRoot"] = realRoot }, new JsonObject { ["baseRevision"] = baseRevision },
                    ["fetch the merge-base commit or pin an available full commit SHA"]);
        }
        string ElementRevision(JsonObject node) => node["change"] is JsonValue change && change.TryGetValue<string>(out var state) && state == "removed"
            && baseRevision is not null ? baseRevision : revision;

        if (Js.Trim(commit.Text) != "commit")
            throw EvidenceFailure(sink, "repository-evidence/revision-not-commit", $"Evidence revision {revision} must identify a commit object.",
                new JsonObject { ["repoRoot"] = realRoot }, new JsonObject { ["revision"] = revision, ["objectType"] = Js.Trim(commit.Text) },
                ["pin the full peeled commit SHA instead of a tag, tree or blob object ID"]);

        // The batch is an optimization only: every path, line-range, file and line
        // check still runs in source order in the verification loop below, so a
        // citation the batch cannot answer for never reorders the diagnostics.
        var citedObjects = new JsMap<string, bool>();
        foreach (var entry in entries)
        {
            var sources = entry.Sources;
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var at = $"/{entry.Collection}/{Js.Num(entry.Index)}/{entry.Field}/{Js.Num(sourceIndex)}";
                string sourcePath;
                try { sourcePath = sink.WithRecordingSuppressed(() => VerifiedSourcePath(sink, sources[sourceIndex]?["path"], $"{at}/path")); }
                catch (ArchifyDiagnosticException) { continue; }
                var obj = SourceObject(ElementRevision(entry.Node), sourcePath);
                citedObjects.Set(obj, citedObjects.Get(obj) || sources[sourceIndex]?["line"].Truthy() == true);
            }
        }
        var prefetchedBlobs = PrefetchBlobs(git, realRoot, citedObjects);
        // Removed elements can cite the same path at a different revision.
        var lineIndexes = new Dictionary<string, LineIndex>(StringComparer.Ordinal);   // lookup only

        var nodes = new JsonObject();
        var claims = new JsonArray();
        // Timeline and Waterfall v1 already used detail for free-form prose.
        var legacyDetail = type is DiagramType.Timeline or DiagramType.Waterfall && diagram["schema_version"] is JsonValue version
            && version.GetValueKind() == System.Text.Json.JsonValueKind.Number && version.D() == 1;
        var sourceDiagnostics = new List<Diagnostic>();
        var referenceCount = 0;
        foreach (var entry in entries)
        {
            var (node, sources) = (entry.Node, entry.Sources);
            var nodeSubject = new JsonObject { ["diagramType"] = type.Name(), ["collection"] = entry.Collection };
            if (entry.Citations)
            {
                nodeSubject["index"] = entry.Index;
                if (node["id"].Truthy()) nodeSubject["edgeId"] = node["id"]!.DeepClone();
            }
            else
            {
                // `componentId` shipped with the architecture-only path; keep it beside the
                // type-neutral `nodeId` so existing agent handling stays valid.
                nodeSubject["nodeId"] = node["id"]?.DeepClone();
                if (collection == "components") nodeSubject["componentId"] = node["id"]?.DeepClone();
            }
            var text = ElementDetails.ClaimText(node);
            var symbols = node["detail"].Truthy() && !legacyDetail ? Backticked.Matches(text).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList() : [];
            JsonObject Subject(string path)
            {
                var subject = new JsonObject { ["path"] = path };
                foreach (var (key, value) in nodeSubject) subject[key] = value?.DeepClone();
                return subject;
            }
            var verified = new JsonArray();
            var nodeRevision = ElementRevision(node);
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var authored = sources[sourceIndex];
                var at = $"/{entry.Collection}/{Js.Num(entry.Index)}/{entry.Field}/{Js.Num(sourceIndex)}";
                var where = $"{at}/path";
                try
                {
                    var source = new JsonObject { ["path"] = VerifiedSourcePath(sink, authored?["path"], where) };
                    if (authored?["line"].Truthy() == true) source["line"] = authored["line"]!.DeepClone();
                    if (authored?["end_line"].Truthy() == true) source["endLine"] = authored["end_line"]!.DeepClone();
                    if (authored?["label"].Truthy() == true) source["label"] = authored["label"]!.DeepClone();
                    var sourcePath = source.Str("path")!;
                    var line = source["line"] is { } l ? l.D() : (double?)null;
                    var endLine = source["endLine"] is { } e ? e.D() : (double?)null;
                    if (endLine is not null && line is null)
                        throw EvidenceFailure(sink, "repository-evidence/line-required", $"{at}/end_line requires line.", Subject($"{at}/end_line"),
                            supportedFixes: ["add line or remove end_line"]);
                    if (endLine < line)
                        throw EvidenceFailure(sink, "repository-evidence/line-range-invalid", $"{at}/end_line must be greater than or equal to line.", Subject(at),
                            new JsonObject { ["line"] = source["line"]!.DeepClone(), ["endLine"] = source["endLine"]!.DeepClone() },
                            ["use an end_line greater than or equal to line"]);
                    var obj = SourceObject(nodeRevision, sourcePath);
                    var prefetched = prefetchedBlobs?.GetValueOrDefault(obj);
                    var objectType = prefetched is not null
                        ? prefetched.Missing ? null : prefetched.Type
                        : RunGit(git, sink, realRoot, "cat-file", "-t", obj) is { Status: 0 } typed ? Js.Trim(typed.Text) : null;
                    if (objectType == "tree" && line is not null)
                        throw EvidenceFailure(sink, "repository-evidence/directory-line", $"{where} identifies a directory; only files have source lines.", Subject(at),
                            new JsonObject { ["sourcePath"] = sourcePath, ["revision"] = nodeRevision },
                            ["remove line and end_line for a directory reference, or cite a file inside the directory"]);
                    if (objectType is not ("blob" or "tree"))
                    {
                        // A promisor blob can exist in the pinned tree without being stored
                        // locally. Do not tell the caller to change a correct source path.
                        var tree = RunGit(git, sink, realRoot, "ls-tree", "-z", nodeRevision, "--", sourcePath);
                        var knownObject = tree.Status == 0 && tree.Text.Split('\0').Any(row =>
                        {
                            var separator = row.IndexOf('\t');
                            return row[(separator + 1)..] == sourcePath && TreeObject.IsMatch(separator < 0 ? row[..^1] : row[..separator]);
                        });
                        if (knownObject)
                            throw EvidenceFailure(sink, "repository-evidence/object-unavailable",
                                $"{where} exists at revision {nodeRevision}, but its content is unavailable in the local repository.", Subject(where),
                                new JsonObject { ["sourcePath"] = sourcePath, ["revision"] = nodeRevision },
                                ["explicitly fetch the pinned source objects into the local checkout, then retry verification"]);
                        throw EvidenceFailure(sink, "repository-evidence/file-missing", $"{where} does not identify a file or directory at revision {nodeRevision}.",
                            Subject(where), new JsonObject { ["sourcePath"] = sourcePath, ["revision"] = nodeRevision },
                            ["use a file or directory path that exists at the pinned revision"]);
                    }
                    if (line is not null)
                    {
                        if (!lineIndexes.TryGetValue(obj, out var index))
                        {
                            var content = prefetched?.Content;
                            if (content is null)
                            {
                                var shown = RunGit(git, sink, realRoot, "show", "--no-textconv", obj);
                                if (shown.Status != 0)
                                    throw EvidenceFailure(sink, "repository-evidence/file-unreadable", $"{where} could not be read at revision {nodeRevision}.", Subject(where),
                                        new JsonObject { ["sourcePath"] = sourcePath, ["revision"] = nodeRevision }, ["verify the pinned blob is readable in the local checkout"]);
                                content = shown.Text;
                            }
                            lineIndexes[obj] = index = IndexLines(sourcePath, content, warnings is not null);
                        }
                        var lineCount = index.Lines.Length;
                        var requestedLine = endLine ?? line.Value;   // source.endLine || source.line
                        if (requestedLine > lineCount)
                        {
                            var evidence = new JsonObject { ["sourcePath"] = sourcePath, ["line"] = source["line"]!.DeepClone() };
                            if (endLine is not null) evidence["endLine"] = source["endLine"]!.DeepClone();
                            evidence["requestedLine"] = (source["endLine"] ?? source["line"])!.DeepClone();
                            evidence["lineCount"] = lineCount;
                            evidence["revision"] = nodeRevision;
                            throw EvidenceFailure(sink, "repository-evidence/line-out-of-range",
                                $"{at} requests line {Js.Num(requestedLine)}, but {sourcePath} has {Js.Num(lineCount)} lines at revision {nodeRevision}.", Subject(at),
                                evidence,
                                [endLine is not null && line <= lineCount
                                    ? $"set end_line to {Js.Num(lineCount)}, the last line of {sourcePath}"
                                    : $"reread {sourcePath} ({Js.Num(lineCount)} lines) and cite the lines that show the fact"]);
                        }
                        if (warnings is not null && index.CommentOnly(line.Value, requestedLine)) warnings.Add(CommentOnlyWarning(at, Subject(at), source, nodeRevision));
                        if (symbols.Count > 0)
                        {
                            var excerpt = string.Join('\n', index.Lines[((int)line.Value - 1)..(int)requestedLine]);
                            symbols.RemoveAll(symbol => Names(excerpt, symbol));
                        }
                    }
                    symbols.Remove(sourcePath);
                    // A directory proves only the pinned tree path exists. Do not expand
                    // its descendants or imply that every file under it was inspected.
                    if (objectType == "tree") source["kind"] = "directory";
                    if (nodeRevision != revision) source["revision"] = nodeRevision;
                    if (linkMode == "web")
                        source["href"] = RepositoryLocation.SourceHref(location.Provider, webUrl!, nodeRevision, sourcePath, (int?)line, (int?)endLine,
                            objectType == "tree");
                    verified.Add(source);
                    referenceCount += 1;
                }
                catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
                {
                    // Independent citations can be repaired together. Keep the first
                    // diagnostic and source order; an invalid reference never verifies.
                    sourceDiagnostics.AddRange(error.Diagnostics);
                    // An unavailable Git process or an oversized read is not a bad
                    // citation. Stop rather than repeat that failure for every source.
                    if (error.Diagnostics.Any(d => d.Code == "repository-evidence/git-unavailable"))
                        throw sink.ThrowDiagnosticError(sourceDiagnostics[0].Message, sourceDiagnostics);
                }
            }
            if (symbols.Count > 0 && verified.Count == sources.Count)
            {
                var subject = nodeSubject.DeepClone().AsObject();
                subject["path"] = $"/{entry.Collection}/{Js.Num(entry.Index)}/{entry.Field}";
                sourceDiagnostics.Add(new("repository-evidence/uncited-symbol", Severity.Error,
                    $"The label and detail claim symbols absent from the cited lines: {string.Join(", ", symbols)}.", subject, [],
                    ["Cite the pinned line ranges containing each backtick-quoted symbol."], null));
            }
            if (!entry.Citations) nodes[node.Str("id") ?? "undefined"] = verified;
            if (node["detail"].Truthy() || entry.Citations)
            {
                var claim = new JsonObject { ["path"] = $"/{entry.Collection}/{Js.Num(entry.Index)}", ["text"] = text, ["sources"] = verified.DeepClone() };
                if (entry.Citations) claim["edgeKey"] = Js.Num(entry.Index);
                claims.Add(claim);
            }
        }
        if (sourceDiagnostics.Count > 0) throw sink.ThrowDiagnosticError(sourceDiagnostics[0].Message, sourceDiagnostics);
        if (nodes.Count == 0)
            throw EvidenceFailure(sink, "repository-evidence/source-required", $"/meta/repository requires at least one /{collection} source reference.",
                new JsonObject { ["path"] = "/meta/repository", ["diagramType"] = type.Name(), ["collection"] = collection },
                supportedFixes: [$"add at least one verified /{collection} source or remove repository metadata"]);

        var repositoryPayload = new JsonObject
        {
            ["url"] = linkMode == "web" ? webUrl : location.Url, ["revision"] = revision, ["shortRevision"] = revision[..7],
        };
        if (baseRevision is not null) { repositoryPayload["baseRevision"] = baseRevision; repositoryPayload["shortBaseRevision"] = baseRevision[..7]; }
        repositoryPayload["label"] = location.Provider == "github" ? location.Path : LabelPrefix.Replace(linkMode == "web" ? webUrl! : location.Url, "", 1);
        if (linkMode == "web") repositoryPayload["href"] = RepositoryLocation.TreeHref(location.Provider, webUrl!, revision);
        else repositoryPayload["linkMode"] = linkMode;
        var payload = new JsonObject
        {
            ["schemaVersion"] = 1, ["verified"] = true, ["repository"] = repositoryPayload, ["referenceCount"] = referenceCount, ["nodes"] = nodes,
        };
        if (claims.Count > 0) payload["claims"] = claims;
        return payload;
    }
}
