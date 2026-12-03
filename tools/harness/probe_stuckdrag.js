// A split-view drag whose end never arrives (12-02, Storm: "NOW I CANT CLICK THE CHAT BOX. DUDE THIS IS SO GLITCHY"): the blue drop preview ("Barry") stayed on screen.
// The real page, a stub host: dragstart a sidebar tile, show the preview with a dragover, then never send dragend (what a lost event looks like) and see what frees it.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const out = [];
    const WALL = 'text/x-squall-chat';   // WALL_DRAG in app.js (line 1904)
    const ids = H.S.chats.filter(c => c.kind === 'dm').map(c => c.id);
    const id = ids[1] || ids[0];
    const member = () => document.querySelector('#agents .member[data-chat="' + id + '"]');
    const state = () => ({ dragging: document.body.classList.contains('dragging-chat'), preview: !!(document.getElementById('wall-drop') && document.getElementById('wall-drop').classList.contains('on')) });
    const fire = (type, el, x, y) => { const dt = new DataTransfer(); try { dt.setData(WALL, id); dt.setData('text/plain', id); } catch (e) { } const ev = new DragEvent(type, { bubbles: true, cancelable: true, clientX: x, clientY: y, dataTransfer: dt }); (el || document.elementFromPoint(x, y) || document.body).dispatchEvent(ev); return ev; };
    const pane = document.getElementById('panes') ? document.getElementById('panes').getBoundingClientRect() : { right: 800, top: 200, height: 300, left: 200, width: 600 };
    const startDrag = () => { fire('dragstart', member(), 0, 0); fire('dragover', null, pane.right - 12, pane.top + pane.height / 2); };
    // case 1: a mouse move arrives after the drag began (mouse events only resume once the real drag is over)
    startDrag(); out.push('after dragstart + dragover: ' + JSON.stringify(state()));
    await sleep(500);
    document.dispatchEvent(new MouseEvent('mousemove', { bubbles: true, clientX: 300, clientY: 300 })); await sleep(50);
    out.push('1 mouse move  -> ' + JSON.stringify(state()));
    // case 2: Esc
    startDrag(); await sleep(500);
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true })); await sleep(50);
    out.push('2 Esc         -> ' + JSON.stringify(state()));
    // case 3: nothing at all, the preview just sits there
    startDrag(); await sleep(3300);
    out.push('3 3.3 s quiet -> ' + JSON.stringify(state()));
    const s = state();
    const freed = !s.dragging && !s.preview;
    rep.textContent = out.join('\n') + '\nVERDICT ' + (freed ? 'FREED' : 'STUCK') + '\nERRS: ' + ((window.__errs || []).slice(0, 3).join(' | ') || 'none');
  })();
})();
