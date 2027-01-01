namespace Archify.Net;

// `{ title, detail, region }`: the font sizes, in SVG units, that reach the desktop text floor.
sealed record ReadingFonts(double Title, double Detail, double Region);

// architecture-reading.mjs at v3.5.0: text sizes of an automatic layout and of an adaptive grid.
static class ArchitectureReading
{
    public const double TitleFloor = 12, DetailFloor = 10;   // ARCHITECTURE_TEXT_FLOOR

    // Reserve the reader margins, title and controls before using document scroll.
    public static readonly double AreaWidth = DesktopReadability.DESKTOP_READABILITY_VIEWPORT.Width
        - DesktopReadability.DECLARED_WIDE_REFERENCE_BODY_HORIZONTAL_PX - DesktopReadability.DECLARED_WIDE_REFERENCE_DIAGRAM_HORIZONTAL_PX;
    public static readonly double AreaHeight = DesktopReadability.DESKTOP_READABILITY_VIEWPORT.Height - 160;

    // Convert the desktop display budget back into SVG units.
    public static ReadingFonts? Fonts(double[] viewBox, bool isFixed)
    {
        var (width, height) = (viewBox[0], viewBox[1]);
        bool FitsAt(double size)
        {
            var scale = DetailFloor / size;
            return width * scale <= AreaWidth && height * scale <= AreaHeight;
        }
        // Keep compact authored SVGs at their native scale when even 7px
        // tags have room to enlarge. Oversized fixed canvases must still
        // fail the original projection checks, including during repairs.
        if (isFixed && (FitsAt(7) || width > AreaWidth)) return null;
        var factor = Math.Max(Math.Max(1, width / AreaWidth), Math.Min(1.08, height / AreaHeight));
        var detail = Math.Ceiling(factor * DetailFloor * 10) / 10;
        const double ratio = TitleFloor / DetailFloor;
        return new(Math.Ceiling(detail * ratio * 10) / 10, detail, FitsAt(9) ? 9 : detail);
    }

    // Keep existing line breaks, anchors and badge clearances. The tier
    // planner already reserves its display sizes before assigning routes.
    // Never enlarge a fixed-baseline row past its card border or adjacent row.
    public static CardLayout Card(Box card, CardLayout layout, ReadingFonts fonts)
    {
        if (card.ChannelRows is not null || card.Source["size"].Truthy()) return layout;
        var (title, sublabel, tag) = (layout.Rows.Title, layout.Rows.Sublabel, layout.Rows.Tag);
        // ponytail: architecture cards have no step row; the class and erd cards that do never come here.
        var rows = new[] { title, sublabel, tag }.OfType<CardRow>().Where(row => row.Parts is null && double.IsFinite(row.Y)).ToList();
        Js.Sort(rows, (a, b) => a.Y - b.Y);
        const double ascent = 0.92, descent = 0.30, pad = 2;
        double Floor(CardRow row) => ReferenceEquals(row, title) ? fonts.Title : fonts.Detail;
        var chosen = new List<double>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var floor = Floor(row);
            var cap = floor;
            if (double.IsFinite(card.Height)) cap = Math.Min(cap, Math.Min((row.Y - pad) / ascent, (card.Height - pad - row.Y) / descent));
            if (i > 0) cap = Math.Min(cap, (row.Y - rows[i - 1].Y - 1 - chosen[i - 1] * descent) / ascent);
            if (i + 1 < rows.Count)
            {
                var next = rows[i + 1];
                cap = Math.Min(cap, (next.Y - row.Y - 1) / (descent + ascent * (Floor(next) / floor)));
            }
            chosen.Add(Math.Max(row.Font, Math.Floor(cap * 10) / 10));
        }
        CardRow? Enlarged(CardRow? row)
        {
            var i = rows.FindIndex(r => ReferenceEquals(r, row));
            return row is null || i < 0 || !(chosen[i] > row.Font) ? row
                : TextFit.FitCardText(row.Text, row.Limit, chosen[i], chosen[i]) with { X = row.X, Y = row.Y, Leading = row.Leading };
        }
        return layout with { Rows = layout.Rows with { Title = Enlarged(title)!, Sublabel = Enlarged(sublabel), Tag = Enlarged(tag) } };
    }
}
