using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040 Task 7: every captured `archify code-analysis` case replayed through Cli.Run, with the case's facts passed as
// `--facts` (decision 1), comparing exit code, stdout, stderr and every file written outside repo/.
// Normalisations, each a stated deviation: `node <SKILL>\bin\archify.mjs` → `archify` and the adopt command's `--facts <path>`
// (decisions 1, 4); `[--facts raw-facts.json]` in usage text (decision 5); V8's JSON.parse reason (decision 7 family).
// The `prepare` cases (PORT-042) are packed and masked as the capture tool's packed() does.
public partial class CodeAnalysisReplayTests
{
    public static TheoryData<string> Cases() => [.. CodeAnalysisGoldens.CaseNames(), .. CodeAnalysisGoldens.CaseNames(external: true)];

    [GeneratedRegex("(?<=\"reason\": ?|\"code\":\"analysis/prepare-failed\",\"severity\":\"error\",\"message\":)\"(?:[^\"\\\\]|\\\\.)*\"")] private static partial Regex Reason();

    [GeneratedRegex(@"(""checkedAt"": ?""|\(checked )\d{4}-\d\d-\d\dT[\d:.]+Z")] private static partial Regex CheckedAt();

    [Theory, MemberData(nameof(Cases))]
    public void Replays_upstream(string name)
    {
        var paged = name.StartsWith("prepare/", StringComparison.Ordinal) || name.StartsWith("change/", StringComparison.Ordinal);
        var doc = CodeAnalysisGoldens.Case(name);
        var work = Directory.CreateTempSubdirectory("archify-ca-").FullName;
        try
        {
            if (doc["tree"]?.GetValue<string>() is { } tree) CopyTree(Path.Combine(CodeAnalysisGoldens.Root, "trees", tree), Path.Join(work, "repo"));
            if (doc["git"].Truthy()) CommitTree(Path.Join(work, "repo"));
            // A directory younger than a second has no identity (verification-owner.json).
            if (paged && doc["tree"] is not null) Directory.SetCreationTimeUtc(Path.Join(work, "repo"), DateTime.UtcNow.AddMinutes(-1));
            foreach (var (rel, text) in doc["files"]!.AsObject()) Put(Path.Join(work, rel), text!.GetValue<string>());
            foreach (var step in doc["setup"]!.AsArray()) Directory.CreateDirectory(Path.Join(work, step!["mkdir"]!.GetValue<string>()));
            var index = 0;
            foreach (var node in doc["steps"]!.AsArray())
            {
                index++;
                var step = node!.AsObject();
                if (step["write"] is JsonObject write) { Put(Path.Join(work, write.Str("file")!), write.Str("text")); continue; }
                if (step["edit"] is JsonObject edit)
                {
                    var file = Path.Join(work, edit.Str("file")!);
                    var text = CliTestHost.ReadLf(file);
                    File.WriteAllText(file, Js.ReplaceFirst(text, edit.Str("from")!, _ => edit.Str("to")!), new UTF8Encoding(false));
                    continue;
                }
                if (step["set"] is JsonObject set)
                {
                    var file = Path.Join(work, set.Str("file")!);
                    var target = DiagramLoader.ParseNode(CliTestHost.ReadLf(file))!;
                    var keys = set.Str("path")!.Split('/')[1..];
                    var parent = keys[..^1].Aggregate(target, (n, k) => n is JsonArray a ? a[int.Parse(k)]! : n[k]!);
                    if (parent is JsonArray array && keys[^1] == "-") array.Add(set["value"]?.DeepClone());
                    else if (parent is JsonArray indexed) indexed[int.Parse(keys[^1])] = set["value"]?.DeepClone();
                    else parent[keys[^1]] = set["value"]?.DeepClone();
                    File.WriteAllText(file, Ca.StableJson(target), new UTF8Encoding(false));
                    continue;
                }
                if (step["args"] is not JsonArray argsNode) continue;
                var args = argsNode.Select(a => a!.GetValue<string>()).ToList();
                var factsPath = step["facts"]?.GetValue<string>() is { } id ? Path.Combine(CodeAnalysisGoldens.Root, "facts", id + ".json") : null;
                if (factsPath is not null) args.InsertRange(2, ["--facts", factsPath]);
                var before = Snapshot(work);
                var stdout = new StringWriter();
                var stderr = new StringWriter();
                var exit = Cli.Run(["code-analysis", .. args], new CliIo(stdout, stderr, work, CliServices.Default));
                var at = $"{name} step {index}";
                // Only a JSON parse failure carries V8's parser text (decision 7 family); every other "reason" is compared.
                var mask = new[] { "cli/input-not-json", "cli/config-invalid", "external/input-not-json", "task/input-invalid", " in JSON at position " }.Any((step.Str("stdout") + step.Str("stderr")).Contains);
                Assert.True(step["exit"]!.GetValue<double>() == exit, $"{at}: exit {exit}\n{stdout}{stderr}");
                Assert.Equal(Expected(step.Str("stdout")!, mask), Actual(stdout.ToString(), work, factsPath, mask));
                if (name == "help/unknown-subcommand")
                    // The top-level usage that follows is the port's own (Cli.Usage, Q3), not upstream's.
                    Assert.Equal(Expected(step.Str("stderr")!, mask).Split('\n')[0], stderr.ToString().Split('\n')[0]);
                // serve prints the bare parser message for an --ir that is not JSON.
                else if (step.Str("stderr")!.StartsWith("Expected property name", StringComparison.Ordinal)) Assert.NotEqual("", stderr.ToString());
                else Assert.Equal(Expected(step.Str("stderr")!, mask), Actual(stderr.ToString(), work, factsPath, mask));
                var after = Snapshot(work);
                Assert.True(before.Keys.All(after.ContainsKey), $"{at}: removed {string.Join(", ", before.Keys.Where(k => !after.ContainsKey(k)))}");
                var written = after.Where(p => !before.TryGetValue(p.Key, out var old) || old != p.Value)
                    .ToDictionary(p => p.Key, p => Actual(paged ? Packed(p.Key, p.Value) : p.Value, work, factsPath, false));
                var expectedWritten = step["written"]!.AsObject().ToDictionary(p => p.Key, p => Expected(p.Value!.GetValue<string>(), false));
                Assert.Equal(expectedWritten.Keys.Order(StringComparer.Ordinal), written.Keys.Order(StringComparer.Ordinal));
                foreach (var (rel, text) in expectedWritten) Assert.True(text == written[rel], $"{at}: {rel} differs\n--- expected\n{text}\n--- actual\n{written[rel]}");
            }
        }
        finally { DeleteTree(work); }
    }

