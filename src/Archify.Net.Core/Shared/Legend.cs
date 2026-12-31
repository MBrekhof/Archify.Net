using System.Text.Json.Nodes;

namespace Archify.Net;

// legend.mjs. One record stands in for the catalog entry, its resolved copy (`present`/`interactive`), the measured copy
// (`width`) and the positioned copy (`x`/`baseline`/`row`); `Interactive` is null on a catalog entry that does not opt out.
// `Lead` is the erd's own entry field (render-erd.mjs:473), carried through the spreads to its swatch renderer.
// `Change`, `ClassName`, `Marker` and `Dash` are the renderers' catalog fields that change-marks.mjs reads and writes
// (changeLegendEntries, reviewLegendEntries, renderChangeLegendSwatch); legend.mjs itself never reads them.
// `StaticCount` above 0 draws the count beside the label (resolveVisualLegend).
public sealed record LegendEntry(string Kind, string Label, bool Present = false, bool? Interactive = null, double? SwatchWidth = null,
    double? SwatchGap = null, double? TrailingWidth = null, double Width = 0, double X = 0, double Baseline = 0, int Row = 0, double Lead = 0,
    string? Change = null, string? ClassName = null, string? Marker = null, string? Dash = null, int StaticCount = 0);

// `{ kind: 'relationship-segment', start, end }` or `{ kind: 'relationship-label', x, y, width, height }`.
public sealed record LegendObstacle(string Kind, Segment? Segment, Rect? Rect);

public sealed record LegendFootprintResult(List<LegendEntry> Measured, List<List<LegendEntry>> Rows, int RowCount, double MinWidth, double ExtraHeight);
public sealed record MeasuredLegend(List<LegendEntry> Entries, int RowCount, double? TitleY, double FontSize);

// measureLegend's destructured layout (legend.mjs:111-123) with its defaults.
public sealed record LegendLayout(double X, double BaselineY, double Width, double FontSize = Legend.DefaultFontSize, double ItemGap = Legend.DefaultItemGap,
    double LineGap = Legend.DefaultLineGap, double SwatchGap = Legend.DefaultSwatchGap, double MinTitleY = 0, IReadOnlyList<LegendObstacle>? Obstacles = null,
    string Unfit = "error", string DiagramType = "diagram")
{
    // v3.5.0 `inlineTitle`: the translated `legend.title`, drawn on the first entry row under a footer rule; null keeps it above.
    public string? InlineTitle { get; init; }
    // v3.3.5 repair options. FixedViewBox opts a fixed canvas with a bottom-anchored legend into the height repair.
    public IReadOnlyList<double>? FixedViewBox { get; init; }
    public double? FixedMinimumTextPx { get; init; }
    // `process.env.ARCHIFY_QUALITY_PROFILE || qualityProfile`: the caller passes the effective profile (RenderOptions.Quality first).
    public string? QualityProfile { get; init; }
    public Func<bool>? CanRemoveViewBox { get; init; }
    public Func<double, bool>? VerifyFixedHeight { get; init; }
    // (diagnostic, height, offersHeight): upstream mutates the diagnostic in place; here the callback returns the one to throw.
    public Func<Diagnostic, double, bool, Diagnostic>? OnFixedLegendFailure { get; init; }
    public Func<LegendWidthOverflow, LegendWidthRepair?>? WidthRepair { get; init; }
}

// widthRepair's argument and result (legend.mjs:189-190). A null member of the result keeps measureLegend's own value.
public sealed record LegendWidthOverflow(LegendEntry Entry, LegendEntry? WidestEntry, IReadOnlyList<LegendEntry> OverflowingEntries, double MinimumWidth, double AvailableWidth);
public sealed record LegendWidthRepair(LegendEntry? Entry = null, JsonObject? Subject = null, JsonObject? Evidence = null, IReadOnlyList<string>? SupportedFixes = null);

public static class Legend
{
    public const double DefaultFontSize = 8;
    public const double DefaultItemGap = 22;
    public const double DefaultLineGap = 22;
    public const double DefaultSwatchGap = 8;
    const double TextAdvanceEm = 0.62;
    const double InteractiveBadgeAllowance = 21;
    const double TitleFontSize = 12;

