# MCP-002: `archify_get_template` and inline diagrams

Card 3747. Asked by Martin, 2026-12-27. Branch `mcp-002`.

**Goal.** An MCP client that has only `archify-mcp`, without the Archify skill and without a file-writing tool, can make a valid
diagram.

**Not a re-pin.** The port stays on v3.3.5. Upstream's MCP server is unreleased (`dev`), and its template tool wraps
`guide --draft`, which first appears in v3.4.0. Both features are the port's own and live in `src/Archify.Net.Mcp`; the CLI does
not change.

## 1. `archify_get_template(type, detail = "minimal")`

New file `src/Archify.Net.Mcp/Templates.cs`: one table, a row per native type (ten), and a method that builds the reply.

- **template**: the embedded v3.3.5 example of that type (`Resources.Example`), adjusted in code to follow upstream's
  `authoring-defaults.md`, which says that an example's optional presentation fields are not defaults:
  - every type: drop `meta.animation`, `meta.visual_preset`, `meta.subtitle`, `meta.viewBox`, `meta.column_fit`; set
    `meta.output` to `<type>.html` (some examples say `examples/...`, which would make a folder in the user's directory);
  - architecture: `layout: {"mode": "auto"}`, no `pos`, `size`, `fromSide`, `toSide`, `labelDy`;
  - workflow: no node `width`.
- **textBudgets**: per type, the longest text for a node's label, sublabel, tag and a relationship's label that is safe when
  every node uses it. In text units: one per ASCII character, two per CJK character. Fixed numbers in the table, held by a test
  (section 4), not computed: the limits come from different rules per renderer.
- **tips**: one to three sentences per type, from `authoring-defaults.md`, without links to files the client does not have.
- **next**: the validate and finalize calls, by tool name and arguments.
- `detail: "full"` adds `schema` (the type's schema) and `commonSchema` (`common.schema.json`, which it refers to).
- An unknown type or detail is an error result with a diagnostic that lists the allowed values. `explainer` gets its own message:
  it is written as Markdown and has no template.

## 2. Inline input

`archify_validate`, `archify_render` and `archify_finalize` get `diagram` (a JSON object) and `markdown` (a string, explainer
only) beside `input`, which becomes optional. Exactly one of the three; blank `input` or `markdown` counts as absent, as every
other optional string in this server does. Otherwise an error result `input/source`, in the shape of the existing
`input/cwd-invalid`.

- The server writes the text to `<temp>/archify-mcp-<guid>/input.json` or `input.md`, runs the same CLI command on that file and
  deletes the directory afterwards, also after a failure. A failed delete never changes the result.
- `diagram` is a `JsonObject` parameter: the SDK then declares `"type": ["object","null"]`, so a client sends an object, not text
  (measured; a `JsonElement` parameter gets no type).
- `archify_finalize` takes `output` before `input` in the C# signature, because `input` is optional now. MCP arguments go by name,
  so no client sees that.
- In the reply, the temporary path is replaced by `(inline)`: a client must not try to repair a deleted file. The receipts that
  finalize writes beside the page keep the temporary path. Relative paths (`output`, `repoRoot`) still resolve against `cwd`.
- An explainer that embeds local files (`@image`, a diagram `source`) resolves them beside the draft, so inline Markdown cannot use
  them. The parameter description says so and points at `input`.

## 3. Measured on v3.3.5 (scratch probe, 2026-12-27)

- All ten examples pass showcase validation as they are; so does web-app without its geometry under `layout.mode: auto`.
- A native page is byte-identical whatever its input file is called. An explainer page holds its draft's path, with `input` as well.
- An explainer finalized from a draft that is deleted afterwards can still be patched.

## 4. Tests (`tests/Archify.Net.Mcp.Tests`)

- For all ten types: the template, sent back as `diagram`, passes `archify_validate` at showcase.
- For all ten types: the template with every node text and relationship label at its budget passes too.
- `detail: "full"` carries the schemas; unknown type, `explainer` and unknown detail are refused with the allowed values.
- An inline render gives the same bytes as the same JSON from a file.
- Inline finalize: an explainer from `markdown` (no browser), then `archify_patch` on the page; a native type with Chromium
  (Browser category).
- None, two or three sources are refused; `markdown` with a native type is refused.
- After success and after failure no `archify-mcp-*` directory of the call is left, and the reply does not name it.
- The tool list has six tools; `input` is not required in the three schemas, `output` still is in finalize.

## 5. Documents

README (tool table, counts), `docs/deviations.md` (the two additions), `docs/status.md`, `skill/archify/SKILL.md` (the tool list),
`tools/handover/README.txt` (the server works without the skill), server instructions.

## Changes after the review (these override the sections above)

- Section 1: the pinned geometry goes from the nodes and relationships of every type, by one list (`pos`, `size`, `width`, sides, routes,
  `via`, label positions), not only for architecture and workflow. `next` also names the `full` call.
- Section 1: tips for erd, timeline and waterfall come from the skill and the schemas; shared tips cover `meta.output` and the language.
- Section 2: the temporary path is matched by its folder name, in every spelling, and in the reply of every tool, `archify_patch`
  included. The `--ir` argument of `codeAnalysisOffer` goes too. `diagram` is written compactly, so that finalize never repairs the
  temporary file.
- Section 2: `diagram` is a `JsonNode` parameter whose schema is declared an object in `ArchifyMcpServer`. JSON sent as text is parsed;
  anything that is not an object is refused as `input/diagram-json`.
- Section 4: all ten templates run through the Chromium gate, and the budgets are tested with Chinese text as well.

## Not in this card

Code Analysis, compare and export tools; an explainer template; MCP-001 (`archify_render` returns no path for an explainer).
