REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-067 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit 17b23c1. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings the explainer page, its checker, the panel patch and the browser
gate to upstream v3.5.0. The branch is red by design.

Read the changed code with
  git diff 17b23c1 -- src tests/Archify.Net.Core.Tests tests/Archify.Net.Cli.Tests/ExplainerCommandTests.cs tests/Archify.Net.Cli.Tests/ExplainerBrowserTests.cs tests/Archify.Net.Mcp.Tests tools/explainer-seeds/fixes.mjs docs/deviations.md
and read the new, untracked file tests/Archify.Net.Core.Tests/ExplainerPrivacyTests.cs.
The plan: docs/superpowers/plans/2027-01-01-port067-explainer-page-350.md
tests/fixtures and tests/goldens are being written by tools during this review, and showcase/explainer was rendered again: do not read those.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/explainer and archify/bin/cli/artifact-commands.mjs.

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-067/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- All recorded rows of the explainer (pages, cases, showcase, check, patch and the others) equal Node, with 9 new rows: zh-TW pages, a step with
  its own link, local pages, a data chart whose unplotted column must not reach the page, and the draft search of patch.
- 160 random pages (all block kinds, workflows with steps, charts, images, four styles, seven locales) equal Node.
- The browser tests of the explainer, and a page with 12 pinned excerpts that the v3.3.5 walk failed and this one passes.
- Privacy tests that failed on the old code: no draft text, no unplotted column, no uncited line, no path into another home folder, and no
  text that closes the style element.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Code Analysis (PORT-068, PORT-069), the skill folder and the version number (PORT-070).
- The deviations in docs/deviations.md; finding 8 of the plan round; a patched page needs its draft file for the next patch (UPSTREAM-028).

# Scope

Output that differs from upstream for realistic input, private data that reaches a page, defects in the C# code, and tests that pass without
testing. Not wanted: style, naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the
change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. PortableBundle against portableBundle: does any draft text, unplotted data, uncited source line, absolute path or user name reach the page,
   the manifest, the receipt or the sidecar for ordinary input? Include native diagrams, images, charts and repository code.
3. ExplainerCheck against check.mjs: is there a page that one accepts and the other refuses, for a page of v3.3.5 and one of v3.5.0?
4. ExplainerPatch.RecoverDraft: can it take a draft that does not belong to the page, follow a link out of the folder, or read a file of any size?
5. KeyboardTraversalAsync against keyboardTraversal: does a walk end differently?
6. ScopeNativeCss: can a native diagram still close the style element, or lose valid CSS?
7. Does a changed test, or the widened check Fixed_goldens_differ_only_by_the_decided_fixes, hide a real difference?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
