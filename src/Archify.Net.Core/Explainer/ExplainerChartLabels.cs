using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Archify.Net;

// A chart after one of the steps below: the SVG and the size compileExplainerChart reports.
internal sealed record ChartSvg(string Svg, double Width, double Height);

// archify 3.5.0 explainer/charts.mjs:38-521: what compileExplainerChart does to Pele's SVG. Pele drops every category name it has no
// room for; these steps bring the names back, keep negative values off them, and pair each named series with its legend entry.
internal static class ExplainerChartLabels
{
    // Upper bounds in em, measured at 11px on the reader font stack (ADVANCE). The first list that holds a character wins.
    static readonly (double Em, string Letters)[] Advance =
    [
        (1.42, "ǄǅǆǊǱǲǳЉ"),
        (1.06, "W%ÆæŒœŴƜƢǋǢǣǶǼǽȸȹϖϢЊЖШЩЫЮ"),
        (0.92, "Mmw@ĄĦŵƊƕƝƣǇɊΜϓϣϺМљ"),
        (0.84, "AOQY&€ÀÁÂÃÄÅÐÒÓÔÕÖØÝĀĂďĐĜĞĠĢĲŌŎŐŶŸƉƟƠƯƱǌǍǑǞǠǦǪǬǴǺǾȀȂȌȎȡȦȪȬȮȰȲȵȺɄͶΆΌΎΑΔΘΟΥΦΨΫωώϴАЛОФЪжфщюњ"),
        (0.79, "G"),
        (0.77, "BCDHKNRTUVXÇÑÙÚÛÜĆĈĊČĎĤĶŃŅŇŊŔŖŘŢŤŦŨŪŬŮŰŲƁƇƏƓƔƤƲƳƷǈǓǕǗǙǛǤǨǮǷǸȐȒȔȖȚȞȠȤȻȾɅɋɌΉΏΒΗΚΛΝΠΤΧΩφψϑϒϔϗϘϠϦϪϮϰϻЂЋЌЍЎЏБВДИЙКНПСТУХЦЬЭмшы"),
        (0.7, "ELPSZxy4#_¥ÈÉÊËÞßýÿąđĒĔĖĘĚħĹĻĽŉŚŜŞŠŷŹŻŽƀƅƆƒƘƛơƬƮưƴƵƸǥȄȆȘȢȨȳȼɃɎɏΈΓΕΖΞΡΣάαγλπσχϏϕϚϞϡϧϨϬϼϽϾϿЀЁЄЕЗРЧЯухъђћў"),
        (0.47, "rt"),
        (0.55, "fsz"),
        (0.32, "ilI|"),
        (0.38, " j',.;:`"),
    ];
    static readonly Dictionary<int, double> AdvanceOf = Advance.SelectMany(row => row.Letters.EnumerateRunes().Select(rune => (rune.Value, row.Em)))
        .GroupBy(entry => entry.Value).ToDictionary(group => group.Key, group => group.First().Em);

    static bool IsCjk(int cp) => Js.IsHan(cp) || Js.IsKana(cp);
    static bool HasCjk(string text) => text.EnumerateRunes().Any(rune => IsCjk(rune.Value));
    static double Em(int cp) => IsCjk(cp)
        // Hangul is as wide as Han, but stays out of the upright path.
        || cp is >= 0x1100 and <= 0x11ff or >= 0x3130 and <= 0x318f or >= 0xac00 and <= 0xd7a3
        || cp is >= 0x3000 and <= 0x303f or >= 0xff01 and <= 0xff60 or >= 0xffe0 and <= 0xffe6 ? 1.06
        : cp is >= 0x2600 and <= 0x27bf or >= 0x1f300 and <= 0x1faff ? 1.42
        : AdvanceOf.GetValueOrDefault(cp, 0.62);

    static double MeasureWidth(string line, double fontSize)
    {
        double total = 0;
        foreach (var rune in line.EnumerateRunes()) total += Em(rune.Value) * fontSize;
        return total;
    }

    static double Num(string text) => Js.ToNumber(text);
    static double Num(Group group) => group.Success ? Js.ToNumber(group.Value) : double.NaN;
    static double Round2(double value) => Js.ToNumber(Js.ToFixed(value, 2));
    static string N(double value) => Js.Num(value);

