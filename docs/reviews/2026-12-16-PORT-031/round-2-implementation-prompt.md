REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees or the
C:\Projects\Archify.Net-c13-* folders.

# What is reviewed

The implementation of card PORT-031 (chain card C13) on branch `repin-335` of C:\Projects\Archify.Net:
`git diff 271c318..c3255ee -- src/` (about 6,000 upstream lines ported). It ports architecture `layout.mode: "auto"`
from upstream archify v3.3.5 (`C:\projects\archify\archify\renderers\architecture\`). The plan is
`docs/superpowers/plans/2026-12-16-port031-architecture-auto-335.md`; the function map (every ported function with its
upstream file:line) is `.superpowers/sdd/2026-12-16-port031/function-map.md`.

State: all 21 auto rows (`v335-auto*`, `v335-c13-*` in `tests/fixtures/diagrams/v335-svg-manifest.json`,
`v335-diagnostics-manifest.json`, `v335-manifest.json`) are byte-identical to upstream. So review for what those rows
do not reach.

# Be pragmatic

Report only a port line that differs from upstream in a way a realistic `layout.mode: "auto"` architecture (a model's
first draft: 4-20 components, a few boundaries, labelled connections, maybe a pinned card or authored sides) would hit,
drawing a different SVG or different diagnostics than Node. Not wanted: schema-invalid input, NaN, odd unicode,
unreachable branches, style, naming, performance, praise. An empty list is a fine answer.

Focus, in this order:
1. Candidate generators and passes the 21 rows do not exercise: a wrong comparison, a missed `break`/early return, a
   sort without `Js.Sort`'s stable order, `Map`/`Set` iteration order (`JsMap`/`JsSet` vs `Dictionary`/`HashSet`),
   an eager list where upstream's generator is consumed lazily with an early exit and side effects.
2. Router options (`repairAutomaticPorts`, `readablePorts`, `spreadLanes`, `frameClearance`, `separateRuns`,
   `compactFanOutChannels`, `moveLoopsFromSpine`): an option read at the wrong place or with the wrong default.
3. Two documented deviations: task D2 re-measures `ordinary.next` in `balanceFanOutPlacement` instead of carrying the
   measures (placement:861-893); task D1 re-measures in `harmonizeColumnWidths` (placement:895-1027); task C uses joined
   strings instead of `JSON.stringify` for group/dedupe keys and builds `pinnedLabelTranslations` eagerly. Are any of
   these observable?

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- port file:line against upstream file:line;
- the fix;
- VERIFIED (you traced a realistic input to the difference) or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
