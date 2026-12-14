"""Local recently-deleted confirmation path; no Codex, PS or remote delete."""
from pathlib import Path
import shutil, subprocess, uuid
root=Path(__file__).resolve().parents[1]
out=root/'test-results'/('chat-delete-'+uuid.uuid4().hex[:8]);out.mkdir(parents=True)
webview=root/'.deps/webview2'; refs=['System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','Microsoft.CSharp.dll']
for name in ('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll'):
    shutil.copy2(webview/'lib/net462'/name,out/name);refs.append(str(out/name))
exe=out/'ChatRemovedDeleteTests.exe'; sources=[str(p) for p in (root/'host').glob('*.cs')]+[str(root/'tests/ChatRemovedDeleteTests.cs')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/platform:x64','/main:ChatRemovedDeleteTests','/out:'+str(exe)]+['/r:'+r for r in refs]+sources,check=True)
result=subprocess.run([str(exe),str(out/'profile')],capture_output=True,timeout=30);(out/'tests.log').write_bytes(result.stdout+result.stderr);print((result.stdout+result.stderr).decode('utf-8','replace'),end='');print('ARTIFACTS:',out);result.check_returncode()
