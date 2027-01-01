using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/evidence.mjs: is what a task cites still what the working tree contains? Per location, per finding and for the whole task:
// valid, changed, missing or unverifiable. A location's hash covers the cited lines, so an edit above only moves it; a finding's
// digest covers everything the rule read. Reads files inside the root only; runs nothing.
static partial class Evidence
{
    const int MaxDigestCandidates = 64;

    static int Rank(string status) => status switch { "valid" => 0, "unverifiable" => 1, "changed" => 2, _ => 3 };
    static string Worst(IEnumerable<string> statuses) => statuses.Aggregate("valid", (a, b) => Rank(b) > Rank(a) ? b : a);

    // Python decodes a UTF-8 BOM away; Node keeps it. Both forms count, whichever extractor captured the text.
    static string[] Variants(string text) => text is ['\uFEFF', ..] ? [text, text[1..]] : [text];

    sealed record Located(string Status, string? Reason = null, int? Start = null, int? End = null);

    static Located CheckLocation(JsonObject loc, SourceText.Read current, bool strictOccurrences)
    {
        var sha = loc.Str("sha256");
        if (string.IsNullOrEmpty(sha) || !Ca.IsInteger(loc["startLine"])) return new("unverifiable", loc.Str("kind") == "file" ? "no line evidence to compare" : "source text was not captured");
        if (current.Status != "ok") return new(current.Status, current.Reason);
        if (!Ca.IsInteger(loc["endLine"])) return new("changed", "cited lines differ from the analysis snapshot");   // only in an edited task file
        int start = (int)loc["startLine"]!.D(), end = (int)loc["endLine"]!.D(), length = end - start + 1;
        var captured = loc["capturedOccurrences"].Truthy() ? loc["capturedOccurrences"]!.D() : 1;
        bool ambiguous = false, occurrencesChanged = false;
        foreach (var text in Variants(current.Text!))
        {
            var lines = LineRanges.Split(text);
            var matches = strictOccurrences ? LineRanges.Find(lines, length, sha) : null;
            if (matches is not null && matches.Count != captured) { occurrencesChanged = true; continue; }
            if (end <= lines.Length && LineRanges.Digest(lines, start, end) == sha) return new("valid");
            // Moved: the same lines once elsewhere. With more than one copy, then or now, a match may be a twin of the cited code.
            var elsewhere = matches ?? LineRanges.Find(lines, length, sha);
            if (elsewhere.Count == 1 && captured == 1) return new("valid", $"unchanged, moved from line {start} to {elsewhere[0]}", elsewhere[0], elsewhere[0] + length - 1);
            if (elsewhere.Count > 0) ambiguous = true;
        }
        if (occurrencesChanged) return new("changed", "the number of identical cited ranges changed; a remaining copy cannot stand in for the captured code");
        return new("changed", ambiguous ? "cited lines are no longer at their position, and identical code elsewhere in the file cannot be told apart from them" : "cited lines differ from the analysis snapshot");
    }

    // Recomputes a finding's evidenceDigest from the current files. `shift` is where a function's unchanged lines are now. Null: cannot tell.
    static bool? DigestMatches(JsonNode? digest, Func<string, SourceText.Read> read, (int Start, int End)? shift)
    {
        if (digest?["files"] is not JsonArray files) return null;
        if (digest.AsObject().ContainsKey("ranges"))
        {
            if (digest["ranges"] is not JsonArray { Count: > 0 } ranges) return null;
            foreach (var range in ranges)
            {
                var status = CheckLocation(range!.AsObject(), read(Js.String(range!["file"])), strictOccurrences: true).Status;
                if (status != "valid") return status == "unverifiable" ? null : false;
            }
            return Ca.Sha256(Js.Stringify(new JsonArray([.. ranges.Select(r => (JsonNode?)new JsonArray(r!["file"]?.DeepClone(), r["sha256"]?.DeepClone(), r["capturedOccurrences"]?.DeepClone()))]))) == digest.Str("sha256");
        }
        (int Start, int End)? span = digest["lines"] is JsonArray { Count: 2 } at ? shift ?? ((int)at[0]!.D(), (int)at[1]!.D()) : null;
        var options = new List<(string File, string[] Hashes)>();
        var combinations = 1;
        foreach (var file in Ca.StringItems(files))
        {
            var current = read(file);
            if (current.Status != "ok") return current.Status == "missing" ? false : null;
            options.Add((file, [.. Variants(current.Text!).Select(text =>
                Ca.Sha256(span is var (start, end) ? string.Join("\n", LineBreak().Split(text).Skip(start - 1).Take(end - start + 1)) : text))]));
            combinations = Math.Min(MaxDigestCandidates + 1, combinations * options[^1].Hashes.Length);
        }
        for (var candidate = 0; candidate < Math.Min(combinations, MaxDigestCandidates); candidate++)
        {
            var cursor = candidate;
            var parts = new JsonNode?[options.Count];
            for (var i = options.Count - 1; i >= 0; i--)
            {
                var (file, hashes) = options[i];
                parts[i] = new JsonArray(file, hashes[cursor % hashes.Length]);
                cursor /= hashes.Length;
            }
            if (Ca.Sha256(Js.Stringify(new JsonArray(parts))) == digest.Str("sha256")) return true;
        }
        return combinations > MaxDigestCandidates ? null : false;
    }

