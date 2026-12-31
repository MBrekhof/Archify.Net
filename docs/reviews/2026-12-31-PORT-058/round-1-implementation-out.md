## Findings

### 1. `CompressFrames.StackFrames` throws on unknown `boundary.wraps` IDs or duplicate component IDs
- **Severity:** BLOCKING
- **File and line:** [CompressFrames.cs:46](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/CompressFrames.cs#L46) and [CompressFrames.cs:50](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/CompressFrames.cs#L50); upstream [compress-frames.mjs:43-47](file:///C:/projects/archify/archify/renderers/architecture/compress-frames.mjs#L43-L47)
- **Concrete input:** Any schema-valid `layout.mode: "auto"`, `quality_profile: "showcase"` diagram with 4–6 boundaries, `<= 20` components, `<= 28` connections, `>= 4` initial crossings, and either (a) a boundary whose `wraps` lists at least one valid component ID plus an unknown ID (e.g. `"wraps": ["a", "b", "missing"]`), or (b) two components sharing the same `id`. Both pass [architecture.schema.json](file:///C:/projects/archify/archify/schemas/architecture.schema.json) because referential integrity and ID uniqueness are checked by the validator after compilation.
- **What goes wrong:** `BoundaryRect` builds the boundary from the valid members while leaving `"missing"` in `frame.Wraps`; `ChooseAutomaticPlacement` does not reject duplicate component IDs. `FitFrameBands` skips `FrameBandPlacements` (`FrameBands` rejects unknown wrap IDs) and calls `CompressFrames.StackFrames`. On case (a), `rank[a]` at [CompressFrames.cs:50](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/CompressFrames.cs#L50) throws `KeyNotFoundException` before `FrameRows` at `:53` can reject the unknown member. On case (b), `ToDictionary` at [CompressFrames.cs:46](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/CompressFrames.cs#L46) throws `ArgumentException`. Upstream uses `new Map(...)` (last index wins) and `rank.get(a) - rank.get(b)` (`NaN` comparator lets `sort` finish so `frameRows` returns `[]`), allowing validation to emit the normal diagnostics instead of crashing.
- **Fix:** Populate `rank` with an overwriting loop (`var rank = new Dictionary<string, int>(); var i = 0; foreach (var id in componentIds) rank[id] = i++;`) and compare with `(a, b) => (rank.TryGetValue(a, out var ra) ? ra : double.NaN) - (rank.TryGetValue(b, out var rb) ? rb : double.NaN)`.
- **VERIFIED**

---

## Direct answers

### 1. Plan-round findings
1. **Missing `automaticGeometry` and `ArchitectureOutput.cs` `fitCards` (`data-reader-fit-cards=""`):** **FIXED** — [ArchitectureInitialPlacement.cs:348-356](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureInitialPlacement.cs#L348-L356) (`AutomaticGeometry`), called at [ArchitectureInitialPlacement.cs:268](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureInitialPlacement.cs#L268) and [ArchitectureOutput.cs:250-252](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureOutput.cs#L250-L252).
2. **Goal overstates PORT-058 / PORT-059 split when `chooseArchitecture` finds no winner:** **FIXED** — [2026-12-31-port058-architecture-auto-350.md:3-4](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L3-L4) updated to exclude text and frame channels of PORT-059.
3. **"Points to get right" overgeneralizes planning order onto `tryHubTrunks` and omits `finishedLabels()` retaining `planned`:** **FIXED** — plan [:33-35](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port058-architecture-auto-350.md#L33-L35) updated; [ArchitectureCompiler.cs:238-245](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L238-L245) (`TryHubTrunks` reads declaration-order `connections`); [ArchitectureCompiler.cs:70,196,200,548-549](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L196-L204) (`planned` kept alongside `composition`, `FinishedLabels()` runs `FinishAutomaticLabels(planned, ...)` then `.OrderBy(label => label.RelationIndex)`).

### 2. `conditions-unreached.txt`
Excluding invalid/schema-rejected guards (e.g. non-finite rects, `fromSide`/`toSide == "auto"` which `common.schema.json#/$defs/side` forbids, duplicate/unknown IDs, `inferredStructure`/`frames.Count` guards already ensured by callers, `b.Id` in `ImproveGrid` where dummy slots only follow real cells) and PORT-059 options (`SweepColumns`/`MedianOrder`, `CompactLayers`, `AlternateAxis`, `strict`), **every remaining unreached condition matches its upstream line by reading** (with the caveat in Finding 1 that `CompressFrames.cs:21` `members.Any(id => !boxes.Has(id))` is unreachable from `StackFrames` because `:50` throws first).

Five schema-valid ordinary documents that reach unreached branches (notably `HubTrunks.StackBanks`, where `packed` was never `true` in the 4,908 runs):

1. **`HubTrunks:37 F, 44-46, 162 T, 211 F, 230 F` (`StackBanks` / `packed = true`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "meta": { "title": "Three-bank hub trunks", "output": "out.html" },
  "layout": { "mode": "auto" },
  "components": [
    { "id": "c1", "type": "frontend", "label": "Web" },
    { "id": "c2", "type": "frontend", "label": "Mobile" },
    { "id": "s1", "type": "backend", "label": "Orders" },
    { "id": "s2", "type": "backend", "label": "Billing" },
    { "id": "d1", "type": "database", "label": "Primary DB" },
    { "id": "d2", "type": "database", "label": "Cache" },
    { "id": "d3", "type": "messagebus", "label": "Events" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Clients", "wraps": ["c1", "c2"] },
    { "kind": "region", "label": "Services", "wraps": ["s1", "s2"] },
    { "kind": "region", "label": "Data", "wraps": ["d1", "d2", "d3"] }
  ],
  "connections": [
    { "from": "c1", "to": "s1", "label": "HTTP" },
    { "from": "c1", "to": "s2", "label": "HTTP" },
    { "from": "c2", "to": "s2", "label": "gRPC" },
    { "from": "s1", "to": "d1", "label": "SQL" },
    { "from": "s1", "to": "d2", "label": "Get" },
    { "from": "s1", "to": "d3", "label": "Pub" },
    { "from": "s2", "to": "d1", "label": "SQL" },
    { "from": "s2", "to": "d2", "label": "Get" },
    { "from": "s2", "to": "d3", "label": "Pub" }
  ]
}
```

2. **`ArchitectureInitialPlacement:356 F` (`AutomaticGeometry` rejecting connection `width` via `fitCards`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "meta": { "title": "Short showcase with width", "output": "out.html", "quality_profile": "showcase" },
  "layout": { "mode": "auto" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Web" },
    { "id": "api", "type": "backend", "label": "API" }
  ],
  "connections": [
    { "from": "web", "to": "api", "width": 2 }
  ],
  "cards": [
    { "dot": "cyan", "title": "Note", "items": ["Uses custom stroke width."] }
  ]
}
```

3. **`BandedFrames:65 T` (`columns > 4` in 1-frame `FrameBands`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "meta": { "title": "Five clients into core", "output": "out.html" },
  "layout": { "mode": "auto" },
  "components": [
    { "id": "c1", "type": "frontend", "label": "Client 1" },
    { "id": "c2", "type": "frontend", "label": "Client 2" },
    { "id": "c3", "type": "frontend", "label": "Client 3" },
    { "id": "c4", "type": "frontend", "label": "Client 4" },
    { "id": "c5", "type": "frontend", "label": "Client 5" },
    { "id": "s1", "type": "backend", "label": "Svc 1" },
    { "id": "s2", "type": "backend", "label": "Svc 2" },
    { "id": "s3", "type": "backend", "label": "Svc 3" },
    { "id": "s4", "type": "backend", "label": "Svc 4" },
    { "id": "s5", "type": "backend", "label": "Svc 5" },
    { "id": "s6", "type": "backend", "label": "Svc 6" },
    { "id": "db", "type": "database", "label": "Shared DB" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Core", "wraps": ["s1", "s2", "s3", "s4", "s5", "s6"] }
  ],
  "connections": [
    { "from": "c1", "to": "s5" }, { "from": "c1", "to": "s6" },
    { "from": "c2", "to": "s4" }, { "from": "c2", "to": "s5" },
    { "from": "c3", "to": "s3" }, { "from": "c3", "to": "s4" },
    { "from": "c4", "to": "s2" }, { "from": "c4", "to": "s3" },
    { "from": "c5", "to": "s1" }, { "from": "c5", "to": "s2" },
    { "from": "s1", "to": "db" }, { "from": "s6", "to": "db" }
  ]
}
```

4. **`BandedFrames:86 T` (`clients.Count == 0` in 3-frame `FrameBands`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "meta": { "title": "Sink-only peer frames", "output": "out.html" },
  "layout": { "mode": "auto" },
  "components": [
    { "id": "h1", "type": "backend", "label": "Hub 1" },
    { "id": "h2", "type": "backend", "label": "Hub 2" },
    { "id": "h3", "type": "backend", "label": "Hub 3" },
    { "id": "h4", "type": "backend", "label": "Hub 4" },
    { "id": "a1", "type": "database", "label": "Store A1" },
    { "id": "a2", "type": "database", "label": "Store A2" },
    { "id": "b1", "type": "database", "label": "Store B1" },
    { "id": "b2", "type": "database", "label": "Store B2" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Hub", "wraps": ["h1", "h2", "h3", "h4"] },
    { "kind": "region", "label": "Sinks A", "wraps": ["a1", "a2"] },
    { "kind": "region", "label": "Sinks B", "wraps": ["b1", "b2"] }
  ],
  "connections": [
    { "from": "h1", "to": "h2" }, { "from": "h2", "to": "h3" }, { "from": "h3", "to": "h4" },
    { "from": "h1", "to": "b2" }, { "from": "h1", "to": "a2" },
    { "from": "h2", "to": "b1" }, { "from": "h2", "to": "a1" },
    { "from": "h3", "to": "b2" }, { "from": "h3", "to": "a2" },
    { "from": "h4", "to": "b1" }, { "from": "h4", "to": "a1" }
  ]
}
```

5. **`FrameAttachmentPlacement:93 T/B` (`above.Count == 0` in `PeripheralFramePlacement`):**
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "meta": { "title": "Top frame with trailing chain", "output": "out.html" },
  "layout": { "mode": "auto" },
  "components": [
    { "id": "a1", "type": "backend", "label": "Left 1" },
    { "id": "a2", "type": "backend", "label": "Left 2" },
    { "id": "b1", "type": "backend", "label": "Right 1" },
    { "id": "b2", "type": "backend", "label": "Right 2" },
    { "id": "t1", "type": "database", "label": "Tail 1" },
    { "id": "t2", "type": "database", "label": "Tail 2" },
    { "id": "t3", "type": "database", "label": "Tail 3" },
    { "id": "t4", "type": "database", "label": "Tail 4" },
    { "id": "t5", "type": "database", "label": "Tail 5" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Top", "wraps": ["a1", "a2", "b1", "b2"] }
  ],
  "connections": [
    { "from": "a1", "to": "a2" }, { "from": "b1", "to": "b2" },
    { "from": "a1", "to": "b1" }, { "from": "a2", "to": "b2" },
    { "from": "a2", "to": "t1" }, { "from": "t1", "to": "t2" },
    { "from": "t2", "to": "t3" }, { "from": "t3", "to": "t4" },
    { "from": "t4", "to": "t5" }
  ]
}
```

### 3. `conditions-silent.txt`
**None.** Every one of the 444 conditions matches its upstream JS expression in operator, bound, evaluation order, and falsy semantics.

### 4. State across candidates and `FinishFrameTitles` sharing
- After any rejected candidate (`FacingFramePlacements`, `TryGridRoutes`, `TryHubTrunks`, `FitFrameBands`, `TryFrameOrder`, `ChooseAutomaticPlacement.Consider`, `AlignNearlyFacingCards`, `ImproveFrameLanes`, `ReduceDenseCrossings`, `RefineStructuredPlacement`, `ClearBypasses`, `RecoverWideFrames`), `router`, `rawBoundaries`, `components`, `placementSettled`, `plannedRoutes`, all three counters (`remainingPlacementRoutes`, `routedFrameLaneCandidates`, `routedStructuredCandidates`), and title objects have the exact values upstream produces.
- No kept scene shares `BoundaryTitle` objects with one mutated by `FinishFrameTitles`: [ArchitectureCompiler.cs:229](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L229), [ArchitectureCompiler.cs:241](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L241), and [ArchitectureFramePasses.cs:154](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureFramePasses.cs#L154) operate on fresh scenes from `ResolveConnectionComposition`; [ArchitectureCompiler.cs:198](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L198) mutates `planned` right before `composition` is derived from it, and `automaticComposition` is never read afterwards.

### 5. Lazy sequences
- All generator ports (`FitFrameBands.Plans`, `BandedFrames.ImproveGrid`, `BandedFrames.FrameBandPlacements`, `CompressFrames.StackFrames`, `CompressFrames.AlignFrameRows`, `FrameAttachmentLanes.FrameReturnPlacements`, `FrameAttachmentLanes.RowOrders`, `PlacementCandidates.SharedFrameFanCandidates`, `PlacementCandidates.SpineFanOutCandidates`, `PlacementCandidates.FoldedChain`, `PlacementCandidates.DirectLinkCandidates`) are lazy (`yield return`) and enumerated once; `FitFrameBands.Plans` reads updated `best` between yields and `ImproveGrid` consumers clone cells on each step.
- The only repeatedly re-enumerated lazy `IEnumerable` is the pre-existing `ArchBoundary.Wraps` property ([ArchitectureBoundaries.cs:19](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureBoundaries.cs#L19)), which new passes query inside loops (notably `ClearBypasses`'s `Inside` callback).

### 6. Non-automatic diagrams, ERD, and Class
- **Authored free positions and grid (`layout.mode != "auto"`):** No changed line alters their output compared to HEAD.
- **Fixed-canvas `auto` and `auto` with authored `pos`:** Every reachable change (`qualityProfile` on `placementInput`, `smallUnframed` merge sort, `balanceRegions`, `OneRow` `TopPad` centering, single-leaf slide in `PlaceLeavesByAttachment`, `TryHubTrunks`, and `FinishFrameTitles` when no `viewBox`) matches upstream v3.5.0; none diverges from HEAD where upstream did not change.
- **ERD and Class:** No changed line reaches them — all 23 modified/added files are under `src/Archify.Net.Core/Architecture/` and unreferenced outside it.

### 7. Performance for 20 cards and 28 relationships
No pass has a worst-case asymptotic blowup or sort-per-comparison compared to Node. The hottest C#-specific overhead relative to Node is:
- [ArchitectureRouteRefinement.cs:29-33,53](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureRouteRefinement.cs#L29-L53) (`ClearBypasses` -> `Inside` inside `AcceptsBypass`): invoked from [Routing.cs:398](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L398) (`RouteClearsComponents`) on every candidate route probe of all 28 relationships, calling `frame.Wraps.Contains(...)` twice per frame where `ArchBoundary.Wraps` is a lazy LINQ pipeline (`AsArrayOrEmpty().Select(Str0).OfType<string>()`) rather than a cached array/set as in Node.

### 8. Schema-valid edge cases
None of the eight named cases (missing component label — which also fails `architecture.schema.json`'s `required: ["id","type","label"]` — equal relationships, self-loop, boundary around everything, two boundaries around the same cards, boundary with one card, component in no relationship, Chinese/Japanese text) produces a different result from Node. The schema-valid edge case that does differ is an unknown component ID in `boundary.wraps` or a duplicate component `id` on a 4–6 frame `showcase` diagram entering `CompressFrames.StackFrames` (Finding 1).

BLOCKING: 1, SHOULD-FIX: 0, ACCEPTED-RISK: 0
