(function () {
      var reader = document.querySelector('.container');
      var diagram = document.querySelector('.diagram-container');
      var svg = diagram && (
        diagram.querySelector(':scope > svg') ||
        diagram.querySelector(':scope > .diagram-stage > svg')
      );
      var qualityProfile = svg ? (svg.getAttribute('data-quality-profile') || '') : '';
      var diagramType = svg ? (svg.getAttribute('data-diagram-type')
        || ['erd', 'class', 'waterfall'].find(function (type) { return svg.hasAttribute('data-' + type + '-ui'); })
        || null) : null;
      var primaryLabelCollisions = [];
      var measuredPrimaryLabels = 0;
      var visible = (function visibleInDiagram(element, container) {
  for (let ancestor = element; ancestor; ancestor = ancestor.parentElement) {
    const css = getComputedStyle(ancestor);
    if (css.display === 'none' || css.visibility === 'hidden' || Number(css.opacity) < 0.01) return false;
    if (ancestor === container) break;
  }
  return true;
});
      var cardHeader = diagramType === 'erd' || diagramType === 'class';
      if (qualityProfile === 'showcase' && (cardHeader || diagramType === 'waterfall')) {
        var competitors = cardHeader
          ? ['.cl-badge', '[data-semantic-sigil]', '[data-brand-mark]', '[data-change-badge]']
          : ['.wf-span', '.wf-solid', '.wf-open', '[data-change-badge]'];
        var roundPx = function (value) { return Math.round(value * 100) / 100; };
        svg.querySelectorAll('g[data-node-id]').forEach(function (node) {
          var children = Array.from(node.children);
          var label = children.find(function (child) { return child.matches('text[data-node-label]'); });
          var card = cardHeader && children.find(function (child) { return child.matches('rect.c-mask'); });
          if (!label || (cardHeader && !card) || !visible(label, diagram)) return;
          var glyph = label.getBoundingClientRect();
          if (!(glyph.width > 0 && glyph.height > 0)) return;
          measuredPrimaryLabels++;
          var collisions = [];
          if (card) {
            var bounds = card.getBoundingClientRect();
            var leftSpill = Math.max(0, bounds.left - glyph.left);
            var rightSpill = Math.max(0, glyph.right - bounds.right);
            if (leftSpill > 2 || rightSpill > 2) {
              collisions.push({ kind: 'card-spill', leftSpillPx: roundPx(leftSpill), rightSpillPx: roundPx(rightSpill) });
            }
          }
          children.forEach(function (child) {
            var selector = competitors.find(function (candidate) { return child.matches(candidate); });
            if (!selector) return;
            var bounds = child.getBoundingClientRect();
            var overlapWidth = Math.min(glyph.right, bounds.right) - Math.max(glyph.left, bounds.left);
            var overlapHeight = Math.min(glyph.bottom, bounds.bottom) - Math.max(glyph.top, bounds.top);
            if (overlapWidth > 2 && overlapHeight > 2) {
              collisions.push({ kind: 'overlap', selector: selector, overlapWidthPx: roundPx(overlapWidth), overlapHeightPx: roundPx(overlapHeight) });
            }
          });
          if (collisions.length) {
            primaryLabelCollisions.push({ nodeId: node.getAttribute('data-node-id'), label: label.textContent, collisions: collisions });
          }
        });
      }
      var nativeLabels = {};
      if (cardHeader || diagramType === 'waterfall') {
        if (qualityProfile === 'showcase') nativeLabels.primaryLabelCheckStatus = measuredPrimaryLabels > 0 ? 'checked' : 'unavailable';
      } else {
        nativeLabels = (function inspectNativePrimaryLabels(svg, container, showcase, visible) {
  const signatures = {
    architecture: {
      root: '[data-node-ui][data-reader-primary-text]',
      child: '[data-graph-role="structural-frame-label"] > text[data-boundary-label]',
    },
    workflow: {
      root: '[data-layout-contract="readable-v2"]',
      child: '[data-graph-role="structural-frame"][data-composition-frame-kind="lane"]',
    },
    dataflow: {
      root: '[data-motion-choreography="stream"]',
      child: '[data-graph-role="structural-frame"][data-composition-frame-kind="stage"]',
    },
    sequence: {
      root: '[data-sequence-column-fit]',
      child: '[data-graph-role="structural-frame"][data-composition-frame-kind="segment"]',
    },
    lifecycle: { root: '[data-lifecycle-layout]', child: 'g[data-node-id] > [data-lifecycle-initial-marker]' },
    tree: { root: '[data-tree-ui]', child: 'g[data-node-id][data-tree-depth]' },
    timeline: { root: '[data-timeline-ui]', child: 'g[data-node-id][data-timeline-at]' },
  };
  const explicit = svg?.getAttribute('data-diagram-type');
  const unavailable = { primaryLabelCheckStatus: 'unavailable' };
  if (!svg || ['erd', 'class', 'waterfall'].some(type => svg.hasAttribute('data-' + type + '-ui'))
    || (explicit !== null && !Object.hasOwn(signatures, explicit))) return unavailable;

  const direct = (element, selector) => element.querySelector(':scope > ' + selector);
  const nodes = Array.from(svg.querySelectorAll('g[data-node-id]'));
  if (!nodes.some(node => direct(node, 'rect.c-mask') && direct(node, 'text[data-node-label]'))) return unavailable;
  const families = Object.entries(signatures).filter(([type, { root, child }]) =>
    explicit === type || svg.matches(root) || svg.querySelector(child));
  if (families.length !== 1) return unavailable;
  const [[diagramType]] = families;
  if (!showcase && diagramType !== 'workflow') return { diagramType };

  const rootMatrix = svg.getScreenCTM()?.inverse();
  const view = svg.viewBox.baseVal;
  if (!rootMatrix || !Number.isFinite(rootMatrix.a) || view.width <= 0 || view.height <= 0) {
    return { diagramType, ...unavailable };
  }
  const canvas = { left: view.x, top: view.y, right: view.x + view.width, bottom: view.y + view.height };
  const primaryLabelCollisions = [];
  const workflowGroupCaptionAdvisories = [];
  let measuredLabels = 0;
  const tolerance = 2;
  const round = value => Math.round(value * 100) / 100;
  const roundBox = box => Object.fromEntries(Object.entries(box).map(([side, value]) => [side, round(value)]));

  function project(box, matrix) {
    const x2 = box.x + box.width;
    const y2 = box.y + box.height;
    const corners = [
      new DOMPoint(box.x, box.y), new DOMPoint(x2, box.y),
      new DOMPoint(box.x, y2), new DOMPoint(x2, y2),
    ].map(point => point.matrixTransform(matrix));
    return {
      left: Math.min(...corners.map(({ x }) => x)),
      top: Math.min(...corners.map(({ y }) => y)),
      right: Math.max(...corners.map(({ x }) => x)),
      bottom: Math.max(...corners.map(({ y }) => y)),
    };
  }

  function obstacle(element, competitor, horizontal = false) {
    if (!element || !visible(element, container)) return null;
    const matrix = element.getScreenCTM();
    if (!matrix) return null;
    let box = element.getBBox();
    if (!box.width || !box.height) {
      if (!box.width && !box.height) return null;
      const css = getComputedStyle(element);
      const inset = css.stroke === 'none' ? 0 : parseFloat(css.strokeWidth) / 2;
      if (!inset) return null;
      box = { x: box.x - inset, y: box.y - inset, width: box.width + inset * 2, height: box.height + inset * 2 };
    }
    return { competitor, horizontal, box: project(box, rootMatrix.multiply(matrix)) };
  }

  function measureText(element) {
    if (!element || !visible(element, container)) return [];
    const children = Array.from(element.children);
    // Renderers use one positioned tspan per wrapped row. Keep these runs
    // distinct even if two rows have been moved onto the same baseline.
    const wrapped = children.length > 1
      && children.every(child => child.matches('tspan[x][y], tspan[x][dy]'))
      && Array.from(element.childNodes).every(child => child.nodeType !== Node.TEXT_NODE || !child.textContent.trim());
    const lines = (wrapped ? children : [element]).flatMap(measureRun);
    if (lines.length) measuredLabels++;
    return lines;
  }

  function measureRun(element) {
    if (!visible(element, container)) return [];
    const screenMatrix = element.getScreenCTM();
    if (!screenMatrix) return [];
    const matrix = rootMatrix.multiply(screenMatrix);
    const horizontal = getComputedStyle(element).writingMode === 'horizontal-tb';
    const baselines = new Map();
    const count = element.getNumberOfChars();
    for (let i = 0; i < count; i++) {
      const extent = element.getExtentOfChar(i);
      if (!extent.width || !extent.height) continue;
      const start = element.getStartPositionOfChar(i);
      const baseline = Math.round((horizontal ? start.y : start.x) * 4) / 4;
      const box = project(extent, matrix);
      const line = baselines.get(baseline);
      if (line) {
        line.left = Math.min(line.left, box.left);
        line.top = Math.min(line.top, box.top);
        line.right = Math.max(line.right, box.right);
        line.bottom = Math.max(line.bottom, box.bottom);
      } else baselines.set(baseline, box);
    }
    return [...baselines.values()];
  }

  function findCollisions(lines, bounds, obstacles, label) {
    const collisions = [];
    for (const [index, rect] of lines.entries()) {
      const evidence = { line: index + 1, coordinateUnit: 'svg', rect: roundBox(rect) };
      for (const { competitor, box, horizontal } of bounds) {
        const spill = {
          left: Math.max(0, box.left - rect.left),
          top: horizontal ? 0 : Math.max(0, box.top - rect.top),
          right: Math.max(0, rect.right - box.right),
          bottom: horizontal ? 0 : Math.max(0, rect.bottom - box.bottom),
        };
        if (Math.max(...Object.values(spill)) > tolerance) {
          collisions.push({ ...evidence, kind: 'spill', competitor, box: roundBox(box), spill: roundBox(spill) });
        }
      }
      const earlierLines = label === undefined ? [] : lines.slice(0, index).map((box, prior) => ({
        box, competitor: 'own-line', competitorLabel: label, competitorLine: prior + 1,
      }));
      for (const { competitor, box, competitorLabel, competitorLine } of [...obstacles, ...earlierLines]) {
        const width = Math.min(rect.right, box.right) - Math.max(rect.left, box.left);
        const height = Math.min(rect.bottom, box.bottom) - Math.max(rect.top, box.top);
        if (width > tolerance && height > tolerance) {
          collisions.push({
            ...evidence, kind: 'overlap', competitor, box: roundBox(box),
            overlapWidth: round(width), overlapHeight: round(height),
            ...(competitorLine === undefined ? {} : { competitorLabel, competitorLine }),
          });
        }
      }
    }
    return collisions;
  }

  function record(target, text, collisions) {
    if (!collisions.length) return;
    const { role, owner, nodeId, label } = text;
    target.push({ role, owner, ...(nodeId === undefined ? {} : { nodeId }), label, collisions });
  }

  const labelOf = element => element.textContent.trim().replace(/\s+/g, ' ');
  const decorations = [
    '[data-semantic-sigil]', '[data-brand-mark]', '[data-change-badge]', '.archify-drilldown-mark',
    '.tree-accent', '.tree-socket', '.tl-accent',
  ];
  const badgeSelector = '[data-change-badge]';
  const canvasBounds = { competitor: 'canvas', box: canvas };
  const cards = [];
  for (const node of nodes) {
    const nodeId = node.getAttribute('data-node-id');
    const card = obstacle(direct(node, 'rect.c-mask'), 'own-card');
    if (!card) continue;
    cards.push({ ...card, competitor: 'node:' + nodeId, element: node });
    if (!showcase) continue;

    const marks = Array.from(node.children).flatMap(element => {
      const selector = decorations.find(selector => element.matches(selector));
      return selector ? [obstacle(element, selector)].filter(Boolean) : [];
    });
    const siblings = [];
    for (const element of node.querySelectorAll(':scope > text')) {
      const lines = measureText(element);
      if (!lines.length) continue;
      const role = element.matches('[data-node-label]') ? 'node-title'
        : element.matches('.tl-time') ? 'timeline-time'
        : element.matches('[data-detail="context"]') ? 'node-context' : 'node-detail';
      const label = labelOf(element);
      record(primaryLabelCollisions, { role, owner: nodeId, nodeId, label },
        findCollisions(lines, [canvasBounds, card], [...marks, ...siblings], label));
      siblings.push(...lines.map((box, index) => ({ competitor: role, competitorLabel: label, competitorLine: index + 1, box })));
    }
  }

  function nextCaption(frame) {
    let label = frame.nextElementSibling;
    if (label?.matches('[data-composition-frame-kind="exception-lane"]')) label = label.nextElementSibling;
    return label?.matches('text') ? label : null;
  }

  const laterCards = label => cards.filter(card =>
    label && (label.compareDocumentPosition(card.element) & Node.DOCUMENT_POSITION_FOLLOWING));

  function checkCaption(element, role, owner, bounds, obstacles, badges = []) {
    const lines = measureText(element);
    if (!lines.length) return;
    const text = { label: labelOf(element), role, owner };
    if (showcase) {
      const marks = badges.map(badge => obstacle(badge, badgeSelector)).filter(Boolean);
      record(primaryLabelCollisions, text,
        findCollisions(lines, [canvasBounds, ...bounds.filter(Boolean)], [...obstacles, ...marks], text.label));
    }
    if (role === 'workflow-group') {
      // Native Workflow node masks paint in document order, after the group
      // captions. An intersection with an earlier card leaves the text visible.
      record(workflowGroupCaptionAdvisories, text, findCollisions(lines, [], laterCards(element)));
    }
  }

  const frameId = element => element.getAttribute('data-composition-frame-id');
  const frames = Array.from(svg.querySelectorAll('[data-graph-role="structural-frame"]'));
  const frameById = new Map(frames.map(element => [frameId(element), element]));
  const ownBadges = group => Array.from(group.querySelectorAll(':scope > ' + badgeSelector));
  if (showcase && diagramType === 'architecture') {
    for (const group of svg.querySelectorAll('[data-graph-role="structural-frame-label"]')) {
      const id = frameId(group);
      checkCaption(direct(group, 'text[data-boundary-label]'), 'architecture-boundary', id, [
        obstacle(frameById.get(id), 'own-frame', true), obstacle(direct(group, 'rect.c-mask'), 'own-label-mask'),
      ], cards, ownBadges(group));
    }
  }
  if (diagramType === 'workflow' || (showcase && diagramType === 'dataflow')) {
    const kinds = diagramType === 'workflow' ? (showcase ? ['lane', 'group'] : ['group']) : ['stage'];
    for (const frame of frames) {
      const kind = frame.getAttribute('data-composition-frame-kind');
      if (!kinds.includes(kind)) continue;
      const label = nextCaption(frame);
      const badge = label?.nextElementSibling;
      checkCaption(label, diagramType + '-' + kind, frameId(frame), [obstacle(frame, 'own-frame', kind === 'group')],
        kind === 'group' ? [] : cards, badge?.matches(badgeSelector) ? [badge] : []);
    }
    if (showcase && diagramType === 'workflow') {
      for (const [index, chip] of Array.from(svg.querySelectorAll('rect.phase-chip')).entries()) {
        const label = nextCaption(chip);
        const badge = label?.nextElementSibling;
        checkCaption(label, 'workflow-phase', String(index), [obstacle(chip, 'phase-chip')],
          cards, badge?.matches(badgeSelector) ? [badge] : []);
      }
    }
  }
  if (showcase && diagramType === 'sequence') {
    for (const group of svg.querySelectorAll('[data-graph-role="segment-label"]')) {
      const id = group.getAttribute('data-segment-id');
      checkCaption(direct(group, 'text'), 'sequence-segment', id, [
        obstacle(frameById.get(id), 'own-frame', true), obstacle(direct(group, 'rect.c-mask'), 'own-label-mask'),
      ], cards, ownBadges(group));
    }
    for (const group of svg.querySelectorAll('g[data-edge-from][data-edge-to]')) {
      const id = group.getAttribute('data-edge-id')
        ?? [group.getAttribute('data-edge-from'), group.getAttribute('data-edge-to')].join('>');
      checkCaption(direct(group, 'text[data-detail="context"]'), 'sequence-note', id, [
        obstacle(direct(group, '[data-graph-role="message-note-background"]'), 'note-mask'),
      ], cards);
    }
  }
  if (showcase && diagramType === 'timeline') {
    for (const group of svg.querySelectorAll('g[data-timeline-lane]')) {
      const label = direct(group, 'text');
      checkCaption(label, 'timeline-lane', group.getAttribute('data-timeline-lane'), [
        obstacle(direct(group, 'rect.tl-lane'), 'own-frame'),
      ], laterCards(label), ownBadges(group));
    }
  }

  return {
    diagramType,
    primaryLabelCheckStatus: showcase ? (measuredLabels > 0 ? 'checked' : 'unavailable') : undefined,
    primaryLabelCollisions,
    workflowGroupCaptionAdvisories,
  };
})(svg, diagram, qualityProfile === 'showcase', visible);
        diagramType = nativeLabels.diagramType || diagramType;
        primaryLabelCollisions = nativeLabels.primaryLabelCollisions || [];
      }
      var stage = diagram && (diagram.querySelector(':scope > .diagram-stage') || svg);
      var legend = svg && svg.querySelector('[data-legend]');
      var navigationDock = diagram && diagram.querySelector('.diagram-nav');
      var viewBox = svg && svg.viewBox && svg.viewBox.baseVal;
      var diagramWidth = svg ? svg.getBoundingClientRect().width : 0;
      var viewBoxWidth = viewBox ? viewBox.width : 0;
      var scale = viewBoxWidth > 0 ? Math.min(1, diagramWidth / viewBoxWidth) : 0;
      var minimum = null;
      var minimumNonEdge = null;
      var minimumEdge = null;
      if (svg && scale > 0) {
        Array.from(svg.querySelectorAll('text[data-node-label], text[data-boundary-label], text[data-detail="context"], g[data-detail="context"] text')).forEach(function (text) {
          if (text.getAttribute('data-detail') === 'fine' || text.closest('[data-detail="fine"]')) return;
          var edge = text.closest('[data-edge-from][data-edge-to]');
          var node = text.closest('[data-node-id]');
          var context = text.getAttribute('data-detail') === 'context' || Boolean(text.closest('g[data-detail="context"]'));
          var detail = text.hasAttribute('data-node-label')
            ? 'primary'
            : text.hasAttribute('data-boundary-label') ? 'boundary'
              : context && edge ? 'edge' : 'context';
          if (detail === 'context' && !node) return;
          var sourceFontPx;
          if (qualityProfile === 'showcase') {
            var runs = [];
            (function collectTextRuns(el) {
              var hasDirectChars = false;
              for (var child = el.firstChild; child; child = child.nextSibling) {
                if (child.nodeType === 3 && (child.nodeValue || '').trim().length > 0) hasDirectChars = true;
                else if (child.nodeType === 1 && child.tagName && child.tagName.toLowerCase() === 'tspan') collectTextRuns(child);
              }
              if (hasDirectChars) {
                var px = parseFloat(getComputedStyle(el).fontSize);
                if (Number.isFinite(px)) runs.push(px);
              }
            })(text);
            sourceFontPx = runs.length ? Math.min.apply(null, runs) : NaN;
          } else {
            sourceFontPx = parseFloat(text.getAttribute('font-size') || '');
          }
          if (!Number.isFinite(sourceFontPx)) return;
          var projectedFontPx = sourceFontPx * scale;
          var entry = {
            text: (text.textContent || '').trim(),
            detail: detail,
            owner: edge ? {
              kind: 'edge',
              id: edge.getAttribute('data-edge-id'),
              from: edge.getAttribute('data-edge-from'),
              to: edge.getAttribute('data-edge-to')
            } : node ? { kind: 'node', id: node.getAttribute('data-node-id') }
              : detail === 'boundary' ? { kind: 'boundary', id: null } : null,
            sourceFontPx: sourceFontPx,
            projectedFontPx: projectedFontPx
          };
          if (!minimum || projectedFontPx < minimum.projectedFontPx) minimum = entry;
          if (detail === 'edge') {
            if (!minimumEdge || projectedFontPx < minimumEdge.projectedFontPx) minimumEdge = entry;
          } else if (!minimumNonEdge || projectedFontPx < minimumNonEdge.projectedFontPx) {
            minimumNonEdge = entry;
          }
        });
      }
      function intersectionArea(a, b) {
        if (!a || !b || !a.width || !a.height || !b.width || !b.height) return 0;
        var width = Math.max(0, Math.min(a.right, b.right) - Math.max(a.left, b.left));
        var height = Math.max(0, Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top));
        return width * height;
      }
      var legendRect = legend ? legend.getBoundingClientRect() : null;
      var stageRect = window.Archify && Archify.viewerChromeLayout
        && typeof Archify.viewerChromeLayout.stageRect === 'function'
        ? Archify.viewerChromeLayout.stageRect()
        : (stage ? stage.getBoundingClientRect() : null);
      // The dock may lift to the viewport floor while the page scrolls; the
      // stage contract is about its resting position.
      var navigationDockRect = !navigationDock ? null
        : window.Archify && Archify.viewerChromeLayout && typeof Archify.viewerChromeLayout.dockRect === 'function'
          ? Archify.viewerChromeLayout.dockRect()
          : navigationDock.getBoundingClientRect();
      var stageDockIntersectionArea = intersectionArea(stageRect, navigationDockRect);
      var viewerChromeReceipt = window.Archify && Archify.viewerChromeLayout
        && typeof Archify.viewerChromeLayout.receipt === 'function'
        ? Archify.viewerChromeLayout.receipt()
        : null;
      // Read rendered boxes only; source ownership, offsets and hard pins are unknown.
      var workflowLanes = svg ? Array.from(svg.querySelectorAll('rect[data-composition-frame-kind="lane"]')).map(function (lane) {
        var rect = lane.getBoundingClientRect();
        var members = Array.from(svg.querySelectorAll('g[data-node-id]')).map(function (node) {
          var box = node.querySelector('rect');
          if (!box) return null;
          var bounds = box.getBoundingClientRect();
          if (bounds.top < rect.top - 1 || bounds.bottom > rect.bottom + 1
            || bounds.left < rect.left - 1 || bounds.right > rect.right + 1) return null;
          return { id: node.getAttribute('data-node-id'), top: bounds.top, bottom: bounds.bottom };
        }).filter(Boolean);
        var top = members.length ? members.reduce(function (minimum, node) { return Math.min(minimum, node.top); }, Infinity) : null;
        var bottom = members.length ? members.reduce(function (maximum, node) { return Math.max(maximum, node.bottom); }, -Infinity) : null;
        return {
          frameId: lane.getAttribute('data-composition-frame-id'),
          heightPx: Math.round(rect.height),
          nodeCount: members.length,
          nodeIds: members.slice(0, 12).map(function (node) { return node.id; }),
          nodeSpanPx: top === null ? null : Math.round(bottom - top),
          spaceAboveNodesPx: top === null ? null : Math.round(top - rect.top),
          spaceBelowNodesPx: bottom === null ? null : Math.round(rect.bottom - bottom)
        };
      }).sort(function (a, b) { return b.heightPx - a.heightPx; }).slice(0, 6) : [];
      // Vertical page budget: every block that stacks above or below the SVG,
      // so an overflow receipt can say which part must give up how many pixels.
      function outerHeight(element) {
        if (!element) return 0;
        var style = window.getComputedStyle(element);
        if (element.hidden || style.display === 'none') return 0;
        return element.getBoundingClientRect().height
          + (parseFloat(style.marginTop) || 0) + (parseFloat(style.marginBottom) || 0);
      }
      var bodyStyle = window.getComputedStyle(document.body);
      var diagramStyle = diagram ? window.getComputedStyle(diagram) : null;
      var svgHeight = svg ? svg.getBoundingClientRect().height : 0;
      var cardsEl = reader && reader.querySelector('.cards');
      var hasVisibleCards = Boolean(cardsEl && cardsEl.children.length && !cardsEl.hidden && window.getComputedStyle(cardsEl).display !== 'none');
      var notesBelowFold = Boolean(reader)
        && document.documentElement.getAttribute('data-reader-layout') === 'adaptive'
        && document.documentElement.getAttribute('data-onescreen') !== 'true'
        && Boolean(svg && svg.getAttribute('data-reader-fit') === 'intrinsic-height')
        && hasVisibleCards;
      var pageComposition = {
        bodyPaddingPx: Math.round((parseFloat(bodyStyle.paddingTop) || 0) + (parseFloat(bodyStyle.paddingBottom) || 0)),
        headerPx: Math.round(outerHeight(reader && reader.querySelector('.header'))),
        diagramChromePx: Math.round(outerHeight(diagram) - svgHeight),
        svgPx: Math.round(svgHeight),
        cardsPx: notesBelowFold ? 0 : Math.round(outerHeight(reader && reader.querySelector('.cards'))),
        viewBoxHeight: viewBox ? viewBox.height : 0
      };
      var svgRect = svg && svg.getBoundingClientRect();
      var diagramRect = diagram && diagram.getBoundingClientRect();
      var documentScrollUnclipped = Boolean(svgRect && diagramRect
        && svgRect.top >= diagramRect.top - 1 && svgRect.left >= diagramRect.left - 1
        && svgRect.bottom <= diagramRect.bottom + 1 && svgRect.right <= diagramRect.right + 1
        && diagram.scrollHeight <= diagram.clientHeight + 1
        && diagram.scrollWidth <= diagram.clientWidth + 1
        && [document.documentElement, document.body].every(function (element) {
          return !['hidden', 'clip'].includes(window.getComputedStyle(element).overflowY);
        }));
      return {
        pageComposition: pageComposition,
        innerWidth: window.innerWidth,
        innerHeight: window.innerHeight,
        scrollWidth: Math.ceil(document.documentElement.scrollWidth),
        // Bottom notes and index are reading material below the fold; the
        // Reader excludes them from the one-screen fit, and so does this check.
        // The feedback footer always sits last, below the fold, for the same reason.
        scrollHeight: Math.max(window.innerHeight, Math.ceil(document.documentElement.scrollHeight - (
          notesBelowFold ? outerHeight(cardsEl) : 0) - outerHeight(document.querySelector('.page-feedback')))),
        resolvedTheme: document.documentElement.getAttribute('data-theme') || '',
        readerLayout: document.documentElement.getAttribute('data-reader-layout') || null,
        readerOverflow: document.documentElement.getAttribute('data-reader-overflow') || null,
        readerFit: svg ? svg.getAttribute('data-reader-fit') : null,
        diagramType: diagramType,
        qualityProfile: qualityProfile,
        primaryLabelCollisions: primaryLabelCollisions,
        primaryLabelCheckStatus: nativeLabels.primaryLabelCheckStatus,
        workflowGroupCaptionAdvisories: nativeLabels.workflowGroupCaptionAdvisories,
        documentScrollUnclipped: documentScrollUnclipped,
        readerWidth: reader ? reader.getBoundingClientRect().width : 0,
        diagramWidth: diagramWidth,
        viewBoxWidth: viewBoxWidth,
        workflowLanes: workflowLanes,
        minimumProjectedNodeTextPx: minimum ? minimum.projectedFontPx : null,
        minimumProjectedNonEdgeTextPx: minimumNonEdge ? minimumNonEdge.projectedFontPx : null,
        minimumProjectedEdgeTextPx: minimumEdge ? minimumEdge.projectedFontPx : null,
        minimumProjectedNodeText: minimum ? minimum.text : null,
        minimumProjectedNodeTextDetail: minimum ? minimum.detail : null,
        minimumProjectedNodeTextOwner: minimum ? minimum.owner : null,
        hasLegend: Boolean(legendRect && legendRect.width && legendRect.height),
        hasNavigationDock: Boolean(navigationDockRect && navigationDockRect.width && navigationDockRect.height),
        legendDockIntersectionArea: stageDockIntersectionArea > 0
          ? intersectionArea(legendRect, navigationDockRect)
          : 0,
        dockStageIntersectionArea: stageDockIntersectionArea,
        dockStageGap: stageRect && navigationDockRect ? navigationDockRect.top - stageRect.bottom : null,
        viewerChromeRequiredGap: viewerChromeReceipt ? viewerChromeReceipt.gap : null,
        viewerChromeReserve: viewerChromeReceipt ? viewerChromeReceipt.reserve : 0,
        viewerChromeActive: viewerChromeReceipt ? viewerChromeReceipt.active : false
      };
    })()