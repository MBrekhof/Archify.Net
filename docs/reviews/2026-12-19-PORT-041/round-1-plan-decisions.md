# PORT-041 round 1 (plan): decisions

- Reviewer: Mistral Vibe (mistral-large-4-0), session `6eb8efde-8de2-6dfa-dfd5-230a88f89d91`.
- Wall time 13 minutes, 38 steps; input 4,537,433 tokens (4,399,616 cached), output 92,663; not priced by the tool.
- Counts: BLOCKING 0, SHOULD-FIX 5, ACCEPTED-RISK 1. No earlier rounds for this card.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `calls` is required in raw facts; C1 had placed the `limsbasic-*` values in C2 | TAKEN | `raw-facts.schema.json:7-15` lists `calls` under `required`. The placement stays with PORT-042, now as an explicit override. | plan, decided 1 |
| 2 `date-time` is calendar-aware in ajv-formats' full mode | TAKEN | Read in `vendor/deps.cjs`: `fullFormats["date-time"]` is `getDateTime(true)`, a function, not a pattern. | plan, decided 2 |
| 3 `https:` bases through `System.Uri` are an untested byte difference | TAKEN | The href does reach `nativeLocations` and `recordKey` (`external.mjs:182,219`). The resolver covers http(s) itself; vectors in `units.json`. | plan, decided 3 |
| 4 Raw SARIF location objects need a gotcha | TAKEN | `sarif.mjs` pushes `{ ...location, role }` when no file resolves. | plan, gotchas |
| 5 Seeds missing for eight realistic paths | TAKEN | Each path read in `external.mjs`, `sarif.mjs`, `github-review.mjs`; added to the table. | plan, seeds |
| 6 `RealPath` parity through junctions untested | ACCEPTED-RISK | Contrived on Windows under pragmatic mode. | PORT-046 |

Also taken from answer 2: the order difference between `analysis.ruleVersions` and `rules` is now a gotcha line.
