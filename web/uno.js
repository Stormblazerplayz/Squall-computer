/* Squall Uno: the page side. The screen for Storm's personal always-on agent (Lightning, through Squall's host). One overlay on top of
   Squall; the host (UnoEngine in Squall.exe) holds the key, the session and the tools, and tells this page what to show.
   Nothing secret is ever here except the moment Storm pastes his API key: it goes straight to the host and the field is cleared. */
(function () {
  'use strict';
  if (window.Uno) return;
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => Array.from((r || document).querySelectorAll(s));
  const esc = s => String(s == null ? '' : s).replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const money = c => '$' + (Math.max(0, c || 0) / 100).toFixed(2);

  // ---------- the host ----------
  // Squall's own Bridge lives inside app.js; this is a second one with ids from another range, so the two never answer each other's calls.
  const wv = window.chrome && window.chrome.webview;
  let seq = 7000000;
  const pending = new Map();
  if (wv) wv.addEventListener('message', ev => {
    const m = ev.data;
    if (!m) return;
    if (m.id && pending.has(m.id)) { const p = pending.get(m.id); pending.delete(m.id); m.ok ? p.res(m.result) : p.rej(new Error(m.error || 'Failed')); }
    else if (m.event === 'uno') { try { onEvent(m); } catch (e) { console.error(e); } }
  });
  function rpc(cmd, args) {
    if (!wv) return Promise.reject(new Error('Open the Squall app to use Uno (this page needs its host).'));
    return new Promise((res, rej) => { const id = ++seq; pending.set(id, { res, rej }); wv.postMessage({ id, cmd, args: args || {} }); });
  }
  const call = args => rpc('uno', args);

  // ---------- the orb ----------
  // THE LIVING DOT. Storm, 3 Nov 2026: "The Uno animations are boring". This is the original Orbit Uno dot (the one he kept on 2 Nov: "Keep the
  // original one and make it purple"), drawn on a canvas: a deep disc with a purple rim, 64 light-to-purple bars round a small bright middle
  // running three travelling waves, a white shine, a breathing halo, sparks that orbit while Lightning thinks (3) or uses a tool (5, quicker),
  // rings that ripple out while its words arrive and while it waits for him, a bounce when a turn ends, and a purple wash over the top of the
  // screen that is stronger the busier it is. The maths (moodOf, bar, advance and the small helpers) is pure and pinned in the self-test;
  // drawOrb only paints what the maths says. One shared state (A) drives every orb on the page: they are all the same agent.
  const PURPLE = [155, 92, 255];
  const LIGHT = PURPLE.map(v => Math.min(255, v + 90)), DARK = PURPLE.map(v => Math.round(v * 0.55));
  const rgb = (c, a) => 'rgba(' + c[0] + ',' + c[1] + ',' + c[2] + ',' + (a == null ? 1 : a) + ')';
  const shade = (c, f) => c.map(v => Math.round(v * f));
  const LOOK = {
    bars: 64, rings: 4, sparksMax: 5, trail: 4, sparkSize: [5.2, 4.3, 3.4, 2.5],
    drive: { asleep: 0, idle: 0, needs: 0, thinking: 0.42, working: 0.78, answering: 1.0 },     // how hard the ring runs in each mood (0 barely, 1 flat out)
    sparks: { thinking: 3, working: 5 },
    glow: { asleep: 0, idle: 0.22, needs: 0.55, thinking: 0.6, working: 0.7, answering: 0.9 },  // how strongly the purple washes the top of the screen
  };
  // what Lightning is doing, from what the host says (status.state and status.orb) and whether its words just arrived.
  // sleepy (Storm's 4 Nov wake-ups): Squall is not the window he is in, or nothing has happened for a while: an idle dot then sleeps (dim, no halo);
  // a dot that is busy, waiting for him or speaking never sleeps.
  function moodOf(state, orb, speaking, sleepy) {
    if (speaking) return 'answering';
    if (state === 'needs_setup' || state === 'off') return 'asleep';
    if (state === 'needs_you' || orb === 'needs') return 'needs';
    if (orb === 'tool') return 'working';
    if (orb === 'think' || state === 'working' || state === 'connecting' || state === 'offline') return 'thinking';
    return sleepy ? 'asleep' : 'idle';
  }
  // one bar of the ring at time t: its length (in bar lengths) and opacity, for the ring's drive (0..1) and the mood's energy
  function bar(i, t, drive, energy) {
    const a = i * 2 * Math.PI / LOOK.bars, speed = 1 + 2.2 * drive, reach = 0.55 + 1.65 * drive;
    // three travelling waves round the ring (whole numbers of cycles, so it closes on itself) and a slow swell
    const w = 0.50 * Math.sin(3 * a - t * 2.1 * speed) + 0.30 * Math.sin(5 * a + t * 3.3 * speed + 1.3) + 0.20 * Math.sin(9 * a - t * 5.9 * speed + 0.4);
    const swell = 0.5 + 0.5 * Math.sin(t * 1.25);
    return { h: 0.35 + reach * (0.45 + 0.55 * Math.abs(w)) * (0.75 + 0.25 * swell), o: 0.55 + 0.45 * Math.min(1, Math.abs(w) + 0.25 * energy) };
  }
  const bounceOf = L => L.bounceT < 1.5 ? 0.10 * Math.exp(-5 * L.bounceT) * Math.cos(14 * L.bounceT) : 0;
  const wakeOf = L => Math.max(0, Math.min(1, L.wake || 0));          // 1 the moment it is woken, down to 0 over 1.2 s
  const breatheOf = (L, t) => 1 + 0.03 * Math.sin(t * 1.6) + 0.04 * L.energy * Math.sin(t * 6.5) + bounceOf(L) + 0.04 * wakeOf(L);
  const haloOf = (L, t) => (0.75 + 0.25 * Math.sin(t * 1.25) * (0.6 + 0.4 * L.energy) + 0.3 * wakeOf(L)) * (1 - L.asleep);
  const washOf = (L, t) => L.glow * (0.88 + 0.12 * Math.sin(t * 1.2)) + 0.2 * wakeOf(L);
  const ease = (dt, k) => 1 - Math.exp(-dt * k);
  const newLook = () => ({ t: 0, mood: 'idle', energy: 0, voice: 0, sparkOn: 0, sparkN: 3, sparkPhase: 0, asleep: 0, glow: 0, wake: 0, bounceT: 99, doneAt: -99, lastRing: -9, ringAge: [-1, -1, -1, -1], ringStr: [0, 0, 0, 0], was: false, seen: {}, sawDone: false });
  const A = newLook();
  function sendRing(L, strength) {      // one soft ring out from the dot; when all four are in use the call is dropped
    for (let i = 0; i < LOOK.rings; i++) if (L.ringAge[i] < 0) { L.ringAge[i] = 0; L.ringStr[i] = strength; return; }
  }
  // one frame of the dot's life: t is seconds on the page's clock, dt the seconds since the last frame
  function advance(L, t, dt, mood, running) {
    if (L.was && !running) { L.bounceT = 0; L.doneAt = t; sendRing(L, 0.8); }   // a turn ended: it bounces once, a ring goes out, and the chip says Done for a moment (by the clock: a slow page must not keep it up)
    L.was = running;
    if (L.bounceT < 5) L.bounceT += dt;
    // rings: one about every half second while its words arrive, a slower beckoning while it waits for him
    if (mood === 'answering' && t - L.lastRing > 0.45) { sendRing(L, 0.5); L.lastRing = t; }
    if (mood === 'needs' && t - L.lastRing > 1.5) { sendRing(L, 0.45); L.lastRing = t; }
    for (let i = 0; i < LOOK.rings; i++) if (L.ringAge[i] >= 0) { L.ringAge[i] += dt; if (L.ringAge[i] >= 1.15) L.ringAge[i] = -1; }
    // sparks orbit while it thinks (3) or works (5, quicker)
    const sp = LOOK.sparks[mood] || 0;
    if (sp > 0) L.sparkN = sp;
    L.sparkOn += ((sp > 0 ? 1 : 0) - L.sparkOn) * ease(dt, 4);
    L.sparkPhase += dt * (mood === 'working' ? 2.8 : 1.5);
    // the ring runs with the mood; while it waits for him it also moves a little, as Orbit's ring does while it listens
    const heard = mood === 'needs' ? 0.18 + 0.10 * Math.sin(t * 2.4) : 0;
    L.voice += (heard - L.voice) * ease(dt, heard > L.voice ? 18 : 5);
    L.energy += (LOOK.drive[mood] - L.energy) * ease(dt, 3);
    L.asleep += ((mood === 'asleep' ? 1 : 0) - L.asleep) * ease(dt, 3);
    L.glow += (LOOK.glow[mood] - L.glow) * ease(dt, 2.5);
    L.wake = Math.max(0, (L.wake || 0) - dt / 1.2);          // a wake-up brightens the dot for about a second
    L.mood = mood; L.t = t;
  }
  // the dot is woken (Storm came back, started typing, or a set time came): it brightens, and one ring goes out
  function wakeUp(L, strength) { L.wake = 1; sendRing(L, strength == null ? 0.7 : strength); }
  // (There is no wake-up line in this file, on purpose. Storm, 4 Nov 2026, seeing a premade line in the bubble: "ITS A PREMADE REPLY AND
  // NOT LIGHTNING SO FIX IT". The words in the bubble are Lightning's own, asked for by the host; if it is not asked, the dot wakes and shows nothing.)
  // a picture's size on the page: never larger than it is, at most `max` pixels on the long side (1568 for what goes to Lightning, 240 for the preview)
  function fitSize(w, h, max) {
    const k = Math.min(1, max / Math.max(1, w, h));
    return { w: Math.max(1, Math.round(w * k)), h: Math.max(1, Math.round(h * k)) };
  }
  // the little pip on the dot's lower right: what state the agent is in
  function pipOf(state, mood) {
    if (state === 'error' || state === 'offline') return { c: '#f87171', pulse: 0 };
    if (state === 'budget') return { c: '#f5b14a', pulse: 0 };
    if (state === 'connecting' || mood === 'asleep') return { c: '#8592a0', pulse: 0 };
    if (mood === 'needs' || mood === 'working') return { c: '#f5b14a', pulse: 2 };
    if (mood === 'thinking') return { c: rgb(LIGHT), pulse: 2 };
    if (mood === 'answering') return { c: '#4ade80', pulse: 0 };
    return { c: '#4ade80', pulse: 1 };   // ready: it breathes slowly, like Orbit's "its model is loaded" pip
  }
  // paints one orb canvas from the shared state. The canvas is 1.75 times the dot's width, so the halo, the sparks and the rings have room.
  function drawOrb(cv, L, state) {
    const S = cv.clientWidth;
    if (!S) return;
    const dpr = window.devicePixelRatio || 1, px = Math.round(S * dpr);
    if (cv.width !== px) { cv.width = px; cv.height = px; }
    const g = cv.getContext('2d');
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    g.clearRect(0, 0, S, S);
    const t = L.t, c = S / 2, D = S / 1.75, R = D / 2, k = D / 104, ga = 1 - 0.55 * L.asleep, TAU = Math.PI * 2;   // k: the original was drawn with a 104 px dot
    // the halo, behind everything
    const hr = 72 * k, hg = g.createRadialGradient(c, c, 0, c, c, hr);
    hg.addColorStop(0, rgb(PURPLE, 0.44)); hg.addColorStop(0.45, rgb(PURPLE, 0.15)); hg.addColorStop(1, rgb(PURPLE, 0));
    g.globalAlpha = Math.max(0, Math.min(1, haloOf(L, t)));
    g.fillStyle = hg; g.beginPath(); g.arc(c, c, hr, 0, TAU); g.fill();
    // rings that ripple out
    g.strokeStyle = rgb(LIGHT);
    for (let i = 0; i < LOOK.rings; i++) {
      if (L.ringAge[i] < 0) continue;
      const u = L.ringAge[i] / 1.15, s = 1 + 0.55 * (1 - (1 - u) * (1 - u));
      g.globalAlpha = L.ringStr[i] * 0.6 * Math.pow(1 - u, 1.5);
      g.lineWidth = Math.max(1, 1.6 * k * s);
      g.beginPath(); g.arc(c, c, R * s, 0, TAU); g.stroke();
    }
    // sparks, each with a fading tail, orbiting just outside the dot
    g.fillStyle = rgb(LIGHT);
    if (L.sparkOn > 0.01) for (let q = 0; q < L.sparkN; q++) {
      const base = L.sparkPhase + q * TAU / Math.max(1, L.sparkN), rad = (62 + 2.5 * Math.sin(t * 2.2 + q * 1.7)) * k;
      for (let j = 0; j < LOOK.trail; j++) {
        const a = base - j * 0.17;
        g.globalAlpha = L.sparkOn * (1 - j * 0.26);
        g.beginPath(); g.arc(c + rad * Math.cos(a), c + rad * Math.sin(a), Math.max(1, LOOK.sparkSize[j] * k / 2), 0, TAU); g.fill();
      }
    }
    // the dot itself: it breathes, bounces once when a turn ends, and dims when asleep
    const br = breatheOf(L, t);
    g.save();
    g.translate(c, c); g.scale(br, br); g.translate(-c, -c);
    const dg = g.createRadialGradient(c, c, 0, c, c, R);
    dg.addColorStop(0, rgb(shade(PURPLE, 0.34))); dg.addColorStop(0.85, rgb(shade(PURPLE, 0.20))); dg.addColorStop(1, rgb(shade(PURPLE, 0.45)));
    g.globalAlpha = ga; g.fillStyle = dg; g.beginPath(); g.arc(c, c, R, 0, TAU); g.fill();
    g.lineWidth = Math.max(1, 1.2 * k); g.strokeStyle = rgb(PURPLE, 0.44); g.stroke();
    if (wakeOf(L) > 0.01) { g.globalAlpha = 0.34 * wakeOf(L); g.fillStyle = rgb(LIGHT); g.beginPath(); g.arc(c, c, R, 0, TAU); g.fill(); }   // woken: the dot brightens at once, even out of deep sleep
    // the ring of bars, clipped to the dot: each grows outward from the ring, light at its tip
    const drive = Math.max(L.energy, L.voice), bw = Math.max(1.2, 2.4 * k), r0 = 19 * k;
    g.save();
    g.beginPath(); g.arc(c, c, R - 3 * k, 0, TAU); g.clip();
    g.lineCap = 'round'; g.lineWidth = bw;
    for (let i = 0; i < LOOK.bars; i++) {
      const b = bar(i, t, drive, L.energy), ang = -Math.PI / 2 + i * TAU / LOOK.bars, cs = Math.cos(ang), sn = Math.sin(ang), len = 9 * k * b.h;
      const inner = r0 + bw / 2, outer = Math.max(inner, r0 + len - bw / 2);
      const lg = g.createLinearGradient(c + cs * (r0 + len), c + sn * (r0 + len), c + cs * r0, c + sn * r0);
      lg.addColorStop(0, rgb(LIGHT)); lg.addColorStop(1, rgb(PURPLE));
      g.strokeStyle = lg; g.globalAlpha = ga * b.o;
      g.beginPath(); g.moveTo(c + cs * inner, c + sn * inner); g.lineTo(c + cs * outer, c + sn * outer); g.stroke();
    }
    g.restore();
    // the small bright middle, and the white shine on the upper left of the dot
    const mr = 15 * k, mg = g.createRadialGradient(c + (0.38 - 0.5) * 2 * mr, c + (0.32 - 0.5) * 2 * mr, 0, c, c, mr);
    mg.addColorStop(0, rgb(LIGHT)); mg.addColorStop(0.55, rgb(PURPLE)); mg.addColorStop(1, rgb(DARK));
    g.globalAlpha = ga; g.fillStyle = mg; g.beginPath(); g.arc(c, c, mr, 0, TAU); g.fill();
    g.save();
    g.translate(c - 0.09 * D, c - 0.32 * D); g.scale(1, 0.22 / 0.46);
    const sg = g.createRadialGradient(0, 0, 0, 0, 0, 0.23 * D);
    sg.addColorStop(0, 'rgba(255,255,255,0.25)'); sg.addColorStop(1, 'rgba(255,255,255,0)');
    g.globalAlpha = ga; g.fillStyle = sg; g.beginPath(); g.arc(0, 0, 0.23 * D, 0, TAU); g.fill();
    g.restore();
    g.restore();
    // the pip on the dot's lower right
    const pip = pipOf(state, L.mood), pr = Math.max(3, 4.5 * k);
    g.globalAlpha = pip.pulse === 2 ? 0.65 + 0.35 * Math.sin(t * 5) : pip.pulse === 1 ? 0.78 + 0.22 * Math.sin(t * 2) : 1;
    g.fillStyle = pip.c; g.beginPath(); g.arc(c + 37 * k, c + 37 * k, pr, 0, TAU); g.fill();
    g.lineWidth = Math.max(1, 1.5 * k); g.strokeStyle = 'rgba(16,17,20,0.8)'; g.stroke();
    g.globalAlpha = 1;
  }

  // ---------- state ----------
  const U = {
    open: false, built: false, status: null, items: [], byId: new Map(), speakUntil: 0, screen: null, clog: [], body: '', stick: true,
    dismissed: new Set(), previewSetup: false, line: { key: '', test: '' }, confirm: m => window.confirm(m), raf: 0, sheet: false, hold: false, busyAt: 0,
    grpOpen: new Set(),       // the folded rows of steps he has opened (by the id of the first step), kept while the page lives: a new step never closes one
    // wake-ups (Storm, 4 Nov 2026): the window has the focus or not, when anything last happened, when he left, when he last typed, the whisper bubble
    focused: document.hasFocus(), lastActive: Date.now(), blurAt: 0, typedAt: 0, whisper: null, whisperTimer: 0, wokeAt: 0, sleepForce: null, wakes: [], hostWakes: [],   // wakes: the triggers the page saw; hostWakes: what the host said about them
    // pictures: what is attached to the message being written (each {id, mime, data, thumb}), how many are still being made ready, a counter, the note timer
    pics: [], picBusy: 0, picSeq: 0, hintTimer: 0,
  };
  // The page's wake-up numbers (the host's guards are in UnoWake.cs, the same story): the dot sleeps after 10 minutes of nothing; coming back counts after 3 s away;
  // typing counts after 20 s without a keystroke; the bubble with Lightning's words stays 6 s at least (longer for a longer line, 15 s at most: see whisperMs).
  const SLEEP_AFTER_MS = 10 * 60 * 1000, BACK_MIN_MS = 3000, TYPING_GAP_MS = 20000, WHISPER_MS = 6000, WHISPER_MAX_MS = 15000, MAX_PICS = 4, PIC_MAX = 1568, THUMB_MAX = 240;
  const HINT = 'Enter to send · Shift+Enter for a new line · paste or drop a picture';
  // the one dialog when he switches his own screen from Off to On (Storm, 4 Nov 2026, 14:56: "if computer use is toggled on it never asks for permission for any computer use actions").
  // It only tells him what On means; nothing asks him afterwards.
  const SCREEN_ON_WORDS = 'Let Lightning use your own screen?\n\nWhen this is On, Lightning clicks, types and presses keys on your screen without asking you first, each time. Screenshots of your screen go to Anthropic while it works. A bar with a Stop button shows on your screen, and Ctrl+Alt+X stops it at any time. It never touches password managers or security prompts, never types secrets (keys, card numbers), and never types on a sign-in or payment page.\n\nTurn it on?';
  try { JSON.parse(localStorage.getItem('uno.dismissed') || '[]').forEach(x => U.dismissed.add(x)); } catch (e) { }
  const saveDismissed = () => { try { localStorage.setItem('uno.dismissed', JSON.stringify(Array.from(U.dismissed).slice(-200))); } catch (e) { } };
  const needsSetup = st => !st || !st.configured || !st.hasKey;
  const st0 = () => (U.status && U.status.state) || 'needs_setup';
  const stg = () => (U.status && U.status.settings) || {};

  // what the header chip says: the state, the seconds while it works, and "Done" for a moment after a turn
  function chipWords() {
    const s = st0(), st = U.status || {};
    let text = (CHIP[s] || [s, ''])[0];
    if (s === 'working' && st.toolsRunning > 0) text = 'Using a tool…';
    const secs = U.busyAt ? Math.floor((Date.now() - U.busyAt) / 1000) : 0;
    if (s === 'working' && secs >= 3) text = text.replace('…', '') + ' · ' + secs + 's';
    else if (s === 'ready' && performance.now() / 1000 - A.doneAt < 1.8) text = 'Done';
    return text;
  }
  function syncChip() {
    const sp = $('#uno-chip span');
    if (!sp) return;
    const tx = chipWords();
    if (sp.textContent !== tx) sp.textContent = tx;
    if (tx === 'Done') A.sawDone = true;
  }
  function frame() {
    U.raf = 0;
    if (!U.open) return;
    if (U.hold) { U.raf = requestAnimationFrame(frame); return; }   // the self-test freezes the dot to look at one mood
    const t = performance.now() / 1000, dt = Math.max(0, Math.min(0.1, t - (A.t || t))), st = U.status || {}, state = st0();
    const running = st.running != null ? !!st.running : state === 'working';
    if (running && !U.busyAt) U.busyAt = Date.now(); else if (!running) U.busyAt = 0;
    if (running || Date.now() < U.speakUntil) U.lastActive = Date.now();   // Lightning busy or speaking keeps the dot awake
    advance(A, t, dt, moodOf(state, st.orb, Date.now() < U.speakUntil, isSleepy()), running);
    A.seen[A.mood] = true;
    $$('#uno canvas[data-orb]').forEach(cv => drawOrb(cv, A, state));
    const wash = $('#uno-wash');
    if (wash) wash.style.opacity = washOf(A, t).toFixed(3);
    syncChip();
    U.raf = requestAnimationFrame(frame);
  }
  const startFrames = () => { if (!U.raf) U.raf = requestAnimationFrame(frame); };

  // ---------- wake-ups ----------
  // Storm, 4 Nov 2026: "Make Uno wake and say something everytime I either focus the app, start typing, or a scheduled time. Make that a feature." Then, seeing a canned
  // line in the bubble: "lightning typed nothing ... ITS A PREMADE REPLY AND NOT LIGHTNING SO FIX IT". So this page writes NO wake-up words at all. Then, seeing three
  // wake-ups in six minutes repeat the same line: "Just wasting usage. That's what I don't want lightning doing", and "I don't want lightning just willingly doing loops like
  // its not aware of it": the DOT wakes (a ring and a brightening, which cost nothing) at once when he comes back to Squall (3 seconds away or more), when he starts typing in
  // Uno's own box (20 seconds since he last did: never anywhere else), and when the host says a set time came; but Lightning is asked only when a model turn is worth it, and
  // that is the host's decision (UnoWake.cs): at a set time; when he comes back after a long while (30 minutes, his setting) or something NEW needs him since it last spoke
  // (the "wake" command, sent for coming back only); never for typing. The host sends Lightning a real message, and what Lightning answers is what the bubble shows: under the
  // header dot, or beside the Uno button (its pip flashing) when this screen is closed. An answer of exactly SKIP is never shown. If Lightning is not asked, the bubble stays
  // empty and nothing is said in the feed (a quiet note only when a wake-up that WOULD have asked was stopped by a real guard: that is the host's). The dot sleeps (dim, no
  // halo) while Squall is not the window he is in, or after 10 minutes without anything happening.
  function isSleepy() {
    if (U.sleepForce != null) return U.sleepForce;
    if (U.status && U.status.selfTest) return false;                      // the hidden test window never has the focus; the test sets sleepForce when it wants to look at sleep
    return !U.focused || Date.now() - U.lastActive > SLEEP_AFTER_MS;
  }
  function needsCount() {
    let n = 0;
    U.items.forEach(it => {
      if (it.t === 'card' && it.state === 'open') n++;
      else if (it.t === 'notice' && it.level === 'needs' && !U.dismissed.has(it.id)) n++;
    });
    return n + ((U.status && U.status.todoNeeds) | 0);                    // open questions + notes that need him + To do items that wait for him
  }
  function hideWhisper() {
    clearTimeout(U.whisperTimer);
    ['#uno-whisper', '#uno-whisper-out'].forEach(s => { const e = $(s); if (e) e.classList.remove('on'); });
    U.whisper = null;
  }
  const whisperMs = t => Math.min(WHISPER_MAX_MS, Math.max(WHISPER_MS, 3000 + 55 * String(t || '').length));   // 6 s, longer for a longer line (a reader's time), 15 s at most
  // the bubble with Lightning's words: under the header dot when this screen is open, beside the Uno button (and its pip flashing) when it is not. A newer line replaces
  // the one before and the bubble stays for its own time again. Never saved in the chat.
  function whisper(text) {
    const t = String(text || '').trim();
    if (!t) return;
    hideWhisper();
    const ms = whisperMs(t);
    U.whisper = { text: t, until: Date.now() + ms };
    let el;
    if (U.open && $('#uno-whisper')) el = $('#uno-whisper');
    else {
      el = $('#uno-whisper-out');
      if (!el) { el = document.createElement('div'); el.id = 'uno-whisper-out'; el.className = 'u-whisper u-whisper-out'; el.setAttribute('aria-live', 'polite'); document.body.appendChild(el); }
      const b = $('#btn-uno');
      if (b) {
        const r = b.getBoundingClientRect();
        el.style.left = Math.max(8, Math.round(r.left - 6)) + 'px'; el.style.top = Math.round(r.bottom + 8) + 'px';
        b.classList.add('wake'); setTimeout(() => b.classList.remove('wake'), 3200);
      }
    }
    el.textContent = t;
    el.classList.add('on');
    U.whisperTimer = setTimeout(hideWhisper, ms);
  }
  const wakeDot = strength => { U.wokeAt = Date.now(); wakeUp(A, strength); };
  // Storm came back to Squall (awaySec seconds away) or started typing in Uno's box: the dot wakes at once, and the host is asked to wake Lightning. The host decides (its
  // guards, the settings) and says why not in a quiet note; the page adds no words. needs: the number under "Needs you", for Lightning to use in its line.
  function wake(kind, awaySec) {
    if (!U.status || needsSetup(U.status)) return;                         // nothing to wake until Lightning is set up
    const g = stg();
    if (kind === 'focus' && g.wakeFocus === false) return;
    if (kind === 'typing' && g.wakeTyping === false) return;
    U.lastActive = Date.now();
    wakeDot(kind === 'typing' ? 0.45 : 0.7);
    U.wakes.push(kind);
    if (kind === 'typing') return;            // typing only wakes the dot: Lightning is never asked for it (Storm, 4 Nov 2026, 16:04: "I don't want lightning just willingly doing loops like its not aware of it")
    call({ do: 'wake', kind, awaySec: awaySec | 0, needs: needsCount() }).catch(() => { });
  }
  // the host woke Lightning (a set time, or one of the two above): the dot wakes if it is not awake already. Its words come as Lightning's own message (addItem).
  function wakeFromHost(m) {
    U.lastActive = Date.now();
    if (Date.now() - U.wokeAt > 2000) wakeDot(0.7);
    U.hostWakes.push('host:' + (m.why || '') + (m.asks ? '' : ':silent'));
  }
  const oneLine = (text, n) => { const t = String(text || '').replace(/[*_`#>]+/g, '').replace(/\s+/g, ' ').trim(); return t.length > n ? t.slice(0, n - 1).trimEnd() + '…' : t; };
  window.addEventListener('blur', () => { U.focused = false; U.blurAt = Date.now(); });
  window.addEventListener('focus', () => {
    const away = U.blurAt ? Date.now() - U.blurAt : 0;
    U.focused = true; U.lastActive = Date.now(); U.blurAt = 0;
    if (away >= BACK_MIN_MS) wake('focus', Math.floor(away / 1000));
  });
  ['pointerdown', 'keydown', 'wheel'].forEach(ev => document.addEventListener(ev, () => { U.lastActive = Date.now(); }, true));

  // ---------- building the screen ----------
  function build() {
    if (U.built) return;
    U.built = true;
    const el = document.createElement('div');
    el.id = 'uno';
    el.setAttribute('role', 'dialog'); el.setAttribute('aria-label', 'Squall Uno');
    el.innerHTML =
      '<div class="u-wash" id="uno-wash" aria-hidden="true"></div>' +
      '<div class="u-head">' +
      '<button class="u-back" data-uno="close" title="Back to Squall (Esc)">‹ Squall</button>' +
      '<canvas data-orb="1" id="uno-orb-h" aria-hidden="true"></canvas>' +
      '<div class="u-title">Squall Uno</div><span class="u-chip" id="uno-chip"><i></i><span>…</span></span>' +
      '<span class="u-spacer"></span><span class="u-cost" id="uno-cost"></span>' +
      '<button class="u-ibtn" data-uno="side" title="What needs you, and the computer"><svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/></svg></button>' +
      '<button class="u-ibtn" data-uno="settings" title="Uno settings"><svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z"/></svg></button>' +
      '</div>' +
      '<div class="u-whisper" id="uno-whisper" aria-live="polite"></div>' +
      '<div class="u-main"><div class="u-center">' +
      '<div class="u-stream" id="uno-stream"><div class="u-wrap" id="uno-wrap"></div></div>' +
      '<div class="u-comp"><div class="u-pics" id="uno-pics"></div><div class="u-row">' +
      '<button class="u-attach" data-uno="attach" title="Add a picture (you can also paste or drop one)"><svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="4" width="18" height="16" rx="2"/><circle cx="9" cy="10" r="1.6"/><path d="m21 16-5-5-8 9"/></svg></button>' +
      '<input type="file" id="uno-file" accept="image/*" multiple hidden>' +
      '<textarea id="uno-in" rows="1" placeholder="Message Lightning…" spellcheck="true"></textarea>' +
      '<button class="u-stop" data-uno="stop" title="Stop Lightning and the screen">Stop</button>' +
      '<button class="u-send" id="uno-send" data-uno="send" title="Send (Enter)"><svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M5 12h13M13 6l6 6-6 6"/></svg></button></div>' +
      '<div class="u-hint" id="uno-hint">' + HINT + '</div></div>' +
      '</div>' +
      '<aside class="u-side"><div class="u-sec"><h4>Needs you <span class="u-count" id="uno-count"></span></h4><div class="u-feed" id="uno-feed"></div></div>' +
      '<div class="u-sec" id="uno-computer"></div></aside></div>' +
      '<div class="u-sheet-bg" data-uno="sheetclose"></div><div class="u-sheet" id="uno-sheet" role="dialog" aria-modal="true" aria-label="Uno settings" tabindex="-1"></div>';
    document.body.appendChild(el);
    el.addEventListener('click', onClick);
    const ta = $('#uno-in', el);
    ta.addEventListener('keydown', e => { if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); } });
    ta.addEventListener('input', () => {
      ta.style.height = 'auto'; ta.style.height = Math.min(140, ta.scrollHeight) + 'px'; syncSend();
      // typing is watched here and nowhere else: the first keystroke after 20 seconds of none wakes the dot
      const now = Date.now();
      if (now - U.typedAt > TYPING_GAP_MS) wake('typing');
      U.typedAt = now; U.lastActive = now;
    });
    // pictures: paste one into the box, drop one on the screen, or use the attach button
    ta.addEventListener('paste', e => {
      const cd = e.clipboardData, files = [];
      if (cd && cd.items) Array.from(cd.items).forEach(it => { if (it.kind === 'file' && /^image\//.test(it.type || '')) { const f = it.getAsFile(); if (f) files.push(f); } });
      if (!files.length) return;
      if (!(cd.getData && cd.getData('text/plain'))) e.preventDefault();      // only a picture on the clipboard: nothing to type into the box
      addFiles(files);
    });
    const hasFiles = e => e.dataTransfer && Array.from(e.dataTransfer.types || []).indexOf('Files') >= 0;
    el.addEventListener('dragover', e => { if (!hasFiles(e)) return; e.preventDefault(); el.classList.add('drop'); });
    el.addEventListener('dragleave', e => { if (e.target === el || !el.contains(e.relatedTarget)) el.classList.remove('drop'); });
    el.addEventListener('drop', e => { if (!hasFiles(e)) return; e.preventDefault(); el.classList.remove('drop'); addFiles(e.dataTransfer.files); });   // (a dropped file must never open in this window)
    $('#uno-file', el).addEventListener('change', e => { addFiles(e.target.files); e.target.value = ''; });
    $('#uno-stream', el).addEventListener('scroll', () => { const s = $('#uno-stream'); U.stick = s.scrollHeight - s.scrollTop - s.clientHeight < 80; });
    document.addEventListener('keydown', e => {
      if (U.open && U.sheet && e.key === 'Tab') {   // the settings dialog keeps the keyboard inside it, like any dialog
        const box = $('#uno-sheet'), f = $$('button, input, select, textarea, a[href], [tabindex]:not([tabindex="-1"])', box).filter(x => !x.disabled && x.offsetParent !== null), a = document.activeElement;
        if (!f.length) { e.preventDefault(); box.focus(); return; }
        if (!box.contains(a)) { e.preventDefault(); f[0].focus(); }
        else if (e.shiftKey && (a === f[0] || a === box)) { e.preventDefault(); f[f.length - 1].focus(); }
        else if (!e.shiftKey && a === f[f.length - 1]) { e.preventDefault(); f[0].focus(); }
        return;
      }
      if (!U.open || e.key !== 'Escape') return;
      if (U.sheet) { e.preventDefault(); sheet(false); return; }
      e.preventDefault(); close();
    }, true);
    renderComputer();
  }

  // ---------- messages ----------
  function md(text) { try { return MD.render(String(text || '')).html; } catch (e) { return esc(text).replace(/\n/g, '<br>'); } }
  const labelOf = (it, id) => { const o = (it.options || []).find(x => x.id === id); return o ? o.label : id; };

  function cardHtml(it) {
    const open = it.state === 'open', id = esc(it.id);
    const opts = (it.options || []).map((o, k) => '<button class="' + (k === 0 ? 'first ' : '') + (o.id === 'deny' ? 'deny' : '') + '" data-uno="decide" data-card="' + id + '" data-choice="' + esc(o.id) + '">' + esc(o.label) + '</button>').join('');
    const thumb = it.thumb ? '<img class="u-thumb" alt="Screen" src="data:image/jpeg;base64,' + esc(it.thumb) + '">' : '';
    const res = open ? '' : '<div class="u-res">' + (it.state === 'expired' ? 'No answer, so it counts as a no.' : 'You chose: ' + esc(labelOf(it, it.choice))) + '</div>';
    return '<div class="u-card st-' + esc(it.state || 'open') + '" data-id="' + id + '"><h5>' + esc(it.title) + '</h5>' + (it.text ? '<p>' + esc(it.text) + '</p>' : '') + thumb + (open ? '<div class="u-opts">' + opts + '</div>' : res) + '</div>';
  }

  // ---------- the steps Lightning takes: folded (Storm, 4 Nov 2026: "This should be collapsed by default cause this is annoying") ----------
  // Consecutive activity items (the tool lines between two messages, a note or a card) are ONE row with a chevron and a few words ("Looked in 2 folders, read 4 files", "Used 6
  // tools", or the step's own words when there is just one); the newest step shows with a spinner while it runs; a failed step puts a red mark and "1 failed" in the row. The
  // list of steps opens only on a click (one line each, a long line shortened in the middle, the full path in the tooltip) and each row's open or closed state is remembered
  // while the page lives (U.grpOpen), so a new step never closes a row he opened.
  const midClip = (s, max) => { s = String(s || ''); if (s.length <= max) return s; const head = Math.ceil((max - 1) * 0.45), tail = max - 1 - head; return s.slice(0, head).trimEnd() + '…' + s.slice(s.length - tail).trimStart(); };
  const plural = (n, one, many) => n + ' ' + (n === 1 ? one : many);
  // what a step was, from the tool and the action the host names ("act"); anything else is just "a tool"
  function actKind(it) {
    const tool = String(it.tool || ''), act = String(it.act || '').toLowerCase();
    if (tool === 'pc_files') {
      if (act === 'list') return 'folder';
      if (act === 'read') return 'file';
      if (act === 'search') return 'search';
      if (act === 'info') return 'look';
      if (['write', 'copy', 'move', 'mkdir', 'delete'].indexOf(act) >= 0) return 'change';
    } else if (tool === 'pc_run') {
      return 'run';
    } else if (tool === 'evo_notes') {
      return act === 'search' ? 'search' : act === 'read' ? 'note' : act ? 'change' : 'other';
    } else if (it.sandbox) {
      if (tool === 'read') return 'file';
      if (tool === 'glob' || tool === 'grep') return 'search';
      if (tool === 'write' || tool === 'edit') return 'change';
    }
    return 'other';
  }
  const KIND_PHRASE = {
    folder: n => 'looked in ' + plural(n, 'folder', 'folders'), file: n => 'read ' + plural(n, 'file', 'files'), note: n => 'read ' + plural(n, 'note', 'notes'),
    search: n => 'ran ' + plural(n, 'search', 'searches'), look: n => 'looked at ' + plural(n, 'item', 'items'), change: n => 'made ' + plural(n, 'change', 'changes'),
    run: n => 'ran ' + plural(n, 'command', 'commands'),
  };
  const KIND_ORDER = ['folder', 'file', 'note', 'search', 'look', 'change', 'run'];
  // the words of a folded row: { text, running, failed }
  function groupSummary(items) {
    const n = items.length, failed = items.filter(i => i.state === 'err').length, running = items.some(i => i.state === 'run' || i.state === 'wait');
    const label = i => (i.sandbox ? i.tool + ': ' : '') + String(i.text || '');
    let text;
    if (running) text = oneLine(label(items[n - 1]), 84) + (n > 1 ? ' · ' + plural(n, 'step', 'steps') : '');
    else if (n === 1) text = oneLine(label(items[0]), 84);
    else {
      const kinds = items.map(actKind), counts = {};
      kinds.forEach(k => { counts[k] = (counts[k] || 0) + 1; });
      const used = KIND_ORDER.filter(k => counts[k]);
      if (!kinds.some(k => k === 'other') && used.length <= 3) {
        const s = used.map(k => KIND_PHRASE[k](counts[k])).join(', ');
        text = s.charAt(0).toUpperCase() + s.slice(1);
      } else text = 'Used ' + plural(n, 'tool', 'tools');
    }
    return { text, running, failed };
  }
  // one step in the opened list: one line, the middle of a long one left out, no second grey copy of the same words; the tooltip has the whole line, the full path and the result
  function rowHtml(it) {
    const label = (it.sandbox ? String(it.tool || '') + ': ' : '') + String(it.text || '');
    const tip = label + (it.path && label.indexOf(it.path) < 0 ? '\n' + it.path : '') + (it.detail ? '\n' + String(it.detail).slice(0, 240) : '');
    return '<div class="u-act st-' + esc(it.state || 'ok') + (it.sandbox ? ' sb' : '') + '" data-id="' + esc(it.id) + '" title="' + esc(tip) + '"><span class="u-dot"></span><span class="u-act-t">' + esc(midClip(label, 76)) + '</span></div>';
  }
  function groupHeadHtml(items, open) {
    const s = groupSummary(items);
    return '<button class="u-grp-h st-' + (s.running ? 'run' : s.failed ? 'err' : 'ok') + '" data-uno="grp" data-grp="' + esc(items[0].id) + '" aria-expanded="' + (open ? 'true' : 'false') + '" title="' + (open ? 'Hide the steps' : 'Show the steps') + '">' +
      '<span class="u-chev" aria-hidden="true">›</span>' + (s.running ? '<span class="u-spin" aria-hidden="true"></span>' : '') + '<span class="u-grp-s">' + esc(s.text) + '</span>' +
      (s.failed ? '<span class="u-grp-x"><i></i>' + s.failed + ' failed</span>' : '') + '</button>';
  }
  function groupHtml(items) {
    const open = U.grpOpen.has(items[0].id);
    return '<div class="u-grp' + (open ? ' open' : '') + '" data-grp="' + esc(items[0].id) + '">' + groupHeadHtml(items, open) + '<div class="u-grp-list">' + items.map(rowHtml).join('') + '</div></div>';
  }
  // the run of steps that begins with this item (the items after it, up to a message, a note or a card)
  function groupItems(firstId) {
    const i = U.items.findIndex(x => x.id === firstId), out = [];
    if (i < 0) return out;
    for (let k = i; k < U.items.length && U.items[k].t === 'activity'; k++) out.push(U.items[k]);
    return out;
  }
  const groupEl = firstId => { const w = $('#uno-wrap'); return w ? Array.from(w.querySelectorAll('.u-grp')).find(g => g.dataset.grp === firstId) || null : null; };
  function refreshGroup(el) {
    if (!el) return;
    const items = groupItems(el.dataset.grp);
    if (!items.length) return;
    const open = U.grpOpen.has(el.dataset.grp), head = el.querySelector('.u-grp-h');
    el.classList.toggle('open', open);
    if (head) head.outerHTML = groupHeadHtml(items, open);
  }
  // every item, the steps in folded rows
  function itemsHtml(list) {
    let out = '', run = [];
    const flush = () => { if (run.length) { out += groupHtml(run); run = []; } };
    list.forEach(it => { if (it.t === 'activity') run.push(it); else { flush(); out += itemHtml(it); } });
    flush();
    return out;
  }

  function itemHtml(it) {
    const id = esc(it.id);
    switch (it.t) {
      case 'user': {
        // pictures he sent: the small previews first (the host keeps those, never the pictures), then his words
        const imgs = Array.isArray(it.images) ? it.images : [];
        const pics = imgs.length ? '<div class="u-imgs">' + imgs.map(b => b ? '<img alt="A picture you sent" src="data:image/jpeg;base64,' + esc(b) + '">' : '<span class="u-imgx">picture</span>').join('') + '</div>'
          : it.imageCount ? '<div class="u-imgs"><span class="u-imgx">' + esc(it.imageCount) + (it.imageCount === 1 ? ' picture' : ' pictures') + '</span></div>' : '';
        return '<div class="u-msg me" data-id="' + id + '"><div class="u-bub' + (it.text ? '' : ' pics-only') + '">' + pics + (it.text ? esc(it.text) : '') + '</div></div>';
      }
      case 'agent': return '<div class="u-msg ai" data-id="' + id + '"><div class="u-bub md">' + md(it.text) + '</div></div>';
      case 'activity': return rowHtml(it);
      case 'notice': return '<div class="u-note lvl-' + esc(it.level || 'info') + '" data-id="' + id + '">' + (it.title ? '<b>' + esc(it.title) + '</b>' : '') + esc(it.text) + '</div>';
      case 'card': return cardHtml(it);
    }
    return '';
  }

  function heroHtml() {
    return '<div class="u-hero"><canvas data-orb="1" aria-hidden="true"></canvas><h2>Hi Storm. I’m Lightning.</h2>' +
      '<p>I’m always here. Ask me anything, hand me a job, or let me look after your To do list. I’ll bring you what needs you, and ask before I do anything on your PC.</p>' +
      '<div class="u-ex"><button data-uno="ex">What is open on my To do list?</button><button data-uno="ex">Search my notes for Squall</button><button data-uno="ex">Look at the Starx PC and tell me what is on it</button></div></div>';
  }

  function setBody(mode) {
    const w = $('#uno-wrap');
    if (!w) return;                 // the screen is not built yet: open() renders everything the page knows once it is
    if (U.body === mode) return;
    U.body = mode;
    if (mode === 'setup') w.innerHTML = '<div class="u-setup">' + setupHtml() + '</div>';
    else if (mode === 'hero') w.innerHTML = heroHtml();
    else w.innerHTML = itemsHtml(U.items);
    syncSend();
    if (mode === 'messages') scrollDown(true);
    startFrames();
  }

  function scrollDown(force) {
    const s = $('#uno-stream');
    if (s && (force || U.stick)) { s.style.scrollBehavior = force ? 'auto' : ''; s.scrollTop = s.scrollHeight; }
  }

  function visibleItem(it) { return it && ['user', 'agent', 'activity', 'notice', 'card'].indexOf(it.t) >= 0; }

  function addItem(it) {
    if (!it || !it.id || U.byId.has(it.id) || !visibleItem(it)) return;
    U.items.push(it); U.byId.set(it.id, it);
    if (U.items.length > 400) { const old = U.items.shift(); U.byId.delete(old.id); }
    if (it.t === 'agent') {
      U.speakUntil = Date.now() + 2600;
      // what Lightning says in the turn of a wake-up (the host flags every text of that turn): the bubble by the dot shows the latest one, each replacing the one before
      // (with tools it may narrate first and say the useful line last), under the dot when this screen is open and beside the Uno button when it is closed
      if (it.wake) { U.lastActive = Date.now(); whisper(oneLine(it.text, 150)); }
    }
    if (needsSetup(U.status) || U.previewSetup) { renderFeed(); return; }
    if (U.body !== 'messages') { setBody('messages'); }
    else if (it.t === 'activity') {
      // a step joins the run before it (one folded row, whatever its open or closed state), or begins a new row
      const prev = U.items[U.items.length - 2];
      let k = U.items.length - 1;
      while (k > 0 && U.items[k - 1].t === 'activity') k--;
      const g = prev && prev.t === 'activity' ? groupEl(U.items[k].id) : null;
      if (g) { g.querySelector('.u-grp-list').insertAdjacentHTML('beforeend', rowHtml(it)); refreshGroup(g); }
      else $('#uno-wrap').insertAdjacentHTML('beforeend', groupHtml([it]));
      scrollDown(false);
    }
    else { $('#uno-wrap').insertAdjacentHTML('beforeend', itemHtml(it)); scrollDown(false); }
    renderFeed();
  }

  function patchItem(id, patch) {
    const it = U.byId.get(id);
    if (!it) return;
    Object.assign(it, patch);
    if (it.t === 'activity') {      // a step changed (its words, its result, done or failed): its row and the folded row it is in are drawn again, the open or closed state stays
      const row = $$('#uno-wrap .u-act').find(r => r.dataset.id === id);
      if (row) { const g = row.closest('.u-grp'); row.outerHTML = rowHtml(it); refreshGroup(g); }
      return;
    }
    const html = itemHtml(it);
    $$('#uno [data-id="' + id.replace(/"/g, '') + '"]').forEach(n => { if (n.closest('#uno-feed')) return; n.outerHTML = html; });
    renderFeed();
  }

  // ---------- the side: what needs you, and the computer ----------
  function renderFeed() {
    const feed = $('#uno-feed');
    if (!feed) return;
    const rows = [];
    U.items.forEach(it => { if (it.t === 'card' && it.state === 'open') rows.push(cardHtml(it)); });
    U.items.forEach(it => {
      if (it.t === 'notice' && it.level === 'needs' && !U.dismissed.has(it.id))
        rows.push('<div class="u-fi"><b>' + esc(it.title || 'Needs you') + '</b>' + esc(it.text) + '<br><button data-uno="dismiss" data-id="' + esc(it.id) + '">Got it</button></div>');
    });
    const s = st0();
    if (s === 'budget') rows.push('<div class="u-fi"><b>Paused at the spending cap</b>Lightning stopped at ' + money(U.status.budgetCents) + ' for this session.<br><button data-uno="raise">Raise it by $5.00</button></div>');
    if (s === 'error' && U.status.error) rows.push('<div class="u-fi"><b>A problem</b>' + esc(U.status.error) + '<br><button data-uno="settings">Open settings</button></div>');
    feed.innerHTML = rows.length ? rows.join('') : '<div class="u-empty">Nothing needs you right now.</div>';
    const cnt = $('#uno-count');
    if (cnt) { cnt.textContent = String(rows.length); cnt.classList.toggle('on', rows.length > 0); }
    const b = $('#btn-uno');
    if (b) b.classList.toggle('needs', rows.length > 0);
  }

  function renderComputer() {
    const root = $('#uno-computer');
    if (!root) return;
    const g = stg();
    const desk = g.desktop === 'on' || g.desktop === 'ask' || g.desktop === 'auto' ? 'on' : 'off';   // (an older host may still say ask or auto: both mean on now)
    root.innerHTML =
      '<h4>Computer</h4>' +
      '<div class="u-screen' + (U.screen ? ' has' : '') + '" id="uno-screen"><img alt="What Lightning sees" ' + (U.screen ? 'src="data:image/jpeg;base64,' + U.screen.jpeg + '"' : '') + '><div class="u-none">Lightning has not used a screen yet.<br>Ask it to look at one.</div><div class="u-live" id="uno-live">' + esc(U.screen ? U.screen.text : '') + '</div></div>' +
      '<ul class="u-clog" id="uno-clog">' + U.clog.map(l => '<li>' + esc(l) + '</li>').join('') + '</ul>' +
      '<div class="u-toggle"><div>The Starx PC<small>Squall’s own virtual computer. Isolated: nothing in it can touch your PC.</small></div><button class="u-sw' + (g.starx !== false ? ' on' : '') + '" data-uno="starx" role="switch" aria-checked="' + (g.starx !== false) + '" title="Let Uno use the Starx PC"></button></div>' +
      '<div class="u-toggle"><div>Your own screen<small>Off unless you turn it on. When it is On, Lightning clicks, types and presses keys on your screen without asking you first, each time. A bar with a Stop button shows while it works (Ctrl+Alt+X stops it too). What it sees goes to Anthropic.</small></div></div>' +
      '<div class="u-seg' + (desk === 'on' ? ' warn' : '') + '" id="uno-desk"><button data-uno="desk" data-mode="off" class="' + (desk === 'off' ? 'on' : '') + '">Off</button><button data-uno="desk" data-mode="on" class="' + (desk === 'on' ? 'on' : '') + '">On</button></div>' +
      '<button class="u-bigstop" data-uno="stop" title="Stops Lightning, answers every question with no, and lets go of the screen">Stop everything</button>';
  }

  function computerEvent(m) {
    const who = m.target === 'desktop' ? 'Your screen' : 'Starx PC';
    if (m.phase === 'shot' && m.jpeg) {
      U.screen = { jpeg: m.jpeg, text: who + ' · ' + (m.text || '') };
      const sc = $('#uno-screen');
      if (sc) { sc.classList.add('has'); const im = $('img', sc); im.src = 'data:image/jpeg;base64,' + m.jpeg; const lv = $('#uno-live'); if (lv) lv.textContent = U.screen.text; }
    } else if (m.phase === 'act') {
      pushLog(who + ': ' + (m.text || ''));
    }
  }
  function pushLog(line) {
    U.clog.unshift(line); U.clog = U.clog.slice(0, 6);
    const ul = $('#uno-clog');
    if (ul) ul.innerHTML = U.clog.map(l => '<li>' + esc(l) + '</li>').join('');
  }

  // ---------- setup and settings ----------
  function setupHtml() {
    const st = U.status || {}, g = st.settings || {};
    const keyOk = !!st.hasKey, idsOk = !!st.configured;
    return '<canvas data-orb="1" style="width:112px;height:112px;margin:-12px auto -14px;display:block" aria-hidden="true"></canvas><h2>Let’s set Uno up</h2>' +
      '<p>This is Lightning, your Managed Agent in the Claude Console, living in Squall. It needs three things from you. Squall keeps the key encrypted for your Windows account and sends it only to api.anthropic.com. I never see it.</p>' +
      connectionHtml(st, g, keyOk, idsOk);
  }

  function connectionHtml(st, g, keyOk, idsOk) {
    return '<div class="u-step' + (keyOk ? ' ok' : '') + '"><h3><span>' + (keyOk ? '✓' : '1') + '</span>Your API key</h3>' +
      '<p>Create a key in the Claude Console (Settings → API keys; choose the Default workspace, where Lightning lives), copy it, and paste it here. It is stored encrypted on this PC. Or set the user variable <b>SQUALL_UNO_KEY</b> yourself.</p>' +
      '<div class="u-field"><label for="uno-key">API key</label><input id="uno-key" type="password" autocomplete="off" spellcheck="false" placeholder="' + (keyOk ? esc(st.keyInfo || 'key set') : 'sk-ant-…') + '"></div>' +
      '<div class="u-btns"><button class="u-btn" data-uno="savekey">Save key</button><button class="u-btn ghost" data-uno="console">Open the Console</button>' + (keyOk && st.keyInfo && st.keyInfo.indexOf('stored') >= 0 ? '<button class="u-btn ghost" data-uno="clearkey">Remove the key</button>' : '') + '</div>' +
      '<div class="u-line ' + (keyOk ? 'good' : '') + '" id="uno-keyline">' + esc(U.line.key || (keyOk ? 'Key: ' + (st.keyInfo || 'set') : '')) + '</div></div>' +
      '<div class="u-step' + (idsOk ? ' ok' : '') + '"><h3><span>' + (idsOk ? '✓' : '2') + '</span>Lightning’s ids</h3>' +
      '<p>Filled in from your Console. Change them only if you use another agent. The agent id (agent_…) is on its page, the environment id (env_…) under Environments, the workspace id (wrkspc_…) under Settings → Workspaces. Uno sends the workspace id with every call, which a key that is not tied to one workspace needs.</p>' +
      '<div class="u-field"><label for="uno-agent">Agent id</label><input id="uno-agent" type="text" spellcheck="false" autocomplete="off" value="' + esc(g.agentId || '') + '" placeholder="agent_…"></div>' +
      '<div class="u-field"><label for="uno-env">Environment id</label><input id="uno-env" type="text" spellcheck="false" autocomplete="off" value="' + esc(g.environmentId || '') + '" placeholder="env_…"></div>' +
      '<div class="u-field"><label for="uno-ws">Workspace id</label><input id="uno-ws" type="text" spellcheck="false" autocomplete="off" value="' + esc(g.workspaceId || '') + '" placeholder="wrkspc_…"></div>' +
      '<div class="u-btns"><button class="u-btn" data-uno="saveids">Save</button></div></div>' +
      '<div class="u-step"><h3><span>3</span>Check it works</h3><p>This asks Anthropic for Lightning’s details. It costs nothing.</p>' +
      '<div class="u-btns"><button class="u-btn ghost" data-uno="test">Test the connection</button></div><div class="u-line" id="uno-testline">' + esc(U.line.test) + '</div></div>';
  }

  // the wake-ups section of the settings: which of the three triggers are on, the set times (up to 6), whether Lightning itself is asked, and how long away is "a long while"
  const timeRowHtml = v => '<div class="u-trow"><input type="time" class="uno-wtime" value="' + esc(v) + '"><button type="button" class="u-x" data-uno="rmtime" title="Take this time out">×</button></div>';
  function wakeHtml(g) {
    const times = Array.isArray(g.wakeTimes) ? g.wakeTimes : [];
    const wr = (U.status && U.status.wakeRules) || {};      // the host's numbers (UnoWake.cs), so the words here are never out of date
    const rules = 'At most one every ' + (wr.gapSeconds || 60) + ' seconds, one coming-back every ' + (wr.focusGapMinutes || 10) + ' minutes and ' + (wr.dailyCap || 100) + ' a day; none once the session has used ' + (wr.costPercent || 85) + '% of its cap, while Lightning is busy, while a question waits for you, or after you pressed Stop.';
    const longAway = g.wakeAwayMinutes || 30;
    return '<div class="u-step"><h3><span>☀</span>Wake-ups</h3>' +
      '<p>The dot sleeps while you are in another window. It always wakes (a ring and a glow, which cost nothing) when you come back to Squall, when you start typing here, and at the times you set. <b>Lightning itself is asked only when that is worth a model turn</b>, because every ask costs money: at the times you set; when you come back after ' + longAway + ' minutes or more away; or when something NEW needs you since it last spoke (a new To do item that waits for you, a new note). <b>Typing only wakes the dot: it never asks Lightning.</b> When it is asked, Lightning writes one short line in a bubble by the dot, only about what is new, and it may stay silent when it has nothing new to say. ' + esc(rules) + ' Typing is only watched in this box, never anywhere else.</p>' +
      '<label class="u-check"><input type="checkbox" id="uno-wf"' + (g.wakeFocus !== false ? ' checked' : '') + '> When I come back to Squall (the dot wakes; Lightning is asked only if I was away long enough, or something new needs me)</label>' +
      '<label class="u-check"><input type="checkbox" id="uno-wt"' + (g.wakeTyping !== false ? ' checked' : '') + '> When I start typing here (the dot wakes; Lightning is never asked)</label>' +
      '<div class="u-field"><label>At these times (Squall must be open; up to 6; each once a day, within half an hour of the time)</label><div id="uno-wtimes">' + times.map(timeRowHtml).join('') + '</div>' +
      '<div class="u-btns"><button type="button" class="u-btn ghost" id="uno-addtime" data-uno="addtime"' + (times.length >= 6 ? ' disabled' : '') + '>Add a time</button></div></div>' +
      '<label class="u-check"><input type="checkbox" id="uno-wa"' + (g.wakeAsk !== false ? ' checked' : '') + '> Let Lightning itself write the line when it is asked. Off: the dot only wakes, with no words at all (Squall never makes up a line for it)</label>' +
      '<div class="u-field"><label for="uno-wm">How many minutes away counts as a long while: when I come back after that, Lightning is asked even if nothing new needs me, and so is it at the times above, and it looks at my To do list first (a little slower, a little more). A quicker return asks only when something new needs me, and then it is one quick line with no tools</label><input id="uno-wm" type="number" min="1" max="1440" value="' + (g.wakeAwayMinutes || 30) + '"></div>' +
      '<div class="u-btns"><button class="u-btn" data-uno="savewake">Save</button></div><div class="u-line" id="uno-wakeline"></div></div>';
  }
  function sheetHtml() {
    const st = U.status || {}, g = st.settings || {};
    const allow = (g.allow || []).map(k => '<div class="u-allow"><span>' + esc(k.replace(':', ' → ')) + '</span><button data-uno="forget" data-key="' + esc(k) + '">Forget</button></div>').join('') || '<div class="u-empty">Nothing yet. When a question card says “Always allow”, it lands here.</div>';
    return '<h3 class="u-sheet-title">Uno settings <button class="u-ibtn" data-uno="sheetclose" title="Close (Esc)">✕</button></h3>' +
      connectionHtml(st, g, !!st.hasKey, !!st.configured) +
      '<div class="u-step"><h3><span>⚙</span>Spending cap and morning brief</h3>' +
      '<div class="u-field"><label for="uno-budget">Cap per session, in dollars (Lightning pauses when it is reached)</label><input id="uno-budget" type="number" min="0.5" max="1000" step="0.5" value="' + ((g.budgetCents || 500) / 100) + '"></div>' +
      '<div class="u-field"><label for="uno-brief">Morning brief at (empty = none; Squall must be open)</label><input id="uno-brief" type="time" value="' + esc(g.briefAt || '') + '"></div>' +
      '<div class="u-btns"><button class="u-btn" data-uno="savemore">Save</button></div></div>' +
      wakeHtml(g) +
      '<div class="u-step"><h3><span>✓</span>Always allowed</h3>' + allow + '</div>' +
      '<div class="u-step"><h3><span>↻</span>Fresh start</h3><p>Lightning remembers one long conversation here. A fresh start opens a new session (the old one stays in your Console) and clears this screen.</p>' +
      '<div class="u-btns"><button class="u-btn ghost" data-uno="newsession">Start a fresh session</button></div></div>';
  }

  // the settings: a floating dialog in the middle of the window (Storm, 4 Nov 2026, 16:19: "I don't like the Uno settings being on the right. Make it floating in the middle").
  // Open: the keyboard goes into it; closed (the backdrop, Esc or the cross): it goes back to the gear.
  function sheet(on) {
    const was = U.sheet;
    U.sheet = on;
    const el = $('#uno');
    if (!el) return;
    el.classList.toggle('sheet', on);
    const box = $('#uno-sheet');
    if (on) {
      box.innerHTML = sheetHtml(); box.scrollTop = 0;
      box.focus({ preventScroll: true });
      setTimeout(() => { if (U.sheet && !box.contains(document.activeElement)) box.focus({ preventScroll: true }); }, 40);
    } else if (was) {
      const gear = $('#uno .u-head [data-uno="settings"]');
      if (gear) gear.focus({ preventScroll: true });
    }
  }

  // ---------- header, composer ----------
  const CHIP = {
    needs_setup: ['Not set up', 'setup'], connecting: ['Connecting…', 'connecting'], ready: ['Ready', ''], working: ['Thinking…', 'working'], needs_you: ['Needs you', 'needs'],
    budget: ['Paused at the cap', 'budget'], offline: ['Reconnecting…', 'offline'], error: ['Problem', 'error'], off: ['Off', 'setup'],
  };
  function renderHead() {
    const chip = $('#uno-chip');
    if (!chip) return;
    const s = st0(), st = U.status || {};
    const cls = (CHIP[s] || [s, ''])[1];
    chip.className = 'u-chip ' + cls;
    $('span', chip).textContent = chipWords();
    chip.title = st.error || '';
    const cost = $('#uno-cost');
    if (cost) cost.textContent = st.session ? money(st.costCents) + ' of ' + money(st.budgetCents) : '';
    const el = $('#uno');
    if (el) el.classList.toggle('working', st.running != null ? !!st.running : s === 'working');   // a turn waiting for my answer is still running: Stop stays
  }
  function syncSend() {
    const b = $('#uno-send'), ta = $('#uno-in');
    if (!b || !ta) return;
    const blocked = needsSetup(U.status) || U.previewSetup || st0() === 'budget';
    b.disabled = blocked || (!ta.value.trim() && !U.pics.length);   // words or a picture is enough
    ta.disabled = false;
    ta.placeholder = needsSetup(U.status) ? 'Finish the setup above first…' : st0() === 'budget' ? 'Lightning is paused at its cap. Raise it on the right.' : 'Message Lightning…';
  }

  function renderAll() {
    renderHead(); renderFeed(); syncSend();
    const want = (needsSetup(U.status) || U.previewSetup) ? 'setup' : (U.items.some(visibleItem) ? 'messages' : 'hero');
    const wrap = $('#uno-wrap');
    if (want !== U.body || (wrap && !wrap.firstChild)) { U.body = ''; setBody(want); }   // an empty chat area is always drawn again: the welcome, the setup or the messages
  }

  // ---------- events from the host ----------
  function onEvent(m) {
    switch (m.kind) {
      case 'status': {
        const was = needsSetup(U.status);
        U.status = m.status;
        if (m.status && (m.status.running || m.status.state === 'working')) A.seen.working = true;   // a busy moment between two animation frames still counts (a starved PC skips frames: 30 Nov)
        renderHead();
        if (was !== needsSetup(U.status)) renderAll(); else { renderFeed(); syncSend(); }
        if (U.open && !U.sheet) renderComputerIfChanged();
        break;
      }
      case 'item': addItem(m.item); break;
      case 'update': patchItem(m.id, m.patch || {}); break;
      case 'speak': U.speakUntil = Date.now() + 2600; break;
      case 'computer': computerEvent(m); break;
      case 'wake': wakeFromHost(m); break;
    }
  }
  let lastCompKey = '';
  function renderComputerIfChanged() {
    const g = stg(), key = [g.starx, g.desktop].join('|');
    if (key !== lastCompKey) { lastCompKey = key; renderComputer(); }
  }

  async function refresh() {
    try {
      const h = await call({ do: 'history' });
      U.status = h.status;
      U.items = []; U.byId = new Map();
      (h.items || []).forEach(it => { if (visibleItem(it) && it.id && !U.byId.has(it.id)) { U.items.push(it); U.byId.set(it.id, it); } });
      if (U.built) { renderAll(); renderComputerIfChanged(); } else renderFeed();
    } catch (e) { /* not in the Squall app, or the host is still starting */ }
  }

  // ---------- pictures ----------
  // Storm, 4 Nov 2026: "Also I can't send screenshots in Uno yet." Up to 4 pictures a message: pasted into the box, dropped on the screen, or picked with the
  // attach button. Each is redrawn on a canvas on a white background as a JPEG of at most 1568 px on the long side (never enlarged; this is what goes to
  // Lightning) and as a 240 px preview (what the chat keeps). The host checks them again before anything leaves this PC.
  function hintNote(text) {
    const h = $('#uno-hint');
    if (!h) return;
    h.textContent = text; h.classList.add('warn');
    clearTimeout(U.hintTimer);
    U.hintTimer = setTimeout(() => { h.textContent = HINT; h.classList.remove('warn'); }, 4500);
  }
  const splitDataUrl = url => String(url || '').replace(/^data:[^,]*,/, '');
  async function loadBitmap(blob) {
    if (window.createImageBitmap) { try { return await createImageBitmap(blob); } catch (e) { /* the old way below */ } }
    return await new Promise((res, rej) => {
      const u = URL.createObjectURL(blob), im = new Image();
      im.onload = () => { URL.revokeObjectURL(u); res(im); };
      im.onerror = () => { URL.revokeObjectURL(u); rej(new Error('not a picture')); };
      im.src = u;
    });
  }
  function drawJpeg(src, w, h, q) {
    const cv = document.createElement('canvas');
    cv.width = w; cv.height = h;
    const g = cv.getContext('2d');
    g.fillStyle = '#ffffff'; g.fillRect(0, 0, w, h);        // white behind a see-through picture: a JPEG has no see-through
    g.imageSmoothingQuality = 'high';
    g.drawImage(src, 0, 0, w, h);
    return splitDataUrl(cv.toDataURL('image/jpeg', q));
  }
  async function shrinkPicture(blob) {
    const bm = await loadBitmap(blob);
    const w0 = bm.width || bm.naturalWidth, h0 = bm.height || bm.naturalHeight;
    if (!w0 || !h0) throw new Error('not a picture');
    let size = fitSize(w0, h0, PIC_MAX), data = '';
    for (const q of [0.9, 0.8, 0.7, 0.6, 0.5]) {                // the host takes 4.5 million characters at most; aim under 4 million
      data = drawJpeg(bm, size.w, size.h, q);
      if (data.length <= 4000000) break;
      if (q === 0.5) { size = fitSize(size.w, size.h, Math.round(Math.max(size.w, size.h) * 0.75)); data = drawJpeg(bm, size.w, size.h, 0.7); }
    }
    const ts = fitSize(w0, h0, THUMB_MAX), thumb = drawJpeg(bm, ts.w, ts.h, 0.7);
    if (bm.close) { try { bm.close(); } catch (e) { } }
    return { mime: 'image/jpeg', data, thumb, w: size.w, h: size.h };
  }
  function renderPics() {
    const box = $('#uno-pics');
    if (box) {
      box.innerHTML = U.pics.map(p => '<div class="u-pic"><img alt="A picture to send" src="data:image/jpeg;base64,' + esc(p.thumb) + '"><button type="button" data-uno="rmpic" data-pid="' + esc(p.id) + '" title="Take this picture out">×</button></div>').join('');
      box.classList.toggle('on', U.pics.length > 0);
    }
    syncSend();
  }
  async function addFiles(list) {
    const files = Array.from(list || []);
    let refused = '';
    for (const f of files) {
      if (!f || !/^image\//.test(f.type || '')) { refused = 'That file is not a picture.'; continue; }
      if (U.pics.length + U.picBusy >= MAX_PICS) { refused = 'Up to ' + MAX_PICS + ' pictures per message.'; continue; }
      U.picBusy++;
      try { const p = await shrinkPicture(f); p.id = 'pic' + (++U.picSeq); U.pics.push(p); }
      catch (e) { refused = 'That file is not a picture.'; }
      finally { U.picBusy--; }
      renderPics();
    }
    if (refused) hintNote(refused);
    syncSend();
  }

  // ---------- doing things ----------
  async function send(textArg) {
    const ta = $('#uno-in');
    const text = (textArg != null ? textArg : ta.value).trim();
    const pics = textArg != null ? [] : U.pics.slice();         // the example buttons send words only
    if ((!text && !pics.length) || needsSetup(U.status)) return;
    if (U.picBusy > 0) { hintNote('One moment: a picture is still being made ready.'); return; }
    if (textArg == null) { ta.value = ''; ta.style.height = 'auto'; U.pics = []; renderPics(); }
    syncSend();
    U.stick = true;
    const giveBack = () => { if (textArg == null) { if (!ta.value) ta.value = text; if (!U.pics.length) U.pics = pics; renderPics(); } };   // a message that did not go through is not lost
    try {
      const r = await call({ do: 'send', text, images: pics.map(p => ({ mime: p.mime, data: p.data, thumb: p.thumb })) });
      if (r && r.ok === false) { pageNote('error', r.error || 'That did not go through.'); giveBack(); }
    } catch (e) { pageNote('error', e.message); giveBack(); }
  }
  function pageNote(level, text) { addItem({ id: 'p' + Date.now().toString(36) + Math.random().toString(36).slice(2, 5), t: 'notice', level, text }); }

  function setLine(which, text, cls) {
    U.line[which] = text;
    const el = $(which === 'key' ? '#uno-keyline' : '#uno-testline');
    if (el) { el.textContent = text; el.className = 'u-line ' + (cls || ''); }
  }
  function field(id) { const e = $('#' + id); return e ? e.value : ''; }

  async function onClick(e) {
    const t = e.target.closest('[data-uno]');
    if (!t) return;
    const act = t.dataset.uno;
    switch (act) {
      case 'close': close(); break;
      case 'side': $('#uno').classList.toggle('side'); break;
      case 'settings': sheet(true); break;
      case 'sheetclose': sheet(false); break;
      case 'grp': {
        const first = t.dataset.grp, el = t.closest('.u-grp');
        if (U.grpOpen.has(first)) U.grpOpen.delete(first); else U.grpOpen.add(first);
        refreshGroup(el);
        if (el && U.grpOpen.has(first)) el.scrollIntoView({ block: 'nearest', behavior: 'instant' });   // the opened list is in view, not below the edge
        break;
      }
      case 'send': send(); break;
      case 'ex': send(t.textContent); break;
      case 'attach': { const f = $('#uno-file'); if (f) f.click(); break; }
      case 'rmpic': U.pics = U.pics.filter(p => p.id !== t.dataset.pid); renderPics(); break;
      case 'addtime': {
        const box = $('#uno-wtimes');
        if (box && $$('.uno-wtime', box).length < 6) { box.insertAdjacentHTML('beforeend', timeRowHtml('09:00')); const b = $('#uno-addtime'); if (b) b.disabled = $$('.uno-wtime', box).length >= 6; }
        break;
      }
      case 'rmtime': { const row = t.closest('.u-trow'); if (row) row.remove(); const b = $('#uno-addtime'); if (b) b.disabled = false; break; }
      case 'savewake': {
        const line = $('#uno-wakeline');
        try {
          const times = $$('.uno-wtime').map(i => i.value).filter(v => /^\d\d:\d\d$/.test(v));
          await call({ do: 'setConfig', wakeFocus: $('#uno-wf').checked, wakeTyping: $('#uno-wt').checked, wakeAsk: $('#uno-wa').checked, wakeAwayMinutes: parseInt(field('uno-wm') || '30', 10), wakeTimes: times });
          if (line) { line.textContent = 'Saved.'; line.className = 'u-line good'; }
        } catch (x) { if (line) { line.textContent = x.message; line.className = 'u-line bad'; } }
        break;
      }
      case 'stop': try { await call({ do: 'stop' }); } catch (x) { pageNote('error', x.message); } break;
      case 'decide': try { await call({ do: 'decide', id: t.dataset.card, choice: t.dataset.choice }); } catch (x) { pageNote('error', x.message); } break;
      case 'dismiss': U.dismissed.add(t.dataset.id); saveDismissed(); renderFeed(); break;
      case 'raise': try { const r = await call({ do: 'raiseBudget', cents: 500 }); if (r && r.ok === false) pageNote('error', r.error); } catch (x) { pageNote('error', x.message); } break;
      case 'console': try { await rpc('openExternal', { url: 'https://platform.claude.com/settings/keys' }); } catch (x) { } break;
      case 'savekey': {
        const inp = $('#uno-key'), v = inp ? inp.value.trim() : '';
        if (!v) { setLine('key', 'Paste the key first.', 'bad'); break; }
        try {
          const r = await call({ do: 'setKey', key: v });
          if (inp) inp.value = '';   // the key is in the host now; it is not kept here
          if (r && r.ok) setLine('key', 'Saved. Key: ' + (r.keyInfo || 'stored'), 'good'); else setLine('key', (r && r.error) || 'Could not save the key.', 'bad');
        } catch (x) { if (inp) inp.value = ''; setLine('key', x.message, 'bad'); }
        break;
      }
      case 'clearkey': try { await call({ do: 'clearKey' }); setLine('key', 'Key removed.', ''); if (U.sheet) $('#uno-sheet').innerHTML = sheetHtml(); } catch (x) { setLine('key', x.message, 'bad'); } break;
      case 'saveids': try { await call({ do: 'setConfig', agentId: field('uno-agent'), environmentId: field('uno-env'), workspaceId: field('uno-ws') }); setLine('test', 'Saved.', 'good'); } catch (x) { setLine('test', x.message, 'bad'); } break;
      case 'savemore': try { await call({ do: 'setConfig', budgetCents: Math.round(parseFloat(field('uno-budget') || '5') * 100), briefAt: field('uno-brief') }); sheet(false); renderComputer(); } catch (x) { pageNote('error', x.message); } break;
      case 'test': {
        setLine('test', 'Asking Anthropic…', '');
        try {
          // a key pasted into the box but not saved yet is saved first (Storm pasted his key and pressed Test: "Paste your API key first.")
          const kin = $('#uno-key'), kv = kin ? kin.value.trim() : '';
          if (kv) {
            const k = await call({ do: 'setKey', key: kv });
            if (kin) kin.value = '';
            if (k && k.ok) setLine('key', 'Saved. Key: ' + (k.keyInfo || 'stored'), 'good');
            else { setLine('key', (k && k.error) || 'Could not save the key.', 'bad'); setLine('test', 'The key was not saved, so nothing was tested.', 'bad'); break; }
          }
          await call({ do: 'setConfig', agentId: field('uno-agent'), environmentId: field('uno-env'), workspaceId: field('uno-ws') });
          const r = await call({ do: 'test' });
          if (r && r.ok) setLine('test', 'Connected: ' + (r.name || 'agent') + (r.model ? ' (' + r.model + ')' : '') + '. Lightning is ready.', 'good'); else setLine('test', (r && r.error) || 'It did not work.', 'bad');
        } catch (x) { setLine('test', x.message, 'bad'); }
        break;
      }
      case 'forget': try { await call({ do: 'forgetAllow', key: t.dataset.key }); if (U.sheet) $('#uno-sheet').innerHTML = sheetHtml(); } catch (x) { } break;
      case 'newsession': try { await call({ do: 'newSession' }); U.items = []; U.byId = new Map(); await call({ do: 'clearView' }); sheet(false); U.body = ''; renderAll(); } catch (x) { pageNote('error', x.message); } break;
      case 'starx': try { await call({ do: 'setConfig', starx: !(stg().starx !== false) }); } catch (x) { pageNote('error', x.message); } break;
      case 'desk': {
        const mode = t.dataset.mode === 'on' ? 'on' : 'off';
        // one dialog, only when it goes from Off to On, and only to tell him what On means (Storm, 4 Nov 2026: switched on, it never asks)
        if (mode === 'on' && (stg().desktop || 'off') === 'off' && !U.confirm(SCREEN_ON_WORDS)) break;
        try { await call({ do: 'setConfig', desktop: mode }); } catch (x) { pageNote('error', x.message); }
        break;
      }
    }
  }

  // ---------- opening and closing ----------
  function open() {
    build();
    U.open = true;
    hideWhisper();                 // a line beside the Uno button is gone once the screen is open
    $('#uno').classList.add('open');
    if (U.status) renderAll();   // what the page already knows shows at once (no blank flash); the history call below brings it up to date
    refresh().then(() => { renderComputerIfChanged(); setTimeout(() => { const ta = $('#uno-in'); if (ta && !U.sheet) ta.focus(); }, 30); });
    startFrames();
  }
  function close() {
    U.open = false; U.sheet = false;
    const el = $('#uno');
    if (el) el.classList.remove('open', 'sheet', 'side');
  }
  document.addEventListener('click', e => { const b = e.target.closest && e.target.closest('#btn-uno'); if (b) { e.preventDefault(); open(); } });

  // ---------- the self-test (called from app.js's selfTest; the host runs a fake Anthropic server and fake screens) ----------
  async function selfTest(ok) {
    const waitFor = async (f, ms) => { const end = Date.now() + (ms || 8000); while (Date.now() < end) { try { const v = f(); if (v) return v; } catch (e) { } await sleep(60); } return null; };
    const cap = name => rpc('capture', { name }).catch(() => { });
    const typeAndSend = async text => { const ta = $('#uno-in'); ta.value = text; ta.dispatchEvent(new Event('input')); $('#uno-send').click(); };
    const agentSays = rx => () => $$('#uno .u-msg.ai .u-bub').some(b => rx.test(b.textContent));
    U.confirmed = [];
    U.confirm = m => { U.confirmed.push(m); return true; };   // a native dialog would hang a test; what it said is kept for the checks
    // the pure orb maths: every number below was worked out again, separately, in Python from Orbit's original formulas (AceChatApp.UnoDot.cs)
    {
      const near = (a, b, e) => Math.abs(a - b) < (e || 1e-5);
      const sim = (L, mood, running, secs, from) => { const n = Math.round(secs * 60), s0 = from || 0; for (let s = 0; s < n; s++) advance(L, (s0 + s) / 60, 1 / 60, mood, running); return s0 + n; };
      const b0 = bar(0, 0, 0, 0), b1 = bar(16, 1, 1, 1), b2 = bar(33, 7.25, 0.42, 0.42);
      ok('uno orb: the bars follow the original three-wave maths (pinned values)', near(b0.h, 0.663690) && near(b0.o, 0.715128) && near(b1.h, 1.379779) && near(b1.o, 0.679752) && near(b2.h, 1.028745) && near(b2.o, 0.715058), JSON.stringify([b0, b1, b2]));
      let lo0 = 9, hi0 = 0, lo1 = 9, hi1 = 0;
      for (let i = 0; i < LOOK.bars; i++) for (let s = 0; s < 400; s++) { const h0 = bar(i, s / 10, 0, 0).h, h1 = bar(i, s / 10, 1, 1).h; lo0 = Math.min(lo0, h0); hi0 = Math.max(hi0, h0); lo1 = Math.min(lo1, h1); hi1 = Math.max(hi1, h1); }
      ok('uno orb: at rest the bars stay short (0.54 to 0.90 of a bar), flat out they run long (1.09 to 2.51)', lo0 >= 0.5359 && hi0 <= 0.8972 && lo1 >= 1.0932 && hi1 <= 2.5095 && hi0 > 0.85 && hi1 > 2.4, JSON.stringify([lo0, hi0, lo1, hi1].map(v => +v.toFixed(4))));
      ok('uno orb: the mood follows what the host says', moodOf('ready', 'idle', false) === 'idle' && moodOf('working', 'think', false) === 'thinking' && moodOf('working', 'tool', false) === 'working' && moodOf('needs_you', 'needs', false) === 'needs' && moodOf('needs_setup', 'idle', false) === 'asleep' && moodOf('off', 'idle', false) === 'asleep' && moodOf('connecting', 'idle', false) === 'thinking' && moodOf('offline', 'idle', false) === 'thinking' && moodOf('budget', 'idle', false) === 'idle' && moodOf('error', 'idle', false) === 'idle');
      ok('uno orb: words arriving beat every other mood (it is answering)', moodOf('ready', 'idle', true) === 'answering' && moodOf('working', 'tool', true) === 'answering');
      ok('uno orb: the ring runs harder the more it does, and the wash is strongest while it answers', LOOK.drive.idle < LOOK.drive.thinking && LOOK.drive.thinking < LOOK.drive.working && LOOK.drive.working < LOOK.drive.answering && LOOK.glow.asleep === 0 && LOOK.glow.answering > LOOK.glow.working && LOOK.glow.working > LOOK.glow.thinking && LOOK.glow.thinking > LOOK.glow.idle && LOOK.glow.idle > 0);
      const L1 = newLook(); sim(L1, 'idle', false, 3);
      ok('uno orb: at rest it settles to a faint wash (0.22) with no sparks and no rings', near(L1.glow, 0.219878) && L1.sparkOn === 0 && L1.energy === 0 && L1.ringAge.every(a => a < 0), JSON.stringify({ glow: L1.glow, spark: L1.sparkOn }));
      const L2 = newLook(); let t2 = sim(L2, 'thinking', true, 2);
      ok('uno orb: thinking for 2 s: the ring runs at 0.42, three sparks are out, the wash is 0.60', near(L2.energy, 0.418959) && near(L2.sparkOn, 0.999665) && L2.sparkN === 3 && near(L2.sparkPhase, 3.0) && near(L2.glow, 0.595957), JSON.stringify({ e: L2.energy, s: L2.sparkOn, n: L2.sparkN, p: L2.sparkPhase, g: L2.glow }));
      sim(L2, 'working', true, 1, t2);
      ok('uno orb: using a tool: five sparks, running quicker (2.8 turns a second against 1.5)', L2.sparkN === 5 && near(L2.sparkPhase, 5.8), JSON.stringify({ n: L2.sparkN, p: L2.sparkPhase }));
      const L3 = newLook(); let rings3 = 0;
      for (let s = 0; s < 180; s++) { advance(L3, s / 60, 1 / 60, 'answering', true); if (L3.lastRing === s / 60) rings3++; }
      ok('uno orb: while its words arrive a ring goes out about every half second (7 in 3 s), two or three of them out at once, never more than four', rings3 === 7 && L3.ringAge.filter(a => a >= 0).length >= 2 && L3.ringAge.filter(a => a >= 0).length <= 3, rings3 + ' / ' + L3.ringAge.filter(a => a >= 0).length);
      sim(L3, 'answering', true, 1, 180);
      ok('uno orb: answering for 4 s: the ring flat out (1.0) and the wash at 0.90', near(L3.energy, 0.999994) && near(L3.glow, 0.899959), JSON.stringify({ e: L3.energy, g: L3.glow }));
      const L4 = newLook(); let rings4 = 0;
      for (let s = 0; s < 300; s++) { advance(L4, s / 60, 1 / 60, 'needs', true); if (L4.lastRing === s / 60) rings4++; }
      ok('uno orb: while it waits for you a ring goes out every 1.5 s (4 in 5 s), calmer than answering', rings4 === 4 && L4.energy === 0 && L4.voice > 0.05 && L4.voice < 0.3, rings4 + ' / ' + L4.voice);
      const L5 = newLook(); sim(L5, 'asleep', false, 3);
      ok('uno orb: asleep it dims (0.9999 after 3 s), with no wash and no halo', near(L5.asleep, 0.999877) && L5.glow === 0 && haloOf(L5, 1) < 0.001, String(L5.asleep));
      const L6 = newLook(); sim(L6, 'thinking', true, 0.5); const ringsBefore = L6.ringAge.filter(a => a >= 0).length;
      advance(L6, 0.5, 1 / 60, 'idle', false);
      ok('uno orb: when a turn ends it bounces once, sends one ring (0.8) and notes the moment for "Done"', ringsBefore === 0 && L6.ringAge.filter(a => a >= 0).length === 1 && L6.ringStr[0] === 0.8 && near(L6.bounceT, 1 / 60) && L6.doneAt === 0.5);
      ok('uno orb: the bounce is a ringing spring: +0.100 at the start, +0.006 after half a second, gone after 1.5 s', near(bounceOf({ bounceT: 0 }), 0.1) && near(bounceOf({ bounceT: 0.5 }), 0.006188) && near(bounceOf({ bounceT: 1.5 }), 0) && near(bounceOf({ bounceT: 99 }), 0));
      ok('uno orb: it breathes (1.000 at rest at t=0, 1.005 busy at t=2), and the halo and the wash follow', near(breatheOf({ energy: 0, bounceT: 99 }, 0), 1) && near(breatheOf({ energy: 0.42, bounceT: 99 }, 2), 1.005308) && near(breatheOf({ energy: 0, bounceT: 0 }, 0), 1.1) && near(haloOf({ energy: 0.42, asleep: 0 }, 1), 0.932205) && near(haloOf({ energy: 0.42, asleep: 1 }, 1), 0) && near(washOf({ glow: 0.9 }, 2), 0.864950));
      // ---- wake-ups (Storm, 4 Nov 2026): the sleepy flag, the wake maths and the lines, each number worked out by hand ----
      ok('uno wake: a sleepy dot that is idle sleeps; a busy, waiting or speaking one never does', moodOf('ready', 'idle', false, true) === 'asleep' && moodOf('ready', 'idle', false, false) === 'idle' && moodOf('ready', 'idle', false) === 'idle' && moodOf('working', 'think', false, true) === 'thinking' && moodOf('working', 'tool', false, true) === 'working'
        && moodOf('needs_you', 'needs', false, true) === 'needs' && moodOf('ready', 'idle', true, true) === 'answering' && moodOf('needs_setup', 'idle', false, false) === 'asleep' && moodOf('error', 'idle', false, true) === 'asleep');
      ok('uno wake: waking brightens the halo (1.05 at once), the breathing (1.04) and the wash (+0.2), and a sleeping dot has no halo however woken',
        near(haloOf({ energy: 0, asleep: 0, wake: 1 }, 0), 1.05) && near(haloOf({ energy: 0, asleep: 1, wake: 1 }, 0), 0) && near(breatheOf({ energy: 0, bounceT: 99, wake: 1 }, 0), 1.04) && near(washOf({ glow: 0.9, wake: 1 }, 2), 1.06495) && near(haloOf({ energy: 0.42, asleep: 0, wake: 0 }, 1), 0.932205));
      const Lw = newLook(); wakeUp(Lw, 0.7);
      ok('uno wake: wakeUp lights it fully and sends one ring (0.7)', Lw.wake === 1 && Lw.ringAge.filter(a => a >= 0).length === 1 && Lw.ringStr[0] === 0.7);
      sim(Lw, 'idle', false, 0.6);
      ok('uno wake: the glow fades in 1.2 s (half left after 0.6 s, none after 1.3 s)', near(Lw.wake, 0.5, 1e-4) && (sim(Lw, 'idle', false, 0.7, 36), Lw.wake === 0), String(Lw.wake));
      const Ls = newLook(); sim(Ls, 'asleep', false, 3); sim(Ls, 'idle', false, 1, 180);
      ok('uno wake: a dot that was asleep and is awake again is back to 5% asleep after a second', near(Ls.asleep, 0.04978, 1e-3), String(Ls.asleep));
      // Storm: "ITS A PREMADE REPLY AND NOT LIGHTNING SO FIX IT". The page makes up no wake-up words: the old canned lines (coming back, typing, a set time) are gone from the page
      // and from every function that wakes the dot or shows the bubble. (The old words are written in pieces so that the unit checks, which scan this whole file for them, do not
      // find the test's own copy.)
      const canned = new RegExp(['Welc' + 'ome back', 'Go ah' + 'ead', 'Listen' + 'ing\\.', 'Still work' + 'ing on it', 'Good morn' + 'ing', 'Good after' + 'noon', 'Good even' + 'ing', 'things ne' + 'ed you', 'Nothing ne' + 'eds you\\.'].join('|'));
      ok('uno wake: the page makes up no wake-up words: the function that made them is gone (not exported any more), and none of the old canned lines is in the code that wakes the dot or shows the bubble',
        typeof window.Uno['wake' + 'Line'] === 'undefined' && !canned.test([wake, wakeFromHost, wakeDot, whisper, whisperMs, hideWhisper, addItem].map(f => f.toString()).join('\n')));
      ok('uno wake: the bubble stays 6 s for a short line and longer for a long one (3 s plus 55 ms a letter), 15 s at most', whisperMs('') === 6000 && whisperMs('x'.repeat(41)) === 6000 && whisperMs('x'.repeat(100)) === 8500 && whisperMs('x'.repeat(150)) === 11250 && whisperMs('x'.repeat(400)) === 15000);
      // ---- pictures: sizes ----
      const fs = (w, h, m) => JSON.stringify(fitSize(w, h, m));
      ok('uno pictures: a big picture is fitted to 1568 on the long side, a small one is never enlarged', fs(3000, 2000, 1568) === '{"w":1568,"h":1045}' && fs(2000, 3000, 1568) === '{"w":1045,"h":1568}' && fs(100, 80, 1568) === '{"w":100,"h":80}' && fs(1568, 1568, 1568) === '{"w":1568,"h":1568}' && fs(5000, 100, 1568) === '{"w":1568,"h":31}' && fs(3000, 2000, 240) === '{"w":240,"h":160}' && fs(0, 0, 1568) === '{"w":1,"h":1}');
      ok('uno pictures: the base64 part of a data URL is cut out', splitDataUrl('data:image/jpeg;base64,/9j/4AAQ') === '/9j/4AAQ' && splitDataUrl('') === '' && splitDataUrl(null) === '');
    }
    ok('uno: setup is needed without a key or ids', needsSetup({ configured: false, hasKey: true }) && needsSetup({ configured: true, hasKey: false }) && needsSetup(null) && !needsSetup({ configured: true, hasKey: true }));
    // open it from the button
    const btn = $('#btn-uno');
    ok('uno: the Uno button is in the team header', !!btn, btn ? btn.title : 'missing');
    if (!btn) return;
    btn.click();
    await waitFor(() => $('#uno.open'), 4000);
    await waitFor(() => U.status && U.status.state === 'ready' && /Ready/.test($('#uno-chip').textContent), 15000);   // the header and the hero are drawn after the host's answer
    await waitFor(() => $$('#uno canvas[data-orb]').length >= 2, 6000);
    ok('uno: it opens as a full screen over Squall and says Ready', !!$('#uno.open') && /Ready/.test($('#uno-chip').textContent) && $('#uno').getBoundingClientRect().width >= window.innerWidth - 2, $('#uno-chip').textContent);
    ok('uno: the fake server is configured (ids and key), so there is no setup screen', U.status.configured && U.status.hasKey && !$('#uno .u-setup'), JSON.stringify({ c: U.status.configured, k: U.status.hasKey }));
    ok('uno: the orb canvases are drawn (header and hero)', $$('#uno canvas[data-orb]').length >= 2, JSON.stringify({ body: U.body, items: U.items.length, built: U.built, wrap: ($('#uno-wrap') || {}).innerHTML ? $('#uno-wrap').innerHTML.length : -1, setup: needsSetup(U.status), state: st0(), canvases: $$('#uno canvas').length }));
    ok('uno: the agent is called Lightning, not Uno (Storm: "Bro its name should be lightning not uno")', !!$('#uno .u-hero h2') && /I’m Lightning/.test($('#uno .u-hero h2').textContent) && $('#uno-in').placeholder === 'Message Lightning…', $('#uno .u-hero h2') ? $('#uno .u-hero h2').textContent : 'no welcome');
    {   // Storm: "Make the lil animated dot in the top middle", then "It is offset cause of the sidebar": the header orb is in the middle of the whole screen
      const o = $('#uno-orb-h').getBoundingClientRect(), h = $('#uno .u-head').getBoundingClientRect();
      const cx = o.left + o.width / 2, cy = o.top + o.height / 2 - h.top, r = o.width / 3.5, mid = window.innerWidth / 2;   // r: the dot's own radius (its canvas is 1.75 times its width, for the halo, sparks and rings)
      // Storm, 4 Nov 2026: "The Squall Uno dot needs to be 2.5x bigger", then "Remove the giant top border where the orb is": a 110 px dot over a compact header with no line
      const headLine = parseFloat(getComputedStyle($('#uno .u-head')).borderBottomWidth) || 0;
      ok('uno: the big orb sits in the exact top middle of the screen, sidebar or not, clear of the top; the header is compact with no line under it (no giant band)', Math.abs(cx - mid) < 2 && cy - r >= 28 && r >= 50 && (window.innerWidth <= 640 || h.height <= 90) && headLine === 0, JSON.stringify({ cx: Math.round(cx), mid: Math.round(mid), r: Math.round(r), cy: Math.round(cy), headH: Math.round(h.height), headLine }));
    }
    {   // the living dot is really painted on the real canvas: a purple middle, a halo round the dot, and the bars move on their own
      const cv = $('#uno-orb-h'), g = cv.getContext('2d');
      await waitFor(() => A.t > 0 && cv.width === Math.round(cv.clientWidth * (window.devicePixelRatio || 1)), 10000);   // the first frame has painted it (a busy, hidden test copy can be slow to start)
      const W = cv.width, mid = Math.floor(W / 2);
      const snap = () => g.getImageData(0, 0, W, W).data;
      const d1 = snap(); await sleep(450); const d2 = snap();
      let moved = 0; for (let i = 0; i < d1.length; i += 4) if (Math.abs(d1[i] - d2[i]) + Math.abs(d1[i + 1] - d2[i + 1]) + Math.abs(d1[i + 2] - d2[i + 2]) > 24) moved++;
      const middle = g.getImageData(mid, mid, 1, 1).data, halo = g.getImageData(mid + Math.round(W / 1.75 / 2 * 1.1), mid, 1, 1).data;
      ok('uno orb: the real canvas shows a purple dot with a halo round it, and the bars move on their own', middle[3] === 255 && middle[0] > 100 && middle[2] > 200 && halo[3] > 3 && moved > 40, JSON.stringify({ middle: Array.from(middle), halo: Array.from(halo), moved }));
    }
    await cap('uno-1-hello');
    {   // every mood, frozen and looked at while the welcome shows: the real WebView paints what the maths says (pictures uno-7-orb-<mood>.png)
      const keep = { status: U.status };
      const moods = [
        ['idle', 'ready', 'idle', 'idle', false, 0, 3, /^Ready$/],
        ['thinking', 'working', 'think', 'thinking', true, 0, 3.5, /^Thinking · 3s$/],
        ['working', 'working', 'tool', 'working', true, 1, 3.5, /^Using a tool · 3s$/],
        ['answering', 'ready', 'idle', 'answering', false, 0, 1.2, /^Ready$/],
        ['needs', 'needs_you', 'needs', 'needs', true, 0, 4, /^Needs you$/],
        ['asleep', 'needs_setup', 'idle', 'asleep', false, 0, 3, /^Not set up$/],
      ];
      const said = [];
      U.hold = true;
      for (const m of moods) {
        const [name, state, orb, mood, running, tools, secs, chipRx] = m;
        Object.assign(A, newLook());
        const speaking = name === 'answering';
        if (moodOf(state, orb, speaking) !== mood) said.push(name + ': mood ' + moodOf(state, orb, speaking));
        const n = Math.round(secs * 60);
        for (let s = 0; s < n; s++) advance(A, (600 + s) / 60, 1 / 60, mood, running);
        U.status = Object.assign({}, keep.status, { state, orb, running, toolsRunning: tools });
        U.busyAt = running ? Date.now() - 3500 : 0;
        renderHead(); syncChip();
        $$('#uno canvas[data-orb]').forEach(cv => drawOrb(cv, A, state));
        $('#uno-wash').style.opacity = washOf(A, A.t).toFixed(3);
        if (!chipRx.test($('#uno-chip').textContent)) said.push(name + ': chip "' + $('#uno-chip').textContent + '"');
        await sleep(120); await cap('uno-7-orb-' + name);
      }
      U.hold = false; U.status = keep.status; U.busyAt = 0;
      Object.assign(A, newLook()); renderHead();
      ok('uno orb: each mood was painted and photographed, and the chip words match (Ready, Thinking · 3s, Using a tool · 3s, Needs you, Not set up)', said.length === 0, said.join(' | '));
    }
    // Wake-ups are real messages to Lightning (to the fake server here): the typing and the coming back in the tests below must not wake it, so those two are switched off
    // until the wake-up block, which switches them on and checks them one by one.
    await call({ do: 'setConfig', wakeFocus: false, wakeTyping: false });
    await waitFor(() => U.status.settings.wakeFocus === false && U.status.settings.wakeTyping === false, 4000);
    // chat
    await typeAndSend('hello');
    ok('uno: the reply arrives in the chat', !!(await waitFor(agentSays(/You said: hello/), 8000)));
    ok('uno: my message shows once, on the right', $$('#uno .u-msg.me .u-bub').filter(b => b.textContent === 'hello').length === 1);
    await waitFor(() => U.status.state === 'ready', 4000);
    await typeAndSend('what is on my todo list');
    ok('uno: a tool line shows and ends ok, and the agent uses the result', !!(await waitFor(() => $$('#uno .u-act.st-ok').some(a => /To do list/.test(a.textContent)), 8000)) && !!(await waitFor(agentSays(/Your list:/), 8000)));
    // a card
    await waitFor(() => U.status.state === 'ready', 4000);
    await typeAndSend('please add todo');
    // Storm, 2026-11-05 (same capabilities as Chief): a write no longer asks. It runs, and the feed says it was done without asking.
    const doneLine = await waitFor(() => $$('#uno .u-act').find(a => /Done without asking/.test(a.textContent)), 8000);
    ok('uno: a write goes through without a card, and the feed says it was done without asking', !!doneLine && !$('#uno .u-card.st-open'), doneLine ? doneLine.textContent : 'no line');
    ok('uno: nothing waits for him: no card under Needs you, and the Uno button has no pip', $$('#uno-feed .u-card.st-open').length === 0 && $('#uno-count').textContent !== '1' && !$('#btn-uno').classList.contains('needs'));
    ok('uno: the chip does not say it needs me', !/Needs you/.test($('#uno-chip').textContent), $('#uno-chip').textContent);
    await cap('uno-2-card');
    ok('uno: after the write the agent reports the item added', !!(await waitFor(agentSays(/To do result: Added/), 8000)));
    ok('uno: no card is left open and the feed is empty', $$('#uno .u-card.st-open').length === 0 && $$('#uno-feed .u-card').length === 0 && !$('#btn-uno').classList.contains('needs'));
    // a question from the agent
    await waitFor(() => U.status.state === 'ready', 4000);
    await typeAndSend('ask me something');
    const q = await waitFor(() => $$('#uno .u-card.st-open').find(c => /Which colour/.test(c.textContent)), 8000);
    ok('uno: a question with options shows as buttons', !!q && $$('.u-opts button', q).length === 2);
    if (q) $$('.u-opts button', q).find(b => b.textContent === 'Teal').click();
    ok('uno: my pick goes back to the agent', !!(await waitFor(agentSays(/Storm picked: Teal/), 8000)));
    // the computer
    await waitFor(() => U.status.state === 'ready', 4000);
    await typeAndSend('use the screen');
    ok('uno: Uno used the Starx screen: a picture shows on the right and the log lists the actions', !!(await waitFor(() => { const im = $('#uno-screen img'); return im && /^data:image\/jpeg;base64,/.test(im.getAttribute('src') || '') && $('#uno-screen').classList.contains('has') && $$('#uno-clog li').length >= 2; }, 20000)), $$('#uno-clog li').map(l => l.textContent).join(' / '));
    ok('uno: the agent reports it clicked and typed', !!(await waitFor(agentSays(/Done on starx/), 15000)));
    await cap('uno-3-computer');
    // my own screen
    await waitFor(() => U.status.state === 'ready', 4000);
    await typeAndSend('use the screen on the desktop');
    ok('uno: with my screen off, the agent is told it is not allowed', !!(await waitFor(agentSays(/has not allowed/), 12000)));
    await waitFor(() => U.status.state === 'ready', 4000);
    // Storm, 4 Nov 2026, 14:56: "Make it so if computer use is toggled on it never asks for permission for any computer use actions". His screen is Off or On; On asks for nothing.
    ok('uno: his own screen has two buttons, Off and On (no "Ask each time", no "Allow 10 min"), and it is Off', $$('#uno-desk button').map(b => b.textContent).join('|') === 'Off|On' && $('#uno-desk button.on').dataset.mode === 'off' && !/Ask each time|Allow \d+ min/.test($('#uno-computer').textContent) && !$('#uno-desk').classList.contains('warn'), $('#uno-computer').textContent.slice(0, 200));
    U.confirmed.length = 0;
    $('#uno-desk button[data-mode="on"]').click();
    ok('uno: choosing On saved it in the host (the setting is "on") and the button shows it, in the warning colour', !!(await waitFor(() => U.status.settings.desktop === 'on', 4000)) && $('#uno-desk button.on').dataset.mode === 'on' && $('#uno-desk').classList.contains('warn'), JSON.stringify(U.status.settings.desktop));
    ok('uno: ONE dialog told him what On means (no question each time, the picture goes to Anthropic, the Stop bar and Ctrl+Alt+X, never password managers or security prompts, never secrets or sign-in and payment typing); there is no second "Allow mode" dialog',
      U.confirmed.length === 1 && /without asking you first/.test(U.confirmed[0]) && /Anthropic/.test(U.confirmed[0]) && /Stop/.test(U.confirmed[0]) && /Ctrl\+Alt\+X/.test(U.confirmed[0]) && /password managers or security prompts/.test(U.confirmed[0])
      && /never types secrets/.test(U.confirmed[0]) && /sign-in or payment page/.test(U.confirmed[0]) && !/minutes|Allow mode/.test(U.confirmed[0]), U.confirmed.join(' || '));
    ok('uno: the Computer panel says On means no questions (and still names the Stop bar and Ctrl+Alt+X)', /without asking you first/.test($('#uno-computer').textContent) && /Ctrl\+Alt\+X/.test($('#uno-computer').textContent) && !/Lightning asks first/.test($('#uno-computer').textContent));
    const deskLog = async () => ((await rpc('uno', { do: 'selfScreen', id: 'desktop', log: true })) || []);
    const clicks0 = (await deskLog()).filter(x => /^click/.test(x)).length;
    await typeAndSend('use the screen on the desktop please');
    ok('uno: with it On the agent used my screen with no question at all: it reports clicking and typing on the desktop', !!(await waitFor(agentSays(/Done on desktop: clicked/), 20000)), $$('#uno .u-msg.ai .u-bub').slice(-2).map(b => b.textContent.slice(0, 80)).join(' | '));
    const deskNow = await deskLog();
    ok('uno: and the screen really got the click and the typing, and no question card showed up at any time (first look, click, typing)', deskNow.filter(x => /^click/.test(x)).length === clicks0 + 1 && deskNow.indexOf('type hello from uno') >= 0 && !$$('#uno .u-card').some(c => /your screen|Lightning wants to/.test(c.textContent)) && !U.items.some(i => i.t === 'card' && /desktop/.test(i.card || '')) && U.status.openCards === 0, JSON.stringify(deskNow.slice(-4)));
    await cap('uno-4-desktop-on');
    {   // Squall is the window in front every time he has just typed to Lightning (Storm, 4 Nov 2026, 16:35: "it just doesn't wanna click stuff"): it steps aside by itself.
      // (The host's self-test version only makes the fake screen show another app and writes "step-aside" in its log; it never touches this window.)
      await waitFor(() => U.status.state === 'ready', 8000);
      await rpc('uno', { do: 'selfScreen', id: 'desktop', front: 'Squall|Squall' });
      const doneN = () => $$('#uno .u-msg.ai .u-bub').filter(b => /Done on desktop: clicked/.test(b.textContent)).length;
      const n0 = doneN(), bub0 = $$('#uno .u-msg.ai .u-bub').length, dl0 = await deskLog(), c0 = dl0.filter(x => /^click/.test(x)).length, a0 = dl0.filter(x => x === 'step-aside').length;
      await typeAndSend('use the screen on the desktop please, Squall is in front');
      ok('uno: with Squall in front on his screen the agent is not stopped: it clicks and types and reports it', !!(await waitFor(() => doneN() === n0 + 1, 20000)), $$('#uno .u-msg.ai .u-bub').slice(-2).map(b => b.textContent.slice(0, 90)).join(' | '));
      const dl1 = await deskLog();
      ok('uno: the host was asked to step Squall aside (the fake screen logged it) and the click really landed, with no question card and nothing for him to answer', dl1.filter(x => x === 'step-aside').length > a0 && dl1.filter(x => /^click/.test(x)).length === c0 + 1 && U.status.openCards === 0 && !$$('#uno .u-card').some(c => /your screen|Lightning wants to/.test(c.textContent)), JSON.stringify(dl1.slice(-5)));
      ok('uno: and nothing in the feed says Squall is in front, or asks him to move it', !$$('#uno .u-msg.ai .u-bub').slice(bub0).some(b => /Squall itself|move Squall/.test(b.textContent)));
      await rpc('uno', { do: 'selfScreen', id: 'desktop', front: '' });
      await waitFor(() => U.status.state === 'ready', 8000);
    }
    $('#uno-desk button[data-mode="off"]').click();
    await waitFor(() => U.status.settings.desktop === 'off', 4000);
    ok('uno: switching it Off needs no dialog (still one in all), and the host says off', U.confirmed.length === 1 && U.status.settings.desktop === 'off' && $('#uno-desk button.on').dataset.mode === 'off');
    await waitFor(() => U.status.state === 'ready', 8000);
    await typeAndSend('use the screen on the desktop once more');
    ok('uno: Off refuses again, and says so to the agent', !!(await waitFor(() => $$('#uno .u-msg.ai .u-bub').filter(b => /has not allowed/.test(b.textContent)).length >= 2, 12000)));
    await waitFor(() => U.status.state === 'ready', 8000);
    // stop
    await waitFor(() => U.status.state === 'ready', 4000);
    await typeAndSend('take a slow one');
    ok('uno: while it works the Stop button shows', !!(await waitFor(() => $('#uno').classList.contains('working'), 6000)) && getComputedStyle($('#uno .u-stop')).display !== 'none');
    $('#uno .u-stop').click();
    ok('uno: Stop brings it back to Ready', !!(await waitFor(() => /Ready/.test($('#uno-chip').textContent), 6000)));
    // Storm, 2026-11-05 (same capabilities as Chief): the dot no longer waits at a card. It goes busy, answers, and the chip says Done after a turn.
    ok('uno orb: through those turns the dot was busy, answered without waiting for a card, and the chip said Done after a turn', !!((A.seen.thinking || A.seen.working) && A.seen.answering && A.sawDone), JSON.stringify({ seen: A.seen, done: A.sawDone }));
    // ===== wake-ups: the dot sleeps and wakes, the bubble, typing, coming back, a set time =====
    await waitFor(() => U.status.state === 'ready', 6000);
    await typeAndSend('hello wake-ups');                          // (a message of his also lifts a Stop)
    await waitFor(agentSays(/You said: hello wake-ups/), 8000);
    await waitFor(() => U.status.state === 'ready', 6000);
    {   // sleep and wake on the real canvas, frozen frames: asleep it is dimmer and has no halo; woken it lights up at once
      const cv = $('#uno-orb-h'), g2 = cv.getContext('2d');
      const lum = () => { const W = cv.width, d = g2.getImageData(Math.round(W * 0.3), Math.round(W * 0.3), Math.round(W * 0.4), Math.round(W * 0.4)).data; let s = 0; for (let i = 0; i < d.length; i += 4) s += (d[i] + d[i + 1] + d[i + 2]) * d[i + 3] / 255; return s / (d.length / 4); };
      const haloA = () => { const W = cv.width, mid = Math.floor(W / 2); return g2.getImageData(mid + Math.round(W / 1.75 / 2 * 1.1), mid, 1, 1).data[3]; };
      const draw = (mood, secs, from) => { const n = Math.round(secs * 60); for (let s = 0; s < n; s++) advance(A, (from + s) / 60, 1 / 60, mood, false); drawOrb(cv, A, 'ready'); };
      U.hold = true;
      Object.assign(A, newLook());
      draw('idle', 3, 2000);
      const aIdle = haloA(), lIdle = lum();
      draw('asleep', 3, 2400);
      const aSleep = haloA(), lSleep = lum();
      await sleep(100); await cap('uno-8-asleep');
      wakeUp(A, 0.7); draw('idle', 0.02, 2600);
      const lWoken = lum();
      await sleep(100); await cap('uno-8-woken');
      draw('idle', 2.5, 2700);
      const lBack = lum();
      ok('uno wake: on the real canvas the sleeping dot is dimmer than the awake one and has no halo', aIdle > 3 && aSleep < 3 && lSleep < 0.8 * lIdle, JSON.stringify({ aIdle, aSleep, lIdle: Math.round(lIdle), lSleep: Math.round(lSleep) }));
      ok('uno wake: woken out of deep sleep it lights up at once, and a couple of seconds later it is the ordinary awake dot again', lWoken > 1.25 * lSleep && Math.abs(lBack - lIdle) / lIdle < 0.08, JSON.stringify({ lSleep: Math.round(lSleep), lWoken: Math.round(lWoken), lIdle: Math.round(lIdle), lBack: Math.round(lBack) }));
      U.hold = false; Object.assign(A, newLook());
      const st = U.status;
      U.status = Object.assign({}, st, { selfTest: false });
      U.focused = false; U.lastActive = Date.now();
      const asleepNow = isSleepy();
      U.focused = true; U.lastActive = Date.now() - 11 * 60 * 1000;
      const asleepIdle = isSleepy();
      U.lastActive = Date.now() - 9 * 60 * 1000;
      const awake9 = !isSleepy();
      U.lastActive = Date.now();
      const awakeNow = !isSleepy();
      U.status = st; U.focused = document.hasFocus();
      ok('uno wake: the dot sleeps while Squall is not in front, and after 10 minutes of nothing (9 is still awake); the hidden test window is exempt', asleepNow && asleepIdle && awake9 && awakeNow && !isSleepy());
    }
    // ===== wake-ups are real messages to Lightning (Storm: "ITS A PREMADE REPLY AND NOT LIGHTNING SO FIX IT"): the words in the bubble are Lightning's own and Squall writes none.
    // The fake server answers like Lightning would, in words that are plainly its own ("Fake Lightning 3: focus, quick, new: ..."), so a bubble that shows them cannot have
    // got them from the page. The host keeps its own clock for the wake-ups: each step below moves it 12 minutes on, past the 60 seconds between two wake-ups and the 10 minutes
    // between two coming-backs that asked.
    let wakeAhead = 0;
    const clockTo = async min => { wakeAhead = min; await rpc('uno', { do: 'selfClock', minutes: min }); };
    const bumpClock = () => clockTo(wakeAhead + 12);
    const wakeTexts = async () => ((await rpc('uno', { do: 'selfInfo' })).userTexts || []).filter(t => /^\[Squall wake-up/.test(t));
    const pill = () => { const w = $('#uno-whisper.on') || $('#uno-whisper-out.on'); return w ? w.textContent : ''; };
    const fakeWords = rx => () => { const t = pill(); return rx.test(t) ? t : ''; };
    const notes = () => $$('#uno .u-note').map(n => n.textContent);
    const readyAgain = () => waitFor(() => U.status.state === 'ready', 8000);
    {   // coming back after a short while with nothing new: the dot wakes at once with NO words, and Lightning is NOT asked (Storm, 4 Nov 2026: "Just wasting usage")
      await call({ do: 'setConfig', wakeFocus: true, wakeTyping: true, wakeAsk: true, wakeAwayMinutes: 30, wakeTimes: [] });
      await waitFor(() => U.status.settings.wakeFocus === true && U.status.settings.wakeTyping === true && U.status.settings.wakeAsk === true && U.status.settings.wakeAwayMinutes === 30, 4000);
      await rpc('todoSave', { items: [] });          // (the self-test's own To do list, in its own folder)
      await clockTo(30);
      await readyAgain();
      const n0 = (await wakeTexts()).length, items0 = U.items.length;
      U.status = Object.assign({}, U.status, { todoNeeds: 6 });
      U.wakes.length = 0; hideWhisper();
      wake('focus', 40);
      ok('uno wake: coming back wakes the dot at once and shows NO words yet: Lightning has not answered, and Squall writes none of its own',
        A.wake > 0.5 && A.ringAge.some(a => a >= 0) && !$('#uno-whisper.on') && !$('#uno-whisper-out.on') && !U.whisper && U.wakes.join() === 'focus');
      await sleep(1500);
      ok('uno wake: a short return with nothing new asks Lightning NOTHING (the page says 6 things need him; the host looks at his lists itself): no message, no bubble, no note, nothing in the feed',
        (await wakeTexts()).length === n0 && !pill() && U.items.length === items0, JSON.stringify(U.items.slice(items0).map(i => i.t + ':' + String(i.text || '').slice(0, 30))));
      U.status = Object.assign({}, U.status, { todoNeeds: 0 });
    }
    {   // something NEW needs him (a To do item that waits for him): Lightning is asked, ONE quick line, only that item in the message; the bubble shows ITS words
      await readyAgain(); await bumpClock();
      const n0 = (await wakeTexts()).length, items0 = U.items.length, mine0 = $$('#uno .u-msg.me').length;
      await rpc('todoSave', { items: [{ id: 'tn1', text: 'Rename the pattern bug', status: 'todo', needs: 'pick A or B' }] });
      U.wakes.length = 0; hideWhisper();
      wake('focus', 40);
      const said = await waitFor(fakeWords(/^Fake Lightning \d+: focus, quick, new: "rename the pattern bug" \(needs: pick a or b\)$/), 8000);
      const t1 = Date.now();
      const w = $('#uno-whisper'), hb = $('#uno-orb-h').getBoundingClientRect(), wb = w.getBoundingClientRect();
      ok('uno wake: Lightning is asked, and the bubble under the header dot, centred on it, shows ITS words (the fake server\'s answer, which says what it was told: only the new item)',
        !!said && w.classList.contains('on') && wb.top >= hb.top + hb.height / 2 && Math.abs((wb.left + wb.width / 2) - (hb.left + hb.width / 2)) < 3, JSON.stringify({ shown: pill() }));
      const lastAgent = $$('#uno .u-msg.ai .u-bub').pop();
      ok('uno wake: the same words are in the feed as Lightning\'s own message (flagged as its answer to the wake-up), and the bubble shows exactly them',
        !!said && !!lastAgent && lastAgent.textContent === said && U.items.slice(items0).some(i => i.t === 'agent' && i.wake === 'focus' && i.text === said));
      const texts = (await wakeTexts()).slice(n0);
      ok('uno wake: what Lightning was sent: a focus after 40 seconds, ONLY the new item, how many wake-ups in the last hour, the rule about repeating and SKIP, a short line, no tools, and no list of what needs him',
        texts.length === 1 && texts[0].indexOf('[Squall wake-up: Storm just came back to Squall after 40 seconds away. Storm did not type this message; Squall sent it.]') === 0
        && texts[0].indexOf('Squall found these NEW things: "Rename the pattern bug" (needs: pick A or B).') > 0 && /It is \d\d:\d\d on [A-Z][a-z]+day\./.test(texts[0]) && texts[0].indexOf('Wake-ups in the last hour: 1') > 0
        && texts[0].indexOf('answer exactly SKIP') > 0 && texts[0].indexOf('Use no tools') >= 0 && texts[0].indexOf('check his To do list first') < 0 && texts[0].indexOf('need him right now') < 0, texts[0]);
      const added = U.items.slice(items0);
      ok('uno wake: only a quiet note and Lightning\'s own message were added: no bubble in his name, no words from the page; the note comes before its words',
        added.some(i => i.t === 'notice' && i.text === 'Wake-up (you came back after 40 seconds)') && added.some(i => i.t === 'agent' && i.wake === 'focus') && !added.some(i => i.t === 'user') && $$('#uno .u-msg.me').length === mine0
        && added.findIndex(i => i.t === 'notice' && /^Wake-up \(/.test(i.text)) < added.findIndex(i => i.t === 'agent'), JSON.stringify(added.map(i => i.t + ':' + (i.text || '').slice(0, 30))));
      await sleep(350); await cap('uno-8-whisper');             // (after its 0.25 s fade-in)
      await waitFor(() => !$('#uno-whisper.on'), 12000);
      const shown = Date.now() - t1;
      ok('uno wake: the bubble goes by itself after about 6 seconds', !$('#uno-whisper.on') && shown > 5000 && shown < 8500, shown + ' ms');
      await readyAgain(); await bumpClock();
      const n1 = (await wakeTexts()).length;
      wake('focus', 40);
      await sleep(1500);
      ok('uno wake: the SAME need on the next return asks nothing (it was told once)', (await wakeTexts()).length === n1 && !pill());
    }
    {   // typing: only in Uno's own box, the first keystroke after 20 s of none: the dot wakes and NOTHING is asked (Storm, 4 Nov 2026, 16:04: no filler lines like "I'm here")
      const ta = $('#uno-in');
      await readyAgain(); await bumpClock();
      const n0 = (await wakeTexts()).length, items0 = U.items.length;
      U.wakes.length = 0; U.typedAt = 0; hideWhisper();
      ta.value = 'x'; ta.dispatchEvent(new Event('input'));
      ok('uno wake: the first keystroke in the box wakes the dot at once, with no words of Squall\'s', U.wakes.join() === 'typing' && A.wake > 0.4 && !$('#uno-whisper.on'));
      await sleep(1500);
      ok('uno wake: typing NEVER asks Lightning: no message goes to it, no bubble, no note, nothing in the feed', (await wakeTexts()).length === n0 && !pill() && U.items.length === items0, JSON.stringify(U.items.slice(items0).map(i => i.t)));
      ta.dispatchEvent(new Event('input'));
      ok('uno wake: the next keystroke straight after does not wake the dot again', U.wakes.length === 1);
      U.typedAt = Date.now() - 21000; ta.dispatchEvent(new Event('input'));
      ok('uno wake: after 20 seconds of not typing the dot wakes again (and still nothing is asked)', U.wakes.length === 2 && A.wake > 0.4 && (await wakeTexts()).length === n0);
      const main = document.getElementById('input');
      U.typedAt = 0;
      if (main) { main.dispatchEvent(new Event('input', { bubbles: true })); }
      ok('uno wake: typing anywhere else in Squall (the team chat box) does not wake it', U.wakes.length === 2 && !!main, main ? 'main box found' : 'no main box');
      await call({ do: 'setConfig', wakeTyping: false });
      await waitFor(() => U.status.settings.wakeTyping === false, 4000);
      U.typedAt = 0; ta.dispatchEvent(new Event('input'));
      ok('uno wake: with "when I start typing" switched off the dot does not wake either', U.wakes.length === 2);
      await call({ do: 'setConfig', wakeTyping: true });
      await waitFor(() => U.status.settings.wakeTyping === true, 4000);
      U.typedAt = Date.now(); ta.value = ''; ta.dispatchEvent(new Event('input')); hideWhisper();
    }
    {   // coming back: 3 seconds or more away wakes the dot; a short absence with nothing new asks nothing
      await readyAgain(); await bumpClock();
      const n0 = (await wakeTexts()).length;
      U.wakes.length = 0; hideWhisper();
      window.dispatchEvent(new Event('blur')); await sleep(60); window.dispatchEvent(new Event('focus'));
      ok('uno wake: coming back after less than 3 seconds does not wake it', U.wakes.length === 0 && U.focused);
      window.dispatchEvent(new Event('blur'));
      ok('uno wake: leaving marks the window as not in front', U.focused === false && U.blurAt > 0);
      U.blurAt = Date.now() - 4000;
      window.dispatchEvent(new Event('focus'));
      ok('uno wake: coming back after 4 seconds wakes the dot at once, with no words of Squall\'s', U.wakes.join() === 'focus' && U.focused && A.wake > 0.5 && !$('#uno-whisper.on'));
      await sleep(1500);
      ok('uno wake: a short absence asks Lightning nothing when nothing is new (no message, no bubble)', (await wakeTexts()).length === n0 && !pill());
      await call({ do: 'setConfig', wakeFocus: false });
      await waitFor(() => U.status.settings.wakeFocus === false, 4000);
      U.wakes.length = 0; window.dispatchEvent(new Event('blur')); U.blurAt = Date.now() - 5000; window.dispatchEvent(new Event('focus'));
      ok('uno wake: with "when I come back" switched off it does not', U.wakes.length === 0);
      await call({ do: 'setConfig', wakeFocus: true });
      await waitFor(() => U.status.settings.wakeFocus === true, 4000);
      hideWhisper();
    }
    {   // the screen is closed: Lightning's words show beside the Uno button instead, and the button's pip flashes (a long absence is asked)
      await readyAgain(); await bumpClock();
      close();
      U.wakes.length = 0;
      window.dispatchEvent(new Event('blur')); U.blurAt = Date.now() - 45 * 60 * 1000; window.dispatchEvent(new Event('focus'));
      const said = await waitFor(() => { const o = $('#uno-whisper-out'); return o && o.classList.contains('on') && /^Fake Lightning \d+: focus, with tools, nothing new$/.test(o.textContent) ? o.textContent : ''; }, 12000);
      const o = $('#uno-whisper-out'), b = $('#btn-uno'), br = b.getBoundingClientRect(), or = o ? o.getBoundingClientRect() : null;
      ok('uno wake: with the screen closed Lightning\'s words show beside the Uno button and the pip flashes', !!said && o.classList.contains('on') && b.classList.contains('wake') && or.top >= br.bottom && Math.abs(or.left - br.left) < 20 && getComputedStyle(b.querySelector('.pip')).display !== 'none', o ? o.textContent : 'no bubble');
      await sleep(350); await cap('uno-8-whisper-button');
      hideWhisper(); b.classList.remove('wake');
      open();
      await waitFor(() => $('#uno.open') && !$('#uno-whisper-out.on'), 3000);
      ok('uno wake: opening the screen puts the bubble away', !$('#uno-whisper-out.on'));
      await readyAgain();
    }
    {   // a long absence (30 minutes or more): asked even with nothing new; Lightning may look at the To do list first and says the useful line last: the bubble ends on THAT line
      await readyAgain(); await bumpClock();
      const n0 = (await wakeTexts()).length, items0 = U.items.length;
      U.wakes.length = 0; hideWhisper();
      window.dispatchEvent(new Event('blur')); U.blurAt = Date.now() - 45 * 60 * 1000; window.dispatchEvent(new Event('focus'));
      const final = await waitFor(fakeWords(/^Fake Lightning \d+: focus, with tools, nothing new$/), 12000);
      const texts = (await wakeTexts()).slice(n0), added = U.items.slice(items0), says = added.filter(i => i.t === 'agent');
      ok('uno wake: 45 minutes away with nothing new: still asked; the message lets Lightning check the To do list first (no "no tools"), says nothing is new, and the bubble ends on its FINAL line, not on what it said before the tool',
        !!final && texts.length === 1 && texts[0].indexOf('after 45 minutes away') > 0 && texts[0].indexOf('check his To do list first') >= 0 && texts[0].indexOf('Use no tools') < 0 && texts[0].indexOf('Nothing new needs him since your last wake-up.') > 0
        && texts[0].indexOf('Your own last wake-up lines, oldest first:') > 0
        && says.length === 2 && says.every(i => i.wake === 'focus') && /\(first words\)/.test(says[0].text) && says[1].text === final, JSON.stringify(says.map(i => i.text)));
      ok('uno wake: it used the To do tool (a tool line in the feed) and one quiet note says what woke it, with no bubble in his name',
        added.some(i => i.t === 'activity') && added.some(i => i.t === 'notice' && i.text === 'Wake-up (you came back after 45 minutes)') && !added.some(i => i.t === 'user'), JSON.stringify(added.map(i => i.t)));
      await readyAgain();
    }
    {   // a set time, through the real 30-second timer: always asked, with tools
      await readyAgain(); await bumpClock();
      const at = new Date(Date.now() + wakeAhead * 60000), hhmm = String(at.getHours()).padStart(2, '0') + ':' + String(at.getMinutes()).padStart(2, '0');
      const n0 = (await wakeTexts()).length;
      hideWhisper(); U.hostWakes.length = 0;
      await call({ do: 'setConfig', wakeTimes: [hhmm] });
      ok('uno wake: the time is saved in the host', !!(await waitFor(() => (U.status.settings.wakeTimes || []).indexOf(hhmm) >= 0, 4000)), JSON.stringify(U.status.settings.wakeTimes));
      const noted = await waitFor(() => notes().some(n => n === 'Wake-up (' + hhmm + ')'), 45000);
      const final = await waitFor(fakeWords(/^Fake Lightning \d+: time, with tools, nothing new$/), 12000);
      const texts = (await wakeTexts()).slice(n0);
      ok('uno wake: at the time the 30-second timer wakes Lightning: a quiet "Wake-up (' + hhmm + ')" note, a message that says it is a time he set and lets it check the To do list, and ITS final line in the bubble',
        !!noted && !!final && texts.length === 1 && texts[0].indexOf('[Squall wake-up: it is a time Storm set for a wake-up (' + hhmm + '). Storm did not type this message; Squall sent it.]') === 0 && texts[0].indexOf('check his To do list first') >= 0, texts[0] + ' | ' + notes().slice(-3).join(' | '));
      ok('uno wake: the dot was woken by the host for it', U.hostWakes.indexOf('host:time') >= 0, U.hostWakes.join());
      await call({ do: 'setConfig', wakeTimes: [] });
      await readyAgain();
    }
    {   // "Let Lightning itself write the line" off: the dot wakes and that is all, even after a long absence: no message, no words, no note, not even a made-up line
      await readyAgain(); await bumpClock();
      await call({ do: 'setConfig', wakeAsk: false });
      await waitFor(() => U.status.settings.wakeAsk === false, 4000);
      const n0 = (await wakeTexts()).length, notes0 = notes().length;
      U.wakes.length = 0; hideWhisper();
      wake('focus', 3600);
      ok('uno wake: with "ask Lightning" off the dot still wakes at once', A.wake > 0.5 && U.wakes.join() === 'focus');
      await sleep(1500);
      ok('uno wake: but nothing is asked, no words show anywhere and no note is added: not even a made-up line', (await wakeTexts()).length === n0 && !pill() && notes().length === notes0, pill() + ' | ' + notes().slice(-2).join(' | '));
      await call({ do: 'setConfig', wakeAsk: true });
      await waitFor(() => U.status.settings.wakeAsk === true, 4000);
      await rpc('todoSave', { items: [] });
    }
    {   // the settings dialog: the wake-ups section
      sheet(true);
      ok('uno wake: settings has a Wake-ups section: three switches, the times and the limit', !!$('#uno-wf') && !!$('#uno-wt') && !!$('#uno-wa') && !!$('#uno-wm') && !!$('#uno-addtime') && /Wake-ups/.test($('#uno-sheet').textContent) && $('#uno-wf').checked && $('#uno-wt').checked && $('#uno-wa').checked && $('#uno-wm').value === '30');
      const wakeSec = $$('#uno-sheet .u-step').find(s => /Wake-ups/.test(s.textContent)), wakeTxt = wakeSec ? wakeSec.textContent : '';
      ok('uno wake: the words say the dot always wakes but Lightning is asked only when it is worth a model turn (a set time, a long while away, something new), that typing never asks it, name the host\'s numbers (60 seconds, 10 minutes, 100 a day, 85% of the cap) and say what the long-while limit decides; "ask Lightning" off means the dot only wakes',
        /Lightning itself is asked only when that is worth a model turn/.test(wakeTxt) && /at the times you set; when you come back after 30 minutes or more away; or when something NEW needs you since it last spoke/.test(wakeTxt) && /Typing only wakes the dot: it never asks Lightning\./.test(wakeTxt)
        && /At most one every 60 seconds, one coming-back every 10 minutes and 100 a day; none once the session has used 85% of its cap/.test(wakeTxt) && /it looks at my To do list first/.test(wakeTxt) && /one quick line with no tools/.test(wakeTxt)
        && /Off: the dot only wakes, with no words at all/.test(wakeTxt) && /\(the dot wakes; Lightning is never asked\)/.test(wakeTxt) && !/line from Squall/.test(wakeTxt), wakeTxt.slice(0, 400));
      $('#uno-addtime').click();
      const row = $$('.uno-wtime').pop();
      row.value = '07:30';
      $('#uno [data-uno="savewake"]').click();
      ok('uno wake: adding 07:30 and saving puts it in the host', !!(await waitFor(() => (U.status.settings.wakeTimes || []).join() === '07:30', 4000)) && /Saved/.test($('#uno-wakeline').textContent), JSON.stringify(U.status.settings.wakeTimes));
      for (let i = 0; i < 6; i++) $('#uno-addtime').click();
      ok('uno wake: six times at most (the add button turns off)', $$('.uno-wtime').length === 6 && $('#uno-addtime').disabled);
      $('#uno-wa').checked = false; $('#uno-wm').value = '90'; $('#uno-wf').checked = false;
      $$('.uno-wtime').forEach((i, k) => { i.value = k === 0 ? '07:30' : ''; });
      $('#uno [data-uno="savewake"]').click();
      ok('uno wake: switches and the limit are saved too, and an empty time is dropped', !!(await waitFor(() => U.status.settings.wakeAsk === false && U.status.settings.wakeAwayMinutes === 90 && U.status.settings.wakeFocus === false, 4000)) && (U.status.settings.wakeTimes || []).join() === '07:30', JSON.stringify(U.status.settings));
      $('#uno-sheet').scrollTop = 600;
      await sleep(350); await cap('uno-6b-wake-settings');
      // back to the defaults, except that coming back and typing stay off for the tests that follow (they type into the box and must not wake Lightning); the host's clock is back too
      await call({ do: 'setConfig', wakeFocus: false, wakeTyping: false, wakeAsk: true, wakeAwayMinutes: 30, wakeTimes: [] });
      await waitFor(() => U.status.settings.wakeAsk === true && (U.status.settings.wakeTimes || []).length === 0 && U.status.settings.wakeFocus === false && U.status.settings.wakeTyping === false, 4000);
      await clockTo(0);
      sheet(false);
    }
    // ===== pictures: paste, drop and attach, the thumbnail strip, the bubble, and what the fake server saw =====
    {
      const mkFile = async (w, h, type, name, color) => {
        const cv = document.createElement('canvas'); cv.width = w; cv.height = h;
        const g = cv.getContext('2d'); g.fillStyle = color || '#2878dc'; g.fillRect(0, 0, w, h); g.fillStyle = '#ffa500'; g.beginPath(); g.arc(w / 2, h / 2, Math.min(w, h) / 4, 0, 7); g.fill();
        const blob = await new Promise(r => cv.toBlob(r, type));
        return new File([blob], name, { type });
      };
      const imgSize = b64 => new Promise(res => { const im = new Image(); im.onload = () => res({ w: im.naturalWidth, h: im.naturalHeight }); im.onerror = () => res(null); im.src = 'data:image/jpeg;base64,' + b64; });
      const hint = () => $('#uno-hint').textContent;
      U.pics = []; renderPics();
      ok('uno pictures: the box has an attach button, a hidden picture picker and a strip for the pictures, and the hint says pictures can be pasted or dropped', !!$('#uno .u-attach') && !!$('#uno-file') && $('#uno-file').accept === 'image/*' && $('#uno-file').multiple && !!$('#uno-pics') && /paste or drop a picture/.test(hint()) && $('#uno-send').disabled);
      await addFiles([await mkFile(2400, 1600, 'image/png', 'shot.png')]);
      ok('uno pictures: a big picture goes through the page\'s add function and shows as a thumbnail with an x', U.pics.length === 1 && $$('#uno-pics .u-pic').length === 1 && !!$('#uno-pics .u-pic button') && $('#uno-pics').classList.contains('on'), String(U.pics.length));
      const p0 = U.pics[0], big = await imgSize(p0.data), tiny = await imgSize(p0.thumb);
      ok('uno pictures: it was redrawn as a JPEG of 1568 pixels on the long side, with a 240 pixel preview', p0.mime === 'image/jpeg' && !!big && big.w === 1568 && big.h === 1045 && !!tiny && tiny.w === 240 && tiny.h === 160 && p0.data.length < 4500000 && p0.data.slice(0, 4) === '/9j/', JSON.stringify({ big, tiny, len: p0.data.length }));
      ok('uno pictures: with a picture and no words the send button is on', !$('#uno-send').disabled);
      // a pasted picture (a real paste event with the picture on the clipboard)
      const dt = new DataTransfer(); dt.items.add(await mkFile(300, 200, 'image/png', 'pasted.png', '#a03030'));
      const pev = new ClipboardEvent('paste', { clipboardData: dt, bubbles: true, cancelable: true });
      $('#uno-in').dispatchEvent(pev);
      await waitFor(() => U.pics.length === 2, 5000);
      ok('uno pictures: a pasted picture is added, nothing is typed into the box, and a small one is not enlarged (300x200)', U.pics.length === 2 && pev.defaultPrevented && $('#uno-in').value === '' && U.pics[1].w === 300 && U.pics[1].h === 200, JSON.stringify(U.pics.map(p => [p.w, p.h])));
      // a dropped picture
      const dt2 = new DataTransfer(); dt2.items.add(await mkFile(640, 400, 'image/jpeg', 'dropped.jpg', '#30a050'));
      const over = new DragEvent('dragover', { dataTransfer: dt2, bubbles: true, cancelable: true });
      $('#uno').dispatchEvent(over);
      const lit = $('#uno').classList.contains('drop');
      const drop = new DragEvent('drop', { dataTransfer: dt2, bubbles: true, cancelable: true });
      $('#uno-stream').dispatchEvent(drop);
      await waitFor(() => U.pics.length === 3, 5000);
      ok('uno pictures: a dropped picture is added (the screen lights up while it is over), and the drop is never left to open the file in this window', U.pics.length === 3 && over.defaultPrevented && lit && drop.defaultPrevented && !$('#uno').classList.contains('drop'));
      // attach: the file picker's change event
      const dt3 = new DataTransfer(); dt3.items.add(await mkFile(200, 200, 'image/png', 'picked.png', '#7050c0'));
      $('#uno-file').files = dt3.files; $('#uno-file').dispatchEvent(new Event('change', { bubbles: true }));
      await waitFor(() => U.pics.length === 4, 5000);
      ok('uno pictures: the attach button\'s picker adds one too: four now', U.pics.length === 4 && $$('#uno-pics .u-pic').length === 4);
      const dt4 = new DataTransfer(); dt4.items.add(await mkFile(100, 100, 'image/png', 'fifth.png'));
      await addFiles(dt4.files);
      ok('uno pictures: a fifth is refused with "Up to 4 pictures per message."', U.pics.length === 4 && hint() === 'Up to 4 pictures per message.' && $('#uno-hint').classList.contains('warn'), hint());
      await addFiles([new File(['hello'], 'a.txt', { type: 'text/plain' })]);
      ok('uno pictures: a file that is not a picture is refused with "That file is not a picture."', U.pics.length === 4 && hint() === 'That file is not a picture.', hint());
      U.pics.pop(); renderPics();                               // room for one again: a file that only has a picture's name must be refused for what it is, not for the count
      await addFiles([new File(['not really a png'], 'fake.png', { type: 'image/png' })]);
      ok('uno pictures: a file that only has a picture\'s name is refused the same way', U.pics.length === 3 && hint() === 'That file is not a picture.', hint());
      await addFiles([await mkFile(200, 200, 'image/png', 'picked-again.png', '#7050c0')]);
      await sleep(100); await cap('uno-9-pictures-strip');
      $('#uno-pics .u-pic button').click();
      ok('uno pictures: the x takes a picture out again', U.pics.length === 3 && $$('#uno-pics .u-pic').length === 3);
      // send them with words
      const info0 = await rpc('uno', { do: 'selfInfo' });
      const ta = $('#uno-in'); ta.value = 'what is in these'; ta.dispatchEvent(new Event('input'));
      $('#uno-send').click();
      ok('uno pictures: sending clears the strip and the box at once', !!(await waitFor(() => U.pics.length === 0 && $$('#uno-pics .u-pic').length === 0 && ta.value === '', 3000)));
      ok('uno pictures: his bubble shows the three previews first, then his words, and the agent saw three pictures', !!(await waitFor(() => $$('#uno .u-msg.me .u-bub').some(b => /what is in these/.test(b.textContent) && b.querySelectorAll('img').length === 3 && b.firstElementChild.classList.contains('u-imgs')), 6000)) && !!(await waitFor(agentSays(/You said: what is in these \| I see 3 picture\(s\)/), 8000)));
      await waitFor(() => U.status.state === 'ready', 6000);
      await cap('uno-9-pictures-bubble');
      const info1 = await rpc('uno', { do: 'selfInfo' });
      const newImgs = (info1.userImages || []).slice((info0.userImages || []).length), newBlocks = (info1.userBlocks || []).slice((info0.userBlocks || []).length);
      ok('uno pictures: the fake server saw three JPEGs, first in the message, then the words (blocks: image, image, image, text)', newImgs.length === 3 && newImgs.every(i => i.mime === 'image/jpeg' && i.firstByte === 255) && newBlocks.join() === 'image,image,image,text', JSON.stringify({ newImgs: newImgs.length, newBlocks }));
      // a picture on its own
      await addFiles([await mkFile(500, 300, 'image/png', 'alone.png')]);
      $('#uno-send').click();
      ok('uno pictures: a picture on its own is sent, and the agent answers', !!(await waitFor(agentSays(/You said nothing \| I see 1 picture\(s\)/), 8000)) && $$('#uno .u-msg.me .u-bub.pics-only').length >= 1);
      await waitFor(() => U.status.state === 'ready', 6000);
      const info2 = await rpc('uno', { do: 'selfInfo' });
      ok('uno pictures: with no text block at all (blocks: image)', (info2.userBlocks || []).slice(-1)[0] === 'image', JSON.stringify((info2.userBlocks || []).slice(-2)));
      // a message that did not go through gives the words and the picture back (a damaged picture is made up on purpose: the page never makes one)
      U.pics = [{ id: 'bad1', mime: 'image/jpeg', data: 'not*base64', thumb: '' }]; renderPics();
      ta.value = 'with a damaged picture'; ta.dispatchEvent(new Event('input'));
      $('#uno-send').click();
      ok('uno pictures: a damaged picture is refused by the host in words he can read, and his words and the picture come back to the box', !!(await waitFor(() => $$('#uno .u-note.lvl-error').some(n => /damaged/.test(n.textContent)) && ta.value === 'with a damaged picture' && U.pics.length === 1, 6000)), $$('#uno .u-note').map(n => n.textContent).join(' | '));
      U.pics = []; renderPics(); ta.value = ''; ta.dispatchEvent(new Event('input'));
      ok('uno pictures: and nothing of that reached the fake server', ((await rpc('uno', { do: 'selfInfo' })).userBlocks || []).length === (info2.userBlocks || []).length);
    }
    // the host side of the conversation, seen from the fake server
    const info = await rpc('uno', { do: 'selfInfo' });
    ok('uno: the host made one session for all of this, with the key right on every call and no bad key', info.creates === 1 && info.badKeys === 0 && info.requests > 10, JSON.stringify({ c: info.creates, b: info.badKeys, r: info.requests }));
    ok('uno: the screen tool results carried pictures', (info.toolResults || []).filter(r => r.hasImage && r.imageBytes > 2000).length >= 2);
    // the real Recycle Bin lookup (the same one Uno makes before a delete) must not crash and must make sense; no number of this PC is asserted (the delete's own checks use a fixed bin)
    const bin = await rpc('uno', { do: 'selfBin' });
    ok('uno files: the real Recycle Bin lookup of the system drive works (the size call says OK; it is readable with a limit above 0 and a size that is not negative, or the drive has no bin settings of its own)',
      !!bin && bin.threw === false && bin.hr === 0 && bin.sizeNow >= 0 && (bin.readable ? (bin.max > 0 && bin.used >= 0) : /no Recycle Bin settings/.test(bin.why || '')), JSON.stringify(bin));
    // setup screens, for looking at
    U.previewSetup = true; renderAll();
    ok('uno: the setup screen shows the key, the ids and a test button', !!$('#uno .u-setup') && !!$('#uno-key') && !!$('#uno-agent') && !!$('#uno-env') && !!$('#uno [data-uno="test"]'));
    ok('uno: the key box hides what is typed', $('#uno-key').type === 'password');
    ok('uno: the setup screen has a workspace id box (a key not tied to a workspace needs it)', !!$('#uno-ws') && $('#uno-ws').placeholder === 'wrkspc_…');
    // a key pasted but not saved yet: "Test the connection" saves it first, clears the box, then tests
    $('#uno-key').value = 'sk-ant-api03-SELFTESTKEY0123456789abcdefgh';
    $('#uno [data-uno="test"]').click();
    ok('uno: Test the connection saves a pasted key first and clears the box', !!(await waitFor(() => $('#uno-key') && $('#uno-key').value === '' && /Saved/.test(($('#uno-keyline') || {}).textContent || ''), 10000)), ($('#uno-keyline') || {}).textContent);
    ok('uno: and then it tests the connection', !!(await waitFor(() => /Connected/.test(($('#uno-testline') || {}).textContent || ''), 10000)), ($('#uno-testline') || {}).textContent);
    await sleep(150); await cap('uno-5-setup');
    U.previewSetup = false; renderAll();
    sheet(true);
    ok('uno: settings opens as a sheet with the cap, the brief time and what is always allowed', !!$('#uno-budget') && !!$('#uno-brief') && $('#uno').classList.contains('sheet') && /Always allowed/.test($('#uno-sheet').textContent));
    ok('uno: and it has no "minutes one yes for your screen lasts" any more (his screen asks for nothing, so there is no yes to time)', !$('#uno-mins') && !/one yes for your screen/.test($('#uno-sheet').textContent));
    await sleep(150); await cap('uno-6-settings');
    {   // the settings are a floating dialog in the middle of the window (Storm, 4 Nov 2026, 16:19: "I don't like the Uno settings being on the right. Make it floating in the middle")
      await sleep(350);                        // the open animation (a fade and a slight scale) is done
      const box = $('#uno-sheet'), rect = e => e.getBoundingClientRect(), W = window.innerWidth, H = window.innerHeight, cs = getComputedStyle(box), gear = $('#uno .u-head [data-uno="settings"]');
      const r0 = rect(box), where = JSON.stringify({ l: Math.round(r0.left), t: Math.round(r0.top), r: Math.round(r0.right), b: Math.round(r0.bottom), W, H });
      ok('uno settings: a floating dialog, centred in the middle of the window on both axes (within 3 px)', Math.abs((r0.left + r0.right) / 2 - W / 2) <= 3 && Math.abs((r0.top + r0.bottom) / 2 - H / 2) <= 3 && cs.position === 'absolute' && box.getAttribute('role') === 'dialog' && box.getAttribute('aria-modal') === 'true', where);
      ok('uno settings: fully inside the window, 560 px wide at most, no longer stuck to the right edge', r0.left >= 0 && r0.top >= 0 && r0.right <= W && r0.bottom <= H && r0.width <= 560.5 && W - r0.right > 16 && r0.left > 16, where);
      ok('uno settings: no more than 86% of the window high, and it scrolls inside itself when it is taller than that', r0.height <= H * 0.86 + 1 && cs.overflowY === 'auto', where);
      ok('uno settings: a rounded card with a soft shadow in the same dark look, and the dim backdrop behind it', parseFloat(cs.borderTopLeftRadius) >= 14 && /rgba\(0, 0, 0/.test(cs.boxShadow) && /rgb\(13, 8, 25\)/.test(cs.backgroundColor) && getComputedStyle($('#uno .u-sheet-bg')).opacity === '1');
      ok('uno settings: the keyboard focus went into it', box.contains(document.activeElement));
      await cap('uno-9-settings-middle');
      // a narrow window: the page cannot resize the real window, so Uno itself is made 420 px wide
      const unoEl = $('#uno');
      unoEl.style.right = 'auto'; unoEl.style.width = '420px';
      await sleep(300);
      const rn = rect(box), uw = unoEl.getBoundingClientRect().width, narrow = JSON.stringify({ l: Math.round(rn.left), r: Math.round(rn.right), t: Math.round(rn.top), b: Math.round(rn.bottom), uw, H });
      ok('uno settings: in a narrow window (420 px) it fills the width with a 16 px margin on each side', Math.abs(rn.left - 16) <= 1.5 && Math.abs(rn.right - (uw - 16)) <= 1.5, narrow);
      ok('uno settings: and in the narrow window it is still centred top to bottom and fully inside', Math.abs((rn.top + rn.bottom) / 2 - H / 2) <= 3 && rn.top >= 0 && rn.bottom <= H && rn.height <= H * 0.86 + 1, narrow);
      await cap('uno-9b-settings-narrow');
      unoEl.style.right = ''; unoEl.style.width = '';
      await sleep(300);
      // the keyboard stays inside while it is open
      const foc = $$('button, input, select, textarea', box).filter(x => !x.disabled && x.offsetParent !== null);
      foc[foc.length - 1].focus();
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', bubbles: true }));
      ok('uno settings: Tab from the last control goes to the first (the keyboard stays in the dialog)', document.activeElement === foc[0], String(document.activeElement && document.activeElement.id));
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true, bubbles: true }));
      ok('uno settings: Shift+Tab from the first goes to the last', document.activeElement === foc[foc.length - 1]);
      // every way of closing it, and the keyboard goes back to the gear
      $('#uno .u-sheet-bg').click();
      ok('uno settings: a click on the backdrop closes it, and the keyboard goes back to the gear', !U.sheet && !unoEl.classList.contains('sheet') && document.activeElement === gear);
      await sleep(300);
      ok('uno settings: closed, it is hidden after its fade (it cannot be seen or focused)', getComputedStyle(box).visibility === 'hidden' && getComputedStyle(box).opacity === '0');
      gear.click();
      await sleep(100);
      ok('uno settings: the gear opens it again with the keyboard inside', U.sheet && box.contains(document.activeElement));
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
      ok('uno settings: Escape closes it, Uno stays open behind it, and the keyboard is back on the gear', !U.sheet && U.open && !!$('#uno.open') && document.activeElement === gear);
      sheet(true); await sleep(100);
      $('#uno-sheet [data-uno="sheetclose"]').click();
      ok('uno settings: the cross closes it', !U.sheet && !unoEl.classList.contains('sheet') && document.activeElement === gear);
      sheet(true); await sleep(100);
      $('#uno-budget').value = '7.5';
      $('#uno [data-uno="savemore"]').click();
      ok('uno settings: Save still works from the dialog: the cap is saved in the host (7.50) and the dialog closes', !!(await waitFor(() => U.status.budgetCents === 750, 4000)) && !U.sheet, String(U.status.budgetCents));
      await call({ do: 'setConfig', budgetCents: 500 });
      await waitFor(() => U.status.budgetCents === 500, 4000);
      sheet(true); await sleep(100);
      $('#uno-sheet').scrollTop = 0;
    }
    sheet(false);
    {   // the steps Lightning takes are folded: ONE row per run of steps (Storm, 4 Nov 2026: "This should be collapsed by default cause this is annoying")
      sheet(false);
      const mk = (id, tool, act, text, state, extra) => Object.assign({ id: 'gz-' + id, t: 'activity', tool, act, text, state: state || 'ok' }, extra || {});
      const push = it => onEvent({ kind: 'item', item: it });
      const grps = () => $$('#uno-wrap .u-grp');
      const g0 = grps().length;
      const fullPath = 'C:\\Users\\you\\Documents\\Projects\\Coreshell\\Vault\\Projects\\Squall Uno.md';
      push({ id: 'gz-u', t: 'user', text: 'Read the EVO notes about Squall' });
      push(mk('a1', 'pc_files', 'list', 'Looked in C:\\…\\Coreshell\\Vault (12 items)', 'ok', { path: 'C:\\Users\\you\\Documents\\Projects\\Coreshell\\Vault', detail: 'C:\\Users\\you\\Documents\\Projects\\Coreshell\\Vault has 12 items.' }));
      push(mk('a2', 'pc_files', 'list', 'Looked in C:\\…\\Vault\\Projects (9 items)', 'ok'));
      push(mk('a3', 'pc_files', 'read', 'Read C:\\…\\Vault\\Projects\\Squall Uno.md (14 KB)', 'ok', { path: fullPath, detail: 'Read ' + fullPath + ' (14 KB)' }));
      push(mk('a4', 'pc_files', 'read', 'Read C:\\…\\Vault\\Projects\\Orbit.md (9 KB)', 'ok'));
      push(mk('a5', 'pc_files', 'read', 'Read C:\\…\\Vault\\Projects\\Nimbus.md (6 KB)', 'ok'));
      push(mk('a6', 'pc_files', 'read', 'Read C:\\Users\\you\\Documents\\Projects\\Coreshell\\Vault\\Learnings\\Learnings log with a very long name for a note.md (31 KB)', 'ok', { path: 'C:\\Users\\you\\Documents\\Projects\\Coreshell\\Vault\\Learnings\\Learnings log with a very long name for a note.md' }));
      push({ id: 'gz-m', t: 'agent', text: 'Here is what the notes say.' });
      await sleep(100);
      const gs = grps().slice(g0), first = gs[0];
      ok('uno steps: the six steps between his message and its answer are ONE folded row, not six lines', gs.length === 1 && !!first && $$('.u-act', first).length === 6 && first.dataset.grp === 'gz-a1', String(gs.length));
      ok('uno steps: folded by default: the list is hidden, the row says so (aria-expanded false) and tells what happened in a few words', !first.classList.contains('open') && getComputedStyle($('.u-grp-list', first)).display === 'none' && $('.u-grp-h', first).getAttribute('aria-expanded') === 'false' && $('.u-grp-s', first).textContent === 'Looked in 2 folders, read 4 files', $('.u-grp-s', first).textContent);
      await sleep(80); await cap('uno-10-steps-collapsed');
      $('.u-grp-h', first).click();
      ok('uno steps: a click opens it: six lines, one line each, and no grey second copy of the same words', first.classList.contains('open') && getComputedStyle($('.u-grp-list', first)).display !== 'none' && $$('.u-act', first).length === 6 && $$('.u-act-d', first).length === 0
        && $$('.u-act', first).every(r => r.getBoundingClientRect().height < 24 && getComputedStyle($('.u-act-t', r)).whiteSpace === 'nowrap') && $('.u-grp-h', first).getAttribute('aria-expanded') === 'true');
      await sleep(60);
      ok('uno steps: and the opened list is in view (not left below the edge of the chat)', (() => { const lr = $('.u-grp-list', first).getBoundingClientRect(), sr = $('#uno-stream').getBoundingClientRect(); return lr.bottom <= sr.bottom + 1 && lr.top >= sr.top - 1; })());
      ok('uno steps: a long line is shortened in the middle with an ellipsis (77 characters at most), and the tooltip has the whole line, the full path and the result',
        (() => { const r = $$('.u-act', first)[5], t = $('.u-act-t', r).textContent; return /…/.test(t) && t.length <= 77 && t.indexOf('Read C:') === 0 && /Learnings log with a very long name for a note\.md \(31 KB\)/.test(r.title) && r.title.indexOf('Vault\\Learnings') > 0; })() && $$('.u-act', first)[2].title.indexOf(fullPath) >= 0 && /14 KB/.test($$('.u-act', first)[2].title));
      await sleep(80); await cap('uno-11-steps-open');
      // a step in a row he opened does not close it
      push({ id: 'gz-u2', t: 'user', text: 'And one more thing' });
      push(mk('b1', 'pc_files', 'list', 'Looking in C:\\…\\Vault', 'run'));
      await sleep(60);
      let g2 = grps().pop();
      ok('uno steps: a step that is running shows a spinner and its own words in the folded row', !!$('.u-spin', g2) && /Looking in/.test($('.u-grp-s', g2).textContent) && !g2.classList.contains('open') && getComputedStyle($('.u-spin', g2)).animationName === 'unoSpin');
      $('.u-grp-h', g2).click();
      push(mk('b2', 'pc_files', 'read', 'Reading C:\\…\\Vault\\Projects\\Squall Uno.md', 'run'));
      await sleep(60);
      g2 = grps().pop();
      ok('uno steps: a new step in a row he opened does not close it: two lines, and the row shows the newest step with the count', g2.classList.contains('open') && $$('.u-act', g2).length === 2 && /Reading/.test($('.u-grp-s', g2).textContent) && /2 steps/.test($('.u-grp-s', g2).textContent) && !!$('.u-spin', g2));
      onEvent({ kind: 'update', id: 'gz-b1', patch: { state: 'ok', text: 'Looked in C:\\…\\Vault (12 items)' } });
      onEvent({ kind: 'update', id: 'gz-b2', patch: { state: 'err', text: 'Could not read C:\\…\\Squall Uno.md', detail: 'That place is off limits.' } });
      await sleep(60);
      g2 = grps().pop();
      ok('uno steps: a failed step puts a red mark and "1 failed" in the row, the spinner is gone, and the row stays open',
        !$('.u-spin', g2) && /1 failed/.test($('.u-grp-x', g2).textContent) && g2.classList.contains('open') && getComputedStyle($('.u-grp-x i', g2)).backgroundColor === 'rgb(248, 113, 113)' && $('.u-grp-h', g2).classList.contains('st-err') && $$('.u-act.st-err', g2).length === 1, $('.u-grp-h', g2).textContent);
      // mixed tools say "Used N tools"; a single step shows its own words
      push({ id: 'gz-u3', t: 'user', text: 'Check the screen and the list' });
      push(mk('c1', 'computer', 'screenshot', 'Using the Starx PC: screenshot'));
      push(mk('c2', 'squall_todo', 'list', 'Reading your To do list'));
      push(mk('c3', 'bash', '', 'ls /mnt/session', 'ok', { sandbox: true }));
      push({ id: 'gz-m3', t: 'agent', text: 'Done.' });
      push({ id: 'gz-u4', t: 'user', text: 'Just the list' });
      push(mk('d1', 'squall_todo', 'list', 'Reading your To do list'));
      await sleep(80);
      const gl = grps();
      ok('uno steps: mixed tools say "Used 3 tools", and a single step shows its own words', $('.u-grp-s', gl[gl.length - 2]).textContent === 'Used 3 tools' && $('.u-grp-s', gl[gl.length - 1]).textContent === 'Reading your To do list');
      // the open or closed state survives a full redraw of the page's list (the opened row is still open, the others still folded)
      U.body = ''; renderAll();
      await sleep(60);
      const again = grps().slice(g0);
      ok('uno steps: after the whole list is drawn again the row he opened is still open and the others are still folded', again.length === 4 && again[0].classList.contains('open') && again[1].classList.contains('open') && !again[2].classList.contains('open') && !again[3].classList.contains('open'), again.map(g => g.classList.contains('open')).join());
      // out of the way: the synthetic items go, the list is drawn again from what is real
      U.items = U.items.filter(i => !/^gz-/.test(i.id)); U.byId = new Map(U.items.map(i => [i.id, i]));
      ['gz-a1', 'gz-b1', 'gz-c1', 'gz-d1'].forEach(k => U.grpOpen.delete(k));
      U.body = ''; renderAll();
    }
    {   // a refreshed session keeps the thread (Storm, 4 Nov 2026: after an update he asked "How do you know that?" about Lightning's own earlier line, and the fresh session said "no earlier message from me")
      await waitFor(() => U.status.state === 'ready', 8000);
      await rpc('uno', { do: 'selfFresh' });                      // the host drops its session the way an update does; the feed stays as it is
      const nBefore = ((await rpc('uno', { do: 'selfInfo' })).userTexts || []).length, mine0 = $$('#uno .u-msg.me').length;
      await typeAndSend('what did I ask you a moment ago?');
      ok('uno refresh: Lightning answers to his new words after the refresh', !!(await waitFor(agentSays(/You said: what did I ask you a moment ago\?/), 12000)));
      const sent1 = ((await rpc('uno', { do: 'selfInfo' })).userTexts || []).slice(nBefore), first = sent1[0] || '';
      ok('uno refresh: the first message of the refreshed session carries the conversation so far (the frame, then "Storm:" and "Lightning:" lines, oldest first, at most 20) and ends with his new words',
        sent1.length === 1 && first.indexOf('[Squall: The session was refreshed because your tools changed. This is the conversation so far; continue it naturally and never say you have no earlier messages.]\n') === 0
        && /\nStorm: /.test(first) && /\nLightning: /.test(first) && (first.match(/\n(Storm|Lightning): /g) || []).length <= 20
        && first.indexOf('\n[End of the conversation so far. Storm\'s new message follows.]\n\nwhat did I ask you a moment ago?') > 0 && first.length < 14000, first.slice(0, 260));
      ok('uno refresh: his bubble is shown once, with only his words (no frame, no stray message from elsewhere in the feed)', $$('#uno .u-msg.me').length === mine0 + 1 && !U.items.some(i => i.t === 'user' && (/^\[Squall/.test(i.text || '') || i.elsewhere)));
      await waitFor(() => U.status.state === 'ready', 8000);
      await typeAndSend('and one more?');
      ok('uno refresh: and Lightning answers that too', !!(await waitFor(agentSays(/You said: and one more\?/), 12000)));
      const sent2 = ((await rpc('uno', { do: 'selfInfo' })).userTexts || []).slice(nBefore + 1);
      ok('uno refresh: the NEXT message carries nothing (the session goes on)', sent2.length === 1 && sent2[0] === 'and one more?', JSON.stringify(sent2).slice(0, 200));
      await waitFor(() => U.status.state === 'ready', 8000);
    }
    // Escape closes it and Squall is still there
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    ok('uno: Escape closes it and the rest of Squall is behind it', !$('#uno.open') && !!$('#team') && !!$('#center'));
  }

  window.Uno = { open, close, selfTest, needsSetup, LOOK, state: U, look: A, fitSize, moodOf };
  // the host may already know the state (a session, a card waiting): ask once, a moment after the page loads
  setTimeout(refresh, 2500);
})();
