### Findings

#### 1. `GitRunner.Run` can falsely report `ETIMEDOUT` when the timer fires after `git` already exited
- **Severity:** SHOULD-FIX
- **File and line:** [GitRunner.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/GitRunner.cs#L54-L84)
- **Concrete input:** Any `git` call whose runtime lands right at `Timeout` (most likely [Question.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Question.cs#L147)'s 2 s timeout on a slow repository).
- **What goes wrong:** `timer` is still armed until the `using (process)` block exits, after line 84. If `process.WaitForExit()` returns cleanly with exit code 0 and the `Timer` callback fires on a ThreadPool thread before line 84 reads `tripped`, `Stop("ETIMEDOUT")` sets `tripped = "ETIMEDOUT"`, `process.Kill(true)` throws `InvalidOperationException` (swallowed), and `Run` discards the captured stdout and returns `spawnSync git ETIMEDOUT` for a completed command. (`ObjectDisposedException` after `process.Dispose()` inherits from `InvalidOperationException`, so it is caught, but the spurious `ETIMEDOUT` is not prevented.)
- **Fix:** Immediately after `process.WaitForExit()` and before checking `tripped`, disarm `Stop` via `Interlocked.CompareExchange(ref tripped, "", null)` and dispose `timer` with a `ManualResetEvent` (`timer.Dispose(done); done.WaitOne()`), then treat `tripped` as tripped only when `tripped.Length > 0`.
- **VERIFIED**

#### 2. `GitRunner.Run` hangs indefinitely on timeout or `ENOBUFS` if a detached grandchild holds stdout/stderr/stdin open
- **Severity:** SHOULD-FIX
- **File and line:** [GitRunner.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/GitRunner.cs#L55-L83)
- **Concrete input:** A `git` invocation that spawns a detached child inheriting standard handles (for example `git fsmonitor--daemon` when user `~/.gitconfig` sets `core.fsmonitor=true`, or a shell alias/filter whose intermediate shell exits before the timeout, reparenting the grandchild to PID 1 on Unix or breaking the parent-PID chain on Windows).
- **What goes wrong:** `process.Kill(entireProcessTree: true)` walks live parent-PID links and misses orphaned grandchildren. Because the surviving process keeps the write end of stdout/stderr (or read end of stdin) open, `Drain` blocks forever in `from.Read(buffer)` and `Task.WaitAll(stdin, stderr)` never returns, whereas upstream Node `spawnSync` closes its pipes on timeout and returns `ETIMEDOUT` immediately.
- **Fix:** On Windows, assign the child to a Job Object with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` (or close/abort the pipe reads and wait only a bounded grace period on `process.WaitForExit(ms)` once `tripped` is set so `Run` always returns `spawnSync git {tripped}`).
- **VERIFIED**

#### 3. `GitRunner.OnPath` checks any Unix execute bit (not current-user executability) and mishandles quotes across platforms
- **Severity:** SHOULD-FIX
- **File and line:** [GitRunner.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/GitRunner.cs#L92-L99)
- **Concrete input:**
  1. Linux/macOS with `PATH=/opt/admin:/usr/bin` where `/opt/admin/git` is `0700` owned by `root` (or `0750` in another group) and `/usr/bin/git` is `0755`; or a `git` executable only via POSIX ACL on mode `0644`.
  2. Windows with an embedded-quote `PATH` entry such as `C:\"Program Files"\Git\cmd` (valid in Windows `SearchPath`/`CreateProcess`), or Linux/macOS with a directory name legitimately starting/ending in `"`.
- **What goes wrong:** On Unix, `(File.GetUnixFileMode(full) & (UserExecute | GroupExecute | OtherExecute)) != 0` returns `true` for a `root`-owned `0700` file, so `OnPath` stops there and `Process.Start` fails with `spawnSync git EACCES` instead of continuing to `/usr/bin/git`. On Windows, `entry.Trim('"')` leaves inner quotes intact so `File.Exists` returns `false`; on POSIX, `Trim('"')` strips literal filename quotes.
- **Fix:** Strip quotes only on Windows (`OperatingSystem.IsWindows() ? entry.Replace("\"", "") : entry`), and on Unix check executability with `access(full, X_OK)` instead of testing any execute bit via `File.GetUnixFileMode` (updating [RepositoryEvidenceTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/RepositoryEvidenceTests.cs#L210) so quoted `PATH` entries are asserted only on Windows).
- **VERIFIED**

#### 4. `SharedRoutingTests` never reads `Rows["boundary"]`, leaving `LayoutReport.BoundaryBox`'s `id` untested
- **Severity:** SHOULD-FIX
- **File and line:** [SharedRoutingTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/SharedRoutingTests.cs#L107-L111); [routing-rows.mjs](file:///C:/Projects/Archify.Net/tools/routing-rows.mjs#L127); [LayoutReport.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/LayoutReport.cs#L47-L58)
- **Concrete input:** The two `boundary` rows already captured in `tests/fixtures/js/routing.json` (`id: "b"` and omitted `id`).
- **What goes wrong:** `tools/routing-rows.mjs:127` mints `boundary` rows into `routing.json`, but `SharedRoutingTests.cs` never reads `Rows["boundary"]` and no other test passes a boundary with `id` to `LayoutReport.BoundaryBox`. Deleting `LayoutReport.cs:50` would leave the entire suite green.
- **Fix:** Loop over `Rows["boundary"]` in `SharedRoutingTests.Layout_reports_match_node` and compare `LayoutReport.BoundaryBox(b, new((double)b["x"]!, (double)b["y"]!, (double)b["width"]!, (double)b["height"]!))` against `row[1]`.
- **VERIFIED**

#### 5. `Git_is_only_taken_from_an_absolute_PATH_entry` fails on Windows when workspace and `%TEMP%` are on different drives
- **Severity:** SHOULD-FIX
- **File and line:** [RepositoryEvidenceTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/RepositoryEvidenceTests.cs#L198), [L207-L208](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/RepositoryEvidenceTests.cs#L207-L208)
- **Concrete input:** Running tests on Windows from a checkout on `D:\` while `%TEMP%` is on `C:\` (standard on GitHub Actions `windows-latest` runners).
- **What goes wrong:** `Directory.CreateTempSubdirectory` creates `planted` on `C:\`, while `Environment.CurrentDirectory` is on `D:\`. `Path.GetRelativePath` returns the absolute path `C:\...`, so `Assert.False(Path.IsPathFullyQualified(relative))` fails.
- **Fix:** Create `planted` inside a unique subdirectory under `Environment.CurrentDirectory` (removed in `finally`) so `Path.GetRelativePath` is guaranteed relative on every drive layout.
- **VERIFIED**

---

### Answers to the 7 Questions

1. **Plan-round findings status:**
   - **Finding 1** (`subpathLabelClearance` threshold & multi-piece order): **FIXED** — [ArtifactChecker.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L402), [L547](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L547), [L959-L967](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/ArtifactChecker.cs#L959-L967); proved by [label-pieces.html](file:///C:/Projects/Archify.Net/tests/fixtures/checker/label-pieces.html) / [label-pieces.expected.json](file:///C:/Projects/Archify.Net/tests/fixtures/checker/label-pieces.expected.json).
   - **Finding 2** (`source-required` on citations-only diagrams): **FIXED** — [RepositoryEvidence.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/RepositoryEvidence.cs#L576); proved by `citations-only` in [capture-fixtures.mjs](file:///C:/Projects/Archify.Net/tools/capture-fixtures.mjs#L2969) and [RepositoryEvidenceTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/RepositoryEvidenceTests.cs#L64).
   - **Finding 3** (`Question.cs` 2 s timeout): **FIXED** — [Question.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.CodeAnalysis/Question.cs#L147) sets `Timeout = TimeSpan.FromSeconds(2)` (`GIT_OPTIONAL_LOCKS` accepted as omitted).
   - **Finding 4** (Effects table & CJK sequence probe): **FIXED** — [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L129-L135) adds the corrected effects, and [sequence-reordered.html](file:///C:/Projects/Archify.Net/tests/fixtures/checker/sequence-reordered.html) / [sequence-reordered.expected.json](file:///C:/Projects/Archify.Net/tests/fixtures/checker/sequence-reordered.expected.json) proves `occupiedRight: 633` and key-based note-border lookup.
   - **Finding 5** (Proof coverage for broad phase, `bestComposition`, and new branches): **FIXED** (except the orphaned `boundary` row in Finding 4) — [disjoint-arrows.html](file:///C:/Projects/Archify.Net/tests/fixtures/checker/disjoint-arrows.html) (340 arrows = 57,630 pairs), [hidden-halos.html](file:///C:/Projects/Archify.Net/tests/fixtures/checker/hidden-halos.html), [label-far.html](file:///C:/Projects/Archify.Net/tests/fixtures/checker/label-far.html), and [routing-rows.mjs](file:///C:/Projects/Archify.Net/tools/routing-rows.mjs).
   - **Finding 6** (A4 false row claim): **FIXED** — [2026-12-31-port052-shared-routing-checker-evidence-350.md](file:///C:/Projects/Archify.Net/docs/superpowers/plans/2026-12-31-port052-shared-routing-checker-evidence-350.md#L122-L124).
   - **Finding 7** (`ExplainerSources.cs` stays on `Protocol == "https:"`): **FIXED** — `ExplainerSources.cs` is untouched.
   - **Finding 8** (Windows CWD `git.exe` hijack): **FIXED** — [GitRunner.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/GitRunner.cs#L38), [L92-L99](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Evidence/GitRunner.cs#L92-L99), documented in [deviations.md](file:///C:/Projects/Archify.Net/docs/deviations.md#L32), tested in [RepositoryEvidenceTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/RepositoryEvidenceTests.cs#L196-L214) (see Findings 3 and 5 for remaining edge cases).

2. **`AutomaticLabels.cs` vs `automatic-labels.mjs` (v3.5.0):**
   - Callback order and counts (`canMove`, `allowsPlacement`, `requiresPlacement`, `coversRouteStroke`, `coversRouteStrokeForBand`, `coversOwnShaft`, `coversFrame`, `preferredPositions`) match line for line, including calling `coversRouteStrokeForBand` once per non-skipped row before the station loop checks `remainingBandProbes == 0`.
   - Probe budget matches on every exit: diagonal loop, row-skip debit (`Math.Min(remainingBandProbes, run.Count)` + early return at 0), per-station debit before the `pureBandChecks` distance continue, and `misses` debit (`Math.Min(remainingBandProbes, miss)`).
   - `misses` matches: created only when `pureBandChecks && preferRouteMidpoint`, cleared on any move, recorded when `available > remainingBandProbes` (`> 0`, matching JS truthy `if (miss)`), and debited on retry.
   - `preferClearOwnerSide` mirror check matches: `candidates` are strictly distinct for realistic non-negative label dimensions, so `first = candidates.FindIndex(...)` equals upstream's `replacementIndex`, and both vertical (`a.X == b.X`) and horizontal (`rect.Y + chosen.Y + rect.Height - 2 * a.Y`) checks match identically.
   - **No ordinary input gives another result.**

3. **`SideChannels.cs`, `StackedRoutes.cs`, `CompositionChoice.cs`:**
   - Comparators (`Js.Sort` + `Or` for `||`), map insertion orders (`channels` in sorted `tracks` order in `Side` and bank-0-then-bank-1 edge order in `Paired`; `paths` loops then `channels` in `StackedRoutes.Plan`), `undefined`→`false`/`0` defaults (`Across`, `LabelAtEnd`, `Start`/`End` on valid `from != to` edges), and floating-point operation order (`JsMath.Atan`, `JsMath.Log`, `Js.Hypot`, `Js.Round`) all match upstream.
   - Branches without a row in `routing.json` (all verified correct by inspection):
     - `SideChannels.ReservePorts`: explicit `labelPitch: 0` or `portPitch: 0` (port uses `??`, so `0` counts).
     - `SideChannels.Side`: empty `nodes` (`-Infinity`) or empty `edges` (`extents = [26, 26]`).
     - `CompositionChoice.Cost`: caller-supplied `readability.Layout != null` (port uses `readability.Layout ?? LayoutReport.FromSvg(...)`).
     - *(Note: `SpatialGrid.IndexSegments` also has no direct row in `routing.json`, though it is exercised heavily by `AutomaticLabels`.)*

4. **`ArtifactChecker.cs`, `LayoutReport.cs`, `RouteCrossings.cs` (`CountRoundedRectCrossings`):**
   - `ArtifactChecker.cs`: crossing broad phase (`CrossingBounds`/`Disjoint`), `ExplicitlyHiddenHalo`, sequence key inheritance/lookup, `SubpathLabelClearance`, `EstimatedTextWidth`, and `Geometry.ProperSegmentIntersection` all match upstream on realistic inputs. (Only contrived difference: `opacity="-1e309"` overflows to `-Infinity`, where `<= 0` is `true` in C# vs `Number.isFinite` `false` in JS.)
   - `LayoutReport.cs`: `BoundaryBox`, `FromSvg`, and `NodeBounds` match upstream on realistic inputs. (`viewBox` uses `.NET string.Trim()` rather than `Js.Trim`, differing only on U+0085/U+FEFF.)
   - `RouteCrossings.CountRoundedRectCrossings`: line-for-line match (`previous == 0` is equivalent to `undefined` because `side == 0` continues before setting `previous`). `DrawnPathRectClearance` kept `Beyond(path.Bounds, limit)` rather than the 4-`||` early exit; equivalent on all finite inputs (differs only on `NaN` rect with one finite out-of-range axis).

5. **`RepositoryEvidence.cs`:**
   - Claims (`path`, `text`, `sources`, string `edgeKey`, legacy timeline/waterfall v1 `detail` still emitting `claims` while suppressing `uncited-symbol`), citations (`evidenceEntries` nodes then relationships, `nodeSubject` with optional `edgeId`), `uncited-symbol` (word boundary `[\w$]`, path-only `symbols.Remove(sourcePath)`, suppressed when `verified.Count != sources.Count`, diagnostic subject/order), comment-only citations (`IndexLines` lexer across all 7 syntaxes, `warnings` collection, recording in [DiagramLoader.cs](file:///C:/Projects/Archify.Net/src/Archify.Net.Core/Shared/DiagramLoader.cs#L130-L132) only after success), `nodes.Count == 0` `source-required`, and SSH `webUrl` (`url`, `label`, `href` for GitHub/GitLab/Gitee) all match upstream.
   - **No realistic path produces a different payload, diagnostic, or order.**

6. **`GitRunner.cs`:**
   - `OnPath`:
     - **Quotes:** handles `"C:\Program Files\Git\cmd"` on Windows, fails on embedded quotes `C:\"Program Files"\Git\cmd` (and `;` inside quotes), and wrongly strips literal `"` on Linux/macOS (Finding 3).
     - **Missing `PATH`:** returns `null` → `spawnSync git ENOENT` on all OSes (matches `.NET Process.Start` on Unix; on Windows drops the app-directory/CWD/System32 search).
     - **Symlink/junction `PATH` entries and symlinked `git`:** work on both Windows and Linux/macOS (`File.Exists` and `File.GetUnixFileMode` both follow symlinks).
     - **Script / `.cmd` shim:** POSIX `#!` scripts with `+x` work; Windows `.cmd`/`.bat` shims are not found, and did not work before either (`UseShellExecute = false` / `CreateProcess` only auto-appends `.exe`).
     - **Execute permission on Linux/macOS:** checks any execute bit instead of current-user executability (`EACCES` on a root-owned `0700` file before `/usr/bin/git`; Finding 3).
   - **Ordinary git installations that worked before and are not found now:** standard installs (Git for Windows, Scoop, Chocolatey, MSYS2, Homebrew, Xcode CLT, Linux distro, Nix) all still work. What stops working: a portable `git.exe` placed next to the Archify binary (not on `PATH`), a relative `PATH` entry (intentional security fix), a Windows `PATH` entry with embedded quotes or `;`, and a Unix `PATH` with an inaccessible `0700` `git` ahead of `/usr/bin/git`.
   - **Timeout / kill hang or wrong error:** Yes to both — detached grandchildren holding pipes hang `Drain`/`Task.WaitAll` indefinitely (Finding 2), and a timer firing after `WaitForExit()` can overwrite a clean run with `ETIMEDOUT` (Finding 1).

7. **Tests and capture tools:**
   - `Rows["boundary"]` is captured in [routing-rows.mjs](file:///C:/Projects/Archify.Net/tools/routing-rows.mjs#L127) but never read by [SharedRoutingTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/SharedRoutingTests.cs), so `LayoutReport.BoundaryBox`'s `id` passes without being tested (Finding 4).
   - [RepositoryEvidenceTests.cs](file:///C:/Projects/Archify.Net/tests/Archify.Net.Core.Tests/RepositoryEvidenceTests.cs#L207-L208) fails on Windows multi-drive checkouts (Finding 5) and pins POSIX quote-stripping on line 210.
   - All other new tests (`SharedRoutingTests`, `SharedLayerTests` automatic-labels callback hash + results, `RepositoryEvidenceTests` scenarios/warnings/env/timeout, and the 5 checker probes) genuinely distinguish the port from broken implementations and match the captured `.expected.json` files (minor unexercised glue: `DiagramLoader.cs:130-132` recording `sourceWarnings` through `ArchifyNet.Render`, and `disjoint-arrows.html` exercises only the non-architecture straight-segment path of `CrossingBounds`).

BLOCKING: 0, SHOULD-FIX: 5, ACCEPTED-RISK: 0
