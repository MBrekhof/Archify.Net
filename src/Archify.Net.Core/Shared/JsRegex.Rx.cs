using System.Text;
using System.Text.RegularExpressions;

namespace Archify.Net;

// Rx: a JS regex literal WITHOUT the u flag as a .NET Regex (Translate, beside it, is the u-flag one for schema patterns).
// Hoisted from ArtifactChecker (PORT-020): SvgTags and Arrowhead use it too.
public static partial class JsRegex
{
    // JS \s: WhiteSpace + LineTerminator (TAB VT FF SP NBSP ZWNBSP, Zs, LF CR LS PS). .NET ECMAScript \s is ASCII only.
    // Built from code points so the source stays ASCII; declared before every Rx() field (static initializers run in order).
    internal static readonly string JsSpace = @"\t\n\v\f\r " + new string([(char)0xA0, (char)0x1680, (char)0x2000, '-', (char)0x200A,
        (char)0x2028, (char)0x2029, (char)0x202F, (char)0x205F, (char)0x3000, (char)0xFEFF]);

    // `ignoreCase` is JS /i without the u flag: it folds by toUpperCase and never maps a non-ASCII character onto ASCII.
    // .NET IgnoreCase folds U+212A KELVIN SIGN onto k (and U+0130/U+0131 onto i), so it is never used: every ASCII letter
    // is spelled in both cases instead, [kK] outside a class and each letter/range's other case appended inside one.
    public static Regex Rx(string js, bool ignoreCase = false)
    {
        var sb = new StringBuilder(js.Length * 2);
        for (var i = 0; i < js.Length; i++)
        {
            var c = js[i];
            if (c == '\\')
            {
                var n = js[i + 1];
                sb.Append(n switch { 's' => "[" + JsSpace + "]", 'S' => "[^" + JsSpace + "]", _ => new string([c, n]) });
                i++;
                continue;
            }
            if (c == '[')
            {
                var end = i + 1;
                while (js[end] != ']') end += js[end] == '\\' ? 2 : 1;
                sb.Append(TranslateClass(js[(i + 1)..end], ignoreCase));
                i = end;
                continue;
            }
            if (c == '$') sb.Append(@"\z");
            else if (ignoreCase && char.IsAsciiLetter(c)) sb.Append('[').Append(char.ToUpperInvariant(c)).Append(char.ToLowerInvariant(c)).Append(']');
            else sb.Append(c);
        }
        return new Regex(sb.ToString(), RegexOptions.ECMAScript | RegexOptions.CultureInvariant);
    }

    // One JS character class body (between the brackets). A lone '-' is escaped so the folded ranges appended at the end
    // can never join a preceding literal into a range.
    static string TranslateClass(string body, bool ignoreCase)
    {
        var sb = new StringBuilder("[");
        var folded = new StringBuilder();
        var i = 0;
        if (body.StartsWith('^')) { sb.Append('^'); i = 1; }
        while (i < body.Length)
        {
            if (body[i] == '\\')
            {
                sb.Append(body[i + 1] == 's' ? JsSpace : body.Substring(i, 2));
                i += 2;
                continue;
            }
            var lo = body[i];
            var hi = lo;
            if (i + 2 < body.Length && body[i + 1] == '-' && body[i + 2] != '\\') { hi = body[i + 2]; sb.Append(lo).Append('-').Append(hi); i += 3; }
            else { sb.Append(lo == '-' ? @"\-" : new string(lo, 1)); i++; }
            if (!ignoreCase) continue;
            Fold('a', 'z', 'A' - 'a');
            Fold('A', 'Z', 'a' - 'A');

            void Fold(char from, char to, int shift)
            {
                var a = Math.Max(lo, from);
                var b = Math.Min(hi, to);
                if (a <= b) folded.Append((char)(a + shift)).Append('-').Append((char)(b + shift));
            }
        }
        return sb.Append(folded).Append(']').ToString();
    }
}
