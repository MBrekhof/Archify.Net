### Findings

#### 1. `subpathLabelClearance` omits the `hit.Threshold` → `labelClearanceThreshold` switch and risks wrong multi-piece issue order
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L45-L47); port [ArtifactChecker.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L488), [L595](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L595); upstream [native-output-check.mjs](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L508), [L610](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L610), [L946](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L946), [L977-L987](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L977-L987)
- **concrete input that goes wrong:**
  1. **Any diagram with a `label_route_clearance` issue:** under the plan's single-pass measurement over all pieces without the growing radius (calling `CollectLabelRouteClearance(..., double.MaxValue)`), every returned `LabelClearanceHit` carries `hit.Threshold = double.MaxValue` (`1.7976931348623157e+308`). `ArtifactChecker.cs:488` and `:595` still print `hit.Threshold` instead of `labelClearanceThreshold` (`4` or `2`).
  2. **Multi-piece ordering:** a route `R` split into pieces `P0` and `P1`, with label `L1` at `50px` from `P0` and `2px` from `P1`, and a later label `L2` at `3px` from `P0` (`threshold = 4`). If the port finds the nearest hit per `(label, relationship)` over all pieces *before* filtering by `threshold`, `L1` claims `P0`'s slot and updates at `P1`, emitting `[L1, L2]`. Upstream filters `hit.clearance + 0.0001 < threshold` *first*, then stably sorts `issues` by `piece.key` and deduplicates into `nearest = new Map()`, emitting `[L2, L1]`.
- **fix:** State explicitly in "The checker" item 4 that: (a) JSON `issues[].threshold` and the `label_route_clearance` check message use `labelClearanceThreshold` (matching `native-output-check.mjs:508,610`), and (b) `minimum` is taken from all filtered hits, while `issues` filters by `clearance + 0.0001 < labelClearanceThreshold` *before* sorting by piece index and deduplicating per `(otherRelationIndex, labelRelationIndex)` in place.
- **VERIFIED**

#### 2. Scope row 3 omits the `repository-evidence/source-required` rule change for citations-only diagrams
- **severity:** BLOCKING
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L19), [L82-L85](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L82-L85); port [RepositoryEvidence.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/RepositoryEvidence.cs#L378); upstream [repository-evidence.mjs](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L598)
- **concrete input that goes wrong:** A diagram declaring `meta.repository` and relationship `citations` (so `referenceCount > 0`) with zero node `sources`. Keeping `if (referenceCount == 0)` in `RepositoryEvidence.cs:378` returns a verified payload with `"nodes": {}`, whereas upstream changed the guard to `if (!Object.keys(nodes).length)` and fails with `repository-evidence/source-required`.
- **fix:** Add the `!Object.keys(nodes).length` (`nodes.Count == 0`) check to Scope row 3 and add a citations-only (no node `sources`) scenario to the evidence proof.
- **VERIFIED**

#### 3. Decision 2 misses `CodeAnalysis/Question.cs:147`, whose upstream timeout is 2 s
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L57-L60); port [Question.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Question.cs#L147); upstream [explain.mjs](file:///C:/projects/archify/archify/modules/code-analysis/lib/explain.mjs#L30-L32)
- **concrete input that goes wrong:** An interactive Code Analysis question (`FillGit` running `git rev-parse --show-toplevel` / `git ls-files --cached --full-name -z`) on a slow or stalled repository waits 60 s instead of upstream's `timeout: 2000` (2 s; also `GIT_OPTIONAL_LOCKS: '0'`).
- **fix:** Give `Question.cs:147` upstream's 2 s timeout (and `GIT_OPTIONAL_LOCKS=0`), alongside `SourceChanges`'s 10 s in Decision 2.
- **VERIFIED**

#### 4. The Effects table misstates what text-width reaches, leading to an ineffective `"CJK legend"` probe, and omits `LayoutReport` and SSH `webUrl`
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L72-L76), [L93-L94](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L93-L94); port [ArtifactChecker.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L1422-L1429), [L1559](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L1559), [L1578](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L1578), [L1619-L1719](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L1619-L1719)
- **concrete input that goes wrong:**
  1. `CollectLegendBoxes` (`ArtifactChecker.cs:1559`) already used `LegendTextWidth` (`max(fontSize, textUnits * fontSize * 0.62)`), and `CollectDesktopReadability` never calls `EstimatedTextWidth`. The text-width change actually reaches **`CollectSequenceColumnSpace`** (omitted from Effects) and `CollectSequenceNoteBorders`. Because of this, the planned `"a CJK legend"` probe already passes before C3 and proves nothing about the change.
  2. Effects also omits `LayoutReport.FromSvg` (called by v3.3.5 `DataflowRenderer`, `LifecycleRenderer`, `SequenceRenderer`), `LayoutReport.BoundaryBox` (called by v3.3.5 `ArchitectureOutput`), public-forge SSH remotes with `link_mode: web` now succeeding with web links (affecting both native diagrams and `ExplainerSources`), and `ArtifactChecker` adopting `Geometry.ProperSegmentIntersection`'s `0.0001` epsilon (was `1e-9`).
