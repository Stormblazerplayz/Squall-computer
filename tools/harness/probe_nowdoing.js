// "what it is doing now" under the messages: a working bot with a To do item shows its name, the item and its activity (the real page, a stub host)
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const a = H.S.agents[0];
    a.status = 'working'; a.activity = 'Editing app.js';
    H.openChat('dm:' + a.name); await sleep(300); H.renderComposer(); await sleep(300);
    const nd = document.getElementById('now-doing');
    rep.textContent = ['hidden ' + (nd && nd.hidden), 'text [' + (nd ? nd.textContent : 'none') + ']', 'rect ' + (nd ? JSON.stringify(nd.getBoundingClientRect()) : '')].join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 3).join(' | ');
  })();
})();
