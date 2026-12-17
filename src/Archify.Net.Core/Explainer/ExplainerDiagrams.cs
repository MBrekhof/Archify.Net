using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Context = Archify.Net.ExplainerShorthand.Context;

namespace Archify.Net;

// validateExplainerDiagramTarget's options: where a failing reference is reported.
internal sealed record TargetOptions(JsonObject? SourceMap = null, string? SourcePath = null, string Pointer = "/", int Line = 1);

// archify 3.3.5 explainer/diagrams.mjs:740-1141: native diagram blocks frozen, validated, rendered and checked, and references
// resolved against the native SVG graph.
internal static partial class ExplainerDiagrams
{
    static readonly HashSet<string> Types = new(StringComparer.Ordinal)
        { "architecture", "workflow", "sequence", "dataflow", "lifecycle", "erd", "class", "tree", "timeline", "waterfall" };
    const int MaxSpecBytes = 4 * 1024 * 1024, MaxDiagramBytes = 32 * 1024 * 1024;

    [GeneratedRegex(@"\.[Jj][Ss][Oo][Nn]\z")] private static partial Regex JsonPath();
    [GeneratedRegex("<[a-zA-Z][^>]*>")] private static partial Regex Tag();
    [GeneratedRegex("([A-Za-z0-9_:-]+)=\"([^\"]*)\"")] private static partial Regex Attribute();
    [GeneratedRegex("&(?:quot|apos|lt|gt|amp|#[0-9]+|#x[0-9a-f]+);", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Entity();
    // /<svg\b[^>]*\bdata-quality-profile="[^"]*"[^>]*>[\s\S]*?<\/svg>/ with JS's ASCII \b.
    [GeneratedRegex(@"<svg(?![A-Za-z0-9_])[^>]*(?<![A-Za-z0-9_])data-quality-profile=""[^""]*""[^>]*>[\s\S]*?</svg>")] private static partial Regex PrimarySvg();
    [GeneratedRegex(@"(/?>)\z")] private static partial Regex TagEnd();

    static Exception Fail(Context context, string reason, string message, string example) => ExplainerShorthand.Fail(context, reason, message, example);
    static string Utf8(byte[] bytes) => new UTF8Encoding(false).GetString(bytes);   // toString('utf8')
    static string? Text(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // readSpec (:354-389)
    static byte[] ReadSpec(string? baseDir, JsonNode? value, Context context)
    {
        var relative = Text(value);
        if (string.IsNullOrEmpty(baseDir) || string.IsNullOrEmpty(relative) || relative[0] is '/' or '\\'
            || relative.Any(c => c is '\\' or ':' or '?' or '#' || c <= '\u001f')
            || relative.Split('/').Any(part => part is "" or "." or ".." || Js.ToLowerCase(part) == ".git") || !JsonPath().IsMatch(relative))
            throw Fail(context, "diagram-source-path", "Diagram source must be a relative JSON file inside the input directory.", "diagrams/request.sequence.json");
        try
        {
            var ancestors = ExplainerSources.Walk(baseDir, relative,
                () => Fail(context, "diagram-source-symlink", "Diagram sources may not traverse symbolic links.", "request.sequence.json"));
            if (ancestors[^1].Info is not FileInfo || ancestors[^1].Stamp.Size > MaxSpecBytes)
                throw Fail(context, "diagram-source-size", "Diagram source must be a regular JSON file smaller than 4 MiB.", "request.sequence.json");
            var (_, bytes) = ExplainerSources.ReadUnchanged(ancestors, MaxSpecBytes);
            return bytes ?? throw Fail(context, "diagram-source-changed", "Diagram source changed while being frozen.", "Finish edits before rendering.");
        }
        catch (Exception error) when (error is not ArchifyDiagnosticException)
        {
            throw Fail(context, "diagram-source-read", "Diagram source cannot be read safely inside the input directory.", "request.sequence.json");
        }
    }

    // decode (:391-398): five named entities and numeric references; anything else stays as written.
    static string Decode(string value) => Entity().Replace(value, match =>
    {
        var entity = match.Value;
        switch (entity)
        {
            case "&quot;": return "\"";
            case "&apos;": return "'";
            case "&lt;": return "<";
            case "&gt;": return ">";
            case "&amp;": return "&";
        }
        // parseInt: `&#X41;` and an upper-case name reach the decimal branch and read as NaN.
        var digits = entity.StartsWith("&#x", StringComparison.Ordinal) ? entity[3..^1] : entity[2..^1];
        var hex = entity.StartsWith("&#x", StringComparison.Ordinal);
        if (!digits.All(hex ? char.IsAsciiHexDigit : char.IsAsciiDigit)) return entity;
        var trimmed = digits.TrimStart('0');
        var code = trimmed.Length > 8 ? double.PositiveInfinity
            : trimmed.Length == 0 ? 0 : long.Parse(trimmed, hex ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture);
        if (!(code <= 0x10ffff)) return entity;
        return code <= 0xffff ? ((char)(int)code).ToString() : char.ConvertFromUtf32((int)code);   // a surrogate stays a lone unit, as in JS
    });

    // attrs (:400-402): later duplicates win.
    static Dictionary<string, string> Attrs(string tag)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Attribute().Matches(tag)) values[match.Groups[1].Value] = Decode(match.Groups[2].Value);
        return values;
    }
    static string? Truthy(Dictionary<string, string> values, string key) => values.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

    // semanticOf (:404-416)
    static JsonObject SemanticOf(string svg)
    {
        var nodes = new JsMap<string, JsonObject>();
        var edges = new JsMap<string, JsonObject>();
        foreach (Match match in Tag().Matches(svg))
        {
            var values = Attrs(match.Value);
            if (Truthy(values, "data-node-id") is { } nodeId)
            {
                var node = new JsonObject { ["id"] = nodeId, ["label"] = Truthy(values, "data-node-label") ?? nodeId };
                if (values.TryGetValue("id", out var svgId)) node["svgId"] = svgId;
                nodes.Set(nodeId, node);
            }
            if (Truthy(values, "data-edge-from") is { } from && Truthy(values, "data-edge-to") is { } to)
            {
                var id = Truthy(values, "data-edge-id") ?? Truthy(values, "data-edge-key") ?? $"{from}~{to}";
                var edge = new JsonObject { ["id"] = id, ["from"] = from, ["to"] = to, ["label"] = Truthy(values, "data-edge-label") ?? "" };
                if (Truthy(values, "data-edge-key") is { } key) edge["key"] = key;
                edges.Set(id, edge);
            }
        }
        return new JsonObject { ["nodes"] = new JsonArray([.. nodes.Values]), ["edges"] = new JsonArray([.. edges.Values]) };
    }

    // changesPreview (:418-432): explicit structural marks decorate the preview SVG only.
    static string ChangesPreview(string svg, JsonNode? changes, bool authored, JsonObject semantic, Context context)
    {
        if (authored && changes is not JsonArray)
            throw Fail(context, "diagram-change", "Structural changes must be an array of explicit target marks.", "[{target:\"api\",change:\"modified\"}]");
        var nodes = semantic["nodes"]!.AsArray().Select(node => node!.Str("id")!).ToHashSet(StringComparer.Ordinal);
        var edges = semantic["edges"]!.AsArray().Select(edge => edge!.Str("id")!).ToHashSet(StringComparer.Ordinal);
        var byTarget = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var change in changes.AsArrayOrEmpty())
        {
            var kind = change.Str("change");
            var target = change.Str("target");
            if (!change.Truthy() || kind is not ("added" or "removed" or "modified") || target is null)
                throw Fail(context, "diagram-change", "A structural change needs an explicit target and change type.", "{target:\"api\",change:\"modified\"}");
            if (!nodes.Contains(target) && !edges.Contains(target))
                throw Fail(context, "diagram-change-target", "The change target is absent from the authored native topology.", "{target:\"api\",change:\"modified\"}");
            if (!byTarget.TryAdd(target, kind))
                throw Fail(context, "diagram-change-duplicate", "A target may have only one structural change mark.", "{target:\"api\",change:\"modified\"}");
        }
        return Tag().Replace(svg, match =>
        {
            var values = Attrs(match.Value);
            // An edge is matched by the identity semanticOf gives it: its id, its key, or from~to.
            var edgeId = Truthy(values, "data-edge-from") is { } from && Truthy(values, "data-edge-to") is { } to
                ? Truthy(values, "data-edge-id") ?? Truthy(values, "data-edge-key") ?? $"{from}~{to}" : null;
            var change = (values.TryGetValue("data-node-id", out var node) ? byTarget.GetValueOrDefault(node) : null)
                ?? (edgeId is not null ? byTarget.GetValueOrDefault(edgeId) : null);
            return change is null ? match.Value : TagEnd().Replace(match.Value, $" data-explainer-change=\"{change}\"$1", 1);
        });
    }

