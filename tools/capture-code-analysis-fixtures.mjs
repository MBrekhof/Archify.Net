#!/usr/bin/env node

// Dev-time only (PORT-040 to PORT-042, Code Analysis C1 to C3, and PORT-038). Two jobs, from the repo root with Node 24 and C:\projects\archify at tag v3.5.0:
//   node tools/capture-code-analysis-fixtures.mjs          copies the module files the port embeds, then mints every case
//   node tools/capture-code-analysis-fixtures.mjs --copy   copies only
//   node tools/capture-code-analysis-fixtures.mjs --only=serve   copies, then mints one group again
//
// 1. upstream/modules/code-analysis/: the files the port reads at run time, verbatim, except the JSON-pointer edits of
//    tools/code-analysis-schema-patch.json (the port's extended raw-facts schema, PORT-017 decision 8 and PORT-048); a patched file is
//    re-serialised as JSON.stringify(…, null, 2). overlay/ (PORT-042) also gets files extracted from upstream's modules,
//    messages.zh-CN.json, messages.zh-TW.json and prelude.js, and the text edits of CLIENT_EDITS for C# and declared languages.
// 2. tests/fixtures/code-analysis/: the analysed trees (trees/<name>/), the facts upstream's own extractor writes for them
//    (facts/<sha16>.json, stableJson) and one fixture per case (<group>/<name>.json):
//      { tree, files, steps: [ {args, facts, exit, stdout, stderr, written} | {edit: {file, from, to}} | {set: {file, path, value}}
//        | {write: {file, text}} ] }   (text null deletes the file; <HEAD> in a `git: true` case is the tree's commit)
//    A run step runs `node <SKILL>/bin/archify.mjs code-analysis <args>` in the case's workdir (the tree at repo/, `files` beside
//    it). `facts` names the facts file extracted from the workdir just before the run (null when extraction fails, e.g. no
//    such root); the C# test passes it as `--facts <its fixture path>` right after the root. `written` holds every file
//    outside repo/ the run created or changed. Output is tokenised as capture-cli-fixtures.mjs does: the workdir becomes
//    <WORK>, the skill root <SKILL>, both raw and JSON-escaped.
//    In a page (repo.analysis.html) the delivered diagram around the injection becomes <PAGE:sha256> and each client asset
//    <ASSET:name>; architecture.html is kept as its sha256. Ids, the --ir temp name and the owner identity are masked.
//    Question cases run on a temporary copy of upstream with the edits of QUESTION_EDITS, which admit csharp and declared languages; their C#
//    facts are the port's own (code-analysis-question-facts.json). The task usage becomes <TASK-USAGE>, the check time <NOW>.
//    Serve cases (PORT-037) have `args` for `startAnalysisView` and request steps { send, headers, body, facts, status, type, response, written };
//    <TOKEN> and <ADDRESS> stand for the start's token and 127.0.0.1:port, the page script's parts for <ASSET:name>.
//    units.json: upstream's own functions on single inputs (URLs, line hashes, source decoding, SARIF formats).
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { EXT_TREE, EXTERNAL_CASES, UNITS } from './code-analysis-external-seeds.mjs';
import { PAGE_TREE, PREPARE_CASES } from './code-analysis-page-seeds.mjs';
import { CHANGE_CASES, CS_TREE, DECLARED_TREE, QUESTION_CASES, QUESTION_EDITS, TASK_CASES } from './code-analysis-question-seeds.mjs';
import { SERVE_CASES } from './code-analysis-serve-seeds.mjs';

const UP = 'C:/projects/archify/archify';
const MODULE = `${UP}/modules/code-analysis`;
const ROOT = path.resolve(fileURLToPath(import.meta.url), '..', '..');
const repo = (rel) => path.join(ROOT, rel);

// --- 1. the embedded copy -------------------------------------------------------------------------------------------
const COPIED = ['config/defaults.json', 'package.json', ...['raw-facts', 'module-graph', 'findings', 'baseline', 'ai-task']
  .map((name) => `schemas/${name}.schema.json`), ...['sarif-schema-2.1.0.json', 'OASIS-LICENSE.md', 'CODEQL-LICENSE.txt'].map((name) => `import/vendor/${name}`),
  ...['overlay.css', 'entry.css', 'atlas.css', 'atlas3d.css', 'verification.js', 'overlay.js', 'atlas.js', 'atlas3d.js'].map((name) => `overlay/client/${name}`),
  'overlay/vendor/three.min.js', 'overlay/vendor/THREE-LICENSE.txt'];
