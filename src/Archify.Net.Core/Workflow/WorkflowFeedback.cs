using System.Text.Json.Nodes;

namespace Archify.Net;

// A retry switch that the layout or the router reports back through: the attempt is repeated without it only if it was `Used`
// and the plan failed. A class, because every `with` copy of the feedback must share it.
internal class WorkflowProbe
{
    public bool Used { get; set; }
}

// `cardProbe`: widths chosen by the first attempt are reused by every later one.
internal sealed class WorkflowCardProbe : WorkflowProbe
{
    public JsMap<string, double>? Widths { get; set; }
    public bool? LabelOffset { get; set; }
}

// `trackProbe`: the relationship whose lane change was too crowded.
internal sealed class WorkflowTrackProbe : WorkflowProbe
{
    public int? Index { get; set; }
}

internal sealed record SharedDrop(IReadOnlyList<string> Sources, IReadOnlyList<string> Branches, string? Local = null, string? Outer = null);
internal sealed record RisingBranch(string From, string To, string? Entry);
internal sealed record BottomBypass(string From, string To, string? OuterJoin = null);
internal sealed record TopBypass(string Entry, string Side, string From, string To, JsMap<string, string> Turns);
internal sealed record FinalJoin(string Id, IReadOnlyList<string> Blockers);
internal sealed record BranchTrack(string To, string? Above = null, string? Below = null);
internal sealed record ForkRow(string Side, string Join);
// Exits of a vertical stack that share the gap below its lane. Edges are authored indexes, `Turn` and `Next` node ids.
internal sealed record StackExitPassage(int Lower, IReadOnlyList<int> Fan, IReadOnlyList<int> Outer, string Turn, string Next);

// `joinProbe`: what the semantic placement (layout.mode auto) planned for joins and recoveries. Keys and ids are node ids.
internal sealed class WorkflowJoinProbe : WorkflowProbe
{
    public JsMap<string, SharedDrop>? SharedDrops { get; set; }
    public JsMap<string, BranchTrack>? BranchTracks { get; set; }
    public JsMap<string, ForkRow>? ForkRows { get; set; }
    public JsMap<string, IReadOnlyList<string>>? RecoveryJoins { get; set; }
    public JsMap<string, IReadOnlyList<string>>? SiblingReturns { get; set; }
    public JsMap<string, IReadOnlyList<string>>? Handoffs { get; set; }
    public JsMap<string, string>? InnerArrivals { get; set; }
    public JsMap<string, string>? Returns { get; set; }
    public JsSet<string>? Drops { get; set; }
    public RisingBranch? Rising { get; set; }
    public BottomBypass? BottomBypass { get; set; }
    public TopBypass? TopBypass { get; set; }
    public FinalJoin? FinalJoin { get; set; }
}

// `layoutFeedback`: `{ ...layoutFeedback, x }` is a `with` copy. A field that upstream compares with undefined is nullable.
internal sealed record WorkflowFeedback
{
    public static readonly WorkflowFeedback None = new();

    // Asked for by the router (WorkflowLayoutFeedback); keys are `from:to` ranks.
    public JsMap<string, double>? RankGapMinimums { get; init; }
    public JsMap<string, IReadOnlyList<string>>? RankGapContributors { get; init; }
    public double? LaneGapMin { get; init; }
    public IReadOnlyList<string>? LaneGapContributors { get; init; }

    // Route order and port retries.
    public bool KeepLaneTitleShift { get; init; }
    public bool FanInLabelClearance { get; init; }
    public IReadOnlyList<double>? RouteFirst { get; init; }
    public JsonNode? ReverseSourcePorts { get; init; }
    public double? ParallelTracks { get; init; }
    public bool CanonicalStackExits { get; init; }
    public bool NestStackExits { get; init; }
    public StackExitPassage? Passage { get; init; }
    public bool RelaxExceptionOutline { get; init; }
    public bool RelaxLaneEscape { get; init; }
    public ReturnFan? ReturnFan { get; init; }
    public JsSet<int>? EntryLanes { get; init; }

    // Plans.
    public bool Rescue { get; init; }
    public bool Channels { get; init; }
    public string? Grid { get; init; }
    public int? Wrap { get; init; }
    public JsMap<string, int>? ExitColumns { get; init; }
    public double? SpinePitch { get; init; }
    public bool Paired { get; init; }
    public bool Stepped { get; init; }
    public double? RankPitch { get; init; }
    public bool CardGrid { get; init; }
    public bool AlignHandoffs { get; init; }
    public bool AlignExceptions { get; init; } = true;
    public bool ReverseReadyTies { get; init; }
    public bool FoldAtHandoffs { get; init; }
    public bool Compact { get; init; }
    public bool CompactLabels { get; init; }
    public bool BalanceMargins { get; init; }
    public bool TightMargins { get; init; }

    public WorkflowCardProbe? CardProbe { get; init; }
    public WorkflowProbe? BottomBypassProbe { get; init; }
    public WorkflowProbe? PortProbe { get; init; }
    public WorkflowTrackProbe? TrackProbe { get; init; }
    public WorkflowJoinProbe? JoinProbe { get; init; }
}
