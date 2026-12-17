// PORT-031 (C13): writes tools/v335-seeds/C13.json. Each upstream architecture example becomes a first draft the way
// upstream's authoring defaults tell an author to start one (references/authoring-defaults.md:15): top-level
// `"layout": {"mode": "auto"}`, no component `pos`, `row`, `col` or `size`, no `meta.viewBox`.
// - `<name>-draft`: connections keep only from, to, label, variant and their non-geometry fields (the inferred-structure
//   path: no sides, routes, waypoints or label placement);
// - `<name>-sides`: connections keep their authored sides, routes and label placement (wholly inferred positions,
//   authored route geometry);
// - `<name>-pinned`: the draft with the first component's authored position kept (not wholly inferred).
// Run: node tools/v335-seeds/make-c13.mjs
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const EXAMPLES = ['web-app', 'checkout-platform.base', 'checkout-platform.head', 'brand-aware-delivery', 'checkout-ledger',
  'production-deployment', 'drilldown-overview', 'drilldown-platform', 'drilldown-integrations'];
const GEOMETRY = ['fromSide', 'toSide', 'route', 'waypoints', 'labelAt', 'labelSegment', 'labelPosition', 'labelOffset'];

function draft(doc, { keepSides = false, pinFirst = false } = {}) {
  const out = structuredClone(doc);
  out.layout = { mode: 'auto' };
  if (out.meta) delete out.meta.viewBox;
  const firstPos = doc.components[0]?.pos;
  for (const component of out.components) for (const key of ['pos', 'row', 'col', 'size']) delete component[key];
  if (pinFirst && firstPos) out.components[0].pos = firstPos;
  if (!keepSides) for (const connection of out.connections ?? []) for (const key of GEOMETRY) delete connection[key];
  return out;
}

// Upstream rejects these drafts (render exit 1, 2026-12-16): they are captured as diagnostics (`fails: true`).
const FAILS = new Set(['c13-web-app-draft', 'c13-web-app-sides', 'c13-checkout-platform.head-sides', 'c13-brand-aware-delivery-draft',
  'c13-brand-aware-delivery-sides', 'c13-production-deployment-draft', 'c13-production-deployment-sides', 'c13-web-app-pinned',
  'c13-production-deployment-pinned']);
const seeds = [];
for (const name of EXAMPLES) {
  const doc = JSON.parse(fs.readFileSync(path.join(ROOT, `upstream/examples/${name}.architecture.json`), 'utf8'));
  const source = `upstream/examples/${name}.architecture.json as a first draft (authoring-defaults.md:15)`;
  seeds.push({ type: 'architecture', name: `c13-${name}-draft`, source, doc: draft(doc) });
  const authoredGeometry = (doc.connections ?? []).some(connection => GEOMETRY.some(key => key in connection));
  if (authoredGeometry) seeds.push({ type: 'architecture', name: `c13-${name}-sides`, source: `${source}, authored route geometry kept`, doc: draft(doc, { keepSides: true }) });
}
for (const name of ['web-app', 'production-deployment']) {
  const doc = JSON.parse(fs.readFileSync(path.join(ROOT, `upstream/examples/${name}.architecture.json`), 'utf8'));
  seeds.push({ type: 'architecture', name: `c13-${name}-pinned`, source: `upstream/examples/${name}.architecture.json as a first draft with the first component's position kept (authoring-defaults.md:15)`, doc: draft(doc, { pinFirst: true }) });
}
for (const seed of seeds) if (FAILS.has(seed.name)) seed.fails = true;
fs.writeFileSync(path.join(ROOT, 'tools/v335-seeds/C13.json'), `${JSON.stringify(seeds, null, 2)}\n`);
console.log(`${seeds.length} seeds`);
