using System.Text.Json.Nodes;

namespace Archify.Net;

// dataflow-layout.mjs at v3.3.5 (with the stage-rows.mjs constants it re-exports). The module's exported constants and
// helpers are DataflowCompilation statics; measureDataflow is DataflowGeometry, built once per compileDataflowScene.
internal sealed partial class DataflowCompilation
{
    // `layout` (:19-28), `diagramAreaTop` (:29), `maxReportedOverlapPairs` (:31), MAX_OWN_ROUTE_DISTANCE (:33) and
    // stage-rows.mjs `rowTops` / `nodeGap` (:4-5).
    internal static class Layout
    {
        public const double StageY = 46, StageH = 36, StageBottomPad = 74, LeftX = 100, ColGap = 215, StageW = 168, NodeW = 112;
        public const double LabelH = LabelCapacity.FlowLabelHeight;
        public static readonly double[] RowTops = [128, 242, 356, 470, 584];
        public const double NodeGap = 10;
        public const double DiagramAreaTop = StageY + StageH + 22;
        public const int MaxReportedOverlapPairs = 256;
        // Allow a clearance gutter beyond two 16px label heights.
        public const double MaxOwnRouteDistance = 36;
    }
    // nodeTextFit (:9-14): the minimums are the shared contextFontMinimum at every use site.
    const double SublabelPreferred = 7, TagPreferred = 7;

    // :16-17 layoutFailure.
    internal static bool LayoutFailure(Exception error) => error is ArchifyDiagnosticException { Diagnostics.Count: > 0 } carrier
        && carrier.Message.StartsWith("Data-flow layout validation failed:", StringComparison.Ordinal);

    // :30 stageX.
    internal static double StageX(double index) => Layout.LeftX + index * Layout.ColGap;

    // :35-37 flowStrokeWidth (dataflow-svg.mjs:110-112 is the same body).
    internal static double FlowStrokeWidth(JsonObject flow) => Js.Or(flow.Num("width"), flow.Str("variant") == "emphasis" ? 1.8 : 1.4);

    internal readonly record struct PortItem(JsonObject? Flow, bool Incoming, double Width);

    // :39-40 portSpan. Arrowheads are seven stroke-width units tall. Reserve two units of clear ink within the automatic
    // spread's existing 18px spacing limit.
    internal static double PortSpan(IReadOnlyList<PortItem> items) => 32 + Math.Max(0, items.Count - 1) * Math.Min(18,
        Math.Ceiling(Js.MaxOf(items.Select(item => item.Width * (item.Incoming ? 7 : 1)), 0)) + 2);

    // stage-rows.mjs:7-9 stageRowBounds: `rowTops[row] + (node.yOffset ?? 0)`, `node.height ?? 58`.
    internal static (double Y, double Height) StageRowBounds(JsonObject node, double? row) =>
        (RowY(row) + (node.Num("yOffset") ?? 0), node.Num("height") ?? 58);

    // `rowTops[row]`: undefined (NaN in arithmetic) off the five rows.
    static double RowY(double? row) => row is { } r && r >= 0 && r < Layout.RowTops.Length && r == Math.Floor(r) ? Layout.RowTops[(int)r] : double.NaN;

    // joint-label-routing.mjs:10-12 hasPinnedFlowGeometry.
    internal static bool HasPinnedFlowGeometry(JsonObject flow) => JointLabelRouting.HasPinnedFlowGeometry(flow);
}

// dataflow-layout.mjs:42-75 measureDataflow: the geometry every candidate row set of one scene shares.
internal sealed class DataflowGeometry
{
    readonly RenderContext ctx;
    readonly bool unpinnedFlows;
    public bool AutomaticShowcase { get; }
    public double[] InitialViewBox { get; }
    public double ContextFontMinimum { get; }

    public DataflowGeometry(RenderContext ctx, JsonObject dataflow, string? qualityProfile)
    {
        this.ctx = ctx;
        var meta = ctx.Meta!;
        var nodes = dataflow["nodes"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        var flows = dataflow["flows"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        // Authored geometry preserves established node sizing and canvas height.
        AutomaticShowcase = qualityProfile == "showcase"
            && !meta.ContainsKey("viewBox")
            && !nodes.Any(node => node.ContainsKey("width"));
        unpinnedFlows = AutomaticShowcase && !flows.Any(DataflowCompilation.HasPinnedFlowGeometry);
        var stageRight = DataflowCompilation.StageX(dataflow["stages"].AsArrayOrEmpty().Count() - 1) + DataflowCompilation.Layout.StageW / 2;
        var nodeRights = nodes.Select(node => DataflowCompilation.StageX(node.Num("stage") ?? double.NaN) + Js.Or(node.Num("width"), DataflowCompilation.Layout.NodeW) / 2)
            .Where(double.IsFinite).ToList();
        var pinnedLabelRights = flows
            .Where(flow => !string.IsNullOrEmpty(flow.Str("label")) && flow["labelAt"] is JsonArray at && Geometry.IsFinitePoint([.. at.Select(J.Coord)]))
            .Select(flow => J.Coord(flow["labelAt"]![0]) + LabelCapacity.FlowLabelSize(flow).Width / 2).ToList();
        var contentWidth = Math.Ceiling(Js.MaxOf([stageRight, .. nodeRights, .. pinnedLabelRights, 0], double.NegativeInfinity) + 24);
        InitialViewBox = meta["viewBox"] is JsonArray authored
            ? [.. authored.Select(J.Coord)]
            : [Math.Max(480, contentWidth), 720];
        ContextFontMinimum = AutomaticShowcase
            ? Math.Max(6, Math.Ceiling(DesktopReadability.MinimumReadableSourceTextPx(InitialViewBox[0]) * 10) / 10)
            : 6;
    }

    // :59 `measureNode(node, row = node.row)`.
    public Box MeasureNode(JsonObject node) => MeasureNode(node, node.Num("row"));

    // :59-72 measureNode.
    public Box MeasureNode(JsonObject node, double? row)
    {
        var cx = DataflowCompilation.StageX(node.Num("stage") ?? double.NaN);
        // Expand only automatic showcase widths, within the stage and canvas.
        var contextWidth = Js.MaxOf(new[] { node.Str("sublabel"), node.Str("tag") }.Select(text =>
            !string.IsNullOrEmpty(text) ? TextFit.MinimumNodeTextWidth(text, Math.Max(7, ContextFontMinimum)) + 8 : 0), 0);
        var maxAutoWidth = Math.Min(Math.Min(DataflowCompilation.Layout.StageW, (cx - 24) * 2), (InitialViewBox[0] - 24 - cx) * 2);
        var brand = node["brand"].Truthy();
        var requiredLabel = unpinnedFlows && !brand ? Math.Ceiling(Utils.TextUnits(node.Str("label")) * 6.2 - 6) : 0;
        var labelWidth = unpinnedFlows && !brand && requiredLabel <= maxAutoWidth ? requiredLabel : 0;
        var width = Js.Or(node.Num("width"), AutomaticShowcase
            ? Math.Max(Math.Max(DataflowCompilation.Layout.NodeW, labelWidth), Math.Min(maxAutoWidth, Math.Ceiling(contextWidth)))
            : DataflowCompilation.Layout.NodeW);
        var (y, height) = DataflowCompilation.StageRowBounds(node, row);
        return new Box
        {
            Id = node.Str("id") ?? "undefined", Source = node, Brand = ctx.Brands.BrandMarkFor(node),
            Width = width, Height = height, X = cx - width / 2, Y = y, Cx = cx, Cy = y + height / 2,
        };
    }
}
