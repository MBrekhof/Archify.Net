REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5. Read-only git (`git show`, `git diff`, `git log`) is fine in both
repos; read the older upstream revision with `git -C C:/projects/archify show v3.2.0:archify/<path>`. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

Task 3 of card PORT-023 (chain card C5) on branch `repin-335` of C:\Projects\Archify.Net. The commits:
- `a162033`: the ERD renderer re-ported from upstream v3.3.5, merged in `2513467`;
- `4592711`: deletes `Architecture/Routing320.cs`.
Review `git diff 8ca053c 4592711`. The ERD port:
- new files `src/Archify.Net.Core/Erd/ErdLayout.cs`, `ErdRouting.cs`, `ErdSvg.cs`, `ErdValidation.cs`;
- `Erd/ErdRenderer.cs` shrunk to the entry and the layout report;
- small changes to `Erd/Grid.cs`, `tests/Archify.Net.Core.Tests/ErdTests.cs`, `docs/deviations.md`, `Archify.cs`.
Upstream: `C:\projects\archify\archify\renderers\erd\render-erd.mjs`, `erd-layout.mjs`, `erd-routing.mjs`,
`erd-svg.mjs`, `erd-validation.mjs`, `grid.mjs`. The ERD routes through the v3.3.5 router
(`src/Archify.Net.Core/Architecture/Routing.cs` and its partials), whose class/ERD options were reviewed in round 2.

The bar is output byte-identical to upstream v3.3.5, and rejections with the same code, message and evidence at
`discoverFixes: false`. The plan, which overrides the rest:
docs/superpowers/plans/2026-12-16-port023-erd-class-relationships-335.md (Task 3; decisions 1, 2, 4 and 6; the C#
traps; assumptions A1 to A5).

Test state at 4592711:
- Core 492 red, against 508 at the previous card. The 4 ERD render rows, the quality-option row, all C5 ERD seed rows
  (7 SVG, 4 diagnostics) and 11 ERD fault rows turned green.
- Still red, each blamed on a later card:
  - all 28 `Erd_layout_report` rows, on the missing `ok` key only (C9);
  - 5 `Erd_fault_diagnostics` rows, on C14 output (`verifiedEntityWidth`, `verifiedGridLayout`, `verifiedRepair`,
    probe wording);
  - 3 ERD v335 render rows owned by C8.
- Cli 145 red (previously 150), Mcp 2 (2).

The porting agent's own list of deviations:
- `relationshipGeometryConflicts` returns only the conflict kind, not upstream's payload; only C14 code reads the
  payload.
- The legend layout's quality profile is the effective profile (decision 4), not `meta.quality_profile`.
- The `erd-unplaced-labelled` deviation became a parity row (decision 6).

# Earlier rounds, and what is accepted

- Rounds 1 (plan) and 2 (implementation of Tasks 1, 2, 4): docs/reviews/2026-12-16-PORT-023/round-1-plan-out.md,
  round-1-plan-decisions.md, round-2-implementation-out.md, round-2-implementation-decisions.md. Read them.
- No assumption register exists. The plan's "Assumptions" section stands in.
- Accepted, do not report (unless this diff makes one worse; then say how):
  - the branch is red by design;
  - change marks, `previousType`, `emphasis` (C8, PORT-026);
  - layout report keys `ok`, `routedOverlapProbes`, `boxSeparationPairs` (C9, PORT-027);
  - the C13 router options (PORT-031);
  - every C14 repair, probe and bundle the plan lists, plus `captionGapX`, `sceneGeometryConflicts` and the
    `geometryConflicts` / `resizedEntityId` validation options (PORT-032).
  Each sits behind a `ponytail:` comment naming its card.

Scope: this diff against upstream v3.3.5 and the plan. Not wanted: style, naming, praise, features deferred to later
cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of rounds 1 and 2 (F1 to F6, R2-1, R2-2): FIXED / NOT FIXED / OBSOLETE, with evidence (file:line
   or the test that proves it). Is that test real, and does it exercise that path? F1 (referenceCandidates and the
   unknown-endpoint candidates at `discoverFixes: false`) and F5 (ordinal string compares at `erd-validation.mjs:559`,
   `erd-routing.mjs:291-293`) land in this diff.
2. The plan as a value (decision 1). Check `planRelationships`, `selectRelationshipPlan`, `selectDepthOrder`,
   `shortenCrossingApproach` and `buildRelationshipPlan`:
   - Does the C# build, copy and choose plans exactly as upstream, including the shared `resolvedLabelPoints` map a
     `{ ...plan }` copy shares?
   - Is each candidate's router fresh, as upstream's?
   - Do the `ports.set` overrides after `createRouter` come before the first `pathFor`?
   - Name any input where a C# `with` copy or a cached value differs.
3. The traps list (plan section "C# traps"): for each item, name the C# line that handles it, or the upstream line the
   port translated naively. Check especially:
   - comparator sorts (`Js.Sort`);
   - `new Set` of numbers;
   - `Math.min/max` of empty spreads;
   - `x || 0`;
   - Map/Set keyed by relationship identity;
   - generators that stop early;
   - `withDiagnosticRecordingSuppressed`;
   - string `<` / `>=`;
   - `Math.round` / `Math.hypot`.
4. Gates (`validateEr`, decision 2): for each ERD diagnostic code, is the code, message, subject and evidence the C#
   emits at `discoverFixes: false` the one upstream emits, including the order problems are pushed and
   `throwDiagnosticProblems`' grouping? Is any message computed from a probe the port skips (the porting agent says the
   probe wording appears only in the 5 C14 fault rows)? Is that claim true?
5. Layout and SVG: in `measuredEntities`, `rowTextWidth`, `resolvedEntityWidth`, `autoGridGeometry`,
   `labelColumnGaps`, `sizeAutoCanvas`, `autoViewBox`, `domainCaptionRect`, `minimumErSourceTextPx`, `layoutScene` and
   erd-svg's rendering, name any branch the corpus and the C5 seeds do not reach where the C# differs from upstream.
6. Left-out code (A1): does a passing input, or a failing input at `discoverFixes: false`, reach any function the port
   replaced by a `ponytail:` stub, so that output differs? Name the call chain.
7. Every ASSUMPTION this diff depends on (A1, A2, A4, A5): name the test that proves it, or say none exists.

# Answer format

Per finding:
- a severity: BLOCKING (an input on which the port's output or rejection differs from upstream, or a test that passes
  while the code is wrong), SHOULD-FIX or ACCEPTED-RISK;
- the file and line, C# and upstream;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
