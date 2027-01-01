using System.Text.Json.Nodes;
using static Archify.Net.WorkflowModel;

namespace Archify.Net;

// workflow-compiler.mjs clusters L (canvas measurement) and N (receipt and driver), and M, workflow-svg.mjs (SVG emit).
internal sealed partial class WorkflowCompilation
{
    internal sealed record ContentBounds(double Left, double Top, double Right, double Bottom, List<string> Contributors);

    // ---------------------------------------------------------------- L
    // measuredContentBounds. `fitOccupiedRanks` measures from the lane's left edge and, without a legend, from the last lane's
    // bottom. The automatic grid includes the measured legend boxes below, so it reserves the outer margin once.
    ContentBounds MeasuredContentBounds(bool fitOccupiedRanks = false)
    {
        var left = layout.LaneX;
        double top = 27;
        var right = fitOccupiedRanks ? layout.LaneX : layout.LaneX + layout.LaneW;
        var bottom = layout.AutomaticSpacing || (fitOccupiedRanks && workflowLegendEntries.Count == 0) ? lanes.LastLaneBottom() + 18 : lanes.LegendY() + 18;
        // `owners` keeps its insertion order (left, top, right, bottom) for the contributor list.
        var owners = new JsMap<string, string>();
        owners.Set("left", "workflow lanes");
        owners.Set("top", (workflow.Phases?.Count ?? 0) > 0 ? "phase header band" : "workflow top padding");
        owners.Set("right", "workflow lanes");
        owners.Set("bottom", workflowLegendEntries.Count > 0 ? "legend" : "workflow lanes and bottom padding");
        void IncludePoint(Pt point, string contributor)
        {
            if (point.X < left) { left = point.X; owners.Set("left", contributor); }
            if (point.Y < top) { top = point.Y; owners.Set("top", contributor); }
            if (point.X > right) { right = point.X; owners.Set("right", contributor); }
            if (point.Y > bottom) { bottom = point.Y; owners.Set("bottom", contributor); }
        }
        void IncludeRect(Rect rect, string contributor)
        {
            IncludePoint(new(rect.X, rect.Y), contributor);
            IncludePoint(new(rect.X + rect.Width, rect.Y + rect.Height), contributor);
        }

        foreach (var node in nodes.Values) IncludeRect(node, $"node {node.Id}");
        for (var index = 0; index < workflow.Edges.Count; index++)
        {
            var edge = workflow.Edges[index];
            if (!Has(edge.Str("from")) || !Has(edge.Str("to"))) continue;
            var routed = pathCache.Get(edge)!;
            var name = edge["id"].Truthy() ? Js.PrimitiveString(edge["id"]) : N(index);
            foreach (var point in routed.Points) IncludePoint(point, $"edge {name}");
            if (labelRectCache.Get(routed) is { } label) IncludeRect(label, $"edge {name} label mask");
        }
        foreach (var phase in workflow.Phases ?? [])
        {
            if (!ValidSpan(phase, layout.ColXs.Length)) continue;
            var span = PhaseSpan(phase);
            IncludeRect(new(span.X, span.Y ?? 27, span.Width, 16), $"phase {Tpl(phase, "id")}");
        }
        foreach (var group in workflow.Groups ?? [])
        {
            if (!lanes.LaneIndex.Has(IdKey(group["lane"])) || !ValidSpan(group, layout.ColXs.Length)) continue;
            var span = GroupSpan(group);
            var frameY = GroupTop(group, span);
            IncludeRect(new(span.X, frameY, span.Width, span.Height ?? GroupFrameHeight(group)), $"group {Tpl(group, "id")}");
            if (V2) IncludeRect(GroupCaptionBox(group, span, frameY + GroupLabelBaselineOffset), $"group {Tpl(group, "id")} label");
        }
        if (workflowLegendEntries.Count > 0)
        {
            foreach (var (kind, rect) in WorkflowLegendRects()) IncludeRect(rect, $"legend {kind}");
        }
        var contributors = new JsSet<string>();
        foreach (var owner in owners.Values) contributors.Add(owner);
        foreach (var contributor in layout.WidthContributors ?? []) contributors.Add(contributor);
        foreach (var contributor in layout.HeightContributors ?? []) contributors.Add(contributor);
        return new(left, top, right, bottom, [.. contributors]);
    }

