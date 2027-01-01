# PORT-066, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), 9.7 minutes. Tokens: 421,197 input, 4,880,753 cache read, 82,358 output. Cost: not priced by the tool.
BLOCKING 0, SHOULD-FIX 1, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The search for the chart header takes exponential time on many directives before a comment | Taken | Reproduced: 35 directives ran past 20 seconds. A directive now ends at its first `}%%`. Upstream has the same pattern; the input is contrived, so no upstream card. | `ExplainerChartLabels.ReHeader`, `ChartParityTests.Many_directives_before_a_comment_keep_the_chart_fast` |

From the answers:

- Answer 6: the fuzz check scripts did not copy `chart-series.mjs`, so they could not run on v3.5.0. All four copy it now.
- Answer 7: the row of UPSTREAM-026 in `docs/deviations.md` now names the horizontal chart too. `\N` in a name is read as Pele reads it; no change.
- Answer 5: a name that holds Pele's own entity markers throws, as it does upstream. Contrived, no change.
