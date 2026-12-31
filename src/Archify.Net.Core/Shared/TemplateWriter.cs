using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// meta.return after normalizeReturnLink: a null Label means the locale's viewer.common.close.
public sealed record ReturnLink(string Href, string? Label);

// utils.mjs:190-296 applyTemplate.
public static class TemplateWriter
{
    const RegexOptions Ecma = RegexOptions.ECMAScript | RegexOptions.CultureInvariant;
    static readonly Regex SvgSlotRe = new("      <!-- ARCHIFY:SVG_SLOT_START -->[\\s\\S]*?      <!-- ARCHIFY:SVG_SLOT_END -->", Ecma);
    static readonly Regex CardsSlotRe = new("    <!-- ARCHIFY:CARDS_SLOT_START -->[\\s\\S]*?    <!-- ARCHIFY:CARDS_SLOT_END -->", Ecma);
    // The `m` flag: ^ anchors at any line start. ponytail: .NET's Multiline ^ follows \n only, JS's also \r, U+2028 and
    // U+2029; the bundled template is LF-only, so only a custom template with bare-CR line ends could tell them apart.
    static readonly Regex SubtitleSlotRe = new("^([ \\t]*)<p class=\"subtitle\">\\[Subtitle description\\]</p>[ \\t]*(\\r?\\n)?", Ecma | RegexOptions.Multiline);
    // The `gm` flags (utils.mjs:132-133 at v3.3.5); the same ^ caveat as SubtitleSlotRe below.
    static readonly Regex FeedbackSectionRe = new("^ *<!-- ARCHIFY:FEEDBACK_START -->\\r?\\n([\\s\\S]*?)^ *<!-- ARCHIFY:FEEDBACK_END -->\\r?\\n", Ecma | RegexOptions.Multiline);
    static readonly Regex DiagnosisSectionRe = new("^ *<!-- ARCHIFY:DIAGNOSIS_START -->\\r?\\n([\\s\\S]*?)^ *<!-- ARCHIFY:DIAGNOSIS_END -->\\r?\\n", Ecma | RegexOptions.Multiline);
    const string ReturnSectionStart = "<!-- ARCHIFY:RETURN_START -->", ReturnHref = "[RETURN HREF]", ReturnLabel = "[RETURN LABEL]";
    static readonly Regex ReturnSectionRe = new("^ *<!-- ARCHIFY:RETURN_START -->\\r?\\n([\\s\\S]*?)^ *<!-- ARCHIFY:RETURN_END -->\\r?\\n", Ecma | RegexOptions.Multiline);
    const string SourceEvidencePlaceholder = "    <!-- ARCHIFY:SOURCE_EVIDENCE_DATA -->";
    const string I18nPlaceholder = "    <!-- ARCHIFY:I18N_DATA -->";
    const string ExplanationsPlaceholder = "    <!-- ARCHIFY:EXPLANATIONS_DATA -->";
    const string PayloadsPlaceholder = "    <!-- ARCHIFY:PAYLOADS_DATA -->";

    /// <summary>What an absent <c>meta.feedback_links</c> means. Upstream: on. The port: off, so no page carries upstream's
    /// feedback addresses unless its input asks for them (docs/deviations.md). Not a const: the parity tests turn it on to
    /// compare with Node's unmodified goldens.</summary>
    internal static bool FeedbackLinksWhenAbsent = false;

    // cli.mjs:246 `meta.feedback_links !== false`, with the port's default for an absent key.
    internal static bool FeedbackLinks(JsonNode? value) =>
        value is null ? FeedbackLinksWhenAbsent : !(value is JsonValue v && v.TryGetValue<bool>(out var on) && !on);

    static string SerializeScriptJson(JsonNode? value) =>
        Js.Stringify(value).Replace("<", "\\u003c").Replace(">", "\\u003e").Replace("&", "\\u0026");

    static readonly string[] TemplatePlaceholders =
    [
        "<html lang=\"en\" data-theme=\"dark\" data-preset=\"[VISUAL PRESET]\">",
        "<title>[PROJECT NAME] Architecture Diagram</title>",
        "<h1>[PROJECT NAME] Architecture</h1>",
        I18nPlaceholder,
    ];

