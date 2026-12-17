using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Archify.Net.Cli.Browser;
using Archify.Net.Shared;
using Xunit;

namespace Archify.Net.Cli.Tests;

// Decision 8 (PORT-014): the fixtures are Node's unmodified output, feedback footer included, so every test in this assembly
// renders with upstream's default. The port's own default is pinned by Core's FeedbackLinksDefaultTests. PORT-034: the same
// for the software-notices block, which carries upstream's four files here and the port's in a real run.
static class UpstreamDefaults
{
    internal static readonly string UpstreamNotices = SoftwareNotices.FromDirectory(Path.Combine(CliTestHost.RepoRoot, "upstream"));

    [ModuleInitializer]
    internal static void Use()
    {
        TemplateWriter.FeedbackLinksWhenAbsent = true;
        SoftwareNotices.Override = UpstreamNotices;
    }
}

[CollectionDefinition(nameof(PortNoticesCollection), DisableParallelization = true)]
public class PortNoticesCollection;

// The contact sheet with the port's own block (PORT-034): the seam page with upstream's block swapped, nothing else.
[Collection(nameof(PortNoticesCollection))]
public sealed class PortNoticesContactSheetTests
{
    [Fact]
    public void Contact_sheet_carries_the_ports_block()
    {
        var receipt = new JsonObject { ["containment"] = new JsonObject { ["status"] = "pass" } };
        ContactCard[] cards = [new("light", 1440, 900, true, false, "light-1440x900.png")];
        var upstreamSheet = BrowserReceipt.ContactSheetHtml("out.html", receipt, cards);
        SoftwareNotices.Override = null;
        try
        {
            var portSheet = BrowserReceipt.ContactSheetHtml("out.html", receipt, cards);
            var at = upstreamSheet.IndexOf(UpstreamDefaults.UpstreamNotices, StringComparison.Ordinal);
            Assert.True(at > 0);
            Assert.Equal(-1, upstreamSheet.IndexOf(UpstreamDefaults.UpstreamNotices, at + 1, StringComparison.Ordinal));
            Assert.NotEqual(UpstreamDefaults.UpstreamNotices, SoftwareNotices.Html);
            Assert.Equal(upstreamSheet[..at] + SoftwareNotices.Html + upstreamSheet[(at + UpstreamDefaults.UpstreamNotices.Length)..], portSheet);
        }
        finally { SoftwareNotices.Override = UpstreamDefaults.UpstreamNotices; }
    }
}
