REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out. Read-only git is
fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-034 on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-17-port034-notices-block.md`. Every rendered page carries a
`<script type="application/json" id="archify-software-notices">` block (upstream `renderers/shared/software-notices.mjs`).
The port must emit its own four licence files there instead of upstream's, while the test suites keep comparing
against Node's unmodified output. The plan's section "Decision: a seam, not a golden rewrite" overrides the card's
test (b) as quoted in the plan.

Check the plan against the live tree:
- `src/Archify.Net.Core/Shared/SoftwareNotices.cs`, `src/Archify.Net.Core/Archify.cs:30-90`,
  `src/Archify.Net.Core/Explainer/ExplainerRender.cs:579`, `src/Archify.Net.Cli/Browser/BrowserReceipt.cs:240-260`,
  `src/Archify.Net.Core/Archify.Net.Core.csproj`;
- `tests/Archify.Net.{Core,Cli,Mcp}.Tests/UpstreamDefaults.cs`, `tests/Archify.Net.Core.Tests/SoftwareNoticesTests.cs`;
- every test that compares a page, a receipt, a page hash or a byte count with a golden (`tests/**/*.cs`), and every
  test that runs the renderer or the CLI in a subprocess (`Process.Start`, `StdioClientTransport`).

Earlier rounds of this card: none.

Accepted for now, do not report (unless this plan makes one worse; then say how):
- TZ-001 and WB-001 (two C3 SVG rows red);
- the skill package, README re-derivation beyond the one notices sentence, showcase re-translation,
  `Unclassified_render_failure_names_the_input`: PORT-033;
- `Js.Sort` NaN order: PORT-035.

# Be pragmatic

Report only what would make a test pass while the port's real output is wrong, make a real page carry the wrong
block, or make the plan's seam miss a comparison. Not wanted: hostile input, style, naming, praise, features deferred
to later cards. An empty findings list is the right answer when the plan is sound; do not pad.

Questions:
1. Earlier rounds: none, skip.
2. Does any test compare page bytes, a page sha256 or a page byte count produced outside the test process (a
   subprocess, a pre-rendered file on disk other than the four `showcase/explainer/*.html` pages, a fixture written by
   the port) so that the module-initializer seam would not reach it? Name the test.
3. Does anything read `SoftwareNotices.Html` (directly or through a cached value) before a test assembly's module
   initializer runs, or cache it so that clearing `Override` in the port-default collection has no effect?
4. Is there a page kind besides the diagram template, the explainer page and the contact sheet that carries the block?
5. Does running the port-default tests in Core's `PortDefaultsCollection` (DisableParallelization = true) actually keep
   them from racing the parallel parity tests that read the same static, given xUnit's collection scheduling? If not,
   what does?
6. Every ASSUMPTION the plan depends on (A1, A2 and any unstated one): name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong claim the plan rests on), SHOULD-FIX or ACCEPTED-RISK;
- the plan section against the file:line;
- the concrete input or test that goes wrong;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