    [GeneratedRegex(@"\r?\n")] private static partial Regex LineBreak();

    // A copy of the task with its evidence status set from the current tree. `root` is a real path.
    public static JsonObject Verify(JsonObject task, string root, DateTime now)
    {
        var cache = new Dictionary<string, SourceText.Read>();
        SourceText.Read Read(string rel) => cache.TryGetValue(rel, out var known) ? known : cache[rel] = SourceText.ReadInside(root, rel);
        var findings = task["findings"]!.AsArray().Select(f => f!.AsObject()).ToList();
        var rangeFindings = findings.Where(f => (f["evidenceDigest"]?["ranges"]).Truthy()).Select(f => f.Str("id")).ToHashSet();
        var locations = new List<(JsonObject Json, Located Result)>();
        foreach (var node in task["locations"]!.AsArray())
        {
            var loc = node!.DeepClone().AsObject();
            foreach (var key in new[] { "status", "reason", "currentStartLine", "currentEndLine" }) loc.Remove(key);
            var result = CheckLocation(loc, Read(Js.String(loc["file"])), rangeFindings.Contains(loc.Str("findingId")));
            loc["status"] = result.Status;
            if (result.Start is { } start) { loc["currentStartLine"] = start; loc["currentEndLine"] = result.End; }
            if (result.Reason is not null) loc["reason"] = result.Reason;
            locations.Add((loc, result));
        }

        var perFinding = new JsonObject();
        foreach (var f in findings)
        {
            var own = locations.FindAll(l => l.Json.Str("findingId") == f.Str("id"));
            var located = own.FindAll(l => l.Result.Status != "unverifiable");
            var moved = own.Find(l => l.Json.Str("kind") == "function" && l.Result.Start is not null).Result;
            var matches = DigestMatches(f["evidenceDigest"], Read, moved is null ? null : (moved.Start!.Value, moved.End!.Value));
            var status = located.Count > 0 ? Worst(located.Select(l => l.Result.Status)) : "unverifiable";
            var reason = own.Find(l => l.Result.Status == status && l.Result.Reason is not null).Result?.Reason;
            // A citation that could not be read is not covered by the others being unchanged; only a recomputed digest vouches for it.
            var unread = own.FindAll(l => l.Result.Status == "unverifiable" && l.Json.Str("kind") != "file");
            if (status == "valid" && unread.Count > 0 && matches != true)
                (status, reason) = ("unverifiable", $"{unread.Count} cited location{(unread.Count == 1 ? "" : "s")} could not be checked ({unread[0].Result.Reason})");
            else if (status == "valid" && matches == false)
                (status, reason) = ("changed", "the cited lines are unchanged, but other code this finding was computed from changed; re-run the analysis to confirm it still applies");
            else if (located.Count == 0 && matches == true) (status, reason) = ("valid", "the files this finding was computed from are unchanged");
            else if (located.Count == 0 && matches == false)
                (status, reason) = (own.Select(l => Js.String(l.Json["file"])).Concat(Ca.StringItems(f["evidenceDigest"]?["files"])).Any(file => Read(file).Status == "missing") ? "missing" : "changed",
                    "the files this finding was computed from changed");
            else if (status == "valid" && matches is null)
                (status, reason) = f["evidenceDigest"].Truthy() ? ("unverifiable", "cited lines unchanged; the finding digest could not be recomputed") : (status, "cited lines unchanged; the finding has no evidence digest");

            var entry = new JsonObject();
            var sourceStatus = status;
            string? binding = null;
            if (f["external"].Truthy()) (status, reason, binding) = ReportBinding(task, f["external"]!, Read, status, reason);
            entry["status"] = status;
            if (!string.IsNullOrEmpty(reason)) entry["reason"] = reason;
            entry["digestMatches"] = matches;
            if (binding is not null) { entry["sourceStatus"] = sourceStatus; entry["reportBinding"] = binding; }
            perFinding[f.Str("id")!] = entry;
        }

        var overall = Worst(perFinding.Select(p => p.Value.Str("status")!));
        var locationFailures = string.Join(", ", locations.Where(l => l.Result.Status != "valid").GroupBy(l => l.Result.Status).Select(g => $"{g.Count()} location{(g.Count() == 1 ? "" : "s")} {g.Key}"));
        var unbound = perFinding.Count(p => p.Value.Str("reportBinding") is { } binding && binding != "verified");
        var failures = string.Join("; ", new[] { locationFailures, unbound > 0 ? $"{unbound} external report binding{(unbound == 1 ? "" : "s")} need verification" : "" }.Where(s => s.Length > 0));
        var verified = task.DeepClone().AsObject();
        verified["locations"] = new JsonArray([.. locations.Select(l => l.Json)]);
        verified["evidence"] = new JsonObject
        {
            ["status"] = overall,
            ["checkedAt"] = now.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
            ["reason"] = overall == "valid" ? "Every cited location and evidence digest matches the current working tree."
                : failures.Length > 0 ? $"{failures}; see each location{(unbound > 0 ? " and finding" : "")}."
                : perFinding.Select(p => p.Value).FirstOrDefault(p => p.Str("status") != "valid").Str("reason") ?? "The finding evidence could not be checked.",
            ["findings"] = perFinding,
        };
        return verified;
    }

