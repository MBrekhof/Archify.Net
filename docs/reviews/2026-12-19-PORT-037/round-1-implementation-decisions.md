# PORT-037 implementation round: decisions

Reviewer: Mistral Vibe, 4.5 minutes, on the staged diff. BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 3.

| # | Finding | Decision |
|---|---|---|
| 1 | The test totals in the README are old | Taken. |
| 2 | No test for a task or review during a run | Taken: `Start_reads_a_csharp_repository...` sends both during a refresh and expects the server's own 409 answers. An analysis during the (short) saving of a review has no test of its own; it is the same state under the same lock. |
| 3 | No timeout on reading a request body | Accepted. Only a program on this computer can do that, and other requests go on. |
| 4 | The offer reads the candidate from disk again | Taken: it uses the bytes that were checked, as upstream. |
| 5 | No test for the port retry, a failed baseline write, a closed tab and the scan bound | Accepted: rare, and the code is short. |

One line of `round-1-plan-out.md` was shortened before publication (marked with brackets); its finding is unchanged.
