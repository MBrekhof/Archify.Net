# PORT-066, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), 8.3 minutes. Tokens: 592,008 input, 4,889,277 cache read, 58,620 output. Cost: not priced by the tool.
BLOCKING 1, SHOULD-FIX 3, ACCEPTED-RISK 1. The code was written while the review ran; every finding was checked against it.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The authored `url` of a repository source is lost when the repository gives no link | Taken | In the code already, but the plan left it out and no seed covered it. Five `prepare` seeds were added. | `ExplainerSources.RepositorySource` |
| 2 Three roundings that do not go through `toFixed` | Taken | In the code already. The plan is corrected. | `ExplainerChartLabels.FitCategoryLabels` |
| 3 Korean names are not set upright | Taken | In the code already, with a new `Js.IsKana`. The plan is corrected; seed `labels-hangul`. | `ExplainerChartLabels` |
| 4 Upstream reads fewer entities, and `<BR>` not at all, in a name that is written again | Taken in part | The difference is real and shows wrong text on the chart, so the port fixes it instead of copying it: UPSTREAM-026, with a test and a row in `docs/deviations.md`. | `ExplainerChartLabels` |
| 5 U+FFFE, U+FFFF and lone surrogates in a name | Parked | Contrived input. The port drops these characters everywhere (UPSTREAM-008). | |
