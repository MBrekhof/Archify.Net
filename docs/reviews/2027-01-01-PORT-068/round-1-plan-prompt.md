REVIEW ONLY. Change no files, run no state-changing git command, start no builds, tests, captures or servers. Do not open any
appsettings.*.json. Do not start subagents. Reading files, git show, git diff, git log and git grep are fine.

# What is reviewed

The plan of card PORT-068 in C:/Projects/Archify.Net, branch repin-350: docs/superpowers/plans/2027-01-01-port068-code-analysis-engine-350.md. Archify.Net
is a C# port of the Node tool archify; the goal is byte-identical output. The branch moves the port from upstream v3.3.5 to v3.5.0 card by card.
This card does the Code Analysis engine, the importers of tool reports and the question reader. The code of the card is being written while you read: the
working tree may change. Judge the plan against upstream and against HEAD (8689523), not against half-written files.

Read next to it:
- the chain plan: docs/superpowers/plans/2026-12-31-port049-upstream-350.md, sections Decisions, Security items and Global constraints and the card table;
- upstream at v3.5.0: C:/projects/archify (checked out at the tag; git diff v3.3.5 v3.5.0 -- path works there), archify/modules/code-analysis/: evaluate/, graphs/,
  import/, lib/, core/, schemas/, config/, bin/check.mjs, bin/task.mjs, overlay/inject.mjs, overlay/overview.mjs;
- the port at HEAD: src/Archify.Net.CodeAnalysis/ and tools/capture-code-analysis-fixtures.mjs, tools/code-analysis-*-seeds.mjs, tools/code-analysis-schema-patch.json;
- docs/deviations.md, section Code Analysis.

# Earlier rounds

The card before this one: docs/reviews/2027-01-01-PORT-067/. This is the first round of this card.

# Accepted for now, do not report (unless this plan makes one worse; then say how)

- Every failing test that belongs to PORT-069 (the analysis page, the live server, zh-TW) or PORT-070 (skill folder, version number).
- The deviations that docs/deviations.md names: no extractor of upstream is ported, facts come from a file; drift, PR views and verify-change with --base-root are not ported.

# Scope

Wrong claims about upstream or the port that the build would rest on, missing behaviour, security, and an order that cannot work. Realistic
input only: tag a finding on contrived input as park. Not wanted: style, naming, praise, features deferred to later cards. An empty findings
list is the right answer when the plan is sound; do not pad.

# Questions

1. git diff v3.3.5 v3.5.0 over the upstream folders above, without extract/ and test/: which change that reaches the output of check, task or verify-change does the plan
   miss, and which change is put in the wrong card? This question matters most.
2. The config digest: after the plan, is the digest of a default run unchanged for every language except Kotlin, C# and declared languages included? Which other
   place compares or prints the include and exclude lists (SourceInventory, the C# adapter, the C/C++ include override)?
3. Kotlin as a known language: which switch on a language name in the port is not in the plan? What changes for a facts file that already says kotlin today,
   when it was read as a declared language?
4. SARIF rule outcomes: where would a C# port differ from ruleOutcomesOf and statedRuleId (index -1, a GUID without index, an empty rule id, sort order)?
5. External import: relatedLocations, categories, the separate id counter and the text hashes with a BOM. Which existing id, review digest, baseline or comparison
   changes for a report without these settings?
6. Control characters in a path: which way into the importer still lets one through (SARIF uri, uriBaseId, pathMappings, manifest files and scope, GitHub review
   path, ESLint source), and where does such a path end up (terminal output, task text, page)?
7. findingFiles and indicators are in this card and the rest of overlay/inject.mjs is in the next one. Is there output of check that needs more of it?
8. Decision 2 (the name Kotlin where upstream says Java) and decision 1 (no questions for Kotlin): what do they break, or is there a simpler choice?

# Format of a finding

- severity: BLOCKING (a wrong claim the design rests on, or output that differs on ordinary input), SHOULD-FIX or ACCEPTED-RISK;
- the file and line;
- the concrete input that goes wrong;
- a fix;
- VERIFIED or ASSUMPTION.

Then the direct answers to the questions, short. Last line: BLOCKING: n, SHOULD-FIX: n, ACCEPTED-RISK: n
