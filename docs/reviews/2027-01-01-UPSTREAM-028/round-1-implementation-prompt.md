REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card UPSTREAM-028 in C:/Projects/Archify.Net, branch upstream-028: the uncommitted working tree against commit 6372b84. Archify.Net is a C# port of
the Node tool archify. Since v3.5.0 an explainer page no longer embeds its draft; `patch` looks for a draft file whose hash matches the one the page
retains. Upstream deletes the patched draft, so a patched page cannot be patched again (archify issue 2290). Decision of the owner: the port saves the
patched draft beside the new page.

Read the change with
  git diff 6372b84 -- src tests README.md docs/deviations.md skill/archify/SKILL.md
Code around it: src/Archify.Net.Cli/Commands/Patch.cs (whole file), RecoverDraft in src/Archify.Net.Core/Explainer/ExplainerPatch.cs.
Upstream at v3.5.0: C:/projects/archify, commandPatch in archify/bin/cli/artifact-commands.mjs and archify/explainer/patch.mjs.

There was no separate plan round: the change is small, so this round also covers the design below.

# Design

- Only after a successful delivery (status 0). Name: page stem plus .archify.md or .archify.json, by the format of the draft.
- An existing file is never replaced; the same bytes are reused; another text gives -2, -3 and so on.
- The receipt names the file in `draft`; the human output has a line `draft <path>`. When the file cannot be written the patch still succeeds,
  `draft` is null and stderr has a line.
- Local paths in the draft are not rewritten when the page goes to another folder: the page retains its base folder and patch resolves from there.

# What was run

- The explainer command tests: 0 failed of 61; four of them failed on the old code. The MCP tests: 0 failed of 61, before the last edits of README,
  SKILL.md and one CLI test. The full suite runs during this review.

# Scope

A realistic input on which the saved draft is wrong, is not found by the next patch, overwrites or loses a file of the user, or makes a patch fail that
worked before; a false statement in the documents; a test that passes without testing. Not wanted: style, praise, contrived input, rewording. An empty
findings list is the right answer when the change is sound; do not pad.

# Questions

1. Is the saved text exactly the text whose hash the delivered page retains, for Markdown and JSON drafts, with a BOM and with CRLF line ends?
2. Does the next patch find the saved file in every case of the design, including the -2 name and another output folder?
3. Does a caller that parses the JSON receipt or the human output break on the addition (Patch.cs, the MCP tool, finalize)?
4. Are the sentences in README, SKILL.md, docs/deviations.md and the MCP description true?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete case, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
