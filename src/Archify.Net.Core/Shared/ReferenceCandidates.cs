using System.Text.Json.Nodes;

namespace Archify.Net;

// reference-repair.mjs:17-72 at v3.3.5: the pure candidate search behind the evidence of missing-parent and unknown-lane.
// ponytail: the probing and the repair bundles of that file are PORT-032 (verified repair).
public static class ReferenceCandidates
{
    const int RepairLimit = 200;

    public static bool OneEditAway(string left, string right)
    {
        if (left == right || Math.Abs(left.Length - right.Length) > 1) return false;
        if (left.Length > right.Length) (left, right) = (right, left);
        var prefix = 0;
        while (prefix < left.Length && left[prefix] == right[prefix]) prefix++;
        if (left.Length != right.Length) return left.AsSpan(prefix).SequenceEqual(right.AsSpan(prefix + 1));
        return left.AsSpan(prefix + 1).SequenceEqual(right.AsSpan(prefix + 1))
            || (prefix + 1 < left.Length && left[prefix] == right[prefix + 1] && left[prefix + 1] == right[prefix]
                && left.AsSpan(prefix + 2).SequenceEqual(right.AsSpan(prefix + 2)));
    }

    public static int ReferenceSceneSize(JsonObject diagram)
    {
        var total = diagram.Sum(entry => entry.Key != "cards" && entry.Value is JsonArray list ? list.Count : 0);
        if (total > RepairLimit) return total;
        // `.length` of whatever `wraps` is: an array, or a string before the schema gate has run.
        return total + (diagram["boundaries"] as JsonArray ?? []).Sum(boundary => (boundary as JsonObject)?["wraps"] switch
        {
            JsonArray wraps => wraps.Count,
            JsonValue text when text.TryGetValue<string>(out var s) => s.Length,
            _ => 0,
        });
    }

    // `ids` in declaration order. A null `missing` is upstream's undefined: the one declared id, if there is exactly one.
    public static Func<string?, List<string>> For(IReadOnlyCollection<string> ids, int sceneSize) => missing =>
        sceneSize > RepairLimit || ids.Count > RepairLimit ? []
        : missing is not null ? [.. ids.Where(id => OneEditAway(missing, id))]
        : ids.Count == 1 ? [.. ids] : [];

    // `parentById`: every declared id with its parent (null for none). A candidate whose own ancestry loops, is ambiguous or
    // leaves the tree is no parent to offer.
    public static Func<string?, string?, List<string>> ForParents(JsMap<string, string?> parentById, IReadOnlySet<string> duplicateIds, int sceneSize)
    {
        var findMatches = For([.. parentById.Keys], sceneSize);
        return (childId, childParent) => findMatches(childParent).Where(id =>
        {
            var seen = new HashSet<string?> { childId };
            for (string? current = id; current is not null; current = parentById.Get(current))
            {
                if (seen.Contains(current) || duplicateIds.Contains(current) || !parentById.Has(current)) return false;
                seen.Add(current);
            }
            return true;
        }).ToList();
    }
}
