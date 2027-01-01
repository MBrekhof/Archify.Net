using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// layered-text.mjs at v3.5.0, and cardHeight (grid-metrics.mjs): cards and captions measured at display size.
static partial class LayeredText
{
    public const double BaseTierWidth = 172;

    // `{ ...componentTextFit, labelPreferred: 13.5, labelMinimum: 13.5, sublabelPreferred: 11, tagPreferred: 10 }`.
    static readonly CardFonts Fonts = new(13.5, 13.5, 11, ArchitectureCompiler.ComponentTextFit.SublabelMinimum,
        10, ArchitectureCompiler.ComponentTextFit.TagMinimum);

    public static double CardHeight(JsonObject c) => c["tag"].Truthy() ? 80 : c["sublabel"].Truthy() ? 66 : 56;

    static IReadOnlyList<string> Caption(string text, double limit)
    {
        var quarter = Math.Ceiling(TextFit.CardTextWidth(text, 11) / 4);
        if (quarter > 160) return WrappedLines.StationLines(text, 22);
        var width = Math.Max(limit, quarter);
        for (var step = 0; step < 4; step++)
        {
            var parts = WrappedLines.BalancedLines(text, width + step * 14, 11);
            if (parts.Count <= 4) return parts;
        }
        return WrappedLines.StationLines(text, 22);
    }

    // Null: the relationship has no label. `gap` 0 is an open shaft.
    public static CaptionStation? LabelStation(JsonObject edge, double gap)
    {
        if (!edge["label"].Truthy()) return null;
        var parts = Caption(edge.Str("label")!, gap != 0 ? Math.Max(90, gap - 53) : 160);
        double height = 16 * parts.Count + 6;
        var text = Math.Ceiling(Js.MaxOf(parts.Select(line => TextFit.MinimumNodeTextWidth(line, 11) * 1.04)));
        var width = Math.Max(Math.Max(text + 14, 2 * height), parts.Count > 1 && gap == 0 ? 112 : 0) + ChangeMarks.ChangeEdgeLabelExtraWidth(edge);
        return new(parts, width, height);
    }

    static CardRows Probe(JsonObject c) => TextFit.NodeLabelLayout(c, 248, CardHeight(c), Fonts, alignRows: true).Rows;
    static double Needed(CardRow row) => 248 - row.Limit + row.PreferredWidth + 6;

    // Measure at display size, including the actual badge and corner insets.
    // Use the column budget as a ceiling, never as a target.
    public static double TierWidth(IEnumerable<JsonObject> components, double cap = 248)
    {
        var width = BaseTierWidth;
        foreach (var c in components)
            foreach (var row in Probe(c).All) width = Math.Max(width, Needed(row));
        return Math.Min(Math.Min(cap, 248), Math.Ceiling(width / 2) * 2);
    }