// PORT-042 decision 8, PORT-048: C# and declared languages read like Java (structural dependencies, no import-time claims). A declared
// language has no entry in LANGS: overlay.js falls back to the id, which is its name. Upstream calls the structural cycles of every
// language Java (UPSTREAM-020), Kotlin's too, and has no name for Kotlin; named() puts the right name in.
const CLIENT_EDITS = [
  ["cpp: 'C++' };", "cpp: 'C++', kotlin: 'Kotlin', csharp: 'C#' };\n  function named(text) { return text.replace('Java', LANGS[data.repository.language] || data.repository.language || 'Java'); }"],
  ["var kind = data.repository.language === 'java' ? tr(\"Java source dependency\")", "var kind = data.repository.language && ['ts', 'py', 'go', 'rust', 'c', 'cpp'].indexOf(data.repository.language) < 0 ? named(tr(\"Java source dependency\"))"],
  ["structural ? tr(\"Java source dependency · solid\")", "structural ? named(tr(\"Java source dependency · solid\"))"],
  ["structural ? tr(\"A recorded Java import or type reference; class initialization behavior was not assessed.\")", "structural ? named(tr(\"A recorded Java import or type reference; class initialization behavior was not assessed.\"))"],
  ["tr(\"Structural Java source dependencies. Class initialization order and runtime failure were not assessed.\")", "named(tr(\"Structural Java source dependencies. Class initialization order and runtime failure were not assessed.\"))"],
  ["plural(unresolved, c.language === 'java' ?", "plural(unresolved, c.language && ['ts', 'py', 'go', 'rust', 'c', 'cpp'].indexOf(c.language) < 0 ?"],
];
const PATCH = JSON.parse(fs.readFileSync(repo('tools/code-analysis-schema-patch.json'), 'utf8'));
fs.rmSync(repo('upstream/modules/code-analysis'), { recursive: true, force: true });
for (const rel of COPIED) {
  const target = repo(`upstream/modules/code-analysis/${rel}`);
  fs.mkdirSync(path.dirname(target), { recursive: true });
  const edits = PATCH.filter((p) => p.file === rel);
  if (!edits.length) { fs.copyFileSync(`${MODULE}/${rel}`, target); continue; }
  const doc = JSON.parse(fs.readFileSync(`${MODULE}/${rel}`, 'utf8'));
  for (const edit of edits) {
    const keys = edit.path.split('/').slice(1), last = keys.pop();
    const parent = keys.reduce((node, key) => node[key], doc), array = parent[last];
    if (array === undefined) throw new Error(`patch target does not exist: ${rel}${edit.path}`);
    if (edit.set) { parent[last] = edit.set; continue; }
    if (!Array.isArray(array)) throw new Error(`patch target is not an array: ${rel}${edit.path}`);
    array.push(...edit.append);
  }
  fs.writeFileSync(target, JSON.stringify(doc, null, 2) + '\n');
}
{
  const load = (rel) => import(pathToFileURL(`${MODULE}/${rel}`).href);
  const { createTranslator, messagesFor } = await load('overlay/i18n.mjs');
  const { createTaskId } = await load('lib/task-id.mjs');
  const { evaluateVerification } = await load('lib/verification.mjs');
  const put = (name, text) => fs.writeFileSync(repo(`upstream/modules/code-analysis/overlay/${name}`), text);
  for (const locale of ['zh-CN', 'zh-TW']) put(`messages.${locale}.json`, JSON.stringify(messagesFor(locale), null, 2) + '\n');
  // overlay/inject.mjs's JS constant up to its first client asset.
  put('prelude.js', `window.__archifyMakeAnalysisTranslator = ${createTranslator.toString()};\n`
    + `window.__archifyCreateVerificationTaskId = ${createTaskId.toString()};\n`
    + `window.__archifyEvaluateVerification = ${evaluateVerification.toString()};\n`);
  // bin/serve.mjs writes its page script with client.toString(), which is the text of the function (PORT-037).
  const serve = fs.readFileSync(`${MODULE}/bin/serve.mjs`, 'utf8');
  const start = serve.indexOf('\nfunction client(') + 1;
  put('serve-client.js', serve.slice(start, serve.indexOf('\n}\n', start) + 2));
  const overlay = repo('upstream/modules/code-analysis/overlay/client/overlay.js');
  let text = fs.readFileSync(overlay, 'utf8');
  for (const [from, to] of CLIENT_EDITS) {
    if (text.split(from).length !== 2) throw new Error(`client edit anchor does not occur once: ${from}`);
    text = text.replace(from, () => to);
  }
  fs.writeFileSync(overlay, text);
}
if (process.argv.includes('--copy')) process.exit(0);

// --- 2. fixtures ----------------------------------------------------------------------------------------------------
if (!new Intl.Collator().resolvedOptions().locale.startsWith('en')) throw new Error('cycle.mjs:63 sorts with the default locale; run under an en locale');

const FIX = 'tests/fixtures/code-analysis';
const ONLY = process.argv.find((arg) => arg.startsWith('--only='))?.slice(7);
fs.rmSync(repo(ONLY ? `${FIX}/${ONLY}` : FIX), { recursive: true, force: true });
const writeFile = (rel, text) => { fs.mkdirSync(path.dirname(repo(rel)), { recursive: true }); fs.writeFileSync(repo(rel), text); };

const tmpRoot = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'archify-ca-fixtures-')));
process.on('exit', () => fs.rmSync(tmpRoot, { recursive: true, force: true }));
if (spawnSync('git', ['-C', tmpRoot, 'rev-parse', '--show-toplevel'], { encoding: 'utf8' }).status === 0) throw new Error('the temp directory is inside a git repository');
const SKILL = path.join(tmpRoot, 'skill');
fs.cpSync(UP, SKILL, { recursive: true, filter: (src) => !path.relative(UP, src).split(path.sep).includes('node_modules') });
// `task --question` for the port's own languages: upstream's reader with the edits of code-analysis-question-seeds.mjs (PORT-038).
for (const [rel, from, to] of QUESTION_EDITS) {
  const file = path.join(SKILL, 'modules/code-analysis', rel);
  const text = fs.readFileSync(file, 'utf8');
  if (text.split(from).length !== 2) throw new Error(`question edit anchor does not occur once in ${rel}: ${from}`);
  fs.writeFileSync(file, text.replace(from, () => to));
}
const cli = path.join(SKILL, 'bin', 'archify.mjs');
const { USAGE: TASK_USAGE } = await import(pathToFileURL(path.join(SKILL, 'modules/code-analysis/bin/task.mjs')).href);
const env = { ...process.env, ARCHIFY_UPDATE_CHECK_DISABLED: '1' };
for (const k of Object.keys(env)) if (k.startsWith('ARCHIFY_') && k !== 'ARCHIFY_UPDATE_CHECK_DISABLED') delete env[k];
const { extractFacts, loadConfig } = await import(pathToFileURL(path.join(SKILL, 'modules/code-analysis/lib/analysis.mjs')).href);
const { stableJson } = await import(pathToFileURL(path.join(SKILL, 'modules/code-analysis/lib/snapshot.mjs')).href);

