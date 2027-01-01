// PORT-038 seeds for tools/capture-code-analysis-fixtures.mjs: `task`, `task --question` and `verify-change`.
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import { EXTERNAL_CASES } from './code-analysis-external-seeds.mjs';

const json = (value) => JSON.stringify(value, null, 2) + '\n';
const run = (...args) => args;
const check = (...more) => run('check', 'repo', '--out', 'out', '--json', ...more);
const pick = (code, as = 'F', from = 'out/findings.json') => ({ pickFinding: { from, code, as } });
const upstreamFile = (rel) => fs.readFileSync(`C:/projects/archify/archify/modules/code-analysis/test/fixtures/py-tasks/${rel}`, 'utf8');
const write = (file, text) => ({ write: { file, text } });

// --- upstream's question reader, admitting C# and declared languages ------------------------------------------------------------
// Edits of the capture's temporary copy: [file, text, replacement]; each text occurs once. The C# side is Question.cs.
const CSHARP_LIMITS = [
  'Records are the method invocations contained in the selected source range, including lambdas and local functions; they are not necessarily direct or executed calls of the selected function. Constructors, operators, property accessors and methods passed without calling them are not recorded.',
  'csharp-source-method names the statically bound source method. csharp-bodyless-method names an interface, abstract or extern declaration; its implementations are not listed, search for the types that implement or override it. A virtual call names the declared method, not an override. Calls are bound without restore: one that involves a NuGet type can stay unresolved (csharp-unbound). csharp-ambiguous means that several declarations fit, such as overloads with an argument of unknown type or the same type in two projects; csharp-not-in-source means a method declared outside the captured files.',
  'Each factIndex identifies the unchanged record in raw-facts.calls of this snapshot. Coordinates are one-based UTF-16 columns with an exclusive end. Use targetNavigation.location only when its status is valid; it verifies the captured target text, not a new binding.',
  'At most 40 records are included in source order; total/included/omitted describe only the selected range.',
];
const DECLARED_LIMITS = [
  'Records are the calls contained in the selected source range, as the facts file lists them; whether a call runs is not known.',
  'The producer of the facts file (provenance.adapter) named the targets; nothing here checked the binding. declared-target names the called function, declared-background-target one that the caller does not wait for. A call whose target is only known at run time stays unresolved (declared-dynamic-target), and so does one to a function outside the captured files (declared-target-not-captured).',
  ...CSHARP_LIMITS.slice(2),
];
const DECLARED = (id) => `(${id} && !['ts', 'py', 'java', 'go', 'rust', 'c', 'cpp', 'csharp', 'kotlin'].includes(${id}))`;   // Languages.IsDeclared
export const QUESTION_EDITS = [
  ['lib/explain.mjs', "fileURLToPath(new URL('../docs/FUNCTION-ANALYSIS.md', import.meta.url))", "'references/function-analysis.md'"],
  ['lib/explain.mjs', "const jsEntry = /\\.(?:[mc]?[jt]s|[jt]sx)$/.test(entry || '') && !/\\.d\\.(?:ts|mts|cts)$/.test(entry);", "const jsEntry = /\\.cs$/.test(entry || '');"],
  ['lib/explain.mjs', '&& (cpp || (suffix &&', `&& (${DECLARED('language')} || cpp || (suffix &&`],
  ['lib/explain.mjs', "'pass a captured JS/TS, Python, Java, Kotlin, Go, Rust, C or C++ source file and its matching analysis directory'", "'pass a C# source file, or a captured file of a language that only the facts file declares'"],
  ['lib/explain.mjs', '(!cppContext || i.contexts?.includes(cppContext))).map(', '(!cppContext || i.contexts?.includes(cppContext))).filter((i, n, all) => all.findIndex((o) => o.specifier === i.specifier && o.to === i.to) === n).map('],
  ['lib/explain.mjs', "'Python import edges identify files, not imported object identity. Java type/import dependencies do not identify runtime providers or dispatch.'",
    "'C# imports are type references, each type listed once at its first line; types reached only through var or new(), and those in Razor, XAML and NuGet packages, are not seen. The imports of any other language are the dependencies the producer of the facts file recorded.'"],
  ['lib/question-calls.mjs', "  ['c', clang], ['cpp', clang],", "  ['csharp', { adapter: /^roslyn@/, models: new Map([['csharp-source-v1', 'roslyn-static-method-bindings-without-restore']]) }],\n  ['c', clang], ['cpp', clang],"],
  ['lib/question-calls.mjs', 'return PRODUCERS.get(repository?.language)', `return ${DECLARED('repository?.language')} ? true : PRODUCERS.get(repository?.language)`],
  ['lib/question-calls.mjs', 'const { callModel, languageScope } = facts;', `const { callModel, languageScope } = facts;
  if (${DECLARED('facts.repository.language')}) return callModel === 'declared-calls-v1' ? 'declared-by-the-facts-file' : undefined;`],
  ['lib/question-calls.mjs', 'const unavailable = (reason)', `result.limitations = ${DECLARED('facts?.repository?.language')} ? ${JSON.stringify(DECLARED_LIMITS)} : ${JSON.stringify(CSHARP_LIMITS)};\n  const unavailable = (reason)`],
  ['lib/question-calls.mjs', "record.fact.resolution === 'java-compiler-source-method'", "record.fact.resolution === 'csharp-bodyless-method'"],
  ['lib/question-incoming.mjs', 'Interface/trait declarations do not determine a concrete runtime implementation.', 'Callers that go through an interface or a base class are not listed for the implementing method: ask about the file of that interface or base class as well.'],
];