    public static string Apply(string template, string title, string? subtitle, string svg, string cards, string? locale,
        string visualPreset, JsonNode? sourceEvidence, LocaleCatalog catalog, bool diagramButton = false, bool feedbackLinks = true,
        JsonObject? explanations = null, JsonObject? payloads = null, ReturnLink? returnLink = null)
    {
        if (!SvgSlotRe.IsMatch(template)) throw new InvalidOperationException("applyTemplate: template missing ARCHIFY:SVG_SLOT sentinel");
        if (!CardsSlotRe.IsMatch(template)) throw new InvalidOperationException("applyTemplate: template missing ARCHIFY:CARDS_SLOT sentinel");
        if (!SubtitleSlotRe.IsMatch(template)) throw new InvalidOperationException("applyTemplate: template missing subtitle placeholder");
        foreach (var ph in TemplatePlaceholders)
            if (!template.Contains(ph, StringComparison.Ordinal)) throw new InvalidOperationException($"applyTemplate: template missing placeholder {Js.Quote(ph)}");
        // Keep existing custom templates compatible when evidence is not requested.
        // Silently dropping verified evidence would be misleading, so the new slot
        // becomes mandatory only for the opt-in evidence path.
        if (sourceEvidence is not null && !template.Contains(SourceEvidencePlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException($"applyTemplate: repository evidence requires placeholder {Js.Quote(SourceEvidencePlaceholder)}");
        // Authored explanations are prose for the Semantic Passport only. They ride
        // in a JSON block outside the SVG so canonical exports never carry them, and
        // silently dropping authored prose would mislead, so the slot is mandatory
        // only when a document actually authors one.
        var hasExplanations = explanations is { Count: > 0 };
        if (hasExplanations && !template.Contains(ExplanationsPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException($"applyTemplate: node explanations require placeholder {Js.Quote(ExplanationsPlaceholder)}");
        // Message/flow payloads follow the same reader-only contract: one JSON block
        // outside the SVG, emitted only when a document authors at least one payload.
        var hasPayloads = payloads is { Count: > 0 };
        if (hasPayloads && !template.Contains(PayloadsPlaceholder, StringComparison.Ordinal))
            throw new InvalidOperationException($"applyTemplate: relationship payloads require placeholder {Js.Quote(PayloadsPlaceholder)}");
        // The close control is opt-in like the authored blocks above: a custom
        // template without a complete section must fail rather than drop it silently.
        if (returnLink is not null && ReturnSectionRe.Match(template).Value is var section
            && !(section.Contains(ReturnHref, StringComparison.Ordinal) && section.Contains(ReturnLabel, StringComparison.Ordinal)))
            throw new InvalidOperationException($"applyTemplate: meta.return requires a complete {Js.Quote(ReturnSectionStart)} section with {ReturnHref} and {ReturnLabel}");
        // Function replacers: a literal `$&`, `$'`, `$\`` or `$$` in titles, labels,
        // or rendered SVG must not be interpreted as a replacement pattern.
        var sourceEvidenceJson = SerializeScriptJson(sourceEvidence);
        var resolvedLocale = catalog.ResolveLocale(locale);
        var i18nJson = SerializeScriptJson(new JsonObject { ["locale"] = resolvedLocale, ["messages"] = catalog.ViewerCatalog(resolvedLocale) });
        var renderedSubtitle = subtitle is not null && Js.Trim(subtitle).Length > 0 ? $"<p class=\"subtitle\">{Js.EscapeHtml(subtitle)}</p>" : "";
        var i18nData = $"    <script id=\"archify-i18n-data\" type=\"application/json\">{i18nJson}</script>";
        var sections = DiagnosisSectionRe.Replace(template, m => diagramButton ? m.Groups[1].Value : "");
        sections = FeedbackSectionRe.Replace(sections, m => feedbackLinks ? m.Groups[1].Value : "");
        // Without an authored label, the default stays a catalog message for LocalizeTemplate.
        sections = ReturnSectionRe.Replace(sections, m => returnLink is null ? ""
            : returnLink.Label is not null ? m.Groups[1].Value : Js.ReplaceFirst(m.Groups[1].Value, ReturnLabel, _ => "{{i18n:viewer.common.close}}"));
        var html = catalog.LocalizeTemplate(sections, resolvedLocale);
        // Authored values enter after localization so their text is never read as a catalog token.
        if (returnLink is not null)
        {
            html = html.Replace(ReturnHref, Js.EscapeHtml(returnLink.Href), StringComparison.Ordinal);
            if (returnLink.Label is not null) html = Js.ReplaceFirst(html, ReturnLabel, _ => Js.EscapeHtml(returnLink.Label));
        }
        html = Js.ReplaceFirst(html, I18nPlaceholder, _ => i18nData);
        html = Js.ReplaceFirst(html, TemplatePlaceholders[0], _ => $"<html lang=\"{Js.EscapeHtml(resolvedLocale)}\" data-theme=\"dark\" data-preset=\"{Js.EscapeHtml(visualPreset)}\">");
        html = Js.ReplaceFirst(html, TemplatePlaceholders[1], _ => $"<title>{Js.EscapeHtml(catalog.Translate(resolvedLocale, "page.title", new Dictionary<string, string> { ["title"] = title }))}</title>");
        html = Js.ReplaceFirst(html, TemplatePlaceholders[2], _ => $"<h1>{Js.EscapeHtml(title)}</h1>");
        html = SubtitleSlotRe.Replace(html, m => renderedSubtitle.Length > 0 ? $"{m.Groups[1].Value}{renderedSubtitle}{m.Groups[2].Value}" : "", 1);
        html = SvgSlotRe.Replace(html, _ => svg, 1);
        html = CardsSlotRe.Replace(html, _ => cards, 1);
        html = Js.ReplaceFirst(html, SourceEvidencePlaceholder, _ => sourceEvidence is not null
            ? $"    <script id=\"archify-source-evidence-data\" type=\"application/json\">{sourceEvidenceJson}</script>"
            : "");
        html = Js.ReplaceFirst(html, ExplanationsPlaceholder, _ => hasExplanations
            ? $"    <script id=\"archify-explanations-data\" type=\"application/json\">{SerializeScriptJson(explanations)}</script>"
            : "");
        return Js.ReplaceFirst(html, PayloadsPlaceholder, _ => hasPayloads
            ? $"    <script id=\"archify-payloads-data\" type=\"application/json\">{SerializeScriptJson(payloads)}</script>"
            : "");
    }
}