    // Routing needs the rendered text extent plus the two-pixel clearance
    // used by the SVG check, including for long translated headings. `title` is the translated `legend.title`.
    public static Rect LegendTitleRoutingRect(double x, double baseline, string title)
    {
        const double pad = 2;
        var textWidth = Utils.TextUnits(title) * TitleFontSize * TextAdvanceEm;
        return new(x - pad, baseline - TitleFontSize - pad, Math.Max(TitleFontSize, textWidth) + pad * 2, TitleFontSize * 1.25 + pad * 2);
    }

    public static List<LegendObstacle> RelationshipLegendObstacles(JsonNode? relations, Func<JsonObject, int, IReadOnlyList<Pt>?>? pointsFor = null,
        Func<JsonObject, int, Rect?>? labelRectFor = null) => RelationshipLegendObstacles(relations.AsArrayOrEmpty(), pointsFor, labelRectFor);

    // The class renderer passes its filtered `routable` list (render-class.mjs:1015); see Geometry's list overloads.
    public static List<LegendObstacle> RelationshipLegendObstacles(IEnumerable<JsonNode?> relations, Func<JsonObject, int, IReadOnlyList<Pt>?>? pointsFor = null,
        Func<JsonObject, int, Rect?>? labelRectFor = null)
    {
        var obstacles = new List<LegendObstacle>();
        var index = -1;
        foreach (var node in relations)
        {
            index++;
            if (node is not JsonObject relation) continue;
            var points = pointsFor is not null ? pointsFor(relation, index) : [];
            var finitePoints = (points ?? []).Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y)).ToList();
            for (var pointIndex = 0; pointIndex < finitePoints.Count - 1; pointIndex += 1)
                obstacles.Add(new("relationship-segment", new Segment(finitePoints[pointIndex], finitePoints[pointIndex + 1]), null));
            var labelRect = labelRectFor is not null ? labelRectFor(relation, index) : null;
            if (labelRect is { } rect && Geometry.IsFinitePoint(rect.X, rect.Y, rect.Width, rect.Height))
                obstacles.Add(new("relationship-label", null, rect));
        }
        return obstacles;
    }

    public static List<LegendEntry> ResolveLegend(JsonObject? config, IReadOnlyList<LegendEntry> catalog, IEnumerable<string>? presentKinds)
    {
        var mode = config.Str("mode") is { Length: > 0 } m ? m : "auto";
        if (mode == "hidden") return [];
        var present = new HashSet<string>(presentKinds ?? [], StringComparer.Ordinal);   // lookup only
        var overrides = config.Obj("entries") ?? new JsonObject();

        var resolved = new List<LegendEntry>();
        foreach (var catalogEntry in catalog)
        {
            var @override = overrides[catalogEntry.Kind] as JsonObject;
            var selectedByMode = mode == "all" || present.Contains(catalogEntry.Kind);
            var visibleFlag = @override.Bool("visible");
            var visible = visibleFlag == true || (selectedByMode && visibleFlag != false);
            if (!visible) continue;
            resolved.Add(catalogEntry with
            {
                Label = @override.Str("label") is { Length: > 0 } label ? label : catalogEntry.Label,
                Present = present.Contains(catalogEntry.Kind),
                Interactive = catalogEntry.Interactive != false && present.Contains(catalogEntry.Kind),
            });
        }
        return resolved;
    }

    // Tone overrides decouple rendered palette color from semantic data-node-kind.
    // Emit the exact visual card count statically whenever set membership differs
    // (including equal-count tone swaps) so legend swatches and hover highlights never lie.
    public static List<LegendEntry> ResolveVisualLegend(JsonObject? config, IReadOnlyList<LegendEntry> catalog, IEnumerable<JsonObject> items,
        Func<JsonObject, string?>? visualKindOf = null)
    {
        var visualCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var mismatchedKinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var semantic = item.Str("type");
            var visual = visualKindOf is null ? semantic : visualKindOf(item);
            if (string.IsNullOrEmpty(visual)) continue;
            visualCounts[visual] = visualCounts.GetValueOrDefault(visual) + 1;
            if (!string.IsNullOrEmpty(semantic) && semantic != visual) mismatchedKinds.UnionWith([semantic, visual]);
        }
        return [.. ResolveLegend(config, catalog, visualCounts.Keys).Select(entry => mismatchedKinds.Contains(entry.Kind)
            ? entry with { Interactive = false, StaticCount = visualCounts.GetValueOrDefault(entry.Kind) }
            : entry)];
    }

    // Labels render slightly larger than the layout font size; measure the
    // rendered size so a long label cannot run into the next entry.
    static double RenderedLegendFontSize(double fontSize) => fontSize < 8 ? fontSize + 0.5 : fontSize + 2;

    static double MeasuredEntryWidth(LegendEntry entry, double fontSize, double swatchGap)
    {
        var swatchWidth = entry.SwatchWidth ?? 14;
        return Math.Ceiling(
            swatchWidth
            + swatchGap
            + Utils.TextUnits(entry.Label) * RenderedLegendFontSize(fontSize) * TextAdvanceEm
            + (entry.Interactive == true || entry.StaticCount > 0 ? InteractiveBadgeAllowance : 0)
            + (entry.TrailingWidth ?? 0));
    }

    // One pure footprint calculation owns both auto-viewBox sizing and final SVG
    // placement. Callers must not maintain a second approximation of legend width
    // or row count; that would make generated geometry disagree with validation.
    public static LegendFootprintResult LegendFootprint(IReadOnlyList<LegendEntry> entries, double width, double fontSize = DefaultFontSize,
        double itemGap = DefaultItemGap, double lineGap = DefaultLineGap, double swatchGap = DefaultSwatchGap,
        double inlineTitleWidth = 0)
    {
        if (entries.Count == 0) return new([], [], 0, 0, 0);
        var measured = entries.Select(entry => entry with { Width = MeasuredEntryWidth(entry, fontSize, entry.SwatchGap ?? swatchGap) }).ToList();
        var rows = new List<List<LegendEntry>> { new() };
        var cursor = inlineTitleWidth;
        foreach (var entry in measured)
        {
            var row = rows[^1];
            var required = (row.Count > 0 ? itemGap : 0) + entry.Width;
            if (row.Count > 0 && cursor + required > width)
            {
                rows.Add([entry]);
                cursor = entry.Width;
            }
            else
            {
                row.Add(entry);
                cursor += required;
            }
        }
        double minWidth = 0;
        foreach (var entry in measured) minWidth = Math.Max(minWidth, entry.Width);
        return new(measured, rows, rows.Count, minWidth + inlineTitleWidth, (rows.Count - 1) * lineGap);
    }

    // legend.mjs:120-161: the narrowest axis width whose measured canvas keeps the legend on it and stays readable on the
    // desktop Reader, in at most 12 probes. measureCanvas returns the candidate's viewBox [width, height] and legendFits.
    public static (double? ReadableWidth, int Probes) FindReadableLegendAxisWidth(double axisWidth, double canvasOverhead,
        Func<double, (IReadOnlyList<double> ViewBox, bool LegendFits)> measureCanvas, double sourceTextPx, double readerMinimumTextPx, double minimumCanvasHeight = 0)
    {
        var remainingProbes = 12;
        double? readableWidth = null;
        var maxReadableCanvasW = DesktopReadability.MaxWideReaderCanvasWidth(sourceTextPx);
        var maxReadableAxisW = maxReadableCanvasW - canvasOverhead;
        (IReadOnlyList<double> ViewBox, bool LegendFits) Probe(double width)
        {
            remainingProbes -= 1;
            return measureCanvas(width);
        }
        bool Readable((IReadOnlyList<double> ViewBox, bool LegendFits) candidate) => candidate.ViewBox.All(double.IsFinite) && candidate.LegendFits
            && candidate.ViewBox[0] <= maxReadableCanvasW
            && DesktopReadability.MeetsDesktopReadabilityFloor(candidate.ViewBox[0], candidate.ViewBox[1], sourceTextPx, readerMinimumTextPx);

        var canUseWideReader = minimumCanvasHeight <= maxReadableCanvasW / DesktopReadability.DECLARED_WIDE_READER_RATIO;
        var maxLegacyCanvasW = DesktopReadability.DESKTOP_READER_DIAGRAM_WIDTH * sourceTextPx / DesktopReadability.MIN_PROJECTED_NODE_TEXT_PX;
        if (axisWidth <= maxReadableAxisW && (canUseWideReader || axisWidth + canvasOverhead <= maxLegacyCanvasW))
        {
            var initial = Probe(axisWidth);
            if (Readable(initial))
            {
                readableWidth = axisWidth;
            }
            else if (canUseWideReader)
            {
                // Past the legacy width limit, only a wide canvas can pass. Packing can
                // change with width, so offer only a measured candidate that passes.
                var low = axisWidth + 1;
                var high = maxReadableAxisW;
                while (low <= high && remainingProbes > 0)
                {
                    var mid = Math.Floor((low + high) / 2);
                    var candidate = Probe(mid);
                    if (candidate.ViewBox[0] > maxReadableCanvasW)
                    {
                        high = mid - 1;
                    }
                    else if (Readable(candidate))
                    {
                        readableWidth = mid;
                        high = mid - 1;
                    }
                    else
                    {
                        low = mid + 1;
                    }
                }
            }
        }
        return (readableWidth, 12 - remainingProbes);
    }

    public static MeasuredLegend? MeasureLegend(DiagnosticSink sink, IReadOnlyList<LegendEntry> entries, LegendLayout layout)
    {
        var (x, baselineY, width, fontSize, itemGap, lineGap, swatchGap, minTitleY, obstacles, unfit, diagramType) =
            (layout.X, layout.BaselineY, layout.Width, layout.FontSize, layout.ItemGap, layout.LineGap, layout.SwatchGap, layout.MinTitleY, layout.Obstacles ?? [], layout.Unfit, layout.DiagramType);
        if (entries.Count == 0) return new([], 0, null, fontSize);
        var inlineTitle = layout.InlineTitle is not null;
        var inlineTitleWidth = inlineTitle ? Math.Ceiling(Utils.TextUnits(layout.InlineTitle) * 11 * TextAdvanceEm) + 18 : 0;
        var footprint = LegendFootprint(entries, width, fontSize, itemGap, lineGap, swatchGap, inlineTitleWidth);
        var overflowingEntries = footprint.Measured.Where(entry => entry.Width + inlineTitleWidth > width).ToList();
        if (overflowingEntries.Count > 0)
        {
            var tooWide = overflowingEntries[0];
            if (unfit == "hide") return null;
            var widestEntry = overflowingEntries.FirstOrDefault(candidate => candidate.Width == footprint.MinWidth);
            var repair = layout.WidthRepair?.Invoke(new(tooWide, widestEntry, overflowingEntries, footprint.MinWidth, width));
            var entry = repair?.Entry ?? tooWide;
            var message = $"[legend/label-too-wide] {diagramType} legend label for \"{entry.Kind}\" needs {Js.Num(entry.Width)}px but only {Js.Num(width)}px is available.";
            var subject = new JsonObject { ["diagramType"] = diagramType, ["path"] = $"/meta/legend/entries/{entry.Kind}/label" };
            foreach (var (key, value) in repair?.Subject ?? []) subject[key] = value?.DeepClone();
            var evidence = new JsonObject { ["kind"] = entry.Kind, ["measuredWidthPx"] = entry.Width, ["availableWidthPx"] = width };
            foreach (var (key, value) in repair?.Evidence ?? []) evidence[key] = value?.DeepClone();
            throw sink.ThrowDiagnosticError(message, [new Diagnostic("legend/label-too-wide", Severity.Error, message, subject, evidence,
                [.. repair?.SupportedFixes ?? ["shorten the legend label or use a wider viewBox"]], null)]);
        }

        var titleY = inlineTitle ? baselineY - footprint.ExtraHeight : baselineY - footprint.ExtraHeight - 20;
        var legendTopY = titleY - (inlineTitle ? 12 : 10);
        // Only callers with a fixed canvas and a bottom-anchored legend opt in.
        // Placing the entire band below real routes also clears a label or segment
        // that the title would otherwise meet at the proposed height.
        Diagnostic HeightRepair(Diagnostic diagnostic)
        {
            if (layout.FixedViewBox is not { } fixedViewBox) return diagnostic;
            var showcaseQuality = layout.QualityProfile == "showcase";
            var clearTop = minTitleY;
            foreach (var obstacle in obstacles)
            {
                var bottom = obstacle.Segment is { } segment
                    ? Math.Max(segment.Start.Y, segment.End.Y)
                    : obstacle.Rect!.Value.Y + obstacle.Rect.Value.Height;
                clearTop = Math.Max(clearTop, bottom + 8);
            }
            var height = Math.Ceiling(fixedViewBox[1] + (clearTop - legendTopY));
            // The fixed width stays the same. Callers that reflow verify their new fonts.
            var unreadableAtFixedWidth = layout.FixedMinimumTextPx is { } minimumTextPx
                && minimumTextPx < DesktopReadability.MinimumReadableSourceTextPx(fixedViewBox[0]);
            var readerOverflow = showcaseQuality && (unreadableAtFixedWidth || DesktopReadability.PredictedFixedWidthOverflow(
                fixedViewBox[0], height, diagramType == "architecture" ? "authored-height" : null, diagramType) is not null);
            var offersHeight = !readerOverflow && (layout.VerifyFixedHeight is null || layout.VerifyFixedHeight(height));
            if (offersHeight)
                diagnostic = diagnostic with { SupportedFixes = [$"If the canvas height can change, set /meta/viewBox to [{Js.Num(fixedViewBox[0])}, {Js.Num(height)}] to place the legend below the content and routes.", .. diagnostic.SupportedFixes] };
            else if (layout.CanRemoveViewBox?.Invoke() == true)
                diagnostic = diagnostic with { SupportedFixes = ["If the canvas dimensions can change, remove /meta/viewBox to fit the content and legend automatically.", .. diagnostic.SupportedFixes] };
            return layout.OnFixedLegendFailure?.Invoke(diagnostic, height, offersHeight) ?? diagnostic;
        }
        // Enrich the single failure before it is normalized and recorded.
        Exception LegendFailure(Diagnostic diagnostic) => sink.ThrowDiagnosticError(diagnostic.Message, [HeightRepair(diagnostic)]);

        if (legendTopY < minTitleY)
        {
            if (unfit == "hide") return null;
            var message = $"[legend/vertical-overflow] {diagramType} legend needs {Js.Num(footprint.RowCount)} rows, which would start at y={Js.Num(legendTopY)} above the available legend band at y={Js.Num(minTitleY)}.";
            throw LegendFailure(new Diagnostic("legend/vertical-overflow", Severity.Error, message,
                new JsonObject { ["diagramType"] = diagramType, ["path"] = "/meta/legend" },
                new JsonObject { ["rowCount"] = footprint.RowCount, ["requiredTopY"] = legendTopY, ["availableTopY"] = minTitleY },
                ["shorten legend labels, hide nonessential entries, or use a wider viewBox"], null));
        }

        var positioned = new List<LegendEntry>();
        for (var rowIndex = 0; rowIndex < footprint.Rows.Count; rowIndex++)
        {
            var entryX = x + (rowIndex == 0 ? inlineTitleWidth : 0);
            var baseline = baselineY - (footprint.RowCount - rowIndex - 1) * lineGap;
            foreach (var entry in footprint.Rows[rowIndex])
            {
                positioned.Add(entry with { X = entryX, Baseline = baseline, Row = rowIndex });
                entryX += entry.Width + itemGap;
            }
        }

        var legendRects = new List<(string Kind, Rect Rect)> { ("title", new Rect(x, legendTopY, 48, 14)) };
        legendRects.AddRange(positioned.Select(entry => (entry.Kind, new Rect(entry.X, entry.Baseline - 10, entry.Width, 14))));
        var collision = legendRects.Cast<(string Kind, Rect Rect)?>().FirstOrDefault(legendRect => obstacles.Any(obstacle =>
            obstacle.Segment is { } segment
                ? Geometry.SegmentIntersectsRect(segment, legendRect!.Value.Rect)
                : Geometry.RectsOverlap(obstacle.Rect!.Value, legendRect!.Value.Rect)));
        if (collision is { } hit)
        {
            if (unfit == "hide") return null;
            var message = $"[legend/content-overlap] {diagramType} legend entry \"{hit.Kind}\" overlaps authored relationship geometry.";
            throw LegendFailure(new Diagnostic("legend/content-overlap", Severity.Error, message,
                new JsonObject { ["diagramType"] = diagramType, ["path"] = "/meta/legend" },
                new JsonObject
                {
                    ["legendKind"] = hit.Kind,
                    ["legendRect"] = new JsonObject { ["kind"] = hit.Kind, ["x"] = hit.Rect.X, ["y"] = hit.Rect.Y, ["width"] = hit.Rect.Width, ["height"] = hit.Rect.Height },
                },
                ["shorten or hide legend entries, use a wider viewBox, or move the authored relationship route/label out of the legend band"], null));
        }

        return new(positioned, footprint.RowCount, titleY, fontSize);
    }

    // `labelClass`/`labelWeight` let a renderer state that its legend labels are
    // the same ink and weight as the value they describe; both default to the
    // shared presentation, so callers that pass nothing keep their exact bytes.
    public static string RenderLegend(RenderContext ctx, IReadOnlyList<LegendEntry> entries, LegendLayout layout, Func<LegendEntry, string> renderSwatch,
        string? locale, string labelClass = "t-muted", double labelWeight = 500)
    {
        if (entries.Count == 0) return "";
        var measured = MeasureLegend(ctx.Diagnostics, entries, layout);
        if (measured is null) return "";
        var hasInteractiveEntries = measured.Entries.Any(entry => entry.Interactive == true);
        var renderedFontSize = RenderedLegendFontSize(measured.FontSize);
        var rootAttributes = hasInteractiveEntries ? " data-legend=\"\" data-legend-bridge=\"\"" : " data-legend=\"\"";
        // Keep any full-width footer divider OUTSIDE <g data-legend> so the legend
        // bounding box stays strictly around its text/swatches and never collides
        // with the viewer's bottom-right floating dock.
        var titleY = measured.TitleY!.Value;
        var divider = layout.InlineTitle is null ? ""
            : $"        <line x1=\"{Js.Num(layout.X)}\" y1=\"{Js.Num(titleY - 28)}\" x2=\"{Js.Num(layout.X + layout.Width)}\" y2=\"{Js.Num(titleY - 28)}\" class=\"grid-footer-rule\"/>\n";
        var parts = new List<string>
        {
            $"{divider}        <g{rootAttributes}>",
            $"          <text x=\"{Js.Num(layout.X)}\" y=\"{Js.Num(titleY)}\" class=\"{(layout.InlineTitle is null ? "t-primary" : "t-muted")}\" font-size=\"12\" font-weight=\"650\">{Utils.Esc(ctx.Locale.Translate(locale, "legend.title"))}</text>",
        };

        foreach (var entry in measured.Entries)
        {
            var interactive = entry.Interactive == true
                ? $" data-legend-kind=\"{Utils.Esc(entry.Kind)}\" data-legend-label=\"{Utils.Esc(entry.Label)}\""
                : "";
            var labelX = entry.X + (entry.SwatchWidth ?? 14) + (entry.SwatchGap ?? DefaultSwatchGap);
            var staticBadge = "";
            if (entry.StaticCount > 0)
            {
                var countText = Js.Num(entry.StaticCount);
                var badgeW = Math.Max(14, countText.Length * 5 + 8);
                var badgeX = labelX + Math.Ceiling(Utils.TextUnits(entry.Label) * renderedFontSize * 0.54) + 4;
                staticBadge = $"\n            <g class=\"legend-static-badge\" data-legend-static-count=\"{countText}\" aria-hidden=\"true\"><rect x=\"{Js.Num(badgeX)}\" y=\"{Js.Num(entry.Baseline - 10)}\" width=\"{Js.Num(badgeW)}\" height=\"14\" rx=\"7\" fill=\"rgba(148,163,184,0.14)\" stroke=\"rgba(148,163,184,0.28)\" stroke-width=\"0.75\"/>"
                    + $"<text x=\"{Js.ToFixed(badgeX + badgeW / 2.0, 1)}\" y=\"{Js.Num(entry.Baseline - 0.5)}\" class=\"t-muted\" font-size=\"9\" font-weight=\"600\" text-anchor=\"middle\">{countText}</text></g>";
            }
            parts.Add($"          <g data-legend-semantic-kind=\"{Utils.Esc(entry.Kind)}\"{interactive} data-legend-x=\"{Js.Num(entry.X)}\" data-legend-baseline=\"{Js.Num(entry.Baseline)}\" data-legend-width=\"{Js.Num(entry.Width)}\">");
            parts.Add($"            {renderSwatch(entry)}");
            parts.Add($"            <text x=\"{Js.Num(labelX)}\" y=\"{Js.Num(entry.Baseline)}\" class=\"{labelClass}\" font-size=\"{Js.Num(renderedFontSize)}\" font-weight=\"{Js.Num(labelWeight)}\">{Utils.Esc(entry.Label)}</text>{staticBadge}");
            parts.Add("          </g>");
        }
        parts.Add("        </g>");
        return string.Join("\n", parts);
    }
}
