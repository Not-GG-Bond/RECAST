from pathlib import Path
import shutil
import subprocess
import sys

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'test-results/prompt-editing-runner'
OUT.mkdir(parents=True,exist_ok=True)
release=ROOT/'dist/AI-Fill'
for name in ('PSAIFill.exe','RECAST.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
    shutil.copy2(release/name,OUT/name)
compiler='C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
exe=OUT/'PromptEditingTests.exe'
refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll',str(OUT/'PSAIFill.exe'),str(OUT/'Microsoft.Web.WebView2.Core.dll'),str(OUT/'Microsoft.Web.WebView2.WinForms.dll')]
subprocess.run([compiler,'/nologo','/platform:x64','/out:'+str(exe)]+['/r:'+ref for ref in refs]+[str(ROOT/'tests/PromptEditingTests.cs')],check=True)
subprocess.run([str(exe),str(ROOT)]+(['--baseline'] if '--baseline' in sys.argv else []),check=True,timeout=90)
