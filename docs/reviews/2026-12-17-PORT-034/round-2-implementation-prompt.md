REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out. Read-only git is
fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The uncommitted implementation of card PORT-034 on branch `repin-335` of C:\Projects\Archify.Net (working tree against
HEAD `8e746f6`). The diff without the four re-rendered showcase pages is
`docs/reviews/2026-12-17-PORT-034/round-2-implementation.diff`; `git diff -- showcase` shows those pages (three changed
lines each: `data-revision`, the notices block, the gzip payload of the embedded diagram pages).

The plan: `docs/superpowers/plans/2026-12-17-port034-notices-block.md` (its "Decision: a seam, not a golden rewrite"
overrides the card's test (b)). Key files: `src/Archify.Net.Core/Shared/SoftwareNotices.cs`, `src/Archify.Net.Core/Archify.cs`,
`src/Archify.Net.Core/Archify.Net.Core.csproj`, `tests/Archify.Net.{Core,Cli,Mcp}.Tests/UpstreamDefaults.cs`,
`tests/Archify.Net.Core.Tests/SoftwareNoticesTests.cs`, `docs/deviations.md` (the new "notices block" row).

Test run on this tree (`dotnet test --filter Category!=Browser`): Core 7,272 of 7,274 passed, Cli 1,066 of 1,067, Mcp 12
of 14. The 5 failures are the known red rows of the re-pin (two C3 SVG rows TZ-001/WB-001, the stale
`Unclassified_render_failure_names_the_input` and the two `SkillPackageTests` rows, all PORT-033). The Browser category
was not run.

Earlier rounds of this card: round 1 (plan), `docs/reviews/2026-12-17-PORT-034/round-1-plan-out.md` and
`round-1-plan-decisions.md`: 0/0/0.

Accepted for now, do not report (unless this change makes one worse; then say how):
- the five red rows above (TZ-001, WB-001, PORT-033);
- A1 has no test: no parity comparison runs the renderer in a subprocess (round 1, accepted);
- `Js.Sort` NaN order: PORT-035.

# Be pragmatic

Report only what would make a real page, explainer page, embedded diagram page or contact sheet carry the wrong block,
make a test pass while the port's real output is wrong, or make a parity comparison stop comparing against Node's bytes.
Not wanted: hostile input, style, naming, praise, features deferred to later cards. An empty findings list is the right
answer when the change is sound; do not pad.

Questions:
1. For each finding of earlier rounds: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
   Is that test real and does it exercise that path? (Round 1 had none; say so.)
2. Can the port-default tests (`FeedbackLinksDefaultTests` in Core, `PortNoticesContactSheetTests` in Cli) leave
   `SoftwareNotices.Override` null for a parity test that runs after them, or run while a parity test reads it? Read the
   constructor/Dispose and the finally block.
3. Does the explainer's `data-revision` or the payload of embedded diagram pages now differ between the port and Node in a
   parity test, i.e. does any explainer parity path render embedded diagrams outside the seam (a cache, a static
   prepared bundle)?
4. Does `SoftwareNotices.FromDirectory` read the files with the same bytes as the embedded resources (BOM, line endings;
   `.gitattributes` marks the four repo-root files `-text`)?
5. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING, SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input or test that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
