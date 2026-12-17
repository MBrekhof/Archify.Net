using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Archify.Net.Shared;
using Xunit;
namespace Archify.Net.Tests;

// Decision 8 (PORT-014): the port's pages carry no feedback footer unless the input asks for one. The goldens are Node's
// unmodified output, footer included, so every test in this assembly renders with upstream's default. PORT-034: the same for
// the software-notices block, which carries upstream's four files here and the port's in a real run.
static class UpstreamDefaults
{
    internal static readonly string UpstreamNotices = SoftwareNotices.FromDirectory(Path.Combine(Fixtures.RepoRoot, "upstream"));

    [ModuleInitializer]
    internal static void Use()
    {
        TemplateWriter.FeedbackLinksWhenAbsent = true;
        SoftwareNotices.Override = UpstreamNotices;
    }
}

[CollectionDefinition(nameof(PortDefaultsCollection), DisableParallelization = true)]
public class PortDefaultsCollection;

// The public default, with the seams switched back for the duration; the collection runs alone.
[Collection(nameof(PortDefaultsCollection))]
public sealed class FeedbackLinksDefaultTests : IDisposable
{
    public FeedbackLinksDefaultTests() => (TemplateWriter.FeedbackLinksWhenAbsent, SoftwareNotices.Override) = (false, null);
    public void Dispose() => (TemplateWriter.FeedbackLinksWhenAbsent, SoftwareNotices.Override) = (true, UpstreamDefaults.UpstreamNotices);

