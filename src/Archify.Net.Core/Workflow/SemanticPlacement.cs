using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// semantic-placement.mjs: layout.mode auto takes lanes and order from the document and assigns the columns itself.
internal static class SemanticPlacement
{
    static readonly string[] PlacementKeys = ["fromSide", "toSide", "route", "via", "labelAt", "labelDx", "labelDy",
        "labelSegment", "channelX", "channelY", "bias", "width"];

    // rankWorkflow: a copy of every node, with its column.
    public static List<JsonObject> RankWorkflow(RenderContext ctx, WorkflowDoc w, bool alignHandoffs = false, bool alignExceptions = true,
        WorkflowJoinProbe? joinProbe = null, bool reverseReadyTies = false)
    {
        var columns = new SemanticRanks(ctx, w, alignHandoffs, alignExceptions, joinProbe, reverseReadyTies).Rank();
        return [.. w.Nodes.Select(node =>
        {
            var copy = node.DeepClone().AsObject();
            ctx.Brands.CopyMark(node, copy);
            copy["col"] = columns.Get(IdKey(node["id"]));
            return copy;
        })];
    }

    // semanticWorkflow. `measure` gives the cards their sizes, and may return them unmeasured.
    public static WorkflowDoc SemanticWorkflow(RenderContext ctx, WorkflowDoc w, Func<List<JsonObject>, List<JsonObject>> measure, WorkflowFeedback feedback)
    {
        var nodes = measure(RankWorkflow(ctx, w, feedback.AlignHandoffs, feedback.AlignExceptions, feedback.JoinProbe, feedback.ReverseReadyTies));
        var byId = ById(nodes);
        var placed = w.Spread();
        placed.Nodes = nodes;
        placed.Phases = w.Phases?.Select(phase =>
        {
            var cols = phase.Arr("nodeIds").AsArrayOrEmpty().Select(id => Col(byId.Get(IdKey(id))!)).ToList();
            var copy = phase.DeepClone().AsObject();
            copy["fromCol"] = Js.MinOf(cols);
            copy["toCol"] = Js.MaxOf(cols);
            return copy;
        }).ToList();
        placed.Edges = [.. w.Edges.Select(edge =>
        {
            var copy = edge.DeepClone().AsObject();
            foreach (var key in PlacementKeys) copy.Remove(key);
            if (edge["condition"].Truthy()) copy["label"] = EffectiveCaption(edge);
            return copy;
        })];
        return placed;
    }

    // Pick the earliest authored node belonging to a source SCC of `pending`
    // (an SCC with no incoming edges from any other remaining node outside it).
    internal static string SourceSccStart(JsMap<string, int> pending, JsMap<string, JsSet<string>> parentsById, JsMap<string, List<string>> successors)
    {
        var index = new JsMap<string, int>();
        var low = new JsMap<string, int>();
        var onStack = new JsSet<string>();
        var stack = new Stack<string>();
        var sccOf = new JsMap<string, int>();
        var sccs = new List<List<string>>();
        void Enter(string id)
        {
            low.Set(id, index.Count);
            index.Set(id, index.Count);
            stack.Push(id);
            onStack.Add(id);
        }
        void Visit(string start)
        {
            var frames = new Stack<(string Id, int Next)>();
            Enter(start);
            frames.Push((start, 0));
            while (frames.Count > 0)
            {
                var (id, next) = frames.Pop();
                var edges = successors.Get(id) ?? [];
                if (next < edges.Count)
                {
                    frames.Push((id, next + 1));
                    var to = edges[next];
                    if (!pending.Has(to)) continue;
                    if (!index.Has(to))
                    {
                        Enter(to);
                        frames.Push((to, 0));
                    }
                    else if (onStack.Has(to)) low.Set(id, Math.Min(low.Get(id), index.Get(to)));
                    continue;
                }
                if (frames.TryPeek(out var parent)) low.Set(parent.Id, Math.Min(low.Get(parent.Id), low.Get(id)));
                if (low.Get(id) != index.Get(id)) continue;
                var members = new List<string>();
                string member;
                do
                {
                    member = stack.Pop();
                    onStack.Delete(member);
                    sccOf.Set(member, sccs.Count);
                    members.Add(member);
                } while (member != id);
                sccs.Add(members);
            }
        }
        foreach (var id in pending.Keys) if (!index.Has(id)) Visit(id);
        var sources = sccs.Select((members, scc) => !members.Any(id =>
            parentsById.Get(id)!.Any(parent => pending.Has(parent) && sccOf.Get(parent) != scc))).ToList();
        return pending.Keys.First(id => sources[sccOf.Get(id)]);
    }

    // Group disconnected chains contiguously in authored node order, then order
    // each component topologically. When a cycle stalls a component, break inside
    // a source SCC so downstream nodes never move ahead of the cycle.
    internal static List<string> DependencyOrder(JsMap<string, List<string>> incoming)
    {
        var ids = incoming.Keys.ToList();
        var rankOf = new JsMap<string, int>();
        var parentsById = new JsMap<string, JsSet<string>>();
        var successors = new JsMap<string, List<string>>();
        var undirected = new JsMap<string, JsSet<string>>();
        foreach (var id in ids)
        {
            rankOf.Set(id, rankOf.Count);
            parentsById.Set(id, new());
            successors.Set(id, []);
            undirected.Set(id, new());
        }
        foreach (var (id, parents) in incoming.Entries)
        {
            foreach (var parent in parents)
            {
                if (parent == id || !parentsById.Has(parent) || parentsById.Get(id)!.Has(parent)) continue;
                parentsById.Get(id)!.Add(parent);
                successors.Get(parent)!.Add(id);
                undirected.Get(id)!.Add(parent);
                undirected.Get(parent)!.Add(id);
            }
        }
        var visited = new JsSet<string>();
        var order = new List<string>();
        foreach (var seed in ids)
        {
            if (visited.Has(seed)) continue;
            var component = new List<string>();
            var stack = new Stack<string>([seed]);
            visited.Add(seed);
            while (stack.TryPop(out var id))
            {
                component.Add(id);
                foreach (var neighbor in undirected.Get(id)!)
                {
                    if (visited.Has(neighbor)) continue;
                    visited.Add(neighbor);
                    stack.Push(neighbor);
                }
            }
            Js.Sort(component, (a, b) => rankOf.Get(a) - rankOf.Get(b));
            var pending = new JsMap<string, int>();
            var local = new List<string>();
            foreach (var id in component)
            {
                if (parentsById.Get(id)!.Count is var count and > 0) pending.Set(id, count);
                else local.Add(id);
            }
            for (var i = 0; i < component.Count; i++)
            {
                if (i == local.Count)
                {
                    var id = SourceSccStart(pending, parentsById, successors);
                    pending.Delete(id);
                    local.Add(id);
                }
                Release(successors.Get(local[i])!, pending, local);
            }
            order.AddRange(local);
        }
        return order;
    }

    // One predecessor of these nodes is placed: the ones that waited for it alone are ready.
    internal static void Release(List<string> successors, JsMap<string, int> pending, List<string> ready)
    {
        foreach (var next in successors)
        {
            if (!pending.Has(next)) continue;
            var count = pending.Get(next) - 1;
            if (count > 0) pending.Set(next, count);
            else
            {
                pending.Delete(next);
                ready.Add(next);
            }
        }
    }
}

// rankWorkflow's state and closures. Indexed once, so a long spine with many side branches and phases
// does not rescan the whole graph for each new rank.
internal sealed class SemanticRanks
{
    // The column of `Anchor` plus `Offset`; with `Minimum` a later arrival may push it further right.
    sealed record JoinRank(string Anchor, int Offset, bool Minimum = false);

