using System.Text.Json.Nodes;
using Xunit;
namespace Archify.Net.Tests;

// PORT-032 Task 0: reference-repair.mjs's pure functions against tests/fixtures/js/reference-repair.json (probes stubbed).
public class ReferenceRepairTests
{
    static readonly JsonObject Fx = DiagramLoader.Parse(Fixtures.Lf(Fixtures.Fixture("js/reference-repair.json")));
    static string S(JsonNode? node) => node is null ? "null" : Js.Stringify(node);

    // A fixture diagnostic; one without `supportedFixes` is a raw detail object.
    static Diagnostic Diag(JsonNode? node)
    {
        var o = node!.AsObject();
        var has = o.ContainsKey("supportedFixes");
        return new Diagnostic(o.Str("code")!, Severity.Error, o.Str("message")!, o.Obj("subject")!.DeepClone().AsObject(),
            o.Obj("evidence")!.DeepClone().AsObject(), has ? [.. o.Arr("supportedFixes")!.Select(f => (string)f!)] : [], null) { FixesOmitted = !has };
    }

    static List<Diagnostic> Diags(JsonNode? list) => [.. list!.AsArray().Select(Diag)];

    static JsonArray Out(IEnumerable<Diagnostic> diagnostics) => [.. diagnostics.Select(d => (JsonNode)new JsonObject
    {
        ["subject"] = d.Subject.DeepClone(), ["evidence"] = d.Evidence.DeepClone(),
        ["supportedFixes"] = d.FixesOmitted ? null : new JsonArray([.. d.SupportedFixes.Select(f => (JsonNode?)f)]),
    })];

    static List<RepairChange> Changes(JsonNode? list) => [.. list!.AsArray().Select(node =>
        new RepairChange(node.Str("op")!, node.Str("path")!, node!.AsObject()["value"]?.DeepClone()))];

    // The fixture's `accept`: true, false, or the JSON texts of the accepted change sets.
    static Func<IReadOnlyList<RepairChange>, bool> Stub(JsonNode? accept, JsonArray calls) => changes =>
    {
        calls.Add(RepairChange.ToJson(changes));
        var text = S(RepairChange.ToJson(changes));
        return accept is JsonArray list ? list.Any(entry => (string)entry! == text) : accept!.GetValue<bool>();
    };

    static List<Diagnostic> Pick(List<Diagnostic> diagnostics, JsonNode? indices) => [.. indices!.AsArray().Select(i => diagnostics[(int)i!.GetValue<double>()])];

    [Fact] public void OneEditAway_matches_node()
    {
        foreach (var row in Fx["oneEdit"]!.AsArray())
            Assert.True((bool)row![2]! == ReferenceCandidates.OneEditAway((string)row[0]!, (string)row[1]!), $"{row[0]} / {row[1]}");
    }

    [Fact] public void ApplyRepairChanges_matches_node()
    {
        foreach (var row in Fx["apply"]!.AsArray())
        {
            var doc = row!["doc"]!.DeepClone().AsObject();
            ReferenceRepair.ApplyRepairChanges(doc, Changes(row["changes"]));
            Assert.Equal(S(row["out"]), S(doc));
        }
    }

    [Fact] public void JointEditList_matches_node()
    {
        foreach (var row in Fx["jointEdits"]!.AsArray())
            Assert.Equal((string)row![1]!, ReferenceRepair.JointEditList(Changes(row[0])));
    }

    [Fact] public void AddVerifiedSceneRepair_matches_node()
    {
        var diagram = Fx.Obj("diagram")!;
        foreach (var row in Fx["scene"]!.AsArray())
        {
            var diagnostics = Diags(row!["diagnostics"]);
            ReferenceRepair.AddVerifiedSceneRepair(diagram, diagnostics, "test-kind", Changes(row["changes"]), (string)row["condition"]!,
                row["affected"] is null ? null : Pick(diagnostics, row["affected"]),
                row["primary"] is null ? null : diagnostics[(int)row["primary"]!.GetValue<double>()]);
            Assert.True(S(row["out"]) == S(Out(diagnostics)), (string)row["name"]!);
        }
    }

    [Fact] public void AddReferenceBundles_matches_node()
    {
        var diagram = Fx.Obj("diagram")!;
        foreach (var row in Fx["bundles"]!.AsArray())
        {
            var diagnostics = Diags(row!["diagnostics"]);
            var calls = new JsonArray();
            var accept = row["accept"]!.GetValue<bool>();
            var verifiedEvidence = row["verifiedEvidence"] is not null;
            var repeated = ReferenceRepair.AddReferenceBundles(diagram, "nodes", diagnostics,
                diagnostic => new ReferenceRepair.ReferenceSite(diagnostic.Evidence.Str("id"), diagnostic.Evidence.Str("suffix"),
                    verifiedEvidence ? id => new JsonObject { ["verifiedIds"] = new JsonArray(id), ["seen"] = true } : null),
                "node", row.AsObject().ContainsKey("verifiedField") ? null : "verifiedNodeId",
                (changes, mutate) =>
                {
                    var copy = diagram.DeepClone().AsObject();
                    mutate(copy, changes);
                    calls.Add(new JsonObject { ["changes"] = RepairChange.ToJson(changes), ["edited"] = copy["edges"]!.DeepClone() });
                    return accept;
                },
                bundleDistinctIds: row["bundleDistinctIds"]?.GetValue<bool>() ?? true);
            var name = (string)row["name"]!;
            Assert.True(S(row["calls"]) == S(calls), $"{name} calls");
            Assert.True(S(row["repeated"]) == S(new JsonArray([.. diagnostics.Select((d, i) => (d, i)).Where(p => repeated.Contains(p.d)).Select(p => (JsonNode)(double)p.i)])), $"{name} repeated");
            Assert.True(S(row["out"]) == S(Out(diagnostics)), $"{name} out");
        }
    }

