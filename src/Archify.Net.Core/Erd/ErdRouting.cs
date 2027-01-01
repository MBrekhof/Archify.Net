using System.Text.Json.Nodes;

namespace Archify.Net;

// erd/erd-routing.mjs at v3.5.0. The relationship plan is a value: selectRelationshipPlan, selectDepthOrder and
// shortenCrossingApproach build up to four of them over the same scene and keep one.
sealed partial class ErdCompiler
{
    const double LANE_STEP = 12;
    const double ERD_PORT_SPACING = ErdGrid.ERD_PORT_SPACING;
    const double PORT_INSET = ErdGrid.PORT_INSET;
    const double GLYPH_HALF_HEIGHT = ErdGrid.GLYPH_HALF_HEIGHT;
    static readonly double[] TRUNK_OFFSETS = [16, 22, 12, 28];
    // Automatic placement and the second crossing pass need room for the cardinality glyph, its rounded approach and a lane
    // per hub.
    const double TRUNK_START = MARKER_GLYPH_WIDTH + 6;
    static readonly double[] SPREAD_OFFSETS = [TRUNK_START, TRUNK_START + LANE_STEP, TRUNK_START + 2 * LANE_STEP, MARKER_GLYPH_WIDTH, 18];
    const double TRUNK_SNAP = LANE_STEP;
    const double TRUNK_BRIDGE = ERD_PORT_SPACING + 8;
    const double TRUNK_CAP = 10;
    const double TRUNK_LEG = 12;
    const double DEFAULT_RELATIONSHIP_STROKE_WIDTH = 1.5;

    // `planRelationships`'s value (:261). A `with` copy is shortenCrossingApproach's `{ ...plan, pathFor, … }`: it shares
    // ResolvedLabelPoints with the plan it came from, as the shallow spread does.
    sealed record ErdPlan(Func<JsonObject, RoutedPath> PathFor, Func<JsonObject, Sides> InferredSides,
        Func<JsonObject, string, string> ConnectionEndpointSide, JsMap<JsonObject, TrunkGroup> TrunkAssignments,
        Func<JsonObject, List<TrunkRun>> TrunkRunsFor, JsMap<JsonObject, Pt> ResolvedLabelPoints, Func<JsonObject, Pt?> ErLabelPoint,
        JsSet<JsonObject> CollapsedRoutes);

    // `{ side, from, to, y, halfStroke }` (:126) and outerRowRoutes' `{ routes, reservedPorts }`.
    sealed record OuterRail(string Side, Pt From, Pt To, double Y, double HalfStroke);
    sealed record OuterRoutes(JsMap<JsonObject, OuterRail> Routes, JsMap<JsonObject, SpreadPorts> ReservedPorts);
    sealed record Slot(JsonObject Relationship, string Field, Pt Point, string Side);

    // `{ role, entity, side, styleKey, members }`; axis and coordinate are written by the trunk pass.
    sealed class TrunkGroup(string role, Box entity, string side, string styleKey, List<JsonObject> members)
    {
        public string Role { get; } = role;
        public Box Entity { get; } = entity;
        public string Side { get; } = side;
        public string StyleKey { get; } = styleKey;
        public List<JsonObject> Members { get; } = members;
        public int Axis { get; set; }
        public double? Coordinate { get; set; }
    }
    sealed record ChosenLine(int Axis, double Coordinate, string StyleKey);
    sealed class TrunkRun { public int StartIndex, EndIndex; public double Low, High; }
    sealed class Span(double low, double high, string styleKey, JsonObject relationship)
    {
        public double Low { get; } = low;
        public double High { get; set; } = high;
        public string StyleKey { get; } = styleKey;
        public JsonObject Relationship { get; } = relationship;
        public Span Copy() => new(Low, High, StyleKey, Relationship);
    }

    static Rect RelationshipLabelBox(JsonObject relationship, Pt point)
    {
        var width = RelationshipLabelWidth(relationship.Str("label"), relationship);
        return new Rect(point.X - width / 2, point.Y - 10, width, 14);
    }

    static double RelationshipStrokeWidth(JsonObject relationship) =>
        relationship.Num("width") is { } width && double.IsFinite(width) ? width : DEFAULT_RELATIONSHIP_STROKE_WIDTH;

    static bool IsHorizontalSide(string? side) => side is "left" or "right";

    static Pt SideAnchor(Box entity, string side) => side switch
    {
        "left" => new(entity.X, entity.Cy),
        "right" => new(entity.X + entity.Width, entity.Cy),
        "top" => new(entity.Cx, entity.Y),
        _ => new(entity.Cx, entity.Y + entity.Height),
    };

    bool RelationshipAutoRouted(JsonObject relationship) =>
        RenderableRelationship(relationship)
        // `!relationship.via`: an empty `via: []` is authored here (gridOwnsGeometry reads `via?.length` instead).
        && !relationship["via"].Truthy()
        && (!relationship["route"].Truthy() || relationship.Str("route") == "auto")
        && !relationship.ContainsKey("channelX")
        && !relationship.ContainsKey("channelY")
        && !relationship["labelAt"].Truthy();

    List<JsonObject> Routable() =>
        relationships.Where(relationship => RenderableRelationship(relationship) && relationship.Str("from") != relationship.Str("to")).ToList();

    // ERDs use horizontal faces for tables in different columns so their fan-in shares one face.
    static string? LegacySide(JsonObject relationship, string endpoint, JsMap<string, Box> tables)
    {
        var from = relationship.Str("from") is { } fromId ? tables.Get(fromId) : null;
        var to = relationship.Str("to") is { } toId ? tables.Get(toId) : null;
        if (from is null || to is null) return null;
        return endpoint == "source" ? Geometry.LegacyDefaultFromSide(from, to) : Geometry.LegacyDefaultToSide(from, to);
    }

    static Rect SegmentBox(double x, double y, double otherX, double otherY, double gap = 0) =>
        new(Math.Min(x, otherX) - gap, Math.Min(y, otherY) - gap, Math.Abs(x - otherX) + gap * 2, Math.Abs(y - otherY) + gap * 2);

    static List<Pt> OuterWaypoints(OuterRail rail) => [new(rail.From.X, rail.Y), new(rail.To.X, rail.Y)];