    readonly WorkflowDoc w;
    readonly bool alignHandoffs;
    readonly bool alignExceptions;
    readonly WorkflowJoinProbe? joinProbe;
    readonly bool reverseReadyTies;
    readonly List<JsonObject> phases;
    readonly List<string> mainPath;
    readonly JsMap<string, JsonObject> byId;
    readonly JsMap<string, int> laneIndex;
    readonly JsMap<string, JsonObject> membership = new();
    // The step before each step of the main path; null for the first one.
    readonly JsMap<string, JsonObject?> spine = new();
    readonly JsMap<string, int> stepIndex = new();
    readonly JsMap<string, List<string>> incoming = new();
    readonly JsMap<string, List<JsonObject>> outgoing = new();

    readonly JsMap<string, double> columns = new();
    readonly JsMap<string, JsonObject> branchParents = new();
    readonly JsSet<string> localForks = new();
    readonly JsMap<string, HashSet<double>> branchLanes = new();
    readonly JsSet<string> splitHandoffs = new();
    readonly JsSet<string> exceptionExits = new();
    readonly JsMap<string, JoinRank> joinRanks = new();
    readonly JsMap<string, List<string>> beforeStep = new();
    JsMap<string, string>? nextInLane;
    bool alignColumns;
    BottomBypass? bottomBypass;

    public SemanticRanks(RenderContext ctx, WorkflowDoc w, bool alignHandoffs, bool alignExceptions, WorkflowJoinProbe? joinProbe, bool reverseReadyTies)
    {
        (this.w, this.alignHandoffs, this.alignExceptions, this.joinProbe, this.reverseReadyTies) = (w, alignHandoffs, alignExceptions, joinProbe, reverseReadyTies);
        alignColumns = alignHandoffs;
        phases = w.Phases ?? [];
        mainPath = [.. w.MainPath.AsArrayOrEmpty().Select(IdKey)];
        byId = ById(w.Nodes);
        laneIndex = LaneOrder(w);
        for (var i = 0; i < phases.Count; i++)
        {
            var nodeIds = phases[i].Arr("nodeIds").AsArrayOrEmpty().Select(IdKey).ToList();
            for (var j = 0; j < nodeIds.Count; j++)
            {
                var id = nodeIds[j];
                if (!byId.Has(id) || membership.Has(id))
                {
                    var message = $"Unknown or repeated phase member \"{id}\".";
                    var evidence = new JsonObject { ["phase"] = phases[i]["id"]?.DeepClone() };
                    if (membership.Get(id) is { } previous) evidence["previousPhase"] = previous["id"]?.DeepClone();
                    throw ctx.Diagnostics.ThrowDiagnosticError(message, [new("workflow/phase-member", Severity.Error, message,
                        new JsonObject { ["diagramType"] = "workflow", ["node"] = id, ["path"] = $"/phases/{i}/nodeIds/{j}" }, evidence, [], null)]);
                }
                membership.Set(id, phases[i]);
            }
        }
        for (var i = 0; i < mainPath.Count; i++)
        {
            spine.Set(mainPath[i], i > 0 ? byId.Get(mainPath[i - 1]) : null);
            stepIndex.Set(mainPath[i], i);
        }
        foreach (var node in w.Nodes)
        {
            incoming.Set(Id(node), []);
            outgoing.Set(Id(node), []);
        }
        foreach (var edge in w.Edges)
        {
            outgoing.Get(From(edge))?.Add(edge);
            if (!Returns(edge)) incoming.Get(To(edge))?.Add(From(edge));
        }
    }

    static string Id(JsonObject node) => IdKey(node["id"]);
    static string From(JsonObject edge) => IdKey(edge["from"]);
    static string To(JsonObject edge) => IdKey(edge["to"]);
    static bool Returns(JsonObject edge) => edge.Str("role") == "return";
    static string Lane(JsonObject node) => IdKey(node["lane"]);
    string? LaneOf(string id) => byId.Get(id) is { } node ? Lane(node) : null;
    string Finish => mainPath[^1];
    JsonObject? Before(string? id) => id is null ? null : spine.Get(id);
    string? After(string? id) => StepOf(id) is { } step && step + 1 < mainPath.Count ? mainPath[step + 1] : null;
    // A nullable int compares like upstream's undefined: false with everything, equal to another one.
    int? Row(string? lane) => lane is not null && laneIndex.Has(lane) ? laneIndex.Get(lane) : null;
    int? RowOf(string? id) => id is null ? null : Row(LaneOf(id));
    int? StepOf(string? id) => id is not null && stepIndex.Has(id) ? stepIndex.Get(id) : null;
    double ColumnOf(string? id) => id is not null && columns.Has(id) ? columns.Get(id) : double.NaN;
    bool IsException(int? row) => row is { } i && w.Lanes[i].Str("variant") == "exception";
    bool LastLaneIsException => w.Lanes.Count > 0 && IsException(w.Lanes.Count - 1);
    List<string> Incoming(string id) => incoming.Get(id)!;
    List<JsonObject> Outgoing(string id) => outgoing.Get(id)!;
    bool BranchesFrom(string id, JsonObject? parent) => branchParents.Get(id) is { } own && own == parent;
    List<JsonObject> DropsFrom(string id) => [.. Outgoing(id).Where(edge => exceptionExits.Has(To(edge)))];
    void AddDrop(string id) => (joinProbe!.Drops ??= new()).Add(id);
    void AddHandoffs(string id, IReadOnlyList<string> targets) => (joinProbe!.Handoffs ??= new()).Set(id, targets);


    // Only reserve a shared output when the two branches identify it
    // unambiguously, regardless of the order of their edges.
    string? SharedOutput(string branch, string other, int? row, bool allowContinuation = false)
    {
        var matches = Outgoing(branch).Where(edge => !Returns(edge) && !spine.Has(To(edge))
            && RowOf(To(edge)) == row && (allowContinuation || Outgoing(To(edge)).Count == 0)
            && Incoming(To(edge)).Count == 2 && Incoming(To(edge)).Contains(other)).ToList();
        return matches.Count == 1 ? To(matches[0]) : null;
    }

    // Keep the shared output in its branch's column and the continuation
    // beyond both of them. Nearer exits can still claim earlier columns.
    void InsertSharedBranch(string fork, string branch, string output, string join, IReadOnlyList<string>? earlier = null)
    {
        beforeStep.Set(join, [.. earlier ?? [], branch, output]);
        joinRanks.Set(branch, new(fork, 1));
        joinRanks.Set(output, new(branch, 0));
        joinRanks.Set(join, new(branch, 1, Minimum: true));
    }

    void ReserveDrop(string id, string anchor)
    {
        joinRanks.Set(id, new(anchor, 0));
        AddDrop(id);
    }

    public JsMap<string, double> Rank()
    {
        if (spine.Count > 0 && phases.Count == 0)
        {
            var recoveries = FindBranches();
            if (joinProbe is not null) PlanJoins(recoveries);
            foreach (var join in mainPath.Distinct(StringComparer.Ordinal)) PlanStep(join, spine.Get(join));
            if (bottomBypass is not null) joinProbe!.BottomBypass = bottomBypass;
            if (joinRanks.Count > 0 || joinProbe?.Drops is not null || joinProbe?.SharedDrops is not null) joinProbe!.Used = true;
        }
        AssignColumns();
        AlignTerminalDrops();
        PlaceFinalJoin();
        return columns;
    }

    // Returns the recoveries.
    JsSet<string> FindBranches()
    {
        // When several branches end at the same recovery in their own
        // lane, only the recovery needs a new column after the last branch.
        var recoveries = new JsSet<string>();
        foreach (var (id, parents) in incoming.Entries)
        {
            if (parents.Count > 1 && Outgoing(id).Count == 0 && parents.All(parent => LaneOf(parent) == LaneOf(id))) recoveries.Add(id);
        }
        foreach (var (id, parents) in incoming.Entries)
        {
            if (spine.Has(id) || parents.Count != 1) continue;
            if (byId.Get(parents[0]) is not { } parent) continue;
            var lane = LaneOf(id)!;
            var next = Outgoing(id);
            if (alignExceptions && Lane(parent) != lane && IsException(Row(lane))
                && (next.Count == 0 || (next.Count == 1 && !Returns(next[0]) && recoveries.Has(To(next[0]))))) exceptionExits.Add(id);
            else if (!spine.Has(Id(parent))) continue;
            branchParents.Set(id, parent);
            if (Lane(parent) == lane) localForks.Add(Id(parent));
            if (!branchLanes.Has(lane)) branchLanes.Set(lane, []);
        }
        return recoveries;
    }

