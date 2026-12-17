using System.Text.Json.Nodes;
using Xunit;

namespace Archify.Net.Tests;

// PORT-025 plan decision 4: the dataflow compiler's stage-row searches and buildWithBypass decisions against Node
// (tools/capture-fixtures.mjs `?c7model`, fixtures/js/dataflow-model.json). Each input renders through the public API with
// DataflowModelRecorder set; the recorder writes the fixture's shape, compared with Js.Stringify.
public class DataflowModelTests
{
    static readonly JsonNode Fx = JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture("js/dataflow-model.json")))!;

    public static IEnumerable<object[]> Inputs() => Fx["stageRows"]!.AsArray().Concat(Fx["bypass"]!.AsArray())
        .Select(row => row!["input"]!.GetValue<string>()).Distinct().Select(input => new object[] { input });

    [Theory, MemberData(nameof(Inputs))]
    public void Compile_matches_Node(string input)
    {
        var recorder = new DataflowModelRecorder(input);
        var diagram = JsonNode.Parse(Fixtures.Lf(Path.Combine(Fixtures.RepoRoot, input)))!;
        DataflowModelRecorder.Current.Value = recorder;
        try { ArchifyNet.Render(DiagramType.Dataflow, diagram); }
        finally { DataflowModelRecorder.Current.Value = null; }

        var stageRows = new JsonArray([.. Fx["stageRows"]!.AsArray().Where(row => row!["input"]!.GetValue<string>() == input).Select(row => row!.DeepClone())]);
        Assert.Equal(Js.Stringify(stageRows), Js.Stringify(recorder.StageRows));
        var bypass = Fx["bypass"]!.AsArray().SingleOrDefault(row => row!["input"]!.GetValue<string>() == input)?["compiles"] ?? new JsonArray();
        Assert.Equal(Js.Stringify(bypass), Js.Stringify(recorder.Compiles));
    }
}
