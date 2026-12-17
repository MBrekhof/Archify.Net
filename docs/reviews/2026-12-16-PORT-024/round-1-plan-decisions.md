# PORT-024 round 1 (plan): decisions

- **Reviewer:** Mistral Vibe 3.1.4 (mistral-large-4-0), session `9fa5560b-78a6-9a9c-6ec5-02bade5195a0`.
- **Run:** wall time 9.5 minutes, 44 steps. Input 4,362,026 tokens (4,207,104 of them cached), output 47,135. Cost: not
  priced by the tool.
- **Counts:** B 1 / S 5 / A 1. All taken into the plan.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 `validateReadableNodeText` adds `widthPx` to the `sublabel-readability` evidence | TAKEN | The text does not depend on a probe, so it is within the card's bar; `wf-sublabel-readability` would fail on it otherwise | Scope table (validation row), Task 3 |
| F2 changed render functions the scope table did not name (`groupCaptionBox`, the legend cache, the caption obstacle, the `nodeOffsets` consumers, the `readablePresetVia` path) | TAKEN | They are named now, so the implementation has a checklist | Scope table (new compiler row, routing row) |
| F3 the two-path agreement does not cover the port's own v3.2.0 probes | TAKEN | Seeds avoid the codes the unguarded wrappers decorate and `explicit-pin-conflict`; a kept seed red only through a port probe moves to C14 | Decision 2, A3 |
| F4 the two-path check for warning seeds needs a receipt comparison and a non-capturing scope | TAKEN | Otherwise `compileWorkflow`'s re-recording lands in the comparison | Task 1 |
| F5 no seed for `readableControlledRoute`'s relative-preset port reuse | TAKEN | It is the routing branch most likely to be wrong unseen | Task 1, render targets |
| F6 three JS semantics missing from the traps | TAKEN | Added: boolean subtraction in a comparator, `String(array)`, `Number(x) \|\| 0` | C# traps |
| F7 the sizing loop clones without the absolute-geometry policy | ACCEPTED-RISK, comment | Safe behind the early return at `workflow-compiler.mjs:1199`; a comment pins it | C# traps |
