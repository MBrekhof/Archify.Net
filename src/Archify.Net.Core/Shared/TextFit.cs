using System.Text.Json.Nodes;

namespace Archify.Net;

// text-fit.mjs. Single-line node text fitting, shared by every renderer.
//
// Node text (`label`, `sublabel`, `tag`) renders as one <text> element with
// text-anchor="middle" and is never wrapped. Left unmeasured, an over-long
// value silently spills across its neighbours while validation still reports
// a clean receipt — the failure mode this module exists to close.
//
// Two halves, always used together:
//   - fittedNodeFontSize shrinks the text toward a legible minimum at render
//     time, so ordinary overruns simply get smaller instead of overlapping.
//   - minimumNodeTextWidth reports the width the text still needs once it has
//     shrunk as far as it may, so validation can reject what shrinking cannot
//     save.
//
// The geometry constants below are shared; the per-field `preferred` and
// `minimum` font sizes are not, because renderers set node text at different
// sizes (architecture sublabels are 9px, the rest are 7px).

// widthFactor: px of advance width per text unit, per px of font size.
// horizontalPadding: total px reserved inside the box so text never touches
// the border.
public static class NodeTextFit
{
    public const double WidthFactor = 0.6;
    public const double HorizontalPadding = 8;
}

public sealed record LabelRow(string Text, double Font, double Y);
public sealed record NodeLabelLayoutResult(double X, List<double> Ys, double SigilY, double SigilSize);

// A fitted text row of a node card (fitCardText plus its place in the card). Length is the SVG textLength when the text is squeezed.
public sealed record CardRow(string Text, double Font, double Limit, double Advance, double PreferredWidth, double? Length,
    double X = 0, double Y = 0, IReadOnlyList<string>? Parts = null, double Leading = 0);

public sealed record CardRows(CardRow Title, CardRow? Sublabel = null, CardRow? Tag = null, CardRow? Step = null)
{
    public IEnumerable<CardRow> All => new[] { Title, Sublabel, Tag, Step }.OfType<CardRow>();
}

public sealed record CardSigil(string? Icon, double BadgeSize, double X, double Y, bool TitleAnchor = false);
public sealed record CardFonts(double LabelPreferred, double LabelMinimum, double SublabelPreferred, double SublabelMinimum, double TagPreferred, double TagMinimum,
    double Step = double.NaN);
public sealed record CardLineLayout(bool Compact, int Lines, double Scale, IReadOnlyList<double> Baselines, bool Fits);
public sealed record CardLayout(CardRows Rows, CardSigil Sigil, int Lines, bool Fits, JsonArray Drilldowns, double DrilldownOffset, double TopInset, double SecondaryInset);

public static class TextFit
{
    // Largest font size at or below `preferred` that fits `text` inside `width`,
    // floored at `minimum` — below that the text is no longer legible and the
    // caller should be reporting a problem instead.
    public static double FittedNodeFontSize(string? text, double width, double preferred, double minimum)
    {
        var units = Math.Max(1, Utils.TextUnits(text));
        var available = Math.Max(1, width - NodeTextFit.HorizontalPadding);
        var fitted = Math.Min(preferred, available / (units * NodeTextFit.WidthFactor));
        return Math.Max(minimum, Math.Floor(fitted * 10) / 10);
    }

    // Width `text` occupies at its legible minimum. Compare against
    // `width - nodeTextFit.horizontalPadding` to decide whether shrink-to-fit can
    // rescue it.
    public static double MinimumNodeTextWidth(string? text, double minimum) => Utils.TextUnits(text) * minimum * NodeTextFit.WidthFactor;

    // Available text width inside a box of `width`.
    public static double AvailableNodeTextWidth(double width) => width - NodeTextFit.HorizontalPadding;

    // /[\u200B-\u200F\u2060\uFE00-\uFE0F\uFEFF]|\p{Mark}/u on one code point.
    internal static bool ZeroWidthOrMark(string ch)
    {
        var cp = char.ConvertToUtf32(ch, 0);
        return cp is (>= 0x200B and <= 0x200F) or 0x2060 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF || Js.IsMark(cp);
    }

    const string NarrowAscii = " \t:.,;!'|()[]{}-/\u00b7";

    // Lower bound on rendered proportional/CJK text advance so Showcase header
    // clipping checks never reject localized strings that fit in Chromium.
    public static double MinimumRenderedTextWidth(string? text, double fontSize, bool tabularDigits = false)
    {
        double em = 0;
        foreach (var ch in Js.CodePoints(text ?? ""))
        {
            if (!IsLoneSurrogate(ch) && ZeroWidthOrMark(ch)) continue;
            if (ch.Length == 1 && NarrowAscii.Contains(ch[0])) em += 0.24;
            else if (Utils.TextUnits(ch) == 2) em += 0.94;
            else if (ch.Length == 1 && ch[0] is >= '0' and <= '9') em += tabularDigits ? 0.52 : 0.48;
            else if (ch.Length == 1 && ch[0] is >= 'A' and <= 'Z') em += 0.54;
            else em += 0.44;
        }
        return em * fontSize;
    }

