# PORT-048: any language a facts file declares

Until now the port's raw-facts schema named each extra language it accepts, and the rules, the page and `task --question` each had a
branch per name. After this card there is one rule for every language the port does not know. `csharp` and upstream's seven
(`ts`, `py`, `java`, `go`, `rust`, `c`, `cpp`) stay as they are.

## The rule

- **Id and name are one.** `repository.language` is a string of 1 to 40 characters: a letter, then letters, digits, `+ # . _ -`.
  The messages, the page and the receipt print it as written, so a producer writes `"language": "COBOL"` and reads "COBOL files".
  No field for a display name is added. The characters allowed need no escaping in HTML, a terminal or a suggested command line.
- **Declared language:** any valid id outside the eight known ones. It behaves as the structural languages do:
  - file and module cycles take Java's structural branch, under the language's own name;
  - no eager imports (`BuildModuleGraph` and `ValidateFacts` must agree);
  - `coupling/internal-leak` is off;
  - in the AI tasks, the diagram's cycle indicator and the page texts it reads like Java, under its own name.
- **Calls.** For `task --question` and the semantic checks of `raw-facts.json`:

  | What | Name |
  |---|---|
  | call model | `declared-calls-v1` |
  | a call with a target | `declared-target`; `declared-background-target` when the caller does not wait for it |
  | a call without one (`resolution: unresolved`) | reason `declared-dynamic-target` (known only at run time), `declared-target-not-captured` (outside the captured files), or one of upstream's general reasons, such as `ambiguous-binding` |
  | `bindingCoverage` in the brief | `declared-by-the-facts-file` |

  With this call model the checks are those of C#: exact function ranges with a digest, and each target at the start of a captured
  function. Lines end at CR, LF or CRLF.
- **Left out:** `languageScope` (the schema has one shape per known language) and `methodDeclarations`. A facts file of a declared language
  with either of them is refused by `check` and `prepare`; `docs/deviations.md` says so.
- **Call limits** are one text in the port, for every declared language: the producer named the targets, and nothing here checked the
  binding. The facts file gets no field for texts of its own; `repository.adapter` names the producer.

## Decided without asking (veto any)

1. The id is the display name (above), instead of a new optional schema field that upstream's schema does not have.
2. Two new resolutions and two new reasons, instead of free text: a free resolution would also accept a misspelt known one. Upstream's
   other reasons stay allowed, as they are for C#.
3. An id that differs from a known one only in case or spelling (`Java`, `python`) is a declared language. It then gets the
   structural reading. The documents say that the known ids are written as listed.

## Places

- `src/Archify.Net.CodeAnalysis/Languages.cs` (new): `IsDeclared(language)`, `StructuralName(language)`. Used by `ModuleGraph`,
  `Rules/Cycle`, `Rules/ImportCycle`, `Rules/InternalLeak`, `Alignment`, `Page/AiTask`, `Semantics` and `Question`.
- `Check.cs`: the label map already falls back to the id.
- `TaskRun.cs`: the usage text of `task` says which languages a question works on.
- `tools/code-analysis-schema-patch.json` gets a second operation: `set` replaces the value at a path (the language enum becomes the
  pattern); `append` stays for the call enums. The capture tool applies both.
- `CLIENT_EDITS` (`overlay.js`): the two `=== 'java'` wordings apply to every language outside `ts, py, go, rust, c, cpp`. `LANGS`
  keeps `csharp: 'C#'`; upstream's code falls back to the id. Four texts of the page say "Java" for any structural dependency, also for
  Rust and C++ (upstream's bug, UPSTREAM-020): they get the name of the repository's language.
- `QUESTION_EDITS`: the same test in upstream's question reader.
- Fixtures: a made-up language `StepScript` (`trees/declared-question`, `question/declared.json`); the SARIF case of a plain analyzer
  is `external/sarif-analyzer`. Everything is minted again from upstream.

## Tests

- `question/declared.json` replays through upstream's reader: both resolutions, both reasons, callers, CRLF source.
- Schema: `csharp` and three declared ids pass; an empty id, one with a space, one with `<` and one of 41 characters fail.
- Semantics: `declared-target` under another call model or for C# is refused; a target off its declaration is refused.
- `prepare` on a declared language: the task text has the language's name, no "Java", no "import time".
- `check` on a module and file cycle of a declared language: both messages carry the name, and `internal-leak` does not run.
- Browser: the page of a declared language shows its name, "dependency record" and nowhere "Java" (`The_page_names_a_declared_language`, light and dark).

## Review

Mistral Vibe: a plan round and an implementation round (`docs/reviews/2026-12-19-PORT-048/`).

## Outcome

Built as planned. The review rounds added the language's name in four page texts, for every language (UPSTREAM-020), and the statement about
`languageScope` and `methodDeclarations`. Documents of earlier cards use the new terms.
