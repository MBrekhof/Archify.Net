REVIEW ONLY. Do not change any file, run no state-changing git command, start no process or build. Never open
`appsettings.Development.json` or `appsettings.Local.json`.

## What is reviewed

The staged change in `C:\Projects\Archify.Net` (branch `code-analysis`; `git diff --cached`): PORT-044, the skill and document texts that close
the Code Analysis chain. Files: `skill/archify/SKILL.md`, `README.md`, `docs/deviations.md`, `docs/status.md`, `tools/handover/README.txt`, the chain
plan's Outcome, one string in `SkillPackageTests.cs`.

An agent follows `SKILL.md` literally, and a colleague without .NET follows `tools/handover/README.txt` in cmd.exe. Check every statement against
the code: `src/Archify.Net.CodeAnalysis/` (`Check.cs`, `Page/Prepare.cs`, `Extract/CSharpAdapter.cs`, `Rules/`) and
`src/Archify.Net.Cli/Commands/CodeAnalysisCommand.cs`. Upstream's own section is in `C:\projects\archify\archify\SKILL.md`, "Code Analysis".

## Questions

1. Which statement in the changed texts is wrong, or no longer true, against the code (commands, options, paths, exit codes, error codes, limits)?
2. What would an agent do wrong when following the new `SKILL.md` section, including when `archify` is not on PATH, the MCP server is the only
   thing installed, the repository is not C#, or the repository mixes languages?
3. Does another place in `SKILL.md`, its `references/`, `README.md` or `docs/` still say that Code Analysis is not available, or that it needs
   `--facts` for C#?

Not wanted: style, wording preferences, praise, features of later cards.

## Finding format

Each finding: severity BLOCKING (an agent or user following the text fails or misreports) / SHOULD-FIX / ACCEPTED-RISK; file and line; what is
wrong; the corrected text; VERIFIED (you read the code that proves it) or ASSUMPTION. Be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
