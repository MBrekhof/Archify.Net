REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5 (read v3.2.0 with `git show v3.2.0:<path>`). Read-only git is fine. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-032 (chain card C14) on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port032-verified-repair-335.md`. It ports upstream archify v3.3.5's verified-repair
layer (machine-readable fix edits on failure receipts) to the C# port, in all ten native renderers plus the explainer
and finalize. The card body (what earlier chain cards left for C14) is summarised in the plan's task sections; the
`ponytail: C14 (PORT-032)` comments in `src/` mark the sites.

Check the plan against the live tree:
- upstream (`C:\projects\archify\archify`): `renderers/shared/reference-repair.mjs`, `repair-text.mjs`,
  `diagnostics.mjs`, `brand-marks.mjs:698`; `renderers/architecture/architecture-repairs.mjs`,
  `architecture-validation.mjs`, `architecture-compiler.mjs`; `renderers/workflow/workflow-compiler.mjs`,
  `workflow-placement-repair.mjs`, `render-workflow.mjs`; `renderers/dataflow/dataflow-repairs.mjs`,
  `dataflow-compiler.mjs`, `dataflow-proposals.mjs`, `render-dataflow.mjs`; `renderers/erd/erd-validation.mjs`;
  `renderers/class/render-class.mjs`; `renderers/sequence/render-sequence.mjs`; `renderers/lifecycle/render-lifecycle.mjs`;
  `renderers/{tree,timeline,waterfall}/render-*.mjs`; `explainer/prepare.mjs`, `explainer/diagrams.mjs`;
  `bin/` finalize (`finalize.mjs:691-760`). Every `discoverFixes` site: `grep -rn discoverFixes renderers explainer`.
- the port: `src/Archify.Net.Core/Shared/{Diagnostics,ReferenceCandidates,ArtifactChecker}.cs`, the renderer folders
  named in each task, `src/Archify.Net.Core/Archify.cs` (the facade), `src/Archify.Net.Cli/` finalize.
- tests and capture: `tests/Archify.Net.Core.Tests/ParityTests.cs`, `ErdTests.cs`, `CliSeamTests.cs`,
  `tools/capture-fixtures.mjs` (the fault receipts near :1906-2120 and the v335 seed groups near :3790-3990).

Earlier rounds of this card: none. Earlier chain cards' reviews are in `docs/reviews/2026-12-1*-PORT-0*/`; do not
re-raise what they settled.

Accepted for now, do not report (unless this plan makes one worse; then say how):
- `Js.LocaleCompare` versus ICU collation (an existing deviation; decision 8);
- `Js.Sort` NaN comparator order: PORT-035;
- TZ-001 and WB-001 (the two C3 SVG rows);
- the skill package and README re-derivation, the stale `Unclassified_render_failure_names_the_input`: PORT-033;
- export-svg: PORT-036.

# Be pragmatic

Report only what would make the port print a different SVG, diagnostic, receipt or `supportedFixes` text than Node for
a realistic input (an authored diagram with an ordinary mistake: a misspelt id, a label too long, a viewBox too small,
a crossing, an overlap). Not wanted: hostile input, NaN, odd unicode, unreachable branches, style, naming, praise,
features deferred to later cards. An empty findings list is the right answer when the plan is sound; do not pad.

Questions:
1. Is a v3.3.5 repair site that fires on a realistic failing input missing from every task? Grep the `discoverFixes`,
   `verifyRenderedSvg`, `referenceProbe`, `addVerifiedSceneRepair` and `supportedFixes` sites upstream and map each to
   a task.
2. Decision 3: does upstream's repair layer change the output of any SUCCESSFUL render beyond the three cases listed?
   Name the site and an input.
3. Does the wave-1 split hold: tasks A-F touch disjoint files? Name any file two tasks must edit (for example a shared
   helper that both architecture and workflow repairs need and that Task 0 does not list).
4. Decision 5: is changing `Diagnostic.SupportedFixes` to a mutable list and mutating in `enrichDiagnostics` enough for
   upstream's semantics? Upstream normalises (copies) in `throwDiagnosticProblems` before `enrichDiagnostics`, records
   (copies again) and attaches (copies). Does any repair mutate a diagnostic AFTER it was recorded, so the recorded and
   attached copies differ (read `rendererFailure` and `rebaseRepairIndex`)?
5. Is any of the 45 baseline rows covered by no task, or does a row's first difference lie outside the task named?
   Read the goldens where unsure (the theories are in the test files above).
6. Decision 10: is re-capturing the C4-C8 v335 diagnostic goldens through the CLI path sound, or does a golden exist
   whose CLI receipt differs from its current golden in more than repair content?
7. Every ASSUMPTION the plan depends on (A1-A3): name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong claim the plan rests on), SHOULD-FIX or ACCEPTED-RISK;
- the plan section against the upstream or port file:line;
- the concrete input that goes wrong;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
