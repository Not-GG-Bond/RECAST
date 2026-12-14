"""Compile the pure response decoder against current source, without PS/COM."""
from pathlib import Path
import subprocess
import uuid

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results'/('photoshop-response-'+uuid.uuid4().hex[:8])
OUT.mkdir()
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll']
files=['Photoshop.cs','PhotoshopScriptGate.cs','PhotoshopDiagnostics.cs','PhotoshopWindow.cs','PhotoshopRedrawScope.cs','ApiClient.cs','ModelCatalog.cs']
exe=OUT/'PhotoshopResponseTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+name for name in refs]+[str(ROOT/'host'/name) for name in files]+[str(ROOT/'tests/PhotoshopResponseTests.cs')],check=True)
subprocess.run([str(exe)],check=True,timeout=15)
print('Artifacts: '+str(OUT))
