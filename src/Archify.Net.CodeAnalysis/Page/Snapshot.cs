using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// overlay/page.mjs: the view of a saved run, rendered again with another review decision. A decision changes the presentation, not the
// captured analysis: the configuration is not read again and no report is imported again.
static class Snapshot
{
    public static void AssertContextMatches(JsonNode? context, JsonObject graph, JsonObject findings)
    {
        static bool One(JsonNode? n) => JsonNode.DeepEquals(n, JsonValue.Create(1));
        if (context is not JsonObject || !One(context["schema_version"]) || !context["ir"].Truthy() && context.Str("mode") != "standalone" || !context["run"].Truthy())
            throw Ca.Fail("overlay/context-invalid", "The captured view context is missing or invalid.", null, null, "re-analyze the repository to rebuild its captured view");
        if (context.AsObject().ContainsKey("inputs") && (context["inputs"].Str("graphSha256") != Ca.DocumentDigest(graph) || context["inputs"].Str("findingsSha256") != Ca.DocumentDigest(findings)))
            throw Ca.Fail("overlay/context-mismatch", "The saved view context does not match the module graph and findings.", null, null, "re-analyze the repository to regenerate the saved view together");
    }

    // renderAnalysisSnapshot without the pull-request branch (PORT-019).
    public static (string Html, JsonObject Overview) Render(string dir, string? delivered, string root, JsonObject review, bool deferSources)
    {
        JsonObject Read(string name) => Config.ReadJsonInput(Path.Join(dir, name), "review view")!.AsObject();
        JsonObject facts = Read("raw-facts.json"), graph = Read("module-graph.json"), findings = Read("findings.json");
        Ca.AssertFactsMatch(findings, facts, "overlay/snapshot-mismatch");
        var context = Read("view-context.json");
        AssertContextMatches(context, graph, findings);
        var previousDir = Path.Join(dir, "..", "analysis.previous");
        var previous = Verification.SameRepository(dir, previousDir) ? Review.LoadPrevious(Path.Join(previousDir, "findings.json")) as JsonObject : null;
        var run = context["run"]!.DeepClone().AsObject();
        Prepare.Complete(run, findings, Review.SavedReviewFor(review, findings)!, Verification.Contexts(previous, findings, () => facts, Verification.ReadHistory(dir)));
        return Overlay.Build(context["ir"] as JsonObject, delivered is null ? null : Config.ReadUtf8(delivered), graph, facts, findings, context["map"] as JsonObject, root, run,
            deferSources ? Output.CapturedSourceWriter(dir) : null);
    }

    // Each file is complete even when a later one fails.
    public static void Write(string dir, string html, JsonObject overview, JsonObject review)
    {
        foreach (var (name, contents) in new[] { ("review.json", Ca.StableJson(review)), ("overview.json", Ca.StableJson(overview)), ("repo.analysis.html", html) })
        {
            var target = Path.Join(dir, name);
            var temporary = $"{target}.next-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}";
            try
            {
                File.WriteAllText(temporary, contents, new UTF8Encoding(false));
                File.Move(temporary, target, overwrite: true);
            }
            finally { File.Delete(temporary); }
        }
    }
}