    // Today's bytes matching the capture does not show that a separate report checked those bytes: every file the report's source
    // recorded is hashed again, as bytes or as decoded text.
    static (string Status, string? Reason, string Binding) ReportBinding(JsonObject task, JsonNode external, Func<string, SourceText.Read> read, string status, string? reason)
    {
        var source = (task["source"]?["external"]).AsArrayOrEmpty().FirstOrDefault(entry => entry.Str("id") == external.Str("sourceId"));
        string? scopeReason = null;
        var binding = external.Str("binding") == "changed" || source.Str("binding") == "changed" ? "changed"
            : source is not null && source.Str("tool") == external.Str("tool") && source.Str("binding") == "verified" && external.Str("binding") == "verified" ? "verified" : "unverified";
        foreach (var (hashes, isText) in new[] { (source?["sourceHashes"], false), (source?["sourceTextHashes"], true) })
        {
            foreach (var (file, expected) in hashes as JsonObject ?? [])
            {
                var current = read(file);
                if (current.Status == "missing" || current.Status == "ok" && !(isText ? current.MatchesText(Js.String(expected)) : current.ByteSha256 == Js.String(expected)))
                {
                    binding = "changed";
                    scopeReason = $"scanned file {file} {(current.Status == "missing" ? "is missing" : "changed since the external report was generated")}";
                    break;
                }
                if (current.Status != "ok" && binding != "changed") { binding = "unverified"; scopeReason = $"scanned file {file} could not be checked ({current.Reason})"; }
            }
            if (binding == "changed") break;
        }
        if (binding == "verified") return (status, reason, binding);
        return (Worst([status, binding == "changed" ? "changed" : "unverifiable"]), string.Join("; ", new[] { reason, scopeReason, binding == "changed"
            ? "the external report does not match the source it claims to check; regenerate and import it again"
            : "the external report was not verified against its source; unchanged captured code does not establish report freshness" }.Where(s => !string.IsNullOrEmpty(s))), binding);
    }
}
