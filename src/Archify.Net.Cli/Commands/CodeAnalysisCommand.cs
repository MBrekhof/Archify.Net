using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;

namespace Archify.Net.Cli.Commands;

// bin/archify.mjs:216-229 `code-analysis` dispatch and bin/check.mjs's main block. PORT-040 decision 5: `check` runs the port;
// PORT-042 `prepare`; PORT-038 `task` and `verify-change`; PORT-037 `serve` and `archify start`; the other subcommands name the card that ports them.
public static class CodeAnalysisCommand
{
    static readonly Dictionary<string, string> NotPorted = new()
    {
        ["drift"] = "PORT-039", ["verify-drift"] = "PORT-039", ["import-review"] = "PORT-019",
    };

    public static int Run(string[] args, CliIo io)
    {
        var sub = args.Length > 0 ? args[0] : null;
        if (sub is not null && NotPorted.TryGetValue(sub, out var card))
        {
            io.Err($"archify code-analysis {sub} is not available in Archify.Net ({card}).");
            return 1;
        }
        if (sub == "prepare") return RunPrepare(args[1..], io);
        if (sub == "serve") return RunServe(args[1..], io);
        if (sub == "task") return RunTask(args[1..], io);
        if (sub == "verify-change") return RunVerifyChange(args[1..], io);
        if (sub != "check")
        {
            io.Err($"archify code-analysis commands: prepare, serve, check, task, verify-change, drift, verify-drift, import-review.\n{Cli.Usage()}");
            return 1;
        }
        return RunCheck(args[1..], io);
    }

    static int RunCheck(string[] args, CliIo io)
    {
        var json = args.Contains("--json");
        if (args.Length == 0 || args[0] is "--help" or "-h") { io.Out(Check.Usage); return 0; }
        try
        {
            var (exitCode, receipt) = Check.RunCheck(args, HostOf(io));
            io.Out(json ? Check.FormatTerminalJson(receipt) : Check.FormatText(receipt));
            return exitCode;
        }
        catch (Exception error)
        {
            // PORT-040 decision 7: a non-diagnostic failure carries the .NET message.
            var diagnostics = (error as CodeAnalysisException ?? Ca.Fail("internal/unclassified", error.Message)).Diagnostics;
            if (json) io.Out(Check.FormatTerminalJson(Ca.Receipt("error", new JsonObject { ["command"] = "check", ["diagnostics"] = diagnostics.DeepClone() })));
            else io.Err(string.Join("\n", diagnostics.Select(d => Check.FormatTerminalDiagnostic(d!))));
            return 2;
        }
    }

    // bin/task.mjs main block.
    static int RunTask(string[] args, CliIo io)
    {
        var json = args.Contains("--json");
        if (args.Length == 0 || args[0] is "--help" or "-h") { io.Out(TaskRun.Usage); return 0; }
        try
        {
            var (exitCode, body, receipt) = TaskRun.Run(args, io.Cwd, DateTime.UtcNow);
            if (json) io.Out(Js.Stringify(receipt, 2));
            else if (body is not null) io.Stdout.Write(body);
            else if (receipt.Str("action") == "question") io.Err($"Question orientation written to {receipt.Str("out")} (entry facts: {receipt.Str("evidence")}); complete {receipt.Str("workflow")}.");
            else io.Err($"Task {receipt.Str("taskId")} written to {receipt.Str("out")} (evidence: {receipt.Str("evidence")}).");
            return exitCode;
        }
        catch (Exception error)
        {
            var diagnostics = (error as CodeAnalysisException ?? Ca.Fail("internal/unclassified", error.Message)).Diagnostics;
            if (json) io.Out(Js.Stringify(Ca.Receipt("error", new JsonObject { ["command"] = "task", ["diagnostics"] = diagnostics.DeepClone() }), 2));
            else io.Err(string.Join("\n", diagnostics.Select(d => $"[{d.Str("code")}] {d.Str("message")}")));
            return 2;
        }
    }

