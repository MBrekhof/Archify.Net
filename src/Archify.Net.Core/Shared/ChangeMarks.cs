using System.Text.Json.Nodes;

namespace Archify.Net;

// changeReviewFor's result (change-marks.mjs:18-48): the three closures become methods over the id sets built once.
// Ids are compared as strings; a missing (or non-string) id is null, so it matches another missing one as undefined does.
public sealed class ChangeReview
{
    readonly HashSet<string?> changedNodeIds;
    readonly HashSet<string?> neighbourNodeIds;

    internal ChangeReview(bool active, bool fixedEmphasisMarkers, HashSet<string?> changedNodeIds, HashSet<string?> neighbourNodeIds)
    {
        Active = active;
        FixedEmphasisMarkers = fixedEmphasisMarkers;
        this.changedNodeIds = changedNodeIds;
        this.neighbourNodeIds = neighbourNodeIds;
    }

    public bool Active { get; }
    // CSS widens emphasised edges; a stroke-scaled arrowhead would grow with them, so those edges switch to fixed-size markers.
    public bool FixedEmphasisMarkers { get; }

    // change-marks.mjs:32-35
    public string? NodeContext(JsonObject? node)
    {
        if (!Active || ChangeMarks.IsChangeMarked(node)) return null;
        return neighbourNodeIds.Contains(node.Str("id")) ? "neighbour" : "subdued";
    }

    // change-marks.mjs:36-39. Only the changed node ids count here, not the neighbours of marked edges (upstream's asymmetry).
    public string? EdgeContext(JsonObject? edge)
    {
        if (!Active || ChangeMarks.IsChangeMarked(edge)) return null;
        return changedNodeIds.Contains(edge.Str("from")) || changedNodeIds.Contains(edge.Str("to")) ? "neighbour" : "subdued";
    }

    // change-marks.mjs:40-43
    public string? FrameContext(JsonObject? frame)
    {
        if (!Active || ChangeMarks.IsChangeMarked(frame)) return null;
        return ChangeMarks.MembersOf(frame).Any(changedNodeIds.Contains) ? "neighbour" : "subdued";
    }
}

// change-marks.mjs at v3.3.5. Items are the renderers' JsonObjects (or their clones); strings come back as upstream builds them.
public static class ChangeMarks
{
    // change-marks.mjs:4
    public static readonly IReadOnlyList<string> ChangeStates = ["added", "modified", "removed", "unchanged"];
    // change-marks.mjs:81
    public const double ChangeEdgePrefixPx = 12;
    // change-marks.mjs:102-103
    public const double ChangeBadgeInset = 5;
    const double ChangeBadgeTextClearance = 2;
    // change-marks.mjs:136
    public const double ChangeFrameBadgeGap = 4;

    // CHANGE_BADGE_SIZES (change-marks.mjs:76-79)
    const double NodeBadgeWidth = 18, NodeBadgeHeight = 13, NodeBadgeFontSize = 9.5;
    const double RowBadgeWidth = 14, RowBadgeHeight = 12, RowBadgeFontSize = 9;

    // FIXED_MARKER_WIDTH/HEIGHT and FIXED_FALLBACK_TONES (change-marks.mjs:222-229), in insertion order.
    const double FixedMarkerWidth = 14, FixedMarkerHeight = 9.8;
    static readonly (string Id, string Tone)[] FixedFallbackTones =
        [("arrowhead", "default"), ("arrowhead-emphasis", "emphasis"), ("arrowhead-security", "security"), ("arrowhead-dashed", "dashed")];

    static string? FallbackTone(string? id)
    {
        foreach (var (key, tone) in FixedFallbackTones) if (key == id) return tone;
        return null;
    }

    // BADGE_GLYPH and STROKE_VAR (change-marks.mjs:6-7); called only for a marked state.
    static string BadgeGlyph(string change) => change switch { "added" => "+", "modified" => "~", _ => "−" };
    static string StrokeVar(string change) => change switch { "added" => "--backend-stroke", "modified" => "--cloud-stroke", _ => "--security-stroke" };

    // LINE_TYPE_DASH (change-marks.mjs:200)
    static string? LineTypeDash(string className) => className switch { "a-security" => "5,5", "a-dashed" => "4,4", _ => null };

    static double Round1(double n) => Js.Round(n * 10) / 10;

    // isMarked / isChangeMarked (change-marks.mjs:9, 83-85): added, modified or removed; `unchanged` is not a mark.
    public static bool IsChangeMarked(JsonObject? item) => item.Str("change") is "added" or "modified" or "removed";

    // membersOf (change-marks.mjs:16): `frame.members || frame.wraps || []`; an empty `members` array is truthy and wins.
    internal static IEnumerable<string?> MembersOf(JsonObject? frame)
    {
        var members = frame?["members"];
        return (members.Truthy() ? members : frame?["wraps"]).AsArrayOrEmpty()
            .Select(id => id is JsonValue v && v.TryGetValue<string>(out var s) ? s : null);
    }

