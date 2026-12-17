# PORT-024 round 3 (implementation, final, whole card): decisions

- **Reviewer:** in-session Anthropic subagent (general-purpose, model Fable). It was not anchored: no earlier outputs,
  only the plan and the diff, and it ran in parallel with round 2.
- **Prompt, in short:**
  - review only, but running upstream in node read-only was allowed;
  - the left-out deferrals and decision 2 count as accepted;
  - hunt for JS-semantics faults, state across retries, layout mutation order, and tests that pass while the code is
    wrong.
- **Reviewed:** `git diff b867a00 6d78b38`, by reading and by about 1,400 differential inputs run on the port CLI and
  upstream.
- **Run:** wall time about 24 minutes, 80 tool calls, 111,692 subagent tokens. Cost: not metered.
- **Counts:** B 0 / S 0 / A 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| R3-1 the `LayoutJson` arm of WorkflowModelTests pins no `nodeOffsets` content and no `compactLaneWidth` | ACCEPTED-RISK, card | The C6 SVG seeds and the differential runs cover both paths; a direct row needs a re-capture. Backlog card for the two fixture rows and an entry-wise `nodeOffsets` serialisation | `WorkflowModelTests.cs:41-46`, `capture-fixtures.mjs:2734` |
| Side note: a schema-invalid input (`fromSide: "auto"`) gave no `--layout-json` receipt in the port where upstream rejects with `schema/enum` | NOTED on PORT-027, unverified | Outside this diff; `--layout-json` is C9's area | PORT-027 card |
