// The workflow layouts that only a retry asks for (v3.5.0): measured card widths, the rescue rail, side channels, cleared lane
// headings and nested returns. Called by capture-fixtures.mjs; a good document never reaches most of them, so the goldens hold few.
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const UP = 'C:/projects/archify/archify';
const imp = (name) => import(pathToFileURL(path.join(UP, 'renderers/workflow', name)).href);
const L = await imp('workflow-layout.mjs');
const { foldedCardMeasure, laneChannels } = await imp('lane-channels.mjs');
const { rescueLayout } = await imp('workflow-rescue.mjs');
const F = await imp('workflow-return-fan.mjs');

const entries = (map, key) => (map ? [...map].map(([k, v]) => [key(k), v]) : null);

function plan(document, feedback, resize = (c) => c) {
  const measure = foldedCardMeasure(feedback);
  const sized = L.withWorkflowCaptions(measure ? { ...document, nodes: document.nodes.map(measure) } : document);
  const c = resize(L.canonicalReadableWorkflow(sized));
  L.fitWorkflowCards(c, feedback.cardProbe);
  const layout = feedback.rescue ? rescueLayout(c) : L.createReadableLayout(c, feedback);
  if (feedback.channels) laneChannels(c, layout);
  const legend = L.resolveWorkflowLegendFootprint(c, layout, L.workflowChangeReview(c));
  const lanes = L.createWorkflowLaneGeometry(c, layout, legend.legendExtraHeight, legend.minimumCanvasWidth);
  const { nodes, nodeTextFit } = L.measureWorkflowNodes(c, layout, lanes);
  const edge = (e) => c.edges.indexOf(e);
  const probe = feedback.cardProbe;
  return { c, nodes, result: {
    size: [layout.laneX, layout.laneY, layout.laneW, layout.laneGap, layout.laneTitleH, layout.defaultViewBoxWidth, lanes.autoHeight, lanes.legendY()],
    laneHeights: layout.laneHeights, colXs: layout.colXs, laneLabelWidth: layout.laneLabelWidth ?? null, compactLaneWidth: layout.compactLaneWidth ?? null,
    channels: entries(layout.channels, edge)?.map(([e, t]) => [e, t.sign, t.distance, t.start, t.end, t.width, t.height, t.parts]) ?? null,
    phaseSpans: entries(layout.phaseSpans, (p) => p.id)?.map(([id, s]) => [id, s.x, s.width, s.cx]) ?? null,
    phaseStarts: entries(layout.phaseStarts, (id) => id)?.map(([id, p]) => [id, p.id]) ?? null,
    groupSpans: entries(layout.groupSpans, (g) => g.id)?.map(([id, s]) => [id, s.x, s.width, s.top, s.height]) ?? null,
    captions: layout.groupSpans ? null : entries(L.placeGroupCaptions(c, layout.colXs, feedback.returnFan), (g) => g.id),
    probe: probe ? { used: probe.used, labelOffset: probe.labelOffset ?? null, widths: probe.widths ? [...probe.widths] : null } : null,
    nodes: [...nodes.values()].map((n) => {
      const card = L.workflowCardRows(n, nodeTextFit);
      return { id: n.id, box: [n.x, n.y, n.width, n.height, n.cx, n.cy], sigil: [card.sigil.badgeSize, card.sigil.y],
        rows: ['title', 'sublabel', 'tag'].map((key) => card.rows[key]).filter(Boolean).map((r) => [r.y, r.font, r.limit, r.length ?? null, r.parts ?? null]),
        problems: L.measureWorkflowNodeText(n, nodeTextFit).problems };
    }),
  } };
}

export function workflowPlans(document) {
  const plans = {};
  const run = (name, feedback, resize) => {
    const { result } = plan(structuredClone(document), feedback, resize);
    plans[name] = result;
  };
  run('cards', { cardProbe: { used: false } });
  run('rescue', { rescue: true });
  run('channels', { channels: true });
  const plain = plan(structuredClone(document), {});
  const entryLanes = L.blockedLaneEntries(plain.c);
  plans.entries = { lanes: [...entryLanes] };
  if (entryLanes.size) run('entryLanes', { entryLanes, balanceMargins: true });
  const fans = F.returnFans(plain.c, plain.c.edges);
  plans.fans = fans.map((fan, index) => {
    const sizing = F.sizeReturnFan({ workflow: plain.c }, fan);
    run(`fan${index}`, { returnFan: fan }, (c) => F.sizeReturnFan({ workflow: c }, fan).workflow ?? c);
    return { source: fan.source.id, near: fan.near.id, far: fan.far.id, order: fan.order, side: fan.side,
      widths: sizing.widthOverrides ? [...sizing.widthOverrides] : null, heights: sizing.workflow?.nodes.map((n) => n.height ?? null) ?? null,
      points: [fan.near, fan.far].map((to, rank) => F.nestedReturnPoints(plain.nodes.get(fan.source.id), plain.nodes.get(to.id), undefined, fan.side, rank, plain.nodes)) };
  });
  return plans;
}
