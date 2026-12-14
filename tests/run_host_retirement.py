"""Actual FillBar release fault injection, without PS/window handles or remote APIs."""
from pathlib import Path
import argparse, hashlib, json, shutil, subprocess, uuid
root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser();parser.add_argument('--baseline',action='store_true');args=parser.parse_args()
out=root/'test-results/host-retirement-0176'/('baseline-' if args.baseline else 'logic-')
out=out.parent/(out.name+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll']
refs += [str(root/'.deps/webview2/lib/net462'/n) for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']]
sources=list((root/'host').glob('*.cs'))
if args.baseline:
    sources=[root/'test-results/host-retirement-0176/baseline/host'/p.name if p.name in ('Program.cs','MoveRepairBridge.cs','BuildInfo.cs') else p for p in sources]
sources += [root/'tests/HostRetirementTests.cs']
exe=out/'HostRetirementTests.exe'
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:HostRetirementTests','/out:'+str(exe)]
r=subprocess.run(cmd+['/r:'+n for n in refs]+[str(p) for p in sources],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
for n in ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll']:shutil.copy2(root/'.deps/webview2/lib/net462'/n,out/n)
r=subprocess.run([str(exe),str(out/'isolated-profile')],capture_output=True,timeout=30)
(out/'checks.log').write_bytes(r.stdout+r.stderr)
(out/'inputs.json').write_text(json.dumps({str(p.relative_to(root)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sources},indent=2),'utf8')
print((r.stdout+r.stderr).decode('utf8',errors='replace'));print(out);r.check_returncode()
