# PORT-029 (C11): artifact checker, viewer gate and finalize at v3.3.5

Chain card C11 of the re-pin (`docs/superpowers/plans/2026-12-14-port014-upstream-335.md`). Branch `repin-335`.
Pragmatic mode (Martin, 2026-12-16): realistic input only, one Vibe plan round and one implementation round.
Maps (git-ignored workspace, copied from the scratchpad): `.superpowers/sdd/2026-12-16-port029/checker-map.md` and
`cli-map.md`; every line number below is from them and was read at v3.3.5.

## Goal

The 33 C11 rows (Core 3, Cli 30) turn green, no green row turns red. The card's fourth Core row (explainer `check`,
`scanHtml`) is C12's: it needs the explainer checker rewrite.
- Core: `ArtifactCheckerTests.Check_report_equals_node_checker` 3 (`brand-aware-delivery`, `checkout-platform.base/.head`:
  info issue `composition/label-arrowhead-mask`).
- Cli: `Commands_on_chromium_match_node` 15, `Validate_and_inspect_match_node` 6 (the same three goldens),
  `Finalize_ends_as_upstream_on_every_example` 2 (incident-response, release-delivery at standard),
  `Finalize_on_chromium_matches_node` 2, `Finalize_without_chromium_matches_node` 2, `Finalize_explainer_without_chromium`
  2 (front-matter-json, writing-strict-json), `Argument_errors_match_node` 1 (`finalize-out-dir-missing-json`).

## Decisions (Claude, decide-and-list-for-veto)

1. **`export-svg` leaves C11 for its own card (PORT-036).** Decision 7 assumed a Playwright command. Upstream's CLI
   command is a static bake (`renderers/shared/svg-export.mjs` 187 lines, `svg-bake.mjs` 697 lines: stylesheet parsing,
   theme variables, `color-mix`, presets, flow animation, Camo checks) on parse5 and `story/output.mjs`'s multi-file
   publish. That is L on its own and turns no red row green. Decision 7 stands (it is ported), after the chain.
2. **`codeAnalysisOffer` is not emitted** (a deviation row in `docs/deviations.md`). It offers to run `archify start`,
   a command the re-pin plan leaves out (`modules/code-analysis`). `repositoryReferences` is ported.
3. **Crossing budgets are constants** (master plan): 50,000 pairs and 3,000,000 segment pairs. The fix text still names
   upstream's variables, as Node prints it.
4. **The parser (D4 (a)) enters Core here, for fragments only.** `decodeHtmlText` and `decodeHtmlAttr` parse a
   one-element fragment with AngleSharp, exactly as upstream parses one with parse5: no source offsets are needed. The
   offset-bearing DOM view (`parseDomView`, the scanner D4 (a) calls for) is C12's.