    // changeReviewFor (change-marks.mjs:18-48). Non-object entries count as null items.
    public static ChangeReview ChangeReviewFor(IEnumerable<JsonNode?>? nodes = null, IEnumerable<JsonNode?>? edges = null, IEnumerable<JsonNode?>? frames = null)
    {
        var nodeList = (nodes ?? []).Select(n => n as JsonObject).ToList();
        var edgeList = (edges ?? []).Select(n => n as JsonObject).ToList();
        var frameList = (frames ?? []).Select(n => n as JsonObject).ToList();
        var active = nodeList.Concat(edgeList).Concat(frameList).Any(IsChangeMarked);
        var changedNodeIds = new HashSet<string?>(nodeList.Where(IsChangeMarked).Select(node => node.Str("id")), StringComparer.Ordinal);
        var neighbourNodeIds = new HashSet<string?>(StringComparer.Ordinal);
        if (active)
        {
            foreach (var frame in frameList)
                if (IsChangeMarked(frame)) foreach (var id in MembersOf(frame)) neighbourNodeIds.Add(id);
            foreach (var edge in edgeList)
            {
                if (!IsChangeMarked(edge) && !changedNodeIds.Contains(edge.Str("from")) && !changedNodeIds.Contains(edge.Str("to"))) continue;
                neighbourNodeIds.Add(edge.Str("from"));
                neighbourNodeIds.Add(edge.Str("to"));
            }
        }
        var fixedEmphasisMarkers = edgeList.Any(edge => edge.Bool("emphasis") == true && !IsChangeMarked(edge));
        return new ChangeReview(active, fixedEmphasisMarkers, changedNodeIds, neighbourNodeIds);
    }

    // attrs (change-marks.mjs:50-56): data-change for any of the four states, data-emphasis only for `emphasis === true`.
    static string Attrs(JsonObject? item, string? context)
    {
        var result = "";
        if (item.Str("change") is { } change && ChangeStates.Contains(change)) result += $" data-change=\"{change}\"";
        if (item.Bool("emphasis") == true) result += " data-emphasis=\"\"";
        if (!string.IsNullOrEmpty(context)) result += $" data-change-context=\"{context}\"";
        return result;
    }

    // changeItemAttrs (change-marks.mjs:60-62): marks without context, for parts of a node such as ERD columns.
    public static string ChangeItemAttrs(JsonObject? item) => Attrs(item, null);

    // changeNodeAttrs (change-marks.mjs:64-66)
    public static string ChangeNodeAttrs(ChangeReview review, JsonObject? node) => Attrs(node, review.NodeContext(node));

    // changeEdgeAttrs (change-marks.mjs:68-70)
    public static string ChangeEdgeAttrs(ChangeReview review, JsonObject? edge) => Attrs(edge, review.EdgeContext(edge));

    // changeFrameAttrs (change-marks.mjs:72-74)
    public static string ChangeFrameAttrs(ChangeReview review, JsonObject? frame) => Attrs(frame, review.FrameContext(frame));

    // changeEdgeLabelExtraWidth (change-marks.mjs:87-89)
    public static double ChangeEdgeLabelExtraWidth(JsonObject? item) => IsChangeMarked(item) ? ChangeEdgePrefixPx : 0;

    // renderChangeEdgePrefix (change-marks.mjs:91-94)
    public static string RenderChangeEdgePrefix(JsonObject? item)
    {
        if (!IsChangeMarked(item)) return "";
        var change = item.Str("change")!;
        return $"<tspan class=\"t-change-badge-{change}\" font-weight=\"700\">{BadgeGlyph(change)} </tspan>";
    }

    // Keep the same safety margin when fitting editable text and positioning
    // the badge against existing text.
    public static readonly Pt NodeBadgeClearance = new(NodeBadgeWidth / 2 + ChangeBadgeTextClearance, NodeBadgeHeight / 2 + ChangeBadgeTextClearance);

