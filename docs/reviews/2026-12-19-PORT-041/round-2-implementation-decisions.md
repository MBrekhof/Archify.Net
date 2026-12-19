# PORT-041 round 2 (implementation): decisions

- Reviewer: Mistral Vibe (mistral-large-4-0), session `78c2efed-dabb-7d37-c552-799e1dc76db7`.
- Wall time 25.5 minutes, 42 steps; input 7,564,359 tokens (7,369,216 cached), output 149,207; not priced by the tool.
- Counts: BLOCKING 0, SHOULD-FIX 1, ACCEPTED-RISK 2. Round 1: findings 1 to 5 FIXED, 6 deferred to PORT-046 as decided.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 An empty SARIF rule id is kept where upstream gives `null` | TAKEN | `ruleId \|\|= rule.id` (`sarif.mjs`). One word; pinned by a port test. | `Sarif.cs`, `CodeAnalysisExternalTests.Empty_sarif_rule_id_is_no_rule_id` |
| 2 Python coding cookies .NET may not know (`gbk` named) | TAKEN-DIFFERENTLY | `gbk` and `euc-kr` rows added to `units.json`: both decode as `TextDecoder` does. Other labels stay the stated deviation. | `tools/code-analysis-external-seeds.mjs`, `docs/deviations.md` |
| 3 http(s) hosts that need IDNA, IPv6 or percent-decoding | ACCEPTED-RISK | Stated deviation; only text in `origin.nativeLocations`. | `docs/deviations.md` |

From answer 7: the limits (100,000 records, the 32 MiB report) and "Derived external source ids collide" have no test; a line on
PORT-046, with the junction parity of `SourceText.RealPath`.
