# PORT-032 (C14): verified repair at v3.3.5

Chain card C14 of the re-pin (`docs/superpowers/plans/2026-12-14-port014-upstream-335.md`, decision 9: verified repair
is last). Branch `repin-335`. Pragmatic mode (Martin, 2026-12-16): realistic input only, small seed sets, one Vibe plan
round and one implementation round, no Fable final review, edge cases at most a line on a card. Sources: the card body
(every earlier card's "Left for C14" list), the surveys in `.superpowers/sdd/2026-12-14-port014/`, the
`ponytail: C14 (PORT-032)` markers in `src/`.

## Goal

The repair layer of v3.3.5 is ported: failing inputs get upstream's `supportedFixes`, `evidence.verifiedRepair`,
`verifiedRepairIndex`, `verifiedRepairAt`, `verifiedNodeId`, `candidates`, `availableNodeIds`, `subject.path` and the
probe-backed message texts. A valid render never changes (upstream runs the layer only after validation failed; the
exceptions are named in decision 3).

Baseline on `ea73df9` (trx in `.superpowers/sdd/2026-12-16-port032/`), Category!=Browser:

- Core 36 red, 34 of them C14's: workflow 11 (`Workflow_fault_diagnostics` t2-labelat-origin, t2-labellabel2084,
  t2-placed-label-label, t2-placed-label-route, t2-placed-route-label, t2-preset-rhythm, t4-retry-feedback,
  wf-node-overlap, wf-preset-conflict, wf-viewbox-capacity; `Workflow_fault_with_evidence`), ERD 5
  (`Erd_fault_diagnostics` attribute-capacity, domain-band-covers, domain-off-canvas, header-capacity, legend-overflow),
  sequence 5 (duplicate-participant, label-overlap, legend-room, note-canvas-limit, segment-border-run), class 2
  (inheritance-kind, title-text-capacity), lifecycle 2 (state-text-too-long, unknown-endpoint), dataflow 2
  (df-duplicate-node, df-unknown-endpoint), tree 1 (canvas-constraint), architecture 1
  (`Invalid_diagram_diagnostics_match_upstream_receipt`), explainer 2 (`prepare/dia-render-error`,
  `patch/md-replacement-shorthand-render-error`), `CliSeamTests` 3 (`Render_failure_carries_the_thrown_error_text…`,
  `Layout_report_equals_validate_layout_json` architecture-validate-failure-json, workflow-measured-failure-json).
  The other 2 are the C3 rows of TZ-001 and WB-001 (not this card).
- Cli 12 red, 11 of them C14's: architecture 9 (`validate/overflow-label-{human,json}`,
  `overflow-label-locale-{human,json}`, `layout/inspect-overflow-label`, `layout/architecture-validate-failure{,-json}`,
  `render/render-overflow-label{,-locale}`), workflow 2 (`layout/workflow-measured-failure{,-json}`). The 12th,
  `Unclassified_render_failure_names_the_input`, is stale since C5 (PORT-033).
- Mcp 2 (the skill rows, C15).

Goal: those 45 rows green, no green row red; after re-capture (Task H) the C4-C8 diagnostic goldens carry the CLI
path's repair content and stay green.

## Decisions (Claude, decide-and-list-for-veto)

1. **The whole repair layer, every type,** not only the branches the red rows reach. A partial port would leave
   receipts that differ from upstream on any failing input that reaches an unported repair. Timeline and waterfall
   have no red row; their repairs come with a few seeds (decision 7).
2. **Workflow drops its v3.2.0 probing** (C6 decision 2 kept it until now): `AcceptsFix` with the 128-entry cache and
   the crossing and placement wrappers in `WorkflowCompiler.cs` are rewritten to v3.3.5's `acceptsFix`
   (`MAX_FIX_PROBES` 8 per top-level compile, `fixResults` shared across retries), with `verifyRenderedSvg`,
   `preservesRepairGeometry`, `routedRepairGeometry`, `measureBaselineRepairGeometry` and `baselineRouting`.
3. **Valid renders that the layer touches,** ported with it because upstream runs them on success too: the workflow
   crossing and placement probes (upstream runs them without a `discoverFixes` guard), the dataflow `eligible` and
   spread-rows gates (`dataflow-compiler.mjs:21-41`, `:84-109`), the lifecycle compact-spine recompile (already
   ported in C3). Every existing SVG golden is the check that these stay byte-identical.
