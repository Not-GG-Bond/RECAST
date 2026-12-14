"""Production host transport and renderer tests; never starts a window or PS."""
import json,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'build/native-properties-session-0158'
OUT.mkdir(exist_ok=True)
shared=OUT/'JsonShared.cs'
api=(ROOT/'host/ApiClient.cs').read_text('utf-8-sig')
shared.write_text(api[:api.index('public sealed class ApiClient')]+ '}\n','utf-8-sig')
# Only the public revision constant is used by this gate. Include the actual
# PropertiesBridge as well so test compilation cannot silently drift its API.
sources=[ROOT/'host'/n for n in ('NativePropertiesTransport.cs','PropertiesBridge.cs','BuildInfo.cs')]+[shared,ROOT/'tests/NativePropertiesTransportTests.cs']
exe=OUT/'NativePropertiesTransportTests.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Net.Http.dll','System.Web.Extensions.dll']
r=subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/out:'+str(exe),*['/r:'+v for v in refs],*map(str,sources)],capture_output=True)
(OUT/'host-compile.log').write_bytes(r.stdout+r.stderr);r.check_returncode()
r=subprocess.run([str(exe)],capture_output=True,timeout=30)
(OUT/'host-transport.log').write_bytes(r.stdout+r.stderr)
print(r.stdout.decode('utf8',errors='replace'));r.check_returncode()
r=subprocess.run(['node',str(ROOT/'tests/test_native_properties_transport.js')],capture_output=True,timeout=30)
(OUT/'renderer-transport.log').write_bytes(r.stdout+r.stderr)
print(r.stdout.decode('utf8',errors='replace'));r.check_returncode()
