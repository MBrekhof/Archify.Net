using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// Two returns of one source. upstream's `order`: the authored indexes of the inner and the outer one.
internal sealed record ReturnFan(JsonObject Source, JsonObject Near, JsonObject Far, int NearIndex, int FarIndex, string Side);

// workflow-return-fan.mjs.
internal static class WorkflowReturnFan
{
    // Two returns from the last lane to successive stages can be nested below
    // the source. The inner path leaves first, while the longer one wraps around
    // it. Keep authored indexes across canonical sorting and text-sizing clones.
    public static List<ReturnFan> ReturnFans(WorkflowDoc w, IEnumerable<(string From, string To)> relationships)
    {
        var affected = relationships.SelectMany(edge => new[] { edge.From, edge.To }).ToHashSet(StringComparer.Ordinal);
        // The reported crossing can be one link downstream of a blocked return.
        var endpoints = affected.ToHashSet(StringComparer.Ordinal);
        foreach (var edge in w.Edges)
        {
            if (endpoints.Contains(IdKey(edge["from"]))) affected.Add(IdKey(edge["to"]));
            if (endpoints.Contains(IdKey(edge["to"]))) affected.Add(IdKey(edge["from"]));
        }
        var nodes = ById(w.Nodes);
        var exits = new JsMap<JsonObject, List<(JsonObject Edge, int Index, JsonObject Target)>>();
        for (var index = 0; index < w.Edges.Count; index++)
        {
            var edge = w.Edges[index];
            var source = nodes.Get(IdKey(edge["from"]))!;
            if (!StrictEquals(source["lane"], w.Lanes[^1]["id"])) continue;
            if (!exits.Has(source)) exits.Set(source, []);
            exits.Get(source)!.Add((edge, index, nodes.Get(IdKey(edge["to"]))!));
        }
        var fans = new List<ReturnFan>();
        foreach (var (source, pair) in exits.Entries)
        {
            if (pair.Count != 2 || (!affected.Contains(IdKey(source["id"])) && !pair.Any(exit => affected.Contains(IdKey(exit.Target["id"]))))
                || pair.Any(exit => WorkflowCompilation.HasAuthoredRouteAssertions(exit.Edge) || Geometry.HasAuthoredLabelPlacement(exit.Edge)
                    || exit.Edge.ContainsKey("bias"))) continue;
            double Distance(JsonObject target) => Math.Abs(Col(source) - Col(target));
            Js.Sort(pair, (a, b) => Distance(a.Target) - Distance(b.Target));
            var (near, far) = (pair[0], pair[1]);
            if (StrictEquals(near.Target["lane"], source["lane"]) || !StrictEquals(near.Target["lane"], far.Target["lane"])
                || (Col(source) - Col(near.Target)) * (Col(near.Target) - Col(far.Target)) <= 0) continue;
            fans.Add(new(source, near.Target, far.Target, near.Index, far.Index, Col(source) > Col(near.Target) ? "left" : "right"));
        }
        Js.Sort(fans, (a, b) => StableCompare(a.Source["id"], b.Source["id"]));
        return [.. fans.Take(2)];
    }

    // Use the same allowance inside a width probe and across ranked plans.
    public static bool WithinTitleRoutingBudget((double Bends, double Length) wide, (double Bends, double Length) compact) =>
        wide.Bends <= compact.Bends + 1 && wide.Length <= compact.Length * 1.1;

    // A different return order can free the direct approach for a third edge.
    // Require an improvement across the whole diagram before replacing a valid plan.
    // ponytail: no caller passes upstream's `preserveTitle` option.
    public static bool ShorterWorkflowPlan(IEnumerable<IReadOnlyList<Pt>> original, IEnumerable<IReadOnlyList<Pt>> candidate, bool straighten = false,
        bool separateTracks = false)
    {
        static (int Bends, int MaxBends, double Length, int Direct) Totals(IEnumerable<IReadOnlyList<Pt>> edges)
        {
            int bends = 0, maxBends = 0, direct = 0;
            double length = 0;
            foreach (var points in edges)
            {
                if (points.Count == 2) direct++;
                bends += points.Count - 2;
                maxBends = Math.Max(maxBends, points.Count - 2);
                for (var i = 1; i < points.Count; i++) length += Js.Hypot(points[i].X - points[i - 1].X, points[i].Y - points[i - 1].Y);
            }
            return (bends, maxBends, length, direct);
        }
        var before = Totals(original);
        var after = Totals(candidate);
        if (after.MaxBends > before.MaxBends) return false;
        // Removing a crowded track earns no extra bends. Only a simpler
        // route can spend the usual length allowance.
        if (separateTracks) return after.Bends < before.Bends
            ? WithinTitleRoutingBudget((after.Bends, after.Length), (before.Bends, before.Length))
            : after.Bends == before.Bends && after.Length <= before.Length;
        if (after.Bends >= before.Bends) return false;
        return straighten
            ? after.Direct > before.Direct && after.Length < before.Length
            : after.MaxBends < before.MaxBends && after.Length <= before.Length;
    }

