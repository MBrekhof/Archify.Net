using System.Text.Json.Nodes;

namespace Archify.Net;

// edgeCaptionBox's result: the label rect, its anchor, the wrapped lines (null for one line) and, in the spacious form, their leading.
public sealed record EdgeCaption(Rect Rect, double Lx, double Ly, IReadOnlyList<string>? Parts, double? Leading = null);

// wrapped-lines.mjs (v3.5.0), whole. The two sticky regexes use \p{Script=…}, which .NET lacks: AtomEnd and IdentifierStart are
// scanners over code points. `words` (upstream: an Intl.Segmenter argument, always the same one) is a flag here.
public static class WrappedLines
{
    static (int Cp, int Length) At(string s, int i) =>
        char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? (char.ConvertToUtf32(s[i], s[i + 1]), 2) : (s[i], 1);

    static bool AsciiDigit(char c) => c is >= '0' and <= '9';

    // (?![breakable\ufe0f\u20e3])[-\w\p{L}\p{M}\p{Nd}\u200c\u200d]: keep words, identifiers, flags and counts whole. East and Southeast
    // Asian scripts may break inside a run: like any other character, they stay at grapheme boundaries.
    static bool IsWordChar(int cp) => cp < 0x80
        ? cp == '-' || cp == '_' || char.IsAsciiLetterOrDigit((char)cp)
        : cp is not (0xFE0F or 0x20E3) && !Js.IsHan(cp) && !Js.IsUnspacedScript(cp)
            && (cp is 0x200C or 0x200D || Js.IsLetter(cp) || Js.IsMark(cp) || Js.IsDecimalDigit(cp));

    static int WordEnd(string s, int i)
    {
        while (i < s.Length && At(s, i) is var (cp, length) && IsWordChar(cp)) i += length;
        return i;
    }

    static int SpaceEnd(string s, int i)
    {
        while (i < s.Length && Js.IsSpace(s[i])) i++;
        return i;
    }

    static int DigitEnd(string s, int i)
    {
        while (i < s.Length && AsciiDigit(s[i])) i++;
        return i;
    }

    // The sticky `atom`: \d+(?:\.\d+)?\s*\p{Script=Han}|word(?:[./:'’]word)*|\s+ — its end, or -1 when nothing matches at i.
    static int AtomEnd(string s, int i)
    {
        if (i >= s.Length) return -1;
        var number = DigitEnd(s, i);
        if (number > i)
        {
            if (number < s.Length && s[number] == '.' && DigitEnd(s, number + 1) is var fraction && fraction > number + 1) number = fraction;
            var han = SpaceEnd(s, number);
            if (han < s.Length && At(s, han) is var (cp, length) && Js.IsHan(cp)) return han + length;
        }
        var end = WordEnd(s, i);
        if (end > i)
        {
            while (end < s.Length && s[end] is '.' or '/' or ':' or '\'' or '’' && WordEnd(s, end + 1) is var next && next > end + 1) end = next;
            return end;
        }
        var spaces = SpaceEnd(s, i);
        return spaces > i ? spaces : -1;
    }

    // The sticky `pathPrefix`: (?:\.{0,2}\/|\.)(?=[-_\p{L}\p{Nd}]). When wrapping mixed-script titles, keep /api, ./file and .config
    // together and allow their leading punctuation at the start of a line.
    static int IdentifierStart(string s, int index)
    {
        var dots = index;
        while (dots < s.Length && dots < index + 2 && s[dots] == '.') dots++;
        var end = dots < s.Length && s[dots] == '/' ? dots + 1 : dots > index ? index + 1 : index;
        if (end == index || end >= s.Length) return index;
        var (cp, _) = At(s, end);
        return cp is '-' or '_' || Js.IsLetter(cp) || Js.IsDecimalDigit(cp) ? end : index;
    }

    // The part of a segmentation that holds each index.
    static (int Start, int End)[] Containing(string text, IEnumerable<string> segments)
    {
        var at = new (int, int)[text.Length];
        var start = 0;
        foreach (var segment in segments)
        {
            for (var k = start; k < start + segment.Length; k++) at[k] = (start, start + segment.Length);
            start += segment.Length;
        }
        return at;
    }

    // token.split(/(?=\/)|(?<=[._-])|(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])/u): never at 0 or at the end.
    static List<string> Pieces(string token)
    {
        var pieces = new List<string>();
        var start = 0;
        for (var k = 1; k < token.Length; k++)
        {
            var (before, after) = (token[k - 1], token[k]);
            if (after != '/' && before is not ('.' or '_' or '-')
                && !((char.IsAsciiLetterLower(before) || AsciiDigit(before)) && char.IsAsciiLetterUpper(after))
                && !(char.IsAsciiLetterUpper(before) && char.IsAsciiLetterUpper(after) && k + 1 < token.Length && char.IsAsciiLetterLower(token[k + 1]))) continue;
            pieces.Add(token[start..k]);
            start = k;
        }
        pieces.Add(token[start..]);
        return pieces;
    }

