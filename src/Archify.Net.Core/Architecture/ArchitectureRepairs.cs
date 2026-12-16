using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-repairs.mjs at v3.3.5: validateWithRepairs. One instance per top-level render; its members are the closures
// of upstream's function. A candidate compile is `compileArchitecture(diagram, { discoverFixes: false })`: a new compiler on
// the candidate's context (RenderContext.ForCandidate). Upstream's `{ ...arch, … }` spreads share the authored objects; here
// a candidate is a deep clone that keeps the resolved brand marks (CloneDiagramWithBrandMarks).
sealed class ArchitectureRepairs(RenderContext ctx, ArchitectureCompiler compiled, bool layoutJsonMode)
{
    const int MaxLegacyRepairComponents = 40;
    const int MaxLegacyRepairConnections = 64;

    static readonly JsMap<string, string> CapacityFields = Fields();
    static JsMap<string, string> Fields()
    {
        var fields = new JsMap<string, string>();
        fields.Set("architecture/component-label-overflow", "label");
        fields.Set("architecture/component-sublabel-overflow", "sublabel");
        fields.Set("architecture/component-tag-overflow", "tag");
        fields.Set("architecture/component-text-height", "size");
        return fields;
    }

    static readonly HashSet<string> LabelConflicts = new(StringComparer.Ordinal)
    {
        "architecture/connection-label-overlap", "architecture/boundary-connection-label-overlap",
        "composition/label-gap", "composition/label-route-clearance", "composition/label-canvas-containment",
        "composition/label-arrowhead-mask", "composition/label-route-ownership",
    };

    readonly JsonObject arch = ctx.Diagram;
    JsonArray Components => arch["components"] as JsonArray ?? [];
    List<JsonObject> Connections => [.. arch["connections"].AsArrayOrEmpty().Select(node => (JsonObject)node!)];

    // validateWithRepairs (repairs:23-25, 647-688): the SVG, or null in layoutJsonMode.
    internal static string? ValidateWithRepairs(RenderContext ctx, ArchitectureCompiler compiled, bool layoutJsonMode) =>
        new ArchitectureRepairs(ctx, compiled, layoutJsonMode).Run();

    string? Run()
    {
        var connections = Connections;
        var components = Components;
        var legacyDiscovery = components.Count <= MaxLegacyRepairComponents
            && connections.Count <= MaxLegacyRepairConnections
            && (CanProbeFrameRepair() || connections.Any(conn => conn.ContainsKey("labelAt")));
        var sceneDiscovery = ReferenceRepair.CanProbeSceneRepairs(arch, true);
        var overlapDiscovery = sceneDiscovery && (connections.Any(conn => conn.ContainsKey("fromSide") || conn.ContainsKey("toSide"))
            || arch["meta"]?["viewBox"] is JsonArray
            || components.Any(c => c?["size"] is JsonArray || c?["pos"] is JsonArray));
        Func<Diagnostic, double, bool, Diagnostic>? repairLegend = sceneDiscovery ? (diagnostic, height, offersHeight) =>
        {
            AddFixedLegendHeightRepair(diagnostic, height, offersHeight, RepairOptions());
            return diagnostic;
        } : null;
        string? Validate()
        {
            compiled.ValidateArchitecture(AddReferenceRepairs,
                overlapDiscovery ? (errors, moves) => AddJointOverlapRepair(errors, moves, RepairOptions()) : null);
            if (!layoutJsonMode) return compiled.RenderSvg(repairLegend);
            if (arch["meta"]?["viewBox"] is JsonArray && arch["meta"]!.AsObject().ContainsKey("legend")) compiled.RenderLegend(repairLegend);
            return null;
        }
        if (!legacyDiscovery && !sceneDiscovery) return Validate();
        try
        {
            return ctx.Diagnostics.WithIsolatedRecording(Validate);
        }
        catch (ArchifyDiagnosticException error)
        {
            var diagnostics = error.Diagnostics;
            if (legacyDiscovery)
            {
                ProbeFrameRepair(diagnostics, compiled);
                AddVerifiedLabelAnchorRelease(diagnostics, compiled.Composition);
            }
            if (sceneDiscovery && diagnostics.Count > 0)
            {
                var options = RepairOptions();
                ReferenceRepair.AddEndpointSideRepair(arch, "connections", diagnostics, CompileRepairCandidate, options);
                AddComponentSizeRepair(diagnostics, options);
                AddComponentBoundsRepair(diagnostics, options);
                var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
                AddDirectLabelGapRepair(errors, options);
            }
            foreach (var diagnostic in diagnostics) ctx.Diagnostics.Record(diagnostic);
            throw;
        }
    }

    // repairOptions() (repairs:656-659).
    ProbeOptions RepairOptions() => new(ctx, compiled.QualityProfile)
    {
        HasVisibleLegend = compiled.HasVisibleLegend,
        BaselineLabelGeometry = compiled.ReferenceLabelGeometry,
    };

    ArchitectureCompiler Compile(JsonObject diagram) => new(ctx.ForCandidate(diagram), discoverFixes: false);

    JsonObject Clone() => ctx.Brands.CloneDiagramWithBrandMarks(DiagramType.Architecture, arch);

    static bool CheckedClean(JsonObject report, Func<JsonObject, bool> issueFails)
    {
        var composition = report.Obj("composition");
        var metrics = composition.Obj("metrics");
        return report["ok"].Truthy() && metrics.Num("desktopReadabilityIssues") == 0 && metrics.Num("viewportHeightIssues") == 0
            && !composition.Arr("issues").AsArrayOrEmpty().Any(issue => issueFails((JsonObject)issue!));
    }

