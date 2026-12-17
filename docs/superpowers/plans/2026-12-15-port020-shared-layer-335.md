# PORT-020: the shared layer at v3.3.5 (chain card C2)

**Goal:** port what changed or is new under `archify/renderers/shared/` between v3.2.0 and v3.3.5 and that two or more
renderer cards (C3 to C7) stand on, each function pinned by a Node-captured fixture. Branch `repin-335`, red by design;
this card must not turn any green test red.

**Chain:** `docs/superpowers/plans/2026-12-14-port014-upstream-335.md`. **Surveys (git-ignored workspace):**
`.superpowers/sdd/2026-12-14-port014/c2-changed-shared.md` (the 19 files that existed at v3.2.0, function by function
against the port) and `c2-new-shared.md` (the new files, their C# traps, the capture tables). Both were written by
subagents; rows they mark UNVERIFIED are named under "Assumptions".

**Finding the surveys agree on:** nothing in these files changes the HTML of an input that was valid at v3.2.0. Every
algorithm change sits behind an option that only v3.3.5 renderer code passes. So C2 has almost no golden to turn green
(5 evidence rows) and its proof is direct: for each ported function a row set in `tests/fixtures/js/*.json`, written by
`tools/capture-fixtures.mjs` from upstream's own module, compared in a C# test.

## Scope

In C2 (upstream file, what, size):

| # | Upstream | Port target | What | Size |
|---|---|---|---|---|
| 1 | `repository-evidence.mjs`, `repository-location.mjs` | `Evidence/RepositoryEvidence.cs`, `RepositoryLocation.cs` | directory sources, `base_revision`, `revision-not-commit`, new evidence and fix texts, GitHub `?plain=1`. **Done before this plan was written** (5 red rows green, 8 new scenarios); the review covers it | S |
| 2 | `geometry.mjs` | `Shared/Geometry.cs` | new `polylineSegments`, `roundedPathSegments` (one walker shared with `RoundedPath`), `hasAuthoredLabelPlacement` | S |
| 3 | `text-fit.mjs`, `desktop-readability.mjs`, `svg-path-analysis.mjs`, `brand-marks.mjs` | `TextFit.cs`, `DesktopReadability.cs`, `SvgPathAnalysis.cs`, `BrandMarks.cs` | `minimumRenderedTextWidth`, `conservativeHeaderTextWidth`; `maxWideReaderCanvasWidth`, `meetsDesktopReadabilityFloor`; `isDiagonalSegment`, `isDirectStraightPath`, `svgPathIsOrthogonal`; `measureBrandTopRailProblem` | S |
| 4 | `diagnostics.mjs` | `Shared/Diagnostics.cs` | `duplicateDeclarationDiagnostics`; `throwDiagnosticProblems` option `enrichDiagnostics`; `withIsolatedDiagnosticRecording` handing its list back | S |
| 5 | `engineering-profiles.mjs`, `validator.mjs`, `diagram-semantics.mjs`, `cli.mjs` (`loadDiagram`, `renderDiagramHtml`), `utils.mjs` | `EngineeringProfiles.cs`, `SchemaValidator.cs`, `DiagramLoader.cs`, `TemplateWriter.cs`, `Archify.cs` | load gates: `source/malformed-text` for Showcase (before the authored-output gate), the `false schema` fix text, v3.3.5 `validateRelationshipIds` (one diagnostic per duplicate), `validatePayloadIdentity`; `collectExplanations` / `collectPayloads` and the two template data blocks | S-M |
| 6 | `svg-semantics.mjs` | `Shared/SvgAttrs.cs` | `data-parent-href` on the root, `data-node-drilldowns` on nodes, `isSiblingHtmlHref`, `normalizeDrilldowns`, `resolveNodeDrilldowns`, `wrapSingleChildAnchor`, `renderDrilldownMark` | S |
| 7 | `geometry.mjs` | `Shared/Geometry.cs` | `measureLabelObstacleFix` (`strictObstacles`, `placementFits`, `exactOnly`) with `suggestLabelObstacleFix` as its wrapper; the `labelAt` fix in `cleanLabelRouteClearanceProblems`; `automaticPortSpread` `orderFor`; `cleanCrossingProblems` `visiblePathFor` / `visibleCrossingFor` | M |
| 8 | `legend.mjs` | `Shared/Legend.cs` | `measureLegend` `widthRepair`, the fixed-viewBox height repair (`fixedViewBox`, `fixedMinimumTextPx`, `qualityProfile`, `canRemoveViewBox`, `verifyFixedHeight`, `onFixedLegendFailure`), `findReadableLegendAxisWidth` | M |
| 9 | `route-crossings.mjs` (317, new) | new `Shared/RouteCrossings.cs` | whole file | M-L |
| 10 | `svg-tags.mjs` lines 1-78, 95-108, 121-128, 859-905 (the part `arrowhead.mjs` imports) | new `Shared/SvgTags.cs` | `SVG_TAG_TOKEN`, `isSelfClosingTag`, `htmlSvgAttrEntries`, `parseHtmlSvgAttrs`, `decodeNumericReferences`, `parseSvgNumberList`, `parseSvgLength`, `svgTagsWithViewports` | S-M |
| 11 | `arrowhead.mjs` (496, new) | new `Shared/Arrowhead.cs` | whole file | L |
| 12 | `route-proposal-clearance.mjs` (97, new) | new `Shared/RouteProposalClearance.cs` | whole file | S-M |
| 13 | `automatic-labels.mjs` | `Shared/AutomaticLabels.cs` | `fallbackLabelRouteDistance`; the v3.3.5 structure (`cheapBounds` / `cheap` / `deep`, hoisted `parallelDistance`); options `canMove`, `allowsPlacement`, `requiresPlacement` (architecture and dataflow pass them) | M |

Not in C2, with the card that takes each:

| Upstream | Card | Why |
|---|---|---|
| `placeAutomaticLabels` options `protectedEndpoints`, `onlyProtectedEndpoints`, `arrowheads`, `clearanceBorders`, `coversFrame`, `coversRouteStroke`, `ownershipMargin`, `repairOwnership`, `searchBand`, `coversOwnShaft`, `preferShaftAttachment` | C4 | only architecture passes them; its goldens are the oracle. C2 leaves the upstream structure so that C4 adds bodies, not a rewrite |
| `svg-tags.mjs` `parseAttrs`, `walkHtmlTags`, `endOfTag`, the tag sets | C11 (C12 reuses) | checker and explainer only |
| `svg-tags.mjs` `firstHtmlAttrSpan`, `isShadowHostTag` | C12 | explainer only |
| `analyzeSvgPath` `commands`; `withoutCardMessage`, `withoutCardRepairs` | C11 | read by the checker and `svg-export` only |
| `rendererFailure` `rebaseRepairIndex`; `reference-repair.mjs` | C14 | verified repair |
| `cloneDiagramWithBrandMarks` | C14 | its callers are `dataflow-repairs` and `reference-repair`, both verified-repair code |
| `writeDiagram` layout report, `layout-report.mjs` `layoutReportFromSvg` (dataflow, lifecycle, sequence call it on the `--layout-json` path only) | C9 | |
| `owned-temp-directory.mjs` win32 identity fallback | C11 (`svg-export`), C12 (`explainer/diagrams`) if either introduces a port of it | the port has no counterpart today |
| `path-semantics.mjs` `js-realpath` fallback | C11 (CLI) | `Cli/Paths/PathSemantics.cs` exists; the v3.3.5 fallback branch is missing and its reachability on Windows is unverified |
| `change-marks.mjs` | C8 | |
| `withScopedLocale`, `validateSchema` `sourceReferencesOnly`, `verifyRepositorySourceAnchors`, brand remote capture (WebP), `publishOutputAtomically`, `atomic-output` `expectedPrevious*` | none | no caller in the ported surface (tests, `pr/`, `story/`, code-analysis), or no counterpart in the port by an earlier ruling |
| `route-quality.mjs` `connectLine` pre-filter, `spatial-grid.mjs`, `normalizeRoutePoints` cache, the inlined finite checks | none | same result; performance only |

## Decisions taken in this plan (Martin may veto)

1. **`collectExplanations` / `collectPayloads` and the two template data blocks move from C8 to C2.** They live in the
   shared layer and are about 60 lines. The C8 rows that need them (`v335-explanation.*`, `v335-payload.*`) still turn
   green at the card of their renderer or at C8; C2 claims none of them.
2. **`placeAutomaticLabels` is split C2 / C4** as in the tables above.
3. **The marker parser of `arrowhead.mjs` is ported whole in C2**, although the renderers only ever feed it the fixed
   markers of `change-marks.mjs`: the checker (C11) runs it on arbitrary SVG, so it gets written once, with its fixture.
4. **`ArtifactChecker.Rx` (the port's JS-regex translator) and `DecodeNumericReferences` are hoisted** into shared files
   that `ArtifactChecker`, `SvgTags` and `Arrowhead` use. `ArtifactChecker` keeps its v3.2.0 regexes until C11.

## How each task is proven

`tools/capture-fixtures.mjs` already has the pattern (`geometry.json`, section at lines 94-111): import the upstream
module, call the function on a battery, `write('fixtures/js/<name>.json', rows)`; the C# test loops the rows. Numbers JSON
cannot carry (`Infinity`, `NaN`, `-0`) and `undefined` are written as strings the way `numbers.json` does. The batteries
are the ones in `c2-new-shared.md` "Oracle strategy" and, for the changed files, these:

| Fixture | Rows |
|---|---|
| `geometry.json` (extended) | `polylineSegments` 6; `roundedPathSegments` 10 (2 to 6 points, a 3 px leg, a duplicate point, radius 0) and `roundedPath` on the same inputs; `hasAuthoredLabelPlacement` 8; `minimumRenderedTextWidth` / `conservativeHeaderTextWidth` 16 (ASCII, CJK, digits with and without `tabularDigits`, combining marks, emoji, bold); `maxWideReaderCanvasWidth` 4; `meetsDesktopReadabilityFloor` 12; `svgPathIsOrthogonal` 12; `measureBrandTopRailProblem` 6 |
| `label-fix.json` | `measureLabelObstacleFix` and `suggestLabelObstacleFix`, 24: free spot found / none, each of the three options, the relative hint with and without `strictObstacles` |
| `geometry-problems.json` | `cleanLabelRouteClearanceProblems` 6 (`labelAt` alone, with `labelDx`, without); `automaticPortSpread` with and without `orderFor` 8; `cleanCrossingProblems` with `visiblePathFor` / `visibleCrossingFor` 6 |
| `legend.json` | `measureLegend` failures as diagnostics receipts: `widthRepair` 4, height repair for each option combination the renderers pass 10, at least two of them without `fixedViewBox` (no viewBox fix may be prepended); `findReadableLegendAxisWidth` 8 (found at first probe, by bisection, not found) with the probe list |
| `diagnostics.json` | `duplicateDeclarationDiagnostics` 6; `throwDiagnosticProblems` with `enrichDiagnostics` 2 |
| `diagram-semantics.json` | as in the survey: duplicate relationship ids in each relationship collection, payload without id, `collectExplanations`, `collectPayloads` 22 |
| `load-gates.json` | `malformedTextDiagnostics` 8 (NUL, lone high, lone low, nested, key order, pointer escapes); Showcase by override / `meta.quality_profile`; the `false schema` fix |
| `svg-semantics.json`, `route-crossings.json`, `svg-tags.json`, `arrowhead.json`, `route-proposal-clearance.json` | as in the survey (38, 79, 60, 60, 24 plus recorded calls). `route-crossings.json` must hold at least six crossings at a command joint with coincident tangents (the only inputs on which the ray sort is not transitive), and the capture asserts that count |
| `automatic-labels.json` | recorded calls: `taggedImport` wraps `placeAutomaticLabels` while the v3.3.5 `dataflow` and `class`/`erd` examples compile, and logs arguments and result for calls that pass none of the C4-only options (cap 40). A function-valued option (`canMove`, `allowsPlacement`, `requiresPlacement`) is recorded as its ordered call log: the serialized argument (a label, or a candidate rect) and the answer. The C# replay answers from that log in order and fails the test on an argument Node never passed or on a different call sequence |

Template blocks: `TemplateWriterTests` gets the two "requires placeholder" errors and the two script blocks against the
bytes of a v335 golden that carries them (`v335-explanation.workflow`, `v335-payload.sequence`: the block is compared, the
whole page stays red until its renderer card).

Gate after every task: the focused tests of the touched files, then `ParityTests`, `ErdTests`, `WorkflowModelTests`,
`DataflowHelperTests`, `ArtifactCheckerTests` red/green sets compared with the list before the task (a script over the
trx): no test changes from passed to failed. At the end one full run: red must be 892 minus the rows this card turns
green, and nothing else changes.

## Order

1 (done) → 2, 3 → 4 → 5, 6 → 7 → 8 → 9 → 10 → 11 → 12 → 13. One commit per task or per pair of small tasks; the capture
is re-run once per commit and must change only that task's fixture files.

## C# traps the implementer must not rediscover (from the survey, upstream lines there)

- `Number.EPSILON` is 2^-52, not `double.Epsilon`; `Math.sign(NaN)` is NaN where `Math.Sign` throws.
- `route-crossings.mjs` reads past both ends of `signs[]` on purpose (the product is NaN, the comparison false) and
  relies on falsy tests that are true for 0, -0 and NaN.
- `rays.sort(order)` uses a comparator that is not transitive; four elements, so V8 runs binary insertion sort. Write
  that sort inline (the port's `Js.Sort` is `OrderBy`) and pin it with joint-tangent cases.
- `consume` callbacks in `route-crossings.mjs` keep their exact call points (the checker's budget counts them, C11).
- `prepareCrossingPath` keeps `sourceSegment` / `nextSourceSegment` on both halves of a split command.
- `route-proposal-clearance.mjs` compares segments by reference; a C# record would compare by value.
- `arrowhead.mjs`: one stateful `matchAll` iterator shared by two functions; two different whitespace sets; ASCII-only
  lowercasing of names beside full `toLowerCase`; `!(strokeWidth <= 0)` must stay in that form.
- Multi-line template literals (`renderDrilldownMark`, `wrapSingleChildAnchor`) are written with explicit `\n`.
- `SVG_TAG_TOKEN` at v3.3.5 is not the regex `ArtifactChecker` holds (v3.2.0): `SvgTags` gets its own. It needs the
  lookahead `(?=[\s/>])` after the name, a quoted value only after `=`, lazy comment and CDATA bodies, `$` as the very end.

Added by the plan review (round 1):

- A `Map.get` miss is `undefined` and the product NaN: `RADIANS_PER_UNIT.get(unit)` (`arrowhead.mjs:132`),
  `ABSOLUTE_LENGTH_SCALES.get(unit)` (`svg-tags.mjs:874`, `1em`). A dictionary indexer throws.
- `hasNewPinnedLabelCompetitor` iterates a Map that architecture keys by relation object: reference equality and
  insertion order. `curveRoots` reads `x[degree - index] ?? 0` past both ends; `gaps.indexOf(Math.max(...gaps))` takes
  the first index.
- `svg-tags.mjs`: `htmlSvgAttrEntries` keeps the first duplicate and gives a valueless attribute `''` (`parseAttrs`, C11,
  keeps the last and skips valueless); tag names use full `toLowerCase`, attribute names lowercase A-Z only;
  `parseSvgNumberList` trims and splits on `[ \t\r\n]` only (`\f` stays) and tests `=== undefined`, `parseSvgLength`
  tests `== null`; `1e400` is Infinity and rejected.
- `arrowhead.mjs`: `CSS_ESCAPE` eats one whitespace after a hex escape; `CSS_STYLE_TOKEN` alternation order (comment,
  string, escape, punctuation); `token.index` is read; `points.length = 6` truncates in place;
  `ARROWHEAD_ID.test(undefined)` tests the text `undefined`; the first marker of an id wins.
- `route-proposal-clearance.mjs`: defaults apply on `undefined` (`ink`, `rawMarkerStroke = rawStroke`,
  `requireMarkerStub = true`); `edge.emphasis === true` is strict; `rect.height === 0` is exact; its `EPSILON` is 1e-6
  (route-crossings uses 1e-9); `+ EPSILON >= clearance` is false for NaN.
- `placeAutomaticLabels`: architecture passes `requiresPlacement: undefined`, `coversFrame: undefined`,
  `coversOwnShaft: undefined` explicitly; a null option is the default, never a call on null.
- Numbers in `renderDrilldownMark`'s `translate(...)` go through `Js.Num`.

## Assumptions (unverified survey rows this plan relies on)

- A1: with default options `placeAutomaticLabels` returns the v3.2.0 result ("checked branch by branch" by the survey).
  Proof in this card: the recorded-call fixture plus every golden that passes today still passing.
- A2: `route-quality.mjs`'s border pre-filter cannot change a result (not checked against `collinearOverlap`'s
  tolerance). If C4/C6/C7 find a route that differs for this reason, the pre-filter is ported then.
- A3: the Showcase `source/malformed-text` gate is reachable in the port because `DiagramLoader` keeps lone surrogate
  escapes; the fixture proves or refutes it.
- A4: `ArtifactChecker.Rx` handles the dotAll flag that `CSS_DECLARATION` needs; if not, the hoisted translator gains it.
- A5: no caller outside architecture passes `arrowheads` to `placeAutomaticLabels` (grep only).

## Deviations from the plan's own oracle rule

- `measureBrandTopRailProblem` has no Node fixture: its input is a node whose brand mark was resolved by
  `prepareDiagramBrandMarks`. Its message is the string `brandTopRailProblem` already returned (pinned by goldens); a
  hand-written test pins `widthPx` and `minimumWidthPx = ceil(required) + 48`.
- A lone surrogate is not in the text-width rows: System.Text.Json cannot read the fixture row back.

## Out of scope

Everything in the second table; any renderer file; `docs/deviations.md` rows (C15), except a row for a deviation this
card itself introduces (none planned).
