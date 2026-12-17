# PORT-033 round 1 (plan): decisions

- Reviewer: Mistral Vibe 3.1.4, session `c2f40a63-ce5f-aaf6-bc22-173336758499`.
- Wall time 7.6 minutes, 21 steps. Input 1,412,125 tokens (1,298,944 cached), output 39,754. Cost: not priced by the tool.
- Counts: 1/2/0. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 (BLOCKING): `code-analysis` / `export-svg` both forbidden and required in the differences section | TAKEN-DIFFERENTLY | True for the plan's first wording. The forbidden list carries only path- or field-shaped strings (`story-authoring.md`, `pr-review.md`, `export-svg.mjs`, `modules/code-analysis`, `codeAnalysisOffer`), never a bare command name; the differences section names no `.md` path. `SkillPackageTests` 4/4 pass | plan Task 1.5 |
| F2 (SHOULD-FIX): `showcase.json` pins each draft's inline text, so the re-mint throws until the texts follow | TAKEN | Checked `run.mjs:167-172`. The texts are synced from the drafts by a scratch script before each mint; re-mint exit 0 | plan Task 3.4 |
| F3 (SHOULD-FIX): `McpPipelineToolTests` (browser gate on `tls-first-visit`) and `docs/status.md:131-144` verdict lines also depend on the drafts | TAKEN | Checked both. The Mcp browser test runs in the focused rerun before the commit and in Task 5; the status lines are rewritten in Task 4 | plan Tasks 3, 4 |
| Q4: the CLI keeps an escaped lone surrogate, so the render reaches `internal/unclassified` | REJECTED | Reproduced the opposite: the CLI `validate` of `orders.erd.json` and `web-app.architecture.json` with `meta.title` `"\ud800"` exits 0 at `standard` (renders), and at `showcase` reports `source/malformed-text`. The plan's fallback applies: the test is dropped, `docs/deviations.md:14` and `:125` say so | plan Task 2 |
| Q7: "0 writing warnings" has no test | ACCEPTED-RISK | Checked by hand with upstream's `validate explainer` on all four drafts after three sentences were split: 0 warnings. TRANS-001's bar, not a test | plan Task 3 |
| Fact slip: `finalize-delivery` was 73 lines at v3.2.0, not ~110 | TAKEN | Cosmetic; plan text fixed | plan Task 3.2 |
