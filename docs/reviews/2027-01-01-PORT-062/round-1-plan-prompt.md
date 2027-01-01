REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-062 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port062-dataflow-350.md. Archify.Net is a
C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the dataflow renderer. The code of the card is being written while you read: the working tree may change. Judge the plan against
upstream and against HEAD (a1799fe), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/renderers/dataflow/. What changed:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/renderers/dataflow
- the port at HEAD: src/Archify.Net.Core/Dataflow/, Shared/Geometry.cs, Shared/RouteQuality.cs, Shared/AutomaticLabels.cs, Shared/RouteCrossings.cs,
  Shared/NodeCard.cs, Shared/ConnectorStyle.cs, and Lifecycle/LifecycleRenderer.cs as an example of a renderer already at v3.5.0.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-061/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that the red list (.superpowers/sdd/2026-12-31-port049/red-list.md) gives to a later card.
- No code behind ARCHIFY_AUTOMATIC_REFLOW (decision 7 of the chain); no Chrome inside a render.
- Layout report v2 and the command line (PORT-065), the explainer (PORT-066, PORT-067).

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, and an order that cannot work. Realistic input
only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings list
is the right answer when the plan is sound; do not pad.

# Questions

1. Changes outside the files table: which functions that the dataflow modules import from shared/ changed between v3.3.5 and v3.5.0 and are not in the
   port at HEAD? Check every import of every file in renderers/dataflow/ against the port, including new optional parameters.
2. Left out: name any line the plan drops that is reachable without ARCHIFY_AUTOMATIC_REFLOW. What exactly is reachable of flexible,
   withStageSpace, reserveCaptionRails, flowMaskMinimum, and the labels' lines and reflow fields?
3. The column stack (dataflow-layout.mjs): which functions read it, when are they called, and can one of them run after its callback returned
   (a lazy closure: refit, finishLabels, terminalOptions, cornerOptions, renderRoundedCrossovers, straighten, referenceLabelGeometry,
   measureRejectedLayout)? Which value does it then see?
4. compileAtRows: which errors are caught where? List the paths on which finishRouting, straighten, clearTracks or a refit can throw a layout failure
   and who handles it. Is the plan's claim about finishRouting right?
5. Diagnostics: which recorded diagnostics reach the sink for a diagram that finally renders, and for one that fails after all retries? Where does
   withIsolatedDiagnosticRecording with capture: true differ from without?
6. JavaScript semantics that a C# port gets wrong here: comparisons with undefined or null, Infinity from orderFor, -0, sets and maps keyed by object
   identity, sorts on a list that is also read, generators that stop early. Name line and consequence.
7. v335-compact-second-pass: is the plan right that the refusal follows from forwardStageLimit and is intended?
8. The red dataflow rows: does the plan turn each of them green? Name any that depends on something the plan does not list.

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line:
BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
