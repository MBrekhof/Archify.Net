using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;

namespace Archify.Net.Cli.Commands;

// bin/archify.mjs:216-229 `code-analysis` dispatch and bin/check.mjs's main block. PORT-040 decision 5: `check` runs the port;
// PORT-042 `prepare`; PORT-038 `task` and `verify-change`; the other subcommands name the card that ports them.
public static class CodeAnalysisCommand
{
    static readonly Dictionary<string, string> NotPorted = new()
    {
        ["serve"] = "PORT-037",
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

    // bin/prepare.mjs main block: one JSON line, whatever happens.
    static int RunPrepare(string[] args, CliIo io)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h") { io.Out(Prepare.Usage); return 0; }
        try
        {
            io.Out(Js.Stringify(Prepare.Run(args, HostOf(io), argv =>
            {
                StringWriter stdout = new(), stderr = new();
                return (Cli.Run(argv, io with { Stdout = stdout, Stderr = stderr }), stdout.ToString(), stderr.ToString());
            })));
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
