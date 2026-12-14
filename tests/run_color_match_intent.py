from pathlib import Path
import subprocess,uuid
ROOT=Path.cwd();out=ROOT/'test-results/color-correction-0166'/('intent-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']+[str(ROOT/'.deps/webview2/lib/net462'/n) for n in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')]
exe=out/'ColorMatchIntentTests.exe'
r=subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ColorMatchIntentTests','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(p) for p in (ROOT/'host').glob('*.cs')]+[str(ROOT/'tests/ColorMatchIntentTests.cs')],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe)],capture_output=True,timeout=20);(out/'checks.log').write_bytes(r.stdout+r.stderr);print(r.stdout.decode('utf8',errors='replace'));print(out);r.check_returncode()
