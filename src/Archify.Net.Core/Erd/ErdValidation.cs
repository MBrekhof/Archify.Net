using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net;

// erd/erd-validation.mjs at v3.5.0 with its repair layer: the width probes (widthRepair, entityResizeResult), the domain grid
// patch (bandGridRepair, captionGapX), the reference bundles, and enrichDiagnostics' position clamp, canvas growth and width
// bundle, each verified by a complete probe compile (sceneProbe, repairSceneFits).
sealed partial class ErdCompiler
{
    sealed record CrowdedPort(string EntityId, string Side, double Count, double Spacing, double Extent, double WidthFloor);

    // `{ floor, width, result, probed }` of widthRepair; `result` is fits, fits-entity, blocked or unverified.
    sealed record WidthRepairResult(double Floor, double Width, string Result, bool Probed)
    {
        public bool FitsTable => Result is "fits" or "fits-entity";
    }

    // bandGridRepair's `{ fields, changes, verified }`.
    sealed record GridRepair(JsonObject Fields, IReadOnlyList<RepairChange> Changes, bool Verified);

    // relationshipRepairGeometry's `{ paths, halfStrokes, labels }`, keyed by relationship index.
    sealed record PinnedLabel(Rect Rect, double Distance);
    sealed record RepairGeometry(JsMap<int, CrossingPath> Paths, JsMap<int, double> HalfStrokes, JsMap<int, PinnedLabel> Labels);

    List<CrowdedPort> CrowdedMarkerPorts(ErdPlan plan, JsMap<string, Box> tables)
    {
        var counts = new JsMap<string, JsMap<string, double>>();
        void Add(string? id, string side)
        {
            var sides = counts.Get(S(id)) ?? new JsMap<string, double>();
            sides.Set(side, sides.Get(side) + 1);   // `?? 0`
            counts.Set(S(id), sides);
        }
        foreach (var relationship in relationships)
        {
            if (!RelationshipAutoRouted(relationship)) continue;
            var (fromSide, toSide) = plan.InferredSides(relationship);
            Add(relationship.Str("from"), fromSide);
            Add(relationship.Str("to"), toSide);
        }
        var crowded = new List<CrowdedPort>();
        foreach (var (entityId, entity) in tables.Entries)
        {
            if (counts.Get(entityId) is not { } sides) continue;
            foreach (var (side, count) in sides.Entries)
            {
                if (count < 2) continue;
                var extent = IsHorizontalSide(side) ? entity.Height : entity.Width;
                var spacing = Math.Min(ERD_PORT_SPACING, Math.Max(0, extent - PORT_INSET * 2) / (count - 1));
                if (spacing >= MARKER_HEIGHT) continue;
                var widthFloor = Math.Ceiling((count - 1) * MARKER_HEIGHT + PORT_INSET * 2);
                crowded.Add(new CrowdedPort(entityId, side, count, spacing, extent, widthFloor));
            }
        }
        return crowded;
    }

    static (double Left, double Top, double Right, double Bottom) CanvasOverflow(Rect box, double[] canvas) =>
        (Math.Max(0, -box.X), Math.Max(0, -box.Y), Math.Max(0, box.X + box.Width - canvas[0]), Math.Max(0, box.Y + box.Height - canvas[1]));

    static object?[] CanvasOverflowList(Rect box, double[] canvas)
    {
        var (left, top, right, bottom) = CanvasOverflow(box, canvas);
        return [left, top, right, bottom];
    }

    static JsonObject RectJson(Rect rect) => new() { ["x"] = rect.X, ["y"] = rect.Y, ["width"] = rect.Width, ["height"] = rect.Height };

    // rectGeometry (:198-200): `[id, x, y, width, height]`; a rect without an id stringifies its id as null.
    static object?[] RectGeometry(Box table) => [table.Id, table.X, table.Y, table.Width, table.Height];
    static object?[] RectGeometry(string? id, Rect rect) => [id, rect.X, rect.Y, rect.Width, rect.Height];

    // `JSON.stringify(conflict)`: entityResizeResult compares two conflict lists of this port by these keys, so the text only
    // has to be equal exactly where upstream's is (numbers through Js.Num, a non-finite number as null).
    static string Conflict(params object?[] parts)
    {
        var sb = new StringBuilder();
        WriteConflict(sb, parts);
        return sb.ToString();
    }

