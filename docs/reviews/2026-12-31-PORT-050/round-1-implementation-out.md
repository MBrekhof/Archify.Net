### Findings

#### 1. `v350-all-*` return-link check always passes because `template.html` contains `"overview"`
- **severity:** SHOULD-FIX
- **file and line:** [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L3038-L3041)
- **concrete case:** To confirm `meta.return` rendered on the ten `v350-all-*` evidence goldens (whose `meta.return.href` is `https://example.com/docs/overview` or `../overview.html#services`), line 3038 checks `html.includes('overview')`. Every rendered page already contains `overview` in `upstream/assets/template.html` (`class="overview-map-close" id="overview-map-close"`, e.g. [v350-all-workflow-rendered.html](file:///C:/Projects/Archify.Net/tests/goldens/v350-all-workflow-rendered.html#L779)), so the check passes even if `meta.return` is dropped. (All ten minted `v350-all-*` pages currently do contain `id="btn-return"`, and `v350-all-timeline-rendered.html` also emits `data-node-detail="`, making the `type === 'timeline'` exemption on line 3039 unnecessary; relationship `citations` (`store.js`) are not checked either.)
- **fix:** Check `html.includes('id="btn-return"') && html.includes('data-return-href=')`, remove the `type === 'timeline'` exemption on `data-node-detail="`, and check `html.includes('store.js')` when `V350_RELATIONS[type]` is set.
- **VERIFIED**

#### 2. `explainer-seeds/run.mjs` still catches non-`replaceOnce` harness and setup throws as `{ thrown }` goldens
- **severity:** SHOULD-FIX
- **file and line:** [run.mjs](file:///C:/Projects/Archify.Net/tools/explainer-seeds/run.mjs#L256-L293)
- **concrete case:** Commit `234eedc` changed `replaceOnce` (`:33`) and `deliver`'s draft-mismatch guard (`:177`) to `process.exit(1)` so stale edits cannot be minted as `{ thrown }` goldens. However, the `try` block at `:259-290` still wraps setup and harness guards that throw `Error`:
  - `deliver()` (`:179`): if upstream `archify deliver explainer` fails, `execFileSync` throws and gets minted as `{ "thrown": { "name": "Error", "message": "Command failed: ..." } }`;
  - `renderDraft()` (`:272-274`): if preparing/rendering a `page:` fixture fails before `checkExplainerHtml` or `preparePanelPatch` runs, that setup failure is minted as the golden for `seed.call`;
  - harness guards in `fn()` (`:52`), `resign()` (`:140`), `checkFixture()` (`:154`), `readPrepared()` (`:184`), `seed.repo` (`:268`), and `seed.parsed` (`:278`) all still throw inside the `try`.
  (Auditing all 265 current `thrown` goldens under `tests/goldens/explainer/` confirmed none currently holds a harness/setup error.)
- **fix:** Run setup (`fn`, `seed.repo`, `renderDraft`, `seed.parsed`, `readPrepared` preparation, `deliver`) outside the `try`, or throw a dedicated `HarnessError` that the `catch` block rethrows/exits on.
- **VERIFIED**

#### 3. Windows backslash `src\\router.js` baked into `check.json` and minted explainer goldens
- **severity:** SHOULD-FIX
- **file and line:** [check.json](file:///C:/Projects/Archify.Net/tools/explainer-seeds/check.json#L909-L911), [code-repo.html](file:///C:/Projects/Archify.Net/tests/goldens/explainer/pages/code-repo.html), upstream [render.mjs](file:///C:/projects/archify/archify/explainer/render.mjs#L306-L324)
- **concrete case:** At v3.5.0, upstream's `portableBundle` runs OS `path.relative` over every `dependencies` entry—including `kind: "repository"` entries whose paths are Git repo-relative POSIX paths (`src/router.js`). On Windows this turns `"path":"src/router.js"` into `"path":"src\\router.js"` in the minted explainer pages (and `tools/explainer-seeds/check.json:910` hardcodes `"path":"src\\\\router.js"` in its `resign` replacement). On Linux or macOS, `run.mjs` mints `"src/router.js"` instead and immediately aborts at `check.json:910` (`replaceOnce` fails). Note that [red-list.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/red-list.md#L11) flags this for PORT-066 to decide whether the port fixes upstream's bug; if PORT-066 fixes it, `check.json:910` and the affected goldens will need a fixed-oracle edit.
- **fix:** Either add a `FIXES` entry in [fixes.mjs](file:///C:/Projects/Archify.Net/tools/explainer-seeds/fixes.mjs) (decided in PORT-066/PORT-067) so `kind === 'repository'` keeps POSIX slashes, or make `check.json:910` / `run.mjs` independent of host path separators if Windows-only minting is not intended.
- **VERIFIED**

#### 4. Missing valid sequence self-message seed, and three moved v3.3.5 seeds lost their target branches
- **severity:** SHOULD-FIX
- **file and line:** [C5.json (v350)](file:///C:/Projects/Archify.Net/tools/v350-seeds/C5.json#L1-L518), [C5.json (v335)](file:///C:/Projects/Archify.Net/tools/v335-seeds/C5.json#L1752-L1760), [C7.json (v335)](file:///C:/Projects/Archify.Net/tools/v335-seeds/C7.json#L910-L915), [C7.json (v335):1814-1820](file:///C:/Projects/Archify.Net/tools/v335-seeds/C7.json#L1814-L1820)
- **concrete case:**
  1. Plan Task 5 Step 1 asks for `a sequence self-message`. All 9 seeds in `tools/v350-seeds/C5.json` have `fails: true`, and none of `upstream/examples/*.sequence.json` or `tests/fixtures/diagrams/*.sequence.json` contains a rendering self-message (all four inputs with `from === to` fail with diagnostics: `self-message`, `v350-1852b3`, `v350-23fe49`, `v350-6d27dc`). PORT-054 therefore has no SVG golden verifying drawn self-message geometry, loop routing, or label placement.
  2. Three v3.3.5 seeds moved between failing and rendering in commit `234eedc` no longer reach their named branches:
     - `v335-seeds/C5.json` `simplify-accepted` (moved to valid, `reach: "data-edge-from="`): [class-erd-router.json](file:///C:/Projects/Archify.Net/tests/fixtures/js/class-erd-router.json) records **0** `acceptSimplification` or `simplifyFinishedRoutes` calls for it;
     - `v335-seeds/C7.json` `spread-rejected-verifier` (moved to valid, `reach: "data-node-id="`): [dataflow-model.json](file:///C:/Projects/Archify.Net/tests/fixtures/js/dataflow-model.json) records both compiles succeeding, so the verifier never rejects spread rows;
     - `v335-seeds/C7.json` `compact-second-pass` (moved to `fails: true`, `composition/proper-crossing`): `dataflow-model.json` shows `compact0` with `0` options and never reaches `compact1` (partially mitigated because `first-draft.joint-label-routing.dataflow.json` still hits `compact1`).
- **fix:** Add a valid rendering sequence self-message seed to `tools/v350-seeds/C5.json` (with a `reach` asserting the self-call `<path>`), and either find v3.5.0 replacements for `simplify-accepted` and `spread-rejected-verifier` or record those branches under "Not covered" in [README.md](file:///C:/Projects/Archify.Net/tools/v350-seeds/README.md).
- **VERIFIED**

#### 5. Hand-written assertion in `DispatchTests.cs:54` was not updated for v3.5.0 `UsageEdit.Edited`
- **severity:** SHOULD-FIX
- **file and line:** [DispatchTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/DispatchTests.cs#L50-L56), [CliTestHost.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/CliTestHost.cs#L190-L212)
- **concrete case:** `DispatchTests.Usage_edit_is_upstreams_usage_minus_out_commands_plus_install_browser` asserts at line 54:
  `Assert.EndsWith("waterfall, explainer\n\nExplainer writing checks (validate, deliver, finalize, patch):\n  --writing warn|strict|off (default: warn)\n", UsageEdit.Edited);`
  In v3.5.0 (`tests/fixtures/cli/help/help.json`), `UsageEdit.Edited` keeps two lines between `waterfall, explainer` and `Explainer writing checks`:
  `  Use inspect architecture <input.json> to inspect an existing layout.`
  `  For layout JSON outside architecture, use validate <native-type> <input.json> --layout-json.`
  Line 54 was masked in Task 6 only because line 51 (`Assert.Equal(Cli.Usage(), UsageEdit.Edited)`) fails first, and will still fail after PORT-065 updates `Cli.Usage()`.
- **fix:** Update line 54 in [DispatchTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/DispatchTests.cs#L54) to include those two lines in the expected suffix.
- **VERIFIED**

#### 6. `red-list.md` assigns architecture grid/auto goldens to C7 and a cross-type validation test to C8
- **severity:** SHOULD-FIX
- **file and line:** [red-list.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/red-list.md#L75), [L84](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/red-list.md#L84), [L93](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/red-list.md#L93); [ParityTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ParityTests.cs#L17-L20), [L552-L561](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ParityTests.cs#L552-L561), [L765-L777](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ParityTests.cs#L765-L777)
- **concrete case:**
  - Under **C7 = PORT-056 (architecture router)**, `red-list.md:75` counts all 10 architecture rows of `ParityTests.Render_is_byte_identical_to_upstream`, even though `deployment-grid` and `web-app-grid` require **C8** (adaptive grid) and `deployment-auto` and `web-app-auto` require **C10** (`auto` at showcase).
  - Under **C7**, `red-list.md:84` lists `ParityTests.Grid_layout_is_byte_identical_to_upstream`, whose input [grid-layout.architecture.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/grid-layout.architecture.json#L8) uses `"layout": { "mode": "grid", "cols": 3 }` and belongs to **C8** (where its `ArchitectureRouterTests` row is already listed at `red-list.md:91`).
  - Under **C8**, `red-list.md:93` lists `ParityTests.Validate_passes_every_architecture_target_and_fails_bad_input`, which actually iterates every diagram type in `ParityTests.Targets()` (`ParityTests.cs:765-777`) and cannot stay green until C4–C15 all pass validation.
- **fix:** Move `deployment-grid`, `web-app-grid`, and `Grid_layout_is_byte_identical_to_upstream` to C8; move `deployment-auto` and `web-app-auto` to C10; annotate `Validate_passes_every_architecture_target_and_fails_bad_input` as spanning all `Targets()` types (turning green once the last renderer card lands).
- **VERIFIED**

#### 7. Capture scripts and fixtures remain Windows-only and pin Playwright headless shell revision `1243`
- **severity:** ACCEPTED-RISK
- **file and line:** [capture-cli-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-cli-fixtures.mjs#L54), [capture-c14.mjs](file:///C:/Projects/Archify.Net/tools/v335-seeds/capture-c14.mjs#L22), [prep-markdown-full.json](file:///C:/Projects/Archify.Net/tests/goldens/explainer/prepare/prep-markdown-full.json)
- **concrete case:** Beyond Finding 3, CLI fixtures and explainer `prepare`/`patch` goldens embed Windows separators (`<WORK>\\...`, `<DIR>\\images\\tiny.png`), and `capture-cli-fixtures.mjs:54` hardcodes `%LOCALAPPDATA%\ms-playwright\chromium_headless_shell-1243\chrome-headless-shell-win64\chrome-headless-shell.exe` (will fail on non-Windows or after a Playwright browser bump). Also `tools/v335-seeds/capture-c14.mjs:22` sets `ARCHIFY_CHROME` without calling `findChrome()` to assert no browser is found (unlike the other three scripts).
- **fix:** Keep as accepted risk on the Windows capture host; optionally add the `findChrome()` startup assertion to `capture-c14.mjs` and discover the Playwright shell revision from `.playwright/package/browsers.json`.
- **VERIFIED**

---

### Answers to Questions 1–8

1. **PORT-049 round-1 findings concerning C1:**
   - **Finding 1 (C4 `balancedLeafStacks` seed):** **FIXED** — [C4.json](file:///C:/Projects/Archify.Net/tools/v350-seeds/C4.json) adds `balanced-stack` and `balanced-stack-long`; `ParityTests.V335_svg_is_byte_identical_to_upstream` runs the real `ArchifyNet.Render` and byte-compares the SVG (branch coverage measured at pick time per Task 5 Ruling; `reach` is `data-edge-from=`).
   - **Finding 3 (C14 workflow retry seeds):** **FIXED** — [C14.json](file:///C:/Projects/Archify.Net/tools/v350-seeds/C14.json) adds `retry-channels`, `retry-channels-fails`, `retry-rescue-fails`; missing succeeding default-path `rescue` is documented in [README.md](file:///C:/Projects/Archify.Net/tools/v350-seeds/README.md#L21-L22).
   - **Finding 4 (C13 dataflow `withStageSpace` seeds):** **FIXED** — [C13.json](file:///C:/Projects/Archify.Net/tools/v350-seeds/C13.json) adds `stage-space-48` and `stage-space-80`.
   - **Finding 5 (`SoftwareNoticesTests` vs Task 1 Step 5):** **FIXED** — [progress.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/progress.md#L4) deferred `Script_equals_upstreams_bytes` until Task 5 re-minted `tests/fixtures/js/software-notices.json`. Test [SoftwareNoticesTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/SoftwareNoticesTests.cs#L16-L25) is real and checks byte length + SHA-256 against the minted fixture.
   - **Finding 7 (Decision 8 Edge fallback & hiding Chrome across capture scripts):** **FIXED** — `ARCHIFY_CHROME` is set to a nonexistent path and asserted via `findChrome()` in [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L24-L25), [capture-cli-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-cli-fixtures.mjs#L49-L50), and [run.mjs](file:///C:/Projects/Archify.Net/tools/explainer-seeds/run.mjs#L23-L24), and set in [capture-c14.mjs](file:///C:/Projects/Archify.Net/tools/v335-seeds/capture-c14.mjs#L22).
   - **Finding 8 (`examples/locales/` pruning & `recipes/scenarios.json`):** **FIXED** — `8d7567b` deleted `upstream/examples/locales/fr.partial.json`, moved `ja.json` to `upstream/locales/`, and updated `de`/`fr`/`it`/`pt`; `42dc09d` re-minted `upstream/recipes/scenarios.json`, verified by `CliSeamTests.Examples_and_recipes_are_embedded` ([CliSeamTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/CliSeamTests.cs#L115)).
   - **Finding 9 (Task 2 `Archify.cs` passing `meta.return`):** **FIXED** — [Archify.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Archify.cs#L90) passes `DiagramLoader.ReturnLinkOf(meta)` and [DiagramLoader.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/DiagramLoader.cs#L128) calls `ValidateReturnLink`. [ReturnLinkTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ReturnLinkTests.cs#L1-L65) is real and runs end-to-end through `ArchifyNet.Render`.
   - **Finding 10 (`--ir` Code Analysis replay/serve tests mapped to C20):** **FIXED** — [red-list.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/red-list.md#L208-L212) assigns all 10 `--ir` rows to `C20 = PORT-069`.
   - **Finding 12 (Five missing Task 5 seeds):** **FIXED** — `guide --draft` in [capture-cli-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-cli-fixtures.mjs#L398-L406), `finalize-hints.json` via `compactFinalizeReceipt` in [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L3362-L3402), `balancedLeafStacks` in `C4.json`, `withStageSpace` in `C13.json`, and chart seeds in `tools/chart-seeds/` + `tools/explainer-seeds/`. (Only valid sequence self-message is still missing — Finding 4.)
   - **Finding 14 (Browser tests skipped in C1):** **OBSOLETE** for C1 (accepted in Global Constraints; run in C16/C18).

2. **The ported part (`src/`):** Verified equal to upstream v3.5.0 on all ordinary inputs:
   - [TemplateWriter.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/TemplateWriter.cs) matches `utils.mjs:237-271` (section validation, removal when null, `{{i18n:viewer.common.close}}` before `LocalizeTemplate`, literal HTML-escaped `Href`/`Label` after `LocalizeTemplate`).
   - [DiagramLoader.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/DiagramLoader.cs#L118-L227) matches `cli.mjs:58-66` gate order and `diagram-semantics.mjs:123-161` (`ValidateReturnLink` + `ReturnLinkOf`, with the 5 non-ASCII `IdnMapping` edge cases already documented in [Archify.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Archify.cs#L54)).
   - [Archify.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Archify.cs#L90) matches `cli.mjs:270`.
   - [RepositoryLocation.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/RepositoryLocation.cs#L107-L114) and [ExplainerInline.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Explainer/ExplainerInline.cs#L53-L55) are a pure extraction of the existing `CredentialFreeHttpUrl` authority parser; `ReferenceFor` still requires `^[Hh][Tt][Tt][Pp][Ss]?://`.
   - [Doctor.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/Commands/Doctor.cs#L31) adds `ja` and `pt-BR` in `locales/manifest.json` order; [I18n.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/I18n.cs) already reads `locales/manifest.json` dynamically and matches v3.5.0 `i18n.mjs` semantics.

3. **Capture tools:** See **Findings 1 and 2**. The fault-capture loops in [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L2113-L2292) now throw instead of warning if a fault input unexpectedly renders; `erd-routing.mjs`, `dataflow-compiler.mjs`, and `capture-gate-scripts.mjs` anchors match v3.5.0 uniquely; `capture-c14.mjs` verifies failure, determinism, and `reach`.

4. **Machine dependence:** See **Findings 3 and 7**. Verified clean across all 2,102 changed fixture/golden files: 0 CRLF files, 0 user-folder leaks, 0 Chrome version strings, 0 wall-clock dates (`2026-12-31`), git config scrubbed, and double-mint in two different folders proved folder independence on Windows (`6,860` files equal).

5. **Old seeds (`234eedc`) and dropped fault inputs:**
   - Dropped fault replacements verified: `too-wide` → `v350-seeds/C6.json` `812d13` (`lifecycle/too-wide`); `label-unplaced` → `v350-seeds/C6.json` `115198` (`lifecycle/label-unplaced`); `marker-capacity` → `v350-seeds/C12.json` `4c8f62` (`layout/marker-capacity`); `t4-retry-feedback` → moved to `v350-seeds/C14.json` (valid).
   - Verified preserved: `C3.json` `compact-spine` still renders with 40px spine gaps (`compactSpine` runs); `C6.json` caption seeds still emit `workflow/group-caption-obscured` warnings; `C14-workflow.json` `card-sublabel` still emits `optional-card-backed-sublabel`; the 14 `C4.json` reach updates reflect only v3.5.0's corner-radius (8→12) and card-alignment changes.
   - Coverage losses found: see **Finding 4**.

6. **Hand-written expectations:** See **Finding 5** (`DispatchTests.cs:54`). All other edited expectations were verified accurate for v3.5.0 and plan decisions: `UsageEdit` in [CliTestHost.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/CliTestHost.cs#L175-L212) (Decisions 3, 4, 5, 9), `ValidateCommandTests.cs:106` (SHA-256 `404f5f538c23...` matches `upstream/examples/agent-tool-call.workflow.json`), `DoctorCommandTests.cs:41` (`65`), `CliSeamTests.cs:113` (`39`), `FinalizeCommandTests.cs:208-226` (`38`), `ExplainerCommandTests.cs:61-65,192`, `ExplainerParityTests.cs:491`, `I18nTests.cs:7`, and `ParityTests.cs`.

7. **Red list:** See **Finding 6**. Other group assignments checked out (`tool-approval.workflow.json` uses explicit `col`, not `layout.mode: auto`, so C14 is right; C9 vs C10 `V335_svg` splits match standard/default vs showcase `auto`; C20 owns the 10 `--ir` Code Analysis rows).

8. **Assumptions this change depends on:**

| Assumption | Proof / check |
|---|---|
| `v350-seeds` still reach the renderer functions recorded in `source` | Measured once via V8 coverage at pick time ([progress.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/progress.md#L13)); **none exists** in `capture-fixtures.mjs` (`reach` is `data-edge-from=`/`data-node-id=`). |
| `v350-all-*` exercises `meta.return`, `tone`, relationship `citations`, presets, locales | **Partial / none for `meta.return` & `citations`**: `html.includes('overview')` is vacuous (Finding 1); `tone` and `citations` have no capture assertion (verified manually in goldens). |
| No `explainer-seeds` golden recorded a setup/harness error | Checked manually during review; **none exists** in `run.mjs` outside `replaceOnce` and `deliver` draft match (Finding 2). |
| Minted fixtures are machine-independent | Proved for folder path & determinism on one Windows host by the two-folder capture (`6,860` files equal, [progress.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/progress.md#L17)); **disproved** cross-OS by `src\\router.js` (Finding 3) and Windows path/Chrome pinning (Finding 7). |
| `DiagramLoader.ValidateReturnLink` rejects the same schema-valid `href`s as `new URL(href, 'https://archify.invalid/')` | Proved for `https://example.com:65536/` and `http://[::1/` by [ReturnLinkTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ReturnLinkTests.cs#L45-L57) and for `Authority` by `RepositoryLocationTests`; the 5 non-ASCII `IdnMapping` edge cases remain a documented deviation ([Archify.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Archify.cs#L54)). |
| `ARCHIFY_CHROME` prevents browser launch in all capture renders | Asserted via `findChrome()` in `capture-fixtures.mjs`, `capture-cli-fixtures.mjs`, and `run.mjs`; **none exists** in `capture-c14.mjs` (Finding 7). |
| `finalize-hints.json` (`compactFinalizeReceipt` unit oracle) matches CLI `finalize` behavior | Verified for the function itself by [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L3362-L3402); **none exists** for the full browser-run path until PORT-065 ([progress.md](file:///C:/Projects/Archify.Net/.superpowers/sdd/2026-12-31-port049/progress.md#L15)). |
| Updated `metrics.js` / `measure-public-html.js` contract drift is deferred safely | **None exists** yet — Browser-category tests were skipped in C1 and deferred to C16/C18. |

BLOCKING: 0, SHOULD-FIX: 6, ACCEPTED-RISK: 1

