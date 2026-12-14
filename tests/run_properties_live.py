from pathlib import Path
import shutil
import subprocess

root=Path(__file__).resolve().parents[1]
out=root/'test-results'
shutil.copytree(root/'dist/AI-Fill',out,dirs_exist_ok=True)
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',str(out/'PSAIFill.exe')]
exe=out/'PropertiesPanelLiveTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+x for x in refs]+[str(root/'tests/PropertiesPanelLiveTests.cs')],check=True)
subprocess.run([str(exe),str(out/'properties-live')],check=True)
