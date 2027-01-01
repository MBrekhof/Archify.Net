// PORT-041 seeds for tools/capture-code-analysis-fixtures.mjs: the `ext` tree and the `external` case group (tool reports read by
// config.external). Reports sit beside repo/ unless a case is about a report inside it.
import { createHash } from 'node:crypto';

const json = (value) => JSON.stringify(value, null, 2) + '\n';
const sha = (bytes) => createHash('sha256').update(bytes).digest('hex');
const run = (...args) => args;

export const EXT_TREE = {
  'src/main.ts': 'import { other } from \'./other\';\n\nexport function main() {\n  const unused = 1;\n  return other("\u{1F600} hi") + other("there");\n}\n',
  'src/other.ts': 'export function other(text: string) {\n  var copy = text;\n  return copy;\n}\n',
  'src/with space.ts': 'export const spaced = 1;\n',
  'app/worker.py': 'import os\n\n\ndef work():\n    label = "\u{1F600}"; unused = 1\n    return label\n',
  // `NAME = "café €"` in cp1252.
  'app/legacy.py': Buffer.concat([Buffer.from('# -*- coding: cp1252 -*-\nNAME = "caf'), Buffer.from([0xe9, 0x20, 0x80]), Buffer.from('"; x = 1\n')]),
};
const hashes = (...files) => Object.fromEntries(files.map((file) => [file, sha(EXT_TREE[file])]));

const check = (...more) => run('check', 'repo', '--language', 'ts', '--config', 'config.json', ...more);
const config = (sources, more = {}, external = {}) => json({ ...more, external: { sources, ...external } });

// --- ESLint and Ruff ------------------------------------------------------------------------------------------------
const eslintMessage = (more = {}) => ({ ruleId: 'no-unused-vars', severity: 1, message: "'unused' is assigned a value but never used.", line: 4, column: 9, messageId: 'unusedVar', endLine: 4, endColumn: 15, ...more });
const eslintResult = (filePath, messages, more = {}) => ({ filePath, messages, suppressedMessages: [], errorCount: 0, fatalErrorCount: 0, warningCount: messages.length, ...more });
const ruffItem = (more = {}) => ({
  cell: null, code: 'F841', end_location: { column: 26, row: 5 }, filename: 'app/worker.py',
  fix: { applicability: 'unsafe', edits: [], message: 'Remove assignment to unused variable `unused`' },
  location: { column: 18, row: 5 }, message: 'Local variable `unused` is assigned to but never used', noqa_row: 5,
  url: 'https://docs.astral.sh/ruff/rules/unused-variable', ...more,
});
const manifest = (files, more = {}) => ({ schema_version: 1, toolVersion: '9.1.0', configDigest: sha('config'), command: 'npm run lint', exitCode: 1,
  scope: { files, complete: true }, files: hashes(...files), ...more });
const ESLINT = json([
  eslintResult('src/main.ts', [eslintMessage()]),
  eslintResult('src/other.ts', [eslintMessage({ ruleId: 'no-var', severity: 2, message: 'Unexpected var, use let or const instead.', messageId: 'unexpectedVar', line: 2, column: 3, endLine: 2, endColumn: 19 })]),
]);
const RUFF = json([ruffItem(), ruffItem({ code: 'F401', message: '`os` imported but unused', location: { row: 1, column: 8 }, end_location: { row: 1, column: 10 }, fix: null, url: null })]);
const ESLINT_SOURCE = { id: 'eslint', format: 'eslint', file: '../eslint.json', tool: 'eslint', manifest: manifest(['src/main.ts', 'src/other.ts']) };
const RUFF_SOURCE = { id: 'ruff', format: 'ruff', file: '../ruff.json', manifest: '../ruff.manifest.json' };
const RUFF_MANIFEST = json(manifest(['app/worker.py'], { toolVersion: '0.15.1' }));

// --- SARIF ----------------------------------------------------------------------------------------------------------
const GUID = (n) => `0000000${n}-0000-4000-8000-000000000000`;
const at = (uri, region, more = {}) => ({ physicalLocation: { artifactLocation: { uri, ...more }, ...(region ? { region } : {}) } });
const sarif = (...runs) => json({ $schema: 'https://json.schemastore.org/sarif-2.1.0.json', version: '2.1.0', runs });
const result = (text, location, more = {}) => ({ message: { text }, ...(location ? { locations: [location] } : {}), ...more });

