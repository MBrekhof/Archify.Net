using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Archify.Net;

// archify 3.5.0 explainer/check.mjs: the explainer page's artifact checker over a DOM view (ExplainerDomView). Each native
// child is checked in process by the native ArtifactChecker, as upstream's checkNativeChild = checkRenderOutputHtml.
// Not ported (PORT-030 decision 2, hostile or contrived pages): the selected-content cloning and its explainer/dom-budget, the
// compaction pre-pass, scanDomDiagramMarkup / serializeEffectiveSvg, CSP base-uri matching (a <meta> CSP never vetoes a
// <base href>), and the @supports prelude reader (a feature query's prelude is scanned as ordinary CSS).
internal static class ExplainerCheck
{
    static Regex Rx(string js, bool ignoreCase = false) => JsRegex.Rx(js, ignoreCase);

    static readonly Regex MarkerHint = Rx("data-archify-artifact|archify-explainer-prepared|&#|&(?:hyphen|dash);", true);
    static readonly Regex MarkerCandidate = Rx(@"<(html|script)(?=[ \t\n\f\r/>])", true);
    static readonly Regex ArtifactAttr = Rx("data-archify-artifact", true);
    static readonly Regex IdAttr = Rx(@"\bid\s*=", true);
    static readonly Regex NoscriptTag = Rx(@"<noscript(?=[\s/>])", true);
    static readonly Regex TemplateTag = Rx(@"<template(?=[ \t\n\f\r/>])", true);
    static readonly Regex ShadowRootMode = Rx("shadowrootmode", true);
    static readonly Regex UnsafeUrl = Rx("^(?:javascript|vbscript):", true);
    static readonly Regex DataUrl = Rx("^data:", true);
    static readonly Regex DataImageUrl = Rx(@"^data:image\/(?:png|jpeg|webp|gif|svg\+xml|x-icon|vnd\.microsoft\.icon)(?:;[a-z0-9.+-]+=[^,;]*)*(?:;base64)?,[\s\S]", true);
    static readonly Regex RemoteOrFileUrl = Rx(@"^(?:https?:|file:|[/\\]{2})", true);
    static readonly Regex UrlEdges = new(@"^[\x00-\x20]+|[\x00-\x20]+\z", RegexOptions.CultureInvariant);
    static readonly Regex UrlBreaks = new(@"[\t\n\r]", RegexOptions.CultureInvariant);
    static readonly Regex SrcsetToken = new(@"[^, \t\n\f\r][^ \t\n\f\r]*", RegexOptions.CultureInvariant);
    static readonly Regex HtmlSpaces = new(@"[ \t\n\f\r]+", RegexOptions.CultureInvariant);
    static readonly Regex JsSpaces = new(Js.WsClass + "+", RegexOptions.CultureInvariant);
    static readonly Regex Revision = new("^[0-9a-f]{40}\\z", RegexOptions.CultureInvariant);
    static readonly Regex UnsafePayload = new("[<>&\u2028\u2029]", RegexOptions.CultureInvariant);
    static readonly Regex UnsafeWord = new("[<>\"'&]", RegexOptions.CultureInvariant);
    static readonly HtmlParser FragmentParser = new();

    const string Prepared = "archify-explainer-prepared";
    const string ReaderWords = "explainer-reader-words";
    const int MaxNativeChildHtmlBytes = 16 * 1024 * 1024;

    // ---- markup ---------------------------------------------------------------------------------------------------------

    // hasExplainerMarker (check.mjs:64-91): a cheap pass over the <html> and <script> start tags before any full parse.
    static bool HasExplainerMarker(string html)
    {
        if (!MarkerHint.IsMatch(html)) return false;
        for (var match = MarkerCandidate.Match(html); match.Success; )
        {
            var start = match.Index;
            var name = match.Groups[1].Value.ToLowerInvariant();   // ASCII
            var afterName = start + 1 + name.Length;
            var gt = SvgTags.EndOfTag(html, afterName);
            if (gt == -1) return html.IndexOf('>', afterName) != -1;
            if (MarkerCandidate.IsMatch(html[afterName..gt])) return true;
            var token = html[start..(gt + 1)];
            match = MarkerCandidate.Match(html, gt + 1);
            if (name == "html")
            {
                if (!ArtifactAttr.IsMatch(token)) continue;
                var doc = FragmentParser.ParseDocument("<!doctype html>" + token);
                if (doc.DocumentElement.Attributes.Any(a => a.Name == "data-archify-artifact" && Js.ToLowerCase(a.Value) == "explainer")) return true;
            }
            else if (IdAttr.IsMatch(token))
            {
                var doc = FragmentParser.ParseDocument("<!doctype html>" + token + "</script>");
                if ((doc.Head?.ChildNodes.FirstOrDefault() as IElement)?.Attributes.Any(a => a.Name == "id" && a.Value == Prepared) == true) return true;
            }
        }
        return false;
    }

    /// <summary>findExplainerMarkup (check.mjs:95-101): the scripting view of an explainer page, or null for any other page.</summary>
    public static ExplainerDomView? FindExplainerMarkup(string html)
    {
        if (!HasExplainerMarker(html)) return null;
        var view = ExplainerDomView.Parse(html);
        return view.RootAttrs.TryGetValue("data-archify-artifact", out var family) && Js.ToLowerCase(family) == "explainer"
            || view.Scripts.Any(s => s.Attrs.GetValueOrDefault("id") == Prepared) ? view : null;
    }

    /// <summary>isExplainerHtml (check.mjs:103).</summary>
    public static bool IsExplainerHtml(string html) => FindExplainerMarkup(html) is not null;

    /// <summary>scanHtml (check.mjs:107): the view's emitted elements and scripts. Upstream walks tags with svg-tags.mjs's tree
    /// simulator; the DOM view gives the same elements, lines and offsets on every page the seeds hold.</summary>
    public static (List<ScannedElement> Elements, List<ScannedScript> Scripts) Scan(string html, bool scriptingEnabled = true)
    {
        var view = ExplainerDomView.Parse(html, scriptingEnabled);
        return (view.Elements, view.Scripts);
    }

    // ---- URLs -----------------------------------------------------------------------------------------------------------

    // srcsetUrls (check.mjs:44-62): each candidate's URL; trailing commas separate, a descriptor's parenthesised commas do not.
    static IEnumerable<string> SrcsetUrls(string? value)
    {
        value ??= "";
        var at = 0;
        Match match;
        while ((match = SrcsetToken.Match(value, at)).Success)
        {
            var url = match.Value;
            var end = url.Length;
            while (end > 0 && url[end - 1] == ',') end--;
            yield return url[..end];
            at = match.Index + match.Length;
            if (end < url.Length) continue;
            var inParens = false;
            while (at < value.Length)
            {
                var ch = value[at++];
                if (ch == ',' && !inParens) break;
                if (ch == '(') inParens = true;
                if (ch == ')') inParens = false;
            }
        }
    }

    static string CleanResourceUrl(string value) => UrlBreaks.Replace(UrlEdges.Replace(value, ""), "");   // :1790
    static string DecodeUriComponentSafe(string value) => Js.DecodeUriComponent(value) ?? value;

    // new URL(input, base).href. ponytail: System.Uri stands in for the WHATWG parser; they agree on the fragment, relative-path
    // and file: URLs a page holds, not on every hostile spelling.
    static string? ResolveUrl(string input, string baseUrl)
    {
        try { return Uri.TryCreate(new Uri(baseUrl), input, out var url) ? url.AbsoluteUri : null; }
        catch (Exception e) when (e is UriFormatException or InvalidOperationException) { return null; }
    }

    sealed record DocUrls(string DocUrlNoHash, string BaseUrl, bool HasExplicitDoc, bool HasExplicitBase);

    static bool IsSyntheticFilePlaceholder(string? file)
    {
        if (file is null) return true;
        var trimmed = Js.Trim(file);
        return trimmed.Length == 0 || (trimmed.StartsWith('<') && trimmed.EndsWith('>'));
    }

