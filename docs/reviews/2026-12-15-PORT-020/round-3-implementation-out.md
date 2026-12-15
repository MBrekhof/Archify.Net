PORT-020 round-3 implementation review: no BLOCKING finding; 2 SHOULD-FIX (both test strength), 1 ACCEPTED-RISK.

## Findings

**1. SHOULD-FIX — route-crossings.json cannot tell V8's sort from any other sort (round-1 TAKEN finding NOT FIXED as a discriminating test). VERIFIED (node).**
- Where: `tools/capture-fixtures.mjs:352-353` (the only capture assert is `jointHits >= 20`, crossings at a segment joint); `tests/Archify.Net.Core.Tests/SharedLayerTests.cs:330` (`VisibleCrossings_match_node`).
- Input and results: all 697 `crossings` rows of the fixture. Upstream reaches `alternating` 194 times, 106 of them with coincident angles (tie-break branch), 0 with a non-transitive comparator triple. A copy of upstream `route-crossings.mjs` with `rays.sort(order)` replaced by (a) a stable merge sort and (b) a linear insertion sort returns the same hits on all 697 rows (0 differing rows each). So a port using `Js.Sort`/`OrderBy` in place of `SortShort` (`RouteCrossings.cs:370-397`) passes the test; the round-1 requirement was at least 6 cases where the non-transitive order decides.
- The code itself is right: a JS transcription of `SortShort` equals `Array.prototype.sort` on 20,000 random inconsistent comparator tables for each of n = 2, 3, 4, 5, 10, 22 (0 differences, NaN-free tables).
- Fix: in the capture script, instrument the comparator (wrap `rays.sort` in a patched copy, or recompute the rays) and throw unless at least 6 rows have a non-transitive triple AND differ under a merge sort; add hand-built paths with three or more rays of coincident tangent and differing curvature at one joint until the assert holds.

**2. SHOULD-FIX — automatic-labels.json does not pin which rect `allowsPlacement` receives, nor any callback order (weaker than the recorded-call-log design taken in round 1). VERIFIED (node).**
- Where: `tools/capture-fixtures.mjs:569-578` (predicates and variants), `SharedLayerTests.cs:569` (`Automatic_label_placement_matches_node`).
- Input and results: all 56 scenes x 14 variants (784 cells). Three mutants of upstream `automatic-labels.mjs` reproduce every cell: (a) line 95 `allowsPlacement(rect)` handed a rect shrunk by 1px on every side (what a port that forgets the rerank inflation, or inflates in the wrong place, would pass): 0 of 784 cells differ; (b) `allowsPlacement` called before `cheapBounds`: 0 differ; (c) `requiresPlacement` evaluated last in `needsPlacement`: 0 differ. Cause: the only geometric predicate is `lowHalf` (`rect.y >= 150`) on scenes whose coordinates sit on a 5/10px grid, and every predicate is pure. No variant combines `gridSweep` with `allowsPlacement`; adding `{gridSweep:true, allowsPlacement:'lowHalf'}` does not help either (0 of 56 scenes differ for mutant a).
- Renderer reachability: `dataflow-labels.mjs:410` passes `allowsPlacement = labelFits`, a clearance test that is sensitive at 1px; the port's `AutomaticLabels.cs` passes the right rect by reading, so this is a test gap, not a port defect.
- Fix: have the capture predicates record their calls (`[name, relationIndex, x, y, width, height]`) into the row and compare the C# call log to it — the design round 1 took; or at minimum add a predicate with a 1px-sensitive threshold (e.g. `rect.x % 2 === 0` / `rect.y + rect.height <= 151`) in a `gridSweep` variant, and assert in the capture script that mutant (a) changes at least 4 rows.

