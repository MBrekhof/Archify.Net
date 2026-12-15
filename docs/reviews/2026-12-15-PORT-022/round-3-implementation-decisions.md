# PORT-022 round 3 (implementation, final): decisions

- **Reviewer:** Claude Fable 5.2, in-session subagent, fresh context, told not to open any `round-2-*` file. It ran in
  parallel with round 2 and saw no part of it. It split the router and composition slices over two forks of itself.
- **Wall time:** about 11 minutes (670 s to its final notification). 60 tool calls.
- **Tokens:** not metered. **Cost:** not metered.
- **Reviewed:** `6f73e96..fc5018b` on `repin-335` against upstream v3.3.5. It ran upstream in Node (V8 coverage over the
  router fixture's inputs, a mutant of `routing-finished.mjs:168`, the CLI against the diagnostic goldens) and did not run
  the port.

**Counts:** BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 2. Round 1 (plan) 0/2/1: F1, F2, F3 and both notes FIXED (its Q1).
Round 2 (Vibe) 0/0/0. No rendered-byte or diagnostic divergence found by either round.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1: in-scope router spans no fixture row executes (`routing-finished.mjs:92-97`, `:214`, `:295-316`; `routing.mjs:553-554`, `:570-571`, `:706-710`, `:1330`) | TAKEN (4 of 5 spans) | A sonnet search agent measured upstream coverage and found inputs for the first four spans: six seeds `router-*` in `tools/v335-seeds/C4.json`. Five render, and their `reach` regex differs from a mutant render with the span disabled. One fails (`router-grid-budget`, `layout/component-overlap`, coverage proof only). The two outside-channel seeds are synthetic (boxes 1e-15 high or wide, schema-valid): the branch fires only on a degenerate box. `routing.mjs:1330` (`pathFor` of an uncached relation) was not reached by about 12,000 generated inputs; the compiler routes only `canRoute` pairs, all planned up front, so it looks reachable only through the router API. Not proven, so it stays uncovered, recorded here. All six rows and the router fixture (62 inputs, was 53; accept answers now simplify 4/48, repair 5/60) are green in the port | ebb4e18; `ArchitectureRouterTests`, `V335_svg…`, `V335_architecture_diagnostics…` |
| F2: four validation codes without a row | TAKEN (3 of 4) | Checked each input through upstream's loader and validator (`withIsolatedDiagnosticRecording`, capture): `architecture/boundary-connection-label-overlap`, `layout/self-loop-ports` and `composition/arrowhead-collision` reach their code; seeds `validation-*` added (schema fields `meta.output` and boundary `kind` added to the reviewer's inputs). All three green in the port, which pins the "no severity, normalised to error" choice. `architecture/invalid-component-size` is not reachable from a document: the schema rejects `size: [0, 60]` (`exclusiveMinimum`) before validation runs, so no row | `V335_architecture_diagnostics_match_upstream` |
| F3: the router capture logs three option keys only | TAKEN (beyond its ACCEPTED-RISK grading) | Cheap, and it makes plan A4 a test: the capture logs `Object.keys(options).sort()`, and `ArchitectureRouterTests` asserts exactly `acceptSimplification, automaticPlacement, fixedCanvas, frames` on all 62 rows | `tools/capture-fixtures.mjs`, `ArchitectureRouterTests.cs` |
| F4: the diagnostic goldens are not the CLI's report | ACCEPTED-RISK | Verified by the reviewer against the CLI: codes, order and severities agree in all 27, every difference is repair content (`Suggested fix:`, `subject.path` set by a repair, `verifiedRepair`, `candidates`), which is C14 by plan decision 2. When PORT-032 lands, those rows are re-captured through `validateWithRepairs` | PORT-032 (C14) |

Unanchored check: round 3 found two coverage gaps round 2 did not raise. Both rounds agree there is no byte divergence.

## Fixed after the last review

The fixes are test-only: nine fixture seeds, a logged option-key list, and one assert. No port code changed after either
round. Core at the fix commit: 508 failing, the same set as at fc5018b; the 18 new rows (9 seeds, 9 router rows) are
green.
