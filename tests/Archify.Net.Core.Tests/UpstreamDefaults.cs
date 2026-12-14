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
