REVIEW ONLY. Make no file changes in either repo, run no state-changing git command, run no dotnet build or test. You MAY run
`node` read-only to settle what upstream returns (import the upstream module by file URL from C:/projects/archify/archify, or a
plain `node -e` for a language question); a script you need goes in
C:\Users\marti\AppData\Local\Temp\claude\s\381571100578\scratchpad\r3\ and nowhere else. Never open
appsettings.Development.json or appsettings.Local.json. In C:\projects\archify never check out, switch branches or
create a worktree: it is checked out at tag v3.3.5; read the older revision with
`git -C C:/projects/archify show v3.2.0:archify/<path>` and `git -C C:/projects/archify diff v3.2.0 v3.3.5 -- archify/<path>`
(for `diagnostics.mjs` add `--text`).

# What is reviewed

An IMPLEMENTATION, final review: the commits `13cc108..725e78e` on branch `repin-335` of C:\Projects\Archify.Net
(`git log --oneline 13cc108..725e78e`, `git diff 13cc108..725e78e -- src tools tests/Archify.Net.Core.Tests`; leave
`tests/fixtures` out of the diff, the fixtures are large generated JSON).

The repo is a C# port (.NET 10) of the Node tool archify (upstream checkout C:\projects\archify, skill root
C:\projects\archify\archify). The bar is output byte-identical to upstream. This card (PORT-020, chain card C2) moves the
shared layer `archify/renderers/shared/` from v3.2.0 to v3.3.5. The plan is
docs/superpowers/plans/2026-12-15-port020-shared-layer-335.md (scope tables, "Not in C2", the C# traps list). The branch
is red by design until the chain ends: renderer goldens fail until their own cards land, so a failing renderer test is not
a finding. A finding is a place where a ported shared function returns something else than the upstream function for
some input, or where the tests cannot tell.

Port file -> upstream file (all under `archify/renderers/shared/` at v3.3.5 unless noted):

| Port | Upstream |
| --- | --- |
| src/Archify.Net.Core/Shared/Arrowhead.cs | arrowhead.mjs (whole) |
| src/Archify.Net.Core/Shared/SvgTags.cs, Shared/JsRegex.Rx.cs | svg-tags.mjs lines 1-78, 95-108, 121-128, 859-905 |
| src/Archify.Net.Core/Shared/RouteCrossings.cs | route-crossings.mjs (whole) |
| src/Archify.Net.Core/Shared/RouteProposalClearance.cs | route-proposal-clearance.mjs (whole) |
| src/Archify.Net.Core/Shared/AutomaticLabels.cs | automatic-labels.mjs, without the options only architecture passes |
| src/Archify.Net.Core/Shared/Legend.cs | legend.mjs |
| src/Archify.Net.Core/Shared/Geometry.cs (diff only) | geometry.mjs |
| src/Archify.Net.Core/Shared/SvgAttrs.cs (diff only) | svg-semantics.mjs |
| src/Archify.Net.Core/Shared/Diagnostics.cs, DiagramLoader.cs, EngineeringProfiles.cs, SchemaValidator.cs, TemplateWriter.cs (diff only) | diagnostics.mjs, load-diagram.mjs, engineering-profiles.mjs, validate-schema.mjs, template.mjs |

JS-semantics helpers live in src/Archify.Net.Core/Js (`Js.Num`, `Js.Hypot`, `Js.Trim`, `Js.ToNumber`, `Js.ParseFloat`,
`Js.ParseInt`, `Js.ToLowerCase`, `Js.Sort`, `JsMath.Cos/Sin/Atan2`, `JsMap`, `JsSet`). `JsRegex.Rx(js, ignoreCase)` turns a
non-`u` JS regex source into a .NET Regex. Tests: tests/Archify.Net.Core.Tests/SharedLayerTests.cs; the Node side of each
fixture is in tools/capture-fixtures.mjs above the line `// --- PORT-020 shared layer:`.

# Earlier rounds, the plan, and what is accepted

- Plan: docs/superpowers/plans/2026-12-15-port020-shared-layer-335.md. Its "Not in C2" table and decision list override
  the surveys.
- Round 1 (plan): docs/reviews/2026-12-15-PORT-020/round-1-plan-out.md and round-1-plan-decisions.md. Read both.
- Round 2 (implementation, another reviewer) exists. Do NOT open any `round-2-*` file: this round must not be anchored on
  it. A finding that repeats one of round 2 is fine.
- One deliberate departure from a round 1 decision: the plan said `automatic-labels.json` would hold recorded
  `placeAutomaticLabels` calls with each function-valued option as an ordered call log. Built instead: 48 generated
  scenes (seeded) under 14 option variants, with the function options as named pure predicates that the C# test
  rebuilds (`odd`, `even`, `lowHalf`, `narrow`, `all`, `none`). Question 6 asks whether that is weaker.
- No assumption register exists for this target; the plan's "Assumptions" section (A1 to A5) stands in for it. Do not
  re-raise A1, A2 or A5 (confirmed in round 1) unless this diff affects them; then say how.
- Accepted for now, do not report (unless this change makes one worse; then say how):
  - the three ACCEPTED-RISK rows of round 1 about `RepositoryEvidence.cs` (unreachable through the schema);
  - `recordDiagnostic`'s `capture` flag (PORT-032, verified repair);
  - everything in the plan's "Not in C2" table, each row with its card (C4 = PORT-022, C9, C11, C12, C14);
  - failing renderer goldens and `ArtifactChecker` tests: their cards are PORT-021 to PORT-033.

Scope: the diff named above against upstream v3.3.5. Not wanted: style, naming, praise, features deferred to later
cards. An empty findings list is the right answer when the change is sound; do not pad.

# Questions

1. For each finding of round 1 that the decisions file marks TAKEN and that concerns code or a fixture (not plan text):
   FIXED / NOT FIXED / OBSOLETE, with evidence (file:line or the test that proves it). Is that test real and does it
   exercise that path? In particular: `route-crossings.json` holds at least six crossings at a command joint with
   coincident tangents and the capture asserts the count; `legend.json` has rows without `fixedViewBox`; every trap the
   round added to the plan's list is handled in the code it concerns.

For questions 2 to 10: read each upstream file next to its port, function by function. For every question name file, line, a concrete input
and the two differing results; "looks fine" needs no text.

2. Arrowhead.cs: for each private function of arrowhead.mjs (`markerAngle`, `matchesSvgNumbers`,
   `hasStandardPolygonPoints`, `hasUnsupportedMarkerEffect`, `decodeCssEscapes`, `splitMarkerStyle`, `markerPresentation`,
   `isZeroOpacity`, `functionalColor`, `literalColor`, `markerPaintColor`, `standardMarkerPaint`,
   `standardPolygonElements`, `clipArrowhead`, `markerViewBoxGeometry`, `markerViewportGeometry`, `markerReference`,
   `markerDefinition`) find an input on which the C# differs. Look at: regex translation (`CSS_DECLARATION` with flags
   `is`, `CSS_STYLE_TOKEN` alternation, `\s` and `\w` meaning in .NET against JS, `$` and `^`); `String.prototype.split`
   with a regex or a string against `Regex.Split` / `string.Split` (empty input, leading separators, captured groups);
   `Array.prototype.at(-1)`/`pop()` on empty arrays; truthiness of `""`, `0`, `NaN`; `Map.get` misses; attribute lookup
   when an attribute is present but empty; the order in which `{ ...geometry, refX, ... }` keys appear; the marker
   iteration when the same id occurs twice or a `<marker>` is nested in another.