const escaped = (p) => p.replaceAll('\\', '\\\\');
function tokenise(text, work) {
  let t = text.replaceAll(TASK_USAGE, '<TASK-USAGE>').replaceAll(JSON.stringify(TASK_USAGE).slice(1, -1), '<TASK-USAGE>');   // the port has its own
  t = t.replace(/("checkedAt": ?"|\(checked )\d{4}-\d\d-\d\dT[\d:.]+Z/g, '$1<NOW>');
  for (const [p, token] of [[work, '<WORK>'], [SKILL, '<SKILL>']]) t = t.replaceAll(escaped(p), token).replaceAll(p, token).replaceAll(p.replaceAll('\\', '/'), token);   // the last: git's spelling
  if (t.includes(tmpRoot) || t.includes(escaped(tmpRoot)) || t.includes(path.basename(tmpRoot))) throw new Error(`untokenised temp path:\n${t}`);
  return t;
}

// Trees: upstream's fixtures, plus small Python trees written here, each copied to trees/<name>.
const UPSTREAM_TREES = ['py-basic', 'py-tasks', 'java-basic', 'ts-basic', 'mixed'];
for (const name of UPSTREAM_TREES) fs.cpSync(`${MODULE}/test/fixtures/${name}`, repo(`${FIX}/trees/${name}`), { recursive: true });
const SEED_TREES = {
  ext: EXT_TREE,
  'cs-question': CS_TREE,
  'declared-question': Object.fromEntries(Object.entries(DECLARED_TREE).map(([rel, text]) => [rel, text.replaceAll('\r\n', '\n')])),
  page: PAGE_TREE,
  // hub, concentration (reach, size, file), internal-leak (configured entry and detected entry), module and file cycles,
  // a deferred (function-level) import cycle.
  'py-rules': {
    'core/__init__.py': '',
    'core/base.py': 'from util import helpers\n\n\ndef base():\n    return helpers.helper()\n',
    'util/__init__.py': '',
    'util/helpers.py': 'from core import base\n\n\ndef helper():\n    return 1\n\n\ndef use():\n    return base.base()\n',
    'svc/__init__.py': '',
    'svc/api.py': 'from core import base\nfrom util import helpers\nfrom store import repo\nfrom web import views\nfrom jobs import tasks\n\n\ndef handle():\n    return base.base() + helpers.helper()\n',
    'store/__init__.py': '',
    'store/repo.py': 'from svc import api\n\n\ndef save():\n    return api.handle()\n',
    'store/cache.py': 'def get():\n    return None\n',
    'store/index_rows.py': 'def rows():\n    return []\n',
    'web/views.py': 'from svc import api\nfrom store import cache\n\n\ndef view():\n    return api.handle()\n',
    'jobs/tasks.py': 'from svc import api\nfrom store import index_rows\n\n\ndef run():\n    return api.handle()\n',
    'cli/main.py': 'from svc import api\nfrom store import cache, index_rows\n\n\ndef main():\n    return api.handle()\n',
    'lazy/first.py': 'def first():\n    from lazy import second\n    return second.second()\n',
    'lazy/second.py': 'from lazy import first\n\n\ndef second():\n    return first.first\n',
    'big/__init__.py': '',
    'big/bulk.py': Array.from({ length: 60 }, (_, i) => `def f${i}():\n    return ${i}\n`).join('\n'),
  },
  // The Java (structural) branches of import-cycle and cycle.
  'java-cycle': {
    'pom.xml': '<project><modelVersion>4.0.0</modelVersion><groupId>x</groupId><artifactId>y</artifactId><version>1</version></project>\n',
    'src/main/java/com/example/orders/Order.java': 'package com.example.orders;\n\nimport com.example.billing.Invoice;\n\npublic class Order {\n    Invoice invoice() { return new Invoice(); }\n}\n',
    'src/main/java/com/example/billing/Invoice.java': 'package com.example.billing;\n\nimport com.example.orders.Order;\n\npublic class Invoice {\n    Order order() { return new Order(); }\n}\n',
    'src/main/java/com/example/shared/Money.java': 'package com.example.shared;\n\npublic class Money {\n    int cents;\n}\n',
  },
  // PORT-068: Kotlin as a known language. One build split by package, with a file cycle; then two build modules.
  'kotlin-cycle': {
    'build.gradle.kts': 'plugins { kotlin("jvm") }\n',
    'src/main/kotlin/com/example/orders/Order.kt': 'package com.example.orders\n\nimport com.example.billing.Invoice\n\nclass Order(val cents: Int) {\n    constructor() : this(0)\n\n    fun invoice(): Invoice = Invoice(this)\n}\n\nfun total(orders: List<Order>): Int {\n    var sum = 0\n    for (order in orders) {\n        if (order.cents > 0) sum = add(sum, order.cents)\n    }\n    return sum\n}\n\nprivate fun add(a: Int, b: Int): Int = a + b\n',
    'src/main/kotlin/com/example/billing/Invoice.kt': 'package com.example.billing\n\nimport com.example.orders.Order\n\nclass Invoice(val order: Order) {\n    val label: String\n        get() = "invoice ${order.cents}"\n}\n',
    'src/main/kotlin/com/example/shared/Money.kt': '\uFEFFpackage com.example.shared\n\nobject Money {\n    init { println("money") }\n}\n',
    'src/main/java/com/example/Legacy.java': 'package com.example;\n\npublic class Legacy {}\n',
  },
  'kotlin-builds': {
    'settings.gradle.kts': 'include(":app", ":core")\n',
    'app/build.gradle.kts': 'plugins { application }\n',
    'app/src/main/kotlin/app/Main.kt': 'package app\n\nimport core.Engine\n\nfun main() {\n    Engine().start()\n}\n',
    'core/build.gradle.kts': 'plugins { kotlin("jvm") }\n',
    'core/src/main/kotlin/core/Engine.kt': 'package core\n\nclass Engine {\n    fun start() {}\n}\n',
  },
};
for (const [name, files] of Object.entries(SEED_TREES)) for (const [rel, text] of Object.entries(files)) writeFile(`${FIX}/trees/${name}/${rel}`, text);

const json = (value) => JSON.stringify(value, null, 2) + '\n';
const PY_TASKS_CONFIG = fs.readFileSync(`${MODULE}/test/fixtures/py-tasks/analysis.config.json`, 'utf8');
const RULES_CONFIG = json({
  rules: { coupling: { hub: { fanIn: 3, fanOut: 3 }, concentration: { minModules: 2, fileLines: 100, reachShare: 0.3, sizeShare: 0.3 },
    internalLeak: { minFiles: 2 } } },
});
const IR = (components, connections = []) => json({ diagram_type: 'architecture', title: 'Seed', components, connections });
const TASKS_IR = IR([
  { id: 'ui', label: 'UI', sources: [{ path: 'ui' }] },
  { id: 'domain', label: 'Domain', sources: [{ path: 'domain' }] },
  { id: 'app', label: 'App', sources: [{ path: 'app/engine.py' }] },
  { id: 'empty', label: 'Empty', sources: [{ path: 'nowhere' }] },
], [{ from: 'ui', to: 'domain' }]);

// Cases: steps are argument lists (a run) or {edit}/{set} objects. 'repo' is the tree's path in the workdir.
const run = (...args) => args;
const CASES = {
  run: {
    'py-basic-json': { tree: 'py-basic', steps: [run('check', 'repo', '--json')] },
    'py-basic-out': { tree: 'py-basic', steps: [run('check', 'repo', '--out', 'out', '--json')] },
    'py-basic-text': { tree: 'py-basic', steps: [run('check', 'repo')] },
    'py-tasks-out': { tree: 'py-tasks', files: { 'config.json': PY_TASKS_CONFIG }, steps: [run('check', 'repo', '--config', 'config.json', '--out', 'out', '--json')] },
    'py-tasks-text': { tree: 'py-tasks', files: { 'config.json': PY_TASKS_CONFIG }, steps: [run('check', 'repo', '--config', 'config.json', '--out', 'out')] },
    'java-basic-out': { tree: 'java-basic', steps: [run('check', 'repo', '--out', 'out', '--json')] },
    'java-basic-text': { tree: 'java-basic', steps: [run('check', 'repo')] },
    'ts-basic-out': { tree: 'ts-basic', steps: [run('check', 'repo', '--out', 'out', '--json')] },
    'mixed-language-py': { tree: 'mixed', steps: [run('check', 'repo', '--language', 'py', '--json')] },
    'mixed-language-py-text': { tree: 'mixed', steps: [run('check', 'repo', '--language', 'py')] },
    'fail-on-never': { tree: 'py-tasks', steps: [run('check', 'repo', '--fail-on', 'never')] },
    'fail-on-error': { tree: 'py-tasks', steps: [run('check', 'repo', '--fail-on', 'error', '--json')] },
    'fail-on-info': { tree: 'py-basic', steps: [run('check', 'repo', '--fail-on', 'info')] },
    'ignore-rule': { tree: 'py-tasks', files: { 'config.json': json({ ignore: ['coupling/import-cycle'] }) }, steps: [run('check', 'repo', '--config', 'config.json', '--json')] },
    // Kotlin globs of the user's own stay out of another language's digest too.
    'kotlin-globs-py': { tree: 'py-basic', files: { 'config.json': json({ include: ['**/*.py'] }), 'more.json': json({ include: ['**/*.py', 'src/*.kt'] }) },
      steps: [run('check', 'repo', '--config', 'config.json', '--out', 'out', '--json'), run('check', 'repo', '--config', 'more.json', '--out', 'out', '--new-only', '--json')] },
    'duplicates-disabled': { tree: 'py-basic', files: { 'config.json': json({ duplicates: { enabled: false } }) }, steps: [run('check', 'repo', '--config', 'config.json', '--out', 'out', '--json')] },
  },
  rules: {
    'py-rules-out': { tree: 'py-rules', files: { 'config.json': RULES_CONFIG }, steps: [run('check', 'repo', '--config', 'config.json', '--out', 'out', '--json')] },
    'py-rules-text': { tree: 'py-rules', files: { 'config.json': RULES_CONFIG }, steps: [run('check', 'repo', '--config', 'config.json')] },
    'java-cycle-out': { tree: 'java-cycle', steps: [run('check', 'repo', '--out', 'out', '--json'), run('check', 'repo')] },
    'kotlin-cycle-out': { tree: 'kotlin-cycle', steps: [run('check', 'repo', '--language', 'kotlin', '--out', 'out', '--json'), run('check', 'repo', '--language', 'kotlin')] },
    'kotlin-builds-out': { tree: 'kotlin-builds', steps: [run('check', 'repo', '--out', 'out', '--json')] },
    'java-beside-kotlin': { tree: 'kotlin-cycle', steps: [run('check', 'repo', '--language', 'java', '--out', 'out', '--json'), run('check', 'repo', '--language', 'java')] },
    'py-rules-entries': { tree: 'py-rules', files: { 'config.json': json({ rules: { coupling: { internalLeak: { entries: ['store/__init__.py'] } } } }) }, steps: [run('check', 'repo', '--config', 'config.json', '--json')] },
  },
  review: {
    'update-baseline': { tree: 'py-tasks', steps: [
      run('check', 'repo', '--baseline', 'baseline.json', '--update-baseline'),
      run('check', 'repo', '--baseline', 'baseline.json', '--json'),
      run('check', 'repo', '--baseline', 'baseline.json'),
    ] },
    'update-baseline-existing': { tree: 'py-tasks', files: { 'config.json': json({ ignore: ['complexity/function'] }) }, steps: [
      run('check', 'repo', '--config', 'config.json', '--baseline', 'baseline.json', '--update-baseline', '--reason', 'first pass'),
      run('check', 'repo', '--baseline', 'baseline.json', '--update-baseline', '--json'),
    ] },
    'accepted-changed-and-stale': { tree: 'py-tasks', steps: [
      run('check', 'repo', '--baseline', 'baseline.json', '--update-baseline'),
      { edit: { file: 'repo/app/a.py', from: '\n', to: '\n# edited\n' } },
      { set: { file: 'baseline.json', path: '/accepted/-', value: { id: 'COUP-0123456789ab', code: 'coupling/hub', reason: 'gone' } } },
      run('check', 'repo', '--baseline', 'baseline.json', '--json'),
      run('check', 'repo', '--baseline', 'baseline.json'),
    ] },
    'accept-revoke': { tree: 'py-tasks', steps: [
      run('check', 'repo', '--out', 'out', '--json'),
      { pickFinding: { from: 'out/findings.json', code: 'complexity/function', as: '<ID>' } },
      run('check', 'repo', '--baseline', 'baseline.json', '--accept', '<ID>', '--reason', 'reviewed'),
      run('check', 'repo', '--baseline', 'baseline.json', '--accept', '<ID>', '--reason', 'again', '--json'),
      run('check', 'repo', '--baseline', 'baseline.json', '--revoke', '<ID>'),
      run('check', 'repo', '--baseline', 'baseline.json', '--revoke', '<ID>', '--json'),
    ] },
    'compare-explicit': { tree: 'py-tasks', steps: [
      run('check', 'repo', '--out', 'first', '--fail-on', 'never'),
      { edit: { file: 'repo/app/engine.py', from: '\n', to: '\n# edited\n' } },
      run('check', 'repo', '--compare', 'first/findings.json', '--json'),
      run('check', 'repo', '--compare', 'first/findings.json', '--new-only'),
    ] },
    'implicit-previous': { tree: 'py-tasks', files: { 'config.json': json({ ignore: ['coupling/cycle'] }) }, steps: [
      run('check', 'repo', '--config', 'config.json', '--out', 'out', '--new-only'),
      run('check', 'repo', '--out', 'out', '--new-only', '--json'),
      run('check', 'repo', '--out', 'out', '--new-only'),
    ] },
    'comparison-source-mismatch': { tree: 'py-tasks', steps: [
      run('check', 'repo', '--out', 'first', '--fail-on', 'never'),
      { set: { file: 'first/findings.json', path: '/repository/root', value: 'elsewhere' } },
      run('check', 'repo', '--compare', 'first/findings.json', '--new-only', '--json'),
      run('check', 'repo', '--compare', 'first/findings.json', '--new-only'),
    ] },
  },
  diagram: {
    'ir': { tree: 'py-tasks', files: { 'arch.json': TASKS_IR }, steps: [run('check', 'repo', '--ir', 'arch.json', '--json'), run('check', 'repo', '--ir', 'arch.json')] },
    'ir-map-ambiguous': { tree: 'py-tasks', files: { 'arch.json': TASKS_IR, 'map.json': json({ ui: ['ui', 'domain'], domain: ['domain'] }) },
      steps: [run('check', 'repo', '--ir', 'arch.json', '--map', 'map.json', '--json'), run('check', 'repo', '--ir', 'arch.json', '--map', 'map.json')] },
  },
  errors: {
    'usage-no-root': { steps: [run('check', '--json'), run('check', '--out', 'x')] },
    'usage-unknown-option': { tree: 'py-basic', steps: [run('check', 'repo', '--bogus', '--json'), run('check', 'repo', '--bogus')] },
    'usage-map-without-ir': { tree: 'py-basic', steps: [run('check', 'repo', '--map', 'm.json')] },
    'usage-update-without-baseline': { tree: 'py-basic', steps: [run('check', 'repo', '--update-baseline')] },
    'usage-two-actions': { tree: 'py-basic', steps: [run('check', 'repo', '--baseline', 'b.json', '--update-baseline', '--revoke', 'COMP-0123456789ab')] },
    'usage-accept-no-reason': { tree: 'py-basic', steps: [run('check', 'repo', '--baseline', 'b.json', '--accept', 'COMP-0123456789ab', '--json')] },
    'usage-fail-on': { tree: 'py-basic', steps: [run('check', 'repo', '--fail-on', 'sometimes')] },
    'compare-missing': { tree: 'py-basic', steps: [run('check', 'repo', '--compare', 'nope.json', '--json')] },
    'compare-not-findings': { tree: 'py-basic', files: { 'f.json': json({ hello: 1 }) }, steps: [run('check', 'repo', '--compare', 'f.json', '--json'), run('check', 'repo', '--compare', 'f.json')] },
    'ir-not-architecture': { tree: 'py-basic', files: { 'arch.json': json({ diagram_type: 'workflow' }) }, steps: [run('check', 'repo', '--ir', 'arch.json', '--json')] },
    'ir-bad-sources': { tree: 'py-basic', files: { 'arch.json': IR([{ id: 'a', label: 'A', sources: [] }]) }, steps: [run('check', 'repo', '--ir', 'arch.json', '--json')] },
    'map-not-object': { tree: 'py-basic', files: { 'arch.json': IR([{ id: 'a', label: 'A' }]), 'map.json': '[1]\n' }, steps: [run('check', 'repo', '--ir', 'arch.json', '--map', 'map.json', '--json')] },
    'config-missing': { tree: 'py-basic', steps: [run('check', 'repo', '--config', 'nope.json', '--json')] },
    'config-invalid-json': { tree: 'py-basic', files: { 'config.json': '{ nope\n' }, steps: [run('check', 'repo', '--config', 'config.json', '--json'), run('check', 'repo', '--config', 'config.json')] },
    'config-not-object': { tree: 'py-basic', files: { 'config.json': '[]\n' }, steps: [run('check', 'repo', '--config', 'config.json', '--json')] },
    'config-threshold-invalid': { tree: 'py-basic', files: { 'config.json': json({ rules: { coupling: { hub: { fanIn: -1 } } } }) }, steps: [run('check', 'repo', '--config', 'config.json', '--json')] },
    'baseline-invalid': { tree: 'py-basic', files: { 'b.json': json({ schema_version: 1, accepted: [{ id: 'x' }] }) }, steps: [run('check', 'repo', '--baseline', 'b.json', '--json')] },
    'baseline-not-json': { tree: 'py-basic', files: { 'b.json': 'nope\n' }, steps: [run('check', 'repo', '--baseline', 'b.json', '--json')] },
    'accept-unknown': { tree: 'py-basic', steps: [run('check', 'repo', '--baseline', 'b.json', '--accept', 'COMP-0123456789ab', '--reason', 'r', '--json')] },
    'root-invalid': { steps: [run('check', 'missing', '--json'), run('check', 'missing')] },
  },
  output: {
    'busy': { tree: 'py-basic', setup: [{ mkdir: 'out/.archify-analysis.lock' }], steps: [run('check', 'repo', '--out', 'out', '--json'), run('check', 'repo', '--out', 'out')] },
    'path-conflict': { tree: 'py-basic', setup: [{ mkdir: 'out/findings.json' }], steps: [run('check', 'repo', '--out', 'out', '--json')] },
  },
  external: EXTERNAL_CASES,
  prepare: PREPARE_CASES,
  task: TASK_CASES,
  question: QUESTION_CASES,
  change: CHANGE_CASES,
  help: {
    'no-args': { steps: [run('check')] },
    'help': { steps: [run('check', '--help')] },
    'unknown-subcommand': { steps: [run('nope')] },
  },
};

const factsSeen = new Map();
function factsFor(work, args) {
  const root = args[1];
  if (!root || root.startsWith('-') || !fs.existsSync(path.join(work, root)) || !fs.statSync(path.join(work, root)).isDirectory()) return null;
  const option = (name) => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : null; };
  let facts;
  try {
    const config = option('--config') ? loadConfig(path.join(work, option('--config'))) : loadConfig(null);
    facts = extractFacts(path.join(work, root), { language: option('--language'), config }).facts;
  } catch { return null; }
  const text = stableJson(facts);
  if (text.includes(tmpRoot) || text.includes(escaped(tmpRoot))) throw new Error('facts carry the temp path');
  const id = createHash('sha256').update(text).digest('hex').slice(0, 16);
  if (!factsSeen.has(id)) { factsSeen.set(id, true); writeFile(`${FIX}/facts/${id}.json`, text); }
  return id;
}

function snapshot(dir, base = dir, out = new Map()) {
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const abs = path.join(dir, entry.name);
    const rel = path.relative(base, abs).split(path.sep).join('/');
    if (rel === 'repo') continue;
    if (entry.isDirectory()) snapshot(abs, base, out);
    else if (entry.isFile()) out.set(rel, fs.readFileSync(abs, 'utf8'));
  }
  return out;
}

