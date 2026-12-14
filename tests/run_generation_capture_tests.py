from pathlib import Path
import subprocess
root=Path(__file__).resolve().parents[1]
out=root/'test-results/generation-capture'
out.mkdir(parents=True,exist_ok=True)
sources=['ApiClient','GenerationPlan','ModelCatalog','ReferenceInput','Photoshop','PhotoshopScriptGate','PhotoshopDiagnostics','PhotoshopWindow','PhotoshopRedrawScope','FillCapture','PsdSelectionMask','PngColorProfile']
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll']
exe=out/'GenerationCaptureTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(root/'host'/(s+'.cs')) for s in sources]+[str(root/'tests/GenerationCaptureTests.cs')],check=True)
subprocess.run([str(exe),str(out/'temp')],check=True,timeout=100)