    OuterRoutes OuterRowRoutes(ErdScene current, Func<JsonObject, string, string, double?>? portOrderFor)
    {
        var routes = new JsMap<JsonObject, OuterRail>();
        var reservedPorts = new JsMap<JsonObject, SpreadPorts>();
        if (!autoGridGeometry) return new(routes, reservedPorts);
        var tablesById = current.Entities;
        string? SideFor(JsonObject relationship, string endpoint) => LegacySide(relationship, endpoint, tablesById);
        static double? Row(Box table) => table.Source.Num("row");
        static double? Col(Box table) => table.Source.Num("col");
        var tables = tablesById.Values.Where(table => IsInteger(Row(table)) && IsInteger(Col(table))).ToList();
        var minRow = Js.MinOf(tables.Select(table => Row(table)!.Value));
        var maxRow = Js.MaxOf(tables.Select(table => Row(table)!.Value));
        var eligible = relationships.Where(relationship =>
        {
            if (!RelationshipAutoRouted(relationship) || relationship["fromSide"].Truthy() || relationship["toSide"].Truthy()
                || new[] { "labelDx", "labelDy", "labelSegment" }.Any(relationship.ContainsKey)) return false;
            var from = tablesById.Get(relationship.Str("from")!)!;
            var to = tablesById.Get(relationship.Str("to")!)!;
            if (Row(from) != Row(to) || (Row(from) != minRow && Row(from) != maxRow)) return false;
            var facing = new Segment(SideAnchor(from, SideFor(relationship, "source")!), SideAnchor(to, SideFor(relationship, "target")!));
            return tables.Any(table => Row(table) == Row(from) && (Col(table) - Col(from)) * (Col(table) - Col(to)) < 0
                && Geometry.SegmentIntersectsRect(facing, table));
        }).ToList();
        if (eligible.Count == 0) return new(routes, reservedPorts);

        // Keep the existing spread on faces that gain a bypass: the reservation pass and the router see the same slots.
        var legacyPorts = Geometry.AutomaticPortSpread(relationships, tablesById, maxSpacing: ERD_PORT_SPACING, sideFor: SideFor, orderFor: portOrderFor);
        var slots = new JsMap<string, List<Slot>>();
        static string FaceKey(Box table, string side) => $"{table.Id}\0{side}";
        void AddSlot(JsonObject relationship, string field, Box table, string side, Pt point)
        {
            var key = FaceKey(table, side);
            if (!slots.Has(key)) slots.Set(key, []);
            slots.Get(key)!.Add(new Slot(relationship, field, point, side));
        }
        foreach (var relationship in relationships.Where(RenderableRelationship))
        {
            foreach (var (field, endpoint, sideField) in new[] { ("from", "source", "fromSide"), ("to", "target", "toSide") })
            {
                var table = tablesById.Get(relationship.Str(field)!)!;
                var side = Geometry.ChosenSide(relationship.Str(sideField), SideFor(relationship, endpoint)!);
                var spread = legacyPorts.Get(relationship);
                AddSlot(relationship, field, table, side, (field == "from" ? spread?.From : spread?.To) ?? SideAnchor(table, side));
            }
        }
        var affectedFaces = new JsSet<string>();
        foreach (var relationship in eligible)
        {
            var from = tablesById.Get(relationship.Str("from")!)!;
            var to = tablesById.Get(relationship.Str("to")!)!;
            string[] sides = Row(from) == minRow ? (Row(from) == maxRow ? ["top", "bottom"] : ["top"]) : ["bottom"];
            var halfStroke = RelationshipStrokeWidth(relationship) / 2;
            var captionGapX = Math.Max(GLYPH_HALF_HEIGHT, halfStroke + 4);
            var captionGapY = Math.Max(6, Math.Ceiling(halfStroke + 4));
            var tableGap = halfStroke + 2;
            var obstacles = new List<Rect>();
            foreach (var caption in current.DomainCaptions)
                obstacles.Add(new Rect(caption.X - captionGapX, caption.Y - captionGapY, caption.Width + captionGapX * 2, caption.Height + captionGapY * 2));
            foreach (var table in tables.Where(table => table != from && table != to))
                obstacles.Add(new Rect(table.X - tableGap, table.Y - tableGap, table.Width + tableGap * 2, table.Height + tableGap * 2));
            foreach (var rail in routes.Values)
            {
                var gap = rail.HalfStroke + halfStroke + 4;
                obstacles.Add(SegmentBox(rail.From.X, rail.From.Y, rail.From.X, rail.Y, gap));
                obstacles.Add(SegmentBox(rail.From.X, rail.Y, rail.To.X, rail.Y, gap));
                obstacles.Add(SegmentBox(rail.To.X, rail.Y, rail.To.X, rail.To.Y, gap));
            }
            foreach (var slot in slots.Values.SelectMany(list => list).Where(slot => slot.Relationship != relationship))
                obstacles.Add(CardinalityGlyphBox(slot.Point, slot.Side));
            foreach (var side in sides)
            {
                var route = OuterRailFor(current.ViewBox, from, to, side, obstacles, halfStroke,
                    slots.Get(FaceKey(from, side)) ?? [], slots.Get(FaceKey(to, side)) ?? []);
                if (route is null) continue;
                // Reserve the full path so a later bypass can use another rail only if it clears this one's paint.
                routes.Set(relationship, new OuterRail(side, route.Value.From, route.Value.To, route.Value.Y, halfStroke));
                foreach (var (field, table) in new[] { ("from", from), ("to", to) })
                {
                    var legacyKey = FaceKey(table, SideFor(relationship, field == "from" ? "source" : "target")!);
                    slots.Set(legacyKey, slots.Get(legacyKey)!.Where(slot => slot.Relationship != relationship).ToList());
                    affectedFaces.Add(FaceKey(table, side));
                    AddSlot(relationship, field, table, side, field == "from" ? route.Value.From : route.Value.To);
                }
                break;
            }
        }
        foreach (var key in affectedFaces)
        {
            foreach (var slot in slots.Get(key)!)
            {
                var endpoints = reservedPorts.Get(slot.Relationship) ?? new SpreadPorts();
                if (slot.Field == "from") endpoints.From = slot.Point;
                else endpoints.To = slot.Point;
                reservedPorts.Set(slot.Relationship, endpoints);
            }
        }
        return new(routes, reservedPorts);
    }

    static (Pt From, Pt To, double Y)? OuterRailFor(double[] canvas, Box from, Box to, string side, List<Rect> obstacles, double halfStroke,
        List<Slot> sourceSlots, List<Slot> targetSlots)
    {
        var top = side == "top";
        var direction = top ? -1 : 1;
        var fromY = SideAnchor(from, side).Y;
        var toY = SideAnchor(to, side).Y;
        var nearRail = (top ? Math.Min(fromY, toY) : Math.Max(fromY, toY)) + direction * ERD_PORT_SPACING;
        var outwardRails = new List<double> { nearRail };
        foreach (var rect in obstacles) outwardRails.Add(top ? rect.Y : rect.Y + rect.Height);
        outwardRails = outwardRails.Where(y => y >= halfStroke && y <= canvas[1] - halfStroke && direction * (y - nearRail) >= 0).ToList();
        Js.Sort(outwardRails, (a, b) => direction * (a - b));
        List<double> PortPositions(Box table, Box other, List<Slot> occupied)
        {
            var low = table.X + PORT_INSET;
            var high = table.X + table.Width - PORT_INSET;
            var toward = table.Cx < other.Cx ? 1 : -1;
            var unique = new JsSet<double>();
            unique.Add(low);
            unique.Add(high);
            foreach (var rect in obstacles) { unique.Add(rect.X); unique.Add(rect.X + rect.Width); }
            foreach (var slot in occupied) { unique.Add(slot.Point.X - ERD_PORT_SPACING); unique.Add(slot.Point.X + ERD_PORT_SPACING); }
            var positions = unique.Where(x => x >= low && x <= high && x >= halfStroke && x <= canvas[0] - halfStroke
                && occupied.All(slot => Math.Abs(slot.Point.X - x) >= ERD_PORT_SPACING)).ToList();
            Js.Sort(positions, (a, b) => toward * (b - a));
            return positions;
        }
        bool Clear(double x, double y, double otherX, double otherY)
        {
            var segment = SegmentBox(x, y, otherX, otherY);
            return obstacles.All(rect => !Geometry.RectsOverlap(segment, rect));
        }
        var sourceXs = PortPositions(from, to, sourceSlots);
        var targetXs = PortPositions(to, from, targetSlots);
        var rails = new JsSet<double>();
        foreach (var y in outwardRails) rails.Add(y);
        foreach (var y in rails)
        {
            var launches = sourceXs.Where(x => Clear(x, fromY, x, y)).ToList();
            var arrivals = targetXs.Where(x => Clear(x, toY, x, y)).ToList();
            foreach (var x in launches)
            {
                foreach (var candidate in arrivals)
                {
                    if (Clear(x, y, candidate, y)) return (new Pt(x, fromY), new Pt(candidate, toY), y);
                }
            }
        }
        return null;
    }

    // `entity.x || 0`: NaN and zero read as 0.
    static string BandKey(Box entity) =>
        IsInteger(entity.Source.Num("row")) && IsInteger(entity.Source.Num("col"))
            ? $"i{N(entity.Source.Num("row")!.Value)},{N(entity.Source.Num("col")!.Value)}"
            : $"p{N(Js.Round(Js.Or(entity.X, 0)))},{N(Js.Round(Js.Or(entity.Y, 0)))}";

    ErdPlan PlanRelationships(ErdScene current, OuterRoutes? outer = null, Func<JsonObject, string, string, double?>? portOrderFor = null,
        JsMap<JsonObject, Sides>? reservedSides = null, bool spread = false, bool fanned = false)
    {
        var automaticCells = cells is not null;
        var tables = current.Entities;
        var outerRoutes = outer?.Routes ?? new JsMap<JsonObject, OuterRail>();
        // Read by preferredCandidates, which first runs at the first pathFor: both are filled before it.
        JsMap<JsonObject, double> laneOffsets = null!;
        JsMap<JsonObject, TrunkGroup> trunkAssignments = null!;
        var router = Routing.CreateRouter(tables, relationships.Where(RenderableRelationship).ToList(), new RouterOptions(
            SideFor: (relationship, endpoint) => outerRoutes.Get(relationship)?.Side ?? LegacySide(relationship, endpoint, tables),
            PortOrderFor: portOrderFor,
            PreferredCandidates: context =>
            {
                var rail = outerRoutes.Get(context.Conn);
                var candidates = new List<List<Pt>>();
                if (TrunkCandidateShape(context, trunkAssignments) is { } trunk) candidates.Add(trunk);
                candidates.AddRange(LaneCandidates(context, laneOffsets));
                if (rail is not null && context.FromSide == rail.Side && context.ToSide == rail.Side
                    && context.Start.X == rail.From.X && context.End.X == rail.To.X) candidates.Insert(0, OuterWaypoints(rail));
                return candidates;
            },
            // A bundled trunk is drawn as one bus path, so the router's rhythm floors do not describe what this renderer draws.
            CompositionFloors: false,
            MaxPortSpacing: ERD_PORT_SPACING,
            MinimumPortSpacing: Math.Ceiling(MARKER_HEIGHT + MARKER_STROKE_WIDTH),
            PreferReadableRoutes: true,
            CrossingFreeGridFirst: true,
            ComponentGapPx: 10,
            // A 6-unit corner radius plus the 8-unit micro-segment floor.
            MinimumTerminalSegmentPx: 14,
            ReservedSides: reservedSides));
        if (outer is not null)
        {
            foreach (var (relationship, endpoints) in outer.ReservedPorts.Entries)
            {
                var existing = router.Ports.Get(relationship);
                router.Ports.Set(relationship, new SpreadPorts { From = endpoints.From ?? existing?.From, To = endpoints.To ?? existing?.To });
            }
        }
        // Tables in an automatic row share a top edge. A tall table can meet its shorter neighbour on the latter's centreline,
        // even when the two centres exceed the shared router's near-alignment limit.
        if (automaticCells && !fanned)
        {
            foreach (var edge in relationships)
            {
                if (router.Ports.Has(edge) || !RelationshipAutoRouted(edge)) continue;
                var (from, to) = (tables.Get(edge.Str("from")!)!, tables.Get(edge.Str("to")!)!);
                if (from.Y != to.Y || Math.Abs(ColOf(from, "col") - ColOf(to, "col")) != 1 || from.Cy == to.Cy) continue;
                var (fromSide, toSide) = router.InferredSides(edge);
                if (!IsHorizontalSide(fromSide) || !IsHorizontalSide(toSide) || fromSide == toSide) continue;
                var y = Math.Min(from.Cy, to.Cy);
                router.Ports.Set(edge, new SpreadPorts { From = new(SideAnchor(from, fromSide).X, y), To = new(SideAnchor(to, toSide).X, y) });
            }
        }
        if (fanned) ClearFanCaptions(current, router.Ports, router.InferredSides);
        laneOffsets = PlanLaneOffsets(router.InferredSides, tables);
        trunkAssignments = PlanTrunkAssignments(router.InferredSides, router.Ports, tables, spread || automaticCells);
        return FinishPlan(current, router.PathFor, router.InferredSides, router.ConnectionEndpointSide, trunkAssignments);
    }

