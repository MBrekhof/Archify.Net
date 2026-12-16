using System.Text.Json.Nodes;

namespace Archify.Net;

sealed record ChainDirection(string Opposite, bool Vertical, bool Reverse);

// straight-chain-placement.mjs at v3.3.5.
static class StraightChainPlacement
{
    static readonly Dictionary<string, ChainDirection> Directions = new()
    {
        ["left"] = new("right", false, true),
        ["right"] = new("left", false, false),
        ["top"] = new("bottom", true, true),
        ["bottom"] = new("top", true, false),
    };

    static ChainDirection? Lookup(string? side) => side is not null ? Directions.GetValueOrDefault(side) : null;

    // `edge.via?.length`: truthy for a non-empty array or string.
    static bool HasVia(JsonObject edge) => edge["via"] switch
    {
        JsonArray via => via.Count > 0,
        JsonValue value when value.TryGetValue<string>(out var text) => text.Length > 0,
        _ => false,
    };

    public static ChainDirection? StraightChainPlacementDirection(List<AutoNode> items, List<AutoEdge> edges)
    {
        // A directed chain can rotate or reverse as a unit without changing which
        // cards are neighbors. Pins still anchor the resolved chain after placement;
        // frame boxes, branches and cycles keep the ordinary placement path.
        if (items.Any(item => item.Children is not null) || edges.Count != items.Count - 1) return null;
        var sources = new HashSet<AutoNode>();
        var targets = new HashSet<AutoNode>();
        ChainDirection? direction = null;
        foreach (var edge in edges)
        {
            if (sources.Contains(edge.From) || targets.Contains(edge.To)) return null;
            sources.Add(edge.From);
            targets.Add(edge.To);
            var conn = edge.Conn;
            if (conn.Str("route") != "straight" || HasVia(conn) || (!conn["fromSide"].Truthy() && !conn["toSide"].Truthy())) continue;
            var candidate = conn["fromSide"].Truthy() ? Lookup(conn.Str("fromSide"))
                : Lookup(Lookup(conn.Str("toSide"))?.Opposite);
            if (candidate is null || (conn["toSide"].Truthy() && candidate.Opposite != conn.Str("toSide"))) return null;
            if (direction is not null && candidate != direction) return null;
            direction = candidate;
        }
        return direction;
    }
}
