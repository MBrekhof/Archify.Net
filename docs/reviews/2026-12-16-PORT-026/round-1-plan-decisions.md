# PORT-026 round 1 (plan): decisions

- **Reviewer:** Mistral Vibe 3.1.4 (mistral-large-4-0), session `41f9703e-4d2d-1fbc-4014-4fad1119c1b0`.
- **Run:** wall time 16.1 minutes, 104 steps. Input 14,159,055 tokens (13,686,784 of them cached), output 64,436.
  Cost: not priced by the tool.
- **Counts:** B 0 / S 5 / A 2. All taken into the plan.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| F1 the sequence segment-overlap diagnostics gain a change-badge part when a segment is marked | TAKEN | It is a gate that depends on change marks; the plan's Gates row now names it | Scope, Gates row |
| F2 the legend-fit `legend.change.<state>` branch is reachable at `discoverFixes: false`, not C9/C14 | TAKEN | `legend.mjs:186-200` runs `widthRepair` on every call; upstream tests reach it from `validate` | Scope, Gates row; A2 |
| F3 `translateMessage` reads `DOCUMENT_CATALOGS`, which diagram loads change | TAKEN | The `change-marks.json` grid runs in a fresh process or a scoped locale | Decision 1 |
| F4 load-time rejections (schema, `payload/missing-id`) cannot go through the compile loop | TAKEN | They are captured through the loader / `validate` path | Decision 4 |
| F5 two map rows are repair-only sites (`routedRepairGeometry`, `routeArrowheads(routes, true)`) | TAKEN | Moved to the C14 left-out row | Left out |
| F6 `repository-evidence.mjs:303` reads `change`, missing from the map | ACCEPTED-RISK, noted | Already ported in C2 (`RepositoryEvidence.cs:249`) | Left out |
| F7 two architecture compiler sites read drilldowns: one on the auto path, one in repair | ACCEPTED-RISK, noted | No C8 row uses auto layout or repair. They are named for C13 and C14 | Left out |
