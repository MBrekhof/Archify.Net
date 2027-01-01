# PORT-070, plan round (Gemini): decisions

2 blocking, 3 should-fix. All five accepted; no finding was wrong. Most of it was already in the skill when the round came in.

1. *Two skill assertions.* `codeAnalysisOffer` leaves the list of forbidden words, because the port has the offer.
   `[archify explainer: always-on]` stays in `SKILL.md`, next to `proactive`.
2. *Four upstream statements that are false here.* Three were gone already (compact `build`, the exported SVG, the update notice). The
   sentence that points to "Optional opening" (`deliver --open`, `preview`) is removed as well.
3. *`guide --draft` and `archify_get_template` mention `build`.* Their text stays upstream's. The differences section tells the agent to ignore that advice and
   write native JSON. The old sentence about `archify_get_template` is gone.
4. *Traps in the references that are not commands.* One line added: the port reads no `ARCHIFY_*` variable. Receipt fields that never appear (`updateNotice`,
   `briefCoverage`, recovery fields) are not listed one by one: an agent that does not see a field has nothing to do.
5. *Documents.* The two seed READMEs, the comment in `ArchifyMcpServer.cs`, and five places in `docs/deviations.md`: the skill's version, the list of missing
   commands, eight languages, the `archify.si` link, the row about `Finalize.Compact` (ported since, removed). UPSTREAM-022 to -026 moved to the
   v3.5.0 section. In `docs/status.md` the totals at the top change; the lines about v3.3.5 describe that state and stay.
