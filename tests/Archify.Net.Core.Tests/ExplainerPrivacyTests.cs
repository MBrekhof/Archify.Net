using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Archify.Net.Tests;

// What a shared explainer page may carry (upstream test/explainer-privacy-trim.test.mjs and explainer-home-prefix.test.mjs), and the
// style text of a native diagram that must stay inside its style element. Windows paths, as the goldens.
public class ExplainerPrivacyTests
{
    const string Cited = "const a = 1;\nreturn a;", Series = "xychart-beta\n  x-axis [\"Mon\", \"Tue\"]\n  bar \"p50\" [10, 12]";
    static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
    static string Plain(JsonNode? entry) => Encoding.UTF8.GetString(Convert.FromBase64String(entry.Str("contentBase64")!));

    static JsonObject Bundle(string baseDir) => new()
    {
        ["schemaVersion"] = 1, ["kind"] = "archify-explainer-prepared", ["sourceText"] = "DRAFT", ["sourceMap"] = new JsonObject(),
        ["sourcePath"] = "C:\\Users\\someone\\secret\\draft.json", ["inputPath"] = "C:\\Users\\someone\\AppData\\draft.json",
        ["diagnostics"] = new JsonArray(new JsonObject { ["message"] = "DRAFT" }), ["baseDir"] = baseDir,
        ["document"] = new JsonObject { ["meta"] = new JsonObject { ["id"] = "unit" }, ["panels"] = new JsonArray() },
        ["source"] = new JsonObject { ["sha256"] = ExplainerBundle.Hash("DRAFT"), ["bytes"] = 5 },
        ["preparedSources"] = new JsonObject
        {
            ["sources"] = new JsonObject { ["svc"] = new JsonObject { ["path"] = "src/service.js", ["text"] = Cited, ["sha256"] = ExplainerBundle.Hash("WHOLE FILE"), ["bytes"] = 10 } },
            ["charts"] = new JsonObject { ["chart1"] = Series },
        },
        ["preparedDiagrams"] = new JsonObject { ["diagrams"] = new JsonObject() },
        ["dependencies"] = new JsonArray(Entry("repository", "svc", "src/service.js", "WHOLE FILE"), Entry("data", "chart1", "data/latency.csv", "day,p50,note\nMon,10,PRIVATE\n"),
            Entry("data", "secret", "C:\\Users\\someone\\.aws\\credentials", "x")),
    };
    static JsonObject Entry(string kind, string id, string path, string content) => new()
    {
        ["kind"] = kind, ["id"] = id, ["path"] = path, ["sha256"] = ExplainerBundle.Hash(content), ["bytes"] = content.Length, ["contentBase64"] = Base64(content),
    };
    static JsonNode? Dependency(JsonObject page, string id) => page["dependencies"]!.AsArray().Single(entry => entry.Str("id") == id);

    [Fact] public void A_page_carries_cited_lines_and_plotted_values_only()
    {
        var page = ExplainerRender.PortableBundle(Bundle("C:\\work\\project"), "C:\\work\\project");
        foreach (var key in new[] { "sourceText", "sourceMap", "sourcePath", "inputPath", "diagnostics" }) Assert.False(page.ContainsKey(key), key);
        Assert.True((bool)page["draftOmitted"]!);
        Assert.Equal(Cited, Plain(Dependency(page, "svc")));
        Assert.Equal(ExplainerBundle.Hash(Cited), page["preparedSources"]!["sources"]!["svc"].Str("sha256"));
        Assert.Equal(Series, Plain(Dependency(page, "chart1")));
        Assert.True((bool)Dependency(page, "chart1")!["series"]!);
        Assert.Equal("src/service.js", Dependency(page, "svc").Str("path"));
        Assert.Equal(ExplainerBundle.Digest(page), page.Str("digest"));
        // No folder to be relative to: the draft stays out all the same.
        Assert.False(ExplainerRender.PortableBundle(Bundle("C:\\work\\project"), null).ContainsKey("sourceText"));
    }

    [Theory]
    [InlineData("C:\\work\\project", "C:\\Users\\someone\\.aws\\credentials", null)]   // climbs into a home the page is not in
    [InlineData("C:\\work\\project", "c:\\uSeRs\\Someone\\x.csv", null)]
    [InlineData("C:\\work\\project", "..\\..\\Users\\someone\\x.csv", null)]
    [InlineData("C:\\Users\\other\\out", "C:\\Users\\someone\\x.csv", null)]
    [InlineData("C:\\Users\\some", "C:\\Users\\someone\\x.csv", null)]   // the longer name is another home
    [InlineData("C:\\Users\\Someone\\out", "C:\\users\\someone\\data\\x.csv", "../data/x.csv")]   // the same home
    [InlineData("C:\\work\\project", "C:\\work\\data\\x.csv", "../data/x.csv")]   // no home
    [InlineData("C:\\work\\project", "D:\\data\\x.csv", null)]   // another volume
    [InlineData("C:\\work\\project", "C:\\work\\project", ".")]
    [InlineData("C:\\work\\project", "data\\x.csv", "data/x.csv")]
    public void A_path_into_another_home_is_left_out(string directory, string path, string? expected)
    {
        var bundle = Bundle(path);
        bundle["dependencies"]![1]!["path"] = path;
        var page = ExplainerRender.PortableBundle(bundle, directory);
        Assert.Equal(expected, page.Str("baseDir"));
        Assert.Equal(expected, Dependency(page, "chart1").Str("path"));
    }

    [Theory]
    [InlineData(".a{fill:red}</style ><img src=x onerror=alert(1)>{}")]
    [InlineData(".a{content:\"<</style>/style><img src=x onerror=alert(1)>\"}")]
    [InlineData(".a{content:\"</st/**/yle><img src=x onerror=alert(1)>\"}")]
    [InlineData(".a{content:\"</STYLE/><img src=x onerror=alert(1)>\"}")]
    public void Style_text_cannot_close_its_style_element(string css) =>
        Assert.DoesNotMatch("(?i)</style[\\s/>]", ExplainerRender.ScopeNativeCss($"<style>{css}</style>", ".p", "p-"));

    [Fact] public void A_less_than_sign_in_a_style_text_stays() =>
        Assert.Contains("content:\"a < b </styles>\"", ExplainerRender.ScopeNativeCss("<style>.a{content:\"a < b </styles>\"}</style>", ".p", "p-"));
}
