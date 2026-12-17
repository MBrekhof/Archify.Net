REVIEW ONLY. Make no file changes, run no state-changing git command, start no processes or builds or tests. Never
open appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out: it is detached at
tag v3.3.5. Read-only git is fine. Do not read C:\Projects\Archify.Net\.claude\worktrees.

# What is reviewed

Card PORT-032 (chain card C14) on branch `repin-335` of C:\Projects\Archify.Net, commits `868562c..a34cf1c`: the port of
upstream archify v3.3.5's verified-repair layer (machine-readable fix edits on failure receipts) to the C# port.
Code-only diff: `docs/reviews/2026-12-16-PORT-032/round-2-implementation.diff` (src, tools, test .cs; the fixture and
golden changes are left out). Per area, a function map from upstream function to port method:
`.superpowers/sdd/2026-12-16-port032/function-map-{a..f}.md` (a architecture, b workflow, c dataflow, d ERD and class,
e sequence and lifecycle, f tree, timeline, waterfall, explainer, finalize).

Key files:
- shared: `src/Archify.Net.Core/Shared/ReferenceRepair.cs` (upstream `renderers/shared/reference-repair.mjs`),
  `Shared/Diagnostics.cs` (`rebaseRepairIndex`, `FixesOmitted`/`DefaultFixes` model `??=` on an omitted
  `supportedFixes`), `RenderContext.ForCandidate`, `Shared/BrandMarks.cs` (`cloneDiagramWithBrandMarks`),
  `Js/Js.cs` (`Js.Sort`, now V8's small-array path below 64 entries);
- per renderer: `Architecture/*`, `Workflow/*`, `Dataflow/DataflowRepairs.cs` and siblings, `Erd/ErdValidation.cs`,
  `Class/ClassRenderer.cs`, `Sequence/SequenceRenderer.cs`, `Lifecycle/LifecycleRenderer.cs`,
  `Tree|Timeline|Waterfall/*Renderer.cs`, `Explainer/Explainer{Prepare,Diagrams,Patch}.cs`, Cli `Finalize` (`Compact`);
- tests and capture: `tests/Archify.Net.Core.Tests/{ReferenceRepairTests,C14ReceiptTests,ParityTests}.cs`,
  `tools/v335-seeds/capture-c14.mjs` + `C14-*.json` (seeds, each captured twice from the real CLI and refused when the
  two receipts differ), `tools/capture-fixtures.mjs` (the v335 diagnostic goldens are now the real CLI's JSON receipts:
  plan decision 10).

The plan: `docs/superpowers/plans/2026-12-16-port032-verified-repair-335.md`; its section "Changes after the plan
review" overrides the rest.

Earlier rounds: `docs/reviews/2026-12-16-PORT-032/round-1-plan-out.md` and `round-1-plan-decisions.md`.

State: the non-browser suites fail only the five accepted rows below; every fault receipt, C14 seed receipt and v335
diagnostic golden matches upstream, supportedFixes included.

Accepted for now, do not report (unless this change makes one worse; then say how):
- `Js.LocaleCompare` versus ICU collation (an existing deviation);
- `Js.Sort` at 64 entries or more keeps a stable OrderBy (V8 merges runs): PORT-035;
- TZ-001 and WB-001 (the two C3 SVG rows, sequence and timeline);
- the skill package re-derivation and the stale `Unclassified_render_failure_names_the_input`: PORT-033;
- unseeded branches found unreachable by realistic input: the sequence segment-label probe accepting a start, the
  single-edit `set /messages/N/y`, the explainer duplicate-id rename filter.

# Be pragmatic

Report only what makes the port print a different SVG, diagnostic, receipt or `supportedFixes`/`verifiedRepair` than
Node for a realistic input (an authored diagram with an ordinary mistake: a misspelt id, a label too long, a viewBox
too small, a crossing, an overlap, a duplicate id). Not wanted: hostile input, NaN, odd unicode, unreachable branches,
style, naming, praise, features deferred to later cards. An empty findings list is the right answer when the change is
sound; do not pad.

Questions:
1. For each finding of round 1 (F1-F3): FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves
   it). Is that test real and does it exercise that path?
2. Pick the repair sites a realistic input reaches most often (endpoint typo, reference bundle, label or node width,
   viewBox size, card-backed label) in two or three renderers and compare port and upstream line by line: candidate
   order, probe budget, which diagnostic becomes primary, the fix text. Name any divergence with the input.
3. `ReferenceProbe.Probe` (ReferenceRepair.cs) against `referenceProbe`: does any gate (schema, contracts, engineering,
   compile, label preservation, legend, artifact check) accept or refuse a candidate differently?
4. Diagnostic mutation: upstream mutates diagnostics in place after they are recorded (`supportedFixes.unshift`,
   `subject.path = …`). Does any port site mutate a copy where upstream mutates the shared object, or the reverse, so
   the attached and recorded diagnostics differ from upstream's?
5. `Js.Sort` below 64 entries (Js.cs): is it V8's `ArrayTimSort` small-array path exactly (CountAndMakeRun, the
   descending-run reversal, BinaryInsertionSort's `order < 0` test)? A consistent comparator must give the old order.
6. Every ASSUMPTION the change depends on (plan A1-A3, and that a probe compile never leaks recorded diagnostics or
   model recorder state into the outer render): name the test that proves it, or say none exists.

Per finding:
- a severity: BLOCKING (a wrong result for realistic input, or a wrong claim the design rests on), SHOULD-FIX or
  ACCEPTED-RISK;
- the port file:line against the upstream file:line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Write findings as soon as you have them; be economical with tool calls.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