// The constant parts of a page, in the order inject.mjs writes them. Both sides replace their own copies.
const ASSETS = ['three.min.js', 'overlay.css', 'entry.css', 'atlas.css', 'atlas3d.css', 'verification.js', 'overlay.js', 'atlas.js', 'atlas3d.js']
  .map((name) => [name, fs.readFileSync(path.join(SKILL, 'modules/code-analysis/overlay', name === 'three.min.js' ? 'vendor' : 'client', name), 'utf8')]);
const PRELUDE = fs.readFileSync(repo('upstream/modules/code-analysis/overlay/prelude.js'), 'utf8');
const TABLES = ['zh-CN', 'zh-TW'].map((locale) => [locale, JSON.stringify(JSON.parse(fs.readFileSync(repo(`upstream/modules/code-analysis/overlay/messages.${locale}.json`), 'utf8'))).replace(/</g, '\\u003c')]);
const sha256 = (text) => createHash('sha256').update(text).digest('hex');
function packed(rel, text) {
  if (rel.endsWith('architecture.html')) return `<SHA256:${sha256(text)}>`;
  if (rel.endsWith('verification-owner.json')) return text.replace(/[0-9a-f]{64}/, '<IDENTITY>');
  if (!rel.endsWith('repo.analysis.html')) return text.replace(/\.analysis-input-[0-9a-f]{24}\.json/g, '.analysis-input-<HEX>.json')
    .replace(/[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}/g, '<uuid>');
  const at = text.indexOf('\n<!-- bauify overlay:');
  const tail = text.lastIndexOf('</body>');
  if (at < 0 || tail < at) throw new Error(`${rel}: no injection`);
  let body = text.slice(at, tail);
  for (const [name, asset] of [...ASSETS, ['prelude.js', PRELUDE], ...TABLES]) body = body.replaceAll(asset, () => `<ASSET:${name}>`);
  const page = text.slice(0, at) + text.slice(tail);
  return (page.includes('data-analysis-mode="standalone"') ? page.replace('</body>', () => `${body}</body>`) : `<PAGE:${sha256(page)}>${body}`);
}

