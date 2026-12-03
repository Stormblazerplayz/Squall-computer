// the bot's own brief (team.json "prompt") inside the System prompt editor (Storm, 2 Dec 18:41: "I can't edit the bot's system prompt"):
// seen, kept apart from his own words, changed with a way back, refused when empty, still inside the window at his size (stub host).
// The run ends with the editor open on Pulse, brief unfolded, for a picture.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  const res = []; let bad = 0;
  const flush = () => { rep.textContent = res.join('\n') + '\nBAD: ' + bad + '\nERRS: ' + (window.__errs || []).slice(0, 6).join(' | '); };
  const chk = (name, ok, info) => { if (!ok) bad++; res.push((ok ? 'PASS ' : 'FAIL ') + name + (info === undefined ? '' : '  [' + info + ']')); };
  const ORIG = 'You are Chip, one of Storm’s AI team inside his app Squall. Do the work yourself. Finish with a short report: the result first, then what you changed and what you didn’t check.';
  const NEWB = ORIG + ' Always say what you did not check.';
  const calls = () => (window.__flagCalls || []);
  const keysOf = () => calls().map(c => c.key + '=' + (c.value == null ? 'null' : String(c.value).slice(0, 12)));
  const cut = root => Array.from(root.querySelectorAll('button, select, input, textarea')).filter(b => b.getBoundingClientRect().width && b.scrollWidth > b.clientWidth + 1).map(b => (b.dataset.t || b.id || b.textContent.trim()).slice(0, 24));
  const typeIn = (el, v) => { el.value = v; el.dispatchEvent(new Event('input', { bubbles: true })); };
  const open = async who => {
    document.querySelectorAll('.modal-back').forEach(x => x.remove());
    const tile = document.querySelector('#agents .member[data-chat="dm:' + who + '"]');
    tile.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: 120, clientY: 160 })); await sleep(250);
    document.querySelector('.bot-menu [data-botact="prompt"]').click(); await sleep(300);
    return document.querySelector('.prompt-modal');
  };
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { res.push('NO HARNESS SEAM'); flush(); return; }
    H.S.sounds = 'off';
    const rawOf = who => ((H.S.team && H.S.team.agents) || []).find(x => x.name === (who || 'Chip'));
    if (!rawOf('Chip')) { H.S.team = H.S.team || {}; H.S.team.agents = (H.S.team.agents || []).concat([{ name: 'Chip' }]); }
    rawOf('Chip').prompt = ORIG; delete rawOf('Chip').promptOriginal; delete rawOf('Chip').customPrompt;
    H.S.byName['Chip'].customPrompt = '';
    H.openChat('dm:Chip'); await sleep(200);
    const el = id => document.getElementById(id);

    // A. the editor shows the brief, folded, word for word
    let modal = await open('Chip');
    chk('A1 the editor has an own-brief box, folded away', !!el('pe-bd') && !el('pe-bd').open && !!el('pe-brief'));
    chk('A2 the brief box holds the bot’s brief word for word', !!el('pe-brief') && el('pe-brief').value === ORIG);
    chk('A3 its summary names the app and the bot', !!el('pe-bd') && /Squall.s own brief for Chip/.test(el('pe-bd').querySelector('summary').textContent), el('pe-bd') && el('pe-bd').querySelector('summary').textContent);
    chk('A4 its count line shows', !!el('pe-bn') && /of 20000 characters/.test(el('pe-bn').textContent), el('pe-bn') && el('pe-bn').textContent);

    // G. saving only his own words never touches the brief
    window.__flagCalls = [];
    typeIn(el('pe-text'), 'Answer first.');
    modal.querySelector('[data-t="save"]').click(); await sleep(500);
    chk('G1 saving only the words sends only the words', calls().length === 1 && calls()[0].key === 'customPrompt', keysOf().join(' '));
    chk('G2 the brief is untouched and no spare copy is made', rawOf().prompt === ORIG && !rawOf().promptOriginal);
    chk('G3 the editor closed', !document.querySelector('.prompt-modal'));

    // B. change the brief: the words stay, the original is kept, the new text is written
    window.__flagCalls = [];
    modal = await open('Chip');
    chk('B1 the words he saved are still in the first box', el('pe-text').value === 'Answer first.');
    typeIn(el('pe-brief'), NEWB);
    chk('B2 the summary says changed', /changed/.test(el('pe-bf').textContent), el('pe-bf').textContent);
    modal.querySelector('[data-t="save"]').click(); await sleep(600);
    chk('B3 save writes the words, keeps the original, then writes the brief', keysOf().join(' ').replace(/=You are Chip, one of Storm/g, '=O').replace(/=Answer first\./, '=W') !== '' && calls().map(c => c.key).join(',') === 'customPrompt,promptOriginal,prompt', keysOf().join(' '));
    chk('B4 the page holds the new brief and the original', rawOf().prompt === NEWB && rawOf().promptOriginal === ORIG);
    chk('B5 the editor closed', !document.querySelector('.prompt-modal'));
    const note = H.chatById('dm:Chip').messages.slice(-1)[0];
    chk('B6 the chat says Chip follows the changed brief (his words did not change, so it says only that)', !!note && /changed brief/.test(note.text) && !/new system prompt/.test(note.text), note && note.text);

    // C. reopen: it opens unfolded; put the original back, nothing saved until Save
    window.__flagCalls = [];
    modal = await open('Chip');
    chk('C1 a changed brief opens unfolded with its text and the changed flag', el('pe-bd').open === true && el('pe-brief').value === NEWB && /changed/.test(el('pe-bf').textContent));
    modal.querySelector('[data-t="briefback"]').click(); await sleep(100);
    chk('C2 Put back the original fills the box with Squall’s own text and saves nothing yet', el('pe-brief').value === ORIG && calls().length === 0 && el('pe-bf').textContent === '', el('pe-bf').textContent);
    modal.querySelector('[data-t="save"]').click(); await sleep(600);
    chk('C3 save writes the words, the original brief, and drops the spare copy', calls().map(c => c.key).join(',') === 'customPrompt,prompt,promptOriginal' && calls()[2].value == null, keysOf().join(' '));
    chk('C4 the team holds the original again, no spare copy', rawOf().prompt === ORIG && !('promptOriginal' in rawOf()));
    const note2 = H.chatById('dm:Chip').messages.slice(-1)[0];
    chk('C5 the chat says it is back to the original', !!note2 && /back to the original/.test(note2.text), note2 && note2.text);

    // D. an empty brief is refused
    window.__flagCalls = [];
    modal = await open('Chip');
    typeIn(el('pe-brief'), '   \n ');
    modal.querySelector('[data-t="save"]').click(); await sleep(300);
    chk('D1 an empty brief keeps the editor open and sends nothing', !!document.querySelector('.prompt-modal') && calls().length === 0, 'calls ' + calls().length);
    chk('D2 it says why and unfolds the brief', /can.t be empty/.test(el('pe-st').textContent) && el('pe-bd').open === true, el('pe-st').textContent);

    // F. Ctrl+Enter in the brief box saves
    window.__flagCalls = [];
    typeIn(el('pe-brief'), NEWB + ' Extra.');
    el('pe-brief').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', ctrlKey: true, bubbles: true, cancelable: true })); await sleep(600);
    chk('F1 Ctrl+Enter in the brief box saves and closes', !document.querySelector('.prompt-modal') && rawOf().prompt === NEWB + ' Extra.' && rawOf().promptOriginal === ORIG, keysOf().join(' '));

    // E. layout at his window: Save stays inside, nothing cut
    modal = await open('Chip');
    el('pe-bd').open = true; await sleep(150);
    const sv = modal.querySelector('[data-t="save"]').getBoundingClientRect(), mr = modal.getBoundingClientRect();
    chk('E1 with the brief open, Save is on screen without scrolling (inside the window and the editor box)', sv.top >= mr.top && sv.bottom <= mr.bottom + 1 && sv.bottom <= innerHeight, 'save ' + Math.round(sv.top) + '-' + Math.round(sv.bottom) + ', modal ' + Math.round(mr.top) + '-' + Math.round(mr.bottom) + ', window ' + innerHeight + ', scroll ' + modal.scrollHeight + '/' + modal.clientHeight);
    chk('E2 the editor never grows past the window (it scrolls inside)', mr.bottom <= innerHeight + 1, 'modal bottom ' + Math.round(mr.bottom));
    chk('E3 no cut controls', cut(modal).length === 0, cut(modal).join(', '));
    const was = modal.querySelector('[data-t="save"]');
    // a very tall box still leaves Save reachable: drag the first box to its tallest
    el('pe-text').style.height = '900px'; await sleep(100);
    const mr2 = modal.getBoundingClientRect();
    chk('E4 even with the first box dragged very tall, the editor stays inside the window and scrolls', mr2.bottom <= innerHeight + 1 && modal.scrollHeight >= modal.clientHeight, 'modal bottom ' + Math.round(mr2.bottom) + ', scroll ' + modal.scrollHeight + '/' + modal.clientHeight);
    el('pe-text').style.height = '';

    // L. a live session says what it is
    H.S.mirror['Chip'] = { entries: [], session: { transcript: 'C:\\x\\11111111-2222-3333-4444-555555555555.jsonl', title: 'Chip' }, loading: false, pending: [], status: { working: false } };
    modal = await open('Chip');
    chk('L1 a live session’s editor says it only meets the brief when Squall runs it', /live session keeps its own system prompt/.test(el('pe-bd').textContent), (el('pe-bd').querySelector('.add-hint') || {}).textContent);
    delete H.S.mirror['Chip'];

    // end state for a picture: Pulse, brief unfolded
    const pr = rawOf('Pulse') || (H.S.team.agents.push({ name: 'Pulse' }), rawOf('Pulse'));
    pr.prompt = 'You are Pulse, one of Storm’s AI team inside his app Squall. Like everyone on the team you’re a generalist: research, code, writing, whatever Storm or Chief hands you. You have full access to Storm’s PC, so do the work yourself instead of handing it off. Finish with a short report: the result first, then what you changed and what you didn’t check.';
    if (H.S.byName['Pulse']) { modal = await open('Pulse'); el('pe-bd').open = true; el('pe-text').value = 'Answer my question first, in one or two plain sentences.'; el('pe-text').dispatchEvent(new Event('input', { bubbles: true })); }
    res.push('DONE'); flush();
  })().catch(e => { res.push('PROBE THREW: ' + (e && e.message || e)); flush(); });
})();
