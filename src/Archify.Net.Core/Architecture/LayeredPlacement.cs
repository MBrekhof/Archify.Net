using System.Globalization;
using System.Text.Json.Nodes;

namespace Archify.Net;

// `[name, prepare, retry]`: a tier arrangement to route, and the same ranks closer together.
sealed record LayeredPlan(string Name, Func<PreparedPlacement?> Prepare, Func<PreparedPlacement?>? Tight = null);

// layered-placement.mjs at v3.5.0: the tier arrangements a showcase drawing is chosen from. automaticGeometry is
// ArchitectureCompiler.AutomaticGeometry (ArchitectureInitialPlacement.cs).
sealed class LayeredPlacement
{
    static readonly StationGaps Gaps = GridMeasures.StationGaps;
    static readonly double StationClearance = Gaps.VerticalStart + Gaps.VerticalTip;
    static readonly double CaptionHeight = LayeredText.LabelStation(new JsonObject { ["label"] = "A" }, 0)!.Height;
    static readonly double CompactPitch = CaptionHeight + StationClearance;
    static readonly (double Side, double Top, double Bottom) Insets = ArchitectureCompiler.BoundaryInsets(30, false);
    const double FrameMargin = 20;
    static readonly double LeftMargin = ArchitectureCompiler.Layout.Margin + Insets.Side;
    const double TierSpan = 1312;
    const double MinimumTierWidth = 160;
    const double MinimumColumnGap = 80;

    // `{ keepPitch, outerLane, compact, fallback, alternateWidth }`; `AlternateWidth` null is upstream's undefined (compactWidth).
    sealed record PlanOptions(bool KeepPitch = false, bool OuterLane = false, bool Compact = false, Func<List<List<RankCell>>?>? Fallback = null,
        double? AlternateWidth = null, bool NoAlternate = false);

    // The memoized ranks of one arrangement, shared by its widths.
    sealed class RankSource(Func<List<List<RankCell>>?> place)
    {
        readonly Lazy<List<List<RankCell>>?> ranks = new(place);
        public List<List<RankCell>>? Ranks => ranks.Value;
    }

    readonly List<JsonObject> components, boundaries, authored;
    readonly List<HashSet<string>> wraps;
    readonly bool landscape;
    readonly Func<JsonObject, ResolvedBrand?> brandOf;
    readonly List<LayeredPlan> plans = [];
    readonly HashSet<string> seen = new(StringComparer.Ordinal);
    List<JsonObject> connections = [];
    bool offsets;
    double? compactWidth;
    double longest;
    List<(JsonObject Edge, CaptionStation Label)> captions = [];

    LayeredPlacement(JsonObject arch, bool landscape, Func<JsonObject, ResolvedBrand?> brandOf)
    {
        static List<JsonObject> Objects(JsonNode? list) => [.. list.AsArrayOrEmpty().Select(node => (JsonObject)node!)];
        (components, boundaries, authored) = (Objects(arch["components"]), Objects(arch["boundaries"]), Objects(arch["connections"]));
        wraps = [.. boundaries.Select(frame => frame["wraps"].AsArrayOrEmpty().Select(id => id.Str0()!).ToHashSet())];
        (this.landscape, this.brandOf) = (landscape, brandOf);
    }

    public static List<LayeredPlan> Plans(JsonObject arch, Func<JsonObject, ResolvedBrand?> brandOf, bool landscape = false)
    {
        if (!ArchitectureCompiler.AutomaticGeometry(arch, allowOffsets: !landscape)) return [];
        var placement = new LayeredPlacement(arch, landscape, brandOf);
        return placement.components.Count is < 5 or > 40 || placement.authored.Count > 64
            || placement.authored.Count < (landscape ? placement.components.Count - 1 : 8) ? [] : placement.Plan();
    }

