# PORT-051: shared drawing at v3.5.0 (chain card C2)

**Goal:** port what changed or is new in the drawing half of `archify/renderers/shared/` between v3.3.5 and v3.5.0, each function
pinned by rows captured from Node. Branch `repin-350`, red by design. This card turns its 2 red rows green
(`SharedLayerTests.MeasureLabelObstacleFix_matches_node`, `SharedLayerTests.Arrowhead_geometry_matches_node`) and turns no green
test red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-15-port020-shared-layer-335.md`.

**The constraint that shapes the design:** the ten renderers stay at v3.3.5 until their own cards (C4 to C15). So every change here
is additive: a new option defaults to today's output, and a replaced function stays beside the new one until its last caller moves.
Four changes have no such switch, because upstream has none; "Effects on code still at v3.3.5" lists them.

## Scope

| # | Upstream | Port target | What |
|---|---|---|---|
| 1 | `geometry.mjs` | `Shared/Geometry.cs` | `measureLabelObstacleFix`: `repairFits`, the tighter-slot test, the "unavailable" text, `placementFits` applied after the geometry filter, `keptPlacements`. `roundedPath` / `roundedPathSegments` `clamp` (a fraction, or `{segment, approach}`). `alignAutomaticFacingPorts` `maxDelta`. `automaticPortSpread` `compareTies`. `cleanLabelRouteClearanceProblems` `showcaseOnly` and the profile name in its message. The early exits of `segmentIntersectsRect` and `segmentRectClearanceWithin`, including the exact axis gap. New: `reversedEntryOverlaps`, `sameReversedEntrySpan`, `labelPlacementControls`, `nodeVisualKind`. Public now: `relationshipSubject`, `segmentsContinueForward`, `NUMERIC_CLEARANCE_PX` |
| 2 | `arrowhead.mjs` | `Shared/Arrowhead.cs` | chevron points and polygon, `convexHull`, the standard hull as the default shape, `chevronArrowhead`, the parser accepting the chevron, clipping by hull |
| 3 | `connector-style.mjs` (new) | new `Shared/ConnectorStyle.cs` | whole file |
| 4 | `utils.mjs`, `diagnostics-core.mjs`, `validator.mjs` | `Shared/Utils.cs`, `SchemaValidator.cs` | `renderDefinitions` `connector` / `fixedMarkerSize`; 28 sigils; `renderSemanticSigil` `badgeSize` / `tone`; `normalizeCardDot` in the info cards and before the schema check |
| 5 | `change-marks.mjs` | `Shared/ChangeMarks.cs` | `NODE_BADGE_CLEARANCE`; `changeMarkerDefinitions` `connector` |
| 6 | `svg-semantics.mjs`, `svg-tags.mjs` | `Shared/SvgAttrs.cs`, `SvgTags.cs` | `readLabelClipAttr`, `readLabelPillAttr`; `isNumericSvgAttribute` (the two sets move out of `ArtifactChecker`), `hasNonFiniteSvgNumber` |
| 7 | `text-fit.mjs` | `Shared/TextFit.cs` | `cardTextWidth`, `fitCardText`, `twoLineText`, `cardLineLayout`, `CARD_TEXT_INSET`, the new `nodeLabelLayout` as an overload |
| 8 | `wrapped-lines.mjs` (new) | new `Shared/WrappedLines.cs`, `Js/JsText.cs` | whole file, plus three code point tables (breakable scripts, `\p{Nd}`, `\p{P}`) |
| 9 | `node-card.mjs` (new), `node-card-style.mjs` | new `Shared/NodeCard.cs`, `NodeCardStyle.cs` | whole file; `adaptiveGridStyle`, `workflowCraftStyle` and their attributes; `:not(.c-pill)` |
| 10 | `legend.mjs` | `Shared/Legend.cs` | `legendTitleRoutingRect`, `resolveVisualLegend`, `staticCount`, the inline title with its footer rule |
| 11 | `element-details.mjs` (new), `cli.mjs` (`renderDiagramHtml`) | new `Shared/ElementDetails.cs`, `Archify.cs` | whole file, called where the page is written |
| 12 | `Intl.Segmenter` | `Js/JsText.cs` | WB-001 (CARD-3587), see decision 1 |

Not in this card:

| Upstream | Where | Why |
|---|---|---|
| `brand-marks-lookup.mjs`, `i18n.mjs` `createI18n`, `diagram-types.mjs`, `renderer-context*.mjs` | nowhere | a split, a factory and a stand-in for `process`: same behaviour, nothing to port |
| `normalizeRoutePointsTransient`, the dropped cache of `normalizeRoutePoints` | nowhere | the flag only tells a cache what it may keep; `NormalizeRoutePoints` has no cache |
| `onDiagnostic` of `cleanLabelRouteClearanceProblems` | nowhere | the port passes a `DiagnosticSink` already; workflow (C14) passes a sink of its own |
| removal of the v3.3.5 `NodeLabelLayout`, `SemanticSigilInset`, `SemanticSigilFootprint`, `SourceBadgeFootprint` | C13 to C15, whichever moves the last caller | still called |
| `glyph-fit.mjs` | C4 | it drives Chrome; decision 8 of the chain leaves it out |
| `svg-tags` users in `native-output-check.mjs` | C3 | the checker keeps its v3.3.5 rule (`NonFiniteToken`); only the attribute sets are shared here |
| everything else under `shared/` | C3, C16 | the chain table |

**Does a drawing module call the routing of C3?** No. `connector-style` imports `arrowhead` and `geometry`; `node-card` imports
`brand-marks`, `change-marks`, `geometry`, `svg-semantics`, `utils`; `wrapped-lines` imports `text-fit`, `change-marks`, `utils`.

## Decisions (Martin may veto)

1. **WB-001 is built here.** Every wrapped Chinese label of v3.5.0 goes through dictionary word breaks (`wrapped-lines.mjs`,
   architecture frame titles, workflow cards), so without it each renderer card would add exempted rows. Martin chose the way on
   2026-12-15: on Windows `ubrk` of the system's `icu.dll`, elsewhere today's tokenizer. `Js.WordBreaks` asks ICU (root locale) only for
   the runs of a dictionary script; all other text keeps the present code, because Windows' ICU 72 splits `a:b` and Node's does not. A failure (no `icu.dll`) falls back to the tokenizer. The
   deviation row then says "off Windows". CARD-3587 closes with this card.
2. **`normalizeCardDot` runs in the schema check too** (`blue` counts as `cyan`), as upstream does. The authored document keeps its
   word; only the check and the drawn class see the alias.
3. **The new `nodeLabelLayout` is an overload** (it takes the node and a font set, and returns another type). No rename later.

## Effects on code still at v3.3.5

| Change | Reaches | Expected |
|---|---|---|
| the default arrowhead is the hull of triangle and chevron | `ArchitectureComposition` (label clearance), `ArtifactChecker` for an unknown marker id, and through `ArrowheadForPath` workflow, dataflow and lifecycle | the architecture pages are red already; a checker report may move toward v3.5.0 |
| `:not(.c-pill)` in the card style | architecture and workflow pages | red already |
| `withElementDetails` | pages of diagrams with `detail` | rows whose only difference was the detail text turn green early; `RenderResult.Svg` stays the bare drawing |
| dictionary word breaks on Windows | sequence notes, dataflow labels | closer to Node; the exempted row `v335-han-note.sequence` is compared again if it was only that, else it stays with C5 |
| common colour names on card dots pass the schema check | every diagram with cards | `Card_dot_outside_enum` and the `card-dot-enum` rows use `pink`, as upstream's test does |

A test that turns red through one of these is not accepted silently: either the change waits behind a parameter, or, when the test pins
v3.3.5 behaviour that v3.5.0 dropped, this plan gets a line that names the test and the card.

## How it is proven

`tools/capture-fixtures.mjs` gets one new section before the `--shared-only` stop. It writes `tests/fixtures/js/drawing.json`; the C# side is
`tests/Archify.Net.Core.Tests/SharedDrawingTests.cs`. Rows per function (numbers JSON cannot carry are written as strings):

- **geometry**: `roundedPath` and segments with clamp 0.5, 0.3 and `{0.48, 20}` on the existing polylines; `alignAutomaticFacingPorts` at
  deltas 10, 16, 20 with `maxDelta` 16 and 24; port spread with `compareTies`; label clearance at standard with `showcaseOnly: false`;
  `segmentRectClearanceWithin` over a grid of segments (orthogonal, diagonal, short, touching) and limits; reversed entries; the four
  small functions. `label-fix.json` gains `repairFits` (accept none, only `labelAt`, only the relative form) and a tight slot of 1 to 3 px.
- **arrowhead**: marker documents with the chevron, closed and clipped chevrons, one point off; `chevronArrowhead`.
- **connector-style**: junctions for a fan of 2, 3 and 5 routes, a merge, a stem shorter than 4 px, a route ending on the stem, mixed
  tones, an own `radius` / `clamp`; port dots with coincident and crowded starts; every string function.
- **text and cards**: every node of `archify/examples` and of the fixture diagrams through `nodeLabelLayout` under the four option sets the
  renderers pass, and through `renderNodeCard`, thinned to about 120 rows that keep each branch (step, tag, sublabel, brand, drilldowns,
  change, tone, stacked, spacious tile, wrapped title).
- **wrapped-lines**: about 60 texts (English, Chinese, mixed paths, Thai, Korean, emoji, combining marks, over 480 characters) at three
  widths, with and without `words`; captions with and without change marks.
- **legend, change-marks, utils, svg helpers, styles, details**: one row per option, plus the two style sheets in full.

Before the commit a scratch run (not committed) compares Node and C# on **all** labels and all nodes of the example and fixture diagrams, so
the thinned rows are not the only evidence. The capture runs twice (`--shared-only`, then once in full) and must be byte-identical
outside the new rows. Then the whole suite without the Browser category against the baseline of this session: 2 rows fewer red, plus rows
that turned green early; none newly red.

## C# traps

- `**` is V8's `Math.pow`: `JsMath.Pow`. `Math.hypot` is `Js.Hypot`. `Math.round` is `Js.Round`. Sorting is `Js.Sort`.
- The split regex of `tokens()` is zero-width: JavaScript never splits at 0 or at the end, .NET would at 0. Written by hand.
- `atom` and `pathPrefix` are sticky and use `\p{Script=...}`, which .NET lacks: written as scanners over code points. `\w` and `\d` are ASCII.
- `costs[end]` compares with `<` while `i` runs down: the longest line wins only when it is strictly better.
- `breaks.has(offset - line.length)` counts UTF-16 units, as C# does.
- `Number(x.toFixed(2))` is a parse of the rounded text, not `Math.Round`.
- `connectorJunctions`: corners are computed forward and reversed; a second visit overwrites the junction but keeps its place; `limits` always
  holds `shared`, so the minimum is never empty; `-0` prints as `0`.
- The legend badge's `x` is `toFixed(1)` (`142.0`). `cardTextWidth` counts code points. `!node.change` is false for `"unchanged"`.
- `limit === null` against an absent key: `length: null` counts as "fits".
- Template literals are written with explicit `\n`.
- `row.length ||` in `text()` is true for any constrained row; `row.advance > limit` compares after the badge has cut the limit.

## Order

1, 2 (the red rows) -> 3 -> 5, 4 -> 6 -> 7 -> 12, 8 -> 9 -> 10 -> 11 -> scratch comparison -> full suite -> review -> commit.
One commit for the card (the files overlap), WB-001 named in it.

## Assumptions

- A1: Windows' ICU 72 and Node's ICU 77.1 hold the same Chinese and Thai dictionaries for real labels. `word-breaks.json` already has V8's
  words for its dictionary rows; the test compares them on Windows from now on, and the scratch run covers all fixture labels.
- A2: no green test depends on the v3.3.5 default arrowhead shape. The suite decides.
- A3: `RenderDiagramHtml` is the only place that writes a page of a native type (the explainer's children go through it as well).

## Outcome (2026-12-31)

- Built as planned, both decisions for veto included. Every row of drawing.json is equal, and so are all 8,782 node cards and 6,589 texts of
  the examples and fixtures (1,034 with a dictionary script).
- The word breaks go to icu.dll per run of a dictionary script, not per text (decision 1 above).
- RelationshipSubject and SegmentsContinueForward stay private until a renderer card calls them.
- Reviews: docs/reviews/2026-12-31-PORT-051/.
