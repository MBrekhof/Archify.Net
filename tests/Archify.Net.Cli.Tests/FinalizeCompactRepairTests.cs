using System.Text.Json.Nodes;
using Archify.Net.Cli.Finalize;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-032 (C14): compactFinalizeReceipt's repair-owner preference and reference remapping (finalize.mjs:691-760), the
// three cases of T/finalize.test.mjs:614-672.
public sealed class FinalizeCompactRepairTests
{
    static JsonArray Diagnostics(JsonObject compact) => compact["diagnostics"]!.AsArray();

    [Fact]
    public void A_repair_owner_moves_ahead_of_duplicates_and_sibling_references_are_rebased()
    {
        const string fix = "If the size can change, apply the verifiedRepair bundle in diagnostics[1] together.";
        var receipt = JsonNode.Parse("""
            {"ok":false,"diagnostics":[
              {"code":"layout/size","message":"Ordinary diagnostic","subject":{"path":"/components/0/size"}},
              {"code":"layout/size","message":"Repair owner","subject":{"path":"/components/0/size"},"evidence":{"verifiedRepair":{"kind":"optional-component-size"}}},
              {"code":"layout/label","message":"Sibling","subject":{"path":"/components/0/size"},"evidence":{"verifiedRepairIndex":1},"supportedFixes":["FIX"]}]}
            """.Replace("FIX", fix))!.AsObject();
        var original = receipt.ToJsonString();
        var diagnostics = Diagnostics(FinalizeGate.Compact(receipt));
        Assert.Equal(["Repair owner", "Sibling", "Ordinary diagnostic"], diagnostics.Select(entry => (string)entry!["message"]!));
        Assert.Equal(0, (int)diagnostics[1]!["evidence"]!["verifiedRepairIndex"]!);
        Assert.Equal(fix.Replace("[1]", "[0]"), (string)diagnostics[1]!["supportedFixes"]![0]!);
        Assert.Equal(original, receipt.ToJsonString());
    }

    [Fact]
    public void Owners_referenced_by_index_and_path_are_retained_when_the_summary_is_full()
    {
        const string indexFix = "If approved, apply the verifiedRepair bundle on diagnostics[8] together.";
        const string pathFix = "If approved, apply the verifiedRepair bundle on /checks/9 together.";
        var all = new JsonArray([.. Enumerable.Range(0, 10).Select(index => (JsonNode)new JsonObject
        {
            ["code"] = $"layout/check-{index}", ["message"] = $"Failure {index}", ["subject"] = new JsonObject { ["path"] = $"/checks/{index}" },
        })]);
        all[0]!["evidence"] = new JsonObject { ["verifiedRepairIndex"] = 8 };
        all[0]!["supportedFixes"] = new JsonArray(indexFix);
        all[1]!["evidence"] = new JsonObject { ["verifiedRepairAt"] = "/checks/9" };
        all[1]!["supportedFixes"] = new JsonArray(pathFix);
        foreach (var index in new[] { 8, 9 }) all[index]!["evidence"] = new JsonObject { ["verifiedRepair"] = new JsonObject { ["kind"] = "optional-viewbox-removal" } };
        var compact = FinalizeGate.Compact(new JsonObject { ["ok"] = false, ["diagnostics"] = all });
        var diagnostics = Diagnostics(compact);
        var (byIndex, byPath) = (diagnostics[0]!, diagnostics[1]!);
        var at = (int)byIndex["evidence"]!["verifiedRepairIndex"]!;
        Assert.Equal("layout/check-8", (string)diagnostics[at]!["code"]!);
        Assert.Equal("optional-viewbox-removal", (string)diagnostics[at]!["evidence"]!["verifiedRepair"]!["kind"]!);
        Assert.Equal(indexFix.Replace("[8]", $"[{at}]"), (string)byIndex["supportedFixes"]![0]!);
        Assert.Contains(diagnostics, entry => (string?)entry!["subject"]!["path"] == (string)byPath["evidence"]!["verifiedRepairAt"]! && entry["evidence"]?["verifiedRepair"] is not null);
        Assert.Equal(pathFix, (string)byPath["supportedFixes"]![0]!);
        Assert.Equal("""{"total":10,"shown":8,"truncated":true,"omittedByCode":{"layout/check-6":1,"layout/check-7":1}}""",
            Js.Stringify(compact["diagnosticSummary"]));
    }

    [Fact]
    public void Dangling_bundle_instructions_are_removed_and_independent_advice_kept()
    {
        var compact = FinalizeGate.Compact(JsonNode.Parse("""
            {"ok":false,"diagnostics":[{"code":"layout/label","message":"Sibling","evidence":{"verifiedRepairIndex":1,"verifiedRepairAt":"/meta/viewBox","width":720},
              "supportedFixes":["If the canvas can change, apply the verifiedRepair bundle in diagnostics[1] together.",
                "If the canvas can change, apply the verifiedRepair bundle on /meta/viewBox together.","Move the label into the canvas."]}]}
            """)!.AsObject());
        var diagnostic = Diagnostics(compact)[0]!;
        Assert.Equal("""{"width":720}""", Js.Stringify(diagnostic["evidence"]));
        Assert.Equal("""["Move the label into the canvas."]""", Js.Stringify(diagnostic["supportedFixes"]));
    }
}
