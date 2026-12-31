// PORT-052: rows for the shared routing modules of v3.5.0 (tests/fixtures/js/routing.json, SharedRoutingTests.cs). capture-fixtures.mjs
// calls routingRows with its importer.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(fileURLToPath(import.meta.url), '..', '..');
const fin = (value) => (typeof value === 'number' && !Number.isFinite(value) ? String(value) : value);

function sequence(seed) {
  let state = seed;
  return (n) => { state = (state * 1103515245 + 12345) % 2147483648; return Math.floor(state / 65536) % n; };
}

// Real drawings: `[file, start, length]` of the longest <svg> in an example page, in LF text.
const DRAWINGS = ['web-app-rendered', 'workflow-agent-tool-call-rendered', 'sequence-cache-miss-request', 'dataflow-product-analytics', 'lifecycle-agent-run', 'erd-orders-rendered',
  'class-payments-rendered', 'tree-payment-platform-rendered', 'timeline-payment-incident-rendered', 'waterfall-checkout-request-rendered'];

export async function routingRows(imp) {
  const shared = (name) => imp(`renderers/shared/${name}.mjs`);
  const [sc, sr, cc, lr, rc, re] = await Promise.all(['side-channels', 'stacked-routes', 'composition-choice', 'layout-report', 'route-crossings', 'repository-evidence'].map(shared));
  const next = sequence(52);
  const pick = (...values) => values[next(values.length)];

  // --- side channels and stacks ---
  // An edge carries its own caption measure, so both sides read it from the row.
  const measure = (edge) => edge.m;
  const caption = (rich) => ({ width: pick(40, 72.5, 96, 131.25), height: pick(16, 28, 43.5), ...(next(3) ? {} : { parts: ['a', 'b'] }),
    ...(rich && !next(4) ? { labelPitch: pick(20, 33.5) } : {}), ...(rich && !next(4) ? { portPitch: pick(12, 30) } : {}), ...(rich && !next(5) ? { labelAtEnd: true } : {}) });
  const card = (id, x = 0) => { const [width, height] = [pick(120, 150, 180.5), pick(40, 56, 90)]; const y = next(9) * 90; return { id, x, y, width, height, cx: x + width / 2, cy: y + height / 2 }; };
  const trackOut = (track, ids) => [ids.get(track.edge), track.sign, track.across === true, track.labelAtEnd === true, track.distance, fin(track.start ?? 0), fin(track.end ?? 0)];
  const routeOut = ({ fromSide, toSide, points, label, segment }) => [fromSide ?? null, toSide ?? null, points, label.lx ?? null, label.ly ?? null, label.x, label.y, label.width, label.height, label.parts ?? null, segment ?? null];
  const copy = (value) => structuredClone(value);
  const channelRows = [], pairedRows = [], stackRows = [];
  for (let i = 0; i < 40; i += 1) {
    const nodes = Array.from({ length: 2 + next(7) }, (_, k) => card(`n${k}`));
    const edges = Array.from({ length: 1 + next(12) }, () => { const from = next(nodes.length); return { from: `n${from}`, to: `n${(from + 1 + next(nodes.length - 1)) % nodes.length}`, m: caption(true) }; });
    const live = copy(nodes), ids = new Map(edges.map((edge, k) => [edge, k]));
    const { channels, extents, cardWidth } = sc.sideChannels(live, edges, measure);
    channelRows.push({ nodes, edges, extents, cardWidth, heights: live.map((n) => n.height), tracks: [...channels.values()].map((t) => trackOut(t, ids)),
      routes: [...channels.values()].map((t) => routeOut(sc.channelRoute(t, live[t.a], live[t.b]))) });
  }
  const variants = [[false], [true], ['right'], [true, { ordered: false }], [false, { ordered: true, tight: true }], ['right', { tight: true }]];
  for (let i = 0; i < 48; i += 1) {
    const banks = [0, 1].map((bank) => Array.from({ length: 1 + next(5) }, (_, k) => card(`${bank}-${k}`, bank * 420)));
    const all = banks.flat().map((n) => n.id);
    const edges = Array.from({ length: 1 + next(12) }, () => { const from = next(all.length); return { from: all[from], to: all[(from + 1 + next(all.length - 1)) % all.length], m: caption(true) }; });
    const live = copy(banks), ids = new Map(edges.map((edge, k) => [edge, k])), variant = variants[i % variants.length];
    const { channels, extents, gap, cardWidth } = sc.pairedChannels(live, edges, measure, ...variant);
    const tracks = [...channels.values()].map((t) => trackOut(t, ids));
    const boxes = new Map(live.flat().map((n) => [n.id, n]));
    sc.refineTracks(channels, gap, (id) => boxes.get(id).cy);
    pairedRows.push({ banks, edges, variant, extents, gap, cardWidth, heights: live.map((bank) => bank.map((n) => n.height)), tracks,
      refined: [...channels.values()].map((t) => t.distance), routes: [...channels.values()].map((t) => routeOut(sc.channelRoute(t, boxes.get(t.edge.from), boxes.get(t.edge.to)))) });
  }
  const stack = (nodes, edges, initial, limit, spine = nodes.slice(0, 1 + next(nodes.length)).map((n) => n.id)) => {
    const live = copy(nodes), ids = new Map(edges.map((edge, k) => [edge, k]));
    const plan = initial ? sr.stackedRoutes(live, spine, edges, measure, initial, () => limit) : sr.stackedRoutes(live, spine, edges, measure);
    stackRows.push({ nodes, edges, spine, initial: initial ?? null, limit: limit ?? null, plan: plan ? { right: plan.contentRight, bottom: plan.contentBottom,
      paths: [...plan.paths].map(([edge, route]) => [ids.get(edge), ...routeOut(route)]), cards: live.map((n) => [n.x, n.y, n.width, n.height, n.cx, n.cy]) } : null });
  };
  for (let i = 0; i < 60; i += 1) {
    const nodes = Array.from({ length: 1 + next(8) }, (_, k) => card(`n${k}`));
    const looped = new Set();
    const edges = Array.from({ length: 1 + next(11) }, () => ({ from: `n${next(nodes.length)}`, to: `n${next(nodes.length)}`, m: caption(false) }))
      .filter(({ from, to }) => from !== to || (!looped.has(from) && looped.add(from)));
    if (i % 2) stack(nodes, edges, 'n0', pick(56, 72, 120)); else stack(nodes, edges);
  }
  const two = [card('n0'), card('n1')], m = { width: 60, height: 16 };
  stack(two, [{ from: 'n0', to: 'n0', m }, { from: 'n0', to: 'n0', m }], undefined, undefined, ['n0']);
  stack(two, Array.from({ length: 81 }, () => ({ from: 'n0', to: 'n1', m })), undefined, undefined, ['n0']);
  stack(two, Array.from({ length: 40 }, () => ({ from: 'n0', to: 'n1', m })), 'n0', 60, ['n0']);
  stack(Array.from({ length: 49 }, (_, k) => ({ ...two[0], id: `n${k}` })), [], undefined, undefined, ['n0']);
  const planned = stackRows.filter((row) => row.plan), turned = planned.filter((row) => row.plan.paths.some((p) => p[3].length > 4));
  if (turned.length < 8 || stackRows.length - planned.length < 4) throw new Error(`routing: thin stack coverage, ${turned.length} turned, ${stackRows.length - planned.length} refused`);

  // --- rounded frame crossings ---
  const frames = [{ x: 100, y: 100, width: 200, height: 120, radius: 0 }, { x: 100, y: 100, width: 200, height: 120, radius: 16 }, { x: 100, y: 100, width: 200, height: 120, radius: 80 }, { x: 100, y: 100, width: 0, height: 120 }];
  const authored = [[[0, 160], [400, 160]], [[0, 160], [200, 160]], [[0, 100], [400, 100]], [[50, 100], [200, 100], [200, 150]], [[50, 220], [250, 220], [250, 300]], [[100, 0], [100, 400]], [[90, 110], [110, 90]],
    [[100, 104], [104, 100]], [[80, 104.68], [140, 104.68]], [[150, 150], [250, 180]], [[0, 0], [50, 50]], [[0, 160], [200, 160], [200, 0]], [[200, 160], [200, 100], [400, 100]], [[150, 50], [150, 150], [250, 150], [250, 50]]];
  const g = await shared('geometry');
  const lines = [...authored, ...Array.from({ length: 60 }, () => Array.from({ length: 2 + next(4) }, () => [next(17) * 25, next(14) * 25]))];
  const crossings = lines.map((points) => { const commands = g.roundedPathSegments(points, 12); const crossing = rc.prepareCrossingPath(commands); return [points, frames.map((frame) => rc.countRoundedRectCrossings(crossing, frame))]; });
  if (new Set(crossings.flatMap((row) => row[1])).size < 4) throw new Error('routing: thin frame-crossing coverage');

  // --- layout report and composition cost ---
  const svgs = {
    empty: '<svg></svg>',
    shapes: `<svg viewBox=" 0,0  640 , 480 "><g data-node-id="r" data-node-kind="a&amp;b"><rect x="1" y="2" width="3" height="4"/></g><g data-node-id="c" data-node-label=""><circle cx="50" cy="60" r="8.5"/></g>
<g data-node-id="p" data-node-label="P &lt;1&gt;"><polygon points=" 10,20 30 40, 15,70 "/></g><g data-node-id="q"><rect x="1" y="2" width="auto" height="4"/><circle cx="1" cy="1" r="1"/></g>
<g data-node-id="odd"><polygon points="1 2 3"/></g><g data-node-id="bad"><polygon points="1,2 x,4"/></g><g data-node-id="flat"><polygon points="5,5 9,5"/></g><g data-node-id="nopoints"><polygon class="z"/></g><g data-node-id="r"><rect x="9" y="9" width="9" height="9"/></g><g data-node-id="none"></g></svg>`,
    edges: `<svg viewBox="0 0 640 480"><g data-edge-from="a" data-edge-to="b" data-edge-id="g1" data-edge-label="L &quot;1&quot;"><path d="M0 0" data-composition-points="0,0;10,0;10,20"/><path data-composition-points="9,9;8,8"/></g>
<g data-edge-from="a" data-edge-to="b" data-edge-key="7"><g class="x"><path data-edge-from="a" data-edge-to="b" data-composition-points="0,0;5,5"/></g></g>
<g data-edge-from="a" data-edge-to="b"><path data-edge-from="c" data-edge-to="d" data-composition-points="1,1;2,2"/></g>
<g data-edge-from="x" data-edge-to="y" data-edge-label="before"><rect/></g><path data-composition-edge-from="x" data-composition-edge-to="y" data-composition-points="3,3;4,4;"/>
<path data-edge-from="u" data-edge-to="v" data-edge-key="k" data-composition-points="1,2;3,x"/><g data-edge-from="u" data-edge-to="v" data-edge-key="k" data-edge-label="after"/><path data-composition-points="7,7;8,8"/>
<path data-edge-from="u" data-edge-to="v" data-edge-key="k" data-composition-points="5,5;6,6"/><path data-edge-from="only" data-edge-to="label" data-edge-label="never drawn"/><g data-edge-from="s"><path data-composition-points="1,1;1,2"/></g></svg>`,
    cost: `<svg viewBox="0 0 900 300">${['a', 'b', 'c', 'd'].map((id, k) => `<g data-node-id="${id}"><rect x="${[20, 400, 700, 60][k]}" y="${[20, 30, 200, 210][k]}" width="120.5" height="60"/></g>`).join('')}
${['a b 0,0;40,0;40,20;90,20', 'b a 90,30;0,30', 'b c 0,0;0,50;0,90', 'c d 5,5;5,5;80,60', 'd zz 0,0;1,1', 'a c 0,0;0,0'].map((row, k) => { const [from, to, points] = row.split(' '); return `<path data-edge-from="${from}" data-edge-to="${to}" data-edge-key="${k}" data-composition-points="${points}"/>`; }).join('')}</svg>`,
  };
  const drawings = DRAWINGS.map((name) => {
    const html = fs.readFileSync(path.join(ROOT, 'upstream/examples', `${name}.html`), 'utf8').replace(/\r\n/g, '\n');
    const longest = [...html.matchAll(/<svg\b[\s\S]*?<\/svg>/g)].reduce((best, match) => (!best || match[0].length > best[0].length ? match : best), null);
    return [name, longest.index, longest[0].length, lr.layoutReportFromSvg(longest[0], 'x')];
  });
  const flow = [{ from: 'a', to: 'b' }, { from: 'b', to: 'a' }, { from: 'c', to: 'd' }, { from: 'a', to: 'gone' }, { from: 'd', to: 'a' }];
  const costs = [['architecture', { connections: flow }, { rawCrossings: 2, properCrossings: 9, minProjectedNodeTextPx: 10.5 }, {}], ['architecture', {}, { properCrossings: 1, resolvedCrossovers: 2 }, {}],
    ['workflow', { edges: flow }, { properCrossings: 1, resolvedCrossovers: 2, minProjectedNodeTextPx: 13 }, { startLag: 0.25, handoffs: 2 }], ['lifecycle', { edges: flow }, {}, { flow: flow.slice(2) }], ['sequence', {}, { rawCrossings: 0, minProjectedNodeTextPx: 12 }, {}]]
    .flatMap(([type, fields, metrics, readability]) => ['cost', 'edges', 'shapes'].map((svg) => [svg, type, fields, metrics, readability,
      Object.entries(cc.compositionCost(svgs[svg], { diagram_type: type, ...fields }, metrics, readability)).map(([key, value]) => [key, fin(value)])]));
  for (const [name, start, length] of drawings) {
    const svg = fs.readFileSync(path.join(ROOT, 'upstream/examples', `${name}.html`), 'utf8').replace(/\r\n/g, '\n').slice(start, start + length);
    for (const type of ['architecture', 'workflow']) costs.push([name, type, {}, { properCrossings: 1 }, {}, Object.entries(cc.compositionCost(svg, { diagram_type: type }, { properCrossings: 1 })).map(([key, value]) => [key, fin(value)])]);
  }
  const ranked = [[[2, 5], [1, 9], [1, 8], [1, 8], [3, 0]], [[0, 1]], [], [[1, 3], [1, 3]]];
  const best = ranked.map((rows) => [rows, rows.map(([crossings, score]) => ({ crossings, score })).indexOf(null), (() => { const live = rows.map(([crossings, score]) => ({ crossings, score })); return live.indexOf(cc.bestComposition(live)); })()].filter((_, k) => k !== 1));

  // --- comment-only ranges ---
  const js = ['// a', '', '/* b', ' * c', ' */', 'const x = "// no"; // yes', '/* d */ run();', '  // e', 'const r = /[/]\\/*/; // f', 'a / b; /* g', 'h */', 'const t = `', '// inside', '`;', 'return /\\/\\*/;', '// i', "'it\\'s' // j", 'x = y /* k */', '/* l */ /* m */', ''].join('\n');
  const rust = ['/* a /* b */', 'still */', "fn f<'a>() {} // c", "let q = '\"'; // d", "let n = '\\n';", '/* e */', '// f'].join('\n');
  const sources = [['src/a.js', js], ['a.TSX', js], ['a.go', js], ['b.rs', rust], ['b.c', rust], ['c.css', '/* a */\n// b\np{}\n/* c\n*/'], ['d.py', '# a\n"""doc"""\nx = "#" # b\n\n#'], ['Dockerfile.prod', '# a\nFROM x\n#b'], ['sub/Makefile', '#\nall:'], ['makefile', '# a\nb:'], ['Dockerfile', '# a\nFROM x'],
    ['e.sql', '-- a\nselect 1 -- b\n/* c\nd */\n'], ['f.lua', '-- a\nx = 1\n--[[ b'], ['g.html', '<!-- a\nb -->\n<p>"<!-- c --></p>\n\n<!-- d -->'], ['h.yaml', '# a\nb: 1\n # c'], ['i.md', '<!-- a -->\n\nb'], ['j.txt', ''], ['k.js', ''], ['l.js', '// a\r\n\r\nx\r\n// b\r\n'], ['m.js', '// a\r// b\rx'], ['n.js', '\u00a0// a\n\ufeff// b\n\u2028'], ['o.js', '"open\n// a\n\'\\\n// b'], ['p.py', "'''\n# in\n'''"]];
  const comments = sources.map(([name, content]) => { const count = content.split(/\r\n|\n|\r/).length + 1; let out = '';
    for (let start = 0; start <= count; start += 1) for (let end = 0; end <= count; end += 1) out += re.isCommentOrBlankRange(name, content, start, end) ? '1' : '0';
    return [name, content, out]; });
  return { channels: channelRows, paired: pairedRows, stacks: stackRows, frames, crossings, svgs, drawings, layouts: Object.fromEntries(Object.entries(svgs).map(([name, svg]) => [name, lr.layoutReportFromSvg(svg, 'sequence')])), costs, best, comments,
    boundary: [{ id: 'b', kind: 'k', label: 'l', x: 1.5, y: 2.4, width: 3, height: 4, wraps: ['a'] }, { kind: 'k', label: 'l', x: 1, y: 2, width: 3, height: 4, wraps: [] }].map((b) => [b, lr.boundaryBox(b)]) };
}
