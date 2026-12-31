# PORT-056: architecture router and authored positions at v3.5.0 (chain card C7)

**Goal:** port what changed between v3.3.5 and v3.5.0 in `renderers/architecture/` for diagrams with authored positions, with the router that
ERD and class also use. Branch `repin-350`, red by design. This card turns its 133 red tests green
(`.superpowers/sdd/2026-12-31-port049/red-list.md`, "C7") and turns no green test red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-31-port055-lifecycle-350.md`.

**The upstream diff is the list of work, not the table below.** Every hunk of the files named here is ported, except the hunks the last
section gives to a later card.

## Files

| # | Upstream (`renderers/architecture/`) | Port (`Architecture/`) | What |
|---|---|---|---|
| 1 | `routing.mjs` | `Routing.cs` | corner radius 12 and clamp as options (`roundedRoute`); one grid search generator with corridors over the obstacle limit; `acceptsBypass`, `reservedSides`, `preferredCandidates`, `spaciousLabels`, `alignFacingCorridors`; bounds tests before the pairwise loops; candidate pairs with their distance and geometry; the first pair tried before the others are sorted |
| 2 | `routing-readability.mjs` | `RoutingReadability.cs` | facing corridors: lanes clamped to the shared overlap and cut by occupied ports; the straightening repeats until nothing changes; costs with a bound |
| 3 | `routing-finished.mjs` | `RoutingFinished.cs` | frame runs with a side and a wider gap for labelled exits; `repeat`; bypass repairs (`checkBypasses`, grazes); duplicates found by coordinates before the budgets; `repairFinishedRoutes` returns whether it changed something |
| 4 | `routing-geometry.mjs` | `RoutingGeometry.cs` | `clearsBypass`, `parallelOutlineRuns`, the caption box from `wrapped-lines` |
| 5 | `architecture-route-refinement.mjs`, `junction-placement.mjs`, `label-spacing-placement.mjs` | same names | `clearBypasses`; the vertical shaft past a neighbour |
| 6 | `architecture-boundaries.mjs` | `ArchitectureBoundaries.cs` | titles: roomy rails, wrapped titles, arrowheads, the bottom rail; nested frames with a gap of 18; frames that stay on the canvas |
| 7 | `architecture-composition.mjs` | `ArchitectureComposition.cs`, `ArchitectureMeasures.cs` | card text through `nodeLabelLayout` with a wrapped detail row; stacked edge captions; the wider test for scalable label text; outline runs; captions kept off drawn strokes by shaft and band; markers at the drawn scale for the titles; the text floor by projected size |
| 8 | `architecture-compiler.mjs` | `ArchitectureCompiler.cs` | everything a diagram without `layout` reaches: `tone` in the legend, the capacity size of a card, the middle baseline of a stacked caption |
| 9 | `architecture-placement.mjs` | `ArchitecturePlacement.cs` | `simplifyFinishedComposition` runs for authored positions too: the early return with too many blocked routes, blocked labels, the repeated first pass, the second pass after a repair |
| 10 | `architecture-output.mjs`, `render-architecture.mjs` | `ArchitectureOutput.cs`, `ArchitectureRenderer.cs` | drawing through `NodeCard`, `ConnectorStyle` (port dots, junctions, chevrons, pills), boundary ids, wrapped and straddling titles, region tones |
| 11 | `architecture-validation.mjs` | same name | duplicate boundary ids, the checks per card row, one effective quality profile for every gate; the two route advisories (`architecture/outline-run`, `architecture/label-drift`) as warnings of a drawn diagram |

Upstream deleted `labels.mjs` (compatibility re-exports); `Labels.cs` goes too. `grid-crossings.mjs` is imported by ERD and class only and comes
with them (PORT-060, PORT-061).

## Points to get right

- **ERD and class call `createRouter` with other options.** Defaults stay as upstream has them (radius 8, clamp 0.5, no corridor alignment), so
  the green ERD and class rows stay green.
- **Upstream keeps two caches keyed by the point array** (`route-shape-cache`). Results do not depend on them.
- **`reciprocal` and the inferred sides are cached per connection**, the sides only without a side resolver of the caller.
- **`Set` of numbers keeps insertion order** and joins `0` and `-0`; the sorts are stable.
- **The router replay compares** the points, the sides, the callbacks and their order. The port has no metrics counters; the order of the grid
  attempts shows only in the result.
- **The router fixture had to change:** upstream passes a callback as the fifth argument of `simplifyFinishedRoutes` on the second pass, and
  the capture took it for an answer. It now records that a callback was given, and the callback's own answers.

## Later cards

Everything behind `automaticGeometry(arch)`, `layout.mode: auto`, inferred positions or grid columns: `tryGridRoutes`, the adaptive pitch,
`layered-*` and the adaptive grid's card style (PORT-057); `hub-trunks`, `clearBypasses`, the caption passes and the placement of
`layout.mode: auto` with its reader fonts (PORT-058); the chooser, the frame channels and `data-reader-fit-cards` (PORT-059). Layout report v2 is
PORT-065. `layout.mode: auto` counts as automatic even when every component has `pos` (reader fonts, hub trunks, frame titles): PORT-058. The `adaptiveGrid` branches that sit inside code of this card are written already; the flag stays false until PORT-057.

## Proof

- The red rows of the red list; the router replay compares every call.
- The documents that the upstream tests compile, random edits and random documents with authored positions, drawn or refused as by Node.
- Each new condition switched once in one build; a small set of seeds in `tools/v350-seeds/C7.json`.
- The full suite without Browser against the state after PORT-055.

## Steps

- [ ] Rows 1 to 5: router.
- [ ] Rows 6 to 11: boundaries, composition, compiler, drawing, validation.
- [ ] Gemini plan round, decisions.
- [ ] The corpus comparison and the condition check; seeds where needed (one shared and one full capture).
- [ ] Full suite; Gemini implementation round; one commit; card, summary row, handoff.
