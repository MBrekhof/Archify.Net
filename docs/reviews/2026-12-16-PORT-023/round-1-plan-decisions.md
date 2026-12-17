# PORT-023 round 1 (plan) — decisions

- Reviewer: Mistral Vibe (mistral-large-4-0, catalog default), session `37e0bbc8-bd3b-0508-cbb6-d0cbb1035ac4`.
- Wall time 19.4 minutes, 52 steps. Input 4,230,697 tokens (4,015,616 cached), output 47,195. Cost: not priced by the
  tool. One run, no failures.
- Counts: B 2 / S 3 / A 1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 `referenceCandidates` and the unknown-endpoint candidates are emitted at `discoverFixes: false` | TAKEN | Read `erd-validation.mjs:587-590`, `:601-605`, `:622`: both are `probe ? [] : …`, independent of `discoverFixes`, and land in `evidence.candidates`. Pure over `entities` | plan scope row `erd-validation.mjs`; C14 row trimmed |
| F2 `typeOwned` sites carry no `ponytail: C5` marker | TAKEN | `RoutingReadability.cs:8-11` names it only in the header; the sites read `Untouchable(conn)` (`:51` ff.); upstream lists 13 `typeOwned.has` sites. ERD and class set `preferredCandidates` + `preferReadableRoutes`, so the set is non-empty after C5 | plan Task 2 |
| F3 `sideFor` / `portOrderFor` sites marked C13 | TAKEN | `Routing.cs:162` and `:625` read C13; decision 3 moves them; no architecture caller passes either (`architecture-compiler.mjs:145-157`) | plan Task 2 |
| F4 sweep-time `preferredCandidates` calls | TAKEN | `routing-readability.mjs:163` calls it again with the sweep's points; the answer table must hold those calls | plan decision 5 |
| F5 ordinal string comparison | TAKEN-DIFFERENTLY | Trap added (`erd-validation.mjs:559`, `erd-routing.mjs:291-293`); no new helper: `string.CompareOrdinal` is the BCL call | plan C# traps |
| F6 `JSON.stringify` equality, `x || 0` | TAKEN | Both added to the traps (`Js.Stringify`, `Js.Or`); `bandKey` is at `erd-routing.mjs:196` | plan C# traps |

Also taken from the answers: Q7's list of targets without an upstream test input (Task 1 now says they are built by
hand and confirmed by coverage). Q2, Q3 and Q5 confirm A1 for every left-out function except `referenceCandidates`.