- **fix:** Update Effects row 2 to `CollectSequenceColumnSpace` and `CollectSequenceNoteBorders`; add the omitted Effects entries; replace `"a CJK legend"` with a sequence probe whose CJK text sets `sequenceColumnSpace.occupiedRight`.
- **VERIFIED**

#### 5. Planned proof leaves the crossing broad phase, `bestComposition`, and several new branches unreachable
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L81-L94); port [ArtifactChecker.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L1028-L1084); upstream [composition-choice.mjs](file:///C:/projects/archify/archify/renderers/shared/composition-choice.mjs#L77-L80), [stacked-routes.mjs](file:///C:/projects/archify/archify/renderers/shared/stacked-routes.mjs#L30-L35), [repository-evidence.mjs](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L65-L85)
- **concrete input that goes wrong:**
  1. **Disjoint arrows probe:** on any small HTML probe (< 50,000 relationship pairs), `ArtifactChecker.Check` produces the exact same JSON whether the crossing broad phase runs or is deleted, because `attemptedPairs` is only reported on budget exhaustion (`> 50,000` pairs).
  2. **Unreached exports/branches:** `bestComposition` is omitted; `stackedRoutes` rows of `2..12 nodes, 1..20 edges` never hit `nodes.length > 48 || edges.length > 80` and do not mention self-loops (single/duplicate) or `fanPorts` overflow; `indexLines` JS regex-vs-division lexer, JS multiline templates, and Rust lifetimes (`'a`) vs char literals have no rows; `layoutReportFromSvg` comma-separated `viewBox` has no row; `subpathLabelClearance` > 32px distance (needed to prove A3) and duplicate-owner filter have no probe. (Full list under Question 8.)
- **fix:** Prove the broad phase with a probe of ~320 disjoint arrows (`51,040 > 50,000` pairs, passing only with broad phase enabled) or an internal unit test with a low `pairLimit`; add rows for the missing branches listed in Question 8.
- **VERIFIED**

#### 6. Assumption A4 falsely claims `shortestOrthogonalGridRoute` has re-captured green rows
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L122); port [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L1421)
- **concrete input that goes wrong:** There are no `shortestOrthogonalGridRoute` rows in `tests/fixtures/js/` or any unit test calling `RouteQuality.ShortestOrthogonalGridRoute` directly (`capture-fixtures.mjs:1421` notes it relies on architecture goldens end to end, all of which are currently red until C7–C10).
- **fix:** Correct A4 to state that equivalence is established by code inspection (verified in Question 3 for all finite inputs) and end-to-end coverage waits for C7–C10, or add a small set of `shortestOrthogonalGridRoute` rows to `routing-rows.mjs`.
- **VERIFIED**

