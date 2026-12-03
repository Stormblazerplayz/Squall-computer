// Whole-app look concepts (12-02, Storm: "Squall is so boring" / "THE WHOLE APP"): the REAL page, a stub host, a lively demo scene, and one look's CSS laid over it.
// Nothing here is installed; make_looks.py prepends window.__THEME = 'neon' | 'aurora' | 'sunset' and renders one picture per look.
// (A light "bright" look was tried first: this page has dark-only text colours in many places, so it came out unreadable; dark looks are the honest ones.)
(function () {
  const THEME = window.__THEME || 'aurora';
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);

  const LOOKS = {
    // A: NEON ARCADE - a game HQ at night: neon pink / cyan on near black, a moving grid floor, chunky caps on buttons, glowing borders
    neon: `
      :root { --bg:#07040f; --panel:rgba(26,10,52,.62); --panel-2:rgba(48,16,96,.62); --panel-3:rgba(84,22,140,.55);
        --line:rgba(255,70,200,.38); --line-2:rgba(0,240,255,.55); --text:#fff8ff; --text-2:#eadcff; --muted:#bf9fee; --faint:#8466b8;
        --aqua:#00f5d4; --blue:#19c3ff; --purple:#ff4fc3; --amber:#ffe14a; --red:#ff3d6e;
        --grad:linear-gradient(135deg,#ff4fc3 0%,#9b5de5 50%,#19c3ff 100%);
        --font:"Bahnschrift","Segoe UI",system-ui,sans-serif; --display:"Bahnschrift","Segoe UI",system-ui,sans-serif; }
      html, body { background: radial-gradient(1100px 700px at 12% -8%, #3b0ca3 0%, transparent 62%), radial-gradient(900px 620px at 104% 6%, #b5179e66 0%, transparent 58%), linear-gradient(#07040f,#0d0724) !important; }
      body::before { content:""; position:fixed; left:0; right:0; bottom:0; height:46%; z-index:0; pointer-events:none;
        background-image: linear-gradient(rgba(0,245,212,.20) 1px, transparent 1px), linear-gradient(90deg, rgba(0,245,212,.20) 1px, transparent 1px);
        background-size: 56px 56px; transform: perspective(380px) rotateX(58deg); transform-origin: bottom;
        -webkit-mask-image: linear-gradient(to top, #000 10%, transparent 90%); animation: look-grid 6s linear infinite; }
      @keyframes look-grid { to { background-position: 0 56px, 56px 0; } }
      #app, .app, main { position: relative; z-index: 1; }
      button { text-transform: uppercase; letter-spacing: .07em; font-weight: 700; }
      .bubble { box-shadow: 0 0 0 1px rgba(255,79,195,.45), 0 0 24px rgba(155,93,229,.40); }
      .msg.user .bubble { box-shadow: 0 0 0 1px rgba(25,195,255,.65), 0 0 26px rgba(25,195,255,.45); }
      [class*="card"], [class*="tile"], [class*="pill"] { box-shadow: 0 0 0 1px rgba(255,79,195,.30), 0 0 18px rgba(155,93,229,.25); }
    `,
    // B: AURORA - alive and calm: green / blue liquid glass over a slowly drifting northern-lights sky (his colours: green, blue, gradients, frosted glass)
    aurora: `
      :root { --bg:#031a1c; --panel:rgba(255,255,255,.075); --panel-2:rgba(255,255,255,.115); --panel-3:rgba(255,255,255,.17);
        --line:rgba(190,255,240,.17); --line-2:rgba(190,255,240,.32); --text:#f3fffb; --text-2:#d0efe7; --muted:#92c8bc; --faint:#5f948a;
        --aqua:#5cf2c4; --blue:#47c8ff; --purple:#79e3a6; --amber:#ffd36b; --red:#ff8a8a;
        --grad:linear-gradient(135deg,#5cf2c4 0%,#47c8ff 55%,#7a86ff 100%); }
      html, body { background: linear-gradient(160deg,#021012 0%,#052a2e 55%,#061a33 100%) !important; }
      body::before { content:""; position:fixed; inset:-20%; z-index:0; pointer-events:none; filter: blur(46px); opacity:.95;
        background: radial-gradient(40% 36% at 22% 28%, rgba(60,255,190,.55), transparent 70%), radial-gradient(38% 34% at 74% 22%, rgba(60,170,255,.50), transparent 70%),
                    radial-gradient(44% 38% at 58% 78%, rgba(120,110,255,.38), transparent 70%), radial-gradient(30% 28% at 10% 84%, rgba(90,255,150,.35), transparent 70%);
        animation: look-drift 18s ease-in-out infinite alternate; }
      @keyframes look-drift { from { transform: translate3d(-3%,-2%,0) scale(1); } to { transform: translate3d(4%,3%,0) scale(1.12); } }
      #app, .app, main { position: relative; z-index: 1; }
      .bubble, [class*="card"]:not([class*="pill"]), [class*="tile"] { backdrop-filter: blur(16px) saturate(1.5); -webkit-backdrop-filter: blur(16px) saturate(1.5); }
      .bubble { box-shadow: inset 0 1px 0 rgba(255,255,255,.22), 0 10px 30px rgba(0,30,40,.35); }
      .msg.user .bubble { background: linear-gradient(135deg, rgba(92,242,196,.28), rgba(71,200,255,.24)) !important; }
    `,
    // C: SUNSET - warm and cosy: deep violet to hot pink to orange, a big glowing sun that breathes in the corner, glass cards (a dark look, so every text stays readable)
    sunset: `
      :root { --bg:#1a0b2e; --panel:rgba(255,255,255,.07); --panel-2:rgba(255,255,255,.11); --panel-3:rgba(255,255,255,.16);
        --line:rgba(255,200,170,.18); --line-2:rgba(255,200,170,.34); --text:#fff6ee; --text-2:#ffe3d0; --muted:#d9aa98; --faint:#9c7487;
        --aqua:#ffb347; --blue:#ff6b9d; --purple:#c77dff; --amber:#ffd166; --red:#ff5d73;
        --grad:linear-gradient(135deg,#ff9a3c 0%,#ff4f81 50%,#8e44ff 100%); }
      html, body { background: radial-gradient(900px 600px at 82% -12%, #ff7a3c55 0, transparent 60%), radial-gradient(900px 600px at 0% 104%, #8e44ff66 0, transparent 60%), linear-gradient(170deg,#1a0b2e 0%,#2b0f3f 55%,#3d1030 100%) !important; }
      body::before { content:""; position:fixed; right:-12%; bottom:-34%; width:72vw; height:72vw; z-index:0; pointer-events:none; border-radius:50%; filter: blur(34px);
        background: radial-gradient(circle, rgba(255,150,60,.60), rgba(255,79,129,.28) 45%, transparent 70%); animation: look-sun 9s ease-in-out infinite alternate; }
      @keyframes look-sun { from { transform: scale(.94); opacity:.8; } to { transform: scale(1.1); opacity:1; } }
      #app, .app, main { position: relative; z-index: 1; }
      .bubble, [class*="card"]:not([class*="pill"]), [class*="tile"] { backdrop-filter: blur(14px) saturate(1.4); -webkit-backdrop-filter: blur(14px) saturate(1.4); }
      .bubble { box-shadow: inset 0 1px 0 rgba(255,255,255,.18), 0 10px 28px rgba(40,5,40,.4); }
      .msg.user .bubble { background: linear-gradient(135deg, rgba(255,154,60,.36), rgba(255,79,129,.32)) !important; }
    `
  };

  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) { rep.textContent = 'NO SEAM'; return; }
    const S = H.S;
    const put = (name, status, activity) => { const a = S.agents.find(x => x.name === name); if (a) { a.status = status; a.activity = activity; } };
    put('Chief', 'working', 'Reviewing the build and the test results');
    put('Chip', 'working', 'Editing App.cs');
    put('Barry', 'working', 'Planning the dashboard');
    put('Fox', 'idle', '');
    H.openChat('dm:Chief'); await sleep(400);
    const chat = H.chatById ? H.chatById('dm:Chief') : null;
    if (chat) {
      H.addMessage(chat, { who: 'Storm', kind: 'user', text: 'Ship the messaging fix tonight and tell me when it is in.' });
      H.addMessage(chat, { who: 'Chief', kind: 'agent', text: 'Built and tested: 640 of 640 checks passed. Installing now; Squall will restart once.' });
      H.addMessage(chat, { who: 'Chip', kind: 'agent', text: 'Fixed the nudge cap. Next: the To do owners, then the dashboard.' });
      H.addMessage(chat, { who: 'Storm', kind: 'user', text: 'Nice. Make the team show what it is doing.' });
    }
    H.renderAll && H.renderAll(); await sleep(300);
    const st = document.createElement('style'); st.id = 'look-' + THEME; st.textContent = LOOKS[THEME] || ''; document.head.appendChild(st);
    await sleep(900);
    rep.textContent = 'LOOK ' + THEME + ' applied (' + (LOOKS[THEME] ? LOOKS[THEME].length : 0) + ' chars of css)\nERRS: ' + ((window.__errs || []).slice(0, 3).join(' | ') || 'none');
  })();
})();
