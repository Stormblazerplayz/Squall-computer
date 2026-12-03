# Squall page harness: a copy of the REAL page (next\web) with a stub host in front of it, so headless Chrome can render it, click through it and measure it.
#   python make_harness.py <out-dir> <probe.js> [web-dir]
# The stub answers the host calls the page makes at start-up (init: a demo team and Storm's real saved settings, without his chats), records teamSetFlag / inboxPut /
# closeWarm calls (window.__flagCalls, window.__inbox, window.__closeWarm), counts the audio nodes the page creates (window.__audio), and hands the page's own
# internals to the probe through the seam app.js offers (window.__squallHarness -> window.__H). The probe is appended to the page and writes its findings into
# <pre id="__report">, which run_probe.py prints. Nothing here touches the real Squall: no host, no files outside <out-dir>.
import sys, os, json, shutil, re

here = os.path.dirname(os.path.abspath(__file__))
out = sys.argv[1]
probe = open(sys.argv[2], encoding='utf-8').read()
web = sys.argv[3] if len(sys.argv) > 3 else os.path.normpath(os.path.join(here, '..', '..', 'web'))
if os.path.exists(out):
    shutil.rmtree(out)
os.makedirs(out)
for f in os.listdir(web):
    p = os.path.join(web, f)
    if os.path.isfile(p) and not re.search(r'\.pre-|\.bak|\.broken|\[', f) and os.path.getsize(p) > 0:
        shutil.copy(p, os.path.join(out, f))

# Storm's real settings (sounds, sidebar widths, look...) but none of his chats
st = {}
try:
    st = json.load(open(os.path.join(os.environ['APPDATA'], 'Squall', 'state.json'), encoding='utf-8'))
except Exception:
    st = {'v': 2}
st['chats'] = []
st['seen'] = {}
st['updates'] = []
team = {'agents': [
    {'name': 'Chief', 'role': 'Chief', 'color': '#3D9BE9', 'lead': True},
    {'name': 'Chip', 'role': 'Coder', 'color': '#4FE3C1'},
    {'name': 'Barry', 'role': 'Designer', 'color': '#F472B6'},
    {'name': 'Fox', 'role': 'Researcher', 'color': '#F59E4B'},
    {'name': 'Laptop', 'role': 'Laptop session', 'color': '#A78BFA'},
    {'name': 'Obsidian', 'role': 'Notes', 'color': '#8B5CF6', 'vault': 'write'}],
    'rules': '', 'routines': []}
# the real team.json gives EVERY bot Squall's own brief in "prompt" (650-870 characters): a probe must see data like that, or a feature that mistakes it for something else passes here (30 Nov)
for _a in team['agents']:
    _a['prompt'] = "You are %s, one of Storm's AI team inside his app Squall. Like everyone on the team you work with real tools and report back plainly." % _a['name']

stub = r"""
window.__errs = [];
window.addEventListener('error', function (e) { window.__errs.push(String(e.message) + ' @' + String(e.filename || '').split('/').pop() + ':' + e.lineno); });
window.addEventListener('unhandledrejection', function (e) { window.__errs.push('rej: ' + String(e.reason && e.reason.message || e.reason)); });
(function () {
  const TEAM = __TEAM__, STATE = __STATE__;
  const reply = m => {
    switch (m.cmd) {
      case 'init': return { team: TEAM, state: STATE, mock: true, selftest: false, livetest: false, probe: false, claude: '', claudeFound: false, workDir: 'C:\\w', memoryDir: '', memoryFound: false, version: 'harness', pasteDir: '', strip: false, minimized: false };
      case 'voiceEngines': return {};
      case 'authStatus': return { loggedIn: true, authMethod: 'demo' };
      case 'teamNow': return { agents: TEAM.agents, routines: [] };
      case 'inboxPut': window.__inbox = (window.__inbox || []).concat([m.args]); return { alive: true };
      case 'inboxAlive': return { alive: typeof window.__alive === 'function' ? !!window.__alive(m.args && m.args.agent) : false };   // a probe sets window.__alive(name) to say which fixture sessions listen (default: nobody, as before)
      case 'closeWarm': window.__closeWarm = (window.__closeWarm || 0) + 1; return true;
      case 'log': window.__logs = (window.__logs || []).concat([String(m.args && m.args.msg || '')]); return null;   // the page's own log lines (the drive logs every note it sends)
      case 'run': window.__runs = (window.__runs || []).concat([m.args]); return null;   // a local (headless) bot run: recorded, never started
      case 'saveImage': window.__saved = (window.__saved || []).concat([m.args && m.args.name]); return { path: 'C:\\w\\paste-harness-' + (window.__saved.length) + '.png', url: m.args && m.args.data };   // a pasted picture: the host saves it and answers its path
      case 'teamSetFlag': {
        const a = TEAM.agents.find(x => x.name === m.args.name);
        if (a) { if (m.args.value == null || m.args.value === '') delete a[m.args.key]; else a[m.args.key] = m.args.value; }
        window.__flagCalls = (window.__flagCalls || []).concat([m.args]);
        return { name: m.args.name, key: m.args.key, value: m.args.value };
      }
      default: return null;
    }
  };
  let handler = null;
  window.chrome = { webview: {
    addEventListener: function (t, fn) { handler = fn; },
    postMessage: function (m) { setTimeout(function () { try { handler && handler({ data: { id: m.id, ok: true, result: reply(m) } }); } catch (e) { window.__errs.push('stub: ' + e.message); } }, 0); }
  } };
  window.__TEAM = TEAM;
  window.__emit = function (obj) { handler && handler({ data: obj }); };   // a host event: {event:'mirror', ...}
  window.__squallHarness = function (h) { window.__H = h; };
  // the sounds the page asks the audio engine for (a headless browser has no speakers)
  window.__audio = { osc: 0, noise: 0, resumed: 0, states: [] };
  const AC0 = window.AudioContext || window.webkitAudioContext;
  if (AC0) {
    const co = AC0.prototype.createOscillator, cb = AC0.prototype.createBufferSource, rs = AC0.prototype.resume;
    AC0.prototype.createOscillator = function () { window.__audio.osc++; return co.apply(this, arguments); };
    AC0.prototype.createBufferSource = function () { window.__audio.noise++; return cb.apply(this, arguments); };
    AC0.prototype.resume = function () { window.__audio.resumed++; window.__audio.states.push(this.state); return rs.apply(this, arguments); };
  }
})();
"""
stub = stub.replace('__TEAM__', json.dumps(team)).replace('__STATE__', json.dumps(st))
html = open(os.path.join(out, 'index.html'), encoding='utf-8').read()
html = html.replace('<head>', '<head><script>' + stub + '</script>', 1)
html = html.replace('</body>', '<script>' + probe + '</script></body>')
open(os.path.join(out, 'index.html'), 'w', encoding='utf-8').write(html)
print('harness ready:', out)
