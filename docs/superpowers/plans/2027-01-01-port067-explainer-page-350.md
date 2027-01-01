# PORT-067 (C18): the explainer page, its checker, `patch` and the browser gate at v3.5.0

Card: PORT-067 (CARD-3810). Chain plan: `2026-12-31-port049-upstream-350.md`, decisions 1 to 9. Branch `repin-350`, after PORT-066.

**Goal:** the page, the checker, `patch explainer` and the explainer browser gate give what upstream v3.5.0 gives. This turns the last red groups
of `ExplainerParityTests` green (cases, check, pages, patch, showcase), and the explainer rows of the command line.

## What changes

| # | Upstream (`archify/explainer/`) | Port | What |
|---|---|---|---|
| 1 | `page-bundle.mjs` | `ExplainerBundle.cs` | `explainerLocaleKey`; `messages` in the reader words; words for zh-TW; the export list with `[data-follow-up-ui]`; the reader as a core script and five chunks |
| 2 | `render.mjs`, page | `ExplainerRender.cs` | texts per language (`pick`), zh-TW facts, ask buttons, follow-up list, dialogs, walk bar, source card, image definitions, generator line, image style, colophon with archify.si |
| 3 | `render.mjs`, links | `ExplainerRender.cs` | a step whose text holds a link keeps its sentence and gets the diagram link beside it; local links in the source list |
| 4 | `render.mjs`, `portableBundle` | `ExplainerRender.PortableBundle` | no draft text, map, path or diagnostics; plotted series in place of a data file; cited lines in place of a whole file; paths into the home folder of another user become null |
| 5 | `render.mjs`, `scopeNativeCss` | `ExplainerRender.ScopeNativeCss` | comments go first, then style tags; a `</style` that is left is escaped |
| 6 | `revision.mjs` | `ExplainerBundle.Revision` | the hash of the draft comes from `source.sha256`; the page computes its revision from the trimmed bundle |
| 7 | `check.mjs` | `ExplainerCheck.cs` | words per language key, `messages` required when the reader uses them; a trimmed page compares the two draft hashes |
| 8 | `patch.mjs` | `ExplainerPatch.cs` | the draft is read from a file beside the page, or in the base folder, when its hash matches |
| 9 | `browser-check.mjs` | `ExplainerBrowser.cs` | Tab walk until all controls are reached, the document ends or a full cycle brings nothing new |
| 10 | files of the package | `.csproj`, `Doctor.cs` | `image.css` and the five chunks are embedded and counted |

The rest of the `check.mjs` diff moves code to `shared/diagram-markup.mjs`. `features` of `renderExplainer` is not reachable from the command line
and is not ported: both parts are always on.

## Points to get right

- **Order of the chunks:** export, viewer, walks, follow-ups, sources. `viewer` with a diagram; `walks` with a diagram and a workflow, a sequence
  or a step that points into a diagram (`target`, or a node or route link in `text` or `detail`); `sources` with a citation or a diagram with
  `nodeSources` or `nodeBlocks`. Every source of the document counts as cited by then.
- **Three digests.** The prepared bundle keeps its own. The page is signed after the draft is taken out, and signed again after the paths are made
  relative. The revision is computed from the page, so it uses the trimmed dependencies.
- **Key order** of the page bundle: `draftOmitted` comes last, before the new `digest` keeps its place. `baseDir`, `preparedDiagrams` and
  `dependencies` keep theirs. A dependency gets `series` after its own keys.
- **`local`** now resolves a relative value against the folder first. A Git path (`src/router.js`) goes through it too.
- **Home rule:** only for a path that climbs (`..`). `homePrefix` reads `/Users/x`, `/home/x` and `C:/Users/x`, in any case. On Windows the
  comparison ignores case. The folder of the page inside that home keeps the path.
- **`scopeNativeCss`:** `<\/?style(?=[\s/>])[^>]*>` also takes `</style >`. The escape is `\3c ` with a space.
- **`explainerLocaleKey`** trims and lower-cases: `zh-TW`, `zh-Hant`, `zh-HK`, `zh-MO` and `zh-Hant-…` give zh-TW; other `zh…` gives zh.
  Before, the test was case-sensitive.
- **Recovery in `patch`:** names first (document id, then page name, each with `.archify.md`, `.archify.json`, `.md`, `.json`), then every other draft
  file in the folder; first the folder of the page, then the base folder. A link is not read, nor a file over 16 MiB. The error lists the names
  in the order searched. `readdir` order on Windows is by name.
- **The checker** still accepts old pages with the draft in them and without `messages`.

## Decisions

1. **Forward slashes (decided in PORT-066):** on Windows upstream writes `src\router.js` in the page, also for Git paths. The port writes `/`. The edit
   goes into `tools/explainer-seeds/fixes.mjs`, so the fixtures hold the corrected page; a row in `docs/deviations.md`; card UPSTREAM-027.
2. **Security, each with a test that fails first:** style text that closes `<style>` in a page; the home rule; no draft text, unplotted column or uncited
   line of a source in the page.
3. **A page made from inline `markdown` over MCP has no draft file,** so `archify_patch` cannot change it later. Upstream has no inline input. The
   port writes no extra file; the descriptions of `archify_render`, `archify_finalize` and `archify_patch` say to save the draft beside the page.
   The error of `patch` names the files it looked for.
4. `generator` names the upstream version, as the native pages do (version number: PORT-070).

## Steps

- [x] 1. Plan round (Gemini).
- [x] 2. Bundle, words, chunks, revision, checker.
- [x] 3. Page, `PortableBundle`, `ScopeNativeCss`, `patch`, with the security tests first.
- [x] 4. Browser gate; the Browser classes of the explainer; the page looked at in two themes. UPSTREAM-021 (CARD-3645) and CARD-3649.
- [x] 5. Random drafts compared with Node; a few seeds; fixtures twice, core and command line.
- [x] 6. Full suite, implementation round (Gemini), commit, push.
