from pathlib import Path
import subprocess

root=Path(__file__).resolve().parents[1]
out=root/'test-results/canvas-capture'
out.mkdir(parents=True,exist_ok=True)
csc='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
sources=['host/ApiClient.cs','host/GenerationPlan.cs','host/ModelCatalog.cs','host/ReferenceInput.cs','host/Photoshop.cs','host/PhotoshopScriptGate.cs','host/PhotoshopDiagnostics.cs','host/PhotoshopWindow.cs','host/PhotoshopRedrawScope.cs','host/FillCapture.cs','host/SelectionRelease.cs','host/PsdSelectionMask.cs','host/PngColorProfile.cs','tests/CanvasReferenceCaptureTests.cs']
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll']
exe=out/'CanvasReferenceCaptureTests.exe'
subprocess.run([csc,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(root/s) for s in sources],check=True)
subprocess.run([str(exe),str(out/'temp')],check=True,timeout=100)