const RICH_RUN = {
  tool: {
    driver: {
      name: 'Rich Scan 2', semanticVersion: '2.1.0', version: 'v2', guid: GUID(1),
      globalMessageStrings: { shared: { text: 'Shared {0} {{literal}} {1} {5}' } },
      rules: [
        { id: 'RS1', helpUri: 'https://example.com/rs1', defaultConfiguration: { level: 'error' }, messageStrings: { default: { text: 'Call to {0} in {1}' }, md: { text: '', markdown: '**x**' } } },
        { id: 'RS2', guid: GUID(2), defaultConfiguration: { level: 'note' } },
        { id: 'RS2/sub' },
      ],
    },
    extensions: [
      { name: 'pack-a', guid: GUID(3), version: '1.0', rules: [{ id: 'PA1', defaultConfiguration: { level: 'none' } }] },
      { name: 'pack-b', version: '0.9', rules: [{ id: 'PB1' }] },
      { name: 'pack-b', rules: [{ id: 'PB1' }] },
    ],
  },
  automationDetails: { id: 'nightly/' },
  columnKind: 'unicodeCodePoints',
  originalUriBaseIds: {
    ROOT: { uri: 'file:///C:/ci/work/repo/' }, SRC: { uri: 'src/', uriBaseId: 'ROOT' }, WEB: { uri: 'https://CI.example.com:443/work/repo' },
    LOOP: { uri: 'a/', uriBaseId: 'LOOP' }, REL: { uri: 'relative/' },
  },
  artifacts: [
    { location: { uri: 'main.ts', uriBaseId: 'SRC' }, hashes: { 'sha-256': sha(EXT_TREE['src/main.ts']).toUpperCase() } },
    { location: { uri: 'src/other.ts' }, contents: { text: EXT_TREE['src/other.ts'] } },
    { location: { index: 1 } },
    { location: { description: { text: 'no uri' } } },
  ],
  invocations: [
    { executionSuccessful: true, startTimeUtc: '2026-02-28T10:00:00.000Z', toolExecutionNotifications: [{ message: { text: 'Skipped one file' } }], toolConfigurationNotifications: [{ level: 'error', message: { id: 'cfg' } }] },
    { executionSuccessful: false },
  ],
  externalPropertyFileReferences: { artifacts: [{ location: { uri: 'artifacts.json' } }] },
  results: [
    result('By rule id, through a base chain.', at('main.ts', { startLine: 4, startColumn: 9, endColumn: 15 }, { uriBaseId: 'SRC' }), { ruleId: 'RS1' }),
    { ruleId: 'RS1', message: { id: 'default', arguments: ['eval', 'main'] }, locations: [at('src/main.ts', { startLine: 5, startColumn: 18, endLine: 5, endColumn: 23 })] },
    { ruleIndex: 0, message: { id: 'shared', arguments: ['one', 'two'] }, locations: [{ physicalLocation: { artifactLocation: { index: 2 }, region: { startLine: 2 } } }] },
    result('By guid.', at('src/other.ts', { startLine: 1 }), { rule: { guid: GUID(2) } }),
    result('Hierarchical id.', at('src/other.ts', { startLine: 1 }), { ruleId: 'RS2/sub/deeper', level: 'warning' }),
    result('Extension by index.', at('src/with%20space.ts', { startLine: 1, startColumn: 14 }), { rule: { id: 'PA1', index: 0, toolComponent: { index: 0 } } }),
    result('Extension by guid.', at('src/with%20space.ts', { startLine: 1 }), { rule: { id: 'PA1', toolComponent: { guid: GUID(3) } }, level: 'error' }),
    result('Ambiguous extension.', at('src/main.ts', { startLine: 1 }), { rule: { id: 'PB1', toolComponent: { index: 1 } } }),
    result('Ambiguous extension.', at('src/main.ts', { startLine: 1 }), { rule: { id: 'PB1', toolComponent: { index: 2 } } }),
    result('Suppressed.', at('src/main.ts', { startLine: 1 }), { suppressions: [{ kind: 'inSource' }] }),
    result('Suppression under review.', at('src/main.ts', { startLine: 1 }), { suppressions: [{ kind: 'external', status: 'underReview' }] }),
    result('Passed.', at('src/main.ts', { startLine: 1 }), { kind: 'pass' }),
    result('Partial fingerprints.', at('src/main.ts', { startLine: 4 }), { partialFingerprints: { 'z/v1': 'zz', 'a/v1': 'aa' }, baselineState: 'unchanged' }),
    result('Full fingerprints.', at('src/main.ts', { startLine: 4 }), { fingerprints: { b: '2', a: '1' } }),
    result('CodeQL fingerprint.', at('src/main.ts', { startLine: 4 }), { fingerprints: { x: '9', primaryLocationLineHash: 'abc:1' } }),
    result('Related locations.', at('src/main.ts', { startLine: 1 }), { relatedLocations: [{ id: 1, ...at('src/other.ts', { startLine: 2 }) }, at('app/worker.py', { startLine: 5 })] }),
    result('Only a related location.', null, { relatedLocations: [at('src/other.ts', { startLine: 2 })] }),
    result('Logical only.', { logicalLocations: [{ fullyQualifiedName: 'A::b', kind: 'function' }], message: { text: 'here' } }),
    result('Offset only.', at('src/main.ts', { charOffset: 10, charLength: 5 })),
    result('', at('src/main.ts', { startLine: 3 }), { ruleId: 'RS1' }),
    result('No location.', null, { fixes: [{ artifactChanges: [{ artifactLocation: { uri: 'src/main.ts' }, replacements: [{ deletedRegion: { startLine: 1 } }] }] },
      { description: { text: 'Use the safe call' }, artifactChanges: [{ artifactLocation: { uri: 'src/main.ts' }, replacements: [{ deletedRegion: { startLine: 1 } }] }] }] }),
    // Unresolved variants.
    result('Bad artifact index.', { physicalLocation: { artifactLocation: { index: 9 } } }),
    result('Unknown rule guid.', at('src/main.ts', { startLine: 1 }), { rule: { guid: GUID(9) } }),
    { ruleId: 'RS1', message: { id: 'nowhere' }, locations: [at('src/main.ts', { startLine: 1 })] },
    result('Relative with a query.', at('src/main.ts?x=1', { startLine: 1 })),
    result('Malformed escape.', at('src/%FF.ts', { startLine: 1 })),
    result('Web base.', at('src/a b|c.ts'.replace(/ /g, '%20').replace('|', '%7C'), { startLine: 1 }, { uriBaseId: 'WEB' })),
    result('Loop base.', at('x.ts', { startLine: 1 }, { uriBaseId: 'LOOP' })),
    result('Relative base.', at('x.ts', { startLine: 1 }, { uriBaseId: 'REL' })),
    result('Unknown base.', at('x.ts', { startLine: 1 }, { uriBaseId: '%SRCROOT%' })),
    result('Outside.', at('file:///C:/elsewhere/x.ts', { startLine: 1 })),
    result('Remote.', at('https://example.com/x.ts', { startLine: 1 })),
    result('Deleted file.', at('src/gone.ts', { startLine: 1 })),
    result('End before start.', at('src/main.ts', { startLine: 3, endLine: 2 })),
    result('Past the line end.', at('src/main.ts', { startLine: 3, startColumn: 400 })),
  ],
};

