using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// PORT-032 (C14): the failure receipts of tools/v335-seeds/capture-c14.mjs, `c14-<name>.<type>.json` with its
// `.expected.json` beside it in tests/fixtures/diagrams. One row per expected file, so wave tasks add seeds without a manifest.
public class C14ReceiptTests
{
    public static TheoryData<string> Receipts()
    {
        var rows = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Fixtures.Fixture("diagrams"), "c14-*.expected.json").Order(StringComparer.Ordinal))
            rows.Add(Path.GetFileName(file)[..^".expected.json".Length]);
        // ponytail: xunit refuses a theory without rows; the sentinel stands until the first seed lands.
        if (rows.Count == 0) rows.Add("");
        return rows;
    }

    [Theory, MemberData(nameof(Receipts))]
    public void C14_failure_receipts_match_upstream(string name)
    {
        if (name.Length == 0) return;
        var type = DiagramTypes.Parse(name[(name.LastIndexOf('.') + 1)..]);
        var diagram = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Fixture($"diagrams/{name}.json")));
        var expected = JsonNode.Parse(Fixtures.Lf(Fixtures.Fixture($"diagrams/{name}.expected.json")))!;
        ParityTests.AssertReceipt(expected, ArchifyNet.Render(type, diagram));
    }
}
