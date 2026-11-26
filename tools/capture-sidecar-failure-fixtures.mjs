#!/usr/bin/env node
// Dev-time only. Mints tests/fixtures/cli/sidecar-failure: upstream's receipts for an indeterminate sidecar namespace (UPSTREAM-002,
// archify#1071), which v3.2.0 answers with a stack trace. They come from upstream `dev` commit cd62d505, not from the v3.2.0 pin
// of tools/capture-cli-fixtures.mjs (which leaves this group alone); PORT-014's re-pin folds these rows into that tool.
// Usage: node tools/capture-sidecar-failure-fixtures.mjs <skill root at cd62d505>
//   e.g. git -C C:\projects\archify archive cd62d505 archify | tar -x -C <dir>, then pass <dir>\archify
// The fixture shape is capture-cli-fixtures.mjs's {args, files, setup, exit, stdout, stderr}, plus `entries` (every workdir path
// afterwards) and `preserved` (the text of each seeded non-HTML file afterwards).
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const UP = process.argv[2];
if (!UP || !fs.existsSync(path.join(UP, 'bin', 'archify.mjs'))) throw new Error('pass the skill root of upstream at cd62d505');
const cli = path.join(UP, 'bin', 'archify.mjs');
const ROOT = path.resolve(fileURLToPath(import.meta.url), '..', '..');
const GROUP = path.join(ROOT, 'tests', 'fixtures', 'cli', 'sidecar-failure');
const ARTIFACT = 'upstream/examples/class-payments-rendered.html';

const tmpRoot = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'archify-sidecar-failure-')));
process.on('exit', () => fs.rmSync(tmpRoot, { recursive: true, force: true }));
const env = { ...process.env };
for (const k of Object.keys(env)) if (k.startsWith('ARCHIFY_')) delete env[k];
env.ARCHIFY_UPDATE_CHECK_DISABLED = '1';
env.ARCHIFY_CHROME = path.join(tmpRoot, 'missing-chrome', 'chrome.exe');   // no failure here may reach a browser

const expect = (cond, what) => { if (!cond) throw new Error(`fixture expectation failed: ${what}`); };
const walk = (dir, base = dir) => fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) => {
  const full = path.join(dir, e.name);
  return [path.relative(base, full), ...(e.isDirectory() ? walk(full, base) : [])];
});

function mint(name, args, files, setup, inspect) {
  const work = fs.mkdtempSync(path.join(tmpRoot, 'w-'));
  for (const [dest, src] of Object.entries(files)) {
    fs.mkdirSync(path.dirname(path.join(work, dest)), { recursive: true });
    fs.copyFileSync(path.join(ROOT, src), path.join(work, dest));
  }
  const seeded = {};
  for (const step of setup) {
    if (step.write) fs.writeFileSync(path.join(work, step.write), seeded[step.write] = step.text);
    else if (step.denyCreate) {
      // Everyone may not create files or subdirectories here: the namespace probe cannot run.
      const r = spawnSync('icacls', [path.join(work, step.denyCreate), '/deny', '*S-1-1-0:(WD,AD)'], { encoding: 'utf8' });
      expect(r.status === 0, `denyCreate ${step.denyCreate}: ${r.stdout}${r.stderr}`);
    } else throw new Error(`unknown setup step ${JSON.stringify(step)}`);
  }
  const r = spawnSync(process.execPath, [cli, ...args], { cwd: work, env, encoding: 'utf8' });
  if (r.error) throw r.error;
  const tokenise = (text) => {
    const t = text.replaceAll(work.replaceAll('\\', '\\\\'), '<WORK>').replaceAll(work, '<WORK>');
    expect(!t.includes(path.basename(tmpRoot)) && !t.includes(path.basename(UP) + path.sep + 'bin'), `${name}: untokenised path in\n${t}`);
    return t;
  };
  const fixture = {
    args, files, setup, exit: r.status, stdout: tokenise(r.stdout), stderr: tokenise(r.stderr), entries: walk(work).sort(),
    preserved: Object.fromEntries(Object.keys(seeded).map((p) => [p, fs.readFileSync(path.join(work, p), 'utf8')])),
  };
  expect(fixture.exit === 1 && !/\n\s+at /u.test(r.stderr), `${name}: exit 1 without a stack trace, got ${r.status}\n${r.stderr}`);
  for (const [p, text] of Object.entries(seeded)) expect(fixture.preserved[p] === text, `${name}: ${p} preserved`);
  for (const [dest, src] of Object.entries(files)) {
    expect(Buffer.compare(fs.readFileSync(path.join(work, dest)), fs.readFileSync(path.join(ROOT, src))) === 0, `${name}: ${dest} bytes preserved`);
  }
  inspect(fixture, fixture.stdout.startsWith('{') ? JSON.parse(fixture.stdout) : null);
  fs.writeFileSync(path.join(GROUP, `${name}.json`), `${JSON.stringify(fixture, null, 2)}\n`);
  count += 1;
}

