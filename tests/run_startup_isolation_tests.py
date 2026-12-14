"""Real WebView / SetParent combinations, restricted to two fake GUI processes.

This does not launch or inspect Photoshop and cannot establish Photoshop safety.
"""
from pathlib import Path
import json
import shutil
import subprocess
import time
import uuid

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results' / ('startup-isolation-' + uuid.uuid4().hex[:8])
OUT.mkdir()
RELEASE = ROOT / 'dist' / 'AI-Fill'
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    shutil.copy2(RELEASE / name, OUT / name)
EXE = OUT / 'StartupIsolationTests.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', str(OUT / 'PSAIFill.exe'), str(OUT / 'Microsoft.Web.WebView2.Core.dll'), str(OUT / 'Microsoft.Web.WebView2.WinForms.dll')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/target:winexe', '/platform:x64', '/win32manifest:' + str(ROOT / 'host/app.manifest'), '/out:' + str(EXE)] + ['/r:' + value for value in refs] + [str(ROOT / 'tests/StartupIsolationTests.cs')], check=True)
cases = [
    ('plain-independent', 'v2', 'unaware', False, False, 'off'),
    ('plain-child', 'v2', 'unaware', True, False, 'off'),
    ('plain-child-layered', 'v2', 'unaware', True, False, 'after'),
    ('webview-independent', 'v2', 'unaware', False, True, 'off'),
    ('webview-child', 'v2', 'unaware', True, True, 'off'),
    ('webview-layered-before-child', 'v2', 'unaware', True, True, 'before'),
    ('webview-layered-after-child', 'v2', 'unaware', True, True, 'after'),
    ('webview-matching-dpi-child', 'v2', 'v2', True, True, 'after'),
    ('webview-system-dpi-child', 'system', 'system', True, True, 'after'),
]
summary = []
for name, parent_dpi, child_dpi, attach, web, layered in cases:
    folder = OUT / name
    folder.mkdir()
    parent = subprocess.Popen([str(EXE), 'parent', str(folder), parent_dpi])
    child_code = None
    parent_alive = False
    try:
        end = time.monotonic() + 10
        ready = folder / 'ready.json'
        while not ready.exists() and parent.poll() is None and time.monotonic() < end:
            time.sleep(.05)
        if not ready.exists():
            raise RuntimeError('Fake parent did not become ready: ' + name)
        data = json.loads(ready.read_text('utf-8-sig'))
        child = subprocess.run([str(EXE), 'child', str(folder), child_dpi, str(data['window']), str(int(attach)), str(int(web)), layered], timeout=30)
        child_code = child.returncode
        # Parent must survive until our explicit stop file, including cleanup
        # of the separate browser/child process.
        parent_alive = parent.poll() is None
    finally:
        (folder / 'stop-parent').write_text('stop fake test parent only', encoding='utf-8')
        try:
            parent.wait(timeout=5)
        except subprocess.TimeoutExpired:
            parent.terminate()
            parent.wait(timeout=5)
    events = [json.loads(line) for line in (folder / 'child.jsonl').read_text('utf-8-sig').splitlines()] if (folder / 'child.jsonl').exists() else []
    result = {'case': name, 'parentDpi': parent_dpi, 'childDpi': child_dpi, 'childExit': child_code, 'parentExit': parent.returncode, 'parentSurvivedChild': parent_alive, 'phases': [event['phase'] for event in events]}
    summary.append(result)
    print('OBSERVED FAKE HOST ONLY: ' + json.dumps(result, ensure_ascii=False), flush=True)
(OUT / 'summary.json').write_text(json.dumps(summary, indent=2), encoding='utf-8')
print('Artifacts: ' + str(OUT), flush=True)
if any(item['childExit'] != 0 or item['parentExit'] != 0 or not item['parentSurvivedChild'] for item in summary):
    raise SystemExit('One or more fake combinations failed; inspect JSONL before drawing conclusions.')
print('All fake combinations survived. This does not verify Photoshop stability.', flush=True)