    static void WriteConflict(StringBuilder sb, object? value)
    {
        switch (value)
        {
            case null: sb.Append("null"); break;
            case string text: sb.Append(JsonSerializer.Serialize(text)); break;
            case double number: sb.Append(double.IsFinite(number) ? Js.Num(number) : "null"); break;
            case int number: sb.Append(number.ToString(CultureInfo.InvariantCulture)); break;
            case Pt point: WriteConflict(sb, new object?[] { point.X, point.Y }); break;
            case Rect rect:
                sb.Append("{\"x\":"); WriteConflict(sb, rect.X);
                sb.Append(",\"y\":"); WriteConflict(sb, rect.Y);
                sb.Append(",\"width\":"); WriteConflict(sb, rect.Width);
                sb.Append(",\"height\":"); WriteConflict(sb, rect.Height);
                sb.Append('}');
                break;
            case JsonNode node: sb.Append(Js.Stringify(node)); break;
            case IEnumerable items:
                sb.Append('[');
                var first = true;
                foreach (var item in items)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    WriteConflict(sb, item);
                }
                sb.Append(']');
                break;
            default: throw new InvalidOperationException($"no conflict key for {value.GetType()}");
        }
    }

    static object?[] ObstacleKey(LegendObstacle obstacle) =>
        obstacle.Segment is { } segment ? [obstacle.Kind, segment.Start, segment.End] : [obstacle.Kind, obstacle.Rect];

    List<string> ReferenceCandidatesFor(string targetId, string targetColumn, JsMap<string, Box> tables)
    {
        var target = tables.Get(targetId);
        var columnMatches = target is not null
            ? target.Source["attributes"].AsArrayOrEmpty().Select(attribute => S(attribute.Str("name")))
                .Where(name => ReferenceCandidates.OneEditAway(targetColumn, name) && !name.Contains('.'))
                .Select(name => $"{targetId}.{name}").ToList()
            : [];
        var tableMatches = !targetColumn.Contains('.')
            ? tables.Values.Where(table => ReferenceCandidates.OneEditAway(targetId, table.Id)
                    && table.Source["attributes"].AsArrayOrEmpty().Any(attribute => attribute.Str("name") == targetColumn))
                .Select(table => $"{table.Id}.{targetColumn}").ToList()
            : [];
        return [.. columnMatches, .. tableMatches];
    }

    // :30-37
    ErdScene RebuildScene(ErdScene original, List<GridEntity> tables)
    {
        var placedBands = grid is not null ? ErdGrid.BandedLayout(tables, grid, LabelColumnGaps()) : null;
        var placed = PlaceEntities(tables, placedBands);
        var groups = original.DomainGroups.Select(group => new DomainGroup(group.Tag, group.Members.Select(member => placed.Get(member.Id)!).ToList())).ToList();
        return LayoutScene(tables, placedBands, placed, groups);
    }

    static double ColOf(Box entity, string axis) => entity.Source.Num(axis) ?? double.NaN;

    // :39-79
    GridRepair? BandGridRepair(ErdScene current, List<Diagnostic> details, ReferenceProbe verify)
    {
        if (grid is null || meta["viewBox"].Truthy() || current.MeasuredEntities.Any(entity => entity.Pos is not null)) return null;
        var fitsGrid = details.All(detail => detail.Evidence.Str("reason") is "off-canvas" or "band-covers-entity");
        if (details.Count == 0 || !fitsGrid) return null;

        var patch = new JsonObject();
        foreach (var detail in details)
        {
            var evidence = detail.Evidence;
            if (evidence.Str("reason") == "off-canvas")
            {
                // Include the band at the left and the caption pill above it.
                patch["origin"] = new JsonArray(Math.Max(grid.OriginX, DOMAIN_PAD_X + 4), Math.Max(grid.OriginY, DOMAIN_PAD_TOP + 7 + 4));
                continue;
            }
            var members = evidence["entities"].AsArrayOrEmpty().Select(id => current.Entities.Get(Js.PrimitiveString(id))!).ToList();
            var bandJson = evidence.Obj("band");
            var band = new Rect(bandJson.Num("x") ?? double.NaN, bandJson.Num("y") ?? double.NaN, bandJson.Num("width") ?? double.NaN, bandJson.Num("height") ?? double.NaN);
            foreach (var table in current.Entities.Values)
            {
                if (members.Any(member => ReferenceEquals(member, table)) || !Geometry.RectsOverlap(band, table)) continue;
                bool Outside(string axis) => ColOf(table, axis) < Js.MinOf(members.Select(member => ColOf(member, axis)))
                    || ColOf(table, axis) > Js.MaxOf(members.Select(member => ColOf(member, axis)));
                if (Outside("col")) patch["gapX"] = Math.Max(grid.GapX, DOMAIN_PAD_X * 2 + 2);
                if (Outside("row")) patch["gapY"] = Math.Max(grid.GapY, DOMAIN_PAD_TOP + DOMAIN_PAD_BOTTOM + 7 + 2);
            }
        }
        if (patch.Count == 0) return null;
        GridRepair? VerifyPatch(JsonObject candidatePatch)
        {
            var authoredLayout = er["layout"].Truthy() ? er["layout"] as JsonObject : null;
            JsonObject fields;
            if (authoredLayout is not null) fields = candidatePatch;
            else
            {
                fields = new JsonObject { ["mode"] = "grid" };
                foreach (var (key, value) in candidatePatch) fields[key] = value?.DeepClone();
            }
            List<RepairChange> changes = authoredLayout is not null
                ? [.. candidatePatch.Select(entry => new RepairChange(authoredLayout.ContainsKey(entry.Key) ? "replace" : "add", $"/layout/{entry.Key}", entry.Value?.DeepClone()))]
                : [RepairChange.Add("/layout", fields.DeepClone())];
            var (exact, verified) = verify.Run<IReadOnlyList<RepairChange>>(changes, ApplyChanges);
            return exact ? new GridRepair(fields, changes, verified) : null;
        }
        var verifiedPatch = VerifyPatch(patch);
        if (verifiedPatch is not null) return verifiedPatch;

        var minimumGapX = patch.Num("gapX") ?? grid.GapX;
        var gapX = CaptionGapX(current, minimumGapX);
        if (!(gapX > minimumGapX)) return null;
        var widened = patch.DeepClone().AsObject();
        widened["gapX"] = gapX;
        return VerifyPatch(widened);
    }

    static bool ApplyChanges(JsonObject candidate, IReadOnlyList<RepairChange> changes)
    {
        ReferenceRepair.ApplyRepairChanges(candidate, changes);
        return true;
    }

    // :81-98. Removing the current column gaps isolates the fixed table widths and caption insets; each intervening column
    // contributes one new gap.
    double CaptionGapX(ErdScene current, double gapX)
    {
        if (current.DomainCaptions.Count < 2) return gapX;
        var packed = ErdGrid.BandedLayout(current.MeasuredEntities, grid! with { GapX = 0 });
        var captions = current.DomainCaptions.Select((caption, index) =>
        {
            var col = Js.MinOf(current.DomainGroups[index].Members.Select(member => ColOf(member, "col")));
            return (Rect: caption, Col: col, X: caption.X - current.Bands!.ColumnX.Get(col) + packed.ColumnX.Get(col));
        }).ToList();
        Js.Sort(captions, (a, b) => a.Col - b.Col);
        for (var index = 0; index < captions.Count; index++)
        {
            var left = captions[index];
            foreach (var right in captions.Skip(index + 1))
            {
                if (left.Rect.Y != right.Rect.Y || left.Col == right.Col) continue;
                var clearance = left.X + left.Rect.Width + DOMAIN_CAPTION_GAP - right.X;
                gapX = Math.Max(gapX, Math.Ceiling(clearance / (right.Col - left.Col)));
            }
        }
        return gapX;
    }

    // :111-129
    RepairGeometry RelationshipRepairGeometry(ErdPlan plan)
    {
        var paths = new JsMap<int, CrossingPath>();
        var halfStrokes = new JsMap<int, double>();
        var labels = new JsMap<int, PinnedLabel>();
        static bool HasAuthoredLabel(JsonObject relationship) => relationship["label"].Truthy() && Geometry.HasAuthoredLabelPlacement(relationship);
        if (relationships.Any(HasAuthoredLabel))
        {
            for (var index = 0; index < relationships.Count; index++)
            {
                var relationship = relationships[index];
                if (!RenderableRelationship(relationship) || relationship.Str("from") == relationship.Str("to")
                    || plan.CollapsedRoutes.Has(relationship)) continue;
                var path = RelationshipInk(plan, relationship);
                paths.Set(index, path);
                halfStrokes.Set(index, RouteProposalClearance.PaintedRouteStrokeWidth(relationship, RelationshipStrokeWidth(relationship)) / 2);
                if (!HasAuthoredLabel(relationship)) continue;
                var rect = RelationshipLabelBox(relationship, plan.ErLabelPoint(relationship)!.Value);
                labels.Set(index, new PinnedLabel(rect, RouteCrossings.DrawnPathRectClearance(path, rect)));
            }
        }
        return new RepairGeometry(paths, halfStrokes, labels);
    }

    // :131-160
    static bool PinnedLabelsStayClear(RepairGeometry before, RepairGeometry after, int? movedLabelIndex = null)
    {
        foreach (var index in before.Labels.Keys)
        {
            if (!after.Labels.Has(index)) return false;
        }
        foreach (var (index, label) in after.Labels.Entries)
        {
            var previous = before.Labels.Get(index);
            var limit = AutomaticLabels.FallbackLabelRouteDistance(label.Rect);
            // A deliberate label move may take it farther from its own route.
            if (index == movedLabelIndex) { }
            else if (previous is not null)
            {
                var allowedDistance = previous.Distance <= limit
                    ? Math.Min(limit, Math.Max(previous.Distance + 2, 14))
                    : previous.Distance + 0.0001;
                if (label.Distance > allowedDistance) return false;
            }
            else if (!RouteCrossings.PinnedLabelFitsNewRoute(index, new PinnedLabelScene<int>(label.Rect, label.Distance, after.Paths), after.HalfStrokes.Get(index), limit))
            {
                return false;
            }

            foreach (var (route, path) in after.Paths.Entries)
            {
                var halfStroke = after.HalfStrokes.Get(route);
                if (RouteCrossings.DrawnPathRectClearance(path, label.Rect, halfStroke) >= halfStroke) continue;
                var previousPath = before.Paths.Get(route);
                var previousHalfStroke = before.HalfStrokes.Get(route);
                if (previous is null || previousPath is null
                    || RouteCrossings.DrawnPathRectClearance(previousPath, previous.Rect, previousHalfStroke) >= previousHalfStroke) return false;
            }

            if (previous is not null && RouteCrossings.HasNewPinnedLabelCompetitor(index, new PinnedLabelScene<int>(previous.Rect, previous.Distance, before.Paths),
                new PinnedLabelScene<int>(label.Rect, label.Distance, after.Paths))) return false;
        }
        return true;
    }

    // :162-196
    string EntityResizeResult(int entityIndex, double width, ErdScene original, ErdPlan originalPlan)
    {
        var tables = original.MeasuredEntities.Select((table, index) => index == entityIndex ? table with { Width = width } : table).ToList();
        // A wider grid column can move the other tables with it.
        var candidate = RebuildScene(original, tables);
        if (candidate.Entities.Values.Any(table => !Geometry.IsFinitePoint(table.X, table.Y, table.Width, table.Height))) return "unverified";
        var resizedId = S(tables[entityIndex].Id);
        var resized = candidate.Entities.Get(resizedId)!;
        foreach (var other in candidate.Entities.Values)
        {
            if (other.Id == resizedId) continue;
            if (Geometry.RectsOverlap(resized, other, ENTITY_OVERLAP_PADDING)) return "blocked";
        }
        return ctx.Diagnostics.WithIsolatedRecording(() =>
        {
            var plan = BuildRelationshipPlan(candidate);
            if (plan.CollapsedRoutes.Any(relationship => !originalPlan.CollapsedRoutes.Has(relationship))) return "blocked";
            if (!PinnedLabelsStayClear(RelationshipRepairGeometry(originalPlan), RelationshipRepairGeometry(plan))) return "blocked";
            var geometryConflicts = SceneGeometryConflicts(plan, candidate, showcaseQuality).ToList();
            var valid = ValidateEr(plan, candidate, probe: true, rejectCrossingsOption: showcaseQuality, discoverFixesOption: false,
                resizedEntityId: resizedId, geometryConflicts: geometryConflicts);
            if (geometryConflicts.Count == 0 && valid)
            {
                return ValidateEr(plan, candidate, probe: true, rejectCrossingsOption: showcaseQuality, discoverFixesOption: false) ? "fits" : "fits-entity";
            }
            if (geometryConflicts.Count == 0) return "unverified";

            // An existing conflict elsewhere cannot tell the author to move this table.
            // Compare the failed checks and the geometry of the objects they involve.
            var originalConflicts = SceneGeometryConflicts(originalPlan, original, showcaseQuality).ToList();
            ValidateEr(originalPlan, original, probe: true, rejectCrossingsOption: showcaseQuality, discoverFixesOption: false,
                resizedEntityId: resizedId, geometryConflicts: originalConflicts);
            var originalKeys = new HashSet<string>(originalConflicts, StringComparer.Ordinal);
            return geometryConflicts.Any(conflict => !originalKeys.Contains(conflict)) ? "blocked" : "unverified";
        });
    }

    // :207-264
    IEnumerable<string> SceneGeometryConflicts(ErdPlan plan, ErdScene current, bool showcase)
    {
        var canvasSize = current.ViewBox;
        var (width, height) = (canvasSize[0], canvasSize[1]);
        var canvas = new Rect(0, 0, width, height);
        foreach (var table in current.Entities.Values)
        {
            if (!RectContains(canvas, table)) yield return Conflict("table-outside-canvas", table.Id, CanvasOverflowList(table, canvasSize));
        }
        for (var index = 0; index < current.DomainGroups.Count; index++)
        {
            var (tag, members) = current.DomainGroups[index];
            var band = DomainBandBox(members);
            if (!RectContains(canvas, band)) yield return Conflict("band-outside-canvas", tag, CanvasOverflowList(band, canvasSize));
            var caption = current.DomainCaptions[index];
            if (!RectContains(canvas, caption)) yield return Conflict("caption-outside-canvas", tag, CanvasOverflowList(caption, canvasSize));
            foreach (var table in current.Entities.Values)
            {
                if (Geometry.RectsOverlap(caption, table)) yield return Conflict("caption-overlap", tag, RectGeometry(null, caption), RectGeometry(table));
            }
            foreach (var other in current.DomainCaptions.Skip(index + 1))
            {
                if (Geometry.RectsOverlap(caption, other, DOMAIN_CAPTION_GAP))
                    yield return Conflict("caption-pair-overlap", tag, RectGeometry(null, caption), RectGeometry(null, other));
            }
        }

        var routable = relationships.Where(relationship => RenderableRelationship(relationship)
            && relationship.Str("from") != relationship.Str("to") && !plan.CollapsedRoutes.Has(relationship)).ToList();
        for (var index = 0; index < routable.Count; index++)
        {
            if (!RelationshipPathIsOrthogonal(plan, routable[index])) yield return Conflict("diagonal-route", index, plan.PathFor(routable[index]).Points);
        }
        foreach (var conflict in RelationshipGeometryConflicts(plan, routable, current, showcase)) yield return conflict;

        var legend = RelationshipLegendLayout(plan, current);
        bool Measures(LegendLayout layout) => Legend.MeasureLegend(ctx.Diagnostics, legendEntries, layout with { Unfit = "hide" }) is not null;
        if (!Measures(legend))
        {
            // Isolate the capacity checks so an existing legend problem cannot mask
            // a new route or label intruding into the legend band.
            var noObstacles = legend with { Obstacles = [], MinTitleY = double.NegativeInfinity };
            if (!Measures(noObstacles))
            {
                yield return Conflict("legend-width", legend.Width);
            }
            else
            {
                if (!Measures(legend with { Obstacles = [] })) yield return Conflict("legend-height", legend.Width, legend.BaselineY, legend.MinTitleY);
                foreach (var obstacle in legend.Obstacles ?? [])
                {
                    if (!Measures(noObstacles with { Obstacles = [obstacle] }))
                        yield return Conflict("legend-obstacle", legend.Width, legend.BaselineY, ObstacleKey(obstacle));
                }
            }
        }

        if (showcase)
        {
            var minimumFont = MinimumErSourceTextPx(current.Entities, current.DomainGroups);
            var readable = meta["viewBox"].Truthy()
                ? DesktopReadability.ProjectedNodeTextPx(minimumFont, width) >= DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX
                : DesktopReadability.MeetsDesktopReadabilityFloor(width, height, minimumFont, READER_MINIMUM_TEXT_PX);
            if (!readable) yield return Conflict("desktop-readability", canvasSize, minimumFont);
            if (meta["viewBox"].Truthy() && DesktopReadability.PredictedFixedWidthOverflow(width, height) is not null)
                yield return Conflict("viewport-height", canvasSize);
        }
    }

    bool RelationshipPathIsOrthogonal(ErdPlan plan, JsonObject relationship) =>
        SvgPathAnalysis.SvgPathIsOrthogonal(BundledRelationshipD(plan.PathFor(relationship), plan.TrunkRunsFor(relationship)));

    bool WithinSceneRepairBudget(ErdScene current) => current.MeasuredEntities.Count <= 24 && relationships.Count <= 48;

    public void Validate() => ValidateEr(relationshipPlan, scene);

    // validateEr(plan, scene, { probe, discoverFixes, rejectCrossings, resizedEntityId, geometryConflicts }): a probe answers
    // whether the scene passes (and, given a conflict list, collects every failed check into it); otherwise a failure throws.
    bool ValidateEr(ErdPlan plan, ErdScene current, bool probe = false, bool? rejectCrossingsOption = null, bool? discoverFixesOption = null,
        string? resizedEntityId = null, List<string>? geometryConflicts = null, int? movedLabelIndex = null)
    {
        var offerFixes = discoverFixesOption ?? (discoverFixes && !probe);
        var rejectCrossings = rejectCrossingsOption ?? probe;
        var tables = current.Entities;
        var canvasSize = current.ViewBox;
        List<Pt> PointsFor(JsonObject relationship) => plan.PathFor(relationship).Points;
        var problems = new List<string>();
        void AddGeometryProblems(IEnumerable<string> messages, object? evidence)
        {
            var list = messages.ToList();
            problems.AddRange(list);
            if (geometryConflicts is null) return;
            foreach (var message in list) geometryConflicts.Add(Conflict("validation", message, evidence));
        }
        // Self-relationships and collapsed routes are reported below; the other route checks need a drawable line.
        var routableRelationships = relationships.Select(relationship =>
            (JsonNode?)(!RenderableRelationship(relationship) || relationship.Str("from") == relationship.Str("to") || plan.CollapsedRoutes.Has(relationship) ? null : relationship)).ToList();
        var headerDetails = new List<Diagnostic>();
        var domainDetails = new List<Diagnostic>();
        var attributeDetails = new List<Diagnostic>();
        var overlapDetails = new List<Diagnostic>();
        var referenceDetails = new List<Diagnostic>();
        var canvasDetails = new List<Diagnostic>();
        var duplicates = DiagnosticSink.DuplicateDeclarationDiagnostics("erd", "entities", rawEntities.Select(entity => entity.Str("id")).ToList(),
            id => $"Entity ids must be unique; \"{S(id)}\" is declared twice.");
        var finiteEntityGeometry = tables.Values.All(entity => Geometry.IsFinitePoint(entity.X, entity.Y, entity.Width, entity.Height));
        var canProbe = offerFixes && finiteEntityGeometry && WithinSceneRepairBudget(current);
        var crowdedPorts = CrowdedMarkerPorts(plan, tables);
        // `new Map(measuredEntities.map(({ id }, index) => [id, index]))`: a repeated id keeps its last index.
        var entityIndices = new JsMap<string, int>();
        for (var index = 0; index < current.MeasuredEntities.Count; index++) entityIndices.Set(S(current.MeasuredEntities[index].Id), index);
        string IndexOf(string id) => entityIndices.Has(id) ? N(entityIndices.Get(id)) : "undefined";
        var outsideEntities = new JsSet<string>();
        var fixedCanvas = meta["viewBox"] is JsonArray;
        var canvas = new Rect(0, 0, canvasSize[0], canvasSize[1]);
        if ((fixedCanvas || showcaseQuality) && finiteEntityGeometry)
        {
            foreach (var entity in tables.Values)
            {
                if (RectContains(canvas, entity)) continue;
                if (probe && geometryConflicts is null) return false;
                outsideEntities.Add(entity.Id);
                var message = $"Entity \"{entity.Id}\" is clipped by the {(fixedCanvas ? "fixed " : "")}canvas.";
                var (left, top, right, bottom) = CanvasOverflow(entity, canvasSize);
                AddGeometryProblems([message], new object?[] { entity.Id, left, top, right, bottom });
                if (probe) continue;
                var pos = entityIndices.Has(entity.Id) && rawEntities[entityIndices.Get(entity.Id)]["pos"] is JsonArray ? "/pos" : "";
                canvasDetails.Add(new Diagnostic("erd/entity-outside-canvas", Severity.Error, message,
                    new JsonObject { ["diagramType"] = "erd", ["entityId"] = entity.Id, ["path"] = $"/entities/{IndexOf(entity.Id)}{pos}" },
                    new JsonObject
                    {
                        ["bounds"] = RectJson(entity),
                        ["overflow"] = new JsonObject { ["left"] = left, ["top"] = top, ["right"] = right, ["bottom"] = bottom },
                    },
                    ["Place the full entity inside the canvas and revalidate its relationships and domain."], null));
            }
        }
        // :352-379
        var widthRepairs = new Dictionary<int, WidthRepairResult>();   // lookup only
        var remainingWidthProbes = canProbe ? 4 : 0;
        WidthRepairResult WidthRepair(int index)
        {
            if (widthRepairs.TryGetValue(index, out var known)) return known;
            var table = tables.Get(S(current.MeasuredEntities[index].Id))!;
            var header = EntityHeader(table);
            var inset = RowInsets(table.Source);
            var ports = crowdedPorts.Where(port => port.EntityId == table.Id && !IsHorizontalSide(port.Side)).ToList();
            var attributeFloor = table.Source["attributes"].AsArrayOrEmpty().Aggregate(0d, (max, attribute) => Math.Max(max, Math.Ceiling(RowTextWidth(attribute) + inset)));
            var floor = Js.MaxOf([table.Width, header.RequiredEntityWidth ?? 0, attributeFloor, .. ports.Select(port => port.WidthFloor)]);
            var probed = remainingWidthProbes > 0;
            // The route collision boxes are wider than the glyphs measured at the port.
            var clearanceWidth = Js.MaxOf([floor, .. ports.Select(port => Math.Ceiling((port.Count - 1) * GLYPH_HALF_HEIGHT * 2 + PORT_INSET * 2))]);
            var width = floor;
            var result = "unverified";
            var candidateWidths = new JsSet<double>();
            candidateWidths.Add(floor);
            candidateWidths.Add(clearanceWidth);
            foreach (var candidateWidth in candidateWidths)
            {
                if (remainingWidthProbes == 0) break;
                remainingWidthProbes -= 1;
                width = candidateWidth;
                result = EntityResizeResult(index, width, current, plan);
                if (result == "fits") break;
            }
            var repair = new WidthRepairResult(floor, width, result, probed);
            widthRepairs[index] = repair;
            return repair;
        }
        foreach (var entity in tables.Values)
        {
            if (resizedEntityId is not null && entity.Id != resizedEntityId) continue;
            var header = EntityHeader(entity);
            if (!header.Problem) continue;
            if (probe)
            {
                if (geometryConflicts is null) return false;
                AddGeometryProblems([$"Entity \"{entity.Id}\" title does not fit the header at a readable size"], RectGeometry(entity));
                continue;
            }
            var entityIndex = entityIndices.Get(entity.Id);
            var path = $"/entities/{IndexOf(entity.Id)}/width";
            var repair = WidthRepair(entityIndex);
            var (floor, width, resize) = (repair.Floor, repair.Width, repair.Result);
            var problem = $"Entity \"{entity.Id}\" title does not fit the header at a readable size";
            var verifyNote = repair.Probed ? " The width change could not be verified until other reported errors are resolved." : "";
            var message = repair.FitsTable
                ? $"{problem} — widen the entity to at least {N(width)}px or shorten the title."
                : resize == "blocked"
                    ? $"{problem}. Widening it to at least {N(floor)}px requires adjusting nearby layout or canvas space, or you can shorten a display-only title."
                    : $"{problem}.{verifyNote} Widen the entity to at least {N(floor)}px and revalidate the layout, or shorten a display-only title.";
            var widthFix = repair.FitsTable
                ? $"set {path} to {N(width)}"
                : resize == "blocked"
                    ? "Widen the entity while preserving clearance from nearby tables, routes, relationship labels, and domain bands and keeping the canvas readable."
                    : $"Widen the entity to at least {N(floor)}px and revalidate the layout.";
            problems.Add(message);
            var evidence = new JsonObject
            {
                ["label"] = entity.Source["label"]?.DeepClone(), ["availableWidth"] = header.TitleWidth,
                ["requiredEntityWidth"] = header.RequiredEntityWidth, ["combinedWidthFloor"] = floor,
            };
            AddVerifiedWidths(evidence, repair);
            evidence["headerHeight"] = metrics.HeaderH;
            headerDetails.Add(new Diagnostic("erd/header-text-capacity", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["entityId"] = entity.Id, ["path"] = $"/entities/{IndexOf(entity.Id)}/label" },
                evidence, [widthFix, "For a display-only title, consider shortening it."], null));
        }
        foreach (var domain in unlabelableDomains)
        {
            // A shared cell is already reported by the grid placement check, with the pair that has to move.
            if (domain.Reason == "shared-cell") continue;
            var members = domain.Members.Select(entity => entity.Id).ToList();
            var listed = string.Join(", ", members.Select(id => $"\"{id}\""));
            var offGrid = string.Join(", ", domain.OffGrid.Select(id => $"\"{id}\""));
            var message = domain.Reason == "no-grid"
                ? $"Domain \"{domain.Tag}\" is named but cannot be drawn: {offGrid} have no grid cells, and a band is measured from them. Give every member row/col cells, or drop the tag."
                : $"Domain \"{domain.Tag}\" is named but cannot be drawn: {listed} do not fill a solid rectangle of grid cells (a row, a column, or a filled block — not an L or diagonal), and a band around them would enclose cells the domain does not own. Move them into one block, or split the tag.";
            var subjectId = (domain.Reason == "no-grid" && domain.OffGrid.Count > 0 ? domain.OffGrid[0] : null) ?? members[0];
            problems.Add(message);
            domainDetails.Add(new Diagnostic("erd/domain-not-drawn", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["entityId"] = subjectId, ["domain"] = domain.Tag, ["path"] = $"/entities/{IndexOf(subjectId)}/tag" },
                new JsonObject { ["domain"] = domain.Tag, ["entities"] = Ids(members), ["reason"] = domain.Reason, ["offGrid"] = Ids(domain.OffGrid) },
                domain.Reason == "no-grid"
                    ? ["Give every domain member row/col cells.", "Drop the tag to group nothing."]
                    : ["Give the domain members one solid rectangle of grid cells (a row, a column, or a filled block — not an L).", "Split the tag so each domain can be drawn as a band.", "Drop the tag to group nothing."],
                null));
        }
        // The full domain artwork on fixed canvases and in Showcase; standard automatic canvases keep the caption anchor check.
        for (var index = 0; index < current.DomainGroups.Count; index++)
        {
            var (tag, members) = current.DomainGroups[index];
            var band = DomainBandBox(members);
            var caption = DomainBandCaption(band);
            var captionVisible = caption.X >= 4 && caption.Y >= 4 && caption.Y <= canvasSize[1] - 4 && caption.X <= canvasSize[0] - 4;
            var captionBounds = current.DomainCaptions[index];
            if ((fixedCanvas || showcaseQuality) && finiteEntityGeometry)
            {
                if (RectContains(canvas, band) && RectContains(canvas, captionBounds) && captionVisible) continue;
                // The entity diagnostic owns the resize for a clipped member and its domain.
                if (members.Any(entity => outsideEntities.Has(entity.Id))) continue;
            }
            else if (captionVisible) continue;
            var listed = string.Join(", ", members.Select(entity => $"\"{entity.Id}\""));
            var autoCaptionTooWide = !fixedCanvas && band.X >= 0 && band.Y >= 0 && captionBounds.X >= 0 && captionBounds.Y >= 0 && captionVisible;
            var message = autoCaptionTooWide
                ? $"Domain \"{tag}\" is named but cannot be drawn: its caption ({N(captionBounds.Width)}px) exceeds the widest readable automatic canvas ({N(canvasSize[0])}px) for {listed}. Shorten the domain tag while preserving its meaning, or drop the tag to group nothing."
                : $"Domain \"{tag}\" is named but cannot be drawn: the canvas does not contain the full band and caption for {listed}. Move the domain clear of the canvas edge, or drop the tag.";
            AddGeometryProblems([message], new object?[] { tag, new JsonObject { ["x"] = caption.X, ["y"] = caption.Y }, canvasSize });
            domainDetails.Add(new Diagnostic("erd/domain-not-drawn", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["entityId"] = members[0].Id, ["domain"] = tag, ["path"] = $"/entities/{IndexOf(members[0].Id)}/tag" },
                new JsonObject
                {
                    ["domain"] = tag, ["entities"] = Ids(members.Select(entity => entity.Id)), ["reason"] = "off-canvas",
                    ["caption"] = new JsonObject { ["x"] = caption.X, ["y"] = caption.Y },
                    ["band"] = RectJson(band), ["captionBounds"] = RectJson(captionBounds), ["viewBox"] = ViewBoxJson(canvasSize),
                },
                autoCaptionTooWide
                    ? ["Shorten the domain tag while preserving its meaning.", "Drop the tag to group nothing."]
                    : ["Move the domain clear of the canvas edge.", "Drop the tag to group nothing."], null));
        }
        // A band claims the box it covers; with gaps smaller than the band padding it reaches a table the domain does not own.
        foreach (var (tag, members) in current.DomainGroups)
        {
            var memberIds = new JsSet<string>();
            foreach (var entity in members) memberIds.Add(entity.Id);
            var box = DomainBandBox(members);
            bool Intrudes(Box entity) => !memberIds.Has(entity.Id)
                && entity.X < box.X + box.Width && entity.X + entity.Width > box.X
                && entity.Y < box.Y + box.Height && entity.Y + entity.Height > box.Y;
            var intruder = tables.Values.FirstOrDefault(Intrudes);
            if (intruder is null) continue;
            if (geometryConflicts is not null)
            {
                foreach (var table in tables.Values.Where(Intrudes)) geometryConflicts.Add(Conflict("band-intrusion", tag, box, RectGeometry(table)));
            }
            var message = $"Domain \"{tag}\" is named but cannot be drawn: its band would cover the unrelated table \"{intruder.Id}\". Widen layout.gapX/gapY past the band padding, or split the tag.";
            problems.Add(message);
            domainDetails.Add(new Diagnostic("erd/domain-not-drawn", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["entityId"] = members[0].Id, ["domain"] = tag, ["path"] = $"/entities/{IndexOf(members[0].Id)}/tag" },
                new JsonObject
                {
                    ["domain"] = tag, ["entities"] = Ids(members.Select(entity => entity.Id)), ["reason"] = "band-covers-entity",
                    ["band"] = RectJson(box), ["coveredEntity"] = intruder.Id,
                },
                ["Widen layout.gapX/gapY past the band padding.", "Split the tag so each band covers only its own tables."], null));
        }
        // `{ ...er, entities: measuredEntities }`: the measured width only moves a box inside its column, never off it.
        var gridProblems = new List<string>();
        ErdGrid.ValidateErGridPlacement(rawEntities, grid, current.Bands, gridProblems);
        AddGeometryProblems(gridProblems, null);
        problems.AddRange(duplicates.Select(duplicate => duplicate.Message));
        for (var entityIndex = 0; entityIndex < rawEntities.Count; entityIndex++)
        {
            var entity = rawEntities[entityIndex];
            var entityId = S(entity.Str("id"));
            if (!double.IsFinite(entity.Num("width") ?? double.NaN) && entity.ContainsKey("width"))
                problems.Add($"Entity \"{entityId}\" width must be a finite number.");
            var width = current.MeasuredEntities[entityIndex].Width!.Value;
            var insets = RowInsets(entity);
            var available = width - insets;
            var seenColumns = new JsSet<string>();
            var attributes = entity["attributes"].AsArrayOrEmpty().ToList();
            for (var attributeIndex = 0; attributeIndex < attributes.Count; attributeIndex++)
            {
                var attribute = attributes[attributeIndex];
                var attributeName = S(attribute.Str("name"));
                if (seenColumns.Has(attributeName)) problems.Add($"Entity \"{entityId}\" declares attribute \"{attributeName}\" twice.");
                seenColumns.Add(attributeName);
                var needed = RowTextWidth(attribute);
                if (!(needed > available)) continue;
                var requiredEntityWidth = Math.Ceiling(needed + insets);
                var fix = $"For this attribute row's text capacity, entities[{N(entityIndex)}].width needs at least {N(requiredEntityWidth)}px. Preserve the attribute name, type and key roles and revalidate the layout.";
                var repair = !probe ? WidthRepair(entityIndex) : null;
                var supportedFixes = new List<string>
                {
                    repair is { FitsTable: true }
                        ? $"For this attribute row's text capacity, set entities[{N(entityIndex)}].width to {N(repair.Width)}px, preserving the attribute name, type and key roles. {(repair.Result == "fits" ? "This width passed the scene check." : "This width fits this table; resolve the other reported errors and revalidate.")}"
                        : fix,
                };
                if (autoGridGeometry && er["layout"] is JsonObject authoredLayout && authoredLayout.ContainsKey("entityW") && !entity.ContainsKey("width"))
                    supportedFixes.Add("Remove layout.entityW to size tables without an explicit width from their attribute rows.");
                var message = $"Entity \"{entityId}\" attribute {N(attributeIndex)} \"{attributeName}\" needs {N(Math.Ceiling(needed))}px of text but only {N(Math.Floor(available))}px is available — {fix}";
                problems.Add(message);
                var evidence = new JsonObject { ["entityWidth"] = width, ["requiredEntityWidth"] = requiredEntityWidth };
                if (repair is not null)
                {
                    evidence["combinedWidthFloor"] = repair.Floor;
                    AddVerifiedWidths(evidence, repair);
                }
                evidence["availableTextWidth"] = available;
                evidence["requiredTextWidth"] = needed;
                evidence["paddingWidth"] = Layout.PadX * 2;
                evidence["keyColumnWidth"] = KeyColumnWidth(entity);
                evidence["nameFontSize"] = Layout.RowFont;
                evidence["typeFontSize"] = Layout.TypeFont;
                attributeDetails.Add(new Diagnostic("erd/attribute-text-capacity", Severity.Error, message,
                    new JsonObject
                    {
                        ["diagramType"] = "erd", ["entityId"] = entity["id"]?.DeepClone(), ["attributeIndex"] = attributeIndex,
                        ["attributeName"] = attribute?["name"]?.DeepClone(), ["path"] = $"/entities/{N(entityIndex)}/attributes/{N(attributeIndex)}",
                    },
                    evidence, supportedFixes, null));
            }
        }

        const int maxReportedOverlapPairs = 256;
        var totalOverlaps = 0;
        foreach (var entity in tables.Values)
        {
            foreach (var other in tables.Values)
            {
                if (string.CompareOrdinal(entity.Id, other.Id) >= 0) continue;
                if (!Geometry.RectsOverlap(entity, other, ENTITY_OVERLAP_PADDING)) continue;
                totalOverlaps += 1;
                // Header resize probes compare every pair so they can detect a new conflict.
                if (totalOverlaps > maxReportedOverlapPairs && geometryConflicts is null) continue;
                AddGeometryProblems([$"Entity \"{entity.Id}\" overlaps entity \"{other.Id}\".\n{Geometry.SuggestComponentSeparation(entity, other)}"],
                    new object?[] { RectGeometry(entity), RectGeometry(other) });
            }
        }
        if (totalOverlaps > maxReportedOverlapPairs && geometryConflicts is null)
        {
            var omittedOverlapPairs = totalOverlaps - maxReportedOverlapPairs;
            var message = $"{N(omittedOverlapPairs)} additional entity overlap pairs omitted. Separate the affected entities and validate again.";
            overlapDetails.Add(new Diagnostic("erd/entity-overlap-summary", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd" },
                new JsonObject { ["totalOverlaps"] = totalOverlaps, ["omittedOverlapPairs"] = omittedOverlapPairs }, [], null));
            problems.Add(message);
        }

        void AddReferenceProblem(string message, JsonNode? originalValue, string path, List<string> candidates, JsonObject subject)
        {
            problems.Add(message);
            if (probe) return;
            var fullSubject = new JsonObject { ["diagramType"] = "erd", ["path"] = path };
            foreach (var (key, value) in subject.ToList()) fullSubject[key] = value?.DeepClone();
            referenceDetails.Add(new Diagnostic("layout/constraint", Severity.Error, message, fullSubject,
                new JsonObject { ["value"] = originalValue?.DeepClone(), ["candidates"] = Ids(candidates) }, [], null));
        }

        for (var index = 0; index < relationships.Count; index++)
        {
            var relationship = relationships[index];
            var id = relationship["id"].Truthy() ? $" id \"{Js.PrimitiveString(relationship["id"])}\"" : "";
            var unknown = new[] { "from", "to" }.Where(field => !(relationship.Str(field) is { } endpointId && tables.Has(endpointId))).ToList();
            foreach (var field in unknown)
            {
                var role = field == "from" ? "source" : "target";
                var other = field == "from" ? relationship.Str("to") : relationship.Str("from");
                var candidates = probe ? [] : tables.Keys.Where(candidate => candidate != other && ReferenceCandidates.OneEditAway(S(relationship.Str(field)), candidate)).ToList();
                var subject = new JsonObject();
                if (relationship["id"] is { } relationshipId) subject["relationshipId"] = relationshipId.DeepClone();
                AddReferenceProblem($"Relationship {N(index)}{id} references unknown {role} entity \"{S(relationship.Str(field))}\".",
                    relationship[field], $"/relationships/{N(index)}/{field}", candidates, subject);
            }
            if (unknown.Count > 0) continue;
            var from = relationship.Str("from");
            var to = relationship.Str("to");
            if (from == to)
            {
                problems.Add($"Relationship {N(index)}{id} connects entity \"{S(from)}\" to itself — draw it between two entities or describe the self-reference in a card.");
                continue;
            }
            if (!RenderableRelationship(relationship)) continue;
            var points = PointsFor(relationship);
            Pt? start = points.Count > 0 ? points[0] : null;
            Pt? end = points.Count > 0 ? points[^1] : null;
            var distance = plan.CollapsedRoutes.Has(relationship) ? 0 : Js.Hypot(end!.Value.X - start!.Value.X, end.Value.Y - start.Value.Y);
            if (distance < Layout.MinRelationshipLength)
            {
                AddGeometryProblems([$"Relationship {N(index)}{id} \"{S(from)}\" -> \"{S(to)}\" is too short ({N(Js.Round(distance))}px; minimum {N(Layout.MinRelationshipLength)}px) — place the entities farther apart."],
                    new object?[] { start, end });
            }
        }

        for (var index = 0; index < rawEntities.Count; index++)
        {
            var entity = rawEntities[index];
            var attributes = entity["attributes"].AsArrayOrEmpty().ToList();
            for (var attributeIndex = 0; attributeIndex < attributes.Count; attributeIndex++)
            {
                var attribute = attributes[attributeIndex];
                if (attribute?["references"] is not JsonValue reference || reference.GetValueKind() != JsonValueKind.String) continue;
                var references = reference.GetValue<string>();
                var parts = references.Split('.');
                var (targetId, targetColumn) = (parts[0], parts.Length > 1 ? parts[1] : null);
                var target = tables.Get(targetId);
                var message = target is null
                    ? $"Entity \"{S(entity.Str("id"))}\" attribute {N(attributeIndex)} \"{S(attribute.Str("name"))}\" references unknown entity \"{targetId}\" in \"{references}\"."
                    : !target.Source["attributes"].AsArrayOrEmpty().Any(candidate => candidate.Str("name") == targetColumn)
                        ? $"Entity \"{S(entity.Str("id"))}\" attribute {N(attributeIndex)} \"{S(attribute.Str("name"))}\" references unknown attribute \"{references}\" — \"{targetId}\" has no attribute \"{S(targetColumn)}\"."
                        : null;
                if (message is null) continue;
                var subject = new JsonObject();
                if (entity["id"] is { } entityId) subject["entityId"] = entityId.DeepClone();
                subject["attributeIndex"] = attributeIndex;
                // The schema's `^[^.]+\.[^.]+$` gives every reference its column.
                AddReferenceProblem(message, reference, $"/entities/{N(index)}/attributes/{N(attributeIndex)}/references",
                    probe ? [] : ReferenceCandidatesFor(targetId, targetColumn ?? "", tables), subject);
            }
        }

        var portSpacingDetails = new List<Diagnostic>();
        foreach (var port in crowdedPorts)
        {
            var widthSide = !IsHorizontalSide(port.Side);
            var path = $"/entities/{IndexOf(port.EntityId)}/width";
            var repair = widthSide && !probe ? WidthRepair(entityIndices.Get(port.EntityId)) : null;
            var widthFix = repair is { FitsTable: true } ? $"set {path} to {N(repair.Width)}" : null;
            var advice = widthSide
                ? $"The {port.Side} side needs at least {N(port.WidthFloor)}px of table width. Widen the table and revalidate the layout, or use other sides with room."
                : "Use other sides with room or adjust the layout of the relationships.";
            var message = $"Entity \"{port.EntityId}\" shares its {port.Side} side with {N(port.Count)} relationship ends: their ports would sit {N(Js.Round(port.Spacing))}px apart, under the {N(MARKER_HEIGHT)}px a cardinality glyph is tall, so the symbols overlap. {advice}";
            AddGeometryProblems([message], port.Spacing);
            var evidence = new JsonObject
            {
                ["entity"] = port.EntityId, ["side"] = port.Side, ["relationshipEnds"] = port.Count, ["spacingPx"] = Js.Round(port.Spacing),
                ["markerHeightPx"] = MARKER_HEIGHT, ["sideExtentPx"] = port.Extent,
            };
            if (widthSide)
            {
                evidence["requiredEntityWidth"] = port.WidthFloor;
                if (repair is not null)
                {
                    evidence["combinedWidthFloor"] = repair.Floor;
                    AddVerifiedWidths(evidence, repair);
                }
            }
            List<string> fixes = widthFix is not null ? [widthFix] : [];
            fixes.Add("spread the relationships across the sides that have room or move related tables to change their approach");
            portSpacingDetails.Add(new Diagnostic("layout/marker-capacity", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["path"] = $"/entities/{IndexOf(port.EntityId)}" },
                evidence, fixes, null));
        }

        var sink = ctx.Diagnostics;
        JsSet<string> EndpointIds()
        {
            var ids = new JsSet<string>();
            foreach (var key in tables.Keys) ids.Add(key);
            return ids;
        }
        AddGeometryProblems(Geometry.CleanEndpointSideProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            relationship => plan.ConnectionEndpointSide(relationship, "source"),
            relationship => plan.ConnectionEndpointSide(relationship, "target"),
            routeHint: "keep automatic routing so the renderer can use a side-aware bridge, or set truthful fromSide/toSide"), null);
        AddGeometryProblems(Geometry.CleanFlowProblems(sink, routableRelationships, tables.Values, PointsFor, "erd", "relationships", "entity",
            routeHint: "adjust fromSide/toSide, set route/via, or move the entity"), null);
        // The profile-taking gates read the effective profile (decision 4); a probe rejects every crossing.
        AddGeometryProblems(Geometry.CleanCrossingProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            profile: rejectCrossings ? "showcase" : qualityProfile, profileIsAuthoritative: rejectCrossings,
            routeHint: "move the entities so unrelated relationships use separate corridors — put a junction beside both parents inside one solid domain rectangle"), null);
        AddGeometryProblems(Geometry.CleanAmbiguousCorridorProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            profile: qualityProfile, routeHint: "give the relationships different fromSide/toSide targets, or move an entity so their corridors differ"), null);
        AddGeometryProblems(Geometry.CleanRouteRhythmProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            qualityProfile, routeHint: "widen the gap between bands so every turn has room to read"), null);

        var labelRects = new List<LabelRect>();
        for (var index = 0; index < relationships.Count; index++)
        {
            var relationship = relationships[index];
            if (!relationship["label"].Truthy() || !RenderableRelationship(relationship) || plan.CollapsedRoutes.Has(relationship)) continue;
            var point = plan.ErLabelPoint(relationship)!.Value;
            var box = RelationshipLabelBox(relationship, point);
            labelRects.Add(new LabelRect
            {
                Relation = relationship, RelationIndex = index, Label = relationship.Str("label"),
                X = box.X, Y = box.Y, Width = box.Width, Height = box.Height, Lx = point.X, Ly = point.Y,
            });
        }
        var labelObstacles = tables.Values.Concat(current.DomainCaptions.Select(caption =>
            new Box { Id = "", Source = NoSource, X = caption.X, Y = caption.Y, Width = caption.Width, Height = caption.Height })).ToList();
        var remainingLabelProbes = canProbe ? 4 : 0;
        foreach (var rect in labelRects)
        {
            var relationIndex = rect.RelationIndex!.Value;
            ReferenceProbe? verifyLabel = null;
            foreach (var entity in tables.Values)
            {
                if (!Geometry.RectsOverlap(rect, entity, -2)) continue;
                var supportedFixes = new List<string>();
                bool RepairFits(JsonObject edit)
                {
                    if (remainingLabelProbes == 0) return false;
                    remainingLabelProbes -= 1;
                    verifyLabel ??= SceneProbe(false, relationIndex);
                    List<RepairChange> changes = [.. edit.Select(field => new RepairChange(rect.Relation.ContainsKey(field.Key) ? "replace" : "add",
                        $"/relationships/{N(relationIndex)}/{field.Key}", field.Value?.DeepClone()))];
                    if (!verifyLabel.Verify(changes)) return false;
                    supportedFixes.Add(string.Join(" and ", changes.Select(change => $"set {change.Path} to {Js.Stringify(change.Value)}")));
                    return true;
                }
                var hint = remainingLabelProbes > 0
                    ? "\n" + Geometry.MeasureLabelObstacleFix(rect, rect.Lx!.Value, rect.Ly!.Value, entity, "entity", canvasSize, labelObstacles,
                        strictObstacles: true, repairFits: RepairFits).Message
                    : "";
                var message = $"Label \"{S(rect.Label)}\" overlaps entity \"{entity.Id}\" — adjust labelDx/labelDy/labelSegment or set labelAt.{hint}";
                AddGeometryProblems([message], new object?[] { rect.RelationIndex, RectGeometry(null, rect), RectGeometry(entity) });
                if (!probe)
                    overlapDetails.Add(new Diagnostic("layout/constraint", Severity.Error, message,
                        Geometry.RelationshipSubject("erd", "relationships", relationIndex, rect.Relation), new JsonObject(), supportedFixes, null));
            }
        }
        // Standard still needs a clear slot for the edited label, without imposing showcase clearance on every other label.
        AddGeometryProblems(Geometry.CleanLabelRouteClearanceProblems(sink, routableRelationships,
            movedLabelIndex is not null && !showcaseQuality ? labelRects.Where(rect => rect.RelationIndex == movedLabelIndex) : labelRects,
            EndpointIds(), PointsFor, "erd", "relationships", qualityProfile, showcaseOnly: movedLabelIndex is null), null);

        if (probe)
        {
            if (problems.Count > 0 && geometryConflicts is null) return false;
            var overflow = Geometry.CollectLabelCanvasOverflow(labelRects, canvasSize);
            if (geometryConflicts is not null)
            {
                foreach (var hit in overflow)
                {
                    var overflowPx = new JsonObject();
                    foreach (var (side, value) in hit.OverflowPx.Entries) overflowPx[side] = value;
                    geometryConflicts.Add(Conflict("label-outside-canvas", hit.RelationIndex, RectGeometry(null, hit.Rect), overflowPx));
                }
            }
            return problems.Count == 0 && overflow.Count == 0;
        }
        if (problems.Count == 0) return true;

        if (canProbe && referenceDetails.Count > 0)
        {
            var remainingReferenceProbes = 4;
            var verifyReference = SceneProbe(false);
            var repeated = ReferenceRepair.AddReferenceBundles(er, "entities", referenceDetails,
                reference: detail =>
                {
                    var value = detail.Evidence["value"] is JsonValue text && text.GetValueKind() == JsonValueKind.String ? text.GetValue<string>() : null;
                    if (!detail.Subject.ContainsKey("attributeIndex"))
                        return new ReferenceRepair.ReferenceSite(value, VerifiedEvidence: id => new JsonObject { ["verifiedValue"] = id });
                    var parts = (value ?? "undefined").Split('.');
                    if (parts.Length < 2 || parts[1] == "" || parts.Length > 2) return null;
                    var suffix = $".{parts[1]}";
                    return new ReferenceRepair.ReferenceSite(parts[0], suffix, id => new JsonObject { ["verifiedValue"] = id + suffix });
                },
                role: "entity", verifiedField: "verifiedTarget",
                verifyReference: (changes, mutate) =>
                {
                    if (remainingReferenceProbes == 0) return false;
                    remainingReferenceProbes -= 1;
                    return verifyReference.Verify(changes, mutate);
                });
            var verifySingleReference = SceneProbe(true);
            foreach (var detail in referenceDetails)
            {
                var path = detail.Path;
                var candidates = detail.Evidence["candidates"].AsArrayOrEmpty().ToList();
                if (repeated.Contains(detail) || candidates.Count != 1 || remainingReferenceProbes <= 0) continue;
                remainingReferenceProbes -= 1;
                var value = Js.PrimitiveString(candidates[0]);
                IReadOnlyList<RepairChange> changes = [RepairChange.Replace(path ?? "undefined", value)];
                var (exact, verified) = verifySingleReference.Run(changes, ApplyChanges);
                if (exact)
                {
                    detail.Evidence["verifiedValue"] = value;
                    detail.SupportedFixes.Add($"set {path ?? "undefined"} to {Js.Stringify(JsonValue.Create(value))} if confirmed by the source schema");
                }
                if (verified)
                    ReferenceRepair.AddVerifiedSceneRepair(er, [detail], "source-confirmed-reference", changes, "If confirmed by the source schema, ");
            }
        }
        var gridRepair = canProbe && domainDetails.Count > 0 ? BandGridRepair(current, domainDetails, SceneProbe(true)) : null;
        if (gridRepair?.Fields is { } gridPatch)
        {
            var fix = er["layout"].Truthy()
                ? string.Join(" and ", gridPatch.Select(entry => $"set /layout/{entry.Key} to {Js.Stringify(entry.Value)}"))
                : $"set /layout to {Js.Stringify(gridPatch)}";
            foreach (var detail in domainDetails)
            {
                detail.Evidence["verifiedGridLayout"] = gridPatch.DeepClone();
                detail.SupportedFixes.Insert(0, fix);
            }
        }
        throw sink.ThrowDiagnosticProblems("Entity-relationship layout validation failed", problems, "layout/constraint",
            new JsonObject { ["diagramType"] = "erd" },
            [.. duplicates, .. canvasDetails, .. headerDetails, .. domainDetails, .. portSpacingDetails, .. attributeDetails, .. overlapDetails, .. referenceDetails],
            diagnostics =>
            {
                var errors = diagnostics.Where(diagnostic => diagnostic.Severity == Severity.Error).ToList();
                if (offerFixes && finiteEntityGeometry) GridPlacement.OfferGridRepair(er, "entities", errors, changes => SceneProbe(false).Verify(changes));
                if (!fixedCanvas && canProbe && relationships.Count == 0 && errors.Count > 0 && errors.Count <= 8
                    && errors.All(error => error.Code == "erd/entity-outside-canvas" && (error.Path ?? "undefined").EndsWith("/pos", StringComparison.Ordinal)
                        && (Evidence(error, "overflow", "left") > 0 || Evidence(error, "overflow", "top") > 0)
                        && Evidence(error, "overflow", "right") == 0 && Evidence(error, "overflow", "bottom") == 0))
                {
                    List<RepairChange> clamps = [.. errors.Select(error =>
                    {
                        var path = error.Path!;
                        var pos = rawEntities[int.Parse(path.Split('/')[2], CultureInfo.InvariantCulture)].Arr("pos")!;
                        return RepairChange.Replace(path, new JsonArray([.. pos.Select(value =>
                            value is JsonValue number && number.GetValueKind() == JsonValueKind.Number && number.D() < 0 ? JsonValue.Create(2d) : value?.DeepClone())]));
                    })];
                    if (SceneProbe(false).Verify(clamps))
                    {
                        ReferenceRepair.AddVerifiedSceneRepair(er, diagnostics, "optional-position-clamp", clamps, "If the negative positions are flexible, ", errors);
                        return;
                    }
                }
                bool CanGrowCanvas(Diagnostic error) => fixedCanvas && ((error.Code == "erd/entity-outside-canvas"
                        && Evidence(error, "bounds", "x") >= 0 && Evidence(error, "bounds", "y") >= 0)
                    || (error.Code == "erd/domain-not-drawn" && error.Evidence.Str("reason") == "off-canvas"
                        && Evidence(error, "band", "x") >= 0 && Evidence(error, "band", "y") >= 0
                        && Evidence(error, "captionBounds", "x") >= 0 && Evidence(error, "captionBounds", "y") >= 0
                        && Evidence(error, "caption", "x") >= 4 && Evidence(error, "caption", "y") >= 4));
                if (canProbe && errors.Count > 0 && errors.All(CanGrowCanvas))
                {
                    var boxes = tables.Values.Select(entity => (Rect)entity)
                        .Concat(current.DomainGroups.Select(group => DomainBandBox(group.Members))).Concat(current.DomainCaptions);
                    // Leave one unit for the outlines around the measured boxes.
                    var (nextWidth, nextHeight) = (canvasSize[0], canvasSize[1]);
                    foreach (var box in boxes)
                    {
                        nextWidth = Math.Max(nextWidth, Math.Ceiling(box.X + box.Width + 1));
                        nextHeight = Math.Max(nextHeight, Math.Ceiling(box.Y + box.Height + 1));
                    }
                    foreach (var error in errors)
                    {
                        if (error.Evidence["caption"] is not JsonObject) continue;
                        nextWidth = Math.Max(nextWidth, Math.Ceiling(Evidence(error, "caption", "x") + 4));
                        nextHeight = Math.Max(nextHeight, Math.Ceiling(Evidence(error, "caption", "y") + 4));
                    }
                    if (legendEntries.Count > 0)
                    {
                        var footprint = Legend.LegendFootprint(legendEntries, Math.Max(1, nextWidth - Layout.Margin * 2));
                        if (footprint.MinWidth > nextWidth - Layout.Margin * 2)
                        {
                            nextWidth = Math.Ceiling(footprint.MinWidth + Layout.Margin * 2);
                            footprint = Legend.LegendFootprint(legendEntries, nextWidth - Layout.Margin * 2);
                        }
                        double contentBottom = 0;   // Math.max(0, ...): NaN propagates
                        foreach (var entity in tables.Values) contentBottom = Math.Max(contentBottom, entity.Y + entity.Height);
                        var clearTop = contentBottom + 8;
                        foreach (var obstacle in ErLegendObstacles(relationshipPlan))
                        {
                            clearTop = Math.Max(clearTop, (obstacle.Segment is { } segment
                                ? Math.Max(segment.Start.Y, segment.End.Y)
                                : obstacle.Rect!.Value.Y + obstacle.Rect.Value.Height) + 8);
                        }
                        nextHeight = Math.Max(nextHeight, Math.Ceiling(clearTop + LEGEND_BASELINE_GAP + footprint.ExtraHeight + 30));
                    }
                    IReadOnlyList<RepairChange> grow = [RepairChange.Replace("/meta/viewBox", new JsonArray(nextWidth, nextHeight))];
                    if (SceneProbe(false).Verify(grow))
                        ReferenceRepair.AddVerifiedSceneRepair(er, diagnostics, "optional-viewbox-size", grow, "If the canvas can grow, ", errors);
                }
                if (gridRepair?.Verified == true)
                {
                    ReferenceRepair.AddVerifiedSceneRepair(er, diagnostics, "optional-domain-grid-layout", gridRepair.Changes,
                        "If the authored domain grid placement is flexible, ", [.. diagnostics.Where(diagnostic => diagnostic.Code == "erd/domain-not-drawn")]);
                }
                // Only offer a width bundle when it covers every reported problem.
                if (remainingWidthProbes == 0 || diagnostics.Any(diagnostic => diagnostic.Evidence["verifiedEntityWidth"] is null)) return;
                var widths = new List<RepairChange>();
                for (var index = 0; index < rawEntities.Count; index++)
                {
                    if (!widthRepairs.TryGetValue(index, out var repair) || repair.Result != "fits") continue;
                    widths.Add(new RepairChange(rawEntities[index].ContainsKey("width") ? "replace" : "add", $"/entities/{N(index)}/width", repair.Width));
                }
                remainingWidthProbes -= 1;
                if (SceneProbe(false).Verify(widths))
                    ReferenceRepair.AddVerifiedSceneRepair(er, diagnostics, "optional-entity-width", widths, "If the authored entity widths are flexible, ");
            });
    }

    // `verifiedEntityWidth: result === 'fits' ? width : undefined, ...(result === 'fits-entity' ? { verifiedTableWidth } : {})`.
    static void AddVerifiedWidths(JsonObject evidence, WidthRepairResult repair)
    {
        if (repair.Result == "fits") evidence["verifiedEntityWidth"] = repair.Width;
        if (repair.Result == "fits-entity") evidence["verifiedTableWidth"] = repair.Width;
    }

    // `error.evidence[key][field]` in a comparison: a missing value reads as NaN (every comparison false).
    static double Evidence(Diagnostic error, string key, string field) => error.Evidence.Obj(key).Num(field) ?? double.NaN;

    // :884-904
    RepairGeometry? baselineGeometry;

    ReferenceProbe SceneProbe(bool includeExactResult, int? movedLabelIndex = null) =>
        ReferenceRepair.ReferenceProbe(er, "relationships", candidateCtx =>
        {
            var candidate = Compile(candidateCtx, discoverFixes: false);
            return candidate.RepairSceneFits(baselineGeometry ??= RelationshipRepairGeometry(relationshipPlan), movedLabelIndex) ? candidate : null;
        }, new ProbeOptions(ctx, qualityProfile) { HasVisibleLegend = legendEntries.Count > 0, IncludeExactResult = includeExactResult });

    bool RepairSceneFits(RepairGeometry previousGeometry, int? movedLabelIndex)
    {
        var plan = relationshipPlan;
        var glyphBoxes = new List<LabelRect>();
        foreach (var relationship in relationships.Where(RenderableRelationship))
        {
            var points = plan.PathFor(relationship).Points;
            if (points.Count < 2) continue;
            glyphBoxes.Add(LabelBox(relationship, CardinalityGlyphBox(points[0], plan.ConnectionEndpointSide(relationship, "source"))));
            glyphBoxes.Add(LabelBox(relationship, CardinalityGlyphBox(points[^1], plan.ConnectionEndpointSide(relationship, "target"))));
        }
        return Geometry.CollectLabelCanvasOverflow(glyphBoxes, scene.ViewBox, 0).Count == 0
            && ValidateEr(plan, scene, probe: true, rejectCrossingsOption: showcaseQuality, movedLabelIndex: movedLabelIndex)
            && !SceneGeometryConflicts(plan, scene, showcaseQuality).Any()
            && PinnedLabelsStayClear(previousGeometry, RelationshipRepairGeometry(plan), movedLabelIndex);
    }

    static JsonArray Ids(IEnumerable<string> ids) => new([.. ids.Select(id => (JsonNode?)id)]);
}
