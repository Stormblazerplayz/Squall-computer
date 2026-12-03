// the orb's dots, frame by frame: paints one whole cycle (4.8 s) of the real orbPaint onto a contact sheet on a dark pill-coloured ground, so a picture shows every phase
// (the ring turning, the chase, the pull-in, the flash and shock ring, the spring back). 24 frames, each 0.2 s apart; the page shows the sheet in full.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H || !H.orbPaint) { rep.textContent = 'NO SEAM'; return; }
    const N = 24, cols = 8, cell = 120;
    document.body.innerHTML = '';
    document.body.style.cssText = 'margin:0;background:#080a10;';
    const sheet = document.createElement('div');
    sheet.style.cssText = 'display:grid;grid-template-columns:repeat(' + cols + ',' + cell + 'px);gap:2px;padding:6px;background:#05060a;width:' + (cols * (cell + 2) + 12) + 'px;';
    document.body.appendChild(sheet);
    const stats = [];
    for (let i = 0; i < N; i++) {
      const t = i * (H.ORB_CYCLE / N);
      const box = document.createElement('div');
      box.style.cssText = 'position:relative;width:' + cell + 'px;height:' + cell + 'px;background:radial-gradient(circle at 50% 50%,#141826,#0a0c13);border-radius:14px;display:flex;align-items:center;justify-content:center;';
      const cv = document.createElement('canvas'); cv.width = cv.height = 144; cv.style.cssText = 'width:108px;height:108px;';
      box.appendChild(cv);
      const lab = document.createElement('span'); lab.textContent = 't=' + t.toFixed(1) + ' r=' + H.orbRadius((t / H.ORB_CYCLE) % 1).toFixed(2); lab.style.cssText = 'position:absolute;left:6px;bottom:3px;font:10px monospace;color:#6c7a99;';
      box.appendChild(lab);
      sheet.appendChild(box);
      H.orbPaint(cv, t, '110,190,255');
      const px = cv.getContext('2d').getImageData(0, 0, 144, 144).data; let a = 0, c = 0;
      for (let y = 52; y < 92; y++) for (let x = 52; x < 92; x++) c += px[(y * 144 + x) * 4 + 3];
      for (let q = 3; q < px.length; q += 4) a += px[q];
      stats.push(t.toFixed(1) + ':' + Math.round(a / 1000) + 'k/' + Math.round(c / 1000) + 'k');
    }
    rep.textContent = 'frames (t:total alpha/centre alpha): ' + stats.join(' ') + '\nERRS: ' + (window.__errs || []).slice(0, 4).join(' | ');
    document.body.appendChild(rep);
  })();
})();