    // A branch across intervening columns may need both bottom ports before
    // a later arrival closes its only path around a vertical link.
    public static int? BlockedReturnBranch(WorkflowDoc w, ReturnFan fan, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (var diagnostic in diagnostics)
        {
            foreach (var value in new[] { diagnostic.Subject.Num("index"), diagnostic.Evidence.Obj("otherRelationship").Num("index") })
            {
                if (!IsInteger(value) || value < 0 || value >= w.Edges.Count) continue;
                var index = (int)value!.Value;
                var edge = w.Edges[index];
                if (!StrictEquals(edge["from"], fan.Near["id"]) || WorkflowCompilation.HasAuthoredRouteAssertions(edge)) continue;
                var target = w.Nodes.First(node => StrictEquals(node["id"], edge["to"]));
                if (StrictEquals(target["lane"], fan.Near["lane"]) && Math.Abs(Col(target) - Col(fan.Near)) > 1) return index;
            }
        }
        return null;
    }

    // The nearer stage may need a bottom exit past a box in the same column.
    // Leave a corner gutter plus a clear track without resizing authored widths.
    static JsMap<string, double>? ReturnFanWidths(WorkflowDoc w, ReturnFan fan, JsMap<string, double>? overrides)
    {
        var near = fan.Near;
        if (double.IsFinite(near.Num("width") ?? double.NaN)) return overrides;
        double Automatic(JsonObject node) => Math.Max(AutomaticNodeWidth(node) ?? 92, overrides is null ? 0 : overrides.Get(IdKey(node["id"])));
        var lane = w.Lanes.FindIndex(item => StrictEquals(item["id"], near["lane"]));
        var below = w.Lanes.Skip(lane + 1).Select(item => IdKey(item["id"])).ToHashSet(StringComparer.Ordinal);
        var widths = w.Nodes.Where(node => StrictEquals(node["col"], near["col"]) && below.Contains(IdKey(node["lane"])))
            .Select(node => node.Num("width") ?? Automatic(node));
        var width = Js.MaxOf(widths) + 2 * (HardRouteRhythm.Interior + HardRouteRhythm.Endpoint);
        if (width > WorkflowCards.MaximumAutomaticNodeWidth || width <= Automatic(near)) return overrides;
        return (overrides ?? new()).With(IdKey(near["id"]), width);
    }

    // A return can be the third arrow on a side. Keep enough usable space
    // between the corner gutters for the seven-stroke-wide arrowheads, including
    // on the opposite end of a straight approach that has to follow its slot.
    // A null workflow keeps the caller's.
    public static (WorkflowDoc? Workflow, JsMap<string, double>? WidthOverrides) SizeReturnFan(RenderContext ctx, WorkflowDoc w,
        JsMap<string, double>? widthOverrides, ReturnFan fan)
    {
        var (source, near, side) = (fan.Source, fan.Near, fan.Side);
        var overrides = ReturnFanWidths(w, fan, widthOverrides);
        static bool Resizable(JsonObject node) => !double.IsFinite(node.Num("height") ?? double.NaN) && !node["tag"].Truthy();
        if (!Resizable(near)) return (null, overrides);
        var nodes = ById(w.Nodes);
        var arrivals = w.Edges.Where(edge => StrictEquals(edge["to"], near["id"])
            && (StrictEquals(edge["from"], source["id"]) || (edge["toSide"].Truthy() && edge.Str("toSide") != "auto"
                ? edge.Str("toSide") == side
                : (Col(nodes.Get(IdKey(edge["from"]))!) - Col(near)) * (Col(source) - Col(near)) < 0))).ToList();
        if (arrivals.Count < 3) return (null, overrides);
        var spacing = Math.Min(14, Js.MaxOf(arrivals.Select(edge => WorkflowEdgeStrokeWidth(edge) * 7)));
        var height = 2 * Math.Ceiling(16 + (arrivals.Count - 1) * spacing / 2);
        if (height <= 52 || height > 68) return (null, overrides);
        var aligned = arrivals.Select(edge => IdKey(edge["from"])).Append(IdKey(near["id"])).ToHashSet(StringComparer.Ordinal);
        var sized = w.Spread();
        sized.Nodes = [.. w.Nodes.Select(node =>
        {
            if (!aligned.Contains(IdKey(node["id"])) || !StrictEquals(node["lane"], near["lane"]) || !Resizable(node)) return node;
            var copy = node.DeepClone().AsObject();
            ctx.Brands.CopyMark(node, copy);
            copy["height"] = height;
            return copy;
        })];
        return (sized, overrides);
    }

    public static List<Pt> NestedReturnPoints(Box from, Box to, Pt? fromPort, Pt? toPort, string side, int rank, JsMap<string, Box> nodes)
    {
        var start = fromPort ?? Geometry.Anchor(from, "bottom");
        var end = toPort ?? Geometry.Anchor(to, side);
        var column = nodes.Values.Where(n => StrictEquals(n.Source["col"], to.Source["col"]) && n.Cy >= to.Cy).ToList();
        var x = side == "left"
            ? Js.MinOf(column.Select(n => n.X)) - HardRouteRhythm.Interior
            : Js.MaxOf(column.Select(n => n.X + n.Width)) + HardRouteRhythm.Interior;
        var y = start.Y + (rank + 1) * HardRouteRhythm.Direct;
        return [start, new(start.X, y), new(x, y), new(x, end.Y), end];
    }
}
