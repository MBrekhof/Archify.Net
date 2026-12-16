# PORT-023 round 2 (implementation, Tasks 1, 2 and 4) — decisions

- Reviewer: Mistral Vibe 3.1.4 (mistral-large-4-0, catalog default), session `eb2af474-2635-d573-46fa-5ea1e715e5e6`.
- Wall time 10.9 minutes, 65 steps. Input 5,930,731 tokens (5,747,712 cached), output 56,116. Cost: not priced by
  the tool. One run, no failures.
- Reviewed `git diff e4ff95b f9b0087` (commits `061abf8`, `f9b0087`). Task 3 (ERD) is not in this round.
- Counts: B 0 / S 2 / A 0. Round 1 results:
  - F2, F3, F4, F6 FIXED;
  - F1 OBSOLETE for this diff (Task 3);
  - F5 FIXED for the shared comparator, ERD sites in Task 3.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| R2-1 The C13 passes' `typeOwned.has` disjuncts are not named in their `ponytail:` comment | TAKEN | Plan Task 2 asked for it. Checked: upstream `routing-readability.mjs:190, :416, :587, :665, :742, :831` all sit inside the C13 passes the header lists. The header now names the six lines | `RoutingReadability.cs:8-11`, fix commit |
| R2-2 The replay turns a one-sided `ports.set` value into `Pt(NaN, NaN)` | TAKEN | `J.PtOf(null)` returns NaN (checked `JsonNodeExt.cs`). Upstream can reserve one side (`erd-routing.mjs:138-141`). No fixture row has one today, so it would only ever fail loudly. A missing side now stays null | `ClassErdRouterTests.cs`, fix commit |

Answers used:
- Q2 lists the C13 `ponytail:` sites the new options pass through. All are inert while the C13 options stay false.
- Q4 confirms the replay cannot pass with a wrong router on any logged behaviour.
- Q5: A3 rests on two things: the capture's "answered twice differently" guard, and the replay's lookup-miss failure.

Fixed after this round (unreviewed by Vibe): the two fixes above, a comment and a test-only change. ClassErdRouterTests
and ArchitectureRouterTests are 143/143 after them.
