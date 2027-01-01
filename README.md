# Archify.Net

<a href="https://mbrekhof.github.io/Archify.Net/docs/images/archify-net.html">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/hero-dark.png">
  <img alt="Archify.Net system overview rendered by Archify.Net: Claude Code reaches archify-mcp over MCP stdio, which calls the archify CLI in-process; the CLI, a developer shell or a .NET app drive the ArchifyNet facade, which runs load gates, the ten renderers and the TemplateWriter, with the artifact checker, repository evidence via git, and the delivered HTML checked in headless Chromium" src="docs/images/hero-light.png">
</picture>
</a>

<sub>Archify.Net drawing itself: [`docs/images/archify-net.architecture.json`](docs/images/archify-net.architecture.json), rendered to [interactive HTML](https://mbrekhof.github.io/Archify.Net/docs/images/archify-net.html) by `archify finalize architecture` through the `archify-mcp` server.</sub>

A C# port of [archify](https://github.com/tt-a1i/archify) 3.3.5, pinned at upstream tag `v3.3.5` (commit `9045d283`).
Upstream's Code Analysis is ported in part: `archify start` (a live page), `archify code-analysis check`, `prepare` (the analysis page), `task` and `verify-change`, for C# repositories directly and for other languages from a `raw-facts.json` file (see [Code Analysis](#code-analysis)).
Stories, PR review packs and README SVG export are not ported (see [Known deviations](#known-deviations-from-upstream)).
It renders ten diagram types from JSON into standalone HTML with inline SVG, compiles Markdown or JSON `explainer` drafts (with embedded native diagrams and six Pele chart types) into one-page interactive answers, and checks the result.
The correctness bar is byte parity: the HTML it writes is byte-identical to upstream's for the same input, apart from two
stated defaults (the page carries the port's own notices block, and no feedback footer unless the input asks for it).
The reader-side viewer stays JavaScript and is embedded verbatim from `upstream/`.

.NET 10, C# 14. The library has one NuGet dependency, AngleSharp 1.11.1, which the checkers use to read HTML where upstream uses parse5.

## What's new in 3.3.5

The port moved from archify 3.2.0 to 3.3.5 (December 2026). New and improved, all byte-identical to upstream:

- **Automatic architecture layout.** `"layout": {"mode": "auto"}` places components and routes relationships for you; a
  new architecture needs no coordinates. Hand-placed layouts still work as before.
- **Change review.** Elements of all ten diagram types take `change` (`added`, `modified`, `removed`,
  `unchanged`) to draw a before/after superset, with removed elements kept as ghosts, and `emphasis` to make an element
  read first without relying on colour.
- **Cross-diagram navigation.** In architecture, workflow, sequence, dataflow and lifecycle, a node's `href` or
  `drilldowns` links to sibling diagrams (overview → module → detail), and
  `meta.parentHref` gives the child a Back control.
- **Node explanations and payloads.** Architecture, workflow, sequence, dataflow and lifecycle nodes take an optional
  `explanation` the Viewer shows on demand; sequence messages and dataflow flows carry an optional JSON payload.
- **Layout reports for every type.** `validate --layout-json` now covers all ten types, `validate --json --with-layout`
  adds the report to a passing receipt, and `archify_validate` has `withLayout`.
- **Verified repair.** A failing diagnostic can carry `evidence.verifiedRepair`: a candidate edit the renderer has already
  re-rendered and checked, with the condition it rests on. An agent still confirms it matches the author's intent.
- **Better routing.** A new architecture router, the ERD and class relationships moved onto it, and reworked workflow and
  dataflow layout. ERDs on an automatic grid size tables to fit their fields.
- **Explainer and checker at 3.3.5.** The explainer pages, `patch` and the artifact checker follow upstream 3.3.5; the
  checkers read HTML through AngleSharp.
- **More locales and examples.** Russian and Thai Viewer locales, and eight new example inputs (`checkout-ledger`
  architecture, ERD and sequence; five drilldown diagrams).
- **Skill.** `skill/archify/SKILL.md` follows the 3.3.5 skill: an explainer page is offered for complex answers and made
  when asked, unless a `[archify explainer: ...]` rule says otherwise.
- **Licence and page defaults.** Archify is Apache-2.0 since 3.3.x and so is the port. Pages carry the port's own notices,
  and no feedback footer unless the input sets `meta.feedback_links: true`.

Code Analysis was ported as its own chain (PORT-017): `code-analysis check` and `prepare`, later `task`, `verify-change` and `start` (see [Code Analysis](#code-analysis)).
Its other subcommands are not ported yet. Not ported either: stories and video (`story`), PR review packs (`pr`) and the README
SVG export (`export-svg`). Details per card are in [`docs/status.md`](docs/status.md).

## Contents

- [What's new in 3.3.5](#whats-new-in-335)
- [Status](#status)
- [Quick start](#quick-start)
- [Library surface](#library-surface)
- [Diagram types](#diagram-types)
- [Source evidence](#source-evidence)
- [Command-line tool](#command-line-tool)
- [Code Analysis](#code-analysis)
- [MCP server and skill](#mcp-server-and-skill)
- [Build and test](#build-and-test)
- [How parity is tested](#how-parity-is-tested)
- [Repository layout](#repository-layout)
- [Updating fixtures from upstream](#updating-fixtures-from-upstream)
- [Design documents](#design-documents)
- [Known deviations from upstream](#known-deviations-from-upstream)
- [Credits and license](#credits-and-license)

## Status

The port is built library first (`Archify.Net.Core`), then a CLI, then an MCP server.

| Phase | Scope | Status |
|---|---|---|
| 1 | Foundation, validation gates, architecture renderer, artifact checker | Done |
| 2 | erd/grid, sequence, lifecycle, class, tree, timeline, waterfall renderers | Done |
| 3 | workflow and dataflow renderers | Done |
| 4 | erd renderer and repository evidence | Done |
| 5 | CLI, receipts, sidecars, lock and journal, Playwright browser and visual gates | Done |
| 6 | MCP server and SKILL.md | Done |
| PORT-007 | Re-pin to upstream 3.2.0: timeline DST ticks, waterfall time precision, erd bridges, migration contracts, CLI `browserCheck` | Done |
| PORT-008 | Pele charts in C#: pie, xychart, quadrantChart, sankey, radar, venn | Done |
| PORT-009 | The explainer type: one-page answers from a Markdown draft, `patch`, the explainer browser gate, `archify_patch` and the re-derived skill | Done |
| PORT-014, PORT-020 to PORT-034 | Re-pin to upstream 3.3.5: all ten renderers, architecture `layout.mode: "auto"`, change marks, drilldowns, layout reports for every type, verified repair, the checker and explainer at v3.3.5, the port's own notices block, the re-derived skill | Done |
| PORT-040 | Code Analysis C1: the analysis engine and `archify code-analysis check` from a raw-facts file (module graph, rules but duplicate code, baseline and compare, overview, diagram alignment, the five `--out` documents and their lock) | Done |
| PORT-041 | Code Analysis C2: findings imported from SARIF 2.1.0, ESLint, Ruff and GitHub review reports (`external` in the config) | Done |
| PORT-042 | Code Analysis C3: `archify code-analysis prepare`, the offline analysis page (findings, AI tasks, Atlas, Atlas 3D on a diagram) | Done |
| PORT-043 | Code Analysis C4: C# repositories are read directly, with Roslyn and without a build | Done |
| PORT-044 | Code Analysis C5: the skill and the documents, chain merged | Done |
| PORT-038 | `archify code-analysis task` (a finding's task text, its evidence check, `--question` about a function) and `verify-change`; C# calls in the facts | Done |
| PORT-037 | `archify start` and `code-analysis serve`: the analysis as a live page on 127.0.0.1; the offer after a passing `finalize architecture` | Done |

The full suite (`dotnet test`) runs 8760 tests: 7274 in `Archify.Net.Core.Tests`, 1469 in `Archify.Net.Cli.Tests` and 17 in `Archify.Net.Mcp.Tests` (PORT-037, 2026-12-19, 0 failed; of the 97 tests of the Browser category, the 4 of the live page ran with PORT-037 and the other 93 on 2026-12-19, before PORT-038).
Per-phase parity results and test counts are in [`docs/status.md`](docs/status.md).

## Quick start

Reference `src/Archify.Net.Core/Archify.Net.Core.csproj` (there is no NuGet package yet), then:

```csharp
using System.Text.Json.Nodes;
using Archify.Net;

var diagram = JsonNode.Parse(File.ReadAllText("web-app.architecture.json"))!;

var result = ArchifyNet.Render(DiagramType.Architecture, diagram);
if (result.Html.Length == 0)
{
    // Input or renderer problems never throw: they come back as diagnostics with upstream's codes.
    foreach (var d in result.Diagnostics)
        Console.Error.WriteLine($"{d.Severity} {d.Code} {d.Path}: {d.Message}");
    return 1;
}

File.WriteAllText("web-app.html", result.Html);

// The artifact checker upstream runs on a written file, here on the HTML string.
var check = ArchifyNet.Check(result.Html);
Console.WriteLine(check.Ok ? "check ok" : check.Report.ToJsonString());
return 0;
```

`DiagramTypes.Parse("sequence")` maps upstream's type names to the enum. Example inputs for every type are under
`upstream/examples/` (`<name>.<type>.json`).

## Library surface

`Archify.Net.Core` exposes one static facade, `ArchifyNet`, in namespace `Archify.Net`:

- `Render(type, diagram, options)` runs the load gates and the renderer. It returns a `RenderResult`: `Html`, `Svg`,
  `Cards`, `Diagnostics` and `Layout` (the layout report upstream prints with `--layout-json`).
- `Check(html, options)` runs the artifact checker. Its `Report` JSON equals upstream's
  `scripts/check-render-output.mjs` minus `file`; `Ok` mirrors the report's `ok`.
- `Validate(type, diagram, options)` renders, checks, and returns the render diagnostics followed by the checker's.
- `Layout(type, diagram, options)` runs the load gates and returns the layout report (`--layout-json`) without HTML, for every native type.
- `RenderExplainer(sourceText, options)` prepares and renders a Markdown or JSON explainer draft into a standalone HTML page.

`RenderOptions(Quality, RepoRoot)` selects the quality profile (`Standard` or `Showcase`, upstream's environment-driven
profile as an option) and the repository root for evidence (see [Source evidence](#source-evidence)).
`CheckOptions(RequireProvenance)` is not implemented in the library: the provenance checks live in the CLI (`archify check --require-provenance`).

Input and validation problems come back as `Diagnostic` records with upstream's codes, messages, subjects, evidence
and supported fixes. Any other renderer error comes back as an `internal/unclassified` diagnostic whose evidence names
the exception type, as upstream's JSON-mode boundary does. All ten diagram types render. The facade throws only
`NotSupportedException` (from `Check` when `RequireProvenance` is set, or from `Render`, `Layout` and `Validate` when passed `DiagramType.Explainer` — use `RenderExplainer`) and `ArgumentNullException` (when `Check` is given a null `byte[]`).

The facade is named `ArchifyNet`, not `Archify`: a class of that name inside namespace `Archify.Net` cannot be named
from consumer code.

## Diagram types

| Type | Upstream renderer | Port | Phase | Example |
|---|---|---|---|---|
| architecture | `renderers/architecture` | `src/Archify.Net.Core/Architecture` | 1 | [`web-app`](https://mbrekhof.github.io/Archify.Net/upstream/examples/web-app-rendered.html) ([JSON](upstream/examples/web-app.architecture.json)) |
| sequence | `renderers/sequence` | `src/Archify.Net.Core/Sequence` | 2 | [`cache-miss-request`](https://mbrekhof.github.io/Archify.Net/upstream/examples/sequence-cache-miss-request.html) ([JSON](upstream/examples/cache-miss-request.sequence.json)) |
| lifecycle | `renderers/lifecycle` | `src/Archify.Net.Core/Lifecycle` | 2 | [`agent-run`](https://mbrekhof.github.io/Archify.Net/upstream/examples/lifecycle-agent-run.html) ([JSON](upstream/examples/agent-run.lifecycle.json)) |
| class | `renderers/class` | `src/Archify.Net.Core/Class` | 2 | [`payment-processors`](https://mbrekhof.github.io/Archify.Net/upstream/examples/class-payment-processors-rendered.html) ([JSON](upstream/examples/payment-processors.class.json)) |
| tree | `renderers/tree` | `src/Archify.Net.Core/Tree` | 2 | [`payment-platform`](https://mbrekhof.github.io/Archify.Net/upstream/examples/tree-payment-platform-rendered.html) ([JSON](upstream/examples/payment-platform.tree.json)) |
| timeline | `renderers/timeline` | `src/Archify.Net.Core/Timeline` | 2 | [`payment-incident`](https://mbrekhof.github.io/Archify.Net/upstream/examples/timeline-payment-incident-rendered.html) ([JSON](upstream/examples/payment-incident.timeline.json)) |
| waterfall | `renderers/waterfall` | `src/Archify.Net.Core/Waterfall` | 2 | [`checkout-request`](https://mbrekhof.github.io/Archify.Net/upstream/examples/waterfall-checkout-request-rendered.html) ([JSON](upstream/examples/checkout-request.waterfall.json)) |
| workflow | `renderers/workflow` | `src/Archify.Net.Core/Workflow` | 3 | [`agent-tool-call`](https://mbrekhof.github.io/Archify.Net/upstream/examples/workflow-agent-tool-call-rendered.html) ([JSON](upstream/examples/agent-tool-call.workflow.json)) |
| dataflow | `renderers/dataflow` | `src/Archify.Net.Core/Dataflow` | 3 | [`product-analytics`](https://mbrekhof.github.io/Archify.Net/upstream/examples/dataflow-product-analytics.html) ([JSON](upstream/examples/product-analytics.dataflow.json)) |
| erd | `renderers/erd` | `src/Archify.Net.Core/Erd` | 4 | [`orders`](https://mbrekhof.github.io/Archify.Net/upstream/examples/erd-orders-rendered.html) ([JSON](upstream/examples/orders.erd.json)) |

All ten types are ported.

### Charts

archify 3.3.5 draws charts for its explainer type with a vendored copy of Pele 1.3.0. `src/Archify.Net.Core/Pele` ports
it. The six chart fence types (pie, xychart, quadrantChart, sankey, radar, venn) render to SVG as archify 3.3.5 does,
byte for byte, apart from the deviations in [`docs/deviations.md`](docs/deviations.md#pele-charts-port-008). They are
reached through the explainer type (below): a `mermaid` fence or a chart data file in an explainer draft.

### Explainer

archify 3.3.5's `explainer` type turns a Markdown (or JSON) draft into a one-page answer: the conclusion first, then
structured panels with native diagrams and charts. `ArchifyNet.RenderExplainer` renders it from the library; the CLI takes it
in `validate`, `deliver`, `render`, `check`, `patch` and `finalize` (`archify finalize explainer answer.archify.md answer.html
--browser-check` adds the browser gate), and `archify-mcp` in `archify_validate`, `archify_render`, `archify_finalize` and
`archify_patch`. A page equals upstream's byte for byte except its gzip payloads, which are .NET's stream and inflate to the
same bytes, and its notices block and feedback footer (see [`docs/deviations.md`](docs/deviations.md#explainer-port-009)).

Showcase: [`showcase/explainer/`](showcase/explainer/index.html) holds four explainers rendered by the port with
`archify deliver explainer <case>.archify.md <case>.html --quality standard`, from the v3.3.5 drafts of upstream's cases. Three
of upstream's drafts are Chinese; the showcase has English translations of them, and `tls-first-visit` as upstream wrote it. Live at
https://mbrekhof.github.io/Archify.Net/showcase/explainer/ next to upstream's own copies at
https://tt-a1i.github.io/archify/cases/explainer/. The committed pages are the port's render at its public defaults
(`Showcase_pages_are_the_ports_render_of_their_drafts`); the same drafts rendered with upstream's defaults equal Node's
v3.3.5 output (the `showcase` seed group). Upstream's own Chinese drafts stay in the parity suite (the `cases` seed group).

## Source evidence

A diagram can cite the code it describes. Pass the root of a local clone:

```csharp
var result = ArchifyNet.Render(DiagramType.Architecture, diagram, new RenderOptions(RepoRoot: @"C:\src\my-repo"));
```

- The diagram needs `meta.repository` (`url` and a 40-hex `revision`, optionally `provider` and `link_mode`) and
  `sources` on its nodes.
- `git` must be on PATH, in an absolute entry: a `git` in the current directory is never run. The port runs it as a child
  process, as upstream does. `Render` with `RepoRoot` runs git synchronously: a git call that stalls (for example a repo on
  a stalled network share) is killed after 60 seconds, and each call holds dedicated threads (not thread-pool threads)
  while it runs.
- No inherited `GIT_*` variable reaches git, so a git hook's `GIT_DIR` cannot redirect it. A `safe.directory` passed only
  through `GIT_CONFIG_*` variables therefore has no effect; put it in the user's git configuration.
- Before rendering, the load gates verify the clone against the diagram: the origin remote identifies the same repository
  as `meta.repository.url`, the revision exists in the clone, and every cited file and line range exists at that revision.
  A failure comes back as a `repository-evidence/*` diagnostic with upstream's code and message.
- The verified payload lands in the HTML template. The SVG changes only by the source badges in dataflow, lifecycle,
  tree and workflow diagrams.
- Without `RepoRoot`, or for a diagram with no `meta.repository` and no sources, no `git` process starts.

## Command-line tool

`src/Archify.Net.Cli` is the `archify` dotnet tool (net10.0). It is a port of upstream's `bin/archify.mjs`, with the deviations
listed in [`docs/deviations.md`](docs/deviations.md#cli-phase-5).

Install (there is no NuGet feed yet; pack it first):

```
dotnet pack src/Archify.Net.Cli -o nupkg
dotnet tool update --global Archify.Net.Cli --add-source nupkg
archify install-browser
```

`dotnet tool update` also does the first install. `archify install-browser` downloads the pinned Playwright Chromium headless shell. Only `browser-check`, `visual-check` and
`finalize` need it; `archify doctor` reports whether it is installed.

Commands, each with one example (`<type>` is one of architecture, workflow, sequence, dataflow, lifecycle, erd, tree, class,
timeline, waterfall, or `explainer` for `validate`, `deliver`, `render` and `finalize`, whose input is then a `.md` or `.json` draft;
`archify --help` prints the full usage):

| Command | Example |
|---|---|
| `render` | `archify render architecture web-app.json web-app.html` |
| `deliver` | `archify deliver architecture web-app.json web-app.html --json` |
| `finalize` | `archify finalize architecture web-app.json web-app.html --receipt receipt.json` |
| `validate` | `archify validate architecture web-app.json --layout-json --layout-format v2` |
| `inspect` | `archify inspect architecture web-app.json` |
| `check` | `archify check web-app.html --require-provenance` |
| `browser-check` | `archify browser-check web-app.html --summary` |
| `visual-check` | `archify visual-check web-app.html --out-dir evidence` |
| `guide` | `archify guide "payment flow" --lang en`, or `archify guide --draft workflow` for the fields, text budgets and an example of a type |
| `examples` | `archify examples` (renders 15 example diagrams to HTML in `./examples/`) |
| `patch` | `archify patch explainer answer.html clauses replacement.md revised.html --json` (explainer pages only) |
| `doctor` | `archify doctor` |
| `install-browser` | `archify install-browser` |
| `demo` | `archify demo demo-out` (writes `demo-out/archify-demo.html`) |

`--quality standard|showcase` overrides the diagram's `meta.quality_profile`. Without it, `finalize` uses showcase; every other
command uses the diagram's `meta.quality_profile`, else standard. `--repo-root <path>` is the other flag; the CLI reads no
`ARCHIFY_*` environment variable.
`deliver` writes the artifact plus a `<name>.delivery.json` provenance sidecar; `finalize` runs deliver, check and browser-check
and writes a receipt.

Exit codes, as upstream's: `0` success; `1` the command ran and failed (diagnostics, a failed gate, a crash); `2` the command
could not run or was refused (usage and argument errors, an unknown command, an unsupported option, Chromium unavailable).
One exception, as upstream (A:5633-5635): `browser-check` and `visual-check` exit `1` on an unknown option or a wrong number of
arguments (`--out-dir` without a value still exits `2`).
`--json` prints the receipt on stdout; without it the diagnostics go to stderr.

## Code Analysis

Upstream's Code Analysis reads a repository, builds a module graph, runs architecture rules (dependency and import
cycles, hubs, concentration, internal leaks, layer boundaries, function complexity) and writes reviewable findings. The
port has its engine, the `check` command, the analysis page, saved or live, and the tasks for an agent (`src/Archify.Net.CodeAnalysis`, PORT-037, PORT-038 and PORT-040 to PORT-043):

```
archify start <repo-root> [--facts raw-facts.json] [--ir <architecture.json> [--map file]] [--out <dir>]
  [--locale en|zh-CN|zh-TW] [--language …] [--config file] [--baseline file] [--quality standard|showcase]
archify code-analysis check <repo-root> [--facts raw-facts.json] [--language csharp|ts|py|java|kotlin|go|rust|c|cpp] [--config file]
  [--ir <architecture.json> [--map file]] [--baseline file] [--compare findings.json] [--out dir]
  [--fail-on error|warning|info|never] [--new-only] [--update-baseline | --accept id | --revoke id] [--reason text] [--json]
archify code-analysis prepare <repo-root> [--facts raw-facts.json] --out <dir> [--ir <architecture.json> [--map file]]
  [--locale en|zh-CN|zh-TW] [--language …] [--config file] [--baseline file] [--quality standard|showcase]
archify code-analysis task <analysis-dir> --finding <id> … [--root <repo-root>] [--command cmd] [--format md|json] [--out file] [--require-valid]
archify code-analysis task --verify <task.json> --root <repo-root> [--format md|json] [--out file] [--require-valid]
archify code-analysis task [<analysis-dir>] --question <text> --entry <file> --root <repo-root> [--function <name>] [--format md|json] [--out file]
archify code-analysis verify-change <analysis-dir> --task <task.json> [--checks <checks.json> | --checks-template]
```

- **Input.** A C# repository is read as it is: `archify code-analysis check .` parses the `.cs` files with Roslyn, without restore
  or build (1,000 files take about 20 seconds). For the other languages the port has no extractors and reads `--facts`, a
  `raw-facts.json` as upstream writes it (with `--out`, upstream saves one next to its findings). `--language`, when given,
  must match. A facts file can also declare a language neither knows, such as `"language": "COBOL"`, written by your own tool: the
  rules, the page and the questions below then work under that name (`docs/deviations.md`, "More languages", has the details).
- **Output.** The same receipt, text report, exit code (`0` passed, `1` gate failed, `2` error) and `--out` documents
  (`raw-facts.json`, `module-graph.json`, `review.json`, `overview.json`, `findings.json`) as upstream, byte for byte. The
  baseline commands (`--update-baseline`, `--accept`, `--revoke`) write the same baseline file. Command lines the report
  suggests start with `archify` and carry `--facts` when it was given.
- **The page.** `prepare` writes `<dir>/analysis/repo.analysis.html`, one offline file: the findings with their source, a task
  text per finding to paste into a coding agent, and Atlas, the map of files, functions and imports. With `--ir` the diagram is
  delivered as `<dir>/architecture.html` first, and the page shows the findings on its components and adds Atlas 3D. In a git
  tree, changed lines are marked. The run before stays in `<dir>/analysis.previous` and is compared with. The receipt names the files.
- **The live page.** `archify start .` prints a URL on 127.0.0.1 and runs until Ctrl+C. The page analyzes when it opens, or on a click
  when there is a diagram (`--ir`). It can analyze again after an edit, check a task against the files as they are now, and accept or
  revoke a finding in the baseline. Without `--out` it writes to a new temporary folder. Only this computer can reach it, and other
  web pages cannot use it. The page of a large repository (more than 8 MiB of source) loads each source when it is opened; the
  saved file of such a run has none, so use `prepare` for a page to pass on. A passing `finalize architecture --repo-root <C# repository>`
  prints the command. `code-analysis serve` is the same with a required `--out`.
- **Tasks.** `task --finding` writes the text the page offers per finding, for one or more findings, and with `--root` says whether the
  cited code is still there. `task --verify` checks that again for a saved JSON task. After the change and a new `prepare` run into the
  same `--out`, `verify-change` says whether the findings are gone and takes the results of the project's own checks.
- **Questions.** `task --question "Who saves an order?" --entry src/Store.cs --function Save --root .` lists the callers of a C# function,
  its calls and its dependencies, with file and line. It is where an agent starts reading; the skill's
  `references/function-analysis.md` has the rest of the workflow. It works on C# and on the facts of
  a language that only the facts file declares.
- **Other tools' findings.** `external.sources` in the config file names saved reports: `sarif` (2.1.0), `eslint`, `ruff` or
  `github-review`. Their diagnostics join the findings, with the source tool, its rule and whether the report still matches
  the source; the baseline and comparison options apply to them too. Nothing is run or fetched.

  ```json
  { "external": { "severity": "source", "sources": [{ "id": "lint", "format": "eslint", "file": "reports/eslint.json" }] } }
  ```

  `file` is relative to `<repo-root>`. Without `"severity": "source"` a report's errors count as warnings. `pathMappings`
  (`[{ "from": "/ci/work/repo", "to": "." }]`) maps another machine's paths. For a dependency checker's SARIF report,
  `"relatedLocations": "reference"` counts a finding only where its primary location is, and
  `"categories": { "architecture/boundary": ["<rule id>"] }` shows its findings under Architecture.
- **Not yet.** Duplicate-code detection (PORT-045), upstream's eight language extractors,
  a question over two checkouts (`task --base-root`, PORT-047) and drift review (PORT-039). Each refuses with a diagnostic or a line naming its card.

The deviations are in [`docs/deviations.md`](docs/deviations.md#code-analysis-port-040).

## MCP server and skill

`src/Archify.Net.Mcp` is the `archify-mcp` stdio MCP server (`ModelContextProtocol` 2.2.0). It dispatches its tools in-process through `Archify.Net.Cli`.

A client needs neither the skill nor a way to write files: `archify_get_template` returns a valid starting document for each of the
ten diagram types, and `archify_validate`, `archify_render` and `archify_finalize` take the document itself in `diagram` (JSON) or
`markdown` (an explainer) as well as a path in `input`. Exactly one of the three.

Pack and install both dotnet tools (and the Chromium headless shell for `archify_finalize`):

```
dotnet pack src/Archify.Net.Cli -o nupkg
dotnet pack src/Archify.Net.Mcp -o nupkg
dotnet tool update --global Archify.Net.Cli --add-source nupkg
dotnet tool update --global Archify.Net.Mcp --add-source nupkg
archify install-browser
```

`archify-mcp --version` prints the installed version (see [Versions and releases](#versions-and-releases)).

Register the server with Claude Code (`--` before the command is required; `--transport stdio` may be written before the name since `stdio` is the default):

```bash
claude mcp add archify -- archify-mcp
```

The default scope is `local`; pass `--scope user` to register the server for all of the user's projects.

For MCP clients that use a `mcpServers` JSON configuration:

```json
{
  "mcpServers": {
    "archify": {
      "command": "archify-mcp",
      "args": []
    }
  }
}
```

Tools exposed by `archify-mcp`:

| Tool | Parameters | Description |
|---|---|---|
| `archify_guide` | `query?`, `lang?` (`"en"` \| `"zh"`) | Recommend a diagram type and scenario recipe for a plain-language scenario or question, or list all scenario recipes when `query` is omitted. |
| `archify_get_template` | `type`, `detail?` (`"minimal"` \| `"full"`) | Return a valid starting document for a diagram type, with text length budgets, tips and the next calls; `"full"` adds the JSON schema. Not for `explainer`. |
| `archify_validate` | `type`, `input?`, `diagram?`, `markdown?`, `layoutJson?`, `withLayout?`, `quality?`, `repoRoot?`, `writing?`, `cwd?` | Validate a JSON specification against schema, layout and composition rules, or emit the resolved layout geometry report (`--layout-json`) when `layoutJson` is `true`; `withLayout` adds that report to a passing receipt (`--with-layout`). |
| `archify_render` | `type`, `input?`, `diagram?`, `markdown?`, `output?`, `quality?`, `repoRoot?`, `cwd?` | Render a JSON specification directly to a standalone HTML file and return the resolved output HTML path written by the CLI. |
| `archify_finalize` | `type`, `output`, `input?`, `diagram?`, `markdown?`, `receipt?`, `outDir?`, `quality?`, `repoRoot?`, `candidateSha256?`, `writing?`, `browserCheck?`, `cwd?` | Run `validate`, `deliver`, strict `check` and headless Chromium `browser-check`, returning the compact JSON finalize receipt. For an `explainer`, the browser check runs only when `browserCheck` is `true`. |
| `archify_patch` | `artifact`, `panelId`, `replacement`, `output`, `quality?`, `repoRoot?`, `writing?`, `cwd?` | Replace one panel of a delivered explainer page with a Markdown panel of the same stable id, and return the JSON patch receipt. The page does not carry its draft: keep the draft file beside the page or in the folder it was rendered from. |

CLI exit code `0` maps to `IsError = false`; exit codes `1` and `2` map to `IsError = true` with the full JSON receipt or diagnostic text in the tool result content.

For someone without the .NET SDK or the source, `powershell -ExecutionPolicy Bypass -File tools\pack-handover.ps1` builds
`dist\archify-net-win-x64.zip`: the MCP server, the CLI and the skill as self-contained win-x64 binaries, with a `README.txt` of
cmd-only, non-admin steps for Claude Code and Claude Desktop.

To install the self-contained agent skill (`SKILL.md`, `references/`, `schemas/`, `examples/`), copy `skill/archify/` into `~/.claude/skills/archify` (or `<repo>/.claude/skills/archify`).

## Build and test

From the repo root:

```
dotnet test
```

Tests in category `Browser` need Chromium (`archify install-browser`) and take about 2.5 minutes. `dotnet test --filter
Category!=Browser` skips them. A test that needs git or Chromium fails loudly, naming the fix, when it is missing. The real-browser
references were minted with Chromium headless shell 1243 on Windows fonts. The real-filesystem tests need Windows Developer Mode
(file symlinks) and 8.3 short names enabled on `%TEMP%`.

The parity suite reads the goldens and fixtures committed under `tests/` and `upstream/`. It needs no network and no Node.
Warnings are errors (`Directory.Build.props`). The time-zone tests assume Windows with ICU (Windows 10 1903 or later);
a few facts fail elsewhere by design (see the time-zone deviations in [`docs/deviations.md`](docs/deviations.md)).

## Versions and releases

Archify.Net has its own [semantic version](https://semver.org), and upstream's version is its build metadata: `1.2.0+archify.3.3.5`
is Archify.Net 1.2.0, a port of archify 3.3.5. Both are set in `Directory.Build.props`; the build appends the commit. Metadata does not
count when versions are compared, so every release needs a new `X.Y.Z`:

| Raise | When |
|---|---|
| Major | Existing diagram files, CLI options or MCP tool parameters stop working |
| Minor | A new tool, command or diagram type, or a re-pin to a newer upstream |
| Patch | Fixes only |

The version goes up at a release, not with every change:

1. Raise `Version` in `Directory.Build.props`, commit and push.
2. Tag that commit and push the tag: `git tag -a vX.Y.Z -m "Archify.Net X.Y.Z"`, `git push origin vX.Y.Z`.
3. Stop every running `archify-mcp` (close the MCP clients), because Windows locks its files.
4. Pack and update both tools, as in [MCP server and skill](#mcp-server-and-skill), and restart the MCP clients.

A re-pin also changes `ArchifyUpstreamVersion` in the same file; a test compares it with `upstream/UPSTREAM.md`.

## How parity is tested

Every expected value in the suite was produced by upstream, never written by hand:

- **Rendered goldens** (`tests/goldens/*-rendered.html`): upstream's own goldens plus goldens minted by running
  upstream on example inputs and on targeted fixture inputs. `ParityTests.Render_is_byte_identical_to_upstream`
  renders each input and compares bytes.
- **Checker reports** (`tests/goldens/checker/*.json`): upstream's checker run over each golden.
  `ArtifactCheckerTests` asserts the port's report equals it.
- **Failure receipts** (`tests/fixtures/diagrams/*.expected.json`): upstream's diagnostics for inputs that fail a
  renderer's own checks, one per diagnostic code. The receipt theories compare code order, message, severity,
  subject, evidence and supported fixes.
- **Layout reports**: upstream's `--layout-json` per golden input for class, tree, timeline and waterfall.
- **Workflow compiler receipts** (`tests/fixtures/workflow/*.receipt.json`): upstream's `--layout-json` for workflow inputs.
  Failure receipts also compare `suppresses`.
- **Js fixtures** (`tests/fixtures/js/*.json`): V8's answers for the JavaScript semantics the renderers lean on:
  number formatting, sorting, grapheme segmentation, text wrapping, `Date` parsing and time-zone conversion, plus the
  phase-3 helpers (word-breaks, label-capacity, joint-label-routing, workflow-model).
  The `Js` layer in `src/Archify.Net.Core/Js` reproduces them, and `JsTests`, `JsTextTests` and `JsTimeTests` pin it.
- **Schema battery**: the JSON Schemas in `upstream/schemas` are embedded and enforced by a port of the ajv subset
  upstream uses; `ValidationTests` checks the error set against ajv's.
- **Code Analysis replays** (`tests/fixtures/code-analysis`): 149 cases of upstream's `code-analysis check`, `prepare`, `task` and
  `verify-change` (439 command runs and 108 requests to the live page: rules, review and baseline states, diagrams, imported tool reports, pages, tasks, questions, errors, the `--out` lock, help). `CodeAnalysisReplayTests` runs each
  through the port with the case's captured facts and compares exit code, stdout, stderr and every written file.
  `CodeAnalysisServeTests` does the same with the requests to upstream's `start` server (group `serve`). Stage
  tests compare the module graph, findings, review and overview documents on their own.

## Repository layout

```
src/Archify.Net.Core/        the library
  Archify.cs                 ArchifyNet facade, renderer dispatch
  Shared/                    loader, validation gates, diagnostics, geometry, routing, brand marks, i18n, template writer, checker
  Js/                        V8-compatible number, string, sort, text segmentation and time helpers
  <Type>/                    one renderer per diagram type
  Erd/                       the erd renderer; Grid.cs, the banded grid, is shared with class
  Evidence/                  repository evidence verifier, remote URL parser, git runner
  Pele/                      the Pele 1.3.0 chart port (six chart types)
  Explainer/                 the explainer type: parser, validator, preparation, renderer, checker, panel patch, and the chart entry points
src/Archify.Net.CodeAnalysis/ Code Analysis: config, module graph, rules, review and baseline, overview, diagram alignment, check, prepare, the page and the C# extractor
src/Archify.Net.Cli/         the archify dotnet tool: dispatch, commands, delivery (lock, journal, sidecars), browser gates, finalize
src/Archify.Net.Mcp/         the archify-mcp stdio MCP server (archify_guide, archify_get_template, archify_validate, archify_render, archify_finalize, archify_patch)
skill/archify/               self-contained agent skill package (SKILL.md, references/, schemas/, examples/)
tests/Archify.Net.Core.Tests xUnit suite
tests/Archify.Net.Cli.Tests  xUnit suite for the CLI (fixtures in tests/fixtures/cli)
tests/Archify.Net.Mcp.Tests  xUnit suite for the MCP server and skill package
tests/goldens/               upstream-rendered HTML and checker reports
tests/fixtures/              diagram inputs, receipts, layout reports, Js fixtures, checker probes
showcase/explainer/         four explainer drafts and their rendered pages (GitHub Pages)
upstream/                    verbatim copy of the upstream skill package files the port embeds or tests against
                             (schemas, locales, viewer, template, brand marks, references, examples)
tools/capture-fixtures.mjs   dev-time fixture minting from upstream (Node)
tools/capture-cli-fixtures.mjs  dev-time CLI fixture minting: runs upstream's bin/archify.mjs, records args, exit, stdout, stderr
tools/capture-code-analysis-fixtures.mjs  dev-time Code Analysis minting: copies upstream's config and schemas, records each case's facts and runs
tools/chart-seeds/           chart seed inputs and fuzz settings for the capture (see its README)
tools/explainer-seeds/       explainer seed inputs for the capture (see its README)
tools/pele-internals/        a bundle of Pele 1.3.0 internals the capture calls
tools/v8-math/               V8 math fixture generator (sin, cos, acos, atan2, log10, pow)
docs/status.md               per-phase parity results
docs/deviations.md           known deviations from upstream
docs/superpowers/            design spec, phase plans, rulings and plan reviews
```

`upstream/UPSTREAM.md` records the pinned commit and how the copy was taken. The library embeds the schemas,
locales, HTML template and brand-mark catalog from `upstream/` as resources, so the built DLL is self-contained.

## Updating fixtures from upstream

`tools/capture-fixtures.mjs` is a dev-time tool that mints the goldens, receipts, layout reports and Js fixtures
from upstream. Fixtures are minted on Windows with Node 24.12.0 and an upstream repo checkout at `C:\projects\archify` on tag `v3.3.5` (`9045d283`). It reads
the skill package root inside it, `C:\projects\archify\archify`. It is deterministic: a re-run on the pinned commit
rewrites every file byte-identically. CI never runs it; the test suite only reads what it committed.

To add a parity case, add the input mutation to the script, run it from the repo root with `node
tools/capture-fixtures.mjs`, and add the matching row to `ParityTests`.

Code Analysis has its own capture, `node tools/capture-code-analysis-fixtures.mjs`: it copies upstream's
`modules/code-analysis` config and schemas into `upstream/modules/code-analysis/` (applying
`tools/code-analysis-schema-patch.json`) and rewrites `tests/fixtures/code-analysis/`. `CodeAnalysisReplayTests` picks up a
new case in an existing group (`run`, `rules`, `review`, `diagram`, `errors`, `output`, `help`, `external`, `prepare`, `task`, `question`, `change`, `serve`) without a code change.

## Design documents

- Design spec: `docs/superpowers/specs/2026-10-13-archify-csharp-port-design.md`, with its review next to it.
- Phase 1 plan: `docs/superpowers/plans/2026-10-13-phase1-foundation-architecture.md`, plus its review and the
  phase-1 rulings (`2026-10-13-phase1-rulings.md`).
- Phase 2 plan: `docs/superpowers/plans/2026-10-14-phase2-renderers.md`, plus its review.
- Phase 3 plan: `docs/superpowers/plans/2026-10-14-phase3-workflow-dataflow.md`.
- Phase 4 plan: `docs/superpowers/plans/2026-10-15-phase4-erd-evidence.md`.
- Phase 5 plan: `docs/superpowers/plans/2026-10-15-phase5-cli.md`.
- Phase 6 plan: `docs/superpowers/plans/2026-10-15-phase6-mcp.md`.
- PORT-007 plan (re-pin to 3.2.0): `docs/superpowers/plans/2026-10-22-port007-upstream-320.md`.
- PORT-008 research and plan (Pele charts): `docs/superpowers/specs/2026-10-23-port008-pele-research.md` and `docs/superpowers/plans/2026-10-23-port008-pele-charts.md`.
- PORT-009 plan (explainer): `docs/superpowers/plans/2026-10-24-port009-explainer.md`.
- TRANS-001 plan (English explainer showcase): `docs/superpowers/plans/2026-10-25-trans001-showcase-english.md`.
- Re-pin to 3.3.5: the chain plan `docs/superpowers/plans/2026-12-14-port014-upstream-335.md` (C1 to C15, each with its own plan
  in the same folder); reviews per card in `docs/reviews/`.
- Code Analysis: the chain plan `docs/superpowers/plans/2026-12-17-port017-code-analysis.md` (C1 to C4 each have their own
  plan in the same folder).
- `SESSION_HANDOFF.md`: current state, carried items and the next step.

## Known deviations from upstream

See [`docs/deviations.md`](docs/deviations.md) for the list of library, renderer, repository-evidence, CLI, chart, explainer and Code Analysis deviations from upstream.

## Credits and license

Archify is by tt-a1i, building on work by Cocoon AI. It is Apache-2.0-licensed since v3.3.x (MIT before that). The files
under `upstream/` are copied from it unchanged, with its `LICENSE`, `NOTICE`, `LICENSE-MIT` and
`THIRD_PARTY_NOTICES.md`.

Archify.Net is a modified C# translation of Archify and is Apache-2.0-licensed as well: see [`LICENSE`](LICENSE) and
[`NOTICE`](NOTICE), which carries Archify's notice alongside the port's. Versions that follow Archify v3.2.0 or earlier
were published under MIT; that notice is kept in [`LICENSE-MIT`](LICENSE-MIT). The chart port is derived from Pele
(MIT, © 2026 kepano); its notice, the V8/fdlibm notice and Archify's own third-party notices are in
[`THIRD_PARTY_NOTICES.md`](THIRD_PARTY_NOTICES.md).

Every rendered page carries Archify.Net's four licence and notice files (which include Archify's notices) in a
`<script id="archify-software-notices">` block, as upstream's pages carry Archify's: a page embeds Archify's viewer.
