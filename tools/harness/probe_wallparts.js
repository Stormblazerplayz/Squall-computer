// Where does the time go when a COLD live chat (200 entries of it) is drawn into a split-view pane? (12-02) Needs real time: run_probe_rt.py.
// Splits one pane's first draw into: building the HTML (cold, then warm), parsing + inserting it, and laying it out.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = [], N = 200;
    const para = 'Built and tested the change in **app.js**: the `wallDragEnd` helper now clears the preview, and the page keeps working while a long turn runs in the background. ';
    const mk = (name, n, t0) => {
      const es = [];
      for (let i = 0; i < n; i++) {
        const time = new Date(t0 + i * 190000).toISOString(), k = name + '-' + i, m = i % 10;
        if (m === 0 || m === 8) es.push({ k, role: 'user', text: 'Please check the build and tell me what is left (' + i + ').', time });
        else if (m === 2 || m === 5 || m === 7) es.push({ k, role: 'assistant', time, text: '## Result ' + i + '\n\n' + para + para + para + '\n\n- first point with `inline code` and a [link](https://example.com)\n- second point about the To do list and the inbox\n- third point, a longer one that wraps onto a second line in a narrow pane\n\n```js\nfunction demo(x) {\n  return x * 2; // sample\n}\n```\n\n' + para + para });
        else if (m === 4) es.push({ k, role: 'thought', text: 'Thinking about how the split view should draw its panes (' + i + ').', time });
        else if (m === 9) es.push({ k, role: 'event', text: 'Squall: build finished (' + i + ')', time });
        else es.push({ k, role: 'tool', name: 'Bash', detail: 'node --check app.js && echo ok (' + i + ')', time });
      }
      return es;
    };
    S.liveMode = true;
    S.mirror['Chip'] = { entries: mk('Chip', N, Date.now() - 3 * 86400000), session: { id: 'c', title: 'Chip', modified: Date.now() }, loading: false, pending: [], status: { working: false, at: new Date().toISOString() } };
    S.walls = []; S.wallOn = null;
    H.openChat('dm:Chief'); H.renderAll(); await sleep(300);
    // a wall on screen so a pane has its real width and CSS: put Chief and Barry in it, then borrow a spare tile
    const w = { id: 'wx', root: { k: 's', d: 'row', r: 0.5, a: { k: 'p', c: 'dm:Chief' }, b: { k: 'p', c: 'dm:Barry' } }, focus: 'dm:Chief' };
    S.walls = [w]; S.wallOn = 'wx'; H.renderAll(); await sleep(500);
    const host = document.querySelector('#wall-grid .wtile .wt-body'); if (!host) { rep.textContent = 'NO TILE'; if (window.__RT) new Image().src = window.__RT; return; }
    const spare = document.createElement('div'); spare.className = host.className; spare.style.cssText = 'position:fixed;left:20px;top:80px;width:' + Math.round(host.getBoundingClientRect().width) + 'px;height:' + Math.round(host.getBoundingClientRect().height) + 'px;z-index:9';
    document.body.appendChild(spare);
    const chat = H.chatById('dm:Chip'), mi = S.mirror['Chip'];
    const T = (label, fn) => { const a = performance.now(); const v = fn(); out.push(label + ': ' + Math.round(performance.now() - a) + ' ms'); return v; };
    const html = T('build the HTML, cold (' + N + ' entries)', () => H.mirrorHTML(chat, mi, true, N));
    out.push('   html size: ' + Math.round(html.length / 1024) + ' KB');
    T('build the HTML again (warm cache)', () => H.mirrorHTML(chat, mi, true, N));
    T('parse and insert it (patchHTML into an empty pane)', () => H.patchHTML(spare, html));
    T('lay it out (read the height)', () => spare.scrollHeight);
    out.push('   pane: ' + spare.children.length + ' children, ' + spare.querySelectorAll('*').length + ' elements, ' + Math.round(spare.scrollHeight) + ' px tall');
    T('patch the same HTML again (nothing changed)', () => H.patchHTML(spare, html));
    spare.remove();
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
    if (window.__RT) new Image().src = window.__RT;
  })().catch(e => { rep.textContent = 'PROBE THREW ' + e.message; if (window.__RT) new Image().src = window.__RT; });
})();
