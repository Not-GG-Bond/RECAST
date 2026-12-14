from pathlib import Path
import hashlib,json,shutil,subprocess,sys,uuid
ROOT=Path(__file__).resolve().parents[1]
OUT=Path('D:/AI-Fill-build-cache/skill-counts-0183')/('host-'+uuid.uuid4().hex[:8]);OUT.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
if '--baseline' in sys.argv:
    dll=Path('D:/AI-Fill-build-cache/candidate-0182/AI-Fill/PSAIFill.exe');shutil.copy2(dll,OUT/dll.name);refs.append(str(OUT/dll.name));sources=[ROOT/'tests/ProductSkillDraftTests.cs']
else:sources=sorted((ROOT/'host').glob('*.cs'))+[ROOT/'tests/ProductSkillDraftTests.cs']
for name in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:shutil.copy2(ROOT/'.deps/webview2/lib/net462'/name,OUT/name)
exe=OUT/'ProductSkillDraftTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ProductSkillDraftTests','/out:'+str(exe)]+['/r:'+n for n in refs]+list(map(str,sources)),capture_output=True)
(OUT/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe),str(OUT/'synthetic-profile')],capture_output=True,timeout=20)
(OUT/'checks.log').write_bytes(r.stdout+r.stderr)
(OUT/'inputs.json').write_text(json.dumps({p.relative_to(ROOT).as_posix():hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print(r.stdout.decode('utf8','replace'));print(OUT);r.check_returncode()
