REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-067 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port067-explainer-page-350.md. Archify.Net is
a C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the page of the explainer, its checker, patch and the browser gate. The code of the card is being written while you read: the
working tree may change. Judge the plan against upstream and against HEAD (17b23c1), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Security items and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; git diff v3.3.5 v3.5.0 -- path works there), archify/explainer/: page-bundle.mjs,
  render.mjs, revision.mjs, check.mjs, patch.mjs, browser-check.mjs, reader.js, reader.css, image.css and chunks/;
- the port at HEAD: src/Archify.Net.Core/Explainer/ (ExplainerBundle, ExplainerRender, ExplainerCheck, ExplainerPatch),
  src/Archify.Net.Cli/Browser/ExplainerBrowser.cs, src/Archify.Net.Cli/Commands/, src/Archify.Net.Mcp/ArchifyTools.cs,
  tests/Archify.Net.Core.Tests/ExplainerParityTests.cs, tools/explainer-seeds/, tools/capture-gate-scripts.mjs.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-066/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that belongs to Code Analysis (PORT-068, PORT-069) or PORT-070 (skill folder, version number).
- The deviations that docs/deviations.md names.
- English as the page language when a draft names none (tools/explainer-seeds/fixes.mjs).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, security, and an order that cannot work. Realistic
input only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings
list is the right answer when the plan is sound; do not pad.

# Questions

1. git diff v3.3.5 v3.5.0 over the upstream files above: which visible change does the plan miss, and which change is put in the wrong card? This
   question matters most.
2. portableBundle: which text of a source can still reach the page that upstream or the plan says is left out (draft text, unplotted columns, uncited
   lines, absolute paths with a user name)? Look at the bundle, the manifest, the diagnostics, the code blocks and the source cards.
3. The home-folder rule: for which realistic paths on Windows (drive letters, other drive, mixed case, UNC, backslashes) do upstream and a C# port with
   System.IO.Path give a different answer?
4. scopeNativeCss: can any style text of a native diagram still close the style element after the two steps, or does the escape change valid CSS?
5. The digests and the revision: in which order are they computed, over which bytes, and who checks them later (check, patch, finalize, the browser
   gate, the MCP tools)? Does a v3.3.5 page that holds its draft still pass check and patch?
6. patch on a page without its draft: which order of names and folders does upstream use, and where would a C# port differ (links, size limit, sort order
   of a folder, case of names on Windows)?
7. Which readers in the port still use bundle.sourcePath, sourceText or sourceMap of a page, and break once they are gone?
8. Decision 1 (forward slashes) and decision 3 (inline markdown over MCP): what do they break, or is there a simpler choice?
9. browser-check.mjs: what does the new keyboard traversal report for a page with an iframe, a radio group or a dialog, and what of it does the plan miss?

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
