Review complete. Everything below is from read-only inspection of the working tree at `8e746f6` plus the stated test run; no files were changed, no commands beyond read-only git/grep were run.

## 1. Earlier-round findings

Round 1 was plan-only with counts 0/0/0 (`docs/reviews/2026-12-17-PORT-034/round-1-plan-decisions.md`: "No findings"), so there are no findings to mark FIXED / NOT FIXED / OBSOLETE — round 1 had none. Its two notes:

- Q5 (Cli needs its own `DisableParallelization` collection for the contact-sheet port-default test): **FIXED**. `tests/Archify.Net.Cli.Tests/UpstreamDefaults.cs:24-25` declares `PortNoticesCollection` with `DisableParallelization = true`, and `PortNoticesContactSheetTests` (:28-48) is a real test that renders `BrowserReceipt.ContactSheetHtml` twice — once with the seam on, once with `Override = null` inside try/finally — and asserts the two sheets differ by exactly the one swapped block.
- Q6 (A1 has no test): **still ACCEPTED-RISK, unchanged**. I re-read the three subprocess tests: `InvariantGlobalizationTests.cs:36-37` asserts only exit code + `File.Exists`; `McpPipelineToolTests.cs:332-358` asserts tool count 5, `ok`, recommendation type; `:360-400` asserts `ok`/`command`/`status`/file existence (Browser category). `CliTestHost.Run` (CliTestHost.cs:133-149) runs `Cli.Run` in-process; the only spawned processes in Cli tests are git/icacls (CliTestHost.cs:88-115) and cmd.exe path semantics (`PathSemanticsTests.cs:684`). No parity comparison runs the port's renderer in a subprocess, so the seam cannot be bypassed by one.

The accepted red rows are not worsened: the given run shows exactly the 5 known failures (Core 2, Cli 1, Mcp 2), and this change touches only the notices block, not the SVG (TZ-001/WB-001) or skill-package (PORT-033) paths.

## 2. Can port-default tests clobber `SoftwareNotices.Override` for parity tests?

No. **VERIFIED** on both axes:

- Restore path: Core `FeedbackLinksDefaultTests` constructor sets `(false, null)` and `Dispose` restores `(true, UpstreamNotices)` (`tests/Archify.Net.Core.Tests/UpstreamDefaults.cs:29-30`); xUnit calls `Dispose` even on test failure, and the tuple assignment cannot throw, so `Override` cannot be left null after the class. The inner `SwappedOnce` (:129-139) has no try/finally, but the class `Dispose` covers it. The Cli `PortNoticesContactSheetTests` is not `IDisposable` but wraps the null window in try/finally and restores in `finally` (`tests/Archify.Net.Cli.Tests/UpstreamDefaults.cs:36-47`).
- Concurrency: both port-default collections carry `[CollectionDefinition(DisableParallelization = true)]` (Core UpstreamDefaults.cs:22-23, Cli UpstreamDefaults.cs:24-25). The xunit.core 2.9.3 doc for that property reads "Determines whether tests in this collection runs in parallel with any other collections" — `true` means the collection never runs while any other collection in the same assembly (each assembly gets its own testhost) reads `Html`. Even if it did overlap, the failure mode is a loud golden mismatch, never a silent pass.

## 3. Explainer `data-revision` / embedded-diagram payloads outside the seam?

No. **VERIFIED**: embedded native diagrams render through `ExplainerDiagrams.cs:357` → `ArchifyNet.Render` → `RenderDiagramHtml` → the per-call `Template` property (`Archify.cs:37`, used at `:83`), which reads `SoftwareNotices.Html` per render. The explainer page head reads `Html` per call too (`ExplainerRender.cs:579`, reached via `ExplainerPipeline.Render` → `ExplainerRender.Render`, ExplainerPipeline.cs:52-53). The only statics in the explainer path are `Css`/`Favicon`/icons and regex caches (ExplainerRender.cs:160,214,219); `ExplainerBundle.Pack` gzips per call — no cache, no static prepared bundle. `data-revision` is `ExplainerBundle.Revision` over the prepared-diagram identities (ExplainerRender.cs:263, ExplainerBundle.cs:36-49), so it covers the child HTML bytes — which is why the four showcase pages' `data-revision` lines changed (numstat: 3/3 lines per page, and the new pages contain `Archify.Net` in the block). `ExplainerParityTests.NormalizePage` (ExplainerParityTests.cs:366) inflates only `"htmlGzip"` payloads; it never strips the notices block or the revision, so parity comparisons still cover both against Node's bytes. With the seam on, port == Node including revision and payloads (the run shows no new explainer failures); with the seam off, the port-block embedded payloads are pinned by `Showcase_pages_are_the_ports_render_of_their_drafts` (Core UpstreamDefaults.cs:104-115), whose four pages do contain embedded diagrams.

