REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5; read the older revision with
`git -C C:/projects/archify show v3.2.0:archify/<path>` and
`git -C C:/projects/archify diff -w v3.2.0 v3.3.5 -- archify/<path>`.

# What is reviewed

A PLAN, before any code: C:\Projects\Archify.Net\docs\superpowers\plans\2026-12-15-port022-architecture-non-auto-335.md.

The repo C:\Projects\Archify.Net is a C# port (.NET 10) of the Node tool archify (upstream checkout C:\projects\archify,
skill root C:\projects\archify\archify). The bar is output byte-identical to upstream. The port is being moved from
upstream v3.2.0 to v3.3.5 in a chain of fifteen cards on branch `repin-335`
(docs/superpowers/plans/2026-12-14-port014-upstream-335.md, the chain table). This card (PORT-022, C4) ports the
architecture renderer for inputs without `layout.mode: "auto"`: upstream `archify/renderers/architecture/*.mjs`
(compiler, composition, boundaries, validation, output, routing, routing-readability, routing-finished, routing-geometry,
plus the parts of architecture-placement.mjs, automatic-placement.mjs and automatic-placement-candidates.mjs the non-auto
path calls) to `src/Archify.Net.Core/Architecture/`. Today that folder holds the v3.2.0 port (`ArchitectureRenderer.cs`,
`Routing.cs`, `Grid.cs`, `Labels.cs`). The shared layer is done (PORT-020: src/Archify.Net.Core/Shared, including
`AutomaticLabels.cs`, `RouteCrossings.cs`, `Arrowhead.cs`, `RouteProposalClearance.cs`, `Geometry.cs`). Tests:
tests/Archify.Net.Core.Tests/ParityTests.cs and SharedLayerTests.cs; fixtures are minted from upstream by
tools/capture-fixtures.mjs; upstream's own tests are in C:\projects\archify\test\*.test.mjs.

# Earlier rounds, and what is accepted

- No earlier round for this card. No assumption register exists; the plan's "Assumptions" section (A1 to A5) stands in.
- Accepted, do not report: the branch is red by design; change marks, emphasis, drilldowns, explanations (C8, PORT-026),
  class and ERD router options and call sites (C5, PORT-023), layout reports for all types (C9, PORT-027), the artifact
  checker (C11), `layout.mode: "auto"` (C13, PORT-031), verified repair and every `supportedFixes` (C14, PORT-032) are other
  cards, unless you show that an input without `layout.mode: "auto"` cannot render byte-identically, or cannot be
  rejected with the right code, message and evidence, without one of them.

Scope: the plan against upstream v3.3.5 and the live port tree. Not wanted: style, naming, praise, features deferred to
later cards, a restatement of the plan. An empty findings list is the right answer when the plan is sound; do not pad.

# Questions

1. The reach table ("The non-auto path"). With `layout.mode` absent or `"grid"`, follow `compileArchitecture`
   (`architecture-compiler.mjs:33`) and every function it calls, transitively, including the router
   (`routing.mjs`, `routing-readability.mjs`, `routing-finished.mjs`), the composition (`architecture-composition.mjs`),
   validation (`architecture-validation.mjs`) on a passing input, and output. Name every function in
   `architecture-placement.mjs`, `architecture-route-refinement.mjs`, `automatic-placement.mjs`,
   `automatic-placement-candidates.mjs`, `junction-placement.mjs`, `crossed-leaf-placement.mjs`,
   `frame-attachment-placement.mjs`, `frame-lane-placement.mjs`, `label-spacing-placement.mjs`,
   `parallel-path-placement.mjs`, `structured-subtree-candidates.mjs`, `straight-chain-placement.mjs` that such an input
   reaches and the plan assigns to C13 (give the call chain with file:line). In particular: is the plan right that
   `measuredCrossingPairs`, `routeSpanMeasures`, `compositionImbalance`, `junctionBends` and `measureCandidateScene` are
   unreachable without `auto`?
2. Router options (section "Router options left out", assumption A4). Is any option in that table set, directly or
   through a default derived from another option, on the non-auto architecture path? Is any option the plan keeps in
   scope missing from the list (read `createArchitectureRouter` and every `makeRouter(…, routingOptions)` /
   `createRouter(` call reachable without auto)? Does any branch of `routing-readability.mjs` or `routing-finished.mjs`
   that the plan leaves out (`repairAutomaticPorts` at 296, 911, 1027; `tryIncidentRepairs`) run without auto?
3. Decision 1 (two routers until C5): does any port file other than ClassRenderer.cs and ErdRenderer.cs use
   `Architecture/Routing.cs` (`Routing.`, `Router`, `RouterOptions`, or any static helper in it such as
   `HasAuthoredLabelPlacement`), so that the rename touches more than the plan says? Is there a v3.3.5 shared helper that
   both routers need and that lives in `Routing.cs` today?
4. Decision 2 and assumption A3 (gates without probes or `supportedFixes`): name every gate in
   `architecture-validation.mjs` whose code, message or evidence on a FAILING input depends on a probe result or on
   `discoverFixes` (file:line), and every place where a probe or `compileArchitecture(..., {discoverFixes:false})` runs on
   a PASSING input. Is "the no-probe text" well defined for each, i.e. what upstream emits with `discoverFixes: false`?
5. The `AutomaticLabels` options (Task 2): compare the plan's list with the options `finishAutomaticLabels`
   (`architecture-composition.mjs`) and any other non-auto caller pass to `placeAutomaticLabels`, and with what
   `src/Archify.Net.Core/Shared/AutomaticLabels.cs` already has. Name any option or reached helper the plan misses.
6. Decision 5 (router fixture with recorded callback answers): is it sound? The router calls `acceptSimplification`,
   and the `simplifyFinishedRoutes` / `repairFinishedRoutes` accept callbacks, from inside its passes; can a recorded
   answer sequence stand in for them on the corpus inputs, or do the callbacks also mutate state the router reads later
   (e.g. through the `routed` objects or the `sides` maps), so that a replay would diverge? Name the line.
7. Task 1 fixtures: for each target branch listed, name an upstream test input (file:line) that reaches it without
   `auto`, or say none exists. Name v3.3.5 branches on the non-auto success path that neither the 21 corpus inputs
   (tests/fixtures/diagrams, the architecture ones) nor the targets reach.
8. The C# traps list: name a JavaScript behaviour the non-auto modules rely on that the list misses and that the port's
   helpers (src/Archify.Net.Core/Js) do not cover (give the upstream line and the input on which a naive C# translation
   differs).
9. Every ASSUMPTION the plan depends on (A1 to A5 and any you find): VERIFIED with evidence, WRONG with evidence, or
   UNVERIFIABLE by reading.

# Answer format

Per finding:
- a severity: BLOCKING (the plan as written cannot reach byte parity or the right rejection for a named non-auto input,
  or rests on a wrong claim), SHOULD-FIX or ACCEPTED-RISK;
- the plan section and the upstream file and line;
- the concrete input or code path;
- a fix to the plan;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
