REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5. Read-only git (`git show`, `git diff`, `git log`) is fine in both
repos; read the older upstream revision with `git -C C:/projects/archify show v3.2.0:archify/<path>`. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-025 (chain card C7), on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port025-dataflow-335.md`. It moves the C# port's dataflow renderer
(`src/Archify.Net.Core/Dataflow/*.cs`, a port of upstream v3.2.0) to upstream archify v3.3.5
(`C:\projects\archify\archify\renderers\dataflow\*.mjs`). The bar is output byte-identical to v3.3.5, and rejections
with the same code, message, subject and evidence at `discoverFixes: false`.

Inputs the plan rests on:
- the survey `.superpowers/sdd/2026-12-14-port014/survey-workflow-dataflow.md`, rows D1 to D9 and sections 3, 5 and 7;
- the function map `.superpowers/sdd/2026-12-16-port025/function-map.md`: 126 functions, plus sections A to F. Spot-check
  its line numbers; they come from a text index;
- the chain plan `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (row C7);
- precedent:
  - the ERD re-port, `docs/superpowers/plans/2026-12-16-port023-erd-class-relationships-335.md`;
  - the workflow patch, `docs/superpowers/plans/2026-12-16-port024-workflow-335.md`;
- the tests: `tests/Archify.Net.Core.Tests/ParityTests.cs` (dataflow rows, `Dataflow_fault_diagnostics…`,
  `Mixed_port_recovery…`), `DataflowHelperTests.cs`;
- the capture: `tools/capture-fixtures.mjs` (the dataflow blocks, the C5 and C6 seed loops);
- the lifecycle renderer's use of `ArtifactChecker`: `src/Archify.Net.Core/Lifecycle/LifecycleRenderer.cs` about :557.

Accepted, do not report:
- the branch is red by design;
- change marks (C8), `--layout-json` (C9), and repair (C14), as the plan's "Left out" table lists them.

An empty findings list is the right answer when the plan is sound; do not pad. Not wanted: style, naming, praise.

# Questions

1. Scope: is any v3.3.5 change on the render or gate path missing from the scope table or Task 2? Check the function
   map's CHANGED and NEW rows of category RENDER and GATE. Name each one with upstream file:line.
2. Decision 1 (re-port):
   - Is the shared-within-one-build state list complete?
   - What does a probe build share with the baseline build by reference: the `pathCache` seed, the label rects, the
     viewBox?
   - Name anything the plan would copy where upstream shares, or share where upstream copies.
3. Decision 2:
   - At `discoverFixes: false`, does v3.3.5 emit no `availableNodeIds` / `candidates` on `dataflow/unknown-endpoint`?
     Check `dataflow-validation.mjs`, `dataflow-compiler.mjs:18-50`, `reference-repair.mjs:35`.
   - Does any other gate's message or evidence depend on `verifyRenderedSvg`, `verifyNodeRowEdit` or
     `measurePresentationEdit`, so that the C# text at null differs from what the CLI prints?
   - What does the CLI print for a C7 failing seed compared with `discoverFixes: false`? Should the capture run both
     paths, as C6's does?
4. Decision 3 (spread fallback with the port's `ArtifactChecker`):
   - Is the fallback reachable on a schema-valid input?
   - Does the port's checker (`src/Archify.Net.Core/Shared/ArtifactChecker.cs`, v3.2.0 semantics until C11) report
     `ok`, `viewportHeightIssues`, `desktopReadabilityIssues` and composition issues as v3.3.5's
     `checkRenderOutputHtml` does?
   - Is `ArchifyNet.RenderDiagramHtml` the same page `renderDiagramHtml` builds for the verifier?
   - Does `measureSpreadLegend` change anything on a successful render?
   - Is the decision sound, or should the fallback wait for C11?
5. Decision 4 (the model fixture): can the capture record the `tryOptions` decision log and the `assignStageRows`
   results through `taggedImport` anchors in the v3.3.5 sources? Name the anchors. Is the log as described
   deterministic, and enough to localise a wrong bypass decision?
6. Task 1: are the seed targets reachable from a schema-valid input? For each, name an upstream test that reaches it
   (`archify/tests/dataflow-*.test.mjs` and others) or say none. In particular: `maxSearchStates`, the spread fallback
   accepted and rejected, each `tryOptions` threshold, `dataflow/node-overlap-summary` above 256 pairs.
7. The C# traps: what is missing? Check `Js.LocaleCompare` (`src/Archify.Net.Core/Js/Js.cs`) against ICU root on the
   keys `movableChannels` sorts. Check the new code for `||` on numbers, NaN, `-0`, string `<`, identity maps, and
   `Object.hasOwn`.
8. The assumptions A1 to A5: for each, name the line that proves or disproves it.
9. Do the 7 card rows need anything outside C7 (C8, C9, C11, C14)? Check `Mixed_port_recovery…`,
   `v335-no-rows.dataflow` and the 5 render rows.

# Answer format

Per finding:
- a severity: BLOCKING (the plan as written produces wrong output, a rejection that differs from upstream, or a test
  that passes while the code is wrong), SHOULD-FIX or ACCEPTED-RISK;
- the plan section, and the upstream / C# file:line;
- the concrete input or case;
- a fix to the plan;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer. Write findings as soon as you have them; be economical with tool
calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