    // The part of rankWorkflow that plans shared recoveries, rejoins and the final join for the join probe.
    void PlanJoins(JsSet<string> recoveries)
    {
        var probe = joinProbe!;
        var candidates = incoming.Keys.Where(id => !spine.Has(id) && (recoveries.Has(id) || IsException(RowOf(id)))).ToList();
        Js.Sort(candidates, StableCompare);
        foreach (var id in candidates)
        {
            var parents = Incoming(id);
            if (parents.Count < 2 || recoveries.Has(id)) continue;
            if (SharedRecovery(id, parents) is not { } fan) continue;
            (probe.SharedDrops ??= new()).Set(id, fan);
            alignColumns = true;
            if (fan.Local is { } localBranch)
            {
                beforeStep.Set(fan.Sources[^1], [localBranch]);
                joinRanks.Set(localBranch, new(Id(branchParents.Get(localBranch)!), 0));
            }
            if (fan.Outer is not { } outer || beforeStep.Has(mainPath[0])) continue;
            var fork = Id(branchParents.Get(outer)!);
            var join = fan.Sources[^1];
            if (fan.Local is null && fan.Branches.Count == 1 && RowOf(outer) == RowOf(fork) + 1 && StepOf(join) == StepOf(fork) + 2)
            {
                // One failing step inside a diamond needs a way out. Stagger
                // the two workers in its column and pass on opposite sides
                // of them, leaving both downward exits open.
                var worker = fan.Sources[^2];
                joinRanks.Set(outer, new(worker, 0));
                var tracks = probe.BranchTracks ??= new();
                tracks.Set(fork, new(outer, Above: worker));
                tracks.Set(worker, new(join, Below: outer));
                continue;
            }
            // A longer run needs an open column before the first step.
            beforeStep.Set(mainPath[0], [outer]);
            // If an earlier step can fail, the branch's input must also
            // pass above that drop, inside the longer return.
            probe.Rising = new(outer, join, StepOf(fork) > StepOf(fan.Sources[0]) ? fork : null);
        }

        // Place sibling recoveries before their join so a return cannot
        // cut across the next sibling's only downward approach. A shared
        // exit needs to follow the last of its inputs, not the first.
        if (recoveries.Count > 0 || alignHandoffs) nextInLane = LaneRevisits();
        var returningExits = new JsMap<string, List<string>>();
        var anchors = new JsMap<string, string>();
        (string Id, string Anchor, string From, string To)? shortcut = null;
        foreach (var id in candidates)
        {
            var parents = Incoming(id);
            if (parents.Count == 0 || !parents.All(spine.Has)) continue;
            var anchor = parents.Aggregate((a, b) => StepOf(a) > StepOf(b) ? a : b);
            if (recoveries.Has(id))
            {
                // Keep a local terminal beside its last parent. A later visit
                // to this lane needs a clear column to turn back up.
                if (nextInLane!.Get(anchor) is { } revisit)
                {
                    if (!beforeStep.Has(revisit)) beforeStep.Set(revisit, []);
                    beforeStep.Get(revisit)!.Add(id);
                    joinRanks.Set(id, new(anchor, 1));
                    alignColumns = true;
                }
                continue;
            }
            if (!LastLaneIsException || LaneOf(id) != IdKey(w.Lanes[^1]["id"])) continue;
            var links = Outgoing(id);
            // Two paths rising into a join can seal off its shared failure.
            // Give the join a column beyond the first arrival and reserve
            // both approaches before routing the failure beside them.
            var arrivals = Incoming(anchor);
            if (alignHandoffs && links.Count == 0 && parents.Count > 1 && arrivals.Count > 1
                && arrivals.All(source => RowOf(source) > RowOf(anchor)))
            {
                splitHandoffs.Add(anchor);
                ReserveDrop(id, anchor);
                (probe.SiblingReturns ??= new()).Set(anchor, arrivals);
            }
            // Reserve the single bottom track for the last qualifying shortcut
            // on the main path, independent of the rejection IDs.
            if (links.Count == 0 && parents.Count == 2)
            {
                if (shortcut is { } earlier && StepOf(anchor) <= StepOf(earlier.Anchor)) continue;
                var next = After(anchor);
                if (Before(anchor) is { } fork && parents.Contains(Id(fork)) && RowOf(anchor) < RowOf(Id(fork))
                    && RowOf(Id(fork)) < RowOf(next) && RowOf(next) < RowOf(id) && Incoming(next!).Contains(Id(fork)))
                    shortcut = (id, anchor, Id(fork), next!);
            }
            if (links.Count != 1) continue;
            var join = To(links[0]);
            if (Before(join) is not { } entry || join == anchor) continue;
            if (StepOf(join) < StepOf(anchor))
            {
                // Leave the entry's terminal directly below it. A retry from
                // the last lane can then rise into the next card's bottom.
                if (alignHandoffs && RowOf(Id(entry)) < RowOf(join) && RowOf(join) < RowOf(id) && DropsFrom(Id(entry)).Count > 0)
                {
                    splitHandoffs.Add(join);
                    probe.Used = true;
                }
                continue;
            }
            if (Returns(links[0])) continue;
            anchors.Set(id, anchor);
            if (!returningExits.Has(join)) returningExits.Set(join, []);
            returningExits.Get(join)!.Add(id);
        }
        if (shortcut is { } pass)
        {
            // Keep the shared rejection under the higher step with a free
            // column on either side for the two legs of the shortcut.
            alignColumns = true;
            foreach (var step in (string[])[pass.From, pass.Anchor, pass.To]) splitHandoffs.Add(step);
            ReserveDrop(pass.Id, pass.Anchor);
            bottomBypass = new(pass.From, pass.To);
        }
        foreach (var (join, exits) in returningExits.Entries) PlanRejoin(join, exits, anchors);
        ReserveFinalJoin();
        if (!alignHandoffs || localForks.Count == 0 || probe.Rising is not null || NestedTopReturn() is not { } arch) return;
        foreach (var id in arch.Turns.Keys) splitHandoffs.Add(id);
        // Leave the first free slot to the inner skip. A later forward
        // arrival can push the shared terminal farther to the right.
        if (arch.From != arch.Side) joinRanks.Set(arch.To, new(mainPath.FindLast(id => RowOf(id) == 0)!, 2, Minimum: true));
        probe.TopBypass = arch;
        probe.Used = true;
    }

