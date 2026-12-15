REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: read other revisions with `git -C C:/projects/archify show <tag>:<path>`,
`git -C C:/projects/archify diff v3.2.0 v3.3.5 -- <paths>` and `git -C C:/projects/archify grep <pattern> <tag> -- <paths>`.
The checkout there is at tag v3.3.5 (commit 9045d283), skill root C:\projects\archify\archify.

# What is reviewed

The implementation of card PORT-014 (chain card C1, "re-pin the oracle") in C:\Projects\Archify.Net, a C# port of the
Node tool archify. Branch `repin-335`, commit range `master..9fb5ac4` (seven commits: e9ce3e9 plan, 90970d5 re-copy
upstream, 2788fdf licence files and notices block, 8951100 template blocks / locales / usage, cdab229 capture tooling
and re-minted fixtures, 2cd5e8b contact-sheet fix and capture gaps, 9fb5ac4 hand-written expectations).

The diff of the hand-written files is docs/reviews/2026-12-14-PORT-014/round-2-implementation.diff (2,435 lines:
src/, tools/, the csproj files, upstream/UPSTREAM.md, docs/deviations.md, README.md, NOTICE, tests/*/*.cs). The other
~1,300 changed files are upstream copies (`upstream/**`) and fixtures minted by the capture scripts
(`tests/fixtures/**`, `tests/goldens/**`); read them where a question needs it, do not review them line by line.

Key files:
- src/Archify.Net.Core/Shared/TemplateWriter.cs, Shared/SoftwareNotices.cs, Archify.cs, Explainer/ExplainerRender.cs
- src/Archify.Net.Cli/Cli.cs, Commands/{Deliver,Finalize,Validate,Examples,Doctor}.cs, Browser/BrowserReceipt.cs
- tools/capture-fixtures.mjs (new: `taggedImport`, the `v335` group near the end), tools/capture-cli-fixtures.mjs
  (new: `--with-layout` rows, the folded `sidecar-failure` group at the end), tools/capture-gate-scripts.mjs,
  tools/explainer-seeds/{run.mjs,fixes.mjs,pages.json,cases.json}
- tests/Archify.Net.Core.Tests/{UpstreamDefaults,ParityTests,SoftwareNoticesTests,TemplateWriterTests,ChartParityTests,ExplainerParityTests}.cs,
  tests/Archify.Net.Cli.Tests/{UpstreamDefaults,CliTestHost,DispatchTests,FinalizeCommandTests}.cs
- upstream at v3.3.5: archify/renderers/shared/{cli.mjs,utils.mjs,software-notices.mjs}, archify/bin/**,
  archify/assets/template.html, archify/explainer/render.mjs, archify/scripts/render-examples.mjs

# The plan

docs/superpowers/plans/2026-12-14-port014-upstream-335.md. "Decisions (Martin, 2026-12-14)" overrides everything else;
do not argue with those decisions. Sections "C1 (PORT-014): re-pin the oracle", Tasks 1 to 5, are what this diff
implements. The branch is RED BY DESIGN after this card: 886 of 7,700 tests fail, each mapped to a later chain card in
.superpowers/sdd/2026-12-14-port014/red-list.md (with red-cli.md and red-explainer.md beside it). Missing renderer
behaviour of v3.3.5 is therefore NOT a finding; a failure that the red list maps to the wrong card, or behaviour no
card covers, is.

# Earlier rounds

Round 1 (plan): docs/reviews/2026-12-14-PORT-014/round-1-plan-out.md and round-1-plan-decisions.md. Read both.

# Assumption register

This repo has none. Decided during implementation, each revertable (report one only if it is wrong, not if you would
have chosen otherwise):
- The notices block carries upstream's four files byte for byte (the port's own NOTICE lines live in the repo-root
  NOTICE, which is the embedded file), so pages are compared with Node's unmodified goldens and no substitution seam
  exists.
- Decision 8 (feedback footer off by default) is one mutable internal static, `TemplateWriter.FeedbackLinksWhenAbsent`;
  each test assembly switches it on in a module initializer so that goldens stay Node's output; `FeedbackLinksDefaultTests`
  runs in a non-parallel collection and pins the public default. The explainer's `@meta feedback_links` waits for C12.
- `validate --with-layout` is accepted and ignored until C9 (no argument gates yet); `--no-update-notice` is accepted and
  has no effect (decision 4).
- The capture's fixed explainer oracle (tools/explainer-seeds/fixes.mjs) applies decision 3 of PORT-009 (default locale
  `en`) at the three v3.3.5 sites.
- `renderers/shared/repository-evidence.mjs` changes join chain card C2.
- The `finalize --repo-root` autoRepair fixture of plan Task 4 Step 3 is left to C11 (the CLI harness has no git
  repository step).

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Everything the red list maps to C2..C15.
- UPSTREAM-001 (CARD-2181) and UPSTREAM-015 (CARD-2527): upstream examples that fail upstream's own gates; the capture
  prints "upstream finalize fails: …" for them.
- PERF-003 / archify#1072: the workflow `offset += 12` probe deviation stays.
- `docs/deviations.md` rows that upstream fixed are listed in its "Re-pin to v3.3.5" section and removed at C15.

# Scope

Correctness of what C1 built: the template pipeline (FEEDBACK / DIAGNOSIS sections, the two new data placeholders, the
notices block in diagrams, the explainer and the contact sheet), the CLI argument and usage changes, Doctor/Examples
lists, the capture tooling (does every fixture come from upstream v3.3.5 and reach the branch it claims; is anything
still minted from v3.2.0 or by hand; is anything nondeterministic), the test seams, and the red list as the chain's
work list. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list is the right
answer when the change is sound; do not pad.

# Questions

1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is
   that test real and does it exercise that path?
2. `TemplateWriter.Apply` against `renderers/shared/utils.mjs` and `cli.mjs` at v3.3.5: is the order of operations the
   same (notices insertion, DIAGNOSIS strip, FEEDBACK strip, localisation, placeholders)? Is there an input where the
   port keeps or drops a block upstream does not: `meta.repository` falsy but present, a non-architecture type with a
   repository, `feedback_links` given as a non-boolean, a template with CRLF?
3. The feedback seam: can a test in any of the three assemblies observe the wrong default because of test ordering or
   parallelism? Does production code (CLI, MCP server, library callers) ever see the seam switched on?
4. Is any output of the port that upstream v3.3.5 produces still covered by NO fixture, so a later card could ship a
   difference unnoticed? Known and listed in the red list: autoRepair, repositoryReferences, codeAnalysisOffer, a
   successful --repo-root run, `inspect explainer`, export-svg. Name others.
5. The capture: `taggedImport` in tools/capture-fixtures.mjs edits upstream modules in memory by anchor. Can an anchor
   match silently in the wrong place or not at all without the run failing? Does the `v335` group's `add()` assert the
   branch each row is named for (read the predicates)? Are there fixtures in tests/fixtures or tests/goldens that no
   capture script writes (stale by construction)?
6. The folded sidecar-failure group in tools/capture-cli-fixtures.mjs: same cases and assertions as the deleted
   tools/capture-sidecar-failure-fixtures.mjs (git show master:tools/capture-sidecar-failure-fixtures.mjs)? Does
   `--only explainer` still work with it?
7. The five deviations turned to parity in 9fb5ac4 (ChartParityTests, ExplainerParityTests, ExplainerCommandTests):
   does each edited test still prove something, and did any edit weaken a check that should have stayed?
8. The red list: pick ten failing tests across assemblies from the trx summary
   .superpowers/sdd/2026-12-14-port014/red-raw.md and check the card each is mapped to. Is any mapped to a
   card that cannot turn it green, and does any chain card depend on a later one because of that?
9. Every ASSUMPTION the design depends on: name the test that proves it, or say none exists.

# Finding format

Each finding: a severity, BLOCKING (a leak, data loss, more open than the spec, injection, or a wrong claim the design
rests on), SHOULD-FIX or ACCEPTED-RISK; the file and line; the concrete input that goes wrong; a fix; VERIFIED or
ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
