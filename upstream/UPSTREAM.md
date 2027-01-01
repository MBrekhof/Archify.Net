# Upstream snapshot
Source: https://github.com/tt-a1i/archify — tag v3.5.0, commit e34325a0509413d9e69b4c7a51ad7d79e6f28ab8 (release 3.5.0), local
checkout C:\projects\archify, copied 2026-12-31 (previously tag v3.3.5, commit 9045d283, copied 2026-12-14; tag v3.2.0, commit
208acba8, copied 2026-10-22; commit c21c31ff, release 3.1.0, copied 2026-10-13).

modules/code-analysis/ is at v3.5.0 as well, copied by its own tool (`node tools/capture-code-analysis-fixtures.mjs --copy`).

Contents are verbatim data, from the skill package root `archify/` unless a path says otherwise:
- schemas/, examples/ (`*.json`), locales/, brand-marks/, references/, assets/template.html;
- viewer/ (the checkout's root `viewer/`);
- LICENSE (Apache-2.0 since v3.3.x), NOTICE, LICENSE-MIT, THIRD_PARTY_NOTICES.md (the four files of the software-notices
  block, `renderers/shared/software-notices.mjs`);
- explainer/reader.js, explainer/reader.css, explainer/image.css and explainer/chunks/*.js (`archify/explainer/`; image.css and
  chunks/ are embedded from PORT-067 on).

The rendered goldens `examples/*.html` are no longer in the skill package. They are the checkout's root `examples/` files
named by the 20 EXAMPLE_TARGETS of `archify/scripts/example-targets.mjs`: the 15 of v3.2.0 plus drilldown-overview.html,
drilldown-platform.html, drilldown-integrations.html, drilldown-api-dataflow.html and drilldown-api-sequence.html.

Derived files (never copied, never edited by hand):
- generated-brand-marks.json: the array literal from renderers/shared/generated-brand-marks.mjs (107 marks; unchanged
  since v3.2.0);
- recipes/scenarios.json: `JSON.stringify(SCENARIO_RECIPES, null, 2)` from recipes/scenarios.mjs, minted by
  tools/capture-cli-fixtures.mjs;
- viewer-gate/settle.js, viewer-gate/metrics.js, explainer-gate/measure-native-previews.js,
  explainer-gate/showcase-reading-contract.js and explainer-gate/measure-public-html.js: written by
  `node tools/capture-gate-scripts.mjs`. The two viewer-gate files are the template literals that
  bin/visual-check-browser.mjs passes to `evaluate`, evaluated with upstream's own REMOVE_UPDATE_NOTICE_SCRIPT,
  visibleInDiagram and inspectNativePrimaryLabels. The three explainer-gate files are the source text of the page
  functions of explainer/browser-check.mjs (what `fn.toString()` gives). No trailing newline. Up to v3.2.0 these were cut
  by line range; that no longer works because the literals interpolate.

Not copied (out of the port's scope, each with its card):
- modules/code-analysis/** (PORT-017), except config/defaults.json, package.json, the five schemas/*.schema.json
  the port embeds (PORT-040), import/vendor/ (PORT-041: the SARIF schema, and the OASIS and CodeQL licenses) and overlay/
  (PORT-042: client/ without drift.*, vendor/three.min.js and its license): copied by
  `node tools/capture-code-analysis-fixtures.mjs --copy`. Two of them are edited for C# and declared languages (PORT-048):
  raw-facts.schema.json (tools/code-analysis-schema-patch.json) and overlay/client/overlay.js (CLIENT_EDITS in the tool).
  overlay/messages.zh-CN.json, overlay/messages.zh-TW.json and overlay/prelude.js are written by the same tool from overlay/i18n.mjs, lib/task-id.mjs and
  lib/verification.mjs;
- story/**, schemas/story-choreography.schema.json, references/story-authoring.md (PORT-018);
- pr/**, schemas/pr-pack.schema.json, references/pr-review.md, examples/checkout-ledger.pr-pack.json (PORT-019).

Changes against the v3.3.5 copy: locales/ja.json moved from examples/locales/; locales/pt-BR.json is new and
examples/locales/fr.partial.json is gone; five example inputs are new (deployment-auto, deployment-grid, web-app-auto,
web-app-grid, tool-approval); viewer/ lost guided-views, node-outline, route-probe, semantic-lens, css/05-lens and css/06-route,
and gained direct-edit, sketch-surface, legend-preview and css/17-direct-edit; references/repository-manual.md,
explainer/image.css and explainer/chunks/ are new; the drawing presets embed the Excalifont font (THIRD_PARTY_NOTICES.md).

Never edit by hand. To update: check out the new tag in C:\projects\archify, re-copy the lists above, run
`node tools/capture-gate-scripts.mjs`, re-run the capture scripts and the parity suite, port the deltas (the PORT-049 plan,
`docs/superpowers/plans/2026-12-31-port049-upstream-350.md`, Task 1). Delete the old folders first: a copy over them keeps
files that upstream deleted.

Dependencies: upstream vendors parse5 7.3.0 (`shared/vendor/html-parser.mjs`; `story/vendor/` up to v3.3.5) and parses HTML with it. The port uses AngleSharp
1.11.1 in its place (PackageReference in `src/Archify.Net.Core/Archify.Net.Core.csproj`, PORT-028 decision D4 (a)); since
PORT-029 only for the one-element fragments of `decodeHtmlText`/`decodeHtmlAttr` (`Shared/HtmlFragments.cs`). Both follow
the WHATWG tokenizer and named-reference table; re-check that on a parse5 bump.
