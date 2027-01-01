using System.Text.Json.Nodes;
using Channels = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, (string FromSide, string ToSide)>;
using FlowPairs = Archify.Net.JsMap<System.Text.Json.Nodes.JsonObject, System.Text.Json.Nodes.JsonObject>;

namespace Archify.Net;

// The records dataflow-compiler.mjs (v3.5.0) hands its modules; upstream passes object literals. Flows are compared by
// identity everywhere, nodes by id.

// The fields of `dataflow` a module reads, with the rows of the current trial in `Nodes`.
internal sealed record DataflowDoc(IReadOnlyList<JsonObject> Nodes, IReadOnlyList<JsonObject> Stages, IReadOnlyList<JsonObject> Flows, bool AuthoredViewBox = false);

// `outside`: one flow taken around a column, a grid or a stage. `{ flow, side }` or `{ flow, sides }`.
internal sealed record Bypass(JsonObject Flow, string? Side = null, (string FromSide, string ToSide)? Sides = null)
{
    public bool Internal { get; init; }
    public JsonObject? Inner { get; init; }
    public JsonObject? Onward { get; init; }
    public JsonObject? Over { get; init; }
    public string? PairedEnd { get; init; }
    // `outside.sides ?? { fromSide: outside.side, toSide: outside.side }`.
    public (string FromSide, string ToSide) Faces => Sides ?? (Side!, Side!);
}

// diagonalExchange's `{ out, back, hubSide, peerSide, reverse, parallel }`.
internal sealed record DiagonalTurn(JsonObject Out, JsonObject Back, string HubSide, string PeerSide, bool Reverse, bool Parallel);

// One entry of `lanes` (ordered-lanes.mjs). `Source`/`Target` order the ports at either end; null is an absent key. A class:
// throughTracks moves the `y` of two nested tracks in place.
internal sealed class LaneTrack(string fromSide, string toSide)
{
    public string FromSide { get; } = fromSide;
    public string ToSide { get; } = toSide;
    public double? Y { get; set; }
    public double? Source { get; init; }
    public double? Target { get; init; }
    public double? Reach { get; init; }
    public string? Wrap { get; init; }
    public double? Flank { get; init; }
    public bool Approach { get; init; }
}

// The first argument of `build`.
internal sealed record PortPlan(string Mode = "default")
{
    public Channels? Channels { get; init; }
    public JsMap<JsonObject, LaneTrack>? Lanes { get; init; }
    public bool SplitCorners { get; init; }
    public FlowPairs? Exchanges { get; init; }
    public DiagonalTurn? Turn { get; init; }
    public List<(JsonObject First, JsonObject Second)>? Returns { get; init; }
    public FlowPairs? VerticalPairs { get; init; }
    public Bypass? Outside { get; init; }
}

// incoming-fans.mjs incomingFans: the branches entering one face.
internal sealed record IncomingFan(double Stage, int Direction, List<JsonObject> Branches);

// The `routing` a row proposal is compiled with; null is upstream's `undefined`, which the caller tells from `{}`.
internal sealed record RowRouting
{
    public Bypass? Outside { get; init; }
    public PortPlan? InitialPlan { get; init; }
    public Channels? InitialChannels { get; init; }
    public FlowPairs? VerticalPairs { get; init; }
    public Func<JsonObject, JsonObject, double>? CompareTies { get; init; }
    public List<IncomingFan>? Fans { get; init; }
}

internal sealed record RowOption(List<JsonObject> Rows, RowRouting Routing);

// capture.rowPlan (dataflow-proposals.mjs).
internal sealed record RowPlan(IReadOnlyList<JsonObject> Rows, IReadOnlyList<JsonObject> Flows, JsMap<JsonObject, List<JsonObject>> CrossedFlows, int Crossings);

// One end of a flow at a face: `{ flow, field, side }`.
internal sealed record PortEnd(JsonObject Flow, string Field, string Side);

// finishLabels' `{ svg, nodeEditGeometry }`.
internal sealed record LabelPlacement(string Svg, DataflowCompilation.NodeEditGeometry? NodeEditGeometry);

// buildWithBypass' `{ svg, baseline, portPlan }`.
internal sealed record BuildOutcome(DataflowCompilation.Result? Svg, DataflowCompilation.BypassCapture Baseline, PortPlan PortPlan);

internal static class DataflowFields
{
    public static string From(this JsonObject flow) => flow.Str("from")!;
    public static string To(this JsonObject flow) => flow.Str("to")!;
    public static string Id(this JsonObject node) => node.Str("id")!;
    public static double Stage(this JsonObject node) => node.Num("stage") ?? double.NaN;
    public static double Row(this JsonObject node) => node.Num("row") ?? double.NaN;
    public static double Stage(this Box node) => node.Source.Stage();
    public static double Row(this Box node) => node.Source.Row();
    public static bool Emphasis(this JsonObject flow) => flow.Str("variant") == "emphasis";
    // Math.sign, which passes NaN on where .NET's throws.
    public static double Sign(double value) => value > 0 ? 1 : value < 0 ? -1 : value;
    public static string Key(string? id, string side) => id + "\0" + side;
    // `segmentRectClearanceWithin`, whose null reads as 0 in every comparison.
    public static double Clearance(Segment segment, Rect rect, double limit) => Geometry.SegmentRectClearanceWithin(segment, rect, limit) ?? 0;
}
