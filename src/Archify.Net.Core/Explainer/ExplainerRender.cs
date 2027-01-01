using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// A JS `new Error(message)` the explainer modules throw without diagnostics; the facade reports it as internal/unclassified.
internal sealed class JsError(string message) : Exception(message);

// renderExplainer's options (render.mjs:37). Null is JS undefined: SourceText defaults to JSON.stringify(document), the
// maps and the diagnostics to empty.
internal sealed record RenderExplainerOptions(JsonObject? PreparedBundle = null, string? SourceText = null, JsonObject? SourceMap = null,
    string? SourcePath = null, JsonObject? PreparedSources = null, JsonObject? PreparedDiagrams = null, JsonArray? Diagnostics = null,
    string? PageDirectory = null)
{
    // render-explainer.mjs:21: {...bundle, preparedBundle: bundle, pageDirectory}
    public static RenderExplainerOptions FromBundle(JsonObject bundle, string? pageDirectory) => new(bundle, bundle.Str("sourceText"),
        bundle.Obj("sourceMap"), bundle.Str("sourcePath"), bundle.Obj("preparedSources"), bundle.Obj("preparedDiagrams"), bundle.Arr("diagnostics"), pageDirectory);
}

// archify 3.5.0 explainer/layout.mjs and explainer/render.mjs: the one-page reader for a validated canonical explainer and its
// separately prepared, immutable resources.
internal static partial class ExplainerRender
{
    // --- layout.mjs ---
    internal sealed class Item
    {
        public JsonNode? Id;
        public double Span, Min, Weight;
        public bool Explicit, Answer, Spacer;
        public JsonObject? Panel;
        public int PanelIndex;

        public JsonObject ToJson()
        {
            if (Spacer) return new() { ["spacer"] = true, ["span"] = Span };
            if (Answer) return new() { ["id"] = "answer", ["span"] = Span, ["min"] = Min, ["explicit"] = Explicit, ["weight"] = Weight, ["answer"] = true };
            var json = new JsonObject();
            if (Panel!.TryGetPropertyValue("id", out var id)) json["id"] = id?.DeepClone();
            json["span"] = Span;
            json["min"] = Min;
            json["explicit"] = Explicit;
            json["weight"] = Weight;
            json["panel"] = Panel.DeepClone();
            return json;
        }
    }

    static readonly HashSet<string> Unsized = new(StringComparer.Ordinal) { "id", "type", "span", "target", "source", "diagramType", "path", "url", "revision" };
    [GeneratedRegex("""viewBox=["']([^"']+)["']""")] private static partial Regex ViewBox();
    [GeneratedRegex("[ ,]+")] private static partial Regex ViewBoxSeparators();

