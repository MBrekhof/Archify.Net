using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.Cli;

// bin/cli/draft-guide.mjs: what an author needs before the first draft of a native diagram. `guide --draft` prints it and the MCP
// tool archify_get_template is built from it. The `full` text form serves upstream's `draft` command, which is not ported.
public static partial class DraftGuide
{
    // Native examples can contain pins. Use the checklist for fresh drafts.
    static readonly (string Type, string Example)[] Examples =
    [
        ("architecture", "web-app-grid"), ("workflow", "tool-approval"), ("sequence", "cache-miss-request"), ("dataflow", "product-analytics"),
        ("lifecycle", "deployment-release"), ("erd", "orders"), ("tree", "payment-platform"), ("class", "payments"),
        ("timeline", "payment-incident"), ("waterfall", "checkout-request"),
    ];

    public static IReadOnlyList<string> Types { get; } = [.. Examples.Select(row => row.Type)];

    static JsonObject Json(string resource) => JsonNode.Parse(Resources.Text(resource))!.AsObject();

    static (string Name, JsonObject Target) ResolveDefinition(string reference, JsonObject defs, JsonObject common)
    {
        var match = Reference().Match(reference);
        var target = match.Groups[1].Success ? common : defs;
        var name = match.Groups[2].Value;
        return match.Success && target.ContainsKey(name) ? (name, target) : throw new InvalidOperationException($"Unresolved draft schema reference: {reference}");
    }

    // The mode schema already contains its local $defs. Follow fragment references
    // in their own document and include only reachable common definitions.
    static JsonObject CommonDefinitions(JsonObject schema, JsonObject common)
    {
        var selected = new JsonObject();
        var seen = new HashSet<JsonNode>(ReferenceEqualityComparer.Instance);
        void Visit(JsonNode? node, JsonObject defs)
        {
            if (node is not (JsonObject or JsonArray) || !seen.Add(node)) return;
            if (node is JsonObject shape && shape.Str("$ref") is { } reference)
            {
                var (name, target) = ResolveDefinition(reference, defs, common);
                if (ReferenceEquals(target, common)) selected[name] = target[name]!.DeepClone();
                Visit(target[name], target);
            }
            foreach (var child in node is JsonObject o ? o.Select(entry => entry.Value) : node.AsArray()) Visit(child, defs);
        }
        var local = schema["$defs"] as JsonObject ?? [];
        foreach (var (key, child) in schema) if (key != "$defs") Visit(child, local);
        return selected;
    }

    // Readers may take only the opening of either JSON field. Keep the first
    // paragraph of each section visible there and in the repository evidence book.
    static (string Opening, string[] Checks, string[] Details, string[] Shared) Guidance(string type)
    {
        var sections = SectionStart().Split(Resources.Text("references/authoring-defaults.md"));
        string[] Section(string name)
        {
            var value = sections.FirstOrDefault(s => Js.Trim(s.Split('\n', 2)[0]).ToLowerInvariant() == name)
                ?? throw new InvalidOperationException($"Missing authoring defaults for {name}");
            return ParagraphBreak().Split(Js.Trim(value[value.IndexOf('\n')..]));
        }
        var checks = Section("first draft checks");
        var details = Section(type);
        string[] shared = [.. new[] { "Composition and meaning", "Evidence and schema", "Presentation and modes" }
            .SelectMany(title => (string[])[$"## {title}", .. Section(title.ToLowerInvariant())])];
        return ($"{checks[0]}\n\n{details[0]}", checks[1..], details[1..], shared);
    }

    /// <summary>The guide of a native type as <c>guide --draft --json</c> prints it, or null for another type.</summary>
    public static JsonObject? For(string type)
    {
        if (Examples.FirstOrDefault(row => row.Type == type).Example is not { } example) return null;
        var (opening, checks, details, shared) = Guidance(type);
        var (schemaPath, examplePath) = ($"schemas/{type}.schema.json", $"examples/{example}.{type}.json");
        var schema = Json(schemaPath);
        return new()
        {
            ["ok"] = true, ["mode"] = "draft", ["type"] = type,
            ["instructions"] = string.Join("\n\n", [opening, .. details, .. shared]),
            ["checklist"] = string.Join("\n\n", [opening, .. checks]),
            ["textBudgets"] = TextBudgets.For(type), ["detail"] = TextBudgets.DetailGuidance,
            ["examplePath"] = examplePath, ["example"] = Json(examplePath),
            ["schemaPath"] = schemaPath, ["schema"] = schema,
            ["definitions"] = CommonDefinitions(schema, Json("schemas/common.schema.json")["$defs"]!.AsObject()),
        };
    }

