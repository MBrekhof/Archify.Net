using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// overlay/inject.mjs buildOverlay: the analysis layer added to a delivered architecture page, or to the standalone shell. The browser
// half is upstream's, embedded verbatim except for the edits listed in tools/capture-code-analysis-fixtures.mjs.
static class Overlay
{
    // overlay/client-assets.mjs: the leading newline keeps the opening tag on its own line.
    static string Asset(string name) => "\n" + Schemas.Resource($"overlay/client/{name}");
    static readonly Lazy<string> Css = new(() => Asset("overlay.css") + Asset("entry.css"));
    static readonly Lazy<string> Script = new(() => Schemas.Resource("overlay/prelude.js") + Asset("verification.js") + Asset("overlay.js"));

    // Embedded source text can contain `<!--` or `<script`, which would change how the closing tag is read.
    static string ScriptSafeJson(JsonNode value) => Js.Stringify(value).Replace("<", "\\u003c").Replace("\u2028", "\\u2028").Replace("\u2029", "\\u2029");

    // `html` is the delivered page of `ir`, or null for a standalone page. `writeSnippet` stores a source outside the page and gives its id.
    public static (string Html, JsonObject Overview) Build(JsonObject? ir, string? html, JsonObject graph, JsonObject facts, JsonObject findings, JsonObject? map, string sourceRoot, JsonObject run, Func<JsonObject, string>? writeSnippet = null)
    {
        var locale = run.Str("locale");
        if (ir is null) html = Shell.Standalone(Translator.Locale(locale), Path.GetFileName(sourceRoot));
        else if (!html!.Contains("data-node-id=") || !html.Contains("class=\"toolbar\""))
            throw Ca.Fail("overlay/not-archify-html", "The HTML does not look like an Archify architecture artifact.", null,
                new JsonObject { ["hasNodes"] = html.Contains("data-node-id="), ["hasToolbar"] = html.Contains("class=\"toolbar\"") },
                "pass the HTML written by `archify deliver architecture`");
        var diagnostics = findings["diagnostics"]!.AsArray();
        var review = run["review"]!.AsObject();
        var alignment = Alignment.AlignDiagram(ir, graph, map, facts, diagnostics, run);
        JsonArray listed = alignment["listed"]!.AsArray(), unmapped = alignment["unmapped"]!.AsArray();
        JsonNode? Moved(string key) { var value = alignment[key]; alignment.Remove(key); return value; }
        var overview = Overview.BuildOverview(listed, graph, facts, ir is not null ? unmapped : [], alignment["ambiguousModules"]!.AsArray(), run, ir is not null, Boundary.LayerCounts);
        // Files of the components, and of the unmapped modules a finding is about.
        var mentioned = listed.SelectMany(f => Ca.StringItems(f!["moduleIds"])).ToHashSet();
        var shown = alignment["components"]!.AsArray().Concat(unmapped.Where(m => mentioned.Contains(Js.String(m!["id"]))))
            .SelectMany(c => c!["fileList"]!.AsArray()).Select(f => Js.String(f!["path"]));
        var snippets = Snippets(diagnostics, sourceRoot, shown, facts, findings["externalEvidence"], writeSnippet);

        var payload = new JsonObject
        {
            ["generator"] = "bauify",
            ["ui"] = new JsonObject
            {
                ["mode"] = ir is not null ? "diagram" : "standalone", ["locale"] = Translator.Locale(locale), ["messages"] = new Translator(locale).Messages.DeepClone(),
                ["resume"] = run["resume"]?.DeepClone(), ["openByDefault"] = run["openAnalysis"]!.DeepClone(),
            },
            ["repository"] = graph["repository"]!.DeepClone(),
            ["pullRequest"] = null,
        };
        Overview.Put(payload, "unresolved", graph, "unresolved");
        Overview.Put(payload, "excluded", graph, "excluded");
        payload["totals"] = new JsonObject
        {
            ["modules"] = graph["modules"]!.AsArray().Count, ["edges"] = graph["edges"]!.AsArray().Count, ["files"] = facts["files"]!.AsArray().Count, ["findings"] = diagnostics.Count,
        };
        payload["hasFileFacts"] = true;
        foreach (var key in new[] { "components", "edges", "unmapped", "ambiguousModules" }) payload[key] = Moved(key);
        payload["findings"] = Moved("listed");
        payload["verification"] = run["verification"]?.DeepClone();
        payload["tasks"] = AiTask.Payloads(findings, facts, review);
        payload["overview"] = overview.DeepClone();
        payload["snippets"] = snippets;
        payload["architectureBrief"] = Shell.ArchitectureBrief(overview, graph["repository"]!.AsObject(), locale, ir is not null);

        var atlas3d = ir is null ? "" : $"<script type=\"application/json\" id=\"bauify-atlas3d-data\">{ScriptSafeJson(Atlas.Detail3d(findings))}</script>\n<script type=\"text/plain\" id=\"bauify-three\">{Schemas.Resource("overlay/vendor/three.min.js")}</script>\n";
        var injection = $"\n<!-- bauify overlay: authored diagram untouched; analysis layer below -->\n<script type=\"application/json\" id=\"bauify-analysis\">{ScriptSafeJson(payload)}</script>\n"
            + $"<script type=\"application/json\" id=\"bauify-atlas-data\">{ScriptSafeJson(Atlas.Build(graph, facts, diagnostics, review))}</script>\n"
            + $"<style id=\"bauify-style\">{Css.Value}</style>\n<script id=\"bauify-script\">{Script.Value}</script>\n"
            + $"{atlas3d}<style id=\"bauify-atlas-style\">{Asset("atlas.css")}</style>\n<script id=\"bauify-atlas-script\">{Asset("atlas.js")}</script>\n"
            + (ir is null ? "" : $"<style id=\"bauify-atlas3d-style\">{Asset("atlas3d.css")}</style>\n<script id=\"bauify-atlas3d-script\">{Asset("atlas3d.js")}</script>\n");
        var at = html.LastIndexOf("</body>", StringComparison.Ordinal);
        return (at < 0 ? html + injection : html[..at] + injection + html[at..], overview);
    }

