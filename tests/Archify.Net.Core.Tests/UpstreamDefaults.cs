using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// Decision 8 (PORT-014): the port's pages carry no feedback footer unless the input asks for one. The goldens are Node's
// unmodified output, footer included, so every test in this assembly renders with upstream's default.
static class UpstreamDefaults
{
    [ModuleInitializer] internal static void Use() => TemplateWriter.FeedbackLinksWhenAbsent = true;
}

[CollectionDefinition(nameof(PortDefaultsCollection), DisableParallelization = true)]
public class PortDefaultsCollection;

// The public default, with the seam switched back for the duration; the collection runs alone.
[Collection(nameof(PortDefaultsCollection))]
public sealed class FeedbackLinksDefaultTests : IDisposable
{
    public FeedbackLinksDefaultTests() => TemplateWriter.FeedbackLinksWhenAbsent = false;
    public void Dispose() => TemplateWriter.FeedbackLinksWhenAbsent = true;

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
