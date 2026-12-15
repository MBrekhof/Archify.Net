# PORT-020, round 1 (plan): decisions

- **Reviewer:** Mistral Vibe, `mistral-large-4-0` (the catalog's recommended model; the export names no active model),
  session `1e1cf32c-f3f0-7e5a-acc6-da324bda42a1`.
- **Wall time:** 14.9 minutes, one run, no failed runs.
- **Tokens:** 7,992,265 input (7,758,848 cached), 76,473 output.
- **Cost:** not priced by the tool.
- **Reviewed:** the plan `docs/superpowers/plans/2026-12-15-port020-shared-layer-335.md`, the two surveys, and the code of
  Task 1 (repository evidence), which was written before the plan.

**Counts:** BLOCKING 0, SHOULD-FIX 18, ACCEPTED-RISK 4. No earlier rounds. Fifteen of the eighteen are corrections to
plan text (a card assignment, a battery, a trap to list); none found a defect in code.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| Q1 `cloneDiagramWithBrandMarks` is assigned to C7, its callers are verified-repair code | TAKEN | Callers are `dataflow-repairs.mjs:192` and `reference-repair.mjs:136`. Row moved to C14 | plan, "Not in C2" |
| Q1 `layoutReportFromSvg` is not named | TAKEN | Named in the C9 row | plan, "Not in C2" |
| Q1 `recordDiagnostic` `capture` flag assigned nowhere | ACCEPTED-RISK | The port always records; the flag only matters to C14 repair code, which will meet it there | - |
| Q2 `owned-temp-directory` has callers in the ported surface (`svg-export`, `explainer/diagrams`) | TAKEN | Row moved from "none" to C11 / C12 | plan, "Not in C2" |
| Q2 `path-semantics` `js-realpath`: the port has `PathSemantics.cs`, the reason given was wrong | TAKEN | Row reworded and assigned to C11 | plan, "Not in C2" |
| Q3 explicit `undefined` options must map to the default | TAKEN | Added to the traps | plan, traps |
| Q5 `allowsPlacement` is called with candidate rects, not pending labels; a truth table over labels cannot replay it | TAKEN | The fixture records each function option as an ordered call log keyed by its serialized argument; a miss or a different sequence fails the test | plan, fixture table |
| Q5 `route-crossings.json` must state the six joint-tangent cases | TAKEN | Stated, and the capture asserts the count | plan, fixture table |
| Q5 `legend.json` needs rows without `fixedViewBox` | TAKEN | At least two such rows | plan, fixture table |
| Q6 seven groups of JS behaviours missing from the traps list (Map miss arithmetic, object-keyed Map, two duplicate rules in `svg-tags`, trim sets, `arrowhead` regex details, `route-proposal-clearance` defaults, `SVG_TAG_TOKEN` semantics, number formatting) | TAKEN (8 findings) | All verified by the reviewer against upstream lines; added as written | plan, traps |
| Q9 the chain plan still lists `EXPLANATIONS_DATA` / `PAYLOADS_DATA` under C8 | TAKEN | Chain row annotated | chain plan, C8 row |
| Q9 the chain plan says C2 ports all 905 lines of `svg-tags.mjs` | TAKEN | Chain row narrowed | chain plan, C2 row |
| Q8 `base_revision: null` may lose the `baseRevision: null` evidence key | ACCEPTED-RISK | Unreachable through the load gates: the schema types it as a string and validation runs first. Contrived; no card | `RepositoryEvidence.cs` |
| Q8 a non-integer `line` is truncated in the href | ACCEPTED-RISK | Schema requires an integer of at least 1. As at v3.2.0 | `RepositoryEvidence.cs` |
| Q8 a non-string node id becomes the key `undefined` | ACCEPTED-RISK | Schema id pattern is a string. As at v3.2.0 | `RepositoryEvidence.cs` |

Confirmed by the reviewer and relied on from here: assumption A1 (`placeAutomaticLabels` with v3.2.0 options is the
v3.2.0 function, compared branch by branch), A2 (the `route-quality` pre-filter cannot drop a border segment the
unfiltered loop counts), A5 (only architecture passes `arrowheads`), the task order, and Task 1 line by line against
upstream.
