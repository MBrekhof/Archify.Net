using AngleSharp.Html.Parser;

namespace Archify.Net;

// explainer/check.mjs:20-34 (v3.3.5): character references decoded by the HTML parser, as upstream runs parse5 on a
// one-element fragment. AngleSharp follows the same WHATWG tokenizer and named-reference table (PORT-028 spike).
public static class HtmlFragments
{
    static readonly HtmlParser Parser = new();

    public static string DecodeHtmlAttr(string value)
    {
        if (!value.Contains('&')) return value;
        var doc = Parser.ParseDocument($"<!doctype html><meta content=\"{value.Replace("\"", "&#34;")}\">");
        return doc.Head!.Children[0].Attributes[0]!.Value;
    }

    public static string DecodeHtmlText(string value)
    {
        if (!value.Contains('&')) return value;
        var doc = Parser.ParseDocument($"<!doctype html><div>{value.Replace("<", "&lt;")}</div>");
        // The div holds text nodes only: every '<' was escaped.
        return doc.Body!.FirstChild!.TextContent;
    }
}