    // Recoveries that return to the main path at `join`.
    void PlanRejoin(string join, List<string> exits, JsMap<string, string> anchors)
    {
        var probe = joinProbe!;
        // Even one earlier recovery needs a separate track when its
        // return spans the shortcut and the shared terminal.
        var enclosing = bottomBypass is { OuterJoin: null } bypass && StepOf(join) > StepOf(bypass.To)
            && exits.All(id => StepOf(anchors.Get(id)) < StepOf(bypass.From));
        if (!enclosing && exits.Count == 1)
        {
            // A continuation descending between the fork and the rejoin
            // would occupy the recovery's shaft. Move the continuation over.
            var exit = exits[0];
            var anchor = anchors.Get(exit)!;
            var continuation = After(anchor);
            if (alignHandoffs && Incoming(exit).Count == 1 && continuation != join
                && RowOf(anchor) < RowOf(continuation) && RowOf(continuation) < RowOf(exit))
            {
                splitHandoffs.Add(continuation!);
                ReserveDrop(exit, anchor);
                bottomBypass ??= new(exit, join);
            }
            return;
        }
        var shared = exits.Any(id => Incoming(id).Count > 1);
        // A downward continuation blocks the returns from consecutive
        // forks in the join's own lane. Give it a separate rank.
        var next = After(join);
        var descending = RowOf(next) > RowOf(join);
        if (enclosing) bottomBypass = bottomBypass! with { OuterJoin = join };
        else if (!shared)
        {
            var forks = exits.Select(id => anchors.Get(id)!).ToList();
            var entry = Id(Before(join)!);
            if (RowOf(entry) > RowOf(join))
            {
                // An upward join can take a pair of sibling returns above
                // the last row. Keep the existing ranks for the main path.
                if (forks.Count == 2 && forks[0] == forks[1])
                {
                    (probe.SiblingReturns ??= new()).Set(join, exits);
                    probe.Used = true;
                }
                return;
            }
            var local = descending && forks.All(id => RowOf(id) == RowOf(join));
            // When the last fork descends into the join, placing the join
            // under that fork would cut off its own recovery.
            var beforeDescent = RowOf(entry) < RowOf(join) && forks.Contains(entry) && forks.All(id => RowOf(id) == RowOf(entry));
            if (!local && !beforeDescent && forks.Distinct(StringComparer.Ordinal).Count() == exits.Count) return;
        }
        // Give the first canonical return the innermost turn on ties.
        Js.Sort(exits, (a, b) => StepOf(anchors.Get(a)) - StepOf(anchors.Get(b)) is { } steps and not 0 ? steps
            : CompareWorkflowEdges(Outgoing(b)[0], Outgoing(a)[0]));
        foreach (var id in exits)
        {
            var anchor = anchors.Get(id)!;
            if (!shared) splitHandoffs.Add(anchor);
            ReserveDrop(id, anchor);
        }
        // Keep both a downward continuation and any terminal drop off
        // the join's return ports.
        if (descending) splitHandoffs.Add(next!);
        foreach (var to in DropsFrom(join).Select(To))
        {
            if (Outgoing(to).Count == 0 && !joinRanks.Has(to)) joinRanks.Set(to, new(join, 1));
        }
        beforeStep.Set(join, [.. beforeStep.Get(join) ?? [], .. exits]);
        (probe.RecoveryJoins ??= new()).Set(join, exits);
    }

    // Give local branches feeding the last lane priority over unrelated
    // terminals. Keep the descent to each worker clear of earlier exits.
    void ReserveWorkerInputs(List<string> workers)
    {
        var sides = new JsSet<string>();
        foreach (var worker in workers)
        {
            if (spine.Has(worker) || Incoming(worker).Count != 1) continue;
            var side = Incoming(worker)[0];
            if (branchParents.Get(side) is { } fork && Lane(fork) == LaneOf(side) && RowOf(side) < RowOf(worker) && !joinRanks.Has(side)) sides.Add(side);
        }
        if (sides.Count == 0) return;
        alignColumns = true;
        var sorted = sides.ToList();
        Js.Sort(sorted, StableCompare);
        beforeStep.Set(Finish, [.. beforeStep.Get(Finish) ?? [], .. sorted]);
        foreach (var side in sides)
        {
            foreach (var edge in Outgoing(side))
            {
                var to = To(edge);
                if (!Returns(edge) && RowOf(side) < RowOf(to) && RowOf(to) < w.Lanes.Count - 1
                    && Outgoing(to).Count == 0 && Incoming(to).Count == 1 && !joinRanks.Has(to)) joinRanks.Set(to, new(side, 1));
            }
        }
    }

    void ReserveFinalJoin()
    {
        var (probe, finish, lastRow) = (joinProbe!, Finish, w.Lanes.Count - 1);
        if (Before(finish) is not { } beforeFinish || Outgoing(finish).Count > 0 || RowOf(finish) >= lastRow) return;
        // Returns do not advance dependency ranks, but they still need
        // distinct tracks into a terminal alongside the main arrival.
        var parents = w.Edges.Where(edge => To(edge) == finish).Select(From).ToList();
        if (parents.Count < 2) return;
        var workers = parents.Where(id => RowOf(id) == lastRow && Outgoing(id).Count == 1).ToList();
        // The main path can be one of the bottom returns. Reserve its
        // turn together with the side branches, just like recoveries.
        if (workers.Count == parents.Count)
        {
            foreach (var id in workers) AddDrop(id);
            (probe.RecoveryJoins ??= new()).Set(finish, workers);
            ReserveWorkerInputs(workers);
            return;
        }
        // A branch descending through an intermediate lane must take
        // its column before the main path fills the bottom row. Leave
        // room for local alternatives beside each descent.
        if (parents.Count != 2 || workers.Count == 0) return;
        var worker = workers[0];
        if (spine.Has(worker) || Incoming(worker).Count != 1) return;
        var side = Incoming(worker)[0];
        if (branchParents.Get(side) is not { } fork || Lane(fork) != LaneOf(finish)) return;
        var next = After(Id(fork));
        var descends = RowOf(Id(fork)) < RowOf(side) && RowOf(side) < RowOf(next) && RowOf(next) < RowOf(worker);
        if (!descends || beforeStep.Has(next!) || joinRanks.Has(side) || joinRanks.Has(worker)) return;
        // Placement keeps the first reservation. A shared recovery can
        // already need the side branch before the fork has a column.
        if (beforeStep.Values.Any(reserved => reserved.Contains(side) || reserved.Contains(worker))) return;
        int DescentOffset(string id) => 1 + Outgoing(id).Count(edge => !Returns(edge)
            && !spine.Has(To(edge)) && RowOf(To(edge)) == RowOf(id) && Incoming(To(edge)).Count == 1);
        if (Before(Id(fork)) is { } entry && Lane(entry) == LaneOf(side)) joinRanks.Set(Id(fork), new(Id(entry), DescentOffset(Id(entry))));
        beforeStep.Set(next!, [side, worker]);
        joinRanks.Set(side, new(Id(fork), 0));
        joinRanks.Set(worker, new(side, 0));
        joinRanks.Set(next!, new(Id(fork), DescentOffset(side)));
        joinRanks.Set(finish, new(Id(beforeFinish), 0));
        AddDrop(next!);
        AddHandoffs(side, [worker]);
        bottomBypass = new(worker, finish);
        alignColumns = true;
    }

    // The body of rankWorkflow's loop over the spine: `join` and the step before it.
    void PlanStep(string join, JsonObject? step)
    {
        if (joinProbe?.RecoveryJoins?.Has(join) ?? false) return;
        var prior = step is null ? null : Before(Id(step));
        var parents = incoming.Get(join) ?? [];
        // A return to the very next step resumes forward progress. Keep
        // the intermediate card under the shortcut, without treating
        // genuine retries as dependencies.
        if (joinProbe is not null && alignHandoffs && step is not null && localForks.Has(Id(step))
            && Lane(step) == LaneOf(join) && !beforeStep.Has(join))
        {
            var resumes = Outgoing(Id(step)).Select(To).Where(to => BranchesFrom(to, step) && LaneOf(to) == Lane(step)
                && Outgoing(to) is [var link] && Returns(link) && To(link) == join).ToList();
            if (resumes.Count == 1)
            {
                beforeStep.Set(join, [resumes[0]]);
                joinProbe.Used = true;
            }
        }
        if (joinProbe is not null && step is not null && parents.Count == 2) PlanAlternative(join, step, prior, parents);
        if (prior is null || step is null || Row(Lane(prior)) >= Row(Lane(step))) return;
        PlanDescent(join, step, prior, parents);
    }

