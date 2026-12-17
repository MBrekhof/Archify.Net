REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5. Read-only git (`git show`, `git diff`, `git log`) is fine in both
repos. Do not read or touch C:\Projects\Archify.Net\.claude\worktrees (another agent works there).

# What is reviewed

The first three tasks of card PORT-023 (chain card C5) on branch `repin-335` of C:\Projects\Archify.Net: commits
`061abf8` (Tasks 1 and 2) and `f9b0087` (Task 4), i.e. `git diff e4ff95b f9b0087`. Leave out the generated data
(`tests/fixtures/**`, `tests/goldens/**`, `tools/v335-seeds/C5.json`) except to check a claim. Files to read:
- `src/Archify.Net.Core/Architecture/Routing.cs`, `RoutingReadability.cs`: the new createRouter options, `Ports`,
  `followsPreferredCorridor` / `typeOwned`. Upstream: `C:\projects\archify\archify\renderers\architecture\routing.mjs`
  (options :160-180, :224-236, :263-281, :496-511, :711-822, :876-940, :966-980, :1044-1060, :1461) and
  `routing-readability.mjs` (:155-173 and every `typeOwned.has`).
- `src/Archify.Net.Core/Class/ClassRenderer.cs`: `planClassRelationships` and its helpers. Upstream
  `C:\projects\archify\archify\renderers\class\render-class.mjs` :486-845 (router, acceptsClassRoute,
  improveClassCorridors, placeRelationshipLabels, endpointMarkerBoxes), :1484-1494 (label-over-type hint), :1739-1745
  (label rendering), :1763-1795 (legend obstacles, fixedMinimumTextPx).
- `tools/capture-fixtures.mjs` (the `c5router` capture after the architecture-router block, and the C5 seed loop
  before the diagnostics manifest) and `tests/Archify.Net.Core.Tests/ClassErdRouterTests.cs`, which replays it.

The bar is output byte-identical to upstream v3.3.5. The plan, which overrides everything else here:
docs/superpowers/plans/2026-12-16-port023-erd-class-relationships-335.md (Tasks 1, 2, 4, decisions 3 and 5, the C#
traps). Task 3 (the ERD re-port) is not in this diff and is not reviewed here.

Test state at f9b0087: ClassErdRouterTests 81/81 and ArchitectureRouterTests 62/62 green. Core 521 red = the previous
card's 508 plus 13 new ERD seed rows that wait for Task 3. No class row turned red, and the class C5 seeds are green.

# Earlier rounds, and what is accepted

- Round 1 (plan): docs/reviews/2026-12-16-PORT-023/round-1-plan-out.md and round-1-plan-decisions.md. Read both.
- No assumption register exists. The plan's "Assumptions" section (A1 to A5) stands in. Do not re-raise one already
  verified there unless this diff affects it; then say how.
- Accepted, do not report (unless this diff makes one worse; then say how):
  - the branch is red by design;
  - change marks, `previousType`, `emphasis` (C8, PORT-026);
  - layout report keys (C9, PORT-027);
  - the C13 router options and passes (`repairAutomaticPorts`, `readablePorts`, `compactFanOutChannels`,
    `moveLoopsFromSpine`, `frameClearance`, PORT-031);
  - every C14 probe and repair (`moveClearsRelationships`, `classRelationshipSceneFits`, `canRemoveViewBox`,
    `pinnedClassLabelsPreserved`, the markers' `typeId`, PORT-032).
- A deliberate choice: `followsPreferredCorridor` compares the point lists element by element, treating any two
  non-finite numbers as equal and -0 as 0. That is the plan's `Js.Stringify` equality written without building JSON.
  Report it only if an input makes the two differ.

Scope: this diff against upstream v3.3.5 and the plan. Not wanted: style, naming, praise, features deferred to later
cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of round 1 (F1 to F6): FIXED / NOT FIXED / OBSOLETE in this diff, with evidence (file:line or the
   test that proves it). Is that test real, and does it exercise that path? (F1 and the ERD half of F5 belong to Task
   3: say OBSOLETE-FOR-THIS-DIFF.)
2. Router options: for each option and each upstream site listed above, does the C# match upstream on every input?
   Check especially:
   - JS `||` and `!x` on numbers (`minimumPortSpacing` 0 or NaN, `sideFor` returning '' or undefined);
   - `maxPortSpacing === null` against `MaxPortSpacing ?? 14`;
   - the order of the gates in the preferred-candidate block and in the crossing-free grid block;
   - `gridSearchCount` accounting across the two grid loops;
   - `typeOwned` computed once at the entry of improveReadability.
   Name any C13 `ponytail:` site that one of these options now reaches.
3. Class: does `planClassRelationships` match upstream line by line? Check:
   - the label index comparison against the mutable `labelPlacement`;
   - `conn[key] === undefined` written as `!ContainsKey`;
   - `!conn.via` on the relationships the C# clones (an empty `via` is removed at load, `render-class.mjs:292-297`);
   - the `length` reduce order;
   - `Math.sign`;
   - `candidates.sort` stability;
   - `normalizeRoutePoints` returning fewer than 2 points;
   - the endpoint index rule in the type-crossing test;
   - legend measurement with `unfit: 'hide'` and its diagnostics side effects.
   Does any C# helper called here (`AutomaticLabels.PlaceAutomaticLabels`, `RouteCrossings.*`,
   `Geometry.CollectLabelRouteClearance`, `Legend.MeasureLegend`, `Geometry.MeasureLabelObstacleFix`) differ from the
   upstream function at the arguments now passed (e.g. markers with `Id = ""` where upstream's have no `id`)?
4. The fixture capture: can the `c5router` hook or the seed loop record something other than what the renderer does
   unhooked? Check:
   - router methods replaced on the returned object;
   - `ports.set` wrapped;
   - the replacer that turns a relationship into `{conn: i}` inside args but keeps `connections` whole;
   - functions logged as the string 'function';
   - non-finite numbers as `{number}`;
   - process.exit / console.error patched around `loadDiagram`.
   Can the replay test pass while the router is wrong? (For example: a table lookup that tolerates a different call
   order, sweep entries skipped, the `answer` hash covering too little.)
5. Every ASSUMPTION this diff depends on (A3 in particular: callbacks pure at call time): name the test that proves it,
   or say none exists.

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
