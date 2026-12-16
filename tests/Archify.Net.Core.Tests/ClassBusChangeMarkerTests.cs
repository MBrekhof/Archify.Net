using System.Text.RegularExpressions;
using Xunit;
namespace Archify.Net.Tests;

// PORT-026 T2: upstream v3.3.5 render-class.mjs:355-357 iterates the busPaths Map's [relationship, points] entries, so a
// change-marked bus member references `cl-triangle-start-<change>` and no such marker is defined (docs/deviations.md).
// The golden is Node's own <svg>; the port differs from it only by the marker definitions it adds.
public class ClassBusChangeMarkerTests
{
    static readonly Regex MarkerUrl = new("marker-(?:start|end)=\"url\\(#([^)]*)\\)\"");
    static readonly Regex MarkerDef = new("<marker id=\"([^\"]*)\"");
    static readonly Regex MarkerBlock = new("\n          <marker id=\"([^\"]*)\"[^\n]*\n[^\n]*\n          </marker>");

    [Fact]
    public void Bus_change_markers_are_defined_and_the_rest_equals_node()
    {
        var input = Fixtures.Fixture("diagrams/class-bus-change-marker.class.json");
        var result = ArchifyNet.Render(DiagramTypes.Parse("class"), DiagramLoader.Parse(Fixtures.Lf(input)));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var start = result.Html.IndexOf("<svg viewBox=", StringComparison.Ordinal);
        var drawn = result.Html[start..result.Html.IndexOf("</svg>", start, StringComparison.Ordinal)] + "</svg>\n";
        var node = Fixtures.Lf(Fixtures.Fixture("diagrams/class-bus-change-marker.class.svg"));

        // Every marker a path or swatch references is defined.
        var defined = MarkerDef.Matches(drawn).Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Empty(MarkerUrl.Matches(drawn).Select(m => m.Groups[1].Value).Where(id => !defined.Contains(id)).Distinct());

        // Node's golden shows the defect: the bus marker is referenced and missing.
        Assert.Contains("url(#cl-triangle-start-added)", node);
        Assert.DoesNotContain("<marker id=\"cl-triangle-start-added\"", node);

        // Removing the definitions Node lacks gives Node's SVG byte for byte.
        var nodeDefined = MarkerDef.Matches(node).Select(m => m.Groups[1].Value).ToHashSet();
        var added = new List<string>();
        var withoutAdded = MarkerBlock.Replace(drawn, m =>
        {
            if (nodeDefined.Contains(m.Groups[1].Value)) return m.Value;
            added.Add(m.Groups[1].Value);
            return "";
        });
        Assert.Equal(["cl-triangle-start-added"], added);
        Assert.Equal(node, withoutAdded);
    }
}
