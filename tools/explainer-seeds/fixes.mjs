// The fixed oracle's source edits (PORT-009 Decision 3 and PORT-067 decision 1, at upstream v3.5.0), shared by tools/explainer-seeds/run.mjs and
// tools/capture-cli-fixtures.mjs so the two copies cannot drift. File paths are relative to the skill root; each `from`
// must occur exactly once in upstream.
// Decision 3: a page without @meta locale is English. v3.3.5 fixed archify#1082 for an explicit non-zh locale only (a
// shorthand workflow's branch lanes are "Branch N" there), so Decision 2 needs no edit of its own any more: with the default
// turned to English, the recompile that upstream runs for a non-zh locale runs for a zh locale instead.
// PORT-067 decision 1: a page made on Windows names its files with `/`, as one made elsewhere does (UPSTREAM-027).
export const FIXES = {
  'explainer/render.mjs': [["const locale = document.meta.locale || 'zh-CN';", "const locale = document.meta.locale || 'en';"],
    ["return relative || '.';", "return relative.replaceAll(paths.sep, '/') || '.';"]],
  'explainer/diagrams.mjs': [
    ["panelId, quality = 'showcase', locale = 'zh-CN',", "panelId, quality = 'showcase', locale = 'en',"],
    ["const pageDefaultLocale = document.diagram_type === 'explainer' ? 'zh-CN' : 'en';", "const pageDefaultLocale = 'en';"],
  ],
  'explainer/parse.mjs': [["if(typeof document.meta.locale==='string'&&!document.meta.locale.startsWith('zh')){",
    "if(typeof document.meta.locale==='string'&&document.meta.locale.startsWith('zh')){"]],
};
