# PORT-063, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 10.1 minutes. Tokens: 749,404 input, 8,664,278 cache read, 76,355 output. Cost: not priced by the tool.
BLOCKING 2, SHOULD-FIX 3, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `CleanLabelRouteClearanceProblems` has no `onDiagnostic` | Taken | Upstream adds a second fix to the diagnostic and files it with the workflow's own; the other two checks have the parameter. | Commit 2: `Shared/Geometry.cs`, `.Validation.cs` |
| 2 Heights and wrapped rows in the shared widths table leak between attempts | Taken | A measured card is a copy of its node with `width` and `height` filled in, as upstream; its rows are keyed by that copy. Only the automatic width is keyed by the authored node. Brand marks are copied to the measured node. | `WorkflowCards.cs` |
| 3 Commit 1 leaves out `WorkflowScene.cs`, `WorkflowDoc.cs`, some layout fields and the model tests | Taken | All are in commit 1. `foldedPhase` is `false` without packed ranks. | Commit 1 |
| 4 `compileLabelRepair` compares overlaps by key, not by text | Taken | The text holds suggested coordinates that change with the repair. | Commit 2: `.Validation.cs`, `WorkflowCompiler.cs` |
| 5 The ladder leaves out branch rules | Taken | Added to the plan. | Plan, "The ladder of attempts" |

From the answers: no document without `layout.mode` reaches a function that waits for PORT-064, and no red row of this card needs one. The pitch
argument of PERF-003 holds for 12 and 16; the test before the last try uses 12, not the pitch. `candidateLabels` and `reservedApproaches` are keyed
by the identity of the point list, and two places copy the list for that reason.
