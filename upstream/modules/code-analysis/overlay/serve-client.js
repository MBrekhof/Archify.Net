function client(token, messages, makeTranslator, standalone, entryCss) {
  var tr = makeTranslator(messages);
  var toolbar = document.querySelector('.toolbar');
  if (!toolbar) return;
  document.getElementById('code-analysis-info')?.remove();
  document.getElementById('code-analysis-dialog')?.remove();
  var button = document.createElement('button');
  button.id = 'code-analysis-start'; button.type = 'button'; button.className = 'analysis-entry';
  button.title = tr("Analyze the repository and show the result on this diagram");
  // Icon + label in its own capsule before Export (overlay/client/entry.css).
  if (!document.getElementById('code-analysis-entry-style')) {
    var entryStyle = document.createElement('style'); entryStyle.id = 'code-analysis-entry-style'; entryStyle.textContent = entryCss;
    document.head.appendChild(entryStyle);
  }
  var entryLabel = document.createElement('span');
  var setLabel = function (text) { entryLabel.textContent = text; };
  button.innerHTML = '<span class="analysis-entry-icon" aria-hidden="true"></span>'; button.appendChild(entryLabel);
  setLabel(tr("Code Analysis"));
  toolbar.insertBefore(button, toolbar.querySelector('.export-wrap'));
  var note = document.createElement('div');
  note.id = 'code-analysis-note'; note.setAttribute('role', 'status');
  note.style.cssText = 'position:fixed;z-index:59;width:max-content;max-width:min(420px,calc(100vw - 16px));box-sizing:border-box;overflow-wrap:anywhere;padding:8px 12px;border-radius:8px;background:var(--panel,#0f172a);color:var(--text-muted,#94a3b8);border:1px solid var(--panel-border,#1e293b);font:12px ui-monospace,Menlo,Consolas,monospace;display:none';
  document.body.appendChild(note);
  button.setAttribute('aria-describedby', note.id);
  var positionNote = function () {
    if (note.style.display === 'none' || !button.isConnected) return;
    var bounds = button.getBoundingClientRect();
    note.style.top = (bounds.bottom + 8) + 'px';
    note.style.left = Math.max(8, Math.min(bounds.right - note.offsetWidth, window.innerWidth - note.offsetWidth - 8)) + 'px';
  };
  // The Viewer can move the toolbar after a resize (its layout settles over a few
  // frames, and a move without a size change fires no ResizeObserver). While the
  // note is shown, follow the button for a short while after any trigger and stop
  // once its position has been stable for 30 frames.
  var followFrame = 0, lastRight = null, lastBottom = null, stableFrames = 0;
  var follow = function () {
    followFrame = 0;
    if (note.style.display === 'none' || !button.isConnected) return;
    var bounds = button.getBoundingClientRect();
    if (bounds.right !== lastRight || bounds.bottom !== lastBottom) { lastRight = bounds.right; lastBottom = bounds.bottom; stableFrames = 0; positionNote(); }
    else stableFrames += 1;
    if (stableFrames < 30) followFrame = requestAnimationFrame(follow);
  };
  var reposition = function () {
    positionNote();
    stableFrames = 0;
    if (!followFrame && typeof requestAnimationFrame === 'function') followFrame = requestAnimationFrame(follow);
  };
  window.addEventListener('resize', reposition);
  window.addEventListener('scroll', reposition, true);
  toolbar.addEventListener('transitionend', reposition);
  var toolbarObserver = typeof ResizeObserver === 'function' ? new ResizeObserver(reposition) : null;
  if (toolbarObserver) toolbarObserver.observe(toolbar);
  var say = function (text) { note.textContent = text; note.style.display = text ? 'block' : 'none'; reposition(); };
  window.__archifyReadCapturedSource = async function (id, canRetry) {
    var delays = [200, 500, 1000, 2000];
    for (var attempt = 0; ; attempt++) {
      var response = await fetch('/source/' + id, { method: 'POST', headers: { 'X-Analysis-Token': token } });
      if (response.ok) return response.json();
      if (response.status !== 409 || attempt === delays.length || !canRetry()) break;
      await new Promise(function (resolve) { setTimeout(resolve, delays[attempt]); });
      if (!canRetry()) break;
    }
    throw new Error('Captured source unavailable');
  };
  window.__archifyBuildTask = async function (id, expected) {
    var input = { ids: [id] };
    if (expected !== undefined) input.expected = { [id]: expected };
    var response = await fetch('/task', { method: 'POST', headers: { 'X-Analysis-Token': token, 'Content-Type': 'application/json' }, body: JSON.stringify(input) });
    var body = await response.json();
    if (!response.ok) {
      var error = new Error(body.error || (body.diagnostics || []).map(function (d) { return d.message; }).join(' ') || tr("Task request failed"));
      error.status = response.status;
      throw error;
    }
    return body;
  };
  window.__archifySaveReview = async function (decision) {
    var response = await fetch('/review', { method: 'POST', headers: { 'X-Analysis-Token': token, 'Content-Type': 'application/json' }, body: JSON.stringify(decision) });
    var body = await response.json();
    if (!response.ok) {
      var error = new Error(body.error || tr("Review decision could not be saved"));
      error.status = response.status;
      throw error;
    }
    return body;
  };
  // Re-analysis: the server runs a new analysis; the page then reloads and opens it,
  // which re-mounts the layer cleanly instead of patching a live one.
  window.__archifyReanalyze = async function (reading) {
    var response = await fetch('/analyze', { method: 'POST', headers: { 'X-Analysis-Token': token, 'X-Analysis-Refresh': '1' } });
    if (!response.ok) {
      var body = {};
      try { body = await response.json(); } catch (e) { /* not JSON */ }
      throw new Error(body.error || tr("analysis failed"));
    }
    history.replaceState({ analysisRefresh: { token: token, reading: reading } }, '', location.pathname);
    location.reload();
  };
  button.addEventListener('click', async function () {
    button.disabled = true; button.setAttribute('aria-busy', 'true'); setLabel(tr("Analyzing…")); say(tr("Reading the repository — imports, modules, rules."));
    try {
      var response = await fetch('/analyze', { method: 'POST', headers: { 'X-Analysis-Token': token } });
      if (!response.ok) {
        var body = await response.json();
        if (response.status === 409 && body.diagnostics?.[0]?.code === 'analysis/architecture-changed') {
          button.disabled = true; button.removeAttribute('aria-busy'); setLabel(tr("Code Analysis"));
          say(tr("Architecture has changed. Please regenerate the diagram."));
          return;
        }
        throw new Error(body.error || tr("analysis failed"));
      }
      var parsed = new DOMParser().parseFromString(await response.text(), 'text/html');
      var required = ['bauify-analysis', 'bauify-style', 'bauify-script'];
      for (var i = 0; i < required.length; i++) if (!parsed.getElementById(required[i])) throw new Error(tr("analysis result is incomplete"));
      // In document order; the Atlas parts are present only when raw facts were available,
      // the Atlas 3D parts only below a diagram. three.js arrives as inert text/plain.
      var ids = ['bauify-analysis', 'bauify-atlas-data', 'bauify-style', 'bauify-script', 'bauify-atlas3d-data', 'bauify-three', 'bauify-atlas-style', 'bauify-atlas-script', 'bauify-atlas3d-style', 'bauify-atlas3d-script'].filter(function (id) { return parsed.getElementById(id); });
      // Hand over to the layer: it adds its own toggle to the toolbar, so this button retires.
      button.remove(); say('');
      window.removeEventListener('resize', reposition);
      window.removeEventListener('scroll', reposition, true);
      toolbar.removeEventListener('transitionend', reposition);
      if (followFrame) cancelAnimationFrame(followFrame);
      if (toolbarObserver) toolbarObserver.disconnect();
      for (var j = 0; j < ids.length; j++) {
        var original = parsed.getElementById(ids[j]), element = document.createElement(original.tagName);
        element.id = ids[j]; if (original.getAttribute('type')) element.type = original.getAttribute('type');
        element.textContent = original.textContent; document.body.appendChild(element);
      }
      var toggle = document.getElementById('btn-bauify');
      if (toggle && document.documentElement.getAttribute('data-bauify') !== 'on') toggle.click();
      var params = new URLSearchParams(location.search), selectedFinding = params.get('finding');
      if (selectedFinding && window.__archifyShowFinding) window.__archifyShowFinding(selectedFinding, params.get('from') === 'findings' ? 'findings' : 'summary');
      if (refreshReading) window.__archifyRestoreReading?.(refreshReading);
      if (location.search || refreshReading) history.replaceState(null, '', location.pathname);
    } catch (error) {
      button.disabled = false; button.removeAttribute('aria-busy'); setLabel(tr("Code Analysis"));
      say(tr("Analysis failed: ") + error.message + tr(" — click Code Analysis to retry."));
    }
  });
  var savedRefresh = history.state?.analysisRefresh;
  var refreshReading = savedRefresh?.token === token && savedRefresh.reading;
  if (standalone || refreshReading || new URLSearchParams(location.search).get('analysis') === 'open') button.click();
}