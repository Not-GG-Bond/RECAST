"""Private navigation storage and real WebView interaction tests, no API calls."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('studio-' + uuid.uuid4().hex[:8])
out.mkdir()
deps = root / '.deps/webview2'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
        'System.Web.Extensions.dll', 'System.Net.Http.dll', 'System.Security.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll', 'Microsoft.CSharp.dll']
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(deps / 'lib/net462' / name, out / name)
    refs.append(str(out / name))
shutil.copy2(deps / 'build/native/x64/WebView2Loader.dll', out / 'WebView2Loader.dll')
exe = out / 'StudioTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe', '/nologo',
                '/platform:x64', '/main:StudioTests', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs]
               + [str(p) for p in (root / 'host').glob('*.cs')]
               + [str(root / 'tests/StudioTests.cs')], check=True)
result = subprocess.run([str(exe), str(root), str(out)], capture_output=True, timeout=120)
(out / 'tests.log').write_bytes(result.stdout + result.stderr)
print((result.stdout + result.stderr).decode('utf-8', errors='replace'), end='')
print('Studio artifacts:', out)
result.check_returncode()
