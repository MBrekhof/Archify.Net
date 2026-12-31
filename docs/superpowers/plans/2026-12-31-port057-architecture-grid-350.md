# PORT-057: architecture adaptive grid at v3.5.0 (chain card C8)

**Goal:** a `layout.mode: grid` diagram that leaves a pitch or a cell size open is measured and routed as upstream v3.5.0 does it. Branch
`repin-350`, red by design. This card turns its 11 red tests green (`.superpowers/sdd/2026-12-31-port049/red-list.md`, "C8") and turns no green
test red.

**Chain:** `2026-12-31-port049-upstream-350.md` (decisions 1 to 8 there apply). **Model:** `2026-12-31-port056-architecture-router-350.md`.

**The upstream files are the list of work, not the table below.**

## Files

| # | Upstream (`renderers/architecture/`) | Port (`Architecture/`) | What |
|---|---|---|---|
| 1 | `grid.mjs` | `Grid.cs` | `planGrid`: when a grid is adaptive; `cols` from the cells; tracks per column and row with size, gap and start; captions measured with them; the origin. The fixed grid keeps its cell arithmetic, now with inferred `cols` |
| 2 | `grid-metrics.mjs` | `GridMeasures.cs` (the name `GridMetrics` was taken) | card sizes, caption lines at word breaks, station gaps. `cardHeight` waits for PORT-059 |
| 3 | `layered-routing.mjs` | `LayeredRouting.cs` | ports, paths and caption stations of all relationships planned together; frame walls; bypasses. The branches for tiers (`grid` false) are written too, without a caller |
| 4 | `route-exchange.mjs` | `RouteExchange.cs` | one path per relationship, port exchange, untangling, with the budget of 240 retries |
| 5 | `architecture-reading.mjs` | `ArchitectureReading.cs` | text sizes that reach 12 and 10 px on a desktop |
| 6 | `architecture-compiler.mjs` | `ArchitectureCompiler.cs` | the default card size from the tracks; titles are always composed; the router options `spaciousLabels`, `readablePorts`, `spreadLanes`; `tryGridRoutes`: when its scene validates, no other placement pass runs |
| 7 | `architecture-composition.mjs` | `ArchitectureComposition.cs` | a caption at its planned station; `finishFrameTitles` |
| 8 | `architecture-output.mjs` | `ArchitectureOutput.cs` | reader fonts for cards, frame titles and legend; `data-reader-min-text="10"` |

`layered-text.mjs` moves to PORT-059: on a grid every labelled relationship has a measured caption, so `labelStation` is never called, and
nothing else in this card imports the file.

## Points to get right

- **A row number can be any integer.** Tracks are keyed by number, never allocated up to the highest row. `Object.values` of keys from 0 up is
  ascending, and so is the order in which the tracks are made.
- **The layout report spreads the grid object**: a pitch the author left out has no key; `cols`, `origin`, `columns`, `rows` keep upstream's
  key order.
- **`Math.cbrt`** ranks the relationships. V8 uses fdlibm's; `JsMath.Cbrt` is the same code, compared with Node for 1 to 100,000.
- **Sorts are stable and a comparison of 0 falls through** to the emphasis of the relationship.
- **`Infinity` is a value in the exchange** (a blocked pair), and a cost loop stops at `>=`.
- **A route planned by the grid is not a router.** Everything after the constructor reads a `RouteSource`; the general router stays for the
  fallback.
- **The reader fonts also apply to `layout.mode: auto`**, by the same condition. They are written here; those rows turn green with PORT-058 and
  PORT-059.

## Later cards

`hub-trunks`, the automatic placement and its caption passes (PORT-058); the chooser, `prepared`, the text channels, `data-reader-fit-cards`,
`layered-placement` and `layered-text` (PORT-059); layout report v2 (PORT-065).

## Proof

- The red rows of the red list.
- The 47 grid documents that the upstream tests compile, with random edits, and random grids: 5,116 documents, drawn or refused as by Node.
  The build before this card differs on 814 of the first 929.
- Each new condition switched once in one build; a small set of seeds in `tools/v350-seeds/C8.json`.
- The full suite without Browser against the state after PORT-056.

## Steps

- [x] Rows 1 to 8; the comparison with Node.
- [x] Gemini plan round, decisions.
- [x] The condition check; seeds where needed (one shared and one full capture).
- [x] Full suite; Gemini implementation round; one commit; card, summary row, handoff.
