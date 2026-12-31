using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// validator.mjs over an in-house JSON Schema 2020-12 evaluator that reproduces upstream's generated ajv validators
// (Ajv2020 { allErrors: true, strict: true }, every pattern compiled with the `u` flag) plus the synthetic `portablePath`
// keyword generate-validators.mjs:62-87 wraps around them. Keywords run in ajv's rule-group order: an up-front type error,
// then the untyped group ($ref const enum not anyOf oneOf allOf if), then the number, string, array and object groups,
// each skipped when the data is not of its type. A single declared type whose group has keywords reports its type error
// at that group's position, as ajv does.
public static partial class SchemaValidator
{
    internal sealed record SchemaError(string Keyword, string InstancePath, JsonObject Params, string Message);

    // Concurrent: Register (code analysis) can add schemas while other threads validate diagrams.
    static readonly ConcurrentDictionary<string, JsonObject> SchemasById = new(StringComparer.Ordinal);
    static readonly Dictionary<DiagramType, string> TypeSchemaIds = [];
    static readonly ConcurrentDictionary<string, Regex> Patterns = new(StringComparer.Ordinal);
    static readonly string[] NumberKeywords = ["maximum", "minimum", "exclusiveMaximum", "exclusiveMinimum", "multipleOf"];
    static readonly string[] StringKeywords = ["maxLength", "minLength", "pattern", "format"];
    // ajv's applicator keywords run `before: "uniqueItems"`, so it closes the array group.
    static readonly string[] ArrayKeywords = ["maxItems", "minItems", "prefixItems", "items", "contains", "uniqueItems"];
    static readonly string[] ObjectKeywords = ["maxProperties", "minProperties", "required", "propertyNames", "additionalProperties", "properties"];

    static SchemaValidator()
    {
        Load("common");
        foreach (var type in Enum.GetValues<DiagramType>()) TypeSchemaIds[type] = Load(type.Name());

        static string Load(string name) => Register(Resources.Text($"schemas/{name}.schema.json"));
    }

