# v3.5.0 seeds (PORT-050)

Inputs for behaviour of archify v3.5.0 that no older fixture reaches. `node tools/capture-fixtures.mjs` renders each one
with Node and writes `tests/fixtures/diagrams/v350-<name>.<type>.json` plus its golden: the `<svg>` element
(`tests/goldens/v350-svg/`) or, for a seed with `fails`, the CLI's JSON diagnostics (`tests/goldens/v350-diagnostics/`).
The rows join `v335-svg-manifest.json` and `v335-diagnostics-manifest.json`; `ParityTests` reads both.

One file per chain card of the PORT-049 plan: the card that turns the rows green (`C4` = PORT-053 … `C15` = PORT-064).
A seed is `{type, name, source, reach, fails?, warns?, doc}` (`warns`: drawn, and its warnings are compared too); `reach` is a regex on the SVG, or on a diagnostic code.

**How they were picked.** Every document upstream's own test suite hands to a renderer was collected (about 4,400) and
rendered under V8 function coverage. A greedy pick then took the fewest documents that run every renderer function the
older fixtures do not, plus the first input for each diagnostic code they never produce. A second pick covers the functions that only
failing documents reached so far: a failing document leaves no drawing to compare. The retry seeds in C13 and C14 come from a random search. `source` names the functions.
The capture checks `reach`, not the coverage: repeat the measurement at the next re-pin.

**After adding a dataflow seed, run the capture twice.** The label-routing recorder (`joint-label-routing.json`) reads the inputs
folder before the seeds are written to it. The recorder of `architecture-router.json` does too: after an architecture seed without
`layout.mode: auto`, a second run with `--shared-only` is enough.

**Not covered**: no document reaches these.

- Only with `ARCHIFY_AUTOMATIC_REFLOW=1`, which the port leaves out (PORT-049 decision 7): `lifecycle/serpentine.mjs`,
  `lifecycle/leader-captions.mjs`, `shared/stacked-routes.mjs`, `sequence/reflow.mjs`,
  `dataflow-compiler.mjs#compileStageCandidate`. (The retry with wider stages in the default path, :82-92, has two seeds.)

- `workflow-compiler.mjs#feedbackFailure`, `workflow-layout.mjs#searchGroupCaptionOrders`,
  `workflow-return-fan.mjs#blockedReturnBranch`.
- `through-lanes.mjs#crowdedFork`: reached by random dataflow documents that were compared with Node once (PORT-062), by no seed.
- Sequence, 20 conditions of `render-sequence.mjs` that change no known document, 15,000 random ones included; the port was read against upstream there.
  Another 32 change some document, and three only a document from the PORT-054 review; those were compared with Node once and have no seed.
- Lifecycle, 12 conditions of `render-lifecycle.mjs`, read against upstream as well. Another 25 were compared with Node once and have no seed.
- Architecture with authored positions, 24 of 95 switched conditions change no known document (7,900 compared with Node): most are early
  returns that only save time; a few need `layout`. Read against upstream. Eight more were compared with Node once and have no seed.
- Architecture grids, 23 of 148 switched conditions change none of the documents tried (1,329 of the 5,116 compared with Node): limits against
  very large drawings, early returns that only save time, and rare corners of the route search. Read against upstream. Eleven more were compared
  with Node once and have no seed.
- Automatic architecture diagrams, 444 of the 1,172 changed conditions that some document reaches: flipping them changes none of the (up to
  nine) documents tried. Most are guards against input that is not valid or limits that only save time. Another 70 were compared with Node
  once and have no seed. 219 of 2,913 outcomes were never reached: such guards, and options of PORT-059. Read against upstream.
- The chooser of showcase architecture diagrams, 246 of the 1,254 conditions that some document reaches: flipping them changes none of the
  (up to seven) documents tried; most are guards and limits. Another 36 were compared with Node once and have no seed. 408 of 3,149 outcomes
  were never reached. Read against upstream, and once more by the PORT-059 implementation review.
- Dataflow, 989 of the 2,567 conditions that some document reaches: flipping them changes none of the (up to six) documents tried; most are
  guards and limits. Another 418 were compared with Node once and have no seed. 427 of 6,220 outcomes were never reached. Read against
  upstream by the PORT-062 implementation review.
- Workflow without `layout.mode`, 744 of the 1,717 conditions that some document reaches: flipping them changes none of the (up to six)
  documents tried; most are guards and limits. Another 139 were compared with Node once and have no seed. Read against
  upstream by the PORT-063 implementation review.
- Workflow with `layout.mode: auto`, 893 of the 1,713 conditions that only such a document reaches: flipping them changes none of the (up to
  five) documents tried; most are guards and limits. Another 216 were compared with Node once and have no seed. Of the 7,600 outcomes of both
  workflow cards, 587 were never reached. Read against upstream by the PORT-064 implementation review.
- Reached at v3.3.5 by a seed in `tools/v335-seeds`, and by no known document since: a simplified class route that is accepted
  (`simplify-accepted`), spread dataflow rows that the check then refuses (`spread-rejected-verifier`).