    const double Sqrt1Over2 = 0.7071067811865476;   // Math.SQRT1_2
    const string Ws = Js.WsClass;
    const string B = "(?<![A-Za-z0-9_])";     // \b before a word character
    const string End = "(?![A-Za-z0-9_])";    // \b after one
    const string D = "([0-9.-]+)";

    // labelLines: the lines as authored (a break is split before entities are decoded, so an escaped one stays text), measured.
    // Deviation (UPSTREAM-026): breaks and entities are read as Pele reads them. Upstream's copies miss a name with a digit (`&sup2;`, `&frac12;`)
    // and a break in capitals (`<BR>`), so a name written again shows them as typed beside names that Pele drew.
    static readonly Regex ReBreak = new($@"\r?\n|\\[nN]|<[bB][rR]{Ws}*/?>");
    static readonly Regex ReBlanks = new("[ \t]+");
    static List<(string Text, double Width)> LabelLines(string category, double fontSize) =>
        [.. ReBreak.Split(category).Select(line => Js.Trim(ReBlanks.Replace(Pele.Entities.DecodeEntities(line), " "))).Where(line => line.Length > 0)
            .Select(line => (line, MeasureWidth(line, fontSize)))];

    // placeCategoryTitle: the title of the x axis goes below the names that now hang there. It is the last direct child of its group.
    static readonly Regex ReTitle = new($"<text x=\"{D}\" y=\"{D}\" text-anchor=\"middle\">([^<]*)</text>");
    static (string Svg, double Depth) PlaceCategoryTitle(string svg, double depth, double fontSize)
    {
        var start = svg.IndexOf("<g class=\"pele-axis-titles\"", StringComparison.Ordinal);
        if (start < 0) return (svg, depth);
        var stop = new[] { "<g class=\"pele-data-labels\"", "<g class=\"pele-point-labels\"", "<g class=\"pele-legend\"", "</svg>" }
            .Select(marker => svg.IndexOf(marker, start, StringComparison.Ordinal)).Where(at => at >= 0).Min();
        var group = svg[start..stop];
        var body = group.EndsWith("</g>", StringComparison.Ordinal) ? group[..^4] : group;
        var nested = body.LastIndexOf("</g>", StringComparison.Ordinal);
        var from = nested < 0 ? 0 : nested + 4;
        if (ReTitle.Matches(body[from..]).LastOrDefault() is not { } match || Num(match.Groups[2]) - fontSize * 0.8 >= depth) return (svg, depth);
        var y = Round2(depth + fontSize * 0.9);
        var at = start + from + match.Index;
        return ($"{svg[..at]}<text x=\"{match.Groups[1].Value}\" y=\"{N(y)}\" text-anchor=\"middle\">{match.Groups[3].Value}</text>{svg[(at + match.Length)..]}", y + fontSize * 0.35);
    }

    // forceVerticalHeader: front matter first; an init directive may share the header's line; a direction word is replaced. A directive ends at
    // its first `}%%` here: upstream's pattern may read on, which takes exponential time on many directives before a comment.
    static readonly Regex ReFrontMatter = new(@"\A---\r?\n[\s\S]*?\r?\n(?:---|\.\.\.)");
    static readonly Regex ReHeader = new($@"(?<=\A|[\n\r\u2028\u2029])((?:{Ws}*%%\{{(?:(?!\}}%%)[\s\S])*\}}%%)*)({Ws}*)(xychart(?:-beta)?)(?:[ \t]+(?:horizontal|vertical))?");
    static string ForceVerticalHeader(string text)
    {
        var front = ReFrontMatter.Match(text).Length;
        return text[..front] + ReHeader.Replace(text[front..], "$1$2$3 vertical", 1);
    }

    // chartDirection: the header's word, or whether the chart draws differently once it says `vertical`. Null is upstream's `unknown`.
    public static bool? Horizontal(string svg, Pele.XyChart.XyChartDb model, string text)
    {
        if (model.Orientation is { } orientation) return orientation == "horizontal";
        var pinned = ForceVerticalHeader(text);
        if (pinned == text) return null;
        try { return ExplainerCharts.UprightHanTitles(ExplainerCharts.Render(pinned).Svg) != svg; }
        catch (PeleException) { return null; }
    }

