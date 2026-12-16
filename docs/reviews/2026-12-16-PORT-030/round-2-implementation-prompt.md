REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5 (read v3.2.0 with `git show v3.2.0:<path>`). Read-only git is fine. Do not read
C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

The implementation of card PORT-030 (chain card C12, the explainer at upstream archify v3.3.5) on branch `repin-335` of
C:\Projects\Archify.Net: `git diff 41c18a6..HEAD` (`git diff --stat 41c18a6..HEAD -- src` shows 25 source files, about
+3,000/-700 lines). Key files: `src/Archify.Net.Core/Explainer/ExplainerCheck.cs`, `ExplainerDomView.cs`,
`ExplainerShorthand.cs`, `ExplainerCharts.cs`, `ExplainerPatch.cs`, `ExplainerPrepare.cs`, `ExplainerDiagrams.cs`,
`ExplainerValidator.cs`, `ExplainerParser.cs`, `ExplainerRender.cs`, `ExplainerBundle.cs`, `src/Archify.Net.Core/Pele/Pele.cs`,
`src/Archify.Net.Cli/Commands/Deliver.cs`, `src/Archify.Net.Cli/Finalize/Finalize.cs`, `src/Archify.Net.Cli/Browser/ExplainerBrowser.cs`.
Upstream counterparts: `C:\projects\archify\archify\explainer\*.mjs`, `bin/finalize.mjs`, `bin/cli/delivery-command.mjs`.

The plan: `docs/superpowers/plans/2026-12-16-port030-explainer-335.md` ("Changes after the plan review" overrides the
rest). What each task did, skipped and decided: `.superpowers/sdd/2026-12-16-port030/ledger.md`. The skips are listed on
the board card PORT-033 and in `docs/deviations.md` ("Explainer checker on AngleSharp", the feedback-footer row).

Earlier rounds of this card: `docs/reviews/2026-12-16-PORT-030/round-1-plan-out.md` and `round-1-plan-decisions.md`.

Test state at HEAD: every explainer, chart and Cli explainer parity row is green except `prepare/dia-render-error`
(C14). The goldens are Node's output; a passing row proves byte parity for that input.

Accepted for now, do not report (unless this change makes one worse; then say how):
- verified repair (fix texts, `verifiedRepair*` evidence, `addVerifiedStepEdgeDeduplication`): C14, PORT-032;
- every skip listed on PORT-033 under "Not ported by PORT-030" and in the ledger's skip lists;
- the Pele / Mermaid deviation rows; default locale `en`; gzip bytes; `Js.Sort` NaN order (PORT-035);
- the showcase drafts not yet re-translated to upstream's v3.3.5 text (PORT-033).

# Be pragmatic

Report only what makes the port print a different page, check report, diagnostic or receipt than Node for a realistic
draft, page or run (authored drafts, pages the renderer produces, ordinary tampering the seeds model, ordinary CLI use),
and anything that throws where upstream returns a diagnostic on such input. Not wanted: hostile or malformed HTML, NaN,
odd unicode, unreachable branches, style, naming, praise, performance. An empty findings list is the right answer when
the change is sound; do not pad.

Questions:
1. For each finding of round 1: FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it).
2. Is there a v3.3.5 behaviour that a realistic draft reaches and no seed covers, where the port differs from upstream
   (read the upstream function next to its port)? Name the input.
3. Decision 1 / the DOM view: on a page the renderer produces, can an element's reported `line`, the `N unique DOM IDs`
   count, or a script's text differ from parse5's (e.g. the reader script, the JSON payload scripts, inline SVG in a
   diagram preview, `<noscript>`)?
4. Shorthand side tables (`ExplainerShorthand.Rebind`, `ConditionalWeakTable`s): can a realistic path clone a spec
   after the rebind, so that a diagnostic loses its line or a layout loses its automatic alternative?
5. Patch (`ExplainerPatch.cs`): for an ordinary `patch explainer` run (markdown or JSON replacement of one panel), do the
   diagnostics' `line`, `path` and `input` match upstream's (`patch.mjs` `replacementDiagnostic`, `diagramOrigins`)?
6. Every ASSUMPTION the design depends on (plan A1-A3): name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong page, report or receipt on realistic input, or a crash), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
