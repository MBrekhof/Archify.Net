# PORT-038, round 1 (plan), decisions

Mistral Vibe, 7.2 minutes. BLOCKING 1, SHOULD-FIX 9, ACCEPTED-RISK 3.

1. **BLOCKING, `methodDeclarations` gate: accepted.** `MethodDeclarationErrors` admits the C# call model; named in the plan. Any C#
   repository with an interface runs through it, and the tests run the schema and its checks on such facts.
2. **"Nothing reads `calls`": accepted.** `check` validates and hashes them; the plan says so now.
3. **Files table: accepted.** Corrected.
4. **Line policy (accepted risk): done anyway.** `lineBreak` in `Semantics.cs` uses CR, LF, CRLF for both languages.
5. **`csharp-unbound` mislabels several candidates: accepted.** New reason `csharp-ambiguous`.
6. **Same type in two projects: accepted.** Roslyn returns several candidates, so the same `csharp-ambiguous`; tested
   (`Calls_on_a_type_declared_twice_are_not_guessed`) and stated in the brief's limitation text.
7. **A directly invoked lambda is `csharp-delegate`; accessors are never targets (accepted risks):** kept. The limitation text says that
   accessors are not recorded.
8. **What the brief must disclose: accepted.** Listed in the plan; the texts are in `Question.cs` and in the capture's
   `QUESTION_EDITS`, so upstream's code emits the same ones.
9. **Language gates of `question-calls.mjs`: accepted.** Re-keyed in `Question.cs` and in `QUESTION_EDITS`; the replays compare both.
10. **BOM variants and the candidate cap: accepted.** In `Evidence.cs`; case `task/verify-crlf-bom`.
11. **Missing verify cases: accepted.** `task/verify-ranges` (a digest of ranges, then an identical twin), `task/external-verified`,
    `task/external-sarif`, `change/older-capture` (several retained captures), `change/repeated-finding`, and the `change/errors` steps for the task id and `--unverified-baseline`.
12. **Refusal texts and limits: accepted.** The usage text and `references/function-analysis.md` name the languages and the missing
    `--base-root`.
