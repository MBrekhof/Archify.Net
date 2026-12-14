REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: read other revisions with `git -C C:/projects/archify show <tag>:<path>`,
`git -C C:/projects/archify diff v3.2.0 v3.3.5 -- <paths>` and `git -C C:/projects/archify grep <pattern> <tag> -- <paths>`.

# What is reviewed

A PLAN, not code: docs/superpowers/plans/2026-12-14-port014-upstream-335.md in the repo C:\Projects\Archify.Net
(a C# port of the Node tool archify; today byte-identical to upstream tag v3.2.0; upstream checkout C:\projects\archify,
skill root C:\projects\archify\archify, currently checked out at v3.2.0, tags v3.3.0 to v3.3.5 fetched).

The plan re-pins the port to upstream v3.3.5. It has two parts: a chain of fifteen cards (C1 to C15), and task-level
detail for the first card only (C1, "re-pin the oracle", Tasks 1 to 5). Review both.

Key files:
- the plan (above)
- the six delta surveys it rests on: .superpowers/sdd/2026-12-14-port014/survey-architecture.md,
  survey-workflow-dataflow.md, survey-erd-class-sequence-lifecycle.md, survey-shared-timeline-tree-waterfall.md,
  survey-cli-schemas.md, survey-explainer.md (written by subagents; estimates, with their own ASSUMPTION sections)
- the previous re-pin plan, as the pattern: docs/superpowers/plans/2026-10-22-port007-upstream-320.md
- upstream/UPSTREAM.md (what is copied verbatim and what is derived), docs/deviations.md
- tools/capture-fixtures.mjs, tools/capture-cli-fixtures.mjs, tools/capture-sidecar-failure-fixtures.mjs,
  tools/explainer-seeds/, tools/chart-seeds/
- src/Archify.Net.Core/ (Architecture, Class, Dataflow, Erd, Explainer, Lifecycle, Sequence, Shared, Timeline, Tree,
  Waterfall, Workflow), src/Archify.Net.Cli/, src/Archify.Net.Mcp/, skill/archify/
- upstream at v3.3.5: archify/renderers/**, archify/bin/**, archify/scripts/check-render-output.mjs,
  archify/explainer/**, archify/assets/template.html, archify/schemas/**

# The plan's authority

The section "Decisions (Martin, 2026-12-14)" overrides everything else: scope, licence, no network call, the Code
Analysis button rendered as upstream does, change marks moved into the chain. Do not argue with those decisions.

# Earlier rounds

None. This is round 1 for PORT-014.

# Assumption register

This repo has none. The assumptions are the plan's "What the surveys measured" table and the three findings below it.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Code Analysis / Atlas / Architecture Diagnosis are not ported (PORT-017), Story and video (PORT-018), the `pr` commands
  and the archify-pr skill (PORT-019).
- The port makes no update check and no network call (stated deviation; PORT-014 decision 4).
- The port uses Playwright's pinned Chromium instead of upstream's Chrome/Edge discovery and CDP pipe (stated deviation).
- PERF-003 / upstream issue #1072: the port's NextProbeOffset deviation stays (PERF-004 is parked).
- The contrived-input leftovers on PORT-015 and PORT-016.
- C2 to C15 have no task-level detail: each gets its own plan and review when it starts.
- The four items under "Decisions waiting on Martin" (D1 to D4) are his to decide.

# Scope

Is the chain ordered correctly, and are C1's tasks correct and complete against the live tree and upstream v3.3.5?
Not wanted: style, naming, praise, features deferred to later cards. An empty findings list is the right answer when
the plan is sound; do not pad.

# Questions

1. For each finding of earlier rounds: FIXED / NOT FIXED / OBSOLETE, with evidence. (There are no earlier rounds;
   answer "none".)
2. Chain order: does a card depend on upstream code that a LATER card ports? Check at least these in upstream v3.3.5:
   (a) does the non-auto architecture path (C4: architecture-compiler, architecture-placement, routing*.mjs,
   architecture-composition) import or call functions from automatic-placement*.mjs, structured-subtree-candidates.mjs,
   or the other placement files assigned to C13, for an input WITHOUT layout.mode "auto"?
   (b) does any valid-input path of a renderer call into reference-repair.mjs, repair-text.mjs or the per-renderer
   *-repairs.mjs files (C14) in a way that changes a successful render?
   (c) do timeline, tree, waterfall, class, lifecycle or sequence (C3) need anything from architecture/routing.mjs (C4)?
   (d) does check-render-output.mjs (C11) or explainer/check.mjs (C12) need renderer code from C13 or C14?
3. C1 Task 2: read archify/renderers/shared/software-notices.mjs, shared/cli.mjs and explainer/render.mjs at v3.3.5. Is
   the plan's byte recipe and insertion point right (order of files, trimEnd, separators, the `<` escape, "first
   </head>", "before the DIAGNOSIS blocks are stripped", "directly after <style>…</style>")?
4. C1 Task 3: read the template handling at v3.3.5 (shared/cli.mjs, shared/utils.mjs, assets/template.html). Are
   EXPLANATIONS_DATA, PAYLOADS_DATA, the FEEDBACK block and the DIAGNOSIS blocks ALL the new server-filled parts, and are
   the conditions the plan states for them right? Name any placeholder, marker or injected block the plan misses.
5. C1 Task 4: read tools/capture-fixtures.mjs and tools/capture-cli-fixtures.mjs. Besides the three anchors the plan
   names, which imports, source anchors, monkey-patches or line-range extractions break at v3.3.5 (a module that moved,
   an export that was renamed, a function that is no longer reachable from where the script hooks it)? Same question for
   tools/explainer-seeds/ and tools/chart-seeds/.
6. C1 Task 4 Step 3: which v3.3.5 behaviours of in-scope commands would stay invisible to the re-minted fixtures, because
   no capture group produces an input that reaches them? Name the upstream function and a concrete input.
7. C1 Task 1 Step 2: against upstream/UPSTREAM.md and the tree at v3.3.5, which files that the port copies verbatim were
   added, moved, renamed or removed and are missing from the plan's list?
8. The integration branch: with master frozen at v3.2.0 parity until C15, is there anything in the repo (CI, the Pages
   showcase served from master, the packed tools, SkillPackageTests) that breaks or goes stale in a way the plan should
   state?
9. Every ASSUMPTION the plan depends on: name the test, the fixture or the measured survey result that proves it, or say
   none exists.

# Finding format

Each finding: a severity (BLOCKING: a wrong claim the plan rests on, a dependency that makes the chain order
impossible, or work that would be silently missed; SHOULD-FIX; ACCEPTED-RISK), the file and line (plan line, and the
upstream or port file:line that shows it), the concrete input or situation that goes wrong, a fix, and VERIFIED (you
read the code) or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