    static string Page(bool? feedbackLinks)
    {
        var diagram = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Upstream("examples/agent-tool-call.workflow.json")));
        if (feedbackLinks is { } value) diagram["meta"]!["feedback_links"] = value;
        var result = ArchifyNet.Render(DiagramType.Workflow, diagram);
        Assert.Null(result.Error);
        return result.Html;
    }

    [Fact] public void Absent_means_no_footer()
    {
        var page = Page(null);
        Assert.DoesNotContain("mailto:", page);
        Assert.DoesNotContain("<footer class=\"page-feedback", page);
        Assert.DoesNotContain("ARCHIFY:FEEDBACK", page);
        Assert.Equal(Page(false), page);
    }

    [Fact] public void True_gives_upstreams_footer()
    {
        var page = Page(true);
        Assert.Contains("mailto:", page);
        Assert.DoesNotContain("ARCHIFY:FEEDBACK", page);
        Assert.True(page.Length > Page(false).Length);
    }

    // The explainer colophon (render.mjs:140-143): star pill, feedback menu and upstream's e-mail address only when asked.
    static string Explainer(bool? feedbackLinks)
    {
        var document = JsonNode.Parse("""
            {"schema_version":1,"diagram_type":"explainer","meta":{"id":"feedback","title":"Why?","locale":"en"},"answer":{"summary":"Because."},
             "panels":[{"id":"p","title":"How?","blocks":[{"id":"b","type":"prose","text":"Like this."}]}],"sources":[]}
            """)!.AsObject();
        if (feedbackLinks is { } value) document["meta"]!["feedback_links"] = value;
        return ExplainerRender.Render(document, new());
    }

    static void NoFeedback(string page)
    {
        foreach (var part in new[] { "mailto:", "2801884530@qq.com" }) Assert.DoesNotContain(part, page);
        var footer = Footer(page);   // reader.css and reader.js name the classes
        foreach (var part in new[] { "colophon-star", "data-feedback-menu", "colophon-has-feedback" }) Assert.DoesNotContain(part, footer);
        Assert.Contains("<div class=\"colophon-aside\"><p class=\"colophon-facts\"><span>1 panel</span></p></div></div>", footer);
        Assert.Contains("\"feedback\":{\"trigger\":\"Feedback\"", page);   // the reader words carry it whatever the colophon shows
    }

    [Fact] public void Explainer_absent_means_no_feedback_links()
    {
        NoFeedback(Explainer(null));
        Assert.Equal(Footer(Explainer(false)), Footer(Explainer(null)));   // the pages differ only in the document (its revision)
    }

    static string Footer(string page) => page[page.IndexOf("<footer>", StringComparison.Ordinal)..page.IndexOf("</footer>", StringComparison.Ordinal)];

    [Fact] public void Explainer_true_gives_upstreams_colophon()
    {
        var page = Explainer(true);
        foreach (var part in new[] { "<div class=\"colophon colophon-has-feedback\">", "id=\"colophon-star-tip\"", "data-feedback-menu", "href=\"mailto:2801884530@qq.com?subject=Archify%20feedback\"" })
            Assert.Contains(part, page);
    }

    [Fact] public void Explainer_false_means_no_feedback_links() => NoFeedback(Explainer(false));

    // The pages committed under showcase/explainer (`archify deliver explainer <case>.archify.md <case>.html --quality standard`)
    // are the port's render of their drafts at the public default, so the published pages carry no upstream e-mail address.
    // Parity with Node for the same drafts is pinned by the `showcase` group of ExplainerParityTests.Matches_node (upstream's
    // default there). PORT-030 (C12).
    [Theory]
    [InlineData("first-rental")]
    [InlineData("p99-tail-latency")]
    [InlineData("tls-first-visit")]
    [InlineData("finalize-delivery")]
    public void Showcase_pages_are_the_ports_render_of_their_drafts(string name)
    {
        var dir = Path.Combine(Fixtures.RepoRoot, "showcase", "explainer");
        var draft = Path.Combine(dir, name + ".archify.md");
        var rendered = ArchifyNet.RenderExplainer(File.ReadAllText(draft), new(draft, QualityProfile.Standard, PageDirectory: dir));
        Assert.Null(rendered.Error);
        var committed = Fixtures.Lf(Path.Combine(dir, name + ".html"));
        foreach (var part in new[] { "mailto:", "2801884530@qq.com" }) Assert.DoesNotContain(part, committed);
        foreach (var part in new[] { "colophon-star", "data-feedback-menu", "colophon-has-feedback" }) Assert.DoesNotContain(part, Footer(committed));
        var (expected, actual) = (ExplainerParityTests.NormalizePage(rendered.Html), ExplainerParityTests.NormalizePage(committed));
        if (expected != actual) Assert.Fail(ParityTests.FirstDifference(expected, actual));
    }

    // PORT-034: the port's pages carry the port's four files (repo root), whose NOTICE names Archify.Net.
    [Fact] public void Notices_block_carries_the_ports_four_files()
    {
        Assert.Equal(SoftwareNotices.FromDirectory(Fixtures.RepoRoot), SoftwareNotices.Html);
        Assert.NotEqual(UpstreamDefaults.UpstreamNotices, SoftwareNotices.Html);
        const string open = "<script type=\"application/json\" id=\"archify-software-notices\">";
        var text = System.Text.Json.JsonSerializer.Deserialize<string>(SoftwareNotices.Html[open.Length..^"</script>".Length])!;
        Assert.Equal(SoftwareNotices.Text(name => File.ReadAllText(Path.Combine(Fixtures.RepoRoot, name))), text);
        Assert.Contains("Archify.Net", text);
    }

    // The port's page is the seam's (upstream's block) with that one block swapped, so nothing else in <head> differs.
    static void SwappedOnce(Func<string> render)
    {
        SoftwareNotices.Override = UpstreamDefaults.UpstreamNotices;
        var upstreamPage = render();
        SoftwareNotices.Override = null;
        var portPage = render();
        var at = upstreamPage.IndexOf(UpstreamDefaults.UpstreamNotices, StringComparison.Ordinal);
        Assert.True(at > 0);
        Assert.Equal(-1, upstreamPage.IndexOf(UpstreamDefaults.UpstreamNotices, at + 1, StringComparison.Ordinal));
        Assert.Equal(upstreamPage[..at] + SoftwareNotices.Html + upstreamPage[(at + UpstreamDefaults.UpstreamNotices.Length)..], portPage);
    }

    [Fact] public void Diagram_page_carries_the_ports_block() => SwappedOnce(() => Page(null));

    [Fact] public void Explainer_page_carries_the_ports_block() => SwappedOnce(() => Explainer(null));

    [Fact] public void Only_an_architecture_with_a_repository_keeps_the_diagnosis_blocks()
    {
        Assert.DoesNotContain("ARCHIFY:DIAGNOSIS", Page(null));
        var catalog = new LocaleCatalog();
        string Apply(bool diagramButton) => TemplateWriter.Apply(Resources.Text("assets/template.html"), "T", null, "", "", null, "classic", null, catalog,
            diagramButton: diagramButton);
        var (with, without) = (Apply(true), Apply(false));
        Assert.DoesNotContain("ARCHIFY:", with);
        Assert.DoesNotContain("ARCHIFY:", without);
        Assert.True(with.Length > without.Length);
    }
}