// --- question trees -------------------------------------------------------------------------------------------------------------
export const CS_TREE = {
  'app/IStore.cs': 'namespace App;\n\npublic interface IStore\n{\n    void Save(string name);\n}\n',
  'app/Store.cs': 'namespace App;\n\npublic class Store : IStore\n{\n    public void Save(string name)\n    {\n        Log(name);\n        Log(name, 2);\n        System.Console.WriteLine(name);\n    }\n\n'
    + '    static void Log(string text) { }\n    static void Log(string text, int times) { }\n}\n',
  'app/Service.cs': 'using System;\nusing Vendor.Queue;\n\nnamespace App;\n\npublic class Service(IStore store, Action done)\n{\n    public void Run()\n    {\n        store.Save("a");\n        new Store().Save("b");\n'
    + '        done();\n        Missing.Call();\n        Report();\n\n        void Report() => new Store().Save("c");\n    }\n}\n',
  'app/Many.cs': `namespace App;\n\npublic static class Many\n{\n    public static void All(Service service, Store other)\n    {\n${'        service.Run(); other.Save("x");\n'.repeat(45)}    }\n}\n`,
  'app/Broken.cs': 'namespace App;\n\npublic class Broken\n{\n    public void Run( { new Store().Save("d"); }\n}\n',
  'docs/notes.md': '# notes\n',
};
// StepScript is made up: a file is one function, "run" waits for another file, "start" does not.
export const DECLARED_TREE = {
  'steps/build.step': 'run compile\r\nstart notify\r\nrun $next\r\nrun publish\r\n',
  'steps/compile.step': 'start notify\r\nstop 1\r\n',
  'steps/notify.step': 'stop 0\r\n',
};
// What the C# adapter wrote for CS_TREE (tools/code-analysis-question-facts.json), and what a producer would write for DECLARED_TREE.
const CS_FACTS = fs.readFileSync(new URL('./code-analysis-question-facts.json', import.meta.url), 'utf8').replaceAll('\r\n', '\n');
const DECLARED_FACTS = (() => {
  const files = Object.entries(DECLARED_TREE);
  const point = (text, offset) => { const before = text.slice(0, offset).split('\r\n'); return { line: before.length, column: before.at(-1).length + 1 }; };
  const span = (text, start, end) => { const a = point(text, start), b = point(text, end); return { line: a.line, column: a.column, endLine: b.line, endColumn: b.column }; };
  const name = (file) => file.replace(/^.*\/|\.step$/g, '');
  const calls = [], imports = [];
  for (const [file, text] of files) for (const match of text.matchAll(/(?:run|(start)) (?:([a-z]+)|\$[a-z]+)/g)) {
    const target = files.find(([other]) => name(other) === match[2])?.[0];
    calls.push({ file, ...span(text, match.index, match.index + match[0].length), resolution: !target ? 'unresolved' : match[1] ? 'declared-background-target' : 'declared-target',
      ...(target ? { target: { file: target, name: match[2], line: 1, column: 1 } } : { reason: match[2] ? 'declared-target-not-captured' : 'declared-dynamic-target' }),
      directCaller: { file, name: name(file), qualname: name(file), kind: 'function', line: 1, column: 1 } });
    imports.push({ from: file, specifier: match[2] ?? '$next', kind: 'static', line: point(text, match.index).line, resolved: Boolean(target), ...(target ? { to: target } : {}) });
  }
  const facts = {
    schema_version: 1, callModel: 'declared-calls-v1',
    repository: { revision: null, baseRevision: null, sourceKind: 'working-tree', root: '.', url: null, language: 'StepScript', adapter: 'stepscript@1', adapterRevision: 1 },
    files: files.map(([path, sourceText]) => ({ path, sourceText, loc: sourceText.split('\r\n').length - 1, role: 'source' })),
    packageMarkers: [], imports, symbols: [],
    functions: files.map(([file, text]) => ({ file, name: name(file), qualname: name(file), line: 1, endLine: point(text, text.length - 2).line, complexity: 1, nesting: 0, deepestLine: 1,
      sourceRange: { ...span(text, 0, text.length - 2), sha256: createHash('sha256').update(text.slice(0, -2)).digest('hex') } })),
    calls, unresolved: { external: 0, outside: 0, unknown: imports.filter((i) => !i.resolved).length, opaque: 0 },
  };
  facts.repository.snapshotId = createHash('sha256').update(json(facts)).digest('hex');
  return json(facts);
})();

