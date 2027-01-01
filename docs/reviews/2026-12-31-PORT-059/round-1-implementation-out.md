## Findings

### 1. `ArchitectureChannels.TextChannels` throws `ArgumentException` on repeated component IDs when `canFold` triggers
- **Severity:** BLOCKING
- **File and line:** [ArchitectureChannels.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureChannels.cs#L210) (called from [ArchitectureCompiler.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L276-L278)), vs upstream [architecture-channels.mjs](file:///C:/projects/archify/archify/renderers/architecture/architecture-channels.mjs#L165).
- **Concrete input:** Any schema-valid automatic showcase diagram without boundaries that has a repeated component `id`, valid connection endpoints (`from != to`), and a card whose text trips `NeedsTextChannels(planned)` (for example a `sublabel` longer than ~69 characters so `MinimumNodeTextWidth(sublabel, 6) > 256 - 8`):
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Duplicate Id", "output": "dup.html", "quality_profile": "showcase" },
  "components": [
    { "id": "api", "type": "backend", "label": "API", "sublabel": "PostgreSQL 16 primary cluster with streaming read replicas and WAL archival" },
    { "id": "api", "type": "backend", "label": "API Copy" },
    { "id": "db", "type": "database", "label": "DB" },
    { "id": "cache", "type": "database", "label": "Cache" },
    { "id": "queue", "type": "messagebus", "label": "Queue" }
  ],
  "connections": [
    { "from": "api", "to": "db", "label": "Query" },
    { "from": "api", "to": "cache", "label": "Read" },
    { "from": "api", "to": "queue", "label": "Publish" },
    { "from": "queue", "to": "db", "label": "Persist" }
  ]
}
```
- **What goes wrong:** `SchemaValidator` does not check component `id` uniqueness, so this document reaches `ArchitectureChoice.Choose` (and `new ArchitectureCompiler(ctx)` even with fewer than 5 components). `ArchitectureGraph` rejects it (`tiers` is empty), then `Consider("automatic", () => new())` runs `ArchitectureCompiler`. `canFold` ([ArchitectureCompiler.cs:273-275](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L273-L275)) does not require unique component IDs (matching upstream [architecture-compiler.mjs:397-400](file:///C:/projects/archify/archify/renderers/architecture/architecture-compiler.mjs#L397-L400)), `NeedsTextChannels(planned)` is `true`, and `MeasuredChannels` invokes `ArchitectureChannels.TextChannels`. At [ArchitectureChannels.cs:210](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureChannels.cs#L210), `cards.ToDictionary(c => c.Id, ...)` throws `System.ArgumentException` (`An item with the same key has already been added`), which is not caught by `Consider` or the compiler and escapes as `internal/unclassified`. In upstream Node, `new Map(cards.map(...))` overwrites the duplicate key, `validatesCandidateScene` rejects the folded scene on `architecture/duplicate-component-id`, `measuredChannels()` returns `null`, and the render fails cleanly with `architecture/duplicate-component-id`.
- **Fix:** Populate `degree` with an indexer loop (matching `boxes.Set` on line 208 and `order[nodes[i].Id] = i` in `SideChannels.Side`):
```csharp
var degree = new Dictionary<string, int>(StringComparer.Ordinal);
foreach (var c in cards) degree[c.Id] = connections.Count(e => e.Str("from") == c.Id || e.Str("to") == c.Id);
```
- **VERIFIED**

---

## Direct Answers to the Questions

### 1. Plan-round findings
1. **`LayeredRouting` omitted / not ready for tiers:** **FIXED** — [LayeredRouting.cs:595](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredRouting.cs#L595) falls back to `LayeredText.LabelStation(edge, !narrow && span < 204 ? span : 0)`, and [LayeredPlacement.cs:198-204](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/LayeredPlacement.cs#L198-L204) passes `FrameBounds` frames (with `lane: false` whenever `boundaries.Count == 0`, so `OuterLane` never runs on an empty `entries`).
2. **`Box.ChannelRows` missing / dropped on copy:** **FIXED** — added at [Geometry.cs:50](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/Geometry.cs#L50), stored on `wrappedRows` and copied in `MeasureComponent` ([ArchitectureCompiler.cs:315,445,517](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L315)), and preserved in [PlacementCandidates.Shared.cs:18](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/PlacementCandidates.Shared.cs#L18), [ArchitectureStructuredPasses.cs:155](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureStructuredPasses.cs#L155), [ArchitectureValidation.cs:443](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureValidation.cs#L443), [CompressFrames.cs:85](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/CompressFrames.cs#L85), and [HubTrunks.cs:57,204](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/HubTrunks.cs#L57).
3. **`prepared.channelFont` `null` vs default `11`:** **FIXED** — `PreparedPlacement.ChannelFont` defaults to `11` ([PeerColumns.cs:7](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/PeerColumns.cs#L7)), `CompileFrameChannel` passes `composition.ChannelFont` directly ([FrameChannelPlacement.cs:151](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/FrameChannelPlacement.cs#L151)), and [ArchitectureCompiler.cs:247](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L247) assigns `prepared.ChannelFont` without `?? 11`.
4. **`LabelBox` separate from `Station`; `Trunks` / `ChannelFont`:** **FIXED** — `LabelBox` added on `RoutedPath` ([Routing.cs:28](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/Routing.cs#L28)) and `SceneRoute` ([ArchitectureComposition.cs:15,532-534](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L532-L534)) without overwriting `Leading`; `ChannelFont` on `ArchScene` ([ArchitectureComposition.cs:25](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureComposition.cs#L25)); `hasTrunks` on `ArchitectureCompiler` ([ArchitectureCompiler.cs:79,267,278,280](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L267) and [FrameChannelPlacement.cs:138](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/FrameChannelPlacement.cs#L138)).
5. **`TryHubTrunks` gating, uncloned `CompileFrameChannel`, nullable `TryCreate`:** **FIXED** — `TryHubTrunks` gated on `strategy is null or "balanced-hub"` ([ArchitectureCompiler.cs:266](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L266)); `CompileFrameChannel` reuses `ctx` directly ([FrameChannelPlacement.cs:151](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/FrameChannelPlacement.cs#L151)) and `ArchitectureCompiler` copies `prepared.Boxes` into its own `components` map ([ArchitectureCompiler.cs:170](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L170)); `TryCreate` catches private `NotPlacedException` ([ArchitectureCompiler.cs:97-101](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L97-L101)).
6. **Build order and prerequisite edits (`SideChannels`, `DepthFirstOrder`, visibility):** **FIXED** — `ChannelCorner` and `StartCorner`/`EndCorner` on [SideChannels.cs:13,37-38](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/SideChannels.cs#L13), `BackwardEdges` on [RankPlanners.cs:659](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RankPlanners.cs#L659), and `internal` on `FrameConflicts` and `RefitBoxesToMargin`.

### 2. Unreached conditions (`conditions-unreached.txt`) vs upstream
None of the 432 unreached outcomes differ in meaning from upstream across `RankPlanners` (204), `FrameChannelPlacement` (53), `PeerColumns` (33), `DependencyColumns` (19), `ComponentRanks` (20), `ArchitectureCompiler` (28), `ArchitectureChoice` (20), `LayeredText` (16), `JsMath` (15), `ArchitectureChannels` (9), `LayeredPlacement` (6), `ArchitectureBoundaries` (3), `ArchitectureRenderer` (3), `ArchitectureComposition` (1), `ArchitectureInitialPlacement` (1), or `ArchitectureOutput` (1). Operators, bounds, sort targets/stability (`Js.Sort`), falsy-zero handling (`IsNonZero`, `NaN` vs `undefined`), and loop mutations match upstream throughout.

### 3. Ordinary documents reaching unreached conditions
1. **No-boundary automatic showcase reaching `canFold` / `NeedsTextChannels(planned) == true`** ([ArchitectureCompiler.cs:276-278](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L276-L278), [ArchitectureChannels.cs:18,204,211,226,269,320](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureChannels.cs#L18)): 5 components and 4 connections (tree, so `tiers` is empty and `Consider("automatic")` runs `canFold`); the 75-char `sublabel` forces `MinimumNodeTextWidth(sublabel, 6) ≈ 270 > 248`.
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Storage Pipeline", "output": "storage.html", "quality_profile": "showcase" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Web App", "sublabel": "Browser UI", "tag": "Edge" },
    { "id": "api", "type": "backend", "label": "Orders API", "sublabel": "REST gateway", "tag": "Core" },
    { "id": "worker", "type": "backend", "label": "Ingest Worker", "sublabel": "Batch loader", "tag": "Core" },
    { "id": "db", "type": "database", "label": "Primary DB", "sublabel": "PostgreSQL 16 primary cluster with streaming read replicas and WAL archival", "tag": "Data" },
    { "id": "archive", "type": "cloud", "label": "Cold Archive", "sublabel": "Object store", "tag": "Data" }
  ],
  "connections": [
    { "from": "web", "to": "api", "label": "HTTPS" },
    { "from": "api", "to": "worker", "label": "Enqueue" },
    { "from": "worker", "to": "db", "label": "Write" },
    { "from": "db", "to": "archive", "label": "Snapshot" }
  ]
}
```
2. **Automatic showcase reaching `WrapOverfullCards` widening a card to `340`** ([ArchitectureCompiler.cs:307,310-313](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L307-L313)): 6 components and 8 connections so `tiers.Count > 0`; `gateway`'s 77-char title wraps to 4 lines at width `248`/`256` (so all tier `TierCards` calls return `null` and `alternatives` runs `WrapOverfullCards`, where the first `StackCardRows(card, 14)` fails and the retry at `card.Width = 340` fits in 3 lines).
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Settlement Platform", "output": "settlement.html", "quality_profile": "showcase" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Merchant Portal" },
    { "id": "mobile", "type": "frontend", "label": "Mobile POS" },
    { "id": "gateway", "type": "backend", "label": "Enterprise Multi-Region Payment Settlement and Ledger Reconciliation Platform" },
    { "id": "auth", "type": "security", "label": "Auth Service" },
    { "id": "ledger", "type": "database", "label": "Ledger DB" },
    { "id": "notify", "type": "messagebus", "label": "Notifications" }
  ],
  "connections": [
    { "from": "web", "to": "gateway", "label": "HTTPS" },
    { "from": "mobile", "to": "gateway", "label": "HTTPS" },
    { "from": "gateway", "to": "auth", "label": "Verify" },
    { "from": "gateway", "to": "ledger", "label": "Post" },
    { "from": "gateway", "to": "notify", "label": "Emit" },
    { "from": "auth", "to": "ledger", "label": "Audit" },
    { "from": "notify", "to": "web", "label": "Alert" },
    { "from": "notify", "to": "mobile", "label": "Push" }
  ]
}
```
3. **Frame channel proposed by `FrameChannelPlacement` and rejected by `CompileFrameChannel`** ([FrameChannelPlacement.cs:146-179](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/FrameChannelPlacement.cs#L146-L179)): extends `v350-a92897` with a third region `Archive` directly beneath `Data` (7 connections, still taking `"automatic"`). `FrameChannelPlacement` proposes shifting `Data` down to widen the `Apps`–`Data` channel for `api -> job`, pushing `Data`'s bottom rim into `Archive`'s clearance/label/frame so `CompileFrameChannel` rejects it.
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": {
    "title": "Job processing",
    "output": "jobs-archive.html",
    "quality_profile": "showcase",
    "engineering_profile": "deployment-ownership"
  },
  "components": [
    { "id": "web", "type": "backend", "label": "web", "sublabel": "Service", "tag": "Team" },
    { "id": "auth", "type": "backend", "label": "auth", "sublabel": "Service", "tag": "Team" },
    { "id": "api", "type": "backend", "label": "api", "sublabel": "Service", "tag": "Team" },
    { "id": "job", "type": "backend", "label": "job", "sublabel": "Service", "tag": "Team" },
    { "id": "queue", "type": "backend", "label": "queue", "sublabel": "Service", "tag": "Team" },
    { "id": "worker", "type": "backend", "label": "worker", "sublabel": "Service", "tag": "Team" },
    { "id": "archive", "type": "database", "label": "archive", "sublabel": "Cold store", "tag": "Team" }
  ],
  "connections": [
    { "from": "web", "to": "auth", "label": "Login" },
    { "from": "auth", "to": "api", "label": "Check" },
    { "from": "api", "to": "job", "label": "Start" },
    { "from": "job", "to": "queue", "label": "Submit" },
    { "from": "queue", "to": "worker", "label": "Claim" },
    { "from": "api", "to": "queue", "label": "Push" },
    { "from": "job", "to": "archive", "label": "Snapshot" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Apps", "wraps": ["web", "auth", "api"] },
    { "kind": "region", "label": "Data", "wraps": ["job", "queue", "worker"] },
    { "kind": "security-group", "label": "Private", "wraps": ["web"] },
    { "kind": "region", "label": "Archive", "wraps": ["archive"] }
  ]
}
```
4. **Backward `approach` from `writerOfAll` in `FrameEntryOf`** ([RankPlanners.cs:466-470](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/RankPlanners.cs#L466-L470)): single source `client`, an emphasized fork at `router` (`router -> writer` and `router -> audit`) that hides `writer` from the forward `MainChain`, and two sink frames all fed by `writer` (`Alerts` is a private fan, `Stores` also receives from `audit`).
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Event Fanout", "output": "fanout.html", "quality_profile": "showcase" },
  "components": [
    { "id": "client", "type": "external", "label": "Client" },
    { "id": "router", "type": "backend", "label": "Router" },
    { "id": "audit", "type": "backend", "label": "Audit" },
    { "id": "writer", "type": "backend", "label": "Dispatcher" },
    { "id": "email", "type": "messagebus", "label": "Email" },
    { "id": "sms", "type": "messagebus", "label": "SMS" },
    { "id": "ledger", "type": "database", "label": "Ledger" },
    { "id": "archive", "type": "database", "label": "Archive" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Alerts", "wraps": ["email", "sms"] },
    { "kind": "region", "label": "Stores", "wraps": ["ledger", "archive"] }
  ],
  "connections": [
    { "from": "client", "to": "router", "label": "Submit", "variant": "emphasis" },
    { "from": "router", "to": "writer", "label": "Dispatch", "variant": "emphasis" },
    { "from": "router", "to": "audit", "label": "Log", "variant": "emphasis" },
    { "from": "writer", "to": "email", "label": "Send" },
    { "from": "writer", "to": "sms", "label": "Text" },
    { "from": "writer", "to": "ledger", "label": "Record" },
    { "from": "writer", "to": "archive", "label": "Store" },
    { "from": "audit", "to": "ledger", "label": "Verify" },
    { "from": "audit", "to": "archive", "label": "Copy" }
  ]
}
```
5. **`PeerColumns.Facing` reversing outer framed banks when `nodes[0]` lands in `sides[1]`** ([PeerColumns.cs:89](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/PeerColumns.cs#L89)): no `emphasis` edges (so `nodes[0]` stays `web`), two hubs (`svc1`, `svc2`) in `Services` sharing 3 sinks in `Stores`, and 4 callers in `Clients` (larger than `Stores`, so sorting by count puts `Clients` at `sides[1]`, triggering `sides.Reverse()`).
```json
{
  "schema_version": 1,
  "diagram_type": "architecture",
  "layout": { "mode": "auto" },
  "meta": { "title": "Shared Services", "output": "facing.html", "quality_profile": "showcase" },
  "components": [
    { "id": "web", "type": "frontend", "label": "Web" },
    { "id": "mobile", "type": "frontend", "label": "Mobile" },
    { "id": "cli", "type": "external", "label": "CLI" },
    { "id": "partner", "type": "external", "label": "Partner" },
    { "id": "svc1", "type": "backend", "label": "Orders" },
    { "id": "svc2", "type": "backend", "label": "Billing" },
    { "id": "db", "type": "database", "label": "Postgres" },
    { "id": "cache", "type": "database", "label": "Redis" },
    { "id": "queue", "type": "messagebus", "label": "Kafka" }
  ],
  "boundaries": [
    { "kind": "region", "label": "Clients", "wraps": ["web", "mobile", "cli", "partner"] },
    { "kind": "region", "label": "Services", "wraps": ["svc1", "svc2"] },
    { "kind": "region", "label": "Stores", "wraps": ["db", "cache", "queue"] }
  ],
  "connections": [
    { "from": "web", "to": "svc1", "label": "Order" },
    { "from": "mobile", "to": "svc1", "label": "Checkout" },
    { "from": "cli", "to": "svc2", "label": "Invoice" },
    { "from": "partner", "to": "svc2", "label": "Settle" },
    { "from": "svc1", "to": "db", "label": "Write" },
    { "from": "svc1", "to": "cache", "label": "Read" },
    { "from": "svc1", "to": "queue", "label": "Emit" },
    { "from": "svc2", "to": "db", "label": "Query" },
    { "from": "svc2", "to": "cache", "label": "Lookup" },
    { "from": "svc2", "to": "queue", "label": "Publish" }
  ]
}
```

### 4. Layout report and repair suggestions on a chosen prepared plan
No — nothing is read empty or stale:
- `router` is `null!`, but `plannedRoutes` holds `prepared.Router`, so `Routes`, `PathFor`, `EndpointRoute`, and `BuildLayoutReport` never touch `router`.
- `automaticPositions` is populated from `prepared.Boxes` ([ArchitectureCompiler.cs:160-163](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L160-L163)); `rawBoundaries` is computed from `components` ([ArchitectureCompiler.cs:203-211](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L203-L211)); `labelBoxes` and multi-line `rect.Ly` are populated from `composition.Labels` ([ArchitectureCompiler.cs:290-295](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L290-L295)); wrapped card sizes live on `components` (`Box.Width`/`Height`/`ChannelRows`); and `CountRoutedPlacementCandidates()` is `0` for tier/peer/dependency plans and adds `inheritedPlacementCandidates` for `CompileFrameChannel` ([FrameChannelPlacement.cs:180](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/FrameChannelPlacement.cs#L180)).
- `ArchitectureRepairs.ValidateWithRepairs` does not run when `choice is not null` ([ArchitectureRenderer.cs:13,32](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureRenderer.cs#L13)), matching upstream ([render-architecture.mjs:250,267](file:///C:/projects/archify/archify/renderers/architecture/render-architecture.mjs#L250)).

### 5. Invalid/malformed automatic showcase inputs reaching the chooser
- **Component without a `label` (or empty `label`):** does **not** reach the chooser; rejected by `SchemaValidator` (`input/schema`, `required: ["id", "type", "label"]`, `minLength: 1`) in `DiagramLoader.Load`.
- **Repeated component ID:** reaches the chooser. `ArchitectureGraph` returns `null` (`tiers` is empty), then `Consider("automatic")` (or fallback `new ArchitectureCompiler(ctx)`) runs; if `boundaries` is empty, all connections are routable non-self-loops, and `NeedsTextChannels(planned)` is `true`, **`ArchitectureChannels.cs:210` throws unhandled `ArgumentException`** instead of Node's `architecture/duplicate-component-id` (Finding 1). Otherwise it is caught and reported as `architecture/duplicate-component-id`.
- **Relationship to a missing card (unknown endpoint ID):** reaches the chooser. `ArchitectureGraph` returns `null`, `CanRoute` is `false` so `canFold` is skipped, and `ValidateArchitecture` throws `ArchifyDiagnosticException` (`architecture/unknown-endpoint`), which is caught cleanly; matches Node.
- **Boundary with an unknown member:** reaches the chooser. `BoundaryHierarchy(..., strict: true)` returns `null`, `canFold` is skipped (`declaredBoundaries.Count > 0`), and `ValidateArchitecture` throws `architecture/unknown-boundary-member`, caught cleanly; matches Node.
- **Boundary with a repeated member / repeated boundary:** both reach the chooser. `BoundaryHierarchy(..., strict: true)` returns `null` (`tiers` is empty), `Consider("automatic")` runs and succeeds (or rejects via caught diagnostics); `FrameChannelPlacement` handles repeated members (`ToHashSet`) and repeated boundaries (`Shares`, distinct `AuthoredIndex`) without throwing; matches Node.

### 6. What the chooser catches
Exact match with upstream: `Consider` ([ArchitectureChoice.cs:141](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureChoice.cs#L141)), `TryFrameChannel` ([ArchitectureChoice.cs:205](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureChoice.cs#L205)), and `SceneValidationDiagnostics` ([ArchitectureCompiler.cs:492](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L492)) catch only `ArchifyDiagnosticException` with `Diagnostics.Count > 0`, letting all other exceptions propagate. `TryCreate` ([ArchitectureCompiler.cs:97-101](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Architecture/ArchitectureCompiler.cs#L97-L101)) catches only its private `NotPlacedException`, thrown exclusively at upstream's two `return null` exits (memo hit and unplaced banks).

### 7. Diagrams that are not both showcase and automatic, and shared `Geometry` / `SideChannels`
No unintended behavior change. `Choose` and `TryFrameChannel` return `null` unless `QualityOf(ctx) == "showcase"` (and `AutomaticGeometry` for `TryFrameChannel`/alternatives), `canFold` requires `qualityProfile == "showcase"` and `inferredStructure`, and `LayeredRouting.cs:595` (`stations.Get(edge) ?? LayeredText.LabelStation(...)`) is never reached for labelled adaptive-grid edges because `Grid.PlanGrid` already populates `stations` for every labelled edge (and matches upstream [layered-routing.mjs:503](file:///C:/projects/archify/archify/renderers/architecture/layered-routing.mjs#L503)). The only changes in `Geometry.cs` (`Box.ChannelRows`) and `SideChannels.cs` (`ChannelCorner`, `ChannelTrack.StartCorner`/`EndCorner`) are unused additive properties defaulting to `null`; nothing in ERD, class, sequence, or lifecycle reads or writes them.

### 8. Thread safety and repeated use
Clean. No mutable static state, cache, or memo outlives a single render: `placementCache` is local to `Choose`, `seen` / `plans` live on per-call `LayeredPlacement` instances, `wrappedRows` and `inheritedPlacementCandidates` live on per-compile `ArchitectureCompiler` instances, and all new static fields (`EntryLanes`, `WideEntryLanes`, `Fonts`, `Gaps`, `Insets`, `JsMath` constants, generated regexes) are immutable and never mutated.

BLOCKING: 1, SHOULD-FIX: 0, ACCEPTED-RISK: 0
