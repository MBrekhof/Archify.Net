# PORT-063, round 1 (implementation), decisions

Gemini (agy, `gemini-4-neon-high`), 11.8 minutes. Tokens: see `docs/reviews/summary.md`. Cost: not priced by the tool.
BLOCKING 0, SHOULD-FIX 1, ACCEPTED-RISK 1.

| # | Finding | Checked | Decision |
|---|---|---|---|
| 1 | The caption warning looks its caption up by group; upstream by position, in another order of the groups | Not reproduced. 288 variants of the document of the reviewer (both orders of the groups, heights, offsets, labels) give no such warning in Node or the port, and equal output. A schema 2 layout places captions clear of the cards; a schema 1 document keeps its order, and there the warnings are equal | No change, no deviation entry: the difference cannot be seen |
| 2 | Two threads that query one `SpatialGrid` can lose items | Read; every grid is made and used inside one render, on one thread | Accepted; a comment at the field says so |

From the answers: every plan finding is fixed, no unreached outcome differs in meaning from upstream, the order of attempts is the one of
upstream, and the route search gives the same route among equal ones.

Found besides the review: the suggested row offset for overlapping cards is measured with the wrong caption size upstream (UPSTREAM-024). The
port measures the caption that is drawn; `docs/deviations.md` has the entry.
