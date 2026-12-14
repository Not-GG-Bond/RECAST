"""Targeted adapter mocks and real read-only CLI discovery; no generation or desktop input."""
from pathlib import Path
import subprocess,shutil
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'test-results/designflow-03107';OUT.mkdir(exist_ok=True)
release=ROOT/'dist/AI-Fill'
shutil.copy2(ROOT/'build/designflow-03107/schema.json',OUT/'schema-fixture.json')
for file in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:shutil.copy2(release/file,OUT/file)
exe=OUT/'DesignFlowChannelTests.exe'
refs=['System.dll','System.Core.dll','System.Net.Http.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Web.Extensions.dll',str(OUT/'PSAIFill.exe')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe),*['/r:'+r for r in refs],str(ROOT/'tests/DesignFlowChannelTests.cs')],check=True)
r=subprocess.run([str(exe),str(OUT/'mock-profile')],capture_output=True);(OUT/'adapter.log').write_bytes(r.stdout+r.stderr)
print((r.stdout+r.stderr).decode('utf-8',errors='replace'));r.check_returncode()
