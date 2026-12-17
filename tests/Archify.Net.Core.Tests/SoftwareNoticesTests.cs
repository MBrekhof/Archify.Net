using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Archify.Net.Shared;
using Xunit;

namespace Archify.Net.Tests;

// renderers/shared/software-notices.mjs at v3.3.5. The expected length and hash are Node's: `softwareNoticesHtml`
// imported from upstream, written by tools/capture-fixtures.mjs to tests/fixtures/js/software-notices.json.
public class SoftwareNoticesTests
{
    static string Upstream(string name) => File.ReadAllText(Fixtures.Upstream(name), new UTF8Encoding(false));

    [Fact]
    public void Script_equals_upstreams_bytes()
    {
        var expected = JsonNode.Parse(File.ReadAllText(Fixtures.Fixture("js/software-notices.json")))!;
        var html = SoftwareNotices.Script(SoftwareNotices.Text(Upstream));
        var bytes = Encoding.UTF8.GetBytes(html);
        Assert.Equal(expected["length"]!.GetValue<int>(), bytes.Length);
        Assert.Equal(expected["sha256"]!.GetValue<string>(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Assert.Equal(html, SoftwareNotices.Html);   // the seam is on: this assembly renders with upstream's block (PORT-034)
    }

    [Fact]
    public void Script_round_trips_and_cannot_close_its_element()
    {
        var ls = ((char)0x2028).ToString();   // a JS line terminator: JSON.stringify leaves it as is
        var text = SoftwareNotices.Text(name => name == "NOTICE" ? "a </script><b> " + ls + " \"q\" \\ \n\n" : "x\n");
        Assert.Equal("NOTICE\na </script><b> " + ls + " \"q\" \\\n\nLICENSE\nx\n\nLICENSE-MIT\nx\n\nTHIRD_PARTY_NOTICES.md\nx", text);
        var html = SoftwareNotices.Script(text);
        const string open = "<script type=\"application/json\" id=\"archify-software-notices\">", close = "</script>";
        Assert.StartsWith(open, html);
        Assert.EndsWith(close, html);
        var json = html[open.Length..^close.Length];
        Assert.DoesNotContain("<", json);
        Assert.Equal(text, JsonSerializer.Deserialize<string>(json));
    }

    [Fact]
    public void Template_gets_the_script_before_its_first_head_end_only()
    {
        Assert.Equal("<head>a[N]\n</head><body></head>", SoftwareNotices.InTemplate("<head>a</head><body></head>", "[N]"));
        Assert.Equal("no head", SoftwareNotices.InTemplate("no head", "[N]"));
    }

    // JS `String.replace` with a string replacement expands `$&`, `$1`, `$$`…; InTemplate does not. Safe while no notice
    // file holds a `$`: upstream's, and the port's own (repo root, PORT-034).
    [Fact]
    public void Notice_files_hold_no_dollar_sign() =>
        Assert.All(SoftwareNotices.Files, name =>
        {
            Assert.DoesNotContain("$", Upstream(name));
            Assert.DoesNotContain("$", File.ReadAllText(Path.Combine(Fixtures.RepoRoot, name)));
        });

    [Fact]
    public void A_rendered_diagram_carries_the_script_once_before_head_end()
    {
        var diagram = ArchifyNet.Render(DiagramType.Architecture, DiagramLoader.Parse(Resources.Example("web-app.architecture.json")));
        Assert.Null(diagram.Error);
        var at = diagram.Html.IndexOf(SoftwareNotices.Html, StringComparison.Ordinal);
        Assert.True(at > 0);
        Assert.Equal(at + SoftwareNotices.Html.Length, diagram.Html.IndexOf("\n</head>", StringComparison.Ordinal));
        Assert.Equal(-1, diagram.Html.IndexOf("<script type=\"application/json\" id=\"archify-software-notices\">", at + 10, StringComparison.Ordinal));
    }
}