    static JsonObject Freeze(byte[] bytes) => ExplainerSources.Digest(bytes);
    static QualityProfile? Quality(string quality) => quality switch { "standard" => QualityProfile.Standard, "showcase" => QualityProfile.Showcase, _ => null };

    /// <summary>prepareExplainerDiagrams (diagrams.mjs:447-500): each diagram block frozen, schema-checked, rendered by the native
    /// renderer and checked by the artifact checker, without a per-child browser gate. Returns {diagrams, dependencies}.</summary>
    /// <remarks>Stated deviation: upstream renders and checks each child in a Node child process inside an owned temp directory
    /// (120 s timeout). Here they run in process (no timeout); the checker receipt's <c>file</c> names
    /// <c>%TEMP%\archify-explainer-diagram-&lt;8 hex&gt;\diagram.html</c>, which is never written.</remarks>
    /// <param name="blockPointers">patch.mjs: a diagram id's pointer in the assembled draft (the patch prepares a partial document).</param>
    /// <param name="origins">patch.mjs `diagramOrigins`: where the author wrote the block at an assembled pointer.</param>
    /// <param name="retained">patch.mjs `retainedDiagramSources`: a file-backed diagram frozen from the original page, its file
    /// and its origin.</param>
    public static JsonObject Prepare(JsonObject document, ResourceOptions o, IReadOnlyDictionary<string, string>? blockPointers = null,
        IReadOnlyDictionary<string, DiagramOrigin>? origins = null, IReadOnlyDictionary<string, (string Path, DiagramOrigin Origin)>? retained = null,
        JsonObject? targetDocument = null)
    {
        targetDocument ??= document;
        JsMap<string, HashSet<string>>? targetIdsByDiagram = null;
        // referencedTargetIds (:979-1012): the ids the page's text, sources, steps and change marks point at in one diagram; a JSON
        // file may back more than one diagram block in the page.
        IReadOnlySet<string> ReferencedTargetIds(JsonObject block)
        {
            if (targetIdsByDiagram is null)
            {
                var byDiagram = targetIdsByDiagram = new JsMap<string, HashSet<string>>();
                void Reserve(JsonNode? diagram, params IEnumerable<JsonNode?> ids)
                {
                    // ponytail: ids are strings in a valid page; a non-string diagram or id can never match a renamed id.
                    if (Text(diagram) is not { } key) return;
                    if (!byDiagram.Has(key)) byDiagram.Set(key, new HashSet<string>(StringComparer.Ordinal));   // lookup only
                    foreach (var id in ids) if (Text(id) is { } value) byDiagram.Get(key)!.Add(value);
                }
                void ReserveTarget(JsonNode? target) => Reserve(target?["diagram"],
                    [target?["node"], .. target?["route"].AsArrayOrEmpty() ?? [], .. target?["edges"].AsArrayOrEmpty() ?? []]);
                ExplainerPrepare.VisitDiagramTargets(targetDocument, (target, _, _, _, _) => ReserveTarget(target));
                foreach (var source in targetDocument["sources"].AsArrayOrEmpty())
                    foreach (var reference in ExplainerInline.Parse(source?["title"] is { } title ? Js.String(title) : "", new InlineOptions()).References.OfType<JsonObject>())
                    {
                        if (reference.Str("kind") == "node") ReserveTarget(reference);
                        if (reference.Str("kind") == "route") Reserve(reference["diagram"], reference["from"], reference["to"]);
                    }
                var diagramBlocks = targetDocument["blocks"].AsArrayOrEmpty()
                    .Concat(targetDocument["panels"].AsArrayOrEmpty().SelectMany(panel => panel.Arr("blocks").AsArrayOrEmpty()))
                    .Where(candidate => candidate.Str("type") == "diagram").ToList();
                var externalIds = new JsMap<string, HashSet<string>>();
                foreach (var candidate in diagramBlocks)
                {
                    if (candidate?["changes"] is JsonArray changes) Reserve(candidate["id"], [.. changes.Select(change => change?["target"])]);
                    if (Text(candidate?["source"]) is not { } source) continue;
                    if (!externalIds.Has(source)) externalIds.Set(source, new HashSet<string>(StringComparer.Ordinal));
                    foreach (var value in (Text(candidate?["id"]) is { } candidateId ? byDiagram.Get(candidateId) : null) ?? []) externalIds.Get(source)!.Add(value);
                }
                foreach (var candidate in diagramBlocks)
                    if (Text(candidate?["source"]) is { } source && Text(candidate?["id"]) is { } candidateId && externalIds.Get(source) is { } shared)
                        byDiagram.Set(candidateId, shared);
            }
            return (Text(block["id"]) is { } blockId ? targetIdsByDiagram.Get(blockId) : null) ?? new HashSet<string>();
        }
        var diagrams = new JsonObject();
        var dependencies = new JsonArray();
        var blocks = new List<(JsonObject Block, string Pointer, string? PanelId)>();
        foreach (var (panel, panelIndex) in document["panels"].AsArrayOrEmpty().Select((p, i) => (p, i)))
            foreach (var (block, blockIndex) in panel.Arr("blocks").AsArrayOrEmpty().Select((b, i) => (b, i)))
                if (block.Str("type") == "diagram")
                    blocks.Add((block!.AsObject(), (block.Str("id") is { } bid ? blockPointers?.GetValueOrDefault(bid) : null) ?? $"/panels/{panelIndex}/blocks/{blockIndex}", panel.Str("id")));
        // Legacy flat draft shapes are accepted only as adapter inputs; canonical explainer validation remains the parent
        // pipeline's responsibility.
        foreach (var (block, blockIndex) in document["blocks"].AsArrayOrEmpty().Select((b, i) => (b, i)))
            if (block.Str("type") == "diagram") blocks.Add((block!.AsObject(), $"/blocks/{blockIndex}", null));

        // Upstream runs up to two jobs at once; one after another gives the same output (plan decision 4).
        foreach (var (block, pointer, panelId) in blocks)
        {
            var id = block.Str("id");
            var diagramType = block.Str("diagramType");
            // preflight (:1014-1052)
            var context = new Context(null, pointer, id, diagramType, SourceMap: o.SourceMap, SourcePath: o.SourcePath, PanelId: panelId)
                { ReferencedTargetIds = () => ReferencedTargetIds(block) };
            (string Path, DiagramOrigin Origin)? kept = id is not null && retained?.TryGetValue(id, out var r) == true ? r : null;
            var blockContext = ExplainerShorthand.DiagramInputContext(context, origins?.GetValueOrDefault(pointer) ?? kept?.Origin);
            var specContext = kept is { Origin.FrozenPanel: null } ? ExplainerShorthand.DiagramInputContext(context, kept.Value.Origin) : blockContext;
            if (string.IsNullOrEmpty(id) || diagrams.ContainsKey(id))
                throw Fail(blockContext, "diagram-id", "Diagram blocks need unique stable identities.", "{id:\"request\",type:\"diagram\",diagramType:\"sequence\",spec:{...}}");
            if (diagramType is null || !Types.Contains(diagramType)) throw Fail(blockContext, "diagram-type", "Unknown native diagram type.", "sequence");
            var hasSource = block.ContainsKey("source");
            if (block.ContainsKey("spec") == hasSource)
                throw Fail(blockContext, "diagram-input", "Provide exactly one inline spec or relative source.", "source: request.sequence.json");
            var sourceContext = blockContext with
            {
                Pointer = $"{blockContext.Pointer}/source",
                AssembledPointer = blockContext.AssembledPointer is { Length: > 0 } assembled ? $"{assembled}/source" : blockContext.AssembledPointer,
            };
            var inputContext = hasSource ? sourceContext : blockContext;
            byte[] originalBytes;
            if (hasSource) originalBytes = ReadSpec(o.BaseDir, block["source"], sourceContext);
            else
            {
                originalBytes = Encoding.UTF8.GetBytes(Js.Stringify(block["spec"]));
                if (originalBytes.Length > MaxSpecBytes) throw Fail(blockContext, "diagram-source-size", "Inline diagram JSON exceeds 4 MiB.", "Use a smaller native JSON specification.");
            }
            var originalText = Utf8(originalBytes);
            var parsedSpec = ExplainerJson.Parse(originalText, out string? syntax);
            if (syntax is not null)
                throw Fail(inputContext, "diagram-json", "Diagram source is not valid JSON.", "{\"schema_version\":1,\"diagram_type\":\"sequence\",\"meta\":{\"title\":\"Request\"},\"participants\":[],\"messages\":[]}");
            if (parsedSpec is not JsonObject original || original.Str("diagram_type") != diagramType)
                throw Fail(inputContext, "diagram-type-mismatch", "Native specification diagram_type must match its explainer block.", $"diagram_type: {diagramType}");
            var externalPath = block["source"].Truthy() ? Path.GetFullPath(Path.Combine(o.BaseDir!, block.Str("source")!)) : null;
            var external = externalPath is not null ? new ExternalSource(externalPath, true) : kept is { } k ? new ExternalSource(k.Path, false) : null;
            var inline = external is null;
            var shorthand = ExplainerShorthand.ShorthandFor(block["spec"], originalText);
            var type = DiagramTypes.Parse(diagramType);
            if (inline || o.Quality == "showcase")
            {   // Report authored schema errors before render-time metadata overrides.
                try { SchemaValidator.Validate(type, original, new DiagnosticSink()); }
                catch (ArchifyDiagnosticException error)
                {
                    throw ExplainerShorthand.RethrowNative(ExplainerShorthand.NativeError(error),
                        specContext with { BlockContext = blockContext, Original = original, External = external, Shorthand = shorthand }, "diagram-schema");
                }
            }
            var dependency = new JsonObject { ["kind"] = "diagram-spec", ["id"] = id };
            if (externalPath is not null)
            {
                dependency["path"] = externalPath;
                dependency["relativePath"] = block["source"]!.DeepClone();
            }
            else dependency["inline"] = true;
            foreach (var (key, value) in Freeze(originalBytes)) dependency[key] = value!.DeepClone();
            // A shorthand spec of a cyclic graph also tries its automatic alternative layout, cheaper first (:1048-1050).
            var candidates = new List<JsonObject> { original };
            if (ExplainerShorthand.AutomaticLayout(block["spec"]) is { } automatic && automatic.Source == originalText)
            {
                candidates.Add(automatic.Spec);
                Js.Sort(candidates, (left, right) => LayoutCost(left) - LayoutCost(right));
            }
            diagrams[id] = RenderJob(document, block, original, originalBytes, candidates, blockContext, specContext, external, inline, shorthand, type, o);
            dependencies.Add(dependency);
        }
        return new JsonObject { ["diagrams"] = diagrams, ["dependencies"] = dependencies };
    }

