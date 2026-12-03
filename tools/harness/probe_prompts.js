// the bot prompt editor, the per-bot model picker and the live model picker, in the real page (stub host).
// Set window.__keepEditor = true before this script to stop with the editor open and filled (for a picture).
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  const res = [];
  const flush = () => { rep.textContent = res.join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 6).join(' | '); };
  const cut = root => Array.from(root.querySelectorAll('button, select, input, textarea')).filter(b => b.getBoundingClientRect().width && b.scrollWidth > b.clientWidth + 1).map(b => (b.dataset.t || b.dataset.s || b.id || b.className) + ' ' + b.scrollWidth + '>' + b.clientWidth);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { res.push('NO HARNESS SEAM'); flush(); return; }
    H.S.sounds = 'off';
    // 1. right-click Chief -> System prompt...
    const tile = document.querySelector('#agents .member[data-chat="dm:Chief"]');
    tile.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 120, clientY: 160 })); await sleep(300);
    res.push('menu: ' + Array.from(document.querySelectorAll('.bot-menu button')).map(b => b.textContent.trim()).join(' | '));
    document.querySelector('.bot-menu [data-botact="prompt"]').click(); await sleep(300);
    const ta = document.getElementById('pe-text'), modal = document.querySelector('.prompt-modal');
    res.push('editor: ' + (modal ? modal.querySelector('h3').textContent : 'NONE') + ', box ' + (ta ? Math.round(ta.getBoundingClientRect().width) + 'x' + Math.round(ta.getBoundingClientRect().height) : '-') + ', cut controls: ' + (modal ? cut(modal).join(', ') || 'none' : '-'));
    modal.querySelector('[data-t="lightning"]').click(); await sleep(100);
    res.push('Lightning starter filled ' + ta.value.length + ' chars; count line: ' + document.getElementById('pe-n').textContent);
    if (window.__keepEditor) { flush(); return; }
    modal.querySelector('[data-t="clear"]').click();
    modal.querySelector('[data-t="starter"]').click(); await sleep(100);
    res.push('my-rules starter filled ' + ta.value.length + ' chars');
    ta.value = 'Answer first. Keep messages short.'; ta.dispatchEvent(new Event('input', { bubbles: true }));
    modal.querySelector('[data-t="save"]').click(); await sleep(500);
    res.push('saved calls: ' + JSON.stringify((window.__flagCalls || []).map(c => c.key + '=' + String(c.value).slice(0, 30))) + ', modal closed: ' + !document.querySelector('.prompt-modal') + ', closeWarm calls: ' + (window.__closeWarm || 0));
    // 2. Settings: Bot prompts section
    document.getElementById('btn-settings').click(); await sleep(500);
    const rows = Array.from(document.querySelectorAll('[data-s="botprompt"]'));
    res.push('Settings: ' + rows.length + ' prompt buttons: ' + rows.map(b => b.dataset.bot + ':' + b.textContent).join(' '));
    res.push('Settings cut controls: ' + (cut(document.querySelector('.set-modal')).join(', ') || 'none'));
    document.querySelectorAll('.modal-back').forEach(x => x.remove());
    // 3. right-click Chip -> Model...
    document.querySelector('#agents .member[data-chat="dm:Chip"]').dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 120, clientY: 260 })); await sleep(300);
    document.querySelector('.bot-menu [data-botact="model"]').click(); await sleep(300);
    const sel = document.getElementById('bm-sel');
    res.push('model picker: ' + (sel ? Array.from(sel.options).map(o => o.textContent).join(' | ') : 'NONE'));
    sel.value = 'claude-sonnet-5-5'; document.querySelector('.add-modal [data-t="go"]').click(); await sleep(500);
    res.push('model saved calls: ' + JSON.stringify((window.__flagCalls || []).map(c => c.name + '.' + c.key + '=' + String(c.value).slice(0, 24))));
    document.querySelectorAll('.modal-back').forEach(x => x.remove());
    // 4. the live model picker (Chief is a live session)
    H.S.mirror['Chief'] = { entries: [], session: { transcript: 'C:\\x\\11111111-2222-3333-4444-555555555555.jsonl', title: 'Chief' }, loading: false, pending: [], status: { working: false, model: 'claude-sonnet-5-5' } };
    H.S.mirrorsReady = true; H.S.liveMode = true; H.openChat('dm:Chief'); await sleep(400);
    document.getElementById('model').click(); await sleep(300);
    const pop = document.querySelector('.mm-pop');
    res.push('live picker note: ' + (pop ? pop.querySelector('.mm-note').textContent : 'NONE'));
    const row = pop && pop.querySelector('[data-livemodel="claude-opus-5-5"]'); if (row) row.click(); await sleep(400);
    const sent = (window.__inbox || []).filter(x => /set_session_model/.test(x.text || ''));
    res.push('inbox notes with the switch request: ' + sent.length + (sent[0] ? ' -> ' + sent[0].text.slice(0, 120).replace(/\n/g, ' ') : ''));
    res.push('DONE'); flush();
  })();
})();