    // resolveViewDocUrls (check.mjs:1731-1788) without the CSP base-uri veto (decision 2).
    static DocUrls ResolveViewDocUrls(ExplainerDomView view, string file, string outputHint)
    {
        var docUrl = "https://archify.local/dir/explainer.html";
        var hasExplicitDoc = false;
        if (!IsSyntheticFilePlaceholder(file))
        {
            try { docUrl = new Uri(Path.GetFullPath(file)).AbsoluteUri; hasExplicitDoc = true; }   // pathToFileURL(path.resolve(file))
            catch (Exception e) when (e is UriFormatException or ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        else if (Js.Trim(outputHint).Length > 0)
        {
            // outputUrl.pathname += hint: a filename, so '%' (and '#', '?') never starts an escape, a query or a fragment.
            var escaped = outputHint.Replace('\\', '/').Replace("%", "%25").Replace("#", "%23").Replace("?", "%3F");
            if (Uri.TryCreate("https://archify.local/dir/" + escaped, UriKind.Absolute, out var url)) { docUrl = url.AbsoluteUri; hasExplicitDoc = true; }
        }
        var docUrlNoHash = docUrl.Split('#')[0];
        string? firstBaseHref = null;
        var walk = new Stack<DomNode>(Enumerable.Reverse(view.TopNodes));
        while (walk.Count > 0)
        {
            var cur = walk.Pop();
            if (cur.Element is { Ns: "html", Tag: "base" } && cur.Element.Attrs.TryGetValue("href", out var href)) { firstBaseHref = href; break; }
            for (var i = cur.Children.Count - 1; i >= 0; i--) walk.Push(cur.Children[i]);
        }
        var baseUrl = docUrlNoHash;
        var hasExplicitBase = false;
        if (firstBaseHref is not null && ResolveUrl(CleanResourceUrl(firstBaseHref), docUrlNoHash) is { } candidate
            && !candidate.StartsWith("data:", StringComparison.Ordinal) && !candidate.StartsWith("javascript:", StringComparison.Ordinal))
        {
            baseUrl = candidate;
            hasExplicitBase = true;
        }
        return new(docUrlNoHash, baseUrl, hasExplicitDoc, hasExplicitBase);
    }

    // extractSameDocSvgFragment (check.mjs:1794-1808): the fragment of a reference to this very document, else null.
    static string? SameDocFragment(string cleaned, DocUrls doc)
    {
        if (cleaned.StartsWith('#') && !doc.HasExplicitBase) return cleaned[1..];
        if (!cleaned.Contains('#')) return null;
        if (RemoteOrFileUrl.IsMatch(cleaned) || (!doc.HasExplicitDoc && !cleaned.StartsWith('#'))) return null;
        var resolved = ResolveUrl(cleaned, doc.BaseUrl);
        var hash = resolved?.IndexOf('#') ?? -1;
        return hash >= 0 && resolved![..hash] == doc.DocUrlNoHash ? resolved[(hash + 1)..] : null;
    }

    // ---- CSS (check.mjs:1175-1444) --------------------------------------------------------------------------------------

    const RegexOptions Css = RegexOptions.CultureInvariant;
    static readonly Regex CssNameToken = new(@"\G(?:[A-Za-z0-9_\u0080-￿-]|\\(?:[A-Fa-f0-9]{1,6}[ \t\n]?|[^\nA-Fa-f0-9]))+", Css);
    static readonly Regex CssEscapeToken = new(@"\G\\(?:([A-Fa-f0-9]{1,6})[ \t\n]?|([^\n])|\n|\z)", Css);
    static readonly Regex CssEscapes = new(@"\\(?:([A-Fa-f0-9]{1,6})[ \t\n]?|([^\n])|\n|\z)", Css);
    static readonly Regex CssUrlChunk = new(@"\G[^ \t\n""'()\\\x00-\x1f\x7f]+", Css);
    static readonly Regex CssDoubleQuotedChunk = new(@"\G[^""\\\n]+", Css);
    static readonly Regex CssSingleQuotedChunk = new(@"\G[^'\\\n]+", Css);
    static readonly Regex CssWhitespace = new(@"\G[ \t\n]+", Css);
    static readonly Regex CssNewlines = new(@"\r\n?|\f", Css);
    static readonly Regex CssEdges = new(@"^[ \t\n\f\r]+|[ \t\n\f\r]+\z", Css);
    static readonly Regex DataHref = Rx("^data:([^,#]*),([^#]*)", true);
    static readonly Regex Base64MediaType = Rx("; *base64 *$", true);
    static readonly Regex Charset = Rx(@";\s*charset\s*=\s*(?:""([^""]+)""|([^;\s]+))", true);
    static readonly Regex PercentByte = new("%([0-9A-Fa-f]{2})", Css);

    static string TrimCssWs(string value) => CssEdges.Replace(value, "");
    static char At(string s, int i) => i >= 0 && i < s.Length ? s[i] : '\0';   // `undefined`: the CSS never holds a NUL (folded to U+FFFD)
    static Match? CssTokenAt(Regex pattern, string css, int start) => start > css.Length ? null : pattern.Match(css, start) is { Success: true } m ? m : null;

    static string DecodeCssEscapes(string value) => CssEscapes.Replace(value, m =>
    {
        if (!m.Groups[1].Success) return m.Groups[2].Success ? m.Groups[2].Value : "";
        var codePoint = Convert.ToInt32(m.Groups[1].Value, 16);
        return codePoint == 0 || codePoint > 0x10ffff || codePoint is >= 0xd800 and <= 0xdfff ? "�" : char.ConvertFromUtf32(codePoint);
    });

    static int SkipCssWhitespace(string css, int start) => start + (CssTokenAt(CssWhitespace, css, start)?.Length ?? 0);

    static int SkipCssTrivia(string css, int start)
    {
        var pos = SkipCssWhitespace(css, start);
        while (string.CompareOrdinal(css, pos, "/*", 0, 2) == 0)
        {
            var end = css.IndexOf("*/", pos + 2, StringComparison.Ordinal);
            if (end == -1) return css.Length;
            pos = SkipCssWhitespace(css, end + 2);
        }
        return pos;
    }

    static (string Value, int End) ReadCssReference(string css, int start, char quote = '\0')
    {
        var chunk = quote == '"' ? CssDoubleQuotedChunk : quote != '\0' ? CssSingleQuotedChunk : CssUrlChunk;
        var pos = start;
        while (pos < css.Length)
        {
            if (CssTokenAt(chunk, css, pos) is { } match) { pos += match.Length; continue; }
            if (quote == '\0' && css[pos] == '\\' && At(css, pos + 1) == '\n') break;
            if (CssTokenAt(CssEscapeToken, css, pos) is not { } escape) break;
            pos += escape.Length;
        }
        return (css[start..pos], pos);
    }

    static int SkipBadCssUrl(string css, int start)
    {
        var pos = start;
        while (pos < css.Length)
        {
            if (css[pos] == ')') return pos + 1;
            pos += css[pos] == '\\' && CssTokenAt(CssEscapeToken, css, pos) is { } escape ? escape.Length : 1;
        }
        return pos;
    }

    static string Closer(char open) => open switch { '(' => ")", '[' => "]", _ => "}" };

    // cssResourceReferences (check.mjs:1299-1411): every url(), @import string and image-set() string of a style sheet.
    static IEnumerable<(string Url, bool IsImport)> CssResourceReferences(string text, bool inline = false)
    {
        var css = CssNewlines.Replace(text, "\n").Replace('\0', '�');
        var components = new List<string>();
        var atRuleStart = !inline;
        var declarationBlockValue = false;
        var ruleDepth = 0;
        var pos = 0;
        var importPending = false;
        var namespacePending = false;
        while ((pos = SkipCssTrivia(css, pos)) < css.Length)
        {
            if (atRuleStart && ruleDepth == 0 && (string.CompareOrdinal(css, pos, "<!--", 0, 4) == 0 || string.CompareOrdinal(css, pos, "-->", 0, 3) == 0))
            {
                pos += css[pos] == '<' ? 4 : 3;
                continue;
            }
            var ch = css[pos];
            var wasRuleStart = atRuleStart;
            atRuleStart = false;
            if (ch is '"' or '\'')
            {
                var (value, end) = ReadCssReference(css, pos + 1, ch);
                if (!namespacePending && (importPending || (components.Count > 0 && components[^1] == "image-set")) && (At(css, end) == ch || end == css.Length))
                    yield return (DecodeCssEscapes(value), importPending);
                importPending = false;
                namespacePending = false;
                pos = end + (At(css, end) == ch ? 1 : 0);
                continue;
            }
            if (ch is '(' or '[' || (ch == '{' && (components.Count > 0 || declarationBlockValue)))
            {
                components.Add(Closer(ch));
                importPending = false;
                namespacePending = false;
                pos += 1;
                continue;
            }
            if (ch is ')' or ']' || (ch == '}' && components.Count > 0))
            {
                var top = components.Count > 0 ? components[^1] : null;
                if (ch.ToString() == top || (ch == ')' && top == "image-set")) components.RemoveAt(components.Count - 1);
                importPending = false;
                namespacePending = false;
                pos += 1;
                continue;
            }
            var sigil = ch is '@' or '#' ? 1 : 0;
            if (CssTokenAt(CssNameToken, css, pos + sigil) is not { } nameMatch)
            {
                importPending = false;
                if (ch is ';' or '{' or '}')
                {
                    namespacePending = false;
                    if (components.Count == 0)
                    {
                        atRuleStart = !inline;
                        declarationBlockValue = false;
                        if (ch == '{') ruleDepth += 1;
                        if (ch == '}') ruleDepth = Math.Max(0, ruleDepth - 1);
                    }
                }
                pos += 1;
                continue;
            }
            pos += sigil + nameMatch.Length;
            var isImport = importPending;
            var isNamespace = namespacePending;
            var normalized = ExplainerDomView.AsciiLower(DecodeCssEscapes(nameMatch.Value));
            // ponytail: @supports takes the generic path (readCssSupportsBlock not ported, decision 2); a prelude url() then counts.
            if (wasRuleStart && sigil == 0)
            {
                var colon = SkipCssTrivia(css, pos);
                declarationBlockValue = At(css, colon) == ':' && (normalized.StartsWith("--", StringComparison.Ordinal) || At(css, SkipCssTrivia(css, colon + 1)) == '{');
            }
            importPending = ch == '@' && normalized == "import";
            namespacePending = (ch == '@' && normalized == "namespace") || (isNamespace && sigil == 0 && At(css, pos) != '(');
            if (sigil == 0 && normalized != "url" && At(css, pos) == '(')
            {
                components.Add(normalized is "image-set" or "-webkit-image-set" ? "image-set" : ")");
                namespacePending = false;
                pos += 1;
                continue;
            }
            if (sigil != 0 || normalized != "url" || At(css, pos) != '(') continue;
            importPending = false;
            namespacePending = false;
            var start = SkipCssWhitespace(css, pos + 1);
            if (At(css, start) is '"' or '\'')
            {
                var quote = css[start];
                var (value, end) = ReadCssReference(css, start + 1, quote);
                pos = SkipCssTrivia(css, end + (At(css, end) == quote ? 1 : 0));
                if (At(css, pos) == ')') pos += 1;
                else components.Add(")");
                if (!isNamespace && (At(css, end) == quote || end == css.Length)) yield return (DecodeCssEscapes(value), isImport);
                continue;
            }
            var (raw, rawEnd) = ReadCssReference(css, start);
            var url = DecodeCssEscapes(raw);
            pos = SkipCssWhitespace(css, rawEnd);
            if (At(css, pos) != ')' && pos != css.Length)
            {
                pos = SkipBadCssUrl(css, pos);
                if (isNamespace || !UnsafeUrl.IsMatch(url)) continue;
            }
            else if (At(css, pos) == ')') pos += 1;
            if (!isNamespace) yield return (url, isImport);
        }
    }

    // decodeDataTextCssHref (check.mjs:1175-1192): a data:text/css URL's style sheet, or null.
    static string? DecodeDataTextCssHref(string href)
    {
        var data = DataHref.Match(href);
        if (!data.Success || ExplainerDomView.AsciiLower(TrimCssWs(data.Groups[1].Value.Split(';', 2)[0])) != "text/css") return null;
        var mediaType = data.Groups[1].Value;
        // Buffer.from(payload).toString('latin1'), then each %XX as that byte.
        var binary = PercentByte.Replace(Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(data.Groups[2].Value)), m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());
        byte[] bytes;
        if (Base64MediaType.IsMatch(mediaType))
        {
            var clean = new string([.. binary.Where(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '-' or '_')]).Replace('-', '+').Replace('_', '/');
            try { bytes = Convert.FromBase64String(clean.PadRight(clean.Length + (4 - clean.Length % 4) % 4, '=')); }   // Node's lenient base64
            catch (FormatException) { bytes = []; }
        }
        else bytes = Encoding.Latin1.GetBytes(binary);
        if (bytes is [0xff, 0xfe, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xfe, 0xff, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xef, 0xbb, 0xbf, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var charset = Charset.Match(mediaType);
        var label = charset.Groups[1].Success ? charset.Groups[1].Value : charset.Groups[2].Success ? charset.Groups[2].Value : null;
        try { return (label is null ? Encoding.UTF8 : Encoding.GetEncoding(Js.Trim(label))).GetString(bytes); }   // ponytail: .NET's labels, not the WHATWG table
        catch (ArgumentException) { return null; }
    }

    static bool HasRelToken(string? rel, string expectedLower) =>
        !string.IsNullOrEmpty(rel) && HtmlSpaces.Split(rel).Any(token => token.Length > 0 && ExplainerDomView.AsciiLower(token) == expectedLower);

    // hasExternalCssResource (check.mjs:1413-1444).
    static bool HasExternalCssResource(ScannedElement element, DocUrls doc)
    {
        var styles = new Stack<IEnumerable<(string Url, bool IsImport)>>();
        if (!string.IsNullOrEmpty(element.StyleText)) styles.Push(CssResourceReferences(element.StyleText));
        if (element.Attrs.GetValueOrDefault("style") is { Length: > 0 } inline) styles.Push(CssResourceReferences(inline, inline: true));
        if (element is { Ns: "html", Tag: "link" } && HasRelToken(element.Attrs.GetValueOrDefault("rel"), "stylesheet") && element.Attrs.TryGetValue("href", out var href))
        {
            if (DecodeDataTextCssHref(CleanResourceUrl(href)) is not { } css) return true;
            styles.Push(CssResourceReferences(css));
        }
        while (styles.Count > 0)
        {
            foreach (var (url, isImport) in styles.Pop())
            {
                var cleaned = CleanResourceUrl(url);
                if (cleaned.Length == 0) continue;
                if (DataUrl.IsMatch(cleaned))
                {
                    if (!isImport) continue;
                    if (DecodeDataTextCssHref(cleaned) is not { } css) return true;
                    styles.Push(CssResourceReferences(css));
                    continue;
                }
                if (!isImport && cleaned.StartsWith('#')) continue;   // fragment-only CSS references are local
                if (SameDocFragment(cleaned, doc) is not null) continue;
                return true;
            }
        }
        return false;
    }

    // ---- scripts and reader words -----------------------------------------------------------------------------------------

    static bool IsExternalScriptAttrs(string ns, Dictionary<string, string> attrs) => ns switch
    {
        "html" => attrs.ContainsKey("src"),
        "svg" => attrs.ContainsKey("href") || attrs.ContainsKey("xlink:href"),
        _ => false,
    };

    static readonly HashSet<string> JsMimeEssences =
    [
        "application/ecmascript", "application/javascript", "application/x-ecmascript", "application/x-javascript",
        "text/ecmascript", "text/javascript", "text/javascript1.0", "text/javascript1.1", "text/javascript1.2",
        "text/javascript1.3", "text/javascript1.4", "text/javascript1.5", "text/jscript", "text/livescript",
        "text/x-ecmascript", "text/x-javascript",
    ];

    // isExecutableInlineJsScript (check.mjs:1482-1497).
    static bool IsExecutableInlineJsScript(ScannedScript script)
    {
        if (script.Ns is not ("html" or "svg") || IsExternalScriptAttrs(script.Ns, script.Attrs)) return false;
        var type = script.Attrs.TryGetValue("type", out var t) ? (t == "" ? "text/javascript" : t)
            : script.Attrs.TryGetValue("language", out var language) && language != "" ? $"text/{language}" : "text/javascript";
        var lower = ExplainerDomView.AsciiLower(type);
        if (lower == "module") return true;
        if (script.Ns == "html" && script.Attrs.ContainsKey("nomodule")) return false;
        return JsMimeEssences.Contains(TrimCssWs(lower));
    }

    static readonly string[] RequiredReaderWordStrings =
    [
        "answer", "style", "copy", "copied", "walk", "walkMessages", "walkFlow", "prev", "next", "end", "ask", "askQuote", "askPlaceholder",
        "askCopy", "askCopied", "askCancel", "askPage", "askFile", "askWhere", "askQuoteLabel", "askQuestion", "askNote", "askPatch",
    ];

    static bool IsPlainReaderWordString(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) && s.Length <= 512 && !UnsafeWord.IsMatch(s);

    // isSafeReaderWordsObject (check.mjs:1544-1566).
    static bool IsSafeReaderWordsObject(JsonNode? value)
    {
        if (value is not JsonObject words || words["styles"] is not JsonObject styles) return false;
        if (words["askChips"] is not JsonArray chips || chips.Count == 0 || !chips.All(IsPlainReaderWordString)) return false;
        if (!RequiredReaderWordStrings.All(key => IsPlainReaderWordString(words[key]))) return false;
        if (!styles.All(kv => IsPlainReaderWordString(kv.Value))) return false;
        foreach (var (key, entry) in words)
        {
            if (key is "styles" or "askChips") continue;
            var safe = entry switch
            {
                JsonArray list => list.All(IsPlainReaderWordString),
                JsonObject map => map.All(kv => IsPlainReaderWordString(kv.Value)),
                _ => IsPlainReaderWordString(entry),
            };
            if (!safe) return false;
        }
        return true;
    }

    static readonly Regex InnerHtml = Rx(@"\binnerHTML\b"), WordsMember = Rx(@"\bwords\s*\."), MessagesMember = Rx(@"\bmessages\.diagramScroll\b");

    // matchesKnownReaderWordsLocale (check.mjs): the packaged dictionary of the page's language. `facts` may only be an empty object, and
    // `messages` may be absent only for a reader that does not use it (a page from before v3.5.0).
    static bool MatchesPackagedWords(JsonObject words, string? language, bool requiresMessages)
    {
        var rest = words.DeepClone().AsObject();
        if (rest.Remove("facts", out var facts) && facts is not JsonObject { Count: 0 }) return false;
        var expected = JsonNode.Parse(ExplainerBundle.ReaderWords(ExplainerBundle.LocaleKey(language)))!.AsObject();
        if (!requiresMessages && !rest.ContainsKey("messages")) expected.Remove("messages");
        return JsonNode.DeepEquals(rest, expected);
    }

    // ---- images and the export view ---------------------------------------------------------------------------------------

    static readonly HashSet<string> OmitTags = ["dialog"], OmitIds = ["toast"], OmitAttrs = ["data-archify-update-notice", "data-archify-update-notice-style", "data-follow-up-ui"];
    static readonly HashSet<string> OmitClasses = ["skip-link", "tools", "ask-button", "ask-floating", "walk-bar", "walk-start", "interactive", "diagram-fit-status", "source-card"];

    static bool HasClassToken(string? classes, string expected, bool quirksMode) =>
        !string.IsNullOrEmpty(classes) && HtmlSpaces.Split(classes).Any(token => token.Length > 0 && (quirksMode ? ExplainerDomView.AsciiLower(token) : token) == expected);

    // isOmittedLightExportControl (check.mjs:1593-1612) over EXPLAINER_EXPORT_OMIT (page-bundle.mjs:51-61), all lower case already.
    static bool IsOmittedLightExportControl(DomNode node, bool quirksMode, DomNode? rootNode)
    {
        if (node == rootNode) return false;
        var (tag, attrs) = (node.Element.Tag, node.Element.Attrs);
        if (OmitTags.Contains(tag)) return true;
        if (attrs.GetValueOrDefault("id") is { Length: > 0 } id && OmitIds.Contains(quirksMode ? ExplainerDomView.AsciiLower(id) : id)) return true;
        if (OmitAttrs.Any(attrs.ContainsKey)) return true;
        return attrs.GetValueOrDefault("class") is { Length: > 0 } classes
            && HtmlSpaces.Split(classes).Any(token => token.Length > 0 && OmitClasses.Contains(quirksMode ? ExplainerDomView.AsciiLower(token) : token));
    }

    static DomNode? FindFirstLightClassNode(List<DomNode> topNodes, string className, bool quirksMode)
    {
        var stack = new Stack<DomNode>(Enumerable.Reverse(topNodes));
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (HasClassToken(cur.Element.Attrs.GetValueOrDefault("class"), className, quirksMode)) return cur;
            for (var i = cur.Children.Count - 1; i >= 0; i--) stack.Push(cur.Children[i]);
        }
        return null;
    }

    sealed class ImageGroup { public int Images; public HashSet<string> Urls { get; } = new(StringComparer.Ordinal); }

    // collectViewImages (check.mjs:1627-1654): candidates grouped by authored image block, else by <picture>, else by element.
    static (Dictionary<object, ImageGroup> Groups, HashSet<string> AllSrcs) CollectViewImages(ExplainerDomView view, HashSet<string> imageBlocks, Func<DomNode, bool> omit)
    {
        var groups = new Dictionary<object, ImageGroup>();
        var stack = new Stack<(DomNode Node, string? Block, DomNode? Picture)>(view.TopNodes.Select(n => (n, (string?)null, (DomNode?)null)));
        while (stack.Count > 0)
        {
            var (node, block, picture) = stack.Pop();
            if (omit(node)) continue;
            var (ns, tag, attrs) = (node.Element.Ns, node.Element.Tag, node.Element.Attrs);
            if (ns == "html" && (tag == "img" || (tag == "source" && attrs.GetValueOrDefault("srcset") is { Length: > 0 })))
            {
                object owner = (object?)block ?? (object?)picture ?? node;
                if (!groups.TryGetValue(owner, out var group)) groups[owner] = group = new();
                if (tag == "img")
                {
                    group.Images++;
                    group.Urls.Add(attrs.GetValueOrDefault("src") ?? "");
                }
                foreach (var url in SrcsetUrls(attrs.GetValueOrDefault("srcset"))) group.Urls.Add(url);
            }
            var nextBlock = attrs.GetValueOrDefault("id") is { } id && imageBlocks.Contains(id) ? id : attrs.ContainsKey("data-block-type") ? null : block;
            var nextPicture = ns == "html" && tag == "picture" ? node : null;
            foreach (var child in node.Children) stack.Push((child, nextBlock, nextPicture));
        }
        var allSrcs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups.Values) if (group.Images > 0 && group.Urls.Count == 1) allSrcs.Add(group.Urls.First());
        return (groups, allSrcs);
    }

    // ---- JSON helpers -----------------------------------------------------------------------------------------------------

    static string Hash(string text) => ExplainerBundle.Hash(text);
    static JsonNode? P(JsonNode? node, string key) => node is JsonObject o ? o[key] : null;   // property access; undefined off a non-object
    static bool Is(JsonNode? value, string text) => value is JsonValue v && v.TryGetValue<string>(out var s) && s == text;
    static bool IsStr(JsonNode? value) => value is JsonValue v && v.GetValueKind() == JsonValueKind.String;
    static string? Str(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool IsNum(JsonNode? value, double n) => value is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.D() == n;
    // `===` on JSON values. ponytail: undefined and null are one (a JsonNode null); objects are never identical here.
    static bool Same(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonValue x, JsonValue y) => x.GetValueKind() == y.GetValueKind() && (x.GetValueKind() == JsonValueKind.Number ? x.D() == y.D() : JsonNode.DeepEquals(x, y)),
        _ => false,
    };

    // Buffer.from(b64, 'base64').toString('base64') === b64 holds exactly for canonical base64, which .NET decodes strictly.
    static byte[]? Canonical(string base64)
    {
        var bytes = new byte[base64.Length];
        return Convert.TryFromBase64String(base64, bytes, out var length) && Convert.ToBase64String(bytes, 0, length) == base64 ? bytes[..length] : null;
    }

    // ---- the check --------------------------------------------------------------------------------------------------------

    /// <summary>checkExplainerHtml (check.mjs:1812-2221) over the artifact's bytes, read as check-render-output.mjs reads a file
    /// (invalid UTF-8 as U+FFFD); the artifact identity is over the decoded text's UTF-8, as upstream's Buffer.from(html).
    /// <paramref name="markup"/> is findExplainerMarkup's view of the same text, reused instead of a second parse.</summary>
    public static JsonObject Check(byte[] html, string file = "<html>", bool checkNative = true, bool completeNative = false, ExplainerDomView? markup = null)
    {
        var text = Encoding.UTF8.GetString(html);
        var bytes = Encoding.UTF8.GetBytes(text);
        var diagnostics = new JsonArray();
        var seenIssues = new HashSet<string>(StringComparer.Ordinal);
        var checks = new JsonArray();
        void Issue(string code, string reason, string example, ScannedElement? element = null, string component = "document", int? column = null)
        {
            var line = element is { Line: > 0 } ? element.Line : 1;
            var id = element?.Attrs.GetValueOrDefault("id");
            if (!seenIssues.Add($"{code}\0{line}\0{column ?? 1}\0{id ?? ""}\0{reason}")) return;
            var subject = new JsonObject { ["input"] = file, ["line"] = line };
            if (column is > 0) subject["column"] = column;
            subject["component"] = component;
            if (id is { Length: > 0 }) subject["id"] = id;
            diagnostics.Add(new JsonObject
            {
                ["code"] = $"explainer/{code}", ["severity"] = "error", ["message"] = reason, ["subject"] = subject,
                ["evidence"] = new JsonObject { ["reason"] = reason, ["example"] = example }, ["supportedFixes"] = new JsonArray(example),
            });
        }
        void Add(string name, int before, params string[] details) =>
            checks.Add(new JsonObject { ["name"] = name, ["ok"] = diagnostics.Count == before, ["details"] = new JsonArray([.. details.Select(d => (JsonNode?)d)]) });
        var receipts = new List<(string Id, JsonObject? Receipt)>();
        JsonObject Result(JsonNode? profile)
        {
            var errors = diagnostics.Count;
            return new JsonObject
            {
                ["ok"] = errors == 0, ["file"] = file, ["family"] = "explainer",
                ["artifact"] = new JsonObject { ["sha256"] = ExplainerSources.Sha256(bytes), ["bytes"] = bytes.Length },
                ["checks"] = checks, ["diagnostics"] = diagnostics,
                ["composition"] = new JsonObject
                {
                    ["schemaVersion"] = 1, ["profile"] = profile?.DeepClone(), ["status"] = errors > 0 ? "fail" : "pass",
                    ["summary"] = new JsonObject { ["errors"] = errors, ["warnings"] = 0 }, ["issues"] = diagnostics.DeepClone(),
                    ["nativeDiagrams"] = new JsonArray([.. receipts.Select(r => (JsonNode?)new JsonObject { ["id"] = r.Id, ["receipt"] = r.Receipt })]),
                },
            };
        }

        var hasNoscript = NoscriptTag.IsMatch(text);
        var primary = markup is not null && markup.Html == text ? markup : ExplainerDomView.Parse(text);
        List<ExplainerDomView> views = hasNoscript ? [primary, ExplainerDomView.Parse(text, scriptingEnabled: false)] : [primary];
        if (TemplateTag.IsMatch(text) && ShadowRootMode.IsMatch(text))
        {
            var offsets = new SortedSet<int>(views.SelectMany(v => v.ShadowTemplateOffsets));
            foreach (var offset in offsets)
            {
                var (line, column) = ExplainerDomView.Locate(text, offset);
                Issue("unsupported-shadow-dom", "Declarative Shadow DOM is unsupported in explainers.",
                    "Move the template contents into the host element’s light DOM and remove the template.", new ScannedElement("", [], line, offset), column: column);
            }
            if (offsets.Count > 0)
            {
                Add("explainer_structure", 0);
                return Result("standard");
            }
        }
        var rootAttrs = primary.RootAttrs;
        var scripts = primary.Scripts;
        var viewIds = views.Select(_ => new Dictionary<string, ScannedElement>(StringComparer.Ordinal)).ToList();
        var ids = viewIds[0];

        var parsedScripts = new Dictionary<ScannedScript, (bool Ok, JsonNode? Value)>(ReferenceEqualityComparer.Instance);
        (bool Ok, JsonNode? Value) ParseScriptJson(ScannedScript script)   // parseScriptJsonCached (check.mjs:1570-1582)
        {
            if (!parsedScripts.TryGetValue(script, out var entry))
            {
                var value = ExplainerJson.Parse(script.Text, out string? error);
                parsedScripts[script] = entry = (error is null, error is null ? value : null);
            }
            return entry;
        }
        var declaredOutputHint = "";
        if (IsSyntheticFilePlaceholder(file))
        {
            var prepared = scripts.Where(s => s.Attrs.GetValueOrDefault("id") == Prepared && s.Attrs.GetValueOrDefault("type") == "application/json").ToList();
            if (prepared.Count == 1 && ParseScriptJson(prepared[0]) is { Ok: true } hint && Str(P(P(P(hint.Value, "document"), "meta"), "output")) is { } output)
                declaredOutputHint = output;
        }

        var before = diagnostics.Count;
        if (Js.ToLowerCase(rootAttrs.GetValueOrDefault("data-archify-artifact") ?? "") != "explainer")
            Issue("artifact-family", "The document is missing its explainer family marker.", "<html data-archify-artifact=\"explainer\">");
        for (var v = 0; v < views.Count; v++)
        {
            var view = views[v];
            var viewIdMap = viewIds[v];
            foreach (var e in view.Elements)
            {
                if (e.Attrs.GetValueOrDefault("id") is not { Length: > 0 } id) continue;
                if (viewIdMap.ContainsKey(id)) Issue("duplicate-id", $"Duplicate DOM ID: {id}.", "Give each panel, block, source and SVG preview a unique stable ID.", e);
                viewIdMap[id] = e;
            }
            var doc = ResolveViewDocUrls(view, file, declaredOutputHint);
            foreach (var e in view.Elements)
            {
                if (e.Attrs.Keys.Any(key => key.StartsWith("on", StringComparison.Ordinal))) Issue("inline-handler", "Inline event attributes are not permitted.", "Use the packaged reader event handlers.", e);
                if (e.Tag == "script" && IsExternalScriptAttrs(e.Ns, e.Attrs)) Issue("external-runtime", "The explainer runtime must be self-contained.", "Embed the packaged reader script.", e);
                if (e.Tag is "iframe" or "object" or "embed") Issue("external-frame", "Frames must be created from immutable native payloads on demand.", "Keep a static native SVG preview and the frozen child HTML payload.", e);
                var isImage = (e.Ns == "html" && (e.Tag == "img"
                        || (e.Tag == "input" && e.Attrs.TryGetValue("type", out var type) && Js.ToLowerCase(type) == "image")
                        || (e.Tag == "source" && e.Attrs.ContainsKey("srcset"))))
                    || (e.Ns == "svg" && (e.Tag == "image" || Js.ToLowerCase(e.Tag) == "feimage"));
                void CheckUrl(string raw)
                {
                    var url = CleanResourceUrl(raw);
                    if (UnsafeUrl.IsMatch(url)) Issue("unsafe-url", "An executable URL is not allowed.", "Use an https URL or a stable #anchor.", e);
                    if (!isImage || DataImageUrl.IsMatch(url)) return;
                    var fragment = SameDocFragment(url, doc);
                    if (string.IsNullOrEmpty(fragment))
                        Issue("external-image", "Images must use embedded image data or a same-document fragment.", "Use a prepared local image or a reference to an image in this document.", e, "image");
                    else if (!viewIdMap.ContainsKey(DecodeUriComponentSafe(fragment)))
                        Issue("unresolved-reference", $"Unresolved anchor: {raw}.", "Link to an existing panel, block or source ID.", e, "reference");
                }
                foreach (var attr in new[] { "href", "src", "xlink:href" })
                    if (e.Attrs.TryGetValue(attr, out var value)) CheckUrl(value);
                if (isImage)
                {
                    var hasCandidate = false;
                    foreach (var url in SrcsetUrls(e.Attrs.GetValueOrDefault("srcset")))
                    {
                        hasCandidate = true;
                        CheckUrl(url);
                    }
                    if (e.Ns == "html" && (e.Tag == "input" || (e.Tag == "img" && !hasCandidate)) && !e.Attrs.ContainsKey("src")) CheckUrl("");
                }
                if (HasExternalCssResource(e, doc))
                    Issue("external-style", "Styles must use embedded resources or same-document fragments.", "Inline the stylesheet and embed its resources as data URLs.", e, "style");
            }
            foreach (var e in view.Elements)
            {
                if (e is { Ns: "svg", Tag: "script" }) continue;
                if (e.Ns == "svg" && e.Tag != "a" && e.Tag != "image" && Js.ToLowerCase(e.Tag) != "feimage")
                {
                    foreach (var attr in new[] { "href", "xlink:href" })
                    {
                        if (!e.Attrs.TryGetValue(attr, out var rawSvgHref)) continue;
                        var cleaned = CleanResourceUrl(rawSvgHref);
                        if (cleaned.Length == 0 || UnsafeUrl.IsMatch(cleaned)) continue;
                        var fragment = cleaned.StartsWith('#') || doc.HasExplicitDoc ? SameDocFragment(cleaned, doc) : null;
                        var target = string.IsNullOrEmpty(fragment) ? null : DecodeUriComponentSafe(fragment);
                        if (string.IsNullOrEmpty(target) || !viewIdMap.ContainsKey(target))
                            Issue("unresolved-reference", $"Unresolved anchor: {rawSvgHref}.", "Link to an existing panel, block or source ID.", e, "reference");
                    }
                    continue;
                }
                var anchor = CleanResourceUrl(e.Attrs.GetValueOrDefault("href") ?? "");
                if (!anchor.StartsWith('#') || anchor.Length <= 1) continue;
                if (doc.HasExplicitBase && SameDocFragment(anchor, doc) is null) continue;
                if (!viewIdMap.ContainsKey(DecodeUriComponentSafe(anchor[1..])))
                    Issue("unresolved-reference", $"Unresolved anchor: {e.Attrs["href"]}.", "Link to an existing panel, block or source ID.", e, "reference");
            }
        }
        Add("explainer_structure", before, $"{ids.Count} unique DOM IDs");

        JsonObject? Payload(string id)
        {
            var found = scripts.Where(s => s.Attrs.GetValueOrDefault("id") == id).ToList();
            if (found.Count != 1 || found[0].Attrs.GetValueOrDefault("type") != "application/json")
            {
                Issue("payload", $"Expected one application/json payload: {id}.", $"<script type=\"application/json\" id=\"{id}\">…</script>", found.FirstOrDefault());
                return null;
            }
            if (UnsafePayload.IsMatch(found[0].RawText)) Issue("payload-escaping", $"Unsafe raw characters in {id}.", "Escape <, >, &, U+2028 and U+2029 as JSON Unicode escapes.", found[0]);
            var (ok, value) = ParseScriptJson(found[0]);
            if (!ok)
            {
                Issue("payload-json", $"Invalid JSON payload: {id}.", "Re-render the validated source instead of editing embedded payloads.", found[0]);
                return null;
            }
            if (value is JsonObject result) return result;
            Issue("payload-shape", $"Expected a JSON object in {id}.", "Re-render the validated source to restore the object.", found[0]);
            return null;
        }
        before = diagnostics.Count;
        var bundle = Payload(Prepared);
        try { if (bundle is not null) bundle = ExplainerBundle.Unpack(bundle); }
        catch (Exception)
        {
            Issue("native-hash", "A compressed native diagram payload cannot be inflated.", "Re-render the native diagram and freeze its original HTML bytes.");
            bundle = null;
        }
        var document = P(bundle, "document");
        var sourceText = Str(P(bundle, "sourceText"));
        var manifest = Payload("explainer-manifest");
        var readerScripts = scripts.Where(s => IsExecutableInlineJsScript(s)
            && (s.Attrs.GetValueOrDefault("id") == "explainer-reader" || s.Text.Contains(ReaderWords, StringComparison.Ordinal))).ToList();
        if (scripts.Any(s => s.Attrs.GetValueOrDefault("id") is ReaderWords or "explainer-reader") || readerScripts.Count > 0)
        {
            var words = Payload(ReaderWords);
            // Historical readers put the dictionary into HTML.
            var interpolates = readerScripts.Any(s => InnerHtml.IsMatch(s.Text) && WordsMember.IsMatch(s.Text));
            var requiresMessages = readerScripts.Any(s => MessagesMember.IsMatch(s.Text));
            if (words is not null && (!IsSafeReaderWordsObject(words)
                || (interpolates || requiresMessages) && !MatchesPackagedWords(words, rootAttrs.GetValueOrDefault("lang"), requiresMessages)))
                Issue("reader-words", "The embedded reader dictionary contains missing or unsafe entries.", "Re-render the validated source with the packaged reader dictionary.",
                    scripts.FirstOrDefault(s => s.Attrs.GetValueOrDefault("id") == ReaderWords));
        }
        var children = P(P(bundle, "preparedDiagrams"), "diagrams");
        var panels = P(document, "panels") as JsonArray ?? [];
        var sources = P(document, "sources") as JsonArray ?? [];
        if (bundle is not null && (!Is(bundle["kind"], Prepared) || !IsNum(bundle["schemaVersion"], 1) || !Is(bundle["digest"], ExplainerPrepare.Digest(bundle))))
            Issue("bundle-hash", "The canonical prepared bundle does not match its digest.", "Re-prepare and render the original draft with immutable resources.");
        if (bundle is not null && sourceText is not null)
        {
            var parsed = ExplainerParser.Parse(sourceText, Str(bundle["sourcePath"]), Str(P(P(document, "meta"), "output")));
            if (!parsed.Document.Truthy() || parsed.Diagnostics.Any(d => d.Severity != Severity.Warning) || Js.Stringify(parsed.Document) != Js.Stringify(document))
                Issue("source-document-binding", "The canonical document differs from its embedded authored draft.", "Re-parse the embedded draft and render its normalized document.");
            if (!Is(P(bundle["source"], "sha256"), Hash(sourceText)) || !IsNum(P(bundle["source"], "bytes"), Encoding.UTF8.GetByteCount(sourceText)))
                Issue("bundle-source-hash", "The prepared source bytes do not match their identity.", "Freeze the exact original UTF-8 draft bytes.");
        }
        if (bundle is not null && manifest is not null)
        {
            var invalidEnvelope = document is not JsonObject || !Is(P(document, "diagram_type"), "explainer") || !IsNum(P(document, "schema_version"), 1)
                || P(document, "panels") is not JsonArray || P(document, "sources") is not JsonArray;
            if (document is JsonObject)
            {
                foreach (var panel in panels)
                    if (panel is not JsonObject || !IsStr(P(panel, "id")) || P(panel, "blocks") is not JsonArray blocks || blocks.Any(block => block is not JsonObject || !IsStr(P(block, "id"))))
                        invalidEnvelope = true;
                foreach (var src in sources)
                    if (src is not JsonObject || !IsStr(P(src, "id"))) invalidEnvelope = true;
            }
            if (invalidEnvelope) Issue("canonical-document", "The canonical explainer envelope is invalid.", "Use schema_version:1, diagram_type:\"explainer\", panels:[] and sources:[].");
            // A trimmed page has no draft: the manifest must name the retained hash of it (the draft file is read again on patch).
            var draftHash = P(bundle, "draftOmitted") is JsonValue omitted && omitted.GetValueKind() == JsonValueKind.True ? Str(P(bundle["source"], "sha256"))
                : sourceText is null ? null : Hash(sourceText);
            if (draftHash is null || !Is(manifest["sourceSha256"], draftHash))
                Issue("source-hash", "The embedded source does not match its immutable source hash.", "Re-render the original draft and retain its exact SHA-256 source hash.");
            try
            {
                if (!Is(manifest["revision"], ExplainerBundle.Revision(bundle)))
                    Issue("content-revision", "The content revision does not bind the draft and frozen resources.", "Recompute the revision from the canonical draft, source locations, child diagrams and contained assets.");
            }
            catch (Exception)
            {
                Issue("content-revision", "The content revision cannot be computed from invalid frozen resources.", "Re-prepare the original draft and every declared resource.");
            }
            if (document is JsonObject)
            {
                if (!Is(manifest["documentSha256"], Hash(Js.Stringify(document))))
                    Issue("document-hash", "The canonical document does not match its manifest hash.", "Re-render after changing the canonical document.");
                var revision = rootAttrs.GetValueOrDefault("data-revision");
                if (!Same(manifest["artifactId"], P(P(document, "meta"), "id")) || !Same(revision is null ? null : JsonValue.Create(revision), manifest["revision"]))
                    Issue("artifact-identity", "Artifact ID or revision disagrees with the manifest.", "Use the renderer-generated identity and revision.");
            }
            foreach (var panel in panels)
            {
                if (panel is not JsonObject) continue;
                foreach (var item in new[] { panel }.Concat(P(panel, "blocks") as JsonArray ?? []))
                    if (item is JsonObject && Str(P(item, "id")) is { } itemId && viewIds.Any(map => !map.ContainsKey(itemId)))
                        Issue("canonical-id", $"Canonical ID is absent from the rendered document: {itemId}.", "Render every authored panel and block with its stable ID.");
            }
            foreach (var src in sources)
                if (src is JsonObject && Str(P(src, "id")) is { } srcId && viewIds.Any(map => !map.ContainsKey($"source-{srcId}")))
                    Issue("source-target", $"Source target is missing: {srcId}.", "Render every declared source in the source list.");
        }
        Add("explainer_payload_identity", before);

        before = diagnostics.Count;
        var dependencies = new List<JsonObject>();
        if (P(bundle, "dependencies") is not JsonArray frozenDependencies)
            Issue("dependency-manifest", "The frozen dependency manifest must be an array.", "Re-prepare the original page to restore its frozen dependencies.");
        else
            for (var index = 0; index < frozenDependencies.Count; index++)
            {
                if (frozenDependencies[index] is JsonObject dependency) dependencies.Add(dependency);
                else Issue("dependency-shape", $"Expected a frozen dependency object at dependencies[{index}].", "Re-prepare the original page to restore its frozen dependencies.");
            }
        if (manifest is not null && manifest.ContainsKey("dependencies") && (manifest["dependencies"] is not JsonArray
            || Js.Stringify(manifest["dependencies"]) != Js.Stringify(new JsonArray([.. dependencies.Select(entry => (JsonNode?)new JsonObject(entry.Where(kv => kv.Key != "contentBase64")
                .Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone()))))]))))
            Issue("manifest-dependencies", "The compact manifest disagrees with the canonical dependency identities.", "Generate dependency metadata from the canonical prepared bundle.");
        var dependencyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dependency in dependencies)
        {
            if (Str(dependency["kind"]) is not { } kind || Str(dependency["id"]) is not { } dependencyId)
            {
                Issue("dependency-shape", "A frozen dependency must have a string kind and ID.", "Re-prepare the original page to restore its frozen dependencies.");
                continue;
            }
            var key = $"{kind}:{dependencyId}";
            if (!dependencyIds.Add(key)) Issue("dependency-duplicate", $"Duplicate dependency: {key}.", "Freeze each resource once.");
            var frozen = Str(dependency["contentBase64"]) is { } content ? Canonical(content) : null;
            if (frozen is null || !(dependency["bytes"] is JsonValue nv && nv.GetValueKind() == JsonValueKind.Number && Math.Abs(nv.D()) <= 9007199254740991 && double.IsInteger(nv.D()))
                || nv.D() != frozen.Length || !Is(dependency["sha256"], ExplainerSources.Sha256(frozen)))
                Issue("dependency-hash", $"Frozen dependency identity is corrupt: {key}.", "Regenerate the dependency bytes, byte count and SHA-256 from the source.");
        }
        var authoredBlocks = panels.SelectMany(panel => P(panel, "blocks") as JsonArray ?? []).ToList();
        var imageBlockList = authoredBlocks.Where(block => Is(P(block, "type"), "image") && IsStr(P(block, "id"))).Select(block => Str(P(block, "id"))!).Distinct().ToList();
        var imageBlocks = imageBlockList.ToHashSet(StringComparer.Ordinal);
        var assets = P(manifest, "assets") as JsonObject;
        var imageViews = new List<(Dictionary<object, ImageGroup> Groups, HashSet<string> AllSrcs)>();
        if (imageBlocks.Count > 0 || assets is { Count: > 0 })
        {
            foreach (var view in views) imageViews.Add(CollectViewImages(view, imageBlocks, _ => false));
            var quirksMode = primary.QuirksMode;
            var rootNode = primary.TopNodes.FirstOrDefault(n => n.Element is { Ns: "html", Tag: "html" });
            var firstBoard = FindFirstLightClassNode(primary.TopNodes, "board", quirksMode);
            var boardSpacers = new HashSet<DomNode>(firstBoard?.Children.Where(c => HasClassToken(c.Element.Attrs.GetValueOrDefault("class"), "board-spacer", quirksMode)) ?? []);
            // Check retained image bindings using the packaged export's structural exclusions.
            imageViews.Add(CollectViewImages(primary, imageBlocks, node => IsOmittedLightExportControl(node, quirksMode, rootNode)
                || node.Element.Tag == "script" || node.Element is { Ns: "html", Tag: "noscript" } || node.Element.Tag == "style" || boardSpacers.Contains(node)));
        }
        foreach (var id in imageBlockList)
            if (assets is null || !assets.ContainsKey(id))
                Issue("asset-binding", $"Image block is missing its manifest entry: {id}.", "Render the original page with each image bound to its block.", ids.GetValueOrDefault(id), "image");
        if (manifest is not null && manifest.ContainsKey("assets") && assets is null)
            Issue("asset-binding", "The compact manifest assets table must be an object.", "Freeze image metadata keyed by block ID.");
        foreach (var (id, asset) in assets ?? [])
        {
            if (asset is not JsonObject || Str(asset["mime"]) is not { } mime)
            {
                Issue("asset-binding", $"Image asset is not bound to its frozen dependency: {id}.", "Freeze the image before rendering.");
                continue;
            }
            var dependency = dependencies.FirstOrDefault(d => Is(d["kind"], "image") && Is(d["id"], id));
            if (dependency is null || !Same(dependency["sha256"], asset["sha256"]) || !Same(dependency["bytes"], asset["bytes"]))
                Issue("asset-binding", $"Image asset is not bound to its frozen dependency: {id}.", "Freeze the image before rendering.");
            var url = Str(dependency?["contentBase64"]) is { } content ? $"data:{mime};base64,{content}" : null;
            if (imageBlocks.Contains(id))
            {
                if (imageViews.Any(view => !view.Groups.TryGetValue(id, out var group) || group.Images != 1 || group.Urls.Count != 1 || url is null || !group.Urls.Contains(url)))
                    Issue("asset-content", $"Expected exactly one rendered image matching the frozen asset: {id}.",
                        "Use the block’s frozen data URL for its single img src and every srcset candidate.", ids.GetValueOrDefault(id), "image");
            }
            else if (imageViews.Any(view => url is null || !view.AllSrcs.Contains(url)))
                Issue("asset-content", $"Rendered image bytes differ from the frozen asset: {id}.", "Render the frozen data URL without replacing its bytes.");
        }
        JsonNode profile = P(bundle, "quality").Truthy() ? P(bundle, "quality")!.DeepClone()
            : P(P(document, "meta"), "quality_profile").Truthy() ? P(P(document, "meta"), "quality_profile")!.DeepClone() : "standard";
        var showcase = Is(profile, "showcase");
        var preparedSources = P(P(bundle, "preparedSources"), "sources") as JsonObject;
        if (showcase)
            foreach (var authored in sources)
            {
                if (authored is not JsonObject || Str(P(authored, "id")) is not { } authoredId) continue;
                var excerpt = preparedSources?[authoredId];
                if (IsStr(P(excerpt, "text")) && Str(P(authored, "revision")) is { } revision
                    && (Str(P(excerpt, "revision")) is not { } frozenRevision || Js.ToLowerCase(revision) != Js.ToLowerCase(frozenRevision)))
                    Issue("source-revision", $"The frozen excerpt for {authoredId} differs from its authored revision.",
                        "Prepare the draft against the cited commit or retain the original citation without an excerpt.", ids.GetValueOrDefault($"source-{authoredId}"), "source");
            }
        if (bundle is not null && bundle.ContainsKey("preparedSources")
            && (bundle["preparedSources"] is not JsonObject preparedTable || (preparedTable.ContainsKey("sources") && preparedSources is null)))
            Issue("source-binding", "The prepared sources table must be an object.", "Resolve repository sources against a full Git commit before rendering.");
        foreach (var (id, source) in preparedSources ?? [])
        {
            if (source is not JsonObject)
                Issue("source-binding", $"Code excerpt is missing pinned frozen bytes: {id}.", "Resolve the repository source against a full Git commit before rendering.");
            else if (IsStr(source["text"]))
            {
                var dependency = dependencies.FirstOrDefault(d => Is(d["kind"], "repository") && Is(d["id"], id));
                if (dependency is null || !Same(dependency["sha256"], source["sha256"]) || !Same(dependency["bytes"], source["bytes"])
                    || Str(source["revision"]) is not { } revision || !Revision.IsMatch(revision) || !Same(dependency["revision"], source["revision"]))
                    Issue("source-binding", $"Code excerpt is missing pinned frozen bytes: {id}.", "Resolve the repository source against a full Git commit before rendering.");
            }
        }
        Add("explainer_dependencies", before, $"{dependencies.Count} frozen dependencies");

        before = diagnostics.Count;
        var expected = authoredBlocks.Where(b => Is(P(b, "type"), "diagram") && IsStr(P(b, "id"))).Select(b => Str(P(b, "id"))!).ToList();
        if (children is not JsonObject childMap || expected.Count != childMap.Count || expected.Any(id => childMap[id] is not JsonObject))
            Issue("native-count", "Native diagram payloads do not match canonical diagram blocks.", "Embed one native payload per diagram block; zero diagrams is valid.");
        if (manifest is not null && manifest.ContainsKey("children") && manifest["children"] is not JsonObject)
            Issue("native-hash", "The compact manifest children table must be an object.", "Re-render the native diagram and freeze its original HTML bytes.");
        foreach (var (id, child) in children as JsonObject ?? [])
        {
            var binding = P(manifest, "children") is JsonObject bindings ? bindings[id] : null;
            var childHtml = Str(P(child, "html"));
            if (child is not JsonObject || childHtml is null || !Is(child["sha256"], Hash(childHtml)) || !IsNum(child["bytes"], Encoding.UTF8.GetByteCount(childHtml))
                || binding is not JsonObject || !Same(binding["sha256"], child["sha256"]) || !Same(binding["bytes"], child["bytes"]))
            {
                Issue("native-hash", $"Native diagram payload is corrupt: {id}.", "Re-render the native diagram and freeze its original HTML bytes.", ids.GetValueOrDefault(id), "diagram");
                continue;
            }
            var childBytes = child["bytes"]!.AsValue().D();
            if (checkNative && childBytes > MaxNativeChildHtmlBytes)
            {
                receipts.Add((id, null));
                Issue("native-check", $"Native diagram exceeds the {MaxNativeChildHtmlBytes}-byte check limit ({Js.Num(childBytes)} bytes): {id}.",
                    "Simplify or split the nested native diagram so its rendered HTML stays at or below 16 MiB.", ids.GetValueOrDefault(id), "diagram");
                continue;
            }
            if (IsExplainerHtml(childHtml))
            {
                Issue("native-family", $"Nested explainers are not native diagrams: {id}.", "Use an existing Archify native diagram type.", ids.GetValueOrDefault(id), "diagram");
                continue;
            }
            if (!checkNative) continue;
            JsonObject? receipt;
            try
            {
                receipt = ArtifactChecker.Check(Encoding.UTF8.GetBytes(childHtml));
                receipt.Insert(1, "file", $"<explainer:{id}>");
            }
            catch (Exception) { receipt = null; }
            receipts.Add((id, receipt));
            var composition = P(receipt, "composition");
            var incomplete = completeNative && Is(P(composition, "profile"), "showcase")
                && (!(P(composition, "issues") is JsonArray { Count: 0 }) || !IsNum(P(P(composition, "metrics"), "desktopReadabilityIssues"), 0)
                    || !IsNum(P(P(composition, "metrics"), "viewportHeightIssues"), 0));
            if (!P(receipt, "ok").Truthy() || !Same(P(P(receipt, "artifact"), "sha256"), child["sha256"]) || !Same(P(composition, "profile"), profile) || incomplete)
                Issue("native-check", $"Native diagram failed its existing composition checks: {id}.", "Fix the nested diagram using the native checker diagnostics.", ids.GetValueOrDefault(id), "diagram");
        }
        Add("explainer_native_diagrams", before, [.. receipts.Select(r => $"{r.Id}: {(P(r.Receipt, "ok").Truthy() ? "pass" : "fail")}")]);
        if (showcase)
        {
            before = diagnostics.Count;
            for (var v = 0; v < views.Count; v++)
                foreach (var e in views[v].Elements)
                    foreach (var attr in new[] { "aria-labelledby", "aria-describedby" })
                        foreach (var reference in JsSpaces.Split(Js.Trim(e.Attrs.GetValueOrDefault(attr) ?? "")).Where(r => r.Length > 0))
                            if (!viewIds[v].ContainsKey(reference))
                                Issue("unresolved-idref", $"{attr} has a missing target: {reference}", "Restore the named caption or description.", e);
            Add("explainer_caption_targets", before);
        }
        return Result(profile);
    }
}
