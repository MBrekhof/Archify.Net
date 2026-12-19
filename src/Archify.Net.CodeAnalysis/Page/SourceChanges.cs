using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// overlay/source-changes.mjs: which lines of the captured source differ from the base commit. Compares captured text, never the
// index or the working files. Renames come only from a pull request (PORT-019) and are not ported.
static partial class SourceChanges
{
    const int Limit = 64 * 1024 * 1024;
    static readonly string[] DiffArgs = ["diff", "--no-index", "--no-renames", "--no-ext-diff", "--no-textconv", "--no-color", "--unified=0", "--src-prefix=a/", "--dst-prefix=b/", "--"];

    [GeneratedRegex(@"^(\d+) (\w+) ([a-f0-9]+)\t([\s\S]+)\z")] private static partial Regex TreeRecord();
    [GeneratedRegex(@"^([a-f0-9]+) blob (\d+)\z")] private static partial Regex BlobHeader();
    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", RegexOptions.Multiline)] private static partial Regex Hunk();
    [GeneratedRegex(@"^Binary files .+ differ$", RegexOptions.Multiline)] private static partial Regex Binary();
    [GeneratedRegex(@"^diff --git ", RegexOptions.Multiline)] private static partial Regex Section();
    [GeneratedRegex(@"^a/before/(\d+) b/after/\1\n")] private static partial Regex SectionHeader();
    [GeneratedRegex(@"^[a-f0-9]{40}\z")] private static partial Regex Revision();

    sealed class Changes(string status)
    {
        public string Status { get; } = status;
        public List<int> Added { get; } = [];
        public List<int> Modified { get; } = [];
        public List<(int After, int Count)> Deleted { get; } = [];

        public JsonObject ToJson() => new()
        {
            ["status"] = Status,
            ["added"] = new JsonArray([.. Added.Select(n => (JsonNode?)n)]),
            ["modified"] = new JsonArray([.. Modified.Select(n => (JsonNode?)n)]),
            ["deleted"] = new JsonArray([.. Deleted.Select(d => (JsonNode?)new JsonObject { ["after"] = d.After, ["count"] = d.Count })]),
        };
    }

    static string Normalize(string text) => text.Replace("\r\n", "\n");
    static bool DiffSucceeded(GitRunner.Result diff) => diff.Error is null && diff.Status is 0 or 1;

    static Changes? Markers(string report, string before, string after, bool strict)
    {
        var changes = new Changes("modified");
        string[] beforeLines = before.Split('\n'), afterLines = after.Split('\n');
        var hunks = Hunk().Matches(report);
        if (strict && hunks.Count == 0 && !Binary().IsMatch(report)) return null;
        for (var index = 0; index < hunks.Count; index++)
        {
            int Group(int g) => hunks[index].Groups[g] is { Success: true } group ? int.Parse(group.Value, CultureInfo.InvariantCulture) : 1;
            int oldStart = Group(1), removed = Group(2), start = Group(3), added = Group(4);
            if (strict)
            {
                if (removed > 0 && oldStart < 1 || added > 0 && start < 1 || oldStart + removed - 1 > beforeLines.Length || start + added - 1 > afterLines.Length) return null;
                var bodyStart = report.IndexOf('\n', hunks[index].Index);
                if (bodyStart < 0) return null;
                var body = report[(bodyStart + 1)..(index + 1 < hunks.Count ? hunks[index + 1].Index : report.Length)].Split('\n');
                if (body.Count(line => line is ['-' or ' ', ..]) != removed || body.Count(line => line is ['+' or ' ', ..]) != added) return null;
            }
            for (var i = 0; i < added; i++)
            {
                // Filling an empty or whitespace-only line adds content rather than replacing it.
                var fillsBlank = i < removed && Js.Trim(beforeLines[oldStart + i - 1]).Length == 0 && Js.Trim(afterLines[start + i - 1]).Length > 0;
                (i >= removed || fillsBlank ? changes.Added : changes.Modified).Add(start + i);
            }
            if (removed > added) changes.Deleted.Add((added > 0 ? start + added - 1 : start, removed - added));
        }
        return changes;
    }

    sealed record Changed(string File, string Before, string After);

    static Dictionary<string, Changes>? BatchMarkers(string report, List<Changed> changed)
    {
        var sections = Section().Split(report);
        if (sections[0].Length > 0 || sections.Length - 1 != changed.Count) return null;
        var values = new Dictionary<string, Changes>();
        foreach (var section in sections[1..])
        {
            if (SectionHeader().Match(section) is not { Success: true } header || !int.TryParse(header.Groups[1].Value, out var index) || index >= changed.Count) return null;
            var entry = changed[index];
            if (Markers(section, entry.Before, entry.After, strict: true) is not { } value || !values.TryAdd(entry.File, value)) return null;
        }
        return values;
    }

