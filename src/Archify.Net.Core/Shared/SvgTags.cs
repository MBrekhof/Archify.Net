using System.Text.RegularExpressions;

namespace Archify.Net;

// One open element on the way to a tag: `{ name, tag, viewport, parent }` (svgTagsWithViewports).
public sealed record SvgTagContext(string Name, string Tag, double[] Viewport, SvgTagContext? Parent);

// The part of svg-tags.mjs (v3.3.5) that arrowhead.mjs and the checker import: lines 1-108, 121-128, 218-252, 859-905.
// C11 not ported: walkHtmlTags and its tag sets (contrived input, PORT-029 decision 5); firstHtmlAttrSpan and
// isShadowHostTag wait for the explainer card (C12).
public static class SvgTags
{
    // Consume comments and CDATA as whole tokens, including any tag-like prose.
    // A quote opens a quoted attribute value only right after '='; a quote in
    // an unquoted value (for example data-note=it's) is literal text.
    public static readonly Regex SvgTagToken = JsRegex.Rx(@"<!--[\s\S]*?(?:-->|$)|<!\[CDATA\[[\s\S]*?(?:\]\]>|$)|<(\/?)([A-Za-z][\w:-]*)(?=[\s/>])(?:=\s*""[^""]*""|=\s*'[^']*'|[^>""']|[""'])*>");

    static readonly Regex SvgAttribute = JsRegex.Rx(@"([^ \t\n\f\r/>][^ \t\n\f\r/=>]*)(?:[ \t\n\f\r]*=[ \t\n\f\r]*(?:""([^""]*)""|'([^']*)'|([^ \t\n\f\r>]*)))?");
    const string SvgNumber = @"[+-]?(?:\d+\.?\d*|\.\d+)(?:e[+-]?\d+)?";
    static readonly Regex SvgNumberToken = JsRegex.Rx($"^{SvgNumber}$", true);
    static readonly Regex SvgLength = JsRegex.Rx($@"^\s*({SvgNumber})([a-z%]*)\s*$", true);
    static readonly Regex TagHead = JsRegex.Rx(@"^<\/?[A-Za-z][^ \t\n\f\r/>]*");
    static readonly Regex NumericReference = JsRegex.Rx(@"&#(?:x([0-9a-f]+)|([0-9]+));?", true);
    static readonly Regex NumberListEdges = JsRegex.Rx(@"^[ \t\r\n]+|[ \t\r\n]+$");
    static readonly Regex NumberListSeparator = JsRegex.Rx(@"[ \t\r\n]*,[ \t\r\n]*|[ \t\r\n]+");
    static readonly Dictionary<string, double> AbsoluteLengthScales = new(StringComparer.Ordinal)
    {
        [""] = 1, ["px"] = 1, ["in"] = 96, ["cm"] = 96 / 2.54, ["mm"] = 96 / 25.4,
        ["q"] = 96 / 101.6, ["pt"] = 96.0 / 72, ["pc"] = 16,
    };

    static readonly HashSet<string> NumericAttrs =
    [
        "x", "y", "x1", "y1", "x2", "y2", "dx", "dy", "cx", "cy", "r", "rx", "ry", "fx", "fy",
        "fr", "width", "height", "d", "points", "pathlength", "transform", "viewbox", "offset",
        "opacity", "fill-opacity", "flood-opacity", "stop-opacity", "stroke-opacity", "font-size",
        "font-size-adjust", "font-weight", "letter-spacing", "word-spacing", "kerning", "stroke-width",
        "stroke-dasharray", "stroke-dashoffset", "stroke-miterlimit", "textlength", "startoffset",
        "rotate", "markerwidth", "markerheight", "refx", "refy", "orient", "patterntransform",
        "gradienttransform", "filterres", "stddeviation", "basefrequency", "numoctaves", "seed",
        "surfacescale", "diffuseconstant", "specularconstant", "specularexponent",
        "limitingconeangle", "azimuth", "elevation", "pointsatx", "pointsaty", "pointsatz",
        "kernelmatrix", "order", "divisor", "bias", "targetx", "targety", "kernelunitlength",
        "scale", "radius", "k1", "k2", "k3", "k4", "tablevalues", "slope", "intercept",
        "amplitude", "exponent",
    ];
    static readonly Dictionary<string, HashSet<string>> ElementNumericAttrs = new()
    {
        ["fecolormatrix"] = ["values"],
        ["fepointlight"] = ["z"],
        ["fespotlight"] = ["z"],
    };

    public static bool IsNumericSvgAttribute(string element, string name) =>
        NumericAttrs.Contains(name) || (ElementNumericAttrs.TryGetValue(element, out var extra) && extra.Contains(name));

