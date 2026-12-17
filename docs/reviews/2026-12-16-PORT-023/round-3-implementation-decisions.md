# PORT-023 round 3 (implementation, Task 3 ERD and Task 5) — decisions

- Reviewer: Mistral Vibe 3.1.4 (mistral-large-4-0, catalog default), session `64b0c54c-198a-612c-991f-4d2fe170b0dd`.
- Wall time 14.1 minutes, 51 steps. Input 7,490,379 tokens (7,033,344 cached), output 66,329. Cost: not priced by
  the tool. One run, no failures.
- Reviewed `git diff 8ca053c 4592711` (`a162033` ERD re-port, merged in `2513467`; `4592711` deletes `Routing320.cs`).
- Counts: B 0 / S 0 / A 0. Earlier rounds: F1 to F6 FIXED (F1 and the ERD half of F5 in this diff); R2-1 and R2-2 FIXED.

No findings to decide.

Answers used:
- Q2: the `with` copy of `ErdPlan` shares `ResolvedLabelPoints` / `TrunkAssignments` / `TrunkRunsFor`, as the shallow
  spread does; each plan gets a fresh router; the `ports.set` overrides precede the first `PathFor`.
- Q4: the porting agent's claim is true: at `discoverFixes: false` no probe wording or `verified*` key is emitted, so
  only the 5 C14 fault rows carry them.
- Q6: no passing input, nor a failing one at `discoverFixes: false`, reaches a stubbed function.
- Q7: A1, A2 and A4 rest on the green rows named there. A5 has no dedicated test by construction; the 24 render rows
  plus the two locale rows are the check, all green at 4592711.
