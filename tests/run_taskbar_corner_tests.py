from pathlib import Path
import subprocess
root=Path(__file__).resolve().parents[1]
out=root/'test-results/TaskbarCornerTests.exe'
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/platform:x64','/out:'+str(out),'/r:System.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll']+[str(root/p) for p in ['host/TaskbarCloseButton.cs','host/PhotoshopPanelHost.cs','host/PropertiesPanelLauncher.cs','tests/TaskbarCornerTests.cs']],check=True)
subprocess.run([str(out)],check=True,timeout=25)
