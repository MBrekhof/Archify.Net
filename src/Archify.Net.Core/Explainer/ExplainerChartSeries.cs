namespace Archify.Net;

// archify 3.5.0 explainer/chart-series.mjs: one plan owns the orientation and the mark of each value column.
internal sealed record ChartSeriesPlan(bool Horizontal, IReadOnlyList<string> Kinds, string? Code = null, string? Message = null, string? Example = null)
{
    public bool Ok => Code is null;

    const string SeriesExample = "@chart type=bar data=latency.csv x=day y=p50,p99 series=bar,line";
    const string OrientationExample = "@chart type=bar data=latency.csv x=day y=p50 orientation=horizontal";
    static ChartSeriesPlan Series(string message) => new(false, [], "chart-series", message, SeriesExample);
    static ChartSeriesPlan Orientation(string message) => new(false, [], "chart-orientation", message, OrientationExample);

    /// <summary>chartSeriesPlan: a null <paramref name="orientation"/> or <paramref name="series"/> is undefined. The schema admits only a list
    /// of strings, so upstream's test for anything else has no counterpart.</summary>
    public static ChartSeriesPlan Of(string kind, IReadOnlyList<string> y, string? orientation, IReadOnlyList<string>? series)
    {
        if (series is not null && kind == "pie") return Series("A pie chart plots one value column; series= applies to bar and line charts.");
        if (orientation is not null && kind == "pie") return Orientation("orientation=horizontal applies to bar and line charts, not pie.");
        if (series is not null)
        {
            if (series.Any(item => Js.Trim(item).Length == 0)) return Series("series= has an empty entry. Give one bar or line per value column, with no blank items.");
            if (series.Any(item => item is not ("bar" or "line"))) return Series("Each series= entry must be bar or line.");
            if (series.Count != y.Count) return Series($"series= names {series.Count} kind(s) but y= selects {y.Count} column(s); give one kind per value column.");
        }
        if (orientation is not null and not "horizontal") return Orientation("orientation= is horizontal. Omit it for a vertical chart.");
        return new(orientation is not null, series ?? [.. y.Select(_ => kind)]);
    }
}