    // nodeChangeBadgePos (change-marks.mjs:105-127). Upstream's `minTop` default (2) applies to undefined only; a caller
    // passing null or a non-finite value gets the bare top here through NaN (`Number.isFinite`). `avoid` keeps upstream's
    // `false` entries as null.
    public static Pt NodeChangeBadgePos(Rect rect, double rx = 8, double rightInset = 0, double minTop = 2, IReadOnlyList<Rect?>? avoid = null)
    {
        const double halfW = NodeBadgeWidth / 2, halfH = NodeBadgeHeight / 2;
        Pt Place(bool inset)
        {
            var minCenterX = rect.X + Math.Min(rect.Width / 2, (inset ? ChangeBadgeInset : rx + 4) + halfW);
            var maxCenterX = rect.X + rect.Width - Math.Max(inset ? ChangeBadgeInset : rx + 4, rightInset) - halfW;
            var x = Math.Max(minCenterX, maxCenterX);
            var top = inset ? rect.Y + ChangeBadgeInset + halfH : rect.Y;
            var y = double.IsFinite(minTop) ? Math.Max(top, minTop + halfH) : top;
            return new(Round1(x), Round1(y));
        }
        if (avoid is not null && rect.Height >= NodeBadgeHeight * 2 + ChangeBadgeInset * 2)
        {
            var inside = Place(true);
            var (x, y) = NodeBadgeClearance;
            var clear = avoid.All(entry => entry is not { } box
                || inside.X + x <= box.X || box.X + box.Width <= inside.X - x
                || inside.Y + y <= box.Y || box.Y + box.Height <= inside.Y - y);
            if (clear) return inside;
        }
        return Place(false);
    }

    // centredTextBox (change-marks.mjs:131-134): measures `String(text ?? '')`.
    public static Rect CentredTextBox(double cx, double baseline, double fontSize, string? text)
    {
        var width = Utils.TextUnits(text ?? "") * fontSize * 0.62;
        return new(cx - width / 2, baseline - fontSize, width, fontSize * 1.3);
    }

    // frameChangeBadgePos (change-marks.mjs:144-150): after the title, or `fallback` when the badge would pass `maxRight`.
    public static Pt FrameChangeBadgePos(Rect title, double maxRight = double.PositiveInfinity, Pt? fallback = null)
    {
        var left = title.X + title.Width + ChangeFrameBadgeGap;
        if (left + NodeBadgeWidth > maxRight && fallback is { } corner) return corner;
        return new(Round1(left + NodeBadgeWidth / 2), Round1(title.Y + title.Height / 2));
    }

    // frameTitleBox (change-marks.mjs:154-156): measures `text` as given (textUnits treats null as '').
    public static Rect FrameTitleBox(double x, double baseline, double fontSize, string? text) =>
        new(x, baseline - fontSize, Utils.TextUnits(text) * fontSize * 0.62, fontSize * 1.3);

    // changeFrameBadgeWidth (change-marks.mjs:158-160)
    public static double ChangeFrameBadgeWidth(JsonObject? item) => IsChangeMarked(item) ? ChangeFrameBadgeGap + NodeBadgeWidth : 0;

    // renderChangeBadge (change-marks.mjs:164-177). `size` is "node" or "row"; any other value falls back to "node".
    public static string RenderChangeBadge(JsonObject? item, double x, double y, string size = "node", double? fontSize = null)
    {
        if (!IsChangeMarked(item)) return "";
        var change = item.Str("change")!;
        var (width, height, specFontSize) = size == "row" ? (RowBadgeWidth, RowBadgeHeight, RowBadgeFontSize) : (NodeBadgeWidth, NodeBadgeHeight, NodeBadgeFontSize);
        var fs = fontSize ?? specFontSize;
        var left = Js.Num(Round1(x - width / 2));
        var top = Js.Num(Round1(y - height / 2));
        return $"<g data-change-badge=\"{change}\" pointer-events=\"none\">"
            + $"<rect x=\"{left}\" y=\"{top}\" width=\"{Js.Num(width)}\" height=\"{Js.Num(height)}\" rx=\"3\" class=\"c-mask\"/>"
            + $"<rect x=\"{left}\" y=\"{top}\" width=\"{Js.Num(width)}\" height=\"{Js.Num(height)}\" rx=\"3\" class=\"c-change-badge-{change}\" stroke-width=\"1\"/>"
            + $"<text x=\"{Js.Num(Round1(x))}\" y=\"{Js.Num(Round1(y + fs * 0.36))}\" class=\"t-change-badge-{change}\" font-size=\"{Js.Num(fs)}\" font-weight=\"700\" text-anchor=\"middle\">{BadgeGlyph(change)}</text>"
            + "</g>";
    }

    // changeLegendEntries (change-marks.mjs:182-193). `catalog` is the render's LocaleCatalog (translateMessage's catalogs).
    public static List<LegendEntry> ChangeLegendEntries(ChangeReview review, JsonObject? legendConfig, LocaleCatalog catalog, string? locale)
    {
        if (!review.Active || legendConfig.Str("mode") == "hidden") return [];
        return [.. ChangeStates.Select(state => new LegendEntry($"change-{state}", catalog.Translate(locale, $"legend.change.{state}"),
            Present: true, Interactive: false, SwatchWidth: 16, SwatchGap: 8, Change: state))];
    }

