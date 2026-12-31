using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// render-sequence.mjs. evaluateSequence's body becomes one Scene built per evaluation (the render, and every repair
// probe); validateSequence() runs before renderSvg() as upstream's does. `wrap`, `reflow` and reflow.mjs run only with
// ARCHIFY_AUTOMATIC_REFLOW=1 and are not ported.
public sealed class SequenceRenderer : IDiagramRenderer
{
    // renderSequence (render-sequence.mjs:2139-2217), always with discoverFixes (the CLI default).
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var result = Evaluate(ctx, discoverFixes: true);
        if (result.Error is null) return (result.Svg!, ctx.Diagram.Arr("cards"), new LayoutReport(LayoutReport.FromSvg(result.Svg!, "sequence")));
        DiscoverFixes(ctx, result);
        // evaluateSequence ran inside an isolated recording; the enriched diagnostics are recorded once, in `problems` order.
        throw ctx.Diagnostics.ThrowDiagnosticError(result.Error.Message, result.Error.Diagnostics);
    }

    // evaluateSequence's result (render-sequence.mjs:1964-1983): `svg` on success, `error` on failure; the failure fields
    // (proposeSchedule, layout, requiredHeight, …) are the Scene's.
    sealed record Evaluation(Scene Scene, string? Svg, ArchifyDiagnosticException? Error, bool HasVisibleLegend, string Legend)
    {
        public bool ExpectsVisibleLegend => Scene.LegendEntries.Count > 0;
        public string RenderUncheckedSvg() => Scene.RenderSvg(Legend);
    }

    // compileProbe's `{ renderSvg: () => svg, hasVisibleLegend }` (:2161-2165).
    sealed record Compiled(string Svg, bool HasVisibleLegend) : IRepairCompiled
    {
        public string RenderSvg() => Svg;
    }

    // evaluateSequence (render-sequence.mjs:36, :1963-1984).
    static Evaluation Evaluate(RenderContext ctx, bool discoverFixes, bool clearBars = true)
    {
        var scene = new Scene(ctx, discoverFixes, clearBars);
        try
        {
            return ctx.Diagnostics.WithIsolatedRecording(() =>
            {
                scene.ValidateSequence();
                var legend = scene.RenderLegend();
                return new Evaluation(scene, scene.RenderSvg(legend), null, Js.Trim(legend).Length > 0, legend);
            });
        }
        catch (ArchifyDiagnosticException error) when (error.Diagnostics.Count > 0)
        {
            // Keep the original schedule and diagnostics if an offset loses
            // clearance from another label, note or phase title.
            if (scene.AdjustedForBars) return Evaluate(ctx, discoverFixes, clearBars: false);
            // Measure visibility on the rejected layout without replacing its original diagnostics.
            var legend = scene.RenderLegend("hide");
            return new Evaluation(scene, null, error, Js.Trim(legend).Length > 0, legend);
        }
    }

    static readonly HashSet<string> VerticalProblems = new(StringComparer.Ordinal)   // lookup only
    {
        "sequence/message-spacing", "sequence/message-label-overlap", "sequence/note-overlap",
        "sequence/segment-message-border-run", "sequence/segment-label-overlap", "sequence/segment-title-overlap",
        "composition/label-route-clearance", "composition/container-border-run", "composition/ambiguous-corridor",
    };

    static string HtmlFor(RenderContext ctx, string svg) => ArchifyNet.RenderDiagramHtml(ctx, svg, Utils.RenderCards(ctx.Diagram["cards"] as JsonArray));

    // `diagnostic.supportedFixes = fixes`.
    static void SetFixes(Diagnostic diagnostic, IEnumerable<string> fixes)
    {
        var list = fixes.ToList();
        diagnostic.FixesOmitted = false;
        diagnostic.SupportedFixes.Clear();
        diagnostic.SupportedFixes.AddRange(list);
    }

    // renderSequence's discoverFixes branch (render-sequence.mjs:2156-2215).
    static void DiscoverFixes(RenderContext ctx, Evaluation result)
    {
        var sequence = ctx.Diagram;
        var diagnostics = result.Error!.Diagnostics;
        var qualityProfile = result.Scene.QualityProfile;
        static IRepairCompiled CompileProbe(RenderContext candidate)
        {
            var evaluated = Evaluate(candidate, discoverFixes: false);
            if (evaluated.Error is not null) throw evaluated.Error;
            return new Compiled(evaluated.Svg!, evaluated.HasVisibleLegend);
        }
        var verifyReference = ReferenceRepair.ReferenceProbe(sequence, "messages", CompileProbe,
            new ProbeOptions(ctx, qualityProfile) { HasVisibleLegend = result.HasVisibleLegend });
        var verifyHeightRepair = ReferenceRepair.ReferenceProbe(sequence, "messages", CompileProbe,
            new ProbeOptions(ctx, qualityProfile) { HasVisibleLegend = result.HasVisibleLegend || result.ExpectsVisibleLegend });
        AddReferenceRepairs(sequence, diagnostics, verifyReference);
        var canProbe = ReferenceRepair.CanProbeSceneRepairs(sequence, discoverFixes: true);
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Code != "sequence/segment-label-overlap" || diagnostic.SupportedFixes.Count == 0) continue;
            var path = diagnostic.Path ?? "undefined";
            var segmentIndex = (int)Js.ToNumber(path.Split('/')[2]);
            var candidates = result.Scene.SegmentClearCandidates.Get(path) ?? [];
            double? verified = null;
            if (canProbe)
            {
                foreach (var value in candidates)
                {
                    var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, sequence);
                    candidate["segments"]![segmentIndex]!["from"] = value;
                    var candidateCtx = ctx.ForCandidate(candidate);
                    var candidateResult = Evaluate(candidateCtx, discoverFixes: false);
                    if (candidateResult.Error is not null) continue;
                    if ((result.HasVisibleLegend || candidateResult.HasVisibleLegend) && !candidateResult.Svg!.Contains(" data-legend=\"\"", StringComparison.Ordinal)) continue;
                    if (!ReferenceRepair.RepairOutputIsClean(HtmlFor(candidateCtx, candidateResult.Svg!), qualityProfile)) continue;
                    verified = value;
                    break;
                }
            }
            SetFixes(diagnostic, verified is { } start ? [$"set {path} to {Js.Num(start)}"] : []);
        }
        var presentationRepaired = canProbe && AddPresentationRepair(sequence, diagnostics, result, verifyReference, verifyHeightRepair);
        if (!presentationRepaired)
        {
            ReferenceRepair.AddCardBackedLabelRepair(sequence, "participants",
                [.. diagnostics.Where(diagnostic => diagnostic.Code == "sequence/participant-label-overflow")], "participant",
                fits: (participant, diagnostic) => Utils.TextUnits(participant.Str("id")) * 6.8 <= (diagnostic.Evidence.Num("availableWidth") ?? double.NaN)
                    && TextFit.MinimumNodeTextWidth(participant.Str("id"), 8) <= TextFit.AvailableNodeTextWidth(
                        BrandMarks.BrandLabelFitWidth(ctx.Brands.BrandMarkFor(participant), diagnostic.Evidence.Num("participantWidth") ?? double.NaN)),
                verifyReference: verifyReference.Verify);
            presentationRepaired = canProbe && ReferenceRepair.AddCardBackedSublabelRepair(sequence, "participants", diagnostics, "participant",
                verifyReference.Verify, [.. diagnostics.Where(diagnostic => diagnostic.Code == "sequence/participant-sublabel-overflow")]);
        }
        var messages = sequence["messages"].AsArrayOrEmpty().ToList();
        var ids = new JsSet<string>();
        foreach (var participant in sequence["participants"].AsArrayOrEmpty()) ids.Add(participant.Str("id") ?? "\0undefined");
        bool Schedulable(JsonNode? message, int index)
        {
            var (from, to, y) = (message.Str("from"), message.Str("to"), message.Num("y"));
            return from is not null && to is not null && ids.Has(from) && ids.Has(to) && from != to && y is { } value && double.IsFinite(value)
                && (index == 0 || messages[index - 1].Num("y") <= value);
        }
        if (!presentationRepaired && messages.Count > 0 && messages.Count <= 64
            && messages.Select(Schedulable).All(ok => ok)
            && diagnostics.All(diagnostic => VerticalProblems.Contains(diagnostic.Code)))
        {
            AddVerifiedSchedule(ctx, diagnostics, result, qualityProfile);
        }
    }

    // addPresentationRepair (render-sequence.mjs:2219-2268).
    static bool AddPresentationRepair(JsonObject sequence, IReadOnlyList<Diagnostic> diagnostics, Evaluation result,
        ReferenceProbe verifyReference, ReferenceProbe verifyHeightRepair)
    {
        bool TryRepair(List<Diagnostic> affected, string kind, IReadOnlyList<RepairChange> changes, string condition, ReferenceProbe? probe = null)
        {
            if (!(probe ?? verifyReference).Verify(changes)) return false;
            ReferenceRepair.AddVerifiedSceneRepair(sequence, diagnostics, kind, changes, condition, affected);
            return true;
        }

        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
        var heightProblems = errors.Where(diagnostic =>
            (diagnostic.Code == "sequence/self-message-timeline" && diagnostic.Evidence.ContainsKey("requiredViewBoxHeight"))
            || diagnostic.Code is "sequence/timeline-height" or "sequence/note-canvas-limit" or "legend/vertical-overflow").ToList();
        var meta = sequence.Obj("meta");
        var viewBox = meta?["viewBox"] as JsonArray;
        if (viewBox is not null)
        {
            var widthProblems = errors.Where(diagnostic => diagnostic.Code == "sequence/participant-canvas-width").ToList();
            var rightLabelProblems = errors.Where(diagnostic => diagnostic.Code == "composition/label-canvas-containment"
                && diagnostic.Evidence.Obj("overflowPx") is { } overflowPx && overflowPx.Num("right") > 0 && overflowPx.Count == 1).ToList();
            if (widthProblems.Count > 0 && (widthProblems.Count == errors.Count
                || (meta.Str("column_fit") == "fixed" && widthProblems.Count + rightLabelProblems.Count == errors.Count)))
            {
                var width = NumberOf(viewBox[0]);
                var height = NumberOf(viewBox[1]);
                var requiredWidth = Math.Ceiling(Js.MaxOf(
                    widthProblems.Select(diagnostic => diagnostic.Evidence.Num("requiredViewBoxWidthPx") ?? double.NaN)
                        .Concat(rightLabelProblems.Select(diagnostic => width + (diagnostic.Evidence.Obj("overflowPx").Num("right") ?? double.NaN)))));
                var widths = new JsSet<double>();
                widths.Add(requiredWidth);
                if (DesktopReadability.PredictedFixedWidthOverflow(requiredWidth, height) is not null)
                    widths.Add(Math.Ceiling(height * DesktopReadability.DECLARED_WIDE_READER_RATIO));
                foreach (var nextWidth in widths)
                {
                    if (nextWidth <= width) continue;
                    IReadOnlyList<RepairChange> changes = [RepairChange.Replace("/meta/viewBox", new JsonArray(nextWidth, viewBox[1]?.DeepClone()))];
                    if (TryRepair(widthProblems, "optional-viewbox-width", changes,
                        "If the authored canvas width is flexible, ", verifyHeightRepair)) return true;
                }
            }
        }
        if (viewBox is not null && result.Scene.RequiredHeight > (NumberOf(viewBox[1])) && heightProblems.Count > 0
            && heightProblems.Count == errors.Count
            && (result.Scene.ExceedsTimelineHeight || heightProblems.Any(diagnostic => diagnostic.Code == "legend/vertical-overflow")))
        {
            IReadOnlyList<RepairChange> changes = [RepairChange.Replace("/meta/viewBox", new JsonArray(viewBox[0]?.DeepClone(), result.Scene.RequiredHeight))];
            if (TryRepair(heightProblems, "optional-viewbox-height", changes,
                "If the authored canvas height is flexible, ", verifyHeightRepair)) return true;
        }

        var overflow = errors.Where(diagnostic =>
            diagnostic.Code is "sequence/participant-label-overflow" or "sequence/participant-sublabel-overflow").ToList();
        return meta.Str("column_fit") == "fixed" && overflow.Count > 0
            && TryRepair(overflow, "optional-column-fit",
                [RepairChange.Replace("/meta/column_fit", "spread")], "If the authored column fit is flexible, ");
    }

    // addReferenceRepairs (render-sequence.mjs:2270-2322).
    static void AddReferenceRepairs(JsonObject sequence, IReadOnlyList<Diagnostic> diagnostics, ReferenceProbe verifyReference)
    {
        if (!diagnostics.Any(diagnostic => diagnostic.Code is "sequence/unknown-endpoint" or "sequence/unknown-activation-participant")) return;
        var (ids, repairSearchSkipped) = ReferenceRepair.EndpointReferenceSearch(sequence, "participants");
        static ReferenceRepair.ReferenceSite Reference(Diagnostic diagnostic) => diagnostic.Code switch
        {
            "sequence/unknown-endpoint" => new(diagnostic.Evidence.Str("unknownNodeId"), VerifiedEvidence: id => new JsonObject { ["verifiedNodeId"] = id }),
            "sequence/unknown-activation-participant" => new(diagnostic.Evidence.Str("unknownParticipantId")),
            _ => new(null),
        };
        var skipVerify = ReferenceRepair.GroupedReferenceDiagnostics(diagnostics, Reference);

        var participantOrder = new JsMap<string, int>();
        for (var index = 0; index < ids.Count; index++) participantOrder.Set(ids[index], index);
        ReferenceRepair.AddEndpointReferenceRepairs(diagnostics, "sequence", ids, repairSearchSkipped, verifyReference.Verify,
            rank: (eligible, _, _, otherId) =>
            {
                var anchor = otherId is not null && participantOrder.Has(otherId) ? participantOrder.Get(otherId) : 0;
                var sorted = eligible.ToList();
                Js.Sort(sorted, (a, b) => Math.Abs(participantOrder.Get(a) - anchor) - Math.Abs(participantOrder.Get(b) - anchor));
                return sorted;
            },
            skipVerify: skipVerify);
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Code != "sequence/unknown-activation-participant") continue;
            var path = diagnostic.Path ?? "undefined";
            var evidence = diagnostic.Evidence;
            diagnostic.DefaultFixes("Check the source for the intended participant before replacing this activation reference.");
            if (repairSearchSkipped is not null)
            {
                evidence["repairSearchSkipped"] = repairSearchSkipped;
                continue;
            }
            var index = (int)Js.ToNumber(path.Split('/')[2]);
            var unknown = evidence.Str("unknownParticipantId");
            var candidates = ids.Where(id => unknown is not null && ReferenceCandidates.OneEditAway(unknown, id)).ToList();
            evidence["candidates"] = new JsonArray([.. candidates.Select(id => (JsonNode?)id)]);
            if (candidates.Count > 1)
            {
                SetFixes(diagnostic, [$"Check the source to distinguish the declared ids {string.Join(", ", candidates.Select(id => Js.Stringify(id)))}."]);
                continue;
            }
            if (candidates.Count == 1 && !skipVerify.Contains(diagnostic)
                && verifyReference.Verify(candidates[0], (candidate, value) => { candidate["activations"]![index]!["participant"] = value; return true; }))
            {
                var id = candidates[0];
                evidence["verifiedParticipantId"] = id;
                SetFixes(diagnostic, [$"if {Js.Stringify(id)} is the intended participant in the source, set {path} to {Js.Stringify(id)}"]);
            }
        }
        ReferenceRepair.AddReferenceBundles(sequence, "participants", diagnostics, Reference, "participant", "verifiedParticipantId",
            (changes, mutate) => verifyReference.Verify(changes, mutate),
            // Correct misspellings without changing an inter-participant message into a loop.
            valid: (candidate, edits) => edits.All(edit =>
            {
                var parts = edit.Path.Split('/');
                if (parts[1] != "messages") return true;
                var index = (int)Js.ToNumber(parts[2]);
                return !IsSelf(candidate["messages"]![index]!.AsObject()) || IsSelf(sequence["messages"]![index]!.AsObject());
            }));
    }

    static bool IsSelf(JsonObject message) => message.Str("from") == message.Str("to");

    // groupScheduleRows (render-sequence.mjs:1990-2010).
    static List<List<int>>? GroupScheduleRows(List<JsonObject> messages, Func<JsonObject, JsonObject, bool> canShareRow)
    {
        var rows = new List<List<int>>();
        var sameTime = new List<List<int>>();
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            // `message.y !== messages[index - 1]?.y`
            if (index == 0 || Y(message) != Y(messages[index - 1])) sameTime = [];
            var matches = sameTime.Where(row => row.Any(i => canShareRow(messages[i], message))).ToList();
            if (matches.Count == 0)
            {
                var newRow = new List<int> { index };
                sameTime.Add(newRow);
                rows.Add(newRow);
            }
            else
            {
                var row = matches[0];
                // Sharing a row is transitive. If one pair must share a row while
                // another pair on that row collides, no edit can preserve both.
                // Rejoining an earlier row would reverse the order of intervening messages.
                if (matches.Count > 1 || row != sameTime[^1] || row.Any(i => !canShareRow(messages[i], message))) return null;
                row.Add(index);
            }
        }
        return rows;
    }

    // minimumRowGap (:2012).
    static double MinimumRowGap(double originalGap, double rowGap) => originalGap <= 0 ? 0 : Math.Min(originalGap, rowGap);

    // noteSideOfBoundary (:2016).
    static int NoteSideOfBoundary(Rect note, double boundary)
    {
        if (note.Y + note.Height <= boundary) return -1;
        if (note.Y >= boundary) return 1;
        return 0;
    }

    const double SEGMENT_CLEARANCE = 4;

    // Both endpoints belong to the phase.
    static bool MessageBeforeEdge(double y, string edge, double border) => edge == "to" ? y <= border : y < border;

    static (bool Above, double Value) ClearSegmentEdge(double y, string edge, double border, double? endY = null)
    {
        var above = MessageBeforeEdge(y, edge, border);
        return (above, above ? (endY ?? y) + SEGMENT_CLEARANCE : y - SEGMENT_CLEARANCE);
    }

    static bool PreservesNoteSide(Rect note, double border, Rect movedNote, double movedBorder)
    {
        var side = NoteSideOfBoundary(note, border);
        return side == 0 || side == NoteSideOfBoundary(movedNote, movedBorder);
    }

    static int RegionOrder(JsonObject region, double y) => y < (region.Num("from") ?? double.NaN) ? -1 : y > (region.Num("to") ?? double.NaN) ? 1 : 0;

    // preservesMessageRegions (:2043)
    static bool PreservesMessageRegions(JsonObject sequence, JsonObject message, JsonObject moved, Rect? note, Rect? movedNote, JsonObject candidate)
    {
        foreach (var collection in (string[])["segments", "activations"])
        {
            var originals = Objects(sequence[collection]);
            for (var index = 0; index < originals.Count; index++)
            {
                var region = candidate[collection]![index]!.AsObject();
                if (RegionOrder(originals[index], Y(message)) != RegionOrder(region, Y(moved))) return false;
                if (collection != "segments" || note is not { } ownNote) continue;
                foreach (var edge in (string[])["from", "to"])
                    if (!PreservesNoteSide(ownNote, originals[index].Num(edge) ?? double.NaN, movedNote!.Value, region.Num(edge) ?? double.NaN)) return false;
            }
        }
        return true;
    }

    sealed class BoundaryRange
    {
        public double Min = double.NegativeInfinity, Max = double.PositiveInfinity, Y;
    }

    // mapScheduleBoundaries (render-sequence.mjs:2057-2131).
    static JsMap<double, BoundaryRange>? MapScheduleBoundaries(JsonObject sequence, List<double> ys, List<double> newY, List<Rect?> notes, bool showcase,
        List<Rect?>? originalNotes)
    {
        var boundaries = new JsMap<double, BoundaryRange>();
        foreach (var collection in (string[])["segments", "activations"])
        {
            var clearance = showcase && collection == "segments" ? SEGMENT_CLEARANCE : 0;
            foreach (var region in sequence[collection].AsArrayOrEmpty())
            {
                foreach (var side in (string[])["from", "to"])
                {
                    var original = region.Num(side) ?? double.NaN;
                    if (!boundaries.Has(original)) boundaries.Set(original, new BoundaryRange());
                    var range = boundaries.Get(original)!;
                    for (var i = 0; i < ys.Count; i++)
                    {
                        var y = ys[i];
                        // Keep excluded messages strictly outside, allowing for authored subpixel gaps.
                        var beforeBoundary = MessageBeforeEdge(y, side, original);
                        var included = side == "to" ? beforeBoundary : !beforeBoundary;
                        var gap = clearance != 0 ? clearance : included ? 0 : Math.Min(1, Math.Abs(original - y));
                        if (beforeBoundary) range.Min = Math.Max(range.Min, newY[i] + gap);
                        else range.Max = Math.Min(range.Max, newY[i] - gap);
                        if (collection != "segments" || notes[i] is not { } note) continue;
                        // A different canvas can change the line count. Determine membership
                        // on the authored canvas and reserve space for the new line breaks.
                        var noteSide = originalNotes is not null
                            ? NoteSideOfBoundary(originalNotes[i]!.Value, original)
                            : NoteSideOfBoundary(note, original - y);
                        if (noteSide < 0) range.Min = Math.Max(range.Min, newY[i] + note.Y + note.Height);
                        if (noteSide > 0) range.Max = Math.Min(range.Max, newY[i] + note.Y);
                    }
                }
            }
        }
        var ordered = boundaries.Entries.ToList();
        Js.Sort(ordered, (a, b) => a.Key - b.Key);
        // When reflowing onto a flexible canvas, keep a visible gap between
        // phases instead of squeezing the two borders onto adjacent pixels.
        var separation = originalNotes is not null ? 2 * SEGMENT_CLEARANCE : 1;
        var steps = ordered.Select((entry, i) => i == 0 ? 1 : Math.Min(separation, entry.Key - ordered[i - 1].Key)).ToList();
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            var range = ordered[i].Value;
            if (i + 1 < ordered.Count) range.Max = Math.Min(range.Max, ordered[i + 1].Value.Max - steps[i + 1]);
            if (range.Min > range.Max) return null;
        }
        var lastY = ys[^1];
        var firstTailIndex = ordered.FindIndex(entry => entry.Key > lastY);
        var lower = double.NegativeInfinity;
        var headLength = firstTailIndex < 0 ? ordered.Count : firstTailIndex;
        for (var i = 0; i < headLength; i++)
        {
            var (original, range) = (ordered[i].Key, ordered[i].Value);
            var right = ys.FindIndex(y => y > original);
            var shift = right == 0 ? newY[0] - ys[0] : newY[^1] - lastY;
            if (right > 0)
            {
                var left = right - 1;
                var leftShift = newY[left] - ys[left];
                var rightShift = newY[right] - ys[right];
                shift = leftShift + (rightShift - leftShift) * (original - ys[left]) / (ys[right] - ys[left]);
            }
            var y = shift == 0 && original >= lower + steps[i] && original >= range.Min && original <= range.Max
                ? original : Math.Max(Math.Max(lower + steps[i], range.Min), Math.Min(range.Max, Js.Round(original + shift)));
            if (y <= lower || y > range.Max) return null;
            range.Y = lower = y;
        }
        if (firstTailIndex >= 0)
        {
            // Use existing slack first, then shift the entire tail to preserve its intervals.
            var tail = ordered.Skip(firstTailIndex).ToList();
            var first = tail[0].Key;
            var tailShift = first > lower ? 0 : lower + steps[firstTailIndex] - first;
            foreach (var (original, range) in tail) tailShift = Math.Max(tailShift, range.Min - original);
            foreach (var (original, range) in tail)
            {
                var y = original + tailShift;
                if (y <= lower || y > range.Max) return null;
                range.Y = lower = y;
            }
        }
        return boundaries;
    }

    // addVerifiedSchedule (render-sequence.mjs:2324-2453).
    static void AddVerifiedSchedule(RenderContext ctx, IReadOnlyList<Diagnostic> diagnostics, Evaluation result, string? qualityProfile)
    {
        var sequence = ctx.Diagram;
        var scene = result.Scene;
        var messages = Objects(sequence["messages"]);
        var rows = GroupScheduleRows(messages, scene.CanShareScheduleRow);
        var segments = sequence["segments"].AsArrayOrEmpty().ToList();
        var originalNotes = segments.Count > 0 ? scene.GetNoteRects() : [];
        JsSet<string>? originalNoteBorderKeys = null;
        static string NoteBorderKey(JsonNode? border) =>
            $"{border.Obj("subject").Str("path") ?? "undefined"}:{border.Obj("evidence").Obj("segment").Str("path") ?? "undefined"}";
        static JsonObject CheckArtifact(RenderContext diagramCtx, string svg) => ArtifactChecker.Check(HtmlFor(diagramCtx, svg));

        (bool Ok, bool HeightLimited) Verify(JsonObject candidate)
        {
            var candidateMessages = Objects(candidate["messages"]);
            for (var i = 1; i < candidateMessages.Count; i++)
            {
                var gap = Y(candidateMessages[i]) - Y(candidateMessages[i - 1]);
                if (gap < 0 || (gap == 0 && Y(messages[i - 1]) < Y(messages[i]))) return default;
            }
            var candidateCtx = ctx.ForCandidate(candidate);
            var evaluated = Evaluate(candidateCtx, discoverFixes: false);
            if (result.HasVisibleLegend && !evaluated.HasVisibleLegend) return (false, true);
            if (evaluated.Svg is null)
            {
                return (false, evaluated.Scene.ExceedsTimelineHeight
                    || evaluated.Error!.Diagnostics.Any(diagnostic => diagnostic.Code == "legend/vertical-overflow"));
            }
            foreach (var collection in (string[])["segments", "activations"])
            {
                var originals = Objects(sequence[collection]);
                for (var index = 0; index < originals.Count; index++)
                {
                    var original = originals[index];
                    var moved = candidate[collection]![index]!.AsObject();
                    var (from, to) = (moved.Num("from") ?? double.NaN, moved.Num("to") ?? double.NaN);
                    // Some authored frames extend past the lifelines. Keep repairs within
                    // the canvas and protect each edge that was inside the timeline.
                    if (from < 0 || ((original.Num("from") ?? double.NaN) >= Scene.LifelineTop && from < Scene.LifelineTop)) return default;
                    if (to > evaluated.Scene.ViewBox[1] || ((original.Num("to") ?? double.NaN) <= scene.LifelineBottom && to > evaluated.Scene.LifelineBottom))
                        return (false, true);
                }
            }
            if (segments.Where((_, i) => scene.HitsNewHeader(i, evaluated.Scene.SegmentLabelAt(i))).Any()) return default;
            var candidateNotes = segments.Count > 0 ? evaluated.Scene.GetNoteRects() : [];
            if (messages.Where((message, i) => !PreservesMessageRegions(sequence, message, candidateMessages[i],
                originalNotes.ElementAtOrDefault(i), candidateNotes.ElementAtOrDefault(i), candidate)).Any()) return default;
            var checkedReport = CheckArtifact(candidateCtx, evaluated.Svg);
            var composition = checkedReport.Obj("composition");
            if (!checkedReport["ok"].Truthy() || composition.Arr("issues").AsArrayOrEmpty().Any()) return default;
            var noteBorders = composition.Arr("sequenceNoteBorders").AsArrayOrEmpty().ToList();
            if (noteBorders.Count > 0)
            {
                // Compare the same artifact measurements even when the original failed layout validation.
                if (originalNoteBorderKeys is null)
                {
                    originalNoteBorderKeys = new JsSet<string>();
                    foreach (var border in CheckArtifact(ctx, result.RenderUncheckedSvg()).Obj("composition").Arr("sequenceNoteBorders").AsArrayOrEmpty())
                        originalNoteBorderKeys.Add(NoteBorderKey(border));
                }
                if (noteBorders.Any(border => !originalNoteBorderKeys.Has(NoteBorderKey(border)))) return default;
            }
            return (true, false);
        }

        JsonObject WithMessageY(int index, double y)
        {
            var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, sequence);
            if (candidate["messages"] is JsonArray list && index < list.Count) list[index]!["y"] = y;
            return candidate;
        }

        const double preferredRowGap = 8;
        var verifiedSingleEdit = false;
        var checkedFixes = new Dictionary<string, bool>(StringComparer.Ordinal);   // lookup only
        foreach (var diagnostic in diagnostics)
        {
            var kept = diagnostic.SupportedFixes.Where(fix =>
            {
                var edit = SetMessageY().Match(fix);
                if (!edit.Success) return true;
                if (!checkedFixes.ContainsKey(fix))
                {
                    var index = Js.ToNumber(edit.Groups[1].Value);
                    var y = Js.ToNumber(edit.Groups[2].Value);
                    var editedYs = messages.Select((message, i) => i == index ? y : Y(message)).ToList();
                    var keepsOrder = rows is not null && rows.All(row => row.All(i => editedYs[i] == editedYs[row[0]]))
                        && editedYs.Select((value, i) => i == 0
                            || value - editedYs[i - 1] >= MinimumRowGap(Y(messages[i]) - Y(messages[i - 1]), preferredRowGap)).All(ok => ok);
                    checkedFixes[fix] = keepsOrder && Verify(WithMessageY((int)index, y)).Ok;
                }
                var verified = checkedFixes[fix];
                verifiedSingleEdit |= verified;
                return verified;
            }).ToList();
            diagnostic.SupportedFixes.Clear();
            diagnostic.SupportedFixes.AddRange(kept);
        }
        if (verifiedSingleEdit || rows is null) return;

        var primary = diagnostics[0];
        void RecordRepair(IReadOnlyList<RepairChange> repair) => primary.Evidence["verifiedRepair"] = new JsonObject
        {
            ["kind"] = "optional-vertical-schedule",
            ["scope"] = "complete-sequence-compile",
            ["changes"] = RepairChange.ToJson(repair),
        };

        // Only a complete one-edge repair can replace the joint schedule.
        if (diagnostics.FirstOrDefault(diagnostic => diagnostic.Code == "sequence/segment-message-border-run" && diagnostic.SupportedFixes.Count > 0) is { } border)
        {
            var edge = border.Evidence.Str("edge")!;
            var value = ClearSegmentEdge(border.Evidence.Num("messageY")!.Value, edge, border.Evidence.Num("borderY")!.Value).Value;
            var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, sequence);
            candidate["segments"]![(int)border.Subject.Num("index")!.Value]![edge] = value;
            if (Verify(candidate).Ok)
            {
                RecordRepair([RepairChange.Replace(border.Path!, value)]);
                return;
            }
        }

        // No vertical edit alone can fix a canvas that already exceeds the Reader.
        // Only offer a combined change after checking it against the original scene.
        if (qualityProfile == "showcase" && sequence.Obj("meta")?["viewBox"] is JsonArray { Count: > 1 } viewBox
            && ReferenceRepair.CanProbeSceneRepairs(sequence, discoverFixes: true)
            && diagnostics.All(diagnostic => !string.IsNullOrEmpty(diagnostic.Path))
            && DesktopReadability.PredictedFixedWidthOverflow(NumberOf(viewBox[0]), NumberOf(viewBox[1])) is not null)
        {
            var auto = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, sequence);
            auto["meta"]!.AsObject().Remove("viewBox");
            var measured = Evaluate(ctx.ForCandidate(auto), discoverFixes: false);
            if (measured.Error?.Diagnostics.Any(diagnostic => !VerticalProblems.Contains(diagnostic.Code)) == true) return;
            (JsonObject Candidate, List<RepairChange> Changes)? trial = measured.Svg is not null ? (auto, [])
                : measured.Scene.ProposeSchedule(rows, preferredRowGap, originalNotes);
            if (trial is { } combined && Verify(combined.Candidate).Ok)
            {
                ReferenceRepair.AddVerifiedSceneRepair(sequence, diagnostics, "optional-auto-canvas-schedule",
                    [RepairChange.Remove("/meta/viewBox"), .. combined.Changes], "If the canvas and vertical positions are flexible, ");
            }
            return;
        }

        var proposal = scene.ProposeSchedule(rows, preferredRowGap);
        if (proposal is null) return;
        var verifiedResult = Verify(proposal.Value.Candidate);
        if (sequence.Obj("meta")?["viewBox"].Truthy() == true && verifiedResult.HeightLimited)
        {
            proposal = scene.ProposeSchedule(rows, 1);
            if (proposal is null) return;
            verifiedResult = Verify(proposal.Value.Candidate);
        }
        if (!verifiedResult.Ok) return;
        var changes = proposal.Value.Changes;
        RecordRepair(changes);
        var instructions = changes.Count <= 8
            ? $"set {string.Join(", ", changes.Select(change => $"{change.Path} to {Js.PrimitiveString(change.Value)}"))} together"
            : "run validate sequence <input> --json and apply all changes in evidence.verifiedRepair together";
        primary.SupportedFixes.Insert(0,
            $"if message and region y coordinates are flexible, {instructions} to clear the crowding and preserve region membership");
    }

    // /^set \/messages\/(\d+)\/y to (\d+)$/ (ASCII digits, end of input).
    static Regex SetMessageY() => setMessageY ??= new Regex(@"^set /messages/([0-9]+)/y to ([0-9]+)\z", RegexOptions.CultureInvariant);
    static Regex? setMessageY;

    static double Y(JsonObject message) => message.Num("y") ?? double.NaN;
    static double NumberOf(JsonNode? node) => node is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.Number ? value.D() : double.NaN;
    static List<JsonObject> Objects(JsonNode? array) => array.AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();

    static class ParticipantTextFit
    {
        public const double SublabelPreferred = 7;
        public const double SublabelMinimum = 6;
    }

    const double COLUMN_GUTTER = 16;
    // The Reader's target size for secondary text, and the preferred sublabel size of an automatic showcase canvas.
    const double DETAIL_SIZE = 10;
    const double ACTIVATION_HALF_WIDTH = 5;
    const double BAR_CLEARANCE = 2;

    static class SelfMessageLayout
    {
        public const double MinimumWidth = 56;
        public const double LabelPadding = 15;
        public const double Height = 42;
        public const double CanvasMargin = 40;
        public const double LifelineClearance = 18;
    }

    // The legend sits below the timeline content: the last message and its note,
    // activation bars, and segment frames. Its block starts LEGEND_CONTENT_GAP
    // below that content; from the block top to the canvas bottom a one-row legend
    // needs LEGEND_BLOCK_HEIGHT (title glyphs, row, and the 54px baseline inset).
    const double LEGEND_CONTENT_GAP = 12;
    const double LEGEND_BLOCK_HEIGHT = 86;
    // A renderer-sized canvas grows to keep the legend clear of late messages and
    // shrinks when the timeline is short. Keep a readable minimum band (lifelineTop
    // 142 + 120px timeline + 65px footer = 327); honor authored canvases below.
    const double SEQUENCE_MIN_AUTO_HEIGHT = 327;

    // A note wraps inside one gap between neighbouring lifelines, so it never
    // crosses an unrelated lifeline or activation bar (#676). Every character
    // stays visible, including in image exports: long unbroken text (a URL or
    // path) breaks after its punctuation, otherwise at any character.
    // Notes read at 8.5px, above the reader's 7.5px legibility floor, when every
    // note keeps its original line count or better and still clears the later
    // messages it cleared at 7px in showcase. Otherwise all notes stay at 7px.
    const double NOTE_FONT_SIZE = 8.5;
    const double NOTE_FALLBACK_FONT_SIZE = 7;
    // Preserve the usual baseline and leading for any note that already fits.
    const double NOTE_LINE_HEIGHT = NOTE_FALLBACK_FONT_SIZE + 4;
    const double NOTE_BASELINE_OFFSET = 18;
    // The first line keeps its original position: 12px past the arrow start,
    // which sits 7px from the lifeline.
    const double NOTE_ARROW_INSET = 7;
    const double NOTE_TEXT_INSET = 12;
    // Activation bars reach 5px past a lifeline; keep 6px of air beyond them.
    const double NOTE_LIFELINE_CLEARANCE = 11;
    // Spread columns share one computed gap, but subtracting floating-point column
    // centres can differ in the last digits; such gaps still count as equal.
    const double NOTE_GAP_TOLERANCE = 0.5;
    const string NOTE_BREAK_AFTER = "/.-?&=#_";
    // /^[、。，；：！？）】》」』]+$/u
    const string NOTE_CLOSING_PUNCTUATION = "、。，；：！？）】》」』";

    // LEGEND_CATALOG (render-sequence.mjs:42-54) minus the per-render label; the swatch fields the shared LegendEntry
    // does not carry are looked up by kind in RenderLegend.
    static readonly (string Kind, string ClassName, string Marker, double? StrokeWidth, string? Dash)[] LegendCatalog =
    [
        ("emphasis", "a-emphasis", "arrowhead-emphasis", 1.8, null),
        ("return", "a-default", "arrowhead", null, "4,4"),
        ("security", "a-security", "arrowhead-security", null, null),
        ("dashed", "a-dashed", "arrowhead-dashed", null, null),
        ("default", "a-default", "arrowhead", null, null),
    ];

    // `{ ...participant, index, cx, x, y, width, height, cy }` (render-sequence.mjs:699-711).
    sealed class Participant
    {
        public required JsonObject Source { get; init; }
        public required string Id { get; init; }
        public int Index;
        public double Cx, X, Y, Width, Height, Cy;
        public ResolvedBrand? Brand;
        public string? Type => Source.Str("type");
        public string? Label => Source.Str("label");
        public string? Sublabel => Source.Str("sublabel");
        public static implicit operator Rect(Participant p) => new(p.X, p.Y, p.Width, p.Height);
    }

    sealed class NoteLayout
    {
        public double X, TextX, Baseline, FontSize, Width, Top, Bottom, LineHeight;
        public string? Anchor;
        public bool Compact;
        public required List<string> Lines;
        public required List<double> LineWidths;
    }

    // noteGeometry's `{ x, right, maxWidth, rightAligned }` (:457).
    readonly record struct NoteSlot(double X, double Right, double MaxWidth, bool RightAligned);

    // messageGeometry (:713): a self-message leaves and returns on the same side of its lifeline.
    sealed record MessageShape(bool Self, int Direction, double Start, double End, double Outer, double Center, List<Pt> Points);

    // timelineLabelWidths (:167): HalfWidth for a message between two participants, LoopWidth for a self-message.
    sealed record TimelineLabels(List<(double Column, double HalfWidth, double? LoopWidth)> Messages, double MinimumSegmentWidth, double MinimumGap);

    // segmentLabelPlacement's `{ label, badgePos, badge, rects }` (render-sequence.mjs:851-861): a change-marked segment adds
    // its badge as a second rect.
    sealed record SegmentPlacement(Rect Label, Pt? BadgePos = null, Rect? Badge = null)
    {
        public IReadOnlyList<Rect> Rects { get; } = Badge is { } badge ? [Label, badge] : [Label];
        // segmentLabelOverlaps (:863)
        public bool Overlaps(Rect rect, double gap) => Rects.Any(box => Geometry.RectsOverlap(box, rect, gap));
        public double Right => Rects.Max(rect => rect.X + rect.Width);
    }

    // frameScene (:835): the titles of one set of frames among one set of messages. A repair probe builds its own.
    sealed record TitleScene(List<Occupant> Occupants, List<JsonObject> Frames)
    {
        public JsMap<JsonObject, SegmentPlacement> Placements { get; } = new();
    }

    // `Title` is the placement a rect belongs to: placeInsideSegment compares rects by identity (:922).
    readonly record struct Obstacle(Rect Rect, SegmentPlacement? Title = null);

    // A message occupant has its Message; a participant header occupant (:821-823) has its Participant name instead.
    sealed record Occupant(string Kind, string Path, JsonObject? Message, Rect Rect, string? Participant = null);
    sealed record Blocker(JsonObject Message, int Index, string Kind, Rect Rect);

    sealed class Scene
    {
        readonly RenderContext ctx;
        readonly JsonObject sequence;
        readonly JsonObject meta;
        readonly string? locale;
        readonly string? gateProfile;
        readonly List<JsonObject> participantList;
        readonly List<JsonObject> messages;
        readonly List<JsonObject> segments;
        readonly List<JsonObject> activations;
        readonly ChangeReview changeReview;
        readonly List<LegendEntry> legendEntries;
        readonly bool hasSelfMessages;
        readonly double readableCanvasWidth;
        readonly double? automaticWidth;
        readonly double canvasWidth;
        readonly string columnFit;
        readonly int participantCount;
        readonly bool readableMessages;
        readonly bool automaticShowcase;
        readonly bool avoidBars;
        readonly double noteFontSize;
        readonly double timelineRequiredHeight;
        readonly double automaticHeight;
        readonly double legendWidth;
        readonly double legendMinWidth;
        readonly double legendSpace;
        readonly double legendHeight;
        readonly double noteFloor;
        readonly List<Rect> activationBars;
        readonly List<Occupant> headerOccupants;
        readonly List<Rect> headers;
        readonly TitleScene? originalScene;
        List<double>? sortedArrowYs;
        readonly double readableSublabelMinimum;
        readonly double readableSublabelPreferred;
        readonly double participantW;
        readonly double colGap;
        readonly double leftX;
        readonly JsMap<string, int> participantIndexById = new();
        readonly JsMap<JsonObject, NoteLayout?> noteLayouts = new();
        readonly double contentBottom;
        readonly double[] viewBox;
        readonly double messageFontSize;
        readonly double messageUnitWidth;
        readonly double lifelineBottom;
        readonly double legendY;
        readonly double messageMaskHeight;
        // Leave the bottom of the opaque mask clear of the arrowhead. Collision
        // checks against other messages still reserve four more pixels.
        double MessageLabelHeight => messageMaskHeight + 4;
        readonly string participantBoxWidthNote;
        readonly JsMap<string, Participant> participants = new();
        readonly List<Box> participantBoxes;
        readonly List<Frame> compositionFrames;

        const double TopY = 72;
        // Center one/two-line text blocks while clearing the corner sigil/brand marks.
        // Literal labels retain their fitted font size and full authored wording.
        const double ParticipantH = 60;
        const double ParticipantLabelY = 29;
        const double ParticipantSingleLabelY = 34;
        double ParticipantSublabelY => automaticShowcase ? 45 : 43;
        public const double LifelineTop = 142;

        // evaluateSequence's `discoverFixes`: the searches for a verified edit.
        readonly bool discoverFixes;
        // Set by validateSequence wherever a problem needs a taller canvas.
        public bool ExceedsTimelineHeight { get; private set; }
        // Set when a label slid beside an activation bar, or the canvas widened for one, also while a repair is probed.
        public bool AdjustedForBars { get; private set; }
        public JsMap<string, List<double>> SegmentClearCandidates { get; } = new();
        public string? QualityProfile => gateProfile;
        public IReadOnlyList<double> ViewBox => viewBox;
        public double LifelineBottom => lifelineBottom;
        // The failure result's `requiredHeight` (:1980).
        public double RequiredHeight => Math.Ceiling(automaticHeight);
        public IReadOnlyList<LegendEntry> LegendEntries => legendEntries;
        public SegmentPlacement SegmentLabelAt(int index) => SegmentLabelBox(segments[index]);
        // getNoteRects (:1963)
        public List<Rect?> GetNoteRects() => messages.Select(NoteRect).ToList();

        static string N(double v) => Js.Num(v);
        static string S(string? s) => s ?? "undefined";
        // `${node}` of a raw authored field.
        static string T(JsonNode? n) => n is null ? "undefined" : Js.PrimitiveString(n);
        static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
        static double Y(JsonObject message) => message.Num("y") ?? double.NaN;
        static bool HasY(JsonObject message) => message.Num("y") is not null;
        static double From(JsonObject item) => item.Num("from") ?? double.NaN;
        static double To(JsonObject item) => item.Num("to") ?? double.NaN;
        static string? Note(JsonObject message) => message["note"].Truthy() ? Js.PrimitiveString(message["note"]) : null;
        bool Has(string? id) => id is not null && participants.Has(id);
        Participant? Get(string? id) => id is null ? null : participants.Get(id);
        int? IndexOf(string? id) => id is not null && participantIndexById.Has(id) ? participantIndexById.Get(id) : null;
        static double Round1(double v) => Js.Round(v * 10) / 10;
        static JsonObject Bounds(Rect rect) => new()
        {
            ["x"] = Round1(rect.X),
            ["y"] = Round1(rect.Y),
            ["width"] = Round1(rect.Width),
            ["height"] = Round1(rect.Height),
        };
        static List<JsonObject> Objects(JsonNode? array) => array.AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();

        public Scene(RenderContext ctx, bool discoverFixes, bool clearBars)
        {
            this.ctx = ctx;
            this.discoverFixes = discoverFixes;
            sequence = ctx.Diagram;
            meta = ctx.Meta!;
            locale = meta.Str("locale");
            gateProfile = ctx.Options.Quality?.Name() ?? meta.Str("quality_profile");
            participantList = Objects(sequence["participants"]);
            messages = Objects(sequence["messages"]);
            segments = Objects(sequence["segments"]);
            activations = Objects(sequence["activations"]);
            changeReview = ChangeMarks.ChangeReviewFor(participantList, messages, segments.Select(SegmentFrame));
            legendEntries = ResolveLegendEntries();
            hasSelfMessages = messages.Any(IsSelf);

            participantCount = Math.Max(1, participantList.Count);
            for (var index = 0; index < participantList.Count; index++) participantIndexById.Set(participantList[index].Str("id") ?? "undefined", index);
            columnFit = Truthy(meta.Str("column_fit")) ? meta.Str("column_fit")! : "spread";
            // Showcase is the fast-authoring default; standard retains legacy label geometry.
            // `qualityProfile` is `process.env.ARCHIFY_QUALITY_PROFILE || meta.quality_profile` (render-sequence.mjs:2464): gateProfile.
            readableMessages = gateProfile == "showcase";
            messageFontSize = readableMessages ? 11 : 9;
            messageUnitWidth = readableMessages ? 6.6 : 5.2;
            messageMaskHeight = readableMessages ? 14 : 12;
            readableCanvasWidth = Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * ParticipantTextFit.SublabelPreferred / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);
            automaticShowcase = readableMessages && !meta["viewBox"].Truthy() && columnFit == "spread";
            avoidBars = clearBars && automaticShowcase && activations.Count > 0;
            automaticWidth = meta["viewBox"].Truthy() ? null : AutomaticCanvasWidth();

            // Notes wrap inside the final column gaps; their wrapped height feeds the
            // automatic height. Authored canvases and fixed columns keep their geometry.
            canvasWidth = meta.Arr("viewBox") is { Count: > 0 } authoredBox ? authoredBox[0]!.D() : automaticWidth ?? double.NaN;
            readableSublabelMinimum = SublabelMinimumAt(canvasWidth);
            // Use the Reader's target size in the card when it fits. Otherwise the
            // Reader would enlarge the entire timeline just to lift a small subtitle.
            readableSublabelPreferred = Math.Max(readableSublabelMinimum, automaticShowcase ? DETAIL_SIZE : ParticipantTextFit.SublabelPreferred);

            const double preferredSideMargin = 62;
            var spreadGeometry = ParticipantSpreadGeometry(canvasWidth);
            participantW = columnFit == "spread" ? spreadGeometry.Width : 86;
            // Narrow feasible frames can reduce the left margin, while ordinary frames
            // keep 62px. Compute card width first so this does not change its sizing rule.
            var sideMargin = columnFit == "spread" ? spreadGeometry.Margin : preferredSideMargin;
            // Fit the authored width when feasible, preserving a real 16px card gutter.
            // Infeasible frames retain that minimum and fail the capacity check below.
            colGap = columnFit == "spread" && participantCount > 1 ? spreadGeometry.Gap : 108;
            leftX = columnFit == "spread" ? sideMargin + participantW / 2 : sideMargin;

            activationBars = activations.Select(ActivationRect).OfType<Rect>().ToList();
            noteFontSize = SelectNoteFontSize();

            contentBottom = 0;
            foreach (var message in messages) contentBottom = Math.Max(contentBottom, MessageBottom(message));
            foreach (var activation in activations)
                if (IndexOf(activation.Str("participant")) is not null && To(activation) > From(activation)) contentBottom = Math.Max(contentBottom, To(activation));
            foreach (var segment in segments) contentBottom = Math.Max(contentBottom, To(segment));
            legendWidth = canvasWidth - 80;
            var footprint = Legend.LegendFootprint(legendEntries, legendWidth);
            legendMinWidth = footprint.MinWidth;
            legendSpace = legendEntries.Count > 0 ? LEGEND_CONTENT_GAP + LEGEND_BLOCK_HEIGHT + footprint.ExtraHeight : 0;
            legendHeight = LegendRequiredHeight(contentBottom);
            // Timeline clearance is independent of legend visibility. Messages need 18px
            // before the lifeline bottom; notes, activations and frames need their footer.
            timelineRequiredHeight = Js.MaxOf(messages.Select(message => RouteBottom(message) + 18 + 65), contentBottom + 65);
            automaticHeight = Math.Max(Math.Max(SEQUENCE_MIN_AUTO_HEIGHT, timelineRequiredHeight), legendHeight);
            viewBox = meta["viewBox"].Truthy()
                ? [meta["viewBox"]![0]!.D(), meta["viewBox"]![1]!.D()]
                : [automaticWidth!.Value, automaticHeight];
            // The timeline scales with viewBox height: a taller viewBox gains message room,
            // a shorter one shrinks the readable band (validated below) instead of clipping.

            lifelineBottom = viewBox[1] - 65;
            legendY = viewBox[1] - 54;
            noteFloor = lifelineBottom + 20;

            participantBoxWidthNote = automaticWidth is not null
                ? $"participant boxes are {N(participantW)}px: the automatic {N(viewBox[0])}px canvas cannot widen further without its 7px sublabels falling below the desktop reading minimum, so keep meta.viewBox omitted"
                : columnFit == "spread"
                    ? $"participant boxes are {N(participantW)}px for this viewBox width and {N(participantCount)} participants"
                    : $"participant boxes are a fixed {N(participantW)}px unless meta.column_fit is \"spread\"";

            for (var index = 0; index < participantList.Count; index++)
            {
                var participant = participantList[index];
                participants.Set(participant.Str("id") ?? "undefined", new Participant
                {
                    Source = participant,
                    Id = participant.Str("id") ?? "undefined",
                    Index = index,
                    Cx = ParticipantX(index),
                    X = ParticipantX(index) - participantW / 2,
                    Y = TopY,
                    Width = participantW,
                    Height = ParticipantH,
                    Cy = TopY + ParticipantH / 2,
                    Brand = ctx.Brands.BrandMarkFor(participant),
                });
            }
            participantBoxes = participants.Values.Select(p => new Box { Id = p.Id, X = p.X, Y = p.Y, Width = p.Width, Height = p.Height, Source = p.Source, Brand = p.Brand }).ToList();

            headerOccupants = participants.Entries.Select(entry => new Occupant("participant header",
                $"/participants/{N(entry.Value.Index)}", null, entry.Value, participantList[entry.Value.Index].Str("label") ?? entry.Key)).ToList();
            headers = headerOccupants.Select(occupant => occupant.Rect).ToList();
            originalScene = segments.Count > 0 ? SegmentLabelScene(messages) : null;

            compositionFrames = segments.Select((segment, index) => new Frame(48, From(segment), viewBox[0] - 96, To(segment) - From(segment),
                Radius: 10, Kind: "segment", Label: segment.Str("label"), Id: JsonValue.Create((double)index))).ToList();
        }

        // A segment frames the messages inside its time range; its 1-hop context is
        // the participants those messages connect.
        JsonObject SegmentFrame(JsonObject segment)
        {
            var frame = segment.DeepClone().AsObject();
            frame["members"] = new JsonArray([.. messages.Where(message => Y(message) >= From(segment) && Y(message) <= To(segment))
                .SelectMany(message => new[] { message["from"]?.DeepClone(), message["to"]?.DeepClone() })]);
            return frame;
        }

        // ---- Legend ------------------------------------------------------------------
        List<LegendEntry> ResolveLegendEntries()
        {
            var catalog = LegendCatalog.Select(entry => new LegendEntry(entry.Kind, ctx.Locale.Translate(locale, $"legend.sequence.{entry.Kind}"),
                Interactive: false, SwatchWidth: 34, SwatchGap: 9, ClassName: entry.ClassName, Marker: entry.Marker, Dash: entry.Dash)).ToList();
            var presentKinds = messages.Select(message => Truthy(message.Str("variant")) ? message.Str("variant")! : "default");
            return
            [
                .. ChangeMarks.ReviewLegendEntries(changeReview, Legend.ResolveLegend(meta.Obj("legend"), catalog, presentKinds), meta.Obj("legend")),
                .. ChangeMarks.ChangeLegendEntries(changeReview, meta.Obj("legend"), ctx.Locale, locale),
            ];
        }

        double LegendRequiredHeight(double bottom) => legendSpace != 0 ? Math.Ceiling(bottom + legendSpace) : 0;

        bool LegendOverflowsVertically(double bottom)
        {
            if (legendEntries.Count == 0) return false;
            // An oversized label prevents measurement at any y. Still reserve its rows.
            if (legendMinWidth > legendWidth) return LegendRequiredHeight(bottom) > viewBox[1];
            return Legend.MeasureLegend(ctx.Diagnostics, legendEntries, LegendLayoutFor("hide", bottom)) is null;
        }

        // Unchanged rows and frames may already exceed the authored canvas.
        bool CrowdsLegendFurther(double bottom) =>
            bottom > contentBottom && (readableMessages || meta.ContainsKey("legend")) && LegendOverflowsVertically(bottom);

        // ---- Canvas width ------------------------------------------------------------
        // A renderer-sized spread canvas widens until every participant label fits,
        // but never past the width where 7px sublabels would project below the
        // desktop reading minimum; an inherently crowded row still fails below.
        double SpreadParticipantWidth(double canvas) => Math.Max(86,
            Math.Min(190, Js.Round((canvas - 124) / participantCount) - 24));

        double RowWidth(double width) => 80 + participantCount * width + (participantCount - 1) * COLUMN_GUTTER;

        (double Width, double Margin, double Gap) SpreadColumnGeometry(double canvas, double? widthOverride = null)
        {
            var width = widthOverride ?? SpreadParticipantWidth(canvas);
            var span = participantCount * width + (participantCount - 1) * COLUMN_GUTTER;
            var margin = Math.Max(40, Math.Min(62, canvas - 40 - span));
            return (width, margin, participantCount > 1
                ? Math.Max(width + COLUMN_GUTTER, (canvas - 40 - margin - width) / (participantCount - 1)) : 108);
        }

        double SublabelMinimumAt(double canvas) => automaticShowcase
            ? Math.Max(ParticipantTextFit.SublabelMinimum, Math.Ceiling(DesktopReadability.MinimumReadableSourceTextPx(canvas) * 10) / 10)
            : ParticipantTextFit.SublabelMinimum;

        double MessageLabelWidth(JsonObject message) =>
            Math.Max(34, Utils.TextUnits(message.Str("label")) * messageUnitWidth + 12) + ChangeMarks.ChangeEdgeLabelExtraWidth(message);
        static double SegmentLabelWidth(JsonObject segment) => Math.Max(42, Utils.TextUnits(segment.Str("label")) * 5.2 + 14);

        double MaskTop(JsonObject message) => Y(message) - 20;
        bool SpansMask(JsonObject message, double start, double end) => start < Y(message) - 20 + messageMaskHeight && end > MaskTop(message);

        // ---- Self-messages -----------------------------------------------------------
        int SelfMessageDirection(double index) => participantCount > 1 && index == participantCount - 1 ? -1 : 1;
        static double SelfMessageWidth(double labelWidth) => Math.Max(SelfMessageLayout.MinimumWidth, labelWidth + SelfMessageLayout.LabelPadding);

        MessageShape SelfMessageGeometry(JsonObject message, double cx, int index)
        {
            var direction = SelfMessageDirection(index);
            var start = cx + direction * 7;
            var outer = cx + direction * SelfMessageWidth(MessageLabelWidth(message));
            var y = Y(message);
            return new(true, direction, start, start, outer, (start + outer) / 2,
                [new(start, y), new(outer, y), new(outer, y + SelfMessageLayout.Height), new(start, y + SelfMessageLayout.Height)]);
        }

        static double SelfMessageBoundary(double? neighbourCx, int direction, double width) => direction > 0
            ? (neighbourCx ?? width - SelfMessageLayout.CanvasMargin) - SelfMessageLayout.LifelineClearance
            : (neighbourCx ?? SelfMessageLayout.CanvasMargin) + SelfMessageLayout.LifelineClearance;

        TimelineLabels TimelineLabelWidths()
        {
            var minimumGap = 0.0;
            var labels = new List<(double Column, double HalfWidth, double? LoopWidth)>();
            foreach (var message in messages)
            {
                if (IndexOf(message.Str("from")) is not { } from || IndexOf(message.Str("to")) is not { } to) continue;
                var labelWidth = MessageLabelWidth(message);
                // A mask trapped between two active neighbours cannot slide away.
                // Only these rows can ask the automatic canvas for more room.
                if (avoidBars && Math.Abs(from - to) == 1 && new[] { message.Str("from"), message.Str("to") }.All(id =>
                    activations.Any(bar => bar.Str("participant") == id && SpansMask(message, From(bar), To(bar)))))
                    minimumGap = Math.Max(minimumGap, labelWidth + 2 * ACTIVATION_HALF_WIDTH);
                labels.Add(from == to ? (from, 0, SelfMessageWidth(labelWidth)) : ((from + to) / 2.0, labelWidth / 2, null));
            }
            return new(labels, Js.MaxOf(segments.Select(segment => 56 + SegmentLabelWidth(segment) + 48), 0), minimumGap);
        }

        bool TimelineLabelsFit(double canvas, TimelineLabels labels, (double Width, double Margin, double Gap)? geometry = null)
        {
            var (width, margin, gap) = geometry ?? ParticipantSpreadGeometry(canvas);
            if (labels.MinimumSegmentWidth > canvas) return false;
            double CenterAt(double index) => margin + width / 2 + index * gap;
            return labels.Messages.All(label =>
            {
                var center = CenterAt(label.Column);
                if (label.LoopWidth is not { } loopWidth) return center - label.HalfWidth >= 0 && center + label.HalfWidth <= canvas;
                var direction = SelfMessageDirection(label.Column);
                var neighbour = label.Column + direction;
                var boundary = SelfMessageBoundary(neighbour >= 0 && neighbour < participantList.Count ? CenterAt(neighbour) : null, direction, canvas);
                return loopWidth <= direction * (boundary - center) + 0.0001;
            });
        }

        double AutomaticCanvasWidth()
        {
            if (columnFit != "spread") return 920;
            var labels = TimelineLabelWidths();
            bool HeaderRowFits(double canvas, (double Width, double Margin, double Gap) geometry) =>
                geometry.Margin + geometry.Width + (participantCount - 1) * geometry.Gap <= canvas - 40;
            bool ParticipantsFit(double width, double minimum = ParticipantTextFit.SublabelMinimum) => participantList.All(participant =>
                Utils.TextUnits(participant.Str("label")) * 6.8 <= width + 6
                && (!Truthy(participant.Str("sublabel")) || TextFit.MinimumNodeTextWidth(participant.Str("sublabel"), minimum) <= TextFit.AvailableNodeTextWidth(width)));
            double participantWidth = 920;
            if (ParticipantsFit(SpreadParticipantWidth(920)))
            {
                // Few participants can pack below the normal 920px canvas.
                if (participantCount <= 3)
                {
                    foreach (var candidate in (double[])[560, 640, 720, 800, 920])
                    {
                        var box = SpreadParticipantWidth(candidate);
                        if (!ParticipantsFit(box) || candidate < RowWidth(box) || !TimelineLabelsFit(candidate, labels)) continue;
                        participantWidth = candidate;
                        break;
                    }
                }
            }
            else
            {
                var needed = Js.MaxOf(participantList.Select(participant => Math.Max(
                    Utils.TextUnits(participant.Str("label")) * 6.8 - 6,
                    Truthy(participant.Str("sublabel")) ? TextFit.MinimumNodeTextWidth(participant.Str("sublabel"), ParticipantTextFit.SublabelPreferred) + 86 - TextFit.AvailableNodeTextWidth(86) : 0)));
                participantWidth = Math.Min(readableCanvasWidth, Math.Max(920, Math.Ceiling((Math.Min(190, needed) + 25) * participantCount + 124)));
            }
            var nominal = ParticipantSpreadGeometry(participantWidth);
            // Remember the first legal width. If the bars cannot be separated
            // within the Reader budget, retain that width and the original masks.
            double? firstFit = null;
            bool FitsGap(double width, double gap)
            {
                firstFit ??= width;
                if (gap < labels.MinimumGap + (width == firstFit ? 0 : 2 * BAR_CLEARANCE)) return false;
                AdjustedForBars = width != firstFit;
                return true;
            }
            if (HeaderRowFits(participantWidth, nominal) && TimelineLabelsFit(participantWidth, labels, nominal)
                && FitsGap(participantWidth, nominal.Gap)) return participantWidth;

            // Check integer candidates within the existing readable budget. A wide
            // timeline label alone must never make a previously fitting header fail.
            for (var candidate = Math.Max(participantWidth + 1, Math.Ceiling(labels.MinimumSegmentWidth)); candidate <= readableCanvasWidth; candidate += 1)
            {
                var geometry = ParticipantSpreadGeometry(candidate);
                if (!HeaderRowFits(candidate, geometry)) continue;
                // The measured map does not exist yet: resolve the mark from the authored participant.
                if (TimelineLabelsFit(candidate, labels, geometry)
                    && ParticipantsFit(geometry.Width, SublabelMinimumAt(candidate))
                    && !participantList.Any(participant => BrandMarks.BrandTopRailProblem(ctx.Brands.BrandMarkFor(participant),
                        participant.Str("id") ?? "undefined", participant.Str("label"), geometry.Width, 8, "Participant") is not null)
                    && FitsGap(candidate, geometry.Gap)) return candidate;
            }
            if (firstFit is { } legal) return legal;
            // Some rows cannot fit even minimum-size cards at the usual 7px
            // sublabel budget. Grow the type with the canvas, keeping secondary
            // text below the 11px heading size. Notes still need the original
            // budget because they may use 7px text in a narrow lifeline gap.
            if (automaticShowcase && RowWidth(86) > readableCanvasWidth && !messages.Any(message => Note(message) is not null))
            {
                var limit = Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * 10 / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);
                for (var width = 86.0; RowWidth(width) <= limit; width += 1)
                {
                    var candidate = RowWidth(width);
                    var minimum = SublabelMinimumAt(candidate);
                    if (ParticipantsFit(width, minimum)
                        && participantList.All(participant =>
                        {
                            var brand = ctx.Brands.BrandMarkFor(participant);
                            return TextFit.FittedNodeFontSize(participant.Str("label"), BrandMarks.BrandLabelFitWidth(brand, width), 11, 8) >= minimum
                                && BrandMarks.BrandTopRailProblem(brand, participant.Str("id") ?? "undefined", participant.Str("label"), width, 8, "Participant") is null;
                        })
                        && TimelineLabelsFit(candidate, labels, SpreadColumnGeometry(candidate, width))) return candidate;
                }
            }
            return participantWidth;
        }

        (double Width, double Margin, double Gap) ParticipantSpreadGeometry(double canvas)
        {
            var capacity = Math.Floor(Math.Min(190, (canvas - 80 - (participantCount - 1) * COLUMN_GUTTER) / participantCount));
            if (automaticShowcase && canvas > readableCanvasWidth) return SpreadColumnGeometry(canvas, capacity);
            var nominal = SpreadColumnGeometry(canvas);
            // Preserve every already-fitting row and all authored/fixed geometry. Only
            // a failed primary label opens this bounded use of spare horizontal room.
            if (meta["viewBox"].Truthy() || columnFit != "spread"
                || !participantList.Any(participant => Utils.TextUnits(participant.Str("label")) * 6.8 > nominal.Width + 6)) return nominal;
            var required = Math.Ceiling(Js.MaxOf(participantList.Select(participant => Math.Max(
                Utils.TextUnits(participant.Str("label")) * 6.8 - 6,
                Truthy(participant.Str("sublabel")) ? TextFit.MinimumNodeTextWidth(participant.Str("sublabel"), SublabelMinimumAt(canvas))
                    + nominal.Width - TextFit.AvailableNodeTextWidth(nominal.Width) : 0)), nominal.Width));
            // The measured map does not exist yet: resolve the mark from the authored participant.
            if (required > capacity || participantList.Any(participant => BrandMarks.BrandTopRailProblem(ctx.Brands.BrandMarkFor(participant),
                participant.Str("id") ?? "undefined", participant.Str("label"), required, 8, "Participant") is not null)) return nominal;
            return SpreadColumnGeometry(canvas, required);
        }

        double ParticipantX(int index) => leftX + index * colGap;

        // ---- Notes -------------------------------------------------------------------
        static double NoteTextWidth(string text, double fontSize) => TextFit.MinimumNodeTextWidth(text, fontSize);

        // Break after the last punctuation cluster that leaves a suffix to carry.
        static int NoteBreakClusterIndex(List<string> clusters)
        {
            for (var index = clusters.Count - 1; index > 0; index -= 1)
                if (clusters[index - 1].Length == 1 && NOTE_BREAK_AFTER.Contains(clusters[index - 1][0])) return index;
            return clusters.Count;
        }

        static List<string> WrapNoteText(string text, double width, double fontSize)
        {
            var original = WrapNoteWords(Js.SpaceTokens(text), width, fontSize);
            if (!Js.HasHan(text)) return original;

            // Space-only tokens can waste half a line before a Chinese phrase. Split Han
            // words, preserving other runs (identifiers, URLs, +4) and closing punctuation.
            var words = new List<string>();
            foreach (var token in Js.HanTokens(text))
            {
                if (Js.HasHan(token))
                {
                    foreach (var segment in Js.WordBreaks(token)) words.Add(segment);
                }
                else if (token.Length > 0 && token.All(NOTE_CLOSING_PUNCTUATION.Contains) && words.Count > 0)
                {
                    words[^1] += token;
                }
                else
                {
                    words.Add(token);
                }
            }
            var compact = WrapNoteWords(words, width, fontSize);
            // Never grow a note or change a same-height wrap merely to rebalance lines.
            return compact.Count < original.Count ? compact : original;
        }

        static List<string> WrapNoteWords(List<string> words, double width, double fontSize)
        {
            var lines = new List<string>();
            var line = "";
            void Flush()
            {
                var trimmed = Js.TrimEnd(line);
                if (trimmed.Length > 0) lines.Add(trimmed);
                line = "";
            }
            foreach (var word in words)
            {
                // /^\s+$/u
                if (word.Length > 0 && word.All(c => Js.IsSpace(c)))
                {
                    if (line.Length > 0) line += " ";
                    continue;
                }
                if (NoteTextWidth(line + word, fontSize) <= width)
                {
                    line += word;
                    continue;
                }
                Flush();
                var piece = "";
                var pieceClusters = new List<string>();
                foreach (var segment in Js.Graphemes(word))
                {
                    while (piece.Length > 0 && NoteTextWidth(piece + segment, fontSize) > width)
                    {
                        var cut = NoteBreakClusterIndex(pieceClusters);
                        var prefix = string.Concat(pieceClusters.Take(cut));
                        pieceClusters.RemoveRange(0, cut);
                        lines.Add(prefix);
                        piece = piece[prefix.Length..];
                    }
                    piece += segment;
                    pieceClusters.Add(segment);
                }
                line = piece;
            }
            Flush();
            return lines;
        }

        // The widest gap the message spans; equal gaps resolve to the left-most one,
        // where a note has always started, so notes keep their original position.
        int NoteGapIndex(int fromIndex, int toIndex)
        {
            var low = Math.Min(fromIndex, toIndex);
            var high = Math.Max(fromIndex, toIndex);
            (int Gap, double Width)? best = null;
            for (var gap = low; gap < high; gap += 1)
            {
                var width = ParticipantX(gap + 1) - ParticipantX(gap);
                if (best is null || width > best.Value.Width + NOTE_GAP_TOLERANCE) best = (gap, width);
            }
            return best!.Value.Gap;
        }

        static Rect? RectOf(NoteLayout? note) => note is null ? (Rect?)null : new Rect(note.X, note.Top, note.Width, note.Bottom - note.Top);
        Rect? NoteRect(JsonObject message) => RectOf(NoteLayoutFor(message));

        NoteSlot? NoteGeometry(JsonObject message)
        {
            if (Note(message) is null || MessageGeometry(message) is not { } geometry) return null;
            var (from, to) = (IndexOf(message.Str("from"))!.Value, IndexOf(message.Str("to"))!.Value);
            var gap = geometry.Self ? (geometry.Direction > 0 ? from : from - 1) : NoteGapIndex(from, to);
            var x = ParticipantX(gap) + NOTE_ARROW_INSET + NOTE_TEXT_INSET;
            var right = gap + 1 < participantCount
                ? ParticipantX(gap + 1) - NOTE_LIFELINE_CLEARANCE
                : canvasWidth - SelfMessageLayout.CanvasMargin;
            return new(x, right, Math.Max(1, right - x), geometry.Self && geometry.Direction < 0);
        }

        static List<string> NoteLines(string text, double maxWidth, double fontSize) =>
            NoteTextWidth(text, fontSize) <= maxWidth ? [text] : WrapNoteText(text, maxWidth, fontSize);

        static NoteLayout MeasureNote(JsonObject message, NoteSlot geometry, double fontSize, bool compact = false)
        {
            var lines = NoteLines(Note(message)!, geometry.MaxWidth, fontSize);
            var baseline = RouteBottom(message) + (compact ? Math.Ceiling(fontSize * 1.2) + 4 : NOTE_BASELINE_OFFSET);
            // Chrome's fallback fonts can occupy nearly 12px at 8.5px. Reclaim
            // outer padding, never the space between the lines.
            var lineHeight = compact ? Math.Ceiling(fontSize * 1.5) : NOTE_LINE_HEIGHT;
            var lineWidths = lines.Select(line => NoteTextWidth(line, fontSize)).ToList();
            var width = Js.MaxOf(lineWidths);
            return new NoteLayout
            {
                X = geometry.RightAligned ? geometry.Right - width : geometry.X,
                TextX = geometry.RightAligned ? geometry.Right : geometry.X,
                Anchor = geometry.RightAligned ? "end" : null,
                Baseline = baseline,
                Lines = lines,
                LineWidths = lineWidths,
                FontSize = fontSize,
                Width = width,
                // Include fallback-font ascent in the same bounds used for title clearance.
                Top = baseline - fontSize * 1.2,
                Compact = compact,
                LineHeight = lineHeight,
                Bottom = baseline + 4 + (lines.Count - 1) * lineHeight,
            };
        }

        // A short last line can finish beside the next caption. Only a reflowed
        // note needs a per-line test. Use the same ascent, descent and clearance
        // as for its original enclosing rectangle.
        static bool NoteHits(NoteLayout note, Rect rect)
        {
            if (!Geometry.RectsOverlap(RectOf(note)!.Value, rect, 2)) return false;
            if (!note.Compact) return true;
            return note.LineWidths.Where((width, i) => Geometry.RectsOverlap(new Rect(
                note.Anchor is not null ? note.TextX - width : note.TextX, note.Top + i * note.LineHeight,
                width, note.Bottom - note.Top - (note.Lines.Count - 1) * note.LineHeight), rect, 2)).Any();
        }

        static bool SimultaneousSelfCalls(JsonObject first, JsonObject second) =>
            !ReferenceEquals(first, second) && Y(first) == Y(second) && IsSelf(first) && IsSelf(second);

        // Both loops return at the same y and use the same line advance. Compare
        // corresponding rows so a wide line cannot occupy another row's space.
        static bool SimultaneousNotesOverlap(NoteLayout? note, NoteLayout? other)
        {
            if (note is null || other is null) return false;
            static Rect Row(NoteLayout layout, int index) => new(
                layout.Anchor == "end" ? layout.TextX - layout.LineWidths[index] : layout.TextX,
                layout.Baseline + index * layout.LineHeight, layout.LineWidths[index], layout.LineHeight);
            return Enumerable.Range(0, Math.Min(note.LineWidths.Count, other.LineWidths.Count))
                .Any(index => Geometry.RectsOverlap(Row(note, index), Row(other, index), 2));
        }

        (string Kind, Rect? Rect)[] NoteObstacles(JsonObject message, Rect? note) =>
        [
            ("message label", LabelRectOf(message)),
            ("message route", MessageRouteBox(message)),
            ("note", note),
        ];

        bool LargerNotesLoseClearance(JsMap<JsonObject, NoteLayout> preferred, JsMap<JsonObject, NoteLayout> fallback)
        {
            var obstacles = messages.Select(message => (Message: message,
                Preferred: NoteObstacles(message, RectOf(preferred.Get(message))),
                Fallback: NoteObstacles(message, RectOf(fallback.Get(message))))).ToList();
            foreach (var (message, note) in preferred.Entries)
            {
                var larger = RectOf(note)!.Value;
                var smallerNote = fallback.Get(message);
                var smaller = RectOf(smallerNote)!.Value;
                foreach (var other in obstacles)
                {
                    if (SimultaneousSelfCalls(message, other.Message))
                    {
                        if (SimultaneousNotesOverlap(note, preferred.Get(other.Message))
                            && !SimultaneousNotesOverlap(smallerNote, fallback.Get(other.Message))) return true;
                        continue;
                    }
                    if (!HasY(other.Message) || Y(other.Message) <= Y(message)) continue;
                    for (var index = 0; index < other.Preferred.Length; index++)
                    {
                        var original = other.Fallback[index].Rect;
                        if (other.Preferred[index].Rect is { } rect && Geometry.RectsOverlap(larger, rect, 2)
                            && (original is null || !Geometry.RectsOverlap(smaller, original.Value, 2))) return true;
                    }
                }
            }
            return false;
        }

        // Choose one size for the whole diagram before calculating its height.
        double SelectNoteFontSize()
        {
            var preferred = new JsMap<JsonObject, NoteLayout>();
            var fallback = new JsMap<JsonObject, NoteLayout>();
            foreach (var message in messages)
            {
                if (NoteGeometry(message) is not { } geometry) continue;
                var larger = MeasureNote(message, geometry, NOTE_FONT_SIZE);
                var smaller = MeasureNote(message, geometry, NOTE_FALLBACK_FONT_SIZE);
                if (larger.Lines.Count > smaller.Lines.Count) return NOTE_FALLBACK_FONT_SIZE;
                preferred.Set(message, larger);
                fallback.Set(message, smaller);
            }
            if (readableMessages && preferred.Count > 0 && LargerNotesLoseClearance(preferred, fallback)) return NOTE_FALLBACK_FONT_SIZE;
            return NOTE_FONT_SIZE;
        }

        NoteLayout? NoteLayoutFor(JsonObject message)
        {
            if (noteLayouts.Has(message)) return noteLayouts.Get(message);
            var result = NoteGeometry(message) is { } geometry ? MeasureNote(message, geometry, noteFontSize) : null;
            // Only reposition a multiline note that reaches a later arrow or caption.
            // The spare left inset gives the text the same lifeline clearance on both
            // sides. Keep its font, its own gap and every authored timeline position.
            // Opposite loops compare matching rows. Keep their shared baseline and advance.
            if (result is not null && readableMessages && result.Lines.Count > 1
                && !messages.Any(other => Note(other) is not null && SimultaneousSelfCalls(message, other)))
            {
                bool Crowded(NoteLayout note) => messages.Any(other => Y(other) > Y(message) && Y(other) < note.Bottom + 22
                    && NoteObstacles(other, null).Any(entry => entry.Rect is { } box && NoteHits(note, box)));
                if (Crowded(result))
                {
                    const double extra = NOTE_ARROW_INSET + NOTE_TEXT_INSET - NOTE_LIFELINE_CLEARANCE;
                    var slot = NoteGeometry(message)!.Value;
                    var compact = MeasureNote(message, slot with { X = slot.X - extra, MaxWidth = slot.MaxWidth + extra }, noteFontSize, compact: true);
                    if (!Crowded(compact)) result = compact;
                }
            }
            noteLayouts.Set(message, result);
            return result;
        }

        double MessageBottom(JsonObject message) =>
            Note(message) is not null ? NoteLayoutFor(message)?.Bottom ?? RouteBottom(message) + 22 : RouteBottom(message) + 6;

        // ---- Message geometry --------------------------------------------------------
        Rect? ActivationRect(JsonObject activation) => IndexOf(activation.Str("participant")) is { } index
            ? new Rect(ParticipantX(index) - ACTIVATION_HALF_WIDTH, From(activation), 2 * ACTIVATION_HALF_WIDTH, To(activation) - From(activation))
            : (Rect?)null;

        MessageShape? MessageGeometry(JsonObject message)
        {
            if (IndexOf(message.Str("from")) is not { } fromIndex || IndexOf(message.Str("to")) is not { } toIndex || !HasY(message)) return null;
            var from = ParticipantX(fromIndex);
            var to = ParticipantX(toIndex);
            if (IsSelf(message)) return SelfMessageGeometry(message, from, fromIndex);
            var direction = to > from ? 1 : -1;
            var start = from + direction * 7;
            var end = to - direction * 7;
            return new(false, direction, start, end, double.NaN, (start + end) / 2, [new(start, Y(message)), new(end, Y(message))]);
        }

        static double RouteBottom(JsonObject message) => Y(message) + (IsSelf(message) ? SelfMessageLayout.Height : 0);
        static double[] MessageArrowYs(JsonObject message) => IsSelf(message) ? [Y(message), RouteBottom(message)] : [Y(message)];

        (bool Above, double Value) ClearMessageEdge(JsonObject message, string edge, double border)
        {
            var (above, value) = ClearSegmentEdge(Y(message), edge, border, RouteBottom(message));
            if (!discoverFixes || !hasSelfMessages) return (above, value);
            // Return legs can interleave with later starts. Walk once in the repair
            // direction, then let SegmentEdgeFitsAt verify the final phase membership.
            if (sortedArrowYs is null)
            {
                sortedArrowYs = messages.SelectMany(MessageArrowYs).Where(double.IsFinite).ToList();
                Js.Sort(sortedArrowYs, (a, b) => a - b);
            }
            var step = above ? 1 : -1;
            for (var i = above ? 0 : sortedArrowYs.Count - 1; i >= 0 && i < sortedArrowYs.Count; i += step)
            {
                var arrow = sortedArrowYs[i];
                if (PhaseBorderCrowdsArrow(value, arrow)) value = arrow + step * SEGMENT_CLEARANCE;
            }
            return (above, value);
        }

        // A repair may reunite a loop, but must not introduce a new split.
        static bool SplitsLoop(JsonObject message, string edge, double border) =>
            IsSelf(message) && MessageBeforeEdge(Y(message), edge, border) && !MessageBeforeEdge(RouteBottom(message), edge, border);

        // Compare the same bounds that repair uses, including fractional coordinates.
        static bool PhaseBorderCrowdsArrow(double border, double arrowY) => border > arrowY - SEGMENT_CLEARANCE && border < arrowY + SEGMENT_CLEARANCE;

        double MessageMaximumY(JsonObject message) => lifelineBottom - (IsSelf(message) ? SelfMessageLayout.Height + 4 : 18);

        (double Left, double Right) MessageSpan(JsonObject message)
        {
            if (MessageGeometry(message) is { Self: true } geometry)
                return (Math.Min(geometry.Start, geometry.Outer), Math.Max(geometry.Start, geometry.Outer));
            var from = IndexOf(message.Str("from")) is { } fromIndex ? ParticipantX(fromIndex) : double.NaN;
            var to = IndexOf(message.Str("to")) is { } toIndex ? ParticipantX(toIndex) : double.NaN;
            return (Math.Min(from, to), Math.Max(from, to));
        }

        LabelRect? MessageLabelBox(JsonObject message, int? relationIndex = null)
        {
            if (MessageGeometry(message) is not { } geometry) return null;
            var width = MessageLabelWidth(message);
            var box = new LabelRect
            {
                Relation = message,
                RelationIndex = relationIndex,
                Label = message.Str("label"),
                X = geometry.Center - width / 2,
                Y = MaskTop(message),
                Width = width,
                Height = MessageLabelHeight,
            };
            if (!avoidBars || geometry.Self) return box;

            // Keep the centre on the arrow. Prefer the nearest clear side of a bar,
            // including its opening call unless an already active bar takes priority.
            var active = activationBars.Where(bar => SpansMask(message, bar.Y, bar.Y + bar.Height)).ToList();
            bool Hits(double x, Rect bar) => x < bar.X + bar.Width && x + width > bar.X;
            var blockers = active.Any(bar => Hits(box.X, bar))
                ? active : [.. active, .. activationBars.Where(bar => bar.Y == Y(message))];
            if (!blockers.Any(bar => Hits(box.X, bar))) return box;
            var slots = blockers.SelectMany(bar => new[] { bar.X - BAR_CLEARANCE - width, bar.X + bar.Width + BAR_CLEARANCE }).ToList();
            Js.Sort(slots, (a, b) => Math.Abs(a - box.X) - Math.Abs(b - box.X));
            foreach (var x in slots)
            {
                var center = x + width / 2;
                if (x < 0 || x + width > canvasWidth || center < Math.Min(geometry.Start, geometry.End)
                    || center > Math.Max(geometry.Start, geometry.End)) continue;
                if (blockers.Any(bar => Hits(x, bar))) continue;
                AdjustedForBars = true;
                box.X = x;
                return box;
            }
            return box;
        }

        Rect? MessageRouteBox(JsonObject message)
        {
            if (MessageGeometry(message) is not { } geometry) return null;
            var left = Js.MinOf(geometry.Points.Select(point => point.X));
            var right = Js.MaxOf(geometry.Points.Select(point => point.X));
            return new Rect(left - (geometry.Self ? 2 : 0), Y(message) - 2, right - left + (geometry.Self ? 4 : 0), RouteBottom(message) - Y(message) + 4);
        }

        Rect? LabelRectOf(JsonObject message) => MessageLabelBox(message) is { } box ? (Rect?)(Rect)box : null;
        List<Rect> MessageRects(JsonObject message) => new Rect?[] { LabelRectOf(message), MessageRouteBox(message), NoteRect(message) }.OfType<Rect>().ToList();

        // ---- Phase titles ------------------------------------------------------------
        // Message labels, routes and notes a segment label must not cover, with the
        // source path of each so a failure can name what it hides.
        TitleScene SegmentLabelScene(List<JsonObject> sceneMessages)
        {
            var occupants = new List<Occupant>();
            for (var messageIndex = 0; messageIndex < sceneMessages.Count; messageIndex++)
            {
                var message = sceneMessages[messageIndex];
                if (LabelRectOf(message) is { } label) occupants.Add(new("message label", $"/messages/{N(messageIndex)}/label", message, label));
                if (MessageRouteBox(message) is { } route) occupants.Add(new("message route", $"/messages/{N(messageIndex)}/y", message, route));
                if (NoteRect(message) is { } note) occupants.Add(new("note", $"/messages/{N(messageIndex)}/note", message, note));
            }
            return FrameScene(occupants, segments);
        }

        TitleScene FrameScene(List<Occupant> occupants, List<JsonObject> frames)
        {
            var scene = new TitleScene(occupants, frames);
            // Resolve message-driven moves before adjusting adjacent titles.
            foreach (var frame in frames) scene.Placements.Set(frame, PlaceLegacySegmentLabel(frame, frame, scene));
            // Let later phases vacate the strip above them before earlier phases
            // try to use it. Keep the authored frame order for drawing.
            var descending = frames.ToList();
            Js.Sort(descending, (a, b) => From(b) - From(a));
            foreach (var frame in descending) scene.Placements.Set(frame, PlaceSegmentLabel(frame, frame, scene));
            return scene;
        }

        SegmentPlacement SegmentLabelPlacement(JsonObject segment, Rect label)
        {
            if (!ChangeMarks.IsChangeMarked(segment)) return new(label);
            var frame = new Rect(48, From(segment), viewBox[0] - 96, To(segment) - From(segment));
            var badgePos = ChangeMarks.FrameChangeBadgePos(label, maxRight: frame.X + frame.Width - 8,
                fallback: ChangeMarks.NodeChangeBadgePos(frame, rx: 10));
            // The node-sized mask in renderChangeBadge is centred on this point.
            return new(label, badgePos, new Rect(badgePos.X - 9, badgePos.Y - 6.5, 18, 13));
        }

        static bool BehindHeaders(Rect label) => TopY + ParticipantH - label.Y > label.Height / 2;
        static bool MostlyInFrame(Rect label, JsonObject frame) =>
            Math.Min(label.Y + label.Height, To(frame)) - Math.Max(label.Y, From(frame)) > label.Height / 2;

        SegmentPlacement NominalSegmentLabel(JsonObject segment) =>
            SegmentLabelPlacement(segment, new Rect(56, From(segment) - 22, SegmentLabelWidth(segment), 18));

        List<Obstacle> TitleObstacles(TitleScene scene, JsonObject sourceSegment, Func<JsonObject, SegmentPlacement>? placementFor = null)
        {
            placementFor ??= other => SegmentLabelBox(other, scene);
            return
            [
                .. scene.Occupants.Select(occupant => new Obstacle(occupant.Rect)),
                .. headers.Select(header => new Obstacle(header)),
                .. scene.Frames.Where(other => !ReferenceEquals(other, sourceSegment)).SelectMany(other =>
                {
                    var placement = placementFor(other);
                    return placement.Rects.Select(rect => new Obstacle(rect, placement));
                }),
            ];
        }

        SegmentPlacement PlaceLegacySegmentLabel(JsonObject segment, JsonObject sourceSegment, TitleScene scene)
        {
            var placement = NominalSegmentLabel(segment);
            for (var attempt = 0; attempt < 4; attempt += 1)
            {
                if (!scene.Occupants.Any(occupant => placement.Overlaps(occupant.Rect, 2))) break;
                placement = SegmentLabelPlacement(segment, placement.Label with { Y = placement.Label.Y - 22 });
            }
            var label = placement.Label;
            var climbedIntoFrame = label.Y < From(segment) - 22
                && scene.Frames.Any(other => !ReferenceEquals(other, sourceSegment) && MostlyInFrame(label, other));
            if (!BehindHeaders(label) && !climbedIntoFrame) return placement;
            // The first pass reserves nominal title strips while resolving upward moves.
            return PlaceInsideSegment(segment, placement, TitleObstacles(scene, sourceSegment, NominalSegmentLabel));
        }

        IEnumerable<SegmentPlacement> InteriorTitleSlots(JsonObject segment, SegmentPlacement fallback)
        {
            for (var attempt = 0; attempt < 4; attempt += 1)
            {
                var inside = fallback.Label with { Y = From(segment) + 4 + attempt * 22 };
                if (inside.Y + inside.Height > To(segment) - 2) break;
                if (!BehindHeaders(inside)) yield return SegmentLabelPlacement(segment, inside);
            }
        }

        SegmentPlacement PlaceInsideSegment(JsonObject segment, SegmentPlacement fallback, List<Obstacle> obstacles, TitleScene? scene = null)
        {
            var blocked = new List<SegmentPlacement>();
            foreach (var candidate in InteriorTitleSlots(segment, fallback))
            {
                if (!obstacles.Any(obstacle => candidate.Overlaps(obstacle.Rect, 2))) return candidate;
                blocked.Add(candidate);
            }
            if (scene is null) return fallback;
            bool SafeTitle(JsonObject frame, SegmentPlacement placement) =>
                !activationBars.Any(rect => placement.Overlaps(rect, 2))
                && !scene.Frames.Any(child => From(child) > From(frame) && To(child) < To(frame) && MostlyInFrame(placement.Label, child));
            // Exhaust free slots first. Only move an overlapping phase's interior
            // title if both placements fit with every other reservation intact.
            foreach (var candidate in blocked)
            {
                var conflicts = obstacles.Where(obstacle => candidate.Overlaps(obstacle.Rect, 2)).ToList();
                var other = scene.Frames.FirstOrDefault(frame =>
                {
                    if (ReferenceEquals(frame, segment) || From(frame) < From(segment) || From(frame) >= To(segment)) return false;
                    var placement = SegmentLabelBox(frame, scene);
                    return placement.Label.Y >= From(frame) && conflicts.All(conflict => ReferenceEquals(conflict.Title, placement));
                });
                if (other is null) continue;
                var reserved = SegmentLabelBox(other, scene);
                var remaining = TitleObstacles(scene, other, frame => ReferenceEquals(frame, segment) ? candidate : SegmentLabelBox(frame, scene));
                var slots = InteriorTitleSlots(other, reserved).Where(slot => !remaining.Any(obstacle => slot.Overlaps(obstacle.Rect, 2))).ToList();
                if (slots.Count == 0) continue;
                if (slots.FirstOrDefault(slot => SafeTitle(other, slot)) is { } moved && SafeTitle(segment, candidate))
                {
                    scene.Placements.Set(other, moved);
                    return candidate;
                }
                // If the swap would hide a bar or misidentify a phase, share the
                // strip horizontally without displacing the other title.
                if (SafeTitle(other, reserved) && ClearHorizontalSlot(segment, candidate.Label, obstacles) is { } shifted && SafeTitle(segment, shifted))
                    return shifted;
            }
            return fallback;
        }

        SegmentPlacement SegmentLabelBox(JsonObject segment, TitleScene? scene = null) => (scene ?? originalScene)!.Placements.Get(segment)!;

        SegmentPlacement PlaceSegmentLabel(JsonObject segment, JsonObject sourceSegment, TitleScene scene)
        {
            var own = ReferenceEquals(sourceSegment, segment);
            var legacy = own ? SegmentLabelBox(segment, scene) : PlaceLegacySegmentLabel(segment, sourceSegment, scene);
            var label = legacy.Label;
            // A nominal title can name the preceding phase across a narrow gap.
            // Overlapping frames alone don't qualify a nested title for this move.
            if (label.Y == From(segment) - 22 && scene.Frames.Any(other => !ReferenceEquals(other, sourceSegment)
                && To(other) <= From(segment) && MostlyInFrame(label, other)))
            {
                // Probing a proposed start must not move titles in the original scene.
                return PlaceInsideSegment(segment, legacy, TitleObstacles(scene, sourceSegment), own ? scene : null);
            }
            var coveredHeaders = headers.Where(header => legacy.Overlaps(header, 0)).ToList();
            if (coveredHeaders.Count == 0 || label.Y + label.Height > From(segment)) return legacy;

            // Only the unique first, non-overlapping phase gets this local adjustment.
            // Nested phases keep their authored bounds and the existing title policy.
            if (scene.Frames.Any(other => !ReferenceEquals(other, sourceSegment) && (From(other) <= From(segment)
                || (From(other) < To(segment) && To(other) > From(segment))))) return legacy;

            var candidate = label with { Y = Js.MaxOf(coveredHeaders.Select(header => header.Y + header.Height)) + 2 };
            var bottom = candidate.Y + candidate.Height;
            // The badge must still touch its own top border, before the first message;
            // moving it deep into the phase would name the wrong part of the timeline.
            if (candidate.Y > From(segment) || bottom < From(segment) || bottom > To(segment) - 2) return legacy;

            var obstacles = TitleObstacles(scene, sourceSegment);
            var placement = SegmentLabelPlacement(segment, candidate);
            if (!obstacles.Any(obstacle => placement.Overlaps(obstacle.Rect, 2))) return placement;
            return ClearHorizontalSlot(segment, candidate, obstacles) ?? legacy;
        }

        SegmentPlacement? ClearHorizontalSlot(JsonObject segment, Rect candidate, List<Obstacle> obstacles)
        {
            List<Rect> fallbackObstacles = [.. obstacles.Select(obstacle => obstacle.Rect), .. activationBars];
            // Every free interval on this strip starts at the left frame inset or just
            // beyond an obstacle. Scan those finite boundaries instead of pixel steps.
            var boundarySet = new JsSet<double>();
            boundarySet.Add(candidate.X);
            foreach (var rect in fallbackObstacles)
            {
                if (candidate.Y < rect.Y + rect.Height + 2 && rect.Y < candidate.Y + candidate.Height + 2) boundarySet.Add(rect.X + rect.Width + 2);
            }
            var boundaries = boundarySet.Where(x => x >= candidate.X && x + candidate.Width <= viewBox[0] - 48).ToList();
            Js.Sort(boundaries, (a, b) => a - b);
            foreach (var x in boundaries)
            {
                var shifted = SegmentLabelPlacement(segment, candidate with { X = x });
                if (!fallbackObstacles.Any(rect => shifted.Overlaps(rect, 2))) return shifted;
            }
            return null;
        }

        // Whether moving one message to `y` keeps it readable: inside the timeline,
        // 28px from messages sharing its horizontal span, and clear of every other
        // label, route and note. Used to offer only repairs that hold.
        bool MessageFitsAt(int messageIndex, double y)
        {
            // Single-message advice bypasses the schedule verifier, so it cannot make
            // an already inverted sequence usable.
            if (messages.Where((other, index) => index > 0 && Y(other) < Y(messages[index - 1])).Any()) return false;
            if (y < LifelineTop + 18) return false;
            var message = messages[messageIndex];
            var simultaneous = messages.Where(other => Y(other) == Y(message)).ToList();
            if (simultaneous.Count > 1)
            {
                // Colliding arrows can be separate rows even at the same authored y.
                if (simultaneous.Any(other => MessageGeometry(other) is null)) return false;
                var rows = GroupScheduleRows(simultaneous, CanShareScheduleRow);
                if (rows?.Any(row => row.Count == 1 && ReferenceEquals(simultaneous[row[0]], message)) != true) return false;
            }
            var moved = message.DeepClone().AsObject();
            moved["y"] = y;
            if (meta["viewBox"] is JsonArray)
            {
                if (y > MessageMaximumY(message) || ((readableMessages || IsSelf(message)) && NoteLayoutFor(moved)?.Bottom > noteFloor)) return false;
                if (CrowdsLegendFurther(MessageBottom(moved))) return false;
            }
            if (!PreservesMessageRegions(sequence, message, moved, NoteRect(message), NoteRect(moved), sequence)) return false;
            var (left, right) = MessageSpan(moved);
            var movedRects = MessageRects(moved);
            foreach (var segment in segments)
            {
                foreach (var edge in (string[])["from", "to"])
                {
                    var border = segment.Num(edge) ?? double.NaN;
                    if (MessageArrowYs(moved).Any(arrow => PhaseBorderCrowdsArrow(border, arrow))) return false;
                    if (SplitsLoop(moved, edge, border) && !SplitsLoop(message, edge, border)) return false;
                }
            }
            for (var otherIndex = 0; otherIndex < messages.Count; otherIndex++)
            {
                var other = messages[otherIndex];
                if (otherIndex == messageIndex || !HasY(other)) continue;
                // The input is ordered, so declaration order also breaks ties between rows.
                if (otherIndex < messageIndex ? y <= Y(other) : y >= Y(other)) return false;
                var (otherLeft, otherRight) = MessageSpan(other);
                var separation = y >= Y(other) ? y - RouteBottom(other) : Y(other) - RouteBottom(moved);
                if (separation < 28 && left < otherRight && otherLeft < right) return false;
                var otherRects = MessageRects(other);
                if (movedRects.Any(rect => otherRects.Any(otherRect => Geometry.RectsOverlap(rect, otherRect, 2)))) return false;
            }
            if (segments.Count == 0) return true;

            return SegmentTitlesFit(SegmentLabelScene([.. messages.Select((other, i) => i == messageIndex ? moved : other)]), movedRects);
        }

        bool SegmentEdgeFitsAt(int index, string edge, double value)
        {
            var segment = segments[index];
            var moved = segment.DeepClone().AsObject();
            moved[edge] = value;
            var authored = segment.Num(edge) ?? double.NaN;
            if (From(moved) < TopY || From(moved) >= To(moved)) return false;
            if (edge == "to" && meta["viewBox"] is JsonArray && (To(moved) > noteFloor || CrowdsLegendFurther(To(moved)))) return false;
            // Keep the same boundary order as MapScheduleBoundaries. Shared edges move together.
            if (segments.Concat(activations).Any(other => !ReferenceEquals(other, segment) && ((double[])[From(other), To(other)]).Any(boundary =>
                double.IsFinite(boundary) && authored.CompareTo(boundary) != value.CompareTo(boundary)))) return false;
            foreach (var message in messages)
            {
                if (MessageArrowYs(message).Any(y => PhaseBorderCrowdsArrow(value, y))) return false;
                if (RegionOrder(segment, Y(message)) != RegionOrder(moved, Y(message))) return false;
                if (SplitsLoop(message, edge, value) && !SplitsLoop(message, edge, authored)) return false;
                if (NoteRect(message) is not { } note) continue;
                if (!PreservesNoteSide(note, authored, note, value)) return false;
                // A border inside the reserved padding may still clear the rendered text.
                // Match collectSequenceNoteBorders and textBox for this stationary note.
                if (edge == "to" && Y(message) >= From(segment))
                {
                    var layout = NoteLayoutFor(message)!;
                    var bottom = layout.Baseline + (layout.Lines.Count - 1) * layout.LineHeight + layout.FontSize * 0.25;
                    bool Crosses(double y) => Y(message) < y && layout.Baseline - layout.FontSize < y && bottom > y + 0.5;
                    if (Crosses(value) && !Crosses(To(segment))) return false;
                }
            }
            // Either edge can change an inside title slot, including a neighbour's.
            return SegmentTitlesFit(FrameScene(originalScene!.Occupants, [.. segments.Select((frame, i) => i == index ? moved : frame)]), []);
        }

        public bool HitsNewHeader(int index, SegmentPlacement placement)
        {
            var original = SegmentLabelBox(segments[index]);
            return placement.Rects.Where((box, i) => headers.Any(header =>
                Geometry.RectsOverlap(box, header, 0) && !Geometry.RectsOverlap(original.Rects[i], header, 0))).Any();
        }

        bool SegmentTitlesFit(TitleScene scene, List<Rect> movedRects)
        {
            for (var index = 0; index < scene.Frames.Count; index++)
            {
                var segment = scene.Frames[index];
                var placement = SegmentLabelBox(segment, scene);
                var original = SegmentLabelBox(segments[index]);
                if (placement.Rects.Select((rect, i) => rect.X == original.Rects[i].X && rect.Y == original.Rects[i].Y).All(same => same))
                {
                    if (movedRects.Any(rect => placement.Overlaps(rect, 2))) return false;
                    continue;
                }
                // Check both earlier and later titles whenever this edit displaced one.
                if (placement.Right > viewBox[0] - 48) return false;
                if (HitsNewHeader(index, placement) || SegmentLabelBlocker(placement, scene) is not null) return false;
                if (scene.Frames.Any(other => !ReferenceEquals(other, segment)
                    && SegmentLabelBox(other, scene).Rects.Any(rect => placement.Overlaps(rect, 0)))) return false;
            }
            return true;
        }

        // The first occupant the segment label (or in standard, only its change pill)
        // still covers after its upward steps.
        Occupant? SegmentLabelBlocker(SegmentPlacement placement, TitleScene? scene = null)
        {
            IReadOnlyList<Rect> boxes = readableMessages ? placement.Rects : placement.Badge is { } pill ? [pill] : [];
            if (boxes.Count == 0) return null;
            return (scene ?? originalScene)!.Occupants.FirstOrDefault(occupant => boxes.Any(box => Geometry.RectsOverlap(box, occupant.Rect, 2)))
                ?? (placement.Badge is { } badge ? headerOccupants.FirstOrDefault(occupant => Geometry.RectsOverlap(badge, occupant.Rect, 0)) : null);
        }

        List<Pt> MessagePath(JsonObject message) =>
            MessageGeometry(message) is { Self: true } geometry ? geometry.Points
            : Has(message.Str("from")) && Has(message.Str("to"))
                ? [new Pt(Get(message.Str("from"))!.Cx, Y(message)), new Pt(Get(message.Str("to"))!.Cx, Y(message))]
                : [];

        // ---- Validation --------------------------------------------------------------
        public void ValidateSequence()
        {
            var problems = new List<string>();
            var diagnostics = new List<Diagnostic>();
            void Report(string problem, string code, JsonObject subject, JsonObject? evidence = null, IReadOnlyList<string>? supportedFixes = null)
            {
                problems.Add(problem);
                diagnostics.Add(new(code, Severity.Error, problem, subject, evidence ?? new JsonObject(), [.. supportedFixes ?? []], null));
            }
            void ReportHeight(string message) => Report(message, "sequence/timeline-height",
                new JsonObject { ["diagramType"] = "sequence", ["path"] = "/meta/viewBox" });
            if (participants.Count != participantList.Count)
            {
                foreach (var detail in DiagnosticSink.DuplicateDeclarationDiagnostics("sequence", "participants",
                    participantList.Select(participant => participant.Str("id")).ToList(), _ => "Participant ids must be unique."))
                {
                    problems.Add(detail.Message);
                    diagnostics.Add(detail);
                }
            }

            if (lifelineBottom - LifelineTop < 120)
                problems.Add($"viewBox height {N(viewBox[1])} leaves under 120px of timeline — set meta.viewBox[1] to at least {N(LifelineTop + 120 + 65)}.");

            foreach (var participant in participants.Values)
            {
                var participantIndex = participantList.FindIndex(entry => (entry.Str("id") ?? "undefined") == participant.Id);
                void ParticipantProblem(string field, string message, JsonObject evidence, IReadOnlyList<string> supportedFixes)
                {
                    problems.Add(message);
                    var subject = new JsonObject { ["diagramType"] = "sequence" };
                    if (participant.Source["id"] is { } nodeId) subject["nodeId"] = nodeId.DeepClone();
                    subject["path"] = $"/participants/{N(participantIndex)}/{field}";
                    var fullEvidence = new JsonObject { ["viewBoxWidth"] = viewBox[0], ["participantWidth"] = participantW };
                    foreach (var (key, value) in evidence) fullEvidence[key] = value?.DeepClone();
                    diagnostics.Add(new($"sequence/participant-{field}-overflow", Severity.Error, message, subject, fullEvidence, [.. supportedFixes], null));
                }
                IReadOnlyList<string> Fixes(string first) => columnFit == "fixed"
                    ? [first, "set meta.column_fit to \"spread\" if fixed coordinates are not required"]
                    : [first];
                var estLabelW = Utils.TextUnits(participant.Label) * 6.8;
                if (estLabelW > participantW + 6)
                {
                    var message = automaticWidth is not null
                        ? $"Label \"{S(participant.Label)}\" (~{N(Js.Round(estLabelW))}px) is wider than component \"{participant.Id}\" — shorten it to at most {N(Math.Floor((participantW + 6) / 6.8))} text units (CJK counts 2; {participantBoxWidthNote})."
                        : $"Label \"{S(participant.Label)}\" (~{N(Js.Round(estLabelW))}px) is wider than component \"{participant.Id}\" ({N(participantW)}px) — shorten the label or widen the participant box.";
                    var evidence = new JsonObject();
                    if (participant.Source["label"] is { } text) evidence["text"] = text.DeepClone();
                    evidence["requiredWidth"] = estLabelW;
                    evidence["availableWidth"] = participantW + 6;
                    ParticipantProblem("label", message, evidence, Fixes("shorten the participant label while preserving its role"));
                }
                var brandRailProblem = BrandMarks.BrandTopRailProblem(participant.Brand, participant.Id, participant.Label, participantW, 8, "Participant");
                if (brandRailProblem is not null) problems.Add(brandRailProblem);
                // sublabel renders as a single unwrapped <text>; shrink-to-fit handles the
                // ordinary case, this rejects what it cannot rescue.
                if (Truthy(participant.Sublabel))
                {
                    var availableTextW = TextFit.AvailableNodeTextWidth(participantW);
                    var minimumW = TextFit.MinimumNodeTextWidth(participant.Sublabel, readableSublabelMinimum);
                    if (minimumW > availableTextW)
                    {
                        var minimumDescription = automaticShowcase
                            ? $"{N(readableSublabelMinimum)}px minimum that stays readable on this {N(viewBox[0])}px canvas"
                            : $"{N(readableSublabelMinimum)}px legible minimum";
                        var message = $"Sublabel \"{participant.Sublabel}\" needs ~{N(Math.Ceiling(minimumW))}px at the {minimumDescription}, but participant \"{participant.Id}\" provides {N(availableTextW)}px — shorten the sublabel ({participantBoxWidthNote}).";
                        var evidence = new JsonObject
                        {
                            ["text"] = participant.Sublabel,
                            ["requiredWidth"] = minimumW,
                            ["availableWidth"] = availableTextW,
                            ["minimumFontPx"] = readableSublabelMinimum,
                        };
                        ParticipantProblem("sublabel", message, evidence,
                            Fixes("shorten the participant sublabel while preserving its role or protocol; move supplementary detail into a card"));
                    }
                }
            }

            for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
            {
                var message = messages[messageIndex];
                var label = message.Str("label");
                foreach (var (field, endpoint) in (ValueTuple<string, string>[])[("from", "source"), ("to", "target")])
                {
                    if (Has(message.Str(field))) continue;
                    var problem = $"Message \"{S(label)}\" references unknown {endpoint} \"{T(message[field])}\".";
                    var subject = new JsonObject { ["diagramType"] = "sequence", ["message"] = message["label"]?.DeepClone(), ["path"] = $"/messages/{N(messageIndex)}/{field}" };
                    if (message["from"] is { } from) subject["from"] = from.DeepClone();
                    if (message["to"] is { } to) subject["to"] = to.DeepClone();
                    var evidence = new JsonObject { ["endpoint"] = endpoint };
                    if (message[field] is { } unknown) evidence["unknownNodeId"] = unknown.DeepClone();
                    // addReferenceRepairs fills the candidates, the verified id and the fixes.
                    diagnostics.Add(new("sequence/unknown-endpoint", Severity.Error, problem, subject, evidence, [], null));
                    problems.Add(problem);
                }
                if (!HasY(message)) problems.Add($"Message \"{S(label)}\" must provide a numeric y.");
                var self = IsSelf(message);
                var maximumY = MessageMaximumY(message);
                JsonObject LoopSubject(string field)
                {
                    var subject = new JsonObject { ["diagramType"] = "sequence", ["path"] = $"/messages/{N(messageIndex)}/{field}" };
                    if (message["from"] is { } from) subject["from"] = from.DeepClone();
                    if (message["to"] is { } to) subject["to"] = to.DeepClone();
                    return subject;
                }
                if (Y(message) < LifelineTop + 18 || Y(message) > maximumY)
                {
                    var problem = $"Message \"{S(label)}\" sits outside the readable timeline — keep y between {N(LifelineTop + 18)} and {N(maximumY)}{(self ? " so its self-call loop stays inside the lifeline" : "")}.";
                    var below = Y(message) > maximumY;
                    if (below) ExceedsTimelineHeight = true;
                    if (self)
                    {
                        var requiredHeight = Math.Ceiling(Math.Max(Math.Max(RouteBottom(message) + 69, (NoteLayoutFor(message)?.Bottom ?? 0) + 45), legendHeight));
                        var evidence = new JsonObject
                        {
                            ["y"] = message["y"]!.DeepClone(), ["minimumY"] = LifelineTop + 18, ["maximumY"] = maximumY, ["loopHeight"] = SelfMessageLayout.Height,
                        };
                        if (below) evidence["requiredViewBoxHeight"] = requiredHeight;
                        Report(problem, "sequence/self-message-timeline", LoopSubject("y"), evidence,
                            below && discoverFixes ? [$"set /meta/viewBox/1 to {N(requiredHeight)}"] : []);
                    }
                    else if (below) ReportHeight(problem);
                    else problems.Add(problem);
                }
                if (!Has(message.Str("from")) || !Has(message.Str("to"))) continue;
                if (self)
                {
                    if (MessageGeometry(message) is not { } geometry) continue;
                    var neighbour = participantList.ElementAtOrDefault(IndexOf(message.Str("from"))!.Value + geometry.Direction);
                    var boundary = SelfMessageBoundary(neighbour is not null ? Get(neighbour.Str("id") ?? "undefined")!.Cx : null, geometry.Direction, viewBox[0]);
                    if (geometry.Direction * (geometry.Outer - boundary) > 0.0001)
                        Report($"Self-message \"{S(label)}\" does not fit beside participant \"{message.Str("from")}\" — increase meta.viewBox[0], use meta.column_fit \"spread\", or shorten the label while preserving its meaning.",
                            "sequence/self-message-space", LoopSubject("label"),
                            new JsonObject { ["outerX"] = geometry.Outer, ["boundaryX"] = boundary, ["direction"] = geometry.Direction, ["labelWidth"] = MessageLabelWidth(message) });
                }
                else
                {
                    var distance = Math.Abs(Get(message.Str("to"))!.Cx - Get(message.Str("from"))!.Cx);
                    if (distance < 60) problems.Add($"Message \"{S(label)}\" spans {N(Js.Round(distance))}px (minimum 60px) — give its participants more column distance.");
                }
            }

            var sink = ctx.Diagnostics;
            var relations = sequence["messages"];
            var endpointIds = new JsSet<string>();
            foreach (var id in participants.Keys) endpointIds.Add(id);
            // Participant headers are opaque nodes. Lifelines, activation bars, and
            // segment bands remain intentional pass-through geometry and are excluded.
            problems.AddRange(Geometry.CleanFlowProblems(sink, relations, participantBoxes, MessagePath, "sequence", "messages", "participant header",
                clearance: 0,
                routeHint: "move the message y below the participant headers or reorder participants"));
            problems.AddRange(Geometry.CleanCrossingProblems(sink, relations, endpointIds, MessagePath, "sequence", "messages",
                profile: gateProfile,
                routeHint: "separate the message y values; lifeline crossings remain allowed"));
            problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, relations, endpointIds, MessagePath, "sequence", "messages",
                profile: gateProfile,
                routeHint: "separate the message y values so unrelated messages do not visually merge"));
            problems.AddRange(Geometry.CleanBorderRunProblems(sink, relations, endpointIds, compositionFrames, MessagePath, "sequence", "messages",
                gateProfile,
                routeHint: "move the message y so it crosses a segment boundary perpendicularly or stays clearly inside the segment"));
            problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, relations, endpointIds, MessagePath, "sequence", "messages",
                gateProfile,
                routeHint: "increase participant spacing or simplify message routing so every turn has room to read"));

            // Vertical crowding only matters when the arrows share horizontal space;
            // disjoint arrows may legitimately run in parallel rows.
            var placed = messages.Select((message, index) => (Message: message, Index: index))
                .Where(entry => MessageGeometry(entry.Message) is not null)
                .Select(entry => (entry.Message, entry.Index, Span: MessageSpan(entry.Message), Bottom: RouteBottom(entry.Message)))
                .ToList();
            Js.Sort(placed, (a, b) => Y(a.Message) - Y(b.Message));
            for (var i = 0; i < placed.Count; i += 1)
            {
                var earlier = placed[i];
                var earlierLabel = earlier.Message.Str("label");
                for (var j = i + 1; j < placed.Count && Y(placed[j].Message) - earlier.Bottom < 28; j += 1)
                {
                    var (message, index, span, _) = placed[j];
                    if (earlier.Span.Left >= span.Right || span.Left >= earlier.Span.Right) continue;
                    var path = $"/messages/{N(index)}/y";
                    var subject = new JsonObject { ["diagramType"] = "sequence", ["path"] = path };
                    if (IsSelf(earlier.Message) || IsSelf(message))
                    {
                        var requiredY = earlier.Bottom + 28;
                        subject["from"] = message["from"]!.DeepClone();
                        subject["to"] = message["to"]!.DeepClone();
                        var evidence = new JsonObject();
                        if (earlier.Message["label"] is { } labelNode) evidence["earlierMessage"] = labelNode.DeepClone();
                        evidence["routeBottomY"] = earlier.Bottom;
                        evidence["y"] = message["y"]!.DeepClone();
                        evidence["requiredY"] = requiredY;
                        Report($"Messages \"{S(earlierLabel)}\" and \"{S(message.Str("label"))}\" crowd a self-call loop — leave at least 28px after the earlier route ends at y={N(earlier.Bottom)}, including room for the next label.",
                            "sequence/self-message-overlap", subject, evidence,
                            discoverFixes && MessageFitsAt(index, requiredY) ? [$"set {path} to {N(requiredY)}"] : []);
                    }
                    else
                    {
                        Report($"Messages \"{S(earlierLabel)}\" and \"{S(message.Str("label"))}\" are less than 28px apart and share horizontal space — spread their y values.",
                            "sequence/message-spacing", subject,
                            new JsonObject { ["otherMessageIndex"] = earlier.Index, ["minimumClearancePx"] = 28 });
                    }
                }
            }

            // Label masks can extend well past the arrow span, so check the actual
            // label rectangles too — tangent arrows with long labels still collide.
            var labelRects = messages.Select((m, messageIndex) => MessageLabelBox(m, messageIndex)).OfType<LabelRect>().ToList();
            for (var i = 0; i < labelRects.Count; i += 1)
            {
                for (var j = i + 1; j < labelRects.Count; j += 1)
                {
                    if (Geometry.RectsOverlap(labelRects[i], labelRects[j], -2))
                        Report($"Labels \"{S(labelRects[i].Label)}\" and \"{S(labelRects[j].Label)}\" overlap — spread their message y values or shorten the labels.",
                            "sequence/message-label-overlap",
                            new JsonObject { ["diagramType"] = "sequence", ["path"] = $"/messages/{N(labelRects[j].RelationIndex!.Value)}/y" },
                            new JsonObject { ["otherMessageIndex"] = labelRects[i].RelationIndex });
                }
            }
            problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, relations, labelRects, endpointIds, MessagePath, "sequence", "messages",
                gateProfile,
                routeHint: "spread the message y values, shorten the label, or reorder participants so the adjacent route stays visible"));
            problems.AddRange(Geometry.CleanLabelCanvasContainmentProblems(sink, labelRects, viewBox, "sequence", "messages",
                gateProfile,
                routeHint: "shorten the label, reorder participants, or enlarge meta.viewBox"));

            // A wrapped note keeps every character (#676), so a note that still reaches a
            // later message or the canvas bottom needs the diagram changed; authored y
            // values and viewBox stay as written. Standard also checks the canvas
            // limit for self-calls since their notes begin below the return leg.
            if (readableMessages || hasSelfMessages)
            {
                for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
                {
                    var message = messages[messageIndex];
                    if (!readableMessages && !IsSelf(message)) continue;
                    var note = NoteLayoutFor(message);
                    if (note is null) continue;
                    var label = message.Str("label");
                    var lines = note.Lines.Count == 1 ? "1 line" : $"{N(note.Lines.Count)} lines";
                    var bottom = Math.Ceiling(note.Bottom);
                    var ownRect = NoteRect(message)!.Value;
                    var subject = new JsonObject { ["diagramType"] = "sequence", ["message"] = message["label"]?.DeepClone(), ["path"] = $"/messages/{N(messageIndex)}/note" };
                    if (message["from"] is { } from) subject["from"] = from.DeepClone();
                    if (message["to"] is { } to) subject["to"] = to.DeepClone();
                    if (note.Bottom > noteFloor)
                    {
                        ExceedsTimelineHeight = true;
                        // A visible legend needs its own room below the note as well.
                        var requiredHeight = Math.Max(Math.Ceiling(viewBox[1] + note.Bottom - noteFloor), legendHeight);
                        var fix = meta["viewBox"].Truthy()
                            ? $"set /meta/viewBox/1 to {N(requiredHeight)}"
                            : $"set /meta/viewBox to [{N(viewBox[0])}, {N(requiredHeight)}]";
                        Report($"Note on message \"{S(label)}\" wraps to {lines} and ends at y={N(bottom)}, below the canvas content limit y={N(noteFloor)} — set meta.viewBox[1] to at least {N(requiredHeight)}, move the message up, or shorten the note.",
                            "sequence/note-canvas-limit", subject,
                            new JsonObject
                            {
                                ["lines"] = note.Lines.Count, ["note"] = Bounds(ownRect), ["canvasLimitY"] = noteFloor,
                                ["viewBoxHeight"] = viewBox[1], ["requiredViewBoxHeight"] = requiredHeight,
                            },
                            [fix]);
                    }
                    if (!readableMessages) continue;
                    var blockers = new List<Blocker>();
                    for (var otherIndex = 0; otherIndex < messages.Count; otherIndex++)
                    {
                        var other = messages[otherIndex];
                        // Keep a simultaneous pair together and report its overlap once.
                        if (otherIndex > messageIndex && SimultaneousSelfCalls(message, other))
                        {
                            if (SimultaneousNotesOverlap(note, NoteLayoutFor(other))) blockers.Add(new(other, otherIndex, "note", NoteRect(other)!.Value));
                            continue;
                        }
                        if (!HasY(other) || Y(other) <= Y(message)) continue;
                        var hit = NoteObstacles(other, NoteRect(other)).FirstOrDefault(entry => entry.Rect is { } rect && NoteHits(note, rect));
                        if (hit.Rect is { } hitRect) blockers.Add(new(other, otherIndex, hit.Kind, hitRect));
                    }
                    Js.Sort(blockers, (a, b) => Y(a.Message) - Y(b.Message));
                    if (blockers.Count == 0) continue;
                    var blocker = blockers[0];
                    var simultaneous = Y(blocker.Message) == Y(message);
                    var blockerPath = $"/messages/{N(blocker.Index)}/{(simultaneous ? "note" : "y")}";
                    var blockerLabel = blocker.Message.Str("label");
                    var blockerEvidence = new JsonObject { ["message"] = blocker.Message["label"]?.DeepClone(), ["path"] = blockerPath };
                    if (blocker.Message["y"] is { } blockerY) blockerEvidence["y"] = blockerY.DeepClone();
                    blockerEvidence["kind"] = blocker.Kind;
                    blockerEvidence["bounds"] = Bounds(blocker.Rect);
                    var noteEvidence = new JsonObject { ["lines"] = note.Lines.Count, ["note"] = Bounds(ownRect), ["blocker"] = blockerEvidence };
                    if (simultaneous)
                    {
                        Report($"Note on message \"{S(label)}\" overlaps the note on simultaneous message \"{S(blockerLabel)}\" — shorten a note or give both notes more horizontal room.",
                            "sequence/note-overlap", subject, noteEvidence);
                        continue;
                    }
                    var requiredY = Math.Ceiling(note.Bottom + 22);
                    noteEvidence["requiredY"] = requiredY;
                    Report($"Note on message \"{S(label)}\" wraps to {lines} (down to y={N(bottom)}) and reaches message \"{S(blockerLabel)}\" at y={T(blocker.Message["y"])} — move \"{S(blockerLabel)}\" and later messages down so it sits at y={N(requiredY)} or below, or shorten the note.",
                        "sequence/note-overlap", subject, noteEvidence,
                        discoverFixes && MessageFitsAt(blocker.Index, requiredY) ? [$"set {blockerPath} to {N(requiredY)}"] : []);
                }
            }

            for (var segmentIndex = 0; segmentIndex < segments.Count; segmentIndex++)
            {
                var segment = segments[segmentIndex];
                var label = segment.Str("label");
                if (To(segment) <= From(segment))
                    problems.Add($"Segment \"{S(label)}\" has invalid y range (from {T(segment["from"])} to {T(segment["to"])}) — \"to\" must be greater than \"from\".");
                if (From(segment) < TopY || To(segment) > lifelineBottom + 20)
                {
                    var problem = $"Segment \"{S(label)}\" extends outside the canvas — keep its y range between {N(TopY)} and {N(lifelineBottom + 20)}.";
                    if (To(segment) > lifelineBottom + 20)
                    {
                        ExceedsTimelineHeight = true;
                        ReportHeight(problem);
                    }
                    else problems.Add(problem);
                }
                // A frame edge may pass behind a masked message label, but an edge that
                // runs along the arrow itself leaves the reader unable to tell which phase
                // the message belongs to.
                if (readableMessages)
                {
                    foreach (var edge in (string[])["from", "to"])
                    {
                        var border = segment.Num(edge) ?? double.NaN;
                        for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
                        {
                            var message = messages[messageIndex];
                            if (!HasY(message)) continue;
                            var crowded = MessageArrowYs(message).Where(y => PhaseBorderCrowdsArrow(border, y)).ToList();
                            if (crowded.Count == 0) continue;
                            var arrowY = crowded[0];
                            var path = $"/segments/{N(segmentIndex)}/{edge}";
                            var (above, value) = ClearMessageEdge(message, edge, border);
                            var move = discoverFixes && SegmentEdgeFitsAt(segmentIndex, edge, value)
                                ? $"to {N(value)} to leave the message {(above ? "above" : "below")} it" : null;
                            var advice = move is not null ? $"move the edge {move}"
                                : "adjust message spacing and phase boundaries together to preserve phase membership and clear the arrows";
                            var evidence = new JsonObject();
                            if (segment["label"] is { } segmentLabel) evidence["segmentLabel"] = segmentLabel.DeepClone();
                            evidence["edge"] = edge;
                            evidence["borderY"] = segment[edge]!.DeepClone();
                            evidence["messageIndex"] = messageIndex;
                            if (message["label"] is { } messageLabel) evidence["messageLabel"] = messageLabel.DeepClone();
                            evidence["messageY"] = arrowY;
                            evidence["minimumClearancePx"] = SEGMENT_CLEARANCE;
                            Report($"Segment \"{S(label)}\" {(edge == "from" ? "top" : "bottom")} edge at y {T(segment[edge])} runs along message \"{S(message.Str("label"))}\" (arrow at y {N(arrowY)}) — {advice}.",
                                "sequence/segment-message-border-run",
                                new JsonObject { ["diagramType"] = "sequence", ["collection"] = "segments", ["index"] = segmentIndex, ["path"] = path },
                                evidence, move is not null ? [$"set {path} {move}"] : []);
                        }
                    }
                }
                var placement = SegmentLabelBox(segment);
                var labelBox = placement.Label;
                var badge = placement.Badge;
                static List<(string Kind, Rect Rect)> Parts(SegmentPlacement p) =>
                    p.Badge is { } pill ? [("label", p.Label), ("change badge", pill)] : [("label", p.Label)];
                var ownParts = Parts(placement);
                for (var index = segmentIndex + 1; index < segments.Count; index += 1)
                {
                    var other = segments[index];
                    var otherParts = Parts(SegmentLabelBox(other));
                    (string OwnKind, Rect OwnRect, string OtherKind, Rect OtherRect)? collision = null;
                    foreach (var (ownKind, ownRect) in ownParts)
                    {
                        var hit = otherParts.FindIndex(part => Geometry.RectsOverlap(ownRect, part.Rect, 0));
                        if (hit < 0) continue;
                        collision = (ownKind, ownRect, otherParts[hit].Kind, otherParts[hit].Rect);
                        break;
                    }
                    if (collision is not { } c) continue;
                    var ownPath = c.OwnKind == "change badge" ? $"/segments/{N(segmentIndex)}/change" : $"/segments/{N(segmentIndex)}/label";
                    var otherPath = c.OtherKind == "change badge" ? $"/segments/{N(index)}/change" : $"/segments/{N(index)}/label";
                    var overlapMessage = c.OwnKind == "label" && c.OtherKind == "label"
                        ? $"Segment labels \"{S(label)}\" and \"{S(other.Str("label"))}\" overlap — leave more room between the segments' messages near their shared border, or shorten a label."
                        : $"Segment \"{S(label)}\" {c.OwnKind} and segment \"{S(other.Str("label"))}\" {c.OtherKind} overlap — leave more room between the segments near their shared border, or shorten a label.";
                    Report(overlapMessage,
                        "sequence/segment-title-overlap",
                        new JsonObject
                        {
                            ["diagramType"] = "sequence", ["collection"] = "segments", ["index"] = segmentIndex,
                            ["segment"] = segment["label"]?.DeepClone(), ["path"] = ownPath, ["otherPath"] = otherPath,
                        },
                        new JsonObject
                        {
                            ["part"] = c.OwnKind,
                            ["path"] = ownPath,
                            ["segmentPath"] = $"/segments/{N(segmentIndex)}",
                            ["bounds"] = Bounds(c.OwnRect),
                            ["other"] = new JsonObject
                            {
                                ["segment"] = other["label"]?.DeepClone(), ["index"] = index, ["part"] = c.OtherKind, ["path"] = otherPath,
                                ["segmentPath"] = $"/segments/{N(index)}", ["bounds"] = Bounds(c.OtherRect),
                            },
                        },
                        [
                            "Leave more room between the segments near their shared border.",
                            $"Shorten /segments/{N(segmentIndex)}/label while preserving its phase meaning.",
                            $"Shorten /segments/{N(index)}/label while preserving its phase meaning.",
                        ]);
                }
                var availableWidth = Math.Max(0, viewBox[0] - 48 - labelBox.X);
                var right = placement.Right;
                if (right > viewBox[0] - 48)
                {
                    var requiredWidth = Math.Ceiling(right + 48);
                    problems.Add($"Segment \"{S(label)}\" label (~{N(Js.Round(right - labelBox.X))}px) exceeds the segment frame's available width ({N(availableWidth)}px) — shorten the label or increase meta.viewBox[0] to at least {N(requiredWidth)}.");
                }
                // Segment labels are drawn above messages and notes and step up to stay
                // clear of them. Showcase checks all titles; change pills also need clearance.
                var covered = SegmentLabelBlocker(placement);
                if (covered is not null)
                {
                    // Offer candidate starts whose label and badge land clear inside the segment.
                    var clearCandidates = new List<double>();
                    for (var distance = 1; discoverFixes && distance <= 300 && clearCandidates.Count < 4; distance += 1)
                    {
                        foreach (var candidate in (double[])[From(segment) + distance, From(segment) - distance])
                        {
                            if (candidate < TopY || candidate >= To(segment)) continue;
                            if (!messages.All(m => !HasY(m) || Y(m) == From(segment) || (Y(m) < From(segment)) == (Y(m) < candidate))) continue;
                            if (hasSelfMessages && messages.Any(m => SplitsLoop(m, "from", candidate) && !SplitsLoop(m, "from", From(segment)))) continue;
                            if (readableMessages && messages.Any(m => HasY(m) && MessageArrowYs(m).Any(y => PhaseBorderCrowdsArrow(candidate, y)))) continue;
                            var moved = segment.DeepClone().AsObject();
                            moved["from"] = candidate;
                            var movedPlacement = PlaceSegmentLabel(moved, segment, originalScene!);
                            if (SegmentLabelBlocker(movedPlacement) is not null) continue;
                            if (movedPlacement.Right > viewBox[0] - 48) continue;
                            if (segments.Where((_, index) => index != segmentIndex)
                                .Any(other => SegmentLabelBox(other).Rects.Any(rect => movedPlacement.Overlaps(rect, 0)))) continue;
                            clearCandidates.Add(candidate);
                            if (clearCandidates.Count >= 4) break;
                        }
                    }
                    var fromPath = $"/segments/{N(segmentIndex)}/from";
                    // renderSequence keeps only a candidate whose re-render passes repairOutputIsClean (DiscoverFixes).
                    SegmentClearCandidates.Set(fromPath, clearCandidates);
                    var blocker = covered.Message is { } coveredMessage
                        ? $"the {covered.Kind} of message \"{S(coveredMessage.Str("label"))}\""
                        : $"participant header \"{covered.Participant}\"";
                    var fix = covered.Message is not null
                        ? $" or that message so they are further apart{(covered.Kind == "note" ? ", or shorten the note" : "")}"
                        : " or shorten its label";
                    var coveredEvidence = new JsonObject { ["kind"] = covered.Kind };
                    if (covered.Message is not null) coveredEvidence["message"] = covered.Message["label"]?.DeepClone();
                    else coveredEvidence["participant"] = covered.Participant;
                    coveredEvidence["path"] = covered.Path;
                    coveredEvidence["bounds"] = Bounds(covered.Rect);
                    var labelEvidence = new JsonObject { ["label"] = Bounds(labelBox) };
                    if (badge is { } badgeRect) labelEvidence["badge"] = Bounds(badgeRect);
                    labelEvidence["attempts"] = 4;
                    labelEvidence["covered"] = coveredEvidence;
                    Report($"Segment \"{S(label)}\" {(badge is not null ? "label or change badge" : "label")} would cover {blocker} — move the segment start (from: {T(segment["from"])}){fix}.",
                        "sequence/segment-label-overlap",
                        new JsonObject { ["diagramType"] = "sequence", ["segment"] = segment["label"]?.DeepClone(), ["path"] = fromPath },
                        labelEvidence,
                        clearCandidates.Count > 0 ? [$"set {fromPath} to {N(clearCandidates[0])}"] : []);
                }
            }

            for (var index = 0; index < activations.Count; index++)
            {
                var activation = activations[index];
                var knownParticipant = Has(activation.Str("participant"));
                var participantText = T(activation["participant"]);
                if (!knownParticipant)
                {
                    var evidence = new JsonObject();
                    if (activation["participant"] is { } unknown) evidence["unknownParticipantId"] = unknown.DeepClone();
                    // addReferenceRepairs fills `candidates` (oneEditAway) and the verified id.
                    evidence["candidates"] = new JsonArray();
                    Report($"Activation references unknown participant \"{participantText}\".",
                        "sequence/unknown-activation-participant",
                        new JsonObject { ["diagramType"] = "sequence", ["path"] = $"/activations/{N(index)}/participant" },
                        evidence,
                        ["Check the source for the intended participant for this activation."]);
                }
                if (To(activation) <= From(activation)) problems.Add($"Activation for \"{participantText}\" has invalid time range — \"to\" must be greater than \"from\".");
                JsonObject ActivationEvidence()
                {
                    var evidence = new JsonObject();
                    foreach (var key in (string[])["participant", "from", "to"])
                        if (activation[key] is { } value) evidence[key] = value.DeepClone();
                    return evidence;
                }
                if (knownParticipant && To(activation) > From(activation) && From(activation) < LifelineTop)
                {
                    var evidence = ActivationEvidence();
                    evidence["lifelineTop"] = LifelineTop;
                    Report($"Activation for \"{participantText}\" starts at y={T(activation["from"])}, above the lifeline top y={N(LifelineTop)}.",
                        "sequence/activation-start",
                        new JsonObject { ["diagramType"] = "sequence", ["path"] = $"/activations/{N(index)}/from" },
                        evidence,
                        [$"Keep the activation start at or below y={N(LifelineTop)} on the lifeline."]);
                }
                if (meta["viewBox"] is JsonArray && knownParticipant
                    && To(activation) > From(activation) && To(activation) > lifelineBottom)
                {
                    ExceedsTimelineHeight = true;
                    var evidence = ActivationEvidence();
                    evidence["lifelineBottom"] = lifelineBottom;
                    evidence["viewBoxHeight"] = viewBox[1];
                    evidence["requiredViewBoxHeight"] = timelineRequiredHeight;
                    Report($"Activation for \"{participantText}\" ends at y={T(activation["to"])}, beyond the lifeline bottom y={N(lifelineBottom)}.",
                        "sequence/timeline-height",
                        new JsonObject { ["diagramType"] = "sequence", ["path"] = $"/activations/{N(index)}/to" },
                        evidence,
                        ["Keep the activation within the timeline or grow the canvas to preserve its timing."]);
                }
            }

            if (participantList.Count > 0)
            {
                var lastParticipant = Get(participantList[^1].Str("id") ?? "undefined")!;
                if (lastParticipant.Cx + participantW / 2 > viewBox[0] - 40)
                {
                    var requiredWidth = Math.Ceiling(lastParticipant.Cx + participantW / 2 + 40);
                    Report($"Participants exceed viewBox width ({N(viewBox[0])}px) — set meta.viewBox[0] to at least {N(requiredWidth)}.",
                        "sequence/participant-canvas-width",
                        new JsonObject { ["diagramType"] = "sequence", ["path"] = "/meta/viewBox" },
                        new JsonObject { ["viewBoxWidth"] = viewBox[0], ["requiredViewBoxWidthPx"] = requiredWidth, ["columnFit"] = columnFit },
                        ["Grow /meta/viewBox width to fit every participant without dropping lifelines."]);
                }
            }

            // Showcase must not silently drop the implicit legend because late content
            // leaves no room for it; give the exact canvas height instead.
            if (readableMessages && !meta.ContainsKey("legend") && legendHeight > viewBox[1] && LegendOverflowsVertically(contentBottom))
            {
                ExceedsTimelineHeight = true;
                ReportHeight($"Sequence content ends at y={N(contentBottom)}, leaving no room for the legend below it — set meta.viewBox[1] to at least {N(legendHeight)} or omit meta.viewBox so the canvas grows.");
            }

            if (problems.Count > 0)
            {
                throw sink.ThrowDiagnosticProblems("Sequence layout validation failed", problems,
                    subject: new JsonObject { ["diagramType"] = "sequence" },
                    details: diagnostics);
            }
        }

        // ---- Schedule repair ---------------------------------------------------------
        // canShareScheduleRow (render-sequence.mjs:1661-1664). Only called on messages whose geometry resolves.
        public bool CanShareScheduleRow(JsonObject a, JsonObject b) =>
            !Geometry.RectsOverlap(MessageRouteBox(a)!.Value, MessageRouteBox(b)!.Value)
            && !Geometry.RectsOverlap(LabelRectOf(a)!.Value, LabelRectOf(b)!.Value);

        // proposeSchedule (render-sequence.mjs:1666-1758): new y values row by row, then the region boundaries mapped onto them.
        // `originalNotes`: the notes on the authored canvas, when this scene is its renderer-sized twin.
        public (JsonObject Candidate, List<RepairChange> Changes)? ProposeSchedule(List<List<int>> rows, double rowGap, List<Rect?>? originalNotes = null)
        {
            var ys = messages.Select(Y).ToList();
            var newY = ys.ToList();
            var obstacles = messages.Select(message => NoteObstacles(message, NoteRect(message))
                .Select(entry => entry.Rect is { } rect ? rect with { Y = rect.Y - Y(message) } : (Rect?)null).ToArray()).ToList();
            var spans = messages.Select(message =>
            {
                var xs = MessagePath(message).Select(point => point.X).ToList();
                Js.Sort(xs, (a, b) => a - b);
                return xs;
            }).ToList();
            double routeClearance = readableMessages ? 4 : 2;

            double Spacing(int i, int j)
            {
                var (left, right) = (spans[i][0], spans[i][1]);
                var (otherLeft, otherRight) = (spans[j][0], spans[j][1]);
                if (left < otherRight && otherLeft < right) return 28;
                var label = obstacles[i][0]!.Value;
                var otherLabel = obstacles[j][0]!.Value;
                return Geometry.RectsOverlap(label, otherLabel, -2) ? label.Height - 2 : 0;
            }

            double VerticalRouteClearance(Rect label, List<double> span)
            {
                var gap = Math.Max(Math.Max(0, label.X - span[1]), span[0] - label.X - label.Width);
                return gap < routeClearance ? Math.Sqrt(routeClearance * routeClearance - gap * gap) : 0;
            }

            double ClearsEarlierMessage(int i, int j, double y)
            {
                var label = obstacles[i][0]!.Value;
                var note = obstacles[i][2];
                var otherLabel = obstacles[j][0]!.Value;
                var routeGap = VerticalRouteClearance(label, spans[j]);
                var labelGap = VerticalRouteClearance(otherLabel, spans[i]);
                var earlier = newY[i];
                y = Math.Max(y, earlier + label.Y + label.Height + routeGap);
                if (labelGap != 0 && !double.IsNaN(labelGap) && y + otherLabel.Y + otherLabel.Height > earlier - labelGap + 0.0001)
                    y = Math.Max(y, earlier - otherLabel.Y + labelGap);
                if (note is not { } noteRect) return y;
                var top = noteRect.Y + earlier;
                var movedNote = noteRect with { Y = top };
                if (!obstacles[j].Any(rect => rect is { } other && Geometry.RectsOverlap(movedNote, other with { Y = other.Y + y }, 2))) return y;
                return Math.Ceiling(top + noteRect.Height + 22);
            }

            var scheduled = new List<int>();
            foreach (var row in rows)
            {
                var originalY = ys[row[0]];
                var y = originalY;
                if (scheduled.Count > 0)
                {
                    var previous = scheduled[^1];
                    var gap = MinimumRowGap(originalY - ys[previous], rowGap);
                    y = Math.Max(y, newY[previous] + gap);
                    // Disjoint arrows can sit closer than a frame separating their phases.
                    if (readableMessages && segments.Any(segment => RegionOrder(segment, ys[previous]) != RegionOrder(segment, originalY)))
                        y = Math.Max(y, newY[previous] + 2 * SEGMENT_CLEARANCE);
                    // A subpixel gap can round to zero at the new, larger coordinate.
                    if (gap > 0 && y == newY[previous]) y += rowGap;
                }
                foreach (var j in row)
                {
                    foreach (var i in scheduled) y = Math.Max(y, newY[i] + Spacing(i, j));
                }
                // A shift can enter another label or note's range. Once past an
                // obstacle, a group can only move farther away from it.
                double previousY;
                do
                {
                    previousY = y;
                    foreach (var i in scheduled)
                    {
                        foreach (var j in row) y = Math.Max(y, ClearsEarlierMessage(i, j, y));
                    }
                } while (y > previousY);
                foreach (var i in row) newY[i] = y;
                scheduled.AddRange(row);
            }

            var boundaries = MapScheduleBoundaries(sequence, [.. scheduled.Select(i => ys[i])], [.. scheduled.Select(i => newY[i])],
                [.. scheduled.Select(i => obstacles[i][2])], readableMessages, originalNotes);
            if (boundaries is null) return null;
            var changes = new List<RepairChange>();
            var candidate = ctx.Brands.CloneDiagramWithBrandMarks(ctx.Type, sequence);
            void Replace(JsonNode target, string field, string path, double oldValue, double value)
            {
                if (value == oldValue) return;
                changes.Add(RepairChange.Replace(path, value));
                target[field] = value;
            }
            var candidateMessages = candidate["messages"]!.AsArray();
            for (var i = 0; i < messages.Count; i++) Replace(candidateMessages[i]!, "y", $"/messages/{N(i)}/y", Y(messages[i]), newY[i]);
            foreach (var collection in (string[])["segments", "activations"])
            {
                if (!sequence[collection].Truthy()) continue;
                var regions = Objects(sequence[collection]);
                for (var i = 0; i < regions.Count; i++)
                {
                    var (from, to) = (From(regions[i]), To(regions[i]));
                    Replace(candidate[collection]![i]!, "from", $"/{collection}/{N(i)}/from", from, boundaries.Get(from)!.Y);
                    Replace(candidate[collection]![i]!, "to", $"/{collection}/{N(i)}/to", to, boundaries.Get(to)!.Y);
                }
            }
            return changes.Count > 0 ? (candidate, changes) : null;
        }

        // ---- Rendering ---------------------------------------------------------------
        string RenderParticipant(Participant participant)
        {
            var type = participant.Type ?? "";
            var fill = Geometry.ComponentFill.TryGetValue(type, out var f) ? f : "c-external";
            var hasSub = participant.Sublabel is not null && participant.Sublabel != "";
            var labelFontSize = TextFit.FittedNodeFontSize(participant.Label, BrandMarks.BrandLabelFitWidth(participant.Brand, participantW), 11, 8);
            // Fitting a smaller title moves its top down; lift the whole text block equally.
            var fittedTextOffset = (11 - labelFontSize) / 2;
            var sublabelFontSize = hasSub ? TextFit.FittedNodeFontSize(participant.Sublabel, participantW, readableSublabelPreferred, readableSublabelMinimum) : 0;
            var labelY = TopY + (hasSub ? ParticipantLabelY : ParticipantSingleLabelY) - fittedTextOffset;
            var sublabelY = TopY + ParticipantSublabelY - fittedTextOffset;
            var sub = hasSub
                ? $"\n          <text data-detail=\"context\" x=\"{N(participant.Cx)}\" y=\"{N(sublabelY)}\" class=\"t-muted\" font-size=\"{N(sublabelFontSize)}\" text-anchor=\"middle\">{Utils.Esc(participant.Sublabel)}</text>"
                : "";
            var brand = participant.Brand is { } mark ? BrandMarks.RenderBrandMark(mark, participant.X + participantW - 22, TopY + 6) : "";
            var label = participant.Label ?? "";
            // drilldowns / href 简写一并解析：单目标会包 <a> + 角标，多目标只写 Passport 属性
            var source = participant.Source;
            var drilldowns = SvgAttrs.ResolveNodeDrilldowns(source["drilldowns"], source["href"], source["label"]);
            var passport = new JsonObject();
            if (source["type"] is { } kind) passport["kind"] = kind.DeepClone();
            if (source["sublabel"] is { } sublabelNode) passport["sublabel"] = sublabelNode.DeepClone();
            passport["context"] = ctx.Locale.Translate(locale, "node.context.sequence");
            passport["drilldowns"] = drilldowns.DeepClone();
            if (source["href"] is { } href) passport["href"] = href.DeepClone();
            if (BrandMarks.BrandMetadataFor(participant.Brand) is { } brandMetadata)
                foreach (var (key, value) in brandMetadata) passport[key] = value?.DeepClone();
            var drilldownMark = drilldowns.Count > 0 ? $"\n          {SvgAttrs.RenderDrilldownMark(participant.X, TopY, participantW, ParticipantH)}" : "";
            const double tileInset = 5;
            const double tileSize = 12;
            var tileOrigin = Js.Round((tileInset + tileSize / 6) * 100) / 100;
            var sigil = Utils.RenderSemanticSigil(type, Js.Round((participant.X + tileOrigin) * 100) / 100, Js.Round((TopY + tileOrigin) * 100) / 100,
                icon: participant.Source.Str("icon"), badgeSize: tileSize);
            Rect?[] avoid =
            [
                sigil.Length > 0 ? new Rect(participant.X + tileInset, TopY + tileInset, tileSize, tileSize) : (Rect?)null,
                ChangeMarks.CentredTextBox(participant.Cx, labelY, labelFontSize, participant.Label),
                hasSub ? (Rect?)ChangeMarks.CentredTextBox(participant.Cx, sublabelY, sublabelFontSize, participant.Sublabel) : null,
            ];
            var badgePos = ChangeMarks.NodeChangeBadgePos(new Rect(participant.X, TopY, participantW, ParticipantH), rx: 8,
                rightInset: brand.Length > 0 ? 26 : 0, avoid: avoid);
            var changeBadge = ChangeMarks.RenderChangeBadge(source, badgePos.X, badgePos.Y);
            var badge = changeBadge.Length > 0 ? $"\n          {changeBadge}" : "";
            return SvgAttrs.WrapSingleChildAnchor($"        <g {SvgAttrs.FocusNodeAttrs(participant.Id, label, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, source)} data-node-card=\"\">\n"
                + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
                + $"          <rect x=\"{N(participant.X)}\" y=\"{N(TopY)}\" width=\"{N(participantW)}\" height=\"{N(ParticipantH)}\" rx=\"8\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(participant.X)}\" y=\"{N(TopY)}\" width=\"{N(participantW)}\" height=\"{N(ParticipantH)}\" rx=\"8\" class=\"{fill}\"{SvgAttrs.AnimateAttr(meta, "node", participant.Index)} stroke-width=\"1.5\"/>\n"
                + $"          {sigil}{(brand.Length > 0 ? $"\n          {brand}" : "")}\n"
                + $"          <text data-node-label=\"\"{(hasSub ? " data-detail-anchor=\"\"" : "")} x=\"{N(participant.Cx)}\" y=\"{N(labelY)}\" class=\"t-primary\" font-size=\"{N(labelFontSize)}\" font-weight=\"600\" text-anchor=\"middle\">{Utils.Esc(participant.Label)}</text>{sub}{drilldownMark}{badge}\n"
                + "        </g>", drilldowns);
        }

        // Lifelines never enter the legend band. The legend is placed below all
        // timeline content, so stopping above its title still reaches every message.
        double LifelineEnd()
        {
            var legend = Legend.MeasureLegend(ctx.Diagnostics, legendEntries, LegendLayoutFor());
            return legend?.TitleY is not { } titleY ? lifelineBottom : Math.Min(lifelineBottom, titleY - 22);
        }

        string RenderLifeline(Participant participant, double end) =>
            $"        <path d=\"M {N(participant.Cx)} {N(LifelineTop)} L {N(participant.Cx)} {N(end)}\" class=\"a-default\" stroke-width=\"0.8\" stroke-dasharray=\"3,7\"/>";

        string RenderSegment(JsonObject segment, int index) =>
            $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"segment\" data-composition-frame-id=\"{N(index)}\"{ChangeMarks.ChangeFrameAttrs(changeReview, SegmentFrame(segment))} x=\"48\" y=\"{T(segment["from"])}\" width=\"{N(viewBox[0] - 96)}\" height=\"{N(To(segment) - From(segment))}\" rx=\"10\" class=\"c-lane\" stroke-width=\"1\"/>";

        string RenderSegmentLabel(JsonObject segment, int index)
        {
            var placement = SegmentLabelBox(segment);
            var label = placement.Label;
            var badge = placement.BadgePos is { } badgePos ? ChangeMarks.RenderChangeBadge(segment, badgePos.X, badgePos.Y) : "";
            return $"        <g data-graph-role=\"segment-label\" data-segment-id=\"{N(index)}\"{ChangeMarks.ChangeFrameAttrs(changeReview, SegmentFrame(segment))}>\n"
                + $"          <rect x=\"{N(label.X)}\" y=\"{N(label.Y)}\" width=\"{N(label.Width)}\" height=\"{N(label.Height)}\" rx=\"3\" class=\"c-mask\"/>\n"
                + $"          <text x=\"{N(label.X + 6)}\" y=\"{N(label.Y + 13)}\" class=\"t-muted\" font-size=\"9\" font-weight=\"600\">{Utils.Esc(segment.Str("label"))}</text>{(badge.Length > 0 ? $"\n          {badge}" : "")}\n"
                + "        </g>";
        }

        string RenderActivation(JsonObject activation)
        {
            var participant = Get(activation.Str("participant"))!;
            // In a change review colour means change, so activation bars stay neutral.
            var fill = changeReview.Active ? "c-activation-review"
                : Geometry.ComponentFill.TryGetValue(activation.Str("type") ?? "", out var activationFill) ? activationFill
                : Geometry.ComponentFill.TryGetValue(participant.Type ?? "", out var participantFill) ? participantFill : "c-external";
            var (x, _, width, height) = ActivationRect(activation)!.Value;
            return $"        <rect x=\"{N(x)}\" y=\"{T(activation["from"])}\" width=\"{N(width)}\" height=\"{N(height)}\" rx=\"3\" class=\"c-mask\"/>\n"
                + $"        <rect x=\"{N(x)}\" y=\"{T(activation["from"])}\" width=\"{N(width)}\" height=\"{N(height)}\" rx=\"3\" class=\"{fill}\" stroke-width=\"1\"/>";
        }

        string MessageLabel(JsonObject message)
        {
            var box = MessageLabelBox(message)!;
            // A colored line gets a label in the same color, as in the legend swatches.
            // Gray lines (default and return) keep the readable muted text color.
            var variant = message.Str("variant");
            var accent = variant is "emphasis" or "security" or "dashed" ? Geometry.EdgeLabelAccent(variant) : "t-muted";
            return "        <g data-detail=\"context\">\n"
                + $"          <rect x=\"{N(box.X)}\" y=\"{N(box.Y)}\" width=\"{N(box.Width)}\" height=\"{N(box.Height - 4)}\" rx=\"3\" class=\"c-mask\"/>\n"
                + $"          <text x=\"{N(box.X + box.Width / 2)}\" y=\"{N(box.Y + 10)}\" class=\"{accent}\" font-size=\"{N(messageFontSize)}\" text-anchor=\"middle\">{ChangeMarks.RenderChangeEdgePrefix(message)}{Utils.Esc(message.Str("label"))}</text>\n"
                + "        </g>";
        }

        string NoteBackdrop(JsonObject message)
        {
            if (NoteRect(message) is not { } note) return "";
            var box = new Rect(note.X - 2, note.Y - 2, note.Width + 4, note.Height + 4);
            var crossed = segments.Any(segment => ((double[])[From(segment), To(segment)])
                .Any(border => border >= box.Y && border <= box.Y + box.Height));
            if (!crossed) return "";
            // The backdrop clears decorative frames, never another message. Standard
            // quality can retain overlapping annotations that showcase rejects.
            var coversMessage = messages.Any(other => !ReferenceEquals(other, message)
                && MessageRects(other).Any(rect => Geometry.RectsOverlap(box, rect, 0)));
            if (coversMessage) return "";
            return $"\n        <rect data-detail=\"context\" data-graph-role=\"message-note-background\" x=\"{N(box.X)}\" y=\"{N(box.Y)}\" width=\"{N(box.Width)}\" height=\"{N(box.Height)}\" rx=\"2\" class=\"c-mask\" pointer-events=\"none\"/>";
        }

        string RenderMessage(JsonObject message, int index)
        {
            var points = MessageGeometry(message)!.Points;
            var variant = Truthy(message.Str("variant")) ? message.Str("variant")! : "default";
            var (cls, marker) = variant == "return" ? ("a-default", "arrowhead")
                : Geometry.ArrowClassMap.TryGetValue(variant, out var arrow) ? arrow : Geometry.ArrowClassMap["default"];
            var strokeWidth = message.Str("variant") == "emphasis" ? 1.8 : 1.4;
            var dash = variant == "return" ? " stroke-dasharray=\"4,4\"" : "";
            var effectiveMarker = ChangeMarks.ChangeMarkerFor(message, marker, changeReview);
            var startPort = variant == "return" ? "" : $" marker-start=\"url(#{ConnectorStyle.PortMarkerId(ConnectorStyle.MarkerTone(effectiveMarker))})\"";
            var noteBox = NoteLayoutFor(message);
            var noteContent = noteBox is { Lines.Count: > 1 }
                ? string.Concat(noteBox.Lines.Select((line, lineIndex) => $"<tspan x=\"{N(noteBox.TextX)}\" dy=\"{N(lineIndex != 0 ? noteBox.LineHeight : 0)}\">{Utils.Esc(line)}</tspan>"))
                : Utils.Esc(Note(message));
            // Notes carry message conditions and already reserve timeline space. Keep
            // them readable at the default depth; Map still hides context without reflow.
            var note = noteBox is not null
                ? $"\n        <text data-detail=\"context\" x=\"{N(noteBox.TextX)}\" y=\"{N(noteBox.Baseline)}\" class=\"t-muted\" font-size=\"{N(noteBox.FontSize)}\"{(noteBox.Anchor is { } anchor ? $" text-anchor=\"{anchor}\"" : "")}>{noteContent}</text>"
                : "";
            return $"        <g {SvgAttrs.FocusEdgeAttrs(S(message.Str("from")), S(message.Str("to")), message.Str("label"), N(index), message.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, message)}>\n"
                + $"{MessageLabel(message)}\n"
                + $"          <path data-composition-edge-from=\"{Utils.Esc(message.Str("from"))}\" data-composition-edge-to=\"{Utils.Esc(message.Str("to"))}\"{(message["id"].Truthy() ? $" data-composition-edge-id=\"{Utils.Esc(T(message["id"]))}\"" : "")} data-composition-points=\"{Geometry.RoutePointsValue(points)}\" d=\"{Geometry.PolylinePath(points)}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\" stroke-linecap=\"round\"{dash}{startPort} marker-end=\"url(#{effectiveMarker})\"/>{NoteBackdrop(message)}{note}\n"
                + "        </g>";
        }

        LegendLayout LegendLayoutFor(string? unfit = null, double? bottom = null) => new(
            X: 40,
            BaselineY: legendY,
            Width: legendWidth,
            // The same content-based budget as legendRequiredHeight(): a wrapped
            // legend may use any rows it needs as long as it stays below the content.
            MinTitleY: Math.Max(LifelineTop, (bottom ?? contentBottom) + LEGEND_CONTENT_GAP),
            Unfit: unfit ?? (!meta.ContainsKey("legend") ? "hide" : "error"),
            DiagramType: "sequence");

        public string RenderLegend(string? unfit = null) => Legend.RenderLegend(ctx, legendEntries, LegendLayoutFor(unfit),
            renderSwatch: entry =>
            {
                if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } changeSwatch) return changeSwatch;
                // strokeWidth survives reviewLegendEntries' spread, so it stays keyed by kind.
                var strokeWidth = LegendCatalog.First(c => c.Kind == entry.Kind).StrokeWidth;
                return $"<path d=\"M {N(entry.X)} {N(entry.Baseline - 3)} L {N(entry.X + 34)} {N(entry.Baseline - 3)}\" class=\"{entry.ClassName}\" stroke-width=\"{N(strokeWidth ?? 1.4)}\" stroke-linecap=\"round\"{(!string.IsNullOrEmpty(entry.Dash) ? $" stroke-dasharray=\"{entry.Dash}\"" : "")} marker-end=\"url(#{entry.Marker})\"/>";
            },
            locale: locale);

        // renderSvg(legend): the caller resolves the legend first (render-sequence.mjs:1966-1968, :1975-1978).
        public string RenderSvg(string legend)
        {
            var participantValues = participants.Values.ToList();
            // Same default-canvas contract as lifecycle: 920x760 is below the 1.55 wide
            // ratio, so without intrinsic-height the desktop Reader can neither narrow
            // nor scroll it and every default sequence fails the browser gate.
            var readerFit = meta["viewBox"].Truthy() ? "" : $" data-reader-fit=\"width-first\" data-reader-min-text=\"{N(DETAIL_SIZE)}\"";
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" data-sequence-column-fit=\"{columnFit}\"{readerFit} {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"sequence\">\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "sequence")).Append('\n');
            sb.Append(Utils.RenderDefinitions(ChangeMarks.ChangeMarkerDefinitions(changeReview, connector: true), connector: true, fixedMarkerSize: (13, 9.1))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Background Grid -->\n");
            sb.Append("        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n");
            sb.Append('\n');
            sb.Append("        <!-- Time Segments -->\n");
            sb.Append(string.Join("\n\n", segments.Select(RenderSegment))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Lifelines -->\n");
            sb.Append(string.Join("\n", participantValues.Select(participant => RenderLifeline(participant, LifelineEnd())))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Activations -->\n");
            sb.Append(string.Join("\n", activations.Select(RenderActivation))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Messages -->\n");
            sb.Append(string.Join("\n\n", messages.Select(RenderMessage))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Segment Labels -->\n");
            sb.Append(string.Join("\n", segments.Select(RenderSegmentLabel))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Participants -->\n");
            sb.Append(string.Join("\n\n", participantValues.Select(RenderParticipant))).Append('\n');
            sb.Append('\n');
            sb.Append("        <!-- Legend -->\n");
            sb.Append(legend).Append('\n');
            sb.Append("      </svg>");
            return sb.ToString();
        }
    }
}