    ErdPlan FinishPlan(ErdScene current, Func<JsonObject, RoutedPath> pathFor, Func<JsonObject, Sides> inferredSides,
        Func<JsonObject, string, string> connectionEndpointSide, JsMap<JsonObject, TrunkGroup> trunkAssignments)
    {
        var trunkRunCache = new JsMap<JsonObject, List<TrunkRun>>();
        List<TrunkRun> TrunkRunsFor(JsonObject relationship)
        {
            if (!trunkRunCache.Has(relationship))
                trunkRunCache.Set(relationship, RelationshipTrunkRuns(relationship, trunkAssignments, pathFor, connectionEndpointSide));
            return trunkRunCache.Get(relationship)!;
        }
        var collapsedRoutes = new JsSet<JsonObject>();
        foreach (var relationship in relationships)
            if (RenderableRelationship(relationship) && pathFor(relationship).Points.Count < 2) collapsedRoutes.Add(relationship);
        // Bundled labels default to the source stub so they don't annotate the bus.
        Pt DefaultLabelPoint(JsonObject relationship) => trunkAssignments.Has(relationship)
            ? Geometry.LabelPoint(relationship, pathFor(relationship).Points, relationship.Num("labelSegment") ?? 0)
            : Geometry.LabelPoint(relationship, pathFor(relationship).Points);
        var resolvedLabelPoints = PlaceRelationshipLabels(pathFor, connectionEndpointSide, TrunkRunsFor, DefaultLabelPoint, collapsedRoutes, current);
        Pt? ErLabelPoint(JsonObject relationship) => collapsedRoutes.Has(relationship) ? null
            : resolvedLabelPoints.Has(relationship) ? resolvedLabelPoints.Get(relationship) : DefaultLabelPoint(relationship);
        return new ErdPlan(pathFor, inferredSides, connectionEndpointSide, trunkAssignments, TrunkRunsFor,
            resolvedLabelPoints, ErLabelPoint, collapsedRoutes);
    }

    static string? CorridorKey(JsonObject relationship, Func<JsonObject, Sides> inferredSides, JsMap<string, Box> tables)
    {
        var from = relationship.Str("from") is { } fromId ? tables.Get(fromId) : null;
        var to = relationship.Str("to") is { } toId ? tables.Get(toId) : null;
        if (from is null || to is null) return null;
        var (fromSide, _) = inferredSides(relationship);
        var horizontalPorts = fromSide is "left" or "right";
        var verticalPorts = fromSide is "top" or "bottom";
        if (horizontalPorts == verticalPorts) return null;
        var ordered = new List<Box> { from, to };
        Js.Sort(ordered, horizontalPorts ? (left, right) => left.Cx - right.Cx : (left, right) => left.Cy - right.Cy);
        return $"{(horizontalPorts ? "h" : "v")}:{BandKey(ordered[0])}|{BandKey(ordered[1])}";
    }

    // `${from}\0${to}\0${id || ''}`.
    static string LaneSortKey(JsonObject relationship) =>
        $"{S(relationship.Str("from"))}\0{S(relationship.Str("to"))}\0{(relationship["id"].Truthy() ? Js.PrimitiveString(relationship["id"]) : "")}";

    JsMap<JsonObject, double> PlanLaneOffsets(Func<JsonObject, Sides> inferredSides, JsMap<string, Box> tables)
    {
        var laneOffsets = new JsMap<JsonObject, double>();
        var groups = new JsMap<string, List<JsonObject>>();
        foreach (var relationship in relationships)
        {
            var key = CorridorKey(relationship, inferredSides, tables);
            if (key is null) continue;
            var list = groups.Get(key) ?? [];
            list.Add(relationship);
            groups.Set(key, list);
        }
        foreach (var list in groups.Values)
        {
            if (list.Count < 2) continue;
            Js.Sort(list, (left, right) =>
            {
                var compared = string.CompareOrdinal(LaneSortKey(left), LaneSortKey(right));
                return compared < 0 ? -1 : compared > 0 ? 1 : 0;
            });
            for (var index = 0; index < list.Count; index++) laneOffsets.Set(list[index], index - (list.Count - 1) / 2.0);
        }
        return laneOffsets;
    }

    // ---- Bundled fan-in / fan-out trunks (:302-428) --------------------------------
    JsMap<JsonObject, TrunkGroup> PlanTrunkAssignments(Func<JsonObject, Sides> inferredSides, JsMap<JsonObject, SpreadPorts> ports, JsMap<string, Box> tables,
        bool spread)
    {
        var trunkGroups = new List<TrunkGroup>();
        var trunkAssignments = new JsMap<JsonObject, TrunkGroup>();
        var fanIn = new JsMap<string, List<(int Index, JsonObject Relationship, string Side)>>();
        var fanOut = new JsMap<string, List<(int Index, JsonObject Relationship, string Side)>>();
        static void Push(JsMap<string, List<(int, JsonObject, string)>> map, string key, (int, JsonObject, string) entry)
        {
            var list = map.Get(key) ?? [];
            list.Add(entry);
            map.Set(key, list);
        }
        for (var index = 0; index < relationships.Count; index++)
        {
            var relationship = relationships[index];
            if (!RelationshipAutoRouted(relationship)) continue;
            var (fromSide, toSide) = inferredSides(relationship);
            var styleKey = MarkerStyleOf(relationship);
            Push(fanIn, $"{S(relationship.Str("to"))}\0{toSide}\0{styleKey}", (index, relationship, toSide));
            Push(fanOut, $"{S(relationship.Str("from"))}\0{fromSide}\0{styleKey}", (index, relationship, fromSide));
        }
        var taken = new JsSet<JsonObject>();
        void BuildGroups(JsMap<string, List<(int Index, JsonObject Relationship, string Side)>> map, string role)
        {
            var grouped = map.Values.Where(list => list.Count >= 2).ToList();
            Js.Sort(grouped, (left, right) => left[0].Index - right[0].Index);
            foreach (var list in grouped)
            {
                var members = list.Where(entry => !taken.Has(entry.Relationship)).ToList();
                if (members.Count < 2) continue;
                var (_, head, side) = members[0];
                var group = new TrunkGroup(role, tables.Get(S(role == "in" ? head.Str("to") : head.Str("from")))!, side, MarkerStyleOf(head),
                    members.Select(entry => entry.Relationship).ToList());
                foreach (var entry in members) taken.Add(entry.Relationship);
                trunkGroups.Add(group);
            }
        }
        BuildGroups(fanIn, "in");
        BuildGroups(fanOut, "out");

        // One trunk coordinate per group, just outside the shared side; a coordinate close to an already chosen trunk snaps
        // onto it.
        var chosenLines = new List<ChosenLine>();
        foreach (var group in trunkGroups)
        {
            group.Axis = IsHorizontalSide(group.Side) ? 0 : 1;
            var portAxis = group.Axis == 0 ? 1 : 0;
            double lowest = double.PositiveInfinity, highest = double.NegativeInfinity;
            foreach (var relationship in group.Members)
            {
                var ends = ports.Get(relationship);
                var port = group.Role == "in" ? ends?.To : ends?.From;
                var coordinate = Coord(port ?? SideAnchor(group.Entity, group.Side), portAxis);
                lowest = Math.Min(lowest, coordinate);
                highest = Math.Max(highest, coordinate);
            }
            var low = lowest - TRUNK_CAP;
            var high = highest + TRUNK_CAP;
            bool ClearsSpan(double coordinate)
            {
                var segment = group.Axis == 0
                    ? new Segment(new(coordinate, low), new(coordinate, high))
                    : new Segment(new(low, coordinate), new(high, coordinate));
                return tables.Values.All(entity => !Geometry.SegmentIntersectsRect(segment, entity));
            }
            var @base = IsHorizontalSide(group.Side)
                ? (group.Side == "left" ? group.Entity.X : group.Entity.X + group.Entity.Width)
                : (group.Side == "top" ? group.Entity.Y : group.Entity.Y + group.Entity.Height);
            var outward = group.Side is "left" or "top" ? -1 : 1;
            foreach (var offset in spread ? SPREAD_OFFSETS : TRUNK_OFFSETS)
            {
                var candidate = @base + outward * offset;
                if (!ClearsSpan(candidate)) continue;
                var near = spread ? null : chosenLines.FirstOrDefault(line => line.Axis == group.Axis
                    && line.StyleKey == group.StyleKey
                    && Math.Abs(line.Coordinate - candidate) < TRUNK_SNAP);
                if (near is not null && !ClearsSpan(near.Coordinate)) continue;
                var clashing = chosenLines.Any(line => line.Axis == group.Axis
                    && (spread || line.StyleKey != group.StyleKey)
                    && Math.Abs(line.Coordinate - candidate) < TRUNK_SNAP);
                if (clashing) continue;
                group.Coordinate = near is not null ? near.Coordinate : candidate;
                break;
            }
            if (group.Coordinate is null) continue;
            foreach (var relationship in group.Members) trunkAssignments.Set(relationship, group);
            chosenLines.Add(new ChosenLine(group.Axis, group.Coordinate.Value, group.StyleKey));
        }
        return trunkAssignments;
    }