    // Two arrivals at a step of the main path.
    void PlanAlternative(string join, JsonObject step, JsonObject? prior, List<string> parents)
    {
        var probe = joinProbe!;
        var (stepId, joinRow, stepRow, lastRow) = (Id(step), RowOf(join), RowOf(Id(step)), w.Lanes.Count - 1);
        var side = parents.Find(id => BranchesFrom(id, step));
        var next = After(join);
        var drops = side is null ? [] : DropsFrom(side);
        // A lower alternative returning past a failing step can enclose
        // its drop. Leave the step its column and insert the alternative
        // and its shared output just before the join.
        var lower = prior is null ? null : parents.Find(id => BranchesFrom(id, prior) && IsException(RowOf(id)));
        if (lower is not null && Lane(prior!) == Lane(step) && stepRow == joinRow
            && joinRow < RowOf(next) && RowOf(next) < RowOf(lower)
            && !beforeStep.Has(join) && !joinRanks.Has(join) && !joinRanks.Has(lower))
        {
            var output = SharedOutput(lower, join, RowOf(next));
            // Keep the narrowest caption under its fork. Longer siblings
            // have room beside it once the intervening drop is in place.
            static double Width(JsonObject edge)
            {
                if (EffectiveCaption(edge) is not { Length: > 0 } label) return 0;
                var captioned = edge.DeepClone().AsObject();
                captioned["label"] = label;
                return WorkflowLabelWidth(label, captioned);
            }
            List<string> Terminals(string id)
            {
                var edges = DropsFrom(id).Where(edge => Outgoing(To(edge)).Count == 0 && RowOf(To(edge)) == RowOf(lower)).ToList();
                Js.Sort(edges, (a, b) => Width(a) - Width(b) is var widths and not 0 ? widths : CompareWorkflowEdges(a, b));
                return [.. edges.Select(To)];
            }
            var local = Terminals(stepId);
            if (output is not null && !joinRanks.Has(output) && local.Count > 0 && Terminals(join).Count > 0)
            {
                InsertSharedBranch(stepId, lower, output, join, [.. local, .. Terminals(Id(prior!))]);
                splitHandoffs.Add(next!);
                (probe.InnerArrivals ??= new()).Set(lower, join);
                alignColumns = true;
            }
        }
        if (side is null) return;
        // A local alternative needs its own exit column before the
        // shortcut rejoins. A late exit would displace the row below.
        var sharedExit = alignHandoffs && LastLaneIsException ? SharedOutput(side, stepId, lastRow) : null;
        if ((drops.Count > 0 || sharedExit is not null) && stepRow == joinRow && RowOf(side) == joinRow && !beforeStep.Has(join))
        {
            beforeStep.Set(join, [side]);
            if (sharedExit is not null) AddDrop(sharedExit);
            foreach (var edge in drops) AddDrop(To(edge));
        }
        else if (stepRow < joinRow && RowOf(side) == joinRow && RowOf(next) > joinRow && Outgoing(side).Count == 1
            && DropsFrom(join).Count > 0 && !beforeStep.Has(join))
        {
            // The alternative can sit below its fork. Keep the
            // continuation beside the join's own downward exit.
            beforeStep.Set(join, [side]);
            joinRanks.Set(side, new(stepId, 0));
            splitHandoffs.Add(next!);
        }
        else if (alignHandoffs && prior is not null && Lane(prior) == Lane(step) && RowOf(side) == joinRow && joinRow > stepRow && Outgoing(side).Count == 1)
        {
            // A one-step alternative can use the preceding column and
            // continue forward into the join below the fork.
            joinRanks.Set(side, new(Id(prior), 0));
        }
        else if (RowOf(side) < stepRow && stepRow < joinRow && joinRow < lastRow && LastLaneIsException && !beforeStep.Has(join))
        {
            // Keep a shared rejection directly below the upper decision,
            // before the continuation fills the lower row. The shortcut
            // passes over the decision instead of sealing off its drop.
            if (SharedOutput(side, stepId, lastRow) is { } exit && !joinRanks.Has(exit))
            {
                alignColumns = true;
                splitHandoffs.Add(stepId);
                if (next is not null) splitHandoffs.Add(next);
                InsertSharedBranch(stepId, side, exit, join);
                AddDrop(exit);
                (probe.BranchTracks ??= new()).Set(stepId, new(join, Above: side));
            }
        }
        else if (RowOf(side) < stepRow && stepRow == joinRow)
        {
            // The spine blocks a drop from the upper branch. Its terminal
            // needs an approach beyond the join and its rising return.
            var exits = drops.Select(To).Where(to => Outgoing(to).Count == 0 && RowOf(to) > joinRow).ToList();
            var descending = RowOf(next) > joinRow;
            var to = SharedOutput(side, stepId, lastRow, descending);
            var links = to is null ? null : Outgoing(to);
            var resume = links is [var link] && !Returns(link) ? To(link) : null;
            var rejoins = descending && RowOf(resume) == joinRow && StepOf(resume) > StepOf(join);
            if (bottomBypass is null && to is not null && joinRow < lastRow && RowOf(Finish) == RowOf(side)
                && ((links!.Count == 0 && RowOf(next) < joinRow) || rejoins))
            {
                // Two drops straddle the rising path. Keep the shared exit
                // beyond it and let the nearer fork pass below the last row.
                if (rejoins)
                {
                    // The recovery can turn back from the far side. Keep the
                    // intervening descent and its own recovery in a free column.
                    alignColumns = true;
                    splitHandoffs.Add(stepId);
                    splitHandoffs.Add(resume!);
                    AddDrop(side);
                    AddDrop(resume!);
                }
                if (Before(Finish) is { } last && (Id(last) == next || Id(last) == resume)) joinRanks.Set(Finish, new(Id(last), 0));
                joinRanks.Set(side, new(join, 0));
                joinRanks.Set(to, new(Finish, 1, Minimum: true));
                splitHandoffs.Add(next!);
                AddDrop(rejoins ? to : next!);
                AddHandoffs(side, [to]);
                bottomBypass = new(stepId, to);
            }
            else if (alignHandoffs && exits.Count == 1)
            {
                joinRanks.Set(exits[0], new(join, 1));
                AddHandoffs(side, [exits[0]]);
            }
        }
    }