    static readonly Regex SvgNumbers = JsRegex.Rx(SvgNumber, true);
    static readonly Regex NonFiniteText = JsRegex.Rx("NaN|Infinity|undefined");

    // A path command can touch its operand (e.g. MNaN). Also reject numeric overflow.
    public static bool HasNonFiniteSvgNumber(string value) => NonFiniteText.IsMatch(value)
        || SvgNumbers.Matches(value).Any(token => !double.IsFinite(double.Parse(token.Value, System.Globalization.CultureInfo.InvariantCulture)));

    static bool IsTagSpace(char ch) => ch is ' ' or '\t' or '\n' or '\f' or '\r';

    // A '/' that ends an unquoted attribute value (for example data-note=value/>)
    // is value text per HTML, not the self-closing flag: parse5 keeps it, and the
    // finite_svg tests document x1="NaN/" for <line x1=NaN/>. A quote inside an
    // unquoted value is literal text too (data-note=it's/>), so a strip-the-quoted-
    // spans shortcut misreads that '/' as the flag. Walk the token with the same
    // value tracking as extractSvgBlocks: the flag is only a '/' that sits outside
    // every attribute value, immediately before the '>'.
    public static bool IsSelfClosingTag(string token)
    {
        char? quote = null;
        var value = 'n';   // n: none | a: in attribute name | w: whitespace after a name | p: just after '=' | u: unquoted value
        var slash = false; // the previous char was a '/' outside any attribute value
        for (var k = 1; k < token.Length; k += 1)
        {
            var ch = token[k];
            if (quote is not null)
            {
                if (ch == quote) { quote = null; value = 'n'; }
                slash = false;
            }
            else if (ch == '>')
            {
                return slash;
            }
            else if (value == 'a')
            {
                if (ch == '=') value = 'p';
                // Whitespace after a name does not end the attribute: a following '='
                // still belongs to it (data-note = "a/>b"). A '/' here can be the
                // self-closing flag when it terminates the tag name (<svg/>): only a
                // '/' immediately before '>' sets the flag, so remember it instead of
                // clearing it.
                else if (IsTagSpace(ch)) value = 'w';
                else if (ch == '/') value = 'n';
                slash = ch == '/';
            }
            else if (value == 'w')
            {
                if (ch == '=') value = 'p';
                else if (ch == '/') value = 'n';
                else if (!IsTagSpace(ch)) value = 'a';
                slash = ch == '/';
            }
            else if (value == 'p')
            {
                if (ch is '"' or '\'') quote = ch;
                else if (!IsTagSpace(ch)) value = 'u';
                slash = false;
            }
            else if (value == 'u')
            {
                if (IsTagSpace(ch)) value = 'n';
                slash = false;
            }
            else
            {
                if (ch == '=') value = 'a';
                else if (!IsTagSpace(ch) && ch != '/') value = 'a';
                slash = ch == '/';
            }
        }
        return false;
    }

    // [name, value]: value is null for a valueless attribute. Legacy callers also pass the attribute text alone.
    static IEnumerable<(string Name, string? Value)> AttrEntries(string tag)
    {
        var start = TagHead.Match(tag) is { Success: true } head ? head.Length : 0;
        for (var match = SvgAttribute.Match(tag, start); match.Success; match = match.NextMatch())
        {
            yield return (match.Groups[1].Value,
                match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Success ? match.Groups[3].Value : match.Groups[4].Success ? match.Groups[4].Value : null);
        }
    }

