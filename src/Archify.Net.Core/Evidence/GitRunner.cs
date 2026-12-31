using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Archify.Net;

/// <summary>
/// Node's <c>spawnSync('git', ['--no-replace-objects', '-C', root, ...args], { maxBuffer, env, input, timeout })</c> as
/// repository-evidence.mjs <c>spawnRepositoryGit</c> uses it: stdout as bytes, stderr drained and discarded.
/// </summary>
/// <remarks>
/// Spawn failures carry Node's error text, synthesised: <c>spawnSync git ENOENT</c>, <c>spawnSync git ENOBUFS</c>,
/// <c>spawnSync git ETIMEDOUT</c> or <c>spawnSync git EACCES</c>. Stated deviations: any other start errno prints its numeric code where Node prints
/// its name, and git is only taken from an absolute PATH entry (<see cref="OnPath"/>).
/// </remarks>
internal class GitRunner
{
    /// <summary>What is started. The diagnostic text always says <c>git</c>, the file upstream passes to spawnSync; tests point
    /// this at a missing executable to stand for a PATH without git.</summary>
    internal string Executable { get; init; } = "git";

    /// <summary>A git that stalls longer (a network share, a lock) is killed: upstream's <c>timeout: 60_000</c>.</summary>
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Added to the environment after every inherited <c>GIT_*</c> variable is dropped: upstream's isolation of the child (no lazy
    /// fetch, no transport, no prompt), not configuration of the port. Tests add <c>GIT_TRACE</c> here.</summary>
    internal Dictionary<string, string> Environment { get; } = new(StringComparer.Ordinal) { ["GIT_NO_LAZY_FETCH"] = "1", ["GIT_ALLOW_PROTOCOL"] = "", ["GIT_TERMINAL_PROMPT"] = "0" };

    internal readonly record struct Result(string? Error, int Status, byte[] Stdout)
    {
        public string Text => new UTF8Encoding(false).GetString(Stdout);   // encoding: 'utf8' (U+FFFD on invalid bytes)
    }

    // Virtual as a test seam: a subclass answers chosen commands with output a real repository cannot produce on Windows.
    public virtual Result Run(string root, IReadOnlyList<string> args, int maxBuffer, string? input = null)
    {
        if (OnPath(Executable, System.Environment.GetEnvironmentVariable("PATH")) is not { } executable) return new("spawnSync git ENOENT", -1, []);
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), CreateNoWindow = true,   // windowsHide
        };
        foreach (var arg in (string[])["--no-replace-objects", "-C", root, .. args]) start.ArgumentList.Add(arg);
        // Inside a git hook GIT_DIR, GIT_INDEX_FILE and others name the hook's repository, not `root` (explainer/sources.mjs gitEnv).
        foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) start.Environment.Remove(key);
        foreach (var (key, value) in Environment) start.Environment[key] = value;
        Process process;
        try { process = Process.Start(start)!; }
        catch (Win32Exception error) { return new($"spawnSync git {ErrnoName(error.NativeErrorCode)}", -1, []); }
        using (process)
        {
            // The first limit that trips names the error and kills the child; what it still writes is drained and dropped. Kill races
            // the child's own exit: every exception that race throws is ignored.
            string? tripped = null;
            void Stop(string errno)
            {
                if (Interlocked.CompareExchange(ref tripped, errno, null) is not null) return;
                try { process.Kill(entireProcessTree: true); }
                catch (Exception error) when (error is InvalidOperationException or Win32Exception or AggregateException) { }
            }
            // maxBuffer counts stdout and stderr together and trips only when strictly exceeded.
            long buffered = 0;
            bool Count(int length)
            {
                if (Interlocked.Add(ref buffered, length) <= maxBuffer) return true;
                Stop("ENOBUFS");
                return false;
            }
            using var timer = new Timer(_ => Stop("ETIMEDOUT"), null, Timeout, System.Threading.Timeout.InfiniteTimeSpan);
            // stdin runs beside the stdout read: `cat-file --batch` streams answers while it reads, so a large input would deadlock.
            // The helpers block on pipes, so they get dedicated threads rather than pool threads (PERF-001).
            // ponytail: the caller still blocks on them; an async API is the upgrade if a server needs one.
            var stdin = StartBlocking(() =>
            {
                try
                {
                    if (input is not null) process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(input));
                    process.StandardInput.Close();
                }
                catch (IOException) { }   // the child exited first (EPIPE), as Node ignores
            });
            var stderr = StartBlocking(() => Drain(process.StandardError.BaseStream, null, Count));
            var stdout = new MemoryStream();
            var output = StartBlocking(() => Drain(process.StandardOutput.BaseStream, stdout, Count));
            // A process whose parent is already gone survives the kill and can hold the pipes open. Node closes its ends and returns.
            // ponytail: its reader threads stay until that process ends; a Windows job object is the upgrade.
            if (!Task.WaitAll([stdin, stderr, output], Timeout + TimeSpan.FromSeconds(2)))
            {
                Stop("ETIMEDOUT");
                return new($"spawnSync git {tripped}", -1, []);
            }
            process.WaitForExit();
            return tripped is not null ? new($"spawnSync git {tripped}", -1, []) : new(null, process.ExitCode, stdout.ToArray());
        }
    }

    /// <summary>Starting a bare name looks in the current directory before PATH (CreateProcess on Windows, Process.Start elsewhere), so a
    /// repository that holds a <c>git.exe</c> would run it when Archify is started inside it. Only absolute PATH entries count here.</summary>
    internal static string? OnPath(string name, string? path)
    {
        if (Path.IsPathFullyQualified(name)) return name;
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        return (path ?? "").Split(Path.PathSeparator).Select(entry => entry.Trim('"')).Where(Path.IsPathFullyQualified).Select(entry => Path.Combine(entry, file))
            .FirstOrDefault(full => File.Exists(full) && (OperatingSystem.IsWindows()
                || (File.GetUnixFileMode(full) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0));
    }

    /// <summary>Test seam: told, from inside each started helper, whether it runs on a thread-pool thread.</summary>
    internal static volatile Action<bool>? OnHelperThread;

    static Task StartBlocking(Action work) => Task.Factory.StartNew(() =>
    {
        OnHelperThread?.Invoke(Thread.CurrentThread.IsThreadPoolThread);
        work();
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    static void Drain(Stream from, MemoryStream? into, Func<int, bool> withinLimit)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = from.Read(buffer)) > 0) if (withinLimit(read)) into?.Write(buffer, 0, read);
    }

    // libuv's names for the start failures a missing or unreadable git produces (ERROR_PATH_NOT_FOUND is ENOENT on Windows too).
    // ponytail: two names; add rows when another errno is ever met.
    static string ErrnoName(int code) => (OperatingSystem.IsWindows(), code) switch
    {
        (_, 2) or (true, 3) => "ENOENT",
        (true, 5) or (false, 13) => "EACCES",
        _ => code.ToString(CultureInfo.InvariantCulture),
    };
}
