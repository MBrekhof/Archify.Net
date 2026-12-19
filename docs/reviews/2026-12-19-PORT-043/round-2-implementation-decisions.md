# PORT-043, round 2 (implementation): decisions

Reviewer: Mistral Vibe, 10.4 minutes, 0 blocking / 3 should-fix / 3 accepted risk. Output: `round-2-implementation-out.md`.

| # | Finding | Decision |
|---|---|---|
| 1 | A source file that cannot be read gives `internal/unclassified`: the parallel query wraps the diagnostic | Taken. Files are read one by one, parsed in parallel. Tested with a locked file. |
| 2 | Members used through a `global using static` in another file are no dependency | Taken: an unqualified static member of another type counts as a reference to that type. Tested. |
| 3 | Primary constructors are no function records | No change: they have no body, so nothing to measure; a record of complexity 1 tells nothing. In `docs/deviations.md`. |
| 4 | Aliases and `using static` of outside namespaces are not counted as `external` | Accepted: a counter in the report, no rule reads it. |
| 5 | `M(int)` and `M(ref int)` get the same name | Accepted, in `docs/deviations.md`. |
| 6 | A file that changes while it is read is not noticed | Accepted, in `docs/deviations.md`. |
