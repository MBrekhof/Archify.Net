using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Context = Archify.Net.ExplainerShorthand.Context;

namespace Archify.Net;

/// <summary>preparePanelPatch's options. ExpectedArtifact is the validated original's {sha256, bytes}.</summary>
public sealed record PatchRequest(string ArtifactPath, string PanelId, string ReplacementPath, string? RepoRoot = null, string? Quality = null,
    string? WritingMode = null, JsonObject? ExpectedArtifact = null);

/// <summary>A prepared panel patch: the new bundle, its draft, and the original's identity.</summary>
public sealed record PatchResult(JsonObject Bundle, string SourceText, string SourcePath, string PreviousRevision, string PreviousSourceSha256, string PanelId)
{
    public JsonObject ToJson() => new()
    {
        ["bundle"] = Bundle.DeepClone(), ["sourceText"] = SourceText, ["sourcePath"] = SourcePath, ["previousRevision"] = PreviousRevision,
        ["previousSourceSha256"] = PreviousSourceSha256, ["panelId"] = PanelId,
    };
}

// archify 3.5.0 explainer/patch.mjs: one authored stable panel replaced, every immutable resource outside it retained.
internal static partial class ExplainerPatch
{
    [GeneratedRegex(@"\A/blocks/[0-9]+\z")] private static partial Regex BlockPointer();

    // fail (:13-16); an undefined panelId leaves the key out
    static Exception Fail(string reason, string message, string input, string? panelId, string example)
    {
        var subject = new JsonObject { ["input"] = input };
        if (panelId is not null) subject["panelId"] = panelId;
        subject["line"] = 1;
        subject["component"] = "panel";
        return new ArchifyDiagnosticException(message, [Diagnostic.Normalize(new($"explainer/patch-{reason}", Severity.Error, message, subject,
            new JsonObject { ["reason"] = reason, ["example"] = example }, [example], null))]);
    }

    // embedded (:17-27): exactly one <script id=…> of type application/json in the page's DOM view. Not ported (decision 2): the
    // selected-content clone budget the view does not keep.
    static JsonNode? Embedded(string html, string id, string input)
    {
        var matches = (ExplainerCheck.FindExplainerMarkup(html)?.Scripts ?? []).Where(script => script.Attrs.GetValueOrDefault("id") == id).ToList();
        if (matches.Count != 1 || matches[0].Attrs.GetValueOrDefault("type") != "application/json")
            throw Fail("payload", "The artifact must contain one original draft and prepared resource payload.", input, null, "Use an artifact produced by the formal explainer CLI.");
        var parsed = ExplainerJson.Parse(matches[0].Text, out string? error);
        if (error is not null) throw Fail("payload", "Embedded draft payload is invalid.", input, null, "Rebuild the artifact from its original draft.");
        return parsed;
    }

    // matchesLiveDraft (:29-42): the draft file still holds exactly the embedded draft's bytes (a regular file, not a link).
    static bool MatchesLiveDraft(string? sourcePath, string sourceText)
    {
        if (string.IsNullOrEmpty(sourcePath)) return false;
        var expected = Encoding.UTF8.GetBytes(sourceText);
        try
        {
            var info = new FileInfo(sourcePath);
            if (!info.Exists || ExplainerSources.IsLink(info.Attributes, () => info.LinkTarget) || info.Length != expected.Length) return false;
            return File.ReadAllBytes(sourcePath).AsSpan().SequenceEqual(expected);
        }
        catch (Exception) { return false; }
    }

    static readonly string[] DraftExtensions = [".archify.md", ".archify.json", ".md", ".json"];

