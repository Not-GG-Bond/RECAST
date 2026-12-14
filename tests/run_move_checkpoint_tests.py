from pathlib import Path
import hashlib,json,subprocess,uuid
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/move-resume-0181')/('logic-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']+[str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/MoveRepairCheckpointTests.cs']
exe=OUT/'MoveRepairCheckpointTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:MoveRepairCheckpointTests','/out:'+str(exe)]+['/r:'+n for n in refs]+list(map(str,sources)),capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr)
print((r.stdout+r.stderr).decode('utf8','replace'));r.check_returncode()
r=subprocess.run([str(exe),str(OUT/'synthetic-profile'),'D:/AI-Fill-build-cache/move-mask-0181/actual-session/c3cbd5154cd14191b849b69f2c8c2b4b'],capture_output=True,timeout=35)
(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
(OUT/'inputs.json').write_text(json.dumps({p.relative_to(ROOT).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(OUT);r.check_returncode()
