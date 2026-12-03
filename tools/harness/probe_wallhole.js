// Closing panes (Storm, 12-02): "deleting a split view makes a hole", then, with one pane left filling the area: "DUDE ITS NOT SPLIT AND DUDE IT LOOKS AWFUL".
// Three panes, then the × on the other two: with ONE chat left the split view must go back to the ordinary chat (main box, timer and buttons), and its one-pane tab must be gone.
// Then a one-pane tab opened on purpose (its tree set to a single pane after a split drew it): the pane must fill #wall-grid, not keep the flex share of the old split.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = []; window.__probeOut = out;
    const para = 'Built and tested the change in **app.js**: the `wallDragEnd` helper now clears the preview, and the page keeps working while a long turn runs in the background. ';
    const mk = (name, n, t0) => { const es = []; for (let i = 0; i < n; i++) { const time = new Date(t0 + i * 190000).toISOString(), k = name + '-' + i, m = i % 6; if (m === 0) es.push({ k, role: 'user', text: 'Please check the build and tell me what is left (' + i + ').', time }); else if (m === 2 || m === 4) es.push({ k, role: 'assistant', time, text: para + para + '\n\n- first point with `inline code`\n- second point about the To do list and the inbox' }); else es.push({ k, role: 'tool', name: 'Bash', detail: 'node --check app.js && echo ok (' + i + ')', time }); } return es; };
    S.liveMode = true; const t0 = Date.now() - 86400000;
    for (const nm of ['Chief', 'Barry', 'Chip']) S.mirror[nm] = { entries: mk(nm, 40, t0), session: { id: nm, title: nm, modified: Date.now() }, loading: false, pending: [], status: { working: false, at: new Date().toISOString() } };
    S.walls = [{ id: 'wx', root: { k: 's', d: 'row', r: 0.34, a: { k: 'p', c: 'dm:Chief' }, b: { k: 's', d: 'row', r: 0.5, a: { k: 'p', c: 'dm:Barry' }, b: { k: 'p', c: 'dm:Chip' } } }, focus: 'dm:Chief' }];
    S.wallOn = 'wx'; H.openChat('dm:Chief'); H.renderAll(); await sleep(600);
    const vis = id => { const e = document.querySelector(id); return !!e && e.offsetParent !== null; };
    const state = tag => {
      const g = document.getElementById('wall-grid').getBoundingClientRect();
      const tiles = Array.from(document.querySelectorAll('#wall-grid .wtile')).map(t => { const r = t.getBoundingClientRect(); return t.dataset.wchat + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) + ' flex=[' + t.style.flex + ']'; });
      out.push(tag + ': split view on=' + !!S.wallOn + ' body.wall-on=' + document.body.classList.contains('wall-on') + ' tabs=' + S.walls.length + ' active=' + S.active + ' | main box shown=' + vis('#composer') + ' chat shown=' + vis('#chat') + ' | tiles ' + (tiles.length ? tiles.join(' ; ') : 'none') + (g.width ? ' | grid ' + Math.round(g.width) + 'x' + Math.round(g.height) : ''));
    };
    state('3 panes');
    const x = id => document.querySelector('#wall [data-wclose="' + id + '"]');
    x('dm:Barry').click(); await sleep(300); state('closed Barry (2 panes left)');
    x('dm:Chip').click(); await sleep(400); state('closed Chip (ONE chat left)');
    if (/stop=1/.test(location.hash)) { rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none'); return; }   // #stop=1: end here, for a picture of the ordinary chat that comes back
    // a one-pane tab opened on purpose: a split is drawn first (the panes get flex shares), then the tree becomes a single pane
    S.walls.push({ id: 'one', root: { k: 's', d: 'row', r: 0.34, a: { k: 'p', c: 'dm:Chief' }, b: { k: 'p', c: 'dm:Barry' } }, focus: 'dm:Chief' });
    S.wallOn = 'one'; H.renderAll(); await sleep(400);
    S.walls.find(w => w.id === 'one').root = { k: 'p', c: 'dm:Chief' }; H.renderAll(); await sleep(400); state('one-pane tab opened on purpose');
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })().catch(e => { rep.textContent = (window.__probeOut || []).join('\n') + '\nPROBE THREW: ' + e.message; });
})();
