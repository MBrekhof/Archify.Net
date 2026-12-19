# PORT-037, round 1 (plan): decisions

Reviewer: Mistral Vibe, 10.1 minutes. BLOCKING 1, SHOULD-FIX 7, ACCEPTED-RISK 2. The reviewer saw the first uncommitted code, because the
implementation started while the review ran.

| # | Finding | Decision |
|---|---|---|
| 1 | The offer can break a passing finalize | Taken. Scan and offer sit in a catch-all, as upstream; the scan itself also answers "no" on an I/O error. |
| 2 | Output lock and state lock not pinned | Already so in the code: the output lock is claimed per start, run, task and review, the state lock is never held while waiting for either. Two requests that overlap on the output lock get upstream's 409 `analysis/output-busy`. |
| 3 | HTTP.sys answers a wrong `Host` itself | Not so on Windows 11: the `guards` replay sends two wrong hosts, and both get the 403 and `{}` of the port's own check, as upstream. |
| 4 | Exceptions in handlers and in the run | Already so: every route answers, a run reports `internal/unclassified`, and work runs as tasks, whose exceptions do not end the process. The body is read up to the limit, whatever its declared length. |
| 5 | The scan's file test differs from the adapter's | Taken. Same exclusions as the C# reader (`bin`, `obj`), and upstream's skips and bound. Tests for `obj` and `node_modules`. |
| 6 | The delivery contract and `SKILL.md` line 134 are not true for the port | Taken. `SKILL.md` says what differs; the contract stays upstream's text (`SkillPackageTests`). |
| 7 | Exact compares for Host, Origin, token | Already so; the `guards` replay covers a wrong, a missing and a `null` origin on each route. |
| 8 | Another local user can use the server | Accepted, as upstream. |
| 9 | `HttpListener` on managed machines and off Windows | Accepted. A refused start prints the system's message and exits 1. Not run off Windows. |
| 10 | Missing checks: hostile page, process death, contention | Contention taken (a test with another program's lock). The hostile page is the `guards` replay. Process death is the recovery `prepare` already has and tests. |