**3. ACCEPTED-RISK — `SortShort` treats a NaN comparator result differently from V8. VERIFIED (node for V8; C# by reading).**
- Where: `src/Archify.Net.Core/Shared/RouteCrossings.cs:379` (`isDescending ? order >= 0 : order < 0`). V8 maps a NaN comparator result to 0 before every use; C# `NaN >= 0` is false.
- Input and results: comparator table `[[0,0,1,1],[-1,NaN,-1,NaN],[1,NaN,0,1],[0,-1,NaN,0]]` on `[0,1,2,3]`: V8 `[1,0,2,3]`, the port's algorithm `[3,2,1,0]` (1,560 of 20,000 random NaN-bearing tables differ at n=4).
- Reachable only when `order` returns NaN: a ray with NaN angle/curvature, i.e. non-finite coordinates or a tangent speed below about 1e-162. No renderer produces that.
- Fix (one line, at the top of the comparison helper): `if (double.IsNaN(order)) order = 0;`.

## Questions without a finding

1. Round-1 TAKEN items: legend.json rows without `fixedViewBox` — FIXED (`no-fixed-viewbox`, `no-fixed-viewbox-overlap`). route-crossings joint/tangent count — NOT FIXED, finding 1. `allowsPlacement` call log — replaced by generated scenes, finding 2. The eight trap groups — handled in code by reading (first duplicate attribute wins, valueless attribute is `''`, ASCII-only lowercasing, `[ \t\r\n]` trim, Map-miss NaN, numeric references beyond U+10FFFF or in the surrogate range become U+FFFD, `sourceSegment ?? i`, early-return order in route clearance); nothing OBSOLETE.
2. Arrowhead.cs, per private function: nothing found (regex translations, split semantics, key order, first id wins).
3. `standardPolygonElements`: nothing found. The premise is false: leaving a `for...of` does not close a RegExp String Iterator (node: `matchAll` after `break` continues with `['b','c','d']`; the iterator has no `return`), so the port's shared, still-advancing cursor (`Arrowhead.cs:394-474`) is upstream's behaviour. VERIFIED.
4. SvgTags.cs: nothing found.
5. RouteCrossings.cs: nothing beyond findings 1 and 3 (maths, tolerances, `consume` call points, limit).
6. RouteProposalClearance.cs: nothing found. ASSUMPTION noted under 11 (line frames).
7. AutomaticLabels.cs: every omitted option is a no-op under its default and the callback order matches upstream, by reading; the fixture weakness is finding 2.
8. Legend, Geometry, SvgAttrs, Diagnostics, DiagramLoader, EngineeringProfiles, SchemaValidator, TemplateWriter: every v3.2.0→v3.3.5 change is either ported or on the plan's "Not in C2" table (`withoutCard*` C11, `rebaseRepairIndex` C14, `sourceReferencesOnly` none, `capture` accepted). `withAsyncDiagnosticSuppression` is not named in the plan; its only use is the async brand capture the plan lists as having no counterpart, so no finding.
9. Tests: nothing beyond findings 1 and 2. `Hits` projects all three hit fields; the key-sorted comparison in `PrepareCrossingPath_matches_node` loses no value; node reproduces automatic-labels.json from upstream exactly (0 of 784 cells differ).
10. Repo rules: nothing found. No environment read added (`ARCHIFY_QUALITY_PROFILE` became a caller-passed `QualityProfile`); all 11 new fixtures have a `write(...)` in `tools/capture-fixtures.mjs`; no upstream resource file changed in the range; upstream working tree is at v3.3.5.
11. Assumptions:
   - A1 (default options = v3.2.0 result): `Automatic_label_placement_matches_node`, variant `{}`.
   - A2, A5: accepted in round 1, not affected by the diff.
   - A3 (Showcase gate reachable, loader keeps lone surrogates): `DiagramLoaderTests.Lone_surrogate_escapes_survive_parsing`, `SharedLayerTests.Malformed_text_diagnostics_match_node`, `Showcase_malformed_text_fails_before_the_schema_gate`, and the added assert in `ValidationTests.cs:62`.
   - A4 (`Rx` covers the dotAll need of `CSS_DECLARATION`): the style rows of `Arrowhead_marker_definitions_match_node`.
   - `Archify.cs:82` "collecting explanations/payloads for every type gives the same page": no test; holds by schema (only architecture, dataflow, lifecycle, sequence, workflow carry `explanation`, only sequence and dataflow `payload`, and all five pass `diagram` upstream).
   - Line frames (`Frame` has non-nullable Width/Height where upstream's line frame has none): no test; holds while no caller builds a line frame with positive width, height and radius (today: `(0,0,0,0)` in the test, NaN in ArtifactChecker).
   - `SortShort` valid for arrays under 32 only (V8's binary-insertion path): no test of the bound; `alternating` sorts at most a handful of rays.
   - `HasNewPinnedLabelCompetitor` / `PinnedLabelFitsNewRoute` compare routes with `Equals` where upstream uses `===`: no test; equal for the string keys used today, to be rechecked when PORT-022 picks its key type.

BLOCKING: 0, SHOULD-FIX: 2, ACCEPTED-RISK: 1
