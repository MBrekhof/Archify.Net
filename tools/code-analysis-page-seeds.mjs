// PORT-042 seeds for tools/capture-code-analysis-fixtures.mjs: the `prepare` cases and the tree they need.
import { EXTERNAL_CASES } from './code-analysis-external-seeds.mjs';

const json = (value) => JSON.stringify(value, null, 2) + '\n';
const run = (...args) => args;
const prepare = (...more) => run('prepare', 'repo', '--out', 'out', ...more);

// A function longer than an excerpt (focus in the middle), nested functions, two identical one-line imports in one file, a module
// whose files import another's in more than 12 places, text that looks like HTML or a code fence, and a file with CRLF (written by
// the case, so git never normalises it).
const branches = (n) => Array.from({ length: n }, (_, i) => `    if value == ${i}:\n        total += ${i}\n        # note ${i}\n`).join('');
export const PAGE_TREE = {
  'ui/__init__.py': '',
  'ui/view.py': `from domain import model\n\n\ndef render(value):\n    total = 0\n${branches(14)}    for row in range(value):\n        if row:\n            while total:\n                if row > 3:\n                    if total > 4:\n                        total -= 1\n                    total -= 1\n                total -= 1\n${branches(8)}    return total\n`,
  'domain/__init__.py': '',
  'domain/model.py': `${Array.from({ length: 15 }, (_, i) => `def rule_${i}():\n    from ui import view\n    return view.render(${i})\n`).join('\n\n')}`,
  'domain/text.py': 'MARKUP = "<!-- <script>alert(1)</script> \u2028 &amp;"\nFENCE = """\n```python\ncode\n````\n"""\n',
  'domain/twice.py': 'def first():\n    from domain import text\n    return text\n\n\ndef second():\n    from domain import text\n    return text\n',
  'web/static/app.py': 'def outer():\n    def inner(a, b):\n        return a if b else b\n    return inner\n',
  'web/ui/panel.py': 'from ui import view\n\n\ndef panel():\n    return view.render(1)\n',   // a second module called ui
  'README.md': '# not analysed\n',
};

const BOUNDARIES = json({
  boundaries: { layers: { domain: ['domain/**'], ui: ['ui/**'] }, rules: [{ from: 'domain', disallow: ['ui'], reason: 'domain stays independent' }] },
  ignore: ['coupling/hub'],
});
const RULES = json({
  rules: { coupling: { hub: { fanIn: 3, fanOut: 3 }, concentration: { minModules: 2, fileLines: 100, reachShare: 0.3, sizeShare: 0.3 }, internalLeak: { minFiles: 2 } } },
});

// Component sources need a pinned repository, so a diagram that has them goes with `git: true` (HEAD and origin are the seed's).
// A deliverable diagram of py-tasks and of the page tree: one component without code, one explicit edge, one the code has and the diagram lacks.
const diagram = (meta, components, connections) => json({
  schema_version: 1, diagram_type: 'architecture', meta: { title: 'Seed diagram', output: 'seed.html', ...(components.some(([, , sources]) => sources) ? { repository: { url: 'https://github.com/example/seed', revision: '<HEAD>' } } : {}), ...meta },
  components: components.map(([id, label, sources], i) => ({ id, type: 'backend', label, pos: [40 + 240 * i, 200], size: [130, 60], ...(sources ? { sources: sources.map((path) => ({ path })) } : {}) })),
  connections: connections.map(([from, to]) => ({ id: `${from}-${to}`, from, to, label: 'uses' })),
});
const TASKS = [['ui', 'UI', ['ui']], ['domain', 'Domain', ['domain']], ['app', 'App', ['app/engine.py']], ['store', 'Store', null]];
const TASKS_IR = diagram({}, TASKS, [['ui', 'domain'], ['app', 'store']]);
const PAGE_IR = diagram({ locale: 'zh-CN', quality_profile: 'showcase' }, [['ui', 'UI', ['ui']], ['domain', 'Domain', ['domain']], ['web', 'Web', ['web']]], [['ui', 'domain'], ['domain', 'web']]);
const PLAIN_IR = diagram({}, TASKS.map(([id, label]) => [id, label, null]), [['ui', 'domain'], ['app', 'store']]);

