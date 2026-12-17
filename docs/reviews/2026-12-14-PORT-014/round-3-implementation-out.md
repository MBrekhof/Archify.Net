**Review of PORT-014, range `master..9fb5ac4` (second read, not anchored on the first)**

No blocking findings; four should-fix, all in the fixtures and the red list as a work list. The `src` changes match upstream v3.3.5 for every input I traced. I ran no builds or tests; "passes today" below means "absent from `red-raw.md`".

## Questions

1. **Round-1 findings.**
   - F3 FIXED: `9045d283…` in `NOTICE:15` and `upstream/UPSTREAM.md`.
   - F6 FIXED: the UPSTREAM.md exclusion list names `checkout-ledger.pr-pack.json`; the capture asserts 20 pages and 33 inputs. `diff -rq` of schemas, locales, references, brand-marks, template, viewer and the four notice files against the checkout shows only the excluded pr/story files.
   - F8 FIXED: the `v335` group, 51 manifest rows.
   - F10 FIXED: `tests/fixtures/js/software-notices.json`, 20 targets in `Examples.cs`, the third gate script in `Doctor.cs`.
   - F9 NOT FIXED, declared: no `autoRepair` fixture, left to C11.
   - F1, F2, F4, F5, F11 are plan text; the chain rows are present (C4, C5→C4, C2 `SvgTags`). No test applies.
   - F7: the CLI capture reads `v3.3.5:docs/cases/…`; I did not open `explainer-seeds/run.mjs`.
2. **`TemplateWriter.Apply`.** Same order as `utils.mjs:212-230`: DIAGNOSIS strip, FEEDBACK strip, localise, placeholders; notices go in before the first `</head>` as `cli.mjs:91` does.
   - `diagramButton` equals `cli.mjs:245`.
   - `feedback_links` is schema-typed boolean in all eleven schemas, so a non-boolean or `null` never reaches `FeedbackLinks`.
   - CRLF: `\r?\n` is ported. A bare-CR template differs (.NET `^`), stated in the code comment; the bundled template is LF.
   - Contact sheet: `contactSheetHtml` differs between the tags only in the notices line. Explainer placement equals `render.mjs:152`.
3. **Feedback seam.** Production never sets it; the only writers are the three module initializers and `FeedbackLinksDefaultTests`, which is in a `DisableParallelization` collection and restores it in `Dispose`. I found no ordering hazard.
4. **Uncovered output.** Beyond the known list: the architecture fault receipt in Core (finding 1), the three `--with-layout` argument refusals (finding 2), and acceptance of `--no-update-notice` (finding 4).
5. **Capture.**
   - `taggedImport` throws unless each anchor occurs exactly once and every edited file was loaded; a silent miss is not possible. `workflow-placement-repair.mjs` imports nothing from the tagged instance, so no split module state.
   - The `add()` predicates are not vacuous: all 20 base example pages test false for change, emphasis, explanations and payloads, and each `v335` golden holds its branch (for example `v335-payload.sequence` has `{"open-page":{"role":"request",…}}`).
   - Stale by construction: finding 1.
   - All 21 `sidecar-failure` files were rewritten on 2026-12-15 with bytes identical to master's.
   - No `3.2.0` under `tests/fixtures/cli`. The one stack trace (`explainer/render-front-matter`) and the temp paths in `paths/native-output-path` are tokenised and predate this range.
6. **Folded sidecar-failure group.** Same 21 cases and assertions as the deleted script. `--only explainer` exits at line 607 before the group and removes only `explainer`.
7. **Deviations turned to parity.** Each removed row now falls into the general parity theory; the remaining facts still assert the port's output. Nothing weakened.
8. **Red-list mapping.** I sampled rows from Evidence, V335, the fault receipts, the layout reports and `red-cli.md`. One mapping is wrong (finding 3); no other dependency inversion found.
9. **Assumptions.**
   - Notices byte for byte: `SoftwareNoticesTests.Script_equals_upstreams_bytes`.
   - Feedback default: `FeedbackLinksDefaultTests`.
   - `--with-layout` accepted and ignored: no test.
   - `--no-update-notice` accepted: no test.
   - Verified repair never changes a successful render: no test (carried over from round 1).

## Findings

**1. SHOULD-FIX, VERIFIED: the only Core fixture for architecture fault receipts is still v3.2.0 and no capture writes it.**
- **Where:** `tests/fixtures/diagrams/web-app.invalid.expected.json`, read by `tests/Archify.Net.Core.Tests/ParityTests.cs:472-478`.
- **Evidence:** the file is dated 2026-10-14 (commit `72398a3`) and `tools/*.mjs` never names it. It expects `…are less than 8px apart — move one or shrink its size.`; v3.3.5 writes `…are less than 8px apart. "a" […]; "b" […].` (`architecture-validation.mjs:406`), and the old text is gone from the renderer.
- **What goes wrong:** `Invalid_diagram_diagnostics_match_upstream_receipt` is green and absent from the red list, while every other type has red fault-receipt rows for C14. C4 and C14 would be held to v3.2.0 architecture messages by a green test.
- **Fix:** mint it in `capture-fixtures.mjs` the way the other fault receipts are minted, and add the row to the red list (C14, codes with C4).

**2. SHOULD-FIX, VERIFIED: four new argument fixtures are read by no test.**
- **Where:** `tools/capture-cli-fixtures.mjs:335-338` mints `arguments/with-layout-needs-json`, `with-layout-and-layout-json`, `with-layout-explainer` and `with-layout-inspect`.
- **Evidence:** every test enumerates `arguments` by command prefix (`ValidateCommandTests.cs:17-18` uses `validate-` and `inspect-`); `with-` matches none.
- **What goes wrong:** `validate workflow x.json --with-layout` exits 2 upstream (`--with-layout requires --json.`). The port (`Validate.cs:21`) drops the flag and validates; the same holds for `--json --with-layout --layout-json` and for `explainer … --json --with-layout`. That is the declared C1 behaviour, but nothing red puts the three gates on C9's list.
- **Fix:** name them `validate-with-layout-…` and `inspect-with-layout`, and add three C9 rows to the red list.
- `--with-layout` twice, `--with-layout=x`, `inspect … --with-layout` and `render … --no-update-notice` already behave as upstream.

**3. SHOULD-FIX, VERIFIED: six manifest rows are mapped to a card that cannot turn them green.**
- **Where:** `tools/capture-fixtures.mjs:2488` gives `legend-all` and `legend-hidden` the card `C3` for tree, timeline and waterfall.
- **Evidence:** those inputs are clones of the `change` document, and each golden has four `data-change` marks. Change marks are C8, which depends on C3.
- **What goes wrong:** C3 cannot finish its own rows without pulling `ChangeMarks` forward.
- **Fix:** card `C8` for those three types (lifecycle stays C3); the V335 split becomes C3 3 and C8 41, in the manifest and `red-list.md`.

**4. SHOULD-FIX, VERIFIED: accepting `--no-update-notice` is untested.**
- **Where:** `Deliver.cs:11`, `Finalize.cs:11`.
- **Evidence:** the only test mention is the usage line in `DispatchTests.cs:56`; no fixture carries the flag. `red-cli.md` lists the gap, `red-list.md` drops it.
- **Fix:** two capture rows (`deliver … --no-update-notice --json`, and the same for `finalize`). The capture already sets `ARCHIFY_UPDATE_CHECK_DISABLED`, so they are deterministic.

BLOCKING: 0, SHOULD-FIX: 4, ACCEPTED-RISK: 0
