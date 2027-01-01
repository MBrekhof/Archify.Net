# PORT-061, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 10.6 minutes. Tokens: 524,918 input, 6,625,543 cache read, 81,404 output. Cost: not priced by the tool.
BLOCKING 1, SHOULD-FIX 2, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The two vacant cells have no id, and `GridItem.Id` is not nullable | Settled without a change to `GridPlacement` | The vacant cells get the id `""`. The schema's id pattern does not allow an empty id, so no relationship can name them. | `ClassRenderer.Scene.Compile` |
| 2 The page check of the architecture chooser is private | Taken | `ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(...))` is called directly, with the context of the original diagram. | `VerifyShorterGrid` |
| 3 `PinnedClassLabelsPreserved` is asked before the plan is assigned; a rolled back `SeparateBranches` must restore the labels too | Taken | The first plan is assigned before the crossings are resolved. Pinned labels exclude an automatic grid, so the first plan and the selected one never differ where they are read. `SeparateBranches` restores the routes and the labels together. | `Scene` constructor, `ClassPlan.SeparateBranches` |

The five documents under question 8 went into the comparison with Node: all equal. The second one (labels in 10px) is now the seed `label-font`.