4. **One shared module, `Shared/ReferenceRepair.cs`,** ports all of `reference-repair.mjs` (543 lines) plus
   `repair-text.mjs` `jointEditList` and `cloneDiagramWithBrandMarks` (`brand-marks.mjs:698`). Its
   `RepairOutputIsClean` / `CleanRepairCheck` / `ExactSceneCheck` run on the v3.3.5 `ArtifactChecker` (C11) and replace
   the local copies in `LifecycleRenderer.cs:559` and `DataflowRenderer.cs:16`. `referenceProbe` takes the compile as a
   callback returning a small per-type `IRepairCompiled` (`RenderSvg()`, `HasVisibleLegend`,
   `ReferenceLabelGeometry()`, `EndpointRoute(index)`), mirroring the compiled objects upstream's renderers hand back.
5. **Diagnostics stay mutable the way upstream's are.** Repair code edits the normalised diagnostics in
   `enrichDiagnostics` before they are recorded and attached: `supportedFixes.unshift`, `subject.path = …`,
   `evidence.x = …`. `Diagnostic.SupportedFixes` becomes a `List<string>` (normalisation still makes a fresh list);
   `Subject` and `Evidence` are `JsonObject`s already. Identity is `ReferenceEquals` (`diagnostics.indexOf(primary)`),
   never record equality. Task 0 makes the type change and fixes every construction site.