    // Realistic upper bound for proportional + 1em CJK headers (without textUnits'
    // 1.2em CJK inflation), used to size an axis repair that clears on retry.
    public static double ConservativeHeaderTextWidth(string? text, double fontSize, bool bold = false)
    {
        double em = 0;
        var weight = bold ? 1.04 : 1;
        foreach (var ch in Js.CodePoints(text ?? ""))
        {
            if (!IsLoneSurrogate(ch) && ZeroWidthOrMark(ch)) continue;
            em += Utils.TextUnits(ch) == 2 ? 1.02 : 0.6 * weight;
        }
        return em * fontSize;
    }

    static bool IsLoneSurrogate(string ch) => ch.Length == 1 && char.IsSurrogate(ch[0]);

    public const double CardTextInset = 8 + Utils.SigilBadgeSize + 6;
    static readonly (double[] Offsets, double Height, double Minimum)[] CardRowMetrics =
        [([], 0, 0), ([4], 22, 14), ([-4.5, 12], 38, 22), ([-12, 4.5, 18], 54, 32)];

    // Story can introduce a subtitle after the original card was rendered.
    // Keep its reflow and the original renderer on the same baselines.
    public static CardLineLayout CardLineLayout(double height, bool sublabel, bool tag)
    {
        // On short, fixed legacy boxes the two secondary fields share a baseline.
        var compact = height < CardRowMetrics[3].Minimum && sublabel && tag;
        var lines = compact ? 2 : 1 + (sublabel ? 1 : 0) + (tag ? 1 : 0);
        var metrics = CardRowMetrics[lines];
        var scale = Math.Min(1, height / metrics.Height);
        return new(compact, lines, scale, [.. metrics.Offsets.Select(offset => height / 2 + Js.Round(offset * scale * 10) / 10)], height >= metrics.Minimum);
    }

