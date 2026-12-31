# PORT-052, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `21221c2a-e194-4020-be70-659c3517ae04`, 13.0 minutes, one run. Tokens: 523,575 input, 12,590,955
cache read, 90,201 output. Cost: not priced by the tool. BLOCKING 2, SHOULD-FIX 5, ACCEPTED-RISK 1.

The build started while the review ran, so some findings were in the code already.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Reported threshold and order of the hits when a relationship has several pieces | TAKEN, already so in the code | The port filters first, sorts by piece, then keeps the nearest hit in place, and reports `labelClearanceThreshold`. The reviewer's own example is now a probe. | `ArtifactChecker.cs`, `checker/label-pieces.html` |
| 2 `source-required` for a diagram with citations only | TAKEN, already so in the code | The plan did not name it. It has a scenario now. | `RepositoryEvidence.cs`, scenario `citations-only` |
| 3 `Question.cs` waits 2 s upstream | TAKEN | The timeout is set. `GIT_OPTIONAL_LOCKS=0` is left out: `rev-parse` and `ls-files --cached` take no optional lock. | `Question.cs` |
| 4 The effects table names the wrong places for the text width | TAKEN | The plan is corrected. The probe is a sequence page whose CJK note decides the column space (747.2 in v3.3.5, 633 in v3.5.0). | the plan, `checker/sequence-reordered.html` |
| 5 Branches the planned rows do not reach | TAKEN, except for the timeouts of `SourceChanges` and `Question` | 340 disjoint arrows exceed the pair budget without the broad phase. `bestComposition`, the size limits, self-loops, a full card face, the comment scanner's regex, template and Rust cases, comma-separated `viewBox` and all nine ways to hide a halo have rows. The two timeouts are one constructor argument each; the mechanism has a test. | `tools/routing-rows.mjs`, `tools/capture-fixtures.mjs`, `checker/*.html` |
| 6 A4 claims rows that do not exist | TAKEN | The assumption now rests on two independent readings of the code; the architecture goldens of C7 to C10 exercise it. | the plan |
| 7 `DeriveRepository` must stay on `Protocol == "https:"` | TAKEN, already so | `ExplainerSources.cs` is not changed. | none |
| 8 Windows starts a `git.exe` from the current directory | TAKEN, differently | Reproduced: a planted `git.exe` runs when Archify is started in that directory. The proposed `WorkingDirectory` does not help (also tried). The port looks git up itself and accepts absolute PATH entries only. Upstream has the same hole. | `GitRunner.OnPath`, `docs/deviations.md` |
