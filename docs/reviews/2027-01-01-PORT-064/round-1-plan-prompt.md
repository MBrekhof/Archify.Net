REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-064 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port064-workflow-auto-350.md. Archify.Net is a
C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does workflow documents with layout.mode: auto. The code of the card is being written while you read: the working tree may change. Judge
the plan against upstream and against HEAD (942e0e9), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/workflow/: semantic-placement.mjs, lane-channels.mjs,
  workflow-compiler.mjs, workflow-choice.mjs, workflow-order.mjs, workflow-return-fan.mjs, render-workflow.mjs;
- the port at HEAD: src/Archify.Net.Core/Workflow/ and src/Archify.Net.Core/Shared/ (SideChannels.cs, CompositionChoice.cs, LayoutReport.cs,
  Diagnostics.cs), and src/Archify.Net.Core/Architecture/ArchitectureChoice.cs as an example of a ported chooser.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-063/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list (.superpowers/sdd/2026-12-31-port049/red-list.md) gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain); no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. The trial budget: follow every copy, share and decrement of trialBudget from compileWorkflow to compileWorkflowInternal. Is the plan's list
   (three copies, the cap of 6 in the relaxed retry, where the remainder continues) complete and right? Which catch blocks let TrialLimit pass, and
   which swallow it?
2. compileWorkflowWithFeedback, foldWideRun and the retries of compileRanked and compileWithRouteOrderFeedback: does the plan miss a branch or a
   condition (twoDimensional, nativeOnly, verifyingRepair, qualityProfile absent)? Which of them run during the repair probes of a failed document?
3. joinProbe: who writes each field, and can a value from an earlier attempt of the same trial change a later attempt (sets that only grow,
   fields that are not reset)?
4. Code already in the port at HEAD that layout.mode auto now reaches for the first time: WorkflowModel.Layout.cs, WorkflowCards.cs
   (RankedWorkflowCards), WorkflowCompilation.Candidates.cs and .Routing.cs (ReserveJoinTracks and every reader of JoinProbe, TrackProbe, GridCenters,
   SpineOffsets, NodeOffsets, ColumnFrames, PhaseStarts), WorkflowCompilation.Svg.cs. Compare these branches with upstream line by line and report
   every difference. This question matters most.
5. The chooser: the order of the keys of a candidate row, what JSON.stringify does with its undefined, null and infinite values, which candidates
   share a receipt object, and what reaches the layout report (strategy, candidates, mode, rung) and the page.
6. JavaScript semantics that a C# port gets wrong here: comparisons with undefined, Math.max or Math.min over an empty list, sets and maps whose
   insertion order is visible, sorts in place on a list that is read again, flatMap over missing entries, spreads that drop or keep a key. Name
   line and consequence.
7. Node copies: where does upstream copy a node (spread, measure, structuredClone), and which property kept outside the document (brand mark, measured
   rows, widths) has to follow the copy in the port?

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