    static List<string> Tokens(string text, double limit, Func<string, double> measure, bool words, bool hasHan)
    {
        var parts = new List<string>();
        var graphemes = Containing(text, Js.Graphemes(text));
        var boundaries = words ? Containing(text, Js.WordBreaks(text)) : null;
        for (var i = 0; i < text.Length;)
        {
            var match = AtomEnd(text, words || hasHan ? IdentifierStart(text, i) : i);
            // Identifiers and counts take precedence over dictionary boundaries.
            // An oversized word still falls back to complete graphemes below.
            var end = match > 0 ? graphemes[match - 1].End : (boundaries ?? graphemes)[i].End;
            var token = text[i..end];
            if (measure(token) <= limit) parts.Add(token);
            else
            {
                var components = new List<string>();
                var start = i;
                foreach (var piece in Pieces(token))
                {
                    // A mark after a separator stays with it: cut only between graphemes.
                    if (components.Count == 0 || graphemes[start].Start == start) components.Add(piece);
                    else components[^1] += piece;
                    start += piece.Length;
                }
                foreach (var part in components)
                {
                    if (measure(part) <= limit) parts.Add(part);
                    // A leading slash may be the only thing that does not fit.
                    else if (part.StartsWith('/') && IdentifierStart(part, 0) > 0 && measure(part[1..]) <= limit) parts.AddRange(["/", part[1..]]);
                    else parts.AddRange(Js.Graphemes(part));
                }
            }
            i = end;
        }
        return parts;
    }

    static char? FirstInk(string s) => SpaceEnd(s, 0) is var i && i < s.Length ? s[i] : null;
    static char? LastInk(string s) => Js.TrimEnd(s) is { Length: > 0 } trimmed ? trimmed[^1] : null;
    static bool StartsHan(string s) => s.Length > 0 && Js.IsHan(At(s, 0).Cp);
    static bool OneHan(string s) => StartsHan(s) && At(s, 0).Length == s.Length;
    static bool EndsHan(string s) => s.Length > 0 && Js.IsHan(At(s, s.Length > 1 && char.IsSurrogatePair(s[^2], s[^1]) ? s.Length - 2 : s.Length - 1).Cp);
    static bool In(string set, char? c) => c is { } value && set.Contains(value);

    // Minimize raggedness while preserving every separator for copy and export.
    // Bound the search on long prose, using the same atoms for greedy wrapping.
    static List<string> Balance(string text, double limit, Func<string, double> measure, bool words = false)
    {
        if (text.Length == 0) return [];
        if (measure(text) <= limit) return [text];
        var hasHan = Js.HasHan(text);
        var parts = Tokens(text, limit, measure, words, hasHan);
        if (text.Length > 480)
        {
            var greedy = new List<string>();
            var current = "";
            foreach (var part in parts)
            {
                if (current.Length > 0 && measure(current + part) > limit)
                {
                    greedy.Add(current);
                    current = "";
                }
                current += part;
            }
            return [.. greedy, current];
        }

        var costs = new double[parts.Count + 1];
        var previous = new int[parts.Count + 1];
        // Dictionary breaks are preferences here. A tight row can still
        // split a compound without forcing a fitting identifier to break.
        HashSet<int>? breaks = null;
        if (hasHan && !words)
        {
            breaks = [];
            var index = 0;
            foreach (var segment in Js.WordBreaks(text)) { breaks.Add(index); index += segment.Length; }
        }
        var offset = 0;
        for (var end = 1; end <= parts.Count; end++)
        {
            offset += parts[end - 1].Length;
            var line = "";
            costs[end] = double.PositiveInfinity;
            for (var i = end - 1; i >= 0; i--)
            {
                line = parts[i] + line;
                var width = measure(line);
                if (width > limit && i < end - 1) break;
                var (first, last) = (FirstInk(line), LastInk(line));
                var orphan = (In("。，、；：·•,.;:)）]】*/", first) && IdentifierStart(line, 0) == 0)
                    || In("(（【[", last)
                    || (words && (In("！？!?》」』", first) || In("《「『", last)));
                var insideHan = i > 0 && EndsHan(parts[i - 1]) && StartsHan(line);
                // ICU can return individual characters for unfamiliar compounds.
                // Prefer a known word boundary over splitting two such characters.
                var uncertain = words && insideHan && OneHan(parts[i - 1]) && OneHan(parts[i]);
                var split = insideHan && ((breaks is not null && !breaks.Contains(offset - line.Length))
                    || !StartsHan(line[At(line, 0).Length..]));
                var penalty = orphan ? 8 : split ? 2 : Js.IsSpace(line[0]) || uncertain ? 1 : insideHan ? 0.5 : 0;
                var cost = costs[i] + 3 + penalty + JsMath.Pow(1 - width / limit, 2);
                if (cost < costs[end])
                {
                    costs[end] = cost;
                    previous[end] = i;
                }
            }
        }
        var lines = new List<string>();
        for (var i = parts.Count; i > 0; i = previous[i]) lines.Add(string.Concat(parts[previous[i]..i]));
        lines.Reverse();
        return lines;
    }