#### 7. Scope row 3 lists `Explainer/ExplainerSources.cs` without clarifying that `DeriveRepository` must NOT switch to `WebUrl`
- **severity:** SHOULD-FIX
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L19); port [ExplainerSources.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Explainer/ExplainerSources.cs#L105), [L240](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Explainer/ExplainerSources.cs#L240); upstream [sources.mjs](file:///C:/projects/archify/archify/explainer/sources.mjs#L85), [L226](file:///C:/projects/archify/archify/explainer/sources.mjs#L226)
- **concrete input that goes wrong:** An explainer without `meta.repository` resolved against a repo whose `origin` is `git@github.com:owner/repo.git`. Upstream `explainer/sources.mjs:85` still checks `remote.protocol === 'https:'` (not `remote.webUrl`) and emits `link_mode: "local-only"`. Listing `ExplainerSources.cs` next to "web links ... from `webUrl`" invites changing `ExplainerSources.cs:105` to `remote.WebUrl is not null`, which would diverge from v3.5.0.
- **fix:** Remove `Explainer/ExplainerSources.cs` from Scope row 3 (if `RepositoryEvidence.Verify` keeps optional parameters) or state explicitly that it is touched only for a signature change and `DeriveRepository` stays on `Protocol == "https:"`.
- **VERIFIED**

#### 8. Windows `CreateProcess` searches the current working directory for `git.exe` before `PATH`
- **severity:** ACCEPTED-RISK
- **file and line:** [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L18); port [GitRunner.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/GitRunner.cs#L33-L40)
- **concrete input that goes wrong:** On Windows, running `archify` with an untrusted repository as the current working directory when that repository contains a `git.exe` file causes `ProcessStartInfo("git")` (`UseShellExecute = false`) to execute `<cwd>\git.exe` before searching `PATH` (same behavior as upstream Node `spawnSync('git', ...)`).
- **fix:** Accepted for parity with upstream, or set `WorkingDirectory = Environment.SystemDirectory` (all calls already pass `-C root`) / resolve `git` from `PATH` explicitly.
- **VERIFIED**

---

### Answers to the 9 Questions

#### 1. Earlier round findings concerning C3
Reviewing [round-1-plan-out.md](file:///C:/Projects/Archify.Net/docs/reviews/2026-12-31-PORT-049/round-1-plan-out.md) and [round-1-plan-decisions.md](file:///C:/Projects/Archify.Net/docs/reviews/2026-12-31-PORT-049/round-1-plan-decisions.md):
- **Finding 1** (C4 `tree` depends on C3 `native-output-check`, not C2): **FIXED.** [2026-12-31-port049-upstream-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port049-upstream-350.md#L97) sets C4 `Needs: C3`, and PORT-052 ports `native-output-check.mjs` in C3.
- **Finding 8, part 4** (`shared/diagram-markup.mjs` omitted from C3): **FIXED.** Listed under C3 in the chain table and explicitly accounted for in PORT-052's "Not in this card" table ("moved out of `explainer/check.mjs`; the new part is a cache"). Verified via `git diff v3.3.5:archify/explainer/check.mjs v3.5.0:archify/shared/diagram-markup.mjs`: the only additions are `parsedDomViews` caching (`findExplainerMarkup`/`explainerDomView`) and exporting `toAsciiLower`/`findShadowTemplateOffsets`.
- **Finding 10** (note that Code Analysis `GitRunner` callers stay compatible with C3 hardening): **FIXED** for C3's scope (Effects lists Code Analysis callers; Decision 2 sets 10 s for `SourceChanges`; see Finding 3 for `Question.cs`).
- *(Findings 2–7, 9, 11–14 concern C1, C4–C10, C13–C18, and C20; Finding 11 verified C3's three security rows were accurate.)*

#### 2. Completeness of the scope table
Diffing every module named in the scope table plus `route-quality.mjs`, `route-shape-cache.mjs`, `diagnostics-core.mjs`, and `diagram-semantics.mjs` (`v3.3.5..v3.5.0`):
- **Unmentioned behavior changes:**
  1. [repository-evidence.mjs](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L598): `repository-evidence/source-required` changed from `referenceCount === 0` to `!Object.keys(nodes).length` (Finding 2).
  2. [repository-evidence.mjs](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L522-L534), [L557](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L557), [L579](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L579), [L588](file:///C:/projects/archify/archify/renderers/shared/repository-evidence.mjs#L588): per-object `lineIndexes` cache (avoids repeated `git show`), `symbols.delete(source.path)` even on path-only sources, `uncited-symbol` suppressed when any source on that element failed (`verified.length === node[field].length`), and `claims` still emitted for legacy timeline/waterfall v1 `detail` (only `uncited-symbol` is suppressed).
  3. [native-output-check.mjs](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L508), [L610](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L610): `label_route_clearance` JSON `threshold` and detail text switched from `hit.threshold` to `labelClearanceThreshold` (Finding 1).
  4. [native-output-check.mjs](file:///C:/projects/archify/archify/renderers/shared/native-output-check.mjs#L11): switching `properSegmentIntersection` to `geometry.mjs` changes epsilon from `1e-9` to `0.0001` ("The checker" item 6 says "`Geometry` has the same function").
  5. [automatic-labels.mjs](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L236), [L698-L723](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L698-L723): unconditional `bestCardGap === 0 && gap > bestGap` early return (behavior-preserving), and the `misses` retry cache + probe debit under `pureBandChecks && preferRouteMidpoint`.
  6. [layout-report.mjs](file:///C:/projects/archify/archify/renderers/shared/layout-report.mjs#L495-L532): `<g>` tags also read `data-composition-edge-from/to/id`; parent `data-edge-id` now takes precedence over child `<path>` `data-edge-key` for deduplication; a later matching label group overwrites `entry.label`; and JSON property order of `label` vs `points` depends on whether the label group precedes (`label` then `points`) or follows (`points` then `label`) the path.
- **Verified clean (no unmentioned behavior changes):**
  - `route-quality.mjs`: typed-array rewrite (see Q3).
  - `route-shape-cache.mjs`: WeakMap memo of existing functions; `cachedPolylinesBounds`'s only caller is [routing.mjs](file:///C:/projects/archify/archify/renderers/architecture/routing.mjs#L1262) (C7).
  - `diagnostics-core.mjs`: runtime extraction of `diagnostics.mjs` + `normalizeCardDot` (already ported in C2).
  - `diagram-semantics.mjs`: `export` on `RELATIONSHIP_COLLECTIONS` + `validateReturnLink`/`normalizeReturnLink` (already ported in C1).
  - `repository-location.mjs`, `spatial-grid.mjs`, `route-crossings.mjs`, `side-channels.mjs`, `stacked-routes.mjs`, `composition-choice.mjs`: all changes accounted for.

#### 3. `route-quality`: equivalence of `shortestOrthogonalGridRoute` (Assumption A4)
- **Finite inputs:** **Yes, identical** to v3.3.5.
  - **Duplicate grid lines:** cannot occur because `xs` and `ys` are JS `Set`s (SameValueZero deduplicates `-0` to `0`).
  - **Blocked nodes/segments & equal-cost tie-break order:** horizontal lines connect first (`L=1` before `R=0` on every interior node), then vertical (`U=3` before `D=2`). Even with blocked nodes or blocked segments, every node's v3.3.5 adjacency list is a subsequence of `ADJACENCY_ORDER = [1, 0, 3, 2]`. `MinHeap` comparisons (`<=`, `<`, `>=`) are identical, so equal-cost pop order and chosen paths are identical. On retry (`attempt > 0`), `relevantAvoidedSegments` bounds are refreshed to match v3.3.5.
- **Contrived input (`park`):** if `startStub` or `endStub` contains `NaN`, v3.5.0's `orderedX.indexOf(NaN)` returns `-1` (`endpoint-blocked`), whereas v3.3.5's string-keyed `Map` matched `"NaN\0..."`.
- **A4's test claim is false:** no `shortestOrthogonalGridRoute` rows exist (Finding 6).

#### 4. `indexedLabelClearance` and `subpathLabelClearance` (Assumption A3)
- **Can the growing radius change `minimum`, `issues`, or order?** **No** on all realistic/finite inputs (A3 holds mathematically). Initial `radius = Math.max(threshold, 32) >= threshold` captures every issue (`clearance + 0.0001 < threshold`) on the first call; any non-empty `hits` at `radius = R` proves `min < R - 0.0001`, so no omitted pair can be closer; and `dist((rect.x, rect.y), points[0]) <= 2*sqrt(2)*extent < 4*extent`, so the loop always reaches finite pairs. *(Contrived `park`: `extent > Number.MAX_VALUE / 4` overflows `radius *= 4` to `Infinity`, causing `collectLabelRouteClearance` to return `[]`.)*
- **Exact order the port must report:**
  - Single-subpath (`all routeSubpaths.Count <= 1`): **(deduplicated label order, then deduplicated route order)**.
  - Multi-subpath (`any routeSubpaths.Count > 1`): filter `hit.Clearance + 0.0001 < labelClearanceThreshold` **first**, stably sort by `pieceKey` (**deduplicated route order → subpath piece order → label order**), then deduplicate by `(otherRelationIndex, labelRelationIndex)` in an insertion-ordered map (`JsMap`), updating an existing entry **in place** only when `hit.Clearance < current.Clearance` (preserving the first violating piece's position and keeping the earlier piece on ties).
- **Exact threshold the port must report:**
  - Violation cutoff: `hit.Clearance + 0.0001 < labelClearanceThreshold` (`4` for `showcase`, `2` otherwise).
  - Emitted JSON `issues[].threshold` and check text `(minimum <T>px)`: **`labelClearanceThreshold`** (`4` or `2`), never `double.MaxValue` / internal search radius (Finding 1).

#### 5. `automatic-labels`: changes reaching a caller that passes no new options (besides `ascent`)
- **Early return on `bestCardGap`** ([automatic-labels.mjs](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L236)): reaches callers passing `coversOwnShaft`. When `!bestMasksShaft && bestCardGap === 0 && gap > bestGap`, `cardGap >= 0` guarantees `order >= 0` two lines later; it skips only pure-math `cardDistance(rect, gap)` (no callbacks), so output and callback calls are identical on finite inputs.
- **Band prefilters (`bandMaskSegments`, `bandBorders`)** ([L347-L364](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L347-L364)): reach callers passing `searchBand` or `coversOwnShaft` unconditionally. Every `sample` lies inside `band`, so prefiltering `segmentGrid` and `clearanceBorders` preserves both output and callbacks (`coversFrame` still runs before `borders`).
- **Other unconditional refactors:** `ownSegmentsFor` pre-index (handles `NaN` identically), `cardDistance` axis early-out (pure math), `hasAuthoredLabelPlacement` (same 4 keys with null-safe `?.`), and `.map().find()`/`.flatMap().find()` → `for` loops (`rectAt` and `slidingCandidates` call no callbacks).
- **Callback call order:** **100% preserved** when `pureBandChecks = false` (`segmentRectClearanceWithin > reach` stays after `deep(...)`, `allowsPlacement` stays first in `accept`, `coversFrame` stays first in `touchesBorder`).
- **Row skip, station skip, and `misses` cache** ([L322-L327](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L322-L327), [L372-L375](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L372-L375), [L698-L723](file:///C:/projects/archify/archify/renderers/shared/automatic-labels.mjs#L698-L723)): **all gated on `pureBandChecks`**, so none reaches a caller passing none of the new options.

#### 6. Effects table gaps and risk to green tests
- **Unlisted unswitched changes reaching v3.3.5 code:**
  - `LayoutReport.FromSvg` (v3.3.5 `DataflowRenderer`, `LifecycleRenderer`, `SequenceRenderer`) and `LayoutReport.BoundaryBox` (v3.3.5 `ArchitectureOutput`);
  - `CollectSequenceColumnSpace` (from text-width; Effects wrongly names `legend clearance` and `readability of CJK text` — Finding 4);
  - Public-forge SSH remotes with default `link_mode: web` now succeeding with web links instead of failing `links-unsupported` (reaches both native evidence and `ExplainerSources`);
  - `ArtifactChecker` crossing epsilon `1e-9` → `0.0001` via `Geometry.ProperSegmentIntersection` on all non-architecture diagrams;
  - `GitRunner` timeouts (60 s default, 10 s `SourceChanges`) reaching `ExplainerSources` and all 4 Code Analysis callers (`CSharpAdapter`, `Prepare`, `SourceChanges`, `Question`).
- **Can any change turn a currently green test red?** **No** currently green test was found that turns red once Findings 1 and 7 are respected:
  - All `ArtifactCheckerTests` goldens/probes and `CheckCommandTests` expectations are already at v3.5.0; all 9 hardcoded probes in `ParityTests.Checker_diagnostics_equal_upstream_on_failing_probe` already match v3.5.0.
  - All v3.3.5 callers of `PlaceAutomaticLabels` (`Architecture`, `Class`, `Erd`, `Dataflow`) set `Ly - Y == 10`.
  - None of the 5 currently green `CliSeamTests.Layout_report_equals_validate_layout_json` architecture inputs have `boundaries[].id`.
  - Existing green evidence fixtures (`erd.evidence`, `class.evidence`, `evidence-repo.fi` scenarios) use HTTPS origins, executable code lines, and no `detail`/`citations`. *(Note: `waterfall.evidence` and `v350-all-waterfall` should turn green early once `claims` lands.)*

#### 7. Git hardening
- **Does dropping every `GIT_*` break realistic uses?**
  - **Worktrees and submodules:** **No.** Git resolves both from their on-disk `.git` `gitdir:` pointer via `-C root`; dropping `GIT_*` prevents an enclosing hook's `GIT_DIR` from hijacking `--repo-root`.
  - **CI checkouts:** Standard GitHub Actions / GitLab CI checkouts work (`~/.gitconfig` is still read). It **breaks** containerized/CI environments that pass `safe.directory` exclusively via `GIT_CONFIG_COUNT`/`GIT_CONFIG_KEY_*`/`GIT_CONFIG_VALUE_*` or `GIT_CONFIG_GLOBAL` (already documented in Decision 1) or rely on `GIT_DIR`/`GIT_WORK_TREE` with no `.git` entry.
- **Is 60 s right for each caller?**
  - `RepositoryEvidence.cs` (upstream 60 s), `ExplainerSources.cs` (upstream 60 s), `CSharpAdapter.cs` (upstream unbounded), `Prepare.cs` (upstream unbounded): **yes**.
  - `SourceChanges.cs`: upstream **10 s** (covered by Decision 2).
  - **`Question.cs:147`**: upstream [explain.mjs](file:///C:/projects/archify/archify/modules/code-analysis/lib/explain.mjs#L31) uses **2 s** (`timeout: 2000`, `GIT_OPTIONAL_LOCKS: '0'`) — **missed** (Finding 3).
- **Another inherited setting letting a repository run a program:**
  - On **Windows**, `ProcessStartInfo("git")` with default `WorkingDirectory` calls `CreateProcess`, which checks the **current working directory** before `PATH`; running `archify` from inside an untrusted repo containing `git.exe` runs that binary (same on POSIX if `PATH` contains `.` or an empty entry) (Finding 8).
  - No other non-`GIT_*` Git env var (`PAGER`, `EDITOR`, `VISUAL`, `SSH_ASKPASS`, `HTTP_PROXY`) lets a repository execute a program during the port's piped, transport-disabled (`GIT_ALLOW_PROTOCOL=''`, `GIT_NO_LAZY_FETCH=1`, `GIT_TERMINAL_PROMPT=0`), read-only commands (`rev-parse`, `remote get-url`, `cat-file`, `ls-tree`, `show --no-textconv`, `diff --no-index --no-ext-diff --no-textconv`, `ls-files --cached`). `HOME`/`XDG_CONFIG_HOME` still select the user's global config by design (Decision 1).

#### 8. Branches of the new code no planned row would reach
- **`GitRunner`:** mixed-case/lowercase `git_*` stripping (proof names only `GIT_DIR`); `SourceChanges` 10 s timeout (and `Question.cs` 2 s timeout).
- **`RepositoryEvidence` / `DiagramLoader`:**
  - `indexLines`: JS/TS regex literals containing `/*` or `//` (including `[/*]` classes and `\/` escapes) vs division operator `/` before a comment; JS multiline template literals vs non-JS backticks; Rust lifetimes (`'a`) vs char literals (`'x'`, `'\''`); `Dockerfile`/`Makefile`/`GNUmakefile` basename syntax.
  - Citations-only diagram without node `sources` (`repository-evidence/source-required`); citations without `meta.repository` (`repository-required`).
  - `uncited-symbol`: `symbols.delete(source.path)` on path-only source; partial-identifier non-match (`route` vs `router`) and `$`/regex-metacharacter symbols; suppression when another source on the same element failed (`verified.length === node[field].length`).
  - Non-GitHub (GitLab/Gitee) SSH remote with `link_mode: web` (the only case where `repository.label` reads `webUrl`); removed relationship with `base_revision`.
  - `DiagramLoader.Load` recording `comment-only-citation` warnings into `ctx.Diagnostics` via `ArchifyNet.Render`.
- **`RouteCrossings.CountRoundedRectCrossings`:** `width <= 0 || height <= 0`; quadratic curve segments (`segment.control`) hitting rounded corner quadrants (`rx`/`ry` clamped to `width/2`, `height/2`); intervals lying on the border (`side === 0`); crossing across a segment join.
- **`AutomaticLabels`:** `misses` cache hit on pass 1 (`pureBandChecks && preferRouteMidpoint`, requiring an earlier label to move and a later label to fail on pass 0); `preferClearOwnerSide` opposite-side check on both horizontal and vertical segments; `ascent` across both orthogonal and diagonal `searchOwnedBand` branches.
- **`SideChannels` / `StackedRoutes` / `CompositionChoice`:**
  - `bestComposition` (completely absent from planned rows);
  - `compositionCost` optional inputs `readability.{layout, flow, startLag, handoffs}` and `metrics.rawCrossings`;
  - `stackedRoutes` guard `nodes.length > 48 || edges.length > 80` (planned `2..12` nodes, `1..20` edges); single and duplicate self-loops; `orderStack` inserting secondary nodes outside `spine`; `fanPorts` turning onto top/bottom faces (`startTurn`/`endTurn`) and overflowing (`inset > width / 2 - 10` returning `undefined`);
  - `reservePorts` explicit `labelPitch`/`portPitch` (including `0`).
- **`LayoutReport`:** comma-separated `viewBox` (`"0,0,400,300"`); `<rect>` with non-finite attrs falling through to `<circle>`/`<polygon>`; odd/invalid polygon `points`; `<path>` inheriting `parent.id` over its own `data-edge-key`.
- **`ArtifactChecker`:**
  - Broad phase: a small `"disjoint arrows"` probe never hits the `50,000`-pair budget (Finding 5);
  - Text width: `"a CJK legend"` does not test the change (`CollectLegendBoxes` already used `textUnits * 0.62` — Finding 4);
  - `subpathLabelClearance`: clearance `> 32px` (to prove A3), duplicate-relationship owner filter, and multi-piece issue ordering when an earlier piece is non-violating;
  - `explicitZeroOpacity`: percentage (`0%`), negative value, and numeric character reference (`&#48;`);
  - Sequence edge key: `<path>` omitting `data-edge-key` so it actually inherits from parent `<g>`.

#### 9. Every ASSUMPTION the plan depends on
| Assumption | Proof / test |
|---|---|
| **A1:** no green test depends on the 1.8 width rule | Proved by the existing green suite (`ArtifactCheckerTests`, `ParityTests.Checker_diagnostics_equal_upstream_on_failing_probe`, `CheckCommandTests`). |
| **A2:** every v3.3.5 caller of `PlaceAutomaticLabels` has `ly = y + 10` or no `ly` | Verified by code inspection across `Architecture`, `Class`, `Erd`, `Dataflow`. Tested directly by `SharedLayerTests.Automatic_label_placement_matches_node` and green `Erd`/`Class` tests (`Architecture`/`Dataflow` renderers are red until C7/C13). |
| **A3:** growing radius in `indexedLabelClearance` never changes `minimum`, `issues`, or order | Mathematically verified on finite inputs. **None exists** in the planned probes (needs a probe with nearest clearance `> 32px` and a multi-piece order probe). |
| **A4:** `shortestOrthogonalGridRoute` v3.5.0 equals v3.3.5; "present rows were re-captured in C1 and are green" | Mathematically verified on finite inputs (`NaN` endpoints differ, `park`). **None exists** — no fixture rows or unit tests call `ShortestOrthogonalGridRoute` directly (`capture-fixtures.mjs:1421`; Finding 6). |
| **Implicit:** `spatial-grid` stamps and `visibleCrossings` loop give identical results | Proved by green `SharedLayerTests` (`SpatialGrid`, `RouteCrossings` rows re-captured in C1). |
| **Implicit:** `route-shape-cache` is a pure memo; `cachedPolylinesBounds` is only called in C7 | Verified by upstream code inspection (`architecture/routing.mjs:1262` is the sole caller). No dedicated test needed. |
| **Implicit:** `shared/diagram-markup.mjs` adds only a cache over `explainer/check.mjs` | Verified by `git diff`; covered by `ArtifactCheckerTests` and `ExplainerParityTests` (C18). |
| **Implicit:** `Geometry.ProperSegmentIntersection` (`1e-4`) matches checker (`1e-9`) on all tests | Covered by `ArtifactCheckerTests` / `CheckCommandTests`; **none exists** for a grazing segment pair between `1e-9` and `1e-4`. |
| **Implicit (Decision 2):** 60 s timeout fits every `GitRunner` caller except `SourceChanges` (10 s) | **Disproved** for `Question.cs:147` (upstream 2 s; Finding 3). **None exists** verifying `SourceChanges`'s 10 s timeout. |
| **Implicit (Decision 3):** `git show <rev>:<path>` of a blob ignores configured textconv | **None exists** (explicitly accepted by Decision 3). |
| **Implicit:** planned order `1, 2 -> 3 -> 8 -> 4, 7 -> 6 -> 5` has no forward dependencies | Verified against the port/upstream call graph (`CompositionChoice` uses `LayoutReport` from 7; `AutomaticLabels` uses `SpatialGrid.IndexSegments` from 4). |

BLOCKING: 2, SHOULD-FIX: 5, ACCEPTED-RISK: 1
