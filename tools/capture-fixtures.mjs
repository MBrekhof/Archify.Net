#!/usr/bin/env node
// Dev-time only. Captures V8 behaviour and upstream renderer output as fixtures for the C# parity suite.
// Usage: node tools/capture-fixtures.mjs   (from repo root; needs C:\projects\archify at tag v3.5.0, commit e34325a0)
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync, spawnSync } from 'node:child_process';
import { fileURLToPath, pathToFileURL } from 'node:url';
import zlib from 'node:zlib';
import { registerHooks } from 'node:module';

const UP = 'C:/projects/archify/archify';
const ROOT = path.resolve(fileURLToPath(import.meta.url), '..', '..');
const out = (rel) => path.join(ROOT, 'tests', rel);
const write = (rel, value) => { fs.mkdirSync(path.dirname(out(rel)), { recursive: true }); fs.writeFileSync(out(rel), JSON.stringify(value, null, 2) + '\n'); };
const imp = (rel) => import(pathToFileURL(path.join(UP, rel)).href);
// Upstream's CLI builds the renderer environment explicitly (bin/archify.mjs rendererEnv); a stray ARCHIFY_* in the
// developer's shell would change a golden. Strip them for every spawn below.
const cleanEnv = { ...process.env };
for (const k of Object.keys(cleanEnv)) if (k.startsWith('ARCHIFY_')) delete cleanEnv[k];
// The tree renderer of v3.5.0 measures CJK glyphs in Chrome when a showcase tree overflows. The port starts no browser in a
// render (PORT-049 decision 8): every render here runs as on a machine without Chrome, Chromium or Edge.
cleanEnv.ARCHIFY_CHROME = process.env.ARCHIFY_CHROME = path.join(os.tmpdir(), 'archify-no-chrome', 'chrome.exe');
if ((await imp('bin/visual-check-browser.mjs')).findChrome()) throw new Error('findChrome still finds a browser');
// Child mode for the change-marks grid (changeMarksGrid, near the end of the shared layer): print it and stop.
if (process.argv.includes('--change-marks-grid')) { process.stdout.write(JSON.stringify(await changeMarksGrid())); process.exit(0); }

// --- numbers: Number→string, Math.round, toFixed, toPrecision, en-US toLocaleString, hypot ---
const nums = [0, -0, 1, -1, 0.1, 0.5, 1.5, 2.5, -2.5, -0.001, -0.5, -0.004, 0.125, 2.345, 2.355, 999.95, 0.49999999999999994, 1.005,
  123.456, 1e21, 1e20, 2 ** 60, 999999999999999999999, 1e-7, 0.000001, 0.0000001, 0.000001234, 123456789.123, 5e-324,
  1.7976931348623157e308, 100, 999.5, 123456, 99.95, 33.333333333333336, 0.30000000000000004, 3.3, 7.1, 12.75, 0.1 + 0.2,
  1 / 3, 2 / 3, 1234.5678, 0.00012345, 98765.4321, 1234567.891, 1e6];
write('fixtures/js/numbers.json', nums.map((n) => ({
  value: Object.is(n, -0) ? '-0' : n,           // -0 cannot survive JSON; C# test reconstructs it
  str: String(n), round: Math.round(n), fixed2: n.toFixed(2), fixed6: n.toFixed(6), prec3: n.toPrecision(3),
  loc3sig: n.toLocaleString('en-US', { maximumSignificantDigits: 3 }),
  loc2frac: n.toLocaleString('en-US', { maximumFractionDigits: 2 }),
})));
const hypotPairs = [[3, 4], [168.75, 880.93], [0.1, 0.2], [1e-200, 1e-200], [1e200, 1e200], [0, 0], [5, 0], [12.345, 67.891], [1, 1], [100.5, 0.25]];
write('fixtures/js/hypot.json', hypotPairs.map(([a, b]) => ({ a, b, hypot: Math.hypot(a, b), str: String(Math.hypot(a, b)) })));
// JS Number(string) and Number.parseFloat(string) (check-render-output.mjs uses both)
const numStrings = ['12px', '', ' 42 ', '0x1f', 'Infinity', '-Infinity', '1e3', '.5', '5.', 'abc', '1_000', '\u00a012', '12\u2028', '+3', '-0', '1e', '0b101', '  -7.25e-1foo'];
write('fixtures/js/to-number.json', numStrings.map((s) => ({ s, number: String(Number(s)), parseFloat: String(Number.parseFloat(s)) })));

// --- sort: default (string) sort, stability, fractional comparators ---
const words = ['b', 'a', 'B', 'A', 'ä', 'z', '10', '9', '1', 'node-10', 'node-9', 'Zebra', 'apple', '', ' ', 'é', 'e'];
write('fixtures/js/sort.json', {
  words,
  defaultSorted: [...words].sort(),
  localeCompare: words.map((a) => words.map((b) => a.localeCompare(b))),
  stable: [{ k: 1, v: 'a' }, { k: 0, v: 'b' }, { k: 1, v: 'c' }, { k: 0, v: 'd' }, { k: 1, v: 'e' }].sort((x, y) => x.k - y.k).map((o) => o.v),
  // routing.mjs comparators return fractional deltas (e.g. 0.5); truncating them to int would make elements compare equal.
  fractional: [{ k: 1.25, v: 'a' }, { k: 0.75, v: 'b' }, { k: 1.0, v: 'c' }, { k: 0.5, v: 'd' }, { k: NaN, v: 'e' }].sort((x, y) => x.k - y.k).map((o) => o.v),
});

// --- stringify: escaping of control chars, <>&, non-ASCII, U+2028, nesting, indent. (Lone surrogates: C#-side literal test, JSON cannot carry them.) ---
const samples = ['plain', 'a"b\\c', '\u0000\u001f\u007f', '<script>&\'', 'é漢字😀', 'line\nbreak\ttab\r\b\f', 'ls\u2028ps\u2029',
  { b: 1, a: [0.1, null, true, false], nested: { z: 'ok', y: [], w: {} } }];
write('fixtures/js/stringify.json', samples.map((s) => ({ input: s, compact: JSON.stringify(s), indented: JSON.stringify(s, null, 2) })));

// --- strings: trim, \s, replace-first with $& ---
const ws = ['\ufeffx\ufeff', '\u0085x\u0085', ' x ', '\u00a0x\u00a0', '\u2028x', '\tx\n', '\u3000x'];
write('fixtures/js/strings.json', { trim: ws.map((s) => [s, s.trim()]), isSpaceRegex: ws.map((s) => [s, /^\s/.test(s)]),
  replaceFirst: ['a-b-c'.replace('-', () => '$&'), 'a-b-c'.replace('-', '$&$&')] });

// --- schema errors: ajv oracle (keyword, instancePath) sets for a battery of mutations, via upstream's generated validators ---
const validators = await imp('renderers/shared/generated-validators.mjs');
const EXD = path.join(UP, 'examples');
const load = (f) => JSON.parse(fs.readFileSync(path.join(EXD, f), 'utf8'));
const mutations = [
  ['workflow', 'agent-tool-call.workflow.json', 'extra-property', (d) => { d.nodes[0].colour = 'red'; }],
  ['sequence', 'cache-miss-request.sequence.json', 'missing-schema-version', (d) => { delete d.schema_version; }],
  ['workflow', 'agent-tool-call.workflow.json', 'id-digit', (d) => { d.nodes[0].id = '1user'; }],
  ['workflow', 'agent-tool-call.workflow.json', 'id-trailing-newline', (d) => { d.nodes[0].id = 'abc\n'; }],
  ['architecture', 'web-app.architecture.json', 'size-zero', (d) => { d.components[0].size = [0, 60]; }],
  ['architecture', 'web-app.architecture.json', 'size-three-items', (d) => { d.components[0].size = [10, 20, 30]; }],
  ['workflow', 'agent-tool-call.workflow.json', 'card-dot-enum', (d) => { d.cards[0].dot = 'purple'; }],
  ['architecture', 'web-app.architecture.json', 'brand-85-codepoints', (d) => { d.components[0].brand = '👨‍👩‍👧'.repeat(17); }],
  ['architecture', 'web-app.architecture.json', 'brand-object-bad', (d) => { d.components[0].brand = { url: 'not a url', sha256: 'xyz' }; }],
  ['architecture', 'web-app.architecture.json', 'translations-bad-key', (d) => { d.meta.locale = 'es'; d.meta.translations = { 'Bad.key': 'x' }; }],
  ['architecture', 'web-app.architecture.json', 'output-emoji', (d) => { d.meta.output = 'out/😀.html'; }],
  ['architecture', 'web-app.architecture.json', 'output-dotdot', (d) => { d.meta.output = '../x.html'; }],
  ['architecture', 'web-app.architecture.json', 'components-empty', (d) => { d.components = []; }],
  ['architecture', 'web-app.architecture.json', 'valid', () => {}],
];
write('fixtures/js/schema-errors.json', mutations.map(([type, file, name, mutate]) => {
  const d = load(file); mutate(d);
  const ok = validators[type](d);
  return { type, name, input: d, valid: ok, errors: ok ? [] : validators[type].errors.map((e) => [e.keyword, e.instancePath]).sort() };
}));

// --- text units ---
const { textUnits, renderSemanticSigil, renderDefinitions } = await imp('renderers/shared/utils.mjs');
const texts = ['', 'ascii', 'Ünïcödé', '漢字', 'ｶﾅ halfwidth', '한글', '✅ done', '⚡', 'e\ufe0f', '漢\ufe0e', '😀', '👨‍👩‍👧', '\ufe0f', 'a\u200db'];
write('fixtures/js/text-units.json', texts.map((t) => ({ text: t, units: textUnits(t) })));
write('fixtures/js/sigils.json', { defs: renderDefinitions(), defsExtra: renderDefinitions('<x/>'),
  sigils: ['frontend', 'backend', 'database', 'cloud', 'security', 'messagebus', 'external', 'start', 'decision', 'unknown'].map((k) =>
    ({ kind: k, svg: renderSemanticSigil(k, { x: 10.5, y: 3 }), iconClock: renderSemanticSigil(k, { x: 0, y: 0, icon: 'clock' }), none: renderSemanticSigil(k, { x: 0, y: 0, icon: 'none' }) })) });

// --- geometry: pure functions with representative inputs (signatures from geometry.mjs:28-84, 1351, 1818-1839) ---
const g = await imp('renderers/shared/geometry.mjs');
const tf = await imp('renderers/shared/text-fit.mjs');
const dr = await imp('renderers/shared/desktop-readability.mjs');
const spa = await imp('renderers/shared/svg-path-analysis.mjs');
// v3.3.5 additions (PORT-020). JSON drops `control: undefined` and `nextSourceSegment: undefined`, as the C# side does.
const morePolylines = [[], [[1, 2]], [[0, 0], [10, 0]], [[0, 0], [3, 0], [3, 40]], [[0, 0], [50, 0], [50, 0], [50, 30]], [[0, 0], [60, 0], [60, 1.5], [120, 1.5]],
  [[0, 0], [40, 30], [90, 30], [90, -20], [10, -20], [10, 60]]];
const widthTexts = [...texts, 'A:B (12.5%)', 'e\u0301', 'Ünïcödé 0123', '漢字ABC', '·-/|', 'UPPER lower', '\u200bzero\u2060width', '12:30 UTC+08:00'];
const viewBoxes = [[960, 540], [1600, 900], [2400, 600], [3200, 900], [5000, 1000], [0, 0], [1800, 1200]];
const pathStrings = ['M 0 0 L 10 0', 'M 0 0 L 10 10', ' M 0 0 L 10 10 ', 'M0 0 L10 10', 'M 0 0 L 10 0 L 10 10', 'M 0 0 L 10 0.005', 'M 0 0 L 4 0 Q 8 0 8 4 L 8 20',
  'M 0 0 L 5 5 L 5 20', 'M 0 0 H 10 V 10', 'M 0 0 L 10 0 Z M 20 20 L 30 31', 'M 0 0 C 1 1 2 2 3 3', 'M 1e1 -2.5 L +3 .5', 'M 0 0 L 10 ten', ''];
const rects = [{ x: 0, y: 0, width: 100, height: 50 }, { x: 50, y: 25, width: 100, height: 50 }, { x: 200, y: 0, width: 10, height: 10 }];
// segment helpers take { start, end } objects (geometry.mjs:45-66), never [p1, p2] arrays
const segs = [[[0, 0], [300, 60]], [[10, 10], [10, 40]], [[-5, 25], [150, 25]], [[0, 0], [0, 0]], [[100, 0], [100, 50]]].map(([start, end]) => ({ start, end }));
const polylines = [[[0, 0], [100, 0], [100, 100]], [[10, 10], [10, 10], [50, 10], [50, 90.5]], [[0, 0], [33.3333, 66.6667], [100, 0]],
  [[0, 0], [40, 0], [40, 40], [80, 40], [80, 80]], [[12.345678, 0.1], [12.345678, 99.9]]];
write('fixtures/js/geometry.json', {
  rectsOverlap: rects.flatMap((a) => rects.flatMap((b) => [[a, b, 0, g.rectsOverlap(a, b)], [a, b, 10, g.rectsOverlap(a, b, 10)]])),
  segmentIntersectsRect: segs.flatMap((s) => rects.flatMap((r) => [[s, r, 0, g.segmentIntersectsRect(s, r)], [s, r, 4, g.segmentIntersectsRect(s, r, 4)]])),
  segmentRectClearance: segs.flatMap((s) => rects.map((r) => [s, r, g.segmentRectClearance(s, r)])),
  polylinePath: polylines.map((p) => [p, g.polylinePath(p)]),
  roundedPath: polylines.flatMap((p) => [[p, 8, g.roundedPath(p, 8)], [p, 3.5, g.roundedPath(p, 3.5)]]),
  normalizeRoutePoints: polylines.map((p) => [p, g.normalizeRoutePoints(p)]),
  routePointsValue: polylines.map((p) => [p, g.routePointsValue(p)]),
  fittedNodeFontSize: texts.map((t) => [t, tf.fittedNodeFontSize(t, 120, 9, 6), tf.minimumNodeTextWidth(t, 6), tf.availableNodeTextWidth(120)]),
  polylineSegments: [...polylines, ...morePolylines].map((p) => [p, g.polylineSegments(p)]),
  roundedPathSegments: [...polylines, ...morePolylines].flatMap((p) => [8, 3.5, 0].map((r) => [p, r, g.roundedPathSegments(p, r), p.length ? g.roundedPath(p, r) : null])),
  hasAuthoredLabelPlacement: [{}, { labelAt: [1, 2] }, { labelAt: null }, { labelDx: 0 }, { labelDy: -3 }, { labelSegment: 1 }, { label: 'x', route: 'straight' }, null]
    .map((edge) => [edge, g.hasAuthoredLabelPlacement(edge)]),
  renderedTextWidth: widthTexts.map((t) => [t, tf.minimumRenderedTextWidth(t, 12), tf.minimumRenderedTextWidth(t, 10.5, { tabularDigits: true }),
    tf.conservativeHeaderTextWidth(t, 12), tf.conservativeHeaderTextWidth(t, 10.5, { bold: true })]),
  maxWideReaderCanvasWidth: [6, 7.5, 9, 10, 12.3].map((px) => [px, dr.maxWideReaderCanvasWidth(px)]),
  meetsDesktopReadabilityFloor: viewBoxes.flatMap((box) => [6, 7.5, 10, 12].flatMap((source) => [6, 10].map((requested) =>
    [box, source, requested, dr.meetsDesktopReadabilityFloor(box, source, requested)]))),
  svgPathIsOrthogonal: pathStrings.map((d) => [d, spa.isDirectStraightPath(d), spa.svgPathIsOrthogonal(d), spa.svgPathIsOrthogonal(d, { authoredStraight: true })]),
});
const diag = await imp('renderers/shared/diagnostics.mjs');
write('fixtures/js/diagnostics.json', {
  duplicateDeclarations: [['architecture', 'components', ['a', 'b', 'a']], ['erd', 'entities', ['x', 'x', 'x']], ['class', 'types', ['a', 'b', 'c']],
    ['lifecycle', 'states', []], ['sequence', 'participants', ['a', 'A', 'a', 'b', 'A']], ['dataflow', 'nodes', ['constructor', '__proto__', 'constructor', '__proto__']]]
    .map(([type, collection, ids]) => [type, collection, ids,
      diag.duplicateDeclarationDiagnostics(type, collection, ids.map((id) => ({ id })), (id) => `Duplicate ${collection} id "${id}".`)]),
});
// Load gates and diagram semantics. A thrown gate is recorded as { message, diagnostics } (error.archifyDiagnostics), a pass as null.
const ds = await imp('renderers/shared/diagram-semantics.mjs');
const ep = await imp('renderers/shared/engineering-profiles.mjs');
const { validateSchema } = await imp('renderers/shared/validator.mjs');
const gate = (fn) => { try { fn(); return null; } catch (e) { if (!e.archifyDiagnostics) throw e; return { message: e.message, diagnostics: e.archifyDiagnostics }; } };
const rel = (type, collection, items) => [type, { [collection]: items }];
const contractCases = [
  rel('architecture', 'connections', [{ id: 'a' }, { id: 'b' }, { id: 'a' }]), rel('workflow', 'edges', [{ id: 'x' }, { id: 'x' }, { id: 'x' }]),
  rel('sequence', 'messages', [{ id: 'm' }, { id: 'm', payload: { summary: 's' } }]), rel('dataflow', 'flows', [{ id: 'f' }, {}, { id: '' }, { id: null }, { id: 'f' }]),
  rel('lifecycle', 'transitions', [{ id: 'a' }, { id: 'b' }, { id: 'b' }, { id: 'a' }]), rel('erd', 'relationships', [{ id: 'r' }, { id: 'R' }, { id: 'r' }]),
  rel('class', 'relationships', [{ id: 'a b' }, { id: 'a b' }]), rel('tree', 'nodes', [{ id: 'a' }, { id: 'a' }]), rel('architecture', 'connections', []),
  rel('sequence', 'messages', [{ from: 'a', to: 'b', payload: { summary: 's' } }, { id: ' ', from: 'a', payload: {} }, { id: 'ok', payload: { summary: 's' } }, { payload: null }]),
  rel('dataflow', 'flows', [{ from: 'x', to: 'y', payload: { summary: 's' } }]), rel('workflow', 'edges', [{ payload: { summary: 's' } }]),
];
const collectCases = [
  ['architecture', { components: [{ id: 'a', explanation: ' why ' }, { id: 'b', explanation: '   ' }, { id: 'c' }, { id: 'd', explanation: 7 }, { id: 'a', explanation: 'again' }] }],
  ['workflow', { nodes: [{ id: 'n', explanation: 'x' }] }], ['tree', { nodes: [{ id: 'n', explanation: 'x' }] }], ['lifecycle', { states: [{ id: 's' }] }], ['erd', {}],
  ['sequence', { messages: [{ id: 'req', payload: { summary: 'a', fields: [{ name: 'x' }] } }, { id: 'res', variant: 'return', payload: { summary: 'b', role: 'own' } }, { id: 'none' },
    { id: 'falsy', payload: null }] }],
  ['dataflow', { flows: [{ id: 'f1', variant: 'return', payload: { summary: 's' } }] }], ['workflow', { edges: [{ id: 'e', payload: { summary: 's' } }] }], ['sequence', { messages: [] }],
];
const malformedRoots = [
  { meta: { title: 'ok\u0000bad' } }, { nodes: [{ label: 'x\ud800' }, { label: '\udc00y' }, { label: '😀 fine' }, { label: '\ud83d\ud83d\ude00' }] },
  { 'a/b': { 'c~d': '\u0000' }, list: ['fine', ['\udfff']] }, { deep: { first: '\ud800', second: '\u0000' }, tail: '\u0000\ud800' }, { clean: 'text', n: 1, t: true, z: null },
];
const falseSchema = load('web-app.architecture.json'); falseSchema.layout = { mode: 'auto' }; falseSchema.components[0].row = 1;
const showcase = (meta) => ({ meta, nodes: [{ id: 'a', label: 'bad\u0000' }] });
write('fixtures/js/load-gates.json', {
  contracts: contractCases.map(([type, diagram]) => [type, diagram, gate(() => ds.validateCrossCollectionContracts(type, diagram))]),
  collect: collectCases.map(([type, diagram]) => [type, diagram, ds.collectExplanations(type, diagram), ds.collectPayloads(type, diagram)]),
  malformedText: malformedRoots.map((root) => [root, ep.malformedTextDiagnostics(root, 'source/malformed-text', (at) => ({ diagramType: 'workflow', path: at }))]),
  showcase: [[showcase({ quality_profile: 'showcase' }), null], [showcase({ quality_profile: 'standard' }), null], [showcase({}), 'showcase'], [showcase({}), null],
    [showcase({ quality_profile: 'showcase' }), 'standard'], [{ meta: { quality_profile: 'showcase' }, nodes: [{ id: 'a', label: 'fine' }] }, null]]
    .map(([diagram, override]) => [diagram, override, gate(() => ep.validateShowcaseSourceText('workflow', diagram, override))]),
  falseSchema: [falseSchema, gate(() => validateSchema('architecture', falseSchema))],
});
const sem = await imp('renderers/shared/svg-semantics.mjs');
const hrefs = ['child.html', ' child.html ', 'a.html?x=1&y=2#frag', 'a.html#', 'a.html?', '../a.html', 'dir/a.html', 'https://x/a.html', '//x/a.html', '.a.html', '_a.html', 'a.htm',
  'a.HTML', 'a.html\n', 'a.html?q=é', 'a b.html', '', 'x'.repeat(507) + '.html', 'x'.repeat(508) + '.html', 'a.html?a=b?c#d#e', 'A-b_c.9.html', 7, null];
const drillRaw = [null, [], 'x', [{ href: 'a.html', label: 'A' }], [{ href: ' a.html ', label: ' A ', diagram_type: ' workflow ' }, { href: 'b.html', label: 'B', diagram_type: ' ' }],
  [{ href: '../a.html', label: 'A' }, null, 'text', { href: 'b.html' }, { label: 'C' }, { href: 'c.html', label: '' }, { href: 'd.html', label: 'D', extra: 1 }],
  [{ href: 'a.html', label: 7, diagram_type: 3 }, { href: 'a.html', label: 'again' }]];
const drillNodes = [{}, { href: 'a.html' }, { href: 'a.html', label: 'Named' }, { href: 'Child.HTML' }, { href: 'deep.html?x=1#y', label: '  ' }, { href: '../a.html', label: 'x' },
  { href: 'a.html', drilldowns: [{ href: 'b.html', label: 'B' }] }, { href: 'a.html', drilldowns: [{ href: '../b.html', label: 'B' }] }, { href: ' a.b.html ', label: null }];
const marks = [{ x: 10, y: 20, width: 100, height: 40 }, { x: 0.5, y: -3.25, width: 33.3, height: 11 }, { x: 1, y: 2, width: 3 }, null, { x: 1, y: 2, width: NaN, height: 4 }];
const focusMeta = [{}, { href: 'a.html' }, { drilldowns: [{ href: 'a.html', label: 'A & "B"' }, { href: 'b.html', label: '<C>', diagram_type: 'erd' }], kind: 'service' },
  { href: 'a.html', sublabel: 'sub', brand: 'Brand' }, { href: 'bad/a.html' }];
const rootMeta = [{}, { parentHref: 'parent.html' }, { parentHref: ' parent.html?from=x#y ' }, { parentHref: '../parent.html' }, { parentHref: '' }, { parentHref: 'p.html', engineering_profile: 'deployment-ownership', quality_profile: 'showcase' }];
write('fixtures/js/svg-semantics.json', {
  isSiblingHtmlHref: hrefs.map((h) => [h, sem.isSiblingHtmlHref(h)]),
  normalizeDrilldowns: drillRaw.map((r) => [r, sem.normalizeDrilldowns(r)]),
  resolveNodeDrilldowns: drillNodes.map((n) => [n, sem.resolveNodeDrilldowns(n)]),
  wrapSingleChildAnchor: [[], [{ href: 'a.html?x=1&y=2', label: 'A "q" <b>' }], [{ href: 'a.html', label: 'A' }, { href: 'b.html', label: 'B' }], null].map((t) => [t, sem.wrapSingleChildAnchor('<g>node</g>', t)]),
  renderDrilldownMark: marks.map((b) => [b, sem.renderDrilldownMark(b)]),
  focusNodeAttrs: focusMeta.map((m) => [m, sem.focusNodeAttrs('n1', 'Node & one', m, undefined)]),
  svgRootAttrs: rootMeta.map((m) => [m, sem.svgRootAttrs(m, undefined, '')]),
});
// geometry.mjs behaviour new at v3.3.5. Callbacks are named in the row and rebuilt by the C# test.
const fitsBy = { never: () => () => false, below: (obstacle) => (_x, y) => y > obstacle.y, evenX: () => (x) => Math.round(x) % 2 === 0 };
const fixScenes = [
  { name: 'free', labelRect: { x: 100, y: 100, width: 60, height: 14, relation: {} }, lx: 130, ly: 110, obstacle: { id: 'api', x: 90, y: 95, width: 80, height: 30 }, viewBox: [400, 300] },
  { name: 'no-vertical-room', labelRect: { x: 100, y: 20, width: 60, height: 14, relation: {} }, lx: 130, ly: 30, obstacle: { id: 'api', x: 90, y: 10, width: 80, height: 40 }, viewBox: [400, 60] },
  { name: 'too-wide', labelRect: { x: 0, y: 100, width: 500, height: 14, relation: {} }, lx: 250, ly: 110, obstacle: { id: 'api', x: 90, y: 95, width: 80, height: 30 }, viewBox: [400, 300] },
  { name: 'neighbour-below', labelRect: { x: 100, y: 100, width: 60, height: 14, relation: {} }, lx: 130, ly: 110, obstacle: { id: 'api', x: 90, y: 95, width: 80, height: 30 }, viewBox: [400, 300],
    obstacles: [{ id: 'api', x: 90, y: 95, width: 80, height: 30 }, { id: 'db', x: 90, y: 128, width: 80, height: 30 }] },
  { name: 'authored-offsets', labelRect: { x: 340.4, y: 100, width: 70, height: 27, relation: { labelDx: 3.4, labelDy: -2.5 } }, lx: 375.4, ly: 118, obstacle: { id: 'q', x: 300, y: 90, width: 90, height: 50 }, viewBox: [400, 300] },
  { name: 'authored-labelAt', labelRect: { x: 100, y: 100, width: 60, height: 14, relation: { labelAt: [130, 110] } }, lx: 130, ly: 110, obstacle: { id: 'api', x: 90, y: 95, width: 80, height: 30 }, viewBox: [400, 300] },
  { name: 'grazing-neighbour', labelRect: { x: 100, y: 100, width: 60, height: 14, relation: {} }, lx: 130, ly: 110, obstacle: { id: 'api', x: 90, y: 95, width: 80, height: 30 }, viewBox: [400, 300],
    obstacles: [{ id: 'api', x: 90, y: 95, width: 80, height: 30 }, { id: 'db', x: 159, y: 130, width: 80, height: 30 }, { id: 'ui', x: 20, y: 60, width: 81.5, height: 20 }] },
  { name: 'four-number-viewbox', labelRect: { x: -4.5, y: 100, width: 60, height: 14, relation: { labelDx: 0.2 } }, lx: 25.5, ly: 110, obstacle: { id: 'api', x: 0, y: 95, width: 80, height: 30 }, viewBox: [10, 10, 400, 300] },
];
// v3.5.0: slots of 14 px and a little more beside the obstacle, too tight for the padded edit but not for the flush one.
const tight = (name, ...blockers) => ({ ...fixScenes[0], name, obstacles: [fixScenes[0].obstacle, ...blockers.map(([id, y, height]) => ({ id, x: 90, y, width: 80, height }))] });
fixScenes.push(tight('tight-below', ['db', 140, 30], ['ui', 60, 34]), tight('tight-above', ['db', 128, 30], ['ui', 50, 30.5]), tight('tight-neither', ['db', 128, 30], ['ui', 60, 34]),
  tight('tight-past-blocker', ['db', 120, 8], ['db2', 144, 30], ['ui', 60, 34]), tight('tight-past-tall-blocker', ['db', 120, 12], ['db2', 160, 30], ['ui', 60, 34]));
const fixOptions = [{}, { strictObstacles: true }, { exactOnly: true }, { fits: 'never' }, { fits: 'below' }, { fits: 'evenX', strictObstacles: true },
  { repairs: 'none' }, { repairs: 'absolute' }, { repairs: 'relative' }, { repairs: 'all', fits: 'never' }, { repairs: 'low' }];
const repairsBy = { none: () => false, absolute: (edit) => 'labelAt' in edit, relative: (edit) => !('labelAt' in edit), all: () => true, low: (edit) => (edit.labelAt ? edit.labelAt[1] > 110 : edit.labelDy < 0) };
const labelFix = fixScenes.flatMap((scene) => fixOptions.map((options) => {
  const { fits, repairs, ...plain } = options;
  const args = [scene.labelRect, scene.lx, scene.ly, scene.obstacle, 'component', scene.viewBox, scene.obstacles];
  return { ...scene, options, out: g.measureLabelObstacleFix(...args, { ...plain, ...(fits ? { placementFits: fitsBy[fits](scene.obstacle) } : {}), ...(repairs ? { repairFits: repairsBy[repairs] } : {}) }),
    suggest: g.suggestLabelObstacleFix(...args) };
}));
write('fixtures/js/label-fix.json', labelFix);

const recorded = (run) => { const diagnostics = []; const problems = diag.withIsolatedDiagnosticRecording(run, { capture: true, diagnostics }); return { problems, diagnostics }; };
const pathOf = (relation) => (relation.pts ? { points: relation.pts } : null);
const clearanceScenes = [{ labelAt: [100, 46] }, { labelAt: [100, 46], labelDx: 0 }, { labelAt: [100, 46], labelSegment: 1 }, { labelAt: null }, { labelDy: 2 }, {}].map((knobs) => {
  const relations = [{ from: 'a', to: 'b', label: 'reads', pts: [[0, 0], [200, 0]], ...knobs }, { id: 'other', from: 'c', to: 'd', pts: [[0, 50], [200, 50]] }];
  const labels = [{ relation: relations[0], relationIndex: 0, label: 'reads', x: 80, y: 36, width: 40, height: 12, lx: 100, ly: 46 }];
  return [relations, labels.map(({ relation, ...rest }) => rest), recorded(() => g.cleanLabelRouteClearanceProblems({ relations, labels, endpointIds: new Set(['a', 'b', 'c', 'd']),
    pathFor: pathOf, diagramType: 'architecture', relationCollection: 'connections', profile: 'showcase', profileIsAuthoritative: true }))];
});
const spreadBoxes = [{ id: 'hub', x: 200, y: 200, width: 120, height: 80 }, { id: 'n1', x: 0, y: 0, width: 80, height: 40 }, { id: 'n2', x: 0, y: 120, width: 80, height: 40 },
  { id: 'n3', x: 0, y: 240, width: 80, height: 40 }, { id: 'n4', x: 0, y: 360, width: 80, height: 40 }, { id: 't1', x: 220, y: 0, width: 80, height: 40 }, { id: 't2', x: 360, y: 0, width: 80, height: 40 }]
  .map((box) => ({ ...box, cx: box.x + box.width / 2, cy: box.y + box.height / 2 }));
const orderBy = { rank: (relation) => relation.rank, sourceOnly: (relation, end) => (end === 'source' ? relation.rank : null),
  leftOnly: (relation, _end, side) => (side === 'left' && relation.rank !== undefined ? -relation.rank : undefined) };
const spreadRelations = [
  [{ from: 'n1', to: 'hub', rank: 3 }, { from: 'n2', to: 'hub', rank: 2 }, { from: 'n3', to: 'hub', rank: 1 }, { from: 'n4', to: 'hub', rank: 0 }],
  [{ from: 'hub', to: 't1', rank: 2, id: 'b' }, { from: 'hub', to: 't2', rank: 2, id: 'a' }, { from: 'n1', to: 'hub' }, { from: 'n2', to: 'hub', rank: -1 }],
];
const spreadRows = spreadRelations.flatMap((relations) => [null, 'rank', 'sourceOnly', 'leftOnly'].map((order) => {
  const ports = g.automaticPortSpread(relations, new Map(spreadBoxes.map((box) => [box.id, box])), order ? { orderFor: orderBy[order] } : {});
  return [relations, order, relations.map((relation) => { const p = ports.get(relation); return p ? { from: p.from ?? null, to: p.to ?? null } : null; })];
}));
const visibleRows = [
  [{ from: 'a', to: 'b', pts: [[0, 0], [100, 100]] }, { from: 'c', to: 'd', pts: [[0, 100], [100, 0]] }],
  [{ from: 'a', to: 'b', pts: [[0, 0], [100, 0]] }, { from: 'c', to: 'd', pts: [[0, 50], [100, 50]] }],
  [{ from: 'a', to: 'b', pts: [[0, 0], [100, 100]], hidden: true }, { from: 'c', to: 'd', pts: [[0, 100], [100, 0]] }],
  [{ from: 'a', to: 'b', pts: [[0, 0], [100, 0]] }, { from: 'c', to: 'd', pts: [[0, 50], [100, 50]] }, { from: 'e', to: 'f', pts: [[0, 0], [100, 100]] }],
].flatMap((relations) => [true, false].map((visible) => [relations, visible, recorded(() => g.cleanCrossingProblems({ relations, endpointIds: new Set(['a', 'b', 'c', 'd', 'e', 'f']), pathFor: pathOf,
  diagramType: 'class', relationCollection: 'relationships', profile: 'showcase', profileIsAuthoritative: true,
  ...(visible ? { visiblePathFor: ({ points }, relation) => (relation.hidden ? null : points),
    // a stand-in for route-crossings.mjs: rows that start at the same height "cross" at a fixed point
    visibleCrossingFor: (left, right) => (left[0][1] === right[0][1] ? { point: [(left[1][0] + right[1][0]) / 4, 5], leftSegment: 0, rightSegment: 1 } : undefined) } : {}) }))]));
write('fixtures/js/geometry-problems.json', { labelRouteClearance: clearanceScenes, portSpread: { boxes: spreadBoxes, rows: spreadRows }, visibleCrossings: visibleRows });
// legend.mjs at v3.3.5: the width repair, the fixed-viewBox height repair and the readable-axis search. Callbacks are named
// in the row and rebuilt by the C# test.
const lg = await imp('renderers/shared/legend.mjs');
const legendEntries = [{ kind: 'service', label: 'Service' }, { kind: 'long', label: 'A very long legend label that cannot fit' }, { kind: 'longest', label: 'The longest legend label of this whole diagram' },
  { kind: 'db', label: 'Database', interactive: true }];
const failure = (run) => { try { run(); return null; } catch (e) { if (!e.archifyDiagnostics) throw e; return { message: e.message, diagnostics: e.archifyDiagnostics }; } };
const widthRepairs = {
  none: undefined,
  empty: () => ({}),
  widest: ({ widestEntry, minimumWidth, availableWidth, overflowingEntries }) => ({ entry: widestEntry, subject: { repair: 'viewBox' },
    evidence: { minimumWidthPx: minimumWidth, overflowing: overflowingEntries.map((entry) => entry.kind), availableWidthPx: availableWidth + 0.5 }, supportedFixes: ['widen the axis'] }),
  fixesOnly: ({ entry }) => ({ supportedFixes: [`shorten ${entry.kind}`, 'or widen'] }),
};
const heightCases = [
  { name: 'no-fixed-viewbox', layout: { minTitleY: 320 } },
  { name: 'no-fixed-viewbox-overlap', layout: { obstacles: [{ kind: 'relationship-label', x: 20, y: 300, width: 80, height: 20 }] } },
  { name: 'fixed', layout: { minTitleY: 320, fixedViewBox: [800, 360] } },
  { name: 'fixed-overlap-rect', layout: { fixedViewBox: [800, 360], obstacles: [{ kind: 'relationship-label', x: 20, y: 300.5, width: 80, height: 20 }, { kind: 'relationship-label', x: 400, y: 100, width: 80, height: 20 }] } },
  { name: 'fixed-overlap-segment', layout: { fixedViewBox: [800, 360], minTitleY: 100, obstacles: [{ kind: 'relationship-segment', start: [0, 310], end: [700, 322.4] }] } },
  { name: 'showcase-tall', layout: { minTitleY: 320, fixedViewBox: [800, 900], qualityProfile: 'showcase' } },
  { name: 'showcase-tall-architecture', layout: { minTitleY: 320, fixedViewBox: [800, 900], qualityProfile: 'showcase', diagramType: 'architecture' } },
  { name: 'showcase-tall-removable', layout: { minTitleY: 320, fixedViewBox: [800, 900], qualityProfile: 'showcase' }, canRemove: true },
  { name: 'showcase-tall-not-removable', layout: { minTitleY: 320, fixedViewBox: [800, 900], qualityProfile: 'showcase' }, canRemove: false },
  { name: 'showcase-unreadable-text', layout: { minTitleY: 320, fixedViewBox: [2400, 360], qualityProfile: 'showcase', fixedMinimumTextPx: 9 }, canRemove: true },
  { name: 'standard-unreadable-text', layout: { minTitleY: 320, fixedViewBox: [2400, 360], qualityProfile: 'standard', fixedMinimumTextPx: 9 } },
  { name: 'verify-rejects', layout: { minTitleY: 320, fixedViewBox: [800, 360] }, verify: 'never', canRemove: true },
  { name: 'verify-accepts-even', layout: { minTitleY: 320, fixedViewBox: [800, 360] }, verify: 'even' },
  { name: 'failure-callback', layout: { minTitleY: 320, fixedViewBox: [800, 360] }, onFailure: true },
  { name: 'failure-callback-rejected', layout: { minTitleY: 320, fixedViewBox: [800, 360] }, verify: 'never', onFailure: true },
];
const verifyBy = { never: () => false, even: (height) => height % 2 === 0 };
const canvasBy = {
  always: (width, overhead) => ({ viewBox: [width + overhead, 400], legendFits: true }),
  never: (width, overhead) => ({ viewBox: [width + overhead, 400], legendFits: false }),
  from900: (width, overhead) => ({ viewBox: [width + overhead, 400], legendFits: width >= 900 }),
  tall: (width, overhead) => ({ viewBox: [width + overhead, 1400], legendFits: width >= 700 }),
  grows: (width, overhead) => ({ viewBox: [width * 1.5 + overhead, 500], legendFits: width >= 800 }),
  nan: (width, overhead) => ({ viewBox: [width + overhead, NaN], legendFits: true }),
};
const axisCases = [
  ['always', 480, 120, 12, 9, 0], ['never', 480, 120, 12, 9, 0], ['from900', 480, 120, 12, 9, 0], ['from900', 480, 120, 8, 9, 0], ['tall', 480, 120, 12, 9, 0], ['grows', 480, 120, 12, 9, 0],
  ['nan', 480, 120, 12, 9, 0], ['from900', 480, 120, 12, 9, 5000], ['from900', 1700, 120, 12, 9, 5000], ['from900', 99999, 120, 12, 9, 0], ['from900', 899, 0, 11, 9, 0], ['always', 480, 120, 12, 99, 0],
];
write('fixtures/js/legend.json', {
  entries: legendEntries,
  widthRepair: Object.keys(widthRepairs).flatMap((name) => [260, 180].map((width) => [name, width,
    failure(() => lg.measureLegend(legendEntries, { x: 20, baselineY: 340, width, diagramType: 'timeline', fixedViewBox: [800, 360], widthRepair: widthRepairs[name] }))])),
  heightRepair: heightCases.map((c) => {
    const calls = [];
    const out = failure(() => lg.measureLegend(legendEntries.filter((entry) => entry.kind !== 'long' && entry.kind !== 'longest'), { x: 20, baselineY: 340, width: 760, diagramType: 'erd', ...c.layout,
      ...(c.canRemove === undefined ? {} : { canRemoveViewBox: () => c.canRemove }), ...(c.verify ? { verifyFixedHeight: verifyBy[c.verify] } : {}),
      ...(c.onFailure ? { onFixedLegendFailure: (diagnostic, measured) => { calls.push(measured); diagnostic.supportedFixes.push(`callback saw ${measured.height} ${measured.offersHeight}`); } } : {}) }));
    return { ...c, calls, out };
  }),
  axisWidth: axisCases.map(([canvas, axisWidth, canvasOverhead, sourceTextPx, readerMinimumTextPx, minimumCanvasHeight]) => {
    const probed = [];
    const out = lg.findReadableLegendAxisWidth({ axisWidth, canvasOverhead, sourceTextPx, readerMinimumTextPx, minimumCanvasHeight,
      measureCanvas: (width) => { probed.push(width); return canvasBy[canvas](width, canvasOverhead); } });
    return { canvas, axisWidth, canvasOverhead, sourceTextPx, readerMinimumTextPx, minimumCanvasHeight, probed, out };
  }),
});
// route-crossings.mjs: drawn paths (rounded polylines and hand-written commands), every ordered pair's visible crossings,
// curve-to-rect clearance and the pinned-label predicates. Non-finite numbers are written as strings.
const rc = await imp('renderers/shared/route-crossings.mjs');
const fin = (value) => (typeof value === 'number' && !Number.isFinite(value) ? String(value) : value);
const crossingPolylines = {
  elbow: [[0, 0], [100, 0], [100, 100]], crossBoth: [[50, -50], [50, 50], [150, 50]], diagonal: [[0, 100], [100, 0]], throughArc: [[80, -20], [120, 20]],
  arcTangent: [[88, -8], [108, 12]], atJoint: [[92, -30], [92, 30]], atJointDiagonal: [[82, -10], [102, 10]], mirrorElbow: [[100, -100], [100, 0], [200, 0]],
  sameCorner: [[0, 0], [100, 0], [100, -100]], nestedElbow: [[0, 8], [92, 8], [92, 100]], sharedCornerCross: [[100, -40], [100, 0], [40, 0]], uTurn: [[92, -20], [92, 0], [100, 0], [100, 30]],
  zigzag: [[0, 50], [40, 50], [40, -10], [96, -10], [96, 60], [140, 60]], collinear: [[20, 0], [80, 0]], endOnLine: [[60, 0], [60, 40]], kiss: [[0, -20], [96, 4], [140, -20]],
  smallSteps: [[90, -6], [98, -6], [98, 6], [106, 6]], farAway: [[400, 400], [500, 400], [500, 500]],
};
const crossingCommands = {
  parabola: [{ start: [0, 0], control: [50, 100], end: [100, 0] }], inverted: [{ start: [0, 60], control: [50, -40], end: [100, 60] }],
  apexTouch: [{ start: [0, 50], control: [50, 50], end: [100, 50] }], overshoot: [{ start: [0, 0], control: [150, 0], end: [100, 0] }],
  loopBack: [{ start: [10, 10], control: [40, 40], end: [10, 10] }], degenerate: [{ start: [5, 5], control: [5, 5], end: [5, 5] }, { start: [7, 7], end: [7, 7] }],
  sourced: [{ start: [0, 30], end: [40, 30], sourceSegment: 0 }, { start: [40, 30], control: [50, 30], end: [50, 40], sourceSegment: 0, nextSourceSegment: 1 }, { start: [50, 40], end: [50, 90], sourceSegment: 1 }],
  sameParabola: [{ start: [0, 0], control: [50, 100], end: [100, 0] }], shifted: [{ start: [0, 10], control: [50, 110], end: [100, 10] }],
  sideways: [{ start: [50, -20], control: [-30, 40], end: [50, 90] }], sCurve: [{ start: [0, 25], control: [25, 75], end: [50, 25] }, { start: [50, 25], control: [75, -25], end: [100, 25] }],
  apexLine: [{ start: [0, 50], end: [100, 50] }], throughApex: [{ start: [50, 0], end: [50, 100] }], tangentAtStart: [{ start: [-20, -40], end: [20, 40] }],
};
const crossingPaths = { ...Object.fromEntries(Object.entries(crossingPolylines).map(([name, points]) => [name, g.roundedPathSegments(points, 8)])), ...crossingCommands };
const prepared = Object.fromEntries(Object.entries(crossingPaths).map(([name, commands]) => [name, rc.prepareCrossingPath(commands)]));
const pathNames = Object.keys(crossingPaths);
const clearanceRects = [{ x: 40, y: 10, width: 20, height: 20 }, { x: 95, y: -5, width: 10, height: 10 }, { x: 200, y: 200, width: 10, height: 10 }, { x: 101, y: -9, width: 6, height: 6 },
  { x: 30, y: 30, width: 0, height: 0 }, { x: 45, y: 52, width: 10, height: 6 }, { x: 20, y: 60, width: 60, height: 30 }, { x: -40, y: 20, width: 30, height: 40 }];
const sceneOf = (names, rect, distance) => ({ names, rect, distance });
const scenePaths = (names) => new Map(names.map((name) => [name, prepared[name]]));
const pinnedCases = [
  [sceneOf(['elbow', 'crossBoth'], clearanceRects[0], 10), sceneOf(['elbow', 'crossBoth'], clearanceRects[0], 10)],
  [sceneOf(['elbow'], clearanceRects[0], 10), sceneOf(['elbow', 'crossBoth'], clearanceRects[0], 10)],
  [sceneOf(['elbow', 'crossBoth'], clearanceRects[0], 10), sceneOf(['elbow', 'crossBoth'], { x: 42, y: 4, width: 20, height: 20 }, 4)],
  [sceneOf(['elbow', 'parabola'], clearanceRects[5], 2), sceneOf(['elbow', 'parabola'], clearanceRects[5], 3)],
  [sceneOf(['elbow', 'farAway'], clearanceRects[0], 10), sceneOf(['elbow', 'farAway', 'zigzag'], clearanceRects[0], 30)],
  [sceneOf(['elbow', 'inverted'], clearanceRects[6], 6), sceneOf(['elbow', 'shifted'], clearanceRects[6], 6)],
  [sceneOf(['elbow', 'farAway'], clearanceRects[0], 10), sceneOf(['elbow', 'farAway'], clearanceRects[0], 10)],
  [sceneOf(['crossBoth', 'farAway'], clearanceRects[3], 1), sceneOf(['crossBoth', 'farAway', 'elbow'], clearanceRects[3], 1)],
];
const crossingRows = pathNames.flatMap((left) => pathNames.map((right) => [left, right, rc.visibleCrossings(prepared[left], prepared[right]), rc.visibleCrossings(prepared[left], prepared[right], 1)]))
  .filter(([left, right, hits]) => hits.length || left <= right);
// The ray sort at a joint only runs for a crossing on an interior segment end: keep enough of them.
const atJoint = (name, [x, y]) => prepared[name].segments.slice(0, -1).some(({ end }) => Math.hypot(end[0] - x, end[1] - y) < 1e-6);
const jointHits = crossingRows.reduce((sum, [left, right, hits]) => sum + hits.filter(({ point }) => atJoint(left, point) || atJoint(right, point)).length, 0);
if (jointHits < 20) throw new Error(`route-crossings: only ${jointHits} crossings at a segment joint`);
write('fixtures/js/route-crossings.json', {
  paths: Object.fromEntries(pathNames.map((name) => [name, { commands: crossingPaths[name], segments: prepared[name].segments, bounds: prepared[name].bounds.map(fin) }])),
  crossings: crossingRows,
  budgets: [['elbow', 'crossBoth'], ['parabola', 'inverted'], ['zigzag', 'sCurve'], ['sideways', 'parabola'], ['throughArc', 'elbow']].flatMap(([left, right]) => [0, 1, 2, 3, 5, 8, 13, 40, 200].map((budget) => {
    let calls = 0;
    const hits = rc.visibleCrossings(prepared[left], prepared[right], Infinity, () => { calls += 1; return calls <= budget; });
    return [left, right, budget, calls, hits];
  })),
  clearance: pathNames.flatMap((name) => clearanceRects.flatMap((rect, rectIndex) => [null, 4, 0].map((limit) =>
    [name, rectIndex, limit, fin(rc.drawnPathRectClearance(prepared[name], rect, limit ?? Infinity)), rc.drawnPathViolatesClearance(prepared[name], rect, limit ?? 6)]))),
  rects: clearanceRects,
  pinned: pinnedCases.flatMap(([before, after]) => ['elbow', 'crossBoth'].map((owner) => ({ owner, before, after,
    competitor: rc.hasNewPinnedLabelCompetitor(owner, { ...before, paths: scenePaths(before.names) }, { ...after, paths: scenePaths(after.names) }),
    fits: [[0.5, 20], [12, 40], [0.5, 3]].map(([halfStroke, maxDistance]) => rc.pinnedLabelFitsNewRoute(owner, { ...after, paths: scenePaths(after.names) }, halfStroke, maxDistance)) }))),
});
// svg-tags.mjs: the subset arrowhead.mjs imports.
const st = await imp('renderers/shared/svg-tags.mjs');
const tagFragments = [
  '<svg viewBox="0 0 100 50"><g><path d="M0 0"/></g></svg>',
  '<svg width="200" height="100px"><svg width="50%" height="25%"><rect/></svg><circle r=1></svg>',
  '<!-- <svg> not a tag --><svg><![CDATA[ <rect> ]]><text data-note=it\'s>x</text></svg>',
  '<svg viewBox="0,0 , 10 20" width=5><svg viewBox="0 0 0 5"><a/></svg><svg viewBox="1 2 3"><b/></svg></svg><c/>',
  '<div><svg WIDTH="1in" Height="2cm"><G><LINE x1=NaN/></G></svg></div>',
  '<svg><g data-note = "a/>b"><path/></g></g></svg><svg/><rect>',
  '<svg width="10em" height="-5"><svg><x/></svg></svg>',
  '<svg viewBox="0 0 &#49;0 20"><p></svg>',
  '<!-- unterminated <svg><g>',
  '<svg><![CDATA[ unterminated <g>',
  '<svg a="1" a="2" B=3 b=4 novalue data-x=\'q"q\' =odd><1bad><g-x:y.z/></svg >',
  '< svg><svg\n viewBox="0 0 30 40"\n><svg width=50% height="50%"><r/></svg></svg>',
  '<svg viewBox="0 0 10 10" viewBox="0 0 99 99"><svg VIEWBOX="0 0 7 8"><q/></svg><svg height=3 width><w/></svg></svg>',
  '<svg><g><svg width="40"><h></g><i/></svg><j/></svg><k/>',
  '',
];
const selfClosingTags = ['<svg/>', '<svg />', '<svg / >', '<line x1=NaN/>', "<g data-note=it's/>", '<g data-note = "a/>b">', '<g a="x"/>', "<g a='/'>", '<g a=/>', '<g a= />', '<g a/>', '<g a />',
  '<g/a>', '<g a=b c/>', '<g a="b"c/>', '<g', '<g a="unterminated/>', '<g =/>', '<g a=b/ >', '<g\ta\n=\f"v"\r/>', '<g a = b />', '<g a =/>', '<g a="1" / >', '<g a b = c/>', '<g ==/>', ''];
const attrTags = ['<svg a="1" a="2" B=3 b=4 novalue data-x=\'q"q\' =odd>', '<G ViewBox="0 0 1 1" VIEWBOX=x viewbox>', 'a=1 B="2" c', '<a __proto__=1 constructor="c" 1=2>', '<x a = "s p" b\n=\n\'t\' c=u/>',
  '</g a=1>', '<g>', '<g É=1 é=2 K=3>', '<svg/a=1/b=2>'];
const numericRefs = ['&#65;', '&#x41;', '&#X41', '&#0;', '&#xD800;', '&#x110000;', '&#99999999999999999999;', 'N&#97;N', '&#;', '&#x;', '&amp;#65;', '&#128512;', 'a&#65b&#66;;', '&#x10FFFF;', '&#xDFFF;&#xE000;', ''];
const numberLists = ['', ' ', '1 2 3 4', '1,2,3,4', ' 1 , 2,3\t4\n', '1,,2', ',1', '1,', '1\f2', '1e3 -.5 +2. .5e-2', '1e999', '0x10', 'Infinity', '1 2 &#51;', '1\u00a02', '1e', '--1', '1.2.3', '1E2', '5'];
const lengths = [null, '', '10', '10px', ' 5.5IN ', '2cm', '3mm', '4q', '6pt', '2pc', '50%', '1em', '10 px', '-3', '1e2px', '.5', '5.', 'px', '10PX', '1e400', '&#49;0', '10%%', '10p%', '\u00a010\u2003', '+7Q', '1e-2%'];
const contextChain = (context) => { const chain = []; for (let c = context; c; c = c.parent) chain.push([c.name, c.tag, c.viewport.map(fin)]); return chain; };
write('fixtures/js/svg-tags.json', {
  tokens: tagFragments.map((fragment) => [fragment, [...fragment.matchAll(st.SVG_TAG_TOKEN)].map((m) => [m.index, m[0], m[1] ?? null, m[2] ?? null])]),
  selfClosing: selfClosingTags.map((tag) => [tag, st.isSelfClosingTag(tag)]),
  attrs: attrTags.map((tag) => [tag, [...st.htmlSvgAttrEntries(tag)], Object.entries(st.parseHtmlSvgAttrs(tag)).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))]),
  numericReferences: numericRefs.map((value) => [value, st.decodeNumericReferences(value)]),
  numberLists: numberLists.map((value) => [value, st.parseSvgNumberList(value)]),
  lengths: lengths.map((value) => [value, fin(st.parseSvgLength(value)), fin(st.parseSvgLength(value, 200))]),
  viewports: tagFragments.map((fragment) => [fragment, [...st.svgTagsWithViewports(fragment)].map(([token, viewport, parent]) => [token.index, token[0], viewport.map(fin), contextChain(parent)])]),
});
// arrowhead.mjs, whole: geometry of the drawn marker and the marker parser on a battery of SVG documents.
const ah = await imp('renderers/shared/arrowhead.mjs');
const POLY = '<polygon points="0 7, 10 3.5, 0 0"/>';
const CHEVRON = ah.CHEVRON_POLYGON;
const STD = 'id="arrowhead" markerWidth="10" markerHeight="7" refX="9" refY="3.5" orient="auto"';
const VB = 'id="arrowhead" viewBox="0 0 10 7" markerUnits="userSpaceOnUse" refX="9" refY="3.5" orient="auto"';
const doc = (markerAttrs, body = POLY, { root = 'viewBox="0 0 800 600"', defs = '', close = '</marker>' } = {}) =>
  `<svg ${root}><defs${defs}><marker ${markerAttrs}>${body}${close}</defs></svg>`;
const styled = (style) => doc(STD, `<polygon points="0 7, 10 3.5, 0 0" style="${style}"/>`);
const filled = (attrs) => doc(STD, `<polygon points="0 7, 10 3.5, 0 0" ${attrs}/>`);
const markerDocs = [
  doc(STD), doc(`${VB} markerWidth="20" markerHeight="14"`), doc(`${VB} markerWidth="20" markerHeight="14.001"`), doc('id="arrowhead" markerWidth="5" markerHeight="7" refX="9" refY="3.5" orient="auto"'),
  doc('id="arrowhead" markerWidth="10" markerHeight="3" orient="auto"'), doc('id="arrowhead" markerWidth="0.5" markerHeight="0.5"'), doc('id="arrowhead" markerWidth="0" markerHeight="7"'), doc('id="arrowhead"'),
  doc('id="arrowhead" markerWidth="5" markerHeight="3" overflow="visible"'), doc('id="arrowhead" markerWidth="5" markerHeight="3" style="overflow: VISIBLE"'),
  ...['none', 'xMinYMin slice', 'xMaxYMid slice', 'xMidYMax slice', 'defer xMidYMid meet', 'defer', 'xMidYMid bogus', 'xmidymid', '', 'xMidYMid meet extra', 'xMidYMid', ' xMinYMax\n slice ', '&#110;one']
    .flatMap((par) => [`${VB} markerWidth="20" markerHeight="7" preserveAspectRatio="${par}"`, `${VB} markerWidth="10" markerHeight="21" preserveAspectRatio="${par}"`].map((attrs) => doc(attrs))),
  doc(`${VB} markerWidth="20" markerHeight="7" preserveAspectRatio="xMaxYMid slice" overflow="visible"`), doc(`${VB} markerWidth="1" markerHeight="70" preserveAspectRatio="xMidYMin slice"`),
  ...['auto', 'auto-start-reverse', '90', '1.5rad', '100GRAD', '.25turn', '45 deg', 'north', '&#97;uto', ' 30deg ', '1e1', '-90Deg', 'NaN', ''].map((orient) => doc(`id="arrowhead" markerWidth="10" markerHeight="7" orient="${orient}"`)),
  doc('id="arrowhead" markerWidth="10" markerHeight="7"'),
  ...[['left', 'top'], ['center', 'center'], ['right', 'bottom'], ['50%', '50%'], ['9px', '0.1in'], ['x', '1'], ['1', 'Top'], [' right ', '&#98;ottom'], ['1e400', '1']].flatMap(([x, y]) =>
    [doc(`id="arrowhead" markerWidth="10" markerHeight="7" refX="${x}" refY="${y}"`), doc(`id="arrowhead" viewBox="0 0 10 7" markerWidth="10" markerHeight="7" refX="${x}" refY="${y}"`)]),
  ...['userSpaceOnUse', 'strokewidth', '&#117;serSpaceOnUse', 'strokeWidth', ''].map((units) => doc(`id="arrowhead" markerWidth="10" markerHeight="7" markerUnits="${units}"`)),
  ...['0 0 10 7', '0,0,10,7', ' 0 0 1e1 7.0 ', '0 0 10 8', '0 0 10', 'none', ''].map((viewBox) => doc(`id="arrowhead" viewBox="${viewBox}" markerWidth="10" markerHeight="7"`)),
  ...['arrowhead-change-added', 'arrowhead_x', 'Arrowhead', 'arrowhead-', 'arrowhead-a-b_c', 'undefined', 'arrowhead\n'].map((id) => doc(`id="${id}" markerWidth="10" markerHeight="7"`)),
  `<svg viewBox="0 0 8 6"><marker markerWidth="10" markerHeight="7">${POLY}</marker><marker ID="arrowhead" id="other" markerWidth="10" markerHeight="7">${POLY}</marker><marker id="arrowhead" markerWidth="20" markerHeight="14" viewBox="0 0 10 7">${POLY}</marker><MARKER id="arrowhead-b" markerWidth="10" markerHeight="7"/><marker id="arrowhead-c" markerWidth="10" markerHeight="7">${POLY}</marker></svg>`,
  ...['<polygon points="0 7 10 3.5 0 0 0 7"/>', '<polygon points="10 3.5, 0 0, 0 7"/>', '<polygon points="0 7, 10 3.5, 0 1"/>', '<polygon points="0 7 10 3.5 0 0 1 7"/>', '<polygon points="0 7 10 3.5"/>', '<polygon/>',
    '<polygon points="0 7, 10 3.5, 0 0"></polygon>', '<polygon points="0 7, 10 3.5, 0 0"><![CDATA[  ]]></polygon>', '<polygon points="0 7, 10 3.5, 0 0"><![CDATA[ x ]]></polygon>',
    '<polygon points="0 7, 10 3.5, 0 0"><title>t</title></polygon>', '<polygon points="0 7, 10 3.5, 0 0"> text </polygon>', `text${POLY}`, `<!-- note -->${POLY}<!-- after -->`, `<![CDATA[ outside ]]>${POLY}`,
    `<title>An <b>arrow</b></title>${POLY}`, `<desc><desc><g>nested</g></desc></desc>${POLY}`, `<metadata/>${POLY}`, `<title>open${POLY}`, `<Title>x</TITLE>${POLY}<DESC/>`,
    `<g fill="red"><g>${POLY}</g></g>`, `<g>${POLY}`, `<g/>${POLY}`, `<g>${POLY}</g></g>`, `${POLY}${POLY}`, `${POLY}<path d="M0 0"/>`, '<path d="M0 0L10 3.5L0 7z"/>', '', `<G>${POLY.toUpperCase()}</G>`,
    `<g><title>x</title>${POLY}<desc/></g>`, `</g>${POLY}`].map((body) => doc(STD, body)),
  doc(STD, POLY, { close: '' }), doc(STD, POLY, { close: '</MARKER >' }), doc(STD, POLY, { close: '</defs>' }),
  ...['fill="none"', 'fill="none" stroke="red"', 'stroke="red" stroke-width="0"', 'stroke="red" stroke-opacity="0"', 'stroke="red" stroke-width="bogus"', 'stroke="red" fill="none" stroke-opacity="0%"', 'opacity="0"', 'opacity="0.0%"',
    'opacity="1e-3"', 'fill-opacity="0"', 'fill-opacity="0px"', 'fill="transparent"', 'fill="currentcolor" color="transparent"', 'fill="CurrentColor" color="red"', 'fill="var(--x)"', 'fill="var( --a-b_c , red )"',
    'fill="var(--x, url(#a))"', 'fill="var(--x,)"', 'fill="rgb(1 2 3 / 0)"', 'fill="rgba(1,2,3,.5)"', 'fill="rgb(1 2 3 / none)"', 'fill="rgb(none 2 3)"', 'fill="hsl(120deg 50% 50%)"', 'fill="hsl(120, 50, 50)"',
    'fill="hsl(120, 50%, 50%, 0)"', 'fill="rgb(1,2%,3)"', 'fill="rgb(1%,2%,3%)"', 'fill="rgb(1,2,3,4,5)"', 'fill="rgb(1 2)"', 'fill="rgb(1 2 3 / 4 / 5)"', 'fill="hsla(1turn 2 3 / 1e-9)"', 'fill="rgb(1 2 3 / -1%)"',
    'fill="#0000"', 'fill="#12345678"', 'fill="#1230"', 'fill="#12345600"', 'fill="#abc"', 'fill="#ABC"', 'fill="#abcd1"', 'fill="rebeccapurple"', 'fill="rebeccapurple2"', 'fill="  RED  "', 'fill="&#114;ed"', 'fill=""',
    'fill="initial"', 'fill="inherit"', 'fill="unset" stroke="initial"', 'fill="revert"', 'visibility="hidden"', 'visibility="collapse"', 'visibility="bogus"', 'visibility=""', 'display="none"', 'display="inherit"',
    'transform="rotate(3)"', 'clip-path="url(#c)"', 'mask-image="x"', '-webkit-mask="x"', 'offset-path="x"', 'hidden', 'all="unset"', 'marker-end="url(#x)"', 'stroke-dasharray="1 2"', 'data-transform="x"', 'color="currentcolor" fill="currentcolor"',
  ].map(filled),
  ...['fill: transparent', 'fill:red;fill:none', 'FILL: RED !IMPORTANT; fill: none', 'fill: none ! important; fill: red', 'fill: none !important; fill: red !important', 'transform: rotate(3deg)', '--x: {a;b}; fill: none',
    '--transform: 1; fill: red', 'fill: red /* x */; stroke /**/ : none', 'fill: red /* unterminated', 'fill: rgb(1,2,3', 'fill: red)', 'fill: url(a;b); ', ';;; fill : none ;;', 'f\\69ll: none', 'fill: n\\6f ne',
    'fill: n\\6f\tne', 'fill: \\6eone', 'fill: no\\ne', 'fill\\: none', 'fill: &quot;red&quot;', '&#102;ill:none', 'fill&#58;none', 'fill: none&#59; stroke: red', 'fill: red; &QUOT;', 'fill:', 'fill', ': red', '-fill: none',
    '-webkit-transform: none', 'fill: "a;b"; stroke: none', "fill: 'a", 'fill: a\\', 'fill: red; all: unset', 'fill: revert-layer', 'fill: RED; Stroke: None', 'ﬁll: none', 'fİll: none', 'visibility: HIDDEN',
    'display: none', 'opacity: 0 !important; opacity: 1', 'stroke: red; stroke-width: 0px', 'stroke: red; stroke-width: -1', 'stroke: red; stroke-width: 0%', 'fill: red\n;\n\tstroke:\n none ', 'fill: [a;b]; fill: none',
    'fill: (a}; fill: none', '\\66 ill: none', 'fill: none; \\--x: 1', '🎯: 1; fill: none', 'fill: none; é: 1'].map(styled),
  doc(STD, POLY, { root: 'viewBox="0 0 800 600" fill="none"' }), doc(STD, POLY, { root: 'viewBox="0 0 800 600" style="fill: none; transform: scale(2)"' }), doc(STD, POLY, { root: 'viewBox="0 0 800 600" style="all: unset"' }),
  doc(STD, POLY, { defs: ' display="none"' }), doc(STD, POLY, { defs: ' style="display: none"' }), doc(STD, POLY, { root: 'viewBox="0 0 800 600" display="none"' }), doc(STD, POLY, { defs: ' opacity="0"' }),
  doc(STD, POLY, { defs: ' visibility="hidden"' }), doc(STD, POLY, { defs: ' hidden transform="scale(2)"' }), doc(`${STD} display="none"`), doc(`${STD} opacity="0"`), doc(`${STD} hidden`), doc(`${STD} fill="none"`),
  doc(`${STD} visibility="hidden"`, '<polygon points="0 7, 10 3.5, 0 0" visibility="visible"/>'), doc(`${STD} fill="none"`, `<g fill="inherit"><g fill="red" display="none">${POLY}</g></g>`),
  doc(`${STD} display="none"`, `<g display="inherit">${POLY}</g>`), doc(`${STD} opacity="0"`, `<g opacity="1">${POLY}</g>`), doc(`${STD} color="transparent"`, `<g fill="currentcolor">${POLY}</g>`),
  `<svg width="400" height="200"><svg width="50%" height="50%"><marker id="arrowhead" markerWidth="10%" markerHeight="10%" refX="50%" refY="50%">${POLY}</marker></svg><marker id="arrowhead-b" markerWidth="5%" markerHeight="5%" refX="1%">${POLY}</marker></svg>`,
  // v3.5.0: the chevron, whole, closed, one point off, in another order, clipped and scaled.
  ...[CHEVRON, `${CHEVRON}, 9 3.5`, CHEVRON.replace('9 3.5', '9 3.6'), CHEVRON.split(', ').reverse().join(', '), CHEVRON.replaceAll(', ', ' ')].map((points) => doc(STD, `<polygon points="${points}" class="m-default" />`)),
  ...['markerWidth="6" markerHeight="4"', 'markerWidth="2" markerHeight="2"', 'viewBox="0 0 10 7" markerUnits="userSpaceOnUse" markerWidth="8" markerHeight="5.6"', 'viewBox="0 0 10 7" markerWidth="20" markerHeight="7" preserveAspectRatio="xMidYMid slice"',
    'viewBox="0 0 10 7" markerWidth="5" markerHeight="14" preserveAspectRatio="xMaxYMid slice"'].map((attrs) => doc(`id="arrowhead" ${attrs} refX="9" refY="3.5" orient="auto"`, `<g><polygon points="${CHEVRON}"/></g>`)),
  `<marker id="arrowhead" markerWidth="10" markerHeight="7">${POLY}</marker>`, `<marker id="arrowhead" markerWidth="10%" markerHeight="7">${POLY}</marker>`,
  `<div><svg><g><marker id="arrowhead" markerWidth="10" markerHeight="7" refX="50%">${POLY}</marker></g></svg></div>`, '',
];
const pathCases = [g.roundedPathSegments([[0, 0], [100, 0], [100, 100]], 8), g.roundedPathSegments([[0, 0], [100, 0]], 8), [{ start: [0, 0], end: [10, 0] }, { start: [10, 0], end: [10, 0] }],
  [{ start: [0, 0], control: [10, 10], end: [10, 10] }], [{ start: [5, 5], control: [5, 5], end: [5, 5] }], [{ start: [0, 0], control: [20, 0], end: [20, 20] }, { start: [20, 20], control: [20, 20], end: [20, 20] }], [], null];
const tri = { points: [[0, 0], [4, 0], [0, 3]], refX: 0, refY: 0, scaleX: 2, scaleY: 2, markerUnits: 'userSpaceOnUse', angle: null };
const triangleDefs = [undefined, null, { empty: true }, { ...tri, points: undefined, refX: 9, refY: 3.5 }, tri, { ...tri, angle: Math.PI / 3 }, { ...tri, markerUnits: 'strokeWidth', angle: 0 }, { ...tri, scaleX: 0 },
  { ...tri, scaleY: Infinity }, { ...tri, points: [] }];
const triangleEnds = [[[100, 50], [0, 50], 1.5], [[10, 10], [0, 0], 2], [[5, 5], [5, 5], 1], [[0, 0], [3, -4], 0], [null, [0, 0], 1], [[1, 1], null, 1], [[0.1, 0.2], [-7.3, 9.9], 1.25]];
const markerOut = (marker) => (marker ? { points: marker.points, bounds: Object.fromEntries(Object.entries(marker.bounds).map(([key, value]) => [key, fin(value)])) } : null);
const coverMarkers = [ah.arrowheadTriangle([100, 50], [0, 50], 1.5), ah.arrowheadTriangle([10, 10], [0, 0], 2), ah.arrowheadTriangle([50, 50], [50, 0], 1, { ...tri, angle: null }), null];
const coverRects = [{ x: 85, y: 44, width: 20, height: 12 }, { x: 101, y: 44, width: 20, height: 12 }, { x: 90, y: 54, width: 10, height: 5 }, { x: 0, y: 0, width: 9, height: 9 }, { x: 9, y: 0, width: 2, height: 2 },
  { x: 40, y: 40, width: 20, height: 20 }, { x: 55, y: 40, width: 4, height: 4 }, { x: 96, y: 45, width: 0, height: 0 }, { x: 99.9, y: 49.9, width: 0.2, height: 0.2 }];
const maskLabels = coverRects.map((rect, relationIndex) => ({ ...rect, relationIndex: relationIndex === 3 ? undefined : relationIndex }));
const maskArrowheads = coverMarkers.map((marker, index) => ({ marker, relationIndex: 10 + index }));
write('fixtures/js/arrowhead.json', {
  approach: pathCases.map((commands) => [commands, ah.markerApproach(commands), markerOut(ah.arrowheadForPath(commands, 1.5))]),
  triangles: triangleDefs.flatMap((definition, definitionIndex) => triangleEnds.map(([tip, before, stroke]) =>
    [definitionIndex, tip, before, stroke, markerOut(definition === undefined ? ah.arrowheadTriangle(tip, before, stroke) : ah.arrowheadTriangle(tip, before, stroke, definition))])),
  triangleDefinitions: triangleDefs.map((definition) => (definition === undefined ? 'standard' : definition && { ...definition, scaleY: fin(definition.scaleY) })),
  covers: coverRects.map((rect) => [rect, coverMarkers.map((marker) => ah.maskCoversArrowhead(rect, marker))]),
  coverMarkers: coverMarkers.map(markerOut),
  maskPairs: [...ah.labelArrowheadMaskPairs(maskLabels, maskArrowheads)],
  markers: markerDocs.map((svg) => [svg, [...ah.arrowheadMarkerDefinitions(svg)], [...ah.fixedArrowheadScales(svg)]]),
});
// route-proposal-clearance.mjs. Each scene overrides the base; every scene runs with raw segments and with a prepared ink.
const rp = await imp('renderers/shared/route-proposal-clearance.mjs');
const A = { id: 'a', x: 40, y: 30, width: 60, height: 40 };
const B = { id: 'b', x: 300, y: 130, width: 60, height: 40 };
const baseScene = { points: [[100, 50], [200, 50], [200, 150], [300, 150]], radius: 8, stroke: 1.5, from: 'a', to: 'b', nodes: [A, B], frames: [], labels: [] };
const inkScenes = Object.entries({
  base: {},
  'short-stub': { points: [[287, 150], [300, 150]], nodes: [B] },
  'short-stub-allowed': { points: [[287, 150], [300, 150]], nodes: [B], requireMarkerStub: false },
  'stub-exact': { points: [[286.5, 150], [300, 150]], nodes: [B] },
  'wide-marker': { markerStroke: 12 }, 'wide-marker-no-stub-rule': { markerStroke: 12, requireMarkerStub: false },
  'node-across': { nodes: [A, B, { id: 'c', x: 180, y: 80, width: 40, height: 40 }] },
  'node-near': { nodes: [A, B, { id: 'c', x: 203.4, y: 80, width: 40, height: 40 }] },
  'node-just-clear': { nodes: [A, B, { id: 'c', x: 203.5, y: 80, width: 40, height: 40 }] },
  'node-near-arc': { nodes: [A, B, { id: 'c', x: 201, y: 20, width: 30, height: 28 }] },
  'node-under-marker': { nodes: [A, B, { id: 'c', x: 288, y: 153, width: 8, height: 30 }] },
  'source-overlaps-second-segment': { nodes: [{ ...A, width: 110 }, B] },
  'target-overlaps-middle': { nodes: [A, { ...B, x: 190, y: 100, width: 170, height: 70 }] },
  loop: { points: [[100, 50], [140, 50], [140, 0], [70, 0], [70, 30]], from: 'a', to: 'a', nodes: [A] },
  'loop-through-card': { points: [[100, 50], [140, 50], [140, 60], [70, 60], [70, 30]], from: 'a', to: 'a', nodes: [A] },
  'no-endpoints': { from: undefined, to: undefined },
  'viewbox-ok': { viewBox: [400, 200] }, 'viewbox-narrow': { viewBox: [301, 200] }, 'viewbox-marker-fits': { viewBox: [301.5, 200] }, 'viewbox-short': { viewBox: [400, 150.5] },
  'viewbox-origin': { points: [[0.5, 50], [200, 50], [200, 150], [300, 150]], nodes: [B], viewBox: [400, 200] },
  'frame-crossed-cleanly': { frames: [{ x: 150, y: 20, width: 200, height: 100, radius: 10 }] },
  'frame-square-crossed': { frames: [{ x: 150, y: 20, width: 200, height: 100 }] },
  'frame-border-along-route': { frames: [{ x: 120, y: 50, width: 60, height: 60 }] },
  'frame-border-close-parallel': { frames: [{ x: 120, y: 51.2, width: 60, height: 60 }] },
  'frame-corner-hit': { frames: [{ x: 196, y: 100, width: 100, height: 40, radius: 12 }] },
  'frame-corner-at-crossing': { frames: [{ x: 150, y: 60, width: 60, height: 60, radius: 14 }] },
  'frame-under-marker': { frames: [{ x: 295, y: 100, width: 100, height: 100 }] },
  'frame-crossed-at-arc': { frames: [{ x: 120, y: 20, width: 76, height: 100 }] },
  'frame-line': { frames: [{ shape: 'line', start: [150, 100], end: [250, 100] }] },
  'frame-line-along': { frames: [{ shape: 'line', start: [200, 60], end: [200, 140] }] },
  'frame-degenerate': { frames: [{ x: 0, y: 0, width: 0, height: 10 }, { x: 10, y: 10, width: 500, height: 300, radius: 999 }] },
  'own-label-interrupts': { labels: [{ rect: { x: 180, y: 90, width: 40, height: 14 }, belongsToRoute: true, mayInterrupt: true }] },
  'own-label-overlaps': { labels: [{ rect: { x: 180, y: 90, width: 40, height: 14 }, belongsToRoute: true }] },
  'own-label-touching': { labels: [{ rect: { x: 200.75, y: 90, width: 40, height: 14 }, belongsToRoute: true }] },
  'other-label-near': { labels: [{ rect: { x: 204.7, y: 90, width: 40, height: 14 } }] },
  'other-label-clear': { labels: [{ rect: { x: 204.75, y: 90, width: 40, height: 14 } }] },
  'label-over-marker': { labels: [{ rect: { x: 284, y: 144, width: 12, height: 12 }, belongsToRoute: true, mayInterrupt: true }] },
  'label-beside-marker': { labels: [{ rect: { x: 284, y: 156, width: 12, height: 12 }, belongsToRoute: true, mayInterrupt: true }] },
  'ends-in-curve': { segments: [{ start: [100, 50], end: [200, 50] }, { start: [200, 50], control: [260, 50], end: [260, 110] }], nodes: [A] },
  'straight-quadratic': { segments: [{ start: [100, 50], control: [150, 50], end: [200, 50] }, { start: [200, 50], end: [260, 50] }], nodes: [A] },
  empty: { segments: [] },
  'zero-stroke': { stroke: 0 }, 'thick-stroke': { stroke: 9, nodes: [A, B, { id: 'c', x: 208, y: 80, width: 40, height: 40 }] },
}).map(([name, override]) => ({ name, ...baseScene, ...override }));
const sceneSegments = (scene) => scene.segments ?? g.roundedPathSegments(scene.points, scene.radius);
write('fixtures/js/route-proposal-clearance.json', {
  strokeWidths: [{}, { emphasis: true }, { emphasis: 'true' }, { change: 'added' }, { change: 'modified', emphasis: false }, { change: 'removed' }, { change: 'removed', emphasis: true }, { change: 'unchanged' }, { emphasis: true, change: 'added' }]
    .map((edge) => [edge, rp.paintedRouteStrokeWidth(edge, 1.25), rp.paintedRouteStrokeWidth(edge, 1.25, { removedOverridesEmphasis: true })]),
  scenes: inkScenes.map((scene) => {
    const segments = sceneSegments(scene);
    const { points, radius, segments: _own, ...args } = scene;
    const ink = rp.prepareRouteInk(segments, scene.stroke, scene.markerStroke);
    return { ...scene, segments, marker: markerOut(ink.marker), raw: rp.routeInkStaysClear({ ...args, segments }), prepared: rp.routeInkStaysClear({ ...args, ink }) };
  }),
});
// automatic-labels.mjs: generated scenes (seeded, so the fixture is stable) under each option the shared callers pass. The
// function-valued options are named predicates the C# test rebuilds; the architecture-only options are PORT-022's.
const al = await imp('renderers/shared/automatic-labels.mjs');
let alSeed = 20261215;
const alRandom = () => { alSeed = (Math.imul(alSeed, 1664525) + 1013904223) >>> 0; return alSeed / 4294967296; };
const alPick = (low, high, step = 10) => low + Math.floor(alRandom() * ((high - low) / step + 1)) * step;
const alScene = () => {
  const components = Array.from({ length: alPick(2, 5, 1) }, () => ({ x: alPick(10, 480), y: alPick(10, 330), width: alPick(70, 120), height: alPick(40, 60) }));
  const routes = [];
  for (let relationIndex = 0, count = alPick(3, 7, 1); relationIndex < count; relationIndex++) {
    const [x, y] = [alPick(30, 560), alPick(30, 370)];
    const shape = alRandom();
    const previous = routes.at(-1)?.points;
    const points = shape < 0.2 && previous ? previous.map(([px, py]) => [px + (previous[0][0] === previous[1][0] ? 12 : 0), py + (previous[0][0] === previous[1][0] ? 0 : 12)])
      : shape < 0.45 ? [[x, y], [alPick(30, 560), y]]
      : shape < 0.7 ? [[x, y], [x, alPick(30, 370)]]
      : shape < 0.9 ? [[x, y], [alPick(30, 560), y], [alPick(30, 560), y], [alPick(30, 560), alPick(30, 370)]].filter((_, i) => i !== 2).map((p, i, all) => (i === 2 ? [all[1][0], p[1]] : p))
      : [[x, y], [alPick(30, 560), alPick(30, 370)]];
    routes.push({ relationIndex, points });
  }
  const labels = routes.filter(() => alRandom() < 0.85).map(({ relationIndex, points }) => {
    const [a, b] = points;
    const width = alPick(30, 110);
    const [lx, ly] = [(a[0] + b[0]) / 2 + alPick(-20, 20), (a[1] + b[1]) / 2 + alPick(-10, 10, 5)];
    const pin = alRandom();
    const relation = pin < 0.06 ? { labelDx: 0 } : pin < 0.1 ? { labelAt: [lx, ly] } : pin < 0.13 ? { labelSegment: null } : {};
    return { relation, relationIndex, label: `r${relationIndex}`, x: lx - width / 2, y: ly - 10, width, height: alRandom() < 0.8 ? 16 : 28, lx, ly };
  });
  return { labels, routes, components, titles: alRandom() < 0.4 ? [{ x: alPick(10, 400), y: alPick(10, 300), width: 120, height: 18 }] : [], viewBox: [600, 400] };
};
const alPredicates = {
  odd: (rect) => rect.relationIndex % 2 === 1,
  even: (rect) => rect.relationIndex % 2 === 0,
  lowHalf: (rect) => rect.y >= 150,
  narrow: (rect) => rect.width <= 70,
  all: () => true,
  none: () => false,
  // PORT-022: the architecture-only predicates (coversFrame, coversOwnShaft, coversRouteStroke).
  frameBand: (rect) => rect.x < 160 && rect.x + rect.width > 140,
  shaft: (rect) => rect.relationIndex % 3 === 0 && rect.y < 200,
  leftThird: (rect) => rect.x < 200,
};
// PORT-022: the architecture-only data options, as values the C# test rebuilds: `arrowheads: s` is one arrowheadTriangle of
// stroke s at the end of every route, `protectedEndpoints: s` an s-by-s zone centred on both ends of every route, and
// `clearanceBorders: 'frame'` the four borders of the frame below.
const alFrame = { x: 150, y: 100, width: 300, height: 200 };
const { arrowheadTriangle: alArrowhead } = await imp('renderers/shared/arrowhead.mjs');
const alData = {
  arrowheads: (stroke, scene) => scene.routes.map(({ relationIndex, points }) => ({ relationIndex, marker: alArrowhead(points.at(-1), points.at(-2), stroke) })),
  protectedEndpoints: (size, scene) => new Map(scene.routes.map(({ relationIndex, points }) =>
    [relationIndex, [points[0], points.at(-1)].map(([x, y]) => ({ x: x - size / 2, y: y - size / 2, width: size, height: size }))])),
  clearanceBorders: () => {
    const { x, y, width, height } = alFrame;
    return [[[x, y], [x + width, y]], [[x + width, y], [x + width, y + height]], [[x + width, y + height], [x, y + height]], [[x, y + height], [x, y]]].map(([start, end]) => ({ start, end }));
  },
  // PORT-052, v3.5.0. `blockedShafts: s`: every axis-aligned segment of a route as a rect s across. `preferredPositions`: two spots
  // beside the label's own. `coversRouteStrokeForBand`: the named predicate, handed out once per row of the band.
  blockedShafts: (size, scene) => new Map(scene.routes.map(({ relationIndex, points }) => [relationIndex, points.slice(1).flatMap((end, i) => {
    const start = points[i];
    if (start[0] !== end[0] && start[1] !== end[1]) return [];
    return [{ x: Math.min(start[0], end[0]) - size / 2, y: Math.min(start[1], end[1]) - size / 2, width: Math.abs(end[0] - start[0]) + size, height: Math.abs(end[1] - start[1]) + size }];
  })])),
  preferredPositions: () => (label) => { alNote(18, label); return label.relationIndex % 3 === 2 ? undefined : [[label.lx, label.ly - 24], [label.lx + 45, label.ly]]; },
  coversRouteStrokeForBand: (name) => (band, relationIndex) => { alNote(24 + relationIndex, band); return (rect) => { alNote(25, rect); return alPredicates[name](rect); }; },
};
const alVariants = [{}, { gridSweep: true }, { keepFallbackNearRoute: true }, { fallbackRing: false }, { maxOwnRouteDistance: 12 }, { placementBottom: 260 },
  { canMove: 'odd' }, { canMove: 'none' }, { allowsPlacement: 'lowHalf' }, { allowsPlacement: 'none' }, { requiresPlacement: 'all' }, { requiresPlacement: 'even', allowsPlacement: 'lowHalf' },
  { requiresPlacement: 'narrow', gridSweep: true, canMove: 'even' }, { requiresPlacement: 'all', keepFallbackNearRoute: true, maxOwnRouteDistance: 40 },
  // PORT-022: the architecture-only options, alone and in the combinations finishAutomaticLabels passes.
  { arrowheads: 1.5 }, { arrowheads: 3, onlyProtectedEndpoints: true }, { protectedEndpoints: 12 }, { protectedEndpoints: 12, onlyProtectedEndpoints: true },
  { clearanceBorders: 'frame' }, { coversFrame: 'frameBand' }, { ownershipMargin: 4 }, { ownershipMargin: 4, repairOwnership: true },
  { repairOwnership: true, arrowheads: 1.5, clearanceBorders: 'frame' }, { searchBand: true }, { searchBand: true, arrowheads: 1.5, protectedEndpoints: 12 },
  { coversOwnShaft: 'shaft', preferShaftAttachment: true }, { coversRouteStroke: 'leftThird', searchBand: true },
  { arrowheads: 1.5, protectedEndpoints: 12, onlyProtectedEndpoints: true, ownershipMargin: 4, repairOwnership: true, searchBand: true, keepFallbackNearRoute: true,
    coversRouteStroke: 'leftThird', preferShaftAttachment: true, coversOwnShaft: 'shaft', coversFrame: 'frameBand' },
  // PORT-052, v3.5.0: alone, then in the combinations the architecture and lifecycle renderers pass.
  { preferredPositions: true, requiresPlacement: 'all' }, { preferClearOwnerSide: true, requiresPlacement: 'all' }, { blockedShafts: 4, searchBand: true, requiresPlacement: 'all', fallbackRing: false, maxOwnRouteDistance: 6 },
  { coversOwnShaft: 'shaft', preferShaftAttachment: true, pureBandChecks: true, requiresPlacement: 'all' }, { coversOwnShaft: 'none', pureBandChecks: true, requiresPlacement: 'all' }, { coversOwnShaft: 'all', pureBandChecks: true, blockedShafts: 2, allowsPlacement: 'none' },
  { searchBand: true, pureBandChecks: true, coversRouteStroke: 'leftThird', coversRouteStrokeForBand: 'leftThird', clearanceBorders: 'frame' },
  { arrowheads: 1.5, protectedEndpoints: 12, ownershipMargin: 4, repairOwnership: true, searchBand: true, pureBandChecks: true, preferClearOwnerSide: true, preferredPositions: true, blockedShafts: 3,
    coversRouteStroke: 'leftThird', coversRouteStrokeForBand: 'leftThird', preferShaftAttachment: true, coversOwnShaft: 'shaft', clearanceBorders: 'frame' }];
// Every callback call goes into one running hash (which callback, then the rect it got), so the fixture pins the order of
// the calls and the rect each one receives, not only the placement that results.
let alLog = 0;
const alNote = (id, rect) => { for (const value of [id, rect.x, rect.y, rect.width, rect.height]) alLog = (Math.imul(alLog, 31) + Math.round(value * 8)) | 0; };
const alOptions = (variant, scene) => Object.fromEntries(Object.entries(variant).map(([key, value]) =>
  [key, alData[key] ? alData[key](value, scene) : typeof value === 'string' ? (rect) => { alNote(key.length, rect); return alPredicates[value](rect); } : value]));
const alRow = (scene) => {
  const calls = [];
  const results = alVariants.map((variant) => {
    alLog = 0;
    const placed = al.placeAutomaticLabels({ ...scene, ...alOptions(variant, scene) });
    calls.push(alLog);
    return placed.map((rect, index) => ({ same: rect === scene.labels[index], x: rect.x, y: rect.y, lx: rect.lx ?? null, ly: rect.ly ?? null }));
  });
  return { calls, scene, results };
};
// The last 8 scenes carry labels without lx/ly: upstream then starts the fallback ring from a NaN anchor.
const alRows = [...Array.from({ length: 48 }, alScene), ...Array.from({ length: 8 }, alScene).map((scene) => ({ ...scene, labels: scene.labels.map(({ lx, ly, ...label }) => label) }))].map(alRow);
// PORT-052: captions wrapped onto two rows, whose anchor sits lower in the plate than the fixed 10.
alRows.push(...alRows.slice(0, 10).map(({ scene }) => alRow({ ...scene, labels: scene.labels.map((label) => ({ ...label, height: 30, ly: label.y + 17.5 })) })));
const alMoved = alVariants.map((_, v) => alRows.filter((row) => row.results[v].some((rect) => !rect.same)).length);
const alDiffers = alVariants.map((_, v) => alRows.filter((row) => JSON.stringify(row.results[v]) !== JSON.stringify(row.results[0])).length);
if (alMoved[0] < 20 || alMoved[7] !== 0 || alDiffers.slice(1).some((count) => count < 4)) throw new Error(`automatic-labels: thin coverage, moved ${alMoved}, differs ${alDiffers}`);
if (!alRows.slice(48, 56).some((row) => row.results[0].some((rect) => !rect.same))) throw new Error('automatic-labels: no label without lx/ly moved');
// A second route closer to the first free side of a label than its own route: the mirror position wins, unless it is blocked.
const alMirror = (own, other, { width, height }, components = []) => {
  const [lx, ly] = [(own[0][0] + own[1][0]) / 2, (own[0][1] + own[1][1]) / 2];
  return alRow({ labels: [{ relation: {}, relationIndex: 0, label: 'r0', x: lx - width / 2, y: ly - 10, width, height, lx, ly }], routes: [{ relationIndex: 0, points: own }, { relationIndex: 1, points: other }], components, titles: [], viewBox: [600, 400] });
};
const [alDown, alAcross] = [[[300, 50], [300, 350]], [[100, 200], [500, 200]]];
alRows.push(alMirror(alDown, [[229, 50], [229, 350]], { width: 60, height: 16 }), alMirror(alDown, [[229.5, 150], [229.5, 380]], { width: 60, height: 28 }), alMirror(alAcross, [[90, 175], [510, 175]], { width: 60, height: 10 }),
  alMirror(alDown, [[229, 50], [229, 350]], { width: 60, height: 16 }, [{ x: 320, y: 60, width: 60, height: 280 }]), alMirror(alDown, [[229, 50], [229, 350], [371, 350], [371, 50]], { width: 60, height: 16 }));
for (const option of ['preferClearOwnerSide', 'blockedShafts', 'preferredPositions']) {
  const variant = alVariants.find((v) => v[option]), without = { ...variant, [option]: undefined };
  const changed = alRows.filter(({ scene, results }) => JSON.stringify(results[alVariants.indexOf(variant)].map(({ x, y }) => [x, y]))
    !== JSON.stringify(al.placeAutomaticLabels({ ...scene, ...alOptions(Object.fromEntries(Object.entries(without).filter(([, v]) => v !== undefined)), scene) }).map(({ x, y }) => [x, y]))).length;
  if (changed < 3) throw new Error(`automatic-labels: ${option} changes only ${changed} rows`);
}
write('fixtures/js/automatic-labels.json', { variants: alVariants, fallbackDistance: al.fallbackLabelRouteDistance({ height: 16 }), rows: alRows });
// V8's sort under a comparator that is no order: the tangent sort of route-crossings.mjs depends on the exact comparisons.
const sortValues = [-1, -1, 0, 1, 1, NaN];
const insertionSorted = (table) => table.reduce((sorted, _, item) => { let at = sorted.length; while (at > 0 && table[item][sorted[at - 1]] < 0) at -= 1; sorted.splice(at, 0, item); return sorted; }, []);
const sortRows = Array.from({ length: 400 }, (_, row) => {
  const size = [2, 3, 4, 4, 4, 5, 7, 10, 22, 31][row % 10];
  const table = Array.from({ length: size }, () => Array.from({ length: size }, () => sortValues[Math.floor(alRandom() * (row % 4 ? 5 : 6))]));
  const sorted = table.map((_, index) => index).sort((a, b) => table[a][b]);
  return { table: table.map((cells) => cells.map(fin)), sorted, plain: JSON.stringify(insertionSorted(table)) === JSON.stringify(sorted) };
});
if (sortRows.filter((row) => !row.plain).length < 150) throw new Error('v8-short-sort: too few rows where the sort algorithm decides');
write('fixtures/js/v8-short-sort.json', { rows: sortRows.map(({ table, sorted }) => ({ table, sorted })) });
// reference-repair.mjs: the pure candidate search behind missing-parent / unknown-lane evidence, and validateTranslations (PORT-021).
const rr = await imp('renderers/shared/reference-repair.mjs');
const editWords = ['', 'a', 'b', 'ab', 'ba', 'abc', 'acb', 'abd', 'abcd', 'bacd', 'abdc', 'axcd', 'bcd', 'abcde', 'api', 'apis', 'aip', 'pai', 'cache', 'cahce', 'cach', 'caches', 'Cache', 'x\u{1F680}', 'x\u{1F681}', '\u{1F680}x', 'aa', 'aaa', 'aba', 'baa'];
const many = (count) => Array.from({ length: count }, (_, index) => `n${index}`);
const sizeDocs = [{}, { nodes: [1, 2], cards: [1, 2, 3], meta: { a: 1 }, title: 'x' }, { nodes: many(150), edges: many(51), boundaries: [{ wraps: [1, 2, 3] }] },
  { nodes: many(10), boundaries: [{ wraps: [1, 2] }, {}, { wraps: [3] }, { wraps: 'no' }] }, { a: [1], boundaries: [{ wraps: many(200) }] }, { nodes: many(200) }, { cards: many(300), boundaries: null }];
const candidateIds = [['api', 'cache', 'queue', 'apis', 'cahce'], ['only'], [], many(201)];
const candidateAsks = ['api', 'cach', 'queu', 'x', 'onl', 'n1', 'n10', '', null];
const parentScene = { nodes: [{ id: 'root' }, { id: 'ab', parent: 'root' }, { id: 'abc', parent: 'ab' }, { id: 'abd', parent: 'abc' }, { id: 'loop1', parent: 'loop2' }, { id: 'loop2', parent: 'loop1' },
  { id: 'orphan', parent: 'gone' }, { id: 'orphans', parent: 'orphan' }], duplicates: ['abd'] };
const parentChildren = [{ id: 'x', parent: 'abx' }, { id: 'abc', parent: 'abz' }, { id: 'ab', parent: 'abcc' }, { id: 'y', parent: 'loop3' }, { id: 'z', parent: 'orphanz' }, { id: 'w' }, { id: 'v', parent: 'rot' }, { id: 'u', parent: 'ab' }];
const parentRows = [[parentScene, 8], [parentScene, 201], [{ nodes: [{ id: 'solo' }], duplicates: [] }, 1], [{ nodes: [{ id: 'solo' }], duplicates: ['solo'] }, 1]].map(([scene, size]) => {
  const find = rr.parentCandidates(new Map(scene.nodes.map((node) => [node.id, node])), new Set(scene.duplicates), size);
  return { nodes: scene.nodes, duplicates: scene.duplicates, size, results: parentChildren.map((child) => [child, find(child)]) };
});
const i18nShared = await imp('renderers/shared/i18n.mjs');
const translationSets = [null, {}, { 'timeline.axis': 'Tijd', 'no.such.key': 'x', 'timeline.compressed': '' }, { 'legend.waterfall.error': 'Fout {extra}', 'waterfall.operation': 'Bewerking' }];
write('fixtures/js/reference-candidates.json', {
  edits: editWords.flatMap((left) => editWords.map((right) => [left, right, rr.oneEditAway(left, right)])).filter(([left, right, near]) => near || left <= right),
  sizes: sizeDocs.map((doc) => [doc, rr.referenceSceneSize(doc)]),
  candidates: candidateIds.flatMap((ids) => [3, 201].map((size) => { const find = rr.referenceCandidates(new Set(ids), size); return [ids, size, candidateAsks.map((ask) => [ask, find(ask ?? undefined)])]; })),
  parents: parentRows,
  translations: translationSets.map((set) => { const { unknownKeys, placeholderMismatches } = i18nShared.validateTranslations(set ?? undefined); return [set, unknownKeys, placeholderMismatches.map(({ key }) => key)]; }),
});
// PORT-022 (C4): the architecture router inside the real compile. A `?archrouter` copy of routing.mjs hands every router the
// compiler makes to a hook, which logs each top-level call on it (method, arguments, result) and every answer of the
// accept callbacks (acceptSimplification, and the callbacks simplifyFinishedRoutes / repairFinishedRoutes get), in call
// order. ArchitectureRouterTests builds the router from the logged input and replays the log: the same calls must give the
// same results, and the callbacks are answered from the log, so the router is checked before the composition exists.
// Connections are written as their index; a log entry's `args` hash covers what a callback was asked.
const [{ compileArchitecture: compileArchitectureLogged }] = await taggedImport('archrouter', ['renderers/architecture/architecture-compiler.mjs'], {
  'routing.mjs': [
    ['export function createArchitectureRouter(', 'function createArchitectureRouterRaw('],
    ['export function createRouter(components, connections = [], {', `export function createArchitectureRouter(components, connections, options = {}) {
  return globalThis.__archRouter ? globalThis.__archRouter(createArchitectureRouterRaw, components, connections, options)
    : createArchitectureRouterRaw(components, connections, options);
}
export function createRouter(components, connections = [], {`],
  ],
});
const { loadDiagramWithBrandMarks: loadArchitecture } = await imp('renderers/shared/cli.mjs');
const arHash = (value) => crypto.createHash('sha256').update(JSON.stringify(value)).digest('hex').slice(0, 16);
const arRouterRows = async (inputs) => {
  const rows = [];
  for (const input of inputs) {
    const outDir = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-router-'));
    // Inputs the loader refuses (schema, source evidence without a repository root) never reach the router: skipped. The
    // loader reports by process.exit, so exit throws here while it runs.
    const exit = process.exit, log = console.error;
    let diagram = null;
    process.exit = (code) => { throw Object.assign(new Error('loader exit'), { loaderExit: code }); };
    console.error = () => {};
    try {
      ({ diagram } = await loadArchitecture({ rendererDir: path.join(UP, 'renderers/architecture'), diagramType: 'architecture', defaultExample: 'web-app.architecture.json',
        argv: [process.execPath, 'render-architecture.mjs', path.isAbsolute(input) ? input : path.join(ROOT, input), path.join(outDir, 'out.html')] }));
    } catch (error) { if (error.loaderExit === undefined && !error.archifyDiagnostics?.length) throw error; }
    finally { process.exit = exit; console.error = log; fs.rmSync(outDir, { recursive: true }); }
    if (!diagram || diagram.layout?.mode === 'auto') continue;
    const routers = [];
    globalThis.__archRouter = (raw, components, connections, options) => {
      const conns = [...connections];
      const out = (value) => JSON.parse(JSON.stringify(value, (key, v) => {
        if (v && typeof v === 'object' && conns.includes(v)) return { conn: conns.indexOf(v) };
        if (v instanceof Map) return { map: [...v] };
        if (v instanceof Set) return { set: [...v] };
        if (typeof v === 'number' && !Number.isFinite(v)) return { number: String(v) };
        return typeof v === 'function' ? null : v;
      }));
      const log = [];
      const paths = (pathFor) => conns.map((conn) => { try { return pathFor(conn)?.points ?? null; } catch { return 'throws'; } });
      const answered = (kind, args, answer) => { log.push({ answer: kind, args: arHash(out(args)), value: answer }); return answer; };
      const accept = options.acceptSimplification;
      const router = raw(components, connections, {
        ...options, acceptSimplification: accept && ((before, after) => { const value = accept(before, after); return answered('acceptSimplification', paths(after), value); }),
      });
      const record = {
        components: out([...components.values()]), connections: conns.length,
        options: { frames: out(options.frames ?? []), fixedCanvas: Boolean(options.fixedCanvas), automaticPlacement: Boolean(options.automaticPlacement),
          keys: Object.keys(options).sort(), readablePorts: Boolean(options.readablePorts), spreadLanes: Boolean(options.spreadLanes),
          spaciousLabels: Boolean(options.spaciousLabels) },
        log,
      };
      routers.push(record);
      // After the compile, every router answers pathFor and both endpoint sides once more for each connection it can route:
      // its final state, which the output reads.
      record.sweep = () => {
        for (const conn of conns) {
          if (!components.has(conn.from) || !components.has(conn.to)) continue;
          router.pathFor(conn);
          router.connectionEndpointSide(conn, 'source');
          router.connectionEndpointSide(conn, 'target');
        }
      };
      for (const [name, fn] of Object.entries(router)) {
        if (typeof fn !== 'function') continue;
        router[name] = (...args) => {
          const considers = name === 'simplifyFinishedRoutes' && typeof args[4] === 'function';
          const entry = { call: name, args: out(args), ...(considers ? { considers } : {}) };
          log.push(entry);
          const wrapped = args.map((arg, index) => typeof arg !== 'function' ? arg
            : considers && index === 4 ? (candidate) => answered('shouldConsider', [candidate.conn, candidate.points], arg(candidate))
            : name === 'repairFinishedRoutes' ? (changes) => answered('repair', changes.map(({ conn, routed, sides }) => [conn, routed.points,
              { fromSide: sides.fromSide, toSide: sides.toSide }]), arg(changes))
            : (conn, routed, sides, ...rest) => answered(name, [conn, routed?.points, sides, ...rest], arg(conn, routed, sides, ...rest)));
          const result = fn(...wrapped);
          entry.result = name === 'pathFor' ? out(result?.points ?? null) : out(result ?? null);
          return result;
        };
      }
      return router;
    };
    try { compileArchitectureLogged(diagram); } catch (error) { if (!error.archifyDiagnostics?.length) throw error; }
    finally { delete globalThis.__archRouter; }
    for (const router of routers) { router.log.push({ sweep: true }); router.sweep(); delete router.sweep; }
    rows.push({ input, connections: diagram.connections ?? [], routers });
  }
  return rows;
};
// The C4 seeds (tools/v335-seeds/C4.json) are written to tests/fixtures/diagrams by the full run below; here they are read
// from the seed file, so --shared-only covers them too.
const arSeedDir = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-router-seeds-'));
const arSeedFile = path.join(ROOT, 'tools/v335-seeds/C4.json');
const arSeeds = fs.existsSync(arSeedFile) ? JSON.parse(fs.readFileSync(arSeedFile, 'utf8')) : [];
for (const seed of arSeeds) fs.writeFileSync(path.join(arSeedDir, `v335-${seed.name}.architecture.json`), JSON.stringify(seed.doc));
const arInputs = [...['upstream/examples', 'tests/fixtures/diagrams', 'tests/fixtures/cli/inputs']
  .flatMap((dir) => fs.readdirSync(path.join(ROOT, dir)).filter((name) => name.endsWith('.architecture.json')).map((name) => `${dir}/${name}`))
  .filter((input) => !/v335-/.test(input)).sort(),
...arSeeds.map((seed) => `tests/fixtures/diagrams/v335-${seed.name}.architecture.json`)];
const arRows = await arRouterRows(arInputs.map((input) => input.includes('/v335-') ? path.join(arSeedDir, path.basename(input)) : input));
fs.rmSync(arSeedDir, { recursive: true });
for (const row of arRows) if (path.isAbsolute(row.input)) row.input = `tests/fixtures/diagrams/${path.basename(row.input)}`;
const arAnswers = arRows.flatMap((row) => row.routers.flatMap((router) => router.log.filter((entry) => entry.answer)));
const arCount = (kind, value) => arAnswers.filter((entry) => entry.answer === kind && entry.value === value).length;
console.log(`architecture-router: ${arRows.length} inputs, ${arRows.reduce((sum, row) => sum + row.routers.length, 0)} routers; answers `
  + ['acceptSimplification', 'simplifyFinishedRoutes', 'repair'].map((kind) => `${kind} ${arCount(kind, true)}/${arCount(kind, false)}`).join(', '));
if (arRows.length < 15) throw new Error(`architecture-router: thin coverage, ${arRows.length} inputs`);
write('fixtures/js/architecture-router.json', { rows: arRows });
// PORT-023 (C5): the router as the class and ERD renderers drive it. `?c5router` copies of render-erd.mjs and
// render-class.mjs hand each createRouter call to a hook. Per router it records the boxes, the connections it
// was given, the scalar options, the answers of the pure callbacks (sideFor, portOrderFor, preferredCandidates) as a table
// keyed by their arguments (preferredCandidates by conn, start, end and sides; the readability sweep's calls included), and
// a log in call order of every top-level call with its result, every write to the returned `ports` map (erd-routing.mjs:239),
// and every answer of the simplifyFinishedRoutes callbacks (accept, shouldConsider). ClassErdRouterTests builds the router
// from the record, answers the table callbacks by lookup (a miss fails the row) and replays the log. Compiled with
// discoverFixes: false, as the port renders (plan decision 2).
const c5Wrap = (kind) => `(globalThis.__c5Router ? (...routerArgs) => globalThis.__c5Router(createRouter, '${kind}', ...routerArgs) : createRouter)(`;
const [{ compileErd: compileErdLogged }] = await taggedImport('c5router', ['renderers/erd/render-erd.mjs'], {
  'erd-routing.mjs': [['= createRouter(entities, relationships.filter(', `= ${c5Wrap('erd')}entities, relationships.filter(`]],
});
const [{ compileClass: compileClassLogged }] = await taggedImport('c5router', ['renderers/class/render-class.mjs'], {
  'render-class.mjs': [['function compileClass(', 'export function compileClass('],
    ['return createRouter(boxes, relations, {', `return ${c5Wrap('class')}boxes, relations, {`]],
});
const { loadDiagram: loadDiagramPlain } = await imp('renderers/shared/cli.mjs');
const c5RouterRows = (inputs) => {
  const rows = [];
  for (const input of inputs) {
    const type = input.endsWith('.erd.json') ? 'erd' : 'class';
    const outDir = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-c5router-'));
    const exit = process.exit, log = console.error;
    let loaded = null;
    process.exit = (code) => { throw Object.assign(new Error('loader exit'), { loaderExit: code }); };
    console.error = () => {};
    try {
      loaded = loadDiagramPlain({ rendererDir: path.join(UP, `renderers/${type}`), diagramType: type, defaultExample: 'x.json', installProcessBoundary: false,
        argv: [process.execPath, `render-${type}.mjs`, path.isAbsolute(input) ? input : path.join(ROOT, input), path.join(outDir, 'out.html')] });
    } catch (error) { if (error.loaderExit === undefined && !error.archifyDiagnostics?.length) throw error; }
    finally { process.exit = exit; console.error = log; fs.rmSync(outDir, { recursive: true }); }
    if (!loaded) continue;
    const routers = [];
    globalThis.__c5Router = (raw, kind, components, connections, options) => {
      const conns = [...connections];
      const out = (value) => JSON.parse(JSON.stringify(value === undefined ? null : value, (key, v) => {
        if (v && typeof v === 'object' && conns.includes(v)) return { conn: conns.indexOf(v) };
        if (v instanceof Map) return { map: [...v] };
        if (v instanceof Set) return { set: [...v] };
        if (typeof v === 'number' && !Number.isFinite(v)) return { number: String(v) };
        return typeof v === 'function' ? null : v;
      }));
      const record = {
        kind,
        components: [...components.values()].map(({ id, x, y, width, height, cx, cy }) => ({ id, x, y, width, height, cx, cy })),
        connections: conns.map((conn) => JSON.parse(JSON.stringify(conn))),
        options: out(Object.fromEntries(Object.entries(options).filter(([, v]) => typeof v !== 'function'))),
        callbacks: Object.keys(options).filter((key) => typeof options[key] === 'function').sort(),
        table: [], log: [],
      };
      const seen = new Map();
      const keyed = (name, key, value) => {
        const entry = { kind: name, key: out(key), value: out(value) };
        const id = JSON.stringify([entry.kind, entry.key]);
        if (seen.has(id)) {
          if (JSON.stringify(seen.get(id).value) !== JSON.stringify(entry.value)) throw new Error(`c5 router ${input}: ${id} answered twice differently`);
        } else { seen.set(id, entry); record.table.push(entry); }
        return value;
      };
      const wrapped = { ...options };
      if (options.sideFor) wrapped.sideFor = (conn, endpoint) => keyed('sideFor', [conn, endpoint], options.sideFor(conn, endpoint));
      if (options.portOrderFor) wrapped.portOrderFor = (conn, endpoint, side) => keyed('portOrderFor', [conn, endpoint, side], options.portOrderFor(conn, endpoint, side));
      if (options.preferredCandidates) wrapped.preferredCandidates = (context) => keyed('preferredCandidates',
        [context.conn, context.start, context.end, context.fromSide, context.toSide], options.preferredCandidates(context));
      const router = raw(components, connections, wrapped);
      const answered = (name, args, answer) => { record.log.push({ answer: name, args: arHash(out(args)), value: answer }); return answer; };
      const setPort = router.ports.set.bind(router.ports);
      router.ports.set = (conn, value) => { record.log.push({ setPort: conns.indexOf(conn), value: out(value) }); return setPort(conn, value); };
      for (const [name, fn] of Object.entries(router)) {
        if (typeof fn !== 'function') continue;
        router[name] = (...args) => {
          const entry = { call: name, args: out(args.map((arg) => typeof arg === 'function' ? 'function' : arg)) };
          record.log.push(entry);
          const callbacks = args.map((arg, index) => typeof arg !== 'function' ? arg
            : name === 'simplifyFinishedRoutes' && index === 4 ? (candidate) => answered('shouldConsider', [candidate.conn, candidate.points], arg(candidate))
            : (conn, routed, sides, ...rest) => answered(name, [conn, routed?.points, sides, ...rest], arg(conn, routed, sides, ...rest)));
          const result = fn(...callbacks);
          entry.result = name === 'pathFor' ? out(result?.points ?? null) : out(result ?? null);
          return result;
        };
      }
      record.sweep = () => {
        for (const conn of conns) {
          if (!components.has(conn.from) || !components.has(conn.to)) continue;
          router.pathFor(conn);
          router.connectionEndpointSide(conn, 'source');
          router.connectionEndpointSide(conn, 'target');
        }
      };
      routers.push(record);
      return router;
    };
    const { diagram, template, sourceEvidence } = loaded;
    try {
      if (type === 'erd') { const compiled = compileErdLogged(diagram, { template, sourceEvidence, discoverFixes: false }); compiled.validate(); compiled.renderSvg(); }
      else { const compiled = compileClassLogged(diagram, { template, sourceEvidence, discoverFixes: false }); compiled.validateClassDiagram(); compiled.renderSvg(); }
    } catch (error) { if (!error.archifyDiagnostics?.length) throw error; }
    finally { delete globalThis.__c5Router; }
    for (const router of routers) { router.log.push({ sweep: true }); router.sweep(); delete router.sweep; }
    if (routers.length) rows.push({ input, routers });
  }
  return rows;
};
const c5SeedFile = path.join(ROOT, 'tools/v335-seeds/C5.json');
const c5Seeds = fs.existsSync(c5SeedFile) ? JSON.parse(fs.readFileSync(c5SeedFile, 'utf8')) : [];
const c5SeedDir = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-c5-seeds-'));
for (const seed of c5Seeds) fs.writeFileSync(path.join(c5SeedDir, `v335-${seed.name}.${seed.type}.json`), JSON.stringify(seed.doc));
// The v350 seeds found by search (a name that is not six hex digits) stay out: one placed diagram records up to 50 routers,
// and their SVGs are compared anyway. They reach this folder after this capture, so a second run would record them.
const c5Inputs = [...['upstream/examples', 'tests/fixtures/diagrams', 'tests/fixtures/cli/inputs']
  .flatMap((dir) => fs.readdirSync(path.join(ROOT, dir)).filter((name) => /\.(erd|class)\.json$/.test(name)).map((name) => `${dir}/${name}`))
  .filter((input) => !/v335-|v350-(?![0-9a-f]{6}\.)/.test(input)).sort(),
...c5Seeds.map((seed) => path.join(c5SeedDir, `v335-${seed.name}.${seed.type}.json`))];
const c5Rows = c5RouterRows(c5Inputs);
fs.rmSync(c5SeedDir, { recursive: true });
for (const row of c5Rows) if (path.isAbsolute(row.input)) row.input = `tests/fixtures/diagrams/${path.basename(row.input)}`;
console.log(`class-erd-router: ${c5Rows.length} inputs, ${c5Rows.reduce((sum, row) => sum + row.routers.length, 0)} routers`);
if (c5Rows.length < 40) throw new Error(`class-erd-router: thin coverage, ${c5Rows.length} inputs`);
write('fixtures/js/class-erd-router.json', { rows: c5Rows });
// PORT-025 (C7): the dataflow model (plan decision 4), tests/fixtures/js/dataflow-model.json, replayed by DataflowModelTests.
// v3.5.0 rebuilt this loop: a build takes a port plan instead of a boolean, the row compile recurses into refits, and more
// searches call attempt() outside the bypass loop. The recorder keeps to the loop; DataflowModelRecorder.cs follows in PORT-062.
// A `?c7model` instance of the compiler reports to globalThis.__dfModel while the real compile runs the port's way
// (discoverFixes: false and the CLI's verifier, so the spread-rows fallback runs as under render-dataflow.mjs), over the
// inputs of the dataflow render goldens and the C7 seeds. Two parts; `flow` is always an index into dataflow.flows, and a
// non-finite number (the stretch of a zero-length route) is written as a string ("Infinity").
// stageRows: one row per assignStageRows call (dataflow-layout.mjs:78), in call order:
//   { input, nodes: [{id, stage, row?}], flows: [{from, to}], options: {canReorder, areaTop, areaBottom},
//     boxes: per node the measured boxes {row, x, y, width, height}: measureNode(node, row) for rows 0..4 when the node has
//       no row, else the one measureNode(node),
//     result: {baseline: [row per node], ordered: [row per node] | null} | {error: {code, searchStates?}},
//     states: search states counted (stage-rows.mjs `states`, null if the search never finished), limited: bool | null }
// bypass: one row per input that compiled at rows, { input, compiles }: one entry per compileAtRows call (:637), in order:
//   { rows: [row per node], compareRows, builds, result }
//   result: {crossings, bends, distance, maxBends, routesOverSuggestedBends, maxStretch} when compareRows, {} otherwise,
//     {failed: [codes]} when it threw a layout failure.
//   builds: one per buildWithBypass(portPlan) (:835), whichever search asked for it:
//     { plan: PLAN, baseline, phases }; PLAN is the port plan with a flow written as {flow: index}, a Map as its entries
//     baseline: METRICS (the build's capture, proposals.mjs:257; {} when it captured nothing) | {null: true} (no rebalanced
//       port, :216) | {failed: [codes]}
//     phases: in order, { phase: 'options' | 'compact0' | 'compact1', options: [KEY] (the list tried), candidates }
//     candidates: in order, { proposal: KEY, label, ink, metrics, verdict }
//       label: the probe label move of a left/right proposal (proposals.mjs:20-49): 'moved' | 'rejected' | 'not-rail' | null
//       ink: bypassInkIsClear (:207): true | false | null (not reached)
//       metrics: METRICS of the probe build without `points`, `options`, `compactOptions`; null when nothing was captured
//       verdict: 'accepted' | 'null' (the build returned null) | {failed: [codes]} (layout failure) |
//         {rejected: 'width' | 'height' | 'bends' | 'stretch' | 'afterBends' | 'length' | 'budget', flow?} (the first
//         threshold of compiler :286-291 that fails, `flow` for bends/stretch; checked against the branch upstream takes)
//   METRICS = {width, height, crossings, bends, crossedPairs: [[key, count]], routes: [{flow, bends, length, stretch, stroke,
//     markerScale, sides: {fromSide, toSide}, rect: {x, y, width, height, lx, ly} | null, points}], options: [KEY],
//     compactOptions: [KEY]}
//   KEY = {flow, side, rail, points}, plus savedLength and savedCrossings for a compact option.
const c7SeedFile = path.join(ROOT, 'tools/v335-seeds/C7.json');
const c7Seeds = fs.existsSync(c7SeedFile) ? JSON.parse(fs.readFileSync(c7SeedFile, 'utf8')) : [];
const [{ compileDataflow: compileDataflowModel }] = await taggedImport('c7model', ['renderers/dataflow/dataflow-compiler.mjs'], {
  'dataflow-layout.mjs': [['  return assignStageRows(dataflow.nodes, dataflow.flows, {', '  return globalThis.__dfModel.stageRows(assignStageRows, dataflow.nodes, dataflow.flows, {']],
  'stage-rows.mjs': [
    ['    if (limited) reportFailure(failure, true);', '    if (limited) { globalThis.__dfModel.searched(states, true); reportFailure(failure, true); }'],
    ['  if (failure) reportFailure(failure, false);', '  globalThis.__dfModel.searched(states, false);\n  if (failure) reportFailure(failure, false);'],
  ],
  'dataflow-compiler.mjs': [
    ['  const { automaticShowcase, initialViewBox, contextFontMinimum, measureNode, fitCaption, cardMinimum } = geometry;',
      '  const { automaticShowcase, initialViewBox, contextFontMinimum, measureNode, fitCaption, cardMinimum } = geometry;\n  const __model = globalThis.__dfModel.compile(dataflow, compareRows);'],
    ['    let baseline = {};\n    let svg = attempt(portPlan, null, baseline);',
      '    const __build = __model.build(portPlan);\n    let baseline = {};\n    let svg;\n    try { svg = attempt(portPlan, null, baseline); } catch (error) { __build.failed(error); throw error; }\n    __build.baseline(baseline, svg);'],
    ['          const proposalSvg = attempt(portPlan, { ...proposal, baseline }, candidate);\n          if (proposalSvg === null) continue;',
      '          const __candidate = __build.candidate(proposal);\n          const proposalSvg = attempt(portPlan, { ...proposal, baseline }, candidate);\n          __candidate.measured(candidate);\n          if (proposalSvg === null) { __candidate.returnedNull(); continue; }'],
    ['          const before = baseline.routes.get(proposal.flow), after = candidate.routes.get(proposal.flow);',
      '          const before = baseline.routes.get(proposal.flow), after = candidate.routes.get(proposal.flow);\n          __candidate.judge(baseline, candidate, before, after, withinCrossingBudget);'],
    ['            svg = proposalSvg;\n            baseline = candidate;\n            return true;\n          }\n        } catch (error) {\n          if (!layoutFailure(error)) throw error;\n        }',
      '            __candidate.adopt(true);\n            svg = proposalSvg;\n            baseline = candidate;\n            return true;\n          }\n          __candidate.adopt(false);\n        } catch (error) {\n          if (!layoutFailure(error)) throw error;\n          __build.layoutFailure(error);\n        }'],
    ['    tryOptions(baseline.options, candidate =>', "    __build.phase('options', baseline.options);\n    tryOptions(baseline.options, candidate =>"],
    ['      if (!tryOptions(baseline.compactOptions, candidate =>', '      __build.phase(`compact${pass}`, baseline.compactOptions);\n      if (!tryOptions(baseline.compactOptions, candidate =>'],
    ['      || dataflow.nodes.some(node => node.height !== undefined || node.yOffset !== undefined)) return svg;',
      '      || dataflow.nodes.some(node => node.height !== undefined || node.yOffset !== undefined)) return __model.done(svg);'],
    ['    return compareRows ? { ...svg, finishRouting } : finishRouting();', '    __model.done(svg);\n    return compareRows ? { ...svg, finishRouting } : finishRouting();'],
    ['        if (recovered !== null) return recovered;', '        if (recovered !== null) return __model.done(recovered);'],
    ['    throw initial;\n  }\n}', '    __model.failed(initial);\n    throw initial;\n  }\n}'],
  ],
  'dataflow-proposals.mjs': [
    ['        if (points.length !== 4 || points[1][0] !== points[2][0]) return null;', "        if (points.length !== 4 || points[1][0] !== points[2][0]) { globalThis.__dfModel.label('not-rail'); return null; }"],
    ['        if (!accepted) return null;', "        if (!accepted) { globalThis.__dfModel.label('rejected'); return null; }\n        globalThis.__dfModel.label('moved');"],
    ['      if (probe && !bypassInkIsClear(routes, labels)) return null;', '      if (probe && !globalThis.__dfModel.ink(bypassInkIsClear(routes, labels))) return null;'],
  ],
});
const { loadDiagramWithBrandMarks: loadDataflow, renderDiagramHtml: renderDataflowHtml } = await imp('renderers/shared/cli.mjs');
const { checkRenderOutputHtml: checkDataflowHtml } = await imp('scripts/check-render-output.mjs');
const { rowTops: dfRowTops } = await imp('renderers/dataflow/dataflow-layout.mjs');
// render-dataflow.mjs:36-47: the verifier the CLI passes to compileDataflow.
const dataflowVerifier = ({ diagram: dataflow, template, sourceEvidence }, qualityProfile) => {
  const artifact = { template, diagramType: 'dataflow', meta: dataflow.meta, cards: dataflow.cards, sourceEvidence, diagram: dataflow };
  return (candidateSvg, diagram, { complete = false, onViewportHeightIssue } = {}) => {
    const checked = checkDataflowHtml(renderDataflowHtml({ ...artifact, diagram, meta: diagram.meta, cards: diagram.cards, svg: candidateSvg }));
    const { metrics, issues } = checked.composition;
    if (metrics.viewportHeightIssues > 0) onViewportHeightIssue?.();
    return checked.ok && (qualityProfile !== 'showcase' || metrics.viewportHeightIssues === 0)
      && (!complete || (metrics.desktopReadabilityIssues === 0 && issues.length === 0));
  };
};
const dfModelJson = (value) => JSON.parse(JSON.stringify(value, (key, v) => (typeof v === 'number' && !Number.isFinite(v) ? String(v) : v)));
const dfCodes = (error) => error.archifyDiagnostics.map(({ code }) => code);
const dfModelRows = { stageRows: [], bypass: [] };
const dfModelInputs = [
  ...['product-analytics', 'event-stream'].map((name) => [`upstream/examples/${name}.dataflow.json`, path.join(ROOT, `upstream/examples/${name}.dataflow.json`)]),
  ...['label-visibility', 'v1-baseline.product-analytics', 'legacy-narrow', 'product-analytics.brand', 'bidirectional-labels', 'first-draft.joint-label-routing',
    'first-draft.ml-features', 'first-draft.rejected-grid-recovery', 'first-draft.vertical-label-corridor', 'first-draft.vertical-label-neighbour',
    'first-draft.mixed-port-recovery', 'five-stage', 'pipeline', 'v335-no-rows']
    .map((name) => [`tests/fixtures/diagrams/${name}.dataflow.json`, path.join(ROOT, `tests/fixtures/diagrams/${name}.dataflow.json`)]),
];
const dfModelDir = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-c7-model-'));
for (const seed of c7Seeds) {
  const file = path.join(dfModelDir, `v335-${seed.name}.dataflow.json`);
  fs.writeFileSync(file, JSON.stringify(seed.doc));
  dfModelInputs.push([`tests/fixtures/diagrams/v335-${seed.name}.dataflow.json`, file]);
}
for (const [input, file] of dfModelInputs) {
  const loaded = await loadDataflow({ rendererDir: path.join(UP, 'renderers/dataflow'), diagramType: 'dataflow', defaultExample: 'x.json',
    installProcessBoundary: false, argv: [process.execPath, 'render-dataflow.mjs', file, path.join(dfModelDir, 'out.html')] });
  const qualityProfile = cleanEnv.ARCHIFY_QUALITY_PROFILE || loaded.diagram.meta?.quality_profile;
  const compiles = [];
  let rowsCall = null, current = {};   // a probe outside the bypass loop writes to a record nobody keeps
  globalThis.__dfModel = {
    stageRows(assign, nodes, flows, options) {
      const box = (node, row) => { const b = options.measureNode(node, row); return { row: b.row, x: b.x, y: b.y, width: b.width, height: b.height }; };
      rowsCall = { input, nodes: nodes.map(({ id, stage, row }) => ({ id, stage, ...(row === undefined ? {} : { row }) })),
        flows: flows.map(({ from, to }) => ({ from, to })),
        options: { canReorder: options.canReorder, areaTop: options.areaTop, areaBottom: options.areaBottom },
        boxes: nodes.map((node) => (node.row === undefined ? dfRowTops.map((_, row) => box(node, row)) : [box(node, node.row)])),
        result: null, states: null, limited: null };
      dfModelRows.stageRows.push(rowsCall);
      try {
        const result = assign(nodes, flows, options);
        rowsCall.result = { baseline: result.baseline.map(({ row }) => row), ordered: result.ordered ? result.ordered.map(({ row }) => row) : null };
        return result;
      } catch (error) {
        if (!error.archifyDiagnostics?.length) throw error;
        const [{ code, evidence }] = error.archifyDiagnostics;
        rowsCall.result = { error: { code, ...(evidence?.searchStates !== undefined ? { searchStates: evidence.searchStates } : {}) } };
        throw error;
      }
    },
    searched(states, limited) { rowsCall.states = states; rowsCall.limited = limited; },
    compile(dataflow, compareRows) {
      const flowIndex = new Map(dataflow.flows.map((flow, index) => [flow, index]));
      const key = (p) => ({ flow: flowIndex.get(p.flow), side: p.side, rail: p.rail, points: p.points,
        ...(p.savedLength !== undefined ? { savedLength: p.savedLength, savedCrossings: p.savedCrossings } : {}) });
      const metrics = (capture, full) => (capture.routes === undefined ? null : {
        width: capture.width, height: capture.height, crossings: capture.crossings, bends: capture.bends, crossedPairs: [...capture.crossedPairs],
        routes: [...capture.routes].map(([flow, r]) => ({ flow: flowIndex.get(flow), bends: r.bends, length: r.length, stretch: r.stretch, stroke: r.stroke,
          markerScale: r.markerScale, sides: { fromSide: r.sides.fromSide, toSide: r.sides.toSide },
          rect: r.rect ? { x: r.rect.x, y: r.rect.y, width: r.rect.width, height: r.rect.height, lx: r.rect.lx, ly: r.rect.ly } : null,
          ...(full ? { points: r.points } : {}) })),
        ...(full ? { options: capture.options.map(key), compactOptions: capture.compactOptions.map(key) } : {}),
      });
      const plan = (value) => value instanceof Map || value instanceof Set ? [...value].map(plan)
        : flowIndex.has(value) ? { flow: flowIndex.get(value) }
        : Array.isArray(value) ? value.map(plan)
        : value && typeof value === 'object' ? Object.fromEntries(Object.entries(value).map(([k, v]) => [k, plan(v)])) : value;
      const entry = { rows: dataflow.nodes.map(({ row }) => row), compareRows, builds: [], result: null };
      compiles.push(entry);
      return {
        build(portPlan) {
          const build = { plan: plan(portPlan), baseline: null, phases: [] };
          entry.builds.push(build);
          let phase = null;
          return {
            failed(error) { if (error?.archifyDiagnostics) build.baseline = { failed: dfCodes(error) }; },
            baseline(capture, svg) { build.baseline = svg === null ? { null: true } : metrics(capture, true) ?? {}; },
            phase(name, options) { phase = { phase: name, options: (options ?? []).map(key), candidates: [] }; build.phases.push(phase); },
            layoutFailure(error) { current.verdict = { failed: dfCodes(error) }; current = {}; },
            candidate(proposal) {
              const c = { proposal: key(proposal), label: null, ink: null, metrics: null, verdict: null };
              phase.candidates.push(c);
              current = c;
              let judged;
              return {
                measured(capture) { c.metrics = metrics(capture, false); },
                returnedNull() { c.verdict = 'null'; current = {}; },
                // fits() (dataflow-compiler.mjs:822) and :846-848 in their order, stopping at the first failing threshold.
                judge(baseline, candidate, before, after, withinCrossingBudget) {
                  let rejected = !(candidate.width <= baseline.width) ? { rejected: 'width' }
                    : !(candidate.height <= baseline.height + 36) ? { rejected: 'height' } : null;
                  if (!rejected) {
                    for (const [flow, route] of candidate.routes) {
                      const base = baseline.routes.get(flow);
                      if (!(route.bends <= base.bends)) { rejected = { rejected: 'bends', flow: flowIndex.get(flow) }; break; }
                      if (!(route.stretch <= Math.max(1.35, base.stretch) + 0.0001)) { rejected = { rejected: 'stretch', flow: flowIndex.get(flow) }; break; }
                    }
                  }
                  rejected ??= !(after.bends <= 2) ? { rejected: 'afterBends' } : !(after.length <= before.length * 1.38) ? { rejected: 'length' }
                    : !withinCrossingBudget(candidate) ? { rejected: 'budget' } : null;
                  judged = rejected ?? 'accepted';
                },
                adopt(accepted) {
                  if ((judged === 'accepted') !== accepted) throw new Error(`dataflow-model ${input}: verdict ${JSON.stringify(judged)}, upstream ${accepted ? 'adopted' : 'rejected'}`);
                  c.verdict = judged;
                  current = {};
                },
              };
            },
          };
        },
        done(result) {
          entry.result = compareRows && result ? { crossings: result.crossings, bends: result.bends, distance: result.distance, maxBends: result.budget.maxBends,
            routesOverSuggestedBends: result.budget.routesOverSuggestedBends, maxStretch: result.budget.maxStretch } : {};
          return result;
        },
        failed(error) { entry.result = { failed: dfCodes(error) }; },
      };
    },
    label(kind) { current.label = kind; },
    ink(clear) { current.ink = clear; return clear; },
  };
  try {
    diag.withIsolatedDiagnosticRecording(() => compileDataflowModel({ dataflow: loaded.diagram, qualityProfile, discoverFixes: false,
      verifyRenderedSvg: dataflowVerifier(loaded, qualityProfile) }), { capture: true });
  } catch (error) { if (!error.archifyDiagnostics?.length) throw error; }
  finally { delete globalThis.__dfModel; }
  if (compiles.length) dfModelRows.bypass.push({ input, compiles });
}
fs.rmSync(dfModelDir, { recursive: true });
const dfCandidates = dfModelRows.bypass.flatMap(({ compiles }) => compiles.flatMap(({ builds }) => builds.flatMap(({ phases }) => phases.flatMap(({ candidates }) => candidates))));
console.log(`dataflow-model: ${dfModelRows.stageRows.length} stage-row searches, ${dfModelRows.bypass.length} inputs, ${dfCandidates.length} bypass candidates `
  + `(${dfCandidates.filter(({ verdict }) => verdict === 'accepted').length} accepted)`);
if (dfModelRows.bypass.length < 15 || !dfCandidates.length) throw new Error('dataflow-model: thin coverage');
write('fixtures/js/dataflow-model.json', dfModelJson(dfModelRows));

// --- change-marks.mjs (PORT-026): every export over a grid. It runs in a fresh child process (plan review F3):
// translateMessage reads i18n's DOCUMENT_CATALOGS, which every diagram load above rewrites through registerLocale.
// Non-finite numbers travel as strings ('NaN', 'Infinity'); a missing option or text is a missing key.
async function changeMarksGrid() {
  const cm = await imp('renderers/shared/change-marks.mjs');
  const num = (n) => (Number.isFinite(n) ? n : String(n));
  const box = (b) => b && { x: num(b.x), y: num(b.y), width: num(b.width), height: num(b.height) };
  const ENTRY_KEYS = ['kind', 'label', 'change', 'present', 'interactive', 'swatchWidth', 'swatchGap', 'className', 'marker', 'dash'];
  const entryShape = (e) => {
    const extra = Object.keys(e).filter((k) => !ENTRY_KEYS.includes(k));
    if (extra.length) throw new Error(`change-marks: legend entry field(s) the C# LegendEntry lacks: ${extra}`);
    return { kind: e.kind, label: e.label ?? null, change: e.change ?? null, present: e.present ?? false, interactive: e.interactive ?? null,
      swatchWidth: e.swatchWidth ?? null, swatchGap: e.swatchGap ?? null, className: e.className ?? null, marker: e.marker ?? null, dash: e.dash ?? null };
  };

  // changeReviewFor: upstream's own cases (change-marks.test.mjs:120-143, 321-332, 361-381) plus the edges of membersOf and
  // fixedEmphasisMarkers. `probes` are items outside the input, asked of the same review.
  const reviewCases = [
    { name: 'no-argument', input: null },
    { name: 'empty', input: {} },
    { name: 'inert-unchanged', input: { nodes: [{ id: 'a' }, { id: 'b', change: 'unchanged' }], edges: [{ from: 'a', to: 'b' }] } },
    { name: 'upstream-1hop', input: { nodes: [{ id: 'a', change: 'modified' }, { id: 'b' }, { id: 'c' }, { id: 'd' }],
      edges: [{ from: 'a', to: 'b' }, { from: 'c', to: 'd', change: 'removed' }], frames: [{ wraps: ['d'] }] },
    probes: { frames: [{ wraps: ['a', 'd'] }] } },
    { name: 'marked-node', input: { nodes: [{ id: 'a', change: 'added', emphasis: true }, { id: 'b' }, { id: 'c' }, { id: 'e', change: 'unchanged' }],
      edges: [{ from: 'a', to: 'b' }, { from: 'b', to: 'c' }, { from: 'c', to: 'e', emphasis: true }] } },
    { name: 'marked-edge', input: { nodes: [{ id: 'a' }, { id: 'b' }, { id: 'c' }],
      edges: [{ from: 'a', to: 'b', change: 'added' }, { from: 'b', to: 'c' }, { from: 'a', to: 'c', change: 'unchanged' }] } },
    { name: 'marked-frame', input: { nodes: [{ id: 'a' }, { id: 'b' }, { id: 'c', change: 'removed' }, { id: 'd' }],
      edges: [{ from: 'd', to: 'a' }],
      frames: [{ id: 'f', change: 'modified', members: ['a', 'b'] }, { id: 'g', members: ['c'] }, { id: 'h', members: ['d'] }, { id: 'i', change: 'unchanged', wraps: ['b'] }] } },
    { name: 'empty-members', input: { nodes: [{ id: 'a', change: 'added' }, { id: 'b' }, { id: 'c' }],
      frames: [{ members: [], wraps: ['b'], change: 'removed' }, { members: [], wraps: ['a'] }, { wraps: ['c'], change: 'added' }, {}] },
    probes: { nodes: [{ id: 'zz' }], frames: [{ members: ['a'], wraps: [] }] } },
    { name: 'emphasis-unmarked', input: { nodes: [{ id: 'a' }, { id: 'b' }], edges: [{ from: 'a', to: 'b', emphasis: true }] } },
    { name: 'emphasis-string', input: { nodes: [{ id: 'a' }, { id: 'b' }], edges: [{ from: 'a', to: 'b', emphasis: 'true' }] } },
    { name: 'emphasis-on-marked-edge', input: { nodes: [{ id: 'a' }, { id: 'b' }], edges: [{ from: 'a', to: 'b', emphasis: true, change: 'removed' }] } },
    { name: 'upstream-fixed-and-change', input: { nodes: [{ id: 'a' }, { id: 'b' }],
      edges: [{ from: 'a', to: 'b', change: 'added' }, { from: 'b', to: 'a', emphasis: true }] } },
    { name: 'frame-only', input: { frames: [{ change: 'modified', members: ['x'] }] }, probes: { nodes: [{ id: 'x' }, { id: 'y' }], edges: [{ from: 'x', to: 'y' }] } },
    { name: 'missing-ids', input: { nodes: [{ change: 'added' }, { id: 'b' }, {}], edges: [{ to: 'b' }, { from: 'q', to: 'r' }] } },
  ];
  const reviews = {};
  const review = reviewCases.map(({ name, input, probes = {} }) => {
    const r = input === null ? cm.changeReviewFor() : cm.changeReviewFor(input);
    reviews[name] = r;
    const rows = (key, context, attrsFor) => [...(input?.[key] ?? []), ...(probes[key] ?? [])].map((item) => [item, context(item), attrsFor(r, item)]);
    return { name, input, probes, active: r.active, fixedEmphasisMarkers: r.fixedEmphasisMarkers,
      nodes: rows('nodes', r.nodeContext, cm.changeNodeAttrs), edges: rows('edges', r.edgeContext, cm.changeEdgeAttrs),
      frames: rows('frames', r.frameContext, cm.changeFrameAttrs), definitions: cm.changeMarkerDefinitions(r) };
  });

  // Per-item helpers over every state and emphasis spelling.
  const items = [null, {}];
  for (const change of [undefined, null, 'added', 'modified', 'removed', 'unchanged', 'renamed', 'Added', 5]) {
    for (const emphasis of [undefined, true, 'true', false, 1]) {
      const item = {};
      if (change !== undefined) item.change = change;
      if (emphasis !== undefined) item.emphasis = emphasis;
      if (Object.keys(item).length) items.push(item);
    }
  }
  const itemRows = items.map((item) => ({ item, itemAttrs: cm.changeItemAttrs(item), marked: cm.isChangeMarked(item),
    labelExtra: cm.changeEdgeLabelExtraWidth(item), prefix: cm.renderChangeEdgePrefix(item), frameBadgeWidth: cm.changeFrameBadgeWidth(item),
    strokeVar: cm.changeStrokeVar(item), badge: cm.renderChangeBadge(item, { x: 10, y: 20 }) }));

  const badgeItems = ['added', 'modified', 'removed', 'unchanged'].map((change) => ({ change }));
  const badgeOpts = [{ x: 10, y: 20 }, { x: 10, y: 20, size: 'row' }, { x: 10, y: 20, size: 'bogus' }, { x: 10, y: 20, size: 'row', fontSize: 9 },
    { x: 10, y: 20, fontSize: 10.5 }, { x: 10.05, y: 3.25 }, { x: -4.45, y: -0.65, size: 'row' }, { x: 0.15, y: 7.75, fontSize: 8.25 }, { x: 123.456, y: 78.951 }];
  const badges = badgeItems.flatMap((item) => badgeOpts.map((opts) => [item, opts, cm.renderChangeBadge(item, opts)]));

  // nodeChangeBadgePos: rx, rightInset, minTop (finite, NaN, Infinity) and avoid (null, [], [false], clear and blocking boxes)
  // on tall, short, narrow and exactly-threshold rects.
  const rectsForBadge = [{ x: 100, y: 50, width: 160, height: 60 }, { x: 100, y: 50, width: 160, height: 20 }, { x: 0, y: 0, width: 20, height: 40 },
    { x: 10, y: 10, width: 120, height: 36 }, { x: 10, y: 10, width: 120, height: 35.9 }, { x: 10.33, y: 7.77, width: 123.45, height: 80 },
    { x: -40, y: -3, width: 64, height: 48 }];
  const clearBox = { x: 140, y: 72, width: 80, height: 14 };
  const blockingBox = { x: 110, y: 56, width: 145, height: 14 };
  const badgePosOpts = [{}, { rx: 6 }, { rx: 10 }, { rightInset: 26 }, { rx: 8, rightInset: 30 }, { minTop: 60 }, { minTop: -10 }, { minTop: 0 },
    { minTop: NaN }, { minTop: Infinity }, { minTop: -Infinity }, { avoid: null }, { avoid: [] }, { avoid: [false] }, { avoid: [clearBox] },
    { avoid: [blockingBox] }, { avoid: [false, clearBox] }, { avoid: [clearBox, blockingBox] }, { avoid: [cm.centredTextBox(30, 30, 12, 'Wide title text')] },
    { avoid: [clearBox], rightInset: 26 }, { avoid: [], minTop: 70 }, { avoid: [], minTop: NaN, rx: 6 }];
  const nodeBadgePos = rectsForBadge.flatMap((rect) => badgePosOpts.map((opts) => [rect,
    { ...opts, ...('minTop' in opts ? { minTop: num(opts.minTop) } : {}), ...(opts.avoid ? { avoid: opts.avoid.map((b) => box(b)) } : {}) },
    cm.nodeChangeBadgePos(rect, opts)]));

  const texts = [undefined, null, '', 'Checkout API', '漢字ラベル', '✅ done', '👨‍👩‍👧', 'Ledger – v2 (beta)'];
  const textBoxes = texts.flatMap((text) => [[40, 30, 12], [12.5, 7.25, 10.5], [0, 0, 9]].map(([x, baseline, fontSize]) => ({
    x, baseline, fontSize, ...(text === undefined ? {} : { text }),
    centred: cm.centredTextBox(x, baseline, fontSize, text), frameTitle: cm.frameTitleBox(x, baseline, fontSize, text) })));

  const titles = [{ x: 60, y: 20, width: 80, height: 16 }, { x: 12.34, y: 5.55, width: 33.333, height: 11.7 }, cm.frameTitleBox(18, 30, 11, '漢字 lane')];
  const fallback = { x: 390, y: 30 };
  const frameOpts = [{}, { maxRight: 400, fallback }, { maxRight: 150, fallback }, { maxRight: 150 }, { maxRight: 162, fallback }, { maxRight: 161.9, fallback },
    { fallback }, { maxRight: Infinity, fallback }, { maxRight: 90, fallback: cm.nodeChangeBadgePos({ x: 0, y: 0, width: 120, height: 60 }, { rx: 8 }) }];
  const frameBadgePos = titles.flatMap((title) => frameOpts.map((opts) => [title,
    { ...opts, ...('maxRight' in opts ? { maxRight: num(opts.maxRight) } : {}) }, cm.frameChangeBadgePos(title, opts)]));

  // Legend entries. Reviews by name; locales include an RTL and a CJK catalog, an unknown tag and none.
  const legendConfigs = [undefined, null, {}, { mode: 'auto' }, { mode: 'all' }, { mode: 'hidden' }];
  const changeLegend = ['empty', 'upstream-1hop', 'emphasis-unmarked'].flatMap((name) => legendConfigs.flatMap((config) =>
    ['en', 'ar', 'zh-CN', 'xx', undefined].map((locale) => ({ review: name, ...(config === undefined ? {} : { config }), ...(locale === undefined ? {} : { locale }),
      entries: cm.changeLegendEntries(reviews[name], config, locale).map(entryShape) }))));

  const legendEntries = [
    { kind: 'backend', label: 'Backend' },
    { kind: 'database', label: 'Database', present: true, interactive: true },
    { kind: 'security', className: 'a-security', marker: 'arrowhead-security', label: 'Security', swatchWidth: 20, present: true, interactive: true },
    { kind: 'return', className: 'a-default', marker: 'arrowhead', dash: '3,5', label: 'Return' },
    { kind: 'dashed', className: 'a-dashed', marker: 'arrowhead-dashed', label: 'Async' },
    { kind: 'emph', className: 'a-emphasis', marker: 'arrowhead-emphasis', label: 'Emphasis' },
    { kind: 'sec-empty', className: 'a-security', dash: '', label: 'Empty dash' },
    { kind: 'emph-empty', className: 'a-emphasis', dash: '', label: 'Empty dash, no default' },
    { kind: 'cls', className: 'c-backend', marker: 'arrowhead-security', label: 'Not a line type' },
    { kind: 'swatch-a', className: 'A-security', label: 'Case' },
  ];
  const reviewConfigs = [undefined, { mode: 'all' }, { mode: 'auto' }, { mode: 'hidden' }, { entries: { backend: { visible: true } } },
    { entries: { backend: { visible: 'true' } } }, { entries: { backend: { visible: false }, database: { visible: true } } }, { entries: { backend: 'visible' } }];
  const reviewLegend = ['empty', 'upstream-1hop'].flatMap((name) => reviewConfigs.flatMap((config) =>
    [undefined, [], ['backend'], ['backend', 'database', 'security']].map((nodeKinds) => {
      const result = nodeKinds === undefined ? cm.reviewLegendEntries(reviews[name], legendEntries, config)
        : cm.reviewLegendEntries(reviews[name], legendEntries, config, nodeKinds);
      return { review: name, ...(config === undefined ? {} : { config }), ...(nodeKinds === undefined ? {} : { nodeKinds }),
        sameInstance: result === legendEntries, entries: result.map(entryShape) };
    })));

  const swatchEntries = [{ kind: 'change-added', label: 'x', change: 'added', x: 10, baseline: 30 }, { kind: 'change-removed', label: 'x', change: 'removed', x: 12.5, baseline: 8.25 },
    { kind: 'change-unchanged', label: 'x', change: 'unchanged', x: 0, baseline: 0 }, { kind: 'backend', label: 'x', x: 10, baseline: 30 },
    { kind: 'empty', label: 'x', change: '', x: 10, baseline: 30 }, { kind: 'esc', label: 'x', change: '<b>&"', x: -3.3, baseline: 1e-7 }];
  const swatches = swatchEntries.map((entry) => [entry, cm.renderChangeLegendSwatch(entry)]);

  // changeMarkerFor: items x fallbacks (incl. unknown and none) x review (none, inactive, active).
  const markerItems = [null, {}, { emphasis: true }, { emphasis: 'true' }, { change: 'added' }, { change: 'removed', emphasis: true },
    { change: 'unchanged' }, { change: 'unchanged', emphasis: true }, { change: 'modified' }];
  const fallbacks = [undefined, 'arrowhead', 'arrowhead-emphasis', 'arrowhead-security', 'arrowhead-dashed', 'arrowhead-fixed', 'erd-one', 'cl-diamond', 'Arrowhead'];
  const markerReviews = [undefined, 'empty', 'upstream-1hop', 'emphasis-unmarked'];
  const markerFor = markerItems.flatMap((item) => fallbacks.flatMap((fallback) => markerReviews.map((name) => ({
    item, ...(fallback === undefined ? {} : { fallback }), ...(name === undefined ? {} : { review: name }),
    marker: (name === undefined ? cm.changeMarkerFor(item, fallback) : cm.changeMarkerFor(item, fallback, reviews[name])) ?? null }))));

  const toneIds = ['arrowhead', 'arrowhead-emphasis', 'arrowhead-security', 'arrowhead-dashed', 'arrowhead-fixed', 'arrowhead-emphasis-fixed',
    'arrowhead-security-fixed', 'arrowhead-dashed-fixed', 'arrowhead-change-added', 'arrowhead-change-modified', 'arrowhead-change-removed',
    'arrowhead-change-added-fixed', 'erd-one', 'cl-diamond-added', 'foo-fixed', '-fixed', '', 'arrowhead-', 'arrowhead-bounded-3'];
  const markerTone = toneIds.map((id) => [id, cm.changeMarkerTone(id)]);

  return {
    constants: { CHANGE_STATES: cm.CHANGE_STATES, CHANGE_EDGE_PREFIX_PX: cm.CHANGE_EDGE_PREFIX_PX, CHANGE_BADGE_INSET: cm.CHANGE_BADGE_INSET,
      CHANGE_FRAME_BADGE_GAP: cm.CHANGE_FRAME_BADGE_GAP },
    reviewLegendInput: legendEntries.map(entryShape),
    review, items: itemRows, badges, nodeBadgePos, textBoxes, frameBadgePos, changeLegend, reviewLegend, swatches, markerFor, markerTone,
  };
}
{
  const grid = JSON.parse(execFileSync(process.execPath, [fileURLToPath(import.meta.url), '--change-marks-grid'],
    { encoding: 'utf8', env: cleanEnv, maxBuffer: 64 * 1024 * 1024 }));
  console.log(`change-marks: ${Object.entries(grid).filter(([key]) => key !== 'constants').map(([key, rows]) => `${key} ${rows.length}`).join(', ')}`);
  write('fixtures/js/change-marks.json', grid);
}
// PORT-032 (C14) Task 0: reference-repair.mjs's pure functions, with the probes stubbed (`accept` lists the change sets a
// stub verifies, as JSON), replayed by SharedLayerTests.Reference_repair_*. A diagnostic without `supportedFixes` is a raw
// detail object (upstream's `??=` assigns only there).
{
  const rr = await imp('renderers/shared/reference-repair.mjs');
  const { jointEditList } = await imp('renderers/shared/repair-text.mjs');
  const diagram = {
    diagram_type: 'workflow', schema_version: 2, meta: { title: 'Repairs', viewBox: [800, 400] },
    nodes: [{ id: 'api', label: 'API Gateway', sublabel: 'edge traffic' }, { id: 'db', label: 'Database' },
      { id: 'queue', label: 'Job Queue', sublabel: 'async jobs' }, { id: 'web', label: 'Web' }, { id: 'auth', label: 'Auth' }],
    edges: [{ from: 'api', to: 'dbx' }, { from: 'apl', to: 'db' }, { from: 'api', to: 'qeue' }, { from: 'web', to: 'qeue' }, { from: 'web', to: 'aut' }],
  };
  const withCards = { ...diagram, cards: [{ title: 'Existing', items: ['x'] }] };
  const D = (code, path, evidence = {}, fixes = []) => ({ code, severity: 'error', message: `${code} at ${path}`,
    subject: path === undefined ? {} : { path }, evidence, ...(fixes === null ? {} : { supportedFixes: fixes }) });
  const out = (list) => list.map(({ subject, evidence, supportedFixes }) => ({ subject, evidence, supportedFixes: supportedFixes ?? null }));
  const stub = (accept, calls) => (changes) => { calls.push(changes); return accept === true || (Array.isArray(accept) && accept.includes(JSON.stringify(changes))); };
  const set = (path, value) => ({ op: 'replace', path, value });
  const sceneCases = [
    { name: 'single', diagnostics: [D('a', '/edges/0/to')], changes: [set('/edges/0/to', 'db')], condition: 'If so, ' },
    { name: 'ordered', diagnostics: [D('a', '/nodes/2/label'), D('b', '/edges/0/to', { keep: 1 }), D('c', '/meta/viewBox')],
      changes: [set('/meta/viewBox', [900, 400]), { op: 'remove', path: '/nodes/2/sublabel' }], condition: 'If the canvas can grow, ' },
    { name: 'shared-pointer', diagnostics: [D('w', '/nodes/1/label'), D('a', '/nodes/1/label'), D('b', '/nodes/1/label', {}, ['keep me'])],
      changes: [set('/nodes/1/label', 'DB')], condition: '', affected: [1, 2] },
    { name: 'explicit-primary', diagnostics: [D('a', '/edges/0/to'), D('b', '/edges/3/to')], changes: [set('/edges/3/to', 'queue')],
      condition: 'If so, ', primary: 1 },
    { name: 'many-changes', diagnostics: [D('a', '/edges/0/to')], condition: 'If so, ',
      changes: Array.from({ length: 9 }, (_, index) => ({ op: 'add', path: `/cards/${index}`, value: { title: `t${index}`, items: [index] } })) },
    { name: 'raw-detail', diagnostics: [D('a', '/edges/4/to', {}, null), D('b', '/edges/2/to', {}, null)], changes: [set('/edges/4/to', 'auth')], condition: 'If so, ' },
    { name: 'key-order', diagnostics: [D('a', '/edges/3/to'), D('b', '/edges/4/from'), D('c', '/edges/3/from')], changes: [set('/edges/3/to', 'x')], condition: 'If so, ' },
  ];
  const scene = sceneCases.map((c) => {
    const diagnostics = structuredClone(c.diagnostics);
    rr.addVerifiedSceneRepair(diagram, diagnostics, { kind: 'test-kind', changes: c.changes, condition: c.condition,
      ...(c.affected ? { affected: c.affected.map((index) => diagnostics[index]) } : {}),
      ...(c.primary !== undefined ? { primary: diagnostics[c.primary] } : {}) });
    return { ...c, out: out(diagnostics) };
  });
  const applyCases = [
    [diagram, [set('/nodes/0/label', 'Edge API'), { op: 'remove', path: '/nodes/1/label' }]],
    [diagram, [{ op: 'add', path: '/nodes/1', value: { id: 'new' } }, { op: 'add', path: '/edges/-', value: { from: 'a', to: 'b' } }]],
    [diagram, [{ op: 'remove', path: '/edges/0' }, set('/edges/0', { from: 'x', to: 'y' }), { op: 'add', path: '/cards', value: [{ title: 'c', items: [] }] }]],
    [{ 'a/b': { '~k': 1 }, list: [1, 2, 3] }, [set('/a~1b/~0k', 2), { op: 'add', path: '/a~1b/new', value: [1, { x: 'y' }] }, { op: 'remove', path: '/list/1' }]],
    [withCards, [{ op: 'add', path: '/cards/1', value: { dot: 'slate', title: 'Web', items: ['w'] } }, { op: 'remove', path: '/meta/viewBox' }]],
  ];
  const apply = applyCases.map(([doc, changes]) => { const copy = structuredClone(doc); rr.applyRepairChanges(copy, changes); return { doc, changes, out: copy }; });
  const jointEdits = [
    [set('/a', 'x')], [{ op: 'remove', path: '/b' }], [{ op: 'add', path: '/c/0', value: { title: 'T "q"', items: ['é', 1.5] } }],
    [set('/meta/viewBox', [900, 412.5]), { op: 'remove', path: '/nodes/1/sublabel' }, { op: 'add', path: '/cards', value: [] }, set('/n', null), set('/t', true)],
  ].map((changes) => [changes, jointEditList(changes)]);
  const words = ['api', 'apl', 'ap', 'apii', 'pai', 'aip', 'db', 'dbx', 'bd', 'queue', 'qeue', 'quuee', '', 'a', 'b', 'ab', 'ba', 'abc', 'acb', 'é', 'é', '😀', '😁', 'x😀', 'web', 'wbe', 'auth', 'aut'];
  const oneEdit = words.flatMap((left) => words.map((right) => [left, right, rr.oneEditAway(left, right)]));
  const bundleCases = [
    { name: 'one-id-two-sites', diagnostics: [D('x', '/edges/2/to', { id: 'qeue' }), D('x', '/edges/3/to', { id: 'qeue' })], accept: true },
    { name: 'one-id-two-sites-rejected', diagnostics: [D('x', '/edges/2/to', { id: 'qeue' }, null), D('x', '/edges/3/to', { id: 'qeue' }, null)], accept: false },
    { name: 'distinct-ids', diagnostics: [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/1/from', { id: 'apl' }), D('x', '/edges/4/to', { id: 'aut' })], accept: true },
    { name: 'distinct-ids-no-bundle', diagnostics: [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/2/to', { id: 'qeue' }, null), D('x', '/edges/3/to', { id: 'qeue' }, null)],
      accept: true, bundleDistinctIds: false },
    { name: 'distinct-ids-rejected', diagnostics: [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/2/to', { id: 'qeue' }), D('x', '/edges/3/to', { id: 'qeue' })], accept: false },
    { name: 'ambiguous', diagnostics: [D('x', '/edges/0/to', { id: 'zz' }), D('x', '/edges/1/to', { id: 'zz' })], accept: true },
    { name: 'declared-and-suffix', diagnostics: [D('x', '/edges/0/to', { id: 'db' }), D('x', '/edges/2/to', { id: 'qeue', suffix: '.port' }), D('x', '/edges/3/to', { id: 'qeue', suffix: '.port' })],
      accept: true, verifiedEvidence: true },
    { name: 'no-field', diagnostics: [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/1/from', { id: 'apl' })], accept: true, verifiedField: null, verifiedEvidence: true },
  ];
  const bundles = bundleCases.map((c) => {
    const diagnostics = structuredClone(c.diagnostics);
    const calls = [];
    const repeated = rr.addReferenceBundles(diagram, 'nodes', diagnostics, {
      role: 'node', ...(c.verifiedField === null ? {} : { verifiedField: 'verifiedNodeId' }),
      ...(c.bundleDistinctIds === undefined ? {} : { bundleDistinctIds: c.bundleDistinctIds }),
      verifyReference: (changes, mutate) => { const copy = structuredClone(diagram); mutate(copy, changes); calls.push({ changes, edited: copy.edges }); return c.accept; },
      reference: ({ evidence }) => ({ id: evidence.id, ...(evidence.suffix ? { suffix: evidence.suffix } : {}),
        ...(c.verifiedEvidence ? { verifiedEvidence: (id) => ({ verifiedIds: [id], seen: true }) } : {}) }),
    });
    return { ...c, calls, repeated: diagnostics.flatMap((entry, index) => (repeated.has(entry) ? [index] : [])), out: out(diagnostics) };
  });
  const grouped = [
    [D('x', '/edges/0/to', { id: 'dbx' })], [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/0/to', { id: 'dbx' })],
    [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/1/to', { id: 'dbx' })], [D('x', '/edges/0/to', { id: 'dbx' }), D('x', '/edges/1/from', { id: 'apl' })],
    [D('x', '/edges/0/to', { id: '' }), D('x', '/edges/1/from', { id: 'apl' }), D('x', '/edges/2/to', {})],
  ].map((diagnostics) => { const result = rr.groupedReferenceDiagnostics(diagnostics, ({ evidence }) => evidence.id === undefined ? undefined : { id: evidence.id });
    return { diagnostics, grouped: diagnostics.flatMap((entry, index) => (result.has(entry) ? [index] : [])) }; });
  const E = (path, from, to, unknownNodeId, endpoint = 'target node') => ({ code: 'workflow/unknown-endpoint', severity: 'error', message: `unknown ${unknownNodeId}`,
    subject: { path, from, to }, evidence: { endpoint, unknownNodeId, candidates: ['stale'] }, supportedFixes: ['old fix'] });
  const manyIds = Array.from({ length: 30 }, (_, index) => `node${index}`);
  const endpointCases = [
    { name: 'spelling', ids: ['api', 'db', 'queue', 'web', 'auth'], diagnostics: [E('/edges/0/to', 'api', 'dbx', 'dbx'), E('/edges/1/from', 'apl', 'db', 'apl', 'source node')], accept: ['db', 'api'] },
    { name: 'spelling-unverified', ids: ['api', 'db', 'queue', 'web', 'auth'], diagnostics: [E('/edges/0/to', 'api', 'dbx', 'dbx')], accept: [] },
    { name: 'ambiguous', ids: ['ab', 'ac', 'ad'], diagnostics: [E('/edges/0/to', 'x', 'aa', 'aa')], accept: ['ab'] },
    { name: 'ranked', ids: ['api', 'db', 'queue', 'web', 'auth'], diagnostics: [E('/edges/0/to', 'api', 'zzz', 'zzz')], accept: ['auth', 'web'] },
    { name: 'self-edge', ids: ['api', 'apix'], diagnostics: [E('/edges/0/to', 'api', 'apx', 'apx')], accept: ['api', 'apix'], allowSelfEdges: true },
    { name: 'skip-verify', ids: ['api', 'db'], diagnostics: [E('/edges/0/to', 'api', 'dbx', 'dbx')], accept: ['db'], skip: [0] },
    { name: 'search-skipped', ids: manyIds, diagnostics: [E('/edges/0/to', 'node1', 'nodex', 'nodex')], accept: [], skipped: 'scene-size-limit' },
    { name: 'many-ids', ids: manyIds, diagnostics: [E('/edges/0/to', 'node1', 'zzz', 'zzz')], accept: ['node29'] },
    { name: 'other-code', ids: ['api'], diagnostics: [{ ...E('/edges/0/to', 'api', 'x', 'x'), code: 'tree/unknown-endpoint' }], accept: ['api'] },
  ];
  const endpoints = endpointCases.map((c) => {
    const diagnostics = structuredClone(c.diagnostics);
    const calls = [];
    rr.addEndpointReferenceRepairs(diagnostics, {
      diagramType: 'workflow', ids: c.ids, repairSearchSkipped: c.skipped,
      verifyReference: (candidates, index, field) => { calls.push(['verify', candidates, index, field]); return c.accept.includes(candidates[0]); },
      rank: (eligible, info) => { calls.push(['rank', eligible, info]); return [...eligible].reverse(); },
      ...(c.allowSelfEdges ? { allowSelfEdges: true } : {}), ...(c.skip ? { skipVerify: new Set(c.skip.map((index) => diagnostics[index])) } : {}),
    });
    return { ...c, calls, out: out(diagnostics) };
  });
  const L = (path) => D('overflow', path, { text: 'x' });
  const cardCases = [
    { name: 'sublabel', kind: 'sublabel', diagram, diagnostics: [L('/nodes/2/sublabel'), L('/nodes/0/sublabel')], accept: true },
    { name: 'sublabel-cards', kind: 'sublabel', diagram: withCards, diagnostics: [L('/nodes/0/sublabel')], accept: true },
    { name: 'sublabel-rejected', kind: 'sublabel', diagram, diagnostics: [L('/nodes/0/sublabel')], accept: false },
    { name: 'sublabel-affected', kind: 'sublabel', diagram, diagnostics: [L('/nodes/0/sublabel'), D('w', '/nodes/0/sublabel')], affected: [0], accept: true },
    { name: 'sublabel-title-taken', kind: 'sublabel', diagram: { ...withCards, cards: [{ title: ' API   Gateway ', items: [] }] }, diagnostics: [L('/nodes/0/sublabel')], accept: true },
    { name: 'label', kind: 'label', diagram, diagnostics: [L('/nodes/0/label'), L('/nodes/2/label')], accept: true },
    { name: 'label-cards', kind: 'label', diagram: withCards, diagnostics: [L('/nodes/2/label')], accept: true },
    { name: 'label-same-id', kind: 'label', diagram: { ...diagram, nodes: [{ id: 'Web', label: 'Web' }, ...diagram.nodes.slice(1)] }, diagnostics: [L('/nodes/0/label')], accept: true },
    { name: 'label-no-fit', kind: 'label', diagram, diagnostics: [L('/nodes/0/label')], accept: true, fits: false },
    { name: 'label-rejected', kind: 'label', diagram, diagnostics: [L('/nodes/0/label')], accept: false },
  ];
  const cards = cardCases.map((c) => {
    const diagnostics = structuredClone(c.diagnostics);
    const calls = [];
    let result;
    if (c.kind === 'sublabel') {
      result = rr.addCardBackedSublabelRepair(c.diagram, 'nodes', diagnostics, { role: 'node', verifyReference: stub(c.accept, calls),
        ...(c.affected ? { affected: c.affected.map((index) => diagnostics[index]) } : {}) });
    } else {
      rr.addCardBackedLabelRepair(c.diagram, 'nodes', diagnostics, { role: 'node', fits: () => c.fits ?? true, verifyReference: stub(c.accept, calls) });
    }
    return { ...c, calls, result: result ?? null, out: out(diagnostics) };
  });
  const legendCases = [[600, true], [600, ['[{"op":"remove","path":"/meta/viewBox"}]']], [600, false], [300, true], [Number.NaN, true], [400, true]];
  const legends = legendCases.map(([height, accept]) => {
    const diagnostics = [D('legend', '/meta/legend')];
    const calls = [];
    rr.addFixedLegendRepair(diagram, diagnostics[0], { height }, stub(accept, calls));
    return { height: fin(height), accept, calls, out: out(diagnostics) };
  });
  const big = { ...diagram, nodes: manyIds.map((id) => ({ id })), edges: Array.from({ length: 171 }, (_, index) => ({ from: 'node0', to: `node${index % 30}` })) };
  const wraps = { diagram_type: 'architecture', components: Array.from({ length: 150 }, (_, index) => ({ id: `c${index}` })), boundaries: [{ id: 'b', wraps: manyIds }, { id: 'c', wraps: manyIds.slice(0, 20) }] };
  const dup = { ...diagram, nodes: [...diagram.nodes, { id: 'db' }] };
  write('fixtures/js/reference-repair.json', {
    diagram, withCards, scene, apply, jointEdits, oneEdit, bundles, grouped, endpoints, cards, legends,
    search: [diagram, dup, big, wraps].map((doc) => ({ doc, size: rr.referenceSceneSize(doc), search: rr.endpointReferenceSearch(doc, doc.nodes ? 'nodes' : 'components'),
      probe: [rr.canProbeSceneRepairs(doc, { template: 't' }), rr.canProbeSceneRepairs(doc, { template: 't', discoverFixes: false })] })),
  });
}
// --- PORT-051: the shared drawing modules of v3.5.0. ---
write('fixtures/js/drawing.json', await (await import('./drawing-rows.mjs')).drawingRows(imp));
// --- PORT-052: the shared routing modules of v3.5.0. ---
write('fixtures/js/routing.json', await (await import('./routing-rows.mjs')).routingRows(imp));
// --- PORT-020 shared layer: direct captures of the v3.3.5 shared modules are added above this line. ---
// Dev shortcut: `--shared-only` stops here, so a shared-layer port iterates in seconds. A commit still needs one full run.
if (process.argv.includes('--shared-only')) process.exit(0);
// shortestOrthogonalGridRoute / labelPoint / createRouter take large option objects; architecture goldens exercise them end to end.

// --- goldens for examples without one + synthetic fixtures (architecture only in phase 1) ---
const render = (type, input, output) => execFileSync(process.execPath, [path.join(UP, `renderers/${type}/render-${type}.mjs`), input, output], { stdio: 'inherit', env: cleanEnv });
const EX = path.join(UP, 'examples');
fs.mkdirSync(out('goldens/checker'), { recursive: true });
const noProfile = JSON.parse(fs.readFileSync(path.join(EX, 'web-app.architecture.json'), 'utf8'));
delete noProfile.meta.quality_profile; noProfile.meta.output = 'web-app.no-profile.html';
write('fixtures/diagrams/web-app.no-profile.architecture.json', noProfile);
const remoteBrand = JSON.parse(fs.readFileSync(path.join(EX, 'brand-aware-delivery.architecture.json'), 'utf8'));
remoteBrand.components[0].brand = { url: 'https://example.invalid/logo.svg', sha256: 'a'.repeat(64) };
remoteBrand.meta.output = 'remote-brand.html';
write('fixtures/diagrams/remote-brand.architecture.json', remoteBrand);
const targets = [
  ['architecture', path.join(EX, 'production-deployment.architecture.json'), 'production-deployment-rendered.html'],
  ['architecture', path.join(EX, 'brand-aware-delivery.architecture.json'), 'brand-aware-delivery-rendered.html'],
  ['architecture', path.join(EX, 'checkout-platform.base.architecture.json'), 'checkout-platform.base-rendered.html'],
  ['architecture', path.join(EX, 'checkout-platform.head.architecture.json'), 'checkout-platform.head-rendered.html'],
  ['architecture', out('fixtures/diagrams/web-app.no-profile.architecture.json'), 'web-app.no-profile-rendered.html'],
  // new at v3.5.0
  ['architecture', path.join(EX, 'deployment-auto.architecture.json'), 'deployment-auto-rendered.html'],
  ['architecture', path.join(EX, 'deployment-grid.architecture.json'), 'deployment-grid-rendered.html'],
  ['architecture', path.join(EX, 'web-app-auto.architecture.json'), 'web-app-auto-rendered.html'],
  ['architecture', path.join(EX, 'web-app-grid.architecture.json'), 'web-app-grid-rendered.html'],
  ['workflow', path.join(EX, 'tool-approval.workflow.json'), 'tool-approval-rendered.html'],
];
// --- Intl.Segmenter (sequence notes): graphemes for every script, words for Han tokens. `han` marks the parity-exempt rows. ---
const graphemeSeg = new Intl.Segmenter(undefined, { granularity: 'grapheme' });
const wordSeg = new Intl.Segmenter(undefined, { granularity: 'word' });
const LONG_NOTE = 'this note explains the whole retry and backoff policy in a lot of detail so it is very long';
const URL_NOTE = 'see https://api.example.com/v2/users/profile/settings/notifications/email-preferences';
const segTexts = ['', 'ascii', 'e\u0301', 'aaaaaaaaaaae\u0301', 'na\u00efve caf\u00e9', '\u{1F468}\u200D\u{1F469}\u200D\u{1F467}', '\u{1F1E9}\u{1F1EA}\u{1F1EB}\u{1F1F7}', 'x'.repeat(40),
  URL_NOTE, 'file-edit seq +4', '\u2705 done', 'a\u200db', 'Ünïcödé', '한글', 'ｶﾅ halfwidth',
  // Han (parity-exempt): Node's dictionary segmentation is recorded for information; the C# test asserts only concatenation on these rows.
  '成功或抛错都会', 'inner.run 成功或抛错都会 close；外层 init 失败发生在 try 之前。', '评分：会话 ID 匹配 +4、匹配 file-edit seq +4、非空事件 +1；取最高且大于 0 的结果。', '漢\ufe0e字'];
write('fixtures/js/segmenter.json', segTexts.map((text) => ({
  text, han: /\p{Script=Han}/u.test(text),
  graphemes: [...graphemeSeg.segment(text)].map((s) => s.segment),
  words: [...wordSeg.segment(text)].map((s) => s.segment),
  // render-sequence.mjs:196 and :203 tokenizers, so the C# tokenizer (Js.IsSpace/IsHan/IsMark based) is pinned too
  tokens: text.match(/\s+|\S+/gu) || [],
  hanTokens: text.match(/\s+|\p{Script=Han}[\p{Script=Han}\p{Mark}]*|[^\s\p{Script=Han}]+/gu) || [],
})));

// --- Date.parse on the timeline schema's ISO shape (timeline.schema.json:128) plus V8 range edges. `inSchema: false` rows are
// information only (V8's legacy parser accepts them; the schema rejects them before any renderer runs, golden.mjs:192). Never put a
// string without an offset here: V8 reads it as the capture machine's LOCAL time and the fixture stops being reproducible. ---
const AT_SHAPE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,3})?)?(Z|[+-]\d{2}:\d{2})$/;   // timeline.schema.json:128 verbatim
const dateStrings = ['2026-10-01T10:05:00+08:00', '2026-10-01T10:05Z', '2026-10-01T10:05:00.5Z', '2026-10-01T10:05:00.123+05:30', '2026-10-01T10:05:00.12Z',
  '2026-02-30T00:00:00Z', '2026-02-29T00:00:00Z', '2024-02-29T00:00:00Z', '2026-13-01T00:00:00Z', '2026-00-10T00:00:00Z', '2026-10-32T00:00:00Z', '2026-10-00T00:00:00Z',
  '2026-10-01T24:00:00Z', '2026-10-01T24:00:01Z', '2026-10-01T23:60:00Z', '2026-10-01T23:59:60Z', '2026-10-01T10:00:00+24:00', '2026-10-01T10:00:00+23:59',
  '2026-10-01T10:00:00+14:00', '2026-10-01T10:00:00-12:00', '2026-10-01T10:00:00-00:00', '0000-01-01T00:00:00Z', '0001-01-01T00:00:00Z', '0099-01-01T00:00:00Z',
  '0100-01-01T00:00:00Z', '1969-12-31T23:59:59.999Z', '9999-12-31T23:59:59Z', '2026-10-01 10:00:00Z', '2026-3-01T10:00:00Z'];
write('fixtures/js/dates.json', dateStrings.map((s) => ({ s, inSchema: AT_SHAPE.test(s), ms: String(Date.parse(s)) })));

// --- Intl.DateTimeFormat: zone-id acceptance and wall-clock parts (render-timeline.mjs:82, :113-119) ---
// Acceptance battery: IANA ids, case variants, legacy links, fixed offsets in V8's accepted and rejected spellings, Windows display ids.
const zoneIds = ['UTC', 'Etc/UTC', 'GMT', 'Asia/Shanghai', 'America/New_York', 'Europe/Berlin', 'Asia/Kolkata', 'Pacific/Chatham', 'Australia/Lord_Howe',
  'asia/shanghai', 'America/new_york', 'Asia/Calcutta', 'US/Eastern', 'EST', 'PST', 'Etc/GMT+8', '+08:00', '-05:30', '+0800', '+08', '+08:00:00', '+8:00',
  'China Standard Time', 'Eastern Standard Time', 'Mars/Olympus', '', 'UTC+8', 'utc', 'est', 'japan', 'etc/utc', 'america/new_york',
  // TZ-001: ids only ICU resolves on Windows, the one ICU id V8 rejects, and ICU's answer to an unknown id.
  'CET', 'EET', 'MET', 'WET', 'America/Ciudad_Juarez', 'Antarctica/Troll', ...['AST4', 'AST4ADT', 'CST6', 'CST6CDT', 'EST5', 'EST5EDT', 'HST10', 'MST7', 'MST7MDT', 'PST8',
    'PST8PDT', 'YST9', 'YST9YDT'].map((id) => `SystemV/${id}`), 'Factory', 'Etc/Unknown'];
const zoneValid = zoneIds.map((id) => { try { new Intl.DateTimeFormat('en-US', { timeZone: id }); return { id, valid: true }; } catch { return { id, valid: false }; } });
const wallZones = ['UTC', 'Asia/Shanghai', 'America/New_York', 'Europe/Berlin', 'Asia/Kolkata', 'Pacific/Chatham', 'Australia/Lord_Howe', '+08:00', '-05:30', '+0800', '+08', 'Australia/Sydney',
  'CET', 'America/Ciudad_Juarez', 'Antarctica/Troll', 'SystemV/EST5EDT', 'Africa/Monrovia', 'Africa/Cairo', 'America/Nuuk', 'America/Asuncion'];
const instants = ['2026-03-08T06:59:59Z', '2026-03-08T07:00:00Z', '2026-03-08T07:00:00.750Z', '2026-11-01T05:59:59Z', '2026-11-01T06:00:00Z', '2026-11-01T06:30:00Z',
  '2026-10-01T02:00:00Z', '2026-10-04T16:00:00Z', '2026-04-05T02:30:00Z', '2026-01-01T00:00:00Z', '2026-12-31T23:59:59Z', '1970-01-01T00:00:00Z', '1969-12-31T23:59:59Z',
  '0001-01-01T00:00:00Z', '0099-01-01T00:00:00Z', '0000-01-01T00:00:00Z', '9999-12-31T23:59:59Z', '+010000-01-01T00:00:00Z',
  '1900-01-01T00:00:00Z', '1972-01-07T00:00:00Z', '2026-07-15T12:00:00Z'].map((s) => Date.parse(s));
function wallParts(timezone, ms) {   // verbatim render-timeline.mjs:113-119
  const partsFormat = new Intl.DateTimeFormat('en-US', { timeZone: timezone, hourCycle: 'h23', era: 'short', year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' });
  const parts = Object.fromEntries(partsFormat.formatToParts(new Date(ms)).map((part) => [part.type, part.value]));
  return { y: parts.era === 'BC' ? String(1 - Number(parts.year)) : parts.year, mo: parts.month, d: parts.day, h: parts.hour, mi: parts.minute, s: parts.second };
}
// `guaranteed`: rows the port must reproduce exactly. The others are the stated deviation and kept for information only: dates
// after local mean time that TimeZoneInfo answers by extrapolating its first rule backwards, and the history of CET, which tzdata
// 2024b made a link to Brussels (icu.dll has 2022g) (TZ-001).
const guaranteedWall = (zone, ms) => ms >= Date.parse('2026-01-01T00:00:00Z') || (ms < Date.parse('1800-01-01T00:00:00Z') && zone !== 'CET')
  || /^(UTC|[+-].*|Asia\/Shanghai|America\/Ciudad_Juarez|Antarctica\/Troll|SystemV\/.*|Africa\/Monrovia)$/.test(zone);
write('fixtures/js/time-zones.json', { valid: zoneValid,
  wall: wallZones.flatMap((zone) => instants.map((ms) => ({ zone, ms, guaranteed: guaranteedWall(zone, ms), parts: wallParts(zone, ms) }))) });

// --- waterfall number(): render-waterfall.mjs:131-138 copied verbatim and evaluated by V8 ---
function wfNumber(value) {
  if (value !== 0 && Math.abs(value) < 0.01) {
    return Math.abs(value) < 1e-6 ? Number(value.toPrecision(3)).toString()
      : value.toLocaleString('en-US', { maximumSignificantDigits: 3 });
  }
  const rounded = Math.abs(value) > Number.MAX_VALUE / 100 ? value : Math.round(value * 100) / 100;
  return rounded.toLocaleString('en-US', { maximumFractionDigits: 2 });
}
const wfValues = [0, 0.004, 0.0049, 0.0051, 0.00999, 0.01, 0.0000005, 0.00000049, 1e-7, 1.234e-9, 0.125, 0.5, 1, 1.005, 12.345, 12.355, 99.995, 100, 1234.5, 1234567.891, 4.2e6, -0.004, -12.345, 1.7e307, Number.MAX_VALUE];
write('fixtures/js/waterfall-number.json', wfValues.map((value) => ({ value, text: wfNumber(value) })));
// --- waterfall timeNumber(): render-waterfall.mjs v3.2.0 :198-204 copied verbatim; the closed-over timeResolution is a parameter.
// MAX_VALUE at resolution 2e307 rounds to Infinity (toPrecision(3)) and takes the value.toString() fallback. ---
function wfTimeNumber(value, timeResolution) {
  const ordinary = wfNumber(value);
  if (Math.abs(value) < 1e21 && Math.abs(Number(ordinary.replaceAll(',', '')) - value) <= timeResolution / 100) return ordinary;
  const digits = value === 0 ? 1 : Math.min(17, Math.max(1, Math.floor(Math.log10(Math.abs(value))) - Math.floor(Math.log10(timeResolution)) + 2));
  const rounded = Number(value.toPrecision(digits));
  return Number.isFinite(rounded) ? rounded.toString() : value.toString();
}
const wfTimeValues = [0, 1e21, -1e21, 1700000000123.4, 1700000000123.456, 0.000123, 123456.789, 0.0091, 0.009104, -12.345, 9.99e20, 1e16 + 2,
  Number.MAX_VALUE, -Number.MAX_VALUE];
const wfTimeResolutions = [1, 0.5, 0.001, 1e-9, 4e-6, 2e307];
write('fixtures/js/waterfall-time-number.json',
  wfTimeValues.flatMap((value) => wfTimeResolutions.map((resolution) => ({ value, resolution, text: wfTimeNumber(value, resolution) }))));

// --- JS whitespace trims and the five regex splits/tokenizers the tree, class and timeline wrappers use. Each regex is copied verbatim
// from its renderer and evaluated by V8; the C# members (Task 2) reproduce them with explicit JS-whitespace classes. ---
const wsTexts = ['﻿x﻿', '\u0085x\u0085', ' x ', ' x ', ' x ', '\tx\n', '　x', '', '   ', 'a b', 'a b'];
const wrapTexts = ['Payment platform', '  two  spaces  ', 'trailing ', ' leading', 'a b c', '', 'x', '支付平台核心服务', '결제 플랫폼 코어', 'ＡＢＣ　ｄｅｆ', 'mixed 漢字 text 한글 ok',
  'URL https://api.example.com/v2/users', 'tab\tsep\nline', 'éé combining', '⺀鿿가힯豈﫿＀￯ edges', '😀 emoji 😀'];
write('fixtures/js/text-wrap.json', {
  trim: wsTexts.map((s) => ({ s, trimStart: s.trimStart(), trimEnd: s.trimEnd() })),
  splitOnSpaces: wrapTexts.map((s) => ({ s, parts: s.split(/\s+/) })),                                   // render-tree.mjs:201
  spacedWords: wrapTexts.map((s) => ({ s, words: s.match(/\S+\s*/gu) ?? [] })),                            // render-timeline.mjs:547, render-tree.mjs:210
  splitAfterSeparators: [...wrapTexts, 'src/api.v2/index.ts', '/a//b.', 'a/ b', 'x\u00b7y\u00b7', '../..', '\u5b9f\u88c5/\ud83d\ude00.a'].map((s) => ({ s, parts: s.split(/(?<=[/.\u00b7])(?=\S)/u) })),   // render-tree.mjs:211
  cjkWrapTokens: wrapTexts.map((s) => ({ s, tokens: s.match(/[⺀-鿿가-힯豈-﫿＀-￯]|[^\s⺀-鿿가-힯豈-﫿＀-￯]+\s*|\s+/g) || [s] })),   // render-tree.mjs:126
});

// --- erd/grid.mjs: pure module, importable. Entities as the class renderer passes them (measured width/height, row/col, optional pos). ---
const eg = await imp('renderers/erd/grid.mjs');
const classGrid = { origin: [32, 40], gapX: 128, gapY: 84, entityW: 180 };
const gridSets = [
  [{ id: 'a', row: 0, col: 0, width: 180, height: 120 }, { id: 'b', row: 0, col: 1, width: 240, height: 100 }, { id: 'c', row: 1, col: 0.5, width: 300, height: 80 }],
  [{ id: 'a', row: 0, col: 0, width: 180, height: 60 }, { id: 'b', row: 2, col: 2, width: 180, height: 60 }, { id: 'p', pos: [10, 20], width: 180, height: 60 }],
  [{ id: 'wide', row: 0, col: 0.5, width: 400, height: 60 }, { id: 'n', row: 0, col: 1, width: 100, height: 60 }],
  [{ id: 'x', row: 1, col: 1.5, width: 180, height: 60 }],
  [],
];
const mapEntries = (m) => [...m.entries()];
write('fixtures/js/erd-grid.json', {
  defaults: eg.DEFAULT_ER_GRID,
  erGridLayout: [{ layout: undefined, entities: [{ row: 0, col: 0 }] }, { layout: undefined, entities: [{ pos: [1, 2] }] }, { layout: { mode: 'grid', gapX: 10 }, entities: [] }, { layout: { mode: 'free' }, entities: [] }]
    .map((er) => ({ er, grid: eg.erGridLayout(er) })),
  entityHeight: [{ attributes: [] }, { attributes: [1, 2, 3] }, {}].map((entity) => ({ entity, height: eg.entityHeight(entity, eg.DEFAULT_ER_GRID) })),
  banded: gridSets.flatMap((entities) => [null, new Map([[0, 200]])].map((columnGaps) => {
    const bands = eg.bandedLayout(entities, classGrid, { columnGaps });
    return { entities, columnGaps: columnGaps ? mapEntries(columnGaps) : null,
      bands: { columnX: mapEntries(bands.columnX), rowY: mapEntries(bands.rowY), widths: mapEntries(bands.widths), heights: mapEntries(bands.heights), totalWidth: bands.totalWidth, totalHeight: bands.totalHeight },
      positions: entities.map((entity) => eg.resolveEntityPos(entity, classGrid, bands).map((v) => (Number.isNaN(v) ? 'NaN' : v))) };
  })),
  placement: (() => {
    const er = { entities: [{ id: 'a', row: 0, col: 0 }, { id: 'b', row: 0, col: 0 }, { id: 'c', row: -1, col: 0 }, { id: 'd' }, { id: 'e', row: 1.5, col: 0 }, { id: 'f', pos: [1, 2] }] };
    const grid = eg.erGridLayout(er); const problems = [];
    const bands = eg.bandedLayout(er.entities.map((e) => ({ ...e, height: 50 })), grid);
    eg.validateErGridPlacement(er, grid, bands, problems);
    const noGrid = []; eg.validateErGridPlacement({ entities: [{ id: 'z' }] }, null, null, noGrid);
    return { withGrid: problems, noGrid };
  })(),
});

// --- phase-2 synthetic fixtures (every one must render under upstream; a refusal is a fixture bug, fix the fixture, never the oracle) ---
const ex = (f) => JSON.parse(fs.readFileSync(path.join(EX, f), 'utf8'));
// Latin note wrap (sequence-note-wrap.test.mjs inputs, standard profile so the showcase-only note gates stay off). No Han: the CJK path is parity-exempt.
const noteWrap = {
  schema_version: 1, diagram_type: 'sequence',
  meta: { title: 'Note wrap', output: 'note-wrap.html', column_fit: 'spread' },
  participants: ['client', 'api', 'db', 'cache', 'queue'].map((id) => ({ id, type: 'backend', label: id.toUpperCase() })),
  messages: [
    { id: 'request', from: 'client', to: 'api', y: 200, label: 'request', note: LONG_NOTE },
    { id: 'link', from: 'client', to: 'api', y: 420, label: 'docs', note: URL_NOTE },
    // second token: 60 two-code-unit clusters, so a char/Rune loop in place of Js.Graphemes cuts differently and fails the golden
    { id: 'token', from: 'client', to: 'api', y: 640, label: 'token', note: `${'x'.repeat(160)} ${'é'.repeat(60)}` },
    { id: 'accent', from: 'api', to: 'client', y: 900, label: 'reply', variant: 'return', note: 'na\u00efve caf\u00e9 aaaaaaaaaaae\u0301 r\u00e9sum\u00e9 \u2705 done' },
    { id: 'short', from: 'api', to: 'client', y: 960, label: 'cached', variant: 'return', note: 'cached for 5 minutes' },
  ],
  activations: [{ participant: 'api', from: 190, to: 980 }],
};
write('fixtures/diagrams/note-wrap.sequence.json', noteWrap);
// Built-in brand marks on the two participants with the shortest labels (brand-marks.mjs top-rail rule needs label room).
const branded = ex('cache-miss-request.sequence.json');
branded.meta.output = 'brand-participants.html';
const byLabel = [...branded.participants].sort((a, b) => a.label.length - b.label.length || branded.participants.indexOf(a) - branded.participants.indexOf(b));
byLabel[0].brand = 'redis'; byLabel[1].brand = 'postgresql';
write('fixtures/diagrams/brand-participants.sequence.json', branded);
// Lifecycle transition notes: `transition.label || transition.note` (render-lifecycle.mjs:1048, 1065) and the note font path.
const notes = ex('deployment-release.lifecycle.json');
notes.meta.output = 'deployment-release.notes.html';
notes.transitions[0].note = 'next free runner';   // 'picked up by the next free runner' pushes the lifecycle to 1404px and upstream refuses it with lifecycle/too-wide
const unlabeled = notes.transitions.find((t) => t.label && t.from !== notes.mainPath[0]); delete unlabeled.label; unlabeled.note = 'automatic';
write('fixtures/diagrams/deployment-release.notes.lifecycle.json', notes);
// Tree drawn rightward (render-tree.mjs:29 `direction === 'right'`; both examples are downward).
const right = ex('payment-platform.tree.json'); right.meta.output = 'payment-platform.right.html'; right.layout = { ...(right.layout || {}), direction: 'right' };
write('fixtures/diagrams/payment-platform.right.tree.json', right);
// Tree text wrap (render-tree.mjs:123-145, :201): CJK and Hangul break per code unit, a word wider than 1.5 x nodeMaxW is cut
// inside itself (the Array.from loop), runs of spaces and a trailing space reach split(/\s+/) and the trims.
const wrap = ex('payment-platform.tree.json'); wrap.meta.output = 'payment-platform.wrap.html';
wrap.nodes[0].label = '支付平台核心服务能力分解与治理结构总览';
wrap.nodes[2].sublabel = '결제 처리 서비스 모음 및 정산 파이프라인 전체';
wrap.nodes[8].label = 'Refund   handling and  chargeback  disputes ';
wrap.nodes[9].label = 'TransactionReconciliationAndSettlementOrchestratorService';
write('fixtures/diagrams/payment-platform.wrap.tree.json', wrap);
// DST: America/New_York spring-forward (2026-03-08 02:00 EST → 03:00 EDT) and fall-back (2026-11-01 02:00 EDT → 01:00 EST), multi-day, one disclosed break.
const dst = {
  schema_version: 1, diagram_type: 'timeline',
  meta: { title: 'Daylight saving transitions', output: 'dst-new-york.html', evidence: 'illustrative', timezone: 'America/New_York', quality_profile: 'showcase' },
  lanes: [{ id: 'clock', label: 'Clock' }, { id: 'ops', label: 'Operations' }],
  events: [
    { id: 'before_gap', at: '2026-03-08T01:30:00-05:00', title: 'Last EST half hour', lane: 'clock', kind: 'change' },
    { id: 'after_gap', at: '2026-03-08T03:30:00-04:00', title: 'First EDT half hour', lane: 'clock', kind: 'change' },
    { id: 'noon', at: '2026-03-08T12:00:00-04:00', title: 'Noon check', detail: 'Dashboards reviewed after the shift.', lane: 'ops', kind: 'action' },
    { id: 'eve', at: '2026-10-31T23:30:00-04:00', title: 'Evening before fall-back', lane: 'ops', kind: 'alert' },
    { id: 'first_130', at: '2026-11-01T01:30:00-04:00', title: 'First 01:30 (EDT)', lane: 'clock', kind: 'change' },
    { id: 'second_130', at: '2026-11-01T01:30:00-05:00', title: 'Second 01:30 (EST)', lane: 'clock', kind: 'recovery' },
    { id: 'morning', at: '2026-11-01T09:00:00-05:00', title: 'Morning review', lane: 'ops', kind: 'action' },
  ],
};
write('fixtures/diagrams/dst-new-york.timeline.json', dst);
// 3.2.0 wallClockTicks (render-timeline.mjs:261-276) and clockLabel's millisecond fraction (:150-154). Each input's branch is
// asserted after the layout reports below.
const tlProbe = (name, timezone, ats, width) => ({
  schema_version: 1, diagram_type: 'timeline',
  meta: { title: name, output: `${name}.html`, evidence: 'illustrative', timezone },
  layout: { width, breaks: 'none' },
  events: ats.map((at, i) => ({ id: `e${i}`, at, title: `Event ${i}` })),
});
const tickProbes = [
  // one segment whose ends are both EST; only the day probes see EDT, so the summer ticks need the second offset
  tlProbe('dst-roundtrip-segment', 'America/New_York', ['2026-02-15T00:00:00-05:00', '2026-11-15T00:00:00-05:00'], 600),
  tlProbe('dst-fall-back-hour', 'America/New_York', ['2026-11-01T04:30:00Z', '2026-11-01T07:30:00Z'], 800),     // repeated 01:00-02:00, 30 min tick
  tlProbe('dst-spring-forward-hour', 'America/New_York', ['2026-03-08T06:00:00Z', '2026-03-08T09:00:00Z'], 800), // skipped 02:00-03:00
  // seconds shown: a pre-1970 fraction (ms -250 -> .750), .250, and a whole second that prints no fraction
  tlProbe('ms-clock-label', 'UTC', ['1969-12-31T23:59:59.750Z', '1970-01-01T00:00:05.250Z', '1970-01-01T00:00:08Z'], 600),
  // 30-minute DST shift at an hourly tick (a 15 or 30 minute tick stays aligned across a 30-minute shift, so 3.1.0 would agree)
  tlProbe('dst-lord-howe', 'Australia/Lord_Howe', ['2026-04-05T00:00:00+11:00', '2026-04-05T03:00:00+10:30'], 480),
];
for (const d of tickProbes) write(`fixtures/diagrams/${d.meta.title}.timeline.json`, d);
// zh-CN locale (spec "zh-CN fixture"; upstream renders it cleanly). Exercises the bundled catalog in legend labels, the evidence chip,
// `timeline.axis` and `timeline.compressed` — none of it touches Intl.Segmenter, so it is fully byte-exact.
const zh = ex('payment-incident.timeline.json'); zh.meta.output = 'payment-incident.zh-CN.html'; zh.meta.locale = 'zh-CN';
write('fixtures/diagrams/payment-incident.zh-CN.timeline.json', zh);
// Waterfall: µs unit, incomplete/error/cancelled statuses, sub-0.01 durations for number()'s three branches.
const incomplete = {
  schema_version: 1, diagram_type: 'waterfall',
  meta: { title: 'Incomplete trace', output: 'incomplete-trace.html', evidence: 'measured', unit: 'us' },
  spans: [
    { id: 'root', name: 'handle request', start: 0, end: 1250.5, service: 'edge' },
    { id: 'auth', name: 'verify token', start: 0.004, duration: 0.0049, parent: 'root', service: 'auth' },
    { id: 'fast', name: 'cache probe', start: 1, duration: 0.0000005, parent: 'root', service: 'edge' },
    { id: 'db', name: 'query orders', start: 12.345, end: 812.345, parent: 'root', service: 'db', status: 'error' },
    { id: 'retry', name: 'retry query', start: 820, duration: 300.25, parent: 'root', service: 'db', status: 'cancelled' },
    { id: 'hang', name: 'await webhook', start: 900, parent: 'root', service: 'edge', status: 'incomplete' },
  ],
};
write('fixtures/diagrams/incomplete-trace.waterfall.json', incomplete);
// Schema-valid fallback sites no other golden reaches (TEST-001, final-review I-1): each is one committed input with one edit.
const noUnit = structuredClone(incomplete); noUnit.meta.output = 'incomplete-trace.no-unit.html'; delete noUnit.meta.unit;   // `wf.meta.unit || 'ms'` (render-waterfall.mjs), us -> ms observable
write('fixtures/diagrams/incomplete-trace.no-unit.waterfall.json', noUnit);
const wfWidth = ex('checkout-request.waterfall.json'); wfWidth.meta.output = 'checkout-request.width.html'; wfWidth.layout = { width: 500 };   // `wf.layout?.width ?? 760`
write('fixtures/diagrams/checkout-request.width.waterfall.json', wfWidth);
// 3.2.0 timeNumber (render-waterfall.mjs:195-204) and axisLabels (:240-267) at epoch-millisecond scale. Each input's branch is
// asserted after the layout reports below. The schema's layout.width minimum is 360.
const wfAxisProbe = (name, width, spans) => ({
  schema_version: 1, diagram_type: 'waterfall',
  meta: { title: name, output: `${name}.html`, evidence: 'illustrative', unit: 'ms' },
  ...(width ? { layout: { width } } : {}),
  spans: spans.map(([start, end], i) => ({ id: `s${i}`, name: `Span ${i}`, start, end })),
});
const axisProbes = [
  // 0.5 ms spans; .456 needs the precision branch; the zero-length span must stay out of timeResolution
  wfAxisProbe('epoch-offsets', undefined, [[1700000000123.4, 1700000000123.9], [1700000000123.456, 1700000000123.956], [1700000000123.4, 1700000000123.4]]),
  wfAxisProbe('crowded-axis', 360, [[1700000000123.4, 1700000000123.9], [1700000000123.9, 1700000000124.4], [1700000000124.4, 1700000000124.9]]),   // middle label omitted
  wfAxisProbe('endpoint-shift', 360, [[1700000000123.06, 1700000000124.44]]),   // two ticks whose labels overlap: the first shifts left
  wfAxisProbe('zero-duration', undefined, [[1700000000123.456, 1700000000123.456]]),   // no positive duration: timeResolution is tickStep (1)
];
for (const d of axisProbes) write(`fixtures/diagrams/${d.meta.title}.waterfall.json`, d);
const noTz = ex('payment-incident.timeline.json'); noTz.meta.output = 'payment-incident.no-timezone.html'; delete noTz.meta.timezone;   // `tl.meta.timezone || 'UTC'`
write('fixtures/diagrams/payment-incident.no-timezone.timeline.json', noTz);
const halfTz = ex('payment-incident.timeline.json'); halfTz.meta.output = 'payment-incident.minus-half.html'; halfTz.meta.timezone = '-05:30';   // fixed offset at render level
write('fixtures/diagrams/payment-incident.minus-half.timeline.json', halfTz);
const lcBare = ex('agent-run.lifecycle.json'); lcBare.meta.output = 'agent-run.no-sublabel-tag.html';   // every golden state carries both: the other baseline tuples
for (const s of lcBare.states) { delete s.sublabel; delete s.tag; }
write('fixtures/diagrams/agent-run.no-sublabel-tag.lifecycle.json', lcBare);
const clBare = ex('payments.class.json'); clBare.meta.output = 'payments.no-sublabel.html'; for (const t of clBare.types) delete t.sublabel;
write('fixtures/diagrams/payments.no-sublabel.class.json', clBare);
// TEST-001 batch 2: the remaining phase-2 "P only" probes, with the probe script's edits (task-11 report).
const probeGoldens = [   // [type, example, mutation, edit]
  ['lifecycle', 'agent-run.lifecycle.json', 'no-cards', (d) => { delete d.cards; }],
  ['class', 'payments.class.json', 'no-members', (d) => { for (const t of d.types) { delete t.methods; delete t.attributes; } }],
  ['class', 'payments.class.json', 'no-relationships', (d) => { delete d.relationships; }],
  ['tree', 'payment-platform.tree.json', 'single-node', (d) => { d.nodes = [d.nodes.find((n) => n.parent === undefined)]; }],   // `Math.max` over one
  ['timeline', 'payment-incident.timeline.json', 'plus', (d) => { d.meta.timezone = '+08:00'; }],
  ['timeline', 'payment-incident.timeline.json', 'compact', (d) => { d.meta.timezone = '+08'; }],
  ['timeline', 'payment-incident.timeline.json', 'no-lanes', (d) => { delete d.lanes; for (const e of d.events) delete e.lane; }],
  ['timeline', 'payment-incident.timeline.json', 'single-event', (d) => { d.events = [d.events[0]]; }],
  ['waterfall', 'checkout-request.waterfall.json', 'unit-s', (d) => { d.meta.unit = 's'; }],
  ['waterfall', 'checkout-request.waterfall.json', 'no-service', (d) => { for (const s of d.spans) delete s.service; }],
  ['waterfall', 'checkout-request.waterfall.json', 'single-span', (d) => { d.spans = [d.spans[0]]; }],   // `Math.min/max` over one
];
const probeName = (type, example, mutation) => `${example.slice(0, -`.${type}.json`.length)}.${mutation}`;   // payments.no-members
for (const [type, example, mutation, edit] of probeGoldens) {
  const d = ex(example); const name = probeName(type, example, mutation);
  d.meta.output = `${name}.html`; edit(d);
  write(`fixtures/diagrams/${name}.${type}.json`, d);
}
// Phase-2 golden targets (appended to the phase-1 array so the checker loop covers them)
targets.push(
  ['sequence', path.join(EX, 'async-job-roundtrip.sequence.json'), 'async-job-roundtrip-rendered.html'],
  ['lifecycle', path.join(EX, 'deployment-release.lifecycle.json'), 'deployment-release-rendered.html'],
  ['sequence', out('fixtures/diagrams/note-wrap.sequence.json'), 'note-wrap-rendered.html'],
  ['sequence', out('fixtures/diagrams/brand-participants.sequence.json'), 'brand-participants-rendered.html'],
  ['lifecycle', out('fixtures/diagrams/deployment-release.notes.lifecycle.json'), 'deployment-release.notes-rendered.html'],
  ['tree', out('fixtures/diagrams/payment-platform.right.tree.json'), 'payment-platform.right-rendered.html'],
  ['tree', out('fixtures/diagrams/payment-platform.wrap.tree.json'), 'payment-platform.wrap-rendered.html'],
  ['timeline', out('fixtures/diagrams/dst-new-york.timeline.json'), 'dst-new-york-rendered.html'],
  ...tickProbes.map(({ meta: { title } }) => ['timeline', out(`fixtures/diagrams/${title}.timeline.json`), `${title}-rendered.html`]),
  ['timeline', out('fixtures/diagrams/payment-incident.zh-CN.timeline.json'), 'payment-incident.zh-CN-rendered.html'],
  ['waterfall', out('fixtures/diagrams/incomplete-trace.waterfall.json'), 'incomplete-trace-rendered.html'],
  ['waterfall', out('fixtures/diagrams/incomplete-trace.no-unit.waterfall.json'), 'incomplete-trace.no-unit-rendered.html'],
  ['waterfall', out('fixtures/diagrams/checkout-request.width.waterfall.json'), 'checkout-request.width-rendered.html'],
  ...axisProbes.map(({ meta: { title } }) => ['waterfall', out(`fixtures/diagrams/${title}.waterfall.json`), `${title}-rendered.html`]),
  ['timeline', out('fixtures/diagrams/payment-incident.no-timezone.timeline.json'), 'payment-incident.no-timezone-rendered.html'],
  ['timeline', out('fixtures/diagrams/payment-incident.minus-half.timeline.json'), 'payment-incident.minus-half-rendered.html'],
  ['lifecycle', out('fixtures/diagrams/agent-run.no-sublabel-tag.lifecycle.json'), 'agent-run.no-sublabel-tag-rendered.html'],
  ['class', out('fixtures/diagrams/payments.no-sublabel.class.json'), 'payments.no-sublabel-rendered.html'],
  ...probeGoldens.map(([type, example, mutation]) => [type, out(`fixtures/diagrams/${probeName(type, example, mutation)}.${type}.json`), `${probeName(type, example, mutation)}-rendered.html`]),
);
// --- phase 3: upstream regression inputs (C:\projects\archify\test\fixtures), copied verbatim, renamed by folder ---
const TF = 'C:/projects/archify/test/fixtures';
const phase3Copies = [
  ['workflow', 'automatic-routing-node-border-clearance.workflow.json', 'border-clearance.workflow.json'],
  ['workflow', 'v1-workflow-700x400.workflow.json', 'v1-700x400.workflow.json'],
  ['workflow', 'v1-workflow-explicit-coordinates.workflow.json', 'v1-explicit-coordinates.workflow.json'],
  ['workflow', 'workflow-dense-automatic.json', 'dense-automatic.workflow.json'],
  ['workflow', 'workflow-fanin-label-recovery.json', 'fanin-label-recovery.workflow.json'],
  ['workflow', 'workflow-free-space.json', 'free-space.workflow.json'],
  ['workflow', 'workflow-return-arrival.json', 'return-arrival.workflow.json'],
  ['workflow', 'workflow-route-text-recovery.json', 'route-text-recovery.workflow.json'],
  ['workflow', 'workflow-routing-clarity.workflow.json', 'routing-clarity.workflow.json'],
  ['workflow', 'workflow-shared-trunks.workflow.json', 'shared-trunks.workflow.json'],
  ['workflow', 'v1-baseline/agent-tool-call.workflow.json', 'v1-baseline.agent-tool-call.workflow.json'],
  // release-luna.workflow.json is upstream's NEGATIVE fixture (7 workflow/node-overlap, T/architecture-first-draft.test.mjs:261-269):
  // not a golden — it is the `wf-release-luna` failure receipt below.
  ...['agent-tool-call', 'automatic-fanout', 'automatic-port-slot', 'customer-refund', 'incident-response']
    .map((n) => ['workflow', `workflow-first-draft/${n}.workflow.json`, `first-draft.${n}.workflow.json`]),
  ...['order-overflow', 'order-reflow', 'three-lane-remainder']
    .map((n) => ['workflow', `workflow-viewport/${n}.workflow.json`, `viewport.${n}.workflow.json`]),
  ['dataflow', 'dataflow-bidirectional-labels.json', 'bidirectional-labels.dataflow.json'],
  ['dataflow', 'dataflow-label-visibility.json', 'label-visibility.dataflow.json'],
  ['dataflow', 'v1-baseline/product-analytics.dataflow.json', 'v1-baseline.product-analytics.dataflow.json'],
  ...['joint-label-routing', 'mixed-port-recovery', 'ml-features', 'rejected-grid-recovery', 'vertical-label-corridor', 'vertical-label-neighbour']
    .map((n) => ['dataflow', `dataflow-first-draft/${n}.dataflow.json`, `first-draft.${n}.dataflow.json`]),
];
for (const [, from, to] of phase3Copies) fs.copyFileSync(path.join(TF, from), out(`fixtures/diagrams/${to}`));
// Inline scenes from upstream tests. pipeline() and fiveStageDiagram() are copied verbatim from T/dataflow-automatic-layout.test.mjs:27-51
// and :355-361; the legacy narrow dataflow literal verbatim from T/v1-compatibility.test.mjs:180-203.
function pipeline() {
  return {
    schema_version: 1, diagram_type: 'dataflow',
    meta: { title: 'Request processing', output: 'diagram.html', quality_profile: 'showcase' },
    stages: ['Input', 'Prepare', 'Execute', 'Decode', 'Output'].map(label => ({ label })),
    nodes: [
      { id: 'input', type: 'frontend', label: 'Configuration', stage: 0, row: 0 },
      { id: 'prepare', type: 'backend', label: 'Invocation', stage: 1, row: 0 },
      { id: 'task', type: 'backend', label: 'Task', stage: 2, row: 0 },
      { id: 'provider', type: 'external', label: 'Provider', stage: 2, row: 2 },
      { id: 'bytes', type: 'external', label: 'Log bytes', stage: 3, row: 2 },
      { id: 'decoded', type: 'backend', label: 'Answer and status', stage: 3, row: 0,
        sublabel: 'success / failed / timeout / cancelled' },
      { id: 'output', type: 'backend', label: 'Ordered results', stage: 4, row: 0,
        sublabel: 'complete / partial / failed' },
      { id: 'archive', type: 'database', label: 'Archive', stage: 4, row: 2 },
    ],
    flows: [
      ['input', 'prepare', 'configuration'], ['prepare', 'task', 'task input'],
      ['task', 'provider', 'command'], ['provider', 'bytes', 'log bytes'],
      ['bytes', 'decoded', 'decode'], ['task', 'decoded', 'timeout / cancellation'],
      ['decoded', 'output', 'answer'], ['output', 'archive', 'save mode'],
    ].map(([from, to, label], index) => ({ id: `f${index}`, from, to, label })),
  };
}
function fiveStageDiagram(profile = 'standard') {
  const diagram = pipeline();
  diagram.meta.quality_profile = profile;
  diagram.nodes = diagram.stages.map((_, stage) => ({ id: `n${stage}`, type: 'backend', label: 'Node', stage, row: 0 }));
  diagram.flows = diagram.nodes.slice(1).map((node, index) => ({ id: `f${index}`, from: `n${index}`, to: node.id, label: 'd' }));
  return diagram;
}
const LEGACY_NARROW = {
  schema_version: 1,
  diagram_type: 'dataflow',
  meta: { title: 'Legacy narrow dataflow', viewBox: [423, 720] },
  stages: [{ label: 'Input' }, { label: 'Output' }],
  nodes: [
    { id: 'in_0', type: 'backend', label: 'In 0', stage: 0, row: 0 },
    { id: 'out_0', type: 'database', label: 'Out 0', stage: 1, row: 0 },
    { id: 'in_1', type: 'backend', label: 'In 1', stage: 0, row: 1 },
    { id: 'out_1', type: 'backend', label: 'Out 1', stage: 1, row: 1 },
    { id: 'in_2', type: 'backend', label: 'In 2', stage: 0, row: 2 },
    { id: 'out_2', type: 'backend', label: 'Out 2', stage: 1, row: 2 },
    { id: 'in_3', type: 'backend', label: 'In 3', stage: 0, row: 3 },
    { id: 'out_3', type: 'backend', label: 'Out 3', stage: 1, row: 3 },
  ],
  flows: ['emphasis', 'security', 'dashed', 'default'].map((variant, index) => ({
    from: `in_${index}`,
    to: `out_${index}`,
    label: variant,
    variant,
    route: 'straight',
  })),
};
write('fixtures/diagrams/five-stage.dataflow.json', fiveStageDiagram());   // meta.quality_profile 'standard', no viewBox
write('fixtures/diagrams/pipeline.dataflow.json', pipeline());             // showcase, no viewBox
// The test's render() (T/v1-compatibility.test.mjs:17) adds the schema-required meta.output before rendering; do the same.
write('fixtures/diagrams/legacy-narrow.dataflow.json', { ...LEGACY_NARROW, meta: { ...LEGACY_NARROW.meta, output: 'dataflow-v1-compatibility.html' } });
// Brand fixtures: built-in marks from the embedded catalog (upstream/brand-marks/catalog.json ids).
const pa = ex('product-analytics.dataflow.json');
pa.nodes[0].brand = 'react'; pa.nodes[6].brand = 'snowflake'; pa.meta.output = 'product-analytics.brand.html';
write('fixtures/diagrams/product-analytics.brand.dataflow.json', pa);
const hp = ex('holiday-planning.workflow.json');
hp.nodes[1].brand = 'notion'; hp.nodes[2].brand = 'wechat'; hp.meta.output = 'holiday-planning.brand.html';   // nodes[0] 'today' fails the brand top rail (92px node)
write('fixtures/diagrams/holiday-planning.brand.workflow.json', hp);
// Phase-3 golden targets
const p3 = (type, name) => [type, out(`fixtures/diagrams/${name}.${type}.json`), `${name}-rendered.html`];
const p3Targets = [
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'holiday-planning-rendered.html'],
  ['workflow', path.join(EX, 'incident-response.workflow.json'), 'incident-response-rendered.html'],
  ['workflow', path.join(EX, 'release-delivery.workflow.json'), 'release-delivery-rendered.html'],
  ['dataflow', path.join(EX, 'event-stream.dataflow.json'), 'event-stream-rendered.html'],
  ...phase3Copies.map(([type, , to]) => p3(type, to.replace(`.${type}.json`, ''))),
  p3('dataflow', 'five-stage'), p3('dataflow', 'pipeline'), p3('dataflow', 'legacy-narrow'),
  p3('dataflow', 'product-analytics.brand'), p3('workflow', 'holiday-planning.brand'),
  // TEST-002 (survey-test2): committed inputs; t2-xrep-standard is the standard-profile success whose receipt carries a warning.
  p3('workflow', 't2-rg-100'), p3('workflow', 't2-detour'), p3('workflow', 't2-xrep-standard'),
  // PERF-003: a 1e18-wide node; at 5e17 the double spacing is 64, so some 12px port probes round back to the centre.
  p3('workflow', 'perf3-wide-1e18'),
];
targets.push(...p3Targets);
// --- phase 4: erd inputs. Upstream first-draft fixtures copied verbatim; inline scenes from upstream tests; documented edits of orders.erd.json. ---
const erdNames = [];   // every clean erd input written below, by its fixture name (golden `<name>-rendered.html`, layout report `<name>.layout.json`)
for (const n of ['blog', 'shop', 'warehouse']) {
  fs.copyFileSync(path.join(TF, `erd-first-draft/${n}.erd.json`), out(`fixtures/diagrams/first-draft.${n}.erd.json`));
  erdNames.push(`first-draft.${n}`);
}
// rows(), fixture() and verticalFixture() verbatim from T/erd-label-capacity.test.mjs:13-41.
const rows = count => Array.from({ length: count }, (_, index) => ({ name: `field_${index}`, type: 'TEXT' }));
function fixture(quality = 'standard') {
  return {
    schema_version: 1, diagram_type: 'erd', meta: { title: 'Branch labels', locale: 'en', quality_profile: quality },
    layout: { mode: 'grid', gapX: 72, gapY: 40, entityW: 260 },
    entities: [
      { id: 'parent', label: 'Parent', row: 1, col: 0, attributes: rows(9) },
      { id: 'category', label: 'Category', row: 3, col: 0, attributes: rows(12) },
      { id: 'item', label: 'Item', row: 0, col: 1, width: 290, attributes: rows(28) },
    ],
    relationships: [
      { id: 'parent_link', from: 'item', to: 'parent', label: 'parentId', fromCardinality: 'many', toCardinality: 'one' },
      { id: 'category_link', from: 'item', to: 'category', label: 'categoryId', fromCardinality: 'many', toCardinality: 'one' },
    ],
  };
}
function verticalFixture(quality = 'standard') {
  const document = fixture(quality);
  document.entities = [
    { id: 'parent', label: 'Parent', row: 0, col: 0, attributes: rows(3) },
    { id: 'category', label: 'Category', row: 2, col: 0, attributes: rows(3) },
    { id: 'item', label: 'Item', row: 1, col: 0, width: 290, attributes: rows(3) },
  ];
  document.relationships[0].from = 'parent';
  document.relationships[0].to = 'item';
  return document;
}
// i18n fixture() verbatim from T/erd-i18n.test.mjs:12-25, called as its locale loop does (:77-78, `fixture(undefined, locale)`).
function i18nFixture(translations, locale = 'zh-CN') {
  return {
    schema_version: 1,
    diagram_type: 'erd',
    meta: {
      title: 'Authored data model', locale, output: 'diagram.html',
      ...(translations === undefined ? {} : { translations }),
    },
    entities: [{
      id: 'users', label: 'Authored users', pos: [80, 80],
      attributes: [{ name: 'user_id', type: 'int', key: 'pk' }],
    }],
  };
}
const erdWrite = (name, d) => { write(`fixtures/diagrams/${name}.erd.json`, d); erdNames.push(name); };
erdWrite('label-capacity', fixture());
erdWrite('label-capacity.showcase', fixture('showcase'));   // the tests' `for (const quality of ['standard', 'showcase'])`
erdWrite('label-capacity-vertical', verticalFixture());
for (const locale of ['en', 'zh-CN', 'zh-TW', 'es', 'ko', 'ar']) erdWrite(`i18n.${locale}`, i18nFixture(undefined, locale));
// Derived from orders.erd.json; each reaches a branch no clean upstream input does (survey-erd §8).
const orders = () => ex('orders.erd.json');
const erdCrossing = (d) => {   // two authored `via` routes that cross: clean under standard, composition/proper-crossing under showcase
  d.meta.quality_profile = 'standard';
  d.relationships.push({ id: 'cross_a', from: 'customer', to: 'product', fromCardinality: 'one', toCardinality: 'many', via: [[330, 120], [330, 260]] },
    { id: 'cross_b', from: 'inventory', to: 'order', fromCardinality: 'many', toCardinality: 'one', via: [[200, 226], [450, 226]] });
};
const lanesDoc = orders();   // a second customer->order link with another marker style: laneOffsets.size 2
lanesDoc.relationships.push({ id: 'customer_primary_order', from: 'customer', to: 'order', fromCardinality: 'one', toCardinality: 'one', toOptional: true, identifying: false, variant: 'dashed' });
erdWrite('orders.lanes', lanesDoc);
const sevenDoc = orders(); delete sevenDoc.meta.views;   // 4 tags + d3..d5 = 7 domains: the 7th hue wraps to `database`
for (let i = 3; i <= 5; i++) for (const [s, col] of [['a', 0], ['b', 1]]) {
  sevenDoc.entities.push({ id: `d${i}_${s}`, label: `d${i}_${s}`, tag: `d${i}`, row: i - 1, col, attributes: [{ name: 'id', type: 'bigint', key: 'pk' }] });
}
erdWrite('orders.seven-domains', sevenDoc);
const crossingDoc = orders(); erdCrossing(crossingDoc);
erdWrite('orders.crossing-standard', crossingDoc);
// TEST-003: trunk snap / bridge / coordinate-undefined delete (survey-test3 §1); helpers verbatim from the survey.
const tpk = [{ name: 'id', type: 'bigint', key: 'pk' }];
const twide = [...tpk, { name: 'a', type: 'bigint' }, { name: 'b', type: 'bigint' }, { name: 'c', type: 'bigint' }];
const trel = (id, from, to, extra = {}) => ({ id, from, to, fromCardinality: 'many', toCardinality: 'one', ...extra });
const tscene = (title, entities, relationships) => ({ schema_version: 1, diagram_type: 'erd', meta: { title, locale: 'en' },
  layout: { mode: 'grid', origin: [40, 80], gapX: 56, gapY: 72, entityW: 200 }, entities, relationships });
erdWrite('erd-trunk-snap', tscene('Snapped trunks', [
  { id: 'hub_a', label: 'hub_a', row: 0, col: 0, width: 200, attributes: twide },
  { id: 'hub_b', label: 'hub_b', row: 1, col: 0, width: 190, attributes: twide },
  { id: 'east_a1', label: 'east_a1', row: 0, col: 1, width: 200, attributes: tpk },
  { id: 'east_a2', label: 'east_a2', row: 1, col: 1, width: 200, attributes: tpk },
  { id: 'east_b1', label: 'east_b1', row: 2, col: 1, width: 200, attributes: tpk },
  { id: 'east_b2', label: 'east_b2', row: 3, col: 1, width: 200, attributes: tpk },
], [trel('a1_hub', 'east_a1', 'hub_a'), trel('a2_hub', 'east_a2', 'hub_a'), trel('b1_hub', 'east_b1', 'hub_b'), trel('b2_hub', 'east_b2', 'hub_b')]));
// T/erd-rendering.test.mjs:176-200 verbatim (the scene; the test's render call is not needed).
erdWrite('erd-trunk-bridge', {
  schema_version: 1, diagram_type: 'erd', meta: { title: 'Bundled fan-in', locale: 'en' },
  layout: { mode: 'grid', origin: [40, 80], gapX: 56, gapY: 72, entityW: 200 },
  entities: [
    { id: 'hub', label: 'hub', row: 0, col: 0, width: 200, attributes: twide },
    { id: 'east_a', label: 'east_a', row: 0, col: 1, width: 200, attributes: tpk },
    { id: 'east_b', label: 'east_b', row: 1, col: 1, width: 200, attributes: tpk },
  ],
  relationships: [trel('a_hub', 'east_a', 'hub'), trel('b_hub', 'east_b', 'hub')],
});
erdWrite('erd-trunk-all-clash', tscene('Three styles', [
  { id: 'hub_a', label: 'hub_a', row: 0, col: 0, width: 200, attributes: twide },
  { id: 'hub_b', label: 'hub_b', row: 1, col: 0, width: 200, attributes: twide },
  { id: 'hub_c', label: 'hub_c', row: 2, col: 0, width: 200, attributes: twide },
  ...[1, 2, 3, 4, 5, 6].map((n, i) => ({ id: `east_${n}`, label: `east_${n}`, row: i, col: 1, width: 200, attributes: tpk })),
], [trel('r1', 'east_1', 'hub_a'), trel('r2', 'east_2', 'hub_a'),
  trel('r3', 'east_3', 'hub_b', { identifying: false }), trel('r4', 'east_4', 'hub_b', { identifying: false }),
  trel('r5', 'east_5', 'hub_c', { variant: 'emphasis', label: 'five' }), trel('r6', 'east_6', 'hub_c', { variant: 'emphasis', label: 'six' })]));
// PORT-007 (3.2.0): a trunk bridge must not touch an unrelated route or an earlier bridge. fixture() verbatim from
// T/erd-trunk-bridges.test.mjs:14-50 (v3.2.0); each scenario is one the test renders.
function bridgeFixture({ horizontal = false, conflict, dashed = false, offset = 0, width } = {}) {
  const table = (id, pos, rows = 3) => ({
    id, label: id, pos, width: rows * 20 + 36,
    attributes: Array.from({ length: rows }, (_, index) => ({ name: `f${index}`, type: 'int' })),
  });
  const document = {
    schema_version: 1, diagram_type: 'erd',
    meta: { title: 'Independent relationship beside a shared parent', locale: 'en', quality_profile: 'showcase', legend: { mode: 'hidden' } },
    entities: [table('hub', [40, 80], 4), table('a', [240, 0]), table('b', [240, 280]), table('c', [440, 0]), table('d', [440, 280])],
    relationships: [
      { id: 'a_hub', from: 'a', to: 'hub', fromCardinality: 'many', toCardinality: 'one', fromSide: 'left', toSide: 'right' },
      { id: 'b_hub', from: 'b', to: 'hub', fromCardinality: 'many', toCardinality: 'one', fromSide: 'left', toSide: 'right' },
    ],
  };
  if (conflict) {
    const x = conflict === 'crossing' ? 164 : 172 + offset;
    const [top, bottom] = width > 1.5 || conflict === 'touch' ? [130, 146] : [128, 148];
    document.relationships.push({
      id: 'c_d', from: 'c', to: 'd', fromCardinality: 'many', toCardinality: 'one',
      fromSide: 'left', toSide: 'left',
      via: [[400, 48], [400, top], [x, top], [x, bottom], [400, bottom], [400, 328]],
      ...(dashed ? { identifying: false } : {}),
      ...(width === undefined ? {} : { width }),
    });
  }
  if (horizontal) {
    document.entities.forEach(entity => { entity.pos.reverse(); });
    document.relationships.forEach(relationship => {
      const sides = { left: 'top', right: 'bottom' };
      relationship.fromSide = sides[relationship.fromSide];
      relationship.toSide = sides[relationship.toSide];
      relationship.via?.forEach(point => point.reverse());
    });
  }
  return document;
}
erdWrite('erd-bridge-blocked-route', bridgeFixture({ conflict: 'crossing', dashed: true }));   // c_d crosses the 126..150 gap
// width 4 at offset 2.5: blocked only through (1.5 + 4) / 2 = 2.75; the same offset at the default 1.5 still bridges.
erdWrite('erd-bridge-wide-route', bridgeFixture({ conflict: 'near', offset: 2.5, width: 4 }));
// The test's "bridges survive when nearby strokes remain separate" pair (vertical): just past each half-width sum, so one trunk stays.
erdWrite('erd-bridge-near-clear', bridgeFixture({ conflict: 'near', offset: 2.85, width: 4 }));
erdWrite('erd-bridge-near-clear-thin', bridgeFixture({ conflict: 'near', offset: 1.6 }));
// The same pair horizontal (the test loops over both orientations).
erdWrite('erd-bridge-near-clear-h', bridgeFixture({ conflict: 'near', offset: 2.85, width: 4, horizontal: true }));
erdWrite('erd-bridge-near-clear-thin-h', bridgeFixture({ conflict: 'near', offset: 1.6, horizontal: true }));
// The test's horizontal overlap scenario: c_d runs along the bus inside the gap, so the bridge is rejected on axis 1.
erdWrite('erd-bridge-blocked-route-h', bridgeFixture({ conflict: 'overlap', horizontal: true }));
// Same-axis bridges in one cluster. m sends two relationships, so both ends are spread and alignAutomaticFacingPorts
// keeps m's slots (247.2, 271.2) 1.2px off the hub's (246, 270): runs a | m1 | m2 | b leave gaps A 222..246,
// B 247.2..270, C 271.2..294. B lies within 1.5 of the taken A and is rejected by the bridged check alone (every
// relationship is a cluster member, so no route conflicts); C is taken only because the rejected B was not appended.
// Standard profile: showcase fails the 1.2px interior segments as composition/micro-segment.
{
  const doc = bridgeFixture();
  doc.meta.quality_profile = 'standard';
  doc.entities = doc.entities.filter((entity) => ['hub', 'a', 'b'].includes(entity.id));
  doc.entities.find((entity) => entity.id === 'hub').pos = [40, 200];
  doc.entities.find((entity) => entity.id === 'b').pos = [240, 480];
  doc.entities.push({ ...doc.entities.find((entity) => entity.id === 'a'), id: 'm', label: 'm', pos: [240, 211.2] });
  doc.relationships.splice(1, 0, ...['m1_hub', 'm2_hub'].map((id) => (
    { id, from: 'm', to: 'hub', fromCardinality: 'many', toCardinality: 'one', fromSide: 'left', toSide: 'right' })));
  erdWrite('erd-bridge-blocked-bridge', doc);
}
targets.push(...erdNames.map((name) => p3('erd', name)));
// Quality-option goldens: minted with the env var upstream reads; C# renders the same input with RenderOptions.
const renderEnv = (type, input, output, env) => execFileSync(process.execPath, [path.join(UP, `renderers/${type}/render-${type}.mjs`), input, output], { stdio: 'inherit', env: { ...cleanEnv, ...env } });
const optionGoldens = [   // [type, input, golden, quality]
  ['dataflow', out('fixtures/diagrams/five-stage.dataflow.json'), 'five-stage.option-showcase-rendered.html', 'showcase'],
  ['workflow', path.join(EX, 'agent-tool-call.workflow.json'), 'agent-tool-call.option-standard-rendered.html', 'standard'],
];
for (const [type, input, golden, quality] of optionGoldens) renderEnv(type, input, out(`goldens/${golden}`), { ARCHIFY_QUALITY_PROFILE: quality });
for (const [type, input, golden] of targets) render(type, input, out(`goldens/${golden}`));
// Two hand-authored inputs whose pages live beside them (ParityTests Grid_layout…, No_profile_fixture_is_advisory); until the
// v3.3.5 re-pin they were rendered by hand.
render('architecture', out('fixtures/diagrams/grid-layout.architecture.json'), out('fixtures/diagrams/grid-layout-rendered.html'));
renderEnv('architecture', out('fixtures/diagrams/web-app.no-profile.architecture.json'), out('fixtures/diagrams/web-app.no-profile.showcase-rendered.html'), { ARCHIFY_QUALITY_PROFILE: 'showcase' });
// TEST-003 outcomes (survey-test3 §1): a later upstream change must not silently empty these rows.
{
  const html = (n) => fs.readFileSync(out(`goldens/${n}-rendered.html`), 'utf8');
  if (!html('erd-trunk-snap').includes('data-composition-points="256,108;256,612"')) throw new Error('erd-trunk-snap: no merged trunk at x=256');
  if (/data-er-trunk[^>]*a-emphasis|a-emphasis[^>]*data-er-trunk/.test(html('erd-trunk-all-clash'))) throw new Error('erd-trunk-all-clash: emphasis trunk drawn');
  if (!html('erd-trunk-all-clash').includes('data-er-trunk')) throw new Error('erd-trunk-all-clash: no trunks at all');
  // PORT-007: the rejected bridge splits the one 3.1.0 trunk (172,48;172,328) into two.
  const trunks = (n) => [...html(n).matchAll(/<path data-er-trunk=""[^>]*data-composition-points="([^"]+)"/g)].map((m) => m[1]).join(' | ');
  for (const n of ['erd-bridge-blocked-route', 'erd-bridge-wide-route']) {
    if (trunks(n) !== '172,48;172,126 | 172,150;172,328') throw new Error(`${n}: trunks ${trunks(n)}, expected the bridge 126..150 rejected`);
  }
  if (!/data-edge-id="c_d"[^>]*stroke-width="4"/.test(html('erd-bridge-wide-route'))) throw new Error('erd-bridge-wide-route: c_d not drawn at width 4');
  for (const n of ['erd-bridge-near-clear', 'erd-bridge-near-clear-thin']) {
    if (trunks(n) !== '172,48;172,328') throw new Error(`${n}: trunks ${trunks(n)}, expected the bridge to survive (one trunk)`);
  }
  for (const n of ['erd-bridge-near-clear-h', 'erd-bridge-near-clear-thin-h']) {
    if (trunks(n) !== '48,172;328,172') throw new Error(`${n}: trunks ${trunks(n)}, expected the bridge to survive (one trunk)`);
  }
  // 3.1.0 (checked once by rendering this input from c21c31ff): one trunk 48,172;328,172.
  if (trunks('erd-bridge-blocked-route-h') !== '48,172;126,172 | 150,172;328,172') throw new Error(`erd-bridge-blocked-route-h: trunks ${trunks('erd-bridge-blocked-route-h')}, expected the bridge 126..150 rejected`);
  // 3.1.0: one trunk 172,48;172,528. Appending the rejected B would also reject C: three trunks.
  if (trunks('erd-bridge-blocked-bridge') !== '172,48;172,247.2 | 172,270;172,528') throw new Error(`erd-bridge-blocked-bridge: trunks ${trunks('erd-bridge-blocked-bridge')}, expected only B rejected`);
}
// Node checker output for every golden (upstream 15 + ours); strip the absolute `file` so it is path-independent.
// The standard-profile crossing golden renders, but its report fails `orthogonal_arrows`: the authored `via` routes leave and
// enter their ports on diagonal segments. `relationship_crossings` passes.
const checkerFails = new Set(['orders.crossing-standard-rendered']);
// v3.3.5 ships no rendered pages in archify/examples: the 20 pages are the port's copy in upstream/examples (UPSTREAM.md), each
// equal to Node's render of its JSON (scripts/render-examples.mjs).
const COPIED_EX = path.join(ROOT, 'upstream', 'examples');
const upstreamGoldens = fs.readdirSync(COPIED_EX).filter((f) => f.endsWith('.html')).map((f) => path.join(COPIED_EX, f));
if (upstreamGoldens.length !== 20) throw new Error();
function writeCheckerReport(html) {
  const expectFail = checkerFails.has(path.basename(html, '.html'));
  let stdout;
  try {
    stdout = execFileSync(process.execPath, [path.join(UP, 'scripts/check-render-output.mjs'), html],
      { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], env: cleanEnv, maxBuffer: 64 * 1024 * 1024 });   // upstream's checker buffer
  } catch (e) { if (!expectFail || e.status !== 1 || !e.stdout) throw e; stdout = e.stdout; }
  const res = JSON.parse(stdout);
  if (res.ok === expectFail) throw new Error(`checker ${path.basename(html)}: ok ${res.ok}, expected ${!expectFail}`);
  delete res.file;
  write(`goldens/checker/${path.basename(html, '.html')}.json`, res);
}
for (const html of [...upstreamGoldens, ...[...targets, ...optionGoldens].map(([, , g]) => out(`goldens/${g}`))]) writeCheckerReport(html);
// Remote brand: upstream has no "offline" switch; `example.invalid` never resolves (fast ENOTFOUND), so upstream reports
// brand/capture-unavailable ("could not reproduce the pinned capture") and the render FAILS. Capture that receipt as the C# oracle.
try {
  execFileSync(process.execPath, [path.join(UP, 'renderers/architecture/render-architecture.mjs'), out('fixtures/diagrams/remote-brand.architecture.json'), out('goldens/remote-brand.html')],
    { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
  throw new Error('remote brand unexpectedly rendered — the fixture URL must not resolve');
} catch (e) { if (!e.stderr) throw e; write('fixtures/diagrams/remote-brand.expected.json', JSON.parse(String(e.stderr))); }
// Architecture failure receipt: the hand-authored web-app.invalid input (16 injected layout faults), until the v3.3.5 re-pin
// rendered by hand. Upstream must fail in validateArchitecture, not at the schema gate.
try {
  execFileSync(process.execPath, [path.join(UP, 'renderers/architecture/render-architecture.mjs'), out('fixtures/diagrams/web-app.invalid.architecture.json'), path.join(os.tmpdir(), 'archify-web-app-invalid.html')],
    { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
  throw new Error('web-app.invalid unexpectedly rendered');
} catch (e) {
  if (!e.stderr) throw e;
  const receipt = JSON.parse(String(e.stderr));
  if (!String(receipt.error).startsWith('Architecture layout validation failed')) throw new Error(`web-app.invalid fails elsewhere: ${receipt.error}`);
  write('fixtures/diagrams/web-app.invalid.expected.json', receipt);
}
// Sequence failure receipts: the sequence goldens are all clean, so these faults (one per validateSequence branch the
// Task 5 review probed) pin the diagnostic codes, subjects, evidence and fixes. Each input is the upstream cache-miss
// example with one edit; upstream must FAIL (exit 1, JSON receipt on stderr) or the row is skipped and reported.
const sequenceFaults = [
  ['label-overlap', (d) => { d.messages[3].y = 210; }],                                                   // two labels share y 210
  ['self-message', (d) => { d.messages[2].to = 'api'; }],
  ['note-overlap', (d) => { d.messages[4].note = 'cache lookup by tenant and user id with a fallback to the primary store when the entry is stale or missing entirely'; }],
  ['note-canvas-limit', (d) => { d.messages[11].note = 'final render step with a long explanatory note that keeps wrapping inside the narrow lane gap until it runs past the canvas bottom edge for sure, really, many many words more'; d.messages[11].from = 'user'; d.messages[11].to = 'web'; }],
  ['segment-border-run', (d) => { d.segments[1].from = 270; }],
  ['segment-label-wide', (d) => { d.segments[2].label = 'R'.repeat(220); }],
  ['legend-room', (d) => { d.meta.viewBox = [1080, 500]; d.segments.pop(); d.activations = d.activations.filter((a) => a.to < 440); d.messages = d.messages.filter((m) => m.y < 420); }],
  ['participant-overflow', (d) => { d.participants[2].label = 'API Gateway Request Handler Service Layer'; d.participants[2].sublabel = 'handles every inbound request and fans out to downstream services'; }],
  ['duplicate-participant', (d) => { d.participants[6].id = d.participants[5].id; }],                     // `participants.size !== length` (TEST-001)
];
for (const [name, fault] of sequenceFaults) {
  const diagram = JSON.parse(fs.readFileSync(path.join(EX, 'cache-miss-request.sequence.json'), 'utf8'));
  fault(diagram);
  diagram.meta.output = `${name}.html`;
  write(`fixtures/diagrams/${name}.sequence.json`, diagram);
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/sequence/render-sequence.mjs'), out(`fixtures/diagrams/${name}.sequence.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    fs.rmSync(out(`goldens/${name}.html`), { force: true });
    throw new Error(`sequence fault ${name} unexpectedly rendered`);
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; write(`fixtures/diagrams/${name}.sequence.expected.json`, JSON.parse(String(e.stderr))); }
}
// Lifecycle failure receipts: one injected fault per diagnostic code validateStructure/validateLayout can emit.
const lifecycleFaults = [
  ['unknown-main-path-state', (d) => { d.mainPath[2] = 'ghost'; }],
  ['unknown-endpoint', (d) => { d.transitions[4].to = 'nowhere'; }],
  ['duplicate-state', (d) => { d.states.push({ ...d.states[5] }); }],
  ['repeated-main-path-state', (d) => { d.mainPath.push('planning'); }],
  ['main-path-gap', (d) => { d.transitions.splice(0, 1); }],
  ['state-text-too-long', (d) => { d.states[1].sublabel = 'x'.repeat(60); d.states[2].label = 'Executing every queued tool call'; }],
  ['crowded-side-transitions', (d) => { for (let i = 0; i < 6; i += 1) d.transitions.push({ from: 'approval', to: 'failed', label: `trigger ${i}` }); }],
  // too-wide and label-unplaced: v3.5.0 wraps these labels and draws the page; tools/v350-seeds/C6.json 812d13 and 115198 reach the two codes.
];
for (const [name, fault] of lifecycleFaults) {
  const diagram = JSON.parse(fs.readFileSync(path.join(EX, 'agent-run.lifecycle.json'), 'utf8'));
  fault(diagram);
  diagram.meta.output = `${name}.html`;
  write(`fixtures/diagrams/${name}.lifecycle.json`, diagram);
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/lifecycle/render-lifecycle.mjs'), out(`fixtures/diagrams/${name}.lifecycle.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    fs.rmSync(out(`goldens/${name}.html`), { force: true });
    throw new Error(`lifecycle fault ${name} unexpectedly rendered`);
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; write(`fixtures/diagrams/${name}.lifecycle.expected.json`, JSON.parse(String(e.stderr))); }
}
// Class failure receipts: one injected fault per diagnostic code validateClassDiagram (and the module-load placement
// gate) can emit, from the payments example. `unplaced-type` reaches the "Class diagram placement failed" throw at
// render-class.mjs:248; the rest reach the validation throw at :813 with their typed detail.
const classFaults = [
  ['realization-target', (d) => { d.types[1].kind = 'class'; }],                                         // both realizations now target a class
  ['inheritance-kind', (d) => { d.relationships[2].kind = 'inheritance'; }],                             // class -> interface as inheritance
  ['inheritance-cycle', (d) => { d.relationships.push({ from: 'card_gateway', to: 'wallet_gateway', kind: 'inheritance' }, { from: 'wallet_gateway', to: 'card_gateway', kind: 'inheritance' }); }],
  ['title-text-capacity', (d) => { d.types[2].label = 'OrderAggregateRootEntity'; d.types[2].width = 120; }],
  // marker-capacity: v3.5.0 spreads these markers and draws the page; tools/v350-seeds/C12.json 4c8f62 reaches the code.
  ['unknown-type', (d) => { d.relationships[0].to = 'ghost'; }],
  ['unplaced-type', (d) => { delete d.types[0].row; }],
  ['duplicate-type-id', (d) => { d.types[4].id = d.types[3].id; d.relationships = d.relationships.filter((r) => r.from !== d.types[4].id && r.to !== d.types[4].id); }],   // probe cl-dup-type-id (TEST-001)
];
for (const [name, fault] of classFaults) {
  const diagram = JSON.parse(fs.readFileSync(path.join(EX, 'payments.class.json'), 'utf8'));
  fault(diagram);
  diagram.meta.output = `${name}.html`;
  write(`fixtures/diagrams/${name}.class.json`, diagram);
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/class/render-class.mjs'), out(`fixtures/diagrams/${name}.class.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    fs.rmSync(out(`goldens/${name}.html`), { force: true });
    throw new Error(`class fault ${name} unexpectedly rendered`);
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; write(`fixtures/diagrams/${name}.class.expected.json`, JSON.parse(String(e.stderr))); }
}
// Class layout reports (`--layout-json` stdout) for the two upstream class goldens: the C# LayoutReport must stringify
// to these bytes (same keys, same order, same numbers).
for (const [name, input] of [['class-payments', 'payments.class.json'], ['class-payment-processors', 'payment-processors.class.json']]) {
  const stdout = execFileSync(process.execPath, [path.join(UP, 'renderers/class/render-class.mjs'), path.join(EX, input), out(`goldens/${name}.layout.html`), '--layout-json'],
    { encoding: 'utf8', env: cleanEnv, stdio: ['ignore', 'pipe', 'pipe'] });
  fs.writeFileSync(out(`fixtures/diagrams/${name}.layout.json`), stdout);
}
// Tree failure receipts: payment-platform.tree.json with one fault each, one per code render-tree.mjs can emit
// (validateStructure's four tree/* codes and the canvas check's layout/constraint).
const treeFaults = [
  ['root-count', (d) => { delete d.nodes[1].parent; }],                                                   // orders becomes a second root
  ['missing-parent', (d) => { d.nodes[1].parent = 'ghost'; }],
  ['duplicate-id', (d) => { d.nodes[4].id = 'cancel_order'; }],                                           // create_order renamed onto its sibling
  ['cycle', (d) => { d.nodes[1].parent = 'create_order'; }],                                              // orders <-> create_order, reached twice
  ['canvas-constraint', (d) => { d.meta.viewBox = [400, 240]; }],
];
for (const [name, fault] of treeFaults) {
  const diagram = JSON.parse(fs.readFileSync(path.join(EX, 'payment-platform.tree.json'), 'utf8'));
  fault(diagram);
  diagram.meta.output = `${name}.html`;
  write(`fixtures/diagrams/${name}.tree.json`, diagram);
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/tree/render-tree.mjs'), out(`fixtures/diagrams/${name}.tree.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    fs.rmSync(out(`goldens/${name}.html`), { force: true });
    throw new Error(`tree fault ${name} unexpectedly rendered`);
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; write(`fixtures/diagrams/${name}.tree.expected.json`, JSON.parse(String(e.stderr))); }
}
// Tree layout reports (`--layout-json` stdout) for both upstream tree goldens and the rightward fixture.
for (const [name, input] of [['tree-payment-platform', path.join(EX, 'payment-platform.tree.json')], ['tree-archify-repository', path.join(EX, 'archify-repository.tree.json')],
  ['tree-payment-platform.right', out('fixtures/diagrams/payment-platform.right.tree.json')]]) {
  const stdout = execFileSync(process.execPath, [path.join(UP, 'renderers/tree/render-tree.mjs'), input, out(`goldens/${name}.layout.html`), '--layout-json'],
    { encoding: 'utf8', env: cleanEnv, stdio: ['ignore', 'pipe', 'pipe'] });
  fs.writeFileSync(out(`fixtures/diagrams/${name}.layout.json`), stdout);
}
// Timeline failure receipts: payment-incident.timeline.json with one fault each, one per code render-timeline.mjs's input
// checks (:61-110) can emit, plus the second branch of each two-branch check.
const timelineFaults = [
  ['invalid-timezone', (d) => { d.meta.timezone = 'Mars/Olympus_Mons'; }],
  ['invalid-timezone-windows', (d) => { d.meta.timezone = 'China Standard Time'; }],                   // a Windows id V8 rejects
  ['duplicate-lane-id', (d) => { d.lanes.push({ ...d.lanes[0] }); }],
  ['duplicate-id', (d) => { d.events[2].id = 'alert'; }],
  ['invalid-timestamp', (d) => { d.events[1].at = '2026-02-30T10:05:00+08:00'; }],                       // schema-valid, calendar-invalid
  ['invalid-timestamp-hour', (d) => { d.events[3].at = '2026-10-01T25:15:00+08:00'; }],                  // calendar-valid, Date.parse NaN
  ['unknown-lane', (d) => { d.events[1].lane = 'ghost'; delete d.events[4].lane; }],                     // both message variants
];
for (const [name, fault] of timelineFaults) {
  const diagram = JSON.parse(fs.readFileSync(path.join(EX, 'payment-incident.timeline.json'), 'utf8'));
  fault(diagram);
  diagram.meta.output = `${name}.html`;
  write(`fixtures/diagrams/${name}.timeline.json`, diagram);
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/timeline/render-timeline.mjs'), out(`fixtures/diagrams/${name}.timeline.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    fs.rmSync(out(`goldens/${name}.html`), { force: true });
    throw new Error(`timeline fault ${name} unexpectedly rendered`);
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; write(`fixtures/diagrams/${name}.timeline.expected.json`, JSON.parse(String(e.stderr))); }
}
// Timeline layout reports (`--layout-json` stdout) for the timeline goldens and the tick probes.
for (const [name, input] of [['timeline-payment-incident', path.join(EX, 'payment-incident.timeline.json')],
  ['timeline-archify-dev-activity', path.join(EX, 'archify-dev-activity.timeline.json')],
  ['dst-new-york', out('fixtures/diagrams/dst-new-york.timeline.json')],
  ['payment-incident.zh-CN', out('fixtures/diagrams/payment-incident.zh-CN.timeline.json')],
  ...tickProbes.map(({ meta: { title } }) => [title, out(`fixtures/diagrams/${title}.timeline.json`)])]) {
  const stdout = execFileSync(process.execPath, [path.join(UP, 'renderers/timeline/render-timeline.mjs'), input, out(`goldens/${name}.layout.html`), '--layout-json'],
    { encoding: 'utf8', env: cleanEnv, stdio: ['ignore', 'pipe', 'pipe'] });
  fs.writeFileSync(out(`fixtures/diagrams/${name}.layout.json`), stdout);
}
// Each tick probe reaches its branch (a later upstream change must not silently turn one into a no-op).
{
  const zoneOffset = (tz, ms) => {   // verbatim render-timeline.mjs:121-127 over wallParts
    const w = wallParts(tz, ms); const local = new Date(0);
    local.setUTCFullYear(+w.y, +w.mo - 1, +w.d); local.setUTCHours(+w.h, +w.mi, +w.s, 0);
    return local.getTime() - Math.floor(ms / 1000) * 1000;
  };
  const probe = (name) => {
    const report = JSON.parse(fs.readFileSync(out(`fixtures/diagrams/${name}.layout.json`), 'utf8'));
    const html = fs.readFileSync(out(`goldens/${name}-rendered.html`), 'utf8');
    const tickLabels = [...html.matchAll(/<text\b[^>]*\btl-tick\b[^>]*>([^<]*)<\/text>/g)].map((m) => m[1]);
    const texts = [...html.matchAll(/>([^<]*)<\/text>/g)].map((m) => m[1]);
    const fail = (why) => { throw new Error(`${name}: ${why}`); };
    return { report, tickLabels, texts, fail, ticks: report.ticks.map(({ t }) => t), seg: report.segments[0] };
  };
  const count = (list, value) => list.filter((x) => x === value).length;
  { const { report, seg, fail } = probe('dst-roundtrip-segment'); const tz = 'America/New_York';
    if (report.segments.length !== 1) fail(`${report.segments.length} segments, expected 1`);
    if (zoneOffset(tz, seg.start) !== zoneOffset(tz, seg.end)) fail('end offsets differ');
    const offsets = new Set([zoneOffset(tz, seg.start), zoneOffset(tz, seg.end)]);
    for (let p = seg.start + 86_400_000; p < seg.end; p += 86_400_000) offsets.add(zoneOffset(tz, p));
    if (offsets.size !== 2) fail(`offsets.size ${offsets.size}, expected 2`); }
  { const { tickLabels, ticks, fail } = probe('dst-fall-back-hour');
    if (ticks[1] - ticks[0] !== 1_800_000) fail('tick interval is not 30 minutes');
    if (count(tickLabels, '01:00') !== 2 || count(tickLabels, '01:30') !== 2) fail(`labels ${tickLabels.join(' | ')}`); }
  { const { tickLabels, fail } = probe('dst-spring-forward-hour');
    if (!tickLabels.length || tickLabels.some((label) => label.startsWith('02:'))) fail(`labels ${tickLabels.join(' | ') || '(none)'}`); }
  { const { texts, fail } = probe('ms-clock-label');
    for (const end of [':05.250', ':59.750', ':00:08']) if (!texts.some((x) => x.endsWith(end))) fail(`no label ends in ${end}`); }
  { const { ticks, seg, fail } = probe('dst-lord-howe'); const tz = 'Australia/Lord_Howe'; const interval = ticks[1] - ticks[0];
    if (interval !== 3_600_000) fail('tick interval is not one hour');
    const offset = zoneOffset(tz, seg.start); const old = [];   // 3.1.0: one offset, the segment start's
    for (let t = Math.ceil((seg.start + offset) / interval) * interval - offset; t <= seg.end; t += interval) old.push(t);
    if (JSON.stringify(old) === JSON.stringify(ticks)) fail('tick set equals the 3.1.0 single-offset loop'); }
}
// Waterfall failure receipts: checkout-request.waterfall.json with one fault each, one per code render-waterfall.mjs's timing
// checks (:54-105) can emit, every per-span invalid-timing message, and the axis-scale site (:167-171).
const waterfallFaults = [
  ['duplicate-id', (d) => { d.spans[2].id = 'auth'; }],                                                  // inventory renamed onto its sibling
  ['invalid-timing', (d) => {
    d.spans[2].end = 50;                                                                                  // before start, and disagrees with duration
    d.spans[3].end = 250;                                                                                 // disagrees with start + duration
    delete d.spans[4].duration;                                                                           // neither end nor duration
    delete d.spans[5].duration; d.spans[5].status = 'cancelled';                                          // same, status in evidence
  }],
  ['invalid-timing-overflow', (d) => { d.spans[5].start = 1e308; d.spans[5].duration = 1e308; }],         // derived end is Infinity
  ['invalid-timing-scale', (d) => { d.spans = [{ id: 'request', name: 'POST /checkout', start: 0, end: 5e-324 }]; }],   // 760 / 5e-324 = Infinity
  ['missing-parent', (d) => { d.spans[1].parent = 'ghost'; }],
  ['cycle', (d) => { d.spans[0].parent = 'auth'; d.spans[5].parent = 'save'; }],                        // request <-> auth reached thrice, save -> save
];
for (const [name, fault] of waterfallFaults) {
  const diagram = JSON.parse(fs.readFileSync(path.join(EX, 'checkout-request.waterfall.json'), 'utf8'));
  fault(diagram);
  diagram.meta.output = `${name}.html`;
  write(`fixtures/diagrams/${name}.waterfall.json`, diagram);
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/waterfall/render-waterfall.mjs'), out(`fixtures/diagrams/${name}.waterfall.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    fs.rmSync(out(`goldens/${name}.html`), { force: true });
    throw new Error(`waterfall fault ${name} unexpectedly rendered`);
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; write(`fixtures/diagrams/${name}.waterfall.expected.json`, JSON.parse(String(e.stderr))); }
}
// Waterfall layout reports (`--layout-json` stdout) for the waterfall goldens and the axis probes.
for (const [name, input] of [['waterfall-checkout-request', path.join(EX, 'checkout-request.waterfall.json')],
  ['waterfall-example-rebuild', path.join(EX, 'example-rebuild.waterfall.json')],
  ['incomplete-trace', out('fixtures/diagrams/incomplete-trace.waterfall.json')],
  ...axisProbes.map(({ meta: { title } }) => [title, out(`fixtures/diagrams/${title}.waterfall.json`)])]) {
  const stdout = execFileSync(process.execPath, [path.join(UP, 'renderers/waterfall/render-waterfall.mjs'), input, out(`goldens/${name}.layout.html`), '--layout-json'],
    { encoding: 'utf8', env: cleanEnv, stdio: ['ignore', 'pipe', 'pipe'] });
  fs.writeFileSync(out(`fixtures/diagrams/${name}.layout.json`), stdout);
}
// Each axis probe reaches its branch (a later upstream change must not silently turn one into a no-op).
{
  const { nodeTextFit } = await imp('renderers/shared/text-fit.mjs');
  const tickStepOf = (wall, axisWidth) => {   // verbatim render-waterfall.mjs:176-184 (minTickPx 80, NICE)
    if (!wall) return 1;
    const target = (80 / axisWidth) * wall;
    let magnitude = 10 ** Math.floor(Math.log10(target));
    for (;;) {
      for (const factor of [1, 2, 2.5, 5]) if (factor * magnitude >= target) return factor * magnitude;
      magnitude *= 10;
    }
  };
  const probe = (name) => {
    const report = JSON.parse(fs.readFileSync(out(`fixtures/diagrams/${name}.layout.json`), 'utf8'));
    const html = fs.readFileSync(out(`goldens/${name}-rendered.html`), 'utf8');
    const labels = [...html.matchAll(/<text x="([^"]+)"[^>]*class="t-muted wf-num" font-size="10\.5" text-anchor="middle">([^<]*)<\/text>/g)]
      .map((m) => ({ x: Number(m[1]), text: m[2] }));
    const durations = report.rows.map((row) => row.end - row.start);   // no open span in a probe, so row.end is the recorded end
    const resolution = Math.min(tickStepOf(report.wall, report.axis.x1 - report.axis.x0), ...durations.filter((d) => d > 0));   // :197
    const ordinaryFits = (v, res) => Math.abs(v) < 1e21 && Math.abs(Number(wfNumber(v).replaceAll(',', '')) - v) <= res / 100;
    const times = [...report.rows.flatMap((row) => [row.start, row.end]), ...report.ticks.map(({ t }) => t)];
    const fail = (why) => { throw new Error(`${name}: ${why}`); };
    return { report, html, labels, durations, resolution, ordinaryFits, times, fail, ticks: report.ticks };
  };
  { const { html, durations, resolution, ordinaryFits, times, fail } = probe('epoch-offsets');
    const precise = times.filter((v) => !ordinaryFits(v, resolution));
    if (!precise.length) fail('no recorded time takes the precision branch');
    for (const v of precise) {
      const text = wfTimeNumber(v, resolution);
      if (text === wfNumber(v) || !html.includes(text)) fail(`${v}: "${text}" missing or equal to 3.1.0's number()`);
    }
    if (!durations.includes(0)) fail('no zero-length span');
    if (!times.some((v) => ordinaryFits(v, resolution) && !ordinaryFits(v, 0))) fail('counting the zero-length span would change no label'); }
  { const { labels, ticks, resolution, fail } = probe('crowded-axis');
    const text = (t) => `${wfTimeNumber(t, resolution)} ms`;
    if (ticks.length < 3) fail(`${ticks.length} ticks, expected an intermediate one`);
    if (labels[0]?.text !== text(ticks[0].t) || labels.at(-1)?.text !== text(ticks.at(-1).t)) fail('an endpoint label is missing');
    if (labels.length >= ticks.length) fail('no intermediate label omitted'); }
  { const { report, labels, ticks, fail } = probe('endpoint-shift');
    if (ticks.length !== 2 || labels.length !== 2) fail(`${ticks.length} ticks, ${labels.length} labels, expected 2 and 2`);
    const half = (textUnits(labels[0].text) * 10.5 * nodeTextFit.widthFactor + 4) / 2;
    const clamped = Math.max(28 + half, Math.min(ticks[0].x, report.viewBox[0] - 28 - half));   // :244, margin 28
    if (!(labels[0].x < clamped)) fail(`first label at ${labels[0].x}, unshifted ${clamped}`); }
  { const { html, durations, resolution, report, fail } = probe('zero-duration');
    if (!durations.length || durations.some((d) => d > 0)) fail(durations.length ? 'a positive duration' : 'no spans');
    const t0 = report.origin;
    if (resolution !== 1 || wfTimeNumber(t0, resolution) !== wfNumber(t0) || wfTimeNumber(t0, 0) === wfNumber(t0) || !html.includes(`${wfNumber(t0)} → `)) {
      fail('the header range does not tell timeResolution = tickStep from 0');
    } }
}
// --- phase 3 manifest: one row per workflow/dataflow input, with owning task and (workflow) the compiler branches it reaches ---
// A private instance of one renderer directory, with source edits. Since v3.3.x the compilers are split over sibling modules, so
// an in-thread load hook gives every `./sibling.mjs` of a `?tag` module the same `?tag` (an earlier import cannot serve the
// unedited module) and rewrites the files named in `edits` in memory; `../shared/*` stays the instance imp() uses. Each anchor
// must occur exactly once, and every edited file must have been loaded.
async function taggedImport(tag, rels, edits) {
  const edited = new Set();
  const hook = registerHooks({
    resolve(specifier, context, nextResolve) {
      const resolved = nextResolve(specifier, context);
      return context.parentURL?.endsWith(`?${tag}`) && specifier.startsWith('./') ? { ...resolved, url: `${resolved.url}?${tag}` } : resolved;
    },
    load(url, context, nextLoad) {
      const result = nextLoad(url, context);
      const file = url.endsWith(`?${tag}`) ? path.posix.basename(url.slice(0, -tag.length - 1)) : null;
      if (!file || !edits[file]) return result;
      let src = String(result.source).replace(/\r\n/g, '\n');
      for (const [anchor, replacement] of edits[file]) {
        const count = src.split(anchor).length - 1;
        if (count !== 1) throw new Error(`${tag}: anchor in ${file} has ${count} occurrences, expected 1: ${anchor}`);
        src = src.replace(anchor, () => replacement);
      }
      edited.add(file);
      return { ...result, source: src, shortCircuit: true };
    },
  });
  try {
    const modules = [];
    for (const rel of rels) modules.push(await import(`${pathToFileURL(path.join(UP, rel)).href}?${tag}`));
    for (const file of Object.keys(edits)) if (!edited.has(file)) throw new Error(`${tag}: ${file} was never loaded`);
    return modules;
  } finally { hook.deregister(); }
}
// Coverage probe: the workflow compiler with a tag call inserted after each anchor (workflow-routing.mjs's router closures since
// the v3.3.x split; `sizing` is still in workflow-compiler.mjs).
const covered = (tag, anchor) => [anchor, `${anchor}globalThis.__wfcov?.add('${tag}');\n`];
const [wfProbe] = await taggedImport('wfcov', ['renderers/workflow/workflow-compiler.mjs'], {
  'workflow-routing.mjs': [
    covered('controlled', 'function readableControlledRoute(edge, from, to) {\n'),
    covered('preset', 'function readablePresetVia(edge, from, to, start, end, fromSide, toSide) {\n'),
    covered('endpoint-repairs', 'function automaticEndpointRepairs(edge, selected, from, to, naturalFromSide, naturalToSide, narrowSlots = false) {\n'),
    covered('internal-detour', 'function readableInternalDetourPlans(edge, selected, from, to, naturalFromSide, naturalToSide) {\n'),
    covered('free-space', 'function readableFreeSpacePlans(edge, selected, from, to, naturalFromSide, naturalToSide) {\n'),
  ],
  'workflow-compiler.mjs': [covered('sizing', 'widthOverrides.set(node.id, width);\n')],
});
const coverageOf = (workflow, qualityProfile) => {
  globalThis.__wfcov = new Set();
  wfProbe.compileWorkflow({ workflow: JSON.parse(JSON.stringify(workflow)), qualityProfile, sourceEvidence: null });
  const tags = [...globalThis.__wfcov].sort(); delete globalThis.__wfcov; return tags;
};
const repoRel = (p) => (p.startsWith(EX) ? `upstream/examples/${path.basename(p)}` : path.relative(ROOT, p).replaceAll('\\', '/'));
const PIN_KEYS = ['via', 'labelAt', 'channelX', 'channelY', 'route', 'fromSide', 'toSide', 'labelDx', 'labelDy', 'labelSegment'];
const goldenName = (g) => g.replace('-rendered.html', '');
const optionQuality = new Map(optionGoldens.map(([, , g, quality]) => [goldenName(g), quality]));
const p3Rows = [   // [name, type, input, golden (repo-relative)]
  ['agent-tool-call', 'workflow', path.join(EX, 'agent-tool-call.workflow.json'), 'upstream/examples/workflow-agent-tool-call-rendered.html'],
  ['product-analytics', 'dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'upstream/examples/dataflow-product-analytics.html'],
  ...[...p3Targets, ...optionGoldens].map(([type, input, golden]) => [goldenName(golden), type, input, `tests/goldens/${golden}`]),
].map(([name, type, input, golden]) => {
  const d = JSON.parse(fs.readFileSync(input, 'utf8'));
  const qualityProfile = optionQuality.get(name) ?? d.meta?.quality_profile ?? null;
  const pins = (d.edges || d.flows || []).some((r) => PIN_KEYS.some((k) => r[k] !== undefined));
  const coverage = type === 'workflow' ? coverageOf(d, qualityProfile ?? undefined) : [];
  const viewBox = Array.isArray(d.meta?.viewBox);
  const task = type === 'dataflow' ? (viewBox ? 4 : 5)
    : d.schema_version === 1 ? 7
      : ['agent-tool-call.option-standard', 'holiday-planning.brand'].includes(name) ? 11
        : pins || coverage.includes('controlled') || coverage.includes('preset') ? 10 : 8;
  return { name, type, input: repoRel(input), golden, schemaVersion: d.schema_version, viewBox, qualityProfile, locale: d.meta?.locale ?? null, pins, coverage, task };
});
write('fixtures/diagrams/phase3-manifest.json', {
  coverageNote: 'coverage = workflow-compiler branches reached by an instrumented in-process compile (controlled, preset, sizing decide ownership; endpoint-repairs, internal-detour, free-space are information for reviewers). Fix-discovery recompiles also reach them, so a tag is a superset of the final layout\'s branches. Never an expected value.',
  rows: p3Rows,
});
// Workflow compiler receipts: the CLI's own `--layout-json` stdout (render-workflow.mjs:30-33 prints JSON.stringify(compiled.receipt, null, 2)).
// A child process because diagnostics.mjs (already loaded through geometry.mjs above) fixes ARCHIFY_DIAGNOSTIC_FORMAT at import time.
fs.mkdirSync(out('fixtures/workflow'), { recursive: true });
for (const { name, type, input } of p3Rows.filter((r) => r.type === 'workflow')) {
  const option = optionQuality.has(name) ? { ARCHIFY_QUALITY_PROFILE: optionQuality.get(name) } : {};
  const stdout = execFileSync(process.execPath, [path.join(UP, `renderers/${type}/render-${type}.mjs`), path.join(ROOT, input), out(`goldens/${name}.layout.html`), '--layout-json'],
    { encoding: 'utf8', env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json', ...option }, stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024 });
  fs.writeFileSync(out(`fixtures/workflow/${name}.receipt.json`), stdout);
}
// T/workflow-migration-semantics.test.mjs (v3.2.0) document(): a v1 workflow whose labelAt-pinned bottom-channel pin-edge fails the
// intrinsic candidate, so column capacity falls back to planningWorkflow, which drops that edge (#497).
const migrationSemanticsDocument = (semanticChecks) => ({
  schema_version: 1, diagram_type: 'workflow',
  meta: { title: 'Fallback semantic contract', output: 'fallback.html', viewBox: [720, 520], legend: { mode: 'hidden' } },
  lanes: [{ id: 'pin', label: 'Pinned label' }, { id: 'straight', label: 'Straight constraint' }, { id: 'blocker', label: 'Blocker' }],
  nodes: [
    { id: 'a', lane: 'pin', col: 0, type: 'backend', label: 'A' }, { id: 'b', lane: 'pin', col: 1, type: 'backend', label: 'B' },
    { id: 'c', lane: 'straight', col: 0, type: 'backend', label: 'C' }, { id: 'd', lane: 'straight', col: 1, type: 'backend', label: 'D' },
    { id: 'obstacle', lane: 'blocker', col: 4, type: 'database', label: 'Obstacle' },
  ],
  mainPath: ['a', 'b'], semanticChecks: structuredClone(semanticChecks),
  edges: [
    { id: 'pin-edge', from: 'a', to: 'b', label: 'p', labelAt: [562, 367], route: 'bottom-channel', fromSide: 'bottom', toSide: 'bottom' },
    { id: 'straight-edge', from: 'c', to: 'd', label: 'x', route: 'straight' },
  ],
});
// Phase-3 failure receipts: one fault per diagnostic code; upstream must FAIL with the target code in its receipt or the script throws.
const p3Faults = [   // [type, source input (null: the edit builds the document), name, target code, edit]
  // workflow v2 without pins (holiday-planning, zh-CN). lanes calendar makeup; nodes today@calendar:0 mid_autumn@calendar:1 national_day@calendar:3
  // year_end@calendar:5 makeup_work@makeup:3; edges 0 today>mid_autumn 1 mid_autumn>national_day 2 national_day>year_end 3 national_day>makeup_work
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-duplicate-node-id', 'workflow/duplicate-node-id', (d) => { d.nodes[2].id = d.nodes[1].id; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-duplicate-lane-id', 'workflow/duplicate-lane-id', (d) => { d.lanes[1].id = d.lanes[0].id; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-unknown-edge-endpoint', 'workflow/unknown-edge-endpoint', (d) => { d.edges[2].to = 'year_ned'; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-unknown-node-lane', 'workflow/unknown-node-lane', (d) => { d.nodes[4].lane = 'makeups'; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-node-overlap', 'workflow/node-overlap', (d) => { d.nodes[4].lane = 'calendar'; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-viewbox-capacity', 'workflow/viewbox-capacity', (d) => { d.meta.viewBox = [700, 360]; }],   // schema minimum width is 700
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-sublabel-readability', 'workflow/sublabel-readability',
    (d) => { for (const n of d.nodes) n.width = 280; d.nodes[1].width = 92; d.nodes[1].sublabel = '1234567890123456789012'; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-semantic-reference', 'workflow/semantic-node-reference', (d) => { d.semanticChecks = { allowedRoots: ['nobody'] }; }],
  ['workflow', path.join(EX, 'holiday-planning.workflow.json'), 'wf-required-edge', 'workflow/required-edge', (d) => { d.semanticChecks = { requiredEdges: [{ from: 'today', to: 'year_end' }] }; }],
  // workflow v2 with pins/presets (agent-tool-call)
  ['workflow', path.join(EX, 'agent-tool-call.workflow.json'), 'wf-preset-conflict', 'workflow/route-preset-conflict', (d) => { d.edges[0].route = 'drop'; }],
  ['workflow', path.join(EX, 'agent-tool-call.workflow.json'), 'wf-single-pin-conflict', 'workflow/explicit-pin-conflict', (d) => { d.edges[1].via = [[300, 60]]; }],
  // workflow v1
  ['workflow', path.join(EX, 'incident-response.workflow.json'), 'wf-unknown-main-path', 'workflow/unknown-endpoint', (d) => { d.mainPath[3] = 'ghost'; }],
  ['workflow', path.join(TF, 'v1-workflow-explicit-coordinates.workflow.json'), 'wf-v1-column-capacity', 'workflow/column-capacity', (d) => { d.nodes[2].col = 1; d.nodes[3].col = 2; }],
  ['workflow', path.join(TF, 'workflow-first-draft/release-luna.workflow.json'), 'wf-release-luna', 'workflow/node-overlap', () => {}],   // upstream's own negative fixture, unedited
  // migrationSemanticsDocument with a/b widened to 130px (2px of the 8px clearance): only the planning fallback can offer the
  // migration, and its required a→b edge is the one planning drops. No source input: the edit builds the whole document.
  // Verified once out of tree (PORT-007 Task 5 scratchpad probe), not by this script: 3.1.0's receipt for this input has supportedFixes [], 3.2.0's offers the migration.
  ['workflow', null, 'wf-v1-semantic-fallback', 'workflow/column-capacity', (d) => {
    Object.assign(d, migrationSemanticsDocument({ requiredEdges: [{ from: 'a', to: 'b' }] }));
    d.nodes[0].width = 130; d.nodes[1].width = 130;
  }],
  // dataflow (product-analytics, viewBox 1080x520)
  ['dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'df-unknown-endpoint', 'dataflow/unknown-endpoint', (d) => { d.flows[2].to = 'consnt'; }],
  ['dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'df-node-above-area', 'dataflow/node-above-area', (d) => { d.nodes[3].yOffset = -400; }],
  ['dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'df-node-below-area', 'dataflow/node-below-area', (d) => { d.nodes[9].row = 4; d.nodes[9].yOffset = 300; }],
  ['dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'df-node-below-area-raised', 'dataflow/node-below-area', (d) => { d.nodes[9].row = 2; d.nodes[9].yOffset = 160; }],
  ['dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'df-duplicate-node', 'layout/constraint', (d) => { d.nodes[4].id = d.nodes[3].id; }],
  ['dataflow', path.join(EX, 'product-analytics.dataflow.json'), 'df-pinned-crossing', 'composition/proper-crossing',
    (d) => { delete d.flows[4].route; d.flows[4].via = [[610, 157], [610, 320], [660, 320], [660, 157]]; }],
];
const p3FaultReceipts = new Map();
for (const [type, source, name, code, edit] of p3Faults) {
  const diagram = source ? JSON.parse(fs.readFileSync(source, 'utf8')) : {};
  edit(diagram);
  write(`fixtures/diagrams/${name}.${type}.json`, diagram);
  let receipt;
  try {
    execFileSync(process.execPath, [path.join(UP, `renderers/${type}/render-${type}.mjs`), out(`fixtures/diagrams/${name}.${type}.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; receipt = JSON.parse(String(e.stderr)); }
  if (!receipt) { fs.rmSync(out(`goldens/${name}.html`), { force: true }); throw new Error(`fault ${name}: rendered, expected ${code}`); }
  if (!receipt.diagnostics?.some((x) => x.code === code)) throw new Error(`fault ${name}: expected ${code}`);
  write(`fixtures/diagrams/${name}.${type}.expected.json`, receipt);
  p3FaultReceipts.set(name, receipt);
}
// The two node-below-area rows differ in whether the raised canvas fits (dataflow-compiler.mjs raisedCanvasFits).
const belowFits = (name) => p3FaultReceipts.get(name).diagnostics.find((x) => x.code === 'dataflow/node-below-area').evidence?.requiredViewBoxFitsViewport;
if (belowFits('df-node-below-area') !== false || belowFits('df-node-below-area-raised') !== true) {
  throw new Error(`node-below-area: requiredViewBoxFitsViewport ${belowFits('df-node-below-area')}/${belowFits('df-node-below-area-raised')}, expected false/true`);
}
// #497: the migration offer for wf-v1-semantic-fallback comes from the planning projection, which must drop semanticChecks.
{
  const capacity = p3FaultReceipts.get('wf-v1-semantic-fallback').diagnostics.find((x) => x.code === 'workflow/column-capacity');
  if (!capacity.supportedFixes.includes('migrate this workflow to schema_version 2')) throw new Error('wf-v1-semantic-fallback: no migration offer');
  const { compileWorkflow } = await imp('renderers/workflow/workflow-compiler.mjs');
  const fallbackMg = await imp('renderers/workflow/workflow-migration-geometry.mjs');
  const fallback = JSON.parse(fs.readFileSync(out('fixtures/diagrams/wf-v1-semantic-fallback.workflow.json'), 'utf8'));
  const planned = fallbackMg.planningWorkflow(fallback);
  if (compileWorkflow({ workflow: fallbackMg.intrinsicWorkflow(fallback) }).ok || planned.edges.length === fallback.edges.length
    || 'semanticChecks' in planned || !compileWorkflow({ workflow: planned }).ok) {
    throw new Error('wf-v1-semantic-fallback: the offer no longer comes from a semantic-free planning projection');
  }
}
// TEST-002 failure receipts (survey-test2 "Path table"): the committed t2-*.workflow.json inputs, never rewritten here. Upstream must FAIL
// with the code and the field that names the branch (evidence.invariant, bracketed name in the survey; conflictType; verifiedRepair).
const PIN = 'workflow/explicit-pin-conflict', PRESET = 'workflow/route-preset-conflict', CROSS = 'composition/proper-crossing';
const inv = (code, invariant, extra = {}) => ({ code, test: (e) => e?.invariant === invariant && Object.entries(extra).every(([k, v]) => e[k] === v) });
const t2Faults = [   // [name, target]
  ['t2-lg6', inv(PIN, 'readable route feasibility with authored endpoint sides')],
  ['t2-fb-exhaust', { code: 'workflow/solver-budget-exhausted' }],
  ['t2-labelroute2077', inv(PIN, 'explicit label-route clearance')],
  ['t2-labellabel2036', inv(PIN, 'explicit label-label clearance')],
  ['t2-labellabel2084', inv(PIN, 'explicit label-label clearance')],
  ['t2-route-crossing', inv(PIN, 'explicit route-route crossing')],
  ['t2-route-corridor', inv(PIN, 'explicit route-route corridor clearance')],
  ['t2-labelat-origin', inv(PIN, 'viewBox-origin containment')],
  ['t2-labelat-node', inv(PIN, 'edge-label node clearance')],
  ['t2-labelat-legend', inv(PIN, 'edge-label legend clearance')],
  ['t2-labelat-scene', inv(PIN, 'edge-label lane/phase/group clearance')],
  ['t2-neg-via', inv(PIN, 'viewBox-origin containment')],
  ['t2-neg-channel', inv(PIN, 'viewBox-origin containment')],
  ['t2-fin-wide-1e308', inv(PIN, 'finite route coordinates')],
  ['t2-nonzero', inv(PIN, 'non-zero route segments')],
  ['t2-stub', inv(PIN, '8px endpoint stub clearance')],
  ['t2-channel', inv(PIN, 'channel pin preservation')],
  ['t2-preset2562', inv(PIN, 'route preset compatibility')],
  ['t2-preset2218', inv(PIN, 'route preset compatibility')],
  ['t2-perpendicular', inv(PIN, 'perpendicular endpoint-side direction')],
  ['t2-pin-node', inv(PIN, 'node clearance')],
  ['t2-pin-legend', inv(PIN, 'legend clearance')],
  ['t2-pin-scene-label', inv(PIN, 'lane/phase/group label clearance')],
  ['t2-pin-frame-border', inv(PIN, 'structural-frame border clearance')],
  ['t2-placed-label-label', inv(PRESET, 'placed edge-label clearance', { conflictType: 'label-label' })],
  ['t2-placed-route-label', inv(PRESET, 'placed edge-label clearance', { conflictType: 'route-label' })],
  ['t2-placed-label-route', inv(PRESET, 'placed edge-label clearance', { conflictType: 'label-route' })],
  ['t2-preset-rhythm', inv(PRESET, 'readable segment rhythm')],
  ['t2-xrep', { code: CROSS, test: (e) => e?.verifiedRepair !== undefined }],
  ['t2-prep', { code: CROSS, test: (e) => e?.verifiedRepair?.kind === 'optional-node-placement' }],
];
for (const [name, target] of t2Faults) {
  let receipt;
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/workflow/render-workflow.mjs'), out(`fixtures/diagrams/${name}.workflow.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; receipt = JSON.parse(String(e.stderr)); }
  if (!receipt) { fs.rmSync(out(`goldens/${name}.html`), { force: true }); throw new Error(`t2 fault ${name}: rendered, expected ${target.code}`); }
  if (!receipt.diagnostics?.some((x) => x.code === target.code && (target.test === undefined || target.test(x.evidence)))) {
    throw new Error(`t2 fault ${name}: expected ${target.code} with the named branch; got ${JSON.stringify(receipt.diagnostics?.map((x) => [x.code, x.evidence?.invariant, x.evidence?.conflictType]))}`);
  }
  write(`fixtures/diagrams/${name}.workflow.expected.json`, receipt);
}
// TEST-004 failure receipts (survey-t004): committed t4-*.<type>.json inputs, never rewritten here. The test sees the whole diagnostic
// (arrays compared by JSON.stringify), and the dataflow rows also pin the diagnostic count (49 with the > 80 guard, 40 at the boundary).
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
const t4Faults = [   // [type, name, code, test(diagnostic), receipt.diagnostics.length]
  ['workflow', 't4-interior-turn', PIN, (x) => x.evidence?.invariant === '16px interior turn clearance'],
  ['workflow', 't4-viewbox-origin', PIN, (x) => x.subject?.path === '/meta/viewBox' && same(x.evidence?.contentBounds, [40, -21, 752, 222])],
  ['dataflow', 't4-label-guard', 'layout/constraint', (x) => x.message.includes('Label "N1 文文文" overlaps node "n03"'), 49],
  ['dataflow', 't4-label-guard-80', 'layout/constraint', () => true, 40],
];
for (const [type, name, code, test, count] of t4Faults) {
  let receipt;
  try {
    execFileSync(process.execPath, [path.join(UP, `renderers/${type}/render-${type}.mjs`), out(`fixtures/diagrams/${name}.${type}.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024 });
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; receipt = JSON.parse(String(e.stderr)); }
  if (!receipt) { fs.rmSync(out(`goldens/${name}.html`), { force: true }); throw new Error(`t4 fault ${name}: rendered, expected ${code}`); }
  if (!receipt.diagnostics?.some((x) => x.code === code && test(x))) throw new Error(`t4 fault ${name}: expected ${code} with the named branch`);
  if (count !== undefined && receipt.diagnostics.length !== count) throw new Error(`t4 fault ${name}: ${receipt.diagnostics.length} diagnostics, expected ${count}`);
  write(`fixtures/diagrams/${name}.${type}.expected.json`, receipt);
}
// PERF-003 failure receipts: committed perf3-wide-*.workflow.json inputs (two automatic edges, one very wide node). Upstream's port
// probe walks millions of no-op 12px steps here (1e25 takes seconds); the port skips them and must give the same receipt.
for (const [name, code] of [['perf3-wide-1e20', 'workflow/solver-budget-exhausted'], ['perf3-wide-1e22', 'workflow/solver-budget-exhausted'],
  ['perf3-wide-1e25', 'workflow/solver-budget-exhausted']]) {
  let receipt;
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/workflow/render-workflow.mjs'), out(`fixtures/diagrams/${name}.workflow.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'], timeout: 120_000 });
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; receipt = JSON.parse(String(e.stderr)); }
  if (!receipt) { fs.rmSync(out(`goldens/${name}.html`), { force: true }); throw new Error(`perf3 fault ${name}: rendered, expected ${code}`); }
  if (!receipt.diagnostics?.some((x) => x.code === code)) throw new Error(`perf3 fault ${name}: expected ${code}`);
  write(`fixtures/diagrams/${name}.workflow.expected.json`, receipt);
}
// Phase-4 erd failure receipts: orders.erd.json with one edit each (agy's Node probe, plan review 2026-10-15). Upstream must FAIL with
// every target [code, evidence.reason?] in its receipt or the script throws. entities: 0 customer, 5 payment (tag checkout).
const erdFaults = [   // [name, targets, edit, env]
  ['erd-domain-scattered', [['erd/domain-not-drawn', 'scattered']], (d) => { d.entities[5].row = 1; d.entities[5].col = 3; }],
  ['erd-domain-pos', [['erd/domain-not-drawn', 'no-grid']], (d) => { delete d.entities[5].row; delete d.entities[5].col; d.entities[5].pos = [760, 44]; }],
  ['erd-domain-off-canvas', [['erd/domain-not-drawn', 'off-canvas']], (d) => { d.layout.origin = [5, 44]; }],
  ['erd-domain-band-covers', [['erd/domain-not-drawn', 'band-covers-entity']], (d) => { d.layout.gapY = 16; }],
  ['erd-header-capacity', [['erd/header-text-capacity']], (d) => { d.entities[0].label = 'CUSTOMER_ACCOUNT_DIRECTORY_RECORD_LONG'; }],
  // v3.3.5 sizes a table without an explicit width from its rows, so the capacity check needs an authored width.
  ['erd-attribute-capacity', [['erd/attribute-text-capacity']], (d) => { d.entities[0].width = 200; d.entities[0].attributes[1].name = 'primary_verified_contact_email_address'; }],
  ['erd-marker-capacity', [['layout/marker-capacity']], (d) => {
    d.entities[0].attributes = [{ name: 'id', type: 'bigint', key: 'pk' }];
    for (let i = 0; i < 4; i++) d.relationships.push({ id: 'extra_' + i, from: 'order', to: 'customer', fromCardinality: 'many', toCardinality: 'one' });
  }],
  ['erd-duplicate-entity', [['layout/constraint']], (d) => { d.entities.push({ ...structuredClone(d.entities[0]), row: 2 }); }],
  ['erd-self-loop', [['layout/constraint']], (d) => { d.relationships.push({ from: 'customer', to: 'customer', fromCardinality: 'one', toCardinality: 'many' }); }],
  ['erd-legend-overflow', [['legend/vertical-overflow']], (d) => { d.meta.viewBox = [980, 480]; }],
  // customer is an endpoint of the one labelled relationship (`placed by`). Up to v3.2.0 NaN geometry reached labelPoint and threw a JS
  // TypeError (internal/unclassified); v3.3.5 reports the same classified problems as the unlabelled case below.
  ['erd-unplaced-labelled', [['layout/constraint'], ['erd/domain-not-drawn', 'no-grid'], ['erd/domain-not-drawn', 'off-canvas']], (d) => { delete d.entities[0].row; delete d.entities[0].col; }],
  // Same without labels: no crash, NaN comparisons give the grid problem plus no-grid / off-canvas domains (pinned in full).
  ['erd-unplaced-unlabelled', [['layout/constraint'], ['erd/domain-not-drawn', 'no-grid'], ['erd/domain-not-drawn', 'off-canvas']],
    (d) => { delete d.entities[0].row; delete d.entities[0].col; for (const r of d.relationships) delete r.label; }],
  // orders.crossing-standard's edit under the showcase option (upstream reads ARCHIFY_QUALITY_PROFILE in the gate path).
  ['erd-crossing-showcase', [['composition/proper-crossing']], erdCrossing, { ARCHIFY_QUALITY_PROFILE: 'showcase' }],
  // TEST-003 (survey-test3 §2): validateEr branches. Each starts from cloneWithoutViews, as upstream's tests do.
  ['erd-duplicate-attribute', [['layout/constraint']], (d) => { delete d.meta.views; d.entities[0].attributes.push({ name: 'id', type: 'bigint' }); }],
  ['erd-unknown-source', [['layout/constraint']], (d) => { delete d.meta.views; d.relationships[0].from = 'ghost'; d.relationships[0].id = 'ghost_link'; }],
  ['erd-unknown-target', [['layout/constraint']], (d) => { delete d.meta.views; d.relationships[0].to = 'ghost'; d.relationships[0].id = 'ghost_link'; }],
  ['erd-ref-unknown-entity', [['layout/constraint']], (d) => { delete d.meta.views; d.entities[1].attributes[1].references = 'nobody.id'; }],
  ['erd-ref-unknown-attribute', [['layout/constraint']], (d) => { delete d.meta.views; d.entities[1].attributes[1].references = 'customer.nope'; }],
  ['erd-too-short', [['layout/constraint']], (d) => { delete d.meta.views; d.layout.gapX = 10; }],
  ['erd-entity-overlap', [['layout/constraint'], ['erd/domain-not-drawn']], (d) => {
    delete d.meta.views; const e = d.entities[1]; delete e.row; delete e.col; delete e.tag; e.pos = [60, 100];
  }],
  // The renderer's non-finite-width check is dead upstream (survey-test3 §3); pin the schema gate: JSON.parse gives Infinity for 1e400.
  ['erd-width-infinite', [['schema/type']], (d) => {
    d.entities[0].width = 987654321;
    const text = JSON.stringify(d, null, 2) + '\n', anchor = '"width": 987654321';
    if (text.split(anchor).length !== 2) throw new Error('erd-width-infinite: anchor not unique');
    return text.replace(anchor, '"width": 1e400');
  }],
  // upstream T/erd-rendering.test.mjs:683-697, replacing the whole document (no `cards`, no `views` may survive).
  ['erd-label-over-entity', [['layout/constraint']], (d) => {
    for (const k of Object.keys(d)) delete d[k];
    Object.assign(d, { schema_version: 1, diagram_type: 'erd', meta: { title: 'Label corridor', locale: 'en' }, layout: { mode: 'grid', gapX: 60, gapY: 44 },
      entities: [{ id: 'left', label: 'left', pos: [32, 40], attributes: tpk },
        { id: 'right', label: 'right', pos: [332, 40], attributes: [...tpk, { name: 'left_id', type: 'bigint', key: 'fk', references: 'left.id' }] }],
      relationships: [trel('right_left', 'right', 'left', { label: 'settles by', labelDx: 0 })] });
  }],
];
for (const [name, want, edit, env] of erdFaults) {
  const diagram = orders();
  const raw = edit(diagram);   // an edit may return raw JSON text for inputs JSON.stringify cannot produce
  if (typeof raw === 'string') fs.writeFileSync(out(`fixtures/diagrams/${name}.erd.json`), raw);
  else write(`fixtures/diagrams/${name}.erd.json`, diagram);
  if (name === 'erd-label-over-entity') {   // the written file, not the in-memory doc
    const written = JSON.parse(fs.readFileSync(out(`fixtures/diagrams/${name}.erd.json`), 'utf8'));
    if ('cards' in written || 'views' in written.meta) throw new Error('erd-label-over-entity: cards/views survived');
  }
  let receipt;
  try {
    execFileSync(process.execPath, [path.join(UP, 'renderers/erd/render-erd.mjs'), out(`fixtures/diagrams/${name}.erd.json`), out(`goldens/${name}.html`)],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json', ...env }, stdio: ['ignore', 'pipe', 'pipe'] });
  } catch (e) { if (e.status !== 1 || !e.stderr) throw e; receipt = JSON.parse(String(e.stderr)); }
  if (!receipt) { fs.rmSync(out(`goldens/${name}.html`), { force: true }); throw new Error(`fault ${name}: rendered, expected ${want}`); }
  for (const [code, reason] of want) {
    if (!receipt.diagnostics?.some((x) => x.code === code && (reason === undefined || x.evidence?.reason === reason))) throw new Error(`fault ${name}: expected ${code} ${reason ?? ''}`);
  }
  // internal/unclassified names the absolute input path; make it repo-relative so the fixture is machine-independent.
  for (const x of receipt.diagnostics) if (x.subject?.input === out(`fixtures/diagrams/${name}.erd.json`)) x.subject.input = `tests/fixtures/diagrams/${name}.erd.json`;
  write(`fixtures/diagrams/${name}.erd.expected.json`, receipt);
}
// Erd layout reports (`--layout-json` stdout) for both upstream erd examples and every clean phase-4 input.
fs.mkdirSync(out('fixtures/erd'), { recursive: true });
for (const [name, input] of [['orders', path.join(EX, 'orders.erd.json')], ['subscription-billing', path.join(EX, 'subscription-billing.erd.json')],
  ...erdNames.map((n) => [n, out(`fixtures/diagrams/${n}.erd.json`)])]) {
  const stdout = execFileSync(process.execPath, [path.join(UP, 'renderers/erd/render-erd.mjs'), input, out(`goldens/${name}.layout.html`), '--layout-json'],
    { encoding: 'utf8', env: cleanEnv, stdio: ['ignore', 'pipe', 'pipe'] });
  fs.writeFileSync(out(`fixtures/erd/${name}.layout.json`), stdout);
}
// --- phase 4: repository-location.mjs (pure, imported directly) and the JS URI built-ins it relies on (survey-evidence §1c, §7). ---
// js-uri.json: encodeURIComponent / decodeURIComponent / toLowerCase on one battery; a throw is recorded as null. Lone surrogates
// cannot travel through JSON to System.Text.Json, so those rows carry UTF-16 `units` instead of `s`.
const uriBattery = [
  '', 'plain', ' !"#$%&\'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~', '\u0000\u001f\u007f\u0080',
  "src/(x)!'*~.js", '中文 # router.js', '😀👍🏽', 'é', '\u00e9\u0301', '\u0130', 'İstanbul', 'ß', 'ẞ', '\u01c5', '\u01c4\u01c6', 'ﬀ', 'Ⅷ', 'ＡＢＣ', '𐐀𐐨',
  'ΟΔΟΣ', 'ΟΔΟΣ ΟΔΟΣ', 'Σ', 'AΣ', 'AΣB', '1Σ', 'AΣ.', "AΣ'B", 'AΣ\u0301', 'A\u0301Σ', 'Σ\u0301A', 'ΑΣ1', 'ᾼ', 'Ꭰ', 'ꭰ', '\u212a', 'Å',
  '%41', '%e4%b8%ad', '%E4%B8%AD', '%zz', '%', '%4', '%2F', '%25', '%2e%2e', '%C0%AF', '%E0%80%AF', '%F0%80%80%AF', '%ED%A0%80', '%ED%BF%BF',
  '%F4%90%80%80', '%F4%8F%BF%BF', '%F0%9F%98%80', '%80', '%BF', '%C3', '%C3%28', '%C3%', '%C3%A', '%FF', '%FE', '%F8%88%80%80%80', '%C2%A0',
  'a%20b', '%u0041', '%%41', '%4G', '%EF%BB%BF', '100%', 'x%E4%B8', 'repo%41',
];
const uriSafe = (f, s) => { try { return f(s); } catch { return null; } };
const uriRows = uriBattery.map((s) => ({ s, encode: uriSafe(encodeURIComponent, s), decode: uriSafe(decodeURIComponent, s), lower: s.toLowerCase() }));
if (!uriRows.some((r) => r.decode === null)) throw new Error('js-uri: no throwing decode row');
write('fixtures/js/js-uri.json', {
  rows: uriRows,
  encodeUnits: [[0xd800], [0x61, 0xdc00], [0xdbff, 0x62], [0xd83d, 0xde00, 0xd83d]].map((units) =>
    ({ units, encode: uriSafe(encodeURIComponent, String.fromCharCode(...units)) })),
});

// repository-location.json: parseRepositoryRemote under authored true/false and every provider hint; `pathKind` is identity[2]
// (the C# record carries it). URLs: every spelling in T/repository-evidence.test.mjs:147-482, then the survey §7 WHATWG probes.
const RL = await imp('renderers/shared/repository-location.mjs');
const rlValues = [
  // T/repository-evidence.test.mjs
  'https://github.com/example/evidence-repo', 'not a url at all', 'C:\\Users\\x\\evidence-repo', '/tmp/evidence-repo', './evidence-repo',
  'https://gitee.com/example/evidence-repo', 'https://gitee.com/example/evidence-repo.git/', 'git@gitee.com:example/evidence-repo.git',
  'ssh://git@gitee.com/example/evidence-repo.git', 'https://gitlab.com/example/platform/evidence-repo',
  'https://gitlab.com/example/platform/evidence-repo.git/', 'https://oauth2:not-a-real-token@gitlab.com/example/platform/evidence-repo.git',
  'git@gitlab.com:example/platform/evidence-repo.git', 'ssh://git@gitlab.com/example/platform/evidence-repo', 'git@gitlab.com:Example/Platform/evidence-repo.git',
  'https://git.example.internal/Platform/Services/evidence-repo', 'git@git.example.internal:Platform/Services/evidence-repo.git',
  'https://constructor/Platform/evidence-repo', 'https://__proto__/Platform/evidence-repo', 'http://git.example.internal/Platform/evidence-repo',
  'ssh://git@git.example.internal:2222/Platform/Services/evidence-repo.git', 'git@ssh.example.internal:Platform/Services/evidence-repo.git',
  'http://git.example.internal:3000/Platform/Services/evidence-repo',
  'https://git.internal/Platform/Services/repo.git', 'https://git.internal:443/Platform/Services/repo.git', 'ssh://git@git.internal/Platform/Services/repo',
  'ssh://git@git.internal:22/Platform/Services/repo', 'ssh://git@git.internal:2222/Platform/repo.git', 'git@git.internal:Platform/repo',
  'git@git.internal:/Platform/repo', 'ssh://git@git.internal/Platform/repo', 'http://git.internal:3000/Platform/repo.git',
  'http://user:SYNTHETIC_TOKEN@git.internal:3000/Platform/repo.git', 'https://git.internal/Platform/repo.git',
  'https://user:SYNTHETIC_TOKEN@git.internal/Platform/repo.git', 'git@git.internal:Platform/repo%41', 'ssh://git@git.internal/Platform/repo%41',
  'ssh://git@git.internal/Platform/repoA', 'ssh://git@git.internal/Team/repo', 'git@git.internal:Team/repo', 'git@git.internal:Team/repoA',
  'git@git.internal:Team/repo%41', 'https://git.internal/Team/repo', 'https://other.internal/Team/repo', 'https://git.internal/Team/other',
  'https://git.internal/team/repo', 'http://git.internal/Team/repo', 'https://git.internal:8443/Team/repo', 'ssh://git@git.internal:2222/Team/repo',
  'ssh://git@git.internal:2223/Team/repo', 'https://git.internal:2222/Team/repo', 'git@ssh-alias:Team/repo', 'https://git.internal/scm/Team/repo',
  'https://git.internal/Team/ignored/../repo', 'git@git.internal:Team/repo.git', 'http://git.internal/Team/repo.git', 'http://git.internal/team/repo',
  'https://gitee.com/team/repo', 'https://user:SYNTHETIC_TOKEN@gitee.com/team/repo', 'https://gitee.com/team/repo?token=SYNTHETIC_TOKEN',
  'https://gitee.com/team/repo#SYNTHETIC_TOKEN', 'https://gitee.com/team/%2e%2e/repo', 'https://gitee.com/team%2Frepo', 'file:///tmp/repo',
  'javascript:alert(1)', 'http://user:SYNTHETIC_TOKEN@git.internal/Team/other', 'http://git.internal/Team/repo?token=SYNTHETIC_TOKEN',
  'https://user:SYNTHETIC_TOKEN@git.internal/Team/repo', 'https://github.com/example/evidence-repo.git/', 'git@github.com:example/evidence-repo.git',
  'https://gitee.com/example/evidence-repo.git/',
  // §7 probes: scheme and host case, IDNA, IPv4 shorthand, default and invalid ports, the ssh opaque host, IPv6, trailing dot
  'HTTPS://GitHub.COM/Example/Repo.GIT', 'https://gitee.com/example/Repo.GIT', 'https://gitlab.com/example/Repo.GIT', 'https://bücher.example/team/repo',
  'https://BÜCHER.example/team/repo', 'https://xn--bcher-kva.example/team/repo', 'https://ｇｉｔｈｕｂ.com/example/repo', 'https://github。com/example/repo',
  'https://github%2Ecom/example/repo', 'https://git%20hub.com/x/y', 'https://git%zzhub/x/y', 'https://git%25hub/x/y', 'https://-bücher.example/x/y',
  'https://bücher-.example/x/y', 'https://ab--ü.example/x/y', `https://ü${'a'.repeat(70)}.example/x/y`, 'https://-bucher.example/x/y', 'https://bü-cher.example/x/y', 'https://xn--zz.example/x/y', 'https://a\u200db.example/x/y', 'https://a\u00adb.example/x/y', 'https://%C2%AD/x/y',
  'https://bücher..example/o/r', 'https://xn--bcher-kva..example/o/r',
  'https://127.1/team/repo', 'https://0x7f.1/x/y', 'https://0177.0.0.1/x/y', 'https://1.2.3.4.5/x/y', 'https://256.1.1.1/x/y', 'https://1.2.3.256/x/y',
  'https://4294967295/x/y', 'https://4294967296/x/y', 'https://github.com.1/x/y', 'https://1.2.3.4./x/y', 'https://0x/x/y', 'https://１２７.１/x/y',
  'https://github.com:443/example/repo', 'http://github.com:80/example/repo', 'https://github.com:80/example/repo', 'http://github.com/example/repo',
  'https://github.com:0443/example/repo', 'https://github.com:/example/repo', 'https://github.com:abc/example/repo', 'https://github.com:65535/x/y',
  'https://github.com:65536/x/y', 'https://github.com:99999999999999999999/x/y', 'https://github.com:-1/x/y',
  'ssh://git@github.com:22/example/repo', 'ssh://git@github.com:022/example/repo', 'ssh://git@github.com:/example/repo', 'ssh://git@GitHub.com/example/repo',
  'ssh://git@GitHub.com:22/Example/Repo.git', 'ssh://git@bücher.example/x/y', 'git@bücher.example:x/y', 'git@GitHub.com:Example/Repo.GIT',
  'ssh://git@git%41.internal/x/y', 'ssh://git@a<b/x/y', 'ssh://git@a^b/x/y', 'ssh://git@a|b/x/y', 'ssh://git@[::1]/x/y', 'ssh://git@[::1]:2222/x/y',
  'https://[::1]/team/repo', 'https://[::1]:443/x/y', 'https://[::1]:8443/x/y', 'https://[::FFFF:1.2.3.4]/x/y', 'https://[2001:DB8:0:0:1:0:0:1]/x/y',
  'https://[2001:db8::1:0:0:1]/x/y', 'https://[1:0:0:2:0:0:0:3]/x/y', 'https://[::1%25eth0]/x/y', 'https://[::1/x/y', 'https://[::1]x/x/y', 'https://[:::1]/x/y', 'https://[[::1]]/x/y',
  'https://github.com./example/repo', 'https://gitlab.com./example/repo', 'https://hasOwnProperty/x/y', 'https://toString/x/y',
  // credentials and userinfo shapes
  'https://user:pw@github.com/x/y', 'https://user@github.com/x/y', 'https://:pw@github.com/x/y', 'https://@github.com/x/y', 'https://:@github.com/x/y',
  'https://a@b@github.com/x/y', 'ssh://git:pw@github.com/x/y', 'ssh://git:@github.com/x/y', 'ssh://user@github.com/x/y', 'ssh://github.com/x/y',
  'ssh://GIT@github.com/x/y', 'ssh://%67it@github.com/x/y', 'ssh://a@git@github.com/x/y', 'ssh://git@/x/y', 'https://user@/x/y', 'git@host@x:y/z',
  'git@github.com:/x/y', 'git@github.com:x', 'git@:x/y', 'https://git@github.com/x/y',
  // trimming, path segments and decoding
  '  https://github.com/x/y  ', '\ufeffhttps://github.com/x/y', 'https://github.com/x/y\n', '\u00a0https://github.com/x/y', 'https://github.com/x/y\u3000',
  'https://github.com/', 'https://github.com', 'https://github.com/x/y/', 'https://github.com/x/y//', 'https://github.com/x//y', 'https://github.com/x/./y',
  'https://github.com/x/.git', 'https://github.com/x/..git', 'https://github.com/x/y.git.git', 'https://github.com/x/%2Egit', 'https://gitee.com/x/.git',
  'https://git.internal/x/.git', 'https://git.internal/team/%zz', 'https://git.internal/team%2Frepo', 'https://git.internal/team%5Crepo',
  'https://git.internal/a/b%20c', 'https://git.internal/a/%E2%80%A8', 'https://git.internal/a/b%3Fc', 'https://git.internal/a/b%23c', 'https://git.internal/a/%00',
  'https://git.internal/a/%C0%AF', 'https://git.internal/a/%ED%A0%80', 'https://git.internal/a/%F0%9F%98%80', "https://git.internal/a/b'c(d)!*~",
  'https://git.internal/中文/仓库', 'https://git.internal/%E4%B8%AD%e6%96%87/repo', 'https://git.internal/a/%2e', 'https://git.internal/a/%2E%2E',
  'git@git.internal:a/%2e%2e', 'git@git.internal:a/b%20c', 'git@git.internal:中文/仓库', 'https://github.com/İstanbul/Repo',
  'https://gitlab.com/ΟΔΟΣ/Repo', 'https://github.com/A%CE%A3/x', 'https://git.internal/ΟΔΟΣ/Repo', 'ftp://github.com/x/y', 'HTTP://git.internal/x/y',
  'Ssh://git@git.internal/x/y', 'git@git.internal:x/y.GIT', 'GIT@github.com:x/y',
];
const rlHints = [undefined, 'github', 'gitee', 'gitlab'];
const rlParse = (value, authored, provider) => {
  const r = RL.parseRepositoryRemote(value, { authored, provider });
  return r && { ...r, pathKind: JSON.parse(r.identity)[2] };
};
// Rows the port cannot match (stated deviation, README): kept, flagged, and asserted to differ by the C# test. WHATWG runs UTS #46
// with CheckHyphens and VerifyDnsLength off; IdnMapping always applies both, so a non-ASCII label with a leading or trailing hyphen,
// or longer than 63 octets, parses in Node and is refused (null) by the port.
// IdnMapping.GetAscii also throws on an empty label, which WHATWG accepts: two more deviation rows.
const rlDeviations = new Set(['https://-bücher.example/x/y', 'https://bücher-.example/x/y', `https://ü${'a'.repeat(70)}.example/x/y`,
  'https://bücher..example/o/r', 'https://xn--bcher-kva..example/o/r']);
for (const v of rlDeviations) if (!rlValues.includes(v) || !RL.parseRepositoryRemote(v)) throw new Error(`repository-location: deviation row ${v} is not a parsing row`);
write('fixtures/js/repository-location.json', {
  parse: rlValues.map((value) => ({
    value, ...(rlDeviations.has(value) ? { expectDeviation: true } : {}),
    results: [false, true].flatMap((authored) => rlHints.map((provider) => ({ authored, provider: provider ?? null, result: rlParse(value, authored, provider) }))),
  })),
  redact: [null, '', ...rlValues, 'https://u:p@h/x@y/z', 'HTTPS://u@h/x', 'https://h/x?a#b', 'https://h/x#a\nb', 'https://h/x?\n', 'git@h:x?y',
    'ssh://@h/x', 'ftp://u@h/x', 'https://u@h'].map((value) => ({ value, redacted: RL.redactRepositoryRemote(value) })),
  sourceHref: [
    ['github', 'https://github.com/example/evidence-repo', { path: 'src/router.js', line: 1, endLine: 3 }],
    ['github', 'https://github.com/example/evidence-repo', { path: 'src/store.js', line: 1 }],
    ['github', 'https://github.com/example/evidence-repo', { path: 'src/store.js' }],
    ['github', 'https://github.com/example/evidence-repo', { path: 'src/store.js', line: 2, endLine: 2 }],
    ['github', 'https://github.com/example/evidence-repo', { path: 'src/中文 # router.js', line: 1, endLine: 2 }],
    ['gitee', 'https://gitee.com/example/evidence-repo', { path: 'src/中文 # router.js', line: 1, endLine: 2 }],
    ['gitee', 'https://gitee.com/example/evidence-repo', { path: 'src/router.js', line: 1, endLine: 3 }],
    // v3.3.5: GitHub gets the plain Markdown view too; gitee does not. A directory source links the tree (repository-location.mjs:59).
    ['github', 'https://github.com/example/evidence-repo', { path: 'docs/guide.md', line: 1, endLine: 3 }],
    ['github', 'https://github.com/example/evidence-repo', { path: 'docs/guide.md' }],
    ['gitee', 'https://gitee.com/example/evidence-repo', { path: 'docs/guide.md', line: 1 }],
    ['github', 'https://github.com/example/evidence-repo', { path: 'src/a b', kind: 'directory' }],
    ['github', 'https://github.com/example/evidence-repo', { path: '.', kind: 'directory' }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'docs', kind: 'directory', line: 3 }],
    ['gitee', 'https://gitee.com/example/evidence-repo', { path: '.', kind: 'directory' }],
    ['gitee', 'https://gitee.com/example/evidence-repo', { path: "src/(x)!'*~.js" }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'src/router.js', line: 1, endLine: 3 }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'docs/guide.md', line: 1, endLine: 3 }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'docs/guide.md' }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'docs/GUIDE.Markdown', line: 4 }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'docs/guide.md', line: 5, endLine: 5 }],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo', { path: 'docs/guide.mdx', line: 1 }],
    ['gitlab', 'https://git.example.internal/Platform/Services/evidence-repo', { path: 'src/a b%.js', line: 1, endLine: 3 }],
  ].map(([provider, url, source]) => ({ provider, url, revision: 'f'.repeat(40), source, href: RL.repositorySourceHref(provider, url, 'f'.repeat(40), source) })),
  treeHref: [['github', 'https://github.com/example/evidence-repo'], ['gitee', 'https://gitee.com/example/evidence-repo'],
    ['gitlab', 'https://gitlab.com/example/platform/evidence-repo'], [null, 'git@git.internal:Team/repo']]
    .map(([provider, url]) => ({ provider, url, revision: 'a'.repeat(40), href: RL.repositoryTreeHref(provider, url, 'a'.repeat(40)) })),
});

// --- phase 4: repository evidence (survey-evidence §1b, §5, §6). The repo is built from the checked-in fast-import stream the same way
// the C# EvidenceRepo helper builds it (GIT_* scrubbed, no system/global config). Verification runs in a child node with
// ARCHIFY_DIAGNOSTIC_FORMAT=json: diagnostics.mjs reads it once at import, and this process imported it long ago. Absolute temp roots
// are replaced by <ROOT> in every parsed string value, in both the OS-separator and forward-slash (git) spellings; the C# test does
// the same. scenarios.json carries each input; the outcome is `<name>.payload.json` or `<name>.expected.json` ({ diagnostics }).
const EVIDENCE_HEAD = '77eb757055fa2c17900278114600cfe23c3957d1';   // EvidenceRepo.PinnedHead
const EVIDENCE_TREE = '91bf2de4ad1e381173df42ef3f1909cf540bb7b8';   // HEAD's tree
const EVIDENCE_BASE = 'c5d45c811c63b01d683d5ce709c6121fb1754993';   // branch `base`: an unrelated root that holds src/legacy.js
const EVIDENCE_COMMENTS = 'f0378e6ad075285431c28533334fb7ae0bcb46e0';   // branch `comments` (comment-repo.fi)
const gitEnv = Object.fromEntries(Object.entries(process.env).filter(([k]) => !k.toUpperCase().startsWith('GIT_')));
Object.assign(gitEnv, { GIT_CONFIG_NOSYSTEM: '1', GIT_CONFIG_GLOBAL: process.platform === 'win32' ? 'NUL' : '/dev/null' });
const evidenceTemps = [];
const evidenceTemp = () => { const d = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-evidence-')); evidenceTemps.push(d); return d; };
function evidenceRepo(origin) {
  const root = evidenceTemp();
  const git = (args, input) => execFileSync('git', ['-C', root, ...args], { env: gitEnv, input, encoding: 'utf8', stdio: ['pipe', 'pipe', 'pipe'] }).trim();
  git(['init', '--quiet', '--template=', '--initial-branch=main']);
  git(['fast-import', '--quiet'], fs.readFileSync(out('fixtures/evidence/evidence-repo.fi')));
  if (origin) git(['remote', 'add', 'origin', origin]);
  const head = git(['rev-parse', 'HEAD']);
  if (head !== EVIDENCE_HEAD) throw new Error(`evidence-repo.fi builds ${head}, expected ${EVIDENCE_HEAD}`);
  return root;
}
const GH = { url: 'https://github.com/example/evidence-repo', revision: EVIDENCE_HEAD };
const GH_ORIGIN = 'git@github.com:example/evidence-repo.git';
const GITLAB = { url: 'https://gitlab.com/example/platform/evidence-repo', revision: EVIDENCE_HEAD };
const GITLAB_ORIGIN = 'git@gitlab.com:example/platform/evidence-repo.git';
const ROUTER_STORE = [{ path: 'src/router.js', line: 1, end_line: 3, label: 'Request router' }, { path: 'src/store.js', line: 1 }];   // T/helpers fixture
const webAppIds = ex('web-app.architecture.json').components.slice(0, 2).map(({ id }) => id);
// An architecture doc reduced to what the verifier reads: meta.repository and the first two components' ids (plus sources).
const evArch = (repository, first, second) => ({ meta: repository ? { repository } : {},
  components: [first, second].map((sources, i) => ({ id: webAppIds[i], ...(sources ? { sources } : {}) })) });
const evOne = (collection, id, repository, sources) => ({ meta: { repository }, [collection]: [{ id, sources }] });
// [name, type, origin, root, diagram, expected]: root 'repo' | 'src' | 'empty' | 'missing' | ''; expected 'payload' or the code list.
const evidenceScenarios = [
  ['github-web', 'architecture', GH_ORIGIN, 'repo', evArch(GH, ROUTER_STORE), 'payload'],
  // T/repository-evidence-types.test.mjs:261-302 provider rotation (gitee, gitlab, local-only), on three node collections
  ['gitee-web', 'architecture', 'git@gitee.com:example/evidence-repo.git', 'repo',
    evArch({ url: 'https://gitee.com/example/evidence-repo', provider: 'gitee', revision: EVIDENCE_HEAD }, ROUTER_STORE), 'payload'],
  ['gitlab-nested-web', 'workflow', GITLAB_ORIGIN, 'repo', evOne('nodes', 'user', GITLAB, ROUTER_STORE), 'payload'],
  ['local-only', 'sequence', 'http://git.internal:3000/Platform/evidence-repo', 'repo', evOne('participants', 'user',
    { url: 'http://git.internal:3000/Platform/evidence-repo', link_mode: 'local-only', revision: EVIDENCE_HEAD }, ROUTER_STORE), 'payload'],
  ['cjk-path', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src/中文 # router.js', line: 2 }]), 'payload'],   // T/…:465-482
  ['md-gitlab-plain', 'erd', GITLAB_ORIGIN, 'repo', evOne('entities', 'customer', GITLAB, [{ path: 'docs/readme.md', line: 2 }]), 'payload'],
  ['duplicate-citation', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src/store.js' }, { path: 'src/store.js', line: 1 }]), 'payload'],
  ['repository-required', 'architecture', GH_ORIGIN, 'repo', evArch(null, ROUTER_STORE), ['repository-evidence/repository-required']],
  ['root-required', 'architecture', GH_ORIGIN, '', evArch(GH, ROUTER_STORE), ['repository-evidence/root-required']],
  ['url-invalid-local-path', 'architecture', GH_ORIGIN, 'repo', evArch({ url: 'C:\\Users\\x\\evidence-repo', revision: EVIDENCE_HEAD }, ROUTER_STORE),
    ['repository-evidence/url-invalid']],
  ['provider-invalid', 'architecture', GH_ORIGIN, 'repo', evArch({ ...GH, provider: 'gitlab' }, ROUTER_STORE), ['repository-evidence/provider-invalid']],
  ['links-unsupported', 'architecture', GH_ORIGIN, 'repo', evArch({ url: 'http://git.internal:3000/Platform/evidence-repo', revision: EVIDENCE_HEAD }, ROUTER_STORE),
    ['repository-evidence/links-unsupported']],
  ['root-missing', 'architecture', GH_ORIGIN, 'missing', evArch(GH, ROUTER_STORE), ['repository-evidence/root-unreadable']],
  ['not-a-repo', 'architecture', GH_ORIGIN, 'empty', evArch(GH, ROUTER_STORE), ['repository-evidence/git-command']],
  ['subdirectory-root', 'architecture', GH_ORIGIN, 'src', evArch(GH, ROUTER_STORE), ['repository-evidence/root-not-top-level']],
  ['no-origin', 'architecture', null, 'repo', evArch(GH, ROUTER_STORE), ['repository-evidence/git-command']],
  ['origin-mismatch', 'architecture', 'git@github.com:example/other.git', 'repo', evArch(GH, ROUTER_STORE), ['repository-evidence/origin-mismatch']],
  ['revision-unavailable', 'architecture', GH_ORIGIN, 'repo', evArch({ ...GH, revision: '0'.repeat(40) }, ROUTER_STORE), ['repository-evidence/revision-unavailable']],
  ['missing-then-escape', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src/nope.js' }, { path: '../x' }]),   // T/…:37-49
    ['repository-evidence/file-missing', 'repository-evidence/path-escape']],
  ['two-out-of-range', 'architecture', GH_ORIGIN, 'repo',   // T/…:51-78
    evArch(GH, [{ path: 'src/router.js', line: 1, end_line: 99 }], [{ path: 'src/store.js', line: 1, end_line: 9 }]),
    ['repository-evidence/line-out-of-range', 'repository-evidence/line-out-of-range']],
  ['path-invalid', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src\\router.js' }]), ['repository-evidence/path-invalid']],
  // v3.3.5 accepts a directory as a source; only a line on it is refused (repository-evidence.mjs:376-382; file-missing up to v3.2.0).
  ['directory-path', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src', line: 1 }]), ['repository-evidence/directory-line']],
  ['directory-source', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src' }]), 'payload'],
  // The repository root, the `./` and trailing-slash aliases (:101-105), and GitHub's plain view for a cited Markdown line.
  ['directory-root', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: '.' }, { path: './' }]), 'payload'],
  ['directory-alias', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: './src/' }, { path: './docs/readme.md', line: 2 }]), 'payload'],
  ['directory-alias-escape', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: './/' }, { path: 'src/./router.js' }]),
    ['repository-evidence/path-invalid', 'repository-evidence/path-escape']],
  // A tree object ID is available but is not a commit (:305-311).
  ['revision-not-commit', 'architecture', GH_ORIGIN, 'repo', evArch({ ...GH, revision: EVIDENCE_TREE }, ROUTER_STORE), ['repository-evidence/revision-not-commit']],
  // meta.repository.base_revision (:282-303): a removed node is verified against the merge-base, here the fixture's `base` branch.
  ['base-revision-removed', 'architecture', GH_ORIGIN, 'repo', { meta: { repository: { ...GH, base_revision: EVIDENCE_BASE.toUpperCase() } }, components: [
    { id: webAppIds[0], change: 'removed', sources: [{ path: 'src/legacy.js', line: 1 }, { path: 'src' }] },
    { id: webAppIds[1], sources: ROUTER_STORE }] }, 'payload'],
  ['base-revision-not-removed', 'architecture', GH_ORIGIN, 'repo', { meta: { repository: { ...GH, base_revision: EVIDENCE_BASE } }, components: [
    { id: webAppIds[0], change: 'modified', sources: [{ path: 'src/legacy.js', line: 1 }] }] }, ['repository-evidence/file-missing']],
  ['base-revision-invalid', 'architecture', GH_ORIGIN, 'repo', evArch({ ...GH, base_revision: 'c5d45c8' }, ROUTER_STORE), ['repository-evidence/base-revision-invalid']],
  ['base-revision-unavailable', 'architecture', GH_ORIGIN, 'repo', evArch({ ...GH, base_revision: '0'.repeat(40) }, ROUTER_STORE),
    ['repository-evidence/base-revision-unavailable']],
  ['line-required', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src/router.js', end_line: 2 }]), ['repository-evidence/line-required']],
  ['line-range-invalid', 'architecture', GH_ORIGIN, 'repo', evArch(GH, [{ path: 'src/router.js', line: 3, end_line: 1 }]),
    ['repository-evidence/line-range-invalid']],
  ['source-required', 'architecture', GH_ORIGIN, 'repo', evArch(GH), ['repository-evidence/source-required']],
  // TEST-003 (survey-test3 §4): the per-file fallbacks and object-unavailable, through damaged or partial repos.
  ['object-unavailable-partial', 'architecture', GH_ORIGIN, 'partial', evArch(GH, ROUTER_STORE),
    ['repository-evidence/object-unavailable', 'repository-evidence/object-unavailable']],
  ['object-unavailable-path-only', 'architecture', GH_ORIGIN, 'partial', evArch(GH, [{ path: 'src/router.js' }]), ['repository-evidence/object-unavailable']],
  ['batch-check-fallback', 'architecture', GH_ORIGIN, 'bad-type', evArch(GH, [{ path: 'src/router.js' }, { path: 'src/store.js', line: 9 }]),
    ['repository-evidence/object-unavailable', 'repository-evidence/line-out-of-range']],
  ['content-batch-fallback', 'architecture', GH_ORIGIN, 'truncated', evArch(GH, ROUTER_STORE), ['repository-evidence/file-unreadable']],
  ['content-batch-path-only', 'architecture', GH_ORIGIN, 'truncated', evArch(GH, [{ path: 'src/router.js' }]), 'payload'],
  // PORT-052, v3.5.0: SSH remotes that become web links, edge citations, claims, backtick symbols, comment-only ranges.
  ['ssh-remote-web', 'architecture', GH_ORIGIN, 'repo', evArch({ ...GH, url: GH_ORIGIN }, ROUTER_STORE), 'payload'],
  ['ssh-url-gitlab-web', 'workflow', GITLAB_ORIGIN, 'repo', evOne('nodes', 'user', { ...GITLAB, url: 'ssh://git@gitlab.com/example/platform/evidence-repo.git' }, [{ path: 'src/中文 # router.js', line: 1 }]), 'payload'],
  ['citations', 'architecture', GH_ORIGIN, 'repo', { ...evArch(GH, ROUTER_STORE), connections: [
    { from: webAppIds[0], to: webAppIds[1], label: 'calls `route`', citations: [{ path: 'src/router.js', line: 1 }] },
    { id: 'kept', from: webAppIds[1], to: webAppIds[0], detail: 'Fills the `store`.', citations: [{ path: 'src/store.js', line: 1, label: 'Store' }, { path: 'src' }] }] }, 'payload'],
  ['citations-only', 'architecture', GH_ORIGIN, 'repo', { ...evArch(GH), connections: [{ from: webAppIds[0], to: webAppIds[1], citations: [{ path: 'src/router.js', line: 1 }] }] }, ['repository-evidence/source-required']],
  ['citation-missing', 'architecture', GH_ORIGIN, 'repo', { ...evArch(GH, ROUTER_STORE), connections: [{ id: 'e', from: webAppIds[0], to: webAppIds[1], citations: [{ path: 'src/nope.js' }, { path: 'src/store.js', line: 7 }] }] },
    ['repository-evidence/file-missing', 'repository-evidence/line-out-of-range']],
  ['detail-symbols', 'architecture', GH_ORIGIN, 'repo', { meta: { repository: GH }, components: [
    { id: webAppIds[0], label: 'Router', detail: '`route` returns `input.kind` from `src/router.js`.', sources: ROUTER_STORE }] }, 'payload'],
  ['detail-uncited', 'architecture', GH_ORIGIN, 'repo', { meta: { repository: GH }, components: [
    { id: webAppIds[0], label: 'The `rout` step', detail: '`route` fills `store` and `$gone`.', sources: [{ path: 'src/router.js', line: 1 }] }, { id: webAppIds[1], detail: '`Map`', sources: [{ path: 'src/store.js' }] }] },
    ['repository-evidence/uncited-symbol', 'repository-evidence/uncited-symbol']],
  ['detail-legacy-timeline', 'timeline', GH_ORIGIN, 'repo', { schema_version: 1, ...evOne('events', 'e1', GH, [{ path: 'src/store.js' }]), events: [{ id: 'e1', detail: '`gone`', sources: [{ path: 'src/store.js' }] }] }, 'payload'],
  ['comment-only', 'architecture', GH_ORIGIN, 'comments', evArch({ ...GH, revision: EVIDENCE_COMMENTS }, [{ path: 'src/commented.js', line: 1, end_line: 3 }, { path: 'src/commented.js', line: 2 }], [{ path: 'src/commented.js', line: 1, end_line: 4 }]), 'payload'],
  ['comment-only-then-missing', 'architecture', GH_ORIGIN, 'comments', evArch({ ...GH, revision: EVIDENCE_COMMENTS }, [{ path: 'src/commented.js', line: 1 }, { path: 'src/nope.js' }]), ['repository-evidence/file-missing']],
];
// Per-file fallback roots (TEST-003, survey-test3 §4). fast-import wrote loose objects, so one object file can be damaged in place.
const ROUTER_BLOB = '.git/objects/9e/396e4ede13a17cccc016bf524c97bd8e2efee4';
function damageRouterBlob(repo, damage) {
  const file = path.join(repo, ROUTER_BLOB);
  const inflated = zlib.inflateSync(fs.readFileSync(file));   // "blob 54\0" + 54 content bytes
  fs.chmodSync(file, 0o666);   // git writes loose objects read-only
  fs.writeFileSync(file, damage(inflated));
}
// Header type changed to an unknown one: cat-file --batch-check dies with "invalid object type".
const badTypeRoot = (repo) => damageRouterBlob(repo, (b) => zlib.deflateSync(Buffer.concat([Buffer.from('bogus'), b.subarray(4)])));
// A hand-built zlib stored stream (78 01, final stored block 01 LEN ~LEN) cut after 10 content bytes: the size is readable, the body is not.
const truncatedRoot = (repo) => damageRouterBlob(repo, (b) => Buffer.concat([Buffer.from([0x78, 0x01, 0x01, b.length & 255, b.length >> 8, ~b.length & 255, (~b.length >> 8) & 255]), b]).subarray(0, 2 + 5 + 9 + 10));
// Blobs filtered out of a clone of the repo: every cited object is unavailable (uploadpack.allowFilter must be set on the source).
function partialRoot(repo, origin) {
  const git = (cwd, args) => execFileSync('git', ['-C', cwd, ...args], { env: gitEnv, encoding: 'utf8', stdio: ['pipe', 'pipe', 'pipe'] });
  git(repo, ['config', 'uploadpack.allowFilter', 'true']);
  const clone = evidenceTemp();
  git(clone, ['clone', '--quiet', '--filter=blob:none', '--no-checkout', pathToFileURL(repo).href, clone]);
  git(clone, ['remote', 'set-url', 'origin', origin]);
  return clone;
}
const evidenceJobs = evidenceScenarios.map(([, type, origin, rootKind, diagram]) => {
  const repo = evidenceRepo(origin);
  const empty = rootKind === 'empty' ? evidenceTemp() : null;
  const partial = rootKind === 'partial' ? partialRoot(repo, origin) : null;
  if (rootKind === 'src') fs.mkdirSync(path.join(repo, 'src'));
  if (rootKind === 'bad-type') badTypeRoot(repo);
  if (rootKind === 'truncated') truncatedRoot(repo);
  if (rootKind === 'comments') execFileSync('git', ['-C', repo, 'fast-import', '--quiet'], { env: gitEnv, input: fs.readFileSync(out('fixtures/evidence/comment-repo.fi')) });
  const root = { repo, src: path.join(repo, 'src'), empty, partial, missing: `${repo}-missing`, '': '' }[rootKind] ?? repo;
  return { type, diagram, root, base: partial ?? empty ?? repo };
});
// PORT-052: `warnings` is the v3.5.0 receiver of the comment-only findings; the renderers record them after a clean verification.
const evidenceChild = `
import fs from 'node:fs';
import { pathToFileURL } from 'node:url';
const up = process.argv[1];
const { verifyRepositoryEvidence } = await import(pathToFileURL(up + '/renderers/shared/repository-evidence.mjs').href);
const { withIsolatedDiagnosticRecording } = await import(pathToFileURL(up + '/renderers/shared/diagnostics.mjs').href);
const results = JSON.parse(fs.readFileSync(0, 'utf8')).map(({ type, diagram, root }) => {
  const warnings = [];
  const seen = () => (warnings.length ? { warnings } : {});
  try { return { payload: withIsolatedDiagnosticRecording(() => verifyRepositoryEvidence(type, diagram, root, { warnings })), ...seen() }; }
  catch (e) { if (!e.archifyDiagnostics) throw e; return { diagnostics: e.archifyDiagnostics, ...seen() }; }
});
process.stdout.write(JSON.stringify(results));`;
const evidenceResults = JSON.parse(execFileSync(process.execPath, ['--input-type=module', '-e', evidenceChild, UP],
  { input: JSON.stringify(evidenceJobs), encoding: 'utf8', env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, maxBuffer: 64 * 1024 * 1024 }));
const tokenise = (v, base) => typeof v === 'string' ? v.replaceAll(base, '<ROOT>').replaceAll(base.replaceAll('\\', '/'), '<ROOT>')
  : Array.isArray(v) ? v.map((x) => tokenise(x, base))
  : v && typeof v === 'object' ? Object.fromEntries(Object.entries(v).map(([k, x]) => [k, tokenise(x, base)])) : v;
const allStrings = (v) => typeof v === 'string' ? [v] : v && typeof v === 'object' ? Object.values(v).flatMap(allStrings) : [];
const tmpSpellings = [os.tmpdir(), os.tmpdir().replaceAll('\\', '/')].map((s) => s.toLowerCase());
evidenceScenarios.forEach(([name, , , , , expected], i) => {
  const result = tokenise(evidenceResults[i], evidenceJobs[i].base);
  const got = result.payload ? 'payload' : result.diagnostics.map(({ code }) => code);
  if (JSON.stringify(got) !== JSON.stringify(expected)) throw new Error(`evidence ${name}: expected ${JSON.stringify(expected)}, got ${JSON.stringify(got)}`);
  if (allStrings(result).some((s) => tmpSpellings.some((t) => s.toLowerCase().includes(t)))) throw new Error(`evidence ${name}: an absolute temp path survived tokenisation`);
  if (result.payload) write(`fixtures/evidence/${name}.payload.json`, result.payload);
  else write(`fixtures/evidence/${name}.expected.json`, { diagnostics: result.diagnostics });
  if (Boolean(result.warnings) !== name.startsWith('comment-only')) throw new Error(`evidence ${name}: warnings ${JSON.stringify(result.warnings)}`);
  if (result.warnings) write(`fixtures/evidence/${name}.warnings.json`, result.warnings);
});
write('fixtures/evidence/scenarios.json', evidenceScenarios.map(([name, type, origin, root, diagram]) => ({ name, type, origin, root, diagram })));
// git-absent: github-web again, its child's PATH reduced to node's own directory (C#: a GitRunner pointed at a missing executable).
const noGitEnv = Object.fromEntries(Object.entries(cleanEnv).filter(([k]) => k.toUpperCase() !== 'PATH'));
noGitEnv.PATH = path.dirname(process.execPath);
const [absent] = JSON.parse(execFileSync(process.execPath, ['--input-type=module', '-e', evidenceChild, UP],
  { input: JSON.stringify([evidenceJobs[0]]), encoding: 'utf8', env: { ...noGitEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' } }));
if (absent.diagnostics?.[0]?.evidence?.reason !== 'spawnSync git ENOENT') throw new Error(`evidence git-absent: ${JSON.stringify(absent)}`);
write('fixtures/evidence/git-absent.expected.json', { diagnostics: tokenise(absent.diagnostics, evidenceJobs[0].base) });
// Task 6: per-type evidence goldens. Each type's example from T/repository-evidence-types.test.mjs:19-30 gets meta.repository (github,
// fixture HEAD) and the T/helpers sources on its first node (:83-91), and renders through cli.mjs:85 with ARCHIFY_REPO_ROOT, which is
// how `archify render --repo-root` reaches the renderer (bin/archify.mjs:2394). Inputs `<name>.<type>.json`, goldens `<name>-rendered.html`.
const EVIDENCE_TYPES = [   // [type, collection, example, first], T/repository-evidence-types.test.mjs:19-30
  ['architecture', 'components', 'web-app.architecture.json', 'users'], ['workflow', 'nodes', 'agent-tool-call.workflow.json', 'user'],
  ['sequence', 'participants', 'cache-miss-request.sequence.json', 'user'], ['dataflow', 'nodes', 'product-analytics.dataflow.json', 'web'],
  ['lifecycle', 'states', 'agent-run.lifecycle.json', 'queued'], ['erd', 'entities', 'orders.erd.json', 'customer'],
  ['tree', 'nodes', 'payment-platform.tree.json', 'platform'], ['class', 'types', 'payments.class.json', 'order_service'],
  ['timeline', 'events', 'payment-incident.timeline.json', 'deploy'], ['waterfall', 'spans', 'checkout-request.waterfall.json', 'request'],
];
const withSources = (d, collection, first, sources = ROUTER_STORE) => {
  d.meta.repository = { ...GH };
  const node = d[collection].find((candidate) => candidate.id === first);
  if (!node) throw new Error(`evidence golden: ${collection} has no ${first}`);
  node.sources = structuredClone(sources);
  return d;
};
const evidenceGoldens = EVIDENCE_TYPES.map(([type, collection, example, first]) => [type, `${type}.evidence`, withSources(ex(example), collection, first)]);
// The compact-leading fallback (text-fit.mjs:80-96): a 27-unit label on the first state. At 12px it needs 194.4px, so the state hits
// the 220px cap and keeps 142.4px between the step (35.6) and the source badge (178): the label moves below the decoration rail. Three
// rows then end at 68.5 > height - 2 = 62, and compact leading ends at 60.7 <= 63.5. The probe below proves the branch is taken.
const narrow = withSources(ex('agent-run.lifecycle.json'), 'states', 'queued');
narrow.states[0].label = 'Queued awaiting worker slot';
evidenceGoldens.push(['lifecycle', 'lifecycle.evidence-narrow', narrow]);
// The per-type workflow and lifecycle goldens differ from their plain goldens only in the payload: their first labels fit beside the
// badge. Two more pin the badge's geometry. preferredWidth (render-lifecycle.mjs:80): 'Queued job' needs 72 + 35.6 + 4 + 38 + 4,
// so the state is 154px wide, 140 without the badge. The workflow rail (workflow-compiler.mjs:5413): holiday-planning's 92px `today`
// already puts its label below the rail; with the badge its rows reach compact leading too (probed below).
const widthDoc = withSources(ex('agent-run.lifecycle.json'), 'states', 'queued');
widthDoc.states[0].label = 'Queued job';
evidenceGoldens.push(['lifecycle', 'lifecycle.evidence-width', widthDoc], ['workflow', 'workflow.evidence-shift', withSources(ex('holiday-planning.workflow.json'), 'nodes', 'today')]);
// PORT-026 (C8): a C8 seed with `evidence` (tools/v335-seeds/C8.json) draws a source badge beside a change badge, so it renders
// here, with the fixture repository: v335-<name>.<type>.json, goldens/v335-<name>-rendered.html (Evidence_render_…).
const c8Seeds = JSON.parse(fs.readFileSync(path.join(ROOT, 'tools/v335-seeds/C8.json'), 'utf8'));
const c8Evidence = c8Seeds.filter((seed) => seed.evidence);
const evidenceCollections = Object.fromEntries(EVIDENCE_TYPES.map(([type, collection]) => [type, collection]));
for (const seed of c8Evidence) evidenceGoldens.push([seed.type, `v335-${seed.name}`, withSources(structuredClone(seed.doc), evidenceCollections[seed.type], seed.evidence)]);
// PORT-050 (v3.5.0): one page per type with what every type gained: meta.return, a detail on a node and on a relationship,
// citations on a relationship, the visual presets sketch, pastel, playbook and notebook, and the locales ja and pt-BR; tone on the
// two types that take it.
const V350_RELATIONS = { architecture: 'connections', workflow: 'edges', sequence: 'messages', dataflow: 'flows', lifecycle: 'transitions', erd: 'relationships', class: 'relationships' };
EVIDENCE_TYPES.forEach(([type, collection, example, first], i) => {
  const d = withSources(ex(example), collection, first);
  d.meta.return = i % 2 ? { href: 'https://example.com/docs/overview' } : { href: '../overview.html#services', label: 'Back <all> services' };
  d.meta.visual_preset = ['sketch', 'pastel', 'playbook', 'notebook'][i % 4];
  if (i % 3 < 2) d.meta.locale = ['ja', 'pt-BR'][i % 3];
  if (type !== 'waterfall') d[collection][1].detail = 'Second line below.\n"Quoted" <detail> & more.';
  if (type === 'architecture' || type === 'workflow') d[collection][1].tone = 'rose';
  const relation = d[V350_RELATIONS[type]]?.[0];
  if (relation) { relation.detail = 'Why this relationship exists.'; relation.citations = [{ path: 'src/store.js', line: 1 }]; }
  evidenceGoldens.push([type, 'v350-all', d]);
});
const evidenceRoot = evidenceRepo(GH_ORIGIN);
for (const [type, name, diagram] of evidenceGoldens.map(([type, name, d]) => [type, name === 'v350-all' ? `v350-all-${type}` : name, d])) {
  write(`fixtures/diagrams/${name}.${type}.json`, diagram);
  const golden = out(`goldens/${name}-rendered.html`);
  renderEnv(type, out(`fixtures/diagrams/${name}.${type}.json`), golden, { ARCHIFY_REPO_ROOT: evidenceRoot });
  const html = fs.readFileSync(golden, 'utf8');
  if (!html.includes('<script id="archify-source-evidence-data" type="application/json">{')) throw new Error(`evidence golden ${name}: no payload`);
  if (tmpSpellings.some((t) => html.toLowerCase().includes(t))) throw new Error(`evidence golden ${name}: the temp root leaked into the HTML`);
  if (name.startsWith('v350-all-') && !(/ id="btn-return"[^>]*overview/.test(html) && html.includes(` data-preset="${diagram.meta.visual_preset}">`)
    && (type === 'waterfall' || html.includes(' data-node-detail="')) && (!V350_RELATIONS[type] || (html.includes(' data-edge-detail="') && html.includes('src/store.js'))))) {
    throw new Error(`${name}: a v3.5.0 field is not on the page`);
  }
  writeCheckerReport(golden);
}
for (const seed of c8Evidence) {
  if (!new RegExp(seed.reach).test(fs.readFileSync(out(`goldens/v335-${seed.name}-rendered.html`), 'utf8'))) throw new Error(`v335-${seed.name}: branch not reached (${seed.source})`);
}
// The compact-leading branch of text-fit.mjs that lifecycle.evidence-narrow and workflow.evidence-shift were probed for up to
// v3.3.5 no longer exists: v3.5.0 lays card text out in nodeLabelLayout without it. The two inputs stay as ordinary goldens.
const tfProbeOut = path.join(evidenceTemp(), 'probe.html');
// A workflow fault whose node-overlap fixes are verified by recompiles (acceptsFix) while evidence is present: wf-node-overlap plus
// meta.repository and a source on nodes[0]. Without both and a root, evidence fails first (repository-required / root-required).
const overlapEvidence = withSources(JSON.parse(fs.readFileSync(out('fixtures/diagrams/wf-node-overlap.workflow.json'), 'utf8')), 'nodes', 'today',
  [{ path: 'src/router.js', line: 1 }]);
if (overlapEvidence.nodes[0].id !== 'today') throw new Error('wf-node-overlap: nodes[0] is no longer today');
write('fixtures/diagrams/wf-node-overlap.evidence.workflow.json', overlapEvidence);
let overlapReceipt;
try {
  execFileSync(process.execPath, [path.join(UP, 'renderers/workflow/render-workflow.mjs'), out('fixtures/diagrams/wf-node-overlap.evidence.workflow.json'), tfProbeOut],
    { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json', ARCHIFY_REPO_ROOT: evidenceRoot }, stdio: ['ignore', 'pipe', 'pipe'] });
} catch (e) { if (e.status !== 1 || !e.stderr) throw e; overlapReceipt = tokenise(JSON.parse(String(e.stderr)), evidenceRoot); }
if (!overlapReceipt?.diagnostics?.some((x) => x.code === 'workflow/node-overlap' && x.supportedFixes.some((f) => f.includes('verified free column')))) {
  throw new Error(`wf-node-overlap.evidence: expected workflow/node-overlap with a recompile-verified fix, got ${JSON.stringify(overlapReceipt)}`);
}
if (allStrings(overlapReceipt).some((s) => tmpSpellings.some((t) => s.toLowerCase().includes(t)))) throw new Error('wf-node-overlap.evidence: temp path in receipt');
write('fixtures/diagrams/wf-node-overlap.evidence.workflow.expected.json', overlapReceipt);
for (const d of evidenceTemps) fs.rmSync(d, { recursive: true, force: true });
// --- Intl.Segmenter word granularity (label-capacity.mjs:32-33) on every string a phase-3 label can carry + a battery. `dictionary`
// rows (Han/Kana/Thai/Lao/Khmer/Myanmar) are parity-exempt: C# asserts concatenation and per-grapheme splitting of those runs only. ---
const wordSeg3 = new Intl.Segmenter(undefined, { granularity: 'word' });
const DICT = /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Thai}\p{Script=Lao}\p{Script=Khmer}\p{Script=Myanmar}ーｰ]/u;
const battery = [
  'OrderPlaced', 'identity + consent', 'metrics SQL', 'argv / JSON-RPC', 'value · key · TTL', 'response payload v1',
  'api.example.com', 'GET /v1/users?id=42', 's3://bucket/key.parquet', 'user_id', 'snake_case_name', 'x86_64', 'don\'t', 'it\'s',
  'O\'Reilly', '1,000 rows', '3.5 MB', '1.2.3', '10:30', '2026-10-14', '50%', '$100', 'p95 latency', '2xx/5xx', 'C++ code', '#tag',
  '@user', 'e-mail', 'kebab-case', 'wait—what', 'foo...bar', 'a.b.c', 'U.S.A.', 'a:b', 'result:error', '“quoted”', '"dq"',
  'tab\u0009here', 'two  spaces', ' lead', 'trail ', 'naïve café', 'café au lait', 'Ünïcödé', 'ＡＢＣ ｄｅｆ', '한국어 텍스트', '한국어텍스트처리',
  'ZWJ 👨\u200D👩\u200D👧 family', 'emoji 🇩🇪🇫🇷 flags', '❤\uFE0F love', '😀😀', 'a😀b', '👩\u200D💻 / é result',
  'save / copy result', 'v2 API', 'k8s pod', 'A/B test', 'in→out', 'x×y', 'a&b', 'a|b', '(paren) [br]', 'él.está', 'Δx.Δy',
  'שלום עולם', 'מ"מ', 'צה\'\'ל', 'привет мир', 'a\u00ADb', 'a\u200Bb', '1,000,000', '.5', '5.', 'a1.b2', 'ab12_cd', 'x‿y',
  'ＡＢＣ１２３', '١٢٣ عربي', '#\uFE0F\u20E3 key', 'a\u202Fb', 'a\u00A0b', 'a\u000D\u000Ab', 'a\u000Ab', 'a  \u0009 b',
  'v1.2.3-beta+build', 'user@example.com', 'https://example.com/a_b?c=d#e', 'C#', 'F# and .NET', 'Node.js', '3rd-party', '10x',
  'x10', '1st', 'O’Brien', 'rock ’n’ roll', 'i18n', 'e.g.', 'i.e., this', '50/50', '±5', '~/home', 'a—b', 'a–b', 'αβγ δε',
  'Ελληνικά.κείμενο', 'İstanbul', 'straße', 'ǅemal', 'ﬁle', 'a\u0301\u0302b', '😀\u200D😀', '👍🏽 ok', 'a\u200Db', '·', 'a·b·c',
  'x\'', '\'x', 'x.', 'x..y', '1..2', '1.a', 'a.1', '1\'2', 'a\'1', '1_a', '_x_', '__init__',
  // WB4 and Hangul edges where V8 differs from the measured prototype: Extend/Format clusters after a control or a space ride on it,
  // a space carrying one no longer joins the next space (WB3d is pre-WB4), jamo are ALetter and only syllables form ICU's Hangul run.
  'a\u0009\u0301b', 'a\u0001\u0301b', 'a\u00AD\u0301b', 'x \u0301y', 'x \u00ADy', ' \u0301 ', ' \u00AD ', '\u0301ab', 'x\u0009ﾞz',
  '\u0009\u{1F3FD}a', 'ﾞa', 'ㄱㄱ', 'ㄱa', 'ㄱ가', '가ㄱ', '가\u0301가', '가\u2060가',
];
const wordTexts = new Set(battery);
const strWalk = (v) => { if (typeof v === 'string') wordTexts.add(v); else if (v && typeof v === 'object') for (const x of Object.values(v)) strWalk(x); };
for (const f of fs.readdirSync(EX).filter((f) => /\.(workflow|dataflow)\.json$/.test(f))) strWalk(JSON.parse(fs.readFileSync(path.join(EX, f), 'utf8')));
for (const { input } of p3Rows) strWalk(JSON.parse(fs.readFileSync(path.join(ROOT, input), 'utf8')));
write('fixtures/js/word-breaks.json', [...wordTexts].filter((text) => text.length <= 200).sort()
  .map((text) => ({ text, dictionary: DICT.test(text), words: [...wordSeg3.segment(text)].map((s) => s.segment) })));
// --- dataflow label-capacity.mjs: flowLabelSize on a battery, wrapBlockedFlowLabels on the scenes of T/dataflow-label-capacity.test.mjs.
// `dictionary` marks scenes whose label holds a dictionary script (R1): there the port's per-grapheme breaks may pick another split. ---
const lc = await imp('renderers/dataflow/label-capacity.mjs');
const sizeFlows = [
  [{ label: 'x' }], [{ label: 'save / copy result' }], [{ label: '保存 / 复制结果' }], [{ label: '👩‍💻 / é result' }],
  [{ label: 'clickstream events with a rather long description of the payload' }], [{ label: '' }],
  [{ label: 'save', classification: 'private' }], [{ label: 'x', classification: 'a much longer classification text' }],
  [{ label: '复制结果', classification: '机密' }], [{ label: 'save', classification: '' }],
  [{ label: 'save / copy result' }, ['save / ', 'copy result']], [{ label: '保存 / 复制结果', classification: 'pii' }, ['保存 / ', '复制结果']],
  [{ label: 'a b c' }, ['a', 'b', 'c']], [{ label: 'x', classification: 'restricted' }, ['x']],
];
// fixture() verbatim from T/dataflow-label-capacity.test.mjs:6-20; the scene edits verbatim from :22, :43-48, :52-57.
function lcFixture(text = '保存 / 复制结果') {
  const relation = { id: 'output', label: text };
  const size = lc.flowLabelSize(relation);
  return {
    labels: [{ relation, relationIndex: 0, label: text, ...size, lx: 251, ly: 203,
      x: 251 - size.width / 2, y: 192 }],
    routes: [
      { relationIndex: 0, points: [[201, 213], [301, 213]] },
      { relationIndex: 1, points: [[280, 257], [280, 50]] },
      { relationIndex: 2, points: [[42, 161], [279.5, 161]] },
    ],
    components: [{ x: 89, y: 184, width: 112, height: 58 }, { x: 301, y: 184, width: 118, height: 58 }],
    titles: [], viewBox: [468, 355], placementBottom: 281,
  };
}
const lcScenes = [];
for (const text of ['保存 / 复制结果', 'save / copy result', '👩‍💻 / é result']) lcScenes.push([`blocked: ${text}`, lcFixture(text)]);
lcScenes.push(['valid: save', lcFixture('save')]);
for (const key of ['labelAt', 'labelDx', 'labelDy', 'labelSegment']) {
  const scene = lcFixture(); scene.labels[0].relation[key] = key === 'labelAt' ? [251, 203] : 0;
  lcScenes.push([`pinned: ${key}`, scene]);
}
lcScenes.push(['path in two words', lcFixture('GET /v1/results')]);
const classified = lcFixture(); classified.labels[0].relation.classification = 'private';
Object.assign(classified.labels[0], lc.flowLabelSize(classified.labels[0].relation));
lcScenes.push(['classified', classified]);
const exhausted = lcFixture(); exhausted.components.push({ x: 205, y: 0, width: 92, height: 300 });
lcScenes.push(['exhausted', exhausted]);
const LABEL_KEYS = new Set(['relation', 'relationIndex', 'label', 'x', 'y', 'width', 'height', 'lx', 'ly', 'lines', 'reflow', 'fitCaption']);
const labelJson = (rect) => {
  const extra = Object.keys(rect).filter((k) => !LABEL_KEYS.has(k));
  if (extra.length) throw new Error(`label rect carries unported keys: ${extra}`);
  const { relation, ...rest } = rect;
  return { ...rest, relation };
};
write('fixtures/js/label-capacity.json', {
  flowLabelHeight: lc.FLOW_LABEL_HEIGHT,
  sizes: sizeFlows.map(([flow, lines]) => ({ flow, lines: lines ?? null, size: lines ? lc.flowLabelSize(flow, lines) : lc.flowLabelSize(flow),
    fitted: lc.flowLabelSize(flow, lines, false, true) })),
  captions: ['save / copy result', 'GET /v1/results page', 'a/b/c d', 'one', '/orders, /refunds', 'request (signed)', 'write-behind cache, async']
    .map((label) => ({ label, splits: lc.flowLabelSplits(label, false), balanced: [false, true].map((fit) => lc.balancedCaption({ label }, false, fit) ?? null) })),
  callouts: [['save', undefined], ['save / copy result', 'restricted personal data'], ['a', undefined, 320]].map(([label, classification, wall]) => {
    const relation = { id: 'f', from: 'a', to: 'b', label, ...(classification ? { classification } : {}) };
    const input = { label: { relation, relationIndex: 0, label, ...lc.flowLabelSize(relation), x: 180, y: 84, lx: 200, ly: 95 },
      points: [[100, 100], [300, 100]], obstacles: [{ x: 150, y: 60, width: 100, height: wall ?? 50 }], viewBox: [400, 400], bottom: 320 };
    const result = lc.callOutBlockedFlow([input.label], [{ relation, points: input.points }], input.obstacles, input.viewBox, input.bottom);
    if (!result) return { input, output: null };
    const { lines, detail, leader, x, y, width, height, lx, ly } = result;
    return { input, output: { lines, detail, leader, x, y, width, height, lx, ly } };
  }),
  scenes: lcScenes.map(([name, scene]) => {
    const input = structuredClone(scene);
    const result = lc.wrapBlockedFlowLabels(scene);
    return { name, dictionary: DICT.test(scene.labels[0].label), input: { ...input, labels: input.labels.map(labelJson) },
      output: result.map((rect, i) => ({ same: rect === scene.labels[i], ...labelJson(rect) })) };
  }),
});
// --- dataflow joint-label-routing.mjs: repairLabelRoutes input and output, recorded inside the real compile. taggedImport rewrites
// the call site (dataflow-labels.mjs since the v3.3.x split) in a `?joint-capture` instance of the compiler to route the call
// through globalThis.__jlr. Relations serialise as {id, from, to, pins}; sideFor becomes a relationIndex -> sides table.
// `same` flags record identity (R9): the compiler adopts a proposal only when `labels !== resolvedLabelRects`. ---
const [{ compileDataflow: compileDataflowJoint }] = await taggedImport('joint-capture', ['renderers/dataflow/dataflow-compiler.mjs'], {
  'dataflow-labels.mjs': [['const proposal = repairLabelRoutes({', 'const proposal = globalThis.__jlr(repairLabelRoutes, {']],
});
// PIN_KEYS (manifest block above) is joint-label-routing.mjs:16-18's `pinned` key set plus `via` and `route`.
const relationJson = (flow) => ({ id: flow.id, from: flow.from, to: flow.to, label: flow.label, classification: flow.classification,
  pins: Object.fromEntries(PIN_KEYS.filter((k) => flow[k] !== undefined).map((k) => [k, flow[k]])) });
const jointLabel = (rect) => ({ ...labelJson(rect), relation: relationJson(rect.relation) });
const jointRows = [];
const c7SeedInputs = new Set([...c7Seeds, ...c8Seeds].map((seed) => `v335-${seed.name}.${seed.type}.json`));   // PORT-025/026: written by the C7 and C8 loops below, replayed there
for (const f of fs.readdirSync(out('fixtures/diagrams')).filter((f) => /\.dataflow\.json$/.test(f) && !f.includes('.evidence') && !f.startsWith('t4-') && !c7SeedInputs.has(f)).sort()) {   // evidence inputs: Task 6 goldens, not repair scenes; t4-*: TEST-004 end-to-end receipts (80+ labels would add 6k lines of scene)
  const d = JSON.parse(fs.readFileSync(out(`fixtures/diagrams/${f}`), 'utf8'));
  const calls = [];
  globalThis.__jlr = (fn, args) => {
    const sides = Object.fromEntries(args.routes.map((r) => [r.relationIndex, args.sideFor(r.relation)]));
    const input = JSON.parse(JSON.stringify({
      labels: args.labels.map(jointLabel),
      routes: args.routes.map((r) => ({ relationIndex: r.relationIndex, relation: relationJson(r.relation), points: r.points })),
      nodes: args.nodes.map(({ id, stage, x, y, width, height }) => ({ id, stage, x, y, width, height })),
      titles: args.titles.map(({ x, y, width, height }) => ({ x, y, width, height })),
      frames: args.frames.map(({ id, label, kind, x, y, width, height, radius }) => ({ id, label, kind, x, y, width, height, radius })),
      viewBox: args.viewBox, placementBottom: args.placementBottom, sides,
    }));
    if (args.maximumSearches !== undefined || args.metrics !== undefined) throw new Error('compiler now passes maximumSearches/metrics');
    const metrics = {};
    const result = fn({ ...args, metrics });
    calls.push({ input, output: {
      labelsSame: result.labels === args.labels, routesSame: result.routes === args.routes, metrics,
      labels: result.labels.map((rect, i) => ({ same: rect === args.labels[i], ...jointLabel(rect) })),
      routes: result.routes.map((r, i) => ({ same: r === args.routes[i], relationIndex: r.relationIndex, points: r.points })),
    } });
    return result;
  };
  try { compileDataflowJoint({ dataflow: d, sourceEvidence: null, qualityProfile: d.meta?.quality_profile }); } catch { /* failure fixtures */ }
  // The v3.5.0 seeds make many calls that change nothing (3 MB of scenes); their pages are goldens already, so only calls that repair stay.
  for (const [i, call] of calls.entries()) if (!f.startsWith('v350-') || !call.output.labelsSame || !call.output.routesSame) jointRows.push({ name: `${f.replace(/\.dataflow\.json$/, '')}#${i}`, ...call });
}
delete globalThis.__jlr;
for (const name of ['first-draft.joint-label-routing#0', 'first-draft.rejected-grid-recovery#0']) {
  if (jointRows.find((r) => r.name === name)?.output.labelsSame !== false) throw new Error(`repairLabelRoutes: ${name} no longer changes a label`);
}
write('fixtures/js/joint-label-routing.json', jointRows);
// --- dataflow row placement at v3.5.0 (stage-rows, through-lanes, incoming-fans, row-bypasses compactColumn, ordered-lanes): the
// functions whose input is a document, on the two dataflow examples and on those of 4000 random small grids that add a feature
// (at most four grids each; `features` below). A scene's `prior` for
// orderedGrids takes the inverted adjacent pairs as its crossings. `rows` are node rows in order, `row+yOffset` where one is set. ---
{
  const [sr, tl, fansMod, rb, ol, dt, dl] = await Promise.all(['stage-rows', 'through-lanes', 'incoming-fans', 'row-bypasses', 'ordered-lanes', 'dataflow-tracks', 'dataflow-layout']
    .map((name) => imp(`renderers/dataflow/${name}.mjs`)));
  let state = 20270101;
  const rnd = (n) => { state = (Math.imul(state, 1103515245) + 12345) >>> 0; return (state >>> 8) % n; };
  const words = ['save', 'load', 'events', 'sync rows', 'batch export', 'read/write', ''];
  const leafDocs = ['product-analytics', 'event-stream'].map((name) => JSON.parse(fs.readFileSync(path.join(EX, `${name}.dataflow.json`), 'utf8')));
  for (let n = 0; n < 4000; n++) {
    const stages = n % 7 === 0 ? 5 : n % 11 === 0 ? 3 : 2 + rnd(4);
    const nodes = [];
    for (let stage = 0; stage < stages; stage++) for (let i = 1 + rnd(2 + (n % 3)); i > 0; i--) nodes.push({ id: `${String.fromCharCode(97 + rnd(26))}${nodes.length}`, stage });
    const flows = [];
    const add = (a, b) => {
      if (a === b || flows.some((f) => f.from === a.id && f.to === b.id)) return;
      flows.push({ from: a.id, to: b.id, label: words[rnd(words.length)], ...(rnd(5) ? {} : { variant: 'emphasis' }) });
    };
    if (n % 7 === 0) {   // T/dataflow-first-draft-crossing.test.mjs:823 less a few flows: a fork returning past its own incoming join
      nodes.splice(0, nodes.length, ...[['a', 'b'], ['c', 'd'], ['join', 'side'], ['item', 'fork', 'log', 'save'], ['x', 'y', 'z']]
        .flatMap((ids, stage) => ids.map((id) => ({ id, stage }))));
      const byName = (id) => nodes.find((node) => node.id === id);
      for (const edge of ['a c', 'b d', 'c join', 'd join', 'join fork', 'fork y', 'c item', 'item x', 'join log', 'log z', 'log y', 'b y', 'fork side',
        'a side', 'side save', 'save x', 'c log', 'd log']) if (rnd(16)) add(...edge.split(' ').map(byName));
    } else if (n % 11 === 0) {   // a three-way vertical fork under two passing flows
      nodes.splice(0, nodes.length, ...[0, 0, 1, 1, 1, 1, 2, 2, rnd(3)].map((stage, i) => ({ id: `${String.fromCharCode(97 + rnd(26))}${i}`, stage })));
      const [a, b, hub, x, y, z, c, d] = nodes;
      for (const [p, q] of [[hub, x], [hub, y], [hub, z], [a, c], [b, d], [a, hub]]) add(p, q);
      for (let i = rnd(5); i > 0; i--) {
        const p = nodes[rnd(nodes.length)], q = nodes[rnd(nodes.length)];
        if (p.stage < q.stage) add(p, q);
      }
    } else if (n % 5 === 0) {   // chains of complete splits and joins
      const width = nodes.map((node) => nodes.filter((other) => other.stage === node.stage).length);
      const kept = nodes.filter((node, i) => node.stage % 2 === 0 || width[i] === 1 || nodes.findIndex((other) => other.stage === node.stage) === i);
      nodes.splice(0, nodes.length, ...kept);
      for (const a of nodes) for (const b of nodes) if (b.stage === a.stage + 1) add(a, b);
    } else {
      const many = Math.max(2, nodes.length - 2 + rnd(nodes.length));
      for (let i = 0; i < many; i++) {
        const a = nodes[rnd(nodes.length)], b = nodes[rnd(nodes.length)];
        if (rnd(12) && a.stage > b.stage) add(b, a); else add(a, b);
        if (!rnd(n % 2 ? 4 : 12)) add(b, a);
      }
    }
    leafDocs.push({ stages: Array.from({ length: stages }, (_, i) => ({ label: `S${i}` })), nodes: nodes.map((node) => ({ ...node, label: `Node ${node.id}` })), flows });
  }
  const stageDelta = ({ nodes, flows }, i) => nodes.find((node) => node.id === flows[i].to).stage - nodes.find((node) => node.id === flows[i].from).stage;
  const at = (rows) => rows?.map(({ row, yOffset }) => (yOffset === undefined ? row : `${row}+${yOffset}`)) ?? null;
  const leaf = (doc) => {
    const { nodes, stages, flows } = doc;
    const bare = nodes.map(({ row, ...node }) => node);
    const geometry = dl.measureDataflow({ ...doc, nodes: bare }, 'showcase');
    const assign = (compareStages) => sr.assignStageRows(bare, flows, { canReorder: true, compareStages, measureNode: geometry.measureNode, areaTop: dl.diagramAreaTop, areaBottom: Infinity });
    const of = (flow) => flows.indexOf(flow);
    const sides = (channels) => (channels ? [...channels].map(([flow, s]) => [of(flow), s.fromSide, s.toSide]) : null);
    const plan = assign(true), rows = plan.ordered ?? plan.baseline;
    const scene = { ...doc, nodes: rows };
    const row = new Map(rows.map((node) => [node.id, node.row])), stage = new Map(rows.map((node) => [node.id, node.stage]));
    const crossedFlows = new Map();
    let crossings = 0;
    for (const [i, a] of flows.entries()) for (const b of flows.slice(0, i)) {
      const s = stage.get(a.from);
      if (stage.get(b.from) !== s || stage.get(a.to) !== s + 1 || stage.get(b.to) !== s + 1
        || (row.get(a.from) - row.get(b.from)) * (row.get(a.to) - row.get(b.to)) >= 0) continue;
      crossings++;
      for (const [x, y] of [[a, b], [b, a]]) crossedFlows.set(x, [...(crossedFlows.get(x) ?? []), y]);
    }
    const boxes = new Map(rows.map((node) => [node.id, geometry.measureNode(node)]));
    const grids = [...ol.orderedGrids(scene, geometry.measureNode, { boxes, crossings, crossedFlows, roundedDiagonals: [] })].map((grid) => ({
      rows: at(grid.rows),
      lanes: grid.lanes ? [...grid.lanes].map(([flow, { fromSide, toSide, y, source, target, reach, wrap, flank, approach }]) =>
        [of(flow), fromSide, toSide, ...[y, source, target, reach, wrap, flank].map((v) => (v === undefined ? '-' : String(v))), Boolean(approach)]) : null,
      over: of(grid.over), outlet: of(grid.outlet), crossover: of(grid.crossover), compact: Boolean(grid.compact),
      outside: grid.outside ? [of(grid.outside.flow), grid.outside.side] : null,
    }));
    const column = rb.compactColumn(rows, scene, () => plan.distribute?.());
    const turn = dt.diagonalExchange(scene);
    const fanBoxes = new Map(rows.map((node) => [node.id, geometry.measureNode(node)]));
    const fanSides = fansMod.centerFanStages(fanBoxes, flows);
    return {
      doc: { stages, nodes: bare.map(({ id, stage, label, sublabel, tag, brand, yOffset, width, height }) => ({ id, stage, label, sublabel, tag, brand, yOffset, width, height })),
        flows: flows.map(({ from, to, label, variant }) => ({ from, to, label, variant })) },
      baseline: at(plan.baseline), ordered: at(plan.ordered), unshifted: at(plan.unshifted), distribute: at(plan.distribute?.()), alternative: at(plan.alternative?.()),
      local: at(assign(false).ordered),
      through: [false, true].map((reserve) => [...tl.throughLaneOrders(rows, scene, { reserve })].map(at)),
      bridge: at(fansMod.bridgeRows({ ...doc, nodes: bare })),
      fans: [3, 4].map((minimum) => fansMod.incomingFans(rows, flows, minimum)?.map((fan) => [fan.stage, fan.direction, fan.branches.map(of)]) ?? null),
      fanSides: sides(fanSides), fanCentres: fanSides ? [...fanBoxes.values()].map(({ y, cy }) => [y, cy]) : null,
      column: column ? { rows: at(column.rows), pairs: [...column.routing.verticalPairs].map(([a, b]) => [of(a), of(b)]), order: [...flows].sort(column.routing.compareTies).map(of) } : null,
      turn: turn ? [of(turn.out), of(turn.back), turn.hubSide, turn.peerSide, turn.reverse, turn.parallel] : null,
      crossings, grids,
    };
  };
  const counts = new Map(), leafRows = [];
  for (const [i, doc] of leafDocs.entries()) {
    const r = leaf(doc);
    const features = [
      ...['ordered', 'unshifted', 'alternative', 'local', 'bridge', 'fanSides', 'column'].filter((key) => r[key]),
      ...(r.ordered && JSON.stringify(r.distribute) !== JSON.stringify(r.ordered) ? ['distribute'] : []),
      ...(r.turn ? [`turn ${r.turn.slice(4)}`] : []), ...r.through.flatMap((orders, reserve) => (orders.length ? [`through${reserve}`] : [])),
      ...r.fans.flatMap((fans, k) => (fans ?? []).map((fan) => `fan${k}/${fan[1]}`)), ...(r.grids.length > 1 ? ['grids'] : []),
      ...r.grids.flatMap((grid) => [...['lanes', 'outlet', 'compact'].filter((key) => grid[key] && grid[key] !== -1),
        ...(grid.outside ? [`outside ${grid.outside[1]}`] : []),
        ...(grid.over < 0 ? [] : [`over ${grid.crossover >= 0} ${stageDelta(doc, grid.over)}`]),
        ...(grid.lanes ?? []).map((lane) => `lane ${lane[1]} ${lane[2]} ${lane.slice(3).map((v) => (v === '-' || v === false ? 0 : 1)).join('')}`)]),
    ];
    if (i > 1 && !features.some((feature) => (counts.get(feature) ?? 0) < 4)) continue;
    for (const feature of new Set(features)) counts.set(feature, (counts.get(feature) ?? 0) + 1);
    leafRows.push(r);
  }
  for (const feature of ['unshifted', 'column', 'bridge', 'fanSides', 'through1']) if (!counts.has(feature)) throw new Error(`dataflow-leaves: no grid with ${feature}`);
  write('fixtures/js/dataflow-leaves.json', leafRows);
}
// --- workflow model (Task 6): the module-level clusters A-D, since the v3.3.x split in workflow-layout.mjs and
// workflow-validation.mjs, through a `?wm` instance (taggedImport) that also exports layout's two private functions; MG and PR
// imported directly. canonicalReadableWorkflow runs before createReadableLayout on every row: it fills the automaticNodeWidths WeakMap.
// v3.2.0's workflowNodeTextProblems is now the `problems` of measureWorkflowNodeText.
// Rows: every manifest workflow input (deduplicated by file), three fault inputs (unknown lane → NaN geometry, semantic codes) and
// crafted edits of holiday-planning / incident-response, embedded as `document` (no new input files). ---
const [wmLayout, wmValidation] = await taggedImport('wm', ['renderers/workflow/workflow-layout.mjs', 'renderers/workflow/workflow-validation.mjs'], {
  'workflow-layout.mjs': [
    ['\nfunction usesIndependentLaneMeasurement(workflow) {\n', '\nexport function usesIndependentLaneMeasurement(workflow) {\n'],
    ['\nfunction authoredNodeWidth(node) {\n', '\nexport function authoredNodeWidth(node) {\n'],
  ],
});
const wm = { ...wmLayout, semanticContractDiagnostics: wmValidation.semanticContractDiagnostics };
const mg = await imp('renderers/workflow/workflow-migration-geometry.mjs');
const { proposeWorkflowPlacement } = await imp('renderers/workflow/workflow-placement-repair.mjs');
const { registerLocale } = await imp('renderers/shared/i18n.mjs');
const holiday = () => ex('holiday-planning.workflow.json');
const wmCrafted = [
  // compareWorkflowEdges ties on id/from/to/label/route: three id-less today→mid_autumn edges (one with id '') ordered by stableValueKey.
  ['crafted.edge-tiebreak', (() => { const d = holiday(); d.edges.push({ from: 'today', to: 'mid_autumn', variant: 'dashed', width: 2 },
    { width: 1.5, from: 'today', to: 'mid_autumn', variant: 'dashed' }, { id: '', from: 'today', to: 'mid_autumn' }); return d; })()],
  // yOffset stack in makeup:3 (independent lane measurement), a single-column group and phase, a phase range.
  ['crafted.stack-groups', (() => { const d = holiday(); d.nodes[4].yOffset = -30;
    d.nodes.push({ id: 'makeup_extra', lane: 'makeup', col: 3, type: 'security', label: '补班二', tag: 'x', yOffset: 40 });
    d.groups = [{ id: 'g1', label: 'A very long group label that spans', lane: 'makeup', fromCol: 3, toCol: 3 }];
    d.phases = [{ id: 'p1', label: 'Single column phase with a long label', fromCol: 2, toCol: 2 }, { id: 'p0', label: 'Range', fromCol: 0, toCol: 1 }];
    return d; })()],
  // fromSide top on a col-0 node (lane-header shift), a same-lane label over the channel budget, a labeled direct edge under it.
  ['crafted.top-side-labels', (() => { const d = holiday(); d.edges[0].fromSide = 'top';
    d.edges[1].label = 'a long direct label that exceeds the automatic channel detour budget by far';
    d.edges[2].label = 'medium length label'; return d; })()],
  // Two-decimal authored widths (the sizing loop's verifiedReducedWidths output shape): measured cx = colXs[col] differs from
  // x + width / 2 for at least one node (checked below), which pins the stored Box.Cx (R2).
  ['crafted.fractional-widths', (() => { const d = holiday();
    for (const [i, width] of [156.48, 124.32, 150.57, 198.61, 164.6].entries()) d.nodes[i].width = width; return d; })()],
  ['crafted.semantic', (() => { const d = holiday(); d.semanticChecks = { allowedRoots: [], allowedTerminals: ['year_end'],
    requiredEdges: [{ from: 'today', to: 'year_end' }], requiredPaths: [{ from: 'today', to: 'makeup_work' }, { from: 'makeup_work', to: 'today' }] };
    return d; })()],
  // proposeWorkflowPlacement: a return cycle (makeup_work→mid_autumn), a same-lane cyclic branch (retry) and three unconnected
  // mixed-case ids sharing makeup:1, ordered by localeCompare.
  ['crafted.placement', (() => { const d = holiday();
    d.nodes.push({ id: 'retry', lane: 'calendar', col: 2, type: 'backend', label: 'Retry' },
      ...['beta', 'alpha', 'Alpha'].map((id) => ({ id, lane: 'makeup', col: 0, type: 'external', label: id })));
    d.edges.push({ id: 'makeup_return', from: 'makeup_work', to: 'mid_autumn' }, { id: 'to_retry', from: 'national_day', to: 'retry' },
      { id: 'retry_back', from: 'retry', to: 'mid_autumn' }); return d; })()],
  // v1 migration: a straight labeled edge, a kept edge whose labelAt is mapped and whose label planning drops. Planning drops
  // the routed edges, so its projection loses the semanticChecks naming the kept alert→triage edge (#497).
  ['crafted.migration', (() => { const d = ex('incident-response.workflow.json');
    Object.assign(d.edges[6], { route: 'straight', label: 'declare it', width: 2, role: 'branch' });
    d.edges.push({ from: 'alert', to: 'triage', label: 'skip', labelAt: [150.5, 60], width: 1.6 });
    d.semanticChecks = { requiredEdges: [{ from: 'alert', to: 'triage' }] }; return d; })()],
  // T/workflow-migration-semantics.test.mjs "planning keeps semantic contracts when it retains every authored edge".
  ['crafted.migration-kept', (() => { const d = migrationSemanticsDocument({ requiredEdges: [{ from: 'a', to: 'b' }],
    requiredPaths: [{ from: 'a', to: 'b' }], allowedRoots: ['a', 'c', 'obstacle'], allowedTerminals: ['b', 'd', 'obstacle'] });
    d.edges[0] = { id: 'pin-edge', from: 'a', to: 'b', label: 'p', route: 'auto' }; return d; })()],
];
const wmRows = [];
const seenInputs = new Set();
for (const { name, input } of p3Rows.filter((r) => r.type === 'workflow')) {
  if (seenInputs.has(input)) continue;
  seenInputs.add(input);
  wmRows.push({ name, input });
}
for (const name of ['wf-unknown-node-lane', 'wf-semantic-reference', 'wf-required-edge', 'wf-v1-semantic-fallback']) wmRows.push({ name, input: `tests/fixtures/diagrams/${name}.workflow.json` });
for (const [name, document] of wmCrafted) wmRows.push({ name, document: JSON.parse(JSON.stringify(document)) });
const wmDoc = (row) => (row.document ? structuredClone(row.document) : JSON.parse(fs.readFileSync(path.join(ROOT, row.input), 'utf8')));
const WM_FEEDBACK = { rankGapMinimums: { '1:3': 260.5, '0:1': 150.25, '2:3': 133 }, rankGapContributors: { '1:3': ['rank 1→3 route clearance', 'edge x route'] },
  laneGapMin: 31.2, laneGapContributors: ['edge y lane-gap route clearance'] };
const layoutJson = (layout) => ({ ...layout, ...(layout.channelLabelEdgeKeys ? { channelLabelEdgeKeys: [...layout.channelLabelEdgeKeys] } : {}) });
function measuredJson(doc) {
  registerLocale(doc.meta?.locale, doc.meta?.translations);   // as the loader does before any renderer runs
  const layout = doc.schema_version === 2 ? wm.createReadableLayout(doc, {}) : wm.createLegacyLayout();
  const legend = wm.resolveWorkflowLegendFootprint(doc, layout, wm.workflowChangeReview(doc));   // workflow-compiler.mjs:331-337
  const lanes = wm.createWorkflowLaneGeometry(doc, layout, legend.legendExtraHeight, legend.minimumCanvasWidth);
  const { nodes, nodeTextFit } = wm.measureWorkflowNodes(doc, layout, lanes);
  return {
    // v3.3.5 no longer returns presentLegendKinds or packedLegendFootprint; the fixture lost `present` and `rows`.
    legend: { entries: legend.workflowLegendEntries.map((e) => [e.kind, e.label]),
      packingWidth: legend.legendPackingWidth, extraHeight: legend.legendExtraHeight,
      minimumCanvasWidth: legend.minimumCanvasWidth },
    autoHeight: lanes.autoHeight, initialViewBox: lanes.initialViewBox, laneTops: doc.lanes.map((l) => lanes.laneTop(l.id)),
    laneHeights: doc.lanes.map((_, i) => lanes.laneHeight(i)), lastLaneBottom: lanes.lastLaneBottom(), legendY: lanes.legendY(),
    nodes: [...nodes.values()].map((n) => ({ id: n.id, x: n.x, y: n.y, width: n.width, height: n.height, cx: n.cx, cy: n.cy,
      context: lanes.nodeContext(n), problems: wm.measureWorkflowNodeText(n, nodeTextFit).problems })),
  };
}
const wmModel = wmRows.map((row) => {
  const doc = wmDoc(row);
  const c = wm.canonicalReadableWorkflow(doc);
  const steps = wm.createWorkflowStepIndexes(c);
  return { ...row,
    canonical: { lanes: c.lanes.map((l) => l.id), nodes: c.nodes.map((n) => n.id), edges: c.edges.map((e) => wm.stableValueKey(e)),
      phases: c.phases?.map((p) => p.id) ?? null, groups: c.groups?.map((g) => g.id) ?? null,
      widths: c.nodes.map((n) => wm.authoredNodeWidth(n)), automatic: c.nodes.map((n) => wm.automaticNodeWidth(n)),
      absolutePins: wm.hasAbsoluteWorkflowPins(c), verticalStack: wm.hasVerticalStack(c), independent: wm.usesIndependentLaneMeasurement(c),
      preserves: mg.preservesWorkflowAbsoluteGeometry(c) },
    semantic: wm.semanticContractDiagnostics(c).map((d) => [d.code, d.subject.path]),
    layout: { none: layoutJson(wm.createReadableLayout(c)), feedback: layoutJson(wm.createReadableLayout(c, WM_FEEDBACK)) },
    measured: measuredJson(c),
    steps: { edges: c.edges.map((e) => steps.edgeSteps.get(e)), nodes: c.nodes.map((n) => steps.nodeStep(n)) },
  };
});
if (!wmModel.find((r) => r.name === 'crafted.fractional-widths').measured.nodes.some((n) => n.x + n.width / 2 !== n.cx)) {
  throw new Error('crafted.fractional-widths: every x + width / 2 equals cx; the stored-cx row pins nothing');
}
// widthOverrides (sizing loop input, :712): the larger of the automatic width and the override wins; 0 deletes the entry.
const overridden = wm.canonicalReadableWorkflow(holiday(), new Map([['today', 150], ['mid_autumn', 40], ['year_end', 0]]));
const WM_LEGACY = [88, 220, 300, 430, 500, 625];
const mapperColumns = [[94, 214, 334, 454, 574, 694], [94.1, 247.2, 367.2, 487.25, 607.3333, 727.0000005]];
const mapperXs = [-40, 0, 87.9999999, 88, 100, 154.3, 219.9999995, 220, 260, 299.5, 300, 365.123456789, 430, 465.4444444, 500, 562.5, 625,
  625.0000001, 700, 1234.5678915, 0.0000004, 333.3333335];
const mapperRow = (oldColumns, newColumns, xs) => {
  try {
    const map = mg.createHorizontalRankMapper(oldColumns, newColumns);
    return { oldColumns, newColumns, xs, outputs: xs.map((x) => { try { return map(x); } catch (e) { return { error: e.message }; } }) };
  } catch (e) { return { oldColumns, newColumns, error: e.message }; }
};
const mgDocs = wmRows.filter((row) => wmDoc(row).schema_version === 1).map((row) => {
  const doc = wmDoc(row);
  const intrinsic = mg.intrinsicWorkflow(doc);
  const planning = mg.planningWorkflow(doc);
  const columns = wm.createReadableLayout({ ...doc, schema_version: 2 }).colXs;
  const mapped = mg.createMappedWorkflowCandidate(doc, WM_LEGACY, columns);
  return { name: row.name, preserves: mg.preservesWorkflowAbsoluteGeometry(doc),
    intrinsic, intrinsicPolicy: mg.preservesWorkflowAbsoluteGeometry(intrinsic), planning, planningPolicy: mg.preservesWorkflowAbsoluteGeometry(planning),
    columns, changedCoordinates: mapped.changedCoordinates, mapped: mapped.document };
});
const prRows = wmRows.map((row) => ({ name: row.name, result: proposeWorkflowPlacement(wmDoc(row)) }));
if (!prRows.some((r) => r.name === 'crafted.placement' && r.result.eligible && r.result.changes.length)) throw new Error('crafted.placement: not an eligible proposal');
if (!prRows.some((r) => !r.result.eligible)) throw new Error('proposeWorkflowPlacement: no ineligible row');
if (!mgDocs.some((r) => r.changedCoordinates.length)) throw new Error('mapExplicitCoordinates: no row changes a coordinate');
// #497: planning deletes semanticChecks exactly when it drops an edge; each side needs a row that carries contracts.
for (const [name, kept] of [['crafted.migration', false], ['wf-v1-semantic-fallback', false], ['crafted.migration-kept', true]]) {
  const row = mgDocs.find((r) => r.name === name);
  if (!row?.intrinsic.semanticChecks || (row.planning.edges.length === row.intrinsic.edges.length) !== kept || ('semanticChecks' in row.planning) !== kept) {
    throw new Error(`${name}: planning ${kept ? 'must keep' : 'must drop'} its edges and semanticChecks together`);
  }
}
write('fixtures/js/workflow-model.json', {
  feedback: WM_FEEDBACK,
  rows: wmModel,
  overrides: { overrides: { today: 150, mid_autumn: 40, year_end: 0 }, widths: overridden.nodes.map((n) => [n.id, wm.authoredNodeWidth(n)]) },
  legacyLayout: wm.createLegacyLayout(),
  mapper: [...mapperColumns.map((cols) => mapperRow(WM_LEGACY, cols, mapperXs)),
    mapperRow([88, 220], [1, 2, 3], []), mapperRow([88], [1], []), mapperRow([88, 88], [1, 2], []), mapperRow([88, 220], [5, 5], []),
    mapperRow([88, 220], [1, 2], [null])],
  migration: mgDocs,
  placement: prRows,
});
// --- workflow plans (PORT-063): the layouts only a retry asks for, per fixture input (tools/workflow-plans.mjs). ---
const { workflowPlans } = await import('./workflow-plans.mjs');
const wpRows = ['v350-retry-channels', 'v350-123b15', 'v350-eb0b81', 'v350-tool-approval', 'v350-tones', 't2-prep', 'v335-caption-search-9',
  'v335-phase-overlap', 'holiday-planning.brand'].map((name) => {
  const input = `tests/fixtures/diagrams/${name}.workflow.json`;
  return { name, input, plans: workflowPlans(JSON.parse(fs.readFileSync(path.join(ROOT, input), 'utf8'))) };
});
for (const [what, reached] of [['a cleared lane heading', (p) => p.entryLanes], ['a nested return that sizes its cards', (p) => p.fans.some((f) => f.heights)],
  ['rescue groups', (p) => p.rescue.groupSpans?.length], ['rescue phases', (p) => p.rescue.phaseStarts?.length], ['group captions', (p) => p.channels.captions?.length]]) {
  if (!wpRows.some((r) => reached(r.plans))) throw new Error(`workflow plans: no row with ${what}`);
}
write('fixtures/js/workflow-plans.json', wpRows);
// Hand-written checker probes: the goldens are all clean, so these reach the issue, diagnostic, route-review and
// sequence-note paths. A failing artifact exits 1 with its report on stdout; any other failure is real.
const checkerDir = out('fixtures/checker');
for (const f of fs.readdirSync(checkerDir).filter((f) => f.endsWith('.html')).sort()) {
  let stdout;
  try {
    stdout = execFileSync(process.execPath, [path.join(UP, 'scripts/check-render-output.mjs'), path.join(checkerDir, f)],
      { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], env: cleanEnv, maxBuffer: 64 * 1024 * 1024 });
  } catch (e) {
    if (e.status !== 1 || !e.stdout) throw e;
    stdout = e.stdout;
  }
  const res = JSON.parse(stdout);
  delete res.file;
  write(`fixtures/checker/${path.basename(f, '.html')}.expected.json`, res);
}

// --- PORT-050 (v3.5.0): the finalize hints that need no browser, through compactFinalizeReceipt (finalize.mjs:791) itself:
// gridReleaseAdvice (:672) and largestWaterfallGap (:710). Rows: {name, receipt, candidate, frozen, visual, timing}. Inputs from
// T/finalize.test.mjs:474-600. Read by PORT-065. ---
{
  const { compactFinalizeReceipt } = await imp('bin/finalize.mjs');
  const relationship = { from: 'a', to: 'b' };
  const checked = (type, metrics, routeReview) => ({ ok: true, type, stages: { check: { receipt: { composition: { metrics, routeReview } } } } });
  const crossed = { crossings: [{ left: relationship, right: { from: 'c', to: 'd' } }], detours: [] }, detoured = { crossings: [], detours: [{ relationship, bends: 3 }] };
  const gaps = (children, parent) => ({ meta: { unit: 'us', evidence: 'measured' }, spans: [{ id: 'root', name: 'Batch', ...parent },
    ...children.map((child, i) => ({ id: `c${i}`, parent: 'root', ...child }))] });
  const wide = { start: 0, end: 100 };
  const rows = [
    ['dataflow-rows', checked('dataflow', { resolvedCrossovers: 1 }, crossed), { nodes: [{ id: 'a', stage: 0, row: 0 }] }],
    ['dataflow-no-rows', checked('dataflow', { resolvedCrossovers: 1 }, crossed), { nodes: [{ id: 'a', stage: 0 }] }],
    ['class-cells', checked('class', { routesOverSuggestedBends: 1 }, detoured), { types: [{ id: 'a', row: 0, col: 0 }] }],
    ['class-pos', checked('class', { routesOverSuggestedBends: 1 }, detoured), { types: [{ pos: [0, 0] }] }],
    ['class-stretch', checked('class', { routesOverSuggestedStretch: 1 }, detoured), { types: [{ id: 'a', col: 0 }] }],
    ['class-no-signal', checked('class', {}, detoured), { types: [{ id: 'a', row: 0, col: 0 }] }],
    ['gap-default-unit', { ok: true, type: 'waterfall' }, { spans: [{ id: 'request', name: 'Read records', start: 0, end: 96 }, { id: 'close', name: 'Close', parent: 'request', start: 86, duration: 10 },
      { id: 'read', name: 'Read', parent: 'request', start: 0, end: 40 }, { id: 'format', name: 'Format', parent: 'request', start: 40, duration: 12 }] }],
    ...[
      ['gap-quarter-clipped', [{ start: 0, end: 20 }, { start: 30, end: 50 }, { start: 75, end: 120 }, { start: 50, end: 75, parent: 'c1' }], { start: 10, duration: 100 }],
      ['gap-incomplete-covers', [{ start: 0, end: 20 }, { start: 70, end: 100 }, { start: 20, status: 'incomplete' }], wide],
      ['gap-incomplete-trims', [{ start: 0, end: 20 }, { start: 70, end: 100 }, { start: 50, status: 'incomplete' }], wide],
      ['gap-instant', [{ start: 10, end: 10 }, { start: 75, end: 100 }], wide],
      ['gap-later-larger', [{ start: 10, end: 20 }, { start: 45, end: 50 }, { start: 80, end: 100 }], { start: 10, duration: 100 }],
      ['gap-nested', [{ start: 20, end: 60 }, { parent: 'c0', start: 20, end: 30 }, { parent: 'c0', start: 40, end: 60 }], { start: 10, duration: 100 }],
      ['gap-fractional', [{ start: 5, end: 5.2 }, { start: 5.3, end: 5.4 }], { start: 5, end: 5.4 }],
      ['gap-offset-quarter', [{ start: 5000, end: 5000.1 }, { start: 5000.2, end: 5000.4 }], { start: 5000, end: 5000.4 }],
      ['gap-offset-below', [{ start: 5000, end: 5000.1001 }, { start: 5000.2, end: 5000.4 }], { start: 5000, end: 5000.4 }],
      ['gap-large-offset', [{ start: 1e16, end: 1e16 + 2 }, { start: 1e16 + 4, end: 1e16 + 10 }], { start: 1e16, duration: 10 }],
      ['gap-below-quarter', [{ start: 10, end: 40 }, { start: 64.99, end: 110 }], { start: 10, duration: 100 }],
    ].map(([name, children, parent]) => [name, { ok: true, type: 'waterfall' }, gaps(children, parent)]),
  ].flatMap((row) => [[...row, false], ...(/^(dataflow-rows|gap-default-unit)$/.test(row[0]) ? [[`${row[0]}-frozen`, row[1], row[2], true]] : [])])
    .map(([name, receipt, candidate, frozen]) => {
      const compact = compactFinalizeReceipt(receipt, { frozen, candidateBytes: Buffer.from(JSON.stringify(candidate)) });
      return { name, receipt, candidate, frozen, visual: compact.visualReviewRecommendation ?? null, timing: compact.timingReviewRecommendation ?? null };
    });
  if (rows.filter((row) => row.timing).length < 7 || !rows.find((row) => row.name === 'class-cells').visual.repair.includes('types[].col')) throw new Error('finalize hints: a branch is not reached');
  write('fixtures/js/finalize-hints.json', rows);
  // PORT-065: whole summaries, for the texts and the order of their keys: {name, receipt, frozen, compact}.
  const scene = { crossings: [{ left: relationship, right: { from: 'c', to: 'b' }, sharedNode: 'b' }, { left: relationship, right: { from: 'c', to: 'd' } }],
    detours: [{ relationship: { from: 'e', to: 'f' }, bends: 5 }], crowdedSides: [{ node: 'app', side: 'right', relationships: 4, sidePx: 70, neededPx: 74 }] };
  const metrics = { resolvedCrossovers: 2, routesOverSuggestedBends: 1 };
  const failed = (type, diagnostics) => ({ ok: false, status: 'fail', failedStage: 'validate', type, specification: { path: 'draft.json' }, diagnostics });
  const entry = (code, subject, evidence = {}, supportedFixes = []) => ({ code, severity: 'error', message: code, subject, evidence, supportedFixes });
  const spaced = { ok: true, type: 'architecture', stages: { check: { receipt: { composition: { leadingSpace: { reviewSuggested: true, top: 300 } } } } } };
  // Nine diagnostics for eight places: the only one that is not an owner asks for the ninth, so it has to stay.
  const owners = [entry('a/requester', { path: '/r' }, { verifiedRepairIndex: 8 }, ['apply diagnostics[8] together.']),
    ...Array.from({ length: 8 }, (_, i) => entry(`a/${i}`, { path: `/${i}` }, { verifiedRepair: { at: i } }))];
  const summaries = [
    ['architecture-hints', checked('architecture', metrics, scene)],
    ['untyped-hints', checked(undefined, metrics, scene)],
    ['workflow-advisory', checked('workflow', metrics, scene)],
    ['erd-ports', checked('erd', { coincidentCardinalityPorts: 1 }, { coincidentCardinalityPorts: [{ node: 'a', side: 'right', ends: [1, 2] }] })],
    ['architecture-signals-only', checked('architecture', metrics, undefined)],
    ['leading-space', spaced],
    ['failed-route', failed('architecture', [entry('composition/proper-crossing', { id: 'x' })])],
    ['failed-schema', failed('sequence', [entry('schema/enum', { path: '/x' })])],
    ['failed-unreadable', failed('sequence', [entry('input/read', { input: 'x' })])],
    ['owner-requester', failed('architecture', owners)],
  ].flatMap(([name, receipt]) => [false, true].map((frozen) => ({ name: frozen ? `${name}-frozen` : name, receipt, frozen, compact: compactFinalizeReceipt(receipt, { frozen }) })));
  write('fixtures/js/finalize-summaries.json', summaries);
}
// --- PORT-008 charts: tools/chart-seeds/<group>.json -> tests/goldens/charts/<group>/<name>.json (layout: tools/chart-seeds/README.md) ---
const { compileExplainerChart, chartFromData } = await import('file:///C:/projects/archify/archify/explainer/charts.mjs');
const { PeleError } = await import('file:///C:/projects/archify/archify/explainer/vendor/pele/core.js');   // the instance charts.mjs uses
const CHART_SEEDS = path.join(ROOT, 'tools', 'chart-seeds');
// charts.mjs:25 runs detectType outside its try, so a front-matter PeleError leaves compileExplainerChart: a thrown row (review B1).
const chartCompile = (text) => {
  try { return compileExplainerChart(text); } catch (e) {
    if (!(e instanceof PeleError)) throw e;
    return { thrown: { name: e.name, message: e.message, code: e.code, line: e.line } };
  }
};
// Only TextDecoder (fatal) throws inside chartFromData; sources.mjs:330 gives that its own message (PORT-009), so record the fact.
// A seed's `quality` is the caller's fourth argument (sources.mjs:330 `{ quality }`).
const chartData = (s) => {
  try { return chartFromData(Buffer.from(s.bytes, 'base64'), s.file, s.spec, { quality: s.quality }); } catch (e) {
    if (e.code !== 'ERR_ENCODING_INVALID_ENCODED_DATA') throw e;
    return { notUtf8: true };
  }
};
// Pele 1.3.0 tests/support/corpus.ts:34-57 `random` and `mutator`, verbatim (types dropped).
function peleRandom(seed) {
  let state = seed >>> 0;
  return () => {
    state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
    return state / 4294967296;
  };
}
function peleMutator(corpus, fragments, rnd) {
  const pick = (list) => list[Math.floor(rnd() * list.length)];
  return () => {
    let s = pick(corpus);
    const edits = 1 + Math.floor(rnd() * 3);
    for (let k = 0; k < edits; k++) {
      const pos = Math.floor(rnd() * (s.length + 1));
      const r = rnd();
      if (r < 0.35) {
        s = s.slice(0, pos) + pick(fragments) + s.slice(pos);
      } else if (r < 0.6) {
        s = s.slice(0, pos) + s.slice(pos + 1 + Math.floor(rnd() * 3));
      } else if (r < 0.75) {
        const other = pick(corpus);
        const from = Math.floor(rnd() * other.length);
        s = s.slice(0, pos) + other.slice(from, from + Math.floor(rnd() * 20)) + s.slice(pos);
      } else if (r < 0.9) {
        s = s.slice(0, pos) + s.slice(pos, pos + Math.floor(rnd() * 6)) + s.slice(pos);
      } else {
        s = s.slice(0, pos) + pick(fragments) + s.slice(pos + 1);
      }
    }
    return s;
  };
}
fs.rmSync(out('goldens/charts'), { recursive: true, force: true });   // a renamed or removed seed leaves no stale golden
const chartGroups = new Map();
// charts.mjs:9 register order; a type's fuzz seed is 0x5EED0000 + its index here.
const CHART_TYPES = ['pie', 'xychart', 'quadrantChart', 'sankey', 'radar', 'venn'];
for (const f of fs.readdirSync(CHART_SEEDS).filter((f) => f.endsWith('.json') && !f.endsWith('.fuzz.json')).sort()) {
  const group = f.slice(0, -'.json'.length);
  const seeds = JSON.parse(fs.readFileSync(path.join(CHART_SEEDS, f), 'utf8'));
  const names = new Set();
  const results = [];
  for (const s of seeds) {
    // Golden file names: one per seed, unique ignoring case (Windows), and `fuzz` is the fuzz array's name.
    if (!/^[\w.-]+$/.test(s.name) || s.name === 'fuzz' || names.has(s.name.toLowerCase())) throw new Error(`${f}: bad or duplicate seed name ${JSON.stringify(s.name)}`);
    names.add(s.name.toLowerCase());
    const isText = typeof s.text === 'string', isData = typeof s.bytes === 'string' && typeof s.file === 'string' && Array.isArray(s.spec?.y);
    if (isText === isData) throw new Error(`${f}/${s.name}: a seed is {name, text} or {name, file, bytes, spec}`);
    const result = isText ? chartCompile(s.text) : chartData(s);
    if (group === 'wrapper' && /^native-(?!treeview$)/.test(s.name) && !result.error?.startsWith(`Mermaid ${s.name.slice('native-'.length).split('.')[0]} `)) {
      throw new Error(`wrapper/${s.name}: not a NATIVE redirect: ${JSON.stringify(result)}`);
    }
    write(`goldens/charts/${group}/${s.name}.json`, result);
    results.push(result);
  }
  // A type group must reach both the drawing and the diagnostic path, so it cannot pass vacuously.
  if (CHART_TYPES.includes(group) && !(results.some((r) => typeof r.svg === 'string') && results.some((r) => typeof r.error === 'string'))) {
    throw new Error(`${f}: a chart type group needs at least one drawn and one error result`);
  }
  chartGroups.set(group, seeds);
}
// Fuzz: {seed, count, fragments} per type; the corpus is the group's own text seeds; all results go to one array (review M7).
for (const f of fs.readdirSync(CHART_SEEDS).filter((f) => f.endsWith('.fuzz.json')).sort()) {
  const type = f.slice(0, -'.fuzz.json'.length);
  const { seed, count, fragments } = JSON.parse(fs.readFileSync(path.join(CHART_SEEDS, f), 'utf8'));
  // Seeds over 2,000 characters stay out of the corpus: Pele's oracle skips mutated inputs over that length
  // (tests/<type>/oracle.test.ts), and the oversized seeds have their own rows.
  const corpus = (chartGroups.get(type) ?? []).filter((s) => typeof s.text === 'string' && s.text.length <= 2000).map((s) => s.text);
  if (!corpus.length || CHART_TYPES.indexOf(type) < 0 || seed !== 0x5EED0000 + CHART_TYPES.indexOf(type) || !Number.isInteger(count) || !fragments?.length) {
    throw new Error(`${f}: needs ${type}.json text seeds, seed 0x5EED0000 + its index in CHART_TYPES, an integer count, and fragments`);
  }
  const next = peleMutator(corpus, fragments, peleRandom(seed));
  write(`goldens/charts/${type}/fuzz.json`, Array.from({ length: count }, () => { const input = next(); return { input, result: chartCompile(input) }; }));
}

// --- PORT-008 Task 3: Pele core unit tables -> tests/fixtures/js/pele-*.json ---
// Pele's internals are not exported by the vendored core.js, so they come from tools/pele-internals/pele-internals.mjs, a
// bundle of the 1.3.0 tag source (build command in tools/pele-internals/entry.mjs; committed so no esbuild install is needed).
const PELE_INTERNALS = path.join(ROOT, 'tools', 'pele-internals', 'pele-internals.mjs');
if (!fs.existsSync(PELE_INTERNALS)) {
  throw new Error(`${PELE_INTERNALS} is missing. Rebuild it from the repo root with esbuild 0.28.2: node <esbuild>/bin/esbuild ` +
    'tools/pele-internals/entry.mjs --bundle --format=esm --target=es2022 --charset=ascii --legal-comments=none --outfile=tools/pele-internals/pele-internals.mjs');
}
const PELE_INTERNALS_SHA256 = 'ee901741004069ce1657713d7b8e8266e9c0fff7d19c72931c967a522b5c8153';
if (crypto.createHash('sha256').update(fs.readFileSync(PELE_INTERNALS)).digest('hex') !== PELE_INTERNALS_SHA256) {
  throw new Error(`${PELE_INTERNALS} sha256 does not match ${PELE_INTERNALS_SHA256} in tools/pele-internals/entry.mjs`);
}
const P = await import(pathToFileURL(PELE_INTERNALS).href);
const { detectType: vendoredDetectType } = await import('file:///C:/projects/archify/archify/explainer/vendor/pele/core.js');
const peleNumIn = (v) => (Object.is(v, -0) ? '-0' : String(v));   // Js.ToNumber reads it back bit for bit
const peleTry = (run) => { try { return run(); } catch (e) { return { throws: e.name, message: e.message, ...(e instanceof P.PeleError ? { code: e.code, line: e.line } : {}) }; } };
// Seeded LCG (Pele's tests/support/corpus.ts random), never Math.random.
const peleRnd = peleRandom(0x5EED0300);

// num(): .xx5 boundaries, >= 1e11 hundredths (the String() fallback), -0, NaN, infinities, plus 150 seeded values.
const peleNums = [0, -0, NaN, Infinity, -Infinity, 1, -1, 0.5, -0.5, 0.005, -0.005, 0.004999, 0.0049999999999999, 0.015, 0.025,
  0.045, 0.125, -0.125, 0.135, 0.995, -0.995, 1.005, -1.005, 1.115, -1.115, 2.675, -2.675, 9.995, -9.995, 12.345, 99.995,
  123456.785, 123456789.125, 0.1 + 0.2, 1 / 3, -1 / 3, 2 / 3, 1e-7, -1e-7, 5e-324, -5e-324, 1e9, -1e9, 999999999.99,
  999999999.994, 999999999.995, -999999999.995, 1e9 - 0.005, 1e9 + 0.005, 1e10, 1e10 + 0.005, 1e11, -1e11, 1e21, -1e21,
  123456789012.345, 1.7976931348623157e308, -1.7976931348623157e308, 0.01, 0.1, 0.07, 0.29, 0.57, 1.45, 4.35, 8.2];
for (let i = 0; i < 150; i++) {
  const base = Math.floor(peleRnd() * 2000000 - 1000000) / 100;
  const scale = 10 ** (Math.floor(peleRnd() * 16) - 4);
  peleNums.push(i % 3 === 0 ? base + (i % 2 ? 0.005 : -0.005) : base * scale);
}
write('fixtures/js/pele-num.json', peleNums.map((v) => [peleNumIn(v), P.num(v)]));

// esc() / escText(): every control character, the four escaped ones, entity codes and placeholders.
const peleEscIn = ['', 'plain', 'a&b', '<tag>', '"q"', "'s'", 'a\x01\x02b', '\t\n\r', '\x7f', '&amp;', '&#35;', '&#x41;',
  '&nbsp;x', '&unknown;', '&Alpha;&alpha;', 'ﬂ°quot¶ß', 'ﬂ°°35¶ß', 'ﬂ°°1.5¶ß', '\u2028\u2029', '\uFEFF', '\ud800x', '😀',
  '&#0;', '&#55296;', '&#1114111;', '&#1114112;', '&#x110000;', '&lt;b&gt;', 'x\x00\x0b\x0c\x0e\x1fy',
  // UPSTREAM-008: characters XML forbids past the controls, which the port drops too, and the valid ones next to them.
  'a\uFFFEb\uFFFFc', 'x\udc00y', 'ab\ud83d', '\udc00\ud800', '#65534;', '&#65535;', '&#xFFFE;', '�￼퟿', '😀😀'];
for (let c = 0; c < 32; c++) peleEscIn.push('a' + String.fromCharCode(c) + 'b');
write('fixtures/js/pele-esc.json', peleEscIn.map((s) => ({ s, esc: P.esc(s), escText: peleTry(() => P.escText(s)) })));

// encodeEntities / decodeEntities.
const peleEncodeIn = ['no hash', '#', '#35;', '#quot;', 'a #9829; b', '#+12;', '##;', '#_;', '#é;', '#0;', '#007;',
  'style a fill:#f00;', 'classDef x fill:#f9f;stroke:#333;', 'style a fill:#f00\nstyle b color:#0f0;', 'classDef a fill:#abc ;',
  'style x : #fff;', 'stylefoo:#a;', 'style a:#1;b;c', 'style a:#1;\u2028x;', 'style a:#1\u2029;', 'style a:#1;\r#2;',
  'style a fill:#f00;#35;', 'x style a:b #c;', 'classDef a:#b;\nclassDef c:#d;e;', 'style a :#f;', 'style\n:#a;', 'style:#a;'];
const peleDecodeIn = ['plain', 'ﬂ°quot¶ß', 'ﬂ°°35¶ß', 'ﬂ°°0x41¶ß', 'ﬂ°° 65¶ß', 'ﬂ°°¶ß', 'ﬂ°°1e1¶ß', 'ﬂ°°1.5¶ß', 'ﬂ°°-5¶ß',
  'ﬂ°°55296¶ß', 'ﬂ°°1114112¶ß', 'ﬂ°nope¶ß', 'ﬂ°abc', 'ﬂ°x¶', 'ﬂ°x¶ßy¶ß', 'aﬂ°amp¶ßbﬂ°lt¶ßc', '¶ß alone', 'ﬂ°ﬂ°amp¶ß',
  'ﬂ°__proto__¶ß', '&#9;', '&#x1F600;', '&#xD800;', '&lt;&gt;', '&Alpha;', '&alpha', '&amp;amp;', '&#99999999999999999999;',
  '&#x;', '&#;', '&__proto__;', '&constructor;', '&quot;ﬂ°°65¶ß&#66;', '&x1;', '&#X41;', '&#00065;'];
write('fixtures/js/pele-entities.json', {
  encode: peleEncodeIn.map((s) => [s, P.encodeEntities(s)]),
  decode: peleDecodeIn.map((s) => [s, peleTry(() => P.decodeEntities(s))]),
});

// The Arial metrics measurer: ASCII, Han, emoji (surrogates), combining marks, zero-width and wide ranges, every style bit.
const peleAscii = Array.from({ length: 95 }, (_, i) => String.fromCharCode(32 + i)).join('');
const peleMeasureIn = [peleAscii, 'Hello World', '中文字', '😀👍', 'e\u0301', '\uFEFF', '\u200B\u200F', '\t\n\x1f', '\u00A0x',
  '한국어', 'ＡＢ｡', '\uFE0F\uFE00', '\uFE30\uFE4F', '\u1100\u115F', '\u2E80\ua4cf', '\uFFE0\uFFE6', '\uF900', '\u0300\u036f',
  '\u2028', 'Mixed 中 😀 é', '', '\x7f\x80'];
const peleMeasure = [];
for (const text of peleMeasureIn) for (const size of [13, 16, 11.5]) for (let style = 0; style < 8; style++) {
  peleMeasure.push([text, size, style, P.metricsMeasurer.width(text, size, style)]);
}
write('fixtures/js/pele-measure.json', peleMeasure);

// detectType over every detector, in order, plus near misses. Each row is cross-checked against the vendored core.js.
const peleDetectIn = ['flowchart-elk', 'mindmap', 'architecture-beta', 'agentflow-beta', 'agentflow-beta x', 'agentflow-betax',
  'C4Context', 'xC4Container', 'notes C4Deployment', 'C4Component', 'C4Dynamic', 'kanban', 'classDiagram', 'erDiagram', 'gantt',
  'info', 'pie', '  pie', 'pies', '\uFEFF pie', '\u00A0pie', '\u0085pie', '\u2028pie', 'requirement', 'requirementDiagram',
  'sequenceDiagram', 'swimlane-beta', 'swimlane-beta2', 'swimlane-beta-x', 'graph TD', 'flowchart LR', 'Flowchart', 'timeline',
  'gitGraph', 'stateDiagram-v2', 'journey', 'quadrantChart', 'sankey', 'sankey-beta', 'packet', 'packet-beta', 'xychart',
  'xychart-beta', 'block', 'block-beta', 'eventmodeling', 'treeView-beta', 'treeview-beta', 'radar-beta', 'radar', 'ishikawa',
  'ISHIKAWA', 'ishikawa-beta', 'ishikawa-betaX', 'ishikawax', 'ishi\u212Awa', 'treemap', 'railroad-beta', 'Railroad-EBNF-beta',
  'railroad-abnf-beta', 'railroad-peg-beta', 'railroad-xyz-beta', 'venn-beta', 'venn', 'wardley-beta', 'WARDLEY-BETA',
  'cynefin-beta', 'cynefin-beta:', 'cynefin-beta x', 'cynefin-betax', 'cynefin-beta\n', 'cynefin-beta\u00A0', 'usecase-beta',
  'usecase-beta\t', 'usecase-beta:', 'usecase-beta\u00A0', 'usecase-beta\u0085', '', '   ', '%% comment\npie',
  '%%{init: {"a":1}}%%\nxychart-beta', 'unknown', 'Pie', '\n\n  gantt', 'x\npie', '%%\npie'];
write('fixtures/js/pele-detect.json', peleDetectIn.map((t) => {
  const type = P.detect(P.preprocess(t).text);
  if (type !== vendoredDetectType(t)) throw new Error(`pele-internals drifted from the vendored core.js on ${JSON.stringify(t)}`);
  return [t, type];
}));

// preprocess(): {text, title, config, withComments, lineOffset} as JSON.stringify writes it (front matter rows: Task 4).
const peleNest = (n) => '{"a":'.repeat(n) + '1' + '}'.repeat(n);
const pelePreIn = [
  ['comment', 'pie\n%% comment\n"a": 1'], ['comments-top', '%% top\n\n%% another\npie'], ['comment-indented', '\n\n  %% c\npie'],
  ['comment-inline', 'pie %% not a line comment'], ['comment-empty', '%%\npie'], ['comment-percent3', '%%%\npie'],
  ['comment-last', 'pie\n%% last'], ['comment-blank-run', 'pie\n\n\n%% c\n\n"a":1'], ['comment-u2028', 'pie\u2028%% c\n"a":1'],
  ['comment-u2029-end', 'pie\u2029  %% c'], ['comment-cr-only', 'pie\r%% c\r"a" : 1'], ['crlf', 'pie\r\n"a" : 1\r\n'],
  ['cr-crlf', 'pie\r\r\n"a"\r'], ['comment-tab', 'pie\n\t%% tabbed\n"a":1'], ['comment-nbsp', 'pie\n\u00A0%% nbsp\nx'],
  ['comment-feff', '\uFEFF%% bom\npie'], ['comment-directive-like', '%%{ not closed\npie'], ['percent-in-string', 'pie "a%%b" : 1'],
  ['trim-start', '  \n\t pie'], ['trim-feff', '\uFEFFpie'],
  ['init', '%%{init: {"theme":"dark"}}%%\npie'], ['init-single-quotes', "%%{init: {'a':1}}%%\npie"],
  ['init-apostrophe-value', "%%{init: {\"a\":\"it's\"}}%%\npie"], ['init-dup-keys', '%%{init: {"a":1,"b":2,"a":3}}%%\npie'],
  ['init-dup-object', '%%{init: {"a":{"x":1},"a":{"y":2}}}%%\npie'], ['init-invalid', '%%{init: invalid}%%\npie'],
  ['init-empty', '%%{init: }%%\npie'], ['init-array', '%%{init: [1,2]}%%\npie'], ['init-null', '%%{init: null}%%\npie'],
  ['init-merge', '%%{initialize: {"x": {"y": 1}, "k": [1]}}%%\n%%{init: {"x": {"z": 2}, "k": {"q": 1}}}%%\npie'],
  ['init-merge-replace', '%%{init: {"x": {"y": 1}}}%%\n%%{init: {"x": 5}}%%\n%%{init: {"x": {"w": 1}}}%%\npie'],
  ['init-unsafe', '%%{init: {"__proto__": {"a":1}, "constructor": 1, "prototype": 2, "ok": {"__proto__": 3, "b": 4}}}%%\npie'],
  ['init-arrays', '%%{init: {"a": [1, {"b": 2}], "c": "s"}}%%\npie'], ['init-numbers', '%%{init: {"n": 1e400, "m": -0, "f": 1.50}}%%\npie'],
  ['init-int-keys', '%%{init: {"b": 1, "2": 2, "a": 3, "1": 4}}%%\npie'], ['init-lone-surrogate', '%%{init: {"s": "\\ud800"}}%%\npie'],
  ['init-nest-100', `%%{init: ${peleNest(100)}}%%\npie`], ['wrap', '%%{wrap}%%\npie'], ['wrap-colon', '%%{wrap: true}%%\npie'],
  ['init-closer-in-string', '%%{init: {"a":"x}%%y"}}%%\npie'], ['init-multiline', '%%{init: {\n"a": 1\n}}%%\npie'],
  ['init-crlf', '%%{init: {\r\n"a": 1\r\n}}%%\r\npie'], ['init-u2028', '%%{init: {"a":\u20281}}%%\npie'], ['init-upper', '%%{INIT: {"a":1}}%%\npie'],
  ['init-spaces', '%%{ init : {"a" : 1} }%%\npie'], ['init-later', 'pie\n%%{init: {"a":1}}%%'], ['init-unclosed', '%%{init: {"a":1}\npie'],
  ['init-word', '%%{init: theme}%%\npie'], ['init-twice-line', '%%{init: {"a":1}}%%%%{init: {"b":2}}%%\npie'],
  ['directive-other', '%%{config: {"a":1}}%%\npie'], ['directive-trim', '  %%{init: {"a":1}}%%  \npie'],
  ['html-attrs', 'flowchart\nA["<a href="x" title="y">t</a>"]'], ['html-attrs-b', 'x <b class="c">y</b>'], ['html-br', 'a<br/>b'],
  ['html-first-gt', '>pie <x a="1"'], ['html-digit-tag', '<1 a="b">'], ['html-unicode-tag', '<é a="b">'], ['html-newline-attrs', '<x\na="1">'],
  ['html-after-last', '<x a="1"> <y b="2"'], ['html-empty-attr', '<x a="">'], ['html-crlf', '<x\r\na="1">\r\n'],
  ['dashes-not-front-matter', 'pie\n---\n"a":1'], ['dashes-glued', '---pie'], ['dashes-unclosed', '---\npie'], ['empty', ''],
];
// Front matter (Task 4): title truthiness then String() (preprocess.ts:156), config merge, displayMode, the line shift, and
// thrown YAML errors wrapped as "Front matter is not valid YAML. ..." (a peleTry row).
const fm = (yaml, rest = 'pie') => `---\n${yaml}\n---\n${rest}`;
pelePreIn.push(
  ['fm-title', fm('title: Hello  world')], ['fm-title-array', fm('title: [1, 2]')], ['fm-title-object', fm('title: {}')],
  ['fm-title-zero', fm('title: 0')], ['fm-title-empty', fm('title: ""')], ['fm-title-false', fm('title: false')],
  ['fm-title-null', fm('title: null')], ['fm-title-nan', fm('title: .nan')], ['fm-title-neg-zero', fm('title: -0')],
  ['fm-title-inf', fm('title: .inf')], ['fm-title-float', fm('title: 1.50')], ['fm-title-true', fm('title: true')],
  ['fm-title-nested-array', fm('title: [null, [1, [2]], ~, "x"]')], ['fm-title-block', fm('title: |\n  two\n  lines')],
  ['fm-title-dup', fm('title: a\ntitle: b')],
  ['fm-config', fm('config:\n  pie:\n    textPosition: 0.5\n  theme: dark')], ['fm-config-scalar', fm('config: 5')],
  ['fm-config-array', fm('config: [1]')], ['fm-config-unsafe', fm('config:\n  __proto__:\n    a: 1\n  constructor: 1\n  ok:\n    prototype: 2\n    b: 3')],
  ['fm-config-numbers', fm('config:\n  a: .inf\n  b: -.inf\n  c: .nan\n  d: -0\n  e: 0x10')],
  ['fm-config-then-directive', fm('config:\n  a:\n    x: 1\n  k: [1]', '%%{init: {"a": {"y": 2}, "k": {"q": 1}}}%%\npie')],
  ['fm-config-xychart', fm('config:\n  xyChart:\n    useMaxWidth: false', 'xychart-beta\n  bar [1]')],
  ['fm-display-mode', fm('displayMode: compact')], ['fm-display-mode-merge', fm('displayMode: compact\nconfig:\n  gantt:\n    x: 1')],
  ['fm-display-mode-replace', fm('config:\n  gantt: 5\ndisplayMode: [a, b]')], ['fm-display-mode-falsy', fm('displayMode: 0')],
  ['fm-top-sequence', fm('- a\n- b')], ['fm-top-scalar', fm('plain')], ['fm-empty', '---\n\n---\npie'], ['fm-comment-only', fm('# c')],
  ['fm-indented', '  ---\n  title: T\n  config:\n    a: 1\n  ---\npie'], ['fm-crlf', '---\r\ntitle: T\r\n---\r\npie'],
  ['fm-line-shift', fm('title: T\nconfig:\n  a: 1', 'pie\n  "A" : abc')], ['fm-then-comments', fm('title: T', '%% c\npie')],
  ['fm-error-flow', fm('config: [', 'pie\n"a": 1')], ['fm-error-tab', fm('\ta: 1')], ['fm-error-code-point-nan', fm('title: "\\uZZZZ"')],
  ['fm-error-code-point-high', fm('title: "\\U00110000"')], ['fm-error-escape', fm('title: "\\q"')], ['fm-error-end', fm('a: 1\n-b')],
);
write('fixtures/js/pele-preprocess.json', pelePreIn.map(([name, input]) => ({ name, input, out: JSON.stringify(peleTry(() => {
  const { text, title, config, withComments, lineOffset } = P.preprocess(input);
  return { text, title, config, withComments, lineOffset };
})) })));

// util/yaml.ts parseYaml (Task 4). Numbers are written as {num} so that Infinity, NaN and -0 survive JSON; an error is
// {error: message} (preprocess.ts wraps any error's message, so the class is not recorded).
const yamlEnc = (v) => JSON.stringify(v, (_k, x) => (typeof x === 'number' ? { num: peleNumIn(x) } : x));
const yamlNest = (n, open, close, leaf = '1') => open.repeat(n) + leaf + close.repeat(n);
const yamlKeys = (n) => Array.from({ length: n }, (_, i) => ' '.repeat(i) + 'k:').join('\n') + ' 1';
const yamlSeqs = (n) => Array.from({ length: n }, (_, i) => ' '.repeat(i) + '-').join('\n') + ' 1';
const peleYamlIn = [
  // scalars
  'a: 1', 'a: -0', 'a: +1', 'a: 01', 'a: 1.', 'a: .5', 'a: +.5', 'a: -.5e1', 'a: 1e3', 'a: 1E400', 'a: -1e400', 'a: 1.5e-3', 'a: 5e-324',
  'a: 123456789012345678901234567890', 'a: 0x1F', 'a: -0x1F', 'a: +0x1f', 'a: 0x0', 'a: -0x0', 'a: 0x1FFFFFFFFFFFFF', 'a: 0o17',
  'a: -0o17', 'a: 0o8', 'a: 0b101', 'a: -0b0', 'a: 0X1F', 'a: 0B1',
  // past 2^53 Number() rounds once, ties to even (Js.ToNumber used to round at every digit)
  'a: 0xa3f71d68be3994e', 'a: 0x3ec1d1793b7c69d9f', 'a: -0x2484978515ef1d42', 'a: 0x20000000000001', 'a: 0x20000000000003',
  'a: 0x2000000000000100000000001', 'a: 0o7777777777777777777777777777', 'a: 0b' + '10'.repeat(40), 'a: 0x' + 'f'.repeat(256),
  'a: 0x' + 'f'.repeat(255), 'a: [0x' + 'f'.repeat(13) + '8' + '0'.repeat(242) + ', 0x' + 'f'.repeat(13) + '7' + 'f'.repeat(242) + ', 0x' + 'f'.repeat(13) + 'c' + '0'.repeat(242) + ', 0x' + 'f'.repeat(13) + 'b' + 'f'.repeat(242) + ']', 'a: .inf', 'a: -.Inf', 'a: +.INF', 'a: .iNf', 'a: .nan', 'a: .NaN',
  'a: .NAN', 'a: -.nan', 'a: ~', 'a: null', 'a: Null', 'a: NULL', 'a: nUll', 'a: true', 'a: True', 'a: TRUE', 'a: tRUE', 'a: false',
  'a: False', 'a: FALSE', 'a: yes', 'a: 1_000', 'a: 12:30', 'a: 1,2', 'a:', 'a: # c', 'a: x # c', 'a: x#c', 'a: "x # c"', 'a:  spaced  out  ',
  'a: 1 2', 'a: -', 'a: - x', 'a: \u00A0x\u00A0', 'a: \uFEFF1', 'a: x\u2028y',
  // documents
  '', '   ', '\n\n', '# only a comment', '---', '...', 'a: 1\n...', 'a: 1\n...\nb: 2', 'a: 1\n---\nb: 2', 'plain', 'plain # c', '"quoted"',
  "'single'", '42', '- a\n- b', '[1, 2]', '{a: 1}', '{a: 1} x', '{a: 1}\nb: 2', '[1] # c', '[1]\n# c', '  {a: 1}  ', '[1,\n2]', '{a: [1, 2]',
  '[1, 2', 'a\nb', '  a: 1', '  a: 1\nb: 2', 'a: 1\r\nb: 2\r', 'a: 1\rb: 2',
  // block mappings
  'a: 1\nb: 2', 'a:\n  b: 1\n  c: 2', 'a:\n  b:\n    c: 1', 'a:\n- 1\n- 2', 'a:\n  - 1\n  - 2', 'a: 1\n  b: 2', 'a:\n  b: 1\n c: 2',
  'a: 1\nb', 'a: 1\na: 2', 'a:\n  x: 1\na: 2', 'a: 1\nb: 2\na: 3', '"a b": 1', "'it''s': 1", '"a\\tb": 1', '"a": 1', 'a : 1', 'a:1',
  'a:b: c', 'x: a:1', 'a#b: 1', 'a #b: 1', '__proto__: 1', '__proto__:\n  a: 1', '1: a\n2: b\nz: c\n0: d', 'null: 1', '~: 1', 'true: 1',
  '1.0: x', '.inf: x', '0x10: x', '[a]: 1', '{a: 1}: 2', '"a": 1\n"b"', '"a" : 1', '"a":1', '"a\\": 1', "'a'b': 1", '-x: 1', '- : 1',
  'a: 1 # c\nb: 2', 'a:\n\n\n  b: 1', 'a:\n# c\n  b: 1', 'a:\nb:', 'a:\n  # only comment\nb: 1', 'a:\n---\n  b: 1', 'k: v\n  # x\n  w',
  'a\u00A0: 1', 'a\t: 1', 'a:\tb', 'a: \tb',
  // tabs
  'a:\n\tb: 1', '\ta: 1', 'a:\n  b: 1\n\tc: 2', '- \t- a', 'a:\n  \tb: 1',
  // sequences
  '- a\n-b', '- a\n  - b', '- a: 1\n  b: 2', '- - a\n  - b', '-\n  a: 1', '- \n- x', '-', '- # c\n  a: 1', '- a\n\n- b', '- a\n  b',
  '-  a: 1\n   b: 2', '- [1, 2]\n- {a: 1}', '- "x"\n- \'y\'', '- |\n  text\n- b', 'a:\n- 1\nb: 2', 'a:\n  - 1\n - 2', '- a: 1\n- b: 2',
  '- a:\n    b: 1', '-\ta', '- a # c\n- b',
  // block scalars
  'a: |\n  line1\n  line2\n', 'a: |-\n  x\n\n', 'a: |+\n  x\n\n\nb: 1', 'a: |\n  x\n\n\n', 'a: >\n  folded\n  text\n\n  para\n    indented\n  back',
  'a: |2\n    two extra', 'a: |1\n  x', 'a: | # comment-x\n  y', 'a: | # 3\n     y', 'a: >-\n', 'a: |\nb: 1', 'a: |+\n\n\n', 'a: |x', 'a: |\n  x\n   y\n z',
  'a: >\n  a\n\n\n  b', 'a: >\n\n  lead', 'a: >+\n  x\n\n', 'a: |-\n', 'a: >\n  a\n  \tb\n  c', '- >\n  x\n  y', 'a: |\n\tx', 'a: |\n  \u2028x',
  'a: >\n  x  \n  y', 'a: | \u2028', 'a: |-+\n  x\n',
  // multi-line plain
  'a: one\n  two\n\n  three\nb: 1', 'a: one\n  # not comment\n  two', 'a: x\n\n\nb: 1', 'a: one\n  two # c\n  three', 'a: x\n\n  \n  y',
  'a: one\n\n', '- one\n  two', 'a: x\n  - y',
  // flow collections
  'a: [1, 2, 3]', 'a: [1,2,]', 'a: [,1]', 'a: [1,,2]', 'a: [1 2]', 'a: [1 "b"]', 'a: {x: 1, y: [2, {z: 3}]}', 'a: {x}', 'a: {x: 1, x: 2}',
  'a: {"x": 1}', 'a: {x:1}', 'a: {x: a:b}', 'a: [a:b, c: d]', 'a: [1, 2] # c', 'a: [1, 2] x', 'a: [1,\n  2,\n  3]', 'a: [1,\n2]\nb: 3',
  'a: [1, 2', 'a: {x: 1', 'a: [\n  1, # c\n  2\n]', 'a: [a#b]', 'a: [a #b]', 'a: [{}, []]', 'a: []', 'a: {}', "a: ['x', 'it''s']", 'a: [1]]',
  'a: {a: {b: {c: 1}}}', 'a: {,}', 'a: {x: 1,, y: 2}', 'a: {x: 1 y: 2}', 'a: {x: 1 "y": 2}', 'a: {: 1}', 'a: {]}', 'a: [}]', 'a: [:x]',
  'a: {"a" "b"}', 'a: [\n1,\n2,\n3,\n4,\n5,\n6]\nb: 1', 'a: [\n1,\n2] x\nb: 1', 'a: [1\n,2]', 'a: {x: [1, 2]: 3}', 'a: [ ~, null, true ]',
  'a: [.inf, -.nan, 0x1F, 1e400]', 'a: {1: a, 0x2: b, .inf: c, ~: d, [1, 2]: e, {}: f}', 'a: [1, 2]\n  b', 'a: {x: "y\n  z"}',
  'a: [1, [2, [3]]]', 'a: { x : 1 , y : 2 }', 'a: {x:\n  1}', 'a: [a,b]#c', 'a: [a,b] #c', 'a: [\u00A01\u00A0]', 'a: [x\u2028y]',
  'a: {x\u3000: 1}', 'a: [1]\n- 2', '[1]\n[2]', '{a: 1}\n{b: 2}', 'a: [#x\n1]', 'a: [1, #x\n2]',
  // depth (MAX_DEPTH = 64)
  yamlNest(64, '[', ']'), yamlNest(65, '[', ']'), yamlNest(66, '[', ']'), 'a: ' + yamlNest(64, '[', ']'), 'a: ' + yamlNest(65, '[', ']'),
  yamlNest(64, '{a: ', '}'), yamlNest(65, '{a: ', '}'), yamlNest(66, '{a: ', '}'), 'a: ' + yamlNest(65, '{a: ', '}'),
  yamlKeys(64), yamlKeys(65), yamlKeys(66), yamlKeys(67), yamlSeqs(64), yamlSeqs(65), yamlSeqs(66), yamlSeqs(67),
  yamlKeys(66).replace(/ 1$/, ' ' + yamlNest(64, '[', ']')),
  // quoted scalars and escapes (review M3)
  'a: "\\0\\a\\b\\t\\n\\v\\f\\r\\e\\ \\"\\/\\\\\\N\\_\\L\\P"', 'a: "\\q"', 'a: "\\x41"', 'a: "\\x4"', 'a: "\\u41"', 'a: "\\u0041"',
  'a: "\\U00000041"', 'a: "\\U0001F600"', 'a: "\\U0010FFFF"', 'a: "\\uD800"', 'a: "\\uDC00\\uD800"', 'a: "\\uD83D\\uDE00"', 'a: "\\uZZZZ"',
  'a: "\\U00110000"', 'a: "\\x"', 'a: "\\u"', 'a: "\\U"', 'a: "\\u-041"', 'a: "\\U-0000001"', 'a: "\\u0x41"', 'a: "\\u 41 "',
  'a: "\\U0000004G"', 'a: "\\x4G"', 'a: "\\xG4"', 'a: "\\U+0000041"', 'a: "\\u00e9x"', 'a: "\\xffz"', 'a: "\\U7FFFFFFF"', 'a: "\\uFFFF"',
  'a: "\\x-0"', 'a: "\\t"x', 'a: "one \\\n   two"', 'a: "x\n  y"', 'a: "x\n\n  y"', 'a: "a\\\\\n b"', 'a: "unterminated', 'a: "x" y',
  'a: "x" # c', 'a: \'single\'', "a: 'x\n  y'", "a: 'unterminated", "a: 'a''b'", "a: 'a\\b'", "a: ''", 'a: ""', 'a: "\\\\"', 'a: "\\"',
  'a: "x\\\n\n  y"', 'a: "  lead\n   trail  "', 'a: "x\t\n\ty"', "a: 'x\n\n\n  y'", 'a: "\\', '"\\uZZZZ"', '["\\U00110000"]',
  'a: "\\u{41}"', 'a: "\u2028"', '"x"\n"y"', 'a: "x\n"\nb: 1', 'a: "x\ny"\nb: 1',
];
const peleYamlRows = peleYamlIn.map((src) => {
  try { return [src, yamlEnc(P.parseYaml(src))]; } catch (e) { return [src, JSON.stringify({ error: e.message })]; }
});
for (const msg of ['can not read a block mapping entry', 'unexpected content after a value', 'end of the stream or a document separator is expected',
  'unexpected end of the stream within a flow collection', 'bad indentation of a mapping entry', 'unexpected end of the stream within a double quoted scalar',
  'tabs are not allowed for indentation', "expected the node content, but found ','", 'missed comma between flow collection entries',
  'nesting is too deep', 'unknown escape sequence', 'Invalid code point', 'unexpected end of the stream within a single quoted scalar']) {
  if (!peleYamlRows.some(([, out]) => out.includes(msg))) throw new Error(`pele-yaml.json missing error: ${msg}`);
}
for (const deep of [yamlNest(65, '[', ']'), yamlKeys(66)]) {
  if (!peleYamlRows.some(([src, out]) => src === deep && out.includes('nesting is too deep'))) throw new Error(`pele-yaml.json depth row did not fail: ${deep.slice(0, 30)}`);
}
write('fixtures/js/pele-yaml.json', peleYamlRows);
// Nesting past the port's JSON depth cap (a stated deviation): Node merges it; the port ignores the directive.
const peleDeep = P.preprocess(`%%{init: ${peleNest(300)}}%%\npie`);
write('fixtures/js/pele-preprocess-deep.json', { input: `%%{init: ${peleNest(300)}}%%\npie`, text: peleDeep.text, merged: JSON.stringify(peleDeep.config).length });

// layoutLabel(raw, markdown, metricsMeasurer, size, maxWidth, base): wrapping, <br/>, inline tags, markdown, icons.
const peleLabelIn = [
  ['', false, 13, 400, 0], ['Hello', false, 13, 400, 0], ['  padded  ', false, 13, 400, 0], ['Hello', false, 16, 400, 1],
  ['a long label that should wrap nicely', false, 13, 50, 0], ['nospaceslongword', false, 13, 10, 0], ['two  spaces  here', false, 13, 30, 0],
  ['line1<br/>line2', false, 13, 400, 0], ['a<br>b<BR />c<br \t/>d', false, 13, 400, 0], ['a\\nb', false, 13, 400, 0], ['a\nb', false, 13, 400, 0],
  ['<br/>x', false, 13, 400, 0], ['<b>bold</b> text', false, 13, 400, 0], ['<i>it</i>', false, 13, 400, 0], ['<strong>x</strong><em>y</em>', false, 13, 400, 0],
  ['<span class="x">s</span>', false, 13, 400, 0], ['<b>unclosed', false, 13, 400, 0], ['<b>x</b>', false, 13, 400, 1], ['a < b', false, 13, 400, 0],
  ['<B>up</B>', false, 13, 400, 0], ['<b-x>t</b-x>', false, 13, 400, 0], ['<b\u00A0x>t', false, 13, 400, 0],
  ['fa:fa-car Cars', false, 13, 400, 0], ['Cars fa:fa-car', false, 13, 400, 0], ['Cars fa:fa-car more', false, 13, 400, 0],
  ['fab:fa-github x', false, 13, 400, 0], ['fa:fa-car', false, 13, 400, 0], ['fa:fa-car,x', false, 13, 400, 0], ['a fa:fa-x  b', false, 13, 400, 0],
  ['faz:fa-car x', false, 13, 400, 0], ['<b>fa:fa-car</b> x', false, 13, 400, 0], ['x fa:fa-car<br/>y', false, 13, 400, 0],
  ['ﬂ°quot¶ß quoted', false, 13, 400, 0], ['&amp; x', false, 13, 400, 0], ['ﬂ°°65¶ß', false, 13, 400, 0],
  ['**bold** md', true, 13, 400, 0], ['_it_ md', true, 13, 400, 0], ['snake_case_word', true, 13, 400, 0], ['* not', true, 13, 400, 0],
  ['__b__ and *i*', true, 13, 400, 0], ['**unclosed', true, 13, 400, 0], ['a *b c* d', true, 13, 400, 0], ['**bold** md', false, 13, 400, 0],
  ['**a long bold** text that wraps', true, 13, 60, 0], ['  a\n    b\r\n  c', true, 13, 400, 0], ['x**y**', true, 13, 400, 0],
  ['中文标签很长很长', false, 13, 30, 0], ['中文 标签 很长 很长', false, 13, 30, 0], ['emoji 😀 here and more', false, 13, 40, 0],
  ['<b>a b c d e f</b> g h', false, 13, 30, 0], ['a<b>b c</b>d e', false, 13, 20, 0], ['wrap\u00A0nbsp words here', false, 13, 30, 0],
  ['trailing   <br/>x', false, 13, 400, 0], ['  <b> spaced </b>  ', false, 13, 400, 0], ['a b', false, 13, 0, 0], ['x', false, 0, 400, 0],
];
write('fixtures/js/pele-label.json', peleLabelIn.map(([raw, markdown, size, maxWidth, base]) =>
  [raw, markdown, size, maxWidth, base, JSON.stringify(P.layoutLabel(raw, markdown, P.metricsMeasurer, size, maxWidth, base))]));

// The SVG writer: svgDocument (rx rewrite, weights, accessible names, useMaxWidth), labelSvg, resolveStyle, classNames,
// seriesColor, fontStyle. Theme constants are written out so the port's copies are checked too.
const RX = ' rx="var(--pele-radius,4px)"';
const peleDocs = [
  ['pie', 100, 50, 13, true, '', '', ''], ['xychart', 480.5, 260, 13, false, 'T & t', 'D <d>', '<g/>'],
  ['pie', 10, 10, 16, true, 'ﬂ°amp¶ß', '', `<rect x="0"${RX} y="1"/>`], ['venn', 1, 2, 11.5, true, '', 'only desc', `<rect${RX} style="fill:red"/>`],
  ['sankey', 3, 4, 13, true, '', '', `<rect${RX}>`], ['radar', 5, 6, 13, true, '', '', `<rectx${RX}/><rect a="1"/>`],
  ['quadrantChart', 7, 8, 13, true, '', '', '<text font-weight="var(--_w)">a</text><g fill="var(--_tw)"/><x y="var(--_hw)"/>'],
  ['pie', 9, 9, 13, true, '', '', `<rect${RX}${RX}/>`], ['pie', 9, 9, 13, true, '', '', 'var(--_r) only'],
];
const peleLabelSvgIn = [
  ['Hello', false, 13, 400, 0, 50, 20, ''], ['<b>Bold</b>', false, 13, 400, 0, 50, 20, ''], ['<b>Bold</b>', false, 13, 400, 0, 50, 20, ' font-weight="600"'],
  ['a<br/>b', false, 13, 400, 0, 0, 0, ' class="t"'], ['<br/>x', false, 13, 400, 0, 1.005, 2.675, ''], ['**bold** and _it_', true, 13, 400, 0, 10, 10, ''],
  ['x', false, 13, 400, 1, 3, 4, ''], ['<i>a</i><b>b</b>', false, 13, 400, 0, 3, 4, ''], ['<i><b>a</b></i> <i>b</i>', false, 13, 400, 0, 3, 4, ' font-style="normal"'],
  ['a & b', false, 13, 400, 0, -5, -5, ''], ['', false, 13, 400, 0, 0, 0, ''], ['long words that wrap around', false, 16, 60, 0, 100, 100, ''],
  ['fa:fa-car Cars', false, 13, 400, 0, 0, 0, ''],
];
const peleStyles = [[], ['fill:#f00'], ['fill:#f00', 'stroke:blue', 'stroke-width:2px'], ['color:red', 'font-weight:bold'], ['font-weight:700'],
  ['font-weight:500'], ['font-weight: 600'], ['font-weight:bolder'], ['font-weight:abc'], ['font-size:14px'], ['font-size:14'], ['font-size:300px'],
  ['font-size:0'], ['font-size:1.5.2px'], ['FONT-SIZE:12PX'], ['font-size:.5'], ['FILL : #abc !IMPORTANT'], ['fill:url(x)'], ['fill:url\t(x)'],
  ['fill:url\u00A0(x)'], ['fill: '], [':x'], ['nocolon'], ['opacity:0.5'], ['fill:a', 'stroke:c', 'fill:b'], ['font-style:italic'], ['fill:"q"'],
  ['fill:a&b'], ['stroke:red;'], ['fill:expression (x)'], ['fill:JavaScript:x'], ['rx:5', 'ry:6'], ['font-family:Arial'], ['fill:/*x*/'],
  ['fill:@IMPORT'], ['fill:image-set(x)'], ['fill-opacity:0.2', 'stroke-dasharray:3 3'], ['text-decoration:underline', 'letter-spacing:1px'],
  ['fill:a!important!important'], ['fill:#f00 !important'], ['unknown:1']];
write('fixtures/js/pele-svg.json', {
  constants: { ROOT_STYLE: P.ROOT_STYLE, RADIUS: P.RADIUS, CRITICAL: P.CRITICAL },
  documents: peleDocs.map(([type, w, h, size, responsive, accTitle, accDescr, content]) =>
    [type, w, h, size, responsive, accTitle, accDescr, content, P.svgDocument(type, w, h, size, responsive ? {} : { responsive: false }, { accTitle, accDescr }, content)]),
  labels: peleLabelSvgIn.map(([raw, md, size, max, base, cx, cy, attrs]) =>
    [raw, md, size, max, base, cx, cy, attrs, P.labelSvg(P.layoutLabel(raw, md, P.metricsMeasurer, size, max, base), cx, cy, attrs)]),
  styles: peleStyles.map((decls) => [decls, JSON.stringify(P.resolveStyle(decls))]),
  classNames: ['a b', 'a.b#c', '  x  ', '', '---', 'é', 'a_b-c', '<x>', 'a\u00A0b'].map((s) => [s, P.classNames(s)]),
  seriesColor: Array.from({ length: 27 }, (_, i) => [i - 9, P.seriesColor(i - 9)]),
  fontStyle: [13, 11.5, 16].map((size) => [size, P.fontStyle(size, undefined, undefined)]),
});

// The Langium-style tokenizer and Reader over a test table built from the common tokens. The C# test builds the same table
// (PeleCoreTests.TestTokens); it uses a literal pattern with `longer`, a `match` scanner, a `scanner` factory and every shared token.
const T = P.tokens;
const tokId = { name: 'ID', pattern: /[a-z]+/y, first: 'abcdefghijklmnopqrstuvwxyz' };
const tokDigits = (src, at) => { let i = at; while (src.charCodeAt(i) >= 48 && src.charCodeAt(i) <= 57) i++; return i > at ? i : -1; };
const TEST_TOKENS = [{ name: 'pie', pattern: 'pie', longer: [tokId] }, T.keyword('showData'), { name: ':', pattern: ':' },
  { name: 'NUM', pattern: /[0-9]+/y, match: tokDigits, first: '0123456789' }, T.ACC_DESCR, T.ACC_TITLE, T.TITLE, T.STRING, T.NEWLINE,
  T.WHITESPACE, T.YAML, T.DIRECTIVE, T.SINGLE_LINE_COMMENT, tokId,
  { name: 'HASH', pattern: /#[0-9]+/y, scanner: () => (src, at) => (src.charCodeAt(at) === 35 && tokDigits(src, at + 1) !== -1 ? tokDigits(src, at + 1) : -1), first: '#' }];
const peleTokenIn = ['pie', 'pies', 'pie showData', 'pie showDatax', 'pie title X\n"a" : 1', 'pie\n%% c\n"a":1', '  accTitle: t\naccDescr {\nx\n}',
  'accDescr: d %% c', 'accTitle: a %% b', 'title T %% c', '%%{init: {}}%%\npie', '%%{init: {}}%%x', '%%{ unclosed\npie', '---\nx\n---\npie',
  '---\n---', '---\nunclosed', '--- \r\n a \r\n---', 'pie ?', '"unterminated', "'s' \"d\"", '"a\\"b"', 'pie%%c', 'é', 'pie é', 'title', 'titlex',
  'showData%%x', '12:34', 'a\r\nb', 'a\rb', '\t \t', '', 'accDescr\n{ multi\n line }', 'accDescr {unclosed', 'pie\u2028x', '"a\u2028b"', '#12 pie', '#', 'pie#3#4'];
write('fixtures/js/pele-tokens.json', {
  tokenize: peleTokenIn.map((src) => [src, peleTry(() => { const t = T.tokenize(src, TEST_TOKENS, 'test'); return { kinds: t.kinds, starts: t.starts, ends: t.ends }; })]),
  // Reader: expect pie, accept showData, expect ':' then NUM; the Chevrotain-style failure message otherwise.
  reader: ['pie:1', 'pie showData:2', 'pie', 'pie:x', 'pie::', 'x:1', 'pie showData', '\npie:1'].map((src) => [src, peleTry(() => {
    const r = new T.Reader(T.tokenize(src, TEST_TOKENS, 'test'), TEST_TOKENS, 'test');
    const out = [r.expect(0)];
    out.push(String(r.accept(1)));
    out.push(r.expect(2), r.expect(3));
    return out;
  })]),
  titleValue: ['title  My   Title', 'title', 'title\tx  y ', 'xtitle a', 'title\u00A0a  b'].map((s) => [s, T.titleValue(s)]),
  accTitleValue: ['accTitle: x  y', 'accTitle:', 'accTitle :\t a\t\tb'].map((s) => [s, T.accTitleValue(s)]),
  accDescrValue: ['accDescr: one  two', 'accDescr {\n  line one  \n\n\n  line two\n}', 'accDescr{a\u2028  b}', 'accDescr   {  x\r\n\r\n y  }',
    'accDescr {}', 'accDescr{\u00A0a\u00A0\n\u2029b}', 'accDescr {a\t\t b\r\r\nc}', 'accDescr:x', 'accDescr {  \n  }'].map((s) => [s, T.accDescrValue(s)]),
  stringValue: ['"abc"', '"a\\nb"', '"a\\"b"', "'x\\ty'", '"\\q"', '"\\0"', '"\\v\\b\\f\\r"', '""', '"\\\\"'].map((s) => [s, T.stringValue(s)]),
  locate: [['abc', 0], ['abc', 2], ['abc', 3], ['a\nbc\nd', 3], ['a\nbc\nd', 2], ['a\nbc\nd', 5], ['\n\n', 1], ['', 0], ['x\r\ny', 2]]
    .map(([src, at]) => [src, at, P.locate(src, at)]),
  syntaxError: [['pie', 'pie\nx', 4, 'Expecting a but found b.', false], ['xy', 'a\nb\nc', 2, '', true], ['t', 'abc', 1, 'detail', false]]
    .map(([type, src, at, detail, lexical]) => { const e = P.syntaxError(type, src, at, detail, lexical); return [type, src, at, detail, lexical, { message: e.message, code: e.code, line: e.line }]; }),
  wordAt: [['XYChart', 0, 'xychart'], ['xyCHART', 0, 'xychart'], ['xy', 0, 'xychart'], ['éa', 0, 'éa'], ['ÉA', 0, 'éa'], ['K', 0, 'k'],
    ['\u212A', 0, 'k'], ['x[', 0, 'x'], ['ab', 1, 'b'], ['a1', 0, 'a1'], ['A_', 0, 'a_'], ['', 0, '']].map(([s, at, w]) => [s, at, w, P.wordAt(s, at, w)]),
  fit: { titleRoom: P.titleRoom({ padding: 8 }), capWidth: P.capWidth({}, 480, 200, 30), fitWidth: P.fitWidth({}, 480, 200, (plot, narrow) => ({ svg: `${plot}|${narrow}`, width: plot, height: 1, links: [] })).svg },
});

// --- v3.3.5 (PORT-014): inputs for behaviour the older groups never looked at. Each row is one edit of an upstream example (or a
// document from upstream's tests), rendered by Node, with an assertion that the page shows the branch it is there for. The rows
// go into fixtures/diagrams/v335-manifest.json: {name, type, input, golden, card} with repo-relative paths; `card` is the chain
// card of the PORT-014 plan that turns the row green. The five drilldown examples and the three checkout-ledger examples
// (drilldowns, href, parentHref; PR change marks) are rows too. ---
{
  const SHAPES = {   // type: [example, node-like collection, relationship-like collection]
    architecture: ['web-app.architecture.json', 'components', 'connections'],
    workflow: ['agent-tool-call.workflow.json', 'nodes', 'edges'],
    sequence: ['cache-miss-request.sequence.json', 'participants', 'messages'],
    dataflow: ['product-analytics.dataflow.json', 'nodes', 'flows'],
    lifecycle: ['agent-run.lifecycle.json', 'states', 'transitions'],
    erd: ['orders.erd.json', 'entities', 'relationships'],
    tree: ['payment-platform.tree.json', 'nodes', null],
    class: ['payments.class.json', 'types', 'relationships'],
    timeline: ['payment-incident.timeline.json', 'events', 'lanes'],
    waterfall: ['checkout-request.waterfall.json', 'spans', null],
  };
  const rows = [];
  const SVG_OPEN = /<svg (?:data-layout-choice="[^"]*" )?viewBox=/;   // v3.5.0: a chosen layout names its strategy first
  const svgOf = (html) => { const at = html.search(SVG_OPEN); return html.slice(at, html.indexOf('</svg>', at)); };
  const has = (re) => (html) => re.test(svgOf(html));
  const script = (id) => (html) => html.includes(`<script id="${id}" type="application/json">{`);
  const add = (type, name, card, doc, reaches, what) => {
    const input = `tests/fixtures/diagrams/v335-${name}.${type}.json`, golden = `tests/goldens/v335-${name}.${type}-rendered.html`;
    write(`fixtures/diagrams/v335-${name}.${type}.json`, doc);
    render(type, path.join(ROOT, input), path.join(ROOT, golden));
    const html = fs.readFileSync(path.join(ROOT, golden), 'utf8');
    if (!reaches(html)) throw new Error(`v335-${name}.${type}: ${what}`);
    writeCheckerReport(path.join(ROOT, golden));
    rows.push({ name: `v335-${name}.${type}`, type, input, golden, card });
  };
  for (const [type, [file, nodes, rels]] of Object.entries(SHAPES)) {
    const change = ex(file);
    ['added', 'modified', 'removed'].forEach((status, i) => { if (change[nodes][i]) change[nodes][i].change = status; });
    if (rels && change[rels][0]) change[rels][0].change = 'added';
    add(type, 'change', 'C8', change, has(/ data-change="(?:added|modified|removed)"/), 'no change mark drawn');
    const emphasis = ex(file);
    emphasis[nodes][0].emphasis = true;
    if (rels) emphasis[rels][0].emphasis = true;
    add(type, 'emphasis', 'C8', emphasis, has(/ data-emphasis=/), 'no emphasis drawn');
    if (['architecture', 'workflow', 'sequence', 'dataflow', 'lifecycle'].includes(type)) {
      const explained = ex(file);
      explained[nodes][0].explanation = 'Why this element exists, in a sentence with <angle> & ampersand.';
      add(type, 'explanation', 'C8', explained, script('archify-explanations-data'), 'no EXPLANATIONS_DATA block');
    }
    if (['sequence', 'dataflow'].includes(type)) {
      const payload = ex(file);
      payload[rels][0].payload = { summary: 'Order <draft> & totals', contentType: 'application/json' };
      add(type, 'payload', 'C8', payload, script('archify-payloads-data'), 'no PAYLOADS_DATA block');
    }
    if (['tree', 'timeline', 'waterfall', 'lifecycle'].includes(type)) {
      const pages = ['all', 'hidden'].map((mode) => {
        // tree, timeline and waterfall draw a legend only for change marks (changeLegendEntries), so the mode needs them.
        const legend = type === 'lifecycle' ? ex(file) : structuredClone(change);
        legend.meta.legend = { ...(legend.meta.legend ?? {}), mode };
        let page;
        add(type, `legend-${mode}`, type === 'lifecycle' ? 'C3' : 'C8', legend, (html) => { page = html; return true; }, '');
        return page;
      });
      if (svgOf(pages[0]) === svgOf(pages[1])) throw new Error(`v335-legend.${type}: meta.legend.mode changes nothing`);
    }
  }
  for (const locale of ['ru', 'th']) {
    const doc = ex('orders.erd.json');
    doc.meta.locale = locale;
    add('erd', `locale-${locale}`, 'C5', doc, (html) => html.includes(`<html lang="${locale}"`), 'the page is not in that locale');
  }
  { const doc = ex('web-app.architecture.json'); doc.meta.feedback_links = false;
    add('architecture', 'no-feedback', 'C4', doc, (html) => !html.includes('<footer class="page-feedback'), 'the feedback footer is still there'); }
  { const doc = ex('agent-run.lifecycle.json'); doc.meta.legend = { entries: { final: { label: 'Finished' } } };
    add('lifecycle', 'legend-final', 'C3', doc, (html) => svgOf(html).includes('Finished'), 'the final legend entry is not drawn'); }
  // layout.mode "auto": T/architecture-aesthetic-composition.test.mjs:21-42 (a vertical spine) at both qualities, and an example
  // with its coordinates taken out.
  const spine = (quality) => ({
    schema_version: 1, diagram_type: 'architecture', meta: { title: 'Spine alignment', output: 'out.html', quality_profile: quality },
    layout: { mode: 'auto' },
    components: [
      { id: 'sdk', type: 'frontend', label: 'Python SDK', sublabel: 'Remote client' },
      { id: 'cli', type: 'frontend', label: 'CLI Runner', sublabel: 'Local dev' },
      { id: 'api', type: 'external', label: 'API Gateway', sublabel: 'Service' },
      { id: 'runtime', type: 'backend', label: 'Execution Runtime', sublabel: 'Plan · Dispatch · Commit' },
      { id: 'cache', type: 'database', label: 'Checkpoint DB', sublabel: 'SQLite' },
      { id: 'tasks', type: 'backend', label: 'Task Runner', sublabel: 'Retries' },
      { id: 'store', type: 'database', label: 'Store', sublabel: 'Key-value state' },
    ],
    connections: [
      { from: 'sdk', to: 'api', label: 'HTTP stream' },
      { from: 'cli', to: 'api', label: 'Start server' },
      { from: 'api', to: 'runtime', label: 'Load graph' },
      { from: 'runtime', to: 'cache', label: 'Save checkpoint' },
      { from: 'runtime', to: 'tasks', label: 'Dispatch', variant: 'emphasis' },
      { from: 'tasks', to: 'store', label: 'Read and write' },
    ],
  });
  const drawn = has(/ data-node-id="/);
  add('architecture', 'auto-spine-showcase', 'C13', spine('showcase'), drawn, 'nothing drawn');
  add('architecture', 'auto-spine-standard', 'C13', spine('standard'), drawn, 'nothing drawn');
  for (const [name, file, type, card] of [
    ['drilldown-overview', 'drilldown-overview.html', 'architecture', 'C8'], ['drilldown-platform', 'drilldown-platform.html', 'architecture', 'C8'],
    ['drilldown-integrations', 'drilldown-integrations.html', 'architecture', 'C8'], ['drilldown-api', 'drilldown-api-dataflow.html', 'dataflow', 'C8'],
    ['drilldown-api', 'drilldown-api-sequence.html', 'sequence', 'C8']]) {
    rows.push({ name: `${name}.${type}`, type, input: `upstream/examples/${name}.${type}.json`, golden: `upstream/examples/${file}`, card });
  }
  for (const type of ['architecture', 'erd', 'sequence']) {
    const golden = `tests/goldens/checkout-ledger.${type}-rendered.html`;
    render(type, path.join(EX, `checkout-ledger.${type}.json`), path.join(ROOT, golden));
    if (!has(/ data-change="/)(fs.readFileSync(path.join(ROOT, golden), 'utf8'))) throw new Error(`checkout-ledger.${type}: no change mark drawn`);
    writeCheckerReport(path.join(ROOT, golden));
    rows.push({ name: `checkout-ledger.${type}`, type, input: `upstream/examples/checkout-ledger.${type}.json`, golden, card: 'C8' });
  }
  // T/architecture-aesthetic-composition.test.mjs:53-83: lateral pendant subtrees beside the spine.
  add('architecture', 'auto-lateral', 'C13', {
    schema_version: 1, diagram_type: 'architecture', meta: { title: 'Lateral subtree', output: 'out.html', quality_profile: 'showcase' },
    layout: { mode: 'auto' },
    components: [
      { id: 'cfg', type: 'external', label: 'Config CLI', sublabel: 'Admin API' },
      { id: 'core', type: 'backend', label: 'Core Runtime', sublabel: 'Lifecycle' },
      { id: 'http', type: 'backend', label: 'HTTP App', sublabel: 'Routing chain' },
      { id: 'proxy', type: 'backend', label: 'Reverse Proxy', sublabel: 'Upstream pool' },
      { id: 'up', type: 'external', label: 'Upstream', sublabel: 'Origin' },
      { id: 'files', type: 'backend', label: 'File Server', sublabel: 'Static files' },
      { id: 'disk', type: 'database', label: 'Local Disk', sublabel: 'OS filesystem' },
      { id: 'tls', type: 'security', label: 'TLS Manager', sublabel: 'Handshake & certs' },
      { id: 'acme', type: 'external', label: 'ACME CA', sublabel: 'Certificate issuer' },
      { id: 'pki', type: 'security', label: 'Internal PKI', sublabel: 'Local CA' },
      { id: 'vault', type: 'database', label: 'Cert Storage', sublabel: 'Keys & PEM' },
    ],
    connections: [
      { from: 'cfg', to: 'core', label: 'Load JSON' },
      { from: 'core', to: 'http', label: 'Start HTTP' },
      { from: 'http', to: 'proxy', label: 'Route proxy', variant: 'emphasis' },
      { from: 'proxy', to: 'up', label: 'Forward', variant: 'emphasis' },
      { from: 'http', to: 'files', label: 'Serve files' },
      { from: 'files', to: 'disk', label: 'Read file' },
      { from: 'http', to: 'tls', label: 'Manage TLS domains', variant: 'security' },
      { from: 'tls', to: 'acme', label: 'Request ACME', variant: 'security' },
      { from: 'tls', to: 'pki', label: 'Sign internal', variant: 'security' },
      { from: 'tls', to: 'vault', label: 'Store certs' },
    ],
  }, drawn, 'nothing drawn');
  // T/dataflow-automatic-layout.test.mjs:44-66 pipeline(), with every `row` taken out: the automatic row assignment.
  add('dataflow', 'no-rows', 'C7', {
    schema_version: 1, diagram_type: 'dataflow', meta: { title: 'Request processing', output: 'diagram.html', quality_profile: 'showcase' },
    stages: ['Input', 'Prepare', 'Execute', 'Decode', 'Output'].map((label) => ({ label })),
    nodes: [
      { id: 'input', type: 'frontend', label: 'Configuration', stage: 0 },
      { id: 'prepare', type: 'backend', label: 'Invocation', stage: 1 },
      { id: 'task', type: 'backend', label: 'Task', stage: 2 },
      { id: 'provider', type: 'external', label: 'Provider', stage: 2 },
      { id: 'bytes', type: 'external', label: 'Log bytes', stage: 3 },
      { id: 'decoded', type: 'backend', label: 'Answer and status', stage: 3, sublabel: 'success / failed / timeout / cancelled' },
      { id: 'output', type: 'backend', label: 'Ordered results', stage: 4, sublabel: 'complete / partial / failed' },
      { id: 'archive', type: 'database', label: 'Archive', stage: 4 },
    ],
    flows: [
      ['input', 'prepare', 'configuration'], ['prepare', 'task', 'task input'], ['task', 'provider', 'command'], ['provider', 'bytes', 'log bytes'],
      ['bytes', 'decoded', 'decode'], ['task', 'decoded', 'timeout / cancellation'], ['decoded', 'output', 'answer'], ['output', 'archive', 'save mode'],
    ].map(([from, to, label], index) => ({ id: `f${index}`, from, to, label })),
  }, drawn, 'nothing drawn');
  write('fixtures/diagrams/v335-manifest.json', rows);
  // PORT-021 (C3): tools/v335-seeds/C3.json holds inputs that reach the v3.3.5 branches of tree, timeline, waterfall, class,
  // sequence and lifecycle no example reaches (each with its upstream source and a regex the drawn SVG must match). A page is
  // about 1 MB of template, so only the diagram's <svg> element is kept: ParityTests.V335_svg_is_byte_identical_to_upstream.
  const svgRows = [];
  const seedDir = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-c3-'));
  // Emptied first: a seed that moved between rendering and failing leaves no golden behind.
  for (const dir of ['v335-svg', 'v335-diagnostics', 'v350-svg', 'v350-diagnostics']) { fs.rmSync(out(`goldens/${dir}`), { recursive: true, force: true }); fs.mkdirSync(out(`goldens/${dir}`), { recursive: true }); }
  for (const seed of JSON.parse(fs.readFileSync(path.join(ROOT, 'tools/v335-seeds/C3.json'), 'utf8'))) {
    const input = `tests/fixtures/diagrams/v335-${seed.name}.${seed.type}.json`, svg = `tests/goldens/v335-svg/${seed.name}.${seed.type}.svg`;
    write(`fixtures/diagrams/v335-${seed.name}.${seed.type}.json`, seed.doc);
    const page = path.join(seedDir, 'page.html');
    render(seed.type, path.join(ROOT, input), page);
    const drawn = svgOf(fs.readFileSync(page, 'utf8'));
    if (drawn.search(SVG_OPEN) !== 0 || (seed.reach && !new RegExp(seed.reach).test(drawn))) throw new Error(`v335-${seed.name}.${seed.type}: branch not reached (${seed.source})`);
    fs.writeFileSync(path.join(ROOT, svg), `${drawn}</svg>\n`);
    svgRows.push({ name: `v335-${seed.name}.${seed.type}`, type: seed.type, input, svg, card: 'C3' });
  }
  // PORT-022 (C4) to PORT-026 (C8): the v335 seeds. A rendering seed joins the SVG rows. A rejected seed (`fails`, or C8's
  // `loadFails`) gets the real CLI's JSON receipt as its golden (ARCHIFY_DIAGNOSTIC_FORMAT=json under the scrubbed
  // environment), repair content and supportedFixes included (PORT-032 decision 10):
  // ParityTests.V335_architecture_diagnostics_match_upstream. `reach` is then a diagnostic code.
  // - C4: tools/v335-seeds/C4.json, architecture inputs without layout.mode "auto", picked by V8 coverage of the non-auto
  //   modules. PORT-031 (C13): tools/v335-seeds/C13.json (written by make-c13.mjs), the upstream examples as
  //   layout.mode "auto" first drafts; upstream rejects half of them.
  // - C5 (ERD, class), C6 (workflow), C7 (dataflow): picked by V8 coverage of the type's modules or taken from upstream's
  //   tests. A C6 seed with `warns: true` renders and keeps its receipt's warnings, compiled in process the way
  //   render-workflow.mjs does; its row is marked `ok: true`.
  // - C8: change marks, emphasis, drilldowns, explanations, payloads and legend modes in the ten renderers; an `evidence`
  //   seed rendered above.
  const diagnosticRows = [];
  const cliReceipt = (seed, input) => {
    try {
      execFileSync(process.execPath, [path.join(UP, `renderers/${seed.type}/render-${seed.type}.mjs`), path.join(ROOT, input), path.join(seedDir, 'page.html')],
        { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'] });
    } catch (e) {
      if (e.status !== 1 || !e.stderr) throw e;
      return JSON.parse(String(e.stderr)).diagnostics;
    }
    throw new Error(`${input}: the CLI rendered it (${seed.source})`);
  };
  // The warnings a renderer prints when it has written the file (architecture's route advisories).
  const cliWarnings = (seed, input) => {
    const r = spawnSync(process.execPath, [path.join(UP, `renderers/${seed.type}/render-${seed.type}.mjs`), path.join(ROOT, input), path.join(seedDir, 'page.html')],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, encoding: 'utf8' });
    if (r.status !== 0 || !r.stderr) throw new Error(`${input}: refused, or no warning (${seed.source})`);
    return JSON.parse(r.stderr).diagnostics;
  };
  const { compileWorkflow: compileWorkflowC6 } = await imp('renderers/workflow/workflow-compiler.mjs');
  const { loadDiagramWithBrandMarks: loadWorkflowC6 } = await imp('renderers/shared/cli.mjs');
  const v335Seeds = [
    ...['C4', 'C13'].flatMap(card => JSON.parse(fs.readFileSync(path.join(ROOT, `tools/v335-seeds/${card}.json`), 'utf8')).map(seed => ({ ...seed, card }))),
    ...c5Seeds.map(seed => ({ ...seed, card: 'C5' })),
    ...JSON.parse(fs.readFileSync(path.join(ROOT, 'tools/v335-seeds/C6.json'), 'utf8')).map(seed => ({ ...seed, card: 'C6' })),
    ...c7Seeds.map(seed => ({ ...seed, card: 'C7' })),
    ...c8Seeds.filter(seed => !seed.evidence).map(seed => ({ ...seed, card: 'C8' })),
    // PORT-050 (v3.5.0): tools/v350-seeds/<card>.json, card = the chain card of the PORT-049 plan that turns the row green
    // (README.md there). Same rows and manifests; the files are named v350-….
    ...fs.readdirSync(path.join(ROOT, 'tools/v350-seeds')).filter(f => f.endsWith('.json')).sort()
      .flatMap(f => JSON.parse(fs.readFileSync(path.join(ROOT, 'tools/v350-seeds', f), 'utf8')).map(seed => ({ ...seed, card: `v350 ${f.slice(0, -5)}`, era: 'v350' }))),
  ];
  // ClassMarkerDefinitionTests: Node's own <svg> of two hand-written inputs whose markers it leaves undefined (PORT-026).
  for (const name of ['class-bus-change-marker', 'class-legend-all-markers']) {
    const page = path.join(seedDir, 'page.html');
    render('class', out(`fixtures/diagrams/${name}.class.json`), page);
    fs.writeFileSync(out(`fixtures/diagrams/${name}.class.svg`), `${svgOf(fs.readFileSync(page, 'utf8'))}</svg>\n`);
  }
  for (const seed of v335Seeds) {
    const era = seed.era ?? 'v335', id = `${era}-${seed.name}.${seed.type}`, input = `tests/fixtures/diagrams/${id}.json`;
    write(`fixtures/diagrams/${id}.json`, seed.doc);
    if (!seed.fails && !seed.loadFails) {
      const svg = `tests/goldens/${era}-svg/${seed.name}.${seed.type}.svg`;
      const page = path.join(seedDir, 'page.html');
      render(seed.type, path.join(ROOT, input), page);
      const drawn = svgOf(fs.readFileSync(page, 'utf8'));
      if (drawn.search(SVG_OPEN) !== 0 || (!seed.warns && seed.reach && !new RegExp(seed.reach).test(drawn))) throw new Error(`${id}: branch not reached (${seed.source})`);
      fs.writeFileSync(path.join(ROOT, svg), `${drawn}</svg>\n`);
      svgRows.push({ name: id, type: seed.type, input, svg, card: seed.card });
      if (!seed.warns) continue;
    }
    let diagnostics;
    if (seed.warns && seed.type !== 'workflow') diagnostics = cliWarnings(seed, input);
    else if (seed.warns) {
      // Loaded with its brand marks and compiled as render-workflow.mjs:25 does, under the scrubbed environment.
      const { diagram: workflow } = await loadWorkflowC6({ rendererDir: path.join(UP, 'renderers/workflow'), diagramType: 'workflow', defaultExample: 'x.json',
        installProcessBoundary: false, argv: [process.execPath, 'render-workflow.mjs', path.join(ROOT, input), path.join(seedDir, 'page.html')] });
      const compiled = diag.withIsolatedDiagnosticRecording(() => compileWorkflowC6({ workflow, qualityProfile: cleanEnv.ARCHIFY_QUALITY_PROFILE || workflow.meta?.quality_profile }));
      if (!compiled.ok) throw new Error(`${id}: the CLI path rejects it (${seed.source})`);
      diagnostics = compiled.receipt.diagnostics;
      if (!diagnostics.length || diagnostics.some(({ severity }) => severity !== 'warning')) throw new Error(`${id}: no warning, or a non-warning (${seed.source})`);
    } else diagnostics = cliReceipt(seed, input);
    if (seed.reach && !diagnostics.some(({ code }) => new RegExp(seed.reach).test(code))) throw new Error(`${id}: expected diagnostic not reached (${seed.source})`);
    const golden = `tests/goldens/${era}-diagnostics/${seed.name}.${seed.type}.json`;
    write(golden.slice('tests/'.length), diagnostics);
    diagnosticRows.push({ name: id, type: seed.type, input, diagnostics: golden, card: seed.card, ...(seed.warns ? { ok: true } : {}) });
  }
  write('fixtures/diagrams/v335-diagnostics-manifest.json', diagnosticRows);
  fs.rmSync(seedDir, { recursive: true });
  write('fixtures/diagrams/v335-svg-manifest.json', svgRows);
  // The layout report of an automatic class placement (PORT-061): `layout`, `replay` and a half column.
  fs.writeFileSync(out('fixtures/diagrams/v350-place-compact.layout.json'), execFileSync(process.execPath, [path.join(UP, 'renderers/class/render-class.mjs'),
    out('fixtures/diagrams/v350-place-compact.class.json'), out('goldens/v350-place-compact.layout.html'), '--layout-json'], { encoding: 'utf8', env: cleanEnv, stdio: ['ignore', 'pipe', 'pipe'] }));
  // The DIAGNOSIS blocks stay only for an architecture with meta.repository: the evidence goldens above are that pair.
  for (const [type, kept] of [['architecture', true], ['workflow', false]]) {
    if (fs.readFileSync(out(`goldens/${type}.evidence-rendered.html`), 'utf8').includes('id="code-analysis-dialog"') !== kept) throw new Error(`${type}.evidence: DIAGNOSIS blocks ${kept ? 'missing' : 'kept'}`);
  }
  // The notices block every page carries (Decision 3): its length and digest, so the port's embedded copy is checked against Node's.
  const { softwareNoticesHtml } = await imp('renderers/shared/software-notices.mjs');
  write('fixtures/js/software-notices.json', { length: Buffer.byteLength(softwareNoticesHtml), sha256: crypto.createHash('sha256').update(softwareNoticesHtml).digest('hex') });
}
// --- PORT-009 explainer: Unicode property tables, then tools/explainer-seeds/<group>.json -> tests/goldens/explainer/<group>/<name>.<json|html>
// (layout: tools/explainer-seeds/README.md) ---
// The regex classes the explainer modules use, as inclusive [first, last] code point ranges over 0..0x10FFFF, read from V8.
// JsTextTests.Unicode_properties_match_V8 checks Js.IsSpace, IsLatin, IsLetter, IsNumber and IsHan against every code point.
const unicodeRanges = (re) => {
  const ranges = [];
  for (let cp = 0; cp <= 0x10FFFF; cp++) {
    if (!re.test(String.fromCodePoint(cp))) continue;
    if (ranges.length && ranges.at(-1)[1] === cp - 1) ranges.at(-1)[1] = cp; else ranges.push([cp, cp]);
  }
  return ranges;
};
write('fixtures/js/unicode-props.json', {
  space: unicodeRanges(/^\s$/u), latin: unicodeRanges(/^\p{Script=Latin}$/u), letter: unicodeRanges(/^\p{L}$/u), number: unicodeRanges(/^\p{N}$/u),
  han: unicodeRanges(/^\p{Script=Han}$/u),
  pictographic: unicodeRanges(/^\p{Extended_Pictographic}$/u), regionalIndicator: unicodeRanges(/^\p{Regional_Indicator}$/u), emojiModifier: unicodeRanges(/^\p{Emoji_Modifier}$/u),
});
// The seed runner, as children with the scrubbed environment: Node's oracle writes the goldens, the corrected oracle (Decisions 2 and 3)
// writes a scratch tree, and each of its files that differs lands beside the Node golden as <name>.fixed.<ext>.
fs.rmSync(out('goldens/explainer'), { recursive: true, force: true });   // a renamed or removed seed leaves no stale golden
const explainerRunner = path.join(ROOT, 'tools', 'explainer-seeds', 'run.mjs');
const runExplainerSeeds = (oracle, dir) => execFileSync(process.execPath, [explainerRunner, '--oracle', oracle, '--out', dir], { env: cleanEnv, stdio: 'inherit' });
runExplainerSeeds('node', out('goldens/explainer'));
const explainerFixed = fs.mkdtempSync(path.join(os.tmpdir(), 'axs-fixed-out-'));
try {
  runExplainerSeeds('fixed', explainerFixed);
  for (const rel of fs.readdirSync(explainerFixed, { recursive: true }).filter((rel) => fs.statSync(path.join(explainerFixed, rel)).isFile()).sort()) {
    const node = out(path.join('goldens/explainer', rel)), fixed = fs.readFileSync(path.join(explainerFixed, rel));
    if (!fs.existsSync(node)) throw new Error(`fixed oracle wrote ${rel}, Node did not`);
    if (!fixed.equals(fs.readFileSync(node))) fs.writeFileSync(node.replace(/\.(json|html)$/, '.fixed.$1'), fixed);
  }
} finally {
  fs.rmSync(explainerFixed, { recursive: true, force: true });
}
console.log('fixtures captured');
