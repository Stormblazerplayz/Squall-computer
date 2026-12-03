// NO HOLD (12-02, Storm in caps with a picture of Pulse answering every ping "I'm still holding the three changes until you answer": "STOP THE TIMER LOOPING", "NO STOP THE BOTS REFUSING IT").
// The real pipeline in the page with a stub host that records every inbox message and every Squall run. Cases: a To do note through a live session carries the rule that a ping is never answered with a hold;
// the chief's note names the teammate whose every item waits on Storm and says how to re-plan; that teammate is sent no ping at all (nothing to answer with a hold); a Squall-run stand-in's prompt carries the rule and
// the standing go; every work-timer note carries the rule, and the note of a bot with nothing it can move has the way out (a useful step of its own). Prints PASS / FAIL per case.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = []; window.__probeOut = out;
    const iso = min => new Date(Date.now() - min * 60000).toISOString();
    const names = ['Chief', 'Barry', 'Chip', 'Fox'];
    let fixtureItems = null; const deaf = {};   // deaf: a session that nobody listens to (Squall runs a stand-in for it)
    const mk = nm => ({ fixture: true, entries: [], session: { id: nm, title: nm, modified: Date.now() }, loading: false, pending: [], status: { working: false, at: new Date().toISOString(), since: iso(1) } });
    const hold = () => {   // the page's own refresh drops fixture sessions (the stub has none) and todoLoad puts the stub's empty list back: put both back every 300 ms
      S.liveMode = true;
      for (const nm of names) {
        if (!S.mirror[nm] || !S.mirror[nm].fixture) S.mirror[nm] = Object.assign(mk(nm), { kickAt: S.mirror[nm] && S.mirror[nm].kickAt, pending: (S.mirror[nm] && S.mirror[nm].pending) || [] });
        else S.mirror[nm].status = { working: false, at: new Date().toISOString(), since: S.mirror[nm].status.since };
        S.hooked[nm] = !deaf[nm];
      }
      for (const a of S.agents) a.status = 'idle';
      if (fixtureItems && H.TODO.items !== fixtureItems) H.TODO.items = fixtureItems;
    };
    window.__alive = nm => !deaf[nm];   // the page asks the host every 8 s which sessions listen (checkHooked)
    S.liveMode = true; S.teamOn = true; S.teamCap = 4; S.sweepOn = true; S.hooked = {};
    hold(); setInterval(hold, 300);
    fixtureItems = H.TODO.items = [
      { id: 'h1', text: 'Barry item: free to work', status: 'todo', owner: 'Barry', by: 'Chief', at: iso(30), touched: iso(1) },
      { id: 'h2', text: 'Chip item: waits on his yes for an install', status: 'todo', owner: 'Chip', by: 'Chief', at: iso(30), touched: iso(1), needs: 'his yes on an install', needsBy: 'Chip', needsAt: iso(5) },
      { id: 'h3', text: 'Fox item: free to work, nobody listens', status: 'todo', owner: 'Fox', by: 'Chief', at: iso(30), touched: iso(1) },
      { id: 'h4', text: 'Chief item: read the reports', status: 'todo', owner: 'Chief', by: 'Storm', at: iso(30), touched: iso(1) },
      { id: 'h5', text: 'Laptop item: blocked, on the other PC', status: 'todo', owner: 'Laptop', by: 'Chief', at: iso(30), touched: iso(1), needs: 'him', needsBy: 'Laptop', needsAt: iso(5) }
    ];
    await sleep(300);
    const sent = () => (window.__inbox || []).map(m => ({ agent: m.agent, text: String(m.text || '') }));
    const to = (agent, since) => sent().slice(since || 0).filter(m => m.agent === agent);
    const pass = (ok, what) => out.push((ok ? 'PASS ' : 'FAIL ') + what);
    const base = sent().length;

    // A: a live teammate with an item it can work is woken through its session, and the note carries the rule
    H.driveKick('Barry'); await sleep(5000);
    const a = to('Barry', base), am = a[0] ? a[0].text : '';
    pass(a.length >= 1 && /\[h1\]/.test(am) && /Never answer a ping/.test(am) && /"holding"/.test(am) && /todo_needs/.test(am), 'A live teammate (Barry): the message to its session has the item and the no-hold rule (messages=' + a.length + '; the rule also rides in the notes a live session gets, so G below checks the To do note itself)');

    // B: the chief hears who is stuck (Chip: every item waits on Storm; Laptop is on another PC and is not listed), and the note says how to re-plan
    const n2 = sent().length;
    H.driveKick('Chief'); await sleep(8000);
    const c = to('Chief', n2), cm = c[0] ? c[0].text : '';
    const listed = (/Blocked on Storm with nothing else to take: ([^.]*)\./.exec(cm) || [])[1] || '';
    pass(c.length >= 1 && listed === 'Chip' && /todo_assign/.test(cm) && /message_session/.test(cm) && /Never answer a ping/.test(cm), 'B chief note: names the stuck teammate (listed="' + listed + '", want Chip), how to re-plan, and the rule (messages=' + c.length + ')');

    // C: nothing is sent to the stuck teammate even when its drive is kicked: no ping for it to answer with a hold
    H.driveKick('Chip'); await sleep(6000);
    const toChip = to('Chip', base);
    pass(toChip.length === 0, 'C the stuck teammate (Chip, every item waits on Storm) is sent no ping even when kicked (messages=' + toChip.length + ')');

    // D: a teammate nobody listens to is run by Squall as a stand-in; its prompt carries the rule and the standing go
    const runsBefore = (window.__runs || []).length, n3 = sent().length;
    deaf.Fox = true; hold();
    H.driveKick('Fox'); await sleep(8000);
    const runs = (window.__runs || []).slice(runsBefore), rs = runs.length ? JSON.stringify(runs[runs.length - 1]) : '';
    pass(runs.length >= 1 && /Never answer a ping/.test(rs) && /standing go/.test(rs) && to('Fox', n3).length === 0, 'D stand-in (Fox, its window does not listen): Squall ran it, the prompt has the no-hold rule and the standing go (runs=' + runs.length + ', inbox to Fox=' + to('Fox', n3).length + ')');

    // E: every work-timer note carries the rule; a bot with nothing it can move has the way out; one with an item it can move does not
    const chipChat = H.chatById('dm:Chip'), barryChat = H.chatById('dm:Barry'), chiefChat = H.chatById('dm:Chief');
    const tmC = { until: Infinity, mins: 'inf' }, tmT = { until: Date.now() + 30 * 60000, mins: 30 };
    const tChip = H.timerNote(tmC, chipChat), tChipT = H.timerNote(tmT, chipChat), tBarry = H.timerNote(tmC, barryChat), tChief = H.timerNote(tmC, chiefChat), tPlain = H.timerNote(tmC);
    const rule = n => /Never answer a ping/.test(n) && /"holding"/.test(n) && /todo_needs/.test(n) && /never on Storm/.test(n) && !/pause_timer/.test(n);
    pass([tChip, tChipT, tBarry, tChief, tPlain].every(rule), 'E1 every work-timer note (continuous or timed, any chat) has the no-hold rule and says waiting for Storm never holds the timer');
    pass(/Nothing on your list can move/.test(tChip) && /Nothing on your list can move/.test(tChipT) && /Chief sees your list/.test(tChip) && !/Nothing on your list can move/.test(tBarry) && !/Nothing on your list can move/.test(tPlain), 'E2 Chip (every item waits on Storm) is told to take a useful step of its own; Barry (an item it can move) and a ping with no chat are not');

    // F: the prompt of a bot Squall runs and the note a live session gets once
    const pr = H.buildPrompt(barryChat, 'Barry', '', false).prompt;
    pass(/Never answer a ping/.test(pr) && /Be proactive/.test(pr) && /Never answer a ping/.test(H.DIRECT_NOTE) && /Be proactive/.test(H.DIRECT_NOTE), 'F the prompt of a bot Squall runs and the note a live session gets once both have the no-hold rule and the proactive rule');

    // G: the To do note itself (apart from the notes a live session gets once): a teammate's, told again, a stand-in's, and the chief's
    pass(/Never answer a ping/.test(H.driveNote('Barry')) && /Never answer a ping/.test(H.driveNote('Fox')) && /Never answer a ping/.test(H.driveNote('Chip', true)) && /Never answer a ping/.test(H.driveNote('Chief')), 'G the To do note itself (a teammate, told again, and the chief) has the no-hold rule');

    out.push(out.every(l => /^PASS/.test(l)) ? 'ALL PASS (' + out.length + ' cases)' : 'SOME FAIL');
    rep.textContent = out.join('\n');
  })().catch(e => { rep.textContent = 'PROBE THREW: ' + e.message + '\n' + ((window.__probeOut || []).join('\n')); });
})();
