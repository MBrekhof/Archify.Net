using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Archify.Net;

// workflow-compiler.mjs:170 `automaticNodeWidths` (R8): a WeakMap keyed by the node object, rewritten by every
// canonicalReadableWorkflow. One per top-level compile, handed to the nested ones; never a field on WorkflowDoc.
// Beside it the measured rows of a card, keyed by the same node (upstream's `semanticRows` Symbol property).
internal sealed class WorkflowWidths
{
    readonly ConditionalWeakTable<JsonObject, StrongBox<double>> table = new();
    public double? Get(JsonObject node) => table.TryGetValue(node, out var width) ? width.Value : null;
    public void Set(JsonObject node, double width) => table.AddOrUpdate(node, new StrongBox<double>(width));
    public void Remove(JsonObject node) => table.Remove(node);   // `delete`

    readonly ConditionalWeakTable<JsonObject, WorkflowCard> cards = new();
    public WorkflowCard? Card(JsonObject node) => cards.TryGetValue(node, out var card) ? card : null;
    public void SetCard(JsonObject node, WorkflowCard card) => cards.AddOrUpdate(node, card);
}

// :114-121. `request` is upstream's request object (kind, fromCol/toCol/minimum or minimum, edge, from, to, attemptedCandidateFamilies,
// candidateCount), read back by compileWithLayoutFeedback (:5758-5792) and feedbackFailure (:5646-5664).
internal sealed class WorkflowLayoutFeedback(JsonObject request)
    : Exception($"Workflow layout requires {WorkflowModel.Tpl(request, "kind")} feedback.")
{
    public JsonObject Request { get; } = request;
    public string? Kind => Request.Str("kind");
}

// workflow-compiler.mjs clusters A (:80-232), B (:233-661) and C (:672-856): module constants, node helpers, the readable-v2
// rank layout, canonical order and the semantic contract. compilerFailure (:663) belongs to the compile result (Task 7).
internal static partial class WorkflowModel
{
    public static readonly double[] LegacyColumnCenters = [88, 220, 300, 430, 500, 625];
    public static readonly string[] ReadableCandidateCostPriority = [
        "properCrossingCount", "unrelatedBendContactCount", "sharedCorridorPx", "laterArrivalBlockCount", "exceptionOutlineDeficit", "laneEscapePx",
        "automaticForwardReversePx", "labelRouteClearanceDeficit", "parallelTrackDeficit", "interiorPreferred28Deficit", "excessiveVerticalTravelPx",
        "bendCount", "laneBorderDeficit", "stretchMilli", "canvasGrowthPx", "portDisplacementMilli", "legacyCoordinateDisplacement", "stableCandidateOrdinal",
    ];
    public const int MaxReadableLayoutFeedbackRounds = 3;
    public const double GroupFrameTopInset = 8, GroupFrameBottomInset = 4, GroupLabelBaselineOffset = -2, GroupLabelMaskAscent = 10,
        GroupLabelMaskH = 14, GroupNodeInset = 4;
    public static class HardRouteRhythm { public const double Direct = 28, Endpoint = 8, Interior = 16; }

    // ---------------------------------------------------------------- JS value semantics shared by the workflow files
    // ponytail: undefined and null collapse to C# null in these helpers; ids, lanes and endpoints are schema-required strings.

