REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5; read the older revision with
`git -C C:/projects/archify show v3.2.0:archify/<path>` and
`git -C C:/projects/archify diff -w v3.2.0 v3.3.5 -- archify/<path>`.

# What is reviewed

A PLAN, before any code: C:\Projects\Archify.Net\docs\superpowers\plans\2026-12-16-port023-erd-class-relationships-335.md.

The repo C:\Projects\Archify.Net is a C# port (.NET 10) of the Node tool archify (upstream checkout C:\projects\archify,
skill root C:\projects\archify\archify). The bar is output byte-identical to upstream. The port is being moved from
upstream v3.2.0 to v3.3.5 in a chain of fifteen cards on branch `repin-335`
(docs/superpowers/plans/2026-12-14-port014-upstream-335.md, the chain table). This card (PORT-023, C5) ports the ERD
renderer (upstream `archify/renderers/erd/*.mjs`: render-erd, erd-layout, erd-routing, erd-svg, erd-validation, grid) and
the class renderer's relationship routing (`archify/renderers/class/render-class.mjs`, `buildClassRouter` to
`planClassRelationships`, about lines 453-845) onto the v3.3.5 router, adding the router options those two set.
Port files: `src/Archify.Net.Core/Erd/ErdRenderer.cs` and `Grid.cs` (still v3.2.0), `src/Archify.Net.Core/Class/ClassRenderer.cs`
(v3.3.5 after card C3 except relationship routing), `src/Archify.Net.Core/Architecture/Routing.cs`,
`RoutingReadability.cs`, `RoutingFinished.cs`, `RoutingGeometry.cs` (the v3.3.5 router, architecture options only; each
left-out C5 option is marked `ponytail: … C5 (PORT-023)`), `Routing320.cs` (the v3.2.0 router class and ERD still use).
Shared layer: `src/Archify.Net.Core/Shared` (`Geometry.cs`, `AutomaticLabels.cs`, `RouteCrossings.cs`, `Legend.cs`,
`Diagnostics`). The previous card's plan, for the conventions this plan follows:
docs/superpowers/plans/2026-12-15-port022-architecture-non-auto-335.md. Tests: tests/Archify.Net.Core.Tests (ErdTests.cs,
ParityTests.cs); fixtures are minted from upstream by tools/capture-fixtures.mjs; upstream's own tests are in
C:\projects\archify\test\*.test.mjs.

# Earlier rounds, and what is accepted

- No earlier round for this card. No assumption register exists; the plan's "Assumptions" section (A1 to A5) stands in.
- Accepted, do not report: the branch is red by design; change marks, `previousType`, `emphasis` (C8, PORT-026), layout
  report keys (C9, PORT-027), the artifact checker (C11), architecture `layout.mode: "auto"` and its router options
  (C13, PORT-031), verified repair, `canRemoveViewBox` and every repair-only `supportedFixes` text (C14, PORT-032) are
  other cards, unless you show that an ERD or class input without change data cannot render byte-identically, or cannot
  be rejected with the right code, message and evidence, without one of them.

Scope: the plan against upstream v3.3.5 and the live port tree. Not wanted: style, naming, praise, features deferred to
later cards, a restatement of the plan. An empty findings list is the right answer when the plan is sound; do not pad.

# Questions

1. Router options (scope table, decision 3). Read every `createRouter(` call in `erd-routing.mjs` and
   `render-class.mjs` and `createRouter`'s option handling in `routing.mjs` and `routing-readability.mjs`. Is the
   plan's list complete, including options derived from another (e.g. `reserveAutomaticPorts` from
   `minimumPortSpacing`, `typeOwned` from `preferredCandidates`)? Is the correction right that no renderer sets
   `interiorSegmentPx` / `microSegmentPx`? Does any option the plan adds reach a branch the port's router left out for C13
   (the `ponytail: … C13` sites in `Routing.cs`, `RoutingReadability.cs`, `RoutingFinished.cs`), so that C5 must port that
   branch too? Name the line.
2. ERD reach. Follow `compileErd` (`render-erd.mjs:11`) on a PASSING input and on a FAILING input with `discoverFixes`
   false. Name every function in the plan's "Left out" table (C14 row) that such an input reaches, with the call chain
   (file:line); in particular `rebuildScene`, `entityResizeResult`, `sceneProbe` (`erd-validation.mjs:885`, called at
   :901), `repairSceneFits`, and the `erd-svg.mjs:141` / `:189` pair. Assumption A1 rests on this.
3. Class reach. Same question for `compileClass` (`render-class.mjs:68`) and the class repair helpers the plan leaves
   out: does a passing input or a failing input at `discoverFixes: false` reach any of them? Does `acceptsClassRoute`
   or `improveClassCorridors` read state that C3 left at a v3.2.0 value in `ClassRenderer.cs` (name the C# line)?
4. Decision 1 (re-port ERD from the v3.3.5 modules into a partial class, the plan as a record with delegate members).
   Does upstream rely on object identity of a plan, of `pathFor` results or of `resolvedLabelPoints` across the four
   `planRelationships` calls (e.g. a cache keyed by a plan, the shared `resolvedLabelPoints` map mutated at
   `erd-routing.mjs:830`) in a way a C# `with` copy would break? Name the line.
5. Decision 2 (`validateEr` at `discoverFixes: false`). For each ERD code `validateEr` can emit, is its message and
   evidence at `discoverFixes: false` fully determined without the left-out repair code? Is any message text computed
   from a probe even when `canProbe` is false?
6. Decision 5 (router fixture with callback answer tables). Are `sideFor`, `portOrderFor` and `preferredCandidates`
   pure at call time on the corpus inputs, or do they read state the router or the ERD plan changes between calls (e.g.
   `trunkAssignments` / `laneOffsets` assigned after the router is created, `outerRoutes`), so that a table keyed by the
   arguments would return a stale answer? Do the class `simplifyFinishedRoutes` callbacks (`acceptsClassRoute` assigns
   `labelPlacement`) change anything the router reads later? Name the line.
7. Task 1 fixtures: for each target branch listed, name an upstream test input (file:line in C:\projects\archify\test)
   that reaches it, or say none exists. Name v3.3.5 branches on the ERD / class success path that neither the corpus
   (tests/fixtures/diagrams/*.erd.json, *.class.json, upstream/examples) nor the targets reach.
8. The C# traps list: name a JavaScript behaviour the ERD or class routing code relies on that the list misses and that
   the port's helpers (src/Archify.Net.Core/Js, Shared) do not cover (give the upstream line and the input on which a
   naive C# translation differs).
9. Every ASSUMPTION the plan depends on (A1 to A5 and any you find): VERIFIED with evidence, WRONG with evidence, or
   UNVERIFIABLE by reading.

# Answer format

Per finding:
- a severity: BLOCKING (the plan as written cannot reach byte parity or the right rejection for a named input, or rests
  on a wrong claim), SHOULD-FIX or ACCEPTED-RISK;
- the plan section and the upstream file and line;
- the concrete input or code path;
- a fix to the plan;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
