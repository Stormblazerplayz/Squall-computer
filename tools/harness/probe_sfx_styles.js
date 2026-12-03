// Renders Squall's own sound effects OFFLINE (an OfflineAudioContext stands in for the sound card), one after the other, and writes what each one is:
// length, peak, and a spectrogram picture (PNG, as a data URL). Nothing is played: a headless browser has no speakers.
// Names to render: window.__SFX_NAMES (set it in a line before this probe; default: the header orb's five). save_sfx.py turns the report into PNG files.
(function () {
  const sleep = ms => new Promise(r => setTimeout(r, ms));
  const rep = document.createElement('pre'); rep.id = '__report'; rep.style.cssText = 'position:fixed;left:-9999px'; document.body.appendChild(rep);
  const SR = 44100, SLOT = 3.2;
  window.__off = 0; window.__ctxs = [];
  const STYLES = window.__STYLES || ['glass', 'holo', 'reactor', 'soft'], CUES = ['orbOpen', 'orbClose', 'orbGather', 'orbBloom', 'orbRing'];
  window.__SFX_NAMES = []; STYLES.forEach(st => CUES.forEach(c => window.__SFX_NAMES.push(st + '-' + c)));
  class OfflineAC extends OfflineAudioContext {
    constructor() { super(2, Math.round(SR * (((window.__SFX_NAMES || [1, 2, 3, 4, 5]).length) * SLOT + 1)), SR); window.__ctxs.push(this); Object.defineProperty(this, 'currentTime', { get: () => window.__off }); }
    resume() { return Promise.resolve(); }
    suspend() { return Promise.resolve(); }
  }
  Object.defineProperty(OfflineAC.prototype, 'state', { get: () => 'running' });
  window.AudioContext = OfflineAC; window.webkitAudioContext = OfflineAC;

  function fft(re, im) {   // in place, radix-2
    const n = re.length;
    for (let i = 1, j = 0; i < n; i++) { let bit = n >> 1; for (; j & bit; bit >>= 1) j ^= bit; j ^= bit; if (i < j) { let t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; } }
    for (let len = 2; len <= n; len <<= 1) {
      const ang = -2 * Math.PI / len, wr = Math.cos(ang), wi = Math.sin(ang), half = len / 2;
      for (let i = 0; i < n; i += len) {
        let cr = 1, ci = 0;
        for (let k = 0; k < half; k++) {
          const ur = re[i + k], ui = im[i + k], xr = re[i + k + half], xi = im[i + k + half], vr = xr * cr - xi * ci, vi = xr * ci + xi * cr;
          re[i + k] = ur + vr; im[i + k] = ui + vi; re[i + k + half] = ur - vr; im[i + k + half] = ui - vi;
          const nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
        }
      }
    }
  }
  function spectrogram(x) {   // 0..12 kHz up the side, time along the bottom (3.2 s), colour = level (-90 dB black .. -20 dB white)
    const N = 1024, hop = 256, frames = Math.floor((x.length - N) / hop), top = Math.round(12000 / (SR / N));
    const c = document.createElement('canvas'); c.width = frames; c.height = top;
    const g = c.getContext('2d'), img = g.createImageData(frames, top);
    const re = new Float32Array(N), im = new Float32Array(N), win = new Float32Array(N);
    for (let i = 0; i < N; i++) win[i] = 0.5 - 0.5 * Math.cos(2 * Math.PI * i / N);
    for (let f = 0; f < frames; f++) {
      for (let i = 0; i < N; i++) { re[i] = x[f * hop + i] * win[i]; im[i] = 0; }
      fft(re, im);
      for (let b = 0; b < top; b++) {
        const mag = Math.sqrt(re[b] * re[b] + im[b] * im[b]) / (N / 4), db = 20 * Math.log10(mag + 1e-9);
        const v = Math.max(0, Math.min(1, (db + 90) / 70));
        const p = ((top - 1 - b) * frames + f) * 4;
        img.data[p] = Math.round(255 * Math.min(1, v * 2.2)); img.data[p + 1] = Math.round(255 * Math.max(0, Math.min(1, v * 2 - 0.5))); img.data[p + 2] = Math.round(255 * Math.max(0, Math.min(1, 0.3 + v * 1.1 - Math.max(0, v - 0.7) * 2)));
        img.data[p + 3] = 255;
      }
    }
    g.putImageData(img, 0, 0);
    return c.toDataURL('image/png');
  }
  (async function () {
    await sleep(2500);
    const H = window.__H; if (!H || !H.SFX) { rep.textContent = 'NO SEAM / NO SFX'; return; }
    const names = window.__SFX_NAMES;
    const lines = [], slots = [];
    names.forEach((label, i) => {
      window.__off = i * SLOT;
      const st = label.split('-')[0], name = label.split('-')[1];
      try { H.S.orbStyle = st; H.SFX[name](1); slots.push(label); } catch (e) { lines.push('ERR ' + label + ' ' + e.message); }
    });
    const ctx = window.__ctxs[0];
    if (!ctx) { rep.textContent = 'NO CONTEXT MADE: ' + lines.join(' | '); return; }
    rep.textContent = 'rendering ' + slots.join(',');
    // headless Chrome runs on VIRTUAL time, and an offline render takes REAL time: wait for it through a request to save_sfx.py's little server (a pending request holds virtual time back)
    let buf = null, tries = 0;
    ctx.startRendering().then(b => { buf = b; });
    while (!buf && tries++ < 400) { try { await fetch('http://127.0.0.1:' + (window.__WAIT_PORT || 8765) + '/sleep'); } catch (e) { await sleep(50); } }
    if (!buf) { rep.textContent = 'render did not finish: ' + lines.join(' | '); return; }
    const L = buf.getChannelData(0), R = buf.getChannelData(1);
    slots.forEach((name, i) => {
      const a = Math.round(i * SLOT * SR), n = Math.round(SLOT * SR), seg = new Float32Array(n);
      let peak = 0, last = 0;
      for (let k = 0; k < n; k++) { const v = (L[a + k] + R[a + k]) / 2; seg[k] = v; const m = Math.abs(v); if (m > peak) peak = m; }
      const thr = peak * 0.01;   // -40 dB under its own peak
      for (let k = n - 1; k >= 0; k--) { if (Math.abs(seg[k]) > thr) { last = k; break; } }
      let rms = 0, cnt = 0; for (let k = 0; k < Math.min(n, last + 1); k++) { rms += seg[k] * seg[k]; cnt++; }
      lines.push('SOUND ' + name + ' peak_dBFS ' + (20 * Math.log10(peak + 1e-9)).toFixed(1) + ' rms_dBFS ' + (10 * Math.log10(rms / Math.max(1, cnt) + 1e-12)).toFixed(1) + ' length_s ' + (last / SR).toFixed(2) + ' png ' + spectrogram(seg));
    });
    rep.textContent = lines.join('\n') + '\nERRS: ' + (window.__errs || []).slice(0, 3).join(' | ');
  })();
})();
