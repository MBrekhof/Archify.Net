REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5; read the older revision with
`git -C C:/projects/archify show v3.2.0:archify/<path>`, `git -C C:/projects/archify diff v3.2.0 v3.3.5 -- archify/<path>`
(for `diagnostics.mjs` add `--text`) and `git -C C:/projects/archify grep <pattern> v3.3.5 -- archify`.

# What is reviewed

A PLAN, plus one small piece of code already written under it.

- The plan: docs/superpowers/plans/2026-12-15-port020-shared-layer-335.md in C:\Projects\Archify.Net (branch
  `repin-335`). The repo is a C# port (.NET 10) of the Node tool archify (upstream checkout C:\projects\archify, skill
  root C:\projects\archify\archify). The port is byte-identical to upstream v3.2.0 and is being moved to v3.3.5 by a chain
  of fifteen cards; this is card C2, the shared layer under `archify/renderers/shared/`. The chain is in
  docs/superpowers/plans/2026-12-14-port014-upstream-335.md ("The chain" and "Board cards and the red list").
- The two surveys the plan rests on, written by subagents: .superpowers/sdd/2026-12-14-port014/c2-changed-shared.md and
  c2-new-shared.md. Treat them as claims to check, not as facts.
- Task 1 is already implemented: `git show HEAD` (commit "feat: repository evidence at v3.3.5 (PORT-020)"):
  src/Archify.Net.Core/Evidence/RepositoryEvidence.cs and RepositoryLocation.cs against
  `archify/renderers/shared/repository-evidence.mjs` and `repository-location.mjs` at v3.3.5.

Port files: src/Archify.Net.Core/Shared/*.cs, src/Archify.Net.Core/Js/*.cs (JS-semantics helpers), tests in
tests/Archify.Net.Core.Tests, fixtures in tests/fixtures/js, the capture tool tools/capture-fixtures.mjs.

# Questions

1. Scope table 1 against upstream: take the v3.3.5 import lists of the renderer entry points and compilers
   (`git grep -n "from '../shared/" v3.3.5 -- archify/renderers`) and name every shared export that two or more of the
   renderer directories import, that is new or changed since v3.2.0, and that the plan neither ports in C2 nor assigns to
   a later card. Same for a shared export that only one renderer imports but that the plan's chain document does not
   mention under that renderer's card.
2. The "Not in C2" table: for each row, is the stated reason true at v3.3.5? Name a row whose function is called by code
   that C3 to C7 port (check callers with git grep), so that leaving it out blocks or silently changes one of those cards.
   In particular: `analyzeSvgPath` `commands`, `cloneDiagramWithBrandMarks`, `withScopedLocale`, the `route-quality`
   pre-filter (compare `connectLine` at v3.3.5 with `collinearOverlap`: can the pre-filter drop a border segment that the
   unfiltered loop would have counted?), and `rendererFailure`'s `rebaseRepairIndex`.
3. Decision 2 (split of `placeAutomaticLabels`): read `automatic-labels.mjs` at v3.3.5. Can the three C2 options and the
   restructure be ported without the C4-only options changing control flow that the C2 part runs through? Name each
   place where a C4-only option alters a path taken when that option is absent (a default that is not a no-op).
4. Assumption A1: is the v3.3.5 `placeAutomaticLabels`, called with only the v3.2.0 options, equivalent to the v3.2.0
   function? Compare the two versions; name every difference that survives default options (candidate order, tie
   breaks, the split of `clear`, the hoisted parallel test, the fallback ring distance).
5. The oracle design ("How each task is proven"): for each fixture, is there a behaviour of the function that the listed
   rows cannot distinguish from a plausible wrong port? Be concrete (function, input, the wrong result that would pass).
   Is recording `placeAutomaticLabels` calls with function-valued options as truth tables sound, or can an option be
   called with arguments outside the recorded set?
6. The C# traps list: read `route-crossings.mjs`, `arrowhead.mjs`, `route-proposal-clearance.mjs` and the C2 part of
   `svg-tags.mjs` at v3.3.5 and name JS behaviours that a straightforward C# translation gets wrong and that the list
   omits (number formatting, regex semantics, `undefined` arithmetic, sort, Map/Set order, string indexing).
7. Order: does any task need a function that a later task ports?
8. Task 1 code: compare RepositoryEvidence.cs / RepositoryLocation.cs with upstream v3.3.5 line by line. Check: the
   property order of each verified source (`path`, `line`, `endLine`, `label`, `kind`, `revision`, `href`) and of the
   repository payload; `base_revision` present but `null`, `""`, a number; the node `change` value being a non-string;
   the path aliases (`./`, trailing `/`, `.//`, `./.`, `src//`); a directory with `line: 0`; which revision each
   diagnostic text and `ls-tree` call uses for a removed node; the batch prefetch key for the repository root.
9. Is anything in the plan contradicted by docs/superpowers/plans/2026-12-14-port014-upstream-335.md or by Martin's
   nine decisions recorded there?

# Answer format

Per question a short answer, then a findings list. Each finding: severity (BLOCKING = the plan would produce wrong
output or block a later card; SHOULD-FIX = a real gap worth fixing now; ACCEPTED-RISK = true but contrived), the file and
line or the plan section, the concrete input or caller, a proposed fix, and VERIFIED (you read the code) or ASSUMPTION.
No style remarks. An empty findings list is a valid answer. Last line exactly:
`BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
