using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;

namespace Archify.Net.Cli.Commands;

// bin/archify.mjs:216-229 `code-analysis` dispatch and bin/check.mjs's main block. PORT-040 decision 5: `check` runs the port;
// PORT-042 `prepare`; the other subcommands name the card that ports them.
public static class CodeAnalysisCommand
{
    static readonly Dictionary<string, string> NotPorted = new()
    {
        ["serve"] = "PORT-037", ["task"] = "PORT-038", ["verify-change"] = "PORT-038",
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