    // The v3.5.0 card layout (text-fit.mjs nodeLabelLayout). A title-anchored tile leaves the full next line available on tall cards.
    // Choose one column for all secondary rows, including the fine-detail tag.
    // `spaciousTile` is upstream's `true` (the 36px tile); `spaciousTileSize` its number form, with other thresholds and gaps.
    public static CardLayout NodeLabelLayout(JsonObject node, double width, double height, CardFonts fonts, bool alignRows = false, bool wrapTitle = false,
        string? icon = null, double? maxTileScale = null, JsonArray? drilldowns = null, bool spaciousTile = false, double? spaciousTileSize = null)
    {
        icon ??= node.Str("icon");
        drilldowns ??= SvgAttrs.ResolveNodeDrilldowns(node["drilldowns"], node["href"], node["label"]);
        static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;
        var (label, sublabel, tag, step) = (node.Str("label") ?? "", Text(node.Str("sublabel")), Text(node.Str("tag")), Text(node.Str("step")));
        var brand = node["brand"].Truthy();
        var (compact, lines, scale, baselines, fits) = CardLineLayout(height, sublabel is not null, tag is not null);
        var center = height / 2;
        double topInset = brand ? 26 : 0;
        double drilldownOffset = brand && height < 42 ? 20 : 0;
        var sized = spaciousTileSize is not null;
        var spaciousSize = spaciousTileSize ?? 36;
        var useSpaciousTile = (spaciousTile || sized) && icon != "none" && step is null
            && height >= (sized ? 60 : 68) && width >= (sized ? 144 : 176);
        var canStack = !useSpaciousTile && !alignRows && (sublabel ?? tag) is not null && height >= (sublabel is not null && tag is not null ? 56 : 52)
            && icon != "none" && step is null;
        var spaciousScale = spaciousSize / Utils.SigilBadgeSize;
        var tileScale = useSpaciousTile
            ? Math.Min(maxTileScale ?? spaciousScale, spaciousScale)
            : Math.Min(Math.Min(Math.Min(maxTileScale ?? 1, canStack ? 0.75 : 1), height / 46), Math.Max(0.25, (width - 16) / 76));
        var badgeSize = Js.Round(Utils.SigilBadgeSize * tileScale);
        var padding = useSpaciousTile ? (sized ? 10 : 12) : Math.Max(3, Js.Round(8 * tileScale));
        double tileGap = sized ? 8 : 12;
        var x = icon == "none" && step is null ? Math.Min(12, width / 6)
            : useSpaciousTile ? padding + badgeSize + tileGap
                : Math.Max(padding + badgeSize + 3, Js.Round(CardTextInset * tileScale));
        var sigil = new CardSigil(icon, badgeSize, padding + badgeSize / 6, center - badgeSize / 3);

        CardRow Row(string text, double preferred, double minimum, int index, bool isTag, double origin)
        {
            var y = useSpaciousTile && lines == 2
                ? center + (index == 0 ? -4.5 : 12.5)
                : baselines[index];
            var cap = Math.Max(minimum, preferred * scale);
            var top = y - cap * 1.1;
            // A detail-level change can re-centre the title or the title + context.
            var bottom = Math.Max(y, index == 0 ? center + 4 : center + 12) + cap * 0.35;
            var right = Math.Max(Math.Max(
                useSpaciousTile ? padding : Math.Min(padding, 6),
                index == 0 || top < 24 ? topInset : 0),
                drilldowns.Count > 0 && bottom > height - 19 ? 20 + drilldownOffset : 0);
            var available = Math.Max(1, width - right - origin);
            var paired = compact && index == 1;
            var limit = paired ? Math.Max(1, (available - 4) / 2) : available;
            var left = paired && isTag ? origin + limit + 4 : origin;
            return FitCardText(text, limit, cap, minimum) with { X = left, Y = y };
        }
        CardRows WithDetails(CardRows rows, double origin) => rows with
        {
            Sublabel = sublabel is null ? null : Row(sublabel, fonts.SublabelPreferred, fonts.SublabelMinimum, 1, false, origin),
            Tag = tag is null ? null : Row(tag, fonts.TagPreferred, fonts.TagMinimum, lines - 1, true, origin),
        };
        var rows = WithDetails(new(Row(label, fonts.LabelPreferred, fonts.LabelMinimum, 0, false, x)), x);
        if (canStack && (rows.Title.Length is not null || new[] { rows.Sublabel, rows.Tag }.Any(row => row is not null && row.PreferredWidth > row.Limit)))
        {
            rows = WithDetails(rows, padding);
            sigil = sigil with { TitleAnchor = true, Y = rows.Title.Y - 4 - badgeSize / 3 };
        }
        if (wrapTitle && canStack && sublabel is not null && tag is null && !node["change"].Truthy() && !brand && drilldowns.Count == 0
            && height >= 58 && rows.Title.Font < 9.5
            && TwoLineText(rows.Title, fonts.LabelPreferred, 10.5, 11.5) is { } wrapped)
            rows = rows with { Title = wrapped, Sublabel = rows.Sublabel! with { Y = center + 19 } };
        if (step is not null)
        {
            var ordinal = icon == "none";
            var size = ordinal ? fonts.LabelMinimum : fonts.Step;
            rows = rows with { Step = FitCardText(step, badgeSize, size, size) with { X = padding + (ordinal ? 4 : 0), Y = ordinal ? center + 3 : 14 } };
        }
        // A narrower card may reclaim the inset only if the rows still align
        // with the title here. Stacked rows already use the full width.
        var secondaryInset = canStack && !sigil.TitleAnchor ? x - padding : 0;
        return new(rows, sigil, lines, fits, drilldowns, drilldownOffset, topInset, secondaryInset);
    }

    // Use two whole words or phrases only if both fit without compression.
    // Keep the space in the first span so search, editing and export see
    // exactly the authored string. Bound the search even for very long labels.
    // ponytail: upstream's `breaks` argument is /\s+/gu in every call, so it is not a parameter here.
    public static CardRow? TwoLineText(CardRow row, double preferred, double minimum, double cap)
    {
        if (row.PreferredWidth * minimum > 2 * row.Limit * preferred) return null;
        CardRow? best = null;
        var text = row.Text;
        for (var i = 0; i < text.Length; i++)
        {
            if (!Js.IsSpace(text[i]) || (i + 1 < text.Length && Js.IsSpace(text[i + 1]))) continue;   // the end of a run of spaces
            string[] parts = [text[..(i + 1)], text[(i + 1)..]];
            if (parts.Any(part => Utils.TextUnits(Js.Trim(part)) <= 2) || Js.IsPunctuation(Js.CodePointOf(parts[1]))) continue;
            var fitted = parts.Select(part => FitCardText(part, row.Limit, cap, minimum)).ToList();
            var longer = fitted[0].PreferredWidth >= fitted[1].PreferredWidth ? fitted[0] : fitted[1];
            if (longer.Length is not null || (best is not null && longer.PreferredWidth >= best.PreferredWidth)) continue;
            best = longer with { Text = text, X = row.X, Y = row.Y, Parts = parts, Leading = 17 };
        }
        return best;
    }

