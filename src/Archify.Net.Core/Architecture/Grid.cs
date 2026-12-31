using System.Text.Json.Nodes;

namespace Archify.Net;

// One column or row of an adaptive grid.
public sealed class GridTrack { public double Size, Gap, Start; }

// grid.mjs at v3.5.0. `Raw` is the object upstream builds (the layout report spreads it verbatim): `{ ...DEFAULT_GRID, ...raw, cols }`, or
// for an adaptive grid `{ ...raw, cols, origin, columns, rows }`, which has no key for a pitch the author left out.
public sealed class GridSpec(JsonObject raw, JsMap<double, GridTrack>? columns = null, JsMap<double, GridTrack>? rows = null)
{
    public JsonObject Raw { get; } = raw;
    public JsMap<double, GridTrack>? Columns { get; } = columns;
    public JsMap<double, GridTrack>? Rows { get; } = rows;
    public double OriginX => Raw.Arr("origin")![0]!.D();
    public double OriginY => Raw.Arr("origin")![1]!.D();
    public double Cols => Raw.Num("cols")!.Value;
    public double? GapX => Raw.Num("gapX");
    public double? GapY => Raw.Num("gapY");
    public double? CellW => Raw.Num("cellW");
    public double? CellH => Raw.Num("cellH");
}

// `{ grid, stations }`: the captions of the relationships between two grid cells, measured with the tracks.
public sealed record GridPlan(GridSpec? Grid, JsMap<JsonObject, CaptionStation>? Stations = null);

public static class Grid
{
    static readonly double[] DefaultOrigin = [GridMeasures.GridMargin, 80];
    const double DefaultCols = 4, DefaultGapX = 30, DefaultGapY = 40, DefaultCellW = 130, DefaultCellH = 64;

    public static JsonObject DefaultGrid() => new()
    {
        ["mode"] = "grid",
        ["origin"] = new JsonArray(DefaultOrigin[0], DefaultOrigin[1]),
        ["cols"] = DefaultCols,
        ["gapX"] = DefaultGapX,
        ["gapY"] = DefaultGapY,
        ["cellW"] = DefaultCellW,
        ["cellH"] = DefaultCellH,
    };

    static bool IsInteger(double? d) => d is { } v && double.IsFinite(v) && v == Math.Floor(v);

    static IEnumerable<JsonObject> Components(JsonObject arch) => arch["components"].AsArrayOrEmpty().OfType<JsonObject>();
    static IEnumerable<JsonObject> Connections(JsonObject arch) => arch["connections"].AsArrayOrEmpty().OfType<JsonObject>();

    static bool HasGridCell(JsonObject c) => !c["pos"].Truthy() && IsInteger(c.Num("row")) && IsInteger(c.Num("col"));

    static double InferGridCols(JsonObject arch) => Math.Min(12, Math.Max(DefaultCols,
        Components(arch).Where(HasGridCell).Select(c => c.Num("col")!.Value).DefaultIfEmpty(-1).Max() + 1));

    static bool UsesAdaptiveGrid(JsonObject arch) =>
        new[] { "cellW", "cellH", "gapX", "gapY" }.Any(key => arch["layout"].Num(key) is null)
        && Components(arch).Any(HasGridCell)
        && !(arch.Obj("meta")?["viewBox"]).Truthy()
        && !Components(arch).Any(c => c.ContainsKey("pos"))
        && !Connections(arch).Any(e => e.Arr("via") is { Count: > 0 } || e["labelAt"] is JsonArray);

    public static GridSpec? GridLayout(JsonObject arch) => PlanGrid(arch).Grid;

