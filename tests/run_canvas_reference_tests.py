from pathlib import Path
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results/canvas-reference-runner'
OUT.mkdir(parents=True, exist_ok=True)
runtime = ROOT / 'dist/AI-Fill'
webview = ROOT / '.deps/webview2/lib/net462'
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(webview / name, OUT / name)
shutil.copy2(runtime / 'WebView2Loader.dll', OUT / 'WebView2Loader.dll')
compiler = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
exe = OUT / 'CanvasReferenceTests.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Net.Http.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', str(OUT / 'Microsoft.Web.WebView2.Core.dll'), str(OUT / 'Microsoft.Web.WebView2.WinForms.dll')]
sources = ['host/ApiClient.cs', 'host/ModelCatalog.cs', 'host/ReferenceInput.cs', 'host/ReferenceDraft.cs', 'tests/CanvasReferenceTests.cs']
subprocess.run([compiler, '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + ref for ref in refs] + [str(ROOT / source) for source in sources], check=True)
subprocess.run([str(exe), str(ROOT)], check=True, timeout=90)