const CS = { tree: 'cs-question', files: { 'an/raw-facts.json': CS_FACTS } };
const STEPS = { tree: 'declared-question', files: { 'an/raw-facts.json': DECLARED_FACTS, ...Object.fromEntries(Object.entries(DECLARED_TREE).map(([rel, text]) => [`repo/${rel}`, text])) } };   // CRLF, written by the case
const ask = (entry, ...more) => run('task', 'an', '--question', 'What happens here?', '--entry', entry, '--root', 'repo', '--format', 'json', ...more);

export const QUESTION_CASES = {
  'function': { ...CS, steps: [ask('app/Service.cs', '--function', 'Run'), ask('app/Service.cs', '--function', 'Service.Run()', '--json')] },
  'file': { ...CS, git: true, steps: [ask('app/Store.cs')] },
  'callers-over-limit': { ...CS, steps: [ask('app/Store.cs', '--function', 'Save'), ask('app/Many.cs', '--function', 'All')] },
  'interface': { ...CS, steps: [ask('app/IStore.cs')] },
  'markdown': { ...CS, steps: [run('task', 'an', '--question', ' Who saves? ', '--entry', 'app/IStore.cs', '--root', 'repo')] },
  'out': { ...CS, steps: [ask('app/IStore.cs', '--out', 'brief/q.json'), ask('app/IStore.cs', '--out', 'brief/q.json', '--json'), ask('app/IStore.cs', '--out', 'an/raw-facts.json'), ask('app/IStore.cs', '--out', 'repo/app/IStore.cs')] },
  'ambiguous-and-unknown': { ...CS, steps: [ask('app/Store.cs', '--function', 'Log'), ask('app/Store.cs', '--function', 'Nope', '--json'), ask('app/Store.cs', '--function', 'Store.Log(string,int)')] },
  'changed-entry': { ...CS, steps: [{ edit: { file: 'repo/app/Service.cs', from: 'done();', to: 'done?.Invoke();' } }, ask('app/Service.cs', '--function', 'Run'), ask('app/Service.cs', '--json')] },
  'changed-others': { ...CS, steps: [{ edit: { file: 'repo/app/Store.cs', from: 'Log(name);', to: 'Log(name); Log(name);' } }, { write: { file: 'repo/app/Many.cs', text: null } }, ask('app/Service.cs'), ask('app/IStore.cs')] },
  'broken-entry': { ...CS, steps: [ask('app/Broken.cs'), ask('app/Broken.cs', '--function', 'Run', '--json')] },
  'no-facts': { tree: 'cs-question', steps: [run('task', '--question', 'Why?', '--entry', 'app/Store.cs', '--root', 'repo', '--function', 'Save', '--format', 'json'), run('task', 'nowhere', '--question', 'Why?', '--entry', 'app/Store.cs', '--root', 'repo', '--json')] },
  'not-captured': { ...CS, steps: [write('repo/app/New.cs', 'class New { }\n'), ask('app/New.cs')] },
  'unknown-model': { ...CS, steps: [{ set: { file: 'an/raw-facts.json', path: '/callModel', value: 'csharp-source-v9' } }, ask('app/Store.cs', '--function', 'Save')] },
  'declared': { ...STEPS, steps: [ask('steps/build.step', '--function', 'build'), ask('steps/notify.step', '--function', 'notify'), ask('steps/compile.step')] },
  'errors': { ...CS, steps: [
    run('task', 'an', '--question', ' ', '--entry', 'app/Store.cs', '--root', 'repo', '--json'), ask('docs/notes.md', '--json'), ask('app/Gone.cs', '--json'), ask('../out.cs', '--json'),
    write('an/raw-facts.json', '{"files": []}\n'), ask('app/Store.cs', '--json'), write('an/raw-facts.json', '{ nope\n'), ask('app/Store.cs', '--json'),
  ] },
};