    // Position helpers and routing use the same track measurements. A pinned
    // neighbor depends on the original fixed pitch even on the unspecified axes.
    public static GridPlan PlanGrid(JsonObject arch)
    {
        if (arch["layout"] is not JsonObject raw || raw.Str("mode") != "grid") return new(null);
        var cols = raw.Num("cols") ?? InferGridCols(arch);
        if (!UsesAdaptiveGrid(arch))
        {
            var merged = DefaultGrid();
            foreach (var (key, value) in raw) merged[key] = value?.DeepClone();
            merged["cols"] = cols;
            return new(new GridSpec(merged));
        }
        var gridCells = Components(arch).Where(HasGridCell).ToList();
        double Cell(JsonObject c, string key) => c.Num(key)!.Value;
        var colCount = gridCells.Select(c => Cell(c, "col")).Distinct().Count();
        var rowCount = gridCells.Select(c => Cell(c, "row")).Distinct().Count();
        var dense = colCount >= 5;
        var fourCol = colCount == 4;
        var compactRows = rowCount >= 4;
        var entries = gridCells.Select(c =>
        {
            var (w, h) = c.Arr("size") is { } size ? (size[0]!.D(), size[1]!.D()) : GridMeasures.GridCardSize(c, dense, fourCol, compactRows);
            return (Cell: c, Size: new[] { w, h });
        }).ToList();
        var hasRichRows = entries.Any(entry => entry.Size[1] >= 72);
        var cells = new JsMap<string, JsonObject>();
        foreach (var c in gridCells) cells.Set(c.Str("id")!, c);
        var stations = new JsMap<JsonObject, CaptionStation>();
        foreach (var edge in Connections(arch))
        {
            if (!edge["label"].Truthy() || cells.Get(edge.Str("from")!) is not { } a || cells.Get(edge.Str("to")!) is not { } b) continue;
            stations.Set(edge, GridMeasures.GridStation(edge, Cell(a, "row") == Cell(b, "row") && Math.Abs(Cell(a, "col") - Cell(b, "col")) == 1));
        }
        var labeled = stations.Keys.Select(edge => $"{edge.Str("from")}>{edge.Str("to")}").ToHashSet();
        var frames = arch["boundaries"].AsArrayOrEmpty().OfType<JsonObject>().Select(frame => (
            Members: frame["wraps"].AsArrayOrEmpty().Select(id => id.Str0() is { } key ? cells.Get(key) : null).OfType<JsonObject>().ToList(),
            Inset: ArchitectureCompiler.GridBoundaryInsets(frame.Num("pad")))).ToList();
        double[] origin = raw.Arr("origin") is { } authored ? [authored[0]!.D(), authored[1]!.D()] : [.. DefaultOrigin];

        JsMap<double, GridTrack> Tracks(int axis, string key, string cell, string gap, double breathingRoom)
        {
            var (rawCell, rawGap) = (raw.Num(cell), raw.Num(gap));
            // Rows may be sparse. Do not allocate or iterate to a user-supplied row number.
            var indices = entries.Select(entry => Cell(entry.Cell, key)).Distinct().Order().ToList();
            var result = new JsMap<double, GridTrack>();
            foreach (var i in indices) result.Set(i, new GridTrack { Gap = breathingRoom });
            foreach (var (c, size) in entries)
            {
                var track = result.Get(Cell(c, key))!;
                track.Size = rawCell ?? Math.Max(track.Size, size[axis]);
            }
            var beforeInsets = new Dictionary<double, double>();
            var afterInsets = new Dictionary<double, double>();
            foreach (var (members, inset) in frames)
            {
                if (members.Count == 0) continue;
                var first = members.Min(c => Cell(c, key));
                var last = members.Max(c => Cell(c, key));
                var (before, after) = axis != 0 ? (inset.Top, inset.Bottom) : (inset.Side, inset.Side);
                beforeInsets[first - 1] = Math.Max(beforeInsets.GetValueOrDefault(first - 1), before);
                afterInsets[last] = Math.Max(afterInsets.GetValueOrDefault(last), after);
            }
            var gaps = GridMeasures.GridStationGaps;
            foreach (var (edge, label) in stations.Entries)
            {
                var (from, to) = (edge.Str("from")!, edge.Str("to")!);
                var (a, b) = (cells.Get(from)!, cells.Get(to)!);
                var low = Math.Min(Cell(a, key), Cell(b, key));
                var high = Math.Max(Cell(a, key), Cell(b, key));
                // A request and reply also need room across the corridor. Widen
                // the common column or raise the common row to fit the two pills.
                var paired = !ReferenceEquals(a, b) && labeled.Contains($"{to}>{from}");
                var lane = result.Get(low)!;
                if (low == high && rawCell is null && paired)
                {
                    var span = axis != 0
                        ? 2 * label.Height + gaps.Border
                        : 2 * (label.Width + gaps.Border);
                    lane.Size = Math.Max(lane.Size, span);
                }
                // A bypass has the entire span for its caption. Only adjacent
                // tracks need to fit a pill in a single gutter.
                if (high != low + 1 || (axis == 0 && Cell(a, "row") != Cell(b, "row"))) continue;
                var room = axis != 0 ? label.Height + 2 * (gaps.VerticalTip + (paired ? gaps.Border : 0))
                    : Math.Min(GridMeasures.MaxGapX, label.Width + 2 * gaps.Tip);
                lane.Gap = Math.Max(lane.Gap, room);
            }
            if (rawCell is null && indices.Count > 1)
            {
                // Harmonize near-equal rich columns and non-tag rows so cards align into
                // crisp, uniform tracks without inflating narrow label-only or tagged tracks.
                double richFloor = axis != 0 ? 66 : 200;
                double cap = axis != 0 ? 84 : (indices.Count >= 5 ? 228 : (fourCol ? 228 : 252));
                double tolerance = axis != 0 ? 14 : 18;
                var taggedRow = axis != 0 ? entries.Where(entry => entry.Cell["tag"].Truthy()).Select(entry => Cell(entry.Cell, "row")).ToHashSet() : null;
                var eligible = indices.Where(i => taggedRow?.Contains(i) != true).Select(i => result.Get(i)!)
                    .Where(track => track.Size >= richFloor && track.Size <= cap).ToList();
                if (eligible.Count > 1)
                {
                    var target = eligible.Max(track => track.Size);
                    foreach (var track in eligible)
                        if (track.Size < target && target - track.Size <= tolerance) track.Size = target;
                }
            }
            if (!raw["origin"].Truthy() && entries.Count == arch["components"].AsArrayOrEmpty().Count())
            {
                var topInset = beforeInsets.GetValueOrDefault(-1);
                // Framed row-0 grids keep top margin for above-frame bypasses;
                // 3-row grids keep airy top margin; 4-col framed grids trim outer X margin
                // so the full diagram renders at ~100% 1:1 scale inside 1440x900.
                var baseMargin = axis != 0
                    ? (topInset != 0 ? 38 : (compactRows ? GridMeasures.GridTopMargin : 28))
                    : (colCount >= 4 && topInset != 0 ? 22 : GridMeasures.GridMargin);
                origin[axis] = baseMargin + topInset;
            }
            var (defaultCell, room0) = axis != 0 ? (DefaultCellH, 60d) : (DefaultCellW, 120d);
            var cellPitchBuffer = rawCell is null && rawGap is not null ? defaultCell - room0 : 0;
            var (offset, next) = (origin[axis], 0d);
            foreach (var i in indices)
            {
                var track = result.Get(i)!;
                track.Start = offset + (i - next) * ((rawCell ?? defaultCell) + (rawGap ?? breathingRoom));
                var hasBefore = beforeInsets.TryGetValue(i, out var beforeRim);
                var hasAfter = afterInsets.TryGetValue(i, out var afterRim);
                double minRim = axis != 0 ? 28 : (colCount >= 4 ? 18 : 30);
                track.Gap = rawGap is { } pitch
                    ? pitch + cellPitchBuffer
                    : track.Gap + (hasBefore || hasAfter ? Math.Max(minRim, beforeRim + afterRim) : 0);
                offset = track.Start + track.Size + track.Gap;
                next = i + 1;
            }
            return result;
        }

        var columns = Tracks(0, "col", "cellW", "gapX", fourCol ? 74 : (colCount >= 5 ? 82 : 90));
        var rows = Tracks(1, "row", "cellH", "gapY", compactRows ? 70 : (hasRichRows ? 104 : 74));
        var grid = (JsonObject)raw.DeepClone();
        grid["cols"] = cols;
        grid["origin"] = new JsonArray(origin[0], origin[1]);
        grid["columns"] = TracksJson(columns);
        grid["rows"] = TracksJson(rows);
        return new(new GridSpec(grid, columns, rows), stations);

        static JsonObject TracksJson(JsMap<double, GridTrack> tracks)
        {
            var json = new JsonObject();
            // JavaScript lists a negative key after the others.
            foreach (var (i, track) in tracks.Entries.OrderBy(entry => entry.Key < 0)) json[Js.Num(i)] = new JsonObject { ["size"] = track.Size, ["gap"] = track.Gap, ["start"] = track.Start };
            return json;
        }
    }

