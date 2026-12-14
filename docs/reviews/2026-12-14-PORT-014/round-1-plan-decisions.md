# PORT-014, round 1 (plan): decisions

- **Reviewer:** Mistral Vibe, `mistral-large-4-0` (the catalog's recommended model; the export names no active model),
  session `ba212bfb-a9be-2208-cd29-e53ed705dae7`.
- **Wall time:** 14 minutes, 72 steps, one run, no failed runs.
- **Tokens:** 10,181,781 input (9,950,208 cached), 61,374 output.
- **Cost:** not priced by the tool.
- **Note:** the plan was edited while the review ran (decisions 7 to 9, Task 3 Step 1b, `export-svg` in C11). The
  reviewer noticed and reviewed the later text.

**Counts:** BLOCKING 2, SHOULD-FIX 8, ACCEPTED-RISK 1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 BLOCKING: the non-auto architecture path calls functions in C13's files | TAKEN | Claude read `architecture-compiler.mjs:258-267` at v3.3.5: the non-auto branch is `repairFixedCanvasLabels(fixedCanvasComposition(...))` and `simplifyFinishedComposition` runs for both; all three are defined in `architecture-placement.mjs` (238, 336, 380); `architecture-boundaries.mjs:2,88` imports and calls `boundaryInsets` from `automatic-placement.mjs:17` | Plan, chain row C4 |
| F2 BLOCKING: class needs C4's router | TAKEN | `git grep "from '../architecture"` at v3.3.5 gives `class/render-class.mjs:57` and the two erd files, nothing else | Plan, chain rows C3 and C5 |
| F3 SHOULD-FIX: wrong v3.3.5 hash | TAKEN | `git rev-parse v3.3.5^{commit}` prints `9045d2830…`; `git cat-file -t a59f876cf` prints `tag`. Claude's error: the hash came from `for-each-ref`'s `objectname`, which is the tag object | Plan, goal line and Task 1 Step 1; the card body still says `a59f876cf` and is corrected with the next card update |
| F4 SHOULD-FIX: `svg-tags.mjs` has no card | TAKEN | `arrowhead.mjs:2` imports seven names from `./svg-tags.mjs` | Plan, chain row C2 |
| F5 SHOULD-FIX: C11 and C12 import each other | TAKEN | Read both import lines (`check-render-output.mjs:4`, `explainer/check.mjs:4`) | Plan, paragraph under the chain table |
| F6 SHOULD-FIX: copy and exclusion list gaps | TAKEN | `archify/examples/checkout-ledger.pr-pack.json` exists at v3.3.5; root `examples/` has 29 `.html` files | Plan, Global constraints and Task 1 Step 2 |
| F7 SHOULD-FIX: explainer-seeds pin v3.2.0 paths | TAKEN | `tools/explainer-seeds/run.mjs:149,169` contain `v3.2.0:` literally | Plan, Task 4 Step 1b |
| F8 SHOULD-FIX: five behaviours invisible to the fixtures | TAKEN | (a) read `render-dataflow.mjs:44-47`. (b) to (e) not re-checked one by one: adding a capture input costs little and each asserts its own branch in Node | Plan, Task 4 Step 3 |
| F9 SHOULD-FIX: `finalize`'s `autoRepair` on no card | TAKEN | The plan did exclude it from C11 and C14 did not list it. It is CLI code, so it goes to C11, with a capture case | Plan, chain row C11 and Task 4 Step 3 |
| F10 SHOULD-FIX: small deltas missing | TAKEN-DIFFERENTLY | `THIRD_PARTY_NOTICES.md`, the 15 → 20 example targets, `ExplainerRuntime` and the unrecorded sha256 are taken as stated. The `viewer/viewer.css` claim is not: `git ls-tree v3.3.5 archify/viewer` is empty at both tags, so the port's `upstream/viewer/` comes from another path; Task 1 follows UPSTREAM.md's source path and lists the changes there | Plan, Task 1 Step 2, Task 2 Step 4, Task 3 Step 2 |
| F11 ACCEPTED-RISK: frozen `master` | TAKEN | One line added: Pages and the packed tools stay at v3.2.0 until the merge | Plan, under the chain table |

## Assumptions

- "Verified repair never changes a successful render": the reviewer verified it for architecture and tree and marked
  the other eight renderers ASSUMPTION. No test proves it. It is checked per renderer when that renderer's card is
  planned; if it fails for one, that renderer's repair code moves from C14 into its own card.
- The surveys' measured rows have no in-repo proof until C1 Task 5's red list. That is the plan's design.
- Card sizes and the ~25,000-line total are estimates.

## Fixed after the last review

Nothing yet: this was a plan round. The plan edits above are unreviewed text; the C1 implementation round reviews the
result.
