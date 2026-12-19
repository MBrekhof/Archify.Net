# PORT-041 (C2): external diagnostics in Code Analysis (SARIF, ESLint, Ruff, GitHub review)

Card PORT-041 (CARD-3606), chain card C2 of PORT-017. Chain plan:
`docs/superpowers/plans/2026-12-17-port017-code-analysis.md`; C1 plan:
`docs/superpowers/plans/2026-12-17-port040-code-analysis-c1.md`. Their decisions and cross-cutting rules hold here and are
not repeated. Branch `code-analysis`. Upstream: archify `v3.3.5`, module root
`C:\projects\archify\archify\modules\code-analysis` (cited as `CA/`).

**Goal:** a config with `external` sources gives the same `archify code-analysis check` exit code, stdout, stderr and
`--out` files as upstream on the same tree, reports and facts. The refusal `external/not-ported` goes away.

## Scope

| Upstream | Lines | Port (`src/Archify.Net.CodeAnalysis/`) |
|---|---|---|
| `CA/lib/external.mjs` `importExternal` and its helpers | 355 | `External/ExternalImport.cs`, `External/RepoPath.cs` |
| `CA/import/common.mjs`, `eslint.mjs`, `ruff.mjs`, `github-review.mjs` | 109 | `External/LintReports.cs` |
| `CA/import/sarif.mjs` | 180 | `External/Sarif.cs` |
| `CA/import/fingerprints.mjs` | 38 | `External/LineFingerprints.cs` |
| `CA/lib/evidence.mjs` `readInside`, `decodeSource`; `CA/core/source-decoding.mjs`, `core/typescript-text.mjs` | ~75 | `External/SourceText.cs` |
| `CA/lib/analysis.mjs:109-126` (the `external` block of `evaluateGraph`) | 18 | `Evaluate.EvaluateGraph` gains `root` |
| `CA/import/vendor/sarif-schema-2.1.0.json` under AjvDraft04 `{ allErrors, strict: false }` + ajv-formats | — | Core's `SchemaValidator`: `id` besides `$id`, and `format` |
| `new URL(value, base)`, `new URL(file)` (`sarif.mjs:49,54`, `external.mjs:278`) | — | `External/FileUrl.cs` |

Already ported in C1 and only exercised from here on: the external branches of `Review.cs`, `Check.cs` (receipt, text,
`baseline/reason-required`, `external/comparison-unverified`), `Overview.cs`, `Alignment.cs`.

Out: `import-review` (GitHub network collector; refused with PORT-019, as today), `task`/`evidence.mjs` verification
(PORT-038), the page (PORT-042).

## Decided without asking (Claude, open to veto)

1. **No `declared-*` call resolutions in this card.** The C1 plan put them here. Nothing in `check` reads `calls`; their
   first reader is Atlas (PORT-042). This overrides C1's placement. Until PORT-042 a writer of a declared language emits `"calls": []`
   (the schema requires the key) and puts its dependencies in `imports`; a `declared-*` resolution is refused by the
   schema until then. ARCH-001 is not blocked by this.
2. **`format` in `SchemaValidator`** only knows the three formats of the SARIF schema (`uri`, `uri-reference`,
   `date-time`); any other name throws at `Register`, so a schema that needs one cannot pass unnoticed. No schema registered
   today uses `format` (a test asserts it), so no existing validation changes. `addFormats(ajv)` installs the **full**
   formats: the two URI patterns are copied by script from `fullFormats` in upstream's `vendor/deps.cjs`, not retyped, and
   `date-time` is ported as the functions it is (`getDateTime(true)`, `date`, `getTime(true)`: days per month, leap years,
   mandatory offset, the 23:59:60 case).
3. **`FileUrl`** implements the WHATWG rules for `file:` URLs (drive letters, backslashes, dot segments, percent-encoding,
   host), for `http:`/`https:` bases (same path rules, lower-cased host, default port dropped) and for single-letter
   schemes (`C:/x`). The href reaches `origin.nativeLocations` as text, and ids through `recordKey`, so `System.Uri` is
   not used. Non-ASCII hosts stay as written.
4. **Realpath of the root and of cited files** is component-wise link resolution in `SourceText.cs` (the JS
   `fs.realpathSync`, which resolves links but not 8.3 names or case). `NativeFs.PortableRealPath` does nearly the same in
   Cli, but reports Node's error codes; this module cannot see Cli and only needs "missing", so it has its own ten lines.
5. **Python source encodings** other than UTF-8, latin-1 and cp1252 go through .NET's code-page provider instead of
   `TextDecoder`'s label table; an unknown name falls back to UTF-8, as upstream.