    public static Pt ResolveComponentPos(JsonObject component, GridSpec? grid)
    {
        if (component.Arr("pos") is { Count: 2 } pos) return new(pos[0]!.D(), pos[1]!.D());
        if (grid is null) return new(double.NaN, double.NaN);
        if (!IsInteger(component.Num("row")) || !IsInteger(component.Num("col"))) return new(double.NaN, double.NaN);
        var (row, col) = (component.Num("row")!.Value, component.Num("col")!.Value);
        if (grid.Columns is not null)
        {
            if (grid.Columns.Get(col) is not { } column || grid.Rows!.Get(row) is not { } line) return new(double.NaN, double.NaN);
            // Smaller authored boxes keep their size and share the same center
            // line as their neighbors. Explicit pitches retain top-left alignment.
            var size = component.Arr("size");
            var (width, height) = size is not null ? (size[0]!.D(), size[1]!.D()) : (column.Size, line.Size);
            return new(
                column.Start + (grid.CellW is null ? (column.Size - width) / 2 : 0),
                line.Start + (grid.CellH is null ? (line.Size - height) / 2 : 0));
        }
        var stepX = grid.CellW!.Value + grid.GapX!.Value;
        var stepY = grid.CellH!.Value + grid.GapY!.Value;
        return new(grid.OriginX + col * stepX, grid.OriginY + row * stepY);
    }

