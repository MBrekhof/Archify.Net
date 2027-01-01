using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Archify.Net.CodeAnalysis;

// lib/output.mjs: the --out directory lock and the atomic publish of the five documents. Ported whole, the Linux /proc
// identity branch included (PORT-040 decision 6); only Windows is tested.
public static partial class Output
{
    const string RecoveryRequired = "analysis/output-recovery-required";
    public const string OutputBusy = "analysis/output-busy";
    // Read older labels for rollback diagnostics, without using them to prove ownership.
    [GeneratedRegex(@"^(?<version>v2-)?(?<scope>[0-9a-f]{16}|unknown)-(?<pid>[1-9][0-9]{0,9})-[0-9a-f]{16}(?:-(?<started>[0-9]{1,20}))?$")]
    private static partial Regex Owner();
    const string MovePlan = "move-plan.json";
    const string RollbackFailed = "rollback-failed";
    static readonly HashSet<string> UnmarkedRollbacks = [];
    static readonly string[] RecoveryFixes = ["retain the output and backups for recovery", "use another --out directory for a new run"];

    public static bool NeedsOutputRecovery(Exception error) =>
        error is CodeAnalysisException e && e.Diagnostics.Any(d => d.Str("code") == RecoveryRequired);

    // The claimant owns this directory from reading the comparison through publish. Keep backups when a rollback cannot
    // finish, so a retry cannot use mixed data. `warn` receives process.emitWarning's text.
    public static T WithAnalysisOutput<T>(string @out, Func<string, T> run, Action<string> warn)
    {
        Directory.CreateDirectory(@out);
        var lockPath = Path.Join(@out, ".archify-analysis.lock");
        var workspace = ClaimOutput(lockPath);
        var preserve = false;
        try { return run(workspace); }
        catch (Exception error) { preserve = NeedsOutputRecovery(error); throw; }
        finally
        {
            if (!preserve)
            {
                try { Rm(workspace); RemoveVacantLock(lockPath); }
                catch (Exception error)
                {
                    // Cleanup can warn about a retained lock without changing a committed gate result.
                    warn($"Could not remove the analysis output lock {Js.Quote(lockPath)} ({ErrorCode(error) ?? "unknown error"}).");
                }
            }
        }
    }

    static CodeAnalysisException Busy(string lockPath, long? pid = null) => Ca.Fail(OutputBusy, "An analysis already owns this output directory.",
        new JsonObject { ["out"] = Path.GetDirectoryName(lockPath), ["lock"] = lockPath }, new JsonObject { ["pid"] = pid },
        "retry after the other analysis finishes or choose another --out directory");

    static void RemoveVacantLock(string lockPath)
    {
        try { Directory.Delete(lockPath); }
        catch (Exception error) when (ErrorCode(error) is "ENOENT" or "ENOTEMPTY" or "EEXIST") { }
    }

