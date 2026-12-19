# PORT-048, round 2 (implementation), decisions

Mistral Vibe, 7 minutes. BLOCKING 0, SHOULD-FIX 1, ACCEPTED-RISK 0. Round 1: findings 1, 2 and 4 FIXED, 5 OBSOLETE, 3 fixed for `check` only
(finding 1 below).

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 `task --question` does not refuse a declared language's facts with `languageScope` | TAKEN-DIFFERENTLY | `task` reads the directory that `check --out` or `prepare` wrote, and both refuse such a file before they write. It validates no facts file, for C# neither, and upstream's does not. Only facts that skipped `check` get here, and the brief then just leaves the scope out. The documents now say who refuses. | `docs/deviations.md`, "More languages"; the plan; test `Declared_facts_leave_out_what_belongs_to_known_languages` |

Assumptions without a test (question 5): the language label in the text report of `check` is the id, by the fallback that was there before.
The caption under the cycle diagram is covered: the browser test opens every section and then asserts that the panel nowhere says "Java".

Fixed after the last review: wording in two documents, and that one test.
