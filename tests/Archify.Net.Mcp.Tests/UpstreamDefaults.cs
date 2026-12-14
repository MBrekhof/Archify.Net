using System.Runtime.CompilerServices;

namespace Archify.Net.Mcp.Tests;

// Decision 8 (PORT-014): the fixtures are Node's unmodified output, feedback footer included, so every test in this assembly
// renders with upstream's default. The port's own default is pinned by Core's FeedbackLinksDefaultTests.
static class UpstreamDefaults
{
    [ModuleInitializer] internal static void Use() => TemplateWriter.FeedbackLinksWhenAbsent = true;
}
