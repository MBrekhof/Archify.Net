using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/task-command.mjs. Copyable commands target cmd.exe on Windows and POSIX sh elsewhere. PORT-040 decision 4: the command
// is `archify <args>` instead of `node <cli> <args>`, and upstream's base64 `node -e` launcher for cmd-hostile arguments
// (% ! " CR LF) is not ported. ponytail: such an argument is quoted as usual, so cmd may expand %vars% in it; port a launcher
// if a real path ever carries one.
public static partial class TaskCommand
{
    public static string? Task(string id, string root, string? @out, bool windows)
    {
        if (@out is null) return null;
        return ArchifyCommand(["code-analysis", "task", @out, "--root", root, "--format", "json"], windows) + $" --finding {Quote(id, windows)}";
    }

    // The command that records today's findings as a baseline, so a project can adopt the rules without failing CI.
    // PORT-040 decision 1: `--facts <path>` follows <repo-root> so the printed command runs in the port.
    public static string Baseline(string root, string? facts, string? language, string? config, bool windows, string baseline = "analysis-baseline.json") =>
        ArchifyCommand(["code-analysis", "check", root, .. facts is { Length: > 0 } ? new[] { "--facts", facts } : [], .. language is { Length: > 0 } ? new[] { "--language", language } : [],
            .. config is { Length: > 0 } ? new[] { "--config", config } : [],
            "--baseline", baseline, "--update-baseline", "--reason", "existing findings recorded when adopting Code Analysis"], windows);

    // Resumes an offline report with the same captured IR and settings, and the same facts file (port only, as above).
    public static string Start(string root, string? facts, string? ir, string @out, string locale, string? language, string? config, string? map, string baseline, string quality, bool windows)
    {
        (string, string?)[] options = [("--facts", facts), ("--ir", ir), ("--out", @out), ("--locale", locale), ("--language", language), ("--config", config), ("--map", map), ("--baseline", baseline), ("--quality", quality)];
        return ArchifyCommand(["start", root, .. options.Where(o => !string.IsNullOrEmpty(o.Item2)).SelectMany(o => new[] { o.Item1, o.Item2! })], windows);
    }

    public static string ArchifyCommand(IEnumerable<string> args, bool windows) => "archify " + string.Join(" ", args.Select(a => Quote(a, windows)));

    static string Quote(string text, bool windows) => windows ? CmdQuote(text) : PosixQuote(text);

    [GeneratedRegex(@"^[A-Za-z0-9_./:=@+\\-]+\z")] private static partial Regex CmdPlain();
    [GeneratedRegex(@"^[A-Za-z0-9_./:=@+-]+\z")] private static partial Regex PosixPlain();
    [GeneratedRegex(@"(\\+)\z")] private static partial Regex TrailingBackslashes();

    // Windows native argv parsing treats backslashes before the closing quote specially: a trailing separator is doubled.
    static string CmdQuote(string text) => CmdPlain().IsMatch(text) ? text : $"\"{TrailingBackslashes().Replace(text, "$1$1")}\"";

    static string PosixQuote(string text) => PosixPlain().IsMatch(text) ? text : $"'{text.Replace("'", "'\\''")}'";
}
