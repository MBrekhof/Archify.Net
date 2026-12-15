using System.Text.Json.Nodes;

namespace Archify.Net;

// architecture-validation.mjs: the validator's shape (validateScene over a scene and a route source) for PORT-022 Task 4.
// The gates are still the v3.2.0 port's, moved onto the v3.3.5 scene so candidate checks and success renders keep their
// contract; Task 5 ports the v3.3.5 gates with code, message and evidence (decision 2).
public sealed partial class ArchitectureCompiler
{
    static bool Truthy(string? s) => !string.IsNullOrEmpty(s);
    static bool Has(JsMap<string, Box> map, string? id) => id is not null && map.Has(id);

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
        subject["from"] = conn["from"]?.DeepClone();
        subject["to"] = conn["to"]?.DeepClone();
        return subject;
    }

    static JsonArray PointsJson(IEnumerable<Pt> points) => new([.. points.Select(p => (JsonNode?)new JsonArray(p.X, p.Y))]);

    void ValidateScene(ArchScene scene, RouteSource candidate)
    {
        var components = scene.Boxes;
        var connectionLabels = scene.Labels;
        var boundaries = scene.Titles.Boundaries;
        var viewBox = scene.ViewBox;
        var readabilityProblem = scene.Titles.ReadabilityProblem;
        RoutedPath PathOf(JsonObject conn) => CanRoute(conn) ? candidate.PathFor(conn) : new RoutedPath("undefined", []);
        List<Pt> PointsFor(JsonObject conn) => PathOf(conn).Points;
        bool BothEndpoints(JsonObject conn) => Has(components, conn.Str("from")) && Has(components, conn.Str("to"));
        Box? ComponentOf(string? id) => id is null ? null : components.Get(id);
        var compositionFrames = boundaries.Select((boundary, index) => new Frame(boundary.X, boundary.Y, boundary.Width, boundary.Height,
            Radius: boundary.Kind == "security-group" ? 8 : 12,
            Kind: Truthy(boundary.Kind) ? boundary.Kind : "boundary",
            Label: boundary.Label,
            Id: boundary.Source["id"].Truthy() ? boundary.Source["id"]!.DeepClone() : JsonValue.Create((double)index))).ToList();
        var problems = new List<string>();
        var diagnostics = new List<Diagnostic>();
        if (readabilityProblem is not null) problems.Add(readabilityProblem);
        var requiresNestedBoundaryMembership = meta.Str("engineering_profile") == "deployment-ownership";
        if (components.Count != arch["components"].AsArrayOrEmpty().Count()) problems.Add("Component ids must be unique.");
        if (grid is not null)
        {
            Grid.ValidateGridPlacement(arch, grid, problems);
        }
        else
        {
            foreach (var node in arch["components"].AsArrayOrEmpty())
            {
                if (node.Arr("pos") is not { Count: 2 })
                    problems.Add($"Component \"{S(node.Str("id"))}\" must include pos [x, y] when layout.mode is omitted (free placement).");
            }
        }

        foreach (var c in components.Values)
        {
            var label = c.Source.Str("label");
            if (!Geometry.IsFinitePoint(c.X, c.Y, c.Width, c.Height))
            {
                var message = $"Component \"{c.Id}\" has non-finite pos/size — pos and size must be [number, number].";
                diagnostics.Add(new("architecture/non-finite-component-geometry", Severity.Error, message,
                    Subject(c.Id),
                    new JsonObject { ["pos"] = c.Source["pos"]?.DeepClone(), ["size"] = new JsonArray(c.Width, c.Height) },
                    [$"replace component \"{c.Id}\" pos and size with finite [number, number] values"], null));
                problems.Add(message);
                continue;
            }
            if (c.Width <= 0 || c.Height <= 0)
            {
                var message = $"Component \"{c.Id}\" has invalid size {Js.Num(c.Width)}x{Js.Num(c.Height)} — width and height must be greater than 0.";
                diagnostics.Add(new("architecture/invalid-component-size", Severity.Error, message,
                    Subject(c.Id),
                    new JsonObject { ["width"] = c.Width, ["height"] = c.Height },
                    [$"set component \"{c.Id}\" width and height to values greater than 0"], null));
                problems.Add(message);
                continue;
            }
            if (c.X < 0 || c.Y < 0 || c.X + c.Width > viewBox[0] || c.Y + c.Height > viewBox[1])
            {
                var message = $"Component \"{c.Id}\" falls outside the viewBox {Js.Num(viewBox[0])}x{Js.Num(viewBox[1])} — adjust pos/size or set a larger meta.viewBox.";
                var overflow = (
                    Left: Math.Max(0, -c.X),
                    Top: Math.Max(0, -c.Y),
                    Right: Math.Max(0, c.X + c.Width - viewBox[0]),
                    Bottom: Math.Max(0, c.Y + c.Height - viewBox[1]));
                var widerThanCanvas = overflow.Left > 0 && overflow.Right > 0;
                var tallerThanCanvas = overflow.Top > 0 && overflow.Bottom > 0;
                var supportedFixes = new List<string>();
                // Move by exactly the overflow: it lands the edge flush (x + (-x) is exact
                // in IEEE 754), while a rounded-up move pushes the opposite edge past a
                // tight canvas and a rounded-down one leaves the overflow in place. When
                // the component is larger than the canvas, the move must shrink it too.
                if (overflow.Left > 0)
                {
                    var shrink = Math.Max(0, c.Width - viewBox[0]);
                    supportedFixes.Add(shrink > 0
                        ? $"move component \"{c.Id}\" right by {Js.Num(overflow.Left)}px and shrink its width by at least {Js.Num(shrink)}px"
                        : $"move component \"{c.Id}\" right by {Js.Num(overflow.Left)}px");
                }
                if (overflow.Top > 0)
                {
                    var shrink = Math.Max(0, c.Height - viewBox[1]);
                    supportedFixes.Add(shrink > 0
                        ? $"move component \"{c.Id}\" down by {Js.Num(overflow.Top)}px and shrink its height by at least {Js.Num(shrink)}px"
                        : $"move component \"{c.Id}\" down by {Js.Num(overflow.Top)}px");
                }
                if ((overflow.Right > 0 && !widerThanCanvas) || (overflow.Bottom > 0 && !tallerThanCanvas))
                {
                    var coveredWidth = overflow.Right > 0 && !widerThanCanvas ? Math.Ceiling(c.X + c.Width) : viewBox[0];
                    var coveredHeight = overflow.Bottom > 0 && !tallerThanCanvas ? Math.Ceiling(c.Y + c.Height) : viewBox[1];
                    supportedFixes.Add($"set meta.viewBox to at least [{Js.Num(Math.Max(viewBox[0], coveredWidth))}, {Js.Num(Math.Max(viewBox[1], coveredHeight))}]");
                }
                diagnostics.Add(new("layout/component-out-of-bounds", Severity.Error, message,
                    Subject(c.Id),
                    new JsonObject
                    {
                        ["bounds"] = ComponentDiagnosticBox(c),
                        ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]),
                        ["overflow"] = new JsonObject { ["left"] = overflow.Left, ["top"] = overflow.Top, ["right"] = overflow.Right, ["bottom"] = overflow.Bottom },
                    },
                    supportedFixes, null));
                problems.Add(message);
            }
            var estLabelW = Utils.TextUnits(label) * 6.6;
            if (estLabelW > c.Width + 8)
            {
                var message = $"Label \"{S(label)}\" (~{Js.Num(Js.Round(estLabelW))}px) is wider than component \"{c.Id}\" ({Js.Num(c.Width)}px) — shorten the label or widen size.";
                diagnostics.Add(new("architecture/component-label-overflow", Severity.Error, message,
                    Subject(c.Id),
                    new JsonObject { ["text"] = c.Source["label"]?.DeepClone(), ["estimatedWidthPx"] = Js.Round(estLabelW), ["availableWidthPx"] = c.Width },
                    [
                        $"shorten component \"{c.Id}\" label \"{S(label)}\" while preserving its meaning",
                        $"or widen component \"{c.Id}\" to at least {Js.Num(Math.Ceiling(estLabelW - 8))}px",
                    ], null));
                problems.Add(message);
            }
            var brandRailProblem = BrandMarks.BrandTopRailProblem(c.Brand, c.Id, label, c.Width, 8, "Component");
            if (brandRailProblem is not null) problems.Add(brandRailProblem);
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
        for (var i = 0; i < list.Count; i += 1)
        {
            for (var j = i + 1; j < list.Count; j += 1)
            {
                if (Geometry.RectsOverlap(list[i], list[j], 8))
                {
                    var separation = Geometry.ComponentSeparationOptions(list[i], list[j], 8);
                    var message = $"Components \"{list[i].Id}\" and \"{list[j].Id}\" are less than 8px apart — move one or shrink its size.\n{Geometry.SuggestComponentSeparation(list[i], list[j], 8)}";
                    diagnostics.Add(new("layout/component-overlap", Severity.Error, message,
                        Subject(list[i].Id),
                        new JsonObject
                        {
                            ["otherId"] = list[j].Id,
                            ["minimumGapPx"] = 8,
                            ["boxes"] = new JsonArray(ComponentDiagnosticBox(list[i]), ComponentDiagnosticBox(list[j])),
                        },
                        [
                            $"move component \"{list[j].Id}\" pos to [{Js.Num(separation[0].Pos.X)}, {Js.Num(separation[0].Pos.Y)}] ({separation[0].Relation})",
                            $"or move component \"{list[j].Id}\" pos to [{Js.Num(separation[1].Pos.X)}, {Js.Num(separation[1].Pos.Y)}] ({separation[1].Relation})",
                            $"or shrink \"{list[i].Id}\" or \"{list[j].Id}\" while keeping every label and sublabel readable",
                        ], null));
                    problems.Add(message);
                }
            }
        }

        // Boundaries: every wrapped id must exist; the computed box must stay in view.
        foreach (var node in arch["boundaries"].AsArrayOrEmpty())
        {
            foreach (var id in node?["wraps"].AsArrayOrEmpty() ?? [])
            {
                var wrapped = id.Str0();
                if (!Has(components, wrapped)) problems.Add($"Boundary \"{S(node.Str("label"))}\" wraps unknown component \"{(wrapped ?? Js.PrimitiveString(id))}\".");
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
                var (overflowLeft, overflowTop, overflowRight, overflowBottom) = (overflow[0].Item2, overflow[1].Item2, overflow[2].Item2, overflow[3].Item2);
                var sides = string.Join(", ", overflow.Where(entry => entry.Item2 > 0).Select(entry => $"{entry.Item1} by {Js.Num(Math.Ceiling(entry.Item2))}px"));
                var supportedFixes = new List<string>();
                if (overflowLeft != 0 || overflowTop != 0)
                    supportedFixes.Add($"move the wrapped components right by at least {Js.Num(Math.Ceiling(overflowLeft))}px and down by at least {Js.Num(Math.Ceiling(overflowTop))}px, then revalidate connected routes and the opposite canvas sides; enlarging meta.viewBox cannot fix left/top overflow");
                if (overflowRight != 0 || overflowBottom != 0)
                    supportedFixes.Add($"increase meta.viewBox to at least [{Js.Num(Math.Ceiling(Math.Max(viewBox[0], b.X + b.Width)))}, {Js.Num(Math.Ceiling(Math.Max(viewBox[1], b.Y + b.Height)))}] for right/bottom overflow, or move the wrapped components inward; revalidate desktop readability");
                var message = $"Boundary \"{S(b.Label)}\" extends outside the viewBox ({sides}) — preserve wraps membership and repair the measured canvas side.";
                diagnostics.Add(new("layout/boundary-out-of-bounds", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "architecture", ["boundary"] = BoundarySubject(b) },
                    new JsonObject
                    {
                        ["bounds"] = new JsonObject { ["x"] = b.X, ["y"] = b.Y, ["width"] = b.Width, ["height"] = b.Height },
                        ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]),
                        ["overflow"] = new JsonObject { ["left"] = overflowLeft, ["top"] = overflowTop, ["right"] = overflowRight, ["bottom"] = overflowBottom },
                        ["members"] = new JsonArray([.. b.Source["wraps"].AsArrayOrEmpty().Select(id => ComponentOf(id.Str0())).Where(m => m is not null).Select(m => (JsonNode?)LayoutReport.ComponentBox(m!))]),
                    },
                    supportedFixes, null));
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
        if (meta.Str("quality_profile") == "showcase")
        {
            foreach (var b in boundaries)
            {
                var members = new JsSet<string>();
                foreach (var id in b.Wraps) members.Add(id);
                foreach (var component in components.Values)
                {
                    if (members.Has(component.Id) || !RectContains(b, component)) continue;
                    var message = $"Component \"{component.Id}\" is not wrapped by boundary \"{S(b.Label)}\" but sits inside its frame — "
                        + "move it outside the frame, place the wrapped members in one compact axis-aligned cluster (no empty bay for a non-member), or add it to wraps only when it truly belongs there.";
                    problems.Add(message);
                    diagnostics.Add(new("layout/boundary-encloses-non-member", Severity.Error, message,
                        new JsonObject { ["diagramType"] = "architecture", ["boundary"] = BoundarySubject(b), ["component"] = component.Id },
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
        }

        var connectionList = connections;
        var knownComponentIds = components.Keys.ToList();
        Js.SortDefault(knownComponentIds);
        foreach (var conn in connectionList)
        {
            var connIndex = connectionList.IndexOf(conn);
            foreach (var (field, endpoint) in new[] { ("from", "source"), ("to", "target") })
            {
                if (Has(components, conn.Str(field))) continue;
                var fieldValue = conn[field] is { } raw ? Js.PrimitiveString(raw) : "undefined";
                var named = conn["label"].Truthy() ? conn.Str("label")! : fieldValue;
                var message = $"Connection \"{named}\" references unknown {endpoint} \"{fieldValue}\".";
                var otherId = conn.Str(field == "from" ? "to" : "from");
                var neighbors = new JsSet<string>();
                foreach (var edge in connectionList)
                {
                    if (ReferenceEquals(edge, conn)) continue;
                    if (otherId is not null && edge.Str("from") == otherId && edge.Str("to") is { } edgeTo) neighbors.Add(edgeTo);
                    if (otherId is not null && edge.Str("to") == otherId && edge.Str("from") is { } edgeFrom) neighbors.Add(edgeFrom);
                }
                var candidates = knownComponentIds.Where(id => id != otherId).ToList();
                Js.Sort(candidates, (a, b) =>
                {
                    var byNeighbour = (neighbors.Has(b) ? 1 : 0) - (neighbors.Has(a) ? 1 : 0);
                    return byNeighbour != 0 ? byNeighbour : Js.LocaleCompare(a, b);
                });
                var subject = new JsonObject
                {
                    ["diagramType"] = "architecture",
                    ["connection"] = conn["id"]?.DeepClone(),
                    ["path"] = $"/connections/{Js.Num(connIndex)}/{field}",
                };
                if (conn["from"] is { } fromNode) subject["from"] = fromNode.DeepClone();
                if (conn["to"] is { } toNode) subject["to"] = toNode.DeepClone();
                diagnostics.Add(new("architecture/unknown-endpoint", Severity.Error, message,
                    subject,
                    new JsonObject
                    {
                        ["endpoint"] = endpoint,
                        ["unknownNodeId"] = conn[field]?.DeepClone(),
                        ["availableNodeIds"] = new JsonArray([.. knownComponentIds.Select(id => (JsonNode?)id)]),
                    },
                    [.. candidates.Take(3).Select(id => $"set /connections/{Js.Num(connIndex)}/{field} to verified node id \"{id}\"")], null));
                problems.Add(message);
                problems.Add($"Connection \"{named}\" endpoint \"{fieldValue}\" does not name a declared component.");
            }
            if (BothEndpoints(conn))
            {
                var routed = PathOf(conn);
                var outsidePoints = routed.Points.Where(p => p.X < 0 || p.Y < 0 || p.X > viewBox[0] || p.Y > viewBox[1]).ToList();
                if (meta.Str("quality_profile") == "showcase" && outsidePoints.Count > 0)
                {
                    var message = $"Connection \"{(conn["id"].Truthy() ? conn.Str("id") : $"{conn.Str("from")}->{conn.Str("to")}")}\" extends outside the viewBox — move the measured outside route points inward or enlarge an authored viewBox for right/bottom overflow.";
                    diagnostics.Add(new("layout/route-out-of-bounds", Severity.Error, message,
                        ConnectionSubject(conn, connections.IndexOf(conn)),
                        new JsonObject { ["viewBox"] = new JsonArray(viewBox[0], viewBox[1]), ["outsidePoints"] = PointsJson(outsidePoints), ["points"] = PointsJson(routed.Points) },
                        ["move negative route coordinates inside the canvas; for right/bottom overflow, enlarge meta.viewBox or reroute inward; preserve endpoints, direction and labels, then revalidate"], null));
                    problems.Add(message);
                }
                var (start, end) = (routed.Points[0], routed.Points[^1]);
                var distance = Js.Hypot(end.X - start.X, end.Y - start.Y);
                if (distance < 24 && conn.Str("from") == conn.Str("to"))
                {
                    // "Move the components apart" cannot be executed for a self-loop; the
                    // ports sit on one component and the sides decide how far apart.
                    var name = conn["id"].Truthy() ? conn.Str("id") : conn["label"].Truthy() ? conn.Str("label") : conn.Str("from");
                    var message = $"Self-loop \"{name}\" on component \"{conn.Str("from")}\" has its two ports only {Js.Num(Js.Round(distance))}px apart (minimum 24px) — remove fromSide/toSide so the renderer can choose the loop's sides, or set fromSide and toSide to different sides.";
                    diagnostics.Add(new("layout/self-loop-ports", Severity.Error, message,
                        ConnectionSubject(conn, connections.IndexOf(conn)),
                        new JsonObject
                        {
                            ["distancePx"] = Js.Round(distance), ["minimumPx"] = 24,
                            ["fromSide"] = candidate.ConnectionEndpointSide(conn, "source"), ["toSide"] = candidate.ConnectionEndpointSide(conn, "target"),
                            ["points"] = PointsJson(routed.Points),
                        },
                        ["remove fromSide/toSide from the self-loop", "set fromSide and toSide to different sides of the component"], null));
                    problems.Add(message);
                }
                else if (distance < 24)
                {
                    var name = conn["label"].Truthy() ? conn.Str("label") : $"{conn.Str("from")}->{conn.Str("to")}";
                    problems.Add($"Connection \"{name}\" is too short ({Js.Num(Js.Round(distance))}px; minimum 24px) — place its components farther apart.");
                }
            }
        }

        var sink = ctx.Diagnostics;
        var relations = arch["connections"];
        var endpointIds = new JsSet<string>();
        foreach (var id in components.Keys) endpointIds.Add(id);
        string FromSideFor(JsonObject conn) => candidate.ConnectionEndpointSide(conn, "source");
        string ToSideFor(JsonObject conn) => candidate.ConnectionEndpointSide(conn, "target");
        problems.AddRange(Geometry.CleanEndpointSideProblems(sink, relations, endpointIds, PointsFor, "architecture", "connections",
            FromSideFor, ToSideFor,
            routeHint: "keep automatic routing so the renderer can use a side-aware bridge, or set truthful fromSide/toSide with perpendicular via segments"));
        problems.AddRange(Geometry.CleanFlowProblems(sink, relations, components.Values, PointsFor, "architecture", "connections", "component",
            routeHint: "adjust fromSide/toSide, set route/via, or move the component"));
        problems.AddRange(Geometry.CleanCrossingProblems(sink, relations, endpointIds, PointsFor, "architecture", "connections",
            profile: qualityProfile,
            // Automatic architecture routes render with an opaque crossover halo.
            // That makes a proper X visually unambiguous while explicit authored
            // crossings remain a blocking composition error.
            crossingResolved: (left, right, _) => HasAutomaticRouteGeometry(left) && HasAutomaticRouteGeometry(right),
            routeHint: "adjust route/via or fromSide/toSide so the connections use separate corridors"));
        problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, relations, endpointIds, PointsFor, "architecture", "connections",
            profile: qualityProfile,
            includeSharedEndpoints: (left, right) => HasAutomaticRouteGeometry(left) && !left["labelAt"].Truthy()
                && HasAutomaticRouteGeometry(right) && !right["labelAt"].Truthy(),
            routeHint: "adjust route/via or fromSide/toSide so distinct connections do not visually merge"));
        if (qualityProfile == "showcase")
        {
            var collisions = Geometry.CollectArrowheadCollisions(connections
                .Where(conn => BothEndpoints(conn) && HasAutomaticRouteGeometry(conn) && !conn["labelAt"].Truthy())
                .Select(relation => new RoutedRelation(PointsFor(relation), relation)));
            foreach (var hit in collisions)
            {
                var left = hit.Left.Relation;
                var right = hit.Right.Relation;
                var message = $"[composition/arrowhead-collision] automatic connections \"{(left["id"].Truthy() ? left.Str("id") : left.Str("from"))}\" and \"{(right["id"].Truthy() ? right.Str("id") : right.Str("from"))}\" into \"{left.Str("to")}\" have arrowheads {Js.Num(hit.Distance)}px apart (minimum {Js.Num(hit.Minimum)}px) — enlarge or reposition the destination, or choose separate toSide ports.";
                problems.Add(message);
                var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                if (left["id"] is { } leftId) subject["id"] = leftId.DeepClone();
                subject["from"] = left["from"]?.DeepClone();
                subject["to"] = left["to"]?.DeepClone();
                var evidence = new JsonObject();
                if (right["id"] is { } rightId) evidence["otherId"] = rightId.DeepClone();
                evidence["distancePx"] = hit.Distance;
                evidence["minimumPx"] = hit.Minimum;
                evidence["endpoints"] = new JsonArray(new JsonArray(hit.Left.Tip.X, hit.Left.Tip.Y), new JsonArray(hit.Right.Tip.X, hit.Right.Tip.Y));
                diagnostics.Add(new("composition/arrowhead-collision", Severity.Error, message, subject, evidence,
                    ["enlarge or reposition the destination", "choose separate toSide ports"], null));
            }
        }
        problems.AddRange(Geometry.CleanBorderRunProblems(sink, relations, endpointIds, compositionFrames, PointsFor, "architecture", "connections",
            qualityProfile,
            routeHint: "adjust route/via or fromSide/toSide so the connection crosses the boundary perpendicularly instead of following its border"));
        problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, relations, endpointIds, PointsFor, "architecture", "connections",
            qualityProfile,
            routeHint: "move route/via points into a wider corridor or move the component so every turn has room to read"));
        // route-quality.mjs:591 reads `profile` directly (no ARCHIFY_QUALITY_PROFILE fallback): meta only.
        problems.AddRange(RouteQuality.CleanRouteDetourProblems(sink, relations, components.Values.Select(c => (Rect)c),
            [.. components.Values.Select(c => (Rect)c), .. boundaries.Select(b => (Rect)b)],
            endpointIds, PointsFor, FromSideFor, ToSideFor, "architecture", "connections",
            meta.Str("quality_profile")));
        // Connection labels must not land on top of components.
        var labelRects = connectionLabels;
        foreach (var rect in labelRects)
        {
            var blockedComponents = components.Values.Where(c => Geometry.RectsOverlap(rect, c, -2)).ToList();
            var labelPinned = new[] { "labelAt", "labelDx", "labelDy", "labelSegment" }.Any(key => rect.Relation.ContainsKey(key));
            var points = PointsFor(rect.Relation);
            double? shortHorizontalGap = points.Count == 2 && Math.Abs(points[0].Y - points[1].Y) < 0.0001
                ? Math.Abs(points[1].X - points[0].X) : null;
            var requiredGap = Math.Ceiling(rect.Width + 16);
            if (meta.Str("quality_profile") == "showcase" && !labelPinned && blockedComponents.Count > 0
                && shortHorizontalGap is { } gap && gap < requiredGap)
            {
                var message = $"Label \"{S(rect.Label)}\" has only {Js.Num(Js.Round(gap))}px between \"{S(rect.Relation.Str("from"))}\" and \"{S(rect.Relation.Str("to"))}\"; it needs at least {Js.Num(requiredGap)}px to stay beside its route — increase that clear gap or place the connected nodes on another readable row, preserving the label.";
                problems.Add(message);
                var subject = new JsonObject { ["diagramType"] = "architecture", ["collection"] = "connections" };
                if (rect.Relation["id"] is { } relationId) subject["id"] = relationId.DeepClone();
                subject["from"] = rect.Relation["from"]?.DeepClone();
                subject["to"] = rect.Relation["to"]?.DeepClone();
                diagnostics.Add(new("composition/label-gap", Severity.Error, message, subject,
                    new JsonObject
                    {
                        ["clearGapPx"] = gap, ["minimumGapPx"] = requiredGap, ["labelWidthPx"] = rect.Width,
                        ["obstacles"] = new JsonArray([.. blockedComponents.Select(c => (JsonNode?)c.Id)]),
                    },
                    [$"increase the clear gap between the connected nodes to at least {Js.Num(requiredGap)}px", "reposition the connected nodes together while preserving the full relationship label"], null));
            }
            else
            {
                foreach (var c in blockedComponents)
                    problems.Add($"Label \"{S(rect.Label)}\" overlaps component \"{c.Id}\" — adjust labelDx/labelDy/labelSegment or set labelAt.\n{Geometry.SuggestLabelObstacleFix(rect, rect.Lx!.Value, rect.Ly!.Value, c, "component", viewBox, components.Values)}");
            }
            if (enforcesBoundaryTitleComposition)
            {
                foreach (var boundary in boundaries)
                {
                    if (!Geometry.RectsOverlap(boundary.Title!, rect)) continue;
                    problems.Add(
                        $"Boundary label \"{S(boundary.Label)}\" overlaps connection label \"{S(rect.Label)}\" — move the boundary title rail by adjusting wrapped component positions, or move the connection label with labelAt/labelDx/labelDy/labelSegment.");
                }
            }
        }
        problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, relations, labelRects, endpointIds, PointsFor, "architecture", "connections",
            qualityProfile));
        // See collectLabelCanvasOverflow in shared/geometry.mjs. An auto canvas now
        // covers these rects, so this reports authored viewBoxes and the origin side,
        // which growth cannot reach.
        problems.AddRange(Geometry.CleanLabelCanvasContainmentProblems(sink, labelRects, viewBox, "architecture", "connections",
            qualityProfile));

        if (problems.Count > 0)
        {
            throw sink.ThrowDiagnosticProblems("Architecture layout validation failed", problems,
                subject: new JsonObject { ["diagramType"] = "architecture" },
                details: diagnostics);
        }
    }

    static JsonObject BoundarySubject(ArchBoundary b)
    {
        var subject = new JsonObject();
        if (b.Source["kind"] is { } kind) subject["kind"] = kind.DeepClone();
        if (b.Source["label"] is { } label) subject["label"] = label.DeepClone();
        if (b.Source["wraps"] is { } wraps) subject["wraps"] = wraps.DeepClone();
        return subject;
    }
}
