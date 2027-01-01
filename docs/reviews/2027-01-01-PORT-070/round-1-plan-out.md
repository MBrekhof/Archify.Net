### Findings

1. **BLOCKING** — [2027-01-01-port070-close-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port070-close-350.md#L30-L38) vs [SkillPackageTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Mcp.Tests/SkillPackageTests.cs#L32) and [SkillPackageTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Mcp.Tests/SkillPackageTests.cs#L108-L115) — `VERIFIED`
   Two existing assertions in `SkillPackageTests.cs` conflict with Task 2 and will stay or turn red unless updated:
   - `ForbiddenStrings` (`SkillPackageTests.cs:32`) still bans `"codeAnalysisOffer"` (left over from PORT-033 before PORT-037 ported `codeAnalysisOffer` in [Finalize.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/Finalize/Finalize.cs#L909)). Task 2's Step 4 row keeps the Code Analysis offer from upstream [SKILL.md](file:///C:/projects/archify/archify/SKILL.md#L136) (which names `codeAnalysisOffer`), while Task 2 item 6 only adds to `ForbiddenStrings` without removing `"codeAnalysisOffer"`.
   - `SkillMarkdown_CarriesTheExplainerModeRulesAndThePortsDifferences` (`SkillPackageTests.cs:109`) asserts the literal string `"[archify explainer: always-on]"` in `SKILL.md`. Upstream v3.5.0 [SKILL.md](file:///C:/projects/archify/archify/SKILL.md#L54-L56) no longer contains that literal tag (it moved to [explainer-authoring.md](file:///C:/projects/archify/archify/references/explainer-authoring.md#L27)). Re-deriving `SKILL.md` from upstream v3.5.0 without either keeping that literal tag in `SKILL.md` or updating the test breaks the test.

2. **BLOCKING** — [2027-01-01-port070-close-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port070-close-350.md#L23-L35) vs upstream [SKILL.md](file:///C:/projects/archify/archify/SKILL.md#L24) — `VERIFIED`
   Task 2's adaptation table omits four statements in upstream v3.5.0 `SKILL.md` that are false for the port:
   - Opening (`SKILL.md:24`): `"Compact build infers it from those fields."` — the port has no `build` command or compact-patch compiler ([Cli.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/Cli.cs#L10-L35)).
   - Delivery (`SKILL.md:236-237`): `"For an explicitly requested immediate preview or active desktop loop, see [Optional opening](references/delivery-contract.md#optional-opening)."` — `deliver --open` always reports `status: "unsupported"` ([deviations.md](file:///C:/Projects/Archify.Net/docs/deviations.md#L83)) and `preview` ("active desktop loop") is not ported ([deviations.md](file:///C:/Projects/Archify.Net/docs/deviations.md#L58)).
   - Output (`SKILL.md:283-284`): `"For a README diagram, lead with a link to the requested artifact (the exported SVG by default)."` — contradicts both the port (no `export-svg`) and Task 2's own `Delivery` row (which links the HTML).
   - Output (`SKILL.md:298,306`): `"Keep the required update notice under Update awareness."` and `"Put any update notice before it."` — the port has no update check, emits no `update` receipt field, and Task 2 deletes `## Update awareness`, leaving a dangling reference.

3. **SHOULD-FIX** — [2027-01-01-port070-close-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port070-close-350.md#L28) vs [DraftGuide.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/DraftGuide.cs#L192) and [SKILL.md](file:///C:/Projects/Archify.Net/skill/archify/SKILL.md#L140) — `VERIFIED`
   Task 2 Step 2 sends agents to `archify guide --draft <type>` and `archify_get_template` (`detail: "full"`), while the card makes no C# changes (and [GuideCommandTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/GuideCommandTests.cs#L12) pins `guide --draft` byte-for-byte to Node fixtures). Because `DraftGuide.FirstDraft` (`DraftGuide.cs:192`) prints `"For compact patches follow the evidence book and run build. The session supplies repository, output and quality."` and `DraftGuide.For` (`DraftGuide.cs:54-83`) embeds `authoring-defaults.md` verbatim (mentioning `compact build`, `Compact graphs`, `Inventory patches`, `inspect` text budgets, `brand-marks.md`, and `ARCHIFY_CLASS_REPLAY`), `SKILL.md` needs an explicit note (in Step 2 or `## Archify.Net differences`) telling agents to ignore those unported lines in `guide --draft` / `archify_get_template` output. Also drop the now-contradictory v3.3.5 sentence in `## Archify.Net differences` (`SKILL.md:140`: `"archify_get_template serves clients without this skill; with it, use the Type router."`).

4. **SHOULD-FIX** — [2027-01-01-port070-close-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port070-close-350.md#L34) vs [authoring-defaults.md](file:///C:/projects/archify/archify/references/authoring-defaults.md#L176), [authoring-contract.md](file:///C:/projects/archify/archify/references/authoring-contract.md#L503), [ClassRenderer.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Class/ClassRenderer.cs#L2209) — `VERIFIED`
   Task 2's `Archify.Net differences` row names new unported commands and broken links, but misses non-command traps in the copied references:
   - `ARCHIFY_CLASS_REPLAY` (`authoring-defaults.md:176`, `authoring-contract.md:503`) is not ported (PORT-049 decision 7), yet `ClassRenderer.cs:2209` still emits `report["replay"]` in `--layout-json`. An agent following the reference will set `ARCHIFY_CLASS_REPLAY` expecting replay spacing; the CLI reads no `ARCHIFY_*` environment variables at all (`ARCHIFY_QUALITY_PROFILE`, `ARCHIFY_CHROME`, `ARCHIFY_CLASS_REPLAY`).
   - Unported receipt fields/APIs/options in the copied references (`updateNotice`, `briefCoverage`, `story attach` / `Archify.story.exportVideo(...)`, `code-analysis` `--pr`/`--base`/`--head` refused with `cli/not-ported`, `task --base-root`, and atomic-output fields such as `output/target-hardlinked`, `delivery/provenance-hardlink-unsupported`, `committed-with-warning`/`publication`, `recoveryDirectory`/`recoveryFiles`) should be summarized clearly under `Archify.Net differences` (extending the existing bullets).

5. **SHOULD-FIX** — [2027-01-01-port070-close-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port070-close-350.md#L48-L54) vs [deviations.md](file:///C:/Projects/Archify.Net/docs/deviations.md#L7), [status.md](file:///C:/Projects/Archify.Net/docs/status.md#L5), [README.md](file:///C:/Projects/Archify.Net/README.md#L191-L192), [tools/chart-seeds/README.md](file:///C:/Projects/Archify.Net/tools/chart-seeds/README.md#L4), [tools/explainer-seeds/README.md](file:///C:/Projects/Archify.Net/tools/explainer-seeds/README.md#L69) — `VERIFIED`
   Task 4 will leave wrong statements in documents unless expanded slightly:
   - `tools/chart-seeds/README.md:4` (`upstream archify 3.3.5`) and `tools/explainer-seeds/README.md:69,143` (`v3.3.5:docs/cases/explainer/...`, `the five v3.3.5 case drafts` — `tools/explainer-seeds/run.mjs:8` already pins `v3.5.0`) are omitted from Task 4.
   - `docs/deviations.md:7` still says `skill/archify/SKILL.md` is re-derived from the `3.3.5` skill (`PORT-033`); `docs/deviations.md:58` lists only the pre-3.5.0 unported CLI commands; `docs/deviations.md:488-490` still says upstream's `codeAnalysisOffer` scans seven languages (v3.5.0 added Kotlin in `defaults.json`); `docs/deviations.md:460-470` does not mention that the suppressed feedback section now also contains the `archify.si` brand link; and `docs/deviations.md:501-530` (`UPSTREAM-022`..`026`, all found on v3.5.0) should move under `## Re-pin to v3.5.0`.
   - `docs/status.md` needs its top summary line (`status.md:5`, still `8739 tests`) and skill/showcase status lines (`status.md:70,135,141`) updated alongside the new re-pin section; `README.md:191-192` still links `https://tt-a1i.github.io/archify/cases/explainer/` as upstream's live copies of the four pages even though Task 3 notes upstream deleted three of those rendered HTML pages.

---

### Answers

#### 1. Upstream `archify/SKILL.md` statements false for the port and missing from Task 2's table

Going section by section through [C:/projects/archify/archify/SKILL.md](file:///C:/projects/archify/archify/SKILL.md):

- **Front matter (L1–14):** Covered by Task 2 table (`guided video`, `Code Analysis`, `version`).
- **`# Archify` opening (L16–26):** **Missing from table.** L24 says `"Compact build infers it from those fields."` — false for the port (no `build` command).
- **`## Choose the artifact` & `### Explainer pages` (L28–61):** Covered by Task 2 table (Story and PR diagrams removed). Note that upstream dropped the literal `[archify explainer: always-on]` tag at L54–56, which collides with `SkillPackageTests.cs:109` (Finding 1).
- **`## Working directory` (L63–75):** Covered by Task 2 table.
- **`## Repository diagrams` (L77–94):** Covered by Task 2 table.
- **`## Existing candidate handoff` (L96–103):** Holds for the port (`--candidate-sha256` is supported in CLI and `archify_finalize`).
- **`## Native diagram authoring` (L105–148):** Covered by Task 2 table (Step 2 and Step 4), except `SkillPackageTests.cs:32` still bans `"codeAnalysisOffer"` (Finding 1) and `guide --draft` output itself mentions `build` (Question 3 / Finding 3).
- **`## Update awareness` (L150–156):** Covered by Task 2 table (omitted).
- **`## Type router` (L158–179) & `## Mermaid input` (L181–189):** Hold for the port once Task 2.1 copies the new examples (`web-app-grid`, `deployment-grid`, `tool-approval`) and CLI spelling is substituted.
- **`## Delivery` (L191–237):** **Partially missing from table.** L236–237 says `"For an explicitly requested immediate preview or active desktop loop, see [Optional opening](references/delivery-contract.md#optional-opening)."` — false for the port (`deliver --open` is unsupported and `preview` is not ported). Everything else in `Delivery` holds (`visualReviewRecommendation.signals.resolvedCrossovers`, `affectedRoutes`, `layoutReviewRecommendation.action: "inspect-sequence-width"`, `visual-check`, `deliver`/`check`/`browser-check`).
- **`## Code Analysis` (L239–256):** Covered by Task 2 table (replaced by port's own section).
- **`## Optional viewer capabilities` (L258–265):** Holds for the port (the Viewer is embedded verbatim from upstream v3.5.0).
- **`## Setup and fallback` (L267–276):** Covered by Task 2 table (`doctor` and `demo` exist; no `assets/template.html`).
- **`## Output` (L278–308):** **Missing from table.**
  - L283–284: `"For a README diagram, lead with a link to the requested artifact (the exported SVG by default)."` — false (no `export-svg`; contradicts Task 2's `Delivery` row).
  - L298 & L306: `"Keep the required update notice under Update awareness."` and `"Put any update notice before it."` — false (no update check, no `## Update awareness` section).

#### 2. Commands, options, env vars, links, and receipt fields in the copied references that the port does not have

- **[delivery-contract.md](file:///C:/projects/archify/archify/references/delivery-contract.md):**
  - Commands/scripts: `compare` (L227, L375–399), `preview` / `preview --no-open` (L227, L572–594), `migrate workflow ... --to-schema 2 --output ...` (L307–309), `bin/recover-output.mjs` (L238), `bin/export-svg.mjs` (L606).
  - Options/env vars: `deliver --open` (reports `status: "unsupported"`, never opens; L559–568), `deliver`/`finalize --no-update-notice` (accepted as a no-op), `ARCHIFY_CHROME` (L409, L425, L607) and Edge/system-Chrome discovery + Windows de-elevation / macOS Seatbelt Chrome notes (L409–456; port uses pinned Playwright Chromium via `archify install-browser`).
  - Links not in `skill/archify`: `update-awareness.md` (L108), `../modules/code-analysis/docs/USAGE.md#agent-entry-and-investigation` (L368).
  - Receipt fields/diagnostics: `update` / `updateNotice` (L108), `output/target-hardlinked` & `delivery/provenance-hardlink-unsupported` (L229, L264), `committed-with-warning` / `viewer/evidence-cleanup-incomplete` / `publication` recovery (L501), `delta/commit-rollback-failed` / `recoveryDirectory` / `recoveryFiles` (L384–387), `codeAnalysisOffer.dependencies: "missing"` (always `"installed"` in the port; L330–363), and `--language` on `start.argv` (port's offer applies to C# only; L366–367).
- **[repository-authoring.md](file:///C:/projects/archify/archify/references/repository-authoring.md):**
  - Commands/options: `draft` (`--repo-root`, `--brief`, `--scope`, `--entry`, `--terms`, `--session`, `--expand`, `--offset`; L10, L13, L55), `build` (`--session`, `--patch`; L14, L17–57).
  - Links not in `skill/archify`: `repository-manual.md` (L15) and `repository-manual.md#answer-with-named-fields` (L57).
  - Receipt fields: `briefCoverage` (L46, emitted only by unported `build`).
- **[authoring-defaults.md](file:///C:/projects/archify/archify/references/authoring-defaults.md):**
  - Commands/modes: `compact build` (L28), `Compact graphs` / `Inventory patches` (L14, L16, L130), `inspect` text budgets (L19; port has only `inspect architecture <input.json>`, not `inspect --question`).
  - Env vars: `ARCHIFY_CLASS_REPLAY` (L176; ignored by the port even though `validate class --layout-json` emits `replay`).
  - Links not in `skill/archify`: `brand-marks.md` (L92), `../renderers/workflow/README.md#vertical-workflows` & `#layout-contracts` (L124), `../renderers/lifecycle/README.md#layout` (L164).
- **[viewer-runtime.md](file:///C:/projects/archify/archify/references/viewer-runtime.md):**
  - Commands/APIs: `story attach` (L75), `Archify.story.exportVideo({start, seconds})` (L78), `export-excalidraw` CLI (`export-excalidraw <type> ...` / `export-excalidraw <artifact.html> ...`, L88–89; the Viewer's in-page **Export → Excalidraw** menu *does* exist in `upstream/viewer/export.js`).
  - Links not in `skill/archify`: `story-authoring.md` (L75), `story-authoring.md#editable-powerpoint` (L90).
- **[explainer-authoring.md](file:///C:/projects/archify/archify/references/explainer-authoring.md):**
  - Options/receipts: `--open` mentioned as an antipattern (L317; already unsupported in port), `"Put any update notice before it."` (L313; port has no update notice), and `@meta feedback_links` defaults to `false` in the port whereas L268–269 says feedback/star links are visible by default.
  - Commands: `finalize explainer` and `patch explainer` (L309, L338) both exist in the port (CLI `archify finalize explainer`, `archify patch explainer`; MCP `archify_finalize`, `archify_patch`). No broken relative links.
- **[architecture-layout-repair.md](file:///C:/projects/archify/archify/references/architecture-layout-repair.md):**
  - No unported commands, options, broken links, or missing receipt fields (`validate architecture --layout-json --repo-root`, `finalize --out-dir`, `visual-check`, `architecture/outline-run`, `architecture/label-drift`, `affectedRoutes`, `hints`, `routesOverSuggestedBends`, `directCorridorBlockers`, `composition/label-gap` are all ported).
- *(Also copied: **[authoring-contract.md](file:///C:/projects/archify/archify/references/authoring-contract.md)** contains `preview` / `compare` / `migrate` (L618–620), `ARCHIFY_QUALITY_PROFILE` (L373), `ARCHIFY_CLASS_REPLAY` (L503), and unbundled paths `../renderers/<type>/README.md` (L36, 38, 40, 336, 355, 443, 469, 505, 538, 561), `locales/manifest.json` & `locales/en.json` (L82, 84), and `assets/template.html` (L705).)*

#### 3. Does `guide --draft` in `src/Archify.Net.Cli` conflict with the plan?

**Yes — in text and JSON output, though intentionally kept verbatim for Node parity:**

- **Text mode (`archify guide --draft <type>`):** [DraftGuide.cs:192](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/DraftGuide.cs#L192) literally prints:
  > `For compact patches follow the evidence book and run build. The session supplies repository, output and quality.`
  And for `architecture`, `DraftGuide.FirstDraft` also pulls the opening paragraph of `authoring-defaults.md` (`authoring-defaults.md:28`), which says `"With layout omitted, compact build selects \"grid\"..."`.
- **JSON mode (`archify guide --draft <type> --json`) and MCP `archify_get_template(detail: "full")`:** [DraftGuide.cs:54-83](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/DraftGuide.cs#L54-L83) returns `instructions` and `checklist` verbatim from embedded `upstream/references/authoring-defaults.md`, which references `Compact graphs`, `Inventory patches`, `compact build`, `inspect` text budgets, `brand-marks.md`, `../renderers/*/README.md`, and `ARCHIFY_CLASS_REPLAY`. (`archify_get_template` `minimal` returns `authoringTips` = first two paragraphs of `checklist`, which for `architecture` includes the `compact build` sentence.)
- Because [GuideCommandTests.cs:12](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/GuideCommandTests.cs#L12) pins `guide --draft` byte-for-byte against Node-minted fixtures (`tests/fixtures/cli/guide/draft-*.json`), keeping C# unchanged matches the card's "No C# product code changes" constraint, **provided** `SKILL.md` explicitly tells agents to ignore the `build` / evidence-book / compact-patch / `ARCHIFY_CLASS_REPLAY` instructions in `guide --draft` and `archify_get_template` output (Finding 3).

#### 4. Rows of `docs/deviations.md` under `## Re-pin to v3.3.5 (PORT-014)` that no longer hold at v3.5.0

Auditing [docs/deviations.md:426-538](file:///C:/Projects/Archify.Net/docs/deviations.md#L426-L538) at `8f1be52`:

- **No longer holds (remove):**
  - **L451–452** — `Finalize.Compact lacks upstream's repair-owner preference, retainOwner pass and verifiedRepairIndex remap (finalize.mjs:691-760)`. **Ported** in [Finalize.cs:1095-1166](file:///C:/Projects/Archify.Net/src/Archify.Net.Cli/Finalize/Finalize.cs#L1095-L1166) and pinned by [FinalizeCompactRepairTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Cli.Tests/FinalizeCompactRepairTests.cs).
- **Partially stale wording (update, do not delete):**
  - **L488–490** (`codeAnalysisOffer`) — still says upstream looks for `"its own seven languages"`; at v3.5.0 upstream added Kotlin (`**/*.kt`) to `defaults.json`.
  - **L460–470** (`Feedback footer off by default`) — still holds, but at v3.5.0 the omitted feedback section also contains the `archify.si` brand link (PORT-049 plan line 21).
- **Misplaced under v3.3.5 (move to the new `## Re-pin to v3.5.0` section):**
  - **L501–530** — `UPSTREAM-022`, `UPSTREAM-023`, `UPSTREAM-024`, `UPSTREAM-025`, and `UPSTREAM-026` were all found on v3.5.0 (PORT-060/062/063/064/066) and still hold; they belong under `## Re-pin to v3.5.0`, not `## Re-pin to v3.3.5`.
- **Still hold at v3.5.0 (keep):**
  - L433–435 (out-of-scope cards: Code Analysis subcommands, duplicate code, extractors, `story`, `pr`, `export-svg`, update notice), L437–439 (`ArtifactChecker` `<select>`/`<selectedcontent>`, `dom-budget`, `svg-serialization-budget`), L440 (reader-contract `<meta>` head/body precedence), L441–442 (`ARCHIFY_CHECK_MAX_CROSSING_*` constants), L443–444 (`ReplaceCandidate` capture/hard-link/mode checks & `persistBrowserEvidenceFailure` indeterminate-namespace branch), L445 & L471–476 (Explainer checker on AngleSharp), L446 (Charts `pieLegend` Map merge & non-string `unit`/`y`), L447–450 (Explainer shorthand `relative` rows, `readPinnedBytes`, sequential pool, 16 MiB budget in `DeclaredInputPaths`, JSON `null` `feedback_links`, dangling `contentRef`), L456–458 (`v335-han-note.sequence` off-Windows only), L477–485 (notices block), L486–487 (`--no-update-notice`), L494–500 & L531–537 (Class hierarchy bus change mark & legend swatch marker — still unfixed in upstream v3.5.0, pinned by [ClassMarkerDefinitionTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/ClassMarkerDefinitionTests.cs)).

#### 5. Other files still saying `3.3.5` about the present state and not in Task 4

Excluding files already covered by Tasks 1–3 (`Directory.Build.props:9`, `NOTICE:8`, `skill/archify/NOTICE:8`, `skill/archify/THIRD_PARTY_NOTICES.md:51`, `showcase/explainer/index.html:24`, `showcase/explainer/*.html`) and purely historical comments/plans/reviews/fixtures:

- **[tools/chart-seeds/README.md:4](file:///C:/Projects/Archify.Net/tools/chart-seeds/README.md#L4):** `"runs each seed through upstream archify 3.3.5 explainer/charts.mjs"` — describes current capture behavior (now v3.5.0).
- **[tools/explainer-seeds/README.md:69](file:///C:/Projects/Archify.Net/tools/explainer-seeds/README.md#L69) & [L143](file:///C:/Projects/Archify.Net/tools/explainer-seeds/README.md#L143):** `"checks that text is v3.3.5:docs/cases/explainer/<name>.archify.md"` and `"the five v3.3.5 case drafts"` — contradicts `tools/explainer-seeds/run.mjs:8` (`const TAG = 'v3.5.0'`).
- **[src/Archify.Net.Mcp/ArchifyMcpServer.cs:12](file:///C:/Projects/Archify.Net/src/Archify.Net.Mcp/ArchifyMcpServer.cs#L12):** XML doc comment `/// <summary>... 1.2.0+archify.3.3.5.(sha)</summary>` (C# doc comment only; worth noting against the "No C# product code changes" boundary).
- *(Inside files already named by Task 4, easy to miss outside the sections Task 4 describes: [docs/deviations.md:7](file:///C:/Projects/Archify.Net/docs/deviations.md#L7) `"skill/archify/SKILL.md is re-derived from the 3.3.5 skill (PORT-033)"`; [docs/status.md:70,135,141](file:///C:/Projects/Archify.Net/docs/status.md#L70) skill/showcase v3.3.5 lines; [README.md:174,175,181,189,194,410,411,498](file:///C:/Projects/Archify.Net/README.md#L174) present-tense 3.3.5 references.)*

BLOCKING: 2, SHOULD-FIX: 3, ACCEPTED-RISK: 0