// --- task and verify ------------------------------------------------------------------------------------------------------------
const CYCLE = [check(), pick('coupling/import-cycle')];
const exported = (...more) => run('task', 'out', '--finding', 'F', '--format', 'json', '--out', 'task.json', ...more);
const verify = (...more) => run('task', '--verify', 'task.json', '--root', 'repo', '--format', 'json', ...more);
const CYCLE_FILE = upstreamFile('app/a.py');
// An imported finding: exported, checked, and checked again after the cited file changed.
const external = (name) => {
  const { tree, git, files, steps } = EXTERNAL_CASES[name];
  const args = steps.find((step) => Array.isArray(step) && step.includes('--out'));
  return { tree, git, files, steps: [args, pick('external'), exported(), run('task', 'out', '--finding', 'F', '--root', 'repo'), verify('--json'), { pickFile: { from: 'task.json', as: 'P' } }, { append: { file: 'P', text: '\n// later\n' } }, verify()] };
};

const RANGES = (() => {
  const sha = (text) => createHash('sha256').update(text).digest('hex');
  const ranges = [{ file: 'app/a.py', startLine: 1, endLine: 2, sha256: sha(CYCLE_FILE.split('\n').slice(0, 2).join('\n')), capturedOccurrences: 1 }];
  return { files: ['app/a.py'], ranges, sha256: sha(JSON.stringify(ranges.map((r) => [r.file, r.sha256, r.capturedOccurrences]))) };
})();

