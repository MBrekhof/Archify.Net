# PORT-033 round 2 (implementation): decisions

- Reviewer: Mistral Vibe 3.1.4, session `7cc1a67a-133c-d4e4-645a-72b6e34ad7d6`.
- Wall time 12.3 minutes, 52 steps. Input 5,144,652 tokens (4,968,960 cached), output 48,111. Cost: not priced by the tool.
- Counts: 0/2/1. Round 1: F1 FIXED, F2 FIXED, F3 FIXED, the Q4 rejection implemented as decided.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 (SHOULD-FIX): `docs/deviations.md:7` says SKILL.md is re-derived from the 3.2.0 skill | TAKEN | Checked: stale current-state sentence; now "3.3.5 skill (PORT-033)", and "of upstream 3.2.0" dropped from the same line | `docs/deviations.md:7` |
| 2 (SHOULD-FIX): SKILL.md says ".NET's GZip level 9" | TAKEN | Checked `ExplainerBundle.cs:162`: level 6 since C12. Pre-existing, but a shipped sentence; the test phrase "different gzip byte stream" stays | `skill/archify/SKILL.md` |
| 3 (ACCEPTED-RISK): SKILL.md's no-shell fallback names `assets/template.html`, which the package does not ship | TAKEN-DIFFERENTLY | Checked: `skill/archify` has no `assets/`. The sentence now says native diagrams need the CLI or the MCP server | `skill/archify/SKILL.md` "Setup and fallback" |

Fixed after the last review (unreviewed, all three one-line text changes in the rows above); `SkillPackageTests` 4/4 after them.
Nothing in them changes app behaviour; the SKILL.md lines are what an agent reads.