6. **The `utf8Bytes` column branch** (`external.mjs:317-322`) is not ported: no parser produces that column kind and the
   SARIF schema's `columnKind` enum excludes it.
7. **`reason` of an unreadable file** is Node's text for a missing path (`ENOENT: no such file or directory, stat '…'`);
   other I/O errors carry the .NET message. The `external/input-not-json` reason is the JSON parser's text (V8's masked in
   the replay, like `cli/input-not-json`).
8. **Notices:** the wrapper text of `THIRD_PARTY_NOTICES.md` says Code Analysis components are not included. From here on
   the SARIF schema and the CodeQL line hash are: the wrapper names them and carries the CodeQL MIT text; both licence files
   are copied to `upstream/modules/code-analysis/import/vendor/`. Only the Atlas 3D section stays "not included" (C3).

## Port gotchas the implementation must keep

- **Undefined against null.** Digests hash `JSON.stringify` of objects and arrays that hold `undefined`: an undefined
  object member is dropped, an undefined array element prints `null`. `reviewOrigin` drops members the origin lacks but
  keeps an explicit null (`commit: null` of a GitHub comment). Members are copied by presence (`ContainsKey`).
- `x !== undefined` checks (`suppressedMessages`, `suggestions`, `pathBase`, `tool`, `author`, `pathMappings`, `severity`,
  `manifest`, `command`, `exitCode`, `scope`, `files`) reject an explicit JSON null; `x != null` checks accept it.
- Key order of every emitted object, including the conditional spreads (`external`, `context`, `origin`); `role` precedes
  `noSource` on an offset-only SARIF location (`sarif.mjs:130-137`); `locations` entries append `role` last.
- A SARIF location without a usable file stays in the record as the report's own object, in its own key order, with `role`
  appended (`sarif.mjs:127`). It reaches `origin.nativeLocations`, `recordPosition` (undefined path → `null`, line and
  column → twelve zeros) and, when no location of the record resolves, `recordKey`.
- `analysis.ruleVersions` gets the external codes appended in source order; `rules` is sorted.
- `sourceSeverity`, `lineLocation` throw with pointer `/` (the default), not the record's pointer.
- Records are sorted by `recordPosition` (a JSON text), ordinal and stable, before ids are assigned; `identity:ordinal`
  depends on it.
- `findings.diagnostics` is re-sorted with `localeCompare(…, 'en')` on code, then id (`Js.LocaleCompare`), only when
  `sources` is non-empty; `rules` by default sort. `summary.suppressed` grows by one per ignored code, not per finding.
- `external: null` is absent; `false`, `0` and `""` are `external/config-invalid`.
- `lineFingerprints` is unsigned 64-bit wrap-around arithmetic over UTF-16 units; `toString(16)` without padding.
- Columns of `unicodeCodePoints` reports become UTF-16; a column is checked against the line length plus one.
- A captured file's `byteSha256` exists only when the file on disk still decodes to the captured text.
- `path.resolve`/`path.relative` are Windows-aware (case-insensitive prefix); a `/ci/work` path resolves to the root's
  drive on Windows, exactly as `Path.GetFullPath(path, basePath)`.
- Draft-04: the schema's root key is `id`; `format` closes the string group (after `pattern`); error text
  `must match format "uri"`, params `{ format }`. Only `path` and `message` reach output, for the first 20 errors.

## Tasks

1. **Core:** `SchemaValidator` `id` and `format`. Check: existing suites green, unit table for formats.
2. **Import:** `External/*` as in the scope table. Check: the unit table (below).
3. **Wire-up:** `EvaluateGraph(graph, config, facts, validateFacts, root)`; `external/root-required` when `root` is null;
   the refusal removed. Check: replay of the `external` group.
4. **Goldens** (written before 1–3 are finished; they are the red list): capture tool additions and seeds below; the replay
   theory picks up the group.
5. **Docs:** `docs/deviations.md`, `README.md`, `docs/status.md`, `upstream/UPSTREAM.md`, notices, this plan's Outcome.

## Capture and seeds

Additions to `tools/capture-code-analysis-fixtures.mjs` and the replay: `files` may name paths in sub-directories, also
under `repo/`; a `write` step (`{ file, text }`) replaces a file; a case with `git: true` gets one commit with fixed author,
date and message before its files are written (so `repository.baseRevision` is set and stable) and `<HEAD>` in its files
becomes that commit. The C# side never calls git: the facts carry the revision.

