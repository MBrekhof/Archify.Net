# PORT-031 implementation review, round 2 (Mistral Vibe): decisions

Run: session c76d93c9…, 15.9 minutes, 112 steps, input 20,324,070 tokens (19,972,096 cached), output 74,938.
Result: BLOCKING 1, SHOULD-FIX 1, ACCEPTED-RISK 3.

| # | Finding | Decision |
|---|---|---|
| F1 (BLOCKING) | `RoutingFinished.cs:298` lacks the `!` before `EndpointSlotsClear` that upstream `routing-finished.mjs:247` has | Dismissed, not reproduced: upstream :247 reads `if (!crosses && endpointSlotsClear([next], [peer], sidesOf)) continue;`, the same as the port |
| F2 (SHOULD-FIX) | `alignExternalSource`: the port takes `spineIndex` after removing the source (`AutomaticPlacement.cs:372-376`), upstream before (`automatic-placement.mjs:252-255`) | Fixed: `spineIndex` is taken before `RemoveAt`. Task B's 2,052-case position harness and the 21 auto rows are unchanged (none reaches the branch) |
| AR1-3 | The re-measures in `balanceFanOutPlacement` / `harmonizeColumnWidths`, the joined-string keys, the eager `pinnedLabelTranslations` | Accepted: the review traced all three as unobservable |