// What a small language's own analyzer writes: one run, rules, plain relative URIs, the usual %SRCROOT% without a declared base.
const ANALYZER = sarif({
  tool: { driver: { name: 'StepScript.Analyzer', version: '1.4.0', informationUri: 'https://example.com/stepscript', rules: [
    { id: 'ST0001', shortDescription: { text: 'Undeclared variable' }, defaultConfiguration: { level: 'warning' }, helpUri: 'https://example.com/ST0001' },
    { id: 'ST0107', shortDescription: { text: 'File opened in a loop' }, defaultConfiguration: { level: 'error' } },
  ] } },
  columnKind: 'utf16CodeUnits',
  results: [
    result("'total' is not declared.", at('src/main.ts', { startLine: 4, startColumn: 9, endLine: 4, endColumn: 15 }), { ruleId: 'ST0001', ruleIndex: 0 }),
    result('File is opened inside a loop.', at('src/other.ts', { startLine: 2, startColumn: 3 }), { ruleId: 'ST0107', ruleIndex: 1 }),
    result('File is opened inside a loop.', at('src/other.ts', { startLine: 3, startColumn: 3 }, { uriBaseId: '%SRCROOT%' }), { ruleId: 'ST0107', ruleIndex: 1 }),
  ],
});

const ANALYZER_ACCEPTABLE = json({ ...JSON.parse(ANALYZER), runs: JSON.parse(ANALYZER).runs.map((r) => ({ ...r, results: r.results.slice(0, 2) })) });

// PORT-068: what a run says about its rules: by id, index and GUID, in the driver and an extension, a sub id, a rule nothing is said about.
const stated = (kind, more) => result('.', at('src/main.ts', { startLine: 1 }), { ...(kind === 'suppressed' ? { suppressions: [{ kind: 'inSource' }] } : kind === 'failed' ? {} : { kind }), ...more });
const OUTCOMES = sarif({
  tool: { driver: { name: 'Outcomes', rules: [{ id: 'R1' }, { id: 'R2', guid: GUID(2), messageStrings: { fix: { text: 'Use {0} instead' } } }, { id: 'R3' }, { id: 'R4' }, { id: 'SUB' }, { id: 'Silent' }, { id: '' }] },
    extensions: [{ name: 'pack', guid: GUID(5), rules: [{ id: 'P1' }, { id: 'P2', guid: GUID(6) }, { id: 'Silent' }] }] },
  results: [
    stated('failed', { ruleId: 'R1' }), stated('pass', { ruleId: 'R1' }), stated('pass', { ruleIndex: 1 }), stated('suppressed', { rule: { guid: GUID(2) } }), stated('notApplicable', { rule: { index: 2 } }),
    stated('pass', { ruleId: 'SUB/one' }), stated('pass', { rule: { index: 0, toolComponent: { index: 0 } } }), stated('notApplicable', { rule: { guid: GUID(6), toolComponent: { guid: GUID(5) } } }),
    // References that name nothing lose only their rule.
    stated('pass', { ruleIndex: 40 }), stated('pass', { ruleIndex: -1 }), stated('pass', { rule: { toolComponent: { index: 7 }, index: 0 } }), stated('pass', { rule: { guid: GUID(9) } }), stated('pass', {}),
    stated('failed', { ruleId: 'R2', fixes: [{ description: { id: 'fix', arguments: ['let'] }, artifactChanges: [{ artifactLocation: { uri: 'src/main.ts' }, replacements: [{ deletedRegion: { startLine: 1 } }] }] }] }),
  ],
}, { tool: { driver: { name: 'Many', rules: [{ id: 'X' }] } }, results: Array.from({ length: 205 }, (_, i) => stated('pass', { ruleId: `M${i}` })) },
{ tool: { driver: { name: 'Quiet' } }, results: [stated('failed', {})] });

// PORT-068: a dependency checker: the importing line is the primary location, the forbidden target a related one.
const related = (...locations) => ({ relatedLocations: locations });
const BOUNDARIES = sarif({
  tool: { driver: { name: 'Layers', rules: [{ id: 'no-app' }, { id: 'style' }] } },
  results: [
    result('src may not use app.', at('src/main.ts', { startLine: 1 }), { ruleId: 'no-app', ...related(at('app/rules.ts', { startLine: 1 })) }),
    result('Style.', at('src/other.ts', { startLine: 2 }), { ruleId: 'style' }),
    // No primary location; a primary that does not resolve; both again.
    result('Only a target.', null, { ruleId: 'no-app', ...related(at('app/rules.ts', { startLine: 2 })) }),
    result('Only a target.', at('https://example.com/x.ts', { startLine: 1 }), { ruleId: 'no-app', ...related(at('app/rules.ts', { startLine: 2 })) }),
    result('Only a target.', null, { ruleId: 'no-app', ...related(at('app/rules.ts', { startLine: 2 })) }),
  ],
});
const LAYERS = (more = {}) => config([{ id: 'layers', format: 'sarif', file: '../layers.sarif', ...more }]);
const LAYERS_IR = json({ diagram_type: 'architecture', title: 'Seed', components: [{ id: 'src', label: 'Src', sources: [{ path: 'src' }] }, { id: 'app', label: 'App', sources: [{ path: 'app' }] }], connections: [] });
const BOM_TEXT = '\uFEFFname = 1\n';
const bomReport = (...texts) => sarif({ tool: { driver: { name: 'Bom' } }, artifacts: texts.map((text) => ({ location: { uri: 'app/bom.py' }, contents: { text } })), results: [result('Name.', at('app/bom.py', { startLine: 1, startColumn: 1 }))] });