    static readonly Regex ReAxisLabels = new(@"<g class=""pele-axis-labels""[^>]*>[\s\S]*?</g>");
    static readonly Regex ReDataLabels = new(@"<g class=""pele-data-labels""[^>]*>[\s\S]*?</g>");
    static readonly Regex ReText = new($@"<text{End}([^>]*)>([\s\S]*?)</text>");
    static readonly Regex ReSpan = new($"<tspan{End}([^>]*)>([^<]*)</tspan>");
    static readonly Regex ReAnchor = new($"{B}text-anchor=\"([^\"]+)\"");
    static readonly Regex ReX = new($"{B}x=\"{D}\"");
    static readonly Regex ReY = new($"{B}y=\"{D}\"");
    static readonly Regex ReFontSize = new("font-size=\"([0-9.]+)\"");
    static readonly Regex ReAxisFontSize = new($"<g class=\"pele-axis-labels\"[^>]*{B}font-size=\"([0-9.]+)\"");
    static readonly Regex ReSpace = new($"{Ws}+");

    // horizontalCategoryLabels: a wrapped name is a stack of tspan lines, a plain one ends at the axis; the ticks are neither.
    static List<string> HorizontalCategoryLabels(string svg)
    {
        var group = ReAxisLabels.Match(svg);
        if (!group.Success) return [];
        var labels = new List<string>();
        foreach (Match match in ReText.Matches(group.Value))
        {
            var spans = ReSpan.Matches(match.Groups[2].Value);
            if (spans.Count > 0) labels.Add(string.Concat(spans.Select(span => span.Groups[2].Value)));
            else if (ReAnchor.Matches(match.Groups[1].Value).Any(anchor => anchor.Groups[1].Value == "end")) labels.Add(match.Groups[2].Value);
        }
        return labels;
    }

