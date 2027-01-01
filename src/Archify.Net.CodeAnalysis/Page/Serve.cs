using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// bin/serve.mjs startAnalysisView: the live page of one repository on 127.0.0.1. Without a diagram it analyzes on load, with one on a
// click. Where upstream starts a child process per run, the port uses a thread. HttpListener, so that the tool needs no ASP.NET runtime.
public sealed partial class Serve : IDisposable
{
    const int BodyLimit = 16 * 1024;

    readonly Prepare.Session session;
    readonly Check.Host host;
    readonly HttpListener listener;
    readonly string address, page, analysisDir;
    readonly Lock gate = new();
    Task<string>? pending;
    string? result;
    bool reviewing;

    public string Url { get; }
    public string Token { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
    public string? Delivered => session.Delivered;
    public string Baseline => session.Baseline;
    public string Out => session.Out;

    [GeneratedRegex(@"^[A-Z]{2,4}-(?:[0-9a-f]{12}|[0-9]{4,})\z")] private static partial Regex FindingId();
    [GeneratedRegex(@"^[A-Z]{2,4}-[0-9a-f]{12}\z")] private static partial Regex StableId();
    [GeneratedRegex(@"^[0-9a-f]{64}\z")] private static partial Regex Digest();
    [GeneratedRegex(@"^/source/([0-9a-f]{64})\z")] private static partial Regex SourceRoute();

    public static Serve Start(string[] argv, Check.Host host, Prepare.RunArchify archify) => new(Prepare.WithSession(argv, host, archify, (session, _) => session), host);

    Serve(Prepare.Session session, Check.Host host)
    {
        (this.session, this.host) = (session, host);
        analysisDir = Path.Join(session.Out, "analysis");
        var messages = new Translator(session.Locale).Messages;
        // prelude.js starts with the translator the analysis layer uses; the entry button gets the same function.
        var prelude = Schemas.Resource("overlay/prelude.js");
        var translator = prelude[(prelude.IndexOf("= ", StringComparison.Ordinal) + 2)..prelude.IndexOf(";\nwindow.", StringComparison.Ordinal)];
        var script = $"({Schemas.Resource("overlay/serve-client.js")})({Js.Quote(Token)}, {Js.Stringify(messages)}, {translator}, {(session.Ir is null ? "true" : "false")}, {Js.Quote("\n" + Schemas.Resource("overlay/client/entry.css"))})";
        var shell = session.Delivered is { } delivered ? Config.ReadUtf8(delivered) : Shell.Standalone(session.Locale, Path.GetFileName(session.Root));
        // A script or a text of the page can name the tag as well: the last one closes the page.
        var end = shell.LastIndexOf("</body>", StringComparison.Ordinal);
        page = shell.Insert(end < 0 ? shell.Length : end, $"<script>{script}</script>");
        (listener, address) = Listen();
        Url = $"http://{address}";
        _ = Task.Run(Accept);
    }

    // HttpListener cannot choose a port itself. Another program can take the free one before it is bound: try again with the next.
    static (HttpListener Listener, string Address) Listen()
    {
        for (var attempt = 1; ; attempt++)
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var address = $"127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
            probe.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://{address}/");
            try { listener.Start(); return (listener, address); }
            catch (HttpListenerException) when (attempt < 5) { listener.Close(); }
        }
    }

    public void Dispose() => listener.Close();

