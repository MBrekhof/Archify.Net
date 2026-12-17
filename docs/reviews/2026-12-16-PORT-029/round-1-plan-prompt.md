REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5 (read v3.2.0 with `git show v3.2.0:<path>`). Read-only git is fine. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-029 (chain card C11) on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port029-checker-viewer-finalize-335.md`. It re-pins the artifact checker, the viewer
gate's observation receipt and parts of `finalize` from upstream archify v3.2.0 to v3.3.5. Its reach comes from two maps:
`.superpowers/sdd/2026-12-16-port029/checker-map.md` and `cli-map.md` (read both).

Check the plan and the maps against the live tree:
- upstream (`C:\projects\archify\archify`): `scripts/check-render-output.mjs`, `renderers/shared/svg-tags.mjs`,
  `explainer/check.mjs:20-106`, `bin/visual-check-observation.mjs`, `bin/visual-check-run.mjs`, `bin/finalize.mjs`,
  `bin/cli/finalize-command.mjs`, `bin/cli/runtime.mjs`;
- the port: `src/Archify.Net.Core/Shared/ArtifactChecker.cs`, `SvgTags.cs`, `src/Archify.Net.Cli/Browser/*.cs`,
  `src/Archify.Net.Cli/Finalize/Finalize.cs`, `src/Archify.Net.Cli/Commands/Finalize.cs`, `Args.cs`;
- the failing rows the plan names (fixtures under `tests/fixtures/cli/`, checker goldens under `tests/goldens/checker/`).

# Be pragmatic

Report only what would make the port print a different checker report, browser receipt or finalize receipt than Node
for a realistic page or run (pages the ten renderers produce, authored drafts, ordinary CLI use). Not wanted: hostile or
malformed HTML, NaN, odd unicode, unreachable branches, style, naming, praise. An empty list is a fine answer.

Focus:
1. Is a v3.3.5 checker change that fires on a realistic rendered page missing from the plan, or wrongly put under
   decision 5 (not ported)? In particular: does leaving out `walkHtmlTags` (keeping the port's root-`<svg>` scan)
   change any report for pages the renderers produce?
2. Does the split hold: Task A only Core files, Task B only Cli files and capture tooling, no shared file?
3. Is anything in the 30 named rows not covered by a task (read the fixtures' expected output where unsure)?
4. Is decision 4 (AngleSharp fragment parsing for `decodeHtmlText`/`decodeHtmlAttr`) equivalent to upstream's parse5
   use for realistic labels (named references such as `&amp;`, `&lt;`, numeric references)?

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- the plan or map section against the upstream or port file:line;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