    (CaptionStation Station, double Required) InlineStation(JsonObject edge, CaptionStation label, double gap)
    {
        var (start, tip) = (Gaps.Start, Gaps.Tip);
        foreach (var frame in wraps)
        {
            bool from = frame.Contains(edge.Str("from")!), to = frame.Contains(edge.Str("to")!);
            if (from == to) continue;
            // A singleton's side is exactly one inset away from its port.
            var inset = Insets.Side + (frame.Count == 1 ? RoutingGeometry.READABLE_FRAME_GAP : Gaps.Border);
            if (from) start = Math.Max(start, inset);
            else tip = Math.Max(tip, inset);
        }
        // Mirror a single exposed marker's approach at the rim. Keep the
        // compact gutter between frames and for replies on separate tracks.
        if (wraps.Count > 0 && !LayeredRouting.HasReplyCaption(edge, authored))
        {
            if (start > Gaps.Start && tip == Gaps.Tip) start += tip - Gaps.Border;
            else if (tip > Gaps.Tip && start == Gaps.Start) tip += start - Gaps.Border;
        }
        // Widen a nearly fitting gutter before breaking a caption across lines.
        var compact = label.Width + start + tip > gap + Gaps.Start ? LayeredText.LabelStation(edge, gap)! : label;
        var station = compact.Width < label.Width ? compact : label;
        return (station, station.Width + start + tip);
    }

    static double[] ColumnOffsets(double[] gaps, double gap, double available)
    {
        // A measured caption can use more than its share. Divide the balance
        // among the remaining gutters without squeezing that caption.
        var lane = gap;
        var widest = gaps.OrderDescending().ToList();
        for (var i = 0; i < widest.Count; i++)
        {
            lane = Math.Min(lane, Math.Max(MinimumColumnGap, Math.Floor(available / (gaps.Length - i))));
            if (widest[i] <= lane) break;
            available -= widest[i];
        }
        var offsets = new double[gaps.Length + 1];
        for (var i = 0; i < gaps.Length; i++) offsets[i + 1] = offsets[i] + Math.Max(lane, gaps[i]);
        return offsets;
    }