    async Task Accept()
    {
        while (true)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (!listener.IsListening) return;
                continue;
            }
            _ = Task.Run(() => Respond(context));
        }
    }

    async Task Respond(HttpListenerContext context)
    {
        (int Status, string Body, string Type) answer;
        try { answer = await Handle(context.Request); }
        catch (Exception error) { answer = (500, Js.Stringify(new JsonObject { ["error"] = error.Message }), Json); }
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(answer.Body);
            var response = context.Response;
            response.StatusCode = answer.Status;
            response.ContentType = answer.Type;
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes);
            response.Close();
        }
        catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException) { context.Response.Abort(); }   // the page was closed
    }

    const string Json = "application/json", Html = "text/html; charset=utf-8";

    async Task<(int, string, string)> Handle(HttpListenerRequest request)
    {
        if (request.UserHostName != address) return (403, "{}", Json);
        if (request.HttpMethod == "GET" && request.RawUrl!.Split('?')[0] == "/") return (200, page, Html);
        var source = SourceRoute().Match(request.RawUrl!);
        if (request.HttpMethod != "POST" || !source.Success && request.RawUrl is not ("/analyze" or "/task" or "/review")) return (404, "{}", Json);
        if (request.Headers["Origin"] != Url || request.Headers["X-Analysis-Token"] != Token) return (403, "{}", Json);
        if (source.Success) return ReadSource(source.Groups[1].Value);
        if (request.RawUrl == "/analyze") return await Analyze(request.Headers["X-Analysis-Refresh"] == "1");
        string text;
        try
        {
            if (await ReadBody(request.InputStream) is not { } body) return Error(413, "request too large");
            text = body;
        }
        catch (Exception error) when (error is HttpListenerException or IOException) { return Error(400, "request could not be read"); }
        return request.RawUrl == "/task" ? BuildTask(text) : SaveReview(text);
    }

    // A source that the page of this run, or of the run before, does not hold itself. The page tries again while an analysis runs (409).
    (int, string, string) ReadSource(string id)
    {
        try
        {
            return Output.WithAnalysisOutput(session.Out, _ => Output.ReadCapturedSource(analysisDir, id) ?? Output.ReadCapturedSource(Path.Join(session.Out, "analysis.previous"), id), host.Warn)
                is { } json ? (200, json, Json) : (404, "{}", Json);
        }
        catch (Exception error) { return (error is CodeAnalysisException known && IsBusy(known) ? 409 : 500, "{}", Json); }
    }

    static async Task<string?> ReadBody(Stream stream)
    {
        var buffer = new byte[BodyLimit + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
        return length > BodyLimit ? null : Encoding.UTF8.GetString(buffer, 0, length);
    }

    static (int, string, string) Error(int status, string message, JsonArray? diagnostics = null)
    {
        var body = new JsonObject { ["error"] = message };
        if (diagnostics is not null) body["diagnostics"] = diagnostics.DeepClone();
        return (status, Js.Stringify(body), Json);
    }

    static (int, string, string) Error(int status, CodeAnalysisException error) => Error(status, string.Join("\n", error.Diagnostics.Select(d => d.Str("message"))), error.Diagnostics);

    static bool IsBusy(CodeAnalysisException error) => error.Diagnostics.Any(d => d.Str("code") == Output.OutputBusy);

    // The first request runs the analysis, later ones get its page; a refresh runs it again. Requests during a run share it.
    async Task<(int, string, string)> Analyze(bool refresh)
    {
        // Before a cached page as well: it belongs to the delivered diagram.
        var unchanged = session.Ir is null;
        try { unchanged = unchanged || File.ReadAllBytes(session.Ir!).AsSpan().SequenceEqual(session.IrBytes); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        Task<string>? run;
        string? cached;
        lock (gate)
        {
            if (reviewing) return Error(409, "A review decision is being saved; retry when it has finished.");
            if (!unchanged) return Error(409, Ca.Fail("analysis/architecture-changed", "Architecture has changed. Please regenerate the diagram.",
                new JsonObject { ["file"] = session.Ir }, null, "restart with the updated IR to regenerate the diagram"));
            if (pending is null && (result is null || refresh)) pending = Task.Run(RunAnalysis);
            (run, cached) = (pending, result);
        }
        try { return (200, run is null ? cached! : await run, Html); }
        catch (Exception error)
        {
            var failure = error as CodeAnalysisException ?? Ca.Fail("internal/unclassified", error.Message);
            return Error(IsBusy(failure) ? 409 : 500, failure);
        }
    }

    string RunAnalysis()
    {
        try
        {
            var (html, _) = Output.WithAnalysisOutput(session.Out, lockPath => Prepare.RunAnalysis(session, lockPath, open: false, deferSources: true), host.Warn);
            lock (gate) result = html;
            return html;
        }
        finally { lock (gate) pending = null; }
    }

    JsonObject Read(string name) => Config.ReadJsonInput(Path.Join(analysisDir, name), name)!.AsObject();

    JsonNode? ReadBaseline() => File.Exists(session.Baseline) ? Review.LoadBaseline(session.Baseline) : null;

    JsonNode? ReadPrevious() => Review.LoadPrevious(Path.Join(session.Out, "analysis.previous", "findings.json"));

    // The saved view must belong to the saved findings; a missing one only matters to what renders it.
    void CheckViewContext(JsonObject findings)
    {
        if (!File.Exists(Path.Join(analysisDir, "view-context.json"))) return;
        Snapshot.AssertContextMatches(Config.ReadJsonInput(Path.Join(analysisDir, "view-context.json"), "review view"), Read("module-graph.json"), findings);
    }

    // A task for findings of the result on disk, checked against the working tree now. A page sends the claims it shows (`expected`);
    // without them the current result counts.
    (int, string, string) BuildTask(string text)
    {
        JsonNode? input;
        try { input = DiagramLoader.ParseNode(text.Length == 0 ? "{}" : text); }
        catch (System.Text.Json.JsonException) { input = null; }
        if (input is null) return Error(400, "request body must be JSON: {\"ids\": [...]}");
        var ids = input is JsonObject && input["ids"] is JsonArray list && list.All(Ca.IsString) ? list.Select(id => id!.GetValue<string>()).ToList() : [];
        if (ids.Count is 0 or > 20 || !ids.All(id => FindingId().IsMatch(id))) return Error(400, "ids must list 1–20 finding ids");
        var expected = input["expected"] as JsonObject;
        if (input.AsObject().ContainsKey("expected") && (expected is null || ids.Any(id => !Digest().IsMatch(expected.Str(id) ?? ""))))
            return Error(400, "expected must map every selected finding id to its displayed reviewTarget digest");
        static (int, string, string) Conflict(string code, string message, string fix) => Error(409, Ca.Fail(code, message, null, null, fix));
        lock (gate)
            if (pending is not null || reviewing)
                return Conflict("task/analysis-running", "An analysis or review update is running; build the task when it has finished.", "retry after the analysis completes");
        try
        {
            return Output.WithAnalysisOutput(session.Out, _ =>
            {
                if (!File.Exists(Path.Join(analysisDir, "findings.json"))) return Conflict("task/no-analysis", "Run the analysis before building a task.", "click Code Analysis first");
                JsonObject findings = Read("findings.json"), facts = Read("raw-facts.json");
                if (expected is not null && findings["diagnostics"]!.AsArray().Any(d => ids.Contains(d.Str("id")!) && Review.ReviewTargetDigest(d!) != expected.Str(d.Str("id")!)))
                    return Conflict("task/finding-changed", "The finding changed since this page was loaded. Re-analyze to refresh the displayed claim before exporting its task.",
                        "refresh the analysis page and review the current finding");
                var review = Review.ReviewAnalysis(findings, facts, ReadBaseline(), ReadPrevious());
                var captured = AiTask.Create(findings, facts, ids, [], review);
                CheckViewContext(findings);
                var task = Evidence.Verify(captured, SourceText.RealPath(session.Root) ?? session.Root, DateTime.UtcNow);
                return (200, Js.Stringify(new JsonObject { ["task"] = task, ["markdown"] = AiTask.RenderMarkdown(task) }), Json);
            }, host.Warn);
        }
        catch (Exception error)
        {
            var known = error as CodeAnalysisException;
            var failure = known ?? Ca.Fail("internal/unclassified", error.Message);
            return Error(IsBusy(failure) ? 409 : known is not null && !Output.NeedsOutputRecovery(known) ? 422 : 500, failure);
        }
    }

    // Accept or revoke one finding in the baseline of this session. An acceptance is bound to the claim shown and to evidence checked now.
    (int, string, string) SaveReview(string text)
    {
        JsonNode? input;
        try { input = DiagramLoader.ParseNode(text); }
        catch (System.Text.Json.JsonException) { return Error(400, "request body must be JSON"); }
        var accept = input.Str("action") == "accept";
        if (!accept && input.Str("action") != "revoke" || !StableId().IsMatch(input.Str("id") ?? "")) return Error(400, "review requires action accept/revoke and a stable finding id");
        if (accept && !Digest().IsMatch(input.Str("expected") ?? "")) return Error(400, "accept requires the reviewTarget digest shown with the finding");
        lock (gate)
        {
            if (pending is not null || reviewing) return Error(409, "An analysis or review update is running; retry after it finishes.");
            reviewing = true;
        }
        var saving = false;
        try { return Output.WithAnalysisOutput(session.Out, _ => Save(input!, accept, ref saving), host.Warn); }
        catch (Exception error)
        {
            var known = error as CodeAnalysisException;
            var failure = known ?? (saving
                ? Ca.Fail("baseline/write-failed", error.Message, null, null, "check that the configured baseline can be written, then retry")
                : Ca.Fail("review/preparation-failed", error.Message, null, null, "re-analyze the repository to rebuild its captured view, then retry"));
            return Error(IsBusy(failure) ? 409 : known is not null ? 422 : 500, failure);
        }
        finally { lock (gate) reviewing = false; }
    }

    (int, string, string) Save(JsonNode input, bool accept, ref bool saving)
    {
        var id = input.Str("id")!;
        if (!File.Exists(Path.Join(analysisDir, "findings.json"))) return Error(409, "Run an analysis before reviewing a finding.");
        JsonObject findings = Read("findings.json"), facts = Read("raw-facts.json");
        CheckViewContext(findings);
        var existing = ReadBaseline();
        JsonObject next;
        if (accept)
        {
            var diagnostic = findings["diagnostics"]!.AsArray().FirstOrDefault(d => d.Str("id") == id);
            if (diagnostic is null) return Error(409, "This finding is not in the current analysis; refresh the result.");
            if (Review.ReviewTargetDigest(diagnostic) != input.Str("expected")) return Error(409, "The finding changed since this page was loaded. Refresh the result before accepting.");
            var captured = AiTask.Create(findings, facts, [id], [], null);
            var evidence = Evidence.Verify(captured, SourceText.RealPath(session.Root) ?? session.Root, DateTime.UtcNow)["evidence"]!["findings"]![id]!;
            if ((evidence.Str("sourceStatus") ?? evidence.Str("status")) != "valid" || evidence.Str("reportBinding") == "changed")
                return (409, Js.Stringify(new JsonObject { ["error"] = "The captured evidence changed or cannot be checked. Re-analyze before accepting.", ["evidence"] = evidence.DeepClone() }), Json);
            next = Review.AcceptFinding(diagnostic, existing, input.Str("reason"));
        }
        else next = Review.RevokeFinding(id, existing);
        var review = Review.ReviewAnalysis(findings, facts, next, ReadPrevious());
        var (html, overview) = Snapshot.Render(analysisDir, session.Delivered, session.Root, review, deferSources: true);
        saving = true;
        Review.SaveBaseline(session.Baseline, next);
        lock (gate) result = html;
        var response = new JsonObject { ["saved"] = true, ["baseline"] = session.Baseline, ["review"] = review.DeepClone(), ["html"] = html, ["refreshRequired"] = false, ["artifactsSaved"] = true };
        try { Snapshot.Write(analysisDir, html, overview, review); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            response["artifactsSaved"] = false;
            response["warnings"] = new JsonArray(new JsonObject
            {
                ["code"] = "review/artifacts-not-updated",
                ["message"] = $"The baseline was saved and this server has the updated view, but disk view artifacts could not all be updated ({error.Message}). Re-analyze when the output directory is writable to refresh the saved files.",
            });
        }
        return (200, Js.Stringify(response), Json);
    }
}