    // reviewLegendEntries (change-marks.mjs:202-212). An inactive review returns `entries` itself.
    public static IReadOnlyList<LegendEntry> ReviewLegendEntries(ChangeReview review, IReadOnlyList<LegendEntry> entries, JsonObject? legendConfig,
        IEnumerable<string>? nodeKinds = null)
    {
        if (!review.Active) return entries;
        var colourKinds = new HashSet<string>(nodeKinds ?? [], StringComparer.Ordinal);
        var overrides = legendConfig.Obj("entries");
        var result = new List<LegendEntry>();
        foreach (var entry in entries)
        {
            if (colourKinds.Contains(entry.Kind) && legendConfig.Str("mode") != "all" && overrides.Obj(entry.Kind).Bool("visible") != true) continue;
            if (entry.ClassName is not { } className || !className.StartsWith("a-", StringComparison.Ordinal))
            {
                result.Add(entry);
                continue;
            }
            // `entry.dash || LINE_TYPE_DASH[className]`: an empty dash falls through; with no dash at all the spread keeps the entry's own.
            var dash = !string.IsNullOrEmpty(entry.Dash) ? entry.Dash : LineTypeDash(className);
            result.Add(entry with { ClassName = "a-default", Marker = "arrowhead", Dash = string.IsNullOrEmpty(dash) ? entry.Dash : dash });
        }
        return result;
    }

    // renderChangeLegendSwatch (change-marks.mjs:214-217): null for an entry without a change, so the renderer's own swatch draws it.
    public static string? RenderChangeLegendSwatch(LegendEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Change)) return null;
        return $"<rect x=\"{Js.Num(entry.X)}\" y=\"{Js.Num(entry.Baseline - 9)}\" width=\"16\" height=\"10\" rx=\"2.5\" class=\"c-change-swatch-{Utils.Esc(entry.Change)}\" stroke-width=\"1.5\"/>";
    }

    // fixedMarker (change-marks.mjs:231-236): the template literal's leading newline and indentation are part of the bytes,
    // and Arrowhead.FixedArrowheadScales parses them.
    static string FixedMarker(string id, string tone, bool connector) =>
        $"\n          <marker id=\"{id}\" markerUnits=\"userSpaceOnUse\" viewBox=\"0 0 10 7\" markerWidth=\"{Js.Num(FixedMarkerWidth)}\" markerHeight=\"{Js.Num(FixedMarkerHeight)}\" refX=\"9\" refY=\"3.5\" orient=\"auto\">\n"
        + $"            {(connector ? ConnectorStyle.ChevronMarkerShape(tone) : Utils.TriangleMarkerShape(tone))}\n"
        + "          </marker>";

    // changeMarkerDefinitions (change-marks.mjs:238-246). Connector families draw chevrons and also need change-toned port dots.
    public static string ChangeMarkerDefinitions(ChangeReview review, bool connector = false)
    {
        string[] states = ["added", "modified", "removed"];
        var change = review.Active
            ? string.Concat(states.Select(state => FixedMarker($"arrowhead-change-{state}", $"change-{state}", connector)))
                + (connector ? ConnectorStyle.PortMarkerDefinitions(states.Select(state => $"change-{state}")) : "")
            : "";
        var emphasis = review.FixedEmphasisMarkers
            ? string.Concat(FixedFallbackTones.Select(entry => FixedMarker($"{entry.Id}-fixed", entry.Tone, connector)))
            : "";
        return change + emphasis;
    }

    // changeMarkerFor (change-marks.mjs:251-256). A null fallback (undefined) comes back null when nothing applies.
    public static string? ChangeMarkerFor(JsonObject? item, string? fallback, ChangeReview? review = null)
    {
        if (IsChangeMarked(item)) return $"arrowhead-change-{item.Str("change")}";
        var neutral = review?.Active == true && FallbackTone(fallback) is not null ? "arrowhead" : fallback;
        if (item.Bool("emphasis") == true && FallbackTone(neutral) is not null) return $"{neutral}-fixed";
        return neutral;
    }

    // changeMarkerTone (change-marks.mjs:259-263): the `m-<tone>` of any id changeMarkerFor returns. Other ids lose their
    // first ten characters, as upstream's unchecked `slice('arrowhead-'.length)` does.
    public static string ChangeMarkerTone(string marker)
    {
        if (FallbackTone(marker) is { } tone) return tone;
        var @base = marker.EndsWith("-fixed", StringComparison.Ordinal) ? marker[..^"-fixed".Length] : marker;
        return FallbackTone(@base) ?? (@base.Length >= "arrowhead-".Length ? @base["arrowhead-".Length..] : "");
    }

    // changeStrokeVar (change-marks.mjs:265-267)
    public static string? ChangeStrokeVar(JsonObject? item) => IsChangeMarked(item) ? StrokeVar(item.Str("change")!) : null;
}
