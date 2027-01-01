using System.Text.Json.Nodes;
using Xunit;
using static Archify.Net.WorkflowModel;

namespace Archify.Net.Tests;

// The workflow layouts that only a retry asks for, against Node (tools/workflow-plans.mjs, fixtures/js/workflow-plans.json).
public class WorkflowPlanTests
{
    static readonly JsonArray Fx = JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("js/workflow-plans.json")))!.AsArray();
    public static IEnumerable<object[]> Rows() => Fx.Select(row => new object[] { row!["name"]!.GetValue<string>() });

    [Theory, MemberData(nameof(Rows))]
    public void Plans_match_Node(string name)
    {
        var row = Fx.Single(item => item!["name"]!.GetValue<string>() == name)!;
        var expected = row["plans"]!.AsObject();
        var actual = WorkflowPlanJson.Of(JsonNode.Parse(Fixtures.Lf(Path.Combine(Fixtures.RepoRoot, row["input"]!.GetValue<string>())))!.AsObject());
        foreach (var (plan, value) in expected) Assert.Equal($"{plan} {Js.Stringify(value)}", $"{plan} {Js.Stringify(actual[plan])}");
        Assert.Equal(expected.Count, actual.Count);
    }
}

internal static class WorkflowPlanJson
{
    static JsonArray Arr<T>(IEnumerable<T> items, Func<T, JsonNode?> map) => new([.. items.Select(map)]);
    static JsonNode? N(double? value) => value is { } d && double.IsFinite(d) ? JsonValue.Create(d) : null;
    static JsonArray Nums(params double?[] values) => Arr(values, N);
    static JsonArray Strings(IEnumerable<string> items) => Arr(items, s => JsonValue.Create(s));
    static JsonArray? Entries<TKey, T>(JsMap<TKey, T>? map, Func<TKey, T, JsonNode?> entry) where TKey : notnull =>
        map is null ? null : Arr(map.Entries, pair => entry(pair.Key, pair.Value));
    static JsonNode? Id(JsonObject item) => item["id"]?.DeepClone();

    sealed record Plan(WorkflowDoc Canonical, JsMap<string, Box> Nodes, WorkflowWidths Widths, JsonObject Result);

    static Plan Run(JsonObject document, WorkflowFeedback feedback, Func<RenderContext, WorkflowDoc, WorkflowWidths, WorkflowDoc>? resize = null)
    {
        var ctx = new RenderContext(DiagramType.Workflow, document, new RenderOptions());
        ctx.Locale.Register(document.Obj("meta").Str("locale"), document.Obj("meta").Obj("translations"));
        var widths = new WorkflowWidths();
        var c = CanonicalReadableWorkflow(WithWorkflowCaptions(WorkflowScene.PlaceCards(ctx, WorkflowDoc.From(document), feedback, widths).Workflow), widths, null);
        if (resize is not null) c = resize(ctx, c, widths);
        var layout = WorkflowScene.CreateLayout(c, feedback, widths);
        var legend = WorkflowScene.ResolveWorkflowLegendFootprint(ctx, c, layout, WorkflowScene.WorkflowChangeReview(c));
        var lanes = new WorkflowLaneGeometry(ctx, c, layout, legend.LegendExtraHeight, legend.MinimumCanvasWidth);
        var nodes = WorkflowScene.MeasureWorkflowNodes(ctx, c, layout, lanes, widths);
        var fonts = WorkflowScene.NodeFonts(layout);
        return new(c, nodes, widths, new JsonObject
        {
            ["size"] = Nums(layout.LaneX, layout.LaneY, layout.LaneW, layout.LaneGap, layout.LaneTitleH, layout.DefaultViewBoxWidth, lanes.AutoHeight, lanes.LegendY()),
            ["laneHeights"] = Arr(layout.LaneHeights!, h => N(h)),
            ["colXs"] = Arr(layout.ColXs, x => N(x)),
            ["laneLabelWidth"] = N(layout.LaneLabelWidth),
            ["compactLaneWidth"] = N(layout.CompactLaneWidth),
            ["channels"] = Entries(layout.Channels, (e, t) => new JsonArray(c.Edges.IndexOf(e), t.Sign, N(t.Distance), N(t.Start), N(t.End), N(t.Width), N(t.Height), Strings(t.Parts!))),
            ["phaseSpans"] = Entries(layout.PhaseSpans, (p, s) => new JsonArray(Id(p), N(s.X), N(s.Width), N(s.Cx))),
            ["phaseStarts"] = Entries(layout.PhaseStarts, (id, p) => new JsonArray(id, Id(p))),
            ["groupSpans"] = Entries(layout.GroupSpans, (g, s) => new JsonArray(Id(g), N(s.X), N(s.Width), N(s.Top), N(s.Height))),
            ["captions"] = layout.GroupSpans is not null ? null : Entries(PlaceGroupCaptions(c, layout.ColXs, widths, feedback.ReturnFan), (g, x) => new JsonArray(Id(g), N(x))),
            ["probe"] = feedback.CardProbe is not { } probe ? null : new JsonObject
            {
                ["used"] = probe.Used, ["labelOffset"] = probe.LabelOffset is { } offset ? JsonValue.Create(offset) : null,
                ["widths"] = Entries(probe.Widths, (id, width) => new JsonArray(id, N(width))),
            },
            ["nodes"] = Arr(nodes.Values, n =>
            {
                var card = WorkflowCards.WorkflowCardRows(n.Source, n.Width, n.Height, n.Card, fonts).Layout;
                return new JsonObject
                {
                    ["id"] = n.Id, ["box"] = Nums(n.X, n.Y, n.Width, n.Height, n.Cx, n.Cy), ["sigil"] = Nums(card.Sigil.BadgeSize, card.Sigil.Y),
                    ["rows"] = Arr((card.Rows with { Step = null }).All, r => new JsonArray(N(r.Y), N(r.Font), N(r.Limit), N(r.Length), r.Parts is null ? null : Strings(r.Parts))),
                    ["problems"] = Strings(WorkflowScene.MeasureWorkflowNodeText(n.Source, n.Width, n.Brand, n.Card, fonts).Problems),
                };
            }),
        });
    }

