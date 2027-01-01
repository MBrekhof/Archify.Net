# PORT-064, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 11.6 minutes. Tokens: 1,360,486 input, 12,034,359 cache read, 79,873 output. Cost: not priced by the tool.
BLOCKING 5, SHOULD-FIX 3, ACCEPTED-RISK 0. The code was written while the review ran; every finding was checked against it.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `exceptionLaneAdvisories` is not in the plan | Taken | It was missing from the port. Added after the choice, for showcase documents that are drawn. | `WorkflowScene.ExceptionLaneAdvisories`, `WorkflowRenderer.cs` |
| 2 `diagnostics` comes after `strategy` and `candidates` in the receipt | Taken | The chooser reserves the key before it adds its own. A rescue keeps `rung` before `mode` in the receipt and the other order in `data-layout-choice`. | `WorkflowChoice.Choose` |
| 3 Four copies of the trial budget, not three | Taken | The relaxed retry makes a new counter of at most 6 in each pass and leaves the counter of the caller alone. | `CompileWithRouteOrderFeedback` |
| 4 The plan names the fold of a wide run only once | Taken | Also after a used join probe and after the other order of ready ties. | `TryCardGrid` |
| 5 Measured card copies lose the brand mark | Taken, in another place | Upstream reads the mark only when it draws and measures a card, from the node of the final document. The marks are copied once, by position, after the cards are placed; nothing before that reads them. | `WorkflowScene.PlaceCards` |
| 6 The budget formula needs a guard against zero | Taken | `max(1, …)` on both counts. | `CompilePlan` |
| 7 Conditions of the last two retries | Taken | The exception retry needs an exception lane, makes one attempt and shares the counter of the trial. | `TryCardGrid` |
| 8 Smallest and largest of an empty list | Taken | `Js.MinOf` and `Js.MaxOf` everywhere in the new files. | `LaneGrids.cs`, `SemanticPlacement.cs`, `WorkflowChoice.cs` |
