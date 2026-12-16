# PORT-028 (C10): HTML5 parser spike — parse5 against AngleSharp

Chain card C10 of the re-pin (`docs/superpowers/plans/2026-12-14-port014-upstream-335.md`, decision D4). A spike: no
code lands in `src`. It ends in a question for Martin.

## Why a parser is needed

At v3.3.5, `scripts/check-render-output.mjs` imports `findExplainerMarkup`, `scanDomDiagramMarkup` and
`checkExplainerHtml` from `explainer/check.mjs`. All three build a DOM view with the vendored parse5 7.3.0
(`story/vendor/html-parser.mjs`): `parse(source, { scriptingEnabled, sourceCodeLocationInfo: true })`. So every
artifact check of every page (native diagrams included) runs parse5. The checker is also called inside Core by the
renderers' verifiers (dataflow spread fallback, lifecycle rechecks, the workflow verifier at C14).

What `explainer/check.mjs` reads from the tree (`parseDomView`, `:844-1010`; `findShadowTemplateOffsets`, `:811-842`):
- node kind, `tagName`, `namespaceURI`, attributes with `prefix`, `template.content`;
- `sourceCodeLocation`: `startOffset` / `endOffset` of text and comment nodes, `startTag.startOffset`,
  `startTag.endOffset`, `startTag.startLine` / `startCol`, `endTag.startOffset`, and `null` for implied elements (an
  element without a location and without attributes is not emitted, `:975`);
- the scripting flag (both values: `:1876` parses a second view with scripting off).

## Spike

Both parsers dumped every HTML file in the repository (262: the rendered goldens, explainer pages, checker fixtures,
upstream examples), with scripting on and off: elements in document order with namespace, tag, attributes (prefix,
name, value) and start offset; text nodes with their length; comments. Scripts:
`.superpowers/sdd/2026-12-16-port028/` (`dump-parse5.mjs` on the vendored bundle, `dump-anglesharp.cs` on AngleSharp
1.11.1, `compare.py`, `detail.py`).

Results (identical for scripting on and off):
- **Tree shape:** identical in 261 of 262 files. The one difference is the harness: `File.ReadAllText` drops a BOM
  that Node keeps (`decode-invalid-utf8.html`).
- **Element start offsets:** identical wherever both parsers give one, apart from that same file.
- **Missing in AngleSharp:**
  - no source position for `<svg>` elements (941 of them, the root of every diagram, the element the native checker
    is about);
  - no end offsets at all: no start-tag end, no end tag, no text or comment offsets. `explainer/check.mjs` slices the
    source with each of them (script text, raw open tags, comment text, text-node index);
  - positions for implied `html` / `head` / `body` where parse5 has none, which flips the `emitElement` rule.
- **Dependency upkeep:** AngleSharp 1.3.0 carries an advisory (GHSA-pgww-w46g-26qg, moderate); a Core dependency
  brings that upkeep with it.
- **Not measured:** hostile or malformed HTML. The checker's job includes rejecting such pages, and upstream's checker
  tests feed it many; the two parsers implement the HTML standard at different snapshots.

## Options for D4

- **(a) AngleSharp in Core** (an exception to the no-NuGet rule). The tree matches on real pages, but every end offset
  and the `<svg>` start position would be rebuilt by scanning the source from the start offsets the port gets. That
  is a second, hand-written tokenizer on top of the parser, and parity on odd HTML is unknown.
- **(b) The checker moves out of Core.** Not workable: the renderers call the checker inside Core (dataflow spread
  fallback, lifecycle rechecks, workflow verifier), so library renders would change without it.
- **(c) Port parse5 7.3.0 into Core** (tokenizer, tree construction, open-element stack, active formatting list,
  foreign content, the location mixin). parse5 7.3.0's `dist` is 7,979 lines of JavaScript (tokenizer 2,710, parser
  3,245, `html.js` 523, open-element stack 324; the serializer's 168 are not needed), plus the entities 6.0.1 decoder
  the tokenizer uses for character references.
  Exact offsets and `null` locations by construction; the vendored bundle is the oracle, and this spike's dump is the
  differential test (all repository pages plus upstream's checker test inputs).

**Claude's recommendation: (c).** The checker needs parse5's exact locations, AngleSharp does not expose them, and (b)
breaks the renderers. (c) is the largest of the three, but it is deterministic work with a ready oracle, and Core
stays dependency-free.

**Martin's decision (2026-12-16): (a).** AngleSharp goes into Core, and a hand-written scanner rebuilds the end
offsets and the `<svg>` start positions from the start offsets AngleSharp gives. Parity on odd HTML is not chased
(pragmatic mode): repository pages and upstream's checker test inputs are the bar.

## What waits on D4

C11 (PORT-029, the checker) and C12 (PORT-030, the explainer) both need the parser. C13 (PORT-031, auto layout) does
not, and the chain continues there.
