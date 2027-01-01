# PORT-062, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`). Tokens and time: see `docs/reviews/summary.md`. Cost: not priced by the tool.
BLOCKING 2, SHOULD-FIX 1, ACCEPTED-RISK 0.

| # | Finding | Checked | Decision |
|---|---|---|---|
| 1 | The retry with wider stages also ran for a document with an authored `route` | Reproduced, and found at the same time by comparing upstream's own test documents (`8b81044e`) | Fixed: `flexible` also needs every flow unpinned |
| 2 | The flag for larger text was read after a wide legend had widened the canvas | Reproduced with the reviewer's document; then 10 of 400 random documents with a legend showed it too | Fixed: measured once, after the labels are placed (`DataflowSvg.CreateOutput`) |
| 3 | The recorder writes `parallel: false` and `reverse: false` of a diagonal turn, the test leaves false flags out | Read; no recorded document has such a turn | Fixed in the recorder |

Why the earlier comparison missed 1 and 2: the random documents had no legend, and few had a pinned `route` together with rows and a failure.
The generator now makes both.

Found besides the review: upstream stops with a TypeError on some fans of four (UPSTREAM-023, CARD-3819). The port draws them;
`docs/deviations.md` has the entry.
