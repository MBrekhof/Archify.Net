# PORT-017 round 1 (plan): decisions

- Reviewer: Mistral Vibe 3.1.4, session `f57a6347-ac5e-0291-4bac-14a63e8c68ff`.
- Wall time 6.8 minutes, 17 steps.
- Tokens: 1,112,752 input (1,005,056 cached), 37,152 output.
- Cost: not priced by the tool.
- Counts: BLOCKING 1, SHOULD-FIX 3, ACCEPTED-RISK 1. No earlier rounds.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `otherLanguages` is read from disk, not from `raw-facts.json`; `--facts` pinned it empty, so `mixed` (and any multi-language tree) cannot match | TAKEN-DIFFERENTLY | Verified: `extract/index.mjs:73-78`; every adapter's `countSources` is an extension filter over `listFiles` (ts `SOURCE_EXT`, py `\.py$`, java `.java`, go, rust, c/cpp with `cppInclude`). The port ports `listFiles` and the seven counters (no extractor) and computes `otherLanguages` from disk with `--facts`, excluding the facts' own language. Faithful, and keeps the upstream schema free of an extra field. | Plan, "Facts input semantics" and C1 |
| 2 `lib/analysis.mjs:172` (`validateFacts` eager count) missing from the language-switch list | TAKEN | Verified at :172, same list as `graphs/module.mjs:19`; both must change together or every `csharp`/declared-language run fails `input/facts-incompatible`. | Plan, "C# and declared languages take Java's structural branches" |
| 3 The `--ir` temp name `.analysis-input-<24 hex>.json` reaches the delivery provenance sidecar in `--out` | TAKEN | Verified `serve.mjs:132` and the sidecar's `input`. The capture tool masks it; the port's in-process `prepare` uses the same name shape. | Plan, "Cross-cutting rules", capture masks |
| 4 Update notice in `prepare --ir`'s `architecture.html` | TAKEN | `tools/capture-cli-fixtures.mjs:44-45` already sets `ARCHIFY_UPDATE_CHECK_DISABLED=1` and strips other `ARCHIFY_*`; the new tool reuses that env. | Plan, "Cross-cutting rules" |
| 5 `cycle.mjs:63` `localeCompare` without a locale follows Node's default ICU locale | TAKEN-DIFFERENTLY | `Js.LocaleCompare` (`Js.cs:299`) is invariant. The capture tool asserts `new Intl.Collator().resolvedOptions().locale` starts with `en` and aborts otherwise, so a golden can never be minted under another collation. | Plan, "Cross-cutting rules" |
| Q8(c) receipts carry absolute `root`/`out`: `<WORK>` masking is required, not only `<SKILL>` | TAKEN | Same masks as `tools/capture-cli-fixtures.mjs`. | Plan, "Platform text" |

Answers 3 (snapshotId identity on Node-minted facts), 4 (schema keywords: only `uniqueItems` missing), 6 (in-process `prepare` unobservable) and 7 (`Deliver` as stand-in) confirm the plan's claims.
