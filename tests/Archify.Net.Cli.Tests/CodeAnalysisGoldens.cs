using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;

namespace Archify.Net.Cli.Tests;

// tools/capture-code-analysis-fixtures.mjs cases: { tree, files, setup, steps: [{ args, facts, exit, stdout, stderr, written } | { edit } | { set }] }.
// `written` maps work-dir-relative paths (outside repo/) to the text the step created or changed, with the work dir as <WORK>.
public sealed record CaStep(string Case, int Index, string[] Args, string? FactsId, int Exit, string Stdout, string Stderr, JsonObject Written, JsonObject CaseFiles)
{
    public override string ToString() => $"{Case}#{Index}";

    public string? Option(string name) { var i = Array.IndexOf(Args, name); return i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null; }

    public JsonObject Facts() => CodeAnalysisGoldens.Facts(FactsId!);

    // The merged config the step ran with: defaults, or defaults + the case's --config file.
    public JsonObject Config()
    {
        var name = Option("--config");
        if (name is null) return Archify.Net.CodeAnalysis.Config.Defaults();
        return Archify.Net.CodeAnalysis.Config.Merge(Archify.Net.CodeAnalysis.Config.Defaults(), DiagramLoader.ParseNode(CaseFiles[name]!.GetValue<string>()))!.AsObject();
    }

    // A golden document this step wrote, e.g. Golden("module-graph") reads <out>/module-graph.json; null when not (re)written.
    public string? Golden(string document)
    {
        var outDir = Option("--out");
        return outDir is null ? null : Written[$"{outDir}/{document}.json"]?.GetValue<string>();
    }
}

public static class CodeAnalysisGoldens
{
    public static readonly string Root = Path.Combine(CliTestHost.RepoRoot, "tests", "fixtures", "code-analysis");

    public static JsonObject Facts(string id) => DiagramLoader.ParseNode(CliTestHost.ReadLf(Path.Combine(Root, "facts", id + ".json")))!.AsObject();

    // The stage theories evaluate a golden graph without its tree, so the cases whose config reads tool reports (`external`, PORT-041)
    // are for the replay only, and so are the pages (`prepare`, PORT-042) and what reads a finished run (PORT-038).
    public static IEnumerable<string> CaseNames(bool external = false) =>
        from dir in external ? new[] { "external", "prepare", "task", "question", "change" } : new[] { "run", "rules", "review", "diagram", "errors", "output", "help" }
        from file in Directory.GetFiles(Path.Combine(Root, dir), "*.json").Order(StringComparer.Ordinal)
        select $"{dir}/{Path.GetFileNameWithoutExtension(file)}";

    public static JsonObject Case(string name) => DiagramLoader.ParseNode(CliTestHost.ReadLf(Path.Combine(Root, name + ".json")))!.AsObject();

    public static IEnumerable<CaStep> Steps(string name)
    {
        var doc = Case(name);
        var index = 0;
        foreach (var node in doc["steps"]!.AsArray())
        {
            index++;
            if (node!["args"] is not JsonArray args) continue;
            yield return new CaStep(name, index, [.. args.Select(a => a!.GetValue<string>())], node["facts"]?.GetValue<string>(),
                (int)node["exit"]!.GetValue<double>(), node["stdout"]!.GetValue<string>(), node["stderr"]!.GetValue<string>(),
                node["written"]!.AsObject(), doc["files"]!.AsObject());
        }
    }

    // Every step that wrote the named output document, for stage-level golden theories.
    public static IEnumerable<CaStep> StepsWriting(string document) =>
        CaseNames().SelectMany(Steps).Where(step => step.FactsId is not null && step.Golden(document) is not null);
}
