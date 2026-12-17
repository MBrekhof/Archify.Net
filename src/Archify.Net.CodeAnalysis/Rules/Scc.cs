using System.Text.Json.Nodes;

namespace Archify.Net.CodeAnalysis;

// evaluate/rules/coupling/scc.mjs: iterative Tarjan traversal over integer ids, so dependency depth never consumes the
// call stack. Returns the cyclic components (size > 1, or a self-edge with includeSelf), each sorted, ordered by first member.
public static class Scc
{
    public static List<List<string>> CyclicComponents(IEnumerable<string> nodeList, IReadOnlyList<JsonObject> edges, bool includeSelf = false)
    {
        var ids = new Dictionary<string, int>();
        var nodes = new List<string>();
        foreach (var node in nodeList) if (ids.TryAdd(node, ids.Count)) nodes.Add(node);
        var n = nodes.Count;
        var rowPtr = new int[n + 1];
        var self = includeSelf ? new bool[n] : null;
        int Id(JsonObject edge, string key) => edge.Str(key) is { } name && ids.TryGetValue(name, out var id)
            ? id : throw new InvalidOperationException("SCC edge endpoint is outside the node scope");
        foreach (var edge in edges)
        {
            int from = Id(edge, "from"), to = Id(edge, "to");
            rowPtr[from + 1]++;
            if (self is not null && from == to) self[from] = true;
        }
        for (var i = 1; i < rowPtr.Length; i++) rowPtr[i] += rowPtr[i - 1];
        var cursor = rowPtr[..n];
        var colIdx = new int[edges.Count];
        foreach (var edge in edges) colIdx[cursor[Id(edge, "from")]++] = Id(edge, "to");
        var indices = new int[n];
        var low = new int[n];
        var active = new bool[n];
        var stack = new int[n];
        var frames = new int[n];
        var components = new List<List<string>>();
        int index = 0, stackSize = 0, depth = 0;
        void Enter(int node)
        {
            // Zero is unvisited; discovery numbers start at one.
            indices[node] = low[node] = ++index;
            cursor[node] = rowPtr[node];
            active[node] = true; stack[stackSize++] = node;
            frames[depth++] = node;
        }
        for (var start = 0; start < n; start++)
        {
            if (indices[start] != 0) continue;
            Enter(start);
            while (depth > 0)
            {
                var node = frames[depth - 1];
                if (cursor[node] < rowPtr[node + 1])
                {
                    var target = colIdx[cursor[node]++];
                    if (indices[target] == 0) Enter(target);
                    else if (active[target]) low[node] = Math.Min(low[node], indices[target]);
                    continue;
                }
                depth--;
                if (depth > 0)
                {
                    var parent = frames[depth - 1];
                    low[parent] = Math.Min(low[parent], low[node]);
                }
                if (low[node] == indices[node])
                {
                    var end = stackSize;
                    int member;
                    do { member = stack[--stackSize]; active[member] = false; } while (member != node);
                    if (end - stackSize > 1 || (self?[node] ?? false))
                    {
                        var component = new List<string>();
                        for (var at = stackSize; at < end; at++) component.Add(nodes[stack[at]]);
                        Js.SortDefault(component);
                        components.Add(component);
                    }
                }
            }
        }
        Js.Sort(components, (a, b) => Ca.CompareText(a[0], b[0]));
        return components;
    }
}
