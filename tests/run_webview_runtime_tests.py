"""Dependency resolver only; does not launch a WebView or Photoshop."""
from pathlib import Path
import subprocess
import uuid

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/portable-runtime-20261211'
OUT.mkdir(parents=True,exist_ok=True)
DEPS=ROOT/'.deps/webview2/lib/net462'
exe=OUT/'WebViewRuntimeTests.exe'
cmd=['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),
     '/r:System.dll','/r:System.Core.dll','/r:'+str(DEPS/'Microsoft.Web.WebView2.Core.dll'),
     str(ROOT/'host/WebViewRuntime.cs'),str(ROOT/'tests/WebViewRuntimeTests.cs')]
compile=subprocess.run(cmd,capture_output=True)
(OUT/'compile.log').write_bytes(compile.stdout+compile.stderr)
compile.check_returncode()
import shutil
shutil.copy2(DEPS/'Microsoft.Web.WebView2.Core.dll',OUT/'Microsoft.Web.WebView2.Core.dll')
run=subprocess.run([str(exe),str(OUT/('profile-'+uuid.uuid4().hex[:8]))],capture_output=True)
(OUT/'resolver.log').write_bytes(run.stdout+run.stderr)
print(run.stdout.decode('utf-8',errors='replace'))
run.check_returncode()
