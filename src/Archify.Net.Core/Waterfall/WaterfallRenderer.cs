using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// render-waterfall.mjs. The module-level flow (line 29 to the final writeDiagram call) becomes one Scene built per render;
// `--layout-json` becomes the LayoutReport on the result and writeDiagram's HTML is returned by the facade.
public sealed class WaterfallRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var scene = new Scene(ctx);
        var svg = scene.RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(scene.BuildLayoutReport()));
    }

    // layoutJsonMode (render-waterfall.mjs:776-779): the report from the compiled scene, without renderSvg.
    internal static JsonObject LayoutJson(RenderContext ctx) => new Scene(ctx).BuildLayoutReport();

    static class Layout
    {
        public const double Margin = 28;
        public const double Top = 52;
        public const double AxisH = 36;
        public const double RowH = 25;
        public const double BarH = 14;
        public const double Indent = 18;
        public const double NameFont = 12.5;
        public const double DurationFont = 11;
        public const double LegendFont = 11;
        public const double ColumnGap = 28;
        public const double MinTickPx = 80;
    }

    const double ADVANCE = NodeTextFit.WidthFactor;
    const double NAME_DOT = 14;
    const double LABEL_GAP = 7;
    const double READER_MIN_TEXT = 7.5;
    static readonly double[] NICE = [1, 2, 2.5, 5];
    static readonly string[] SERVICE_TONES = ["frontend", "backend", "database", "cloud", "messagebus"];
    static readonly string[] SOLID_TONES = ["frontend", "backend", "database", "cloud", "messagebus", "security", "external"];
    static readonly string[] LEGEND_STATUSES = ["error", "cancelled", "incomplete"];

    // STATUS_TONE[status] (:156): undefined for ok/incomplete.
    static string? StatusTone(string status) => status switch { "error" => "security", "cancelled" => "external", _ => null };

    // number() (:131-138). Shared with the fixture test; the two toLocaleString shapes are Js.ToLocaleStringEnUs's.
    internal static string Number(double value)
    {
        if (value != 0 && Math.Abs(value) < 0.01)
        {
            return Math.Abs(value) < 1e-6 ? Js.Num(Js.ToNumber(Js.ToPrecision(value, 3)))
                : Js.ToLocaleStringEnUs(value, maximumSignificantDigits: 3);
        }
        var rounded = Math.Abs(value) > double.MaxValue / 100 ? value : Js.Round(value * 100) / 100;
        return Js.ToLocaleStringEnUs(rounded, maximumFractionDigits: 2);
    }

    // timeNumber() (v3.2.0 :198-204); upstream closes over timeResolution, the port passes it in. `Number(ordinary.replaceAll(',', ''))`
    // is Js.ToNumber; `rounded.toString()` / `value.toString()` are Js.Num.
    internal static string TimeNumber(double value, double timeResolution)
    {
        var ordinary = Number(value);
        if (Math.Abs(value) < 1e21 && Math.Abs(Js.ToNumber(ordinary.Replace(",", "")) - value) <= timeResolution / 100) return ordinary;
        var digits = value == 0 ? 1 : Math.Min(17, Math.Max(1, Math.Floor(JsMath.Log10(Math.Abs(value))) - Math.Floor(JsMath.Log10(timeResolution)) + 2));
        var rounded = Js.ToNumber(Js.ToPrecision(value, (int)digits));
        return double.IsFinite(rounded) ? Js.Num(rounded) : Js.Num(value);
    }

    // `{ ...span, index, status, open, end, duration }` (:118) plus depth (:126) and the placed fields of :198-207.
    sealed class Row
    {
        public required JsonObject Source;   // the authored span: change and emphasis
        public required string Id, Name, Status;
        public string? Parent, Service, Detail;
        public int Index, Depth;
        public bool Open, ParentBar;
        public double Start, End, Duration, Y, X0, X1, Width, LabelWidth;
        public string Label = "", Placement = "", Tone = "";
    }

    sealed record Tick(double T, double X);

    // measureCanvas's result (:278-287).
    sealed record Canvas(double AxisWidth, double Width, double Height, bool CanvasFinite, bool LegendFits);

    // measureHeader's result (:520-535).
    sealed record Header(string Evidence, double EvidenceW, string Tone, string WallText, string Range, double WallX, double MinimumHeaderRight, double HeaderRight);

    // `{ text, x, left, right }` (v3.2.0 :240-245) plus the `visible` flag set at :262-267.
    sealed class AxisLabel
    {
        public required string Text;
        public double X, Left, Right;
        public bool Visible;
    }

    sealed class Scene : IRepairCompiled
    {
        readonly RenderContext ctx;
        readonly bool discoverFixes;
        readonly JsonObject wf;
        readonly JsonObject meta;
        readonly string? locale;
        readonly string unit, unitLabel;
        // `process.env.ARCHIFY_QUALITY_PROFILE || wf.meta?.quality_profile` (:774): RenderOptions.Quality replaces the environment variable.
        readonly string? qualityProfile;
        readonly double axisWidth;
        readonly List<string> problems = [];
        readonly List<Diagnostic> details = [];
        readonly double t0, t1, wall;
        readonly List<Row> rows = [];
        readonly List<string> services;
        readonly JsMap<string, string?> serviceOf = new();
        readonly double labelW, axisX0, axisX1, scale, rowsTop;
        readonly List<Tick> ticks = [];
        readonly double timeResolution;
        readonly List<AxisLabel> axisLabels;
        readonly List<JsonObject> raw;
        // guideEdges (:219-230), keyed by child id; a guide carries a change only when its row or its parent is marked.
        readonly Dictionary<string, JsonObject> guideEdgeByChild = new(StringComparer.Ordinal);   // lookup only
        readonly ChangeReview changeReview;
        readonly double diffGutter;
        readonly List<LegendEntry> legendEntries;
        // The service entries' `owners` (:257), keyed by entry kind: LegendEntry carries no owners.
        readonly Dictionary<string, List<string>> ownersByKind = new(StringComparer.Ordinal);   // lookup only
        readonly double contentBottom, minimumCanvasOverhead, width, height;
        readonly Header header;
        readonly string operationCaption;
        readonly double operationCaptionOffset = 10;

        static string N(double v) => Js.Num(v);

        // compileWaterfall's return `hasVisibleLegend` (:761).
        public bool HasVisibleLegend => legendEntries.Count > 0 && meta.Obj("legend").Str("mode") != "hidden";

        // `referenceProbe(wf, 'spans', compileWaterfall, { template, sourceEvidence, qualityProfile, discoverFixes, ... })`.
        ReferenceProbe Probe(bool? hasVisibleLegend = null) => ReferenceRepair.ReferenceProbe(wf, "spans",
            candidate => new Scene(candidate, discoverFixes: false),
            new ProbeOptions(ctx, qualityProfile) { DiscoverFixes = discoverFixes, HasVisibleLegend = hasVisibleLegend });

        // `!wf.layout ? add /layout { width } : add-or-replace /layout/width` (:396-397, :669-670).
        RepairChange LayoutWidthChange(double width) => wf["layout"] is not JsonObject layout
            ? RepairChange.Add("/layout", new JsonObject { ["width"] = width })
            : new RepairChange(layout.ContainsKey("width") ? "replace" : "add", "/layout/width", width);

        public Scene(RenderContext ctx, bool discoverFixes = true)
        {
            this.ctx = ctx;
            this.discoverFixes = discoverFixes;
            wf = ctx.Diagram;
            meta = ctx.Meta!;
            locale = meta.Str("locale");
            unit = meta.Str("unit") is { Length: > 0 } u ? u : "ms";
            // The schema spells microseconds `us` for ASCII input; the canvas uses µs.
            unitLabel = unit == "us" ? "µs" : unit;
            qualityProfile = ctx.Options.Quality?.Name() ?? meta.Str("quality_profile");

            raw = Geometry.AsArray(wf["spans"]).Select(node => (JsonObject)node!).ToList();
            ValidateTiming(raw);

            // ---- Timing model (:164-186) ----
            // ponytail: Math.min/max seeds; the schema's minItems makes the empty-list ±Infinity case unreachable.
            t0 = double.PositiveInfinity;
            foreach (var span in raw) t0 = Math.Min(t0, span.Num("start")!.Value);
            t1 = double.NegativeInfinity;
            foreach (var span in raw) t1 = Math.Max(t1, RecordedEnd(span) ?? span.Num("start")!.Value);
            wall = t1 - t0;

            var spans = raw.Select((span, index) =>
            {
                var start = span.Num("start")!.Value;
                var end = RecordedEnd(span);
                var open = end is null;
                // An incomplete span with no end is drawn to the last recorded instant of the trace and labelled as a lower
                // bound, never as a measured duration.
                return new Row
                {
                    Source = span, Id = span.Str("id")!, Name = span.Str("name")!, Parent = span.Str("parent"), Service = span.Str("service"), Detail = span.Str("detail"),
                    Status = span.Str("status") is { Length: > 0 } status ? status : "ok", Index = index, Open = open, Start = start,
                    End = open ? t1 : end!.Value, Duration = (open ? t1 : end!.Value) - start,
                };
            }).ToList();
            var children = new JsMap<string, List<Row>>();
            foreach (var span in spans) children.Set(span.Id, []);
            foreach (var span in spans) if (span.Parent is not null) children.Get(span.Parent)!.Add(span);
            void Visit(List<Row> list, int depth)
            {
                var sorted = list.ToList();
                Js.Sort(sorted, ByStart);
                foreach (var span in sorted)
                {
                    span.Depth = depth;   // `{ ...span, depth }`: each span is visited once, so the copy is the span itself
                    rows.Add(span);
                    Visit(children.Get(span.Id)!, depth + 1);
                }
            }
            Visit(spans.Where(span => span.Parent is null).ToList(), 0);

            // ---- Tones (:203-214) ----
            var serviceSet = new JsSet<string>();
            foreach (var row in rows) if (row.Service is { Length: > 0 } service) serviceSet.Add(service);
            services = [.. serviceSet];
            foreach (var row in rows) serviceOf.Set(row.Id, row.Service ?? (row.Parent is not null ? serviceOf.Get(row.Parent) : null));

            // ---- Geometry (:216-244) ----
            // Name column: optional change gutter, tree indent, then a service dot, then the name.
            var byRowId = new Dictionary<string, Row>(StringComparer.Ordinal);   // lookup only
            foreach (var row in rows) byRowId[row.Id] = row;
            var guideEdges = rows.Where(row => row.Parent is not null).Select(row =>
            {
                var parent = byRowId.GetValueOrDefault(row.Parent!);
                var change = row.Source.Str("change") == "removed" || parent?.Source.Str("change") == "removed" ? "removed"
                    : row.Source.Str("change") == "added" ? "added" : null;
                var edge = new JsonObject { ["from"] = row.Parent, ["to"] = row.Id };
                if (change is not null) edge["change"] = change;
                return edge;
            }).ToList();
            foreach (var edge in guideEdges) guideEdgeByChild[edge.Str("to")!] = edge;
            changeReview = ChangeMarks.ChangeReviewFor(rows.Select(row => (JsonNode?)row.Source), guideEdges);
            diffGutter = changeReview.Active ? 20 : 0;
            labelW = Math.Ceiling(Js.MaxOf(rows.Select(NameWidth).Prepend(140)));
            foreach (var row in rows)
            {
                var duration = FormatDuration(row.Duration);
                row.Label = row.Open
                    ? ctx.Locale.Translate(locale, "waterfall.incomplete", new Dictionary<string, string> { ["duration"] = duration })   // lookup only
                    : duration;
                row.LabelWidth = Utils.TextUnits(row.Label) * Layout.DurationFont * ADVANCE + 4;
            }
            axisX0 = Layout.Margin + labelW + Layout.ColumnGap;

            // ---- Legend (:246-262) ----
            var presentStatuses = new JsSet<string>();
            foreach (var row in rows) presentStatuses.Add(row.Status);
            // Past five services the palette repeats. Services that share a colour share one entry.
            var byTone = new JsMap<string, List<string>>();
            foreach (var service in services)
            {
                var tone = ServiceTone(service);
                byTone.Set(tone, [.. byTone.Get(tone) ?? [], service]);
            }
            var serviceLegendEntries = byTone.Values
                .Select(owners => new LegendEntry($"service:{owners[0]}", string.Join(" · ", owners), Interactive: false)).ToList();
            foreach (var owners in byTone.Values) ownersByKind[$"service:{owners[0]}"] = owners;
            var legendConfig = meta.Obj("legend");
            legendEntries =
            [
                .. legendConfig.Str("mode") != "hidden" && services.Count > 1 ? serviceLegendEntries : [],
                .. Legend.ResolveLegend(legendConfig,
                    LEGEND_STATUSES.Select(kind => new LegendEntry(kind, ctx.Locale.Translate(locale, $"legend.waterfall.{kind}"), Interactive: false)).ToList(),
                    presentStatuses),
                .. ChangeMarks.ChangeLegendEntries(changeReview, legendConfig, ctx.Locale, locale),
            ];

            rowsTop = Layout.Top + Layout.AxisH;
            contentBottom = rowsTop + rows.Count * Layout.RowH + 8;
            minimumCanvasOverhead = axisX0 + 24 + Layout.Margin;

            var placement = ChooseWaterfallPlacement();
            axisWidth = placement.AxisWidth;
            (width, height) = (placement.Width, placement.Height);
            axisX1 = axisX0 + axisWidth;
            scale = ScaleFor(axisWidth);
            if (!double.IsFinite(scale))
            {
                Fail("waterfall/invalid-timing", "The recorded range cannot form a finite axis scale.",
                    new JsonObject { ["path"] = "/spans" }, new JsonObject { ["start"] = t0, ["end"] = t1, ["wall"] = wall },
                    ["Rescale the recorded timing and unit to a representable range."]);
                throw ctx.Diagnostics.ThrowDiagnosticProblems("Waterfall validation failed", problems, details: details);
            }

            var tickStep = TickStep();
            var firstTick = Math.Ceiling(t0 / tickStep) * tickStep;
            var tickCount = Math.Max(0, Math.Floor((t1 - firstTick) / tickStep + 1e-9) + 1);
            for (double index = 0; index < tickCount; index += 1)
            {
                var t = firstTick + index * tickStep;
                // Large timestamps can round adjacent ticks to the same double. Index-based iteration remains bounded even
                // when adding tickStep cannot advance t.
                if (ticks.Count == 0 || ticks[^1].T != t) ticks.Add(new Tick(t, XOf(t)));
            }

            // Absolute times need enough precision for the axis and the shortest recorded span, rather than the duration
            // formatter's fixed significant-digit floor (:353). With no positive duration this is tickStep.
            timeResolution = Js.MinOf(spans.Where(row => row.Duration > 0).Select(row => row.Duration), tickStep);

            header = MeasureHeader();
            if (qualityProfile == "showcase" && Math.Ceiling(header.MinimumHeaderRight) > width) throw HeaderOverflow();

            var parentIds = new JsSet<string>();
            foreach (var row in rows) if (row.Parent is not null) parentIds.Add(row.Parent);
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                row.Y = rowsTop + index * Layout.RowH;
                row.X0 = XOf(row.Start);
                row.X1 = XOf(row.End);
                row.Width = Math.Max(2, row.X1 - row.X0);
                // Every duration reads at the same place, just after its bar.
                row.Placement = "after";
                row.Tone = ToneOf(row);
                row.ParentBar = parentIds.Has(row.Id);
            }

            // ---- Axis labels (:421-448) ----
            axisLabels = ticks.Select(tick =>
            {
                var text = $"{TimeNumber(tick.T, timeResolution)} {unitLabel}";
                var halfWidth = (Utils.TextUnits(text) * 10.5 * ADVANCE + 4) / 2;
                var x = Math.Max(Layout.Margin + halfWidth, Math.Min(tick.X, width - Layout.Margin - halfWidth));
                return new AxisLabel { Text = text, X = x, Left = x - halfWidth, Right = x + halfWidth };
            }).ToList();
            // Keep the endpoints readable; omit intermediate labels that cannot fit. The ticks and the proportional time geometry
            // remain unchanged.
            if (axisLabels.Count > 1)
            {
                var first = axisLabels[0];
                var last = axisLabels[^1];
                var overlap = Math.Max(0, first.Right + 8 - last.Left);
                var leftShift = Math.Min(overlap, first.Left - Layout.Margin);
                first.X -= leftShift;
                first.Left -= leftShift;
                first.Right -= leftShift;
                // ponytail: unreachable for schema-valid input (needs a ~35-unit label), ported verbatim.
                var rightShift = Math.Min(overlap - leftShift, width - Layout.Margin - last.Right);
                last.X += rightShift;
                last.Left += rightShift;
                last.Right += rightShift;
            }
            var previousLabelRight = double.NegativeInfinity;
            for (var index = 0; index < axisLabels.Count; index++)
            {
                var label = axisLabels[index];
                var lastLabel = axisLabels[^1];
                if (label.Left < previousLabelRight + 8 || (index > 0 && index < axisLabels.Count - 1 && label.Right + 8 > lastLabel.Left)) continue;
                label.Visible = true;
                previousLabelRight = label.Right;
            }

            // ---- Operation caption (:492-518) ----
            operationCaption = ctx.Locale.Translate(locale, "waterfall.operation");
            var firstVisible = axisLabels.FirstOrDefault(label => label.Visible);
            if (qualityProfile == "showcase" && firstVisible is not null)
            {
                var operationRight = Layout.Margin + RenderedWaterfallSvgWidth(operationCaption, 10, 0.06);
                var conservativeOperationRight = Layout.Margin + ConservativeWaterfallCaptionWidth(operationCaption, 10, 0.06);
                var firstTickLeft = firstVisible.X - RenderedWaterfallSvgWidth(firstVisible.Text, 10.5) / 2;
                var captionCrowdsTick = Math.Ceiling(operationRight) > Math.Floor(firstTickLeft - 4);
                if (captionCrowdsTick && wf.Obj("layout").Num("width") is null && !changeReview.Active
                    && Math.Ceiling(conservativeOperationRight) <= width - Layout.Margin)
                {
                    // Use the spare row above the tick labels without changing the time axis.
                    operationCaptionOffset = 28;
                }
                else if (captionCrowdsTick)
                {
                    const string key = "waterfall.operation";
                    var translations = meta.Obj("translations");
                    var (unknownKeys, placeholderMismatches) = LocaleCatalog.ValidateTranslations(translations);
                    var customCaption = !string.IsNullOrEmpty(locale) && translations.Str(key) is { Length: > 0 }
                        && !unknownKeys.Contains(key) && !placeholderMismatches.Any(mismatch => mismatch.Key == key);
                    Fail("waterfall/operation-caption-overlap", "The waterfall operation heading crowds the first visible axis tick.",
                        new JsonObject { ["path"] = customCaption ? $"/meta/translations/{key}" : "/meta" },
                        new JsonObject { ["operationRightPx"] = Math.Ceiling(operationRight), ["firstTickLeftPx"] = Math.Floor(firstTickLeft), ["axisStartX"] = axisX0 },
                        customCaption ? ["Shorten /meta/translations/waterfall.operation while preserving its meaning so it clears the first axis tick."]
                            : ["Widen the span name column or shorten the operation heading so it clears the first axis tick."]);
                    throw ctx.Diagnostics.ThrowDiagnosticProblems("Waterfall validation failed", problems,
                        subject: new JsonObject { ["diagramType"] = "waterfall" }, details: details);
                }
            }
        }

        // ---- Canvas (:243-318) --------------------------------------------------------------------
        double ScaleFor(double axisW) => wall > 0 ? axisW / wall : 0;
        double TimeX(double t, double s) => Js.Round((axisX0 + (t - t0) * s) * 100) / 100;

        double CanvasWidthAt(double axisW)
        {
            var s = ScaleFor(axisW);
            // Widths past the finite scale limit bound the search from above.
            if (!double.IsFinite(s)) return double.PositiveInfinity;
            var labelRight = Js.MaxOf(rows.Select(row => TimeX(row.End, s) + LABEL_GAP + row.LabelWidth));
            var axisEnd = axisX0 + axisW;
            var labelRoom = Math.Ceiling(labelRight - axisEnd);
            return Math.Ceiling(axisEnd + Math.Max(24, labelRoom) + Layout.Margin);
        }

        Canvas MeasureCanvas(double axisW, IReadOnlyList<LegendEntry>? entries = null)
        {
            var canvasW = CanvasWidthAt(axisW);
            var legendWidth = canvasW - Layout.Margin * 2;
            entries ??= legendEntries;
            var footprint = Legend.LegendFootprint(entries, legendWidth, Layout.LegendFont);
            var legendHeight = entries.Count > 0 ? 34 + footprint.ExtraHeight : 0;
            var canvasH = Math.Ceiling(contentBottom + Layout.Margin + legendHeight);
            return new(axisW, canvasW, canvasH, double.IsFinite(canvasW) && double.IsFinite(canvasH), footprint.MinWidth <= legendWidth);
        }

        Canvas ChooseWaterfallPlacement(IReadOnlyList<LegendEntry>? entries = null)
        {
            const double defaultWidth = 760;
            var authoredWidth = wf.Obj("layout").Num("width");
            var initial = MeasureCanvas(authoredWidth ?? defaultWidth, entries);
            if (authoredWidth is not null) return initial;
            if (initial.CanvasFinite && (!initial.LegendFits
                || DesktopReadability.MeetsDesktopReadabilityFloor(initial.Width, initial.Height, Layout.NameFont, READER_MIN_TEXT))) return initial;

            // As the axis grows, the canvas gets wider and the legend can only get shorter. Try the widest axis under each
            // Reader's text limit.
            var maxLegacyCanvasW = Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * Layout.NameFont / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);
            foreach (var limit in new[] { DesktopReadability.MaxWideReaderCanvasWidth(Layout.NameFont), maxLegacyCanvasW })
            {
                double low = 420;
                var high = Math.Min(defaultWidth - 1, limit - minimumCanvasOverhead);
                double? found = null;
                while (low <= high)
                {
                    var mid = Math.Floor((low + high) / 2);
                    if (CanvasWidthAt(mid) <= limit)
                    {
                        found = mid;
                        low = mid + 1;
                    }
                    else
                    {
                        high = mid - 1;
                    }
                }
                if (found is null) continue;
                var candidate = MeasureCanvas(found.Value, entries);
                if (candidate.CanvasFinite && candidate.LegendFits
                    && DesktopReadability.MeetsDesktopReadabilityFloor(candidate.Width, candidate.Height, Layout.NameFont, READER_MIN_TEXT)) return candidate;
            }
            return initial;
        }

        static bool IsSafeInteger(double value) => double.IsFinite(value) && value == Math.Floor(value) && Math.Abs(value) <= 9007199254740991;

        // legendLayout's widthRepair (:610-688). It runs on every legend/label-too-wide; only its verified-repair probe needs
        // discoverFixes.
        LegendWidthRepair WidthRepair(LegendWidthOverflow overflow)
        {
            var minimumWidth = overflow.MinimumWidth;
            // Duration labels can add canvas width. Find the first axis that fits the legend using width alone before
            // measuring the full canvas.
            var targetCanvasW = minimumWidth + Layout.Margin * 2;
            var guaranteedAxisWidth = Math.Max(360, Math.Ceiling(targetCanvasW - minimumCanvasOverhead));
            var maxReadableCanvasW = DesktopReadability.MaxWideReaderCanvasWidth(Layout.NameFont);
            var showcase = qualityProfile == "showcase";
            double lower = 360;
            var upper = showcase ? Math.Min(guaranteedAxisWidth, maxReadableCanvasW - minimumCanvasOverhead) : guaranteedAxisWidth;
            while (lower < upper && IsSafeInteger(upper))
            {
                var mid = lower + Math.Floor((upper - lower) / 2);
                if (CanvasWidthAt(mid) >= targetCanvasW) upper = mid;
                else lower = mid + 1;
            }
            var axisW = !IsSafeInteger(upper) || (showcase && (targetCanvasW > maxReadableCanvasW
                || lower > upper || CanvasWidthAt(lower) < targetCanvasW)) ? guaranteedAxisWidth : lower;
            double? readableWidth;
            int? probes = null;
            if (showcase)
            {
                (readableWidth, var count) = Legend.FindReadableLegendAxisWidth(axisW, minimumCanvasOverhead, candidateWidth =>
                {
                    var candidate = MeasureCanvas(candidateWidth);
                    return ([candidate.Width, candidate.Height], candidate.LegendFits);
                }, Layout.NameFont, READER_MIN_TEXT, contentBottom + Layout.Margin + 34);
                probes = count;
            }
            else
            {
                var candidate = MeasureCanvas(axisW);
                readableWidth = candidate.CanvasFinite && candidate.LegendFits ? axisW : null;
            }
            var hasWidth = readableWidth is not null;
            var limitingEntry = hasWidth ? overflow.Entry : overflow.WidestEntry!;
            var translationKey = limitingEntry.Kind.StartsWith("change-", StringComparison.Ordinal)
                ? $"legend.change.{limitingEntry.Kind["change-".Length..]}" : $"legend.waterfall.{limitingEntry.Kind}";
            var owners = ownersByKind.GetValueOrDefault(limitingEntry.Kind);
            var sourcePaths = owners is not null
                ? raw.Select((span, index) => (span, index)).Where(entry => owners.Contains(entry.span.Str("service")!)).Select(entry => $"/spans/{entry.index}/service").ToList()
                : meta.Obj("translations")?[translationKey] is JsonValue translated && translated.TryGetValue<string>(out var text) && text == limitingEntry.Label
                    ? [$"/meta/translations/{translationKey}"] : [];
            var serviceOnlyLegend = legendEntries.All(item => ownersByKind.ContainsKey(item.Kind));
            var hiddenPlacement = !hasWidth && serviceOnlyLegend && owners is not null && meta.Obj("legend").Str("mode") != "hidden"
                ? ChooseWaterfallPlacement([]) : null;
            var canHideServiceLegend = hiddenPlacement is not null && hiddenPlacement.CanvasFinite && double.IsFinite(ScaleFor(hiddenPlacement.AxisWidth))
                && (!showcase || DesktopReadability.MeetsDesktopReadabilityFloor(hiddenPlacement.Width, hiddenPlacement.Height, Layout.NameFont, READER_MIN_TEXT));
            var evidence = new JsonObject
            {
                ["sourcePaths"] = new JsonArray([.. sourcePaths.Select(path => (JsonNode?)path)]),
                ["minimumLegendWidthPx"] = minimumWidth,
                ["candidateAxisWidthPx"] = readableWidth ?? axisW,
            };
            if (probes is { } probeCount) evidence["legendWidthProbes"] = probeCount;
            var subject = new JsonObject { ["path"] = sourcePaths.Count > 0 ? sourcePaths[0] : "/layout/width" };
            List<string> fixes = hasWidth
                ? [$"Set /layout/width to {N(readableWidth!.Value)} if the time axis can grow. This fits every legend entry."]
                : sourcePaths.Count > 0 && sourcePaths[0].StartsWith("/meta/translations/", StringComparison.Ordinal)
                    ? [$"Shorten {sourcePaths[0]} while preserving its meaning." + (showcase ? " Widening the axis enough to fit the full legend would make span text too small." : "")]
                    : canHideServiceLegend
                        ? ["Set /meta/legend/mode to \"hidden\" if a visible color key is optional; each span still exposes its service."] : [];
            if (discoverFixes && (hasWidth || canHideServiceLegend))
            {
                RepairChange edit;
                if (hasWidth) edit = LayoutWidthChange(readableWidth!.Value);
                else
                {
                    edit = meta["legend"] is not JsonObject legend ? RepairChange.Add("/meta/legend", new JsonObject { ["mode"] = "hidden" })
                        : new RepairChange(legend.ContainsKey("mode") ? "replace" : "add", "/meta/legend/mode", "hidden");
                }
                List<RepairChange> changes = [edit];
                // addVerifiedSceneRepair edits upstream's `result` in place: a carrier over the same subject, evidence and fixes.
                if (Probe(hasVisibleLegend: hasWidth).Verify(changes))
                {
                    ReferenceRepair.AddVerifiedSceneRepair(wf, [new Diagnostic("", Severity.Error, "", subject, evidence, fixes, null)],
                        hasWidth ? "optional-layout-width" : "optional-hidden-legend", changes,
                        hasWidth ? "If the time axis can grow, " : "If a visible service key is optional, ");
                }
            }
            return new LegendWidthRepair(limitingEntry, subject, evidence, fixes);
        }

        // The Showcase gate of :363-407, with its verified /layout/width repair (:395-405).
        Exception HeaderOverflow()
        {
            var headerRightPx = Math.Ceiling(header.HeaderRight);
            var requiredWidth = headerRightPx + Layout.Margin;
            var low = Math.Max(360, Math.Ceiling(axisWidth + requiredWidth - width));
            var high = Math.Max(low, Math.Ceiling(requiredWidth - minimumCanvasOverhead));
            // At the upper bound even the minimum post-axis gutter contains the header.
            while (low < high)
            {
                var mid = low + Math.Floor((high - low) / 2);
                if (CanvasWidthAt(mid) < requiredWidth) low = mid + 1;
                else high = mid;
            }
            var candidateAxisWidth = low;
            var canWidenReadably = double.IsFinite(candidateAxisWidth) && candidateAxisWidth == Math.Floor(candidateAxisWidth) && Math.Abs(candidateAxisWidth) <= 9007199254740991
                && CanvasWidthAt(candidateAxisWidth) <= DesktopReadability.MaxWideReaderCanvasWidth(Layout.NameFont);
            var translations = meta.Obj("translations");
            var (unknownKeys, placeholderMismatches) = LocaleCatalog.ValidateTranslations(translations);
            var candidates = new[] { "waterfall.wall", $"waterfall.evidence.{meta.Str("evidence")}" }
                .Where(candidate => translations.Str(candidate) is { Length: > 0 } && !unknownKeys.Contains(candidate)
                    && !placeholderMismatches.Any(mismatch => mismatch.Key == candidate)).ToList();
            Js.Sort(candidates, (a, b) => translations.Str(b)!.Length - translations.Str(a)!.Length);
            var key = candidates.FirstOrDefault();
            var path = key is not null ? $"/meta/translations/{key}" : wf.Obj("layout")?.ContainsKey("width") == true ? "/layout/width" : "/meta";
            var message = $"The waterfall header reaches at least x={N(Math.Ceiling(header.MinimumHeaderRight))} beyond the {N(width)}px canvas.";
            var diag = new Diagnostic("waterfall/header-overflow", Severity.Error, message,
                new JsonObject { ["diagramType"] = "waterfall", ["path"] = path },
                new JsonObject
                {
                    ["minimumRenderedRightPx"] = Math.Ceiling(header.MinimumHeaderRight), ["headerRightPx"] = headerRightPx, ["canvasWidthPx"] = width,
                    ["requiredCanvasWidthPx"] = requiredWidth, ["candidateAxisWidthPx"] = candidateAxisWidth,
                },
                key is not null ? [$"Shorten {path} while preserving its meaning."]
                    : canWidenReadably ? ["Widen /layout/width so the full header fits within the canvas while keeping span text readable."] : [],
                null);
            if (discoverFixes && canWidenReadably)
            {
                List<RepairChange> changes = [LayoutWidthChange(candidateAxisWidth)];
                if (Probe(legendEntries.Count > 0).Verify(changes))
                {
                    diag.SupportedFixes.Clear();
                    diag.SupportedFixes.Add($"Set /layout/width to {N(candidateAxisWidth)} if the time axis can grow. This fits the full waterfall header.");
                    ReferenceRepair.AddVerifiedSceneRepair(wf, [diag], "optional-layout-width", changes, "If the time axis can grow, ");
                }
            }
            return ctx.Diagnostics.ThrowDiagnosticProblems("Waterfall validation failed", [message],
                subject: new JsonObject { ["diagramType"] = "waterfall" }, details: [diag]);
        }

        // ---- Caption widths (:449-490) ------------------------------------------------------------
        static string Collapse(string? text) => Js.Trim(System.Text.RegularExpressions.Regex.Replace(text ?? "", "[ \t\r\n]+", " "));
        static bool PrintableAscii(string text) => text.All(c => c is >= ' ' and <= '~');   // /^[\x20-\x7e]*$/u
        // A lone surrogate is its own `ch` upstream and matches no property class: -1 here.
        static int CodePoint(string ch) => ch.Length == 1 && char.IsSurrogate(ch[0]) ? -1 : char.ConvertToUtf32(ch, 0);
        static bool ZeroWidth(int cp) => cp is (>= 0x200B and <= 0x200F) or 0x2060 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF;
        static System.Globalization.UnicodeCategory? Category(int cp) => cp < 0 ? null : Rune.GetUnicodeCategory(new Rune(cp));

        // The three emoji shapes that draw as one glyph (:455-457): a ZWJ sequence holding a pictograph, a pictograph with a
        // skin-tone modifier, a flag.
        static bool SingleEmojiGlyph(string segment, List<string> chars)
        {
            var cps = chars.Select(CodePoint).ToList();
            return (segment.Contains('‍') && cps.Any(Js.IsPictographic))
                || (cps.Count >= 2 && Js.IsPictographic(cps[0]) && Js.IsEmojiModifier(cps[1]))
                || (cps.Count == 2 && Js.IsRegionalIndicator(cps[0]) && Js.IsRegionalIndicator(cps[1]));
        }

        static double RenderedWaterfallSvgWidth(string? text, double fontSize, double letterSpacingEm = 0)
        {
            var collapsed = Collapse(text);
            if (PrintableAscii(collapsed)) return collapsed.Length * (0.6 + letterSpacingEm) * fontSize;
            double em = 0;
            foreach (var segment in Js.Graphemes(collapsed))
            {
                var chars = Js.CodePoints(segment);
                if (SingleEmojiGlyph(segment, chars))
                {
                    em += 1 + letterSpacingEm;
                    continue;
                }
                foreach (var ch in chars)
                {
                    var cp = CodePoint(ch);
                    if (ZeroWidth(cp) || (cp >= 0 && Js.IsMark(cp))) continue;
                    em += (Utils.TextUnits(ch) == 2 ? 1 : 0.6) + letterSpacingEm;
                }
            }
            return em * fontSize;
        }

        static double ConservativeWaterfallCaptionWidth(string? text, double fontSize, double letterSpacingEm = 0)
        {
            var collapsed = Collapse(text);
            if (PrintableAscii(collapsed)) return collapsed.Length * (0.6 + letterSpacingEm) * fontSize;
            double em = 0;
            foreach (var segment in Js.Graphemes(collapsed))
            {
                var chars = Js.CodePoints(segment);
                if (SingleEmojiGlyph(segment, chars))
                {
                    em += 1.05 + letterSpacingEm;
                    continue;
                }
                foreach (var ch in chars)
                {
                    var cp = CodePoint(ch);
                    var category = Category(cp);
                    if (ZeroWidth(cp) || category is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.EnclosingMark) continue;
                    if (category is System.Globalization.UnicodeCategory.SpacingCombiningMark) em += 0.55 + letterSpacingEm;
                    else if (Utils.TextUnits(ch) == 2) em += 1.04 + letterSpacingEm;
                    else if (cp is >= 0x20 and <= 0x7e) em += 0.6 + letterSpacingEm;
                    else em += 0.65 + letterSpacingEm;
                }
            }
            return em * fontSize;
        }

        static double ByStart(Row a, Row b) => a.Start - b.Start is var d && d != 0 && !double.IsNaN(d) ? d : a.Index - b.Index;

        // recordedEnd (:108)
        static double? RecordedEnd(JsonObject span) =>
            span.Num("end") is { } end && double.IsFinite(end) ? end
            : span.Num("duration") is { } duration && double.IsFinite(duration) ? span.Num("start")!.Value + duration
            : null;

        // ---- Timing checks (:49-105) ----------------------------------------------------------
        // Bars are drawn from recorded timing only. Parents must exist and must not form a cycle.
        void Fail(string code, string message, JsonObject subject, JsonObject evidence, string[] supportedFixes)
        {
            problems.Add(message);
            var full = new JsonObject { ["diagramType"] = "waterfall" };
            foreach (var (key, value) in subject) full[key] = value?.DeepClone();
            details.Add(new Diagnostic(code, Severity.Error, message, full, evidence, [.. supportedFixes], null));
        }

        void ValidateTiming(List<JsonObject> raw)
        {
            var spanIndex = new Dictionary<JsonObject, int>(ReferenceEqualityComparer.Instance);   // lookup only
            for (var index = 0; index < raw.Count; index++) spanIndex[raw[index]] = index;
            var byId = new JsMap<string, JsonObject>();
            var duplicateIds = new HashSet<string>(StringComparer.Ordinal);   // lookup only
            for (var index = 0; index < raw.Count; index++)
            {
                var span = raw[index];
                var id = span.Str("id")!;
                if (byId.Has(id))
                {
                    duplicateIds.Add(id);
                    Fail("waterfall/duplicate-id", $"Span id \"{id}\" is declared twice.", new JsonObject { ["path"] = $"/spans/{Js.Num(index)}/id" },
                        new JsonObject { ["id"] = id }, ["Give every span a unique id."]);
                }
                byId.Set(id, span);
                var start = span.Num("start")!.Value;
                var end = span.Num("end");
                var duration = span.Num("duration");
                var hasEnd = end is { } e && double.IsFinite(e);
                var hasDuration = duration is { } d && double.IsFinite(d);
                void Timing(string message, string[] fixes, string suffix = "") => Fail("waterfall/invalid-timing", $"Span \"{id}\" {message}",
                    new JsonObject { ["path"] = $"/spans/{Js.Num(index)}{suffix}", ["nodeId"] = id },
                    new JsonObject { ["start"] = start, ["end"] = end, ["duration"] = duration, ["status"] = span.Str("status") ?? "ok" }, fixes);
                if (hasDuration)
                {
                    var derivedEnd = start + duration!.Value;
                    if (!double.IsFinite(derivedEnd))
                    {
                        Timing("has a derived end outside the finite numeric range.", ["Rescale the recorded timing and unit to a representable range."]);
                    }
                    else if (duration.Value > 0 && derivedEnd == start)
                    {
                        Timing("has a positive duration that rounds to zero at its recorded start.",
                            ["Express span start timestamps relative to a common trace origin so the positive duration remains representable."], "/duration");
                    }
                }
                if (hasEnd && end < start) Timing($"ends ({Js.Num(end!.Value)}) before it starts ({Js.Num(start)}).", ["Correct start or end from the recorded timing."]);
                if (hasEnd && hasDuration && Math.Abs(end!.Value - start - duration!.Value) > 1e-9)
                {
                    Timing($"states end {Js.Num(end.Value)} and duration {Js.Num(duration.Value)}, which disagree with start {Js.Num(start)}.", ["Keep only one of end or duration."]);
                }
                if (!hasEnd && !hasDuration && span.Str("status") != "incomplete")
                {
                    Timing("has neither end nor duration. A span without a recorded end must be marked status \"incomplete\".",
                        ["Add the recorded end or duration.", "Set status to \"incomplete\" if the trace has no end for it."]);
                }
            }
            // parentCandidates(byId, duplicateIds, referenceSceneSize(wf)) (:104): byId holds the last declaration of each id.
            var parentById = new JsMap<string, string?>();
            foreach (var (declaredId, declared) in byId.Entries) parentById.Set(declaredId, declared.Str("parent"));
            var findParentCandidates = ReferenceCandidates.ForParents(parentById, duplicateIds, ReferenceCandidates.ReferenceSceneSize(wf));
            for (var index = 0; index < raw.Count; index++)
            {
                var span = raw[index];
                if (span.Str("parent") is { } parent && !byId.Has(parent))
                {
                    var candidates = findParentCandidates(span.Str("id"), parent);
                    Fail("waterfall/missing-parent", $"Span \"{span.Str("id")}\" names parent \"{parent}\", which is not declared.",
                        new JsonObject { ["path"] = $"/spans/{Js.Num(index)}/parent", ["nodeId"] = span.Str("id") },
                        new JsonObject { ["parent"] = parent, ["candidates"] = new JsonArray([.. candidates.Select(candidate => (JsonNode?)candidate)]) },
                        ["Check the trace and name its declared parent span."]);
                }
            }
            var reported = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);   // lookup only
            var settled = new HashSet<JsonObject>(ReferenceEqualityComparer.Instance);    // lookup only
            foreach (var span in raw)
            {
                var chain = new List<JsonObject>();
                var chainIndex = new Dictionary<JsonObject, int>(ReferenceEqualityComparer.Instance);   // lookup only
                JsonObject? current = span;
                while (current is not null && current.Str("parent") is { } parentId && !settled.Contains(current) && !chainIndex.ContainsKey(current)
                    && !duplicateIds.Contains(current.Str("id")!) && !duplicateIds.Contains(parentId))
                {
                    chainIndex[current] = chain.Count;
                    chain.Add(current);
                    current = byId.Get(parentId);
                }
                foreach (var entry in chain) settled.Add(entry);
                if (current is null || !chainIndex.TryGetValue(current, out var cycleStart)) continue;
                var declarations = chain.Skip(cycleStart).ToList();
                if (!reported.Add(declarations[0])) continue;
                var cycle = declarations.Select(entry => entry.Str("id")!).ToList();
                var parentPaths = declarations.Select(entry => $"/spans/{Js.Num(spanIndex[entry])}/parent").ToList();
                Fail("waterfall/cycle", $"Parent links form a cycle: {string.Join(" -> ", cycle.Append(cycle[0]).Select(member => $"\"{member}\""))}.",
                    new JsonObject { ["path"] = parentPaths[0], ["nodeId"] = cycle[0] },
                    new JsonObject
                    {
                        ["cycle"] = new JsonArray([.. cycle.Select(member => (JsonNode?)member)]),
                        ["parentPaths"] = new JsonArray([.. parentPaths.Select(path => (JsonNode?)path)]),
                    },
                    ["Point one span in the cycle at a parent outside it."]);
            }
            if (problems.Count > 0)
            {
                // :140-160, one probe budget (verifyReference, :39) for the bundles and the single-parent repairs.
                if (discoverFixes)
                {
                    var verifyReference = Probe();
                    var missingParents = details.Where(detail => detail.Code == "waterfall/missing-parent").ToList();
                    var repeated = ReferenceRepair.AddReferenceBundles(wf, "spans", missingParents,
                        detail => new ReferenceRepair.ReferenceSite(detail.Evidence.Str("parent")), "parent span", "verifiedParentId",
                        (changes, mutate) => verifyReference.Verify(changes, mutate));
                    foreach (var diagnostic in missingParents)
                    {
                        if (repeated.Contains(diagnostic)) continue;
                        var path = diagnostic.Path!;
                        var index = (int)Js.ToNumber(path.Split('/')[2]);
                        List<string> candidates = [.. diagnostic.Evidence["candidates"].AsArrayOrEmpty().Select(id => id.Str0()!)];
                        if (!verifyReference.Verify(candidates, index, "parent")) continue;
                        var id = candidates[0];
                        diagnostic.Evidence["verifiedParentId"] = id;
                        ReferenceRepair.AddVerifiedSceneRepair(wf, [diagnostic], "source-confirmed-reference",
                            [new RepairChange(raw[index].ContainsKey("parent") ? "replace" : "add", path, id)],
                            $"If span {Js.Stringify(id)} is the recorded parent in the trace, ");
                    }
                }
                throw ctx.Diagnostics.ThrowDiagnosticProblems("Waterfall validation failed", problems, "waterfall/input",
                    new JsonObject { ["diagramType"] = "waterfall" }, details);
            }
        }

        string FormatDuration(double value) => $"{Number(value)} {unitLabel}";

        string Percent(double value)
        {
            if (wall == 0 || double.IsNaN(wall)) return "100%";   // `!wall`
            var share = value / wall * 100;
            return $"{Js.Num(share >= 10 ? Js.Round(share) : Js.Round(share * 10) / 10)}%";
        }

        // ---- Tones (:146-157) -------------------------------------------------------------------
        // Colour states who did the work; red is reserved for status "error", never a service colour.
        string ServiceTone(string? service) => service is null ? "external" : SERVICE_TONES[services.IndexOf(service) % SERVICE_TONES.Length];
        string ToneOf(Row row) => StatusTone(row.Status) ?? ServiceTone(serviceOf.Get(row.Id));
        // The swatch's `entry.tone` (:221, :224): a service entry is keyed by its first owner, a status entry by its status.
        string EntryTone(string kind) => kind.StartsWith("service:", StringComparison.Ordinal) ? ServiceTone(kind["service:".Length..]) : StatusTone(kind) ?? "external";

        // ---- Geometry (:159-193) ----------------------------------------------------------------
        // Name column: tree indent, then a service dot, then the name.
        double NameWidth(Row row) => diffGutter + row.Depth * Layout.Indent + NAME_DOT + Utils.TextUnits(row.Name) * Layout.NameFont * ADVANCE * 1.04;

        double XOf(double t) => TimeX(t, scale);

        double TickStep()
        {
            if (wall == 0 || double.IsNaN(wall)) return 1;   // `!wall`
            var target = Layout.MinTickPx / axisWidth * wall;
            var magnitude = JsMath.Pow(10, Math.Floor(JsMath.Log10(target)));   // `10 **` is V8's: ucrtbase pow(10, 126) is 1 ulp high
            for (; ; )
            {
                foreach (var factor in NICE) if (factor * magnitude >= target) return factor * magnitude;
                magnitude *= 10;
            }
        }

        // Tree guides in the name column state the parent/child structure; the bars themselves only ever state time.
        double DotX(Row row) => Layout.Margin + diffGutter + row.Depth * Layout.Indent + 4;

        public JsonObject BuildLayoutReport() => new()
        {
            ["ok"] = true,
            ["diagram_type"] = "waterfall",
            ["unit"] = unit,
            ["viewBox"] = new JsonArray(width, height),
            ["origin"] = t0,
            ["wall"] = wall,
            ["pxPerUnit"] = scale,
            ["axis"] = new JsonObject { ["x0"] = axisX0, ["x1"] = axisX1 },
            ["ticks"] = new JsonArray([.. ticks.Select(tick => (JsonNode?)new JsonObject { ["t"] = tick.T, ["x"] = tick.X })]),
            ["rows"] = new JsonArray([.. rows.Select(row => (JsonNode?)new JsonObject
            {
                ["id"] = row.Id, ["parent"] = row.Parent, ["depth"] = row.Depth, ["start"] = row.Start, ["end"] = row.End, ["open"] = row.Open,
                ["x0"] = row.X0, ["x1"] = row.X1, ["y"] = row.Y, ["label"] = row.Label, ["placement"] = row.Placement,
            })]),
        };

        // ---- Rendering (:233-346) ------------------------------------------------------------------
        Header MeasureHeader()
        {
            var evidenceKey = meta.Str("evidence");
            var evidence = ctx.Locale.Translate(locale, $"waterfall.evidence.{evidenceKey}");
            var evidenceW = Math.Ceiling(Utils.TextUnits(evidence) * 10.5 * ADVANCE + 24);
            var tone = evidenceKey == "measured" ? "backend" : "messagebus";
            var wallText = ctx.Locale.Translate(locale, "waterfall.wall", new Dictionary<string, string> { ["duration"] = FormatDuration(wall) });   // lookup only
            var range = $"{TimeNumber(t0, timeResolution)} → {TimeNumber(t1, timeResolution)} {unitLabel}";
            var wallX = Layout.Margin + evidenceW + 14;
            var minimumHeaderRight = wallX
                + TextFit.MinimumRenderedTextWidth(wallText, 13, tabularDigits: true)
                + 10 + TextFit.MinimumRenderedTextWidth(range, 13, tabularDigits: true);
            var headerRight = Math.Max(
                minimumHeaderRight,
                wallX + TextFit.ConservativeHeaderTextWidth(wallText, 13, bold: true) + 10 + TextFit.ConservativeHeaderTextWidth(range, 13));
            return new(evidence, evidenceW, tone, wallText, range, wallX, minimumHeaderRight, headerRight);
        }

        string RenderHeader()
        {
            var evidenceKey = meta.Str("evidence");
            var (evidence, evidenceW, tone, wallText, range, wallX, _, _) = header;
            return $"        <g data-waterfall-evidence=\"{Utils.Esc(evidenceKey)}\">\n"
                + $"          <rect x=\"{N(Layout.Margin)}\" y=\"14\" width=\"{N(evidenceW)}\" height=\"22\" rx=\"11\" class=\"c-{tone}\" stroke-width=\"1\"/>\n"
                + $"          <circle cx=\"{N(Layout.Margin + 11)}\" cy=\"25\" r=\"3\" class=\"t-{tone}\"/>\n"
                + $"          <text x=\"{N(Layout.Margin + evidenceW / 2 + 5)}\" y=\"29\" class=\"t-{tone}\" font-size=\"10.5\" font-weight=\"700\" text-anchor=\"middle\">{Utils.Esc(evidence)}</text>\n"
                + "        </g>\n"
                + $"        <text data-waterfall-total=\"{N(wall)}\" x=\"{N(wallX)}\" y=\"29.5\" class=\"t-primary wf-num\" font-size=\"13\" font-weight=\"700\">{Utils.Esc(wallText)}<tspan class=\"t-muted\" font-weight=\"500\" dx=\"10\">{Utils.Esc(range)}</tspan></text>";
        }

        string RenderAxis()
        {
            var lineY = rowsTop - 6;
            var lines = new List<string>
            {
                $"        <text x=\"{N(Layout.Margin)}\" y=\"{N(lineY - operationCaptionOffset)}\" class=\"t-muted wf-caps\" font-size=\"10\" font-weight=\"700\">{Utils.Esc(operationCaption)}</text>",
                $"        <line x1=\"{N(axisX0)}\" y1=\"{N(lineY)}\" x2=\"{N(axisX1)}\" y2=\"{N(lineY)}\" class=\"wf-axis\" stroke-width=\"1\"/>",
            };
            lines.AddRange(ticks.Select((tick, index) =>
                $"        <line x1=\"{N(tick.X)}\" y1=\"{N(lineY)}\" x2=\"{N(tick.X)}\" y2=\"{N(contentBottom)}\" class=\"wf-grid{(index != 0 ? "" : " wf-grid-origin")}\" stroke-width=\"1\"/>\n"
                + $"        <line x1=\"{N(tick.X)}\" y1=\"{N(lineY - 4)}\" x2=\"{N(tick.X)}\" y2=\"{N(lineY)}\" class=\"wf-axis\" stroke-width=\"1\"/>\n"
                + "        " + (axisLabels[index].Visible
                    ? $"<text x=\"{N(axisLabels[index].X)}\" y=\"{N(lineY - 10)}\" class=\"t-muted wf-num\" font-size=\"10.5\" text-anchor=\"middle\">{Utils.Esc(axisLabels[index].Text)}</text>"
                    : "")));
            return string.Join("\n", lines);
        }

        string RenderGuides()
        {
            var rowIndex = new JsMap<string, int>();
            for (var index = 0; index < rows.Count; index++) rowIndex.Set(rows[index].Id, index);
            return string.Join("\n", rows.Where(row => row.Parent is not null).Select(row =>
            {
                var parent = rows[rowIndex.Get(row.Parent!)];
                var parentY = parent.Y + Layout.RowH / 2 + 6;
                var y = row.Y + Layout.RowH / 2;
                var x = DotX(parent);
                var guide = guideEdgeByChild.GetValueOrDefault(row.Id);
                return $"        <path {SvgAttrs.FocusEdgeAttrs(row.Parent!, row.Id, null, Js.Num(row.Index), null)}{ChangeMarks.ChangeEdgeAttrs(changeReview, guide)} d=\"M {N(x)} {N(parentY)} V {N(y - 4)} Q {N(x)} {N(y)} {N(x + 4)} {N(y)} H {N(DotX(row) - 7)}\" class=\"wf-guide\" stroke-width=\"1\" fill=\"none\"/>";
            }));
        }

        // A span with children is drawn as a tinted, outlined bracket over its time; a span that does the work itself is a
        // solid bar. Parent and child are never added together.
        string RenderRow(Row row, int order)
        {
            var parent = row.Parent is not null ? rows.FirstOrDefault(candidate => candidate.Id == row.Parent) : null;
            var share = ctx.Locale.Translate(locale, "waterfall.share",
                new Dictionary<string, string> { ["percent"] = Percent(row.Duration), ["total"] = FormatDuration(wall) });   // lookup only
            var timing = $"{TimeNumber(row.Start, timeResolution)}–{(row.Open ? "…" : TimeNumber(row.End, timeResolution))} {unitLabel} · {row.Label} · {share}";
            var service = serviceOf.Get(row.Id);
            var passport = new JsonObject
            {
                ["kind"] = row.Tone,
                ["sublabel"] = string.Join(" — ", new[] { timing, row.Detail }.Where(part => !string.IsNullOrEmpty(part))),
            };
            // `[service, parent?.name].filter(Boolean).join(' › ') || undefined`
            var context = string.Join(" › ", new[] { service, parent?.Name }.Where(part => !string.IsNullOrEmpty(part)));
            if (context.Length > 0) passport["context"] = context;
            var midY = row.Y + Layout.RowH / 2;
            var barY = midY - Layout.BarH / 2;
            var nameX = DotX(row) + 10;
            var paint = row.Open ? "wf-open" : row.ParentBar ? "wf-span" : "wf-solid";
            var openTail = row.Open
                ? $"<path d=\"M {N(row.X1 - 8)} {N(barY + 2)} L {N(row.X1 - 2)} {N(midY)} L {N(row.X1 - 8)} {N(barY + Layout.BarH - 2)}\" class=\"wf-open-edge t-{row.Tone}\" stroke-width=\"1.6\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>"
                : "";
            var serviceAttr = !string.IsNullOrEmpty(service) ? $" data-waterfall-service=\"{Utils.Esc(service)}\"" : "";
            // `row.change` is truthy (:587): `unchanged` keeps the newline and indent before an empty badge.
            var badge = row.Source["change"].Truthy() ? $"\n          {ChangeMarks.RenderChangeBadge(row.Source, Layout.Margin + 7, midY, "row")}" : "";
            return $"        <g {SvgAttrs.FocusNodeAttrs(row.Id, row.Name, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, row.Source)} data-waterfall-start=\"{N(row.Start)}\" data-waterfall-end=\"{(row.Open ? "" : N(row.End))}\" data-waterfall-duration=\"{N(row.Duration)}\" data-waterfall-depth=\"{N(row.Depth)}\" data-waterfall-status=\"{row.Status}\"{serviceAttr}>\n"
                + $"          {SvgAttrs.FocusNodeTitle(row.Name, passport)}\n"
                + $"          <rect x=\"{N(Layout.Margin - 8)}\" y=\"{N(row.Y + 1)}\" width=\"{N(width - Layout.Margin * 2 + 16)}\" height=\"{N(Layout.RowH - 2)}\" rx=\"6\" class=\"c-mask wf-row{(order % 2 != 0 ? " wf-row-alt" : "")}\"/>\n"
                + $"          <rect x=\"{N(row.X0)}\" y=\"{N(barY)}\" width=\"{N(row.Width)}\" height=\"{N(Layout.BarH)}\" rx=\"{N(Math.Min(4, row.Width / 2))}\" class=\"c-{row.Tone} {paint}\"{SvgAttrs.AnimateAttr(meta, "node", order)} stroke-width=\"1.2\"/>\n"
                + $"          {openTail}\n"
                + $"          <circle cx=\"{N(DotX(row))}\" cy=\"{N(midY)}\" r=\"{(row.Depth != 0 ? "3.5" : "4.5")}\" class=\"t-{row.Tone} wf-dot\"/>\n"
                + $"          <text data-node-label=\"\" x=\"{N(nameX)}\" y=\"{N(midY + 4.3)}\" class=\"t-primary\" font-size=\"{N(Layout.NameFont)}\" font-weight=\"{(row.Depth != 0 ? (row.ParentBar ? "650" : "500") : "750")}\">{Utils.Esc(row.Name)}</text>\n"
                + $"          <text x=\"{N(row.X1 + LABEL_GAP)}\" y=\"{N(midY + 3.8)}\" class=\"{(row.ParentBar ? "t-primary" : "t-muted")} wf-num\" font-size=\"{N(Layout.DurationFont)}\" font-weight=\"{(row.ParentBar ? "700" : "600")}\">{Utils.Esc(row.Label)}</text>{badge}\n"
                + "        </g>";
        }

        string LegendSwatch(LegendEntry entry)
        {
            if (ChangeMarks.RenderChangeLegendSwatch(entry) is { Length: > 0 } changeSwatch) return changeSwatch;
            var paint = entry.Kind == "incomplete" ? "wf-open" : "wf-solid";
            return $"<rect x=\"{N(entry.X)}\" y=\"{N(entry.Baseline - 10)}\" width=\"14\" height=\"10\" rx=\"2.5\" class=\"c-{EntryTone(entry.Kind)} {paint}\" stroke-width=\"1.2\"/>";
        }

        public string RenderSvg()
        {
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(width)} {N(height)}\" {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"replay\" data-waterfall-ui=\"\" data-waterfall-unit=\"{Utils.Esc(unit)}\" data-reader-fit=\"width-first\" data-reader-min-text=\"7.5\">\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "waterfall")).Append('\n');
            sb.Append(Utils.RenderDefinitions()).Append('\n');
            sb.Append("        <style>\n");
            sb.Append("          svg[data-waterfall-ui] .wf-axis { stroke: var(--text-dim); }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-grid { stroke: var(--lane-stroke); stroke-dasharray: 2 4; opacity: .7; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-grid-origin { stroke-dasharray: none; opacity: .9; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-row { fill: transparent; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-row-alt { fill: var(--lane-fill); fill-opacity: 1; opacity: .7; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-guide { stroke: var(--lane-stroke); }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-span { fill-opacity: .9; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-open { stroke-dasharray: 3 2.5; fill-opacity: .6; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-open-edge { fill: none !important; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-num { font-variant-numeric: tabular-nums; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-caps { letter-spacing: .06em; }\n");
            sb.Append("          svg[data-waterfall-ui] .wf-solid { stroke: none; }\n");
            sb.Append("          /* Thin bars stay crisp: the classic preset's card shadow blurs their edges. */\n");
            sb.Append("          svg[data-waterfall-ui] [data-node-id] > rect { filter: none !important; }\n");
            sb.Append(string.Join("\n", SOLID_TONES.Select(tone =>
                $"          svg[data-waterfall-ui] .wf-solid.c-{tone} {{ fill: var(--{tone}-stroke); }}\n"
                + $"          svg[data-waterfall-ui] .wf-open-edge.t-{tone} {{ stroke: var(--{tone}-stroke); }}"))).Append('\n');
            if (changeReview.Active)
            {
                sb.Append("          svg[data-waterfall-ui] [data-node-id][data-change=\"added\"] > .wf-row { fill: color-mix(in srgb, var(--backend-fill) 32%, transparent); opacity: 1; }\n");
                sb.Append("          svg[data-waterfall-ui] [data-node-id][data-change=\"modified\"] > .wf-row { fill: color-mix(in srgb, var(--cloud-fill) 32%, transparent); opacity: 1; }\n");
                sb.Append("          svg[data-waterfall-ui] [data-node-id][data-change=\"removed\"] > .wf-row { fill: color-mix(in srgb, var(--security-fill) 32%, transparent); opacity: 1; }\n");
                sb.Append("          svg[data-waterfall-ui] [data-node-id][data-change=\"added\"] > :is(.wf-solid, .wf-span, .wf-open) { stroke: var(--backend-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-waterfall-ui] [data-node-id][data-change=\"modified\"] > :is(.wf-solid, .wf-span, .wf-open) { stroke: var(--cloud-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-waterfall-ui] [data-node-id][data-change=\"removed\"] > :is(.wf-solid, .wf-span, .wf-open) { stroke: var(--security-stroke); stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }\n");
                sb.Append("          svg[data-waterfall-ui] path.wf-guide[data-edge-from][data-change=\"added\"] { stroke: var(--backend-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-waterfall-ui] path.wf-guide[data-edge-from][data-change=\"modified\"] { stroke: var(--cloud-stroke); stroke-width: 1.75; }\n");
                sb.Append("          svg[data-waterfall-ui] path.wf-guide[data-edge-from][data-change=\"removed\"] { stroke: var(--security-stroke); stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }\n");
            }
            sb.Append("          svg[data-waterfall-ui] [data-node-id][data-emphasis] > :is(.wf-solid, .wf-span, .wf-open) { stroke-width: 2.4; }\n");
            sb.Append("        </style>\n");
            sb.Append('\n');
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append('\n');
            sb.Append(RenderHeader()).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Time axis (bar position and length come only from recorded timing) -->\n");
            sb.Append(RenderAxis()).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Parent / child guides -->\n");
            sb.Append(RenderGuides()).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Spans, depth-first by start time -->\n");
            sb.Append(string.Join("\n", rows.Select(RenderRow))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Legend -->\n");
            sb.Append(legendEntries.Count > 0
                ? Legend.RenderLegend(ctx, legendEntries, new LegendLayout(Layout.Margin, height - 16, width - Layout.Margin * 2, FontSize: Layout.LegendFont,
                    MinTitleY: contentBottom + 8, DiagramType: "waterfall") { WidthRepair = WidthRepair }, LegendSwatch, locale)
                : "").Append('\n');
            sb.Append("      </svg>");
            return sb.ToString();
        }
    }
}
