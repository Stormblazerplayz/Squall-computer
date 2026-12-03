// How long does the page stay frozen when Storm lets go of a bot over the chat? (12-02: "If i drag something to split view then let go of it, it kinda just glitches everything out")
// The real page, a stub host, and REAL-SIZED live chats: Chief and Barry each get 1000 session entries (the page keeps at most 1000 per bot), long markdown replies, steps and thoughts.
// Needs REAL time (run_probe_rt.py): the harness's virtual clock does not move during a synchronous render, so performance.now() would read 0 there.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = [];
    const WALL = 'text/x-squall-chat';
    const N = Number((/n=(\d+)/.exec(location.hash) || [])[1] || window.__N || 1000);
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
    const t0 = Date.now() - 3 * 86400000;
    S.liveMode = true;
    for (const nm of ['Chief', 'Barry', 'Chip', 'Fox']) S.mirror[nm] = { entries: mk(nm, N, t0), session: { id: nm + '-s', title: nm, modified: Date.now() }, loading: false, pending: [], status: { working: false, at: new Date().toISOString() } };
    S.walls = []; S.wallOn = null;
    const T = (label, fn) => { const a = performance.now(); let err = ''; try { fn(); } catch (e) { err = ' THREW ' + e.message; } const b = performance.now(); out.push(label + ': ' + Math.round(b - a) + ' ms' + err); return b - a; };
    T('open Chief (single chat, ' + N + ' entries, cold)', () => { H.openChat('dm:Chief'); H.renderAll(); document.body.offsetHeight; });
    T('render Chief again (cached entries)', () => { H.renderAll(); document.body.offsetHeight; });
    await sleep(600);

    const $ = s => document.querySelector(s);
    const member = id => document.querySelector('#agents .member[data-chat="' + id + '"]');
    const fire = (type, el, x, y, id) => { const dt = new DataTransfer(); try { dt.setData(WALL, id); dt.setData('text/plain', id); } catch (e) { } const ev = new DragEvent(type, { bubbles: true, cancelable: true, clientX: x, clientY: y, dataTransfer: dt }); (el || document.elementFromPoint(x, y) || document.body).dispatchEvent(ev); return ev; };
    const p = $('#panes').getBoundingClientRect(), x = p.right - 14, y = p.top + p.height / 2;
    // a release: how long until the new layout is on screen, whether the drop preview left at once, and the longest stretch the page did not answer (a 5 ms ticker)
    const release = async (label, id, px, py, expectTiles) => {
      let last = performance.now(), worst = 0; const iv = setInterval(() => { const n = performance.now(); worst = Math.max(worst, n - last); last = n; }, 5);
      fire('dragstart', member(id), 0, 0, id); fire('dragover', null, px, py, id);
      const a = performance.now(); fire('drop', null, px, py, id); const sync = performance.now() - a;
      const previewOff = !$('#wall-drop').classList.contains('on');
      while (document.querySelectorAll('#wall-grid .wtile').length < expectTiles && performance.now() - a < 8000) await sleep(10);
      const total = performance.now() - a; clearInterval(iv);
      out.push(label + ': wall on screen ' + Math.round(total) + ' ms after the release (sync part ' + Math.round(sync) + ' ms, preview gone at once: ' + previewOff + ', longest freeze ' + Math.round(worst) + ' ms)');
    };
    await release('DROP Barry on the right edge (Barry cold)', 'dm:Barry', x, y, 2);
    out.push('   tiles: ' + document.querySelectorAll('#wall-grid .wtile').length + ', body: ' + document.body.className);
    await sleep(800);
    const tb = $('#wall-grid .wtile[data-wchat="dm:Barry"]');
    if (tb) {
      const r = tb.getBoundingClientRect(), x2 = r.left + r.width / 2, y2 = r.top + 14;
      await release('DROP Chip on top of Barry (Chip cold)', 'dm:Chip', x2, y2, 3);
      await sleep(800);
      T('click a pane (focus change, all panes redraw)', () => { const t = $('#wall-grid .wtile[data-wchat="dm:Barry"]'); if (t) t.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); document.body.offsetHeight; });
    }
    T('one more redraw (as every status tick does)', () => { H.renderAll(); document.body.offsetHeight; });
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
    if (window.__RT) new Image().src = window.__RT;   // run_probe_rt.py: the page may be dumped now
  })().catch(e => { rep.textContent = 'PROBE THREW ' + e.message; if (window.__RT) new Image().src = window.__RT; });
})();
