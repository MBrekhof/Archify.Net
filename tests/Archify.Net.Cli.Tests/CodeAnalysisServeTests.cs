using System.Text;
using System.Text.Json.Nodes;
using Archify.Net.Cli.Commands;
using Archify.Net.CodeAnalysis;
using Microsoft.Playwright;
using Xunit;

namespace Archify.Net.Cli.Tests;

// PORT-037: the requests of tools/code-analysis-serve-seeds.mjs sent to the port's server, which Cli.Run starts, and compared with
// upstream's answers. The facts file is swapped before each analysis, as the sources were read again there. Further down, what
// upstream's answers cannot show.
public partial class CodeAnalysisReplayTests
{
    static readonly HttpClient Http = new();

    public static TheoryData<string> ServeCases() => [.. Directory.GetFiles(Path.Combine(CodeAnalysisGoldens.Root, "serve"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal)];

    static (int Exit, string Out, string Err) Started(string work, string[] argv, Func<Serve, Task> use)
    {
        StringWriter stdout = new(), stderr = new();
        var exit = Cli.Run(argv, new CliIo(stdout, stderr, work, CliServices.Default with { WaitForStop = view => use(view).GetAwaiter().GetResult() }));
        return (exit, stdout.ToString(), stderr.ToString());
    }

    static async Task<(int Status, string Type, string Text)> Send(Serve view, string send, string? body = null, JsonObject? headers = null)
    {
        var (method, target) = (send.Split(' ')[0], send.Split(' ')[1]);
        using var request = new HttpRequestMessage(new HttpMethod(method), view.Url + target);
        if (body is not null) request.Content = new ByteArrayContent(new UTF8Encoding(false).GetBytes(body));
        var all = method == "GET" ? new Dictionary<string, string?>() : new() { ["Origin"] = view.Url, ["X-Analysis-Token"] = view.Token };
        foreach (var (key, value) in headers ?? []) all[key] = value?.GetValue<string>();
        foreach (var (key, value) in all) if (value is not null) Assert.True(request.Headers.TryAddWithoutValidation(key, value));
        using var response = await Http.SendAsync(request);
        Assert.Equal("no-store", response.Headers.GetValues("Cache-Control").Single());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        return ((int)response.StatusCode, response.Content.Headers.ContentType!.ToString(), Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync()));
    }

    // The capture tool's pack().
    static string PackedResponse(string text, string type, bool get)
    {
        static string Upstream(string rel) => File.ReadAllText(Path.Combine(CliTestHost.RepoRoot, "upstream", "modules", "code-analysis", "overlay", rel));
        if (get && type.StartsWith("text/html", StringComparison.Ordinal))
        {
            var client = Upstream("serve-client.js");
            var at = text.IndexOf($"<script>({client})(", StringComparison.Ordinal);
            Assert.True(at >= 0, "the page has no start script");
            return $"<PAGE:{Ca.Sha256(text[..at])}>" + Chinese.Aggregate(text[at..], (t, locale) => t.Replace(Js.Stringify(DiagramLoader.ParseNode(Upstream($"messages.{locale}.json"))), $"<ASSET:{locale}>")).Replace(client, "<ASSET:serve-client.js>").Replace(Js.Quote(Upstream("client/entry.css"))[1..^1], "<ASSET:entry.css>");
        }
        if (type.StartsWith("text/html", StringComparison.Ordinal)) return Packed("repo.analysis.html", text);
        var body = DiagramLoader.ParseNode(text)!.AsObject();
        if (body.Str("html") is not { } html) return text;
        body.Remove("html");
        return Js.Stringify(body) + "\n" + Packed("repo.analysis.html", html);
    }

