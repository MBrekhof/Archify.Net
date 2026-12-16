REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The plan for card PORT-027 (chain card C9) on branch `repin-335` of C:\Projects\Archify.Net:
`docs/superpowers/plans/2026-12-16-port027-layout-reports-335.md`. It makes `validate --layout-json` work for all ten
native diagram types, adds `validate --json --with-layout`, and fixes the `inspect` texts, against upstream archify
v3.3.5 (`C:\projects\archify\archify`).

Check the plan against the live tree:
- upstream: `bin/cli/artifact-commands.mjs` (`commandValidate`), `bin/archify.mjs` (`inspect`),
  `renderers/shared/layout-report.mjs`, `renderers/shared/cli.mjs` (`writeDiagram`), and each
  `renderers/<type>/render-<type>.mjs` CLI branch;
- the port: `src/Archify.Net.Cli/Commands/Validate.cs`, `src/Archify.Net.Cli/Cli.cs`, `src/Archify.Net.Core/Archify.cs`
  (`ArchifyNet.Layout`, `Run`), `src/Archify.Net.Core/Shared/LayoutReport.cs`, each `<Type>Renderer.cs`,
  `src/Archify.Net.Mcp/ArchifyTools.cs`;
- the expected outputs: `tests/fixtures/cli/layout/`, `tests/fixtures/cli/arguments/` (validate-with-layout-*,
  validate-layout-json-unsupported*, inspect-*).

# Be pragmatic

Report only what would make the port print a different report, receipt or rejection than Node for a realistic
`validate`/`inspect` call. Not wanted: schema-invalid input, NaN, odd unicode, unreachable branches, style, naming,
praise. Missing a step of upstream's order or a key in a report counts. An empty list is a fine answer.

Focus:
1. Is the per-type layout-mode table in the plan right (which types skip `renderSvg`, which return a partial report on
   failure, which propagate)?
2. Is anything in `commandValidate`'s `--with-layout` path (gates, `ARCHIFY_LAYOUT_REPORT_PATH`, the readable-report
   check, the `layout` key position) missing from the plan?
3. Any row in the listed fixtures the plan would not turn green that it claims to, or vice versa.

Per finding:
- a severity: BLOCKING or SHOULD-FIX;
- the plan section against the upstream or port file:line;
- the fix to the plan;
- VERIFIED or ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