    static string ClaimOutput(string lockPath)
    {
        var claimant = ProcessIdentity();
        var generation = claimant.Started is not null ? $"-{claimant.Started}" : "";
        var label = $"v2-{claimant.Scope ?? "unknown"}-{Environment.ProcessId}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8))}{generation}";
        var workspace = Path.Join(lockPath, label);
        var candidate = MkdTemp(Path.Join(Path.GetDirectoryName(lockPath), ".archify-analysis.claim-"));
        bool Claim()
        {
            // mkdir is exclusive even on Windows, where renaming a directory over an existing regular file can replace that file.
            var code = MkdirExclusive(lockPath);
            if (code is not null)
            {
                if (code is not ("EEXIST" or "ENOTEMPTY" or "EPERM" or "EACCES" or "ENOTDIR")) throw new IOException($"{code}: mkdir '{lockPath}'");
                return false;
            }
            var installed = false;
            try
            {
                Directory.Move(Path.Join(candidate, label), workspace);
                installed = true;
                // Older versions can replace the empty lock before the owner is named. Continue only if this is the sole owner.
                var owners = Directory.GetFileSystemEntries(lockPath);
                if (owners.Length != 1 || Path.GetFileName(owners[0]) != label) throw Busy(lockPath);
            }
            catch
            {
                if (installed) Rm(workspace);
                RemoveVacantLock(lockPath);
                throw;
            }
            return true;
        }
        try
        {
            Directory.CreateDirectory(Path.Join(candidate, label));
            if (Claim()) return workspace;
            List<FileSystemInfo> owners = [];
            try { if (OutputEntry(lockPath, directory: true)) owners = [.. new DirectoryInfo(lockPath).EnumerateFileSystemInfos()]; }
            catch (Exception error) when (ErrorCode(error) == "ENOENT") { }
            // Another claimant may have created the lock but not its owner yet. An unowned empty directory cannot safely be
            // reclaimed automatically.
            if (owners.Count == 0) throw Busy(lockPath);
            var owner = owners[0];
            var match = owners.Count == 1 && owner is DirectoryInfo ? Owner().Match(owner.Name) : null;
            var identity = match is { Success: true } ? match : null;
            long? pid = identity is not null ? long.Parse(identity.Groups["pid"].Value) : null;
            if (identity is null || pid > 0x7fffffff) throw Busy(lockPath, pid);

            var abandoned = Path.Join(lockPath, owner.Name);
            var plan = Path.Join(abandoned, MovePlan);
            // A workbench can stay alive after its publication has stopped.
            var rollbackFailed = UnmarkedRollbacks.Contains(owner.Name) || OutputEntry(Path.Join(abandoned, RollbackFailed));
            if (!rollbackFailed && !OwnerExited(identity, pid!.Value, claimant)) throw Busy(lockPath, pid);
            if (rollbackFailed || OutputEntry(plan))
            {
                var message = rollbackFailed
                    ? "An analysis publication still needs recovery after a failed rollback."
                    : "An interrupted analysis left a publication that needs recovery.";
                throw Ca.Fail(RecoveryRequired, message, new JsonObject { ["out"] = Path.GetDirectoryName(lockPath), ["lock"] = lockPath, ["plan"] = plan },
                    new JsonObject { ["pid"] = pid }, RecoveryFixes);
            }
            // Claim this exact abandoned owner. If two retries race, only one can move its unique name, and the public lock
            // never becomes vacant.
            try { Directory.Move(abandoned, workspace); }
            catch (Exception error) when (ErrorCode(error) == "ENOENT") { throw Busy(lockPath); }
            try { foreach (var entry in Directory.GetFileSystemEntries(workspace)) Rm(entry); }
            catch
            {
                // The remaining staging may still be undeletable. Restore the abandoned owner so another attempt can reclaim it.
                Directory.Move(workspace, abandoned);
                throw;
            }
            return workspace;
        }
        finally { Rm(candidate); }
    }

    static bool OwnerExited(Match owner, long pid, (string? Scope, string? Started) claimant)
    {
        if (!owner.Groups["version"].Success || claimant.Scope is null || owner.Groups["scope"].Value != claimant.Scope) return false;
        // process.kill(pid, 0): ESRCH means gone; EPERM (alive, not ours) counts as alive.
        try { using var process = Process.GetProcessById((int)pid); }
        catch (ArgumentException) { return true; }
        var ownerStarted = owner.Groups["started"].Success ? owner.Groups["started"].Value : null;
        if (claimant.Started is null || ownerStarted is null) return false;
        var started = LinuxStartTime(pid.ToString());
        return started is not null && started != ownerStarted;
    }

    static (string? Scope, string? Started) ProcessIdentity()
    {
        var platform = OperatingSystem.IsWindows() ? "win32" : OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsMacOS() ? "darwin" : "unknown";
        var scope = new JsonArray(platform, Dns.GetHostName());
        string? started = null;
        if (platform == "linux")
        {
            var boot = ReadProc("sys/kernel/random/boot_id").Trim();
            var pidNamespace = LinuxNamespace("pid");
            if (!BootId().IsMatch(boot) || pidNamespace is null) return (null, null);
            // Start ticks are expressed in the reader's time namespace. A proc mount from an ancestor PID namespace also uses
            // different IDs for /proc/<pid>.
            var timeNamespace = LinuxNamespace("time");
            scope.Add(boot); scope.Add(pidNamespace); scope.Add(timeNamespace);
            var procPid = NsTgid().Match(ReadProc("self/status")) is { Success: true } m ? m.Groups[1].Value : null;
            if (timeNamespace is not null && procPid == Environment.ProcessId.ToString()) started = LinuxStartTime("self");
        }
        return (Ca.Sha256(Js.Stringify(scope))[..16], started);
    }