fs.rmSync(GROUP, { recursive: true, force: true });
fs.mkdirSync(GROUP, { recursive: true });
let count = 0;
const codes = (receipt) => receipt.diagnostics.map((d) => d.code);

// 1. An upper-case artifact name in a directory where the probe file cannot be created (T/sidecar-failure-cli.test.mjs:23, with a
// real ACL where upstream's test stubs fs.openSync): unknown provenance, and for the browser gates no evidence path either.
const locked = { 'locked/Locked.html': ARTIFACT };
const deny = [{ denyCreate: 'locked' }];
const indeterminate = (d) => d?.code === 'sidecar-case-semantics-indeterminate';
for (const [suffix, extra] of [['', []], ['-required', ['--require-provenance']]]) {
  mint(`check-probe-denied${suffix}`, ['check', 'locked/Locked.html', '--json', ...extra], locked, deny, (f, receipt) => {
    expect(receipt.provenance === 'unknown' && codes(receipt).join() === 'delivery/provenance-unknown'
      && indeterminate(receipt.diagnostics[0].evidence.namespaceReason), `check-probe-denied${suffix}: ${f.stdout}`);
    expect(f.entries.join() === ['locked', path.join('locked', 'Locked.html')].join(), `check-probe-denied${suffix}: nothing written`);
  });
}
for (const command of ['browser-check', 'visual-check']) {
  for (const [suffix, format] of [['json', ['--json']], ['summary', ['--summary']], ['human', []]]) {
    mint(`${command}-probe-denied-${suffix}`, [command, 'locked/Locked.html', ...format], locked, deny, (f, receipt) => {
      expect(f.entries.length === 2, `${command}-probe-denied-${suffix}: nothing written`);
      if (!receipt) return expect(f.stdout === '' && f.stderr.includes('delivery/provenance-unknown') && f.stderr.includes('viewer/evidence-write'), `${command} human: ${f.stderr}`);
      expect(receipt.provenance === 'unknown' && codes(receipt).join() === 'delivery/provenance-unknown,viewer/evidence-write'
        && indeterminate(receipt.diagnostics[1].evidence.errors[0].namespaceReason), `${command}-probe-denied-${suffix}: ${f.stdout}`);
      if (suffix === 'json') expect(JSON.stringify(receipt.sidecars) === '{"files":[]}', `${command}-probe-denied-json: no sidecars`);
      else expect(JSON.stringify(receipt.evidence) === '{"screenshots":[]}', `${command}-probe-denied-summary: no evidence`);
    });
  }
}

// 2. --out-dir names a regular file (T:40): viewer/evidence-write naming that file, through both failure entry paths (the
// provenance refusal with --require-provenance, the engine's input failure without), earlier evidence left alone.
const lower = { 'lower.html': ARTIFACT };
const outFile = [{ write: 'afile', text: 'preserve' }, { write: 'lower.visual-check.json', text: 'previous evidence' }];
for (const command of ['browser-check', 'visual-check']) {
  for (const [strict, provenance] of [['', []], ['-required', ['--require-provenance']]]) {
    for (const [suffix, format] of [['json', ['--json']], ['summary', ['--summary']], ['human', []]]) {
      const name = `${command}-out-dir-file${strict}-${suffix}`;
      mint(name, [command, 'lower.html', ...provenance, ...format, '--out-dir', 'afile'], lower, outFile, (f, receipt) => {
        expect(f.entries.join() === 'afile,lower.html,lower.visual-check.json', `${name}: nothing written`);
        if (!receipt) return expect(f.stdout === '' && f.stderr.includes('viewer/evidence-write'), `${name}: ${f.stderr}`);
        const diagnostic = receipt.diagnostics.find((d) => d.code === 'viewer/evidence-write');
        expect(diagnostic?.evidence.errors[0].namespaceReason.code === 'sidecar-parent-not-directory'
          && receipt.visualReview === (command === 'browser-check' ? 'not-requested' : 'pending'), `${name}: ${f.stdout}`);
        if (suffix === 'json') expect(JSON.stringify(receipt.sidecars) === '{"files":[]}', `${name}: no sidecars`);
        else expect(JSON.stringify(receipt.evidence) === '{"screenshots":[]}', `${name}: no evidence`);
      });
    }
  }
}

// 3. The artifact argument is a drive root: it has no file name to key a sidecar on (invalid-sidecar-component), and its
// directory is the root itself (path.dirname). The provenance refusal is input/artifact-unreadable.
mint('browser-check-root-artifact-json', ['browser-check', 'C:\\', '--json'], {}, [], (f, receipt) => {
  expect(codes(receipt).join() === 'input/artifact-unreadable,viewer/evidence-write' && f.entries.length === 0
    && receipt.diagnostics[1].evidence.errors[0].directory === 'C:\\'
    && receipt.diagnostics[1].evidence.errors[0].namespaceReason.code === 'invalid-sidecar-component', `browser-check-root-artifact-json: ${f.stdout}`);
});
console.log(`minted ${count} sidecar-failure fixtures into ${GROUP}`);
