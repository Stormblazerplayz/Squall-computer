# python measure_cpu.py <harness-dir-with-probe_cpu> [variant ...]
# Opens the harness page in headless Chrome in REAL time (no virtual clock), waits 8 s for the page to start and the orb to open, then measures the CPU time of the
# whole Chrome process tree over 10 s. Prints it as a percent of one core. Software rendering makes absolute numbers bigger than on Storm's GPU: compare variants.
import sys
sys.stdout.reconfigure(encoding='utf-8', errors='replace')
import os, subprocess, time, psutil, shutil

d = os.path.abspath(sys.argv[1])
variants = sys.argv[2:] or ['']
chrome = r'C:\Program Files\Google\Chrome\Application\chrome.exe'

def tree_cpu(root):
    total = 0.0
    try:
        procs = [root] + root.children(recursive=True)
    except psutil.Error:
        return 0.0
    for p in procs:
        try:
            t = p.cpu_times()
            total += t.user + t.system
        except psutil.Error:
            pass
    return total

for v in variants:
    url = 'file:///' + d.replace(os.sep, '/') + '/index.html' + ('#' + v if v else '')
    prof = os.path.join(d, '_cpuprof_' + (v or 'base'))
    p = subprocess.Popen([chrome, '--headless=new', '--no-sandbox', '--allow-file-access-from-files', '--mute-audio', '--window-size=900,881',
                          '--user-data-dir=' + prof, url], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(8)
    root = psutil.Process(p.pid)
    c0, t0 = tree_cpu(root), time.time()
    time.sleep(10)
    c1, t1 = tree_cpu(root), time.time()
    print('%-10s %5.0f%% of one core (%d processes)' % (v or 'as is', 100 * (c1 - c0) / (t1 - t0), len(root.children(recursive=True)) + 1))
    for q in root.children(recursive=True) + [root]:
        try:
            q.kill()
        except psutil.Error:
            pass
    time.sleep(1)
    shutil.rmtree(prof, ignore_errors=True)
