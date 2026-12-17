using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using AngleSharp.Html.Parser.Tokens;

namespace Archify.Net;

// One element of the DOM view (check.mjs:964-971): its tag (parse5's tagName), namespace (html | svg | math), attributes
// (prefix:name, decoded, first of a repeated name), and the start tag's 1-based line and column and UTF-16 offset, or line 1,
// column 1 and index -1 for an element the parser implied (no source location).
internal record ScannedElement(string Tag, Dictionary<string, string> Attrs, int Line, int Index)
{
    public string Ns { get; init; } = "html";
    public int Col { get; init; } = 1;
    public string? StyleText { get; init; }   // a <style>'s text content (check.mjs:972-974)
}

// A <script> of the html or svg namespace (check.mjs:977-990): `RawText` is the source between its start and end tags;
// `Text` is the same for an html script and the text content for an svg one.
internal sealed record ScannedScript(string Tag, Dictionary<string, string> Attrs, int Line, int Index, string Text) : ScannedElement(Tag, Attrs, Line, Index)
{
    public string RawText { get; init; } = Text;
}

// A tree node of the view (check.mjs:1037-1051): its element record and element children (a template's content is not walked).
internal sealed class DomNode(ScannedElement element)
{
    public ScannedElement Element { get; } = element;
    public List<DomNode> Children { get; } = [];
}

/// <summary>parseDomView (check.mjs:844-1091, v3.3.5) on AngleSharp instead of parse5 (PORT-028 decision (a), PORT-030 decision 1).
/// AngleSharp builds the same tree on the repository's pages; what it lacks, the start position of a root <c>&lt;svg&gt;</c> or
/// <c>&lt;math&gt;</c> and every end offset, comes from its own token stream (<c>OnToken</c> reports each token's source range), so no
/// second tokenizer is written. Lines count <c>\r\n</c>, a lone <c>\r</c> and <c>\n</c> each as one break, as parse5's preprocessor.</summary>
/// <remarks>Not ported (PORT-030 decision 2): compactHtmlForDom (a performance pre-pass: data-URL compaction and the
/// select-as-math proxy), syncSelectedContent / cloneSelectedOptionChild and their dom-budget, captureSvgMarkup and the detached
/// frameset spans. AngleSharp attaches a declarative shadow root (the template leaves the tree) where parse5 keeps a plain
/// template; the checker reads such templates from the token stream (<see cref="ShadowTemplateOffsets"/>) and stops there.</remarks>
internal sealed class ExplainerDomView
{
    public required string Html { get; init; }
    public required Dictionary<string, string> RootAttrs { get; init; }
    public bool QuirksMode { get; init; }
    public List<ScannedElement> Elements { get; } = [];
    public List<ScannedScript> Scripts { get; } = [];
    public List<DomNode> TopNodes { get; } = [];
    /// <summary>Start offsets of html <c>&lt;template&gt;</c> start tags whose first <c>shadowrootmode</c> is open or closed
    /// (findShadowTemplateOffsets, check.mjs:804-842), template contents included.</summary>
    public List<int> ShadowTemplateOffsets { get; } = [];

    const string HtmlNs = "http://www.w3.org/1999/xhtml", SvgNs = "http://www.w3.org/2000/svg", MathNs = "http://www.w3.org/1998/Math/MathML";
    static string NsName(string? uri) => uri switch { SvgNs => "svg", MathNs => "math", _ => "html" };

    readonly record struct StartTag(int Start, int End, string Name, bool SelfClosing);

