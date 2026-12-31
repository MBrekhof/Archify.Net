using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// svg-semantics.mjs at v3.5.0 (cli.mjs:360-429 before the split).
public static class SvgAttrs
{
    // A same-directory HTML target: name.html with an optional ?query / #fragment. Protocols, `//`, path segments and `..`
    // are refused so a link cannot leave the artifact directory.
    static readonly Regex SiblingHtmlHref = new(@"^[A-Za-z0-9][A-Za-z0-9._-]*\.html(?:\?[A-Za-z0-9._~/=&%+!?$-]*)?(?:#[A-Za-z0-9._~/=&%+!?$-]*)?\z", RegexOptions.CultureInvariant);
    static readonly Regex HtmlSuffix = new(@"\.html(?:[?#][^\n\r\u2028\u2029]*)?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static bool IsSiblingHtmlHref(JsonNode? value)
    {
        if (value is not JsonValue v || !v.TryGetValue<string>(out var text)) return false;
        var href = Js.Trim(text);
        return href.Length is > 0 and <= 512 && SiblingHtmlHref.IsMatch(href);
    }

    // `value != null ? String(value).trim() : ''`.
    // ponytail: an object or array prints as JSON, not as String() would; the schema makes these values strings.
    static string Trimmed(JsonNode? value) => value is null ? "" : Js.Trim(Js.PrimitiveString(value));

    // The node's drilldowns for both `data-node-drilldowns` and the Passport: same-directory .html targets only, in authored
    // order (the first is the Ctrl/double-click default).
    public static JsonArray NormalizeDrilldowns(JsonNode? raw)
    {
        var result = new JsonArray();
        if (raw is not JsonArray entries) return result;
        foreach (var item in entries)
        {
            if (item is not JsonObject entry) continue;
            var (href, label) = (Trimmed(entry["href"]), Trimmed(entry["label"]));
            if (href.Length == 0 || label.Length == 0 || !IsSiblingHtmlHref(href)) continue;
            var target = new JsonObject { ["href"] = href, ["label"] = label };
            if (Trimmed(entry["diagram_type"]) is { Length: > 0 } diagramType) target["diagram_type"] = diagramType;
            result.Add(target);
        }
        return result;
    }

    // `drilldowns` wins; otherwise the node's `href` becomes one entry labelled with the node name. With both authored the
    // href is ignored.
    public static JsonArray ResolveNodeDrilldowns(JsonNode? drilldowns, JsonNode? hrefNode, JsonNode? labelNode)
    {
        var fromArray = NormalizeDrilldowns(drilldowns);
        if (fromArray.Count > 0) return fromArray;
        var href = Trimmed(hrefNode);
        if (!IsSiblingHtmlHref(href)) return [];
        var label = Trimmed(labelNode) is { Length: > 0 } authored ? authored : HtmlSuffix.Replace(href, "", 1);
        return [new JsonObject { ["href"] = href, ["label"] = label }];
    }

    // One target: a native SVG <a> around the node, so a click still navigates in an export or without Viewer JS.
    public static string WrapSingleChildAnchor(string markup, JsonArray? targets)
    {
        if (targets is not { Count: 1 }) return markup;
        var target = targets[0]!.AsObject();
        return $"<a class=\"archify-drilldown-link\" data-archify-drilldown=\"1\" href=\"{Js.EscapeHtml(target.Str("href"))}\" aria-label=\"{Js.EscapeHtml(target.Str("label"))}\">\n        {markup}\n        </a>";
    }

    // The "can drill down" corner mark, inside the box at the bottom right. Drawn into the SVG so a canonical export keeps it.
    public static string RenderDrilldownMark(double x, double y, double width, double height)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height)) return "";
        return $"<g class=\"archify-drilldown-mark\" data-detail=\"fine\" transform=\"translate({Js.Num(x + width - 11)} {Js.Num(y + height - 11)})\" aria-hidden=\"true\">\n"
            + "          <circle r=\"6\" class=\"archify-drilldown-mark-disc\"/>\n"
            + "          <path d=\"M-1.8 -1.6 L2.4 0 L-1.8 1.6\" fill=\"none\" class=\"archify-drilldown-mark-arrow\"/>\n"
            + "        </g>";
    }

    // Accessible name for the generated diagram SVG.
    public static string SvgRootAttrs(RenderContext ctx)
    {
        var meta = ctx.Meta;
        // Motion is a Viewer capability for every diagram; Live/Still controls playback.
        const string animation = " data-animation=\"trace\"";
        var preset = $" data-preset=\"{Js.EscapeHtml(Truthy(meta.Str("visual_preset")) ?? "classic")}\"";
        var engineeringProfile = Truthy(meta.Str("engineering_profile")) is { } profile ? $" data-engineering-profile=\"{Js.EscapeHtml(profile)}\"" : "";
        // The way back from a child diagram; checked again here so a caller that skipped the schema cannot write `../` or a protocol.
        var parentHrefRaw = Trimmed(meta?["parentHref"]);
        var parentHref = IsSiblingHtmlHref(parentHrefRaw) ? $" data-parent-href=\"{Js.EscapeHtml(parentHrefRaw)}\"" : "";
        // `explicitQualityProfile || process.env.ARCHIFY_QUALITY_PROFILE || meta.quality_profile`: RenderOptions.Quality
        // replaces both the explicit argument and the environment variable.
        var requestedProfile = ctx.Options.Quality?.Name() ?? Truthy(meta.Str("quality_profile"));
        var qualityProfile = requestedProfile == "showcase" ? "showcase" : "standard";
        var advisory = requestedProfile is not null ? "" : " data-quality-gates=\"advisory\"";
        return $"role=\"img\" lang=\"{Js.EscapeHtml(ctx.Locale.ResolveLocale(meta.Str("locale")))}\" aria-labelledby=\"archify-diagram-title archify-diagram-description\"{animation}{preset}{engineeringProfile}{parentHref} data-quality-profile=\"{Js.EscapeHtml(qualityProfile)}\"{advisory}";
    }

    // Keep the accessible name inside the SVG so it survives standalone SVG
    // export and embedding. The fixed IDs are deterministic because an Archify
    // artifact intentionally contains one primary diagram SVG.
    public static string SvgAccessibleText(RenderContext ctx, string kind)
    {
        var meta = ctx.Meta;
        var description = Truthy(meta.Str("subtitle")) ?? ctx.Locale.Translate(meta.Str("locale"), $"diagram.description.{kind}");
        return $"        <title id=\"archify-diagram-title\">{Js.EscapeHtml(meta.Str("title"))}</title>\n        <desc id=\"archify-diagram-description\">{Js.EscapeHtml(description)}</desc>";
    }

    public static string AnimateAttr(JsonObject meta, string kind, double? step)
    {
        // Ambient trace must finish inside the fixed six-second WebM capture. The
        // cap affects visual delay only; authored order and semantic identity stay
        // untouched in the JSON, DOM, and relationship contracts.
        var safeStep = step is { } s && double.IsFinite(s) && s >= 0 ? Math.Min(12, Math.Floor(s)) : 0;
        return $" data-animate=\"{kind}\" style=\"--step:{Js.Num(safeStep)}\"";
    }

    static readonly (string Attr, string Key)[] OptionalNodeAttrs =
    [
        ("data-node-kind", "kind"),
        ("data-node-sublabel", "sublabel"),
        ("data-node-tag", "tag"),
        ("data-node-context", "context"),
        ("data-node-brand", "brand"),
        ("data-node-brand-id", "brandId"),
        ("data-node-brand-status", "brandStatus"),
        ("data-node-brand-source", "brandSource"),
    ];

    // Stable semantic hooks for the standalone HTML explorer. IDs already pass
    // the schema's conservative identifier pattern; escape again at the markup
    // boundary so these helpers remain safe if that contract expands later.
    // ponytail: metadata values are read as strings: every renderer's passport holds strings or omits the key.
    public static string FocusNodeAttrs(string id, string label, JsonObject? metadata, string? locale, RenderContext ctx)
    {
        var optional = string.Concat(OptionalNodeAttrs
            .Select(a => (a.Attr, Value: Present(metadata.Str(a.Key))))
            .Where(p => p.Value is not null)
            .Select(p => $" {p.Attr}=\"{Js.EscapeHtml(p.Value)}\""));
        // Written for one target as well (which is also wrapped in an <a>), so Alt-click and the Passport read the same contract.
        var drilldowns = ResolveNodeDrilldowns(metadata?["drilldowns"], metadata?["href"], label);
        var drilldownAttr = drilldowns.Count > 0 ? $" data-node-drilldowns=\"{Js.EscapeHtml(Js.Stringify(drilldowns))}\"" : "";
        var detail = string.Join(", ", new[] { metadata.Str("sublabel"), metadata.Str("context"), metadata.Str("brand") }.Where(v => Present(v) is not null));
        var aria = detail.Length > 0
            ? ctx.Locale.Translate(locale, "node.focus.detail", new Dictionary<string, string> { ["label"] = label, ["detail"] = detail })
            : ctx.Locale.Translate(locale, "node.focus", new Dictionary<string, string> { ["label"] = label });
        return $"id=\"node-{Js.EscapeHtml(id)}\" data-node-id=\"{Js.EscapeHtml(id)}\" data-node-label=\"{Js.EscapeHtml(label)}\" tabindex=\"0\" role=\"button\" aria-label=\"{Js.EscapeHtml(aria)}\" aria-pressed=\"false\"{optional}{drilldownAttr}";
    }

    // Native SVG titles preserve a compact details-on-demand fallback when the
    // canonical SVG is embedded inline outside the full Archify viewer.
    public static string FocusNodeTitle(string label, JsonObject? metadata)
    {
        var parts = new[] { label, metadata.Str("sublabel"), metadata.Str("context"), metadata.Str("tag"), metadata.Str("brand") }
            .Where(v => Present(v) is not null);
        return $"<title>{Js.EscapeHtml(string.Join(" · ", parts))}</title>";
    }

    // Number(value.toFixed(2))
    static double Fixed2(double value) => double.Parse(Js.ToFixed(value, 2), System.Globalization.CultureInfo.InvariantCulture);

    // Keep one full-size mask for layout and export. Read hides the bottom row
    // and centers the remaining plate on the same text anchor.
    public static string ReadLabelClipAttr(double width, double height, double readWidth, double readHeight, Pt? offset = null)
    {
        // Move the complete label with the same read/focus switch as its pill.
        var shift = offset is { } o && (o.X != 0 || o.Y != 0)
            ? $";translate:calc({Js.Num(o.X)}px * var(--archify-read-pill, 0)) calc({Js.Num(o.Y)}px * var(--archify-read-pill, 0))" : "";
        return $" style=\"--archify-read-clip:inset(0px {Js.Num(Fixed2((width - readWidth) / 2))}px {Js.Num(height - readHeight)}px round {Js.Num(readHeight / 2)}px) fill-box{shift}\"";
    }

    // A connector pill redraws at the read size instead of being clipped, so its
    // outline stays a complete pill. The clip above remains the fallback.
    public static string ReadLabelPillAttr(Rect rect, double readWidth, double readHeight) =>
        $" data-read-pill=\"\" style=\"--archify-pill-x:{Js.Num(rect.X)}px;--archify-pill-y:{Js.Num(rect.Y)}px;--archify-pill-w:{Js.Num(rect.Width)}px;--archify-pill-h:{Js.Num(rect.Height)}px"
        + $";--archify-read-dx:{Js.Num(Fixed2((rect.Width - readWidth) / 2))}px;--archify-read-dh:{Js.Num(Fixed2(rect.Height - readHeight))}px\"";

    public static string FocusEdgeAttrs(string from, string to, string? label, string key, string? id)
    {
        var named = !string.IsNullOrEmpty(label) ? $" data-edge-label=\"{Js.EscapeHtml(label)}\"" : "";
        var keyed = $" data-edge-key=\"{Js.EscapeHtml(key)}\"";
        var identified = Present(id) is not null ? $" data-edge-id=\"{Js.EscapeHtml(id)}\"" : "";
        return $"data-edge-from=\"{Js.EscapeHtml(from)}\" data-edge-to=\"{Js.EscapeHtml(to)}\"{named}{keyed}{identified}";
    }

    // JS `value || fallback` on a string: the empty string falls through.
    static string? Truthy(string? value) => string.IsNullOrEmpty(value) ? null : value;
    // value !== undefined && value !== null && String(value).trim() !== ''
    static string? Present(string? value) => value is not null && Js.Trim(value).Length > 0 ? value : null;
}
