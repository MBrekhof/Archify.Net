using System.Globalization;
using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// PORT-051: the shared drawing modules of v3.5.0 against Node rows (tools/drawing-rows.mjs → fixtures/js/drawing.json).
// `node tools/drawing-rows.mjs --all tests/fixtures/js/drawing-all.json` compares every example and fixture node and text instead; that file stays out of git.
public class SharedDrawingTests
{
    static readonly string AllRows = Fixtures.Fixture("js/drawing-all.json");
    static readonly JsonObject Rows = DiagramLoader.Parse(Fixtures.Lf(File.Exists(AllRows) ? AllRows : Fixtures.Fixture("js/drawing.json")));

    static Pt P(JsonNode? p) => new((double)p![0]!, (double)p[1]!);
    static List<Pt> Pts(JsonNode? points) => [.. points!.AsArray().Select(P)];
    static JsonNode A(Pt? p) => p is { } q ? new JsonArray(q.X, q.Y) : null!;
    static JsonNode Fin(double value) => double.IsFinite(value) ? JsonValue.Create(value) : JsonValue.Create(Js.Num(value));
    static JsonArray Strings(IEnumerable<string>? values) => values is null ? null! : [.. values.Select(v => (JsonNode)v)];
    static Rect R(JsonNode? r) => new((double)r!["x"]!, (double)r["y"]!, (double)r["width"]!, (double)r["height"]!);
    static Box BoxOf(JsonNode? o)
    {
        var box = new Box { Id = (string)o!["id"]!, X = (double)o["x"]!, Y = (double)o["y"]!, Width = (double)o["width"]!, Height = (double)o["height"]!, Source = o.AsObject() };
        (box.Cx, box.Cy) = ((double)o["cx"]!, (double)o["cy"]!);
        return box;
    }
    static void Same(JsonNode? expected, JsonNode? actual, string what)
    {
        var (e, a) = (expected is null ? "null" : Js.Stringify(expected), actual is null ? "null" : Js.Stringify(actual));
        Assert.True(e == a, $"{what}\nnode {e}\nport {a}");
    }
    static void Same(string? expected, string? actual, string what) => Assert.True(expected == actual, $"{what}\nnode {expected}\nport {actual}");
    static JsonArray CommandsJson(IEnumerable<PathCommand> commands) => [.. commands.Select(c =>
    {
        var o = new JsonObject { ["start"] = A(c.Start) };
        if (c.Control is { } control) o["control"] = A(control);
        o["end"] = A(c.End);
        if (c.SourceSegment is { } source) o["sourceSegment"] = source;
        if (c.NextSourceSegment is { } nextSource) o["nextSourceSegment"] = nextSource;
        return (JsonNode)o;
    })];
    // Property order differs between the two sides only for path commands.
    static JsonArray Sorted(JsonNode? commands) => [.. commands!.AsArray().Select(c => (JsonNode)new JsonObject(c!.AsObject().OrderBy(p => p.Key, StringComparer.Ordinal)
        .Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))))];

    [Fact] public void Geometry_matches_node()
    {
        var fx = Rows["geometry"]!;
        foreach (var row in fx["segments"]!.AsArray())
        {
            var v = ((string)row!).Split(' ');
            double D(int i) => double.Parse(v[i], CultureInfo.InvariantCulture);
            var (segment, rect) = (new Segment(new(D(0), D(1)), new(D(2), D(3))), new Rect(D(4), D(5), D(6), D(7)));
            Same((string)row!, string.Join(" ", [.. v[..9], Geometry.SegmentRectClearanceWithin(segment, rect, D(8)) is { } gap ? Js.Num(gap) : "",
                Geometry.SegmentIntersectsRect(segment, rect) ? "true" : "false", Geometry.SegmentIntersectsRect(segment, rect, D(8)) ? "true" : "false"]), "segment");
        }
        foreach (var row in fx["rounded"]!.AsArray())
        {
            var (points, radius) = (Pts(row![0]), (double)row[1]!);
            var (clamp, approach) = row[2] is JsonObject o ? ((double)o["segment"]!, (double)o["approach"]!) : ((double)row[2]!, 0);
            Same((string)row[3]!, Geometry.RoundedPath(points, radius, clamp, approach), row.ToJsonString());
            Same(Sorted(row[4]), Sorted(CommandsJson(Geometry.RoundedPathSegments(points, radius, clamp, approach))), Js.Stringify(row[0]));
        }
        foreach (var row in fx["ties"]!.AsArray())
        {
            var boxes = new JsMap<string, Box>();
            foreach (var box in fx["tieBoxes"]!.AsArray()) boxes.Set((string)box!["id"]!, BoxOf(box));
            static double Rank(JsonObject relation) => relation["rank"] is { } rank ? (double)rank : 0;
            var ports = Geometry.AutomaticPortSpread(row![0], boxes, compareTies: (bool)row[1]! ? (a, b) => Rank(a) - Rank(b) : null);
            Same(row[2], new JsonArray([.. row[0]!.AsArray().Select(relation => ports.Get(relation!.AsObject()) is { } p ? (JsonNode)new JsonArray(A(p.From), A(p.To)) : null)]), row.ToJsonString());
        }
        foreach (var row in fx["reversed"]!.AsArray())
        {
            var got = Geometry.ReversedEntryOverlaps(Pts(row![0]), Pts(row[1]));
            var expected = row[2]!.AsArray();
            Assert.Equal(expected.Count, got.Count);
            for (var i = 0; i < got.Count; i++)
            {
                Assert.True((double)expected[i]!["length"]! == got[i].Length, row.ToJsonString());
                Same(expected[i]!["start"], A(got[i].Start), row.ToJsonString());
                Same(expected[i]!["end"], A(got[i].End), row.ToJsonString());
            }
            Geometry.Overlap? At(int i) => i < got.Count ? got[i] : null;
            Assert.Equal((bool)row[3]!, Geometry.SameReversedEntrySpan(At(0), At(0)));
            Assert.Equal((bool)row[4]!, Geometry.SameReversedEntrySpan(At(0), At(1)));
        }
        foreach (var row in fx["labelClearance"]!.AsArray())
        {
            var relations = new JsonArray(new JsonObject { ["from"] = "a", ["to"] = "b", ["label"] = "reads", ["pts"] = new JsonArray(new JsonArray(0.0, 0.0), new JsonArray(200.0, 0.0)) },
                new JsonObject { ["id"] = "other", ["from"] = "c", ["to"] = "d", ["pts"] = new JsonArray(new JsonArray(0.0, 50.0), new JsonArray(200.0, 50.0)) });
            var label = new LabelRect { Relation = relations[0]!.AsObject(), RelationIndex = 0, Label = "reads", X = 80, Y = 36, Width = 40, Height = 12, Lx = 100, Ly = 46 };
            var ids = new JsSet<string>();
            foreach (var id in "abcd") ids.Add($"{id}");
            var sink = new DiagnosticSink();
            var problems = Geometry.CleanLabelRouteClearanceProblems(sink, (JsonNode)relations, [label], ids, relation => Pts(relation["pts"]), "dataflow", "flows", (string?)row![0], true,
                showcaseOnly: (bool)row[1]!);
            Same(row[2], new JsonObject { ["problems"] = Strings(problems), ["diagnostics"] = new JsonArray([.. sink.Recorded.Select(d => (JsonNode)d.ToJson())]) }, row.ToJsonString());
        }
        foreach (var row in fx["controls"]!.AsArray())
            Same(row![2], Strings(Geometry.LabelPlacementControls(row[0]!.AsObject(), [.. Enumerable.Repeat(new Pt(0, 0), (int)(double)row[1]!)])), row.ToJsonString());
        foreach (var row in fx["visualKind"]!.AsArray())
            Same((string?)row![1], Geometry.NodeVisualKind(row[0]!.AsObject()), row.ToJsonString());
        Assert.True((double)fx["clearancePx"]! == Geometry.NumericClearancePx);
    }

    [Fact] public void Facing_ports_align_within_maxDelta_as_node_does()
    {
        var (left, right, below) = (Bx("l", 0, 0), Bx("r", 200, 18), Bx("b", 20, 200));
        static Box Bx(string id, double x, double y) => new() { Id = id, X = x, Y = y, Width = 100, Height = 60, Cx = x + 50, Cy = y + 30, Source = [] };
        foreach (var row in Rows["geometry"]!["facing"]!.AsArray())
        {
            var (maxDelta, delta, horizontal) = ((double?)row![0] ?? 16, (double)row[1]!, (string)row[2]! == "h");
            var got = horizontal
                ? Geometry.AlignAutomaticFacingPorts(new JsonObject { ["from"] = "l", ["to"] = "r" }, left, right, new(100, 30), new(200, 30 + delta), "right", "left", null, maxDelta: maxDelta)
                : Geometry.AlignAutomaticFacingPorts(new JsonObject { ["from"] = "l", ["to"] = "b" }, left, below, new(50, 60), new(50 + delta, 200), "bottom", "top",
                    new SpreadPorts { To = new Pt(1, 1) }, maxDelta: maxDelta);
            Same(row[3], new JsonObject { ["start"] = A(got.Start), ["end"] = A(got.End) }, row.ToJsonString());
        }
    }

    static JsonNode? MarkerJson(ArrowheadMarker? marker) => marker is null ? null : new JsonObject
    {
        ["points"] = new JsonArray([.. marker.Points.Select(p => A(p))]),
        ["bounds"] = new JsonObject { ["x"] = marker.Bounds.X, ["y"] = marker.Bounds.Y, ["width"] = marker.Bounds.Width, ["height"] = marker.Bounds.Height },
    };

    [Fact] public void Connector_style_matches_node()
    {
        var fx = Rows["connector"]!;
        Assert.Equal((string)fx["polygon"]!, Arrowhead.ChevronPolygon);
        foreach (var row in fx["chevron"]!.AsArray())
        {
            Same(row![3], MarkerJson(Arrowhead.ChevronArrowhead(P(row[0]), P(row[1]), (double)row[2]!)), row.ToJsonString());
            Same(row[4], MarkerJson(Arrowhead.ArrowheadTriangle(P(row[0]), P(row[1]), (double)row[2]!, Arrowhead.StandardArrowhead)), row.ToJsonString());
        }
        foreach (var row in fx["corners"]!.AsArray())
        {
            var points = Pts(row![0]);
            Same((string)row[1]!, ConnectorStyle.ConnectorPath(points), "path");
            Same(Sorted(row[2]), Sorted(CommandsJson(ConnectorStyle.ConnectorPathSegments(points))), "segments");
            Same(row[3], new JsonArray([.. ConnectorStyle.ConnectorCornerRadius(points).Select(v => (JsonNode)v)]), "corners");
            Same(row[4], new JsonArray([.. ConnectorStyle.ConnectorCornerRadius(points, 8, 0.5, 0).Select(v => (JsonNode)v)]), "corners 8");
        }
        Same(fx["markers"], Strings([ConnectorStyle.ChevronMarkerShape("default"), ConnectorStyle.PortMarkerId("x"), ConnectorStyle.PortMarkerDefinitions(),
            ConnectorStyle.PortMarkerDefinitions(["change-added"])]), "markers");
        foreach (var row in fx["tones"]!.AsArray()) Same((string)row![1]!, ConnectorStyle.MarkerTone((string?)row[0]), row.ToJsonString());
        List<ConnectorRoute> Routes(JsonNode? scene) => [.. scene!.AsArray().Select(r => new ConnectorRoute(Pts(r!["points"]), (string)r["tone"]!, (string)r["key"]!,
            (double?)r["radius"] ?? ConnectorStyle.CornerRadius, (double?)r["clamp"] ?? ConnectorStyle.CornerClamp, r["clamp"] is null ? ConnectorStyle.CornerApproach : 0))];
        foreach (var row in fx["scenes"]!.AsArray())
        {
            var routes = Routes(row![0]);
            var dots = ConnectorStyle.PortDotRoutes([null, .. routes.Select(r => r.Points)]);
            Same(row[1], new JsonArray([.. dots.Order().Select(i => (JsonNode)i)]), "dots");
            Same((string)row[2]!, ConnectorStyle.RenderConnectorJunctions(ConnectorStyle.ConnectorJunctions(routes)), Js.Stringify(row[0]));
            Same((string)row[3]!, string.Join("|", routes.Select((_, index) => ConnectorStyle.PortMarkerAttr(dots, index, "arrowhead-emphasis"))), "port markers");
        }
        Same((string)fx["painted"]!, ConnectorStyle.RenderConnectorJunctions([.. ConnectorStyle.ConnectorJunctions(Routes(fx["scenes"]![0]![0]))
            .Select(j => j with { ClassName = "x y", Attrs = "data-a=\"1\"" })], "  "), "painted");
        foreach (var row in fx["pills"]!.AsArray())
        {
            var (rx, className) = ConnectorStyle.EdgeLabelPillAttrs((double)row![0]!, (string?)row[1]);
            Same(row[2], new JsonObject { ["rx"] = rx, ["className"] = className }, "pill");
        }
    }

    [Fact] public void Svg_helpers_match_node()
    {
        var fx = Rows["svg"]!;
        foreach (var row in fx["definitions"]!.AsArray())
            Same((string)row![2]!, Utils.RenderDefinitions("<x/>", (bool)row[0]!, row[1] is { } size ? ((double)size[0]!, (double)size[1]!) : null), row[0]!.ToJsonString());
        var index = 0;
        foreach (var row in fx["sigils"]!.AsArray())
        {
            var icon = (string)row![0]!;
            Same((string)row[1]!, Utils.RenderSemanticSigil("backend", 1.5, 2, icon: icon, badgeSize: 18 + index % 3 * 3, tone: index % 2 == 1 ? "database" : null), icon);
            Same((string)row[2]!, Utils.RenderSemanticSigil("backend", 0, 0, icon: icon), icon);
            index++;
        }
        foreach (var row in fx["cards"]!.AsArray())
            Same((string)row![1]!, Utils.RenderCards(new JsonArray(new JsonObject { ["dot"] = (string)row[0]!, ["title"] = "T", ["items"] = new JsonArray("i") })), (string)row[0]!);
        JsonObject Node(string? change) { var o = new JsonObject { ["id"] = "a" }; if (change is not null) o["change"] = change; return o; }
        JsonNode[] edges = [new JsonObject { ["from"] = "a", ["to"] = "b", ["emphasis"] = true }];
        ChangeReview[] reviews = [ChangeMarks.ChangeReviewFor([Node(null)], []), ChangeMarks.ChangeReviewFor([Node("added")], []), ChangeMarks.ChangeReviewFor([Node(null)], edges),
            ChangeMarks.ChangeReviewFor([Node("removed")], edges)];
        foreach (var row in fx["changeMarkers"]!.AsArray())
            Same((string)row![2]!, ChangeMarks.ChangeMarkerDefinitions(reviews[(int)(double)row[0]!], (bool)row[1]!), row[0]!.ToJsonString());
        Assert.Equal(((double)fx["badgeClearance"]!["x"]!, (double)fx["badgeClearance"]!["y"]!), (ChangeMarks.NodeBadgeClearance.X, ChangeMarks.NodeBadgeClearance.Y));
        foreach (var row in fx["clip"]!.AsArray())
            Same((string)row![3]!, SvgAttrs.ReadLabelClipAttr((double)row[0]!["width"]!, (double)row[0]!["height"]!, (double)row[1]!["width"]!, (double)row[1]!["height"]!,
                row[2] is { } o ? new Pt((double)o["x"]!, (double)o["y"]!) : null), row.ToJsonString());
        foreach (var row in fx["pill"]!.AsArray())
            Same((string)row![2]!, SvgAttrs.ReadLabelPillAttr(R(row[0]), (double)row[1]!["width"]!, (double)row[1]!["height"]!), "pill");
        foreach (var row in fx["numeric"]!.AsArray())
            Assert.True((bool)row![2]! == SvgTags.IsNumericSvgAttribute((string)row[0]!, (string)row[1]!), row.ToJsonString());
        foreach (var row in fx["nonFinite"]!.AsArray())
            Assert.True((bool)row![1]! == SvgTags.HasNonFiniteSvgNumber((string)row[0]!), row.ToJsonString());
        string[] styles = [NodeCardStyle.Style(), NodeCardStyle.AdaptiveGridStyle(), NodeCardStyle.WorkflowCraftStyle(), NodeCardStyle.GRID_CRAFT_ATTR, NodeCardStyle.WORKFLOW_CRAFT_ATTR];
        for (var i = 0; i < styles.Length; i++) Same((string)fx["styles"]![i]!, styles[i], $"style {i}");
    }

    [Fact] public void Unicode_properties_match_V8()
    {
        static string Ranges(Func<int, bool> has)
        {
            var ranges = new List<string>();
            var start = -1;
            for (var cp = 0; cp <= 0x110000; cp++)
            {
                var ok = cp <= 0x10FFFF && has(cp);
                if (ok && start < 0) start = cp;
                if (!ok && start >= 0) { ranges.Add($"{start}-{cp - 1}"); start = -1; }
            }
            return string.Join(" ", ranges);
        }
        var fx = Rows["unicode"]!;
        Same((string)fx["decimal"]!, Ranges(Js.IsDecimalDigit), "Nd");
        Same((string)fx["punctuation"]!, Ranges(Js.IsPunctuation), "P");
        Same((string)fx["unspaced"]!, Ranges(Js.IsUnspacedScript), "unspaced");
        Same((string)fx["kanaHangul"]!, Ranges(Js.IsKanaOrHangul), "kana and Hangul");
    }

    static JsonNode? RowJson(CardRow? row) => row is null ? null : new JsonArray(row.X, row.Y, row.Text, row.Font, Fin(row.Limit), row.Advance, row.PreferredWidth, row.Length,
        Strings(row.Parts), row.Leading);

    static CardLayout Layout(JsonObject node, JsonObject o, CardFonts fonts) => TextFit.NodeLabelLayout(node, (double)node["width"]!, (double)node["height"]!, fonts,
        alignRows: (bool?)o["alignRows"] ?? false, wrapTitle: (bool?)o["wrapTitle"] ?? false, icon: (string?)o["icon"], maxTileScale: (double?)o["maxTileScale"],
        drilldowns: o["drilldowns"]?.DeepClone().AsArray(), spaciousTile: o["spaciousTile"]?.GetValueKind() == System.Text.Json.JsonValueKind.True,
        spaciousTileSize: o["spaciousTile"]?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (double)o["spaciousTile"]! : null);

    [Fact] public void Card_text_matches_node()
    {
        var fx = Rows["text"]!;
        foreach (var row in fx["widths"]!.AsArray())
        {
            var text = (string)row![0]!;
            Same(row[1], TextFit.CardTextWidth(text, 11), text);
            Same(row[2], RowJson(TextFit.FitCardText(text, 60, 12, 8)), text);
            Same(row[3], RowJson(TextFit.FitCardText(text, double.PositiveInfinity, 12, 8)), text);
        }
        foreach (var row in fx["lineLayouts"]!.AsArray())
        {
            var l = TextFit.CardLineLayout((double)row![0]!, (bool)row[1]!, (bool)row[2]!);
            Same(row, new JsonArray((double)row[0]!, (bool)row[1]!, (bool)row[2]!, l.Compact, l.Lines, l.Scale, new JsonArray([.. l.Baselines.Select(b => (JsonNode)b)]), l.Fits), "lines");
        }
        foreach (var row in fx["twoLines"]!.AsArray())
            Same(row![2], RowJson(TextFit.TwoLineText(TextFit.FitCardText((string)row[0]!, (double)row[1]!, 11.5, 8) with { X = 5, Y = 6 }, 11.5, 10.5, 11.5)), row.ToJsonString());
    }

    [Fact] public void Node_cards_match_node()
    {
        var fx = Rows["text"]!;
        var fonts = fx["fonts"]!.AsArray().Select(f => new CardFonts((double)f!["labelPreferred"]!, (double)f["labelMinimum"]!, (double)f["sublabelPreferred"]!, (double)f["sublabelMinimum"]!,
            (double)f["tagPreferred"]!, (double)f["tagMinimum"]!, (double)f["step"]!)).ToList();
        foreach (var row in fx["cards"]!.AsArray())
        {
            var node = row![0]!.AsObject();
            var options = fx["options"]![(int)(double)row[2]!]!.AsObject();
            var what = $"{node.ToJsonString()} {options.ToJsonString()}";
            var l = Layout(node, options, fonts[(int)(double)row[1]!]);
            Same(row[3], new JsonArray(new JsonArray(RowJson(l.Rows.Title), RowJson(l.Rows.Sublabel), RowJson(l.Rows.Tag), RowJson(l.Rows.Step)),
                new JsonArray(l.Sigil.Icon, l.Sigil.BadgeSize, l.Sigil.X, l.Sigil.Y, l.Sigil.TitleAnchor), l.Lines, l.Fits, l.Drilldowns.DeepClone(), l.DrilldownOffset, l.TopInset, l.SecondaryInset), what);

            var diagram = new JsonObject { ["meta"] = new JsonObject(), ["nodes"] = new JsonArray(node.DeepClone()) };
            var ctx = new RenderContext(DiagramType.Workflow, diagram, new RenderOptions());
            ctx.Brands.PrepareDiagramBrandMarks(DiagramType.Workflow, diagram, ctx.Diagnostics);
            var prepared = diagram["nodes"]![0]!.AsObject();
            var draw = row[5]!.AsObject();
            var review = ChangeMarks.ChangeReviewFor((bool)row[4]! ? [prepared, new JsonObject { ["id"] = "other", ["change"] = "added" }] : [prepared], []);
            Same((string)row[7]!, NodeCard.Render(ctx, prepared, R(node), l, review, "Lane A", (double)row[6]!, ctx.Brands.BrandMarkFor(prepared), (double?)draw["changeFontSize"],
                (double?)draw["rx"] ?? NodeCard.Radius, (string?)draw["extra"] ?? "", (string?)draw["stepDetail"], (string?)draw["fill"], (string?)draw["accent"]), what);
        }
    }

    [Fact] public void Wrapped_lines_match_node()
    {
        var fx = Rows["wrapped"]!;
        // Off Windows a dictionary script splits per grapheme (stated deviation): those rows prove nothing there.
        var dictionaryTexts = fx["words"]!.AsArray().Select(row => (string)row![0]!).ToHashSet(StringComparer.Ordinal);
        bool Portable(string text) => OperatingSystem.IsWindows() || !dictionaryTexts.Contains(text);
        var differing = new List<string>();
        foreach (var row in fx["words"]!.AsArray())
        {
            var text = (string)row![0]!;
            if (OperatingSystem.IsWindows() && Js.Stringify(row[1]) != Js.Stringify(Strings(Js.WordBreaks(text)))) differing.Add($"{text}\n  node {Js.Stringify(row[1])}\n  port {Js.Stringify(Strings(Js.WordBreaks(text)))}");
        }
        Assert.True(differing.Count == 0, $"{differing.Count} word segmentations differ\n{string.Join("\n", differing.Take(40))}");
        foreach (var row in fx["lines"]!.AsArray())
        {
            var text = (string)row![0]!;
            if (!Portable(text)) continue;
            var got = new JsonArray();
            foreach (var width in new double[] { 55, 95, 160 }) { got.Add(Strings(WrappedLines.BalancedLines(text, width, 11))); got.Add(Strings(WrappedLines.BalancedLines(text, width, 11, true))); }
            Same(row[1], got, text);
            Same(row[2], Strings(WrappedLines.StationLines(text)), text);
            Same(row[3], Strings(WrappedLines.StationLines(text, 12)), text);
            Same(row[4], Strings(WrappedLines.IdentifierLines(text, 10)), text);
            Same(row[5], Strings(WrappedLines.IdentifierLines(text, 16, 2)), text);
        }
        foreach (var row in fx["captions"]!.AsArray())
        {
            var (edge, o) = (row![0]!.AsObject(), row[1]!);
            if (!Portable((string)edge["label"]!)) continue;
            var c = WrappedLines.EdgeCaptionBox(edge, new(100.5, 60), (bool?)o["wrap"] ?? true, (bool?)o["spacious"] ?? false, (double?)o["wrapUnits"] ?? 48, (double?)o["preferredUnits"] ?? 20);
            Same(row[2], new JsonArray(c.Rect.X, c.Rect.Y, c.Rect.Width, c.Rect.Height, c.Lx, c.Ly, Strings(c.Parts), c.Leading), row[0]!.ToJsonString());
            Same((string)row[3]!, WrappedLines.EdgeCaptionText(edge, c, c.Leading ?? 11), row[0]!.ToJsonString());
        }
        foreach (var row in fx["spans"]!.AsArray())
            Same((string)row![2]!, WrappedLines.LineSpans([.. row[0]!.AsArray().Select(l => (string)l!)], 10.5, 11, (string)row[1]!), row.ToJsonString());
    }

    [Fact] public void Word_breaks_without_the_dictionary_split_per_grapheme() =>
        Assert.Equal(["注", "文", " ", "API", " ", "ส", "วั", "ส"], Js.WordBreaksWithoutDictionary("注文 API สวัส"));

    [Fact] public void Visual_legend_matches_node()
    {
        var fx = Rows["legend"]!;
        List<LegendEntry> catalog = [.. fx["catalog"]!.AsArray().Select(e => new LegendEntry((string)e!["kind"]!, (string)e["label"]!, Interactive: (bool?)e["interactive"]))];
        List<LegendEntry> Resolve(JsonObject? config, int items) => Legend.ResolveVisualLegend(config, catalog, fx["itemSets"]![items]!.AsArray().Select(i => i!.AsObject()), Geometry.NodeVisualKind);
        foreach (var row in fx["resolved"]!.AsArray())
        {
            var got = Resolve(fx["configs"]![(int)(double)row![1]!] as JsonObject, (int)(double)row[0]!);
            Same(row[2], new JsonArray([.. got.Select(e => (JsonNode)new JsonArray(e.Kind, e.Label, e.Present, e.Interactive, e.StaticCount))]), row.ToJsonString());
        }
        foreach (var row in fx["rendered"]!.AsArray())
        {
            var (l, locale) = (fx["layouts"]![(int)(double)row![1]!]!, (string?)row[2]);
            var layout = new LegendLayout((double)l["x"]!, (double)l["baselineY"]!, (double)l["width"]!, (double?)l["fontSize"] ?? Legend.DefaultFontSize, (double?)l["itemGap"] ?? Legend.DefaultItemGap,
                Obstacles: l["obstacles"]?.AsArray().Select(o => new LegendObstacle((string)o!["kind"]!, null, R(o))).ToList())
            { InlineTitle = l["inlineTitle"] is null ? null : new LocaleCatalog().Translate(locale, "legend.title") };
            var ctx = new RenderContext(DiagramType.Workflow, new JsonObject { ["meta"] = new JsonObject() }, new RenderOptions());
            JsonNode? got;
            try { got = Legend.RenderLegend(ctx, Resolve(new JsonObject { ["mode"] = "all" }, (int)(double)row[0]!), layout, entry => $"<s x=\"{Js.Num(entry.X)}\"/>", locale); }
            catch (ArchifyDiagnosticException e) { got = new JsonObject { ["message"] = e.Message, ["diagnostics"] = new JsonArray([.. e.Diagnostics.Select(d => (JsonNode)d.ToJson())]) }; }
            Same(row[3], got, $"items {row[0]} layout {l.ToJsonString()} {locale}");
        }
        foreach (var row in fx["titleRects"]!.AsArray())
        {
            var r = Legend.LegendTitleRoutingRect(20, 300.5, new LocaleCatalog().Translate((string?)row![0], "legend.title"));
            Same(row[1], new JsonArray(r.X, r.Y, r.Width, r.Height), "title rect");
        }
    }

    [Fact] public void Element_details_match_node()
    {
        var fx = Rows["details"]!;
        foreach (var row in fx["rows"]!.AsArray())
            Same((string)row![2]!, ElementDetails.WithElementDetails((string)fx["drawing"]!, DiagramTypes.Parse((string)row[0]!), row[1]!.AsObject()), (string)row[0]!);
    }
}
