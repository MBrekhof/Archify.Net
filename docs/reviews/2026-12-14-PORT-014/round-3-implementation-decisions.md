# PORT-014, round 3 (implementation, second read): decisions

- **Reviewer:** in-session Anthropic subagent (Claude Fable 5.2), given the round-2 prompt and told not to read the
  round-2 output.
- **Wall time, tokens, cost:** not metered for an in-session subagent.
- **Reviewed:** `master..9fb5ac4` on `repin-335`.

**Counts:** BLOCKING 0, SHOULD-FIX 4, ACCEPTED-RISK 0. Round 2 (Mistral Vibe): 0/0/1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1. `web-app.invalid.expected.json` is a v3.2.0 receipt no capture writes; its test stays green against old messages | TAKEN | Reproduced: minted from v3.3.5 the test turns red. The capture now writes it and throws unless upstream fails in `validateArchitecture`. Red row added (C14, codes with C4). | `tools/capture-fixtures.mjs` (after the remote-brand receipt), `tests/fixtures/diagrams/web-app.invalid.expected.json` |
| 2. Four `with-layout-*` argument fixtures are read by no test | TAKEN | Reproduced: renamed to the `validate-` / `inspect-` prefixes the theory enumerates; three are red (C9), `inspect-with-layout` passes. | `tools/capture-cli-fixtures.mjs`, `tests/fixtures/cli/arguments/` |
| 3. Six legend rows (tree, timeline, waterfall) mapped to C3 need change marks | TAKEN | True by construction: their input is the change-marked document. Card C8 in the manifest; C3 keeps lifecycle. | `tools/capture-fixtures.mjs` (`v335` group), `tests/fixtures/diagrams/v335-manifest.json` |
| 4. Accepting `--no-update-notice` has no fixture | TAKEN | Two rows added (`deliver`, `finalize`). Both are red with the hash-only difference of their web-app siblings (C4); the flag is accepted. | `tools/capture-cli-fixtures.mjs`, `tests/fixtures/cli/deliver/`, `tests/fixtures/cli/finalize/` |

After the fixes both capture scripts ran once more, exit 0, and changed only the files these four findings name.
Red after the fixes: 892 of 7,706 (the full run counted 886 of 7,700; the six added rows come from focused runs).

## Not seen by a reviewer

The four fixes above. They change capture scripts and fixtures only, no `src` file.