    // `sources`: repository-relative path → captured text.
    public static Dictionary<string, JsonObject> Of(string root, JsonNode? repository, IReadOnlyDictionary<string, string> sources)
    {
        var result = sources.Keys.ToDictionary(file => file, _ => new Changes("unavailable"));
        Compare(root, repository, sources, result);
        return result.ToDictionary(p => p.Key, p => p.Value.ToJson());
    }

    static void Compare(string root, JsonNode? repository, IReadOnlyDictionary<string, string> sources, Dictionary<string, Changes> result)
    {
        if (repository.Str("sourceKind") is not ("working-tree" or "git-tree") || repository.Str("baseRevision") is not { } baseRevision || !Revision().IsMatch(baseRevision)) return;
        // ponytail: upstream also stops git after 10 seconds; GitRunner has no timeout.
        var git = new GitRunner();
        git.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        var tree = git.Run(root, ["ls-tree", "-rz", "--full-tree", baseRevision], Limit);
        if (tree.Error is not null || tree.Status != 0) return;
        var entries = new Dictionary<string, (string Mode, string Type, string Oid)>();
        foreach (var record in tree.Text.Split('\0'))
            if (TreeRecord().Match(record) is { Success: true } match) entries[match.Groups[4].Value] = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
        var prefix = (repository?["root"]).Truthy() && Js.String(repository!["root"]) is var subtree && subtree != "." ? subtree + "/" : "";
        var wanted = new List<(string File, string Text, string Oid)>();
        foreach (var (file, text) in sources)
        {
            if (!entries.TryGetValue(prefix + file, out var entry))
            {
                var lines = Normalize(text).Split('\n');
                var added = new Changes("added");
                added.Added.AddRange(Enumerable.Range(1, lines[^1].Length == 0 ? lines.Length - 1 : lines.Length));
                result[file] = added;
            }
            else if (entry.Type == "blob" && entry.Mode.StartsWith("100", StringComparison.Ordinal)) wanted.Add((file, text, entry.Oid));
        }
        if (wanted.Count == 0) return;
        var blobs = git.Run(root, ["cat-file", "--batch"], Limit, string.Join("\n", wanted.Select(entry => entry.Oid)) + "\n");
        if (blobs.Error is not null || blobs.Status != 0) return;
        var changed = new List<Changed>();
        var offset = 0;
        foreach (var entry in wanted)
        {
            var end = Array.IndexOf(blobs.Stdout, (byte)'\n', offset);
            if (end < 0) break;
            if (BlobHeader().Match(Encoding.ASCII.GetString(blobs.Stdout, offset, end - offset)) is not { Success: true } match || match.Groups[1].Value != entry.Oid) break;
            var size = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            offset = end + 1;
            if (offset + size >= blobs.Stdout.Length) break;
            // The Python adapter's fallback; other sources are normally UTF-8.
            string before;
            try { before = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(blobs.Stdout, offset, size); }
            catch (ArgumentException) { before = repository.Str("language") == "py" ? Encoding.Latin1.GetString(blobs.Stdout, offset, size) : null!; }
            offset += size + 1;
            if (before is null) continue;
            before = Normalize(before);
            var after = Normalize(entry.Text);
            if (before == after) result[entry.File] = new Changes("unchanged");
            else changed.Add(new(entry.File, before, after));
        }
        if (changed.Count == 0) return;
        var scratch = Directory.CreateTempSubdirectory("archify-source-diff-").FullName;
        try
        {
            // User paths never enter the diff protocol (including Unicode/newline names).
            foreach (var side in new[] { "before", "after" })
            {
                Directory.CreateDirectory(Path.Join(scratch, side));
                for (var i = 0; i < changed.Count; i++) File.WriteAllText(Path.Join(scratch, side, i.ToString(CultureInfo.InvariantCulture)), side == "before" ? changed[i].Before : changed[i].After);
            }
            var diff = git.Run(scratch, [.. DiffArgs, "before", "after"], Limit);
            if (DiffSucceeded(diff) && BatchMarkers(diff.Text, changed) is { } values)
            {
                foreach (var (file, value) in values) result[file] = value;
                return;
            }
            // A failed, oversized or incomplete batch must not hide valid file markers.
            for (var i = 0; i < changed.Count; i++)
            {
                var single = git.Run(scratch, [.. DiffArgs, Path.Join("before", i.ToString(CultureInfo.InvariantCulture)), Path.Join("after", i.ToString(CultureInfo.InvariantCulture))], Limit);
                if (DiffSucceeded(single) && Markers(single.Text, changed[i].Before, changed[i].After, strict: false) is { } value) result[changed[i].File] = value;
            }
        }
        finally { Directory.Delete(scratch, recursive: true); }
    }
}
