# PORT-062, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 12.0 minutes. Tokens: 442,134 input, 10,836,663 cache read, 89,383 output. Cost: not priced by the tool.
BLOCKING 2, SHOULD-FIX 2, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `LabelRect` lacks `reflow`, `fitCaption`, `detail`, `leader`, and a failed diagram prints `reflow: false` in the evidence | Taken | `reflow` never changes geometry, so it is only written in the evidence; the key order of a dataflow label differs from the other renderers. | `Shared/Geometry.cs` (`LabelRect`, `LabelRectJson`) |
| 2 The model recorder needs more than the port plan as its key | Taken | One handle per compile, the new result fields written before `finishRouting`, no current candidate outside the bypass loop, the plan's keys in upstream's spread order with an absent map apart from an empty one. | `DataflowModelRecorder.cs` |
| 3 The first commit needs the new layout helpers and the plan and capture records | Taken | They are in commit 1: the column stack, `StageGap`, `CompactRowTops` (`DataflowLayout.cs`), the records (`DataflowPlan.cs`, `DataflowCompiler.cs`). New parameters of rows 1 to 3 have defaults until commit 2. | Files, rows 11a and 12 |
| 4 `eligible` alone does not make a diagram flexible | Taken | `flexible` also excludes authored widths and pinned flows; the retry with wider stages is skipped after a `dataflow/node-` diagnostic. | `Compile` |

From the answers: `budget.maxStretch` reads as 0 when it is null, `sizes[(from + to) / 2]` exists only for an even skip, `Math.sign(NaN)` and
`Math.round` go through the port's helpers, and the in-place sorts of `stages` (stage-rows) and `stacks` (incoming-fans) are in the port too.
`finishRouting` catches every layout failure itself, so the `try` around it makes no difference.
