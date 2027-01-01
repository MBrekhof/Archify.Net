## Findings

### Finding 1 — BLOCKING
- **Location:** [2027-01-01-port061-class-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port061-class-350.md#L29), [2027-01-01-port061-class-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port061-class-350.md#L50), and [GridPlacement.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Erd/GridPlacement.cs#L6) (`:6`, `:122`, `:406`) at `6a48082`.
- **Issue:** The plan states `GridPlacement` is ready as-is since PORT-060 (including the class-only parts) and that the two vacant cells "have no id". At HEAD `6a48082`, `GridItem` requires a non-nullable `string id` (`GridPlacement.cs:6`), and `IndexedEdges` (`GridPlacement.cs:122`) unconditionally assigns `ids[boxes[i].Id] = i;` into a `Dictionary<string, int>`. Passing `null` for `vacant`'s id throws `ArgumentNullException`; passing a placeholder string (e.g. `""` or `"undefined"`) risks colliding with a relationship endpoint id on malformed input.
- **Concrete input:** Any unpositioned showcase class diagram with $\ge 6$ types and `relationships.length >= types.length` whose selected placement fits as a tall 2-column stack (`gridConflicts() == 1`), entering the vacant-cells search (`render-class.mjs:404-420`).
- **Fix:** Add [GridPlacement.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Erd/GridPlacement.cs) to the Files table: change `GridItem.Id` to `string?`, guard `if (boxes[i].Id is { } id) ids[id] = i;` in `IndexedEdges` (`:122`), and guard `box.Id is null` in `CompactGridPlacement` (`:406`).
- **VERIFIED**

### Finding 2 — SHOULD-FIX
- **Location:** [2027-01-01-port061-class-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port061-class-350.md#L39) and [ArchitectureChoice.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureChoice.cs#L39-L40) at `6a48082`.
- **Issue:** The plan says `verifyShorterGrid` uses the architecture chooser's helper from PORT-059, but `ArchitectureChoice.CheckArchitecture` is `private static` on `sealed record ArchitectureChoice`, and `ArchitectureChoice.cs` is not in the Files table.
- **Concrete input:** Any unpositioned showcase diagram reaching `verifyShorterGrid` (e.g. [v350-db038d.class.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-db038d.class.json)).
- **Fix:** Either extract an `internal static` page-check helper (e.g. beside `ArchifyNet.RenderDiagramHtml` in [Archify.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Archify.cs#L80)) and list that file, or call `ArtifactChecker.Check(ArchifyNet.RenderDiagramHtml(ctx, candidate.RenderSvg(), Utils.RenderCards(ctx.Diagram["cards"] as JsonArray)))` directly with the original `ctx`.
- **VERIFIED**

### Finding 3 — SHOULD-FIX
- **Location:** [2027-01-01-port061-class-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port061-class-350.md#L21-L22), [2027-01-01-port061-class-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2027-01-01-port061-class-350.md#L53), and [ClassRenderer.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Class/ClassRenderer.cs#L156-L161) (`:156-161`, `:599`, `:792`, `:1005`) at `6a48082`.
- **Issue:** Two HEAD `ClassRenderer.cs` invariants break under the new v3.5.0 flow unless explicitly changed:
  1. `PinnedClassLabelsPreserved` (`ClassRenderer.cs:1005`) reads `labelPlacement.Labels` (`=> plan.LabelPlacement`). In v3.5.0, `ResolveGridCrossings` calls `accepts` $\to$ `ClassRelationshipSceneFits` $\to$ `PinnedClassLabelsPreserved` before `plan` is assigned `selected`, throwing `NullReferenceException`. Upstream changed [render-class.mjs](file:///C:/projects/archify/archify/renderers/class/render-class.mjs#L1227) to read `initialPlan.labelPlacement.labels`.
  2. `ClassPlan.AcceptsClassRoute` (`ClassRenderer.cs:792`) mutates `ClassPlan.LabelPlacement` directly. In upstream `separateBranches` ([render-class.mjs](file:///C:/projects/archify/archify/renderers/class/render-class.mjs#L1058), `:1084-1091`), `result.labelPlacement` is only replaced if `classRelationshipSceneFits` passes; on rollback, `routeOverrides` is restored and `result.labelPlacement` stays unchanged. Restoring only `routeOverrides` in C# would leave `ClassPlan.LabelPlacement` holding the rejected routes' label positions.
- **Concrete input:** (1) [v350-3a8ea6.class.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v350-3a8ea6.class.json) or [v335-simplify-accepted.class.json](file:///C:/Projects/Archify.Net/tests/fixtures/diagrams/v335-simplify-accepted.class.json) (triggers `ResolveGridCrossings`); (2) any automatic-grid diagram whose `SeparateBranches` accepts a branch corridor that then fails post-pass `ClassRelationshipSceneFits` and rolls back.
- **Fix:** Hold `initialPlan` on `Scene` and read `initialPlan.LabelPlacement.Labels` in `PinnedClassLabelsPreserved`; in `ClassPlan.SeparateBranches`, snapshot `LabelPlacement` alongside `routeOverrides` and restore both on rollback.
- **VERIFIED**

---

## Answers to Questions

### 1. Changes outside the files table
Checked every import of [render-class.mjs](file:///C:/projects/archify/archify/renderers/class/render-class.mjs#L1-L72) and [branch-corridors.mjs](file:///C:/projects/archify/archify/renderers/class/branch-corridors.mjs#L1-L2) against `6a48082`:
- Already ported at HEAD: `WrappedLines.IdentifierLines`/`LineSpans`, `Utils` (`Esc`, `RenderDefinitions`, `TextUnits`), `ArchifyNet.RenderDiagramHtml`, `ArtifactChecker.Check`, `SvgAttrs`, `Diagnostics`, `ReferenceRepair` (unchanged from v3.3.5; `movedLabelIndex` can be captured in the `CompileRepairCandidate` lambda), `SvgPathAnalysis`, `Legend`, `TextFit`, `I18n`, `ChangeMarks`, `RouteProposalClearance`, `ErdGrid.BandedLayout` (with `columnGaps`) / `ResolveEntityPos`, `Geometry` (incl. `MeasureLabelObstacleFix` with `exactOnly`/`repairFits`, `CleanLabelRouteClearanceProblems` with `showcaseOnly`), `Routing.CreateRouter` (with `ReservedSides`, `PortOrderFor`, `MinimumPortSpacing`), `GridCrossings` (`CanReplanGridRoutes`, `CanSearchGrid`, `DepthOrderedPorts`, `InspectGridRoutes`, `ResolveGridCrossings`), `RoutingGeometry` (`CloseParallelRuns`, `PortLaneLimits`, `RouteLength`, `LabelFollowsRoute`, `RelationshipsShareEndpoint`), `AutomaticLabels.PlaceAutomaticLabels` (with `ownershipMargin`/`repairOwnership`), `LayoutReport.ConnectionPath`, `RouteCrossings`, `DesktopReadability`.
- **Gap at HEAD:** `GridPlacement` (`Erd/GridPlacement.cs:6, 122, 406`) cannot accept a `GridItem` without an `id` (`null`), needed for class's vacant cells (Finding 1). Also `ArchitectureChoice.CheckArchitecture` is `private` (Finding 2).

### 2. Left out (`ARCHIFY_AUTOMATIC_REFLOW` and `ARCHIFY_CLASS_REPLAY`)
Every dropped item is genuinely unreachable without the two env vars:
- `foldLabels` only becomes `true` under `ARCHIFY_AUTOMATIC_REFLOW === '1'` (`render-class.mjs:422`) or `ARCHIFY_CLASS_REPLAY` ending in `:wrap` (`:440-445`). Without them: `reserve` is always `0`, `captionLines(edge)` is `[edge.label]`, `extra` in `relationshipLabelBox` is `0`, `lineSpans` with one line equals `${prefix}${esc(edge.label)}`, `ly` is `box.ly`, `data-degradation-rung="1"` is never emitted, and `buildLayoutReport.replay` is `sizing` (never `sizing + ':wrap'`).
- `gridSizing()` without `ARCHIFY_CLASS_REPLAY` returns `'fixed-gap' | 'compact' | 'auto'` when `cells` is passed, and `undefined` otherwise. (Keeping `replay` in `buildLayoutReport` when `cells` is present is in row 9 of the plan.)
- No reachable line is dropped.

### 3. Order inside `compileClass` vs HEAD
Upstream order:
- **Before placement choice:** `grid` (with `compactGap ?? 128`, overridden by `cd.layout`), `placedTypes`, `measuredTypes` (using `headerGrowth`, `grid.typeW`, `grid.typeMaxW`).
- **Choice (`!cells && needsGridPlacement`):** `placementCandidates` $\to$ `selectGridPlan` (`compact`, `clusterHubs`) $\to$ `widerMemberPlan` $\to$ vacant-cells retry.
- **Single arrangement, before routing:** `sizing = gridSizing()`, `labelColumnGaps()` (explicitly passing font `10`, before `viewBox`/`RELATIONSHIP_LABEL_FONT` exist), `bands` (with `columnGaps`), `types`, unplaced throw, `relationships` (stripping empty `via`), `typeSteps`, `typesWithChangedMembers`, `changeReview`, `legendEntries`, `viewBox`, `routable`, **`RELATIONSHIP_LABEL_FONT`** (fixed once from initial `viewBox` before routing).
- **Routing and after:** `initialPlan = planClassRelationships(types, viewBox)` $\to$ `resolveGridCrossings` (calls `classRelationshipSceneFits` $\to$ `pinnedClassLabelsPreserved`, reading `initialPlan.labelPlacement.labels` before `selected` is assigned) $\to$ `selected.separateBranches()` $\to$ `if (sizing && !headerGrowth)` second compile on left/right marker-capacity violation $\to$ `finalLabelRects`.

Differences at HEAD (`6a48082`):
- `RELATIONSHIP_LABEL_FONT` is a `const` (`ClassRenderer.cs:122`) and `RelationshipLabelWidth`/`DefaultRelationshipLabelPoint`/`LabelRectAt` are `static` (`:528-570`) — must become instance-scoped using the font fixed after `viewBox` (while `LabelColumnGaps` passes `10`).
- `HeaderHeight` (`:360`), `TypeHeight` (`:395`), `RenderMembers` (`:1919`) are `static` and `Compartments` is recomputed lazily in `RenderMembers` (`:1925`) instead of stored on `measuredTypes` (`widerMemberPlan` reads `memberCompartments`).
- `PinnedClassLabelsPreserved` (`:1005`) reads `plan.LabelPlacement` instead of `initialPlan.LabelPlacement` (Finding 3).
- `ValidateClassDiagram` (`:1354, :1362`) reads `cd["types"]` instead of `placedTypes`.

### 4. `verifyShorterGrid`, `widerMemberPlan`, and diagnostic exceptions
- `ArchifyNet.RenderDiagramHtml(ctx, svg, Utils.RenderCards(ctx.Diagram["cards"] as JsonArray))` + `ArtifactChecker.Check(...)` already handles `class` identically to upstream's `renderDiagramHtml`:
  - `cards`: `ctx.Diagram["cards"]` (original `cd.cards`).
  - `meta`: `ctx.Diagram["meta"]` (title, subtitle, locale, visual_preset, feedback_links, returnLink; `diagramButton` is `false` for `DiagramType.Class`).
  - `brand marks`: none in class schema.
  - `sourceEvidence`: `ctx.SourceEvidence` (original evidence; `ElementDetails.WithElementDetails` reads original `ctx.Diagram`).
  - `change marks`: already baked into `candidate.RenderSvg()`.
  - `quality_profile`: `candidate` compiles under `ctx.ForCandidate(diagram)`, which preserves `ctx.Options` and `meta.quality_profile`, so `SvgRootAttrs` writes `data-quality-profile` into the `<svg>` that `ArtifactChecker.Check` inspects.
  - In `widerMemberPlan`, `candidate` compiles with `ctx.ForCandidate(widerDiagram)` (`layout: { ...cd.layout, typeMaxW, gapY }`), while `RenderDiagramHtml` takes the **original** `ctx`.
- **Exception type:** `ArchifyDiagnosticException` with `error.Diagnostics.Count > 0` (`Shared/Diagnostics.cs:66`) is the sole exception type standing for an error with `archifyDiagnostics?.length`; all other exceptions must rethrow.

### 5. Malformed but schema-valid input
- **Repeated type ids:** `indexedEdges`, `labelColumnGaps.byId`, `types`, `typeIndexes`, and vacant-cells `rows` all overwrite with the last entry (do not use `.ToDictionary`). `compactGridPlacement` sees `degree.size !== count` and returns `undefined`. `placedTypes` keeps all entries while `types` deduplicates; `validateClassDiagram` reports duplicate id.
- **Unknown endpoint ids:** `indexedEdges` drops the edge (`ids.get(...) === undefined`); `compactGridPlacement` returns `undefined`; `labelColumnGaps` skips `!from || !to`; `routable.length < relationships.length` makes `automaticGrid` and `automaticGridFits()` `false`, so `resolveGridCrossings`, `separateBranches`, `verifyShorterGrid`, and vacant cells all bail/skip (`selectGridPlan` leaves `fewest = Infinity` and returns `placements[0]`). `headerGrowth` can still run on valid remaining edges. `validateClassDiagram` reports `class/unknown-endpoint`. (Note: in vacant cells, `rows.get(id)` would be `undefined` and `undefined <= x` is `false` in JS — guard `rows.Has` in C# so missing keys never read `0`.)
- **Self-relationship (`from === to`):** filtered out by `indexedEdges`, rejected by `compactGridPlacement`, skipped in `labelColumnGaps` (`abs(col - col) === 0 !== 1`), excluded from `routable` so `automaticGrid` and `automaticGridFits()` are `false`; `validateClassDiagram` reports self-reference.
- **Repeated relationships:** both stay in `links` and `routable` as distinct `JsonObject` references; identical generalizations form a bus group; non-bus duplicates can enter `separateBranches` and `branchCorridors` (reference equality on `JsonObject` keeps peer separation working); both count in `hasMarkerCapacityViolation`.
- **Type without members:** `memberCompartments` is `[]`, `height === headerHeight(type)`. If all types lack members, `widerMemberPlan` sees `rows.length === 0` and returns `undefined`; `minimumClassSourceTextPx` contributes `Infinity` (even after `headerGrowth`, since `height === headerHeight(type)`). A header-only type with $\ge 2$ left/right ends triggers `headerGrowth`.
- **One type:** `needsGridPlacement` is `true`, `placementCandidates` returns `[[{row:0,col:0}]]`, `selectGridPlan` returns immediately (`placements.length === 1`). `widerMemberPlan` can still run if 1 showcase type wraps heavily past scroll height (`columns = Math.max(2, 1) = 2`); `inspectGridRoutes` on `[]` returns `maxBends = 0, maxStretch = null` (`null > 1.6` is `false` in both JS and C#).

### 6. JavaScript semantics pitfalls
1. **Split with look-behind and `/u` (`render-class.mjs:190`):** `/(?<!^[+#~-] )(?<=[\s:,\[])(?=\S)/u`. `.NET \s` diverges from JS `\s` (includes U+0085, omits U+FEFF), `RegexOptions.ECMAScript` breaks look-behind / non-ASCII `\s`, and `Regex.Split` / non-unicode `JsSplit` differ on zero-length matches and surrogate-pair stepping. A direct scanner using `Js.IsSpace` at indices `1..Length-1` (checking `prev` in `Js.IsSpace | ':' | ',' | '['`, `!Js.IsSpace(next)`, and `!(k == 2 && piece[0] is '+'|'#'|'~'|'-' && piece[1] == ' ')`) avoids all regex traps and never splits surrogate pairs.
2. **`trimEnd` / `trimStart` (`render-class.mjs:189, 192, 196, 197, 223`):** C# `string.TrimEnd` strips U+0085 and keeps U+FEFF; must use `Js.TrimEnd` / `Js.TrimStart` or `textUnits` and SVG text diverge.
3. **Quote scanner (`render-class.mjs:228-277, 1916-1962`):** JS indexes UTF-16 code units (`text[i]`, `text.length`), which matches C# `string[i]` (surrogate pairs never match ASCII quotes/delimiters, and escaping `\` before a surrogate pair behaves identically). Two real hazards: (a) `splitOutsideQuotes` (`:260`) reads `text[i + 1] === ' '` without a bounds check — a trailing `,` throws `IndexOutOfRangeException` in C# unless `i + 1 < text.Length` is checked; (b) `/\s/.test(text[end])` (`:268`, `:1919`) must use `Js.IsSpace`, not `char.IsWhiteSpace`.
4. **Lazy generator (`branch-corridors.mjs:7`, `render-class.mjs:1076-1082`):** `branchCorridors` must `yield return` lazily (`open` before `tight`), and `probes` (`maxProbes = 48`) counts yielded candidates in `separateBranches` (`++probes > 48` breaks inner loop, `probes >= 48` breaks outer loop), not internal skipped candidates.
5. **Sets of numbers with `-0` (`branch-corridors.mjs:29, 41, 43, 58`):** All four sets are iterated in insertion order, so C# must use `JsSet<double>` (never `HashSet<double>`, which scrambles tie-breaking). Note `JsSet<double>` equates `-0.0` and `+0.0` without normalizing a first-inserted `-0.0` to `+0.0` (only visible if `-0.0` enters arithmetic sensitive to sign, since `Js.Num(-0.0)` prints `"0"`; normalizing `v == 0 ? 0.0 : v` matches ES SameValueZero).
6. **In-place stable sort (`branch-corridors.mjs:94`, `render-class.mjs:1039`):** Must use `Js.Sort` with a `double`-returning comparator, never `List<T>.Sort` (unstable IntroSort reorders equal-length orthogonal elbows/detours and changes the chosen route) and never `(int)` truncation on lengths.
7. **Truthiness of `0` and `""`:**
   - `cd.layout?.gapX !== undefined` (`:399, :437`): `gapX: 0` is schema-valid; must use `ContainsKey("gapX")`, not truthiness/`> 0`, or `compact` runs and `gridSizing()` returns `'auto'` instead of `'fixed-gap'`.
   - `if (!edge.label) continue;` (`:454`): `label: ""` is schema-valid; must use `!edge["label"].Truthy()`, not `is null`, or `""` reserves a 62px column gap.
   - `movedLabelIndex === undefined` (`:1232, :1261, :1279`): index `0` is valid (e.g. `v335-label-over-type`); must test `movedLabelIndex is { }`, never truthiness.
   - `compactGap ? 'compact' : 'auto'` (`:438`), `compactGap || ...` (`:688`), `index ? indent : firstIndent` (`:188`), `axis ? [contact, lane] : [lane, contact]` (`branch-corridors.mjs:35`), `routes.crossings` (`:370`): `0` is falsy.

### 7. The 14 red class rows
Yes, the plan turns all remaining red class rows green:
- `v335-grapheme-members.class.svg`: `fillLines` token split + `trimEnd`, `memberSpans` (`typeEnd === spaceEnd`).
- `v335-simplify-accepted.class.svg` & `v335-simplify-considered.class.svg`: `resolveGridCrossings`, `separateBranches` (`branchCorridors`), `acceptsClassRoute(..., reflow)`.
- `v350-3a8ea6.class.svg`: `needsGridPlacement`, `placementCandidates`, `selectGridPlan` (`compact`, `clusterHubs`), `gridSizing`, `labelColumnGaps`, `depthOrderedPorts`, `resolveGridCrossings`, `separateBranches`, second label pass (`ownershipMargin: 2, repairOwnership: true`).
- `v350-db038d.class.svg`: `needsGridPlacement`, `measureType`/`resolvedWidth(type, maxWidth)`, `widerMemberPlan`, `verifyShorterGrid`.
- `v350-5bdcd8.class.svg`: `findClosingQuote`, `splitOutsideQuotes`, `findColonOutsideQuotes`, `wrapMember`, `memberSpans`, `memberColumns`.
- `v335-label-over-type.class.json`: `validateClassDiagram` label-on-type probes (`measureLabelObstacleFix` with `repairFits`, `remainingLabelProbes = 4`, `movedLabelIndex` through `verifyClassChanges`/`compileRepairCandidate`/`repairSceneFits`/`classRelationshipSceneFits`/`pinnedClassLabelsPreserved`, structured `detail`, `[x, y]` with space in `supportedFixes`).
- `v350-924546.class.json` & `v350-e7ad1e.class.json`: automatic placement (`needsGridPlacement`, `placementCandidates`, `selectGridPlan`, `gridSizing`, `labelColumnGaps`, `placedTypes` in validation, second label pass) returning the best estimate's diagnostics.
- `class-payments.layout.json` & `class-payment-processors.layout.json`: `layout: { mode: 'grid', ...grid }` and `Number.isInteger(type.col * 2)` half-columns in `buildLayoutReport`.
- `ClassErdRouterTests` (`v350-3a8ea6`, `v350-924546`): already green since PORT-060.
- `v350-all-class`: authored grid with `pt-BR`, `notebook`, `detail`, `citations`, `sources`, `return` (shared drawing/evidence since PORT-051/052; no unreached C12 delta).

### 8. Unreached branches and small realistic JSON diagrams
Branches no fixture in `tests/fixtures/diagrams/` or `tools/v350-seeds/C12.json` reaches:
- Vacant-cells retry (`render-class.mjs:404-420`);
- `headerGrowth` second compile, `headerTop`, and `minimumPortSpacing: MARKER_HEIGHT` (`:689, :1107-1115, :2040-2043`);
- `RELATIONSHIP_LABEL_FONT === 10` (`:823-825`);
- Hierarchy bus `ceiling` raised below a taller neighbouring card (`:740-749`);
- `offerGridRepair` on an authored integer grid (`:1823`, UPSTREAM-022);
- `compact` early return on authored `layout.gapX` / `gridSizing() === 'fixed-gap'` / `labelColumnGaps() === null` (`:399, :437, :450`);
- `separateBranches` rollback (`:1088-1091`), `branchCorridors` `tight` yield and 48-probe cutoff;
- Label-on-type relative `labelDx`/`labelDy` repair and 4-probe exhaustion;
- Attribute `wrapMember` (`open === -1`) with quoted commas (`:283-285`) and `:` inside quotes in `findColonOutsideQuotes` (`:1949-1962`).

Five small realistic class diagrams covering key unreached branches:

1. **`headerGrowth` (header-only type with $\ge 2$ ends on left/right, triggering second compile):**
```json
{
  "schema_version": 1,
  "diagram_type": "class",
  "meta": { "title": "Gateway fan-out", "quality_profile": "showcase" },
  "types": [
    { "id": "gateway", "label": "ApiGateway", "kind": "class" },
    { "id": "auth", "label": "AuthService", "kind": "class" },
    { "id": "billing", "label": "BillingService", "kind": "class" },
    { "id": "audit", "label": "AuditLog", "kind": "class" }
  ],
  "relationships": [
    { "from": "gateway", "to": "auth", "kind": "dependency", "label": "verifies" },
    { "from": "gateway", "to": "billing", "kind": "dependency", "label": "charges" },
    { "from": "gateway", "to": "audit", "kind": "dependency", "label": "records" },
    { "from": "billing", "to": "audit", "kind": "dependency", "label": "logs" }
  ]
}
```

2. **`RELATIONSHIP_LABEL_FONT === 10` (`viewBox[0] = 2196`, where `9.5` fails 6px floor and `10` passes):**
```json
{
  "schema_version": 1,
  "diagram_type": "class",
  "meta": { "title": "Order pipeline", "quality_profile": "showcase" },
  "layout": { "mode": "grid", "gapX": 160 },
  "types": [
    { "id": "ingest", "label": "Ingest", "kind": "class", "row": 0, "col": 0, "width": 300 },
    { "id": "validate", "label": "Validate", "kind": "class", "row": 0, "col": 1, "width": 300 },
    { "id": "price", "label": "Price", "kind": "class", "row": 0, "col": 2, "width": 300 },
    { "id": "reserve", "label": "Reserve", "kind": "class", "row": 0, "col": 3, "width": 300 },
    { "id": "settle", "label": "Settle", "kind": "class", "row": 0, "col": 4, "width": 300 }
  ],
  "relationships": [
    { "from": "ingest", "to": "validate", "kind": "dependency", "label": "feeds" },
    { "from": "validate", "to": "price", "kind": "dependency", "label": "quotes" },
    { "from": "price", "to": "reserve", "kind": "dependency", "label": "holds" },
    { "from": "reserve", "to": "settle", "kind": "dependency", "label": "commits" }
  ]
}
```

3. **Bus `ceiling` shifted below a taller card in the same band:**
```json
{
  "schema_version": 1,
  "diagram_type": "class",
  "meta": { "title": "Codec hierarchy", "quality_profile": "showcase" },
  "layout": { "mode": "grid" },
  "types": [
    { "id": "codec", "label": "Codec", "kind": "interface", "row": 0, "col": 0 },
    {
      "id": "context", "label": "StreamContext", "kind": "class", "row": 0, "col": 1,
      "attributes": [
        { "name": "f0", "type": "int" }, { "name": "f1", "type": "int" },
        { "name": "f2", "type": "int" }, { "name": "f3", "type": "int" },
        { "name": "f4", "type": "int" }, { "name": "f5", "type": "int" },
        { "name": "f6", "type": "int" }, { "name": "f7", "type": "int" }
      ]
    },
    { "id": "json", "label": "JsonCodec", "kind": "class", "row": 1, "col": 0 },
    { "id": "cbor", "label": "CborCodec", "kind": "class", "row": 1, "col": 2 }
  ],
  "relationships": [
    { "from": "json", "to": "codec", "kind": "realization" },
    { "from": "cbor", "to": "codec", "kind": "realization" }
  ]
}
```

4. **`offerGridRepair` on an authored integer grid with crossed generalizations (and UPSTREAM-022):**
```json
{
  "schema_version": 1,
  "diagram_type": "class",
  "meta": { "title": "Crossed hierarchies", "quality_profile": "showcase" },
  "layout": { "mode": "grid" },
  "types": [
    { "id": "base_a", "label": "BaseReader", "kind": "class", "row": 0, "col": 0 },
    { "id": "base_b", "label": "BaseWriter", "kind": "class", "row": 0, "col": 1 },
    { "id": "sub_b", "label": "FileWriter", "kind": "class", "row": 1, "col": 0 },
    { "id": "sub_a", "label": "FileReader", "kind": "class", "row": 1, "col": 1 }
  ],
  "relationships": [
    { "from": "sub_a", "to": "base_a", "kind": "inheritance" },
    { "from": "sub_b", "to": "base_b", "kind": "inheritance" }
  ]
}
```

5. **`fixed-gap` (`layout.gapX` on unpositioned dense graph $\to$ `compact` early return, `labelColumnGaps() === null`) + attribute `wrapMember` (`open === -1`) with quoted commas and `:` inside quotes:**
```json
{
  "schema_version": 1,
  "diagram_type": "class",
  "meta": { "title": "Fixed gap and quoted types", "quality_profile": "showcase" },
  "layout": { "mode": "grid", "gapX": 128 },
  "types": [
    {
      "id": "a", "label": "Parser", "kind": "class",
      "attributes": [
        { "name": "tokens", "type": "Literal[\"a, b\", \"c: d\", \"e, f\"]", "visibility": "private" }
      ],
      "methods": [
        { "name": "open", "parameters": "scheme: Literal[\"http:80\", \"https:443\"]", "returns": "void" }
      ]
    },
    { "id": "b", "label": "Lexer", "kind": "class" },
    { "id": "c", "label": "Ast", "kind": "class" },
    { "id": "d", "label": "Emitter", "kind": "class" },
    { "id": "e", "label": "Binder", "kind": "class" },
    { "id": "f", "label": "Checker", "kind": "class" }
  ],
  "relationships": [
    { "from": "a", "to": "d", "kind": "dependency", "label": "emits" },
    { "from": "a", "to": "e", "kind": "dependency", "label": "binds" },
    { "from": "a", "to": "f", "kind": "dependency", "label": "checks" },
    { "from": "b", "to": "d", "kind": "dependency", "label": "feeds" },
    { "from": "b", "to": "e", "kind": "dependency", "label": "links" },
    { "from": "b", "to": "f", "kind": "dependency", "label": "tests" },
    { "from": "c", "to": "d", "kind": "dependency", "label": "prints" },
    { "from": "c", "to": "e", "kind": "dependency", "label": "resolves" },
    { "from": "c", "to": "f", "kind": "dependency", "label": "verifies" }
  ]
}
```

BLOCKING: 1, SHOULD-FIX: 2, ACCEPTED-RISK: 0
