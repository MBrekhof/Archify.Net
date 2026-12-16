REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The implementation of card PORT-027 (chain card C9) on branch `repin-335` of C:\Projects\Archify.Net:
`git diff ddec50d..59c20c4 -- src tests`. It makes `validate --layout-json` work for all ten native diagram types,
adds `validate --json --with-layout`, the v3.3.5 explainer and `inspect` texts, and the MCP `withLayout` parameter,
against upstream archify v3.3.5 (`C:\projects\archify\archify`).

Read first: the plan `docs/superpowers/plans/2026-12-16-port027-layout-reports-335.md` (its decision 4 was tightened
by the plan review).

Already green: every Core layout-report row (ERD, workflow, timeline, waterfall, tree, class), the Cli `layout/*` and
`arguments/*` validate rows except those listed below, and `DispatchTests`. A spot check of `--json --with-layout` on
seven upstream examples (dataflow, tree, class, lifecycle, timeline, waterfall, erd) matched Node byte for byte in the
`layout` key.

Known red, owned by other cards (do not report): `architecture-validate-failure*`, `inspect-overflow-label`,
`overflow-label-*` (C14: `subject.path`, fix texts), `workflow-measured-failure*` (C14: `verifiedRepair`), architecture
`validate/*-standard|json` checker issues (C11).

# Be pragmatic

Report only a different report, receipt, exit code or rejection than Node for a realistic `validate`, `inspect` or
MCP call. Not wanted: schema-invalid input, NaN, odd unicode, unreachable branches, style, naming, praise. An empty list
is the right answer when the code is sound.

Focus:
1. `LayoutReport.FromSvg` against `renderers/shared/layout-report.mjs:73-147` on the SVG that dataflow, lifecycle and
   sequence actually emit (edge groups, composition points, node rects).
2. The per-type `ArchifyNet.Layout` dispatch and the class partial report.
3. `Validate.cs` gate order and the `--with-layout` receipt.

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- the C# file:line against the upstream file:line;
- the concrete realistic input;
- the fix;
- VERIFIED or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
