# PORT-048, round 1 (plan), decisions

Mistral Vibe, 6.3 minutes. BLOCKING 0, SHOULD-FIX 4, ACCEPTED-RISK 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The page says "Java source dependency" for a declared language | TAKEN | Verified in the browser, and wider than reported: four texts say "Java" for every structural dependency, also for C#, Rust and C++. One helper puts the language's name in. The bug is upstream's (UPSTREAM-020). | `CLIENT_EDITS`; test `The_page_names_a_declared_language` |
| 2 Usage texts name the old languages | TAKEN-DIFFERENTLY | `task`'s usage text is rewritten. `--language csharp\|ts\|…` stays in the usage lines of `check` and `prepare`: the option selects an extractor, and with `--facts` it is never needed. | `TaskRun.cs`, README |
| 3 `languageScope` has no shape for a declared language | TAKEN | The schema has one branch per known language. Nothing in the port would read a free-form scope, so the facts leave it out; the documents say so now. | plan "Left out"; `docs/deviations.md`, "More languages" |
| 4 The capture tool cannot apply `set` | TAKEN | It can now, and an unknown path stops it. | `tools/capture-code-analysis-fixtures.mjs` |
| 5 The reasons are not limited to the two new ones (accepted risk) | TAKEN | Only the wording was wrong: upstream's other reasons stay allowed, as for C#. | plan, decided 2 |

Assumptions (question 5): the id on the page is read in the browser test ("Analysis scope · COBOL");
the characters allowed are pinned by `Raw_facts_schema_takes_any_printable_language_id`.