const setPointer = (doc, pointer, value) => {
  const keys = pointer.split('/').slice(1);
  const last = keys.pop();
  const parent = keys.reduce((node, key) => node[key], doc);
  if (Array.isArray(parent) && last === '-') parent.push(value); else parent[last] = value;
};

// One commit with fixed author, date and message, so the facts' baseRevision is stable.
function commitTree(dir, remote) {
  const git = (...args) => {
    const result = spawnSync('git', ['-c', 'core.autocrlf=false', '-c', 'commit.gpgsign=false', '-c', 'core.hooksPath=', '-c', 'user.name=seed', '-c', 'user.email=seed@example.com', ...args],
      { cwd: dir, encoding: 'utf8', env: { ...process.env, GIT_AUTHOR_DATE: '2026-01-01T00:00:00Z', GIT_COMMITTER_DATE: '2026-01-01T00:00:00Z' } });
    if (result.status !== 0) throw new Error(`git ${args[0]}: ${result.stderr}`);
    return result.stdout.trim();
  };
  git('init', '-q', '-b', 'main'); git('add', '.'); git('commit', '-q', '-m', 'seed');
  if (remote) git('remote', 'add', 'origin', 'https://github.com/example/seed.git');
  return git('rev-parse', 'HEAD');
}

for (const [group, cases] of Object.entries(CASES)) if (!ONLY || group === ONLY) for (const [name, kase] of Object.entries(cases)) {
  const work = fs.realpathSync.native(fs.mkdtempSync(path.join(tmpRoot, 'w-')));
  if (kase.tree) fs.cpSync(repo(`${FIX}/trees/${kase.tree}`), path.join(work, 'repo'), { recursive: true });
  const paged = ['prepare', 'change'].includes(group);
  const put = (rel, text) => { const file = path.join(work, rel); if (text === null) return fs.rmSync(file); fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, text); };
  const head = kase.git ? commitTree(path.join(work, 'repo'), group === 'prepare') : null;
  const filled = (text) => head && text ? text.replaceAll('<HEAD>', head) : text;
  if (paged && kase.tree) await new Promise((resolve) => { setTimeout(resolve, 1200); });   // a directory younger than a second has no identity
  const files = Object.fromEntries(Object.entries(kase.files || {}).map(([rel, text]) => [rel, filled(text)]));
  for (const [rel, text] of Object.entries(files)) put(rel, text);
  for (const step of kase.setup || []) fs.mkdirSync(path.join(work, step.mkdir), { recursive: true });
  const vars = {};
  const steps = [];
  for (let step of kase.steps) {
    if (step.pickFile) { vars[step.pickFile.as] = `repo/${JSON.parse(fs.readFileSync(path.join(work, step.pickFile.from), 'utf8')).locations[0].file}`; continue; }
    const changed = step.prepend ?? step.append ?? step.crlf;   // recorded as a write
    if (changed) {
      const text = fs.readFileSync(path.join(work, vars[changed.file] ?? changed.file), 'utf8');
      step = { write: { file: changed.file, text: step.prepend ? changed.text + text : step.append ? text + changed.text : text.replaceAll('\n', '\r\n') } };
    }
    if (step.capture) step = { write: { file: step.capture.file, text: steps.at(-1).stdout } };
    if (step.write) {
      const write = { file: vars[step.write.file] ?? step.write.file, text: filled(step.write.text) };
      put(write.file, write.text);
      steps.push({ write });
      continue;
    }
    if (step.edit) {
      step = { edit: { ...step.edit, file: vars[step.edit.file] ?? step.edit.file } };
      const file = path.join(work, step.edit.file);
      const text = fs.readFileSync(file, 'utf8');
      if (!text.includes(step.edit.from)) throw new Error(`${group}/${name}: edit anchor missing`);
      fs.writeFileSync(file, text.replace(step.edit.from, step.edit.to));
      steps.push(step);
      continue;
    }
    if (step.set) {
      const file = path.join(work, step.set.file);
      const doc = JSON.parse(fs.readFileSync(file, 'utf8'));
      setPointer(doc, step.set.path, step.set.value);
      fs.writeFileSync(file, JSON.stringify(doc, null, 2) + '\n');
      steps.push(step);
      continue;
    }
    if (step.pickFinding) {
      const doc = JSON.parse(fs.readFileSync(path.join(work, step.pickFinding.from), 'utf8'));
      const found = doc.diagnostics.find((d) => step.pickFinding.code === 'external' ? d.external : d.code === step.pickFinding.code);
      if (!found) throw new Error(`${group}/${name}: no ${step.pickFinding.code} finding`);
      vars[step.pickFinding.as] = found.id;
      continue;
    }
    const args = step.map((a) => vars[a] ?? a);
    const facts = ['check', 'prepare'].includes(args[0]) ? factsFor(work, args) : null;
    const before = snapshot(work);
    const result = spawnSync(process.execPath, [cli, 'code-analysis', ...args], { cwd: work, env, encoding: 'utf8' });
    if (result.error) throw result.error;
    const written = {};
    for (const [rel, text] of snapshot(work)) if (before.get(rel) !== text) written[rel] = tokenise(paged ? packed(rel, text) : text, work);
    steps.push({ args, facts, exit: result.status, stdout: tokenise(result.stdout, work), stderr: tokenise(result.stderr, work), written });
  }
  writeFile(`${FIX}/${group}/${name}.json`, json({ tree: kase.tree ?? null, ...(['prepare', 'question'].includes(group) && kase.git ? { git: true } : {}), files, setup: kase.setup ?? [], steps }));
  console.log(`${group}/${name}: ${steps.filter((s) => s.args).map((s) => s.exit).join(',')}`);
}

