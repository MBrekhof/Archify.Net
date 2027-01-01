REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-065 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit caaf90b. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings the command line and the MCP server to upstream v3.5.0: usage,
guide --draft, layout report v2, renderer warnings, finalize hints, doctor, archify_get_template. The branch is red by design.

Read the changed code with
  git diff caaf90b -- src tests/Archify.Net.Cli.Tests tests/Archify.Net.Mcp.Tests tools docs/deviations.md README.md
and read the new, untracked files in full: src/Archify.Net.Cli/DraftGuide.cs, src/Archify.Net.Cli/TextBudgets.cs and
src/Archify.Net.Cli/Finalize/WaterfallGap.cs.
The plan: docs/superpowers/plans/2027-01-01-port065-cli-mcp-350.md
tests/fixtures and tests/goldens may be written by tools during this review: do not read that diff.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/bin, archify/bin/cli, archify/mcp/server.mjs.

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-065/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- 817 runs of the command line compared with Node (exit code, stdout and stderr): every seed document of tools/v350-seeds through validate
  --json, and for architecture and workflow also --layout-json --layout-format v2 and inspect. All are equal.
- The recorded rows of this card, among them 33 new ones in tests/fixtures/cli/layout-v2 and 20 whole finalize summaries in
  tests/fixtures/js/finalize-summaries.json. All are green.
- The browser tests of browser-check, visual-check, finalize and the ten templates of archify_get_template. All are green.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- Failing tests that .superpowers/sdd/2026-12-31-port049/red-list.md gives to a later card.
- The commands that are not ported: draft, build, inspect --question, export-excalidraw, changes, mcp and the others of decision 4.
- The explainer (PORT-066, PORT-067), Code Analysis (PORT-068, PORT-069), the skill folder and the version number (PORT-070).
- The deviations in docs/deviations.md.

# Scope

Output that differs from upstream for realistic input, defects in the C# code, and tests that pass without testing. Not wanted: style, naming,
praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. Warnings: the same ones, in the same order and with the same keys as upstream, in render, demo, examples, validate, deliver and finalize?
3. Finalize.Compact and RunAsync against compactFinalizeReceipt and runFinalize: when the candidate bytes are read, what is compared, what is
   written, and what happens when the candidate changes or disappears before the last write.
4. WaterfallGap against largestWaterfallGap: ids, clipping, unfinished children, ties, and the exact decimal test.
5. DraftGuide against draft-guide.mjs for all ten types, in text and JSON form.
6. archify_get_template: is every call in nextStep valid for this server, and does the reply keep what a client without files needs?
7. Is there ordinary input for which a command of this card still prints something else than upstream? Give up to three examples.

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
