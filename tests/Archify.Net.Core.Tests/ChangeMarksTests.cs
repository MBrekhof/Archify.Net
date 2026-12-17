using System.Globalization;
using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// PORT-026 task 0: ChangeMarks against tests/fixtures/js/change-marks.json, which tools/capture-fixtures.mjs records by
// calling upstream's change-marks.mjs over a grid in a fresh process. Strings compare byte for byte, numbers through Js.Stringify.
public class ChangeMarksTests
{
    static readonly JsonObject Fx = (JsonObject)JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("js/change-marks.json")))!;
    static readonly LocaleCatalog Catalog = new();
    static JsonArray Rows(string key) => Fx[key]!.AsArray();
    static string Text(JsonNode? node) => node is null ? "null" : Js.Stringify(node);

    // Non-finite numbers travel as strings ('NaN', 'Infinity', '-Infinity').
    static double D(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? double.Parse(s, CultureInfo.InvariantCulture) : n!.D();
    static Rect R(JsonNode n) => new(D(n["x"]), D(n["y"]), D(n["width"]), D(n["height"]));
    static JsonObject Json(Rect r) => new() { ["x"] = r.X, ["y"] = r.Y, ["width"] = r.Width, ["height"] = r.Height };
    static JsonObject Json(Pt p) => new() { ["x"] = p.X, ["y"] = p.Y };

    static ChangeReview Review(JsonNode? input) => input is null
        ? ChangeMarks.ChangeReviewFor()
        : ChangeMarks.ChangeReviewFor(input["nodes"] as JsonArray, input["edges"] as JsonArray, input["frames"] as JsonArray);

    static readonly Dictionary<string, ChangeReview> Reviews =
        Rows("review").ToDictionary(row => (string)row!["name"]!, row => Review(row!["input"]));

    static LegendEntry Entry(JsonNode n) => new(n.Str("kind")!, n.Str("label")!, Present: n.Bool("present") ?? false, Interactive: n.Bool("interactive"),
        SwatchWidth: n.Num("swatchWidth"), SwatchGap: n.Num("swatchGap"), Change: n.Str("change"), ClassName: n.Str("className"), Marker: n.Str("marker"),
        Dash: n.Str("dash"));

    // The capture's entryShape, key for key.
    static JsonArray Shape(IEnumerable<LegendEntry> entries) => new([.. entries.Select(e => (JsonNode)new JsonObject
    {
        ["kind"] = e.Kind, ["label"] = e.Label, ["change"] = e.Change, ["present"] = e.Present, ["interactive"] = e.Interactive,
        ["swatchWidth"] = e.SwatchWidth, ["swatchGap"] = e.SwatchGap, ["className"] = e.ClassName, ["marker"] = e.Marker, ["dash"] = e.Dash,
    })]);

    [Fact] public void Constants_match_node()
    {
        var constants = Fx["constants"]!;
        Assert.Equal(constants["CHANGE_STATES"]!.AsArray().Select(s => (string)s!), ChangeMarks.ChangeStates);
        Assert.True(D(constants["CHANGE_EDGE_PREFIX_PX"]) == ChangeMarks.ChangeEdgePrefixPx);
        Assert.True(D(constants["CHANGE_BADGE_INSET"]) == ChangeMarks.ChangeBadgeInset);
        Assert.True(D(constants["CHANGE_FRAME_BADGE_GAP"]) == ChangeMarks.ChangeFrameBadgeGap);
    }

    [Fact] public void Change_review_contexts_attrs_and_definitions_match_node()
    {
        foreach (var row in Rows("review"))
        {
            var name = (string)row!["name"]!;
            var review = Reviews[name];
            Assert.True((bool)row["active"]! == review.Active, name);
            Assert.True((bool)row["fixedEmphasisMarkers"]! == review.FixedEmphasisMarkers, name);
            foreach (var (key, context, attrs) in new (string, Func<JsonObject?, string?>, Func<JsonObject?, string>)[]
            {
                ("nodes", review.NodeContext, item => ChangeMarks.ChangeNodeAttrs(review, item)),
                ("edges", review.EdgeContext, item => ChangeMarks.ChangeEdgeAttrs(review, item)),
                ("frames", review.FrameContext, item => ChangeMarks.ChangeFrameAttrs(review, item)),
            })
            {
                foreach (var probe in row[key]!.AsArray())
                {
                    var item = probe![0] as JsonObject;
                    var where = $"{name} {key} {Text(probe[0])}";
                    Assert.True((string?)probe[1] == context(item), where);
                    Assert.True((string)probe[2]! == attrs(item), where);
                }
            }
            Assert.Equal((string)row["definitions"]!, ChangeMarks.ChangeMarkerDefinitions(review));
        }
    }

    [Fact] public void Item_helpers_match_node()
    {
        foreach (var row in Rows("items"))
        {
            var item = row!["item"] as JsonObject;
            var where = Text(row["item"]);
            Assert.True((string)row["itemAttrs"]! == ChangeMarks.ChangeItemAttrs(item), where);
            Assert.True((bool)row["marked"]! == ChangeMarks.IsChangeMarked(item), where);
            Assert.True(D(row["labelExtra"]) == ChangeMarks.ChangeEdgeLabelExtraWidth(item), where);
            Assert.True((string)row["prefix"]! == ChangeMarks.RenderChangeEdgePrefix(item), where);
            Assert.True(D(row["frameBadgeWidth"]) == ChangeMarks.ChangeFrameBadgeWidth(item), where);
            Assert.True((string?)row["strokeVar"] == ChangeMarks.ChangeStrokeVar(item), where);
            Assert.True((string)row["badge"]! == ChangeMarks.RenderChangeBadge(item, 10, 20), where);
        }
    }

    [Fact] public void Badges_match_node()
    {
        foreach (var row in Rows("badges"))
        {
            var opts = row![1]!;
            Assert.Equal((string)row[2]!, ChangeMarks.RenderChangeBadge(row[0] as JsonObject, D(opts["x"]), D(opts["y"]),
                opts.Str("size") ?? "node", opts["fontSize"] is null ? null : D(opts["fontSize"])));
        }
    }

    [Fact] public void Node_badge_positions_match_node()
    {
        foreach (var row in Rows("nodeBadgePos"))
        {
            var opts = row![1]!.AsObject();
            IReadOnlyList<Rect?>? avoid = opts["avoid"] is JsonArray boxes ? [.. boxes.Select(b => b is JsonObject ? R(b) : (Rect?)null)] : null;
            var got = ChangeMarks.NodeChangeBadgePos(R(row[0]!), opts.ContainsKey("rx") ? D(opts["rx"]) : 8, opts.ContainsKey("rightInset") ? D(opts["rightInset"]) : 0,
                opts.ContainsKey("minTop") ? D(opts["minTop"]) : 2, avoid);
            Assert.True(Text(row[2]) == Text(Json(got)), $"{Text(row[0])} {Text(opts)}: {Text(row[2])} vs {Text(Json(got))}");
        }
    }

    [Fact] public void Text_boxes_match_node()
    {
        foreach (var row in Rows("textBoxes"))
        {
            var (x, baseline, fontSize, text) = (D(row!["x"]), D(row["baseline"]), D(row["fontSize"]), row.Str("text"));
            Assert.Equal(Text(row["centred"]), Text(Json(ChangeMarks.CentredTextBox(x, baseline, fontSize, text))));
            Assert.Equal(Text(row["frameTitle"]), Text(Json(ChangeMarks.FrameTitleBox(x, baseline, fontSize, text))));
        }
    }

    [Fact] public void Frame_badge_positions_match_node()
    {
        foreach (var row in Rows("frameBadgePos"))
        {
            var opts = row![1]!.AsObject();
            Pt? fallback = opts["fallback"] is JsonObject f ? new Pt(D(f["x"]), D(f["y"])) : null;
            var got = ChangeMarks.FrameChangeBadgePos(R(row[0]!), opts.ContainsKey("maxRight") ? D(opts["maxRight"]) : double.PositiveInfinity, fallback);
            Assert.True(Text(row[2]) == Text(Json(got)), $"{Text(row[0])} {Text(opts)}");
        }
    }

    [Fact] public void Change_legend_entries_match_node()
    {
        foreach (var row in Rows("changeLegend"))
        {
            var got = ChangeMarks.ChangeLegendEntries(Reviews[(string)row!["review"]!], row["config"] as JsonObject, Catalog, row.Str("locale"));
            Assert.True(Text(row["entries"]) == Text(Shape(got)), Text(row));
        }
    }

    [Fact] public void Review_legend_entries_match_node()
    {
        IReadOnlyList<LegendEntry> input = [.. Rows("reviewLegendInput").Select(n => Entry(n!))];
        foreach (var row in Rows("reviewLegend"))
        {
            var nodeKinds = row!["nodeKinds"] is JsonArray kinds ? kinds.Select(k => (string)k!).ToList() : null;
            var got = ChangeMarks.ReviewLegendEntries(Reviews[(string)row["review"]!], input, row["config"] as JsonObject, nodeKinds);
            var where = $"{row["review"]} {Text(row["config"])} {Text(row["nodeKinds"])}";
            Assert.True((bool)row["sameInstance"]! == ReferenceEquals(got, input), where);
            Assert.True(Text(row["entries"]) == Text(Shape(got)), where);
        }
    }

    [Fact] public void Legend_swatches_match_node()
    {
        foreach (var row in Rows("swatches"))
        {
            var entry = row![0]!;
            var legendEntry = new LegendEntry(entry.Str("kind")!, entry.Str("label")!, X: D(entry["x"]), Baseline: D(entry["baseline"]), Change: entry.Str("change"));
            Assert.Equal((string?)row[1], ChangeMarks.RenderChangeLegendSwatch(legendEntry));
        }
    }

    [Fact] public void Marker_ids_and_tones_match_node()
    {
        foreach (var row in Rows("markerFor"))
        {
            var review = row.Str("review") is { } name ? Reviews[name] : null;
            Assert.True((string?)row!["marker"] == ChangeMarks.ChangeMarkerFor(row["item"] as JsonObject, row.Str("fallback"), review), Text(row));
        }
        foreach (var row in Rows("markerTone"))
            Assert.Equal((string)row![1]!, ChangeMarks.ChangeMarkerTone((string)row[0]!));
    }
}