    // Adds a schema document under its $id, or `id` for draft-04 (code-analysis/schemas/validate.mjs: one Ajv2020 instance per
    // module, same options; import/sarif.mjs: AjvDraft04, whose rule groups and messages are the same for the keywords in use)
    // and returns that id for Errors(string, …). Registering the same $id again keeps the first document.
    internal static string Register(string json)
    {
        var schema = JsonNode.Parse(json)!.AsObject();
        var id = (schema["$id"] ?? schema["id"])!.GetValue<string>();
        CollectPatterns(schema);
        SchemasById.TryAdd(id, schema);
        return id;

        static void CollectPatterns(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (var (key, value) in obj)
                        if (key == "pattern" && value is JsonValue v && v.TryGetValue<string>(out var source)) Patterns.GetOrAdd(source, JsRegex.Translate);
                        else if (key == "format" && value is JsonValue f && f.TryGetValue<string>(out var format) && !Formats.ContainsKey(format))
                            throw new NotSupportedException($"JSON Schema format \"{format}\" is not ported");
                        else CollectPatterns(value);
                    break;
                case JsonArray arr: foreach (var item in arr) CollectPatterns(item); break;
            }
        }
    }

    // ajv's `validate.errors` for a registered schema; empty when the data is valid.
    internal static IReadOnlyList<SchemaError> Errors(string schemaId, JsonNode? data)
    {
        var errors = new List<SchemaError>();
        Evaluate(SchemasById[schemaId], data, "", schemaId, errors);
        return errors;
    }

    // validator.mjs validateSchema (:38-83). sourceReferencesOnly (:44-47): headless code analysis accepts a partial architecture
    // IR and keeps only the errors under /components/N/sources.
    public static void Validate(DiagramType type, JsonObject data, DiagnosticSink sink, bool sourceReferencesOnly = false)
    {
        if (!sourceReferencesOnly) data = WithNormalizedCardDots(type, data);
        var errors = Errors(type, data);
        if (sourceReferencesOnly) errors = [.. errors.Where(e => SourceReference().IsMatch(e.InstancePath))];
        if (errors.Count == 0) return;

        var diagramType = type.Name();
        var diagnostics = errors.Select(error =>
        {
            var (path, identity) = AnnotatedPath(error.InstancePath, data);
            var subject = new JsonObject { ["diagramType"] = diagramType, ["path"] = path };
            if (identity is not null) subject["identity"] = identity;
            // ajv only attaches error.schema with { verbose: true }, so upstream's `expected` is undefined and drops out.
            var evidence = new JsonObject { ["keyword"] = error.Keyword };
            foreach (var (key, value) in error.Params) evidence[key] = value?.DeepClone();
            return new Diagnostic($"schema/{error.Keyword}", Severity.Error, $"{AnnotatePath(error.InstancePath, data)} {error.Message}",
                subject, evidence, [.. SupportedFixes(error, path)], null);
        }).ToList();
        throw sink.ThrowDiagnosticError($"{diagramType} schema validation failed:\n{FormatErrors(errors, data)}", diagnostics);
    }

    // validator.mjs:47-57: a common colour name on a card dot passes the check. The authored document keeps its word.
    static JsonObject WithNormalizedCardDots(DiagramType type, JsonObject data)
    {
        static bool IsAlias(JsonNode? card) => card.Str("dot") is { } dot && Utils.NormalizeCardDot(dot) != dot;
        if (type == DiagramType.Explainer || data.Arr("cards") is not { } cards || !cards.Any(IsAlias)) return data;
        var copy = data.DeepClone().AsObject();
        foreach (var card in copy.Arr("cards")!.Where(IsAlias)) card!["dot"] = Utils.NormalizeCardDot(card.Str("dot"));
        return copy;
    }

    // The generated validator's `errors` (generate-validators.mjs:62-87): the schema's errors in ajv allErrors order, or, once
    // the schema passes, the single portablePath entry for a bad meta.output. Empty when the data is valid.
    internal static IReadOnlyList<SchemaError> Errors(DiagramType type, JsonNode data)
    {
        var errors = new List<SchemaError>();
        var id = TypeSchemaIds[type];
        if (Evaluate(SchemasById[id], data, "", id, errors)
            && data is JsonObject root && root["meta"] is JsonObject meta && meta["output"] is JsonValue output && output.TryGetValue<string>(out var outputPath))
        {
            try { PortablePath.Validate(outputPath, "output"); }
            catch (PortablePathException error)
            {
                errors.Add(new("portablePath", "/meta/output", new JsonObject { ["reason"] = error.Reason },
                    "must satisfy the portable output path contract"));
            }
        }
        return errors;
    }

    static IReadOnlyList<string> SupportedFixes(SchemaError error, string path)
    {
        string Param(string key) => Js.Stringify(error.Params[key]);
        string Plain(string key) => error.Params[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : Js.Stringify(error.Params[key]);
        return error.Keyword switch
        {
            "additionalProperties" => [$"remove unsupported property {Param("additionalProperty")}"],
            "false schema" => [$"remove unsupported value at {path}"],
            "required" => [$"add required property {Param("missingProperty")}"],
            "type" => [$"use {Param("type")} at {path}"],
            "enum" => ["choose one of the allowed values"],
            "pattern" => [$"match the required pattern {Param("pattern")}"],
            "minimum" => [$"use a value {Plain("comparison")} {Plain("limit")}"],
            "maximum" => [$"use a value {Plain("comparison")} {Plain("limit")}"],
            "minItems" => [$"provide at least {Plain("limit")} item(s)"],
            "maxItems" => [$"provide at most {Plain("limit")} item(s)"],
            "minLength" => [$"provide at least {Plain("limit")} character(s)"],
            "maxLength" => [$"provide at most {Plain("limit")} character(s)"],
            _ => [],
        };
    }

    // "/nodes/3/label" reads much better as "/nodes/3 (id: "router") /label" for the
    // LLM fixing the JSON; resolve the nearest enclosing element's id or label. (validator.mjs:4-19, verbatim: no ~1 unescaping)
    static (string path, string? identity) AnnotatedPath(string instancePath, JsonNode data)
    {
        if (instancePath.Length == 0) return ("/", null);
        JsonNode? node = data;
        string? hint = null;
        foreach (var seg in instancePath.Split('/').Skip(1))
        {
            if (node is not (JsonObject or JsonArray)) break;
            var numeric = seg.Length > 0 && seg.All(char.IsAsciiDigit);
            node = node switch
            {
                JsonArray arr => numeric && Js.ToNumber(seg) < arr.Count ? arr[(int)Js.ToNumber(seg)] : null,   // "length" & co. are never objects
                JsonObject obj => obj[numeric ? Js.Num(Js.ToNumber(seg)) : seg],
                _ => null,
            };
            if (node is JsonObject element && (element["id"] ?? element["label"]) is { } tag) hint = Js.String(tag);
        }
        return (instancePath, hint);
    }

    static string AnnotatePath(string instancePath, JsonNode data)
    {
        var (path, identity) = AnnotatedPath(instancePath, data);
        return identity is not null ? $"{path} (id/label: {Js.Quote(identity)})" : path;
    }

    static string FormatErrors(IReadOnlyList<SchemaError> errors, JsonNode data) => string.Join("\n", errors.Select(e =>
        $"  {AnnotatePath(e.InstancePath, data)} {e.Message}{(e.Params.Count > 0 ? " " + Js.Stringify(e.Params) : "")}"));

    // ---- evaluator ----

    static bool Evaluate(JsonNode schemaNode, JsonNode? data, string path, string docId, List<SchemaError>? errors)
    {
        if (schemaNode is JsonValue boolean)
        {
            if (boolean.GetValue<bool>()) return true;
            errors?.Add(new("false schema", path, [], "boolean schema is false"));
            return false;
        }
        var schema = schemaNode.AsObject();
        var valid = true;
        void Fail(string keyword, JsonObject parameters, string message) { valid = false; errors?.Add(new(keyword, path, parameters, message)); }
        bool Sub(JsonNode sub, JsonNode? subData, string subPath, List<SchemaError>? into) => Evaluate(sub, subData, subPath, docId, into);

        // type: up front, or deferred to its group's else-branch (ajv coerceAndCheckDataType / schemaKeywords)
        var typeNode = schema["type"];
        List<string> types = typeNode switch { null => [], JsonArray a => [.. a.Select(t => t!.GetValue<string>())], _ => [typeNode.GetValue<string>()] };
        var typeOk = types.Count == 0 || types.Any(t => TypeMatches(t, data));
        string? groupType = types.Count == 1 && GroupKeywords(types[0]) is { } own && own.Any(schema.ContainsKey) ? types[0] : null;
        void TypeError() => Fail("type", new JsonObject { ["type"] = typeNode!.DeepClone() }, $"must be {(typeNode is JsonArray ? string.Join(",", types) : types[0])}");
        if (!typeOk && groupType is null) TypeError();

        // untyped group
        if (schema["$ref"] is JsonNode reference)
        {
            var (target, targetDoc) = Resolve(reference.GetValue<string>(), docId);
            valid &= Evaluate(target, data, path, targetDoc, errors);
        }
        if (schema.TryGetPropertyValue("const", out var constant) && !JsonEqual(data, constant))
            Fail("const", new JsonObject { ["allowedValue"] = constant?.DeepClone() }, "must be equal to constant");
        if (schema["enum"] is JsonArray allowed && !allowed.Any(v => JsonEqual(data, v)))
            Fail("enum", new JsonObject { ["allowedValues"] = allowed.DeepClone() }, "must be equal to one of the allowed values");
        if (schema["not"] is JsonNode not && Sub(not, data, path, null))
            Fail("not", [], "must NOT be valid");
        if (schema["anyOf"] is JsonArray anyOf)
        {
            var scratch = errors is null ? null : new List<SchemaError>();
            if (!anyOf.Any(branch => Sub(branch!, data, path, scratch)))   // Any stops at the first passing branch, as ajv does
            {
                errors?.AddRange(scratch!);
                Fail("anyOf", [], "must match a schema in anyOf");
            }
        }
        if (schema["oneOf"] is JsonArray oneOf)
        {
            var scratch = errors is null ? null : new List<SchemaError>();
            int? first = null; JsonNode? passingSchemas = null;
            for (var i = 0; i < oneOf.Count; i++)
            {
                if (!Sub(oneOf[i]!, data, path, scratch)) continue;
                if (first is int f) { passingSchemas = new JsonArray(f, i); break; }   // a second pass stops ajv's branch chain
                first = i;
            }
            if (first is null || passingSchemas is not null)
            {
                errors?.AddRange(scratch!);
                Fail("oneOf", new JsonObject { ["passingSchemas"] = passingSchemas }, "must match exactly one schema in oneOf");
            }
        }
        if (schema["allOf"] is JsonArray allOf)
            foreach (var branch in allOf) valid &= Sub(branch!, data, path, errors);
        if (schema["if"] is JsonNode condition && (schema.ContainsKey("then") || schema.ContainsKey("else")))
        {
            var clause = Sub(condition, data, path, null) ? "then" : "else";
            if (schema[clause] is JsonNode branch && !Sub(branch, data, path, errors))
                Fail("if", new JsonObject { ["failingKeyword"] = clause }, $"must match \"{clause}\" schema");
        }

        // number group
        if (NumberKeywords.Any(schema.ContainsKey))
        {
            if (TypeMatches("number", data))
            {
                var d = data!.D();
                void Limit(string keyword, string comparison, Func<double, double, bool> fails)
                {
                    if (schema[keyword] is not JsonNode limit || !fails(d, limit.D())) return;
                    Fail(keyword, new JsonObject { ["comparison"] = comparison, ["limit"] = limit.D() }, $"must be {comparison} {Js.Num(limit.D())}");
                }
                Limit("maximum", "<=", (x, l) => x > l);
                Limit("minimum", ">=", (x, l) => x < l);
                Limit("exclusiveMaximum", "<", (x, l) => x >= l);
                Limit("exclusiveMinimum", ">", (x, l) => x <= l);
                if (schema["multipleOf"] is JsonNode multipleOfNode)
                {
                    var multipleOf = multipleOfNode.D();
                    var res = d / multipleOf;
                    // ajv: `m === 0 || res !== parseInt(res)`, and parseInt reads String(res), so 1e21 fails as V8 does.
                    if (multipleOf == 0 || res != ParseIntOfNumber(res))
                        Fail("multipleOf", new JsonObject { ["multipleOf"] = multipleOf }, $"must be multiple of {Js.Num(multipleOf)}");
                }
            }
            else if (groupType == "number") TypeError();
        }

        // string group
        if (StringKeywords.Any(schema.ContainsKey))
        {
            if (data is JsonValue sv && sv.TryGetValue<string>(out var s))
            {
                var length = Ucs2Length(s);
                if (schema["maxLength"] is JsonNode max && length > max.D())
                    Fail("maxLength", new JsonObject { ["limit"] = max.D() }, $"must NOT have more than {Js.Num(max.D())} characters");
                if (schema["minLength"] is JsonNode min && length < min.D())
                    Fail("minLength", new JsonObject { ["limit"] = min.D() }, $"must NOT have fewer than {Js.Num(min.D())} characters");
                if (schema["pattern"] is JsonNode patternNode && !Patterns[patternNode.GetValue<string>()].IsMatch(s))
                    Fail("pattern", new JsonObject { ["pattern"] = patternNode.GetValue<string>() }, $"must match pattern \"{patternNode.GetValue<string>()}\"");
                if (schema["format"] is JsonNode formatNode && formatNode.GetValue<string>() is var format && !Formats[format](s))
                    Fail("format", new JsonObject { ["format"] = format }, $"must match format \"{format}\"");
            }
            else if (groupType == "string") TypeError();
        }

        // array group
        if (ArrayKeywords.Any(schema.ContainsKey))
        {
            if (data is JsonArray arr)
            {
                if (schema["maxItems"] is JsonNode max && arr.Count > max.D())
                    Fail("maxItems", new JsonObject { ["limit"] = max.D() }, $"must NOT have more than {Js.Num(max.D())} items");
                if (schema["minItems"] is JsonNode min && arr.Count < min.D())
                    Fail("minItems", new JsonObject { ["limit"] = min.D() }, $"must NOT have fewer than {Js.Num(min.D())} items");
                var prefixLength = 0;
                if (schema["prefixItems"] is JsonArray prefixItems)
                {
                    prefixLength = prefixItems.Count;
                    for (var i = 0; i < Math.Min(arr.Count, prefixLength); i++) valid &= Sub(prefixItems[i]!, arr[i], $"{path}/{Js.Num(i)}", errors);
                }
                if (schema["items"] is JsonNode items)
                {
                    if (items is JsonValue itemsFlag && !itemsFlag.GetValue<bool>())
                    {
                        if (arr.Count > prefixLength)
                            Fail("items", new JsonObject { ["limit"] = prefixLength }, $"must NOT have more than {Js.Num(prefixLength)} items");
                    }
                    else for (var i = prefixLength; i < arr.Count; i++) valid &= Sub(items, arr[i], $"{path}/{Js.Num(i)}", errors);
                }
                if (schema["contains"] is JsonNode contains)
                {   // minContains 1: stop at the first match; on failure ajv keeps every item's errors and adds its own
                    var scratch = errors is null ? null : new List<SchemaError>();
                    var found = false;
                    for (var i = 0; i < arr.Count && !found; i++) found = Sub(contains, arr[i], $"{path}/{Js.Num(i)}", scratch);
                    if (!found)
                    {
                        errors?.AddRange(scratch!);
                        Fail("contains", new JsonObject { ["minContains"] = 1 }, "must contain at least 1 valid item(s)");
                    }
                }
                if (schema["uniqueItems"] is JsonValue unique && unique.GetValue<bool>() && arr.Count > 1 && Duplicate(arr, schema["items"]) is (int dupI, int dupJ))
                    Fail("uniqueItems", new JsonObject { ["i"] = dupI, ["j"] = dupJ }, $"must NOT have duplicate items (items ## {Js.Num(dupJ)} and {Js.Num(dupI)} are identical)");
            }
            else if (groupType == "array") TypeError();
        }

        // object group
        if (ObjectKeywords.Any(schema.ContainsKey))
        {
            if (data is JsonObject obj)
            {
                // ponytail: JsonObject order = insertion order; for-in would list integer-like keys first. Affects error order only.
                if (schema["maxProperties"] is JsonNode max && obj.Count > max.D())
                    Fail("maxProperties", new JsonObject { ["limit"] = max.D() }, $"must NOT have more than {Js.Num(max.D())} properties");
                if (schema["minProperties"] is JsonNode min && obj.Count < min.D())
                    Fail("minProperties", new JsonObject { ["limit"] = min.D() }, $"must NOT have fewer than {Js.Num(min.D())} properties");
                if (schema["required"] is JsonArray required)
                    foreach (var name in required.Select(r => r!.GetValue<string>()))
                        if (!obj.ContainsKey(name)) Fail("required", new JsonObject { ["missingProperty"] = name }, $"must have required property '{name}'");
                if (schema["propertyNames"] is JsonNode propertyNames)
                    foreach (var (key, _) in obj)
                        if (!Sub(propertyNames, JsonValue.Create(key), path, errors))   // the key's own errors sit at the object's path
                            Fail("propertyNames", new JsonObject { ["propertyName"] = key }, "property name must be valid");
                var properties = schema["properties"] as JsonObject;
                if (schema["additionalProperties"] is JsonNode additional && !(additional is JsonValue on && on.GetValue<bool>()))
                    foreach (var (key, value) in obj)
                    {
                        if (properties?.ContainsKey(key) == true) continue;
                        if (additional is JsonValue) Fail("additionalProperties", new JsonObject { ["additionalProperty"] = key }, "must NOT have additional properties");
                        else valid &= Sub(additional, value, $"{path}/{EscapePointer(key)}", errors);
                    }
                if (properties is not null)
                    foreach (var (key, sub) in properties)
                        if (obj.TryGetPropertyValue(key, out var value)) valid &= Sub(sub!, value, $"{path}/{EscapePointer(key)}", errors);
            }
            else if (groupType == "object") TypeError();
        }

        return valid;
    }

    // ajv uniqueItems (validation/uniqueItems.js), the first pair its generated loop reports as (i, j). With scalar item types
    // (loopN) it scans from the end keyed by the item's property-key string, skipping items of another type, so j is the later
    // index; otherwise (loopN2) it compares each item with every earlier one by deep equality, so j is the earlier index.
    static (int i, int j)? Duplicate(JsonArray arr, JsonNode? items)
    {
        List<string> itemTypes = items is JsonObject itemSchema ? itemSchema["type"] switch
        {
            JsonArray a => [.. a.Select(t => t!.GetValue<string>())],
            JsonValue v => [v.GetValue<string>()],
            _ => [],
        } : [];
        if (itemTypes.Count > 0 && !itemTypes.Any(t => t is "object" or "array"))
        {
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = arr.Count - 1; i >= 0; i--)
            {
                var item = arr[i];
                if (!itemTypes.Any(t => TypeMatches(t, item))) continue;
                var key = item is JsonValue s && s.GetValueKind() == JsonValueKind.String
                    ? s.GetValue<string>() + (itemTypes.Count > 1 ? "_" : "")
                    : Js.String(item);
                if (indices.TryGetValue(key, out var j)) return (i, j);
                indices[key] = i;
            }
            return null;
        }
        for (var i = arr.Count - 1; i > 0; i--)
            for (var j = i - 1; j >= 0; j--)
                if (JsonEqual(arr[i], arr[j])) return (i, j);
        return null;
    }

    [GeneratedRegex(@"^/components/\d+/sources(?:/|$)")]
    private static partial Regex SourceReference();

    static string[]? GroupKeywords(string type) => type switch
    {
        "number" => NumberKeywords, "string" => StringKeywords, "array" => ArrayKeywords, "object" => ObjectKeywords, _ => null,
    };

    // ajv checkDataType with strictNumbers (strict: true): numbers must be finite.
    static bool TypeMatches(string type, JsonNode? data) => type switch
    {
        "null" => data is null,
        "object" => data is JsonObject,
        "array" => data is JsonArray,
        "string" => data is JsonValue v && v.GetValueKind() == JsonValueKind.String,
        "boolean" => data is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
        "number" => data is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.IsFinite(v.D()),
        "integer" => data is JsonValue v && v.GetValueKind() == JsonValueKind.Number && double.IsFinite(v.D()) && v.D() == Math.Floor(v.D()),
        _ => false,
    };

    // fast-deep-equal over JSON values; numbers compare as doubles, so a C# 1 equals a parsed 1.0.
    static bool JsonEqual(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonArray x, JsonArray y) => x.Count == y.Count && x.Zip(y).All(p => JsonEqual(p.First, p.Second)),
        (JsonObject x, JsonObject y) => x.Count == y.Count && x.All(p => y.TryGetPropertyValue(p.Key, out var other) && JsonEqual(p.Value, other)),
        (JsonValue x, JsonValue y) => (x.GetValueKind(), y.GetValueKind()) switch
        {
            (JsonValueKind.String, JsonValueKind.String) => x.GetValue<string>() == y.GetValue<string>(),
            (JsonValueKind.Number, JsonValueKind.Number) => x.D() == y.D(),
            var (p, q) => p == q && p is JsonValueKind.True or JsonValueKind.False,
        },
        _ => false,
    };

    // ajv ucs2length: code points, a high surrogate followed by a low one counting once.
    static int Ucs2Length(string s)
    {
        var length = 0;
        for (var i = 0; i < s.Length; i++, length++)
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
        return length;
    }

    // parseInt(res): String(res), then the longest [+-]?digits prefix (NaN when there is none).
    static double ParseIntOfNumber(double res)
    {
        var s = Js.Num(res);
        var end = s.Length > 0 && s[0] == '-' ? 1 : 0;
        var start = end;
        while (end < s.Length && char.IsAsciiDigit(s[end])) end++;
        return end == start ? double.NaN : Js.ToNumber(s[..end]);
    }

    static string EscapePointer(string key) => key.Replace("~", "~0").Replace("/", "~1");

    // "common.schema.json#/$defs/id" against the referring document's $id; "#/$defs/x" stays in that document.
    static (JsonNode schema, string docId) Resolve(string reference, string docId)
    {
        var hash = reference.IndexOf('#');
        var uri = hash < 0 ? reference : reference[..hash];
        var targetDoc = uri.Length == 0 ? docId : new Uri(new Uri(docId), uri).AbsoluteUri;
        JsonNode node = SchemasById[targetDoc];
        if (hash >= 0)
            foreach (var token in reference[(hash + 1)..].Split('/').Skip(1))
            {
                var name = Uri.UnescapeDataString(token).Replace("~1", "/").Replace("~0", "~");
                node = node is JsonArray arr ? arr[(int)Js.ToNumber(name)]! : node[name]!;
            }
        return (node, targetDoc);
    }
}
