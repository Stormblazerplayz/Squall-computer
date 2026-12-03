// "I can't paste images inn split view" (Storm, 12-02): a picture pasted into a split-view pane's own box must be attached to THAT pane (a thumbnail in the pane, not in the hidden main box),
// the x takes it off, and it goes with that pane's message. Native paste cannot be made by a script: a ClipboardEvent with a DataTransfer holding a File is sent to the pane's textarea.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = []; window.__probeOut = out;
    S.walls = [{ id: 'wx', root: { k: 's', d: 'row', r: 0.5, a: { k: 'p', c: 'dm:Chief' }, b: { k: 'p', c: 'dm:Barry' } }, focus: 'dm:Chief' }];
    S.wallOn = 'wx'; H.openChat('dm:Chief'); H.renderAll(); await sleep(500);
    const tile = id => document.querySelector('#wall-grid .wtile[data-wchat="' + id + '"]');
    const tb = tile('dm:Barry'), ta = tb.querySelector('textarea');
    const cv = document.createElement('canvas'); cv.width = 64; cv.height = 40; const g = cv.getContext('2d'); g.fillStyle = '#a78bfa'; g.fillRect(0, 0, 64, 40); g.fillStyle = '#4fe3c1'; g.fillRect(8, 8, 28, 22);
    const png = await new Promise(r => cv.toBlob(r, 'image/png'));
    const pasteOnce = () => { const dt = new DataTransfer(); dt.items.add(new File([png], 'pane.png', { type: 'image/png' })); const ev = new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true }); ta.dispatchEvent(ev); return ev; };
    const mainBefore = S.attach.length;
    const ev1 = pasteOnce(); await sleep(400);
    const strip = () => tb.querySelector('.wt-att'), r = () => strip().getBoundingClientRect();
    out.push('1 paste: defaultPrevented=' + ev1.defaultPrevented + ', pane tray=' + tb._att.length + ' (path ' + (tb._att[0] ? tb._att[0].path : 'none') + '), thumbnails=' + tb.querySelectorAll('.wt-att .att img').length + ', strip shown=' + !strip().classList.contains('hidden') + ' (' + Math.round(r().width) + 'x' + Math.round(r().height) + '), main box ' + S.attach.length + ' (was ' + mainBefore + '), errs=' + (window.__errs || []).length);
    tb.querySelector('[data-wunattach]').click(); await sleep(100);
    out.push('2 the x: tray=' + tb._att.length + ', strip hidden=' + strip().classList.contains('hidden'));
    pasteOnce(); await sleep(300);
    ta.value = 'pane picture test'; tb.querySelector('.wt-send').click(); await sleep(400);
    const chat = H.chatById('dm:Barry'), m = chat.messages.find(x => x.who === 'Storm' && x.text === 'pane picture test');
    out.push('3 send: message=' + !!m + ', images=' + (m ? JSON.stringify(m.images) : 'none') + ', tray=' + tb._att.length + ', box="' + ta.value + '", main box ' + S.attach.length);
    // a second file kind: a text file pasted (kind=file chip)
    const dt2 = new DataTransfer(); dt2.items.add(new File(['hello'], 'notes.txt', { type: 'text/plain' })); ta.dispatchEvent(new ClipboardEvent('paste', { clipboardData: dt2, bubbles: true, cancelable: true })); await sleep(300);
    out.push('4 a pasted text file: tray=' + tb._att.length + ' kind=' + (tb._att[0] && tb._att[0].kind) + ', chip=' + tb.querySelectorAll('.wt-att .att.file').length);
    // a drop of files on the pane (the centre's drop handler routes it to the pane under the pointer)
    const dt3 = new DataTransfer(); dt3.items.add(new File([png], 'drop.png', { type: 'image/png' }));
    const tr = tile('dm:Chief'); tr.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: dt3 })); await sleep(400);
    out.push('5 a file dropped on the Chief pane: its tray=' + tile('dm:Chief')._att.length + ', the Barry pane tray=' + tb._att.length + ', main box ' + S.attach.length);
    // the main box still works as before (leave the split view and paste there)
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })().catch(e => { rep.textContent = (window.__probeOut || []).join('\n') + '\nPROBE THREW: ' + e.message; });
})();