    static string Expected(string text, bool mask)
    {
        foreach (var cli in new[] { "<SKILL>", "..\\skill" })
            text = text.Replace($"node {cli.Replace("\\", "\\\\")}\\\\bin\\\\archify.mjs", "archify").Replace($"node {cli}\\bin\\archify.mjs", "archify");
        return mask ? Reason().Replace(text, "\"<parser>\"") : text;
    }

    static string Actual(string text, string work, string? factsPath, bool mask)
    {
        // The adopt command carries `--facts <path>` right after the root (decision 1); anywhere else it stays and fails.
        if (factsPath is not null)
            text = text.Replace($"repo --facts {Js.Quote(factsPath)[1..^1]}", "repo").Replace($"repo --facts {factsPath}", "repo");
        // A page that an earlier run wrote names the facts file of that run in its start command.
        text = StartFacts().Replace(text, "$1");
        text = CheckedAt().Replace(text.Replace(TaskRun.Usage, "<TASK-USAGE>").Replace(Js.Quote(TaskRun.Usage)[1..^1], "<TASK-USAGE>"), "$1<NOW>");
        text = text.Replace(Js.Quote(work)[1..^1], "<WORK>").Replace(work, "<WORK>").Replace(work.Replace('\\', '/'), "<WORK>").Replace(" [--facts raw-facts.json]", "").Replace("csharp|ts|", "ts|");
        return mask ? Reason().Replace(text, "\"<parser>\"") : text;
    }

