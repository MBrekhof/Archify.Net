REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-065 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port065-cli-mcp-350.md. Archify.Net is a
C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the command line, the finalize hints, layout report v2 and the MCP template tool. The code of the card is being written while you read:
the working tree may change. Judge the plan against upstream and against HEAD (caaf90b), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; git diff v3.3.5 v3.5.0 -- path works there), archify/bin/archify.mjs,
  archify/bin/finalize.mjs, archify/bin/cli/, archify/mcp/server.mjs, archify/renderers/shared/layout-report.mjs, archify/renderers/shared/cli.mjs,
  archify/renderers/architecture/architecture-output.mjs, archify/bin/visual-check-browser.mjs, archify/bin/visual-check-run.mjs;
- the port at HEAD: src/Archify.Net.Cli/, src/Archify.Net.Mcp/, src/Archify.Net.Core/Archify.cs, src/Archify.Net.Core/Shared/LayoutReport.cs,
  tests/Archify.Net.Cli.Tests/, tests/Archify.Net.Mcp.Tests/, tools/capture-cli-fixtures.mjs.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-064/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list (.superpowers/sdd/2026-12-31-port049/red-list.md) gives to a later card.
- The commands that decision 4 of the chain leaves out, and the MCP parameter names (decision 6).
- The explainer (PORT-066, PORT-067) and Code Analysis (PORT-068, PORT-069), including the explainer browser gate.

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. git diff v3.3.5 v3.5.0 over archify/bin/archify.mjs, limited to the commands the port has (validate, inspect, render, deliver, check, demo, examples,
   guide, doctor, finalize, browser-check, visual-check, explainer commands excluded): which visible change does the plan miss? This question matters most.
2. Warnings: which renderers hand sourceWarnings and their own warnings to the page writer, in which order do they reach the receipt of validate, deliver,
   render and finalize, and what does a human see on stderr for each of these commands? Is the order in the plan right for all of them?
3. compactFinalizeReceipt and runFinalize at v3.5.0 against Finalize.cs at HEAD: every new or changed hint, its condition, its position in the JSON and
   its text. Does the plan miss one?
4. Layout report v2: every rule by which a workflow label finds its edge and its anchor, and every key of the architecture report with the condition under
   which it is present. What must the port record in the workflow receipt that it does not record today?
5. draft-guide.mjs: which parts of a schema does the summary read, in which order do keys appear, and which JavaScript behaviour (key order with
   integer-like keys, undefined dropped by JSON.stringify, regular expressions over the Markdown reference) is easy to get wrong in C#?
6. The MCP reply of archify_get_template: every key for minimal and full, the texts that name upstream parameters which the port names differently, and
   the error replies.
7. The native browser gate: does a skipped item (shared Chrome, second probe page, launch arguments) change a receipt, a gate verdict or a hint?

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
