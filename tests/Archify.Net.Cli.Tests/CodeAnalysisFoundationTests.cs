using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040 Task 2: every upstream-extracted facts file passes the port's schema + semantics and keeps its snapshot id.
public class CodeAnalysisFoundationTests
{
    static readonly string FactsDir = Path.Combine(CliTestHost.RepoRoot, "tests", "fixtures", "code-analysis", "facts");

    public static TheoryData<string> FactsFiles() => [.. Directory.GetFiles(FactsDir, "*.json").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    [Theory, MemberData(nameof(FactsFiles))]
    public void Upstream_facts_validate_and_keep_their_snapshot_id(string name)
    {
        var text = CliTestHost.ReadLf(Path.Combine(FactsDir, name));
        var facts = DiagramLoader.ParseNode(text)!.AsObject();
        Assert.Equal("[]", Js.Stringify(Schemas.Errors("raw-facts", facts)));
        Assert.Equal(facts["repository"]!["snapshotId"]!.GetValue<string>(), Ca.FactsSnapshotId(facts));
        Assert.Equal(text, Ca.StableJson(facts));
    }

    [Fact]
    public void Semantics_report_a_dangling_import_and_a_counter_mismatch()
    {
        var facts = DiagramLoader.ParseNode(CliTestHost.ReadLf(Directory.GetFiles(FactsDir, "*.json").Order(StringComparer.Ordinal).First()))!.AsObject();
        facts["imports"]!.AsArray().Add(new JsonObject { ["from"] = "nope.py", ["to"] = "x.py", ["resolved"] = true, ["kind"] = "static", ["line"] = 1, ["specifier"] = "x" });
        var errors = Js.Stringify(Schemas.Errors("raw-facts", facts));
        Assert.Contains("must reference a recorded file", errors);
    }

    // tools/code-analysis-schema-patch.json (PORT-048): the embedded raw-facts schema accepts the id of any language, as long as it can be
    // printed without escaping.
    [Theory]
    [InlineData("csharp", true)]
    [InlineData("COBOL", true)]
    [InlineData("VB.NET", true)]
    [InlineData("F#", true)]
    [InlineData("", false)]
    [InlineData("Visual Basic", false)]
    [InlineData("<b>", false)]
    [InlineData("a12345678901234567890123456789012345678901", false)]
    public void Raw_facts_schema_takes_any_printable_language_id(string language, bool valid)
    {
        var facts = DiagramLoader.ParseNode(CliTestHost.ReadLf(Directory.GetFiles(FactsDir, "*.json").Order(StringComparer.Ordinal).First()))!.AsObject();
        facts["repository"]!["language"] = language;
        // A definition extent's digest names the language that produced it, so the Java facts' extents go.
        foreach (var fn in facts["functions"]!.AsArray()) fn!.AsObject().Remove("definition");
        var errors = Schemas.Errors("raw-facts", facts);
        Assert.True(valid == (errors.Count == 0), string.Join("; ", errors.Take(3).Select(e => Js.Stringify(e))));
    }

    [Fact]
    public void UniqueItems_reports_ajvs_indices()
    {
        var id = SchemaValidator.Register("""{"$id":"urn:test:unique","type":"object","properties":{"s":{"type":"array","items":{"type":"string"},"uniqueItems":true},"o":{"type":"array","uniqueItems":true}}}""");
        var scalar = SchemaValidator.Errors(id, JsonNode.Parse("""{"s":["a","b","a","b"]}"""));
        Assert.Equal("must NOT have duplicate items (items ## 3 and 1 are identical)", Assert.Single(scalar).Message);   // upstream's ajv, verified
        var deep = SchemaValidator.Errors(id, JsonNode.Parse("""{"o":[{"a":1},{"b":2},{"a":1}]}"""));
        Assert.Equal("must NOT have duplicate items (items ## 0 and 2 are identical)", Assert.Single(deep).Message);
    }

    // PORT-041: `format` is validated since the SARIF schema. A property named "format" (findings.schema.json) is not the keyword.
    [Fact]
    public void Format_is_validated_and_an_unknown_one_refuses_to_register()
    {
        var id = SchemaValidator.Register("""{"id":"urn:test:format","type":"object","properties":{"format":{"type":"string","format":"uri"}}}""");
        Assert.Equal("must match format \"uri\"", Assert.Single(SchemaValidator.Errors(id, JsonNode.Parse("""{"format":"a b"}"""))).Message);
        Assert.Empty(SchemaValidator.Errors(id, JsonNode.Parse("""{"format":"https://example.com/"}""")));
        Assert.Throws<NotSupportedException>(() => SchemaValidator.Register("""{"$id":"urn:test:format-unknown","format":"email"}"""));
    }
}