    [GeneratedRegex("^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$", RegexOptions.IgnoreCase)] private static partial Regex BootId();
    [GeneratedRegex(@"^NStgid:[ \t]+([0-9]+)[ \t]*$", RegexOptions.Multiline)] private static partial Regex NsTgid();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
    [GeneratedRegex("^[0-9]{1,20}$")] private static partial Regex Ticks();

    // `${dev}:${ino}` of /proc/self/ns/<name>. ponytail: .NET has no stat dev/ino, so the link target ("pid:[4026531836]")
    // stands in; it identifies the namespace the same way. Only the scope hash depends on it.
    static string? LinuxNamespace(string name)
    {
        try { return File.ResolveLinkTarget($"/proc/self/ns/{name}", returnFinalTarget: false)?.Name ?? (File.Exists($"/proc/self/ns/{name}") ? name : null); }
        catch { return null; }
    }

    static string ReadProc(string file)
    {
        try { return File.ReadAllText($"/proc/{file}"); }
        catch { return ""; }
    }

    static string? LinuxStartTime(string pid)
    {
        var stat = ReadProc($"{pid}/stat");
        var commandEnd = stat.LastIndexOf(") ", StringComparison.Ordinal);
        if (commandEnd < 0) return null;
        // The parenthesized command may contain spaces and closing parentheses. Field 22 (starttime) is the twentieth field
        // after the command.
        var fields = Whitespace().Split(stat[(commandEnd + 2)..].Trim());
        var started = fields.Length > 19 ? fields[19] : null;
        return started is not null && Ticks().IsMatch(started) ? started : null;
    }

