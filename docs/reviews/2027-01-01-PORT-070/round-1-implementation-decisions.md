# PORT-070, implementation round (Gemini): decisions

0 blocking, 4 should-fix. All four accepted and fixed.

1. *README.* The layout is new in nine types, not ten: waterfall did not change. The layout report v2 exists for architecture and workflow only.
2. *`patch explainer`.* The command is `archify patch explainer`; the skill and the test that pins the sentence said `archify patch`.
3. *Two rules of the Code Analysis section of upstream.* Back in the section of the port: the working tree is not the commit, and a failed analysis leaves
   earlier diagrams alone.
4. *The command check.* It now also reads the subcommand of `code-analysis` and what follows `inspect`, and a fenced block that holds a backtick.
   Checked by adding each case to `SKILL.md` for one run: the test fails on `archify draft`, `archify code-analysis drift`, `archify inspect --question` and
   `archify migrate` in such a block, and passes without them.

Plan round: the reviewer found all five fixed. It found no difference in meaning between the translated page and the draft of upstream.