    static double Units(string text) => Utils.TextUnits(text);

    public static List<string> BalancedLines(string text, double width, double font, bool words = false) =>
        Balance(text, width, line => TextFit.CardTextWidth(line, font), words);

    // Widen the station only when four complete lines cannot hold the caption.
    public static List<string> StationLines(string text, double preferredUnits = 16)
    {
        var units = Math.Max(preferredUnits, Math.Ceiling(Units(text) / 4));
        for (; ; )
        {
            var lines = Balance(text, units, Units);
            if (lines.Count <= 4) return lines;
            units += Math.Max(1, Math.Floor(units / 16));
        }
    }

    // Architecture and workflow share the same single-line station. Keep its
    // baseline as the edit anchor and grow long captions equally above and below.
    public static EdgeCaption EdgeCaptionBox(JsonObject edge, Pt anchor, bool wrap = true, bool spacious = false, double wrapUnits = 48, double preferredUnits = 20)
    {
        var (lx, ly) = anchor;
        var label = edge.Str("label") ?? "";
        var units = Units(label);
        // Preserve the routing width of a single unbroken identifier.
        var parts = wrap && units > wrapUnits && (Js.HasHan(label) || label.Any(c => Js.IsSpace(c))) ? StationLines(label, preferredUnits) : null;
        var longest = parts?.Max(part => Units(spacious ? Js.Trim(part) : part)) ?? units;
        var marked = ChangeMarks.ChangeEdgeLabelExtraWidth(edge);
        if (spacious)
        {
            const double leading = 15;
            var spaciousWidth = Math.Max(44, Math.Ceiling(longest * 5.6 + 18)) + marked;
            var height = 22 + (parts is null ? 0 : (parts.Count - 1) * leading);
            return new(new(lx - spaciousWidth / 2, ly - height / 2 - 3, spaciousWidth, height), lx, ly, parts, parts is null ? null : leading);
        }
        var width = Math.Max(30, longest * 4.8 + 10) + marked;
        double extra = parts is null ? 0 : (parts.Count - 1) * 11;
        return new(new(lx - width / 2, ly - 10 - extra / 2, width, 14 + extra), lx, ly, parts);
    }

    public static string EdgeCaptionText(JsonObject edge, EdgeCaption box, double leading = 11)
    {
        var prefix = ChangeMarks.RenderChangeEdgePrefix(edge);
        if (box.Parts is not { } parts) return prefix + Utils.Esc(edge.Str("label"));
        return string.Concat(parts.Select((part, i) =>
            $"<tspan x=\"{Js.Num(box.Lx)}\" dy=\"{Js.Num(i > 0 ? leading : -(parts.Count - 1) * leading / 2)}\">{(i > 0 ? "" : prefix)}{Utils.Esc(part)}</tspan>"));
    }

    // Keep fixed-width captions within the available rows. If balanced word
    // breaks do not fit, try the same text at grapheme boundaries before
    // returning the intact line for the caller's overflow check.
    public static List<string> IdentifierLines(string? text, double units, int maxLines = 3)
    {
        if (string.IsNullOrEmpty(text)) return [];
        if (Units(text) > units * maxLines) return [text];
        var lines = Balance(text, units, Units);
        if (lines.Count <= maxLines) return lines;
        var compact = new List<string>();
        var line = "";
        foreach (var segment in Js.Graphemes(text))
        {
            if (line.Length > 0 && Units(line + segment) > units)
            {
                compact.Add(line);
                line = "";
            }
            line += segment;
        }
        return compact.Count < maxLines ? [.. compact, line] : [text];
    }

    // Keep the change prefix in the first positioned span, so centering a
    // wrapped caption cannot paint the marker on top of its first line.
    public static string LineSpans(IReadOnlyList<string> lines, double x, double leading, string prefix = "") => lines.Count <= 1
        ? prefix + Utils.Esc(lines.Count > 0 ? lines[0] : "")
        : string.Concat(lines.Select((line, i) =>
            $"<tspan x=\"{Js.Num(x)}\" dy=\"{Js.Num(i > 0 ? leading : 0)}\">{(i > 0 ? "" : prefix)}{Utils.Esc(line)}</tspan>"));
}
