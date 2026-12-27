# MCP-002, round 2 (implementation), decisions

Gemini (agy, gemini-4-neon-high), conversation 19c0a01e-1126-4be8-ad65-6dd98f31efb2, 6.1 minutes. Input 279,911 tokens (1,635,191 more
from cache), output 47,678. Not priced by the tool. BLOCKING 0, SHOULD-FIX 2, ACCEPTED-RISK 0. Round 1: 8 of 8 FIXED.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 The expression for the temporary path can eat earlier text on Linux; spaces in `TMPDIR` and a network `%TEMP%` are not covered | TAKEN in part | A path now starts after a delimiter, or after an escaped line break in a JSON string. Not taken: a `TMPDIR` with spaces and a `%TEMP%` on a network share. There a reply would show (part of) the path of a deleted file, no more. | `ArchifyTools.InlinePath`; four new rows of `Scrub_HidesEverySpellingOfTheTemporaryPath` |
| 2 The language tip tells a client to set `meta.locale` for a language without a viewer catalog | TAKEN | `authoring-contract.md` says to leave it out then; setting it gives a warning in every receipt. | `Templates.SharedTips` |

## Fixed after the last review

Unreviewed, all in the commit of this card:
- the two fixes above;
- `ArchifyTools.TempRoot`, internal: the tests look for leftovers in a folder of their own. In the machine's temp folder they failed
  when another server ran at the same time.
