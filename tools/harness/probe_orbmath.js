// the same checks as the self-test's "orb dots" block, run in the real page with the numbers shown
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H || !H.orbPaint) { rep.textContent = 'NO SEAM'; return; }
    const { orbRadius, orbDots, orbPaint, ORB_CYCLE } = H, res = [];
    const rs = [0, 0.3, 0.58, 0.66, 0.74, 0.76, 0.78, 0.82, 0.9, 1].map(orbRadius), fin = Array.from({ length: 200 }, (_, i) => orbRadius(0.78 + i * 0.22 / 199));
    res.push('radius: ' + rs.map(r => r.toFixed(3)).join(' ') + ' | overshoot ' + Math.max.apply(null, fin).toFixed(3));
    res.push('cond1: ' + (rs[0] === 1 && rs[1] === 1 && Math.abs(rs[2] - 1) < 1e-9 && rs[3] < 0.9 && rs[3] > 0.06 && Math.abs(rs[4] - 0.06) < 1e-9 && Math.abs(rs[5] - 0.06) < 1e-9 && Math.abs(rs[6] - 0.06) < 1e-9 && Math.max.apply(null, fin) > 1.05 && Math.abs(rs[9] - 1) < 1e-9));
    const dotsA = orbDots(1.0), dotsM = orbDots(0.76 * ORB_CYCLE), rad = d => Math.hypot(d.x, d.y);
    const pair = Math.min.apply(null, dotsA.flatMap((a, i) => dotsA.slice(i + 1).map(b => Math.hypot(a.x - b.x, a.y - b.y))));
    const moves = orbDots(1.0).some((d, i) => Math.abs(d.x - orbDots(1.2)[i].x) > 0.05);
    res.push('ring radii: ' + dotsA.map(d => rad(d).toFixed(2)).join(' ') + ' | nearest pair ' + pair.toFixed(2) + ' | core radii ' + dotsM.map(d => rad(d).toFixed(2)).join(' ') + ' | moves ' + moves);
    res.push('cond2: ' + (dotsA.length === 7 && dotsA.every(d => rad(d) > 0.55 && rad(d) < 1.25) && pair > 0.2 && dotsM.every(d => rad(d) < 0.25) && moves));
    const chase = [0.2, 0.9, 1.7, 2.6, 3.1].map(t => orbDots(t).map(d => d.w));
    res.push('chase max/min: ' + chase.map(w => Math.max.apply(null, w).toFixed(2) + '/' + Math.min.apply(null, w).toFixed(2)).join(' '));
    res.push('cond3: ' + chase.every(w => Math.max.apply(null, w) > 0.6 && Math.min.apply(null, w) < 0.35));
    const cvT = document.createElement('canvas'); cvT.width = cvT.height = 144;
    const alphaIn = (cv, a, b) => { const px = cv.getContext('2d').getImageData(a, a, b - a, b - a).data; let s = 0; for (let i = 3; i < px.length; i += 4) s += px[i]; return s; };
    orbPaint(cvT, 0.9, '110,190,255'); const ringC = alphaIn(cvT, 52, 92), ringAll = alphaIn(cvT, 0, 144);
    orbPaint(cvT, 0.76 * ORB_CYCLE, '110,190,255'); const coreC = alphaIn(cvT, 52, 92);
    const t0 = performance.now(); for (let i = 0; i < 200; i++) orbPaint(cvT, i * 0.016, '110,190,255'); const ms = (performance.now() - t0) / 200;
    res.push('paint: ring ' + Math.round(ringAll / 1000) + 'k centre ' + Math.round(ringC / 1000) + 'k, core centre ' + Math.round(coreC / 1000) + 'k, ' + ms.toFixed(2) + ' ms a frame');
    res.push('cond4: ' + (ringAll > 100000 && ringC < ringAll * 0.12 && coreC > ringC * 8 && ms < 6));
    rep.textContent = res.join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 4).join(' | ');
  })();
})();
