"""Run the chat composer in a private, offscreen WebView; all bridges are local fixtures."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('chat-layout-' + uuid.uuid4().hex[:8])
out.mkdir()
release = root / 'dist' / 'AI-Fill'
names = ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
         'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
for name in names:
    shutil.copy2(release / name, out / name)
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
        'System.Windows.Forms.dll', 'System.Web.Extensions.dll']
refs += [str(out / name) for name in names[:-1]]
exe = out / 'ChatComposerLayoutTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe',
                '/nologo', '/platform:x64', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs]
               + [str(root / 'tests/ChatComposerLayoutTests.cs')], check=True)
result = subprocess.run([str(exe), str(root), str(out)], capture_output=True, timeout=130)
log = result.stdout + result.stderr
(out / 'layout.log').write_bytes(log)
print(log.decode('utf-8', errors='replace').replace('\r\n', '\n'), end='')
print('Chat layout artifacts:', out)
result.check_returncode()
