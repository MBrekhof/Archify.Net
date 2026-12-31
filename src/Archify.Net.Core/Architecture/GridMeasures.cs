using System.Text.Json.Nodes;

namespace Archify.Net;

// A caption measured for the shaft it sits on: `{ parts, width, height }` (gridStation, layered-text's labelStation).
public sealed record CaptionStation(IReadOnlyList<string> Parts, double Width, double Height);

// `stationGaps` / `gridStationGaps`.
sealed record StationGaps(double Start, double Tip, double Border, double VerticalStart, double VerticalTip);

// grid-metrics.mjs at v3.5.0: card and caption sizes of an adaptive grid. gridBoundaryInsets is in ArchitectureBoundaries.cs;
// cardHeight comes with the layered text (PORT-059).
static class GridMeasures
{
    public static readonly StationGaps StationGaps = new(12, 20, 8, 10, 18);
    public static readonly StationGaps GridStationGaps = new(10, 16, 6, 8, 15);
    // Wrap at the ordinary gap. Allow an indivisible path segment up to
    // one extra departure inset before asking the router for a detour.
    const double PreferredGapX = 108;
    public const double MaxGapX = PreferredGapX + 14;
    public const double GridMargin = 40;
    public const double GridTopMargin = 20;

    // A CJK/fullwidth character takes a full em, Latin/accented/narrow glyphs
    // about 0.62em, and combining marks or variation selectors add no width.
    // Reserve the icon column once, independently of the number of text rows.
    static double Advance(string? text, double font)
    {
        double em = 0;
        foreach (var ch in Js.CodePoints(text ?? ""))
        {
            var lone = ch.Length == 1 && char.IsSurrogate(ch[0]);
            if (!lone && TextFit.ZeroWidthOrMark(ch)) continue;
            em += !lone && Utils.IsFullwidth(char.ConvertToUtf32(ch, 0)) ? 1 : 0.62;
        }
        return em * font;
    }

    public static (double Width, double Height) GridCardSize(JsonObject c, bool dense, bool fourCol, bool compactRows)
    {
        var drilldown = c["href"].Truthy() || c.Arr("drilldowns") is { Count: > 0 };
        var (sublabel, tag) = (c["sublabel"].Truthy(), c["tag"].Truthy());
        var rich = sublabel || tag;
        // Rich adaptive-grid cards pair a 36px rounded-square icon tile with
        // an aligned single-line title + subtitle column (~74px horizontal chrome).
        double chrome = rich ? (dense ? (drilldown ? 80 : 66) : (drilldown ? 88 : 74)) : (drilldown ? 62 : 48);
        var subtitle = Advance(c.Str("sublabel"), dense ? 11 : 11.5);
        double richFloor = dense ? 192 : (fourCol ? 216 : 220);
        double subtitleCap = dense ? 198 : (fourCol ? 226 : 244);
        double maxWidth = fourCol ? 228 : 256;
        var width = new[]
        {
            rich ? richFloor : 120,
            Advance(c.Str("label"), 14) + (c["brand"].Truthy() ? chrome + 20 : chrome),
            Math.Min(subtitleCap, subtitle + chrome), subtitle / 2 + chrome,
            Advance(c.Str("tag"), 10) + chrome,
        }.Max();
        double baseSublabelH = compactRows ? 70 : 76;
        var height = tag ? (compactRows ? 80 : 86) : sublabel ? (drilldown ? baseSublabelH + 2 : baseSublabelH) : 60;
        return (Math.Min(Math.Ceiling(width), maxWidth), height);
    }

    static List<string> CaptionLines(string text, double budget)
    {
        var total = Advance(text, 11);
        if (total <= budget) return [text];
        var best = double.PositiveInfinity;
        var (cut, index) = (0, 0);
        double offset = 0;
        // Keep separators for copying. Prefer spaces, Chinese conjunctions, and
        // dictionary boundaries over a slash inside a path.
        foreach (var segment in Js.WordBreaks(text))
        {
            var (left, at) = (offset, index);
            offset += Advance(segment, 11);
            index += segment.Length;
            if (at == 0) continue;
            var (before, after) = (text[at - 1], text[at]);
            if (Js.IsSpace(after) || "。，、；：,.;:!?）)".Contains(after) || "/(（".Contains(before)) continue;
            if (IsTokenChar(before) && IsTokenChar(after)) continue;
            double penalty = Js.IsSpace(before) ? 0 : "与和或并及·".Contains(after) ? 4 : after == '/' ? budget : 20;
            var cost = Math.Max(left, total - left) + penalty;
            if (cost < best) (best, cut) = (cost, at);
        }
        return cut > 0 ? [text[..cut], text[cut..]] : [text];

        // /[-\w.]/
        static bool IsTokenChar(char ch) => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.';
    }

    public static CaptionStation GridStation(JsonObject edge, bool horizontal)
    {
        double prefix = edge["change"].Truthy() && edge.Str("change") != "unchanged" ? 12 : 0;
        var padding = 18 + prefix;
        var budget = horizontal ? PreferredGapX - 2 * GridStationGaps.Tip - padding + 10 : PreferredGapX - padding;
        var parts = CaptionLines(edge.Str("label")!, budget);
        double height = parts.Count > 1 ? 15 * parts.Count + 7 : 22;
        var width = Math.Max(2 * height, parts.Max(line => Math.Ceiling(Advance(line, 11.5)) + padding));
        return new(parts, width, height);
    }
}
