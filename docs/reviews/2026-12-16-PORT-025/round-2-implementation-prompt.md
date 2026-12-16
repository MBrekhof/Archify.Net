REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The implementation of card PORT-025 (chain card C7) on branch `repin-335` of C:\Projects\Archify.Net:
`git diff 5c0cb65..fbe9434` (79d5470 the re-port, b9151ed fixtures, fbe9434 the model test). It re-ports the C# dataflow
renderer `src/Archify.Net.Core/Dataflow/*.cs` to upstream archify v3.3.5
(`C:\projects\archify\archify\renderers\dataflow\*.mjs`), module by module. The bar is output byte-identical to v3.3.5,
and rejections with the same code, message, subject and evidence at `discoverFixes: false`.

Read first:
- the plan `docs/superpowers/plans/2026-12-16-port025-dataflow-335.md`, its decisions and C# traps;
- the plan review `docs/reviews/2026-12-16-PORT-025/round-1-plan-out.md`.

The tests are green: 23 C7 svg seeds, 14 diagnostics seeds, 53 `DataflowModelTests` rows (the replay of
`tests/fixtures/js/dataflow-model.json`), every dataflow corpus row. Not red, but known:
- `df-unknown-endpoint` and `df-duplicate-node` differ only in repair content (C14);
- `v335-change` and `v335-emphasis` differ in change marks (C8).

Accepted, do not report:
- repair left out (C14), change marks (C8), `--layout-json` (C9), each with a `ponytail:` comment;
- the stated deviations:
  - `visibleLegend` travels in `Exception.Data`;
  - `RoutedPath.ViaIndex` replaces the identity lookup of authored via points;
  - the verifier checks `ctx.Diagram`;
  - the `clean*` checks use the effective quality profile.

Wanted: places where the C# differs from v3.3.5 on an input the tests do not cover. That means a reachable,
schema-valid dataflow input whose SVG bytes or rejection would differ. Focus on:
1. The bypass search (`DataflowCompiler.cs` compileAtRows / buildWithBypass / tryOptions, `DataflowProposals.cs`)
   against `dataflow-compiler.mjs:144-329` and `dataflow-proposals.mjs`. Check:
   - the candidate order and the thresholds;
   - what a probe build shares with its baseline (plan decision 1, review F6);
   - the adopt-and-continue loop;
   - the second compact pass.
2. `StageRows.cs` against `stage-rows.mjs`: the visit order at `maxSearchStates`, `tryOrder`, `prefix`, `deepest`,
   `best`.
3. The spread fallback and its verifier (`DataflowRenderer.cs`, `DataflowCompiler.cs`) against
   `dataflow-compiler.mjs:84-115` and `render-dataflow.mjs:30-38`.
4. JS semantics in the new code:
   - stable sorts, `localeCompare` (`movableChannels`);
   - Set/Map order, SameValueZero, identity versus content keys;
   - `||` on numbers, NaN, `-0`, `Math.round`, `Object.hasOwn`.
5. Gates: messages, subjects, evidence key order and number formatting against `dataflow-validation.mjs`.
6. Whether `DataflowModelRecorder` can change a render when it is null, and whether it adds cost on the hot path.
7. Anything the old port did that the re-port dropped without a v3.3.5 reason: compare against the removed
   `DataflowCompiler.Automatic.cs` and the old `DataflowCompiler.cs` (`git show 5c0cb65:<path>`).

A finding without a concrete input or a concrete line pair (upstream file:line against C# file:line) is noise: give
one or mark it ASSUMPTION. An empty findings list is the right answer when the code is sound; do not pad. Not wanted:
style, naming, praise.

# Answer format

Per finding:
- a severity: BLOCKING (wrong output or a rejection that differs on a reachable input), SHOULD-FIX or ACCEPTED-RISK;
- the C# file:line against the upstream file:line;
- the input or case;
- the fix;
- VERIFIED or ASSUMPTION.

Then one line per focus point with its short answer.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
