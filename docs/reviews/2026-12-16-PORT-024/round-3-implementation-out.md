Final review: an in-session Fable subagent (general-purpose, model fable). It was not anchored: it got no Vibe output
and ran in parallel with round 2. Scope: `git diff b867a00 6d78b38`, the whole card. The prompt is summarised in
round-3-implementation-decisions.md.

# Final review: PORT-024 (C6), `git diff b867a00 6d78b38`, branch `repin-335`

No defect was found: 0 BLOCKING, 0 SHOULD-FIX, 1 ACCEPTED-RISK (a test arm that pins nothing). Nothing was changed in
either repo.

## How it was checked

- **Reading:** each changed function in `src/Archify.Net.Core/Workflow/*.cs` and the Cli warning path, against upstream
  v3.3.5 (`renderers/workflow/*.mjs`, `bin/cli/runtime.mjs`, `artifact-commands.mjs`, `delivery-command.mjs`).
- **Running:** the prebuilt port CLI against upstream `render-workflow.mjs`, with no build.
- **Compared per input:**
  - the ok flag;
  - diagnostics: code, severity, message, subject and evidence, without `supportedFixes`, `verifiedRepair` and
    `verifiedRepairAt` (plan decision 2);
  - the SVG bytes;
  - the receipt's viewBox, requiredViewBox, columns, nodes, edges and labels.

| Input set | Inputs | Differences |
|---|---|---|
| 31 C6 seeds | 31 | 0 |
| Generated round 1 (stack, ranks, inward, captions, gates, mixed) | 380 | 0 real; 2 harness artefacts, see "Not examined" |
| Generated round 2 (forks, sparse, inward, stack) | 300 | 0 |
| Generated round 3 (captions, sizing loop, schema 1, brand rails, authored viewBox, `--quality` override) | 340 | 0 |
| Mutants of 13 C6 seeds (fork retry, inward gap, vertical shortcut, occupied ranks, caption search, stack clearance) | 360 | 0 |

V8 coverage of upstream confirms the generated inputs reach the new branches:
- fork retry accepted: 66 mutant runs;
- inward-gap restore decision: 33;
- mirrored source port: 93;
- port reuse in `readableControlledRoute`: 90;
- vertical shortcut selected: 20;
- compact first column mutation: 6 here, 57 in round 2;
- caption search improvement: 20;
- occupied-rank right bound: 40;
- sizing loop (`workflow-compiler.mjs:1226`): 9.

The gates fired with identical text and evidence: phase-overlap, main-path-missing-edge, node text overflow,
brand-top-rail, vertical-stack-clearance, viewbox-capacity, and the batched unknown references.

Cli: `validate workflow <seed-caption-obscured-release> --json` gives the same receipt on both sides, key for key. That
includes the `diagnostics` entry for `workflow/group-caption-obscured` and the `archify: …` stderr line.

## Findings

### 1. ACCEPTED-RISK: the new `LayoutJson` arm in WorkflowModelTests pins nothing (VERIFIED)

- **Where:** `tests/Archify.Net.Core.Tests/WorkflowModelTests.cs:41-46`; the capture at `tools/capture-fixtures.mjs:2734`
  (`layoutJson`) and `:2763`.
- **What:** `nodeOffsets` is written as `{}` for any Map, whatever it holds. `compactLaneWidth` is set only by
  `resolveWorkflowLegendFootprint`, which the `layout.none` and `layout.feedback` rows never run.
- **Evidence:** in `tests/fixtures/js/workflow-model.json`, 0 of 40 rows have a non-null `layout.none.nodeOffsets` or
  `compactLaneWidth`. No row reaches `singleColumnChain`, `singleColumnOffsets` or the compact first column.
- **Consequence:** a wrong offset or compact width passes this test. The C6 SVG seeds (stack and compact seeds) catch
  it, and the differential runs above exercised both paths without a difference.
- **Fix:** add one single-column stacked row and one compact-first-column row to the workflow-model rows, and serialise
  `nodeOffsets` as its entries (`[...map]`) on both sides.

The specific risks named in the brief all match upstream:
- **Options across retries:** the fork retry runs with `DiscoverFixes = false` plus `reverseSourcePorts`;
  `CompileWithLayoutFeedback` is seeded from `options.LayoutFeedback`; `AcceptInwardGapOrRestore` runs at both exits.
- **No leak from dropping the reset:** removing `LayoutFeedback = null, WidthOverrides = null` leaks nothing, because
  every probe caller builds fresh options or spreads the top-level ones, as upstream does.
- **Mutation order** in `ResolveWorkflowLegendFootprint` is the same.
- **JS semantics:** the boolean-subtraction comparator, `String(points[0])`, `Number(yOffset) || 0`, the ordered
  number Set and the identity-keyed `portOriginals` are all translated correctly.
- **C6 capture loop:** the two-path check rejects probe-decided seeds.
- **Warning arm of `ParityTests.V335_architecture_diagnostics_match_upstream`:** it fails on a wrong, missing or extra
  warning.

## Not examined or not reached

- **Upstream lines no input reached under coverage** (read side by side only): `workflow-compiler.mjs:1090` (the fork
  retry's catch), `:1163` (`feedbackFailure`), and `workflow-validation.mjs:213`, `:238`, `:247`, `:770`.
- **A fork-retry candidate that fails on both sides** is invisible to the comparison.
- **`deliver`'s warning output** was read but not run.
- **Locale warnings** were not run.
- **`labelAt`, `via` and channel pins** got only light generated coverage.
- **Schema stage, outside this diff (ASSUMPTION):** for a schema-invalid input such as `fromSide: "auto"`, upstream
  rejects with `schema/enum`, while the port's `validate --layout-json` printed no receipt in the harness. This may be a
  real difference in another card's area.

## Assumptions the change depends on, and the test that proves each

| # | Assumption | Test |
|---|---|---|
| 1 | The v3.2.0 repair wrappers change only `supportedFixes` and `evidence.verifiedRepair*` | The C6 capture's two-path check and the C6 diagnostic rows. Also about 590 rejected differential inputs |
| 2 | Inputs without change data render identically | The C6 SVG rows |
| 3 | The receipt differs only by `ok` / `diagram_type` | None compares the whole receipt |
| 4 | Cli renderer warnings equal the receipt's warning entries | None in the repo; one manual run |
| 5 | The fork retry and the inward-gap restore carry upstream's options | The `fork-retry` and `inward-gap-restored*` seed rows |
| 6 | `nodeOffsets` and the compact first column are correct in the layout model | None in WorkflowModelTests (finding 1); only the C6 SVG seeds |

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 1
