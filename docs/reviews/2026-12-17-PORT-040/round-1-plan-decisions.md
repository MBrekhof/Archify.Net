# PORT-040 round 1 (plan): decisions

- Reviewer: Mistral Vibe 3.1.4 (mistral-large-4-0), session `f24a9078-492f-d672-22be-4c2670cf78f0`.
- Wall time 12.4 minutes, 27 steps; input 3,130,931 tokens (2,949,120 cached), output 61,640; not priced by the tool.
- Counts: BLOCKING 0, SHOULD-FIX 4, ACCEPTED-RISK 1. No earlier rounds for this card.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Scope table misses `core/source-range.mjs`, `core/line-ranges.mjs`, `repository-location.mjs` | TAKEN-DIFFERENTLY | `semantics.mjs:1` imports `rangeText`/`validSourceRange` (added). `createRangeDigest` is reached only for `redundancy/duplicate-block` (`evaluate/index.mjs:126-127`), which C1 refuses, so `line-ranges.mjs` stays out (PORT-045). `RepositoryLocation` exists in Core but is `internal` (`RepositoryLocation.cs:22`): added to the table and to `InternalsVisibleTo`. | plan, Scope, decided 8 |
| 2 `--facts` path must keep the root checks | TAKEN | `lib/analysis.mjs:74-77` runs inside `extractFacts`, after `--revoke`/`--ir`/`--compare` (`check.mjs:73-103`); the port keeps them at that point. | plan, decided 1 |
| 3 adopt command loses `--language` under `--facts` | TAKEN-DIFFERENTLY | Verified `check.mjs:187` passes `options['--language']`. Instead of deriving the language, `--language` is allowed with `--facts` when it equals the facts' language, so replays pass the same args and the adopt command matches. The adopt command also carries `--facts <path>` so it runs in the port; the test strips that argument. | plan, decided 1 |
| 4 V8 `JSON.parse` reason in `cli/config-invalid`/`cli/input-not-json` evidence | TAKEN | Same masking as `DeliverCommandTests.Parse_failures_match_node_but_for_the_v8_text` (`DeliverCommandTests.cs:89-93`). | plan, Capture |
| 5 integer-like keys in `--config` reorder `configDigest` | ACCEPTED-RISK | Contrived (a module group named `123`); no card (board-clutter rule), noted here. | — |

Also taken from the answers: `check/comparison-source-mismatch` needs a `set` step on the previous findings'
`repository.root` (answer 7), now in the seed table. Answer 1's note on `internal-leak` for C#/declared-language stays a
decided-without-asking item open to Martin's veto.