    // `prior` lies in a lane above `step`.
    void PlanDescent(string join, JsonObject step, JsonObject prior, List<string> parents)
    {
        var (stepId, priorId) = (Id(step), Id(prior));
        // Stacking all three cards seals both ends of a shortcut across
        // consecutive descents. Leave a clear approach above its target.
        if (joinProbe is not null && alignColumns && RowOf(join) > RowOf(stepId) && parents.Contains(priorId))
        {
            splitHandoffs.Add(join);
            joinProbe.Used = true;
            // A straight retry across the skipped lane cuts the descent.
            // Reserve the shortcut first and turn back above its entry.
            if (nextInLane?.Get(stepId) is { } retry && RowOf(priorId) == 0 && joinProbe.TopBypass is null && joinProbe.Rising is null
                && Outgoing(retry).Any(edge => Returns(edge) && To(edge) == stepId))
            {
                splitHandoffs.Add(retry);
                joinProbe.TopBypass = new(priorId, join, retry, stepId, new JsMap<string, string>().With(retry, Id(Before(retry)!)));
            }
        }
        var destination = LaneOf(join);
        var above = Row(destination) < Row(Lane(step));
        var siblings = parents.Where(id => !spine.Has(id) && LaneOf(id) == Lane(step)).ToList();
        var parallel = joinProbe is not null && above && parents.Count == 2 && siblings.Count == 1 && BranchesFrom(siblings[0], prior);
        if (parallel || (alignHandoffs && above && siblings.Count > 0))
        {
            // Separate the drop and return columns for parallel workers.
            // A longer branch straddles the short path before returning.
            if (parallel || siblings.Any(end => Incoming(end).Any(id => BranchesFrom(id, prior) && LaneOf(id) == Lane(step))))
            {
                splitHandoffs.Add(stepId);
                splitHandoffs.Add(join);
            }
            if (!parallel) return;
            joinRanks.Set(siblings[0], new(priorId, 0));
            AddHandoffs(priorId, [stepId, siblings[0]]);
            // A shared failure can descend from the preceding step without
            // passing through either worker.
            if (Before(priorId) is not { } earlier || Lane(earlier) != Lane(prior)) return;
            foreach (var to in Outgoing(priorId).Select(To))
            {
                if (incoming.Get(to) is { Count: 2 } sources && sources.Contains(Id(earlier)) && Outgoing(to).Count == 0 && IsException(RowOf(to)))
                    joinRanks.Set(to, new(Id(earlier), 0));
            }
            return;
        }
        if (joinProbe is null || IsException(Row(Lane(step)))) return;
        // Put a short alternative on the approach side of a turn. Beyond
        // the join it can cut across the join's vertical handoffs. At the
        // first turn, open a slot for an exit competing with the next fork.
        var previous = Before(priorId);
        var firstTurn = previous is null && localForks.Has(join) && !beforeStep.Has(priorId);
        if (destination == Lane(step) && (firstTurn || (previous is not null && Lane(previous) == Lane(prior))))
        {
            var alternatives = Outgoing(stepId).Where(edge =>
            {
                var to = To(edge);
                if (Returns(edge) || !BranchesFrom(to, step) || LaneOf(to) != Lane(step) || joinRanks.Has(to)) return false;
                var exits = Outgoing(to);
                return exits.Count == 0 || (!firstTurn && exits.Count == 1 && To(exits[0]) == join && !Returns(exits[0]));
            }).Select(To).ToList();
            if (alternatives.Count == 1)
            {
                var to = alternatives[0];
                alignColumns = true;
                if (firstTurn)
                {
                    beforeStep.Set(priorId, [to]);
                    joinProbe.Used = true;
                }
                else if (Outgoing(to).Count > 0 && !beforeStep.Has(join) && DropsFrom(Id(previous!)).Any(edge => RowOf(To(edge)) > RowOf(stepId)))
                {
                    // The preceding column carries a through drop. Keep the
                    // alternative between its fork and join, under the shortcut.
                    beforeStep.Set(join, [to]);
                    (joinProbe.ForkRows ??= new()).Set(stepId, new(to, join));
                    joinProbe.Used = true;
                }
                else joinRanks.Set(to, new(Id(previous!), 0));
            }
        }
        // A downward continuation followed by a right turn blocks the
        // higher exit. Reuse a free column on the approach side of the
        // descent before spending a new rank on the lower step.
        if (alignHandoffs && destination == Lane(step))
        {
            var (upper, lower) = (DropsFrom(priorId), DropsFrom(stepId));
            if (upper.Count > 0 && lower.Count > 0)
            {
                var approach = previous is null ? null : Before(Id(previous));
                // Two terminals can share the approach and the column directly
                // below the upper step. Leave the next column for the lower exit.
                var reuse = approach is not null && Lane(approach) == Lane(previous!) && RowOf(Id(previous!)) < RowOf(priorId)
                    && DropsFrom(Id(approach)).Count == 0 && DropsFrom(Id(previous!)).Count == 0
                    && upper.Count <= 2 && upper.All(edge => RowOf(To(edge)) == RowOf(To(upper[0]))
                        && Outgoing(To(edge)).Count == 0 && !joinRanks.Has(To(edge)));
                if (reuse)
                {
                    Js.Sort(upper, CompareWorkflowEdges);
                    joinRanks.Set(To(upper[0]), new(Id(approach!), 0));
                }
                if (!reuse || upper.Count > 1) splitHandoffs.Add(stepId);
                foreach (var edge in upper.Concat(lower)) AddDrop(To(edge));
            }
        }
        if (destination == Lane(prior) && siblings.Count == 0)
        {
            PlanDiamond(join, step, prior, parents);
            return;
        }
        if (siblings.Count != 1) return;
        var last = siblings[0];
        var fork = branchParents.Get(last);
        if (destination == Lane(step) && parents.Count == 2)
        {
            // Walk back through a short, unambiguous alternative. Start below
            // the fork and let the lane cursor reserve the rest before the join.
            List<string> chain = [last];
            while (chain.Count < 3)
            {
                if (Incoming(chain[0]) is not [var parent] || spine.Has(parent) || LaneOf(parent) != Lane(step)) break;
                chain.Insert(0, parent);
            }
            if (!BranchesFrom(chain[0], prior)) return;
            if (chain.Count == 1) splitHandoffs.Add(stepId);
            else beforeStep.Set(stepId, chain);
            joinRanks.Set(chain[0], new(priorId, 0));
        }
        else if (above && fork is not null && fork == previous && Lane(fork) == Lane(prior))
        {
            var exits = DropsFrom(priorId).Where(edge => RowOf(To(edge)) > RowOf(stepId)).ToList();
            if (exits.Count == 0) return;
            if (exits.Count > 1 && exits.All(edge => Outgoing(To(edge)).Count == 0))
            {
                // The two returns enclose the right side. Reserve consecutive
                // drop tracks on the approach side, in canonical branch order.
                Js.Sort(exits, CompareWorkflowEdges);
                joinRanks.Set(priorId, new(Id(fork), exits.Count));
                for (var offset = 0; offset < exits.Count; offset++) joinRanks.Set(To(exits[offset]), new(Id(fork), offset));
                AddHandoffs(priorId, [.. exits.Select(To)]);
            }
            // Put the main step under the decision and leave the far side
            // of the shortcut open for both returns to the shared join.
            joinRanks.Set(stepId, new(priorId, 0));
            joinRanks.Set(last, new(priorId, 1));
            joinRanks.Set(join, new(priorId, 2));
        }
    }

    // The path goes down one step and returns to the lane of `prior`.
    void PlanDiamond(string join, JsonObject step, JsonObject prior, List<string> parents)
    {
        var (probe, stepId, priorId) = (joinProbe!, Id(step), Id(prior));
        // In a diamond with an input and output above, stacking the
        // parallel workers seals one failure inside the diamond. Give
        // the side worker its own drop and return over the input card.
        var peer = parents.Find(id => BranchesFrom(id, prior) && LaneOf(id) == Lane(prior));
        var entry = Before(priorId);
        var next = Outgoing(join).Select(To).FirstOrDefault(to => Before(to) is { } source && Id(source) == join);
        if (peer is not null && entry is not null && next is not null && Lane(entry) == LaneOf(next)
            && Row(Lane(entry)) < Row(Lane(prior)) && DropsFrom(peer).Count > 0 && DropsFrom(stepId).Count > 0)
        {
            beforeStep.Set(Id(entry), [peer]);
            joinRanks.Set(Id(entry), new(peer, 1));
            joinRanks.Set(priorId, new(Id(entry), 0));
            joinRanks.Set(stepId, new(priorId, 0));
            localForks.Delete(priorId);
            splitHandoffs.Add(next);
            (probe.Returns ??= new()).Set(peer, Id(entry));
            return;
        }
        // A descent with recoveries feeding the same join needs the
        // first exit under the fork. Starting one rank later puts a
        // straight return across the lower step's remaining drops.
        var returns = parents.Where(id => (BranchesFrom(id, prior) || BranchesFrom(id, step)) && Outgoing(id).Count == 1 && IsException(RowOf(id))).ToList();
        if (returns.Select(id => branchParents.Get(id)!).Distinct().Count() == 2)
        {
            splitHandoffs.Add(stepId);
            splitHandoffs.Add(join);
            foreach (var id in returns) ReserveDrop(id, Id(branchParents.Get(id)!));
        }
        // A straight return between a fork and its primary step can
        // seal off the approach. At the head of a path we can put the
        // two branches on opposite sides without displacing a prior step.
        var branches = Outgoing(priorId).Select(To).Where(to => BranchesFrom(to, prior) && LaneOf(to) == Lane(step)).ToList();
        if (branches.Count != 1) return;
        var side = branches[0];
        var exits = Outgoing(side).Where(edge => !Returns(edge) && !spine.Has(To(edge))
            && LaneOf(To(edge)) == Lane(prior) && Incoming(To(edge)).Count == 1 && Outgoing(To(edge)).Count == 0).Select(To).ToList();
        if (exits.Count != 1) return;
        var leaf = exits[0];
        if (entry is null)
        {
            beforeStep.Set(priorId, [leaf]);
            joinRanks.Set(side, new(leaf, 0));
            splitHandoffs.Add(stepId);
        }
        else
        {
            beforeStep.Set(stepId, [side, leaf]);
            joinRanks.Set(side, new(priorId, 1));
            joinRanks.Set(leaf, new(side, 0));
        }
        AddHandoffs(priorId, [stepId, side]);
    }