    // true when `target` is a regular file (or, with `directory`, a directory); false when it does not exist; a conflict otherwise.
    public static bool OutputEntry(string target, bool directory = false)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(target); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return false; }
        var isLink = attributes.HasFlag(FileAttributes.ReparsePoint);
        var isDirectory = attributes.HasFlag(FileAttributes.Directory);
        if (!isLink && (directory ? isDirectory : !isDirectory)) return true;
        throw Ca.Fail("analysis/output-path-conflict", $"An analysis output path is occupied by an unexpected entry: {target}",
            new JsonObject { ["file"] = target }, null, "choose another --out directory or move the conflicting entry");
    }

    const string SourceStore = "source-snippets";

    // The sources a live page does not hold (Overlay.Snippets), each in a file named by the SHA-256 of its JSON.
    public static Func<JsonObject, string> CapturedSourceWriter(string dir)
    {
        var store = Path.Join(dir, SourceStore);
        return snippet =>
        {
            var json = Js.Stringify(snippet);
            var id = Ca.Sha256(json);
            if (!OutputEntry(store, directory: true) && MkdirExclusive(store) is { } code) throw new IOException($"{code}: mkdir '{store}'");
            var file = Path.Join(store, $"{id}.json");
            if (!OutputEntry(file)) WriteNew(file, json, ownerOnly: true);
            return id;
        };
    }

    // `id` is 64 hex digits. Null when there is no such source, or its file no longer has that content.
    public static string? ReadCapturedSource(string dir, string id)
    {
        var store = Path.Join(dir, SourceStore);
        var file = Path.Join(store, $"{id}.json");
        if (!OutputEntry(dir, directory: true) || !OutputEntry(store, directory: true) || !OutputEntry(file)) return null;
        var json = File.ReadAllBytes(file);
        return Convert.ToHexStringLower(SHA256.HashData(json)) == id ? Encoding.UTF8.GetString(json) : null;
    }

    // All destinations have been made vacant by the time their move is applied. Reverse order restores both the staged
    // candidate and any public entries.
    public static void PublishAnalysisMoves(List<(string from, string to)> moves, string lockPath)
    {
        var plan = Path.Join(lockPath, MovePlan);
        WriteNew(plan, Js.Stringify(new JsonArray([.. moves.Select(m => (JsonNode?)new JsonArray(m.from, m.to))]), 2));
        var applied = new List<(string from, string to)>();
        try
        {
            foreach (var (from, to) in moves) { Rename(from, to); applied.Add((from, to)); }
        }
        catch (Exception error)
        {
            while (applied.Count > 0)
            {
                var (from, to) = applied[^1];
                try { Rename(to, from); applied.RemoveAt(applied.Count - 1); }
                catch (Exception rollback)
                {
                    applied.Reverse();
                    var evidence = new JsonObject
                    {
                        ["publishError"] = error.Message, ["rollbackError"] = rollback.Message,
                        ["restore"] = new JsonArray([.. applied.Select(m => (JsonNode?)new JsonObject { ["from"] = m.to, ["to"] = m.from })]),
                    };
                    // The plan already protects the backups if recording the terminal state also fails.
                    try { WriteNew(Path.Join(lockPath, RollbackFailed), ""); }
                    catch (Exception markerError)
                    {
                        UnmarkedRollbacks.Add(Path.GetFileName(lockPath));
                        evidence["recoveryMarkerError"] = markerError.Message;
                    }
                    throw Ca.Fail(RecoveryRequired, "Analysis publication failed and the previous output could not be fully restored.",
                        new JsonObject { ["out"] = Path.GetDirectoryName(Path.GetDirectoryName(lockPath)), ["lock"] = lockPath, ["plan"] = plan },
                        evidence, RecoveryFixes);
                }
            }
            throw;
        }
    }

    public static void WriteCheckOutputs(string @out, string lockPath, IEnumerable<(string name, string contents)> files)
    {
        var candidates = Path.Join(lockPath, "next");
        var backups = Path.Join(lockPath, "previous");
        Directory.CreateDirectory(candidates);
        Directory.CreateDirectory(backups);
        var moves = new List<(string from, string to)>();
        foreach (var (name, contents) in files)
        {
            var target = Path.Join(@out, name);
            var candidate = Path.Join(candidates, name);
            var existing = OutputEntry(target);
            if (existing && File.GetAttributes(target).HasFlag(FileAttributes.ReadOnly))   // fs.accessSync(target, W_OK)
                throw new UnauthorizedAccessException($"EPERM: operation not permitted, access '{target}'");
            WriteNew(candidate, contents);
            if (existing)
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(candidate, File.GetUnixFileMode(target));
                moves.Add((target, Path.Join(backups, name)));
            }
            moves.Add((candidate, target));
        }
        PublishAnalysisMoves(moves, lockPath);
    }

    // --- fs primitives ---

    // writeFileSync(file, text, { flag: 'wx' })
    static void WriteNew(string file, string text, bool ownerOnly = false)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (ownerOnly && !OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(file, options);
        var bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes);
    }

    static void Rename(string from, string to)
    {
        if (Directory.Exists(from)) Directory.Move(from, to);
        else File.Move(from, to);
    }

    // fs.rmSync(target, { recursive: true, force: true })
    static void Rm(string target)
    {
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        else if (File.Exists(target)) File.Delete(target);
    }

    // fs.mkdtempSync(prefix): prefix + six random characters.
    static string MkdTemp(string prefix)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
        while (true)
        {
            var path = prefix + RandomNumberGenerator.GetString(alphabet, 6);
            if (MkdirExclusive(path) is not { } code) return path;
            if (code != "EEXIST") throw new IOException($"{code}: mkdtemp '{prefix}XXXXXX'");
        }
    }

    // fs.mkdirSync(path): null on success, else the libuv error code. Directory.CreateDirectory succeeds on an existing
    // directory, so the exclusive create goes to the OS.
    static string? MkdirExclusive(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            if (CreateDirectoryW(path, IntPtr.Zero)) return null;
            return Marshal.GetLastPInvokeError() switch
            {
                183 or 80 => "EEXIST", 5 => "EPERM", 2 or 3 => "ENOENT", 267 => "ENOTDIR", var code => $"UNKNOWN({code})",
            };
        }
        if (mkdir(path, Convert.ToInt32("700", 8)) == 0) return null;
        return Marshal.GetLastPInvokeError() switch
        {
            17 => "EEXIST", 1 => "EPERM", 13 => "EACCES", 2 => "ENOENT", 20 => "ENOTDIR", 39 or 66 => "ENOTEMPTY", var code => $"UNKNOWN({code})",
        };
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateDirectoryW(string path, IntPtr securityAttributes);

    [DllImport("libc", SetLastError = true)]
    static extern int mkdir([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    // Node's error.code for the .NET exceptions these fs calls raise.
    public static string? ErrorCode(Exception error) => error switch
    {
        FileNotFoundException or DirectoryNotFoundException => "ENOENT",
        UnauthorizedAccessException => "EPERM",
        IOException io => (io.HResult & 0xFFFF) switch { 145 => "ENOTEMPTY", 183 or 80 => "EEXIST", 32 or 33 => "EBUSY", 2 or 3 => "ENOENT", _ => null },
        _ => null,
    };
}
