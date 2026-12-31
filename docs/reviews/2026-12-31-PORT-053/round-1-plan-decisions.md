# PORT-053, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `9c360da0-d15b-412c-ac79-708d3a576d19`, 21.0 minutes, one run. Tokens: 840,917 input, 16,723,373
cache read, 142,573 output. Cost: not priced by the tool. BLOCKING 4, SHOULD-FIX 3, ACCEPTED-RISK 0.

The code was written while the review ran. The plan's tables are summaries; findings 1 to 5 name details of upstream's diff that the tables
leave out. All of them were in the code already, so the plan stays as it is and points here.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The tree clamps only the segment, not the approach | Already so in the code | `approach: 0` for the path and for the junction routes. | `TreeRenderer.cs`, `RenderEdge`, `RenderJunctions` |
| 2 No dots on stacked leaf lists | Already so in the code | Both filters. | `RenderJunctions` |
| 3 The stacked elbow and the straight rightward link | Already so in the code | Both point lists as upstream. | `EdgePoints` |
| 4 The conditions of `balancedLeafStacks` | Already so in the code | All of them, with the checker on the full page. | `BalancedLeafStacks`, `ClearBranches` |
| 5 The conditions of the compact timeline and of the wrapped card | Already so in the code | As upstream, the inclusive x-test included. | `ChooseTimelinePlacement`, `PlaceTimeline` |
| 6 `Infinity` lines; `CjkWrapTokens` has a test | Already so in the code | `int.MaxValue`; the helper stays. | `WrapTitle`, `Balanced` |
| 7 Branches without a row; `deviations.md` on word breaks | TAKEN | Nine seeds, picked by disabling each branch and comparing 1,730 documents with Node; they cover the reviewer's cases 1 to 9 (case 10 cannot occur). The deviation row now names tree labels and timeline titles. | `tools/v350-seeds/C4.json`, `docs/deviations.md` |