    // The last step of a run of failures can drop into the top of the
    // recovery. Reserve the side ports for earlier steps in path order.
    SharedDrop? SharedRecovery(string id, List<string> parents)
    {
        var row = RowOf(parents[0]);
        if (row >= RowOf(id) || !parents.All(p => stepIndex.Has(p) && RowOf(p) == row)
            || parents.Distinct(StringComparer.Ordinal).Count() != parents.Count) return null;
        var sources = parents.ToList();
        Js.Sort(sources, (a, b) => stepIndex.Get(a) - stepIndex.Get(b));
        var last = sources[^1];
        // A branch that starts before an intervening drop cannot pass it
        // on the way back to the final step.
        int? ForkStep(string p) => branchParents.Get(p) is { } fork ? StepOf(Id(fork)) : null;
        var branches = Incoming(last).Where(p => RowOf(p) > row && RowOf(p) < RowOf(id)
            && branchParents.Get(p) is { } fork && RowOf(Id(fork)) == row && ForkStep(p) < stepIndex.Get(last)).ToList();
        Js.Sort(branches, (a, b) => ForkStep(a) - ForkStep(b) is { } steps and not 0 ? steps : StableCompare(a, b));
        var outer = branches.Find(p => ForkStep(p) < stepIndex.Get(sources[^2]));
        // In a same-lane diamond the alternative must precede the last
        // failing step, leaving the column below that step open for its drop.
        var local = Incoming(last).Where(p => RowOf(p) == row && branchParents.Get(p) is { } fork
            && RowOf(Id(fork)) == row && ForkStep(p) == stepIndex.Get(last) - 1).ToList();
        if (local.Count == 1) return new(sources, branches, local[0], outer);
        return sources.Count >= 3 || outer is not null ? new(sources, branches, null, outer) : null;
    }

    // Index only visits separated by a trip through another lane.
    JsMap<string, string> LaneRevisits()
    {
        var previous = new Dictionary<int, string>();   // lookup only; -1 for a step without a lane
        var visits = new JsMap<string, string>();
        for (var i = 0; i < mainPath.Count; i++)
        {
            var row = RowOf(mainPath[i]) ?? -1;
            if (previous.TryGetValue(row, out var prior) && prior != mainPath[i - 1]) visits.Set(prior, mainPath[i]);
            previous[row] = mainPath[i];
        }
        return visits;
    }

    // A retry back to an earlier stage, or a failure rising to a shared
    // terminal, can enclose a local skip in the first row. Only reserve an
    // unambiguous pair so the choice of tracks never depends on ID order.
    TopBypass? NestedTopReturn()
    {
        var skips = branchParents.Entries.Where(entry => RowOf(entry.Key) == 0 && RowOf(Id(entry.Value)) == 0
            && RowOf(After(Id(entry.Value))) == 0 && Outgoing(entry.Key).All(Returns)).ToList();
        if (skips.Count != 1) return null;
        var (side, fork) = (skips[0].Key, Id(skips[0].Value));
        bool Earlier(string id) => RowOf(id) > 0 && StepOf(id) < StepOf(fork);
        var returns = w.Edges.Where(edge => (Returns(edge) && From(edge) == side && Earlier(To(edge)))
            || (edge.Str("role") == "error" && Earlier(From(edge)) && RowOf(To(edge)) == 0 && !stepIndex.Has(To(edge))
                && Incoming(To(edge)).Count > 1 && Outgoing(To(edge)).Count == 0)).ToList();
        if (returns.Count != 1) return null;
        var (from, to) = (From(returns[0]), To(returns[0]));
        // Keep a shaft beside both main-path handoffs, even on packed ranks.
        var turns = new JsMap<string, string>();
        foreach (var id in (string[])[from == side ? to : from, fork]) turns.Set(id, stepIndex.Get(id) is > 0 and var step ? mainPath[step - 1] : null!);
        return new(fork, side, from, to, turns);
    }

    // Order off-path nodes topologically so multi-step side branches always rank
    // after their predecessors, breaking ties among ready nodes by earliest spine
    // fork and canonical edge/node order so declaration order cannot shift columns.
    List<string> OrderBranchNodes(List<string> seeded)
    {
        var placed = seeded.ToHashSet(StringComparer.Ordinal);
        var remaining = w.Nodes.Select(Id).Where(id => !placed.Contains(id)).ToList();
        if (remaining.Count < 2) return remaining;

        var spineSize = stepIndex.Count;
        var priority = new JsMap<string, (int Rank, JsonObject Edge)>();
        void Consider(string id, JsonObject edge)
        {
            var rank = StepOf(From(edge)) ?? spineSize;
            if (!priority.Has(id) || priority.Get(id) is var prev && (rank < prev.Rank || (rank == prev.Rank && CompareWorkflowEdges(edge, prev.Edge) < 0)))
                priority.Set(id, (rank, edge));
        }
        var hasIncoming = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in w.Edges)
        {
            if (Returns(edge) || placed.Contains(To(edge))) continue;
            hasIncoming.Add(To(edge));
            Consider(To(edge), edge);
        }
        foreach (var edge in w.Edges)
        {
            if (Returns(edge) || placed.Contains(From(edge)) || hasIncoming.Contains(From(edge))) continue;
            Consider(From(edge), edge);
        }
        int RankOr(string id, int missing) => priority.Has(id) ? priority.Get(id).Rank : missing;
        double CompareReady(string a, string b)
        {
            var ranks = RankOr(a, spineSize + 1) - RankOr(b, spineSize + 1);
            if (ranks != 0) return ranks;
            var tie = priority.Has(a) && priority.Has(b) ? CompareWorkflowEdges(priority.Get(a).Edge, priority.Get(b).Edge) : 0;
            if (tie == 0) tie = StableCompare(a, b);
            return reverseReadyTies ? -tie : tie;
        }

        var forkRank = new JsMap<string, int>();
        foreach (var id in remaining) forkRank.Set(id, RankOr(id, spineSize));
        for (var relaxed = true; relaxed;)
        {
            relaxed = false;
            foreach (var id in remaining)
            {
                foreach (var parent in Incoming(id))
                {
                    if (!forkRank.Has(parent) || forkRank.Get(parent) >= forkRank.Get(id)) continue;
                    forkRank.Set(id, forkRank.Get(parent));
                    relaxed = true;
                }
            }
        }
        var parentsById = new JsMap<string, JsSet<string>>();
        var successors = new JsMap<string, List<string>>();
        foreach (var id in remaining)
        {
            parentsById.Set(id, new());
            successors.Set(id, []);
        }
        foreach (var id in remaining)
        {
            var directRank = RankOr(id, spineSize);
            var directExceptionTerminal = directRank < spineSize && IsException(RowOf(id)) && Outgoing(id).Count == 0;
            foreach (var parent in Incoming(id))
            {
                if (parent == id || !forkRank.Has(parent) || parentsById.Get(id)!.Has(parent)) continue;
                // A directly anchored terminal exception recovery keeps its earlier drop
                // column instead of waiting behind a later fork merging back into it.
                if (directExceptionTerminal && forkRank.Get(parent) > directRank) continue;
                parentsById.Get(id)!.Add(parent);
                successors.Get(parent)!.Add(id);
            }
        }

