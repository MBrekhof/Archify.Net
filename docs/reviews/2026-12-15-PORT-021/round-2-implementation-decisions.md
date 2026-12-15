# PORT-021, round 2 (implementation): decisions

- **Reviewer:** Mistral Vibe, `mistral-large-4-0` (the catalog's recommended model; the export names no active model),
  session `4ed1f695-da76-865a-c2ce-50a06e403528`. It delegated the six per-type comparisons to parallel sub-reviewers.
- **Wall time:** 25.7 minutes, one run, no failed runs.
- **Tokens:** 8,726,457 input (8,540,160 cached), 53,536 output.
- **Cost:** not priced by the tool.
- **Reviewed:** the commits `d4463e8..168bb29` on `repin-335` against upstream v3.3.5; the reviewer ran upstream in Node and
  probed V8 against ucrtbase. It ran in parallel with round 3 (Fable) and saw no part of it.

**Counts:** BLOCKING 0, SHOULD-FIX 1, ACCEPTED-RISK 3. Round 1 (plan): 1/6/1; its code and fixture findings F1, F2, F5,
F7 FIXED (rows `far-span`, `han-note`, `showcase-mixed-pairs` present). Round 3 (Fable, parallel): 0/2/0, both taken.

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| 1. Waterfall `TickStep` uses `Math.Pow(10, k)` where upstream uses `10 ** k`; k = 126 differs by 1 ulp | TAKEN | Reproduced: on the reviewer's input upstream prints `2e+126 ms`, the port printed `2.0000000000000002e+126 ms`. Now `JsMath.Pow` / `JsMath.Log10` (V8-identical since PORT-008); the SVG then equals upstream's (the page differs only by the feedback footer, decision 8 of PORT-014). The label-precision `Math.Log10` at `WaterfallRenderer.cs:64` moved to `JsMath.Log10` in the same commit. No other `Math.Pow(10` remains in `src` (Pele already uses `JsMath.Pow`). The test fails without the fix. | `bda6187`, `ParityTests.Waterfall_tick_step_at_exponent_126_matches_upstream` |
| 2. The narrowed tree catch is equivalent; only a ~10⁴-deep parent chain diverges (stack overflow) | ACCEPTED-RISK | Agrees with round 3's reading. A stack overflow kills a .NET process whatever the catch; not reachable through realistic input. | stated choice in the round prompt |
| 3. Class label-overlap hint keeps the v3.2.0 `suggestLabelObstacleFix` call shape | ACCEPTED-RISK | Same as round 3's C5 note: the v3.3.5 arguments need the router's marker boxes. Written on PORT-023 (C5). | PORT-023 |
| 4. `Js.Graphemes` (`StringInfo`) against `Intl.Segmenter` on GB9c / GB9b clusters (`क्ष`) | ACCEPTED-RISK | Within A4's stated limit (the rows prove only their own strings); this diff adds no new grapheme path beyond the rows. Not reproduced in the port (the reviewer could not run dotnet); no card, per the umbrella rule for the known `Js.Graphemes` limit. | plan A4 |

## Fixed after the last review

`62066c3` (round 3, S1), `c9b12ba` (round 3, T1) and `bda6187` (this round, finding 1) were written after both rounds
read `168bb29`; neither round saw them. Each is one call site or fixtures only, and each is pinned by a test that fails
without it. Nothing Martin can see in the app changed.
