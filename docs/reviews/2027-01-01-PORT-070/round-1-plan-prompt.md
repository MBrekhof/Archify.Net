REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan docs/superpowers/plans/2027-01-01-port070-close-350.md in C:/Projects/Archify.Net, branch repin-350 (HEAD 8f1be52). Archify.Net is a C# port of
the Node tool archify. This card closes the move to upstream v3.5.0: the skill folder for agents, the version number, one showcase page and
the documents. No C# product code changes.

Files may change in the working tree while you read, because the work goes on. Use git show HEAD:<path> for the state before.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag); the skill is archify/SKILL.md with archify/references. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/SKILL.md archify/references

The port: src/Archify.Net.Cli (commands), src/Archify.Net.Mcp/ArchifyTools.cs (MCP tools), docs/deviations.md (what differs), skill/archify (the skill at
v3.3.5), tests/Archify.Net.Mcp.Tests/SkillPackageTests.cs.

# Scope

An agent that follows the new skill and ends at a command, option, file or receipt field that the port does not have; upstream guidance that
would be lost although it holds for the port; statements in the plan that the code contradicts; documents that would be wrong after this card.
Not wanted: style, naming, praise, rare cases. An empty findings list is the right answer when the plan is sound; do not pad.

# Questions

1. Go through upstream's SKILL.md section by section: which statement is false for the port and not in the table of Task 2?
2. Go through the references that are copied: which commands, options, links or receipt fields in them does the port not have, so that SKILL.md
   must name them under Archify.Net differences? Check delivery-contract.md, repository-authoring.md, authoring-defaults.md, viewer-runtime.md,
   explainer-authoring.md and architecture-layout-repair.md.
3. Is the output of guide --draft in the port (src/Archify.Net.Cli) in conflict with the plan, for instance where it speaks of build or the evidence book?
4. Which rows of docs/deviations.md in the section Re-pin to v3.3.5 no longer hold at v3.5.0?
5. Which other files in the repository still say 3.3.5 about the present state and are not in Task 4?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete case, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