3. `standardPolygonElements`: upstream shares ONE `matchAll` iterator between `nextElement` and
   `skipDescriptiveElement`, and a `for...of` over an iterator that is left by `return` CLOSES the iterator (a later
   `for...of` over it yields nothing). Does the C# cursor reproduce that in every path? Name a marker body where they
   differ.
4. SvgTags.cs: `SvgTagsWithViewports`, `ParseSvgLength`, `ParseSvgNumberList`, `HtmlSvgAttrEntries`,
   `DecodeNumericReferences` against the upstream lines listed. Units, percentages with a NaN basis, exponent forms,
   duplicate attributes (first or last wins), attribute names with upper case, unquoted values, a `>` inside a quoted
   value, nested `<svg>` viewports, and numeric references above U+10FFFF or in the surrogate range.
5. RouteCrossings.cs against route-crossings.mjs: the curve/line and curve/curve intersection maths, the tolerance
   constants, the ray sort at a joint (a comparator that is not transitive: does the C# sort visit pairs in V8's order
   for arrays of up to 10 elements and beyond?), `limit` and `consume` handling, the meaning of an `undefined`
   `sourceSegment`.
6. RouteProposalClearance.cs: every early return of `routeInkStaysClear` in upstream order (order matters only where a
   later expression could throw or a callback is called). The endpoint-segment filter compares segments by reference;
   is that preserved when the caller passes the same `PathCommand` object twice? `frame.radius ?? 0` with a NaN or
   negative radius. A `shape: 'line'` frame: upstream computes `Math.min(frame.radius ?? 0, frame.width / 2, ...)` with
   `width` undefined; what does the port do with its `Frame` record there, and can the results differ?
7. AutomaticLabels.cs: is the generated-scene fixture weaker than the recorded-call design of round 1, and for which
   wrong port? Then: with only the options the port accepts, is the result equal to upstream's for every input? The
   port leaves out `coversEndpoint`, `touchesBorder`, `keepsOwner`, `coversRouteStroke`, `searchOwnedBand`, the spine
   preference and the `repairOwnership` branch of `placeLabel`: confirm each is a no-op under its default, or name the
   default that is not. Check the order in which `allowsPlacement`, `requiresPlacement` and `canMove` are called against
   upstream (a caller's callback may have side effects or count calls: check the v3.3.5 callers in
   `archify/renderers/dataflow/dataflow-labels.mjs`).
8. Legend.cs, Geometry.cs, SvgAttrs.cs, Diagnostics.cs, DiagramLoader.cs, EngineeringProfiles.cs, TemplateWriter.cs:
   read the diff against `git -C C:/projects/archify diff v3.2.0 v3.3.5 -- archify/renderers/shared/<file>`. Name an
   upstream change in those files that the diff neither ports nor that the plan assigns to a later card.
9. Tests: for each new test in SharedLayerTests.cs, is there a wrong port that it would pass? In particular a test that
   compares through a lossy conversion (JSON number round trip, `Js.Stringify` of both sides hiding -0 or NaN, a
   predicate rebuilt in C# that differs from the Node one in tools/capture-fixtures.mjs).
10. Anything in the diff that breaks a rule of the repo: an environment variable read as configuration, a hand edit of an
   upstream file, a fixture written by hand instead of by the capture tool.

11. Every ASSUMPTION the implementation depends on (the plan's A1 to A5, and any you find in the code or its comments):
    name the test that proves it, or say none exists.

# Answer format

Per finding:
- a severity: BLOCKING (a wrong claim the port rests on, or a ported function that returns something else than upstream
  on an input a renderer can produce), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong, and the two results;
- a fix;
- VERIFIED or ASSUMPTION.

Then one line per question you found nothing for. No summary of what the code does. Return the findings as your final message (you write no file). A claim about what JS does that you did not run in node
is an ASSUMPTION.

The last line exactly: `BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n`
