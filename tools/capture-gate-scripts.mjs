// Derives the browser-gate page scripts from upstream (C:\projects\archify at v3.3.5). Run from the repo root:
//   node tools/capture-gate-scripts.mjs
// Writes upstream/viewer-gate/{settle,metrics}.js and upstream/explainer-gate/*.js. Never edit those by hand.
//
// Until v3.2.0 these were cut from upstream's sources by line range. Since v3.3.x the two viewer-gate scripts are
// template literals that interpolate imported values (REMOVE_UPDATE_NOTICE_SCRIPT, visibleInDiagram,
// inspectNativePrimaryLabels), so the files hold what upstream passes to Runtime.evaluate: the literal, evaluated with
// upstream's own values. The explainer functions are passed as `fn.toString()`, which is their source text.

import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const SKILL = 'C:/projects/archify/archify';
const OUT = path.resolve('upstream');
const read = file => fs.readFileSync(path.join(SKILL, file), 'utf8').replace(/\r\n/g, '\n');

function between(source, startAnchor, endAnchor, label) {
  const first = source.indexOf(startAnchor);
  if (first < 0 || source.indexOf(startAnchor, first + 1) >= 0) throw new Error(`${label}: start anchor must occur exactly once`);
  const from = first + startAnchor.length;
  const to = source.indexOf(endAnchor, from);
  if (to < 0) throw new Error(`${label}: end anchor not found`);
  return source.slice(from, to);
}

// --- viewer gate -----------------------------------------------------------------------------------------------------
const { REMOVE_UPDATE_NOTICE_SCRIPT } = await import(pathToFileURL(path.join(SKILL, 'bin/update-notice.mjs')).href);
const { inspectNativePrimaryLabels, visibleInDiagram } = await import(pathToFileURL(path.join(SKILL, 'bin/visual-check-metrics.mjs')).href);
const browser = read('bin/visual-check-browser.mjs');
const scope = { REMOVE_UPDATE_NOTICE_SCRIPT, inspectNativePrimaryLabels, visibleInDiagram };

function evaluatedLiteral(startAnchor, endAnchor, label, expected) {
  // The literal's body, from `(function () {` through `})()`.
  const body = '(function () {' + between(browser, startAnchor, endAnchor, label) + '})()';
  const used = [...body.matchAll(/\$\{([^}]*)\}/g)].map(match => match[1]);
  if (JSON.stringify(used) !== JSON.stringify(expected)) {
    throw new Error(`${label}: interpolations are ${JSON.stringify(used)}, expected ${JSON.stringify(expected)}`);
  }
  // Evaluating the literal (not slicing it) also resolves any template-literal escape the way upstream's runtime does.
  return new Function(...Object.keys(scope), 'return `' + body + '`;')(...Object.values(scope));
}

const settle = evaluatedLiteral(
  '    await evaluate(this.cdp, sessionId, `(function () {',
  '})()`, true);',
  'settle',
  ['REMOVE_UPDATE_NOTICE_SCRIPT'],
);
const metrics = evaluatedLiteral(
  '    const metrics = await evaluate(this.cdp, sessionId, `(function () {',
  '})()`);',
  'metrics',
  ['visibleInDiagram', 'inspectNativePrimaryLabels'],
);

// --- explainer gate --------------------------------------------------------------------------------------------------
const explainer = read('explainer/browser-check.mjs');

function topLevelFunction(header, label) {
  // A top-level function: from its header line to the first line that is exactly `}`. This is `fn.toString()`.
  const start = explainer.indexOf('\n' + header);
  if (start < 0 || explainer.indexOf('\n' + header, start + 1) >= 0) throw new Error(`${label}: header must occur exactly once`);
  const end = explainer.indexOf('\n}\n', start);
  if (end < 0) throw new Error(`${label}: closing brace not found`);
  const text = explainer.slice(start + 1, end + 2);
  new Function('return (' + text + ')');   // must parse as one function expression
  return text;
}

const files = {
  'viewer-gate/settle.js': settle,
  'viewer-gate/metrics.js': metrics,
  'explainer-gate/measure-native-previews.js': topLevelFunction('function measureNativePreviews() {', 'measureNativePreviews'),
  'explainer-gate/showcase-reading-contract.js': topLevelFunction('function showcaseReadingContract() {', 'showcaseReadingContract'),
  'explainer-gate/measure-public-html.js': topLevelFunction('async function measurePublicHtml(nativeClipping=true) {', 'measurePublicHtml'),
};
for (const [name, text] of Object.entries(files)) {
  fs.mkdirSync(path.dirname(path.join(OUT, name)), { recursive: true });
  fs.writeFileSync(path.join(OUT, name), text);   // no trailing newline, as before
  console.log(name, Buffer.byteLength(text));
}