    internal static bool Truthy(double value) => value != 0 && !double.IsNaN(value);
    internal static bool IsInteger(double? value) => value is { } d && double.IsFinite(d) && d == Math.Floor(d);
    // `colXs[col]`: undefined (→ NaN in arithmetic) unless col is an index of the array.
    internal static double ColAt(IReadOnlyList<double> colXs, double? col) => IsInteger(col) && col >= 0 && col < colXs.Count ? colXs[(int)col!.Value] : double.NaN;
    // `${object.key}`: "undefined" for a missing key.
    internal static string Tpl(JsonObject? o, string key) => o is not null && o.TryGetPropertyValue(key, out var value) ? Js.PrimitiveString(value) : "undefined";
    // `a.x || a.y` on two text fields, rendered into a template.
    internal static string TplOr(JsonObject o, string first, string second) => o[first].Truthy() ? Js.PrimitiveString(o[first]) : Tpl(o, second);
    // A Map/Set key for a JSON id value: the string itself, a tagged form for anything else.
    internal static string IdKey(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : "\u0000" + Js.Stringify(value);
    // JS `===` on two JSON values.
    internal static bool StrictEquals(JsonNode? a, JsonNode? b) => (a, b) switch
    {
        (null, null) => true,
        (JsonValue x, JsonValue y) when x.TryGetValue<string>(out var p) => y.TryGetValue<string>(out var q) && p == q,
        (JsonValue x, JsonValue y) when x.TryGetValue<bool>(out var p) => y.TryGetValue<bool>(out var q) && p == q,
        (JsonValue x, JsonValue y) => x.GetValueKind() == System.Text.Json.JsonValueKind.Number && y.GetValueKind() == System.Text.Json.JsonValueKind.Number && x.D() == y.D(),
        _ => ReferenceEquals(a, b),
    };
    // `Number(value) || 0`.
    internal static double NumberOr0(JsonNode? value)
    {
        var number = value switch
        {
            null => 0,   // Number(null) and Number(undefined) || 0
            JsonValue v when v.TryGetValue<string>(out var s) => Js.ToNumber(s),
            JsonValue v when v.TryGetValue<bool>(out var b) => b ? 1 : 0,
            JsonValue v when v.GetValueKind() == System.Text.Json.JsonValueKind.Number => v.D(),
            _ => double.NaN,   // ponytail: objects/arrays; the schema types yOffset as a number
        };
        return Js.Or(number, 0);
    }
    internal static double Col(JsonObject node) => node.Num("col") ?? double.NaN;
    static IEnumerable<string> StringsOf(JsonNode? value) => value.AsArrayOrEmpty().Select(Js.PrimitiveString);

    // ---------------------------------------------------------------- A (:108-231)

    public static double HardRouteSegmentMinimum(IReadOnlyList<Pt> points, int index) => points.Count == 2 ? HardRouteRhythm.Direct
        : index == 0 || index == points.Count - 2 ? HardRouteRhythm.Endpoint : HardRouteRhythm.Interior;

    public static ReadableLayout CreateLegacyLayout() => new() { Contract = "fixed-v1", LaneW = 640, ColXs = [.. LegacyColumnCenters], DefaultViewBoxWidth = 720 };

    // The craft cards: a showcase draft without any authored geometry, with a main path or a card that asks for a tile.
    public static bool UsesWorkflowCraft(WorkflowDoc w) => UsesWorkflowCraft(w, w.Meta.Str("quality_profile"));
    public static bool UsesWorkflowCraft(WorkflowDoc w, string? qualityProfile) => w.SchemaVersion == 2
        && qualityProfile == "showcase"
        && w.Layout is null
        && !w.Meta["viewBox"].Truthy()
        && !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(w)
        && !w.Nodes.Any(node => double.IsFinite(node.Num("width") ?? double.NaN) || double.IsFinite(node.Num("height") ?? double.NaN) || node.ContainsKey("yOffset"))
        && !w.Edges.Any(edge => RouteOrAuto(edge) != "auto" || edge["fromSide"].Truthy() || edge["toSide"].Truthy())
        && (w.MainPath is { Count: >= 2 } || w.Nodes.Any(node => node["icon"].Truthy() || node["tone"].Truthy()));

    public static EdgeCaption WorkflowEdgeCaptionBox(JsonObject edge, Pt point, bool wrap = true, bool craft = false) => craft
        ? WrappedLines.EdgeCaptionBox(edge, point, wrap, spacious: true, wrapUnits: 14, preferredUnits: 12)
        : WrappedLines.EdgeCaptionBox(edge, point, wrap);

    public static bool HasAbsoluteWorkflowPins(WorkflowDoc w) => w.Edges.Any(edge => edge["via"] is JsonArray || edge["labelAt"] is JsonArray
        || edge.ContainsKey("channelX") || edge.ContainsKey("channelY"));

    public static bool HasVerticalStack(WorkflowDoc w)
    {
        var offsetsByLaneAndColumn = new JsMap<string, JsSet<double>>();
        foreach (var node in w.Nodes)
        {
            if (!IsInteger(node.Num("col"))) continue;
            var key = $"{Tpl(node, "lane")}\u0000{Tpl(node, "col")}";
            var offsets = offsetsByLaneAndColumn.Get(key) ?? new JsSet<double>();
            offsets.Add(NumberOr0(node["yOffset"]));   // `|| 0` never yields -0, so SameValueZero is plain equality here
            if (offsets.Count > 1) return true;
            offsetsByLaneAndColumn.Set(key, offsets);
        }
        return false;
    }

    public static bool UsesIndependentLaneMeasurement(WorkflowDoc w) =>
        HasVerticalStack(w) && !w.Meta["viewBox"].Truthy() && !HasAbsoluteWorkflowPins(w);

    // A readable-v2 node without an authored width grows to fit its label, up to 200px; a sublabel or tag that would not fit even
    // at 6px also grows it to fit at its preferred 8px or 7px. null is upstream's `null` (no growth past 92px).
    public static double? AutomaticNodeWidth(JsonObject node)
    {
        var labelWidth = Math.Max(92, Math.Ceiling((Utils.TextUnits(node.Str("label")) * 6.8 - 6) / 4) * 4);
        var fitted = labelWidth;
        foreach (var (text, size) in new[] { (node.Str("sublabel"), 8.0), (node.Str("tag"), 7.0) })
        {
            if (string.IsNullOrEmpty(text) || TextFit.MinimumNodeTextWidth(text, 6) <= TextFit.AvailableNodeTextWidth(labelWidth)) continue;
            fitted = Math.Max(fitted, Math.Ceiling((TextFit.MinimumNodeTextWidth(text, size) + labelWidth - TextFit.AvailableNodeTextWidth(labelWidth)) / 4) * 4);
        }
        return fitted > 92 ? Math.Min(200, fitted) : null;
    }

    public static double AuthoredNodeWidth(JsonObject node, WorkflowWidths widths) =>
        node.Num("width") is { } width && double.IsFinite(width) ? width : widths.Get(node) ?? 92;

    static string NodeWidthContributor(JsonObject node, WorkflowWidths widths) => $"node {Tpl(node, "id")} width {Js.Num(AuthoredNodeWidth(node, widths))}px";

    public static double AuthoredNodeHeight(JsonObject node, bool craft = false) =>
        node.Num("height") is { } height && double.IsFinite(height) ? height
            : craft ? (node["tag"].Truthy() ? 82 : node["sublabel"].Truthy() ? 72 : 58) : node["tag"].Truthy() ? 68 : 52;

    // Phase headings and individual lines inside channel stations never wrap again.
    public static double WorkflowLabelWidth(string? label, JsonObject? edge = null, bool wrap = true, bool craft = false) => edge is not null && wrap
        ? WorkflowEdgeCaptionBox(edge, new(0, 0), craft: craft).Rect.Width
        : Math.Max(30, Utils.TextUnits(label) * 4.8 + 10) + ChangeMarks.ChangeEdgeLabelExtraWidth(edge);

    // The heading of a phase beside the first card of its run in a folded layout.
    public static (JsonObject Phase, double Cx, double Baseline, Rect Rect)? PhaseRunLabel(ReadableLayout layout, Box node)
    {
        if (layout.PhaseStarts?.Get(node.Id) is not { } phase) return null;
        var width = layout.PhaseSpans!.Get(phase)!.Width;
        // A folded run has a caption gutter so vertical handoffs can enter the
        // top of its first card. The ordered rail has room above the card.
        var cx = layout.PhaseLabelX ?? node.Cx;
        var baseline = layout.PhaseLabelX is null ? node.Y - 12 : node.Cy + 3;
        return (phase, cx, baseline, new(cx - width / 2, baseline - 11, width, 15));
    }

    public static (double X, double Width, double Cx) ReadableGroupBounds(WorkflowDoc w, JsonObject group, IReadOnlyList<double> colXs, WorkflowWidths widths)
    {
        var fromCol = group.Num("fromCol");
        var toCol = group.Num("toCol");
        if (!IsInteger(fromCol) || !IsInteger(toCol) || fromCol < 0 || fromCol > toCol || toCol >= colXs.Count) return (0, 0, 0);
        var start = colXs[(int)fromCol!.Value] - 50;
        var end = colXs[(int)toCol!.Value] + 50;
        var naturalWidth = end - start;
        var minimumWidth = Utils.TextUnits(group.Str("label")) * 5.6 + 20;
        var width = Math.Max(naturalWidth, minimumWidth);
        var left = fromCol == toCol && width > naturalWidth ? start : (start + end - width) / 2;
        var right = left + width;
        foreach (var node in w.Nodes)
        {
            var col = node.Num("col");
            if (!StrictEquals(node["lane"], group["lane"]) || !IsInteger(col) || col < fromCol || col > toCol || col < 0 || col >= colXs.Count) continue;
            var halfWidth = AuthoredNodeWidth(node, widths) / 2;
            left = Math.Min(left, colXs[(int)col!.Value] - halfWidth - GroupNodeInset);
            right = Math.Max(right, colXs[(int)col.Value] + halfWidth + GroupNodeInset);
        }
        width = right - left;
        return (left, width, left + width / 2);
    }

    internal static bool VerticalIntervalsOverlap(JsonObject a, JsonObject b, double clearance) =>
        Math.Abs(NumberOr0(a["yOffset"]) - NumberOr0(b["yOffset"])) < AuthoredNodeHeight(a) / 2 + AuthoredNodeHeight(b) / 2 + clearance;

    // workflow-layout.mjs:89 workflowEdgeStrokeWidth: `edge.width || (edge.variant === 'emphasis' ? 1.8 : 1.4)`.
    public static double WorkflowEdgeStrokeWidth(JsonObject edge) => Js.Or(edge.Num("width"), edge.Str("variant") == "emphasis" ? 1.8 : 1.4);

    // workflow-layout.mjs:93-101. Shared arrow markers end at refX=9 in stroke-width units (ARROWHEAD_BACK_LENGTH).
    public static double AutomaticStackGap(JsonObject edge, bool craft = false)
    {
        var arrowheadLength = 9 * (craft && edge.Str("variant") == "emphasis" ? CraftEmphasisStroke : WorkflowEdgeStrokeWidth(edge));
        const double visibleStem = HardRouteRhythm.Endpoint + 1;   // Leave room for the source box stroke.
        if (!edge["label"].Truthy()) return Math.Max(HardRouteRhythm.Direct, Math.Ceiling(arrowheadLength + visibleStem));
        // A midpoint label mask covers more of the incoming shaft than the
        // outgoing shaft. Keep both the incoming stem and the complete arrowhead.
        var box = WorkflowEdgeCaptionBox(edge, new(0, 0), craft: craft).Rect;
        return Math.Ceiling(2 * Math.Max(visibleStem - box.Y, box.Height + box.Y + arrowheadLength + 2));
    }
    public const double EdgeLabelAscent = 10, EdgeLabelHeight = 14, CraftEdgeHeight = 22, CraftEdgeAscent = 14, CraftEmphasisStroke = 2.15;

    // `{ nodes, next, exits }`: the chain in vertical order, the edge leaving each node (keyed by IdKey of `from`), and the edges
    // that leave the stack for another lane.
    internal sealed record SingleColumnChainResult(List<JsonObject> Nodes, JsMap<string, JsonObject> Next, List<JsonObject> Exits);

    // A terminal exit in another lane does not participate in the stack's order.
    // The entire source lane must still be one unambiguous, auto-routed chain.
    internal static SingleColumnChainResult? SingleColumnChain(WorkflowDoc w, JsMap<string, JsonObject>? byId = null)
    {
        var (lanes, nodes, edges) = (w.Lanes, w.Nodes, w.Edges);
        byId ??= ById(nodes);
        if (nodes.Count < 2 || edges.Count == 0 || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(w)) return null;
        var lane = byId.Get(IdKey(edges[0]["from"]))?["lane"];
        if (lane is null || !lanes.Any(item => StrictEquals(item["id"], lane))) return null;
        var stages = nodes.Where(node => StrictEquals(node["lane"], lane)).ToList();
        if (stages.Count < 2 || stages.Any(node => !StrictEquals(node["col"], stages[0]["col"]))
            || (lanes.Count > 1 && nodes.Any(node => node.ContainsKey("yOffset")))) return null;
        var next = new JsMap<string, JsonObject>();
        var incoming = new JsSet<string>();
        var exits = new List<JsonObject>();
        // `const { route = 'auto', ... } = edge`: the default covers only a missing key, so a JSON null is not 'auto'.
        static bool AutoOrMissing(JsonObject edge, string field) => !edge.ContainsKey(field) || edge.Str(field) == "auto";
        foreach (var edge in edges)
        {
            var (from, to) = (IdKey(edge["from"]), IdKey(edge["to"]));
            if (!StrictEquals(byId.Get(from)?["lane"], lane) || byId.Get(to) is not { } target) return null;
            if (!StrictEquals(target["lane"], lane))
            {
                // A relative preset on an exit still constrains that route, but it
                // does not set the distance between two stages in the chain.
                exits.Add(edge);
                continue;
            }
            if (!AutoOrMissing(edge, "route") || !AutoOrMissing(edge, "fromSide") || !AutoOrMissing(edge, "toSide")
                || edge.ContainsKey("bias") || edge.ContainsKey("labelSegment") || next.Has(from) || incoming.Has(to)) return null;
            next.Set(from, edge);
            incoming.Add(to);
        }
        if (next.Count != stages.Count - 1 || (lanes.Count > 1 && exits.Count == 0)) return null;
        var ordered = new List<JsonObject>();
        // ponytail: a missing and a JSON-null id both read as `undefined` here; the schema requires string ids.
        var first = stages.FirstOrDefault(node => !incoming.Has(IdKey(node["id"])));
        var id = first?["id"] is { } firstId ? IdKey(firstId) : null;
        for (; id is not null && ordered.Count < stages.Count; id = next.Get(id) is { } edge ? IdKey(edge["to"]) : null) ordered.Add(byId.Get(id)!);
        return ordered.Count == stages.Count && id is null ? new(ordered, next, exits) : null;
    }

    // Centre offsets in chain order, centred on the stack's middle.
    internal static JsMap<string, double>? SingleColumnOffsets(SingleColumnChainResult? chain, bool craft = false)
    {
        if (chain is null) return null;
        var (nodes, next) = (chain.Nodes, chain.Next);
        var offsets = new JsMap<string, double>();
        if (nodes.All(node => !node.ContainsKey("yOffset")))
        {
            double bottom = 0;
            var centers = new List<double>();
            for (var index = 0; index < nodes.Count; index++)
            {
                var incoming = index > 0 ? next.Get(IdKey(nodes[index - 1]["id"])) : null;
                var top = bottom + (incoming is not null ? AutomaticStackGap(incoming, craft) : 0);
                var height = AuthoredNodeHeight(nodes[index], craft);
                bottom = top + height;
                centers.Add(top + height / 2);
            }
            var middle = bottom / 2;
            for (var index = 0; index < nodes.Count; index++) offsets.Set(IdKey(nodes[index]["id"]), centers[index] - middle);
            return offsets;
        }

        // ponytail: `node.yOffset ?? 0` keeps a non-number yOffset as is upstream; the schema types it as a number.
        var authored = nodes.Select(node => node.Num("yOffset") ?? 0).ToList();
        if (authored.Where((center, index) => index > 0 && center <= authored[index - 1]).Any()) return null;
        double stackTop = double.PositiveInfinity, stackBottom = double.NegativeInfinity;
        for (var index = 0; index < nodes.Count; index++)
        {
            var halfHeight = AuthoredNodeHeight(nodes[index], craft) / 2;
            stackTop = Math.Min(stackTop, authored[index] - halfHeight);
            stackBottom = Math.Max(stackBottom, authored[index] + halfHeight);
        }
        var stackMiddle = (stackTop + stackBottom) / 2;
        for (var index = 0; index < nodes.Count; index++) offsets.Set(IdKey(nodes[index]["id"]), authored[index] - stackMiddle);
        return offsets;
    }

    // workflow-layout.mjs:301-309.
    static bool EdgeIsSameColumnInwardGap(JsonObject edge, JsMap<string, JsonObject> nodesById, Func<JsonObject, double> center)
    {
        var from = nodesById.Get(IdKey(edge["from"]));
        var to = nodesById.Get(IdKey(edge["to"]));
        if (from is null || to is null || !StrictEquals(from["lane"], to["lane"]) || !StrictEquals(from["col"], to["col"])) return false;
        var fromY = center(from);
        var toY = center(to);
        return (edge.Str("fromSide") == "bottom" && edge.Str("toSide") == "top" && toY > fromY)
            || (edge.Str("fromSide") == "top" && edge.Str("toSide") == "bottom" && toY < fromY);
    }

    // workflow-layout.mjs:311-322. `layoutFeedback = {}`: null is the default.
    public static bool DocumentExemptsInwardGap(WorkflowDoc? w, WorkflowFeedback? layoutFeedback)
    {
        if (w?.SchemaVersion != 2 || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(w)
            || layoutFeedback is { KeepLaneTitleShift: true }) return false;
        var nodesById = ById(w.Nodes);
        var offsets = SingleColumnOffsets(SingleColumnChain(w, nodesById), UsesWorkflowCraft(w));
        double Center(JsonObject node) => offsets is not null && offsets.Has(IdKey(node["id"])) ? offsets.Get(IdKey(node["id"])) : NumberOr0(node["yOffset"]);
        return w.Edges.Any(edge => !(edge["via"] is JsonArray || edge.ContainsKey("channelX"))
            && EdgeIsSameColumnInwardGap(edge, nodesById, Center));
    }

    // ---------------------------------------------------------------- group captions (workflow-layout.mjs:217-292)

    // `{ group, start, limit, width }`: a reference type, since the search filters `other !== label`.
    sealed class CaptionLabel(JsonObject group, double start, double limit, double width)
    {
        public JsonObject Group { get; } = group;
        public double Start { get; } = start;
        public double Limit { get; } = limit;
        public double Width { get; } = width;
    }
    internal const double GroupLabelInset = 10;
    const double GroupLabelGap = 4;

    // :217-220; null when the caption overruns its limit.
    static double? GroupCaptionStart(CaptionLabel label, double nextX)
    {
        var x = Math.Max(label.Start, nextX);
        return x + label.Width <= label.Limit + 0.0001 ? x : null;
    }

    // :222-232.
    static List<(CaptionLabel Label, double X)>? PackGroupCaptionsInOrder(List<CaptionLabel> labels)
    {
        var placements = new List<(CaptionLabel, double)>();
        var nextX = double.NegativeInfinity;
        foreach (var label in labels)
        {
            if (GroupCaptionStart(label, nextX) is not { } x) return null;
            placements.Add((label, x));
            nextX = Math.Ceiling(x + label.Width + GroupLabelGap);
        }
        return placements;
    }

    // :234-261: branch and bound over the caption orders, least total displacement first found.
    static List<(CaptionLabel Label, double X)>? SearchGroupCaptionOrders(List<CaptionLabel> labels)
    {
        List<(CaptionLabel, double)>? best = null;
        var bestDisplacement = double.PositiveInfinity;
        var placements = new List<(CaptionLabel, double)>();

        void Search(List<CaptionLabel> remaining, double nextX, double displacement)
        {
            if (displacement >= bestDisplacement) return;
            if (remaining.Count == 0)
            {
                best = [.. placements];
                bestDisplacement = displacement;
                return;
            }
            var starts = remaining.Select(label => GroupCaptionStart(label, nextX)).ToList();
            if (starts.Any(start => start is null)) return;
            var minimumDisplacement = displacement;
            for (var index = 0; index < remaining.Count; index++) minimumDisplacement += starts[index]!.Value - remaining[index].Start;
            if (minimumDisplacement >= bestDisplacement) return;
            for (var index = 0; index < remaining.Count; index++)
            {
                var label = remaining[index];
                var x = starts[index]!.Value;
                placements.Add((label, x));
                Search([.. remaining.Where(other => !ReferenceEquals(other, label))], Math.Ceiling(x + label.Width + GroupLabelGap),
                    displacement + (x - label.Start));
                placements.RemoveAt(placements.Count - 1);
            }
        }

        Search(labels, double.NegativeInfinity, 0);
        return best;
    }

    // :263-292: packed caption x per group (keyed by the group object), only where a caption moves right of its start.
    public static JsMap<JsonObject, double> PlaceGroupCaptions(WorkflowDoc w, IReadOnlyList<double> colXs, WorkflowWidths widths, ReturnFan? returnFan = null)
    {
        var labelsByLane = new JsMap<string, List<CaptionLabel>>();
        foreach (var group in w.Groups ?? [])
        {
            var span = ReadableGroupBounds(w, group, colXs, widths);
            if (!Truthy(span.Width)) continue;
            var lane = IdKey(group["lane"]);
            if (!labelsByLane.Has(lane)) labelsByLane.Set(lane, []);
            labelsByLane.Get(lane)!.Add(new(group, span.X + GroupLabelInset, span.X + span.Width - GroupLabelInset, Utils.TextUnits(group.Str("label")) * 5.6));
        }
        var captionXs = new JsMap<JsonObject, double>();
        foreach (var labels in labelsByLane.Values)
        {
            // In a mirrored fan a vertical entry through the first rank can land
            // under the caption. A lone caption can move to the other end safely.
            if (labels.Count == 1 && returnFan?.Side == "right")
            {
                var (group, width, limit) = (labels[0].Group, labels[0].Width, labels[0].Limit);
                if (!group["change"].Truthy() && group.Num("fromCol") < group.Num("toCol"))
                {
                    var first = w.Nodes.Where(n => Col(n) == group.Num("fromCol")).Select(n => IdKey(n["id"])).ToHashSet(StringComparer.Ordinal);
                    var inside = w.Nodes.Where(n => StrictEquals(n["lane"], group["lane"])).Select(n => IdKey(n["id"])).ToHashSet(StringComparer.Ordinal);
                    if (w.Edges.Any(e => first.Contains(IdKey(e["from"])) && first.Contains(IdKey(e["to"]))
                        && inside.Contains(IdKey(e["from"])) != inside.Contains(IdKey(e["to"])))) captionXs.Set(group, limit - width);
                }
            }
            if (labels.Count < 2 || labels.Any(label => label.Group["change"].Truthy())) continue;
            static double LeftEdgeOrder(CaptionLabel a, CaptionLabel b) =>
                Js.Or(a.Start - b.Start, Js.Or(a.Limit - b.Limit, StableCompare(a.Group["id"], b.Group["id"])));
            Js.Sort(labels, LeftEdgeOrder);
            var placements = PackGroupCaptionsInOrder(labels);
            if (placements is null)
            {
                Js.Sort(labels, (a, b) => Js.Or((a.Limit - a.Width) - (b.Limit - b.Width), LeftEdgeOrder(a, b)));
                placements = labels.Count <= 8 ? SearchGroupCaptionOrders(labels) : PackGroupCaptionsInOrder(labels);
            }
            // Keep the original positions if the complete lane cannot fit on one row.
            foreach (var (label, x) in placements ?? [])
            {
                if (x > label.Start) captionXs.Set(label.Group, x);
            }
        }
        return captionXs;
    }

    // ---------------------------------------------------------------- C (:672-856)

    public static string WorkflowEdgeName(JsonObject edge) => edge["id"].Truthy() ? Js.PrimitiveString(edge["id"]) : $"{Tpl(edge, "from")}->{Tpl(edge, "to")}";

    // `value == null ? '' : String(value)`
    static string StableText(JsonNode? value) => value is null ? "" : Js.PrimitiveString(value);
    internal static double StableCompare(string a, string b) => Math.Sign(string.CompareOrdinal(a, b));
    internal static double StableCompare(JsonNode? a, JsonNode? b) => StableCompare(StableText(a), StableText(b));

    // JSON.stringify with every object's keys in ordinal order: the last tiebreak of compareWorkflowEdges, so order-observable.
    public static string StableValueKey(JsonNode? value) => value switch
    {
        JsonArray array => $"[{string.Join(",", array.Select(StableValueKey))}]",
        JsonObject obj => $"{{{string.Join(",", SortedStable(obj.Select(kv => kv.Key)).Select(key => $"{Js.Quote(key)}:{StableValueKey(obj[key])}"))}}}",
        _ => Js.Stringify(value),
    };

    public static double CompareWorkflowEdges(JsonObject left, JsonObject right)
    {
        foreach (var key in (string[])["id", "from", "to", "label", "route"])
        {
            var order = StableCompare(left[key], right[key]);
            if (order != 0) return order;
        }
        return StableCompare(StableValueKey(left), StableValueKey(right));
    }

    // `label · condition`: the caption a relationship shows.
    public static string? EffectiveCaption(JsonObject edge) => edge["condition"].Truthy()
        ? string.Join(" · ", new[] { edge["label"], edge["condition"] }.Where(part => part.Truthy()).Select(Js.PrimitiveString)) : edge.Str("label");

    public static WorkflowDoc WithWorkflowCaptions(WorkflowDoc w)
    {
        if (w.Auto || !w.Edges.Any(edge => edge["condition"].Truthy())) return w;
        var captioned = w.Spread();
        captioned.Edges = [.. w.Edges.Select(edge =>
        {
            if (!edge["condition"].Truthy()) return edge;
            // Repair probes may recompile this copy. Consume the condition once.
            var copy = edge.DeepClone().AsObject();
            copy.Remove("condition");
            copy["label"] = EffectiveCaption(edge);
            return copy;
        })];
        return captioned;
    }

    static double OrderOf(JsMap<string, int> laneOrder, JsonObject item) => RowOf(laneOrder, item) ?? 9007199254740991;

    public static List<JsonObject> CanonicalWorkflowGroups(WorkflowDoc w)
    {
        var laneOrder = LaneOrder(w);
        List<JsonObject> groups = [.. w.Groups ?? []];
        double Difference(JsonObject left, JsonObject right, string key) => (left.Num(key) ?? double.NaN) - (right.Num(key) ?? double.NaN);
        Js.Sort(groups, (left, right) => Js.Or(OrderOf(laneOrder, left) - OrderOf(laneOrder, right), Js.Or(Difference(left, right, "fromCol"),
            Js.Or(Difference(left, right, "toCol"), StableCompare(left["id"], right["id"])))));
        return groups;
    }

    public static WorkflowDoc CanonicalReadableWorkflow(WorkflowDoc w, WorkflowWidths widths, JsMap<string, double>? widthOverrides)
    {
        w = WithWorkflowCaptions(w);
        if (w.SchemaVersion != 2) return w;
        if (UsesWorkflowCraft(w) && widthOverrides is not { Count: > 0 }) WorkflowCards.AssignCraftNodeWidths(w, widths);
        else foreach (var node in w.Nodes)
        {
            var width = !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(w) && !(node.Num("width") is { } authored && double.IsFinite(authored))
                ? Math.Max(Js.Or(AutomaticNodeWidth(node), 0), Js.Or(widthOverrides is not null && node.Str("id") is { } id && widthOverrides.Has(id) ? (double?)widthOverrides.Get(id) : null, 0))
                : 0;
            if (Truthy(width)) widths.Set(node, width);
            else widths.Remove(node);
        }
        var laneOrder = LaneOrder(w);
        double Number(JsonObject item, string key) => item.Num(key) ?? double.NaN;
        var nodes = new List<JsonObject>(w.Nodes);
        Js.Sort(nodes, (left, right) => Js.Or(OrderOf(laneOrder, left) - OrderOf(laneOrder, right), Js.Or(Col(left) - Col(right), StableCompare(left["id"], right["id"]))));
        var edges = new List<JsonObject>(w.Edges);
        Js.Sort(edges, CompareWorkflowEdges);
        List<JsonObject>? phases = null;
        if (w.Phases is not null)
        {
            phases = [.. w.Phases];
            Js.Sort(phases, (left, right) => Js.Or(Number(left, "fromCol") - Number(right, "fromCol"),
                Js.Or(Number(left, "toCol") - Number(right, "toCol"), StableCompare(left["id"], right["id"]))));
        }
        var groups = w.Groups is null ? null : CanonicalWorkflowGroups(w);
        var canonical = w.Spread();
        canonical.Nodes = nodes;
        canonical.Edges = edges;
        canonical.Phases = phases;
        canonical.Groups = groups;
        return canonical;
    }

    public static List<Diagnostic> SemanticContractDiagnostics(WorkflowDoc w)
    {
        var checks = w.SemanticChecks;
        if (checks is null) return [];

        var nodeIds = new JsSet<string>();
        var nodeIdValues = new List<JsonNode?>();   // the Set's members as JSON values, for evidence
        foreach (var node in w.Nodes)
        {
            if (nodeIds.Has(IdKey(node["id"]))) continue;
            nodeIds.Add(IdKey(node["id"]));
            nodeIdValues.Add(node["id"]);
        }
        var incoming = new JsMap<string, int>();
        var outgoing = new JsMap<string, int>();
        var adjacency = new JsMap<string, JsSet<string>>();
        foreach (var id in nodeIds) { incoming.Set(id, 0); outgoing.Set(id, 0); adjacency.Set(id, []); }
        foreach (var edge in w.Edges)
        {
            var from = IdKey(edge["from"]);
            var to = IdKey(edge["to"]);
            if (!nodeIds.Has(from) || !nodeIds.Has(to)) continue;
            outgoing.Set(from, outgoing.Get(from) + 1);
            incoming.Set(to, incoming.Get(to) + 1);
            adjacency.Get(from)!.Add(to);
        }

        var diagnostics = new List<Diagnostic>();
        void Add(string code, string message, JsonObject subject, JsonObject evidence, string[] supportedFixes)
        {
            var full = new JsonObject { ["diagramType"] = "workflow" };
            foreach (var (key, value) in subject) full[key] = value?.DeepClone();
            diagnostics.Add(new(code, Severity.Error, message, full, evidence, [.. supportedFixes], null));
        }
        static JsonArray Values(IEnumerable<JsonNode?> values) => new([.. values.Select(value => value?.DeepClone())]);
        var referencedNodes = new List<(JsonNode? Id, string Path)>();
        foreach (var (id, index) in checks["allowedRoots"].AsArrayOrEmpty().Select((id, index) => (id, index)))
            referencedNodes.Add((id, $"/semanticChecks/allowedRoots/{index}"));
        foreach (var (id, index) in checks["allowedTerminals"].AsArrayOrEmpty().Select((id, index) => (id, index)))
            referencedNodes.Add((id, $"/semanticChecks/allowedTerminals/{index}"));
        foreach (var collection in (string[])["requiredEdges", "requiredPaths"])
        {
            foreach (var (relation, index) in checks[collection].AsArrayOrEmpty().Select((relation, index) => (relation, index)))
            {
                referencedNodes.Add((relation?["from"], $"/semanticChecks/{collection}/{index}/from"));
                referencedNodes.Add((relation?["to"], $"/semanticChecks/{collection}/{index}/to"));
            }
        }
        foreach (var (id, path) in referencedNodes)
        {
            if (nodeIds.Has(IdKey(id))) continue;
            var text = id is null ? "undefined" : Js.PrimitiveString(id);
            var subject = new JsonObject();
            if (id is not null) subject["node"] = id.DeepClone();
            subject["path"] = path;
            Add("workflow/semantic-node-reference", $"Workflow semantic contract references unknown node \"{text}\" at {path}.", subject,
                new JsonObject { ["knownNodes"] = Values(nodeIdValues) },
                [$"replace \"{text}\" with an existing node id", "add the missing node before compiling"]);
        }
        if (diagnostics.Count > 0) return diagnostics;

        void UnexpectedEnds(string key, JsMap<string, int> counts, string code, string described, string countKey, Func<string, string[]> fixes)
        {
            if (!checks.ContainsKey(key)) return;
            var allowed = new JsSet<string>();
            var allowedValues = new List<JsonNode?>();
            foreach (var value in checks[key].AsArrayOrEmpty())
            {
                if (allowed.Has(IdKey(value))) continue;
                allowed.Add(IdKey(value));
                allowedValues.Add(value);
            }
            foreach (var (node, count) in counts.Entries)
            {
                if (count > 0 || allowed.Has(node)) continue;
                Add(code, $"Workflow node \"{node}\" has {described} and is not declared in semanticChecks.{key}.",
                    new JsonObject { ["node"] = node, ["path"] = $"/semanticChecks/{key}" },
                    new JsonObject { [countKey] = 0, [key] = Values(allowedValues) }, fixes(node));
            }
        }
        UnexpectedEnds("allowedRoots", incoming, "workflow/unexpected-root", "no incoming edge", "incomingEdges",
            node => [$"add the missing incoming edge to \"{node}\"", $"declare \"{node}\" in semanticChecks.allowedRoots if it is an intentional source"]);
        UnexpectedEnds("allowedTerminals", outgoing, "workflow/unexpected-terminal", "no outgoing edge", "outgoingEdges",
            node => [$"add the missing outgoing edge from \"{node}\"", $"declare \"{node}\" in semanticChecks.allowedTerminals if it is an intentional sink"]);

        var authoredEdges = new JsSet<string>();
        foreach (var edge in w.Edges) authoredEdges.Add($"{Tpl(edge, "from")}\u0000{Tpl(edge, "to")}");
        foreach (var (relationNode, index) in checks["requiredEdges"].AsArrayOrEmpty().Select((relation, index) => (relation, index)))
        {
            var relation = relationNode as JsonObject;
            var (from, to) = (Tpl(relation, "from"), Tpl(relation, "to"));
            if (authoredEdges.Has($"{from}\u0000{to}")) continue;
            Add("workflow/required-edge", $"Workflow semantic contract requires edge \"{from}\" -> \"{to}\", but no authored edge matches it.",
                new JsonObject { ["from"] = relation?["from"]?.DeepClone(), ["to"] = relation?["to"]?.DeepClone(), ["path"] = $"/semanticChecks/requiredEdges/{index}" },
                new JsonObject { ["authoredEdgeCount"] = w.Edges.Count },
                [$"add an edge from \"{from}\" to \"{to}\" without deleting the semantic requirement"]);
        }

        bool Reachable(string from, string to)
        {
            var visited = new JsSet<string>();
            visited.Add(from);
            var pending = new Queue<string>([from]);
            while (pending.Count > 0)
            {
                var current = pending.Dequeue();
                if (current == to) return true;
                foreach (var next in adjacency.Get(current) ?? [])
                {
                    if (visited.Has(next)) continue;
                    visited.Add(next);
                    pending.Enqueue(next);
                }
            }
            return false;
        }

        foreach (var (relationNode, index) in checks["requiredPaths"].AsArrayOrEmpty().Select((relation, index) => (relation, index)))
        {
            var relation = relationNode as JsonObject;
            var (fromKey, toKey) = (IdKey(relation?["from"]), IdKey(relation?["to"]));
            if (Reachable(fromKey, toKey)) continue;
            var (from, to) = (Tpl(relation, "from"), Tpl(relation, "to"));
            var reachableNodes = new JsSet<string>();
            reachableNodes.Add(fromKey);
            foreach (var next in adjacency.Get(fromKey) ?? []) reachableNodes.Add(next);
            Add("workflow/required-path", $"Workflow semantic contract requires a directed path from \"{from}\" to \"{to}\", but none exists.",
                new JsonObject { ["from"] = relation?["from"]?.DeepClone(), ["to"] = relation?["to"]?.DeepClone(), ["path"] = $"/semanticChecks/requiredPaths/{index}" },
                new JsonObject { ["reachableNodes"] = new JsonArray([.. reachableNodes.Select(key => (JsonNode?)key)]) },
                [$"restore a directed path from \"{from}\" to \"{to}\" without weakening the semantic requirement"]);
        }

        return diagnostics;
    }
}
