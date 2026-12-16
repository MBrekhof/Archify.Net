REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5 (read v3.2.0 with `git show v3.2.0:<path>`). Read-only git is fine. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-030 (chain card C12) on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port030-explainer-335.md`. It re-pins the explainer (charts wrapper, parser,
validator, writing rules, shorthand compiler, page build, checker, prepare / sources / patch, CLI and browser gate)
from upstream archify v3.2.0 to v3.3.5. Its reach comes from the survey
`.superpowers/sdd/2026-12-14-port014/survey-explainer.md` and the red list `.superpowers/sdd/2026-12-14-port014/red-explainer.md`
(read both; the red list's C3 / C4 rows are green by now, the plan's baseline is current).

Check the plan against the live tree:
- upstream (`C:\projects\archify\archify`): `explainer/*.mjs` (`git diff v3.2.0 v3.3.5 -- archify/explainer ':!*vendor*'`),
  `renderers/shared/node-collections.mjs`, `bin/` where the explainer CLI is concerned;
- the port: `src/Archify.Net.Core/Explainer/*.cs`, `src/Archify.Net.Core/Pele/`, `src/Archify.Net.Core/Shared/HtmlFragments.cs`,
  `src/Archify.Net.Cli/ExplainerInput.cs`, `src/Archify.Net.Cli/Browser/ExplainerBrowser.cs`, `src/Archify.Net.Cli/Commands/`;
- the tests and seeds: `tests/Archify.Net.Core.Tests/ExplainerParityTests.cs`, `ChartParityTests.cs`,
  `tests/Archify.Net.Cli.Tests/ExplainerCommandTests.cs`, `tools/explainer-seeds/`, `tests/goldens/explainer/`.

Earlier rounds of this card: none. Earlier chain cards' reviews are in `docs/reviews/2026-12-1*-PORT-0*/`; do not
re-raise what they settled.

Accepted for now, do not report (unless this plan makes one worse; then say how):
- verified repair (fix texts of failing native diagrams, `verifiedRepair*` evidence): C14, PORT-032;
- the Pele / Mermaid deviation rows of `docs/deviations.md` (Pele is 1.3.0 at both tags);
- the default locale `en` and the gzip-bytes deviation (existing rows);
- `Js.Sort` NaN comparator order: PORT-035.

# Be pragmatic

Report only what would make the port print a different page, check report, diagnostic or receipt than Node for a
realistic draft, page or run (authored drafts, pages the renderer produces, ordinary tampering the seeds model, ordinary
CLI use). Not wanted: hostile or malformed HTML beyond the seeds, NaN, odd unicode, unreachable branches, style, naming,
praise, features deferred to later cards. An empty findings list is the right answer when the plan is sound; do not pad.

Questions:
1. Is a v3.3.5 explainer change that fires on a realistic draft or page missing from the plan's tasks, or wrongly put
   under decision 2 (not ported) or decision 3 (C14)? In particular: does leaving out `compactHtmlForDom`'s data-URL
   compaction or `detachedSpans` handling change a check report for a page the renderer produces?
2. Does the wave-1 split hold: tasks A-D touch disjoint files (name any file two tasks must edit)? Do wave-2 tasks E
   and F depend on anything wave 1 does not deliver?
3. Is any of the 268 baseline rows (Core 228, Cli 40) covered by no task? Read the goldens where unsure.
4. Decision 1: does AngleSharp plus a start-tag scanner give upstream's `line`, `col` and `index` for the elements the
   checker reports (the PORT-028 spike's scripts are in `.superpowers/sdd/2026-12-16-port028/`)? Name a realistic page
   construct where they would differ.
5. Decision 5: does upstream's colophon depend on `feedback_links` in a way the shared `TemplateWriter` seam cannot
   express (read `explainer/render.mjs` and `page-bundle.mjs`)?
6. Every ASSUMPTION the plan depends on (A1-A3): name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong claim the plan rests on), SHOULD-FIX or ACCEPTED-RISK;
- the plan section against the upstream or port file:line;
- the concrete input that goes wrong;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
