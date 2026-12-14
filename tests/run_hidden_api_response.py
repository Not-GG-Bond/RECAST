
from pathlib import Path
import ctypes,hashlib,json,os,subprocess,sys,threading,time,uuid
from ctypes import wintypes
ROOT=Path.cwd()
SOURCE_APP=Path(sys.argv[1]) if len(sys.argv)>1 else Path('D:/AI-Fill-build-cache/candidate-0193/AI-Fill')
OUT_BASE=Path(sys.argv[2]) if len(sys.argv)>2 else Path('D:/AI-Fill-build-cache/direct-response-durability')
OUT=OUT_BASE/('actual-host-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
exe=OUT/'HiddenApiResponseTests.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll','System.Security.dll',str(SOURCE_APP/'PSAIFill.exe'),str(SOURCE_APP/'Microsoft.Web.WebView2.Core.dll'),str(SOURCE_APP/'Microsoft.Web.WebView2.WinForms.dll')]
cmd=[r'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/target:winexe','/out:'+str(exe),*['/r:'+r for r in refs],str(ROOT/'tests/HiddenApiResponseTests.cs')]
r=subprocess.run(cmd,capture_output=True);(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
for n in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
    if (SOURCE_APP/n).exists():os.link(SOURCE_APP/n,OUT/n)
os.symlink(SOURCE_APP/'web',OUT/'web',target_is_directory=True)
os.symlink(SOURCE_APP/'WebView2Runtime',OUT/'WebView2Runtime',target_is_directory=True)
APP=OUT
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
process = subprocess.Popen([str(exe), str(log), str(OUT.parent / (OUT.name+'-profiles'))], cwd=APP, env=env,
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

source_files=[ROOT/'tests/HiddenApiResponseTests.cs',ROOT/'tests/run_hidden_api_response.py']
source_files += [SOURCE_APP/'PSAIFill.exe']
source_files += [SOURCE_APP/'web'/name for name in ['app.js','index.html','chat.html','flowith-channel.js','image-normalizer.js','image-processing.html','image-processing.js']]
(OUT/'inputs.json').write_text(json.dumps({'sourceApp':str(SOURCE_APP),'files':{str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in source_files}},indent=2),'utf8')
