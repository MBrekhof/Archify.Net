using System.Text.Json.Nodes;

namespace Archify.Net;

// One proposed move of an overlapping pair (validation:304-305): `{ pos, relation, box }`.
internal sealed record OverlapPlacement(Pt Pos, string Relation, Box Box);

// architecture-validation.mjs at v3.5.0: validateScene with every gate's code, message, severity, subject, evidence and
// supportedFixes, in upstream's emission order, with the repair probes behind `offerOverlapRepairs` (the box separation and
// label-anchor searches, validation:245-400 and 776-849, with their `compileArchitecture(…, { discoverFixes: false })`
// re-compile) and the `repairReferences` / `repairOverlaps` hooks of validateWithRepairs. Each probe sits inside a branch that
// has already failed (an overlapping pair, a label on a component), so a successful render never reaches one.
public sealed partial class ArchitectureCompiler
{
    const double MinimumConnectionDistance = 24;
    const int MaxReportedOverlapPairs = 256;
    // repairLimits (validation:31-39).
    const int SceneComponentsLimit = 24;
    const int SceneConnectionsLimit = 48;
    const int BoxSeparationComponentsLimit = 64;
    const int BoxSeparationPairsLimit = 16;
    const int OverlapRouteProbesLimit = 8;
    const int LabelRouteProbesLimit = 8;
    const int LabelAnchorRunsLimit = 4;

    static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
    static bool Has(JsMap<string, Box> map, string? id) => id is not null && map.Has(id);

    // `{ key: value }` where an undefined value drops the key (normalizedDiagnostic / JSON.stringify).
    static void CopyKey(JsonObject target, string key, JsonObject? source, string? sourceKey = null)
    {
        if (source is not null && source.TryGetPropertyValue(sourceKey ?? key, out var value)) target[key] = value?.DeepClone();
    }

    // ---- Validation: mechanical correctness, never layout taste -----------------
    static JsonObject ComponentDiagnosticBox(Box component)
    {
        var box = LayoutReport.ComponentBox(component);
        box["x"] = component.X;
        box["y"] = component.Y;
        if (component.Source.Arr("pos") is { } pos) box["pos"] = pos.DeepClone();
        return box;
    }

    static JsonObject Subject(string nodeId) => new() { ["diagramType"] = "architecture", ["nodeId"] = nodeId };

    // Keep each warning on one line. The evidence retains the original text.
    static string Caption(string? text) => Js.Stringify(Js.Trim(WhitespaceRun().Replace(text ?? "", " ")));

    [System.Text.RegularExpressions.GeneratedRegex(@"[\s\u0085\uFEFF]+")]   // .NET's \s lacks JavaScript's U+FEFF
    private static partial System.Text.RegularExpressions.Regex WhitespaceRun();

    // Rounding to the cutoff would make a warning look like a passing measurement.
    static string Px(double value, double cutoff = 0)
    {
        var rounded = Js.ToNumber(Js.ToFixed(value, 1));
        return Js.Num(rounded == cutoff ? Js.ToNumber(Js.ToFixed(value, 4)) : rounded);
    }

    // architectureRouteAdvisories: warnings about the scene that was drawn. Run only after selection; some layout and
    // repair probes reject any diagnostic.
    internal List<Diagnostic> RouteAdvisories()
    {
        const double proximity = 24;
        var scene = composition;
        var advisories = new List<Diagnostic>();
        string Card(string? id) => Caption(id is not null && scene.Boxes.Get(id)?.Source.Str("label") is { Length: > 0 } label ? label : id);
        string Endpoints(JsonObject edge) => $"{Card(edge.Str("from"))} → {Card(edge.Str("to"))}";
        JsonObject Subject(SceneRoute route)
        {
            var subject = ConnectionSubject(route.Relation, route.RelationIndex);
            subject["path"] = $"/connections/{Js.Num(route.RelationIndex)}";
            return subject;
        }
        var paths = RoundedRoutePaths(scene.Routes);
        foreach (var group in ArchitectureOutlineRuns(scene, paths).GroupBy(run => run.Route))
        {
            var (route, relation) = (group.Key, group.Key.Relation);
            var name = relation["label"].Truthy() ? $"The {Caption(relation.Str("label"))} line" : $"The line {Endpoints(relation)}";
            var runs = group.ToList();
            Js.Sort(runs, (a, b) => a.DistancePx - b.DistancePx is var d && d != 0 ? d : b.OverlapLengthPx - a.OverlapLengthPx);
            var nearest = runs[0];
            var outline = nearest.Outline.Card is { } card ? Card(card.Id) : Caption(nearest.Outline.Frame!.Label);
            advisories.Add(new("architecture/outline-run", Severity.Warning,
                $"{name} runs {Px(nearest.DistancePx)} px from the {nearest.Outline.Border.Side} edge of {outline}"
                    + $" for {Px(nearest.OverlapLengthPx, RoutingGeometry.OUTLINE_RUN_LENGTH)} px{(runs.Count > 1 ? $" (closest of {Js.Num(runs.Count)} runs)" : "")}.",
                Subject(route),
                new JsonObject
                {
                    ["runs"] = new JsonArray([.. runs.Select(run =>
                    {
                        var json = new JsonObject();
                        if (run.Outline.Card is { } box) json["componentId"] = box.Id;
                        else
                        {
                            CopyKey(json, "frameLabel", run.Outline.Frame!.Source, "label");
                            CopyKey(json, "frameKind", run.Outline.Frame.Source, "kind");
                            json["frameIndex"] = run.Outline.Frame.AuthoredIndex;
                        }
                        json["side"] = run.Outline.Border.Side;
                        json["segmentIndex"] = run.SegmentIndex;
                        json["distancePx"] = run.DistancePx;
                        json["overlapLengthPx"] = run.OverlapLengthPx;
                        return (JsonNode?)json;
                    })]),
                    ["thresholdPx"] = RoutingGeometry.OUTLINE_RUN_GAP, ["minimumOverlapPx"] = RoutingGeometry.OUTLINE_RUN_LENGTH,
                },
                ["If the line is hard to follow, leave more space between the cards you can move."], null));
        }
        foreach (var route in scene.Routes)
        {
            var label = scene.Labels.LastOrDefault(rect => rect.RelationIndex == route.RelationIndex);
            if (label is null || !Geometry.HasAuthoredLabelPlacement(route.Relation)) continue;
            var distance = RouteCrossings.DrawnPathRectClearance(paths.Get(route.RelationIndex)!, label);
            if (!double.IsFinite(distance) || distance <= proximity + Geometry.NumericClearancePx) continue;
            var controls = Geometry.LabelPlacementControls(route.Relation, route.Points);
            var fix = controls.Count > 0 ? $"adjust {string.Join(" and ", controls)}" : "remove labelSegment to allow automatic placement";
            advisories.Add(new("architecture/label-drift", Severity.Warning,
                $"The {Caption(label.Label)} label is {Px(distance, proximity)} px from its line ({Endpoints(route.Relation)}).",
                Subject(route),
                new JsonObject { ["label"] = label.Label, ["distancePx"] = distance, ["thresholdPx"] = proximity },
                [$"If the label can move, {fix} on connections[{Js.Num(route.RelationIndex)}]. Keep it clear of cards and other lines."], null));
        }
        return advisories;
    }

    static JsonObject ConnectionSubject(JsonObject conn, int index)
    {
        var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections", ["index"] = index };
        if (conn["id"].Truthy()) subject["id"] = conn["id"]!.DeepClone();
        CopyKey(subject, "from", conn);
        CopyKey(subject, "to", conn);
        return subject;
    }

