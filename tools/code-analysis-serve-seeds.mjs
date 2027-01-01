// PORT-037 seeds for tools/capture-code-analysis-fixtures.mjs: requests to one running `startAnalysisView`.
// A request step is { send: 'METHOD /path', body?, headers? }. An object body is sent as JSON; 'F' in it is the picked finding and
// 'CLAIM' its reviewTarget digest. `headers` replaces the page's own (Host, Origin, X-Analysis-Token); null leaves one out.
const json = (value) => JSON.stringify(value, null, 2) + '\n';
const get = (path, headers) => ({ send: `GET ${path}`, headers });
const post = (path, body, headers) => ({ send: `POST ${path}`, body, headers });
const analyze = () => post('/analyze');
const refresh = () => post('/analyze', undefined, { 'X-Analysis-Refresh': '1' });
const task = (body) => post('/task', body);
const review = (body) => post('/review', body);
const accept = (more) => review({ action: 'accept', id: 'F', expected: 'CLAIM', reason: 'reviewed', ...more });
const pick = { pickFinding: { from: 'out/analysis/findings.json', code: 'complexity/function', as: 'F' } };
const UNKNOWN = 'COMP-000000000000';
const ENGINE_EDIT = { edit: { file: 'repo/app/engine.py', from: 'return "help"', to: 'return "usage"' } };

const IR = json({
  schema_version: 1, diagram_type: 'architecture', meta: { title: 'py-tasks', output: 'architecture.html', quality_profile: 'standard', feedback_links: true },
  components: [{ id: 'app', type: 'backend', label: 'App', pos: [40, 40], size: [170, 64] }, { id: 'ui', type: 'frontend', label: 'UI', pos: [300, 40], size: [170, 64] }],
  connections: [{ from: 'ui', to: 'app', label: 'calls' }],
});

export const SERVE_CASES = {
  'guards': { tree: 'py-basic', args: [], steps: [
    get('/'), get('/?analysis=open'), get('/analyze'), get('/favicon.ico'), post('/'), post('/analyze?x=1'), { send: 'PUT /task' },
    get(`/source/${'0'.repeat(64)}`), post('/source/abc'), post(`/source/${'A'.repeat(64)}`), post(`/source/${'0'.repeat(64)}`), post(`/source/${'0'.repeat(64)}`, undefined, { 'X-Analysis-Token': null }),
    get('/', { Host: 'evil.example' }), post('/analyze', undefined, { Host: 'localhost:1' }),
    ...['/analyze', '/task', '/review'].flatMap((path) => [
      post(path, undefined, { Origin: null }), post(path, undefined, { Origin: 'https://example.com' }), post(path, undefined, { Origin: 'null' }),
      post(path, undefined, { 'X-Analysis-Token': null }), post(path, undefined, { 'X-Analysis-Token': 'wrong' }),
    ]),
    task({ ids: [UNKNOWN] }), review({ action: 'revoke', id: UNKNOWN }),
  ] },
  'task': { tree: 'py-tasks', args: [], steps: [
    analyze(), pick,
    ...['not json', '', '[]', '"x"', { ids: [] }, { ids: ['../../etc/passwd'] }, { ids: 'x' }, { ids: [1] }, { ids: Array(21).fill(UNKNOWN) },
      { ids: ['F'], expected: null }, { ids: ['F'], expected: [] }, { ids: ['F'], expected: {} }, { ids: ['F'], expected: { F: 'abc' } }, 'x'.repeat(16385), '\u20ac'.repeat(5462)].map(task),
    task({ ids: [UNKNOWN] }),
    task({ ids: ['F'] }), task({ ids: ['F'], expected: { F: 'CLAIM' } }), task({ ids: ['F'], expected: { F: '0'.repeat(64) } }),
    ENGINE_EDIT, task({ ids: ['F'] }),
    analyze(), refresh(), pick, task({ ids: ['F'], expected: { F: 'CLAIM' } }),
  ] },
  'review': { tree: 'py-tasks', args: ['--baseline', 'base.json'], steps: [
    analyze(), pick,
    ...['not json', '', 'null', { action: 'drop', id: 'F' }, { action: 'revoke', id: 'COMP-0001' }, { action: 'accept', id: 'F' }, { action: 'accept', id: 'F', expected: 'abc' }, 'x'.repeat(16385)].map(review),
    accept({ id: UNKNOWN }), accept({ expected: '0'.repeat(64) }), accept({ reason: ' ' }), accept({ reason: undefined }),
    accept(), analyze(), task({ ids: ['F'] }), accept({ reason: 'again' }), review({ action: 'revoke', id: 'F' }), review({ action: 'revoke', id: UNKNOWN }),
    accept(), ENGINE_EDIT, accept(), refresh(), pick, accept({ reason: 'after the edit' }),
    { write: { file: 'base.json', text: 'nope\n' } }, accept(), task({ ids: ['F'] }),
  ] },
  'diagram': { tree: 'py-tasks', files: { 'arch.json': IR }, args: ['--ir', 'arch.json', '--config', 'config.json'], steps: [
    get('/'), analyze(),
    { write: { file: 'config.json', text: '{}\n' } }, analyze(), analyze(), pick, task({ ids: ['F'] }), accept(),
    { write: { file: 'arch.json', text: `${IR}\n` } }, analyze(), refresh(), task({ ids: ['F'] }),
    { write: { file: 'arch.json', text: null } }, analyze(),
    { write: { file: 'arch.json', text: IR } }, analyze(),
  ] },
  'context': { tree: 'py-tasks', args: [], steps: [
    analyze(), pick,
    { set: { file: 'out/analysis/view-context.json', path: '/inputs/graphSha256', value: '0'.repeat(64) } }, task({ ids: ['F'] }), accept(),
    { set: { file: 'out/analysis/view-context.json', path: '/schema_version', value: 2 } }, task({ ids: ['F'] }), accept(),
    { write: { file: 'out/analysis/view-context.json', text: null } }, task({ ids: ['F'] }), accept(),
    { set: { file: 'out/analysis/raw-facts.json', path: '/repository/root', value: 'elsewhere' } }, task({ ids: ['F'] }), accept(),
    refresh(), accept(),
  ] },
  'zh': { tree: 'py-tasks', args: ['--locale', 'zh-CN'], steps: [get('/'), analyze(), pick, accept()] },
  'zh-tw': { tree: 'py-tasks', args: ['--locale', 'zh-TW'], steps: [get('/'), analyze(), pick, accept()] },
};