    // Array.from(value).length: code points, a lone surrogate counting as one.
    static int CodePoints(string s)
    {
        var count = 0;
        for (var i = 0; i < s.Length; i++, count++) if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) i++;
        return count;
    }
    static double ContentSize(JsonNode? value) => value switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => CodePoints(s),
        JsonArray a => Sum(a.Select(ContentSize)),
        JsonObject o => Sum(o.Where(kv => !Unsized.Contains(kv.Key)).Select(kv => ContentSize(kv.Value))),
        _ => 0,
    };
    // reduce((n, v) => n + v, 0), left to right (Enumerable.Sum may vectorise).
    static double Sum(IEnumerable<double> values) { var n = 0.0; foreach (var v in values) n += v; return n; }

    static (double Span, double Min) Widths(JsonNode? block, JsonObject diagrams)
    {
        switch (block.Str("type"))
        {
            case "comparison": return block.Arr("columns")!.Count + 1 > 3 ? (8, 7) : (7, 6);
            case "code" or "diff": return (8, 7);
            case "chart": return (6, 5);
            case "snippet":
                var longest = Js.MaxOf(block.Str("text")!.Split('\n').Select(line => (double)line.Length));
                return longest > 72 ? (8, 7) : longest > 48 ? (6, 6) : (5, 4);
            case "diagram":
                var diagram = diagrams[block?["id"] is { } id ? Js.String(id) : "undefined"] as JsonObject;
                var match = diagram.Str("svg") is { } svg ? ViewBox().Match(svg) : null;
                var width = match is { Success: true } && ViewBoxSeparators().Split(match.Groups[1].Value) is { Length: > 2 } parts ? Js.ToNumber(parts[2]) : double.NaN;
                if (!(width != 0 && !double.IsNaN(width)))   // viewBox?.[2] || diagram?.spec?.meta?.canvas?.width || 0
                {
                    var canvas = diagram?["spec"]?["meta"]?["canvas"]?["width"];
                    width = canvas.Truthy() ? ToNumber(canvas) : 0;
                }
                return width > 1000 ? (12, 12) : (8, 8);
            default: return (4, 4);
        }
    }

    // isGuidedPanel (layout.mjs:5-8): one diagram, and steps that point into it.
    internal static bool IsGuidedPanel(JsonObject panel)
    {
        var blocks = panel["blocks"].AsArrayOrEmpty().ToList();
        var figures = blocks.Where(block => block.Str("type") == "diagram").ToList();
        return figures.Count == 1 && blocks.Any(block => block.Str("type") == "steps" && block!["items"].AsArrayOrEmpty().Any(step =>
            StrictEquals(step?["target"]?["diagram"], Has(step?["target"], "diagram", out _), figures[0]!["id"], Has(figures[0], "id", out _))));
    }

    // layoutExplainerPanels (layout.mjs:10-39): order-preserving twelve-column packing.
    internal static List<List<Item>> Rows(JsonObject document, JsonObject diagrams)
    {
        var answerSpan = document["answer"].Num("span");   // answer.span ?? 5, explicit when set (`@answer span`)
        var items = new List<Item> { new() { Span = answerSpan ?? 5, Min = answerSpan ?? 4, Explicit = Has(document["answer"], "span", out _), Weight = ContentSize(document["answer"]), Answer = true } };
        foreach (var (node, index) in document["panels"].AsArrayOrEmpty().Select((p, i) => (p, i)))
        {
            var panel = node!.AsObject();
            var (span, min) = IsGuidedPanel(panel) ? (12.0, 12.0)
                : panel["blocks"].AsArrayOrEmpty().Select(block => Widths(block, diagrams)).Aggregate((Span: 4.0, Min: 4.0), (best, next) => next.Span > best.Span ? next : best);
            var authored = panel.Num("span");   // panel.span ?? span
            items.Add(new() { Id = panel["id"], Span = authored ?? span, Min = authored ?? min, Explicit = panel.ContainsKey("span"), Weight = ContentSize(panel), Panel = panel, PanelIndex = index });
        }
        var rows = new List<List<Item>>();
        var row = new List<Item>();
        double used = 0;
        void Finish()
        {
            if (row.Count == 0) return;
            var remaining = 12 - used;
            var flexible = row.Where(item => !item.Explicit).ToList();
            Js.Sort(flexible, (a, b) => b.Weight - a.Weight);
            if (remaining != 0 && flexible.Count > 0) flexible[0].Span += remaining;
            else if (remaining != 0) row.Add(new() { Spacer = true, Span = remaining });
            rows.Add(row);
            row = [];
            used = 0;
        }
        foreach (var item in items)
        {
            if (used + item.Span > 12)
            {
                if (row.Count > 0 && Sum(row.Select(x => x.Min)) + item.Min <= 12)
                {
                    var deficit = used + item.Span - 12;
                    void Cut(Item x) { var d = Math.Min(deficit, x.Span - x.Min); x.Span -= d; deficit -= d; }
                    Cut(item);
                    var slack = row.ToList();
                    Js.Sort(slack, (a, b) => (b.Span - b.Min) - (a.Span - a.Min));
                    foreach (var x in slack) Cut(x);
                    used = Sum(row.Select(x => x.Span));
                }
                else Finish();
            }
            row.Add(item);
            used += item.Span;
            if (used == 12) Finish();
        }
        Finish();
        return rows;
    }

    /// <summary>layoutExplainerPanels' rows, as JSON.</summary>
    public static JsonArray Layout(JsonObject document, JsonObject? diagrams = null) =>
        new([.. Rows(document, diagrams ?? []).Select(row => (JsonNode?)new JsonArray([.. row.Select(item => (JsonNode?)item.ToJson())]))]);

    // --- render.mjs ---
    static readonly Lazy<string> Css = new(() => Resources.Text("explainer/reader.css")), ImageCss = new(() => Resources.Text("explainer/image.css"));
    // `archify <version>`, the generator the pinned native template names.
    static readonly Lazy<string> Generator = new(() => GeneratorMeta().Match(Resources.Text("assets/template.html")).Groups[1].Value);
    [GeneratedRegex("<meta name=\"generator\" content=\"([^\"]+)\">")] private static partial Regex GeneratorMeta();

    // escape (:13): String(value ?? '') with the five HTML characters escaped.
    static string E(JsonNode? value) => value is null ? "" : Js.EscapeHtml(Js.String(value));
    static string E(string? value) => Js.EscapeHtml(value);
    // json (:14): JSON.stringify with < > & U+2028 U+2029 as \u escapes, safe inside <script>.
    static string Json(JsonNode? value)
    {
        var text = Js.Stringify(value);
        var sb = new StringBuilder(text.Length);
        foreach (var c in text) sb.Append(c is '<' or '>' or '&' or '\u2028' or '\u2029' ? $"\\u{(int)c:x4}" : c);
        return sb.ToString();
    }
    // `${value}`: a missing key is undefined.
    static string T(JsonNode? parent, string key) => parent switch
    {
        JsonObject o when o.TryGetPropertyValue(key, out var value) => Js.String(value),
        JsonArray a when int.TryParse(key, out var index) && index >= 0 && index < a.Count => Js.String(a[index]),
        _ => "undefined",
    };
    // Number(value) for a JSON value.
    static double ToNumber(JsonNode? value) => value switch
    {
        null => 0,
        JsonValue v when v.TryGetValue<string>(out var s) => Js.ToNumber(s),
        JsonValue v when v.TryGetValue<bool>(out var b) => b ? 1 : 0,
        JsonValue v => v.D(),
        _ => double.NaN,
    };
    // String(text ?? '') for renderInline.
    static string Text(JsonNode? value) => value is null ? "" : Js.String(value);

    // JS `===` between two members; an absent member is undefined.
    static bool StrictEquals(JsonNode? a, bool hasA, JsonNode? b, bool hasB)
    {
        if (!hasA || !hasB) return !hasA && !hasB;
        if (a is null || b is null) return a is null && b is null;
        if (a is JsonValue x && b is JsonValue y)
        {
            var (kx, ky) = (x.GetValueKind(), y.GetValueKind());
            if (kx is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False) return kx == ky;
            if (kx != ky) return false;
            return kx == System.Text.Json.JsonValueKind.Number ? x.D() == y.D() : x.GetValue<string>() == y.GetValue<string>();
        }
        return ReferenceEquals(a, b);
    }
    static bool Has(JsonNode? node, string key, out JsonNode? value)
    {
        value = null;
        return node is JsonObject o && o.TryGetPropertyValue(key, out value);
    }

    // Toolbar glyphs, drawn with currentColor so they follow the theme (:17-26).
    static string Icon(string path) => $"<svg class=\"tool-icon\" viewBox=\"0 0 16 16\" aria-hidden=\"true\" focusable=\"false\"><path d=\"{path}\"/></svg>";
    static readonly string Chevron = Icon("M4.5 6.5 8 10l3.5-3.5"), Check = Icon("M3.5 8.5 6.5 11.5 12.5 4.5"),
        ImageIcon = Icon("M2.5 3.5h11v9h-11zM2.5 10.5l3-3 3 3 2-2 3 3M10.5 6.25a.75.75 0 1 0 0 .01"), Print = Icon("M4.5 6V2.5h7V6M4.5 11.5h-2v-5h11v5h-2M4.5 9.5h7v4h-7z"),
        Expand = Icon("M9.5 2.5h4v4M13.5 2.5 9.5 6.5M6.5 13.5h-4v-4M2.5 13.5l4-4"), Close = Icon("M4 4l8 8M12 4l-8 8"), Export = Icon("M8 2.5v7M5 6.5l3 3 3-3M3 11v2.5h10V11");
    // The Archify symbol (docs/assets/archify-mark.svg), for the favicon and the colophon (:27-29).
    const string Mark = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 360\" fill=\"none\"><path d=\"M151 94 81 164C67 178 60 191 60 212V248H97V212C97 204 100 199 106 193L179 120Z\" fill=\"#0856F5\"/><path d=\"M238 135C252 132 261 126 270 116L321 167C334 180 339 194 339 213V248H303V213C303 204 300 199 294 193Z\" fill=\"#1DBBB7\"/><rect x=\"146\" y=\"16\" width=\"110\" height=\"104\" rx=\"30\" fill=\"#0856F5\"/><rect x=\"18\" y=\"238\" width=\"110\" height=\"104\" rx=\"28\" fill=\"#0856F5\"/><rect x=\"274\" y=\"238\" width=\"108\" height=\"104\" rx=\"28\" fill=\"#1DBBB7\"/></svg>";
    static readonly string Favicon = "data:image/svg+xml," + Js.EncodeUriComponent(Mark);

    // factFormatters (render.mjs)
    static string[] Facts(Func<string, string, string, string> pick, int panels, int diagrams, int sources, string? pinned)
    {
        var facts = new List<string>
        {
            pick($"{panels} {(panels == 1 ? "panel" : "panels")}", $"{panels} 个面板", $"{panels} 個面板"),
        };
        if (diagrams != 0) facts.Add(pick($"{diagrams} {(diagrams == 1 ? "diagram" : "diagrams")} validated", $"{diagrams} 张图已通过结构校验", $"{diagrams} 張圖已通過結構驗證"));
        if (sources != 0) facts.Add(pick($"{sources} {(sources == 1 ? "source" : "sources")}", $"{sources} 个来源", $"{sources} 個來源"));
        if (!string.IsNullOrEmpty(pinned)) facts.Add(pick($"code pinned to {pinned}", $"代码固定在提交 {pinned}", $"程式碼固定於提交 {pinned}"));
        return [.. facts];
    }

    const string Ws = Js.WsClass;
    [GeneratedRegex($@"\n{Ws}*\n")] private static partial Regex Paragraphs();
    [GeneratedRegex($@"{Ws}+·{Ws}+")] private static partial Regex ScopeSeparator();
    [GeneratedRegex("""viewBox=["'][^"']*?[0-9.-]+[ ,]+[0-9.-]+[ ,]+([0-9.]+)""")] private static partial Regex NativeWidth();
    [GeneratedRegex(@"^lane-[0-9]+\z")] private static partial Regex BareLane();
    [GeneratedRegex(@"^<svg(?![A-Za-z0-9_])[^>]*>")] private static partial Regex ChartTag();
    [GeneratedRegex($@"{Ws}(?:width|height)=""[^""]*""")] private static partial Regex ChartSize();
    [GeneratedRegex(@"^data:image/(png|jpeg|webp|gif);base64,")] private static partial Regex ImageDataUrl();

    /// <summary>renderExplainer (render.mjs:36-128): the page. Throws ArchifyDiagnosticException for a missing prepared resource or
    /// a malformed diff, JsError for an inconsistent native child or bundle.</summary>
    public static string Render(JsonObject document, RenderExplainerOptions o)
    {
        var sourceText = o.SourceText ?? Js.Stringify(document);
        var sourceMap = o.SourceMap ?? [];
        var preparedSources = o.PreparedSources ?? [];
        var preparedDiagrams = o.PreparedDiagrams ?? [];
        var diagnostics = o.Diagnostics ?? [];
        var meta = document["meta"];
        // UPSTREAM-DEVIATION default-locale (Decision 3): upstream defaults a page without @meta locale to zh-CN (render.mjs:38).
        var locale = meta?["locale"].Truthy() == true ? Js.String(meta["locale"]) : "en";
        // Traditional Chinese tags get zh-TW controls, other zh* tags Simplified Chinese, every other language English.
        var localeKey = ExplainerBundle.LocaleKey(locale);
        string Pick(string en, string zh, string zhTw) => localeKey switch { "en" => en, "zh-TW" => zhTw, _ => zh };
        var words = JsonNode.Parse(ExplainerBundle.ReaderWords(localeKey))!.AsObject();
        string W(string key) => T(words, key);
        var sources = (preparedSources["sources"].Truthy() ? preparedSources["sources"] : preparedSources) as JsonObject ?? [];
        var assets = (preparedSources["assets"].Truthy() ? preparedSources["assets"] : null) as JsonObject ?? [];
        var diagrams = (preparedDiagrams["diagrams"].Truthy() ? preparedDiagrams["diagrams"] : preparedDiagrams) as JsonObject ?? [];
        var sourceSha256 = ExplainerBundle.Hash(sourceText);

        var footnotes = new JsonArray();
        var citations = new JsMap<string, int>();
        var allowRelativeLinks = ExplainerInline.AllowsRelativeLinks(document);
        string Inline(JsonNode? text, string? panelId = null, string? blockId = null) => ExplainerInline.Render(Text(text),
            new InlineContext { Document = document, Sources = sources, Diagrams = diagrams, PanelId = panelId, BlockId = blockId, Footnotes = footnotes, Citations = citations, AllowRelativeLinks = allowRelativeLinks });
        var panels = document["panels"].AsArrayOrEmpty().ToList();

        Exception Unavailable(JsonObject block, int panelIndex, int blockIndex, string message)
        {
            var pointer = $"/panels/{panelIndex}/blocks/{blockIndex}";
            var subject = new JsonObject();
            if (block.TryGetPropertyValue("type", out var type)) subject["component"] = type?.DeepClone();
            subject["path"] = pointer;
            if (o.SourcePath is not null) subject["input"] = o.SourcePath;
            foreach (var (key, value) in sourceMap[pointer] as JsonObject ?? []) subject[key] = value?.DeepClone();
            return new ArchifyDiagnosticException(message, [new("explainer/render-resource", Severity.Error, message, subject,
                new JsonObject { ["reason"] = message, ["example"] = "Prepare Git excerpts and native diagrams before rendering." }, [], null)]);
        }

        static bool HasAnchor(JsonNode? tokens) => tokens.AsArrayOrEmpty().Any(token => token.Str("type") == "link" || HasAnchor(token?["children"]));
        // diagramTargetLabel (render.mjs): what a step points at, in the words of the diagram.
        string TargetLabel(JsonNode target)
        {
            var diagram = diagrams[T(target, "diagram")];
            string NodeLabel(JsonNode? id)
            {
                var label = (diagram?["semantic"]?["nodes"]).AsArrayOrEmpty().FirstOrDefault(node => StrictEquals(node?["id"], Has(node, "id", out _), id, true))?["label"];
                return Js.String(label.Truthy() ? label : id);
            }
            if (target["node"].Truthy()) return NodeLabel(target["node"]);
            if (target["route"] is JsonArray { Count: 2 } route) return $"{NodeLabel(route[0])} → {NodeLabel(route[1])}";
            var title = diagram?["spec"]?["meta"]?["title"];
            return title.Truthy() ? Js.String(title) : T(target, "diagram");
        }
        // renderStepHeading (render.mjs): a step text with a link of its own stays as written, with the diagram link beside it; an
        // <a> never goes inside another.
        string StepHeading(JsonNode? item, string? panelId, string? blockId)
        {
            var text = Inline(item?["text"], panelId, blockId);
            if (item?["target"].Truthy() != true) return text;
            return HasAnchor(ExplainerInline.Parse(Text(item["text"]), new InlineOptions(AllowRelativeLinks: allowRelativeLinks)).Tokens)
                ? $"{text} {NativeLink(item["target"]!, E(TargetLabel(item["target"]!)))}" : NativeLink(item["target"]!, text);
        }
        string NativeLink(JsonNode target, string text)
        {
            var nativeHash = target["node"].Truthy() ? $"focus={Js.EncodeUriComponent(Js.String(target["node"]))}"
                : target["route"].Truthy() ? $"route={Js.EncodeUriComponent(T(target["route"], "0"))}~{Js.EncodeUriComponent(T(target["route"], "1"))}" : "";
            var edges = target["edges"].Truthy() ? $" data-diagram-edges=\"{E(Js.Stringify(target["edges"]))}\"" : "";
            return $"<a class=\"diagram-link\" href=\"#{E(target["diagram"])}\" data-diagram-link=\"{E(target["diagram"])}\" data-diagram-hash=\"{E(nativeHash)}\" data-step-target=\"true\"{edges}>{text}<span aria-hidden=\"true\"> ↗</span></a>";
        }

        string BlockHtml(JsonObject block, string? panelId, int panelIndex, int blockIndex)
        {
            string I(JsonNode? text) => Inline(text, panelId, block.Str("id"));
            string Each(JsonNode? list, Func<JsonNode?, string> html) => string.Concat(list.AsArrayOrEmpty().Select(html));
            var body = new StringBuilder();
            switch (block.Str("type"))
            {
                case "prose":
                    foreach (var text in Paragraphs().Split(block.Str("text")!)) body.Append($"<p>{I(text)}</p>");
                    break;
                case "list":
                    if (block["checklist"].Truthy()) { body.Append($"<ul class=\"checklist\">{Each(block["items"], text => $"<li><label><input type=\"checkbox\"><span>{I(text)}</span></label></li>")}</ul>"); break; }
                    var tag = block["ordered"].Truthy() ? "ol" : "ul";
                    body.Append($"<{tag} class=\"text-list\">{Each(block["items"], text => $"<li>{I(text)}</li>")}</{tag}>");
                    break;
                case "callout":
                    body.Append($"<aside class=\"callout {E(block["level"])}\">{(block["title"].Truthy() ? $"<h3>{I(block["title"])}</h3>" : "")}<p>{I(block["text"])}</p></aside>");
                    break;
                case "comparison":
                    string Cell(JsonNode? cell)
                    {
                        var assessed = cell?["assessment"].Truthy() == true;
                        var html = "";
                        if (assessed)
                        {
                            var fallback = Js.String(cell!["assessment"]) switch
                            {
                                "good" => Pick("Favorable", "有利", "有利"), "caution" => Pick("Tradeoff", "有代价", "有代價"), "bad" => Pick("Unfavorable", "不利", "不利"), _ => null,
                            };
                            var verdict = cell["verdict"].Truthy() ? cell["verdict"] : fallback;
                            html = $"<span class=\"assessment {E(cell["assessment"])}\"><span class=\"assessment-meter\" aria-hidden=\"true\"><i></i><i></i><i></i></span><b>{I(verdict)}</b></span>";
                        }
                        var same = StrictEquals(cell?["text"], Has(cell, "text", out _), cell?["verdict"], Has(cell, "verdict", out _));
                        return $"<td>{html}{(assessed && same ? "" : $"<span class=\"cell-text\">{I(cell?["text"])}</span>")}</td>";
                    }
                    body.Append($"<div class=\"table-scroll\"><table><thead><tr><th scope=\"col\">{(block["labelColumn"].Truthy() ? I(block["labelColumn"]) : "")}</th>");
                    body.Append(Each(block["columns"], text => $"<th scope=\"col\">{I(text)}</th>"));
                    body.Append($"</tr></thead><tbody>{Each(block["rows"], row => $"<tr id=\"{E(row?["id"])}\"><th scope=\"row\">{I(row?["label"])}</th>{Each(row?["cells"], Cell)}</tr>")}</tbody></table></div>");
                    break;
                case "facts":
                    body.Append($"<dl class=\"facts\">{Each(block["entries"], entry => $"<div><dt>{I(entry?["key"])}</dt><dd>{I(entry?["value"])}</dd></div>")}</dl>");
                    break;
                case "metric":
                {
                    var value = block.Num("value");
                    var limit = block.Num("limit");
                    var over = value is not null && limit is not null && value > limit;
                    var unit = E(block["unit"].Truthy() ? block["unit"] : null);
                    var hasUnit = block["unit"].Truthy();
                    body.Append($"<div class=\"metric{(over ? " metric-over-limit" : "")}\" data-metric-status=\"{(over ? "over-limit" : value is null ? "limit-only" : "within-limit")}\"><span class=\"metric-label\">{I(block["label"])}</span><p class=\"metric-value\">");
                    body.Append(value is null ? $"{Pick("Limit", "上限", "上限")} {E(block["limit"])}<span>{unit}</span>"
                        : $"{E(block["value"])}{(hasUnit ? $"<span>{unit}</span>" : "")}{(limit is null ? "" : $"<small> / {E(block["limit"])}{unit}</small>")}");
                    body.Append("</p>");
                    if (value is { } v && limit is > 0) body.Append($"<meter min=\"0\" max=\"{E(block["limit"])}\" value=\"{E(Js.Num(Math.Max(0, Math.Min(v, limit.Value))))}\" aria-label=\"{E(block["label"])}\">{E(block["value"])} / {E(block["limit"])}</meter>");
                    if (over) body.Append($"<p class=\"metric-overflow\">{Pick("Over limit by", "超限", "超限")} {E(Js.Num(value!.Value - limit!.Value))}{(hasUnit ? $" {unit}" : "")}</p>");
                    if (block["typical"].Truthy()) body.Append($"<span class=\"typical\">{W("typical")}</span>");
                    if (block["note"].Truthy()) body.Append($"<p class=\"fine\">{I(block["note"])}</p>");
                    body.Append("</div>");
                    break;
                }
                case "steps":
                    body.Append($"<ol class=\"steps\">{Each(block["items"], item =>
                        $"<li id=\"{E(item?["id"])}\"><b>{StepHeading(item, panelId, block.Str("id"))}</b>{(item?["detail"].Truthy() == true ? $"<p>{I(item["detail"])}</p>" : "")}</li>")}</ol>");
                    break;
                case "diagram":
                {
                    var id = block.Str("id")!;
                    var diagram = diagrams[id] as JsonObject;
                    if (diagram is null || !diagram["svg"].Truthy() || !diagram["html"].Truthy()) throw Unavailable(block, panelIndex, blockIndex, $"Missing prepared native diagram: {id}");
                    var svgText = Js.String(diagram["svg"]);
                    var titleNode = diagram["spec"]?["meta"]?["title"];
                    var title = titleNode.Truthy() ? titleNode : block["id"];
                    var svg = StaticSvg(svgText, id);
                    var previewClass = PreviewPrefix(id);
                    var nativeStyle = ScopeNativeCss(diagram["styles"] is { } styles ? Js.String(styles) : NativeStyles(Js.String(diagram["html"])), "." + previewClass, previewClass + "-", svgText);
                    var widthMatch = NativeWidth().Match(svgText);
                    var nativeWidth = widthMatch.Success ? Js.ToNumber(widthMatch.Groups[1].Value) : double.NaN;
                    // diagram.previewLanes ?? diagram.spec?.lanes ?? []
                    var lanes = (diagram["previewLanes"] ?? diagram["spec"]?["lanes"]).AsArrayOrEmpty().ToList();
                    var singleLane = lanes.Count == 1 ? " single-lane bare-lanes"
                        : lanes.Count > 0 && lanes.All(lane => BareLane().IsMatch(T(lane, "id"))) ? " bare-lanes" : "";
                    var nodeSources = (block["nodeSources"].Truthy() ? $" data-node-sources=\"{E(Js.Stringify(block["nodeSources"]))}\"" : "")
                        + (block["nodeBlocks"].Truthy() ? $" data-node-blocks=\"{E(Js.Stringify(block["nodeBlocks"]))}\"" : "");
                    var width = nativeWidth > 0 ? $" style=\"--native-width:{Js.Num(Js.Round(nativeWidth))}px\"" : "";
                    body.Append($"<figure class=\"diagram\"><figcaption><span class=\"diagram-title\">{E(title)}</span><span class=\"diagram-actions interactive\"><button class=\"tool-button explore-button\" type=\"button\" data-open-diagram=\"{E(id)}\" title=\"{W("exploreTitle")}\">{Expand}<span>{W("explore")}</span></button></span></figcaption>");
                    body.Append($"<div class=\"diagram-preview {previewClass}{singleLane}\" role=\"img\" aria-label=\"{E(title)}\"{nodeSources}{width}><style>{nativeStyle}</style>{svg}</div></figure>");
                    body.Append($"<p class=\"diagram-fit-status fine\" role=\"status\" hidden></p><details class=\"diagram-semantics\" open><summary>{W("graph")}</summary><ul>");
                    body.Append(Each(diagram["semantic"]?["nodes"], node => $"<li>{E(node?["label"].Truthy() == true ? node["label"] : node?["id"])} <code>{E(node?["id"])}</code></li>"));
                    body.Append(Each(diagram["semantic"]?["edges"], edge => $"<li><code>{E(edge?["from"])}</code> → <code>{E(edge?["to"])}</code>{(edge?["label"].Truthy() == true ? $" · {E(edge["label"])}" : "")}</li>"));
                    body.Append("</ul></details>");
                    if (block["changes"] is JsonArray { Count: > 0 } changes)
                        body.Append($"<dl class=\"changes\"><dt>{W("changes")}</dt>{Each(changes, change => $"<dd data-change-target=\"{E(change?["target"])}\"><span class=\"chip {E(change?["change"])}\">{W(Js.String(change?["change"]))}</span> {ChangeTargetName(diagram["semantic"], Js.String(change?["target"]))}</dd>")}</dl>");
                    break;
                }
                case "chart":
                {
                    var data = block["text"] is { } own ? own : preparedSources["charts"]?[Js.String(block["id"])];   // block.text ?? charts[id]
                    if (data is not JsonValue dv || !dv.TryGetValue<string>(out var text)) throw Unavailable(block, panelIndex, blockIndex, $"Missing prepared chart data: {T(block, "id")}");
                    var chart = ExplainerCharts.Compile(text);
                    if (!string.IsNullOrEmpty(chart.Error)) throw Unavailable(block, panelIndex, blockIndex, chart.Error);
                    var svg = ChartTag().Replace(chart.Svg!, tag => ChartSize().Replace(tag.Value, ""), 1);
                    body.Append($"<figure class=\"chart\" style=\"--native-width:{Js.Num(Js.Round(chart.Width ?? double.NaN))}px\">{svg}{(block["title"].Truthy() ? $"<figcaption>{I(block["title"])}</figcaption>" : "")}</figure>");
                    break;
                }
                case "snippet":
                {
                    var language = block["language"].Truthy();
                    body.Append($"<figure class=\"snippet\"><figcaption><span class=\"snippet-label\">{(block["title"].Truthy() ? I(block["title"]) : "")}{(language ? $"<code class=\"snippet-language\">{E(block["language"])}</code>" : "")}</span><button class=\"text-button interactive\" type=\"button\" data-copy>{W("copy")}</button></figcaption>");
                    body.Append($"<pre><code{(language ? $" class=\"language-{E(block["language"])}\"" : "")}>{E(block["text"])}</code></pre></figure>");
                    break;
                }
                case "code":
                {
                    var name = T(block, "source");
                    var source = sources[name] as JsonObject;
                    if (source is null || !source["path"].Truthy() || source["text"] is not JsonValue tv || !tv.TryGetValue<string>(out var text))
                        throw Unavailable(block, panelIndex, blockIndex, $"Code requires a Git excerpt: {name}");
                    var lines = source["lines"] is JsonArray l ? string.Join("–", l.Select(x => x is null ? "" : Js.String(x))) : "";
                    var language = block["language"].Truthy() ? $" class=\"language-{E(block["language"])}\"" : "";
                    body.Append($"<figure class=\"code\"><figcaption>{I($"[](source:{name})")}<span>{E(source["path"])}:{E(lines)}</span></figcaption><pre><code{language}>{E(text)}</code></pre></figure>");
                    break;
                }
                case "diff":
                {
                    var parsed = ExplainerDiff.Parse(block.Str("text")!, new DiffOptions(Component: "diff", Input: o.SourcePath, PanelId: panelId));
                    if (parsed.Diagnostics.Any(d => d.Severity == Severity.Error)) throw new ArchifyDiagnosticException($"Malformed diff: {T(block, "id")}", parsed.Diagnostics);
                    var caption = block["caption"].Truthy();
                    body.Append($"<figure class=\"diff\" data-diff-format=\"{parsed.Format}\"><figcaption>{(caption ? $"<span>{I(block["caption"])}</span>" : "")}<span class=\"diff-summary\"><span class=\"added\">+{T(parsed.Counts, "added")} {W("added")}</span> · <span class=\"removed\">−{T(parsed.Counts, "removed")} {W("removed")}</span></span></figcaption>");
                    body.Append($"<div class=\"diff-scroll\"><table class=\"diff-code\" aria-label=\"{(caption ? E(block["caption"]) : E(Pick("Code changes", "代码改动", "程式碼變更")))}\"><thead><tr><th scope=\"col\">{Pick("Old", "原行", "原行")}</th><th scope=\"col\">{Pick("New", "新行", "新行")}</th><th scope=\"col\">{Pick("Change", "改动", "變更")}</th></tr></thead><tbody>");
                    foreach (var row in parsed.Rows)
                    {
                        var (oldLine, newLine) = (row!["oldLine"], row["newLine"]);
                        body.Append($"<tr class=\"diff-line {E(row["kind"])}\" data-diff-kind=\"{E(row["kind"])}\"{(oldLine is null ? "" : $" data-old-line=\"{Js.String(oldLine)}\"")}{(newLine is null ? "" : $" data-new-line=\"{Js.String(newLine)}\"")}><td class=\"diff-number\">{(oldLine is null ? "" : Js.String(oldLine))}</td><td class=\"diff-number\">{(newLine is null ? "" : Js.String(newLine))}</td><td><code>{E(row["raw"])}</code></td></tr>");
                    }
                    body.Append("</tbody></table></div></figure>");
                    break;
                }
                case "image":
                {
                    var asset = assets[T(block, "id")] as JsonObject;
                    if (asset?["dataUrl"].Truthy() != true || !ImageDataUrl().IsMatch(Js.String(asset["dataUrl"])))
                        throw Unavailable(block, panelIndex, blockIndex, $"Missing contained image: {T(block, "id")}");
                    body.Append($"<figure class=\"image\"><img src=\"{E(asset["dataUrl"])}\" alt=\"{E(block["alt"])}\">{(block["caption"].Truthy() ? $"<figcaption>{I(block["caption"])}</figcaption>" : "")}</figure>");
                    break;
                }
                default: throw new JsError($"Unsupported explainer block: {T(block, "type")}");
            }
            return $"<div class=\"block block-{E(block["type"])}\" id=\"{E(block["id"])}\" data-block-type=\"{E(block["type"])}\">{body}</div>";
        }

        string ScopeHtml(string scope)
        {
            var parts = ScopeSeparator().Split(scope).Select(Js.Trim).Where(part => part.Length > 0).ToList();
            return parts.Count > 1 ? string.Concat(parts.Select(part => $"<span class=\"scope-chip\">{Inline(part)}</span>")) : $"<span>{Inline(scope)}</span>";
        }
        // Render in reading order so the first citation receives number one.
        var titleHtml = Inline(meta?["title"]);
        var titleText = PlainText(meta?["title"]);
        var askButton = $"<button type=\"button\" class=\"ask-button interactive\" aria-haspopup=\"dialog\">{W("ask")}</button>";
        var answer = document["answer"];
        var answerHtml = new StringBuilder($"<header class=\"panel-head\"><span class=\"panel-id answer-id\" aria-hidden=\"true\">{W("answerMark")}</span><h2>{W("answer")}</h2>{askButton}</header><div class=\"panel-body\"><p class=\"verdict\">{Inline(answer?["summary"])}</p>");
        if (answer?["reasons"] is JsonArray { Count: > 0 } reasons) answerHtml.Append($"<ol class=\"reasons\">{string.Concat(reasons.Select(reason => $"<li>{Inline(reason)}</li>"))}</ol>");
        answerHtml.Append("</div>");
        if (answer?["scope"].Truthy() == true) answerHtml.Append($"<p class=\"answer-scope\"><span class=\"scope-label\">{W("scope")}</span>{ScopeHtml(Js.String(answer["scope"]))}</p>");

        var board = new StringBuilder();
        foreach (var (row, rowIndex) in Rows(document, diagrams).Select((r, i) => (r, i)))
            foreach (var item in row)
            {
                if (item.Spacer) { board.Append($"<div class=\"board-spacer span{Js.Num(item.Span)}\" data-row=\"{rowIndex}\" aria-hidden=\"true\"></div>"); continue; }
                if (item.Answer) { board.Append($"<section id=\"answer\" class=\"panel answer-panel span{Js.Num(item.Span)}\" data-row=\"{rowIndex}\" data-span-min=\"{Js.Num(item.Min)}\"{(item.Explicit ? $" data-span-fixed=\"{Js.Num(item.Span)}\"" : "")}>{answerHtml}</section>"); continue; }
                var panel = item.Panel!;
                var panelId = panel.Str("id");
                var blocks = panel["blocks"].AsArrayOrEmpty().Select(b => b!.AsObject()).ToList();
                var measure = blocks.All(block => block.Str("type") is "prose" or "list" or "steps" or "callout" or "facts" or "metric") ? " data-measure=\"text\"" : "";
                var panelTitle = PlainText(panel["title"]);
                var title = Inline(panel["title"], panelId);
                var html = blocks.Select((block, n) => BlockHtml(block, panelId, item.PanelIndex, n)).ToList();
                var figures = blocks.Where(block => block.Str("type") == "diagram").ToList();
                // Steps that point into the panel's one diagram are read beside it: text left, diagram right.
                var body = IsGuidedPanel(panel)
                    ? $"<div class=\"panel-body guided\"><div class=\"guide-figure\">{html[blocks.IndexOf(figures[0])]}</div><div class=\"guide-text\">{string.Concat(html.Where((_, n) => blocks[n] != figures[0]))}</div></div>"
                    : $"<div class=\"panel-body\">{string.Concat(html)}</div>";
                board.Append($"<section class=\"panel span{Js.Num(item.Span)}{(figures.Count > 0 ? " diagram-panel" : "")}\" id=\"{E(panel["id"])}\" data-row=\"{rowIndex}\" data-span-min=\"{Js.Num(item.Min)}\"{(item.Explicit ? $" data-span-fixed=\"{Js.Num(item.Span)}\"" : "")}{measure} data-title=\"{E(panelTitle)}\"><header class=\"panel-head\"><a class=\"panel-id\" href=\"#{E(panel["id"])}\" aria-label=\"{E(panelTitle)}\">{item.PanelIndex + 1}</a><h2>{title}</h2>{askButton}</header>{body}</section>");
            }

        var documentSources = document["sources"].AsArrayOrEmpty().ToList();
        foreach (var source in documentSources) { var id = Js.String(source?["id"]); if (!citations.Has(id)) citations.Set(id, citations.Count + 1); }
        var sourceList = new StringBuilder();
        foreach (var (id, number) in citations.Entries)
        {
            var source = sources[id].Truthy() ? sources[id] : documentSources.FirstOrDefault(entry => entry?["id"] is JsonValue v && v.TryGetValue<string>(out var s) && s == id);
            var location = source?["path"].Truthy() == true
                ? $"<code>{E(source["path"])}{(source["lines"].Truthy() ? ":" + E(string.Join("–", source["lines"].AsArrayOrEmpty().Select(x => x is null ? "" : Js.String(x)))) : "")}{(source["revision"].Truthy() ? " @ " + E(source["revision"]) : "")}</code>"
                : "";
            var title = source?["url"].Truthy() == true ? allowRelativeLinks && ExplainerInline.IsSafeRelativeLink(Js.String(source["url"])) ? $"<a class=\"local-page-link\" href=\"{E(source["url"])}\">{E(source["title"])}</a>"
                : $"<a href=\"{E(source["url"])}\" target=\"_blank\" rel=\"noopener noreferrer\">{E(source["title"])}</a>"
                : source?["title"].Truthy() == true ? E(source["title"]) : E(id);
            sourceList.Append($"<li id=\"source-{E(id)}\" value=\"{number}\">{title}{location}</li>");
        }

        var children = new JsonObject();
        foreach (var (id, node) in diagrams)
        {
            var diagram = node as JsonObject;
            var html = diagram?["html"] is JsonValue h && h.TryGetValue<string>(out var s) ? s : throw new ArgumentException("The \"data\" argument must be of type string or an instance of Buffer, TypedArray, or DataView. Received undefined");
            var bytes = Encoding.UTF8.GetByteCount(html);
            if (diagram["sha256"].Truthy() && !(diagram["sha256"] is JsonValue sha && sha.TryGetValue<string>(out var hex) && hex == ExplainerBundle.Hash(html))) throw new JsError($"Native child hash mismatch: {id}");
            if (diagram.ContainsKey("bytes") && !(diagram["bytes"] is JsonValue b && b.GetValueKind() == System.Text.Json.JsonValueKind.Number && b.D() == bytes)) throw new JsError($"Native child byte count mismatch: {id}");
            var child = new JsonObject
            {
                ["sha256"] = diagram["sha256"].Truthy() ? diagram["sha256"]!.DeepClone() : ExplainerBundle.Hash(html),
                ["bytes"] = diagram["bytes"] is { } counted ? counted.DeepClone() : bytes,
            };
            foreach (var key in new[] { "diagramType", "checks", "composition", "specSha256" })
                if (diagram.TryGetPropertyValue(key, out var value)) child[key] = key == "checks" ? PortableChecks(value) : value?.DeepClone();
            children[id] = child;
        }

        // What a reader can check, stated next to the maker's mark.
        // The pinned revision only when every Git excerpt shares one (render.mjs:135-138).
        var excerptRevisions = sources.Select(kv => kv.Value)
            .Where(source => source?["path"].Truthy() == true && source["text"] is JsonValue t && t.GetValueKind() == System.Text.Json.JsonValueKind.String && source["revision"].Truthy())
            .Select(source => Js.String(source!["revision"]).ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        var pinnedText = excerptRevisions.Count == 1 ? excerptRevisions[0] is var p && p.Length > 7 ? p[..7] : p : null;
        var facts = Facts(Pick, panels.Count, diagrams.Count, citations.Count, pinnedText);
        // UPSTREAM-DEVIATION feedback-links (decision 8): an absent `@meta feedback_links` follows TemplateWriter.FeedbackLinksWhenAbsent
        // (off in the port), so no page names upstream's repository star or e-mail unless its draft asks (render.mjs:140).
        var hasFeedback = TemplateWriter.FeedbackLinks(meta?["feedback_links"]);
        var feedback = words["feedback"];
        string F(string key) => T(feedback, key);
        var starHtml = hasFeedback ? $"<span class=\"colophon-star-wrap\"><a class=\"colophon-star\" href=\"https://github.com/tt-a1i/archify\" target=\"_blank\" rel=\"noopener noreferrer\" aria-label=\"{F("starLabel")}\" aria-describedby=\"colophon-star-tip\"><span class=\"colophon-gh\" aria-hidden=\"true\"></span><span class=\"colophon-star-prompt\">{F("starPrompt")}</span><span class=\"colophon-star-pill\"><span class=\"colophon-star-icon\" aria-hidden=\"true\"></span><span>{F("star")}</span><span class=\"colophon-star-arrow\" aria-hidden=\"true\">&#8599;</span></span></a><span class=\"colophon-star-tip\" id=\"colophon-star-tip\" role=\"tooltip\"><strong>{F("starTitle")}</strong><span>{F("starBody")}</span></span></span>" : "";
        var feedbackHtml = hasFeedback ? $"<div class=\"colophon-feedback\"><details class=\"colophon-feedback-menu\" data-feedback-menu><summary class=\"colophon-btn\"><span class=\"colophon-btn-icon\" data-icon=\"chat\" aria-hidden=\"true\"></span><span>{F("trigger")}</span></summary><div class=\"colophon-popover\" role=\"menu\" aria-label=\"{F("trigger")}\"><a class=\"colophon-popover-item\" role=\"menuitem\" href=\"https://github.com/tt-a1i/archify/issues/new/choose\" target=\"_blank\" rel=\"noopener noreferrer\"><span class=\"colophon-item-icon\" data-icon=\"issue\" aria-hidden=\"true\"></span><span class=\"colophon-item-copy\"><strong>{F("issue")}</strong><span>{F("issueHint")}</span></span></a><a class=\"colophon-popover-item\" role=\"menuitem\" href=\"mailto:2801884530@qq.com?subject=Archify%20feedback\"><span class=\"colophon-item-icon\" data-icon=\"mail\" aria-hidden=\"true\"></span><span class=\"colophon-item-copy\"><strong>{F("email")}</strong><span>2801884530@qq.com</span></span></a><div class=\"colophon-popover-divider interactive\" role=\"separator\"></div><button class=\"colophon-popover-item colophon-popover-copy interactive\" type=\"button\" role=\"menuitem\" data-copy-email=\"2801884530@qq.com\"><span class=\"colophon-item-icon\" data-icon=\"copy\" aria-hidden=\"true\"></span><span class=\"colophon-item-copy\"><strong data-copy-label>{F("copyEmail")}</strong></span></button></div></details></div>" : "";
        var brandInner = $"<span class=\"colophon-mark\" aria-hidden=\"true\">{Mark}</span><span class=\"colophon-words\"><span class=\"colophon-name\">Archify{(hasFeedback ? " <span class=\"colophon-domain\">· archify.si</span>" : "")}</span><span class=\"colophon-tagline\">{W("tagline")}</span></span>";
        var brandHtml = hasFeedback ? $"<a class=\"colophon-brand\" href=\"https://archify.si\" target=\"_blank\" rel=\"noopener noreferrer\">{brandInner}</a>" : $"<span class=\"colophon-brand\">{brandInner}</span>";
        var colophon = $"<div class=\"colophon{(hasFeedback ? " colophon-has-feedback" : "")}\">{brandHtml}{starHtml}<div class=\"colophon-aside\"><p class=\"colophon-facts\">{string.Concat(facts.Select(fact => $"<span>{E(fact)}</span>"))}</p>{feedbackHtml}</div></div>";
        var footnotesHtml = footnotes.Count > 0
            ? $"<section class=\"typical-footnotes\"><h2>{Pick("Typical value notes", "典型值说明", "典型值說明")}</h2><ol>{string.Concat(footnotes.Select(note => $"<li id=\"{E(note?["id"])}\">{E(note?["label"])}: {E(note?["text"])}</li>"))}</ol></section>"
            : "";

        var dependencies = new JsonArray([.. preparedSources["dependencies"].AsArrayOrEmpty().Concat(preparedDiagrams["dependencies"].AsArrayOrEmpty()).Select(entry => entry?.DeepClone())]);
        var manifestSources = new JsonObject();
        foreach (var (id, source) in sources)
            manifestSources[id] = new JsonObject((source as JsonObject ?? []).Where(kv => kv.Key != "text").Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone())));
        var manifestAssets = new JsonObject();
        foreach (var (id, asset) in assets)
        {
            var identity = new JsonObject();
            foreach (var key in new[] { "sha256", "bytes", "mime" }) if (Has(asset, key, out var value)) identity[key] = value?.DeepClone();
            manifestAssets[id] = identity;
        }
        var manifest = new JsonObject { ["version"] = 1 };
        if (Has(meta, "id", out var artifactId)) manifest["artifactId"] = artifactId?.DeepClone();
        manifest["revision"] = null;   // positions only: these are set from the page below
        manifest["documentSha256"] = ExplainerBundle.Hash(Js.Stringify(document));
        manifest["sourceSha256"] = null;
        manifest["dependencies"] = null;
        manifest["children"] = children;
        manifest["sources"] = manifestSources;
        manifest["assets"] = manifestAssets;

        var bundle = o.PreparedBundle;
        if (bundle is null)
        {
            bundle = new JsonObject { ["schemaVersion"] = 1, ["kind"] = "archify-explainer-prepared", ["sourceText"] = sourceText, ["sourceMap"] = sourceMap.DeepClone() };
            if (o.SourcePath is not null) bundle["sourcePath"] = o.SourcePath;
            bundle["document"] = document.DeepClone();
            bundle["format"] = "json";
            bundle["diagnostics"] = diagnostics.DeepClone();
            bundle["preparedSources"] = preparedSources.DeepClone();
            bundle["preparedDiagrams"] = preparedDiagrams.DeepClone();
            bundle["dependencies"] = dependencies.DeepClone();
            bundle["source"] = new JsonObject { ["sha256"] = sourceSha256, ["bytes"] = Encoding.UTF8.GetByteCount(sourceText) };
            bundle["digest"] = ExplainerBundle.Hash(Js.Stringify(bundle));
        }
        if (bundle.Str("sourceText") != sourceText || Js.Stringify(bundle["document"]) != Js.Stringify(document))
            throw new JsError("Prepared bundle differs from rendered source or canonical document.");
        var directory = !string.IsNullOrEmpty(o.PageDirectory) ? o.PageDirectory
            : bundle.Str("baseDir") is { Length: > 0 } baseDir ? baseDir
            : bundle.Str("sourcePath") is { Length: > 0 } sourcePath ? Dirname(sourcePath) : null;
        var page = PortableBundle(bundle, directory);
        var revision = ExplainerBundle.Revision(page);
        manifest["revision"] = revision;
        manifest["sourceSha256"] = page["source"]?["sha256"]?.DeepClone() ?? sourceSha256;
        manifest["dependencies"] = new JsonArray([.. page["dependencies"].AsArrayOrEmpty().Select(entry => (JsonNode?)Without(entry, "contentBase64"))]);

        // The parts of the page a reader script needs, each only when its chunk is there (render.mjs).
        var hasDiagrams = diagrams.Count > 0;
        bool NamesDiagramPart(JsonNode? field) => field is JsonValue v && v.TryGetValue<string>(out var s)
            && ExplainerInline.Parse(s, new InlineOptions(AllowRelativeLinks: allowRelativeLinks)).References.Any(reference => reference.Str("kind") is "node" or "route");
        var allBlocks = panels.SelectMany(panel => panel!["blocks"].AsArrayOrEmpty()).ToList();
        var hasWalks = hasDiagrams && (diagrams.Any(kv => kv.Value.Str("diagramType") is "workflow" or "sequence")
            || allBlocks.Where(block => block.Str("type") == "steps").SelectMany(block => block!["items"].AsArrayOrEmpty())
                .Any(item => item?["target"].Truthy() == true || NamesDiagramPart(item?["text"]) || NamesDiagramPart(item?["detail"])));
        var hasSources = citations.Count > 0 || allBlocks.Any(block => block.Str("type") == "diagram" && (block!["nodeSources"].Truthy() || block["nodeBlocks"].Truthy()));
        string M(string key) => E(T(words["messages"], key));
        const string Count = "<span data-count>0</span>";
        var followButton = $"<button type=\"button\" class=\"tool-button\" aria-controls=\"explainer-follow-up-list\" aria-expanded=\"false\" hidden><span>{Pick($"View follow-ups ({Count})", $"查看追问（{Count}）", $"檢視追問（{Count}）")}</span></button>";
        var followDialogs = $"""
<div class="interactive follow-up-controls"><section id="explainer-follow-up-list" class="follow-up-list" data-follow-up-ui hidden aria-label="{Pick("View follow-ups", "查看追问", "檢視追問")}">
    <header><h2>{Pick("Follow-ups", "追问", "追問")}</h2><p class="follow-up-status" role="status"></p><button type="button">{Pick("Copy all follow-ups", "复制全部追问", "複製全部追問")}</button><button type="button">{W("close")}</button></header><div></div>
  </section>
  <section id="explainer-follow-up-annotation" class="follow-up-annotation" data-follow-up-ui hidden aria-labelledby="explainer-follow-up-annotation-title">
    <header><h2 id="explainer-follow-up-annotation-title"></h2><button type="button">{W("close")}</button></header>
    <p class="follow-up-body"></p><blockquote></blockquote><p class="follow-up-status" role="status"></p>
    <footer><button type="button">{Pick("Edit question", "编辑追问", "編輯追問")}</button><button type="button">{Pick("Delete", "删除", "刪除")}</button></footer>
  </section>
  <dialog class="ask-dialog" aria-labelledby="explainer-follow-up-composer-title"><form>
    <header><div><h2 id="explainer-follow-up-composer-title">{W("ask")}</h2><p class="ask-where"></p></div></header>
    <blockquote></blockquote><div class="ask-chips" role="group" aria-label="{W("askQuestion")}">{string.Concat(words["askChips"]!.AsArray().Select(chip => $"<button type=\"button\" data-chip aria-pressed=\"false\">{Js.String(chip)}</button>"))}</div>
    <textarea rows="4" aria-labelledby="explainer-follow-up-composer-title" placeholder="{W("askPlaceholder")}"></textarea>
    <footer><p class="ask-note" role="status"></p><button type="button" hidden>{W("askCopy")}</button>
      <button type="button">{W("askCancel")}</button><button class="primary" type="submit">{Pick("Save follow-up", "保存追问", "儲存追問")}<kbd>Ctrl ↵</kbd></button>
    </footer>
  </form></dialog>
  <dialog class="ask-dialog" aria-labelledby="explainer-follow-up-copy-title"><form>
    <h2 id="explainer-follow-up-copy-title">{Pick("Copy failed. Copy the selected text.", "复制失败，请手动复制选中文本。", "複製失敗，請手動複製選取的文字。")}</h2>
    <textarea rows="8" readonly aria-labelledby="explainer-follow-up-copy-title"></textarea>
    <footer><button type="button">{W("close")}</button></footer>
  </form></dialog>
  <button type="button" class="ask-floating" hidden aria-haspopup="dialog">{W("askQuote")}</button></div>
""".ReplaceLineEndings("\n");
        var walkBar = hasWalks ? $"""
<template id="explainer-walk-bar"><div class="walk-bar">
    <button type="button" data-walk="prev">← {W("prev")}</button><span class="walk-count"></span>
    <button type="button" data-walk="next">{W("next")} →</button><span class="walk-text" aria-live="polite"></span>
    <button type="button" data-walk="end">{W("end")}</button>
  </div></template>
""".ReplaceLineEndings("\n") : "";
        var sourceCard = hasSources ? $"""
<div class="source-card" role="group" aria-label="{M("sourceDetails")}" hidden>
    <header><span class="source-icon" aria-hidden="true">
      <svg viewBox="0 0 16 16" data-source-kind="code" hidden=""><path d="M5.5 5 2.5 8l3 3M10.5 5l3 3-3 3M9 3.5 7 12.5"/></svg>
      <svg viewBox="0 0 16 16" data-source-kind="web" hidden=""><path d="M8 2a6 6 0 1 0 0 12A6 6 0 0 0 8 2zM2 8h12M8 2c1.7 1.6 2.5 3.6 2.5 6S9.7 12.4 8 14C6.3 12.4 5.5 10.4 5.5 8S6.3 3.6 8 2z"/></svg>
      <svg viewBox="0 0 16 16" data-source-kind="note" hidden=""><path d="M4 2.5h5.5l2.5 2.5v8.5H4zM9.5 2.5V5H12M6 8h4M6 10.5h4"/></svg>
    </span><span class="source-head"><b></b><span class="source-where"></span></span><span class="source-number"></span></header>
    <p class="source-note source-content"></p><pre><code></code></pre><p class="source-note"></p>
    <footer>
      <a>{M("readParagraph")} ↗</a>
      <span class="source-pin">{M("sourcePinned")} <code></code></span>
      <a target="_blank" rel="noopener noreferrer">{M("openSource")} ↗</a>
    </footer>
  </div>
""".ReplaceLineEndings("\n") : "";

        var style = meta?["style"].Truthy() == true ? Js.String(meta["style"]) : "clean";
        var styles = words["styles"];
        var output = new StringBuilder();
        output.Append($"<!doctype html>\n<html lang=\"{E(locale)}\" data-style=\"{E(style)}\" data-archify-artifact=\"explainer\" data-artifact=\"{E(meta?["id"])}\" data-revision=\"{revision}\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><meta name=\"color-scheme\" content=\"light dark\"><meta name=\"generator\" content=\"{E(Generator.Value)}\"><meta name=\"description\" content=\"{E(answer?["summary"])}\"><title>{E(titleText)} · Archify</title><link rel=\"icon\" type=\"image/svg+xml\" href=\"{Favicon}\"><style>{Css.Value}</style><style id=\"explainer-image-style\" media=\"not all\">{ImageCss.Value}</style>{Shared.SoftwareNotices.Html}</head>");
        output.Append($"<body><a class=\"skip-link\" href=\"#board\">{Pick("Skip to content", "跳至正文", "跳至本文")}</a><div class=\"shell\"><header class=\"masthead\" data-title=\"{E(titleText)}\"><h1>{titleHtml}</h1><div class=\"tools interactive\"><div class=\"theme-controls\" role=\"group\" aria-label=\"{Pick("Theme", "主题", "主題")}\">");
        foreach (var theme in new[] { "auto", "light", "dark" }) output.Append($"<button type=\"button\" data-theme-choice=\"{theme}\" aria-pressed=\"{(theme == "auto" ? "true" : "false")}\">{W(theme)}</button>");
        output.Append($"</div><div class=\"tool-menu style-menu\"><button type=\"button\" class=\"tool-button\" data-style-toggle aria-haspopup=\"menu\" aria-expanded=\"false\" aria-label=\"{W("style")}\"><span class=\"style-swatch\" data-swatch=\"{E(style)}\"></span><span data-style-label>{T(styles, style)}</span>{Chevron}</button><div class=\"menu-options style-options\" role=\"menu\" aria-label=\"{W("style")}\" hidden>");
        foreach (var choice in new[] { "clean", "editorial", "product", "swiss" })
            output.Append($"<button type=\"button\" role=\"menuitemradio\" aria-checked=\"{(choice == style ? "true" : "false")}\" data-style-choice=\"{choice}\" tabindex=\"-1\"><span class=\"style-swatch\" data-swatch=\"{choice}\"></span><span>{T(styles, choice)}</span>{Check}</button>");
        output.Append($"</div></div><div class=\"tool-menu export-menu\"><button type=\"button\" class=\"tool-button\" data-export-toggle aria-haspopup=\"menu\" aria-expanded=\"false\">{Export}<span>{W("export")}</span>{Chevron}</button><div class=\"menu-options\" role=\"menu\" aria-label=\"{W("export")}\" hidden><p class=\"menu-label\" role=\"presentation\">{W("image")}</p>");
        foreach (var (format, label, index) in new[] { ("png", "PNG", 0), ("webp", "WebP", 1), ("jpeg", "JPG", 2) })
            output.Append($"<button type=\"button\" role=\"menuitem\" tabindex=\"-1\" data-export-image=\"{format}\" aria-label=\"{W("image")} {label}\">{ImageIcon}<span>{label}</span><small>{T(words["imageHints"], index.ToString())}</small></button>");
        output.Append($"<hr role=\"separator\"><button type=\"button\" role=\"menuitem\" tabindex=\"-1\" data-print>{Print}<span>{W("print")}</span></button></div></div>{followButton}</div></header><main id=\"board\"><div class=\"board\">{board}</div></main>");
        output.Append($"<footer>{footnotesHtml}<section class=\"sources\"><h2>{W("sources")}</h2><ol>{sourceList}</ol></section>{colophon}</footer></div>");
        output.Append($"<dialog class=\"viewer-dialog\" id=\"diagram-dialog\" aria-labelledby=\"diagram-dialog-title\"><header><h2 id=\"diagram-dialog-title\"></h2><button type=\"button\" class=\"viewer-close\" data-close-diagram>{Close}<span>{W("close")}</span><kbd>Esc</kbd></button></header><p class=\"dialog-loading\" role=\"status\">{W("loading")}</p></dialog>{followDialogs}{sourceCard}{walkBar}{ImageDefinitions}<div id=\"toast\" role=\"status\" aria-live=\"polite\"></div>");
        output.Append($"<script type=\"application/json\" id=\"archify-explainer-prepared\">{Json(ExplainerBundle.Pack(page))}</script><script type=\"application/json\" id=\"explainer-manifest\">{Json(manifest)}</script><script type=\"application/json\" id=\"explainer-reader-words\">{Json(words)}</script>{ExplainerBundle.ReaderScripts([.. ExplainerBundle.ReaderChunkNames.Where(name => name switch { "viewer" => hasDiagrams, "walks" => hasWalks, "sources" => hasSources, _ => true })])}</body></html>");
        return output.ToString();
    }

    static JsonObject? Without(JsonNode? entry, string key) =>
        entry is JsonObject o ? new JsonObject(o.Where(kv => kv.Key != key).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone()))) : null;

    // Native check filenames refer to disposable build files, not reader resources (portableChecks, :131-135).
    static JsonNode? PortableChecks(JsonNode? checks)
    {
        if (checks?["check"].Truthy() != true || checks is not JsonObject o) return checks?.DeepClone();
        var copy = o.DeepClone().AsObject();
        copy["check"] = o["check"] is JsonObject check ? Without(check, "file") : new JsonObject();   // {file, ...check} = a truthy primitive: {}
        return copy;
    }

    // path.dirname: '.' for a bare name.
    static string Dirname(string path) => Path.GetDirectoryName(path) is { Length: > 0 } directory ? directory : path.Length > 0 && path[0] is '/' or '\\' ? path[..1] : ".";
    // path.win32.isAbsolute: a leading separator, or a drive letter, a colon and a separator.
    static bool IsAbsolute(string path) => path.Length > 0 && (path[0] is '/' or '\\' || (path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\'));

    // The retained definitions of the image export (render.mjs imageDefinitions); always there, as its chunk.
    static readonly string ImageDefinitions = """
<template id="explainer-image-definitions">
    <div data-archify-retained-defs aria-hidden="true" style="position:fixed!important;left:-100000px!important;top:0!important;width:0!important;height:0!important;overflow:hidden!important;contain:layout paint style!important;pointer-events:none!important">
      <svg style="display:block!important;overflow:hidden!important"><defs></defs></svg>
    </div>
  </template>
""".ReplaceLineEndings("\n");

    // The draft and what only its author's machine needs; `patch explainer` reads the draft again from its file beside the page.
    static readonly HashSet<string> DraftKeys = ["inputPath", "sourceText", "sourceMap", "sourcePath", "diagnostics"];

    /// <summary>portableBundle (render.mjs): what a shared page carries. The draft stays out, a chart's data file is replaced by its
    /// plotted series and a repository file by its cited lines, local files are named relative to the page, and the result is signed
    /// again. ponytail: Windows path semantics (path.win32), the platform the port and its goldens run on.</summary>
    /// <remarks>UPSTREAM-DEVIATION page-paths: upstream writes a relative path with the separator of its platform, so a page made on
    /// Windows says `src\a.js`, for a path in Git too. The port always writes `/`.</remarks>
    internal static JsonObject PortableBundle(JsonObject bundle, string? directory)
    {
        var page = new JsonObject(bundle.Where(kv => !DraftKeys.Contains(kv.Key)).Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone()))) { ["draftOmitted"] = true };
        var charts = page["preparedSources"]?["charts"] as JsonObject;
        var sources = page["preparedSources"]?["sources"] as JsonObject;
        foreach (var entry in (page["dependencies"] ??= new JsonArray()).AsArray().OfType<JsonObject>())
        {
            void Freeze(string text) => (entry["sha256"], entry["bytes"], entry["contentBase64"]) =
                (ExplainerBundle.Hash(text), Encoding.UTF8.GetByteCount(text), Convert.ToBase64String(Encoding.UTF8.GetBytes(text)));
            var id = T(entry, "id");
            if (entry.Str("kind") == "data" && charts.Str(id) is { } series)
            {
                Freeze(series);
                entry["series"] = true;
            }
            else if (entry.Str("kind") == "repository" && sources?[id] is JsonObject source && source.Str("text") is { } excerpt)
            {
                var (sha256, bytes) = (entry.Str("sha256"), entry.Num("bytes"));
                Freeze(excerpt);
                // A bundle prepared before the excerpts were frozen: its source follows, for the checker binds the two.
                if (sha256 != entry.Str("sha256") || bytes != entry.Num("bytes")) (source["sha256"], source["bytes"]) = (entry["sha256"]!.DeepClone(), entry["bytes"]!.DeepClone());
            }
        }
        if (!string.IsNullOrEmpty(directory))
        {
            if (page.TryGetPropertyValue("baseDir", out var baseDir)) page["baseDir"] = LocalPath(baseDir, directory);
            if (page["preparedDiagrams"] is not JsonObject preparedDiagrams) page["preparedDiagrams"] = preparedDiagrams = [];
            if (preparedDiagrams["diagrams"] is not JsonObject diagrams) preparedDiagrams["diagrams"] = diagrams = [];
            foreach (var diagram in diagrams.Select(kv => kv.Value).OfType<JsonObject>())
                if (diagram.TryGetPropertyValue("checks", out var checks)) diagram["checks"] = PortableChecks(checks);
            foreach (var entry in page["dependencies"]!.AsArray().OfType<JsonObject>())
                if (entry["path"].Truthy()) entry["path"] = LocalPath(entry["path"], directory);
        }
        page["digest"] = ExplainerBundle.Digest(page);
        return page;
    }

    static JsonNode? LocalPath(JsonNode? value, string directory)
    {
        if (value is not JsonValue v || !v.TryGetValue<string>(out var path)) return value?.DeepClone();
        var absolute = IsAbsolute(path) ? path : Path.GetFullPath(Path.Combine(directory, path));
        var relative = Path.GetRelativePath(directory, absolute).Replace(Path.DirectorySeparatorChar, '/');
        // Different Windows volumes have no relative path. Frozen content stays usable; a missing origin must not be mistaken for the
        // output directory during patching.
        if (IsAbsolute(relative)) return null;
        // A path that climbs out of the page's folder into a home folder the page is not in names private folders of its author.
        if (relative.Split('/').Contains("..") && HomePrefix(absolute) is { } home && !IsWithinHome(directory, home)) return null;
        return relative.Length == 0 ? "." : relative;
    }

    [GeneratedRegex(@"^([A-Za-z]:)?(/(?:Users|home)/[^/]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex HomeFolder();
    // homePrefix (render.mjs): the leading /Users/<name> or /home/<name>, with its drive, of a path.
    static string? HomePrefix(string path) => HomeFolder().Match(path.Replace('\\', '/')) is { Success: true } match ? match.Groups[1].Value.ToUpperInvariant() + match.Groups[2].Value : null;
    // isWithinHome (render.mjs): without case on Windows.
    static bool IsWithinHome(string directory, string home)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        directory = directory.Replace('\\', '/');
        return directory.Equals(home, comparison) || directory.StartsWith(home + "/", comparison);
    }

    // --- native previews (:158-223) ---
    [GeneratedRegex(@"(?<![A-Za-z0-9_-])id=""([^""]+)""")] private static partial Regex ElementId();
    [GeneratedRegex(@"url\(#([^\)]+)\)")] private static partial Regex UrlRef();
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(href|xlink:href)=""#([^""]+)""")] private static partial Regex HrefRef();
    [GeneratedRegex(@"(?<![A-Za-z0-9_])(aria-labelledby|aria-describedby)=""([^""]+)""")] private static partial Regex AriaRef();
    [GeneratedRegex($@"{Ws}(?:tabindex=""[^""]*""|role=""button""|aria-pressed=""[^""]*"")")] private static partial Regex Interactive();
    [GeneratedRegex("[^A-Za-z0-9_-]")] private static partial Regex PrefixUnsafe();

    // previewPrefix (:187)
    static string PreviewPrefix(string id) => "preview-" + PrefixUnsafe().Replace(id, "-");

    // staticSvg (:159-168): native SVG identifiers prefixed in the preview only; data-node-id and data-edge-id stay semantic.
    static string StaticSvg(string svg, string id)
    {
        var prefix = PreviewPrefix(id) + "-";
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);   // lookup only
        foreach (Match match in ElementId().Matches(svg)) ids[match.Groups[1].Value] = prefix + match.Groups[1].Value;
        string Mapped(string value) => ids.TryGetValue(value, out var mapped) ? mapped : value;
        var result = ElementId().Replace(svg, m => $"id=\"{E(ids[m.Groups[1].Value])}\"");
        result = UrlRef().Replace(result, m => $"url(#{Mapped(m.Groups[1].Value)})");
        result = HrefRef().Replace(result, m => $"{m.Groups[1].Value}=\"#{E(Mapped(m.Groups[2].Value))}\"");
        result = AriaRef().Replace(result, m => $"{m.Groups[1].Value}=\"{E(string.Join(' ', Js.SplitOnSpaces(m.Groups[2].Value).Select(Mapped)))}\"");
        return Interactive().Replace(result, "");
    }

    // plainText (render.mjs:106-107): the inline text without its markup, a link by its label.
    static string PlainText(JsonNode? value)
    {
        static string Plain(JsonNode? tokens) => string.Concat(tokens.AsArrayOrEmpty().Select(token =>
            token?["children"] is { } children ? Plain(children) : token.Str("type") == "link" ? token.Str("label") : token?["value"].Truthy() == true ? Js.String(token["value"]) : ""));
        return Plain(ExplainerInline.Parse(Text(value), new InlineOptions()).Tokens);
    }

    // changeTargetName (render.mjs:200-206): a node by its label, an edge by its ends and label; a name another node or edge
    // also carries keeps the target's ID beside it.
    static string ChangeTargetName(JsonNode? semantic, string target)
    {
        var nodes = semantic?["nodes"].AsArrayOrEmpty().ToList() ?? [];
        string Label(JsonNode? id)
        {
            var node = nodes.FirstOrDefault(node => StrictEquals(node?["id"], Has(node, "id", out _), id, true));
            return node?["label"].Truthy() == true ? Js.String(node["label"]) : Js.String(id);
        }
        var names = nodes.Select(node => (Id: node?["id"], Name: Label(node?["id"])))
            .Concat((semantic?["edges"]).AsArrayOrEmpty().Select(edge => (Id: edge?["id"],
                Name: $"{Label(edge?["from"])} → {Label(edge?["to"])}{(edge?["label"].Truthy() == true ? $" · {Js.String(edge["label"])}" : "")}"))).ToList();
        var name = names.FirstOrDefault(entry => entry.Id is JsonValue v && v.TryGetValue<string>(out var s) && s == target).Name ?? target;
        return names.Count(entry => entry.Name == name) > 1 ? $"{E(name)} <code>{E(target)}</code>" : E(name);
    }

    // selectorList (:174-185): a selector list split on its top-level commas.
    static List<string> SelectorList(string selector)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        var quote = '\0';
        for (var i = 0; i < selector.Length; i++)
        {
            var c = selector[i];
            if (quote != '\0') { if (c == quote && (i == 0 || selector[i - 1] != '\\')) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
            else if (c is '(' or '[') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == ',' && depth == 0) { parts.Add(selector[start..i]); start = i + 1; }
        }
        parts.Add(selector[start..]);
        return parts;
    }

    [GeneratedRegex(@"<style(?![A-Za-z0-9_])[^>]*>[\s\S]*?</style>")] private static partial Regex StyleElement();
    // nativeStyles (:186)
    static string NativeStyles(string html) => string.Join("\n", StyleElement().Matches(html).Select(match => match.Value));

    [GeneratedRegex($"</?style(?=[/>]|{Ws})[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex StyleTag();
    [GeneratedRegex($"<(?=/style(?:[/>]|{Ws}))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex StyleEnd();
    [GeneratedRegex(@"/\*[\s\S]*?\*/")] private static partial Regex CssComment();
    [GeneratedRegex(@"(?<![A-Za-z0-9_])class=""([^""]*)""")] private static partial Regex ClassAttribute();
    [GeneratedRegex(@":not\([^)]*\)")] private static partial Regex NotPseudo();
    [GeneratedRegex(@"\.([A-Za-z_][A-Za-z0-9_-]*)")] private static partial Regex ClassSelector();
    [GeneratedRegex($@"(?:^|[\t\n\v\f\r \u00A0\u1680\u2000-\u200A\u2028\u2029\u202F\u205F\u3000\uFEFF>+~])body(?![A-Za-z0-9_])")] private static partial Regex BodySelector();
    [GeneratedRegex(@"#([A-Za-z][A-Za-z0-9_-]*)")] private static partial Regex IdSelector();
    [GeneratedRegex(@"^:root|^html(?![A-Za-z0-9_])")] private static partial Regex RootSelector();
    [GeneratedRegex(@"^(?::root)?\[data-theme=[""']?dark[""']?\]\z")] private static partial Regex DarkTheme();
    [GeneratedRegex(@"^(?::root)?\[data-theme=[""']?light[""']?\]\z")] private static partial Regex LightTheme();

    // scopeNativeCss (:192-223): native CSS scoped to its static preview. Font faces, body rules and rules that name a class
    // absent from the SVG are dropped; the native theme variables become system-theme and print aliases.
    internal static string ScopeNativeCss(string styles, string scope, string prefix, string svg = "")
    {
        var css = StyleTag().Replace(CssComment().Replace(styles, ""), "");
        var present = svg.Length > 0 ? ClassAttribute().Matches(svg).SelectMany(match => Js.SplitOnSpaces(match.Groups[1].Value)).ToHashSet(StringComparer.Ordinal) : [];
        bool Applies(string value) => svg.Length == 0 || ClassSelector().Matches(NotPseudo().Replace(value, "")).All(match => present.Contains(match.Groups[1].Value));
        var defaults = new List<string>();
        var systemDark = new List<string>();
        var systemLight = new List<string>();
        string Rules(string input, bool collectThemes)
        {
            var result = new StringBuilder();
            var cursor = 0;
            while (cursor < input.Length)
            {
                var opening = input.IndexOf('{', cursor);
                if (opening < 0) break;
                var selector = Js.Trim(input[cursor..opening]);
                int depth = 1, end = opening + 1;
                var quote = '\0';
                for (; end < input.Length && depth > 0; end++)
                {
                    var c = input[end];
                    if (quote != '\0') { if (c == quote && input[end - 1] != '\\') quote = '\0'; }
                    else if (c is '"' or '\'') quote = c;
                    else if (c == '{') depth++;
                    else if (c == '}') depth--;
                }
                var body = UrlRef().Replace(end - 1 > opening ? input[(opening + 1)..(end - 1)] : "", m => $"url(#{prefix}{m.Groups[1].Value})");
                cursor = end;
                if (selector.StartsWith("@media", StringComparison.Ordinal) || selector.StartsWith("@supports", StringComparison.Ordinal) || selector.StartsWith("@layer", StringComparison.Ordinal))
                {
                    result.Append($"{selector}{{{Rules(body, false)}}}");
                    continue;
                }
                if (selector.StartsWith('@')) continue;
                var selectors = SelectorList(selector).Where(value => !BodySelector().IsMatch(value) && Applies(value)).Select(value =>
                {
                    var next = IdSelector().Replace(Js.Trim(value), m => "#" + prefix + m.Groups[1].Value);
                    next = RootSelector().Replace(next, scope, 1);
                    if (next.StartsWith("[data-theme=", StringComparison.Ordinal) || next.StartsWith("[data-preset=", StringComparison.Ordinal)) next = scope + next;
                    return next.StartsWith(scope, StringComparison.Ordinal) ? next : $"{scope} {next}";
                }).ToList();
                var rootSelectors = SelectorList(selector).Select(Js.Trim).ToList();
                if (collectThemes && rootSelectors.Contains(":root")) defaults.Add(body);
                if (collectThemes && rootSelectors.Any(DarkTheme().IsMatch)) systemDark.Add(body);
                if (collectThemes && rootSelectors.Any(LightTheme().IsMatch)) systemLight.Add(body);
                if (selectors.Count > 0) result.Append($"{string.Join(",", selectors)}{{{body}}}");
            }
            return result.ToString();
        }
        var scoped = Rules(css, true);
        var light = systemLight.Count > 0 ? systemLight : defaults;
        // Removing tags can join what is around them into a new end tag: only that `<` is escaped, when the text is finished.
        return StyleEnd().Replace(scoped + (systemLight.Count > 0 ? $"{scope}:not([data-theme]){{{string.Join(";", systemLight)}}}" : "")
            + (systemDark.Count > 0 ? $"@media(prefers-color-scheme:dark){{{scope}:not([data-theme]){{{string.Join(";", systemDark)}}}}}" : "")
            + (light.Count > 0 ? $"@media print{{{scope},{scope}[data-theme],{scope}:not([data-theme]){{{string.Join(";", light)}}}}}" : ""), "\\3c ");
    }
}
