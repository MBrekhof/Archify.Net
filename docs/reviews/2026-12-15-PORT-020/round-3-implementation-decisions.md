# PORT-020, round 3 (implementation, final): decisions

- **Reviewer:** Claude Fable 5.2, in-session subagent, fresh context, told not to open any `round-2-*` file.
- **Wall time:** not timed.
- **Tokens:** not metered.
- **Cost:** not metered.
- **Reviewed:** the commits `13cc108..725e78e` on `repin-335` against upstream v3.3.5; the reviewer ran upstream in Node,
  including mutants of `route-crossings.mjs` and `automatic-labels.mjs`.

**Counts:** BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 1. Round 1 (plan): 0/18/4. Round 2 (implementation): 0/2/3. No
finding of round 2 came back. Both SHOULD-FIX are test strength; neither found a wrong result in the port.

| Finding | Decision | Reasoning | Where |
| --- | --- | --- | --- |
| 1. `route-crossings.json` cannot tell V8's sort from another sort | TAKEN-DIFFERENTLY | True (the reviewer's merge-sort and insertion-sort mutants reproduce all 697 rows). Building paths whose rays make the comparator non-transitive is guesswork; the property at stake is the sort itself. `SortShort` is now tested directly against `Array.prototype.sort` on 400 random comparator tables that are no order (sizes 2 to 31, 88 with NaN); the capture throws unless at least 150 rows differ from a plain insertion sort. | `tests/fixtures/js/v8-short-sort.json`, `SharedLayerTests.SortShort_matches_v8_under_a_comparator_that_is_no_order`, `tools/capture-fixtures.mjs` |
| 2. `automatic-labels.json` pins neither the rect a callback receives nor the call order | TAKEN | True (three upstream mutants reproduce every cell). Each callback call now goes into one running hash per cell (which callback, then `x`, `y`, `width`, `height` at 1/8 px); the C# test computes the same hash. 351 distinct hashes over the 8 variants with callbacks. This restores what the round 1 call-log decision was for, in one number per cell. | `tools/capture-fixtures.mjs` (`alNote`), `SharedLayerTests.Automatic_label_placement_matches_node` |
| 3. `SortShort` reads a NaN comparator result differently from V8 | TAKEN | One line, and the new sort fixture's NaN rows prove it. | `src/Archify.Net.Core/Shared/RouteCrossings.cs` (`SortShort`) |
| Assumption: `SortShort` is valid under 32 elements only | ACCEPTED-RISK | The four rays are its only input; the comment names the bound. The fixture goes up to 31. | none |
| Assumption: routes compared with `Equals` where upstream uses `===` | FOR PORT-022 | Equal for today's string keys; the note is on PORT-022, which picks the key type. | PORT-022 |
| Assumptions: explanations/payloads for every type; line frames | ACCEPTED-RISK | Hold by schema, and by the single line-frame caller; no card (unreachable). | none |

## Fixed after the last review

- `src/Archify.Net.Core/Shared/RouteCrossings.cs`: `SortShort` internal, NaN comparator result read as 0.
- `tools/capture-fixtures.mjs`: `v8-short-sort.json`; callback call hash per automatic-labels cell.
- `tests/Archify.Net.Core.Tests/SharedLayerTests.cs`: the sort test; the call hash compared per cell.

Checks after the fixes: `SharedLayerTests` 32 passed. No review ran after these fixes: they add tests and one NaN guard.