        var pending = new JsMap<string, int>();
        var ready = new List<string>();
        var sorted = remaining.ToList();
        Js.Sort(sorted, CompareReady);
        foreach (var id in sorted)
        {
            if (parentsById.Get(id)!.Count is var count and > 0) pending.Set(id, count);
            else ready.Add(id);
        }
        var ordered = new List<string>();
        while (ordered.Count < remaining.Count)
        {
            if (ready.Count == 0)
            {
                var start = SemanticPlacement.SourceSccStart(pending, parentsById, successors);
                pending.Delete(start);
                ready.Add(start);
            }
            Js.Sort(ready, CompareReady);
            var id = ready[0];
            ready.RemoveAt(0);
            ordered.Add(id);
            SemanticPlacement.Release(successors.Get(id)!, pending, ready);
        }
        return ordered;
    }

    void AssignColumns()
    {
        // Earlier forks claim their side columns first, while multi-step side
        // branches stay in topological order so edge IDs cannot invert columns.
        List<string> seeded = [.. mainPath.SelectMany(id => (beforeStep.Get(id) ?? []).Append(id)), .. joinProbe?.SharedDrops?.Keys ?? []];
        var order = phases.Count > 0 ? seeded.Concat(w.Edges.SelectMany(edge => new[] { From(edge), To(edge) })).Concat(byId.Keys)
            : spine.Count > 0 ? seeded.Concat(OrderBranchNodes(seeded))
            : SemanticPlacement.DependencyOrder(incoming);
        var buckets = phases.Select(phase => (Phase: (JsonObject?)phase, Members: new List<string>())).ToList();
        buckets.Add((null, []));
        foreach (var id in order.Distinct(StringComparer.Ordinal))
            if (byId.Has(id)) buckets.Find(bucket => bucket.Phase == membership.Get(id)).Members.Add(id);
        double start = 0;
        foreach (var (phase, members) in buckets)
        {
            var next = new JsMap<string, double>();
            var end = start - 1;
            foreach (var id in members)
            {
                var node = byId.Get(id)!;
                var lane = Lane(node);
                // Across lanes a phase can advance vertically. Without a phase,
                // reserve a new rank for each dependency on the primary path.
                var target = phase is not null ? (spine.Has(id) ? end : start)
                    : spine.Has(id) || spine.Count == 0 ? end + 1
                    : Js.MaxOf(Incoming(id).Select(from => (columns.Has(from) ? columns.Get(from) : start - 1) + 1), start);
                if (alignColumns && Incoming(id).Count > 0 && !(joinProbe?.RecoveryJoins?.Has(id) ?? false)) target = AlignedTarget(id, lane, start, end, next);
                var parent = branchParents.Get(id);
                var rank = joinRanks.Get(id);
                if (rank is not null)
                {
                    var reserved = ColumnOf(rank.Anchor) + rank.Offset;
                    target = rank.Minimum ? Math.Max(reserved, target) : reserved;
                }
                // Reject the speculative plan before a non-finite column can enter
                // the occupied set. The compiler retries on the ordinary grid.
                if (!double.IsFinite(target)) throw new InvalidOperationException($"Unresolved workflow column for \"{id}\".");
                var used = branchLanes.Get(lane);
                var cursor = next.Has(lane) ? next.Get(lane) : start;
                var col = parent is null ? Math.Max(cursor, target) : BranchColumn(used!, target,
                    returnsToLane: alignColumns && Before(Id(parent)) is { } entry && Lane(entry) == lane,
                    allowEarlier: alignColumns && Lane(parent) != lane && Outgoing(id).Count == 0,
                    exitColumn: rank is { Offset: 0 } ? target
                        : rank is null && exceptionExits.Has(id) && columns.Has(Id(parent)) ? columns.Get(Id(parent)) : null);
                used?.Add(col);
                columns.Set(id, col);
                next.Set(lane, Math.Max(cursor, col + 1));
                end = Math.Max(end, col);
            }
            start = end + 1;
        }
    }

    // A handoff can descend in its parent's column. The per-lane
    // cursor still advances every same-lane dependency, and a later
    // phase cannot move back into the preceding phase.
    double AlignedTarget(string id, string lane, double start, double end, JsMap<string, double> next)
    {
        var target = Js.MaxOf(Incoming(id).Select(from => columns.Has(from) ? columns.Get(from) : start), spine.Has(id) ? end : start);
        if ((branchParents.Count == 0 && splitHandoffs.Count == 0) || Before(id) is not { } prior || Lane(prior) == lane) return target;
        // An earlier alternative landing in the fork's lane gets first
        // choice of the vacant columns. Leave room for the local exit
        // too, before the main path returns and seals its approach.
        if (localForks.Has(Id(prior)))
        {
            var alternatives = alignHandoffs && (nextInLane?.Has(Id(prior)) ?? false) && Before(Id(prior)) is { } entry && Lane(entry) != Lane(prior)
                ? Outgoing(Id(entry)).Count(edge => !Returns(edge) && BranchesFrom(To(edge), entry) && LaneOf(To(edge)) == Lane(prior) && !columns.Has(To(edge)))
                : 0;
            if (alternatives > 0) joinProbe!.Used = true;
            next.Set(Lane(prior), ColumnOf(Id(prior)) + 2 + alternatives);
        }
        if (splitHandoffs.Has(id)) target = Math.Max(target, ColumnOf(Id(prior)) + 1);
        // Leave a shaft beside the main path if a branch can occupy
        // the handoff column in an intervening lane.
        if (Row(Lane(prior)) is not { } a || Row(lane) is not { } b) return target;
        for (var i = Math.Min(a, b) + 1; i < Math.Max(a, b); i++)
        {
            if (branchLanes.Has(IdKey(w.Lanes[i]["id"]))) return target + 1;
        }
        return target;
    }

    // The spine gets first choice of columns. Its last visit to a lane must
    // not push an earlier exit past every free slot beside its parent.
    static double BranchColumn(HashSet<double> used, double target, bool returnsToLane, bool allowEarlier, double? exitColumn)
    {
        // A branch can descend directly before a shared continuation.
        if (exitColumn is { } exit && !used.Contains(exit)) return exit;
        // Offset a branch going back to the previous lane so it does not
        // reverse along the incoming handoff.
        var distance = returnsToLane ? 1 : 0;
        while (used.Contains(target + distance))
        {
            // Only a terminal can move left without reversing its continuation.
            if (allowEarlier && distance <= target && !used.Contains(target - distance)) return target - distance;
            distance++;
        }
        return target + distance;
    }

    // Only exchange terminal slots. A recovery with successors has already
    // contributed to their columns. The closest parent gets the direct drop
    // even if its edge appeared last or its sibling was placed first.
    void AlignTerminalDrops()
    {
        var slots = new JsMap<(int? Lane, double Col), (string? Direct, string? Closest, double Distance)>();
        foreach (var id in exceptionExits)
        {
            if (Outgoing(id).Count > 0) continue;
            var parent = branchParents.Get(id)!;
            var (lane, col) = (RowOf(id), ColumnOf(Id(parent)));
            var slot = slots.Has((lane, col)) ? slots.Get((lane, col)) : (null, null, double.PositiveInfinity);
            double distance = lane - Row(Lane(parent)) is { } rows ? Math.Abs(rows) : double.NaN;
            if (ColumnOf(id) == col) slot.Direct = id;
            if (distance < slot.Distance || (distance == slot.Distance && slot.Direct == id)) (slot.Distance, slot.Closest) = (distance, id);
            slots.Set((lane, col), slot);
        }
        foreach (var ((_, col), (direct, closest, _)) in slots.Entries)
        {
            if (direct is null || closest is null || direct == closest) continue;
            columns.Set(direct, ColumnOf(closest));
            columns.Set(closest, col);
        }
    }

    // A final join has no continuation to displace. Take the first clear
    // column past its sources, including any late side exits in the scan.
    void PlaceFinalJoin()
    {
        if (mainPath.Count == 0 || joinProbe?.RecoveryJoins?.Get(Finish) is not { } returns || Outgoing(Finish).Count > 0) return;
        var row = RowOf(Finish);
        var lower = w.Nodes.Where(node => Id(node) != Finish && Row(Lane(node)) >= row).ToList();
        var occupied = lower.Select(node => ColumnOf(Id(node))).ToHashSet();
        var col = Js.MaxOf(returns.Select(id => ColumnOf(id) + 1), ColumnOf(Finish));
        while (occupied.Contains(col)) col++;
        columns.Set(Finish, col);
        joinProbe.FinalJoin = new(Finish, [.. lower.Where(node => Row(Lane(node)) > row && Lane(node) != IdKey(w.Lanes[^1]["id"])
            && ColumnOf(Id(node)) < col).Select(Id)]);
    }
}