    /// <summary>horizontalCategoriesFit: whether every category is drawn. Pele wraps at spaces, so names are compared without any.</summary>
    public static bool HorizontalCategoriesFit(string svg, List<string> categories)
    {
        var fontSize = Num(ReAxisFontSize.Match(svg).Groups[1]);
        if (!(fontSize > 0)) return true;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var key in HorizontalCategoryLabels(svg).Select(label => ReSpace.Replace(label, "")).Where(key => key.Length > 0)) counts[key] = counts.GetValueOrDefault(key) + 1;
        foreach (var category in categories)
        {
            var mark = ReSpace.Replace(string.Concat(LabelLines(category, fontSize).Select(line => Pele.Builder.Esc(line.Text))), "");
            if (mark.Length == 0) continue;
            var have = counts.GetValueOrDefault(mark);
            if (have < 1) return false;
            counts[mark] = have - 1;
        }
        return true;
    }

    /// <summary>renderHorizontalRoom: the smallest height at which every category is drawn, or null.</summary>
    static readonly Regex ReHorizontalAxis = new($"<path class=\"pele-axis\" d=\"M[0-9.-]+,{D}V{D}");
    static readonly Regex ReSvgHeight = new($"<svg{End}[^>]*{Ws}height=\"([0-9.]+)\"");
    static readonly Regex ReSvgWidth = new($"<svg{End}[^>]*{Ws}width=\"([0-9.]+)\"");
    public static ChartSvg? HorizontalRoom(string text, string svg, List<string> categories)
    {
        var axis = ReHorizontalAxis.Match(svg);
        var (height, width) = (Num(ReSvgHeight.Match(svg).Groups[1]), Num(ReSvgWidth.Match(svg).Groups[1]));
        var drawn = HorizontalCategoryLabels(svg).Count;
        if (!axis.Success || !double.IsFinite(height) || !double.IsFinite(width) || drawn < 1) return null;
        var plot = Num(axis.Groups[2]) - Num(axis.Groups[1]);
        var stride = Math.Ceiling((double)categories.Count / drawn);
        if (stride < 2 || !(plot > 0)) return null;
        var (low, high) = (Math.Ceiling(height) + 1, Math.Ceiling(height + (stride - 1) * plot));
        ChartSvg? best = null;
        while (low <= high)
        {
            var mid = Math.Floor((low + high) / 2);
            var attempt = ExplainerCharts.Render(text, width, mid);
            var next = ExplainerCharts.UprightHanTitles(attempt.Svg);
            if (HorizontalCategoriesFit(next, categories))
            {
                best = new(next, attempt.Width, attempt.Height);
                high = mid - 1;
            }
            else low = mid + 1;
        }
        return best;
    }

    sealed record Placed(Match Match, List<string> Lines, double X, double Y, string? Anchor, string Text);
    static readonly Regex ReTag = new("<[^>]*>");
    static List<Placed> TextsIn(string group) =>
    [
        .. ReText.Matches(group).Select(match =>
        {
            var (attributes, content) = (match.Groups[1].Value, match.Groups[2].Value);
            var spans = ReSpan.Matches(content);
            List<string> lines = [.. spans.Select(span => span.Groups[2].Value)];
            // A wrapped category carries x and y on its tspans only, centered as a stack.
            var (x, y) = (Num(ReX.Match(attributes).Groups[1]), Num(ReY.Match(attributes).Groups[1]));
            if (!double.IsFinite(x) && spans.Count > 0) x = Num(ReX.Match(spans[0].Groups[1].Value).Groups[1]);
            if (!double.IsFinite(y) && spans.Count > 0) y = spans.Aggregate(0.0, (total, span) => total + Num(ReY.Match(span.Groups[1].Value).Groups[1])) / spans.Count;
            var joined = string.Concat(lines);
            return new Placed(match, lines, x, y, ReAnchor.Match(attributes) is { Success: true } anchor ? anchor.Groups[1].Value : null,
                joined.Length > 0 ? joined : ReTag.Replace(content, ""));
        }).Where(item => double.IsFinite(item.X) && double.IsFinite(item.Y)),
    ];

    static readonly Regex ReViewBox = new($"viewBox=\"{D} {D} {D} {D}\"");
    static readonly Regex ReSvgTag = new($@"\A<svg{End}[^>]*>");
    static readonly Regex ReViewBoxAny = new("viewBox=\"[^\"]*\"");
    static readonly Regex ReWidth = new($"{Ws}width=\"[^\"]*\"");
    static readonly Regex ReHeight = new($"{Ws}height=\"[^\"]*\"");
    static string Resize(string svg, string viewBox, double width, double? height) => ReSvgTag.Replace(svg, tag =>
    {
        var next = ReWidth.Replace(ReViewBoxAny.Replace(tag.Value, $"viewBox=\"{viewBox}\"", 1), $" width=\"{N(width)}\"", 1);
        return height is { } h ? ReHeight.Replace(next, $" height=\"{N(h)}\"", 1) : next;
    }, 1);

    /// <summary>separateNegativeBarLabels: in a horizontal chart, moves the category names (and their title) left by the widest overlap with the
    /// value of a negative bar, and widens the viewBox by as much. Null when nothing overlaps.</summary>
    static readonly Regex ReTranslate = new($@"translate\({D},{D}\)");
    static readonly Regex ReTransform = new($"({Ws})transform=\"[^\"]*\"");
    static readonly Regex ReXAttribute = new($"({Ws})x=\"[^\"]*\"");
    public static ChartSvg? SeparateNegativeBarLabels(string svg)
    {
        var (axisGroup, dataGroup) = (ReAxisLabels.Match(svg), ReDataLabels.Match(svg));
        if (!axisGroup.Success || !dataGroup.Success) return null;
        var (axisFont, dataFont) = (Num(ReFontSize.Match(axisGroup.Value).Groups[1]), Num(ReFontSize.Match(dataGroup.Value).Groups[1]));
        if (!(axisFont > 0) || !(dataFont > 0)) return null;
        var categories = TextsIn(axisGroup.Value).Where(item => item.Anchor == "end" || item.Lines.Count > 0).ToList();
        if (categories.Count == 0) return null;
        double RightEdge(Placed item) => item.Anchor == "end" ? item.X : item.X + Js.MaxOf(item.Lines.Select(line => MeasureWidth(line, axisFont)), 0) / 2;
        double shift = 0;
        foreach (var label in TextsIn(dataGroup.Value).Where(item => item.Anchor == "end" && Js.Trim(item.Text).Length > 0))
        {
            var category = categories.Aggregate((best, item) => Math.Abs(item.Y - label.Y) < Math.Abs(best.Y - label.Y) ? item : best);
            shift = Math.Max(shift, RightEdge(category) + 6 - (label.X - MeasureWidth(label.Text, dataFont)));
        }
        if (!(shift > 0)) return null;
        shift = Round2(shift);
        string Left(string x) => N(Round2(Num(x) - shift));
        var rebuilt = new StringBuilder();
        var cursor = 0;
        foreach (var match in categories.Select(item => item.Match))
        {
            rebuilt.Append(axisGroup.Value, cursor, match.Index - cursor).Append(ReX.Replace(match.Value, x => $"x=\"{Left(x.Groups[1].Value)}\""));
            cursor = match.Index + match.Length;
        }
        rebuilt.Append(axisGroup.Value, cursor, axisGroup.Length - cursor);
        var next = $"{svg[..axisGroup.Index]}{rebuilt}{svg[(axisGroup.Index + axisGroup.Length)..]}";
        var box = ReViewBox.Match(next);
        if (!box.Success) return null;
        var (boxX, boxWidth) = (Num(box.Groups[1]), Num(box.Groups[3]));
        var minX = Round2(boxX - shift);
        var width = Round2(boxX + boxWidth - minX);
        next = Resize(next, $"{N(minX)} {N(Num(box.Groups[2]))} {N(width)} {N(Num(box.Groups[4]))}", width, null);
        var titles = next.IndexOf("<g class=\"pele-axis-titles\"", StringComparison.Ordinal);
        if (titles >= 0 && GroupEnd(next, titles) is { } end)
        {
            var block = next[titles..end];
            var moved = new StringBuilder();
            cursor = 0;
            foreach (var (start, tag) in OpeningTags(block))
            {
                var attributes = QuotedAttributes(tag);
                var raw = tag;
                if (attributes.TryGetValue("transform", out var transform))
                {
                    var shifted = ReTranslate.Replace(transform, match => $"translate({Left(match.Groups[1].Value)},{match.Groups[2].Value})");
                    raw = ReTransform.Replace(raw, match => $"{match.Groups[1].Value}transform=\"{shifted}\"", 1);
                }
                if (attributes.TryGetValue("x", out var x) && attributes.GetValueOrDefault("text-anchor") == "middle" && attributes.GetValueOrDefault("writing-mode") == "vertical-rl")
                    raw = ReXAttribute.Replace(raw, match => $"{match.Groups[1].Value}x=\"{Left(x)}\"", 1);
                moved.Append(block, cursor, start - cursor).Append(raw);
                cursor = start + tag.Length;
            }
            next = $"{next[..titles]}{moved}{block[cursor..]}{next[end..]}";
        }
        return new(next, width, Num(box.Groups[4]));
    }

    // The end of the <g> that opens at `start`, counting the groups inside it.
    static int? GroupEnd(string svg, int start)
    {
        var depth = 0;
        for (var cursor = start; cursor < svg.Length;)
        {
            if (string.CompareOrdinal(svg, cursor, "<g", 0, 2) == 0) { depth++; cursor += 2; }
            else if (string.CompareOrdinal(svg, cursor, "</g>", 0, 4) == 0)
            {
                cursor += 4;
                if (--depth == 0) return cursor;
            }
            else cursor++;
        }
        return null;
    }

    /// <summary>fitXychartCategoryLabels, for a vertical chart with a category axis: names Pele dropped or crowded are written again. A wide CJK
    /// name stands upright, another wide name hangs at 45 degrees, and the viewBox grows down and left. Null when every name fits.</summary>
    static readonly Regex ReVerticalAxis = new($"<path class=\"pele-axis\" d=\"M{D},[0-9.-]+V{D}M[0-9.-]+,{D}H{D}");
    static readonly Regex ReMiddleText = new($@"<text{End}[^>]*text-anchor=""middle""[^>]*>[\s\S]*?</text>");
    static readonly Regex ReTextX = new($"<text{End}[^>]*?{B}x=\"{D}\"");
    static readonly Regex ReSpanX = new($"<tspan{End}[^>]*?{B}x=\"{D}\"");
    public static ChartSvg? FitCategoryLabels(string svg, List<string> categories)
    {
        var (group, axis, box) = (ReAxisLabels.Match(svg), ReVerticalAxis.Match(svg), ReViewBox.Match(svg));
        var font = ReFontSize.Match(group.Value);
        if (!group.Success || !axis.Success || !box.Success || !font.Success) return null;
        var (left, baseline, right) = (Num(axis.Groups[1]), Num(axis.Groups[2]), Num(axis.Groups[4]));
        var (boxX, boxY, boxWidth, boxHeight) = (Num(box.Groups[1]), Num(box.Groups[2]), Num(box.Groups[3]), Num(box.Groups[4]));
        var fontSize = Num(font.Groups[1]);
        var lineHeight = Js.Round(fontSize * 1.5);
        // Pele puts a one-line label 8px below the axis, one half line further, plus its own descent.
        var textY = baseline + 8 + lineHeight / 2 + fontSize * 0.35;
        var band = (right - left) / categories.Count;
        var centers = categories.Select((_, index) => left + (index + 0.5) * band).ToArray();
        var drawn = new List<(int Index, int Start, string Raw)>();
        var kept = new Dictionary<int, string>();
        foreach (Match block in ReMiddleText.Matches(group.Value))
        {
            var at = ReTextX.Match(block.Value) is { Success: true } own ? own : ReSpanX.Match(block.Value);
            var anchor = Num(at.Groups[1]);
            var index = Array.FindIndex(centers, center => Math.Abs(center - anchor) < band / 2);   // NaN finds none
            drawn.Add((index, block.Index, block.Value));
            if (index >= 0) kept[index] = block.Value;
        }
        var labels = new Dictionary<int, string>();   // the names written again; "" for one without text
        double ink = textY + fontSize * 0.25, edge = boxX;
        for (var index = 0; index < categories.Count; index++)
        {
            var lines = LabelLines(categories[index], fontSize);
            var widest = Js.MaxOf(lines.Select(line => line.Width), 0);
            if (widest <= band && kept.ContainsKey(index)) continue;
            labels[index] = "";
            if (lines.Count == 0) continue;
            var x = N(Round2(centers[index]));
            if (widest <= band)
            {
                var rows = string.Concat(lines.Select((line, row) => $"<tspan x=\"{x}\" y=\"{N(Round2(textY + row * lineHeight))}\">{Pele.Builder.Esc(line.Text)}</tspan>"));
                labels[index] = lines.Count == 1 ? $"<text x=\"{x}\" y=\"{N(Round2(textY))}\" text-anchor=\"middle\">{Pele.Builder.Esc(lines[0].Text)}</text>"
                    : $"<text text-anchor=\"middle\" xml:space=\"preserve\">{rows}</text>";
                if (lines.Count > 1) ink = Math.Max(ink, textY + (lines.Count - 1) * lineHeight + fontSize * 0.35);
                continue;
            }
            if (lines.Count == 1 && HasCjk(lines[0].Text))
            {
                labels[index] = $"<text x=\"{x}\" y=\"{N(baseline + 8)}\" text-anchor=\"start\" writing-mode=\"vertical-rl\">{Pele.Builder.Esc(lines[0].Text)}</text>";
                ink = Math.Max(ink, baseline + 8 + widest + fontSize * 0.25);
                continue;
            }
            // One text per line: a tspan stack rotated around one baseline lifts the upper line into the plot.
            var step = lineHeight * Math.Sqrt(2);
            labels[index] = string.Concat(lines.Select((line, row) =>
            {
                var y = N(Round2(textY + row * step));
                return $"<text x=\"{x}\" y=\"{y}\" text-anchor=\"end\" transform=\"rotate(-45 {x} {y})\">{Pele.Builder.Esc(line.Text)}</text>";
            }));
            var reach = widest * Sqrt1Over2;
            ink = Math.Max(ink, textY + (lines.Count - 1) * step + reach + fontSize * 0.25);
            // The em box crosses x=0 about half a font past the baseline projection.
            edge = Math.Min(edge, centers[index] - reach - fontSize * 0.5);
        }
        if (labels.Count == 0) return null;
        // The names go back in category order, so assistive tech reads them along the axis; the others keep their markup.
        var rebuilt = new StringBuilder();
        var cursor = 0;
        foreach (var (index, start, raw) in drawn)
        {
            rebuilt.Append(group.Value, cursor, start - cursor);
            if (index < 0) rebuilt.Append(raw);
            cursor = start + raw.Length;
        }
        var head = rebuilt.Append(group.Value, cursor, group.Length - cursor).ToString();
        if (head.EndsWith("</g>", StringComparison.Ordinal)) head = head[..^4];
        var ordered = string.Concat(categories.Select((_, index) => labels.TryGetValue(index, out var label) ? label : kept.GetValueOrDefault(index)));
        (var next, ink) = PlaceCategoryTitle($"{svg[..group.Index]}{head}{ordered}</g>{svg[(group.Index + group.Length)..]}", ink, fontSize);
        var bottom = Math.Max(boxY + boxHeight, ink);
        if (bottom <= boxY + boxHeight && edge >= boxX) return new(next, boxWidth, boxHeight);
        var minX = Math.Floor(edge * 100) / 100;
        var width = Round2(boxX + boxWidth - minX);
        var height = Math.Ceiling(bottom);
        return new(Resize(next, $"{N(minX)} {N(boxY)} {N(width)} {N(height)}", width, height), width, height);
    }

    static readonly Regex ReAttribute = new($"([^{Ws[1..^1]}=<>]+)=\"([^\"]*)\"");
    static Dictionary<string, string> QuotedAttributes(string tag)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in ReAttribute.Matches(tag)) attributes[match.Groups[1].Value] = match.Groups[2].Value;
        return attributes;
    }

    static List<(int Start, string Raw)> OpeningTags(string svg)
    {
        var tags = new List<(int, string)>();
        for (var index = 0; index < svg.Length; index++)
        {
            if (svg[index] != '<' || index + 1 < svg.Length && svg[index + 1] is '/' or '!' or '?') continue;
            var end = index + 1;
            var quote = '\0';
            for (; end < svg.Length; end++)
            {
                var c = svg[end];
                if (quote != '\0') { if (c == quote) quote = '\0'; }
                else if (c is '"' or '\'') quote = c;
                else if (c == '>') break;
            }
            if (end >= svg.Length) break;
            tags.Add((index, svg[index..(end + 1)]));
            index = end;
        }
        return tags;
    }

    /// <summary>annotateChartSeries: a named series and its legend entry share a <c>data-chart-series</c> index, the entry takes the keyboard focus,
    /// and the style element lights up the pair. A series without a legend entry stays out of it.</summary>
    public static string AnnotateSeries(string svg)
    {
        var legends = new List<(int Start, string Raw, string Id)>();
        var seriesById = new Dictionary<string, List<(int Start, string Raw)>>(StringComparer.Ordinal);
        var rootEnd = 0;
        foreach (var (start, raw) in OpeningTags(svg))
        {
            if (rootEnd == 0 && raw.StartsWith("<svg", StringComparison.Ordinal)) rootEnd = start + raw.Length;
            var attributes = QuotedAttributes(raw);
            if (!attributes.TryGetValue("data-id", out var id) || attributes.ContainsKey("data-chart-series")) continue;
            var tokens = ReSpace.Split(attributes.GetValueOrDefault("class", ""));
            if (tokens.Contains("pele-legend-item")) legends.Add((start, raw, id));
            else if (tokens.Any(token => token is "pele-series" or "pele-slice" or "pele-curve"))
            {
                if (!seriesById.TryGetValue(id, out var series)) seriesById[id] = series = [];
                series.Add((start, raw));
            }
        }
        var edits = new List<(int Start, string Raw, string Extra)>();
        var paired = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (start, raw, id) in legends)
        {
            if (!seriesById.TryGetValue(id, out var series)) continue;
            if (!paired.TryGetValue(id, out var index))
            {
                paired[id] = index = paired.Count;
                edits.AddRange(series.Select(tag => (tag.Start, tag.Raw, $" data-chart-series=\"{index}\"")));
            }
            // The keyboard check accepts a non-native tab stop only as a button or link.
            edits.Add((start, raw, $" data-chart-series=\"{index}\" tabindex=\"0\" role=\"button\""));
        }
        if (paired.Count == 0 || rootEnd == 0) return svg;
        // Hover lights its own index only while the chart has no keyboard focus: a focused entry would stay bright beside it.
        var selectors = Enumerable.Range(0, paired.Count).SelectMany(index => (string[])
        [
            $"svg:not(:has([data-chart-series]:focus-visible)):has([data-chart-series=\"{index}\"]:hover) [data-chart-series=\"{index}\"]",
            $"svg:has([data-chart-series=\"{index}\"]:focus-visible) [data-chart-series=\"{index}\"]",
        ]);
        var next = new StringBuilder().Append(svg, 0, rootEnd).Append($"<style>@media screen{{{string.Join(",", selectors)}{{opacity:1}}}}</style>");
        var cursor = rootEnd;
        foreach (var (start, raw, extra) in edits.OrderBy(edit => edit.Start))
        {
            var close = raw.EndsWith("/>", StringComparison.Ordinal) ? 2 : 1;
            next.Append(svg, cursor, start - cursor).Append(raw, 0, raw.Length - close).Append(extra).Append(raw, raw.Length - close, close);
            cursor = start + raw.Length;
        }
        return next.Append(svg, cursor, svg.Length - cursor).ToString();
    }
}
