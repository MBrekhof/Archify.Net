REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The uncommitted change on branch `dist-003` in `C:\Projects\Archify.Net` against `master` (`b6cd61c`): a semantic version for the port, with
the upstream archify version as build metadata. Read it with
`git diff master -- Directory.Build.props .gitignore README.md src tests`.

## The design

- `Directory.Build.props` holds `ArchifyUpstreamVersion` (3.3.5) and `Version` (`1.1.0+archify.3.3.5`). Before this, no project set a
  version, so every pack gave 1.0.0 and `dotnet tool update` saw nothing new.
- `ArchifyMcpServer.ServerVersion` reads the assembly's informational version instead of a hardcoded "1.0.0". The SDK appends the commit.
- The version goes up at a release, not per change. The README describes the steps and when to raise major, minor or patch.

Measured: both tools pack as 1.1.0; a package 1.0.9 with metadata installs, and updates to 1.1.0; `archify-mcp --version` prints
`1.1.0+archify.3.3.5.<commit>`; the 18 tests of `Archify.Net.Mcp.Tests` pass.

## Earlier rounds

None. There is no assumption register for this repository.

## Accepted, do not report (unless this change makes it worse; then say how)

- The packages ship NuGet DLLs without their licence texts (DIST-002).
- There is no NuGet feed, no CI and no release script; the steps are manual.
- The skill has its own revision number in `skill/archify/SKILL.md`.

## Scope

A wrong version, a broken build or pack, changed output of the programs, or a wrong instruction in the README. Not wanted: style, naming,
praise, contrived input, features of later cards. An empty findings list is the right answer when the change is sound; do not pad.

## Questions

1. There are no earlier findings. Does anything in the repository (source, tests, fixtures, tools, skill, handover README) depend on the old
   version 1.0.0, or write an assembly or package version into an output that a golden compares?
2. Does `ServerVersion` work in every way the server is built: debug build, global tool, the self-contained publish of
   `tools/pack-handover.ps1`, and a source tree without `.git`?
3. Can someone follow the README's release steps and install steps as written, from a first install and from an existing one? Name a step that
   is missing or wrong.
4. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

## Finding format

Each finding: severity BLOCKING (wrong main result on realistic input) / SHOULD-FIX / ACCEPTED-RISK; file and line; the concrete input that
goes wrong; a fix; VERIFIED (you read the code that proves it) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
