# PORT-020, round 2 (implementation): decisions

- **Reviewer:** Mistral Vibe, `mistral-large-4-0` (the catalog's recommended model; the export names no active model),
  session `1363c53c-1e5c-2f48-9c10-1d8f475ef973`.
- **Wall time:** 23.7 minutes, one run, no failed runs.
- **Tokens:** 11,031,564 input (10,701,824 cached), 122,928 output.
- **Cost:** not priced by the tool.
- **Reviewed:** the commits `13cc108..a291ca4` on `repin-335` against upstream v3.3.5.

**Counts:** BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 3. Round 1 (plan): 0/18/4. The reviewer made no file changes
(`git status --short` after the run showed only the review files).

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| 1. The capture does not assert the number of crossings at a joint | TAKEN | True: the only coverage throw of the section was the automatic-labels one. The capture now counts crossings that lie on an interior segment end of either path and throws below 20. | `tools/capture-fixtures.mjs` (route-crossings block) |
| 2. `PlaceAutomaticLabels` throws for a label without `lx`/`ly` | TAKEN | Reproduced: 8 added scenes whose labels carry no `lx`/`ly` made `Automatic_label_placement_matches_node` fail with "Nullable object must have a value" while Node returned a placement. The anchor is now `NaN` when absent, as upstream's `undefined` behaves. | `src/Archify.Net.Core/Shared/AutomaticLabels.cs:297`, `tests/fixtures/js/automatic-labels.json` (rows 48 to 55) |
| 3. The generated-scene fixture cannot see a wrong callback call order | ACCEPTED-RISK | The reviewer confirms the port calls the three callbacks at upstream's sites in upstream's order, and the v3.3.5 callers pass pure readers. A changed order with pure callbacks changes no output. The renderer goldens of PORT-021 and PORT-025 add real-call coverage. | none |
| 3b. The rebuilt `odd` predicate differs from Node's for a negative index | TAKEN | One line; C# `%` keeps the sign as JS does, so `% 2 == 1` is the same predicate. | `tests/Archify.Net.Core.Tests/SharedLayerTests.cs:539` |
| 4. `JsRegex.Rx` with `/i` misses V8's folds of U+017F, U+212A, U+0131 onto ASCII | REJECTED | Not true for a regex without the `u` flag, which is all `Rx` accepts: Canonicalize returns the character unchanged when its upper case is ASCII and it is not. Checked in Node: `/s/i.test('ſ')`, `/k/i.test('K')`, `/i/i.test('ı')` and `/important/i.test('ımportant')` are all `false`. | none |
| 5. An empty or short `viewBox` / `fixedViewBox` array throws in the port, upstream compares with NaN | ACCEPTED-RISK | Unreachable: the schema types `meta.viewBox`, and the one caller passes a two-element copy. No card (contrived). | none |

## Fixed after the last review

- `tools/capture-fixtures.mjs`: joint-crossing count asserted; 8 automatic-labels scenes without `lx`/`ly`, with an
  assertion that at least one such label moves; results write `lx`/`ly` as `null` when absent.
- `src/Archify.Net.Core/Shared/AutomaticLabels.cs`: NaN anchor for a label without `lx`/`ly`.
- `tests/Archify.Net.Core.Tests/SharedLayerTests.cs`: nullable `lx`/`ly` in the scene reader; `odd` predicate as in Node.

Checks after the fixes: `SharedLayerTests` 31 passed. Full run before the fixes: Core 618 failed of 6,585 (baseline 628),
Cli 258 of 1,149 (baseline 261), Mcp 3 of 17 (baseline 3); the only test with more red rows than the baseline is
`ParityTests.Invalid_diagram_diagnostics_match_upstream_receipt` (0 to 1), which needs PORT-022 and PORT-032.