    // recoverSiblingDraft (patch.mjs): a trimmed page omits its draft, so the draft is read from a file in the folder of the page, then in
    // the retained base folder: first under the name of the document or the page, then any draft file. Only a regular file (no link) of at
    // most 16 MiB whose bytes hash to the retained identity counts. Path is null when there is none; Searched lists what was tried.
    static (string? Path, string? Text, List<string> Searched) RecoverDraft(string artifactPath, string directory, JsonObject previous)
    {
        var expected = previous["source"].Str("sha256");
        var searched = new List<string>();
        string[] stems = [.. new[] { previous["document"]?["meta"].Str("id"), Path.GetFileNameWithoutExtension(artifactPath) }.OfType<string>().Where(stem => stem.Length > 0).Distinct()];
        string? Matching(string candidate)
        {
            searched.Add(Path.GetFileName(candidate));
            try
            {
                var info = new FileInfo(candidate);
                if (!info.Exists || ExplainerSources.IsLink(info.Attributes, () => info.LinkTarget) || info.Length > 16 * 1024 * 1024) return null;
                var bytes = File.ReadAllBytes(candidate);
                return ExplainerSources.Sha256(bytes) == expected ? Encoding.UTF8.GetString(bytes) : null;
            }
            catch (Exception) { return null; }
        }
        var baseDirectory = previous.Str("baseDir") is { Length: > 0 } baseDir ? Path.GetFullPath(Path.Combine(directory, baseDir)) : directory;
        foreach (var folder in new[] { directory, baseDirectory }.Distinct())
        {
            var named = stems.SelectMany(stem => DraftExtensions.Select(extension => stem + extension)).ToList();
            string[] entries;
            try { entries = [.. Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry))]; }
            catch (Exception) { entries = []; }
            foreach (var name in named.Concat(entries.Where(entry => !named.Contains(entry) && DraftExtensions.Any(extension => Js.ToLowerCase(entry).EndsWith(extension, StringComparison.Ordinal)))))
                if (Path.Combine(folder, name) is var candidate && Matching(candidate) is { } text) return (candidate, text, searched);
        }
        return (null, null, searched);
    }

    static JsonObject Merge(JsonNode? a, JsonNode? b)   // {...a, ...b}
    {
        var merged = new JsonObject();
        foreach (var source in new[] { a, b })
            foreach (var (key, value) in source as JsonObject ?? []) merged[key] = value?.DeepClone();
        return merged;
    }
    static JsonObject Keep(JsonObject map, HashSet<string> ids) => new(map.Where(kv => ids.Contains(kv.Key)).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone())));
    static string Key(JsonNode? entry) => $"{Js.String(entry?["kind"] ?? "undefined")}:{Js.String(entry?["id"] ?? "undefined")}";   // `${kind}:${id}`
    static string Lower(JsonNode? value) => Js.ToLowerCase(value.Truthy() ? Js.String(value) : "");   // String(x || '').toLowerCase()

    /// <summary>preparePanelPatch (:45-277).</summary>
    public static PatchResult Prepare(PatchRequest r) => PrepareCandidate(r, null);

    // preparePanelPatchCandidate (:49-277): replacementOverride replaces the replacement file's bytes (Buffer.from: a lone surrogate
    // becomes U+FFFD).
    static PatchResult PrepareCandidate(PatchRequest r, string? replacementOverride)
    {
        var (artifactPath, panelId) = (r.ArtifactPath, r.PanelId);
        var artifactBytes = File.ReadAllBytes(artifactPath);
        if (r.ExpectedArtifact is { } expected && (!(expected["bytes"] is JsonValue eb && eb.GetValueKind() == System.Text.Json.JsonValueKind.Number && eb.D() == artifactBytes.Length)
            || expected.Str("sha256") != ExplainerSources.Sha256(artifactBytes)))
            throw Fail("artifact-changed", "The original artifact changed after validation.", artifactPath, panelId, "Finish other writes to the artifact and retry the panel patch.");
        var html = Encoding.UTF8.GetString(artifactBytes);
        var embedded = Embedded(html, "archify-explainer-prepared", artifactPath);
        JsonNode? previousNode;
        try { previousNode = embedded is JsonObject packed ? ExplainerBundle.Unpack(packed) : embedded; }
        catch (Exception) { throw Fail("payload", "Embedded native diagram payload cannot be inflated.", artifactPath, panelId, "Rebuild the original artifact before patching."); }

        // The page names local files relative to itself; resolve them before reading or re-preparing.
        var pageDirectory = Path.GetDirectoryName(artifactPath) ?? "";
        JsonNode? Near(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? Path.GetFullPath(Path.Combine(pageDirectory, s)) : value?.DeepClone();
        var previous = previousNode as JsonObject;
        var draftText = previous.Str("sourceText");
        string? recoveredPath = null;
        if (previous is not null && draftText is null && previous["draftOmitted"] is JsonValue omitted && omitted.GetValueKind() == System.Text.Json.JsonValueKind.True)
        {
            (recoveredPath, draftText, var searched) = RecoverDraft(artifactPath, pageDirectory, previous);
            if (recoveredPath is null)
                throw Fail("payload", "The trimmed page omits the draft text and no matching draft file was found next to it.", artifactPath, panelId,
                    $"Keep one of these draft files next to the page and retry: {string.Join(", ", searched)}.");
        }
        if (previous is null || draftText is null || ExplainerBundle.Hash(draftText) != previous["source"].Str("sha256") || ExplainerPrepare.Digest(previous) != previous.Str("digest"))
            throw Fail("payload", "The embedded original draft is not bound to the prepared resources.", artifactPath, panelId, "Rebuild the original artifact before patching.");
        var draftSourcePath = recoveredPath ?? (Near(previous["sourcePath"]) is JsonValue dv && dv.TryGetValue<string>(out var ds) && ds.Length > 0 ? ds : null);
        var sourcePath = draftSourcePath ?? artifactPath;   // draft.sourcePath || artifactPath

        // The original snapshot establishes the patch range, including drafts saved before the current quality checks. Validate the
        // assembled draft below.
        var oldParsed = ExplainerPrepare.ParseValidated(draftText, sourcePath, null, "off", "standard");
        if (Js.Stringify(oldParsed.Document) != Js.Stringify(previous["document"]))
            throw Fail("payload", "The original draft and normalized document disagree.", artifactPath, panelId, "Rebuild the original artifact before patching.");
        var oldPanels = oldParsed.Document!["panels"]!.AsArray();
        var index = oldPanels.Select((panel, i) => (panel, i)).FirstOrDefault(p => p.panel.Str("id") == panelId, (null, -1)).Item2;
        if (index < 0) throw Fail("target", "The requested panel does not exist.", artifactPath, panelId, "Choose a stable panel id from the original artifact.");
        var range = oldParsed.SourceMap[$"/panels/{index}"];
        static bool Integer(JsonNode? n) => n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number && double.IsInteger(v.D());   // Number.isInteger
        if (!Integer(range?["start"]) || !Integer(range?["end"]))
            throw Fail("range", "The original draft has no replaceable panel range.", artifactPath, panelId, "Rebuild the artifact using the current parser.");
        var replacementBytes = replacementOverride is null ? File.ReadAllBytes(r.ReplacementPath) : ExplainerPrepare.Utf8(replacementOverride);
        var replacement = Encoding.UTF8.GetString(replacementBytes);
        if (!Encoding.UTF8.GetBytes(replacement).AsSpan().SequenceEqual(replacementBytes))
            throw Fail("source-encoding", "Panel replacement must contain valid UTF-8 bytes.", r.ReplacementPath, panelId, "Save the replacement panel as UTF-8 text.");
        var (start, end) = ((int)range!["start"]!.D(), (int)range["end"]!.D());
        var (prefix, suffix) = (draftText[..start], draftText[end..]);
        var patchedText = prefix + replacement + suffix;
        ExplainerPrepare.AssertSourceBudget(patchedText, r.ReplacementPath);
        var startLine = prefix.Count(c => c == '\n') + 1;
        // A final newline belongs to the replacement, but the line it starts belongs to the suffix.
        var endLine = startLine + (replacement.Length > 0 ? replacement[..^1] : "").Count(c => c == '\n');
        var span = new ReplacementSpan(startLine, endLine, prefix.Length - prefix.LastIndexOf('\n') - 1, r.ReplacementPath, $"/panels/{index}", panelId, oldParsed.Format);
        var replacementParsed = ExplainerParser.Parse(replacement, r.ReplacementPath, null);
        if ((oldParsed.Format == "json" || replacementParsed.Format == "json")
            && (!replacementParsed.Document.Truthy() || replacementParsed.Diagnostics.Any(entry => entry.Severity != Severity.Warning)))
            throw new ArchifyDiagnosticException("Explainer draft could not be parsed.", [.. replacementParsed.Diagnostics.Select(Diagnostic.Normalize)]);
        var replacementMap = new JsonObject();
        foreach (var (pointer, location) in replacementParsed.SourceMap)
        {
            if (replacementParsed.Format == "json") replacementMap[pointer] = location?.DeepClone();
            else if (pointer.StartsWith("/panels/0/blocks/", StringComparison.Ordinal)) replacementMap[pointer["/panels/0".Length..]] = location?.DeepClone();
        }
        var diagramOrigins = new Dictionary<string, DiagramOrigin>(StringComparer.Ordinal);
        foreach (var (pointer, _) in replacementMap)
            if (BlockPointer().IsMatch(pointer)) diagramOrigins[span.PointerPrefix + pointer] = new(pointer, r.ReplacementPath, replacementMap);
        var selectedQuality = !string.IsNullOrEmpty(r.Quality) ? r.Quality : previous["quality"].Truthy() ? Js.String(previous["quality"]) : "standard";
        var writingMode = !string.IsNullOrEmpty(r.WritingMode) ? r.WritingMode : previous["writingMode"].Truthy() ? Js.String(previous["writingMode"]) : "warn";
        ExplainerParse parsed;
        try { parsed = ExplainerPrepare.ParseValidated(patchedText, sourcePath, null, writingMode, selectedQuality, new Dictionary<string, DiagramOrigin>(diagramOrigins), span); }
        catch (ArchifyDiagnosticException error) when (replacementOverride is null && error.Diagnostics.Count > 0)
        {
            ExplainerPrepare.AddVerifiedStepEdgeDeduplication(patchedText, error.Diagnostics, sourcePath, null, span, candidate =>
                !candidate.StartsWith(prefix, StringComparison.Ordinal) || !candidate.EndsWith(suffix, StringComparison.Ordinal) || candidate.Length < prefix.Length + suffix.Length
                    ? null : PrepareCandidate(r, candidate[prefix.Length..^suffix.Length]).Bundle);
            throw;
        }
        var document = parsed.Document!.AsObject();
        var panels = document["panels"]!.AsArray();
        if (panels.Count != oldPanels.Count || panels[index].Str("id") != panelId)
            throw Fail("identity", "A panel replacement must retain the target stable id and panel count.", r.ReplacementPath, panelId,
                oldParsed.Format == "json" ? "{\"id\":\"" + panelId + "\",\"title\":\"Question?\",\"blocks\":[...]}" : "## Question? {#" + panelId + "}\n\nReplacement content.");
        var scope = oldParsed.Document.DeepClone();
        scope["panels"]![index] = panels[index]!.DeepClone();
        if (Js.Stringify(scope) != Js.Stringify(document))
            throw Fail("scope", "The replacement changes content outside the selected panel.", r.ReplacementPath, panelId, "Replace only the target panel; preserve document metadata, sources and other panels.");

        var panel = panels[index]!.AsObject();
        var blocks = panel["blocks"].AsArrayOrEmpty().OfType<JsonObject>().ToList();
        var oldBlocks = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var block in oldPanels[index]!["blocks"].AsArrayOrEmpty().OfType<JsonObject>()) oldBlocks[block.Str("id") ?? ""] = block;
        JsonObject? OldBlock(JsonObject block) => oldBlocks.GetValueOrDefault(block.Str("id") ?? "");
        var changed = blocks.Where(block => OldBlock(block) is not { } old || Js.Stringify(old) != Js.Stringify(block)).ToList();
        var previousSources = previous["preparedSources"] as JsonObject;
        var previousDiagrams = previous.Obj("preparedDiagrams").Obj("diagrams");
        // Already verified immutable code excerpts remain usable after the original checkout disappears, unless an explicit authored
        // revision disagrees with a stale optional excerpt.
        var authoredSourcesById = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var source in document["sources"].AsArrayOrEmpty().OfType<JsonObject>()) authoredSourcesById[Js.String(source["id"] ?? "undefined")] = source;
        bool ReusableCodeExcerpt(JsonNode? sourceId)
        {
            var retained = previousSources.Obj("sources").Obj(Js.String(sourceId ?? "undefined"));
            if (retained.Str("text") is null) return false;
            return !(authoredSourcesById.GetValueOrDefault(Js.String(sourceId ?? "undefined"))?["revision"] is JsonValue rv && rv.TryGetValue<string>(out var revision)
                && Js.ToLowerCase(revision) != Lower(retained!["revision"]));
        }
        var changedCodeIds = changed.Where(block => block.Str("type") == "code" && !ReusableCodeExcerpt(block["source"]))
            .Select(block => block.Str("source") ?? "").ToHashSet(StringComparer.Ordinal);
        var qualityChanged = previous.Str("quality") != selectedQuality;
        var liveDraftMatches = MatchesLiveDraft(draftSourcePath, draftText);
        var oldDiagramBlocks = new Dictionary<string, (JsonObject Block, DiagramOrigin Origin)>(StringComparer.Ordinal);
        foreach (var (oldPanel, panelIndex) in oldPanels.Select((p, i) => (p, i)))
            foreach (var (block, blockIndex) in oldPanel!["blocks"].AsArrayOrEmpty().OfType<JsonObject>().Select((b, i) => (b, i)))
            {
                if (block.Str("type") != "diagram") continue;
                var pointer = $"/panels/{panelIndex}/blocks/{blockIndex}";
                var origin = liveDraftMatches ? new DiagramOrigin(pointer, draftSourcePath, oldParsed.SourceMap)
                    : new DiagramOrigin(pointer, artifactPath, null, oldPanel.Str("id"));
                oldDiagramBlocks[block.Str("id") ?? ""] = (block, origin);
                if (panelIndex != index) diagramOrigins[pointer] = origin;
            }
        var reusedDiagramSources = new Dictionary<string, (string Path, DiagramOrigin Origin)>(StringComparer.Ordinal);
        var originalDiagramDependencies = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var dep in previous["dependencies"].AsArrayOrEmpty().OfType<JsonObject>().Where(dep => dep.Str("kind") == "diagram-spec"))
            originalDiagramDependencies[Js.String(dep["id"] ?? "undefined")] = dep;
        JsonObject FrozenDiagramInput(JsonObject block)
        {
            var id = block.Str("id") ?? "";
            if (block.Str("type") == "diagram" && block["source"].Truthy() && oldDiagramBlocks.TryGetValue(id, out var old)
                && JsonNode.DeepEquals(old.Block["source"], block["source"]) && previousDiagrams?[id]?["spec"].Truthy() == true)
            {
                var original = originalDiagramDependencies.GetValueOrDefault(id)
                    ?? throw Fail("payload", "The original diagram has no frozen specification evidence.", artifactPath, panelId, "Rebuild the original artifact before patching.");
                reusedDiagramSources[id] = (Near(original["path"]) is JsonValue pv && pv.TryGetValue<string>(out var p) ? p : "", old.Origin);
                var frozen = block.DeepClone().AsObject();
                frozen.Remove("source");   // {...block, source: undefined, spec}
                frozen["spec"] = previousDiagrams[id]!["spec"]!.DeepClone();
                return frozen;
            }
            // Upstream spreads the block, so its spec keeps the shorthand location and the automatic layout (diagrams.mjs:20-21).
            var copy = block.DeepClone().AsObject();
            if (block["spec"] is JsonObject spec && copy["spec"] is JsonObject copied) ExplainerShorthand.Rebind(spec, copied);
            return copy;
        }
        var partialBlocks = changed.Where(block =>
            (block.Str("type") != "code" || changedCodeIds.Contains(block.Str("source") ?? ""))
            && !(block.Str("type") == "image" && OldBlock(block) is { } oldImage && JsonNode.DeepEquals(oldImage["path"], block["path"]) && previousSources?["assets"]?[block.Str("id") ?? ""].Truthy() == true)
            && !(block.Str("type") == "chart" && block["data"].Truthy() && Js.Stringify(OldBlock(block)?["data"]) == Js.Stringify(block["data"]) && previousSources?["charts"]?[block.Str("id") ?? ""].Truthy() == true))
            .Select(FrozenDiagramInput).ToList();
        var partial = document.DeepClone().AsObject();
        var partialPanel = panel.DeepClone().AsObject();
        partialPanel["blocks"] = new JsonArray([.. partialBlocks]);
        partial["panels"] = new JsonArray(partialPanel);
        var partialSources = document["sources"].AsArrayOrEmpty().Where(source => changedCodeIds.Contains(source.Str("id") ?? "\0")).ToList();
        partial["sources"] = new JsonArray([.. partialSources.Select(s => s!.DeepClone())]);

        string? baseDir = previous.TryGetPropertyValue("baseDir", out var previousBase) && previousBase is null ? null
            : Near(previousBase) is JsonValue bv && bv.TryGetValue<string>(out var b) && b.Length > 0 ? b : Path.GetDirectoryName(sourcePath);
        var common = new ResourceOptions(r.RepoRoot, baseDir, parsed.SourceMap, sourcePath, selectedQuality);
        var partialMap = parsed.SourceMap.DeepClone().AsObject();
        void Remap(string originalPrefix, string partialPrefix)
        {
            foreach (var (pointer, location) in parsed.SourceMap)
                if (pointer == originalPrefix || pointer.StartsWith(originalPrefix + "/", StringComparison.Ordinal))
                    partialMap[partialPrefix + pointer[originalPrefix.Length..]] = location?.DeepClone();
        }
        var blockPointers = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < partialBlocks.Count; i++)
        {
            var originalPrefix = $"/panels/{index}/blocks/{blocks.FindIndex(entry => entry.Str("id") == partialBlocks[i].Str("id"))}";
            blockPointers[partialBlocks[i].Str("id") ?? "undefined"] = originalPrefix;
            Remap(originalPrefix, $"/panels/0/blocks/{i}");
        }
        for (var i = 0; i < partialSources.Count; i++)
            Remap($"/sources/{document["sources"]!.AsArray().Select(s => s.Str("id")).ToList().IndexOf(partialSources[i].Str("id"))}", $"/sources/{i}");
        var newSources = ExplainerSources.Resolve(partial, common with { SourceMap = partialMap });
        if (qualityChanged)
            ExplainerSources.ValidateRetainedCharts(document, previous["dependencies"] as JsonArray, [.. newSources["charts"]!.AsObject().Select(kv => kv.Key)], selectedQuality,
                common with { SourcePath = liveDraftMatches ? draftSourcePath : artifactPath }, entry =>
                {
                    var path = entry.Subject.Str("path");
                    if (path is not null && (path == span.PointerPrefix || path.StartsWith(span.PointerPrefix + "/", StringComparison.Ordinal)))
                        return ExplainerPrepare.ReplacementDiagnostic(entry, span);
                    if (liveDraftMatches) return entry;
                    var subject = entry.Subject.DeepClone().AsObject();
                    subject["line"] = 1;
                    subject.Remove("column");
                    return entry with { Subject = subject };
                });
        // A profile change needs fresh native validation for every child, including untouched panels. Frozen original specs keep
        // this independent of old files.
        JsonObject diagramDocument;
        if (qualityChanged)
        {
            diagramDocument = document.DeepClone().AsObject();
            var (copies, originals) = (diagramDocument["panels"]!.AsArray(), document["panels"]!.AsArray());
            for (var pi = 0; pi < copies.Count; pi++)
                if (copies[pi] is JsonObject p)   // from the original blocks, so FrozenDiagramInput can rebind their specs
                    p["blocks"] = new JsonArray([.. originals[pi]!["blocks"].AsArrayOrEmpty().OfType<JsonObject>().Select(FrozenDiagramInput)]);
        }
        else diagramDocument = partial;
        var newDiagrams = ExplainerDiagrams.Prepare(diagramDocument, common, qualityChanged ? null : blockPointers, diagramOrigins, reusedDiagramSources, document);
        if (selectedQuality == "showcase")
        {
            var diagnostics = new List<Diagnostic>();
            foreach (var (current, panelIndex) in panels.Select((p, i) => (p, i)))
                foreach (var (block, blockIndex) in current!["blocks"].AsArrayOrEmpty().OfType<JsonObject>().Select((b, i) => (b, i)))
                {
                    if (block.Str("type") != "diagram" || newDiagrams["diagrams"]!.AsObject().ContainsKey(block.Str("id") ?? "\0")) continue;
                    var pointer = $"/panels/{panelIndex}/blocks/{blockIndex}";
                    var origin = panelIndex != index ? diagramOrigins.GetValueOrDefault(pointer) : null;
                    var context = new Context(null, origin?.Pointer ?? pointer, PanelId: current.Str("id"), SourceMap: origin?.SourceMap ?? parsed.SourceMap,
                        SourcePath: origin?.SourcePath ?? sourcePath)
                    { FrozenPanel = origin?.FrozenPanel };
                    if (block["source"].Truthy())
                        context = context with
                        {
                            External = new(Near(originalDiagramDependencies.GetValueOrDefault(block.Str("id") ?? "")?["path"]) is JsonValue np && np.TryGetValue<string>(out var near) && near.Length > 0
                                ? near : Js.String(block["source"]), false),
                        };
                    foreach (var entry in ExplainerShorthand.RetainedDiagramShowcaseDiagnostics(block, previousDiagrams?[block.Str("id") ?? ""]?["spec"], context))
                        diagnostics.Add(panelIndex == index ? ExplainerPrepare.ReplacementDiagnostic(entry, span) : entry);
                }
            if (diagnostics.Count > 0)
                throw new ArchifyDiagnosticException(diagnostics.Any(entry => entry.Code == "explainer/diagram-schema") ? "Native diagram validation failed." : "Retained native diagrams contain malformed text.",
                    [.. diagnostics.Select(Diagnostic.Normalize)]);
        }
        var diagramDependencies = new JsonArray();
        foreach (var entry in newDiagrams["dependencies"]!.AsArray().OfType<JsonObject>())
        {
            var id = entry.Str("id") ?? "";
            if (!reusedDiagramSources.TryGetValue(id, out var reused)) { diagramDependencies.Add(entry.DeepClone()); continue; }
            var child = newDiagrams["diagrams"]![id]!.AsObject();
            if (previousDiagrams![id]!.AsObject().TryGetPropertyValue("specification", out var specification)) child["specification"] = specification?.DeepClone();
            else child.Remove("specification");   // = undefined
            var retained = originalDiagramDependencies[id].DeepClone().AsObject();
            retained["path"] = reused.Path;
            retained["retained"] = true;
            diagramDependencies.Add(retained);
        }

        var preparedSources = previousSources?.DeepClone().AsObject() ?? [];
        preparedSources["sources"] = Merge(previousSources?["sources"], newSources["sources"]);
        preparedSources["assets"] = Merge(previousSources?["assets"], newSources["assets"]);
        preparedSources["charts"] = Merge(previousSources?["charts"], newSources["charts"]);
        var preparedDiagrams = previous["preparedDiagrams"]?.DeepClone() as JsonObject ?? [];
        preparedDiagrams["diagrams"] = Merge(previousDiagrams, newDiagrams["diagrams"]);
        var activeBlocks = panels.SelectMany(p => p!["blocks"].AsArrayOrEmpty()).OfType<JsonObject>().ToList();
        var activeCodeIds = activeBlocks.Where(block => block.Str("type") == "code").Select(block => Js.String(block["source"] ?? "undefined")).ToHashSet(StringComparer.Ordinal);
        var droppedExcerptIds = new HashSet<string>(StringComparer.Ordinal);
        if (selectedQuality == "showcase")
        {
            // A cited excerpt from another commit than the authored revision is dropped back to its plain citation (:238-258).
            // ponytail: upstream also filters preparedSources.dependencies, a key preparedSources never has.
            foreach (var authored in document["sources"].AsArrayOrEmpty().OfType<JsonObject>())
            {
                var id = Js.String(authored["id"] ?? "undefined");
                var retained = preparedSources["sources"]![id] as JsonObject;
                if (activeCodeIds.Contains(id) || retained.Str("text") is null || authored["revision"] is not JsonValue rv || !rv.TryGetValue<string>(out var revision)
                    || Js.ToLowerCase(revision) == Lower(retained!["revision"])) continue;
                droppedExcerptIds.Add(id);
                var plain = new JsonObject { ["id"] = authored["id"]?.DeepClone() };
                if (authored.ContainsKey("title")) plain["title"] = authored["title"]?.DeepClone();
                foreach (var key in (string[])["url", "path", "lines", "revision"])
                    if (authored[key].Truthy()) plain[key] = authored[key]!.DeepClone();
                preparedSources["sources"]![id] = plain;
            }
        }
        HashSet<string> Ids(Func<JsonObject, bool> keep) => activeBlocks.Where(keep).Select(block => block.Str("id") ?? "").ToHashSet(StringComparer.Ordinal);
        var imageIds = Ids(block => block.Str("type") == "image");
        var diagramIds = Ids(block => block.Str("type") == "diagram");
        var dataChartIds = Ids(block => block.Str("type") == "chart" && block["data"].Truthy());
        preparedSources["assets"] = Keep(preparedSources["assets"]!.AsObject(), imageIds);
        preparedSources["charts"] = Keep(preparedSources["charts"]!.AsObject(), dataChartIds);
        if (preparedSources["charts"]!.AsObject().Count == 0) preparedSources.Remove("charts");
        preparedDiagrams["diagrams"] = Keep(preparedDiagrams["diagrams"]!.AsObject(), diagramIds);
        ExplainerPrepare.ValidatePreparedTargets(document, preparedDiagrams["diagrams"]!.AsObject(), common);

        var newDependencies = newSources["dependencies"].AsArrayOrEmpty().Concat(diagramDependencies).OfType<JsonObject>().ToList();
        var preparedIds = newDependencies.Select(Key).ToHashSet(StringComparer.Ordinal);
        static JsonObject Local(JsonObject entry, string? directory)
        {
            var local = entry.DeepClone().AsObject();
            if (!(entry.Str("kind") == "repository" || entry["inline"].Truthy() || !entry["path"].Truthy()))
                local["path"] = Path.GetFullPath(Path.Combine(directory!, Js.String(entry["path"])));
            return local;
        }
        var dependencies = previous["dependencies"].AsArrayOrEmpty().OfType<JsonObject>().Where(entry => !preparedIds.Contains(Key(entry))
                && !(entry.Str("kind") == "repository" && droppedExcerptIds.Contains(Js.String(entry["id"] ?? "undefined")))
                && (entry.Str("kind") != "image" || imageIds.Contains(entry.Str("id") ?? "\0"))
                && (entry.Str("kind") != "data" || dataChartIds.Contains(entry.Str("id") ?? "\0"))
                && (entry.Str("kind") != "diagram-spec" || diagramIds.Contains(entry.Str("id") ?? "\0")))
            .Select(entry => Local(entry, pageDirectory))
            .Concat(newDependencies.Select(entry => Local(entry, baseDir))).ToList();
        // Old dependencies are embedded immutable bytes. Only newly prepared resources are reread/verified.
        var unbound = previous.DeepClone().AsObject();
        unbound["sourcePath"] = sourcePath;
        unbound["baseDir"] = baseDir;
        unbound["preparedSources"] = preparedSources;
        unbound["preparedDiagrams"] = preparedDiagrams;
        unbound["dependencies"] = new JsonArray([.. dependencies.Select(d => (JsonNode?)d.DeepClone())]);
        unbound["quality"] = selectedQuality;
        unbound["writingMode"] = writingMode;
        var bundle = ExplainerPrepare.Rebind(unbound, parsed);
        bundle["dependencies"] = new JsonArray([.. dependencies.Select(entry =>
        {
            var marked = entry.DeepClone().AsObject();
            marked["retained"] = Js.Stringify(entry["retained"]) == "true" || !preparedIds.Contains(Key(entry));
            return (JsonNode?)marked;
        })]);
        return new PatchResult(ExplainerPrepare.Rebind(bundle, parsed), patchedText, sourcePath, ExplainerBundle.Revision(previous), previous["source"].Str("sha256")!, panelId);
    }
}
