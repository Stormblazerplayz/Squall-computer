# python save_sfx.py <harness-dir> <out-dir> [window width height]
# Runs run_probe.py's page (the harness folder must hold probe_sfx.js) and saves each SOUND line's spectrogram as <out-dir>\<name>.png and prints its numbers.
import sys, os, re, base64, subprocess, html, threading, time
from http.server import BaseHTTPRequestHandler, HTTPServer
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
class Wait(BaseHTTPRequestHandler):
    def do_GET(self):
        time.sleep(1.0)
        self.send_response(200); self.send_header('Access-Control-Allow-Origin', '*'); self.send_header('Content-Length', '2'); self.end_headers(); self.wfile.write(b'ok')
    def log_message(self, *a): pass
srv = HTTPServer(('127.0.0.1', 8765), Wait)
threading.Thread(target=srv.serve_forever, daemon=True).start()
d = os.path.abspath(sys.argv[1]); out = os.path.abspath(sys.argv[2]); os.makedirs(out, exist_ok=True)
w = sys.argv[3] if len(sys.argv) > 3 else '900'
h = sys.argv[4] if len(sys.argv) > 4 else '881'
chrome = r'C:\Program Files\Google\Chrome\Application\chrome.exe'
url = 'file:///' + d.replace(os.sep, '/') + '/index.html'
prof = os.path.join(d, '_profile')
r = subprocess.run([chrome, '--headless=new', '--disable-gpu', '--no-sandbox', '--allow-file-access-from-files', '--hide-scrollbars', '--mute-audio',
                    '--window-size=%s,%s' % (w, h), '--virtual-time-budget=60000', '--user-data-dir=' + prof, '--dump-dom', url], capture_output=True, timeout=240)
dom = r.stdout.decode('utf-8', 'replace')
m = re.search(r'<pre id="__report"[^>]*>(.*?)</pre>', dom, re.S)
rep = html.unescape(m.group(1)) if m else 'NO REPORT (dom %d chars)' % len(dom)
for line in rep.split('\n'):
    mm = re.match(r'SOUND (\S+) (.*) png data:image/png;base64,(\S+)', line)
    if mm:
        open(os.path.join(out, mm.group(1) + '.png'), 'wb').write(base64.b64decode(mm.group(3)))
        print(mm.group(1), mm.group(2))
    else:
        print(line[:300])
import shutil
shutil.rmtree(prof, ignore_errors=True)
srv.shutdown()