6. **Diagnostics plumbing:** `recordDiagnostic`'s `capture` flag has no counterpart (the port always records, as
   upstream's JSON mode does; C2's note stands). `rendererFailure`'s `rebaseRepairIndex` (`diagnostics.mjs:154-169`)
   is ported in the facade's failure path. Probe compiles run under `withScopedLocale` where upstream does
   (`I18n`'s existing scope).
7. **Seeds, small:** `tools/v335-seeds/C14-<type>.json`, one file per task (no merge conflicts), at most about five
   failing inputs per type, each reaching a `verifiedRepair` kind or a repair branch that no existing golden reaches
   (picked by V8 coverage of the repair functions or taken from upstream's tests). The golden is the real renderer's
   JSON failure receipt (`ARCHIFY_DIAGNOSTIC_FORMAT=json`, the fault-receipt path), written by a new
   `tools/v335-seeds/capture-c14.mjs` to `tests/fixtures/diagrams/c14-<name>.<type>.json` and
   `tests/goldens/c14-receipts/<name>.<type>.json`. One theory, `C14_failure_receipts_match_upstream`, enumerates the
   goldens directory (no manifest to merge).
8. **`localeCompare`** in `architecture-repairs.mjs:609` and `workflow-placement-repair.mjs` uses the port's
   `Js.LocaleCompare` (the existing collation deviation); no new deviation row.
9. **Generators stay lazy** (`function*` candidate streams consumed with a budget): C# `IEnumerable` with
   `yield return`, never materialised (the architecture survey's rule).
10. **The C4-C8 diagnostic goldens are re-captured through the CLI path** (template, verifier, `discoverFixes`
    default): the `discoverFixes: false` path, the `supportedFixes` strip and the `c14: true` marks leave
    `tools/capture-fixtures.mjs`; every v335 diagnostic golden becomes the CLI receipt.

## Tasks

Task 0 runs first on `repin-335` (main tree). Then wave 1: six parallel tasks in hand-made worktrees from the Task 0
commit (`git worktree add -b <b> .claude/worktrees/<b> repin-335`), disjoint files. Each task: maps its upstream
functions to C# first (a function map in `.superpowers/sdd/2026-12-16-port032/`), removes its `ponytail: C14` markers,
writes its `C14-<type>.json` seeds and runs `node tools/v335-seeds/capture-c14.mjs --only <type>`, runs its tests in
the foreground, and reports the rows it turned green and any row whose first difference lies in another task's area.

### Task 0: shared layer (`Shared/ReferenceRepair.cs`, `Shared/Diagnostics.cs`, the facade, the seed tooling)

Decisions 4-7: the rest of `reference-repair.mjs` beside what C3 put in `Shared/ReferenceCandidates.cs`
(`oneEditAway`, `referenceSceneSize`, `referenceCandidates`, `parentCandidates`: reused, not duplicated):
`canProbeSceneRepairs`, `endpointReferenceSearch`, `repairOutputIsClean`,
`referenceProbe`, `applyRepairChanges`, `addVerifiedSceneRepair`, `addFixedLegendRepair`, `addEndpointSideRepair`,
`groupedReferenceDiagnostics`, `addReferenceBundles`, `addCardBackedSublabelRepair`, `addCardBackedLabelRepair`,
`addEndpointReferenceRepairs`), `jointEditList`, `cloneDiagramWithBrandMarks`, `rebaseRepairIndex`, the
`SupportedFixes` type change, `capture-c14.mjs` and the theory. A fixture `tests/fixtures/js/reference-repair.json`
(captured by `node tools/capture-fixtures.mjs --shared-only`) pins the pure functions: `oneEditAway`,
`applyRepairChanges`, `compareAuthoredPointers` (through `addVerifiedSceneRepair`'s ordering), `jointEditList`,
`repairInstruction`. Rows: none by itself; the build stays green and no row turns red.

### Task A: architecture (`Architecture/*.cs`)

`architecture-repairs.mjs` (689), `architecture-validation.mjs:246-420` and `:777-860` (`offerOverlapRepairs`, the
`discoverFixes` probing with the `compileArchitecture(…, {discoverFixes: false})` re-compile, every `supportedFixes`
and `Suggested fix:` text, the measured label hint `measureLabelObstacleFix` behind `probeLabel`, `:839-849`), the
compiler's repair-only functions (`componentCapacitySize`, `labelRepairDiagnostics`, `verifyLabelAnchorRelease`,
`frameRepairSceneFits`, `referenceLabelGeometry`, `endpointRoute`, `finishedLabels`, `repairDiagnostics`,
`enclosures`, `predictedEnclosures`), `architecture-output.mjs:216`. `ArchitectureRenderer.ValidateWithRepairs`
becomes upstream's `validateWithRepairs`. Rows: `Invalid_diagram…`, `CliSeamTests` architecture-validate-failure-json
and the render-failure row, Cli architecture 9, explainer `patch/md-replacement-shorthand-render-error`.

### Task B: workflow (`Workflow/*.cs`)

Decision 2, and: `addVerifiedWorkflowPresentationRepair`, `verifiedEndpointFixes`, the placement repair
(`rankedWorkflowPlacement`, `separateWorkflowCellPeers`, `cloneWorkflowForRepair` keeping brand marks,
`addVerifiedPlacementRepair`), duplicate-id renames, viewBox size and removal repairs, card-backed label repairs,
`addReferenceBundles`; `WorkflowCompileOptions` gains `VerifyRenderedSvg`, `FixResults`, `BaselineRouting`;
`WorkflowRenderer` passes upstream's verifier (`render-workflow.mjs:27`). Rows: workflow 11, `CliSeamTests`
workflow-measured-failure-json, Cli workflow 2.

### Task C: dataflow (`Dataflow/*.cs`)

All of `dataflow-repairs.mjs` (`addPresentationRepair`, `addVerifiedStageRowRepair`, `addReferenceRepairs`,
`findVerifiedPlacement`, `verifyCanvasWidth`, `nodeEditPreservesLabels`), compiler `:21-41` and `:54-79`
(`verifyNodeRowEdit`, `measurePresentationEdit`, `measureNodeEditGeometry`), proposals `:95-169` and `:261-266`,
validation `:233-252` (the node-overlap "can move to row N" text and fix), `onViewportHeightIssue`
(`render-dataflow.mjs:30`). Rows: dataflow 2.

### Task D: ERD and class (`Erd/*.cs`, `Class/ClassRenderer.cs`)

ERD: every probe and repair in `erd-validation.mjs` behind `canProbe` / `discoverFixes` (`widthRepair` probes,
`bandGridRepair`, `entityResizeResult`, `sceneProbe`, `repairSceneFits`, `pinnedLabelsStayClear`,
`onFixedLegendFailure`), `captionGapX`, `sceneGeometryConflicts`, the `geometryConflicts` / `resizedEntityId`
options, `relationshipGeometryConflicts`' payload. Class: `moveClearsRelationships`, `verifyClassChanges`,
`openClassCellFix`, `verifiedClassEndpoints`, `addRelationshipRepairs`, `canVerifyClassRepair`, the
`addFixedLegendRepair` call in `renderLegend`, `typeId` on the marker boxes, and the layout report's
`routedOverlapProbes` / `boxSeparationPairs` counts (`render-class.mjs:917-920`, `:938`, `:1309-1311`). Rows: ERD 5,
class 2.

### Task E: sequence and lifecycle (`Sequence/*.cs`, `Lifecycle/LifecycleRenderer.cs`)

Sequence: the `discoverFixes` branches of `render-sequence.mjs` (`referenceProbe`, `addReferenceRepairs`,
`proposeSchedule`, `groupScheduleRows`, `mapScheduleBoundaries`, `addVerifiedSchedule`, `addPresentationRepair`,
card-backed and main-path repairs), and the `repairOutputIsClean` probe of `segment-label-overlap`
(`:1646-1664`). Lifecycle: `addEndpointReferenceRepairs` candidates, source-confirmed main path, card-backed labels,
`validateStructure`'s repair bundles. Rows: sequence 5, lifecycle 2.

### Task F: tree, timeline, waterfall, explainer, finalize (`Tree/`, `Timeline/`, `Waterfall/`, `Explainer/`, Cli `Finalize`)

Tree: `missing-parent` / `cycle` candidates, `parentPaths`, verified bundles, the `/meta/viewBox` repair. Timeline:
the verified `/layout/width` and legend `widthRepair` probes, unknown-lane bundles. Waterfall: the `entries`
parameter of `chooseWaterfallPlacement`, the header-overflow `/layout/width` probe, legend `widthRepair`. Explainer:
`prepare.mjs:92-94` and `addVerifiedStepEdgeDeduplication` (`:114-…`, its re-prepare at `discoverFixes: false`),
`diagrams.mjs` `repairInstruction`, `source-confirmed-duplicate-id-rename`,
`referencedTargetIds`, the `reference-repair.mjs:516` fix text. Cli: `Finalize.Compact`'s repair-owner remapping
(`finalize.mjs:691-760`). Rows: tree 1, explainer `prepare/dia-render-error`.

### Task H: after the merge (main tree)

Decision 10 in `tools/capture-fixtures.mjs`, then the full capture (`node tools/capture-fixtures.mjs`, about 15
minutes) and `node tools/capture-cli-fixtures.mjs` only if a Cli fixture's input changed (none expected). Full Core,
Cli and Mcp suites against the baseline. `docs/deviations.md` rows for any new deviation; PORT-033 lines for skips.

## Assumptions

- A1: upstream's repair layer is deterministic (probe budgets are counts, never wall clock). The architecture and
  workflow surveys found no timer; the goldens test it.
- A2: no existing SVG golden reaches a repair site that changes output (decision 3's list is complete). The full
  suite after Task H tests it.
- A3: the existing fault-receipt goldens were captured with repair content (the receipts are the real renderer's), so
  the 45 rows need no re-capture. Checked: `verifiedRepair` occurs in 24 files under `tests/fixtures/diagrams` and 7
  Cli fixtures.

## Changes after the plan review (override the sections above)

Review: `docs/reviews/2026-12-16-PORT-032/round-1-plan-*` (Vibe 0/1/2, all taken).

1. **Task H also extends `V335_architecture_diagnostics_match_upstream`** (`ParityTests.cs:443`) to assert
   `supportedFixes`, once the re-captured goldens carry them.
2. **`cloneDiagramWithBrandMarks` is complete in Task 0.** Wave-1 tasks read `Shared/BrandMarks.cs` and the other
   shared files; a task that needs a shared change reports it instead of making it.
3. **`capture-c14.mjs` runs each seed twice** and refuses a seed whose two receipts differ (A1).
4. **Decision 7, naming:** the C14 seeds follow the fault-receipt convention,
   `tests/fixtures/diagrams/c14-<name>.<type>.json` with `c14-<name>.<type>.expected.json` beside it, checked by
   `AssertReceipt` in one theory that enumerates `c14-*.expected.json`.

## Outcome (2026-12-17)

- Task 0 `acbaa09` (shared layer: `Shared/ReferenceRepair.cs`, mutable `SupportedFixes` with `FixesOmitted`,
  `RebaseRepairIndex`, `RenderContext.ForCandidate`, `CloneDiagramWithBrandMarks`, `reference-repair.json`,
  `capture-c14.mjs`, `C14ReceiptTests`).
- Wave 1 in hand-made worktrees, merged: A architecture `7740730`, B workflow `16b67f4`, C dataflow `e4f91c4`, D ERD
  and class `a65ecd9` (with `ffcd433`, `Js.Sort` = V8's small-array path below 64 entries; recorded on PORT-035),
  E sequence and lifecycle `3633965`, F tree, timeline, waterfall, explainer, finalize `f66692b`.
- Task H `a34cf1c`: decision 10. The v335 diagnostic goldens are the real CLI's JSON receipts; the theory asserts
  `supportedFixes` through `AssertReceipt` (plan review F1).
- Seeds: 50 `c14-*` receipts across the ten renderers, plus 5 explainer seed rows and 3 finalize compaction tests.
- All 45 target rows are green, and so are the 38 v335 diagnostic rows that re-capture turned from stale to
  repair-bearing. No SVG golden changed (A2 holds).
- Non-browser suites: Core 2 of 7,271, Cli 1 of 1,066, Mcp 2 of 14 fail. These are the accepted rows: TZ-001, WB-001,
  the stale `Unclassified_render_failure_names_the_input` and the two skill-package rows (C15, PORT-033).
- No skipped upstream function, no new deviation. Unseeded because no realistic input reaches them: the sequence
  segment-label probe accepting a start, the single-edit `set /messages/N/y`, the explainer duplicate-id rename filter.
- Review: implementation round, Vibe 0/0/0 (`docs/reviews/2026-12-16-PORT-032/round-2-implementation-*`).
