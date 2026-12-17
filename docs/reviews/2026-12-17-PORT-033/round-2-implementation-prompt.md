REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out (it is detached at
tag v3.3.5; read-only git is fine). Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The uncommitted working tree of branch `repin-335` in C:\Projects\Archify.Net against `HEAD` (`f5480b1`), card PORT-033
(C15, the close of the re-pin to upstream archify v3.3.5). The diff without generated and copied files is
`docs/reviews/2026-12-17-PORT-033/round-2-implementation.diff`. Left out of it (read them in the tree if a question needs
them): `skill/archify/{schemas,examples,references}` (byte copies of `upstream/`, references with two text substitutions),
`tests/goldens/explainer/showcase/*.html` (minted by Node from the drafts), `showcase/explainer/*.html` (rendered by the
port's CLI), `tools/explainer-seeds/showcase.json` (each seed's `draft.text` set to its draft file).

Plan: `docs/superpowers/plans/2026-12-17-port033-close-335.md`. Its "For Martin" answers (1 (a), 2 (a)) override the rest.

Key files: `skill/archify/SKILL.md` (re-derived from `C:\projects\archify\archify\SKILL.md` at v3.3.5),
`tests/Archify.Net.Mcp.Tests/SkillPackageTests.cs`, `tests/Archify.Net.Core.Tests/ParityTests.cs` (`HostDeviationSvgs`),
`tests/Archify.Net.Cli.Tests/ValidateCommandTests.cs` (one test removed), `showcase/explainer/*.archify.md` (three English
translations of upstream's v3.3.5 Chinese drafts in `C:\projects\archify\docs\cases\explainer\`, and `tls-first-visit`
re-copied), `docs/deviations.md`, `docs/status.md`, `README.md`.

Earlier rounds of this card: `round-1-plan-out.md` and `round-1-plan-decisions.md` in the same folder.

Accepted for now, do not report (unless this change makes one worse; then say how):
- TZ-001 and WB-001 (the two rows in `HostDeviationSvgs`, Martin's decision);
- `Js.Sort` NaN order: PORT-035; `export-svg`: PORT-036; story, PR, code analysis: PORT-018, PORT-019, PORT-017;
- every line of the new "Not ported" list in `docs/deviations.md` (rare or hostile input);
- `first-rental` failing the explainer browser gate on `explainer/browser-readability` (upstream fails it the same way).

# Be pragmatic

Report only what makes a test pass while the shipped skill package, page or doc is wrong, a SKILL.md sentence that sends
an agent to something the port lacks or contradicts the port's behaviour, a translation that changes the meaning of
upstream's draft (a fact, number, condition or id), or a doc claim the tree contradicts. Not wanted: hostile input, style,
naming, wording preferences, praise, features deferred to later cards. An empty findings list is the right answer when the
change is sound; do not pad.

Questions:
1. For each finding of round 1 (F1, F2, F3, the Q4 rejection): FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or
   the test that proves it). Is that test real and does it exercise that path?
2. SKILL.md: compare it with upstream v3.3.5 SKILL.md. Is every upstream change carried over except the left-out features,
   and is every left-out feature named in `## Archify.Net differences`? Does any kept sentence promise something the port
   does not do (check against `src/Archify.Net.Cli`, `src/Archify.Net.Mcp`)?
3. The three translations: does any panel, step, table row, fact or callout differ in meaning from upstream's v3.3.5
   Chinese draft? Are all ids, roles, lanes, edges and chart numbers unchanged?
4. `docs/deviations.md`: is every removed or cut row really parity at v3.3.5 (a test that compares with Node), and does
   any remaining row still describe a v3.2.0 behaviour that v3.3.5 changed? Is the "Not ported" list consistent with
   `upstream/UPSTREAM.md` and the code?
5. `README.md` and `docs/status.md`: does any sentence still state a v3.2.0 fact as current, or a claim the tree
   contradicts (dependencies, facade exceptions, counts)? Test totals are filled in after the full run; ignore their
   numbers.
6. Every ASSUMPTION the change depends on: name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong claim the change rests on, or a shipped file that misleads an agent), SHOULD-FIX or
  ACCEPTED-RISK;
- the file and line;
- the concrete input or sentence that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
