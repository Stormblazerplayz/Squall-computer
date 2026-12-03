// CPU cost of the page while Chief works (the orb open): open his chat, set Chief working, then switch parts of the page off by the #hash to see what each costs.
//   #edge-off = no colour edge round the pill, #dots-off = no ring of dots, #bg-off = no background motes, #all-off = all three, (none) = as it is
// measure_cpu.py runs each variant for 10 s in real time and prints the Chrome process tree's CPU use.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H) return;
    H.S.sounds = 'off';
    H.openChat('dm:Chief'); await sleep(400);
    const chief = H.S.byName['Chief'];
    chief.status = 'working'; chief.activity = 'Reading app.js'; H.S.headHold = {}; H.renderChatHead();
    const v = location.hash.replace('#', '');
    const css = [];
    if (/edge-off|all-off/.test(v)) css.push('.orb-edge { animation: none !important; display: none !important; }');
    if (/dots-off|all-off/.test(v)) css.push('.orb-ring, .orb-ring i { animation: none !important; display: none !important; }');
    if (/bg-off|all-off/.test(v)) css.push('#bg-fx { display: none !important; }');
    if (/anim-off/.test(v)) css.push('*, *::before, *::after { animation: none !important; transition: none !important; }');
    if (css.length) { const st = document.createElement('style'); st.textContent = css.join('\n'); document.head.appendChild(st); }
    if (/bg-off|all-off/.test(v)) { const c = document.getElementById('bg-fx'); if (c) c.remove(); }
    // keep the pill open for the whole measurement
    setInterval(() => { chief.status = 'working'; H.S.headHold = {}; H.renderChatHead(); }, 1500);
  })();
})();
