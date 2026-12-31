REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests or servers. Do not open any appsettings.*.json. Do
not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The chain plan docs/superpowers/plans/2026-12-31-port049-upstream-350.md in C:/Projects/Archify.Net (branch repin-350). Archify.Net is a
C# port of the Node tool archify. Its output is byte-identical to upstream at tag v3.3.5. The plan moves it to v3.5.0 in 20 cards. No code is
written yet.

Key sources:
- upstream, both tags checked out side by side: upstream-clone/v335 and
  upstream-clone/v350 (the skill package is the folder archify inside each);
- the port: src/Archify.Net.Core, src/Archify.Net.Cli, src/Archify.Net.CodeAnalysis, src/Archify.Net.Mcp, tools, tests;
- the five surveys behind the plan: .superpowers/sdd/2026-12-31-port049/survey-*.md;
- the previous chain plan, which this one follows: docs/superpowers/plans/2026-12-14-port014-upstream-335.md;
- the port's deliberate differences: docs/deviations.md.

The section Decisions of the plan overrides everything else in it.

# Earlier rounds

None. This is round 1 of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Story and video are not ported (PORT-018); the pr commands are not ported (PORT-019); export-svg is not ported (PORT-036).
- Upstream's language extractors are not ported; the port has its own C# extractor and reads facts files for other languages.
- Word breaks for Han text use graphemes, not the ICU dictionary (WB-001).
- The branch is red between the first and the last card, by design.

# Scope

Wrong claims about upstream or the port that a card rests on, a wrong order, missing work, and steps of C1 that cannot be carried out as
written. Not wanted: style, naming, praise, features deferred to later cards, detail for C2 to C20 (each gets its own plan). An empty
findings list is the right answer when the plan is sound; do not pad.

# Questions

1. Earlier rounds: there are none. Skip this one.
2. The order. For every card C2 to C19: does v3.5.0 code named in that card import or call code that only a later card ports, on a path that
   the card's own tests would reach? Check the imports in the v350 tree. Suspects: C2 against C3; C4 (tree imports composition-choice and
   the checker); C7 (does the authored-position path run layered-* code beyond an early return?); C8 against C9; C13 against C14; C16 against
   C17.
3. Decision 7. Is any code that the plan leaves out reachable without ARCHIFY_AUTOMATIC_REFLOW or ARCHIFY_CLASS_REPLAY?
4. Decision 8. Does anything except the tree renderer start a browser during render or validate? Is the port's result then really equal to
   upstream's on a machine without Chrome?
5. Missing work. Which files changed between the two trees under archify/ (outside story, pr, modules/code-analysis/extract and test) belong
   to no card and no exclusion? Look at migrations, delta, scripts, references, recipes and bin in particular.
6. C1. Can Tasks 1 to 6 be carried out in this order? Check the named line numbers and anchors in tools/capture-fixtures.mjs,
   tools/capture-gate-scripts.mjs and the port files. Does re-copying upstream/ break the build before Task 2 (embedded resources, tests that
   enumerate upstream/examples, the skill package)?
7. Code Analysis stays at v3.3.5 until C18 while the rest moves. Which part of the port breaks in between because it mixes the two versions?
8. The security table. Is each row right about the port's code, and does upstream commit f8d912396 hold a fix that applies to the port and is
   not in the table?
9. Every ASSUMPTION the plan depends on: name the test or the check that proves it, or say none exists.

# Format of a finding

- severity: BLOCKING (a wrong claim the plan rests on, or an order that cannot work), SHOULD-FIX or ACCEPTED-RISK;
- file and line;
- the concrete case that goes wrong;
- a fix;
- VERIFIED (you opened the code) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line is exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
