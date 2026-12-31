// PORT-051: rows for the shared drawing modules of v3.5.0 (tests/fixtures/js/drawing.json, SharedDrawingTests.cs). capture-fixtures.mjs
// calls drawingRows with its importer. `node tools/drawing-rows.mjs --all <file>` writes every node and text of the example and fixture
// diagrams instead of the thinned set; the same test reads that file when it is there (SharedDrawingTests.Rows).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = path.resolve(fileURLToPath(import.meta.url), '..', '..');
const fin = (value) => (typeof value === 'number' && !Number.isFinite(value) ? String(value) : value);
const COLLECTIONS = ['components', 'nodes', 'participants', 'states'];

// A fixed pseudo-random sequence: the rows must be the same on every run.
function sequence(seed) {
  let state = seed;
  return (n) => { state = (state * 1103515245 + 12345) % 2147483648; return Math.floor(state / 65536) % n; };
}

function corpus() {
  const nodes = [], texts = new Set();
  const visit = (value) => {
    if (typeof value === 'string') { if (value.length > 1 && value.length < 700) texts.add(value); return; }
    if (value && typeof value === 'object') Object.values(value).forEach(visit);
  };
  for (const dir of ['upstream/examples', 'tests/fixtures/diagrams']) {
    for (const file of fs.readdirSync(path.join(ROOT, dir)).filter((name) => /\.(architecture|workflow|sequence|dataflow|lifecycle|erd|class|tree|timeline)\.json$/.test(name)).sort()) {
      let diagram;
      try { diagram = JSON.parse(fs.readFileSync(path.join(ROOT, dir, file), 'utf8')); } catch { continue; }
      visit(diagram);
      for (const key of COLLECTIONS) for (const node of Array.isArray(diagram?.[key]) ? diagram[key] : []) {
        if (typeof node?.label === 'string' && typeof node.id === 'string') nodes.push(node);
      }
    }
  }
  return { nodes, texts: [...texts] };
}

