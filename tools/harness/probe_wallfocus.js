// A click on another pane must only move the focus (12-02): the other panes keep what they show. A sentinel element is put at the end of one pane's body: any redraw of that pane
// (patchHTML) takes an extra last child away. Case 1 = a pointerdown on another pane; case 2 = a full redraw (proves the sentinel really does disappear when a pane is redrawn).
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = [];
    S.walls = [{ id: 'wx', root: { k: 's', d: 'row', r: 0.34, a: { k: 'p', c: 'dm:Chief' }, b: { k: 's', d: 'row', r: 0.5, a: { k: 'p', c: 'dm:Barry' }, b: { k: 'p', c: 'dm:Chip' } } }, focus: 'dm:Chief' }];
    S.wallOn = 'wx'; H.openChat('dm:Chief'); H.renderAll(); await sleep(600);
    const tile = id => document.querySelector('#wall-grid .wtile[data-wchat="' + id + '"]');
    const bodyB = tile('dm:Barry').querySelector('.wt-body');
    const sentinel = document.createElement('i'); bodyB.appendChild(sentinel);
    tile('dm:Chip').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true })); await sleep(250);
    out.push('1 click on the Chip pane: focus=' + S.walls[0].focus + ', active=' + S.active + ', Chip pane focused=' + tile('dm:Chip').classList.contains('focused') + ', Chief pane focused=' + tile('dm:Chief').classList.contains('focused') + ', Barry pane kept its marker=' + bodyB.contains(sentinel));
    H.renderAll(); await sleep(100);
    out.push('2 a full redraw: Barry pane kept its marker=' + bodyB.contains(sentinel) + '  (false = the marker really does go when a pane is redrawn)');
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })();
})();
