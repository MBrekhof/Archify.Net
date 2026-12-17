using System.Text.Json.Nodes;
using Archify.Net.CodeAnalysis;

namespace Archify.Net.Cli.Commands;

// bin/archify.mjs:216-229 `code-analysis` dispatch and bin/check.mjs's main block. PORT-040 decision 5: `check` runs the port;
// the other subcommands name the card that ports them.
public static class CodeAnalysisCommand
{
    static readonly Dictionary<string, string> NotPorted = new()
    {
        ["prepare"] = "PORT-042", ["serve"] = "PORT-037", ["task"] = "PORT-038", ["verify-change"] = "PORT-038",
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
            var (exitCode, receipt) = Check.RunCheck(args, new Check.Host(io.Cwd, OperatingSystem.IsWindows(), warning => io.Err($"Warning: {warning}")));
            io.Out(json ? Check.FormatTerminalJson(receipt) : Check.FormatText(receipt));
            return exitCode;
        }
        catch (Exception error)
        {
            // PORT-040 decision 7: a non-diagnostic failure carries the .NET message.
            var diagnostics = error is CodeAnalysisException diagnostic ? diagnostic.Diagnostics : [new JsonObject
            {
                ["code"] = "internal/unclassified", ["severity"] = "error", ["message"] = error.Message, ["subject"] = new JsonObject(),
                ["evidence"] = new JsonObject(), ["supportedFixes"] = new JsonArray(),
            }];
            if (json) io.Out(Check.FormatTerminalJson(Ca.Receipt("error", new JsonObject { ["command"] = "check", ["diagnostics"] = diagnostics.DeepClone() })));
            else io.Err(string.Join("\n", diagnostics.Select(d => Check.FormatTerminalDiagnostic(d!))));
            return 2;
        }
    }
}
