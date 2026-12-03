# python make_looks.py [width] [height]
# Renders the three whole-app look concepts (probe_looks.js) as pictures of the REAL page, one per look, into Nimbus\crew-notes\looks\.
# Nothing is installed and nothing touches Storm's Squall: the harness is a copy of next\web with a stub host in headless Chrome.
import sys, os, subprocess, shutil
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
here = os.path.dirname(os.path.abspath(__file__))
w = sys.argv[1] if len(sys.argv) > 1 else '1500'
h = sys.argv[2] if len(sys.argv) > 2 else '940'
outdir = r'C:\Users\you\Documents\Projects\Nimbus\crew-notes\looks'
os.makedirs(outdir, exist_ok=True)
tpl = open(os.path.join(here, 'probe_looks.js'), encoding='utf-8').read()
for theme in ('neon', 'aurora', 'sunset'):
    probe = os.path.join(here, '_out', 'probe_look_' + theme + '.js')
    os.makedirs(os.path.dirname(probe), exist_ok=True)
    open(probe, 'w', encoding='utf-8').write("window.__THEME = '" + theme + "';\n" + tpl)
    d = os.path.join(here, '_out', 'h_look_' + theme)
    subprocess.run([sys.executable, os.path.join(here, 'make_harness.py'), d, probe], check=True, capture_output=True)
    shot = os.path.join(outdir, 'look-' + theme + '.png')
    r = subprocess.run([sys.executable, os.path.join(here, 'run_probe.py'), d, shot, w, h], capture_output=True, timeout=400)
    print(r.stdout.decode('utf-8', 'replace').strip())
    shutil.rmtree(d, ignore_errors=True)
    try: os.remove(probe)
    except OSError: pass
print('done:', outdir)
