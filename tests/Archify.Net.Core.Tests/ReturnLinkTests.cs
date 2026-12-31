using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// meta.return (upstream v3.5.0, diagram-semantics.mjs:118-161 and utils.mjs:237-267), through the whole render.
public class ReturnLinkTests
{
    static RenderResult Render(JsonNode? link, string? locale = null)
    {
        var diagram = DiagramLoader.Parse(Resources.Example("web-app.architecture.json"));
        if (link is not null) diagram["meta"]!["return"] = link;
        if (locale is not null) diagram["meta"]!["locale"] = locale;
        return ArchifyNet.Render(DiagramType.Architecture, diagram);
    }

    [Fact]
    public void Without_a_link_the_section_is_gone()
    {
        var html = Render(null).Html;
        Assert.DoesNotContain("ARCHIFY:RETURN", html);
        Assert.DoesNotContain("[RETURN", html);
        Assert.DoesNotContain("id=\"btn-return\"", html);
    }

    [Theory]
    [InlineData(null, "Close")]
    [InlineData("ja", "閉じる")]
    public void Without_a_label_the_button_has_the_locales_close_text(string? locale, string text)
    {
        var html = Render(new JsonObject { ["href"] = "index.html" }, locale).Html;
        Assert.Contains("<button id=\"btn-return\" type=\"button\" data-return-href=\"index.html\" title=\"index.html\">", html);
        Assert.Contains($"<span>{text}</span>\n</button>", html);
        Assert.DoesNotContain("ARCHIFY:RETURN", html);
        Assert.DoesNotContain("[RETURN", html);
    }

    [Fact]
    public void A_label_is_escaped_and_never_read_as_a_catalog_token()
    {
        var html = Render(new JsonObject { ["href"] = "a?b=1&c=$&", ["label"] = "{{i18n:viewer.common.close}} $& <b>" }).Html;
        Assert.Contains("<span>{{i18n:viewer.common.close}} $&amp; &lt;b&gt;</span>", html);
        Assert.Contains("data-return-href=\"a?b=1&amp;c=$&amp;\" title=\"a?b=1&amp;c=$&amp;\"", html);
    }

    [Theory]
    [InlineData("https://example.com:65536/")]
    [InlineData("http://[::1/")]
    public void An_href_no_browser_can_open_is_refused(string href)
    {
        var result = Render(new JsonObject { ["href"] = href });
        Assert.Equal("", result.Html);
        var diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "return/invalid-href");
        Assert.Equal("/meta/return/href is not a URL a browser can open", diagnostic.Message);
        Assert.Equal("{\"diagramType\":\"architecture\",\"path\":\"/meta/return/href\"}", Js.Stringify(diagnostic.Subject));
        Assert.Equal(href, diagnostic.Evidence!["href"]!.GetValue<string>());
        Assert.Equal(["use an http(s) URL with a valid host and port, or a relative path"], diagnostic.SupportedFixes);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("//host/share")]
    [InlineData("a b")]
    public void Other_schemes_and_host_paths_fail_the_schema(string href) =>
        Assert.Contains(Render(new JsonObject { ["href"] = href }).Diagnostics, d => d.Code.StartsWith("schema/", StringComparison.Ordinal));
}
