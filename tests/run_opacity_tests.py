"""Independent visible checkerboard/WebView2 fixture; never accesses Photoshop."""
from pathlib import Path
import shutil
import subprocess

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/'taskbar-opacity'
OUT.mkdir(parents=True,exist_ok=True)
RELEASE=ROOT/'dist'/'AI-Fill'
for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
    shutil.copy2(RELEASE/name,OUT/name)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',str(OUT/'Microsoft.Web.WebView2.Core.dll'),str(OUT/'Microsoft.Web.WebView2.WinForms.dll')]
exe=OUT/'TaskbarOpacityTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/win32manifest:'+str(ROOT/'host'/'app.manifest'),'/out:'+str(exe)]+['/r:'+r for r in refs]+[str(ROOT/'host'/'TaskbarOpacity.cs'),str(ROOT/'tests'/'TaskbarOpacityTests.cs')],check=True)
subprocess.run([str(exe),str(OUT)],check=True,timeout=50)