    public static ExplainerDomView Parse(string html, bool scriptingEnabled = true)
    {
        var starts = new List<StartTag>();
        var startAt = new Dictionary<int, int>();
        var scriptEnds = new List<int>();   // start offsets of </script> end tags, ascending
        var shadow = new List<int>();
        var parser = new HtmlParser(new HtmlParserOptions
        {
            IsKeepingSourceReferences = true, IsScripting = scriptingEnabled,
            OnToken = (token, range) =>
            {
                if (token is HtmlTagToken tag && token.Type == HtmlTokenType.StartTag)
                {
                    startAt[range.Start.Index] = starts.Count;
                    starts.Add(new(range.Start.Index, range.End.Index, tag.Name, tag.IsSelfClosing));
                    if (tag.Name == "template" && tag.Attributes.FirstOrDefault(a => a.Name == "shadowrootmode") is { Name: not null } mode
                        && AsciiLower(mode.Value) is "open" or "closed") shadow.Add(range.Start.Index);
                }
                else if (token.Type == HtmlTokenType.EndTag && token.Name == "script") scriptEnds.Add(range.Start.Index);
            },
        });
        var doc = parser.ParseDocument(html);
        var lines = LineStarts(html);
        var rootAttrs = new Dictionary<string, string>(StringComparer.Ordinal);
        var view = new ExplainerDomView { Html = html, RootAttrs = rootAttrs, QuirksMode = doc.CompatMode == "BackCompat" };
        view.ShadowTemplateOffsets.AddRange(shadow);
        var cursor = -1;   // the start tag of the last located element, in document order

        // Iterative, as upstream (:877), so deep nesting never overflows the stack.
        var work = new Stack<(IElement Node, List<DomNode> Siblings)>();
        foreach (var top in doc.Children.Reverse()) work.Push((top, view.TopNodes));
        while (work.Count > 0)
        {
            var (raw, siblings) = work.Pop();
            var ns = NsName(raw.NamespaceUri);
            var tag = raw.LocalName;
            var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var a in raw.Attributes) attrs.TryAdd(a.Prefix is { Length: > 0 } p ? $"{p}:{a.LocalName}" : a.LocalName, a.Value);
            var at = StartTagOf(raw, tag, ns);
            var located = at >= 0;
            var (line, col) = located ? LineCol(lines, starts[at].Start) : (1, 1);
            var element = new ScannedElement(tag, attrs, line, located ? starts[at].Start : -1)
            {
                Ns = ns, Col = col, StyleText = tag == "style" && ns is "html" or "svg" ? raw.TextContent : null,
            };
            if (tag == "html" && ns == "html") foreach (var (k, v) in attrs) rootAttrs[k] = v;
            if (located || attrs.Count > 0) view.Elements.Add(element);   // :975
            if (tag == "script" && ns is "html" or "svg")
            {
                string rawText;
                if (!located) rawText = raw.TextContent;
                else if (ns == "svg" && starts[at].SelfClosing) rawText = "";
                else
                {
                    var end = scriptEnds.BinarySearch(starts[at].End);
                    end = end < 0 ? ~end : end;
                    rawText = html[starts[at].End..(end < scriptEnds.Count ? scriptEnds[end] : html.Length)];
                }
                view.Scripts.Add(new(tag, attrs, line, element.Index, ns == "svg" ? raw.TextContent : rawText) { Ns = ns, Col = col, RawText = rawText });
            }
            var node = new DomNode(element);
            siblings.Add(node);
            if (ns == "html" && tag == "template") continue;
            foreach (var child in raw.Children.Reverse()) work.Push((child, node.Children));
        }
        return view;

        // The element's start tag in `starts`, or -1 when parse5 would give it no location (an implied element).
        int StartTagOf(IElement raw, string tag, string ns)
        {
            var index = raw.SourceReference?.Position.Index ?? -1;
            if (index >= 0)
            {
                if (!startAt.TryGetValue(index, out var k) || !string.Equals(starts[k].Name, tag, StringComparison.OrdinalIgnoreCase)) return -1;
                return cursor = k;
            }
            // AngleSharp keeps no position for a root <svg> or <math>: the next start tag of that name after the last located one.
            if (raw.SourceReference is not null || !(tag == ns && ns is "svg" or "math")) return -1;
            for (var k = cursor + 1; k < starts.Count; k++)
                if (starts[k].Name == tag) return cursor = k;
            return -1;
        }
    }

    // Offsets where each line starts: after "\r\n", a lone "\r" or "\n".
    static List<int> LineStarts(string html)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < html.Length; i++)
        {
            if (html[i] == '\r' && i + 1 < html.Length && html[i + 1] == '\n') i++;
            if (html[i] is '\n' or '\r') starts.Add(i + 1);
        }
        return starts;
    }

    static (int Line, int Col) LineCol(List<int> lineStarts, int offset)
    {
        var k = lineStarts.BinarySearch(offset);
        if (k < 0) k = ~k - 1;
        return (k + 1, offset - lineStarts[k] + 1);
    }

    /// <summary>Line and column of a source offset (check.mjs:1849-1858).</summary>
    public static (int Line, int Col) Locate(string html, int offset) => LineCol(LineStarts(html), offset);

    /// <summary>toAsciiLower (check.mjs:1462): A-Z only.</summary>
    public static string AsciiLower(string? value) => string.Create((value ?? "").Length, value ?? "", (span, s) =>
    {
        for (var i = 0; i < s.Length; i++) span[i] = s[i] is >= 'A' and <= 'Z' ? (char)(s[i] | 0x20) : s[i];
    });
}
