using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-validation.mjs at v3.3.5: validateScene with every gate's code, message, severity, subject and evidence, in
// upstream's emission order. The repair probes are C14 (PORT-032): `offerOverlapRepairs` / `discoverFixes` (the box
// separation and label-anchor searches, validation:246-420 and 777-860, with their `compileArchitecture(…, { discoverFixes:
// false })` re-compile), `repairReferences` / `repairOverlaps`, and every `supportedFixes` / `Suggested fix:` text. Each probe
// sits inside a branch that has already failed (an overlapping pair, a label on a component), so a successful render never
// reaches one; the messages here are the ones upstream writes with `discoverFixes: false`. The automatic re-placement inside
// probeBoxSeparation (`reflowAutoPositions`, `automaticComponentPositions`, validation:244-329) is one of those probes: C14.
public sealed partial class ArchitectureCompiler
{
    const double MinimumConnectionDistance = 24;
    const int MaxReportedOverlapPairs = 256;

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

    void ValidateScene(ArchScene scene, RouteSource candidate)
    {
        var components = scene.Boxes;
        var connectionLabels = scene.Labels;
        var boundaries = scene.Titles.Boundaries;
        var viewBox = scene.ViewBox;
        RoutedPath PathOf(JsonObject conn) => CanRoute(conn) ? candidate.PathFor(conn) : new RoutedPath("undefined", []);
        List<Pt> PointsFor(JsonObject conn) => PathOf(conn).Points;
        var compositionFrames = boundaries.Select((boundary, index) => new Frame(boundary.X, boundary.Y, boundary.Width, boundary.Height,
            Radius: boundary.Kind == "security-group" ? 8 : 12,
            Kind: Truthy(boundary.Kind) ? boundary.Kind : "boundary",
            Label: boundary.Label,
            Id: boundary.Source["id"].Truthy() ? boundary.Source["id"]!.DeepClone() : JsonValue.Create((double)index))).ToList();
        var problems = new List<string>();
        var diagnostics = new List<Diagnostic>();
        var quality = qualityProfile;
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
                if (!needsFreePos)
                {
                    if (c.Source.ContainsKey("pos") && (pos is not JsonArray || !Geometry.IsFinitePoint(c.X, c.Y))) path += "/pos";
                    else if (c.Source.ContainsKey("size") && !Geometry.IsFinitePoint(c.Width, c.Height)) path += "/size";
                }
                diagnostics.Add(new("architecture/non-finite-component-geometry", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "architecture", ["nodeId"] = c.Id, ["path"] = path },
                    new JsonObject { ["pos"] = pos?.DeepClone(), ["size"] = new JsonArray(c.Width, c.Height) },
                    [], null));
                problems.Add(message);
                continue;
            }
            if (c.Width <= 0 || c.Height <= 0)
            {
                var message = $"Component \"{c.Id}\" has invalid size {Js.Num(c.Width)}x{Js.Num(c.Height)} — width and height must be greater than 0.";
                diagnostics.Add(new("architecture/invalid-component-size", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "architecture", ["nodeId"] = c.Id, ["path"] = $"/components/{Js.Num(compIndex)}/size" },
                    new JsonObject { ["width"] = c.Width, ["height"] = c.Height },
                    [], null));
                problems.Add(message);
                continue;
            }
            if (c.X < 0 || c.Y < 0 || c.X + c.Width > viewBox[0] || c.Y + c.Height > viewBox[1])
            {
                var message = $"Component \"{c.Id}\" falls outside the viewBox {Js.Num(viewBox[0])}x{Js.Num(viewBox[1])} — adjust pos/size or set a larger meta.viewBox.";
                diagnostics.Add(new("layout/component-out-of-bounds", Severity.Error, message,
                    Subject(c.Id),
                    new JsonObject
                    {
                        ["bounds"] = ComponentDiagnosticBox(c),
                        ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]),
                        ["overflow"] = new JsonObject
                        {
                            ["left"] = Math.Max(0, -c.X),
                            ["top"] = Math.Max(0, -c.Y),
                            ["right"] = Math.Max(0, c.X + c.Width - viewBox[0]),
                            ["bottom"] = Math.Max(0, c.Y + c.Height - viewBox[1]),
                        },
                    },
                    [], null));
                problems.Add(message);
            }
            var inferredSize = auto && !c.Source["size"].Truthy();
            var estLabelW = inferredSize ? TextFit.MinimumNodeTextWidth(label, 8) : Utils.TextUnits(label) * 6.6;
            var labelAvailableW = inferredSize ? TextFit.AvailableNodeTextWidth(BrandMarks.BrandLabelFitWidth(c.Brand, c.Width)) : c.Width + 8;
            if (estLabelW > labelAvailableW)
            {
                var message = inferredSize
                    ? $"Label \"{S(label)}\" needs ~{Js.Num(Math.Ceiling(estLabelW))}px at the 8px legible minimum, but component \"{c.Id}\" provides {Js.Num(labelAvailableW)}px — shorten the label or provide a wider size."
                    : $"Label \"{S(label)}\" (~{Js.Num(Js.Round(estLabelW))}px) is wider than component \"{c.Id}\" ({Js.Num(c.Width)}px) — shorten the label or widen size.";
                var evidence = new JsonObject();
                CopyKey(evidence, "text", c.Source, "label");
                if (inferredSize)
                {
                    evidence["minimumFontPx"] = 8;
                    evidence["requiredWidthPx"] = Math.Ceiling(estLabelW);
                    evidence["availableWidthPx"] = labelAvailableW;
                }
                else
                {
                    evidence["estimatedWidthPx"] = Js.Round(estLabelW);
                    evidence["availableWidthPx"] = c.Width;
                }
                diagnostics.Add(new("architecture/component-label-overflow", Severity.Error, message, Subject(c.Id), evidence, [], null));
                problems.Add(message);
            }
            var brandRailProblem = BrandMarks.BrandTopRailProblem(c.Brand, c.Id, label, c.Width, 8, "Component");
            if (brandRailProblem is not null) problems.Add(brandRailProblem);
            if (quality == "showcase" && !ComponentTextRows(c, Drilldowns(c)).Fits)
            {
                var minimumHeight = Math.Max(Math.Ceiling(c.Height + 1), 60);
                var message = $"Component \"{c.Id}\" cannot fit its text legibly in its {Js.Num(c.Width)} × {Js.Num(c.Height)}px card — increase its height to {Js.Num(minimumHeight)}px and leave room around its routes.";
                problems.Add(message);
                diagnostics.Add(new("architecture/component-text-height", Severity.Error, message, Subject(c.Id),
                    new JsonObject { ["bounds"] = ComponentDiagnosticBox(c), ["recommendedHeightPx"] = minimumHeight },
                    [], null));
            }
            // sublabel and tag render as single unwrapped <text> elements; shrink-to-fit
            // handles the ordinary case, this rejects what it cannot rescue.
            var availableTextW = TextFit.AvailableNodeTextWidth(c.Width);
            foreach (var (field, value, minimum) in new[]
            {
                ("Sublabel", c.Source["sublabel"], ComponentTextFit.SublabelMinimum),
                ("Tag", c.Source["tag"], ComponentTextFit.TagMinimum),
            })
            {
                if (!value.Truthy()) continue;
                var text = value.Str0() ?? Js.PrimitiveString(value);
                var minimumW = TextFit.MinimumNodeTextWidth(text, minimum);
                if (minimumW > availableTextW)
                {
                    var fieldKey = field.ToLowerInvariant();
                    var message = $"{field} \"{text}\" needs ~{Js.Num(Math.Ceiling(minimumW))}px at the {Js.Num(minimum)}px legible minimum, but component \"{c.Id}\" provides {Js.Num(availableTextW)}px — shorten the {fieldKey} or widen size.";
                    diagnostics.Add(new($"architecture/component-{fieldKey}-overflow", Severity.Error, message,
                        Subject(c.Id),
                        new JsonObject { ["text"] = value!.DeepClone(), ["minimumFontPx"] = minimum, ["requiredWidthPx"] = Math.Ceiling(minimumW), ["availableWidthPx"] = availableTextW },
                        [], null));
                    problems.Add(message);
                }
            }
        }

        // Component overlap — the highest-traffic hand-placement failure mode.
        var list = components.Values.ToList();
        var diagnosticBoxes = list.Select(ComponentDiagnosticBox).ToList();
        var formattedBoxes = list.Select(c => Geometry.FormatRect(c)).ToList();
        // ponytail: probeBoxSeparation needs offerOverlapRepairs (discoverFixes), C14 (PORT-032): no pair is probed, so
        // every overlap gets the no-fix detail.
        var totalOverlaps = 0;
        for (var i = 0; i < list.Count; i += 1)
        {
            for (var j = i + 1; j < list.Count; j += 1)
            {
                if (!Geometry.RectsOverlap(list[i], list[j], 8)) continue;
                totalOverlaps += 1;
                if (totalOverlaps > MaxReportedOverlapPairs) continue;
                var (a, b) = (list[i], list[j]);
                const string detail = " Review the component positions and any pinned routes before moving either component.";
                var message = $"Components \"{a.Id}\" and \"{b.Id}\" are less than 8px apart. \"{a.Id}\" {formattedBoxes[i]}; \"{b.Id}\" {formattedBoxes[j]}.{detail}";
                diagnostics.Add(new("layout/component-overlap", Severity.Error, message,
                    Subject(a.Id),
                    new JsonObject
                    {
                        ["otherId"] = b.Id,
                        ["minimumGapPx"] = 8,
                        ["boxes"] = new JsonArray(diagnosticBoxes[i].DeepClone(), diagnosticBoxes[j].DeepClone()),
                    },
                    [], null));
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

        // Boundaries: every wrapped id must exist; the computed box must stay in view.
        var boundaryIndex = -1;
        foreach (var node in arch["boundaries"].AsArrayOrEmpty())
        {
            boundaryIndex++;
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
                    [], null));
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
            if (!RectContains(boundary, title))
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
                    [], null));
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
        if (quality == "showcase")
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
                    [], null));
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
            if (meta.Str("quality_profile") == "showcase" && outsidePoints.Count > 0)
            {
                var message = $"Connection \"{(conn["id"].Truthy() ? Js.PrimitiveString(conn["id"]) : $"{S(conn.Str("from"))}->{S(conn.Str("to"))}")}\" extends outside the viewBox — move the measured outside route points inward or enlarge an authored viewBox for right/bottom overflow.";
                diagnostics.Add(new("layout/route-out-of-bounds", Severity.Error, message,
                    ConnectionSubject(conn, connIndex),
                    new JsonObject { ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]), ["outsidePoints"] = PointsJson(outsidePoints), ["points"] = PointsJson(routed.Points) },
                    [], null));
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
                    [], null));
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
        // The shared gates fall back to ARCHIFY_QUALITY_PROFILE (qualityProfileForGate): the effective profile.
        problems.AddRange(Geometry.CleanEndpointSideProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            FromSideFor, ToSideFor,
            routeHint: "keep automatic routing so the renderer can use a side-aware bridge, or set truthful fromSide/toSide with perpendicular via segments"));
        problems.AddRange(Geometry.CleanFlowProblems(sink, relations, components.Values, PointsFor, "architecture", "connections", "component",
            routeHint: "adjust fromSide/toSide, set route/via, or move the component"));
        problems.AddRange(Geometry.CleanCrossingProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            profile: quality,
            includeSharedEndpoints: (_, _) => true,
            visiblePathFor: (points, _) => RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(points, 8)),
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
        if (quality == "showcase")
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
                diagnostics.Add(new("composition/arrowhead-collision", Severity.Error, message, subject, evidence, [], null));
            }
        }
        problems.AddRange(Geometry.CleanBorderRunProblems(sink, relations, routedEndpointIds, compositionFrames, PointsFor, "architecture", "connections",
            quality,
            routeHint: "adjust route/via or fromSide/toSide so the connection crosses the boundary perpendicularly instead of following its border"));
        problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, relations, routedEndpointIds, PointsFor, "architecture", "connections",
            quality,
            routeHint: "move route/via points into a wider corridor or move the component so every turn has room to read"));
        // route-quality.mjs reads `profile` directly (no ARCHIFY_QUALITY_PROFILE fallback): meta only.
        problems.AddRange(RouteQuality.CleanRouteDetourProblems(sink, relations, components.Values.Select(c => (Rect)c),
            [.. components.Values.Select(c => (Rect)c), .. boundaries.Select(b => (Rect)b)],
            routedEndpointIds, PointsFor, FromSideFor, ToSideFor, "architecture", "connections",
            meta.Str("quality_profile")));
        // Connection labels must not land on top of components.
        var labelRects = connectionLabels;
        const double labelGapAxisTolerance = 0.0001;
        foreach (var rect in labelRects)
        {
            var blockedComponents = components.Values.Where(c => Geometry.RectsOverlap(rect, c, -2)).ToList();
            var labelPinned = Geometry.HasAuthoredLabelPlacement(rect.Relation);
            var points = PointsFor(rect.Relation);
            double? shortHorizontalGap = points.Count == 2 && Math.Abs(points[0].Y - points[1].Y) < labelGapAxisTolerance
                ? Math.Abs(points[1].X - points[0].X) : null;
            var requiredGap = Math.Ceiling(rect.Width + 16);
            var relation = rect.Relation;
            if (meta.Str("quality_profile") == "showcase" && !labelPinned && blockedComponents.Count > 0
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
                    [], null));
            }
            else if (blockedComponents.Count > 0)
            {
                // ponytail: the labelAt probes (probeLabel, labelCandidateFits, measureLabelObstacleFix) need
                // offerOverlapRepairs, C14 (PORT-032): no candidate is found, so the guidance is the no-fix text.
                var index = rect.RelationIndex;
                foreach (var c in blockedComponents)
                {
                    var message = $"Label \"{S(rect.Label)}\" overlaps component \"{c.Id}\". Adjust labelDx/labelDy/labelSegment or set labelAt.";
                    var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                    if (index is not null) subject["index"] = index;
                    CopyKey(subject, "id", relation);
                    CopyKey(subject, "from", relation);
                    CopyKey(subject, "to", relation);
                    var indexText = index is null ? "undefined" : Js.Num(index.Value);
                    subject["path"] = relation["labelAt"] is JsonArray ? $"/connections/{indexText}/labelAt" : $"/connections/{indexText}";
                    diagnostics.Add(new("architecture/connection-label-overlap", Severity.Error, message, subject,
                        new JsonObject
                        {
                            ["labelRect"] = new JsonObject { ["x"] = rect.X, ["y"] = rect.Y, ["width"] = rect.Width, ["height"] = rect.Height },
                            ["obstacle"] = ComponentDiagnosticBox(c),
                        },
                        [], null));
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
            throw sink.ThrowDiagnosticProblems("Architecture layout validation failed", problems,
                subject: new JsonObject { ["diagramType"] = "architecture" },
                details: diagnostics);
        }
    }
}
