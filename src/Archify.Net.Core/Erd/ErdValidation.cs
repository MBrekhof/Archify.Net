using System.Text.Json;
using System.Text.Json.Nodes;

namespace Archify.Net;

// erd/erd-validation.mjs at v3.3.5, as compileErd runs it with `discoverFixes: false` (decision 2): `canProbe` is false, so
// every width repair answers `unverified` with its floor and no probe, and no repair bundle is built. ponytail: rebuildScene,
// bandGridRepair, captionGapX, relationshipRepairGeometry, pinnedLabelsStayClear, entityResizeResult, sceneGeometryConflicts,
// the `geometryConflicts` / `resizedEntityId` probe options, sceneProbe, repairSceneFits, the reference bundles and
// enrichDiagnostics are C14 (PORT-032): only a failed gate reaches them, and only to add fix text.
sealed partial class ErdCompiler
{
    sealed record CrowdedPort(string EntityId, string Side, double Count, double Spacing, double Extent, double WidthFloor);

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

    static JsonObject RectJson(Rect rect) => new() { ["x"] = rect.X, ["y"] = rect.Y, ["width"] = rect.Width, ["height"] = rect.Height };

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

    public void Validate() => ValidateEr(relationshipPlan, scene);

    // validateEr(plan, scene, { probe, rejectCrossings }): a probe answers whether the scene passes; otherwise a failure throws.
    bool ValidateEr(ErdPlan plan, ErdScene current, bool probe = false, bool? rejectCrossingsOption = null)
    {
        var rejectCrossings = rejectCrossingsOption ?? probe;
        var tables = current.Entities;
        var canvasSize = current.ViewBox;
        List<Pt> PointsFor(JsonObject relationship) => plan.PathFor(relationship).Points;
        var problems = new List<string>();
        // Self-relationships and collapsed routes are reported below; the other route checks need a drawable line.
        var routableRelationships = relationships.Select(relationship =>
            (JsonNode?)(relationship.Str("from") == relationship.Str("to") || plan.CollapsedRoutes.Has(relationship) ? null : relationship)).ToList();
        var headerDetails = new List<Diagnostic>();
        var domainDetails = new List<Diagnostic>();
        var attributeDetails = new List<Diagnostic>();
        var overlapDetails = new List<Diagnostic>();
        var referenceDetails = new List<Diagnostic>();
        var canvasDetails = new List<Diagnostic>();
        var duplicates = DiagnosticSink.DuplicateDeclarationDiagnostics("erd", "entities", rawEntities.Select(entity => entity.Str("id")).ToList(),
            id => $"Entity ids must be unique; \"{S(id)}\" is declared twice.");
        var finiteEntityGeometry = tables.Values.All(entity => Geometry.IsFinitePoint(entity.X, entity.Y, entity.Width, entity.Height));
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
                if (probe) return false;
                outsideEntities.Add(entity.Id);
                var message = $"Entity \"{entity.Id}\" is clipped by the {(fixedCanvas ? "fixed " : "")}canvas.";
                var (left, top, right, bottom) = CanvasOverflow(entity, canvasSize);
                problems.Add(message);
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
        // widthRepair at `discoverFixes: false`: no probe runs, so the answer is `unverified` at the combined floor.
        double WidthFloor(int index)
        {
            var table = tables.Get(S(current.MeasuredEntities[index].Id))!;
            var header = EntityHeader(table);
            var inset = RowInsets(table.Source);
            var attributeFloor = table.Source["attributes"].AsArrayOrEmpty().Aggregate(0d, (max, attribute) => Math.Max(max, Math.Ceiling(RowTextWidth(attribute) + inset)));
            var floors = new List<double> { table.Width, header.RequiredEntityWidth ?? 0, attributeFloor };
            floors.AddRange(crowdedPorts.Where(port => port.EntityId == table.Id && !IsHorizontalSide(port.Side)).Select(port => port.WidthFloor));
            return Js.MaxOf(floors);
        }
        foreach (var entity in tables.Values)
        {
            var header = EntityHeader(entity);
            if (!header.Problem) continue;
            if (probe) return false;
            var entityIndex = entityIndices.Get(entity.Id);
            var floor = WidthFloor(entityIndex);
            var problem = $"Entity \"{entity.Id}\" title does not fit the header at a readable size";
            var message = $"{problem}. Widen the entity to at least {N(floor)}px and revalidate the layout, or shorten a display-only title.";
            problems.Add(message);
            headerDetails.Add(new Diagnostic("erd/header-text-capacity", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["entityId"] = entity.Id, ["path"] = $"/entities/{IndexOf(entity.Id)}/label" },
                new JsonObject
                {
                    ["label"] = entity.Source["label"]?.DeepClone(), ["availableWidth"] = header.TitleWidth,
                    ["requiredEntityWidth"] = header.RequiredEntityWidth, ["combinedWidthFloor"] = floor, ["headerHeight"] = metrics.HeaderH,
                },
                [$"Widen the entity to at least {N(floor)}px and revalidate the layout.", "For a display-only title, consider shortening it."], null));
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
            problems.Add(message);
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
            var intruder = tables.Values.FirstOrDefault(entity => !memberIds.Has(entity.Id)
                && entity.X < box.X + box.Width && entity.X + entity.Width > box.X
                && entity.Y < box.Y + box.Height && entity.Y + entity.Height > box.Y);
            if (intruder is null) continue;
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
        ErdGrid.ValidateErGridPlacement(er, grid, current.Bands, problems);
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
                double? floor = !probe ? WidthFloor(entityIndex) : null;
                var supportedFixes = new List<string> { fix };
                if (autoGridGeometry && er["layout"] is JsonObject authoredLayout && authoredLayout.ContainsKey("entityW") && !entity.ContainsKey("width"))
                    supportedFixes.Add("Remove layout.entityW to size tables without an explicit width from their attribute rows.");
                var message = $"Entity \"{entityId}\" attribute {N(attributeIndex)} \"{attributeName}\" needs {N(Math.Ceiling(needed))}px of text but only {N(Math.Floor(available))}px is available — {fix}";
                problems.Add(message);
                var evidence = new JsonObject { ["entityWidth"] = width, ["requiredEntityWidth"] = requiredEntityWidth };
                if (floor is { } combined) evidence["combinedWidthFloor"] = combined;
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
                if (totalOverlaps > maxReportedOverlapPairs) continue;
                problems.Add($"Entity \"{entity.Id}\" overlaps entity \"{other.Id}\".\n{Geometry.SuggestComponentSeparation(entity, other)}");
            }
        }
        if (totalOverlaps > maxReportedOverlapPairs)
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
            double distance = 0;
            if (!plan.CollapsedRoutes.Has(relationship))
            {
                var points = PointsFor(relationship);
                var (start, end) = (points[0], points[^1]);
                distance = Js.Hypot(end.X - start.X, end.Y - start.Y);
            }
            if (distance < Layout.MinRelationshipLength)
            {
                problems.Add($"Relationship {N(index)}{id} \"{S(from)}\" -> \"{S(to)}\" is too short ({N(Js.Round(distance))}px; minimum {N(Layout.MinRelationshipLength)}px) — place the entities farther apart.");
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
            double? floor = widthSide && !probe ? WidthFloor(entityIndices.Get(port.EntityId)) : null;
            var advice = widthSide
                ? $"The {port.Side} side needs at least {N(port.WidthFloor)}px of table width. Widen the table and revalidate the layout, or use other sides with room."
                : "Use other sides with room or adjust the layout of the relationships.";
            var message = $"Entity \"{port.EntityId}\" shares its {port.Side} side with {N(port.Count)} relationship ends: their ports would sit {N(Js.Round(port.Spacing))}px apart, under the {N(MARKER_HEIGHT)}px a cardinality glyph is tall, so the symbols overlap. {advice}";
            problems.Add(message);
            var evidence = new JsonObject
            {
                ["entity"] = port.EntityId, ["side"] = port.Side, ["relationshipEnds"] = port.Count, ["spacingPx"] = Js.Round(port.Spacing),
                ["markerHeightPx"] = MARKER_HEIGHT, ["sideExtentPx"] = port.Extent,
            };
            if (widthSide)
            {
                evidence["requiredEntityWidth"] = port.WidthFloor;
                if (floor is { } combined) evidence["combinedWidthFloor"] = combined;
            }
            portSpacingDetails.Add(new Diagnostic("layout/marker-capacity", Severity.Error, message,
                new JsonObject { ["diagramType"] = "erd", ["path"] = $"/entities/{IndexOf(port.EntityId)}" },
                evidence,
                ["spread the relationships across the sides that have room or move related tables to change their approach"], null));
        }

        var sink = ctx.Diagnostics;
        JsSet<string> EndpointIds()
        {
            var ids = new JsSet<string>();
            foreach (var key in tables.Keys) ids.Add(key);
            return ids;
        }
        problems.AddRange(Geometry.CleanEndpointSideProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            relationship => plan.ConnectionEndpointSide(relationship, "source"),
            relationship => plan.ConnectionEndpointSide(relationship, "target"),
            routeHint: "keep automatic routing so the renderer can use a side-aware bridge, or set truthful fromSide/toSide"));
        problems.AddRange(Geometry.CleanFlowProblems(sink, routableRelationships, tables.Values, PointsFor, "erd", "relationships", "entity",
            routeHint: "adjust fromSide/toSide, set route/via, or move the entity"));
        // The profile-taking gates read the effective profile (decision 4); a probe rejects every crossing.
        problems.AddRange(Geometry.CleanCrossingProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            profile: rejectCrossings ? "showcase" : qualityProfile, profileIsAuthoritative: rejectCrossings,
            routeHint: "move the entities so unrelated relationships use separate corridors — put a junction beside both parents inside one solid domain rectangle"));
        problems.AddRange(Geometry.CleanAmbiguousCorridorProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            profile: qualityProfile, routeHint: "give the relationships different fromSide/toSide targets, or move an entity so their corridors differ"));
        problems.AddRange(Geometry.CleanRouteRhythmProblems(sink, routableRelationships, EndpointIds(), PointsFor, "erd", "relationships",
            qualityProfile, routeHint: "widen the gap between bands so every turn has room to read"));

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
        foreach (var rect in labelRects)
        {
            foreach (var entity in tables.Values)
            {
                if (!Geometry.RectsOverlap(rect, entity, -2)) continue;
                var hint = finiteEntityGeometry
                    ? "\n" + Geometry.MeasureLabelObstacleFix(rect, rect.Lx!.Value, rect.Ly!.Value, entity, "entity", canvasSize, labelObstacles, strictObstacles: true).Message
                    : "";
                problems.Add($"Label \"{S(rect.Label)}\" overlaps entity \"{entity.Id}\" — adjust labelDx/labelDy/labelSegment or set labelAt.{hint}");
            }
        }
        problems.AddRange(Geometry.CleanLabelRouteClearanceProblems(sink, routableRelationships, labelRects, EndpointIds(), PointsFor, "erd", "relationships", qualityProfile));

        if (probe)
        {
            if (problems.Count > 0) return false;
            return Geometry.CollectLabelCanvasOverflow(labelRects, canvasSize).Count == 0;
        }
        if (problems.Count > 0)
        {
            throw sink.ThrowDiagnosticProblems("Entity-relationship layout validation failed", problems, "layout/constraint",
                new JsonObject { ["diagramType"] = "erd" },
                [.. duplicates, .. canvasDetails, .. headerDetails, .. domainDetails, .. portSpacingDetails, .. attributeDetails, .. overlapDetails, .. referenceDetails]);
        }
        return true;
    }

    static JsonArray Ids(IEnumerable<string> ids) => new([.. ids.Select(id => (JsonNode?)id)]);
}