    static List<Pt>? TrunkCandidateShape(PreferredCandidateContext context, JsMap<JsonObject, TrunkGroup> trunkAssignments)
    {
        var group = trunkAssignments.Get(context.Conn);
        if (group is null) return null;
        var (start, end, fromSide, toSide) = (context.Start, context.End, context.FromSide, context.ToSide);
        var axis = group.Axis;
        var coordinate = group.Coordinate ?? double.NaN;
        static double SideOffset(string side) => side is "right" or "bottom" ? 1 : -1;
        var startHorizontal = IsHorizontalSide(fromSide);
        var endHorizontal = IsHorizontalSide(toSide);
        if (axis == 0)
        {
            if (startHorizontal && endHorizontal) return [new(coordinate, start.Y), new(coordinate, end.Y)];
            if (startHorizontal)
            {
                var approachY = end.Y + SideOffset(toSide) * TRUNK_LEG;
                return [new(coordinate, start.Y), new(coordinate, approachY), new(end.X, approachY)];
            }
            if (endHorizontal)
            {
                var exitY = start.Y + SideOffset(fromSide) * TRUNK_LEG;
                return [new(start.X, exitY), new(coordinate, exitY), new(coordinate, end.Y)];
            }
            return null;
        }
        if (!startHorizontal && !endHorizontal) return [new(start.X, coordinate), new(end.X, coordinate)];
        if (!startHorizontal)
        {
            var approachX = end.X + SideOffset(toSide) * TRUNK_LEG;
            return [new(start.X, coordinate), new(approachX, coordinate), new(approachX, end.Y)];
        }
        if (!endHorizontal)
        {
            var exitX = start.X + SideOffset(fromSide) * TRUNK_LEG;
            return [new(exitX, start.Y), new(exitX, coordinate), new(end.X, coordinate)];
        }
        return null;
    }

    // The rendered `d` skips each trunk stretch while the logical points keep it.
    static List<TrunkRun> RelationshipTrunkRuns(JsonObject relationship, JsMap<JsonObject, TrunkGroup> trunkAssignments,
        Func<JsonObject, RoutedPath> pathFor, Func<JsonObject, string, string> connectionEndpointSide)
    {
        var group = trunkAssignments.Get(relationship);
        if (group is null) return [];
        var axis = group.Axis;
        var coordinate = group.Coordinate ?? double.NaN;
        // The readability sweep may move a member to another table side after the groups were formed.
        if (connectionEndpointSide(relationship, group.Role == "in" ? "target" : "source") != group.Side) return [];
        var points = pathFor(relationship).Points;
        var runs = new List<TrunkRun>();
        for (var index = 0; index < points.Count - 1; index += 1)
        {
            var (a, b) = (points[index], points[index + 1]);
            if (Math.Abs(Coord(a, axis) - coordinate) > 0.5 || Math.Abs(Coord(b, axis) - coordinate) > 0.5) continue;
            var low = Math.Min(Coord(a, 1 - axis), Coord(b, 1 - axis));
            var high = Math.Max(Coord(a, 1 - axis), Coord(b, 1 - axis));
            if (high - low < 1) continue;
            var last = runs.Count > 0 ? runs[^1] : null;
            if (last is not null && last.EndIndex == index)
            {
                // Literal: the extended run takes this segment's high and never lowers its low.
                last.EndIndex = index + 1;
                last.High = high;
            }
            else
            {
                runs.Add(new TrunkRun { StartIndex = index, EndIndex = index + 1, Low = low, High = high });
            }
        }
        return runs;
    }

    static string BundledRelationshipD(RoutedPath routed, List<TrunkRun> runs)
    {
        if (runs.Count == 0) return routed.D;
        var inRun = new JsSet<int>();
        foreach (var run in runs)
            for (var index = run.StartIndex; index < run.EndIndex; index += 1) inRun.Add(index);
        var pieces = new List<List<Pt>?>();
        List<Pt>? current = [routed.Points[0]];
        for (var index = 0; index < routed.Points.Count - 1; index += 1)
        {
            if (inRun.Has(index))
            {
                // Literal: consecutive in-run indices push a null piece, which the filter below dereferences.
                pieces.Add(current);
                current = null;
                continue;
            }
            current ??= [routed.Points[index]];
            current.Add(routed.Points[index + 1]);
        }
        if (current is not null) pieces.Add(current);
        return string.Join(" ", pieces.Where(piece => piece!.Count >= 2).Select(piece => Geometry.RoundedPath(piece!, 8)));
    }

    string BundledTrunkPaths()
    {
        var plan = relationshipPlan;
        var clusters = new JsMap<string, List<Span>>();
        foreach (var relationship in relationships)
        {
            var runs = plan.TrunkRunsFor(relationship);
            if (runs.Count == 0) continue;
            var group = plan.TrunkAssignments.Get(relationship)!;
            var styleKey = MarkerStyleOf(relationship);
            var key = $"{N(group.Axis)}:{N(group.Coordinate ?? double.NaN)}:{styleKey}";
            var list = clusters.Get(key) ?? [];
            foreach (var run in runs) list.Add(new Span(run.Low, run.High, styleKey, relationship));
            clusters.Set(key, list);
        }
        var paths = new List<string>();
        var bridged = new List<Segment>();
        var routed = relationships.Where(RenderableRelationship)
            .Select(relationship => (Relationship: relationship, Points: plan.PathFor(relationship).Points, Width: RelationshipStrokeWidth(relationship)))
            .ToList();
        foreach (var (key, runs) in clusters.Entries)
        {
            var parts = key.Split(':');
            var axis = Js.ToNumber(parts[0]);
            var coordinate = Js.ToNumber(parts[1]);
            var members = new HashSet<JsonObject>(runs.Select(run => run.Relationship), ReferenceEqualityComparer.Instance);
            Js.Sort(runs, (left, right) => left.Low - right.Low);
            var merged = new List<Span>();
            foreach (var run in runs)
            {
                var last = merged.Count > 0 ? merged[^1] : null;
                if (last is not null && run.Low <= last.High + 0.5) last.High = Math.Max(last.High, run.High);
                else merged.Add(run.Copy());
            }
            var segments = new List<Span>();
            foreach (var segment in merged)
            {
                var last = segments.Count > 0 ? segments[^1] : null;
                var gap = last is not null ? segment.Low - last.High : double.PositiveInfinity;
                if (last is not null && gap > 0.5 && gap <= TRUNK_BRIDGE)
                {
                    var probe = axis == 0
                        ? new Segment(new(coordinate, last.High), new(coordinate, segment.Low))
                        : new Segment(new(last.High, coordinate), new(segment.Low, coordinate));
                    // The bridge is ink no logical route owns: members may share the bus, but an unrelated route or an
                    // earlier bridge within the two strokes' half-width sum keeps the trunk split.
                    var box = new Rect(probe.Start.X, probe.Start.Y, probe.End.X - probe.Start.X, probe.End.Y - probe.Start.Y);
                    var conflicts = routed.Any(route => !members.Contains(route.Relationship)
                            && Enumerable.Range(1, Math.Max(0, route.Points.Count - 1)).Any(index => Geometry.SegmentIntersectsRect(
                                new Segment(route.Points[index - 1], route.Points[index]), box, (DEFAULT_RELATIONSHIP_STROKE_WIDTH + route.Width) / 2)))
                        || bridged.Any(other => Geometry.SegmentIntersectsRect(other, box, DEFAULT_RELATIONSHIP_STROKE_WIDTH));
                    if (!conflicts && !entities.Values.Any(entity => Geometry.SegmentIntersectsRect(probe, entity)))
                    {
                        bridged.Add(probe);
                        last.High = segment.High;   // literal: the bridge takes this segment's high
                        continue;
                    }
                }
                segments.Add(segment.Copy());
            }
            foreach (var segment in segments)
            {
                var cls = (Geometry.ArrowClassMap.TryGetValue(segment.StyleKey, out var mapped) ? mapped : Geometry.ArrowClassMap["default"]).Path;
                List<Pt> points = axis == 0
                    ? [new(coordinate, segment.Low), new(coordinate, segment.High)]
                    : [new(segment.Low, coordinate), new(segment.High, coordinate)];
                paths.Add($"        <path data-er-trunk=\"\" data-composition-points=\"{Geometry.RoutePointsValue(points)}\" d=\"{Geometry.RoundedPath(points, 8)}\" class=\"{cls}\" stroke-width=\"{N(DEFAULT_RELATIONSHIP_STROKE_WIDTH)}\"/>");
            }
        }
        return string.Join("\n", paths);
    }

