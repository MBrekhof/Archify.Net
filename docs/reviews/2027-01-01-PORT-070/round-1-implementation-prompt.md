REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-070 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit 8f1be52. Archify.Net is a C# port of
the Node tool archify. This card closes the re-pin to upstream v3.5.0: the version, the agent skill in skill/archify, one showcase page, the documents.
It has no C# product change besides one comment.

Read the change with
  git diff 8f1be52 -- skill/archify/SKILL.md skill/archify/references/function-analysis.md tests/Archify.Net.Mcp.Tests README.md docs/deviations.md docs/status.md SESSION_HANDOFF.md upstream/UPSTREAM.md tools NOTICE Directory.Build.props showcase/explainer/finalize-delivery.archify.md showcase/explainer/index.html
The plan: docs/superpowers/plans/2027-01-01-port070-close-350.md
skill/archify/schemas, examples and the other references are mechanical copies, compared by SkillPackageTests: skip them.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag). Its skill: archify/SKILL.md. Its draft of the showcase page:
docs/cases/explainer/finalize-delivery.archify.md (Chinese; ours is an English translation).

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-070/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- The MCP test project: 0 failed of 48 (without the Browser category), before the last small edits of SKILL.md.
- Upstream validates the translated draft without warnings; the showcase group was recorded twice with identical results.
- The four showcase pages in Chromium: finalize-delivery and tls-first-visit pass the browser gate, first-rental and p99-tail-latency fail on text below
  10 px, in upstream too.
- The full suite runs during this review. The text @@TOTALS@@ in docs/status.md, the test totals at the top of docs/status.md and in README.md, and the
  boxes in the plan are filled in after it.

# Accepted, do not report

- What the plan lists under Decisions; the deviations in docs/deviations.md; links in the copied references that lead nowhere (named in the skill).

# Scope

An instruction in the skill that fails or misleads an agent using the port; a command, option or parameter in the skill or README that does not exist;
a statement in the documents that is false; a translation that says something else than upstream's draft; a test that passes without testing. Not wanted:
style, praise, contrived input, rewording. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. Check every command, option and MCP parameter in skill/archify/SKILL.md against src/Archify.Net.Cli and src/Archify.Net.Mcp/ArchifyTools.cs.
3. Compare skill/archify/SKILL.md with upstream's SKILL.md section by section: is a useful rule lost that also holds for the port?
4. README, What's new in 3.5.0: is each bullet true for the port? Look at src and upstream/viewer, not at upstream's changelog.
5. The translated draft: does each sentence, step and table row say what the Chinese draft says? Are ids, source paths and line ranges equal?
6. Commands_InTheSkill_ExistHereOrAreNamedUnderTheDifferences: does it fail when SKILL.md shows an archify command in code that the port does not have?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete case, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
