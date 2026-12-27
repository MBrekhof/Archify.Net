# MCP-002, round 1 (plan), decisions

Gemini (agy, gemini-4-neon-high), conversation fbe682f2-6312-4099-80b7-763f7392df9c, 7.3 minutes. Input 382,911 tokens (4,385,557 more
from cache), output 52,416. Not priced by the tool. BLOCKING 2, SHOULD-FIX 5, ACCEPTED-RISK 1.

| Finding | Decision | Reasoning | Where |
|---|---|---|---|
| 1 A plain replacement misses the temporary path in JSON, in JSON inside JSON, in a long spelling and for files beside it | TAKEN-DIFFERENTLY | The folder name holds a GUID, so one expression matches it from the drive or root on, with any number of backslashes. No JSON walk, no list of spellings. | `ArchifyTools.InlinePath`; `Scrub_HidesEverySpellingOfTheTemporaryPath`, `InlineFailures_NameNoTemporaryPath` |
| 2 The dataflow template keeps `via`, `labelAt` and sides, which switch the automatic layout off | TAKEN | Read in the example (6 `via`, 10 `labelAt`). One list of pins is removed from the nodes and relationships of every type. `row` stays: it is a placement, and leaving it out is in the tips. | `Templates.Pins`; `Template_SentBackAsDiagram_PassesShowcase`, `Template_Finalized_PassesTheBrowserGate` |
| 3 The same for workflow edges and erd widths; the example files are not named | TAKEN | Same list. The table names each example; `class` uses `payments` (three columns). | `Templates.Rows` |
| 4 A page from inline Markdown cannot be patched with local files, and the patch reply names the old path | TAKEN | In the description of `markdown`; the replacement runs on every reply, so also on `archify_patch`. | `MarkdownDescription`; `InlineMarkdown_FinalizesAnExplainer_ThatCanBePatched` |
| 5 `codeAnalysisOffer` names the deleted file, and finalize could repair the temporary file | TAKEN | The `--ir` pair is dropped from the reply. The document is written compactly, which `RepairSourceRanges` declines. Checked with a real finalize on this repository. | `Scrub`; byte count in `Template_SentBackAsDiagram_PassesShowcase` |
| 6 `candidateSha256` and `nextAction` mislead an inline caller | TAKEN | The parameter's description says to leave it out; the template's `next` shows the inline calls. | `ArchifyTools.cs`, `Templates.Reply` |
| 7 No tips for erd, timeline and waterfall, and none about `meta.output` | TAKEN | Written from the skill and the schemas. | `Templates.Rows`, `SharedTips` |
| 8 No browser gate and no Chinese text in the tests (accepted risk) | TAKEN | Both were cheap: ten templates in Chromium take under 40 seconds. | `Template_Finalized_PassesTheBrowserGate`, `Template_WithEveryTextAtItsBudget_PassesShowcase` |

Found while building, not in the review: a client that sends the diagram as JSON text got only "An error occurred invoking". The text is
parsed now, and anything that is no object is refused with the reason (`DiagramSentAsText_IsParsed_...`).

Assumptions (question 5) without a test: a relative `repoRoot` with an inline document (it goes through the same code as for a file).
