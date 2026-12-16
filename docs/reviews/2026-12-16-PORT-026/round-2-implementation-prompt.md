REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The implementation of card PORT-026 (chain card C8) on branch `repin-335` of C:\Projects\Archify.Net:
`git diff c5609fb..c2dad55 -- src tests/Archify.Net.Core.Tests docs/deviations.md`. It ports change marks, emphasis
markers, drilldowns, `href`, explanations, payloads and `meta.legend.mode` into all ten C# renderers, from upstream
archify v3.3.5 (`C:\projects\archify\archify\renderers\`, with `shared/change-marks.mjs` as the core).

Read first: the plan `docs/superpowers/plans/2026-12-16-port026-change-marks-335.md`.

Already green:
- all 41 C8 manifest rows;
- 83 C8 seed rows (SVG, gates, load-time, evidence);
- `ChangeMarksTests` (a replay of `tests/fixtures/js/change-marks.json`).

Not red, but known:
- two class upstream bugs are fixed on purpose and kept as known deviations (`ClassMarkerDefinitionTests`,
  `docs/deviations.md`);
- auto layout (C13), `--layout-json` (C9) and repair (C14) are left out.

# Be pragmatic

Report only wrong output (SVG bytes, or a rejection) on input a person would actually write: a realistic diagram that
uses change marks, emphasis, drilldowns, explanations, payloads or legend modes. Edge cases are not wanted:
- schema-invalid input;
- NaN or extreme numbers;
- odd unicode;
- branches no realistic input reaches.

Not wanted either: style, naming, praise. An empty list is the right answer when the code is sound.

Focus:
1. Places where a renderer misses a C8 site that upstream has, or wires it differently, on a realistic diagram.
   Compare each renderer against its upstream file. Highest risk: sequence (segment badges as label occupants), class
   and ERD (gutters, marker suffixes, cloned `modified` parents), timeline (lane gaps, badge clearance).
2. The truthiness sites (`x.change` truthy against `IsChangeMarked`) and the `unchanged` handling.
3. Whether any change touches output for diagrams WITHOUT change marks: a regression risk for every existing user.

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- the C# file:line against the upstream file:line;
- the concrete realistic input;
- the fix;
- VERIFIED or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
