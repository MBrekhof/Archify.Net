# PORT-013 round 1 (implementation): decisions

- Reviewer: Mistral Vibe 3.1.4; the export records no active model (catalog recommended model: `mistral-large-4-0`). Session
  `afb44522-7483-c52c-be56-be8e65baaf15`.
- Wall time 18.5 minutes, 38 steps, one run (no failed runs).
- Tokens: 2,634,699 input (2,522,112 cached), 40,238 output.
- Cost: not priced by the tool.

Counts: `BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 1`. No earlier rounds.

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| 1. The prompt says the P4 seed is 100 CJK characters (105 code points, 305 UTF-8 bytes); the seed has 90 (95 code points, 275 bytes) | ACCEPTED-RISK | Verified with Node: `[...s].length` 95, `s.length` 95, `Buffer.byteLength` 275. The prompt's arithmetic was wrong, the seed is not: 95 code points pass the schema's 256 limit and 275 bytes exceed the 255-byte component limit, so `component-too-long` fires (the golden confirms it). No repo file states the count; the prompt stays as sent. | this file |

Assumptions (question 7): the goldens are Node's output, the other goldens re-minted byte-identical, the 6390 total and the
junction run. Claude ran all four this session (run.mjs `--only validate|check|prepare|shorthand` with both oracles compared
file by file against `tests/goldens/explainer`; `dotnet test tests/Archify.Net.Core.Tests` 6390 passed, 0 failed;
`ExplainerParityTests` 1049 passed with TEMP/TMP through a junction). The reviewer verified the FIXES equality independently.