    // Hide optional presentation, manual geometry and review controls in the field index.
    static readonly HashSet<string> AdvancedFields = new(("pos size pad origin gapX gapY cellW cellH entityW headerH rowH nodeW nodeMaxW typeW typeMaxW " +
        "via channelX channelY labelAt labelDx labelDy labelSegment fromSide toSide route bias width height " +
        "yOffset viewBox column_fit subtitle animation visual_preset legend feedback_links return views " +
        "parentHref translations engineering_profile href drilldowns brand icon tone change emphasis previousType " +
        "base_revision semanticChecks").Split(' '), StringComparer.Ordinal);

    static string Bounds(JsonNode? min, JsonNode? max) =>
        min is null && max is null ? "" : $"[{(min is null ? "" : Js.PrimitiveString(min))}..{(max is null ? "" : Js.PrimitiveString(max))}]";

    // The field index describes what to write on a first pass. The complete
    // schema returned by --json still accepts older layouts and supplied pins.
    static JsonObject FirstDraftFields(string type, JsonObject schema)
    {
        if (type is not ("architecture" or "workflow")) return schema;
        var draft = schema.DeepClone().AsObject();
        JsonObject Fields(params string[] path) => path.Aggregate(draft, (node, key) => node[key]!.AsObject())["properties"]!.AsObject();
        JsonArray Required(params string[] path) => path.Aggregate(draft, (node, key) => node[key]!.AsObject())["required"]!.AsArray();
        var fields = Fields();
        if (type == "architecture")
        {
            Required().Add("layout");
            Fields("properties", "layout")["mode"] = new JsonObject { ["const"] = "grid" };
            Required("properties", "components", "items").Add("row");
            Required("properties", "components", "items").Add("col");
            Fields("properties", "components", "items")["col"]!["maximum"] = Fields("properties", "layout")["cols"]!["maximum"]!.D() - 1;
        }
        else
        {
            fields["schema_version"] = new JsonObject { ["const"] = 2 };
            fields.Remove("layout");
            Fields("properties", "phases", "items").Remove("nodeIds");
            Required("properties", "phases", "items").Add("fromCol");
            Required("properties", "phases", "items").Add("toCol");
            Required("properties", "nodes", "items").Add("col");
            Fields("properties", "nodes", "items")["col"]!["maximum"] = Fields("properties", "phases", "items")["toCol"]!["maximum"]!.DeepClone();
        }
        return draft;
    }

    static string SchemaSummary(string type, JsonObject fullSchema, JsonObject definitions)
    {
        var schema = FirstDraftFields(type, fullSchema);
        // Queue each referenced shape once, including references inside other definitions.
        var used = new List<(string Name, JsonObject Defs)>();
        string Shape(JsonObject node, JsonObject defs)
        {
            if (node.Str("$ref") is { } reference)
            {
                var (name, target) = ResolveDefinition(reference, defs, definitions);
                var at = used.FindIndex(entry => entry.Name == name);
                if (at < 0) used.Add((name, target));
                else used[at] = (name, target);
                return name;
            }
            if (node.TryGetPropertyValue("const", out var constant)) return Js.Stringify(constant);
            if (node["enum"] is JsonArray values) return string.Join("|", values.Select(value => value is null ? "" : Js.PrimitiveString(value)));
            if (node["anyOf"] is JsonArray options) return string.Join(" or ", options.Select(option => Shape(option!.AsObject(), defs)));
            var nodeType = node.TryGetPropertyValue("type", out var kind) ? Js.String(kind) : "undefined";
            if (node["properties"] is JsonObject properties)
            {
                var fields = new List<string>();
                foreach (var (key, child) in properties)
                {
                    var required = (node["required"] as JsonArray)?.Any(name => Js.PrimitiveString(name) == key) == true;
                    if (!required && AdvancedFields.Contains(key) && !(key == "icon" && type is ("architecture" or "workflow"))
                        && !(key == "tone" && type == "architecture")) continue;
                    var value = Shape(child!.AsObject(), defs);
                    if (value.Length > 0 || required) fields.Add($"{key}{(required ? "" : "?")}: {(value.Length > 0 ? value : "object")}");
                }
                if (ReferenceEquals(node, schema)) return string.Join("\n", fields);
                return fields.Count == 0 ? "" : $"{{{string.Join(", ", fields)}}}{Bounds(node["minProperties"], node["maxProperties"])}";
            }
            return nodeType switch
            {
                "array" => $"array{Bounds(node["minItems"], node["maxItems"])}{(node["items"] is JsonObject items ? $" of {Shape(items, defs)}" : "")}",
                "string" => $"string{Bounds(node["minLength"], node["maxLength"])}{(node.Str("pattern") is { Length: > 0 } pattern ? $" /{pattern}/" : "")}",
                "object" => $"object{Bounds(node["minProperties"], node["maxProperties"])}",
                _ => $"{nodeType}{Bounds(node["minimum"], node["maximum"])}{(node["multipleOf"].Truthy() ? $" step {Js.PrimitiveString(node["multipleOf"])}" : "")}",
            };
        }
        var lines = new List<string>
        {
            "Core fields for fresh native drafts (? optional unless conditional, | alternatives, [min..max] value/length/count)",
            Shape(schema, schema["$defs"] as JsonObject ?? []),
        };
        for (var at = 0; at < used.Count; at++)   // Shape adds to the list
        {
            var (name, defs) = used[at];
            lines.Add($"{name} = {(name == "portableOutputPath" ? "portable POSIX-relative .html string" : Shape(defs[name]!.AsObject(), defs))}");
        }
        return string.Join("\n", lines);
    }

