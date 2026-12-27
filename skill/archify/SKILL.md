---
name: archify
description: "Create validated architecture, workflow, sequence, data-flow, lifecycle/state, ERD, class, tree, timeline, and waterfall diagrams as explorable standalone HTML with dark/light themes, motion and image/SVG/WebM export. Accept requirements or Mermaid and trace repository evidence for code-backed diagrams. Use when visualizing systems, API calls, pipelines, schemas, histories, timings, or everyday steps and relationships. For page or explainer requests (做成一页, 用页面讲), turn the answer into a one-page Explainer with the conclusion first, structured panels, native diagrams and charts. By default, briefly offer a page for a complex flow, diagnosis, comparison or test/review report and generate only on request. Set [archify explainer: on-demand] to silence offers or [archify explainer: proactive] to generate for eligible answers unasked. Also analyzes the architecture health of a C# repository: module coupling, dependency cycles, complexity hotspots. Not for dashboards."
license: Apache-2.0
metadata:
  version: "archify.net-2 (archify 3.3)"
  author: "tt-a1i (C# port: Archify.Net)"
---

# Archify

Run commands from your working directory. Unless the user names another location, give each new artifact request its own folder `.archify/<type>-<slug>-<YYYYMMDD-HHMMSS>/` there (local time, chosen once): keep the candidate and `<slug>.html` in it and reuse it for repairs. Native diagrams use `candidate.json` with `meta.output` relative to the working directory; explainers may use `candidate.archify.md` and a portable output filename. A later request gets a new folder. Use the MCP tools (`archify_finalize`, `archify_validate`, `archify_render`, `archify_patch`, `archify_guide`) when the `archify` MCP server is available, or run the `archify` CLI tool on `PATH`; input and output paths resolve from your working directory (or the MCP `cwd` argument).

For a native diagram of a real codebase, read [Repository authoring](references/repository-authoring.md) while tracing the requested behavior. A system description uses the native steps below; a frozen candidate uses the handoff path.

## Choose the artifact

- For drawing a system, flow, schema or history, use a native diagram and the Type router. Deliver the requested diagram through `finalize`.
- Use `explainer` directly when the user asks for a page or explainer (“做成一页”, “用页面讲”, “answer with a page”). Skip the offer. For any Explainer you make, read [Explainer authoring](references/explainer-authoring.md), write the complete draft, and run `finalize explainer` for validation, atomic delivery and artifact checks. Use panel patch for local revisions.
- Explainer mode is `offer` by default. A rules line `[archify explainer: <mode>]` in context selects another mode. An instruction in the conversation overrides it for that conversation.
  - `offer` (default, no line needed). Never generate a page unasked. If a complex flow or process, diagnosis or troubleshooting result, option comparison, trade-off or decision, test or review report, or structured plan needs tables, steps or several sections to read well, answer in text first. End with at most one brief offer per conversation for an offline, shareable one-page Explainer that leads with the conclusion and uses interactive diagrams and structured panels. Say that asking for an explainer makes it directly and give the rules to enable automatic pages or silence offers. Once you have offered, skip the offer on later turns in that conversation.
  - `on-demand`. Make a page only when asked and never offer one.
  - `proactive` (opt-in). Also make a page unasked for the complex structured answers eligible for `offer`.
  - `always-on` (opt-in only). Every eligible reply that reaches a conclusion also gets a compact page of at most four panels.
- In every mode, neither generate nor offer a page for small talk, short or one-line answers, ordinary code edits or fixes, routine status updates (“done, tests pass”), raw command output, a requested native diagram, or text-only or no-page requests (“只要文字”, “不用做页面”). The same exclusions apply when the user names another page tool or another skill already made a page for that reply. Make at most one page per reply.
- Only when the user asks to switch modes, write or replace one `[archify explainer: <mode>]` line in the current agent's global rules file (such as `~/.codex/AGENTS.md`, `~/.claude/CLAUDE.md` or `~/.config/devin/AGENTS.md`) and name the file. Use `[archify explainer: on-demand]` for “关闭 explainer 提示” or “only make pages when I ask”, `[archify explainer: proactive]` for “以后复杂问答默认自动生成” or “auto-make explainer pages for complex answers”, and `[archify explainer: always-on]` for “always make a page”. Deleting the line restores `offer`. Never switch to `proactive` or `always-on` unasked.

