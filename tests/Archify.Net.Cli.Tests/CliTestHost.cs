using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Archify.Net.Cli.Tests;

// A Node-minted CLI fixture (tools/capture-cli-fixtures.mjs): `files` maps workdir names to repo-relative sources; `setup` lists the
// steps run in the workdir before the recorded command.
public sealed record CliFixture(string Name, string[] Args, IReadOnlyDictionary<string, string> Files, int Exit, string Stdout, string Stderr,
    JsonArray? Setup = null)
{
    public override string ToString() => Name;
}

public static class CliTestHost
{
    // tests/Archify.Net.Cli.Tests/bin/<cfg>/net10.0 -> repo root is 5 levels up
    public static readonly string RepoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    public static readonly string FixtureRoot = Path.Combine(RepoRoot, "tests", "fixtures", "cli");

    public static string ReadLf(string path) => File.ReadAllText(path, new UTF8Encoding(false));

    // "help/help" -> tests/fixtures/cli/help/help.json
    public static CliFixture Fixture(string rel)
    {
        // JSON.parse: an escaped lone surrogate in `args` (guide/lone-surrogate) stays one.
        var json = DiagramLoader.ParseNode(ReadLf(Path.Combine(FixtureRoot, rel.Replace('/', Path.DirectorySeparatorChar) + ".json")))!.AsObject();
        return new CliFixture(rel,
            [.. json["args"]!.AsArray().Select(a => a!.GetValue<string>())],
            json["files"]!.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>()),
            (int)json["exit"]!.GetValue<double>(), json["stdout"]!.GetValue<string>(), json["stderr"]!.GetValue<string>(), json["setup"]?.AsArray());
    }

    // The capture script's applySetup, step for step: CLI runs go through Cli.Run in the workdir.
    public static void Replay(string work, JsonArray steps)
    {
        string At(string relative) => Path.Join(work, relative);
        string Text(JsonObject step, string key) => step[key]!.GetValue<string>();
        foreach (var step in steps.Select(s => s!.AsObject()))
        {
            if (step["run"] is JsonArray run)
            {
                var output = new StringWriter();
                var exit = Cli.Run([.. run.Select(a => a!.GetValue<string>())], new CliIo(output, output, work, CliServices.Default));
                Assert.True(step["exit"]!.GetValue<double>() == exit, $"setup {Js.Stringify(run)} exited {exit}: {output}");
            }
            else if (step.ContainsKey("copy")) File.Copy(At(Text(step, "copy")), At(Text(step, "to")), overwrite: true);
            else if (step.ContainsKey("delete")) File.Delete(At(Text(step, "delete")));
            else if (step.ContainsKey("append")) File.AppendAllText(At(Text(step, "append")), Text(step, "text"), new UTF8Encoding(false));
            else if (step.ContainsKey("write")) File.WriteAllText(At(Text(step, "write")), Text(step, "text"), new UTF8Encoding(false));
            else if (step.ContainsKey("set"))
            {
                var target = At(Text(step, "set"));
                var json = JsonNode.Parse(ReadLf(target))!.AsObject();
                var value = step["value"]!.DeepClone();
                json[Text(step, "key")] = value is JsonValue text && text.TryGetValue<string>(out var s) ? s.Replace("<WORK>", work) : value;
                File.WriteAllText(target, Js.Stringify(json, 2) + "\n", new UTF8Encoding(false));
            }
            else if (step.ContainsKey("mkdir")) Directory.CreateDirectory(At(Text(step, "mkdir")));
            else if (step.ContainsKey("symlink")) PathSemanticsTests.FileSymlink(At(Text(step, "symlink")), Text(step, "target"));
            else if (step.ContainsKey("replace"))
            {
                var target = At(Text(step, "replace"));
                var text = ReadLf(target);
                Assert.Equal(2, text.Split(Text(step, "from")).Length);
                File.WriteAllText(target, text.Replace(Text(step, "from"), Text(step, "to")), new UTF8Encoding(false));
            }
            else if (step.ContainsKey("tamper"))
            {
                // the first occurrence, as String.prototype.replace
                var target = At(Text(step, "tamper"));
                var text = ReadLf(target);
                var at = text.IndexOf(Text(step, "from"), StringComparison.Ordinal);
                Assert.True(at >= 0, $"setup tamper: no {Text(step, "from")} in {target}");
                File.WriteAllText(target, text[..at] + Text(step, "to") + text[(at + Text(step, "from").Length)..], new UTF8Encoding(false));
            }
            else if (step.ContainsKey("denyCreate")) DenyCreate(At(Text(step, "denyCreate")));
            else if (step.ContainsKey("evidenceRepo")) EvidenceRepo(At(Text(step, "evidenceRepo")), Text(step, "origin"));
            else throw new InvalidOperationException($"unknown setup step {Js.Stringify(step)}");
        }
    }

    // icacls <dir> /deny *S-1-1-0:(WD,AD): Everyone may not create files or subdirectories in this directory (not inherited). Owning
    // the directory is enough; no elevation. icacls, not FileSystemAccessRule: when %TEMP% carries explicit ACEs (a sandbox tool
    // added some), new directories inherit a non-canonical ACL that .NET refuses to modify; icacls reorders it.
    public static void DenyCreate(string directory)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("denyCreate is a Windows ACL");
        using var icacls = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls", [directory, "/deny", "*S-1-1-0:(WD,AD)"])
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        var output = icacls.StandardOutput.ReadToEnd() + icacls.StandardError.ReadToEnd();
        icacls.WaitForExit();
        if (icacls.ExitCode != 0) throw new InvalidOperationException($"icacls exited {icacls.ExitCode}: {output}");
    }

    // The evidence repo (tests/Archify.Net.Core.Tests/EvidenceRepo.cs): git with GIT_* scrubbed and no system or global config, the
    // pinned HEAD asserted. git writes loose objects read-only; they are made writable so the workdir can be deleted.
    static void EvidenceRepo(string root, string origin)
    {
        Directory.CreateDirectory(root);
        string Git(byte[]? input, params string[] args)
        {
            var start = new System.Diagnostics.ProcessStartInfo("git")
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var arg in (string[])["-C", root, .. args]) start.ArgumentList.Add(arg);
            foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_CONFIG_GLOBAL"] = OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
            using var git = System.Diagnostics.Process.Start(start)!;
            var stdin = Task.Run(() => { if (input is not null) git.StandardInput.BaseStream.Write(input); git.StandardInput.Close(); });
            var stderr = git.StandardError.ReadToEndAsync();
            var stdout = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            stdin.Wait();
            if (git.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)} exited {git.ExitCode}: {stderr.Result}");
            return stdout.Trim();
        }
        Git(null, "init", "--quiet", "--template=", "--initial-branch=main");
        Git(File.ReadAllBytes(Path.Combine(RepoRoot, "tests", "fixtures", "evidence", "evidence-repo.fi")), "fast-import", "--quiet");
        Git(null, "remote", "add", "origin", origin);
        Assert.Equal("77eb757055fa2c17900278114600cfe23c3957d1", Git(null, "rev-parse", "HEAD"));
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
    }

    // Fixture names ("help/x") in a group, optionally only those whose file name starts with a prefix.
    public static IEnumerable<string> FixtureNames(string group, string prefix = "") =>
        Directory.GetFiles(Path.Combine(FixtureRoot, group), prefix + "*.json").Select(f => $"{group}/{Path.GetFileNameWithoutExtension(f)}").Order(StringComparer.Ordinal);

    // Runs Cli.Run in a fresh temp workdir seeded from `seedFiles` (workdir name -> repo-relative source), tokenises the output
    // like the fixtures (Q8), and deletes the workdir; `inspect(workdir)` runs just before that.
    public static (int Exit, string Stdout, string Stderr) Run(string[] args, IReadOnlyDictionary<string, string>? seedFiles = null, CliServices? services = null,
        Action<string>? inspect = null, JsonArray? setup = null)
    {
        var work = Directory.CreateTempSubdirectory("archify-cli-").FullName;
        try
        {
            foreach (var (name, source) in seedFiles ?? new Dictionary<string, string>())
            {
                var target = Path.Combine(work, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(Path.Combine(RepoRoot, source.Replace('/', Path.DirectorySeparatorChar)), target);
            }
            if (setup is not null) Replay(work, setup);
            // StringWriter keeps NewLine "\r\n", so a stray WriteLine shows up as a byte difference.
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var exit = Cli.Run(args, new CliIo(stdout, stderr, work, services ?? CliServices.Default));
            inspect?.Invoke(work);
            return (exit, Tokenise(stdout.ToString(), work), Tokenise(stderr.ToString(), work));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // Q8: the workdir JSON-escaped, then raw, becomes <WORK>.
    public static string Tokenise(string text, string work) => text.Replace(work.Replace("\\", "\\\\"), "<WORK>").Replace(work, "<WORK>");

    // Runs a fixture and asserts exit, stdout and stderr byte-equal after UsageEdit (Q3).
    public static void AssertFixture(CliFixture fixture, Action<string>? inspect = null)
    {
        var (exit, stdout, stderr) = Run(fixture.Args, fixture.Files, inspect: inspect, setup: fixture.Setup);
        Assert.Equal(UsageEdit.Apply(fixture.Stdout), stdout);
        Assert.Equal(UsageEdit.Apply(fixture.Stderr), stderr);
        Assert.Equal(fixture.Exit, exit);
    }
}

// Q3: upstream's usage() -> the port's, in raw text and in JSON-escaped text (cli/usage receipts). Applied to every fixture.
public static class UsageEdit
{
    // The unported commands and how many usage lines each has at v3.5.0 (bin/cli/runtime.mjs COMMAND_USAGE; PORT-049 decisions 3 and 4).
    static readonly (string Command, int Lines)[] Out =
    [
        ("code-analysis", 4), ("story", 9), ("compare", 1), ("preview", 1), ("export-svg", 1), ("pr", 4), ("migrate", 1), ("brands", 2),
        ("changes", 1), ("draft", 3), ("build", 2), ("export-excalidraw", 2), ("inspect", 2),
    ];

    // usage() as Node printed it: the help fixture minus console.log's "\n".
    public static readonly string Upstream = CliTestHost.Fixture("help/help").Stdout[..^1];
    public static readonly string Edited = Edit(Upstream);

    // The unported commands' lines go, each command checked on its own; install-browser follows doctor. PORT-040 keeps
    // code-analysis check and PORT-042 prepare, with the facts input (decision 5); PORT-037 start, also with it; PORT-038 task, without --base-root, and verify-change.
    static string[] CodeAnalysis => ["  archify code-analysis prepare <repo-root> ", "  archify code-analysis check <repo-root> ", "  archify start <repo-root> "];
    static string[] Kept => [.. CodeAnalysis, "  archify code-analysis verify-change ", "  archify code-analysis task ", "  archify inspect architecture "];
    static string Edit(string usage)
    {
        var lines = usage.Split('\n').ToList();
        foreach (var kept in CodeAnalysis)
        {
            var at = lines.FindIndex(l => l.StartsWith(kept, StringComparison.Ordinal));
            if (at < 0) throw new InvalidOperationException($"help/help no longer has upstream's usage line{kept}.");
            lines[at] = kept + "[--facts raw-facts.json] " + lines[at][kept.Length..].Replace("--language ts|", "--language csharp|ts|");
        }
        foreach (var (command, count) in Out)
            if (lines.RemoveAll(l => l.StartsWith($"  archify {command} ", StringComparison.Ordinal) && !Kept.Any(kept => l.StartsWith(kept, StringComparison.Ordinal))) != count)
                throw new InvalidOperationException($"help/help no longer has upstream's usage() lines for {command}.");
        // task has no --base-root, upstream's mcp command is the port's own server, and repository drafts are not ported.
        string[] gone = ["  archify mcp", "  Repository draft and inspect --question accept the ten native diagram types."];
        if (lines.RemoveAll(l => gone.Contains(l) || l.StartsWith("  archify code-analysis task --question <text> --entry <file> --base-root ", StringComparison.Ordinal)) != 3)
            throw new InvalidOperationException("help/help no longer has upstream's usage() lines for mcp, repository drafts or task --base-root.");
        const string baseRoot = " --base-root captures both roots afresh.";
        var note = lines.FindIndex(l => l.Contains(baseRoot, StringComparison.Ordinal));
        if (note < 0) throw new InvalidOperationException("help/help no longer has upstream's --base-root note.");
        lines[note] = lines[note].Replace(baseRoot, "");
        var doctor = lines.IndexOf("  archify doctor");
        if (doctor < 0) throw new InvalidOperationException("help/help no longer has upstream's usage() shape.");
        lines.Insert(doctor + 1, "  archify install-browser");
        return string.Join("\n", lines);
    }

    static string JsonEscaped(string s) => s.Replace("\n", "\\n");

    public static string Apply(string text) => text.Replace(Upstream, Edited).Replace(JsonEscaped(Upstream), JsonEscaped(Edited));
}
