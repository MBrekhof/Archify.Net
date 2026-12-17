using System.Runtime.CompilerServices;
using Archify.Net.Shared;

namespace Archify.Net.Mcp.Tests;

// Decision 8 (PORT-014): the fixtures are Node's unmodified output, feedback footer included, so every test in this assembly
// renders with upstream's default. The port's own default is pinned by Core's FeedbackLinksDefaultTests. PORT-034: the same
// for the software-notices block, which carries upstream's four files here and the port's in a real run.
static class UpstreamDefaults
{
    [ModuleInitializer]
    internal static void Use()
    {
        TemplateWriter.FeedbackLinksWhenAbsent = true;
        SoftwareNotices.Override = SoftwareNotices.FromDirectory(Path.Combine(McpTestHost.RepoRoot, "upstream"));
    }
}
