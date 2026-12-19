namespace Archify.Net.Cli;

// Q2: the in-process I/O contract. The writers carry UTF-8 without BOM (Program.Main); every line ends in "\n" on every OS,
// so commands write through Out/Err and never call WriteLine (which writes "\r\n" on Windows).
public sealed record CliIo(TextWriter Stdout, TextWriter Stderr, string Cwd, CliServices Services)
{
    // console.log(text)
    public void Out(string text) => Stdout.Write(text + "\n");
    // console.error(text)
    public void Err(string text) => Stderr.Write(text + "\n");
}

// The seams tests replace.
public sealed record CliServices
{
    public static readonly CliServices Default = new();
    // randomUUID() for receipt ids
    public Func<Guid> NewGuid { get; init; } = Guid.NewGuid;
    public Func<DateTimeOffset> Now { get; init; } = () => DateTimeOffset.UtcNow;
    // doctor's lookups and probes (Q3)
    public Func<string, bool> HasResource { get; init; } = Commands.DoctorCommand.HasResource;
    public Func<bool> GitOnPath { get; init; } = Commands.DoctorCommand.GitOnPath;
    public Func<string?> HeadlessShell { get; init; } = Commands.DoctorCommand.HeadlessShell;
    // install-browser's in-process installer (Q4)
    public Func<string[], int> PlaywrightMain { get; init; } = Microsoft.Playwright.Program.Main;
    // browser-check / visual-check (Q4): Playwright's pinned Chromium, the headless shell doctor probes for
    public Browser.IBrowserInspectorFactory BrowserInspectors { get; init; } = new Browser.PlaywrightInspectorFactory(Commands.DoctorCommand.HeadlessShell);
    // start and serve run until the process is stopped (PORT-037)
    public Action<CodeAnalysis.Serve> WaitForStop { get; init; } = _ => Thread.Sleep(Timeout.Infinite);
    // finalize's stages (Q2, Q5): deliver and check in process, browser-check through the browser gate
    public Finalize.IStageRunner StageRunner { get; init; } = new Finalize.StageRunner();
}
