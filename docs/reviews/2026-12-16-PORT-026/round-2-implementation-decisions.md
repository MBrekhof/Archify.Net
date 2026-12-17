# PORT-026 round 2 (implementation): decisions

- **Reviewer:** Mistral Vibe (mistral-large-4-0), session `a316c09f-04a1-a9cc-fe1c-b4306b92eb1b`.
- **Run:** wall time 14.8 minutes, 62 steps. Input 4,493,807 tokens (4,349,952 of them cached), output 21,976.
  Cost: not priced by the tool.
- **Scope:** diff `c5609fb..c2dad55 -- src tests/Archify.Net.Core.Tests docs/deviations.md`, realistic input only
  (pragmatic mode, Martin 2026-12-16).
- **Counts:** B 0 / S 0 / A 2. Nothing to change.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| A1 class hierarchy bus on a change-marked relationship defines `cl-triangle-start-<change>` | ACCEPTED-RISK, already recorded | Intentional fix of an upstream defect; known-deviation row in `ClassMarkerDefinitionTests`, UPSTREAM-018 | `docs/deviations.md` |
| A2 class legend swatch markers are defined when every relationship of a kind is marked, or `legend.mode: all` lists an unused kind | ACCEPTED-RISK, already recorded | Same as A1; UPSTREAM-019 | `docs/deviations.md` |

No Fable final review for this card (Martin 2026-12-16: token budget).
