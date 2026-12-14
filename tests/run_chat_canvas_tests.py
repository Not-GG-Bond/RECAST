from pathlib import Path
from shutil import copy2
import subprocess

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / 'chat-canvas-reference'
out.mkdir(parents=True, exist_ok=True)
bundle = root / 'dist' / 'AI-Fill'
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    copy2(bundle / name, out / name)
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll']
refs += [str(out / name) for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')]
exe = out / 'ChatCanvasReferenceTests.exe'
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe', '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + ref for ref in refs] + [str(root / 'tests' / 'ChatCanvasReferenceTests.cs')], check=True)
subprocess.run([str(exe), str(root)], check=True, timeout=90)
