Review complete. Everything below was read-only: `git show/grep/ls-tree/diff` on both repos, file reads, and read-only greps. No builds, no processes, no writes, no branch operations in `C:\projects\archify`.

# PORT-014 round 2 (implementation review, `master..9fb5ac4` on `repin-335`)

## Q1 — round-1 findings

| Finding | Verdict | Evidence |
|---|---|---|
| F1 (C4 calls C13's files) | FIXED | Plan chain row C4 now reads "Also the parts of C13's files that the non-auto path calls (`architecture-compiler.mjs:262-265`)… `boundaryInsets`… `measuredCrossingPairs`…" (`docs/superpowers/plans/2026-12-14-port014-upstream-335.md`, C4 row); recorded TAKEN in `round-1-plan-decisions.md` |
| F2 (class needs C4's router) | FIXED | Chain row C5 now carries "class `planClassRelationships`… `Needs C4 (both use its router)`" |
| F3 (wrong v3.3.5 hash) | FIXED | `upstream/UPSTREAM.md:3` records `9045d28304f325409b5170198633bb653fc203b9`; `tools/capture-fixtures.mjs:2` header says "commit 9045d283"; plan goal line corrected (`a59f876cf` named as the tag object) |
| F4 (`svg-tags.mjs` cardless) | FIXED | C2 row lists "`SvgTags` (905 upstream lines; `arrowhead.mjs` imports seven names from it, and C11 uses it too)" |
| F5 (C11↔C12 mutual import) | FIXED | Plan paragraph "C11 and C12 import each other upstream" with the shared DOM-view layer as the common piece |
| F6 (copy/exclusion gaps) | FIXED | `upstream/UPSTREAM.md` exclusion list names `examples/checkout-ledger.pr-pack.json` (verified absent from `upstream/examples/`); `capture-cli-fixtures.mjs:344` asserts `GOLDENS.length === 20` and UPSTREAM.md names the 20; `upstream/THIRD_PARTY_NOTICES.md` exists; the 2 `SkillPackageTests` rows stay red at C15 by design |
| F7 (explainer-seeds pinned v3.2.0) | FIXED | `tools/explainer-seeds/run.mjs:15` `TAG = 'v3.3.5'`; `:150` resolves a child to `v3.3.5:examples/<name>`; `execFileSync` throws when `git show` fails; `cases.json:35` adds `narrative-refactor-demo` |
| F8 (five invisible behaviours) | FIXED | `capture-fixtures.mjs` v335 group (2433-2591) adds dataflow `no-rows`, `locale-ru/th`, `legend-all/hidden` + `legend-final`, `payload` on sequence/dataflow, per-type `change`/`emphasis`/`explanation`; `capture-cli-fixtures.mjs:310-313` mints `--layout-json` for all 33 examples (all ten types) plus four `with-layout-*` argument rows; every `add()` throws unless its `reaches` predicate holds |
| F9 (finalize autoRepair cardless) | FIXED | Plan C11 row now includes "`finalize` deltas including `autoRepair` (`repairSourceRanges`, `replaceCandidate`…)"; the missing capture case is listed under "For the cards" in `red-list.md` (left to C11 per the assumption register — the CLI harness has no git-repo step) |
| F10 (small deltas) | FIXED | THIRD_PARTY_NOTICES.md copied; `Examples.cs` Targets = the 20 `render-examples.mjs` TARGETS (verified line-by-line against `v3.3.5:archify/scripts/render-examples.mjs:14-33`); `Doctor.cs` ExplainerRuntime gains `explainer-gate/showcase-reading-contract.js`, Locales gains ru/th; `viewer.css → viewer/css/ + fonts.css` recorded in UPSTREAM.md and matches `git ls-tree v3.3.5 viewer/`; the notices hash is now recorded: `capture-fixtures.mjs:2592-2593` writes `tests/fixtures/js/software-notices.json` (length + sha256) and `SoftwareNoticesTests.Script_equals_upstreams_bytes` pins it |
| F11 (frozen master line) | FIXED | Plan: "While the branch is open, the Pages showcase (served from `master`) keeps showing v3.2.0 pages, and the packed tools built from `master` stay at v3.2.0." |

All round-1 findings have real, exercising tests where a test is the right proof (F3/F6/F7/F8/F10); F1/F2/F4/F5/F11 are plan-text corrections whose proof is the upstream reads recorded in the decisions file.

## Q2 — `TemplateWriter.Apply` vs `utils.mjs`/`cli.mjs` at v3.3.5

Order of operations is identical. Upstream (`v3.3.5:archify/renderers/shared/utils.mjs` `applyTemplate`, `cli.mjs:91,245-246`): notices inserted at template load via first-`</head>` string replace → DIAGNOSIS strip (`gm`) → FEEDBACK strip (`gm`) → `localizeTemplate` → placeholder replaces in order I18N, `<html…>`, `<title>`, `<h1>`, subtitle, SVG, CARDS, SOURCE_EVIDENCE, EXPLANATIONS, PAYLOADS. The port (`TemplateWriter.cs:36,60-77`, `Archify.cs:36,78-80`): `SoftwareNotices.InTemplate` in the `Template` lazy (load time) → `DiagnosisSectionRe.Replace` → `FeedbackSectionRe.Replace` → `catalog.LocalizeTemplate` → the same replace sequence via `Js.ReplaceFirst` (ordinal first occurrence, function replacer so `$&`/`$$` stay literal — pinned by `TemplateWriterTests.Dollar_patterns_in_title_are_literal`). Sentinel checks match, including the evidence-slot check only when `sourceEvidence` is non-null. The four edge inputs:

- `meta.repository` falsy but present (`""`, `0`, `false`, `null`): `JsonNodeExt.Truthy` (`Js/JsonNodeExt.cs:29-36`) implements JS `Boolean` exactly (null/false/""/0/NaN falsy; arrays/objects truthy), and `Archify.cs:88` gates on `type == Architecture &&` — same as `cli.mjs:245`. No divergence.
- Non-architecture type with a repository: both compute `diagramButton` false. The capture asserts both directions (`capture-fixtures.mjs:2587-2590`: DIAGNOSIS kept for `architecture.evidence`, stripped for `workflow.evidence`).
- `feedback_links` non-boolean: upstream `!== false` → true; port `FeedbackLinks` returns true whenever `TryGetValue<bool>` fails (`TemplateWriter.cs:30`) — same. Explicit `null` would differ (JS `null !== false` → on; port treats as absent → seam), but `feedback_links` is `"type": "boolean"` in all ten schemas and `SchemaValidator.cs:342` rejects non-True/False kinds, and `Render` always runs the load gates (`Archify.cs:103`), so it is unreachable.
- CRLF template: all block regexes use `\r?\n` and `Multiline` anchors after `\n`, which CRLF satisfies — no divergence. (Bare-CR/U+2028/U+2029 line endings in a *custom* template do diverge — see finding 1.)

## Q3 — the feedback seam

`TemplateWriter.FeedbackLinksWhenAbsent` (`TemplateWriter.cs:26`) is set to `true` only by `[ModuleInitializer]`s in the three test assemblies (`tests/*/UpstreamDefaults.cs`); grep confirms no `src/` file ever sets it, so CLI, MCP and library callers always see the production default `false`. Within Core.Tests, `FeedbackLinksDefaultTests` (UpstreamDefaults.cs:19-58) flips it to `false` in the constructor and restores in `Dispose`, inside `[CollectionDefinition(DisableParallelization = true)]` (line 13) — xUnit 2.9.3 (csproj) runs that collection exclusively, so no parallel test observes the flipped value. Assemblies run in separate test hosts under `dotnet test`, so there is no cross-assembly window either. The three pinning facts are real: absent → no `mailto:`/no `ARCHIFY:FEEDBACK` and equals explicit `false`; `true` → footer present; DIAGNOSIS-only-when-architecture-with-repository via a direct `Apply` call. VERIFIED.

## Q4 — outputs still covered by no fixture

The known list (autoRepair, repositoryReferences, codeAnalysisOffer, a successful `--repo-root` run, `inspect explainer`, export-svg) is in `red-list.md`/`red-cli.md`. From the red lists, the additional uncovered outputs are: acceptance of `--no-update-notice` on a successful deliver/finalize; the explainer's `@meta feedback_links` (waits for C12, per the assumption register); `chartFromData`'s fourth (quality) argument; `@answer span`; a comparison with repeated row labels; the `explainer/deliver-malformed-json` receipt shape; the four stale showcase drafts; pie fuzz rows 544/856. I found no others: `--layout-json` is fixtured for all ten types, `guide`/`demo`/`check`/provenance/browser-evidence/contact-sheet all have fixtures, and the 20 copied pages are byte-verified against a fresh Node render by the `examples` fixture (`capture-cli-fixtures.mjs:421-428`, `sameBytes` per golden — plan Task 4 Step 4 implemented).

## Q5 — the capture

- `taggedImport` (`capture-fixtures.mjs:1040-1066`): every anchor must occur exactly once (`split(anchor).length - 1 !== 1` throws) and every edited file must actually have been loaded (throws otherwise). Anchors are full function signatures; I verified each of the seven against `v3.3.5` by `git grep -c -F` — all exactly 1 in the expected file (`workflow-routing.mjs` ×5, `workflow-compiler.mjs`, `dataflow-labels.mjs`, `workflow-layout.mjs` ×2). Edits are keyed by basename but only `./` siblings of a `?tag` parent get the tag (`../shared/*` stays untagged), and the edited filenames are unique within their renderer directory, so no silent wrong-file edit is possible. A wrong-place-but-unique anchor is not detectable by the script, but the anchors are signatures, so this is theoretical.
- The `v335` group's `add()` (2455-2461) renders with Node and throws unless `reaches(html)` holds; legend rows additionally throw if `meta.legend.mode` changes nothing in the SVG (2491); checkout-ledger rows assert `data-change=` is drawn (2539). The 51 manifest rows' `card` values match the red list exactly (counted: C8 35, C3 9, C13 3, C5 2, C4 1, C7 1).
- Stale fixtures: none at this commit. The only `tests/` deletion in the whole range is `goldens/explainer/shorthand/workflow-branch-en.fixed.json`, explained by the wholesale `rmSync` of `goldens/explainer` before re-mint (capture-fixtures.mjs:2618) and by that golden now being parity. CLI groups are rm'd per group before re-mint (capture-cli-fixtures.mjs:68-70), and tests enumerate fixtures via manifests, not directory scans, so an unreferenced leftover would be inert anyway. Nothing is minted from v3.2.0 (no `v3.2.0`/`cd62d505` read left in `tools/` — comments only) or by hand (the two formerly hand-rendered pages, `grid-layout` and `web-app.no-profile`, are now minted at 716-717). Determinism (run-twice byte-identical, plan Step 5) I could not re-verify in review-only mode — ASSUMPTION; the one known nondeterministic recording (raw Node stack trace with CRLF in `explainer/render-front-matter`) is already noted in red-cli.

## Q6 — the folded sidecar-failure group

`capture-cli-fixtures.mjs:1567-1640` vs `git show master:tools/capture-sidecar-failure-fixtures.mjs`: the case list, args, files, setups and assertions are identical (diff is purely mechanical — the `sidecar()` wrapper adds `entries`/`preserved` recording and the same preserved/bytes/no-stack-trace checks the old `mint` did, plus `missingChrome` so no failure can reach a browser). The old script is deleted. `--only explainer` still works: `ONLY` accepts only `explainer` (line 65), the cleanup loop removes only that group, and the folded group sits inside `if (!ONLY)` (1570). VERIFIED.

## Q7 — the five hand-edited expectations (9fb5ac4)

- `ChartParityTests.cs`: `native-treeview` left `KnownDeviations` and the fact now asserts the redirect text equals the constant that the v3.3.5 golden is byte-for-byte; the row also runs in `Matches_node`. The two pie `lines` rows left `LineRemapRows` and are allowed in the enumeration check via the `parity` array (748-754) — the "every lines seed is a row or control" invariant is preserved, and the rows are now compared to Node byte-for-byte in `Matches_node` instead of via a remap. Not weakened.
- `ExplainerParityTests.cs`: `cr-only`/`line-separator-heading` and the three `patch/payload-*` entries left `KnownDeviations`; the deviation-pinning theories were deleted because `Matches_node` now compares those receipts to Node's goldens whole — strictly stronger (the deleted theory never asserted `evidence.reason`/`supportedFixes`, which red-explainer marked UNVERIFIED). The branch-lane test now loops only `workflow-branch-default`; `workflow-branch-en` is covered by its passing `Matches_node` row.
- `DispatchTests.cs:56`, `FinalizeCommandTests.cs` (33 outcomes + 8 golden paths), `RenderCommandTests.cs` (count 20, renamed) — literal updates with upstream lines cited; the `Examples_render_the_20_goldens` row stays red until C8 exactly as red-cli records. `ExplainerCommandTests` patch-message edit matches `v3.3.5:archify/explainer/patch.mjs:55`; the `inputPath` binding edit (red-cli edit 5) is deliberately deferred to C12 and the row is red at C12.

## Q8 — ten sampled red rows

| Row (red-raw.md) | Card | Can the card turn it green? |
|---|---|---|
| Cli `BrowserCommandTests.Commands_on_chromium_match_node` (15) | C11 (+C4 on web-app rows) | yes — viewer-gate metrics are C11; C4 precedes C11 in the chain |
| Cli `ValidateCommandTests.Validate_and_inspect_match_node` (80) | C9 33, C3/C4/C5/C6/C8/C11/C14 splits | yes — each row's differing field belongs to that card |
| Cli `FinalizeCommandTests.Argument_errors_match_node` (finalize-out-dir-missing-json) | C11 | yes — finalize argument receipts are C11 |
| Cli `RenderCommandTests.Examples_render_the_20_goldens` | C8 | yes — drilldown renders need change marks |
| Mcp `RenderTool_WritesHtmlAndReturnsVerbatimOutputPath` | C4 | yes — web-app font sizes |
| Mcp `SkillPackageTests` ×2 | C15 | yes — skill re-derivation is C15 |
| Core `ParityTests.V335_render_is_byte_identical_to_upstream` (49) | manifest: C8 35, C3 9, C13 3, C5 2, C4 1, C7 1 | yes — counts verified against `v335-manifest.json`; C13 rows need C4 which precedes C13 |
| Core `WorkflowModelTests` Create/Measure/Propose (92) | C6 | yes |
| Core `RepositoryEvidenceTests.Verify_matches_upstream` (5) | C2 | yes — red-list assigns `repository-evidence.mjs` to C2; C11 (which reads its evidence) follows C2 |
| Core `CliSeamTests.Layout_report_equals_validate_layout_json` (7) | C9 | yes |

No row is mapped to a card that cannot green it; multi-card rows are counted at the latest card and the chain order (C11 after C4/C6/C9, C12 after C3/C4/C6, C14 after C11) makes every dependency forward. red-cli's own two UNVERIFIED ownership doubts (finalize-out-dir-missing-json, deliver-malformed-json) are counted at C11/C12, late enough either way.

## Q9 — assumptions and their proofs

1. Notices block = upstream's four files byte-for-byte, no substitution seam → `SoftwareNoticesTests.Script_equals_upstreams_bytes` (SoftwareNoticesTests.cs:21-28) hashes `Script(Text(upstream files))` against the Node-captured `fixtures/js/software-notices.json` and asserts equality with the embedded `SoftwareNotices.Html`. Real, exercises the path. (Note: this means rendered pages carry upstream's NOTICE; the port's own lines live in the repo-root NOTICE, which the csproj packs into the packages — consistent with Apache-2.0 §4 at package level; per the register I report it only as an observation, not a finding.)
2. Feedback seam → `FeedbackLinksDefaultTests` + the three module initializers; production never sets it (grep). Real.
3. `--with-layout` accepted/ignored, `--no-update-notice` accepted with no effect → `Validate.cs:20-21`, `KnownOptions` in Deliver/Finalize; the refusal shapes are pinned by the `with-layout-*` argument fixtures (red at C9); positive acceptance of `--no-update-notice` on a successful run has no fixture — already listed in red-cli's capture concerns. Partially proven.
4. `fixes.mjs` decision 3 at the three v3.3.5 sites → anchors asserted unique in `run.mjs:26-28` and verified present exactly once at v3.3.5; consumed via the `.fixed` goldens in `ExplainerParityTests`. Real.
5. `repository-evidence.mjs` joins C2 → red-list rule + the 5 `RepositoryEvidenceTests` rows. Real as a work-list mapping.
6. autoRepair fixture left to C11 → listed in red-list "For the cards"; no test today, by design.

## Findings

**Finding 1 — ACCEPTED-RISK — `TemplateWriter.cs:14-17` (regexes `FeedbackSectionRe`, `DiagnosisSectionRe`, `SubtitleSlotRe`).** .NET `RegexOptions.Multiline` anchors `^` only after `\n`; JS's `m` flag also anchors after `\r`, U+2028 and U+2029. Input: a *custom* template passed to the public `TemplateWriter.Apply` in which an `ARCHIFY:FEEDBACK/DIAGNOSIS` marker line (or the subtitle line) is preceded by a bare `\r`/U+2028/U+2029 — Node strips (or rewrites) the block, the port keeps it with its markers. CRLF templates are fine (`\r?\n` plus `^` after the `\n`), and the bundled template is LF-only, so only library callers with exotic custom templates can hit this. The code comment already scopes it. Fix if ever needed: a custom `^` matcher or normalizing line endings before the block regexes. VERIFIED (regex semantics; both engines require a literal `\n` at the marker's end, so the divergence is only at the leading `^`).

No BLOCKING and no SHOULD-FIX: the template pipeline order matches upstream operation-for-operation, the seam is isolated and pinned, the CLI/Doctor/Examples lists match v3.3.5 sources line-for-line, the capture anchors are unique at the tag and every fixture row asserts its branch, the folded sidecar group is case-identical, the hand edits keep their proofs, and every sampled red row maps to a card that can turn it green.

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 1
exit code 0, 10.6 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-2-implementation-out-20261215-010519
