REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5. Read-only git (`git show`, `git diff`, `git log`) is fine in both
repos; read the older upstream revision with `git -C C:/projects/archify show v3.2.0:archify/<path>`. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The implementation of card PORT-024 (chain card C6) on branch `repin-335` of C:\Projects\Archify.Net:
`git diff b867a00 6d78b38`. It moves the workflow renderer to upstream archify v3.3.5. The commits:
- `37e0787`: Task 1, 31 seeds `tools/v335-seeds/C6.json` and the C6 capture loop in `tools/capture-fixtures.mjs`;
- `e6a58f6`: Task 2, layout;
- `8293f41`: Task 3, gates and receipt;
- `be81dcb`: Task 4, routing and retries;
- `6d78b38`: Task 5, renderer warnings in Cli validate and deliver.
Skip generated data (`tests/fixtures/**`, `tests/goldens/**`) except to check a claim.

Upstream: `C:\projects\archify\archify\renderers\workflow\*.mjs` and `bin/cli/*.mjs`. The plan, which overrides the
rest: `docs/superpowers/plans/2026-12-16-port024-workflow-335.md`. Note decision 2: the port's v3.2.0 probing
(`AcceptsFix`, the crossing and placement wrappers) stays until C14. The bar is output byte-identical to v3.3.5, and
rejections with the same code, message, subject and evidence wherever no probe decides them.
The function map: `.superpowers/sdd/2026-12-16-port024/function-map.md`.

Test state at 6d78b38:
- Core 390 red of 6,934 (card start 492 of 6,900). Turned green:
  - `WorkflowModelTests`: 92;
  - workflow render rows: 6;
  - workflow fault rows: 4;
  - all 34 new C6 seed rows.
- Cli 134 (145): 11 rows turned green.
- Still red with a workflow child:
  - 10 fault rows, said to differ only in `supportedFixes` / `evidence.verifiedRepair` (C14);
  - 28 receipt rows, said to differ only in `ok` / `diagram_type` (C9);
  - Cli `layout/*.workflow` rows (C9).

The porting agents' deviations:
- the `NextProbeOffset` loop is kept (PERF-003, #1072);
- non-number `yOffset` is read as `Number(x) || 0` (schema-rejected inputs);
- an absent `col` and a NaN `col` count as one rank in `CanFitOccupiedRanks` (schema-unreachable);
- brand marks are lost in the placement clone (C14);
- lane-candidate ordering uses the measured node heights.

Accepted, do not report (unless this diff makes one worse; then say how):
- the branch is red by design;
- change marks (C8), the `ok` / `diagram_type` keys (C9), verified repair and every probe text (C14).
An empty findings list is the right answer when the change is sound; do not pad. Not wanted: style, naming, praise.

# Questions

1. For each round-1 plan finding (F1 to F7, `docs/reviews/2026-12-16-PORT-024/round-1-plan-out.md`): FIXED / NOT FIXED
   / OBSOLETE, with evidence (file:line or the test that proves it).
2. Layout (Task 2):
   - `createReadableLayout`, `singleColumnChain`, `singleColumnOffsets`, `automaticStackGap`,
     `resolveWorkflowLegendFootprint` (mutation order), `placeGroupCaptions` / `searchGroupCaptionOrders` /
     `packGroupCaptionsInOrder` and `measureWorkflowNodeText` against `workflow-layout.mjs`.
   - Name any input where the C# differs, and any branch no row reaches.
3. Gates (Task 3), for each workflow code in `validateWorkflow`, `validateReadableInputsBeforeRouting`,
   `validateReadableNodeText` and `groupCaptionAdvisories`:
   - Is the code, message, subject, evidence and push order upstream's?
   - Does the thrown aggregate group as upstream does (`throwDiagnosticProblems`, the header)?
   - Where the port keeps a v3.2.0 probe (decision 2), can the probe change anything beyond `supportedFixes` and
     `verifiedRepair` on an input upstream rejects?
4. Routing and retries (Task 4):
   - `compileWithRouteOrderFeedback` (fork choice, sort, cap, what each fork compiles with);
   - `acceptInwardGapOrRestore`;
   - the options record through the retries: does each retry keep or drop what upstream's options bag keeps?
   - `portRelations` and the identity table, the mirrored source port, `AutomaticPortCandidates`' guard, the
     vertical shortcut (Set order), `ReadableControlledRoute` port reuse, `CanFitOccupiedRanks` /
     `renderedLaneWidth`, the legend x.
5. The JS traps in the plan (including review F6): for each, name the C# line that handles it, or the upstream line
   translated naively.
6. Tests and capture:
   - Does the C6 loop's two-path check do what decision 2 says?
   - Does `V335_architecture_diagnostics_match_upstream`'s warning arm compare the receipt's warnings, and can it pass
     while the port records wrong warnings?
   - Does `WorkflowModelTests`' new `LayoutJson` match how the capture serialises `nodeOffsets`?
7. Cli (`6d78b38`): `Cli.SuccessWarnings` against `rendererWarnings` (`runtime.mjs:358`) and its callers. Is the order
   and the set of warnings right for every type? Is a workflow warning printed by a command that upstream prints with
   a different text or not at all (render, finalize, check)?
8. Every assumption (plan A1 to A5): name the test that proves it, or say none exists.

# Answer format

Per finding:
- a severity: BLOCKING (an input on which the port's output or rejection differs from upstream outside the accepted
  list, or a test that passes while the code is wrong), SHOULD-FIX or ACCEPTED-RISK;
- the file and line, C# and upstream;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then one line per question with its short answer. Write findings as soon as you have them; be economical with tool
calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