    // Use the same width within a drawing and align card centers within each
    // tier. Only the actual text contributes to a card's height.
    PreparedPlacement? Measure(List<List<RankCell>> ranks, double? rowPitch, double? widthOverride, bool outerLane, bool compact)
    {
        var columns = ranks.SelectMany(row => row).Select(n => n.X).ToList();
        var (left, right) = (Js.MinOf(columns), Js.MaxOf(columns));
        var cols = (int)Math.Ceiling(right - left + 1);
        var gap = compact ? MinimumColumnGap
            : cols <= 3 ? Math.Max(108, Math.Min(194, Math.Ceiling(longest) + 54))
            : cols == 4 ? (landscape ? 120 : 158) : cols == 5 ? 112 : 45;
        var rankOf = new Dictionary<string, (int I, double X)>(StringComparer.Ordinal);   // lookup only
        for (var i = 0; i < ranks.Count; i++) foreach (var n in ranks[i]) rankOf[n.Id] = (i, n.X - left);
        double top = 69;
        // On the height retry, spend spare top margin on the same marker
        // clearance as an inline caption without growing the drawing.
        if (rowPitch is not { } pitch)
        {
            var spare = top - Insets.Top - FrameMargin;
            var extra = Math.Floor(spare / Math.Max(1, ranks.Count - 1));
            pitch = Math.Min(CompactPitch + extra, CaptionHeight + Gaps.Start + Gaps.Tip);
            top -= (pitch - CompactPitch) * (ranks.Count - 1);
        }
        var spacing = ranks.Select(_ => pitch).ToArray();
        // A lone return beside the last frame only needs its rim clearance
        // unless a caption on an adjacent vertical link requires more room.
        if (compact && ranks[^1].Count == 1 && ranks[^1][0].Frame is null && ranks.Count > 1 && ranks[^2].Any(n => n.Frame is not null)) spacing[^1] = 0;
        var gaps = new double[cols - 1];
        var stations = new JsMap<JsonObject, CaptionStation>();
        foreach (var (edge, label) in captions)
        {
            var (a, b) = (rankOf[edge.Str("from")!], rankOf[edge.Str("to")!]);
            if (a.I == b.I && Math.Abs(a.X - b.X) == 1 && !Geometry.HasAuthoredLabelPlacement(edge))
            {
                // A staggered pair spans parts of two gutters. Reserve both
                // before measuring the cards and interpolating their positions.
                var start = Math.Min(a.X, b.X);
                var (station, required) = InlineStation(edge, label, gap);
                for (var i = (int)Math.Floor(start); i <= Math.Ceiling(start); i++) gaps[i] = Math.Max(gaps[i], required);
                stations.Set(edge, station);
            }
            if (a.X != b.X || Math.Abs(a.I - b.I) != 1) continue;
            var lower = Math.Max(a.I, b.I);
            var clearance = LayeredRouting.HasReplyCaption(edge, authored) ? 2 * Gaps.VerticalTip : StationClearance;
            spacing[lower] = Math.Max(spacing[lower], label.Height + clearance);
        }
        var offsetsX = ColumnOffsets(gaps, gap, TierSpan - cols * LayeredText.BaseTierWidth);
        var budget = Math.Floor((TierSpan - offsetsX[^1]) / cols / 2) * 2;
        if (budget < MinimumTierWidth) return null;
        var width = widthOverride is { } fixedWidth ? Math.Min(budget, fixedWidth) : LayeredText.TierWidth(components, budget);
        // Empty gutters can force the reader to scale down the whole diagram,
        // including the title rails. Preserve measured card and caption widths.
        if (boundaries.Count > 0)
        {
            var framedEnd = ranks.Any(row => row.Any(n => n.X == right && n.Frame is not null));
            var rightMargin = framedEnd ? LeftMargin : ArchitectureCompiler.Layout.Margin;
            var available = ArchitectureReading.AreaWidth - LeftMargin - rightMargin - cols * width;
            if (offsetsX[^1] > available) offsetsX = ColumnOffsets(gaps, gap, available);
        }
        if (LayeredText.TierCards(components, width, brandOf) is not { } boxes) return null;
        // A wider caption should not turn a single-line title into a taller
        // card. Let a layout with fewer columns handle that case.
        if (width < LayeredText.BaseTierWidth)
        {
            bool Wrapped(JsMap<string, Box> cards, JsonObject c) => cards.Get(c.Str("id")!)!.ChannelRows!.Rows.Title.Parts is not null;
            var wrapped = components.Where(c => Wrapped(boxes, c)).ToList();
            var baseline = LayeredText.TierCards(wrapped, LayeredText.BaseTierWidth, brandOf);
            if (baseline is null || wrapped.Any(c => !Wrapped(baseline, c))) return null;
        }
        var rows = new List<(double Y, double Bottom)>();
        // In a landscape retry the header inset still clears a bare return
        // track. The router can put its caption beside the frame instead.
        var y = top + (outerLane && !landscape && ranks[0].Any(n => n.Frame is not null) ? CaptionHeight : 0);
        JsonObject? previous = null;
        foreach (var rank in ranks)
        {
            var frame = rank.Find(n => n.Frame is not null)?.Frame;
            // In tight tiers a caption between frames needs a clear strip between
            // the previous bottom rim and the following title rail.
            if (rows.Count > 0) y += spacing[rows.Count];
            if (rows.Count > 0 && previous != frame) y += previous is not null && frame is not null ? 40 : 36;
            var height = Js.MaxOf(rank.Select(n => boxes.Get(n.Id)!.Height));
            var cy = y + height / 2;
            foreach (var node in rank)
            {
                var box = boxes.Get(node.Id)!;
                var col = node.X - left;
                var start = (int)Math.Floor(col);
                var offset = offsetsX[start] + (col - start) * (offsetsX[(int)Math.Ceiling(col)] - offsetsX[start]);
                var x = LeftMargin + col * width + offset;
                (box.X, box.Y, box.Cx, box.Cy) = (x, cy - box.Height / 2, x + width / 2, cy);
            }
            previous = frame;
            rows.Add((y, y + height));
            y += height;
        }
        PreparedPlacement? Route(JsMap<string, Box> placed, List<ArchBoundary> frames, bool lane)
        {
            var cards = new JsMap<string, LayerCard>();
            foreach (var (id, box) in placed.Entries) cards.Set(id, new(box, rankOf[id].I));
            return LayeredRouting.RouteLayers(cards, rows, stations, lane, grid: false, connections, frames) is { } router ? new(placed, router) : null;
        }
        // Even one frame can enclose an unrelated card in a mixed row.
        // Fit the rims before routing so stations move with their cards.
        if (boundaries.Count == 0) return Route(boxes, [], lane: false);
        var options = new FrameOptions(WhollyInferred: true, EnforcesTitle: true);
        var bounds = ArchitectureCompiler.FrameBounds(boundaries, boxes, options);
        if (ArchitectureCompiler.FrameConflicts(boxes, bounds)) return null;
        var fitted = ArchitectureCompiler.RefitBoxesToMargin(boxes, bounds.Select(b => (Rect)b), (FrameMargin, FrameMargin), maximumShift: 0);
        var first = components[0].Str("id")!;
        var dy = fitted.Get(first)!.Y - boxes.Get(first)!.Y;
        rows = [.. rows.Select(row => (row.Y + dy, row.Bottom + dy))];
        return Route(fitted, ArchitectureCompiler.FrameBounds(boundaries, fitted, options), outerLane);
    }