## Existing candidate handoff

When the user supplies a frozen candidate, run `finalize` first as one CLI invocation. Its passing receipt completes the automated gates; follow any visual review recommendation under Delivery before claiming visual quality. For repair, follow step 5.

## Native diagram authoring

Use this path for ordinary generation. Read branch references only when their stated trigger applies.

1. Choose `architecture`, `workflow`, `sequence`, `dataflow`, `lifecycle`, `erd`, `class`, `tree`, `timeline`, or `waterfall` from the question.
2. Use the exact schema and example paths in the Type router without listing their directories. Read [Authoring defaults](references/authoring-defaults.md) and the mode's example in a bounded batch separate from project documents and complete schemas so neither is truncated; recover any missing section before writing. For a new Architecture, use `"layout": {"mode": "auto"}` and leave component positions to the renderer. Take component and relationship fields from the matching showcase example. Preserve any layout the user supplied. For every mode except Architecture, also read the mode and common schemas. Read the relevant schema definition before choosing any new field, enum, or constrained text, especially boundary kinds. Examples teach shape, not facts. Use fresh IDs, wording, and layout. Go directly to the candidate without preliminary help, doctor, starter validation, temporary diagrams, or output-path listing. Brand marks bundled with the renderer still render when a candidate names one via its `brand` property (`#/$defs/brandMark` in `schemas/common.schema.json`, which defines only the string shape rather than listing IDs; built-in marks are matched by the IDs that upstream's `brands` lookup would have returned, and an unknown string reports `brand/unknown` with closest IDs), while querying and capturing brand marks are not available.
3. Once the requested scope and, for a real codebase, [source evidence](references/repository-authoring.md) are covered, write the complete candidate directly without planning coordinates in prose. Choose Architecture abstraction and connected placement using Authoring defaults before coordinates: show the main user journey and necessary branches, preserve control roles and behavior-changing conditions, and leave enough room for actual relationship labels. No node, relationship, source, view, card, or boundary count is a target or ceiling. Use automatic routes first; add explicit routing only for necessary branch, return, supplied geometry, or measured repair. Set `meta.quality_profile` to `"showcase"` unless the user requests dense `standard`. For a grid ERD with automatic canvas, placement and routing, omit `layout.entityW` and entity `width` to fit fields. With a fixed view box, pinned table or manual route, size wide tables explicitly. For ERD, use a table-first layout: show every physical column in `entities[].attributes`, keep its SQL type and source comment, state every key role a column carries (`key` takes a role or a list, so a junction column is `["pk", "fk"]`, and every `fk` column also needs `references` like `"orders.id"`), and never move columns into cards as a substitute for the table. Classify tables into functional domains before placement, give each domain a concise `tag`, and place its members in one solid rectangle of grid cells — a single row, a single column, or a filled rectangular block, not an L or diagonal. A tagged table always needs `row`/`col`, because absolute coordinates have no grid cells and a domain whose tables do not fill one rectangle cannot be drawn as a band: the renderer reports `erd/domain-not-drawn` instead of publishing a diagram that cannot name the domain. For a multi-domain schema, try one domain per column. A tall ERD with an automatic canvas can scroll vertically to keep fields legible. A schema-first ERD over roughly 8 tables or 50 fields is itself a dense map: author its first complete-field pass at `standard` and upgrade only once the layout still reads.
4. Once the complete first candidate is written, run `finalize` directly via the `archify_finalize` MCP tool or the CLI. Its first gate is showcase validation; successful first drafts need no separate pre-validation. Keep the candidate unchanged while the command runs:

   ```bash
   archify finalize <type> <candidate.json> <output.html> --quality showcase --json
   ```

   For a repository-backed candidate, include evidence on the first draft and use the complete first command: `archify finalize <type> <candidate.json> <output.html> --repo-root <repo-root> --quality showcase --json` (or pass `repoRoot` and `quality` to `archify_finalize`). Pass the `--quality` that matches `meta.quality_profile`, such as `standard` for a dense first ERD pass.

   A passing receipt proves the included `validate`, `deliver`, strict `check`, and real-browser `browser-check` gates passed. Use its compact summary; run standalone commands (such as `archify_validate` for validation/layout inspection or `archify_render` for direct HTML rendering) only for a separate request or focused failure diagnosis.

