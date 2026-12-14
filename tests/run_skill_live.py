from pathlib import Path
from shutil import copy2
import subprocess

root=Path(__file__).resolve().parents[1]
out=root/'test-results'
for name in ['PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll']:
    copy2(root/'dist/AI-Fill'/name,out/name)
exe=out/'CodexSkillLiveTests.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',str(out/'PSAIFill.exe')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+r for r in refs]+[str(root/'tests/CodexSkillLiveTests.cs')],check=True)
codex=max((Path.home()/'AppData/Local/OpenAI/Codex/bin').glob('*/codex.exe'),key=lambda p:p.stat().st_mtime)
subprocess.run([str(exe),str(out/'codex-skills-live'),str(codex)],check=True,timeout=240)
