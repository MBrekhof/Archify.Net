# PORT-066: explainer author model and charts at v3.5.0 (chain card C17)

**Goal:** an explainer draft is parsed, validated and prepared as upstream v3.5.0 does it, and its charts are byte-identical. Branch `repin-350`, red
by design. Baseline without Browser: 586 of 9,602 red, among them 385 `ChartParityTests` and 140 `ExplainerParityTests`. This card turns the charts
green, and the `parse`, `inline` and `prepare` rows whose cause is here. Rows that compare a whole page, a patch or a checker receipt stay red until
PORT-067. No green test turns red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 9 there apply). **Before it:** PORT-065.

## What changes

| # | Upstream (`archify/explainer/`) | Port (`src/Archify.Net.Core/Explainer/`) | What |
|---|---|---|---|
| 1 | `chart-series.mjs` | `ExplainerChartSeries.cs` (new) | one plan for `orientation=` and `series=`; its refusals |
| 2 | `charts.mjs` `compileExplainerChart` | `ExplainerCharts.cs`, `ExplainerChartLabels.cs` (new) | the gantt answer; category labels rebuilt; room for a horizontal chart; negative bars; series paired with their legend |
| 3 | `charts.mjs` `chartFromData` | `ExplainerCharts.FromData` | the plan is checked after the pie labels and before the series names; `horizontal` and a kind per column in the chart text |
| 4 | `inline.mjs` | `ExplainerInline.cs` | a marker next to a space is text; `local-page` links with `allowRelativeLinks` |
| 5 | `parse.mjs` | `ExplainerParser.cs` | `allow_relative_links`, `orientation`, `series`; an assessment tag in column 0 is refused |
| 6 | `validate.mjs` | `ExplainerValidator.cs` | relative source URLs; `explainer/chart-series` and `explainer/chart-orientation` |
| 7 | `sources.mjs` | `ExplainerSources.cs` | relative source URLs; the authored `url` stays when the repository gives no link; only the cited lines are frozen; each pinned file is read once; `--no-textconv`; `series: true` data on a page |
| 8 | `diagrams.mjs` | `ExplainerDiagrams.cs`, `ExplainerShorthand.cs` | label width `minimumNodeTextWidth + CARD_TEXT_INSET`; the lens texts are gone |

Not in this card: `revision.mjs`, `render.mjs`, `page-bundle.mjs`, `patch.mjs`, `check.mjs`, the reader and its chunks (PORT-067). The worker and the
timeout of `diagrams.mjs` have no counterpart: the port renders a child diagram in its own process, and a chart has no time limit.

## Points to get right

- **Direction of an xychart.** The parsed model names it when the header does. Otherwise the header is rewritten to `vertical` and rendered again; a
  different SVG means horizontal (a `chartOrientation` in the front matter). The port parses `HORIZONTAL` as horizontal (deviation X1); the
  rewrite itself is case-sensitive.
- **The model is parsed from the text without the render options**, and its categories still hold Pele's entity markers (`ﬂ°°36¶ß`). Lines are split
  before entities are decoded. An unknown entity keeps its spelling.
- **Numbers** go through `Js.ToFixed(v, 2)` and `Js.Num`, except `baseline + 8`, which is printed as it is. The line height is
  `Js.Round(fontSize * 1.5)`, the left edge `Math.Floor(edge * 100) / 100`, the height `Math.Ceiling(bottom)`.
- **Korean** names are turned, not set upright: only Han, Hiragana and Katakana count (`Js.IsHan`, `Js.IsKana`), not `Js.HasCjk`.
- **Entities** in a name that is written again are read as Pele reads them; upstream's copy of the decoder misses some (UPSTREAM-026).
- **Order of the steps** for an xychart: direction; horizontal and a category missing: search the smallest height that shows all; horizontal: move the
  category names away from negative values; vertical: rebuild labels. For every chart type after that: `data-chart-series`, the tab stops and
  the `<style>` element.
- **`\s`, `\b`, `\d`, `$`** in the JavaScript patterns: `Js.WsClass`, ASCII classes, `\z`. `^` with the `m` flag also stands after CR, U+2028 and U+2029.
- **Emphasis.** `unclosed` belongs to one segment. A marker at the end of the text counts as followed by a space. A marker followed by a space is not
  remembered as unclosed.
- **Relative links** are an allow-list: ASCII path characters, one fragment, `.html`, `.md` or `.svg`, and never above the folder of the page. The
  page stays a local file, so no scheme, backslash, colon or control character passes.
- **Frozen sources.** `sha256`, `bytes` and `contentBase64` of a `repository` dependency now describe the cited lines joined with `\n`. The secret scan
  still reads the whole file.
- **`allowRelativeLinks`** reaches `renderInline` through its context; the page passes it in PORT-067. The validator passes it here.

## Decisions

1. **Windows paths in the page** (`src\router.js`, upstream `portableBundle`): fixed in the port, with forward slashes as v3.3.5 wrote and as upstream
   still writes on Linux. `portableBundle` is page work, so the code, the edit in `tools/explainer-seeds/fixes.mjs`, the new fixtures and the
   deviation row come in PORT-067.
2. **`--no-textconv`** is a precaution: `git show <revision>:<path>` runs a converter only with `--textconv` (checked in PORT-052). No test can fail
   before the change, so the rows with a repository are the check.
3. The inherited `GIT_*` variables are already dropped by `GitRunner` (PORT-052).

## Steps

- [x] Items 1 and 3, then 2 by function; `ChartParityTests` after each.
- [x] Items 4 to 6; the `inline` and `parse` rows.
- [x] Items 7 and 8; the `prepare` rows.
- [x] `ChartParityTests`: the facts that state deviations; the pinned fuzz outputs are written again only after the difference was looked at.
- [x] Random comparison with Node: charts with long, CJK, empty, repeated and entity labels, vertical and horizontal, negative values, data
  files; inline texts. New seeds for what the recordings do not hold.
- [x] Full suite; fixtures recorded twice; Gemini implementation round; commit; card, summary row, handoff.
