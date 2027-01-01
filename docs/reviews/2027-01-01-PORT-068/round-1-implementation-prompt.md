REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-068 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit 8689523. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings the engine of Code Analysis, its importers and the questions to
upstream v3.5.0. The branch is red by design.

Read the changed code with
  git diff 8689523 -- src tests/Archify.Net.Cli.Tests tools docs/deviations.md README.md
The plan: docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md
tests/fixtures and upstream/ are being written by a tool during this review: do not read those in the working tree.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/modules/code-analysis. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/modules/code-analysis

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-068/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- All recorded Code Analysis cases were taken again from upstream v3.5.0 and replayed: only three rows differ, the usage texts of prepare and
  serve (zh-TW, PORT-069).
- New cases: two Kotlin trees, Kotlin files beside Python and Java, rule outcomes of SARIF, rule categories and related locations, texts with a
  BOM, control characters in paths, replies in a GitHub review, bad settings.
- The full suite runs after this review.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- The analysis page, the live server and zh-TW, with the usage texts of prepare and serve (PORT-069); the skill folder and the version number (PORT-070).
- What the plan lists under Not ported; the deviations in docs/deviations.md; finding 5 of the plan round.

# Scope

Output that differs from upstream for realistic input, a path that leaves the repository, defects in the C# code, and tests that pass without
testing. Not wanted: style, naming, praise, contrived input, features of later cards. An empty findings list is the right answer when the
change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. External/Sarif.cs against import/sarif.mjs: are the rule outcomes the same for a report of a common tool (ESLint, CodeQL, Semgrep, a
   dependency checker), with rules in extensions, suppressions, kind and level, and several runs?
3. External/ExternalImport.cs against lib/external.mjs: relatedLocations, categories, merging of equal results, ids, review digests, text hashes.
4. External/LintReports.cs against import/github-review.mjs: replies, resolved and outdated comments, start_line, error pointers.
5. Evaluate.cs: does the config digest of a run in a language other than Kotlin stay what v3.3.5 and v3.5.0 give, also when the user sets
   exclude or roles?
6. ModuleGraph.cs and the rules against upstream for a Gradle project with several builds, in Kotlin only and in Kotlin facts beside Java files.
7. Do the edits in tools/code-analysis-question-seeds.mjs and CLIENT_EDITS in tools/capture-code-analysis-fixtures.mjs hide a real difference
   between the port and upstream?

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
