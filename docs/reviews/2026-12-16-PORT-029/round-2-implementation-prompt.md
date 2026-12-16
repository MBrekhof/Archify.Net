REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5 (read v3.2.0 with `git show v3.2.0:<path>`). Read-only git is fine. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The implementation of card PORT-029 (chain card C11) on branch `repin-335` of C:\Projects\Archify.Net: the diff
`git diff 143d834 d17b596` (two merged commits: task B `f7b85b4`, Cli; task A `be52ed0`, Core). The plan is
`docs/superpowers/plans/2026-12-16-port029-checker-viewer-finalize-335.md`; its decisions 1-5 (export-svg split off,
codeAnalysisOffer not emitted, crossing budgets as constants, AngleSharp only for fragment decoding, the listed
not-ported checker branches) are settled and not to be re-argued.

Check the diff against upstream (`C:\projects\archify\archify`): `scripts/check-render-output.mjs`,
`renderers/shared/svg-tags.mjs`, `explainer/check.mjs:20-106`, `bin/visual-check-observation.mjs`,
`bin/visual-check-run.mjs`, `bin/finalize.mjs`, `bin/cli/finalize-command.mjs`, `bin/cli/runtime.mjs`.

Tests already show: checker goldens 205/205, all 296 upstream-rendered v3.3.5 pages give an equal checker report,
the named Cli rows green. So look for what those do not cover.

# Be pragmatic

Report only what would make the port print a different checker report, browser receipt or finalize receipt than Node
for a realistic page or run (pages the ten renderers produce, authored drafts, ordinary CLI use, ordinary finalize
with and without autoRepair). Not wanted: hostile or malformed HTML, NaN, odd unicode, unreachable branches, style,
naming, praise. An empty list is a fine answer.

Focus:
1. Finalize's attempt loop and `CandidateRepair.cs` against `finalize.mjs` (autoRepair: when a candidate is applied,
   reverted, which receipt fields change, exit codes).
2. The new observation/receipt fields in `src/Archify.Net.Cli/Browser/*.cs` against `visual-check-observation.mjs`
   and `visual-check-run.mjs` (field order, defaults, rounding).
3. Task A's "decided without asking": in the plain branch (not dataflow, not readable-v2) `collectRelationshipCrossings`
   no longer copies an arrow, so the label pass's relationship key/id/label is seen by crossing records. Is that what
   v3.3.5 does?
4. A checker issue or metric that fires on a realistic page shape that the 296-page differential would not contain.

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- the port file:line against the upstream file:line;
- the fix;
- VERIFIED or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
