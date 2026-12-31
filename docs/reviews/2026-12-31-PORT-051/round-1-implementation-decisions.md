# PORT-051, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), session `ae674270-ff14-4031-bdd4-a21f4b2f4975`, 10.3 minutes, one run. Tokens: 525,558 input, 7,856,091
cache read, 82,071 output. Cost: not priced by the tool. BLOCKING 0, SHOULD-FIX 4, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The ICU iterator is not closed when something throws; the failure flag is not `volatile` | TAKEN, the flag not | `ubrk_close` is in `finally`, before the text is unpinned. A thread that reads the old flag only tries once more and gets the same answer, so `volatile` adds nothing. | `JsTime.cs` |
| 2 Cutting the text into dictionary runs loses `api_テスト`, and Thai digits beside `.` | TAKEN for `_`, digits ACCEPTED | Run in Node: Katakana next to `_` is one word. ICU now decides about the token with the underscore too. `๑.๕` stays split: a rare spelling, and the change would touch `ราคา๑๒บาท`, which is right today. One line in the deviations. | `JsText.cs`, `drawing-rows.mjs`, `docs/deviations.md` |
| 3 Off Windows the wrapped-line rows in Thai, Lao, Khmer, Myanmar and Katakana would fail | TAKEN | The test skips the texts of the `words` section there. | `SharedDrawingTests.cs` |
| 4 `SameReversedEntrySpan` never saw two overlaps; `Length` was not compared | TAKEN | Two route pairs with two overlaps each, one of them within the tolerance; the length is compared. | `drawing-rows.mjs`, `SharedDrawingTests.cs` |

The branches without a row that the reviewer lists under question 3 were read and are right; no rows added.