    static JsonArray PointsJson(IEnumerable<Pt> points) => new([.. points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y))]);

    // `{ kind: b.kind, label: b.label, wraps: b.wraps }` of the resolved boundary, a spread of the authored one.
    static JsonObject BoundarySubject(ArchBoundary b)
    {
        var subject = new JsonObject();
        CopyKey(subject, "kind", b.Source);
        CopyKey(subject, "label", b.Source);
        CopyKey(subject, "wraps", b.Source);
        return subject;
    }

    void ValidateScene(ArchScene scene, RouteSource candidate, bool? offerOverlapRepairs = null,
        Action<List<Diagnostic>>? repairReferences = null, Action<List<Diagnostic>, IReadOnlyDictionary<Diagnostic, List<OverlapPlacement>>>? repairOverlaps = null)
    {
        var offer = offerOverlapRepairs ?? discoverFixes;
        var originalScene = scene;
        var routes = scene.Routes;
        var components = scene.Boxes;
        var connectionLabels = scene.Labels;
        var boundaries = scene.Titles.Boundaries;
        var viewBox = scene.ViewBox;
        RoutedPath PathOf(JsonObject conn) => CanRoute(conn) ? candidate.PathFor(conn) : new RoutedPath("undefined", []);
        List<Pt> PointsFor(JsonObject conn) => PathOf(conn).Points;
        var compositionFrames = boundaries.Select((boundary, index) => new Frame(boundary.X, boundary.Y, boundary.Width, boundary.Height,
            Radius: BoundaryRadius(boundary),
            Kind: Truthy(boundary.Kind) ? boundary.Kind : "boundary",
            Label: boundary.Label,
            Id: boundary.Source["id"].Truthy() ? boundary.Source["id"]!.DeepClone() : JsonValue.Create((double)index))).ToList();
        var problems = new List<string>();
        var diagnostics = new List<Diagnostic>();
        var quality = qualityProfile;
        var showcase = quality == "showcase";
        if (scene.Titles.ReadabilityProblem is { } readabilityProblem) problems.Add(readabilityProblem);
        var authoredComponents = arch["components"].AsArrayOrEmpty().ToList();
        if (components.Count != authoredComponents.Count)
        {
            var duplicates = DiagnosticSink.DuplicateDeclarationDiagnostics("architecture", "components",
                [.. authoredComponents.Select(node => node.Str("id"))], _ => "Component ids must be unique.");
            diagnostics.AddRange(duplicates);
            problems.AddRange(duplicates.Select(d => d.Message));
        }
        if (grid is not null)
        {
            Grid.ValidateGridPlacement(arch, grid, problems);
        }

        // `new Map(sizedComponents.map(([c], index) => [c.id, index]))`: a repeated id keeps its last index.
        var componentIndexById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < authoredComponents.Count; index++) componentIndexById[authoredComponents[index].Str("id") ?? "undefined"] = index;
        foreach (var c in components.Values)
        {
            var compIndex = componentIndexById[c.Id];
            var label = c.Source.Str("label");
            if (!Geometry.IsFinitePoint(c.X, c.Y, c.Width, c.Height))
            {
                var pos = c.Source["pos"];
                var needsFreePos = grid is null && automaticPositions is null && pos is not JsonArray { Count: 2 };
                var message = needsFreePos
                    ? $"Component \"{c.Id}\" must include pos [x, y] when layout.mode is omitted (free placement)."
                    : $"Component \"{c.Id}\" has non-finite pos/size — pos and size must be [number, number].";
                var path = $"/components/{Js.Num(compIndex)}";
                var fix = grid is not null
                    ? $"Set row and col or a finite [x, y] pos array on component \"{c.Id}\"."
                    : $"Add a finite [x, y] pos array on component \"{c.Id}\".";
                if (!needsFreePos)
                {
                    if (c.Source.ContainsKey("pos") && (pos is not JsonArray || !Geometry.IsFinitePoint(c.X, c.Y)))
                    {
                        path += "/pos";
                        fix = $"Set the pos of component \"{c.Id}\" to a finite [x, y] array.";
                    }
                    else if (c.Source.ContainsKey("size") && !Geometry.IsFinitePoint(c.Width, c.Height))
                    {
                        path += "/size";
                        fix = $"Set the size of component \"{c.Id}\" to a finite [width, height] array with positive values.";
                    }
                }
                diagnostics.Add(new("architecture/non-finite-component-geometry", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "architecture", ["nodeId"] = c.Id, ["path"] = path },
                    new JsonObject { ["pos"] = pos?.DeepClone(), ["size"] = new JsonArray(c.Width, c.Height) },
                    [fix], null));
                problems.Add(message);
                continue;
            }
            if (c.Width <= 0 || c.Height <= 0)
            {
                var message = $"Component \"{c.Id}\" has invalid size {Js.Num(c.Width)}x{Js.Num(c.Height)} — width and height must be greater than 0.";
                diagnostics.Add(new("architecture/invalid-component-size", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "architecture", ["nodeId"] = c.Id, ["path"] = $"/components/{Js.Num(compIndex)}/size" },
                    new JsonObject { ["width"] = c.Width, ["height"] = c.Height },
                    [$"set component \"{c.Id}\" width and height to values greater than 0"], null));
                problems.Add(message);
                continue;
            }
            if (c.X < 0 || c.Y < 0 || c.X + c.Width > viewBox[0] || c.Y + c.Height > viewBox[1])
            {
                var message = $"Component \"{c.Id}\" falls outside the viewBox {Js.Num(viewBox[0])}x{Js.Num(viewBox[1])} — adjust pos/size or set a larger meta.viewBox.";
                var (left, top, right, bottom) = (Math.Max(0, -c.X), Math.Max(0, -c.Y),
                    Math.Max(0, c.X + c.Width - viewBox[0]), Math.Max(0, c.Y + c.Height - viewBox[1]));
                var widerThanCanvas = left > 0 && right > 0;
                var tallerThanCanvas = top > 0 && bottom > 0;
                var fixes = new List<string>();
                // Move by exactly the overflow: it lands the edge flush (x + (-x) is exact
                // in IEEE 754), while a rounded-up move pushes the opposite edge past a
                // tight canvas and a rounded-down one leaves the overflow in place. When
                // the component is larger than the canvas, the move must shrink it too.
                if (left > 0)
                {
                    var shrink = Math.Max(0, c.Width - viewBox[0]);
                    fixes.Add(shrink > 0
                        ? $"move component \"{c.Id}\" right by {Js.Num(left)}px and shrink its width by at least {Js.Num(shrink)}px"
                        : $"move component \"{c.Id}\" right by {Js.Num(left)}px");
                }
                if (top > 0)
                {
                    var shrink = Math.Max(0, c.Height - viewBox[1]);
                    fixes.Add(shrink > 0
                        ? $"move component \"{c.Id}\" down by {Js.Num(top)}px and shrink its height by at least {Js.Num(shrink)}px"
                        : $"move component \"{c.Id}\" down by {Js.Num(top)}px");
                }
                if ((right > 0 && !widerThanCanvas) || (bottom > 0 && !tallerThanCanvas))
                {
                    var coveredWidth = right > 0 && !widerThanCanvas ? Math.Ceiling(c.X + c.Width) : viewBox[0];
                    var coveredHeight = bottom > 0 && !tallerThanCanvas ? Math.Ceiling(c.Y + c.Height) : viewBox[1];
                    fixes.Add($"set meta.viewBox to at least [{Js.Num(Math.Max(viewBox[0], coveredWidth))}, {Js.Num(Math.Max(viewBox[1], coveredHeight))}]");
                }
                diagnostics.Add(new("layout/component-out-of-bounds", Severity.Error, message,
                    Subject(c.Id),
                    new JsonObject
                    {
                        ["bounds"] = ComponentDiagnosticBox(c),
                        ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]),
                        ["overflow"] = new JsonObject { ["left"] = left, ["top"] = top, ["right"] = right, ["bottom"] = bottom },
                    },
                    fixes, null));
                problems.Add(message);
            }
            var inferredSize = auto && !c.Source["size"].Truthy();
            // Standard fixed diagrams retain their authored width budgets. Showcase
            // and automatic placement also check the actual inset of each row.
            var card = showcase || auto ? ComponentTextRows(c) : null;
            var labelAvailableW = card?.Rows.Title.Limit ?? c.Width;
            var authoredLabelW = Utils.TextUnits(label) * 6.6;
            var titleLines = card?.Rows.Title.Parts ?? [label ?? ""];
            var estLabelW = card is not null ? titleLines.Max(line => TextFit.CardTextWidth(line, 8)) : authoredLabelW;
            if ((card is not null && estLabelW > labelAvailableW) || (!inferredSize && authoredLabelW > c.Width + 8))
            {
                var minimumExplicitWidth = Math.Ceiling(Math.Max(authoredLabelW - 8, card is not null ? estLabelW + Math.Max(44, c.Width - labelAvailableW) : 0));
                var message = inferredSize
                    ? $"Label \"{S(label)}\" needs ~{Js.Num(Math.Ceiling(estLabelW))}px at the 8px legible minimum, but component \"{c.Id}\" provides {Js.Num(labelAvailableW)}px — shorten the label or provide a wider size."
                    : $"Label \"{S(label)}\" (~{Js.Num(minimumExplicitWidth)}px required) is wider than component \"{c.Id}\" ({Js.Num(c.Width)}px) — shorten the label or widen size.";
                var evidence = new JsonObject();
                CopyKey(evidence, "text", c.Source, "label");
                if (inferredSize)
                {
                    evidence["minimumFontPx"] = 8;
                    evidence["requiredWidthPx"] = Math.Ceiling(estLabelW);
                }
                else
                {
                    evidence["estimatedWidthPx"] = Js.Round(estLabelW);
                }
                evidence["availableWidthPx"] = labelAvailableW;
                diagnostics.Add(new("architecture/component-label-overflow", Severity.Error, message, Subject(c.Id), evidence,
                [
                    $"shorten component \"{c.Id}\" label \"{S(label)}\" while preserving its meaning",
                    inferredSize
                        ? $"or set component \"{c.Id}\" size to [{Js.Num(minimumExplicitWidth)}, {Js.Num(c.Height)}]"
                        : $"or widen component \"{c.Id}\" to at least {Js.Num(minimumExplicitWidth)}px",
                ], null));
                problems.Add(message);
            }
            var brandRailProblem = titleLines.Select(line => BrandMarks.BrandTopRailProblem(c.Brand, c.Id, line, c.Width, 8, "Component")).FirstOrDefault(problem => problem is not null);
            if (brandRailProblem is not null) problems.Add(brandRailProblem);
            if (showcase && !card!.Fits)
            {
                var minimumHeight = Math.Max(Math.Ceiling(c.Height + 1), 60);
                var message = $"Component \"{c.Id}\" cannot fit its text legibly in its {Js.Num(c.Width)} × {Js.Num(c.Height)}px card — increase its height to {Js.Num(minimumHeight)}px and leave room around its routes.";
                problems.Add(message);
                diagnostics.Add(new("architecture/component-text-height", Severity.Error, message, Subject(c.Id),
                    new JsonObject { ["bounds"] = ComponentDiagnosticBox(c), ["recommendedHeightPx"] = minimumHeight },
                    [$"set component \"{c.Id}\" size to [{Js.Num(c.Width)}, {Js.Num(minimumHeight)}]"], null));
            }
            foreach (var (field, fieldKey, row, minimum) in new[]
            {
                ("Sublabel", "sublabel", card?.Rows.Sublabel, ComponentTextFit.SublabelMinimum),
                ("Tag", "tag", card?.Rows.Tag, ComponentTextFit.TagMinimum),
            })
            {
                var value = c.Source[fieldKey];
                if (!value.Truthy()) continue;
                var text = value.Str0() ?? Js.PrimitiveString(value);
                var availableTextW = row?.Limit ?? TextFit.AvailableNodeTextWidth(c.Width);
                var minimumW = row is not null
                    ? (row.Parts ?? [text]).Max(line => TextFit.CardTextWidth(line, minimum))
                    : TextFit.MinimumNodeTextWidth(text, minimum);
                if (minimumW > availableTextW)
                {
                    var message = $"{field} \"{text}\" needs ~{Js.Num(Math.Ceiling(minimumW))}px at the {Js.Num(minimum)}px legible minimum, but component \"{c.Id}\" provides {Js.Num(availableTextW)}px — shorten the {fieldKey} or widen size.";
                    diagnostics.Add(new($"architecture/component-{fieldKey}-overflow", Severity.Error, message,
                        Subject(c.Id),
                        new JsonObject { ["text"] = value!.DeepClone(), ["minimumFontPx"] = minimum, ["requiredWidthPx"] = Math.Ceiling(minimumW), ["availableWidthPx"] = availableTextW },
                        [
                            $"shorten component \"{c.Id}\" {fieldKey} \"{text}\" while preserving its meaning",
                            $"or widen component \"{c.Id}\" so the {fieldKey} keeps at least {Js.Num(Math.Ceiling(minimumW))}px of text width at the {Js.Num(minimum)}px legible minimum",
                        ], null));
                    problems.Add(message);
                }
            }
        }

        // Component overlap — the highest-traffic hand-placement failure mode.
        var list = components.Values.ToList();
        var diagnosticBoxes = list.Select(ComponentDiagnosticBox).ToList();
        var formattedBoxes = list.Select(c => Geometry.FormatRect(c)).ToList();
        var finiteComponentGeometry = list.All(box => Geometry.IsFinitePoint(box.X, box.Y, box.Width, box.Height));
        var routableConnections = connections.Where(CanRoute).ToList();
        double? requestedMinimumTextPx = meta["viewBox"].Truthy() ? null : ReaderMinimumTextPx;
        var reflowAutoPositions = auto && list.Any(box => !box.Source["pos"].Truthy());
        var legendMustFit = meta.ContainsKey("legend")
            || (offer && finiteComponentGeometry && architectureLegendEntries.Count > 0 && LegendFits(originalScene, PathOf));
        var needsScene = routableConnections.Count > 0 || arch["boundaries"].AsArrayOrEmpty().Any()
            || legendMustFit || showcase || reflowAutoPositions;
        var probeScene = list.Count <= SceneComponentsLimit && connections.Count <= SceneConnectionsLimit;
        var probeBoxSeparation = offer && finiteComponentGeometry
            && list.Count <= BoxSeparationComponentsLimit
            && (probeScene || (!auto && grid is null && !needsScene));
        // JSON.stringify(from < to ? [from, to] : [to, from]): UTF-16 order, a missing id as its own key.
        static string PairKey(string? from, string? to)
        {
            var (low, high) = string.CompareOrdinal(from, to) < 0 ? (from, to) : (to, from);
            return $"{(low is null ? "\0" : "s" + low)}\u0001{(high is null ? "\0" : "s" + high)}";
        }
        var connectedPairKeys = new HashSet<string>(StringComparer.Ordinal);
        var viaEndpointIds = new JsSet<string>();
        foreach (var conn in connections)
        {
            connectedPairKeys.Add(PairKey(conn.Str("from"), conn.Str("to")));
            if (conn["via"] is JsonArray { Count: > 0 })
            {
                if (conn.Str("from") is { } from) viaEndpointIds.Add(from);
                if (conn.Str("to") is { } to) viaEndpointIds.Add(to);
            }
        }
        // Inferred and grid-owned positions lack an authored pos. Fixed waypoints
        // also pin their endpoints because moving either can invalidate the route.
        bool Movable(Box box) => box.Source["pos"].Truthy() && !viaEndpointIds.Has(box.Id);
        static bool Touches(JsonObject conn, Box box) => conn.Str("from") == box.Id || conn.Str("to") == box.Id;
        static string ProblemKey(Diagnostic problem) => $"{problem.Code}\0{Js.Stringify(problem.Subject)}\0{problem.Message}";
        (int Count, HashSet<string> Keys)? baselineProblems = null;
        HashSet<string>? baselineArrowheadMasks = null;
        bool ImprovesValidation(IReadOnlyList<Diagnostic> candidateProblems)
        {
            // Compare with overlap repairs disabled so suggestions cannot change the messages.
            if (baselineProblems is null)
            {
                var originalProblems = SceneValidationDiagnostics(originalScene, candidate);
                baselineProblems = (originalProblems.Count, new HashSet<string>(originalProblems.Select(ProblemKey), StringComparer.Ordinal));
            }
            return candidateProblems.Count < baselineProblems.Value.Count
                && candidateProblems.All(problem => baselineProblems.Value.Keys.Contains(ProblemKey(problem)));
        }
        var remainingBoxSeparationPairs = BoxSeparationPairsLimit;
        var remainingOverlapRouteProbes = OverlapRouteProbesLimit;
        var proposedMove = repairOverlaps is not null ? new Dictionary<Diagnostic, List<OverlapPlacement>>(ReferenceEqualityComparer.Instance) : null;
        var totalOverlaps = 0;
        for (var i = 0; i < list.Count; i += 1)
        {
            for (var j = i + 1; j < list.Count; j += 1)
            {
                if (!Geometry.RectsOverlap(list[i], list[j], 8)) continue;
                totalOverlaps += 1;
                if (totalOverlaps > MaxReportedOverlapPairs) continue;
                var (a, b) = (list[i], list[j]);
                var probePair = probeBoxSeparation && remainingBoxSeparationPairs > 0
                    && (!needsScene || remainingOverlapRouteProbes > 0);
                var connected = probePair && connectedPairKeys.Contains(PairKey(a.Id, b.Id));
                var gap = connected ? MinimumConnectionDistance : 8;
                List<SeparationOption> OtherSide(Box stationary, Box moving) =>
                [
                    new(new(Math.Floor(stationary.X - moving.Width - gap), Js.Round(moving.Y)), $"left of \"{stationary.Id}\""),
                    new(new(Js.Round(moving.X), Math.Floor(stationary.Y - moving.Height - gap)), "above"),
                ];
                bool Fits(Box moving, SeparationOption choice)
                {
                    var (x, y) = choice.Pos;
                    var moved = new Rect(x, y, moving.Width, moving.Height);
                    return Geometry.IsFinitePoint(x, y) && x >= 0 && y >= 0
                        && (!meta["viewBox"].Truthy() || (x + moving.Width <= viewBox[0] && y + moving.Height <= viewBox[1]))
                        && list.All(other => ReferenceEquals(other, moving) || !Geometry.RectsOverlap(moved, other, 8));
                }
                List<OverlapPlacement> Moves(Box box, List<SeparationOption> choices) => Movable(box)
                    ? [.. choices.Where(choice => Fits(box, choice)).Select(choice => new OverlapPlacement(choice.Pos, choice.Relation, box))]
                    : [];
                var probeMoves = probePair && (Movable(b) || (probeScene && Movable(a)));
                if (probeMoves) remainingBoxSeparationPairs -= 1;
                var placements = probeMoves ? Moves(b, Geometry.ComponentSeparationOptions(a, b, gap)) : [];
                if (probeMoves && probeScene)
                {
                    bool PlacementFits(OverlapPlacement placement)
                    {
                        if (!needsScene) return true;
                        if (remainingOverlapRouteProbes == 0) return false;
                        remainingOverlapRouteProbes -= 1;
                        var ((x, y), box) = (placement.Pos, placement.Box);
                        // `{ ...box, pos: [x, y], x, y, cx, cy }`: the authored node stays the source; a movable box has a pos.
                        var moved = new Box { Id = box.Id, X = x, Y = y, Width = box.Width, Height = box.Height, Source = box.Source, Brand = box.Brand, ChannelRows = box.ChannelRows };
                        var boxes = components.Clone();
                        boxes.Set(box.Id, moved);
                        if (reflowAutoPositions)
                        {
                            var input = placementInput!.DeepClone().AsObject();
                            foreach (var node in input["components"].AsArrayOrEmpty())
                                if (node is JsonObject component && component.Str("id") == box.Id) component["pos"] = new JsonArray(x, y);
                            var positions = AutomaticPlacement.AutomaticComponentPositions(input);
                            foreach (var component in boxes.Values.ToList())
                            {
                                if (component.Id != box.Id && !component.Source["pos"].Truthy())
                                    boxes.Set(component.Id, MeasureComponent(component.Source, component.Width, component.Height, positions));
                            }
                        }
                        if (boxes.Values.Any(entry => !Geometry.IsFinitePoint(entry.X, entry.Y, entry.Width, entry.Height))) return false;
                        var measuredBoundaries = BoundsFor(boxes);
                        var proposal = MakeRouter(boxes, measuredBoundaries);
                        var initial = ResolveConnectionComposition(boxes, proposal.PathFor, measuredBoundaries);
                        var proposed = showcase
                            ? SimplifyFinishedComposition(FinishAutomaticLabels(initial), proposal)
                            : initial;
                        if (showcase && !MeetsDesktopTextFloor(proposed, requestedMinimumTextPx)) return false;
                        var candidateCanvas = new Rect(0, 0, proposed.ViewBox[0], proposed.ViewBox[1]);
                        var candidateBoundaries = proposed.Titles.Boundaries;
                        if (candidateBoundaries.Any(boundary => !RectContains(candidateCanvas, boundary))
                            || (showcase && FrameEnclosures(boxes, candidateBoundaries).Count > 0)) return false;
                        var candidateComponents = boxes.Values.ToList();
                        var routesClear = routableConnections.All(conn =>
                        {
                            var routed = proposal.PathFor(conn);
                            var points = routed.Points;
                            if (points.Count < 2 || !SvgPathAnalysis.SvgPathIsOrthogonal(routed.D,
                                authoredStraight: Geometry.AuthoredStraightRouteAttrs(conn, points).Length > 0)) return false;
                            var segments = Geometry.PolylineSegments(points);
                            if (candidateComponents.Any(comp => !Touches(conn, comp)
                                && segments.Any(segment => Geometry.SegmentIntersectsRect(segment, comp, 2)))) return false;
                            if (!Touches(conn, a) && !Touches(conn, b)) return true;
                            var (start, end) = (points[0], points[^1]);
                            return Js.Hypot(start.X - end.X, start.Y - end.Y) >= MinimumConnectionDistance;
                        });
                        if (!routesClear) return false;
                        var endpointIds = new JsSet<string>();
                        foreach (var id in boxes.Keys) endpointIds.Add(id);
                        List<Pt>? ProposalPoints(JsonObject conn) => proposal.PathFor(conn).Points;
                        var invalidRoutes = ctx.Diagnostics.WithIsolatedRecording(() =>
                            Geometry.CleanEndpointSideProblems(ctx.Diagnostics, routableConnections, endpointIds, ProposalPoints, "architecture", "connections",
                                conn => proposal.ConnectionEndpointSide(conn, "source"), conn => proposal.ConnectionEndpointSide(conn, "target")).Count > 0
                            || Geometry.CleanRouteRhythmProblems(ctx.Diagnostics, routableConnections, endpointIds, ProposalPoints, "architecture", "connections",
                                quality).Count > 0);
                        if (invalidRoutes) return false;
                        var labelsClear = proposed.Labels.All(labelBox =>
                        {
                            var conn = labelBox.Relation;
                            return RectContains(candidateCanvas, labelBox)
                                && candidateComponents.All(comp => !Geometry.RectsOverlap(labelBox, comp, -2))
                                && proposed.Titles.Boundaries.All(boundary => !Geometry.RectsOverlap(labelBox, boundary.Title!))
                                && (!showcase || proposed.Routes.All(route =>
                                    ReferenceEquals(route.Relation, conn) || RoutingGeometry.RouteLabelDistance(route.Points, labelBox, 4) >= 4));
                        });
                        if (!labelsClear || proposed.Labels.Where((label, index) =>
                            proposed.Labels.Skip(index + 1).Any(other => Geometry.RectsOverlap(label, other, -2))).Any()) return false;
                        if (proposed.Labels.Count > 0)
                        {
                            baselineArrowheadMasks ??= new HashSet<string>(Arrowhead.LabelArrowheadMaskPairs(connectionLabels,
                                MaskArrowheads(RouteArrowheads(routes, true))), StringComparer.Ordinal);
                            foreach (var pair in Arrowhead.LabelArrowheadMaskPairs(proposed.Labels, MaskArrowheads(RouteArrowheads(proposed.Routes, true))))
                            {
                                if (!baselineArrowheadMasks.Contains(pair)) return false;
                            }
                        }
                        if (connectionLabels.Any(label => label.Relation.ContainsKey("labelAt"))
                            && !PinnedLabelsPreserved(originalScene, proposed, preserveOwnership: true)) return false;
                        if (Geometry.RectsOverlap(proposed.Boxes.Get(a.Id)!, proposed.Boxes.Get(b.Id)!, 8)) return false;
                        if (!ImprovesValidation(SceneValidationDiagnostics(proposed, RouteSource.Of(proposal)))) return false;
                        return !legendMustFit || LegendFits(proposed, conn => CanRoute(conn) ? proposal.PathFor(conn) : new RoutedPath("undefined", []));
                    }
                    placements = [.. placements.Where(PlacementFits)];
                    if (placements.Count == 0) placements = [.. Moves(b, OtherSide(a, b)).Where(PlacementFits)];
                    if (placements.Count == 0) placements = [.. Moves(a, Geometry.ComponentSeparationOptions(b, a, gap)).Where(PlacementFits)];
                    if (placements.Count == 0) placements = [.. Moves(a, OtherSide(b, a)).Where(PlacementFits)];
                }
                var supportedFixes = placements.Select(placement =>
                    $"move component \"{placement.Box.Id}\" pos to [{Js.Num(placement.Pos.X)}, {Js.Num(placement.Pos.Y)}] ({placement.Relation})").ToList();
                var detail = supportedFixes.Count > 0
                    ? $"\n  Suggested fix: {string.Join(" or ", supportedFixes.Select(fix => fix.StartsWith("move component ", StringComparison.Ordinal) ? "move " + fix["move component ".Length..] : fix))}. Revalidate routes and boundaries."
                    : " Review the component positions and any pinned routes before moving either component.";
                var message = $"Components \"{a.Id}\" and \"{b.Id}\" are less than 8px apart. \"{a.Id}\" {formattedBoxes[i]}; \"{b.Id}\" {formattedBoxes[j]}.{detail}";
                var diagnostic = new Diagnostic("layout/component-overlap", Severity.Error, message,
                    Subject(a.Id),
                    new JsonObject
                    {
                        ["otherId"] = b.Id,
                        ["minimumGapPx"] = 8,
                        ["boxes"] = new JsonArray(diagnosticBoxes[i].DeepClone(), diagnosticBoxes[j].DeepClone()),
                    },
                    supportedFixes, null);
                diagnostics.Add(diagnostic);
                if (proposedMove is not null && placements.Count > 0) proposedMove[diagnostic] = placements;
                problems.Add(message);
            }
        }
        if (totalOverlaps > MaxReportedOverlapPairs)
        {
            var omittedOverlapPairs = totalOverlaps - MaxReportedOverlapPairs;
            var message = $"{Js.Num(omittedOverlapPairs)} additional component overlap pairs omitted. Separate the affected components and validate again.";
            diagnostics.Add(new("layout/component-overlap-summary", Severity.Error, message,
                new JsonObject { ["diagramType"] = "architecture" },
                new JsonObject { ["totalOverlaps"] = totalOverlaps, ["omittedOverlapPairs"] = omittedOverlapPairs },
                [], null));
            problems.Add(message);
        }

        // Boundaries: every explicit id must be unique; every wrapped id must exist; the computed box must stay in view.
        var seenBoundaryIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var boundaryIndex = -1;
        foreach (var node in arch["boundaries"].AsArrayOrEmpty())
        {
            boundaryIndex++;
            if (node is JsonObject authored && authored.ContainsKey("id"))
            {
                var boundaryId = Js.PrimitiveString(authored["id"]);
                if (!seenBoundaryIds.TryAdd(boundaryId, boundaryIndex))
                {
                    var (firstPath, duplicatePath) = ($"/boundaries/{Js.Num(seenBoundaryIds[boundaryId])}/id", $"/boundaries/{Js.Num(boundaryIndex)}/id");
                    var message = $"Boundary id \"{boundaryId}\" duplicates {firstPath}.";
                    problems.Add(message);
                    diagnostics.Add(new("architecture/duplicate-boundary-id", Severity.Error, message,
                        new JsonObject { ["diagramType"] = "architecture", ["boundary"] = authored["id"]?.DeepClone(), ["path"] = duplicatePath },
                        new JsonObject { ["id"] = authored["id"]?.DeepClone(), ["firstPath"] = firstPath, ["duplicatePath"] = duplicatePath },
                        [$"Set {duplicatePath} to a unique boundary id."], null));
                }
            }
            var wrapIndex = -1;
            foreach (var id in node?["wraps"].AsArrayOrEmpty() ?? [])
            {
                wrapIndex++;
                if (Has(components, id.Str0())) continue;
                var boundaryLabel = node?["label"];
                var message = $"Boundary \"{(boundaryLabel is null ? "undefined" : Js.PrimitiveString(boundaryLabel))}\" wraps unknown component \"{(id is null ? "null" : Js.PrimitiveString(id))}\".";
                problems.Add(message);
                diagnostics.Add(new("architecture/unknown-boundary-member", Severity.Error, message,
                    new JsonObject
                    {
                        ["diagramType"] = "architecture",
                        ["boundary"] = boundaryLabel?.DeepClone(),
                        ["path"] = $"/boundaries/{Js.Num(boundaryIndex)}/wraps/{Js.Num(wrapIndex)}",
                    },
                    new JsonObject { ["unknownComponentId"] = id?.DeepClone(), ["candidates"] = new JsonArray() },
                    ["Check the source for the intended member of this boundary."], null));
            }
        }
        var viewBoxRect = new Rect(0, 0, viewBox[0], viewBox[1]);
        foreach (var boundary in boundaries)
        {
            if (!enforcesBoundaryTitleComposition) continue;
            var title = boundary.Title!;
            if (title.MinimumWidth > title.AvailableWidth)
            {
                problems.Add(
                    $"Boundary label \"{S(boundary.Label)}\" needs ~{Js.Num(Math.Ceiling(title.MinimumWidth))}px to fit at the "
                    + $"{Js.Num(Js.ToNumber(Js.ToFixed(title.MinimumFontSize, 2)))}px desktop-readable source minimum, but its frame provides {Js.Num(Math.Floor(title.AvailableWidth))}px — "
                    + "shorten the boundary label, increase pad, or widen the wrapped component layout.");
            }
            var titleFitsFrame = title.StraddlesTop
                ? title.X >= boundary.X - 1e-9
                    && title.X + title.Width <= boundary.X + boundary.Width + 1e-9
                    && title.Y >= boundary.Y - title.Height / 2 - 1e-9
                    && title.Y + title.Height <= boundary.Y + boundary.Height + 1e-9
                : RectContains(boundary, title);
            if (!titleFitsFrame)
                problems.Add($"Boundary label \"{S(boundary.Label)}\" extends outside its final frame — shorten the label or increase boundary pad.");
            if (!RectContains(viewBoxRect, title))
                problems.Add($"Boundary label \"{S(boundary.Label)}\" extends outside the viewBox — move wrapped components away from the canvas edge, shorten the label, or increase the viewBox.");
            foreach (var component in components.Values)
            {
                if (!Geometry.RectsOverlap(title, component)) continue;
                problems.Add($"Boundary label \"{S(boundary.Label)}\" overlaps component \"{component.Id}\" — move the component, increase boundary title space, or shorten the label.");
            }
        }
        for (var leftIndex = 0; leftIndex < boundaries.Count; leftIndex += 1)
        {
            var left = boundaries[leftIndex];
            var leftMembers = new JsSet<string>();
            foreach (var id in left.Wraps) leftMembers.Add(id);
            for (var rightIndex = leftIndex + 1; rightIndex < boundaries.Count; rightIndex += 1)
            {
                var right = boundaries[rightIndex];
                if (enforcesBoundaryTitleComposition && Geometry.RectsOverlap(left.Title!, right.Title!))
                    problems.Add($"Boundary labels \"{S(left.Label)}\" and \"{S(right.Label)}\" overlap — shorten a label or increase boundary title space.");
                // Ordinary architecture boundaries are sets, not an implied ownership
                // tree: orthogonal scopes such as runtime and compliance may share some
                // components while each contains others. The opt-in deployment profile
                // does promise hierarchical region/private-scope membership, so only it
                // receives the stricter membership-to-frame containment contract.
                if (!requiresNestedBoundaryMembership) continue;
                var rightMembers = new JsSet<string>();
                foreach (var id in right.Wraps) rightMembers.Add(id);
                var shared = leftMembers.Where(rightMembers.Has).ToList();
                var leftNested = leftMembers.All(rightMembers.Has);
                var rightNested = rightMembers.All(leftMembers.Has);
                if (shared.Count > 0 && !leftNested && !rightNested)
                {
                    var leftOnly = leftMembers.Where(id => !rightMembers.Has(id));
                    var rightOnly = rightMembers.Where(id => !leftMembers.Has(id));
                    problems.Add(
                        $"Boundary \"{S(left.Label)}\" crosses boundary \"{S(right.Label)}\" because their memberships partially overlap "
                        + $"(shared: {string.Join(", ", shared.Select(id => $"\"{id}\""))}; "
                        + $"only in \"{S(left.Label)}\": {string.Join(", ", leftOnly.Select(id => $"\"{id}\""))}; "
                        + $"only in \"{S(right.Label)}\": {string.Join(", ", rightOnly.Select(id => $"\"{id}\""))}) — "
                        + "keep one boundary fully nested by removing outside members, or split the boundary.");
                    continue;
                }

                if (!Geometry.RectsOverlap(left, right)) continue;
                var leftContainsRight = RectContains(left, right);
                var rightContainsLeft = RectContains(right, left);
                if (!leftContainsRight && !rightContainsLeft)
                {
                    problems.Add(
                        $"Boundary \"{S(left.Label)}\" and boundary \"{S(right.Label)}\" final frames partially overlap — "
                        + "adjust wraps, pad, or component positions so the frames are disjoint or one fully contains the other.");
                    continue;
                }

                if (shared.Count == 0)
                {
                    problems.Add(
                        $"Boundary \"{S(left.Label)}\" and boundary \"{S(right.Label)}\" final frames overlap even though their memberships are disjoint — "
                        + "adjust pad or component positions so the frames are disjoint, or make wraps express the intended nesting.");
                    continue;
                }

                var containmentMatchesMembership = (leftNested && rightContainsLeft)
                    || (rightNested && leftContainsRight);
                if (!containmentMatchesMembership)
                {
                    problems.Add(
                        $"Boundary \"{S(left.Label)}\" and boundary \"{S(right.Label)}\" final frame containment contradicts their wraps membership — "
                        + "reduce the inner boundary pad, move its components, or correct wraps so geometry and nesting agree.");
                }
            }
        }
        foreach (var b in boundaries)
        {
            if (b.X < 0 || b.Y < 0 || b.X + b.Width > viewBox[0] || b.Y + b.Height > viewBox[1])
            {
                var overflow = new[]
                {
                    ("left", Math.Max(0, -b.X)),
                    ("top", Math.Max(0, -b.Y)),
                    ("right", Math.Max(0, b.X + b.Width - viewBox[0])),
                    ("bottom", Math.Max(0, b.Y + b.Height - viewBox[1])),
                };
                var sides = string.Join(", ", overflow.Where(entry => entry.Item2 > 0).Select(entry => $"{entry.Item1} by {Js.Num(Math.Ceiling(entry.Item2))}px"));
                var fixes = new List<string>();
                if (overflow[0].Item2 != 0 || overflow[1].Item2 != 0)
                    fixes.Add($"move the wrapped components right by at least {Js.Num(Math.Ceiling(overflow[0].Item2))}px and down by at least {Js.Num(Math.Ceiling(overflow[1].Item2))}px, then revalidate connected routes and the opposite canvas sides; enlarging meta.viewBox cannot fix left/top overflow");
                if (overflow[2].Item2 != 0 || overflow[3].Item2 != 0)
                    fixes.Add($"increase meta.viewBox to at least [{Js.Num(Math.Ceiling(Math.Max(viewBox[0], b.X + b.Width)))}, {Js.Num(Math.Ceiling(Math.Max(viewBox[1], b.Y + b.Height)))}] for right/bottom overflow, or move the wrapped components inward; revalidate desktop readability");
                var message = $"Boundary \"{S(b.Label)}\" extends outside the viewBox ({sides}) — preserve wraps membership and repair the measured canvas side.";
                // `Number.isInteger(b.authoredIndex)`: every resolved boundary carries its authored index.
                diagnostics.Add(new("layout/boundary-out-of-bounds", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "architecture", ["boundary"] = BoundarySubject(b), ["path"] = $"/boundaries/{Js.Num(b.AuthoredIndex)}" },
                    new JsonObject
                    {
                        ["bounds"] = new JsonObject { ["x"] = b.X, ["y"] = b.Y, ["width"] = b.Width, ["height"] = b.Height },
                        ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]),
                        ["overflow"] = new JsonObject { ["left"] = overflow[0].Item2, ["top"] = overflow[1].Item2, ["right"] = overflow[2].Item2, ["bottom"] = overflow[3].Item2 },
                        ["members"] = new JsonArray([.. b.Source["wraps"].AsArrayOrEmpty().Select(id => id.Str0() is { } key ? components.Get(key) : null)
                            .Where(m => m is not null).Select(m => (JsonNode?)LayoutReport.ComponentBox(m!))]),
                    },
                    fixes, null));
                problems.Add(message);
            }
        }

        // A boundary frame is drawn as the padded box around its members, so a
        // component that is not in `wraps` but sits wholly inside that box reads as
        // a member. Report it instead of letting the picture claim false ownership.
        // A box the frame border visibly cuts through does not claim membership,
        // and earlier valid inputs depend on that, so only full enclosure fails.
        // This new composition gate applies to showcase; standard keeps its existing
        // acceptance contract while authors can opt into the stricter check.
        if (showcase)
        {
            foreach (var (b, component) in FrameEnclosures(components, boundaries))
            {
                var message = $"Component \"{component.Id}\" is not wrapped by boundary \"{S(b.Label)}\" but sits inside its frame — "
                    + "move it outside the frame, place the wrapped members in one compact axis-aligned cluster (no empty bay for a non-member), or add it to wraps only when it truly belongs there.";
                problems.Add(message);
                diagnostics.Add(new("layout/boundary-encloses-non-member", Severity.Error, message,
                    new JsonObject
                    {
                        ["diagramType"] = "architecture", ["boundary"] = BoundarySubject(b), ["component"] = component.Id,
                        ["path"] = $"/boundaries/{Js.Num(b.AuthoredIndex)}",
                    },
                    new JsonObject
                    {
                        ["bounds"] = new JsonObject { ["x"] = b.X, ["y"] = b.Y, ["width"] = b.Width, ["height"] = b.Height },
                        ["component"] = LayoutReport.ComponentBox(component),
                    },
                    [
                        $"move \"{component.Id}\" outside the boundary frame",
                        "reposition the wrapped members into one compact axis-aligned cluster (no empty bay) that leaves non-members outside",
                    ], null));
            }
        }

        for (var connIndex = 0; connIndex < connections.Count; connIndex++)
        {
            var conn = connections[connIndex];
            foreach (var (field, endpoint) in new[] { ("from", "source"), ("to", "target") })
            {
                if (Has(components, conn.Str(field))) continue;
                var fieldValue = conn[field] is { } raw ? Js.PrimitiveString(raw) : conn.ContainsKey(field) ? "null" : "undefined";
                var named = conn["label"].Truthy() ? Js.PrimitiveString(conn["label"]) : fieldValue;
                var message = $"Connection \"{named}\" references unknown {endpoint} \"{fieldValue}\".";
                var subject = new JsonObject
                {
                    ["diagramType"] = "architecture",
                    ["connection"] = conn["id"]?.DeepClone(),
                    ["path"] = $"/connections/{Js.Num(connIndex)}/{field}",
                };
                CopyKey(subject, "from", conn);
                CopyKey(subject, "to", conn);
                var evidence = new JsonObject { ["endpoint"] = endpoint };
                CopyKey(evidence, "unknownNodeId", conn, field);
                diagnostics.Add(new("architecture/unknown-endpoint", Severity.Error, message, subject, evidence, [], null));
                problems.Add(message);
            }
            if (!CanRoute(conn)) continue;
            var routed = PathOf(conn);
            var outsidePoints = routed.Points.Where(p => p.X < 0 || p.Y < 0 || p.X > viewBox[0] || p.Y > viewBox[1]).ToList();
            if (showcase && outsidePoints.Count > 0)
            {
                var message = $"Connection \"{(conn["id"].Truthy() ? Js.PrimitiveString(conn["id"]) : $"{S(conn.Str("from"))}->{S(conn.Str("to"))}")}\" extends outside the viewBox — move the measured outside route points inward or enlarge an authored viewBox for right/bottom overflow.";
                diagnostics.Add(new("layout/route-out-of-bounds", Severity.Error, message,
                    ConnectionSubject(conn, connIndex),
                    new JsonObject { ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]), ["outsidePoints"] = PointsJson(outsidePoints), ["points"] = PointsJson(routed.Points) },
                    ["move negative route coordinates inside the canvas; for right/bottom overflow, enlarge meta.viewBox or reroute inward; preserve endpoints, direction and labels, then revalidate"], null));
                problems.Add(message);
            }
            var (start, end) = (routed.Points[0], routed.Points[^1]);
            var distance = Js.Hypot(end.X - start.X, end.Y - start.Y);
            if (distance < MinimumConnectionDistance && conn.Str("from") == conn.Str("to"))
            {
                // "Move the components apart" cannot be executed for a self-loop; the
                // ports sit on one component and the sides decide how far apart.
                var name = conn["id"].Truthy() ? Js.PrimitiveString(conn["id"]) : conn["label"].Truthy() ? Js.PrimitiveString(conn["label"]) : S(conn.Str("from"));
                var message = $"Self-loop \"{name}\" on component \"{S(conn.Str("from"))}\" has its two ports only {Js.Num(Js.Round(distance))}px apart (minimum 24px) — remove fromSide/toSide so the renderer can choose the loop's sides, or set fromSide and toSide to different sides.";
                diagnostics.Add(new("layout/self-loop-ports", Severity.Error, message,
                    ConnectionSubject(conn, connIndex),
                    new JsonObject
                    {
                        ["distancePx"] = Js.Round(distance), ["minimumPx"] = MinimumConnectionDistance,
                        ["fromSide"] = candidate.ConnectionEndpointSide(conn, "source"), ["toSide"] = candidate.ConnectionEndpointSide(conn, "target"),
                        ["points"] = PointsJson(routed.Points),
                    },
                    ["remove fromSide/toSide from the self-loop", "set fromSide and toSide to different sides of the component"], null));
                problems.Add(message);
            }
            else if (distance < MinimumConnectionDistance)
            {
                var name = conn["label"].Truthy() ? Js.PrimitiveString(conn["label"]) : $"{S(conn.Str("from"))}->{S(conn.Str("to"))}";
                problems.Add($"Connection \"{name}\" is too short ({Js.Num(Js.Round(distance))}px; minimum 24px) — place its components farther apart.");
            }
        }

        var sink = ctx.Diagnostics;
        var relations = arch["connections"];
        string FromSideFor(JsonObject conn) => candidate.ConnectionEndpointSide(conn, "source");
        string ToSideFor(JsonObject conn) => candidate.ConnectionEndpointSide(conn, "target");
        problems.AddRange(Geometry.CleanEndpointSideProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            FromSideFor, ToSideFor,
            routeHint: "keep automatic routing so the renderer can use a side-aware bridge, or set truthful fromSide/toSide with perpendicular via segments"));
        problems.AddRange(Geometry.CleanFlowProblems(sink, relations, components.Values, PointsFor, "architecture", "connections", "component",
            routeHint: "adjust fromSide/toSide, set route/via, or move the component"));
        problems.AddRange(Geometry.CleanCrossingProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            profile: quality,
            includeSharedEndpoints: (_, _) => true,
            visiblePathFor: (points, _) => RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(points)),
            visibleCrossingFor: (left, right) => RouteCrossings.VisibleCrossings((CrossingPath)left, (CrossingPath)right, 1).FirstOrDefault(),
            // Automatic architecture routes render with an opaque crossover halo.
            // That makes a proper X visually unambiguous while explicit authored
            // crossings remain a blocking composition error.
            crossingResolved: (left, right, _) => HasAutomaticRouteGeometry(left) && HasAutomaticRouteGeometry(right),
            routeHint: "adjust route/via or fromSide/toSide so the connections use separate corridors"));
        problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            profile: quality,
            includeSharedEndpoints: (left, right) => HasAutomaticRouteGeometry(left) && !left["labelAt"].Truthy()
                && HasAutomaticRouteGeometry(right) && !right["labelAt"].Truthy(),
            routeHint: "adjust route/via or fromSide/toSide so distinct connections do not visually merge"));
        if (showcase)
        {
            var collisions = Geometry.CollectArrowheadCollisions(connections
                .Where(conn => Has(components, conn.Str("from")) && Has(components, conn.Str("to")) && HasAutomaticRouteGeometry(conn) && !conn["labelAt"].Truthy())
                .Select(relation => new RoutedRelation(PointsFor(relation), relation)));
            foreach (var hit in collisions)
            {
                var left = hit.Left.Relation;
                var right = hit.Right.Relation;
                var message = $"[composition/arrowhead-collision] automatic connections \"{(left["id"].Truthy() ? Js.PrimitiveString(left["id"]) : S(left.Str("from")))}\" and \"{(right["id"].Truthy() ? Js.PrimitiveString(right["id"]) : S(right.Str("from")))}\" into \"{S(left.Str("to"))}\" have arrowheads {Js.Num(hit.Distance)}px apart (minimum {Js.Num(hit.Minimum)}px) — enlarge or reposition the destination, or choose separate toSide ports.";
                problems.Add(message);
                var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                CopyKey(subject, "id", left);
                CopyKey(subject, "from", left);
                CopyKey(subject, "to", left);
                var evidence = new JsonObject();
                CopyKey(evidence, "otherId", right, "id");
                evidence["distancePx"] = hit.Distance;
                evidence["minimumPx"] = hit.Minimum;
                evidence["endpoints"] = new JsonArray(new JsonArray(hit.Left.Tip.X, hit.Left.Tip.Y), new JsonArray(hit.Right.Tip.X, hit.Right.Tip.Y));
                diagnostics.Add(new("composition/arrowhead-collision", Severity.Error, message, subject, evidence,
                    ["enlarge or reposition the destination", "choose separate toSide ports"], null));
            }
        }
        problems.AddRange(Geometry.CleanBorderRunProblems(sink, relations, routedEndpointIds, compositionFrames, PointsFor, "architecture", "connections",
            quality,
            routeHint: "adjust route/via or fromSide/toSide so the connection crosses the boundary perpendicularly instead of following its border"));
        problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            quality,
            routeHint: "move route/via points into a wider corridor or move the component so every turn has room to read"));
        problems.AddRange(RouteQuality.CleanRouteDetourProblems(sink, relations, components.Values.Select(c => (Rect)c),
            [.. components.Values.Select(c => (Rect)c), .. boundaries.Select(b => (Rect)b)],
            routedEndpointIds, PointsFor, FromSideFor, ToSideFor, "architecture", "connections",
            quality));
        // Connection labels must not land on top of components.
        var labelRects = connectionLabels;
        var labelAtChangesScene = connections.Count > 1 || auto;
        const double labelGapAxisTolerance = 0.0001;
        var remainingLabelRouteProbes = LabelRouteProbesLimit;
        List<LabelArrowhead>? renderedArrowheads = null;
        foreach (var rect in labelRects)
        {
            var blockedComponents = components.Values.Where(c => Geometry.RectsOverlap(rect, c, -2)).ToList();
            var labelPinned = Geometry.HasAuthoredLabelPlacement(rect.Relation);
            var points = PointsFor(rect.Relation);
            double? shortHorizontalGap = points.Count == 2 && Math.Abs(points[0].Y - points[1].Y) < labelGapAxisTolerance
                ? Math.Abs(points[1].X - points[0].X) : null;
            var requiredGap = Math.Ceiling(rect.Width + 16);
            var relation = rect.Relation;
            if (showcase && !labelPinned && blockedComponents.Count > 0
                && shortHorizontalGap is { } gap && gap < requiredGap)
            {
                var message = $"Label \"{S(rect.Label)}\" has only {Js.Num(Js.Round(gap))}px between \"{S(relation.Str("from"))}\" and \"{S(relation.Str("to"))}\"; it needs at least {Js.Num(requiredGap)}px to stay beside its route — increase that clear gap or place the connected nodes on another readable row, preserving the label.";
                problems.Add(message);
                var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                if (rect.RelationIndex is { } relationIndex) subject["index"] = relationIndex;
                CopyKey(subject, "id", relation);
                CopyKey(subject, "from", relation);
                CopyKey(subject, "to", relation);
                diagnostics.Add(new("composition/label-gap", Severity.Error, message, subject,
                    new JsonObject
                    {
                        ["clearGapPx"] = gap, ["minimumGapPx"] = requiredGap, ["labelWidthPx"] = rect.Width,
                        ["obstacles"] = new JsonArray([.. blockedComponents.Select(c => (JsonNode?)c.Id)]),
                    },
                    [$"increase the clear gap between the connected nodes to at least {Js.Num(requiredGap)}px", "reposition the connected nodes together while preserving the full relationship label"],
                    null));
            }
            else if (blockedComponents.Count > 0)
            {
                var index = rect.RelationIndex;
                var candidates = new List<Pt>();
                var probeLabel = index is >= 0 && offer && finiteComponentGeometry && CanRoute(relation) && points.Count >= 2
                    && points.All(p => Geometry.IsFinitePoint(p.X, p.Y));
                if (probeLabel && labelPinned)
                {
                    candidates.Add(Geometry.LabelPoint(new JsonObject(), points));
                    // A wide label can miss the slots on the longest run even when a
                    // shorter run has enough room beside it.
                    var runs = Geometry.PolylineSegments(points)
                        .Select(segment => (segment.Start, segment.End, Length: Js.Hypot(segment.End.X - segment.Start.X, segment.End.Y - segment.Start.Y))).ToList();
                    Js.Sort(runs, (left, right) => right.Length - left.Length);
                    foreach (var ((x1, y1), (x2, y2), _) in runs.Take(LabelAnchorRunsLimit))
                    {
                        var midX = (x1 + x2) / 2;
                        var midY = (y1 + y2) / 2;
                        if (Math.Abs(y2 - y1) > Math.Abs(x2 - x1))
                        {
                            var offset = Math.Ceiling(rect.Width / 2) + 8;
                            candidates.Add(new(Js.Round(midX + offset), Js.Round(midY + 4)));
                            candidates.Add(new(Js.Round(midX - offset), Js.Round(midY + 4)));
                        }
                        else
                        {
                            candidates.Add(new(Js.Round(midX), Js.Round(midY - 8)));
                            candidates.Add(new(Js.Round(midX), Js.Round(midY + 18)));
                        }
                    }
                }
                var ownPath = probeLabel ? RouteCrossings.PrepareCrossingPath(ConnectorStyle.ConnectorPathSegments(points)) : null;
                var minimumOwnClearance = Math.Max(2, RoutingGeometry.RouteStrokeWidth(relation) / 2);
                bool LabelCandidateFits(LabelRect candidateRect)
                {
                    if (!probeLabel || (labelAtChangesScene && (!probeScene || remainingLabelRouteProbes == 0))) return false;
                    var ownDistance = RouteCrossings.DrawnPathRectClearance(ownPath!, candidateRect, 20);
                    var clearsObstacles = ownDistance >= minimumOwnClearance && ownDistance <= 20
                        && RectContains(viewBoxRect, candidateRect)
                        && components.Values.All(c => !Geometry.RectsOverlap(candidateRect, c, -2))
                        && boundaries.All(boundary => !Geometry.RectsOverlap(candidateRect, boundary.Title!)
                            && Geometry.FrameBorderSegments(new Frame(boundary.X, boundary.Y, boundary.Width, boundary.Height))
                                .All(segment => !Geometry.SegmentIntersectsRect(new Segment(segment.Start, segment.End), candidateRect)))
                        && labelRects.All(other => ReferenceEquals(other, rect) || !Geometry.RectsOverlap(candidateRect, other))
                        && connections.All(other =>
                        {
                            if (ReferenceEquals(other, relation) || !CanRoute(other)) return true;
                            var otherPoints = PointsFor(other);
                            if (otherPoints.Count < 2 || !otherPoints.All(p => Geometry.IsFinitePoint(p.X, p.Y))) return false;
                            var distance = RoutingGeometry.RouteLabelDistance(otherPoints, candidateRect, Math.Max(4, ownDistance));
                            return distance >= 4 && distance > ownDistance;
                        });
                    if (!clearsObstacles) return false;
                    renderedArrowheads ??= RouteArrowheads(routes, true);
                    if (renderedArrowheads.Any(arrowhead => Arrowhead.MaskCoversArrowhead(candidateRect, arrowhead.Marker))) return false;

                    if (!labelAtChangesScene)
                    {
                        return !legendMustFit || LegendFits(originalScene, PathOf, [.. labelRects.Select(label =>
                            ReferenceEquals(label, rect) ? candidateRect : label)]);
                    }

                    remainingLabelRouteProbes -= 1;
                    // A pin can change placement, routing, and the final canvas. Compile
                    // from the edited input so all phases see the same pin as the CLI.
                    var candidateProblems = ctx.Diagnostics.WithIsolatedRecording(() =>
                    {
                        var edited = ctx.Brands.CloneDiagramWithBrandMarks(DiagramType.Architecture, arch);
                        edited["connections"]![index!.Value]!["labelAt"] = new JsonArray(candidateRect.Lx, candidateRect.Ly);
                        var proposal = new ArchitectureCompiler(ctx.ForCandidate(edited), discoverFixes: false);
                        return proposal.LabelRepairDiagnostics(index.Value, legendMustFit);
                    });
                    return candidateProblems is not null && ImprovesValidation(candidateProblems);
                }
                var atRoute = candidates.Select(point => RoutingGeometry.ConnectionLabelBoxAt(relation, point)).FirstOrDefault(LabelCandidateFits);
                var indexText = index is null ? "undefined" : Js.Num(index.Value);
                string LabelAtFix(Pt point) => $"set /connections/{indexText}/labelAt to [{Js.Num(point.X)}, {Js.Num(point.Y)}]";
                foreach (var c in blockedComponents)
                {
                    var obstacleFix = probeLabel
                        ? Geometry.MeasureLabelObstacleFix(rect, rect.Lx!.Value, rect.Ly!.Value, c, "component", viewBox, components.Values,
                            placementFits: (x, y) => LabelCandidateFits(RoutingGeometry.ConnectionLabelBoxAt(relation, new Pt(x, y))),
                            exactOnly: labelAtChangesScene)
                        : null;
                    var placements = obstacleFix?.Placements ?? [];
                    var fixes = new JsSet<string>();
                    foreach (var point in atRoute is not null ? [new Pt(atRoute.Lx!.Value, atRoute.Ly!.Value), .. placements] : placements) fixes.Add(LabelAtFix(point));
                    List<string> supportedFixes = [.. fixes];
                    var guidance = atRoute is not null
                        ? $"To keep the label beside its connection, {supportedFixes[0]}."
                        : "Adjust labelDx/labelDy/labelSegment or set labelAt.";
                    var measuredHint = obstacleFix is not null ? $"\n{obstacleFix.Message}" : "";
                    var message = $"Label \"{S(rect.Label)}\" overlaps component \"{c.Id}\". {guidance}{measuredHint}";
                    var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                    if (index is not null) subject["index"] = index;
                    CopyKey(subject, "id", relation);
                    CopyKey(subject, "from", relation);
                    CopyKey(subject, "to", relation);
                    subject["path"] = relation["labelAt"] is JsonArray ? $"/connections/{indexText}/labelAt" : $"/connections/{indexText}";
                    diagnostics.Add(new("architecture/connection-label-overlap", Severity.Error, message, subject,
                        new JsonObject
                        {
                            ["labelRect"] = new JsonObject { ["x"] = rect.X, ["y"] = rect.Y, ["width"] = rect.Width, ["height"] = rect.Height },
                            ["obstacle"] = ComponentDiagnosticBox(c),
                        },
                        supportedFixes, null));
                    problems.Add(message);
                }
            }
            if (enforcesBoundaryTitleComposition)
            {
                foreach (var boundary in boundaries)
                {
                    if (!Geometry.RectsOverlap(boundary.Title!, rect)) continue;
                    var message = $"Boundary label \"{S(boundary.Label)}\" overlaps connection label \"{S(rect.Label)}\" — move the boundary title rail by adjusting wrapped component positions, or move the connection label with labelAt/labelDx/labelDy/labelSegment.";
                    problems.Add(message);
                    var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                    if (rect.RelationIndex is { } relationIndex) subject["index"] = relationIndex;
                    var evidence = new JsonObject();
                    CopyKey(evidence, "boundaryLabel", boundary.Source, "label");
                    // Upstream pushes this one without a severity; normalizedDiagnostic makes it an error.
                    diagnostics.Add(new("architecture/boundary-connection-label-overlap", Severity.Error, message, subject, evidence, [], null));
                }
            }
        }
        problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, relations, labelRects, routedEndpointIds, PointsFor, "architecture", "connections",
            quality));
        // See collectLabelCanvasOverflow in shared/geometry.mjs. An auto canvas now
        // covers these rects, so this reports authored viewBoxes and the origin side,
        // which growth cannot reach.
        problems.AddRange(Geometry.CleanLabelCanvasContainmentProblems(sink, labelRects, viewBox, "architecture", "connections",
            quality));

        if (problems.Count > 0)
        {
            repairReferences?.Invoke(diagnostics);
            // Shared checks may add messages without adding to the local details.
            if (proposedMove is not null && proposedMove.Count == problems.Count && diagnostics.Count == problems.Count)
            {
                repairOverlaps!(diagnostics, proposedMove);
            }
            throw sink.ThrowDiagnosticProblems("Architecture layout validation failed", problems,
                subject: new JsonObject { ["diagramType"] = "architecture" },
                details: diagnostics);
        }
    }
}