const SIMPLE_RUN = { tool: { driver: { name: 'Plain' } }, results: [result('One.', at('src/main.ts', { startLine: 1 }))] };

// --- GitHub review --------------------------------------------------------------------------------------------------
const comment = (id, more = {}) => ({
  id, path: 'src/main.ts', body: `Comment ${id}`, side: 'RIGHT', line: 4, original_line: 4, start_line: null, commit_id: '<HEAD>', original_commit_id: 'b'.repeat(40),
  user: { login: 'review-bot[bot]' }, html_url: `https://github.com/o/r/pull/1#discussion_r${id}`, in_reply_to_id: undefined, ...more,
});
const COMMENTS = [
  comment(11), comment(12, { line: 5, start_line: 3, outdated: false, resolved: true }), comment(13, { outdated: true }),
  comment(14, { line: null, commit_id: 'c'.repeat(40), html_url: null }), comment(15, { path: null, line: null, side: null }),
  comment(16, { user: { login: 'someone' }, body: 'A human remark' }), comment(17, { in_reply_to_id: 11, body: 'Agreed', user: { login: 'someone' } }),
  comment(18, { in_reply_to_id: 11, body: 'Fixed', user: null, html_url: undefined }),
  // PORT-068: an empty reply, a reply ahead of its comment, a start after the line (an outdated range).
  comment(19, { in_reply_to_id: 11, body: '' }), comment(20, { in_reply_to_id: 21, body: 'Early' }), comment(21, { line: 2, start_line: 5 }), comment(22, { line: 2, start_line: 0 }),
];

// --- errors ---------------------------------------------------------------------------------------------------------
const failing = (files, ...sources) => ({ tree: 'ext', files: { ...files, 'config.json': config(sources) }, steps: [check('--json')] });
const badConfigs = (variants) => ({ tree: 'ext', files: { 'eslint.json': '[]\n', 'config.json': '{}\n' },
  steps: variants.flatMap((external) => [{ write: { file: 'config.json', text: json({ external }) } }, check('--json')]) });
const one = (more) => ({ sources: [{ id: 'a', format: 'eslint', file: '../eslint.json', ...more }] });
const manifests = (...list) => badConfigs(list.map((m) => one({ manifest: { schema_version: 1, ...m } })));
const badReports = (format, reports) => ({ tree: 'ext', files: { 'report.json': '[]\n', 'config.json': config([{ id: 'r', format, file: '../report.json' }]) },
  steps: reports.flatMap((report) => [{ write: { file: 'report.json', text: json(report) } }, check('--json')]) });
const sarifDoc = (run, more = {}) => ({ version: '2.1.0', runs: [run], ...more });
const driver = { driver: { name: 'X', rules: [{ id: 'A', guid: GUID(1) }, { id: 'B' }] } };

