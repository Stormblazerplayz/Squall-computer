// Opens each dialog / menu / panel of the real page and looks for anything cut off: text wider than a box that clips it, text that ends in "..." because it does not fit,
// or a control that sticks out of the box that clips it (Storm, 30 Nov: "STOP MAKING STUFF CUTOFF"). The timer dial's ticks stick out on purpose (it is a dial).
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const desc = el => {
    const t = (el.textContent || '').trim().replace(/\s+/g, ' ').slice(0, 26);
    return el.tagName.toLowerCase() + (el.id ? '#' + el.id : '') + (el.className && typeof el.className === 'string' ? '.' + el.className.trim().split(/\s+/).slice(0, 3).join('.') : '') + (t ? ' "' + t + '"' : '');
  };
  function scan(root, label) {
    const out = [], seen = new Set();
    root.querySelectorAll('*').forEach(el => {
      if (el.closest('svg') && el.tagName.toLowerCase() !== 'svg') return;
      const cs = getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden' || cs.opacity === '0') return;
      const r = el.getBoundingClientRect(); if (r.width < 2 || r.height < 2) return;
      // 1) a clipping box whose own content is wider than the box (no ellipsis on purpose)
      const clipX = cs.overflowX === 'hidden' || cs.overflowX === 'clip';
      if (clipX && cs.textOverflow !== 'ellipsis' && el.scrollWidth > el.clientWidth + 1 && /\S/.test(el.textContent || '') && !el.matches('.modal-back, body, html')) {
        const k = 'A' + desc(el); if (!seen.has(k)) { seen.add(k); out.push(label + ' | box too narrow for its text: ' + desc(el) + '  ' + el.scrollWidth + ' > ' + el.clientWidth); }
      }
      // 1b) text that ends in "..." because it does not fit (on purpose for long names, but a label or a hint should show whole)
      if (cs.textOverflow === 'ellipsis' && el.scrollWidth > el.clientWidth + 1 && /\S/.test(el.textContent || '')) {
        const k = 'E' + desc(el); if (!seen.has(k)) { seen.add(k); out.push(label + ' | ends in "...": ' + desc(el) + '  ' + el.scrollWidth + ' > ' + el.clientWidth); }
      }
      // 2) a control or text that sticks out of the nearest box that clips it
      if (el.matches('button, a, input, select, textarea, label, span, b, small, div') && el.children.length < 3 && (/\S/.test(el.textContent || '') || el.matches('button, input, select'))) {
        let p = el.parentElement;
        while (p && p !== document.body) {
          const pc = getComputedStyle(p);
          if (pc.overflowX === 'hidden' || pc.overflowX === 'clip') {
            const pr = p.getBoundingClientRect();
            if (pr.width > 4 && (r.right > pr.right + 2 || r.left < pr.left - 2) && cs.position !== 'absolute' && cs.position !== 'fixed') {
              const k = 'B' + desc(el) + '>' + desc(p); if (!seen.has(k)) { seen.add(k); out.push(label + ' | sticks out of its box: ' + desc(el) + ' (right ' + Math.round(r.right) + ' vs ' + Math.round(pr.right) + ') in ' + desc(p)); }
            }
            break;
          }
          p = p.parentElement;
        }
      }
    });
    return out;
  }
  const states = [
    ['Settings', () => document.getElementById('btn-settings').click(), '.set-modal'],
    ['New teammate', () => document.querySelector('[data-act="newteammate"]').click(), '.modal'],
    ['New group', () => document.querySelector('[data-act="newgroup"]').click(), '.modal'],
    ['Routines', () => document.querySelector('[data-act="routines"]').click(), '.modal'],
    ['Update log', () => document.getElementById('btn-updates').click(), '.modal'],
    ['Teammate menu', () => { const m = document.querySelector('#agents .member[data-chat^="dm:"]'); m.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 120, clientY: 160 })); }, '.bot-menu'],
    ['Prompt editor', () => { const m = document.querySelector('#agents .member[data-chat^="dm:"]'); m.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 120, clientY: 160 })); document.querySelector('.bot-menu [data-botact="prompt"]').click(); }, '.prompt-modal'],
    ['Model picker', () => { const m = document.querySelector('#agents .member[data-chat^="dm:"]'); m.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 120, clientY: 160 })); document.querySelector('.bot-menu [data-botact="model"]').click(); }, '.add-modal'],
    ['Timer dial', () => document.getElementById('timer').click(), '.timer-dial, .td, .dial'],
    ['Context', () => document.getElementById('ctx').click(), '.ctx-pop, .modal, .pop'],
  ];
  const res = [];
  (async function () {
    const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
    const flush = () => { rep.textContent = res.join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 6).join(' | '); };
    await sleep(2500);
    res.push('window ' + innerWidth + 'x' + innerHeight);
    res.push(...scan(document.body, 'BASE')); flush();
    for (const [name, open, sel] of states) {
      try {
        open(); await sleep(700);
        const roots = Array.from(document.querySelectorAll(sel));
        let found = 0;
        (roots.length ? roots : [document.body]).forEach(root => { const r = scan(root, name); found += r.length; res.push(...r); });
        res.push('[' + name + '] scanned ' + (roots.length || 'whole page') + ' root(s), ' + found + ' finding(s)'); flush();
        document.querySelectorAll('.modal-back, .bot-menu').forEach(x => x.remove());
        document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
        document.body.click();
        await sleep(200);
      } catch (e) { res.push('[' + name + '] could not open: ' + e.message); flush(); }
    }
    res.push('DONE'); flush();
  })();
})();
