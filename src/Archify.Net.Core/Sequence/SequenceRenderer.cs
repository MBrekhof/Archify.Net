using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net;

// render-sequence.mjs. evaluateSequence's body becomes one Scene built per evaluation (the render, and every repair
// probe); validateSequence() runs before renderSvg() as upstream's does.
public sealed class SequenceRenderer : IDiagramRenderer
{
    // renderSequence (render-sequence.mjs:1621-1688), always with discoverFixes (the CLI default).
    public (string Svg, JsonArray? Cards, LayoutReport? Layout) Render(RenderContext ctx)
    {
        var result = Evaluate(ctx, discoverFixes: true);
        if (result.Error is null) return (result.Svg!, ctx.Diagram.Arr("cards"), new LayoutReport(LayoutReport.FromSvg(result.Svg!, "sequence")));   // :1906-1912
        DiscoverFixes(ctx, result);
        // evaluateSequence ran inside an isolated recording; the enriched diagnostics are recorded once, in `problems` order.
        throw ctx.Diagnostics.ThrowDiagnosticError(result.Error.Message, result.Error.Diagnostics);
    }

    // evaluateSequence's result (render-sequence.mjs:1495-1511): `svg` on success, `error` on failure; the failure fields
    // (proposeSchedule, layout, requiredHeight, …) are the Scene's.
    sealed record Evaluation(Scene Scene, string? Svg, ArchifyDiagnosticException? Error, bool HasVisibleLegend, string Legend)
    {
        public bool ExpectsVisibleLegend => Scene.LegendEntries().Count > 0;
        public string RenderUncheckedSvg() => Scene.RenderSvg(Legend);
    }

    // compileProbe's `{ renderSvg: () => svg, hasVisibleLegend }` (:1632-1636).
    sealed record Compiled(string Svg, bool HasVisibleLegend) : IRepairCompiled
    {
        public string RenderSvg() => Svg;
    }

    // evaluateSequence (render-sequence.mjs:32, :1494-1511).
    static Evaluation Evaluate(RenderContext ctx, bool discoverFixes)
    {
        var scene = new Scene(ctx, discoverFixes);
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

    // renderSequence's discoverFixes branch (render-sequence.mjs:1629-1686).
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

    // addPresentationRepair (render-sequence.mjs:1690-1738).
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
            diagnostic.Code is "sequence/timeline-height" or "sequence/note-canvas-limit" or "legend/vertical-overflow").ToList();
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

