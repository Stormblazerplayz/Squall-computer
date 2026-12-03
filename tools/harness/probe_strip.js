// the strip layouts Nimbus docks Squall into: the page's own strip path (the host's 'strip' event -> applyStrip) measured at the window size it is run with
// (run_probe.py <dir> shot.png 1910 194 = LIGHTNING's strip, 1910 340 = the wide strip, 470 340 = the narrow slot).
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    H.S.sounds = 'off';
    window.__emit({ event: 'strip', on: true });
    await sleep(150);
    document.getAnimations().forEach(a => { try { a.finish(); } catch (e) { } });
    await sleep(700);
    const r = el => { const b = el ? el.getBoundingClientRect() : null; return b ? Math.round(b.left) + ',' + Math.round(b.top) + ' ' + Math.round(b.width) + 'x' + Math.round(b.height) + ' bottom ' + Math.round(b.bottom) : 'none'; };
    const q = s => document.querySelector(s);
    rep.textContent = ['window ' + innerWidth + 'x' + innerHeight + ' body.strip=' + document.body.classList.contains('strip'),
      'chat ' + r(q('#chat')), 'input ' + r(q('#input')), 'composer ' + r(q('#composer')), 'under-row ' + r(q('#composer .under-row')),
      'hint display ' + (q('.under-row .hint') ? getComputedStyle(q('.under-row .hint')).display : 'none'),
      'team ' + r(q('#team')), 'chat-head ' + r(q('#chat-head')), 'center ' + r(q('#center')),
      'scroll ' + document.documentElement.scrollWidth + 'x' + document.documentElement.scrollHeight].join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 4).join(' | ');
  })();
})();
