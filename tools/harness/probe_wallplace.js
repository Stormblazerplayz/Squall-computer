// A NORMAL split-view drop (12-02, Storm: "If i drag something to split view then let go of it, it kinda just glitches everything out"):
// the real page, a stub host, a lively demo scene; drag a sidebar bot onto the chat, let go, and look at what the page is left with.
// Native drag events cannot be made by a script, so the events are built by hand and sent to the same handlers (dragstart, dragover, drop, dragend).
// Case 1 sends NO dragend at all (what a lost one looks like); the others send the full sequence.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = [];
    const WALL = 'text/x-squall-chat';   // WALL_DRAG in app.js
    const put = (name, status, activity) => { const a = S.agents.find(x => x.name === name); if (a) { a.status = status; a.activity = activity; } };
    put('Chief', 'working', 'Reviewing the build and the test results'); put('Chip', 'working', 'Editing App.cs'); put('Barry', 'working', 'Planning the dashboard'); put('Fox', 'idle', '');
    H.openChat('dm:Chief'); await sleep(400);
    for (const id of ['dm:Chief', 'dm:Barry', 'dm:Chip', 'dm:Fox']) {
      const chat = H.chatById(id); if (!chat) continue;
      H.addMessage(chat, { who: 'Storm', kind: 'user', text: 'Ship the messaging fix tonight and tell me when it is in.' });
      H.addMessage(chat, { who: chat.members ? chat.members[0] : 'Bot', kind: 'agent', text: 'Built and tested: 640 of 640 checks passed. Installing now; Squall will restart once.' });
    }
    S.walls = []; S.wallOn = null; H.openChat('dm:Chief');   // the stub hands the page Storm's saved split views: start from the one plain chat
    H.renderAll(); await sleep(300);

    const $ = s => document.querySelector(s);
    const member = id => document.querySelector('#agents .member[data-chat="' + id + '"]');
    const fire = (type, el, x, y, id) => { const dt = new DataTransfer(); try { dt.setData(WALL, id); dt.setData('text/plain', id); } catch (e) { } const ev = new DragEvent(type, { bubbles: true, cancelable: true, clientX: x, clientY: y, dataTransfer: dt }); (el || document.elementFromPoint(x, y) || document.body).dispatchEvent(ev); return ev; };
    const disp = s => { const e = $(s); return e ? getComputedStyle(e).display : 'none'; };
    const state = tag => {
      const tiles = Array.from(document.querySelectorAll('#wall-grid .wtile'));
      const rects = tiles.map(t => { const r = t.getBoundingClientRect(); return t.dataset.wchat + '@' + Math.round(r.left) + ',' + Math.round(r.top) + ' ' + Math.round(r.width) + 'x' + Math.round(r.height); });
      const ta = $('#wall-grid .wtile .wt-comp textarea');
      let hit = 'no textarea';
      if (ta) { const r = ta.getBoundingClientRect(), x = r.left + r.width / 2, y = r.top + r.height / 2, el = document.elementFromPoint(x, y); hit = el === ta ? 'textarea clickable' : 'COVERED by ' + (el ? el.tagName + '.' + el.className + '#' + el.id : 'nothing'); }
      const drop = $('#wall-drop');
      return tag + ': body=' + document.body.className.replace(/\s+/g, ' ').trim() + ' | #wall=' + disp('#wall') + ' #composer=' + disp('#composer') + ' #panes=' + disp('#panes') +
        ' | preview=' + (drop && drop.classList.contains('on') ? 'ON' : 'off') + ' | tiles=' + tiles.length + ' [' + rects.join(' ; ') + '] | ' + hit +
        ' | scrollW=' + document.documentElement.scrollWidth + '/' + innerWidth + ' | errs=' + (window.__errs || []).length;
    };
    const pane = () => { const p = $('#panes') ? $('#panes').getBoundingClientRect() : { left: 200, right: 800, top: 200, height: 300, width: 600 }; return p; };
    out.push(state('0 start'));

    // case 1: the first drop, onto the right edge of the open chat, with NO dragend afterwards
    let p = pane(), x = p.right - 14, y = p.top + p.height / 2;
    fire('dragstart', member('dm:Barry'), 0, 0, 'dm:Barry');
    out.push('   after dragstart: body.dragging-chat=' + document.body.classList.contains('dragging-chat'));
    fire('dragover', null, x, y, 'dm:Barry'); out.push('   after dragover : preview=' + ($('#wall-drop').classList.contains('on') ? 'ON' : 'off'));
    fire('drop', null, x, y, 'dm:Barry'); await sleep(500);
    out.push(state('1 dropped Barry on the right edge (no dragend)'));

    // case 2: Chip onto the top edge of the Barry pane, with a dragend after it
    const tileB = () => $('#wall-grid .wtile[data-wchat="dm:Barry"]');
    if (tileB()) {
      const r = tileB().getBoundingClientRect(); x = r.left + r.width / 2; y = r.top + 14;
      fire('dragstart', member('dm:Chip'), 0, 0, 'dm:Chip'); fire('dragover', null, x, y, 'dm:Chip'); fire('drop', null, x, y, 'dm:Chip'); fire('dragend', member('dm:Chip'), 0, 0, 'dm:Chip'); await sleep(500);
      out.push(state('2 dropped Chip on the top edge of Barry'));
    } else out.push('2 skipped: no Barry pane');

    // case 3: a pane header dragged onto the middle of another pane (swap)
    const tileC = () => $('#wall-grid .wtile[data-wchat="dm:Chip"]');
    if (tileC() && tileB()) {
      const head = tileB().querySelector('.wt-head'), r = tileC().getBoundingClientRect(); x = r.left + r.width / 2; y = r.top + r.height / 2;
      fire('dragstart', head, 0, 0, 'dm:Barry'); fire('dragover', null, x, y, 'dm:Barry'); fire('drop', null, x, y, 'dm:Barry'); fire('dragend', head, 0, 0, 'dm:Barry'); await sleep(500);
      out.push(state('3 dragged the Barry header onto the middle of Chip'));
    } else out.push('3 skipped');

    // case 4: Fox onto the split tab (the tab at the top of the split view)
    const tab = $('#wall-tabs .wtab[data-wtab]');
    if (tab) {
      const r = tab.getBoundingClientRect(); x = r.left + r.width / 2; y = r.top + r.height / 2;
      fire('dragstart', member('dm:Fox'), 0, 0, 'dm:Fox'); fire('dragover', tab, x, y, 'dm:Fox'); fire('drop', tab, x, y, 'dm:Fox'); fire('dragend', member('dm:Fox'), 0, 0, 'dm:Fox'); await sleep(500);
      out.push(state('4 dropped Fox on the split tab'));
    } else out.push('4 skipped: no tab');

    // case 5: let go OUTSIDE the chat (over the sidebar): dragover there, then a drop with no target
    fire('dragstart', member('dm:Barry'), 0, 0, 'dm:Barry');
    const sb = $('#agents').getBoundingClientRect();
    fire('dragover', null, sb.left + 20, sb.top + 40, 'dm:Barry'); fire('drop', null, sb.left + 20, sb.top + 40, 'dm:Barry'); await sleep(300);
    out.push(state('5 let go over the sidebar'));

    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })();
})();