// --- 2b. serve ------------------------------------------------------------------------------------------------------
if (!ONLY || ONLY === 'serve') {
  process.env.ARCHIFY_UPDATE_CHECK_DISABLED = '1';   // this server runs in the capture process
  const { startAnalysisView } = await import(pathToFileURL(path.join(SKILL, 'modules/code-analysis/bin/serve.mjs')).href);
  const { reviewTargetDigest } = await import(pathToFileURL(path.join(SKILL, 'modules/code-analysis/lib/review.mjs')).href);
  const CLIENT = fs.readFileSync(repo('upstream/modules/code-analysis/overlay/serve-client.js'), 'utf8');
  const request = (url, method, headers, body) => new Promise((resolve, reject) => {
    const req = http.request(url, { method, headers, agent: false }, (res) => {
      const chunks = [];
      res.on('data', (chunk) => chunks.push(chunk)).on('end', () => resolve({ res, text: Buffer.concat(chunks).toString('utf8') }));
    });
    req.on('error', reject);
    req.end(body);
  });
  const pack = (text, type, requested) => {
    if (type.startsWith('text/html') && requested === 'GET') {
      const at = text.indexOf(`<script>(${CLIENT})(`);
      if (at < 0) throw new Error('the page has no start script');
      let script = text.slice(at).replace(CLIENT, () => '<ASSET:serve-client.js>').replace(JSON.stringify(ASSETS.find(([name]) => name === 'entry.css')[1]).slice(1, -1), () => '<ASSET:entry.css>');
      for (const [locale, table] of TABLES) script = script.replace(table.replaceAll('\\u003c', '<'), () => `<ASSET:${locale}>`);
      return `<PAGE:${sha256(text.slice(0, at))}>${script}`;
    }
    if (type.startsWith('text/html')) return packed('repo.analysis.html', text);
    const body = JSON.parse(text);
    if (typeof body.html !== 'string') return text;
    return `${JSON.stringify({ ...body, html: undefined })}\n${packed('repo.analysis.html', body.html)}`;
  };
  for (const [name, kase] of Object.entries(SERVE_CASES)) {
    const work = fs.realpathSync.native(fs.mkdtempSync(path.join(tmpRoot, 'w-')));
    fs.cpSync(repo(`${FIX}/trees/${kase.tree}`), path.join(work, 'repo'), { recursive: true });
    await new Promise((resolve) => { setTimeout(resolve, 1200); });
    for (const [rel, text] of Object.entries(kase.files ?? {})) fs.writeFileSync(path.join(work, rel), text);
    const args = ['repo', '--out', 'out', ...kase.args];
    process.chdir(work);   // for the whole case: upstream resolves --config and --map at each run
    const view = await startAnalysisView(args);
    const address = new URL(view.url).host;
    const masked = (text) => tokenise(text, work).replaceAll(view.token, '<TOKEN>').replaceAll(address, '<ADDRESS>');
    let id, claim;
    const filled = (text) => text.replaceAll('"F"', `"${id}"`).replaceAll('"CLAIM"', `"${claim}"`);
    const steps = [];
    for (const step of kase.steps) {
      if (step.pickFinding) {
        const found = JSON.parse(fs.readFileSync(path.join(work, step.pickFinding.from), 'utf8')).diagnostics.find((d) => d.code === step.pickFinding.code);
        [id, claim] = [found.id, reviewTargetDigest(found)];
        continue;
      }
      if (step.send) {
        const [method, target] = step.send.split(' ');
        const facts = step.send === 'POST /analyze' ? factsFor(work, ['serve', ...args]) : null;
        const body = step.body === undefined ? null : typeof step.body === 'string' ? step.body : filled(JSON.stringify(step.body));
        const headers = Object.fromEntries(Object.entries({ Host: address, ...(method === 'GET' ? {} : { Origin: view.url, 'X-Analysis-Token': view.token }), ...step.headers }).filter(([, value]) => value !== null));
        const before = snapshot(work);
        const { res, text } = await request(view.url + target, method, headers, body ?? undefined);
        if (res.headers['cache-control'] !== 'no-store' || res.headers['x-content-type-options'] !== 'nosniff') throw new Error(`${name}: response headers`);
        const written = {};
        for (const [rel, now] of snapshot(work)) if (before.get(rel) !== now) written[rel] = tokenise(packed(rel, now), work);
        steps.push({ send: step.send, headers: step.headers ?? {}, body, facts, status: res.statusCode, type: res.headers['content-type'], response: masked(pack(text, res.headers['content-type'], method)), written });
        continue;
      }
      if (step.write) {
        const file = path.join(work, step.write.file);
        if (step.write.text === null) fs.rmSync(file); else fs.writeFileSync(file, step.write.text);
      }
      if (step.edit) {
        const file = path.join(work, step.edit.file), text = fs.readFileSync(file, 'utf8');
        if (!text.includes(step.edit.from)) throw new Error(`serve/${name}: edit anchor missing`);
        fs.writeFileSync(file, text.replace(step.edit.from, step.edit.to));
      }
      if (step.set) {
        const file = path.join(work, step.set.file), doc = JSON.parse(fs.readFileSync(file, 'utf8'));
        setPointer(doc, step.set.path, step.set.value);
        fs.writeFileSync(file, JSON.stringify(doc, null, 2) + '\n');
      }
      steps.push(step);
    }
    await new Promise((resolve) => { view.server.close(resolve); view.server.closeAllConnections(); });
    process.chdir(ROOT);
    writeFile(`${FIX}/serve/${name}.json`, json({ tree: kase.tree, args, files: kase.files ?? {}, steps }));
    console.log(`serve/${name}: ${steps.filter((s) => s.send).map((s) => s.status).join(',')}`);
  }
}

