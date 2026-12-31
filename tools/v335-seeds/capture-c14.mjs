#!/usr/bin/env node
// PORT-032 (C14): failure receipts of the verified-repair layer, from the real upstream renderer in JSON diagnostic mode.
// Usage (repo root; needs C:\projects\archify at tag v3.5.0): node tools/v335-seeds/capture-c14.mjs [--only <name>]
// Reads tools/v335-seeds/C14-<name>.json (every C14-*.json without --only): an array of
//   { type, name, source, reach, doc }
// `reach` is a text the receipt must contain (a code, a verifiedRepair kind, a fix phrase). Each seed is rendered twice and
// refused unless both runs fail with the same receipt (plan review F3: the repair layer is deterministic). Writes
// tests/fixtures/diagrams/c14-<name>.<type>.json and c14-<name>.<type>.expected.json, replayed by
// ParityTests.C14_failure_receipts_match_upstream.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const UP = 'C:/projects/archify/archify';
const ROOT = path.resolve(fileURLToPath(import.meta.url), '..', '..', '..');
const SEEDS = path.join(ROOT, 'tools/v335-seeds');
const OUT = path.join(ROOT, 'tests/fixtures/diagrams');
const cleanEnv = { ...process.env };
for (const key of Object.keys(cleanEnv)) if (key.startsWith('ARCHIFY_')) delete cleanEnv[key];
cleanEnv.ARCHIFY_CHROME = path.join(os.tmpdir(), 'archify-no-chrome', 'chrome.exe');   // v3.5.0 may start a browser inside a render

const only = process.argv.includes('--only') ? process.argv[process.argv.indexOf('--only') + 1] : null;
const files = fs.readdirSync(SEEDS).filter((file) => /^C14-.+\.json$/.test(file) && (!only || file === `C14-${only}.json`));
if (only && !files.length) throw new Error(`no tools/v335-seeds/C14-${only}.json`);

const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'archify-c14-'));
const write = (file, value) => fs.writeFileSync(file, `${JSON.stringify(value, null, 2)}\n`);

function receiptOf(type, input) {
  try {
    execFileSync(process.execPath, [path.join(UP, `renderers/${type}/render-${type}.mjs`), input, path.join(scratch, 'out.html')],
      { env: { ...cleanEnv, ARCHIFY_DIAGNOSTIC_FORMAT: 'json' }, stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 64 * 1024 * 1024 });
  } catch (error) {
    if (error.status !== 1 || !error.stderr) throw error;
    return String(error.stderr);
  }
  return null;
}

let count = 0;
try {
  for (const file of files) {
    const seeds = JSON.parse(fs.readFileSync(path.join(SEEDS, file), 'utf8'));
    const names = new Set();
    for (const { type, name, reach, doc } of seeds) {
      if (names.has(name)) throw new Error(`${file}: duplicate seed ${name}`);
      names.add(name);
      const input = path.join(OUT, `c14-${name}.${type}.json`);
      write(input, doc);
      const first = receiptOf(type, input);
      if (first === null) throw new Error(`${file} ${name}: rendered, expected a failure receipt`);
      const second = receiptOf(type, input);
      if (second !== first) throw new Error(`${file} ${name}: two runs gave different receipts`);
      if (reach && !first.includes(reach)) throw new Error(`${file} ${name}: receipt lacks ${JSON.stringify(reach)}`);
      write(path.join(OUT, `c14-${name}.${type}.expected.json`), JSON.parse(first));
      count += 1;
    }
    console.log(`${file}: ${seeds.length} receipts`);
  }
} finally {
  fs.rmSync(scratch, { recursive: true, force: true });
}
console.log(`c14: ${count} receipts`);
