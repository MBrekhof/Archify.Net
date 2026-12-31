# PORT-056, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), session `93cfcd8f-bfad-4f92-a26b-3c33764786ac`, 11.4 minutes, one run. Tokens: 537,229 input, 13,424,683
cache read, 82,332 output. Cost: not priced by the tool. BLOCKING 0, SHOULD-FIX 0, ACCEPTED-RISK 0.

No findings. The reviewer read the 31 conditions that no document reached and found each equal to its upstream line.

| Remark | Decision | Reasoning | Where |
|---|---|---|---|
| Question 1: the search corridors start above 80 obstacles, not 24 | Corrected and compared | Correct: the documents compared before were too small to reach them. 240 new ones with more than 80 cards equal Node (200 of them drawn), and each of the four corridor conditions changes some of them. | seed `corridors`, `tools/v350-seeds/README.md`, `round-1-plan-decisions.md` |
| Question 2: three documents that reach a condition | Two added as seeds | The port equals Node on all three. The third is a card 16 px wide; it is compared, not kept. 24 of the 31 conditions are left. | seeds `inside-edge`, `large-inset` |
| Question 7: Chinese and Japanese text off Windows | Known | The word-break deviation (WB-001). | `docs/deviations.md` |

Found by the full test run, not by the review: the clearance diagnostic wrote `parts: null` for every architecture label, also for a record
that has no such key. The label now carries that itself (`LabelRect.CaptionBox`), and the shared code no longer looks at the diagram type.