    [Fact] public void GroupedReferenceDiagnostics_matches_node()
    {
        foreach (var row in Fx["grouped"]!.AsArray())
        {
            var diagnostics = Diags(row!["diagnostics"]);
            var grouped = ReferenceRepair.GroupedReferenceDiagnostics(diagnostics,
                diagnostic => diagnostic.Evidence.ContainsKey("id") ? new ReferenceRepair.ReferenceSite(diagnostic.Evidence.Str("id")) : null);
            Assert.Equal(S(row["grouped"]), S(new JsonArray([.. diagnostics.Select((d, i) => (d, i)).Where(p => grouped.Contains(p.d)).Select(p => (JsonNode)(double)p.i)])));
        }
    }

    [Fact] public void AddEndpointReferenceRepairs_matches_node()
    {
        foreach (var row in Fx["endpoints"]!.AsArray())
        {
            var diagnostics = Diags(row!["diagnostics"]);
            var calls = new JsonArray();
            var accept = row["accept"]!.AsArray().Select(id => (string)id!).ToHashSet();
            IReadOnlySet<Diagnostic>? skip = row["skip"] is null ? null : new HashSet<Diagnostic>(Pick(diagnostics, row["skip"]), ReferenceEqualityComparer.Instance);
            ReferenceRepair.AddEndpointReferenceRepairs(diagnostics, "workflow", [.. row["ids"]!.AsArray().Select(id => (string)id!)], row.Str("skipped"),
                (candidates, index, field) =>
                {
                    calls.Add(new JsonArray("verify", new JsonArray([.. candidates.Select(c => (JsonNode?)c)]), (double)index, field));
                    return accept.Contains(candidates[0]);
                },
                (eligible, index, field, otherId) =>
                {
                    var info = new JsonObject { ["index"] = (double)index, ["field"] = field };
                    if (otherId is not null) info["otherId"] = otherId;
                    calls.Add(new JsonArray("rank", new JsonArray([.. eligible.Select(c => (JsonNode?)c)]), info));
                    return eligible.Reverse();
                },
                row["allowSelfEdges"] is not null, skip);
            var name = (string)row["name"]!;
            Assert.True(S(row["calls"]) == S(calls), $"{name} calls");
            Assert.True(S(row["out"]) == S(Out(diagnostics)), $"{name} out");
        }
    }

    [Fact] public void Card_backed_repairs_match_node()
    {
        foreach (var row in Fx["cards"]!.AsArray())
        {
            var diagnostics = Diags(row!["diagnostics"]);
            var calls = new JsonArray();
            var diagram = row["diagram"]!.AsObject();
            JsonNode? result = null;
            if ((string)row["kind"]! == "sublabel")
            {
                result = ReferenceRepair.AddCardBackedSublabelRepair(diagram, "nodes", diagnostics, "node", Stub(row["accept"], calls),
                    row["affected"] is null ? null : Pick(diagnostics, row["affected"]));
            }
            else
            {
                var fits = row["fits"]?.GetValue<bool>() ?? true;
                ReferenceRepair.AddCardBackedLabelRepair(diagram, "nodes", diagnostics, "node", (_, _) => fits, Stub(row["accept"], calls));
            }
            var name = (string)row["name"]!;
            Assert.True(S(row["result"]) == S(result), $"{name} result");
            Assert.True(S(row["calls"]) == S(calls), $"{name} calls");
            Assert.True(S(row["out"]) == S(Out(diagnostics)), $"{name} out");
        }
    }

    [Fact] public void AddFixedLegendRepair_matches_node()
    {
        var diagram = Fx.Obj("diagram")!;
        foreach (var row in Fx["legends"]!.AsArray())
        {
            var diagnostics = new List<Diagnostic> { new("legend", Severity.Error, "legend at /meta/legend", new JsonObject { ["path"] = "/meta/legend" }, [], [], null) };
            var calls = new JsonArray();
            var height = row!["height"] is JsonValue v && v.TryGetValue<string>(out var text) ? Js.ToNumber(text) : row["height"]!.GetValue<double>();
            ReferenceRepair.AddFixedLegendRepair(diagram, diagnostics[0], height, Stub(row["accept"], calls));
            Assert.Equal(S(row["calls"]), S(calls));
            Assert.Equal(S(row["out"]), S(Out(diagnostics)));
        }
    }

    [Fact] public void Scene_size_and_endpoint_search_match_node()
    {
        foreach (var row in Fx["search"]!.AsArray())
        {
            var doc = row!["doc"]!.AsObject();
            Assert.Equal(row["size"]!.GetValue<double>(), ReferenceCandidates.ReferenceSceneSize(doc));
            var (ids, skipped) = ReferenceRepair.EndpointReferenceSearch(doc, doc.ContainsKey("nodes") ? "nodes" : "components");
            var search = new JsonObject { ["ids"] = new JsonArray([.. ids.Select(id => (JsonNode?)id)]) };
            if (skipped is not null) search["repairSearchSkipped"] = skipped;
            Assert.Equal(S(row["search"]), S(search));
            Assert.Equal(row["probe"]![0]!.GetValue<bool>(), ReferenceRepair.CanProbeSceneRepairs(doc, true));
            Assert.Equal(row["probe"]![1]!.GetValue<bool>(), ReferenceRepair.CanProbeSceneRepairs(doc, false));
        }
    }
}
