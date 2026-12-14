"""Actual loopback transport against complete host compilation; no PS or UI."""
from pathlib import Path
import hashlib, json, subprocess, sys, uuid

root=Path(__file__).resolve().parents[1]
out=Path('D:/AI-Fill-build-cache/properties-runtime-0180')/('logic-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/n) for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
sources=sorted((root/'host').glob('*.cs'))+[root/'tests/PropertiesBridgeTests.cs']
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:PropertiesBridgeTests','/out:'+str(out/'PropertiesBridgeTests.exe')]+['/r:'+n for n in refs]+list(map(str,sources))
r=subprocess.run(cmd,capture_output=True);(out/'compile.log').write_bytes(r.stdout+r.stderr)
print(out,flush=True)
if r.returncode:print((r.stdout+r.stderr).decode('utf8','replace'));r.check_returncode()
r=subprocess.run([str(out/'PropertiesBridgeTests.exe'),str(out/'profile')],capture_output=True,timeout=60)
(out/'checks.log').write_bytes(r.stdout+r.stderr)
(out/'inputs.json').write_text(json.dumps({str(p.relative_to(root)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print((r.stdout+r.stderr).decode('utf8','replace'))
if '--baseline' in sys.argv:
    assert r.returncode!=0 and b'legacy material cannot overwrite' in r.stdout,'Baseline did not reproduce the target defect'
    print('EXPECTED BASELINE FAILURE: material overwrites renderer runtime')
else:r.check_returncode()
