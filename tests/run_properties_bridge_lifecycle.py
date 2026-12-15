"""Real loopback socket deadlines/disposal; no UI, PS or generation."""
from pathlib import Path
import argparse, hashlib, json, subprocess, uuid

ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser();p.add_argument('--source',type=Path,default=ROOT/'host/PropertiesBridge.cs');p.add_argument('--label',default='current');a=p.parse_args()
out=ROOT/'test-results/properties-bridge-0165'/f'{a.label}-{uuid.uuid4().hex[:8]}'
out.mkdir(parents=True)
api=(ROOT/'host/ApiClient.cs').read_text('utf-8-sig')
shared=out/'JsonShared.cs';shared.write_text(api[:api.index('public sealed partial class ApiClient')]+'}\n','utf-8-sig')
sources=[a.source,ROOT/'host/BuildInfo.cs',shared,ROOT/'tests/PropertiesBridgeLifecycleTests.cs']
exe=out/'PropertiesBridgeLifecycleTests.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll']
r=subprocess.run([r'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/out:'+str(exe),*['/r:'+n for n in refs],*map(str,sources)],capture_output=True)
(out/'compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe)],capture_output=True,timeout=35)
(out/'lifecycle.log').write_bytes(r.stdout+r.stderr)
(out/'result.json').write_text(json.dumps({'source':str(a.source),'sha256':hashlib.sha256(a.source.read_bytes()).hexdigest(),'exitCode':r.returncode,'boundaries':'Real .NET Framework TCP on loopback, substitute dispatcher only; no Photoshop, network service or window.'},indent=2),'utf8')
print(r.stdout.decode('utf8',errors='replace'));print(out);r.check_returncode()
