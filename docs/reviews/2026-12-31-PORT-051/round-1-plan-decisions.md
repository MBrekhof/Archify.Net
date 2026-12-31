# PORT-051, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `76b26c47-c856-466f-ba5c-f884c118e8ad`, 7.9 minutes, one run. Tokens: 548,850 input, 4,904,605
cache read, 61,954 output. Cost: not priced by the tool. BLOCKING 2, SHOULD-FIX 4, ACCEPTED-RISK 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `normalizeCardDot` in the schema check turns two `ValidationTests` red | TAKEN, half differently | `Card_dot_outside_enum` uses `pink`, as upstream's own test does now; an alias has its own test. `Schema_error_set_equals_ajv` keeps calling the public check: its `card-dot-enum` rows get `pink` in the test, so the other rows still cover the whole path. | `ValidationTests.cs` |
| 2 ICU word breaks turn two `JsTextTests` red | TAKEN | On Windows every dictionary row is compared with V8's words; the tokenizer without a dictionary has its own tests. | `JsTextTests.cs`, `SharedDrawingTests.cs` |
| 3 The default arrowhead reaches workflow, dataflow and lifecycle too | TAKEN | The effects table names them; the suite run decides. | the plan |
| 4 The locale for `ubrk_open` | TAKEN | The root locale (`""`), so the machine's language does not count. | `JsTime.cs` |
| 5 Five traps | TAKEN | All five were right in the code already; each has a row now. `change: "unchanged"` and astral text were added as hand-written cards. | `tools/drawing-rows.mjs` |
| 6 Branches the planned rows do not reach | TAKEN | Rows for all of them: the very short card, both spacious tiles, the badge above and beside the title, a wrapped title, `/word` just over the limit, a route end on another start, a zero-length segment, junction class and attributes. | `tools/drawing-rows.mjs` |
| 7 Thai, Lao, Khmer, Myanmar and Japanese words; the fallback | TAKEN | `drawing.json` holds texts in each script and the fallback has a direct test. | `SharedDrawingTests.cs` |

Found while testing, not by the review: Windows' ICU 72 splits `result:error` at the colon, Node's ICU 77 does not. So only the runs of a
dictionary script go to `icu.dll`; all other text keeps the port's own tokenizer.
