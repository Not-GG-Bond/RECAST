"""Actual move Prepare -> Request -> production intent helper, offline only."""
from pathlib import Path
import hashlib, json, subprocess, uuid

ROOT=Path(__file__).resolve().parents[1]
BASE=Path('D:/AI-Fill-build-cache/move-color-intent-0186')
OUT=BASE/('logic-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/MoveColorIntentTests.cs']
inputs={str(p):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources}
exe=OUT/'MoveColorIntentTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:MoveColorIntentTests','/out:'+str(exe)]+['/r:'+p for p in refs]+list(map(str,sources)),capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe),str(OUT)],cwd=ROOT,capture_output=True,timeout=25)
(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
(OUT/'inputs.json').write_text(json.dumps(inputs,ensure_ascii=False,indent=2),'utf8')
print(r.stdout.decode('utf8',errors='replace'));print(OUT);r.check_returncode()
