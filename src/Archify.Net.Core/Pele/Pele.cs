using System.Text.Json.Nodes;

namespace Archify.Net;

// archify's render options (charts.mjs:28) as typed fields, plus the `config` record merged under each chart's own.
internal sealed record PeleOptions(double Padding, double FontSize, bool Links, bool Images, JsonObject Config);

// core.ts RenderResult as charts.mjs reads it (links are never read: `links: false`).
internal sealed record PeleRenderResult(string Svg, double Width, double Height, string Type);

// What core.ts gives a diagram's parse(): the entity-encoded source ending in "\n", the merged config and the front-matter
// title. `Map` leads `Source`'s offsets back to the fence (the appended "\n" is past its last character).
internal sealed record PreprocessedInput(string Source, JsonObject Config, string? Title, SourceMap Map);

// What core.ts parse() returns for a pie, with the merged config render(model) reads back (its WeakMap entry).
internal sealed record PieParsed(PieModel Model, JsonObject Config);

// core.ts:130 `{ ...options, responsive, icons }`; there is no icon resolver (Label.cs).
internal sealed record PeleRenderContext(PeleOptions Options, bool Responsive);

// core.ts Diagram: register(...) is replaced by Pele's fixed table. `Section` is the config key read for useMaxWidth
// (e.g. "xyChart"); null means the type's own id. Render is parse + render, as core.ts runs them back to back.
internal interface IPeleDiagram
{
    string Id { get; }
    string? Section { get; }
    PeleRenderResult Render(PreprocessedInput input, PeleRenderContext context);
}

// core.ts: detectType and render for the six chart types archify registers (charts.mjs:9).
internal static partial class Pele
{
    // Mermaid's default maxTextSize, and Pele's output limit (core.ts:34,37).
    const int DefaultLimit = 50000;
    const int DefaultOutputLimit = 4_000_000;

    // pie, xychart, quadrantChart, sankey, radar, venn: each lands with its own PORT-008 task (5-10).
    static readonly Dictionary<string, IPeleDiagram> Diagrams = new IPeleDiagram[] { new PieDiagram(), new XyChartDiagram(), new QuadrantChartDiagram(), new SankeyDiagram(), new RadarDiagram(), new VennDiagram() }.ToDictionary(diagram => diagram.Id, StringComparer.Ordinal);

    public static string? DetectType(string text) => Detect.Run(Preprocess.Run(text).Text);

    // core.ts:120-138 over parseSource (:62-84). Throws PeleException.
    public static PeleRenderResult Render(string text, PeleOptions options) => Guarded(() =>
    {
        var (type, diagram, input) = Prepare(text, options.Config);
        var rendered = Located(input, () => diagram.Render(input, Context(options, input.Config, diagram.Section ?? type)));
        return Limited(rendered) with { Type = type };
    });

    // core.ts parse(text) with no options (charts.mjs:42 parses pie only): the chart's own config, and the model that
    // render(model) draws. Throws PeleException.
    public static PieParsed ParsePie(string text) => Guarded(() =>
    {
        var (type, _, input) = Prepare(text, new JsonObject());
        if (type != "pie") throw new InvalidOperationException($"ParsePie got a {type} chart.");   // charts.mjs parses only what detectType calls pie
        return new PieParsed(Located(input, () => Pie.Build(Pie.Parse(input.Source), input.Title)), input.Config);
    });

    // core.ts parse(text) of an xychart (charts.mjs compileExplainerChart): only the model is read.
    public static XyChart.XyChartDb ParseXyChart(string text) => Guarded(() =>
    {
        var (_, _, input) = Prepare(text, new JsonObject());
        return Located(input, () =>
        {
            var db = new XyChart.XyChartDb { Title = input.Title };
            XyChart.Parse(input.Source, db);
            return db;
        });
    });

    // core.ts render(model, options): the config is the one parse() merged, never options.config (core.ts et()).
    public static PeleRenderResult Render(PieParsed parsed, PeleOptions options) =>
        Guarded(() => Limited(Pie.Render(parsed.Model, parsed.Config, Context(options, parsed.Config, "pie"))));

    static T Guarded<T>(Func<T> run)
    {
        try { return run(); }
        catch (JsRangeError)
        {   // core.ts:43-50 guarded()
            throw new PeleException("Diagram is nested too deeply.", "limit");
        }
    }

    // parseSource (core.ts:62-84) up to the diagram's parse.
    static (string Type, IPeleDiagram Diagram, PreprocessedInput Input) Prepare(string text, JsonObject extra)
    {
        if (text.Length > DefaultLimit) throw new PeleException($"Diagram source is longer than the limit of {DefaultLimit} characters.", "limit");
        var pre = Preprocess.Run(text);
        var type = Detect.Run(pre.Text) ?? throw new PeleException("No diagram type detected for the given text.", "unsupported-diagram");
        if (!Diagrams.TryGetValue(type, out var diagram)) throw new PeleException($"Diagram type \"{type}\" is not supported yet.", "unsupported-diagram");
        // None of the six types sets keepComments, so parse() gets the comment-free text (core.ts:81-82).
        var (source, origin) = Preprocess.EncodeEntities(pre.Text, pre.Origin);
        return (type, diagram, new PreprocessedInput(source + "\n", Spread(extra, pre.Config), pre.Title, new SourceMap(text, origin)));
    }

    static T Located<T>(PreprocessedInput input, Func<T> run)
    {
        try { return run(); }
        catch (PeleException error) when (error.At is int at) { throw error.Located(input.Map.Line(at)); }   // SourceMap
    }

    static PeleRenderContext Context(PeleOptions options, JsonObject config, string section)
    {
        var fixedWidth = config[section] is JsonObject o && o["useMaxWidth"] is JsonValue v && v.TryGetValue<bool>(out var b) && !b;   // === false
        return new PeleRenderContext(options, !fixedWidth);
    }

    static PeleRenderResult Limited(PeleRenderResult rendered) => rendered.Svg.Length > DefaultOutputLimit
        ? throw new PeleException($"Diagram output is longer than the limit of {DefaultOutputLimit} characters.", "limit")
        : rendered;

    // `{ ...extra, ...pre.config }` (core.ts:80): a shallow spread, so a chart's own `xyChart` replaces archify's whole object.
    static JsonObject Spread(JsonObject extra, JsonObject own)
    {
        var config = new JsonObject();
        foreach (var (key, value) in extra) config[key] = value?.DeepClone();
        foreach (var (key, value) in own) config[key] = value?.DeepClone();
        return config;
    }
}