export const EXTERNAL_CASES = {
  'lint-verified': { tree: 'ext', files: { 'eslint.json': ESLINT, 'ruff.json': RUFF, 'ruff.manifest.json': RUFF_MANIFEST, 'config.json': config([ESLINT_SOURCE, RUFF_SOURCE], {}, { severity: 'source' }) }, steps: [
    check('--out', 'out', '--json'),
    check(),
    { pickFinding: { from: 'out/findings.json', code: 'conventions/ruff', as: '<ID>' } },
    check('--baseline', 'b.json', '--accept', '<ID>'),
    check('--baseline', 'b.json', '--accept', '<ID>', '--reason', 'reviewed', '--json'),
    check('--baseline', 'b.json', '--update-baseline', '--json'),
    check('--baseline', 'b.json', '--update-baseline', '--reason', 'first import'),
    check('--baseline', 'b.json', '--json'),
    { write: { file: 'repo/app/worker.py', text: EXT_TREE['app/worker.py'] + '\n# edited\n' } },
    check('--baseline', 'b.json', '--json'),
    check('--baseline', 'b.json'),
    { write: { file: 'ruff.json', text: null } },
    check('--baseline', 'b.json', '--revoke', '<ID>', '--json'),
    check('--baseline', 'b.json', '--json'),
  ] },
  'lint-empty': { tree: 'ext', files: { 'eslint.json': '[]\n', 'config.json': config([{ ...ESLINT_SOURCE, manifest: manifest([], { exitCode: 0 }) }]) }, steps: [
    check('--out', 'out', '--json'), check(),
    { write: { file: 'config.json', text: config([{ id: 'eslint', format: 'eslint', file: '../eslint.json' }]) } }, check('--out', 'out', '--json'), check(),
    { write: { file: 'config.json', text: config([{ ...ESLINT_SOURCE, manifest: manifest(['src/main.ts'], { exitCode: 0, scope: { files: ['src/main.ts'], complete: false } }) }]) } }, check('--out', 'out', '--json'), check(),
    { write: { file: 'config.json', text: config([]) } }, check('--out', 'out', '--json'),
    { write: { file: 'config.json', text: json({ external: null }) } }, check('--out', 'out', '--json'),
  ] },
  'lint-policy': { tree: 'ext', files: { 'eslint.json': ESLINT, 'ruff.json': RUFF, 'ruff.manifest.json': RUFF_MANIFEST, 'config.json': config([ESLINT_SOURCE, RUFF_SOURCE]) }, steps: [
    check('--out', 'out', '--json'),
    { write: { file: 'config.json', text: config([ESLINT_SOURCE, RUFF_SOURCE], { ignore: ['conventions/ruff'] }) } }, check('--out', 'out', '--json'), check('--fail-on', 'error'),
    { write: { file: 'config.json', text: config([ESLINT_SOURCE, RUFF_SOURCE], { exclude: ['app/**'] }) } }, check('--out', 'out', '--json'),
    // A crashed run, a reported file outside the scope, a line past the end of the file.
    { write: { file: 'eslint.json', text: json([eslintResult('src/main.ts', [eslintMessage({ line: 99, endLine: 99 })]), eslintResult('src/other.ts', [])]) } },
    { write: { file: 'config.json', text: config([{ ...ESLINT_SOURCE, manifest: manifest(['src/main.ts'], { exitCode: 2, toolVersion: null, configDigest: null }) }]) } },
    check('--out', 'out', '--json'), check(),
  ] },
  'compare': { tree: 'ext', files: {
    'eslint.json': ESLINT, 'ruff.json': RUFF, 'ruff.manifest.json': RUFF_MANIFEST, 'config.json': config([ESLINT_SOURCE, RUFF_SOURCE]),
  }, steps: [
    check('--out', 'first', '--fail-on', 'never'),
    check('--compare', 'first/findings.json', '--new-only', '--json'),
    // The warning moves down a line and appears a second time; its line text is unchanged.
    { write: { file: 'repo/src/main.ts', text: '// moved\n' + EXT_TREE['src/main.ts'] } },
    { write: { file: 'eslint.json', text: json([eslintResult('src/main.ts', [eslintMessage({ line: 5, endLine: 5 }), eslintMessage({ line: 6, endLine: 6, column: 10, endColumn: 15 })]), eslintResult('src/other.ts', [])]) } },
    { write: { file: 'config.json', text: config([{ ...ESLINT_SOURCE, manifest: manifest(['src/main.ts', 'src/other.ts'], { files: { ...hashes('src/other.ts'), 'src/main.ts': sha('// moved\n' + EXT_TREE['src/main.ts']) } }) }, RUFF_SOURCE]) } },
    check('--compare', 'first/findings.json', '--new-only', '--json'), check('--compare', 'first/findings.json', '--new-only'),
    { write: { file: 'config.json', text: config([RUFF_SOURCE]) } },
    check('--compare', 'first/findings.json', '--new-only', '--json'), check('--compare', 'first/findings.json', '--new-only'), check('--compare', 'first/findings.json', '--json'),
    { write: { file: 'config.json', text: '{}\n' } },
    check('--compare', 'first/findings.json', '--new-only', '--json'),
  ] },
  'eslint-shapes': { tree: 'ext', files: { 'config.json': config([{ id: 'lint', format: 'eslint', file: '../eslint.json' }], {}, { severity: 'source' }), 'eslint.json': json({
    results: [
      eslintResult('src/main.ts', [
        eslintMessage(), eslintMessage(), eslintMessage({ column: 3 }),
        eslintMessage({ ruleId: null, fatal: true, severity: 2, message: 'Parsing error: Unexpected token', line: 1, column: 1, endLine: undefined, endColumn: undefined, messageId: undefined }),
        eslintMessage({ ruleId: null, severity: 1, message: 'File ignored by default.', line: undefined, column: undefined, endLine: undefined, endColumn: undefined, messageId: undefined }),
        eslintMessage({ ruleId: 'prefer-x', severity: 0, suggestions: [{ desc: 'Use x', messageId: 'a', fix: {} }, { messageId: 'b', fix: {} }], fix: { range: [0, 1], text: '' } }),
        eslintMessage({ ruleId: 'plugin/rule', severity: 'error', line: 5, column: 18, endLine: 5, endColumn: 26 }),
      ], { suppressedMessages: [eslintMessage({ suppressions: [{ kind: 'directive', justification: '' }] })], source: EXT_TREE['src/main.ts'] }),
      eslintResult('src/other.ts', [eslintMessage({ line: 2, endLine: 2 })], { source: 'stale\n' }),
      eslintResult('src/with space.ts', []),
    ],
    metadata: { cwd: '/ci/work', rulesMeta: { 'no-unused-vars': { type: 'problem', docs: { url: 'https://eslint.org/docs/latest/rules/no-unused-vars' } }, 'prefer-x': {} } },
  }) }, steps: [check('--out', 'out', '--json'), check()] },
  'ruff-shapes': { tree: 'ext', files: { 'repo/reports/ruff.json': json([
    ruffItem({ severity: null }), ruffItem({ code: null, name: 'unused-variable', severity: 'error' }),
    ruffItem({ code: null, name: 'invalid-syntax', message: 'Expected an expression', fix: { message: null } }),
    ruffItem({ filename: 'app/nb.ipynb', cell: 2 }), ruffItem({ filename: 'app/legacy.py', location: { row: 2, column: 18 }, end_location: { row: 2, column: 19 } }),
    ruffItem({ filename: 'C:\\ci\\work\\repo\\app\\worker.py', message: 'Windows path' }), ruffItem({ filename: '/ci/work/repo/app/worker.py', message: 'Posix path' }),
    ruffItem({ filename: 'app/worker.py', location: { row: 5, column: 99 }, end_location: null, message: 'Column past the end' }),
    ruffItem({ filename: null, message: 'No file' }), ruffItem({ filename: '../elsewhere.py', message: 'Outside' }),
  ]), 'config.json': config([{ id: 'ruff', format: 'ruff', file: 'reports/ruff.json' }]) }, steps: [
    check('--out', 'out', '--json'),
    { write: { file: 'config.json', text: config([{ id: 'ruff', format: 'ruff', file: 'reports/ruff.json', pathMappings: [{ from: '/ci/work', to: 'nowhere' }, { from: '/ci/work/repo/', to: '.' }, { from: 'C:\\ci\\work\\repo', to: '' }] }]) } },
    check('--out', 'out', '--json'), check(),
    { write: { file: 'repo/reports/ruff.json', text: json([ruffItem({ filename: 'worker.py' })]) } },
    { write: { file: 'config.json', text: config([{ id: 'ruff', format: 'ruff', file: 'reports/ruff.json', pathBase: 'app' }]) } },
    check('--out', 'out', '--json'),
  ] },
  'sarif-rich': { tree: 'ext', files: {
    'rich.sarif': sarif(RICH_RUN, SIMPLE_RUN, SIMPLE_RUN, { tool: { driver: { name: 'No Results' } } }),
    'config.json': config([{ id: 'scan', format: 'sarif', file: '../rich.sarif', pathMappings: [{ from: 'C:/ci/work/repo', to: '.' }] }], {}, { severity: 'source' }),
  }, steps: [check('--out', 'out', '--json'), check(), check('--baseline', 'b.json', '--update-baseline', '--reason', 'import', '--json'), check('--baseline', 'b.json', '--json')] },
  'sarif-analyzer': { tree: 'ext', files: { 'analyzer.sarif': ANALYZER, 'config.json': config([{ id: 'analyzer', format: 'sarif', file: '../analyzer.sarif', tool: 'StepScript.Analyzer' }], {}, { severity: 'source' }) }, steps: [
    check('--out', 'out', '--json'), check(),
    // Without the unresolvable location every finding can be accepted; then one cited file changes.
    { write: { file: 'analyzer.sarif', text: ANALYZER_ACCEPTABLE } }, check('--baseline', 'b.json', '--update-baseline', '--reason', 'known'), check('--baseline', 'b.json', '--json'),
    { edit: { file: 'repo/src/other.ts', from: 'copy = text', to: 'copy = text.trim()' } }, check('--baseline', 'b.json', '--json'),
  ] },
  'github-review': { tree: 'ext', git: true, files: { 'review.json': json({ comments: COMMENTS, headCommit: '<HEAD>', author: 'review-bot[bot]' }), 'config.json': config([{ id: 'bot', format: 'github-review', file: '../review.json' }], {}, { severity: 'source' }) }, steps: [
    check('--out', 'out', '--json'), check(),
    { write: { file: 'review.json', text: json(COMMENTS) } }, check('--out', 'out', '--json'),
    { write: { file: 'config.json', text: config([{ id: 'bot', format: 'github-review', file: '../review.json', author: 'someone', tool: 'CodeRabbit' }]) } }, check('--out', 'out', '--json'),
  ] },

  'sarif-outcomes': { tree: 'ext', files: { 'o.sarif': OUTCOMES, 'config.json': config([{ id: 'o', format: 'sarif', file: '../o.sarif' }]) }, steps: [check('--out', 'out', '--json')] },
  'sarif-categories': { tree: 'ext', files: { 'repo/app/rules.ts': 'export const one = 1;\nexport const two = 2;\n', 'layers.sarif': BOUNDARIES, 'arch.json': LAYERS_IR, 'config.json': LAYERS() }, steps: [
    check('--ir', 'arch.json', '--out', 'out', '--json'),
    { write: { file: 'config.json', text: LAYERS({ categories: { 'architecture/boundary': ['no-app', 'absent'] } }) } }, check('--ir', 'arch.json', '--out', 'out', '--json'), check('--ir', 'arch.json'),
    { write: { file: 'config.json', text: LAYERS({ categories: { 'architecture/boundary': ['no-app', 'absent'] }, relatedLocations: 'reference' }) } }, check('--ir', 'arch.json', '--out', 'out', '--json'),
    { write: { file: 'config.json', text: LAYERS({ categories: {}, relatedLocations: 'owner' }) } }, check('--ir', 'arch.json', '--out', 'out', '--json'),
  ] },
  'text-bom': { tree: 'ext', files: { 'repo/app/bom.py': BOM_TEXT, 'bom.sarif': bomReport(BOM_TEXT), 'config.json': config([{ id: 'bom', format: 'sarif', file: '../bom.sarif' }]) }, steps: [
    run('check', 'repo', '--language', 'py', '--config', 'config.json', '--out', 'out', '--json'), check('--json'),
    { write: { file: 'bom.sarif', text: bomReport(BOM_TEXT.slice(1)) } }, run('check', 'repo', '--language', 'py', '--config', 'config.json', '--out', 'out', '--json'),
    { write: { file: 'bom.sarif', text: bomReport(BOM_TEXT, BOM_TEXT.slice(1)) } }, run('check', 'repo', '--language', 'py', '--config', 'config.json', '--out', 'out', '--json'),
    { write: { file: 'bom.sarif', text: bomReport(BOM_TEXT + '#') } }, run('check', 'repo', '--language', 'py', '--config', 'config.json', '--out', 'out', '--json'),
  ] },
  'control-characters': { tree: 'ext', files: {
    'c.sarif': sarif({ tool: { driver: { name: 'C' } }, results: [result('File URI.', at('file:///C:/ci/src/a%0Ab.ts', { startLine: 1 })), result('Relative.', at('src/a%1B%5B31m.ts', { startLine: 1 })), result('C1.', at('src/a%C2%9Bb.ts', { startLine: 1 }))] }),
    'eslint.json': json([eslintResult('src/a\tb.ts', [eslintMessage()]), eslintResult('src/main.ts', [eslintMessage()])]),
    'config.json': config([{ id: 'c', format: 'sarif', file: '../c.sarif', pathMappings: [{ from: 'C:/ci', to: '.' }] }, { id: 'lint', format: 'eslint', file: '../eslint.json' }]),
  }, steps: [check('--out', 'out', '--json'), check()] },

  'errors-config': badConfigs([
    false, [], { sources: {} }, { sources: [], severity: 'error' }, { sources: [], severity: null }, { sources: [{ format: 'eslint', file: 'x' }] }, { sources: [{ id: '-a', format: 'eslint', file: 'x' }] },
    { sources: [...one().sources, ...one().sources] }, one({ format: 'pylint' }), one({ file: '' }), one({ pathBase: null }), one({ tool: ' ' }), one({ author: '' }), one({ pathMappings: {} }), one({ pathMappings: [{ from: '', to: 'x' }] }),
    one({ relatedLocations: 'both' }), one({ relatedLocations: null }), one({ categories: [] }), one({ categories: { 'coupling/cycle': ['a'] } }), one({ categories: { 'architecture/boundary': [] } }),
    one({ categories: { 'architecture/boundary': ['a', 'a'] } }), one({ categories: { 'architecture/boundary': [''] } }), one({ categories: { 'architecture/boundary': 'a' } }),
  ]),
  'errors-manifest': manifests({ schema_version: 2 }, { toolVersion: '' }, { configDigest: 'ABC' }, { command: null }, { exitCode: -1 }, { exitCode: 1.5 }, { scope: { files: [] } }, { scope: { files: [''], complete: true } },
    { files: { 'src/main.ts': 'x' } }, { files: { '../x': sha('x') } }, { scope: { files: ['.'], complete: true } }),
  'errors-input': { tree: 'ext', files: { 'bad.json': '{ nope\n', 'eslint.json': '[]\n', 'config.json': config([{ id: 'a', format: 'eslint', file: '../nope.json' }]) }, steps: [
    check('--json'), check(),
    { write: { file: 'config.json', text: config([{ id: 'a', format: 'eslint', file: '../bad.json' }]) } }, check('--json'),
    { write: { file: 'config.json', text: config([{ id: 'a', format: 'eslint', file: 'src' }]) } }, check('--json'),
    { write: { file: 'config.json', text: config([{ id: 'a', format: 'eslint', file: '../eslint.json', manifest: '../nope.json' }]) } }, check('--json'),
    { write: { file: 'config.json', text: config([{ id: 'a', format: 'eslint', file: '../eslint.json', manifest: '../bad.json' }]) } }, check('--json'),
    { write: { file: 'config.json', text: config([{ id: 'a', format: 'eslint', file: '../eslint.json', tool: 'Biome' }]) } }, check('--json'),
  ] },
  'errors-eslint': badReports('eslint', [{}, [1], [{ filePath: 'a', messages: [], suppressedMessages: null }], [{ filePath: 'a', messages: [{}] }], [{ filePath: 'a', messages: [{ message: 'm', ruleId: 1 }] }],
    [{ filePath: 'a', messages: [{ message: 'm', suggestions: null }] }], [{ filePath: 'a', messages: [{ message: 'm', severity: 3 }] }], [{ filePath: 'a', messages: [{ message: 'm', severity: 1, line: 0 }] }], [{ filePath: 'a', messages: [{ message: 'm', severity: 1, line: 1, endColumn: 'x' }] }]]),
  'errors-ruff': badReports('ruff', [{}, [{}], [{ message: 'm', filename: 1 }], [{ message: 'm', code: 1 }], [{ message: 'm', name: 1 }], [{ message: 'm', location: [] }], [{ message: 'm', fix: 'x' }], [{ message: 'm', severity: 'critical' }]]),
  'errors-github': badReports('github-review', [{}, [1], { comments: [], author: 1 }, [{ id: 1, body: ' ' }], [{ id: 1, body: 'x', path: 1 }], { comments: [1] }, { comments: [], author: 1, headCommit: 1 }, { comments: [1], author: 1 }]),
  'errors-sarif': badReports('sarif', [
    { version: '2.1.0', runs: [] },
    sarifDoc({ tool: driver, results: [{ message: { text: 'm' }, rule: { id: 'A', toolComponent: { index: 4 } } }] }),
    sarifDoc({ tool: driver, results: [{ message: { text: 'm' }, ruleId: 'B', rule: { guid: GUID(1) } }] }),
    sarifDoc({ tool: driver, results: [{ message: { text: 'm' }, ruleId: 'B', ruleIndex: 0 }] }),
    // Schema errors: every keyword the SARIF schema uses, and more than 20 at once.
    {}, { version: '2.0.0', runs: [{}], extra: 1 }, [],
    sarifDoc({ tool: { driver: { name: 1, guid: 'nope', rules: [{ id: 'A', helpUri: 'not a uri', guid: 'x' }, { id: 'A', helpUri: 'not a uri', guid: 'x' }], language: 'english' } }, columnKind: 'utf8', redactionTokens: ['a', 'a'],
      invocations: [{ startTimeUtc: '2021-02-29T00:00:00Z', endTimeUtc: 'yesterday', exitCode: 1.5 }] }),
    sarifDoc({ tool: driver, results: [{ message: {}, locations: [{ physicalLocation: {} }, { physicalLocation: { artifactLocation: { uri: 'a b', index: -2 }, region: { startLine: 0 } } }], rank: 200, level: 'fatal', fixes: [{ artifactChanges: [] }], occurrenceCount: 0 }],
      graphs: [{ nodes: [{}] }] }),
    sarifDoc({ tool: driver, results: [{ message: { text: 'm' }, graphTraversals: [{}, { runGraphIndex: 0, resultGraphIndex: 0 }] }], externalPropertyFileReferences: { results: [{}] } }),
    sarifDoc({ tool: driver, results: Array.from({ length: 30 }, (_, i) => ({ message: { text: i }, level: 'bad' })) }),
  ]),
};

