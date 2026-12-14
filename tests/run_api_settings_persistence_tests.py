"""Compile current host without running it; exercise only temporary settings."""
from pathlib import Path
import subprocess
import uuid

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/api-settings-repair-20261211'
OUT.mkdir(parents=True,exist_ok=True)
CSC=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe')
DEPS=ROOT/'.deps/webview2/lib/net462'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',
      'System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','Microsoft.CSharp.dll',
      'System.IO.Compression.dll','System.IO.Compression.FileSystem.dll',
      str(DEPS/'Microsoft.Web.WebView2.Core.dll'),str(DEPS/'Microsoft.Web.WebView2.WinForms.dll')]
exe=OUT/'ApiSettingsPersistenceTests.exe'
cmd=[str(CSC),'/nologo','/platform:x64','/main:ApiSettingsPersistenceTests','/out:'+str(exe)]+['/r:'+x for x in refs]+[str(f) for f in (ROOT/'host').glob('*.cs')]+[str(ROOT/'tests/ApiSettingsPersistenceTests.cs')]
compile=subprocess.run(cmd,capture_output=True)
(OUT/'compile.log').write_bytes(compile.stdout+compile.stderr)
compile.check_returncode()
run=subprocess.run([str(exe),str(OUT/('profile-'+uuid.uuid4().hex[:8]))],capture_output=True)
(OUT/'persistence.log').write_bytes(run.stdout+run.stderr)
print((run.stdout+run.stderr).decode('utf8',errors='replace'))
run.check_returncode()