    // canFitOccupiedRanks (workflow-compiler.mjs:733-741)
    bool CanFitOccupiedRanks()
    {
        if (layout.GridCenters is not null || workflow.SchemaVersion != 2 || workflow.Lanes.Count < 2 || WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)
            || HasVerticalStack(workflow)) return false;
        double lastRank = layout.ColXs.Length - 1;
        // ponytail: `new Set(nodes.map(col))`; the schema makes every col an integer, so an absent col (undefined) is not kept apart from NaN.
        var occupiedRanks = new JsSet<double>();
        foreach (var node in workflow.Nodes) occupiedRanks.Add(WorkflowModel.Col(node));
        return occupiedRanks.Count > 1 && !occupiedRanks.Has(lastRank)
            && (workflow.Phases ?? []).All(phase => phase.Num("toCol") < lastRank)
            && (workflow.Groups ?? []).All(group => group.Num("toCol") < lastRank);
    }

    // measuredPlanFootprint (workflow-compiler.mjs:743-766)
    (ContentBounds Bounds, double[] RequiredViewBox, double? LaneWidth) MeasuredPlanFootprint()
    {
        if (CanFitOccupiedRanks())
        {
            // Route within the full rank plan first. A route using the outer right
            // corridor already reaches past the frame and prevents it from shrinking.
            var fitted = MeasuredContentBounds(true);
            var laneWidth = Math.Ceiling(Math.Max(layout.LaneLabelWidth ?? double.NaN, fitted.Right - layout.LaneX + 8));
            if (laneWidth < layout.LaneW)
            {
                fitted = fitted with { Right = layout.LaneX + laneWidth };
                return (fitted, [fitted.Right + 16, Math.Ceiling(fitted.Bottom + 18)], laneWidth);
            }
        }
        var bounds = MeasuredContentBounds();
        return (bounds, [
            Math.Max(minimumCanvasWidth, Math.Ceiling(bounds.Right + 16)),
            Math.Max(lanes.AutoHeight, Math.Ceiling(bounds.Bottom + 18)),
        ], null);
    }

    void FinalizeReadableViewBox()
    {
        if (workflow.SchemaVersion != 2)
        {
            requiredViewBox = [.. viewBox];
            return;
        }
        FitFooterToTracks();
        var (bounds, required, fittedLaneWidth) = MeasuredPlanFootprint();
        requiredViewBox = required;
        var outsideOrigin = bounds.Left < 0 || bounds.Top < 0;
        // The solver-budget-exhausted arm was not found at v3.3.5: automatic and preset candidates must pass RouteFitsCanvasOrigin on
        // points and label rect, |yOffset| grows the lanes, phases sit at y=27. Not proven.
        if (outsideOrigin)
        {
            var hasAbsolutePins = HasAbsoluteWorkflowPins(workflow);
            var message = $"Workflow geometry extends above or left of the viewBox origin ({N(Js.Round(bounds.Left))}, {N(Js.Round(bounds.Top))}).";
            throw ctx.Diagnostics.ThrowDiagnosticError(message, [new Diagnostic(
                hasAbsolutePins ? "workflow/explicit-pin-conflict"
                    : layoutFeedback.Rescue ? "composition/label-canvas-containment" : "workflow/solver-budget-exhausted", Severity.Error, message,
                new JsonObject { ["diagramType"] = "workflow", ["path"] = "/meta/viewBox" },
                ViewBoxEvidence(bounds), [], null)]);
        }
        if (!workflow.Meta["viewBox"].Truthy())
        {
            renderedLaneWidth = fittedLaneWidth ?? layout.LaneW;
            viewBox = [.. requiredViewBox];
            return;
        }
        var tooNarrow = viewBox[0] < requiredViewBox[0];
        var tooShort = viewBox[1] < requiredViewBox[1];
        if (!tooNarrow && !tooShort) return;
        var capacity = $"Workflow viewBox {N(viewBox[0])}×{N(viewBox[1])} cannot contain the readable-v2 layout; minimum {N(requiredViewBox[0])}×{N(requiredViewBox[1])}.";
        var supportedFixes = new List<string>();
        if (AcceptsFix(document => document.Meta["viewBox"] = new JsonArray(requiredViewBox[0], requiredViewBox[1])))
            supportedFixes.Add($"set meta.viewBox to at least [{N(requiredViewBox[0])}, {N(requiredViewBox[1])}]");
        if (AcceptsFix(document => document.Meta.Remove("viewBox")))
            supportedFixes.Add("omit meta.viewBox so the compiler can use its measured intrinsic canvas");
        throw ctx.Diagnostics.ThrowDiagnosticError(capacity, [new Diagnostic("workflow/viewbox-capacity", Severity.Error, capacity,
            new JsonObject { ["diagramType"] = "workflow", ["path"] = "/meta/viewBox" }, ViewBoxEvidence(bounds), supportedFixes, null)]);
    }

    // A bottom bypass can miss every individual swatch while sharing
    // the legend row. Reserve the whole row below the settled tracks.
    void FitFooterToTracks()
    {
        if (ParallelTracks) layout.ReturnGap = 0;
        if (!(workflow.Auto || ParallelTracks || layout.Craft) || !(layout.InsetBottomTracks || workflowLegendEntries.Count > 0)) return;
        var bottom = lanes.LastLaneBottom();
        var lowest = bottom;
        var needsFooter = false;
        foreach (var (edge, path) in pathCache.Entries)
        {
            var extent = labelRectCache.Get(path) is { } label ? label.Y + label.Height : bottom;
            foreach (var point in path.Points) extent = Math.Max(extent, point.Y);
            // An outside return fan can use the legend gap on its own. If
            // a drop also needs the footer, enclose all tracks together.
            if (extent > bottom && InsetBottomTrack(edge)) needsFooter = true;
            lowest = Math.Max(lowest, extent);
        }
        // Grow only the footer, including any inset dashed outline. The
        // card centers and all routed ports stay fixed.
        var legend = WorkflowLegendRects();
        if (needsFooter)
        {
            var last = workflow.Lanes.Count - 1;
            var extra = Math.Ceiling(lowest + WorkflowLaneInset(workflow.Lanes[last]) - bottom);
            layout.LaneHeights![last] += extra;
            layout.GroupFooterHeights![last] += extra;
        }
        else if (legend.Count > 0 && lowest > bottom)
        {
            var ruleTop = layout.Craft ? lanes.LegendY() - 28 : legend[0].Rect.Y;
            double gap = layout.Craft ? 12 : HardRouteRhythm.Interior;
            layout.ReturnGap += Math.Max(0, Math.Ceiling(lowest + gap - ruleTop));
        }
    }

    JsonObject ViewBoxEvidence(ContentBounds bounds) => new()
    {
        ["actualViewBox"] = new JsonArray([.. viewBox.Select(v => (JsonNode?)v)]),
        ["requiredViewBox"] = new JsonArray([.. requiredViewBox.Select(v => (JsonNode?)v)]),
        ["contentBounds"] = new JsonArray(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
        ["contributors"] = new JsonArray([.. bounds.Contributors.Select(c => (JsonNode?)c)]),
    };

    // ---------------------------------------------------------------- M
    // The frames take the rendered (occupied-rank) width; the frame and obstacle checks keep layout.LaneW.
    string RenderLane(JsonObject lane, int index)
    {
        var (laneX, renderedWidth) = layout.ColumnFrames is not null ? ColumnFrame(lane) : (layout.LaneX, renderedLaneWidth);
        var y = lanes.LaneTop(lane["id"]);
        var height = lanes.LaneHeight(index);
        var isException = lane.Str("variant") == "exception";
        var headerText = LaneHeaderText(lane, index);
        var changeAttrs = ChangeMarks.ChangeFrameAttrs(changeReview, WorkflowScene.LaneFrame(workflow, lane));
        var laneRect = new Rect(laneX, y, renderedWidth, height);
        string Badge(double x, double baseline, double fontSize)
        {
            var position = ChangeMarks.FrameChangeBadgePos(ChangeMarks.FrameTitleBox(x, baseline, fontSize, headerText),
                maxRight: laneRect.X + laneRect.Width - 8, fallback: ChangeMarks.NodeChangeBadgePos(laneRect, rx: 10));
            var badge = ChangeMarks.RenderChangeBadge(lane, position.X, position.Y);
            return badge.Length > 0 ? $"\n        {badge}" : "";
        }
        var bounds = $"x=\"{N(laneX)}\" y=\"{N(y)}\" width=\"{N(renderedWidth)}\" height=\"{N(height)}\" rx=\"10\"";
        if (layout.Craft)
        {
            var laneClass = isException ? "c-lane c-lane-exception" : "c-lane";
            var pillClass = isException ? "wf-lane-pill wf-lane-pill-exception" : "wf-lane-pill";
            var titleClass = isException ? "t-security wf-lane-title-exception" : "t-heading wf-lane-title";
            var (pillX, pillY) = (laneX + 10, y + 6);
            var (titleX, titleY) = (pillX + CraftLaneTitleInset, pillY + 14);
            return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"lane\" data-composition-frame-id=\"lane-{N(index)}\"{(isException ? " data-lane-variant=\"exception\"" : "")}{changeAttrs} {bounds} class=\"{laneClass}\" stroke-width=\"1\"/>\n"
                + $"        <rect x=\"{N(pillX)}\" y=\"{N(pillY)}\" width=\"{N(LaneHeaderWidth(lane, index, true))}\" height=\"20\" rx=\"6\" class=\"{pillClass}\"/>\n"
                + $"        <text{changeAttrs} x=\"{N(titleX)}\" y=\"{N(titleY)}\" class=\"{titleClass}\" font-size=\"{N(CraftLaneTitleFont)}\" font-weight=\"650\">{Utils.Esc(headerText)}</text>{Badge(titleX, titleY, CraftLaneTitleFont)}";
        }
        var exception = "";
        if (isException)
        {
            var inner = ExceptionLaneBounds(laneX, y, renderedWidth, height);
            exception = $"\n        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"exception-lane\" data-composition-frame-id=\"lane-{N(index)}-exception\" x=\"{N(inner.X)}\" y=\"{N(inner.Y)}\" width=\"{N(inner.Width)}\" height=\"{N(inner.Height)}\" rx=\"8\" class=\"c-security-group\" stroke-width=\"1\"/>";
        }
        return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"lane\" data-composition-frame-id=\"lane-{N(index)}\"{changeAttrs} {bounds} class=\"c-lane\" stroke-width=\"1\"/>{exception}\n"
            + $"        <text{changeAttrs} x=\"{N(laneX + 14)}\" y=\"{N(y + 22)}\" class=\"{(isException ? "t-security" : "t-heading")}\" font-size=\"10\" font-weight=\"600\">{Utils.Esc(headerText)}</text>{Badge(laneX + 14, y + 22, 10)}";
    }

    static (string Path, string Marker) ArrowClass(string? variant) =>
        Geometry.ArrowClassMap.TryGetValue(Truthy(variant) ? variant! : "default", out var entry) ? entry : Geometry.ArrowClassMap["default"];

    // The painted phase title is the chip. The rule is the hairline under it.
    // Clearance uses these boxes, not the full column span reserved while routing.
    (double X1, double X2, double Cx, SceneObstacle Chip, SceneObstacle Rule) PhasePaint(JsonObject phase)
    {
        var span = PhaseSpan(phase);
        var labelW = Math.Min(span.Width - 12, WorkflowLabelWidth(phase.Str("label")) + 10);
        var (x1, x2, y) = (span.X + 8, span.X + span.Width - 8, span.Y ?? 27);
        return (x1, x2, span.Cx, new("phase-header", phase["id"], span.Cx - labelW / 2, y, labelW, 16), new("phase-rule", phase["id"], x1, y + 7.5, x2 - x1, 1));
    }

    string RenderPhase(JsonObject phase)
    {
        var (x1, x2, cx, chip, _) = PhasePaint(phase);
        var accent = Geometry.VariantAccent(phase.Str("variant"));
        var (lineClass, _) = ArrowClass(phase.Str("variant"));
        // A hairline spans the phase's columns; only the label is masked, so the span itself stays visible.
        return $"        <path d=\"M {N(x1)} {N(chip.Y + 8)} H {N(x2)}\" class=\"{lineClass} phase-rule\" stroke-width=\"1\" stroke-linecap=\"round\" fill=\"none\"/>\n"
            + $"        <rect x=\"{N(chip.X)}\" y=\"{N(chip.Y)}\" width=\"{N(chip.Width)}\" height=\"{N(chip.Height)}\" rx=\"8\" class=\"c-mask phase-chip\"/>\n"
            + $"        <text x=\"{N(cx)}\" y=\"{N(chip.Y + 11.5)}\" class=\"{accent}\" font-size=\"8\" font-weight=\"600\" text-anchor=\"middle\" letter-spacing=\".04em\">{Utils.Esc(phase.Str("label"))}</text>";
    }

    string RenderGroup(JsonObject group, int index, IReadOnlyList<Rect> captions)
    {
        var span = GroupSpan(group);
        var y = GroupTop(group, span);
        var height = span.Height ?? GroupFrameHeight(group);
        var cls = group.Str("variant") == "security" ? "c-security-group" : "c-lane";
        var textClass = Geometry.VariantAccent(group.Str("variant"));
        var labelX = captions[index].X;
        var labelY = captions[index].Y + GroupLabelMaskAscent;
        var changeAttrs = ChangeMarks.ChangeFrameAttrs(changeReview, WorkflowScene.GroupFrame(workflow, group));
        var badgePos = ChangeMarks.FrameChangeBadgePos(ChangeMarks.FrameTitleBox(labelX, labelY, 7, group.Str("label")),
            maxRight: span.X + span.Width - 6, fallback: ChangeMarks.NodeChangeBadgePos(new Rect(span.X, y, span.Width, height), rx: 9));
        var badge = ChangeMarks.RenderChangeBadge(group, badgePos.X, badgePos.Y);
        return $"        <rect data-graph-role=\"structural-frame\" data-composition-frame-kind=\"group\" data-composition-frame-id=\"group-{N(index)}\"{changeAttrs} x=\"{N(span.X)}\" y=\"{N(y)}\" width=\"{N(span.Width)}\" height=\"{N(height)}\" rx=\"9\" class=\"{cls}\" stroke-width=\"1\"/>\n"
            + $"        <text{changeAttrs} x=\"{N(labelX)}\" y=\"{N(labelY)}\" class=\"{textClass}\" font-size=\"7\" font-weight=\"600\">{Utils.Esc(group.Str("label"))}</text>{(badge.Length > 0 ? $"\n        {badge}" : "")}";
    }

    // Fixed v1 frames can start underneath a card or an existing connector.
    // Try free space in the lane header without moving the card or its routes.
    List<Rect> LayoutGroupCaptions()
    {
        var placed = new List<Rect>();
        bool Obstructed(Rect box) => nodes.Values.Any(node => Geometry.RectsOverlap(box, node, 2)) || workflow.Edges.Select((edge, i) =>
            (LabelRectFor(edge, i) is { } label && Geometry.RectsOverlap(box, label, 3))
                || Geometry.PolylineSegments(PathFor(edge).Points).Any(segment => Geometry.SegmentRectClearanceWithin(segment, box, 6) < 6)).Any(hit => hit);
        Rect Caption(JsonObject group)
        {
            var span = GroupSpan(group);
            var original = GroupCaptionBox(group, span, GroupTop(group, span) + (V2 ? GroupLabelBaselineOffset : 14));
            if (V2 || !Obstructed(original)) return original;
            var baseline = lanes.LaneTop(group["lane"]) + 22;
            var lane = workflow.Lanes.First(candidate => StrictEquals(candidate["id"], group["lane"]));
            var title = ChangeMarks.FrameTitleBox(layout.LaneX + 14, baseline, 10, $"00 / {Tpl(lane, "label")}");
            title = title with { Width = title.Width + ChangeMarks.ChangeFrameBadgeWidth(lane) };
            var width = original.Width + ChangeMarks.ChangeFrameBadgeWidth(group);
            if (width + 2 * GroupLabelInset > span.Width) return original;
            foreach (var x in (double[])[span.Cx - width / 2, span.X + span.Width - width - GroupLabelInset, original.X])
            {
                var candidate = GroupCaptionBox(group, span, baseline, x) with { Width = width };
                if (!Geometry.RectsOverlap(candidate, title, 6) && !placed.Any(other => Geometry.RectsOverlap(candidate, other, 6)) && !Obstructed(candidate)) return candidate;
            }
            return original;
        }
        foreach (var group in workflow.Groups ?? []) placed.Add(Caption(group));
        return placed;
    }

    // groupCaptionAdvisories: node cards are painted after group captions, so a caption they cover is a warning on the receipt.
    List<Diagnostic> GroupCaptionAdvisories(IReadOnlyList<Rect> captions)
    {
        var groups = qualityResolvedWorkflow.Groups ?? [];
        if (groups.Count == 0) return [];
        var nodeIndexes = new JsMap<string, int>();
        for (var index = 0; index < qualityResolvedWorkflow.Nodes.Count; index++) nodeIndexes.Set(IdKey(qualityResolvedWorkflow.Nodes[index]["id"]), index);
        var advisories = new List<Diagnostic>();
        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            // The captions follow the canonical group order, the advisories the authored one.
            var caption = captions[workflow.Groups!.FindIndex(candidate => ReferenceEquals(candidate, group))];
            var obscuringNodes = new List<JsonObject>();
            var ids = new List<string>();
            foreach (var node in nodes.Values)
            {
                var overlapWidth = Math.Min(caption.X + caption.Width, node.X + node.Width) - Math.Max(caption.X, node.X);
                var overlapHeight = Math.Min(caption.Y + caption.Height, node.Y + node.Height) - Math.Max(caption.Y, node.Y);
                if (!(overlapWidth > 2 && overlapHeight > 2)) continue;
                var key = IdKey(node.Source["id"]);
                obscuringNodes.Add(new JsonObject
                {
                    ["id"] = node.Source["id"]?.DeepClone(),
                    ["path"] = $"/nodes/{(nodeIndexes.Has(key) ? N(nodeIndexes.Get(key)) : "undefined")}",
                    ["overlapWidth"] = overlapWidth, ["overlapHeight"] = overlapHeight,
                });
                ids.Add(Js.Stringify(node.Source["id"]));
            }
            if (obscuringNodes.Count == 0) continue;
            advisories.Add(new("workflow/group-caption-obscured", Severity.Warning,
                $"Workflow group \"{Tpl(group, "id")}\" caption \"{Tpl(group, "label")}\" may be obscured by node cards: {string.Join(", ", ids)}.",
                new JsonObject { ["diagramType"] = "workflow", ["path"] = $"/groups/{N(index)}", ["group"] = group["id"]?.DeepClone(), ["label"] = group["label"]?.DeepClone() },
                new JsonObject
                {
                    ["caption"] = new JsonObject { ["x"] = caption.X, ["y"] = caption.Y, ["width"] = caption.Width, ["height"] = caption.Height },
                    ["obscuringNodes"] = new JsonArray([.. obscuringNodes]),
                    ["coordinateUnit"] = "svg",
                },
                ["If the group and its steps allow it, shift the group's fromCol/toCol or adjust lane or column placement so the caption clears the node cards."],
                null));
        }
        return advisories;
    }

    // Automatic showcase canvases stop sublabel shrinking at the desktop floor.
    // Standard and authored canvases retain the established text-fitting contract;
    // the preferred font remains the maximum supported by the fixed text rows.
    double ReadableSublabelMinimum()
    {
        var minimum = WorkflowScene.NodeFonts(layout).SublabelMinimum;
        if (workflow.SchemaVersion != 2 || resolvedQualityProfile != "showcase" || workflow.Meta["viewBox"].Truthy()) return minimum;
        return Math.Max(minimum, Math.Ceiling(DesktopReadability.MinimumReadableSourceTextPx(viewBox[0]) * 10) / 10);
    }

    void ValidateReadableNodeText()
    {
        var diagnostics = new List<Diagnostic>();
        var minimum = ReadableSublabelMinimum();
        var preferred = WorkflowScene.NodeFonts(layout).SublabelPreferred;
        var maximumCanvasWidth = layout.Craft
            ? Math.Floor(DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * preferred / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX) : WorkflowCards.SublabelCanvasLimit;
        foreach (var node in nodes.Values)
        {
            var sublabel = node.Source.Str("sublabel");
            if (!node.Source["sublabel"].Truthy()) continue;
            var fontBudgetExceeded = minimum > preferred;
            var minimumW = Js.MaxOf(WorkflowScene.TextLines(node.Card?.Layout.Rows.Sublabel, sublabel).Select(line => TextFit.MinimumNodeTextWidth(line, minimum)));
            if (!fontBudgetExceeded && minimumW <= TextFit.AvailableNodeTextWidth(node.Width)) continue;
            var message = fontBudgetExceeded
                ? $"Sublabel \"{sublabel}\" needs a {N(minimum)}px minimum that stays readable on this {N(viewBox[0])}px canvas, above the supported {N(preferred)}px text row — compact the column spacing or node widths so the canvas is at most {N(maximumCanvasWidth)}px wide; preserve the sublabel's role or protocol."
                : $"Sublabel \"{sublabel}\" needs ~{N(Math.Ceiling(minimumW))}px at the {N(minimum)}px minimum that stays readable on this {N(viewBox[0])}px canvas, but node \"{node.Id}\" provides {N(TextFit.AvailableNodeTextWidth(node.Width))}px — shorten the sublabel while preserving its role or protocol.";
            var authoredNode = workflow.Nodes.First(authored => authored.Str("id") == node.Id);
            diagnostics.Add(new("workflow/sublabel-readability", Severity.Error, message,
                new JsonObject { ["diagramType"] = "workflow", ["node"] = node.Id, ["path"] = $"/nodes/{N(sourceNodes.Get(authoredNode))}/sublabel" },
                new JsonObject
                {
                    ["requiredFontPx"] = minimum, ["maximumSlotFontPx"] = preferred, ["canvasWidthPx"] = viewBox[0],
                    ["maximumCanvasWidthPx"] = maximumCanvasWidth, ["requiredTextWidthPx"] = minimumW, ["availableTextWidthPx"] = TextFit.AvailableNodeTextWidth(node.Width),
                    ["widthPx"] = node.Width,   // workflow-validation.mjs:916
                },
                fontBudgetExceeded
                    ? [$"compact column spacing or node widths until the implicit canvas is at most {N(maximumCanvasWidth)}px wide, preserving every node and relationship"]
                    : [$"shorten node \"{node.Id}\" sublabel while preserving its role or protocol; move supplementary facts into a card"],
                null));
        }
        if (diagnostics.Count > 0) throw ctx.Diagnostics.ThrowDiagnosticError("Workflow layout validation failed", diagnostics);
    }

    string RenderNode(Box node)
    {
        var source = node.Source;
        var fonts = WorkflowScene.NodeFonts(layout);
        var sublabelMinimum = TextFit.FittedNodeFontSize(source.Str("sublabel"), node.Width, fonts.SublabelPreferred, Math.Min(fonts.SublabelPreferred, ReadableSublabelMinimum()));
        var rows = WorkflowCards.UsesAutomaticCards(workflow)
            ? WorkflowCards.WorkflowCardRows(source, node.Width, node.Height, node.Card, fonts with { SublabelMinimum = sublabelMinimum }).Layout
            : TextFit.NodeLabelLayout(source, node.Width, node.Height, fonts with
            {
                LabelMinimum = TextFit.FittedNodeFontSize(source.Str("label"), BrandMarks.BrandLabelFitWidth(node.Brand, node.Width), fonts.LabelPreferred, fonts.LabelMinimum),
                SublabelMinimum = sublabelMinimum,
            });
        var heading = PhaseRunLabel(layout, node) is { } phase
            ? $"<text data-workflow-phase=\"{Utils.Esc(phase.Phase.Str("id"))}\" x=\"{N(phase.Cx)}\" y=\"{N(phase.Baseline)}\" class=\"t-heading\" text-anchor=\"middle\" font-size=\"9\">{Utils.Esc(phase.Phase.Str("label"))}</text>"
            : "";
        return heading + NodeCard.Render(ctx, source, new Rect(node.X, node.Y, node.Width, node.Height), rows, changeReview, lanes.NodeContext(source), steps.NodeStep(source),
            node.Brand, rx: layout.Craft ? 10 : NodeCard.Radius);
    }

    // workflowCornerRadius: rounded corners must leave every visible straight segment above the artifact check's 8px floor,
    // including short stubs.
    static double WorkflowCornerRadius(IReadOnlyList<Pt> points)
    {
        var radius = ConnectorStyle.CornerRadius;
        for (var index = 1; index < points.Count; index++)
        {
            var length = Js.Hypot(points[index].X - points[index - 1].X, points[index].Y - points[index - 1].Y);
            var corners = (index > 1 ? 1 : 0) + (index < points.Count - 1 ? 1 : 0);
            if (corners > 0) radius = Math.Min(radius, Math.Max(0, (length - 8) / corners));
        }
        return radius;
    }

    // Keep canonical render keys for routing and selection. Only workflows with
    // claims need the authored order, including on uncited arrows whose render
    // key might otherwise select a different arrow's claim.
    string EdgeAttrs(JsonObject edge, int index)
    {
        var attrs = SvgAttrs.FocusEdgeAttrs(Tpl(edge, "from"), Tpl(edge, "to"), edge.Str("label"), N(index), edge.Str("id"));
        var authored = sourceEdges.Get(edge);
        return authored != index && workflow.Edges.Any(candidate => candidate["detail"].Truthy() || candidate["citations"] is JsonArray { Count: > 0 })
            ? $"{attrs} data-edge-authored-index=\"{N(authored)}\"" : attrs;
    }

    string? EdgeMarker(JsonObject edge) => ChangeMarks.ChangeMarkerFor(edge, ArrowClass(edge.Str("variant")).Marker, changeReview);

    string RenderEdgePath(JsonObject edge, int index, IReadOnlySet<int> ports)
    {
        var points = PathFor(edge).Points;
        var marker = EdgeMarker(edge);
        var routing = IndependentAutomaticRoute(edge) ? " data-composition-routing=\"workflow-v2-auto\"" : "";
        var role = V2 ? $" data-edge-role=\"{Utils.Esc(edge["role"].Truthy() ? Js.PrimitiveString(edge["role"]) : "")}\"" : "";
        double? step = steps.EdgeSteps.Has(edge) ? steps.EdgeSteps.Get(edge) : null;
        var path = Geometry.RoundedPath(points, WorkflowCornerRadius(points), ConnectorStyle.CornerClamp, ConnectorStyle.CornerApproach);
        return $"        <path {EdgeAttrs(edge, index)}{ChangeMarks.ChangeEdgeAttrs(changeReview, edge)}{routing}{role} data-composition-points=\"{Geometry.RoutePointsValue(points)}\" d=\"{path}\" class=\"{ArrowClass(edge.Str("variant")).Path}\"{SvgAttrs.AnimateAttr(workflow.Meta, "edge", step)} stroke-width=\"{N(WorkflowEdgeStrokeWidth(edge))}\"{ConnectorStyle.PortMarkerAttr(ports, index, marker)} marker-end=\"url(#{marker})\"/>";
    }

    string RenderEdgePaths()
    {
        var routes = workflow.Edges.Select(PathPoints).ToList();
        var ports = layout.Craft ? [] : ConnectorStyle.PortDotRoutes(routes);
        var junctions = ConnectorStyle.RenderConnectorJunctions(ConnectorStyle.ConnectorJunctions(workflow.Edges.Select((edge, index) =>
            new ConnectorRoute(routes[index], ConnectorStyle.MarkerTone(EdgeMarker(edge)), N(index), WorkflowCornerRadius(routes[index])))));
        return string.Join("\n", workflow.Edges.Select((edge, index) => RenderEdgePath(edge, index, ports))) + (junctions.Length > 0 ? $"\n{junctions}" : "");
    }

    string RenderEdgeLabel(JsonObject edge, int index)
    {
        if (!edge["label"].Truthy() || LabelRectFor(edge, index) is not { } rect) return "";
        double lx = rect.Lx!.Value, ly = rect.Ly!.Value;
        var caption = new EdgeCaption(rect, lx, ly, rect.Lines, rect.Leading);
        var multiline = rect.Lines?.Count > 1;
        var variant = edge.Str("variant");
        var (rx, pillClass) = ConnectorStyle.EdgeLabelPillAttrs(layout.Craft && multiline ? 16 : rect.Height, variant);
        string text;
        if (layout.Craft)
        {
            var fontSize = multiline ? 10.5 : 11;
            var textY = multiline ? ly : rect.Y + rect.Height / 2 + fontSize * 0.35;
            text = $"<text x=\"{N(lx)}\" y=\"{N(textY)}\" class=\"{Geometry.EdgeLabelAccent(variant)}\" font-size=\"{N(fontSize)}\" font-weight=\"500\" text-anchor=\"middle\">{WrappedLines.EdgeCaptionText(edge, caption, rect.Leading ?? 15)}</text>";
        }
        else
        {
            var cls = !edge["variant"].Truthy() || variant == "default" ? "t-muted" : Geometry.EdgeLabelAccent(variant);
            text = $"<text x=\"{N(lx)}\" y=\"{N(ly)}\" class=\"{cls}\" font-size=\"8\" text-anchor=\"middle\">{WrappedLines.EdgeCaptionText(edge, caption)}</text>";
        }
        return $"        <g data-detail=\"context\" {EdgeAttrs(edge, index)}{ChangeMarks.ChangeEdgeAttrs(changeReview, edge)}>\n"
            + $"          <rect x=\"{N(lx - rect.Width / 2)}\" y=\"{N(rect.Y)}\" width=\"{N(rect.Width)}\" height=\"{N(rect.Height)}\" rx=\"{N(rx)}\" class=\"{pillClass}\"{(multiline ? " data-pill-multiline=\"\"" : "")}/>\n"
            + $"          {text}\n"
            + "        </g>";
    }

    string RenderLegend()
    {
        var obstacles = V2
            ? Legend.RelationshipLegendObstacles(workflow.Edges, (edge, _) => PathFor(edge).Points, (edge, index) => LabelRectFor(edge, index) is { } rect ? (Rect?)(Rect)rect : null)
            : [];
        return Legend.RenderLegend(ctx, workflowLegendEntries, WorkflowLegendLayout(obstacles), entry =>
        {
            if (ChangeMarks.RenderChangeLegendSwatch(entry) is { } swatch) return swatch;
            var fill = Geometry.ComponentFill.GetValueOrDefault(entry.Kind) ?? "c-external";
            return layout.Craft
                ? $"<rect x=\"{N(entry.X)}\" y=\"{N(entry.Baseline - 9)}\" width=\"16\" height=\"10\" rx=\"2.5\" class=\"{fill}\" stroke-width=\"1\"/>"
                : $"<rect x=\"{N(entry.X)}\" y=\"{N(entry.Baseline - 8)}\" width=\"14\" height=\"9\" rx=\"2\" class=\"{fill}\" stroke-width=\"1\"/>";
        }, workflow.Meta.Str("locale"));
    }

    string ReaderFit()
    {
        if (!V2 || workflow.Meta["viewBox"].Truthy()) return "";
        var stacked = (layout.NodeOffsets is not null || HasVerticalStack(workflow)) && (layout.LaneHeights ?? []).Any(height => height > 104);
        if (layout.Craft && !stacked) return " data-reader-fit=\"intrinsic-height\" data-reader-min-text=\"8.5\" data-reader-primary-text=\"13.5\"";
        if (!stacked && DesktopReadability.PredictedFixedWidthOverflow(viewBox[0], viewBox[1], diagramType: "workflow") is null) return "";
        // A landscape workflow can spill below the fold only because the
        // reader enlarged it. Give up enlargement before hiding the last
        // lane. Tall stacks and narrow chains still read at page width.
        var landscape = viewBox[0] >= viewBox[1] && (layout.AutomaticSpacing || viewBox[0] >= DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH);
        if (stacked || !WorkflowCards.UsesAutomaticCards(workflow) || !landscape) return " data-reader-fit=\"width-first\"";
        var (minimum, primary) = layout.AutomaticSpacing && layout.Channels is null
            ? (WorkflowCards.GridFonts.SublabelMinimum, WorkflowCards.GridFonts.LabelPreferred) : (7.5, 10);
        return $" data-reader-fit=\"intrinsic-height\" data-reader-min-text=\"{N(minimum)}\" data-reader-primary-text=\"{N(primary)}\"";
    }

    string RenderSvg(IReadOnlyList<Rect> captions)
    {
        var rescue = layoutFeedback.Rescue ? " data-degradation-rung=\"3\" data-layout-mode=\"ordered-rail-rescue\"" : "";
        var contract = V2 ? " data-layout-contract=\"readable-v2\"" : "";
        // SvgRootAttrs: the effective profile, RenderOptions.Quality or meta.quality_profile; nested compiles' SVG is discarded.
        return $"      <svg viewBox=\"0 0 {N(viewBox[0])} {N(viewBox[1])}\"{ReaderFit()}{contract}{rescue} {SvgAttrs.SvgRootAttrs(ctx)} {NodeCardStyle.NODE_CARD_ATTR}{(layout.Craft ? $" {NodeCardStyle.WORKFLOW_CRAFT_ATTR}" : "")}>\n"
            + $"{SvgAttrs.SvgAccessibleText(ctx, "workflow")}\n"
            + $"{Utils.RenderDefinitions(ChangeMarks.ChangeMarkerDefinitions(changeReview, connector: true), connector: true)}\n"
            + $"{NodeCardStyle.Style()}{(layout.Craft ? $"\n{NodeCardStyle.WorkflowCraftStyle()}" : "")}\n"
            + "\n"
            + "        <!-- Background Grid -->\n"
            + "        <rect width=\"100%\" height=\"100%\" fill=\"url(#grid)\" />\n"
            + "\n"
            + "        <!-- Swimlanes -->\n"
            + $"{string.Join("\n\n", workflow.Lanes.Select(RenderLane))}\n"
            + "\n"
            + "        <!-- Phase headers -->\n"
            + $"{string.Join("\n", (workflow.Phases ?? []).Select(RenderPhase))}\n"
            + "\n"
            + "        <!-- Workflow groups -->\n"
            + $"{string.Join("\n", (workflow.Groups ?? []).Select((group, index) => RenderGroup(group, index, captions)))}\n"
            + "\n"
            + "        <!-- Edge paths -->\n"
            + $"{RenderEdgePaths()}\n"
            + "\n"
            + "        <!-- Nodes -->\n"
            + $"{string.Join("\n\n", nodes.Values.Select(RenderNode))}\n"
            + "\n"
            + "        <!-- Edge labels -->\n"
            + $"{string.Join("\n", workflow.Edges.Select(RenderEdgeLabel))}\n"
            + "\n"
            + "        <!-- Legend -->\n"
            + $"{RenderLegend()}\n"
            + "      </svg>";
    }

    // ---------------------------------------------------------------- N
    bool HasCompleteMeasuredPlan()
    {
        if (nodes.Count != workflow.Nodes.Count || pathCache.Count != workflow.Edges.Count
            || !layout.ColXs.All(double.IsFinite) || !viewBox.All(double.IsFinite)) return false;
        foreach (var node in nodes.Values)
        {
            if (!Geometry.IsFinitePoint(node.X, node.Y, node.Width, node.Height) || node.Width <= 0 || node.Height <= 0) return false;
        }
        foreach (var edge in workflow.Edges)
        {
            if (!Has(edge.Str("from")) || !Has(edge.Str("to"))) return false;
            var routed = pathCache.Get(edge);
            if (routed is null || routed.Points.Count < 2 || !routed.Points.All(point => Geometry.IsFinitePoint(point.X, point.Y))) return false;
            if (!edge["label"].Truthy()) continue;
            var rect = labelRectCache.Get(routed);
            if (rect is null || !Geometry.IsFinitePoint(rect.X, rect.Y, rect.Width, rect.Height, rect.Lx ?? double.NaN, rect.Ly ?? double.NaN)
                || rect.Width <= 0 || rect.Height <= 0) return false;
        }
        return true;
    }

    int[] LabelEdges() => [.. workflow.Edges.Index()
        .Where(entry => entry.Item["label"].Truthy() && Has(entry.Item.Str("from")) && Has(entry.Item.Str("to"))).Select(entry => entry.Index)];

    // The receipt minus its `diagnostics` key (WorkflowCompileResult.Diagnostics carries that).
    JsonObject MeasuredPlanReceipt(double[] requiredFrame)
    {
        var receiptNodes = new JsonArray();
        foreach (var node in nodes.Values)
        {
            var entry = new JsonObject();
            if (node.Source["id"] is { } id) entry["id"] = id.DeepClone();
            if (node.Source["lane"] is { } lane) entry["lane"] = lane.DeepClone();
            if (node.Source["col"] is { } col) entry["col"] = col.DeepClone();
            entry["x"] = node.X;
            entry["y"] = node.Y;
            entry["width"] = node.Width;
            entry["height"] = node.Height;
            receiptNodes.Add(entry);
        }
        var receiptEdges = new JsonArray();
        foreach (var edge in workflow.Edges)
        {
            var entry = new JsonObject { ["id"] = edge["id"]?.DeepClone() };
            if (edge["from"] is { } from) entry["from"] = from.DeepClone();
            if (edge["to"] is { } to) entry["to"] = to.DeepClone();
            entry["points"] = new JsonArray([.. pathCache.Get(edge)!.Points.Select(point => (JsonNode?)PtJson(point))]);
            receiptEdges.Add(entry);
        }
        var labels = new JsonArray();
        foreach (var index in LabelEdges())
        {
            var edge = workflow.Edges[index];
            var rect = labelRectCache.Get(pathCache.Get(edge)!)!;
            labels.Add(new JsonObject
            {
                ["edge"] = edge["id"]?.DeepClone(), ["label"] = edge["label"]!.DeepClone(), ["x"] = rect.Lx, ["y"] = rect.Ly,
                ["width"] = rect.Width, ["height"] = rect.Height,
            });
        }
        var receipt = new JsonObject { ["contract"] = layout.Contract };
        if (layoutFeedback.Rescue) (receipt["rung"], receipt["mode"]) = (3, "ordered-rail-rescue");
        receipt["viewBox"] = new JsonArray([.. viewBox.Select(v => (JsonNode?)v)]);
        receipt["requiredViewBox"] = new JsonArray([.. requiredFrame.Select(v => (JsonNode?)v)]);
        receipt["columns"] = new JsonArray([.. layout.ColXs.Select(v => (JsonNode?)v)]);
        receipt["nodes"] = receiptNodes;
        receipt["edges"] = receiptEdges;
        receipt["labels"] = labels;
        return receipt;
    }

    Diagnostic? AbsoluteGeometrySizingDiagnostic()
    {
        if (workflow.SchemaVersion != 2 || !WorkflowMigrationGeometry.PreservesWorkflowAbsoluteGeometry(workflow)) return null;
        var affectedNodes = new JsonArray();
        foreach (var authored in workflow.Nodes)
        {
            if (authored.Num("width") is { } authoredWidth && double.IsFinite(authoredWidth)) continue;
            var node = NodeOf(authored.Str("id"));
            var automaticWidth = AutomaticNodeWidth(authored);
            if (node is null || !WorkflowModel.Truthy(Js.Or(automaticWidth, 0)) || automaticWidth <= node.Width) continue;
            var problems = WorkflowScene.MeasureWorkflowNodeText(node.Source, node.Width, node.Brand, node.Card, WorkflowScene.NodeFonts(layout)).Problems;   // workflow-validation.mjs:933-936
            // Report only intrinsic text failures that automatic sizing would resolve.
            // Final-canvas readability still belongs to its later measured check.
            if (problems.Count == 0 || WorkflowScene.MeasureWorkflowNodeText(node.Source, automaticWidth!.Value, node.Brand, node.Card, WorkflowScene.NodeFonts(layout)).Problems.Count > 0) continue;
            affectedNodes.Add(new JsonObject
            {
                ["node"] = node.Id, ["path"] = $"/nodes/{N(sourceNodes.Get(authored))}/width", ["currentWidthPx"] = node.Width,
                ["automaticWidthPx"] = automaticWidth.Value, ["problems"] = new JsonArray([.. problems.Select(p => (JsonNode?)p)]),
            });
        }
        if (affectedNodes.Count == 0) return null;
        var absoluteConstraints = new JsonArray();
        if (workflow.Meta["viewBox"].Truthy())
            absoluteConstraints.Add(new JsonObject { ["path"] = "/meta/viewBox", ["value"] = workflow.Meta["viewBox"]!.DeepClone() });
        foreach (var edge in workflow.Edges)
        {
            foreach (var field in (string[])["via", "labelAt", "channelX", "channelY"])
            {
                if (!edge.ContainsKey(field)) continue;
                absoluteConstraints.Add(new JsonObject { ["path"] = $"/edges/{N(sourceEdges.Get(edge))}/{field}", ["value"] = edge[field]?.DeepClone() });
            }
        }
        var message = $"Preserving absolute workflow geometry disables automatic node widening: {N(affectedNodes.Count)} node(s) with omitted widths also have text-fit problems. Explicit widths can preserve their full text, but changing widths moves endpoints, so route coordinates must be remeasured. The reported automatic widths resolve these intrinsic text checks only; they are not a verified whole-diagram repair.";
        return new("workflow/absolute-geometry-sizing", Severity.Warning, message, new JsonObject { ["diagramType"] = "workflow" },
            new JsonObject { ["absoluteConstraints"] = absoluteConstraints, ["affectedNodes"] = affectedNodes }, [], null);
    }

    static readonly string[] RouteFailureCodes = ["workflow/explicit-pin-conflict", "workflow/route-preset-conflict", "workflow/solver-budget-exhausted"];

    // The driver (workflow-compiler.mjs:942-996). Diagnostic failures become a result; anything else (WorkflowLayoutFeedback included)
    // propagates.
    WorkflowCompileResult Run()
    {
        if (baselineRouting is not null) return BaselineRepairGeometry(baselineRouting);
        try
        {
            ValidateReadableInputsBeforeRouting();
            ValidateReadablePinnedGeometry();
            ValidateWorkflow();
            FinalizeReadableViewBox();
            ValidateReadableNodeText();
            // A rendering failure is not a measured validation rejection.
            measuredPlanReady = false;
            var captions = LayoutGroupCaptions();
            var svg = RenderSvg(captions);
            var receipt = MeasuredPlanReceipt(requiredViewBox);
            // measuredPlanReceipt([...workflowDiagnostics, ...groupCaptionAdvisories(scene)], …) (workflow-compiler.mjs:968).
            return new(true, svg, receipt, null, [.. workflowDiagnostics, .. GroupCaptionAdvisories(captions)])             {
                MeasureRepairGeometry = RoutedRepairGeometry,
                LabelEdges = LabelEdges(),
                SplitTitles = workflow.Nodes.Count(node => widths.Card(node)?.Layout.Rows.Title.Parts is { Count: > 1 }),
            };
        }
        catch (ArchifyDiagnosticException error)
        {
            var diagnostics = error.Diagnostics.ToList();
            // A route failure can hide the sizing side effect of a newly added pin.
            // Supplement that failure without altering acceptance, geometry or fixes.
            var sizing = !measuredPlanReady && diagnostics.Any(diagnostic => RouteFailureCodes.Contains(diagnostic.Code)) ? AbsoluteGeometrySizingDiagnostic() : null;
            if (sizing is not null) diagnostics.Add(sizing);
            var failure = WorkflowCompiler.CompilerFailure(layout.Contract, diagnostics, sizing is not null ? $"{error.Message}\n{sizing.Message}" : error.Message) with
            {
                MeasureRepairGeometry = MeasureBaselineRepairGeometry,
                ExpectsVisibleLegend = workflowLegendEntries.Count > 0,
                LabelRepairProblems = labelRepairProblems,
                MeasuredNodes = discoverFixes && diagnostics.Any(diagnostic => diagnostic.Code == "workflow/node-overlap") ? nodes : null,
            };
            if (measuredPlanReady)
            {
                try
                {
                    var (_, required, _) = MeasuredPlanFootprint();
                    if (required.All(double.IsFinite))
                    {
                        var receipt = MeasuredPlanReceipt(required);
                        // `{ ...measuredPlanReceipt(diagnostics, …), ok: false }`: diagnostics before ok. WorkflowRenderer
                        // fills the slot from the final result's diagnostics.
                        receipt["diagnostics"] = null;
                        receipt["ok"] = false;
                        failure = failure with { Receipt = receipt, LabelEdges = LabelEdges() };
                    }
                }
                catch (Exception)
                {
                    // Supplemental evidence must never replace the causal diagnostics.
                }
            }
            return failure;
        }
    }
}
