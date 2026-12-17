using System.Text.RegularExpressions;
using Xunit;
namespace Archify.Net.Tests;

// PORT-026 T2: upstream v3.3.5 renderMarkerDefs (render-class.mjs:347-371) leaves markers undefined that the SVG references
// (docs/deviations.md, "Fixed upstream defects"):
// - a change-marked hierarchy-bus member: :355 iterates the busPaths Map's [relationship, points] entries, so
//   `cl-triangle-start-<change>` is never defined;
// - a legend swatch's plain marker (`cl-open`, ...) when no unmarked relationship of that kind uses it: every relationship of
//   the kind is change-marked, or `legend.mode: all` lists a kind the model does not use.
// The port defines them. Each row's golden is Node's own <svg>; the port differs from it only by the added definitions.
public class ClassMarkerDefinitionTests
{
    // V335 seed rows whose Node golden has the defect; ParityTests.V335SvgTargets leaves them out and the theory below pins them.
    public static readonly HashSet<string> KnownDeviationSvgs =
    [
        "tests/goldens/v335-svg/c8-members.class.svg",
        "tests/goldens/v335-svg/c8-labels.class.svg",
    ];

    static readonly Regex MarkerUrl = new("marker-(?:start|end)=\"url\\(#([^)]*)\\)\"");
    static readonly Regex MarkerDef = new("<marker id=\"([^\"]*)\"");
    static readonly Regex MarkerBlock = new("\n          <marker id=\"([^\"]*)\"[^\n]*\n[^\n]*\n          </marker>");

    public static TheoryData<string, string, string[]> Rows => new()
    {
        { "tests/fixtures/diagrams/class-bus-change-marker.class.json", "tests/fixtures/diagrams/class-bus-change-marker.class.svg", ["cl-triangle-start-added"] },
        { "tests/fixtures/diagrams/class-legend-all-markers.class.json", "tests/fixtures/diagrams/class-legend-all-markers.class.svg", ["cl-open", "cl-diamond-filled", "cl-diamond-hollow"] },
        { "tests/fixtures/diagrams/v335-c8-members.class.json", "tests/goldens/v335-svg/c8-members.class.svg", ["cl-triangle-start-removed"] },
        { "tests/fixtures/diagrams/v335-c8-labels.class.json", "tests/goldens/v335-svg/c8-labels.class.svg", ["cl-open"] },
    };

    [Fact]
    public void Every_known_deviation_svg_is_pinned_here() =>
        Assert.Subset(Rows.Select(row => (string)row[1]).ToHashSet(), KnownDeviationSvgs);

    [Theory, MemberData(nameof(Rows))]
    public void Referenced_markers_are_defined_and_the_rest_equals_node(string input, string svg, string[] added)
    {
        var result = ArchifyNet.Render(DiagramTypes.Parse("class"), DiagramLoader.Parse(Fixtures.Lf(Path.Combine(Fixtures.RepoRoot, input))));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var start = result.Html.IndexOf("<svg viewBox=", StringComparison.Ordinal);
        var drawn = result.Html[start..result.Html.IndexOf("</svg>", start, StringComparison.Ordinal)] + "</svg>\n";
        var node = Fixtures.Lf(Path.Combine(Fixtures.RepoRoot, svg));

        // Every marker a path or swatch references is defined.
        var defined = MarkerDef.Matches(drawn).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Empty(MarkerUrl.Matches(drawn).Select(m => m.Groups[1].Value).Where(id => !defined.Contains(id)).Distinct());

        // Node's golden shows the defect: each added marker is referenced there and not defined.
        foreach (var id in added)
        {
            Assert.Contains($"url(#{id})", node);
            Assert.DoesNotContain($"<marker id=\"{id}\"", node);
        }

        // Removing the definitions Node lacks gives Node's SVG byte for byte.
        var nodeDefined = MarkerDef.Matches(node).Select(m => m.Groups[1].Value).ToHashSet();
        var removed = new List<string>();
        var withoutAdded = MarkerBlock.Replace(drawn, m =>
        {
            if (nodeDefined.Contains(m.Groups[1].Value)) return m.Value;
            removed.Add(m.Groups[1].Value);
            return "";
        });
        Assert.Equal(added, removed);
        Assert.Equal(node, withoutAdded);
    }
}