    void Add(string name, double pitch, Func<List<List<RankCell>>?> place, PlanOptions? options = null)
    {
        var (keepPitch, outerLane, compact, fallback, alternateWidth, noAlternate) = options ?? new();
        alternateWidth = noAlternate ? null : alternateWidth ?? compactWidth;
        // Share each rank search across widths, but tighten only the ranks
        // that actually routed at this width.
        var primary = new RankSource(place);
        var alternate = fallback is null ? null : new RankSource(fallback);
        foreach (var (planName, widthOverride) in alternateWidth is null ? [(name, null)] : new[] { (name, (double?)null), (name + "-compact", alternateWidth) })
        {
            var selected = primary;
            PreparedPlacement? Build(double? rowPitch)
            {
                if (selected.Ranks is not { } ranks) return null;
                static string N(double? value) => value?.ToString("R", CultureInfo.InvariantCulture) ?? "";
                var key = $"{N(widthOverride)}|{N(rowPitch)}|{outerLane}|{compact}|" + string.Join('|', ranks.Select(row =>
                    string.Concat(row.Select(n => $"{n.Id.Length}:{n.Id}@{N(n.X)},"))));
                return seen.Add(key) ? Measure(ranks, rowPitch, widthOverride, outerLane, compact) : null;
            }
            PreparedPlacement? Prepare()
            {
                var plan = Build(pitch);
                if (plan is not null || alternate is null) return plan;
                selected = alternate;
                return Build(pitch);
            }
            plans.Add(new(planName, Prepare, keepPitch || offsets ? null : () => Build(null)));
        }
    }

    // Keep the number of full routing passes bounded. Compare a few
    // longer forward hierarchies with tight tiers and with arrangements
    // that leave a lane beside each frame for its external endpoints.
    void Fold(RankGraph graph, int seed, int cols, int extra, double flow, double pitch, RankOptions? options = null)
    {
        var name = options?.Side is not null ? "beside-frame-" : options?.Anchor == true ? "compact-tiers-" : "folded-tiers-";
        Add(name + seed, pitch, () => ComponentRanks.CompactRanks(graph, cols, extra, flow, seed, options));
    }

    void BesideFrame(RankGraph graph) => Fold(graph, 3, 4, 0, 0.5, 94, new() { Side = "inline", Anchor = true });

    List<LayeredPlan> PeerPlans(string name, PeerGroups columns, double naturalWidth)
    {
        var widths = new List<double> { naturalWidth, Math.Min(naturalWidth, 220), Math.Min(naturalWidth, 200) };
        if (compactWidth is { } narrower) widths.Insert(1, narrower);
        return [.. widths.Distinct().Select(width =>
            new LayeredPlan(name + Js.Num(width), () => PeerColumns.Place(components, authored, columns, width, brandOf)))];
    }