    [Theory, MemberData(nameof(ServeCases))]
    public void Serves_what_upstream_serves(string name)
    {
        var doc = CodeAnalysisGoldens.Case($"serve/{name}");
        var work = Directory.CreateTempSubdirectory("archify-ca-").FullName;
        var facts = Path.Combine(Directory.CreateTempSubdirectory("archify-ca-facts-").FullName, "facts.json");
        try
        {
            CopyTree(Path.Combine(CodeAnalysisGoldens.Root, "trees", doc.Str("tree")!), Path.Join(work, "repo"));
            Directory.SetCreationTimeUtc(Path.Join(work, "repo"), DateTime.UtcNow.AddMinutes(-1));
            foreach (var (rel, text) in doc["files"]!.AsObject()) Put(Path.Join(work, rel), text!.GetValue<string>());
            var args = doc["args"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray();
            var (exit, _, stderr) = Started(work, ["code-analysis", "serve", args[0], "--facts", facts, .. args[1..]], async view =>
            {
                var index = 0;
                foreach (var step in doc["steps"]!.AsArray().Select(s => s!.AsObject()))
                {
                    var at = $"{name} step {++index} {step.Str("send")}";
                    if (step["write"] is JsonObject write) { Put(Path.Join(work, write.Str("file")!), write.Str("text")); continue; }
                    if ((step["edit"] ?? step["set"]) is JsonObject change)
                    {
                        var file = Path.Join(work, change.Str("file")!);
                        if (step["edit"] is not null) File.WriteAllText(file, Js.ReplaceFirst(CliTestHost.ReadLf(file), change.Str("from")!, _ => change.Str("to")!), new UTF8Encoding(false));
                        else
                        {
                            var target = DiagramLoader.ParseNode(CliTestHost.ReadLf(file))!;
                            var keys = change.Str("path")!.Split('/')[1..];
                            keys[..^1].Aggregate(target, (n, k) => n[k]!)[keys[^1]] = change["value"]?.DeepClone();
                            File.WriteAllText(file, Ca.StableJson(target), new UTF8Encoding(false));
                        }
                        continue;
                    }
                    if (step.Str("facts") is { } id) File.Copy(Path.Combine(CodeAnalysisGoldens.Root, "facts", id + ".json"), facts, overwrite: true);
                    var before = Snapshot(work);
                    var (status, type, text) = await Send(view, step.Str("send")!, step.Str("body"), step["headers"]!.AsObject());
                    var mask = step.Str("response")!.Contains("cli/input-not-json", StringComparison.Ordinal);
                    var actual = Actual(PackedResponse(text, type, step.Str("send")!.StartsWith("GET", StringComparison.Ordinal)), work, facts, mask)
                        .Replace(view.Token, "<TOKEN>").Replace(view.Url["http://".Length..], "<ADDRESS>");
                    var expected = Expected(step.Str("response")!, mask);
                    Assert.True(step["status"]!.GetValue<double>() == status && step.Str("type") == type && expected == actual,
                        $"{at}: {status} {type}\n--- expected {step["status"]} {step.Str("type")}\n{expected}\n--- actual\n{actual}");
                    var written = Snapshot(work).Where(p => !before.TryGetValue(p.Key, out var old) || old != p.Value).ToDictionary(p => p.Key, p => Actual(Packed(p.Key, p.Value), work, facts, false));
                    var expectedWritten = step["written"]!.AsObject().ToDictionary(p => p.Key, p => Expected(p.Value!.GetValue<string>(), false));
                    Assert.Equal(expectedWritten.Keys.Order(StringComparer.Ordinal), written.Keys.Order(StringComparer.Ordinal));
                    foreach (var (rel, contents) in expectedWritten) Assert.True(contents == written[rel], $"{at}: {rel} differs\n--- expected\n{contents}\n--- actual\n{written[rel]}");
                }
            });
            Assert.True(exit == 0, stderr);
        }
        finally { DeleteTree(work); DeleteTree(Path.GetDirectoryName(facts)!); }
    }

    static string CSharpRepo(out string work)
    {
        work = Directory.CreateTempSubdirectory("archify-ca-").FullName;
        CopyTree(Path.Combine(CodeAnalysisGoldens.Root, "trees", "cs-question"), Path.Join(work, "repo"));
        return Path.Join(work, "repo");
    }

    [Fact]
    public void Start_reads_a_csharp_repository_into_a_new_temporary_directory_and_shares_a_run()
    {
        var root = CSharpRepo(out var work);
        string? outDir = null, url = null;
        try
        {
            var (exit, stdout, stderr) = Started(work, ["start", "repo"], async view =>
            {
                (outDir, url) = (view.Out, view.Url);
                Assert.False(Directory.Exists(Path.Join(view.Out, "analysis")));   // nothing runs before a request
                var pages = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Send(view, "POST /analyze")));
                Assert.All(pages, page => Assert.Equal((200, pages[0].Text), (page.Status, page.Text)));
                Assert.False(Directory.Exists(Path.Join(view.Out, "analysis.previous")));   // one run for all four

                // Tasks and reviews during a run are refused by the server's own state, before the output lock. Only a run that was
                // still busy after both answers proves it, so a quick one is repeated.
                var ownLock = Path.Join(view.Out, ".archify-analysis.lock");
                for (var attempt = 1; ; attempt++)
                {
                    Assert.True(attempt <= 20, "no run lasted long enough");
                    var run = Send(view, "POST /analyze", headers: new JsonObject { ["X-Analysis-Refresh"] = "1" });
                    while (!Directory.Exists(ownLock) && !run.IsCompleted) await Task.Delay(1);
                    var during = await Task.WhenAll(Send(view, "POST /task", """{"ids":["COMP-000000000000"]}"""), Send(view, "POST /review", """{"action":"revoke","id":"COMP-000000000000"}"""));
                    var busy = !run.IsCompleted;
                    Assert.Equal(200, (await run).Status);
                    if (!busy) continue;
                    Assert.All(during, answer => Assert.Equal(409, answer.Status));
                    Assert.Contains("task/analysis-running", during[0].Text, StringComparison.Ordinal);
                    Assert.Contains("An analysis or review update is running", during[1].Text, StringComparison.Ordinal);
                    break;
                }
                var last = (await Send(view, "POST /analyze")).Text;

                // Another program at work on the same directory: nothing is read or written, and the last page stays.
                Directory.CreateDirectory(ownLock);
                var refused = await Send(view, "POST /analyze", headers: new JsonObject { ["X-Analysis-Refresh"] = "1" });
                Assert.Equal(409, refused.Status);
                Assert.Contains("analysis/output-busy", refused.Text, StringComparison.Ordinal);
                Assert.Equal(409, (await Send(view, "POST /review", """{"action":"revoke","id":"COMP-000000000000"}""")).Status);
                Assert.Equal(409, (await Send(view, "POST /task", """{"ids":["COMP-000000000000"]}""")).Status);
                Assert.Equal(last, (await Send(view, "POST /analyze")).Text);
            });
            Assert.True(exit == 0, stderr);
            Assert.StartsWith(Path.Join(Path.GetTempPath(), $"archify-{Ca.Sha256(root)[..16]}-"), outDir, StringComparison.OrdinalIgnoreCase);
            Assert.Equal($"Archify: {url}\nAnalysis: {Path.Join(outDir, "analysis", "repo.analysis.html")}\nOpen the URL to analyze the repository. Press Ctrl+C to stop.\n", stdout);
            Assert.ThrowsAny<HttpRequestException>(() => Http.GetAsync(url).GetAwaiter().GetResult());   // stopped
        }
        finally { DeleteTree(work); if (outDir is not null) DeleteTree(outDir); }
    }

    // The live page in Chromium: analyze, copy a task, accept, edit and re-analyze, revoke. Screenshots go to serve-screens/ beside the test.
    [Trait("Category", "Browser")]
    [Theory]
    [InlineData(ColorScheme.Dark, false), InlineData(ColorScheme.Light, false), InlineData(ColorScheme.Dark, true), InlineData(ColorScheme.Light, true)]
    public void Live_page_analyzes_copies_a_task_and_saves_a_review(ColorScheme scheme, bool diagram)
    {
        Assert.True(DoctorCommand.HeadlessShell() is not null, "Playwright Chromium is not installed: run `archify install-browser`.");
        CSharpRepo(out var work);
        var heavy = Path.Join(work, "repo", "src", "Heavy.cs");
        Put(heavy, "class Heavy\n{\n    int Pick(int x)\n    {\n" + string.Concat(Enumerable.Range(0, 30).Select(i => $"        if (x == {i}) return {i};\n")) + "        return 0;\n    }\n}\n");
        Put(Path.Join(work, "arch.json"), CodeAnalysisGoldens.Case("serve/diagram")["files"]!["arch.json"]!.GetValue<string>());
        try
        {
            var (exit, _, stderr) = Started(work, ["start", "repo", "--out", "out", .. diagram ? new[] { "--ir", "arch.json" } : []], async view =>
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(new() { ExecutablePath = DoctorCommand.HeadlessShell(), Headless = true });
                await using var context = await browser.NewContextAsync(new() { ColorScheme = scheme, ViewportSize = new() { Width = 1440, Height = 900 }, Permissions = ["clipboard-read", "clipboard-write"] });
                context.SetDefaultTimeout(20000);
                var page = await context.NewPageAsync();
                var errors = new List<string>();
                page.PageError += (_, error) => errors.Add(error);
                var screens = Directory.CreateDirectory(Path.Join(AppContext.BaseDirectory, "serve-screens")).FullName;
                Task Shot(string step) => page.ScreenshotAsync(new() { Path = Path.Join(screens, $"{(diagram ? "diagram" : "standalone")}-{scheme}-{step}.png"), Animations = ScreenshotAnimations.Disabled });

                await page.GotoAsync(view.Url);
                if (diagram)
                {
                    await Shot("1-before");
                    Assert.False(Directory.Exists(Path.Join(view.Out, "analysis")));
                    await page.ClickAsync("#code-analysis-start");
                }
                await page.Locator("#analysis-refresh").WaitForAsync();
                await Shot("2-analyzed");
                var id = Config.ReadJsonInput(Path.Join(view.Out, "analysis", "findings.json"), "test")!["diagnostics"]!.AsArray().First(d => d.Str("code") == "complexity/function").Str("id")!;
                await page.EvaluateAsync("id => window.__archifyShowFinding(id, 'summary')", id);
                await page.ClickAsync(".quick-copy:visible");
                await page.Locator(".quick-copy[aria-label=Copied]").WaitForAsync();
                Assert.Contains("Heavy.cs", await page.EvaluateAsync<string>("() => navigator.clipboard.readText()"), StringComparison.Ordinal);

                await page.ClickAsync(".review-action");
                await page.FillAsync("textarea[name=reason]", "a lookup table");
                await Shot("3-accepting");
                await page.ClickAsync(".review-confirm");
                await page.Locator(".review-reason", new() { HasText = "a lookup table" }).WaitForAsync();
                await Shot("4-accepted");
                Assert.Contains(id, File.ReadAllText(view.Baseline), StringComparison.Ordinal);

                File.AppendAllText(heavy, "class Added { int Two(int x) => x; }\n");
                await page.ClickAsync("#analysis-refresh");
                await page.WaitForFunctionAsync("() => document.getElementById('bauify-atlas-data')?.textContent.includes('Added')");
                await page.Locator("#analysis-refresh").WaitForAsync();
                await Shot("5-reanalyzed");
                Assert.True(Directory.Exists(Path.Join(view.Out, "analysis.previous")));
                Assert.Empty(errors);
            });
            Assert.True(exit == 0, stderr);
        }
        finally { DeleteTree(work); }
    }

    [Fact]
    public void Start_prints_its_usage_and_refuses_bad_arguments()
    {
        var root = CSharpRepo(out var work);
        try
        {
            static Task Never(Serve view) => throw new InvalidOperationException("the server started");
            var (exit, stdout, _) = Started(work, ["start"], Never);
            Assert.Equal(0, exit);
            Assert.StartsWith("Usage: archify start <repo-root> [--facts raw-facts.json] [--ir ", stdout, StringComparison.Ordinal);
            Assert.Equal(2, Started(work, ["start", "repo", "--out", "out", "--locale", "fr"], Never).Exit);
            var (pr, _, error) = Started(work, ["start", "repo", "--out", "out", "--pr", "1"], Never);
            Assert.Equal(1, pr);
            Assert.Contains("PORT-019", error, StringComparison.Ordinal);
            Assert.False(Directory.Exists(Path.Join(work, "out")));

            // PORT-069: a start that fails takes its own temporary folder away, and leaves a folder the user named.
            string[] Temporary() => Directory.GetDirectories(Path.GetTempPath(), $"archify-{Ca.Sha256(root)[..16]}-*");
            var named = Directory.CreateDirectory(Path.Join(work, "named")).FullName;
            Assert.Equal(2, Started(work, ["start", "repo", "--locale", "fr"], Never).Exit);
            Assert.Equal(1, Started(work, ["start", "repo", "--ir", "missing.json"], Never).Exit);
            Assert.Equal(1, Started(work, ["start", "repo", "--ir", "missing.json", "--out", named], Never).Exit);
            Assert.Empty(Temporary());
            Assert.True(Directory.Exists(named));
        }
        finally { DeleteTree(work); }
    }

    // PORT-069, upstream #2001: the start script belongs to the page, not to a script or text in it that names a closing body tag.
    [Theory]
    [InlineData("<html><body><script>var a = '</body>';</script><p>end</p></body></html>", "<html><body><script>var a = '</body>';</script><p>end</p>", "</body></html>")]
    [InlineData("<html><p>end</p></html>", "<html><p>end</p></html>", "")]
    public async Task Start_script_goes_before_the_last_closing_body_tag(string delivered, string before, string after)
    {
        CSharpRepo(out var work);
        Put(Path.Join(work, "arch.json"), CodeAnalysisGoldens.Case("serve/diagram")["files"]!["arch.json"]!.GetValue<string>());
        var diagram = "";
        try
        {
            using var view = Serve.Start([Path.Join(work, "repo"), "--out", Path.Join(work, "out"), "--ir", Path.Join(work, "arch.json")], new Check.Host(work, OperatingSystem.IsWindows(), _ => { }), argv =>
            {
                Put(diagram = argv[3], delivered);
                return (0, "", "");
            });
            var page = (await Send(view, "GET /")).Text;
            Assert.StartsWith(before + "<script>(function client(", page, StringComparison.Ordinal);
            Assert.EndsWith(")</script>" + after, page, StringComparison.Ordinal);

            // An unexpected failure of a run names its stage.
            File.Delete(diagram);
            var (status, _, failure) = await Send(view, "POST /analyze");
            Assert.Equal(500, status);
            var diagnostic = DiagramLoader.ParseNode(failure)!["diagnostics"]![0]!;
            Assert.Equal(("internal/unclassified", "overlay"), (diagnostic.Str("code"), diagnostic["evidence"].Str("stage")));
        }
        finally { DeleteTree(work); }
    }

    static string LargeRepo(out string work)
    {
        var root = CSharpRepo(out work);
        // In a page each < takes six characters, so this passes the 8 MiB that a page may hold.
        Put(Path.Join(root, "src", "Padding.cs"), "class Padding { }\n" + string.Concat(Enumerable.Repeat($"// {new string('<', 97)}\n", 15000)));
        Put(Path.Join(root, "src", "Heavy.cs"), "class Heavy\n{\n    int Pick(int x)\n    {\n" + string.Concat(Enumerable.Range(0, 30).Select(i => $"        if (x == {i}) return {i};\n")) + "        return 0;\n    }\n}\n");
        return root;
    }

    // PORT-069, upstream's interactive.test.mjs: the sources of a large repository stay out of the live page and are read on demand.
    [Fact]
    public void Sources_of_a_large_repository_are_read_on_demand()
    {
        var root = LargeRepo(out var work);
        var config = Path.Join(work, "config.json");
        Put(config, "{}");
        try
        {
            var (exit, _, stderr) = Started(work, ["start", "repo", "--out", "out", "--config", "config.json"], async view =>
            {
                static JsonObject Snippets(string html) =>
                    DiagramLoader.ParseNode(html.Split("id=\"bauify-analysis\">")[1].Split("</script>")[0])!["snippets"]!.AsObject();
                static string Id(string html, string file)
                {
                    Assert.True(html.Length < 4 * 1024 * 1024, $"the page has {html.Length} characters");
                    Assert.All(Snippets(html), p => Assert.Equal(["total", "sourceId"], p.Value!.AsObject().Select(q => q.Key)));
                    return Snippets(html)[file].Str("sourceId")!;
                }
                async Task<string> Analyze(bool again = false)
                {
                    var (status, _, text) = await Send(view, "POST /analyze", headers: again ? new JsonObject { ["X-Analysis-Refresh"] = "1" } : null);
                    Assert.True(status == 200, text);
                    return text;
                }
                async Task<string?> First(string id)
                {
                    var (status, type, text) = await Send(view, $"POST /source/{id}");
                    Assert.Equal((200, "application/json"), (status, type));
                    Assert.Equal(id, Ca.Sha256(text));
                    return DiagramLoader.ParseNode(text)!["lines"]![0]!.GetValue<string>();
                }

                const string heavy = "src/Heavy.cs";
                var first = Id(await Analyze(), heavy);
                Assert.Equal("class Heavy", await First(first));
                Assert.Equal(403, (await Send(view, $"POST /source/{first}", headers: new JsonObject { ["X-Analysis-Token"] = null })).Status);
                Assert.Equal(404, (await Send(view, $"POST /source/{new string('0', 64)}")).Status);
                Assert.Equal(404, (await Send(view, $"GET /source/{first}")).Status);
                var ownLock = Path.Join(view.Out, ".archify-analysis.lock");
                Directory.CreateDirectory(ownLock);
                Assert.Equal(409, (await Send(view, $"POST /source/{first}")).Status);
                Directory.Delete(ownLock);

                // The page keeps its text after an edit, after the next run and after one that failed.
                Put(Path.Join(root, heavy), "// edited\n" + CliTestHost.ReadLf(Path.Join(root, heavy)));
                Assert.Equal("class Heavy", await First(first));
                var second = Id(await Analyze(again: true), heavy);
                Assert.NotEqual(first, second);
                Assert.Equal("class Heavy", await First(first));
                Assert.Equal("// edited", await First(second));
                Put(config, "{");
                Assert.Equal(500, (await Send(view, "POST /analyze", headers: new JsonObject { ["X-Analysis-Refresh"] = "1" })).Status);
                Assert.Equal(second, Id(await Analyze(), heavy));
                Assert.Equal("// edited", await First(second));

                // A review renders the page again.
                var finding = Config.ReadJsonInput(Path.Join(view.Out, "analysis", "findings.json"), "test")!["diagnostics"]!.AsArray().First(d => d.Str("code") == "complexity/function")!;
                var (reviewed, _, answer) = await Send(view, "POST /review", Js.Stringify(new JsonObject { ["action"] = "accept", ["id"] = finding.Str("id"), ["expected"] = Review.ReviewTargetDigest(finding), ["reason"] = "a table" }));
                Assert.True(reviewed == 200, answer);
                Assert.Equal(second, Id(DiagramLoader.ParseNode(answer).Str("html")!, heavy));

                // A file that no longer has its content is not served.
                File.AppendAllText(Path.Join(view.Out, "analysis", "source-snippets", second + ".json"), " ");
                Assert.Equal(404, (await Send(view, $"POST /source/{second}")).Status);

                // Nor is anything behind a link.
                string previous = Path.Join(view.Out, "analysis.previous"), store = Path.Join(previous, "source-snippets"), elsewhere = Path.Join(work, "elsewhere");
                foreach (var entry in new[] { previous, store, Path.Join(store, first + ".json") })
                {
                    Assert.Equal("class Heavy", await First(first));
                    var folder = Directory.Exists(entry);
                    Directory.Move(entry, elsewhere);
                    if (folder) Directory.CreateSymbolicLink(entry, elsewhere); else File.CreateSymbolicLink(entry, elsewhere);
                    Assert.Equal(500, (await Send(view, $"POST /source/{first}")).Status);
                    if (folder) Directory.Delete(entry); else File.Delete(entry);
                    Directory.Move(elsewhere, entry);
                }

                // `prepare` writes a page for the disk: no server, so every source is in it.
                Put(config, "{}");
                StringWriter stdout = new(), errors = new();
                Assert.True(Cli.Run(["code-analysis", "prepare", "repo", "--out", "offline"], new CliIo(stdout, errors, work, CliServices.Default)) == 0, $"{stdout}{errors}");
                Assert.False(Directory.Exists(Path.Join(work, "offline", "analysis", "source-snippets")));
                Assert.Equal("// edited", Snippets(File.ReadAllText(Path.Join(work, "offline", "analysis", "repo.analysis.html")))[heavy]!["lines"]![0]!.GetValue<string>());
            });
            Assert.True(exit == 0, stderr);
        }
        finally { DeleteTree(work); }
    }

    // The same in Chromium: a finding shows its source, which the page asks for.
    [Trait("Category", "Browser")]
    [Theory, InlineData(ColorScheme.Dark, "en"), InlineData(ColorScheme.Light, "zh-TW")]
    public void Live_page_loads_a_source_of_a_large_repository(ColorScheme scheme, string locale)
    {
        Assert.True(DoctorCommand.HeadlessShell() is not null, "Playwright Chromium is not installed: run `archify install-browser`.");
        LargeRepo(out var work);
        try
        {
            var (exit, _, stderr) = Started(work, ["start", "repo", "--out", "out", "--locale", locale], async view =>
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(new() { ExecutablePath = DoctorCommand.HeadlessShell(), Headless = true });
                await using var context = await browser.NewContextAsync(new() { ColorScheme = scheme, ViewportSize = new() { Width = 1440, Height = 900 } });
                context.SetDefaultTimeout(20000);
                var page = await context.NewPageAsync();
                var errors = new List<string>();
                page.PageError += (_, error) => errors.Add(error);
                var reads = 0;
                page.Request += (_, request) => { if (request.Url.Contains("/source/", StringComparison.Ordinal)) reads++; };
                await page.GotoAsync(view.Url + (scheme == ColorScheme.Light ? "/?theme=light" : ""));
                await page.Locator("#analysis-refresh").WaitForAsync();
                var id = Config.ReadJsonInput(Path.Join(view.Out, "analysis", "findings.json"), "test")!["diagnostics"]!.AsArray().First(d => d.Str("code") == "complexity/function").Str("id")!;
                await page.EvaluateAsync("id => window.__archifyShowFinding(id, 'summary')", id);
                await page.Locator("[data-file='src/Heavy.cs']:visible").First.ClickAsync();
                await page.GetByText("if (x == 0) return 0;").First.WaitForAsync();
                Assert.True(reads > 0, "the page did not ask for the source");
                await page.ScreenshotAsync(new() { Path = Path.Join(Directory.CreateDirectory(Path.Join(AppContext.BaseDirectory, "serve-screens")).FullName, $"large-{scheme}-{locale}.png"), Animations = ScreenshotAnimations.Disabled });
                Assert.Equal(locale, await page.EvaluateAsync<string>("() => document.documentElement.lang"));
                Assert.Empty(errors);
            });
            Assert.True(exit == 0, stderr);
        }
        finally { DeleteTree(work); }
    }

    // overlay/i18n.mjs analysisLocale: the locale of a diagram.
    [Theory]
    [InlineData("zh-TW", "zh-TW"), InlineData("zh-Hant", "zh-TW"), InlineData("zh-hk", "zh-TW"), InlineData("zh-MO", "zh-TW"), InlineData("zh-Hant-HK", "zh-TW")]
    [InlineData("zh-cn", "zh-CN"), InlineData("zh", "en"), InlineData("zh-Hant-SG", "en"), InlineData("zh-TW\n", "en"), InlineData(null, "en")]
    public void Locale_of_a_diagram_selects_the_texts(string? authored, string expected) => Assert.Equal(expected, Translator.Locale(authored));
}
