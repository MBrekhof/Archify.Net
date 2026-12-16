# PORT-027 (C9): layout reports for all ten types, at v3.3.5

Chain card C9 of the re-pin (`docs/superpowers/plans/2026-12-14-port014-upstream-335.md`). Branch `repin-335`.
Pragmatic mode (Martin 2026-12-16): realistic input only, one Vibe plan round, one Vibe implementation round, no Fable.

## Upstream sources (v3.3.5, `C:\projects\archify\archify`)

- `bin/cli/artifact-commands.mjs:284-560` `commandValidate`: option set, the explainer gate (`:312-321`), the
  `--with-layout` gates (`:324-335`), the `--layout-json` branch (`:364-399`), `ARCHIFY_LAYOUT_REPORT_PATH` and the
  `layout` key with its `validate/layout-report-unavailable` check (`:405`, `:484-513`, `:547`).
- `bin/archify.mjs:264-275` `inspect`: architecture only; second fix text now "for other diagram types" (explainer
  gets its own text).
- `renderers/shared/layout-report.mjs:73-147` `layoutReportFromSvg` (dataflow, lifecycle, sequence).
- `renderers/shared/cli.mjs:254-262` `writeDiagram` writes `layoutReport()` when `ARCHIFY_LAYOUT_REPORT_PATH` is set.
- Each renderer's CLI branch:
  - tree, timeline, waterfall: compile, then `buildLayoutReport()` without `renderSvg()`; report starts `ok: true,
    diagram_type`;
  - class: `validateClassDiagram()`; a diagnostic failure prints `{ ...buildLayoutReport(), ...rendererFailure(error),
    contract: 'archify-class-layout-v1' }`, exit 1;
  - erd: `validate()` then the report; failures propagate;
  - architecture: unchanged (already v3.3.5);
  - workflow: `{ ok: compiled.ok, diagram_type: 'workflow', ...compiled.receipt }`, exit 1 when not ok;
  - dataflow, lifecycle, sequence: render the SVG (all gates), then `layoutReportFromSvg(svg, type)`.

## Port today

- `ArchifyNet.Layout` refuses everything but architecture and workflow; `Validate.cs:32-34` rejects `--layout-json`
  for the other types with the v3.2.0 text; `--with-layout` is accepted and ignored (`Validate.cs:20-21`).
- tree, timeline, waterfall, class and ERD reports lack the leading `ok: true`; the workflow receipt lacks `ok` and
  `diagram_type` (marked `ponytail: C9` in `WorkflowRenderer.Receipt` and `ErdRenderer.cs`).
- Dataflow, lifecycle and sequence return no `LayoutReport` from `Render`.

## Decisions (Martin may veto)

1. **`ok` and `diagram_type` go into each `BuildLayoutReport` / `Receipt`**, so the `--layout-json` report and the
   render result's `Layout` (used by `--with-layout`) are the same object, as upstream's `layoutReport` function is.
2. **`LayoutReport.FromSvg(svg, type)`** ports `layoutReportFromSvg` with the same regexes (`Regex`, ECMAScript-like
   patterns, `[\s\S]` kept). Dataflow, lifecycle and sequence `Render` return it as `Layout`.
3. **`ArchifyNet.Layout` takes every native type** with a per-type `LayoutMode`, matching the CLI branches above. tree,
   timeline and waterfall do not call `RenderSvg` (gates inside it do not run in layout mode, as upstream).
4. **Validate.cs** follows `commandValidate` order: unknown option (with `--with-layout` known for `validate` only),
   usage, explainer gate, `--with-layout` gates, pre-gate, `--layout-json`, render. `--with-layout` reads
   `RenderResult.Layout` and applies the `ok === true && diagram_type === type && viewBox.length === 2` check only
   after the artifact check passes (`:484-513`); a failure is stage `render`, exit 1, code
   `validate/layout-report-unavailable`, message `The renderer did not record a readable layout report: Expected a
   successful <type> layout report with a viewBox.`, subject `{type}`, evidence `{reason: "Error"}`, the two fixes of
   `:508`. `layout` is the receipt's last key, after `diagnostics` (`:546-547`; review round 1 F1, F2).
5. **MCP `archify_validate`**: description says all native types; a new `withLayout` bool adds `--with-layout`.
6. Fixtures exist already (`tests/fixtures/cli/layout/*`, `arguments/validate-with-layout-*`,
   `arguments/inspect-*`); no new capture. Seeds: none (pragmatic mode; the Cli fixtures cover every type).

## Done when

- Green: the Core layout-report rows (ERD 28, workflow 28 + 1, timeline 9, waterfall 7, tree 3, class 2, CliSeam 6 of
  7) and the Cli `Validate_and_inspect_match_node` `layout/*` and `arguments/*` rows, `DispatchTests` 2.
- Still red, owned elsewhere: CliSeam `architecture-validate-failure-json` (`subject.path`, C14), `layout/*` rows whose
  difference is repair content (C14), `layout/inspect-overflow-label` / `architecture-validate-failure` if only repair
  content differs.
- Full Core / Cli / Mcp against C8 (Core 351, Cli 119, Mcp 2), none newly red.

## Out of scope

- `ValidateCommandTests.Unclassified_render_failure_names_the_input` is stale since C5 (its input,
  `erd-unplaced-labelled`, now renders); a line on PORT-033.
- The C6 side note (`fromSide: "auto"` schema rejection in `--layout-json`) is checked once with the fixture set; a card
  only if it reproduces.

## Outcome (2026-12-16)

- **Commit on `repin-335`:** `59c20c4` (plan, plan review and implementation; pushed).
- **Red at `59c20c4`: Core 268 of 7,126 (C8: 351), Cli 82 (C8: 119), Mcp 2.** No test turned red. Green now: ERD 28,
  workflow 28 + 1, timeline 9, waterfall 7, tree 3, class 2, CliSeam 5 of 7; Cli `Validate_and_inspect_match_node`
  50 → 15, `DispatchTests` 2.
- **Still red, owned elsewhere:** CliSeam `architecture-validate-failure-json` (`subject.path`) and
  `workflow-measured-failure-json` (`verifiedRepair`), Cli `architecture-validate-failure*`, `inspect-overflow-label`,
  `overflow-label-*`, `workflow-measured-failure*` (all C14); Cli architecture `validate/*-standard|json` (checker
  issues, C11); `Unclassified_render_failure_names_the_input` (stale, PORT-033).
- **Beyond the plan:**
  - the class report carries `routedOverlapProbes` / `boxSeparationPairs` as 0 until C14 ports the class probes
    (`ponytail: C14`); upstream also prints 0/0 under `--layout-json`;
  - `LayoutReport.Failed` now builds the partial failure report for architecture and class;
  - the MCP test that used sequence as the `--layout-json` refusal now uses explainer;
  - `WorkflowReceiptTests` compares the compiler receipt to the golden without the two leading keys.
- **Checks:** the C6 side note does not reproduce (same stdout, stderr and exit as Node). `--json --with-layout` on
  seven upstream examples (dataflow, tree, class, lifecycle, timeline, waterfall, erd) gives Node's `layout` key and
  receipt keys.
- **Reviews** in `docs/reviews/2026-12-16-PORT-027/`: plan, Vibe 0/2/0 (both taken); implementation, Vibe 0/0/1. No Fable.
