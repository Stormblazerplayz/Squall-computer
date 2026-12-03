# python run_probe.py <harness-dir> [shot.png] [width] [height]
# Renders a harness page (see make_harness.py) in headless Chrome, prints the probe's report, and optionally saves a screenshot of the final state.
# Storm's Squall window is 900 x 768 (window.json): the page sees about 884 x 730 of it, so run with width 900 and height 881 for his real layout.
import sys
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
import subprocess, re, os, html, shutil

d = os.path.abspath(sys.argv[1])
shot = sys.argv[2] if len(sys.argv) > 2 else ''
w = sys.argv[3] if len(sys.argv) > 3 else '1280'
h = sys.argv[4] if len(sys.argv) > 4 else '900'
chrome = r'C:\Program Files\Google\Chrome\Application\chrome.exe'
url = 'file:///' + d.replace(os.sep, '/') + '/index.html' + (('#' + sys.argv[5]) if len(sys.argv) > 5 else '')   # an optional 5th argument becomes the page's #hash (a probe can read location.hash)
base = [chrome, '--headless=new', '--disable-gpu', '--no-sandbox', '--allow-file-access-from-files', '--hide-scrollbars',
        '--mute-audio', '--window-size=%s,%s' % (w, h), '--virtual-time-budget=' + os.environ.get('PROBE_BUDGET', '45000')]   # PROBE_BUDGET=9000: a picture soon after the probe, before slow page timers (a 30 s live check) change the scene
prof = os.path.join(d, '_profile')
r = subprocess.run(base + ['--user-data-dir=' + prof, '--dump-dom', url], capture_output=True, timeout=int(os.environ.get('PROBE_TIMEOUT', '180')))
dom = r.stdout.decode('utf-8', 'replace')
m = re.search(r'<pre id="__report"[^>]*>(.*?)</pre>', dom, re.S)
print(html.unescape(m.group(1)) if m else 'NO REPORT (dom %d chars)' % len(dom))
if shot:
    subprocess.run(base + ['--user-data-dir=' + prof, '--screenshot=' + os.path.abspath(shot), url], capture_output=True, timeout=int(os.environ.get('PROBE_TIMEOUT', '180')))
    print('screenshot:', shot, os.path.exists(shot))
shutil.rmtree(prof, ignore_errors=True)   # the Chrome profile is about 50 MB: not kept