    List<LayeredPlan> Plan()
    {
        offsets = authored.Any(Geometry.HasAuthoredLabelPlacement);
        var (found, ordered, entryPlans) = ComponentRanks.LayeredGraph(components, boundaries, authored, offsets);
        if (found is not { } graph || (landscape && graph.Nested)) return [];
        connections = ordered;
        var fan = !landscape && !offsets ? PeerColumns.FanColumns(graph) : null;
        var naturalWidth = LayeredText.TierWidth(components);
        compactWidth = LayeredText.CompactTierWidth(components, naturalWidth);
        if (fan is not null) return PeerPlans("fan-", fan, naturalWidth);
        longest = Js.MaxOf(authored.Select(e => TextFit.MinimumNodeTextWidth(e.Str("label"), 11)));
        captions = [.. authored.Where(e => e["label"].Truthy()).Select(e => (e, LayeredText.LabelStation(e, 0)!))];
        if (landscape) PlanLandscape(graph);
        else if (PlanTiers(graph, entryPlans, naturalWidth) is { } peers) return peers;
        return plans;
    }

    void PlanLandscape(RankGraph graph)
    {
        const int cols = 4;
        // Leave a second caption track in a dense grid. A request and its
        // reply count as a single link when estimating the branching.
        Add("columns", graph.Links.Count > graph.Nodes.Count ? 94 : 78, () => ComponentRanks.ColumnRanks(graph, cols));
        // Try tighter columns before a folded path can satisfy the height limit.
        if (ComponentRanks.FoldedPathRanks(graph, cols) is { } path) Add("folded-path", 72, () => path);
        if (boundaries.Count == 1)
        {
            Add("through-frame", 60, () => ComponentRanks.ThroughFrameRanks(graph), new(KeepPitch: true, OuterLane: true));
            if (ComponentRanks.ServiceRowRanks(graph, cols) is { } services) Add("service-row", 64, () => services, new(OuterLane: true, Compact: true));
        }
        if (ComponentRanks.CallerRanks(graph, cols) is { } callers) Add("callers", 64, () => callers, new(OuterLane: true));
        if (ComponentRanks.SourceFrameRanks(graph, cols) is { } source) Add("source-frame", 64, () => source, new(OuterLane: true));
        var entry = new RankOptions { Anchor = true, EntryRow = true };
        Add("entry-row", 72, () => ComponentRanks.CompactRanks(graph, cols, 0, 0.5, 0, entry));
        if (graph.Nodes.Count > 2 * cols)
        {
            Add("entry-row-clear", 72, () => ComponentRanks.CompactRanks(graph, cols, 0, 0.5, 0, entry with { ClearSpans = true }));
            Add("entry-row-branch", 72, () => ComponentRanks.CompactRanks(graph, cols, 0, 0.5, 1, entry with { Alternate = true }));
        }
        if (boundaries.Count < 3) return;
        Add("adjacent-frames", 78, () => ComponentRanks.CompactRanks(graph, cols, 0, 1, 0, new() { Anchor = true, Side = "adjacent" }));
        foreach (var width in new[] { cols, cols - 1 })
        {
            var rows = ComponentRanks.FlowFrameRanks(graph, width);
            Add($"flow-frames-{width}", CompactPitch, () => rows, new(KeepPitch: true, OuterLane: true,
                Fallback: () => ComponentRanks.FlowFrameRanks(graph, width, relaxed: true)));
            if (rows is not null && ComponentRanks.ForwardForkRanks(graph, rows) is { } forward)
                Add($"forward-fork-{width}", CompactPitch, () => forward, new(KeepPitch: true, OuterLane: true, AlternateWidth: MinimumTierWidth));
        }
    }