    // ---- Automatic label placement (:589-662) --------------------------------------
    static readonly JsonObject NoSource = new();

    // Half the glyph's 16-unit height plus the 2-unit overlap the shared placer tolerates before it moves a label.
    static Box CardinalityGlyphBox(Pt point, string side)
    {
        var (x, y) = point;
        const double reach = MARKER_GLYPH_WIDTH;
        var (bx, by, bw, bh) = side switch
        {
            "left" => (x - reach, y - GLYPH_HALF_HEIGHT, reach, GLYPH_HALF_HEIGHT * 2),
            "right" => (x, y - GLYPH_HALF_HEIGHT, reach, GLYPH_HALF_HEIGHT * 2),
            "top" => (x - GLYPH_HALF_HEIGHT, y - reach, GLYPH_HALF_HEIGHT * 2, reach),
            _ => (x - GLYPH_HALF_HEIGHT, y, GLYPH_HALF_HEIGHT * 2, reach),
        };
        return new Box { Id = "", Source = NoSource, X = bx, Y = by, Width = bw, Height = bh };
    }

    JsMap<JsonObject, Pt> PlaceRelationshipLabels(Func<JsonObject, RoutedPath> pathFor, Func<JsonObject, string, string> connectionEndpointSide,
        Func<JsonObject, List<TrunkRun>> trunkRunsFor, Func<JsonObject, Pt> defaultLabelPoint, JsSet<JsonObject> collapsedRoutes, ErdScene current)
    {
        var resolvedLabelPoints = new JsMap<JsonObject, Pt>();
        var placeable = relationships.Where(relationship => RenderableRelationship(relationship) && !collapsedRoutes.Has(relationship)).ToList();
        var labels = placeable.Where(relationship => relationship["label"].Truthy()).Select(relationship =>
        {
            var point = defaultLabelPoint(relationship);
            var box = RelationshipLabelBox(relationship, point);
            return new LabelRect
            {
                Relation = relationship, RelationIndex = relationships.IndexOf(relationship), Label = relationship.Str("label"),
                X = box.X, Y = box.Y, Width = box.Width, Height = box.Height, Lx = point.X, Ly = point.Y,
            };
        }).ToList();
        if (labels.Count == 0) return resolvedLabelPoints;
        var routes = new List<LabelRoute>();
        var glyphs = new List<Box>();
        foreach (var relationship in placeable)
        {
            var relationIndex = relationships.IndexOf(relationship);
            var points = pathFor(relationship).Points;
            glyphs.Add(CardinalityGlyphBox(points[0], connectionEndpointSide(relationship, "source")));
            glyphs.Add(CardinalityGlyphBox(points[^1], connectionEndpointSide(relationship, "target")));
            var runs = trunkRunsFor(relationship);
            if (runs.Count == 0)
            {
                routes.Add(new LabelRoute(relationIndex, points));
                continue;
            }
            var inRun = new JsSet<int>();
            foreach (var run in runs)
                for (var step = 0; step < run.EndIndex - run.StartIndex; step++) inRun.Add(run.StartIndex + step);
            var piece = new List<Pt> { points[0] };
            for (var index = 0; index < points.Count - 1; index += 1)
            {
                if (inRun.Has(index))
                {
                    if (piece.Count > 1) routes.Add(new LabelRoute(relationIndex, piece));
                    routes.Add(new LabelRoute(-1 - routes.Count, [points[index], points[index + 1]]));
                    piece = [points[index + 1]];
                }
                else
                {
                    piece.Add(points[index + 1]);
                }
            }
            if (piece.Count > 1) routes.Add(new LabelRoute(relationIndex, piece));
        }
        var footprint = Legend.LegendFootprint(legendEntries, Math.Max(1, current.ViewBox[0] - Layout.Margin * 2));
        var placed = AutomaticLabels.PlaceAutomaticLabels(
            labels: labels,
            routes: routes,
            components: [.. current.Entities.Values, .. glyphs],
            titles: current.DomainCaptions,
            viewBox: current.ViewBox,
            placementBottom: current.ViewBox[1] - Layout.LegendH - footprint.ExtraHeight,
            keepFallbackNearRoute: true);
        for (var index = 0; index < placed.Count; index++)
        {
            var rect = placed[index];
            if (!ReferenceEquals(rect, labels[index])) resolvedLabelPoints.Set(rect.Relation, new Pt(rect.Lx!.Value, rect.Ly!.Value));
        }
        return resolvedLabelPoints;
    }

    // `channelFallback` (:664-673): its low/high are never read.
    static (int Axis, Func<double, List<Pt>> ToPoints)? ChannelFallback(Pt start, Pt end, string fromSide)
    {
        var horizontalPorts = fromSide is "left" or "right";
        var verticalPorts = fromSide is "top" or "bottom";
        if (horizontalPorts == verticalPorts) return null;
        return (horizontalPorts ? 0 : 1, channel => horizontalPorts
            ? [new(channel, start.Y), new(channel, end.Y)]
            : [new(start.X, channel), new(end.X, channel)]);
    }

    static List<List<Pt>> LaneCandidates(PreferredCandidateContext context, JsMap<JsonObject, double> laneOffsets)
    {
        if (!laneOffsets.Has(context.Conn)) return [];
        var lane = laneOffsets.Get(context.Conn);
        if (ChannelFallback(context.Start, context.End, context.FromSide) is not { } channel) return [];
        var middle = (Coord(context.Start, channel.Axis) + Coord(context.End, channel.Axis)) / 2;
        return [channel.ToPoints(middle + lane * LANE_STEP)];
    }

    // ---- Plan selection (:684-954) -------------------------------------------------
    bool ProbeAccepts(ErdPlan plan, ErdScene current) =>
        ctx.Diagnostics.WithRecordingSuppressed(() => ValidateEr(plan, current, probe: true));

    bool LegendFits(ErdPlan plan, ErdScene current) =>
        Legend.MeasureLegend(ctx.Diagnostics, legendEntries, RelationshipLegendLayout(plan, current) with { Unfit = "hide" }) is not null;

    static RouteBudget Budget(ErdPlan plan, List<JsonObject> routable) =>
        Geometry.RouteBudgetMetrics(routable.Select(relationship => new RoutedRelation(plan.PathFor(relationship).Points)));

    // `a > b` over routeBudgetMetrics' `maxStretch`, which is null with no measured route (null reads as 0).
    static bool StretchGreater(double? a, double? b) => (a ?? 0) > (b ?? 0);

    ErdPlan SelectRelationshipPlan(ErdScene current, Func<JsonObject, string, string, double?>? portOrderFor = null)
    {
        var outer = OuterRowRoutes(current, portOrderFor);
        if (outer.Routes.Count == 0) return PlanRelationships(current, null, portOrderFor);

        var candidate = PlanRelationships(current, outer, portOrderFor);
        if (candidate.CollapsedRoutes.Count > 0) return PlanRelationships(current, null, portOrderFor);
        var routable = Routable();
        var followsReservedRails = outer.Routes.Entries.All(entry =>
        {
            var rail = entry.Value;
            List<Pt> expected = [rail.From, .. OuterWaypoints(rail), rail.To];
            var points = candidate.PathFor(entry.Key).Points;
            return points.Count == expected.Count && points.Select((point, index) => point.X == expected[index].X && point.Y == expected[index].Y).All(same => same);
        });
        var strokesFitCanvas = routable.All(relationship =>
        {
            var halfStroke = RelationshipStrokeWidth(relationship) / 2;
            return candidate.PathFor(relationship).Points.All(point =>
                point.X >= halfStroke && point.X <= current.ViewBox[0] - halfStroke && point.Y >= halfStroke && point.Y <= current.ViewBox[1] - halfStroke);
        });
        // Changing a side also changes port spread, trunks and labels for other relationships: check the finished scene.
        if (!followsReservedRails || !strokesFitCanvas || !ProbeAccepts(candidate, current) || !LegendFits(candidate, current))
            return PlanRelationships(current, null, portOrderFor);

        var facing = PlanRelationships(current, null, portOrderFor);
        if (facing.CollapsedRoutes.Count > 0) return candidate;
        var introducesCaptionOverlap = current.DomainCaptions.Count > 0 && routable.Any(relationship =>
        {
            if (!relationship["label"].Truthy()) return false;
            var mask = RelationshipLabelBox(relationship, candidate.ErLabelPoint(relationship)!.Value);
            var baselineMask = RelationshipLabelBox(relationship, facing.ErLabelPoint(relationship)!.Value);
            return current.DomainCaptions.Any(caption => Geometry.RectsOverlap(mask, caption) && !Geometry.RectsOverlap(baselineMask, caption));
        });
        if (introducesCaptionOverlap) return facing;

        var proposed = Budget(candidate, routable);
        var baseline = Budget(facing, routable);
        if (proposed.RoutesOverSuggestedBends > baseline.RoutesOverSuggestedBends
            || proposed.RoutesOverSuggestedStretch > baseline.RoutesOverSuggestedStretch) return facing;
        return candidate;
    }

