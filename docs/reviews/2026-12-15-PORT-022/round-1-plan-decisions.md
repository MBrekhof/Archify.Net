# PORT-022 round 1 (plan): decisions

- Reviewer: Mistral Vibe 3.1.4, session `d3401bb5-fb30-3703-519b-6abc3a250e9b`.
- Wall time 8.9 minutes, 40 steps. Input 3,335,348 tokens (3,188,224 cached), output 41,689. Cost: not priced by the tool.
- Counts: BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 1. No earlier round.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1: `repairMaskedApproach` is unreachable without auto | TAKEN | Checked: its only caller is `architecture-placement.mjs:349`, inside `repairFixedCanvasLabels`, whose first line returns for `!auto`. Moved to C13, removed from the Task 1 targets | plan, Scope row `routing-finished.mjs`; Task 1 |
| F2: `--shared-only` exits before the router capture would run | TAKEN | Checked: `automatic-labels.json` written at `capture-fixtures.mjs:597`, exit at :635. The router capture goes above the exit | plan, decision 5 |
| F3: `JSON.stringify` keys and the `WeakMap` cache missing from the traps | TAKEN | Both covered by `Js.Stringify` and reference-keyed `JsMap`; added to the list so a task does not bypass them | plan, C# traps |
| Q3 note: the new router must use `Geometry.HasAuthoredLabelPlacement` | TAKEN | Checked: public in `Shared/Geometry.cs`; `Routing.cs` holds a private copy | plan, C# traps |
| Q7 note: `label-clearance.test.mjs` is dataflow / workflow | TAKEN | Dropped from the candidate list; `routing-finished.mjs:168` (authored-sides disjunct of `movable`) added as a target | plan, Task 1 |

Assumptions A1 to A5: the reviewer marks A1, A3, A4, A5 VERIFIED by reading, A2 carried from C3. A1 and A3 are checked at
run time by the C4 rows (Task 1) and A5 by the router fixture's call-sequence check.
