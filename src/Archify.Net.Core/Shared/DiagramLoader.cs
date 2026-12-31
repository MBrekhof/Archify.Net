using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net;

public static class DiagramLoader
{
    // ponytail: MaxDepth stays at the reader's default 64; deeper input reports input/json-parse where V8 would parse.
    // Raise MaxDepth if a real diagram ever nests that deep.
    static readonly JsonReaderOptions ReaderOptions = new() { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false };

    // JSON.parse semantics, hand-rolled over Utf8JsonReader: JsonNode.Parse throws on duplicate keys and, like JsonDocument,
    // turns lone surrogate escapes into U+FFFD. Failures carry input/json-parse as cli.mjs:66-78 does.
    public static JsonObject Parse(string json)
    {
        JsonNode? root;
        try { root = ParseNode(json); }
        catch (JsonException error) { throw ParseFailure(error.Message); }
        // Upstream parses any JSON value and lets schema validation reject a non-object root; this API returns the diagram object.
        return root as JsonObject ?? throw ParseFailure("the diagram root must be an object");
    }

    // JSON.parse itself: any root (`null` is null), duplicate keys keep the last value, lone surrogate escapes survive. A syntax
    // error is the reader's JsonException, and so is nesting deeper than maxDepth (0 = the reader's 64).
    public static JsonNode? ParseNode(string json, int maxDepth = 0)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), ReaderOptions with { MaxDepth = maxDepth });
        reader.Read();
        var root = Value(ref reader);
        reader.Read();   // throws on anything after the root value
        return root;
    }

    internal static ArchifyDiagnosticException ParseFailure(string reason)
    {
        var message = $"Input JSON could not be parsed: {reason}";
        return new ArchifyDiagnosticException(message, [Diagnostic.Normalize(new(
            "input/json-parse", Severity.Error, message,
            new JsonObject(),   // upstream's subject.input is the CLI's file path; a string input has none
            new JsonObject { ["reason"] = reason },
            ["repair the JSON syntax and run validation again"], null))]);
    }

    static JsonNode? Value(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                var obj = new JsonObject();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var key = Text(ref reader);
                    reader.Read();
                    obj[key] = Value(ref reader);   // duplicate key: last value in the first key's position, as in JS
                }
                return obj;
            case JsonTokenType.StartArray:
                var arr = new JsonArray();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) arr.Add(Value(ref reader));
                return arr;
            case JsonTokenType.String: return JsonValue.Create(Text(ref reader));
            // TryGetDouble refuses out-of-range literals; JSON.parse("1e400") is Infinity, which double.Parse also yields.
            case JsonTokenType.Number:
                return JsonValue.Create(reader.TryGetDouble(out var d) ? d : double.Parse(reader.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture));
            case JsonTokenType.True: return JsonValue.Create(true);
            case JsonTokenType.False: return JsonValue.Create(false);
            default: return null;
        }
    }

    static string Text(ref Utf8JsonReader reader) => reader.ValueIsEscaped ? Unescape(reader.ValueSpan) : reader.GetString()!;

    // The reader has already validated the escapes. \uXXXX is appended as the raw code unit without pairing, so a lone
    // \ud800 survives the way JSON.parse keeps it.
    static string Unescape(ReadOnlySpan<byte> s)
    {
        var sb = new StringBuilder(s.Length);
        while (true)
        {
            var at = s.IndexOf((byte)'\\');
            if (at < 0) return sb.Append(Encoding.UTF8.GetString(s)).ToString();
            sb.Append(Encoding.UTF8.GetString(s[..at]));
            var c = s[at + 1];
            if (c == 'u')
            {
                sb.Append((char)int.Parse(s.Slice(at + 2, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                s = s[(at + 6)..];
                continue;
            }
            sb.Append(c switch { (byte)'b' => '\b', (byte)'f' => '\f', (byte)'n' => '\n', (byte)'r' => '\r', (byte)'t' => '\t', _ => (char)c });
            s = s[(at + 2)..];
        }
    }

    // Parsed input is already double-backed. C#-built nodes (`new JsonArray(0, 60)`, `["labelDx"] = 3`) and JsonElement-backed
    // ones are rewritten in place so every number reads as a double. Returns the same object.
    public static JsonObject Normalize(JsonObject diagram) { Walk(diagram); return diagram; }

    static void Walk(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                    if (IsNumber(value)) obj[key] = JsonValue.Create(value!.D()); else Walk(value);
                break;
            case JsonArray arr:
                for (var i = 0; i < arr.Count; i++)
                    if (IsNumber(arr[i])) arr[i] = JsonValue.Create(arr[i]!.D()); else Walk(arr[i]);
                break;
        }
    }

    static bool IsNumber(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.Number;

    // cli.mjs:58-66, the validation gates of loadDiagram in upstream's order. Throws ArchifyDiagnosticException.
    public static void Load(DiagramType type, JsonObject diagram, RenderContext ctx)
    {
        var sink = ctx.Diagnostics;
        EngineeringProfiles.ValidateShowcaseSourceText(type, diagram, ctx.Options.Quality, sink);   // cli.mjs:83
        if (diagram["meta"] is JsonObject meta && meta.TryGetPropertyValue("output", out var authoredOutput))
            OutputPath.ValidateAuthoredOutputPath(authoredOutput, sink);
        SchemaValidator.Validate(type, diagram, sink);
        ApplyLocaleTranslations(type, diagram, ctx);
        ValidateCrossCollectionContracts(type, diagram, sink);
        ValidateReturnLink(type, diagram, sink);
        EngineeringProfiles.Validate(type, diagram, sink);
        var sourceWarnings = new List<Diagnostic>();
        ctx.SourceEvidence = RepositoryEvidence.Verify(type, diagram, ctx.Options.RepoRoot, sink, ctx.Git, sourceWarnings);   // ARCHIFY_REPO_ROOT
        foreach (var warning in sourceWarnings) sink.Record(warning);
    }

    // cli.mjs:32-42. Upstream also prints each warning on stderr outside JSON mode; a library only records them.
    static void ApplyLocaleTranslations(DiagramType type, JsonObject diagram, RenderContext ctx)
    {
        if (diagram["meta"] is not JsonObject meta || string.IsNullOrEmpty(meta.Str("locale"))) return;   // schema: locale is a string
        ctx.Locale.Register(meta.Str("locale"), meta.Obj("translations"));
        foreach (var diagnostic in ctx.Locale.LocaleDiagnostics(type, meta)) ctx.Diagnostics.Record(diagnostic);
    }

    // diagram-semantics.mjs:64-67. Shared by the loader and the workflow compiler.
    public static void ValidateCrossCollectionContracts(DiagramType type, JsonObject diagram, DiagnosticSink sink)
    {
        ValidateRelationshipIds(type, diagram, sink);
        ValidatePayloadIdentity(type, diagram, sink);
    }

    // diagram-semantics.mjs:32-60. Relationship ids are optional, but once supplied they are the durable identity viewer
    // links use, so each duplicate fails with its own diagnostic.
    static void ValidateRelationshipIds(DiagramType type, JsonObject diagram, DiagnosticSink sink)
    {
        var collection = type.RelationshipCollection();
        var relationships = collection is null ? [] : diagram[collection].AsArrayOrEmpty();
        var firstIndexById = new Dictionary<string, int>(StringComparer.Ordinal);   // keyed by JSON text: ids are schema-validated strings
        var details = new List<Diagnostic>();
        var index = 0;
        foreach (var relationship in relationships)
        {
            var id = relationship is JsonObject r && r.TryGetPropertyValue("id", out var value) ? value : null;
            if (id is not null && !(id is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 0))
            {
                var key = Js.Stringify(id);
                if (firstIndexById.TryGetValue(key, out var first))
                {
                    var path = $"/{collection}/{Js.Num(index)}/id";
                    details.Add(new("relationship/duplicate-id", Severity.Error, $"{path} duplicates relationship id {key}",
                        new JsonObject { ["diagramType"] = type.Name(), ["collection"] = collection, ["index"] = index, ["path"] = path },
                        new JsonObject { ["id"] = id.DeepClone(), ["firstPath"] = $"/{collection}/{Js.Num(first)}/id", ["duplicatePath"] = path },
                        [$"Set {path} to a unique relationship id."], null));
                }
                else firstIndexById[key] = index;
            }
            index++;
        }
        if (details.Count > 0)
            throw sink.ThrowDiagnosticProblems("Relationship identity validation failed", details.Select(d => d.Message), details: details);
    }

    static string? PayloadCollection(DiagramType type) => type switch { DiagramType.Sequence => "messages", DiagramType.Dataflow => "flows", _ => null };

    // diagram-semantics.mjs:74-101. The Viewer resolves a payload through the relationship's `data-edge-id`, so a
    // payload-bearing message or flow must carry an authored id.
    static void ValidatePayloadIdentity(DiagramType type, JsonObject diagram, DiagnosticSink sink)
    {
        var collection = PayloadCollection(type);
        var relationships = collection is null ? [] : diagram[collection].AsArrayOrEmpty();
        var details = new List<Diagnostic>();
        var index = 0;
        foreach (var relationship in relationships)
        {
            if (relationship is JsonObject r && r.ContainsKey("payload")   // `payload === undefined` skips; an authored null does not
                && (r["id"] is not { } id || Js.Trim(Js.PrimitiveString(id)).Length == 0))
            {
                var at = $"/{collection}/{Js.Num(index)}";
                var evidence = new JsonObject();
                if (r.ContainsKey("from")) evidence["from"] = r["from"]?.DeepClone();
                if (r.ContainsKey("to")) evidence["to"] = r["to"]?.DeepClone();
                details.Add(new("payload/missing-id", Severity.Error, $"{at}/payload requires {at}/id so the Viewer can resolve it",
                    new JsonObject { ["diagramType"] = type.Name(), ["collection"] = collection, ["index"] = index, ["path"] = $"{at}/payload" },
                    evidence, [$"set {at}/id to a stable, unique relationship id"], null));
            }
            index++;
        }
        if (details.Count > 0)
            throw sink.ThrowDiagnosticProblems("Payload identity validation failed", details.Select(d => d.Message), "payload/missing-id",
                new JsonObject { ["diagramType"] = type.Name(), ["collection"] = collection }, details);
    }

    // diagram-semantics.mjs:135-152. The schema pattern has passed: the href is an http(s) URL or a relative path. Against a
    // fixed https base a relative path always parses, so only an http(s) authority can be one no browser opens.
    static void ValidateReturnLink(DiagramType type, JsonObject diagram, DiagnosticSink sink)
    {
        if ((diagram["meta"] as JsonObject)?.Obj("return")?.Str("href") is not { } href
            || !(href.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
            || RepositoryLocation.HttpUrl(href) is not null) return;
        const string path = "/meta/return/href", message = path + " is not a URL a browser can open";
        JsonObject Subject() => new() { ["diagramType"] = type.Name(), ["path"] = path };
        throw sink.ThrowDiagnosticProblems("Return link validation failed", [message], "return/invalid-href", Subject(),
            [new("return/invalid-href", Severity.Error, message, Subject(), new JsonObject { ["href"] = href },
                ["use an http(s) URL with a valid host and port, or a relative path"], null)]);
    }

    // normalizeReturnLink (:154-161). Its shape test repeats the schema's, which every render has passed. A blank label would
    // leave the button without a name (the schema refuses one too).
    internal static ReturnLink? ReturnLinkOf(JsonObject meta) =>
        meta.Obj("return") is { } link && link.Str("href") is { } href
            ? new(href, link.Str("label") is { } label && Js.Trim(label).Length > 0 ? label : null) : null;

    // diagram-semantics.mjs:7-16. Authored `explanation` prose is passport-only reader context: it never enters the SVG and
    // rides in one JSON block keyed by node id.
    public static JsonObject? CollectExplanations(DiagramType type, JsonObject diagram)
    {
        var explanations = new JsonObject();
        foreach (var node in diagram[type.SemanticCollection()].AsArrayOrEmpty())
            if (node is JsonObject n && n["explanation"] is JsonValue value && value.TryGetValue<string>(out var text) && Js.Trim(text).Length > 0)
                explanations[n["id"] is { } id ? Js.PrimitiveString(id) : "undefined"] = Js.Trim(text);
        return explanations.Count > 0 ? explanations : null;
    }

    // diagram-semantics.mjs:106-116. Reader-only review context keyed by relationship id.
    public static JsonObject? CollectPayloads(DiagramType type, JsonObject diagram)
    {
        var collection = PayloadCollection(type);
        var payloads = new JsonObject();
        foreach (var relationship in collection is null ? [] : diagram[collection].AsArrayOrEmpty())
        {
            if (relationship is not JsonObject r || r["payload"] is not JsonObject payload) continue;
            var entry = new JsonObject { ["role"] = type == DiagramType.Dataflow ? "flow" : r.Str("variant") == "return" ? "response" : "request" };
            foreach (var (key, value) in payload) entry[key] = value?.DeepClone();   // { role, ...payload }
            payloads[r["id"] is { } id ? Js.PrimitiveString(id) : "undefined"] = entry;
        }
        return payloads.Count > 0 ? payloads : null;
    }
}
