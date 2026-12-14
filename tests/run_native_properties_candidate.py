"""Build and exercise the real shared panel in an unswitched native desktop.
No Photoshop calls, generation, registry registration or production restart.
The optional --live launcher is prepared but NEVER executed by this runner.
"""
from pathlib import Path
import subprocess, shutil, hashlib, json, argparse
ROOT=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser();parser.add_argument('--output-directory');args=parser.parse_args()
OUT=Path(args.output_directory).resolve() if args.output_directory else ROOT/'build/native-properties-candidate-20261211-r1'
if not (OUT.is_relative_to(ROOT/'build') or OUT.is_relative_to(ROOT/'test-results')):raise ValueError('Output must remain within this project build/test-results')
APP=OUT/'app'
APP.mkdir(parents=True,exist_ok=True)
shutil.copytree(ROOT/'uxp',APP/'uxp',dirs_exist_ok=True)
CSC='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
deps=ROOT/'.deps/webview2'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll']
refs += [str(deps/'lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
# Reuse the exact production Json helper, without shipping a second host EXE.
shared=OUT/'CandidateShared.cs'
api=(ROOT/'host/ApiClient.cs').read_text('utf-8-sig')
shared.write_text(api[:api.index('public sealed class ApiClient')]+ '}\n',encoding='utf-8-sig')
sources=[ROOT/'host'/n for n in ('NativePropertiesWindow.cs','NativePropertiesTransport.cs','NativePropertiesConnection.cs','WebViewRuntime.cs','PropertiesBridge.cs','BuildInfo.cs')]+[shared,ROOT/'tests/NativePropertiesCandidate.cs']
exe=APP/'NativePropertiesCandidate.exe'
result=subprocess.run([CSC,'/nologo','/target:winexe','/platform:x64','/out:'+str(exe),*['/r:'+r for r in refs],*map(str,sources)],capture_output=True)
(OUT/'compile.log').write_bytes(result.stdout+result.stderr)
print(result.stdout.decode('utf-8',errors='replace'))
result.check_returncode()
(APP/'PSAIFill.exe').unlink(missing_ok=True)
for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(deps/'lib/net462'/name,APP/name)
shutil.copy2(deps/'build/native/x64/WebView2Loader.dll',APP/'WebView2Loader.dll')
(APP/'Open-isolated-sample.cmd').write_text('@echo off\n"%~dp0NativePropertiesCandidate.exe" "%~dp0." "%LOCALAPPDATA%\\AI-Fill-NativePropertiesCandidate\\logs"\n',encoding='ascii')
# An explicit optional route uses existing host state; no alternate store or
# HTTP server. It is not launched, installed, or claimed Photoshop-validated.
(APP/'Open-existing-host-NOT-VALIDATED.cmd').write_text('@echo off\n"%~dp0NativePropertiesCandidate.exe" "%~dp0." "%LOCALAPPDATA%\\AI-Fill-NativePropertiesCandidate\\live-logs" --live\n',encoding='ascii')
launcher=(ROOT/'tests/run_reference_mentions_tests.py').read_text('utf-8')
start=launcher.index("CSC = Path(")
end=launcher.index("user = ctypes.WinDLL")
launcher=launcher[:start]+f'EXE=Path({str(exe)!r})\n'+launcher[end:]
launcher=launcher.replace("OUT = ROOT / 'test-results' / ('reference-mentions-' + uuid.uuid4().hex[:8])",f'OUT=Path({str(OUT)!r})')
launcher=launcher.replace('[str(EXE), str(ROOT), str(OUT), str(log)]',f'[str(EXE), {str(APP)!r}, str(OUT), "--test"]')
launcher=launcher.replace("log = OUT / 'native.log'", "log = OUT / 'native.log'")
path=ROOT/'tests/_native_properties_private_launcher.py'
path.write_text(launcher,encoding='utf-8')
try:
    result=subprocess.run(['python','-X','utf8',str(path)],capture_output=True,timeout=100)
    (OUT/'run.log').write_bytes(result.stdout+result.stderr)
    print(result.stdout.decode('utf-8',errors='replace'));print(result.stderr.decode('utf-8',errors='replace'))
    result.check_returncode()
finally:path.unlink(missing_ok=True)
files=[*sources,ROOT/'tests/run_native_properties_candidate.py',ROOT/'tests/NativePropertiesConnectionTests.cs',*[ROOT/'uxp'/n for n in ('panel.js','controller.js','native.html','native-platform.js')]]
(OUT/'source-manifest.json').write_text(json.dumps({str(p.relative_to(ROOT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in files},indent=2),encoding='utf-8')
print('Candidate:',APP)

connection_exe=OUT/'NativePropertiesConnectionTests.exe'
command=[CSC,'/nologo','/platform:x64','/out:'+str(connection_exe),*['/r:'+r for r in refs],str(ROOT/'host/NativePropertiesConnection.cs'),str(ROOT/'host/PropertiesBridge.cs'),str(ROOT/'host/BuildInfo.cs'),str(shared),str(ROOT/'tests/NativePropertiesConnectionTests.cs')]
r=subprocess.run(command,capture_output=True)
(OUT/'connection-compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
(OUT/'PSAIFill.exe').unlink(missing_ok=True)
r=subprocess.run([str(connection_exe)],capture_output=True)
(OUT/'connection.log').write_bytes(r.stdout+r.stderr)
print(r.stdout.decode('utf-8',errors='replace'));r.check_returncode()
