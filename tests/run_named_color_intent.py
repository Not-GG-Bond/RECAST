"""Focused 178 intent regression; no PS, windows, network or credentials."""
from pathlib import Path
import hashlib,json,subprocess,sys,uuid
sys.stdout.reconfigure(encoding='utf-8')
ROOT=Path(__file__).resolve().parents[1]
BASE=Path('D:/AI-Fill-build-cache/color-intent-0178')
baseline='--baseline' in sys.argv
OUT=BASE/(('baseline-' if baseline else 'logic-')+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']+[str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/NamedColorIntentTests.cs',ROOT/'tests/ColorMatchIntentTests.cs']
if baseline:sources=[BASE/'baseline/host/GenerationPlan.cs' if p==ROOT/'host/GenerationPlan.cs' else p for p in sources]
hashes={str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources}
exe=OUT/'NamedColorIntentTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:NamedColorIntentTests','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(p) for p in sources],capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe)]+(['baseline'] if baseline else []),capture_output=True,timeout=20,cwd=ROOT)
(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
(OUT/'inputs.json').write_text(json.dumps(hashes,ensure_ascii=False,indent=2),'utf8')
print(r.stdout.decode('utf8',errors='replace'));print(OUT)
raise SystemExit(r.returncode)