5. A non-zero exit is never success. Read compact stdout or `evidence.summaryReceipt`, then [repair the failed gate](references/delivery-contract.md#failed-finalize-and-candidate-repair), including its repair limit. Preserve requested meaning and source evidence. For several tangled Architecture routes, read [Architecture layout repair](references/architecture-layout-repair.md); for measured field or geometry failures, read [Authoring contract](references/authoring-contract.md). Edit the connected neighborhood and rerun the complete `finalize` command from step 4. Once a run has reached `browser-check`, the output path owns that evidence: give every later run its own `--out-dir <folder>/review-<n>`.

Before the first candidate, use the authoring references and relevant repository source, not Archify implementation or tests. Inspect Archify implementation if diagnostics remain unactionable after focused repairs.

## Type router

| Type | Use for | Schema | Example |
|---|---|---|---|
| `architecture` | Components, services, cloud/security boundaries, infrastructure; what something everyday is made of | `schemas/architecture.schema.json` | System descriptions, services, libraries, and CLI repos: `examples/web-app.architecture.json`; deployment repos: `examples/production-deployment.architecture.json` |
| `workflow` | Processes, approval gates, tool calls, runbooks, CI/CD; plans and step-by-step life processes | `schemas/workflow.schema.json` | `examples/agent-tool-call.workflow.json` |
| `sequence` | API call chains, request lifecycles, async traces, returns; back-and-forth between people | `schemas/sequence.schema.json` | `examples/cache-miss-request.sequence.json` |
| `dataflow` | Pipelines, ETL/ELT, lineage, governance, consumers; where money or documents go | `schemas/dataflow.schema.json` | `examples/product-analytics.dataflow.json` |
| `lifecycle` | State/status transitions, retries, waiting and terminal states; where an application or order stands | `schemas/lifecycle.schema.json` | `examples/deployment-release.lifecycle.json` |
| `erd` | Tables/entities, attributes, primary/foreign/unique keys, cardinality between them | `schemas/erd.schema.json` | `examples/orders.erd.json` |
| `tree` | Single-parent containment: repository/module trees, capability or feature breakdowns, org-style decomposition | `schemas/tree.schema.json` | `examples/payment-platform.tree.json` |
| `class` | Classes, interfaces, selected members, and dependency/association/inheritance/realization/composition between types | `schemas/class.schema.json` | `examples/payments.class.json` |
| `timeline` | When things happened: incident reviews, release histories, timestamped events on a proportional clock with source lanes | `schemas/timeline.schema.json` | `examples/payment-incident.timeline.json` |
| `waterfall` | Where the time went: span durations, overlap, and nesting of one request or agent run on a common time axis | `schemas/waterfall.schema.json` | `examples/checkout-request.waterfall.json` |

When choosing among native diagram types is ambiguous, call `archify_guide` with `query` (or run `archify guide "<scenario>" --json`). Scenario proof examples are structural references, not facts to copy.

For an everyday subject, keep the same diagram modes and semantic types, then name them for the reader: use everyday `icon` values and `meta.legend` labels as in [Node icons](references/authoring-contract.md#node-icons). Ask for missing personal facts instead of inventing dates, amounts, or rules.

## Mermaid input

Read Mermaid for topology and meaning, then author fresh Archify JSON; do not mechanically render Mermaid styling.

- `flowchart` / `graph` → `workflow`, or `architecture` for a component map.
- `sequenceDiagram` → `sequence`; participants become semantic participants and arrows become messages.
- `stateDiagram` → `lifecycle`; states and transitions retain meaning, not Mermaid style.
- `erDiagram` → `erd`; entity and relationship names, keys, and cardinality retain meaning, not Mermaid style.
- `classDiagram` → `class`; type kinds, selected members, and relationship kinds retain meaning, not Mermaid style.

## Delivery

Use the `finalize` command above for the first candidate and after a repair.

`finalize` stops at the first non-passing gate. Its compact stdout and `<output-stem>.finalize-summary.json` are ordinary evidence. A passing run creates no screenshots and reports `visualReview: "not-requested"`.

When a passing Architecture receipt reports `visualReviewRecommendation.signals.resolvedCrossovers`, save the candidate and follow [Architecture layout repair](references/architecture-layout-repair.md). Where several lines cross the reader’s main path, place the connected main steps in order and put each branch beside the component that owns it. Use the hints to locate the affected relationships. Make one edit to node positions and sizes only: every node, relationship (including its `from` and `to`), label, and source stays as it was. Rerun the complete `finalize` once with `--out-dir <folder>/review-2`, because the previous HTML already owns its browser evidence. `--out-dir` relocates the new browser-check and default finalize receipts, not the HTML or its delivery receipt. Successful delivery rewrites that pair at the requested output path; earlier review evidence remains bound to its original artifact bytes. See [review evidence paths](references/delivery-contract.md#a-new-candidate-at-an-existing-output-path). If that run fails, reports more crossings, or reports the same crossings with more `signals.routesOverSuggestedBends`, restore the copy and finalize it with `--out-dir <folder>/review-3`. Do not start a second placement round. Hints about extra bends alone are optional.

When `layoutReviewRecommendation.action` is `inspect-sequence-width`, follow [Sequence width review](references/delivery-contract.md#sequence-width-review) before handing off a newly authored Sequence.

For a README or project document, inspect the delivered diagram at its intended reading size. Follow the arrows from the starting point through each return or branch needed to answer the request. Verify conditional steps, fields and checks against the source, and name the condition where the reader sees the claim. Repair a broken reading path and inspect the result. For multiple runtimes or conditional handoffs, use the [reader check](references/repository-authoring.md#check-the-readers-answer).

Perceptual review is optional for ordinary generation. Use [Optional capture evidence](references/delivery-contract.md#optional-capture-evidence), with `--out-dir <folder>/visual-check`, for a reproducible review or a concrete route/browser concern. `visualReviewRecommendation` is advisory. Inspect captures before claiming visual quality; qualify any check claim as automated when perceptual review has not occurred.

Read [Delivery contract](references/delivery-contract.md) for failed gates, standalone commands, provenance/recovery, repeated delivery, exports, or opening. Native diagram recovery follows `deliver` → strict provenance `check` → `browser-check`; captures require strict provenance. Explainer delivery uses validate, deliver and check as described in its authoring guide.

For workflow viewport overflow, read [Workflow viewport repair](references/authoring-contract.md#workflow-viewport-repair) before the next layout edit.

When reporting verification details, distinguish artifact checks, browser evidence, captures, and actual perceptual review. For an explicitly requested immediate preview or active desktop loop, see [Optional opening](references/delivery-contract.md#optional-opening).

## Optional viewer capabilities

Architecture, Workflow, Sequence, Dataflow and Lifecycle nodes may carry optional plain-text `explanation` (1–1200 characters). The focused Semantic Passport offers Explain; prose stays outside canonical SVG and visual exports. Omit the field when the existing label, sublabel and sources are sufficient.

Omit `meta.animation`. The Viewer’s Live/Still button controls playback, and the Viewer starts in Still when the reader has no saved preference.

### Cross-diagram navigation (overview → module → detail across HTML artifacts)

- Targets are same-directory `filename.html` only (optional `?` / `#`). No `../`, `/`, or schemes.
- Node `href` is sugar for a one-entry list (label defaults to the node label). `drilldowns` wins if both are present.
- One child: native SVG `<a>` + corner mark; click follows the link; Alt-click focuses Passport.
- Several children: Passport lists every target; click focuses; Ctrl+click / double-click opens the first entry.
- Child diagrams may set `meta.parentHref`. The header Back control appears when `parentHref` or URL `?from=` is present.
- Examples: sibling pair `examples/drilldown-platform.architecture.json` ↔ `examples/drilldown-integrations.architecture.json`; multi-child `examples/drilldown-overview.architecture.json`.

Read `references/viewer-runtime.md` only when the user explicitly asks for Share Cards, Route/Reach cards, motion, deep links, presentation, search/focus, or another Viewer Runtime feature.

## Setup and fallback

No install is required inside the skill package. For setup diagnosis, verify with:

```bash
archify doctor
archify demo <output-directory>
```

Native diagrams also need the `archify` CLI or the `archify-mcp` server: this package ships no HTML template to hand-place SVG into. Explainers require their renderer and real delivery gates; if those are unavailable, report the limitation and give a text answer when useful, without claiming HTML delivery.

## Archify.Net differences

- These upstream commands are not available, and an agent must not run them even when a reference mentions them: `preview` (an explainer included), `compare`, `brands` (query and capture), `migrate`, and `bin/recover-output.mjs`.
- Code Analysis is ported in part; see Code Analysis below. `drift`, `verify-drift` and `import-review` are not: do not run them. `start` and its other name `code-analysis serve` work, without `--pr`, `--base` and `--head`.
- The Architecture Diagnosis offer of the delivery contract comes only when the repository has C# files, because the port reads no other language itself. Its components are never missing. Run `start.argv` as it is, without `--language`, and ignore the contract's link to the Code Analysis guide.
- Guided stories and video (`story`), pull-request review packs (`pr`) and the README SVG export (`export-svg`) are not ported. The Viewer's own export menu still saves SVG.
- Pages carry no feedback footer unless the input sets `meta.feedback_links` (or the explainer's `@meta feedback_links`) to `true`.
- `browser-check` and `finalize` use Playwright's Chromium (install it with `archify install-browser`); `ARCHIFY_CHROME`, Edge discovery and the `__COMPAT_LAYER` note in the delivery contract do not apply.
- `deliver --open` reports that opening is unsupported. Open the HTML file yourself if the user asks.
- There is no update check: no `update` block in a receipt and no update notice.
- Every other command named in the references maps to `archify <command>`. The MCP server exposes `archify_guide`, `archify_get_template`, `archify_validate`, `archify_render`, `archify_finalize` and `archify_patch`. `archify_get_template` serves clients without this skill; with it, use the Type router. Keep passing the candidate file in `input`: a document passed in `diagram` or `markdown` leaves no file to repair. Commands with no tool, such as standalone `deliver`, `check`, `browser-check` and `visual-check`, run as CLI commands.
- `patch explainer` maps to `archify patch` or `archify_patch`.
- Explainer pages carry a different gzip byte stream (.NET's GZip level 6) for their embedded diagram payloads than upstream's Node zlib. It is invisible to a reader: the pages inflate to the same bytes.

## Code Analysis (local repository architecture)

Use it when the user asks about a repository's architecture health: module coupling, dependency cycles, hubs, large or complex functions, where to start refactoring. A request for a diagram is not such a request. It is a CLI command; there is no MCP tool for it. If `archify` is not on `PATH`, ask the user where `archify.exe` is (in the Windows package it is in the `app` folder). A command that was not found is not an analysis result.

- C# repository: `archify code-analysis prepare <repo-root> --out <analysis-dir> [--locale zh-CN|en]`. It reads the `.cs` files without a build and writes `<analysis-dir>/analysis/repo.analysis.html`, one offline page with the findings, their source, a task text per finding and Atlas. Put `<analysis-dir>` outside the repository or in an ignored folder.
- Another language: the same command with `--facts <raw-facts.json>`, a file upstream's archify wrote. Without one the command stops with `extract/adapter-unavailable`; say that the port reads C# only.
- Mixed repository: only the `.cs` files are analyzed. The report lists the files of other languages as not analyzed; say so when delivering.
- Add `--ir <architecture.json>` only when a relevant architecture diagram already exists; the page then shows the findings on it.
- Live page: `archify start <repo-root> [--ir <architecture.json>] [--out <dir>]` prints a local URL and runs until it is stopped. Start it in the background and give the user the URL. The page analyzes when it opens, or on a click on **Code Analysis** with `--ir`. It can re-analyze after an edit, check a task against the current files, and accept or revoke a finding. Stop it when the user is done.
- Headless: `archify code-analysis check <repo-root> [--out <dir>] [--json]` prints the ranked findings. Exit code `1` means findings at or above `--fail-on` (default `warning`), not a failure of the command.
- Cycles are between files and between directories, not between classes: files whose classes refer to each other give a `coupling/import-cycle` warning, and directories that do so a `coupling/cycle` error. In C# both are common and compile fine. References through `var`, `new()`, Razor, XAML and NuGet types are not seen. Read the cited source before judging a finding; a finding is static evidence, not a proven defect, and no finding proves nothing either.
- One finding for a coding agent: `archify code-analysis task <analysis-dir> --finding <id> --root <repo-root>` prints the task text with the cited code. `<analysis-dir>` is `check --out`'s directory, or the `analysis` folder `prepare` wrote.
- What a C# function does, who calls it, how a feature works: `archify code-analysis task <analysis-dir> --question "<question>" --entry <file> [--function <name>] --root <repo-root> --format json` lists its callers, calls and dependencies. Follow [function analysis](references/function-analysis.md) from there; the list is where to start reading, not the answer.
- Deliver the page with one or two scoped observations. After an edit, run `prepare` again into the same `--out` and the project's tests. `archify code-analysis verify-change <analysis-dir> --task <task.json>` then says whether the finding is gone; `<task.json>` is the task saved earlier with `--format json --out <task.json>`.

## Output

Reply in the user's language, as briefly as the result allows; the diagram carries the content, so a single diagram usually needs one line.

- Lead with a clickable Markdown link to the HTML: a descriptive title, not the file name, and its absolute path, wrapped in `<...>` when it contains spaces.
- When the user wants to understand a system or codebase rather than draw a described subject, add one or two sentences with the key takeaway. Skip sentences that only restate what the diagram obviously shows.
- State anything that changes how the diagram should be read: the abstraction level or deliberately omitted parts when a reader might expect them, illustrative rather than measured values, missing source evidence, or requested content dropped or merged during repair.
- For several diagrams, report completion once with a link to an existing overview or compact per-diagram links, not a directory path.

Do not recap commands, repair rounds, hashes, quality profiles, or check lists; they stay in the receipts. If asked whether the diagram was verified, answer in one line, such as “Automated checks passed; not visually reviewed.” Give receipt links and details only for reproducibility or troubleshooting. Disclose requested visual review that could not run, and claim visual inspection only when performed.

Example: `Created [Checkout request timing](/abs/path/checkout-timing.html). Durations are illustrative, not measured.`

For an explainer, the reply must read well without opening the page: the conclusion in one to three lines with the key cause, numbers or recommendation, then, as the very last line, a Markdown link with a descriptive title in the user's language, such as `[查看测试报告](/abs/path/test-report.html)` or `[Open the test report](...)`. Use the absolute path, wrapped in `<...>` when it contains spaces, not `file://`. Never offer a directory, terminal log or auto-open (`--open`) instead of the link. When `finalize explainer` fails or the renderer is unavailable, answer in text, say in one line that the page was not produced, and give no page link. Mention gates only when one failed or writing warnings remain; do not paste the draft.

For an `offer` reply, end with a single sentence in the user's language, for example “Ask for an Explainer to get an offline, shareable page with the conclusion first, interactive diagrams and panels, or set `[archify explainer: proactive]` for automatic pages on complex answers or `[archify explainer: on-demand]` to silence offers.”
