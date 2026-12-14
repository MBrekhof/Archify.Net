function showcaseReadingContract() {
  const payload = document.getElementById('archify-explainer-prepared');
  const bundle = JSON.parse(payload?.textContent || 'null');
  const showcase = (bundle?.quality || bundle?.document?.meta?.quality_profile) === 'showcase';
  if (!showcase) return { showcase };
  const visible = element => {
    const style = getComputedStyle(element);
    const { width, height } = element.getBoundingClientRect();
    return style.display !== 'none' && style.visibility !== 'hidden' && Number(style.opacity) !== 0 && width > 0 && height > 0;
  };
  const blocks = [...document.querySelectorAll('[data-block-type]')].filter(visible);
  const invalidPreviews = blocks.filter(block => {
    if (block.dataset.blockType !== 'diagram') return false;
    const previews = block.querySelectorAll('.diagram-preview > svg');
    if (previews.length !== 1) return true;
    for (let element = previews[0]; element && element !== block; element = element.parentElement) {
      if (!visible(element)) return true;
    }
    return false;
  }).map(block => block.id);
  const invalidFootnotes = [...document.querySelectorAll('.typical-ref')].filter(link => {
    const number = /^\[(\d+)\]$/u.exec(link.textContent.trim())?.[1];
    const id = `explainer-typical-${number}`;
    return !number || link.getAttribute('href') !== `#${id}` || !document.getElementById(id)?.matches('.typical-footnotes li');
  }).map(link => link.closest('[data-block-type], .panel')?.id || 'document');
  return { showcase, blocks: blocks.map(block => [block.id, block.dataset.blockType]), invalidPreviews, invalidFootnotes };
}