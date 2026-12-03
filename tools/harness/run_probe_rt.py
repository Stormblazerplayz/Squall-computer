# python run_probe_rt.py <harness-dir> [width] [height] [max_seconds]
# Like run_probe.py, but in REAL time (no virtual-time budget), so a probe can time a synchronous render with performance.now()
# (the virtual clock does not move while JS runs). Chrome dumps the page when it has LOADED, so the page is kept "loading" by an image
# from a tiny local server that answers only when the probe is done: the probe ends with `if (window.__RT) new Image().src = window.__RT;`.
import sys
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
import subprocess, re, os, html, shutil, threading, http.server, socketserver

d = os.path.abspath(sys.argv[1])
w = sys.argv[2] if len(sys.argv) > 2 else '1500'
h = sys.argv[3] if len(sys.argv) > 3 else '940'
maxs = int(sys.argv[4]) if len(sys.argv) > 4 else 60
evt = threading.Event()

class Q(http.server.BaseHTTPRequestHandler):
    def log_message(self, *a): pass
    def do_GET(self):
        if self.path.startswith('/done'):
            evt.set(); self.send_response(204); self.end_headers(); return
        evt.wait(maxs)   # /hang: held until the probe says it is done
        self.send_response(204); self.end_headers()

class S(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True

srv = S(('127.0.0.1', 0), Q); port = srv.server_address[1]
threading.Thread(target=srv.serve_forever, daemon=True).start()

idx = os.path.join(d, 'index.html')
src = open(idx, encoding='utf-8').read()
inject = '<script>window.__RT="http://127.0.0.1:%d/done";</script><img src="http://127.0.0.1:%d/hang" style="display:none" alt="">' % (port, port)
src2 = re.sub(r'(<body[^>]*>)', lambda m: m.group(1) + inject, src, count=1)
if src2 == src: src2 = inject + src
open(idx, 'w', encoding='utf-8').write(src2)

chrome = r'C:\Program Files\Google\Chrome\Application\chrome.exe'
url = 'file:///' + d.replace(os.sep, '/') + '/index.html' + (('#' + sys.argv[5]) if len(sys.argv) > 5 else '')   # e.g. n=200: the probe reads it from location.hash
base = [chrome, '--headless=new', '--disable-gpu', '--no-sandbox', '--allow-file-access-from-files', '--hide-scrollbars',
        '--mute-audio', '--window-size=%s,%s' % (w, h)]
prof = os.path.join(d, '_profile')
try:
    r = subprocess.run(base + ['--user-data-dir=' + prof, '--dump-dom', url], capture_output=True, timeout=maxs + 90)
    dom = r.stdout.decode('utf-8', 'replace')
    m = re.search(r'<pre id="__report"[^>]*>(.*?)</pre>', dom, re.S)
    print(html.unescape(m.group(1)) if m and m.group(1).strip() else 'NO REPORT (dom %d chars)' % len(dom))
finally:
    evt.set(); srv.shutdown()
    shutil.rmtree(prof, ignore_errors=True)
