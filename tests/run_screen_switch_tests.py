from pathlib import Path
import shutil
import subprocess
import sys
import uuid

root = Path(__file__).resolve().parents[1]
release = root / 'dist/AI-Fill'
out = root / 'test-results/screen-switch-0388'
out.mkdir(parents=True, exist_ok=True)
for name in ('PSAIFill.exe', 'Microsoft.Web.WebView2.Core.dll',
             'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll'):
    shutil.copy2(release / name, out / name)
shutil.copytree(release / 'presets', out / 'presets', dirs_exist_ok=True)
exe = out / 'ScreenSwitchIntegrationTests.exe'
refs = ['System.dll', 'System.Core.dll', 'System.Drawing.dll',
        'System.Windows.Forms.dll', str(out / 'PSAIFill.exe')]
subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe',
                '/nologo', '/platform:x64', '/out:' + str(exe)] +
               ['/r:' + r for r in refs] +
               [str(root / 'tests/ScreenSwitchIntegrationTests.cs')], check=True)
session = out / (('paced-' if '--paced' in sys.argv else 'automatic-') + uuid.uuid4().hex[:8])
session.mkdir(exist_ok=True)
(out / 'current-session.txt').write_text(str(session), encoding='utf-8')
print('SESSION:', session, flush=True)
for marker in ('go', 'next-1', 'next-2', 'next-3', 'next-4', 'finish', 'done', 'ready.json'):
    (session / marker).unlink(missing_ok=True)
flags=[x for x in sys.argv[1:] if x in ('--paced','--observe','--target','--single','--floating')]
if '--observe' in flags:
    from observe_canvas import observe
    with subprocess.Popen([str(exe), str(session), *flags]) as process:
        observe(process, session, '--target' in flags)
        if process.wait(timeout=45):
            raise SystemExit(1)
else:
    subprocess.run([str(exe),str(session),*flags],check=True)
