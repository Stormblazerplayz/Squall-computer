// What a split view with long live chats LOOKS like, with and without content-visibility on the older entries (wall.css, 12-02).
// #cv=off switches that rule off (to compare pixel for pixel at the bottom of each pane); #mid=1 scrolls the middle pane up by about two screens.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = [], N = 300, hash = location.hash;
    if (/cv=off/.test(hash)) { const st = document.createElement('style'); st.textContent = '.wt-body > * { content-visibility: visible !important; }'; document.head.appendChild(st); }
    const para = 'Built and tested the change in **app.js**: the `wallDragEnd` helper now clears the preview, and the page keeps working while a long turn runs in the background. ';
    const mk = (name, n, t0) => {
      const es = [];
      for (let i = 0; i < n; i++) {
        const time = new Date(t0 + i * 190000).toISOString(), k = name + '-' + i, m = i % 10;
        if (m === 0 || m === 8) es.push({ k, role: 'user', text: 'Please check the build and tell me what is left (' + i + ').', time });
        else if (m === 2 || m === 5 || m === 7) es.push({ k, role: 'assistant', time, text: '## Result ' + i + '\n\n' + para + para + '\n\n- first point with `inline code` and a [link](https://example.com)\n- second point about the To do list and the inbox\n\n```js\nfunction demo(x) {\n  return x * 2; // sample\n}\n```\n\n' + para });
        else if (m === 4) es.push({ k, role: 'thought', text: 'Thinking about how the split view should draw its panes (' + i + ').', time });
        else if (m === 9) es.push({ k, role: 'event', text: 'Squall: build finished (' + i + ')', time });
        else es.push({ k, role: 'tool', name: 'Bash', detail: 'node --check app.js && echo ok (' + i + ')', time });
      }
      return es;
    };
    S.liveMode = true;
    const t0 = Date.now() - 2 * 86400000;
    for (const nm of ['Chief', 'Barry', 'Chip']) S.mirror[nm] = { entries: mk(nm, N, t0), session: { id: nm, title: nm, modified: Date.now() }, loading: false, pending: [], status: { working: false, at: new Date().toISOString() } };
    S.walls = [{ id: 'wx', root: { k: 's', d: 'row', r: 0.34, a: { k: 'p', c: 'dm:Chief' }, b: { k: 's', d: 'row', r: 0.5, a: { k: 'p', c: 'dm:Barry' }, b: { k: 'p', c: 'dm:Chip' } } }, focus: 'dm:Barry' }];
    S.wallOn = 'wx'; H.openChat('dm:Barry'); H.renderAll(); await sleep(900);
    const bodies = Array.from(document.querySelectorAll('#wall-grid .wt-body'));
    for (const b of bodies) b.scrollTop = b.scrollHeight;
    await sleep(500);
    if (/mid=1/.test(hash) && bodies[1]) { bodies[1].scrollTop = Math.max(0, bodies[1].scrollTop - 1800); await sleep(500); }
    out.push('panes: ' + bodies.length + ' | scroll tops: ' + bodies.map(b => Math.round(b.scrollTop) + '/' + Math.round(b.scrollHeight)).join(' ') + ' | cv=' + (/cv=off/.test(hash) ? 'off' : 'on'));
    out.push('first child of each pane: ' + bodies.map(b => (b.firstElementChild && b.firstElementChild.className.split(' ')[0] + ':' + (b.firstElementChild.textContent || '').slice(0, 40).replace(/\s+/g, ' '))).join(' | '));
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })();
})();