    [GeneratedRegex(@"[-A-Za-z0-9_]+(?:[./:][-A-Za-z0-9_]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierToken();

    static bool SplitsIdentifierToken(string text, IReadOnlyList<string>? parts)
    {
        if (parts is null || parts.Count < 2) return false;
        var breaks = new List<int>();
        var offset = 0;
        for (var i = 0; i < parts.Count - 1; i++) breaks.Add(offset += parts[i].Length);
        return IdentifierToken().Matches(text).Any(match => breaks.Any(pos => pos > match.Index && pos < match.Index + match.Length));
    }

    // Offer one narrower uniform-width candidate when a few long sublabels inflate
    // every card, keeping titles and tags intact while allowing clean 2-line wraps.
    public static double? CompactTierWidth(IReadOnlyList<JsonObject> components, double natural, double cap = 248)
    {
        var protectedWidth = BaseTierWidth;
        foreach (var c in components)
        {
            var rows = Probe(c);
            foreach (var row in new[] { rows.Title, rows.Tag }) if (row is not null) protectedWidth = Math.Max(protectedWidth, Needed(row));
        }
        var candidate = Math.Min(cap, Math.Max(192, Math.Ceiling(protectedWidth / 2) * 2));
        if (natural - candidate < 16) return null;
        var naturalBoxes = TierCards(components, natural, _ => null);
        var compactBoxes = TierCards(components, candidate, _ => null);
        if (naturalBoxes is null || compactBoxes is null) return null;
        static int Lines(CardRow row) => row.Parts?.Count ?? 1;
        foreach (var c in components)
        {
            var id = c.Str("id")!;
            var (n, k) = (naturalBoxes.Get(id)!.ChannelRows!.Rows, compactBoxes.Get(id)!.ChannelRows!.Rows);
            foreach (var (before, after) in new[] { (n.Title, k.Title), (n.Tag, k.Tag) })
            {
                if (after is null) continue;
                if (Lines(after) > Lines(before!)) return null;
                if (after.Length is not null && before!.Length is null) return null;
            }
            if (k.Sublabel is { } sublabel)
            {
                if (Lines(sublabel) > 2) return null;
                if (sublabel.Length is not null && n.Sublabel!.Length is null) return null;
                if (SplitsIdentifierToken(sublabel.Text, sublabel.Parts)) return null;
            }
        }
        return candidate;
    }

    // /\s[·•|]\s+|、\s*|,\s+/gu with JavaScript's \s.
    const string Space = @"[\t\n\v\f\r \u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000\ufeff]";
    [GeneratedRegex(Space + @"[\u00b7\u2022|]" + Space + @"+|\u3001" + Space + "*|," + Space + "+", RegexOptions.CultureInvariant)]
    private static partial Regex ItemBreak();

    // A space inside a list item can be part of a name. Prefer a complete
    // item on either side of a two-line break, preserving the separator.
    static IReadOnlyList<string> SubtitleLines(string text, double limit, double font, IReadOnlyList<string> parts)
    {
        if (parts.Count != 2) return parts;
        var best = double.PositiveInfinity;
        foreach (Match match in ItemBreak().Matches(text))
        {
            var cut = match.Index + match.Length;
            string[] lines = [text[..cut], text[cut..]];
            var width = lines.Max(line => TextFit.CardTextWidth(line, font));
            if (width <= limit && width < best && lines[1].Length > 0) (best, parts) = (width, lines);
        }
        return parts;
    }

    // Keep each row's edit anchor at the centre of its wrapped lines. Grow
    // the card before assigning ports, so captions and frames see its final size.
    public static bool StackCardRows(Box card, double title = 13.5)
    {
        var layout = TextFit.NodeLabelLayout(card.Source, card.Width, card.Height, Fonts, alignRows: true);
        double y = 8;
        CardRow? Stack(CardRow? row, double font, double minimum, bool subtitle = false)
        {
            if (row is null) return null;
            var limit = row.Limit - 4;
            IReadOnlyList<string> parts = WrappedLines.BalancedLines(row.Text, limit, font);
            if (subtitle) parts = SubtitleLines(row.Text, limit, font, parts);
            var leading = Math.Ceiling(font * 1.45);
            var width = Js.MaxOf(parts.Select(line => TextFit.CardTextWidth(line, font)));
            y += Math.Max(leading, minimum);
            var baseline = y + (parts.Count - 1) * leading / 2;
            y += (parts.Count - 1) * leading;
            return row with
            {
                Y = baseline, Font = font, Leading = leading, PreferredWidth = width, Advance = width,
                Length = width > row.Limit ? row.Limit : null, Parts = parts.Count > 1 ? parts : null,
            };
        }
        var rows = new CardRows(Stack(layout.Rows.Title, title, 20)!);
        rows = rows with { Sublabel = Stack(layout.Rows.Sublabel, Fonts.SublabelPreferred, 15, subtitle: true) };
        rows = rows with { Tag = Stack(layout.Rows.Tag, Fonts.TagPreferred, 15) };
        card.Height = Math.Max(card.Height, y + 12);
        var shift = (card.Height - y - 12) / 2;
        CardRow? Centred(CardRow? row) => row is null ? null : row with { Y = row.Y + shift };
        card.ChannelRows = layout with
        {
            Rows = new(Centred(rows.Title)!, Centred(rows.Sublabel), Centred(rows.Tag)),
            Sigil = layout.Sigil with { Y = card.Height / 2 - layout.Sigil.BadgeSize / 3 },
        };
        return (rows.Title.Parts?.Count ?? 1) <= 3;
    }

    public static JsMap<string, Box>? TierCards(IEnumerable<JsonObject> components, double width, Func<JsonObject, ResolvedBrand?> brandOf)
    {
        var boxes = new JsMap<string, Box>();
        foreach (var c in components)
        {
            var card = new Box { Id = c.Str("id")!, Source = c, Width = width, Height = CardHeight(c), Brand = brandOf(c) };
            if (!StackCardRows(card)) return null;
            boxes.Set(card.Id, card);
        }
        return boxes;
    }
}
