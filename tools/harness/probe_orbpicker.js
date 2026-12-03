// Settings > Orb sounds: the four rows, Hear and Use, and that Use saves the style (the real page in headless Chrome, a stub host).
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    H.S.sounds = 'off';
    H.openSettings(); await sleep(600);
    const hear = [...document.querySelectorAll('[data-s="orbhear"]')], use = [...document.querySelectorAll('[data-s="orbuse"]')];
    const lines = ['hear buttons ' + hear.length + ', use buttons ' + use.length, 'styles ' + hear.map(b => b.dataset.style).join(','), 'in use now ' + H.S.orbStyle,
      'title present ' + /Orb sounds/.test(document.body.textContent)];
    const other = use.find(b => b.dataset.style === 'holo');
    if (other) { other.click(); await sleep(700); }
    lines.push('after Use holo: ' + H.S.orbStyle);
    const rows = [...document.querySelectorAll('.set-row')].filter(r => /Holo|Glass|Reactor|Soft/.test(r.textContent)).map(r => r.textContent.replace(/\s+/g, ' ').slice(0, 90));
    lines.push('rows: ' + rows.join(' || '));
    rep.textContent = lines.join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 4).join(' | ');
  })();
})();