export const TASK_CASES = {
  'create': { tree: 'py-tasks', steps: [...CYCLE, run('task', 'out', '--finding', 'F'), run('task', 'out', '--finding', 'F', '--format', 'json'), run('task', 'out', '--finding', 'F', '--root', 'repo', '--require-valid'), run('task', 'out', '--finding', 'F', '--json')] },
  'create-several': { tree: 'py-tasks', steps: [...CYCLE, pick('complexity/function', 'G'), run('task', 'out', '--finding', 'G', '--finding', 'F', '--finding', 'G', '--command', 'pytest -q', '--command', 'ruff check .', '--format', 'json', '--out', 'tasks/t.json', '--json'),
    run('task', 'out', '--finding', 'F', '--finding', 'G', '--command', 'pytest -q', '--out', 'tasks/t.md', '--root', 'repo')] },
  'create-reviewed': { tree: 'py-tasks', steps: [...CYCLE, check('--baseline', 'b.json', '--accept', 'F', '--reason', 'known'), check('--baseline', 'b.json'), run('task', 'out', '--finding', 'F', '--format', 'json')] },
  'verify-valid': { tree: 'py-tasks', steps: [...CYCLE, exported(), verify('--require-valid'), run('task', '--verify', 'task.json', '--root', 'repo', '--out', 'again.md')] },
  'verify-moved': { tree: 'py-tasks', steps: [check(), pick('complexity/function'), exported(), { pickFile: { from: 'task.json', as: 'P' } }, { prepend: { file: 'P', text: '# a new first line\n' } }, verify('--require-valid')] },
  'verify-changed': { tree: 'py-tasks', steps: [...CYCLE, exported(), { pickFile: { from: 'task.json', as: 'P' } }, { edit: { file: 'P', from: 'import ', to: 'import  ' } }, verify(), verify('--require-valid', '--json')] },
  'verify-dependency-changed': { tree: 'py-tasks', steps: [...CYCLE, exported(), { pickFile: { from: 'task.json', as: 'P' } }, { append: { file: 'P', text: '\n\nEXTRA = 1\n' } }, verify()] },
  'verify-missing': { tree: 'py-tasks', steps: [...CYCLE, exported(), { pickFile: { from: 'task.json', as: 'P' } }, write('P', null), verify(), verify('--require-valid', '--json')] },
  'verify-crlf-bom': { tree: 'py-tasks', steps: [check(), pick('complexity/function'), exported(), { pickFile: { from: 'task.json', as: 'P' } }, { crlf: { file: 'P' } }, verify(), { prepend: { file: 'P', text: '\uFEFF' } }, verify()] },
  'verify-outside': { tree: 'py-tasks', steps: [...CYCLE, exported(), { set: { file: 'task.json', path: '/locations/0/file', value: '../out/findings.json' } }, verify(), { set: { file: 'task.json', path: '/locations/0/sha256', value: null } }, verify()] },
  'verify-no-digest': { tree: 'py-tasks', steps: [...CYCLE, exported(), { set: { file: 'task.json', path: '/findings/0/evidenceDigest', value: { files: ['app/a.py'], sha256: '0'.repeat(64), ranges: [] } } }, verify()] },
  'external-verified': external('lint-verified'),
  'external-sarif': external('sarif-rich'),
  // A digest of exact ranges (upstream's duplicate rule writes them): unchanged, then with a second copy of the cited lines.
  'verify-ranges': { tree: 'py-tasks', steps: [...CYCLE, exported(), { set: { file: 'task.json', path: '/findings/0/evidenceDigest', value: RANGES } }, verify(), { append: { file: 'repo/app/a.py', text: CYCLE_FILE } }, verify()] },
  'errors': { tree: 'py-tasks', steps: [
    ...CYCLE, run('task', 'out', '--finding', 'COUP-000000000000', '--finding', 'COUP-111111111111', '--json'), run('task', 'nowhere', '--finding', 'F'), run('task', 'out', '--finding', 'F', '--root', 'nowhere', '--json'),
    run('task', '--verify', 'nowhere.json', '--root', 'repo', '--json'), run('task', '--verify', 'out/findings.json', '--root', 'repo', '--json'),
    { set: { file: 'out/raw-facts.json', path: '/files/0/sourceText', value: 'changed' } }, run('task', 'out', '--finding', 'F', '--json'), write('out/raw-facts.json', 'nope\n'), run('task', 'out', '--finding', 'F', '--json'),
    write('out/raw-facts.json', null), run('task', 'out', '--finding', 'F', '--json'),
  ] },
  'usage': { tree: 'py-tasks', steps: [
    run('task', 'out'), run('task', '--json'), run('task', 'a', 'b'), run('task', 'out', '--finding'), run('task', 'out', '--finding', '--json'), run('task', 'out', '--nope', 'x'), run('task', 'out', '--finding', 'F', '--format', 'xml'),
    run('task', '--question', 'Why?'), run('task', '--question', 'Why?', '--root', 'repo', '--entry', 'a.cs', '--finding', 'F'), run('task', 'out', '--entry', 'a.cs'),
    run('task', 'out', '--verify', 't.json', '--root', 'repo'), run('task', '--verify', 't.json'), run('task', 'out', '--finding', 'F', '--require-valid', '--json'),
  ] },
};
// --- verify-change ----------------------------------------------------------------------------------------------------------------
const prepare = run('prepare', 'repo', '--out', 'out');
const A = 'out/analysis';
const change = (...more) => run('verify-change', A, '--task', 'task.json', ...more);
const FIRST = [prepare, pick('coupling/import-cycle', 'F', `${A}/findings.json`), run('task', A, '--finding', 'F', '--format', 'json', '--out', 'task.json')];
export const CHANGE_CASES = {
  'still-there': { tree: 'py-tasks', steps: [...FIRST, prepare, change()] },
  'fixed': { tree: 'py-tasks', steps: [...FIRST, write('repo/app/a.py', CYCLE_FILE.replace(/^.*import.*\n/gm, '')), prepare, change('--checks-template'), { capture: { file: 'checks.json' } },
    { set: { file: 'checks.json', path: '/checks', value: [{ name: ' Unit tests ', status: 'passed' }, { name: 'Lint', status: 'skipped' }] } }, change('--checks', 'checks.json'),
    { set: { file: 'checks.json', path: '/checks/1/name', value: 'Unit tests' } }, change('--checks', 'checks.json'), { set: { file: 'checks.json', path: '/after/snapshotId', value: 'x' } }, change('--checks', 'checks.json')] },
  // Two retained captures; the task belongs to the older one.
  'older-capture': { tree: 'py-tasks', steps: [...FIRST, write('repo/app/extra.py', 'from app import a\n'), prepare, write('repo/app/extra.py', 'from app import b\n'), prepare, change(), change('--unverified-baseline', `${A}.previous/findings.json`)] },
  'repeated-finding': { tree: 'py-tasks', steps: [...FIRST, prepare, { set: { file: 'task.json', path: '/findings/-', value: { id: 'COUP-65773eadb104' } } }, change()] },
  'errors': { tree: 'py-tasks', steps: [
    ...FIRST, change(), run('verify-change', 'nowhere', '--task', 'task.json'), run('verify-change', A), run('verify-change', A, '--task', 'task.json', '--checks', 'x', '--checks-template'), run('verify-change', A, '--task', 'task.json', '--task', 'task.json'), run('verify-change'),
    change('--unverified-baseline', `${A}/findings.json`), change('--unverified-baseline', 'task.json'), prepare, run('verify-change', A, '--task', 'nowhere.json'), write('bad.json', '{ nope\n'), run('verify-change', A, '--task', 'bad.json'), write('bad.json', '{}\n'), run('verify-change', A, '--task', 'bad.json'),
    { set: { file: 'task.json', path: '/taskId', value: 'TASK-000000000000' } }, change(), { set: { file: 'task.json', path: '/findings/0/code', value: 'x' } }, change(), { set: { file: 'task.json', path: '/source/snapshotId', value: 'x' } }, change(),
    write(`${A}/raw-facts.json`, 'nope\n'), change(),
  ] },
};
