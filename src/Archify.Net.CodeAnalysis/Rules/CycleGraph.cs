using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/cycle-graph.mjs
public static class CycleGraph
{
    // A component's first member uniquely keys its disjoint partition.
    public static Dictionary<string, List<JsonObject>> PartitionEdges(List<List<string>> components, IEnumerable<JsonObject> edges)
    {
        var owners = new Dictionary<string, string>();
        var parts = new Dictionary<string, List<JsonObject>>();
        foreach (var component in components)
        {
            parts[component[0]] = [];
            foreach (var node in component) owners[node] = component[0];
        }
        foreach (var edge in edges)
        {
            if (owners.TryGetValue(edge.Str("from")!, out var component) && owners.TryGetValue(edge.Str("to")!, out var other) && component == other)
                parts[component].Add(edge);
        }
        return parts;
    }

    // A path cites the first canonical eager edge, otherwise the first edge.
    public static Dictionary<string, Dictionary<string, JsonObject>> IndexPathEdges(IEnumerable<JsonObject> edges, HashSet<JsonObject>? eager = null)
    {
        var output = new Dictionary<string, Dictionary<string, JsonObject>>();
        foreach (var edge in edges)
        {
            var from = edge.Str("from")!;
            if (!output.TryGetValue(from, out var row)) output[from] = row = [];
            var to = edge.Str("to")!;
            if (!row.TryGetValue(to, out var previous) || (eager is not null && !eager.Contains(previous) && eager.Contains(edge))) row[to] = edge;
        }
        return output;
    }

    // Callers supply ordered neighbors inside the same component.
    public static List<string> ShortestCycle(string start, Func<string, IEnumerable<string>> targetsOf)
    {
        var previous = new Dictionary<string, string?> { [start] = null };
        var queue = new List<string> { start };
        for (var head = 0; head < queue.Count; head++)
        {
            var node = queue[head];
            foreach (var target in targetsOf(node))
            {
                if (target == start)
                {
                    var path = new List<string>();
                    for (string? at = node; at is not null; at = previous[at]) path.Add(at);
                    path.Reverse();
                    return path;
                }
                if (previous.TryAdd(target, node)) queue.Add(target);
            }
        }
        return [start];
    }
}
