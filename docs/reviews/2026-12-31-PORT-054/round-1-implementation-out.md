### Findings

None. The port in [SequenceRenderer.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs) matches upstream [render-sequence.mjs](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs) v3.5.0 across layout, self-messages, notes, phase titles, validation, schedule repair, drawing, and the second `clearBars: false` evaluation.

---

### Answers to Questions

#### 1. Plan-round findings status
1. **BLOCKING (four omitted upstream ranges)** — **FIXED**.
   - Legend `return` dash `"4,4"`: [SequenceRenderer.cs:653](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L653) (`LegendCatalog`).
   - `RouteBottom` in `MessageBottom`, `contentBottom`, and `timelineRequiredHeight`: [SequenceRenderer.cs:885-899](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L885-L899), [L1426-1427](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1426-L1427).
   - Self-message `MessageRouteBox`: [SequenceRenderer.cs:1525-1531](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1525-L1531).
   - Self-message `MessagePath` returning `geometry.Points`: [SequenceRenderer.cs:1803-1807](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1803-L1807).
   - Plan table updated (row 14 of [2026-12-31-port054-sequence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port054-sequence-350.md#L29)).
2. **SHOULD-FIX (`activationBars` before `SelectNoteFontSize`)** — **FIXED**.
   - [SequenceRenderer.cs:882-883](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L882-L883) builds `activationBars` from `participantIndexById`/`ParticipantX` immediately before `noteFontSize = SelectNoteFontSize()`.
3. **SHOULD-FIX (`originalNotes` truthiness in `MapScheduleBoundaries`)** — **FIXED**.
   - [SequenceRenderer.cs:358-359, 384, 397, 402](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L358-L402) and [L451, 579, 2403](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L451) use nullable `List<Rect?>? originalNotes = null`, test `originalNotes is not null` (so `[]` gives `separation = 8`), and include `original >= lower + steps[i]`.
4. **SHOULD-FIX (row 13 dropped-`viewBox` condition and order)** — **FIXED**.
   - [SequenceRenderer.cs:544-586](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L544-L586) runs one-edge repair → dropped `meta.viewBox` on `PredictedFixedWidthOverflow` with unconditional `return` → joint schedule, matching upstream `supportedFixes` handling per branch; plan row 13 matches.

---

#### 2. The 23 uncovered conditions (comparison vs upstream & reachability)

All 23 conditions are **right by reading** and match their upstream lines 1-to-1:

| # | Condition | Port vs Upstream | Reachable by an ordinary schema-valid document? |
|---|---|---|---|
| 1a | `Verify`: equal-row rejection | [L462](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L462) = [L2342](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L2342) | **No** (defensive): every caller of `Verify` either rejects `gap <= 0` in `keepsOrder`, leaves `messages` unchanged, or uses `ProposeSchedule` whose `MinimumRowGap` + subpixel guard prevents `gap == 0`. |
| 1b | `Verify`: `PreservesMessageRegions` | [L490-492](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L490-L492) = [L2367-2368](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L2367-L2368) | **Yes** (JSON below: moving a later message lets an earlier compact note un-compact and cross `segments[0].to`). |
| 2a | Dropped `viewBox`: return on non-vertical error | [L577](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L577) = [L2424](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L2424) | **Yes** (6 participants with 25-char label fitting on `viewBox: [1400, 1000]` that overflows auto `1085px`, plus two close messages); mutating 2a alone is masked by 2b's unconditional `return`. |
| 2b | Dropped `viewBox`: unconditional return when unverified | [L585](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L585) = [L2434](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L2434) | **Yes** (same document); mutating 2b alone is masked because `Verify` calls `ArtifactChecker.Check`, which rejects fixed `viewBox` with `predictedFixedWidthOverflow` in showcase. |
| 3a | `SelfMessageDirection`: `participantCount > 1` | [L1036](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1036) = [L147](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L147) | **No**: `sequence.schema.json` requires `participants.minItems: 2`. |
| 3b | Compact canvas: `candidate < RowWidth(box)` | [L1098](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1098) = [L218](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L218) | **No**: for `participantCount <= 3` and `candidate ∈ {560,640,720,800,920}`, `RowWidth(box) <= 682` (and `475 <= 560` at 560) never exceeds `candidate`. |
| 4 | `NoteLayoutFor`: no compact note for simultaneous self-calls with notes | [L1410](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1410) = [L612](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L612) | **Yes** (JSON below; removing it turns a `note-overlap` failure into a passing SVG). |
| 5a | `MessageLabelBox`: `geometry.Self` guard | [L1502](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1502) = [L785](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L785) | **Executed, no observable delta if removed**: for a self-message `geometry.Start == geometry.End`, so the `center` bounds check rejects every bar-shifted slot anyway. |
| 5b | `MessageLabelBox`: `x < 0 \|\| x + width > canvasWidth` | [L1515](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1515) = [L799](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L799) | **Yes** (JSON below; removing it slides a wide `p0 -> p5` label to `x = -12.533` with `center = 165.067 ∈ [114, 706.667]`). |
| 6a | `InteriorTitleSlots`: `!BehindHeaders(inside)` | [L1641](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1641) = [L901](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L901) | **Yes** (JSON below; `segment.from: 110` skips slot `114` and places at `136`). |
| 6b | `PlaceInsideSegment`: `From(frame) < From(segment)` | [L1663](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1663) = [L920](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L920) | **Yes** (outer frame `140..300` pushed inside to `166` by headers + a message at `162`, overlapping inner `162..260` preceded by `142..162`). |
| 6c | `PlaceInsideSegment`: `From(frame) >= To(segment)` | [L1663](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1663) = [L920](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L920) | **Yes** (only when a following `frame` with `frame.from == segment.to` has a `change` mark whose fallback badge straddles `frame.from - 6.5` into `segment`'s interior slot). |
| 6d | `PlaceInsideSegment`: identity vs value (`ReferenceEquals`) | [L1665](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1665) = [L922](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L922) | **Yes** (two duplicate inner segments placed at the same `(x, y)` both in `conflicts`: identity blocks swapping one onto the other, value equality would swap). |
| 6e | `PlaceInsideSegment`: `SafeTitle(other, reserved)` | [L1680](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1680) = [L938](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L938) | **Yes** (`column_fit: "fixed"`, activation bar on `p0` `170..250`, segments `142..180`, `180..300`, `181..260`: `inner`'s reserved title hits the bar, so `SafeTitle(other, reserved)` blocks horizontal sharing). |
| 6f | `PlaceSegmentLabel`: `own ? scene : null` | [L1697](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1697) = [L957](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L957) | **Yes** (`segment-label-overlap` probing `moved` across a narrow gap into an overlapping inner segment; passing `scene` would mutate `originalScene.Placements`). |
| 7a | `MessageFitsAt`: note below `noteFloor` | [L1744](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1744) = [L1021](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1021) | **Yes** (JSON below; removing it emits an invalid `set /messages/1/y to 368` fix). |
| 7b | `SegmentEdgeFitsAt`: `From(moved) < TopY` | [L1756](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1756) = [L1057](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1057) | **Yes** (JSON below; `segment` `60..200` with message at `200` probing `to = 204`). |
| 7c | `SegmentEdgeFitsAt`: `CrowdsLegendFurther(To(moved))` | [L1757](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1757) = [L1059](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1059) | **No**: `ClearMessageEdge` lands at `<= max(routeBottom) + 4`, whereas `contentBottom >= max(routeBottom) + 6`, so `To(moved) > contentBottom` inside `CrowdsLegendFurther` is always false. |
| 8a | `SegmentTitlesFit`: unmoved title vs `movedRects` | [L1789](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1789) = [L1096](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1096) | **Yes** (segment `340..358` with 0 interior slots already stepped 4 times to `y = 230` past a tall-note message at `280`; moving `msg1` to `requiredY = 250` leaves the title unmoved at `230` right on `msg1`'s label `230..248`). |
| 8b | `SegmentTitlesFit`: `placement.Right > viewBox[0] - 48` | [L1793](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1793) = [L1100](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1100) | **Yes** (segment with ~90-char label on `viewBox: [500, 480]` whose title shifts vertically when a message/edge move is probed). |
| 9a | Validation `clearCandidates`: `SplitsLoop` | [L2258](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2258) = [L1564](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1564) | **Yes** (JSON below; removing it lets `clearCandidates` emit a loop-splitting start `from` that passes `Evaluate` in `DiscoverFixes`). |
| 9b | Validation `clearCandidates`: `PhaseBorderCrowdsArrow` | [L2259](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2259) = [L1565-1566](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1565-L1566) | **Yes** (same JSON below: `268..265` crowd the return leg at `264`; without 9b they can consume the 4-candidate cap before a valid candidate is tried). |
| 10 | `RenderParticipant`: tile in `avoid` | [L2549](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2549) = [L1810](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1810) | **No**: `participantW >= 86` and `rightInset <= 26`, so `inside.X - 11 >= x + 40`, always well past the tile's right edge `x + 17`. |

Representative ordinary JSON documents for key directly observable conditions:

- **Condition 1b (`Verify` `PreservesMessageRegions` via compact→non-compact note growth):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Compact note un-compacts", "output": "compact.html", "quality_profile": "showcase" },
  "participants": [
    { "id": "a", "type": "backend", "label": "A" },
    { "id": "b", "type": "backend", "label": "B" },
    { "id": "c", "type": "backend", "label": "C" },
    { "id": "d", "type": "backend", "label": "D" }
  ],
  "segments": [{ "from": 160, "to": 204, "label": "Auth" }],
  "messages": [
    { "from": "a", "to": "b", "y": 180, "label": "check", "note": "Retry token check before commit to session store x" },
    { "from": "a", "to": "d", "y": 218, "label": "sync" },
    { "from": "a", "to": "b", "y": 225, "label": "save", "note": "Validate session token before committing!" }
  ]
}
```

- **Condition 4 (`NoteLayoutFor` no compact note for simultaneous self-calls with notes):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Simultaneous self notes", "output": "sim.html", "quality_profile": "showcase" },
  "participants": [
    { "id": "left", "type": "backend", "label": "Left" },
    { "id": "right", "type": "backend", "label": "Right" }
  ],
  "messages": [
    { "from": "left", "to": "left", "y": 180, "label": "retry", "note": "Retry active session checks before releasing the exclusive locks" },
    { "from": "right", "to": "right", "y": 180, "label": "flush", "note": "ok" },
    { "from": "left", "to": "right", "y": 266, "label": "done", "note": "Validate the active session token before committing!!" }
  ]
}
```

- **Condition 5b (`MessageLabelBox` slot outside canvas `x < 0`):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Slot outside canvas", "output": "slot.html", "quality_profile": "showcase" },
  "participants": [
    { "id": "p0", "type": "backend", "label": "P0" },
    { "id": "p1", "type": "backend", "label": "P1" },
    { "id": "p2", "type": "backend", "label": "P2" },
    { "id": "p3", "type": "backend", "label": "P3" },
    { "id": "p4", "type": "backend", "label": "P4" },
    { "id": "p5", "type": "backend", "label": "P5" },
    { "id": "p6", "type": "backend", "label": "P6" }
  ],
  "activations": [
    { "participant": "p2", "from": 170, "to": 230 },
    { "participant": "p4", "from": 170, "to": 230 }
  ],
  "messages": [
    { "from": "p0", "to": "p5", "y": 200, "label": "Dispatch normalized telemetry batch across partition" }
  ]
}
```

- **Condition 6a (`InteriorTitleSlots` `!BehindHeaders(inside)`):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Header clearance", "output": "hdr.html", "quality_profile": "showcase" },
  "participants": [
    { "id": "a", "type": "backend", "label": "A" },
    { "id": "b", "type": "backend", "label": "B" }
  ],
  "segments": [{ "from": 110, "to": 220, "label": "Boot" }],
  "messages": [{ "from": "a", "to": "b", "y": 190, "label": "ping" }]
}
```

- **Condition 7a (`MessageFitsAt` note below `noteFloor`):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Note floor", "output": "floor.html", "quality_profile": "standard", "viewBox": [560, 480], "legend": { "mode": "hidden" } },
  "participants": [
    { "id": "a", "type": "backend", "label": "A" },
    { "id": "b", "type": "backend", "label": "B" }
  ],
  "messages": [
    { "from": "a", "to": "a", "y": 298, "label": "first" },
    { "from": "a", "to": "a", "y": 350, "label": "second", "note": "Retry active session checks before releasing the exclusive lock" }
  ]
}
```

- **Condition 7b (`SegmentEdgeFitsAt` `From(moved) < TopY`):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Start above topY", "output": "topy.html", "quality_profile": "showcase" },
  "participants": [
    { "id": "a", "type": "backend", "label": "A" },
    { "id": "b", "type": "backend", "label": "B" }
  ],
  "segments": [{ "from": 60, "to": 200, "label": "Boot" }],
  "messages": [{ "from": "a", "to": "b", "y": 200, "label": "go" }]
}
```

- **Conditions 9a & 9b (`clearCandidates` `SplitsLoop` and `PhaseBorderCrowdsArrow`):**
```json
{
  "schema_version": 1,
  "diagram_type": "sequence",
  "meta": { "title": "Covered title near loop", "output": "loop.html", "quality_profile": "showcase" },
  "participants": [
    { "id": "a", "type": "backend", "label": "A" },
    { "id": "b", "type": "backend", "label": "B" }
  ],
  "segments": [{ "from": 269, "to": 295, "label": "Phase" }],
  "messages": [
    { "from": "a", "to": "b", "y": 162, "label": "init" },
    { "from": "a", "to": "b", "y": 192, "label": "auth" },
    { "from": "a", "to": "a", "y": 222, "label": "retry", "note": "Wait for the backoff window before trying the call again." }
  ]
}
```

---

#### 3. `AdjustedForBars` and the second evaluation
No mismatch. Every pre-failure call site that can set `AdjustedForBars` matches upstream in both presence and guard/short-circuit order:
1. `AutomaticCanvasWidth()` → `FitsGap` ([L1111](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1111) vs [L238](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L238))
2. `SelectNoteFontSize()` → `LargerNotesLoseClearance()` → `NoteObstacles` ([L1357-1358](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1357-L1358) vs [L534-535](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L534-L535))
3. `NoteLayoutFor()` → `Crowded()` → `NoteObstacles(other, null)` ([L1414](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1414) vs [L614](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L614))
4. `originalScene = SegmentLabelScene(messages)` ([L948](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L948) vs [L868](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L868))
5. `ValidateSequence()` → `self-message-overlap` and `note-overlap` → `discoverFixes && MessageFitsAt(...)` (`CanShareScheduleRow`, `NoteLayoutFor(moved)`, `MessageRects(moved)`, `MessageRects(other)`, `SegmentLabelScene(candidate)` — [L1748, 1767, 1772](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1748-L1772) vs [L1027, 1042, 1048](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1027-L1048))
6. `ValidateSequence()` → `labelRects` ([L2059](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2059) vs [L1345](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1345))
7. `ValidateSequence()` → `note-overlap` → `NoteObstacles(other, ...)` ([L2126](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2126) vs [L1425](file:///C:/projects/archify/archify/renderers/sequence/render-sequence.mjs#L1425))

Post-failure calls (`CanShareScheduleRow` in `AddVerifiedSchedule`, `ProposeSchedule`, `MessageLabel`, `NoteBackdrop`) run after the retry decision in both.

---

#### 4. Diagnostic order and key order in `subject` / `evidence`
No path builds them in a different order. Checked every emission in `ValidateSequence` and every new/changed code:
- `sequence/self-message-timeline` ([L1927-1940](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1927-L1940)): `subject` = `diagramType, path, from, to`; `evidence` = `y, minimumY, maximumY, loopHeight[, requiredViewBoxHeight]`.
- `sequence/self-message-space` ([L1947-1955](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L1947-L1955)): `subject` = `diagramType, path, from, to`; `evidence` = `outerX, boundaryX, direction, labelWidth`.
- `sequence/self-message-overlap` ([L2002-2016](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2002-L2016)): `subject` = `diagramType, path, from, to`; `evidence` = `[earlierMessage, ]routeBottomY, y, requiredY`.
- `sequence/note-overlap` ([L2131-2152](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2131-L2152)): `subject` = `diagramType, message, path, from, to`; `evidence` = `lines, note, blocker(message, path, y, kind, bounds)[, requiredY]`.
- `sequence/segment-title-overlap` ([L2204-2222](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2204-L2222)): `subject` = `diagramType, collection, index, segment, path, otherPath`; `evidence` = `part, path, segmentPath, bounds, other(...)`.
- `sequence/segment-message-border-run` ([L2185-2198](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Sequence/SequenceRenderer.cs#L2185-L2198)): `subject` = `diagramType, collection, index, path`; `evidence` = `[segmentLabel, ]edge, borderY, messageIndex[, messageLabel], messageY, minimumClearancePx`.

---

#### 5. Schema-valid odd values
None of the seven cases gives a different result than Node:
- **Fractional / equal `y` values**: `Js.Round`, `Js.Num`, stable `Js.Sort`, `PhaseBorderCrowdsArrow`, `SetMessageY` integer-only regex, `GroupScheduleRows`, and `MapScheduleBoundaries` match upstream.
- **Segment with `to <= from`**: emits `layout/constraint` (skipping `AddVerifiedSchedule`), `InteriorTitleSlots` breaks on attempt 0, `MostlyInFrame` is false, `SegmentEdgeFitsAt` rejects `From >= To`, and `clearCandidates` uses the same `candidate >= To` check.
- **Empty note `""`**: `Note(message)` checks `.Truthy()` (false for `""`), matching JS `!message.note` / `message.note ? ...` everywhere.
- **Participant without messages**: included identically in `participantCount`, `AutomaticCanvasWidth`, `ValidateSequence`, and `RenderSvg`.
- **Duplicate segments**: `TitleScene.Placements` keys by `JsonObject` reference, `PlaceInsideSegment` compares `SegmentPlacement` by `ReferenceEquals`, `Js.Sort` is stable, and `MapScheduleBoundaries` merges identical `double` boundary keys identically.
- **Activation outside timeline**: `contentBottom` filters `to > from`, `activationBars` includes all known participants, and `ValidateSequence` emits `sequence/activation-start` and/or `sequence/timeline-height` in the same order with the same `ExceedsTimelineHeight` and `requiredViewBoxHeight`.

---

#### 6. State kept between two evaluations or two renders
None that affects behavior:
- **Between renders**: `Archify.cs` allocates a fresh `SequenceRenderer` and `RenderContext` (`DiagnosticSink`, `LocaleCatalog`, `BrandMarkResolver`) per render; the only `static` fields on `SequenceRenderer` are immutable (`VerticalProblems`, `LegendCatalog`, compiled `setMessageY` regex).
- **Between evaluations within one render** (e.g., `clearBars: true` → `clearBars: false`, or repair probes): each `Evaluate` constructs a fresh `Scene` (`noteLayouts`, `originalScene`, `sortedArrowYs`, `SegmentClearCandidates`, `AdjustedForBars`, `ExceedsTimelineHeight`) and runs `ValidateSequence` + `RenderLegend` inside `ctx.Diagnostics.WithIsolatedRecording`, which restores the sink on exit. `ctx.Brands` retains cloned participant `JsonObject` references in `resolvedByNode` until the render finishes (whereas upstream uses a `WeakMap`), which is unobservable because each clone is a distinct object reference and `RenderContext` is discarded after `Render` returns.

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 0