## 4. `FromDirectory` vs embedded resource bytes

Yes, identical. **VERIFIED**: `.gitattributes:5-8` marks `/LICENSE`, `/LICENSE-MIT`, `/NOTICE`, `/THIRD_PARTY_NOTICES.md` as `-text` and `:10` marks `upstream/** -text`, so git never rewrites line endings; I checked all eight files — first bytes are ASCII (`41 72 63`, `0a 20 20`, `4d 49 54`, `23 20 54`: no BOM) and zero CR bytes. MSBuild embeds the raw file bytes (`Archify.Net.Core.csproj:20-23`, `..\..\` = repo root); `Resources.Text` (Resources.cs:14-20) decodes UTF-8 with `detectEncodingFromByteOrderMarks: false`; `FromDirectory`'s `File.ReadAllText` (SoftwareNotices.cs:28-29) uses BOM-detecting UTF-8 — with no BOM present, both yield the same string. `Notices_block_carries_the_ports_four_files` (Core UpstreamDefaults.cs:118-126) pins `FromDirectory(RepoRoot) == Html`, so any future BOM/CRLF drift between build-time embed and runtime read fails that test.

## 5. Assumptions

| Assumption | Proof |
|---|---|
| A1: no parity comparison runs the renderer in a subprocess | No test (accepted round 1); verified by reading the three subprocess tests (Q1/Q6 above) and `CliTestHost.Run` being in-process. ASSUMPTION, code-reading only |
| A2: nothing caches `Html` before the module initializer | grep over `src`: the only readers of `SoftwareNotices.Html` are `Archify.cs:37`, `ExplainerRender.cs:579`, `BrowserReceipt.cs:251`, all per call; `Embedded` is reachable only through `Html`; the old caching site was removed (`Archify.cs:36-37`). VERIFIED |
| Notice files hold no `$` (so `InTemplate` needs no `$`-pattern expansion) | `Notice_files_hold_no_dollar_sign` now checks upstream's and the repo-root files (`SoftwareNoticesTests.cs:52-58`); passed in the run. VERIFIED by test |
| Upstream files on disk == the previously embedded upstream resources, so goldens/receipt byte counts/hashes stay Node's | `Script_equals_upstreams_bytes` pins length+sha256 of the disk-built block against the captured Node fixture (`SoftwareNoticesTests.cs:15-25`), plus every golden/receipt comparison passing in the stated run. VERIFIED by test |
| The port's block differs from upstream's and names Archify.Net | `Notices_block_carries_the_ports_four_files` asserts `NotEqual` + `Contains("Archify.Net")` + JSON round-trip to the repo-root files (Core UpstreamDefaults.cs:118-126). VERIFIED by test |
| Port-default collections are isolated from parity tests | `DisableParallelization = true` semantics (xunit.core 2.9.3 doc) + constructor/Dispose/finally (Q2). VERIFIED |

Considered and rejected as findings: the `Override` race (cannot occur, and would fail loudly anyway); BOM/CRLF divergence (none present, `-text`, pinned); a page kind missing the block in real runs (`Override` is null in every real run, and all four page kinds — diagram, explainer, embedded diagram, contact sheet — read `Html` per call); a parity blind spot (`NormalizePage` does not strip the block or `data-revision`, and every comparison stays whole-output against Node's bytes).

**Findings: none.**

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 0
exit code 0, 5.5 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-2-implementation-out-20261217-063353