    public static JsonObject Of(JsonObject document)
    {
        var plans = new JsonObject
        {
            ["cards"] = Run(document, new() { CardProbe = new() }).Result,
            ["rescue"] = Run(document, new() { Rescue = true }).Result,
            ["channels"] = Run(document, new() { Channels = true }).Result,
        };
        var plain = Run(document, WorkflowFeedback.None);
        var w = plain.Canonical;
        var entryLanes = BlockedLaneEntries(w, null);
        plans["entries"] = new JsonObject { ["lanes"] = Arr(entryLanes, lane => JsonValue.Create(lane)) };
        if (entryLanes.Count > 0) plans["entryLanes"] = Run(document, new() { EntryLanes = entryLanes, BalanceMargins = true }).Result;
        var fans = WorkflowReturnFan.ReturnFans(w, w.Edges.Select(edge => (IdKey(edge["from"]), IdKey(edge["to"]))));
        var rows = new JsonArray();
        var ctx = new RenderContext(DiagramType.Workflow, document, new RenderOptions());
        foreach (var fan in fans)
        {
            plans[$"fan{rows.Count}"] = Run(document, new() { ReturnFan = fan }, (c, doc, _) => WorkflowReturnFan.SizeReturnFan(c, doc, null, fan).Workflow ?? doc).Result;
            var (sized, widths) = WorkflowReturnFan.SizeReturnFan(ctx, w, null, fan);
            rows.Add(new JsonObject
            {
                ["source"] = Id(fan.Source), ["near"] = Id(fan.Near), ["far"] = Id(fan.Far), ["order"] = new JsonArray(fan.NearIndex, fan.FarIndex), ["side"] = fan.Side,
                ["widths"] = Entries(widths, (id, width) => new JsonArray(id, N(width))),
                ["heights"] = sized is null ? null : Arr(sized.Nodes, n => N(n.Num("height"))),
                ["points"] = Arr(new[] { fan.Near, fan.Far }.Select((to, rank) => WorkflowReturnFan.NestedReturnPoints(
                    plain.Nodes.Get(IdKey(fan.Source["id"]))!, plain.Nodes.Get(IdKey(to["id"]))!, null, null, fan.Side, rank, plain.Nodes)),
                    points => Arr(points, p => Nums(p.X, p.Y))),
            });
        }
        plans["fans"] = rows;
        return plans;
    }
}
