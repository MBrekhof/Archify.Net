# PORT-069, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 9.1 minutes. Tokens: 314,143 input, 5,994,785 cache read, 63,033 output. Cost: not priced by the tool.
BLOCKING 0, SHOULD-FIX 3, ACCEPTED-RISK 1. The code was written while the review ran; every finding was checked against it.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Measuring the whole `snippets` object costs too much time or memory | Taken | The code already counts per file and stops measuring once the limit is passed; only the plan text said otherwise. | `Overlay.Snippets` |
| 2 `ReadCapturedSource` must check the analysis folder too; `/source/` must not go through the body reader or answer 422 | Taken | In the code already: three checks, the route comes before the body, answers 200, 404, 409 or 500. | `Output.ReadCapturedSource`, `Serve.ReadSource` |
| 3 No test for a review of a large repository, a changed or linked source file, `prepare` above the limit, and `evidence.stage` | Taken | Review, changed file and `prepare` were in the test already. New: a linked folder, and the stage of a failed run. | `Sources_of_a_large_repository_are_read_on_demand`, `Start_script_goes_before_the_last_closing_body_tag` |
| 4 Nothing in the suite compares the limit with Node | Accepted | Decision 1. The one-time comparison at one below, at and one above 8 MiB gave identical pages and sources, with escapes, U+2028/2029 and surrogate pairs. The test checks that the bytes have the id as their hash. | plan, decision 1 |

From the answers: the locale fallback to `ir.meta.locale` in `inject.mjs` cannot be reached, because `prepare` always writes the locale of the run.

