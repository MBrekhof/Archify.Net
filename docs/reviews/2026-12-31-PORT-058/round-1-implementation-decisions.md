# PORT-058, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), session `099c2e65-bd53-4552-983d-c67a665ba787`, 10.4 minutes, one run. Tokens: 450,603 input, 7,754,049
cache read, 82,408 output. Cost: not priced by the tool. BLOCKING 1, SHOULD-FIX 0, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `StackFrames` throws on an unknown id in `wraps` and on a repeated card id | Taken | Reproduced. 1,991 documents, nearly all with an unknown or repeated id: the port answered 70 of them with `internal/unclassified`, where Node names the mistake; the other 1,921 were equal. With the fix those 70 are equal too. The comparison of 5,068 documents had none with such a mistake. | `CompressFrames.StackFrames`; seeds `auto-unknown-wrap`, `auto-repeated-id` |

Unknown ids sort as index 0 instead of upstream's `NaN`: `FrameRows` returns no rows as soon as a member is unknown, so the order is never read.

| Answer | What was done |
|---|---|
| 2: five documents for conditions no document had reached | All five equal Node. Together they reach 12 more outcomes, so 219 of 2,913 are left. The first one runs all of `HubTrunks.StackBanks` with an ordinary diagram and became the seed `auto-stacked-banks`. |
| 3: none of the 444 silent conditions differs from upstream | Nothing to do. |
| 7: `ArchBoundary.Wraps` is read again for every route probe in `ClearBypasses` | Left as it is: 60 heavy documents took 62 s in the port and 64 s in Node. |

The prompt says 4,908 documents and 24 seeds. The comparison had 5,068, and the seed file did not hold the 24 seeds yet: the script that writes
them had stopped on a wrong check. They were added after the round, with one more for `data-reader-fit-cards`. The two lists the prompt names
(`conditions-unreached.txt`, `conditions-silent.txt`) were working files and are not kept.