    // parseAttrs (svg-tags.mjs:80-93): valueless attributes dropped, the last duplicate wins, names as authored. Lookup only.
    public static Dictionary<string, string> ParseAttrs(string tag)
    {
        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in AttrEntries(tag)) if (value is not null) attrs[name] = value;
        return attrs;
    }

    // endOfTag (svg-tags.mjs:218-252): consume a tag from `from` (just past its name scan) through its '>', with the value
    // tracking of IsSelfClosingTag. The index of the '>', or -1 when the tag never terminates.
    public static int EndOfTag(string source, int from)
    {
        char? quote = null;
        var value = 'n';   // n: none | a: in attribute name | w: whitespace after a name | p: just after '=' | u: unquoted value
        for (var k = from; k < source.Length; k += 1)
        {
            var ch = source[k];
            if (quote is not null) { if (ch == quote) { quote = null; value = 'n'; } }
            else if (ch == '>') return k;
            else if (value == 'a') { if (ch == '=') value = 'p'; else if (IsTagSpace(ch)) value = 'w'; else if (ch == '/') value = 'n'; }
            else if (value == 'w') { if (ch == '=') value = 'p'; else if (ch == '/') value = 'n'; else if (!IsTagSpace(ch)) value = 'a'; }
            else if (value == 'p') { if (ch is '"' or '\'') quote = ch; else if (!IsTagSpace(ch)) value = 'u'; }
            else if (value == 'u') { if (IsTagSpace(ch)) value = 'n'; }
            else if (ch == '=' || (!IsTagSpace(ch) && ch != '/')) value = 'a';
        }
        return -1;
    }

    // [key, value, name]: HTML keeps the first spelling of each name, including valueless attributes (value ''). Only A-Z
    // is lowercased.
    public static IEnumerable<(string Key, string Value, string Name)> HtmlSvgAttrEntries(string tag)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, value) in AttrEntries(tag))
        {
            var key = string.Create(name.Length, name, (span, source) =>
            {
                for (var i = 0; i < source.Length; i++) span[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] | 0x20) : source[i];
            });
            if (!seen.Add(key)) continue;
            yield return (key, value ?? "", name);
        }
    }

    public static Dictionary<string, string> ParseHtmlSvgAttrs(string tag) =>
        HtmlSvgAttrEntries(tag).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

    static readonly string Replacement = new((char)0xFFFD, 1);

    public static string DecodeNumericReferences(string value) =>
        // Decode once so callers can retain the raw attribute for diagnostic evidence.
        NumericReference.Replace(value, match =>
        {
            var hex = match.Groups[1];
            var digits = hex.Success ? hex.Value : match.Groups[2].Value;
            var radix = hex.Success ? 16 : 10;
            double point = 0;   // Number.parseInt: comparisons below only need the magnitude
            foreach (var c in digits) point = point * radix + (c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10);
            return point > 0 && point <= 0x10ffff && !(point >= 0xd800 && point <= 0xdfff) ? char.ConvertFromUtf32((int)point) : Replacement;
        });

    // `value === undefined` is null here.
    public static double[]? ParseSvgNumberList(string? value)
    {
        if (value is null) return null;
        var tokens = NumberListSeparator.Split(NumberListEdges.Replace(DecodeNumericReferences(value), ""));
        if (!tokens.All(SvgNumberToken.IsMatch)) return null;
        var numbers = tokens.Select(Js.ToNumber).ToArray();
        return numbers.All(double.IsFinite) ? numbers : null;
    }

    public static double ParseSvgLength(string? value, double percentageBasis = double.NaN)
    {
        if (value is null) return double.NaN;
        var match = SvgLength.Match(DecodeNumericReferences(value));
        if (!match.Success) return double.NaN;
        var (amount, unit) = (match.Groups[1].Value, match.Groups[2].Value);
        var number = Js.ToNumber(amount);
        // A unit the map does not hold (`em`) is `undefined` upstream: the product is NaN.
        var length = unit == "%" ? number / 100 * percentageBasis
            : AbsoluteLengthScales.TryGetValue(unit.ToLowerInvariant(), out var scale) ? number * scale : double.NaN;
        return double.IsFinite(length) ? length : double.NaN;
    }

    static readonly double[] UnknownViewport = [double.NaN, double.NaN];

    // Every token that is not an <svg> tag, with the viewport of the nearest open <svg> and the open-element chain.
    public static IEnumerable<(Match Token, double[] Viewport, SvgTagContext? Parent)> SvgTagsWithViewports(string fragment)
    {
        SvgTagContext? parent = null;
        for (var token = SvgTagToken.Match(fragment); token.Success; token = token.NextMatch())
        {
            var tag = token.Value;
            var closing = token.Groups[1].Value.Length > 0;
            var name = token.Groups[2].Success ? token.Groups[2].Value.ToLowerInvariant() : null;   // ASCII by the token's own class
            var viewport = parent?.Viewport ?? UnknownViewport;
            if (name != "svg") yield return (token, viewport, parent);
            if (name is null || (parent is null && name != "svg")) continue;
            if (closing)
            {
                var opened = parent;
                while (opened is not null && opened.Name != name) opened = opened.Parent;
                if (opened is not null) parent = opened.Parent;
                continue;
            }
            if (IsSelfClosingTag(tag)) continue;
            if (name == "svg")
            {
                var attrs = ParseHtmlSvgAttrs(tag);
                var viewBox = ParseSvgNumberList(attrs.GetValueOrDefault("viewbox"));
                double[] size = viewBox is { Length: 4 } ? [viewBox[2], viewBox[3]] :
                [
                    ParseSvgLength(attrs.GetValueOrDefault("width") ?? "100%", viewport[0]),
                    ParseSvgLength(attrs.GetValueOrDefault("height") ?? "100%", viewport[1]),
                ];
                viewport = [.. size.Select(length => length > 0 ? length : double.NaN)];
            }
            parent = new(name, tag, viewport, parent);
        }
    }
}