// --- 3. units.json --------------------------------------------------------------------------------------------------
{
  const load = (rel) => import(pathToFileURL(path.join(SKILL, 'modules/code-analysis', rel)).href);
  const { lineFingerprints } = await load('import/fingerprints.mjs');
  const { decodeSource } = await load('lib/evidence.mjs');
  const { parseSarif } = await load('import/sarif.mjs');
  const href = (args) => { try { return new URL(...args).href; } catch { return null; } };
  const at = {
    uri: (v) => ({ tool: { driver: { name: 'x', informationUri: v } } }),
    'uri-reference': (v) => ({ tool: { driver: { name: 'x' } }, artifacts: [{ location: { uri: v } }] }),
    'date-time': (v) => ({ tool: { driver: { name: 'x' } }, invocations: [{ executionSuccessful: true, startTimeUtc: v }] }),
  };
  const accepts = (format, value) => { try { parseSarif({ version: '2.1.0', runs: [at[format](value)] }); return true; } catch { return false; } };
  writeFile(`${FIX}/units.json`, json({
    urls: UNITS.urls.map((args) => ({ args, href: href(args) })),
    fingerprints: UNITS.fingerprints.map((text) => ({ text, lines: Object.fromEntries(lineFingerprints(text)) })),
    sources: UNITS.sources.map(([file, bytes]) => ({ file, base64: bytes.toString('base64'), text: decodeSource(bytes, file) })),
    formats: UNITS.formats.map(([format, value]) => ({ format, value, valid: accepts(format, value) })),
  }));
}