Trees: `ext` (`src/main.ts`, `src/other.ts`, `app/worker.py`, a file name with a space, an emoji line, a cp1252 Python file
with a coding cookie), small enough to read in a diff. The facts are TypeScript, so every cited Python file is captured by
the import itself (`findings.externalEvidence`).

| Case | What it covers |
|---|---|
| `lint-verified` | ESLint and Ruff with manifests, `severity: source`: `--out --json`, text, `--accept` without and with reason, `--update-baseline` without and with reason, baseline run, `--revoke` with the report removed, then a source edit (`changed` binding, `accepted-changed`) |
| `lint-empty` | valid empty reports: verified and complete; without a manifest; with an incomplete scope (the "do not establish a clean scan" line) |
| `lint-policy` | default severity cap, `ignore` of one external code, `exclude` hitting a cited file, a manifest with `exitCode: 2` (`external/tool-failed`), a reported file outside the manifest scope (`external/scope-mismatch`), a line past the end of the file (`external/location-unverifiable`) |
| `compare` | `--new-only` with a fresh report, with a moved and a repeated ESLint warning (`comparisonLineSha256`), with a source removed (`external/comparison-unverified`) |
| `eslint-shapes` | `json-with-metadata`, `fatal`, null rule, suggestions, fix, duplicates, suppressed, stale embedded `source` |
| `ruff-shapes` | null severity, `invalid-syntax`, notebook cell, code-point columns, cp1252 file, producer paths (`C:\…`, `/ci/…`) with and without `pathMappings`, `pathBase` |
| `sarif-rich` | several runs, same-identity runs, `uriBaseId` chains, artifact index, artifact text and hash, `%20`, templates with arguments, rule by index/guid/hierarchy/extension, ambiguous extensions, suppressions, `kind: pass`, partial and full fingerprints, related locations, logical-only location, offset-only region, failed invocation, notifications, omitted results, external property files, and the unresolved variants: bad artifact index, unknown rule GUID, unknown message template, a relative URI with `?` or `#`, an `https:` base |
| `sarif-analyzer` | a small language's own analyzer report: one run, driver with rules, relative URIs, `%SRCROOT%` without a base |
| `github-review` | array and object form, author filter, replies, outdated comment, a comment without a path, and (with `git`) a comment at the current head |
| `errors` | every `external/config-invalid` message, unreadable/not-JSON report and manifest, a directory as report, tool mismatch, zero SARIF runs, each `external/report-invalid` message, a SARIF document with more than 20 schema errors that reach every keyword of the schema (`type`, `enum`, `required`, `additionalProperties`, `minimum`, `maximum`, `minItems`, `uniqueItems`, `pattern`, `format`, `anyOf`, `oneOf`) |

A `units.json` beside the cases, minted by calling upstream's functions and Node: `new URL(a, b).href` for a table of
`file:` and `https:` spellings (`file://localhost/`, `file:///C|/`, `%2f`, backslashes, dot segments), `lineFingerprints` for the reference vectors and longer texts (over 100 characters, CR, CRLF, tabs),
`decodeSource` for byte sequences in base64 (one of them shift_jis), and the SARIF schema's verdict per format string
(calendar-invalid and leap-second date-times included). The C# test compares each.

## Deviations to record

Decisions 2, 3, 5 and 7, as rows under "Code Analysis" in `docs/deviations.md`; the `external/not-ported` row is removed.

## Self-review

- Every `configError`, `invalid` and `fail` call in scope is named by a seed of `errors` or `compare`, except the two limits
  (`MAX_RECORDS`, the 32 MiB report) and "Derived external source ids collide", which get a port-only test or a line on
  PORT-046.
- Every output that can carry external data has a byte comparison: findings, review, overview, receipt, text, baseline.
- The check reads report files, manifests and source files; every source path goes through `repoPath` and `readInside`
  (no absolute path, no `..`, no link that leaves the root).

## Changes after review round 1

All five findings taken (`docs/reviews/2026-12-19-PORT-041/round-1-plan-decisions.md`): decision 1 reworded, `date-time`
as functions, no `System.Uri`, the raw-location gotcha, the missing seeds. Finding 6 (junction parity of `RealPath`) is a
line on PORT-046.

## Outcome (2026-12-19)

Built as planned in `f665b91`. Every `external` replay case passed on its first run; the only unit difference was a relative
URL against a drive-letter base. Review round 2 found one case (an empty SARIF rule id), fixed before the commit.

Different from the plan: `RealPath` is local to `SourceText.cs` (decision 4); the CodeQL notice refers to the MIT text printed
under Pele instead of repeating it; `sarif-rich` cannot be baselined (its evidence is unverifiable on purpose), so `sarif-analyzer`
carries the accept-and-change steps.