    // A list replaces every plan: two services face each other across their peers.
    List<LayeredPlan>? PlanTiers(RankGraph graph, List<EntryPlan>? entryPlans, double naturalWidth)
    {
        var entries = graph.Links.Where(l => l.A.Source && l.A.Frame is null && l.B.Frame is null && l.B.Out.Any(n => n.Frame is not null)).ToList();
        Js.Sort(entries, (u, v) => u.B.Out.Count - v.B.Out.Count is not 0 and var order ? order : (v.Main ? 1 : 0) - (u.Main ? 1 : 0));
        var entry = entries.FirstOrDefault();
        var canMix = !offsets && !graph.Nested;
        if (entryPlans is not null)
        {
            // When every tier has a frame, its rim already provides clearance.
            var pitch = graph.Nodes.All(n => n.Frame is not null) ? CompactPitch : 64;
            foreach (var (name, ranks, options) in entryPlans)
                Add(name, options?.Pitch ?? pitch, () => ranks, new(OuterLane: options?.OuterLane == true, Compact: options?.Compact ?? true,
                    AlternateWidth: ranks!.Any(row => row.Count == 5) ? MinimumTierWidth : null, NoAlternate: options?.NoAlternate == true));
        }
        // The ordinary tree planner can stack both the entry chain and every
        // local caller above the service. Try the side lane even for a tree.
        if (authored.Count < components.Count)
        {
            if (entry is not null && canMix) BesideFrame(graph);
            return null;
        }
        if (canMix && ComponentRanks.SplitPairRanks(graph) is { } pair) Add("split-pair", 78, () => pair, new(Compact: pair[0].Count > 1));
        var hubs = graph.Nodes.Where(n => n.Out.Count >= 3).ToList();
        Js.Sort(hubs, (a, b) => b.Out.Count - a.Out.Count);
        var common = hubs.Count > 1 ? hubs[1].Out.Where(hubs[0].Out.Contains).ToList() : [];
        if (common.Count >= 3)
        {
            if (!offsets && PeerColumns.Facing(graph, hubs[0], hubs[1]) is { } peers) return PeerPlans("facing-peers-", new(peers), naturalWidth);
            var split = PeerColumns.SharedDependencies(graph, hubs[0], hubs[1], common);
            if (split is not null && boundaries.Count == 0)
            {
                foreach (var inset in new[] { 1, 2 }) Add($"shared-dependencies-{inset}", 60, () => PeerColumns.SharedRanks(split, inset));
                if (!offsets && longest > 2 * 160) plans.Add(new("dependency-columns", () => DependencyColumns.Place(components, authored, split, brandOf)));
            }
            else if (split is not null && canMix)
                Add("shared-frame", 64, () => PeerColumns.SharedFrameRanks(graph, split), new(Compact: true,
                    Fallback: () => PeerColumns.SharedFrameRanks(graph, split, aligned: true)));
        }
        // Compare a depth-first hierarchy with shorter folded layouts. Limit
        // the number of columns so even a full row leaves legible text space.
        var wide = components.Count > 12 ? 5 : 4;
        var narrow = wide - 1;
        if (canMix && boundaries.Count > 0)
        {
            if (ComponentRanks.EntryLaneRanks(graph, 4) is { } lane) Add("entry-lane", 64, () => lane, new(OuterLane: true, Compact: true));
            if (ComponentRanks.FeedbackRanks(graph, wide) is { } feedback) Add("feedback", CompactPitch, () => feedback, new(KeepPitch: true, Compact: true));
        }
        // Captions too long for even four ordinary lines need room in the
        // vertical gaps between tiers. Leave space for a second line of traffic.
        if (longest > 4 * 160)
        {
            Add("wide-captions", 148, () => ComponentRanks.CompactRanks(graph, wide, 2, 2, 2));
            Add("wide-captions-staggered", 166, () => ComponentRanks.LayeredRanks(graph, narrow, 2));
        }
        // Frame titles and rims already separate the bands. Extra ranks in
        // every frame make a tall drawing and multiply the bypass routes.
        var manyFrames = boundaries.Count > 2;
        foreach (var (cols, extra, pitch) in manyFrames ? [(wide, 2, 78)] : new[] { (wide, 2, 78), (narrow, 1, 78), (wide, 3, 104) })
            Add($"tiers-{cols}-{extra}", pitch, () => ComponentRanks.LayeredRanks(graph, cols, extra));
        // A one-card boundary needs no rank of its own. Let it trade places
        // with unframed neighbors and check the resulting rims before routing.
        var mixedFrames = boundaries.Count > 1 && graph.Nodes.Any(n => n.Frame is null);
        if (canMix && mixedFrames && wraps.Any(frame => frame.Count == 1))
        {
            var mixed = graph with { Groups = [graph.Nodes] };
            Add("mixed-frames", 78, () => ComponentRanks.CompactRanks(mixed, wide, 0, 2, 0));
            Add("mixed-frames-balanced", 78, () => ComponentRanks.CompactRanks(mixed, wide, 0, 1, 1));
            Add("mixed-frames-clear", 78, () => ComponentRanks.CompactRanks(mixed, wide, 0, 0.5, 0, new() { Anchor = true, ClearSpans = true }));
        }
        if (canMix && (manyFrames || mixedFrames))
        {
            if (manyFrames)
            {
                if (ComponentRanks.HubFrameRanks(graph) is { } hub) Add("hub-frames", 78, () => hub, new(OuterLane: true, Compact: true));
                if (ComponentRanks.ApproachRanks(graph) is { } approach) Add("approach", CompactPitch, () => approach, new(KeepPitch: true, Compact: true));
            }
            if (ComponentRanks.SharedSinkRanks(graph, wide) is { } ranks) Add("shared-sink", 78, () => ranks, new(OuterLane: true));
            else
            {
                var packed = ComponentRanks.PackedFrameRanks(graph, wide);
                if (packed is not null)
                    Add("packed-siblings", CompactPitch, () => packed, new(KeepPitch: true, OuterLane: mixedFrames, Compact: mixedFrames));
                // Fold a full band once if a narrower grid can keep every straight
                // connection clear. Leave room for a return and an outside approach.
                if (packed?.Any(row => row.Count > narrow) == true
                    && ComponentRanks.PackedFrameRanks(graph, narrow, clearSpans: true) is { } folded)
                    Add("packed-siblings-narrow", CaptionHeight + 2 * Gaps.Tip, () => folded, new(KeepPitch: true, OuterLane: true));
            }
        }
        var anchored = new RankOptions { Anchor = true };
        Fold(graph, 0, wide, 2, 2, 78);
        if (!manyFrames)
        {
            Fold(graph, 1, narrow, 1, 0.8, 104);
            Fold(graph, 2, wide, 1, 2.5, 104);
            Fold(graph, 5, wide + 1, 1, 1, 78);
            Fold(graph, 7, narrow, 1, 0.25, 78);
            // Keep callbacks close to the caller. The frame insets already
            // separate the entry tier from the services answering it.
            Fold(graph, 3, narrow, 0, 0.5, canMix && graph.HasCallbacks ? CompactPitch : 94, anchored);
        }
        Fold(graph, 8, wide, 1, 0.5, 78, anchored);
        // An extra row in every narrow region quickly adds a screenful of height.
        if (!manyFrames && graph.Groups.Count <= 3) Fold(graph, 11, narrow, 1, 0.7, 78, anchored);
        if (boundaries.Count == 0) return null;
        // Compare ordinary spacing with extra room for the forwarding elbow
        // when the caller and gateway only need to skirt one service frame.
        if (entry is not null)
        {
            var ranks = ComponentRanks.CompactRanks(graph, wide, 0, 0.3, 13, new() { Entry = new(entry.A, entry.B) });
            Add("gateway", 114, () => ranks, new(KeepPitch: true));
            if (canMix && boundaries.Count == 1) Add("gateway-inline", 78, () => ranks, new(KeepPitch: true));
        }
        if (!manyFrames) BesideFrame(graph);
        Fold(graph, 9, 4, 0, 0.25, 84, new() { Side = "top", Anchor = true });
        Fold(graph, 5, 5, 1, 1, manyFrames ? CompactPitch : 94, new() { Side = "split", Anchor = true });
        if (!manyFrames) Fold(graph, 4, 5, 0, 0.3, 108, new() { Side = "top" });
        return null;
    }
}