    static string FirstDraft(string type, string instructions)
    {
        // The opening and type rules precede shared sections and specialized subheadings.
        var notes = new List<string> { CoreEnd().Split(instructions, 2)[0].TrimEnd() };
        if (type == "architecture") notes.Add("For deployment ownership and README diagrams see references/authoring-defaults.md#architecture.");
        if (type == "erd") notes.Add("For identifying: false, omit variant or use dashed.");
        return string.Join("\n\n", [
            .. notes,
            $"Use fresh IDs and the reader’s language. Set meta.locale (bundled: {string.Join(", ", LocaleCatalog.SupportedLocales)}). Space CJK and ASCII apart. Count CJK as two text units.",
            "Preserve supplied geometry. Otherwise omit pixel pins, sizes, routing and canvas overrides. Omit animation, presets and subtitle unless requested. Override the legend only if needed for meaning.",
            "Trace default behavior, guards, bypasses and errors to the caller’s outcome. Show directions and conditions on canvas. A card alone cannot qualify an otherwise unconditional arrow. Never delete meaningful edge labels for spacing. At 1440px aim for 7.5px text or larger (6px floor) with no horizontal overflow.",
            "For repository diagrams use sources on primary elements and citations on relationships. Keep 1–3 inspected references per array, including after edits. Never cite cards. For compact patches follow the evidence book and run build. The session supplies repository, output and quality.",
            "For full native JSON set meta.output (portable relative .html) and meta.quality_profile (default showcase). For repositories pin meta.repository to a credential-free URL and 40-character revision, citing relative path, line and optional verified end_line. Run finalize directly, adding --repo-root for repositories.",
        ]);
    }

    /// <summary>formatDraftGuide: the text form of <see cref="For"/>'s result.</summary>
    public static string Format(JsonObject guide)
    {
        var (type, schemaPath) = (guide.Str("type")!, guide.Str("schemaPath")!);
        return string.Join("\n\n", [
            FirstDraft(type, guide.Str("instructions")!),
            $"Text budgets (units) {Js.Stringify(guide["textBudgets"])}\ndetail — {guide.Str("detail")}",
            SchemaSummary(type, guide["schema"]!.AsObject(), guide["definitions"]!.AsObject()),
            "Use the example for field shapes only. Follow the rules above for roles and layout.",
            $"Shape example ({guide.Str("examplePath")})\n{Js.Stringify(guide["example"])}",
            $"Full rules and schema: guide --draft {type} --json or references/authoring-defaults.md, {schemaPath} and schemas/common.schema.json.",
        ]);
    }

    [GeneratedRegex(@"^(common\.schema\.json)?#/\$defs/([^/]+)$")] private static partial Regex Reference();
    [GeneratedRegex("^## ", RegexOptions.Multiline)] private static partial Regex SectionStart();
    [GeneratedRegex(@"\r?\n\r?\n")] private static partial Regex ParagraphBreak();
    [GeneratedRegex("^## |^### Deployment ownership$", RegexOptions.Multiline)] private static partial Regex CoreEnd();
}