    JsonObject CheckRender(JsonObject diagram, ArchitectureCompiler candidate) =>
        ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(ctx.ForCandidate(diagram), candidate.RenderSvg(), Utils.RenderCards(diagram["cards"] as JsonArray)));

    static bool UnpinnedAnchor(JsonObject connection) =>
        connection.ContainsKey("labelAt") && new[] { "labelDx", "labelDy", "labelSegment" }.All(field => !connection.ContainsKey(field));

    // addVerifiedLabelAnchorRelease (repairs:32-87).
    void AddVerifiedLabelAnchorRelease(IReadOnlyList<Diagnostic> diagnostics, ArchScene original)
    {
        if (diagnostics.Count == 0 || !diagnostics.All(diagnostic => LabelConflicts.Contains(diagnostic.Code))) return;
        var connections = Connections;
        var conflicting = new JsSet<int>();
        foreach (var diagnostic in diagnostics)
        {
            // A route that passes under someone else's label is not a label conflict
            // for the relationship whose shaft is obscured.
            if (diagnostic.Subject.Str("collection") != "connections") continue;
            if (diagnostic.Subject.Num("index") is not { } at || at < 0 || at != Math.Floor(at) || at >= connections.Count) continue;
            if (UnpinnedAnchor(connections[(int)at])) conflicting.Add((int)at);
        }
        const int maxAnchorsToRelease = 6;
        if (conflicting.Count == 0 || conflicting.Count > maxAnchorsToRelease) return;
        var diagram = Clone();
        foreach (var index in conflicting) ((JsonObject)diagram["connections"]![index]!).Remove("labelAt");
        var verified = ctx.Diagnostics.WithIsolatedRecording(() =>
        {
            try
            {
                var candidate = Compile(diagram);
                if (!candidate.VerifyLabelAnchorRelease(original, conflicting.ToHashSet())) return false;
                return CheckedClean(CheckRender(diagram, candidate), issue => issue.Str("code") == "composition/label-arrowhead-mask"
                    || (issue.Str("code") == "composition/label-route-ownership"
                        && issue.Obj("labelRelationship")?.Num("collectionIndex") is { } related && related == Math.Floor(related) && conflicting.Has((int)related)));
            }
            catch (ArchifyDiagnosticException candidateError) when (candidateError.Diagnostics.Count > 0)
            {
                return false;
            }
        });
        if (!verified) return;
        var primary = diagnostics.First(diagnostic => diagnostic.Subject.Num("index") is { } at && at == Math.Floor(at) && conflicting.Has((int)at));
        var sorted = conflicting.ToList();
        sorted.Sort();
        List<RepairChange> changes = [.. sorted.Select(index => RepairChange.Remove($"/connections/{index}/labelAt"))];
        primary.Evidence["verifiedRepair"] = new JsonObject
        {
            ["kind"] = "optional-release-conflicting-label-anchors", ["scope"] = "complete-architecture-compile", ["changes"] = RepairChange.ToJson(changes),
        };
        var primaryIndex = Js.Num(primary.Subject.Num("index")!.Value);
        primary.Subject["path"] = $"/connections/{primaryIndex}/labelAt";
        var previous = $"If the label position is optional, remove labelAt from connections[{primaryIndex}] and validate again.";
        primary.SupportedFixes.RemoveAll(fix => fix == previous);
        primary.SupportedFixes.Insert(0,
            $"if those connection label anchors are flexible, apply evidence.verifiedRepair together (remove {string.Join(", ", changes.Select(change => change.Path))}) to allow automatic label placement while preserving nodes, route settings, sides, and remaining anchors");
    }

    // frameRepairChanges (repairs:89-108).
    List<RepairChange> FrameRepairChanges(JsonObject proposal)
    {
        var original = arch;
        var originalConnections = original["connections"] as JsonArray;
        var proposalConnections = proposal["connections"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        var sides = new List<RepairChange>();
        for (var index = 0; index < proposalConnections.Count; index++)
        {
            var before = (JsonObject)originalConnections![index]!;
            if (before.Str("from") != before.Str("to")) continue;
            foreach (var field in new[] { "fromSide", "toSide" })
            {
                if (before.ContainsKey(field) && !proposalConnections[index].ContainsKey(field)) sides.Add(RepairChange.Remove($"/connections/{index}/{field}"));
            }
        }
        var positions = new List<RepairChange>();
        var proposalComponents = proposal["components"]!.AsArray();
        for (var index = 0; index < proposalComponents.Count; index++)
        {
            var pos = proposalComponents[index]!["pos"]!.AsArray();
            var originalPos = Components[index]!["pos"]!.AsArray();
            if (pos.Select((coordinate, axis) => coordinate!.D() != originalPos[axis]!.D()).Any(changed => changed))
                positions.Add(RepairChange.Replace($"/components/{index}/pos", pos.DeepClone()));
        }
        var anchors = new List<RepairChange>();
        for (var index = 0; index < proposalConnections.Count; index++)
        {
            proposalConnections[index].TryGetPropertyValue("labelAt", out var labelAt);
            var hasLabelAt = proposalConnections[index].ContainsKey("labelAt");
            var beforeObject = (JsonObject)originalConnections![index]!;
            beforeObject.TryGetPropertyValue("labelAt", out var before);
            var hadLabelAt = beforeObject.ContainsKey("labelAt");
            if ((hasLabelAt ? Js.Stringify(labelAt) : null) == (hadLabelAt ? Js.Stringify(before) : null)) continue;
            var path = $"/connections/{index}/labelAt";
            if (!hasLabelAt) anchors.Add(RepairChange.Remove(path));
            else anchors.Add(hadLabelAt ? RepairChange.Replace(path, labelAt?.DeepClone()) : RepairChange.Add(path, labelAt?.DeepClone()));
        }
        return [.. sides, .. positions, .. anchors];
    }

    // applyFrameRepairChanges (repairs:110-119): the exact patch on a fresh copy that keeps the brand marks.
    JsonObject ApplyFrameRepairChanges(IReadOnlyList<RepairChange> changes)
    {
        var diagram = Clone();
        ReferenceRepair.ApplyRepairChanges(diagram, changes);
        return diagram;
    }

    // `{ ...box, [axis]: value }`: the spread keeps the box's stored centre.
    static Box Shifted(Box box, double x, double y) => PlacementCandidates.At(box, x, y, box.Cx, box.Cy);

    // frameRepairPlacements (repairs:121-168).
    static IEnumerable<JsMap<string, Box>> FrameRepairPlacements(JsMap<string, Box> boxes, List<(ArchBoundary Frame, Box Box)> enclosures, bool alignMembers)
    {
        var frames = enclosures.Select(enclosure => enclosure.Frame).Distinct(ReferenceEqualityComparer.Instance).Cast<ArchBoundary>().ToList();
        if (alignMembers)
        {
            foreach (var frame in frames)
            {
                var members = frame.Wraps.Distinct(StringComparer.Ordinal).ToList();
                foreach (var id in members)
                {
                    var box = boxes.Get(id)!;
                    foreach (var peer in members)
                    {
                        if (peer == id) continue;
                        foreach (var axis in new[] { 0, 1 })
                        {
                            var other = boxes.Get(peer)!;
                            var coordinate = axis == 0 ? other.X : other.Y;
                            if (coordinate == (axis == 0 ? box.X : box.Y)) continue;
                            var aligned = axis == 0 ? Shifted(box, coordinate, box.Y) : Shifted(box, box.X, coordinate);
                            if (boxes.Values.All(entry => ReferenceEquals(entry, box) || !Geometry.RectsOverlap(aligned, entry, 12)))
                                yield return boxes.With(id, aligned);
                        }
                    }
                }
            }
        }

        foreach (var moved in PlacementCandidates.FrameEnclosureCandidates(boxes, enclosures)) yield return moved;
        foreach (var frame in frames)
        {
            var outsiders = enclosures.Where(enclosure => ReferenceEquals(enclosure.Frame, frame)).Select(enclosure => enclosure.Box).ToList();
            foreach (var axis in new[] { 0, 1 })
            {
                double Pos(Box box) => axis == 0 ? box.X : box.Y;
                double Perpendicular(Box box) => axis == 0 ? box.Y : box.X;
                double Extent(Box box) => axis == 0 ? box.Width : box.Height;
                double PerpendicularExtent(Box box) => axis == 0 ? box.Height : box.Width;
                var groups = new List<List<Box>> { outsiders };
                groups.AddRange(outsiders.Select(seed => boxes.Values.Where(box =>
                    !frame.Wraps.Contains(box.Id)
                    && Math.Abs(Perpendicular(box) - Perpendicular(seed)) < Math.Min(PerpendicularExtent(box), PerpendicularExtent(seed)) / 2).ToList()));
                foreach (var group in groups)
                {
                    var start = group.Min(Pos);
                    var end = group.Max(box => Pos(box) + Extent(box));
                    var (frameStart, frameExtent) = axis == 0 ? (frame.X, frame.Width) : (frame.Y, frame.Height);
                    foreach (var delta in new[] { frameStart + frameExtent + 24 - start, frameStart - 24 - end })
                    {
                        var translated = group.Select(box => axis == 0 ? Shifted(box, box.X + delta, box.Y) : Shifted(box, box.X, box.Y + delta)).ToList();
                        if (translated.Any(box => Pos(box) < 0 || boxes.Values.Any(other =>
                            !group.Any(member => ReferenceEquals(member, other)) && Geometry.RectsOverlap(box, other, 12)))) continue;
                        var moved = boxes.Clone();
                        foreach (var box in translated) moved.Set(box.Id, box);
                        yield return moved;
                    }
                }
            }
        }
    }

    // A failure the frame search reads: `diagnostic.labelRelationship?.collectionIndex ?? diagnostic.subject?.index` and its
    // code, for both the validation diagnostics and the checker's composition issues.
    sealed record FrameIssue(string? Code, double? Index)
    {
        public static FrameIssue Of(Diagnostic diagnostic) => new(diagnostic.Code, diagnostic.Subject.Num("index"));
        public static FrameIssue Of(JsonObject issue) =>
            new(issue.Str("code"), issue.Obj("labelRelationship")?.Num("collectionIndex") ?? issue.Obj("subject")?.Num("index"));
    }

    // labelConflictIndices (repairs:170-173). An undefined index never matches a relationship, so it is dropped.
    static JsSet<double> LabelConflictIndices(IEnumerable<FrameIssue> diagnostics)
    {
        var indices = new JsSet<double>();
        foreach (var diagnostic in diagnostics)
            if (diagnostic.Code is { } code && LabelConflicts.Contains(code) && diagnostic.Index is { } index) indices.Add(index);
        return indices;
    }

    // frameRepairGutters (repairs:175-197).
    IEnumerable<JsonObject> FrameRepairGutters(JsonObject diagram, JsMap<string, Box> boxes, JsSet<double> indices)
    {
        var connections = diagram["connections"] as JsonArray;
        foreach (var index in indices)
        {
            var relation = connections is not null && index >= 0 && index == Math.Floor(index) && index < connections.Count
                ? connections[(int)index] as JsonObject : null;
            if (relation is null || !relation["label"].Truthy() || Geometry.HasAuthoredLabelPlacement(relation)) continue;
            var from = relation.Str("from") is { } fromId ? boxes.Get(fromId) : null;
            var to = relation.Str("to") is { } toId ? boxes.Get(toId) : null;
            if (from is null || to is null || ReferenceEquals(from, to)) continue;
            var (left, right) = from.X <= to.X ? (from, to) : (to, from);
            var gap = right.X - left.X - left.Width;
            var extra = Math.Ceiling(RoutingGeometry.ConnectionLabelBoxAt(relation, new Pt(0, 0)).Width + 28 - gap);
            if (gap < 0 || extra <= 0) continue;
            foreach (var (moves, dx) in new (Func<JsonObject, bool>, double)[]
            {
                (component => component.Str("id") == left.Id, -extra),
                (component => component["pos"]![0]!.D() >= right.X, extra),
                (component => component.Str("id") == right.Id, extra),
            })
            {
                var candidate = ctx.Brands.CloneDiagramWithBrandMarks(DiagramType.Architecture, diagram);
                foreach (var node in candidate["components"]!.AsArray())
                {
                    var component = (JsonObject)node!;
                    if (!moves(component)) continue;
                    var pos = component["pos"]!.AsArray();
                    component["pos"] = new JsonArray(pos[0]!.D() + dx, pos[1]?.DeepClone());
                }
                if (candidate["components"]!.AsArray().All(node => node!["pos"]![0]!.D() >= 0)) yield return candidate;
            }
        }
    }

    // frameRepairLabelPlacement (repairs:199-219): null when no connection changes.
    JsonObject? FrameRepairLabelPlacement(FrameCandidate candidate, IEnumerable<FrameIssue> diagnostics,
        bool allAutomatic = false, bool releaseAnchors = true, bool freezeAffected = false)
    {
        var affected = LabelConflictIndices(diagnostics);
        var labels = new JsMap<int, LabelRect>();
        foreach (var label in candidate.Compiled.FinishedLabels()) labels.Set(label.RelationIndex!.Value, label);
        var before = new JsMap<int, LabelRect>();
        foreach (var label in candidate.Compiled.Composition.Labels) before.Set(label.RelationIndex!.Value, label);
        var diagram = ctx.Brands.CloneDiagramWithBrandMarks(DiagramType.Architecture, candidate.Diagram);
        var changed = false;
        var connections = diagram["connections"].AsArrayOrEmpty().Select(node => (JsonObject)node!).ToList();
        for (var index = 0; index < connections.Count; index++)
        {
            var connection = connections[index];
            if (affected.Has(index) && releaseAnchors && UnpinnedAnchor(connection))
            {
                connection.Remove("labelAt");
                changed = true;
                continue;
            }
            if (!(allAutomatic || affected.Has(index)) || Geometry.HasAuthoredLabelPlacement(connection)) continue;
            var label = labels.Get(index);
            var previous = before.Get(index);
            if (label is not null && previous is not null && (freezeAffected || label.Lx != previous.Lx || label.Ly != previous.Ly))
            {
                connection["labelAt"] = new JsonArray(label.Lx, label.Ly);
                changed = true;
            }
        }
        return changed ? diagram : null;
    }

    // canProbeFrameRepair (repairs:221-226).
    bool CanProbeFrameRepair() =>
        compiled.QualityProfile == "showcase"
        && arch["boundaries"].AsArrayOrEmpty().Any() && Components.Count <= MaxLegacyRepairComponents
        && arch["connections"].AsArrayOrEmpty().Count() <= MaxLegacyRepairConnections
        && Components.All(component => component?["pos"] is JsonArray);

    sealed record FrameCandidate(JsonObject Diagram, ArchitectureCompiler Compiled, List<RepairChange> Changes, List<FrameIssue> Diagnostics)
    {
        public bool Verified { get; init; }
        public int Enclosed { get; init; }
    }

    // probeFrameRepair (repairs:228-355).
    void ProbeFrameRepair(IReadOnlyList<Diagnostic> diagnostics, ArchitectureCompiler baseline)
    {
        if (!CanProbeFrameRepair()) return;
        var target = diagnostics.FirstOrDefault(diagnostic => diagnostic.Code == "layout/boundary-encloses-non-member");
        if (target is null) return;
        var loops = diagnostics.Where(diagnostic => diagnostic.Code == "layout/self-loop-ports").ToList();
        var loop = loops.FirstOrDefault();
        var loopIndex = loop?.Subject.Num("index");
        var relationships = Connections;
        var loopRelationship = loopIndex is { } at && at >= 0 && at == Math.Floor(at) && at < relationships.Count ? relationships[(int)at] : null;
        var shortSegments = diagnostics.Where(diagnostic => diagnostic.Code == "composition/short-interior-segment"
            && diagnostic.Subject.Str("collection") == "connections" && diagnostic.Subject.Num("index") == loopIndex).ToList();
        if (loops.Count > 1 || (loop is not null && (loopRelationship is null || loopRelationship.Str("from") != loopRelationship.Str("to")
            || shortSegments.Count != 1))) return;
        if (!diagnostics.All(diagnostic => diagnostic.Code == target.Code || LabelConflicts.Contains(diagnostic.Code)
            || ReferenceEquals(diagnostic, loop) || (loop is not null && ReferenceEquals(diagnostic, shortSegments[0])))) return;

        const int maxFrameRepairBuilds = 24;
        const int maxFrameRepairDepth = 3;
        const int maxInlineRepairChanges = 8;
        var remainingBuilds = maxFrameRepairBuilds;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        static bool OnlyLabelConflicts(FrameCandidate? candidate) => candidate is not null && candidate.Diagnostics.Count > 0
            && candidate.Diagnostics.All(diagnostic => diagnostic.Code is { } code && LabelConflicts.Contains(code));

        FrameCandidate? Evaluate(JsonObject proposal)
        {
            if (remainingBuilds == 0) return null;
            var changes = FrameRepairChanges(proposal);
            var key = Js.Stringify(RepairChange.ToJson(changes));
            if (changes.Count == 0 || tried.Contains(key)) return null;
            tried.Add(key);
            remainingBuilds -= 1;

            // Every candidate is the exact patch applied to a fresh copy of the original.
            var diagram = ApplyFrameRepairChanges(changes);
            return ctx.Diagnostics.WithIsolatedRecording(() =>
            {
                try
                {
                    var candidateCompiled = Compile(diagram);
                    var result = new FrameCandidate(diagram, candidateCompiled, changes, [.. candidateCompiled.RepairDiagnostics().Select(FrameIssue.Of)]);
                    if (result.Diagnostics.Count > 0 || !candidateCompiled.FrameRepairSceneFits(baseline.Composition)) return result;
                    var report = CheckRender(diagram, candidateCompiled);
                    var composition = report.Obj("composition");
                    var issues = composition.Arr("issues").AsArrayOrEmpty().Select(issue => (JsonObject)issue!).ToList();
                    var metrics = composition.Obj("metrics");
                    return result with
                    {
                        Diagnostics = [.. issues.Select(FrameIssue.Of)],
                        Verified = report["ok"].Truthy() && metrics.Num("desktopReadabilityIssues") == 0
                            && metrics.Num("viewportHeightIssues") == 0 && issues.Count == 0,
                    };
                }
                catch (ArchifyDiagnosticException candidateError) when (candidateError.Diagnostics.Count > 0)
                {
                    return null;
                }
            });
        }

        bool Accept(FrameCandidate? candidate)
        {
            if (candidate?.Verified != true) return false;
            var changes = candidate.Changes;
            target.Evidence["verifiedRepair"] = new JsonObject
            {
                ["kind"] = "optional-boundary-component-placement", ["scope"] = "complete-architecture-compile", ["changes"] = RepairChange.ToJson(changes),
            };
            var instructions = changes.Count <= maxInlineRepairChanges
                ? $"apply these edits together: {string.Join(", ", changes.Select(change => change.Op == "remove" ? $"remove {change.Path}" : $"set {change.Path} to {Js.Stringify(change.Value)}"))}"
                : "run `validate architecture <input> --quality showcase --json` and apply the edits in evidence.verifiedRepair together";
            target.SupportedFixes.Add($"If the listed positions, label anchors, and loop sides are flexible, {instructions}");
            return true;
        }

        var start = new FrameCandidate(arch, baseline, [], []);
        if (loop is not null)
        {
            var unpinned = Clone();
            var loopConnection = (JsonObject)unpinned["connections"]![(int)loopIndex!.Value]!;
            loopConnection.Remove("fromSide");
            loopConnection.Remove("toSide");
            var evaluated = Evaluate(unpinned);
            if (evaluated is null) return;
            start = evaluated;
        }

        var originalIssues = diagnostics.Select(FrameIssue.Of).ToList();
        for (var depth = 1; depth <= maxFrameRepairDepth && remainingBuilds > 0; depth += 1)
        {
            var (diagram, startCompiled) = (start.Diagram, start.Compiled);
            var boxes = startCompiled.Composition.Boxes;
            var enclosures = startCompiled.Enclosures();
            var placements = FrameRepairPlacements(boxes, enclosures, loop is not null)
                .Select(moved => (Moved: moved, Predicted: startCompiled.PredictedEnclosures(moved))).ToList();
            Js.Sort(placements, (a, b) => a.Predicted - b.Predicted);
            FrameCandidate? best = null;
            foreach (var (moved, _) in placements)
            {
                if (remainingBuilds == 0) break;
                var proposal = ctx.Brands.CloneDiagramWithBrandMarks(DiagramType.Architecture, diagram);
                foreach (var node in proposal["components"]!.AsArray())
                {
                    var component = (JsonObject)node!;
                    var box = moved.Get(component.Str("id") ?? "undefined")!;
                    component["pos"] = new JsonArray(box.X, box.Y);
                }
                var candidate = Evaluate(proposal);
                if (Accept(candidate)) return;
                if (candidate is null) continue;

                var enclosed = candidate.Compiled.Enclosures().Count;
                if (enclosed == 0 && OnlyLabelConflicts(candidate))
                {
                    var indices = LabelConflictIndices(candidate.Diagnostics);
                    foreach (var index in LabelConflictIndices(originalIssues)) indices.Add(index);
                    if (depth < maxFrameRepairDepth)
                    {
                        foreach (var gutter in FrameRepairGutters(candidate.Diagram, moved, indices))
                        {
                            var opened = Evaluate(gutter);
                            if (Accept(opened)) return;
                            if (loop is not null && OnlyLabelConflicts(opened))
                            {
                                var pinned = FrameRepairLabelPlacement(opened!, opened!.Diagnostics, releaseAnchors: false, freezeAffected: true);
                                if (pinned is not null && Accept(Evaluate(pinned))) return;
                            }
                        }
                    }
                    foreach (var allAutomatic in new[] { false, true })
                    {
                        var anchored = FrameRepairLabelPlacement(candidate, candidate.Diagnostics, allAutomatic: allAutomatic);
                        if (anchored is not null && Accept(Evaluate(anchored))) return;
                    }
                }
                if (enclosed > 0 && enclosed < enclosures.Count && (best is null || enclosed < best.Enclosed
                    || (enclosed == best.Enclosed && candidate.Diagnostics.Count < best.Diagnostics.Count)))
                {
                    best = candidate with { Enclosed = enclosed };
                }
            }
            if (best is null) break;
            start = best;
        }
    }

    // compileRepairCandidate (repairs:357-361): the probe's compile, validated without repair discovery.
    IRepairCompiled? CompileRepairCandidate(RenderContext candidateCtx)
    {
        var proposal = new ArchitectureCompiler(candidateCtx, discoverFixes: false);
        proposal.ValidateArchitecture();
        return proposal;
    }

    // preservesFrameClearance (repairs:363-377). An authored scene may already cut through an unrelated card. A repair
    // cannot introduce such a cut or a new implied frame membership.
    bool PreservesFrameClearance(IRepairCompiled candidate)
    {
        var before = compiled.Composition;
        var after = ((ArchitectureCompiler)candidate).Composition;
        var oldFrames = before.Titles.Boundaries;
        return after.Titles.Boundaries.Select((frame, index) => (frame, index)).All(entry =>
        {
            var (frame, index) = entry;
            var oldFrame = index < oldFrames.Count ? oldFrames[index] : null;
            return after.Boxes.Values.All(box =>
            {
                if (frame.Wraps.Contains(box.Id) || !Geometry.RectsOverlap(frame, box)) return true;
                var oldBox = before.Boxes.Get(box.Id)!;
                return oldFrame is not null && Geometry.RectsOverlap(oldFrame, oldBox)
                    && (!ArchitectureCompiler.RectContains(frame, box) || ArchitectureCompiler.RectContains(oldFrame, oldBox));
            });
        });
    }

    ReferenceProbe GeometryProbe(ProbeOptions options, int? maxProbes = null) =>
        ReferenceRepair.ReferenceProbe(arch, "connections", CompileRepairCandidate, options with
        {
            PreserveOwnBends = true,
            VerifyCompiled = PreservesFrameClearance,
            MaxProbes = maxProbes ?? options.MaxProbes,
        });

    int ComponentIndex(string? id)
    {
        var components = Components;
        for (var index = 0; index < components.Count; index++) if (components[index].Str("id") == id) return index;
        return -1;
    }

    // authoredPositionChange (repairs:379-384).
    RepairChange? AuthoredPositionChange(string id, JsonArray value)
    {
        var index = ComponentIndex(id);
        if (index < 0 || Components[index]?["pos"] is not JsonArray
            || Connections.Any(edge => (edge.Str("from") == id || edge.Str("to") == id) && edge.ContainsKey("via"))) return null;
        return RepairChange.Replace($"/components/{index}/pos", value);
    }

    // verifyGeometryRepair (repairs:386-391).
    bool VerifyGeometryRepair(IReadOnlyList<RepairChange> changes, ProbeOptions options) => GeometryProbe(options).Verify(changes);

    // addJointOverlapRepair (repairs:393-440).
    void AddJointOverlapRepair(List<Diagnostic> errors, IReadOnlyDictionary<Diagnostic, List<OverlapPlacement>> proposedMove, ProbeOptions options)
    {
        const int maxJointOverlapErrors = 4;
        const int maxJointOverlapAssignmentsToProbe = 2;
        if (errors.Count < 1 || errors.Count > maxJointOverlapErrors
            || !errors.All(diagnostic => diagnostic.Code == "layout/component-overlap" && proposedMove.ContainsKey(diagnostic))) return;
        var subjectIndices = errors.Select(diagnostic => ComponentIndex(diagnostic.Subject.Str("nodeId"))).ToList();
        if (subjectIndices.Any(index => index < 0)) return;
        var perError = errors.Select(diagnostic => proposedMove[diagnostic]
            .Select(placement => AuthoredPositionChange(placement.Box.Id, new JsonArray(placement.Pos.X, placement.Pos.Y)))
            .OfType<RepairChange>().ToList()).ToList();
        if (perError.Any(choices => choices.Count == 0)) return;

        var assignments = new List<List<RepairChange>>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        void BuildAssignments(int errorIndex, JsMap<string, RepairChange> current)
        {
            if (errorIndex == perError.Count)
            {
                List<RepairChange> edits = [.. current.Values];
                if (seenKeys.Add(Js.Stringify(RepairChange.ToJson(edits)))) assignments.Add(edits);
                return;
            }
            foreach (var change in perError[errorIndex])
            {
                var existing = current.Get(change.Path);
                if (existing is not null && (existing.Value![0]!.D() != change.Value![0]!.D() || existing.Value[1]!.D() != change.Value[1]!.D())) continue;
                BuildAssignments(errorIndex + 1, current.With(change.Path, change));
            }
        }
        BuildAssignments(0, new JsMap<string, RepairChange>());
        Js.Sort(assignments, (a, b) => a.Count - b.Count);
        var probe = GeometryProbe(options);
        foreach (var edits in assignments.Take(maxJointOverlapAssignmentsToProbe))
        {
            if (!probe.Verify(edits)) continue;
            for (var index = 0; index < errors.Count; index++)
            {
                var subjectIndex = subjectIndices[index];
                errors[index].Subject["path"] = $"/components/{subjectIndex}{(Components[subjectIndex]?["pos"] is JsonArray ? "/pos" : "")}";
            }
            ReferenceRepair.AddVerifiedSceneRepair(arch, errors, "optional-component-position", edits, "If the component positions are flexible, ");
            return;
        }
    }

    // addDirectLabelGapRepair (repairs:442-468).
    void AddDirectLabelGapRepair(List<Diagnostic> errors, ProbeOptions options)
    {
        if (errors.Count != 1 || errors[0].Code != "composition/label-gap" || arch["layout"]?["mode"].Truthy() == true) return;
        var diagnostic = errors[0];
        var index = (int)diagnostic.Subject.Num("index")!.Value;
        var connection = Connections[index];
        var (from, to) = (connection.Str("from"), connection.Str("to"));
        var points = compiled.EndpointRoute(index).Points;
        if (points.Count != 2) return;
        var (start, end) = (points[0], points[1]);
        var (dx, dy) = (end.X - start.X, end.Y - start.Y);
        const double labelGapAxisTolerance = 0.0001;
        var axis = Math.Abs(dy) < labelGapAxisTolerance && Math.Abs(dx) >= labelGapAxisTolerance ? 0
            : Math.Abs(dx) < labelGapAxisTolerance && Math.Abs(dy) >= labelGapAxisTolerance ? 1 : -1;
        if (axis < 0) return;
        var id = (axis == 0 ? end.X > start.X : end.Y > start.Y) ? to : from;
        var componentIndex = ComponentIndex(id);
        if (componentIndex < 0 || Components[componentIndex]?["pos"] is not JsonArray pos) return;
        var minimumGapPx = diagnostic.Evidence.Num("minimumGapPx") ?? double.NaN;
        var clearGapPx = diagnostic.Evidence.Num("clearGapPx") ?? double.NaN;
        var value = (JsonArray)pos.DeepClone();
        value[axis] = value[axis]!.D() + Math.Ceiling(minimumGapPx - clearGapPx);
        var change = AuthoredPositionChange(id!, value);
        if (change is null || !VerifyGeometryRepair([change], options)) return;
        diagnostic.Subject["path"] = $"/connections/{index}/label";
        ReferenceRepair.AddVerifiedSceneRepair(arch, errors, "optional-component-position", [change], "If the component positions are flexible, ");
    }

    // addFixedLegendHeightRepair (repairs:470-478).
    void AddFixedLegendHeightRepair(Diagnostic diagnostic, double height, bool offersHeight, ProbeOptions options)
    {
        var viewBox = arch["meta"]!["viewBox"]!.AsArray();
        var oldHeight = viewBox[1]!.D();
        if (!offersHeight || !double.IsFinite(height) || height <= oldHeight) return;
        List<RepairChange> changes = [RepairChange.Replace("/meta/viewBox", new JsonArray(viewBox[0]?.DeepClone(), height))];
        if (!VerifyGeometryRepair(changes, options with { HasVisibleLegend = true })) return;
        ReferenceRepair.AddVerifiedSceneRepair(arch, [diagnostic], "optional-viewbox-size", changes, "If the canvas can grow, ");
    }

    // addComponentSizeRepair (repairs:480-528).
    void AddComponentSizeRepair(IReadOnlyList<Diagnostic> diagnostics, ProbeOptions options)
    {
        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
        if (errors.Count == 0 || !errors.All(diagnostic => CapacityFields.Has(diagnostic.Code))) return;
        var byId = new JsMap<string, List<Diagnostic>>();
        foreach (var diagnostic in errors)
        {
            var nodeId = diagnostic.Subject.Str("nodeId");
            if (string.IsNullOrEmpty(nodeId)) return;
            if (!byId.Has(nodeId)) byId.Set(nodeId, []);
            byId.Get(nodeId)!.Add(diagnostic);
        }
        var indices = new JsMap<string, int>();
        var components = Components;
        for (var index = 0; index < components.Count; index++)
        {
            var id = components[index].Str("id");
            if (id is null || !byId.Has(id)) continue;
            if (indices.Has(id)) return;
            indices.Set(id, index);
        }
        if (indices.Count != byId.Count) return;

        foreach (var diagnostic in errors)
        {
            diagnostic.Subject["path"] = $"/components/{indices.Get(diagnostic.Subject.Str("nodeId")!)}/{CapacityFields.Get(diagnostic.Code)}";
        }

        const int maxSizeRepairProbes = 8;
        var probe = GeometryProbe(options, maxSizeRepairProbes);
        bool VerifyReference(IReadOnlyList<RepairChange> changes) => probe.Verify(changes);
        if (indices.Values.All(index => components[index]?["size"] is JsonArray))
        {
            var sizes = indices.Entries.Select(entry => (entry.Value,
                Size: compiled.ComponentCapacitySize(entry.Value, byId.Get(entry.Key)!.Any(diagnostic => CapacityFields.Get(diagnostic.Code) == "size")))).ToList();
            if (sizes.All(entry => entry.Size is not null))
            {
                List<RepairChange> changes = [.. sizes.Select(entry => RepairChange.Replace($"/components/{entry.Value}/size", new JsonArray(entry.Size![0], entry.Size[1])))];
                if (VerifyReference(changes))
                {
                    ReferenceRepair.AddVerifiedSceneRepair(arch, errors, "optional-component-size", changes, "If the authored component sizes are flexible, ");
                    return;
                }
            }
        }

        var field = CapacityFields.Get(errors[0].Code);
        if ((field != "label" && field != "sublabel") || !errors.All(diagnostic => CapacityFields.Get(diagnostic.Code) == field)) return;
        if (field == "label")
        {
            // The full candidate compile checks whether the ID fits the card.
            ReferenceRepair.AddCardBackedLabelRepair(arch, "components", errors, "component", (_, _) => true, VerifyReference);
        }
        else
        {
            ReferenceRepair.AddCardBackedSublabelRepair(arch, "components", errors, "component", VerifyReference);
        }
    }

    // addComponentBoundsRepair (repairs:530-572).
    void AddComponentBoundsRepair(IReadOnlyList<Diagnostic> diagnostics, ProbeOptions options)
    {
        var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
        if (errors.Count == 0 || !errors.All(diagnostic => diagnostic.Code == "layout/component-out-of-bounds"
            || (diagnostic.Code == "layout/boundary-out-of-bounds" && diagnostic.Subject["path"].Truthy()))) return;
        double Overflow(Diagnostic diagnostic, string side) => diagnostic.Evidence.Obj("overflow").Num(side) ?? double.NaN;
        var overflowsOrigin = errors.Any(diagnostic => Overflow(diagnostic, "left") > 0 || Overflow(diagnostic, "top") > 0);
        var overflowsFarEdge = errors.Any(diagnostic => Overflow(diagnostic, "right") > 0 || Overflow(diagnostic, "bottom") > 0);
        if (overflowsOrigin == overflowsFarEdge || (overflowsOrigin && errors.Any(diagnostic => diagnostic.Code == "layout/boundary-out-of-bounds"))) return;

        var indices = errors.Select(diagnostic => diagnostic.Code == "layout/component-out-of-bounds"
            ? ComponentIndex(diagnostic.Subject.Str("nodeId")) : (int?)null).ToList();
        if (indices.Contains(-1)) return;
        List<RepairChange> changes;
        if (overflowsFarEdge)
        {
            if (arch["meta"]?["viewBox"] is not JsonArray viewBox) return;
            var (width, height) = (viewBox[0]!.D(), viewBox[1]!.D());
            var bounds = errors.Select(diagnostic => diagnostic.Evidence.Obj("bounds")).ToList();
            changes = [RepairChange.Replace("/meta/viewBox", new JsonArray(
                bounds.Select(box => Math.Ceiling(box.Num("x")!.Value + box.Num("width")!.Value)).Prepend(width).Max(),
                bounds.Select(box => Math.Ceiling(box.Num("y")!.Value + box.Num("height")!.Value)).Prepend(height).Max()))];
        }
        else
        {
            var mode = arch["layout"]?["mode"];
            if (mode.Truthy() && mode.Str0() != "free") return;
            var connections = Connections;
            changes = [];
            var distinct = indices.OfType<int>().Distinct().ToList();
            distinct.Sort();
            foreach (var index in distinct)
            {
                var component = (JsonObject)Components[index]!;
                var id = component.Str("id");
                if (component["pos"] is not JsonArray pos
                    || connections.Any(edge => (edge.Str("from") == id || edge.Str("to") == id) && edge["via"] is JsonArray { Count: > 0 })) return;
                changes.Add(RepairChange.Replace($"/components/{index}/pos", new JsonArray([.. pos.Select(value => (JsonNode?)Math.Max(0, value!.D()))])));
            }
        }

        if (!VerifyGeometryRepair(changes, options)) return;
        for (var index = 0; index < errors.Count; index++)
        {
            if (indices[index] is { } componentIndex)
                errors[index].Subject["path"] = $"/components/{componentIndex}{(overflowsOrigin ? "/pos" : "")}";
        }
        ReferenceRepair.AddVerifiedSceneRepair(arch, diagnostics, overflowsFarEdge ? "optional-viewbox-size" : "optional-component-position", changes,
            overflowsFarEdge ? "If the canvas can grow, " : "If the component positions are flexible, ", affected: errors);
    }

    static void SetFixes(Diagnostic diagnostic, params string[] fixes)
    {
        diagnostic.FixesOmitted = false;
        diagnostic.SupportedFixes.Clear();
        diagnostic.SupportedFixes.AddRange(fixes);
    }

    // addReferenceRepairs (repairs:574-645): the validator's repairReferences, on the raw details before they are thrown.
    void AddReferenceRepairs(List<Diagnostic> diagnostics)
    {
        if (!diagnostics.Any(diagnostic => diagnostic.Code is "architecture/unknown-endpoint" or "architecture/unknown-boundary-member")) return;
        var (ids, repairSearchSkipped) = ReferenceRepair.EndpointReferenceSearch(arch, "components");
        var verifyReference = ReferenceRepair.ReferenceProbe(arch, "connections", CompileRepairCandidate, new ProbeOptions(ctx, compiled.QualityProfile)
        {
            HasVisibleLegend = repairSearchSkipped is null && ids.Count > 0 && compiled.HasVisibleLegend,
            BaselineLabelGeometry = compiled.ReferenceLabelGeometry,
        });
        static ReferenceRepair.ReferenceSite Reference(Diagnostic diagnostic) => new(
            diagnostic.Code == "architecture/unknown-endpoint" ? diagnostic.Evidence.Str("unknownNodeId")
                : diagnostic.Code == "architecture/unknown-boundary-member" ? diagnostic.Evidence.Str("unknownComponentId") : null,
            VerifiedEvidence: diagnostic.Code == "architecture/unknown-endpoint" ? id => new JsonObject { ["verifiedNodeId"] = id } : null);
        var skipVerify = ReferenceRepair.GroupedReferenceDiagnostics(diagnostics, Reference);
        ReferenceRepair.AddEndpointReferenceRepairs(diagnostics, "architecture", ids, repairSearchSkipped,
            (candidates, index, field) => verifyReference.Verify(candidates, index, field), Rank, allowSelfEdges: true, skipVerify: skipVerify);
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Code != "architecture/unknown-boundary-member") continue;
            var (subject, evidence) = (diagnostic.Subject, diagnostic.Evidence);
            var path = subject.Str("path") ?? "undefined";
            diagnostic.DefaultFixes("Check the source for the intended component before replacing this boundary member.");
            if (repairSearchSkipped is not null)
            {
                evidence["repairSearchSkipped"] = repairSearchSkipped;
                continue;
            }
            var parts = path.Split('/');
            var boundaryIndex = int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
            var wrapIndex = int.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture);
            var wraps = arch["boundaries"]![boundaryIndex]!["wraps"].AsArrayOrEmpty().Select(node => node.Str0()).ToList();
            var unknownComponentId = evidence.Str("unknownComponentId");
            List<string> candidates = [.. ids.Where(id => !wraps.Contains(id) && unknownComponentId is not null && ReferenceCandidates.OneEditAway(unknownComponentId, id))];
            evidence["candidates"] = new JsonArray([.. candidates.Select(id => (JsonNode?)id)]);
            if (candidates.Count > 1)
            {
                SetFixes(diagnostic, $"Check the source to distinguish the declared ids {string.Join(", ", candidates.Select(id => Js.Stringify(id)))}.");
                continue;
            }
            if (candidates.Count == 1 && !skipVerify.Contains(diagnostic) && verifyReference.Verify(candidates[0], (candidate, value) =>
            {
                candidate["boundaries"]![boundaryIndex]!["wraps"]![wrapIndex] = value;
                return true;
            }))
            {
                var id = candidates[0];
                evidence["verifiedComponentId"] = id;
                SetFixes(diagnostic, $"if {Js.Stringify(id)} belongs in boundary {Js.Stringify(subject["boundary"])} in the source, set {path} to {Js.Stringify(id)}");
            }
        }
        ReferenceRepair.AddReferenceBundles(arch, "components", diagnostics, Reference, "component", "verifiedComponentId",
            (changes, mutate) => verifyReference.Verify(changes, mutate),
            valid: (candidate, changes) => changes.All(change =>
            {
                var parts = change.Path.Split('/');
                if (parts[1] != "boundaries") return true;
                var wraps = candidate["boundaries"]![int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)]!["wraps"].AsArrayOrEmpty()
                    .Select(node => node is null ? "null" : Js.Stringify(node)).ToList();
                return wraps.Distinct(StringComparer.Ordinal).Count() == wraps.Count;
            }));
    }

    // addReferenceRepairs' rank (repairs:591-610): neighbors of the other endpoint first, then the nearest card, then the id.
    IEnumerable<string> Rank(IReadOnlyList<string> eligible, int index, string field, string? otherId)
    {
        if (eligible.Count == 0) return eligible;
        var neighbors = new JsSet<string>();
        var connections = Connections;
        for (var edgeIndex = 0; edgeIndex < connections.Count; edgeIndex++)
        {
            if (edgeIndex == index) continue;
            var edge = connections[edgeIndex];
            if (edge.Str("from") == otherId && edge.Str("to") is { } to) neighbors.Add(to);
            if (edge.Str("to") == otherId && edge.Str("from") is { } from) neighbors.Add(from);
        }
        var boxes = compiled.Composition.Boxes;
        var anchor = otherId is null ? null : boxes.Get(otherId);
        double Distance(string id)
        {
            if (anchor is null) return 0;
            var box = boxes.Get(id)!;
            var dx = Math.Max(Math.Max(0, anchor.X - box.X - box.Width), box.X - anchor.X - anchor.Width);
            var dy = Math.Max(Math.Max(0, anchor.Y - box.Y - box.Height), box.Y - anchor.Y - anchor.Height);
            return Js.Hypot(dx, dy);
        }
        var ranked = eligible.Where(id => id != otherId).ToList();
        Js.Sort(ranked, (a, b) =>
        {
            var byNeighbor = (neighbors.Has(b) ? 1 : 0) - (neighbors.Has(a) ? 1 : 0);
            if (byNeighbor != 0) return byNeighbor;
            var byDistance = Distance(a) - Distance(b);
            if (byDistance != 0 && !double.IsNaN(byDistance)) return byDistance;
            return Js.LocaleCompare(a, b);
        });
        return ranked;
    }
}
