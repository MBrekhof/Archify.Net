REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
appsettings.Development.json or appsettings.Local.json.

## What is reviewed

The plan docs/superpowers/plans/2026-12-27-mcp002-template-and-inline.md in C:\Projects\Archify.Net, branch mcp-002 (cut from master
7b0c0f5): a template tool and inline diagram input for the MCP server. No code for it exists yet.

Read, as far as the plan's claims need it:
- src/Archify.Net.Mcp/ArchifyTools.cs and ArchifyMcpServer.cs;
- src/Archify.Net.Cli/Commands/Validate.cs, Render.cs, Deliver.cs, Finalize.cs, src/Archify.Net.Cli/Finalize/Finalize.cs,
  src/Archify.Net.Cli/ExplainerInput.cs, src/Archify.Net.Cli/Paths/;
- upstream/references/authoring-defaults.md, upstream/schemas/, upstream/examples/;
- tests/Archify.Net.Mcp.Tests/.

No earlier rounds on this card; there is no assumption register for this repository.

## Accepted, do not report (unless this change makes it worse; then say how)

- archify_render returns empty text for an explainer (MCP-001).
- Code Analysis, compare and export as MCP tools, and an explainer template, are not in this card.
- An explainer page holds the absolute path of its draft; it does so today for a draft given as a file.

## Scope

Whether the plan, built as written, gives a client a wrong or misleading result on realistic input, breaks an existing client of the
five tools, or loses or overwrites a user's file. Not wanted: style, naming, praise, contrived input, features of later cards. An empty
findings list is the right answer when the plan is sound; do not pad.

## Questions

1. Does any code path that validate, render, finalize or patch reaches depend on the directory or the later existence of the input file,
   in a way that inline input in a temporary directory breaks? Name file and line.
2. Is replacing the temporary path in the reply correct for every shape that path takes there (JSON-escaped, plain text, a canonical or
   long form of a short path)? What does a client do wrong when one is missed?
3. Which adjustment of an example in section 1 could make the template invalid, or teach a client something the v3.3.5 renderer handles
   badly?
4. What does a client without the skill still lack to get from an idea to a finished page with these six tools?
5. Every ASSUMPTION the plan depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (wrong main result on realistic input, data loss, or the plan cannot be built as written) / SHOULD-FIX /
ACCEPTED-RISK; the plan section; file and line; the concrete input that goes wrong; a fix; VERIFIED (you read the code that proves it) or
ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
