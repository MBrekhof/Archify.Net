using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace Archify.Net.Cli.Finalize;

// largestWaterfallGap (finalize.mjs): the longest stretch of a measured span that its direct children leave unattributed.
static class WaterfallGap
{
    // A number as its shortest decimal text, so that the quarter test is exact: 5000.1 - 5000 is not 0.1 in doubles.
    readonly record struct Dec(BigInteger Num, int Scale)
    {
        public static Dec Of(double value)
        {
            var text = Js.Num(value).Split("e");
            var dot = text[0].IndexOf(".", StringComparison.Ordinal);
            var fraction = dot < 0 ? 0 : text[0].Length - dot - 1;
            return new(BigInteger.Parse(text[0].Replace(".", ""), CultureInfo.InvariantCulture),
                fraction - (text.Length > 1 ? int.Parse(text[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) : 0));
        }
        public BigInteger At(int scale) => Num * BigInteger.Pow(10, scale - Scale);
        public static Dec operator +(Dec a, Dec b) => Math.Max(a.Scale, b.Scale) is var scale ? new(a.At(scale) + b.At(scale), scale) : default;
    }

    static bool IsAtLeastQuarter(Dec gapStart, Dec gapEnd, Dec parentStart, Dec parentEnd)
    {
        Dec[] parts = [gapStart, gapEnd, parentStart, parentEnd];
        var scale = parts.Max(part => part.Scale);
        return 4 * (gapEnd.At(scale) - gapStart.At(scale)) >= parentEnd.At(scale) - parentStart.At(scale);
    }

    readonly record struct Edge(double Value, Dec Exact);

    sealed class Span
    {
        public required JsonObject Source;
        public Edge Start, End;
        public List<(Edge Start, Edge End)> Children = [];
        public Edge? IncompleteStart;
    }

    static string Key(JsonNode? id) => id is null ? "" : Js.Stringify(id);
    static double? Finite(JsonObject span, string key) => span.Num(key) is { } value && double.IsFinite(value) ? value : null;

    // Only completed direct children bound an internal gap. Incomplete children
    // extend as lower bounds from their start, so they trim or suppress later
    // unattributed intervals without fabricating an end.
    public static JsonObject? Largest(JsonNode? candidate)
    {
        if ((candidate as JsonObject)?["spans"] is not JsonArray spans) return null;
        var completed = new JsMap<string, Span>();
        var incomplete = new List<(string Parent, Edge Start)>();
        foreach (var source in spans.OfType<JsonObject>())
        {
            if (Finite(source, "start") is not { } startValue) continue;
            var start = new Edge(startValue, Dec.Of(startValue));
            if (Finite(source, "end") is { } end)
            {
                if (end >= startValue) completed.Set(Key(source["id"]), new() { Source = source, Start = start, End = new(end, Dec.Of(end)) });
            }
            else if (Finite(source, "duration") is { } duration)
            {
                if (startValue + duration >= startValue)
                    completed.Set(Key(source["id"]), new() { Source = source, Start = start, End = new(startValue + duration, start.Exact + Dec.Of(duration)) });
            }
            else incomplete.Add((Key(source["parent"]), start));
        }
        foreach (var span in completed.Values)
        {
            if (completed.Get(Key(span.Source["parent"])) is not { } parent || parent.End.Value <= parent.Start.Value) continue;
            if (span.End.Value == span.Start.Value)
            {
                if (span.Start.Value >= parent.Start.Value && span.Start.Value <= parent.End.Value) parent.Children.Add((span.Start, span.Start));
                continue;
            }
            var start = span.Start.Value >= parent.Start.Value ? span.Start : parent.Start;
            var end = span.End.Value <= parent.End.Value ? span.End : parent.End;
            if (end.Value > start.Value) parent.Children.Add((start, end));
        }
        foreach (var (parentId, at) in incomplete)
        {
            if (completed.Get(parentId) is not { } parent || parent.End.Value <= parent.Start.Value || at.Value >= parent.End.Value) continue;
            var start = at.Value >= parent.Start.Value ? at : parent.Start;
            if (parent.IncompleteStart is not { } earlier || start.Value < earlier.Value) parent.IncompleteStart = start;
        }

        JsonObject? largest = null;
        double longest = 0;
        foreach (var span in completed.Values)
        {
            if (span.End.Value <= span.Start.Value || span.Children.Count < 2) continue;
            Js.Sort(span.Children, (a, b) => a.Start.Value - b.Start.Value is var d && d != 0 ? d : a.End.Value - b.End.Value);
            var parentDuration = span.End.Value - span.Start.Value;
            var coveredUntil = span.Children[0].End;
            foreach (var child in span.Children.Skip(1))
            {
                var gapEnd = span.IncompleteStart is { } open && open.Value < child.Start.Value ? open : child.Start;
                var duration = gapEnd.Value - coveredUntil.Value;
                if (duration > 0 && IsAtLeastQuarter(coveredUntil.Exact, gapEnd.Exact, span.Start.Exact, span.End.Exact) && duration > longest)
                {
                    longest = duration;
                    largest = new JsonObject { ["parentId"] = span.Source["id"]?.DeepClone() };
                    if (span.Source.TryGetPropertyValue("name", out var name)) largest["parentLabel"] = name?.DeepClone();
                    (largest["start"], largest["end"], largest["duration"], largest["parentDuration"]) = (coveredUntil.Value, gapEnd.Value, duration, parentDuration);
                    largest["unit"] = ((candidate["meta"] as JsonObject)?["unit"])?.DeepClone() ?? "ms";
                    largest["share"] = duration / parentDuration;
                }
                if (child.End.Value > coveredUntil.Value) coveredUntil = child.End;
            }
        }
        return largest;
    }
}
