# PORT-065, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), 12.1 minutes. Tokens: 396,847 input, 9,207,559 cache read, 85,754 output. Cost: not priced by the tool.
BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 0.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `finalize/candidate-changed` reads the candidate a second time for its evidence | Taken | One read now gives the comparison and the evidence, as upstream does. | `FinalizeGate.RunAsync`, `IdentityOf` |
| 2 A candidate with a duplicate key ends finalize with `finalize/runtime` | Taken | Reproduced: `JsonNode` throws an `ArgumentException` on the first access. The candidate now goes through `DiagramLoader.ParseNode`; stage receipts keep `JsonNode.Parse`, because their readers expect its integers. | `FinalizeGate.ParsedCandidate`, test `Compact_reads_a_candidate_with_a_duplicate_key` (failed before the fix) |

All seven plan findings are confirmed as fixed. No ordinary input is expected to print something else than upstream.