    // addReferenceRepairs (render-sequence.mjs:1740-1784).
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
            (changes, mutate) => verifyReference.Verify(changes, mutate));
    }

    // groupScheduleRows (render-sequence.mjs:1514-1534).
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

    // minimumRowGap (:1536).
    static double MinimumRowGap(double originalGap, double rowGap) => originalGap <= 0 ? 0 : Math.Min(originalGap, rowGap);

    // noteSideOfBoundary (:1540).
    static int NoteSideOfBoundary(Rect note, double boundary)
    {
        if (note.Y + note.Height <= boundary) return -1;
        if (note.Y >= boundary) return 1;
        return 0;
    }

    sealed class BoundaryRange
    {
        public double Min = double.NegativeInfinity, Max = double.PositiveInfinity, Y;
    }

    // mapScheduleBoundaries (render-sequence.mjs:1546-1613).
    static JsMap<double, BoundaryRange>? MapScheduleBoundaries(JsonObject sequence, List<double> ys, List<double> newY, List<Rect?> notes, bool showcase)
    {
        var boundaries = new JsMap<double, BoundaryRange>();
        foreach (var collection in (string[])["segments", "activations"])
        {
            var clearance = showcase && collection == "segments" ? 4 : 0;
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
                        var beforeBoundary = side == "to" ? y <= original : y < original;
                        var included = side == "to" ? beforeBoundary : !beforeBoundary;
                        var gap = clearance != 0 ? clearance : included ? 0 : Math.Min(1, Math.Abs(original - y));
                        if (beforeBoundary) range.Min = Math.Max(range.Min, newY[i] + gap);
                        else range.Max = Math.Min(range.Max, newY[i] - gap);
                        if (collection != "segments" || notes[i] is not { } note) continue;
                        var noteSide = NoteSideOfBoundary(note, original - y);
                        if (noteSide < 0) range.Min = Math.Max(range.Min, newY[i] + note.Y + note.Height);
                        if (noteSide > 0) range.Max = Math.Min(range.Max, newY[i] + note.Y);
                    }
                }
            }
        }
        var ordered = boundaries.Entries.ToList();
        Js.Sort(ordered, (a, b) => a.Key - b.Key);
        var steps = ordered.Select((entry, i) => i == 0 ? 1 : Math.Min(1, entry.Key - ordered[i - 1].Key)).ToList();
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
            var y = shift == 0 && original > lower && original >= range.Min && original <= range.Max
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

    // addVerifiedSchedule (render-sequence.mjs:1786-1895).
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

        bool PreservesRegions(JsonObject candidate, List<Rect?> candidateNotes)
        {
            static int RegionOrder(JsonObject region, double y) => y < (region.Num("from") ?? double.NaN) ? -1 : y > (region.Num("to") ?? double.NaN) ? 1 : 0;
            var candidateMessages = Objects(candidate["messages"]);
            foreach (var collection in (string[])["segments", "activations"])
            {
                var originals = Objects(sequence[collection]);
                for (var index = 0; index < originals.Count; index++)
                {
                    var original = originals[index];
                    var moved = candidate[collection]![index]!.AsObject();
                    for (var i = 0; i < messages.Count; i++)
                    {
                        if (RegionOrder(original, Y(messages[i])) != RegionOrder(moved, Y(candidateMessages[i]))) return false;
                        if (collection != "segments" || originalNotes.ElementAtOrDefault(i) is not { } originalNote) continue;
                        foreach (var edge in (string[])["from", "to"])
                        {
                            var originalSide = NoteSideOfBoundary(originalNote, original.Num(edge) ?? double.NaN);
                            if (originalSide != 0 && originalSide != NoteSideOfBoundary(candidateNotes[i]!.Value, moved.Num(edge) ?? double.NaN)) return false;
                        }
                    }
                }
            }
            return true;
        }

        (bool Ok, bool HeightLimited) Verify(JsonObject candidate)
        {
            var candidateMessages = Objects(candidate["messages"]);
            for (var i = 1; i < candidateMessages.Count; i++)
            {
                if (!(Y(candidateMessages[i - 1]) <= Y(candidateMessages[i]))) return default;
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
            if (!PreservesRegions(candidate, segments.Count > 0 ? evaluated.Scene.GetNoteRects() : [])) return default;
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
        var primary = diagnostics[0];
        primary.Evidence["verifiedRepair"] = new JsonObject
        {
            ["kind"] = "optional-vertical-schedule",
            ["scope"] = "complete-sequence-compile",
            ["changes"] = RepairChange.ToJson(changes),
        };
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
    // The line advance and first baseline keep their original values, so a note's
    // vertical footprint (message.y + 22 per line set) never changes with its size.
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

    // LEGEND_CATALOG (render-sequence.mjs:25-37) minus the per-render label; the swatch fields the shared LegendEntry
    // does not carry are looked up by kind in RenderLegend.
    static readonly (string Kind, string ClassName, string Marker, double? StrokeWidth, string? Dash)[] LegendCatalog =
    [
        ("emphasis", "a-emphasis", "arrowhead-emphasis", 1.8, null),
        ("return", "a-default", "arrowhead", null, "3,5"),
        ("security", "a-security", "arrowhead-security", null, null),
        ("dashed", "a-dashed", "arrowhead-dashed", null, null),
        ("default", "a-default", "arrowhead", null, null),
    ];

    // `{ ...participant, index, cx, x, y, width, height, cy }` (render-sequence.mjs:350-362).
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
        public double X, Baseline, FontSize, Width, Top, Bottom;
        public required List<string> Lines;
    }

    // segmentLabelPlacement's `{ label, badgePos, badge, rects }` (render-sequence.mjs:533-543): a change-marked segment adds
    // its badge as a second rect.
    sealed record SegmentPlacement(Rect Label, Pt? BadgePos = null, Rect? Badge = null)
    {
        public IEnumerable<Rect> Rects => Badge is { } badge ? [Label, badge] : [Label];
        // segmentLabelOverlaps (:545)
        public bool Overlaps(Rect rect, double gap) => Rects.Any(box => Geometry.RectsOverlap(box, rect, gap));
        public double Right => Rects.Max(rect => rect.X + rect.Width);
    }

    // A message occupant has its Message; a participant header occupant (:517-519) has its Participant name instead.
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
        readonly double readableCanvasWidth;
        readonly double? automaticWidth;
        readonly double canvasWidth;
        readonly string columnFit;
        readonly int participantCount;
        readonly bool readableMessages;
        readonly bool readableAutomaticSublabel;
        readonly double noteFontSize;
        readonly double timelineRequiredHeight;
        readonly JsMap<JsonObject, SegmentPlacement> legacySegmentLabels = new();
        readonly JsMap<JsonObject, SegmentPlacement> segmentLabels = new();
        List<Rect>? headers;
        List<Occupant>? headerOccupants;
        List<Occupant>? cachedOccupants;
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
        readonly double labelH;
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
        const double ParticipantSublabelY = 43;
        public const double LifelineTop = 142;

        // evaluateSequence's `discoverFixes`: the note-overlap fix (:1007) and the segment clear-start search (:1109).
        readonly bool discoverFixes;
        // Set by validateSequence wherever a problem needs a taller canvas.
        public bool ExceedsTimelineHeight { get; private set; }
        public JsMap<string, List<double>> SegmentClearCandidates { get; } = new();
        public string? QualityProfile => gateProfile;
        public IReadOnlyList<double> ViewBox => viewBox;
        public double LifelineBottom => lifelineBottom;
        // The failure result's `requiredHeight` (:1508).
        public double RequiredHeight => Math.Ceiling(Math.Max(Math.Max(SEQUENCE_MIN_AUTO_HEIGHT, timelineRequiredHeight), LegendRequiredHeight(viewBox[0])));
        // getNoteRects (:1494)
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

        public Scene(RenderContext ctx, bool discoverFixes)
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

            participantCount = Math.Max(1, participantList.Count);
            for (var index = 0; index < participantList.Count; index++) participantIndexById.Set(participantList[index].Str("id") ?? "undefined", index);
            columnFit = Truthy(meta.Str("column_fit")) ? meta.Str("column_fit")! : "spread";
            // Showcase is the fast-authoring default; standard retains legacy label geometry.
            // `qualityProfile` is `process.env.ARCHIFY_QUALITY_PROFILE || meta.quality_profile` (render-sequence.mjs:1904): gateProfile.
            readableMessages = gateProfile == "showcase";
            messageFontSize = readableMessages ? 11 : 9;
            messageUnitWidth = readableMessages ? 6.6 : 5.2;
            labelH = readableMessages ? 18 : 16;
            readableCanvasWidth = Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * ParticipantTextFit.SublabelPreferred / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX);
            readableAutomaticSublabel = readableMessages && !meta["viewBox"].Truthy() && columnFit == "spread";
            automaticWidth = meta["viewBox"].Truthy() ? null : AutomaticCanvasWidth();

            // Notes wrap inside the final column gaps; their wrapped height feeds the
            // automatic height. Authored canvases and fixed columns keep their geometry.
            canvasWidth = meta.Arr("viewBox") is { Count: > 0 } authoredBox ? authoredBox[0]!.D() : automaticWidth ?? double.NaN;
            readableSublabelMinimum = SublabelMinimumAt(canvasWidth);
            readableSublabelPreferred = Math.Max(ParticipantTextFit.SublabelPreferred, readableSublabelMinimum);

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

            noteFontSize = SelectNoteFontSize();

            contentBottom = 0;
            foreach (var message in messages)
                contentBottom = Math.Max(contentBottom, Note(message) is not null ? NoteLayoutFor(message)?.Bottom ?? Y(message) + 22 : Y(message) + 6);
            foreach (var activation in activations)
                if (IndexOf(activation.Str("participant")) is not null && To(activation) > From(activation)) contentBottom = Math.Max(contentBottom, To(activation));
            foreach (var segment in segments) contentBottom = Math.Max(contentBottom, To(segment));
            // Timeline clearance is independent of legend visibility. Messages need 18px
            // before the lifeline bottom; notes, activations and frames need their footer.
            timelineRequiredHeight = Js.MaxOf(messages.Select(message => Y(message) + 18 + 65), contentBottom + 65);
            // `legendRequiredHeight(automaticWidth)` with automaticWidth null: `null - 80` is -80.
            var automaticHeight = Math.Max(Math.Max(SEQUENCE_MIN_AUTO_HEIGHT, timelineRequiredHeight), LegendRequiredHeight(automaticWidth ?? 0));
            viewBox = meta["viewBox"].Truthy()
                ? [meta["viewBox"]![0]!.D(), meta["viewBox"]![1]!.D()]
                : [automaticWidth!.Value, automaticHeight];
            // The timeline scales with viewBox height: a taller viewBox gains message room,
            // a shorter one shrinks the readable band (validated below) instead of clipping.

            lifelineBottom = viewBox[1] - 65;
            legendY = viewBox[1] - 54;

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
        public List<LegendEntry> LegendEntries()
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

        double LegendRequiredHeight(double width)
        {
            var entries = LegendEntries();
            if (entries.Count == 0) return 0;
            return Math.Ceiling(contentBottom + LEGEND_CONTENT_GAP + LEGEND_BLOCK_HEIGHT
                + Legend.LegendFootprint(entries, width - 80).ExtraHeight);
        }

        // ---- Canvas width ------------------------------------------------------------
        // A renderer-sized spread canvas widens until every participant label fits,
        // but never past the width where 7px sublabels would project below the
        // desktop reading minimum; an inherently crowded row still fails below.
        double SpreadParticipantWidth(double canvas) => Math.Max(86,
            Math.Min(190, Js.Round((canvas - 124) / Math.Max(1, participantList.Count)) - 24));

        (double Width, double Margin, double Gap) SpreadColumnGeometry(double canvas, double? widthOverride = null)
        {
            var width = widthOverride ?? SpreadParticipantWidth(canvas);
            var count = Math.Max(1, participantList.Count);
            var span = count * width + (count - 1) * 16;
            var margin = Math.Max(40, Math.Min(62, canvas - 40 - span));
            return (width, margin, count > 1 ? Math.Max(width + 16, (canvas - 40 - margin - width) / (count - 1)) : 108);
        }

        double SublabelMinimumAt(double canvas) => readableAutomaticSublabel
            ? Math.Max(ParticipantTextFit.SublabelMinimum, Math.Ceiling(DesktopReadability.MinimumReadableSourceTextPx(canvas) * 10) / 10)
            : ParticipantTextFit.SublabelMinimum;

        double MessageLabelWidth(JsonObject message) =>
            Math.Max(34, Utils.TextUnits(message.Str("label")) * messageUnitWidth + 12) + ChangeMarks.ChangeEdgeLabelExtraWidth(message);
        static double SegmentLabelWidth(JsonObject segment) => Math.Max(42, Utils.TextUnits(segment.Str("label")) * 5.2 + 14);

        (List<(double Column, double HalfWidth)> Messages, double MinimumSegmentWidth) TimelineLabelWidths()
        {
            var labels = new List<(double Column, double HalfWidth)>();
            foreach (var message in messages)
            {
                var from = IndexOf(message.Str("from"));
                var to = IndexOf(message.Str("to"));
                if (from is null || to is null || from == to) continue;
                labels.Add(((from.Value + to.Value) / 2.0, MessageLabelWidth(message) / 2));
            }
            return (labels, Js.MaxOf(segments.Select(segment => 56 + SegmentLabelWidth(segment) + 48), 0));
        }

        bool TimelineLabelsFit(double canvas, (List<(double Column, double HalfWidth)> Messages, double MinimumSegmentWidth) labels,
            (double Width, double Margin, double Gap)? geometry = null)
        {
            var (width, margin, gap) = geometry ?? ParticipantSpreadGeometry(canvas);
            if (labels.MinimumSegmentWidth > canvas) return false;
            return labels.Messages.All(label =>
            {
                var center = margin + width / 2 + label.Column * gap;
                return center - label.HalfWidth >= 0 && center + label.HalfWidth <= canvas;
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
                        var span = participantCount * box + (participantCount - 1) * 16;
                        if (ParticipantsFit(box) && candidate - 80 >= span && TimelineLabelsFit(candidate, labels)) return candidate;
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
            if (HeaderRowFits(participantWidth, nominal) && TimelineLabelsFit(participantWidth, labels, nominal)) return participantWidth;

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
                        participant.Str("id") ?? "undefined", participant.Str("label"), geometry.Width, 8, "Participant") is not null)) return candidate;
            }
            return participantWidth;
        }

        (double Width, double Margin, double Gap) ParticipantSpreadGeometry(double canvas)
        {
            var nominal = SpreadColumnGeometry(canvas);
            // Preserve every already-fitting row and all authored/fixed geometry. Only
            // a failed primary label opens this bounded use of spare horizontal room.
            if (meta["viewBox"].Truthy() || columnFit != "spread"
                || !participantList.Any(participant => Utils.TextUnits(participant.Str("label")) * 6.8 > nominal.Width + 6)) return nominal;
            var required = Math.Ceiling(Js.MaxOf(participantList.Select(participant => Math.Max(
                Utils.TextUnits(participant.Str("label")) * 6.8 - 6,
                Truthy(participant.Str("sublabel")) ? TextFit.MinimumNodeTextWidth(participant.Str("sublabel"), SublabelMinimumAt(canvas))
                    + nominal.Width - TextFit.AvailableNodeTextWidth(nominal.Width) : 0)), nominal.Width));
            var capacity = Math.Floor(Math.Min(190, (canvas - 80 - (participantCount - 1) * 16) / participantCount));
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

        (double X, double MaxWidth)? NoteGeometry(JsonObject message)
        {
            var fromIndex = IndexOf(message.Str("from"));
            var toIndex = IndexOf(message.Str("to"));
            if (Note(message) is null || !HasY(message) || fromIndex is not { } from || toIndex is not { } to || from == to) return null;
            var gap = NoteGapIndex(from, to);
            var x = ParticipantX(gap) + NOTE_ARROW_INSET + NOTE_TEXT_INSET;
            return (x, Math.Max(1, ParticipantX(gap + 1) - NOTE_LIFELINE_CLEARANCE - x));
        }

        static List<string> NoteLines(string text, double maxWidth, double fontSize) =>
            NoteTextWidth(text, fontSize) <= maxWidth ? [text] : WrapNoteText(text, maxWidth, fontSize);

        static NoteLayout MeasureNote(JsonObject message, (double X, double MaxWidth) geometry, double fontSize)
        {
            var lines = NoteLines(Note(message)!, geometry.MaxWidth, fontSize);
            var baseline = Y(message) + NOTE_BASELINE_OFFSET;
            return new NoteLayout
            {
                X = geometry.X,
                Baseline = baseline,
                Lines = lines,
                FontSize = fontSize,
                Width = Js.MaxOf(lines.Select(line => NoteTextWidth(line, fontSize))),
                // Include fallback-font ascent in the same bounds used for title clearance.
                Top = baseline - fontSize * 1.2,
                Bottom = Y(message) + 22 + (lines.Count - 1) * NOTE_LINE_HEIGHT,
            };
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
                var smaller = RectOf(fallback.Get(message))!.Value;
                foreach (var other in obstacles)
                {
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
            noteLayouts.Set(message, result);
            return result;
        }

        // ---- Message geometry --------------------------------------------------------
        (double Start, double End, double Center)? MessageGeometry(JsonObject message)
        {
            var fromIndex = IndexOf(message.Str("from"));
            var toIndex = IndexOf(message.Str("to"));
            if (fromIndex is null || toIndex is null || !HasY(message)) return null;
            var from = ParticipantX(fromIndex.Value);
            var to = ParticipantX(toIndex.Value);
            var direction = to > from ? 1 : -1;
            var start = from + direction * 7;
            var end = to - direction * 7;
            return (start, end, (start + end) / 2);
        }

        LabelRect? MessageLabelBox(JsonObject message, int? relationIndex = null)
        {
            if (MessageGeometry(message) is not { } geometry) return null;
            var width = MessageLabelWidth(message);
            return new LabelRect
            {
                Relation = message,
                RelationIndex = relationIndex,
                Label = message.Str("label"),
                X = geometry.Center - width / 2,
                Y = Y(message) - 20,
                Width = width,
                Height = labelH,
            };
        }

        Rect? MessageRouteBox(JsonObject message)
        {
            if (MessageGeometry(message) is not { } geometry) return null;
            return new Rect(Math.Min(geometry.Start, geometry.End), Y(message) - 2, Math.Abs(geometry.End - geometry.Start), 4);
        }

        Rect? LabelRectOf(JsonObject message) => MessageLabelBox(message) is { } box ? (Rect?)(Rect)box : null;
        List<Rect> MessageRects(JsonObject message) => new Rect?[] { LabelRectOf(message), MessageRouteBox(message), NoteRect(message) }.OfType<Rect>().ToList();

        List<Occupant> HeaderOccupants => headerOccupants ??= participants.Entries.Select(entry => new Occupant("participant header",
            $"/participants/{N(entry.Value.Index)}", null, entry.Value, participantList[entry.Value.Index].Str("label") ?? entry.Key)).ToList();
        List<Rect> Headers => headers ??= HeaderOccupants.Select(occupant => occupant.Rect).ToList();

        // Message labels, routes and notes a segment label must not cover, with the
        // source path of each so a failure can name what it hides.
        List<Occupant> SegmentLabelOccupants()
        {
            if (cachedOccupants is not null) return cachedOccupants;
            var occupants = new List<Occupant>();
            for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
            {
                var message = messages[messageIndex];
                if (LabelRectOf(message) is { } label) occupants.Add(new("message label", $"/messages/{N(messageIndex)}/label", message, label));
                if (MessageRouteBox(message) is { } route) occupants.Add(new("message route", $"/messages/{N(messageIndex)}/y", message, route));
                if (NoteRect(message) is { } note) occupants.Add(new("note", $"/messages/{N(messageIndex)}/note", message, note));
            }
            return cachedOccupants = occupants;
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

        SegmentPlacement LegacySegmentLabelBox(JsonObject segment)
        {
            if (legacySegmentLabels.Get(segment) is { } cached) return cached;
            var placement = PlaceLegacySegmentLabel(segment);
            legacySegmentLabels.Set(segment, placement);
            return placement;
        }

        SegmentPlacement PlaceLegacySegmentLabel(JsonObject segment, JsonObject? source = null)
        {
            var sourceSegment = source ?? segment;
            var labelW = SegmentLabelWidth(segment);
            var occupied = SegmentLabelOccupants();
            var label = new Rect(56, From(segment) - 22, labelW, 18);
            var placement = SegmentLabelPlacement(segment, label);
            for (var attempt = 0; attempt < 4; attempt += 1)
            {
                if (!occupied.Any(occupant => placement.Overlaps(occupant.Rect, 2))) break;
                label = label with { Y = label.Y - 22 };
                placement = SegmentLabelPlacement(segment, label);
            }
            if (!SegmentLabelMisplaced(label, segment, sourceSegment)) return placement;
            // Abutting segments can leave no room on the border: the badge climbed
            // behind the participant headers or into the previous segment, where it
            // names the wrong phase. Its own frame's top-left corner, clear of messages,
            // names the right one.
            // Another segment's title normally sits on that segment's own top border,
            // so its strip is taken too.
            var otherTitles = segments.Where(other => !ReferenceEquals(other, sourceSegment))
                .SelectMany(other => SegmentLabelPlacement(other, new Rect(56, From(other) - 22, SegmentLabelWidth(other), 18)).Rects);
            var obstacles = occupied.Select(occupant => occupant.Rect).Concat(otherTitles).Concat(Headers).ToList();
            for (var attempt = 0; attempt < 4; attempt += 1)
            {
                var inside = new Rect(56, From(segment) + 4 + attempt * 22, labelW, 18);
                if (inside.Y + inside.Height > To(segment) - 2) break;
                var candidate = SegmentLabelPlacement(segment, inside);
                if (!SegmentLabelMisplaced(inside, segment, sourceSegment)
                    && !obstacles.Any(rect => candidate.Overlaps(rect, 2))) return candidate;
            }
            return placement;
        }

        SegmentPlacement SegmentLabelBox(JsonObject segment)
        {
            if (segmentLabels.Get(segment) is { } cached) return cached;
            var placement = PlaceSegmentLabel(segment);
            segmentLabels.Set(segment, placement);
            return placement;
        }

        SegmentPlacement PlaceSegmentLabel(JsonObject segment, JsonObject? source = null)
        {
            var sourceSegment = source ?? segment;
            var legacy = ReferenceEquals(sourceSegment, segment) ? LegacySegmentLabelBox(segment) : PlaceLegacySegmentLabel(segment, sourceSegment);
            var label = legacy.Label;
            var coveredHeaders = Headers.Where(header => legacy.Overlaps(header, 0)).ToList();
            if (coveredHeaders.Count == 0 || label.Y + label.Height > From(segment)) return legacy;

            var others = segments.Where(other => !ReferenceEquals(other, sourceSegment)).ToList();
            // Only the unique first, non-overlapping phase gets this local adjustment.
            // Nested phases keep their authored bounds and the existing title policy.
            if (others.Any(other => From(other) <= From(segment)
                || (From(other) < To(segment) && To(other) > From(segment)))) return legacy;

            var candidate = label with { Y = Js.MaxOf(coveredHeaders.Select(header => header.Y + header.Height)) + 2 };
            var bottom = candidate.Y + candidate.Height;
            // The badge must still touch its own top border, before the first message;
            // moving it deep into the phase would name the wrong part of the timeline.
            if (candidate.Y > From(segment) || bottom < From(segment) || bottom > To(segment) - 2) return legacy;

            var obstacles = new List<Rect>();
            obstacles.AddRange(SegmentLabelOccupants().Select(occupant => occupant.Rect));
            obstacles.AddRange(Headers);
            // Use actual legacy placements: another title may have climbed above its
            // nominal slot. Using legacy placements keeps this non-recursive.
            obstacles.AddRange(others.SelectMany(other => LegacySegmentLabelBox(other).Rects));
            var placement = SegmentLabelPlacement(segment, candidate);
            if (!obstacles.Any(rect => placement.Overlaps(rect, 2))) return placement;

            // Only this blocked header-clear strip gains a horizontal fallback. Keep
            // successful legacy placements intact, including their activation policy.
            var fallbackObstacles = new List<Rect>(obstacles);
            foreach (var activation in activations)
            {
                if (Get(activation.Str("participant")) is not { } participant) continue;
                fallbackObstacles.Add(new Rect(participant.Cx - 5, From(activation), 10, To(activation) - From(activation)));
            }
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
            return legacy;
        }

        // Whether moving one message to `y` keeps it readable: inside the timeline,
        // 28px from messages sharing its horizontal span, and clear of every other
        // label, route and note. Used to offer only repairs that hold.
        bool MessageFitsAt(int messageIndex, double y)
        {
            if (y < LifelineTop + 18) return false;
            // An automatic canvas recalculates its height after this edit; an authored
            // canvas must still fit the suggested position without a second repair.
            if (meta["viewBox"].Truthy() && y > lifelineBottom - 18) return false;
            (double Left, double Right) Span(JsonObject message)
            {
                var from = Get(message.Str("from"))?.Cx ?? double.NaN;
                var to = Get(message.Str("to"))?.Cx ?? double.NaN;
                return (Math.Min(from, to), Math.Max(from, to));
            }
            var moved = messages[messageIndex].DeepClone().AsObject();
            moved["y"] = y;
            var (left, right) = Span(moved);
            var movedRects = MessageRects(moved);
            for (var otherIndex = 0; otherIndex < messages.Count; otherIndex++)
            {
                var other = messages[otherIndex];
                if (otherIndex == messageIndex || !HasY(other)) continue;
                var (otherLeft, otherRight) = Span(other);
                if (Math.Abs(Y(other) - y) < 28 && left < otherRight && otherLeft < right) return false;
                var otherRects = MessageRects(other);
                if (movedRects.Any(rect => otherRects.Any(otherRect => Geometry.RectsOverlap(rect, otherRect, 2)))) return false;
            }
            return true;
        }

        // The first occupant the segment label (or in standard, only its change pill)
        // still covers after its upward steps.
        Occupant? SegmentLabelBlocker(JsonObject segment, bool? checkTitle = null, JsonObject? source = null)
        {
            var sourceSegment = source ?? segment;
            var placement = ReferenceEquals(sourceSegment, segment) ? SegmentLabelBox(segment) : PlaceSegmentLabel(segment, sourceSegment);
            List<Rect> boxes = (checkTitle ?? readableMessages) ? [.. placement.Rects] : placement.Badge is { } pill ? [pill] : [];
            if (boxes.Count == 0) return null;
            return SegmentLabelOccupants().FirstOrDefault(occupant => boxes.Any(box => Geometry.RectsOverlap(box, occupant.Rect, 2)))
                ?? (placement.Badge is { } badge ? HeaderOccupants.FirstOrDefault(occupant => Geometry.RectsOverlap(badge, occupant.Rect, 0)) : null);
        }

        // A badge on its frame's top border is the intended title. It stops naming
        // that frame once it hides mostly behind the participant headers, or once
        // message labels pushed it up into another segment.
        bool SegmentLabelMisplaced(Rect label, JsonObject segment, JsonObject sourceSegment)
        {
            var half = label.Height / 2;
            if (TopY + ParticipantH - label.Y > half) return true;
            if (label.Y >= From(segment) - 22) return false;
            return segments.Any(other => !ReferenceEquals(other, sourceSegment)
                && Math.Min(label.Y + label.Height, To(other)) - Math.Max(label.Y, From(other)) > half);
        }

        List<Pt> MessagePath(JsonObject message) =>
            Has(message.Str("from")) && Has(message.Str("to"))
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
                        var minimumDescription = readableAutomaticSublabel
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

            int OrderOf(string? id) => IndexOf(id) ?? 0;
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
                if (Y(message) < LifelineTop + 18 || Y(message) > lifelineBottom - 18)
                {
                    var problem = $"Message \"{S(label)}\" sits outside the readable timeline — keep y between {N(LifelineTop + 18)} and {N(lifelineBottom - 18)}.";
                    if (Y(message) > lifelineBottom - 18)
                    {
                        ExceedsTimelineHeight = true;
                        ReportHeight(problem);
                    }
                    else problems.Add(problem);
                }
                if (Has(message.Str("from")) && Has(message.Str("to")))
                {
                    if (message.Str("from") == message.Str("to"))
                    {
                        var problem = $"Message \"{S(label)}\" is a self-message on participant \"{message.Str("from")}\"; this Sequence renderer supports only messages between distinct participants. Participant spacing cannot repair it. Preserve the internal step's meaning and order in a supported representation such as a note on a real message or a card; do not invent a participant.";
                        var subject = new JsonObject { ["diagramType"] = "sequence" };
                        if (message["label"] is { } labelNode) subject["message"] = labelNode.DeepClone();
                        subject["collection"] = "messages";
                        subject["index"] = messageIndex;
                        subject["path"] = $"/messages/{N(messageIndex)}";
                        if (message["id"].Truthy()) subject["id"] = message["id"]!.DeepClone();
                        subject["from"] = message["from"]!.DeepClone();
                        subject["to"] = message["to"]!.DeepClone();
                        subject["fromPath"] = $"/messages/{N(messageIndex)}/from";
                        subject["toPath"] = $"/messages/{N(messageIndex)}/to";
                        var evidence = new JsonObject
                        {
                            ["participant"] = message["from"]!.DeepClone(),
                            ["participantPath"] = $"/participants/{N(OrderOf(message.Str("from")))}",
                        };
                        if (message["y"] is { } yNode) evidence["y"] = yNode.DeepClone();
                        evidence["supportedMessageGeometry"] = "horizontal-between-distinct-participants";
                        diagnostics.Add(new("sequence/self-message-unsupported", Severity.Error, problem, subject, evidence, [], null));
                        problems.Add(problem);
                    }
                    else
                    {
                        var distance = Math.Abs(Get(message.Str("to"))!.Cx - Get(message.Str("from"))!.Cx);
                        if (distance < 60) problems.Add($"Message \"{S(label)}\" spans {N(Js.Round(distance))}px (minimum 60px) — give its participants more column distance.");
                    }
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
            var placed = messages
                .Select((m, index) => (Message: m, Index: index))
                .Where(entry => Has(entry.Message.Str("from")) && Has(entry.Message.Str("to")))
                .Select(entry => (entry.Index, Label: entry.Message.Str("label"), Y: Y(entry.Message),
                    X1: Math.Min(Get(entry.Message.Str("from"))!.Cx, Get(entry.Message.Str("to"))!.Cx),
                    X2: Math.Max(Get(entry.Message.Str("from"))!.Cx, Get(entry.Message.Str("to"))!.Cx)))
                .ToList();
            Js.Sort(placed, (a, b) => a.Y - b.Y);
            for (var i = 0; i < placed.Count; i += 1)
            {
                for (var j = i + 1; j < placed.Count && placed[j].Y - placed[i].Y < 28; j += 1)
                {
                    if (placed[i].X1 < placed[j].X2 && placed[j].X1 < placed[i].X2)
                        Report($"Messages \"{S(placed[i].Label)}\" and \"{S(placed[j].Label)}\" are less than 28px apart and share horizontal space — spread their y values.",
                            "sequence/message-spacing",
                            new JsonObject { ["diagramType"] = "sequence", ["path"] = $"/messages/{N(placed[j].Index)}/y" },
                            new JsonObject { ["otherMessageIndex"] = placed[i].Index, ["minimumClearancePx"] = 28 });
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
            // values and viewBox stay as written. Showcase only, so standard keeps
            // accepting existing diagrams.
            if (readableMessages)
            {
                var noteFloor = lifelineBottom + 20;
                for (var messageIndex = 0; messageIndex < messages.Count; messageIndex++)
                {
                    var message = messages[messageIndex];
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
                        var requiredHeight = Math.Max(Math.Ceiling(viewBox[1] + note.Bottom - noteFloor), LegendRequiredHeight(viewBox[0]));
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
                    var blockers = new List<Blocker>();
                    for (var otherIndex = 0; otherIndex < messages.Count; otherIndex++)
                    {
                        var other = messages[otherIndex];
                        if (otherIndex == messageIndex || !HasY(other) || Y(other) <= Y(message)) continue;
                        var hit = new (string Kind, Rect? Rect)[]
                        {
                            ("message label", LabelRectOf(other)),
                            ("message route", MessageRouteBox(other)),
                            ("note", NoteRect(other)),
                        }.FirstOrDefault(entry => entry.Rect is { } rect && Geometry.RectsOverlap(ownRect, rect, 2));
                        if (hit.Rect is { } hitRect) blockers.Add(new(other, otherIndex, hit.Kind, hitRect));
                    }
                    Js.Sort(blockers, (a, b) => Y(a.Message) - Y(b.Message));
                    if (blockers.Count == 0) continue;
                    var blocker = blockers[0];
                    var requiredY = Math.Ceiling(note.Bottom + 22);
                    var blockerPath = $"/messages/{N(blocker.Index)}/y";
                    var blockerLabel = blocker.Message.Str("label");
                    var blockerEvidence = new JsonObject { ["message"] = blocker.Message["label"]?.DeepClone(), ["path"] = blockerPath };
                    if (blocker.Message["y"] is { } blockerY) blockerEvidence["y"] = blockerY.DeepClone();
                    blockerEvidence["kind"] = blocker.Kind;
                    blockerEvidence["bounds"] = Bounds(blocker.Rect);
                    Report($"Note on message \"{S(label)}\" wraps to {lines} (down to y={N(bottom)}) and reaches message \"{S(blockerLabel)}\" at y={T(blocker.Message["y"])} — move \"{S(blockerLabel)}\" and later messages down so it sits at y={N(requiredY)} or below, or shorten the note.",
                        "sequence/note-overlap", subject,
                        new JsonObject
                        {
                            ["lines"] = note.Lines.Count,
                            ["note"] = Bounds(ownRect),
                            ["blocker"] = blockerEvidence,
                            ["requiredY"] = requiredY,
                        },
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
                            if (!HasY(message) || !(Math.Abs(border - Y(message)) < 4)) continue;
                            var messageY = Y(message);
                            var problem = $"Segment \"{S(label)}\" {(edge == "from" ? "top" : "bottom")} edge at y {T(segment[edge])} runs along message \"{S(message.Str("label"))}\" (arrow at y {T(message["y"])}) — move the edge to at least {N(messageY + 4)} to leave the message above it, or to at most {N(messageY - 4)} to leave it below.";
                            problems.Add(problem);
                            var evidence = new JsonObject();
                            if (segment["label"] is { } segmentLabel) evidence["segmentLabel"] = segmentLabel.DeepClone();
                            evidence["edge"] = edge;
                            evidence["borderY"] = segment[edge]!.DeepClone();
                            evidence["messageIndex"] = messageIndex;
                            if (message["label"] is { } messageLabel) evidence["messageLabel"] = messageLabel.DeepClone();
                            evidence["messageY"] = message["y"]!.DeepClone();
                            evidence["minimumClearancePx"] = 4;
                            diagnostics.Add(new("sequence/segment-message-border-run", Severity.Error, problem,
                                new JsonObject { ["diagramType"] = "sequence", ["collection"] = "segments", ["index"] = segmentIndex, ["path"] = $"/segments/{N(segmentIndex)}/{edge}" },
                                evidence,
                                [$"set /segments/{N(segmentIndex)}/{edge} to at least {N(messageY + 4)} to leave the message above it", $"set /segments/{N(segmentIndex)}/{edge} to at most {N(messageY - 4)} to leave the message below it"],
                                null));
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
                            ["segment"] = segment["label"]?.DeepClone(), ["path"] = ownPath,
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
                var covered = readableMessages || badge is not null ? SegmentLabelBlocker(segment) : null;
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
                            if (readableMessages && messages.Any(m => HasY(m) && Math.Abs(candidate - Y(m)) < 4)) continue;
                            var moved = segment.DeepClone().AsObject();
                            moved["from"] = candidate;
                            if (SegmentLabelBlocker(moved, readableMessages, segment) is not null) continue;
                            var movedPlacement = PlaceSegmentLabel(moved, segment);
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
            var legendHeight = LegendRequiredHeight(viewBox[0]);
            if (readableMessages && !meta.ContainsKey("legend")
                && legendHeight > viewBox[1] && Legend.MeasureLegend(sink, LegendEntries(), LegendLayoutFor()) is null)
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
        // canShareScheduleRow (render-sequence.mjs:1211-1214). Only called on messages whose geometry resolves.
        public bool CanShareScheduleRow(JsonObject a, JsonObject b) =>
            !Geometry.RectsOverlap(MessageRouteBox(a)!.Value, MessageRouteBox(b)!.Value)
            && !Geometry.RectsOverlap(LabelRectOf(a)!.Value, LabelRectOf(b)!.Value);

        // proposeSchedule (render-sequence.mjs:1216-1301): new y values row by row, then the region boundaries mapped onto them.
        public (JsonObject Candidate, List<RepairChange> Changes)? ProposeSchedule(List<List<int>> rows, double rowGap)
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
                    y = Math.Max(y, newY[previous] + MinimumRowGap(originalY - ys[previous], rowGap));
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
                [.. scheduled.Select(i => obstacles[i][2])], readableMessages);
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
            Rect?[] avoid =
            [
                ChangeMarks.CentredTextBox(participant.Cx, labelY, labelFontSize, participant.Label),
                hasSub ? (Rect?)ChangeMarks.CentredTextBox(participant.Cx, sublabelY, sublabelFontSize, participant.Sublabel) : null,
            ];
            var badgePos = ChangeMarks.NodeChangeBadgePos(new Rect(participant.X, TopY, participantW, ParticipantH), rx: 6,
                rightInset: brand.Length > 0 ? 26 : 0, avoid: avoid);
            var changeBadge = ChangeMarks.RenderChangeBadge(source, badgePos.X, badgePos.Y);
            var badge = changeBadge.Length > 0 ? $"\n          {changeBadge}" : "";
            return SvgAttrs.WrapSingleChildAnchor($"        <g {SvgAttrs.FocusNodeAttrs(participant.Id, label, passport, locale, ctx)}{ChangeMarks.ChangeNodeAttrs(changeReview, source)}>\n"
                + $"          {SvgAttrs.FocusNodeTitle(label, passport)}\n"
                + $"          <rect x=\"{N(participant.X)}\" y=\"{N(TopY)}\" width=\"{N(participantW)}\" height=\"{N(ParticipantH)}\" rx=\"6\" class=\"c-mask\"/>\n"
                + $"          <rect x=\"{N(participant.X)}\" y=\"{N(TopY)}\" width=\"{N(participantW)}\" height=\"{N(ParticipantH)}\" rx=\"6\" class=\"{fill}\"{SvgAttrs.AnimateAttr(meta, "node", participant.Index)} stroke-width=\"1.5\"/>\n"
                + $"          {Utils.RenderSemanticSigil(type, participant.X + 6, TopY + 6, icon: participant.Source.Str("icon"))}{(brand.Length > 0 ? $"\n          {brand}" : "")}\n"
                + $"          <text data-node-label=\"\"{(hasSub ? " data-detail-anchor=\"\"" : "")} x=\"{N(participant.Cx)}\" y=\"{N(labelY)}\" class=\"t-primary\" font-size=\"{N(labelFontSize)}\" font-weight=\"600\" text-anchor=\"middle\">{Utils.Esc(participant.Label)}</text>{sub}{drilldownMark}{badge}\n"
                + "        </g>", drilldowns);
        }

        // Lifelines never enter the legend band. The legend is placed below all
        // timeline content, so stopping above its title still reaches every message.
        double LifelineEnd()
        {
            var legend = Legend.MeasureLegend(ctx.Diagnostics, LegendEntries(), LegendLayoutFor());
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
            var x = participant.Cx - 5;
            var height = To(activation) - From(activation);
            return $"        <rect x=\"{N(x)}\" y=\"{T(activation["from"])}\" width=\"10\" height=\"{N(height)}\" rx=\"3\" class=\"c-mask\"/>\n"
                + $"        <rect x=\"{N(x)}\" y=\"{T(activation["from"])}\" width=\"10\" height=\"{N(height)}\" rx=\"3\" class=\"{fill}\" stroke-width=\"1\"/>";
        }

        string MessageLabel(JsonObject message, double x1, double x2)
        {
            var box = MessageLabelBox(message);
            var center = box is not null ? box.X + box.Width / 2 : (x1 + x2) / 2;
            var y = Y(message) - 10;
            var labelW = box is not null ? box.Width : MessageLabelWidth(message);
            // A colored line gets a label in the same color, as in the legend swatches.
            // Gray lines (default and return) keep the readable muted text color.
            var variant = message.Str("variant");
            var accent = variant is "emphasis" or "security" or "dashed" ? Geometry.EdgeLabelAccent(variant) : "t-muted";
            return "        <g data-detail=\"context\">\n"
                + $"          <rect x=\"{N(center - labelW / 2)}\" y=\"{N(y - 10)}\" width=\"{N(labelW)}\" height=\"{N(labelH)}\" rx=\"3\" class=\"c-mask\"/>\n"
                + $"          <text x=\"{N(center)}\" y=\"{N(y)}\" class=\"{accent}\" font-size=\"{N(messageFontSize)}\" text-anchor=\"middle\">{ChangeMarks.RenderChangeEdgePrefix(message)}{Utils.Esc(message.Str("label"))}</text>\n"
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
            var (start, end, _) = MessageGeometry(message)!.Value;
            var variant = Truthy(message.Str("variant")) ? message.Str("variant")! : "default";
            var (cls, marker) = variant == "return" ? ("a-default", "arrowhead")
                : Geometry.ArrowClassMap.TryGetValue(variant, out var arrow) ? arrow : Geometry.ArrowClassMap["default"];
            var strokeWidth = message.Str("variant") == "emphasis" ? 1.8 : 1.4;
            var dash = message.Str("variant") == "return" ? " stroke-dasharray=\"3,5\"" : "";
            var noteBox = NoteLayoutFor(message);
            var noteContent = noteBox is { Lines.Count: > 1 }
                ? string.Concat(noteBox.Lines.Select((line, lineIndex) => $"<tspan x=\"{N(noteBox.X)}\" dy=\"{N(lineIndex != 0 ? NOTE_LINE_HEIGHT : 0)}\">{Utils.Esc(line)}</tspan>"))
                : Utils.Esc(Note(message));
            // Notes carry message conditions and already reserve timeline space. Keep
            // them readable at the default depth; Map still hides context without reflow.
            var note = noteBox is not null
                ? $"\n        <text data-detail=\"context\" x=\"{N(noteBox.X)}\" y=\"{N(noteBox.Baseline)}\" class=\"t-muted\" font-size=\"{N(noteBox.FontSize)}\">{noteContent}</text>"
                : "";
            var y = T(message["y"]);
            return $"        <g {SvgAttrs.FocusEdgeAttrs(S(message.Str("from")), S(message.Str("to")), message.Str("label"), N(index), message.Str("id"))}{ChangeMarks.ChangeEdgeAttrs(changeReview, message)}>\n"
                + $"          <path data-composition-edge-from=\"{Utils.Esc(message.Str("from"))}\" data-composition-edge-to=\"{Utils.Esc(message.Str("to"))}\"{(message["id"].Truthy() ? $" data-composition-edge-id=\"{Utils.Esc(T(message["id"]))}\"" : "")} data-composition-points=\"{Geometry.RoutePointsValue([new Pt(start, Y(message)), new Pt(end, Y(message))])}\" d=\"M {N(start)} {y} L {N(end)} {y}\" class=\"{cls}\"{SvgAttrs.AnimateAttr(meta, "edge", index)} stroke-width=\"{N(strokeWidth)}\"{dash} marker-end=\"url(#{ChangeMarks.ChangeMarkerFor(message, marker, changeReview)})\"/>\n"
                + $"{MessageLabel(message, start, end)}{NoteBackdrop(message)}{note}\n"
                + "        </g>";
        }

        LegendLayout LegendLayoutFor(string? unfit = null) => new(
            X: 40,
            BaselineY: legendY,
            Width: viewBox[0] - 80,
            // The same content-based budget as legendRequiredHeight(): a wrapped
            // legend may use any rows it needs as long as it stays below the content.
            MinTitleY: Math.Max(LifelineTop, contentBottom + LEGEND_CONTENT_GAP),
            Unfit: unfit ?? (!meta.ContainsKey("legend") ? "hide" : "error"),
            DiagramType: "sequence");

        public string RenderLegend(string? unfit = null) => Legend.RenderLegend(ctx, LegendEntries(), LegendLayoutFor(unfit),
            renderSwatch: entry =>
            {
                if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } changeSwatch) return changeSwatch;
                // strokeWidth survives reviewLegendEntries' spread, so it stays keyed by kind.
                var strokeWidth = LegendCatalog.First(c => c.Kind == entry.Kind).StrokeWidth;
                return $"<path d=\"M {N(entry.X)} {N(entry.Baseline - 3)} L {N(entry.X + 34)} {N(entry.Baseline - 3)}\" class=\"{entry.ClassName}\" stroke-width=\"{N(strokeWidth ?? 1.4)}\"{(!string.IsNullOrEmpty(entry.Dash) ? $" stroke-dasharray=\"{entry.Dash}\"" : "")} marker-end=\"url(#{entry.Marker})\"/>";
            },
            locale: locale);

        // renderSvg(legend): the caller resolves the legend first (render-sequence.mjs:1498-1499, :1504-1506).
        public string RenderSvg(string legend)
        {
            var participantValues = participants.Values.ToList();
            // Same default-canvas contract as lifecycle: 920x760 is below the 1.55 wide
            // ratio, so without intrinsic-height the desktop Reader can neither narrow
            // nor scroll it and every default sequence fails the browser gate.
            var readerFit = meta["viewBox"].Truthy() ? "" : " data-reader-fit=\"width-first\"";
            var sb = new StringBuilder();
            sb.Append($"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\" data-sequence-column-fit=\"{columnFit}\"{readerFit} {SvgAttrs.SvgRootAttrs(ctx)} data-motion-choreography=\"sequence\">\n");
            sb.Append(SvgAttrs.SvgAccessibleText(ctx, "sequence")).Append('\n');
            sb.Append(Utils.RenderDefinitions(ChangeMarks.ChangeMarkerDefinitions(changeReview))).Append('\n');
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
