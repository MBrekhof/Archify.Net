# PORT-049, round 1 (plan), decisions

Gemini (agy, `gemini-4-neon-high`), session `475f9589-2035-48ec-b3c2-10c2d74f828f`, 9.8 minutes, one run. Tokens: 389,962 input, 6,161,564
cache read, 70,418 output. Cost: not priced by the tool. BLOCKING 5, SHOULD-FIX 7, ACCEPTED-RISK 2.

The card numbers in the review are those of the reviewed version. The plan now has 21 cards: C9 to C20 became C10 to C21, and C8 was split
into C8 and C9.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 Tree needs the checker | TAKEN | Read `render-tree.mjs:531-557`: `balancedLeafStacks` calls `checkTree` for an ordinary tall showcase tree. | C4 needs C3; seed in Task 5 |
| 2 `auto` below showcase reaches the frame passes | TAKEN | Read `chooseAutomaticPlacement` (`architecture-placement.mjs:264-322`): only `stackFrames` and `frameEnclosures` test for showcase. `tryHubTrunks` tests for `auto` only. | C8 adaptive grid, C9 `auto` at every quality, C10 showcase planners |
| 3 The default workflow path reaches the retries | TAKEN | Read `workflow-compiler.mjs:1670-1688`: a failed compile retries with `rescue` or `channels`, without `layout.mode: auto`. | C14, C15; two seeds in Task 5 |
| 4 Dataflow's retry with wider stages runs without the switch | TAKEN | Read `dataflow-compiler.mjs:33-44`: `(allowGrowth \|\| eligible)`. The plan claimed the opposite after a check that listed the variable's uses but did not read this condition. | decision 7; seed in Task 5 |
| 5 `SoftwareNoticesTests` cannot be green before the re-mint | TAKEN | The expected hash is a minted fixture. | Task 1 Step 5 |
| 6 `diagrams.mjs` belongs to no card | TAKEN | `parse.mjs:3` imports `compileExplainerDiagram`. | C17 |
| 7 Edge fallback, and two capture scripts that still see Chrome | TAKEN | Read `findChrome`: on Windows it ends at `msedge`. | decision 8; Task 4 Step 3 |
| 8 Four unassigned file groups | TAKEN | `upstream/examples/locales` holds the two files upstream removed; `scenarios.json` is minted by the CLI capture. | Task 1 Step 2, Task 5, C2, C3, C16 |
| 9 `Archify.cs` missing in Task 2 | TAKEN | `RenderDiagramHtml` is the caller of `TemplateWriter.Apply`; the tests now go through `ArchifyNet.Render`. | Task 2 |
| 10 Code Analysis with `--ir` is red from C1 to its page card | TAKEN | Follows from the page hash in the replay fixtures. Not run. | "The chain"; Task 6 Step 1 |
| 11 Home-folder rule missing in the security table | TAKEN-DIFFERENTLY | The rule does not exist at v3.3.5 (`render.mjs` has no `homePrefix`), so the port has no regression; it is new v3.5.0 behaviour, to be ported in its corrected form. | security table, C18 |
| 12 Five changed paths without seeds | TAKEN | The red list only shows what a fixture reaches. | Task 5 Step 1 |
| 13 PERF-003 has no test for pitch 16 | TAKEN | `NextProbeOffset` has the 12 written in. | Global constraints, C14 |
| 14 Browser tests are skipped in C1 | TAKEN | C16 and C18 run their own Browser classes. | Global constraints |

Assumptions (question 9): the review's own table lists them. Two stay without proof until C1 has run: that the seeds reach every changed
path, and that the captures are deterministic. Task 5 tests both.

Fixed after the last review: the split into 21 cards and the changed "Needs" column have not been reviewed again. Each card's own plan
round checks them for that card.
