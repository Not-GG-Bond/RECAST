"""Full production C# + optional color evidence; no PS/network/user settings."""
from pathlib import Path
import hashlib,json,subprocess,sys,uuid
sys.stdout.reconfigure(encoding='utf-8')
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/color-stages-0182')/('logic-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']+[str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/ColorStageEvidenceTests.cs']
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
inputs={str(p.relative_to(ROOT)):sha(p) for p in sources}
exe=OUT/'ColorStageEvidenceTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ColorStageEvidenceTests','/out:'+str(exe)]+['/r:'+r for r in refs]+list(map(str,sources)),capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe),str(OUT/'fixtures'),str(ROOT/'web/user-color-v1.png')],capture_output=True,timeout=30)
(OUT/'checks.log').write_bytes(r.stdout+r.stderr);(OUT/'inputs.json').write_text(json.dumps(inputs,indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(OUT,flush=True);r.check_returncode()
