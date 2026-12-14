"""Exact frozen package + real OnMessage, with unshown diagnostic HWNDs only.

No private desktop, no Show/SendInput/production Main, no Photoshop/credentials.
Provider commands are blocked in the test document before its first script.
"""
import ctypes
from ctypes import wintypes
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import threading
import time
import uuid
import zipfile
import argparse

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results' / ('hidden-api-bridge-' + time.strftime('%Y%m%d-%H%M%S') + '-' + uuid.uuid4().hex[:6])
OUT.mkdir(parents=True)
parser = argparse.ArgumentParser()
parser.add_argument('--candidate', type=Path, default=ROOT / 'build/candidate-0158')
args = parser.parse_args()
BASE = args.candidate.resolve()
FREEZE = json.loads((BASE / 'freeze.json').read_text('utf8'))
APP = OUT / 'app'

def sha(path):
    with path.open('rb') as handle:
        return hashlib.file_digest(handle, 'sha256').hexdigest()

# A baseline precedes any product change; it includes source and frozen UI bytes.
affected = ['web/app.js', 'host/Program.cs', 'host/ApiSettingsPersistence.cs', 'host/SettingsSaveReceipts.cs',
            'tests/NativeApiHostAudit.cs', 'tests/HiddenApiBridgeTests.cs']
baseline = {name: sha(ROOT / name) for name in affected}
with zipfile.ZipFile(OUT / 'pre-change-source.zip', 'w', zipfile.ZIP_DEFLATED) as archive:
    for name in affected:
        archive.write(ROOT / name, name)
(OUT / 'source-baseline.json').write_text(json.dumps(baseline, indent=2), 'utf8')
assert sha(Path(FREEZE['archive'])) == FREEZE['sha256']
for name, expected in FREEZE['fileHashes'].items():
    source = BASE / name
    assert sha(source) == expected, name
    target = APP / Path(name).relative_to('AI-Fill')
    target.parent.mkdir(parents=True, exist_ok=True)
    # Only immutable runtime files are shared; all host/UI files are real copies.
    if 'WebView2Runtime/' in name:
        os.link(source, target)
    else:
        shutil.copy2(source, target)

refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Web.Extensions.dll', 'System.Security.dll', str(APP / 'PSAIFill.exe'),
        str(APP / 'Microsoft.Web.WebView2.Core.dll'), str(APP / 'Microsoft.Web.WebView2.WinForms.dll')]
exe = APP / 'HiddenApiBridgeTests.exe'
cmd = ['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo', '/platform:x64',
       '/target:winexe', '/out:' + str(exe), *['/r:' + ref for ref in refs], str(ROOT / 'tests/HiddenApiBridgeTests.cs')]
compiled = subprocess.run(cmd, capture_output=True)
(OUT / 'compile.log').write_bytes(compiled.stdout + compiled.stderr)
if compiled.returncode:
    print((compiled.stdout + compiled.stderr).decode('utf8', errors='replace'))
    sys.exit(compiled.returncode)

user = ctypes.WinDLL('user32', use_last_error=True)
user.GetForegroundWindow.restype = wintypes.HWND
user.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
def foreground():
    hwnd = user.GetForegroundWindow()
    pid = wintypes.DWORD()
    user.GetWindowThreadProcessId(hwnd, ctypes.byref(pid))
    return {'hwnd': int(hwnd or 0), 'pid': pid.value}

before = foreground()
events = []
stop = threading.Event()
def observe():
    last = None
    while not stop.is_set():
        now = foreground()
        if now != last:
            events.append({'seconds': round(time.monotonic() - started, 4), **now})
            last = now
        stop.wait(.005)

env = os.environ.copy()
env.pop('PSAIFILL_VERIFY_FLOWITH_ONCE', None)
env['PSAIFILL_STARTUP_MODE'] = 'webview'
env['PSAIFILL_PROPERTIES_PORT'] = '0'
env['PSAICANVAS_DATA_DIR'] = str(OUT / 'initial-profile')
startup = subprocess.STARTUPINFO()
startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
startup.wShowWindow = 0
log = OUT / 'native.log'
started = time.monotonic()
watch = threading.Thread(target=observe, daemon=True)
watch.start()
process = subprocess.Popen([str(exe), str(log), str(OUT / 'profiles')], cwd=APP, env=env,
                           creationflags=subprocess.CREATE_NO_WINDOW, startupinfo=startup)
print('EVIDENCE=' + str(OUT), flush=True)
try:
    process.wait(timeout=150)
except subprocess.TimeoutExpired:
    # Terminate only this synthetic test tree, never a product/broker/PS process.
    subprocess.run(['taskkill', '/PID', str(process.pid), '/T', '/F'], capture_output=True,
                   creationflags=subprocess.CREATE_NO_WINDOW)
    raise
finally:
    stop.set()
    watch.join()
    record = {'before': before, 'after': foreground(), 'events': events, 'testPid': process.pid,
              'testActivationObserved': any(event['pid'] == process.pid for event in events),
              'allForegroundSamplesStable': all({k: event[k] for k in ('hwnd', 'pid')} == before for event in events),
              'productionMainExecuted': False, 'photoshopExecuted': False, 'windowShowCalled': False}
    (OUT / 'foreground.json').write_text(json.dumps(record, indent=2), 'utf8')
text = log.read_text('utf-8-sig') if log.exists() else 'No test log'
print(text, end='')
print('EVIDENCE=' + str(OUT))
if record['testActivationObserved']:
    raise AssertionError('Hidden fixture unexpectedly activated')
if process.returncode:
    sys.exit(process.returncode)
for name, expected in FREEZE['fileHashes'].items():
    assert sha(APP / Path(name).relative_to('AI-Fill')) == expected, name
(OUT / 'provenance.json').write_text(json.dumps({'version': FREEZE['version'], 'packageSha256': FREEZE['sha256'],
    'hostSha256': sha(APP / 'PSAIFill.exe'), 'packagedFilesVerified': len(FREEZE['fileHashes']),
    'limits': 'Hidden diagnostic FillBar + OnMessage only; provider messages blocked, no Photoshop or real keys'}, indent=2), 'utf8')
