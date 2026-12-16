REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-031 (chain card C13) on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port031-architecture-auto-335.md`. It ports architecture `layout.mode: "auto"` from
upstream archify v3.3.5 (`C:\projects\archify\archify\renderers\architecture\`). Its reach comes from the function map
`.superpowers/sdd/2026-12-16-port031/function-map.md` (read it: every auto-only function with file:line and task).

Check the plan and the map against the live tree:
- upstream: `architecture-compiler.mjs` (the `auto` branches, :33-299), `architecture-placement.mjs`,
  `architecture-route-refinement.mjs`, `automatic-placement*.mjs`, `structured-subtree-candidates.mjs`, the
  `*-placement.mjs` modules, `routing*.mjs`, `architecture-validation.mjs`, `architecture-output.mjs`;
- the port: `src/Archify.Net.Core/Architecture/*.cs` (every `C13` marker);
- the rows: `tools/v335-seeds/C13.json`, the `v335-auto*` and `v335-c13-*` rows in
  `tests/fixtures/diagrams/v335-svg-manifest.json` and `v335-diagnostics-manifest.json`.

# Be pragmatic

Report only what would make the port draw a different SVG or report different diagnostics than Node for a realistic
`layout.mode: "auto"` architecture. Not wanted: schema-invalid input, NaN, odd unicode, unreachable branches, style,
naming, praise. An empty list is a fine answer.

Focus:
1. Is an auto-only function missing from the map, or is a function placed in C13 that is really repair-only (C14:
   behind `discoverFixes`, probes, `supportedFixes`) or vice versa?
2. Does the task split hold: can B, C, D1, D2 run in parallel after P without two tasks editing the same C# file, and
   does P really hold everything two tasks share (a helper used by two tasks but assigned to one)?
3. Is the order of the pass chain and the auto arms at compiler:259-299 captured right, and are the closure-shared
   state pieces (`state.remainingPlacementRoutes`, counters, `state.automaticComposition`) placed where every user can
   reach them?

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- the plan or map section against the upstream or port file:line;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
