# UPSTREAM-002 round 1 (implementation): decisions

- Reviewer: Mistral Vibe 3.1.4; the export records no active model (catalog recommended model: `mistral-large-4-0`). Session
  `40b45e50-88b4-381d-c7bc-75213ba21606`.
- Wall time 9.7 minutes, 27 steps, one run (no failed runs).
- Tokens: 1,934,079 input (1,816,576 cached), 27,732 output.
- Cost: not priced by the tool.

Counts: `BLOCKING: 0, SHOULD-FIX: 1, ACCEPTED-RISK: 0`. No earlier rounds.

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| 1. `browser-check C:\ --json` (a drive root as the artifact) throws `ArgumentNullException` from inside the new catch in `BrowserEvidence.Persist`, where upstream returns the unwritten receipt | TAKEN | Reproduced on both sides. Node at `cd62d505` prints a receipt with `input/artifact-unreadable` and `viewer/evidence-write` (`directory` `C:\`, reason `invalid-sidecar-component`). The port's new row failed with `ArgumentNullException` (`Path.GetDirectoryName` of a root is null) and passes with `PathSemantics.DirName`, the reviewer's fix. | Fixture `sidecar-failure/browser-check-root-artifact-json`, test `An_indeterminate_sidecar_namespace_is_a_failed_receipt`, `BrowserEvidence.cs` (the catch in `Persist`) |

Assumptions the reviewer listed (question 9):

- (a) to (e) are proven by the mint's expectations and the byte comparison of the 21 fixtures.
- (f) The test totals in README and `docs/status.md`: the non-browser CLI suite was run after the fix, 985 passed, 0 failed. The
  totals that include the Browser category are the previous totals plus the 21 new rows; the Browser category itself was not
  rerun for this card.
