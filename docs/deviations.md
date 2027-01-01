# Known deviations from upstream

Back to [`README.md`](../README.md).

## Core library, renderers and repository evidence

- The explainer type (one-page answers with build-time Pele charts) is ported: the charts in PORT-008 (see [Pele charts](#pele-charts-port-008)), the type itself in PORT-009 (see [Explainer](#explainer-port-009)). `ArchifyNet.Render` and `ArchifyNet.Validate` still refuse `explainer` with `NotSupportedException`: it is reached through `ArchifyNet.RenderExplainer`, `ExplainerPipeline` and the CLI. `skill/archify/SKILL.md` is re-derived from the 3.5.0 skill (PORT-070).
- `Check` throws `NotSupportedException` when `RequireProvenance` is set: provenance is checked by `archify check --require-provenance`.
- `Validate` returns the render diagnostics followed by the checker's. On a check failure upstream `validate` returns only the checker's.
- Schema errors come in a different order when integer-like keys follow named keys in the authored JSON. The set of errors is the same.
- Brand diagnostics come in a different order when a brand is pinned as `{url, sha256}`. Upstream appends capture failures after the synchronous problems. The set is the same.
- A URL with whitespace in its userinfo part is treated as no URL. WHATWG percent-encodes the whitespace instead.
- `DiagramLoader.Parse` stops at nesting depth 64. `JSON.parse` has no limit.
- A raw lone surrogate inside a C# input string becomes U+FFFD. The escaped form `\udXXX` renders when the input is read by the CLI (from v3.3.5 on, showcase validation reports it as `source/malformed-text` first); a caller-built `JsonNode` that keeps it escaped fails rendering with `internal/unclassified` (`Non_diagnostic_renderer_error_returns_internal_unclassified`).
- *Word breaks:* `Js.WordBreaks` matches V8's `Intl.Segmenter` word granularity (UAX #29) except in three places. (a) Han, Hiragana, Katakana, Thai, Lao, Khmer and Myanmar runs need ICU's dictionaries. On Windows the port asks the operating system's `icu.dll` (WB-001; ICU 72.1 against Node's 77.1: every text of the examples and fixtures breaks the same, a word only the newer dictionary knows would not; a Thai, Lao, Khmer or Myanmar digit beside `.` or an ASCII digit, as in `๑.๕`, splits where V8 joins it). Off Windows, or without a usable `icu.dll`, such a run splits per grapheme; that shows in sequence notes, in wrapped tree labels, timeline titles and lifecycle captions (since v3.5.0), and in wrapped dataflow labels of the automatic showcase layout (`first-draft.mixed-port-recovery` differs from upstream in exactly one such label). (b) The grapheme-cluster handling differs in both directions. V8 splits inside clusters the port keeps whole: a Prepend (e.g. U+0600) before a space, and a jamo next to a Hangul syllable. The port splits across clusters V8 joins: a ZWJ before a pictograph after a letter (UAX #29 WB3c; `"a‍😀"` is one word in V8, two in the port) and a Format/Prepend-led cluster after a letter (`"a؀b"` is one word in V8, `["a","؀b"]` in the port). (c) The port assumes a non-POSIX host locale; under a POSIX/`LANG=C` default V8 splits `api.example.com` at the dots. Class wrapping and the zh-CN locale are byte-exact.
- *Time zones before the OS zone table's history:* conversions use the operating system's zone data, not Node's bundled tzdata. On Windows (TZ-001) `TimeZoneInfo` answers from the start of the history it has for a zone, and `icu.dll` (ICU 72.1, tzdata 2022g) before that and for the ids `TimeZoneInfo` cannot resolve; local mean time (roughly pre-1900) is therefore exact. What still differs: (a) a zone whose first OS rule has no start date has that rule extrapolated backwards to the end of local mean time — `Pacific/Chatham`/`Australia/Lord_Howe` in 1970 read +13:45/+11:00 instead of +12:45/+10:00; (b) the history of the ids that tzdata 2024b turned into links (`CET`, `EET`, `MET`, `WET`); (c) recent rule changes Windows lacks, such as `America/Chihuahua` from 2022 and `Asia/Almaty` from 2024. Off Windows local mean time is cut to whole minutes. UTC and fixed offsets are exact for every year. Past 9999-12-31 the zone's last rule continues, daylight saving included, as in V8 (year-10000 rows pinned by fixture).
- *`Date.parse` outside the schema shape:* strings the timeline schema rejects (`2026-10-01 10:00:00Z`, offset-less timestamps) are `NaN` in the port; unreachable through `Render` because the schema gate runs first.
- *Time zone ids the OS cannot resolve:* `meta.timezone` ids that V8's ICU accepts but the host's ICU list does not have are rejected with `timeline/invalid-timezone`. The set varies with the OS build. On Windows with ICU 72.1 it is `Asia/Urumqi`, `Asia/Kashgar`, `Antarctica/Vostok` and `America/Coyhaique`; off Windows it is the `SystemV/*` legacy ids.
- *Time zones by host:* Windows with `icu.dll` matches IANA ids case-insensitively, as V8 does. Off Windows only exact-case IANA ids are accepted. On Windows without `icu.dll` (before Windows 10 1903, Server 2019) only UTC and fixed offsets are accepted (card TZ-002).
- With `InvariantGlobalization` on, `localeCompare` orderings (unknown-component suggestions, brand suggestions, workflow placement repair ties) compare ordinally instead of by ICU root collation (card GLOB-001).
- A valid-JSON root that is not an object reports `input/json-parse`. Upstream reports `schema/type` at `/`.
- `Js.Sort` equals V8 only for consistent comparators. A comparator that returns NaN diverges.
- The remote brand form `{url, sha256}` reports `brand/capture-unavailable` and makes no network call.
- On a failed render `Layout` is `null`. Upstream emits a partial layout report.
- `Diagnostic.Path` throws `InvalidOperationException` when `subject.path` is not a string. Upstream reads `undefined`.
- A forwarded checker diagnostic without a message gets `""` as its message. Upstream omits the key.
- The unpinned-URL hint text can differ from WHATWG `url.href` for IDN hosts, `|`, `%7e`, and backslashes in query or fragment.
- `Check` hashes the UTF-8 encoding of the string it is given. A lone surrogate hashes differently from Node's raw file bytes.
- *Evidence, root identity:* `repository-evidence/root-identity-indeterminate` is unreachable. The port compares the root with `git rev-parse --show-prefix`; upstream reaches that code only through a mocked stat.
- *Evidence, spawn errors:* Node's spawn error strings are synthesised (`spawnSync git ENOENT`, `spawnSync git ENOBUFS`). An errno outside the port's table prints its number.
- *Tree, no Chrome inside a render:* upstream retries a Showcase tree that is still too small to read, or a tree that overflows its authored canvas, with label widths measured in Chrome, and keeps the first result when Chrome is missing. The port never starts a browser for a render, so it always keeps the first result (PORT-053).
- *Evidence, git environment:* every inherited `GIT_*` variable is dropped for every git child. Upstream does so for the explainer and for drift capture, but passes them on in a plain render, where a git hook's `GIT_DIR` can redirect the check. A `safe.directory` that exists only in `GIT_CONFIG_*` variables has no effect in the port.
- *Evidence, which git:* the port starts git only from an absolute PATH entry, never by its bare name.
- *Evidence, `root-unreadable`:* the message names the whole requested root where Node names the first missing path component.
- *Evidence, `realRoot`:* the port resolves only the final link of `RepoRoot`. When the root is reached through a junctioned or symlinked parent directory, `repoRoot` in diagnostic subjects and the paths in the `not a Git repository` and `root-not-top-level` messages differ from Node's; the verdict is the same.
- *Evidence, non-ASCII hosts:* the port rejects five hosts WHATWG URL accepts, because `IdnMapping` enforces the hyphen, label-length and non-empty-label rules. By input: `https://-bücher.example/x/y`, `https://bücher-.example/x/y`, `https://ü` + 70 `a` + `.example/x/y` (a 71-character label), `https://bücher..example/o/r` and `https://xn--bcher-kva..example/o/r` (empty label).
- *Evidence tests:* the `subdirectory-root` receipt is Windows-only (its path separator).
- *Workflow, extreme node `width`/`height` (PERF-003, [archify#1072](https://github.com/tt-a1i/archify/issues/1072)):*
  upstream's port-candidate probe (`automaticPortCandidates`) walks a node side in 12px steps. On a node around `1e17` wide
  and up those steps vanish in floating-point rounding, so most steps re-test the same point: `1e25` takes seconds, `1e26`
  minutes, and from about `1e30` upstream never returns. The trigger is two automatic edges between the same pair of nodes.
  The port skips the steps whose rounded probe points equal the previous step's (`WorkflowCompilation.NextProbeOffset`),
  which cannot change the result. Every input upstream finishes gives the same output (`perf3-wide-*` rows up to `1e25`).
  Where upstream does not finish, the port returns what the walk would have found: the 1e30-wide and 1e308-high inputs fail
  within a second (`WorkflowProbeTests`). This also ends the hang of `deliver`/`finalize explainer` on a draft that references
  such a workflow (the port renders native diagrams in process, with no timeout). Non-finite geometry (`width: 1e309`, columns
  summing past 1e308) never reaches the walk: it fails `schema/type` or `workflow/non-finite-node-geometry` first, as upstream
  does. Still open: the same huge
  node with huge edge `width`s (around `1e25`) hangs the port too, because the probes move but stay inside the edges' clearance
  (card PERF-004, parked).

## CLI (phase 5)

Commands and configuration:

- The CLI reads no `ARCHIFY_*` environment variable (upstream honours `ARCHIFY_QUALITY_PROFILE`, `ARCHIFY_REPO_ROOT`,
  `ARCHIFY_CHROME` and others). Use `--quality` and `--repo-root`.
- `compare`, `brands`, `migrate` and `preview` are not ported. They answer `Unknown command` with exit 2, and so do the new commands of v3.5.0
  ([Re-pin to v3.5.0](#re-pin-to-v350-port-049)).
- Help is upstream's usage text minus those four commands, plus an `archify install-browser` line (a command upstream does not have).
- Explainer documents (PORT-009): `validate`, `deliver`, `render`, `check`, `patch`, `finalize` (with `--browser-check`) and the
  explainer browser gate of `browser-check` and `visual-check` take them as upstream does. Differences:
  - The explainer browser gate reads the canonical Viewer from the page's srcdoc frame. Upstream looks for it as a separate CDP target
    (browser-check.mjs:131-133); the Playwright headless shell keeps the sandboxed srcdoc frame in process, so it has none, and
    upstream driven at that shell would fail `explainer/browser-diagram-focus` at every viewport of every page whose steps link a
    diagram (on upstream's default desktop Chrome both agree). The port's verdicts are upstream's without those failures.
  - The gate runs on Playwright, not raw CDP: a page with JavaScript disabled is a context with `JavaScriptEnabled = false`, and each
    reset opens a fresh context, so its storage starts empty (upstream clears `localStorage` on the first page only). Console errors
    of the srcdoc Viewer are not collected (upstream does not see an out-of-process Viewer's either), and the Viewer has no target id.
    Measured values are not compared with upstream's, only verdicts, group statuses and diagnostic codes (Decision 4).
  - `render explainer` on a draft whose chart front matter is not valid YAML (or an unreadable draft) prints the error's message,
    exit 1. Upstream has no diagnostic boundary there and Node prints the raw stack.
  - The prepared bundle is passed in memory (upstream's `ARCHIFY_EXPLAINER_PREPARED` file), so the bundle-file read failures of
    `readPreparedBundle` (`explainer/prepared-invalid`: missing file, invalid JSON, over 64 MiB) cannot occur; the 64 MiB limit is
    still checked. Pages are rendered and checked in process, so a checker diagnostic names the output (deliver) or a temporary
    page path that is never written (validate) where upstream names its staged candidate.
  - Patching a page that carries no explainer payload (a native diagram) reports the payload's own `explainer/patch-payload`
    message; upstream reports "Embedded native diagram payload cannot be inflated." (patch.mjs:26 tests `error.diagnostics`).
- `archify examples` writes to `./examples/` in the current directory (upstream writes into the installed skill folder). It checks
  an example's `meta.output` against the current directory, where upstream checks against the skill root.
- `archify doctor` checks the .NET runtime, the embedded resources, git on PATH and the Playwright Chromium install, in upstream's
  `[ok|missing|invalid]` format. It looks for Chromium in Playwright's default location only and ignores `PLAYWRIGHT_BROWSERS_PATH`,
  so it reports `[missing]` for a relocated browser store.
- `deliver --open` does not open anything. It reports upstream's `unsupported` fallback (`{requested:true, status:"unsupported",
  target, method:null}`) and its stderr notice.
- No `update` block in the `deliver` and `finalize` receipts, and no update-notice lines.
- Hand-ported dispatch, no System.CommandLine: messages, check order and exit codes are upstream's.

Browser gates:

- Pinned Playwright Chromium (headless shell) only; there is no system Chrome or Chromium fallback. Launch flags are Playwright's
  defaults, not upstream's list (measured metrics are identical on the real-browser receipts). Timeouts are Playwright's defaults.
- When Chromium is missing, `browser-check`, `visual-check` and `finalize` report upstream's "Chrome unavailable" result (status
  `skipped`, exit 2, `viewer/chrome-unavailable`), but the error and fix text name `archify install-browser` where upstream names
  `ARCHIFY_CHROME`. The receipt keeps upstream's `chrome{status,executable}` key names; `executable` is Playwright's path.
- `visual-check` PNG bytes depend on the browser build and are not golden-compared.
- Staged screenshots live in a private temp directory, not beside the evidence. In place of upstream's staging directory, an
  exclusive probe file `.archify-evidence-<guid>.tmp` is created and deleted in the evidence directory before the browser starts, so
  a directory where files cannot be created is refused there, as upstream refuses it.

Atomic output is not ported (all of upstream's `atomic-output.mjs`, `owned-temp-directory.mjs` and `recover-output.mjs`). Artifacts and
sidecars are written to a temp file and swapped in with `File.Replace` or `File.Move`, with a short retry on sharing violations.
The directory lock (`.archify-delivery-lock.json`) and the pending journal are kept. The visible effects:

- A target, sidecar or lock replaced by another process during a delivery is not detected: the last writer wins (D1). The lock still
  stops cooperating archify processes.
- Hard-linked artifacts and sidecars are accepted, in `deliver`, in plain `check`, in `browser-check`, `visual-check` and `finalize`
  (D2): `output/target-hardlinked` and `delivery/provenance-hardlink-unsupported` never occur. A replacement with identical bytes passes
  the re-inspection.
- `render`, `deliver` and `finalize` onto an existing directory report `output/write` or `delivery/commit`, where upstream reports
  `output/target-not-regular-file` (D3).
- No rollback recovery directories and no `*-recovery-required` codes (D4). A commit failure after the HTML was replaced leaves the
  journal, so `check` fails closed, and the backup file is named in the `delivery/commit` evidence. A lock whose content write fails
  is reported as `delivery/lock-acquire`; upstream records a failed lock initialisation.
- `deliver` creates only the directory lock, not the legacy per-artifact lock (D5). `check` and `finalize` still read the legacy
  `<name>.delivery-lock.json`. Legacy migration paths (raw-head and legacy-extension journals and sidecars) are not looked for.
- Temp and backup files are `.archify-delivery-<guid>.tmp` and `.bak` in the target's directory (upstream: a staging directory, and
  a dot-file beside the target) (D6). `render` writes `.archify-render-<pid>-<guid>.tmp` beside the target.
- `visual-check` and `browser-check` publish evidence without a staging directory: no `committed-with-warning`,
  `viewer/evidence-cleanup-incomplete` or `publication` key. Same-kind replacement of the evidence directory between preflight and
  commit is not caught.
- `finalize` stage records hold `command: ["archify", …args]` instead of upstream's `[node.exe, archify.mjs, …]`, the stages run in
  process, a failed stage's `error.message` is `Command failed: archify <args>\n<stderr>`, and there is no `signal` key (D8).
  `finalize/receipt-publication` cannot arise; a failed receipt write is `finalize/runtime`.
- The `ARCHIFY_CHECK_MAX_BUFFER` case (`artifact/check-output-limit`) does not exist: the checker runs in process (D10).

Diagnostics and messages:

- A full-mode `internal/unclassified` diagnostic names the user's input in `subject.input`; upstream names its deleted temp snapshot. No known CLI input reaches it at v3.3.5 (its last one, `erd-unplaced-labelled`, renders since C5), so no test pins the subject.
- A valid-JSON root that is not an object (`[]`, `null`) reports stage `input` in the CLI receipt; upstream reports stage `render`.
- Messages that come from the OS or V8 are .NET's: `input/json-parse` reasons, `output/write`, `input/read` (Node's text is reproduced
  for ENOENT, EISDIR and EACCES only). Tests compare them by code and subject.
- A realpath failure other than ENOENT/ENOTDIR (EACCES, a symlink loop) in `check` crashes upstream with a stack; the port reports
  `inspection-failed` or reads through (unverified against Node).
- An input path such as `x.json.` (trailing dot or space) reports a trimmed `subject.input`.
- Off Windows, hard-link alias detection is lost and file identity falls back to resolved-path equality. Only the build is checked
  off Windows.

Windows path ceilings:

- A volume mount point (a junction to `\\?\Volume{…}`) counts as a link, and path semantics rejects its target as
  `windows-namespace-unsupported`; upstream's libuv treats a mount point as a directory.
- The native path calls (realpath, stat, lstat) give a fully qualified path of 260 characters or more the `\\?\` (or `\\?\UNC\`)
  prefix, as Node's `toNamespacedPath` does, so they work beyond MAX_PATH without `LongPathsEnabled`. Shorter paths keep their plain
  spelling, where Node namespaces every path. Unverified end to end: the development machine has `LongPathsEnabled=1`.

The four upstream examples listed in [`docs/status.md`](status.md#phase-5--cli-receipts-sidecars-lock-and-journal-playwright-browser-and-visual-gates) fail `finalize` in both implementations; this is card UPSTREAM-001
(CARD-2181), not a port defect.

## Pele charts (PORT-008)

The six chart types archify 3.2.0 draws with its vendored Pele 1.3.0 (pie, xychart, quadrantChart, sankey, radar, venn)
are ported in `src/Archify.Net.Core/Pele`. Each entry below says what differs, why, and which test pins it. Test names
are in `tests/Archify.Net.Core.Tests/ChartParityTests.cs` unless another file is named. Row names are `group/name`
seeds from `tools/chart-seeds/`. A deviation row is left out of `Matches_node` and pinned by its own fact.

### Platform and engine limits

- *pow depends on the OS:* V8 13.6 sends `**` and `Math.pow` to the C library's `pow`. Windows Node (UCRT) and Linux
  Node (glibc) disagree, for example on `10 ** 210`. The port matches Windows Node 24.12.0, which mints the goldens:
  `10 ** p` for integer p in [-330, 310] comes from a table captured there, and other bases use .NET's `Math.Pow`.
  Every power Pele reaches matches. Random bases with random exponents can differ in the last digit; Pele never computes them.
  Pinned by `JsMathTests.Matches_V8_bit_for_bit("pow")`; the `pow-sample` rows of the full run are informational.
- *JSON depth 256 in data files:* a chart data file nested deeper than 256 levels reports `The data file is not valid
  JSON.`. V8 parses any depth; the port's recursive parse would overflow the stack (about 1 KB per level). Pinned by
  `data/json-deep-unread-column` (300 levels) and `Deep_data_json_is_the_stated_deviation`.
- *Directive nesting 256:* a `%%{init}%%` directive whose JSON nests deeper than 256 levels is ignored as invalid JSON,
  with the same cap and reason. Pinned by `PeleCoreTests.Deep_directive_is_the_stated_deviation` (300 levels).
- *The `merge` nesting cap:* because of that cap, the config `merge` never recurses deeper than 256 levels. V8 merged
  20,000 levels. Same pin.
- *Lone surrogates:* a raw lone surrogate in directive text, inside a C# string, becomes U+FFFD (the text goes through
  UTF-8). A UTF-8 file cannot hold one, so only a string input (the library or MCP) reaches it. Not seeded. An escaped
  `\ud800` in a data file is kept, as in V8, and that row is compared.
- *No icon resolver:* icon names are stripped from labels, as upstream does when it has no resolver. The output does
  not differ.
- *Not ported:* Pele's canvas measurer (with `fontFamily` and `RE_FAMILIES`), `turnToFit`/`tighten`, zoom and mount.
  archify never reaches them.

### Fixed upstream defects

Each fix keeps the Node golden. A `-reference` row is the same chart written so that upstream already gives the
corrected result, and the fact asserts the port equals it.

- *xychart clamped y range ([pele#56](https://github.com/obsidianmd/pele/issues/56)):* upstream checks an explicit y
  range for `lo !== hi` before it clamps both ends to ±1e300. A range such as `1e301 --> 1e302` then collapses, and the
  chart draws 100 ticks at `NaN`. The port compares the clamped ends and falls back to the data, as `5 --> 5` does.
  Pinned by `xychart/pow-clamped-equal`, `-negative` and `Clamped_equal_y_range_is_the_stated_deviation`.
- *quadrantChart phantom box ([pele#57](https://github.com/obsidianmd/pele/issues/57)):* an empty quadrant or point
  label reserves a zero-size box, and point labels are pushed away from empty space. The port reserves a box only for a
  label with text; a radius-0 dot keeps its box, because the circle is drawn. Pinned by
  `quadrantChart/phantom-empty-quadrant-label`, `phantom-empty-point-label`, `stress-points` and
  `Empty_label_reserves_no_space_is_the_stated_deviation`.
- *quadrantChart Q1-Q3 ([mermaid#8525](https://github.com/mermaid-js/mermaid/issues/8525),
  [#8526](https://github.com/mermaid-js/mermaid/issues/8526),
  [#8527](https://github.com/mermaid-js/mermaid/issues/8527)):* Mermaid grammar slips that Pele copies.
  - Q1: the comment rule `[^}]%%` eats the character before `%%`, so `radius: 5%%x` loses the 5. The port lets only
    whitespace go with the comment (`\s%%`); `}%%` stays an error.
  - Q2: the coordinate rule `0(.\d+)?` has an unescaped dot, so `0x1` reads 1 and `0,5` drops the point silently. The
    port escapes the dot, and such input is a lexical error, as `[2, 0.5]` is.
  - Q3: keywords fire anywhere and without a word boundary, so `quadrant-1 Move to quadrant-2` fails. The port reads a
    keyword only as a whole word that leads a statement, and a statement in point form (`: [x, y]`) is a point.
  - Pinned by `QuadrantQuirkRows` in `Grammar_slips_are_the_stated_deviations`, and by the fuzz list.
- *xychart X1-X4 ([mermaid#8528](https://github.com/mermaid-js/mermaid/issues/8528),
  [#8529](https://github.com/mermaid-js/mermaid/issues/8529),
  [#8530](https://github.com/mermaid-js/mermaid/issues/8530),
  [#8531](https://github.com/mermaid-js/mermaid/issues/8531)), plus Q1 as above:*
  - X1: `HORIZONTAL` in any case but lower draws vertical. The port compares case-insensitively.
  - X2: `vertical`/`horizontal` are keywords anywhere, so `title verticality` fails. The port takes the orientation
    only as a whole word right after the chart keyword.
  - X3: a quoting slip breaks the markdown-string rules, so `` "`md`" `` draws its backticks. The port reads markdown
    strings as the quadrant grammar does. A malformed markdown string is a lexical error (Martin's decision).
  - X4: unquoted text drops the whitespace between its tokens, so `title Sales Report` draws `SalesReport`. The port
    keeps the whitespace as written; a gap holding a line break becomes one space (Martin's decision).
  - Pinned by `XyChartQuirkRows` in `Grammar_slips_are_the_stated_deviations`, and by the fuzz list.
- *sankey S1, blanks at a row's edge ([mermaid#8535](https://github.com/mermaid-js/mermaid/issues/8535),
  [pele#58](https://github.com/obsidianmd/pele/issues/58)):* Mermaid's per-row trim has no `m` flag, so it does nothing,
  and a tab indent, a trailing blank after the header or a blank row of spaces is a parse error. The port trims blanks
  at each row's edge outside quotes. A blank run that is a whole field still reads as in Node. Pinned by the S1 rows of
  `SankeyQuirkRows` (with `render-rejects-5`) in `Grammar_slips_are_the_stated_deviations`.
- *sankey S2, undecoded labels ([pele#59](https://github.com/obsidianmd/pele/issues/59)):* a node label writes its
  name, prefix and suffix with entities undecoded, while the band's `<title>` decodes them. The port decodes the label
  and measures the decoded text. Pinned by the S2 rows of `SankeyQuirkRows`.
- *sankey S3, non-ASCII names:* Pele 1.3.0 accepts only ASCII names (RFC 4180 TEXTDATA), so `Café` is a parse error.
  Mermaid has the same defect, reported many times: [#6822](https://github.com/mermaid-js/mermaid/issues/6822),
  [#7996](https://github.com/mermaid-js/mermaid/issues/7996), [#6155](https://github.com/mermaid-js/mermaid/issues/6155),
  [#7528](https://github.com/mermaid-js/mermaid/issues/7528). Pele 1.9.0 fixed it
  ([pele#8](https://github.com/obsidianmd/pele/issues/8), [pele#9](https://github.com/obsidianmd/pele/pull/9)), and the
  port uses the 1.9.0 alphabet and its invalid-XML name check. Pinned by `SankeyUnicodeRows` and
  `Sankey_unicode_names_and_unreadable_values_are_the_stated_deviations`.
- *sankey S4, strict numbers ([mermaid#8536](https://github.com/mermaid-js/mermaid/issues/8536),
  [pele#60](https://github.com/obsidianmd/pele/issues/60)):* upstream reads a value with `parseFloat`, so `12abc` is
  12 and an unreadable value draws as a 0-flow link. The port accepts only a whole decimal number; anything else is the
  error `Sankey diagrams need a number for each link's value, and "<v>" on line <n> is not one.`. `1e999` stays
  Infinity. Pinned by `SankeyValueRows` and the same fact.
- *Error-line remap ([mermaid#8537](https://github.com/mermaid-js/mermaid/issues/8537),
  [pele#61](https://github.com/obsidianmd/pele/issues/61), with the end-of-input comment there):* upstream counts an
  error's line in the text the diagram parsed, after front matter, comment lines, directives and leading blank lines are
  removed (and sankey's blank lines). At the end of the input Node reports the line after
  the last, which comes from the newline Pele appends. The port reports the line as written in the fence, for every
  type, and an error at the end of the input on the last content line. Pinned by `LineRemapRows`, the `lines` group,
  `Error_lines_count_the_fence_as_written`, `Every_error_line_holds_the_error` and the `L1` fuzz cases.
- *radar RA1 ([mermaid#8539](https://github.com/mermaid-js/mermaid/issues/8539),
  [pele#62](https://github.com/obsidianmd/pele/issues/62)):* a name that starts with `circle`, `polygon`, `true`,
  `false` or `title` (`circles`, `trueNorth`) is a parse error, because those terminals do not give way to a longer
  name as every keyword does. The port lets them give way, in name positions only; keyword glue such as
  `graticule polygonaxis` reads as in Node. Pinned by `RadarBoundaryRows` and `Radar_name_boundaries_are_the_stated_deviation`.
- *radar RA2 ([mermaid#8540](https://github.com/mermaid-js/mermaid/issues/8540),
  [pele#63](https://github.com/obsidianmd/pele/issues/63)):* the `Missing entry for axis` message writes the label with
  Mermaid's internal entity placeholders (`ﬂ°°35¶ßx`) and is cut at a line break. The port names the axis as the chart draws it, a line break as `#10;`/`#13;`. Pinned by
  `RadarQuirkRows` and `Radar_line_break_in_a_missing_axis_label_is_written_as_its_code`.
- *venn Q1 ([mermaid#8541](https://github.com/mermaid-js/mermaid/issues/8541),
  [pele#64](https://github.com/obsidianmd/pele/issues/64)):* the same comment rule as quadrantChart Q1. The port lets
  only whitespace go with the comment. A one-character token right before `%%`, which upstream silently eats, is now
  read normally. So `set A%% note` keeps the set A, and `venn-beta-%% x`, which Node draws, is an error. Pinned by the
  probe grid (`Venn_q1_grid_matches_the_patched_upstream`) and `VennQuirkRows`.
- *venn VN1 ([mermaid#8542](https://github.com/mermaid-js/mermaid/issues/8542),
  [pele#65](https://github.com/obsidianmd/pele/issues/65)):* a keyword followed by `-` and more of a name
  (`set-theory`, `text-books`) fails. The port reads it as a name, unless the `-` starts a number. Pinned by
  `VennSwapRows` (`Venn_stand_in_rows_are_the_stated_deviation`) and `VennQuirkRows`.
- *venn VN2 ([mermaid#8543](https://github.com/mermaid-js/mermaid/issues/8543),
  [pele#66](https://github.com/obsidianmd/pele/issues/66)):* a bare `title` takes the next line as its text, and that
  statement is lost. In the port a bare `title` is a parse error, as `title` at the end of the text already is upstream.
  Pinned by `VennQuirkRows`.
- *venn VN3 ([mermaid#8544](https://github.com/mermaid-js/mermaid/issues/8544),
  [pele#67](https://github.com/obsidianmd/pele/issues/67)):* `unknown set identifier` names ids with internal
  placeholders and is cut at a line break. The port names each id as the chart draws it and writes a line break as
  `#10;`/`#13;`. Pinned by `VennMessageRows` and `Venn_line_break_in_an_unknown_id_is_written_as_its_code`.
- *XML-invalid characters (UPSTREAM-008, obsidianmd/pele#72):* U+FFFE, U+FFFF and lone surrogate halves in any
  label, title or id reach the SVG, which is then not well-formed XML. Pele 1.9.0 still writes them. The port's escaper
  drops them, in every type, as it already drops C0 controls (and `Entities.AsDrawn` drops them from names in error messages too); the layout does not move. Pinned by `fixes/xml-*`,
  `radar/labels-xml-invalid-fffe`, `venn/id-xml-invalid`, `venn/label-xml-invalid-fffe` and
  `Xml_invalid_characters_are_dropped`.
- *pie invalid-value message (PORT-011, mermaid-js/mermaid#8545, obsidianmd/pele#73):* the `"<label>" has invalid value` message writes
  the label with internal placeholders and is cut at a line break. The port names the label as drawn, a line break as
  `#10;`/`#13;`. Pinned by `fixes/message-pie-*`, `Pie_invalid_value_names_the_label_as_drawn` and pie fuzz case 702.
- *radar overflow near 1e308 (PORT-011, mermaid-js/mermaid#8546, obsidianmd/pele#74):* a value whose `radius * (value - min)` overflows
  is drawn at the centre. The port divides first when the product overflows (halving when `max - min` itself overflows), so it draws the value at its true radius;
  every other value is computed as upstream. Pinned by `radar/values-overflow-radius`, `fixes/overflow-radar-half` and
  `Radar_overflow_is_the_stated_deviation`.

### Mirrored on purpose (grammar design, not defects)

- radar: a name that starts with a digit (`3d`) fails; an axis named exactly `circle`, `polygon`, `true`, `false` or
  `title` fails, as a reserved word; `title`, `accTitle:` and `accDescr:` fire mid-line, as in Mermaid's Langium grammar.
- Every type: `&#9829;` in a label is drawn `&♥`, as upstream draws it (core's Mermaid entity encoding).
- venn: a title cannot hold `#` or `;` (`title C# basics` is a parse error), and a numeric text id takes no label
  (`text A 5["l"]` is an error). Both come from `venn.jison`.

### Pele tests the port fails by design

Pele's own test "rejects what Mermaid rejects" fails in the port for two of its inputs: `sankey/render-rejects-5`, a
blank row of spaces (S1), and `sankey/render-rejects-6`, "rejects Café" (S3). The port draws both.

### Test method notes

- *Fuzz:* each type's fuzz corpus is Pele's own `random` and `mutator` over the type's seeds. Pele's oracle skips a
  mutated input over 2,000 characters before it compares. The capture applies that bound to the seeds: a seed over
  2,000 characters stays out of the corpus and is compared by its own row. Fuzz cases that differ by a stated
  deviation are listed by index in `FuzzDeviations` and checked by `Fuzz_deviations_are_the_stated_quirks`; the port's
  output for them is pinned in `tests/fixtures/charts/<type>.fuzz-deviations.json`. Re-mint both when a type's seeds
  change.
- *venn Q1 grid:* `tests/fixtures/charts/venn-q1-grid.json` holds 1,386 probes (every printable ASCII character and a
  few others before `%%`, in each lexer position). `node tools/chart-seeds/venn-q1-grid.mjs` regenerates it; run it
  after `tools/chart-seeds/venn-oracle.mjs` changes (`pie-fuzz-check.mjs`, `quadrant-fuzz-check.mjs` and `xychart-fuzz-check.mjs` check those three types' fuzz deviations against patched copies of their upstream chunks).

### Known leftovers (PORT-012)

Card PORT-012 collects the test and tooling minors of PORT-008 and these parked contrived-input cases:

- error messages (JSON strings, not SVG) can still carry U+FFFE or lone surrogates from a label;
- the venn test oracle's allowance for a styled line could accept a token that spans the dropped `;` on the right line.

## Explainer (PORT-009)

The explainer type of archify 3.2.0 is ported in `src/Archify.Net.Core/Explainer` (the parser, validator, preparation,
renderer, checker and panel patch), with the `validate`, `deliver`, `render`, `check`, `patch` and `finalize` commands and
the explainer browser gate in `src/Archify.Net.Cli`, and the `archify_patch` MCP tool. Pages equal upstream byte for byte
apart from the stated deviations below. Test names are in `tests/Archify.Net.Core.Tests/ExplainerParityTests.cs` unless
another file is named; row names are `group/name` seeds from `tools/explainer-seeds/`. The CLI deviations are listed with the
other CLI deviations, in the "Explainer documents" bullet of [CLI (phase 5)](#cli-phase-5).

### Stated deviations

- *Gzip payload (Decision 1, platform difference):* a page embeds each native diagram as a gzip payload. The port writes
  .NET's `GZipStream` at level 6 (upstream's level since v3.3.5, was 9); Node's zlib (Chromium's fork) writes a different, slightly smaller stream (`first-rental`'s
  child: 207,794 bytes against 206,599). Both inflate to the same bytes, no digest covers the payload, and `patch`, `check` and
  the reader all inflate it, so the difference is invisible to a reader. The tests compare the inflated payloads and the rest of
  the page byte for byte (`NormalizePage`). Pinned by `Gzip_payload_is_the_stated_deviation`. No upstream issue.
- *Default locale (Decision 3, product choice):* a draft without `@meta locale` renders as `en` (`lang="en"`, English controls)
  where upstream defaults to `zh-CN` (render.mjs:38). Every affected row is compared with its `.fixed` golden; the Node golden
  stays. Pinned by `Default_locale_is_en_the_stated_deviation`, `Fixed_goldens_differ_only_by_the_decided_fixes` and the
  `pages/no-locale` and `pages/r-no-locale` goldens. No upstream issue.
- *`patch` saves the patched draft (Martin, 2027-01-01; UPSTREAM-028, [archify#2290](https://github.com/tt-a1i/archify/issues/2290)):* a page carries no
  draft since v3.5.0, and upstream deletes the patched one, so a patched page cannot be patched again. The port writes it beside the page as
  `<page>.archify.md` or `.archify.json` and names it in the receipt (`draft`). It never replaces a file: when the name is taken by another text, the file is
  `<page>-2.archify.md`, and so on. When it cannot be written, the patch still succeeds, with `draft: null` and a line on stderr. Pinned by
  `Patched_page_passes_check_and_patches_again_with_its_draft`, `The_patched_draft_never_replaces_a_file_and_works_from_another_folder` and
  `Patched_rows_match_node_but_the_temp_binding` in `ExplainerCommandTests`.
- *Page paths (PORT-067 decision 1, UPSTREAM-027, [archify#2289](https://github.com/tt-a1i/archify/issues/2289)):* the relative paths in a page (`baseDir`, the dependencies' `path`) use `/`. Upstream
  writes what `path.relative` returns, so its page made on Windows holds `src\router.js`, differs from the same page made elsewhere and
  cannot be patched there. Pinned by the `.fixed` goldens of `pages/code-repo`, `pages/v350-chart-data-trimmed`,
  `patch/json-shared-source-id` and `patch/md-code-retained`, which `Fixed_goldens_differ_only_by_the_decided_fixes` compares with Node's.
- *Branch lane label of a draft without a locale (Decision 2, follows the default locale):* the workflow shorthand writes
  `分支 N` on a `zh` page and `Branch N` otherwise, in both since v3.3.5 (archify#1082). A draft with no `@meta locale` is
  `zh-CN` upstream and `en` in the port, so its label is `Branch N`. Pinned by `Branch_lane_label_is_the_stated_deviation`
  and the `.fixed` golden of `shorthand/workflow-branch-default`.
- *Prepared bundle in process:* `readPreparedBundle`'s `prepared-mismatch` reasons (`draft-path-mismatch`,
  `draft-or-bundle-digest-mismatch`, `quality-profile-mismatch`, `writing-mode-mismatch`, `normalized-document-mismatch`) need a
  bundle that does not belong to the draft. Upstream reaches them through a hand-made `ARCHIFY_EXPLAINER_PREPARED`; the CLI
  reads no environment variable and passes the bundle in memory, so the same reasons are reached only through
  `ExplainerPipeline.ReadPrepared`, pinned by the `prepare/read-*` rows (`read-other-path`, `read-other-draft`,
  `read-bytes-tampered`, `read-quality`, `read-writing-mode`, `read-document`). The file-read `prepared-invalid` reasons
  (missing file, invalid JSON) cannot occur from the CLI; the 64 MiB limit is still checked.
- *Native children in process:* `prepareExplainerDiagrams` and `checkExplainerHtml` render and check each child in process,
  with no 120 s or 60 s timeout. The prepare receipt's `file` for a child (`%TEMP%\archify-explainer-diagram-<8 hex>\diagram.html`)
  is named but never written; the goldens tokenise it as `<TMP>` (the checker's child `file` is `<explainer:ID>` in both). A failing
  explainer check in `deliver` or `validate` names the output or an unwritten temporary page where upstream names its staged
  candidate (unreachable from a valid draft).
- *Frozen-file identity:* `readContained` and `readSpec` compare the size and the last-write time before and after a read,
  where Node also compares `dev` and `ino`. A same-size, same-time swap during a read is not caught, so `asset-changed` and
  `diagram-source-changed` are race-only. Reparse points: symbolic links and junctions are refused below the root, other
  reparse points are read as files, as libuv does (`Reparse_points_below_the_root_are_refused`,
  `Only_symbolic_links_and_junctions_are_links`). Input-path identity follows links and is case-insensitive on Windows for
  existing paths.
- *Front matter on `render` (stated):* `render explainer` on a draft whose chart front matter is not valid YAML prints the
  `PeleException` message on stderr and exits 1. Upstream has no diagnostic boundary on that path and Node prints a raw
  stack (exit 1, empty stdout). Pinned by `ExplainerCommandTests.Render_front_matter_error_is_the_stated_deviation`. The other
  commands report it as upstream does.
- *Browser gate compared by verdict (Decision 4):* the explainer gate is compared with upstream's receipts by verdicts, group
  statuses and diagnostic codes only, not by measured values. Pinned by `ExplainerBrowserTests.Verdicts_match_node`.
- *Viewer frame in the explainer browser gate (`viewer-target`, platform difference, not an upstream defect):* the port's browser
  is the Playwright headless shell (Chromium 1243), which keeps the sandboxed srcdoc diagram Viewer in process
  (`Page.getFrameTree` lists it as a child frame, `Target.getTargets` lists only the page). Upstream's target-only lookup
  (browser-check.mjs:129-133) would not find it there, so every page whose steps link a diagram would fail
  `explainer/browser-diagram-focus` at every viewport and `finalize explainer --browser-check` would fail its browser gate. On
  upstream's default desktop Chrome (`--headless=new`) the Viewer is a target and both agree. The port finds the Viewer among the
  page's frames. The oracle runs upstream on the headless shell, so the capture writes `verdictsFixed` (Node's verdict without the
  diagram-focus codes); pinned by the `verdictsFixed` known-deviation rows and
  `ExplainerBrowserTests.Fixed_verdicts_differ_only_by_the_viewer_target`. No upstream issue.
- *Playwright instead of raw CDP:* each reset opens a fresh browser context (empty storage; upstream clears `localStorage` on
  the first page only, and the reader stores only on a user action), a page with JavaScript disabled is a context with
  `JavaScriptEnabled = false`, console errors of the srcdoc Viewer are not collected (upstream's page session does not see
  them when the Viewer is out of process, which is the case on desktop Chrome; on the headless shell, where the Viewer is in
  process, upstream would record them), the Viewer has no target id, and `PressAsync(" ")` is Playwright's `Space`.
- *Writing rule `ſ`:* `/iu` folds U+017F to `s` in V8 but .NET's `IgnoreCase` does not. It affects the English phrase rules only.
  Pinned by the `writing/rule-fold-long-s` known-deviation row and `Writing_rules_do_not_fold_long_s`. No upstream issue.
- *Image header with high-bit bytes (PORT-013 P5):* `imageMime` (sources.mjs:102-109) reads the header with `toString('ascii')`,
  which clears the high bit, so Node accepts a corrupted header whose `IHDR`, `GIF8xa`, `RIFF` or `WEBP` bytes carry it (`[0xC9,0x48]`
  reads as `"IH"`). The port reads Latin-1 and refuses it with `explainer/asset-format`, as it refuses any non-image. Pinned by the
  `prepare/src-image-high-bit-header` known-deviation row and `Image_header_with_high_bit_bytes_is_refused`. Contrived; no
  upstream issue.

### Fixed upstream defects

- *A patch receipt names the temporary draft (UPSTREAM-016, the receipt half of
  [archify#1085](https://github.com/tt-a1i/archify/issues/1085)):* `commandPatch` writes the patched draft to an owned temp
  directory and delivers it from there. Since v3.3.5 the page no longer embeds that path (`portableBundle` drops
  `inputPath`), as the port never did; the receipt and provenance `input` still name the temporary draft upstream, where the
  port names the original draft (`sourcePath`). Pinned by the `explainer/patch-json` and `explainer/patch-human`
  known-deviation rows (`Patched_rows_match_node_but_the_temp_binding`), `Patched_page_does_not_embed_the_temp_draft`,
  `Patching_twice_gives_identical_pages` and `Patched_page_passes_check_and_patches_again`.

### Known leftovers (PORT-013)

Card PORT-013 (CARD-2523) collected the parked contrived-input cases of Tasks 2 to 8 and the test and tooling minors of
PORT-009. It closed the minors; the contrived cases below stay parked on PORT-016 (CARD-3414):

- Integer-like keys in a Markdown draft (`@facts 2=x 1=y`, `nodeSources` rows) keep insertion order where V8 lists integer keys
  first; `@diagram ... spec='null'` drops the `spec` key; JSON nested
  deeper than 512 levels reports "not valid JSON"; `Compile` takes cell rows only.
- Writing and validation: the `ſ` fold above; `DiagramTarget` on a native spec whose node or edge list is not an array reads it as
  empty (upstream throws a `TypeError`); a source-map `line` that is not a number; a `WritingEntry` with a JSON-`null`
  `panelId`; non-ASCII URL hosts follow `IdnMapping` (five hosts WHATWG accepts are refused).
- Sources and preparation: the file-id race and reparse-point cases; `resolveExplainerSources` on a document without `sources`;
  the chart-data catch also maps a malformed `data` object to "not UTF-8 text" in Node only; `AssertDependencies` and `Unpack`
  decode base64 strictly where Node skips invalid characters; a non-object `meta` in a native spec; `ErrorCode` maps four fs
  errors; `RethrowNative`'s `checks` branch is unreached; AppExecLink reparse points are not refused; `diagram-svg` is
  unreachable; `portableBundle` uses Windows path semantics only; a child whose `html` is not a string; non-number `metric`
  values, a document without `meta`, non-array `lanes` or `lines`; integer-like source or diagram ids.
- Patch and check: `Same` treats undefined and JSON `null` as one; in `patch`, non-object payload shapes read as empty where JS
  throws or iterates (the checker reports them as upstream does since v3.3.5); `Unpack` on a non-object `preparedDiagrams`; `computeExplainerRevision` with a non-string `sourceText`; integer-like
  or `__proto__` attribute names in `scanHtml`; a null `baseDir` with a relative path; a dependency `kind` or `id` that is JSON
  `null`; a truncated gzip child.
- CLI: a failing explainer check's `subject.input` in deliver and validate; `delivery/artifact-family-mismatch` with a `null`
  family; a patch whose in-process deliver returns non-object JSON; a `mkdir` failure on `render explainer` is a message here and
  a raw stack there; the temporary directory of a patch that cannot be removed stays silently.
- Browser gate: `finalize explainer` on an unreadable draft gives .NET's file error text; console errors of the srcdoc Viewer
  during upstream's short `inspectNativeViewer` window are not recorded; a radio control without a `name` in keyboard traversal;
  `Located` on a diagnostic whose `subject` is not an object; non-object entries in a browser receipt.
- Documentation spelling: upstream's `explainer-authoring.md` writes `node archify/bin/archify.mjs` where the other references
  write `node bin/archify.mjs`; the port substitutes both with `archify`.

## Re-pin to v3.3.5 (PORT-014)

The chain C1 to C15 (PORT-014, PORT-020 to PORT-034). Rows of the sections above that upstream fixed at v3.3.5 were removed
or cut to their remaining half; their tests compare with Node again.

### Not ported

Out of scope, each on its own card: of Code Analysis the subcommands other than `check`, `prepare`, `serve`, `task` and `verify-change` (PORT-047 `task --base-root`; PORT-039 `drift` and `verify-drift`; PORT-019 `import-review`), duplicate code (PORT-045) and upstream's language extractors, see
[Code Analysis](#code-analysis-port-040); stories, the stage player and video (`story`, PORT-018); PR review packs (`pr`, PORT-019);
`export-svg` (PORT-036). The update notice is never polled (below). Left out on rare or hostile input only, one line each:

- Artifact checker: pages with `<select>` + `<selectedcontent>` (`walkHtmlTags` / `scanDomDiagramMarkup`); the port keeps
  its root-`<svg>` scan, so `artifact/dom-budget`, `artifact/svg-serialization-budget` and the "root `<svg>` is not closed"
  text are never emitted.
- Reader-contract `<meta>` tags are read without head/body precedence (names and contents decoded as upstream).
- The crossing budgets are constants (50,000 / 3,000,000), not the `ARCHIFY_CHECK_MAX_CROSSING_*` environment variables
  (the fix text still names them).
- `finalize`'s `ReplaceCandidate` capture, hard-link and mode checks, so its `publicationWarning` branch never fires; and
  `persistBrowserEvidenceFailure`'s indeterminate-namespace branch.
- Explainer checker: see "Explainer checker on AngleSharp" below.
- Charts: `pieLegend`'s Map merge of two colliding legend labels; a non-string `unit` / `y` in `chartFromData`.
- Explainer: shorthand `relative` rows (unreachable, port rows carry a line); pinned-source read reuse (`readPinnedBytes`,
  performance only); upstream's bounded-2 job pool runs sequentially; `deliver`'s 16 MiB source budget in the
  declared-input step and its re-checks before lock and commit (`delivery-command.mjs:399`, `:827`); an explicit JSON `null`
  `feedback_links` reads as absent; a dangling `contentRef` drops the key.


### Stated deviations

- *One v3.3.5 seed row on host text data (Martin, 2026-12-17):* `v335-han-note.sequence` (the word-break deviation at the
  top of this file) is left out of `V335_svg_is_byte_identical_to_upstream` off Windows only (`ParityTests.HostDeviationSvgs`);
  on Windows it is byte-identical since WB-001 (CARD-3587, built with PORT-051).

- *Feedback footer off by default (Martin, 2026-12-14, decision 8):* upstream keeps the page footer with its feedback
  menu (an issue link and the maintainer's e-mail address; since v3.5.0 also a link to `archify.si`) unless the input says `meta.feedback_links: false`
  (`renderers/shared/cli.mjs:246`). The port reads an absent `meta.feedback_links` as `false`, so a page carries the footer
  only when its input sets `true`; with `true` the block equals upstream's byte for byte. The default is one field,
  `TemplateWriter.FeedbackLinksWhenAbsent`; the test assemblies switch it on (`UpstreamDefaults`) so that every golden stays
  Node's unmodified output. Pinned by `FeedbackLinksDefaultTests`. The explainer's `@meta feedback_links` reads the same
  field for its colophon (star pill, feedback menu, e-mail address; `render.mjs:140`), while the reserved id
  `colophon-star-tip` follows upstream's raw rule (`validate.mjs:81`) and the reader words keep their `feedback` entries.
  The published `showcase/explainer` pages are rendered at the public default
  (`Showcase_pages_are_the_ports_render_of_their_drafts`); their Node parity is pinned with upstream's default by the
  `showcase` group of `ExplainerParityTests.Matches_node`. No upstream issue.
- *Explainer checker on AngleSharp (PORT-030, D4 (a)):* `checkExplainerHtml` reads the page through AngleSharp 1.11.1 where
  upstream uses parse5 7.3.0, with offsets from AngleSharp's token stream; `scanHtml` is built on that DOM view, not on
  `svg-tags.mjs`'s tag walk; URLs resolve through `System.Uri`, not WHATWG `URL`, and `data:text/css` charsets through .NET
  encoding names. Not ported, hostile pages only: Chrome's customizable-`<select>` cloning with `explainer/dom-budget`, the
  `<meta>` CSP `base-uri` veto of `<base href>`, `@supports` preludes (scanned as ordinary CSS), the interpolating-reader
  dictionary comparison. Same reports on every rendered page and on the `check` seeds. No upstream issue.
- *The notices block carries the port's own four files (Martin, 2026-12-15, decision 3; PORT-034):* upstream's pages carry
  Archify's `NOTICE`, `LICENSE`, `LICENSE-MIT` and `THIRD_PARTY_NOTICES.md` in `<script id="archify-software-notices">`
  (`renderers/shared/software-notices.mjs`); the port's diagram pages, explainer pages (and the diagram pages embedded in
  them, so their `data-revision` and payload too) and contact sheets carry the repo-root files, whose `NOTICE` and
  `THIRD_PARTY_NOTICES.md` include Archify's. Same order, same encoding. The test assemblies switch the block to upstream's
  files (`SoftwareNotices.Override`, set in `UpstreamDefaults`) so that every golden, receipt byte count and hash stays Node's
  output; `Notices_block_carries_the_ports_four_files`, `Diagram_page_carries_the_ports_block`,
  `Explainer_page_carries_the_ports_block` and `Contact_sheet_carries_the_ports_block` pin the port's block, each page equal
  to the upstream-block page with that one block swapped. No upstream issue.
- *`--no-update-notice` has no effect:* `deliver` and `finalize` accept the option; the port never polls `archify.si`
  (decision 4), so there is no notice to leave out.
- *`codeAnalysisOffer` after an architecture finalize (PORT-037):* only for a repository with a `.cs` file outside `bin` and
  `obj`; upstream looks for its own eight languages, which the port cannot read without a facts file. `start.argv` begins with
  `archify` instead of node and the script's path, and `dependencies` is always `installed`. No upstream issue.

### Fixed upstream defects

- *Class hierarchy bus with a change mark (PORT-026):* `renderMarkerDefs` (render-class.mjs:355-357) loops over the
  `busPaths` Map itself, so it reads `[relationship, points]` pairs and the change suffix is always empty. A change-marked
  inheritance or realization drawn as a hierarchy bus then references `cl-triangle-start-<change>` (:1719), which is never
  defined, and its supertype triangle is not drawn. The port reads each bus relationship and defines the suffixed marker; the
  SVG otherwise equals Node's. Pinned by `ClassMarkerDefinitionTests` against Node's
  `tests/fixtures/diagrams/class-bus-change-marker.class.svg` and the `v335-c8-members.class` seed row (its known-deviation
  set, `KnownDeviationSvgs`). Upstream issue to follow.

- *Class legend swatch without its marker (PORT-026):* a legend swatch draws its kind's plain marker (`cl-open`,
  `cl-diamond-filled`, ...), but `renderMarkerDefs` defines a marker only for the relationships it draws. When every
  relationship of a kind is change-marked (only `cl-open-added` and the like are defined), or `legend.mode: all` lists a kind
  the model does not use, the swatch's marker is undefined and the legend shows a bare line. The second case predates v3.3.5's
  change marks. The port also defines each legend entry's plain marker; the SVG otherwise equals Node's. Pinned by
  `ClassMarkerDefinitionTests` against Node's `tests/fixtures/diagrams/class-legend-all-markers.class.svg` and the
  `v335-c8-labels.class` seed row. Upstream issue to follow.

## Re-pin to v3.5.0 (PORT-049)

The chain C1 to C21 (PORT-050 to PORT-070). One more fixed defect, UPSTREAM-027, is under [Explainer](#explainer-port-009).

### Not ported in v3.5.0

- *New commands (PORT-071):* `draft`, `build`, `changes`, `export-excalidraw` and `mcp` answer `Unknown command` with exit 2; `inspect` knows
  only `architecture`, not `--question` or `--session`. `archify guide --draft` prints upstream's text, which mentions `build`. The Viewer's own
  Excalidraw export works. The port's MCP server is [its own](#mcp-server-mcp-002).
- *`ARCHIFY_AUTOMATIC_REFLOW`, `ARCHIFY_CLASS_REPLAY` and `ARCHIFY_LAYOUT_FORMAT`:* the port reads no `ARCHIFY_*` variable. Layouts that exist only
  behind the first one are left out (sequence `reflow`, lifecycle `serpentine` and leader captions, the tree outline comparison, the transposed
  ERD grid). Use `--layout-format v2` for the last one.
- *Chrome inside a render:* see "Tree, no Chrome inside a render" above.
- *The Kotlin extractor:* Kotlin comes from a facts file, like upstream's other languages.

### Fixed upstream defects in v3.5.0

- *A verified repair for a composition error is missing from the JSON receipt (UPSTREAM-022, found in PORT-060 on v3.5.0):* a
  showcase ERD on a hand-placed grid with a crossing is compiled again without its cells, and when that drawing fits, the
  error gets the repair "use automatic placement for all entities". The composition check has recorded the error by then, and
  `recordDiagnostic` keeps the first copy with the same code, message and subject, so the JSON receipt and the text output
  of `validate` print the error without the repair. The port puts the repaired copy in the recorded one's place. Checked against a scratch
  copy of upstream with the same change: 6,500 random ERDs give equal receipts. Pinned by
  `ErdTests.Verified_grid_repair_reaches_the_receipt`. Filed as [archify#2284](https://github.com/tt-a1i/archify/issues/2284).
- *A dataflow with a fan of four or more incoming flows can end in a TypeError (UPSTREAM-023, found in PORT-062 on v3.5.0):* a
  showcase dataflow without authored rows is compiled without its route metrics when no other row order is left to try (a stage
  that already fills all five rows, for example). `chooseFanLayout` then compares its candidates with that drawing and reads
  `before.budget.maxBends` of undefined; the render ends with `internal/unclassified`. The port measures the finished drawing
  first. Checked against a scratch copy of upstream with the same change. Pinned by
  `DataflowHelperTests.Four_sources_into_one_target_draw_when_no_row_order_is_left_to_try`. Filed as [archify#2285](https://github.com/tt-a1i/archify/issues/2285).
- *A suggested row offset is sized for captions the drawing does not use (UPSTREAM-024, found in PORT-063 on v3.5.0):* when two
  workflow cards overlap, the receipt can suggest moving a path and its outcomes apart. `proposeHorizontalPlacement`
  (workflow-placement-repair.mjs:63) passes `automaticStackGap` straight to `map`, so the array index lands in its `craft`
  parameter and every connection but the first is measured with the larger craft caption, which a document with `yOffset` never
  gets. The offset comes out a few pixels too large (64 instead of 60). The port measures the caption that is drawn. Pinned by
  `WorkflowModelTests.Stacked_outcomes_get_the_gap_of_the_style_they_are_drawn_in`. Filed as [archify#2286](https://github.com/tt-a1i/archify/issues/2286).
- *An automatic workflow with a card in an undeclared lane ends in a TypeError (UPSTREAM-025, found in PORT-064 on v3.5.0):* with
  `layout.mode: auto` the cards are placed before the lane ids are checked, so a mistyped `lane` ends the render with
  `internal/unclassified` ("Cannot read properties of undefined"). Without `auto` the same mistake gives `workflow/unknown-node-lane`. The
  port gives that error, before the placement; in a document with more mistakes it comes first. Pinned by
  `WorkflowModelTests.Automatic_layout_names_the_card_with_an_unknown_lane`. Filed as [archify#2287](https://github.com/tt-a1i/archify/issues/2287). An automatic workflow that repeats a
  node id and also names an unknown one gives the same `workflow/input-contract` code, with another text in `evidence.reason`.
- *A category name that is written again shows entities as typed (UPSTREAM-026, found in PORT-066 on v3.5.0):* when the names under a
  vertical xychart do not fit, `fitXychartCategoryLabels` (charts.mjs) writes them again with its own copy of the entity decoder, which
  does not read a name with a digit (`&sup2;`, `&frac12;`) or a break in capitals (`<BR>`). Two categories `Area m&sup2;` read "Area m²";
  eight of them read "Area m&sup2;". A horizontal chart with such a name does not get the height its names need. The port decodes them as Pele does. Pinned by
  `ChartParityTests.Rebuilt_category_names_decode_what_pele_decodes`. Filed as [archify#2288](https://github.com/tt-a1i/archify/issues/2288).

## Code Analysis (PORT-040)

`archify code-analysis check` and the engine behind it (`src/Archify.Net.CodeAnalysis`), chain card C1 of PORT-017. The
plan with every decision is `docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md`; reviews in
`docs/reviews/2026-12-17-PORT-040/`. Card C2 (PORT-041) added the import of external diagnostics; its plan is
`docs/superpowers/plans/2026-12-19-port041-code-analysis-c2.md`, its reviews are in `docs/reviews/2026-12-19-PORT-041/`.
Card C3 (PORT-042) added `prepare` and the analysis page: `docs/superpowers/plans/2026-12-19-port042-prepare-page.md` and
`docs/reviews/2026-12-19-PORT-042/`. PORT-038 added `task` and `verify-change`:
`docs/superpowers/plans/2026-12-19-port038-task-question.md` and `docs/reviews/2026-12-19-PORT-038/`.
Byte identity holds on the 149 replayed cases (`CodeAnalysisReplayTests`).

### Stated deviations

- *Facts input:* none of upstream's eight extractors is ported. `--facts <raw-facts.json>` gives the facts upstream would
  extract from the tree. Without it the port reads C# (below); a tree without `.cs` files, or another `--language`, fails with
  `extract/adapter-unavailable`. The root checks still run where upstream extracts.
  `repository.snapshotId` is recomputed from the file, so a facts file from upstream's `--out` gives upstream's ids.
  `--language`, if given, must match the facts' language (`cli/usage`). A JSON parse failure of the facts file reports
  `cli/input-not-json`, and a schema failure reports `input/facts-invalid`.
- *More languages (PORT-048):* upstream accepts eight language ids. The port adds `csharp`, its own extractor's, and takes any other id as
  a *declared language*: one that only the facts file knows (`tools/code-analysis-schema-patch.json`).
  - The id is also the name in the messages and on the page: `"language": "COBOL"` gives "COBOL files form a structural dependency cycle".
    It is a letter, then letters, digits and `+ # . _ -`, at most 40 characters. The nine known ids are written as listed: `Java` or
    `python` is a declared language, not `java` or `py`. Kotlin became a known one in v3.5.0 (`kotlin`, PORT-068): its facts follow upstream's
    call model. A producer with its own call data, or one that wants `task --question`, writes `Kotlin`.
  - C# and declared languages take Java's branches in the module graph and in the import-cycle and cycle rules. `internal-leak` is off for
    them, as upstream has it for Java, Kotlin, C and C++: they have no entry-file convention (for C# it was on until PORT-043).
  - Calls of a declared language: `callModel: declared-calls-v1`; with a target `declared-target`, or `declared-background-target` when the
    caller does not wait; without one `unresolved` with the reason `declared-dynamic-target`, `declared-target-not-captured` or one of
    upstream's general reasons. Every function then needs its exact `sourceRange` with digest, and each target is the start of a captured
    function. A producer without call data writes `"calls": []`.
  - `languageScope` and `methodDeclarations` belong to the known languages: `check` and `prepare` refuse the facts of a declared
    language that have them. `task` validates no facts; it reads the directory one of those two wrote.
- *C# extractor (PORT-043, port only):* plan `docs/superpowers/plans/2026-12-19-port043-csharp-adapter.md`, after upstream's
  Java adapter. `--language` in the usage texts also lists `csharp`.
  - One Roslyn compilation over all `.cs` files and the framework assemblies. Nothing is restored, built or generated; project
    files are not read. NuGet types stay unresolved, and an extension method called on one may stay unseen. A full type name
    declared in two projects is counted as `unknown`, not guessed.
  - Razor, XAML, source generators, `new()` and types reached only through `var` give no dependency. A partial type is
    represented by one file.
  - A primary constructor is no function record: it has no body. Parameter modifiers (`ref`, `out`) are not part of a function's name.
  - A file that cannot be read stops the run (`extract/source-changed`); one that changes while it is read is not noticed.
  - `calls` (PORT-038, call model `csharp-source-v1`) has one record per method invocation, bound statically. Constructors, operators,
    accessors and method groups are no records, as in upstream's Java model. A call through an interface or an abstract method ends at that
    declaration (`methodDeclarations`). Without a target the reason is `csharp-not-in-source`, `csharp-delegate`, `csharp-unbound` or
    `csharp-ambiguous` (several declarations fit, also when two projects declare the same type). `directCaller` is left out for a call in
    a plain field initializer.
  - `bin` and `obj` are always skipped; upstream's default `exclude` also skips `build`, `dist` and `vendor`. `*.Tests/`, `Tests/`,
    `*Tests.cs`, `*.Designer.cs`, `*.g.cs`, EF model snapshots and files with an `<auto-generated>` header get their role
    unless `roles` is configured.
  - Modules group by directory, not by `.csproj`. Files that refer to each other are a "structural dependency
    cycle" warning and directories that do so an error, as for Java, so a first run usually fails the gate: record a baseline.
- *Refused, not ported:*
  - `duplicates.enabled: true` → `duplicates/not-ported` (PORT-045).
- *`task` and `verify-change` (PORT-038):*
  - `--question` reads the facts of C# and of declared languages; upstream's languages are refused with `task/entry-invalid`. `--finding`, `--verify` and
    `verify-change` work for every language. The oracle for questions is upstream's own code with the edits of `QUESTION_EDITS`
    (`tools/code-analysis-question-seeds.mjs`), which admit them and carry their limitation texts.
  - A C# question lists each imported type once, at its first line; the facts have a record per line.
  - `workflow` names the skill's `references/function-analysis.md`, shorter than upstream's document.
  - `--base-root` and `--config` are refused with `cli/not-ported` (PORT-047); `--context` (C/C++) is an invalid option.
  - `--entry` may use backslashes and a leading `./` in question mode; upstream finds no captured facts for such a path.
  - The git queries behind `scope.git` have no time limit; upstream gives each two seconds.
  - `task/input-invalid` carries .NET's parser text for a file that is not JSON.
- *Subcommands:* `drift`, `verify-drift` and `import-review` print
  "archify code-analysis <name> is not available in Archify.Net (<card>)." and exit 1. The usage texts of
  `check` and `prepare` carry `[--facts raw-facts.json]`. The top-level usage keeps the lines of the four ported subcommands,
  six of upstream's ten `code-analysis` lines, without `--base-root` and `--config` on the question line.
- *The live page (`start`, `code-analysis serve`, PORT-037):*
  - An analysis runs on a thread of the server; upstream starts a process for each. One that runs out of memory ends the server.
    The saved files stay.
  - `--facts` names a facts file, which is read again for each analysis. Without it a C# repository is read.
  - The server is .NET's `HttpListener`. The port is chosen before it is bound; if another program takes it in between, the next of
    five tries gets another.
  - A run that fails for another reason than a diagnostic names its stage (`evidence.stage`), as upstream; the codes for a stopped worker process
    and for JavaScript's string limit do not exist here. A request whose URL cannot be parsed gets 404, upstream's server answers 400.
  - The oracle is upstream's own server: the group `serve` holds its answers to a list of requests.
- *The analysis page (`prepare`, PORT-042):*
  - `--pr` and `--base`/`--head` pass upstream's argument checks and are then refused with `cli/not-ported` (PORT-019, PORT-039).
  - Everything runs in one process: no worker and no second `archify` process for the diagram.
  - `resume.command` (receipt, page, `view-context.json`) is `archify start …` with upstream's options, and `--facts` when the
    run had it.
  - The owner identity in `verification-owner.json` hashes the real path and the creation time; upstream adds device and inode,
    which .NET does not expose. An `--out` directory written by one program and reused by the other loses the earlier
    captures offered under "Verify a previous task", nothing else.
  - C# and declared languages read like Java in the AI tasks, the diagram's cycle indicator and the page texts, under their own name.
  - Upstream's page calls the dependencies on every structural cycle "Java source dependency", also in a Rust or C++ repository. The port
    names the repository's language (UPSTREAM-020). In v3.5.0 the same goes for Kotlin, on the page and in the cycle indicator of the diagram;
    and the AI task for a Kotlin file cycle speaks of load order at import time, where the port has the structural text it has for Java.
  - Atlas marks an anonymous TypeScript function expression as unnamed. Upstream parses the file again to find the variable
    it is assigned to.
  - `--ir` that is JSON but not an object is refused by `deliver`, not by a JavaScript type error.
  - The message for a failed `git rev-parse` (a pinned diagram outside a git repository) is .NET's or git's, not Node's.
- *Suggested commands:* the adopt and task commands in receipts start with `archify` (not `node …/bin/archify.mjs`), and
  the adopt command carries `--facts <path>` after the root, as given.
- *External diagnostics (`config.external`, PORT-041):*
  - A report or manifest that cannot be read: a missing file gives Node's `ENOENT: …` text; any other I/O error gives the .NET
    message. `external/input-not-json` carries the .NET parser's text.
  - `new URL` is a resolver of its own (`External/FileUrl.cs`): `file:`, `http(s):` and drive-letter schemes as Node; a
    non-ASCII or percent-encoded host stays as written.
  - A Python file with a coding cookie other than UTF-8, Latin-1 or cp1252 is decoded by .NET's code-page provider, not by
    `TextDecoder`'s label table.
  - A path that gets a control character from `pathBase` or `pathMappings` is refused, like one that has it in the report. Upstream checks
    the report's path only.
  - `SchemaValidator` knows the formats `uri`, `uri-reference` and `date-time` only. A schema with another one is refused when
    it is registered.
- *Unclassified errors:* `internal/unclassified` carries the .NET exception message.
- *Rare input, one line each (umbrella PORT-046):*
  - Integer-like object keys keep document order where V8 puts them first.
  - .NET `Math.Log2` in the hotspot reading weight is 1 ulp off V8 from a fan-in of 1375.
  - Module slugs lower-case Σ to σ where JS gives final ς.
  - `localeCompare` uses root collation where upstream uses the process locale (C/C++ cycle order).
  - Non-array or non-object config values where upstream would spread a string read as empty.
  - `modules.depth` given as an array becomes NaN.
  - A baseline save resolves a symlink only at the last path component.
- *Tested on Windows only:* the Linux branch of the `--out` lock (process identity from `/proc`). It is ported, but no test
  runs it.

## MCP server (MCP-002)

The server was written before upstream had one (v3.5.0) and keeps its own tool and parameter names. Two parts differ from upstream's server:

- *`archify_get_template`* answers from the port of `guide --draft`, as upstream does. Its `nextStep` names the tools and parameters of this
  server (`output` where upstream has `outputPath`) and adds `archify_finalize`.
- *Inline documents* (`diagram`, `markdown`) are written to a temporary folder for the run, as upstream does. The port also replaces that
  path by `(inline)` in the reply. The receipts beside the page, and an explainer page, keep the temporary path. Inline Markdown
  cannot embed local files, and neither can a later `archify_patch` of its page.
