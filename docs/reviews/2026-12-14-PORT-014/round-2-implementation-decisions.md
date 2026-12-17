# PORT-014, round 2 (implementation): decisions

- **Reviewer:** Mistral Vibe, `mistral-large-4-0` (the catalog's recommended model; the export names no active model),
  session `d640f60d-6abc-a6f5-3d12-83c0e35a1d46`.
- **Wall time:** 10.6 minutes, one run, no failed runs.
- **Tokens:** 9,897,942 input (9,528,832 cached), 52,654 output.
- **Cost:** not priced by the tool.
- **Reviewed:** `master..9fb5ac4` on `repin-335` (Tasks 1 to 5 of the plan).

**Counts:** BLOCKING 0, SHOULD-FIX 0, ACCEPTED-RISK 1. Round 1 (plan): all eleven findings FIXED, each with the file
and line or the test the reviewer read.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1. `TemplateWriter` block regexes: .NET `Multiline` anchors `^` only after `\n`, JS `m` also after a bare `\r`, U+2028 and U+2029 | ACCEPTED-RISK | True of the two engines (ECMAScript LineTerminator). Reachable only through the public `TemplateWriter.Apply` with a custom template whose marker line follows a bare CR or U+2028/9; the bundled template is LF and CRLF works (`\r?\n`). Contrived: no card, no fix. | `src/Archify.Net.Core/Shared/TemplateWriter.cs:14-17` |

The reviewer could not re-run the capture (review only); its determinism rests on Claude's runs: the CLI capture twice
with equal `tests/fixtures/cli` hashes, the main capture three more times with no file changing between runs.

## Not seen by the reviewer

Nothing was changed after `9fb5ac4` except documents: this folder, the plan's "Board cards and the red list" section and
`SESSION_HANDOFF.md`.

## Found by the red-list classification, not by a reviewer

Two in-session Fable agents classified the 945 red tests of the first full run (`red-cli.md`, `red-explainer.md`). They
found one gap in what C1 built, fixed in `2cd5e8b` and inside the reviewed range: the browser-evidence contact sheet
lacked the notices block (28 tests). One of their claims was wrong and is not acted on: the explainer page does carry
the notices block (`ExplainerRender.cs:559`); the difference on that line is page CSS, which is C12.