// --- units.json: upstream functions and Node on inputs the cases do not reach ------------------------------------------
export const UNITS = {
  urls: [
    ['file:///C:/ci/work/a.ts'], ['file:///C|/ci/a.ts'], ['FILE:///c:/x/../y/./z.ts'], ['file://localhost/C:/a.ts'], ['file://Server/share/a b.ts'], ['file:/srv/app/a.ts'], ['file:C:\\x\\a.ts'],
    ['file:///C:/../../a.ts'], ['file:///srv/%2f/%2e%2e/é.ts'], ['file:///srv/a.ts?x#y'], ['file:///a^b{c}|d'], ['file:'], ['src/a.ts'], ['a.ts', 'file:///C:/work/repo/'], ['a.ts', 'file:///C:/work/repo'],
    ['/abs/a.ts', 'file:///C:/work/repo/'], ['../../../../a.ts', 'file:///C:/work/repo/'], ['..\\a.ts', 'file:///srv/work/repo/'], ['', 'file:///srv/work/repo/'], ['#f', 'file:///srv/x?q'], ['?n', 'file:///srv/x?q#f'],
    ['//host/share/x', 'file:///srv/'], ['D:/x/a.ts', 'file:///C:/work/'], ['file:a.ts', 'file:///srv/work/'], ['src/a b.ts', 'https://CI.example.com:443/work/repo'], ['src/%7Ea.ts', 'https://ci.example.com/work/repo/'],
    ['../x', 'http://h:8080/a/b/c'], ['/x?a=\'b\'', 'https://h/a'], ['//other.example/x', 'https://h/a'], ['https://example.com'], ['a.ts', 'C:/work/repo/'], ['a.ts', 'relative/'], ['a.ts', 'urn:x:y'], ['http:///'],
  ],
  fingerprints: ['', 'a', 'a\n', '\n\n', 'x = 1\ny = 2\nx = 1\n', 'a\r\nb\rc\n', '\t a b\tc\n\ta bc\n', 'é\u{1F600}\n', Array.from({ length: 40 }, (_, i) => `line ${i % 7} of text\n`).join(''), 'same line of text\n'.repeat(12)],
  sources: [
    ['a.ts', Buffer.from('\uFEFFx')], ['a.ts', Buffer.from('\uFEFFé\n', 'utf16le')], ['a.mjs', Buffer.from([0xfe, 0xff, 0, 0x61, 0, 0x62])], ['a.ts', Buffer.from([0x61, 0xff, 0x62])],
    ['a.py', Buffer.from('\uFEFFx')], ['a.py', Buffer.from([...Buffer.from('# coding: latin-1\n'), 0xe9, 0x80])], ['a.pyi', Buffer.from([...Buffer.from('#!/usr/bin/python\n# vim: set fileencoding=Windows-1252 :\n'), 0x80, 0x81, 0xff])],
    ['a.py', Buffer.from([...Buffer.from('x = 1\n# coding: latin-1\n'), 0xe9])], ['a.py', Buffer.from([...Buffer.from('# coding: shift_jis\n'), 0x83, 0x65, 0x83, 0x58])], ['a.py', Buffer.from([...Buffer.from('# coding: gbk\n'), 0xc4, 0xe3])], ['a.py', Buffer.from([...Buffer.from('# coding: euc-kr\n'), 0xb0, 0xa1])], ['a.py', Buffer.from('# coding: nonsense\né')],
    ['a.py', Buffer.from('# coding: utf-8\né')], ['a.py', Buffer.from([...Buffer.from('# coding: iso-8859-15\n'), 0xa4])], ['a.java', Buffer.from('\uFEFFx')],
    ['a.kt', Buffer.from('\uFEFFx')], ['a.kt', Buffer.from('\uFEFF\uFEFFx')], ['a.kt', Buffer.from([0xef, 0xbb, 0xbf, 0x61, 0xff])], ['a.kts', Buffer.from('\uFEFFx')],
  ],
  // [SARIF pointer name, value]: helpUri is `uri`, artifactLocation.uri is `uri-reference`, startTimeUtc is `date-time`.
  formats: [
    ...['https://example.com/a?b#c', 'urn:x:y', 'C:/a', 'a/b', 'word', '#f', '', 'http://[::1]/', 'http://a b/', 'https://example.com/%zz', 'https://exämple.com/', 'mailto:a@b.c', 'file:///C:/a%20b'].map((v) => ['uri', v]),
    ...['src/a.ts', 'src/a b.ts', 'src\\a.ts', 'src/a%20b.ts', 'a%2', '', '#x', '../x', 'C:/a', 'C:\\a', 'é.ts', '%SRCROOT%', 'a:b', 'src/[id].ts'].map((v) => ['uri-reference', v]),
    ...['2026-02-28T10:00:00Z', '2026-02-28t10:00:00.123z', '2026-02-28 10:00:00Z', '2026-02-29T10:00:00Z', '2024-02-29T10:00:00Z', '1900-02-29T10:00:00Z', '2026-13-01T10:00:00Z', '2026-02-28T10:00:00', '2026-02-28T10:00:00+02:00',
      '2026-02-28T10:00:00+0200', '2026-02-28T10:00:00+02', '2026-02-28T24:00:00Z', '2026-02-28T23:59:60Z', '2026-02-28T22:59:60-01:00', '2026-02-28T10:59:60Z', '2026-02-28T10:00Z', '2026-02-28T10:00:00+24:00', '2026-02-28'].map((v) => ['date-time', v]),
  ],
};
