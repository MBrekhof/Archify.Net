using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net;

// render-timeline.mjs. The module-level flow (line 28 to the final writeDiagram call) becomes one Scene built per render;
// `--layout-json` becomes the LayoutReport on the result and writeDiagram's HTML is returned by the facade.
public sealed class TimelineRenderer : IDiagramRenderer
{
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var scene = new Scene(ctx);
        var svg = scene.RenderSvg();
        return (svg, ctx.Diagram.Arr("cards"), new LayoutReport(scene.BuildLayoutReport()));
    }

    // layoutJsonMode (render-timeline.mjs:1087-1090): the report from the compiled scene, without renderSvg.
    internal static JsonObject LayoutJson(RenderContext ctx) => new Scene(ctx).BuildLayoutReport();

    static class Layout
    {
        public const double Margin = 28;
        public const double Top = 52;
        public const double AxisH = 60;
        public const double EdgePad = 72;
        public const double BreakW = 60;
        public const double LaneGap = 10;
        public const double LanePad = 14;
        public const double StemGap = 16;
        public const double RowGap = 8;
        public const double CardMaxW = 200;
        public const double CardPadX = 10;
        public const double CardAccent = 12;
        public const double TitleFont = 12.5;
        public const double TitleLine = 18;
        public const double TimeFont = 10.5;
        public const double MinTickPx = 84;
    }

    const double ADVANCE = NodeTextFit.WidthFactor;
    const double MINUTE = 60_000;
    const double HOUR = 60 * MINUTE;
    const double DAY = 24 * HOUR;
    const double SEGMENT_FLOOR = 28;
    const double READER_MIN_TEXT = 7.5;
    const double STEM_CLEARANCE = 4;
    const int MAX_STEM_LANE_SIZE = 64;
    const double MAX_HEADER_REPAIR_DAYS = 3660;
    // The timestamp alphabet also fits this advance in proportional Inter at 600.
    const double DISAMBIGUATED_TIME_ADVANCE = 0.66;
    // layout.minimumLaneHeight, cardChromeHeight, cardGap, legendFont (:184-197).
    const double MinimumLaneHeight = 56;
    const double CardChromeHeight = 9 + 12 + 7;
    const double CardGap = 10;
    const double LegendFont = 11;
    const double SOURCE_BADGE_INSET = 28;
    const double CHANGE_BADGE_CLEARANCE = 22;
    static readonly double[] TICKS = [1000, 2000, 5000, 10_000, 15_000, 30_000, MINUTE, 2 * MINUTE, 5 * MINUTE, 10 * MINUTE, 15 * MINUTE, 30 * MINUTE,
        HOUR, 2 * HOUR, 3 * HOUR, 6 * HOUR, 12 * HOUR, DAY, 2 * DAY, 7 * DAY];
    static readonly (string Unit, double Size)[] UNITS = [("d", DAY), ("h", HOUR), ("min", MINUTE), ("s", 1000)];
    // KIND_TONE (:363), iterated by Object.keys (:366) and Object.values (:499): source order, never a Dictionary.
    static readonly (string Kind, string Tone)[] KIND_TONE =
        [("default", "external"), ("change", "frontend"), ("alert", "security"), ("action", "messagebus"), ("recovery", "backend")];

    static string ToneOf(string kind)
    {
        foreach (var (k, tone) in KIND_TONE) if (k == kind) return tone;
        return "undefined";   // `${KIND_TONE[kind]}` of a kind the schema enum excludes
    }

    // `{ ...event, index, t }` (:137) plus the card fields of :301-312 and the lane-packing fields of :333-353.
    sealed class Card
    {
        public required JsonObject Source;
        public required string Id, Title, At;
        public string? Lane;
        public int Index, Row;
        public double T, Width, Height, X, Left, PadLeft, LineY, Top, SourceBadgeInset;
        public string Time = "", Side = "";
        public List<string> Lines = [];
        public List<Pt>? Stem;   // routeTimelineStems' detour; null draws the straight <line>
        public double StemEndGap;   // 0: no wrapped card in front of this one

        // `{ ...card, x, left }` (:595): every placement gets its own cards.
        public Card Placed(double x, double left)
        {
            var placed = (Card)MemberwiseClone();
            placed.X = x;
            placed.Left = left;
            return placed;
        }
    }

    sealed class Gap
    {
        public double From, To, Length, Width, X0, X1;
        public string Label = "";
        public Gap Copy() => (Gap)MemberwiseClone();   // `{ ...gap }` (:437)
    }
    sealed class AxisSegment { public double Start, End, X0, X1; }
    sealed record Tick(double T, double X, double? Interval);
    sealed record LaneBox(string Id, string Label, double Y, double Height, double LineY);

    // layoutAxis' result (:480).
    sealed class Axis
    {
        public List<Gap> Breaks = [];
        public List<AxisSegment> Segments = [];
        public double Scale, AxisX1;

        public double XOf(double time)
        {
            var segment = Segments.FirstOrDefault(candidate => time >= candidate.Start && time <= candidate.End) ?? Segments[0];
            return Js.Round((segment.X0 + (time - segment.Start) * Scale) * 100) / 100;
        }
    }

    // placeTimeline's result (:650).
    sealed record Placement(Axis Axis, List<Card> Cards, List<LaneBox> LaneLayout, double ContentBottom, double Width, double Height, bool LegendFits);

    // measureHeader's result (:919).
    sealed record Header(string Evidence, double EvidenceW, string Caption, string Tone, double CaptionX, double MinimumHeaderRight, double HeaderRight);

    static double StemEndY(Card card) => card.Side == "above" ? card.Top + card.Height : card.Top;

    // clearTimelineStems (:52-80). A card in an inner row can hide an outer card's connector. Slide the inner card only if it
    // can clear every farther stem while preserving its own time anchor, the rounded corners, and the gap to neighbouring cards.
    static void ClearTimelineStems(List<Card> members, double axisX0, double axisX1, double cardGap)
    {
        const double cornerInset = 8;
        foreach (var side in new[] { "above", "below" })
        {
            var rows = new List<List<Card>?>();
            foreach (var card in members)
            {
                if (card.Side != side) continue;
                while (rows.Count <= card.Row) rows.Add(null);
                (rows[card.Row] ??= []).Add(card);
            }
            var outer = new List<Card>();
            rows.Reverse();
            foreach (var row in rows)
            {
                if (row is null) continue;
                for (var index = 0; index < row.Count; index++)
                {
                    var card = row[index];
                    if (!outer.Any(other => other.X > card.Left && other.X < card.Left + card.Width)) continue;
                    var previous = index > 0 ? row[index - 1] : null;
                    var next = index + 1 < row.Count ? row[index + 1] : null;
                    var low = Math.Max(Math.Max(axisX0 + 4, card.X + cornerInset - card.Width),
                        previous is not null ? previous.Left + previous.Width + cardGap : double.NegativeInfinity);
                    var high = Math.Min(Math.Min(axisX1 - 4 - card.Width, card.X - cornerInset),
                        next is not null ? next.Left - cardGap - card.Width : double.PositiveInfinity);
                    foreach (var other in outer)
                    {
                        if (other.X <= card.X) low = Math.Max(low, other.X + STEM_CLEARANCE);
                        if (other.X >= card.X) high = Math.Min(high, other.X - STEM_CLEARANCE - card.Width);
                    }
                    if (low <= high) card.Left = Math.Max(low, Math.Min(high, card.Left));
                }
                outer.AddRange(row);
            }
        }
    }

    // routeTimelineStems (:89-155). An event can be too close in time to slide a blocking card past its stem. Bypass the
    // blocking rows in the same lane, keeping both the time anchor and card attachment fixed. Unobstructed stems stay straight.
    static void RouteTimelineStems(List<Card> cards, double axisX0, double axisX1)
    {
        const double clearance = STEM_CLEARANCE;
        static List<(double X0, double X1, double Y0, double Y1)> Segments(List<Pt> points) => points.Skip(1).Select((point, i) =>
            (Math.Min(points[i].X, point.X), Math.Max(points[i].X, point.X), Math.Min(points[i].Y, point.Y), Math.Max(points[i].Y, point.Y))).ToList();
        static bool Intersects((double X0, double X1, double Y0, double Y1) a, (double X0, double X1, double Y0, double Y1) b) =>
            a.X0 <= b.X1 && b.X0 <= a.X1 && a.Y0 <= b.Y1 && b.Y0 <= a.Y1;
        static bool Collinear((double X0, double X1, double Y0, double Y1) a, (double X0, double X1, double Y0, double Y1) b) =>
            (a.Y0 == a.Y1 && b.Y0 == b.Y1 && a.Y0 == b.Y0 && Math.Min(a.X1, b.X1) >= Math.Max(a.X0, b.X0))
            || (a.X0 == a.X1 && b.X0 == b.X1 && a.X0 == b.X0 && Math.Min(a.Y1, b.Y1) >= Math.Max(a.Y0, b.Y0));
        static List<Pt> Direct(Card card) => [new(card.X, card.LineY), new(card.X, StemEndY(card))];
        foreach (var card in cards)
        {
            var inner = cards.Where(other => other.Side == card.Side && other.Row < card.Row).ToList();
            var blocking = inner.Where(other => other.Left <= card.X && card.X <= other.Left + other.Width).ToList();
            if (blocking.Count == 0) continue;
            var boxes = inner.Select(other => new Rect(other.Left, other.Top, other.Width, other.Height)).ToList();
            double direction = card.Side == "above" ? -1 : 1;
            var baseStart = direction > 0
                ? Js.MinOf(blocking.Select(box => box.Top)) - clearance
                : Js.MaxOf(blocking.Select(box => box.Top + box.Height)) + clearance;
            var sameSide = cards.Where(other => !ReferenceEquals(other, card) && other.Side == card.Side).ToList();
            // A dense group needs more turns and may have room for rails on only one side.
            var denseGroup = sameSide.Count(other => other.T == card.T) >= 4;
            double[] startSteps = denseGroup ? [0, 1.5, 3, 4.5, 6, 7.5, 9] : [0, 3, 6, 9];
            double[] railSteps = denseGroup ? [0, 4, 8, 12, 16, 20] : [0, 4, 8, 12];
            var rails = new JsSet<double>();
            foreach (var step in railSteps)
                foreach (var box in boxes)
                {
                    rails.Add(box.X - clearance - step);
                    rails.Add(box.X + box.Width + clearance + step);
                }
            // An outer simultaneous card will route after this one. Its temporary direct stem would cut through this card,
            // so it cannot reserve that space.
            var others = sameSide.Where(other => !(other.T == card.T && other.Row > card.Row && other.Stem is null))
                .SelectMany(other => Segments(other.Stem ?? Direct(other)).Select((line, index) => (Line: line, Index: index, Simultaneous: other.T == card.T)))
                .ToList();
            List<Pt>? FindStem(double endGap)
            {
                var baseEnd = StemEndY(card) - direction * endGap;
                if ((baseEnd - baseStart) * direction < 0) return null;
                (List<Pt> Points, int Crossings, double Distance)? best = null;
                foreach (var startStep in startSteps)
                {
                    var start = baseStart - direction * startStep;
                    if ((start - card.LineY) * direction < 0) continue;
                    foreach (var endStep in new double[] { 0, 3, 6 })
                    {
                        var end = baseEnd - direction * endStep;
                        if ((end - start) * direction < 0) continue;
                        foreach (var x in rails)
                        {
                            if (x == card.X || x < axisX0 + clearance || x > axisX1 - clearance) continue;
                            Pt[] all = [new(card.X, card.LineY), new(card.X, start), new(x, start), new(x, end), new(card.X, end), new(card.X, StemEndY(card))];
                            var points = all.Where((point, i) => i == 0 || point.X != all[i - 1].X || point.Y != all[i - 1].Y).ToList();
                            // A null clearance (a non-finite coordinate) compares as 0 in `null < clearance`.
                            if (points.Skip(1).Select((point, i) => (point, i)).Any(entry => boxes.Any(box =>
                                (Geometry.SegmentRectClearanceWithin(new Segment(points[entry.i], entry.point), box, clearance) ?? 0) < clearance))) continue;
                            var path = Segments(points);
                            // Simultaneous events can share only the initial run from their exact time anchor. Their separate
                            // branches must still stay clear.
                            if (path.Select((seg, index) => (seg, index)).Any(entry => others.Any(other =>
                                !(other.Simultaneous && entry.index == 0 && other.Index == 0) && Collinear(other.Line, entry.seg)))) continue;
                            // Intersects includes endpoint touches. A first branch starts on the shared trunk, so that
                            // T-junction is not a crossing.
                            var crossings = path.Select((segment, index) =>
                                others.Count(other => !(other.Simultaneous && index + other.Index <= 1) && Intersects(other.Line, segment))).Sum();
                            var distance = Math.Abs(x - card.X) + startStep + endStep;
                            if (best is not { } current || crossings < current.Crossings || (crossings == current.Crossings && distance < current.Distance))
                                best = (points, crossings, distance);
                        }
                    }
                }
                return best?.Points;
            }
            // A taller neighbour may leave only the minimum clearance for the last turn.
            if (card.StemEndGap != 0) card.Stem = FindStem(card.StemEndGap);
            card.Stem ??= FindStem(clearance);
        }
    }

    sealed class Scene : IRepairCompiled
    {
        readonly RenderContext ctx;
        readonly bool discoverFixes;
        readonly JsonObject tl;
        readonly JsonObject meta;
        readonly string? locale;
        // `process.env.ARCHIFY_QUALITY_PROFILE || tl.meta?.quality_profile` (:1085): RenderOptions.Quality replaces the variable.
        readonly string? qualityProfile;
        readonly bool automaticShowcase;
        readonly double laneLabelW;
        // Calendar dates (YYYY-MM-DD) or instants with an offset, never both. Dates are drawn as whole UTC days.
        readonly bool dateOnly;
        readonly string timezone;
        readonly List<Card> events;   // measuredCards (:540), in time order
        readonly List<double> times;
        readonly double first, last, span;
        readonly Js.WallClock firstWall, lastWall;
        readonly bool showOffsets, showSeconds, multiDay, showYear;
        readonly List<Gap> candidates = [];
        readonly double axisX0;
        readonly bool hasLanes;
        readonly List<(string Id, string Label)> lanes;
        // laneFrames (:564-570): `{ id, change, emphasis, members }` per authored lane.
        readonly Dictionary<string, JsonObject> laneFrameById = new(StringComparer.Ordinal);   // lookup only
        readonly ChangeReview changeReview;
        readonly double laneRowGap, laneStemGap;
        readonly List<LegendEntry> legendEntries;
        readonly double legendBaseHeight;
        // chooseTimelinePlacement's pick (:739).
        readonly List<Gap> breaks;
        readonly List<AxisSegment> segments;
        readonly double scale, axisX1;
        readonly Axis axis;
        readonly List<Card> cards;
        readonly List<LaneBox> laneLayout;
        readonly double contentBottom, width, height;
        readonly List<Tick> ticks = [];
        readonly bool tickSeconds, tickMixedOffsets;
        readonly Header header;

        static string N(double v) => Js.Num(v);

        // compileTimeline's return `hasVisibleLegend` (:1072).
        public bool HasVisibleLegend => legendEntries.Count > 0 && meta.Obj("legend").Str("mode") != "hidden";

        // `referenceProbe(tl, 'events', compileTimeline, { template, sourceEvidence, qualityProfile, discoverFixes, ... })`.
        ReferenceProbe Probe(bool? hasVisibleLegend = null) => ReferenceRepair.ReferenceProbe(tl, "events",
            candidate => new Scene(candidate, discoverFixes: false),
            new ProbeOptions(ctx, qualityProfile) { DiscoverFixes = discoverFixes, HasVisibleLegend = hasVisibleLegend });

        // `!tl.layout ? add /layout { width } : add-or-replace /layout/width` (:775-776, :851-852).
        List<RepairChange> LayoutWidthChanges(double width) => tl["layout"] is not JsonObject layout
            ? [RepairChange.Add("/layout", new JsonObject { ["width"] = width })]
            : [new RepairChange(layout.ContainsKey("width") ? "replace" : "add", "/layout/width", width)];

        public Scene(RenderContext ctx, bool discoverFixes = true)
        {
            this.ctx = ctx;
            this.discoverFixes = discoverFixes;
            tl = ctx.Diagram;
            meta = ctx.Meta!;
            locale = meta.Str("locale");
            qualityProfile = ctx.Options.Quality?.Name() ?? meta.Str("quality_profile");
            automaticShowcase = qualityProfile == "showcase" && tl.Obj("layout").Num("width") is null;
            var lanesSource = Geometry.AsArray(tl["lanes"]).Select(lane => (JsonObject)lane!).ToList();
            hasLanes = lanesSource.Count > 0;
            // The lane column fits its longest label (13px bold), so a lane name never runs into the axis.
            laneLabelW = hasLanes
                ? Math.Ceiling(Js.MaxOf(lanesSource.Select(lane => Utils.TextUnits(lane.Str("label")) * 13 * NodeTextFit.WidthFactor * 1.06 + 24).Prepend(88)))
                : 0;

            dateOnly = Geometry.AsArray(tl["events"]).FirstOrDefault() is JsonObject firstEvent && Js.IsDateOnly(firstEvent.Str("at")!);
            // `dateOnly ? 'UTC' : tl.meta.timezone || 'UTC'`.
            timezone = !dateOnly && meta.Str("timezone") is { Length: > 0 } zone ? zone : "UTC";
            ValidateInput(lanesSource);

            // ---- Events in time order (:334-340) ----
            events = Geometry.AsArray(tl["events"]).Select((node, index) =>
            {
                var source = (JsonObject)node!;
                return new Card
                {
                    Source = source, Id = source.Str("id")!, Title = source.Str("title")!, At = source.Str("at")!, Lane = source.Str("lane"),
                    Index = index, T = Js.DateParse(source.Str("at")!),
                };
            }).ToList();
            Js.Sort(events, (a, b) => a.T - b.T is var d && d != 0 && !double.IsNaN(d) ? d : a.Index - b.Index);
            var timeSet = new JsSet<double>();
            foreach (var card in events) timeSet.Add(card.T);
            times = [.. timeSet];
            first = times[0];
            last = times[^1];
            span = last - first;

            showOffsets = automaticShowcase && timezone != "UTC" && (SpanHasMixedOffsets() || times.Any(IsRepeatedWallTime));
            showSeconds = times.Any(time => time % MINUTE != 0 || (automaticShowcase && (time + ZoneOffset(time)) % MINUTE != 0));
            firstWall = Wall(first);
            lastWall = Wall(last);
            var spansYears = firstWall.Y != lastWall.Y;
            multiDay = spansYears || firstWall.Mo != lastWall.Mo || firstWall.D != lastWall.D;
            // A calendar date without its year is ambiguous across years.
            showYear = (automaticShowcase || dateOnly) && spansYears;

            // ---- Axis segments and disclosed breaks (:413-425) ----
            var gaps = times.Skip(1).Select((time, index) => new Gap { From = times[index], To = time, Length = time - times[index] }).ToList();
            var sortedGaps = gaps.Select(gap => gap.Length).ToList();
            Js.Sort(sortedGaps, (a, b) => a - b);
            var medianGap = sortedGaps.Count > 0 ? sortedGaps[(sortedGaps.Count - 1) / 2] : 0;
            if (tl.Obj("layout").Str("breaks") != "none")
            {
                candidates = gaps.Where(gap => gap.Length > 8 * medianGap && gap.Length > 0.1 * span).ToList();
                Js.Sort(candidates, (a, b) => b.Length - a.Length);
                candidates = candidates.Take(8).Select(gap =>
                {
                    var labelled = gap.Copy();
                    labelled.Label = $"≈ {ApproximateDuration(gap.Length)}";
                    labelled.Width = Math.Max(Layout.BreakW, Math.Ceiling(Utils.TextUnits(labelled.Label) * 10.5 * ADVANCE + 18));
                    return labelled;
                }).ToList();
            }
            axisX0 = Layout.Margin + laneLabelW;

            // ---- Lanes and event cards (:506-556) ----
            lanes = hasLanes
                ? lanesSource.Select(lane => (Id: lane.Str("id")!, Label: lane.Str("label") ?? "")).ToList()
                : [("__all", "")];
            foreach (var card in events)
            {
                card.Time = $"{ClockLabel(card.T, showSeconds, multiDay)}{(showOffsets ? $" {OffsetLabel(card.T)}" : "")}";
                card.PadLeft = Layout.CardAccent + 2;
                var padding = card.PadLeft + Layout.CardPadX;
                var disambiguated = showYear || showOffsets;
                var timeWidth = Utils.TextUnits(card.Time) * Layout.TimeFont * (disambiguated ? DISAMBIGUATED_TIME_ADVANCE : ADVANCE);
                var titleWidth = Utils.TextUnits(card.Title) * Layout.TitleFont * ADVANCE * 1.05;
                // `event.change` is truthy here (:547-548), so `unchanged` reserves the clearance too.
                var changed = card.Source["change"].Truthy();
                card.SourceBadgeInset = changed && (ctx.SourceEvidence.Obj("nodes").Arr(card.Id)?.Count ?? 0) > 0 ? SOURCE_BADGE_INSET : 0;
                var badgeClearance = changed ? card.SourceBadgeInset + CHANGE_BADGE_CLEARANCE : 0;
                // The title stays capped, but the timestamp and top-right badges must fit.
                var minimumTimeCardWidth = disambiguated ? timeWidth + padding + badgeClearance : 0;
                var naturalWidth = Math.Min(Layout.CardMaxW, Math.Max(titleWidth, timeWidth) + padding);
                card.Width = Math.Ceiling(Math.Max(naturalWidth, minimumTimeCardWidth));
                card.Lines = WrapTitle(card.Title, card.Width - padding);
                card.Height = CardChromeHeight + card.Lines.Count * Layout.TitleLine;
            }

            // ---- Lane frames and the change review (:564-573) ----
            var laneFrames = lanesSource.Select(lane =>
            {
                var frame = new JsonObject { ["id"] = lane["id"]?.DeepClone() };
                if (lane.ContainsKey("change")) frame["change"] = lane["change"]?.DeepClone();
                if (lane.ContainsKey("emphasis")) frame["emphasis"] = lane["emphasis"]?.DeepClone();
                frame["members"] = new JsonArray([.. events.Where(card => LaneOf(card) == lane.Str("id")).Select(card => (JsonNode?)card.Id)]);
                return frame;
            }).ToList();
            foreach (var frame in laneFrames) if (frame.Str("id") is { } frameId) laneFrameById[frameId] = frame;
            changeReview = ChangeMarks.ChangeReviewFor(events.Select(card => (JsonNode?)card.Source), frames: laneFrames);
            laneRowGap = changeReview.Active ? 12 : Layout.RowGap;
            laneStemGap = changeReview.Active ? 18 : Layout.StemGap;

            // ---- Legend (:576-586) ----
            var present = new JsSet<string>();
            foreach (var card in events) present.Add(KindOf(card));
            var resolved = Legend.ResolveLegend(meta.Obj("legend"),
                KIND_TONE.Select(entry => new LegendEntry(entry.Kind, ctx.Locale.Translate(locale, $"legend.timeline.{entry.Kind}"), Interactive: false)).ToList(),
                present);
            legendEntries = [.. resolved.Count > 1 ? resolved : [], .. ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale)];
            legendBaseHeight = legendEntries.Count > 0 ? 34 : 0;

            var placement = ChooseTimelinePlacement();
            axis = placement.Axis;
            (breaks, segments, scale, axisX1) = (axis.Breaks, axis.Segments, axis.Scale, axis.AxisX1);
            (cards, laneLayout, contentBottom, width, height) = (placement.Cards, placement.LaneLayout, placement.ContentBottom, placement.Width, placement.Height);
            if (automaticShowcase && !changeReview.Active)
            {
                foreach (var (laneId, _) in lanes)
                {
                    var members = cards.Where(card => LaneOf(card) == laneId).ToList();
                    if (members.Count <= MAX_STEM_LANE_SIZE) RouteTimelineStems(members, axisX0, axisX1);
                }
            }

            // Fixed-width timelines never depend on tick offsets for their header caption; validate them before scanning
            // ticks so huge spans fail immediately.
            if (!automaticShowcase) ValidateHeaderOverflow(MeasureHeader(false, breaks.Count));

            // Ticks fall on the display zone's wall clock (:796-809).
            foreach (var segment in segments)
            {
                var length = segment.End - segment.Start;
                if (length <= 0 || scale <= 0)
                {
                    ticks.Add(new Tick(segment.Start, segment.X0, null));
                    continue;
                }
                // Calendar dates tick on whole days only.
                var interval = TICKS.FirstOrDefault(candidate => (!dateOnly || candidate >= DAY) && candidate * scale >= Layout.MinTickPx, TICKS[^1]);
                var before = ticks.Count;
                foreach (var t in WallClockTicks(segment.Start, segment.End, interval)) ticks.Add(new Tick(t, axis.XOf(t), interval));
                // A segment too short for a regular tick still states where it starts.
                if (ticks.Count == before) ticks.Add(new Tick(segment.Start, segment.X0, interval));
            }
            tickSeconds = ticks.Any(tick => tick.Interval < MINUTE);
            if (automaticShowcase && timezone != "UTC")
            {
                var firstOffset = ZoneOffset(first);
                tickMixedOffsets = showOffsets || ticks.Any(tick => ZoneOffset(tick.T) != firstOffset);
            }
            // tickMixedOffsets is false off the automatic Showcase path, so this is the header measured above (:790-817).
            header = MeasureHeader(tickMixedOffsets, breaks.Count);
            if (automaticShowcase) ValidateHeaderOverflow(header);
        }

        // layoutAxis (:428-481).
        Axis LayoutAxis(double axisWidth)
        {
            // Reserve room for proportional time before accepting a break. If fixed-width labels would exhaust the authored
            // axis, leave shorter quiet periods on the linear scale instead of collapsing all distinct instants to one position.
            var axis = new Axis();
            var (breaks, segments) = (axis.Breaks, axis.Segments);
            var fixedWidth = Layout.EdgePad * 2 + SEGMENT_FLOOR;
            foreach (var gap in candidates)
            {
                var addedWidth = gap.Width + SEGMENT_FLOOR;
                if (fixedWidth + addedWidth + Layout.MinTickPx > axisWidth) continue;
                breaks.Add(gap.Copy());
                fixedWidth += addedWidth;
            }
            Js.Sort(breaks, (a, b) => a.From - b.From);

            {
                var start = first;
                foreach (var gap in breaks)
                {
                    segments.Add(new AxisSegment { Start = start, End = gap.From });
                    start = gap.To;
                }
                segments.Add(new AxisSegment { Start = start, End = last });
            }
            var linearTime = segments.Aggregate(0d, (sum, segment) => sum + (segment.End - segment.Start));
            var drawable = axisWidth - Layout.EdgePad * 2
                - breaks.Aggregate(0d, (sum, gap) => sum + gap.Width) - SEGMENT_FLOOR * segments.Count;
            axis.Scale = linearTime > 0 ? Math.Max(0, drawable) / linearTime : 0;
            {
                var x = axisX0 + Layout.EdgePad;
                var share = linearTime > 0 ? 0 : Math.Max(0, drawable) / segments.Count;
                for (var index = 0; index < segments.Count; index++)
                {
                    var segment = segments[index];
                    var inner = (segment.End - segment.Start) * axis.Scale + share;
                    segment.X0 = x + SEGMENT_FLOOR / 2 + (segment.End == segment.Start ? inner / 2 : 0);
                    segment.X1 = segment.End == segment.Start ? segment.X0 : segment.X0 + inner;
                    x += SEGMENT_FLOOR + inner;
                    if (index < breaks.Count)
                    {
                        breaks[index].X0 = x;
                        breaks[index].X1 = x + breaks[index].Width;
                        x += breaks[index].Width;
                    }
                }
            }
            axis.AxisX1 = axisX0 + axisWidth;
            return axis;
        }

        // placeTimeline (:588-651). Within a lane, cards sit on either side of the lane's time line and pack into rows outward
        // from it; ties go below the line.
        Placement PlaceTimeline(double axisWidth)
        {
            var axis = LayoutAxis(axisWidth);
            var membersByLane = lanes.ToDictionary(lane => lane.Id, _ => new List<Card>());   // lookup only
            var cards = events.Select(card =>
            {
                var x = axis.XOf(card.T);
                // Centre the card on its instant, clamped to the axis area.
                var left = Math.Min(Math.Max(x - card.Width / 2, axisX0 + 4), axis.AxisX1 - card.Width - 4);
                var placed = card.Placed(x, left);
                membersByLane[LaneOf(card)].Add(placed);
                return placed;
            }).ToList();
            var laneLayout = new List<LaneBox>();
            var y = Layout.Top + Layout.AxisH;
            foreach (var (laneId, laneLabel) in lanes)
            {
                var members = membersByLane[laneId];
                var above = (Ends: new List<double>(), Heights: new List<double>());
                var below = (Ends: new List<double>(), Heights: new List<double>());
                static int Fit((List<double> Ends, List<double> Heights) side, Card card)
                {
                    var index = side.Ends.FindIndex(end => card.Left >= end + CardGap);
                    return index == -1 ? side.Ends.Count : index;
                }
                static void SetAt(List<double> list, int index, double value)
                {
                    if (index == list.Count) list.Add(value);
                    else list[index] = value;
                }
                foreach (var card in members)
                {
                    var aboveRow = Fit(above, card);
                    var belowRow = Fit(below, card);
                    card.Side = aboveRow < belowRow ? "above" : "below";
                    card.Row = card.Side == "above" ? aboveRow : belowRow;
                    var side = card.Side == "above" ? above : below;
                    SetAt(side.Ends, card.Row, card.Left + card.Width);
                    SetAt(side.Heights, card.Row, Math.Max(card.Row < side.Heights.Count ? side.Heights[card.Row] : 0, card.Height));
                }
                if (automaticShowcase && !changeReview.Active && members.Count <= MAX_STEM_LANE_SIZE)
                {
                    ClearTimelineStems(members, axisX0, axis.AxisX1, CardGap);
                    // If a stem still needs to turn around a wrapped card, reserve a full stem gap beyond that card and put the
                    // bend halfway across the gap.
                    foreach (var outer in members)
                    {
                        if (outer.Row == 0) continue;
                        if (members.Find(card => card.Side == outer.Side && card.Row == outer.Row - 1
                            && card.Lines.Count > 1 && card.Left <= outer.X && outer.X <= card.Left + card.Width) is not { } inner) continue;
                        var heights = inner.Side == "above" ? above.Heights : below.Heights;
                        heights[inner.Row] = Math.Max(heights[inner.Row], inner.Height + laneStemGap - laneRowGap);
                        outer.StemEndGap = laneStemGap / 2;
                    }
                }
                double Extent(List<double> heights) =>
                    heights.Aggregate(0d, (sum, height) => sum + height + laneRowGap) - (heights.Count > 0 ? laneRowGap : 0);
                var aboveExtent = Extent(above.Heights);
                var lineY = y + Layout.LanePad + (aboveExtent != 0 && !double.IsNaN(aboveExtent) ? aboveExtent + laneStemGap : 10);
                List<double> Offsets(List<double> heights)
                {
                    var output = new List<double>();
                    var offset = laneStemGap;
                    foreach (var height in heights)
                    {
                        output.Add(offset);
                        offset = offset + height + laneRowGap;
                    }
                    return output;
                }
                var aboveOffset = Offsets(above.Heights);
                var belowOffset = Offsets(below.Heights);
                foreach (var card in members)
                {
                    card.LineY = lineY;
                    // Above the line a row is bottom-aligned to its edge nearest the line, below it top-aligned.
                    card.Top = card.Side == "above" ? lineY - aboveOffset[card.Row] - card.Height : lineY + belowOffset[card.Row];
                }
                var bottom = below.Heights.Count > 0 ? lineY + belowOffset[^1] + below.Heights[^1] : lineY + 10;
                var laneHeight = Math.Max(MinimumLaneHeight, bottom - y + Layout.LanePad);
                laneLayout.Add(new LaneBox(laneId, laneLabel, y, laneHeight, lineY));
                y += laneHeight + Layout.LaneGap;
            }

            var contentBottom = laneLayout[^1].Y + laneLayout[^1].Height;
            var width = Math.Ceiling(axis.AxisX1 + Layout.Margin);
            var legendWidth = width - Layout.Margin * 2;
            var footprint = Legend.LegendFootprint(legendEntries, legendWidth, LegendFont);
            var height = Math.Ceiling(contentBottom + Layout.Margin + legendBaseHeight + footprint.ExtraHeight);
            var legendFits = double.IsFinite(axis.Scale) && double.IsFinite(width) && double.IsFinite(height) && footprint.MinWidth <= legendWidth;
            return new Placement(axis, cards, laneLayout, contentBottom, width, height, legendFits);
        }

        // chooseTimelinePlacement (:696-737).
        Placement ChooseTimelinePlacement()
        {
            const double defaultWidth = 960;
            var authoredWidth = tl.Obj("layout").Num("width");
            var initial = PlaceTimeline(authoredWidth ?? defaultWidth);
            static bool Readable(Placement placement) =>
                DesktopReadability.MeetsDesktopReadabilityFloor(placement.Width, placement.Height, Layout.TitleFont, READER_MIN_TEXT);
            // With one break and one proportional interval, repeated instants can leave most of the canvas empty. Try one card
            // width per distinct time only for sparse lanes, where no stem needs to bypass another row.
            if (automaticShowcase && !changeReview.Active && times.Count == 3 && initial.Axis.Breaks.Count == 1
                && events.Count >= 2 * times.Count && events.Count <= MAX_STEM_LANE_SIZE
                && initial.Cards.All(card => card.Row == 0)
                && initial.Axis.Segments.Any(segment => segment.X1 - segment.X0 > initial.Width / 2))
            {
                var compact = PlaceTimeline(times.Count * Layout.CardMaxW);
                if (compact.Axis.Breaks.Count == initial.Axis.Breaks.Count && compact.LegendFits && compact.Height == initial.Height
                    && MeasureHeader(false, compact.Axis.Breaks.Count).HeaderRight + Layout.Margin <= compact.Width
                    && compact.Cards.Zip(initial.Cards).All(pair => pair.First.Side == pair.Second.Side && pair.First.Row == pair.Second.Row)
                    && Readable(compact)) return compact;
            }
            if (authoredWidth is not null || Readable(initial)) return initial;

            var canvasOverhead = Layout.Margin * 2 + laneLabelW;
            var maxLegacyCanvas = DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * Layout.TitleFont / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX;
            var legacyAxisWidth = Math.Min(defaultWidth - 1, Math.Floor(maxLegacyCanvas - canvasOverhead));
            static bool IsWide(Placement placement) => placement.Width / placement.Height >= DesktopReadability.DECLARED_WIDE_READER_RATIO;
            var initialIsWide = IsWide(initial);
            if (!initialIsWide && legacyAxisWidth < 420) return initial;

            var legendMinWidth = Legend.LegendFootprint(legendEntries, double.PositiveInfinity, LegendFont).MinWidth;
            var minAxisWidth = Math.Max(420, legendMinWidth - laneLabelW);

            if (initialIsWide)
            {
                // Above the legacy cap, layouts need both the wide aspect ratio and enough text at the wide Reader's viewport cap.
                var low = Math.Max(minAxisWidth, legacyAxisWidth + 1);
                var high = defaultWidth - 1;
                Placement? widestReadable = null;
                while (low <= high)
                {
                    var axisWidth = Math.Floor((low + high) / 2);
                    var candidate = PlaceTimeline(axisWidth);
                    if (!IsWide(candidate))
                    {
                        low = axisWidth + 1;
                    }
                    else if (Readable(candidate))
                    {
                        widestReadable = candidate;
                        low = axisWidth + 1;
                    }
                    else
                    {
                        high = axisWidth - 1;
                    }
                }
                if (widestReadable is not null) return widestReadable;
            }

            if (legacyAxisWidth >= minAxisWidth)
            {
                var candidate = PlaceTimeline(legacyAxisWidth);
                if (Readable(candidate)) return candidate;
            }
            return initial;
        }

        // minimumTimelineCanvasHeight (:653-694).
        double MinimumTimelineCanvasHeight(double maxAxisWidth)
        {
            var widestAxis = LayoutAxis(maxAxisWidth);
            // A narrower axis can select different breaks. Within each interval between possible breaks, bound the scale using
            // the most drawable space and least time any layout can leave uncompressed.
            var possibleBreaks = widestAxis.Breaks.Count > 0 ? candidates.ToList() : [];
            Js.Sort(possibleBreaks, (a, b) => a.From - b.From);
            var minimumLinearTime = span - possibleBreaks.Aggregate(0d, (sum, gap) => sum + gap.Length);
            var maxScale = minimumLinearTime > 0
                ? (maxAxisWidth - Layout.EdgePad * 2 - SEGMENT_FLOOR) / minimumLinearTime : 0;
            var minCardWidth = events.Aggregate(Layout.CardMaxW, (width, card) => Math.Min(width, card.Width));
            var rowSeparation = minCardWidth + CardGap;
            var windows = lanes.Select(_ => (Cards: new List<(double X, int Segment, double Height)>(), Left: 0, Height: 0d, MaxHeight: 0d)).ToArray();
            var windowOf = new Dictionary<string, int>(StringComparer.Ordinal);   // lookup only
            for (var index = lanes.Count - 1; index >= 0; index--) windowOf[lanes[index].Id] = index;
            var segment = 0;
            foreach (var card in events)
            {
                while (segment < possibleBreaks.Count && card.T >= possibleBreaks[segment].To) segment += 1;
                var x = possibleBreaks.Count > 0
                    ? (card.T - (segment > 0 ? possibleBreaks[segment - 1].To : first)) * maxScale : widestAxis.XOf(card.T);
                ref var window = ref windows[windowOf[LaneOf(card)]];
                var height = card.Height + laneRowGap;
                // Each card contains the interval of a minimum-width card clamped at the same instant. Clamping those
                // equal-width intervals only reduces their separation. Allow 0.02px for rounding at the widest and narrower widths.
                while (window.Left < window.Cards.Count)
                {
                    var left = window.Cards[window.Left];
                    if (left.Segment == segment && x - left.X + 0.02 < rowSeparation) break;
                    window.Height -= left.Height;
                    window.Left += 1;
                }
                window.Cards.Add((x, segment, height));
                window.Height += height;
                window.MaxHeight = Math.Max(window.MaxHeight, window.Height);
            }
            var total = Layout.Top + Layout.AxisH + Layout.Margin + legendBaseHeight + (lanes.Count - 1) * Layout.LaneGap;
            foreach (var (_, _, _, maxHeight) in windows)
            {
                // Each side of the line can save one row gap. An occupied lane always has two pads, one stem gap, and at
                // least 10px on the other side.
                var cardHeight = maxHeight - 2 * laneRowGap + 2 * Layout.LanePad + laneStemGap + 10;
                total += maxHeight != 0 && !double.IsNaN(maxHeight) ? Math.Max(MinimumLaneHeight, cardHeight) : MinimumLaneHeight;
            }
            return total;
        }

        // legendLayout's widthRepair (:823-861). It runs on every legend/label-too-wide; only its verified-repair probe needs
        // discoverFixes.
        LegendWidthRepair WidthRepair(LegendWidthOverflow overflow)
        {
            var axisWidth = Math.Max(480, Math.Ceiling(overflow.MinimumWidth - laneLabelW));
            var canvasOverhead = Layout.Margin * 2 + laneLabelW;
            var maxAxisWidth = Math.Max(480, Math.Floor(DesktopReadability.MaxWideReaderCanvasWidth(Layout.TitleFont) - canvasOverhead));
            double? readableWidth;
            int? probes = null;
            if (qualityProfile == "showcase")
            {
                var minimumCanvasHeight = MinimumTimelineCanvasHeight(maxAxisWidth);
                (readableWidth, var count) = Legend.FindReadableLegendAxisWidth(axisWidth, canvasOverhead, candidateWidth =>
                {
                    var candidate = PlaceTimeline(candidateWidth);
                    return ([candidate.Width, candidate.Height], candidate.LegendFits);
                }, Layout.TitleFont, READER_MIN_TEXT, minimumCanvasHeight);
                probes = count;
            }
            else readableWidth = PlaceTimeline(axisWidth).LegendFits ? axisWidth : null;
            var hasWidth = readableWidth is not null;
            var limitingEntry = hasWidth ? overflow.Entry : overflow.WidestEntry!;
            var translationKey = limitingEntry.Kind.StartsWith("change-", StringComparison.Ordinal)
                ? $"legend.change.{limitingEntry.Kind["change-".Length..]}" : $"legend.timeline.{limitingEntry.Kind}";
            var hasTranslation = meta.Obj("translations")?[translationKey] is JsonValue translated
                && translated.TryGetValue<string>(out var text) && text == limitingEntry.Label;
            var path = hasTranslation ? $"/meta/translations/{translationKey}" : "/layout/width";
            var evidence = new JsonObject { ["minimumLegendWidthPx"] = overflow.MinimumWidth, ["candidateAxisWidthPx"] = readableWidth ?? axisWidth };
            if (probes is { } probeCount) evidence["legendWidthProbes"] = probeCount;
            var subject = new JsonObject { ["path"] = path };
            List<string> fixes = hasWidth
                ? [$"Set /layout/width to {N(readableWidth!.Value)} if the time axis can grow. This fits every legend entry."]
                : hasTranslation ? [$"Shorten {path} while preserving its meaning. Widening the axis enough to fit the full legend would make event text too small."] : [];
            if (discoverFixes && hasWidth)
            {
                var changes = LayoutWidthChanges(readableWidth!.Value);
                // addVerifiedSceneRepair edits upstream's `result` in place: a carrier over the same subject, evidence and fixes.
                if (Probe(hasVisibleLegend: true).Verify(changes))
                    ReferenceRepair.AddVerifiedSceneRepair(tl, [new Diagnostic("", Severity.Error, "", subject, evidence, fixes, null)],
                        "optional-layout-width", changes, "If the time axis can grow, ");
            }
            return new LegendWidthRepair(limitingEntry, subject, evidence, fixes);
        }

        // validateHeaderOverflow (:748-786).
        void ValidateHeaderOverflow(Header headerToCheck)
        {
            if (qualityProfile != "showcase" || Math.Ceiling(headerToCheck.MinimumHeaderRight) <= width) return;
            var minimumHeaderRight = headerToCheck.MinimumHeaderRight;
            var headerRightPx = Math.Ceiling(headerToCheck.HeaderRight);
            var requiredWidth = headerRightPx + Layout.Margin;
            var candidateAxisWidth = Math.Max(480, Math.Ceiling(axisX1 - axisX0 + requiredWidth - width));
            var translationKeys = new List<string> { "timeline.axis", $"timeline.evidence.{meta.Str("evidence")}" };
            if (breaks.Count > 0) translationKeys.Add("timeline.compressed");
            var translations = meta.Obj("translations");
            var (unknownKeys, placeholderMismatches) = LocaleCatalog.ValidateTranslations(translations);
            var rejectedKeys = new HashSet<string>([.. unknownKeys, .. placeholderMismatches.Select(mismatch => mismatch.Key)], StringComparer.Ordinal);   // lookup only
            var usable = translationKeys.Where(candidate => translations.Str(candidate) is { Length: > 0 } && !rejectedKeys.Contains(candidate)).ToList();
            Js.Sort(usable, (a, b) => translations.Str(b)!.Length - translations.Str(a)!.Length);
            var key = usable.Count > 0 ? usable[0] : null;
            var path = key is not null ? $"/meta/translations/{key}" : tl.Obj("layout")?["width"] is not null ? "/layout/width" : "/meta";
            var message = $"The timeline header reaches at least x={N(Math.Ceiling(minimumHeaderRight))} beyond the {N(width)}px canvas.";
            var diag = new Diagnostic("timeline/header-overflow", Severity.Error, message,
                new JsonObject { ["diagramType"] = "timeline", ["path"] = path },
                new JsonObject
                {
                    ["minimumRenderedRightPx"] = Math.Ceiling(minimumHeaderRight), ["headerRightPx"] = headerRightPx, ["canvasWidthPx"] = width,
                    ["requiredCanvasWidthPx"] = requiredWidth, ["candidateAxisWidthPx"] = candidateAxisWidth,
                },
                key is not null
                    ? [$"Shorten {path} while preserving its meaning."]
                    : ["Widen /layout/width so the full header fits within the canvas while keeping event text readable."],
                null);
            // A verified width suggestion renders a candidate, including its day-by-day offset scan. Report the overflow
            // directly when that scan would be large.
            var daysToScan = segments.Aggregate(0.0, (sum, segment) => sum + (segment.End - segment.Start) / DAY);
            if (discoverFixes && daysToScan <= MAX_HEADER_REPAIR_DAYS && requiredWidth <= DesktopReadability.MaxWideReaderCanvasWidth(Layout.TitleFont))
            {
                var changes = LayoutWidthChanges(candidateAxisWidth);
                if (Probe(legendEntries.Count > 0).Verify(changes))
                {
                    diag.SupportedFixes.Clear();
                    diag.SupportedFixes.Add($"Set /layout/width to {N(candidateAxisWidth)} if the time axis can grow. This fits the full timeline header.");
                    ReferenceRepair.AddVerifiedSceneRepair(tl, [diag], "optional-layout-width", changes, "If the time axis can grow, ");
                }
            }
            throw ctx.Diagnostics.ThrowDiagnosticProblems("Timeline validation failed", [message],
                subject: new JsonObject { ["diagramType"] = "timeline" }, details: [diag]);
        }

        static double FloorMod(double a, double b) => a - Math.Floor(a / b) * b;

        string LaneOf(Card card) => hasLanes ? card.Lane! : "__all";
        static string KindOf(Card card) => card.Source.Str("kind") is { Length: > 0 } kind ? kind : "default";

        // ---- Input checks (:61-110) ---------------------------------------------------------
        // Date.parse normalizes some impossible dates (February 30 becomes March 2), so the authored calendar date is
        // checked independently of its UTC offset first.
        static bool ValidCalendarDate(string timestamp)
        {
            var parts = Js.SplitOnChar(timestamp.Length > 10 ? timestamp[..10] : timestamp, '-').Select(Js.ToNumber).ToList();
            double At(int i) => i < parts.Count ? parts[i] : double.NaN;   // a missing element is undefined: every comparison fails
            var (year, month, day) = (At(0), At(1), At(2));
            var leap = year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
            double[] days = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
            // days[month - 1] on a non-integer index is undefined, and `day <= undefined` is false.
            return month >= 1 && month <= 12 && day >= 1 && month == Math.Floor(month) && day <= days[(int)month - 1];
        }

        void ValidateInput(List<JsonObject> lanesSource)
        {
            var problems = new List<string>();
            var details = new List<Diagnostic>();
            void Fail(string code, string message, JsonObject subject, JsonObject evidence, string[] supportedFixes)
            {
                problems.Add(message);
                var full = new JsonObject { ["diagramType"] = "timeline" };
                foreach (var (key, value) in subject) full[key] = value?.DeepClone();
                details.Add(new Diagnostic(code, Severity.Error, message, full, evidence, [.. supportedFixes], null));
            }
            var eventList = Geometry.AsArray(tl["events"]).Select(node => (JsonObject)node!).ToList();
            if (dateOnly && meta.ContainsKey("timezone"))
            {
                Fail("timeline/date-only-timezone", "meta.timezone has no effect on a timeline of calendar dates.",
                    new JsonObject { ["path"] = "/meta/timezone" }, new JsonObject { ["timezone"] = meta["timezone"]?.DeepClone() },
                    ["Remove meta.timezone; calendar dates are drawn as whole days.", "Write every event as a date and time with an explicit offset to draw it in a time zone."]);
            }
            else if (!Js.IsIanaTimeZone(timezone))
            {
                Fail("timeline/invalid-timezone", $"meta.timezone \"{timezone}\" is not a recognised IANA time zone.",
                    new JsonObject { ["path"] = "/meta/timezone" }, new JsonObject { ["timezone"] = timezone },
                    ["Use an IANA zone such as \"UTC\", \"Europe/Berlin\", or \"Asia/Shanghai\"."]);
            }
            var mixed = eventList.FindIndex(ev => Js.IsDateOnly(ev.Str("at")!) != dateOnly);
            if (mixed != -1)
            {
                var (id, firstId) = (eventList[mixed].Str("id"), eventList[0].Str("id"));
                Fail("timeline/mixed-time-precision", dateOnly
                        ? $"Event \"{id}\" has a date and time, but event \"{firstId}\" has only a date; a timeline uses one form for every event."
                        : $"Event \"{id}\" has only a date, but event \"{firstId}\" has a date and time; a timeline uses one form for every event.",
                    new JsonObject { ["path"] = $"/events/{Js.Num(mixed)}/at", ["nodeId"] = id },
                    new JsonObject { ["at"] = eventList[mixed].Str("at"), ["first"] = eventList[0].Str("at") },
                    ["Write every event as a calendar date (YYYY-MM-DD).", "Write every event as a date and time with an explicit offset, e.g. \"2026-10-01T10:05:00+08:00\"."]);
            }
            var laneIds = new JsSet<string>();
            var duplicateLaneIds = new JsSet<string>();
            for (var index = 0; index < lanesSource.Count; index++)
            {
                var id = lanesSource[index].Str("id")!;
                if (laneIds.Has(id))
                {
                    duplicateLaneIds.Add(id);
                    Fail("timeline/duplicate-lane-id", $"Lane id \"{id}\" is declared twice.",
                        new JsonObject { ["path"] = $"/lanes/{Js.Num(index)}/id" }, new JsonObject { ["id"] = id },
                        ["Give every lane a unique id and update its event references."]);
                }
                laneIds.Add(id);
            }
            var findLaneCandidates = ReferenceCandidates.For([.. laneIds], ReferenceCandidates.ReferenceSceneSize(tl));
            var seen = new JsSet<string>();
            for (var index = 0; index < eventList.Count; index++)
            {
                var ev = eventList[index];
                var id = ev.Str("id")!;
                if (seen.Has(id))
                {
                    Fail("timeline/duplicate-id", $"Event id \"{id}\" is declared twice.", new JsonObject { ["path"] = $"/events/{Js.Num(index)}/id" },
                        new JsonObject { ["id"] = id }, ["Give every event a unique id."]);
                }
                seen.Add(id);
                var at = ev.Str("at")!;
                if (!ValidCalendarDate(at) || !double.IsFinite(Js.DateParse(at)))
                {
                    var date = Js.IsDateOnly(at);
                    Fail("timeline/invalid-timestamp", $"Event \"{id}\" timestamp \"{at}\" is not a valid {(date ? "calendar date" : "date and time")}.",
                        new JsonObject { ["path"] = $"/events/{Js.Num(index)}/at", ["nodeId"] = id }, new JsonObject { ["at"] = at },
                        [date ? "Use a real calendar date, e.g. \"2026-10-01\"." : "Use ISO 8601 with an explicit offset, e.g. \"2026-10-01T10:05:00+08:00\"."]);
                }
                var lane = ev.Str("lane");
                if (laneIds.Count > 0 && (lane is null || !laneIds.Has(lane)))
                {
                    var candidates = findLaneCandidates(lane).Where(candidate => !duplicateLaneIds.Has(candidate));
                    Fail("timeline/unknown-lane", lane is null
                            ? $"Event \"{id}\" has no lane, but the timeline declares lanes."
                            : $"Event \"{id}\" names lane \"{lane}\", which is not declared.",
                        new JsonObject { ["path"] = $"/events/{Js.Num(index)}/lane", ["nodeId"] = id },
                        new JsonObject
                        {
                            ["lane"] = lane, ["lanes"] = new JsonArray([.. laneIds.Select(laneId => (JsonNode?)laneId)]),
                            ["candidates"] = new JsonArray([.. candidates.Select(candidate => (JsonNode?)candidate)]),
                        },
                        ["Set lane to one of the declared lane ids.", "Declare the missing lane."]);
                }
            }
            if (problems.Count > 0)
            {
                // :259-281, one probe budget (verifyReference, :160) for the bundles and the single-lane repairs.
                var missingLanes = details.Where(detail => detail.Code == "timeline/unknown-lane").ToList();
                if (discoverFixes && missingLanes.Count > 0)
                {
                    var verifyReference = Probe();
                    var repeated = ReferenceRepair.AddReferenceBundles(tl, "lanes", missingLanes,
                        detail => new ReferenceRepair.ReferenceSite(detail.Evidence.Str("lane")), "lane", "verifiedLaneId",
                        (changes, mutate) => verifyReference.Verify(changes, mutate));
                    foreach (var diagnostic in missingLanes)
                    {
                        if (repeated.Contains(diagnostic)) continue;
                        var path = diagnostic.Path!;
                        var nodeId = diagnostic.Subject.Str("nodeId");
                        var index = (int)Js.ToNumber(path.Split('/')[2]);
                        List<string> candidates = [.. diagnostic.Evidence["candidates"].AsArrayOrEmpty().Select(id => id.Str0()!)];
                        if (!verifyReference.Verify(candidates, index, "lane")) continue;
                        var id = candidates[0];
                        diagnostic.Evidence["verifiedLaneId"] = id;
                        ReferenceRepair.AddVerifiedSceneRepair(tl, [diagnostic], "source-confirmed-reference",
                            [new RepairChange(eventList[index].ContainsKey("lane") ? "replace" : "add", path, id)],
                            $"If event {Js.Stringify(nodeId)} belongs to lane {Js.Stringify(id)} in the source timeline, ");
                    }
                }
                throw ctx.Diagnostics.ThrowDiagnosticProblems("Timeline validation failed", problems, "timeline/input",
                    new JsonObject { ["diagramType"] = "timeline" }, details);
            }
        }

        // ---- Time zone formatting (:113-133) ----------------------------------------------------
        Js.WallClock Wall(double ms) => Js.ZoneWall(timezone, ms);

        // Offset of the display zone at an instant, in ms (local wall clock - UTC): setUTCFullYear/setUTCHours on a zeroed Date,
        // so a year "0" or "99" is the literal year.
        double ZoneOffset(double ms)
        {
            var w = Wall(ms);
            var local = Js.DaysFromCivil((long)Js.ToNumber(w.Y), (int)Js.ToNumber(w.Mo), (int)Js.ToNumber(w.D)) * DAY
                + Js.ToNumber(w.H) * HOUR + Js.ToNumber(w.Mi) * MINUTE + Js.ToNumber(w.S) * 1000;
            return local - Math.Floor(ms / 1000) * 1000;
        }

        // offsetLabel (:302-315); `exactSeconds` is automaticShowcase at every call site.
        string OffsetLabel(double ms)
        {
            if (!automaticShowcase)
            {
                var minutes = Js.Round(ZoneOffset(ms) / MINUTE);
                var sign = minutes < 0 ? "-" : "+";
                var abs = Math.Abs(minutes);
                return $"UTC{sign}{Js.Num(Math.Floor(abs / 60)).PadLeft(2, '0')}:{Js.Num(abs % 60).PadLeft(2, '0')}";
            }
            else
            {
                var totalSeconds = Js.Round(ZoneOffset(ms) / 1000);
                var sign = totalSeconds < 0 ? "-" : "+";
                var minutes = Math.Floor(Math.Abs(totalSeconds) / 60);
                var seconds = Math.Abs(totalSeconds) % 60;
                return $"UTC{sign}{Js.Num(Math.Floor(minutes / 60)).PadLeft(2, '0')}:{Js.Num(minutes % 60).PadLeft(2, '0')}"
                    + (seconds != 0 ? $":{Js.Num(seconds).PadLeft(2, '0')}" : "");
            }
        }

        static readonly double[] RepeatedWallTimeHours = [-26, -24, -18, -12, -6, -3, -2, -1, 1, 2, 3, 6, 12, 18, 24, 26];

        bool IsRepeatedWallTime(double ms)
        {
            var actual = ZoneOffset(ms);
            return RepeatedWallTimeHours.Any(hours =>
            {
                var other = ZoneOffset(ms + hours * HOUR);
                // The second instant must map back to the same local wall clock.
                return other != actual && ZoneOffset(ms + actual - other) == other;
            });
        }

        bool RangeHasDifferentOffset(double start, double end, double offset, int probes)
        {
            for (var i = 1; i <= probes; i += 1)
                if (ZoneOffset(Js.Round(start + (end - start) * i / (probes + 1))) != offset) return true;
            return false;
        }

        // spanHasMixedOffsets (:342-358).
        bool SpanHasMixedOffsets()
        {
            var firstOffset = ZoneOffset(first);
            if (times.Any(time => time != first && ZoneOffset(time) != firstOffset)) return true;
            if (span == 0) return false;
            const double year = 366 * DAY;
            if (span <= year) return RangeHasDifferentOffset(first, last, firstOffset, 36);
            if (span <= 250 * year)
            {
                for (var probe = first + 90 * DAY; probe < last; probe += 90 * DAY)
                    if (ZoneOffset(probe) != firstOffset) return true;
            }
            // Sample a year near each endpoint so a multi-year stride cannot sample only the same season. Keep the entire
            // search independent of tick count.
            return RangeHasDifferentOffset(first, first + year, firstOffset, 12)
                || RangeHasDifferentOffset(last - year, last, firstOffset, 12)
                || RangeHasDifferentOffset(first, last, firstOffset, 12);
        }

        // dateLabel (:368-370): `y.replace(/\d+/, digits => digits.padStart(4, '0'))` pads the first digit run, so "-5" is "-0005".
        string DateLabel(Js.WallClock w) => showYear ? FullDate(w) : $"{w.Mo}-{w.D}";

        static string FullDate(Js.WallClock w)
        {
            var y = w.Y;
            var from = 0;
            while (from < y.Length && y[from] is not (>= '0' and <= '9')) from++;
            var to = from;
            while (to < y.Length && y[to] is >= '0' and <= '9') to++;
            return $"{y[..from]}{(to > from ? y[from..to].PadLeft(4, '0') : "")}{y[to..]}-{w.Mo}-{w.D}";
        }

        // `new Date(ms).getUTCMilliseconds()`: the non-negative remainder, so a pre-1970 -250 is .750 (:371-375).
        string ClockLabel(double ms, bool seconds, bool date)
        {
            var w = Wall(ms);
            if (dateOnly) return DateLabel(w);
            var fraction = FloorMod(Math.Truncate(ms), 1000);
            return $"{(date ? $"{DateLabel(w)} " : "")}{w.H}:{w.Mi}{(seconds ? $":{w.S}{(fraction != 0 ? $".{Js.Num(fraction).PadLeft(3, '0')}" : "")}" : "")}";
        }

        // Wall-clock ticks across every offset the segment sees (:261-276). Day probes only collect offsets; a candidate from one
        // offset's series is kept when the zone really has that offset there, so a repeated hour keeps both ticks and a skipped one none.
        List<double> WallClockTicks(double start, double end, double interval)
        {
            var offsets = new JsSet<double>();
            offsets.Add(ZoneOffset(start));
            offsets.Add(ZoneOffset(end));
            for (var probe = start + DAY; probe < end; probe += DAY) offsets.Add(ZoneOffset(probe));
            var candidates = new JsSet<double>();
            foreach (var offset in offsets)
            {
                var firstTick = Math.Ceiling((start + offset) / interval) * interval - offset;
                for (var t = firstTick; t <= end; t += interval)
                    if (offsets.Count == 1 || ZoneOffset(t) == offset) candidates.Add(t);
            }
            List<double> ticks = [.. candidates];
            Js.Sort(ticks, (left, right) => left - right);
            return ticks;
        }

        static string DurationLabel(double ms)
        {
            var parts = new List<string>();
            var rest = ms;
            foreach (var (unit, size) in UNITS)
            {
                var value = Math.Floor(rest / size);
                if (value != 0) parts.Add($"{Js.Num(value)} {unit}");
                rest -= value * size;
                if (parts.Count == 2) break;
            }
            return parts.Count > 0 ? string.Join(" ", parts) : "0 s";
        }

        // The visible break label is approximate (it carries ≈), so it rounds to the two most significant adjacent units.
        static string ApproximateDuration(double ms)
        {
            var index = Array.FindIndex(UNITS, unit => ms >= unit.Size);
            if (index == -1) return "0 s";
            var (major, majorSize) = UNITS[index];
            if (index == UNITS.Length - 1) return $"{Js.Num(Js.Round(ms / majorSize))} {major}";
            var (minor, minorSize) = UNITS[index + 1];
            var whole = Math.Floor(ms / majorSize);
            var rest = Js.Round((ms - whole * majorSize) / minorSize);
            if (rest * minorSize >= majorSize) { whole += 1; rest = 0; }
            return rest != 0 ? $"{Js.Num(whole)} {major} {Js.Num(rest)} {minor}" : $"{Js.Num(whole)} {major}";
        }

        // ---- wrapTitle (:542-563) -----------------------------------------------------------------
        static List<string> WrapTitle(string text, double maxWidth)
        {
            var limit = Math.Max(6, Math.Floor(maxWidth / (Layout.TitleFont * ADVANCE * 1.05)));
            if (Utils.TextUnits(text) <= limit) return [Js.Trim(text)];
            // Space-delimited titles pack left to right. Balance the whole title when a break can fall inside a run.
            var words = Js.SpacedWords(text);
            if (Js.HasCjk(text) || words.Any(word => Utils.TextUnits(Js.TrimEnd(word)) > limit))
                return [.. WrappedLines.IdentifierLines(text, limit, int.MaxValue).Select(Js.Trim).Where(line => line.Length > 0)];
            var lines = new List<string>();
            var current = "";
            foreach (var word in words)
            {
                if (Utils.TextUnits(Js.TrimEnd(current + word)) > limit)
                {
                    lines.Add(Js.TrimEnd(current));
                    current = "";
                }
                current += word;
            }
            if (current.Length > 0) lines.Add(Js.TrimEnd(current));
            return lines;
        }

        public JsonObject BuildLayoutReport() => new()
        {
            ["ok"] = true,
            ["diagram_type"] = "timeline",
            ["viewBox"] = new JsonArray(width, height),
            ["timezone"] = timezone,
            ["scalePxPerMinute"] = Js.Round(scale * MINUTE * 1000) / 1000,
            ["segments"] = new JsonArray([.. segments.Select(segment => (JsonNode?)new JsonObject
            {
                ["start"] = segment.Start, ["end"] = segment.End, ["x0"] = segment.X0, ["x1"] = segment.X1,
            })]),
            ["breaks"] = new JsonArray([.. breaks.Select(gap => (JsonNode?)new JsonObject
            {
                ["from"] = gap.From, ["to"] = gap.To, ["length"] = gap.Length, ["x0"] = gap.X0, ["x1"] = gap.X1,
            })]),
            ["ticks"] = new JsonArray([.. ticks.Select(tick => (JsonNode?)new JsonObject { ["t"] = tick.T, ["x"] = tick.X })]),
            ["lanes"] = new JsonArray([.. laneLayout.Select(lane => (JsonNode?)new JsonObject
            {
                ["id"] = lane.Id, ["y"] = lane.Y, ["height"] = lane.Height, ["lineY"] = lane.LineY,
            })]),
            ["events"] = new JsonArray([.. cards.Select(card => (JsonNode?)new JsonObject
            {
                ["id"] = card.Id, ["t"] = card.T, ["lane"] = LaneOf(card), ["x"] = card.X, ["left"] = card.Left, ["top"] = card.Top,
                ["width"] = card.Width, ["height"] = card.Height, ["row"] = card.Row,
            })]),
        };

        // ---- Rendering (:381-531) ------------------------------------------------------------------
        string RenderAxis()
        {
            const double top = Layout.Top;
            var bottom = contentBottom;
            const double lineY = top + Layout.AxisH - 10;
            // Tick labels never overprint each other or a break's duration label. On a multi-day axis a tick names its date
            // only when the date changes from the previous label.
            var taken = new List<(double A, double B)>();
            string? lastDate = null;
            var shown = new List<(Tick Tick, string Label)>();
            foreach (var tick in ticks)
            {
                var date = DateLabel(Wall(tick.T));
                var clock = ClockLabel(tick.T, tickSeconds, multiDay && date != lastDate);
                var label = tickMixedOffsets ? $"{clock} {OffsetLabel(tick.T)[3..]}" : clock;
                var half = Utils.TextUnits(label) * 10.5 * ADVANCE / 2 + 5;
                var box = (A: tick.X - half, B: tick.X + half);
                if (taken.Any(t => box.A < t.B && t.A < box.B)) continue;
                taken.Add(box);
                lastDate = date;
                shown.Add((tick, label));
            }
            var grid = string.Join("\n", shown.Select(s =>
                $"          <line x1=\"{N(s.Tick.X)}\" y1=\"{N(lineY)}\" x2=\"{N(s.Tick.X)}\" y2=\"{N(bottom)}\" class=\"tl-grid\" stroke-width=\"1\"/>\n"
                + $"          <line x1=\"{N(s.Tick.X)}\" y1=\"{N(lineY - 4)}\" x2=\"{N(s.Tick.X)}\" y2=\"{N(lineY)}\" class=\"tl-axis\" stroke-width=\"1\"/>\n"
                + $"          <text x=\"{N(s.Tick.X)}\" y=\"{N(lineY - 10)}\" class=\"t-muted tl-tick\" font-size=\"10.5\" text-anchor=\"middle\">{Utils.Esc(s.Label)}</text>"));
            var segmentLines = string.Join("\n", segments.Select((segment, index) =>
            {
                var from = index != 0 ? breaks[index - 1].X1 : axisX0 + 8;
                var to = index < breaks.Count ? breaks[index].X0 : axisX1 - 8;
                return $"          <line x1=\"{N(from)}\" y1=\"{N(lineY)}\" x2=\"{N(to)}\" y2=\"{N(lineY)}\" class=\"tl-axis\" stroke-width=\"1\"/>";
            }));
            var breakMarks = string.Join("\n", breaks.Select(gap =>
            {
                var mid = (gap.X0 + gap.X1) / 2;
                static string Zig(double x) => $"M {N(x - 2.5)} {N(lineY - 6)} L {N(x + 2.5)} {N(lineY + 6)}";
                var omitted = ctx.Locale.Translate(locale, "timeline.break", new Dictionary<string, string> { ["duration"] = DurationLabel(gap.Length) });   // lookup only
                return $"          <g data-timeline-break=\"\" data-break-ms=\"{N(gap.Length)}\" aria-label=\"{Utils.Esc(omitted)}\" role=\"img\">\n"
                    + $"            <rect x=\"{N(gap.X0 + 6)}\" y=\"{N(lineY)}\" width=\"{N(gap.Width - 12)}\" height=\"{N(bottom - lineY)}\" fill=\"url(#tl-break-hatch)\" class=\"tl-break-band\"/>\n"
                    + $"            <path d=\"{Zig(gap.X0 + 6)} {Zig(gap.X0 + 10)} {Zig(gap.X1 - 10)} {Zig(gap.X1 - 6)}\" class=\"tl-break-zig\" stroke-width=\"1.3\" stroke-linecap=\"round\" fill=\"none\"/>\n"
                    + $"            <rect x=\"{N(mid - gap.Width / 2 + 4)}\" y=\"{N(lineY - 41)}\" width=\"{N(gap.Width - 8)}\" height=\"17\" rx=\"8.5\" class=\"tl-break-chip\"/>\n"
                    + $"            <text x=\"{N(mid)}\" y=\"{N(lineY - 29)}\" class=\"t-muted\" font-size=\"10\" font-weight=\"700\" text-anchor=\"middle\">{Utils.Esc(gap.Label)}</text>\n"
                    + "          </g>";
            }));
            return $"{grid}\n{segmentLines}\n{breakMarks}";
        }

        // measureHeader (:959-976). Calendar dates have no clock or zone to state; the caption gives their range.
        Header MeasureHeader(bool mixedOffsets, int breakCount)
        {
            var evidence = ctx.Locale.Translate(locale, $"timeline.evidence.{meta.Str("evidence")}");
            var evidenceW = Math.Ceiling(Utils.TextUnits(evidence) * 10.5 * ADVANCE + 24);
            var date = multiDay ? "" : $" · {firstWall.Y}-{firstWall.Mo}-{firstWall.D}";
            var zone = dateOnly
                ? $"{FullDate(firstWall)}{(multiDay ? $" – {FullDate(lastWall)}" : "")}"
                : $"{timezone}{(timezone != "UTC" && !mixedOffsets ? $" ({OffsetLabel(first)})" : "")}{date}";
            var disclosure = breakCount > 0
                ? $" · {ctx.Locale.Translate(locale, "timeline.compressed", new Dictionary<string, string> { ["count"] = Js.Num(breakCount) })}"   // lookup only
                : "";
            var caption = $"{ctx.Locale.Translate(locale, "timeline.axis")}: {zone}{disclosure}";
            var tone = meta.Str("evidence") == "observed" ? "backend" : "messagebus";
            var captionX = Layout.Margin + evidenceW + 14;
            var minimumHeaderRight = captionX + TextFit.MinimumRenderedTextWidth(caption, 11.5);
            var headerRight = Math.Max(minimumHeaderRight, captionX + TextFit.ConservativeHeaderTextWidth(caption, 11.5));
            return new Header(evidence, evidenceW, caption, tone, captionX, minimumHeaderRight, headerRight);
        }

        string RenderHeader()
        {
            var evidenceKey = meta.Str("evidence");
            var (evidence, evidenceW, caption, tone, captionX, _, _) = header;
            return $"        <g data-timeline-evidence=\"{Utils.Esc(evidenceKey)}\">\n"
                + $"          <rect x=\"{N(Layout.Margin)}\" y=\"14\" width=\"{N(evidenceW)}\" height=\"22\" rx=\"11\" class=\"c-{tone}\" stroke-width=\"1\"/>\n"
                + $"          <circle cx=\"{N(Layout.Margin + 11)}\" cy=\"25\" r=\"3\" class=\"t-{tone}\"/>\n"
                + $"          <text x=\"{N(Layout.Margin + evidenceW / 2 + 5)}\" y=\"29\" class=\"t-{tone}\" font-size=\"10.5\" font-weight=\"700\" text-anchor=\"middle\">{Utils.Esc(evidence)}</text>\n"
                + "        </g>\n"
                + $"        <text data-timeline-axis-caption=\"\" x=\"{N(captionX)}\" y=\"29.5\" class=\"t-muted\" font-size=\"11.5\">{Utils.Esc(caption)}</text>";
        }

        // A declared lane is a frame (laneFrameById, :570); the synthetic "__all" lane is not.
        string RenderLanes() => string.Join("\n", laneLayout.Select((lane, index) =>
        {
            var frame = laneFrameById.GetValueOrDefault(lane.Id);
            var rect = new Rect(Layout.Margin - 8, lane.Y, axisX1 - Layout.Margin + 8, lane.Height);
            var frameAttrs = frame is not null ? $" data-graph-role=\"structural-frame\"{ChangeMarks.ChangeFrameAttrs(changeReview, frame)}" : "";
            var badgePos = lane.Label.Length > 0
                ? ChangeMarks.FrameChangeBadgePos(ChangeMarks.FrameTitleBox(Layout.Margin, lane.LineY + 4.5, 13, lane.Label),
                    maxRight: axisX0 - 2, fallback: ChangeMarks.NodeChangeBadgePos(rect, rx: 10))
                : ChangeMarks.NodeChangeBadgePos(rect, rx: 10);
            // `frame?.change` is truthy (:943): `unchanged` keeps the newline and indent before an empty badge.
            var badge = frame?["change"].Truthy() == true ? $"\n          {ChangeMarks.RenderChangeBadge(frame, badgePos.X, badgePos.Y)}" : "";
            return $"        <g data-timeline-lane=\"{Utils.Esc(lane.Id)}\">\n"
                + $"          <rect x=\"{N(rect.X)}\" y=\"{N(rect.Y)}\" width=\"{N(rect.Width)}\" height=\"{N(rect.Height)}\" rx=\"10\" class=\"tl-lane{(index % 2 != 0 ? " tl-lane-alt" : "")}\"{frameAttrs}/>\n"
                + $"          <line x1=\"{N(axisX0 + 8)}\" y1=\"{N(lane.LineY)}\" x2=\"{N(axisX1 - 8)}\" y2=\"{N(lane.LineY)}\" class=\"tl-lane-line\" stroke-width=\"1.5\" stroke-linecap=\"round\"/>\n"
                + $"          {(lane.Label.Length > 0 ? $"<text x=\"{N(Layout.Margin)}\" y=\"{N(lane.LineY + 4.5)}\"{(frame.Str("change") == "removed" ? " data-change=\"removed\"" : "")} class=\"t-primary\" font-size=\"13\" font-weight=\"700\">{Utils.Esc(lane.Label)}</text>" : "")}{badge}\n"
                + "        </g>";
        }));

        string RenderEvent(Card card, int order)
        {
            var tone = ToneOf(KindOf(card));
            var lane = laneLayout.FirstOrDefault(entry => entry.Id == LaneOf(card));
            // The Node index groups by the context before " › ", so the lane leads.
            var when = dateOnly ? FullDate(Wall(card.T)) : $"{ClockLabel(card.T, true, true)} {OffsetLabel(card.T)}";
            var context = string.Join(" › ", new[] { lane?.Label, when }.Where(part => !string.IsNullOrEmpty(part)));
            var passport = new JsonObject { ["kind"] = tone };
            if (card.Source["detail"] is { } detail) passport["sublabel"] = detail.DeepClone();
            passport["context"] = context;
            var textX = card.Left + card.PadLeft;
            var y = card.Top + 9 + 10;
            var time = $"<text x=\"{N(textX)}\" y=\"{N(y)}\" class=\"t-{tone} tl-time\" font-size=\"{N(Layout.TimeFont)}\" font-weight=\"600\">{Utils.Esc(card.Time)}</text>";
            y += 2;
            var title = new StringBuilder();
            foreach (var line in card.Lines)
            {
                y += Layout.TitleLine;
                title.Append($"<tspan x=\"{N(textX)}\" y=\"{N(y)}\">{Utils.Esc(line)}</tspan>");
            }
            // A tone accent down the card's leading edge carries the event kind.
            var accent = $"<line x1=\"{N(card.Left + 6)}\" y1=\"{N(card.Top + 7)}\" x2=\"{N(card.Left + 6)}\" y2=\"{N(card.Top + card.Height - 7)}\" class=\"tl-accent tl-accent-{tone}\" stroke-width=\"3\" stroke-linecap=\"round\"/>";
            // `card.change` is truthy (:969): `unchanged` keeps the newline and indent before an empty badge.
            var badgeAt = ChangeMarks.NodeChangeBadgePos(new Rect(card.Left, card.Top, card.Width, card.Height), rx: 7, rightInset: card.SourceBadgeInset);
            var badge = card.Source["change"].Truthy() ? $"\n          {ChangeMarks.RenderChangeBadge(card.Source, badgeAt.X, badgeAt.Y)}" : "";
            return $"        <g {SvgAttrs.FocusNodeAttrs(card.Id, card.Title, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, card.Source)} data-timeline-at=\"{Utils.Esc(card.At)}\" data-timeline-ms=\"{N(card.T)}\" data-timeline-x=\"{N(card.X)}\">\n"
                + $"          {SvgAttrs.FocusNodeTitle(card.Title, passport)}\n"
                + $"          <rect x=\"{N(card.Left)}\" y=\"{N(card.Top)}\" width=\"{N(card.Width)}\" height=\"{N(card.Height)}\" rx=\"7\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(card.Left)}\" y=\"{N(card.Top)}\" width=\"{N(card.Width)}\" height=\"{N(card.Height)}\" rx=\"7\" class=\"c-{tone} tl-card\"{SvgAttrs.AnimateAttr(meta, "node", order)} stroke-width=\"1\"/>\n"
                + $"          {accent}\n"
                + $"          {time}\n"
                + $"          <text data-node-label=\"\" class=\"t-primary\" font-size=\"{N(Layout.TitleFont)}\" font-weight=\"650\">{title}</text>\n"
                + $"          <circle cx=\"{N(card.X)}\" cy=\"{N(card.LineY)}\" r=\"4.75\" class=\"t-{tone}\"/>{badge}\n"
                + "        </g>";
        }

        static string LegendSwatch(LegendEntry entry) => ChangeMarks.RenderChangeLegendSwatch(entry) ??
            $"<circle cx=\"{N(entry.X + 6)}\" cy=\"{N(entry.Baseline - 4)}\" r=\"4.5\" class=\"t-{ToneOf(entry.Kind)} tl-dot\" stroke-width=\"2\"/>";

        public string RenderSvg()
        {
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(width)} {N(height)}\" {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"sweep\" data-timeline-ui=\"\" data-reader-fit=\"intrinsic-height\" data-reader-min-text=\"7.5\">\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "timeline")).Append('\n');
            sb.Append(Utils.RenderDefinitions(breaks.Count > 0
                ? "\n          <pattern id=\"tl-break-hatch\" width=\"6\" height=\"6\" patternUnits=\"userSpaceOnUse\" patternTransform=\"rotate(45)\"><line x1=\"0\" y1=\"0\" x2=\"0\" y2=\"6\" class=\"tl-hatch\" stroke-width=\"1\"/></pattern>"
                : "")).Append('\n');
            sb.Append("        <style>\n");
            sb.Append("          svg[data-timeline-ui] .tl-grid { stroke: var(--lane-stroke); stroke-dasharray: 2 4; opacity: .7; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-axis { stroke: var(--text-dim); }\n");
            sb.Append("          svg[data-timeline-ui] .tl-lane { fill: var(--lane-fill); stroke: none; opacity: .75; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-lane-alt { opacity: 0; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-lane-line { stroke: var(--lane-stroke); }\n");
            sb.Append("          svg[data-timeline-ui] .tl-stem { stroke: var(--text-dim); }\n");
            sb.Append("          svg[data-timeline-ui] .tl-card { fill-opacity: .55; stroke-opacity: .5; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-card.c-external { fill: var(--mask); stroke: var(--lane-stroke); stroke-opacity: 1; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-dot { stroke: var(--mask); }\n");
            sb.Append("          svg[data-timeline-ui] .tl-halo { fill: var(--mask); }\n");
            sb.Append("          svg[data-timeline-ui] .tl-break-band { opacity: .55; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-break-chip { fill: var(--mask); stroke: var(--lane-stroke); stroke-width: 1; }\n");
            sb.Append("          svg[data-timeline-ui] .tl-hatch { stroke: var(--lane-stroke); }\n");
            sb.Append("          svg[data-timeline-ui] .tl-break-zig { stroke: var(--text-dim); }\n");
            sb.Append(string.Join("\n", KIND_TONE.Select(entry =>
                $"          svg[data-timeline-ui] .tl-accent-{entry.Tone} {{ stroke: var(--{entry.Tone}-stroke); }}\n"
                + $"          svg[data-timeline-ui] .tl-stem-{entry.Tone} {{ stroke: color-mix(in srgb, var(--{entry.Tone}-stroke) 45%, var(--lane-stroke)); }}\n"
                + $"          svg[data-timeline-ui] .tl-pin-{entry.Tone} {{ fill: var(--{entry.Tone}-fill); stroke: color-mix(in srgb, var(--{entry.Tone}-stroke) 35%, transparent); stroke-width: 1; }}"))).Append('\n');
            // The change block (:1018-1025) continues the `.tl-tick` line.
            sb.Append("          svg[data-timeline-ui] .tl-tick, svg[data-timeline-ui] .tl-time { font-variant-numeric: tabular-nums; }");
            if (changeReview.Active)
            {
                sb.Append("\n          svg[data-timeline-ui] [data-node-id][data-change=\"added\"] > .tl-card { stroke: var(--backend-stroke); stroke-opacity: 1; stroke-width: 1.75; }");
                sb.Append("\n          svg[data-timeline-ui] [data-node-id][data-change=\"modified\"] > .tl-card { stroke: var(--cloud-stroke); stroke-opacity: 1; stroke-width: 1.75; }");
                sb.Append("\n          svg[data-timeline-ui] [data-node-id][data-change=\"removed\"] > .tl-card { stroke: var(--security-stroke); stroke-opacity: 1; stroke-width: 1.6; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }");
                sb.Append("\n          svg[data-timeline-ui] [data-timeline-lane] > .tl-lane[data-change=\"added\"] { opacity: 0.85; stroke: var(--backend-stroke); stroke-width: 1.25; }");
                sb.Append("\n          svg[data-timeline-ui] [data-timeline-lane] > .tl-lane[data-change=\"modified\"] { opacity: 0.85; stroke: var(--cloud-stroke); stroke-width: 1.25; }");
                sb.Append("\n          svg[data-timeline-ui] [data-timeline-lane] > .tl-lane[data-change=\"removed\"] { opacity: 0.62; stroke: var(--security-stroke); stroke-width: 1.4; stroke-dasharray: 0.1,3.4; stroke-linecap: round; }");
                sb.Append("\n          svg[data-timeline-ui] [data-timeline-lane] > .tl-lane[data-change-context=\"subdued\"]:not(.tl-lane-alt) { opacity: 0.36; }");
            }
            sb.Append('\n');
            sb.Append("          svg[data-timeline-ui] [data-node-id][data-emphasis] > .tl-card { stroke-opacity: 1; stroke-width: 2.4; }\n");
            sb.Append("        </style>\n");
            sb.Append('\n');
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append('\n');
            sb.Append(RenderHeader()).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Lanes -->\n");
            sb.Append(RenderLanes()).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Time axis (proportional within each segment; breaks are disclosed) -->\n");
            sb.Append(RenderAxis()).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Stems sit behind every card, so a stacked card is never crossed by\n");
            sb.Append("             another event's connector -->\n");
            sb.Append(string.Join("\n", cards.Select(card =>
            {
                var attrs = $"data-detail=\"context\" data-timeline-stem=\"{Utils.Esc(card.Id)}\"";
                var style = $"class=\"tl-stem tl-stem-{ToneOf(KindOf(card))}\" stroke-width=\"1\"";
                return card.Stem is { } stem
                    ? $"        <polyline {attrs} points=\"{string.Join(" ", stem.Select(point => $"{N(point.X)},{N(point.Y)}"))}\" {style} fill=\"none\"/>"
                    : $"        <line {attrs} x1=\"{N(card.X)}\" y1=\"{N(card.LineY)}\" x2=\"{N(card.X)}\" y2=\"{N(StemEndY(card))}\" {style}/>";
            }))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- One halo layer under every dot, so events seconds apart merge into\n");
            sb.Append("             one outlined capsule instead of cutting crescents into each other -->\n");
            sb.Append(string.Join("\n", cards.Select(card =>
                $"        <circle data-detail=\"context\" cx=\"{N(card.X)}\" cy=\"{N(card.LineY)}\" r=\"7.5\" class=\"tl-halo\"/>"))).Append('\n');
            sb.Append(string.Join("\n", cards.Select(card =>
                $"        <circle data-detail=\"context\" cx=\"{N(card.X)}\" cy=\"{N(card.LineY)}\" r=\"6.5\" class=\"tl-pin tl-pin-{ToneOf(KindOf(card))}\"/>"))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Events in time order -->\n");
            sb.Append(string.Join("\n", cards.Select(RenderEvent))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Legend -->\n");
            sb.Append(legendEntries.Count > 0
                ? Legend.RenderLegend(ctx, legendEntries, new LegendLayout(Layout.Margin, height - 16, width - Layout.Margin * 2, FontSize: LegendFont,
                    MinTitleY: contentBottom + 8, DiagramType: "timeline") { WidthRepair = WidthRepair }, LegendSwatch, locale)
                : "").Append('\n');
            sb.Append("      </svg>");
            return sb.ToString();
        }
    }
}
