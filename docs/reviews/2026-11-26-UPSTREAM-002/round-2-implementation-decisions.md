# UPSTREAM-002 round 2 (implementation): decisions

- Reviewer: Mistral Vibe 3.1.4; the export records no active model (catalog recommended model: `mistral-large-4-0`). Session
  `7dc4066f-b3c2-534a-06a3-edc64278a952`.
- Wall time 9.1 minutes, 18 steps, one run (no failed runs).
- Tokens: 1,372,534 input (1,252,864 cached), 37,682 output.
- Cost: not priced by the tool.

Counts: `BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 3`. Round 1's finding 1: FIXED (the reviewer traced the
`browser-check-root-artifact-json` fixture through the code).

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| 1. Human output of an unwritten receipt produced inside a run (the namespace turns indeterminate mid-run) reads `sidecars.receipt` and throws | ACCEPTED-RISK | Read in `BrowserCheck.cs`: the print branch does read `sidecars.receipt`. It needs a filesystem change between two steps of one run, and the same race crashed before this card. Not reproduced, so parked unverified. | Card PORT-015 (CARD-3305) |
| 2. A bare UNC root as the artifact may give `directory` without its trailing separator | ACCEPTED-RISK | The reviewer marks it an assumption and probably unreachable (`NodePath.Resolve`). Not reproduced; no UNC share was tested. | Card PORT-015 (CARD-3305) |
| 3. The test totals in README and `docs/status.md` were not re-verified by the reviewer | ACCEPTED-RISK | The non-browser CLI suite ran after the last code change: 985 passed, 0 failed. The totals that include the Browser category are the earlier totals plus the 21 new rows; that category was not rerun for this card. | `round-1-implementation-decisions.md` |

Assumptions (question 9): (a) to (f) are proven by the mint's expectations, the byte comparison of the 21 fixtures and
`PathSemanticsTests`; the bare UNC root is finding 2; the totals are finding 3.
