using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Archify.Net.Cli.Delivery;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-009 Task 7: validate, deliver, render, check, patch and doctor on explainer documents against the Node-minted `explainer`
// group (tools/capture-cli-fixtures.mjs): stdout, stderr and exit, the workdir's entries, every delivery sidecar, and the page a
// command writes, all under the capture's masks.
public partial class ExplainerCommandTests
{
    // Compared by their own facts below, not with Node's output.
    static readonly HashSet<string> KnownDeviations =
    [
        "explainer/render-front-matter",      // render-uncaught: Node prints a raw stack
        "explainer/patch-native-page-json",   // patch-payload-message (Task 6): upstream reports the gzip message
        "explainer/patch-json",               // patch-binding (UPSTREAM-016, #1085): upstream's receipt names the temp draft
        "explainer/patch-human",              // patch-binding
    ];

    sealed record Fixture(CliFixture Cli, List<string> Entries, Dictionary<string, string> Sidecars, string? Page);

    // The page compared is the fixed oracle's where the capture wrote one (Decisions 2 and 3), otherwise Node's.
    static Fixture Load(string name)
    {
        var json = DiagramLoader.ParseNode(CliTestHost.ReadLf(Path.Combine(CliTestHost.FixtureRoot, name.Replace('/', Path.DirectorySeparatorChar) + ".json")))!;
        return new(CliTestHost.Fixture(name), [.. json["entries"]!.AsArray().Select(e => e!.GetValue<string>())],
            json["sidecars"]!.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>()),
            (json["pageFixed"] ?? json["page"])?.GetValue<string>());
    }

    // doctor is Q3's own report; its explainer lines are compared by Doctor_reports_the_explainer_lines.
    public static TheoryData<string> Fixtures() =>
        [.. CliTestHost.FixtureNames("explainer").Where(n => !KnownDeviations.Contains(n) && n != "explainer/doctor")];

    [Theory, MemberData(nameof(Fixtures))]
    public void Explainer_commands_match_node(string name)
    {
        var fixture = Load(name);
        var (exit, stdout, stderr, entries, sidecars, page) = Run(fixture);
        Assert.Equal(UsageEdit.Apply(fixture.Cli.Stdout), stdout);
        Assert.Equal(UsageEdit.Apply(fixture.Cli.Stderr), stderr);
        Assert.Equal(fixture.Cli.Exit, exit);
        Assert.Equal(fixture.Entries, entries);
        Assert.Equal(fixture.Sidecars, sidecars);
        Assert.Equal(fixture.Page, page);
    }

    // UPSTREAM-DEVIATION render-uncaught (Review Focus 1): render explainer has no message of its own for an error without
    // diagnostics, so Node prints the PeleError with its stack (v3.5.0: one stack, no crash banner). The port prints the message;
    // exit 1 and stdout empty either way.
    [Fact]
    public void Render_front_matter_error_is_the_stated_deviation()
    {
        var fixture = Load("explainer/render-front-matter");
        var (exit, stdout, stderr, entries, _, _) = Run(fixture);
        const string prefix = "PeleError: ";
        var nodeMessage = fixture.Cli.Stderr.Split('\n').Single(line => line.StartsWith(prefix, StringComparison.Ordinal));
        Assert.Equal((1, ""), (exit, stdout));
        Assert.Equal(fixture.Entries, entries);
        Assert.Equal(nodeMessage[prefix.Length..] + "\n", stderr);
        Assert.Equal("Front matter is not valid YAML. YAML: unexpected end of the stream within a flow collection\n", stderr);
    }

    // patch-payload-message (Task 6): patching a native page. Until v3.2.0 upstream's patch.mjs tested `error.diagnostics` and
    // embedded()'s own failure became "Embedded native diagram payload cannot be inflated."; v3.3.5 keeps embedded()'s
    // diagnostic (patch.mjs:55, archify#1084), as the port always did. Node's message is the port's now.
    [Fact]
    public void Patch_of_a_native_page_keeps_the_ports_payload_message()
    {
        var fixture = Load("explainer/patch-native-page-json");
        var (exit, stdout, stderr, entries, sidecars, _) = Run(fixture);
        Assert.Equal((fixture.Cli.Exit, fixture.Cli.Stderr), (exit, stderr));
        Assert.Equal(fixture.Entries, entries);
        Assert.Equal(fixture.Sidecars, sidecars);
        var node = JsonNode.Parse(fixture.Cli.Stdout)!;
        const string message = "The artifact must contain one original draft and prepared resource payload.";
        Assert.Equal(message, node["error"]!.GetValue<string>());
        var port = JsonNode.Parse(stdout)!;
        Assert.Equal(message, port["error"]!.GetValue<string>());
        var diagnostic = Assert.Single(port["diagnostics"]!.AsArray())!;
        Assert.Equal(("explainer/patch-payload", message, "Use an artifact produced by the formal explainer CLI."),
            (diagnostic["code"]!.GetValue<string>(), diagnostic["message"]!.GetValue<string>(), diagnostic["evidence"]!["example"]!.GetValue<string>()));
        // The receipt around the diagnostic is Node's.
        foreach (var key in new[] { "error", "diagnostics" }) { node.AsObject().Remove(key); port.AsObject().Remove(key); }
        Assert.Equal(Js.Stringify(node), Js.Stringify(port));
    }

    // UPSTREAM-DEVIATION patch-binding (UPSTREAM-016, tt-a1i/archify#1085): commandPatch rebinds the bundle to its temporary
    // patched-draft.json (A:5333-5334) so the in-process deliver accepts it, and upstream's receipt and provenance then name that
    // draft as `input`. The port names the original draft. The page is parity since v3.3.5: both carry `sourcePath` only.
    static readonly Dictionary<string, string> PatchFiles = new()
    {
        ["author.json"] = "tests/fixtures/cli/inputs/explainer/patch-author.json",
        ["replacement.json"] = "tests/fixtures/cli/inputs/explainer/patch-replacement.json",
    };

    static JsonArray Steps(params string[][] runs) => [.. runs.Select(run => (JsonNode)new JsonObject { ["run"] = new JsonArray([.. run.Select(a => (JsonNode)a)]), ["exit"] = 0.0 })];

    static readonly string[] DeliverPage = ["deliver", "explainer", "author.json", "page.html", "--json"];

    // Node's patched rows. The page is parity since v3.3.5 (portableBundle drops `inputPath`, render.mjs:164). Still a deviation:
    // the receipt and the provenance sidecar name the temporary draft (`<TMP>\patched-draft.json`) in Node and the original draft
    // (`<WORK>\author.json`) in the port; and the port saves the patched draft and names it (UPSTREAM-028).
    [Theory, InlineData("explainer/patch-json"), InlineData("explainer/patch-human")]
    public void Patched_rows_match_node_but_the_temp_binding(string name)
    {
        var fixture = Load(name);
        var (exit, stdout, stderr, entries, sidecars, page) = Run(fixture);
        const string tempInput = "\"input\": \"<TMP>\\\\patched-draft.json\"";
        const string workInput = "\"input\": \"<WORK>\\\\author.json\"";
        var draft = name == "explainer/patch-json" ? ",\n  \"draft\": \"<WORK>\\\\out.archify.json\"" : "draft <WORK>\\out.archify.json\n";
        Assert.Contains(draft, stdout, StringComparison.Ordinal);
        Assert.Equal((fixture.Cli.Stdout.Replace(tempInput, workInput), fixture.Cli.Stderr, fixture.Cli.Exit), (stdout.Replace(draft, ""), stderr, exit));
        Assert.Contains(tempInput, fixture.Sidecars["out.delivery.json"], StringComparison.Ordinal);
        fixture.Sidecars["out.delivery.json"] = fixture.Sidecars["out.delivery.json"].Replace(tempInput, workInput);
        Assert.Equal(fixture.Entries.Append("out.archify.json").Order(StringComparer.Ordinal), entries);
        Assert.Equal(fixture.Sidecars, sidecars);
        Assert.Equal(fixture.Page, page);
    }

    static string[] Patch(string from, string to) => ["patch", "explainer", from, "first", "replacement.json", to, "--json"];

    // The page's prepared bundle (packed, as it is embedded).
    static JsonObject PreparedOf(string html) => JsonNode.Parse(ExplainerPipeline.ScanIds(html).Prepared!)!.AsObject();

    [Fact]
    public void Patched_page_does_not_embed_the_temp_draft()
    {
        string original = "", patched = "", sidecar = "", expectedInput = "";
        var (exit, stdout, _) = CliTestHost.Run(Patch("page.html", "out.html"), PatchFiles, setup: Steps(DeliverPage), inspect: work =>
        {
            original = File.ReadAllText(Path.Join(work, "page.html"));
            patched = File.ReadAllText(Path.Join(work, "out.html"));
            sidecar = File.ReadAllText(Path.Join(work, "out.delivery.json"));
            expectedInput = Path.Join(work, "author.json");
        });
        Assert.Equal(0, exit);
        Assert.DoesNotContain("\"inputPath\"", patched, StringComparison.Ordinal);
        Assert.DoesNotContain("archify-explainer-patch-", patched, StringComparison.Ordinal);
        Assert.DoesNotContain(Temp, patched, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Temp.Replace("\\", "\\\\"), patched, StringComparison.OrdinalIgnoreCase);
        foreach (var text in new[] { stdout, sidecar })
        {
            Assert.DoesNotContain("archify-explainer-patch-", text, StringComparison.Ordinal);
            Assert.DoesNotContain("patched-draft.json", text, StringComparison.Ordinal);
        }
        Assert.Equal("<WORK>\\author.json", JsonNode.Parse(stdout)!["input"]!.GetValue<string>());
        Assert.Equal(expectedInput, JsonNode.Parse(sidecar)!["input"]!.GetValue<string>());
        var (before, after) = (PreparedOf(original), PreparedOf(patched));
        Assert.Equal(before.Select(kv => kv.Key), after.Select(kv => kv.Key));
        // v3.5.0: a page carries neither its draft nor the path of it.
        Assert.True(after["draftOmitted"]!.GetValue<bool>());
        foreach (var key in new[] { "sourceText", "sourceMap", "sourcePath", "diagnostics" }) Assert.False(after.ContainsKey(key), key);

    }

    // A page keeps only the plotted columns of a data file, so its revision is not that of the prepared bundle; the receipt names the
    // page's. The replacement reads a new file: data the first page holds is taken from there, already trimmed.
    [Fact]
    public void Patch_receipt_names_the_revision_of_the_page_it_wrote()
    {
        static JsonObject Write(string file, string text) => new() { ["write"] = file, ["text"] = text };
        const string panel = "## What do the days show? {#first}\n\nOld text.\n\n@chart id=daily type=bar data=latency.csv x=day y=p50 unit=ms title=\"Latency\"\n";
        JsonArray setup =
        [
            Write("latency.csv", "day,p50,customer\nMon,12,Acme\nTue,14,Globex\n"),
            Write("page.md", "# How slow is it? {#slow}\n\nIt is slower on Tuesday.\n\n@meta locale=en\n\n" + panel
                + "\n## And the numbers? {#numbers}\n\nNot many.\n"),
            Write("panel.md", panel.Replace("latency.csv", "april.csv")),
            Write("april.csv", "day,p50,customer\nMon,9,Acme\nTue,8,Globex\n"),
            .. Steps(["deliver", "explainer", "page.md", "page.html", "--json"]).Select(step => step!.DeepClone()),
        ];
        var page = "";
        var (exit, stdout, _) = CliTestHost.Run(["patch", "explainer", "page.html", "first", "panel.md", "out.html", "--json"], new Dictionary<string, string>(),
            setup: setup, inspect: work => page = File.Exists(Path.Join(work, "out.html")) ? File.ReadAllText(Path.Join(work, "out.html")) : "");
        Assert.True(exit == 0, stdout);
        Assert.DoesNotContain("Globex", page, StringComparison.Ordinal);
        Assert.Contains($"data-revision=\"{JsonNode.Parse(stdout)!["revision"]!.GetValue<string>()}\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public void Patching_twice_gives_identical_pages()
    {
        byte[] first = [], second = [];
        var (exit, _, _) = CliTestHost.Run(Patch("page.html", "second.html"), PatchFiles, setup: Steps(DeliverPage, Patch("page.html", "first.html")), inspect: work =>
        {
            first = File.ReadAllBytes(Path.Join(work, "first.html"));
            second = File.ReadAllBytes(Path.Join(work, "second.html"));
        });
        Assert.Equal(0, exit);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Patched_page_passes_check_and_patches_again_with_its_draft()
    {
        // Known deviation (UPSTREAM-028): the patched draft is saved beside the page; upstream deletes it and refuses the second patch.
        var checks = new List<(int Exit, string Output)>();
        var (exit, stdout, _) = CliTestHost.Run(Patch("out.html", "again.html"), PatchFiles, setup: Steps(DeliverPage, Patch("page.html", "out.html")), inspect: work =>
        {
            Assert.True(File.Exists(Path.Join(work, "out.archify.json")));
            foreach (var args in new[] { new[] { "check", "out.html", "--json", "--require-provenance" }, ["check", "again.html", "--json", "--require-provenance"] })
            {
                var output = new StringWriter();
                checks.Add((Cli.Run(args, new CliIo(output, output, work, CliServices.Default)), output.ToString()));
            }
            Assert.DoesNotContain("\"inputPath\"", File.ReadAllText(Path.Join(work, "again.html")), StringComparison.Ordinal);
        });
        Assert.True(exit == 0, stdout);
        Assert.Equal("<WORK>\\again.archify.json", JsonNode.Parse(stdout)!["draft"]!.GetValue<string>());
        Assert.All(checks, check => Assert.True(check.Exit == 0, check.Output));
    }

    // UPSTREAM-028: a page patched in place, in a folder that holds the author's draft and another file under the next name; then patched
    // into another folder, from where a panel that names a new local image must still find it.
    [Fact]
    public void The_patched_draft_never_replaces_a_file_and_works_from_another_folder()
    {
        static JsonObject Write(string file, string text) => new() { ["write"] = file, ["text"] = text };
        const string draft = "# How slow is it? {#slow}\n\nIt is slower on Tuesday.\n\n@meta locale=en\n\n## Days {#first}\n\nOld text.\n\n"
            + "## Picture {#picture}\n\n@image path=asset.png alt=\"Dot\"\n";
        static string[] To(string from, string to) => ["patch", "explainer", from, "first", "panel.md", to, "--json"];
        JsonArray setup =
        [
            Write("page.archify.md", draft), Write("page-2.archify.md", "mine"), Write("picture.md", "## Picture {#picture}\n\n@image path=new.png alt=\"New dot\"\n"), Write("panel.md", "## Days {#first}\n\nNew text.\n\n"),
            .. Steps(["deliver", "explainer", "page.archify.md", "page.html", "--json"], To("page.html", "page.html")).Select(step => step!.DeepClone()),
        ];
        var (exit, stdout, _) = CliTestHost.Run(To("page.html", "sub/out.html"), new Dictionary<string, string> { ["asset.png"] = "tests/fixtures/cli/inputs/explainer/asset.png", ["new.png"] = "tests/fixtures/cli/inputs/explainer/asset.png" },
            setup: setup, inspect: work =>
            {
                Assert.Equal(draft, File.ReadAllText(Path.Join(work, "page.archify.md")));
                Assert.Equal("mine", File.ReadAllText(Path.Join(work, "page-2.archify.md")));
                Assert.Equal(draft.Replace("Old", "New"), File.ReadAllText(Path.Join(work, "page-3.archify.md")));
                var output = new StringWriter();
                Assert.True(Cli.Run(["patch", "explainer", "sub/out.html", "picture", "picture.md", "sub/again.html", "--json"], new CliIo(output, output, work, CliServices.Default)) == 0, output.ToString());
                Assert.Contains("New dot", File.ReadAllText(Path.Join(work, "sub", "again.html")), StringComparison.Ordinal);

                // A draft that cannot be saved does not undo the delivered page.
                using var locked = new FileStream(Path.Join(work, "locked.archify.md"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                StringWriter receipt = new(), errors = new();
                Assert.Equal(0, Cli.Run(To("page.html", "locked.html"), new CliIo(receipt, errors, work, CliServices.Default)));
                Assert.True(JsonNode.Parse(receipt.ToString())!.AsObject().TryGetPropertyValue("draft", out var none) && none is null);
                Assert.Contains("could not be saved beside the page", errors.ToString(), StringComparison.Ordinal);
            });
        Assert.True(exit == 0, stdout);
        Assert.Equal("<WORK>\\sub\\out.archify.md", JsonNode.Parse(stdout)!["draft"]!.GetValue<string>());
    }

    // doctor: upstream's explainer lines (A:6151, :6168-6170) and the port's Q3 forms of them.
    [Fact]
    public void Doctor_reports_the_explainer_lines()
    {
        var node = Load("explainer/doctor").Cli.Stdout;
        Assert.Contains("[ok] explainer renderer, schema, and example\n[ok] Draft guide dependencies (10 native types)\n[ok] Explainer runtime and reader assets\n", node);
        // git and Chromium injected as present (the real resource lookup stays), so the fact holds on a machine without either
        var (exit, stdout, _) = CliTestHost.Run(["doctor"], services: CliServices.Default with { GitOnPath = () => true, HeadlessShell = () => "x" });
        Assert.Equal(0, exit);
        Assert.Contains("[ok] explainer schema and example\n[ok] Draft guide authoring defaults\n[ok] Explainer runtime and reader assets\n", stdout);
    }

    // assertPreparedDependencies before the commit (A:5120-5123): a frozen file that changes after the check fails the commit, and
    // nothing is published.
    [Fact]
    public void A_dependency_changed_before_the_commit_is_refused()
    {
        var work = Directory.CreateTempSubdirectory("archify-explainer-").FullName;
        try
        {
            File.Copy(Path.Join(CliTestHost.RepoRoot, "tests", "fixtures", "cli", "inputs", "explainer", "image-draft.json"), Path.Join(work, "draft.json"));
            var asset = Path.Join(work, "asset.png");
            File.Copy(Path.Join(CliTestHost.RepoRoot, "tests", "fixtures", "cli", "inputs", "explainer", "asset.png"), asset);
            var store = new DeliveryStore
            {
                Check = (bytes, file) =>
                {
                    File.AppendAllText(asset, "mutation");
                    return Cli.CheckArtifact(bytes, file);
                },
            };
            var stdout = new StringWriter();
            var exit = Commands.DeliverCommand.Run(["explainer", "draft.json", "result.html", "--json"], new CliIo(stdout, new StringWriter(), work, CliServices.Default), store);
            var receipt = JsonNode.Parse(stdout.ToString())!;
            Assert.Equal((1, "commit", "explainer/dependency-changed"),
                (exit, receipt["stage"]!.GetValue<string>(), receipt["diagnostics"]![0]!["code"]!.GetValue<string>()));
            Assert.StartsWith($"Could not commit verified delivery \"{Path.Join(work, "result.html")}\": ", receipt["error"]!.GetValue<string>());
            Assert.False(File.Exists(Path.Join(work, "result.html")));
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // One fixture run in a fresh workdir: the tokenised, masked output, the entries, the masked sidecars and the portable page.
    static (int Exit, string Stdout, string Stderr, List<string> Entries, Dictionary<string, string> Sidecars, string? Page) Run(Fixture fixture)
    {
        List<string> entries = [];
        Dictionary<string, string> sidecars = [];
        string? page = null;
        var pageFile = fixture.Page is null ? null : PageFile(fixture.Cli.Args);
        var (exit, stdout, stderr) = CliTestHost.Run(fixture.Cli.Args, fixture.Cli.Files, setup: fixture.Cli.Setup, inspect: work =>
        {
            entries = [.. Directory.GetFileSystemEntries(work, "*", SearchOption.AllDirectories).Select(e => Path.GetRelativePath(work, e)).Order(StringComparer.Ordinal)];
            sidecars = entries.Where(e => IsSidecar(Path.GetFileName(e))).ToDictionary(e => e, e => Mask(CliTestHost.Tokenise(CliTestHost.ReadLf(Path.Join(work, e)), work)));
            if (pageFile is not null) page = PortablePage(CliTestHost.Tokenise(CliTestHost.ReadLf(Path.Join(work, pageFile)), work));
        });
        return (exit, Mask(stdout), Mask(stderr), entries, sidecars, page);
    }

    // The page a command writes: render's and deliver's output argument, patch's last positional.
    static string PageFile(string[] args) => args[0] == "patch" ? args.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).Last() : args[3];

    static bool IsSidecar(string name) =>
        name.EndsWith(".delivery.json", StringComparison.Ordinal) || name.EndsWith(".delivery-pending.json", StringComparison.Ordinal)
        || name == ".archify-delivery-lock.json";

    // The capture's masks: v4 ids, `archify-explainer-*` temp directories (raw and JSON-escaped), the human sha256 prefix, and in a
    // JSON text every artifact identity, explainer.preparedSha256 and the dropped `update`, re-serialised in its own layout.
    static readonly string Temp = Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
    static readonly Regex[] TempDirectories =
    [
        new(Regex.Escape(Temp.Replace("\\", "\\\\")) + @"\\\\archify-explainer-[a-z]+-[A-Za-z0-9._]+"),
        new(Regex.Escape(Temp) + @"\\archify-explainer-[a-z]+-[A-Za-z0-9._]+"),
    ];

    internal static string Mask(string text)
    {
        var masked = UuidV4().Replace(text, "<uuid>");
        foreach (var directory in TempDirectories) masked = directory.Replace(masked, "<TMP>");
        masked = HumanSha256().Replace(masked, "; sha256 <artifact>");
        if (!masked.StartsWith('{')) return masked;
        var value = MaskValue(DiagramLoader.ParseNode(masked))!.AsObject();
        value.Remove("update");
        return Js.Stringify(value, masked.Contains("\n  ", StringComparison.Ordinal) ? 2 : 0) + "\n";
    }

    static JsonNode? MaskValue(JsonNode? value) => value switch
    {
        JsonArray array => new JsonArray([.. array.Select(MaskValue)]),
        JsonObject obj => new JsonObject(obj.Select(kv => KeyValuePair.Create(kv.Key,
            kv.Key == "preparedSha256" && kv.Value is JsonValue v && v.TryGetValue<string>(out _) ? JsonValue.Create("<sha256>")
            : kv.Key == "artifact" && kv.Value.Str("sha256") is not null && kv.Value.Num("bytes") is not null ? JsonValue.Create("<artifact>")
            : MaskValue(kv.Value)))),
        _ => value?.DeepClone(),
    };

    // NormalizePage (Decision 1). No path is masked: a patched page carries none (render.mjs:164).
    static string PortablePage(string html) => PackedChild().Replace(html, m =>
    {
        using var gzip = new GZipStream(new MemoryStream(Convert.FromBase64String(m.Groups[1].Value)), CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        gzip.CopyTo(inflated);
        return $"\"htmlGzip\":\"gz-sha256:{Convert.ToHexStringLower(SHA256.HashData(inflated.ToArray()))}\"";
    });

    [GeneratedRegex("[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex UuidV4();

    [GeneratedRegex(@"; sha256 [0-9a-f]{12}$", RegexOptions.Multiline)]
    private static partial Regex HumanSha256();

    [GeneratedRegex("\"htmlGzip\":\"([A-Za-z0-9+/=]*)\"")]
    private static partial Regex PackedChild();
}
