# PORT-034: the notices block carries the port's own four files

Card PORT-034 (CARD-3588). Branch `repin-335`. Martin, 2026-12-15: follow decision 3 of
`2026-12-14-port014-upstream-335.md` ("Apache-2.0 accepted; the port emits its own notices block"). C1 built it the
other way: `src/Archify.Net.Core/Archify.Net.Core.csproj:17-21` embeds `upstream/{NOTICE,LICENSE,LICENSE-MIT,THIRD_PARTY_NOTICES.md}`,
so every page's `<script id="archify-software-notices">` is upstream's byte for byte and names no Archify.Net.

Already in place (C1, not touched here): the repo-root four files (the port's: `NOTICE` +22 lines, `THIRD_PARTY_NOTICES.md`
+55, `LICENSE-MIT` +1 copyright line, `LICENSE` identical to upstream's), LF, no `$`, no `<`; byte-identical copies in
`skill/archify/`; packed into `archify` and `archify-mcp` (`Archify.Net.Cli.csproj:16`, `Archify.Net.Mcp.csproj:15`).

## Decision: a seam, not a golden rewrite (changes the card's test (b))

The card's test (b) asks for a parity helper that replaces upstream's block in each golden by the port's block, with
every page-level comparison routed through it. That fails on more than pages: CLI receipts record the page's `bytes`
(e.g. `tests/fixtures/cli/finalize-exit/outcomes.json`, 946,936) and delivery sidecars its sha256, so every receipt
comparison would need its own rewrite, and a comparison site missed by the helper fails silently only if it is never
reached.

Instead, the same seam C1 used for the feedback footer (decision 8, `TemplateWriter.FeedbackLinksWhenAbsent`):

- `SoftwareNotices.Html` returns an internal `Override` when set, else the embedded block.
- Each test assembly's `UpstreamDefaults` module initializer sets `Override` to the block built from `upstream/`'s four
  files. Every parity comparison (pages, receipts, hashes, byte counts) then stays a whole-output comparison against
  Node's bytes, with no helper and no site to miss. No test compares page bytes across a subprocess (checked:
  `InvariantGlobalizationTests` asserts only exit code and file existence; the two MCP stdio tests assert receipt
  `ok`/`status`/tool count).
- The port's real block is pinned by tests that run with `Override` cleared (Core's `PortDefaultsCollection`, which
  already disables parallelisation for the feedback seam).

The plan review's concern on C1 (replace the block, never skip a byte range, so any other `<head>` change still fails)
holds: parity pages are compared whole, and the port-default tests compare the whole port page with the seam page
after swapping exactly one block.

## Changes

1. `Archify.Net.Core.csproj`: the four `notices/*` resources come from `..\..\{NOTICE,LICENSE,LICENSE-MIT,THIRD_PARTY_NOTICES.md}`.
2. `Shared/SoftwareNotices.cs`: `internal static string? Override;` `Html => Override ?? Embedded.Value`;
   `internal static string FromDirectory(string dir)` (the block from four files on disk; used by the three
   `UpstreamDefaults` and the tests).
3. `Archify.cs`: `ArchifyNet.Template` caches the raw template and inserts `SoftwareNotices.Html` per call (one
   `IndexOf` and concat per render), so clearing `Override` in a test takes effect. `ExplainerRender.cs:579` and
   `BrowserReceipt.cs:251` already read `Html` per call.
4. `UpstreamDefaults.cs` in Core, Cli and Mcp tests: also set `SoftwareNotices.Override = SoftwareNotices.FromDirectory(<repo>/upstream)`.
5. Core `FeedbackLinksDefaultTests` (the port-default collection): its constructor also clears `Override`; `Dispose`
   restores it. Its `Showcase_pages_are_the_ports_render_of_their_drafts` then needs the four
   `showcase/explainer/*.html` pages re-rendered with the port's block (`archify deliver explainer <case>.archify.md
   <case>.html --quality standard`, the built exe, sidecars not committed, as C12 did).
6. Tests (`SoftwareNoticesTests` and the port-default collection):
   - (a) kept: `Script_equals_upstreams_bytes` (upstream's files through `Script(Text(...))` equal the captured length
     and sha256); its `Html` comparison now reads "the seam is on".
   - new, port default: `Html` equals `FromDirectory(repo root)`, differs from upstream's, contains `Archify.Net`, and
     its JSON parses back to `Text(repo-root files)`.
   - new, port default, (b) once per page kind: a workflow diagram page, an explainer page and the contact sheet
     (`BrowserReceipt`, if callable from Core tests; else one Cli test in a non-parallel collection) rendered with the
     port's block equal the seam page with upstream's block (found exactly once) replaced by the port's.
   - (c) kept: `Script_round_trips_and_cannot_close_its_element` (synthetic `</script>` in a notice file).
   - `Notice_files_hold_no_dollar_sign` checks the repo-root files too (`InTemplate` does not expand `$` patterns).
7. `docs/deviations.md`: one row (the port's pages carry Archify.Net's four files; upstream's carry Archify's; tests
   render with upstream's through the seam). `README.md:388`: the block carries the port's files.

## Assumptions

- A1: no parity comparison runs the renderer in a subprocess. Checked by reading the three subprocess tests above.
- A2: nothing caches `SoftwareNotices.Html` before the module initializer runs. The `Embedded` lazy is only read through
  `Html`; `ArchifyNet.Template` stops caching it (change 3).

## Not in this card

Re-translating the showcase drafts (PORT-033); the skill package (PORT-033).
