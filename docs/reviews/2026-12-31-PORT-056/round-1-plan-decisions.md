# PORT-056, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `93c714d6-ddf3-4c0f-80bc-ed99e9d6cc61`, 12.7 minutes, one run. Tokens: 672,484 input, 11,156,317
cache read, 74,549 output. Cost: not priced by the tool. BLOCKING 1, SHOULD-FIX 2, ACCEPTED-RISK 0.

The review ran beside the first comparison with Node, so it read the code as well as the plan.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Outline runs read the raw path commands, not the prepared crossing path | Fixed, with a seed | Correct: a waypoint on a straight line split the run or hid it. 3,987 documents had not shown it, since few of them have such a waypoint; 900 more with waypoints equal Node after the fix. | `ArchitectureOutlineRuns`, `RoutingGeometry.ParallelOutlineRuns`; seed `straight-waypoints` |
| 2 The router replay checks neither the order of the grid attempts nor the metrics | Plan corrected; a seed for the corridors | Correct: the port has no counters. Corridors start above 80 obstacles; the implementation round led to 240 diagrams of that size, all equal to Node, and a seed. | plan, `tools/v350-seeds/README.md` |
| 3 `frameKind` is null instead of absent without a `kind` | Fixed in passing | The schema requires `kind`; one call instead of an assignment. | `RouteAdvisories` |

From the answers: `layout.mode: auto` with `pos` on every component still counts as automatic (reader fonts, hub trunks, frame titles). That is
added to the scope of PORT-058 in the plan. The list under question 6 is the start of the seed list.
