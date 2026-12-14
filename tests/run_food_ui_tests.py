"""Exercise current interface controls and retired-skill draft migration.

Uses current web sources with a private assembly/runtime copy and local bridge
fixtures. Does not connect to Photoshop, Codex, or a generation provider.
"""
from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('interface-ui-' + uuid.uuid4().hex[:8])
out.mkdir()
release = root / 'dist' / 'AI-Fill'
names = ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
         'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
for name in names:
    shutil.copy2(release / name, out / name)
# Exercise the final entry, including the same late CSS/JS injections as build.py.
# All output remains in this private test directory; do not build/install the app.
shutil.copytree(root / 'web', out / 'web')
for name in ('interface.css', 'interface.js', 'channel-picker.css', 'channel-picker.js', 'taskbar.css'):
    shutil.copy2(root / 'design/ios27' / name, out / 'web' / name)
for name in ('index.html', 'chat.html'):
    page = out / 'web' / name
    html = page.read_text('utf-8-sig')
    html = html.replace('</head>', '<link rel="stylesheet" href="interface.css"><link rel="stylesheet" href="channel-picker.css"></head>', 1)
    if name == 'chat.html':
        html = html.replace('<link rel="stylesheet" href="creation.css">', '')
        html = html.replace('</head>', '<link rel="stylesheet" href="creation.css"></head>', 1)
    else:
        html = html.replace('</head>', '<link rel="stylesheet" href="taskbar.css"></head>', 1)
    html = html.replace('</body>', '<script src="interface.js"></script><script src="channel-picker.js"></script></body>', 1)
    html = html.replace('<script src="canvas-glass.js"></script>', '')
    page.write_text(html, 'utf-8')
(out / 'entry-assets.json').write_text(json.dumps({str(p.relative_to(out)): hashlib.sha256(p.read_bytes()).hexdigest() for p in (out / 'web').rglob('*') if p.is_file()}, indent=2), 'utf-8')
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
        'System.Windows.Forms.dll', 'System.Web.Extensions.dll']
refs += [str(out / name) for name in names[:-1]]
exe = out / 'InterfaceVisualTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe',
                '/nologo', '/platform:x64', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs]
               + [str(root / 'tests/InterfaceVisualTests.cs')], check=True)
result = subprocess.run([str(exe), str(out)], capture_output=True, timeout=130)
log = result.stdout + result.stderr
(out / 'interface.log').write_bytes(log)
print(log.decode('utf-8', errors='replace').replace('\r\n', '\n'), end='')
print('Interface regression artifacts:', out)
result.check_returncode()
