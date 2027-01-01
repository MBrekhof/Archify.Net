# PORT-060, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 11.4 minutes. Tokens: 542,951 input, 8,971,133 cache read, 77,335 output. Cost: not priced by the tool.
BLOCKING 1, SHOULD-FIX 3, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The router fixture loses `reservedSides` (a `Map` becomes `{}`) and asks for the sides of relationships the router was not given | Taken | Correct. The capture writes the options through `out`, the replay test reads the map and passes an unlisted relationship on in full. | `tools/capture-fixtures.mjs`, `ClassErdRouterTests` |
| 2 `Geometry.RelationshipSubject` is private | Taken | Done during the work, before the review was read. | `Shared/Geometry.cs` |
| 3 `ValidateErGridPlacement` and `LabelColumnGaps` read the tables without cells | Taken | Done as well: both get the placed copies, the hub is compared on the original. | `ErdLayout`, `ErdValidation`, `Grid` |
| 4 `new Map` keeps the first position and the last value | Taken | The port already used `JsMap.Set` in both places. | `GridPlacement` |

The five documents under question 8 went into the comparison with Node: all equal.

Found while checking the repair offer of question 8 (a): upstream verifies it, then loses it from the JSON receipt (UPSTREAM-022). The port prints
it (docs/deviations.md).