const external = (name) => {
  const { tree, git, files, steps } = EXTERNAL_CASES[name];
  const args = steps.find((step) => Array.isArray(step) && step.includes('--out'));
  return { tree, git, files, steps: [run('prepare', ...args.slice(1).filter((arg) => arg !== '--json'))] };
};

export const PREPARE_CASES = {
  'py-basic': { tree: 'py-basic', steps: [prepare()] },
  'py-tasks': { tree: 'py-tasks', steps: [prepare('--locale', 'en')] },
  'java-cycle': { tree: 'java-cycle', steps: [prepare()] },
  'java-basic': { tree: 'java-basic', steps: [prepare()] },
  'ts-basic': { tree: 'ts-basic', steps: [prepare()] },
  'mixed': { tree: 'mixed', steps: [prepare('--language', 'py')] },
  'rules': { tree: 'py-rules', files: { 'config.json': RULES }, steps: [prepare('--config', 'config.json')] },
  'rules-entries': { tree: 'py-rules', files: { 'config.json': json({ rules: { coupling: { internalLeak: { entries: ['store/__init__.py'] } } } }) }, steps: [prepare('--config', 'config.json')] },
  'page-tree': { tree: 'page', files: { 'config.json': BOUNDARIES, 'repo/web/crlf.py': 'def a():\r\n    return 1\r\n\r\n\r\ndef b():\r\n    return 2\r\n' }, steps: [prepare('--config', 'config.json')] },
  'zh': { tree: 'page', files: { 'config.json': BOUNDARIES }, steps: [prepare('--config', 'config.json', '--locale', 'zh-CN')] },
  'zh-tw': { tree: 'page', files: { 'config.json': BOUNDARIES }, steps: [prepare('--config', 'config.json', '--locale', 'zh-TW')] },
  'external-lint': external('lint-verified'),
  'external-sarif': external('sarif-rich'),
  'external-github': external('github-review'),
  'rerun': { tree: 'py-tasks', steps: [
    prepare(),
    { edit: { file: 'repo/app/engine.py', from: '\n', to: '\n# edited\n' } },
    prepare(),
    { write: { file: 'repo/app/b.py', text: 'class Handler:\n    pass\n' } },
    prepare(),
    prepare(),
  ] },
  'accepted': { tree: 'py-tasks', steps: [
    run('check', 'repo', '--baseline', 'base.json', '--update-baseline', '--reason', 'known'),
    prepare('--baseline', 'base.json'),
    run('check', 'repo', '--baseline', 'out/baseline.json', '--update-baseline', '--reason', 'default place'),
    { edit: { file: 'repo/app/a.py', from: '\n', to: '\n# edited\n' } },
    prepare(),
  ] },
  'after-check': { tree: 'py-basic', steps: [run('check', 'repo', '--out', 'out', '--fail-on', 'never'), prepare()] },
  'git': { tree: 'py-tasks', git: true, steps: [
    { edit: { file: 'repo/app/engine.py', from: '\n', to: '\n# edited\n' } },
    { edit: { file: 'repo/app/engine.py', from: '\n\n\ndef route', to: '\nLIMIT = 3\n\ndef route' } },   // a filled blank line counts as added
    { write: { file: 'repo/app/a.py', text: '# replaced\n\nfrom app.b import Handler\n\nvalue = Handler\n' } },
    { write: { file: 'repo/app/extra.py', text: 'from app import a\n\n\ndef extra():\n    return a\n' } },
    { write: { file: 'repo/ui/new.py', text: '' } },
    prepare(),
  ] },
  'git-latin1': { tree: 'ext', git: true, steps: [{ write: { file: 'repo/app/legacy.py', text: 'NAME = "caf\u00e9"\nx = 1\n' } }, prepare('--language', 'py')] },
  'ir-ignored': { tree: 'py-tasks', files: { 'arch.json': PLAIN_IR, 'map.json': json({ app: ['app'], ui: ['ui'] }), 'config.json': json({ ignore: ['coupling/import-cycle', 'coupling/hub'] }) }, steps: [prepare('--ir', 'arch.json', '--map', 'map.json', '--config', 'config.json')] },
  'ir': { tree: 'py-tasks', git: true, files: { 'arch.json': TASKS_IR }, steps: [prepare('--ir', 'arch.json')] },
  'ir-plain': { tree: 'py-tasks', files: { 'arch.json': PLAIN_IR }, steps: [prepare('--ir', 'arch.json')] },
  'ir-map': { tree: 'py-tasks', files: { 'arch.json': PLAIN_IR, 'map.json': json({ ui: ['ui', 'domain'], domain: ['domain'] }) }, steps: [prepare('--ir', 'arch.json', '--map', 'map.json', '--locale', 'en')] },
  'ir-zh-hant': { tree: 'py-tasks', files: { 'arch.json': PLAIN_IR.replace('"meta": {', '"meta": {\n    "locale": "zh-Hant",') }, steps: [prepare('--ir', 'arch.json')] },
  'ir-zh': { tree: 'page', git: true, files: { 'arch.json': PAGE_IR, 'config.json': BOUNDARIES }, steps: [prepare('--ir', 'arch.json', '--config', 'config.json')] },
  'ir-rules': { tree: 'py-rules', git: true, files: { 'config.json': RULES, 'arch.json': diagram({}, [['svc', 'Service', ['svc']], ['store', 'Store', ['store']], ['big', 'Big', ['big']]], [['svc', 'store'], ['store', 'big']]) }, steps: [prepare('--ir', 'arch.json', '--config', 'config.json')] },
  'ir-accepted': { tree: 'py-tasks', git: true, files: { 'arch.json': TASKS_IR }, steps: [
    run('check', 'repo', '--baseline', 'base.json', '--update-baseline', '--reason', 'known'),
    prepare('--ir', 'arch.json', '--baseline', 'base.json'),
  ] },
  'ir-java': { tree: 'java-cycle', git: true, files: { 'arch.json': diagram({}, [['orders', 'Orders', ['src/main/java/com/example/orders']], ['billing', 'Billing', ['src/main/java/com/example/billing']]], [['orders', 'billing']]) }, steps: [prepare('--ir', 'arch.json')] },
  'ir-external': (() => {
    const seed = external('lint-verified');
    return { ...seed, git: true, files: { ...seed.files, 'arch.json': diagram({}, [['src', 'Source', ['src']], ['app', 'App', ['app']]], [['src', 'app']]) }, steps: [[...seed.steps[0], '--ir', 'arch.json']] };
  })(),

  'help': { steps: [run('prepare'), run('prepare', '--help')] },
  'usage': { tree: 'py-basic', files: { 'arch.json': TASKS_IR }, steps: [
    run('prepare', '--out', 'out'),
    run('prepare', 'repo'),
    prepare('--bogus', 'x'),
    run('prepare', 'repo', '--out'),
    prepare('--map', 'map.json'),
    prepare('--locale', 'fr'),
    prepare('--base', 'abc'),
    prepare('--base', 'abc', '--base', 'def'),
    prepare('--base', 'abc', '--head', 'def', '--pr', '1'),
    prepare('--repository', 'a/b'),
    prepare('--scope', 'app'),
  ] },
  // `serve` refuses the same arguments before it listens (PORT-037).
  'serve-refused': { tree: 'py-basic', files: { 'bad.json': '{ nope\n' }, steps: [
    run('serve'), run('serve', '--help'), run('serve', 'repo'), run('serve', 'repo', '--out', 'out', '--bogus', 'x'), run('serve', 'repo', '--out', 'out', '--locale', 'fr'),
    run('serve', 'repo', '--out', 'out', '--ir', 'bad.json'),
  ] },
  'errors': { tree: 'py-basic', files: { 'bad.json': '{ nope\n', 'config.json': '[]\n' }, steps: [
    prepare('--ir', 'missing.json'),
    prepare('--ir', 'bad.json'),
    prepare('--config', 'config.json'),
    run('prepare', 'missing', '--out', 'out'),
  ] },
  'ir-refused': { tree: 'py-tasks', git: true, files: { 'arch.json': diagram({}, [['ui', 'UI', ['ui']]], [['ui', 'nowhere']]), 'shape.json': json({ diagram_type: 'architecture', components: [] }) }, steps: [
    prepare('--ir', 'arch.json'),
    prepare('--ir', 'shape.json', '--quality', 'showcase'),
  ] },
  'busy': { tree: 'py-basic', setup: [{ mkdir: 'out/.archify-analysis.lock' }], steps: [prepare()] },
  'path-conflict': { tree: 'py-basic', files: { 'out/analysis': 'a file\n' }, steps: [prepare()] },
};