5. **Not ported (contrived input, one line each on PORT-033):**
   - `scanDiagramMarkup`'s `walkHtmlTags` walk (554 lines plus ~130 of helpers) and its `scanDomDiagramMarkup` branch
     (pages with both `<select>` and `<selectedcontent>`), with the `artifact/dom-budget` and
     `artifact/svg-serialization-budget` codes only that branch emits. The port keeps its root-`<svg>` scan and its
     reader-contract read; on every rendered page the two agree (33 goldens equal Node's today). The `single_svg`
     "root is not closed" text needs the walk and goes with it.
   - `findExplainerMarkup` stays the port's `ExplainerCheck.IsExplainerHtml` until C12 rewrites the explainer check.
   - `persistBrowserEvidenceFailure`'s indeterminate-namespace branch.

## Tasks

Two parallel tasks in hand-made worktrees from `repin-335` (disjoint files: A is Core, B is Cli), then merge.

### Task A: the checker (`src/Archify.Net.Core/Shared/ArtifactChecker.cs`, `SvgTags.cs`)

From `checker-map.md` sections 1-3:
- `SvgTags`: `ParseAttrs` (svg-tags.mjs:80-93) and `EndOfTag` (:218-252). `ArtifactChecker` drops its own
  `SvgTagToken`, `ParseAttrs`, `HtmlAttribute` and uses the SvgTags versions (five same-body collectors).
- `StripTags` (U:1848-1915) with `DecodeHtmlText`; `DecodeHtmlAttr` for the reader-contract meta. New
  `Shared/HtmlFragments.cs` holding the two, on AngleSharp (`PackageReference` in `Archify.Net.Core.csproj`, the
  version 1.11.1; add a short dependency note to `upstream/UPSTREAM.md`).
- `svgRootTag` via `EndOfTag`; `viewBoxRect` reads the lower-cased `viewbox`.
- Changed: `collectArrows` (U:703-794), `collectRelationshipCrossings` with budgets (U:1024-1098, 1100-1111),
  `collectCompositionFrames`, `collectSequenceColumnSpace` with `drilldownMarkFits`, `collectSequenceNoteBorders` with
  `legendFragment`, `diagonalStraightSegments`, `collectNonFiniteAttrs`.
- New: `collectLabelOwnership`, `collectLabelArrowheadMasks`, `coincidentCardinalityPorts`; the report's new metric,
  route-review and issue entries in upstream's key order (map section 3); `relationship_crossings` and `svg_path_data`
  changes.
- Check: the 3 Core rows, then a scratch differential: every `tests/fixtures/diagrams/v335-*` input rendered by Node,
  checked by Node and by the port, reports compared (realistic pages from every renderer; differences fixed or
  explained). Then re-run the C3 lifecycle rows and the C7 dataflow rows of `V335_svg` and
  `V335_architecture_diagnostics` (their verifiers call this checker).

### Task B: viewer gate and finalize (`src/Archify.Net.Cli/`)

From `cli-map.md`:
1. Observation fields (item 1): `ViewportMetrics` and `Observation` gain `QualityProfile`, `PrimaryLabelCollisions`,
   `PrimaryLabelCheckStatus`, `WorkflowGroupCaptionAdvisories`; the new `ReadabilityOk`; key order; the second
   diagnostics loop (`viewer/workflow-group-caption-obscured` warning, `viewer/primary-label-collision` error with
   the 18 fix texts); the readability loop's projected test; dark showcase failures join `readability.viewports`.
2. `finalize failed` + diagnostics on stderr in human mode (item 4).
3. Explainer preparation inside the run (item 5), and `Located` leaves `finalize/*` codes alone.
4. `--out-dir` without a value: structured `cli/missing-option-value` for finalize (item 6).
5. `autoRepair` (item 7), `repositoryReferences`, `placementHints`' shared-neighbour text, the stage-binding and
   final-artifact evidence fields, `coincidentCardinalityPorts` in the compact receipt.
6. Fixtures: the `autoRepair` runs 1, 2 and 5 of `cli-map.md` (reverted without Chrome, applied with Chrome, one human)
   through an `evidenceRepo` setup step in `tools/capture-cli-fixtures.mjs` and `CliTestHost`; mint only the new group.
7. `codeAnalysisOffer` deviation row.

Check: the Cli rows of the goal (those of Task B alone: all but the 6 validate rows and the 2 finalize-chromium
rows), the new autoRepair rows, then the Cli suite against the C13 baseline.

## After the merge

Full Core, Cli, Mcp suites against the C13 baseline (Core 265, Cli 82, Mcp 2): the 33 rows green, nothing newly red.
`finalize-chromium/web-app-*` lose `visualReviewRecommendation` through the checker (`routesOverSuggestedBends` 1 to 0),
so they need both tasks.

## Assumptions

- A1: the embedded viewer-gate JS (`upstream/viewer-gate/metrics.js`) is already v3.3.5 and returns the four fields
  (cli-map item 1). If a field is missing, Task B recaptures the gate scripts.
- A2: AngleSharp decodes character references in text and attribute values as parse5 does (both follow the HTML
  standard's named-reference table; the PORT-028 spike found identical trees on 262 pages).

## Outcome (2026-12-16)

- Task B `f7b85b4` (merge `70bff7d`), task A `be52ed0` (merge `d17b596`).
- Full suites on `d17b596` against the C13 baseline:
  - Core 265 → 262: the checker row goes from 3 to 0;
  - Cli 82 → 52: Commands_on_chromium 15 → 0, the finalize rows 7 → 0, explainer finalize 6 → 4 (the other 4 are C12's), validate 15 → 9 (the other 9 are C14's);
  - Mcp 2, unchanged (C15's).
  - 0 newly red. All 33 goal rows are green, plus 3 new autoRepair rows.
- A1 held: the embedded gate JS already returned the four fields.
- Task A's scratch differential: all 296 upstream-rendered v3.3.5 pages give an equal checker report. The other 84 inputs are ones upstream refuses itself.
- Task A, decided without asking: v3.3.5's `collectRelationshipCrossings` shares the arrow in the plain branch, so crossing records see the relationship key, id and label that the label pass fills in later. Review round 2 confirmed this matches upstream.
- Reviews: plan 0/0/3, implementation 0/0/2. The two implementation risks predate this card; they are noted on PORT-033, for C14 (`Compact` repair-owner remapping) and C12 (the explainer `ValidBrowserEvidence` group checks).
- Decision 5's not-ported list is on PORT-033.
- Process note: task A's agent stalled for about 6 hours waiting on its own background runs. Since then a 20-minute stall check runs on agent worktrees.
