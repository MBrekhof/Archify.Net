REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

Card PORT-069 in C:/Projects/Archify.Net, branch repin-350: the uncommitted working tree against commit f1a198b. Archify.Net is a C# port of
the Node tool archify; the goal is byte-identical output. This card brings the analysis page, the live server, the start command and the zh-TW
texts to upstream v3.5.0. The branch is red by design.

Read the changed code with
  git diff f1a198b -- src tests/Archify.Net.Cli.Tests tools docs/deviations.md README.md
The plan: docs/superpowers/plans/2027-01-01-port069-code-analysis-page-350.md
tests/fixtures and upstream/ may be written by a tool during this review: do not read those in the working tree.

Upstream at v3.5.0: C:/projects/archify (checked out at the tag), archify/modules/code-analysis and archify/bin/cli. What changed there:
  git -C C:/projects/archify diff v3.3.5 v3.5.0 -- archify/modules/code-analysis archify/bin/cli/dispatch.mjs

# Earlier rounds

One plan round: docs/reviews/2027-01-01-PORT-069/round-1-plan-out.md and round-1-plan-decisions.md.

# What was run

- The new tests failed on the old code and pass on the new code, except two checks added after the plan round (a linked source folder, the stage of a
  failed run), which have not run yet.
- A comparison with Node of a page one unit below, at and one unit above 8 MiB, with escapes, U+2028/2029, emoji and CRLF: the sources in the page and
  the answers of /source/ are identical.
- The live page of a large repository in Chromium, dark in English and light in zh-TW: the source loads on demand, no page errors.
- The full suite runs after this review.

# Accepted for now, do not report (unless this change makes one worse; then say how)

- The skill folder and the version number (PORT-070).
- What the plan lists under Not ported; the deviations in docs/deviations.md; no recorded fixture for a large page (finding 4 of the plan round).

# Scope

Output that differs from upstream for realistic input, a source or file that someone without the token can read, a folder that is removed
wrongly, defects in the C# code, and tests that pass without testing. Not wanted: style, naming, praise, contrived input, features of later
cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of the plan round: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line).
2. Overlay.Snippets against collectSnippets and remainingSnippetBudget in overlay/inject.mjs: the same decision and the same bytes, also for a
   wanted file without captured text, for a file with changes, and for the order of the entries after the limit is passed?
3. Output.CapturedSourceWriter and ReadCapturedSource against lib/output.mjs: when two files have the same text, when the file exists already,
   and when a review renders the page again after the run.
4. Serve.Answer and ReadSource: can any request read a source without the right host, origin and token, or make the server stop?
5. CodeAnalysisCommand.RunStart and RunServer: is the temporary folder removed in each case upstream removes it, and never when the server runs
   or the user named the folder?
6. Do the seeds and the token replacement in the three tools files hide a real difference between the port and upstream in zh-TW?
7. Do the new tests in CodeAnalysisServeTests.cs fail when the code they guard is taken out? Name any that would still pass.

# Output

Findings with a number, a severity (BLOCKING, SHOULD-FIX, ACCEPTED-RISK), file:line, the concrete input, and VERIFIED or UNVERIFIED. Then the
answers. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n.
