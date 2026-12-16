namespace Archify.Net;

// renderers/shared/node-collections.mjs (archify 3.3.5): the authored node array of each native diagram schema.
internal static class NodeCollections
{
    static readonly Dictionary<string, string> Collections = new(StringComparer.Ordinal)
    {
        ["architecture"] = "components", ["workflow"] = "nodes", ["sequence"] = "participants", ["dataflow"] = "nodes", ["lifecycle"] = "states",
        ["erd"] = "entities", ["tree"] = "nodes", ["class"] = "types", ["timeline"] = "events", ["waterfall"] = "spans",
    };

    /// <summary>NODE_COLLECTIONS[diagramType]; null for a type without one.</summary>
    internal static string? Of(string diagramType) => Collections.GetValueOrDefault(diagramType);
}
