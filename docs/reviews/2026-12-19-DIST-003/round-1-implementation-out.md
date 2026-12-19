Review complete. All verification was read-only; one disclosure: I accidentally created a temp script at the repo root mid-review and deleted it immediately — `git status` confirms the working tree is byte-identical to the start (only the five pre-existing modifications plus the untracked review folder).

## Findings

None. The change is sound.

## Answers to the questions

**1. Dependencies on the old 1.0.0 — none.** Grepped source, tests, fixtures, goldens, skill, tools, handover README: no literal `1.0.0` outside gitignored build output (`dist/`, `obj/`) and historical reports (`.superpowers/`, `docs/superpowers/`). The CLI prints no version anywhere; receipts and delivery sidecars embed no version field; the only other assembly-version read is `src/Archify.Net.CodeAnalysis/Extract/CSharpAdapter.cs:154`, which reads **Roslyn's** assembly version (package-derived, unaffected). The one test touching `--version` output (`McpToolCatalogTests.cs:331`) asserts containment of the live `ServerVersion`, not a literal. `dist/` deps.json still say 1.0.0, but `dist/` is gitignored and untracked (`git ls-files dist` is empty). VERIFIED.

**2. `ServerVersion` in every build mode — works.** VERIFIED:
- The attribute is compile-time and generated in every configuration (`GenerateAssemblyInformationalVersionAttribute` defaults true). The `obj/` AssemblyInfo files on disk show `1.1.0+archify.3.3.5.b6cd61c…` (HEAD) for Debug and Release.
- The commit separator is a **dot**, not a plus: the SDK target `AddSourceRevisionToInformationalVersion` (SDK 10.0.404, `Microsoft.NET.GenerateAssemblyInfo.targets:62-73`) follows SemVer 2.0 — appends `.sha` when the version already contains `+`, else `+sha`. This matches the test regex and the README exactly.
- Global tool: same attribute inside the packed DLL; the implementer measured `--version` from the installed tool.
- Self-contained publish (`pack-handover.ps1`): publish does not alter assembly attributes; the win-x64 `obj` shows the attribute generated in that configuration. No test re-runs pack-handover after this change (`dist/` is stale pre-change output) — mechanism VERIFIED, an actual re-run is an ASSUMPTION.
- Source tree without `.git`: `SourceRevisionId` is empty, nothing is appended, `ServerVersion` = `1.1.0+archify.3.3.5` — still matches the test regex (optional suffix) and is valid semver. The `!` null-forgiving is safe because the attribute is always generated.

**3. README steps — followable as written, first install and existing.** The claim "`dotnet tool update` also does the first install" is **true** (I doubted it and verified): dotnet/cli PR #10205 "Install when command does not exist instead of throw on tool update" was merged 2018-10-22 and shipped in .NET Core 3.0; the current CLI source confirms it (`ToolUpdateGlobalOrToolPathCommand.ExecuteAsync` delegates to `ToolInstallGlobalOrToolPathCommand`, which installs when no old package exists); dotnet/sdk issue #31824 (2023) records the author confirming this. Existing install: 1.0.x → 1.1.0 updates (metadata ignored in comparison); same version prints "already installed" and exits 0. Release steps 1-4 are complete; both anchors (`#mcp-server-and-skill`, `#versions-and-releases`) resolve. No missing or wrong step. One nuance, not a defect: "the build appends the commit" holds only inside a git working tree — accurate for the in-repo release flow described.

**4. Assumptions and their proving tests:**
- Format `X.Y.Z+archify.U.V.W(.sha)?` — proven by `ServerVersion_IsSemverWithThePinnedUpstreamVersion`; VERIFIED against the generated AssemblyInfo and the SDK targets.
- `ArchifyUpstreamVersion` equals the upstream pin — proven by the same test reading `upstream/UPSTREAM.md` ("tag v3.3.5" at line 2, the regex's first match); props value 3.3.5 matches. VERIFIED.
- "Metadata does not count when versions are compared" — **no test exists**; manually measured by the implementer (1.0.9+metadata installs, updates to 1.1.0); consistent with NuGet's default version comparison ignoring metadata. ASSUMPTION.
- "`dotnet tool update` does the first install" — **no test exists**; verified externally via the CLI source and PR #10205. ASSUMPTION.
- `ServerVersion` under the self-contained publish — **no test exists**; verified by mechanism only. ASSUMPTION.

BLOCKING: 0, SHOULD-FIX: 0, ACCEPTED-RISK: 0
exit code 0, 6.4 minutes, run dir C:\Users\marti\AppData\Local\Temp\vibe-runs\round-1-implementation-out-20261219-233436
