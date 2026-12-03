// THE DRIVE FOR REAL (12-02, the overhaul): driveTick itself is NOT run by the self-test (it returns when S.selftest), so this probe runs it in the page with a stub host that records every inbox message.
// Fixture: live mode, sessions for Chief, Barry, Chip, Fox; To do items owned by each, one nobody's. Cases: an owner handed an item is woken with ITS items; the cap holds a teammate back while enough others work;
// the big switch stops everything; the chief hears what nobody owns; a teammate whose own window does not listen (or that has none) is run by Squall as a stand-in, a bot on another PC is not run from here; the plan's throttle SLOWS the
// teammates (the first To do note at once, the next 30 minutes later, "full speed" lifts the gap) and never stops them; a stand-in counts against the cap. Virtual time moves the 2 s drive timer.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = []; window.__probeOut = out;
    const iso = (min) => new Date(Date.now() - min * 60000).toISOString();
    const names = ['Chief', 'Barry', 'Chip', 'Fox'];
    let fixtureItems = null; const workingNow = {}, gone = {}, deaf = {};   // which fixture bots are mid-turn, which have no live session at all, and which have a session that nobody listens to
    const mk = (nm) => ({ fixture: true, entries: [], session: { id: nm, title: nm, modified: Date.now() }, loading: false, pending: [], status: { working: !!workingNow[nm], at: new Date().toISOString(), since: iso(1) } });
    const hold = () => {   // the page's own refresh of the session list drops fixture sessions (the stub has none): put them back every 300 ms, with the working flags of this probe
      S.liveMode = true;
      for (const nm of names) {
        if (gone[nm]) { delete S.mirror[nm]; continue; }
        if (!S.mirror[nm] || !S.mirror[nm].fixture) S.mirror[nm] = Object.assign(mk(nm), { kickAt: S.mirror[nm] && S.mirror[nm].kickAt, pending: (S.mirror[nm] && S.mirror[nm].pending) || [] });
        else S.mirror[nm].status = { working: !!workingNow[nm], at: new Date().toISOString(), since: S.mirror[nm].status.since };
        S.hooked[nm] = !deaf[nm];
      }
      for (const a of S.agents) if (!workingNow[a.name]) a.status = 'idle';
      if (fixtureItems && H.TODO.items !== fixtureItems) H.TODO.items = fixtureItems;   // todoLoad (every 8 s) puts the stub's empty list in its place
    };
    window.__alive = nm => !deaf[nm] && !gone[nm];   // the page asks the host every 8 s which sessions listen (checkHooked): the stub answers from this fixture, or it would flip every bot to "not listening" between two of hold()'s refreshes and a drive tick landing there would run a stand-in
    const setup = () => {
      S.liveMode = true; S.teamOn = true; S.teamCap = 2; S.sweepOn = true;
      S.hooked = {}; hold(); setInterval(hold, 300);
      fixtureItems = H.TODO.items = [
        { id: 'p1', text: 'Barry item: the To do owners', status: 'todo', owner: 'Barry', by: 'Chief', at: iso(30), touched: iso(30) },
        { id: 'p2', text: 'Chip item: the alt tab lines', status: 'todo', owner: 'Chip', by: 'Chief', at: iso(30), touched: iso(30) },
        { id: 'p3', text: 'Fox item: the orb animations', status: 'todo', owner: 'Fox', by: 'Chief', at: iso(30), touched: iso(30) },
        { id: 'p4', text: 'Nobody item: the dashboard colours', status: 'todo', by: 'Storm', at: iso(1), touched: iso(1) },
        { id: 'p5', text: 'Chief item: read the reports', status: 'todo', owner: 'Chief', by: 'Storm', at: iso(30), touched: iso(30) },
        { id: 'p6', text: 'Laptop item: a job on the other PC', status: 'todo', owner: 'Laptop', by: 'Chief', at: iso(30), touched: iso(30) }
      ];
    };
    const sent = () => (window.__inbox || []).map(m => ({ agent: m.agent, text: String(m.text || '') }));
    const to = (agent, since) => sent().slice(since || 0).filter(m => m.agent === agent);
    setup(); await sleep(300);
    const base = sent().length;
    H.driveKick('Barry'); await sleep(5000);
    const a = to('Barry', base);
    out.push('A kick Barry: messages to Barry=' + a.length + (a[0] ? ', has its item p1=' + /\[p1\]/.test(a[0].text) + ', other teammates\' items hidden=' + (!/\[p2\]|\[p3\]/.test(a[0].text)) + ', has the proactive rule=' + /Be proactive/.test(a[0].text) + ', prefix To do=' + /\(To do\)/.test(a[0].text) : ''));
    // B: the cap. one teammate working (Chip), cap 1: Fox must wait
    const n1 = sent().length;
    S.teamCap = 1; workingNow.Chip = true; hold();
    H.driveKick('Fox'); await sleep(8000);
    out.push('B cap 1 with Chip working: messages to Fox=' + to('Fox', n1).length + ' (want 0)');
    workingNow.Chip = false; hold(); S.teamCap = 2; await sleep(9000);
    out.push('B2 Chip idle, cap 2 again: messages to Fox=' + to('Fox', n1).length + ' (want 1, it kept its place)');
    out.push('   debug Fox drive=' + JSON.stringify(H.driveOf('Fox')) + ' capWhy="' + H.driveCapWhy('Fox') + '" teamOn=' + S.teamOn + ' cap=' + S.teamCap + ' pending=' + ((S.mirror.Fox && S.mirror.Fox.pending) || []).length + ' agents busy=' + S.agents.filter(a => !(S.lead && a.name === S.lead.name)).map(a => a.name + ':' + (S.mirror[a.name] ? JSON.stringify(S.mirror[a.name].status.working) + '/' + !!S.mirror[a.name].kickAt : '-')).join(' '));
    // C: the big switch
    const n2 = sent().length;
    S.teamOn = false; H.driveKick('Chip'); await sleep(8000);
    out.push('C switch off: new messages anywhere=' + (sent().length - n2) + ' (want 0)');
    S.teamOn = true; await sleep(3000);
    // D: the chief hears what nobody owns
    const n3 = sent().length;
    H.driveKick('Chief'); await sleep(8000);
    const d = to('Chief', n3);
    out.push('D kick Chief: messages=' + d.length + (d[0] ? ', says nobody owns p4=' + (/Nobody owns/.test(d[0].text) && /\[p4\]/.test(d[0].text)) + ', hand out=' + /todo_assign/.test(d[0].text) + ', own item p5=' + /\[p5\]/.test(d[0].text) + ', tells who can start=' + (/Who can start work now/.test(d[0].text) && /Barry \(live session, listening\)/.test(d[0].text) && /Laptop \(cannot start: its session is on another PC\)/.test(d[0].text)) : ''));
    const reset = nm => { const dd = H.driveOf(nm); dd.lastNudge = 0; dd.nudgeTimes = []; dd.nudgeOpen = false; dd.quick = 0; dd.noSessLogged = 0; dd.errLogged = 0; dd.held = false; };
    const runs = () => (window.__runs || []).length, lastRun = () => { const r = (window.__runs || [])[runs() - 1]; return r ? JSON.stringify(r) : ''; };
    // E: a teammate with no live session is run by Squall itself, once, with its own items in the prompt, and gets no inbox message (12-02: the team works on its own, not only through Storm's own sessions)
    const n4 = sent().length, runsBefore = runs();
    gone.Fox = true; hold(); for (const it of H.TODO.items) if (it.owner === 'Fox') it.touched = iso(1);
    reset('Fox'); H.driveKick('Fox'); await sleep(8000);
    out.push('E no live session for Fox: inbox messages=' + to('Fox', n4).length + ' (want 0), Squall runs started=' + (runs() - runsBefore) + ' (want 1)' + (runs() > runsBefore ? ', prompt names its item p3=' + /\[p3\]/.test(lastRun()) + ', its drive note lists only its own item (not p1, p2)=' + (() => { const lr = lastRun(), i = lr.indexOf('Your items:'), j = lr.indexOf('Take the first one', i), seg = i >= 0 && j > i ? lr.slice(i, j) : ''; return seg.length > 20 && /\[p3\]/.test(seg) && !/\[p1\]|\[p2\]/.test(seg); })() + ', is a Fox run=' + /Fox/.test(lastRun()) : ''));
    { const lr = lastRun(), at = lr.indexOf('Your items'); out.push('   debug E: prompt ' + lr.length + ' chars, "Your items" at ' + at + (at >= 0 ? ': ' + lr.slice(Math.max(0, at - 80), at + 420).replace(/\\n/g, ' / ') : '')); }
    // E2: a teammate whose own window is open but does NOT listen (Chip): Squall runs a stand-in for it, with its own items in the prompt, and writes nothing into its inbox (nobody would read it)
    // (the stub's run never ends, so besides the host run the drive's own state is checked: the "⏱ To do" event in its chat)
    const nudgesOf = nm => (((S.chats || []).find(c => c.id === 'dm:' + nm) || { messages: [] }).messages || []).filter(m => m.kind === 'event' && /^⏱ To do/.test(String(m.text || ''))).length;
    const clearFlows = () => { for (const nm of names.concat(['Laptop'])) delete S.flows['dm:' + nm]; };
    S.teamCap = 6; deaf.Chip = true; hold(); clearFlows(); reset('Chip'); S.mirror.Chip.pending = []; S.mirror.Chip.kickAt = 0;   /* the live note Chip got after case C was never settled by the stub: a message on its way would hold the stand-in (8 s after a send, 60 s while it is pending) */ const n8 = sent().length, runsE2 = runs(), cn0 = nudgesOf('Chip');
    H.driveKick('Chip'); await sleep(8000);
    out.push('E2 Chip has an open window nobody listens to: inbox messages=' + to('Chip', n8).length + ' (want 0), Squall runs started=' + (runs() - runsE2) + ' (want 1), drive nudges=' + (nudgesOf('Chip') - cn0) + ' (want 1), prompt names its item p2=' + /\[p2\]/.test(lastRun()) + ', reach=' + JSON.stringify(H.driveReach('Chip')));
    { const ch = (S.chats || []).find(c => c.id === 'dm:Chip'), mi = S.mirror.Chip; out.push('   debug E2: drive=' + JSON.stringify(H.driveOf('Chip')) + ' flows=' + JSON.stringify(Object.keys(S.flows)) + ' timers=' + JSON.stringify(Object.keys(S.timers || {})) + ' mirror pending=' + (mi && (mi.pending || []).length) + ' kickAt=' + (mi && mi.kickAt) + ' status=' + (mi && JSON.stringify(mi.status)) + ' lastMsgs=' + (ch ? JSON.stringify(ch.messages.slice(-3).map(m => [m.kind, m.who, String(m.text || '').slice(0, 70)])) : 'no chat') + ' items=' + JSON.stringify(H.TODO.items.filter(i => i.owner === 'Chip').map(i => [i.id, i.status, !!i.needs])) + ' capWhy=' + H.driveCapWhy('Chip') + ' holdWhy=' + H.driveHoldWhy('Chip') + ' slowWhy=' + H.driveSlowWhy('Chip') + ' nudgeSkip=' + H.nudgeSkipReason(H.driveOf('Chip'), H.TODO.items.filter(i => i.status !== 'done' && i.owner === 'Chip'))); }
    // F: the plan is throttled (Storm's own rule, 19 Oct): that SLOWS the teammates, it does not stop them. The first To do note goes at once, the next waits until 30 minutes have passed, "full speed" lifts the gap, the chief is never slowed.
    // (reach1 held them completely, and on day one nobody could start. In the second kick only the gap can hold Barry back: its one-nudge-in-flight state is cleared by hand and its lastNudge is kept.)
    clearFlows(); S.teamCap = 6; reset('Barry'); reset('Chief'); H.S.throttleTest = true;
    const n5 = sent().length;
    H.driveKick('Barry'); H.driveKick('Chief'); await sleep(8000);
    const f1 = to('Barry', n5).length, fc = to('Chief', n5).length;
    { const dd = H.driveOf('Barry'); dd.nudgeOpen = false; dd.nudgeTimes = []; dd.quick = 0; }
    H.driveKick('Barry'); await sleep(8000);
    const f2 = to('Barry', n5).length;
    out.push('F throttled: Barry (live) first note messages=' + f1 + ' (want 1), Chief messages=' + fc + ' (want 1), second note within 30 min=' + (f2 - f1) + ' (want 0), slowWhy="' + H.driveSlowWhy('Barry') + '", throttled=' + H.usageTight());
    H.S.driveAnyway = Date.now() + 3600000; H.driveKick('Barry'); await sleep(6000);
    out.push('F2 full speed: Barry messages since F began=' + to('Barry', n5).length + ' (want 2: it kept its place and went when the gap was lifted), slowWhy="' + H.driveSlowWhy('Barry') + '"');
    H.S.driveAnyway = 0;
    // G: the same for a Squall-run stand-in (Chip): the first note at once, the second waits for the gap, full speed lifts it
    clearFlows(); reset('Chip'); const cn1 = nudgesOf('Chip');
    H.driveKick('Chip'); await sleep(7000);
    const g1 = nudgesOf('Chip') - cn1;
    clearFlows(); { const dd = H.driveOf('Chip'); dd.nudgeOpen = false; dd.nudgeTimes = []; dd.quick = 0; }
    H.driveKick('Chip'); await sleep(7000);
    const g2 = nudgesOf('Chip') - cn1 - g1;
    out.push('G throttled, Chip (stand-in): first note nudges=' + g1 + ' (want 1), second within 30 min=' + g2 + ' (want 0), slowWhy="' + H.driveSlowWhy('Chip') + '"');
    H.S.driveAnyway = Date.now() + 3600000; clearFlows(); H.driveKick('Chip'); await sleep(6000);
    out.push('G2 full speed: Chip nudges since G began=' + (nudgesOf('Chip') - cn1) + ' (want 2)');
    H.S.driveAnyway = 0; H.S.throttleTest = false;
    // K (12-02, the first real stand-in run: Fox answered "Holding" in 6 s, and the throttle would have made the next try wait 30 minutes): a stand-in whose quick turn changed nothing on its items gets the same note again
    // after 2 minutes although the plan is throttled, twice at most in a row; a turn that changes an item (or the 30 minutes passing) starts the count again. A Squall-run teammate's note carries Storm's standing go (the
    // rule 4 override), a listening session's and the chief's do not. (The stub records the page's own log lines in window.__logs: every note the drive sends is logged, and a retry says "again".)
    const logCount = rx => (window.__logs || []).filter(l => rx.test(l)).length;
    clearFlows(); S.teamCap = 6; deaf.Chip = true; hold(); reset('Chip'); H.driveOf('Chip').stalls = 0; S.mirror.Chip.pending = []; S.mirror.Chip.kickAt = 0; H.S.throttleTest = true;
    for (const it of H.TODO.items) if (it.owner === 'Chip') it.touched = iso(30);
    const k0 = nudgesOf('Chip'), ka0 = logCount(/dm:Chip to do drive.*again/);
    out.push('K0 notes: a stand-in\'s note has the standing go=' + /standing go/.test(H.driveNote('Chip')) + ', no "same note again" in the plain one=' + !/same note again/.test(H.driveNote('Chip')) + ', the retry has it=' + /same note again/.test(H.driveNote('Chip', true)) + ', a listening session\'s (Barry) has no go=' + !/standing go/.test(H.driveNote('Barry')) + ', the chief\'s has none=' + !/standing go/.test(H.driveNote('Chief')) + ', the go says "Do not answer"=' + /Do not answer "Holding"/.test(H.driveNote('Chip')));
    H.driveKick('Chip'); await sleep(6000);
    const k1 = nudgesOf('Chip') - k0;
    clearFlows(); await sleep(100000);   // its turn ended at once and changed nothing; 2 minutes have not passed
    const k2 = nudgesOf('Chip') - k0;
    await sleep(30000);                  // past 2 minutes: the same note again, though the plan is throttled
    const k3 = nudgesOf('Chip') - k0, ka1 = logCount(/dm:Chip to do drive.*again/) - ka0;
    clearFlows(); await sleep(130000);   // the retry changed nothing either: the second retry
    const k4 = nudgesOf('Chip') - k0, ka2 = logCount(/dm:Chip to do drive.*again/) - ka0;
    clearFlows(); await sleep(130000);   // and a third: the throttle holds it now
    const k5 = nudgesOf('Chip') - k0;
    out.push('K1 stall retries: first note=' + k1 + ' (want 1), before 2 min=' + k2 + ' (want 1), after 2 min=' + k3 + ' (want 2; logged "again" ' + ka1 + ' x, want 1), second retry=' + k4 + ' (want 3; "again" ' + ka2 + ' x, want 2), third held=' + k5 + ' (want 3), stalls=' + H.driveOf('Chip').stalls + ' (want 2), slowWhy="' + H.driveSlowWhy('Chip') + '"');
    for (const it of H.TODO.items) if (it.owner === 'Chip') it.touched = new Date().toISOString();   // a turn that changed an item, then the gap passing: a plain note, and the count starts again
    H.driveOf('Chip').lastNudge = Date.now() - 31 * 60000; clearFlows(); await sleep(15000);
    out.push('K2 after a turn that changed its item and 30 minutes: nudges=' + (nudgesOf('Chip') - k0) + ' (want 4), logged "again" in all=' + (logCount(/dm:Chip to do drive.*again/) - ka0) + ' (want 2: this one was plain), stalls=' + H.driveOf('Chip').stalls + ' (want 0)');
    H.S.throttleTest = false;
    // L: what a bot's prompt carries from its chat: the chat's own marks for Storm (a judge verdict, a work-timer line, the echo of a To do note) never reach it (Fox's first prompt held old rule 4 judge lines and
    // "Work timer off", and a fresh Haiku read them as an order); Storm's words and a real pause notice do
    { const tn = new Date().toISOString();
      const fx = { id: 'fx-chrome', kind: 'dm', name: 'Chip', members: ['Chip'], messages: [
        { id: 'cx1', who: 'Squall', kind: 'event', text: '⚖ Judge sent Chip’s reply back: rule 4, Stop means stop until you say go', time: tn },
        { id: 'cx2', who: 'Squall', kind: 'event', text: '⏱ Work timer off. It stays off for your next messages until you pick a time on the timer.', time: tn },
        { id: 'cx3', who: 'Squall', kind: 'event', text: '⏱ To do (Storm: the team works on its own, constantly, and only stops to report)', time: tn },
        { id: 'cx4', who: 'Storm', kind: 'user', text: 'Chrome check: keep going on the list', time: tn },
        { id: 'cx5', who: 'Squall', kind: 'event', text: '⏸ To do reminders held: you paused Chip. Say “resume” or “carry on” to let them go again.', time: tn }] };
      const bp = H.buildPrompt(fx, 'Chip', '', false);
      out.push('L prompt: no judge line=' + !/Judge sent/.test(bp.prompt) + ', no work timer line=' + !/Work timer off/.test(bp.prompt) + ', no To do echo=' + !/To do \(Storm: the team works/.test(bp.prompt) + ', Storm\'s words in=' + /Chrome check: keep going on the list/.test(bp.prompt) + ', the pause notice in=' + /To do reminders held/.test(bp.prompt) + ', his message counted as read=' + (bp.ids.indexOf('cx4') >= 0) + ', the judge line not=' + (bp.ids.indexOf('cx1') < 0));
    }
    // H: a window nobody listens to (Barry): no inbox message (it would be dropped and shown to Storm as noise) and no second copy of its session either: Squall runs a stand-in with its own items
    clearFlows(); S.teamCap = 6; deaf.Barry = true; hold(); reset('Barry'); S.mirror.Barry.pending = []; S.mirror.Barry.kickAt = 0; const n6 = sent().length, runsH = runs(), bn0 = nudgesOf('Barry');
    H.driveKick('Barry'); await sleep(8000);
    out.push('H Barry has an open window nobody listens to: inbox messages=' + to('Barry', n6).length + ' (want 0), Squall runs started=' + (runs() - runsH) + ' (want 1), drive nudges=' + (nudgesOf('Barry') - bn0) + ' (want 1), reach=' + JSON.stringify(H.driveReach('Barry')));
    // J: a stand-in shows only as a run (its own window is idle), yet it counts against the cap: Barry's stand-in is running and the cap is 1, so Fox (live, listening) waits; when Barry's run is over Fox goes
    // (the stuck stub runs of Chip and Fox are cleared by hand, they would count as working too)
    for (const nm of ['Chip', 'Fox', 'Laptop']) delete S.flows['dm:' + nm];
    gone.Fox = false; deaf.Fox = false; hold(); S.teamCap = 1; reset('Fox'); const n9 = sent().length;
    const busyBarry = H.driveBusy(S.byName.Barry);
    H.driveKick('Fox'); await sleep(8000);
    const j1 = to('Fox', n9).length, whyJ = H.driveCapWhy('Fox');
    delete S.flows['dm:Barry']; await sleep(6000);
    const j2 = to('Fox', n9).length;
    out.push('J cap 1 with Barry\'s stand-in running: Barry busy=' + busyBarry + ' (want true), Fox messages=' + j1 + ' (want 0), capWhy="' + whyJ + '", after its run ended Fox messages=' + j2 + ' (want 1)');
    S.teamCap = 2; deaf.Barry = false; deaf.Chip = false; hold();
    // I: a bot whose session is on another PC (Laptop) is not run from here
    // (what shows the drive nudged Laptop is its own state, not only a host run: in a mutant that treats Laptop as local, bootKick had already started a Laptop run at 45 s, and the stub's run never ends, so
    //  the per-bot queue (queueFor) holds every later run back: a run counter alone read 0 and the case passed for the wrong reason)
    const lapChat = () => (S.chats || []).find(c => c.id === 'dm:Laptop');
    const lapNudges = () => ((lapChat() || { messages: [] }).messages || []).filter(m => m.kind === 'event' && /^⏱ To do/.test(String(m.text || ''))).length;
    const n7 = sent().length, runsI = runs(), nudgesI = lapNudges(); reset('Laptop');
    delete S.flows['dm:Laptop'];
    H.S.teamCap = 6;   // (the earlier runs may still count as working: the cap must not be what holds Laptop back, or this case would pass for the wrong reason)
    H.driveKick('Laptop'); await sleep(8000);
    H.S.teamCap = 2;
    out.push('I Laptop (another PC): inbox messages=' + to('Laptop', n7).length + ' (want 0), Squall runs=' + (runs() - runsI) + ' (want 0), drive nudges started=' + (lapNudges() - nudgesI) + ' (want 0), lastNudge=' + H.driveOf('Laptop').lastNudge + ' (want 0), reach=' + JSON.stringify(H.driveReach('Laptop')));
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })().catch(e => { rep.textContent = (window.__probeOut || []).join('\n') + '\nPROBE THREW: ' + e.message + ' ' + (e.stack || '').split('\n').slice(0, 3).join(' / '); });
})();