    const int InlineSourceLimit = 8 * 1024 * 1024;

    // The captured text of every listed file and every file a finding points at, with its changes against the base commit. Once they need
    // more than the limit in the page, all of them go to `writeSnippet`.
    static JsonObject Snippets(JsonArray findings, string sourceRoot, IEnumerable<string> listed, JsonObject facts, JsonNode? externalEvidence, Func<JsonObject, string>? writeSnippet)
    {
        var captured = new Dictionary<string, string>();
        foreach (var f in externalEvidence.AsArrayOrEmpty().Concat(facts["files"]!.AsArray()))
            if (f.Str("sourceText") is { } text) captured[Js.String(f!["path"])] = text;
        var wanted = listed.ToList();
        void Want(JsonNode? file) { if (file.Truthy()) wanted.Add(Js.String(file)); }
        foreach (var f in findings)
        {
            var ev = f!["evidence"];
            foreach (var key in new[] { "imports", "closingLazyImports" }) foreach (var v in (ev?[key]).AsArrayOrEmpty()) Want(v!["file"]);
            var candidate = (ev?["partialInitCandidate"]).Truthy() ? ev!["partialInitCandidate"] : ev?["proof"];
            if (candidate.Truthy()) { Want(candidate!["entry"]); Want(candidate["importer"]); }
            Want(f["subject"]?["file"]);
            foreach (var location in (f["external"]?["locations"]).AsArrayOrEmpty()) Want(location!["file"]);
        }
        wanted = [.. wanted.Distinct()];
        var changes = SourceChanges.Of(sourceRoot, facts["repository"], wanted.Where(captured.ContainsKey).ToDictionary(file => file, file => captured[file]));
        var snippets = new JsonObject();
        var budget = InlineSourceLimit - 2;   // the braces
        JsonObject Deferred(JsonObject snippet) => new() { ["total"] = snippet["total"]!.DeepClone(), ["sourceId"] = writeSnippet!(snippet) };
        foreach (var file in wanted.Order(StringComparer.Ordinal))
        {
            if (!captured.TryGetValue(file, out var text))
            {
                // Working-tree facts never fall back to mutable source files.
                if (facts["repository"].Str("sourceKind") is "working-tree" or "git-tree") continue;
                if (SourceText.RealPath(sourceRoot) is not { } root || SourceText.ReadInside(root, file).Status != "ok") continue;
                text = Config.ReadUtf8(Path.GetFullPath(file, root));
            }
            var lines = LineRanges.Split(text);
            var snippet = new JsonObject { ["total"] = lines.Length, ["lines"] = Ca.Strings(lines) };
            if (changes.TryGetValue(file, out var change)) snippet["changes"] = change;
            if (writeSnippet is not null && budget >= 0)
            {
                budget -= (snippets.Count > 0 ? 1 : 0) + ScriptSafeJson(file).Length + 1 + ScriptSafeJson(snippet).Length;
                if (budget < 0) foreach (var (name, inline) in snippets.ToList()) snippets[name] = Deferred(inline!.AsObject());
            }
            snippets[file] = budget < 0 ? Deferred(snippet) : snippet;
        }
        return snippets;
    }
}
