// the header orb of the real page: does it ask for its sounds when it opens and when it closes? It leaves the pill open at the end, for a picture.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  const res = [];
  const flush = () => { rep.textContent = res.join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 6).join(' | '); };
  (async function () {
    await sleep(2500);
    const H = window.__H;
    if (!H) { res.push('NO HARNESS SEAM'); flush(); return; }
    H.S.sounds = 'all'; H.S.sound = true;
    H.openChat('dm:Chief'); await sleep(500);
    const chief = H.S.byName['Chief'];
    const snap = () => window.__audio.osc + '+' + window.__audio.noise;
    res.push('start: sounds=' + H.S.sounds + ' audio nodes ' + snap());
    chief.status = 'idle'; H.S.headHold = {}; H.renderChatHead(); await sleep(600);
    const a0 = window.__audio.osc;
    chief.status = 'working'; chief.activity = 'Thinking…'; H.renderChatHead(); await sleep(600);
    res.push('open: +' + (window.__audio.osc - a0) + ' tones, nodes ' + snap() + ', ctx states ' + JSON.stringify(window.__audio.states.slice(0, 3)));
    const a1 = window.__audio.osc;
    chief.status = 'idle'; H.renderChatHead(); await sleep(3600); H.renderChatHead(); await sleep(600);
    res.push('close (after the 2.6 s hold): +' + (window.__audio.osc - a1) + ' tones, nodes ' + snap());
    chief.status = 'working'; chief.activity = 'Thinking…'; H.renderChatHead(); await sleep(400);
    const a2 = window.__audio.osc;
    chief.activity = 'Reading app.js'; H.renderChatHead(); await sleep(300);
    chief.activity = 'Editing features.css'; H.renderChatHead(); await sleep(300);
    res.push('while it stays open and the step changes twice: +' + (window.__audio.osc - a2) + ' tones');
    res.push('DONE'); flush();
  })();
})();