export async function drawingRows(imp, { all = false } = {}) {
  const shared = (name) => imp(`renderers/shared/${name}.mjs`);
  const [g, ah, cs, cm, ut, sem, st, tf, wl, nc, ncs, lg, ed, bm, dg] = await Promise.all(['geometry', 'arrowhead', 'connector-style', 'change-marks', 'utils',
    'svg-semantics', 'svg-tags', 'text-fit', 'wrapped-lines', 'node-card', 'node-card-style', 'legend', 'element-details', 'brand-marks', 'diagnostics'].map(shared));
  const { nodes: corpusNodes, texts: corpusTexts } = corpus();

  // --- geometry ---
  const next = sequence(51);
  const line = (...values) => values.map(fin).join(' ');
  const coordinates = [-20, 0, 0.5, 10, 10.00005, 19.99995, 20, 30, 40, 40.0001, 55, 60.25, 100];
  const pick = () => coordinates[next(coordinates.length)];
  const segmentRows = [];
  for (let i = 0; i < 900; i += 1) {
    const start = [pick(), pick()], end = [pick(), pick()];
    if (i % 3 === 0) end[0] = start[0]; else if (i % 3 === 1) end[1] = start[1];
    const rect = { x: pick(), y: pick(), width: [0, 0.5, 1, 20, 40][next(5)], height: [0, 0.5, 1, 20, 40][next(5)] };
    const limit = [0, 0.00005, 0.0001, 4, 8, 25][next(6)];
    const segment = { start, end };
    segmentRows.push(line(...start, ...end, rect.x, rect.y, rect.width, rect.height, limit,
      g.segmentRectClearanceWithin(segment, rect, limit), g.segmentIntersectsRect(segment, rect), g.segmentIntersectsRect(segment, rect, limit)));
  }
  const polylines = [[[0, 0], [100, 0], [100, 100]], [[0, 0], [100, 0], [100, 22]], [[0, 0], [100, 0], [100, 6]], [[0, 0], [40, 0], [40, 40], [80, 40], [80, 80]], [[0, 0], [33.3333, 66.6667], [100, 0]],
    [[0, 0], [60, 0], [60, 1.5], [120, 1.5]], [[0, 0], [50, 0], [50, 0], [50, 30]], [[0, 0], [10, 0]], [[12.345678, 0.1], [12.345678, 99.9], [3, 99.9]], [[0, 0], [100, 0], [100, 14], [140, 14]]];
  const clamps = [0.5, 0.3, { segment: 0.48, approach: 20 }, { segment: 0.5, approach: 0 }, { segment: 0.48, approach: 5 }];
  const box = (id, x, y, width, height) => ({ id, x, y, width, height, cx: x + width / 2, cy: y + height / 2 });
  const [left, right, below] = [box('l', 0, 0, 100, 60), box('r', 200, 18, 100, 60), box('b', 20, 200, 100, 60)];
  const facing = [];
  for (const maxDelta of [undefined, 16, 24, 8]) for (const delta of [0, 7.5, 10, 16, 18, 20, 24]) {
    facing.push([maxDelta ?? null, delta, 'h', g.alignAutomaticFacingPorts({ from: 'l', to: 'r' }, left, right, [100, 30], [200, 30 + delta], 'right', 'left', undefined, maxDelta === undefined ? {} : { maxDelta })]);
    facing.push([maxDelta ?? null, delta, 'v', g.alignAutomaticFacingPorts({ from: 'l', to: 'b' }, left, below, [50, 60], [50 + delta, 200], 'bottom', 'top', { to: [1, 1] }, maxDelta === undefined ? {} : { maxDelta })]);
  }
  const tieBoxes = [box('hub', 200, 200, 120, 80), box('n1', 0, 0, 80, 40), box('n2', 0, 120, 80, 40)];
  const tieRelations = [
    [{ from: 'n1', to: 'hub', id: 'b', rank: 1 }, { from: 'n1', to: 'hub', id: 'a', rank: 2 }, { from: 'n2', to: 'hub', id: 'c' }, { from: 'n1', to: 'hub', id: 'd', rank: 0 }],
    [{ from: 'n1', to: 'hub', label: 'z' }, { from: 'n1', to: 'hub', label: 'a' }],
  ];
  const byRank = (a, b) => (a.rank ?? 0) - (b.rank ?? 0);
  const ties = tieRelations.flatMap((relations) => [false, true].map((compare) => {
    const ports = g.automaticPortSpread(relations, new Map(tieBoxes.map((b) => [b.id, b])), compare ? { compareTies: byRank } : {});
    return [relations, compare, relations.map((relation) => { const p = ports.get(relation); return p ? [p.from ?? null, p.to ?? null] : null; })];
  }));
  const routePairs = [
    [[[0, 0], [100, 0], [100, 50]], [[200, 50], [200, 0], [50, 0]]], [[[0, 0], [100, 0]], [[0, 0], [100, 0]]], [[[100, 80], [100, 10]], [[0, 40], [100, 40], [100, 90]]], [[[0, 0]], [[0, 0], [1, 1]]],
    [[[0, 0], [60, 0], [60, 40], [120, 40], [120, 0], [0, 0]], [[90, 0], [10, 0]]], [[[0, 0], [30, 30]], [[30, 30], [0, 0]]], [[[0, 0], [30, 0], [30, 20], [50, 20], [50, 0], [90, 0]], [[100, 0], [0, 0]]],
    [[[0, 0], [30, 0], [30, 20], [0.00005, 20], [0.00005, 0], [30.00005, 0]], [[100, 0], [0, 0]]], [[[0, 0], [50, 0], [50.00005, 0], [100, 0]], [[100, 0], [0, 0]]],
  ];
  const reversed = routePairs.map(([a, b]) => { const out = g.reversedEntryOverlaps(a, b); return [a, b, out, g.sameReversedEntrySpan(out[0], out[0]), g.sameReversedEntrySpan(out[0], out[1] ?? null)]; });
  const labelRelations = () => [{ from: 'a', to: 'b', label: 'reads', pts: [[0, 0], [200, 0]] }, { id: 'other', from: 'c', to: 'd', pts: [[0, 50], [200, 50]] }];
  const labelClearance = [[null, true], [null, false], ['standard', false], ['showcase', false], ['showcase', true], ['', false]].map(([profile, showcaseOnly]) => {
    const relations = labelRelations(), diagnostics = [];
    const labels = [{ relation: relations[0], relationIndex: 0, label: 'reads', x: 80, y: 36, width: 40, height: 12, lx: 100, ly: 46 }];
    const problems = dg.withIsolatedDiagnosticRecording(() => g.cleanLabelRouteClearanceProblems({ relations, labels, endpointIds: new Set(['a', 'b', 'c', 'd']), pathFor: (r) => ({ points: r.pts }),
      diagramType: 'dataflow', relationCollection: 'flows', profile: profile ?? undefined, profileIsAuthoritative: true, showcaseOnly }), { capture: true, diagnostics });
    return [profile, showcaseOnly, { problems, diagnostics }];
  });
  const controls = [{}, { labelAt: [1, 2], labelDx: 3 }, { labelAt: null, labelDy: 1 }, { labelDx: 0, labelDy: 0, labelSegment: 2 }, { labelSegment: 0 }];
  const geometry = {
    segments: segmentRows,
    rounded: polylines.flatMap((points) => clamps.flatMap((clamp) => [12, 8].map((radius) => [points, radius, clamp, g.roundedPath(points, radius, clamp), g.roundedPathSegments(points, radius, clamp)]))),
    facing, ties, tieBoxes, reversed, labelClearance,
    controls: controls.flatMap((edge) => [2, 3].map((count) => [edge, count, g.labelPlacementControls(edge, Array(count).fill([0, 0]))])),
    visualKind: [...Object.keys(g.NODE_TONE_KIND), 'pink', '', undefined].map((tone) => [{ type: 'backend', tone }, g.nodeVisualKind({ type: 'backend', tone })]),
    clearancePx: g.NUMERIC_CLEARANCE_PX,
  };

  // --- arrowhead and connector-style ---
  const markerOut = (marker) => (marker ? { points: marker.points, bounds: marker.bounds } : null);
  const ends = [[[100, 50], [0, 50], 1.5], [[10, 10], [0, 0], 2], [[5, 5], [5, 5], 1], [[0.1, 0.2], [-7.3, 9.9], 1.25], [[0, 0], [0, -30], 1]];
  const anchors = [[0, 0], [0, 40], [60, 100], [200, 0], [200, 90]];
  const scenes = [
    [[[0, 0], [60, 0], [60, 80]], [[0, 0], [120, 0], [120, 80]]],
    [[[0, 0], [60, 0], [60, 80]], [[0, 0], [60, 0], [60, -80]], [[0, 0], [200, 0]]],
    [[[0, 0], [60, 0], [60, 80]], [[0, 0], [60, 0], [60, -80]], [[0, 0], [90, 0], [90, 80]], [[0, 0], [120, 0], [120, 80]], [[0, 0], [150, 0], [150, -80]]],
    [[[0, 0], [60, 0], [60, 80], [200, 80]], [[0, 160], [60, 160], [60, 80], [200, 80]]],
    [[[0, 0], [3, 0], [3, 80]], [[0, 0], [100, 0]]], [[[0, 0], [100, 0]], [[0, 0], [60, 0]]], [[[0, 0], [100, 0]], [[0, 0], [100, 0]]], [[[0, 0]], [[0, 0], [50, 0]]],
    [[[0, 0], [60, 0], [60, 80]], [[0.001, 0], [60, 0], [60, -80]]], [[[0, 0], [30, 0], [60, 0], [60, 80]], [[0, 0], [60, 0], [100, 0]]],
    [[[0, 0], [60, 0], [60, 80]], [[200, 0], [0, 0]], [[0, 5], [90, 5]]], [[[0, 0], [30, 0], [30, 0], [60, 0], [60, 80]], [[0, 0], [90, 0], [90, 80]]], [[[0, 0], [14, 0], [14, 80]], [[0, 0], [90, 0]]],
  ].map((routes, index) => routes.map((points, k) => ({ points, tone: ['default', 'emphasis', 'security'][index % 2 ? k % 3 : 0], key: String(k) })));
  for (let i = 0; i < 60; i += 1) {
    scenes.push(Array.from({ length: 2 + next(5) }, (_, k) => {
      const start = anchors[next(2)], end = anchors[2 + next(3)], x = [20, 20, 45, 90][next(4)];
      const route = { points: [start, [x, start[1]], [x, end[1]], end], tone: ['default', 'emphasis'][next(4) ? 0 : 1], key: String(k) };
      if (i % 7 === 0) route.radius = 6;
      if (i % 11 === 0) route.clamp = 0.5;
      return route;
    }));
  }
  const connector = {
    polygon: ah.CHEVRON_POLYGON,
    chevron: ends.map(([tip, before, stroke]) => [tip, before, stroke, markerOut(ah.chevronArrowhead(tip, before, stroke)), markerOut(ah.arrowheadTriangle(tip, before, stroke))]),
    corners: polylines.map((points) => [points, cs.connectorPath(points), cs.connectorPathSegments(points), cs.connectorCornerRadius(points), cs.connectorCornerRadius(points, 8, 0.5)]),
    markers: [cs.chevronMarkerShape('default'), cs.portMarkerId('x'), cs.portMarkerDefinitions(), cs.portMarkerDefinitions(['change-added'])],
    tones: ['arrowhead', 'arrowhead-fixed', 'arrowhead-emphasis', 'arrowhead-security-fixed', 'arrowhead-dashed', 'arrowhead-change-added', 'arrowhead-change-gone', 'other', undefined].map((id) => [id ?? null, cs.markerTone(id)]),
    scenes: scenes.map((routes) => {
      const junctions = cs.connectorJunctions(routes), dots = cs.portDotRoutes([null, ...routes]);
      return [routes, [...dots], cs.renderConnectorJunctions(junctions), routes.map((_, index) => cs.portMarkerAttr(dots, index, 'arrowhead-emphasis')).join('|')];
    }),
    painted: cs.renderConnectorJunctions(cs.connectorJunctions(scenes[0]).map((junction) => ({ ...junction, className: 'x y', attrs: 'data-a="1"' })), '  '),
    pills: [[22, 'default'], [14.33, 'security'], [27, 'odd'], [10, undefined]].map(([height, variant]) => [height, variant ?? null, cs.edgeLabelPillAttrs(height, variant)]),
  };

  // --- definitions, sigils, cards, change marks, svg helpers ---
  const reviewOf = (nodes, edges = []) => cm.changeReviewFor({ nodes, edges });
  const reviews = [reviewOf([{ id: 'a' }]), reviewOf([{ id: 'a', change: 'added' }]), reviewOf([{ id: 'a' }], [{ from: 'a', to: 'b', emphasis: true }]), reviewOf([{ id: 'a', change: 'removed' }], [{ from: 'a', to: 'b', emphasis: true }])];
  const icons = [...fs.readFileSync('C:/projects/archify/archify/renderers/shared/utils.mjs', 'utf8').matchAll(/^ {2}(\w+): `</gm)].map((m) => m[1]);
  const dots = ['blue', ' Green ', 'RED', 'yellow', 'purple', 'gray', 'grey', 'cyan', 'pink', ''];
  const numericNames = ['x', 'd', 'values', 'z', 'class', 'viewbox', 'stddeviation', 'k4', 'id'];
  const numbers = ['1 2', 'MNaN', '-Infinity', 'undefined', '1e999', 'M1e400,2', 'nan', 'L 10 20', '', '1e-999', '.5e3', 'Infinity1'];
  const svg = {
    definitions: [[false, null], [true, null], [true, [8, 5.6]], [false, [12, 8.4]]].map(([connectorFlag, fixedMarkerSize]) => [connectorFlag, fixedMarkerSize, ut.renderDefinitions('<x/>', { connector: connectorFlag, fixedMarkerSize })]),
    sigils: icons.flatMap((icon, i) => [[icon, ut.renderSemanticSigil('backend', { x: 1.5, y: 2, icon, badgeSize: 18 + i % 3 * 3, ...(i % 2 ? { tone: 'database' } : {}) }), ut.renderSemanticSigil('backend', { x: 0, y: 0, icon })]]),
    cards: dots.map((dot) => [dot, ut.renderCards([{ dot, title: 'T', items: ['i'] }])]),
    changeMarkers: reviews.flatMap((review, index) => [true, false].map((flag) => [index, flag, cm.changeMarkerDefinitions(review, { connector: flag })])),
    badgeClearance: cm.NODE_BADGE_CLEARANCE,
    clip: [[{ width: 100.333, height: 40 }, { width: 60, height: 22 }], [{ width: 50, height: 14 }, { width: 50, height: 14 }]].flatMap(([size, read]) => [undefined, { x: 0, y: 0 }, { x: 0, y: -3.5 }, { x: 4, y: 0 }].map((offset) => [size, read, offset ?? null, sem.readLabelClipAttr(size, read, offset)])),
    pill: [[{ x: 1.25, y: -2, width: 100.333, height: 40 }, { width: 60, height: 22.5 }]].map(([rect, read]) => [rect, read, sem.readLabelPillAttr(rect, read)]),
    numeric: ['rect', 'fecolormatrix', 'fepointlight'].flatMap((element) => numericNames.map((name) => [element, name, st.isNumericSvgAttribute(element, name)])),
    nonFinite: numbers.map((value) => [value, st.hasNonFiniteSvgNumber(value)]),
    styles: [ncs.nodeCardStyle(), ncs.adaptiveGridStyle(), ncs.workflowCraftStyle(), ncs.GRID_CRAFT_ATTR, ncs.WORKFLOW_CRAFT_ATTR],
  };

  // --- unicode properties the scanners of WrappedLines and TextFit use, as ranges ---
  const ranges = (regex) => { const out = []; let start = -1; for (let cp = 0; cp <= 0x110000; cp += 1) { const ok = cp <= 0x10FFFF && regex.test(String.fromCodePoint(cp)); if (ok && start < 0) start = cp; if (!ok && start >= 0) { out.push(`${start}-${cp - 1}`); start = -1; } } return out.join(' '); };
  const unicode = { decimal: ranges(/^\p{Nd}$/u), punctuation: ranges(/^\p{P}$/u),
    unspaced: ranges(/^[\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}\p{Script=Thai}\p{Script=Lao}\p{Script=Khmer}\p{Script=Myanmar}\u3000-\u30ff\uff70\uff9e\uff9f]$/u),
    kanaHangul: ranges(/^[\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Hangul}]$/u) };

  // --- text-fit and node-card ---
  const fonts = [
    { labelPreferred: 12.5, labelMinimum: 8.5, sublabelPreferred: 9.5, sublabelMinimum: 8, tagPreferred: 8, tagMinimum: 7, step: 8 },
    { labelPreferred: 11.5, labelMinimum: 8, sublabelPreferred: 9, sublabelMinimum: 7, tagPreferred: 7, tagMinimum: 6.5, step: 7.5 },
  ];
  const options = [{}, { alignRows: true }, { maxTileScale: 0.75, wrapTitle: true }, { spaciousTile: true }, { spaciousTile: 30 }, { drilldowns: [] }, { icon: 'none' }, { wrapTitle: true }, { spaciousTile: 32 }];
  const sizes = [[120, 60], [150, 64], [96, 44], [180, 72], [110, 30], [200, 84], [140, 52], [60, 36], [118, 58], [160, 61]];
  const extras = [{}, { step: '03' }, { change: 'added' }, { tone: 'violet' }, { brand: 'github' }, { change: 'removed', tone: 'cyan' }, { step: '1', change: 'modified' }, { tag: 'v2' },
    { drilldowns: [{ href: 'a.html', label: 'A' }] }, { drilldowns: [{ href: 'a.html', label: 'A' }, { href: 'b.html?x=1', label: 'B' }] }, { icon: 'key' }, { sublabel: undefined, tag: undefined }];
  const rowOut = (r) => (r ? [r.x ?? 0, r.y ?? 0, r.text, r.font, fin(r.limit), r.advance, r.preferredWidth, r.length, r.parts ?? null, r.leading ?? 0] : null);
  const layoutOut = (l) => [[l.rows.title, l.rows.sublabel, l.rows.tag, l.rows.step].map(rowOut), [l.sigil.icon ?? null, l.sigil.badgeSize, l.sigil.x, l.sigil.y, l.sigil.titleAnchor === true],
    l.lines, l.fits, l.drilldowns, l.drilldownOffset, l.topInset, l.secondaryInset];
  const seen = new Map(), cards = [];
  const draws = [{}, { rx: 10, changeFontSize: 10 }, { extra: '<e/>', fill: 'c-x', accent: 't-x', stepDetail: 'context' }];
  const addCard = async (node, fontIndex, optionIndex, i, accept = () => true) => {
    await bm.prepareDiagramBrandMarks('workflow', { nodes: [node] });
    const layout = tf.nodeLabelLayout(node, fonts[fontIndex], options[optionIndex]);
    if (!accept(layout)) return;
    const other = i % 4 === 1, draw = draws[i % draws.length];
    const review = reviewOf(other ? [node, { id: 'other', change: 'added' }] : [node]);
    cards.push([node, fontIndex, optionIndex, layoutOut(layout), other, draw, i % 13, nc.renderNodeCard(node, layout, { meta: {}, context: 'Lane A', changeReview: review, animationStep: i % 13, ...draw })]);
  };
  // Branches no authored node reaches: a wrapped title, the paired row of a very short card, a brand mark beside a drilldown on a
  // short card, a change badge over or beside the title, both spacious tiles, `change: "unchanged"`, astral text.
  const wide = { label: 'Processing gateway', sublabel: 'queue' };
  const hand = [
    [{ ...wide }, 118, 60, [2, 7]], [{ ...wide, change: 'unchanged' }, 118, 60, [7]], [{ ...wide, change: 'added' }, 118, 60, [7]], [{ ...wide, label: '\u8ba2\u5355 \u5904\u7406\u670d\u52a1\u7f51\u5173\u4e2d\u5fc3' }, 100, 64, [2, 7]],
    [{ ...wide, tag: 'v2' }, 118, 28, [0, 1, 7]], [{ ...wide, tag: 'v2', change: 'added' }, 118, 24, [0]], [{ label: 'API', change: 'removed' }, 90, 20, [0]], [{ label: 'A long unbroken-title-for-this-card', change: 'modified' }, 120, 40, [0, 6]],
    [{ ...wide, brand: 'github', drilldowns: [{ href: 'a.html', label: 'A' }] }, 150, 36, [0]], [{ ...wide, brand: 'github', change: 'added' }, 150, 64, [0, 3]], [{ ...wide, tag: 'v2' }, 200, 84, [3, 4, 8]],
    [{ ...wide }, 200, 84, [3, 4, 8]], [{ label: 'Gateway' }, 150, 62, [3, 4, 8]], [{ ...wide, step: '12' }, 150, 64, [0, 6]], [{ label: '\ud83d\ude80 Deploy', sublabel: '\ud83d\udc68\u200d\ud83d\udc69\u200d\ud83d\udc67 & <b>' }, 100, 56, [0, 1]],
  ];
  let count = 0;
  for (const [fields, width, height, optionIndexes] of hand) for (const optionIndex of optionIndexes) for (const fontIndex of [0, 1]) {
    await addCard({ id: `hand-${count}`, type: 'backend', ...fields, x: 40, y: 30, width, height }, fontIndex, optionIndex, count);
    count += 1;
  }
  for (const authored of corpusNodes) {
    for (let k = 0; k < (all ? 2 : 6); k += 1) {
      const i = count; count += 1;
      const [width, height] = sizes[i % sizes.length];
      const { id, label, sublabel, tag, type, href, icon } = authored;
      const node = JSON.parse(JSON.stringify({ id, type, label, sublabel, tag, icon, href, ...extras[(i >> 1) % extras.length], x: 40 + i % 5 * 10.5, y: 30, width, height }));
      const [fontIndex, optionIndex] = [i % 2, (i >> 3) % options.length];
      await addCard(node, fontIndex, optionIndex, i, (layout) => {
        const signature = JSON.stringify([optionIndex, node.step !== undefined, node.change ?? '', node.tone ?? '', !!node.brand, layout.lines, layout.drilldowns.length, layout.sigil.titleAnchor === true,
        !!layout.rows.title.parts, layout.rows.title.length !== null]);
        if (all) return true;
        if (seen.has(signature) || cards.length >= 220) return false;
        return !!seen.set(signature, 1);
      });
    }
  }
  const handTexts = ['', 'Orders API', 'mmmm WWWW @%', 'ill jill .,:!|', '订单服务', 'e\u0301te\u0301 na\u00efve', '\ud83d\udc68\u200d\ud83d\udc69\u200d\ud83d\udc67 family', 'ORDER-Processing_service'];
  const text = {
    fonts, options, cards,
    widths: handTexts.map((t) => [t, tf.cardTextWidth(t, 11), rowOut(tf.fitCardText(t, 60, 12, 8)), rowOut(tf.fitCardText(t, Infinity, 12, 8))]),
    lineLayouts: [13, 14, 22, 30, 32, 38, 54, 70].flatMap((height) => [[false, false], [true, false], [true, true]].map(([sublabel, tag]) => { const l = tf.cardLineLayout(height, sublabel, tag); return [height, sublabel, tag, l.compact, l.lines, l.scale, l.baselines, l.fits]; })),
    twoLines: ['Order processing service', 'Order  processing', 'a b', 'Order (processing) now', 'Order \u2014 processing gateway', 'Unbroken', 'Payments and settlement reconciliation'].flatMap((t) => [60, 90, 120].map((limit) =>
      [t, limit, rowOut(tf.twoLineText({ x: 5, y: 6, ...tf.fitCardText(t, limit, 11.5, 8) }, 11.5, 10.5, 11.5, /\s+/gu))])),
  };

  // --- wrapped-lines ---
  const wrapTexts = ['', 'Orders API', 'Customer order processing and settlement service', 'GET /api/v2/orders/{id}/items?expand=true', '../config/app.settings.json and .env', 'src/components/OrderProcessingController.ts',
    'HTTPServerRequestHandlerFactory', 'snake_case_identifier_that_is_long', 'kebab-case-identifier-that-is-long', '订单处理服务（同步）与库存管理', '用户登录后，系统会校验令牌并返回结果。', '调用 /api/orders 接口获取 3 个订单',
    '共 12.5 万条记录，处理耗时 30 秒', '《用户手册》第一章：快速开始', '「注文」を処理する決済サービス', 'データベース接続プール', '주문 처리 서비스와 재고 관리', 'ระบบประมวลผลคำสั่งซื้อ', 'ລະບົບປະມວນຜົນຄໍາສັ່ງ', 'ប្រព័ន្ធដំណើរការ', 'မှာယူမှုစနစ်',
    '\ud83d\udc68\u200d\ud83d\udc69\u200d\ud83d\udc67 family \ud83c\uddf3\ud83c\uddf1 flags 1\ufe0f\u20e3 keycap', 'Vie\u0323\u0302t Nam cu\u0309a ho\u0323c', 'Größenänderung überprüfen', 'Обработка заказов и платежей', 'مراجعة الطلبات والدفع', 'don’t split the user’s words',
    '/authenticate', '调用 /authenticate 接口', 'OrderProcessingControllerFactoryBeanDefinitionRegistryPostProcessor', 'one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen',
    'データ_ベース 接続', 'テスト_1 と api_テスト', '数据_库 数据_1', 'ราคา๑๒บาท', 'a/b/c/d/e/f', '//double//slash//path', 'v1.2.3-beta.4', 'trailing space ', '  leading', 'line one\nline two', '(parenthetical note) [and brackets]', '重试 3 次后写入死信队列 dead-letter-queue 并告警', '𠮷野家的订单', 'x'.repeat(60), '处理'.repeat(40),
    'The quick brown fox jumps over the lazy dog near the river bank. '.repeat(9), '系统会在每天凌晨执行数据同步任务，'.repeat(32)];
  const used = all ? [...new Set([...wrapTexts, ...corpusTexts])] : wrapTexts;
  const words = new Intl.Segmenter('und', { granularity: 'word' });
  const captions = [];
  for (const [i, label] of [...wrapTexts.slice(1, 12), ...wrapTexts.slice(-13, -9), wrapTexts.at(-6), wrapTexts.at(-3)].entries()) for (const [k, option] of [{}, { wrap: false }, { spacious: true }, { wrapUnits: 16, preferredUnits: 12 }, { spacious: true, wrapUnits: 16 }].entries()) {
    const edge = { from: 'a', to: 'b', label, ...((i + k) % 3 ? {} : { change: 'added' }) };
    const caption = wl.edgeCaptionBox(edge, [100.5, 60], option);
    captions.push([edge, option, [caption.x, caption.y, caption.width, caption.height, caption.lx, caption.ly, caption.parts, caption.leading ?? null], wl.edgeCaptionText(edge, caption, caption.leading)]);
  }
  const wrapped = {
    lines: used.map((t) => [t, [55, 95, 160].flatMap((width) => [wl.balancedLines(t, width, 11), wl.balancedLines(t, width, 11, words)]), wl.stationLines(t), wl.stationLines(t, 12), wl.identifierLines(t, 10), wl.identifierLines(t, 16, 2)]),
    words: used.filter((t) => /[\p{Script=Han}\p{Script=Hiragana}\p{Script=Katakana}\p{Script=Thai}\p{Script=Lao}\p{Script=Khmer}\p{Script=Myanmar}]/u.test(t)).map((t) => [t, [...words.segment(t)].map((s) => s.segment)]),
    captions,
    spans: [[[], ''], [['one <b>'], 'P'], [['one', 'two & three'], 'P'], [['a', 'b', 'c'], '']].map(([lines, prefix]) => [lines, prefix, wl.lineSpans(lines, 10.5, 11, prefix)]),
  };

  // --- legend ---
  const catalog = [{ kind: 'frontend', label: 'Frontend' }, { kind: 'backend', label: 'Backend service' }, { kind: 'database', label: '数据库' }, { kind: 'external', label: 'External', interactive: false }];
  const itemSets = [[{ type: 'backend' }, { type: 'database' }], [{ type: 'backend', tone: 'violet' }, { type: 'database' }, { type: 'frontend' }], [{ type: 'backend', tone: 'violet' }, { type: 'database', tone: 'emerald' }], [{ tone: 'cyan' }, {}],
    Array.from({ length: 12 }, () => ({ type: 'backend', tone: 'cyan' }))];
  const configs = [undefined, { mode: 'all' }, { mode: 'hidden' }, { entries: { backend: { label: 'API' }, external: { visible: true } } }];
  const layouts = [{ x: 20, baselineY: 340, width: 600 }, { x: 20, baselineY: 340, width: 600, inlineTitle: true }, { x: 20.5, baselineY: 340, width: 250, inlineTitle: true, fontSize: 7.5, itemGap: 18 }, { x: 20, baselineY: 340, width: 170, inlineTitle: true },
    { x: 20, baselineY: 20, width: 600, inlineTitle: true }, { x: 20, baselineY: 340, width: 600, inlineTitle: true, obstacles: [{ kind: 'relationship-label', x: 30, y: 330, width: 10, height: 10 }] }];
  const attempt = (run) => { try { return run(); } catch (e) { if (!e.archifyDiagnostics) throw e; return { message: e.message, diagnostics: e.archifyDiagnostics }; } };
  const legend = {
    catalog, itemSets, configs: configs.map((c) => c ?? null), layouts,
    resolved: itemSets.flatMap((items, a) => configs.map((config, b) => [a, b, lg.resolveVisualLegend(config, catalog, items, { visualKindOf: g.nodeVisualKind }).map((e) => [e.kind, e.label, e.present, e.interactive, e.staticCount ?? 0])])),
    rendered: itemSets.flatMap((items, a) => layouts.flatMap((layout, b) => [undefined, 'zh-CN'].map((locale) => [a, b, locale ?? null, attempt(() => lg.renderLegend({
      entries: lg.resolveVisualLegend({ mode: 'all' }, catalog, items, { visualKindOf: g.nodeVisualKind }), layout, locale, renderSwatch: (entry) => `<s x="${entry.x}"/>` }))]))),
    titleRects: [undefined, 'zh-CN'].map((locale) => { const { x, y, width, height } = lg.legendTitleRoutingRect(20, 300.5, locale); return [locale ?? null, [x, y, width, height]]; }),
  };

  // --- element-details ---
  const drawing = '<svg><desc id="d">About</desc><g class="n" data-node-id="a" tabindex="0"><rect/></g><g data-node-id="b"/><path data-edge-from="a" data-edge-key="0" d="M0 0"/><path data-edge-key="1" data-edge-authored-index="0" x="1"/>'
    + '<text data-edge-key="2">t</text><desc>second</desc></svg>';
  const detail = 'First "line" & <b>\r\nsecond $& $1 line';
  const details = [
    ['architecture', { components: [{ id: 'a', label: 'A', detail }, { id: 'b', label: 'B' }], connections: [{ from: 'a', to: 'b', label: 'calls', note: 'n', detail: 'edge <0>' }, { from: 'b', to: 'a' }, { id: 'e2', from: 'b', to: 'b', detail: 'edge two' }] }],
    ['workflow', { nodes: [{ id: 'b', label: 'B', detail: 'only b' }], edges: [{ from: 'a', to: 'b', condition: 'ok', detail: 'zero' }] }], ['sequence', { participants: [{ id: 'a', label: 'A', detail: 'p' }], messages: [{ from: 'a', to: 'b', label: 'm', detail: 'msg' }] }],
    ['tree', { nodes: [{ id: 'a', label: 'root', detail: 'tree' }] }], ['timeline', { events: [{ id: 'a', title: 'Launch', detail: 'when' }] }], ['erd', { entities: [{ id: 'a', name: 'orders', detail: 'table' }], relationships: [] }],
    ['class', { types: [{ id: 'a', name: 'Order' }], relationships: [{ from: 'a', to: 'b', detail: 'rel' }] }], ['dataflow', { nodes: [{ id: 'a', label: 'A', detail: '' }], flows: [] }], ['waterfall', { spans: [{ id: 'a', label: 'GET', detail: 'span' }] }],
  ].map(([type, diagram]) => [type, diagram, ed.withElementDetails(drawing, type, diagram)]);

  return { geometry, connector, svg, unicode, text, wrapped, legend, details: { drawing, rows: details } };
}

if (process.argv[2] === '--all') {
  const rows = await drawingRows((rel) => import(pathToFileURL(path.join('C:/projects/archify/archify', rel)).href), { all: true });
  fs.writeFileSync(process.argv[3], JSON.stringify(rows));
  console.log(rows.text.cards.length, 'cards,', rows.wrapped.lines.length, 'texts,', rows.wrapped.words.length, 'with dictionary scripts');
}
