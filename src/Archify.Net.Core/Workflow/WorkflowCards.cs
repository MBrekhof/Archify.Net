using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// The rows of a card measured before lane heights and ports are fixed (workflow-layout.mjs `semanticRows`).
internal sealed record WorkflowCard(CardLayout Layout, double MeasuredHeight, bool Craft = false);

// workflow-layout.mjs: card widths, wrapped titles and the card grid. A measured card is a copy of its node with `width` and
// `height` filled in; its rows sit beside it in WorkflowWidths, as upstream's Symbol property survives a spread.
internal static class WorkflowCards
{
    public static readonly CardFonts NodeFonts = new(11, 9, 8, 6, 7, 6);
    public static readonly CardFonts CraftFonts = new(13.5, 11, 11, 8, 9.5, 7.5);
    public static readonly CardFonts GridFonts = new(12, 12, 8.5, 8.5, 8, 8);
    static readonly CardFonts SemanticFonts = NodeFonts with { LabelMinimum = 11, SublabelMinimum = 8, TagMinimum = 7 };
    public const double CraftTileSize = 34;
    public const double MaximumAutomaticNodeWidth = 200, WorkflowCardWidth = 128;
    public static readonly double SublabelCanvasLimit =
        Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * NodeFonts.SublabelPreferred / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);
    // Measure the same rows we paint. A split consumes one extra baseline. Keep word spaces in the first span.
    const double AutomaticTileScale = 0.75;
    // At 128px a 16px tile leaves room for eight full-size Han glyphs.
    const double GridTileScale = 2.0 / 3;
    const double RowLeading = 17;

    static string? Text(JsonObject node, string key) => node.Str(key) is { Length: > 0 } text ? text : null;
    static double Num(JsonObject node, string key) => node.Num(key) ?? double.NaN;

    // `{ ...node, width, height }`, rows included; null removes the key (upstream sets it to undefined).
    static JsonObject Sized(JsonObject node, double? width, double? height, WorkflowWidths widths)
    {
        var copy = node.DeepClone().AsObject();
        if (widths.Card(node) is { } card) widths.SetCard(copy, card);
        if (width is { } w) copy["width"] = w; else copy.Remove("width");
        if (height is { } h) copy["height"] = h; else copy.Remove("height");
        return copy;
    }

    // ---------------------------------------------------------------- craft cards

    static double CraftCardWidth(JsonObject node, bool denseCols)
    {
        var (label, sublabel, tag) = (node.Str("label") ?? "", Text(node, "sublabel"), Text(node, "tag"));
        var rich = sublabel is not null || tag is not null;
        var drilldown = node["href"].Truthy() || node["drilldowns"] is JsonArray { Count: > 0 };
        double chrome = rich ? (drilldown ? 74 : 62) : (drilldown ? 56 : 44);
        double richFloor = denseCols ? 156 : 172;
        double maxWidth = denseCols ? 176 : 212;
        var titleChrome = node["brand"].Truthy() ? chrome + 20 : chrome;
        var titleMin = TextFit.CardTextWidth(label, CraftFonts.LabelMinimum) + titleChrome;
        var widthCap = Math.Max(maxWidth, Math.Min(232, Math.Ceiling(titleMin / 4) * 4));
        var titleW = TextFit.CardTextWidth(label, CraftFonts.LabelPreferred) + titleChrome;
        var subW = sublabel is null ? 0 : TextFit.CardTextWidth(sublabel, CraftFonts.SublabelPreferred);
        var tagW = tag is null ? 0 : TextFit.CardTextWidth(tag, CraftFonts.TagPreferred) + chrome;
        var natural = Js.MaxOf([rich ? richFloor : 120, titleW, Math.Min(maxWidth, subW + chrome), subW / 2 + chrome, tagW]);
        return Math.Min(widthCap, Math.Ceiling(natural / 4) * 4);
    }

    public static void AssignCraftNodeWidths(WorkflowDoc w, WorkflowWidths widths)
    {
        var columns = new JsSet<double>();
        foreach (var node in w.Nodes) if (node.Num("col") is { } col && IsInteger(col)) columns.Add(col);
        var denseCols = columns.Count >= 6;
        double maxWidth = denseCols ? 176 : 212;
        var colRichWidth = new JsMap<double, double>();
        var natural = new List<double>();
        foreach (var node in w.Nodes)
        {
            var width = CraftCardWidth(node, denseCols);
            natural.Add(width);
            if (Text(node, "sublabel") is not null || Text(node, "tag") is not null) colRichWidth.Set(Col(node), Math.Max(colRichWidth.Get(Col(node)), width));
        }
        var richCols = colRichWidth.Entries.ToList();
        if (richCols.Count > 1)
        {
            var target = Math.Min(maxWidth, Js.MaxOf(richCols.Select(entry => entry.Value)));
            foreach (var (col, width) in richCols)
                if (width < target && target - width <= 20) colRichWidth.Set(col, target);
        }
        for (var index = 0; index < w.Nodes.Count; index++)
            widths.Set(w.Nodes[index], Math.Max(colRichWidth.Get(Col(w.Nodes[index])), natural[index]));
    }

    public static WorkflowCard CraftCardRows(JsonObject node, double width, double height)
    {
        var layout = TextFit.NodeLabelLayout(node, width, height, CraftFonts, spaciousTileSize: CraftTileSize);
        var rows = layout.Rows;
        if (layout.Lines == 3 && rows.Tag is { Font: >= 9.5 } fineDetail) rows = rows with { Tag = fineDetail with { Y = fineDetail.Y + 1 } };
        if (!layout.Sigil.TitleAnchor && height >= 68 && (rows.Sublabel ?? rows.Tag) is not null)
        {
            var isTag = rows.Sublabel is null
                || (rows.Tag is not null && !(rows.Sublabel.PreferredWidth / rows.Sublabel.Limit > rows.Tag.PreferredWidth / rows.Tag.Limit));
            var row = (isTag ? rows.Tag : rows.Sublabel)!;
            if (row.PreferredWidth > row.Limit && row.PreferredWidth <= 2.4 * row.Limit)
            {
                var (font, minimum) = isTag ? (CraftFonts.TagPreferred, CraftFonts.TagMinimum) : (CraftFonts.SublabelPreferred, CraftFonts.SublabelMinimum);
                var parts = WrappedLines.BalancedLines(row.Text, row.Limit, font, Js.HasCjk(row.Text));
                if (parts.Count == 2)
                {
                    var fittedFont = Math.Max(minimum,
                        Math.Floor(Js.MinOf(parts.Select(part => row.Limit / TextFit.CardTextWidth(part, 1)), font) * 10) / 10);
                    var advance = Js.MaxOf(parts.Select(part => TextFit.CardTextWidth(part, fittedFont)));
                    var leading = Math.Ceiling(fittedFont * 1.25);
                    var shift = Math.Min(leading / 2, rows.Title.Y - Math.Min(18, height / 2 - 16));
                    row = row with { Parts = parts, Leading = leading, Font = fittedFont, Advance = advance, Length = advance > row.Limit ? row.Limit : null };
                    rows = rows with { Title = rows.Title with { Y = rows.Title.Y - shift } };
                    rows = isTag
                        ? rows with { Tag = row, Sublabel = rows.Sublabel is { } sublabel ? sublabel with { Y = sublabel.Y - shift } : null }
                        : rows with { Sublabel = row, Tag = rows.Tag is { } tag ? tag with { Y = tag.Y + shift } : null };
                }
            }
        }
        return new(layout with { Rows = rows }, height, Craft: true);
    }

    // ---------------------------------------------------------------- measured cards

    public static bool UsesAutomaticCards(WorkflowDoc w) => w.Auto
        || (w.SchemaVersion == 2 && w.Meta.Str("quality_profile") == "showcase" && !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(w));

    static IReadOnlyList<string> CardLines(bool title, CardRow row, double limit, bool wordBoundaries = true, double spare = 0)
    {
        var cjk = wordBoundaries && Js.HasCjk(row.Text);
        if (cjk && title && row.PreferredWidth > limit && row.Text.Any(c => Js.IsSpace(c)))
        {
            // A space before an identifier is a stronger boundary than ICU's
            // character-by-character fallback for unfamiliar compounds.
            var split = TextFit.TwoLineText(row with { Limit = limit + spare }, row.Font, row.Font, row.Font);
            if (split?.PreferredWidth > limit) return [row.Text];   // Try the next width.
            if (split is not null) return split.Parts!;
        }
        return WrappedLines.BalancedLines(row.Text, limit, row.Font, cjk);
    }

    static CardRow WrappedRow(CardRow row, IReadOnlyList<string> parts, double leading)
    {
        var advance = Js.MaxOf(parts.Select(line => TextFit.CardTextWidth(line, row.Font)));
        return row with { Parts = parts.Count > 1 ? parts : null, Leading = leading, Advance = advance, PreferredWidth = advance, Length = null };
    }

    // Object.entries(rows) in order, each row replaced by the result.
    enum RowKey { Title, Sublabel, Tag, Step }
    static CardRows MapRows(CardRows rows, Func<RowKey, CardRow, CardRow> map) => new(
        map(RowKey.Title, rows.Title),
        rows.Sublabel is null ? null : map(RowKey.Sublabel, rows.Sublabel),
        rows.Tag is null ? null : map(RowKey.Tag, rows.Tag),
        rows.Step is null ? null : map(RowKey.Step, rows.Step));

    public static JsonObject MeasureChannelCard(JsonObject node, double width, WorkflowWidths widths)
    {
        double height = Text(node, "tag") is null ? 72 : 86;
        var layout = TextFit.NodeLabelLayout(node, width, height, NodeFonts, maxTileScale: AutomaticTileScale);
        double y = 8;
        var rows = MapRows(layout.Rows, (key, row) =>
        {
            if (key == RowKey.Step) return row;
            row = row with { Font = key == RowKey.Title ? 11 : 8 };
            var parts = CardLines(key == RowKey.Title, row, row.Limit - 4);
            var leading = Math.Ceiling(row.Font * 1.45);
            y += key == RowKey.Title ? 20 : 15;
            row = WrappedRow(row, parts, leading) with { Y = y + (parts.Count - 1) * leading / 2 };
            y += (parts.Count - 1) * leading;
            return row;
        });
        var required = y + 12;
        height = Math.Max(height, required);
        rows = MapRows(rows, (_, row) => row with { Y = row.Y + (height - required) / 2 });
        var anchor = layout.Sigil.TitleAnchor ? rows.Title.Y - 4 : height / 2;
        var card = Sized(node, width, height, widths);
        widths.SetCard(card, new(layout with { Rows = rows, Sigil = layout.Sigil with { Y = anchor - layout.Sigil.BadgeSize / 3 } }, height));
        return card;
    }

    // `singleLine`: null is upstream's `false` (every row may wrap); "title", "rows" and "all" keep ever more rows on one line.
    public static JsonObject MeasureSemanticCard(JsonObject node, WorkflowWidths widths, string? singleLine = null, double? gridWidth = null)
    {
        var baseHeight = AuthoredNodeHeight(node);
        var fonts = gridWidth is null ? SemanticFonts : GridFonts;
        double max = singleLine is null ? MaximumAutomaticNodeWidth : 240;
        bool AllowWrap(RowKey key) => singleLine is null || (singleLine == "title" && key != RowKey.Title);
        // A full-width detail still has to meet the desktop readability
        // floor when the canvas reaches SublabelCanvasLimit.
        var detailMinimum = singleLine == "rows" ? NodeFonts.SublabelPreferred : fonts.SublabelMinimum;
        for (var width = Math.Max(AutomaticNodeWidth(node) ?? 92, gridWidth ?? 92); width <= max; width += 4)
        {
            var layout = TextFit.NodeLabelLayout(node, width, baseHeight, fonts, maxTileScale: gridWidth is null ? AutomaticTileScale : GridTileScale);
            var detailTooWide = layout.Rows.Sublabel is { } detail
                && TextFit.MinimumNodeTextWidth(detail.Text, detailMinimum) > TextFit.AvailableNodeTextWidth(width);
            double extra = 0;
            var rows = MapRows(layout.Rows, (key, row) =>
            {
                row = row with { Y = row.Y + extra };
                var exceedsSlot = key == RowKey.Sublabel && detailTooWide;
                if (row.Length is null && !exceedsSlot) return row;
                if (width < max && !AllowWrap(key)) return row;
                var limit = exceedsSlot ? Math.Min(row.Limit, row.PreferredWidth - 1) : row.Limit;
                var parts = CardLines(key == RowKey.Title, row, limit, spare: Math.Min(8, max - width));
                if (parts.Count > 2 && width + 4 > max) parts = CardLines(key == RowKey.Title, row, limit, wordBoundaries: false);
                if (parts.Count != 2) return row;
                row = WrappedRow(row, parts, RowLeading);
                extra += RowLeading;
                return row with { Y = row.Y + RowLeading / 2 };
            });
            IReadOnlyList<string> titleLines = rows.Title.Parts ?? [node.Str("label") ?? ""];
            if (width < max && (rows.All.Any(row => row.Length is not null)
                || (singleLine == "all" && layout.Sigil.TitleAnchor)
                || (!AllowWrap(RowKey.Sublabel) && detailTooWide)
                || titleLines.Any(line => Utils.TextUnits(line) * 6.8 > width + 6))) continue;
            var sigil = layout.Sigil;
            if (sigil.TitleAnchor && rows.Title.Parts is not null) sigil = sigil with { Y = sigil.Y + RowLeading / 2 };
            else if (!sigil.TitleAnchor && extra > 0) sigil = sigil with { Y = sigil.Y + extra / 2 };
            var card = Sized(node, width, baseHeight + extra, widths);
            widths.SetCard(card, new(layout with { Rows = rows, Sigil = sigil }, baseHeight + extra));
            return card;
        }
        throw new InvalidOperationException("No card width fits.");   // gridWidth never exceeds the maximum
    }

    // Use at most two widths. Measure again at the chosen width so a title or
    // detail that now fits loses its line break before we align the baselines.
    public static List<JsonObject> HarmonizeWorkflowCards(IReadOnlyList<JsonObject> nodes, WorkflowWidths widths, string? singleLine = "all",
        bool uniformWidth = false, bool compact = false, double? minimumWidth = null)
    {
        var minimum = minimumWidth ?? (compact ? 92 : singleLine is null ? 120 : WorkflowCardWidth);
        JsonObject Measure(JsonObject node, double gridWidth) => MeasureSemanticCard(Sized(node, null, null, widths), widths, singleLine, gridWidth);
        var natural = nodes.Select(node => Measure(node, minimum)).ToList();
        var sorted = natural.Select(node => Num(node, "width")).Order().ToList();
        var median = sorted[sorted.Count / 2];
        // Absorb one measurement step above the median before snapping to the
        // grid. One long identifier should not widen an entire dense drawing.
        double Snap(double width) => width == minimum ? width : Math.Ceiling(width / 8) * 8;
        var regular = Snap(Js.MaxOf(sorted.Where(width => width <= median + 4)));
        // On the last single-line tier widen just the cards that need it.
        // Rounding up entire ranks can force every title onto two lines.
        var compactRows = compact && singleLine == "rows" && !uniformWidth;
        var wide = compactRows || (compact && uniformWidth) ? sorted[^1] : Snap(sorted[^1]);
        string WidthGroup(JsonObject node) => IdKey(node[compactRows ? "id" : "col"]);
        var wideGroups = natural.Where(node => Num(node, "width") > regular).Select(WidthGroup).ToHashSet(StringComparer.Ordinal);
        var cards = natural.Select(node =>
        {
            var width = uniformWidth || wideGroups.Contains(WidthGroup(node)) ? wide : regular;
            return width == Num(node, "width") ? node : Measure(node, width);
        }).ToList();
        return AlignCardHeights(cards, uniformWidth && wide >= 160 ? 60 : 0);
    }

    static List<JsonObject> AlignCardHeights(List<JsonObject> cards, double minimum = 0)
    {
        var heights = cards.Select(node => Num(node, "height")).ToList();
        var tallest = Js.MaxOf(heights, minimum);
        var uniform = tallest - Js.MinOf(heights) <= RowLeading;
        var laneHeights = new JsMap<string, double>();
        foreach (var node in cards) laneHeights.Set(IdKey(node["lane"]), Math.Max(Num(node, "height"), laneHeights.Get(IdKey(node["lane"]))));
        foreach (var node in cards) node["height"] = uniform ? tallest : laneHeights.Get(IdKey(node["lane"]));
        return cards;
    }

    public static List<JsonObject> MeasureAutomaticCards(IReadOnlyList<JsonObject> nodes, WorkflowWidths widths) =>
        AlignCardHeights([.. nodes.Select(node => MeasureSemanticCard(node, widths))]);

    sealed record CardTier(string? SingleLine, bool UniformWidth = false, bool Compact = false, double? MinimumWidth = null);

    // Try aligned text, then let details use the whole card, then wrap details
    // before titles. Spend unused space between lanes before breaking a line.
    // Same-lane cards and inline captions retain their measured clearances.
    public static (List<JsonObject> Nodes, WorkflowFeedback Feedback) RankedWorkflowCards(WorkflowDoc w, WorkflowFeedback feedback, WorkflowWidths widths)
    {
        var joinProbe = feedback.JoinProbe;
        var hasPhases = w.Phases is { Count: > 0 };
        double Width(List<JsonObject> nodes, WorkflowFeedback plan)
        {
            var trial = w.Spread();
            trial.Nodes = nodes;
            return CreateReadableLayout(trial, plan, widths).DefaultViewBoxWidth;
        }
        var uniformWidth = (feedback.AlignHandoffs || joinProbe is { Used: true }) && !hasPhases;
        // A planned join already reserved columns for the branches. Let the
        // cards and their captions supply the gap between those columns.
        var spaced = feedback.AlignHandoffs && joinProbe is not { Used: true };
        double[] narrowPitches = [64, 0];
        double[] pitches = joinProbe?.Rising is not null ? narrowPitches : [spaced ? WorkflowCardWidth + 64 : BaselinePitch, .. narrowPitches];
        // Keep the descending stem clear of side cards in the preceding rank.
        double[] compactPitches = joinProbe?.BottomBypass is not null ? narrowPitches : [0];
        const double sparePadding = 2 * (AutomaticLaneInset - MinimumLaneInset);
        var tiers = new List<CardTier> { new("all", uniformWidth) };
        if (uniformWidth)
        {
            // Preserve some breathing room around short titles, then try the
            // exact measured maximum before widening only individual columns.
            tiers.AddRange([new("all", true, true, 112), new("all", true, true), new("all")]);
        }
        var hasDetails = w.Nodes.Any(node => Text(node, "sublabel") is not null);
        if (hasDetails) tiers.Add(new("all", Compact: true));
        tiers.Add(new("rows", uniformWidth));
        if (hasDetails) tiers.Add(new("rows", Compact: true));
        tiers.Add(new("title", uniformWidth));
        tiers.Add(new(null, uniformWidth));
        // A compact row can spend the remaining width on a short title
        // instead of an empty rank. Skip it if no card needs that space.
        tiers.Add(new("title", Compact: true));
        foreach (var tier in tiers)
        {
            var nodes = HarmonizeWorkflowCards(w.Nodes, widths, tier.SingleLine, tier.UniformWidth, tier.Compact, tier.MinimumWidth);
            if (joinProbe?.ForkRows is { } forkRows)
            {
                var cards = ById(nodes);
                foreach (var (id, branch) in forkRows.Entries)
                {
                    var (fork, side, join) = (cards.Get(id)!, cards.Get(branch.Side)!, cards.Get(branch.Join)!);
                    var span = (Math.Max(Num(fork, "height"), Num(join, "height")) + Num(side, "height")) / 2 + HardRouteRhythm.Direct;
                    join["yOffset"] = -span / 2;
                    fork["yOffset"] = -span / 2;
                    side["yOffset"] = span / 2;
                }
            }
            // One arrival uses the top. Give each remaining arrow its own slot
            // on the short face, including half a slot at either corner.
            if (joinProbe?.SharedDrops is { } sharedDrops)
            {
                foreach (var node in nodes)
                {
                    if (sharedDrops.Get(IdKey(node["id"])) is { } fan)
                        node["height"] = Math.Max(Num(node, "height"), (fan.Sources.Count - 1) * HardRouteRhythm.Interior);
                }
            }
            if (tier.Compact && !tier.UniformWidth && nodes.All(node => Num(node, "width") == 92)) continue;
            // Keep a drop between two turns open even across disjoint rows.
            // Only narrow the pitch once the cards leave room for a full stem.
            var trialPitches = tier.Compact ? compactPitches : pitches;
            if (joinProbe?.BranchTracks is not null)
            {
                var tight = Js.MaxOf(nodes.Select(node => Num(node, "width"))) + HardRouteRhythm.Endpoint;
                trialPitches = tight < BaselinePitch ? [BaselinePitch, tight] : [BaselinePitch];
            }
            foreach (var rankPitch in trialPitches)
            {
                var plan = feedback with { RankPitch = rankPitch, Compact = tier.Compact };
                var width = Width(nodes, plan);
                if (width <= SublabelCanvasLimit) return (nodes, plan);
                var limit = SublabelCanvasLimit + (plan.BalanceMargins ? 0 : SpareLaneMargin);
                if (width <= limit) return (nodes, plan with { BalanceMargins = true });
                // Spend spare padding before breaking a line. Remeasure because
                // a heading or an inset exception frame can still set the width.
                if (tier.Compact && tier.SingleLine == "rows" && width <= limit + sparePadding)
                {
                    var tight = plan with { BalanceMargins = true, TightMargins = true };
                    if (Width(nodes, tight) <= SublabelCanvasLimit) return (nodes, tight);
                }
            }
        }
        // A path spanning several rows can outgrow the reader even with
        // wrapped text. Try reusing columns at a handoff before stacking cards.
        if (joinProbe is not null && w.MainPath is { Count: > 0 } && w.Lanes.Count >= 3
            && !hasPhases && w.Groups is not { Count: > 0 } && !w.Meta["viewBox"].Truthy())
        {
            var nodes = HarmonizeWorkflowCards(w.Nodes, widths, uniformWidth: true);
            var plan = feedback with { RankPitch = 0, BalanceMargins = true, FoldAtHandoffs = true };
            if (Width(nodes, plan) <= SublabelCanvasLimit)
            {
                joinProbe.Used = true;
                return (nodes, plan);
            }
        }
        // Wrapped cards still need the reserved return ports. Falling back
        // to fixed pitch here can push the join past the readability limit.
        var fallback = joinProbe?.RecoveryJoins is not null ? feedback with { Compact = true, RankPitch = 0 } : feedback;
        // Before falling back to vertical stacking, lift wide same-lane inline
        // edge labels onto existing top channels when a multi-lane layout still overflows.
        if (feedback.AlignHandoffs && w.Lanes.Count >= 3 && !hasPhases && !w.Meta["viewBox"].Truthy())
        {
            var nodes = MeasureAutomaticCards(w.Nodes, widths);
            if (Width(nodes, fallback) > SublabelCanvasLimit)
            {
                var plan = fallback with { CompactLabels = true };
                if (Width(nodes, plan) <= SublabelCanvasLimit) return (nodes, plan);
            }
        }
        return (MeasureAutomaticCards(w.Nodes, widths), fallback);
    }

    // Move every cached baseline and the sigil together when a neighboring
    // card set the height of this row.
    public static WorkflowCard WorkflowCardRows(JsonObject node, double width, double height, WorkflowCard? cached, CardFonts? fonts = null)
    {
        if (cached is null) return new(TextFit.NodeLabelLayout(node, width, height, fonts ?? NodeFonts, maxTileScale: AutomaticTileScale), height);
        if (height == cached.MeasuredHeight) return cached;
        var delta = (height - cached.MeasuredHeight) / 2;
        var layout = cached.Layout;
        return cached with
        {
            Layout = layout with
            {
                Rows = MapRows(layout.Rows, (_, row) => row with { Y = row.Y + delta }),
                Sigil = layout.Sigil with { Y = layout.Sigil.Y + delta },
            },
            MeasuredHeight = height,
        };
    }

    // ---------------------------------------------------------------- preferred widths

    static JsMap<string, double> PreferredCardWidths(WorkflowDoc w, WorkflowWidths widths)
    {
        const double width = MaximumAutomaticNodeWidth;
        var cards = new List<(JsonObject Node, double Base, Func<double, double> Required)>();
        foreach (var node in w.Nodes)
        {
            if (node.Num("width") is { } authored && double.IsFinite(authored)) continue;
            // Hiding a decorative icon gives its space back to this card alone.
            // It must not move a different lane or any of the connectors.
            var plain = node.DeepClone().AsObject();
            plain.Remove("icon");
            var rows = WorkflowCardRows(plain, width, AuthoredNodeHeight(node), widths.Card(node)).Layout.Rows;
            var lines = (rows with { Step = null }).All.ToList();
            double Required(double scale) => Js.MaxOf(lines.Select(row => width - row.Limit + row.PreferredWidth * scale));
            var baseWidth = AuthoredNodeWidth(node, widths);
            if (baseWidth < width && Required(1) > baseWidth) cards.Add((node, baseWidth, Required));
        }
        if (cards.Count == 0) return new();

        // Measure rank constraints before routing. Spend the outside margin
        // only when the compact plan already needs it. A failed width trial
        // must never turn into another full route search.
        var budget = CreateReadableLayout(w, null, widths).DefaultViewBoxWidth > SublabelCanvasLimit
            ? SublabelCanvasLimit + SpareLaneMargin : SublabelCanvasLimit;
        var probe = new WorkflowFeedback { CardProbe = new() { Used = true } };
        for (double percent = 100; percent >= 80; percent -= 4)
        {
            var sizes = new JsMap<string, double>();
            foreach (var (node, baseWidth, required) in cards)
            {
                var target = Math.Min(width, Math.Ceiling(required(percent / 100) / 4) * 4);
                if (target > baseWidth) sizes.Set(IdKey(node["id"]), target);
                widths.Set(node, Math.Max(baseWidth, target));
            }
            if (sizes.Count == 0 || CreateReadableLayout(w, probe, widths).DefaultViewBoxWidth <= budget) return sizes;
        }
        foreach (var (node, baseWidth, _) in cards) widths.Set(node, baseWidth);
        return new();
    }

    public static void FitWorkflowCards(WorkflowDoc w, WorkflowCardProbe? probe, WorkflowWidths widths)
    {
        if (probe is null || !UsesAutomaticCards(w) || UsesWorkflowCraft(w)) return;
        // Reuse the widths across route-order feedback and sizing clones.
        probe.Widths ??= PreferredCardWidths(w, widths);
        probe.Used = probe.Widths.Count > 0;
        probe.LabelOffset ??= w.Edges.Any(edge => edge.ContainsKey("labelDx") || edge.ContainsKey("labelDy"));
        foreach (var node in w.Nodes)
        {
            var id = IdKey(node["id"]);
            if (probe.Widths.Has(id) && probe.Widths.Get(id) > AuthoredNodeWidth(node, widths)) widths.Set(node, probe.Widths.Get(id));
        }
    }
}