    [GeneratedRegex(@"(archify start \S+) --facts \S+?[0-9a-f]{16}\.json")] private static partial Regex StartFacts();
    [GeneratedRegex("[0-9a-f]{64}")] private static partial Regex Identity();
    [GeneratedRegex(@"\.analysis-input-[0-9a-f]{24}\.json")] private static partial Regex InputName();
    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}")] private static partial Regex Uuid();

    static readonly string[] Chinese = ["zh-CN", "zh-TW"];

    static readonly Lazy<(string Name, string Text)[]> Assets = new(() =>
    {
        static string Read(string rel) => File.ReadAllText(Path.Combine(CliTestHost.RepoRoot, "upstream", "modules", "code-analysis", "overlay", rel));
        return [("three.min.js", Read("vendor/three.min.js")),
            .. new[] { "overlay.css", "entry.css", "atlas.css", "atlas3d.css", "verification.js", "overlay.js", "atlas.js", "atlas3d.js" }.Select(name => (name, Read($"client/{name}"))),
            ("prelude.js", Read("prelude.js")), .. Chinese.Select(locale => (locale, Js.Stringify(DiagramLoader.ParseNode(Read($"messages.{locale}.json"))).Replace("<", "\\u003c")))];
    });

    static string Packed(string rel, string text)
    {
        if (rel.EndsWith("architecture.html", StringComparison.Ordinal)) return $"<SHA256:{Ca.Sha256(text)}>";
        if (rel.EndsWith("verification-owner.json", StringComparison.Ordinal)) return Identity().Replace(text, "<IDENTITY>");
        if (!rel.EndsWith("repo.analysis.html", StringComparison.Ordinal)) return Uuid().Replace(InputName().Replace(text, ".analysis-input-<HEX>.json"), "<uuid>");
        int at = text.IndexOf("\n<!-- bauify overlay:", StringComparison.Ordinal), tail = text.LastIndexOf("</body>", StringComparison.Ordinal);
        Assert.True(at >= 0 && tail > at, $"{rel}: no injection");
        var body = Assets.Value.Aggregate(text[at..tail], (b, asset) => b.Replace(asset.Text, $"<ASSET:{asset.Name}>"));
        var page = text[..at] + text[tail..];
        return page.Contains("data-analysis-mode=\"standalone\"") ? Js.ReplaceFirst(page, "</body>", _ => body + "</body>") : $"<PAGE:{Ca.Sha256(page)}>{body}";
    }

    // The capture tool's commitTree: the same commit, so the same HEAD.
    static void CommitTree(string dir)
    {
        foreach (var args in new string[][] { ["init", "-q", "-b", "main"], ["add", "."], ["commit", "-q", "-m", "seed"], ["remote", "add", "origin", "https://github.com/example/seed.git"] })
        {
            var start = new ProcessStartInfo("git", ["-c", "core.autocrlf=false", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=", "-c", "user.name=seed", "-c", "user.email=seed@example.com", .. args])
            {
                WorkingDirectory = dir, RedirectStandardError = true, CreateNoWindow = true,
                Environment = { ["GIT_AUTHOR_DATE"] = "2026-01-01T00:00:00Z", ["GIT_COMMITTER_DATE"] = "2026-01-01T00:00:00Z" },
            };
            using var git = Process.Start(start)!;
            var error = git.StandardError.ReadToEnd();
            git.WaitForExit();
            Assert.True(git.ExitCode == 0, $"git {args[0]}: {error}");
        }
    }

    static void DeleteTree(string dir)
    {
        // git writes its objects read-only.
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(dir, recursive: true);
    }

    static Dictionary<string, string> Snapshot(string work)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(work, file).Replace('\\', '/');
            if (rel.StartsWith("repo/", StringComparison.Ordinal)) continue;
            files[rel] = CliTestHost.ReadLf(file);
        }
        return files;
    }

    static void Put(string file, string? text)
    {
        if (text is null) { File.Delete(file); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text, new UTF8Encoding(false));
    }

    static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Join(to, Path.GetRelativePath(from, dir)));
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)) File.Copy(file, Path.Join(to, Path.GetRelativePath(from, file)));
    }
}
