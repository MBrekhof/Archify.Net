using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/hub.mjs: a module that is both widely depended on and depends widely; the usual shape of a
// module that has absorbed several responsibilities. Thresholds come from config.
public static class Hub
{
    public const string Code = "coupling/hub";
    const string Dimension = "coupling", Severity = "warning";
    const double Confidence = 1.0;

    public static readonly Rule Rule = new(Code, Dimension, Severity, Confidence, null, null, (graph, config, _) => Run(graph, config));

    public static List<JsonObject> Run(JsonObject graph, JsonObject config)
    {
        // `const { fanIn: minIn = 5, fanOut: minOut = 5 } = config.rules?.coupling?.hub ?? {}`: the default replaces only a missing key.
        var hub = R.Path(config, "rules", "coupling", "hub");
        JsonNode? Setting(string field) => R.Has(hub, field) ? hub![field] : JsonValue.Create(5);
        var minInNode = Setting("fanIn");
        var minOutNode = Setting("fanOut");
        foreach (var (field, value) in new[] { ("fanIn", minInNode), ("fanOut", minOutNode) })
        {
            if (!R.IsSafeInteger(value) || value!.D() < 0)
                throw Ca.Fail("config/threshold-invalid", "Hub thresholds must be nonnegative integers.",
                    new JsonObject { ["option"] = "rules.coupling.hub." + field }, new JsonObject { ["value"] = R.Clone(value) }, "enter a nonnegative integer");
        }
        double minIn = minInNode!.D(), minOut = minOutNode!.D();
        var hubs = graph["modules"].AsArrayOrEmpty().Cast<JsonObject>().Where(m => m["fanIn"]!.D() >= minIn && m["fanOut"]!.D() >= minOut).ToList();
        if (hubs.Count == 0) return [];
        var adjacency = hubs.ToDictionary(m => m.Str("id")!, _ => (dependents: new List<string>(), dependencies: new List<string>()));
        foreach (var edge in graph["edges"].AsArrayOrEmpty())
        {
            if (adjacency.TryGetValue(edge.Str("to")!, out var target)) target.dependents.Add(edge.Str("from")!);
            if (adjacency.TryGetValue(edge.Str("from")!, out var source)) source.dependencies.Add(edge.Str("to")!);
        }
        static double Degree(JsonObject m) => m["fanIn"]!.D() + m["fanOut"]!.D();
        Js.Sort(hubs, (a, b) => Degree(b) - Degree(a) is var d and not 0 ? d : string.CompareOrdinal(a.Str("id"), b.Str("id")) < 0 ? -1 : 1);
        return [.. hubs.Select(m =>
        {
            var (dependents, dependencies) = adjacency[m.Str("id")!];
            Js.SortDefault(dependents);
            Js.SortDefault(dependencies);
            return new JsonObject
            {
                ["code"] = Code, ["dimension"] = Dimension, ["severity"] = Severity, ["confidence"] = Confidence,
                ["message"] = $"{Js.String(m["label"])} is a hub: {Js.String(m["fanIn"])} modules depend on it and it depends on {Js.String(m["fanOut"])}.",
                ["subject"] = new JsonObject { ["module"] = m.Str("id") },
                ["evidence"] = new JsonObject
                {
                    ["fanIn"] = R.Clone(m["fanIn"]), ["fanOut"] = R.Clone(m["fanOut"]), ["instability"] = R.Clone(m["instability"]),
                    ["dependents"] = Ca.Strings(dependents),
                    ["dependencies"] = Ca.Strings(dependencies),
                    ["threshold"] = new JsonObject { ["fanIn"] = minIn, ["fanOut"] = minOut },
                },
                ["supportedFixes"] = Ca.Strings([
                    "split the module by the reasons it changes; the dependents list usually clusters",
                    "move outgoing dependencies behind an interface the hub owns",
                ]),
            };
        })];
    }
}
