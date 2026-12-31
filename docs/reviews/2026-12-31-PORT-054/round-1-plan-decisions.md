# PORT-054, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `91a9aa0f-eb39-4a41-ae59-14a2b2395ed5`, 9.0 minutes, one run. Tokens: 474,866 input, 7,738,543
cache read, 68,407 output. Cost: not priced by the tool. BLOCKING 1, SHOULD-FIX 3, ACCEPTED-RISK 0.

The code was written while the review ran, from upstream's diff and not from the plan's table.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Lines outside the table's ranges: the legend's return dash, `routeBottom` in the content height, the route box and the path of a self-message | Already so in the code; the plan's table now names them | All four are ported. | `LegendCatalog`, `RouteBottom`, `MessageRouteBox`, `MessagePath` |
| 2 `activationBars` before `selectNoteFontSize()` | Already so in the code; added to the plan | The bars are built one line before the note size is chosen. | `SequenceRenderer.cs`, constructor of `Scene` |
| 3 An empty `originalNotes` counts as given | Already so in the code | The parameter is nullable and tested with `is not null`; a diagram without segments passes an empty list. | `MapScheduleBoundaries`, `AddVerifiedSchedule` |
| 4 Row 13 names the wrong condition and order for the dropped `viewBox` | TAKEN (plan text) | The code already followed upstream; the row was wrong. | plan, row 13 |

The branches that the reviewer lists under question 8 are checked by the corpus comparison and the branch check of the plan's "Proof" section.