    // GROUP_LENS (diagrams.mjs:29-36): the lens texts a diagram with custom role kinds gets in the page's locale.
    static readonly Dictionary<string, (string Title, string Instruction)> GroupLens = new(StringComparer.Ordinal)
    {
        ["en"] = ("Compare groups", "Choose a group to highlight."),
        ["zh-CN"] = ("比较分组", "选择一个分组以高亮对应元素。"),
        ["zh-TW"] = ("比較分組", "選擇一個分組以反白對應元素。"),
        ["es"] = ("Comparar grupos", "Elige un grupo para resaltarlo."),
        ["ko"] = ("그룹 비교", "강조할 그룹을 선택하세요."),
        ["ar"] = ("مقارنة المجموعات", "اختر مجموعةً لتمييز عناصرها."),
    };

    // layoutCost (:838-841): same-column edges, which the native router has to bend around.
    static int LayoutCost(JsonObject spec)
    {
        var columns = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var node in (spec["components"] ?? spec["nodes"]).AsArrayOrEmpty()) if (node.Str("id") is { } nodeId) columns[nodeId] = node?["col"];
        int? Col(JsonNode? edge, string key) => edge.Str(key) is { } k && columns.TryGetValue(k, out var col) && col is not null ? (int)col.D() : null;
        return (spec["connections"] ?? spec["edges"]).AsArrayOrEmpty().Count(edge => edge.Str("from") != edge.Str("to") && Col(edge, "from") == Col(edge, "to"));
    }

    // retryableLayoutFailure (:843-849): a layout or composition failure another candidate may pass.
    static bool RetryableLayoutFailure(JsonObject result)
    {
        var diagnostics = (result["diagnostics"] as JsonArray ?? result["archifyDiagnostics"] as JsonArray ?? []).Where(entry => entry.Str("severity") != "warning").ToList();
        if (diagnostics.Count > 0)
            return diagnostics.All(entry => entry.Str("code") is { } code && (Regex.IsMatch(code, "^(?:layout|composition|clean-flow|workflow)/") || code == "architecture/connection-label-overlap"));
        return result["composition"]?.Str("status") == "fail" && result["checks"] is JsonArray checks
            && checks.All(check => check?["ok"].Truthy() == true || check.Str("name") is not ("file_readable" or "single_svg" or "finite_svg" or "svg_path_data"));
    }

    // renderPreparedJob (:1064-1123): each candidate rendered and checked in turn; a non-retryable failure is reported at once,
    // otherwise the original's failure (or the last) once every candidate failed.
    static JsonObject RenderJob(JsonObject document, JsonObject block, JsonObject original, byte[] originalBytes, List<JsonObject> candidates, Context context,
        Context specContext, ExternalSource? external, bool inline, ShorthandLocation? shorthand, DiagramType type, ResourceOptions o)
    {
        var diagramType = block.Str("diagramType")!;
        var temporary = Path.Join(Path.GetTempPath(), $"archify-explainer-diagram-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4))}");
        var failures = new List<(JsonObject Candidate, JsonObject Result, string Stage, Context Context)>();
        for (var index = 0; index < candidates.Count; index++)
        {
            var candidate = candidates[index];
            var output = index > 0 ? Path.Join(temporary, index.ToString(CultureInfo.InvariantCulture), "diagram.html") : Path.Join(temporary, "diagram.html");
            // Inline diagrams belong to the explainer's reading context. Keep the original author bytes frozen; apply inheritance
            // only to native render input. Referenced standalone specs retain their own locale defaults.
            var candidateMeta = candidate["meta"] as JsonObject;
            var translations = candidateMeta?["translations"] as JsonObject ?? [];
            var customKinds = translations.Any(kv => kv.Key.StartsWith("viewer.kind.", StringComparison.Ordinal));
            // Decision 3: the page default is en (upstream: zh-CN for an explainer).
            var effectiveLocale = Defined(candidateMeta?["locale"]) ?? Defined(document["meta"]?["locale"]) ?? (inline && translations.Count > 0 ? "en" : null);
            var lensLocale = effectiveLocale is JsonValue lv && lv.TryGetValue<string>(out var l) ? l : null;
            var meta = new JsonObject();
            foreach (var (key, value) in candidateMeta ?? []) meta[key] = value?.DeepClone();
            if (inline && candidateMeta?.ContainsKey("locale") != true && effectiveLocale is not null) meta["locale"] = effectiveLocale.DeepClone();
            if (inline && customKinds)
            {
                var lensKey = lensLocale is null ? null : GroupLens.Keys.FirstOrDefault(key => Js.ToLowerCase(key) == Js.ToLowerCase(lensLocale));
                var lens = lensKey is not null ? GroupLens[lensKey] : Js.ToLowerCase(lensLocale ?? "").StartsWith("zh", StringComparison.Ordinal) ? GroupLens["zh-CN"] : GroupLens["en"];
                var merged = new JsonObject { ["viewer.lens.title"] = lens.Title, ["viewer.lens.instruction"] = lens.Instruction };
                foreach (var (key, value) in translations) merged[key] = value?.DeepClone();
                meta["translations"] = merged;
            }
            meta["output"] = "diagram.html";
            meta["quality_profile"] = o.Quality;
            var input = candidate.DeepClone().AsObject();
            input["meta"] = meta;
            var nativeContext = specContext with
            {
                BlockContext = context, Original = original, Rendered = input, External = external,
                Shorthand = ReferenceEquals(candidate, original) ? shorthand : ExplainerShorthand.ShorthandFor(candidate),
            };
            try { SchemaValidator.Validate(type, input, new DiagnosticSink()); }
            catch (ArchifyDiagnosticException error) { throw ExplainerShorthand.RethrowNative(ExplainerShorthand.NativeError(error), nativeContext, "diagram-schema"); }
            var render = ArchifyNet.Render(type, input, new RenderOptions(Quality(o.Quality), string.IsNullOrEmpty(o.RepoRoot) ? null : Path.GetFullPath(o.RepoRoot)));
            JsonObject? result = null;
            var stage = "diagram-render";
            JsonObject? check = null;
            byte[] bytes = [];
            if (render.Error is not null)   // the JSON-mode renderer failure, {schemaVersion, ok, source, error, diagnostics}
                result = new JsonObject { ["diagnostics"] = new JsonArray([.. render.Diagnostics.Select(d => (JsonNode?)d.ToJson())]) };
            else
            {
                stage = "diagram-check";
                bytes = Encoding.UTF8.GetBytes(render.Html);
                check = ArchifyNet.Check(bytes).Report;
                check.Insert(1, "file", output);   // check-render-output.mjs puts `file` second
                if (check["ok"]?.GetValue<bool>() == false) result = check;
            }
            if (result is not null)
            {
                if (!RetryableLayoutFailure(result)) throw ExplainerShorthand.RethrowNative(result, nativeContext, stage);
                failures.Add((candidate, result, stage, nativeContext));
                continue;
            }
            if (bytes.Length > MaxDiagramBytes) throw Fail(context, "diagram-artifact-size", "The native diagram artifact exceeds 32 MiB.", "Use a smaller native diagram.");
            var svgMatch = PrimarySvg().Match(render.Html);
            if (!svgMatch.Success) throw Fail(context, "diagram-svg", "The native renderer produced no primary semantic SVG.", "Use a supported native diagram renderer.");
            var semantic = SemanticOf(svgMatch.Value);
            var svg = ChangesPreview(svgMatch.Value, block["changes"], block.ContainsKey("changes"), semantic, context);
            // Preview styles are derived from html at render time; storing them again would double the page.
            var entry = new JsonObject
            {
                ["diagramType"] = diagramType, ["spec"] = original.DeepClone(), ["html"] = render.Html, ["svg"] = svg,
                ["sha256"] = ExplainerSources.Sha256(bytes), ["bytes"] = bytes.Length,
            };
            if (input["lanes"].Truthy()) entry["previewLanes"] = input["lanes"]!.DeepClone();
            entry["specification"] = Freeze(originalBytes);
            entry["checks"] = new JsonObject { ["validate"] = new JsonObject { ["ok"] = true }, ["render"] = new JsonObject { ["ok"] = true }, ["check"] = check };
            entry["semantic"] = semantic;
            if (block["changes"].Truthy()) entry["changes"] = block["changes"]!.DeepClone();
            return entry;
        }
        var failure = failures.FirstOrDefault(entry => ReferenceEquals(entry.Candidate, original));
        if (failure.Candidate is null) failure = failures[^1];
        throw ExplainerShorthand.RethrowNative(failure.Result, failure.Context, failure.Stage);
    }

    // A JS value `?? ` treats as present: neither missing nor null.
    static JsonNode? Defined(JsonNode? value) => value is null || value.GetValueKind() == System.Text.Json.JsonValueKind.Null ? null : value;

    /// <summary>validateExplainerDiagramTarget (diagrams.mjs:502-517): a reference resolved against the native SVG graph, real
    /// routes included. Throws on a failing reference.</summary>
    public static bool ValidateTarget(JsonObject? diagrams, JsonObject? target, TargetOptions o)
    {
        var context = new Context(o.Line, o.Pointer, SourceMap: o.SourceMap, SourcePath: o.SourcePath);
        var name = target is not null && target.TryGetPropertyValue("diagram", out var d) ? (d is null ? "null" : Js.String(d)) : "undefined";
        var diagram = diagrams?[name] as JsonObject;
        if (diagram is null || target is null) throw Fail(context, "diagram-reference", "The reference names an unknown diagram block.", "{diagram:\"request\",node:\"api\"}");
        var nodeList = diagram["semantic"]!["nodes"]!.AsArray();
        var nodes = nodeList.Select(node => node.Str("id")!).ToHashSet(StringComparer.Ordinal);
        var edges = diagram["semantic"]!["edges"]!.AsArray().OfType<JsonObject>().ToList();
        bool IsNode(JsonNode? id) => Text(id) is { } s && nodes.Contains(s);
        if (target.ContainsKey("node") && !IsNode(target["node"]))
            throw Fail(context, "diagram-node-reference", "The reference names a node absent from the native diagram.",
                $"{{diagram:\"{name}\",node:\"{(nodeList.Count > 0 && nodeList[0].Str("id") is { Length: > 0 } first ? first : "api")}\"}}");
        if (target.ContainsKey("edges") && !(target["edges"] is JsonArray { Count: > 0 } wanted
                && wanted.All(id => Text(id) is { } s && edges.Any(edge => edge.Str("id") == s))))
            throw Fail(context, "diagram-edge-reference", "The reference names an edge absent from the native diagram.",
                $"{{diagram:\"{name}\",edges:[\"{(edges.Count > 0 && edges[0].Str("id") is { Length: > 0 } e ? e : "api-to-db-1")}\"]}}");
        if (target.ContainsKey("route"))
        {
            if (!(target["route"] is JsonArray { Count: 2 } route && route.All(IsNode)))
                throw Fail(context, "diagram-route-reference", "A route needs two real native node identities.", $"{{diagram:\"{name}\",route:[\"api\",\"db\"]}}");
            var (from, to) = (Text(route[0])!, Text(route[1])!);
            var visited = new HashSet<string>(StringComparer.Ordinal) { from };
            var queue = new List<string> { from };
            for (var index = 0; index < queue.Count; index++)
                foreach (var edge in edges.Where(edge => edge.Str("from") == queue[index]))
                    if (visited.Add(edge.Str("to")!)) queue.Add(edge.Str("to")!);
            if (!visited.Contains(to))
                throw Fail(context, "diagram-route-reference", "No directed route connects these nodes in the native diagram.",
                    $"{{diagram:\"{name}\",route:[\"{(edges.Count > 0 && edges[0].Str("from") is { Length: > 0 } f ? f : "api")}\",\"{(edges.Count > 0 && edges[0].Str("to") is { Length: > 0 } t ? t : "db")}\"]}}");
        }
        return true;
    }
}
