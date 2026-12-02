// The fixed oracle's source edits (PORT-009 Decisions 2 and 3), shared by tools/explainer-seeds/run.mjs and
// tools/capture-cli-fixtures.mjs so the two copies cannot drift. File paths are relative to the skill root; each `from`
// must occur exactly once in upstream.
export const FIXES = {
  // Decision 3: a page without @meta locale is English.
  'explainer/render.mjs': [["const locale = document.meta.locale || 'zh-CN';", "const locale = document.meta.locale || 'en';"]],
  // Decision 2: a shorthand workflow's branch lanes are "Branch N" unless the page's locale starts with zh.
  'explainer/diagrams.mjs': [
    ["export function compileExplainerDiagram(diagramType, rows, { title, id, line = 1, quality = 'showcase' } = {}) {",
      "export function compileExplainerDiagram(diagramType, rows, { title, id, line = 1, quality = 'showcase', locale } = {}) {"],
    ['row ? `分支 ${row}` : spec.meta.title', "row ? (String(locale || 'en').startsWith('zh') ? `分支 ${row}` : `Branch ${row}`) : spec.meta.title"],
  ],
  'explainer/parse.mjs': [[',line:at+1,quality:document.meta.quality_profile});', ',line:at+1,quality:document.meta.quality_profile,locale:document.meta.locale});']],
};
