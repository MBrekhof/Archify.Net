REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at tag
v3.3.5. Read-only git is fine; read v3.2.0 with `git -C C:/projects/archify show v3.2.0:archify/<path>`. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-026 (chain card C8), on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port026-change-marks-335.md`. It ports change marks, emphasis markers, drilldowns,
`href`, explanations, payloads and `meta.legend.mode` into all ten C# renderers (`src/Archify.Net.Core/*`), from
upstream archify v3.3.5 (`C:\projects\archify\archify\renderers\`). The bar is output byte-identical to v3.3.5, and
rejections with the same code, message, subject and evidence at `discoverFixes: false`.

Inputs the plan rests on:
- the function map `.superpowers/sdd/2026-12-16-port026/function-map.md`. It is written from a text index: spot-check
  its line numbers, and its claims that something is ported;
- the chain plan `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (row C8);
- the red lists `.superpowers/sdd/2026-12-14-port014/red-list.md` and `red-cli.md`;
- precedent: `docs/superpowers/plans/2026-12-16-port025-dataflow-335.md`;
- the tests `tests/Archify.Net.Core.Tests/ParityTests.cs` (`V335_render…`) and `tests/fixtures/diagrams/v335-manifest.json`;
- the capture `tools/capture-fixtures.mjs`.

Accepted, do not report: the branch is red by design; SVG export (C11), repair (C14) and `--layout-json` (C9) are left
out.

An empty findings list is the right answer when the plan is sound; do not pad. Not wanted: style, naming, praise.

# Questions

1. Scope:
   - Is any v3.3.5 site that reads `change`, `previousType`, `emphasis`, `drilldowns`, `href`, `parentHref`,
     `explanation`, `payload` or `legend.mode` missing from the function map's section 2, or from the scope table?
     Check especially the renderers the map calls thinnest (architecture, workflow, ERD) and class (almost no C# markers).
   - Is anything the map calls PORTED not actually ported, or ported with v3.2.0 behaviour?
   - Name each with upstream file:line and C# file:line.
2. Gates:
   - Do these fields add any diagnostic or rejection beyond `payload/missing-id` (A2)? Check the renderers for codes
     raised only when items are change-marked: legend-fit with the change entries, badge overflow, label capacity with
     the +12 prefix.
   - Is the timeline and waterfall legend-fit translation-key branch reachable at `discoverFixes: false`?
3. Decision 1: can `change-marks.mjs` be called directly from the capture with the grid described? Does any function
   depend on module state or on renderer context? Is the grid enough to pin `changeReviewFor` (frames, `members` /
   `wraps`, neighbour and subdued contexts)?
4. Decision 3, the split:
   - Do T1, T2 and T3 really touch disjoint files?
   - Name every shared C# file a renderer site needs changed beyond `ChangeMarks.cs` and `Legend.cs`: `LabelCapacity`,
     `AutomaticLabels`, `Geometry`, `SvgAttrs`, the sequence legend catalog, the lifecycle scales.
   - Should any of them move into Task 0?
5. Decision 4: are the seed targets reachable from schema-valid inputs, per type? Name an upstream test or example that
   reaches each, or say none. Which seeds would fail upstream rather than render?
6. Decision 5: which of the 39 Cli rows need cards other than C8 to turn green (C9 layout keys, C11 checker, C14
   repair)? Check `red-cli.md`.
7. The C# traps: what is missing? Check the truthiness sites, the clone sites, the marker-id suffixes in ERD and class,
   the `removedOverridesEmphasis` flag, the sequence segment badge occupants and the header occupants, and the
   `unchanged` whitespace.
8. A1 to A4: for each, name the line that proves or disproves it.

# Answer format

Per finding:
- a severity: BLOCKING (the plan as written produces wrong output, a rejection that differs, or a test that passes
  while the code is wrong), SHOULD-FIX or ACCEPTED-RISK;
- the plan section, and the upstream / C# file:line;
- the concrete input;
- a fix;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
