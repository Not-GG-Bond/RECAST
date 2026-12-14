"""Private offscreen renderer and native clipping regression. No Photoshop access."""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('corners-0349-' + uuid.uuid4().hex[:8])
out.mkdir()
names = ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
         'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll')
for name in names:
    shutil.copy2(root / 'dist/AI-Fill' / name, out / name)
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
        'System.Windows.Forms.dll', 'System.Web.Extensions.dll']
refs += [str(out / name) for name in names[:-1]]
exe = out / 'TaskbarCornersTests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe',
                '/nologo', '/platform:x64', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs]
               + [str(root / 'host/TaskbarCorners.cs'),
                  str(root / 'host/TaskbarOpacity.cs'),
                  str(root / 'tests/TaskbarCornersTests.cs')], check=True)
result = subprocess.run([str(exe), str(root), str(out)], capture_output=True, timeout=50)
(out / 'corners.log').write_bytes(result.stdout + result.stderr)
print((result.stdout + result.stderr).decode('utf-8', errors='replace'), end='')
print('Corner regression artifacts:', out)
result.check_returncode()
