# PORT-023 round 4 (implementation, final, whole card) — decisions

- Reviewer: in-session Anthropic subagent (general-purpose, model Fable). It was not anchored: no earlier outputs and
  no decisions, the plan and the diff only, run in parallel with round 3.
- Wall time about 9.5 minutes, 35 tool calls, 344,186 subagent tokens. Cost: not metered.
- Reviewed `git diff e4ff95b 4592711`, the whole card. The output is in round-4-implementation-out.md.
- Prompt, in short:
  - review only;
  - the key files on both sides, and the plan's "Left out" table as accepted deferrals;
  - hunt for JS-semantics translation faults and tests that pass while the code is wrong;
  - the standard finding format and last line.
- Counts: B 0 / S 0 / A 1. Found nothing that rounds 2 and 3 missed.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| R4-1 `Js.Sort` (stable `OrderBy`) and V8's binary insertion order a NaN key differently in `DepthOrderedPorts` | ACCEPTED-RISK | Traced by hand, not run. The input needs an entity with no position. The grid placement check rejects such a document either way, so only the route problems reported with that rejection could differ. The ceiling is already documented at `Js.cs:174-179` (port V8's TimSort if it ever shows). Contrived: no card, per the umbrella rule. | `ErdRouting.cs:101-104`, `Js.cs:174` |

Its assumption table holds two gaps, recorded here and not fixed:
- No test pins `RenderOptions.Quality = standard` over a showcase `meta`.
- `supportedFixes` at `discoverFixes: false` is unproven until C14, because the seed loop strips it, as C4's does.
