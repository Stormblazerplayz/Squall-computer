// The dashboard (Storm, 12-02: "I also need a dashboard built into Squall that helps me manage the work"): the REAL page, a stub host, a lively fixture of the To do list and the team.
// #n=1: also opens the page with an empty list (the empty states). Prints the model's numbers and any page errors; the picture is the screenshot of the end state.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S, out = []; window.__probeOut = out;
    const T = Date.now(), ago = (min) => new Date(T - min * 60000).toISOString();
    const put = (name, status, activity) => { const a = S.agents.find(x => x.name === name); if (a) { a.status = status; a.activity = activity || ''; } };
    const fixture = () => {   // applied again every 300 ms: the page's own timers (todoLoad, checkHooked, mirrors) would otherwise put the stub's empty answers back before the picture
    put('Chief', 'working', 'Reading the plan for phase 3'); put('Barry', 'working', 'Editing app.js'); put('Chip', 'idle'); put('Fox', 'idle'); put('Laptop', 'idle'); put('Obsidian', 'idle');
    S.liveMode = true;
    for (const nm of ['Chief', 'Barry', 'Chip', 'Fox', 'Laptop']) if (!S.mirror[nm] || !S.mirror[nm].fixture) S.mirror[nm] = { fixture: true, entries: [], session: { id: nm, title: nm, modified: T }, loading: false, pending: [], status: { working: nm === 'Chief' || nm === 'Barry', at: new Date().toISOString(), since: ago(3) } };
    S.hooked = { Chief: true, Barry: true, Chip: true, Fox: true, Laptop: false };
    if (/(^#|&)(throttled|anyway)/.test(location.hash)) S.throttleTest = true;                 // #throttled: the plan is throttled (the banner says the team is slowed, one note per 30 min); #anyway: and he has pressed "Full speed"
    if (/(^#|&)anyway/.test(location.hash)) S.driveAnyway = T + 86400000; else S.driveAnyway = 0;
    if (/(^#|&)deaf/.test(location.hash)) S.hooked.Chip = false;                                  // #deaf: Chip has a window of its own that nobody listens to, so the dashboard says Squall runs it
    if (/(^#|&)slow/.test(location.hash)) H.driveOf('Fox').lastNudge = T - 5 * 60000;           // #slow (with #throttled): Fox was handed a note 5 minutes ago, so its next one waits for the gap
    if (!/(^#|&)n=1/.test(location.hash)) {
      H.TODO.items = H.TODO.items.length >= 12 ? H.TODO.items : [
        { id: 't1', text: 'Install the Squall update: it restarts the app once', status: 'todo', by: 'Chief', at: ago(130), touched: ago(130), owner: 'Chief', needs: 'Your OK: it closes and reopens Squall', needsBy: 'Chief', needsAt: ago(125) },
        { id: 't2', text: 'Roblox car game: import the 6 new engine loops in Studio and send Chief the ids', status: 'todo', by: 'Storm', at: ago(3000), touched: ago(3000), owner: 'Laptop', needs: 'Studio has to be open', needsBy: 'Laptop', needsAt: ago(2900) },
        { id: 't3', text: 'Starx: booting Starx boots the OLD version', status: 'todo', by: 'Storm', at: ago(4400), touched: ago(4400), owner: 'Chief', needs: 'Nothing has moved on this for 3 days: keep it, give it to someone else, or drop it?', needsBy: 'Squall', needsAt: ago(100) },
        { id: 't4', text: 'Put Squall on GitHub: auto push after every tested release', status: 'todo', by: 'Storm', at: ago(5000), touched: ago(5000), owner: 'Chief', needs: 'A push needs your yes', needsBy: 'Chief', needsAt: ago(60) },
        { id: 't5', text: 'Squall overhaul phase 2: the To do list with owners, a stale sweep and a needs-you list', status: 'doing', by: 'Chief', who: 'Barry', owner: 'Barry', at: ago(95), touched: ago(7), report: 'wrote the sweep and the owner rules · next: the tests', rep: ago(7) },
        { id: 't6', text: 'Nimbus alt tab: read the new reason lines after his next failed try', status: 'doing', by: 'Chief', who: 'Chip', owner: 'Chip', at: ago(400), touched: ago(310), report: 'waiting for a failed Alt+Tab to read', rep: ago(310) },
        { id: 't7', text: 'Squall orbs: more than one animation (thinking, using a tool, waiting for him, done)', status: 'todo', by: 'Storm', at: ago(900), touched: ago(900), owner: 'Fox' },
        { id: 't8', text: 'Integra: the planet loads faster and the main menu camera is in space', status: 'todo', by: 'Storm', at: ago(3600), touched: ago(3000), owner: 'Chief' },
        { id: 't9', text: 'Quill: a shot that waits for a fresh frame', status: 'todo', by: 'Storm', at: ago(30), touched: ago(30) },
        { id: 't10', text: 'Squall: split view panes show the newest 200 messages', status: 'done', by: 'Chief', who: 'Chief', owner: 'Chief', at: ago(600), touched: ago(40), doneAt: ago(40), proof: 'self-test 650/650, picture checked' },
        { id: 't11', text: 'Squall: pictures can be pasted into split-view panes', status: 'done', by: 'Chief', who: 'Chief', owner: 'Chief', at: ago(700), touched: ago(55), doneAt: ago(55), proof: 'probe with a mutant, 4 new checks' },
        { id: 't12', text: 'Alt tab: put the keyboard hook in again every 10 s', status: 'done', by: 'Chief', who: 'Chip', owner: 'Chip', at: ago(900), touched: ago(800), doneAt: ago(800), proof: 'hook put in again 120 times' }
      ];
    } else H.TODO.items = [];
    S.dashSeen = T - 3 * 3600000; if (S.dashOn) S.dashSince = S.dashSeen;
    };
    fixture(); setInterval(() => { fixture(); H.renderDash(); }, 300);
    const m = H.dashModel();
    out.push('model: needs ' + m.needs.length + ' (shown ' + m.needsShown.length + ', more ' + m.needsMore + '), board todo/doing/needs/done = ' + [m.board.todo, m.board.doing, m.board.needs, m.board.done].map(a => a.length).join('/') + ', working rows ' + m.working.length + ' (' + m.working.filter(w => w.state === 'working').length + ' working), events ' + m.events.length + ', health ' + (m.health ? m.health.listening + '/' + m.health.total : 'unknown') + ', team ' + JSON.stringify(m.team));
    if (/todo=1/.test(location.hash)) { const tb = document.querySelector('[data-todotab]'); if (tb) tb.click(); await sleep(500); fixture(); H.renderAll(); await sleep(300); out.push('To do pane rows: ' + document.querySelectorAll('#live-body .todo-row').length + ', owner lines: ' + document.querySelectorAll('#live-body .todo-own').length + ', quiet marks: ' + document.querySelectorAll('#live-body .todo-quiet').length); rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none'); return; }
    if (/assignto/.test(location.hash)) {   // the "give to" list on a card (a self-test check failed once: owner stayed)
      H.dashToggle(true); await sleep(700);
      const sel = document.querySelector('#dash select[data-dash="assign"][data-id="t5"]');
      out.push('select found: ' + !!sel + ', options: ' + (sel ? Array.from(sel.options).map(o => o.value).join(',') : '-'));
      H.driveOf('Chip').busySeen = false; H.driveOf('Chip').idleSince = 0;
      if (sel) { sel.value = 'Chip'; out.push('value after set: "' + sel.value + '"'); sel.dispatchEvent(new Event('change', { bubbles: true })); }
      const right = H.driveOf('Chip').busySeen; await sleep(200);
      const it = H.TODO.items.find(x => x.id === 't5');
      out.push('t5 owner now: ' + (it && it.owner) + ', Chip busySeen right after: ' + right + ', 200 ms later: ' + H.driveOf('Chip').busySeen);
      rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none'); return;
    }
    H.dashToggle(true); await sleep(900);
    const d = document.getElementById('dash');
    const r = d ? d.getBoundingClientRect() : null;
    out.push('dash shown: ' + !!d + ', body.dash-on=' + document.body.classList.contains('dash-on') + ', size ' + (r ? Math.round(r.width) + 'x' + Math.round(r.height) : 'none') + ', composer hidden=' + (document.getElementById('composer').offsetParent === null) + ', cards=' + document.querySelectorAll('#dash .dcard').length + ', needs blocks=' + document.querySelectorAll('#dash .dneed').length + ', work rows=' + document.querySelectorAll('#dash .dwork').length);
    const clip = Array.from(document.querySelectorAll('#dash *')).filter(e => e.scrollWidth > e.clientWidth + 2 && getComputedStyle(e).overflowX === 'visible' && e.clientWidth > 0 && e.children.length === 0 && !/svg|path/i.test(e.tagName)).slice(0, 6).map(e => e.className + ':' + e.textContent.slice(0, 30));
    { const hb = document.querySelector('#dash .dash-hold'), hr = Array.from(document.querySelectorAll('#dash .dw-hold')).map(e => e.textContent.trim().slice(0, 70)), nt = Array.from(document.querySelectorAll('#dash .dw-note')).map(e => e.textContent.trim().slice(0, 70)), st = Array.from(document.querySelectorAll('#dash .dwork')).map(e => (e.querySelector('.dw-name') || e).textContent.trim().slice(0, 12) + '=' + ((e.querySelector('.dw-state') || {}).textContent || '').trim());
      out.push('hold banner: ' + (hb ? JSON.stringify({ on: hb.classList.contains('on'), text: hb.textContent.replace(/\s+/g, ' ').trim().slice(0, 220), button: (hb.querySelector('[data-dash="anyway"]') || {}).textContent }) : 'none') + '; rows waiting: ' + (hr.length ? hr.join(' | ') : 'none') + '; stand-in notes: ' + (nt.length ? nt.join(' | ') : 'none') + '; states: ' + st.join(', ')); }
    out.push('text sticking out of its box: ' + (clip.length ? clip.join(' | ') : 'none') + '; page width overflow: ' + (document.documentElement.scrollWidth > innerWidth));
    rep.textContent = out.join('\n') + '\nERRS: ' + ((window.__errs || []).slice(0, 5).join(' | ') || 'none');
  })().catch(e => { rep.textContent = (window.__probeOut || []).join('\n') + '\nPROBE THREW: ' + e.message + ' ' + (e.stack || '').split('\n').slice(0, 3).join(' / '); });
})();
