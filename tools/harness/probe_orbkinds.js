// A contact sheet of the orb animations: every kind at four moments (the real page's own orbPaint), plus what orbKindFor says for some activity words.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H || !H.orbPaint) { rep.textContent = 'NO SEAM'; return; }
    const kinds = Object.keys(H.ORB_KINDS), times = [0.4, 1.3, 2.2, 3.6];
    const wrap = document.createElement('div');
    wrap.style.cssText = 'position:fixed;left:0;top:0;z-index:99999;background:#070b14;padding:10px;display:grid;grid-template-columns:70px repeat(4,150px);gap:6px;color:#9cf;font:12px sans-serif';
    kinds.forEach(k => {
      const lab = document.createElement('div'); lab.textContent = k; lab.style.cssText = 'align-self:center'; wrap.appendChild(lab);
      times.forEach(t => { const cv = document.createElement('canvas'); cv.width = cv.height = 144; cv.style.cssText = 'width:144px;height:144px;background:radial-gradient(#14213a,#070b14)'; H.orbPaint(cv, t, '150,190,255', k); wrap.appendChild(cv); });
    });
    document.body.appendChild(wrap);
    const words = ['Reading app.js', 'Editing app.js', 'Running a command', 'Searching the web', 'Thinking', 'Compacting the conversation', '', 'Writing a file', 'Grep for orb'];
    rep.textContent = words.map(w => JSON.stringify(w) + ' -> ' + H.orbKindFor(w)).join('\n') + '\nkinds ' + kinds.join(',') + '\nERRS: ' + (window.__errs || []).slice(0, 3).join(' | ');
  })();
})();
