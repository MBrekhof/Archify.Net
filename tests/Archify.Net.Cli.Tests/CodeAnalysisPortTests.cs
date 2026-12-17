using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-040 behaviour that has no upstream golden: the port-only refusals (decisions 1, 3, 5), mergeConfig key order and the
// --out lock reclaim.
public class CodeAnalysisPortTests
{
    const string PyFacts = "8238ee70e79c047b";

    static (int exit, string stdout, string stderr) Run(string cwd, params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = Cli.Run(["code-analysis", .. args], new CliIo(stdout, stderr, cwd, CliServices.Default));
        return (exit, stdout.ToString(), stderr.ToString());
    }

    static string Temp() => Directory.CreateTempSubdirectory("archify-ca-port-").FullName;
    static string FactsFile => Path.Combine(CodeAnalysisGoldens.Root, "facts", PyFacts + ".json");

    static string FirstCode(string jsonStdout) => JsonNode.Parse(jsonStdout)!["diagnostics"]![0]!["code"]!.GetValue<string>();

    [Fact]
    public void Missing_facts_is_adapter_unavailable()
    {
        var root = Temp();
        var (exit, stdout, _) = Run(root, "check", root, "--json");
        Assert.Equal(2, exit);
        Assert.Equal("extract/adapter-unavailable", FirstCode(stdout));
    }

    [Fact]
    public void Language_must_match_the_facts()
    {
        var root = Temp();
        var (exit, stdout, _) = Run(root, "check", root, "--facts", FactsFile, "--language", "java", "--json");
        Assert.Equal(2, exit);
        Assert.Equal("cli/usage", FirstCode(stdout));
        Assert.Contains("(got java, facts are py)", stdout);
    }

    [Theory]
    [InlineData("{\"duplicates\":{\"enabled\":true}}", "duplicates/not-ported")]
    [InlineData("{\"external\":[]}", "external/not-ported")]
    public void Unported_config_refuses(string config, string code)
    {
        var root = Temp();
        File.WriteAllText(Path.Join(root, "ca.json"), config);
        var (exit, stdout, _) = Run(root, "check", root, "--facts", FactsFile, "--config", "ca.json", "--json");
        Assert.Equal(2, exit);
        Assert.Equal(code, FirstCode(stdout));
    }

    // path.resolve drops a trailing separator (round 2 finding 1, rejected): `check ./` reports the bare root.
    [Fact]
    public void Trailing_separator_is_dropped_like_path_resolve()
    {
        var root = Temp();
        var (exit, stdout, _) = Run(root, "check", "." + Path.DirectorySeparatorChar, "--facts", FactsFile, "--fail-on", "never", "--json");
        Assert.Equal(0, exit);
        Assert.Equal(root, JsonNode.Parse(stdout)!["root"]!.GetValue<string>());
    }

    [Fact]
    public void Unported_subcommand_names_its_card()
    {
        var (exit, _, stderr) = Run(Temp(), "drift");
        Assert.Equal(1, exit);
        Assert.Equal("archify code-analysis drift is not available in Archify.Net (PORT-039).", stderr.TrimEnd());
    }

    [Fact]
    public void Merge_keeps_the_base_key_position()
    {
        var defaults = Config.Defaults();
        var first = defaults.First().Key;
        var merged = Config.Merge(defaults, new JsonObject { [first] = defaults[first]!.DeepClone(), ["zzz"] = 1 })!.AsObject();
        Assert.Equal([.. defaults.Select(p => p.Key), "zzz"], merged.Select(p => p.Key).ToArray());
    }

    static string Scope() => Ca.Sha256(Js.Stringify(new JsonArray(OperatingSystem.IsWindows() ? "win32" : "linux", Dns.GetHostName())))[..16];

    [Fact]
    public void Lock_of_an_exited_owner_is_reclaimed()
    {
        if (!OperatingSystem.IsWindows()) return; // Linux claimants also bind the boot id and namespaces.
        using var gone = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit") { CreateNoWindow = true })!;
        gone.WaitForExit();
        var @out = Temp();
        var lockPath = Path.Join(@out, ".archify-analysis.lock");
        Directory.CreateDirectory(Path.Join(lockPath, $"v2-{Scope()}-{gone.Id}-0123456789abcdef", "next"));
        var workspace = Output.WithAnalysisOutput(@out, ws => { Assert.Empty(Directory.GetFileSystemEntries(ws)); return ws; }, _ => { });
        Assert.StartsWith(lockPath, workspace);
        Assert.False(Directory.Exists(lockPath));
    }

    [Fact]
    public void Lock_of_a_live_owner_is_busy()
    {
        if (!OperatingSystem.IsWindows()) return; // Linux claimants also bind the boot id and namespaces.
        var @out = Temp();
        Directory.CreateDirectory(Path.Join(@out, ".archify-analysis.lock", $"v2-{Scope()}-{Environment.ProcessId}-0123456789abcdef"));
        var error = Assert.Throws<CodeAnalysisException>(() => Output.WithAnalysisOutput(@out, ws => ws, _ => { }));
        Assert.Equal(Output.OutputBusy, error.Diagnostics[0].Str("code"));
    }
}