    public static void ValidateGridPlacement(JsonObject arch, GridSpec? grid, List<string> problems)
    {
        if (grid is null) return;
        if (arch.ContainsKey("layout") && arch["layout"].Str("mode") != "grid")
        {
            problems.Add("layout.mode must be \"grid\" when layout is set (free placement omits layout entirely).");
            return;
        }
        var seen = new JsMap<string, string>();
        foreach (var node in arch["components"].AsArrayOrEmpty())
        {
            var c = node as JsonObject ?? new JsonObject();
            var id = c.Str("id") ?? "undefined";
            var hasPos = c.Arr("pos") is { Count: 2 };
            var hasCell = IsInteger(c.Num("row")) && IsInteger(c.Num("col"));
            if (hasPos) continue; // pos wins; row/col are optional hints only
            if (!hasPos && !hasCell)
            {
                problems.Add($"Component \"{id}\" needs pos [x,y] or grid row/col when layout.mode is \"grid\".");
                continue;
            }
            var row = c.Num("row")!.Value;
            var col = c.Num("col")!.Value;
            if (row < 0 || col < 0)
            {
                problems.Add($"Component \"{id}\" row/col must be non-negative integers.");
                continue;
            }
            if (col >= grid.Cols)
                problems.Add($"Component \"{id}\" col {Js.Num(col)} exceeds layout.cols {Js.Num(grid.Cols)} (valid: 0..{Js.Num(grid.Cols - 1)}).");
            var key = $"{Js.Num(row)},{Js.Num(col)}";
            if (seen.Has(key)) problems.Add($"Components \"{seen.Get(key)}\" and \"{id}\" share grid cell row {Js.Num(row)} col {Js.Num(col)}.");
            else seen.Set(key, id);
        }
    }
}
