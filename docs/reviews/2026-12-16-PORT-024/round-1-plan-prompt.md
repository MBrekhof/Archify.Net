REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5. Read-only git (`git show`, `git diff`, `git log`) is fine in both
repos; read the older upstream revision with `git -C C:/projects/archify show v3.2.0:archify/<path>`. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-024 (chain card C6), on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port024-workflow-335.md`. It moves the C# port's workflow renderer
(`src/Archify.Net.Core/Workflow/*.cs`, a port of upstream v3.2.0) to upstream archify v3.3.5
(`C:\projects\archify\archify\renderers\workflow\*.mjs`; v3.2.0 was one `workflow-compiler.mjs`). The bar is output
byte-identical to v3.3.5, and rejections with the same code, message and evidence.

Inputs the plan rests on:
- the delta survey `.superpowers/sdd/2026-12-14-port014/survey-workflow-dataflow.md` (rows W1 to W10, sections 5 to 7);
- the function map `.superpowers/sdd/2026-12-16-port024/function-map.md`: 250 functions with status, C# counterpart
  and category, plus "REPAIR reach" and sections A to E. Spot-check its line numbers; they come from a text index;
- the chain plan `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (row C6 and the card table);
- the previous cards' plans as precedent: `docs/superpowers/plans/2026-12-16-port023-erd-class-relationships-335.md` and
  `docs/superpowers/plans/2026-12-15-port022-architecture-non-auto-335.md`;
- the tests: `tests/Archify.Net.Core.Tests/WorkflowModelTests.cs`, `WorkflowReceiptTests.cs`, `ParityTests.cs`
  (`V335_architecture_diagnostics_match_upstream`), and the capture `tools/capture-fixtures.mjs` (the `wm` block about
  :2672-2814, the C4 and C5 seed loops about :3422-3500).

Accepted, do not report:
- the branch is red by design;
- change marks (C8), the `ok` / `diagram_type` report keys (C9), verified repair (C14), as the plan's "Left out" table
  lists them.
An empty findings list is the right answer when the plan is sound; do not pad. Not wanted: style, naming, praise.

# Questions

1. Scope: is any v3.3.5 change on the render or gate path missing from the scope table? Check the function map's
   CHANGED and NEW rows of category RENDER, GATE and RENDER+GATE against the table, and the survey's W1 to W10. Name
   each one with upstream file:line.
2. Decision 2 (keep the port's v3.2.0 probing; seeds kept only where `compileWorkflow` and `discoverFixes: false`
   agree):
   - Is the agreement test sufficient for the port, which probes with v3.2.0 logic, to match on those seeds? Name an
     input where both upstream paths agree but the port's v3.2.0 probe changes message, subject or evidence.
   - Does any gate on a successful render, or on a rejection, depend on the 8-probe cap or the verifier, so that it
     cannot be ported without C14 code?
   - Does `ParityTests.V335_architecture_diagnostics_match_upstream`, which calls `ArchifyNet.Render`, compare what the
     plan says?
3. Decision 1 (patch, do not re-port): name any place where upstream builds a value several times, or late-binds
   state, in a way the port's single compilation instance cannot reproduce by patching.
4. Decisions 3 and 4 (a mutable `ReadableLayout`; one options record through the retries): check
   `resolveWorkflowLegendFootprint` (`workflow-layout.mjs` about :480-520), `compileWithRouteOrderFeedback`,
   `compileWithLayoutFeedback`, `compileWorkflowWithFeedback` and `acceptInwardGapOrRestore` (`workflow-compiler.mjs`
   about :1068-1210) against `WorkflowCompiler.cs` and `WorkflowModel.cs`. Is anything shared by reference upstream
   that the plan copies, or the reverse? What does a retry keep (`fixResults`, `layoutFeedback`, the width overrides)?
5. Decision 5 (no router fixture): is the end-to-end coverage the plan names enough to localise a wrong route? Name
   the routing branch most likely to be wrong with no row to show it.
6. Task 1: are the seed targets reachable from a schema-valid input? For each, name an upstream test that reaches it
   (`archify/tests/*.test.mjs`) or say none. Is the capture's two-path check correct for warning seeds on successful
   renders?
7. The C# traps: what is missing? Check the `localeCompare` claim (`workflow-placement-repair.mjs`), the default
   `.sort()` claim, and the new code for further JS semantics: `||` on numbers, NaN, `-0`, string `<`, identity maps,
   generators.
8. The assumptions A1 to A5: for each, name the line that proves or disproves it.
9. The expected numbers (Core 98 and Cli 10 fewer): does any listed row also need C8, C9 or C14, so that it stays red
   after C6? Check the six workflow render rows and the Cli rows the card names.

# Answer format

Per finding:
- a severity: BLOCKING (the plan as written produces wrong output, a rejection that differs from upstream, or a test
  that passes while the code is wrong), SHOULD-FIX or ACCEPTED-RISK;
- the plan section, and the upstream / C# file:line;
- the concrete input or case;
- a fix to the plan;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer. Write findings as soon as you have them; be economical with tool
calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
