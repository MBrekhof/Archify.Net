# PORT-042, round 2 (implementation): decisions

Reviewer: Mistral Vibe, 22.1 minutes, 0 blocking / 1 should-fix / 6 accepted risk (two of them round 1's 7 and 8, still standing).
Output: `round-2-implementation-out.md`.

| # | Finding | Decision |
|---|---|---|
| 1 | An external location with `endLine` before `startLine` would make `prepare` fail | No change: not reachable. `ExternalImport.cs:147` refuses it ("endLine precedes startLine") and the location then carries no lines. |
| 2 | No 10 s timeout on git | Accepted, marked `ponytail:` in the code; the network cases it guards are off. |
| 3 | Anonymous TypeScript functions are unnamed in Atlas | Accepted, in `docs/deviations.md`. |
| 4 | Suggested commands with `%`, `!` or `"` in a path | Accepted since PORT-040 (decision 4). |
| 5 | The text for a diagram delivery that fails without a message | Accepted: handled failures always carry diagnostics or `error`. |

Found after the review was started, by the full test run and by a copy of the tree with CRLF sources, and not seen by the reviewer:
- The tests' usage normaliser read a static array before it was initialised; 572 command-line tests failed on it. Test code only.
- `Check.Usage` took its line ends from the source file. `.gitattributes` checks `.cs` files out with CRLF, so a fresh clone would have printed
  CRLF in the help and usage errors. The text is now normalised, as `prepare`'s was.
