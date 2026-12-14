"""Actual host bridge and helper handshake, confined to private fixtures.

Uses real WebView2 and a protocol-only helper; no PS, Codex, real HTTP or installed
plugin processes are used. No production profile or release files are modified.
"""
from pathlib import Path
import shutil
import subprocess
import uuid

root = Path(__file__).resolve().parents[1]
out = root / 'test-results' / ('host-updates-' + uuid.uuid4().hex[:8])
out.mkdir(parents=True)
(out / 'updates').mkdir()
profile = out.parent / (out.name + '-profile')
profile.mkdir()
webview = root / '.deps/webview2'
for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(webview / 'lib/net462' / name, out / name)
shutil.copy2(webview / 'build/native/x64/WebView2Loader.dll', out / 'WebView2Loader.dll')
shutil.copytree(root / 'web', out / 'web')
shutil.copytree(root / 'presets', out / 'presets')
(out / 'updates/channel.json').write_text('{"repository":"","publicKeyXml":""}', encoding='utf-8')
csc = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'
base_refs = ['System.dll', 'System.Core.dll', 'System.Web.Extensions.dll', 'System.Security.dll',
             'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll']
helper = out / 'updates/AI-Fill-Updater.exe'
subprocess.run([csc, '/nologo', '/target:winexe', '/platform:x64', '/out:' + str(helper)]
               + ['/r:' + ref for ref in base_refs]
               + [str(root / 'host/UpdatePackage.cs'), str(root / 'tests/UpdateHandshakeFixture.cs')], check=True)
refs = base_refs + ['System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Net.Http.dll', 'Microsoft.CSharp.dll']
refs += [str(out / name) for name in ('Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll')]
exe = out / 'HostUpdateLifecycleTests.exe'
subprocess.run([csc, '/nologo', '/platform:x64', '/main:HostUpdateLifecycleTests', '/out:' + str(exe)]
               + ['/r:' + ref for ref in refs] + [str(p) for p in (root / 'host').glob('*.cs')]
               + [str(root / 'tests/HostUpdateLifecycleTests.cs')], check=True)
result = subprocess.run([str(exe), str(profile)], capture_output=True, timeout=65)
log = result.stdout + result.stderr
(out / 'tests.log').write_bytes(log)
print(log.decode('utf-8', errors='replace').replace('\r\n', '\n'), end='')
print('Artifacts:', out)
window_log = (profile / 'window.log').read_text('utf-8-sig')
if any(marker in window_log for marker in ('startup attaching native window', 'attached to Photoshop', 'owned popup fallback')):
    raise RuntimeError('Isolation violation: fixture attempted to attach a native Photoshop window')
result.check_returncode()