    // bin/verify-change.mjs main block: always JSON.
    static int RunVerifyChange(string[] args, CliIo io)
    {
        if (args.Length == 0 || args[0] is "" or "--help" or "-h") { io.Out(VerifyChange.Usage); return 0; }
        try { io.Out(Js.Stringify(VerifyChange.Run(args, io.Cwd), 2)); return 0; }
        catch (Exception error)
        {
            var diagnostics = (error as CodeAnalysisException ?? Ca.Fail("verification/failed", "Could not verify the saved analysis and inputs.",
                new JsonObject { ["input"] = "analysis" }, null, VerifyChange.Reanalyze)).Diagnostics;
            io.Out(Js.Stringify(Ca.Receipt("error", new JsonObject { ["command"] = "verify-change", ["diagnostics"] = diagnostics.DeepClone() }), 2));
            return 2;
        }
    }

    static Check.Host HostOf(CliIo io) => new(io.Cwd, OperatingSystem.IsWindows(), warning => io.Err($"Warning: {warning}"));

    static (int, string, string) RunArchify(string[] argv, CliIo io)
    {
        StringWriter stdout = new(), stderr = new();
        return (Cli.Run(argv, io with { Stdout = stdout, Stderr = stderr }), stdout.ToString(), stderr.ToString());
    }

    // bin/archify.mjs:201-215 `start`: the live page, in a new temporary directory unless --out names one.
    public static int RunStart(string[] args, CliIo io)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h") { io.Out($"Usage: archify start {Cli.UsageOf("start")}"); return 0; }
        string? temporary = null;
        if (!args.Contains("--out"))
        {
            temporary = Directory.CreateTempSubdirectory($"archify-{Ca.Sha256(Check.Resolve(io.Cwd, args[0]))[..16]}-").FullName;
            args = [.. args, "--out", temporary];
        }
        return RunServer(args, io, view => $"Archify: {view.Url}\n" + (view.Delivered is { } diagram
            ? $"Diagram: {diagram}\nOpen the URL, then click \"Code Analysis\" to analyze."
            : $"Analysis: {Path.Join(view.Out, "analysis", "repo.analysis.html")}\nOpen the URL to analyze the repository.") + " Press Ctrl+C to stop.", temporary);
    }

    // bin/serve.mjs main block.
    static int RunServe(string[] args, CliIo io)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h") { io.Out(Prepare.ServeUsage); return 0; }
        return RunServer(args, io, view => (view.Delivered is { } diagram ? $"Diagram delivered: {diagram}" : "Standalone analysis")
            + $"\nCode Analysis: {view.Url}\n{(view.Delivered is not null ? "Open the URL and click \"Code Analysis\"." : "Open the URL to analyze the repository.")} Press Ctrl+C to stop.");
    }

    // `temporary` is the output folder that `start` made for this run: it goes when the server does not start.
    static int RunServer(string[] args, CliIo io, Func<Serve, string> announce, string? temporary = null)
    {
        Serve view;
        try { view = Serve.Start(args, HostOf(io), argv => RunArchify(argv, io)); }
        catch (Exception error)
        {
            io.Err(error.Message);
            try { if (temporary is not null) Directory.Delete(temporary, recursive: true); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { io.Err($"Could not remove temporary output: {cleanup.Message}"); }
            return error is Prepare.UsageException ? 2 : 1;
        }
        using (view)
        {
            io.Out(announce(view));
            io.Services.WaitForStop(view);
        }
        return 0;
    }

    // bin/prepare.mjs main block: one JSON line, whatever happens.
    static int RunPrepare(string[] args, CliIo io)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h") { io.Out(Prepare.Usage); return 0; }
        try
        {
            io.Out(Js.Stringify(Prepare.Run(args, HostOf(io), argv => RunArchify(argv, io))));
            return 0;
        }
        catch (Exception error)
        {
            var diagnostics = (error as CodeAnalysisException
                ?? Ca.Fail("analysis/prepare-failed", error.Message, null, null, "correct the reported input or environment, then rerun prepare")).Diagnostics;
            io.Out(Js.Stringify(Ca.Receipt("error", new JsonObject { ["command"] = "prepare", ["diagnostics"] = diagnostics.DeepClone() })));
            return 2;
        }
    }
}