    // Use the wider of the bundled monospaced and proportional advances.
    public static double CardTextWidth(string text, double font)
    {
        double mono = 0, proportional = 0;
        foreach (var ch in Js.CodePoints(text))
        {
            if (!IsLoneSurrogate(ch) && ZeroWidthOrMark(ch)) continue;
            var wide = Utils.TextUnits(ch) == 2;
            mono += wide ? 1 : 0.61;
            var c = ch.Length == 1 ? ch[0] : '\0';
            proportional += wide || c is 'M' or 'W' or 'm' or 'w' or '@' or '%' ? 1 : c is >= 'A' and <= 'Z' ? 0.75
                : c is 'i' or 'l' or 'j' or '\'' or ' ' or '.' or ',' or ':' or '!' or '|' ? 0.32 : 0.61;
        }
        return Math.Max(Math.Max(1, mono), proportional) * font;
    }

    // A fixed box can be too narrow even at the font floor. Only then
    // constrain glyph advances with SVG textLength to preserve the text.
    public static CardRow FitCardText(string text, double limit, double preferred, double minimum)
    {
        var units = CardTextWidth(text, 1);
        var font = Math.Max(minimum, Math.Floor(Math.Min(preferred, limit / units) * 10) / 10);
        return new(text, font, limit, Math.Min(limit, units * font), units * preferred, units * font > limit ? limit : null);
    }

    // Adapted from Souptik Chakraborty's #220: shift only labels which reach a
    // corner icon. Unlike the original hard gate, a narrow valid node uses a
    // separate text row; its authored bounds and acceptance remain unchanged.
    public static NodeLabelLayoutResult NodeLabelLayout(double width, double height, IReadOnlyList<LabelRow> rows, string side = "left",
        bool brand = false, bool source = false, string step = "")
    {
        var x = width / 2;
        var labelWidth = MinimumNodeTextWidth(rows[0].Text, rows[0].Font);
        var stepEnd = step.Length > 0 ? (side == "left" ? 23 : 10) + MinimumNodeTextWidth(step, 8) + 3 : 0;
        var left = Math.Max(side == "left" ? Utils.SemanticSigilFootprint + 2 : 4, stepEnd);
        var right = width - (brand ? 26 : side == "right" ? Utils.SemanticSigilFootprint + 2 : 4)
            - (source ? Utils.SourceBadgeFootprint : 0);
        var originalYs = rows.Select(row => row.Y).ToList();
        if (x - labelWidth / 2 >= left && x + labelWidth / 2 <= right) return new(x, originalYs, Utils.SemanticSigilInset, Utils.SemanticSigilSize);
        if (labelWidth <= right - left)
        {
            // Round away from the icon, retaining the node centre whenever possible.
            x = Math.Min(Math.Floor((right - labelWidth / 2) * 10) / 10,
                Math.Max(x, Math.Ceiling((left + labelWidth / 2) * 10) / 10));
            return new(x, originalYs, Utils.SemanticSigilInset, Utils.SemanticSigilSize);
        }
        // Keep the existing font sizes and put the text below the decoration rail.
        // Conservative ascent/descent bounds also protect CJK and fallback fonts.
        double bottom = Math.Max(brand ? 22 : Utils.SemanticSigilFootprint, source ? 19 : 0);
        var ys = rows.Select(row =>
        {
            var y = Math.Max(row.Y, Math.Ceiling((bottom + 2 + row.Font * 1.2) * 10) / 10);
            bottom = y + row.Font * 0.3;
            return y;
        }).ToList();
        if (bottom <= height - 2) return new(x, ys, Utils.SemanticSigilInset, Utils.SemanticSigilSize);
        if (source)
        {
            // A source badge adds a second decoration on the right. On short boxes,
            // restoring the original rows would put the title back under that badge.
            // Try compact leading before giving up the dedicated text rail. Retain
            // every font size and the authored box; only this crowded fallback packs
            // the rows, with a full em above each baseline and 0.3 em below it.
            double compactBottom = Math.Max(brand ? 22 : Utils.SemanticSigilFootprint, 19) + 1;
            var compactYs = rows.Select(row =>
            {
                var y = Math.Ceiling((compactBottom + 1 + row.Font) * 10) / 10;
                compactBottom = y + row.Font * 0.3;
                return y;
            }).ToList();
            // The compact fallback may also use the otherwise reserved bottom
            // padding; the entire descent still stays inside the fixed box.
            if (compactBottom <= height - 0.5) return new(x, compactYs, Utils.SemanticSigilInset, Utils.SemanticSigilSize);
        }
        // A deliberately short fixed box may have no spare row. Preserve its text
        // and geometry, and fit only the decorative sigil in the space above it.
        return new(x, originalYs, 1, Math.Max(1, Math.Min(Utils.SemanticSigilSize, Math.Floor(rows[0].Y - rows[0].Font * 1.2 - 3))));
    }
}
