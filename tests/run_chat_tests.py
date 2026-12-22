from pathlib import Path
import subprocess
import sys
import uuid
import tempfile

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'test-results'
OUT.mkdir(exist_ok=True)
CSC = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', str(ROOT / 'dist/AI-Fill/PSAIFill.exe')]
def compile(name):
    exe = OUT / (name + '.exe')
    subprocess.run([CSC, '/nologo', '/platform:x64', '/out:' + str(exe)] + ['/r:' + x for x in refs] + [str(ROOT / 'tests' / (name + '.cs'))], check=True)
    return exe

from shutil import copy2, copytree
copytree(ROOT / 'web', OUT / 'web', dirs_exist_ok=True)
for file in ('PSAIFill.exe','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll'):
    copy2(ROOT / 'dist/AI-Fill' / file, OUT / file)
# The production assembly keeps the identity RECAST even when copied under
# the legacy PSAIFill.exe test name.  Replace any stale identity-matching copy
# so the UI tests always execute the same host that was just copied above.
copy2(ROOT / 'dist/AI-Fill' / 'PSAIFill.exe', OUT / 'RECAST.exe')
exe = compile('CodexChatTests')
if len(sys.argv) > 1 and sys.argv[1] == 'live':
    codex = max((Path.home() / 'AppData/Local/OpenAI/Codex/bin').glob('*/codex.exe'), key=lambda p: p.stat().st_mtime)
    subprocess.run([str(exe), str(OUT / 'codex-chat-live'), str(codex), 'live'], check=True, timeout=300)
else:
    fake = compile('FakeCodexServer')
    subprocess.run([str(exe), str(OUT / 'codex-chat-regression'), str(fake)], check=True, timeout=60)
    if '--backend-only' in sys.argv:
        raise SystemExit
    if '--background' in sys.argv:
        subprocess.run([sys.executable,str(ROOT/'tests/run_chat_lifecycle_tests.py'),'--full-ui'],check=True)
    else:
        refs.extend([str(ROOT / 'dist/AI-Fill/Microsoft.Web.WebView2.Core.dll'),str(ROOT / 'dist/AI-Fill/Microsoft.Web.WebView2.WinForms.dll')])
        ui = compile('CodexChatWindowTests')
        # Saved conversation lists belong to a profile. A fresh run must not
        # inherit earlier fixture conversations and fail exact-count checks.
        # WebViewRuntime deliberately rejects browser data inside the installed
        # application directory. Keep the isolated chat profile in %TEMP%.
        profile=Path(tempfile.gettempdir()) / ('recast-chat-window-'+uuid.uuid4().hex[:8])
        subprocess.run([str(ui),str(profile),str(fake)],check=True,timeout=60)
    subprocess.run([sys.executable,str(ROOT/'tests/run_chat_lifecycle_tests.py')],check=True)