    // `Math.min(...values)` with JS coercion: a null clearance reads as 0, an empty list is Infinity.
    static double JsMin(IEnumerable<double?> values) => Js.MinOf(values.Select(value => value ?? 0));

    static List<Segment> SegmentsFor(List<Pt> points) =>
        [.. points.Skip(1).Select((end, index) => new Segment(points[index], end))];

    // A bypass can cross a second approach on their shared table face. Keep its departure and end directly on the face
    // that already borders the bypass.
    ErdPlan ShortenCrossingApproach(ErdPlan plan, ErdScene current)
    {
        if (!autoGridGeometry) return plan;
        var tables = current.Entities;
        var routable = Routable();
        foreach (var relationship in routable)
        {
            if (!RelationshipAutoRouted(relationship) || relationship["fromSide"].Truthy() || relationship["toSide"].Truthy()
                || relationship.ContainsKey("labelDx") || relationship.ContainsKey("labelDy")
                || relationship.ContainsKey("labelSegment") || plan.TrunkRunsFor(relationship).Count > 0) continue;
            var routed = plan.PathFor(relationship);
            if (routed.Points.Count != 6) continue;
            var (start, turn, rail) = (routed.Points[0], routed.Points[1], routed.Points[2]);
            var target = tables.Get(relationship.Str("to")!)!;
            var fromSide = plan.ConnectionEndpointSide(relationship, "source");
            var oldToSide = plan.ConnectionEndpointSide(relationship, "target");
            var axis = IsHorizontalSide(fromSide) ? 1 : 0;
            if (IsHorizontalSide(oldToSide) != IsHorizontalSide(fromSide)
                || Coord(turn, axis) == Coord(rail, axis) || Coord(start, axis) != Coord(turn, axis)) continue;
            var (lowSide, highSide) = axis == 1 ? ("top", "bottom") : ("left", "right");
            var direction = JsSign(Coord(rail, axis) - Coord(turn, axis));
            var toSide = direction < 0 ? lowSide : highSide;
            var targetCenter = SideAnchor(target, toSide);
            if (direction * (Coord(rail, axis) - Coord(targetCenter, axis)) <= 0) continue;

            var peers = routable.Where(other => other != relationship).Select(other =>
            {
                var points = plan.PathFor(other).Points;
                return (Other: other, Points: points, Segments: SegmentsFor(points));
            }).ToList();
            var oldSegments = SegmentsFor(routed.Points);
            if (!peers.Any(peer => (peer.Other.Str("from") == relationship.Str("to") || peer.Other.Str("to") == relationship.Str("to"))
                && peer.Segments.Any(a => oldSegments.Any(c => Geometry.ProperSegmentIntersection(a.Start, a.End, c.Start, c.End) is not null)))) continue;

            var halfStroke = RelationshipStrokeWidth(relationship) / 2;
            var obstacles = new List<Rect>(current.DomainCaptions);
            var labelsByRelationship = new JsMap<JsonObject, Rect>();
            foreach (var other in routable.Where(other => other["label"].Truthy()))
                labelsByRelationship.Set(other, RelationshipLabelBox(other, plan.ErLabelPoint(other)!.Value));
            Rect? label = labelsByRelationship.Has(relationship) ? labelsByRelationship.Get(relationship) : (Rect?)null;
            obstacles.AddRange(labelsByRelationship.Values);
            foreach (var peer in peers)
            {
                obstacles.Add(CardinalityGlyphBox(peer.Points[0], plan.ConnectionEndpointSide(peer.Other, "source")));
                obstacles.Add(CardinalityGlyphBox(peer.Points[^1], plan.ConnectionEndpointSide(peer.Other, "target")));
            }
            foreach (var peer in peers)
                foreach (var segment in RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(peer.Points, 8)).Segments)
                    obstacles.Add(SegmentBox(segment.Box[0], segment.Box[1], segment.Box[2], segment.Box[3], RelationshipStrokeWidth(peer.Other) / 2));
            obstacles.AddRange(tables.Values.Where(table => table.Id != relationship.Str("from") && table.Id != relationship.Str("to")).Select(table => (Rect)table));
            var clearance = halfStroke + 2;
            const double terminal = MARKER_GLYPH_WIDTH + 8;
            double Position(Rect rect, int along) => along == 0 ? rect.X : rect.Y;
            double Size(Rect rect, int along) => along == 0 ? rect.Width : rect.Height;
            var channels = new List<double> { Coord(rail, axis), Coord(targetCenter, axis) + direction * terminal };
            foreach (var caption in current.DomainCaptions)
                channels.Add(direction < 0 ? Position(caption, axis) - clearance - 1 : Position(caption, axis) + Size(caption, axis) + clearance + 1);
            channels = channels.Where(value => direction * (value - Coord(rail, axis)) >= 0).ToList();
            Js.Sort(channels, (a, b) => direction * (a - b));
            var alongAxis = 1 - axis;
            var firstPort = Position(target, alongAxis) + PORT_INSET;
            var lastPort = Position(target, alongAxis) + Size(target, alongAxis) - PORT_INSET;
            var ports = new List<double> { firstPort, lastPort, Coord(targetCenter, alongAxis) };
            foreach (var caption in current.DomainCaptions)
            {
                ports.Add(Position(caption, alongAxis) - GLYPH_HALF_HEIGHT - 1);
                ports.Add(Position(caption, alongAxis) + Size(caption, alongAxis) + GLYPH_HALF_HEIGHT + 1);
            }
            ports = ports.Where(value => value >= firstPort && value <= lastPort).ToList();
            Js.Sort(ports, (a, b) => Math.Abs(a - Coord(rail, alongAxis)) - Math.Abs(b - Coord(rail, alongAxis)));
            var uniquePorts = new JsSet<double>();
            foreach (var port in ports) uniquePorts.Add(port);
            var uniqueChannels = new JsSet<double>();
            foreach (var channel in channels) uniqueChannels.Add(channel);
            foreach (var port in uniquePorts)
            {
                foreach (var channel in uniqueChannels)
                {
                    static Pt With(Pt point, int coordinateAxis, double value) => coordinateAxis == 0 ? point with { X = value } : point with { Y = value };
                    var end = With(targetCenter, alongAxis, port);
                    if (direction * (channel - Coord(end, axis)) < terminal) continue;
                    var railStart = With(rail, axis, channel);
                    var railEnd = With(end, axis, channel);
                    List<Pt> points = [start, turn, railStart, railEnd, end];
                    var glyph = CardinalityGlyphBox(end, toSide);
                    var ink = RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(points, 8));
                    if (!points.All(point => point.X >= halfStroke && point.X <= current.ViewBox[0] - halfStroke
                            && point.Y >= halfStroke && point.Y <= current.ViewBox[1] - halfStroke)
                        || obstacles.Any(rect => Geometry.RectsOverlap(glyph, rect))
                        || obstacles.Any(rect => RouteCrossings.DrawnPathRectClearance(ink, rect, clearance) < clearance)) continue;
                    if (label is { } labelRect)
                    {
                        double Distance(List<Segment> routeSegments) => JsMin(routeSegments.Select(segment => Geometry.SegmentRectClearance(segment, labelRect)));
                        if (Distance(SegmentsFor(points)) > Distance(oldSegments)) continue;
                    }
                    double? Stretch(List<Pt> route) => Geometry.RouteBudgetMetrics([new RoutedRelation(route)]).MaxStretch;
                    if (StretchGreater(Stretch(points), Stretch(routed.Points))) continue;

                    var shortened = new RoutedPath(Geometry.RoundedPath(points, 8), points);
                    var candidate = plan with
                    {
                        PathFor = other => other == relationship ? shortened : plan.PathFor(other),
                        ConnectionEndpointSide = (other, endpoint) => other == relationship && endpoint == "target"
                            ? toSide : plan.ConnectionEndpointSide(other, endpoint),
                        InferredSides = other => other == relationship ? new Sides(fromSide, toSide) : plan.InferredSides(other),
                    };
                    if (!ProbeAccepts(candidate, current) || !LegendFits(candidate, current)) continue;
                    // Keep the accepted label attached to the departure the bypass retained (the map is shared with `plan`).
                    if (relationship["label"].Truthy()) candidate.ResolvedLabelPoints.Set(relationship, plan.ErLabelPoint(relationship)!.Value);
                    return candidate;
                }
            }
        }
        return plan;
    }

    static CrossingPath RelationshipInk(ErdPlan plan, JsonObject relationship) =>
        RouteCrossings.PrepareCrossingPath(Geometry.RoundedPathSegments(plan.PathFor(relationship).Points, 8));

    static bool HasCrossingAtAlignedPorts(ErdPlan plan, List<JsonObject> routable, JsMap<string, Box> tables)
    {
        var faces = new JsMap<string, List<(JsonObject Relationship, Box Peer)>>();
        foreach (var relationship in routable)
        {
            if (plan.TrunkRunsFor(relationship).Count > 0) continue;
            foreach (var (tableId, peerId, endpoint) in new[] { (relationship.Str("from")!, relationship.Str("to")!, "source"), (relationship.Str("to")!, relationship.Str("from")!, "target") })
            {
                var side = plan.ConnectionEndpointSide(relationship, endpoint);
                var horizontal = IsHorizontalSide(side);
                double Along(Box box) => horizontal ? box.Cy : box.Cx;
                double Depth(Box box) => horizontal ? box.Cx : box.Cy;
                var peer = tables.Get(peerId)!;
                if (Along(peer) == Along(tables.Get(tableId)!)) continue;
                var key = $"{tableId}|{side}|{N(Along(peer))}";
                var occupants = faces.Get(key) ?? [];
                if (occupants.Any(other => Depth(other.Peer) != Depth(peer)
                    && RouteCrossings.VisibleCrossings(RelationshipInk(plan, relationship), RelationshipInk(plan, other.Relationship), 1).Count > 0)) return true;
                occupants.Add((relationship, peer));
                faces.Set(key, occupants);
            }
        }
        return false;
    }

    // The conflicts as a lazy sequence: relationshipGeometryStaysClear stops at the first one. Each item is the
    // `JSON.stringify` of upstream's yielded array (Conflict), the form entityResizeResult compares.
    IEnumerable<string> RelationshipGeometryConflicts(ErdPlan plan, List<JsonObject> routable, ErdScene current, bool rejectCrossings = true)
    {
        var routes = routable.Select((relationship, index) =>
        {
            var points = plan.PathFor(relationship).Points;
            var glyphs = new[]
            {
                (Table: relationship.Str("from"), Rect: (Rect)CardinalityGlyphBox(points[0], plan.ConnectionEndpointSide(relationship, "source"))),
                (Table: relationship.Str("to"), Rect: (Rect)CardinalityGlyphBox(points[^1], plan.ConnectionEndpointSide(relationship, "target"))),
            };
            Rect? label = relationship["label"].Truthy() ? RelationshipLabelBox(relationship, plan.ErLabelPoint(relationship)!.Value) : (Rect?)null;
            return (Index: index, Relationship: relationship, Points: points, Glyphs: glyphs, Ink: RelationshipInk(plan, relationship), Label: label);
        }).ToList();
        var captions = current.DomainCaptions.Select((rect, index) => (Rect: rect, Key: (object?)new object?[] { "caption", index, RectGeometry(null, rect) })).ToList();
        var tables = current.Entities.Values.ToList();
        var tableObstacles = tables.Select(table => (Rect: (Rect)table, Key: (object?)new object?[] { "table", RectGeometry(table) }, table.Id)).ToList();
        var labelObstacles = routes.Where(route => route.Label is not null)
            .Select(route => (route.Index, Rect: route.Label!.Value, Key: (object?)new object?[] { "label", route.Index, RectGeometry(null, route.Label!.Value) })).ToList();
        var canvas = current.ViewBox;
        foreach (var route in routes)
        {
            var halfStroke = RelationshipStrokeWidth(route.Relationship) / 2;
            var peers = routes.Where(peer => peer.Index != route.Index).ToList();
            var foreignTables = tableObstacles.Where(table => table.Id != route.Relationship.Str("from") && table.Id != route.Relationship.Str("to")).ToList();
            if (route.Label is { } label)
            {
                // `rect !== label`: only the route's own label is the same object.
                foreach (var (rect, key) in captions.Concat(tableObstacles.Select(table => (table.Rect, table.Key)))
                    .Concat(labelObstacles.Where(other => other.Index != route.Index).Select(other => (other.Rect, other.Key))))
                    if (Geometry.RectsOverlap(label, rect)) yield return Conflict("label-overlap", route.Index, RectGeometry(null, label), key);
            }
            for (var pointIndex = 0; pointIndex < route.Points.Count; pointIndex++)
            {
                var point = route.Points[pointIndex];
                if (!(point.X >= halfStroke && point.X <= canvas[0] - halfStroke && point.Y >= halfStroke && point.Y <= canvas[1] - halfStroke))
                {
                    var strokeBox = new Rect(point.X - halfStroke, point.Y - halfStroke, halfStroke * 2, halfStroke * 2);
                    yield return Conflict("route-outside-canvas", route.Index, pointIndex, CanvasOverflowList(strokeBox, canvas));
                }
            }
            var clearance = halfStroke + 2;
            foreach (var (rect, key) in captions.Concat(foreignTables.Select(table => (table.Rect, table.Key))))
                if (RouteCrossings.DrawnPathRectClearance(route.Ink, rect, clearance) < clearance) yield return Conflict("route-clearance", route.Index, route.Points, key);
            if (rejectCrossings)
            {
                foreach (var peer in routes.Skip(route.Index + 1))
                    if (RouteCrossings.VisibleCrossings(route.Ink, peer.Ink, 1).Count > 0) yield return Conflict("route-crossing", route.Index, route.Points, peer.Index, peer.Points);
            }
            foreach (var (table, rect) in route.Glyphs)
            {
                // A caption or label rect has no id, so only the glyph's own table is skipped.
                foreach (var (obstacle, key) in captions.Concat(labelObstacles.Select(other => (other.Rect, other.Key))))
                    if (Geometry.RectsOverlap(rect, obstacle)) yield return Conflict("glyph-overlap", route.Index, table, RectGeometry(null, rect), key);
                foreach (var obstacle in tableObstacles)
                    if (obstacle.Id != table && Geometry.RectsOverlap(rect, obstacle.Rect)) yield return Conflict("glyph-overlap", route.Index, table, RectGeometry(null, rect), obstacle.Key);
                foreach (var peer in peers)
                {
                    foreach (var glyph in peer.Glyphs)
                        if (Geometry.RectsOverlap(rect, glyph.Rect))
                            yield return Conflict("glyph-pair-overlap", route.Index, table, RectGeometry(null, rect), peer.Index, glyph.Table, RectGeometry(null, glyph.Rect));
                    var peerHalfStroke = RelationshipStrokeWidth(peer.Relationship) / 2;
                    if (RouteCrossings.DrawnPathRectClearance(peer.Ink, rect, peerHalfStroke) < peerHalfStroke)
                        yield return Conflict("route-glyph-overlap", route.Index, table, RectGeometry(null, rect), peer.Index, peer.Points);
                }
            }
        }
    }

    ErdPlan SelectDepthOrder(ErdPlan baseline, ErdScene current)
    {
        if (!autoGridGeometry || relationships.Any(relationship =>
            new[] { "fromSide", "toSide", "labelDx", "labelDy", "labelSegment" }.Any(relationship.ContainsKey))) return baseline;
        var routable = Routable();
        if (!HasCrossingAtAlignedPorts(baseline, routable, current.Entities)) return baseline;
        var candidate = SelectRelationshipPlan(current, GridCrossings.DepthOrderedPorts(current.Entities));
        if (candidate.CollapsedRoutes.Count > 0) return baseline;
        var before = Budget(baseline, routable);
        var after = Budget(candidate, routable);
        if (after.MaxBends > before.MaxBends || after.RoutesOverSuggestedBends > before.RoutesOverSuggestedBends
            || StretchGreater(after.MaxStretch, before.MaxStretch) || after.RoutesOverSuggestedStretch > before.RoutesOverSuggestedStretch
            || RelationshipGeometryConflicts(candidate, routable, current).Any()
            || !ProbeAccepts(candidate, current)
            || !LegendFits(candidate, current)) return baseline;
        return candidate;
    }

    // A branch whose last parallel run ends at a table face. `Path` runs towards that face.
    sealed record Approach(JsonObject Relation, List<Pt> Path, double Lane, TrunkGroup? Trunk, Func<double, JsonObject, List<Pt>?> Move);

    // Work on the chosen layout only: fixing an early grid can otherwise prevent the placement search from finding a much
    // straighter one.
    ErdPlan SeparateCrossedBranches(ErdPlan plan, ErdScene current)
    {
        if (relationships.Count > 36 || !relationships.All(RenderableRelationship)) return plan;
        var paths = new JsMap<JsonObject, RoutedPath>();
        var faces = new JsMap<string, List<Approach>>();
        RoutedPath PathFor(JsonObject edge) => paths.Get(edge) ?? plan.PathFor(edge);
        void SetPath(JsonObject edge, List<Pt> points) => paths.Set(edge, new(Geometry.RoundedPath(points, 8), points));

        foreach (var relation in relationships)
        {
            var points = plan.PathFor(relation).Points;
            if (points.Count < 4) continue;
            foreach (var end in new[] { "source", "target" })
            {
                var side = plan.ConnectionEndpointSide(relation, end);
                var id = relation.Str(end == "source" ? "from" : "to");
                var key = $"{id}:{side}";
                var axis = IsHorizontalSide(side) ? 0 : 1;
                var path = end == "source" ? points.AsEnumerable().Reverse().ToList() : points;
                var lane = Coord(path[^2], axis);
                if (Coord(path[^3], axis) != lane) continue;
                var trunk = plan.TrunkAssignments.Get(relation);
                var peers = faces.Get(key) ?? [];

                // Keep the exact ports, directions and length. Only the final parallel run moves, leaving full room for both
                // cardinality glyphs.
                List<Pt>? Move(double offset, JsonObject partner)
                {
                    if (offset == lane) return points;
                    foreach (var adjacent in new[] { path[^4], path[^1] })
                    {
                        var distance = offset - Coord(adjacent, axis);
                        if ((lane - Coord(adjacent, axis)) * distance <= 0 || Math.Abs(distance) < MARKER_GLYPH_WIDTH) return null;
                    }
                    var next = path.ToList();
                    foreach (var i in new[] { next.Count - 3, next.Count - 2 }) next[i] = axis == 0 ? next[i] with { X = offset } : next[i] with { Y = offset };
                    // An occupied lane may carry several branches. Never lay a different stroke over it even when the two no
                    // longer cross.
                    List<Pt> run = [next[^3], next[^2]];
                    if (relationships.Any(other => other != relation && other != partner
                        && !(trunk is not null && trunk.Coordinate == offset && plan.TrunkAssignments.Get(other) == trunk)
                        && RoutingGeometry.CloseParallelRuns(run, PathFor(other).Points, LANE_STEP).Any())) return null;
                    if (end == "source") next.Reverse();
                    return next;
                }
                foreach (var peer in peers)
                {
                    if (relation == peer.Relation || lane == peer.Lane || paths.Has(relation) || paths.Has(peer.Relation)) continue;
                    var (a, b) = (SegmentsFor(path[^4..]), SegmentsFor(peer.Path[^4..]));
                    if (!a.Any(p => b.Any(q => Geometry.ProperSegmentIntersection(p.Start, p.End, q.Start, q.End) is not null))) continue;
                    var shared = trunk is not null && peer.Trunk == trunk && trunk.Entity.Id == id && trunk.Side == side;
                    // Rejoin a shared trunk after a bypass. Otherwise try nesting the two lanes, or move just one branch past
                    // the occupied lane.
                    var step = JsSign(peer.Lane - lane) * LANE_STEP;
                    (double Here, double There)[] slots = shared ? [(trunk!.Coordinate!.Value, trunk.Coordinate.Value)]
                        : [(peer.Lane, lane), (peer.Lane + step, peer.Lane), (lane, lane - step)];
                    foreach (var (here, there) in slots)
                    {
                        var left = Move(here, peer.Relation);
                        var right = peer.Move(there, relation);
                        if (left is null || right is null) continue;
                        SetPath(relation, left);
                        SetPath(peer.Relation, right);
                        break;
                    }
                }
                peers.Add(new(relation, path, lane, trunk, Move));
                faces.Set(key, peers);
            }
        }
        if (paths.Count == 0) return plan;
        var candidate = FinishPlan(current, PathFor, plan.InferredSides, plan.ConnectionEndpointSide, plan.TrunkAssignments);
        return PlanFits(candidate, current, rejectCrossings: true) ? candidate : plan;
    }

    // A long domain name can cover the top port of the first table. Shift both ends of an aligned link together to keep it
    // straight.
    void ClearFanCaptions(ErdScene current, JsMap<JsonObject, SpreadPorts> ports, Func<JsonObject, Sides> inferredSides)
    {
        foreach (var edge in relationships)
        {
            var (fromSide, toSide) = inferredSides(edge);
            if (fromSide != "top" && toSide != "top") continue;
            var atSource = fromSide == "top";
            var table = current.Entities.Get(edge.Str(atSource ? "from" : "to")!)!;
            var index = current.DomainGroups.FindIndex(group => group.Tag == table.Source.Str("tag"));
            if (index < 0) continue;
            var caption = current.DomainCaptions[index];
            if (caption.Y + caption.Height < table.Y - MARKER_GLYPH_WIDTH) continue;
            var x = caption.X + caption.Width + GLYPH_HALF_HEIGHT + 2;
            var known = ports.Get(edge);
            if (x <= ((atSource ? known?.From : known?.To)?.X ?? table.Cx) || x > table.X + table.Width - PORT_INSET) continue;
            Pt here = new(x, table.Y);
            var there = atSource ? known?.To : known?.From;
            var peer = current.Entities.Get(edge.Str(atSource ? "to" : "from")!)!;
            if ((atSource ? toSide : fromSide) == "bottom" && ColOf(peer, "col") == ColOf(table, "col")
                && x >= peer.X + PORT_INSET && x <= peer.X + peer.Width - PORT_INSET) there = new Pt(x, peer.Y + peer.Height);
            ports.Set(edge, atSource ? new SpreadPorts { From = here, To = there } : new SpreadPorts { From = there, To = here });
        }
    }

    bool PlanFits(ErdPlan candidate, ErdScene current, bool rejectCrossings) =>
        !RelationshipGeometryConflicts(candidate, relationships, current, rejectCrossings).Any()
        && ProbeAccepts(candidate, current) && LegendFits(candidate, current);

    ErdPlan BuildRelationshipPlan(ErdScene current, JsMap<JsonObject, Sides>? fanSides = null)
    {
        if (fanSides is not null)
            return PlanRelationships(current, portOrderFor: GridCrossings.DepthOrderedPorts(current.Entities), reservedSides: fanSides, fanned: true);
        var plan = SelectRelationshipPlan(current);
        if (plan.CollapsedRoutes.Count > 0) return plan;
        var baseline = ShortenCrossingApproach(SelectDepthOrder(plan, current), current);
        if (!autoGridGeometry || !relationships.All(RenderableRelationship)
            || !GridCrossings.CanReplanGridRoutes(relationships, current.Entities)) return baseline;

        var (width, height) = (current.ViewBox[0], current.ViewBox[1]);
        ErdScene? CanvasFor(ErdPlan candidate)
        {
            var right = Js.MaxOf(relationships.SelectMany(edge => candidate.PathFor(edge).Points.Select(point => point.X + RelationshipStrokeWidth(edge) / 2)));
            if (right <= width) return current;
            // The rightmost branch can need another lane outside the margin.
            var nextWidth = Math.Ceiling(right + 8);
            return nextWidth <= width + 3 * LANE_STEP ? current with { ViewBox = [nextWidth, height] } : null;
        }
        bool SpreadFits(ErdPlan candidate, ErdScene? trial, bool rejectCrossings) =>
            trial is not null && !BranchLanes.HasAmbiguousRuns(candidate.PathFor, relationships, MarkerStyleOf)
            && (!showcaseQuality || DesktopReadability.MeetsDesktopReadabilityFloor(trial.ViewBox[0], trial.ViewBox[1],
                MinimumErSourceTextPx(trial.Entities, trial.DomainGroups), READER_MINIMUM_TEXT_PX))
            && PlanFits(candidate, trial, rejectCrossings);
        ErdPlan Nest(ErdPlan candidate) =>
            BranchLanes.NestBranchLanes(new(candidate.PathFor, candidate.ConnectionEndpointSide, candidate.InferredSides), relationships,
                MarkerStyleOf, MARKER_GLYPH_WIDTH, LANE_STEP) is { } branches
                ? FinishPlan(current, branches.PathFor, branches.InferredSides, branches.ConnectionEndpointSide, candidate.TrunkAssignments) : candidate;
        OuterRoutes? outer = null;
        var selected = GridCrossings.ResolveGridCrossings(baseline, relationships, current.Entities,
            pointsFor: (candidate, edge) => candidate.PathFor(edge).Points,
            accepts: (candidate, spread) => spread ? SpreadFits(candidate, CanvasFor(candidate), false) : PlanFits(candidate, current, false),
            replan: sides => PlanRelationships(current, reservedSides: sides),
            retry: sides =>
            {
                // Keep unrelated outer routes clear of intervening domain titles.
                outer ??= OuterRowRoutes(current, null);
                var clash = sides.Keys.Any(outer.ReservedPorts.Has);
                return Nest(PlanRelationships(current, clash ? null : outer, reservedSides: sides, spread: true));
            });
        // A passing plan can still cross at a shared table or obscure a dash. A final branch-only change must clear every
        // crossing in the scene.
        var nested = Nest(selected);
        if (!ReferenceEquals(nested, selected))
        {
            var trial = CanvasFor(nested);
            if (SpreadFits(nested, trial, true))
            {
                current.ViewBox[0] = trial!.ViewBox[0];
                return nested;
            }
        }
        if (!ReferenceEquals(selected, baseline)) current.ViewBox[0] = CanvasFor(selected)!.ViewBox[0];
        return selected;
    }
}
